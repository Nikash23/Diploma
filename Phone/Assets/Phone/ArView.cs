// AR на телефоне (A-14, FR-301, FR-304, FR-306): проект стоит вокруг человека в настоящем размере.
//
// Как это работает: ARCore по камере и датчикам считает, где телефон, и двигает нашу камеру точно так же.
// Проект стоит на месте, поэтому при ходьбе кажется, что комната вокруг настоящая. Нам остаётся найти пол
// и один раз поставить на него проект.
//
// В редакторе Unity телефона нет: вместо него XR Simulation, учебная комната. Правая кнопка мыши - смотреть
// по сторонам, вместе с ней W A S D - ходить.

using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using XrInterior.ProjectData;

namespace XrInterior.Mobile.Ar
{
    public sealed class ArView : MonoBehaviour, IArView
    {
        private const float TurnPerScreen = 90f, MetersPerScreen = 2.5f;

        private ARRaycastManager _rays;
        private readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();
        private Transform _stage;
        private GameObject _rig;
        private Transform _origin;                // начало координат ARCore: через него вносится поправка PoseGuard
        private readonly PoseGuard _guard = new PoseGuard();
        private ARSession _session;
        private readonly List<FoundPlane> _found = new List<FoundPlane>();
        private ARPlaneManager _planes;
        private AROcclusionManager _occlusion;
        private float _floorY, _floorShift, _elevation;
        private bool _ready, _floorKnown, _occlude;
        private const float FloorCorrection = 0.10f;
        private float? _lockedFloor;              // высота, на которой отметили первый угол
        private float _sunIntensity, _brightness = 1f;
        private Color _sunColor, _ambient;
        private bool _lightSaved;
        private Coroutine _start;
        private readonly ArLog _log = new ArLog();
        private bool _held;                       // комната отмечена и закреплена

        public Camera Camera { get; private set; }
        public Transform Room { get; private set; }
        public string Status { get; private set; } = "";
        public bool CanPlace { get; private set; }
        public bool IsPlaced { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            ArProvider.Create = () => new GameObject("AR").AddComponent<ArView>();
        }

        // ---------- включение ----------

        public void Begin(Transform stage)
        {
            _stage = stage;
            _stage.gameObject.SetActive(false);
            IsPlaced = CanPlace = _ready = _floorKnown = false;
            _floorShift = 0f;
            if (Room == null) Room = Child("Отмеченная комната", transform).transform;
            Room.gameObject.SetActive(true);
            Release();
            SaveLight();
            _start = StartCoroutine(StartSession());
        }

        private IEnumerator StartSession()
        {
            Status = "Проверяю, умеет ли телефон AR…";
            if (ARSession.state == ARSessionState.None || ARSession.state == ARSessionState.CheckingAvailability)
                yield return ARSession.CheckAvailability();
            if (ARSession.state == ARSessionState.NeedsInstall)
            {
                Status = "Нужны «Сервисы Google Play для AR». Устанавливаю…";
                yield return ARSession.Install();
            }
            if (ARSession.state == ARSessionState.Unsupported || ARSession.state == ARSessionState.NeedsInstall
                || ARSession.state == ARSessionState.None)
            {
                Status = "На этом телефоне AR не работает. Проект можно открыть в режиме «Просмотр».";
                yield break;
            }

            bool again = _rig != null;
            if (!again) BuildRig();
            _rig.SetActive(true);
            if (again) _session.Reset();
            _guard.Reset();
            _origin.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            _log.Start();
            _ready = true;
        }

        // Собираем то же самое, что даёт меню GameObject -> XR -> AR Session и XR Origin (Mobile AR).
        private void BuildRig()
        {
            _rig = new GameObject("AR-камера");
            _rig.SetActive(false);   // компоненты включатся все вместе, когда всё связано
            _rig.transform.SetParent(transform, false);

            _session = Child("AR Session", _rig.transform).AddComponent<ARSession>();
            _session.gameObject.AddComponent<ARInputManager>();

            GameObject originObject = Child("XR Origin", _rig.transform);
            _origin = originObject.transform;
            GameObject offset = Child("Camera Offset", originObject.transform);
            GameObject cameraObject = Child("Камера телефона", offset.transform);

            Camera = cameraObject.AddComponent<Camera>();
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Color.black;
            Camera.nearClipPlane = 0.05f;
            Camera.farClipPlane = 100f;

            var pose = cameraObject.AddComponent<TrackedPoseDriver>();
            pose.positionInput = Pose("Положение", "Vector3", "devicePosition", "centerEyePosition");
            pose.rotationInput = Pose("Поворот", "Quaternion", "deviceRotation", "centerEyeRotation");
            pose.ignoreTrackingState = true;
            var cameraManager = cameraObject.AddComponent<ARCameraManager>();
            // Unity сам включает автофокус, а Google советует для отслеживания оставлять фокус неподвижным: объектив ездит,
            // и ARCore ошибается в размерах и теряет место.
            cameraManager.autoFocusRequested = false;
            cameraManager.requestedLightEstimation = LightEstimation.AmbientIntensity | LightEstimation.AmbientColor;
            cameraManager.frameReceived += MatchLight;
            _occlusion = cameraObject.AddComponent<AROcclusionManager>();
            _occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Disabled;
            _occlusion.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.PreferEnvironmentOcclusion;
            cameraObject.AddComponent<ARCameraBackground>();

            var origin = originObject.AddComponent<XROrigin>();
            origin.Origin = originObject;
            origin.CameraFloorOffsetObject = offset;
            origin.Camera = Camera;
            origin.CameraYOffset = 0f;
            _planes = originObject.AddComponent<ARPlaneManager>();
            _planes.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            _rays = originObject.AddComponent<ARRaycastManager>();
        }

