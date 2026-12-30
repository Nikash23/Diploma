// Простые кирпичики интерфейса телефона: панели, надписи, кнопки, прокрутка. Всё создаётся из кода.

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Mobile
{
    public static class MobileUi
    {
        public static readonly Color Night = UiTheme.Night;
        public static readonly Color Card = UiTheme.PanelSolid;
        public static readonly Color ButtonColor = UiTheme.Surface;
        public static readonly Color Accent = UiTheme.Accent;           // главная кнопка, прицел, отметки
        public static readonly Color AccentText = UiTheme.AccentText;   // синий текст
        public static readonly Color Warning = UiTheme.Warning;
        public static readonly Color Dim = UiTheme.TextDim;

        private const int CardRadius = 32;     // экран телефона шириной 1080 единиц, поэтому скругления крупнее, чем в очках
        private const int ButtonRadius = 24;
        private const float Margin = 16f;      // отступ панелей от края экрана

        /// <summary>Скруглённая подложка: цвет из стиля, углы не искажаются.</summary>
        public static Image Skin(RectTransform r, Color color, int radius = CardRadius)
        {
            var image = r.gameObject.AddComponent<Image>();
            image.sprite = UiTheme.Rounded(radius);
            image.type = Image.Type.Sliced;
            image.color = color;
            return image;
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        /// <summary>Панель во всю ширину у верхнего или нижнего края, высота - по содержимому.</summary>
        public static RectTransform Bar(string name, Transform parent, bool top, float offset, Color color)
        {
            RectTransform r = Rect(name, parent);
            float y = top ? 1f : 0f;
            r.anchorMin = new Vector2(0f, y);
            r.anchorMax = new Vector2(1f, y);
            r.pivot = new Vector2(0.5f, y);
            r.anchoredPosition = new Vector2(0f, top ? -offset - Margin : offset + Margin);
            r.sizeDelta = new Vector2(-2f * Margin, 0f);
            Skin(r, color);
            Column(r, 24, 16f);
            r.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return r;
        }

        public static void Column(RectTransform r, int padding, float spacing)
        {
            var v = r.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(padding, padding, padding, padding);
            v.spacing = spacing;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
        }

        public static RectTransform Row(Transform parent)
        {
            RectTransform r = Rect("Ряд", parent);
            var h = r.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 16f;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            return r;
        }

        public static Text Label(Transform parent, string text, int size, Color color, FontStyle style = FontStyle.Normal,
            TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var t = Rect("Текст", parent).gameObject.AddComponent<Text>();
            t.font = UiTheme.GetFont(style == FontStyle.Bold);
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        /// <summary>Кнопка. on: главная (синяя). icon: имя иконки из Resources/ui/icons или null.</summary>
        public static Button Button(Transform parent, string text, UnityAction click, bool on = false, float height = 110f, string icon = null)
        {
            return Make(parent, text, click, on ? Accent : ButtonColor, on ? UiTheme.OnAccent : Color.white, height, icon);
        }

        /// <summary>Кнопка-выбор: включённая тёмно-синяя с рамкой, чтобы не путать с главной.</summary>
        public static Button Choice(Transform parent, string text, UnityAction click, bool on, string icon = null, float height = 110f)
        {
            Button button = Make(parent, text, click, on ? UiTheme.Selected : ButtonColor, Color.white, height, icon);
            if (on) Outline((RectTransform)button.transform, ButtonRadius);
            return button;
        }

        /// <summary>Квадратная кнопка с одной иконкой.</summary>
        public static Button IconButton(Transform parent, string icon, UnityAction click, float size = 96f)
        {
            Button button = Make(parent, "", click, ButtonColor, Color.white, size, icon);
            var width = button.GetComponent<LayoutElement>();
            width.minWidth = width.preferredWidth = size;
            width.flexibleWidth = 0f;
            return button;
        }

        /// <summary>Кнопка нижней панели: иконка, под ней подпись.</summary>
        public static Button Nav(Transform parent, string text, string icon, UnityAction click, bool on)
        {
            Button button = Make(parent, "", click, on ? UiTheme.Selected : ButtonColor, Color.white, 132f, null);
            button.name = "Кнопка " + text;
            var r = (RectTransform)button.transform;
            Image image = Icon(r, icon, on ? AccentText : Dim, 52f);
            if (image != null) Place(image.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -18f));
            Text label = Label(r, text, 30, on ? Color.white : Dim, FontStyle.Bold, TextAnchor.MiddleCenter);
            Fit(label, 20, 30);
            RectTransform t = label.rectTransform;
            t.anchorMin = Vector2.zero;
            t.anchorMax = new Vector2(1f, 0f);
            t.offsetMin = new Vector2(8f, 12f);
            t.offsetMax = new Vector2(-8f, 56f);
            if (on) Outline(r, ButtonRadius);
            return button;
        }

        /// <summary>Строка с тумблером справа. Нажимается вся строка.</summary>
        public static Button Toggle(Transform parent, string text, UnityAction click, bool on)
        {
            Button button = Make(parent, "", click, ButtonColor, Color.white, 100f, null);
            button.name = "Кнопка " + text;
            var r = (RectTransform)button.transform;
            Text label = Label(r, text, 36, Color.white);
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(28f, 4f);
            label.rectTransform.offsetMax = new Vector2(-150f, -4f);
            Fit(label, 24, 36);
            RectTransform track = Rect("Тумблер", r);
            track.sizeDelta = new Vector2(100f, 52f);
            Place(track, new Vector2(1f, 0.5f), new Vector2(-24f, 0f));
            Skin(track, on ? Accent : UiTheme.ToggleOff, 25).raycastTarget = false;
            RectTransform knob = Rect("Кружок", track);
            knob.sizeDelta = new Vector2(40f, 40f);
            Place(knob, new Vector2(on ? 1f : 0f, 0.5f), new Vector2(on ? -6f : 6f, 0f));
            Skin(knob, Color.white, 19).raycastTarget = false;
            return button;
        }

        /// <summary>Строка «название - значение».</summary>
        public static void Info(Transform parent, string text, string value)
        {
            RectTransform r = Row(parent);
            Skin(r, UiTheme.SurfaceLow, ButtonRadius).raycastTarget = false;
            var h = r.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(28, 28, 20, 20);
            h.childForceExpandWidth = false;
            Label(r, text, 32, Dim);
            Label(r, value, 34, Color.white, FontStyle.Bold, TextAnchor.MiddleRight).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        /// <summary>Сообщение на тёмно-синей плашке.</summary>
        public static Text Notice(Transform parent, string text, Color color)
        {
            RectTransform r = Rect("Сообщение", parent);
            Skin(r, UiTheme.Selected, ButtonRadius).raycastTarget = false;
            Column(r, 22, 0f);
            return Label(r, text, 34, color, FontStyle.Normal, TextAnchor.MiddleCenter);
        }

        /// <summary>Подложка под картинку заданной высоты. Сама картинка вписывается целиком (SetPicture).</summary>
        public static RectTransform PictureBox(Transform parent, float height)
        {
            RectTransform r = Rect("Картинка", parent);
            Skin(r, UiTheme.PlanBack, ButtonRadius).raycastTarget = false;
            var size = r.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = height;
            return r;
        }

        public static void SetPicture(RectTransform box, Texture picture)
        {
            if (box == null || picture == null) return;
            RectTransform r = Rect("План", box);
            Stretch(r);
            var image = r.gameObject.AddComponent<RawImage>();
            image.texture = picture;
            image.raycastTarget = false;
            var fit = r.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectRatio = (float)picture.width / picture.height;
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        }

        public static Image Icon(Transform parent, string icon, Color color, float size)
        {
            Sprite sprite = UiTheme.Icon(icon);
            if (sprite == null) return null;
            RectTransform r = Rect("Иконка", parent);
            r.sizeDelta = new Vector2(size, size);
            var image = r.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        public static void Outline(RectTransform parent, int radius)
        {
            RectTransform r = Rect("Рамка", parent);
            Stretch(r);
            r.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var image = r.gameObject.AddComponent<Image>();
            image.sprite = UiTheme.Outline(radius, 4);
            image.type = Image.Type.Sliced;
            image.color = Accent;
            image.raycastTarget = false;
        }

        public static void Place(RectTransform r, Vector2 corner, Vector2 shift)
        {
            r.anchorMin = r.anchorMax = r.pivot = corner;
            r.anchoredPosition = shift;
        }

        // Длинная надпись уменьшается, а не вылезает за край.
        public static void Fit(Text label, int min, int max)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = min;
            label.resizeTextMaxSize = max;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private static Button Make(Transform parent, string text, UnityAction click, Color back, Color ink, float height, string icon)
        {
            RectTransform r = Rect("Кнопка " + text, parent);
            Image image = Skin(r, back, ButtonRadius);
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(click);
            var size = r.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = height;
            size.minWidth = size.preferredWidth = 0f;   // кнопки в ряду одной ширины
            size.flexibleWidth = 1f;

            Text label = null;
            if (text.Length > 0)
            {
                label = Label(r, text, 36, ink, FontStyle.Bold, TextAnchor.MiddleCenter);
                Stretch(label.rectTransform);
                label.rectTransform.offsetMin = new Vector2(12f, 4f);
                label.rectTransform.offsetMax = new Vector2(-12f, -4f);
            }
            Image picture = Icon(r, icon, ink, 48f);
            if (picture == null)
            {
                if (label != null) Fit(label, 24, 36);
                return button;
            }
            var pair = r.gameObject.AddComponent<MobileButtonLabel>();
            pair.Icon = picture.rectTransform;
            pair.Label = label;
            return button;
        }

        public static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);   // Destroy срабатывает в конце кадра, а раскладке он мешает сразу
                Object.Destroy(child);
            }
        }
    }
}
