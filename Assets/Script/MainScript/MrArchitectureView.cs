using System.Collections.Generic;
using UnityEngine;
using XRInterior.Contracts;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XRInterior.Reality
{
    /// <summary>
    /// Вид архитектуры проекта в MR. Владелец: разработчик A.
    /// В MR реальная комната и так видна, поэтому существующие стены (State = Existing), их проёмы,
    /// пол и потолок проекта не рисуются: они только закрывали бы реальность и давали пятна из-за перекрытия глубиной.
    /// Выключается только Renderer; коллайдеры остаются, поэтому луч по-прежнему выбирает стену, пол и потолок
    /// (например, чтобы покрасить). Жёлтые метки выбора не трогаются.
    /// Новые стены (Proposed) и предметы видны всегда. В VR всё рисуется как обычно.
    /// После каждой перерисовки редактора B (ViewRebuilt) список собирается заново по дочерним объектам
    /// «Предпросмотр»: «Стена id/Форма», «Пол …», «Потолок …», «Дверь id», «Окно id». Код B не меняется.
    /// Hide Also In Vr: прятать существующую архитектуру и в VR (в VR вместо неё модель кабинета C, TwinAligner).
    /// Hide Scan Furniture: мебель из скана (B-03, «… (из скана)») не рисуется ни в MR (видна настоящая),
    /// ни в VR (видна мебель модели кабинета; с галочкой Show Scan Furniture In Vr мебель скана в VR видна); её коллайдеры и проверка пересечений остаются.
    /// Lock Scan Structure (18.12): колонны и перегородки из скана (SourceId COLUMN_…, INNER_WALL_…, их собирает RealityService)
    /// нельзя взять лучом; остальную мебель из скана (столы, шкафы, стулья) двигать можно.
    /// Lock All Scan Furniture: запретить брать лучом вообще всё, что пришло со сканом.
    /// </summary>
    public class MrArchitectureView : MonoBehaviour
    {
        [Tooltip("Редактор B. Если пусто, ищется в сцене.")]
        [SerializeField] private ProjectPreview preview;
        [Tooltip("Режим VR/MR. Если пусто, ищется в сцене.")]
        [SerializeField] private ModeService modeService;

        [Header("Что прятать в MR")]
        [SerializeField] private bool hideExistingWalls = true;
        [SerializeField] private bool hideFloor = true;
        [SerializeField] private bool hideCeiling = true;
        [Tooltip("Двери и окна в существующих стенах (в MR видны настоящие).")]
        [SerializeField] private bool hideOpeningsInExistingWalls = true;

        [Header("Цифровой двойник (кабинет C)")]
        [Tooltip("Прятать существующие стены, пол, потолок и проёмы и в VR (там видна модель кабинета).")]
        [SerializeField] private bool hideAlsoInVr = false;
        [Tooltip("Не рисовать мебель из скана ни в MR, ни в VR (коллайдеры остаются).")]
        [SerializeField] private bool hideScanFurniture = false;
        [Tooltip("Но в VR мебель из скана всё же показать: настоящие столы видны, о них не ударишься.")]
        [SerializeField] private bool showScanFurnitureInVr = true;

        [Header("Что из скана нельзя взять лучом")]
        [Tooltip("Колонны и перегородки из скана нельзя взять лучом (их коллайдеры выключаются). " +
                 "Запрет ставить в них новую мебель остаётся (он проверяет данные проекта и скана, не коллайдеры).")]
        [SerializeField] private bool lockScanStructure = true;
        [Tooltip("Метки скана, которые считаются конструкцией (начало SourceId объекта).")]
        [SerializeField] private string[] structureLabels = { "COLUMN", "INNER_WALL" };
        [Tooltip("Запретить брать лучом ВСЁ, что пришло со сканом (и столы, и шкафы).")]
        [SerializeField] private bool lockAllScanFurniture = false;

        private const string WallPrefix = "Стена ";
        private const string FloorPrefix = "Пол ";
        private const string CeilingPrefix = "Потолок ";
        private const string DoorPrefix = "Дверь ";
        private const string WindowPrefix = "Окно ";
        private const string HiddenSuffix = "(скрыт)";
        private const string ObjectPrefix = "Объект ";
        private const string FromScanMark = "(из скана)";

        private readonly List<Renderer> _architecture = new List<Renderer>();
        private readonly List<Renderer> _scanFurniture = new List<Renderer>();
        private readonly HashSet<Renderer> _scanHiddenByUs = new HashSet<Renderer>();   // включаем обратно только то, что сами выключили
        private readonly List<Collider> _lockedColliders = new List<Collider>();
        private int _walls, _floors, _ceilings, _openings, _scanObjects, _lockedObjects;
        private int _lastLogged = -1;
        private bool _subscribed;

        private void Awake()
        {
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (modeService == null) modeService = FindFirstObjectByType<ModeService>();
            if (preview == null)
            {
                Debug.LogWarning("[MrView] ProjectPreview not found, MR view is off");
                enabled = false;
                return;
            }
            preview.ViewRebuilt += OnViewRebuilt;
            _subscribed = true;
            if (modeService != null) modeService.ModeChanged += OnModeChanged;
            Debug.Log($"[MrView] ready: hide in MR walls {hideExistingWalls}, floor {hideFloor}, ceiling {hideCeiling}, openings {hideOpeningsInExistingWalls}; also in VR {hideAlsoInVr}, scan furniture {hideScanFurniture}; lock structure {lockScanStructure}, lock all scan {lockAllScanFurniture}");
        }

        private void OnDestroy()
        {
            if (_subscribed && preview != null) preview.ViewRebuilt -= OnViewRebuilt;
            if (modeService != null) modeService.ModeChanged -= OnModeChanged;
        }

        private bool IsMr => modeService == null || modeService.CurrentMode == AppMode.MR;

        private void OnViewRebuilt()
        {
            Collect();
            Apply(IsMr);
            int key = _architecture.Count * 1000 + _lockedObjects;
            if (key != _lastLogged)
            {
                _lastLogged = key;
                Debug.Log($"[MrView] view rebuilt: {_architecture.Count} parts (walls {_walls}, floor {_floors}, ceiling {_ceilings}, openings {_openings}), " +
                          $"scan objects {_scanObjects}, locked {_lockedObjects}, mode {(IsMr ? "MR" : "VR")}");
            }
        }

        private void OnModeChanged(AppMode mode)
        {
            Collect();
            Apply(mode == AppMode.MR);
            bool hidden = mode == AppMode.MR || hideAlsoInVr;
            Debug.Log($"[MrView] mode {mode}: project architecture {(hidden ? "hidden" : "shown")} ({_architecture.Count} parts), scan objects hidden {hideScanFurniture && (mode == AppMode.MR || !showScanFurnitureInVr)} ({_scanObjects}), locked {_lockedObjects}");
        }

        // Собрать формы существующей архитектуры из текущей перерисовки.
        private void Collect()
        {
            _architecture.Clear();
            _scanFurniture.Clear();
            _lockedColliders.Clear();
            _scanHiddenByUs.RemoveWhere(r => r == null);
            _walls = _floors = _ceilings = _openings = _scanObjects = _lockedObjects = 0;

            Transform view = preview.ViewRoot;
            Project p = preview.Projects != null ? preview.Projects.Current : null;
            if (view == null || p == null) return;

            var existingWalls = new HashSet<string>();
            foreach (Wall w in p.Walls)
                if (w != null && w.State == ElementState.Existing) existingWalls.Add(w.Id);

            var hiddenOpenings = new HashSet<string>();
            if (hideOpeningsInExistingWalls)
                foreach (Opening o in p.Openings)
                    if (o != null && o.WallId != null && existingWalls.Contains(o.WallId)) hiddenOpenings.Add(o.Id);

            // Объекты проекта по id: у объекта из скана SourceId = id объёма скана (например COLUMN_05).
            var sourceById = new Dictionary<string, string>();
            foreach (PlacedObject o in p.Objects)
                if (o != null && o.Id != null) sourceById[o.Id] = o.SourceId;

            foreach (Transform child in view)
            {
                string n = child.name;
                if (hideExistingWalls && n.StartsWith(WallPrefix))
                {
                    if (!existingWalls.Contains(n.Substring(WallPrefix.Length))) continue;
                    Transform body = child.Find("Форма");   // у B форма стены в «Форма», метки выбора в «Выбран»
                    if (body != null && Add(body.GetComponent<Renderer>())) _walls++;
                }
                else if (n.StartsWith(FloorPrefix))
                {
                    // Пол скрытого слоя архитектуры B уже невидим: не трогаем, иначе в VR он бы появился.
                    if (hideFloor && !n.EndsWith(HiddenSuffix) && Add(child.GetComponent<Renderer>())) _floors++;
                }
                else if (n.StartsWith(CeilingPrefix))
                {
                    if (hideCeiling && Add(child.GetComponent<Renderer>())) _ceilings++;
                }
                else if (n.StartsWith(ObjectPrefix) && n.Contains(FromScanMark))
                {
                    // Мебель из скана: все формы предмета (блок, модель, тень), кроме жёлтой метки выбора.
                    _scanObjects++;
                    foreach (Renderer r in child.GetComponentsInChildren<Renderer>(true))
                        if (r.gameObject.name != "Метка") _scanFurniture.Add(r);

                    if (lockAllScanFurniture || (lockScanStructure && IsStructure(ObjectIdFromName(n), sourceById)))
                    {
                        _lockedObjects++;
                        _lockedColliders.AddRange(child.GetComponentsInChildren<Collider>(true));
                    }
                }
                else if (n.StartsWith(DoorPrefix) || n.StartsWith(WindowPrefix))
                {
                    string id = n.StartsWith(DoorPrefix) ? n.Substring(DoorPrefix.Length) : n.Substring(WindowPrefix.Length);
                    if (hiddenOpenings.Contains(id) && Add(child.GetComponent<Renderer>())) _openings++;
                }
            }
        }

        // Имя корня у B: «Объект {название}[ [пересечение]] ({id})» — id в последних скобках.
        private static string ObjectIdFromName(string name)
        {
            int close = name.LastIndexOf(')');
            int open = close > 0 ? name.LastIndexOf('(', close) : -1;
            return open >= 0 ? name.Substring(open + 1, close - open - 1) : null;
        }

        private bool IsStructure(string objectId, Dictionary<string, string> sourceById)
        {
            if (objectId == null || !sourceById.TryGetValue(objectId, out string source) || string.IsNullOrEmpty(source)) return false;
            foreach (string label in structureLabels)
                if (!string.IsNullOrEmpty(label) && source.StartsWith(label, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private bool Add(Renderer r)
        {
            if (r == null) return false;
            _architecture.Add(r);
            return true;
        }

        private void Apply(bool mr)
        {
            bool hideArchitecture = mr || hideAlsoInVr;
            foreach (Renderer r in _architecture)
                if (r != null) r.enabled = !hideArchitecture;
            bool hideScan = hideScanFurniture && (mr || !showScanFurnitureInVr);
            foreach (Renderer r in _scanFurniture)
            {
                if (r == null) continue;
                if (hideScan)
                {
                    if (r.enabled) { r.enabled = false; _scanHiddenByUs.Add(r); }
                }
                else if (_scanHiddenByUs.Remove(r)) r.enabled = true;
            }
            foreach (Collider c in _lockedColliders)
                if (c != null) c.enabled = false;
        }
    }
}