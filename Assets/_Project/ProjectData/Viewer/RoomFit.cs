// Проект в чужой комнате (A-14): здание ещё не построено, показывать его приходится где угодно.
// Человек отмечает углы своей комнаты, а мы ищем, как поставить туда расстановку из проекта в настоящем размере,
// чтобы поместилось как можно больше мебели. Что не поместилось - не показывается. Масштаб не меняется:
// уменьшенная мебель выглядела бы игрушечной. Без Unity, проверяется тестами.
//
// Прямоугольная комната: расстановка проекта ставится целиком, одним куском.
// Г-образная и с нишами: в главную часть ставится самый большой кусок, в остальные - ещё до двух кусков
// из того, что осталось, с проходом между ними.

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
        /// <summary>Стул или кресло за столом (ставит PairSeats). Нужно только режиму «Удобно».</summary>
        public bool Seat;
        /// <summary>Ставить спинкой к стене: шкаф, телевизор, диван. Спинка - сторона -Z. Нужно только режиму «Удобно».</summary>
        public bool AgainstWall;
        /// <summary>Плоский, по нему ходят: ковёр. Нужно только режиму «Удобно».</summary>
        public bool Flat;
        /// <summary>Открывается спереди (сторона +Z): шкаф, тумба. Нужно только режиму «Удобно».</summary>
        public bool Opens;
        /// <summary>Высота, м: высокое не ставится перед окном. Нужно только режиму «Удобно».</summary>
        public float Height;
        public float X, Z, Width, Depth, Yaw;
    }

    /// <summary>Новое место предмета в координатах проекта.</summary>
    public struct ItemPlace
    {
        public float X, Z, Yaw;
    }

    /// <summary>Как поставить проект: точка p попадает в Rotate(p, Yaw) + Shift. Items - что поместилось.</summary>
    public sealed class RoomFitResult
    {
        public float Yaw;
        public PlanPoint Shift;
        public HashSet<string> Items = new HashSet<string>();
        /// <summary>Предметы, переставленные в другую часть комнаты: сначала новое место, потом Yaw и Shift, как у всех.</summary>
        public Dictionary<string, ItemPlace> Moved = new Dictionary<string, ItemPlace>();
        /// <summary>Площадь под поместившейся мебелью, м2.</summary>
        public float Score;
    }

    public static class RoomFit
    {
        private const float Margin = 0.05f;    // зазор до стены
        private const float Passage = 0.8f;    // проход между кусками расстановки
        private const int MaxResults = 6, MaxPieces = 3;
        // Вокруг настоящей мебели положений в десятки раз больше: близкие считаем за одно, иначе в шлеме ждать минуту.
        private const float Close = 0.001f, CloseCrowded = 0.04f;
        private const int Crowded = 3;

        private struct Box
        {
            public float X0, X1, Z0, Z1;
            public Box Move(float x, float z) { return new Box { X0 = X0 + x, X1 = X1 + x, Z0 = Z0 + z, Z1 = Z1 + z }; }
            public bool Overlaps(Box o, float gap) { return X0 < o.X1 + gap && X1 > o.X0 - gap && Z0 < o.Z1 + gap && Z1 > o.Z0 - gap; }
        }

        // Комната и места, куда нельзя: clear - всему, windows - только высокому.
        private sealed class Space
        {
            public List<PlanPoint> Room;
            public List<Box> Clear = new List<Box>(), Windows = new List<Box>();
            public bool[] Tall;
        }

        private sealed class Candidate
        {
            public int Turn;
            public float X, Z, Score;
            public List<int> Groups;
        }

        /// <summary>Прямоугольная комната: left, right - углы стены, если стоять к ней лицом; depth - до противоположной стены.</summary>
        public static List<RoomFitResult> Find(IList<FloorItem> items, float straightYaw, PlanPoint left, PlanPoint right, float depth)
        {
            return Find(items, straightYaw, Rectangle(left, right, depth));
        }

        public static List<PlanPoint> Rectangle(PlanPoint left, PlanPoint right, float depth)
        {
            float x = right.X - left.X, z = right.Z - left.Z, length = Math.Max(0.001f, (float)Math.Sqrt(x * x + z * z));
            float dx = z / length * depth, dz = -x / length * depth;
            return new List<PlanPoint> { left, right, new PlanPoint(right.X + dx, right.Z + dz), new PlanPoint(left.X + dx, left.Z + dz) };
        }

        /// <summary>
        /// Комната любой формы: углы подряд, в любую сторону. straightYaw - поворот, при котором стены проекта параллельны осям.
        /// keepClear - места, где мебели быть не должно (перед дверью): прямоугольники вдоль стен, по четыре угла.
        /// windows - окна: предметы выше tall перед ними не ставятся.
        /// Лучший вариант первый; пусто - ничего не поместилось или контур неправильный (см. RoomShape.Problem).
        /// </summary>
        public static List<RoomFitResult> Find(IList<FloorItem> items, float straightYaw, IList<PlanPoint> corners,
            IList<List<PlanPoint>> keepClear = null, IList<WindowSpot> windows = null, float tall = 1.3f)
        {
            var none = new List<RoomFitResult>();
            if (items.Count == 0 || RoomShape.Problem(corners) != null) return none;
            float roomYaw;
            List<PlanPoint> shape = RoomShape.Straighten(corners, out roomYaw);
            if (RoomShape.Problem(shape) != null) return none;
            List<PlanPoint> room = RoomAlignment.Inset(shape, Margin);
            if (RoomShape.Problem(room) != null) return none;

            var space = new Space { Room = room };
            if (keepClear != null) foreach (List<PlanPoint> zone in keepClear) space.Clear.Add(Around(zone, roomYaw));
            if (windows != null) foreach (WindowSpot w in windows) space.Windows.Add(Around(w.Clear, roomYaw));

            List<RoomFitResult> result = Find(items, Groups(items, true), straightYaw, space, tall, roomYaw, shape.Count > 4);
            // Совсем тесно, стол с креслом не входит: пусть будет хотя бы отдельный предмет.
            return result.Count > 0 ? result : Find(items, Groups(items, false), straightYaw, space, tall, roomYaw, shape.Count > 4);
        }

        private static Box Around(List<PlanPoint> zone, float yaw)
        {
            var b = new Box { X0 = float.MaxValue, X1 = float.MinValue, Z0 = float.MaxValue, Z1 = float.MinValue };
            foreach (PlanPoint corner in zone)
            {
                PlanPoint p = RoomAlignment.Rotate(corner, yaw);
                b.X0 = Math.Min(b.X0, p.X); b.X1 = Math.Max(b.X1, p.X);
                b.Z0 = Math.Min(b.Z0, p.Z); b.Z1 = Math.Max(b.Z1, p.Z);
            }
            return b;
        }

        private static List<RoomFitResult> Find(IList<FloorItem> items, List<List<int>> groups, float straightYaw,
            Space space, float tall, float roomYaw, bool severalPieces)
        {
            space.Tall = groups.ConvertAll(g => g.Exists(k => items[k].Height > tall)).ToArray();
            var area = new float[groups.Count];
            for (int i = 0; i < area.Length; i++) foreach (int k in groups[i]) area[i] += items[k].Width * items[k].Depth;
            var boxes = new Box[4][];
            for (int t = 0; t < 4; t++) boxes[t] = Boxes(items, groups, straightYaw + 90f * t);

            var all = new List<int>();
            for (int i = 0; i < groups.Count; i++) all.Add(i);
            all.Sort((a, b) => area[b].CompareTo(area[a]));   // сначала крупные: плохие положения отсеиваются раньше
            List<Candidate> first = Search(boxes, area, all, space, new List<Box>(), 0.5f);

            var result = new List<RoomFitResult>();
            var shown = new HashSet<string>();   // одинаковые на вид варианты не повторяем
            foreach (Candidate c in first)
            {
                if (result.Count >= (severalPieces ? MaxResults - 2 : MaxResults)) break;
                // Разворот на 180 градусов новым вариантом не считается.
                if (!shown.Add(c.Turn % 2 + "|" + Look(items, groups, c.Groups))) continue;

                var taken = new List<Box>();
                var free = new List<int>(all);
                var r = new RoomFitResult { Score = c.Score, Yaw = straightYaw + 90f * c.Turn - roomYaw };
                Center(c, boxes[c.Turn], space, taken);
                r.Shift = RoomAlignment.Rotate(new PlanPoint(c.X, c.Z), -roomYaw);
                Take(c, boxes[c.Turn], taken, free);
                foreach (int g in c.Groups) foreach (int k in groups[g]) r.Items.Add(items[k].Id);

                for (int piece = 1; severalPieces && piece < MaxPieces && free.Count > 0; piece++)
                {
                    List<Candidate> more = Search(boxes, area, free, space, taken, 0.999f);
                    if (more.Count == 0) break;
                    Candidate m = more[0];
                    Center(m, boxes[m.Turn], space, taken);
                    Take(m, boxes[m.Turn], taken, free);
                    r.Score += m.Score;
                    float yaw = straightYaw + 90f * m.Turn - roomYaw;
                    PlanPoint shift = RoomAlignment.Rotate(new PlanPoint(m.X, m.Z), -roomYaw);
                    foreach (int g in m.Groups)
                        foreach (int k in groups[g])
                        {
                            FloorItem o = items[k];
                            PlanPoint w = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                            PlanPoint p = RoomAlignment.Rotate(new PlanPoint(w.X + shift.X - r.Shift.X, w.Z + shift.Z - r.Shift.Z), -r.Yaw);
                            r.Items.Add(o.Id);
                            r.Moved[o.Id] = new ItemPlace { X = p.X, Z = p.Z, Yaw = o.Yaw + yaw - r.Yaw };
                        }
                }
                if (!result.Exists(o => Math.Abs(o.Score - r.Score) < 0.001f && Math.Abs((o.Yaw - r.Yaw) % 180f) < 0.1f)) result.Add(r);
            }
            result.Sort((a, b) => b.Score.CompareTo(a.Score));
            return result;
        }

        // Хорошие положения одного куска расстановки, лучшее первое: не хуже лучшего, умноженного на keep.
        // taken - уже занятые места.
        private static List<Candidate> Search(Box[][] boxes, float[] area, List<int> groups, Space space, List<Box> taken, float keep)
        {
            List<PlanPoint> room = space.Room;
            List<Box> clear = space.Clear;
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(room, out minX, out maxX, out minZ, out maxZ);
            var near = new List<int>();
            // Лучшая расстановка всегда касается каким-нибудь предметом стены или прохода, поэтому других сдвигов не пробуем.
            var xs = new List<float>();
            var zs = new List<float>();
            foreach (PlanPoint p in room) { xs.Add(p.X); zs.Add(p.Z); }
            foreach (Box b in taken)
            {
                xs.Add(b.X0 - Passage); xs.Add(b.X1 + Passage);
                zs.Add(b.Z0 - Passage); zs.Add(b.Z1 + Passage);
            }
            foreach (Box b in clear) { xs.Add(b.X0); xs.Add(b.X1); zs.Add(b.Z0); zs.Add(b.Z1); }
            var random = new Random(1);
            var marks = new Dictionary<int, long>();
            foreach (int g in groups) marks[g] = ((long)random.Next() << 32) ^ random.Next();

            var best = new Dictionary<long, Candidate>();   // по набору предметов
            float bestScore = 0f;
            float step = clear.Count > Crowded ? CloseCrowded : Close;
            for (int turn = 0; turn < 4; turn++)
            {
                Box[] all = boxes[turn];
                List<float> moveX = Moves(groups, xs, g => all[g].X0, g => all[g].X1, step);
                List<float> moveZ = Moves(groups, zs, g => all[g].Z0, g => all[g].Z1, step);
                foreach (float x in moveX)
                {
                    near.Clear();   // что вообще может поместиться при таком сдвиге по X
                    float possible = 0f;
                    foreach (int g in groups)
                        if (all[g].X0 + x >= minX - 0.002f && all[g].X1 + x <= maxX + 0.002f) { near.Add(g); possible += area[g]; }
                    if (near.Count == 0 || possible < bestScore * keep) continue;
                    foreach (float z in moveZ)
                    {
                        float score = 0f, left = possible;
                        long key = turn;
                        foreach (int g in near)
                        {
                            left -= area[g];
                            if (all[g].Z0 + z >= minZ - 0.002f && all[g].Z1 + z <= maxZ + 0.002f && Fits(g, all[g].Move(x, z), space, taken))
                            {
                                score += area[g];
                                key ^= marks[g];
                            }
                            if (score + left < bestScore * keep) break;   // уже хуже найденного
                        }
                        if (score <= 0f || score < bestScore * keep || best.ContainsKey(key)) continue;
                        bestScore = Math.Max(bestScore, score);
                        best[key] = new Candidate { Turn = turn, X = x, Z = z, Score = score };
                    }
                }
            }
            var result = new List<Candidate>();
            foreach (Candidate c in best.Values)
            {
                if (c.Score < bestScore * keep) continue;
                c.Groups = groups.FindAll(g => Fits(g, boxes[c.Turn][g].Move(c.X, c.Z), space, taken));
                result.Add(c);
            }
            result.Sort((a, b) => b.Score.CompareTo(a.Score));
            return result;
        }

        private static List<float> Moves(List<int> groups, List<float> lines, Func<int, float> min, Func<int, float> max, float step)
        {
            var all = new List<float>();
            foreach (int g in groups)
                foreach (float line in lines) { all.Add(line - min(g)); all.Add(line - max(g)); }
            all.Sort();
            var result = new List<float>();
            foreach (float s in all) if (result.Count == 0 || s - result[result.Count - 1] > step) result.Add(s);
            return result;
        }

        private static bool Fits(int group, Box b, Space space, List<Box> taken)
        {
            foreach (Box t in space.Clear) if (b.Overlaps(t, -0.002f)) return false;
            if (space.Tall[group]) foreach (Box t in space.Windows) if (b.Overlaps(t, -0.002f)) return false;
            foreach (Box t in taken) if (b.Overlaps(t, Passage - 0.002f)) return false;
            return RoomShape.ContainsRect(space.Room, b.X0, b.X1, b.Z0, b.Z1);
        }

        // Свободное место - поровну с двух сторон, чтобы вокруг мебели были проходы.
        private static void Center(Candidate c, Box[] boxes, Space space, List<Box> taken)
        {
            c.X += (Reach(c, boxes, space, taken, 1f, 0f) - Reach(c, boxes, space, taken, -1f, 0f)) / 2f;
            c.Z += (Reach(c, boxes, space, taken, 0f, 1f) - Reach(c, boxes, space, taken, 0f, -1f)) / 2f;
        }

        // Сколько можно сдвигать весь кусок в одну сторону, пока он не упрётся.
        private static float Reach(Candidate c, Box[] boxes, Space space, List<Box> taken, float x, float z)
        {
            const float step = 0.05f;
            for (float d = step; d < 30f; d += step)
                foreach (int g in c.Groups)
                    if (!Fits(g, boxes[g].Move(c.X + x * d, c.Z + z * d), space, taken)) return d - step;
            return 0f;
        }

        private static void Take(Candidate c, Box[] boxes, List<Box> taken, List<int> free)
        {
            foreach (int g in c.Groups) { taken.Add(boxes[g].Move(c.X, c.Z)); free.Remove(g); }
        }

        private static string Look(IList<FloorItem> items, List<List<int>> groups, List<int> chosen)
        {
            var kinds = new List<string>();
            foreach (int g in chosen) foreach (int k in groups[g]) kinds.Add(items[k].Kind ?? items[k].Id);
            kinds.Sort(string.CompareOrdinal);
            return string.Join(",", kinds);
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
                seat.Seat = true;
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

        // Прямоугольники групп после поворота всего проекта.
        private static Box[] Boxes(IList<FloorItem> items, List<List<int>> groups, float yaw)
        {
            var result = new Box[groups.Count];
            for (int i = 0; i < result.Length; i++)
            {
                var b = new Box { X0 = float.MaxValue, X1 = float.MinValue, Z0 = float.MaxValue, Z1 = float.MinValue };
                foreach (int k in groups[i])
                {
                    FloorItem o = items[k];
                    PlanPoint c = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                    double a = (o.Yaw + yaw) * Math.PI / 180.0;
                    float cos = (float)Math.Abs(Math.Cos(a)), sin = (float)Math.Abs(Math.Sin(a));
                    float hx = (o.Width * cos + o.Depth * sin) / 2f, hz = (o.Width * sin + o.Depth * cos) / 2f;
                    b.X0 = Math.Min(b.X0, c.X - hx); b.X1 = Math.Max(b.X1, c.X + hx);
                    b.Z0 = Math.Min(b.Z0, c.Z - hz); b.Z1 = Math.Max(b.Z1, c.Z + hz);
                }
                result[i] = b;
            }
            return result;
        }
    }
}
