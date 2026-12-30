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

        public static Button Button(Transform parent, string text, UnityAction click, bool on = false, float height = 110f)
        {
            RectTransform r = Rect("Кнопка " + text, parent);
            Image image = Skin(r, on ? Accent : ButtonColor, ButtonRadius);
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(click);
            var size = r.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = height;
            Text label = Label(r, text, 36, on ? UiTheme.OnAccent : Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(12f, 4f);
            label.rectTransform.offsetMax = new Vector2(-12f, -4f);
            label.resizeTextForBestFit = true;   // длинная надпись уменьшается, а не вылезает за кнопку
            label.resizeTextMinSize = 24;
            label.resizeTextMaxSize = 36;
            label.verticalOverflow = VerticalWrapMode.Truncate;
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
