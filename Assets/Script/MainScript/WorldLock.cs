using System.Collections;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Удержание мира на месте после снятия и надевания шлема + ручная подстройка. Владелец: разработчик A.
    ///
    /// Причина: Quest после снятия шлема (или Space Setup) может заново выставить точку отсчёта трекинга.
    /// Скан MRUK и всё, что построено по нему (проект, кабинет C), лежат в координатах трекинга на момент загрузки,
    /// поэтому после смены точки отсчёта они съезжают относительно настоящей комнаты. Исправление: сдвинуть XR Origin.
    ///
    /// Как работает (v2, 17.12):
    ///  - при запуске ставится spatial anchor и запоминается его поза (эталон);
    ///  - раз в секунду поза anchor усредняется; если он ушёл больше порога, XR Origin ставится в ТОЧНО РАССЧИТАННУЮ позу:
    ///    rig = Manual * Corr, где Corr переводит текущую позу anchor в эталонную, Manual — ручная подстройка.
    ///    (v1 сдвигала риг приращениями и ждала, что anchor вернётся; anchor без OVRCameraRig в позе рига не участвует,
    ///    поэтому v1 сдвигала ещё и ещё — стены улетали.) Режим проверяется при первом исправлении: если anchor всё же
    ///    двигается вместе с ригом (старое поведение), включаются приращения, как в v1;
    ///  - новый скан во время работы (кнопка в меню, Space Setup): XR Origin в начальную позу, ручная подстройка сбрасывается,
    ///    эталон берётся заново (MRUK кладёт новый скан как будто риг в начальной позе);
    ///  - ручная подстройка (ManualCalibration): ApplyManual сдвигает/поворачивает весь виртуальный мир относительно
    ///    настоящей комнаты и сохраняется при последующих исправлениях.
    /// Лог [WorldLock].
    /// </summary>
    public class WorldLock : MonoBehaviour
    {
        [Tooltip("Корневой объект XR Origin (XR Rig)")]
        [SerializeField] private Transform xrOrigin;
        [Tooltip("Исправлять, если anchor сдвинулся больше, м")]
        [SerializeField] private float positionThreshold = 0.05f;
        [Tooltip("Исправлять, если anchor повернулся больше, градусы")]
        [SerializeField] private float angleThreshold = 2f;
        [Tooltip("Пауза после запуска перед созданием anchor, с")]
        [SerializeField] private float createDelay = 2f;
        [Tooltip("Как часто проверять, с")]
        [SerializeField] private float checkInterval = 1f;
        [Tooltip("По скольким кадрам усреднять положение anchor")]
        [SerializeField] private int averageFrames = 15;
        [Tooltip("Пауза после возврата в приложение, с")]
        [SerializeField] private float resumeDelay = 1f;
        [Tooltip("После нового скана MRUK возвращать XR Origin в начальную позу")]
        [SerializeField] private bool rebaseOnRescan = true;

        private enum Mode { Unknown, Absolute, Incremental }

        private OVRSpatialAnchor _anchor;
        private Vector3 _refPos;
        private float _refYaw;
        private bool _ready;
        private float _pauseUntil;
        private bool _busy;
        private Mode _mode = Mode.Unknown;

        private Vector3 _homePos;
        private Quaternion _homeRot;
        private Matrix4x4 _corr = Matrix4x4.identity;     // текущая поза anchor -> эталон
        private Matrix4x4 _manual = Matrix4x4.identity;   // ручная подстройка

        private int _sceneLoads;
        private bool _subscribed;

        private Vector3 _measuredPos;
        private float _measuredYaw;

        /// <summary>Вызывается после возврата рига в начальную позу (новый скан).</summary>
        public event System.Action Rebased;

        public Transform XrOrigin => xrOrigin;

        private IEnumerator Start()
        {
            if (xrOrigin == null)
            {
                Debug.LogWarning("[WorldLock] XR Origin is not set, world lock is off");
                yield break;
            }

            _homePos = xrOrigin.position;
            _homeRot = xrOrigin.rotation;
            if (rebaseOnRescan && MRUK.Instance != null)
            {
                MRUK.Instance.SceneLoadedEvent.AddListener(OnSceneLoaded);
                _subscribed = true;
                if (MRUK.Instance.IsInitialized) _sceneLoads = 1;
            }

            yield return new WaitForSeconds(createDelay);

            Camera cam = Camera.main;
            Vector3 p = cam != null ? cam.transform.position : xrOrigin.position;
            p.y = xrOrigin.position.y;

            var go = new GameObject("WorldLockAnchor");
            go.transform.SetPositionAndRotation(p, Quaternion.identity);
            _anchor = go.AddComponent<OVRSpatialAnchor>();

            float waited = 0f;
            while (!(_anchor.Created && _anchor.Localized))
            {
                waited += Time.deltaTime;
                if (waited > 10f)
                {
                    Debug.LogWarning("[WorldLock] anchor was not created in 10 s, world lock is off");
                    yield break;
                }
                yield return null;
            }

            yield return Measure();
            _refPos = _measuredPos;
            _refYaw = _measuredYaw;
            _ready = true;
            Debug.Log($"[WorldLock] ready (v2): anchor at {_refPos.ToString("F3")}, yaw {_refYaw:F1}, XR Origin {xrOrigin.position.ToString("F3")}");

            while (_ready)
            {
                yield return new WaitForSeconds(checkInterval);
                if (Time.realtimeSinceStartup < _pauseUntil || _busy) continue;
                if (_anchor == null || !_anchor.Localized) continue;
                yield return CheckAndCorrect();
            }
        }

        private void OnDestroy()
        {
            if (_subscribed && MRUK.Instance != null) MRUK.Instance.SceneLoadedEvent.RemoveListener(OnSceneLoaded);
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused) _pauseUntil = Time.realtimeSinceStartup + resumeDelay;
        }

        private void OnApplicationFocus(bool focus)
        {
            if (focus) _pauseUntil = Time.realtimeSinceStartup + resumeDelay;
        }

        // ---------- проверка и исправление ----------

        private IEnumerator Measure()
        {
            Vector3 sum = Vector3.zero;
            float s = 0f, c = 0f;
            int n = 0;
            for (int i = 0; i < averageFrames; i++)
            {
                yield return null;
                if (_anchor == null || !_anchor.Localized) continue;
                sum += _anchor.transform.position;
                float yaw = _anchor.transform.eulerAngles.y * Mathf.Deg2Rad;
                s += Mathf.Sin(yaw);
                c += Mathf.Cos(yaw);
                n++;
            }
            if (n > 0)
            {
                _measuredPos = sum / n;
                _measuredYaw = Mathf.Atan2(s, c) * Mathf.Rad2Deg;
            }
        }

        private IEnumerator CheckAndCorrect()
        {
            _busy = true;
            yield return Measure();
            Vector3 cur = _measuredPos;
            float curYaw = _measuredYaw;

            if (_mode == Mode.Incremental)
            {
                yield return CorrectIncremental(cur, curYaw);
                _busy = false;
                yield break;
            }

            // Абсолютный режим: Corr переводит текущую позу anchor в эталонную.
            Matrix4x4 corr = Pose(_refPos, _refYaw) * Pose(cur, curYaw).inverse;
            Vector3 dPos = corr.GetColumn(3);
            float dYaw = Mathf.DeltaAngle(0f, corr.rotation.eulerAngles.y);
            Vector3 dPrev = _corr.GetColumn(3);
            float dPrevYaw = Mathf.DeltaAngle(0f, _corr.rotation.eulerAngles.y);
            if ((dPos - dPrev).magnitude < positionThreshold && Mathf.Abs(Mathf.DeltaAngle(dYaw, dPrevYaw)) < angleThreshold)
            {
                _busy = false;
                yield break;   // поправка не изменилась
            }

            _corr = corr;
            ApplyRig();
            Debug.Log($"[WorldLock] tracking origin changed: anchor moved {(cur - _refPos).magnitude * 100f:F1} cm, " +
                      $"{Mathf.DeltaAngle(curYaw, _refYaw):F1} deg; XR Origin set to {xrOrigin.position.ToString("F3")} yaw {xrOrigin.eulerAngles.y:F1}");

            if (_mode == Mode.Unknown)
            {
                // Первый раз: проверить, двигается ли anchor вместе с ригом.
                yield return new WaitForSeconds(0.3f);
                yield return Measure();
                float moved = (_measuredPos - cur).magnitude;
                if (moved < 0.02f)
                {
                    _mode = Mode.Absolute;
                    Debug.Log($"[WorldLock] mode: absolute (anchor does not follow XR Origin, moved {moved * 100f:F1} cm)");
                }
                else
                {
                    _mode = Mode.Incremental;
                    // anchor двигается вместе с ригом: правильная поза рига = поправка * прежняя поза.
                    _corr = Matrix4x4.identity;
                    Debug.Log($"[WorldLock] mode: incremental (anchor follows XR Origin, moved {moved * 100f:F1} cm)");
                }
            }
            _busy = false;
        }

        // Старый способ (anchor двигается вместе с ригом): сдвинуть риг так, чтобы anchor вернулся.
        private IEnumerator CorrectIncremental(Vector3 cur, float curYaw)
        {
            float dYaw = Mathf.DeltaAngle(curYaw, _refYaw);
            if ((_refPos - cur).magnitude < positionThreshold && Mathf.Abs(dYaw) < angleThreshold) yield break;
            xrOrigin.RotateAround(cur, Vector3.up, dYaw);
            xrOrigin.position += _refPos - cur;
            Debug.Log($"[WorldLock] tracking origin changed (incremental): {(_refPos - cur).magnitude * 100f:F1} cm, {dYaw:F1} deg, corrected");
        }

        private void ApplyRig()
        {
            Matrix4x4 rig = _manual * _corr * Matrix4x4.TRS(_homePos, _homeRot, Vector3.one);
            xrOrigin.SetPositionAndRotation(rig.GetColumn(3), Quaternion.Euler(0f, rig.rotation.eulerAngles.y, 0f));
        }

        private static Matrix4x4 Pose(Vector3 pos, float yaw)
        {
            return Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
        }

        // ---------- ручная подстройка ----------

        /// <summary>
        /// Сдвинуть и повернуть весь виртуальный мир (скан, проект, кабинет) относительно настоящей комнаты.
        /// move — сдвиг в метрах (мир), yawDeg — поворот вокруг вертикали через точку pivot.
        /// Подстройка сохраняется при последующих исправлениях WorldLock; сбрасывается новым сканом.
        /// </summary>
        public void ApplyManual(Vector3 move, float yawDeg, Vector3 pivot)
        {
            if (xrOrigin == null) return;
            Matrix4x4 delta = Matrix4x4.Translate(move)
                              * Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(0f, yawDeg, 0f)) * Matrix4x4.Translate(-pivot);

            if (_mode == Mode.Incremental)
            {
                // anchor двигается с ригом: двигаем риг и эталон вместе, чтобы WorldLock не отменил подстройку.
                Matrix4x4 rig = delta * Matrix4x4.TRS(xrOrigin.position, xrOrigin.rotation, Vector3.one);
                xrOrigin.SetPositionAndRotation(rig.GetColumn(3), Quaternion.Euler(0f, rig.rotation.eulerAngles.y, 0f));
                Matrix4x4 r = delta * Pose(_refPos, _refYaw);
                _refPos = r.GetColumn(3);
                _refYaw = r.rotation.eulerAngles.y;
                return;
            }
            _manual = delta * _manual;
            ApplyRig();
        }

        /// <summary>Убрать ручную подстройку.</summary>
        public void ResetManual()
        {
            if (_mode == Mode.Incremental) { Debug.Log("[WorldLock] reset manual: not available in incremental mode, restart the app"); return; }
            _manual = Matrix4x4.identity;
            ApplyRig();
            Debug.Log("[WorldLock] manual calibration reset");
        }

        public Vector3 ManualOffset => _manual.GetColumn(3);
        public float ManualYaw => Mathf.DeltaAngle(0f, _manual.rotation.eulerAngles.y);

        // ---------- новый скан ----------

        private void OnSceneLoaded()
        {
            _sceneLoads++;
            if (_sceneLoads <= 1) return;
            Rebase();
        }

        /// <summary>XR Origin в начальную позу, ручная подстройка сброшена, эталон anchor заново.</summary>
        public void Rebase()
        {
            if (xrOrigin == null) return;
            StartCoroutine(RebaseRoutine());
        }

        private IEnumerator RebaseRoutine()
        {
            _busy = true;
            Vector3 was = xrOrigin.position;
            float wasYaw = xrOrigin.eulerAngles.y;
            _corr = Matrix4x4.identity;
            _manual = Matrix4x4.identity;
            xrOrigin.SetPositionAndRotation(_homePos, _homeRot);
            Debug.Log($"[WorldLock] new scan loaded: XR Origin reset from {was.ToString("F3")} yaw {wasYaw:F1} to start pose, manual calibration cleared");

            yield return new WaitForSeconds(0.5f);
            if (_anchor != null && _anchor.Localized)
            {
                yield return Measure();
                _refPos = _measuredPos;
                _refYaw = _measuredYaw;
                Debug.Log($"[WorldLock] rebased: anchor at {_refPos.ToString("F3")}, yaw {_refYaw:F1}");
            }
            _busy = false;
            Rebased?.Invoke();
        }
    }
}