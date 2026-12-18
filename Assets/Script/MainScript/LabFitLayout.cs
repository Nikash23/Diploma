using System.Collections.Generic;
using UnityEngine;

namespace XRInterior.Reality
{
    /// <summary>
    /// Расчёт раскладки лаборатории под другую комнату (только геометрия, без объектов сцены). Владелец: разработчик A.
    /// Все величины в осях модели: X вдоль ширины пола, Z вдоль глубины, метры.
    /// Оболочка (стены, пол, потолок, дверь) потом растягивается; предметы мебели размер не меняют, а только сдвигаются:
    /// стоял у стены, остаётся у стены с тем же зазором; стоял в середине, сдвигается пропорционально.
    /// Предмет прячется, если он не помещается, налез на другой, попал в настоящую мебель или за контур комнаты.
    /// </summary>
    public static class LabFitLayout
    {
        public class Group
        {
            public readonly List<int> Items = new List<int>();
            public Bounds Original;
            public Vector3 Shift;
            public bool Visible = true;
            public string HiddenWhy = "";
        }

        public const float WallGap = 0.6f;          // предмет ближе этого к стене считается стоящим у стены
        private const float HighUp = 2.0f;          // низ выше этого: потолок, светильники
        private const float TallPart = 2.2f;        // выше этого: стена, колонна, стекло
        private const float LongPart = 0.6f;        // доля стороны пола: длиннее этого часть оболочки
        private const float InWall = 0.15f;         // центр так близко к краю пола: предмет встроен в стену
        private const float MaxOverlap = 0.1f;      // допустимое наложение предметов (доля площади меньшего)

        /// <summary>Стена, потолок, колонна и т. п. (растягивается вместе с комнатой).</summary>
        public static bool IsShell(Bounds b, Bounds floor)
        {
            float top = floor.max.y;
            if (b.min.y - top > HighUp || b.size.y > TallPart) return true;
            if (b.size.x > floor.size.x * LongPart || b.size.z > floor.size.z * LongPart) return true;
            float edge = Mathf.Min(
                Mathf.Min(b.center.x - floor.min.x, floor.max.x - b.center.x),
                Mathf.Min(b.center.z - floor.min.z, floor.max.z - b.center.z));
            return edge < InWall;
        }

        /// <summary>Части одного предмета (и то, что на нём стоит) собрать в группы, чтобы они двигались вместе.</summary>
        public static List<Group> MakeGroups(IReadOnlyList<Bounds> items)
        {
            int n = items.Count;
            var root = new int[n];
            for (int i = 0; i < n; i++) root[i] = i;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (Belongs(items[i], items[j])) root[Find(root, j)] = Find(root, i);

            var map = new Dictionary<int, Group>();
            var groups = new List<Group>();
            for (int i = 0; i < n; i++)
            {
                int r = Find(root, i);
                Group g;
                if (!map.TryGetValue(r, out g))
                {
                    g = new Group { Original = items[i] };
                    map[r] = g;
                    groups.Add(g);
                }
                else g.Original.Encapsulate(items[i]);
                g.Items.Add(i);
            }
            return groups;
        }

