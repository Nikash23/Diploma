using System.Collections;
using UnityEngine;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Удержание мира на месте после снятия и надевания шлема. Владелец: разработчик A.
    /// Причина: Quest после снятия шлема может заново выставить точку отсчёта трекинга,
    /// и всё виртуальное (скан MRUK, ProjectRoot, линии) съезжает относительно реальной комнаты.
    /// Встроенный World Lock MRUK работает с OVRCameraRig, а в сцене XR Origin, поэтому своя замена.
    /// Как работает: при запуске ставится spatial anchor (закреплён за реальной комнатой).
    /// Раз в секунду положение anchor усредняется по нескольким кадрам (дрожь гасится).
    /// Если anchor сдвинулся больше порога (точка отсчёта сменилась), XR Origin сдвигается и
    /// поворачивается обратно так, чтобы anchor вернулся на прежнее место.
    /// После возврата в приложение (шлем снова надет) проверка ждёт, пока anchor найдёт себя.
    /// Защита: если исправления не помогают три раза подряд, компонент отключается (лог [WorldLock]).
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

        private OVRSpatialAnchor _anchor;
        private Vector3 _refPos;
        private float _refYaw;
        private bool _ready;
        private float _pauseUntil;
        private int _failedCorrections;

        private IEnumerator Start()
        {
            if (xrOrigin == null)
            {
                Debug.LogWarning("[WorldLock] XR Origin is not set, world lock is off");
                yield break;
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

            // Эталон: усреднённое положение anchor сразу после создания.
            yield return Measure();
            _refPos = _measuredPos;
            _refYaw = _measuredYaw;
            _ready = true;
            Debug.Log($"[WorldLock] ready: anchor at {_refPos.ToString("F3")}, yaw {_refYaw:F1}");

            while (_ready)
            {
                yield return new WaitForSeconds(checkInterval);
                if (Time.realtimeSinceStartup < _pauseUntil) continue;
                if (_anchor == null || !_anchor.Localized) continue;
                yield return CheckAndCorrect();
            }
        }

        // Шлем сняли/надели: приложение уходит в паузу и возвращается.
        private void OnApplicationPause(bool paused)
        {
            if (!paused) _pauseUntil = Time.realtimeSinceStartup + resumeDelay;
        }

        private void OnApplicationFocus(bool focus)
        {
            if (focus) _pauseUntil = Time.realtimeSinceStartup + resumeDelay;
        }

        private Vector3 _measuredPos;
        private float _measuredYaw;

        /// <summary>Усреднить положение и поворот anchor по нескольким кадрам.</summary>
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
            yield return Measure();
            Vector3 cur = _measuredPos;
            float dYaw = Mathf.DeltaAngle(_measuredYaw, _refYaw);
            Vector3 dPos = _refPos - cur;

            if (dPos.magnitude < positionThreshold && Mathf.Abs(dYaw) < angleThreshold)
            {
                _failedCorrections = 0;
                yield break;
            }

            // Повернуть XR Origin вокруг текущей точки anchor, затем сдвинуть, чтобы anchor вернулся на место.
            xrOrigin.RotateAround(cur, Vector3.up, dYaw);
            xrOrigin.position += _refPos - cur;
            Debug.Log($"[WorldLock] tracking origin changed: shift {dPos.magnitude * 100f:F1} cm, rotation {dYaw:F1} deg, corrected");

            // Проверка, что исправление подействовало.
            yield return new WaitForSeconds(0.3f);
            yield return Measure();
            float afterPos = (_refPos - _measuredPos).magnitude;
            float afterYaw = Mathf.Abs(Mathf.DeltaAngle(_measuredYaw, _refYaw));
            if (afterPos < positionThreshold && afterYaw < angleThreshold)
            {
                _failedCorrections = 0;
                Debug.Log($"[WorldLock] check after correction OK: {afterPos * 100f:F1} cm, {afterYaw:F1} deg");
            }
            else
            {
                _failedCorrections++;
                Debug.LogWarning($"[WorldLock] after correction still {afterPos * 100f:F1} cm, {afterYaw:F1} deg (attempt {_failedCorrections})");
                if (_failedCorrections >= 3)
                {
                    Debug.LogWarning("[WorldLock] correction has no effect on the anchor, world lock is off");
                    _ready = false;
                }
            }
        }
    }
}