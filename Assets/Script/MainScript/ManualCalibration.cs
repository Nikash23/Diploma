using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using XRInterior.Alignment;

namespace XRInterior.Reality
{
    /// <summary>
    /// Ручная подстройка скана (и всего, что по нему построено: проект, мебель, кабинет C) по настоящим стенам.
    /// Владелец: разработчик A. Лог [Calib].
    ///
    /// Включить / выключить: держать ОБА grip (левый и правый) 1 секунду (длинная вибрация).
    /// В режиме подстройки видны линии скана: контур пола и вертикальные рёбра в углах (до высоты потолка скана).
    /// Двигаешь мир, пока линии не лягут на настоящие стены и углы:
    ///  - левый стик: сдвиг вперёд/назад/влево/вправо (относительно того, куда смотришь);
    ///  - правый стик влево/вправо: поворот вокруг точки под головой;
    ///  - правый стик вверх/вниз: высота (пол);
    ///  - держать левый курок: медленно (точная доводка).
    /// Подстройка хранится в WorldLock и не сбрасывается при снятии шлема; новый скан её сбрасывает.
    /// </summary>
    public class ManualCalibration : MonoBehaviour
    {
        [SerializeField] private WorldLock worldLock;
        [SerializeField] private RealityService reality;
        [Tooltip("Материал линий (например OutlineMat). Пусто: стандартный.")]
        [SerializeField] private Material lineMaterial;
        [SerializeField] private Color lineColor = new Color(0f, 1f, 0.6f, 1f);
        [SerializeField] private float lineWidth = 0.015f;

        [Header("Скорость")]
        [SerializeField] private float moveSpeed = 0.25f;     // м/с
        [SerializeField] private float turnSpeed = 10f;       // град/с
        [SerializeField] private float heightSpeed = 0.1f;    // м/с
        [SerializeField] private float slowFactor = 0.2f;     // при зажатом левом курке
        [SerializeField] private float deadZone = 0.2f;

        [Header("Включение")]
        [SerializeField] private float holdToToggle = 1f;

        public bool Active { get; private set; }

        private float _bothGripTime;
        private bool _toggledThisHold;
        private readonly List<LineRenderer> _lines = new List<LineRenderer>();
        private Transform _linesRoot;
        private Vector3 _sumMove;
        private float _sumYaw;

        private void Awake()
        {
            if (worldLock == null) worldLock = FindFirstObjectByType<WorldLock>();
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
        }

        private void Update()
        {
            InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            // --- вкл/выкл: оба grip ---
            bool lg = Pressed(left, CommonUsages.gripButton);
            bool rg = Pressed(right, CommonUsages.gripButton);
            if (lg && rg)
            {
                _bothGripTime += Time.unscaledDeltaTime;
                if (!_toggledThisHold && _bothGripTime >= holdToToggle)
                {
                    _toggledThisHold = true;
                    SetActive(!Active);
                    Haptic(left, 0.6f, 0.3f);
                    Haptic(right, 0.6f, 0.3f);
                }
            }
            else
            {
                _bothGripTime = 0f;
                _toggledThisHold = false;
            }

            if (!Active || worldLock == null) return;

            Vector2 ls = Axis(left);
            Vector2 rs = Axis(right);
            bool slow = Trigger(left) > 0.5f;
            float k = (slow ? slowFactor : 1f) * Time.unscaledDeltaTime;

            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 rightDir = Vector3.Cross(Vector3.up, fwd);

            Vector3 move = Vector3.zero;
            float yaw = 0f;
            if (ls.magnitude > deadZone) move += (fwd * ls.y + rightDir * ls.x) * moveSpeed * k;
            if (Mathf.Abs(rs.x) > deadZone) yaw = rs.x * turnSpeed * k;
            if (Mathf.Abs(rs.y) > deadZone) move += Vector3.up * rs.y * heightSpeed * k;

            if (move != Vector3.zero || yaw != 0f)
            {
                Vector3 pivot = cam.transform.position; pivot.y = 0f;
                worldLock.ApplyManual(move, yaw, pivot);
                _sumMove += move;
                _sumYaw += yaw;
            }
        }

        private void SetActive(bool on)
        {
            Active = on;
            if (on)
            {
                BuildLines();
                _sumMove = Vector3.zero;
                _sumYaw = 0f;
                Debug.Log("[Calib] ON: left stick move, right stick X rotate, right stick Y height, hold left trigger = slow; both grips 1 s = done");
            }
            else
            {
                ClearLines();
                Debug.Log($"[Calib] OFF: this session moved {_sumMove.ToString("F3")} m, rotated {_sumYaw:F2} deg; " +
                          (worldLock != null ? $"total manual {worldLock.ManualOffset.ToString("F3")} m, {worldLock.ManualYaw:F2} deg" : "no WorldLock"));
            }
        }

        // ---------- линии скана ----------

        private void BuildLines()
        {
            ClearLines();
            if (reality == null) return;
            IReadOnlyList<Vector2> pts = reality.GetFloorOutline();
            if (pts.Count < 3) { Debug.LogWarning("[Calib] no scan outline to show"); return; }

            _linesRoot = new GameObject("CalibLines").transform;   // в мире, как скан
            float y0 = reality.FloorY + 0.01f;
            float y1 = reality.FloorY + Mathf.Max(reality.RoomHeight, 2f) - 0.01f;

            // Контур пола и контур под потолком.
            var floor = new Vector3[pts.Count];
            var top = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                floor[i] = new Vector3(pts[i].x, y0, pts[i].y);
                top[i] = new Vector3(pts[i].x, y1, pts[i].y);
            }
            AddLine(floor, true);
            AddLine(top, true);
            // Вертикальные рёбра в углах.
            for (int i = 0; i < pts.Count; i++)
                AddLine(new[] { floor[i], top[i] }, false);
            Debug.Log($"[Calib] scan lines: {pts.Count} corners, floor y {y0:F2}, top y {y1:F2}");
        }

        private void AddLine(Vector3[] points, bool loop)
        {
            var go = new GameObject("line");
            go.transform.SetParent(_linesRoot, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.positionCount = points.Length;
            lr.SetPositions(points);
            lr.widthMultiplier = lineWidth;
            lr.startColor = lineColor;
            lr.endColor = lineColor;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
            else lr.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _lines.Add(lr);
        }

        private void ClearLines()
        {
            _lines.Clear();
            if (_linesRoot != null) Destroy(_linesRoot.gameObject);
            _linesRoot = null;
        }

        // ---------- ввод ----------

        private static bool Pressed(InputDevice d, InputFeatureUsage<bool> u)
        {
            return d.isValid && d.TryGetFeatureValue(u, out bool v) && v;
        }

        private static Vector2 Axis(InputDevice d)
        {
            return d.isValid && d.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 v) ? v : Vector2.zero;
        }

        private static float Trigger(InputDevice d)
        {
            return d.isValid && d.TryGetFeatureValue(CommonUsages.trigger, out float v) ? v : 0f;
        }

        private static void Haptic(InputDevice d, float amp, float dur)
        {
            if (d.isValid) d.SendHapticImpulse(0, amp, dur);
        }
    }
}