        private static InputActionProperty Pose(string name, string type, string phone, string headset)
        {
            var action = new InputAction(name, InputActionType.Value, "<HandheldARInputDevice>/" + phone, null, null, type);
            action.AddBinding("<XRHMD>/" + headset);
            return new InputActionProperty(action);
        }

        private static GameObject Child(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        public void End()
        {
            if (_start != null) StopCoroutine(_start);
            _start = null;
            _ready = IsPlaced = CanPlace = _floorKnown = false;
            Status = "";
            RestoreLight();
            if (_stage != null)
            {
                _stage.SetParent(null, false);
                _stage.localPosition = Vector3.zero;
                _stage.localRotation = Quaternion.identity;
                _stage.localScale = Vector3.one;
                _stage.gameObject.SetActive(true);
            }
            Release();
            if (Room != null) Room.gameObject.SetActive(false);
            if (_rig != null) _rig.SetActive(false);
        }

        // ---------- поиск пола ----------

        private void Update()
        {
            if (!_ready) return;
            bool tracking = ARSession.state == ARSessionState.SessionTracking;
            ApplyOcclusion();
            Guard(tracking);
            Room.position = new Vector3(Room.position.x, _floorY + _floorShift, Room.position.z);
            _log.Frame(Camera.transform, _guard, Room, _floorY + _floorShift, _planes.trackables.count);
            if (IsPlaced)
            {
                Status = tracking ? "" : "Телефон потерял место: " + WhyLost();
                if (tracking) FollowFloor();
                return;
            }
            CanPlace = tracking && FindFloor();
            Status = !tracking ? "Медленно поводите телефоном по сторонам. " + WhyLost()
                : CanPlace ? "" : "Наведите телефон на пол и медленно поводите им.";
        }

        // ARCore иногда теряет место и «находит» его за несколько метров от настоящего. PoseGuard отменяет такой скачок,
        // а мы сдвигаем начало координат ARCore: камера остаётся там, где человек стоит на самом деле.
        private void Guard(bool tracking)
        {
            Vector3 p = Camera.transform.localPosition;
            Quaternion q = Camera.transform.localRotation, s;
            Turn? sensor = null;
            if (_log.TryReadSensor(out s)) sensor = new Turn(s.x, s.y, s.z, s.w);
            _guard.Frame(Time.unscaledTime, tracking, p.x, p.y, p.z, new Turn(q.x, q.y, q.z, q.w), sensor);
            MoveOrigin();
        }

        private void MoveOrigin()
        {
            _origin.SetPositionAndRotation(new Vector3(_guard.X, _guard.Y, _guard.Z), Quaternion.Euler(0f, _guard.Yaw, 0f));
        }

        public bool Doubt { get { return _ready && _guard.Doubt; } }

        public void Settle(Vector3 aimed, Vector3 real)
        {
            Vector3 d = Room.TransformVector(real - aimed);
            _guard.Settle(d.x, d.z);
            MoveOrigin();
        }

        public void TurnAround(Vector3 pivot, Vector3 aimed, Vector3 real)
        {
            Vector3 a = aimed - pivot, b = real - pivot, p = Room.TransformPoint(pivot);
            float degrees = (Mathf.Atan2(b.x, b.z) - Mathf.Atan2(a.x, a.z)) * Mathf.Rad2Deg;
            _guard.TurnAround(p.x, p.z, Mathf.DeltaAngle(0f, degrees));
            MoveOrigin();
        }

        // Плоскости, которые ARCore нашёл и всё время уточняет. Пол выбирает FloorPick.
        private bool FloorFromPlanes(out float y)
        {
            _found.Clear();
            foreach (ARPlane p in _planes.trackables)
                if (p.alignment == PlaneAlignment.HorizontalUp && p.subsumedBy == null && p.trackingState != TrackingState.None)
                    _found.Add(new FoundPlane(p.transform.position.y, p.size.x * p.size.y));
            return FloorPick.TryChoose(_found, Camera.transform.position.y, out y);
        }

        private bool FindFloor()
        {
            float y;
            if (_lockedFloor.HasValue) { if (_held) CorrectFloor(); return true; }
            if (FloorFromPlanes(out y)) { _floorY = y; _floorKnown = true; return true; }
            if (_floorKnown) return true;   // пол уже находили: можно поднять телефон и нажать кнопку
            var center = new Vector2(Screen.width / 2f, Screen.height / 2f);
            if (!_rays.Raycast(center, _hits, TrackableType.PlaneWithinPolygon | TrackableType.PlaneEstimated)) return false;
            foreach (ARRaycastHit hit in _hits)
            {
                float below = Camera.transform.position.y - hit.pose.position.y;
                if (below < FloorPick.MinBelowPhone || below > FloorPick.MaxBelowPhone) continue;
                _floorY = hit.pose.position.y;
                _floorKnown = true;
                return true;
            }
            return false;
        }

        // Все углы отмечаются на одном и том же полу. Если высота меняется между углами, крестик попадает
        // в разные места, и комната получается перекошенной. Поэтому с первого угла высота заперта.
        public void LockFloor() { if (!_lockedFloor.HasValue) _lockedFloor = _floorY; }

        // Комната уже стоит: ARCore может уточнить пол на несколько сантиметров, но не перескочить на стол или под пол.
        // Большую ошибку человек исправляет сам кнопками «Пол выше» и «Пол ниже».
        private void CorrectFloor()
        {
            float y;
            if (FloorFromPlanes(out y) && Mathf.Abs(y - _lockedFloor.Value) <= FloorCorrection)
                _floorY = Mathf.MoveTowards(_floorY, y, 0.05f * Time.deltaTime);
        }

        private void FollowFloor()
        {
            LockFloor();
            CorrectFloor();
            if (_stage.parent == Room) return;   // высоту держит Room
            Vector3 p = _stage.position;
            p.y = _floorY + _floorShift - _elevation;
            _stage.position = p;
        }

        public float PhoneHeight { get { return Camera == null ? 0f : Camera.transform.position.y - _floorY - _floorShift; } }
        public void MoveFloor(float up) { _floorShift += up; }

        /// <summary>
        /// Луч из середины экрана до уровня пола. Не ждём, пока телефон найдёт пол в самом углу: высота уже известна,
        /// а в углах ARCore плоскость почти никогда не достраивает.
        /// </summary>
        public bool TryAim(out Vector3 point)
        {
            point = Vector3.zero;
            if (!CanPlace || Camera == null) return false;
            Ray ray = Camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0f));
            if (ray.direction.y > -0.05f) return false;   // смотрим почти горизонтально, точность плохая
            float distance = (_floorY + _floorShift - ray.origin.y) / ray.direction.y;
            if (distance <= 0f || distance > 12f) return false;
            point = Room.InverseTransformPoint(ray.GetPoint(distance));
            point.y = 0f;
            return true;
        }

