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
    /// ни в VR (видна мебель модели кабинета); её коллайдеры и проверка пересечений остаются.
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
        private int _walls, _floors, _ceilings, _openings, _scanObjects;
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
            Debug.Log($"[MrView] ready: hide in MR walls {hideExistingWalls}, floor {hideFloor}, ceiling {hideCeiling}, openings {hideOpeningsInExistingWalls}; also in VR {hideAlsoInVr}, scan furniture {hideScanFurniture}");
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
            if (_architecture.Count != _lastLogged)
            {
                _lastLogged = _architecture.Count;
                Debug.Log($"[MrView] view rebuilt: {_architecture.Count} parts (walls {_walls}, floor {_floors}, ceiling {_ceilings}, openings {_openings}), scan objects {_scanObjects}, mode {(IsMr ? "MR" : "VR")}");
            }
        }

        private void OnModeChanged(AppMode mode)
        {
            Collect();
            Apply(mode == AppMode.MR);
            bool hidden = mode == AppMode.MR || hideAlsoInVr;
            Debug.Log($"[MrView] mode {mode}: project architecture {(hidden ? "hidden" : "shown")} ({_architecture.Count} parts), scan objects hidden {hideScanFurniture} ({_scanObjects})");
        }

        // Собрать формы существующей архитектуры из текущей перерисовки.
        private void Collect()
        {
            _architecture.Clear();
            _scanFurniture.Clear();
            _walls = _floors = _ceilings = _openings = _scanObjects = 0;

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
                }
                else if (n.StartsWith(DoorPrefix) || n.StartsWith(WindowPrefix))
                {
                    string id = n.StartsWith(DoorPrefix) ? n.Substring(DoorPrefix.Length) : n.Substring(WindowPrefix.Length);
                    if (hiddenOpenings.Contains(id) && Add(child.GetComponent<Renderer>())) _openings++;
                }
            }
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
            if (hideScanFurniture)
                foreach (Renderer r in _scanFurniture)
                    if (r != null) r.enabled = false;
        }
    }
}