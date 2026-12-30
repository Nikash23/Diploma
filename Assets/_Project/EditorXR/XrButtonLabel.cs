// Иконка и надпись внутри кнопки VR-панели: стоят рядом и вместе по центру (или у левого края).
// Если надпись не помещается, шрифт чуть уменьшается. Пересчёт только когда у кнопки изменилась ширина.

using UnityEngine;
using UnityEngine.UI;

namespace XrInterior.EditorXR
{
    [DisallowMultipleComponent]
    public sealed class XrButtonLabel : MonoBehaviour
    {
        public RectTransform Icon;
        public Text Label;
        public bool Left;
        public int FontSize = 24;
        public int MinFontSize = 15;
        public float IconSize = 32f;
        public float Gap = 8f;
        public float Padding = 12f;

        private float _width = -1f;

        private void LateUpdate()
        {
            float width = ((RectTransform)transform).rect.width;
            if (width < 1f || Mathf.Approximately(width, _width)) return;
            _width = width;

            bool hasText = Label != null && Label.text.Length > 0;
            float taken = Icon == null ? 0f : hasText ? IconSize + Gap : IconSize;
            float room = Mathf.Max(10f, width - Padding * 2f - taken);
            float text = 0f;
            if (hasText)
            {
                Label.fontSize = FontSize;
                text = Label.preferredWidth;
                if (text > room)
                {
                    Label.fontSize = Mathf.Max(MinFontSize, Mathf.FloorToInt(FontSize * room / text));
                    text = Mathf.Min(room, Label.preferredWidth);
                }
            }

            float start = Left ? Padding : (width - taken - text) * 0.5f;
            if (Icon != null) Place(Icon, start, IconSize, IconSize);
            // Небольшой запас по ширине, чтобы последнее слово не перенеслось из-за округления.
            if (hasText) Place(Label.rectTransform, start + taken, text + 4f, ((RectTransform)transform).rect.height);
        }

        private static void Place(RectTransform rect, float x, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, 0f);
        }
    }
}
