// Режим «Удобно» (A-14, FR-105 для людей): мебели меньше, чем в «Максимуме», зато по комнате можно ходить. Без Unity.
//
//  1. Стол, его кресла и место за креслами - одно рабочее место. Ставится и убирается только целиком.
//  2. Начинаем с расстановки проекта: ищем, куда приложить её целым куском, чтобы вошло как можно больше.
//  3. От двери проверяем проходы. Кто загораживает дорогу - снимаем, начиная с самого вредного.
//  4. Всё, что не вошло или было снято, пробуем поставить по одному в другое место. Не вышло - не показываем.
//  Шкафам нужно место спереди и проход к нему, высокое не встаёт перед окнами.
//  5. Порядок: все столы вдоль одного направления; стол стоит задней стороной к стене или к другому столу, сторона к стороне.
//     Соседи в ряду сидят в одну сторону, через стол - лицом друг к другу. Из вариантов лучше тот, где мест больше,
//     а отдельных групп столов меньше.
//  6. Готовое ещё раз проверяет ComfortCheck.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class ComfortResult
    {
        public RoomFitResult Fit;
        public ComfortReport Report;
        /// <summary>Сколько отдельных групп столов: составленные вплотную считаются за одну.</summary>
        public int Groups;
        internal float Rank;
    }

    public static class ComfortFit
    {
        private struct Box
        {
            public float X0, X1, Z0, Z1;
            public Box Move(float x, float z) { return new Box { X0 = X0 + x, X1 = X1 + x, Z0 = Z0 + z, Z1 = Z1 + z }; }
            public bool Overlaps(Box o) { const float e = 0.004f; return X0 < o.X1 - e && X1 > o.X0 + e && Z0 < o.Z1 - e && Z1 > o.Z0 + e; }
            public FootRect Rect() { return new FootRect { X = (X0 + X1) / 2f, Z = (Z0 + Z1) / 2f, HalfX = (X1 - X0) / 2f, HalfZ = (Z1 - Z0) / 2f, Cos = 1f }; }
            public static readonly Box Empty = new Box { X0 = float.MaxValue, X1 = float.MinValue, Z0 = float.MaxValue, Z1 = float.MinValue };
            public Box With(float x, float z) { return new Box { X0 = Math.Min(X0, x), X1 = Math.Max(X1, x), Z0 = Math.Min(Z0, z), Z1 = Math.Max(Z1, z) }; }
            public Box With(Box o) { return With(o.X0, o.Z0).With(o.X1, o.Z1); }
        }

        // Рабочее место или отдельный предмет. Прямоугольники - для четырёх поворотов, в координатах повёрнутого проекта.
        private sealed class Piece
        {
            public List<int> Items = new List<int>();
            public bool Flat, AgainstWall, Tall;
            public float Area;
            public string Kind;
            public int Order { get { return Zones[0].Length > 0 ? 0 : AgainstWall ? 2 : 1; } }
            public Box[][] Solid = new Box[4][], Zones = new Box[4][];
            public Box[][] Fronts = new Box[4][];   // перед шкафом: не для мебели, но сюда можно отодвинуть кресло
            public Box[] SolidAll = new Box[4], All = new Box[4];
            public PlanPoint[] Back = new PlanPoint[4];   // куда смотрит спинка
            public int Desk = -1;                         // номер стола в Solid, если это рабочее место
            public PlanPoint[] Seat = new PlanPoint[4];   // с какой стороны стола сидят, (0; 0) - с разных
        }

        private sealed class Placed
        {
            public Piece Piece;
            public int Turn;
            public float X, Z;
            public Box[] Solid, Zones, Fronts;
            public Box All;
        }

        private struct Pose { public int Turn; public float X, Z, Score; }

        private sealed class Space
        {
            public ComfortSettings S;
            public List<PlanPoint> Room, Inner;   // стены и стены с зазором для мебели
            public FootRect Door;
            public Box DoorBox;
            public List<FootRect> Windows = new List<FootRect>();
            public List<FootRect> Doors = new List<FootRect>();       // остальные двери: место перед ними тоже свободно
            public List<FootRect> Obstacles = new List<FootRect>();   // настоящая мебель и колонны
            public List<Box> ObstacleBoxes = new List<Box>();
            public PlanPoint DoorCenter;
            public WalkMap Walk;
            public Box Bounds;
        }

        /// <summary>
        /// items и straightYaw - как в RoomFit.Find, corners - углы настоящей комнаты, door - её дверь (DoorSpot.Find),
        /// windows - окна (WindowSpot.Find), можно без них. limits - что в комнате уже занято, null - она пустая.
        /// Лучший вариант первый. Пусто - по правилам не вошёл ни один предмет.
        /// </summary>
        public static List<ComfortResult> Find(IList<FloorItem> items, float straightYaw, IList<PlanPoint> corners, DoorSpot door, ComfortSettings s,
            IList<WindowSpot> windows = null, RoomLimits limits = null)
        {
            var result = new List<ComfortResult>();
            if (items.Count == 0 || door == null || RoomShape.Problem(corners) != null) return result;
            float roomYaw;
            var space = new Space { S = s, Room = RoomShape.Straighten(corners, out roomYaw), Bounds = Box.Empty };
            if (RoomShape.Problem(space.Room) != null) return result;
            space.Inner = RoomAlignment.Inset(space.Room, s.WallGap);
            if (RoomShape.Problem(space.Inner) != null) return result;
            foreach (PlanPoint p in space.Room) space.Bounds = space.Bounds.With(p.X, p.Z);
            var spot = new DoorSpot { Clear = door.Clear.ConvertAll(p => RoomAlignment.Rotate(p, roomYaw)) };
            space.Door = FootRect.FromCorners(spot.Clear);
            space.DoorBox = Box.Empty;
            foreach (PlanPoint p in spot.Clear) space.DoorBox = space.DoorBox.With(p.X, p.Z);
            space.DoorCenter = RoomAlignment.Rotate(door.Center, roomYaw);
            if (windows != null)
                foreach (WindowSpot w in windows) space.Windows.Add(FootRect.FromCorners(w.Clear.ConvertAll(p => RoomAlignment.Rotate(p, roomYaw))));
            if (limits != null)
            {
                foreach (FloorItem o in limits.Obstacles)
                {
                    FootRect f = FootRect.Of(Turn(o, roomYaw));
                    space.Obstacles.Add(f);
                    space.ObstacleBoxes.Add(BoxOf(f));
                }
                foreach (List<PlanPoint> zone in limits.KeepClear) space.Doors.Add(FootRect.FromCorners(zone.ConvertAll(p => RoomAlignment.Rotate(p, roomYaw))));
            }
            space.Walk = new WalkMap(space.Room, spot, s.Grid);

            List<Piece> pieces = Pieces(items, straightYaw, s);
            var starts = new List<List<Placed>>();
            var poses = new List<Pose?>();
            foreach (Pose pose in WholePlan(pieces, space, s.Variants + 2)) { starts.Add(PutWhole(pieces, pose, space)); poses.Add(pose); }
            starts.Add(new List<Placed>());   // и с пустой комнаты: в тесных так иногда выходит лучше
            poses.Add(null);

            var shown = new HashSet<string>();
            for (int i = 0; i < starts.Count; i++)
            {
                List<Placed> placed = starts[i];
                ClearPaths(placed, space);
                Tidy(placed, space);
                Fill(pieces, placed, poses[i], space);
                if (placed.Count == 0) continue;
                if (!shown.Add(Look(placed))) continue;
                ComfortResult r = Finish(items, placed, straightYaw, roomYaw, corners, door, s, windows, limits);
                if (r == null) continue;
                r.Groups = CountGroups(placed, s);
                r.Rank = r.Report.Workplaces - s.GroupCost * r.Groups;
                result.Add(r);
            }
            // Главное - рабочие места, но не россыпью. Шкафы и телевизоры - только при равенстве.
            result.Sort((a, b) => a.Rank != b.Rank ? b.Rank.CompareTo(a.Rank) : b.Fit.Score.CompareTo(a.Fit.Score));
            if (result.Count > s.Variants) result.RemoveRange(s.Variants, result.Count - s.Variants);
            return result;
        }

        // ---------- подготовка ----------

        private static List<Piece> Pieces(IList<FloorItem> items, float straightYaw, ComfortSettings s)
        {
            var result = new List<Piece>();
            var byGroup = new Dictionary<string, Piece>();
            for (int i = 0; i < items.Count; i++)
            {
                Piece p;
                string group = items[i].Group;
                if (group == null || !byGroup.TryGetValue(group, out p))
                {
                    result.Add(p = new Piece());
                    if (group != null) byGroup[group] = p;
                }
                p.Items.Add(i);
                p.Area += items[i].Width * items[i].Depth;
            }
            foreach (Piece p in result)
            {
                var kinds = new List<string>();
                foreach (int i in p.Items) kinds.Add((items[i].Kind ?? items[i].Id) + Math.Round(items[i].Width, 2) + "x" + Math.Round(items[i].Depth, 2));
                kinds.Sort(string.CompareOrdinal);
                p.Kind = string.Join("+", kinds);
                p.Flat = p.Items.Count == 1 && items[p.Items[0]].Flat;
                p.AgainstWall = p.Items.Count == 1 && items[p.Items[0]].AgainstWall;
                if (p.Items.Exists(i => ComfortCheck.NeedsPull(items[i], s))) p.Desk = p.Items.FindIndex(i => items[i].Group == items[i].Id);
                p.Tall = p.Items.Exists(i => ComfortCheck.BlocksWindow(items[i], s));
                for (int t = 0; t < 4; t++)
                {
                    float yaw = straightYaw + 90f * t;
                    var solid = new List<Box>();
                    var zones = new List<Box>();
                    var fronts = new List<Box>();
                    foreach (int i in p.Items)
                    {
                        FloorItem o = Turn(items[i], yaw);
                        solid.Add(BoxOf(FootRect.Of(o)));
                        if (o.Opens) fronts.Add(BoxOf(ComfortCheck.FrontZone(o, s)));
                        if (!ComfortCheck.NeedsPull(o, s)) continue;
                        foreach (int k in p.Items)
                            if (items[k].Id == o.Group) zones.Add(BoxOf(ComfortCheck.ChairZone(o, Turn(items[k], yaw), s)));
                    }
                    p.Solid[t] = solid.ToArray();
                    p.Zones[t] = zones.ToArray();
                    p.Fronts[t] = fronts.ToArray();
                    p.SolidAll[t] = Box.Empty;
                    foreach (Box b in solid) p.SolidAll[t] = p.SolidAll[t].With(b);
                    p.All[t] = p.SolidAll[t];
                    foreach (Box b in zones) p.All[t] = p.All[t].With(b);
                    foreach (Box b in fronts) p.All[t] = p.All[t].With(b);
                    if (p.Desk >= 0) p.Seat[t] = SeatSide(p, solid, items);
                    p.Back[t] = RoomAlignment.Rotate(new PlanPoint(0f, -1f), items[p.Items[0]].Yaw + yaw);
                }
            }
            // Сначала рабочие места, потом остальное, в конце то, что стоит у стен: ему хватает остатков.
            result.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : b.Area.CompareTo(a.Area));
            return result;
        }

        private static FloorItem Turn(FloorItem o, float yaw)
        {
            PlanPoint p = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
            o.X = p.X; o.Z = p.Z; o.Yaw += yaw;
            return o;
        }

        private static Box BoxOf(FootRect r)
        {
            Box b = Box.Empty;
            foreach (float x in new[] { -1f, 1f }) foreach (float z in new[] { -1f, 1f }) { PlanPoint p = r.Corner(x, z); b = b.With(p.X, p.Z); }
            return b;
        }

        // ---------- правила для одного предмета ----------

        private static bool FitsRoom(Piece p, int turn, float x, float z, Space space)
        {
            Box all = p.All[turn].Move(x, z);
            if (all.X0 < space.Bounds.X0 - 0.003f || all.X1 > space.Bounds.X1 + 0.003f || all.Z0 < space.Bounds.Z0 - 0.003f || all.Z1 > space.Bounds.Z1 + 0.003f) return false;
            foreach (Box b in p.Solid[turn])
            {
                Box m = b.Move(x, z);
                if (!RoomShape.ContainsRect(space.Inner, m.X0, m.X1, m.Z0, m.Z1)) return false;
                if (!p.Flat && (HitsDoor(m, space) || HitsObstacle(m, space))) return false;
                if (p.Tall && space.Windows.Exists(w => w.Overlaps(m.Rect(), 0.004f))) return false;
            }
            foreach (Box b in p.Zones[turn])
            {
                Box m = b.Move(x, z);
                if (!RoomShape.ContainsRect(space.Room, m.X0, m.X1, m.Z0, m.Z1) || HitsDoor(m, space) || HitsObstacle(m, space)) return false;
            }
            foreach (Box b in p.Fronts[turn])
            {
                Box m = b.Move(x, z);
                if (!RoomShape.ContainsRect(space.Room, m.X0, m.X1, m.Z0, m.Z1) || HitsObstacle(m, space)) return false;
            }
            return !p.AgainstWall || BackToWall(p, turn, x, z, space);
        }

        private static bool HitsDoor(Box b, Space space)
        {
            if (b.Overlaps(space.DoorBox) && b.Rect().Overlaps(space.Door, 0.004f)) return true;
            foreach (FootRect d in space.Doors) if (b.Rect().Overlaps(d, 0.004f)) return true;
            return false;
        }

        private static bool HitsObstacle(Box b, Space space)
        {
            for (int i = 0; i < space.Obstacles.Count; i++)
                if (b.Overlaps(space.ObstacleBoxes[i]) && b.Rect().Overlaps(space.Obstacles[i], 0.004f)) return true;
            return false;
        }

        // За спинкой по всей ширине стена: точки чуть дальше зазора уже вне комнаты.
        private static bool BackToWall(Piece p, int turn, float x, float z, Space space)
        {
            PlanPoint back = p.Back[turn];
            Box b = p.SolidAll[turn].Move(x, z);
            float d = space.S.WallGap + 0.05f, cx = (b.X0 + b.X1) / 2f, cz = (b.Z0 + b.Z1) / 2f, hx = (b.X1 - b.X0) / 2f, hz = (b.Z1 - b.Z0) / 2f;
            bool alongX = Math.Abs(back.Z) > Math.Abs(back.X);
            for (float k = -0.95f; k <= 0.96f; k += 0.475f)
            {
                float px = alongX ? cx + hx * k : cx + Math.Sign(back.X) * (hx + d);
                float pz = alongX ? cz + Math.Sign(back.Z) * (hz + d) : cz + hz * k;
                if (PlanGeometry.Contains(space.Room, px, pz)) return false;
            }
            return true;
        }

        private static bool FitsOthers(Piece p, int turn, float x, float z, List<Placed> placed)
        {
            if (p.Flat) return true;
            Box all = p.All[turn].Move(x, z);
            foreach (Placed o in placed)
            {
                if (o.Piece.Flat || !all.Overlaps(o.All)) continue;
                foreach (Box b in p.Solid[turn])
                {
                    Box m = b.Move(x, z);
                    foreach (Box q in o.Solid) if (m.Overlaps(q)) return false;
                    foreach (Box q in o.Zones) if (m.Overlaps(q)) return false;
                    foreach (Box q in o.Fronts) if (m.Overlaps(q)) return false;
                }
                foreach (Box b in p.Fronts[turn])
                {
                    Box m = b.Move(x, z);
                    foreach (Box q in o.Solid) if (m.Overlaps(q)) return false;
                }
                foreach (Box b in p.Zones[turn])
                {
                    Box m = b.Move(x, z);
                    foreach (Box q in o.Solid) if (m.Overlaps(q)) return false;
                    foreach (Box q in o.Zones) if (m.Overlaps(q)) return false;
                }
            }
            return true;
        }

        // ---------- порядок ----------

        private static PlanPoint SeatSide(Piece p, List<Box> solid, IList<FloorItem> items)
        {
            float x = 0f, z = 0f;
            Box desk = solid[p.Desk];
            for (int i = 0; i < solid.Count; i++)
            {
                if (!items[p.Items[i]].Seat) continue;
                x += solid[i].X0 + solid[i].X1 - desk.X0 - desk.X1;
                z += solid[i].Z0 + solid[i].Z1 - desk.Z0 - desk.Z1;
            }
            if (Math.Max(Math.Abs(x), Math.Abs(z)) < 0.3f) return new PlanPoint(0f, 0f);   // сидят со всех сторон
            return Math.Abs(x) > Math.Abs(z) ? new PlanPoint(Math.Sign(x), 0f) : new PlanPoint(0f, Math.Sign(z));
        }

        // Не смотрится ли стол здесь случайным: вдоль того же направления, что остальные, и не сам по себе посреди комнаты.
        private static bool InOrder(Piece p, int turn, float x, float z, List<Placed> placed, Placed self, Space space)
        {
            if (p.Desk < 0) return true;
            ComfortSettings s = space.S;
            Box b = p.Solid[turn][p.Desk].Move(x, z);
            PlanPoint seat = p.Seat[turn];
            bool joined = false, backed = false, sided = seat.X != 0f || seat.Z != 0f;
            foreach (Placed o in placed)
            {
                if (o == self || o.Piece.Desk < 0) continue;
                Box c = o.Solid[o.Piece.Desk];
                int mine = Along(b), other = Along(c);
                if (mine != 0 && other != 0 && mine != other) return false;
                if (!Near(b, c, s.Join)) continue;
                float alongZ = Common(b.Z0, b.Z1, c.Z0, c.Z1), alongX = Common(b.X0, b.X1, c.X0, c.X1);
                if (Math.Max(alongX, alongZ) < 0.05f) continue;   // наискосок, как в двойном ряду: не сосед
                bool inX = alongZ >= s.JoinShare * Math.Min(b.Z1 - b.Z0, c.Z1 - c.Z0);
                bool inZ = alongX >= s.JoinShare * Math.Min(b.X1 - b.X0, c.X1 - c.X0);
                if (!inX && !inZ) return false;   // уступом
                PlanPoint to = o.Piece.Seat[o.Turn];
                bool known = (seat.X != 0f || seat.Z != 0f) && (to.X != 0f || to.Z != 0f);
                bool row = inX ? seat.Z != 0f : seat.X != 0f;   // стоят бок о бок
                if (known && (row ? seat.X != to.X || seat.Z != to.Z : seat.X != -to.X || seat.Z != -to.Z)) return false;
                joined = true;
                if (known && !row) backed = true;
            }
            // Задняя сторона стола (там монитор) не смотрит в комнату: за ней стена или такой же стол напротив.
            return sided ? backed || AtWall(b, space, new PlanPoint(-seat.X, -seat.Z)) : joined || AtWall(b, space, new PlanPoint(0f, 0f));
        }

        // 1 - длинной стороной вдоль X, 2 - вдоль Z, 0 - почти квадратный.
        private static int Along(Box b)
        {
            float x = b.X1 - b.X0, z = b.Z1 - b.Z0;
            return x > z * 1.1f ? 1 : z > x * 1.1f ? 2 : 0;
        }

        private static bool Near(Box a, Box b, float gap) { return a.X0 < b.X1 + gap && a.X1 > b.X0 - gap && a.Z0 < b.Z1 + gap && a.Z1 > b.Z0 - gap; }

        // back - какой стороной к стене, (0; 0) - любой.
        private static bool AtWall(Box b, Space space, PlanPoint back)
        {
            float near = space.S.Join, share = space.S.JoinShare;
            for (int i = 0; i < space.Inner.Count; i++)
            {
                PlanPoint p = space.Inner[i], q = space.Inner[(i + 1) % space.Inner.Count];
                if (back.Z == 0f && Math.Abs(p.X - q.X) < 0.01f && ((back.X <= 0f && Math.Abs(b.X0 - p.X) < near) || (back.X >= 0f && Math.Abs(b.X1 - p.X) < near))
                    && Common(b.Z0, b.Z1, p.Z, q.Z) >= share * (b.Z1 - b.Z0)) return true;
                if (back.X == 0f && Math.Abs(p.Z - q.Z) < 0.01f && ((back.Z <= 0f && Math.Abs(b.Z0 - p.Z) < near) || (back.Z >= 0f && Math.Abs(b.Z1 - p.Z) < near))
                    && Common(b.X0, b.X1, p.X, q.X) >= share * (b.X1 - b.X0)) return true;
            }
            return false;
        }

        // Снимает столы, которые в куске проекта остались сами по себе. Fill попробует поставить их в ряд или к стене.
        private static void Tidy(List<Placed> placed, Space space)
        {
            for (int i = placed.Count - 1; i >= 0; i--)
            {
                Placed p = placed[i];
                if (InOrder(p.Piece, p.Turn, p.X, p.Z, placed, p, space)) continue;
                placed.RemoveAt(i);
                i = placed.Count;   // сосед мог остаться один
            }
        }

        private static int CountGroups(List<Placed> placed, ComfortSettings s)
        {
            List<Placed> left = placed.FindAll(p => p.Piece.Desk >= 0);
            int count = 0;
            while (left.Count > 0)
            {
                count++;
                var open = new List<Placed> { left[0] };
                left.RemoveAt(0);
                while (open.Count > 0)
                {
                    Box b = open[0].Solid[open[0].Piece.Desk];
                    open.RemoveAt(0);
                    for (int i = left.Count - 1; i >= 0; i--)
                        if (Near(b, left[i].Solid[left[i].Piece.Desk], s.Join)) { open.Add(left[i]); left.RemoveAt(i); }
                }
            }
            return count;
        }

        private static Placed Put(Piece p, int turn, float x, float z)
        {
            return new Placed
            {
                Piece = p, Turn = turn, X = x, Z = z, All = p.All[turn].Move(x, z),
                Solid = Array.ConvertAll(p.Solid[turn], b => b.Move(x, z)), Zones = Array.ConvertAll(p.Zones[turn], b => b.Move(x, z)),
                Fronts = Array.ConvertAll(p.Fronts[turn], b => b.Move(x, z))
            };
        }

        // ---------- весь проект одним куском ----------

        private static List<Pose> WholePlan(List<Piece> pieces, Space space, int count)
        {
            var found = new List<Pose>();
            var looks = new Dictionary<string, int>();
            float best = 0f, passage = space.S.Passage + space.S.Grid;
            for (int turn = 0; turn < 4; turn++)
            {
                // Кусок упирается в стену местом за креслом или мебелью, либо между ним и стеной остаётся проход.
                var xs = new List<float>();
                var zs = new List<float>();
                foreach (Piece p in pieces)
                {
                    Box a = p.All[turn], b = p.SolidAll[turn];
                    foreach (PlanPoint w in space.Inner)
                    {
                        xs.Add(w.X - a.X0); xs.Add(w.X - a.X1); xs.Add(w.X + passage - b.X0); xs.Add(w.X - passage - b.X1);
                        zs.Add(w.Z - a.Z0); zs.Add(w.Z - a.Z1); zs.Add(w.Z + passage - b.Z0); zs.Add(w.Z - passage - b.Z1);
                    }
                }
                xs = Distinct(xs, 0.02f); zs = Distinct(zs, 0.02f);
                foreach (float x in xs)
                {
                    float possible = 0f;
                    foreach (Piece p in pieces) if (InsideX(p, turn, x, space)) possible += p.Area;
                    if (possible < best * 0.6f || possible <= 0f) continue;
                    foreach (float z in zs)
                    {
                        float score = 0f, left = possible;
                        foreach (Piece p in pieces)
                        {
                            if (!InsideX(p, turn, x, space)) continue;
                            left -= p.Area;
                            if (FitsRoom(p, turn, x, z, space)) score += p.Area;
                            if (score + left < best * 0.6f) break;
                        }
                        if (score <= 0f || score < best * 0.6f) continue;
                        best = Math.Max(best, score);
                        found.Add(new Pose { Turn = turn, X = x, Z = z, Score = score });
                    }
                }
            }
            // Из похожих положений (тот же поворот, та же площадь) берём одно.
            found.Sort((a, b) => b.Score.CompareTo(a.Score));
            var result = new List<Pose>();
            foreach (Pose p in found)
            {
                if (result.Count >= count) break;
                string look = p.Turn + "|" + Math.Round(p.Score, 1);
                int n;
                looks.TryGetValue(look, out n);
                if (n >= 1) continue;
                looks[look] = n + 1;
                result.Add(p);
            }
            return result;
        }

        private static bool InsideX(Piece p, int turn, float x, Space space)
        {
            return p.All[turn].X0 + x >= space.Bounds.X0 - 0.003f && p.All[turn].X1 + x <= space.Bounds.X1 + 0.003f;
        }

        private static List<Placed> PutWhole(List<Piece> pieces, Pose pose, Space space)
        {
            var placed = new List<Placed>();
            foreach (Piece p in pieces)
                if (p.Order < 2 && FitsRoom(p, pose.Turn, pose.X, pose.Z, space) && FitsOthers(p, pose.Turn, pose.X, pose.Z, placed))
                    placed.Add(Put(p, pose.Turn, pose.X, pose.Z));
            return placed;
        }

        // ---------- проходы ----------

        private static List<FootRect> Furniture(List<Placed> placed, Placed without, Space space)
        {
            var result = new List<FootRect>(space.Obstacles);
            foreach (Placed p in placed) if (p != without && !p.Piece.Flat) foreach (Box b in p.Solid) result.Add(b.Rect());
            return result;
        }

        private static bool CanReach(Placed p, Space space)
        {
            foreach (Box b in p.Zones) if (!space.Walk.Reached(b.Rect(), space.S.Passage / 2f)) return false;
            foreach (Box b in p.Fronts) if (!space.Walk.Reached(b.Rect(), space.S.Passage / 2f)) return false;
            return true;
        }

        private static bool AllReached(List<Placed> placed, Space space)
        {
            space.Walk.Walk(Furniture(placed, null, space), space.S.Passage);
            return placed.TrueForAll(p => CanReach(p, space));
        }

        // Пока есть недоступные места, снимаем тот предмет, после которого доступной мебели остаётся больше всего.
        private static void ClearPaths(List<Placed> placed, Space space)
        {
            while (placed.Count > 0 && !AllReached(placed, space))
            {
                Placed worst = null;
                float best = -1f;
                foreach (Placed p in placed)
                {
                    space.Walk.Walk(Furniture(placed, p, space), space.S.Passage);
                    float area = 0f;
                    foreach (Placed o in placed) if (o != p && CanReach(o, space)) area += o.Piece.Area;
                    if (area <= best) continue;
                    best = area;
                    worst = p;
                }
                placed.Remove(worst);
            }
        }

        // ---------- по одному в свободные места ----------

        private static void Fill(List<Piece> pieces, List<Placed> placed, Pose? plan, Space space)
        {
            var free = new List<Piece>(pieces);
            foreach (Placed p in placed) free.Remove(p.Piece);
            var hopeless = new HashSet<string>();
            while (free.Count > 0)
            {
                Piece p = free[0];
                free.RemoveAt(0);
                if (plan.HasValue && TryPlan(p, placed, plan.Value, space)) continue;
                if (hopeless.Contains(p.Kind)) continue;   // такому же места уже не нашлось
                if (!TryAdd(p, placed, space)) hopeless.Add(p.Kind);
            }
        }

        // Сначала - туда, где предмет стоит в проекте.
        private static bool TryPlan(Piece p, List<Placed> placed, Pose plan, Space space)
        {
            if (!FitsRoom(p, plan.Turn, plan.X, plan.Z, space) || !FitsOthers(p, plan.Turn, plan.X, plan.Z, placed)
                || !InOrder(p, plan.Turn, plan.X, plan.Z, placed, null, space)) return false;
            Placed o = Put(p, plan.Turn, plan.X, plan.Z);
            placed.Add(o);
            if (AllReached(placed, space)) return true;
            placed.Remove(o);
            return false;
        }

        private static bool TryAdd(Piece p, List<Placed> placed, Space space)
        {
            float passage = space.S.Passage + space.S.Grid;
            var poses = new List<Pose>();
            for (int turn = 0; turn < 4; turn++)
            {
                Box a = p.All[turn], b = p.SolidAll[turn];
                var xs = new List<float>();
                var zs = new List<float>();
                foreach (PlanPoint w in space.Inner)
                {
                    xs.Add(w.X - a.X0); xs.Add(w.X - a.X1); xs.Add(w.X - b.X0); xs.Add(w.X - b.X1); xs.Add(w.X + passage - b.X0); xs.Add(w.X - passage - b.X1);
                    zs.Add(w.Z - a.Z0); zs.Add(w.Z - a.Z1); zs.Add(w.Z - b.Z0); zs.Add(w.Z - b.Z1); zs.Add(w.Z + passage - b.Z0); zs.Add(w.Z - passage - b.Z1);
                }
                xs.Add(space.DoorBox.X1 - a.X0); xs.Add(space.DoorBox.X0 - a.X1);
                zs.Add(space.DoorBox.Z1 - a.Z0); zs.Add(space.DoorBox.Z0 - a.Z1);
                foreach (Placed o in placed)
                    foreach (Box q in o.Solid)
                    {
                        xs.Add(q.X1 - b.X0); xs.Add(q.X0 - b.X1); xs.Add(q.X0 - b.X0); xs.Add(q.X1 - b.X1); xs.Add(q.X1 + passage - b.X0); xs.Add(q.X0 - passage - b.X1);
                        zs.Add(q.Z1 - b.Z0); zs.Add(q.Z0 - b.Z1); zs.Add(q.Z0 - b.Z0); zs.Add(q.Z1 - b.Z1); zs.Add(q.Z1 + passage - b.Z0); zs.Add(q.Z0 - passage - b.Z1);
                    }
                foreach (Placed o in placed)
                    foreach (Box q in o.Zones) { xs.Add(q.X1 - a.X0); xs.Add(q.X0 - a.X1); zs.Add(q.Z1 - a.Z0); zs.Add(q.Z0 - a.Z1); }
                foreach (Box q in space.ObstacleBoxes)
                {
                    xs.Add(q.X1 - a.X0); xs.Add(q.X0 - a.X1); xs.Add(q.X1 + passage - b.X0); xs.Add(q.X0 - passage - b.X1);
                    zs.Add(q.Z1 - a.Z0); zs.Add(q.Z0 - a.Z1); zs.Add(q.Z1 + passage - b.Z0); zs.Add(q.Z0 - passage - b.Z1);
                }
                xs.RemoveAll(x => !InsideX(p, turn, x, space));
                xs = Distinct(xs, 0.02f); zs = Distinct(zs, 0.02f);
                foreach (float x in xs)
                    foreach (float z in zs)
                    {
                        if (!FitsOthers(p, turn, x, z, placed) || !InOrder(p, turn, x, z, placed, null, space) || !FitsRoom(p, turn, x, z, space)) continue;
                        poses.Add(new Pose { Turn = turn, X = x, Z = z, Score = Snug(b.Move(x, z), placed, space) });
                    }
            }
            poses.Sort((a, b) => b.Score.CompareTo(a.Score));
            for (int i = 0; i < poses.Count && i < space.S.PlacesToTry; i++)
            {
                Placed o = Put(p, poses[i].Turn, poses[i].X, poses[i].Z);
                placed.Add(o);
                if (AllReached(placed, space)) return true;
                placed.Remove(o);
            }
            return false;
        }

        // Чем длиннее стороны, которыми предмет прижат к стенам и другой мебели, тем больше места остаётся остальным.
        // При равенстве - подальше от двери.
        private static float Snug(Box b, List<Placed> placed, Space space)
        {
            const float near = 0.08f;
            float touch = 0f;
            List<PlanPoint> w = space.Inner;
            for (int i = 0; i < w.Count; i++)
            {
                PlanPoint p = w[i], q = w[(i + 1) % w.Count];
                if (Math.Abs(p.X - q.X) < 0.01f && (Math.Abs(b.X0 - p.X) < near || Math.Abs(b.X1 - p.X) < near)) touch += Common(b.Z0, b.Z1, p.Z, q.Z);
                if (Math.Abs(p.Z - q.Z) < 0.01f && (Math.Abs(b.Z0 - p.Z) < near || Math.Abs(b.Z1 - p.Z) < near)) touch += Common(b.X0, b.X1, p.X, q.X);
            }
            foreach (Placed o in placed)
                foreach (Box q in o.Solid)
                {
                    if (Math.Abs(b.X0 - q.X1) < near || Math.Abs(b.X1 - q.X0) < near) touch += Common(b.Z0, b.Z1, q.Z0, q.Z1);
                    if (Math.Abs(b.Z0 - q.Z1) < near || Math.Abs(b.Z1 - q.Z0) < near) touch += Common(b.X0, b.X1, q.X0, q.X1);
                }
            return touch + 0.02f * PlanGeometry.Dist((b.X0 + b.X1) / 2f, (b.Z0 + b.Z1) / 2f, space.DoorCenter.X, space.DoorCenter.Z);
        }

        private static float Common(float a0, float a1, float b0, float b1)
        {
            return Math.Max(0f, Math.Min(a1, Math.Max(b0, b1)) - Math.Max(a0, Math.Min(b0, b1)));
        }

        private static List<float> Distinct(List<float> all, float step)
        {
            all.Sort();
            var result = new List<float>();
            foreach (float v in all) if (result.Count == 0 || v - result[result.Count - 1] > step) result.Add(v);
            return result;
        }

        // ---------- результат ----------

        private static string Look(List<Placed> placed)
        {
            var kinds = new List<string>();
            foreach (Placed p in placed) kinds.Add(p.Piece.Kind);
            kinds.Sort(string.CompareOrdinal);
            return string.Join(",", kinds);
        }

        // Большинство предметов стоят, как в проекте, одним куском: его положение и берём за общее, остальные записываем в Moved.
        private static ComfortResult Finish(IList<FloorItem> items, List<Placed> placed, float straightYaw, float roomYaw,
            IList<PlanPoint> corners, DoorSpot door, ComfortSettings s, IList<WindowSpot> windows, RoomLimits limits)
        {
            while (placed.Count > 0)
            {
                Placed main = placed[0];
                var fit = new RoomFitResult { Yaw = straightYaw + 90f * main.Turn - roomYaw, Shift = RoomAlignment.Rotate(new PlanPoint(main.X, main.Z), -roomYaw) };
                foreach (Placed p in placed)
                {
                    fit.Score += p.Piece.Area;
                    bool same = p.Turn == main.Turn && Math.Abs(p.X - main.X) < 0.0001f && Math.Abs(p.Z - main.Z) < 0.0001f;
                    float yaw = straightYaw + 90f * p.Turn - roomYaw;
                    PlanPoint shift = RoomAlignment.Rotate(new PlanPoint(p.X, p.Z), -roomYaw);
                    foreach (int i in p.Piece.Items)
                    {
                        FloorItem o = items[i];
                        fit.Items.Add(o.Id);
                        if (same) continue;
                        PlanPoint w = RoomAlignment.Rotate(new PlanPoint(o.X, o.Z), yaw);
                        PlanPoint q = RoomAlignment.Rotate(new PlanPoint(w.X + shift.X - fit.Shift.X, w.Z + shift.Z - fit.Shift.Z), -fit.Yaw);
                        fit.Moved[o.Id] = new ItemPlace { X = q.X, Z = q.Z, Yaw = o.Yaw + yaw - fit.Yaw };
                    }
                }
                ComfortReport report = ComfortCheck.Check(corners, door, ComfortCheck.InRoom(items, fit), s, windows, limits);
                if (report.Problems.Count == 0) return new ComfortResult { Fit = fit, Report = report };
                // Сюда попадаем, только если две проверки разошлись: нарушителя не показываем.
                if (placed.RemoveAll(p => p.Piece.Items.Exists(i => report.Bad.Contains(items[i].Id))) == 0) return null;
            }
            return null;
        }
    }
}
