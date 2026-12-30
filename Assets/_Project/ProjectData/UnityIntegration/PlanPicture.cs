// Картинка плана помещения (вид сверху) для карточек проектов и мастера «Новый проект».
// Рисуется из данных проекта: пол, стены, окна, двери и мебель. Готовых картинок не нужно, план всегда настоящий.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class PlanPicture
    {
        private static readonly Color FloorColor = UiTheme.Hex(0x26405F);
        private static readonly Color WallColor = UiTheme.Hex(0x91BEFF);
        private static readonly Color WindowColor = Color.white;
        private static readonly Color ItemColor = UiTheme.Hex(0x6E8FB8);

        /// <summary>План проекта. null - рисовать нечего (нет помещения). Фон картинки прозрачный.</summary>
        public static Texture2D Draw(Project p, ICatalogService catalog, int width, int height)
        {
            return p == null ? null : Draw(p.Rooms, p.Walls, p.Openings, p.Objects, catalog, width, height);
        }

        public static Texture2D Draw(IList<Room> rooms, IList<Wall> walls, IList<Opening> openings, IList<PlacedObject> objects,
            ICatalogService catalog, int width, int height)
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (Room r in rooms)
            {
                if (r.Boundary == null) continue;
                foreach (PlanPoint q in r.Boundary)
                {
                    minX = Mathf.Min(minX, q.X); maxX = Mathf.Max(maxX, q.X);
                    minZ = Mathf.Min(minZ, q.Z); maxZ = Mathf.Max(maxZ, q.Z);
                }
            }
            if (minX >= maxX || minZ >= maxZ) return null;

            const float margin = 8f;
            float scale = Mathf.Min((width - margin * 2f) / (maxX - minX), (height - margin * 2f) / (maxZ - minZ));
            var canvas = new Canvas2D(width, height, scale,
                width * 0.5f - (minX + maxX) * 0.5f * scale, height * 0.5f - (minZ + maxZ) * 0.5f * scale);

            foreach (Room r in rooms)
                if (r.Boundary != null && r.Boundary.Count > 2) canvas.Polygon(r.Boundary, FloorColor);

            if (objects != null && catalog != null)
            {
                foreach (PlacedObject o in objects)
                {
                    CatalogItem item = catalog.GetItem(o.CatalogId);
                    if (item == null) continue;
                    float hx = item.Size.X * o.Scale.X * 0.5f, hz = item.Size.Z * o.Scale.Z * 0.5f;
                    float a = o.Rotation.Y * Mathf.Deg2Rad, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                    var corners = new List<PlanPoint>(4);
                    for (int i = 0; i < 4; i++)
                    {
                        float x = i == 0 || i == 3 ? -hx : hx, z = i < 2 ? -hz : hz;
                        corners.Add(new PlanPoint(o.Position.X + x * cos + z * sin, o.Position.Z - x * sin + z * cos));
                    }
                    canvas.Polygon(corners, ItemColor);
                }
            }

            float line = Mathf.Max(3f, height / 45f);
            if (walls != null)
            {
                foreach (Wall w in walls)
                    canvas.Line(w.A, w.B, Mathf.Clamp(w.Thickness * scale, line * 0.7f, line * 1.6f), WallColor);

                if (openings != null)
                {
                    foreach (Opening o in openings)
                    {
                        Wall w = null;
                        foreach (Wall x in walls) if (x.Id == o.WallId) { w = x; break; }
                        if (w == null) continue;
                        float dx = w.B.X - w.A.X, dz = w.B.Z - w.A.Z, length = Mathf.Sqrt(dx * dx + dz * dz);
                        if (length < 0.01f) continue;
                        dx /= length; dz /= length;
                        canvas.Line(new PlanPoint(w.A.X + dx * o.Offset, w.A.Z + dz * o.Offset),
                            new PlanPoint(w.A.X + dx * (o.Offset + o.Width), w.A.Z + dz * (o.Offset + o.Width)),
                            line * 1.7f, o.Type == OpeningType.Door ? FloorColor : WindowColor);
                    }
                }
            }
            return canvas.ToTexture();
        }

        /// <summary>Мебель варианта: у открытого - нынешняя расстановка, у остальных - сохранённая в варианте.</summary>
        public static List<PlacedObject> ObjectsOf(Project p, Variant v)
        {
            if (v == null || v.Id == p.ActiveVariantId) return p.Objects;
            var result = new List<PlacedObject>();
            foreach (ObjectState s in v.ObjectStates)
            {
                if (!s.Present) continue;
                PlacedObject source = p.Objects.Find(o => o.Id == s.ObjectId) ?? p.InactiveObjects.Find(o => o.Id == s.ObjectId);
                if (source != null)
                    result.Add(new PlacedObject { CatalogId = source.CatalogId, Position = s.Position, Rotation = s.Rotation, Scale = s.Scale });
            }
            return result;
        }

        /// <summary>Число, которое меняется вместе с расстановкой: по нему видно, что план пора перерисовать.</summary>
        public static long KeyOf(Project p, List<PlacedObject> objects)
        {
            long key = objects.Count * 31L + p.Walls.Count * 7L + p.Openings.Count;
            foreach (PlacedObject o in objects)
                key = key * 31L + Mathf.RoundToInt(o.Position.X * 100f) * 73L + Mathf.RoundToInt(o.Position.Z * 100f) * 19L + Mathf.RoundToInt(o.Rotation.Y);
            return key;
        }

        // Простой холст: заливка многоугольника и линия с гладкими краями.
        private sealed class Canvas2D
        {
            private readonly int _w, _h;
            private readonly float _scale, _ox, _oy;
            private readonly Color32[] _pixels;

            public Canvas2D(int w, int h, float scale, float ox, float oy)
            {
                _w = w; _h = h; _scale = scale; _ox = ox; _oy = oy;
                _pixels = new Color32[w * h];
                for (int i = 0; i < _pixels.Length; i++) _pixels[i] = new Color32(38, 64, 95, 0);   // прозрачный, но цвета пола: без тёмной каймы
            }

            private Vector2 Map(PlanPoint p) { return new Vector2(p.X * _scale + _ox, p.Z * _scale + _oy); }

            private void Blend(int index, Color32 c, float alpha)
            {
                if (alpha <= 0f) return;
                Color32 old = _pixels[index];
                float below = old.a / 255f * (1f - alpha), sum = alpha + below;
                _pixels[index] = new Color32(
                    (byte)((c.r * alpha + old.r * below) / sum), (byte)((c.g * alpha + old.g * below) / sum),
                    (byte)((c.b * alpha + old.b * below) / sum), (byte)(sum * 255f));
            }

            public void Polygon(List<PlanPoint> points, Color color)
            {
                Color32 c = color;
                int n = points.Count;
                var v = new Vector2[n];
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    v[i] = Map(points[i]);
                    min = Mathf.Min(min, v[i].y); max = Mathf.Max(max, v[i].y);
                }

                var cuts = new List<float>(8);
                int y0 = Mathf.Max(0, Mathf.FloorToInt(min)), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(max));
                for (int y = y0; y <= y1; y++)
                {
                    float cy = y + 0.5f;
                    cuts.Clear();
                    for (int i = 0, j = n - 1; i < n; j = i++)
                        if (v[i].y > cy != v[j].y > cy)
                            cuts.Add(v[i].x + (cy - v[i].y) / (v[j].y - v[i].y) * (v[j].x - v[i].x));
                    cuts.Sort();
                    for (int k = 0; k + 1 < cuts.Count; k += 2)
                    {
                        int x0 = Mathf.Max(0, Mathf.FloorToInt(cuts[k])), x1 = Mathf.Min(_w - 1, Mathf.FloorToInt(cuts[k + 1]));
                        for (int x = x0; x <= x1; x++)
                            Blend(y * _w + x, c, Mathf.Clamp01(Mathf.Min(x + 1f, cuts[k + 1]) - Mathf.Max(x, cuts[k])));
                    }
                }
            }

            public void Line(PlanPoint from, PlanPoint to, float width, Color color)
            {
                Color32 c = color;
                Vector2 a = Map(from), b = Map(to);
                float half = width * 0.5f, dx = b.x - a.x, dy = b.y - a.y, sq = dx * dx + dy * dy;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - half - 1f)), x1 = Mathf.Min(_w - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + half + 1f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - half - 1f)), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + half + 1f));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f - a.x, py = y + 0.5f - a.y;
                        float t = sq < 0.0001f ? 0f : Mathf.Clamp01((px * dx + py * dy) / sq);
                        float ex = px - dx * t, ey = py - dy * t;
                        Blend(y * _w + x, c, Mathf.Clamp01(half + 0.5f - Mathf.Sqrt(ex * ex + ey * ey)));
                    }
                }
            }

            public Texture2D ToTexture()
            {
                var texture = new Texture2D(_w, _h, TextureFormat.RGBA32, true);
                texture.name = "План";
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Trilinear;
                texture.hideFlags = HideFlags.HideAndDontSave;
                texture.SetPixels32(_pixels);
                texture.Apply(true, true);
                return texture;
            }
        }
    }
}