        // ---------- отмеченная комната ----------

        // Комната просто стоит на месте. Якоря ARCore здесь не помогают: когда он теряет место, якорь не двигается,
        // а прыгает сам телефон (видно в записи с Xiaomi 15T от 29 декабря). За этим следит Guard.
        public void Hold() { _held = true; }

        public void Release()
        {
            _held = false;
            _lockedFloor = null;
            if (Room != null) Room.SetPositionAndRotation(new Vector3(0f, _floorY + _floorShift, 0f), Quaternion.identity);
        }

        // ---------- настоящие предметы впереди виртуальных ----------

        public bool CanOcclude
        {
            get
            {
                return _occlusion != null && _occlusion.descriptor != null
                       && _occlusion.descriptor.environmentDepthImageSupported == Supported.Supported;
            }
        }

        public bool Occlude { set { _occlude = value; } }

        private void ApplyOcclusion()
        {
            if (_occlusion == null) return;
            // Глубину включаем один раз и больше не выключаем: ARCore падает вместе с приложением, если выключить её на ходу
            // (Xiaomi 15T, 29 декабря, 18:59). Когда она не нужна, просто не показываем.
            if (_occlude && CanOcclude && _occlusion.requestedEnvironmentDepthMode == EnvironmentDepthMode.Disabled)
                _occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;
            OcclusionPreferenceMode show = _occlude ? OcclusionPreferenceMode.PreferEnvironmentOcclusion : OcclusionPreferenceMode.NoOcclusion;
            if (_occlusion.requestedOcclusionPreferenceMode != show) _occlusion.requestedOcclusionPreferenceMode = show;
        }

