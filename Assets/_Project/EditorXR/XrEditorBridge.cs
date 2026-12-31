// XR-надстройка над ProjectPreview (B-07, часть 2, FR-103, FR-113).
// ProjectPreview рисует проект и выполняет все действия, он не знает про XR. Этот компонент добавляет только то,
// что зависит от XR Interaction Toolkit: хват предметов и добавленных стен лучом контроллера (выбор и перемещение),
// выбор основных стен, пола и потолка лучом (их можно выбрать и покрасить, но не двигать),
// постановку XR-рига в комнату и точку, возле которой появляются новые предметы.
// B-14: в режиме измерения нажатие триггера на любом элементе ставит точку измерения в месте попадания луча
// (вместо выбора); предметы и перегородки при этом не двигаются.
// B-13: элементы заблокированного слоя лучом не выбираются и не двигаются (точку измерения на них поставить можно);
// предмет группы при переносе лучом тянет за собой всю группу.
// Управления с клавиатуры и кнопок контроллеров здесь нет: все действия - в меню ProjectPreview.
// Кнопки Touch-контроллеров добавим, когда будет гарнитура.
// Все изменения проекта выполняют EditorTools и команды (undo/redo): здесь правил нет.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.EditorXR
{
    public class XrEditorBridge : MonoBehaviour
    {
        [Header("Предпросмотр проекта (если пусто, ищется на этом же объекте или в сцене)")]
        public ProjectPreview preview;

        [Header("XR-риг: перетащить сюда объект XR Origin (XR Rig)")]
        public Transform xrOrigin;

        [Header("Диагностика")]
        [Tooltip("Писать в Console, когда луч наводится на стену или выбирает её (пока проверяем без гарнитуры)")]
        public bool logRayEvents = true;

        [Header("VR-панель меню (создаётся сама при запуске; снимите галочку, если не нужна)")]
        public bool createVrPanel = true;

        private ProjectPreview _preview;
        private bool _rigPlaced;
        private readonly List<Collider> _wallColliders = new List<Collider>();
        private float _nextIgnore;
        private int _lastControllers = -1;
        private readonly HashSet<string> _measureGrabs = new HashSet<string>();   // элементы, «схваченные» в режиме измерения
        private readonly Dictionary<string, Transform> _objectRoots = new Dictionary<string, Transform>();   // id предмета -> его корень в сцене

        // ---------- запуск ----------

        private void Awake()
        {
            _preview = preview != null ? preview : GetComponent<ProjectPreview>();
            if (_preview == null) _preview = FindFirstObjectByType<ProjectPreview>();
            if (_preview == null)
            {
                Debug.LogError("XrEditorBridge: в сцене нет ProjectPreview.");
                enabled = false;
                return;
            }

            _preview.frameCamera = false;   // камерой управляет XR-риг, а не предпросмотр
            _preview.ObjectViewBuilt += OnObjectViewBuilt;
            _preview.WallViewBuilt += OnWallViewBuilt;
            _preview.OpeningViewBuilt += OnOpeningViewBuilt;
            _preview.PlaneViewBuilt += OnPlaneViewBuilt;
            _preview.ViewRebuilt += OnViewRebuilt;
            _preview.ProjectReopened += OnProjectReopened;
            _preview.MixedRealityChanged += OnMixedRealityChanged;

            if (createVrPanel && FindFirstObjectByType<XrMenuPanel>() == null)
            {
                XrMenuPanel panel = new GameObject("VR-панель меню").AddComponent<XrMenuPanel>();
                panel.preview = _preview;
            }
        }

        private void Start()
        {
            // Новые предметы появляются рядом с пользователем: за точку отсчёта берём камеру XR-рига.
            Camera cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
            if (cam != null) _preview.spawnAnchor = cam.transform;
            int rays = AllowRaysToHitTriggers();
            Debug.Log("XrEditorBridge: лучам разрешено попадать в триггеры (стены): компонентов " + rays + ".");
        }

        // Стены не твёрдые (коллайдеры-триггеры, игрок проходит сквозь них), но луч должен их «видеть», чтобы выбрать стену.
        // Свойство называется raycastTriggerInteraction и лежит в разных классах в зависимости от версии XRI, поэтому ищем по имени.
        // Возвращает, у скольких компонентов луча удалось разрешить попадание в триггеры.
        private static int AllowRaysToHitTriggers()
        {
            int changed = 0;
            foreach (MonoBehaviour behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (behaviour == null) continue;
                Type type = behaviour.GetType();
                if (type.Namespace == null || !type.Namespace.StartsWith("UnityEngine.XR.Interaction.Toolkit")) continue;
                PropertyInfo property = type.GetProperty("raycastTriggerInteraction", BindingFlags.Public | BindingFlags.Instance);
                if (property != null && property.PropertyType == typeof(QueryTriggerInteraction) && property.CanWrite)
                {
                    property.SetValue(behaviour, QueryTriggerInteraction.Collide, null);
                    changed++;
                }
            }
            return changed;
        }

        // XR Interaction Toolkit сам собирает коллайдеры интерактивного объекта, но пропускает триггеры.
        // Коллайдеры стен у нас триггеры (стена не твёрдая), поэтому добавляем их в список интерактивного объекта вручную
        // и перерегистрируем объект (выключить и включить), чтобы менеджер взаимодействий узнал о них.
        private static void RegisterTriggerColliders(XRBaseInteractable interactable, GameObject root)
        {
            bool added = false;
            foreach (Collider c in root.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.isTrigger || interactable.colliders.Contains(c)) continue;
                interactable.colliders.Add(c);
                added = true;
            }
            if (added)
            {
                interactable.enabled = false;
                interactable.enabled = true;
            }
        }

        private void Update()
        {
            DragOpening();
            // Пара «контроллер игрока - коллайдер стены» сбрасывается, если выключить и включить контроллер,
            // поэтому исключение из столкновений подтверждаем несколько раз в секунду.
            if (Time.unscaledTime < _nextIgnore) return;
            _nextIgnore = Time.unscaledTime + 0.5f;
            ApplyWallIgnores();
        }

        // Лучи XR Toolkit по умолчанию не видят триггеры, поэтому у стены обычный (не триггерный) коллайдер.
        // Игрока он не задерживает: пара «CharacterController игрока - коллайдер стены» исключена из столкновений.
        private void MakeWallRayVisible(GameObject root)
        {
            foreach (Collider c in root.GetComponentsInChildren<Collider>())
            {
                c.isTrigger = false;
                _wallColliders.Add(c);
            }
            ApplyWallIgnores();
        }

        private void ApplyWallIgnores()
        {
            _wallColliders.RemoveAll(c => c == null);
            CharacterController[] controllers = FindObjectsByType<CharacterController>(FindObjectsSortMode.None);
            foreach (CharacterController cc in controllers)
            {
                if (cc == null || !cc.enabled || !cc.gameObject.activeInHierarchy) continue;
                foreach (Collider c in _wallColliders)
                    if (c != null && c.enabled) Physics.IgnoreCollision(cc, c, true);
            }

            if (controllers.Length != _lastControllers)
            {
                _lastControllers = controllers.Length;
                Debug.Log("XrEditorBridge: стены видны лучу, но не задерживают игрока. Контроллеров персонажа (CharacterController): " + controllers.Length + ".");
            }
        }

        private void OnDestroy()
        {
            if (_preview != null)
            {
                _preview.ObjectViewBuilt -= OnObjectViewBuilt;
                _preview.WallViewBuilt -= OnWallViewBuilt;
                _preview.OpeningViewBuilt -= OnOpeningViewBuilt;
                _preview.PlaneViewBuilt -= OnPlaneViewBuilt;
                _preview.ViewRebuilt -= OnViewRebuilt;
                _preview.ProjectReopened -= OnProjectReopened;
                _preview.MixedRealityChanged -= OnMixedRealityChanged;
            }
        }

        // ---------- хват ----------

        private static XRGrabInteractable MakeGrabbable(GameObject root)
        {
            // Хват: двигаем, не вращаем (поворот делается кнопками меню).
            XRGrabInteractable grab = root.AddComponent<XRGrabInteractable>();
            Rigidbody body = root.GetComponent<Rigidbody>();
            if (body != null) { body.isKinematic = true; body.useGravity = false; }
            grab.movementType = XRBaseInteractable.MovementType.Kinematic;
            grab.throwOnDetach = false;
            grab.trackRotation = false;
            grab.useDynamicAttach = true;
            return grab;
        }

        private void OnObjectViewBuilt(GameObject root, PlacedObject o)
        {
            string id = o.Id;
            Transform visual = root.transform;
            _objectRoots[id] = visual;

            // Заблокированный слой (B-13): предмет не берётся в руку, луч только ставит точку измерения.
            if (!_preview.IsEditable(id))
            {
                XRSimpleInteractable locked = root.AddComponent<XRSimpleInteractable>();
                locked.selectEntered.AddListener(args =>
                {
                    if (TryMeasure(args)) return;
                    _preview.Status = "Предмет нельзя выбрать: " + _preview.LockReason(id);
                });
                return;
            }

            // Закреплённый предмет (колонна): выбирается, но в руку не берётся.
            if (o.Locked)
            {
                XRSimpleInteractable pick = root.AddComponent<XRSimpleInteractable>();
                pick.selectEntered.AddListener(args =>
                {
                    if (TryMeasure(args)) return;
                    _preview.Selection.Select(id);
                    _preview.Status = "Выбрано: " + NameOf(id) + ". Закреплено, сдвинуть нельзя.";
                });
                return;
            }

            XRGrabInteractable grab = MakeGrabbable(root);
            grab.selectEntered.AddListener(args => OnGrabbed(id, "Предмет", args));
            grab.selectExited.AddListener(args => OnReleased(id, visual, false));
        }

        private void OnWallViewBuilt(GameObject root, Wall w)
        {
            string id = w.Id;

            MakeWallRayVisible(root);   // до добавления интерактивного компонента: он собирает коллайдеры при создании

            // Основную стену комнаты можно только выбрать (и покрасить), добавленную перегородку ещё и переносить.
            // Стену заблокированного слоя (B-13) не берём в руку, выбрать её тоже нельзя.
            bool editable = _preview.IsEditable(id) && !_preview.IsGhost(id);   // в MR невидимую стену не берём
            if (WallPlacement.IsRoomBoundaryWall(_preview.Projects.Current, w) || !editable)
            {
                XRSimpleInteractable pick = root.AddComponent<XRSimpleInteractable>();
                RegisterTriggerColliders(pick, root);
                pick.hoverEntered.AddListener(args => LogRay("луч навёлся на стену " + id));
                pick.selectEntered.AddListener(args =>
                {
                    if (TryMeasure(args)) return;
                    if (_preview.IsGhost(id)) { _preview.Status = "В режиме MR стена невидима: её можно только измерять."; return; }
                    if (!_preview.IsEditable(id)) { _preview.Status = "Стену нельзя выбрать: " + _preview.LockReason(id); return; }
                    LogRay("основная стена " + id + " выбрана лучом");
                    _preview.Selection.Select(id);
                    _preview.ClearOpening();   // раньше могло быть выбрано окно на этой же стене
                    _preview.Status = "Выбрана основная стена.";
                });
                return;
            }

            Transform visual = root.transform;
            XRGrabInteractable grab = MakeGrabbable(root);
            RegisterTriggerColliders(grab, root);
            grab.hoverEntered.AddListener(args => LogRay("луч навёлся на перегородку " + id));
            grab.selectEntered.AddListener(args => OnGrabbed(id, "Стена", args));
            grab.selectExited.AddListener(args => OnReleased(id, visual, true));
        }

        // ---------- окна и двери ----------
        // Триггер на окне или двери: короткое нажатие выбирает, повторное по выбранному - открывает или закрывает,
        // а если вести лучом с зажатым триггером, проём едет вдоль стены (окно ещё и по высоте).

        private const float DragStart = 0.06f;   // на сколько метров надо увести луч, чтобы это был перенос, а не нажатие

        private string _dragId;            // проём под зажатым триггером
        private Transform _dragRay, _dragWall;
        private Vector2 _dragFrom;         // где луч коснулся стены в начале: вдоль стены и по высоте
        private float _dragOffset, _dragSill, _placeOffset, _placeSill;
        private bool _dragMoved, _dragWasSelected;

        private void OnOpeningViewBuilt(GameObject view, Opening o)
        {
            string id = o.Id, wallId = o.WallId;
            float offset = o.Offset, sill = o.SillHeight;

            // Чуть толще стены, чтобы луч попадал в проём, а не в коллайдер всей стены.
            BoxCollider box = view.AddComponent<BoxCollider>();
            Wall w = _preview.Projects.Current.Walls.Find(x => x.Id == wallId);
            box.center = new Vector3(0f, o.Height / 2f, 0f);
            box.size = new Vector3(o.Width, o.Height, (w != null ? w.Thickness : 0.2f) + 0.06f);
            _wallColliders.Add(box);   // игрока не задерживает: сквозь дверь можно пройти
            ApplyWallIgnores();

            XRSimpleInteractable pick = view.AddComponent<XRSimpleInteractable>();
            pick.hoverEntered.AddListener(args => LogRay("луч навёлся на проём " + id));
            pick.selectEntered.AddListener(args =>
            {
                if (TryMeasure(args)) return;
                if (!_preview.IsEditable(wallId)) { _preview.Status = "Стену нельзя менять: " + _preview.LockReason(wallId); return; }
                if (_dragId != null) return;   // уже ведут другим контроллером
                _dragWasSelected = _preview.SelectedOpeningId == id;
                _preview.SelectOpening(id);
                _preview.RebuildHolds++;
                _dragId = id;
                _dragRay = args.interactorObject.transform;
                _dragWall = view.transform.parent;
                _dragOffset = _placeOffset = offset;
                _dragSill = _placeSill = sill;
                _dragMoved = false;
                if (!RayOnWall(out _dragFrom)) _dragRay = null;   // луч вдоль стены: только выбор
            });
            pick.selectExited.AddListener(args => { if (_dragId == id) DropOpening(); });
        }

        // Точка, где луч контроллера пересекает плоскость стены (координаты стены: вдоль неё и по высоте).
        private bool RayOnWall(out Vector2 point)
        {
            point = Vector2.zero;
            if (_dragRay == null || _dragWall == null) return false;
            Vector3 from = _dragWall.InverseTransformPoint(_dragRay.position);
            Vector3 dir = _dragWall.InverseTransformDirection(_dragRay.forward);
            if (Mathf.Abs(dir.z) < 0.05f) return false;
            float t = -from.z / dir.z;
            if (t < 0f || t > 30f) return false;
            point = new Vector2(from.x + dir.x * t, from.y + dir.y * t);
            return true;
        }

        private void DragOpening()
        {
            Vector2 now;
            if (_dragId == null || !RayOnWall(out now)) return;
            Vector2 shift = now - _dragFrom;
            if (!_dragMoved && shift.magnitude < DragStart) return;
            _dragMoved = true;
            float offset, sill;
            if (!_preview.DragOpening(_dragId, _dragOffset + shift.x, _dragSill + shift.y, out offset, out sill)) return;
            _placeOffset = offset;
            _placeSill = sill;
        }

        private void DropOpening()
        {
            string id = _dragId;
            _dragId = null;
            _dragRay = null;
            _dragWall = null;
            try
            {
                if (_dragMoved) Do(() => _preview.PlaceOpening(id, _placeOffset, _placeSill));
                else if (_dragWasSelected) _preview.ToggleOpening(id);
                else _preview.Status = "Нажмите ещё раз, чтобы открыть, или ведите лучом с зажатым триггером, чтобы передвинуть.";
            }
            finally
            {
                _preview.RebuildHolds = Math.Max(0, _preview.RebuildHolds - 1);   // после действия: перерисовка будет в следующем кадре
                if (_dragMoved) _preview.RequestRebuild();
            }
        }

        // Пол и потолок: их можно выбрать лучом (и покрасить), двигать их нельзя.
        private void OnPlaneViewBuilt(GameObject go, Room room, string part)
        {
            bool isCeiling = part == EditorSelection.PartCeiling;

            // У пола коллайдер уже есть (на нём стоит риг). У потолка его не было: добавляем, чтобы луч его видел,
            // и исключаем из столкновений с игроком, чтобы потолок никогда не задерживал риг.
            if (isCeiling && go.GetComponent<MeshCollider>() == null)
            {
                MeshFilter filter = go.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) return;
                MeshCollider collider = go.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                _wallColliders.Add(collider);
                ApplyWallIgnores();
            }

            string roomId = room.Id;
            string what = isCeiling ? "потолок" : "пол";
            XRSimpleInteractable pick = go.AddComponent<XRSimpleInteractable>();
            pick.hoverEntered.AddListener(args => LogRay("луч навёлся на " + what));
            pick.selectEntered.AddListener(args =>
            {
                if (_preview.RoomHidden) return;   // открыт экран проектов, от комнаты виден только пол
                if (TryMeasure(args)) return;
                if (!_preview.IsEditable(roomId))
                {
                    _preview.Status = (isCeiling ? "Потолок" : "Пол") + " нельзя выбрать: " + _preview.LockReason(roomId);
                    return;
                }
                LogRay(what + " выбран лучом");
                _preview.Selection.SelectRoomPart(roomId, part);
                _preview.Status = isCeiling ? "Выбран потолок." : "Выбран пол.";
            });
        }

        private void LogRay(string message)
        {
            if (logRayEvents) Debug.Log("XrEditorBridge: " + message + ".");
        }

        // Режим измерения: точка в месте попадания луча. true - точка поставлена или режим включён (выбирать элемент не нужно).
        private bool TryMeasure(SelectEnterEventArgs args)
        {
            if (!_preview.Measure.Active) return false;
            Vector3 point;
            if (!TryGetHitPoint(args, out point))
            {
                _preview.Status = "Измерение: не удалось определить точку попадания луча. Наведите луч на пол, стену или предмет.";
                return true;   // режим измерения включён: элемент всё равно не выбираем
            }
            LogRay("точка измерения " + point.ToString("F3"));
            _preview.MeasureAt(point);
            return true;
        }

        // Точка попадания луча. В XR-риге из Starter Assets стоит Near-Far Interactor, в других ригах - XR Ray Interactor.
        private static bool TryGetHitPoint(SelectEnterEventArgs args, out Vector3 point)
        {
            point = Vector3.zero;
            if (args == null || args.interactorObject == null) return false;

            // 1. Обычный луч (XR Ray Interactor).
            XRRayInteractor ray = args.interactorObject as XRRayInteractor;
            RaycastHit hit;
            if (ray != null && ray.TryGetCurrent3DRaycastHit(out hit)) { point = hit.point; return true; }

            // 2. Near-Far Interactor (и любой луч-кривая): метод TryGetCurveEndPoint. Вызываем по имени, потому что
            //    его сигнатура менялась между версиями XRI. Принимаем только настоящее попадание (ValidCastHit).
            object interactor = args.interactorObject;
            foreach (MethodInfo method in interactor.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name != "TryGetCurveEndPoint") continue;
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(Vector3).MakeByRefType()) continue;
                var values = new object[ps.Length];
                values[0] = Vector3.zero;
                for (int i = 1; i < ps.Length; i++)
                    values[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType == typeof(bool) ? (object)false : null);
                try
                {
                    object result = method.Invoke(interactor, values);
                    bool ok = result is bool ? (bool)result : result != null && result.ToString() == "ValidCastHit";
                    if (ok) { point = (Vector3)values[0]; return true; }
                }
                catch (Exception) { }
                break;
            }

            // 3. Запасной путь: свой луч из контроллера вперёд (попадает и в стены, и в пол).
            Transform origin = args.interactorObject.transform;
            if (origin != null && Physics.Raycast(origin.position, origin.forward, out hit, 30f, ~0, QueryTriggerInteraction.Collide))
            {
                point = hit.point;
                return true;
            }
            return false;
        }

        private void OnGrabbed(string id, string what, SelectEnterEventArgs args)
        {
            _preview.RebuildHolds++;   // пока элемент в руке, сцена не перерисовывается
            if (TryMeasure(args))
            {
                _measureGrabs.Add(id);   // при отпускании не двигаем: элемент вернётся на место
                return;
            }
            _preview.Selection.Select(id);
            _preview.ClearOpening();
            _preview.Status = "Выбрано: " + what + ".";
            if (what == "Предмет") CarryGroup(id);
        }

        // Предмет группы (B-13): на время переноса остальные предметы группы цепляем к нему, чтобы они ехали вместе.
        // После отпускания сцена всё равно перерисовывается по проекту, так что эти связи живут только до перерисовки.
        private void CarryGroup(string id)
        {
            Project p = _preview.Projects.Current;
            Transform held;
            if (p == null || !_objectRoots.TryGetValue(id, out held) || held == null) return;
            List<string> members = GroupRules.MemberIds(p, id);
            if (members.Count < GroupRules.MinMembers) return;
            foreach (string other in members)
            {
                Transform t;
                if (other == id || !_objectRoots.TryGetValue(other, out t) || t == null) continue;
                t.SetParent(held, true);
            }
            _preview.Status = "Выбрана группа (предметов: " + members.Count + ").";
        }

        private void OnReleased(string id, Transform visual, bool isWall)
        {
            try
            {
                if (_measureGrabs.Remove(id)) return;   // это была точка измерения, а не перенос
                Project p = _preview.Projects.Current;
                if (p == null || visual == null || _preview.Tools == null || _preview.ViewRoot == null) return;

                Vector3 local = _preview.ViewRoot.InverseTransformPoint(visual.position);

                if (isWall)
                {
                    Wall wall = p.Walls.Find(x => x.Id == id);
                    if (wall == null) return;
                    // Корень стены стоит в её середине на нулевой высоте: считаем, на сколько его сдвинули.
                    float wx = local.x - (wall.A.X + wall.B.X) / 2f;
                    float wz = local.z - (wall.A.Z + wall.B.Z) / 2f;
                    if (wx * wx + wz * wz < 0.02f * 0.02f) { _preview.Status = "Выбрана стена."; return; }
                    Do(() => Report(_preview.Tools.MoveBy(id, wx, wz)));
                    return;
                }

                PlacedObject o = p.Objects.Find(x => x.Id == id);
                if (o == null) return;
                float dx = local.x - o.Position.X;
                float dy = local.y - o.Position.Y;
                float dz = local.z - o.Position.Z;
                if (dx * dx + dy * dy + dz * dz < 0.02f * 0.02f)
                {
                    // Предмет почти не сдвинули: считаем это просто выбором, в историю ничего не пишем.
                    _preview.Status = "Выбран: " + NameOf(id) + ".";
                    return;
                }

                // Высоту передаём для предметов на стене (картину можно перевесить выше или ниже), остальным она не нужна.
                float mountHeight = local.y - _preview.RoomElevation;
                Do(() => Report(_preview.Tools.MoveTo(id, new PlanPoint(local.x, local.z), mountHeight)));
            }
            finally
            {
                _preview.RebuildHolds = Math.Max(0, _preview.RebuildHolds - 1);
                _preview.RequestRebuild();   // при отказе элемент вернётся на прежнее место
            }
        }

        private void Do(Action action)
        {
            try
            {
                _preview.ApplyReality();
                action();
            }
            catch (Exception ex)
            {
                _preview.Status = "Ошибка: " + ex.Message;
                Debug.LogError(ex);
            }
        }

        private void Report(ToolResult r)
        {
            _preview.ShowResult(r);   // при пересечении с реальным объектом редактор спросит «Оставить / Вернуть»
        }

        private string NameOf(string objectId)
        {
            Project p = _preview.Projects.Current;
            PlacedObject o = p == null ? null : p.Objects.Find(x => x.Id == objectId);
            if (o == null) return "?";
            CatalogItem item = _preview.Catalog != null ? _preview.Catalog.GetItem(o.CatalogId) : null;
            return item != null ? item.Name : o.CatalogId;
        }

        // ---------- XR-риг ----------

        private void OnViewRebuilt() { PlaceRig(); }

        // Проект создан или открыт заново (например, другая комната): ставим риг в новое помещение.
        private void OnProjectReopened()
        {
            _rigPlaced = false;
            PlaceRig();
        }

        // Положение рига до того, как мост первый раз переставил его в VR. В MR риг должен стоять именно так:
        // XR Origin задаёт, где реальная комната в координатах Unity, и любой его сдвиг сдвигает весь проект
        // относительно настоящих стен (раньше из-за этого «выкидывало из комнаты» и слетала калибровка).
        private bool _rigHomeSaved;
        private Vector3 _rigHomePosition;
        private Quaternion _rigHomeRotation;

        private void OnMixedRealityChanged(bool mr)
        {
            if (mr) RestoreRigHome();
            else { _rigPlaced = false; PlaceRig(); }
        }

        private void RestoreRigHome()
        {
            if (!_rigHomeSaved || xrOrigin == null) return;
            CharacterController cc = xrOrigin.GetComponent<CharacterController>();
            bool wasEnabled = cc != null && cc.enabled;
            if (wasEnabled) cc.enabled = false;
            xrOrigin.SetPositionAndRotation(_rigHomePosition, _rigHomeRotation);
            if (wasEnabled) cc.enabled = true;
            _rigHomeSaved = false;   // риг снова на месте; если A потом поправит его (WorldLock), это и будет «дом»
            Debug.Log("[B XR] MR: риг возвращён на место реальной комнаты");
        }

        private void PlaceRig()
        {
            if (_rigPlaced || xrOrigin == null) return;
            // MR: игрок стоит в настоящей комнате, переставлять его нельзя, проект сам встаёт по стенам (привязка A).
            if (_preview.MixedReality) { _rigPlaced = true; return; }

            float minX, maxX, minZ, maxZ;
            if (!_preview.TryGetRoomBounds(out minX, out maxX, out minZ, out maxZ)) return;

            // Встаём в комнате внутри контура, лицом по оси Z.
            Project p = _preview.Projects.Current;
            PlanPoint c = PlanGeometry.InteriorPoint(p.Rooms[0].Boundary);
            Vector3 target = _preview.transform.TransformPoint(new Vector3(c.X, _preview.RoomElevation, c.Z));

            // Контроллер персонажа на риге иногда игнорирует прямую смену позиции, поэтому на миг выключаем его.
            if (!_rigHomeSaved)
            {
                _rigHomeSaved = true;
                _rigHomePosition = xrOrigin.position;
                _rigHomeRotation = xrOrigin.rotation;
            }
            CharacterController cc = xrOrigin.GetComponent<CharacterController>();
            bool wasEnabled = cc != null && cc.enabled;
            if (wasEnabled) cc.enabled = false;
            xrOrigin.position = target;
            xrOrigin.rotation = _preview.transform.rotation;
            if (wasEnabled) cc.enabled = true;
            ApplyWallIgnores();

            _rigPlaced = true;
        }
    }
}
