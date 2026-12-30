// VR-панель меню: то же меню, что и экранное (OnGUI), но в виде панели в 3D-пространстве, до которой достаёт луч контроллера.
// Панель целиком создаётся из кода: Canvas в режиме World Space, TrackedDeviceGraphicRaycaster (его ждёт XR Interaction Toolkit)
// и, если в сцене его нет, EventSystem с XR UI Input Module.
// Содержимое берётся из ProjectPreview.Menu (список блоков), нажатия уходят в ProjectPreview.MenuInvoke, поэтому
// кнопки в VR и на экране всегда одинаковы, а правил здесь нет.
// Где панель:
//  - «в воздухе» (по умолчанию): стоит на месте и за головой НЕ ездит, чтобы не загораживать комнату. Кнопка «Ко мне»
//    в шапке, левая кнопка ≡ на контроллере или клавиша M (в симуляторе) ставят её перед пользователем; повторное
//    нажатие, когда панель и так перед глазами, прячет её;
//  - «на руке»: панель уменьшается и крепится над левым контроллером, нажимать - лучом правого;
//  - режим «за головой» (прежнее поведение) остался галочкой followHead в инспекторе.
// Меню разбито на вкладки (их строит ProjectPreview); при смене вкладки список прокручивается к началу.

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
        public float topAboveEyes = 0.3f;
        [Tooltip("Если панель ушла из поля зрения дальше этого угла, она переезжает за пользователем, градусы")]
        public float followAngle = 40f;
        [Tooltip("Скорость, с которой панель догоняет пользователя")]
        public float followSpeed = 4f;
        [Tooltip("Панель ездит за головой (как раньше). Выключено: панель стоит на месте, пока её не позовут")]
        public bool followHead = false;

        [Header("Панель на руке")]
        [Tooltip("Левый контроллер. Если пусто, ищется объект с именем вроде «Left Controller»")]
        public Transform leftHand;
        [Tooltip("Во сколько раз панель на руке меньше, чем в воздухе")]
        public float wristScale = 0.5f;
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

        [Header("Размер панели")]
        public Vector2 panelSize = new Vector2(760f, 860f);
        [Tooltip("Размер одного пикселя панели в метрах")]
        public float pixelsToMeters = 0.0013f;

        private Canvas _canvas;
        private RectTransform _root;
        private RectTransform _topBox;
        private RectTransform _content;
        private ScrollRect _scroll;
        private GameObject _scrollRoot;
        private Text _collapseLabel;
        private bool _built;
        private bool _collapsed;
        private int _builtVersion = -1;
        private bool _placed;
        private bool _following;
        private Vector3 _flat = Vector3.forward;
        private bool _onWrist;
        private bool _hidden;
        private string _builtPage;
        private Text _wristLabel;
        private InputAction _summon;
        private InputAction _leftGrip;
        private int _pressed;
        private float _lastDown;
        private bool _deferLogged;
        private readonly List<XrMenuButtonProbe> _probes = new List<XrMenuButtonProbe>();
        private float _lastFire = -10f;
        private bool _lockedLogged;

        // Цвета, шрифт и скругления - из общего стиля UiTheme (Figma).
        private const float MinWidth = 760f;          // уже этой ширины надписи Inter на вкладках не помещаются
        private const float CollapsedHeight = 104f;   // высота свёрнутой панели: шапка и поля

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

            if (panelSize.x < MinWidth) panelSize.x = MinWidth;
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

        private void BuildShell()
        {
            gameObject.name = "VR-панель меню";

            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.worldCamera = GetHead();

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 3f;   // чётче текст при взгляде вблизи

            gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();

            _root = gameObject.GetComponent<RectTransform>();
            _root.sizeDelta = panelSize;
            _root.pivot = new Vector2(0.5f, 1f);   // положение панели - середина её верхнего края
            _root.localScale = Vector3.one * pixelsToMeters;

            Image background = gameObject.AddComponent<Image>();
            Skin(background, UiTheme.Panel, UiTheme.RadiusPanel);

            VerticalLayoutGroup layout = gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 20, 20);
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            BuildHeaderBar();

            _topBox = NewRect("Состояние", _root);
            AddVertical(_topBox, 8f);

            BuildScrollArea();
        }

        private void BuildHeaderBar()
        {
            RectTransform bar = NewRect("Шапка", _root);
            LayoutElement barSize = bar.gameObject.AddComponent<LayoutElement>();
            barSize.minHeight = 64f;
            barSize.preferredHeight = 64f;
            barSize.flexibleHeight = 0f;   // иначе шапка забирает часть высоты у списка

            HorizontalLayoutGroup row = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 8f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = true;

            Text title = MakeText(bar, "Меню", 32, true, UiTheme.Text, TextAnchor.MiddleLeft);
            LayoutElement titleSize = title.gameObject.AddComponent<LayoutElement>();
            titleSize.flexibleWidth = 1f;
            titleSize.minWidth = 70f;

            MakeButton(bar, "", UiTheme.Surface, UiTheme.Text, () => ScrollBy(-320f), true, 64f, 64f, false, "up", "Вверх");
            MakeButton(bar, "", UiTheme.Surface, UiTheme.Text, () => ScrollBy(320f), true, 64f, 64f, false, "down", "Вниз");
            MakeButton(bar, "Ко мне", UiTheme.Surface, UiTheme.Text, BringToUser, true, 64f, 116f, false, null);
            Button wrist = MakeButton(bar, "На руку", UiTheme.Surface, UiTheme.Text, ToggleWrist, true, 64f, 124f, false, null);
            _wristLabel = wrist.GetComponentInChildren<Text>();
            Button collapse = MakeButton(bar, "Свернуть", UiTheme.Surface, UiTheme.Text, ToggleCollapsed, true, 64f, 148f, false, null);
            _collapseLabel = collapse.GetComponentInChildren<Text>();
        }

        private void BuildScrollArea()
        {
            RectTransform scrollRect = NewRect("Прокрутка", _root);
            _scrollRoot = scrollRect.gameObject;

            LayoutElement size = _scrollRoot.AddComponent<LayoutElement>();
            size.flexibleHeight = 1f;
            size.minHeight = 200f;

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

        private void ToggleCollapsed()
        {
            _collapsed = !_collapsed;
            _topBox.gameObject.SetActive(!_collapsed);
            _scrollRoot.SetActive(!_collapsed);
            _root.sizeDelta = _collapsed ? new Vector2(panelSize.x, CollapsedHeight) : panelSize;
            if (_collapseLabel != null) _collapseLabel.text = _collapsed ? "Развернуть" : "Свернуть";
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
            if (!RectTransformUtility.RectangleContainsScreenPoint(_root, pos, cam)) return;

            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                // На разных системах один щелчок колеса - это 1 или 120; приводим к числу щелчков.
                float notches = Mathf.Max(1f, Mathf.Abs(wheel) / 120f);
                ScrollBy(-Mathf.Sign(wheel) * wheelStep * notches);
            }

            if (!mouse.leftButton.wasPressedThisFrame) return;
            XrMenuButtonProbe hit = ProbeAt(pos, cam);
            if (hit != null) hit.FireFromMouse();
        }

        private XrMenuButtonProbe ProbeAt(Vector2 screen, Camera cam)
        {
            _probes.RemoveAll(p => p == null);
            bool inViewport = _scroll != null && _scroll.viewport != null
                              && RectTransformUtility.RectangleContainsScreenPoint(_scroll.viewport, screen, cam);
            foreach (XrMenuButtonProbe p in _probes)
            {
                if (!p.isActiveAndEnabled || !p.transform.IsChildOf(_root)) continue;   // скрыта или уже удалена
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

            Clear(_topBox);
            Clear(_content);
            BuildBlocks(_topBox, menu.Top);
            BuildBlocks(_content, menu.Body);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_root);
            if (menu.Page != _builtPage)
            {
                _builtPage = menu.Page;
                if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;   // новая вкладка - с начала
            }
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
                    MakeText(parent, b.Text, 22, false, UiTheme.TextDim, TextAnchor.UpperLeft);
                    break;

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
                    layout.childForceExpandWidth = true;
                    layout.childForceExpandHeight = false;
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

        private void BuildButton(RectTransform parent, MenuBlock b)
        {
            Color back = UiTheme.Surface;
            Color ink = UiTheme.Text;
            if (b.On) back = UiTheme.Selected;
            else if (!b.Enabled) { back = UiTheme.SurfaceLow; ink = UiTheme.TextOff; }
            else if (b.Tone == MenuTone.Primary) { back = UiTheme.Accent; ink = UiTheme.OnAccent; }
            else if (b.Tone == MenuTone.Danger) { back = UiTheme.DangerBack; ink = UiTheme.DangerText; }

            Button button = MakeButton(parent, b.Text, back, ink, b.Enabled ? Click(b.Action) : null, b.Enabled, 64f, -1f, false, b.Icon);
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
            else size.flexibleWidth = 1f;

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
                label.resizeTextForBestFit = picture == null;   // с иконкой размер подбирает XrButtonLabel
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
            if (_canvas.worldCamera != cam) _canvas.worldCamera = cam;

            Transform eyes = cam.transform;
            Vector3 flat = eyes.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) _flat = flat.normalized;   // если смотрят строго вверх или вниз, берём прежнее направление

            if (_onWrist)
            {
                FollowWrist(eyes);
                return;
            }

            Vector3 targetPosition = TargetPosition(eyes);
            Quaternion targetRotation = Quaternion.LookRotation(_flat, Vector3.up);
            float far = (transform.position - targetPosition).magnitude;

            // В первый раз, а также если пользователь оказался далеко от панели (телепорт в комнату), ставим её перед ним.
            if (!_placed || far > 6f)
            {
                PlaceInFront(eyes);
                return;
            }
            if (!followHead) return;   // панель стоит, где её поставили

            Vector3 away = transform.position - eyes.position;
            away.y = 0f;
            float angle = away.sqrMagnitude < 0.0001f ? 180f : Vector3.Angle(_flat, away);
            if (!_following && (angle > followAngle || Mathf.Abs(away.magnitude - distance) > 0.5f)) _following = true;

            if (_following)
            {
                float t = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
                transform.position = Vector3.Lerp(transform.position, targetPosition, t);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, t);
                if (far < 0.08f) _following = false;
            }
        }

        private void PlaceInFront(Transform eyes)
        {
            transform.position = TargetPosition(eyes);
            transform.rotation = Quaternion.LookRotation(_flat, Vector3.up);
            _placed = true;
            _following = false;
        }

        // «Ко мне»: панель встаёт перед пользователем (с руки тоже снимается).
        private void BringToUser()
        {
            Camera cam = GetHead();
            if (cam == null) return;
            if (_onWrist) SetWrist(false);
            Vector3 flat = cam.transform.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f) _flat = flat.normalized;
            PlaceInFront(cam.transform);
        }

        // Кнопка ≡ / M: показать панель перед собой; если она и так видна прямо перед глазами - спрятать.
        private void Summon()
        {
            Camera cam = GetHead();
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
            _canvas.enabled = !hidden;
            var raycaster = GetComponent<TrackedDeviceGraphicRaycaster>();
            if (raycaster != null) raycaster.enabled = !hidden;
        }

        private void ToggleWrist()
        {
            SetWrist(!_onWrist);
        }

        private void SetWrist(bool on)
        {
            if (on && FindLeftHand() == null)
            {
                preview.Status = "Левый контроллер не найден, панель осталась в воздухе.";
                return;
            }
            _onWrist = on;
            _root.localScale = Vector3.one * pixelsToMeters * (on ? wristScale : 1f);
            if (_wristLabel != null) _wristLabel.text = on ? "В воздух" : "На руку";
            if (!on) BringToUser();
        }

        // Панель над левым контроллером, повёрнута к глазам.
        private void FollowWrist(Transform eyes)
        {
            Transform hand = FindLeftHand();
            if (hand == null) { SetWrist(false); return; }
            float height = (_collapsed ? CollapsedHeight : panelSize.y) * pixelsToMeters * wristScale;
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

        private Vector3 TargetPosition(Transform eyes)
        {
            Vector3 position = eyes.position + _flat * distance;
            position.y = eyes.position.y + topAboveEyes;
            return position;
        }
    }
}