        // ---------- свет как в настоящей комнате ----------

        private void SaveLight()
        {
            if (_lightSaved) return;
            Light sun = RenderSettings.sun;
            _ambient = RenderSettings.ambientLight;
            if (sun != null) { _sunIntensity = sun.intensity; _sunColor = sun.color; }
            _brightness = 1f;
            _lightSaved = true;
        }

        private void RestoreLight()
        {
            if (!_lightSaved) return;
            _lightSaved = false;
            RenderSettings.ambientLight = _ambient;
            if (RenderSettings.sun == null) return;
            RenderSettings.sun.intensity = _sunIntensity;
            RenderSettings.sun.color = _sunColor;
        }

        private void MatchLight(ARCameraFrameEventArgs frame)
        {
            if (!_lightSaved || !frame.lightEstimation.averageBrightness.HasValue) return;
            // 0.5 - обычная освещённая комната. Совсем темно не делаем, иначе проекта не видно.
            float target = Mathf.Clamp(frame.lightEstimation.averageBrightness.Value * 2f, 0.55f, 1.15f);
            _brightness = Mathf.Lerp(_brightness, target, 0.05f);
            Color tint = Color.white;
            if (frame.lightEstimation.colorCorrection.HasValue)
            {
                Color c = frame.lightEstimation.colorCorrection.Value;
                float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (max > 0.01f) tint = Color.Lerp(Color.white, new Color(c.r / max, c.g / max, c.b / max), 0.5f);
            }
            RenderSettings.ambientLight = _ambient * tint * _brightness;
            if (RenderSettings.sun == null) return;
            RenderSettings.sun.intensity = _sunIntensity * _brightness;
            RenderSettings.sun.color = _sunColor * tint;
        }

        private static string WhyLost()
        {
            switch (ARSession.notTrackingReason)
            {
                case NotTrackingReason.InsufficientLight: return "Слишком темно.";
                case NotTrackingReason.InsufficientFeatures: return "Наведите на место, где больше деталей.";
                case NotTrackingReason.ExcessiveMotion: return "Двигайте телефон медленнее.";
                case NotTrackingReason.CameraUnavailable: return "Камера занята или нет разрешения.";
                default: return "Подождите немного.";
            }
        }

        // ---------- установка ----------

        private Vector3 Feet { get { Vector3 p = Camera.transform.position; return new Vector3(p.x, _floorY, p.z); } }

        private float ViewYaw
        {
            get
            {
                Vector3 f = Camera.transform.forward;
                if (f.x * f.x + f.z * f.z < 0.01f) f = Camera.transform.up;   // телефон смотрит прямо в пол
                return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            }
        }

        public void Place(Vector3 stand)
        {
            if (!CanPlace || _stage == null) return;
            Quaternion rotation = Quaternion.Euler(0f, ViewYaw, 0f);
            Vector3 origin = Feet - rotation * new Vector3(stand.x, 0f, stand.z);
            _elevation = stand.y;
            _stage.SetParent(null, false);
            _stage.SetPositionAndRotation(new Vector3(origin.x, _floorY + _floorShift - _elevation, origin.z), rotation);
            Shown();
        }

        public void PlaceAt(Vector3 position, float yaw, float elevation)
        {
            if (_stage == null || (!CanPlace && !IsPlaced)) return;
            _elevation = elevation;
            _stage.SetParent(Room, false);
            _stage.localPosition = new Vector3(position.x, -elevation, position.z);
            _stage.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Shown();
        }

        private void Shown()
        {
            _stage.gameObject.SetActive(true);
            IsPlaced = true;
            Status = "";
        }

        public void Lift()
        {
            IsPlaced = false;
            if (_stage == null) return;
            _stage.SetParent(null, true);
            _stage.gameObject.SetActive(false);
        }

        public void StepTo(Vector3 point)
        {
            if (!IsPlaced) return;
            Vector3 shift = Camera.transform.position - _stage.TransformPoint(point);
            shift.y = 0f;
            _stage.position += shift;
        }

        public void Nudge(Vector2 rotate, Vector2 pan)
        {
            if (rotate.x == 0f && pan == Vector2.zero) return;
            float turn = rotate.x * TurnPerScreen;
            Vector3 move = Quaternion.Euler(0f, ViewYaw, 0f) * new Vector3(pan.x, 0f, pan.y) * MetersPerScreen;
            if (IsPlaced && _stage.parent != Room)
            {
                _stage.RotateAround(Camera.transform.position, Vector3.up, turn);
                _stage.position += move;
            }
            else if (_held)
            {
                Room.RotateAround(Camera.transform.position, Vector3.up, turn);
                Room.position += move;
            }
            _guard.ForgetHome();
        }
    }
}
