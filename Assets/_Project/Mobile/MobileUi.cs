// Простые кирпичики интерфейса телефона: панели, надписи, кнопки, прокрутка. Всё создаётся из кода.

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace XrInterior.Mobile
{
    public static class MobileUi
    {
        public static readonly Color Night = new Color(0.043f, 0.063f, 0.094f, 1f);
        public static readonly Color Card = new Color(0.10f, 0.14f, 0.20f, 0.97f);
        public static readonly Color ButtonColor = new Color(0.18f, 0.24f, 0.34f, 1f);
        public static readonly Color Accent = new Color(0.24f, 0.86f, 0.59f, 1f);
        public static readonly Color Dim = new Color(0.68f, 0.73f, 0.80f, 1f);

        private static Font _font;

        private static Font Font
        {
            get
            {
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _font;
            }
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
            r.anchoredPosition = new Vector2(0f, top ? -offset : offset);
            r.sizeDelta = Vector2.zero;
            r.gameObject.AddComponent<Image>().color = color;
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
            t.font = Font;
            t.fontSize = size;
            t.fontStyle = style;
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
            var image = r.gameObject.AddComponent<Image>();
            image.color = on ? Accent : ButtonColor;
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(click);
            var size = r.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = height;
            Text label = Label(r, text, 38, on ? Night : Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
            Stretch(label.rectTransform);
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