        /// <summary>
        /// Посчитать сдвиги и видимость. width, depth: размеры новой комнаты по осям X и Z модели.
        /// obstacles: настоящая мебель; outline: контур скана (x, z); оба в осях модели, уже поставленной на место.
        /// </summary>
        public static void Place(List<Group> groups, Bounds floor, float width, float depth,
            IReadOnlyList<Bounds> obstacles, IReadOnlyList<Vector2> outline)
        {
            float cx = floor.center.x, cz = floor.center.z;
            foreach (Group g in groups)
            {
                g.Visible = true;
                g.HiddenWhy = "";
                Bounds b = g.Original;
                bool okX, okZ;
                float dx = AxisShift(b.min.x - cx, b.max.x - cx, floor.size.x * 0.5f, width * 0.5f, out okX);
                float dz = AxisShift(b.min.z - cz, b.max.z - cz, floor.size.z * 0.5f, depth * 0.5f, out okZ);
                g.Shift = new Vector3(dx, 0f, dz);
                if (!okX || !okZ) Hide(g, "too big");
                else if (outline != null && outline.Count >= 3 && !InsideOutline(Moved(g), outline)) Hide(g, "outside outline");
                else if (obstacles != null)
                    foreach (Bounds o in obstacles)
                        if (Overlap(Moved(g), o) > 0f) { Hide(g, "real furniture"); break; }
            }

            // Крупные предметы важнее: мелкий, налезший на крупный, прячется.
            var order = new List<Group>(groups);
            order.Sort((a, b) => Area(b.Original).CompareTo(Area(a.Original)));
            var placed = new List<Group>();
            foreach (Group g in order)
            {
                if (!g.Visible) continue;
                foreach (Group p in placed)
                {
                    float now = Overlap(Moved(g), Moved(p));
                    if (now > MaxOverlap && now > Overlap(g.Original, p.Original) + 0.05f) { Hide(g, "overlap"); break; }
                }
                if (g.Visible) placed.Add(g);
            }
        }

        // Сдвиг по одной оси. a, b: края предмета от центра пола; h0, h1: половина старой и новой стороны.
        private static float AxisShift(float a, float b, float h0, float h1, out bool fits)
        {
            fits = b - a <= 2f * h1;
            if (!fits) return 0f;
            float gapLow = a + h0, gapHigh = h0 - b;
            float shift;
            if (gapLow < WallGap && gapLow <= gapHigh) shift = h0 - h1;         // у стены «минус»
            else if (gapHigh < WallGap) shift = h1 - h0;                         // у стены «плюс»
            else
            {
                float c = (a + b) * 0.5f;
                shift = c * (h1 / h0) - c;
            }
            // Не выходить за стены.
            if (a + shift < -h1) shift = -h1 - a;
            if (b + shift > h1) shift = h1 - b;
            return shift;
        }

        public static Bounds Moved(Group g)
        {
            return new Bounds(g.Original.center + g.Shift, g.Original.size);
        }

        private static void Hide(Group g, string why) { g.Visible = false; g.HiddenWhy = why; }

        private static float Area(Bounds b) { return Mathf.Max(b.size.x * b.size.z, 1e-4f); }

        // Доля площади меньшего предмета, закрытая другим (0, если они на разной высоте).
        private static float Overlap(Bounds a, Bounds b)
        {
            float y = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
            if (y <= 0.02f) return 0f;
            return Cover(a, b);
        }

        private static float Cover(Bounds a, Bounds b)
        {
            float x = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
            float z = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
            if (x <= 0f || z <= 0f) return 0f;
            return x * z / Mathf.Min(Area(a), Area(b));
        }

        // Монитор над столом, ножка под столешницей, стул, задвинутый под стол.
        private static bool Belongs(Bounds a, Bounds b)
        {
            if (Cover(a, b) > 0.3f) return true;
            Bounds small = Area(a) < Area(b) ? a : b, big = Area(a) < Area(b) ? b : a;
            Vector3 c = small.center;
            return c.x > big.min.x && c.x < big.max.x && c.z > big.min.z && c.z < big.max.z;
        }

        private static int Find(int[] r, int i)
        {
            while (r[i] != i) { r[i] = r[r[i]]; i = r[i]; }
            return i;
        }

        // Углы предмета (с запасом 0,2 м на неровность скана) внутри контура.
        private static bool InsideOutline(Bounds b, IReadOnlyList<Vector2> poly)
        {
            float ex = Mathf.Max(b.extents.x - 0.2f, b.extents.x * 0.3f);
            float ez = Mathf.Max(b.extents.z - 0.2f, b.extents.z * 0.3f);
            for (int i = 0; i < 4; i++)
            {
                float x = b.center.x + ((i & 1) == 0 ? -ex : ex);
                float z = b.center.z + ((i & 2) == 0 ? -ez : ez);
                if (!Contains(poly, x, z)) return false;
            }
            return true;
        }

        private static bool Contains(IReadOnlyList<Vector2> poly, float x, float z)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > z) != (b.y > z) && x < (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }
    }
}