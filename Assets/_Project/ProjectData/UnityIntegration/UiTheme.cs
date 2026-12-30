// Единый стиль интерфейса из Figma (экраны Q-02 … Q-20): цвета, шрифт Inter, скругления и иконки.
// Им пользуются и панель в очках (XrMenuPanel), и приложение для телефона (MobileUi).
// Хотите поменять цвет или скругление во всём приложении - меняйте здесь, в одном месте.
// Скруглённые подложки рисуются из кода, поэтому картинок для них не нужно.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class UiTheme
    {
        // ---------- цвета из Figma ----------

        public static readonly Color Panel = Hex(0x1E2430);               // подложка панели: сплошная. В Figma 0,90, но в Unity (линейный цвет) фон просвечивает намного сильнее
        public static readonly Color PanelSolid = Hex(0x1E2430);
        public static readonly Color Night = Hex(0x171C26);               // фон экрана телефона
        public static readonly Color Surface = Hex(0x2A3140);             // кнопки и карточки
        public static readonly Color SurfaceLow = Hex(0x232B39);          // недоступная кнопка, списки
        public static readonly Color Line = Hex(0x465064);                // тонкая рамка
        public static readonly Color Accent = Hex(0x3D8BFF);              // главная кнопка и рамка выбранного
        public static readonly Color AccentText = Hex(0x91BEFF);          // синий текст на тёмном
        public static readonly Color Selected = Hex(0x263E5D);            // заливка выбранного
        public static readonly Color OnAccent = Hex(0x111C30);            // текст на синей кнопке
        public static readonly Color Text = Color.white;
        public static readonly Color TextDim = Hex(0xB8C0CC);
        public static readonly Color TextOff = Hex(0x748095);             // текст недоступной кнопки
        public static readonly Color DangerBack = Hex(0x442B36);
        public static readonly Color DangerText = Hex(0xFF8385);
        public static readonly Color Warning = Hex(0xFFCF77);
        public static readonly Color PlanBack = Hex(0x1B2230);            // подложка под планом комнаты
        public static readonly Color Shade = new Color(0.02f, 0.025f, 0.035f, 0.85f);   // затемнение под окном с вопросом
        public static readonly Color ToggleOff = Hex(0x4B586B);

        // ---------- скругления ----------

        public const int RadiusPanel = 24;
        public const int RadiusButton = 16;
        public const int RadiusSmall = 8;

        private const int Density = 2;   // пикселей картинки на единицу интерфейса, чтобы углы были гладкими

        private static readonly Dictionary<int, Sprite> Shapes = new Dictionary<int, Sprite>();
        private static readonly Dictionary<string, Sprite> Icons = new Dictionary<string, Sprite>();
        private static Font _regular;
        private static Font _semiBold;

        public static Color Hex(int rgb, float alpha = 1f)
        {
            return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);
        }

        /// <summary>Белый прямоугольник со скруглёнными углами. Растягивается без искажения углов (Image.Type.Sliced).</summary>
        public static Sprite Rounded(int radius)
        {
            return Shape(radius, 0);
        }

        /// <summary>Только рамка со скруглёнными углами, внутри пусто.</summary>
        public static Sprite Outline(int radius, int width)
        {
            return Shape(radius, width);
        }

        private static Sprite Shape(int radius, int width)
        {
            int key = radius * 100 + width;
            Sprite sprite;
            if (Shapes.TryGetValue(key, out sprite) && sprite != null) return sprite;

            int r = radius * Density;
            int size = r * 2 + 4;
            float half = size * 0.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Расстояние от точки до края скруглённого квадрата: внутри меньше нуля.
                    float qx = Mathf.Abs(x + 0.5f - half) - (half - r);
                    float qy = Mathf.Abs(y + 0.5f - half) - (half - r);
                    float outside = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
                    float edge = outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
                    float alpha = Mathf.Clamp01(0.5f - edge);
                    if (width > 0) alpha *= Mathf.Clamp01(edge + width * Density + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.name = "UI " + key;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            float border = r + 1f;
            sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f * Density, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            Shapes[key] = sprite;
            return sprite;
        }

        // ---------- шрифт ----------

        /// <summary>Шрифт Inter. Если файла вдруг нет, берётся встроенный шрифт Unity.</summary>
        public static Font GetFont(bool semiBold)
        {
            if (semiBold)
            {
                if (_semiBold == null) _semiBold = LoadFont("ui/fonts/Inter-SemiBold");
                return _semiBold;
            }
            if (_regular == null) _regular = LoadFont("ui/fonts/Inter-Regular");
            return _regular;
        }

        private static Font LoadFont(string path)
        {
            Font font = Resources.Load<Font>(path);
            if (font != null) return font;
            Debug.LogWarning("UiTheme: шрифт " + path + " не найден, взят встроенный.");
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        // ---------- иконки ----------

        /// <summary>Белая иконка из Resources/ui/icons (цвет задаёт Image.color). Нет такой - null.</summary>
        public static Sprite Icon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Sprite sprite;
            if (Icons.TryGetValue(name, out sprite) && sprite != null) return sprite;

            Texture2D texture = Resources.Load<Texture2D>("ui/icons/" + name);
            if (texture == null)
            {
                Debug.LogWarning("UiTheme: нет иконки «" + name + "».");
                return null;
            }
            texture.filterMode = FilterMode.Trilinear;
            texture.mipMapBias = -0.7f;   // чётче, когда панель далеко
            sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            Icons[name] = sprite;
            return sprite;
        }
    }
}
