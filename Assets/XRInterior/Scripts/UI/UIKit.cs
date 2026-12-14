using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using XRInterior.Data;

namespace XRInterior.UI
{
    public static class Theme
    {
        public static Color Hex(string hex) { ColorUtility.TryParseHtmlString("#" + hex, out var c); return c; }

        public static readonly Color Panel = Hex("171C2AF5");
        public static readonly Color Raised = Hex("212A3F");
        public static readonly Color Card = Hex("232B3E");
        public static readonly Color CardBorder = Hex("2F3A52");
        public static readonly Color Field = Hex("1D2436");
        public static readonly Color Text = Hex("F2F5FA");
        public static readonly Color Muted = Hex("8C97AF");
        public static readonly Color Accent = Hex("3B82F6");
        public static readonly Color AccentHover = Hex("5A97F8");
        public static readonly Color AccentDark = Hex("2B63C4");
        public static readonly Color Danger = Hex("F05252");
        public static readonly Color DangerSoft = Hex("4A2630");
        public static readonly Color DangerText = Hex("FF7A7A");
    }

    public enum BtnStyle { Primary, Secondary, Danger, DangerSoft, Key, Field }

    public static class Loc
    {
        public static string Source(ProjectSource s) =>
            s == ProjectSource.Template ? "Шаблон" : s == ProjectSource.Scan ? "Сканирование" : "BIM";
        public static string Units(LengthUnits u) => u == LengthUnits.Meters ? "Метры" : "Сантиметры";
    }

    /// <summary>Фабрика элементов uGUI. Всё строится кодом.</summary>
    public static class UIF
    {
        public static TMP_FontAsset Font;
        static Sprite round, circle;

