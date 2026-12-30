// Приложение для телефона (A-14, FR-302, FR-305, FR-307). Шаг 1: просмотр проекта без камеры.
//  - список проектов: те же файлы, что создаёт редактор в очках (папка Projects), плюс файлы из папки обмена Exchange;
//  - вид сверху: комната как кукольный домик, ближние стены прячутся;
//  - вид изнутри: стоим в комнате, касание пола - перейти туда;
//  - варианты планировки, слои, сведения о предмете по касанию.
//  - «Вокруг меня» (AR): проект стоит вокруг человека в настоящем размере, телефон - окно в него. Этот режим
//    есть только в проекте Phone (там подключён ARCore), см. IArView.
// Проект здесь не меняется и не сохраняется.
//
// Компонент ставится на пустой объект пустой сцены (меню XR Interior -> Телефон), остальное он создаёт сам.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.UI;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Mobile
{
    [DisallowMultipleComponent]
    public sealed partial class MobileApp : MonoBehaviour
    {
        private const float OrbitFov = 50f, InsideFov = 70f, EyeHeight = 1.6f;
        private const string ExampleResource = "bim/google_lab";

        private enum Panel { None, Variants, Layers, Info }

        private Camera _camera;
        private CatalogService _catalog;
        private ProjectService _projects;
        private ProjectSceneView _view;
        private readonly PointerGestures _gestures = new PointerGestures();
        private readonly OrbitView _orbit = new OrbitView();
        private readonly HashSet<string> _hidden = new HashSet<string>();

        private Project _project;
        private bool _inside;
        private IArView _ar;          // есть только там, где подключён AR
        private bool _inAr, _adjusting;
        private string _arShown;      // что сейчас написано на панели AR
        private Transform _stage;     // на нём стоит проект; в AR его двигают вместе со всем содержимым
        private Vector3 _eye, _eyeTarget;
        private float _yaw, _pitch;
        private Panel _panel;
        private string _selectedId, _message = "";

        private RectTransform _safe, _list, _listContent, _top, _bottom, _popup;
        private Rect _safeArea;
        private float _aspect;

        private static string ExampleFolder { get { return Path.Combine(Application.temporaryCachePath, "Example"); } }

        private string Folder(string name) { return Path.Combine(Application.persistentDataPath, name); }

        // ---------- запуск ----------

        private void Awake()
        {
            Application.targetFrameRate = 60;
            _projects = new ProjectService(new ProjectStorage(Folder("Projects")));
            try { _catalog = CatalogLoader.Load(); }
            catch (Exception ex) { Debug.LogError("[Телефон] каталог не загружен: " + ex.Message); }
            _projects.ScanCatalog = _catalog;
            _view = new ProjectSceneView(_catalog);
            _stage = new GameObject("Сцена проекта").transform;
            if (ArProvider.Create != null) _ar = ArProvider.Create();
            BuildWorld();
            BuildUi();
            ShowList();
        }

        private void OnEnable() { _gestures.Enable(); }
        private void OnDisable() { _gestures.Disable(); }

        private void BuildWorld()
        {
            _camera = Camera.main;
            if (_camera == null)
            {
                _camera = new GameObject("Камера").AddComponent<Camera>();
                _camera.tag = "MainCamera";
            }
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.80f, 0.85f, 0.88f);
            _camera.nearClipPlane = 0.05f;
            _camera.farClipPlane = 300f;

            var sun = new GameObject("Свет").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.8f;   // ярче - белые столы становятся сплошным белым пятном
            RenderSettings.sun = sun;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.50f, 0.51f, 0.54f);
        }

        private void BuildUi()
        {
            if (EventSystem.current == null)
            {
                var events = new GameObject("EventSystem");
                events.AddComponent<EventSystem>();
                events.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            var canvasObject = new GameObject("Интерфейс");
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            // Экран списка закрывает всё, включая вырез; содержимое - внутри безопасной зоны.
            _list = MobileUi.Rect("Список", canvasObject.transform);
            MobileUi.Stretch(_list);
            _list.gameObject.AddComponent<Image>().color = MobileUi.Night;

            _safe = MobileUi.Rect("Безопасная зона", canvasObject.transform);
            MobileUi.Stretch(_safe);
            _listContent = BuildScroll(_safe);
            _top = MobileUi.Bar("Верх", _safe, true, 0f, MobileUi.Card);
            _bottom = MobileUi.Bar("Низ", _safe, false, 0f, MobileUi.Card);
            _popup = MobileUi.Bar("Панель", _safe, false, 170f, MobileUi.Card);
            BuildCrosshair(canvasObject.transform);
        }

        private static RectTransform BuildScroll(Transform parent)
        {
            RectTransform view = MobileUi.Rect("Прокрутка", parent);
            MobileUi.Stretch(view);
            view.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.004f);   // чтобы список ловил пальцы
            view.gameObject.AddComponent<RectMask2D>();
            RectTransform content = MobileUi.Rect("Содержимое", view);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            MobileUi.Column(content, 40, 28f);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.scrollSensitivity = 40f;
            return content;
        }

        // ---------- список проектов ----------

        private void ShowList()
        {
            LeaveAr();
            _project = null;
            _view.Clear();
            SetScreen(true);
            MobileUi.Clear(_listContent);
            MobileUi.Label(_listContent, "Мои проекты", 64, Color.white, FontStyle.Bold);
            if (_message.Length > 0) MobileUi.Label(_listContent, _message, 34, MobileUi.AccentText);

            IReadOnlyList<ProjectInfo> projects = _projects.ListProjects();
            if (projects.Count == 0)
                MobileUi.Label(_listContent, "Пока пусто. Откройте пример или перенесите проект из очков.", 38, MobileUi.Dim);
            foreach (ProjectInfo info in projects)
            {
                string id = info.Id;
                RectTransform card = MobileUi.Rect("Проект", _listContent);
                MobileUi.Skin(card, MobileUi.Card);
                MobileUi.Column(card, 28, 14f);
                MobileUi.Label(card, info.Name, 44, Color.white, FontStyle.Bold);
                MobileUi.Label(card, SourceName(info.Source) + " · " + info.UpdatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), 32, MobileUi.Dim);
                OpenButtons(card, ar => Open(id, ar));
            }

            RectTransform example = MobileUi.Rect("Пример", _listContent);
            MobileUi.Skin(example, MobileUi.Card);
            MobileUi.Column(example, 28, 14f);
            MobileUi.Label(example, "Google Lab", 44, Color.white, FontStyle.Bold);
            MobileUi.Label(example, "Пример, всегда под рукой", 32, MobileUi.Dim);
            OpenButtons(example, OpenExample);

            MobileUi.Button(_listContent, "Загрузить файлы из папки обмена", ImportFiles);
            MobileUi.Label(_listContent, "Файл проекта из очков положите в папку:\n" + Folder("Exchange"), 28, MobileUi.Dim);
        }

        private void OpenButtons(Transform card, Action<bool> open)
        {
            RectTransform row = MobileUi.Row(card);
            if (_ar != null) MobileUi.Button(row, "Вокруг меня", () => open(true), true, 100f);
            MobileUi.Button(row, "Просмотр", () => open(false), _ar == null, 100f);
        }

        private static string SourceName(ProjectSource s)
        {
            return s == ProjectSource.Scan ? "По скану комнаты" : s == ProjectSource.Bim ? "Из модели здания" : "По шаблону";
        }

        private void ImportFiles()
        {
            int loaded = 0, bad = 0;
            try
            {
                Directory.CreateDirectory(Folder("Exchange"));
                foreach (ExchangeFileInfo f in ProjectExchange.ListFolder(Folder("Exchange")))
                {
                    if (!f.IsReadable) { bad++; continue; }
                    try { _projects.Import(f.Path, ImportMode.UpdateIfNewer); loaded++; }
                    catch (ProjectFormatException ex) { bad++; Debug.LogWarning("[Телефон] " + f.FileName + ": " + ex.Message); }
                }
                _message = loaded + bad == 0 ? "В папке обмена нет файлов." : "Проверено файлов: " + loaded + (bad > 0 ? ", не читаются: " + bad : "") + ".";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _message = "Не получилось: " + ex.Message; }
            ShowList();
        }

        // Пример строится из описания BIM-модели во временной папке: в список проектов он не попадает.
        private void OpenExample(bool ar)
        {
            try
            {
                var asset = Resources.Load<TextAsset>(ExampleResource);
                if (asset == null) throw new ProjectFormatException("пример не найден в приложении.");
                if (Directory.Exists(ExampleFolder)) Directory.Delete(ExampleFolder, true);
                var temp = new ProjectService(new ProjectStorage(ExampleFolder));
                Show(BimProjectBuilder.CreateFromBim(temp, "Google Lab (пример)", BimModel.FromJson(asset.text), _catalog), ar);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void Open(string id, bool ar)
        {
            try { Show(_projects.Load(id), ar); }
            catch (Exception ex) { Fail(ex); }
        }

        private void Fail(Exception ex)
        {
            Debug.LogWarning("[Телефон] проект не открылся: " + ex);
            _message = "Проект не открылся: " + ex.Message;
            ShowList();
        }

        // ---------- просмотр ----------

        private void Show(Project project, bool ar)
        {
            _message = "";
            _project = project;
            _selectedId = null;
            _panel = Panel.None;
            _inside = false;
            _hidden.Clear();
            foreach (string layer in LayerRules.ListLayers(project))
                if (!LayerRules.IsVisible(project, layer)) _hidden.Add(layer);
            SetScreen(false);
            Draw();
            FitCamera();
            if (ar) EnterAr(); else RefreshBars();
        }

        // В AR без стен виден настоящий пол, а не нарисованный.
        private void Draw()
        {
            bool fitted = _inAr && _room != null;   // стены настоящие, из проекта - только мебель, которая поместилась
            var hidden = new HashSet<string>(_hidden);
            if (fitted) hidden.Add(LayerIds.Architecture);
            bool onlyFurniture = _inAr && hidden.Contains(LayerIds.Architecture);
            _view.Show(_project, hidden, _stage, !onlyFurniture, fitted ? _room : null, _inAr && _skyInWindows);
            // С виртуальными стенами настоящие предметы впереди не нужны: своя комната закрыла бы всю лабораторию.
            if (_inAr) _ar.Occlude = onlyFurniture && _realInFront;
        }

        // ---------- AR ----------

        private void EnterAr()
        {
            if (_ar == null || _inAr || _project.Rooms.Count == 0) { RefreshBars(); return; }
            _inAr = true;
            _inside = _adjusting = false;
            _camera.gameObject.SetActive(false);
            StopAlign();
            _fits.Clear();
            _room = null;
            _job = null;
            _alignMessage = null;
            _ar.Begin(_stage);
            Draw();
            RefreshBars();
        }

        private void LeaveAr()
        {
            if (!_inAr) return;
            _inAr = _adjusting = false;
            _job = null;
            StopAlign();
            _ar.End();
            _camera.gameObject.SetActive(true);
        }

        private void BackFromAr()
        {
            LeaveAr();
            Draw();
            RefreshBars();
        }

        // Человек оказывается в середине комнаты и смотрит вдоль неё.
        private void StandInRoom()
        {
            Room room = _project.Rooms[0];
            PlanPoint c = PlanGeometry.InteriorPoint(room.Boundary);
            _fits.Clear();
            if (_room != null) { _room = null; Draw(); }
            _ar.Place(new Vector3(c.X, room.Elevation, c.Z));
            RefreshBars();
        }

        private string ArState() { return _ar.Status + "|" + _ar.CanPlace + "|" + _ar.IsPlaced + "|" + _ar.CanOcclude + "|" + _ar.Doubt + "|" + _step + _corners.Count + (_job != null); }

        private void FitCamera()
        {
            _aspect = _camera.aspect;
            if (_project.Rooms.Count == 0) { _orbit.Fit(-3f, 3f, -3f, 3f, 0f, 2.7f, OrbitFov, _aspect); return; }
            Room room = _project.Rooms[0];
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(room.Boundary, out minX, out maxX, out minZ, out maxZ);
            _orbit.Fit(minX, maxX, minZ, maxZ, room.Elevation, room.Height, OrbitFov, _aspect);
        }

        private void ToggleInside()
        {
            if (!_inside && _project.Rooms.Count == 0) return;
            _inside = !_inside;
            if (_inside)
            {
                Room room = _project.Rooms[0];
                PlanPoint c = PlanGeometry.InteriorPoint(room.Boundary);
                _eye = _eyeTarget = new Vector3(c.X, room.Elevation + EyeHeight, c.Z);
                _yaw = _orbit.Yaw;
                _pitch = 10f;
            }
            RefreshBars();
        }

        private void Update()
        {
            ApplySafeArea();
            RemoveHeadsetSimulator();
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && _project != null)
            {
                if (_inAr) BackFromAr(); else ShowList();   // кнопка «Назад» на Android приходит как Escape
                return;
            }
            if (_project == null) return;
            if (Mathf.Abs(_camera.aspect - _aspect) > 0.05f) FitCamera();   // экран повернули

            _gestures.Read();
            if (_inAr)
            {
                if (_arShown != ArState()) RefreshBars();
                UpdateFix();
                UpdateAlign();
                UpdateJob();
                UpdateOutline();
                if (_moveRoom) _ar.Nudge(_gestures.Rotate, _gestures.Pan);
                if (!_ar.IsPlaced || _fixing) return;
                _view.UpdateCutaway(Vector3.zero, false);
                if (_adjusting) _ar.Nudge(_gestures.Rotate, _gestures.Pan);
                else if (_gestures.Tapped) Tap(_gestures.TapPosition);
                return;
            }
            if (_inside) MoveInside(); else MoveAround();
            _view.UpdateCutaway(_camera.transform.position, !_inside);
            if (_gestures.Tapped) Tap(_gestures.TapPosition);
        }

        private void MoveAround()
        {
            _orbit.Rotate(_gestures.Rotate.x * 220f, -_gestures.Rotate.y * 160f);
            _orbit.Pan(_gestures.Pan.x, _gestures.Pan.y, OrbitFov);
            _orbit.Zoom(_gestures.Zoom);
            Vec3 p = _orbit.Position;
            _camera.fieldOfView = OrbitFov;
            // Чем дальше ближняя граница камеры, тем точнее глубина: иначе издалека мерцают экран и рамка телевизора.
            _camera.nearClipPlane = Mathf.Clamp(_orbit.Distance * 0.05f, 0.05f, 0.5f);
            _camera.transform.SetPositionAndRotation(new Vector3(p.X, p.Y, p.Z), Quaternion.Euler(_orbit.Pitch, _orbit.Yaw, 0f));
        }

        private void MoveInside()
        {
            _yaw -= _gestures.Rotate.x * InsideFov * 1.2f;   // картинка едет за пальцем
            _pitch = Mathf.Clamp(_pitch + _gestures.Rotate.y * InsideFov * 1.2f, -80f, 80f);
            _eye = Vector3.MoveTowards(_eye, _eyeTarget, Time.deltaTime * Mathf.Max(3f, Vector3.Distance(_eye, _eyeTarget) * 3f));
            _camera.fieldOfView = InsideFov;
            _camera.nearClipPlane = 0.05f;
            _camera.transform.SetPositionAndRotation(_eye, Quaternion.Euler(_pitch, _yaw, 0f));
        }

        private void Tap(Vector2 screen)
        {
            Physics.SyncTransforms();   // стены могли спрятаться в этом же кадре
            RaycastHit hit;
            ProjectElement element = Physics.Raycast((_inAr ? _ar.Camera : _camera).ScreenPointToRay(screen), out hit, 300f)
                ? hit.collider.GetComponentInParent<ProjectElement>() : null;
            if (element != null && element.IsFloor && _inAr)
            {
                if (_room == null) _ar.StepTo(_stage.InverseTransformPoint(hit.point));   // своя комната меньше лаборатории: шагаем касанием
                return;
            }
            if (element != null && element.IsFloor && _inside)
            {
                _eyeTarget = new Vector3(hit.point.x, _eye.y, hit.point.z);
                return;
            }
            _selectedId = element != null && !element.IsFloor ? element.Id : null;
            _view.Select(_selectedId);
            if (_selectedId != null) _panel = Panel.Info;
            else if (_panel == Panel.Info) _panel = Panel.None;
            RefreshBars();
        }

        // ---------- панели ----------

        private void SetScreen(bool list)
        {
            _list.gameObject.SetActive(list);
            _listContent.parent.gameObject.SetActive(list);
            _top.gameObject.SetActive(!list);
            _bottom.gameObject.SetActive(!list);
            _popup.gameObject.SetActive(false);
        }

        private void RefreshBars()
        {
            MobileUi.Clear(_top);
            RectTransform head = MobileUi.Row(_top);
            head.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;   // ширину делит только название
            var back = MobileUi.Button(head, "Назад", ShowList, false, 90f).GetComponent<LayoutElement>();
            back.preferredWidth = 200f;
            back.flexibleWidth = 0f;
            MobileUi.Label(head, _project.Name, 42, Color.white, FontStyle.Bold).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            MobileUi.Clear(_bottom);
            if (_inAr) { FillArBar(); return; }
            RectTransform row = MobileUi.Row(_bottom);
            MobileUi.Button(row, _inside ? "Сверху" : "Войти", ToggleInside);
            MobileUi.Button(row, "Варианты", () => Toggle(Panel.Variants), _panel == Panel.Variants);
            MobileUi.Button(row, "Слои", () => Toggle(Panel.Layers), _panel == Panel.Layers);

            if (_ar != null && _project.Rooms.Count > 0) MobileUi.Button(_bottom, "Вокруг меня (AR)", EnterAr, true);
            FillPopup();
        }

        private void FillArBar()
        {
            _arShown = ArState();
            if (_ar.Status.Length > 0) MobileUi.Label(_bottom, _ar.Status, 36, MobileUi.AccentText, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = null;
            if (_step != Step.None || _fixing) { FillAlignBar(); FillPopup(); return; }
            if (_ar.Doubt && _room != null && _ar.IsPlaced)
                MobileUi.Button(_bottom, "Телефон терял место. Мебель съехала? Вернуть", StartFix, true);
            if (!string.IsNullOrEmpty(_alignMessage) && !_ar.IsPlaced)
                MobileUi.Label(_bottom, _alignMessage, 34, MobileUi.AccentText, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_ar.CanPlace && !_ar.IsPlaced && _job == null)
            {
                RectTransform place = MobileUi.Row(_bottom);
                MobileUi.Button(place, "Под мою комнату", () => StartAlign(true), true);
                MobileUi.Button(place, "Войти внутрь", StandInRoom);
                MobileUi.Button(_bottom, "Проверить точность телефона", StartCheck);
            }
            if (_room != null && _ar.IsPlaced) FillRoomRows();
            if (_adjusting && _ar.IsPlaced) FillAdjustRows();
            RectTransform row = MobileUi.Row(_bottom);
            if (_ar.IsPlaced)
            {
                MobileUi.Button(row, "Варианты", () => Toggle(Panel.Variants), _panel == Panel.Variants);
                MobileUi.Button(row, "Слои", () => Toggle(Panel.Layers), _panel == Panel.Layers);
                MobileUi.Button(row, _adjusting ? "Готово" : "Подвинуть", () => { _adjusting = !_adjusting; RefreshBars(); }, _adjusting);
            }
            MobileUi.Button(row, "Просмотр", BackFromAr);
            FillPopup();
        }

        // Панель стоит сразу над нижней полосой, а её высота бывает разной.
        private void FillPopup()
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_bottom);
            _popup.anchoredPosition = new Vector2(0f, _bottom.rect.height + 28f);   // 16 - отступ нижней панели от края, 12 - промежуток
            _popup.gameObject.SetActive(_panel != Panel.None);
            MobileUi.Clear(_popup);
            if (_panel == Panel.Variants) FillVariants();
            else if (_panel == Panel.Layers) FillLayers();
            else if (_panel == Panel.Info) FillInfo();
        }

        private void Toggle(Panel panel)
        {
            _panel = _panel == panel ? Panel.None : panel;
            _selectedId = null;
            _view.Select(null);
            RefreshBars();
        }

        private void FillVariants()
        {
            MobileUi.Label(_popup, "Варианты планировки", 40, Color.white, FontStyle.Bold);
            foreach (Variant v in _project.Variants)
            {
                string id = v.Id;
                MobileUi.Button(_popup, v.Name, () => OpenVariant(id), id == _project.ActiveVariantId);
            }
        }

        // Меняется только копия проекта в памяти телефона, файл остаётся прежним.
        private void OpenVariant(string id)
        {
            if (id == _project.ActiveVariantId) return;
            new SwitchVariantCommand(id).Execute(_project);
            if (_inAr && (_room != null || _job != null)) FitRoom();
            Redraw();
        }

        private void FillLayers()
        {
            MobileUi.Label(_popup, "Что показывать", 40, Color.white, FontStyle.Bold);
            foreach (string layer in LayerRules.ListLayers(_project))
            {
                string id = layer;
                if (_inAr && _room != null && id == LayerIds.Architecture) continue;   // стены здесь настоящие
                bool visible = !_hidden.Contains(id);
                MobileUi.Button(_popup, LayerIds.NameOf(id) + (visible ? ": видно" : ": скрыто"), () =>
                {
                    if (!_hidden.Remove(id)) _hidden.Add(id);
                    Redraw();
                }, visible);
            }
            bool walls = _room == null && !_hidden.Contains(LayerIds.Architecture);
            if (_inAr && walls)
                MobileUi.Button(_popup, _skyInWindows ? "За окнами: небо" : "За окнами: настоящая комната", () =>
                {
                    _skyInWindows = !_skyInWindows;
                    Redraw();
                }, _skyInWindows);
            if (_inAr && _ar.CanOcclude && !walls)
                MobileUi.Button(_popup, _realInFront ? "Мебель прячется за настоящим: да" : "Мебель прячется за настоящим: нет", () =>
                {
                    _realInFront = !_realInFront;
                    Redraw();
                }, _realInFront);
        }

        private void FillInfo()
        {
            PlacedObject o = _project.Objects.Find(x => x.Id == _selectedId);
            if (o == null) { _popup.gameObject.SetActive(false); return; }
            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            MobileUi.Label(_popup, item != null ? item.Name : o.CatalogId, 46, Color.white, FontStyle.Bold);
            if (item != null)
                MobileUi.Label(_popup, "Ширина " + M(item.Size.X * o.Scale.X) + ", глубина " + M(item.Size.Z * o.Scale.Z)
                    + ", высота " + M(item.Size.Y * o.Scale.Y), 36, MobileUi.Dim);
            string id = MaterialRules.GetMaterialId(_project, o.Id, MaterialSlots.Surface);
            MaterialInfo material = id != null && _catalog != null ? _catalog.GetMaterial(id) : null;
            MobileUi.Label(_popup, "Материал: " + (material != null ? material.Name : "как в модели"), 36, MobileUi.Dim);
            MobileUi.Label(_popup, o.State == ElementState.Existing ? "Уже есть в помещении" : "Добавлено в проекте", 36, MobileUi.AccentText);
        }

        private static string M(float v) { return Mathf.Abs(v).ToString("0.00") + " м"; }

        private void Redraw()
        {
            _selectedId = null;
            Draw();
            RefreshBars();
        }

        // В редакторе Unity симулятор очков (XR Interaction Simulator) запускается сам в любой сцене и забирает мышь.
        // На телефоне он не нужен. В сборке этого кода нет.
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        private void RemoveHeadsetSimulator()
        {
            if (Time.frameCount % 10 != 0 || Time.timeSinceLevelLoad > 5f) return;
            foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
            {
                if (b == null) continue;
                string type = b.GetType().Name;
                if (type != "XRInteractionSimulator" && type != "XRDeviceSimulator") continue;
                Destroy(b.transform.root.gameObject);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        // Вырез камеры и полоска жестов не должны закрывать кнопки.
        private void ApplySafeArea()
        {
            Rect area = Screen.safeArea;
            if (area == _safeArea || Screen.width <= 0 || Screen.height <= 0) return;
            _safeArea = area;
            _safe.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            _safe.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
        }
    }
}
