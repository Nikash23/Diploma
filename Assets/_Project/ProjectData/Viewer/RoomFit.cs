// Проект в чужой комнате (A-14): здание ещё не построено, показывать его приходится где угодно.
// Человек отмечает прямоугольник своей комнаты, а мы ищем, как поставить туда расстановку из проекта в настоящем размере,
// чтобы поместилось как можно больше мебели. Что не поместилось - не показывается. Масштаб не меняется:
// уменьшенная мебель выглядела бы игрушечной. Без Unity, проверяется тестами.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Предмет на полу: центр, ширина и глубина, поворот в градусах.</summary>
    public struct FloorItem
    {
        public string Id;
        /// <summary>Вид предмета (id каталога): по нему отличаются варианты расстановки.</summary>
        public string Kind;
        /// <summary>Предметы одной группы (стол и его кресло) ставятся только вместе. null - сам по себе.</summary>
        public string Group;
        public float X, Z, Width, Depth, Yaw;
    }

    /// <summary>Как поставить проект: точка p попадает в Rotate(p, Yaw) + Shift. Items - что поместилось.</summary>
    public sealed class RoomFitResult
    {
        public float Yaw;
        public PlanPoint Shift;
        public HashSet<string> Items;
        /// <summary>Площадь под поместившейся мебелью, м2.</summary>
        public float Score;
    }

    public static class RoomFit
    {
        private const float Margin = 0.05f;   // зазор до стены
        private const int MaxResults = 6;

        private sealed class Candidate { public int Turn; public float X, Z, Score; }

        /// <summary>
        /// left, right - углы стены, если стоять к ней лицом; depth - расстояние от неё до противоположной стены.
        /// straightYaw - поворот, при котором стены проекта параллельны осям. Лучший вариант первый; пусто - ничего не поместилось.
        /// </summary>
        public static List<RoomFitResult> Find(IList<FloorItem> items, float straightYaw, PlanPoint left, PlanPoint right, float depth)
        {
            var result = new List<RoomFitResult>();
            float dx = right.X - left.X, dz = right.Z - left.Z, width = (float)Math.Sqrt(dx * dx + dz * dz);
            if (items.Count == 0 || width < 0.5f || depth < 0.5f) return result;

            result = Find(items, Groups(items, true), straightYaw, left, width, depth, dx, dz);
            // Совсем тесно, стол с креслом не входит: пусть будет хотя бы отдельный предмет.
            return result.Count > 0 ? result : Find(items, Groups(items, false), straightYaw, left, width, depth, dx, dz);
        }

        /// <summary>Кресла и стулья получают в пару ближайший стол, если он не дальше reach.</summary>
        public static void PairSeats(IList<FloorItem> items, Func<FloorItem, bool> isSeat, Func<FloorItem, bool> isTable, float reach = 1.3f)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (!isSeat(items[i])) continue;
                int table = -1;
                float nearest = reach * reach;
                for (int k = 0; k < items.Count; k++)
                {
                    float x = items[i].X - items[k].X, z = items[i].Z - items[k].Z, d = x * x + z * z;
                    if (d > nearest || !isTable(items[k])) continue;
                    nearest = d;
                    table = k;
                }
                if (table < 0) continue;
                FloorItem seat = items[i], desk = items[table];
                seat.Group = desk.Group = desk.Id;
                items[i] = seat;
                items[table] = desk;
            }
        }

        private static List<List<int>> Groups(IList<FloorItem> items, bool together)
        {
            var result = new List<List<int>>();
            var byName = new Dictionary<string, List<int>>();
            for (int i = 0; i < items.Count; i++)
            {
                string name = together ? items[i].Group : null;
                List<int> g;
                if (name == null || !byName.TryGetValue(name, out g))
                {
                    result.Add(g = new List<int>());
                    if (name != null) byName[name] = g;
                }
                g.Add(i);
            }
            return result;
        }

        private static List<RoomFitResult> Find(IList<FloorItem> items, List<List<int>> groups, float straightYaw,
            PlanPoint left, float width, float depth, float dx, float dz)
        {
            var result = new List<RoomFitResult>();
            int n = groups.Count;
            var area = new float[n];
            for (int i = 0; i < n; i++) foreach (int k in groups[i]) area[i] += items[k].Width * items[k].Depth;

            // Своя система координат комнаты: x вдоль стены от левого угла, z от -depth до 0 (стена).
            float frame = (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI) - 90f;
            var random = new Random(1);
            var marks = new long[n];
            for (int i = 0; i < n; i++) marks[i] = ((long)random.Next() << 32) ^ random.Next();

            var minX = new float[4][]; var maxX = new float[4][]; var minZ = new float[4][]; var maxZ = new float[4][];
            var best = new Dictionary<long, Candidate>();   // по набору предметов
            float bestScore = 0f;
            for (int turn = 0; turn < 4; turn++)
            {
                Extents(items, groups, straightYaw + 90f * turn, out minX[turn], out maxX[turn], out minZ[turn], out maxZ[turn]);
                // Лучшая расстановка всегда касается стен каким-нибудь предметом, поэтому других сдвигов не пробуем.
                List<float> xs = Shifts(minX[turn], maxX[turn], Margin, width - Margin);
                List<float> zs = Shifts(minZ[turn], maxZ[turn], Margin - depth, -Margin);
                foreach (float x in xs)
                    foreach (float z in zs)
                    {
                        float score = 0f;
                        long key = 0;
                        for (int i = 0; i < n; i++)
                        {
                            if (!Inside(i, x, z, minX[turn], maxX[turn], minZ[turn], maxZ[turn], width, depth)) continue;
                            score += area[i];
                            key ^= marks[i];
                        }
                        if (score <= 0f || score < bestScore * 0.5f) continue;
                        bestScore = Math.Max(bestScore, score);
                        if (!best.ContainsKey(key)) best[key] = new Candidate { Turn = turn, X = x, Z = z, Score = score };
                    }
            }

            var shown = new HashSet<string>();   // одинаковые на вид варианты не повторяем
            var sorted = new List<Candidate>(best.Values);
            sorted.Sort((a, b) => b.Score.CompareTo(a.Score));
            foreach (Candidate c in sorted)
            {
                if (result.Count >= MaxResults || c.Score < bestScore * 0.5f) break;
                int t = c.Turn;
                var ids = new HashSet<string>();
                var kinds = new List<string>();
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    if (!Inside(i, c.X, c.Z, minX[t], maxX[t], minZ[t], maxZ[t], width, depth)) continue;
                    foreach (int k in groups[i]) { ids.Add(items[k].Id); kinds.Add(items[k].Kind ?? items[k].Id); }
                    x0 = Math.Min(x0, minX[t][i]); x1 = Math.Max(x1, maxX[t][i]);
                    z0 = Math.Min(z0, minZ[t][i]); z1 = Math.Max(z1, maxZ[t][i]);
                }
                kinds.Sort(string.CompareOrdinal);
                if (!shown.Add(t + "|" + string.Join(",", kinds))) continue;
                // Свободное место - поровну с двух сторон, чтобы вокруг мебели были проходы.
                PlanPoint shift = RoomAlignment.Rotate(new PlanPoint(width / 2f - (x0 + x1) / 2f, -depth / 2f - (z0 + z1) / 2f), frame);
                result.Add(new RoomFitResult
                {
                    Yaw = straightYaw + 90f * t + frame,
                    Shift = new PlanPoint(left.X + shift.X, left.Z + shift.Z),
                    Items = ids, Score = c.Score
                });
            }
            return result;
        }

        /// <summary>Поворот, при котором самая длинная стена помещения идёт вдоль оси X.</summary>
        public static float StraightYaw(IList<PlanPoint> boundary)
        {
            float longest = 0f, yaw = 0f;
            for (int i = 0; i < boundary.Count; i++)
            {
                PlanPoint a = boundary[i], b = boundary[(i + 1) % boundary.Count];
                float x = b.X - a.X, z = b.Z - a.Z, length = x * x + z * z;
                if (length <= longest) continue;
                longest = length;
                yaw = 90f - (float)(Math.Atan2(x, z) * 180.0 / Math.PI);
            }
            return yaw;
        }

        /// <summary>Расстояние от стены left-right до точки у противоположной стены. Меньше нуля - точка за стеной.</summary>
        public static float Depth(PlanPoint left, PlanPoint right, PlanPoint far)
        {
            float x = right.X - left.X, z = right.Z - left.Z, length = (float)Math.Sqrt(x * x + z * z);
            return length < 0.001f ? 0f : ((far.X - left.X) * z - (far.Z - left.Z) * x) / length;
        }

        private static bool Inside(int i, float x, float z, float[] minX, float[] maxX, float[] minZ, float[] maxZ, float width, float depth)
        {
            const float e = 0.001f;
            return minX[i] + x >= Margin - e && maxX[i] + x <= width - Margin + e
                   && minZ[i] + z >= Margin - depth - e && maxZ[i] + z <= -Margin + e;
        }

        private static List<float> Shifts(float[] min, float[] max, float from, float to)
        {
            var all = new List<float>();
            for (int i = 0; i < min.Length; i++) { all.Add(from - min[i]); all.Add(to - max[i]); }
            all.Sort();
            var result = new List<float>();
            foreach (float s in all) if (result.Count == 0 || s - result[result.Count - 1] > 0.0005f) result.Add(s);
            return result;
        }

        // Прямоугольники групп после поворота всего проекта.
        private static void Extents(IList<FloorItem> items, List<List<int>> groups, float yaw,
            out float[] minX, out float[] maxX, out float[] minZ, out float[] maxZ)
        {
            int n = groups.Count;
            minX = new float[n]; maxX = new float[n]; minZ = new float[n]; maxZ = new float[n];
            for (int i = 0; i < n; i++)
            {
                minX[i] = minZ[i] = float.MaxValue;
                maxX[i] = maxZ[i] = float.MinValue;
                foreach (int k in groups[i])
                {
                    FloorItem o = items[k];
                    PlanPoint c = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                    double a = (o.Yaw + yaw) * Math.PI / 180.0;
                    float cos = (float)Math.Abs(Math.Cos(a)), sin = (float)Math.Abs(Math.Sin(a));
                    float hx = (o.Width * cos + o.Depth * sin) / 2f, hz = (o.Width * sin + o.Depth * cos) / 2f;
                    minX[i] = Math.Min(minX[i], c.X - hx); maxX[i] = Math.Max(maxX[i], c.X + hx);
                    minZ[i] = Math.Min(minZ[i], c.Z - hz); maxZ[i] = Math.Max(maxZ[i], c.Z + hz);
                }
            }
        }
    }
}