        // ---------- спрайты ----------
        static Sprite MakeRounded(int size, int r, bool sliced)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(r - x - 0.5f, 0f, x + 0.5f - (size - r));
                    float dy = Mathf.Max(r - y - 0.5f, 0f, y + 0.5f - (size - r));
                    float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100, 0,
                SpriteMeshType.FullRect, sliced ? new Vector4(r, r, r, r) : Vector4.zero);
        }
        public static Sprite Round => round != null ? round : (round = MakeRounded(64, 16, true));
        public static Sprite CircleSprite => circle != null ? circle : (circle = MakeRounded(64, 32, false));

        public static Sprite Thumb(string seed)
        {
            const int W = 256, H = 96;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[W * H];
            Color top = Theme.Hex("2B3650"), bot = Theme.Hex("1B2234");
            for (int y = 0; y < H; y++) { var c = Color.Lerp(bot, top, (float)y / H); for (int x = 0; x < W; x++) px[y * W + x] = c; }
            int h = 17; foreach (char ch in seed ?? "") h = h * 31 + ch;
            var rnd = new System.Random(h);
            Color[] pal = { Theme.Hex("C9A27A"), Theme.Hex("8A94AA"), Theme.Hex("5B9AA0"), Theme.Hex("E4E6EC"), Theme.Hex("D98B5F") };
            for (int i = 0; i < 9; i++)
            {
                int bw = rnd.Next(24, 70), bh = rnd.Next(10, 34);
                int bx = rnd.Next(14, W - bw - 14), by = rnd.Next(12, H - bh - 12);
                var col = pal[rnd.Next(pal.Length)];
                for (int y = by; y < by + bh; y++) for (int x = bx; x < bx + bw; x++) px[y * W + x] = col;
            }
            tex.SetPixels(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(.5f, .5f), 100);
        }

        // ---------- базовые элементы ----------
        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static Image Box(Transform parent, string name, Color c, float radius = 16f)
        {
            var img = Rect(name, parent).gameObject.AddComponent<Image>();
            img.sprite = Round; img.type = Image.Type.Sliced; img.color = c;
            img.pixelsPerUnitMultiplier = 16f / Mathf.Max(1f, radius);
            return img;
        }

        public static Image Circle(Transform parent, string name, Color c, float size)
        {
            var img = Rect(name, parent).gameObject.AddComponent<Image>();
            img.sprite = CircleSprite; img.color = c;
            Size(img, size, size);
            return img;
        }

        public static TextMeshProUGUI Text(Transform parent, string s, float size, Color color,
            FontStyles style = FontStyles.Normal, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var t = Rect("Text", parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (Font != null) t.font = Font;
            t.text = s; t.fontSize = size; t.color = color; t.fontStyle = style; t.alignment = align;
            t.raycastTarget = false; t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        // ---------- раскладка ----------
        public static void Stretch(RectTransform rt, float l = 0, float t = 0, float r = 0, float b = 0)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
        }
        public static void TopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h);
        }
        public static void TopStretch(RectTransform rt, float x, float y, float rightPad, float h)
        {
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(.5f, 1);
            rt.offsetMin = new Vector2(x, -(y + h)); rt.offsetMax = new Vector2(-rightPad, -y);
        }

        public static LayoutElement Size(Component c, float w = -1, float h = -1, float fw = -1, float fh = -1)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            if (w >= 0) { le.preferredWidth = w; le.minWidth = w; }
            if (h >= 0) { le.preferredHeight = h; le.minHeight = h; }
            if (fw >= 0) le.flexibleWidth = fw;
            if (fh >= 0) le.flexibleHeight = fh;
            return le;
        }

        public static HorizontalLayoutGroup HGroup(Transform parent, string name, float spacing = 8, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var h = Rect(name, parent).gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing; h.childAlignment = align;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            return h;
        }

        public static VerticalLayoutGroup AddV(GameObject go, float spacing = 8, int pad = 0, TextAnchor align = TextAnchor.UpperLeft)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing; v.padding = new RectOffset(pad, pad, pad, pad); v.childAlignment = align;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return v;
        }
        public static VerticalLayoutGroup VGroup(Transform parent, string name, float spacing = 8, int pad = 0, TextAnchor align = TextAnchor.UpperLeft)
            => AddV(Rect(name, parent).gameObject, spacing, pad, align);

        public static RectTransform Spacer(Transform parent)
        {
            var rt = Rect("Spacer", parent);
            Size(rt, 0, 0, 1, 1);
            return rt;
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var c = t.GetChild(i);
                c.SetParent(null, false);
                Object.Destroy(c.gameObject);
            }
        }

        // ---------- кнопки и поля ----------
        public static Button Btn(Transform parent, string label, BtnStyle style, UnityAction click,
            float w = -1, float h = 48, float fs = 22)
        {
            Color n, hl, pr, tc = Theme.Text;
            switch (style)
            {
                case BtnStyle.Primary: n = Theme.Accent; hl = Theme.AccentHover; pr = Theme.AccentDark; break;
                case BtnStyle.Danger: n = Theme.Danger; hl = Theme.Hex("F36A6A"); pr = Theme.Hex("C93C3C"); break;
                case BtnStyle.DangerSoft: n = Theme.DangerSoft; hl = Theme.Hex("5E2D3A"); pr = Theme.Hex("3A1D26"); tc = Theme.DangerText; break;
                case BtnStyle.Key: n = Theme.Hex("323C55"); hl = Theme.Hex("46537A"); pr = Theme.AccentDark; break;
                case BtnStyle.Field: n = Theme.Field; hl = Theme.Hex("283149"); pr = Theme.Hex("283149"); break;
                default: n = Theme.Hex("2C354B"); hl = Theme.Hex("3C4868"); pr = Theme.Hex("232B3E"); break;
            }
            var img = Box(parent, "Btn_" + label, Color.white, 12);
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var cb = ColorBlock.defaultColorBlock;
            cb.normalColor = n; cb.highlightedColor = hl; cb.pressedColor = pr; cb.selectedColor = n;
            cb.disabledColor = new Color(n.r, n.g, n.b, 0.4f); cb.colorMultiplier = 1f; cb.fadeDuration = 0.06f;
            b.colors = cb;
            if (click != null) b.onClick.AddListener(click);
            var t = Text(img.transform, label, fs, tc, FontStyles.Bold, TextAlignmentOptions.Center);
            Stretch(t.rectTransform);
            Size(img, w, h);
            return b;
        }

        public static void SetInteractable(Button b, bool on)
        {
            if (b == null) return;
            b.interactable = on;
            var t = b.GetComponentInChildren<TMP_Text>();
            if (t != null) t.alpha = on ? 1f : 0.4f;
        }

        public static TMP_InputField Input(Transform parent, string placeholder, float fs, float h, out Image border)
        {
            var rt = Rect("InputField", parent);
            rt.gameObject.SetActive(false); // чтобы TMP_InputField не инициализировался без ссылок
            border = rt.gameObject.AddComponent<Image>();
            border.sprite = Round; border.type = Image.Type.Sliced; border.color = Theme.CardBorder;
            border.pixelsPerUnitMultiplier = 16f / 12f;
            var fill = Box(rt, "Fill", Theme.Field, 12); Stretch(fill.rectTransform, 2, 2, 2, 2);
            var vp = Rect("Viewport", rt); Stretch(vp, 16, 4, 16, 4); vp.gameObject.AddComponent<RectMask2D>();
            var txt = Text(vp, "", fs, Theme.Text); Stretch(txt.rectTransform);
            var ph = Text(vp, placeholder, fs, Theme.Muted); Stretch(ph.rectTransform);
            var f = rt.gameObject.AddComponent<TMP_InputField>();
            f.targetGraphic = border; f.textViewport = vp; f.textComponent = txt; f.placeholder = ph;
            f.lineType = TMP_InputField.LineType.SingleLine; f.characterLimit = 40;
            f.shouldHideMobileInput = true; f.shouldHideSoftKeyboard = true; // свою клавиатуру рисуем сами
            Size(rt, -1, h);
            rt.gameObject.SetActive(true);
            return f;
        }
    }
}
