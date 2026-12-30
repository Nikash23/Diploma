// Иконка и надпись внутри кнопки телефона: стоят рядом и вместе по центру.
// Если надпись не помещается, шрифт уменьшается. Пересчёт только когда у кнопки изменилась ширина.

using UnityEngine;
using UnityEngine.UI;

namespace XrInterior.Mobile
{
    [DisallowMultipleComponent]
    public sealed class MobileButtonLabel : MonoBehaviour
    {
        private const float IconSize = 48f, Gap = 14f, Padding = 18f;
        private const int FontSize = 36, MinFontSize = 22;

        public RectTransform Icon;
        public Text Label;

        private float _width = -1f;

        private void LateUpdate()
        {
            Rect rect = ((RectTransform)transform).rect;
            if (rect.width < 1f || Mathf.Abs(rect.width - _width) < 0.5f) return;
            _width = rect.width;

            float taken = Label != null ? IconSize + Gap : IconSize, text = 0f;
            if (Label != null)
            {
                float room = Mathf.Max(10f, rect.width - Padding * 2f - taken);
                Label.fontSize = FontSize;
                text = Label.preferredWidth;
                if (text > room)
                {
                    Label.fontSize = Mathf.Max(MinFontSize, Mathf.FloorToInt(FontSize * room / text));
                    text = Mathf.Min(room, Label.preferredWidth);
                }
            }
            float start = (rect.width - taken - text) * 0.5f;
            Set(Icon, start, IconSize, IconSize);
            if (Label != null) Set(Label.rectTransform, start + taken, text + 6f, rect.height);
        }

        private static void Set(RectTransform r, float x, float width, float height)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(width, height);
            r.anchoredPosition = new Vector2(x, 0f);
        }
    }
}
