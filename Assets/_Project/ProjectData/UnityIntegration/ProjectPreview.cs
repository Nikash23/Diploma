// Наглядный предпросмотр и тестовый редактор проекта в Unity (нажать Play). Рисует комнату, потолок, стены, проёмы,
// предметы и светильники простыми цветными блоками и даёт меню для проверки команд, материалов, undo/redo и сохранения.
// Это инструмент проверки, не часть приложения: готовый интерфейс сделает роль C. Работает в отдельной сцене.
//
// Меню действует на ВЫБРАННЫЙ элемент (предмет, стена, пол или потолок), выбранное отмечено жёлтым маркером.
// Все действия выполняют EditorTools и команды (undo/redo); здесь правил размещения нет.
// Меню описано один раз списком блоков (MenuModel, собирается в BuildMenu), а рисуют его экранное меню OnGUI и
// VR-панель (XrMenuPanel из сборки EditorXR): кнопки на экране и в шлеме всегда одинаковы.
// Кнопки не меняют проект прямо при отрисовке: нажатие запоминается и выполняется в Update (так Unity не путает
// элементы меню между отрисовками).

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview : MonoBehaviour
    {
        public enum PreviewSource { NewTemplateRoom, ControlProject }

        [Header("Что показать")]
        public PreviewSource source = PreviewSource.NewTemplateRoom;

        [Header("Помещение (для NewTemplateRoom), размеры в метрах. Меняются и в меню «Комната».")]
        public RoomTemplate template = RoomTemplate.Rectangular;
        public float rectWidth = 8f;
        public float rectDepth = 6f;
        public float lWidth = 10f;
        public float lDepth = 8f;
        public float lCutWidth = 4f;
        public float lCutDepth = 3f;
        public float roomHeight = 2.7f;
        public float corridorLength = 12f;
        public float corridorWidth = 2.5f;

        [Header("Экранное меню (старое). Основное меню теперь VR-панель XrMenuPanel; включайте это только для сцены без XR")]
        public bool showScreenMenu = false;

        [Header("Потолок (его можно скрыть кнопкой в меню «Комната»)")]
        public bool showCeiling = true;

        // Условные цвета материалов: настоящие текстуры сделает C, здесь важно лишь видеть, что материал сменился.
        private static readonly Dictionary<string, Color> MaterialColors = new Dictionary<string, Color>
        {
            { "mat_wood_oak_01", new Color(0.78f, 0.58f, 0.32f) },
            { "mat_wood_walnut_01", new Color(0.36f, 0.22f, 0.12f) },
            { "mat_laminate_grey_01", new Color(0.62f, 0.62f, 0.60f) },
            { "mat_tile_white_01", new Color(0.93f, 0.95f, 0.96f) },
            { "mat_tile_dark_01", new Color(0.18f, 0.20f, 0.24f) },
            { "mat_carpet_grey_01", new Color(0.45f, 0.45f, 0.50f) },
            { "mat_concrete_01", new Color(0.55f, 0.56f, 0.57f) },
            { "mat_paint_white_01", new Color(0.97f, 0.97f, 0.95f) },
            { "mat_paint_beige_01", new Color(0.90f, 0.82f, 0.66f) },
            { "mat_paint_grey_01", new Color(0.66f, 0.68f, 0.70f) },
            { "mat_paint_blue_01", new Color(0.30f, 0.52f, 0.85f) },
            { "mat_brick_01", new Color(0.70f, 0.30f, 0.22f) },
            { "mat_plaster_01", new Color(0.88f, 0.86f, 0.82f) },
            { "mat_ceiling_white_01", new Color(1f, 1f, 1f) },
            { "mat_fabric_grey_01", new Color(0.55f, 0.58f, 0.62f) },
            { "mat_leather_black_01", new Color(0.10f, 0.09f, 0.09f) },
            { "mat_metal_01", new Color(0.75f, 0.77f, 0.80f) },
            { "mat_glass_01", new Color(0.65f, 0.85f, 0.95f) },
            { "mat_wood_door_01", new Color(0.50f, 0.34f, 0.18f) },
            // Текстурные материалы C: цвет - на случай, если текстуры ещё не импортированы (ContentLibrary).
            { "mat_tex_metal_01", new Color(0.62f, 0.64f, 0.66f) },
            { "mat_tex_metal_02", new Color(0.55f, 0.56f, 0.58f) },
            { "mat_tex_metal_03", new Color(0.70f, 0.68f, 0.64f) },
            { "mat_tex_metal_04", new Color(0.45f, 0.46f, 0.48f) },
            { "mat_tex_plastic_01", new Color(0.92f, 0.92f, 0.90f) },
            { "mat_tex_plastic_02", new Color(0.20f, 0.20f, 0.22f) },
            { "mat_tex_plastic_03", new Color(0.80f, 0.30f, 0.25f) },
            { "mat_tex_plastic_04", new Color(0.30f, 0.45f, 0.70f) },
            { "mat_tex_wall_01", new Color(0.86f, 0.83f, 0.78f) },
            { "mat_tex_wall_02", new Color(0.78f, 0.76f, 0.72f) },
            { "mat_tex_wall_03", new Color(0.72f, 0.40f, 0.32f) },
            { "mat_tex_wall_04", new Color(0.60f, 0.60f, 0.60f) },
            { "mat_tex_wood_01", new Color(0.66f, 0.47f, 0.28f) },
            { "mat_tex_wood_02", new Color(0.55f, 0.38f, 0.22f) },
            { "mat_tex_wood_03", new Color(0.78f, 0.62f, 0.42f) },
            { "mat_tex_wood_04", new Color(0.40f, 0.27f, 0.16f) }
        };

        /// <summary>Условный цвет материала каталога, пока нет текстуры. Нужен и приложению для телефона.</summary>
        public static Color MaterialColor(string materialId)
        {
            Color c;
            if (materialId != null && MaterialColors.TryGetValue(materialId, out c)) return c;
            return Color.magenta;   // материал, которого нет в таблице цветов
        }
        // Имитация результата сканирования: один «реальный стол» посреди помещения. Настоящую проверку даст сервис A.
        private sealed class FakeReality : IRealityCollisionChecker
        {
            public Vector3 Center = new Vector3(2.5f, 0.4f, 1.5f);
            public Vector3 Size = new Vector3(1.2f, 0.8f, 0.7f);

            public bool IsBlocked(float centerX, float centerY, float centerZ,
                float sizeX, float sizeY, float sizeZ, float yawDegrees, out string reason)
            {
                float yaw = yawDegrees * Mathf.Deg2Rad;
                float hx = Mathf.Abs(Mathf.Cos(yaw)) * sizeX / 2f + Mathf.Abs(Mathf.Sin(yaw)) * sizeZ / 2f;
                float hz = Mathf.Abs(Mathf.Sin(yaw)) * sizeX / 2f + Mathf.Abs(Mathf.Cos(yaw)) * sizeZ / 2f;
                bool overlap = Mathf.Abs(centerX - Center.x) < hx + Size.x / 2f
                               && Mathf.Abs(centerZ - Center.z) < hz + Size.z / 2f
                               && Mathf.Abs(centerY - Center.y) < sizeY / 2f + Size.y / 2f;
                reason = overlap ? "Пересекается с реальным столом (имитация сканирования)." : null;
                return overlap;
            }
        }

        // ---- Состояние ----

        private string _storageDir;
        private ProjectStorage _storage;
        private ProjectService _projects;
        private CommandService _commands;
        private CatalogService _catalog;
        private EditorTools _tools;
        private readonly EditorSelection _selection = new EditorSelection();
        private bool _fakeReality;
        private readonly FakeReality _reality = new FakeReality();
        private GameObject _viewRoot;
        private bool _framed;
        private string _status = "";
        private bool _dirty;
        private readonly Dictionary<string, GameObject> _markers = new Dictionary<string, GameObject>();

        // ---- Доступ для надстроек (например, XR-слоя XrEditorBridge). Здесь нет зависимостей от XR-пакетов. ----

        /// <summary>false - не двигать камеру сцены (нужно, когда в сцене есть XR-риг).</summary>
        public bool frameCamera = true;

        /// <summary>Откуда брать место для новых предметов (например, камера игрока). null - центр помещения.</summary>
        public Transform spawnAnchor;

        [Header("Реальное окружение (FR-105, FR-207)")]
        [Tooltip("true: нельзя поставить, переместить, повернуть или дублировать предмет внутрь реальной стены или крупного предмета. false: только предупреждение (красный цвет).")]
        public bool blockOnReality = true;
        [Tooltip("Если предмет попал внутрь реального объекта: true - действие выполняется, предмет красный и появляется вопрос «Оставить здесь / Вернуть»; false - действие отклоняется (предмет остаётся на месте)")]
        public bool confirmOnReality = true;
        [Tooltip("Строгий режим FR-207 (запрет или вопрос). false (по умолчанию): в MR предмет можно поставить куда угодно, "
                 + "при пересечении с реальным объектом он просто становится красным, а настоящий предмет подсвечивается. "
                 + "Флаг blockOnReality, который ставит A, без этой галочки не запрещает.")]
        public bool strictReality = false;

        /// <summary>Версия редактора B: видна в шапке меню, чтобы в шлеме было понятно, какая сборка стоит.</summary>
        public const string EditorVersion = "B v9 от 26.12";

        private IRealityCollisionChecker _externalReality;

        /// <summary>
        /// Настоящая проверка реальной геометрии (сервис A через WorldRealityChecker). Задаётся снаружи, например
        /// скриптом сцены MR. Пока задана, ApplyReality её не затирает, а имитация «реального стола» не используется.
        /// </summary>
        public IRealityCollisionChecker ExternalReality
        {
            get { return _externalReality; }
            set { _externalReality = value; ApplyReality(); _dirty = true; }
        }

        /// <summary>Проверка, которой сейчас пользуются инструменты и подсветка: внешняя, имитация или никакой.</summary>
        public IRealityCollisionChecker ActiveReality
        {
            get { return _externalReality ?? (_fakeReality ? (IRealityCollisionChecker)_reality : null); }
        }

        /// <summary>Пока значение больше нуля, сцена не перестраивается (например, предмет в руке).</summary>
        public int RebuildHolds { get; set; }

        public ProjectService Projects { get { return _projects; } }
        public CommandService Commands { get { return _commands; } }
        public CatalogService Catalog { get { return _catalog; } }
        public EditorTools Tools { get { return _tools; } }
        public EditorSelection Selection { get { return _selection; } }
        public Transform ViewRoot { get { return _viewRoot != null ? _viewRoot.transform : null; } }
        public string Status { get { return _status; } set { _status = value; } }

        /// <summary>Вызывается для каждого нарисованного предмета: корень стоит в точке привязки, форма и коллайдер внутри.</summary>
        public event Action<GameObject, PlacedObject> ObjectViewBuilt;

        /// <summary>Вызывается для каждой нарисованной стены: корень в середине стены, форма и коллайдер внутри.</summary>
        public event Action<GameObject, Wall> WallViewBuilt;

        /// <summary>Вызывается для пола и потолка: корень с формой, комната и часть (EditorSelection.PartFloor или PartCeiling).</summary>
        public event Action<GameObject, Room, string> PlaneViewBuilt;

        /// <summary>Вызывается после каждой перерисовки сцены.</summary>
        public event Action ViewRebuilt;

        /// <summary>Вызывается, когда проект создан или открыт заново (новая комната, повторное открытие).</summary>
        public event Action ProjectReopened;

        /// <summary>Просит перерисовать сцену при первой возможности (когда нет удержаний).</summary>
        public void RequestRebuild() { _dirty = true; }

        public float RoomElevation
        {
            get
            {
                Project p = _projects != null ? _projects.Current : null;
                return p != null && p.Rooms.Count > 0 ? p.Rooms[0].Elevation : 0f;
            }
        }

        public bool TryGetRoomBounds(out float minX, out float maxX, out float minZ, out float maxZ)
        {
            minX = 0f; maxX = 4f; minZ = 0f; maxZ = 3f;
            Project p = _projects != null ? _projects.Current : null;
            if (p == null || p.Rooms.Count == 0) return false;
            PlanGeometry.Bounds(p.Rooms[0].Boundary, out minX, out maxX, out minZ, out maxZ);
            return true;
        }

        /// <summary>Точка плана, где стоит пользователь (чуть впереди него). false, если якорь не задан.</summary>
        public bool TryGetSpawnPoint(out PlanPoint point)
        {
            point = default(PlanPoint);
            if (spawnAnchor == null || _viewRoot == null) return false;
            Vector3 forward = spawnAnchor.forward;
            forward.y = 0f;
            Vector3 world = spawnAnchor.position;
            if (forward.sqrMagnitude > 0.01f) world += forward.normalized * 1.2f;
            Vector3 local = _viewRoot.transform.InverseTransformPoint(world);
            point = new PlanPoint(local.x, local.z);
            return true;
        }

        /// <summary>Передаёт инструментам текущую проверку реальности и включает запрет FR-207, если проверка есть.</summary>
        public void ApplyReality()
        {
            if (_tools == null) return;
            IRealityCollisionChecker reality = ActiveReality;
            _tools.Reality = reality;
            // Реальность всегда проверяется (красный цвет), а запрещает или спрашивает - только в строгом режиме.
            _tools.BlockOnReality = strictReality && blockOnReality && reality != null;
            _tools.ConfirmOnReality = confirmOnReality;
        }

        // ---------- запуск ----------

        private void Awake()
        {
            _selection.SelectionChanged += OnSelectionChanged;
            _measure.Changed += OnMeasureChanged;
        }

        private void Start()
        {
            Debug.Log("[B] редактор " + EditorVersion + ", strictReality " + strictReality);
            try { BuildProject(); }
            catch (Exception ex)
            {
                _status = "Ошибка: " + ex.Message;
                Debug.LogError(ex);
            }
        }

        private void Update()
        {
            TickAutosave();
            bool changed = false;
            // Все накопившиеся действия: нажатия меню и ответы долгих операций (скан). Раньше хранилось одно
            // действие, и ответ скана, пришедший вместе с нажатием, терялся («Сканирую комнату…» навсегда).
            int guard = 0;
            while (_pending.Count > 0 && guard++ < 16)
            {
                Action action = _pending.Dequeue();
                Run(action);
                changed = true;
            }
            if (_dirty && RebuildHolds <= 0 && _projects != null && _projects.Current != null)
            {
                _dirty = false;
                Rebuild();
                changed = true;
            }
            // Меню пересобирается сразу после действия и перерисовки, а в остальное время несколько раз в секунду
            // (выбор, сделанный лучом, и другие изменения подхватываются без лишней нагрузки на каждом кадре).
            if (changed || Time.unscaledTime >= _nextMenuRefresh)
            {
                _nextMenuRefresh = Time.unscaledTime + 0.1f;
                RefreshUi();
                RefreshMenu();
            }
        }

        private void OnDestroy()
        {
            SaveNow();
            CleanStorage();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) SaveNow();
        }

        private void OnApplicationQuit()
        {
            SaveNow();
        }

        // Временная папка удаляется, только если проекты не хранятся (keepProjects выключен).
        private void CleanStorage()
        {
            if (keepProjects) return;
            try { if (!string.IsNullOrEmpty(_storageDir) && Directory.Exists(_storageDir)) Directory.Delete(_storageDir, true); }
            catch (IOException) { }
        }

        private void OnSelectionChanged(string key)
        {
            // Маркер горит над выбранным элементом, над всей его группой и над отмеченными для группы предметами (B-13).
            HashSet<string> lit = HighlightedKeys(key);
            foreach (KeyValuePair<string, GameObject> m in _markers)
                if (m.Value != null) m.Value.SetActive(lit.Contains(m.Key));
        }

        // ---------- проект ----------

        private void BuildProject()
        {
            try
            {
                _catalog = CatalogLoader.Load();   // из Resources: так каталог есть и в шлеме
            }
            catch (Exception ex)
            {
                _catalog = null;
                Debug.LogWarning("Каталог не загружен: " + ex.Message);
            }
            BuildCategories();

            if (_projects != null)
            {
                _projects.ProjectChanged -= Rebuild;
                _projects.SaveIfDirty();
            }
            CleanStorage();
            // Проекты хранятся там же, где у приложения (ProjectServiceHost): переживают перезапуск и видны в меню C.
            _storageDir = keepProjects
                ? Path.Combine(Application.persistentDataPath, "Projects")
                : Path.Combine(Path.GetTempPath(), "xri_preview_" + Guid.NewGuid().ToString("N"));
            _storage = new ProjectStorage(_storageDir);
            _projects = new ProjectService(_storage) { ScanCatalog = _catalog };

            bool reopened = false;
            if (keepProjects && openLastOnStart && !_startedOnce)
                reopened = TryOpenLast();
            _startedOnce = true;

            if (reopened) { }
            else if (source == PreviewSource.ControlProject)
            {
                string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Samples/control_project.json");
                if (!File.Exists(path)) { _status = "Не найден файл: " + path; return; }
                _projects.Import(path);
                _status = "Открыт контрольный проект из файла.";
            }
            else
            {
                var spec = new RoomSpec { Name = "Комната", Template = template, Params = ParamsFor(template) };
                try
                {
                    TemplateProjectBuilder.CreateFromTemplate(_projects, "Комната " + DateTime.Now.ToString("dd.MM HH:mm"), spec);
                    _status = "Создана комната: " + TemplateName(template) + ".";
                }
                catch (ArgumentException ex)
                {
                    _status = ex.Message;
                    return;
                }
            }

            AttachCommands();
            _measure.Clear();   // новая комната: старые измерения к ней не относятся
            _framed = false;
            PlaceFakeTable();
            Rebuild();
            if (ProjectReopened != null) ProjectReopened();
        }

        private void AttachCommands()
        {
            _commands = new CommandService(_projects);
            _selection.Clear();
            _tools = _catalog != null ? new EditorTools(_projects, _commands, _catalog) : null;
            ApplyReality();
            _projects.ProjectChanged += Rebuild;
        }

        // «Реальный стол» ставим внутрь помещения, чтобы его можно было найти в любой комнате.
        private void PlaceFakeTable()
        {
            Project p = _projects != null ? _projects.Current : null;
            if (p == null || p.Rooms.Count == 0) return;
            PlanPoint c = PlanGeometry.InteriorPoint(p.Rooms[0].Boundary);
            _reality.Center = new Vector3(c.X + 1.5f, p.Rooms[0].Elevation + _reality.Size.y / 2f, c.Z);
        }

        private Dictionary<string, float> ParamsFor(RoomTemplate t)
        {
            var p = new Dictionary<string, float>();
            switch (t)
            {
                case RoomTemplate.Corridor:
                    p[TemplateParam.Length] = corridorLength;
                    p[TemplateParam.Width] = corridorWidth;
                    break;
                case RoomTemplate.LShaped:
                    p[TemplateParam.Width] = lWidth;
                    p[TemplateParam.Depth] = lDepth;
                    p[TemplateParam.CutWidth] = lCutWidth;
                    p[TemplateParam.CutDepth] = lCutDepth;
                    break;
                default:
                    p[TemplateParam.Width] = rectWidth;
                    p[TemplateParam.Depth] = rectDepth;
                    break;
            }
            return p;
        }

        private static string TemplateName(RoomTemplate t)
        {
            switch (t)
            {
                case RoomTemplate.Rectangular: return "прямоугольная";
                case RoomTemplate.LShaped: return "Г-образная";
                case RoomTemplate.Corridor: return "коридор";
                default: return t.ToString();
            }
        }

        // ---------- рисование ----------

        private void Rebuild()
        {
            if (RebuildHolds > 0) { _dirty = true; return; }
            _markers.Clear();
            if (_viewRoot != null) Destroy(_viewRoot);
            _viewRoot = new GameObject("Предпросмотр");
            _viewRoot.transform.SetParent(transform, false);

            Project p = _projects.Current;
            if (p == null) return;
            _selection.Refresh(p);
            _groupPicker.Refresh(p);

            // Скрытые слои не рисуем (B-13, FR-108).
            bool showArchitecture = LayerVisible(LayerIds.Architecture);

            var rooms = new Dictionary<string, Room>();
            foreach (Room r in p.Rooms) rooms[r.Id] = r;
            var walls = new Dictionary<string, Wall>();
            foreach (Wall w in p.Walls) walls[w.Id] = w;

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;

            foreach (Room r in p.Rooms)
            {
                DrawFloor(r, showArchitecture && !GhostInMr(r.State));
                if (showCeiling && showArchitecture && !GhostInMr(r.State)) DrawCeiling(r);
                MakeRoomOutline(r.Id + "#" + EditorSelection.PartFloor, r, r.Elevation + 0.03f);
                MakeRoomOutline(r.Id + "#" + EditorSelection.PartCeiling, r, r.Elevation + r.Height - 0.03f);
                foreach (PlanPoint pt in r.Boundary)
                {
                    minX = Mathf.Min(minX, pt.X); maxX = Mathf.Max(maxX, pt.X);
                    minZ = Mathf.Min(minZ, pt.Z); maxZ = Mathf.Max(maxZ, pt.Z);
                }
            }
            if (showArchitecture)
            {
                foreach (Wall w in p.Walls) DrawWall(w, BaseY(w, rooms));
                foreach (Opening o in p.Openings)
                    if (!GhostInMr(o.State)) DrawOpening(o, walls, rooms);
            }
            foreach (PlacedObject o in p.Objects)
                if (LayerVisible(o.Layer ?? LayerIds.Furniture)) DrawObject(o);
            foreach (ProjectLight l in p.Lights)
                if (LayerVisible(l.Layer ?? LayerIds.Lighting)) DrawLight(l);
            if (_fakeReality)
                Box("Реальный стол (имитация)", _reality.Center, _reality.Size, Quaternion.identity,
                    new Color(0.5f, 0.5f, 0.55f));

            OnSelectionChanged(_selection.Key);
            if (frameCamera && !_framed && p.Rooms.Count > 0) FrameCamera(minX, maxX, minZ, maxZ);
            if (ViewRebuilt != null) ViewRebuilt();
        }

        private static float BaseY(Wall w, Dictionary<string, Room> rooms)
        {
            Room room;
            if (w.RoomId != null && rooms.TryGetValue(w.RoomId, out room)) return room.Elevation;
            return 0f;
        }

        // Жёлтая рамка выбора пола или потолка: тонкие полосы вдоль стен на уровне пола (или потолка), чуть отодвинутые внутрь комнаты,
        // чтобы не прятаться в стене. Коллайдеров нет, чтобы не мешать лучу.
        private void MakeRoomOutline(string key, Room r, float y)
        {
            var group = new GameObject("Выбран");
            group.transform.SetParent(_viewRoot.transform, false);

            IList<PlanPoint> boundary = r.Boundary;
            int n = boundary.Count;
            for (int i = 0; i < n; i++)
            {
                PlanPoint from = boundary[i];
                PlanPoint to = boundary[(i + 1) % n];
                Vector3 edge = new Vector3(to.X - from.X, 0f, to.Z - from.Z);
                float len = edge.magnitude;
                if (len < 0.05f) continue;

                Vector3 dir = edge / len;
                Vector3 inward = new Vector3(-dir.z, 0f, dir.x);
                float midX = (from.X + to.X) / 2f;
                float midZ = (from.Z + to.Z) / 2f;
                if (!PlanGeometry.Contains(boundary, midX + inward.x * 0.3f, midZ + inward.z * 0.3f)) inward = -inward;

                GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                strip.name = "Метка";
                DestroyImmediate(strip.GetComponent<Collider>());
                strip.transform.SetParent(group.transform, false);
                strip.transform.localPosition = new Vector3(midX, y, midZ) + inward * 0.2f;
                strip.transform.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                strip.transform.localScale = new Vector3(0.12f, 0.05f, len);
                ContentLibrary.Paint(strip.GetComponent<Renderer>(), new Color(1f, 0.9f, 0.1f));
            }

            group.SetActive(false);
            _markers[key] = group;
        }

        // Жёлтый маркер выбора. Коллайдера нет, чтобы не мешать хвату в VR.
        private GameObject MakeMarker(string key, Transform parent, Vector3 localPosition, float size)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.name = "Выбран";
            DestroyImmediate(marker.GetComponent<Collider>());
            marker.transform.SetParent(parent, false);
            marker.transform.localPosition = localPosition;
            marker.transform.localScale = Vector3.one * size;
            ContentLibrary.Paint(marker.GetComponent<Renderer>(), new Color(1f, 0.9f, 0.1f));
            marker.SetActive(false);
            _markers[key] = marker;
            return marker;
        }

        // Стена: корень стоит в середине стены на уровне 0 и повёрнут вдоль неё (к нему крепится хват в VR),
        // форма с коллайдером и жёлтый маркер выбора лежат внутри.
        private void DrawWall(Wall w, float baseY)
        {
            Vector3 a = new Vector3(w.A.X, 0f, w.A.Z);
            Vector3 b = new Vector3(w.B.X, 0f, w.B.Z);
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.001f) return;

            float yaw = Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg;
            Color color = w.State == ElementState.Existing ? new Color(0.85f, 0.80f, 0.70f) : new Color(0.55f, 0.85f, 0.55f);
            string wallMaterial = MaterialRules.GetMaterialId(_projects.Current, w.Id, MaterialSlots.Surface);
            if (wallMaterial != null) color = MaterialColor(wallMaterial);

            var root = new GameObject("Стена " + w.Id);
            root.transform.SetParent(_viewRoot.transform, false);
            root.transform.localPosition = (a + b) / 2f;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);   // коллайдер оставляем: за него берётся луч
            body.name = "Форма";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, baseY + w.Height / 2f, 0f);
            body.transform.localScale = new Vector3(len + w.Thickness, w.Height, w.Thickness);
            // Текстура повторяется раз в метр (у куба UV на всю грань, поэтому повтор = размер стены).
            ContentLibrary.Apply(body.GetComponent<Renderer>(), wallMaterial, color, new Vector2(len + w.Thickness, w.Height));

            // Стена не твёрдая: игрок проходит сквозь неё, как и раньше. Коллайдер-триггер нужен только лучу выбора.
            body.GetComponent<Collider>().isTrigger = true;

            // Жёлтая полоса выбора вдоль всей стены (видна с обеих сторон и с любого места комнаты).
            var marks = new GameObject("Выбран");
            marks.transform.SetParent(root.transform, false);
            marks.transform.localPosition = new Vector3(0f, baseY + Mathf.Min(1.4f, w.Height / 2f), 0f);
            GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = "Метка";
            DestroyImmediate(strip.GetComponent<Collider>());
            strip.transform.SetParent(marks.transform, false);
            strip.transform.localScale = new Vector3(len + w.Thickness, 0.12f, w.Thickness + 0.06f);
            ContentLibrary.Paint(strip.GetComponent<Renderer>(), new Color(1f, 0.9f, 0.1f));
            marks.SetActive(false);
            _markers[w.Id] = marks;

            if (GhostInMr(w.State)) Ghost(root);   // MR: видна настоящая стена, наша только мешала бы
            if (WallViewBuilt != null) WallViewBuilt(root, w);
        }

        private void DrawOpening(Opening o, Dictionary<string, Wall> walls, Dictionary<string, Room> rooms)
        {
            Wall w;
            if (o.WallId == null || !walls.TryGetValue(o.WallId, out w)) return;

            Vector3 a = new Vector3(w.A.X, 0f, w.A.Z);
            Vector3 b = new Vector3(w.B.X, 0f, w.B.Z);
            Vector3 d = b - a;
            if (d.magnitude < 0.001f) return;
            Vector3 dir = d.normalized;

            float yaw = Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg;
            Vector3 pos = a + dir * (o.Offset + o.Width / 2f);
            pos.y = BaseY(w, rooms) + o.SillHeight + o.Height / 2f;
            Color color = o.Type == OpeningType.Door ? new Color(0.45f, 0.30f, 0.15f) : new Color(0.5f, 0.8f, 1f);
            Box((o.Type == OpeningType.Door ? "Дверь " : "Окно ") + o.Id, pos,
                new Vector3(o.Width, o.Height, w.Thickness + 0.04f), Quaternion.Euler(0f, yaw, 0f), color);
        }

        private void DrawObject(PlacedObject o)
        {
            Quaternion rot = Quaternion.Euler(o.Rotation.X, o.Rotation.Y, o.Rotation.Z);
            Vector3 size = new Vector3(0.8f, 0.8f, 0.8f);
            Vector3 localCenter = new Vector3(0f, 0.4f, 0f);
            string label = o.CatalogId;

            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            if (item != null)
            {
                size = new Vector3(item.Size.X, item.Size.Y, item.Size.Z);
                // Точка привязки: пол - центр основания; стена - центр задней стороны; потолок - центр верха.
                if (item.Placement == PlacementRule.Wall) localCenter = new Vector3(0f, 0f, item.Size.Z / 2f);
                else if (item.Placement == PlacementRule.Ceiling) localCenter = new Vector3(0f, -item.Size.Y / 2f, 0f);
                else localCenter = new Vector3(0f, item.Size.Y / 2f, 0f);
                label = item.Name;
            }

            // Масштаб предмета (мебель из скана растянута по размеру настоящего стола, шкафа и т. п.).
            Vector3 scale = new Vector3(Mathf.Abs(o.Scale.X), Mathf.Abs(o.Scale.Y), Mathf.Abs(o.Scale.Z));
            if (scale.x < 1e-4f || scale.y < 1e-4f || scale.z < 1e-4f) scale = Vector3.one;
            size = Vector3.Scale(size, scale);
            localCenter = Vector3.Scale(localCenter, scale);
            bool fromScan = ScanRoomBuilder.IsFromScan(o);
            if (fromScan) label += " (из скана)";
            // в MR прячется только мебель из скана на своём месте (её видно вживую); подвинутую показываем
            bool hideInMr = fromScan && _projects.Current != null && ScanRoomBuilder.IsAtScanPlace(_projects.Current, o);
            // колонна в MR прячется, когда закреплена; пока её подгоняют, она видна
            bool structure = StructureRules.IsStructure(o);
            if (structure) hideInMr = StructureRules.IsFixedStructure(o);

            float hue = Mathf.Abs((o.CatalogId ?? "").GetHashCode() % 100) / 100f;

            // Предметы, которые пересекаются со стеной, другим предметом или реальным объектом, красные.
            bool collides = false;
            if (!structure && _catalog != null && _projects.Current != null)   // колонна стоит вплотную к стенам, это не ошибка
            {
                Project proj = _projects.Current;
                collides = CollisionService.CheckObject(proj, o, _catalog,
                    ActiveReality, FloorOf(proj)).HasCollisions;
            }
            Color baseColor = structure ? new Color(0.72f, 0.72f, 0.70f) : Color.HSVToRGB(hue, 0.55f, 0.9f);
            string objectMaterial = MaterialRules.GetMaterialId(_projects.Current, o.Id, MaterialSlots.Surface);
            if (objectMaterial != null) baseColor = MaterialColor(objectMaterial);
            // Пересечение показывается полупрозрачной красной оболочкой поверх предмета (и модели, и блока),
            // сам предмет сохраняет свой цвет.
            Color color = baseColor;

            // Корень стоит ровно в точке привязки предмета (к нему крепится хват в VR), форма смещена внутри.
            var root = new GameObject("Объект " + label + (collides ? " [пересечение]" : "") + " (" + o.Id + ")");
            root.transform.SetParent(_viewRoot.transform, false);
            root.transform.localPosition = new Vector3(o.Position.X, o.Position.Y, o.Position.Z);
            root.transform.localRotation = rot;

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);   // коллайдер оставляем: за него берётся хват
            body.name = "Форма";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = localCenter;
            body.transform.localScale = size;
            ContentLibrary.Paint(body.GetComponent<Renderer>(), color);

            // Модель C (B-08): если префаб есть, блок становится невидимым (остаётся коллайдером для хвата),
            // а при пересечении - полупрозрачной красной оболочкой поверх модели.
            GameObject prefab = item != null ? ContentLibrary.GetPrefab(item.PrefabKey) : null;
            if (prefab != null && item.Placement == PlacementRule.Floor)
            {
                GameObject model = Instantiate(prefab, root.transform, false);
                model.name = "Модель";
                model.transform.localScale = Vector3.Scale(model.transform.localScale, scale);
                foreach (Collider c in model.GetComponentsInChildren<Collider>()) DestroyImmediate(c);   // хват - за блок
                if (objectMaterial != null)
                {
                    Material textured = ContentLibrary.GetMaterial(objectMaterial);
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
                    {
                        if (textured != null)
                        {
                            var shared = new Material[r.sharedMaterials.Length];
                            for (int i = 0; i < shared.Length; i++) shared[i] = textured;
                            r.sharedMaterials = shared;
                        }
                        else r.material.color = baseColor;
                    }
                }
                body.GetComponent<Renderer>().enabled = false;   // блок остаётся только коллайдером
            }

            // Пересечение: полупрозрачная красная оболочка чуть больше предмета, без коллайдера (луч проходит сквозь).
            if (collides)
            {
                GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shell.name = "Пересечение";
                DestroyImmediate(shell.GetComponent<Collider>());
                shell.transform.SetParent(root.transform, false);
                shell.transform.localPosition = localCenter;
                shell.transform.localScale = size + new Vector3(0.03f, 0.03f, 0.03f);
                Renderer shellRenderer = shell.GetComponent<Renderer>();
                shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                shellRenderer.sharedMaterial = CollisionShellMaterial();
            }

            // MR: мебель из скана - это настоящий стол, шкаф и т. п., его видно через камеры. Рисовать поверх не нужно,
            // а невидимый предмет не должен ловить луч. Красная подсветка настоящего предмета, в который
            // въехал проектный, - у моста к A (RealHitHighlighter), по данным скана в шлеме.
            if (hideInMr && mixedReality)
            {
                Ghost(root);
                foreach (Collider c in root.GetComponentsInChildren<Collider>()) DestroyImmediate(c);
                return;   // без ObjectViewBuilt: в руку такой предмет не берётся
            }

            // Жёлтый маркер над выбранным предметом (едет вместе с ним).
            MakeMarker(o.Id, root.transform, localCenter + Vector3.up * (size.y / 2f + 0.25f), 0.15f);

            if (ObjectViewBuilt != null) ObjectViewBuilt(root, o);
        }

        // Материал красной оболочки пересечения, один на всех.
        // Шейдер свой (Resources/CollisionShell.shader): прозрачность URP Lit, включённая кодом, в сборке для Quest
        // пропадает (сплошной красный куб), а Sprites/Default на кубе без цветов вершин в шлеме невидим.
        private static Material _collisionShell;

        private static Material CollisionShellMaterial()
        {
            if (_collisionShell != null) return _collisionShell;
            _collisionShell = MakeShellMaterial("Оболочка пересечения");
            return _collisionShell;
        }

        /// <summary>
        /// Полупрозрачный красный материал для оболочек: свой шейдер XrInterior/CollisionShell (лежит в Resources,
        /// всегда в сборке). Если его вдруг нет - URP Unlit с прозрачностью.
        /// </summary>
        public static Material MakeShellMaterial(string name)
        {
            var color = new Color(0.95f, 0.15f, 0.15f, 0.35f);
            Shader shader = Shader.Find("XrInterior/CollisionShell");
            Material m;
            if (shader != null)
            {
                m = new Material(shader) { name = name };
                m.SetColor("_Color", color);
            }
            else
            {
                Debug.LogWarning("[B] шейдер XrInterior/CollisionShell не найден, оболочка на URP Unlit");
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
                MakeTransparent(m, color);
            }
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        // Полупрозрачный материал URP Lit (запасной путь для оболочки пересечения).
        private static void MakeTransparent(Material m, Color color)
        {
            m.SetFloat("_Surface", 1f);   // Transparent
            m.SetFloat("_Blend", 0f);     // Alpha
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.color = color;
        }

        private void DrawLight(ProjectLight l)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Светильник " + l.Id;
            go.transform.SetParent(_viewRoot.transform, false);
            go.transform.position = new Vector3(l.Position.X, l.Position.Y, l.Position.Z);
            go.transform.localScale = Vector3.one * 0.25f;
            Destroy(go.GetComponent<Collider>());
            ContentLibrary.Paint(go.GetComponent<Renderer>(), l.Enabled ? new Color(1f, 0.9f, 0.3f) : new Color(0.3f, 0.3f, 0.3f));
        }

        // Пол рисуется всегда: на нём стоит XR-риг. При скрытой архитектуре (B-13) он невидим и не выбирается лучом.
        private void DrawFloor(Room r, bool visible = true)
        {
            string floorMaterial = MaterialRules.GetMaterialId(_projects.Current, r.Id, MaterialSlots.Floor);
            Color color = floorMaterial != null ? MaterialColor(floorMaterial) : new Color(0.40f, 0.40f, 0.46f);
            DrawPlane(r, "Пол ", r.Elevation, true, color, true, EditorSelection.PartFloor, visible, floorMaterial);
        }

        // Потолок виден только снизу: сверху его нет, и камеру предпросмотра он не закрывает.
        private void DrawCeiling(Room r)
        {
            string ceilingMaterial = MaterialRules.GetMaterialId(_projects.Current, r.Id, MaterialSlots.Ceiling);
            Color color = ceilingMaterial != null ? MaterialColor(ceilingMaterial) : new Color(0.93f, 0.93f, 0.95f);
            DrawPlane(r, "Потолок ", r.Elevation + r.Height, false, color, false, EditorSelection.PartCeiling, true, ceilingMaterial);
        }

        // Плоскость по контуру помещения. facesUp = true: видна сверху (пол); false: видна снизу (потолок).
        private void DrawPlane(Room r, string namePrefix, float y, bool facesUp, Color color, bool solid, string part,
            bool visible = true, string materialId = null)
        {
            var pts = new List<Vector2>();
            foreach (PlanPoint pt in r.Boundary) pts.Add(new Vector2(pt.X, pt.Z));
            int[] tris = Triangulate(pts);
            if (tris.Length == 0) return;

            int n = pts.Count;
            var verts = new Vector3[n];
            var normals = new Vector3[n];
            var uvs = new Vector2[n];   // UV в метрах: текстура материала повторяется раз в метр
            for (int i = 0; i < n; i++)
            {
                verts[i] = new Vector3(pts[i].x, y, pts[i].y);
                normals[i] = facesUp ? Vector3.up : Vector3.down;
                uvs[i] = new Vector2(pts[i].x, pts[i].y);
            }

            var indices = new int[tris.Length];
            for (int t = 0; t < tris.Length; t += 3)
            {
                indices[t] = tris[t];
                indices[t + 1] = facesUp ? tris[t + 2] : tris[t + 1];
                indices[t + 2] = facesUp ? tris[t + 1] : tris[t + 2];
            }

            var mesh = new Mesh { name = namePrefix + r.Name };
            mesh.vertices = verts;
            mesh.triangles = indices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.RecalculateTangents();   // нужно для карты нормалей текстурного материала
            mesh.RecalculateBounds();

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = namePrefix + r.Name;
            go.transform.SetParent(_viewRoot.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localScale = Vector3.one;
            DestroyImmediate(go.GetComponent<Collider>());   // сразу, чтобы лишний коллайдер куба не попал в XR-надстройку
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            if (solid) go.AddComponent<MeshCollider>().sharedMesh = mesh;   // твёрдый пол: на нём стоит XR-риг
            ContentLibrary.Apply(go.GetComponent<Renderer>(), materialId, color, Vector2.one);
            if (!visible)
            {
                go.name += " (скрыт)";
                go.GetComponent<Renderer>().enabled = false;
                return;   // невидимый пол не выбирается: XR-надстройке его не отдаём
            }

            if (PlaneViewBuilt != null) PlaneViewBuilt(go, r, part);
        }

        private GameObject Box(string objName, Vector3 center, Vector3 size, Quaternion rot, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = objName;
            go.transform.SetParent(_viewRoot.transform, false);
            go.transform.SetPositionAndRotation(center, rot);
            go.transform.localScale = size;
            Destroy(go.GetComponent<Collider>());
            ContentLibrary.Paint(go.GetComponent<Renderer>(), color);
            return go;
        }

        private void FrameCamera(float minX, float maxX, float minZ, float maxZ)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 center = new Vector3((minX + maxX) / 2f, 0f, (minZ + maxZ) / 2f);
            float size = Mathf.Max(maxX - minX, maxZ - minZ, 2f);
            cam.transform.position = center + new Vector3(0f, size * 1.1f, -size * 0.9f);
            cam.transform.LookAt(center);
            _framed = true;
        }

        private static int FloorOf(Project p)
        {
            return p.Rooms.Count > 0 ? p.Rooms[0].Floor : 1;
        }

        // =====================================================================
        // Меню
        // =====================================================================

        private readonly Queue<Action> _pending = new Queue<Action>();
        private UiState _ui = new UiState();
        private readonly List<CategoryUi> _categories = new List<CategoryUi>();
        private int _categoryIndex;
        private bool _wallsAll;
        private readonly HashSet<string> _closed = new HashSet<string> { "room", "reality", "exchange" };
        private Vector2 _scroll;
        private GUIStyle _label, _statusLabel, _button, _rowButton, _header, _swatchDark, _swatchLight, _toggle;

        private sealed class SwatchUi
        {
            public string Id;
            public string Name;
            public Color Color;
            public bool Current;
        }

        private sealed class VariantUi
        {
            public string Id;
            public string Name;
            public int Objects;
            public bool Active;
        }

        private sealed class ItemUi
        {
            public string Id;
            public string Name;
        }

        private sealed class CategoryUi
        {
            public string Name;
            public List<ItemUi> Items = new List<ItemUi>();
        }

        // Снимок состояния для OnGUI. Меняется только в Update, поэтому меню не «ломается» посреди отрисовки.
        private sealed class UiState
        {
            public bool HasProject;
            public string Title = "";
            public int Walls;
            public int Objects;
            public int UndoCount;
            public bool CanUndo;
            public bool CanRedo;
            public string UndoName = "";
            public string RedoName = "";
            public bool HasRoom;
            public string FloorText = "";
            public string CeilingText = "";
            public Color FloorColor = Color.gray;
            public Color CeilingColor = Color.gray;
            public SelectionKind Kind;
            public string SelectionLabel = "ничего не выбрано";
            public string SelectionMaterialText = "";
            public Color SelectionColor = Color.gray;
            public bool IsWallItem;
            public bool WallInRoom;
            public bool WallIsMain;
            public string MaterialTitle = "";
            public bool CanResetMaterial;
            public List<SwatchUi> Swatches = new List<SwatchUi>();
            public List<VariantUi> Variants = new List<VariantUi>();
            public string ActiveVariantName = "";
        }

        private void BuildCategories()
        {
            _categories.Clear();
            if (_catalog == null) return;
            foreach (CatalogCategory c in _catalog.GetCategories())
            {
                var ui = new CategoryUi { Name = c.Name };
                foreach (CatalogItem item in _catalog.Search(null, c.Id))
                    if (item.Id != StructureRules.InnerWallCatalogId)   // только из скана; вручную - «Добавить перегородку»
                    ui.Items.Add(new ItemUi { Id = item.Id, Name = item.Name });
                if (ui.Items.Count > 0) _categories.Add(ui);
            }
            if (_categoryIndex >= _categories.Count) _categoryIndex = 0;
        }

        private string MaterialText(Project p, string targetId, string slot)
        {
            string id = MaterialRules.GetMaterialId(p, targetId, slot);
            if (id == null) return "по умолчанию";
            MaterialInfo info = _catalog != null ? _catalog.GetMaterial(id) : null;
            return info != null ? info.Name : id;
        }

        private static Color MaterialColorOrGray(string materialId)
        {
            return materialId == null ? new Color(0.5f, 0.5f, 0.5f) : MaterialColor(materialId);
        }

        private void RefreshUi()
        {
            var ui = new UiState();
            Project p = _projects != null ? _projects.Current : null;
            if (p != null && _commands != null)
            {
                ui.HasProject = true;
                ui.Title = p.Name + " (источник: " + p.Source + ")";
                ui.Walls = p.Walls.Count;
                ui.Objects = p.Objects.Count;
                ui.UndoCount = _commands.UndoCount;
                ui.CanUndo = _commands.CanUndo;
                ui.CanRedo = _commands.CanRedo;
                ui.UndoName = ui.CanUndo ? _commands.NextUndoName : "";
                ui.RedoName = ui.CanRedo ? _commands.NextRedoName : "";

                foreach (Variant v in p.Variants)
                {
                    bool active = v.Id == p.ActiveVariantId;
                    ui.Variants.Add(new VariantUi { Id = v.Id, Name = v.Name, Objects = VariantRules.CountObjects(p, v), Active = active });
                    if (active) ui.ActiveVariantName = v.Name;
                }

                if (p.Rooms.Count > 0)
                {
                    Room room = p.Rooms[0];
                    ui.HasRoom = true;
                    ui.FloorText = MaterialText(p, room.Id, MaterialSlots.Floor);
                    ui.CeilingText = MaterialText(p, room.Id, MaterialSlots.Ceiling);
                    ui.FloorColor = MaterialColorOrGray(MaterialRules.GetMaterialId(p, room.Id, MaterialSlots.Floor));
                    ui.CeilingColor = MaterialColorOrGray(MaterialRules.GetMaterialId(p, room.Id, MaterialSlots.Ceiling));
                }

                ui.Kind = _selection.KindOf(p);
                string target = _selection.SelectedId;
                string slot = MaterialSlots.Surface;
                switch (ui.Kind)
                {
                    case SelectionKind.Object:
                    {
                        PlacedObject o = p.Objects.Find(x => x.Id == target);
                        CatalogItem item = (o != null && _catalog != null) ? _catalog.GetItem(o.CatalogId) : null;
                        ui.SelectionLabel = "Предмет: " + (item != null ? item.Name : (o != null ? o.CatalogId : "?"));
                        int groupSize = GroupRules.Members(p, target).Count;
                        if (groupSize >= GroupRules.MinMembers) ui.SelectionLabel += " (группа из " + groupSize + ")";
                        ui.IsWallItem = item != null && item.Placement == PlacementRule.Wall;
                        ui.MaterialTitle = "материал предмета";
                        break;
                    }
                    case SelectionKind.Wall:
                    {
                        Wall w = p.Walls.Find(x => x.Id == target);
                        ui.WallIsMain = WallPlacement.IsRoomBoundaryWall(p, w);
                        ui.SelectionLabel = (ui.WallIsMain ? "Основная стена" : "Стена") + (w != null ? " (" + WallRules.Length(w).ToString("0.00") + " м, толщина " + w.Thickness.ToString("0.00") + " м)" : "");
                        ui.WallInRoom = w != null && w.RoomId != null;
                        ui.MaterialTitle = "материал стены";
                        break;
                    }
                    case SelectionKind.Floor:
                        ui.SelectionLabel = "Пол";
                        ui.MaterialTitle = "материал пола";
                        slot = MaterialSlots.Floor;
                        break;
                    case SelectionKind.Ceiling:
                        ui.SelectionLabel = "Потолок";
                        ui.MaterialTitle = "материал потолка";
                        slot = MaterialSlots.Ceiling;
                        break;
                }

                if (ui.Kind != SelectionKind.None && _catalog != null)
                {
                    string current = MaterialRules.GetMaterialId(p, target, slot);
                    ui.CanResetMaterial = current != null;
                    ui.SelectionMaterialText = MaterialText(p, target, slot);
                    ui.SelectionColor = MaterialColorOrGray(current);
                    foreach (MaterialInfo m in MaterialRules.GetAllowedMaterials(p, _catalog, target, slot))
                        ui.Swatches.Add(new SwatchUi { Id = m.Id, Name = m.Name, Color = MaterialColor(m.Id), Current = m.Id == current });
                }
            }
            _ui = ui;
        }

        private void EnsureStyles()
        {
            if (_label != null) return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
            _label.normal.textColor = Color.white;
            _statusLabel = new GUIStyle(_label) { fontStyle = FontStyle.Bold };
            _statusLabel.normal.textColor = new Color(1f, 0.9f, 0.3f);
            _button = new GUIStyle(GUI.skin.button) { fontSize = 14, fixedHeight = 28f };
            _rowButton = new GUIStyle(_button) { alignment = TextAnchor.MiddleLeft };
            _header = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold, fixedHeight = 30f, alignment = TextAnchor.MiddleLeft };
            _swatchDark = new GUIStyle(_button) { fontSize = 12, clipping = TextClipping.Clip };
            _swatchLight = new GUIStyle(_swatchDark);
            SetTextColor(_swatchDark, Color.white);
            SetTextColor(_swatchLight, Color.black);
            _toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 14 };
            _toggle.normal.textColor = Color.white;
            _toggle.onNormal.textColor = Color.white;
            _toggle.hover.textColor = Color.white;
            _toggle.onHover.textColor = Color.white;
        }

        private static void SetTextColor(GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            style.focused.textColor = color;
        }

        private static float Luminance(Color c) { return 0.3f * c.r + 0.59f * c.g + 0.11f * c.b; }

        // ---- сборка меню (описание блоков; рисуют его OnGUI и VR-панель) ----

        private MenuModel _menu = new MenuModel();
        private int _menuVersion;
        private float _nextMenuRefresh;

        /// <summary>Текущее меню: рисуют его экранное меню и VR-панель.</summary>
        public MenuModel Menu { get { return _menu; } }

        /// <summary>Растёт каждый раз, когда меню изменилось (текст, состояние кнопок, набор блоков).</summary>
        public int MenuVersion { get { return _menuVersion; } }

        /// <summary>Нажатие кнопки меню: действие запоминается и выполняется в Update (как и нажатие в экранном меню).</summary>
        public void MenuInvoke(Action action)
        {
            if (action != null) _pending.Enqueue(action);
        }

        private void RefreshMenu()
        {
            MenuModel fresh = BuildMenu(_ui);
            if (_menu != null && _menu.SameAs(fresh)) return;
            _menu = fresh;
            _menuVersion++;
        }

        private bool AddHeader(List<MenuBlock> list, string key, string title)
        {
            bool open = !_closed.Contains(key);
            string k = key;
            list.Add(MenuBlock.Header(title, open, () => { if (!_closed.Remove(k)) _closed.Add(k); }));
            return open;
        }

        private static MenuBlock StepperBlock(string title, float value, Action<float> set, float min, float max, float step)
        {
            float lower = Mathf.Max(min, value - step);
            float upper = Mathf.Min(max, value + step);
            return MenuBlock.Stepper(title, value.ToString("0.0") + " м", () => set(lower), () => set(upper));
        }

        // ---------- вкладки меню ----------
        // Меню разбито на вкладки, чтобы не листать один длинный список. Сверху всегда видны: проект, сообщение,
        // выбранный элемент (нажатие открывает «Правку»), «Отменить» / «Повторить» и сами вкладки.

        private const string TabEdit = "edit";
        private const string TabAdd = "add";
        private const string TabLayers = "layers";
        private const string TabMeasure = "measure";
        private const string TabVariants = "variants";
        private const string TabProject = "project";
        private const string TabProjects = "projects";

        private string _tab = TabProjects;   // при запуске - главный экран со списком проектов

        /// <summary>Открытая вкладка меню.</summary>
        public string Tab { get { return _tab; } }

        /// <summary>Открыть вкладку меню (edit, add, layers, measure, variants, project).</summary>
        public void OpenTab(string tab)
        {
            if (string.IsNullOrEmpty(tab)) return;
            _tab = tab;
        }

        private MenuBlock TabButton(string tab, string title, string icon)
        {
            string t = tab;
            return MenuBlock.Button(title, () => OpenTab(t), true, _tab == tab).WithIcon(icon);
        }

        private static MenuBlock Title(string text)
        {
            return MenuBlock.Status(text);
        }

        private MenuModel BuildMenu(UiState ui)
        {
            var menu = new MenuModel();
            List<MenuBlock> top = menu.Top;
            List<MenuBlock> body = menu.Body;

            // Экраны проектов - отдельная широкая панель. Нет открытого проекта (например, его удалили) - показываем их же.
            if (!ui.HasProject || _tab == TabProjects)
            {
                BuildProjectsScreen(menu, ui.HasProject);
                return menu;
            }

            menu.Page = _tab;
            string variant = ui.ActiveVariantName.Length > 0 ? " · " + ui.ActiveVariantName : "";
            top.Add(MenuBlock.Label(ui.Title + variant + SaveMark() + "   (стен " + ui.Walls + ", предметов " + ui.Objects + ")"));
            top.Add(MenuBlock.Label(EditorVersion + (mixedReality ? " · MR" : " · VR")
                + (_tools != null && _tools.BlockOnReality ? " · ЗАПРЕТ реальности ВКЛ" : " · реальность: только красным")));
            top.Add(MenuBlock.Status("» " + _status).As(MenuTone.Message));
            if (mixedReality && RoomBinding != null && !RoomBinding.Bound)
                top.Add(MenuBlock.Status("Привязка к комнате: " + RoomBinding.Status).As(MenuTone.Warning));
            if (ConfirmPending)
            {
                top.Add(MenuBlock.Status("Внимание: " + _confirmText).As(MenuTone.Warning));
                top.Add(MenuBlock.Row(
                    MenuBlock.Button("Оставить здесь", KeepHere),
                    MenuBlock.Button("Вернуть", PutBack)));
            }
            if (_measure.Active)
                top.Add(MenuBlock.Status("Измерение: " + (_measure.Last != null ? _measure.Last.Describe() + ". " : "") + _measure.Hint()));
            top.Add(MenuBlock.ColorLine(ui.SelectionColor, "Выбрано: " + ui.SelectionLabel
                + (ui.Kind != SelectionKind.None ? " - " + ui.SelectionMaterialText : ""), () => OpenTab(TabEdit)));
            top.Add(MenuBlock.Row(
                MenuBlock.Button("Отменить", UndoAction, ui.CanUndo).WithIcon("undo"),
                MenuBlock.Button("Повторить", RedoAction, ui.CanRedo).WithIcon("redo")));
            top.Add(MenuBlock.Row(TabButton(TabProjects, "Проекты", "open"), TabButton(TabEdit, "Правка", "select"), TabButton(TabAdd, "Добавить", "catalog"), TabButton(TabLayers, "Слои", "layers")));
            top.Add(MenuBlock.Row(TabButton(TabMeasure, "Измерить", "measure"), TabButton(TabVariants, "Варианты", "variants"), TabButton(TabProject, "Ещё", "settings")));

            switch (_tab)
            {
                case TabAdd:
                    AddAddSection(body, ui);
                    break;

                case TabLayers:
                    AddLayersSection(body, ui);
                    break;

                case TabMeasure:
                    AddMeasureSection(body);
                    break;

                case TabVariants:
                    AddVariantsSection(body, ui);
                    break;

                case TabProject:
                    body.Add(Title("Сохранение"));
                    body.Add(MenuBlock.Button("Сохранить и открыть заново", ReopenFromDisk).WithIcon("save"));
                    if (ui.CanUndo) body.Add(MenuBlock.Label("Последнее действие: " + ui.UndoName + ". Действий в истории: " + ui.UndoCount + "."));

                    body.Add(MenuBlock.Space());
                    if (AddHeader(body, "mr", "Режим MR"))
                        AddMixedRealitySection(body);
                    if (AddHeader(body, "scan", "Помещение по скану"))
                        AddScanSection(body);
                    if (AddHeader(body, "columns", "Колонны"))
                        AddColumnsSection(body);
                    if (AddHeader(body, "room", "Потолок"))
                        AddRoomSection(body);
                    if (AddHeader(body, "exchange", "Обмен с телефоном (Android)"))
                        AddExchangeSection(body);
                    // «Реальный стол» - имитация для проверки без шлема: только в редакторе и только пока A не подключила
                    // настоящую проверку реальности (ExternalReality). В шлеме заглушку не показываем.
                    if (Application.isEditor && ExternalReality == null && AddHeader(body, "reality", "Имитация реального стола (только в редакторе)"))
                    {
                        body.Add(MenuBlock.Button(_fakeReality ? "Убрать «реальный стол»" : "Показать «реальный стол»", ToggleReality));
                        body.Add(MenuBlock.Label("Предмет, который пересекается с «реальным столом», становится красным (как и при пересечении со стеной или другим предметом)."));
                    }
                    break;

                default:   // «Правка»: выбор и действия с выбранным
                    body.Add(Title("Выбрать"));
                    body.Add(MenuBlock.Row(
                        MenuBlock.Button("← Предмет", () => SelectCycle(SelectionKind.Object, -1)),
                        MenuBlock.Button("Предмет →", () => SelectCycle(SelectionKind.Object, 1))));
                    body.Add(MenuBlock.Row(
                        MenuBlock.Button("← Стена", () => SelectCycle(SelectionKind.Wall, -1)),
                        MenuBlock.Button("Стена →", () => SelectCycle(SelectionKind.Wall, 1))));
                    body.Add(MenuBlock.Row(
                        MenuBlock.Button("Пол", SelectFloor, ui.HasRoom),
                        MenuBlock.Button("Потолок", SelectCeiling, ui.HasRoom),
                        MenuBlock.Button("Снять выбор", _selection.Clear, ui.Kind != SelectionKind.None)));
                    if (ui.HasRoom)
                    {
                        body.Add(MenuBlock.ColorLine(ui.FloorColor, "Пол: " + ui.FloorText, SelectFloor));
                        body.Add(MenuBlock.ColorLine(ui.CeilingColor, "Потолок: " + ui.CeilingText, SelectCeiling));
                    }
                    body.Add(MenuBlock.Space());
                    body.Add(Title(ui.Kind == SelectionKind.None ? "Выбранный элемент" : "Выбрано: " + ui.SelectionLabel));
                    AddSelectedSection(body, ui);
                    break;
            }

            return menu;
        }

        private void AddSelectedSection(List<MenuBlock> m, UiState ui)
        {
            if (ui.Kind == SelectionKind.None)
            {
                m.Add(MenuBlock.Label("Выберите предмет, стену, пол или потолок: кнопками выше или (в VR) лучом контроллера."));
                return;
            }

            if (ui.Kind == SelectionKind.Object && AddFixedSection(m)) return;   // колонна или закреплённый предмет

            bool mainWall = ui.Kind == SelectionKind.Wall && ui.WallIsMain;
            if (mainWall)
            {
                m.Add(MenuBlock.Label("Основную стену комнаты двигать, крутить и удалять нельзя. Можно покрасить и добавить окно или дверь."));
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Добавить окно", () => AddOpeningToSelected(OpeningType.Window)),
                    MenuBlock.Button("Добавить дверь", () => AddOpeningToSelected(OpeningType.Door))));
            }

            bool movable = (ui.Kind == SelectionKind.Object || ui.Kind == SelectionKind.Wall) && !mainWall;
            if (movable)
            {
                if (ui.IsWallItem)
                {
                    m.Add(MenuBlock.Label("Предмет на стене: вдоль стены и по высоте, шаг 0,25 м."));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("← вдоль стены", () => SlideSelected(-EditorTools.MoveStep)),
                        MenuBlock.Button("вдоль стены →", () => SlideSelected(EditorTools.MoveStep))));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("↑ выше", () => RaiseSelected(EditorTools.MoveStep)),
                        MenuBlock.Button("↓ ниже", () => RaiseSelected(-EditorTools.MoveStep))));
                }
                else
                {
                    m.Add(MenuBlock.Label("Сдвиг на 0,25 м:"));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("← влево", () => MoveSelected(-EditorTools.MoveStep, 0f)),
                        MenuBlock.Button("вправо →", () => MoveSelected(EditorTools.MoveStep, 0f))));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("↑ вперёд", () => MoveSelected(0f, EditorTools.MoveStep)),
                        MenuBlock.Button("↓ назад", () => MoveSelected(0f, -EditorTools.MoveStep))));
                }

                if (ui.Kind == SelectionKind.Wall)
                {
                    m.Add(MenuBlock.Label("Размер стены (длина меняется с конца стены):"));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Длиннее +0,25 м", () => ResizeSelected(EditorTools.LengthStep, 0f)),
                        MenuBlock.Button("Короче -0,25 м", () => ResizeSelected(-EditorTools.LengthStep, 0f))));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Толще +0,05 м", () => ResizeSelected(0f, EditorTools.ThicknessStep)),
                        MenuBlock.Button("Тоньше -0,05 м", () => ResizeSelected(0f, -EditorTools.ThicknessStep))));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Повернуть -90°", () => RotateSelected(-EditorTools.WallRotationStep)),
                        MenuBlock.Button("Повернуть +90°", () => RotateSelected(EditorTools.WallRotationStep))));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Добавить окно", () => AddOpeningToSelected(OpeningType.Window)),
                        MenuBlock.Button("Добавить дверь", () => AddOpeningToSelected(OpeningType.Door))));
                }
                else if (!ui.IsWallItem)
                {
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Повернуть -15°", () => RotateSelected(-15f)),
                        MenuBlock.Button("Повернуть +15°", () => RotateSelected(15f))));
                }

                if (ui.Kind == SelectionKind.Object)
                {
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Дублировать", DuplicateSelected).WithIcon("duplicate"),
                        MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
                    string lockId = _selection.SelectedId;
                    m.Add(MenuBlock.Button("Закрепить на месте", () => SetObjectLocked(lockId, true)));
                }
                else
                {
                    m.Add(MenuBlock.Row(MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
                }
            }

            // Материал выбранного: цветные кнопки только из допустимых для этого элемента.
            m.Add(MenuBlock.Space());
            if (ui.Swatches.Count == 0)
            {
                m.Add(MenuBlock.Label("Для этого элемента материал менять нельзя (в каталоге нет допустимых)."));
                return;
            }

            m.Add(MenuBlock.Label("Сменить " + ui.MaterialTitle + " (отмечен точкой):"));
            if (ui.Kind == SelectionKind.Wall && ui.WallInRoom)
                m.Add(MenuBlock.Check("На все стены комнаты сразу", _wallsAll, () => _wallsAll = !_wallsAll));

            for (int start = 0; start < ui.Swatches.Count; start += 3)
            {
                var cells = new List<MenuBlock>();
                for (int i = start; i < ui.Swatches.Count && i < start + 3; i++)
                {
                    SwatchUi s = ui.Swatches[i];
                    string materialId = s.Id;
                    cells.Add(MenuBlock.Swatch(s.Color, (s.Current ? "• " : "") + s.Name, s.Current, () => ApplyMaterial(materialId)));
                }
                m.Add(MenuBlock.Row(cells.ToArray()));
            }
            m.Add(MenuBlock.Button("Сбросить к умолчанию", ResetMaterial, ui.CanResetMaterial));
        }

        private void AddAddSection(List<MenuBlock> m, UiState ui)
        {
            if (_catalog == null || _categories.Count == 0)
            {
                m.Add(MenuBlock.Label("Каталог не загружен."));
            }
            else
            {
                for (int start = 0; start < _categories.Count; start += 3)
                {
                    var cells = new List<MenuBlock>();
                    for (int i = start; i < _categories.Count && i < start + 3; i++)
                    {
                        int index = i;
                        cells.Add(MenuBlock.Button(_categories[i].Name, () => _categoryIndex = index, true, i == _categoryIndex));
                    }
                    m.Add(MenuBlock.Row(cells.ToArray()));
                }

                CategoryUi category = _categories[Mathf.Clamp(_categoryIndex, 0, _categories.Count - 1)];
                for (int start = 0; start < category.Items.Count; start += 2)
                {
                    var cells = new List<MenuBlock>();
                    for (int i = start; i < category.Items.Count && i < start + 2; i++)
                    {
                        string id = category.Items[i].Id;
                        cells.Add(MenuBlock.Button(category.Items[i].Name, () => AddItem(id)));
                    }
                    m.Add(MenuBlock.Row(cells.ToArray()));
                }
                m.Add(MenuBlock.Label("Предмет появляется рядом с вами (или в центре комнаты). Если свободного места нет, он всё равно появится, красным."));
            }

            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Button("Добавить перегородку", AddPartitionAction, ui.HasRoom).WithIcon("plus"));
        }

        // ---------- варианты планировки (B-04) ----------

        private void AddVariantsSection(List<MenuBlock> m, UiState ui)
        {
            m.Add(MenuBlock.Label("Варианты отличаются расстановкой мебели. Стены, окна, двери и материалы общие. Нажмите на вариант, чтобы открыть его."));
            foreach (VariantUi v in ui.Variants)
            {
                string id = v.Id;
                string text = v.Name + " - предметов: " + v.Objects + (v.Active ? "   (открыт)" : "");
                m.Add(MenuBlock.Button(text, () => SwitchVariant(id), !v.Active, v.Active));
            }
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Новый: копия текущего", () => CreateVariant(true)),
                MenuBlock.Button("Новый: пустой", () => CreateVariant(false))));
            m.Add(MenuBlock.Button("Удалить открытый вариант", DeleteActiveVariant, ui.Variants.Count > 1).As(MenuTone.Danger, "delete"));
        }

        private void SwitchVariant(string variantId)
        {
            Variant v = VariantRules.Find(_projects.Current, variantId);
            if (v == null) return;
            _commands.Execute(new SwitchVariantCommand(variantId, "Открыть «" + v.Name + "»"));
            _selection.Refresh(_projects.Current);
            _status = "Открыт вариант «" + v.Name + "».";
        }

        private void CreateVariant(bool copyCurrent)
        {
            var command = new CreateVariantCommand(copyCurrent);
            _commands.Execute(command);
            _selection.Refresh(_projects.Current);
            Variant v = VariantRules.Find(_projects.Current, command.VariantId);
            _status = "Создан и открыт " + (v != null ? "«" + v.Name + "»" : "новый вариант")
                      + (copyCurrent ? " (копия расстановки)." : " (без мебели).");
        }

        private void DeleteActiveVariant()
        {
            Project p = _projects.Current;
            Variant active = VariantRules.Active(p);
            if (active == null || p.Variants.Count <= 1) { _status = "Последний вариант удалить нельзя."; return; }
            string name = active.Name;
            _commands.Execute(new DeleteVariantCommand(active.Id));
            _selection.Refresh(p);
            Variant now = VariantRules.Active(p);
            _status = "Вариант «" + name + "» удалён. Открыт «" + (now != null ? now.Name : "?") + "». Вернуть: «Отменить».";
        }

        private void AddRoomSection(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Button(showCeiling ? "Скрыть потолок" : "Показать потолок", ToggleCeiling));
            m.Add(MenuBlock.Label("Новая комната или другой проект - на вкладке «Проекты»."));
        }

        // Выбор шаблона и размеров новой комнаты (мастер «Новый проект» на вкладке «Проекты»).
        private void AddTemplateControls(List<MenuBlock> m)
        {
            switch (template)
            {
                case RoomTemplate.LShaped:
                    m.Add(StepperBlock("Ширина", lWidth, v => lWidth = v, 4f, 30f, 0.5f));
                    m.Add(StepperBlock("Глубина", lDepth, v => lDepth = v, 4f, 30f, 0.5f));
                    m.Add(StepperBlock("Вырез: ширина", lCutWidth, v => lCutWidth = v, 1f, 20f, 0.5f));
                    m.Add(StepperBlock("Вырез: глубина", lCutDepth, v => lCutDepth = v, 1f, 20f, 0.5f));
                    break;
                case RoomTemplate.Corridor:
                    m.Add(StepperBlock("Длина", corridorLength, v => corridorLength = v, 3f, 40f, 0.5f));
                    m.Add(StepperBlock("Ширина", corridorWidth, v => corridorWidth = v, 1.2f, 8f, 0.5f));
                    break;
                default:
                    m.Add(StepperBlock("Ширина", rectWidth, v => rectWidth = v, 2f, 30f, 0.5f));
                    m.Add(StepperBlock("Глубина", rectDepth, v => rectDepth = v, 2f, 30f, 0.5f));
                    break;
            }

        }

        // ---- отрисовка в OnGUI (экранное меню) ----

        private void OnGUI()
        {
            if (!showScreenMenu) return;
            EnsureStyles();
            float scale = Mathf.Clamp(Screen.height / 720f, 0.8f, 1.6f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect(8f, 8f, 440f, Screen.height / scale - 16f), GUI.skin.box);

            MenuModel menu = _menu;   // снимок: меняется только в Update, поэтому не «ломается» между Layout и Repaint
            GUILayout.Label(menu.Title, _statusLabel);
            DrawBlocks(menu.Head);
            DrawBlocks(menu.Dialog);
            DrawBlocks(menu.Top);
            DrawBlocks(menu.Bottom);
            GUILayout.Space(4f);

            _scroll = GUILayout.BeginScrollView(_scroll);
            DrawBlocks(menu.Body);
            GUILayout.EndScrollView();

            GUILayout.EndArea();
        }

        private void DrawBlocks(List<MenuBlock> blocks)
        {
            for (int i = 0; i < blocks.Count; i++) DrawBlock(blocks[i]);
        }

        private void Queue(Action action)
        {
            if (action != null) _pending.Enqueue(action);
        }

        private void DrawBlock(MenuBlock b)
        {
            switch (b.Kind)
            {
                case MenuKind.Label:
                    GUILayout.Label(b.Text, _label);
                    break;

                case MenuKind.Status:
                    GUILayout.Label(b.Text, _statusLabel);
                    break;

                case MenuKind.Header:
                    if (GUILayout.Button((b.On ? "[-] " : "[+] ") + b.Text, _header)) Queue(b.Action);
                    break;

                case MenuKind.Button:
                {
                    bool oldEnabled = GUI.enabled;
                    Color oldBack = GUI.backgroundColor;
                    GUI.enabled = oldEnabled && b.Enabled;
                    if (b.On) GUI.backgroundColor = new Color(1f, 0.9f, 0.3f);
                    if (GUILayout.Button(b.Text, _button)) Queue(b.Action);
                    GUI.backgroundColor = oldBack;
                    GUI.enabled = oldEnabled;
                    break;
                }

                case MenuKind.Row:
                    GUILayout.BeginHorizontal();
                    if (b.Cells != null) DrawBlocks(b.Cells);
                    GUILayout.EndHorizontal();
                    break;

                case MenuKind.ColorLine:
                {
                    GUILayout.BeginHorizontal();
                    Rect swatch = GUILayoutUtility.GetRect(18f, 18f, GUILayout.Width(18f), GUILayout.Height(18f));
                    Color oldColor = GUI.color;
                    GUI.color = b.Tint;
                    GUI.DrawTexture(swatch, Texture2D.whiteTexture);
                    GUI.color = oldColor;
                    if (b.Action != null)
                    {
                        if (GUILayout.Button(b.Text, _rowButton)) Queue(b.Action);
                    }
                    else GUILayout.Label(b.Text, _label);
                    GUILayout.EndHorizontal();
                    break;
                }

                case MenuKind.Swatch:
                {
                    Color oldBack = GUI.backgroundColor;
                    GUI.backgroundColor = b.Tint;
                    GUIStyle style = Luminance(b.Tint) > 0.55f ? _swatchLight : _swatchDark;
                    if (GUILayout.Button(b.Text, style)) Queue(b.Action);
                    GUI.backgroundColor = oldBack;
                    break;
                }

                case MenuKind.Check:
                {
                    bool value = GUILayout.Toggle(b.On, b.Text, _toggle);
                    if (value != b.On) Queue(b.Action);
                    break;
                }

                case MenuKind.Stepper:
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(b.Text, _label, GUILayout.Width(190f));
                    if (GUILayout.Button("-", _button, GUILayout.Width(36f))) Queue(b.Action);
                    GUILayout.Label(b.Value, _label, GUILayout.Width(60f));
                    if (GUILayout.Button("+", _button, GUILayout.Width(36f))) Queue(b.Action2);
                    GUILayout.EndHorizontal();
                    break;

                case MenuKind.Space:
                    GUILayout.Space(4f);
                    break;

                case MenuKind.Card:
                    if (GUILayout.Button((b.On ? "• " : "") + b.Text + (b.Note.Length > 0 ? "\n" + b.Note : ""), _button)) Queue(b.Action);
                    break;

                case MenuKind.Field:
                    GUILayout.Label("[ " + b.Text + " ]", _label);
                    break;

                case MenuKind.Columns:
                case MenuKind.Stack:
                    if (b.Cells != null) DrawBlocks(b.Cells);
                    break;
            }
        }

        // =====================================================================
        // Действия меню (выполняются в Update)
        // =====================================================================

        private void Run(Action action)
        {
            try
            {
                ApplyReality();
                action();
            }
            catch (Exception ex)
            {
                _status = "Ошибка: " + ex.Message;
                Debug.LogError(ex);
            }
        }

        private void Report(ToolResult r)
        {
            ShowResult(r);
        }

        // ---------- подтверждение «внутри реального объекта» (FR-207) ----------
        // Предмет не отскакивает: действие выполнено, предмет красный, а в шапке меню появляются кнопки
        // «Оставить здесь» и «Вернуть» (= отмена этого действия). Любое следующее действие считается согласием.
        private string _confirmText;
        private int _confirmUndoCount = -1;
        private string _confirmUndoName;

        /// <summary>Показать результат инструмента (сообщение, предупреждение, при необходимости - вопрос).</summary>
        public void ShowResult(ToolResult r)
        {
            if (r == null) return;
            _status = r.Message + (r.Warning != null && !r.NeedsConfirmation ? " Красный: " + r.Warning : "");
            if (r.NeedsConfirmation && _commands != null)
            {
                _confirmText = r.Warning;
                _confirmUndoCount = _commands.UndoCount;
                _confirmUndoName = _commands.NextUndoName;
            }
        }

        private bool ConfirmPending
        {
            get
            {
                if (_confirmText == null) return false;
                // Было другое действие или отмена - вопрос снимается (история могла упереться в предел, поэтому и имя).
                if (_commands == null || _commands.UndoCount != _confirmUndoCount || _commands.NextUndoName != _confirmUndoName)
                {
                    _confirmText = null;
                    return false;
                }
                return true;
            }
        }

        private void KeepHere()
        {
            _confirmText = null;
            _status = "Оставлено. Предмет пересекается с реальным объектом и подсвечен красным.";
        }

        private void PutBack()
        {
            _confirmText = null;
            if (_commands != null && _commands.CanUndo) _commands.Undo();
            _status = "Возвращено на прежнее место.";
        }

        private bool ToolsReady()
        {
            if (_tools != null && _projects != null && _projects.Current != null) return true;
            _status = "Каталог не загружен, инструменты недоступны.";
            return false;
        }

        private PlanPoint NearPoint()
        {
            PlanPoint near;
            if (TryGetSpawnPoint(out near)) return near;
            Project p = _projects.Current;
            return PlanGeometry.InteriorPoint(p.Rooms[0].Boundary);
        }

        private void SelectCycle(SelectionKind kind, int step)
        {
            string id = _selection.Cycle(_projects.Current, kind, step);
            RefreshUi();
            if (id == null) _status = kind == SelectionKind.Wall ? "Стен нет." : "Предметов нет.";
            else _status = "Выбрано: " + _ui.SelectionLabel + ".";
        }

        private void SelectFloor()
        {
            Project p = _projects.Current;
            if (p.Rooms.Count == 0) return;
            string locked = LockReason(p.Rooms[0].Id);
            if (locked != null) { _status = "Нельзя выбрать пол: " + locked; return; }
            if (IsGhost(p.Rooms[0].Id)) { _status = "В режиме MR пол невидим и не выбирается."; return; }
            _selection.SelectRoomPart(p.Rooms[0].Id, EditorSelection.PartFloor);
            _status = "Выбран пол.";
        }

        private void SelectCeiling()
        {
            Project p = _projects.Current;
            if (p.Rooms.Count == 0) return;
            string locked = LockReason(p.Rooms[0].Id);
            if (locked != null) { _status = "Нельзя выбрать потолок: " + locked; return; }
            if (IsGhost(p.Rooms[0].Id)) { _status = "В режиме MR потолок невидим и не выбирается."; return; }
            _selection.SelectRoomPart(p.Rooms[0].Id, EditorSelection.PartCeiling);
            _status = "Выбран потолок.";
        }

        private void AddItem(string catalogId)
        {
            if (!ToolsReady()) return;
            ToolResult r = _tools.AddFromCatalog(catalogId, NearPoint());
            Report(r);
            if (r.Success && r.ObjectId != null) _selection.Select(r.ObjectId);
        }

        private void AddPartitionAction()
        {
            if (!ToolsReady()) return;
            ToolResult r = _tools.AddPartition(NearPoint());
            Report(r);
            if (r.Success && r.ObjectId != null) _selection.Select(r.ObjectId);
        }

        private void MoveSelected(float dx, float dz)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.MoveBy(_selection.SelectedId, dx, dz));
        }

        private void SlideSelected(float meters)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.SlideBy(_selection.SelectedId, meters));
        }

        private void RaiseSelected(float meters)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.RaiseBy(_selection.SelectedId, meters));
        }

        private void ResizeSelected(float deltaLength, float deltaThickness)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.ResizeWall(_selection.SelectedId, deltaLength, deltaThickness));
        }

        private void RotateSelected(float degrees)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.RotateBy(_selection.SelectedId, degrees));
        }

        private void DuplicateSelected()
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            ToolResult r = _tools.Duplicate(_selection.SelectedId);
            Report(r);
            if (r.Success && r.ObjectId != null) _selection.Select(r.ObjectId);
        }

        private void DeleteSelected()
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.Delete(_selection.SelectedId));
        }

        private void AddOpeningToSelected(OpeningType type)
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.AddOpening(_selection.SelectedId, type));
        }

        private void ToggleReality()
        {
            _fakeReality = !_fakeReality;
            ApplyReality();
            _status = _fakeReality ? "«Реальный стол» показан." : "«Реальный стол» убран.";
            if (_externalReality != null) _status += " Подключён настоящий сервис реальности, имитация не проверяется.";
            Rebuild();
        }

        private void ToggleCeiling()
        {
            showCeiling = !showCeiling;
            Rebuild();
        }

        private void UndoAction()
        {
            string name = _commands.NextUndoName;
            _commands.Undo();
            _status = "Отменено: " + name + ".";
        }

        private void RedoAction()
        {
            string name = _commands.NextRedoName;
            _commands.Redo();
            _status = "Повторено: " + name + ".";
        }

        // ---------- материалы (B-12) ----------

        private string SlotOfSelection(SelectionKind kind)
        {
            if (kind == SelectionKind.Floor) return MaterialSlots.Floor;
            if (kind == SelectionKind.Ceiling) return MaterialSlots.Ceiling;
            return MaterialSlots.Surface;
        }

        private void ApplyMaterial(string materialId)
        {
            Project p = _projects.Current;
            SelectionKind kind = _selection.KindOf(p);
            if (kind == SelectionKind.None) { _status = "Сначала выберите элемент."; return; }

            string target = _selection.SelectedId;
            MaterialInfo info = _catalog.GetMaterial(materialId);
            string name = info != null ? info.Name : materialId;

            if (kind == SelectionKind.Wall && _wallsAll)
            {
                Wall wall = p.Walls.Find(w => w.Id == target);
                if (wall != null && wall.RoomId != null)
                {
                    _commands.Execute(MaterialCommands.ApplyToRoomWalls(p, wall.RoomId, materialId, _catalog));
                    _status = "Все стены комнаты: " + name + ".";
                    return;
                }
            }

            _commands.Execute(new SetMaterialCommand(target, SlotOfSelection(kind), materialId, _catalog));
            _status = _ui.SelectionLabel + ": " + name + ".";
        }

        private void ResetMaterial()
        {
            Project p = _projects.Current;
            SelectionKind kind = _selection.KindOf(p);
            if (kind == SelectionKind.None) return;
            string target = _selection.SelectedId;

            if (kind == SelectionKind.Wall && _wallsAll)
            {
                Wall wall = p.Walls.Find(w => w.Id == target);
                if (wall != null && wall.RoomId != null)
                {
                    var commands = new List<ICommand>();
                    foreach (Wall w in p.Walls)
                        if (w.RoomId == wall.RoomId)
                            commands.Add(new SetMaterialCommand(w.Id, MaterialSlots.Surface, null, _catalog));
                    _commands.Execute(new CompositeCommand("Сбросить материалы стен", commands));
                    _status = "Материалы всех стен комнаты сброшены.";
                    return;
                }
            }

            _commands.Execute(new SetMaterialCommand(target, SlotOfSelection(kind), null, _catalog));
            _status = "Материал сброшен к умолчанию.";
        }

        private void ReopenFromDisk()
        {
            _projects.Save();
            string id = _projects.Current.Id;

            _projects.ProjectChanged -= Rebuild;
            _projects = new ProjectService(new ProjectStorage(_storageDir)) { ScanCatalog = _catalog };
            _projects.Load(id);
            AttachCommands();
            Rebuild();

            _status = "Проект записан на диск и открыт заново. Предметов: " + _projects.Current.Objects.Count + ".";
        }

        // Разбиение многоугольника на треугольники (метод "отсечения ушей").
        private static int[] Triangulate(List<Vector2> pts)
        {
            var result = new List<int>();
            int n = pts.Count;
            if (n < 3) return result.ToArray();

            var idx = new List<int>();
            for (int i = 0; i < n; i++) idx.Add(i);

            float area = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % n];
                area += a.x * b.y - b.x * a.y;
            }
            if (area < 0f) idx.Reverse();

            int guard = 0;
            while (idx.Count > 3 && guard++ < 1000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int i0 = idx[(i + idx.Count - 1) % idx.Count];
                    int i1 = idx[i];
                    int i2 = idx[(i + 1) % idx.Count];
                    Vector2 a = pts[i0], b = pts[i1], c = pts[i2];
                    if (Cross(b - a, c - b) <= 0f) continue;

                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == i0 || j == i1 || j == i2) continue;
                        if (PointInTriangle(pts[j], a, b, c)) { inside = true; break; }
                    }
                    if (inside) continue;

                    result.Add(i0); result.Add(i1); result.Add(i2);
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break;
            }
            if (idx.Count == 3) { result.Add(idx[0]); result.Add(idx[1]); result.Add(idx[2]); }
            return result.ToArray();
        }

        private static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a);
            float d2 = Cross(c - b, p - b);
            float d3 = Cross(a - c, p - c);
            bool hasNeg = d1 < 0f || d2 < 0f || d3 < 0f;
            bool hasPos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNeg && hasPos);
        }
    }
}
