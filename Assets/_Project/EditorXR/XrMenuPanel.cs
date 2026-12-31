// VR-панель меню: то же меню, что и экранное (OnGUI), но в виде панели в 3D-пространстве, до которой достаёт луч контроллера.
// Панель целиком создаётся из кода: Canvas в режиме World Space, TrackedDeviceGraphicRaycaster (его ждёт XR Interaction Toolkit)
// и, если в сцене его нет, EventSystem с XR UI Input Module.
// Содержимое берётся из ProjectPreview.Menu (список блоков), нажатия уходят в ProjectPreview.MenuInvoke, поэтому
// кнопки в VR и на экране всегда одинаковы, а правил здесь нет.
//
// Раскладка (Figma): список проектов и мастер - одна широкая панель; редактор - несколько отдельных панелей дугой вокруг
// пользователя: строка сверху, инструменты слева, разделы справа, открытая страница рядом с ними, полоска снизу.
// Середина свободна, комнату видно. Каждая панель - свой Canvas («остров») и повёрнута к пользователю лицом.
//
// Где панели (выбирает пользователь кнопкой справа вверху, выбор запоминается):
//  - «Следовать за мной» (по умолчанию): пока смотришь на панели, они стоят и по ним удобно целиться; повернулся или
//    отошёл - плавно догоняют и снова встают перед лицом;
//  - «Оставить здесь»: стоят на месте; левая кнопка ≡ на контроллере или клавиша M (в симуляторе) ставит их перед собой;
//  - «Закрепить на руке»: уменьшаются, встают в одну плоскость и крепятся над левым контроллером, нажимать - лучом правого.
// Кнопка ≡ (M), когда панели и так перед глазами, прячет их. Если стена близко, панели встают перед ней и становятся
// меньше ровно настолько, чтобы выглядеть так же.
// Страницы строит ProjectPreview; при смене страницы список прокручивается к началу.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.EditorXR
{
    public enum PanelPlace { Follow, Stay, Wrist }

    [DisallowMultipleComponent]
    public class XrMenuPanel : MonoBehaviour
    {
        [Header("Предпросмотр проекта (если пусто, ищется в сцене)")]
        public ProjectPreview preview;

        [Header("Камера пользователя (если пусто, берётся главная камера)")]
        public Camera head;

        [Header("Положение панели")]
        [Tooltip("Расстояние от пользователя до панели, м")]
        public float distance = 1.4f;
        [Tooltip("На сколько верхний край панели выше уровня глаз, м")]
        public float topAboveEyes = 0.36f;
        [Tooltip("Где стоят панели при первом запуске. Потом запоминается выбор пользователя")]
        public PanelPlace firstPlace = PanelPlace.Follow;
        [Tooltip("Следовать: на сколько градусов надо отвернуться, чтобы панели поехали за взглядом")]
        public float followAngle = 32f;
        [Tooltip("Следовать: на сколько метров надо отойти, чтобы панели поехали следом")]
        public float followStep = 0.25f;
        [Tooltip("Скорость, с которой панели догоняют пользователя")]
        public float followSpeed = 5f;

        [Header("Панель на руке")]
        [Tooltip("Левый контроллер. Если пусто, ищется объект с именем вроде «Left Controller»")]
        public Transform leftHand;
        [Tooltip("Во сколько раз панель на руке меньше, чем в воздухе")]
        public float wristScale = 0.38f;
        [Tooltip("Насколько панель на руке выше контроллера, м")]
        public float wristLift = 0.12f;

        [Header("Диагностика")]
        [Tooltip("Писать в Console каждое нажатие кнопки панели (пока проверяем VR-интерфейс без гарнитуры)")]
        public bool logClicks = true;

        [Header("Мышь (проверка на компьютере без шлема)")]
        [Tooltip("Нажимать кнопки панели левой кнопкой мыши и листать список колесом. На Quest мыши нет, там это ни на что не влияет.")]
        public bool mouseControl = true;
        [Tooltip("На сколько пикселей панели сдвигается список за один щелчок колеса")]
        public float wheelStep = 90f;

        [Header("Размер панелей")]
        [Tooltip("Размер одного пикселя панели в метрах")]
        public float pixelsToMeters = 0.001f;
        [Tooltip("Окно страницы в редакторе: ширина и наибольшая высота")]
        public Vector2 pageSize = new Vector2(680f, 664f);
        [Tooltip("Широкая панель (экраны проектов)")]
        public Vector2 wideSize = new Vector2(1216f, 720f);

        // Одна панель: свой Canvas, потому что у повёрнутой части общего Canvas не работает обрезка прокрутки.
        private sealed class Island
        {
            public RectTransform Rect;
            public Canvas Canvas;
            public TrackedDeviceGraphicRaycaster Raycaster;
            public float Angle, Top, Pitch, Nearer;   // градусы вправо от середины; пиксели вниз от верха; наклон; ближе к глазам, м
            public bool Shown { get { return Rect.gameObject.activeSelf; } }
        }

        private readonly List<Island> _islands = new List<Island>();
        private Island _main, _header, _tools, _sections, _strip, _dock, _restore;
        private bool _arc;
        private bool _dockOpen;
        private RectTransform _root;
        private RectTransform _topBox;
        private RectTransform _content;
        private ScrollRect _scroll;
        private GameObject _scrollRoot;
        private bool _built;
        private bool _collapsed;
        private int _builtVersion = -1;
        private bool _placed;
        private bool _following;
        private Vector3 _flat = Vector3.forward;
        private PanelPlace _place;
        private float _fit = 1f;          // уменьшение, когда стена близко
        private const string PlaceKey = "ui.panels.place";
        private bool _onWrist { get { return _place == PanelPlace.Wrist; } }
        private bool _hidden;
        private string _builtPage;
        private Text _title;
        private RectTransform _headBox;
        private RectTransform _bottomBox;
        private RectTransform _middle;
        private RectTransform _barButtons;
        private RectTransform _column;
        private RectTransform _dialog;       // затемнение поверх панели; null - окна нет
        private InputAction _summon;
        private InputAction _leftGrip;
        private int _pressed;
        private float _lastDown;
        private bool _deferLogged;
        private readonly List<XrMenuButtonProbe> _probes = new List<XrMenuButtonProbe>();
        private float _lastFire = -10f;
        private bool _lockedLogged;

        // Цвета, шрифт и скругления - из общего стиля UiTheme (Figma).
        private const float RailWidth = 124f;         // узкая колонка: иконка и подпись под ней
        private const float SectionsWidth = 256f;     // разделы, когда страница закрыта
        private const float HeaderHeight = 88f;
        private const float RowTop = 104f;            // верх панелей под строкой
        private const float StripTop = 790f;
        private const float StageHeight = 940f;       // высота всей раскладки: по ней ставится панель на руке

        // ---------- запуск ----------

        private void Awake()
        {
            EnsureEventSystem();
        }

        private void Start()
        {
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>();
            if (preview == null)
            {
                Debug.LogError("XrMenuPanel: в сцене нет ProjectPreview.");
                enabled = false;
                return;
            }

            _place = (PanelPlace)Mathf.Clamp(PlayerPrefs.GetInt(PlaceKey, (int)firstPlace), 0, 2);
            BuildShell();
            _built = true;

            // Позвать или спрятать панель: левая ≡ на контроллере, M на клавиатуре (симулятор).
            // ≡ вместе с левым grip занято отладкой A, поэтому при зажатом grip панель не реагирует.
            _summon = new InputAction("Позвать меню", InputActionType.Button);
            _summon.AddBinding("<XRController>{LeftHand}/menuButton");
            _summon.AddBinding("<Keyboard>/m");
            _summon.Enable();
            _leftGrip = new InputAction("Левый grip", InputActionType.Button, "<XRController>{LeftHand}/gripPressed");
            _leftGrip.Enable();
        }

        private void OnDestroy()
        {
            if (_summon != null) _summon.Dispose();
            if (_leftGrip != null) _leftGrip.Dispose();
        }

        // Лучи контроллеров нажимают кнопки только через XR UI Input Module на EventSystem.
        private static void EnsureEventSystem()
        {
            EventSystem system = FindFirstObjectByType<EventSystem>();
            if (system == null)
            {
                system = new GameObject("EventSystem").AddComponent<EventSystem>();
                Debug.Log("XrMenuPanel: в сцене не было EventSystem, создан новый.");
            }

            if (system.GetComponent<XRUIInputModule>() != null) return;

            // Другие модули ввода (обычный или Input System UI) мешают XR-модулю, поэтому выключаем их.
            foreach (BaseInputModule other in system.GetComponents<BaseInputModule>())
                other.enabled = false;

            XRUIInputModule module = system.gameObject.AddComponent<XRUIInputModule>();
            // Модуль, созданный из кода, не получает настроек ввода мыши, тачскрина и геймпада, они нам и не нужны.
            TrySet(module, "enableMouseInput", false);
            TrySet(module, "enableTouchInput", false);
            TrySet(module, "enableGamepadInput", false);
            TrySet(module, "enableJoystickInput", false);
            Debug.Log("XrMenuPanel: на EventSystem добавлен XR UI Input Module.");
        }

        private static void TrySet(object target, string propertyName, object value)
        {
            PropertyInfo property = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.CanWrite) property.SetValue(target, value, null);
        }

        // ---------- каркас панели ----------

        private Island NewIsland(string islandName, float width, float height, int order)
        {
            RectTransform rect = NewRect(islandName, null);
            rect.SetParent(transform, false);
            Canvas canvas = rect.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = GetHead();
            canvas.sortingOrder = order;   // ближние окна рисуются и нажимаются раньше
            rect.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;   // чётче текст при взгляде вблизи

            var island = new Island { Rect = rect, Canvas = canvas, Raycaster = rect.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>() };
            rect.pivot = new Vector2(0.5f, 1f);   // положение панели - середина её верхнего края
            rect.sizeDelta = new Vector2(width, height);
            Image background = rect.gameObject.AddComponent<Image>();
            Skin(background, UiTheme.Panel, UiTheme.RadiusPanel);
            _islands.Add(island);
            return island;
        }

        private static void Pad(RectTransform rect, int padding)
        {
            rect.GetComponent<LayoutGroup>().padding = new RectOffset(padding, padding, padding, padding);
        }

        private void BuildShell()
        {
            gameObject.name = "VR-панель меню";

            _header = NewIsland("Строка редактора", 1216f, HeaderHeight, 0);
            AddRow(_header.Rect, 8f);
            _header.Rect.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(24, 12, 12, 12);

            _tools = NewIsland("Инструменты", RailWidth, 100f, 0);
            AddVertical(_tools.Rect, 8f);
            Pad(_tools.Rect, 12);

            _sections = NewIsland("Разделы", SectionsWidth, 100f, 0);
            AddVertical(_sections.Rect, 8f);
            Pad(_sections.Rect, 12);

            _strip = NewIsland("Полоска действий", 960f, 100f, 1);
            AddVertical(_strip.Rect, 10f);
            Pad(_strip.Rect, 14);
            _strip.Rect.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _dock = NewIsland("Положение панелей", 340f, 100f, 3);
            AddVertical(_dock.Rect, 8f);
            Pad(_dock.Rect, 12);
            _dock.Rect.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _restore = NewIsland("Вернуть панели", 300f, 88f, 0);
            AddVertical(_restore.Rect, 0f);
            Pad(_restore.Rect, 12);
            MakeButton(_restore.Rect, "Показать панели", UiTheme.Surface, UiTheme.Text, () => SetCollapsed(false), true, 64f, -1f, false, "panel");

            _main = NewIsland("Страница", wideSize.x, wideSize.y, 0);
            _root = _main.Rect;
            AddVertical(_root, 12f);
            Pad(_root, 20);
            BuildHeaderBar();

            // Середина: состояние, прокрутка, действия.
            _middle = NewRect("Середина", _root);
            _middle.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
            AddVertical(_middle, 12f);
            _column = _middle;

            _topBox = NewRect("Состояние", _column);
            AddVertical(_topBox, 8f);

            BuildScrollArea();

            _bottomBox = NewRect("Действия", _column);
            AddVertical(_bottomBox, 8f);
            _bottomBox.gameObject.SetActive(false);
        }

        // Где стоит каждая панель и какие из них сейчас видны.
        private void ApplyLayout(MenuModel menu)
        {
            bool page = menu.PageTitle.Length > 0;
            Place(_header, 0f, 0f);
            Place(_tools, -29f, RowTop);
            Place(_sections, page ? 29f : 26f, RowTop);
            Place(_main, _arc ? 11.8f : 0f, _arc ? RowTop : 0f);
            Place(_strip, 0f, StripTop, 20f);
            Place(_dock, _arc ? 17.5f : 16f, RowTop - 8f, 0f, 0.08f);
            Place(_restore, 0f, StripTop, 20f);

            Show(_header, !_collapsed && _arc);
            Show(_tools, !_collapsed && _arc);
            Show(_sections, !_collapsed && _arc);
            Show(_main, !_collapsed && (!_arc || page));
            Show(_strip, !_collapsed && _arc && menu.Strip.Count > 0);
            Show(_dock, !_collapsed && _dockOpen);
            Show(_restore, _collapsed);
        }

        private void Place(Island island, float angle, float top, float pitch = 0f, float nearer = 0f)
        {
            island.Angle = angle;
            island.Top = top;
            island.Pitch = pitch;
            island.Nearer = nearer;
            island.Rect.localScale = Vector3.one * pixelsToMeters;
            float turn = angle * Mathf.Deg2Rad, y = -top * pixelsToMeters;
            if (_onWrist)   // на руке всё в одной плоскости
            {
                island.Rect.localPosition = new Vector3(turn * distance, y, -nearer);
                island.Rect.localRotation = Quaternion.identity;
                return;
            }
            // Дуга: центр - глаза пользователя, до любой панели одно расстояние, и каждая смотрит на него.
            float radius = distance - nearer;
            island.Rect.localPosition = new Vector3(Mathf.Sin(turn) * radius, y, Mathf.Cos(turn) * radius - distance);
            island.Rect.localRotation = Quaternion.Euler(pitch, angle, 0f);
        }

        private static void Show(Island island, bool on)
        {
            if (island.Shown != on) island.Rect.gameObject.SetActive(on);
        }

        private void BuildHeaderBar()
        {
            RectTransform bar = NewRect("Шапка", _root);
            LayoutElement barSize = bar.gameObject.AddComponent<LayoutElement>();
            barSize.minHeight = 64f;
            barSize.preferredHeight = 64f;
            barSize.flexibleHeight = 0f;   // иначе шапка забирает часть высоты у списка
            AddRow(bar, 8f);

            _title = MakeText(bar, "Меню", 32, true, UiTheme.Text, TextAnchor.MiddleLeft);
            FitOneLine(_title, 20);
            Share(_title.rectTransform, 1f);

            // Кнопки, которые добавляет сам экран (например, «К редактору»).
            _headBox = NewRect("Кнопки экрана", bar);
            AddRow(_headBox, 8f);
            _headBox.gameObject.SetActive(false);

            MakeButton(bar, "", UiTheme.Surface, UiTheme.Text, () => ScrollBy(-320f), true, 64f, 64f, false, "up", "Вверх");
            MakeButton(bar, "", UiTheme.Surface, UiTheme.Text, () => ScrollBy(320f), true, 64f, 64f, false, "down", "Вниз");
            _barButtons = NewRect("Закрыть или положение", bar);
            AddRow(_barButtons, 8f);
        }

        // Длинное название уменьшается, а не переносится.
        private static void FitOneLine(Text text, int smallest)
        {
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = smallest;
            text.resizeTextMaxSize = text.fontSize;
            text.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private static void AddRow(RectTransform rect, float spacing)
        {
            HorizontalLayoutGroup row = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = spacing;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;
        }

        private void AddDockButton(RectTransform parent)
        {
            Button button = MakeButton(parent, "", _dockOpen ? UiTheme.Selected : UiTheme.Surface, UiTheme.Text, ToggleDock, true, 64f, 68f, false, "panel", "Положение панелей");
            if (_dockOpen) AddOutline(button, UiTheme.Accent, 3);
        }

        // Строка редактора: название и вариант, VR/MR, отмена, главное меню, сохранение, положение панелей.
        private void BuildEditorHeader(MenuModel menu)
        {
            Clear(_header.Rect);
            RectTransform titleBox = NewRect("Название", _header.Rect);
            AddVertical(titleBox, 0f);
            Share(titleBox, 1f);
            Text title = MakeText(titleBox, menu.Title, 28, true, UiTheme.Text, TextAnchor.MiddleLeft);
            FitOneLine(title, 18);
            LayoutElement titleSize = title.gameObject.AddComponent<LayoutElement>();
            titleSize.minHeight = titleSize.preferredHeight = 38f;
            Text about = MakeText(titleBox, menu.Subtitle, 19, false, UiTheme.TextDim, TextAnchor.MiddleLeft);
            FitOneLine(about, 14);
            LayoutElement aboutSize = about.gameObject.AddComponent<LayoutElement>();
            aboutSize.minHeight = aboutSize.preferredHeight = 26f;

            BuildBlocks(_header.Rect, menu.Modes);
            BuildBlocks(_header.Rect, menu.Head);
            AddDockButton(_header.Rect);
        }

        private void BuildDock()
        {
            Clear(_dock.Rect);
            Text caption = MakeText(_dock.Rect, "Панели", 20, true, UiTheme.TextDim, TextAnchor.MiddleLeft);
            caption.gameObject.AddComponent<LayoutElement>().minHeight = 28f;
            AddPlaceButton("Следовать за мной", "move", PanelPlace.Follow);
            AddPlaceButton("Оставить здесь", "lock", PanelPlace.Stay);
            AddPlaceButton("Закрепить на руке", "panel", PanelPlace.Wrist);
            if (_place == PanelPlace.Stay)
                MakeButton(_dock.Rect, "Поставить передо мной", UiTheme.Surface, UiTheme.Text, () => { CloseDock(); BringToUser(); }, true, 64f, -1f, true, "place");
            MakeButton(_dock.Rect, "Спрятать панели", UiTheme.Surface, UiTheme.Text, () => { CloseDock(); SetCollapsed(true); }, true, 64f, -1f, true, "eye_off");
            if (_arc)
                MakeButton(_dock.Rect, "Настройки проекта", UiTheme.Surface, UiTheme.Text, () => { CloseDock(); preview.MenuInvoke(() => preview.OpenTab("project")); }, true, 64f, -1f, true, "settings");
        }

        private void AddPlaceButton(string text, string icon, PanelPlace place)
        {
            bool on = _place == place;
            Button button = MakeButton(_dock.Rect, text, on ? UiTheme.Selected : UiTheme.Surface, UiTheme.Text, () => { CloseDock(); SetPlace(place); }, true, 64f, -1f, true, icon);
            if (on) AddOutline(button, UiTheme.Accent, 3);
        }

        private void ToggleDock()
        {
            _dockOpen = !_dockOpen;
            _builtVersion = -1;   // пересобрать: кнопка подсвечивается, окошко появляется или исчезает
        }

        private void CloseDock()
        {
            _dockOpen = false;
            _builtVersion = -1;
        }

        private void SetCollapsed(bool on)
        {
            _collapsed = on;
            _builtVersion = -1;
        }

        private void BuildScrollArea()
        {
            RectTransform scrollRect = NewRect("Прокрутка", _column);
            _scrollRoot = scrollRect.gameObject;

            LayoutElement size = _scrollRoot.AddComponent<LayoutElement>();
            size.flexibleHeight = 1f;
            size.minHeight = 60f;

            Image area = _scrollRoot.AddComponent<Image>();
            area.color = new Color(1f, 1f, 1f, 0f);

            _scroll = _scrollRoot.AddComponent<ScrollRect>();

            RectTransform viewport = NewRect("Окно", scrollRect);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            Image catcher = viewport.gameObject.AddComponent<Image>();   // нужен, чтобы окно принимало перетаскивание
            catcher.color = new Color(0f, 0f, 0f, 0.01f);

            _content = NewRect("Содержимое", viewport);
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.sizeDelta = Vector2.zero;
            AddVertical(_content, 8f);
            ContentSizeFitter fitter = _content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scroll.viewport = viewport;
            _scroll.content = _content;
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 40f;
        }

        private void ScrollBy(float pixels)
        {
            if (_collapsed || _scroll == null || _scroll.viewport == null) return;
            float range = _content.rect.height - _scroll.viewport.rect.height;
            if (range <= 1f) return;
            _scroll.verticalNormalizedPosition = Mathf.Clamp01(_scroll.verticalNormalizedPosition - pixels / range);
        }

        // ---------- содержимое ----------

        private void Update()
        {
            if (!_built || preview == null) return;
            if (_summon != null && _summon.WasPressedThisFrame() && (_leftGrip == null || !_leftGrip.IsPressed())) Summon();
            if (_hidden) return;
            HandleMouse();
            if (_builtVersion != preview.MenuVersion)
            {
                // Пока кнопка нажата, панель не пересоздаём: иначе кнопка под лучом исчезнет до отпускания и клик потеряется.
                if (IsPressing())
                {
                    if (logClicks && !_deferLogged)
                    {
                        Debug.Log("XrMenuPanel: меню изменилось, пока кнопка нажата; перерисовка отложена до отпускания.");
                        _deferLogged = true;
                    }
                    return;
                }
                RebuildContent();
            }
        }

        // ---------- мышь ----------

        // Курсор над панелью: колесо листает список, левая кнопка нажимает кнопку под курсором.
        private void HandleMouse()
        {
            if (!mouseControl) return;
            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            Camera cam = GetHead();
            if (cam == null) return;

            // Курсор захвачен (симулятор крутит им камеру): его положение ничего не значит.
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                if (logClicks && !_lockedLogged && mouse.leftButton.wasPressedThisFrame)
                {
                    Debug.Log("XrMenuPanel: курсор захвачен симулятором, мышью панель не нажать. Нажмите T, чтобы освободить курсор.");
                    _lockedLogged = true;
                }
                return;
            }

            Vector2 pos = mouse.position.ReadValue();
            Island island = IslandAt(pos, cam);
            if (island == null) return;

            float wheel = mouse.scroll.ReadValue().y;
            if (island == _main && Mathf.Abs(wheel) > 0.01f)
            {
                // На разных системах один щелчок колеса - это 1 или 120; приводим к числу щелчков.
                float notches = Mathf.Max(1f, Mathf.Abs(wheel) / 120f);
                ScrollBy(-Mathf.Sign(wheel) * wheelStep * notches);
            }

            if (!mouse.leftButton.wasPressedThisFrame) return;
            XrMenuButtonProbe hit = ProbeAt(island, pos, cam);
            if (hit != null) hit.FireFromMouse();
        }

        // Панель под курсором; если их несколько - та, что ближе.
        private Island IslandAt(Vector2 screen, Camera cam)
        {
            Island best = null;
            foreach (Island i in _islands)
                if (i.Shown && (best == null || i.Canvas.sortingOrder > best.Canvas.sortingOrder)
                    && RectTransformUtility.RectangleContainsScreenPoint(i.Rect, screen, cam)) best = i;
            return best;
        }

        private XrMenuButtonProbe ProbeAt(Island island, Vector2 screen, Camera cam)
        {
            _probes.RemoveAll(p => p == null);
            bool inViewport = _scroll != null && _scroll.viewport != null
                              && RectTransformUtility.RectangleContainsScreenPoint(_scroll.viewport, screen, cam);
            foreach (XrMenuButtonProbe p in _probes)
            {
                if (!p.isActiveAndEnabled || !p.transform.IsChildOf(island.Rect)) continue;   // скрыта или уже удалена
                if (island == _main && _dialog != null && !p.transform.IsChildOf(_dialog)) continue;   // открыто окно: нажимается только оно
                if (p.transform.IsChildOf(_content) && !inViewport) continue;            // кнопка списка вне окна прокрутки
                if (RectTransformUtility.RectangleContainsScreenPoint((RectTransform)p.transform, screen, cam)) return p;
            }
            return null;
        }

        /// <summary>
        /// Одно нажатие мыши в симуляторе может дойти и через мышь, и через луч контроллера (левая кнопка - это ещё и триггер).
        /// Чтобы кнопка не сработала дважды, второе срабатывание в течение 0,35 с пропускается.
        /// </summary>
        internal bool TryBeginFire()
        {
            if (Time.unscaledTime - _lastFire < 0.35f) return false;
            _lastFire = Time.unscaledTime;
            return true;
        }

        internal void NotePress(string label, bool down)
        {
            if (down)
            {
                _pressed++;
                _lastDown = Time.unscaledTime;
                _deferLogged = false;
            }
            else _pressed = Mathf.Max(0, _pressed - 1);

            if (logClicks) Debug.Log("XrMenuPanel: кнопка «" + label + "» " + (down ? "нажата." : "отпущена."));
        }

        internal void NoteFire(string label, string how, bool hasAction)
        {
            if (logClicks)
                Debug.Log("XrMenuPanel: кнопка «" + label + "» сработала (" + how + ")" + (hasAction ? "." : ", но у неё нет действия (кнопка недоступна)."));
        }

        private bool IsPressing()
        {
            return _pressed > 0 && Time.unscaledTime - _lastDown < 1.5f;
        }

        private void RebuildContent()
        {
            _builtVersion = preview.MenuVersion;
            _pressed = 0;
            MenuModel menu = preview.Menu;

            _arc = menu.Arc;
            bool page = !_arc || menu.PageTitle.Length > 0;
            ApplyLayout(menu);
            if (_dockOpen) BuildDock();

            if (_arc)
            {
                BuildEditorHeader(menu);
                LayoutRebuilder.ForceRebuildLayoutImmediate(_header.Rect);

                Clear(_tools.Rect);
                foreach (MenuBlock tool in menu.Tools) BuildRailButton(_tools.Rect, tool);
                FitRail(_tools, RailWidth, menu.Tools.Count, RailButton);

                Clear(_sections.Rect);
                foreach (MenuBlock section in menu.Sections)
                {
                    if (page) BuildRailButton(_sections.Rect, section);
                    else MakeButton(_sections.Rect, section.Text, UiTheme.Surface, UiTheme.Text, Click(section.Action), true, 68f, -1f, true, section.Icon);
                }
                FitRail(_sections, page ? RailWidth : SectionsWidth, menu.Sections.Count, page ? RailButton : 68f);

                Clear(_strip.Rect);
                bool actions = false;
                foreach (MenuBlock b in menu.Strip) if (b.Kind == MenuKind.Row) actions = true;
                _strip.Rect.sizeDelta = new Vector2(actions ? 980f : 720f, _strip.Rect.sizeDelta.y);
                BuildBlocks(_strip.Rect, menu.Strip);
                LayoutRebuilder.ForceRebuildLayoutImmediate(_strip.Rect);
            }
            if (_dockOpen) LayoutRebuilder.ForceRebuildLayoutImmediate(_dock.Rect);
            if (!page) { _builtPage = null; return; }

            _title.text = _arc ? menu.PageTitle : menu.Title;
            Clear(_headBox);
            Clear(_barButtons);
            Clear(_topBox);
            Clear(_content);
            Clear(_bottomBox);
            if (!_arc) BuildBlocks(_headBox, menu.Head);
            if (_arc) MakeButton(_barButtons, "", UiTheme.Surface, UiTheme.Text, Click(menu.ClosePage), true, 64f, 64f, false, "close", "Закрыть");
            else AddDockButton(_barButtons);
            BuildBlocks(_topBox, menu.Top);
            BuildBlocks(_content, menu.Body);
            BuildBlocks(_bottomBox, menu.Bottom);
            _headBox.gameObject.SetActive(!_arc && menu.Head.Count > 0);
            _topBox.gameObject.SetActive(menu.Top.Count > 0);
            _bottomBox.gameObject.SetActive(menu.Bottom.Count > 0);
            BuildDialog(menu.Dialog);
            _root.sizeDelta = _arc ? pageSize : wideSize;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);   // список внутри окна прокрутки первый вызов не раскладывает
            if (_arc)
            {
                // Короткая страница - низкое окно: пустой низ не закрывает комнату.
                float spare = _scroll.viewport.rect.height - _content.rect.height;
                if (spare > 1f)
                {
                    _root.sizeDelta = new Vector2(pageSize.x, Mathf.Max(260f, pageSize.y - spare));
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
                }
            }
            if (menu.Page != _builtPage)
            {
                _builtPage = menu.Page;
                if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;   // новая вкладка - с начала
            }
        }

        private const float RailButton = 82f;

        private static void FitRail(Island rail, float width, int count, float button)
        {
            rail.Rect.sizeDelta = new Vector2(width, 24f + count * button + Mathf.Max(0, count - 1) * 8f);
            LayoutRebuilder.ForceRebuildLayoutImmediate(rail.Rect);
        }

        private static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                child.SetParent(null, false);   // сразу убираем из раскладки, а сам объект уничтожится в конце кадра
                Destroy(child.gameObject);
            }
        }

        private void BuildBlocks(RectTransform parent, System.Collections.Generic.List<MenuBlock> blocks)
        {
            for (int i = 0; i < blocks.Count; i++) BuildBlock(parent, blocks[i]);
        }

        private UnityAction Click(Action action)
        {
            if (action == null) return null;
            return () => { if (preview != null) preview.MenuInvoke(action); };
        }

        private void BuildBlock(RectTransform parent, MenuBlock b)
        {
            switch (b.Kind)
            {
                case MenuKind.Label:
                {
                    bool cell = b.Width > 0f;   // подпись в строке занимает всё свободное место
                    Text label = MakeText(parent, b.Text, cell ? 24 : 22, false, cell ? UiTheme.Text : UiTheme.TextDim, cell ? TextAnchor.MiddleLeft : TextAnchor.UpperLeft);
                    if (cell) Share(label.rectTransform, b.Width);
                    break;
                }

                case MenuKind.Status:
                    BuildStatus(parent, b);
                    break;

                case MenuKind.Header:
                    MakeButton(parent, b.Text, UiTheme.SurfaceLow, UiTheme.Text, Click(b.Action), true, 60f, -1f, true, b.On ? "down" : "right");
                    break;

                case MenuKind.Button:
                    BuildButton(parent, b);
                    break;

                case MenuKind.Row:
                {
                    RectTransform row = NewRect("Строка", parent);
                    HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                    layout.spacing = 8f;
                    layout.childControlWidth = true;
                    layout.childControlHeight = true;
                    layout.childAlignment = TextAnchor.MiddleLeft;
                    layout.childForceExpandWidth = !HasFixedWidth(b.Cells);   // кнопки заданной ширины не растягиваем
                    layout.childForceExpandHeight = false;
                    if (b.On)
                    {
                        Image plate = row.gameObject.AddComponent<Image>();
                        Skin(plate, UiTheme.SurfaceLow, UiTheme.RadiusButton);
                        plate.raycastTarget = false;
                        layout.padding = new RectOffset(18, 6, 6, 6);
                    }
                    if (b.Cells != null) BuildBlocks(row, b.Cells);
                    break;
                }

                case MenuKind.ColorLine:
                {
                    RectTransform row = NewRow(parent, TextAnchor.MiddleLeft, 8f);
                    RectTransform sample = NewRect("Образец", row);
                    Image color = sample.gameObject.AddComponent<Image>();
                    Skin(color, b.Tint, UiTheme.RadiusSmall);
                    color.raycastTarget = false;
                    LayoutElement sampleSize = sample.gameObject.AddComponent<LayoutElement>();
                    sampleSize.minWidth = 34f;
                    sampleSize.preferredWidth = 34f;
                    sampleSize.minHeight = 34f;
                    sampleSize.preferredHeight = 34f;
                    if (b.Action != null)
                    {
                        MakeButton(row, b.Text, UiTheme.Surface, UiTheme.Text, Click(b.Action), true, 56f, -1f, true, null);
                    }
                    else
                    {
                        Text text = MakeText(row, b.Text, 24, false, UiTheme.Text, TextAnchor.MiddleLeft);
                        LayoutElement textSize = text.gameObject.AddComponent<LayoutElement>();
                        textSize.flexibleWidth = 1f;
                    }
                    break;
                }

                case MenuKind.Swatch:
                {
                    if (b.Height > 0f) { BuildMaterial(parent, b); break; }
                    Color ink = Luminance(b.Tint) > 0.55f ? UiTheme.OnAccent : Color.white;
                    string text = b.Text.StartsWith("• ") ? b.Text.Substring(2) : b.Text;   // текущий материал отмечен рамкой и галочкой
                    Button swatch = MakeButton(parent, text, b.Tint, ink, Click(b.Action), true, 64f, -1f, false, b.On ? "check" : null);
                    if (b.On) AddOutline(swatch, UiTheme.Accent, 4);
                    break;
                }

                case MenuKind.Check:
                    BuildToggle(parent, b);
                    break;

                case MenuKind.Stepper:
                {
                    RectTransform row = NewRow(parent, TextAnchor.MiddleCenter, 8f);
                    Text title = MakeText(row, b.Text, 24, false, UiTheme.Text, TextAnchor.MiddleLeft);
                    LayoutElement titleSize = title.gameObject.AddComponent<LayoutElement>();
                    titleSize.flexibleWidth = 1f;
                    titleSize.minWidth = 150f;
                    MakeButton(row, "", UiTheme.Surface, UiTheme.Text, Click(b.Action), true, 64f, 72f, false, "minus", b.Text + " -");
                    Text value = MakeText(row, b.Value, 24, true, UiTheme.Text, TextAnchor.MiddleCenter);
                    LayoutElement valueSize = value.gameObject.AddComponent<LayoutElement>();
                    valueSize.minWidth = 110f;
                    valueSize.preferredWidth = 110f;
                    MakeButton(row, "", UiTheme.Surface, UiTheme.Text, Click(b.Action2), true, 64f, 72f, false, "plus", b.Text + " +");
                    break;
                }

                case MenuKind.Card:
                    BuildCard(parent, b);
                    break;

                case MenuKind.Empty:
                    Share(NewRect("Пусто", parent), 1f);
                    break;

                case MenuKind.Columns:
                {
                    RectTransform row = NewRect("Колонки", parent);
                    HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                    layout.spacing = 24f;
                    layout.childAlignment = TextAnchor.UpperLeft;
                    layout.childControlWidth = true;
                    layout.childControlHeight = true;
                    layout.childForceExpandWidth = false;
                    layout.childForceExpandHeight = false;
                    if (b.Cells != null) BuildBlocks(row, b.Cells);
                    break;
                }

                case MenuKind.Stack:
                {
                    RectTransform stack = NewRect("Колонка", parent);
                    AddVertical(stack, 8f);
                    Share(stack, b.Width);
                    if (b.On)
                    {
                        Image plate = stack.gameObject.AddComponent<Image>();
                        Skin(plate, UiTheme.SurfaceLow, UiTheme.RadiusButton);
                        plate.raycastTarget = false;
                        stack.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(16, 16, 16, 16);
                    }
                    if (b.Cells != null) BuildBlocks(stack, b.Cells);
                    break;
                }

                case MenuKind.Info:
                {
                    RectTransform row = NewRow(parent, TextAnchor.MiddleLeft, 12f);
                    row.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(18, 18, 12, 12);
                    Image plate = row.gameObject.AddComponent<Image>();
                    Skin(plate, UiTheme.SurfaceLow, UiTheme.RadiusButton);
                    plate.raycastTarget = false;
                    MakeText(row, b.Text, 22, false, UiTheme.TextDim, TextAnchor.MiddleLeft);
                    Share(MakeText(row, b.Value, 24, true, UiTheme.Text, TextAnchor.MiddleRight).rectTransform, 1f);
                    break;
                }

                case MenuKind.Field:
                    BuildField(parent, b);
                    break;

                case MenuKind.Picture:
                {
                    RectTransform box = NewRect("Картинка", parent);
                    LayoutElement boxSize = box.gameObject.AddComponent<LayoutElement>();
                    boxSize.minHeight = b.Height;
                    boxSize.preferredHeight = b.Height;
                    AddPicture(box, b.Picture);
                    break;
                }

                case MenuKind.Steps:
                    BuildSteps(parent, b);
                    break;

                case MenuKind.Space:
                {
                    RectTransform gap = NewRect("Отступ", parent);
                    LayoutElement gapSize = gap.gameObject.AddComponent<LayoutElement>();
                    gapSize.minHeight = 10f;
                    gapSize.preferredHeight = 10f;
                    break;
                }
            }
        }

        // Сообщение - плашка, предупреждение - жёлтый текст, остальное - заголовок раздела.
        private void BuildStatus(RectTransform parent, MenuBlock b)
        {
            if (b.Tone == MenuTone.Message)
            {
                string text = b.Text.TrimStart('»', ' ');
                if (text.Length == 0) return;
                RectTransform plate = NewRect("Сообщение", parent);
                Image back = plate.gameObject.AddComponent<Image>();
                Skin(back, UiTheme.Selected, UiTheme.RadiusButton);
                back.raycastTarget = false;
                AddVertical(plate, 0f);
                plate.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(16, 16, 10, 10);
                MakeText(plate, text, 22, false, UiTheme.Text, TextAnchor.MiddleLeft);
                return;
            }
            bool warning = b.Tone == MenuTone.Warning;
            MakeText(parent, b.Text, warning ? 24 : 26, true, warning ? UiTheme.Warning : UiTheme.Text, TextAnchor.UpperLeft);
        }

        private static bool HasFixedWidth(List<MenuBlock> cells)
        {
            if (cells != null)
                foreach (MenuBlock c in cells) if (c.Kind == MenuKind.Button && c.Width > 0f) return true;
            return false;
        }

        // Ширина по доле, а не по содержимому.
        private static void Share(RectTransform rect, float share)
        {
            LayoutElement size = rect.gameObject.AddComponent<LayoutElement>();
            size.minWidth = 0f;
            size.preferredWidth = 0f;
            size.flexibleWidth = share;
        }

        // Картинка целиком внутри рамки, с сохранением пропорций.
        private static void AddPicture(RectTransform box, Texture picture)
        {
            if (picture == null) return;
            RectTransform rect = NewRect("План", box);
            Stretch(rect);
            RawImage image = rect.gameObject.AddComponent<RawImage>();
            image.texture = picture;
            image.raycastTarget = false;
            AspectRatioFitter fit = rect.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectRatio = (float)picture.width / picture.height;
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        }

        private static Image AddIcon(RectTransform parent, string icon, Color color, float size)
        {
            Sprite sprite = UiTheme.Icon(icon);
            if (sprite == null) return null;
            RectTransform rect = NewRect("Иконка", parent);
            rect.sizeDelta = new Vector2(size, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        // Полоса внутри карточки: от левого до правого края, top - отступ сверху.
        private static void Band(RectTransform rect, float top, float height, float left, float right)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
        }

        // Карточка: сверху план или иконка, ниже название и пояснение. Вся карточка - одна кнопка.
        private void BuildCard(RectTransform parent, MenuBlock b)
        {
            float height = b.Height > 0f ? b.Height : 200f;
            Button button = MakeButton(parent, "", UiTheme.Surface, UiTheme.Text, Click(b.Action), true, height, -1f, false, null, b.Text);
            var card = (RectTransform)button.transform;
            const float pad = 16f;
            bool low = height < 120f;     // низкая карточка: иконка слева, текст справа
            low = low || (b.Picture != null && height < 160f);
            if (!low && height < 190f && b.Badge.Length == 0) { BuildTile(button, card, b, height); return; }
            bool plan = !low && (b.Picture != null || b.Badge.Length > 0);
            float textTop, textLeft = pad;

            if (plan)
            {
                float text = b.Note.Length > 0 ? 72f : 40f;
                float pictureHeight = height - pad * 2f - text;
                RectTransform plate = NewRect("Подложка плана", card);
                Band(plate, pad, pictureHeight, pad, pad);
                Image back = plate.gameObject.AddComponent<Image>();
                Skin(back, UiTheme.PlanBack, UiTheme.RadiusSmall);
                back.raycastTarget = false;
                AddPicture(plate, b.Picture);
                textTop = pad + pictureHeight + 8f;
            }
            else if (low && b.Picture != null)
            {
                // Низкая карточка с картинкой: картинка слева во всю высоту.
                float tileHeight = height - 20f, tileWidth = tileHeight * Mathf.Clamp((float)b.Picture.width / b.Picture.height, 1f, 1.7f);
                RectTransform tile = NewRect("Подложка картинки", card);
                tile.anchorMin = tile.anchorMax = tile.pivot = new Vector2(0f, 1f);
                tile.sizeDelta = new Vector2(tileWidth, tileHeight);
                tile.anchoredPosition = new Vector2(10f, -10f);
                Image back = tile.gameObject.AddComponent<Image>();
                Skin(back, UiTheme.PlanBack, UiTheme.RadiusSmall);
                back.raycastTarget = false;
                AddPicture(tile, b.Picture);
                textTop = 12f;
                textLeft = tileWidth + 24f;
            }
            else
            {
                RectTransform tile = NewRect("Плитка иконки", card);
                tile.anchorMin = tile.anchorMax = tile.pivot = new Vector2(0f, 1f);
                tile.sizeDelta = new Vector2(64f, 64f);
                tile.anchoredPosition = new Vector2(pad, -pad);
                Image back = tile.gameObject.AddComponent<Image>();
                Skin(back, UiTheme.Selected, UiTheme.RadiusButton);
                back.raycastTarget = false;
                AddIcon(tile, b.Icon, UiTheme.AccentText, 40f);
                textTop = low ? pad : pad + 64f + 16f;
                if (low) textLeft = pad + 64f + 16f;
            }

            Text title = MakeText(card, b.Text, 24, true, UiTheme.Text, TextAnchor.MiddleLeft);
            title.horizontalOverflow = HorizontalWrapMode.Wrap;
            title.verticalOverflow = VerticalWrapMode.Truncate;   // длинное название обрезается по одной строке
            Band(title.rectTransform, textTop, 32f, textLeft, pad);
            if (low)
            {
                // Название до двух строк, под ним пояснение.
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 16;
                title.resizeTextMaxSize = 24;
                Band(title.rectTransform, 10f, height - 50f, textLeft, b.On ? 60f : pad);
                Text about = MakeText(card, b.Note, 20, false, UiTheme.TextDim, TextAnchor.MiddleLeft);
                Band(about.rectTransform, height - 40f, 28f, textLeft, pad);
            }
            else if (b.Note.Length > 0)
            {
                Text note = MakeText(card, b.Note, 20, false, UiTheme.TextDim, TextAnchor.UpperLeft);
                if (b.Badge.Length > 0)
                {
                    // Одна строка: рядом пометка, а ниже край карточки.
                    note.resizeTextForBestFit = true;
                    note.resizeTextMinSize = 15;
                    note.resizeTextMaxSize = 20;
                    note.verticalOverflow = VerticalWrapMode.Truncate;
                }
                Band(note.rectTransform, textTop + 36f, Mathf.Max(28f, height - textTop - 36f - 8f), textLeft, b.Badge.Length > 0 ? 130f : pad);
            }

            if (b.Badge.Length > 0)
            {
                Text badge = MakeText(card, b.Badge, 20, false, UiTheme.TextDim, TextAnchor.UpperRight);
                Band(badge.rectTransform, textTop + 36f, 28f, textLeft, pad);
                Image icon = AddIcon(card, b.Icon, UiTheme.TextDim, 24f);
                if (icon != null)
                {
                    icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = Vector2.one;
                    icon.rectTransform.anchoredPosition = new Vector2(-pad - badge.preferredWidth - 8f, -textTop - 36f);
                }
            }

            if (!b.On) return;
            AddOutline(button, UiTheme.Accent, 3);
            RectTransform mark = NewRect("Отметка", card);
            mark.anchorMin = mark.anchorMax = mark.pivot = Vector2.one;
            mark.sizeDelta = new Vector2(34f, 34f);
            mark.anchoredPosition = new Vector2(-22f, -22f);
            Image markBack = mark.gameObject.AddComponent<Image>();
            Skin(markBack, UiTheme.Accent, 16);
            markBack.raycastTarget = false;
            AddIcon(mark, "check", UiTheme.OnAccent, 24f);
        }

        // Предмет каталога: картинка (или иконка) сверху, под ней название до двух строк и размер.
        private void BuildTile(Button button, RectTransform card, MenuBlock b, float height)
        {
            const float pad = 10f;
            RectTransform plate = NewRect("Подложка картинки", card);
            Band(plate, pad, height - 92f, pad, pad);
            Image back = plate.gameObject.AddComponent<Image>();
            Skin(back, b.Picture != null ? UiTheme.PlanBack : UiTheme.Selected, UiTheme.RadiusSmall);
            back.raycastTarget = false;
            if (b.Picture != null) AddPicture(plate, b.Picture);
            else AddIcon(plate, b.Icon, UiTheme.AccentText, 44f);

            Text title = MakeText(card, b.Text, 20, true, UiTheme.Text, TextAnchor.MiddleLeft);
            FitOneLine(title, 15);
            Band(title.rectTransform, height - 80f, 48f, pad + 2f, pad);
            Text note = MakeText(card, b.Note, 18, false, UiTheme.TextDim, TextAnchor.MiddleLeft);
            FitOneLine(note, 14);
            Band(note.rectTransform, height - 33f, 26f, pad + 2f, pad);
            if (b.On) AddOutline(button, UiTheme.Accent, 3);
        }

        // Инструмент или раздел: иконка, под ней подпись.
        private void BuildRailButton(RectTransform parent, MenuBlock b)
        {
            Button button = MakeButton(parent, "", b.On ? UiTheme.Selected : UiTheme.Surface, UiTheme.Text, Click(b.Action), b.Enabled, RailButton, -1f, false, null, b.Text);
            var rect = (RectTransform)button.transform;
            Image icon = AddIcon(rect, b.Icon, b.On ? UiTheme.AccentText : UiTheme.TextDim, 34f);
            if (icon != null)
            {
                icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0.5f, 1f);
                icon.rectTransform.anchoredPosition = new Vector2(0f, -10f);
            }
            Text label = MakeText(rect, b.Text, 18, true, b.On ? UiTheme.Text : UiTheme.TextDim, TextAnchor.MiddleCenter);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = 18;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            Band(label.rectTransform, 48f, 26f, 4f, 4f);
            if (b.On) AddOutline(button, UiTheme.Accent, 3);
        }

        // Плитка материала: сверху образец (текстура или цвет), снизу название.
        private void BuildMaterial(RectTransform parent, MenuBlock b)
        {
            Button button = MakeButton(parent, "", UiTheme.Surface, UiTheme.Text, Click(b.Action), true, b.Height, -1f, false, null, b.Text);
            var tile = (RectTransform)button.transform;
            RectTransform sample = NewRect("Образец", tile);
            Band(sample, 10f, b.Height - 52f, 10f, 10f);
            if (b.Picture != null)
            {
                RawImage image = sample.gameObject.AddComponent<RawImage>();
                image.texture = b.Picture;
                image.color = b.Tint;
                image.uvRect = new Rect(0f, 0f, 1f, 0.5f);   // образец примерно вдвое шире, чем выше: без искажения рисунка
                image.raycastTarget = false;
            }
            else
            {
                Image image = sample.gameObject.AddComponent<Image>();
                Skin(image, b.Tint, UiTheme.RadiusSmall);
                image.raycastTarget = false;
            }
            Text label = MakeText(tile, b.Text, 19, true, UiTheme.Text, TextAnchor.MiddleCenter);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 13;
            label.resizeTextMaxSize = 19;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            Band(label.rectTransform, b.Height - 38f, 30f, 8f, 8f);

            if (!b.On) return;
            AddOutline(button, UiTheme.Accent, 3);
            RectTransform mark = NewRect("Отметка", tile);
            mark.anchorMin = mark.anchorMax = mark.pivot = Vector2.one;
            mark.sizeDelta = new Vector2(34f, 34f);
            mark.anchoredPosition = new Vector2(-14f, -14f);
            Image markBack = mark.gameObject.AddComponent<Image>();
            Skin(markBack, UiTheme.Accent, 16);
            markBack.raycastTarget = false;
            AddIcon(mark, "check", UiTheme.OnAccent, 24f);
        }

        private void BuildField(RectTransform parent, MenuBlock b)
        {
            RectTransform field = NewRect("Поле", parent);
            Image back = field.gameObject.AddComponent<Image>();
            Skin(back, UiTheme.Surface, UiTheme.RadiusButton);
            back.raycastTarget = false;
            LayoutElement size = field.gameObject.AddComponent<LayoutElement>();
            size.minHeight = 68f;
            size.preferredHeight = 68f;

            Image icon = AddIcon(field, b.Icon, UiTheme.TextDim, 32f);
            if (icon != null)
            {
                icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(0f, 0.5f);
                icon.rectTransform.anchoredPosition = new Vector2(20f, 0f);
            }
            Text text = MakeText(field, b.Text, 26, false, UiTheme.Text, TextAnchor.MiddleLeft);
            Stretch(text.rectTransform);
            text.rectTransform.offsetMin = new Vector2(icon != null ? 64f : 20f, 4f);
            text.rectTransform.offsetMax = new Vector2(-20f, -4f);
            text.resizeTextForBestFit = true;   // длинное название уменьшается, а не вылезает
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = 26;
            text.verticalOverflow = VerticalWrapMode.Truncate;

            if (!b.On) return;
            RectTransform frame = NewRect("Рамка", field);
            Stretch(frame);
            Image line = frame.gameObject.AddComponent<Image>();
            line.sprite = UiTheme.Outline(UiTheme.RadiusButton, 3);
            line.type = Image.Type.Sliced;
            line.color = UiTheme.Accent;
            line.raycastTarget = false;
        }

        // Шаги мастера: пройденный - галочка, текущий - синий кружок с номером.
        private void BuildSteps(RectTransform parent, MenuBlock b)
        {
            int current;
            int.TryParse(b.Value, out current);
            RectTransform row = NewRow(parent, TextAnchor.MiddleLeft, 12f);
            for (int i = 0; i < b.Cells.Count; i++)
            {
                int number = i + 1;
                bool now = number == current;
                RectTransform dot = NewRect("Шаг", row);
                Image back = dot.gameObject.AddComponent<Image>();
                Skin(back, now ? UiTheme.Accent : UiTheme.Surface, 19);
                back.raycastTarget = false;
                LayoutElement dotSize = dot.gameObject.AddComponent<LayoutElement>();
                dotSize.minWidth = dotSize.preferredWidth = 40f;
                dotSize.minHeight = dotSize.preferredHeight = 40f;
                if (number < current) AddIcon(dot, "check", UiTheme.AccentText, 26f);
                else
                {
                    Text digit = MakeText(dot, number.ToString(), 20, true, now ? UiTheme.OnAccent : UiTheme.TextDim, TextAnchor.MiddleCenter);
                    Stretch(digit.rectTransform);
                }
                MakeText(row, b.Cells[i].Text, 22, now, now ? UiTheme.Text : UiTheme.TextDim, TextAnchor.MiddleLeft);
                if (i == b.Cells.Count - 1) continue;

                RectTransform line = NewRect("Линия", row);
                Image lineImage = line.gameObject.AddComponent<Image>();
                lineImage.color = UiTheme.Line;
                lineImage.raycastTarget = false;
                LayoutElement lineSize = line.gameObject.AddComponent<LayoutElement>();
                lineSize.minWidth = lineSize.preferredWidth = 80f;
                lineSize.minHeight = lineSize.preferredHeight = 2f;
            }
        }

        // Окно с вопросом поверх панели. Затемнение ловит лучи, поэтому кнопки под ним не нажимаются.
        private void BuildDialog(List<MenuBlock> blocks)
        {
            if (_dialog != null)
            {
                _dialog.SetParent(null, false);
                Destroy(_dialog.gameObject);
                _dialog = null;
            }
            if (blocks.Count == 0) return;

            _dialog = NewRect("Окно", _root);
            _dialog.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(_dialog);
            Image shade = _dialog.gameObject.AddComponent<Image>();
            Skin(shade, UiTheme.Shade, UiTheme.RadiusPanel);

            RectTransform card = NewRect("Карточка окна", _dialog);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(640f, 0f);
            AddVertical(card, 12f);
            card.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(32, 32, 28, 28);
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Image back = card.gameObject.AddComponent<Image>();
            Skin(back, UiTheme.PanelSolid, UiTheme.RadiusPanel);
            BuildBlocks(card, blocks);
            LayoutRebuilder.ForceRebuildLayoutImmediate(card);

            // Тонкая рамка, чтобы окно не сливалось с панелью.
            RectTransform frame = NewRect("Рамка", card);
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Stretch(frame);
            Image line = frame.gameObject.AddComponent<Image>();
            line.sprite = UiTheme.Outline(UiTheme.RadiusPanel, 2);
            line.type = Image.Type.Sliced;
            line.color = UiTheme.Line;
            line.raycastTarget = false;
        }

        private void BuildButton(RectTransform parent, MenuBlock b)
        {
            Color back = UiTheme.Surface;
            Color ink = UiTheme.Text;
            if (b.On) back = UiTheme.Selected;
            else if (!b.Enabled) { back = UiTheme.SurfaceLow; ink = UiTheme.TextOff; }
            else if (b.Tone == MenuTone.Primary) { back = UiTheme.Accent; ink = UiTheme.OnAccent; }
            else if (b.Tone == MenuTone.Danger) { back = UiTheme.DangerBack; ink = UiTheme.DangerText; }

            Button button = MakeButton(parent, b.Text, back, ink, b.Enabled ? Click(b.Action) : null, b.Enabled, 64f,
                b.Width > 0f ? b.Width : -1f, false, b.Icon, b.Text.Length > 0 ? null : b.Note.Length > 0 ? b.Note : b.Icon);
            if (b.On) AddOutline(button, UiTheme.Accent, 3);
        }

        // Переключатель: надпись слева, тумблер справа.
        private void BuildToggle(RectTransform parent, MenuBlock b)
        {
            Button button = MakeButton(parent, b.Text, UiTheme.Surface, UiTheme.Text, Click(b.Action), true, 60f, -1f, true, null);
            Text label = button.GetComponentInChildren<Text>();
            label.rectTransform.offsetMax = new Vector2(-88f, -4f);

            RectTransform track = NewRect("Тумблер", (RectTransform)button.transform);
            track.anchorMin = track.anchorMax = track.pivot = new Vector2(1f, 0.5f);
            track.sizeDelta = new Vector2(62f, 32f);
            track.anchoredPosition = new Vector2(-14f, 0f);
            Image trackImage = track.gameObject.AddComponent<Image>();
            Skin(trackImage, b.On ? UiTheme.Accent : UiTheme.ToggleOff, 16);
            trackImage.raycastTarget = false;

            RectTransform knob = NewRect("Кружок", track);
            knob.anchorMin = knob.anchorMax = knob.pivot = new Vector2(b.On ? 1f : 0f, 0.5f);
            knob.sizeDelta = new Vector2(24f, 24f);
            knob.anchoredPosition = new Vector2(b.On ? -4f : 4f, 0f);
            Image knobImage = knob.gameObject.AddComponent<Image>();
            Skin(knobImage, Color.white, 11);
            knobImage.raycastTarget = false;
        }

        // ---------- элементы uGUI ----------

        private static void Skin(Image image, Color color, int radius)
        {
            image.sprite = UiTheme.Rounded(radius);
            image.type = Image.Type.Sliced;
            image.color = color;
        }

        private static void AddOutline(Button button, Color color, int width)
        {
            RectTransform rect = NewRect("Рамка", (RectTransform)button.transform);
            Stretch(rect);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = UiTheme.Outline(UiTheme.RadiusButton, width);
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
        }

        private static RectTransform NewRect(string objectName, RectTransform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void AddVertical(RectTransform rect, float spacing)
        {
            VerticalLayoutGroup layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        private static RectTransform NewRow(RectTransform parent, TextAnchor alignment, float spacing)
        {
            RectTransform row = NewRect("Строка", parent);
            HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            return row;
        }

        private static float Luminance(Color c) { return 0.3f * c.r + 0.59f * c.g + 0.11f * c.b; }

        private Text MakeText(RectTransform parent, string text, int size, bool semiBold, Color color, TextAnchor alignment)
        {
            RectTransform rect = NewRect("Текст", parent);
            Text label = rect.gameObject.AddComponent<Text>();
            label.font = UiTheme.GetFont(semiBold);
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            return label;
        }

        // width меньше нуля: кнопка занимает всё свободное место в строке.
        // icon: имя иконки или null; logName: имя для Console, если на кнопке только иконка.
        private Button MakeButton(RectTransform parent, string text, Color back, Color textColor, UnityAction click,
            bool enabled, float height, float width, bool left, string icon, string logName = null)
        {
            RectTransform rect = NewRect("Кнопка", parent);
            Image image = rect.gameObject.AddComponent<Image>();
            Skin(image, back, UiTheme.RadiusButton);

            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.80f, 0.90f, 1f, 1f);
            colors.pressedColor = new Color(0.60f, 0.70f, 0.80f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = Color.white;
            colors.fadeDuration = 0.05f;
            button.colors = colors;
            Navigation navigation = new Navigation();
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.interactable = enabled;

            // Нажатие обрабатывает сторож (клик и запасной путь по отпусканию), а не button.onClick.
            XrMenuButtonProbe probe = rect.gameObject.AddComponent<XrMenuButtonProbe>();
            probe.Owner = this;
            probe.Label = logName ?? text;
            probe.Action = click;
            _probes.Add(probe);

            LayoutElement size = rect.gameObject.AddComponent<LayoutElement>();
            size.minHeight = height;
            size.preferredHeight = height;
            if (width > 0f)
            {
                size.minWidth = width;
                size.preferredWidth = width;
            }
            else
            {
                size.minWidth = 0f;
                size.preferredWidth = 0f;
                size.flexibleWidth = 1f;
            }

            Sprite picture = UiTheme.Icon(icon);
            Text label = null;
            if (text.Length > 0 || picture == null)
            {
                RectTransform labelRect = NewRect("Надпись", rect);
                Stretch(labelRect);
                labelRect.offsetMin = new Vector2(left ? 16f : 10f, 4f);
                labelRect.offsetMax = new Vector2(-10f, -4f);
                label = labelRect.gameObject.AddComponent<Text>();
                label.font = UiTheme.GetFont(true);
                label.text = text;
                label.fontSize = 24;
                label.color = textColor;
                label.alignment = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                label.resizeTextForBestFit = picture == null && left;   // в остальных кнопках размер подбирает XrButtonLabel: он не рвёт слова
                label.resizeTextMinSize = 14;
                label.resizeTextMaxSize = 24;
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.verticalOverflow = VerticalWrapMode.Truncate;
                label.raycastTarget = false;
            }

            if (picture != null)
            {
                RectTransform iconRect = NewRect("Иконка", rect);
                Image iconImage = iconRect.gameObject.AddComponent<Image>();
                iconImage.sprite = picture;
                iconImage.color = textColor;
                iconImage.raycastTarget = false;

                XrButtonLabel pair = rect.gameObject.AddComponent<XrButtonLabel>();
                pair.Icon = iconRect;
                pair.Label = label;
                pair.Left = left;
            }
            else if (!left)
            {
                XrButtonLabel single = rect.gameObject.AddComponent<XrButtonLabel>();
                single.Label = label;
            }
            return button;
        }

        // ---------- положение панели ----------

        private Camera GetHead()
        {
            if (head == null) head = Camera.main;
            if (head == null) head = FindFirstObjectByType<Camera>();
            return head;
        }

        private void LateUpdate()
        {
            if (!_built || _hidden) return;
            Camera cam = GetHead();
            if (cam == null) return;
            foreach (Island i in _islands) if (i.Canvas.worldCamera != cam) i.Canvas.worldCamera = cam;

            Transform eyes = cam.transform;
            Vector3 flat = eyes.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) _flat = flat.normalized;   // если смотрят строго вверх или вниз, берём прежнее направление

            if (_onWrist)
            {
                FollowWrist(eyes);
                return;
            }

            Vector3 away = transform.position - eyes.position;
            // В первый раз, а также если пользователь оказался далеко от панелей (телепорт в комнату), ставим их перед ним.
            if (!_placed || away.magnitude > 6f)
            {
                PlaceInFront(eyes);
                return;
            }
            if (_place == PanelPlace.Follow) Follow(eyes);
        }

        // Панели держатся перед лицом, но не дёргаются от каждого движения головы: едут, только если отвернуться или отойти.
        private void Follow(Transform eyes)
        {
            if (IsPressing()) return;   // во время нажатия кнопка не должна уезжать из-под луча
            Vector3 ahead = transform.forward;
            ahead.y = 0f;
            ahead = ahead.sqrMagnitude > 0.0001f ? ahead.normalized : _flat;
            Vector3 center = transform.position - ahead * distance * _fit - Vector3.up * topAboveEyes * _fit;   // откуда на них смотрят сейчас
            float fit = FitAt(eyes.position, _flat);

            float angle = Vector3.Angle(_flat, ahead), step = (eyes.position - center).magnitude;
            if (!_following && (angle > followAngle || step > followStep || Mathf.Abs(fit - _fit) > 0.08f)) _following = true;
            if (!_following) return;

            float t = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            Quaternion turn = Quaternion.Slerp(Quaternion.LookRotation(ahead, Vector3.up), Quaternion.LookRotation(_flat, Vector3.up), t);
            _fit = Mathf.Lerp(_fit, fit, t);
            PutAt(Vector3.Lerp(center, eyes.position, t), turn);
            if (angle < 1.5f && step < 0.02f) _following = false;
        }

        private void PutAt(Vector3 eyes, Quaternion turn)
        {
            transform.localScale = Vector3.one * _fit;
            transform.rotation = turn;
            transform.position = eyes + turn * Vector3.forward * distance * _fit + Vector3.up * topAboveEyes * _fit;
        }

        // Насколько приблизить панели, чтобы ни середина, ни края не ушли за стену.
        private float FitAt(Vector3 eyes, Vector3 ahead)
        {
            float free = distance + 0.1f;
            for (int side = -1; side <= 1; side++)
                free = Mathf.Min(free, preview.FreeDistance(eyes, Quaternion.Euler(0f, side * 30f, 0f) * ahead, distance + 0.1f));
            return Mathf.Clamp((free - 0.1f) / distance, 0.4f, 1f);
        }

        private void PlaceInFront(Transform eyes)
        {
            _fit = FitAt(eyes.position, _flat);
            PutAt(eyes.position, Quaternion.LookRotation(_flat, Vector3.up));
            _placed = true;
            _following = false;
        }

        // Панели встают перед пользователем (с руки тоже снимаются).
        private void BringToUser()
        {
            Camera cam = GetHead();
            if (cam == null) return;
            if (_onWrist) { SetPlace(PanelPlace.Stay); return; }
            Vector3 flat = cam.transform.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) _flat = flat.normalized;
            PlaceInFront(cam.transform);
        }

        // Кнопка ≡ / M: показать панель перед собой; если она и так видна прямо перед глазами - спрятать.
        private void Summon()
        {
            Camera cam = GetHead();
            if (_collapsed && !_hidden)
            {
                SetCollapsed(false);
                if (!_onWrist) BringToUser();
                return;
            }
            if (_hidden)
            {
                SetHidden(false);
                if (!_onWrist) BringToUser();
                return;
            }
            if (cam != null && !_onWrist)
            {
                Vector3 toPanel = transform.position - cam.transform.position;
                bool inFront = toPanel.magnitude < distance + 0.6f && Vector3.Angle(cam.transform.forward, toPanel) < 35f;
                if (!inFront) { BringToUser(); return; }
            }
            SetHidden(true);
        }

        private void SetHidden(bool hidden)
        {
            _hidden = hidden;
            foreach (Island i in _islands)
            {
                i.Canvas.enabled = !hidden;
                i.Raycaster.enabled = !hidden;
            }
        }

        private void SetPlace(PanelPlace place)
        {
            if (place == PanelPlace.Wrist && FindLeftHand() == null)
            {
                preview.Status = "Левый контроллер не найден, панели остались в воздухе.";
                return;
            }
            bool wasOnWrist = _onWrist;
            _place = place;
            PlayerPrefs.SetInt(PlaceKey, (int)place);
            _builtVersion = -1;   // на руке панели стоят плоско, в воздухе - дугой
            if (place == PanelPlace.Wrist) transform.localScale = Vector3.one * wristScale;
            else if (wasOnWrist || place == PanelPlace.Follow) BringToUser();
        }

        // Панель над левым контроллером, повёрнута к глазам.
        private void FollowWrist(Transform eyes)
        {
            Transform hand = FindLeftHand();
            if (hand == null) { _place = PanelPlace.Follow; _placed = false; _builtVersion = -1; return; }   // контроллер выключен
            transform.localScale = Vector3.one * wristScale;
            float height = StageHeight * pixelsToMeters * wristScale;
            Vector3 position = hand.position + Vector3.up * (wristLift + height);   // pivot панели - верхний край
            Vector3 look = position - eyes.position;
            look.y = 0f;
            if (look.sqrMagnitude < 0.0001f) look = _flat;
            transform.position = position;
            transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        }

        private Transform FindLeftHand()
        {
            if (leftHand != null) return leftHand;
            string[] names = { "Left Controller", "LeftHand Controller", "Left Hand Controller", "LeftHand", "Left Hand",
                "LeftControllerAnchor", "LeftHandAnchor" };
            foreach (string n in names)
            {
                GameObject go = GameObject.Find(n);
                if (go != null && go.activeInHierarchy) { leftHand = go.transform; return leftHand; }
            }
            return null;
        }
    }
}
