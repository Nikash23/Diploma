// Готовые наборы мебели по типу комнаты. Без Unity. Остальные типы - в RoomKits.Home.cs.
//
// Кабинет считает обычный расчёт «Удобно» (ComfortFit): столы рядами. У остальных правила свои, поэтому и расчёт здесь:
//  - класс: доска на стене без окна и двери, парты рядами лицом к ней, у каждого места есть проход сбоку;
//  - гостиная: телевизор у стены, диван напротив, столик между ними, кресла сбоку, обеденный стол - если есть место;
//  - коридор: всё вдоль стен, посередине широкий проход до каждого конца и каждой двери.
// «Максимум» - те же правила, но проходы теснее. Количество мебели подбирается по размеру комнаты.
//
// Считаем в выпрямленной комнате (стены вдоль осей). Готовое ещё раз проверяет ComfortCheck, как и у других расстановок.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public enum RoomKind { Office, Class, Living, Corridor, Meeting, Bedroom, Kids, Kitchen, Bathroom }

    public static partial class RoomKits
    {
        public static readonly RoomKind[] All = { RoomKind.Office, RoomKind.Class, RoomKind.Meeting, RoomKind.Corridor,
            RoomKind.Living, RoomKind.Bedroom, RoomKind.Kids, RoomKind.Kitchen, RoomKind.Bathroom };

        /// <summary>Комнаты для работы и учёбы, остальные - для дома. Так они разложены в меню.</summary>
        public static bool IsWork(RoomKind kind) { return kind == RoomKind.Office || kind == RoomKind.Class || kind == RoomKind.Meeting || kind == RoomKind.Corridor; }

        public static string NameOf(RoomKind kind)
        {
            switch (kind)
            {
                case RoomKind.Class: return "Класс";
                case RoomKind.Living: return "Гостиная";
                case RoomKind.Corridor: return "Коридор";
                case RoomKind.Meeting: return "Переговорная";
                case RoomKind.Bedroom: return "Спальня";
                case RoomKind.Kids: return "Детская";
                case RoomKind.Kitchen: return "Кухня";
                case RoomKind.Bathroom: return "Ванная";
                default: return "Кабинет";
            }
        }

        public static string About(RoomKind kind)
        {
            switch (kind)
            {
                case RoomKind.Class: return "парты рядами лицом к доске";
                case RoomKind.Living: return "диван напротив телевизора";
                case RoomKind.Corridor: return "всё вдоль стен, широкий проход";
                case RoomKind.Meeting: return "общий стол, всем виден экран";
                case RoomKind.Bedroom: return "к кровати подход с боков";
                case RoomKind.Kids: return "кровать, стол и место играть";
                case RoomKind.Kitchen: return "плита, мойка и холодильник рядом";
                case RoomKind.Bathroom: return "перед всем есть место";
                default: return "столы рядами, шкафы у стен";
            }
        }

        /// <summary>Тип комнаты проекта. Не выбран - угадываем по форме: длинная узкая комната - коридор, иначе кабинет.</summary>
        public static RoomKind KindOf(Project p)
        {
            RoomKind kind;
            if (p != null && !string.IsNullOrEmpty(p.RoomKind) && Enum.TryParse(p.RoomKind, out kind) && Enum.IsDefined(typeof(RoomKind), kind)) return kind;
            if (p == null || p.Rooms.Count == 0) return RoomKind.Office;
            return p.Rooms[0].Template == RoomTemplate.Corridor ? RoomKind.Corridor
                : p.Rooms[0].Template == RoomTemplate.Auditorium ? RoomKind.Class : RoomKind.Office;
        }

        /// <summary>
        /// Мебель для кабинета, расставленная рядами: её дальше двигает обычный расчёт. Столов и шкафов - по площади комнаты.
        /// </summary>
        public static List<PlacedObject> Office(float area, out Room room)
        {
            var result = new List<PlacedObject>();
            int desks = Math.Max(2, Math.Min(16, (int)Math.Ceiling(area / 3.5f))), shelves = Math.Max(1, Math.Min(6, (int)Math.Round(area / 10f)));
            for (int i = 0; i < desks; i++)
            {
                int row = i % 2, block = i / 8, n = i / 2 - block * 4;
                float x = n * 1.34f + block * 9f, side = row == 0 ? -1f : 1f;
                // Человек сидит со стороны -Z стола, у офисного кресла спинка со стороны +Z.
                Put(result, "table_desk_01", x, side * 0.41f, row == 0 ? 0f : 180f);
                Put(result, "chair_office_01", x, side * 1.14f, row == 0 ? 180f : 0f);
            }
            for (int i = 0; i < shelves; i++) Put(result, "bookcase_01", i * 0.92f, 5f, 180f);
            for (int i = 0; i < 2; i++) Put(result, "cabinet_low_01", 7f + i * 0.82f, 5f, 180f);
            for (int i = 0; i < 2; i++) Put(result, "plant_floor_01", 10f + i * 2f, 5f, 180f);
            room = new Room { Id = "kit", Name = "Набор", Boundary = new List<PlanPoint> { new PlanPoint(-2f, -6f), new PlanPoint(20f, -6f), new PlanPoint(20f, 6f), new PlanPoint(-2f, 6f) } };
            return result;
        }

        private static void Put(List<PlacedObject> list, string id, float x, float z, float yaw)
        {
            list.Add(new PlacedObject { Id = "kit" + list.Count, CatalogId = id, Position = new Vec3(x, 0f, z), Rotation = new Vec3(0f, yaw, 0f) });
        }

        /// <summary>Расстановки набора, лучшая первая. Мебель добавляется в задачу.</summary>
        internal static List<LayoutVariant> Find(LayoutTask task, bool comfort)
        {
            var found = new List<Plan>();
            Site site = new Site(task, comfort);
            switch (task.Kit.Value)
            {
                case RoomKind.Class: Classes(site, found); break;
                case RoomKind.Living: Livings(site, found); break;
                case RoomKind.Corridor: Corridors(site, found); break;
                case RoomKind.Meeting: Meetings(site, found); break;
                case RoomKind.Bedroom: Bedrooms(site, found); break;
                case RoomKind.Kids: Kids(site, found); break;
                case RoomKind.Kitchen: Kitchens(site, found); break;
                case RoomKind.Bathroom: Bathrooms(site, found); break;
            }
            found.RemoveAll(p => p.Items.Count == 0);
            found.Sort((a, b) => b.Score.CompareTo(a.Score));
            var looks = new HashSet<string>();
            var result = new List<LayoutVariant>();
            foreach (Plan plan in found)
            {
                if (result.Count == task.Rules.Variants) break;
                if (!looks.Add(plan.Look())) continue;
                LayoutVariant v = RoomLayout.FromKit(task, plan.Items, plan.OnWall, -site.Yaw);
                if (v == null || (comfort && v.Report != null && v.Report.Problems.Count > 0)) continue;
                result.Add(v);
            }
            return result;
        }

        // =====================================================================
        // Комната и проверки
        // =====================================================================

        private sealed class Side
        {
            public PlanPoint A, B;
            public float Length, Tx, Tz, Nx, Nz, Yaw;   // вдоль стены, внутрь комнаты, поворот предмета спинкой к этой стене
            public PlanPoint At(float along, float off) { return new PlanPoint(A.X + Tx * along + Nx * off, A.Z + Tz * along + Nz * off); }
        }

        private sealed class Site
        {
            public readonly LayoutTask Task;
            public readonly ComfortSettings S;
            public readonly float Yaw, Area;
            public readonly List<PlanPoint> Shape;
            public readonly List<Side> Sides = new List<Side>();
            public readonly List<FootRect> Doors = new List<FootRect>(), Windows = new List<FootRect>(), Taken = new List<FootRect>();
            public readonly WalkMap Walk;
            public readonly bool Comfort;

            public Site(LayoutTask task, bool comfort)
            {
                Task = task;
                Comfort = comfort;
                ComfortSettings r = task.Rules;
                S = comfort ? r : new ComfortSettings { Passage = 0.6f, ChairPull = 0.45f, CabinetFront = 0.45f };
                if (comfort && task.Kit == RoomKind.Corridor)
                    S = new ComfortSettings { Passage = 1.2f };   // двое расходятся
                if (comfort && task.Kit == RoomKind.Bathroom)
                    S = new ComfortSettings { Passage = 0.6f, CabinetFront = 0.6f };   // здесь человек один
                float yaw;
                Shape = RoomShape.Straighten(task.Shape, out yaw);
                Yaw = yaw;
                Area = Math.Abs(RoomDimensions.SignedArea(Shape));
                float turn = RoomDimensions.SignedArea(Shape) > 0f ? 1f : -1f;
                for (int i = 0; i < Shape.Count; i++)
                {
                    PlanPoint a = Shape[i], b = Shape[(i + 1) % Shape.Count];
                    float l = PlanGeometry.Dist(a.X, a.Z, b.X, b.Z);
                    if (l < 0.3f) continue;
                    var side = new Side { A = a, B = b, Length = l, Tx = (b.X - a.X) / l, Tz = (b.Z - a.Z) / l };
                    side.Nx = -side.Tz * turn;
                    side.Nz = side.Tx * turn;
                    if (!PlanGeometry.Contains(Shape, (a.X + b.X) / 2f + side.Nx * 0.05f, (a.Z + b.Z) / 2f + side.Nz * 0.05f)) { side.Nx = -side.Nx; side.Nz = -side.Nz; }
                    side.Yaw = (float)(Math.Atan2(side.Nx, side.Nz) * 180.0 / Math.PI);
                    Sides.Add(side);
                }
                DoorSpot door = null;
                if (task.Door != null)
                {
                    door = new DoorSpot { Center = Turn(task.Door.Center), Clear = task.Door.Clear.ConvertAll(Turn) };
                    Doors.Add(FootRect.FromCorners(door.Clear));
                    Walk = new WalkMap(Shape, door, S.Grid);
                }
                foreach (List<PlanPoint> z in task.Limits.KeepClear) Doors.Add(FootRect.FromCorners(z.ConvertAll(Turn)));
                foreach (WindowSpot w in task.Windows) Windows.Add(FootRect.FromCorners(w.Clear.ConvertAll(Turn)));
                foreach (FloorItem item in task.Limits.Obstacles)
                {
                    FloorItem o = item;
                    PlanPoint p = Turn(new PlanPoint(o.X, o.Z));
                    o.X = p.X; o.Z = p.Z; o.Yaw += Yaw;
                    Taken.Add(FootRect.Of(o));
                }
            }

            private PlanPoint Turn(PlanPoint p) { return RoomAlignment.Rotate(p, Yaw); }

            public FloorItem Item(string kind, PlanPoint at, float yaw)
            {
                CatalogItem c = Task.Catalog.GetItem(kind);
                return new FloorItem
                {
                    Kind = kind, X = at.X, Z = at.Z, Yaw = yaw, Width = c.Size.X, Depth = c.Size.Z, Height = c.Size.Y,
                    Flat = c.Size.Y < 0.05f, Opens = c.CategoryId == "storage"
                };
            }

            public bool Has(string kind) { return Task.Catalog.GetItem(kind) != null; }
        }

        /// <summary>Предмет, который ставится: что перед ним или за ним должно быть свободно и куда нужно дойти.</summary>
        private sealed class Part
        {
            public FloorItem Item;
            public FootRect? Clear;     // здесь ничего не стоит
            public bool MustReach;      // и сюда можно дойти
            public FootRect[] Around = new FootRect[0];   // ещё места, где свободно и куда можно дойти: бока кровати
        }

        private sealed class Plan
        {
            private readonly Site _site;
            public readonly List<FloorItem> Items = new List<FloorItem>();
            public readonly List<WallThing> OnWall = new List<WallThing>();
            private readonly List<FootRect> _solid = new List<FootRect>();
            private readonly List<string> _groups = new List<string>();
            private readonly List<KeyValuePair<string, FootRect>> _clear = new List<KeyValuePair<string, FootRect>>(), _reach = new List<KeyValuePair<string, FootRect>>();
            public readonly List<FootRect> KeepOpen = new List<FootRect>();   // сюда всегда можно дойти: концы коридора, другие двери
            public float Score;
            private static int _next;

            public Plan(Site site) { _site = site; }

            public Plan Copy()
            {
                var p = new Plan(_site) { Score = Score };
                p.Items.AddRange(Items); p.OnWall.AddRange(OnWall); p._solid.AddRange(_solid); p._groups.AddRange(_groups);
                p._clear.AddRange(_clear); p._reach.AddRange(_reach); p.KeepOpen.AddRange(KeepOpen);
                return p;
            }

            public int Count(string kind) { return Items.FindAll(i => i.Kind == kind).Count; }

            public string Look()
            {
                var all = new List<string>();
                foreach (FloorItem i in Items) all.Add(i.Kind + Math.Round(i.X / 0.4f) + "," + Math.Round(i.Z / 0.4f));
                all.Sort(string.CompareOrdinal);
                return string.Join(";", all);
            }

            /// <summary>Ставит предметы одной группой: все или ни одного.</summary>
            public bool Add(bool checkWay, params Part[] parts)
            {
                for (int i = 0; i < parts.Length; i++) if (!Fits(parts[i], parts)) return false;
                string group = "k" + System.Threading.Interlocked.Increment(ref _next);
                int items = Items.Count, clear = _clear.Count, reach = _reach.Count, solid = _solid.Count;
                for (int i = 0; i < parts.Length; i++)
                {
                    FloorItem f = parts[i].Item;
                    f.Id = i == 0 ? group : group + "_" + i;
                    f.Group = parts.Length > 1 ? group : null;
                    Items.Add(f);
                    if (!f.Flat) { _solid.Add(FootRect.Of(f)); _groups.Add(group); }
                    foreach (FootRect z in parts[i].Around)
                    {
                        _clear.Add(new KeyValuePair<string, FootRect>(group, z));
                        _reach.Add(new KeyValuePair<string, FootRect>(group, z));
                    }
                    if (!parts[i].Clear.HasValue) continue;
                    _clear.Add(new KeyValuePair<string, FootRect>(group, parts[i].Clear.Value));
                    if (parts[i].MustReach) _reach.Add(new KeyValuePair<string, FootRect>(group, parts[i].Clear.Value));
                }
                if (!checkWay || WayIsOpen()) return true;
                Items.RemoveRange(items, Items.Count - items);
                _clear.RemoveRange(clear, _clear.Count - clear);
                _reach.RemoveRange(reach, _reach.Count - reach);
                _solid.RemoveRange(solid, _solid.Count - solid);
                _groups.RemoveRange(solid, _groups.Count - solid);
                return false;
            }

            private bool Fits(Part part, Part[] own)
            {
                const float touch = 0.005f;
                FootRect r = FootRect.Of(part.Item);
                if (!r.Inside(_site.Shape)) return false;
                if (part.Item.Flat) return true;
                if (_site.Doors.Exists(d => d.Overlaps(r, touch)) || _site.Taken.Exists(t => t.Overlaps(r, touch)) || _solid.Exists(s => s.Overlaps(r, 0f))) return false;
                if (_clear.Exists(c => c.Value.Overlaps(r, touch))) return false;
                if (part.Item.Height > _site.S.BlocksWindow && _site.Windows.Exists(w => w.Overlaps(r, touch))) return false;
                // Высокий шкаф не закрывает доску или экран на стене.
                foreach (WallThing w in OnWall)
                {
                    CatalogItem hung = _site.Task.Catalog.GetItem(w.Kind);
                    if (part.Item.Height > w.Y - hung.Size.Y / 2f
                        && FootRect.Of(new FloorItem { X = w.At.X, Z = w.At.Z, Yaw = w.Yaw, Width = hung.Size.X, Depth = 0.15f }).Overlaps(r, touch)) return false;
                }
                foreach (FootRect a in part.Around)
                {
                    if (!a.Inside(_site.Shape) || _site.Taken.Exists(t => t.Overlaps(a, touch)) || _solid.Exists(s => s.Overlaps(a, touch))) return false;
                    foreach (Part o in own) if (o != part && !o.Item.Flat && FootRect.Of(o.Item).Overlaps(a, touch)) return false;
                }
                if (!part.Clear.HasValue) return true;
                FootRect z = part.Clear.Value;
                if (!z.Inside(_site.Shape) || _site.Taken.Exists(t => t.Overlaps(z, touch)) || _solid.Exists(s => s.Overlaps(z, touch))) return false;
                if (part.Item.Seat && (_site.Doors.Exists(d => d.Overlaps(z, touch)) || _clear.Exists(c => c.Value.Overlaps(z, touch)))) return false;
                foreach (Part o in own) if (o != part && !o.Item.Flat && FootRect.Of(o.Item).Overlaps(z, touch)) return false;
                return true;
            }

            public bool WayIsOpen()
            {
                if (_site.Walk == null) return true;
                StartWalk();
                float near = _site.S.Passage / 2f;
                return _reach.TrueForAll(z => _site.Walk.Reached(z.Value, near)) && KeepOpen.TrueForAll(z => _site.Walk.Reached(z, near));
            }

            private void StartWalk()
            {
                var all = new List<FootRect>(_solid);
                all.AddRange(_site.Taken);
                _site.Walk.Walk(all, _site.S.Passage);
            }

            /// <summary>Убирает группы, до которых не дойти.</summary>
            public void DropLost()
            {
                if (_site.Walk == null) return;
                for (int guard = 0; guard < 40; guard++)
                {
                    StartWalk();
                    KeyValuePair<string, FootRect> lost = _reach.Find(z => !_site.Walk.Reached(z.Value, _site.S.Passage / 2f));
                    if (lost.Key == null) return;
                    Remove(lost.Key);
                }
            }

            private void Remove(string group)
            {
                Items.RemoveAll(i => i.Id == group || i.Group == group);
                _clear.RemoveAll(c => c.Key == group);
                _reach.RemoveAll(c => c.Key == group);
                for (int i = _solid.Count - 1; i >= 0; i--) if (_groups[i] == group) { _solid.RemoveAt(i); _groups.RemoveAt(i); }
            }

            public bool Reaches(FootRect z) { return _site.Walk == null || _site.Walk.Reached(z, _site.S.Passage / 2f); }

            /// <summary>Ставит предмет спинкой к стене: сначала в углы и рядом с другими у той же стены. from - с какой стены начинать.</summary>
            public bool AlongWalls(string kind, int from, float apart = 0f)
            {
                if (!_site.Has(kind)) return false;
                FloorItem probe = _site.Item(kind, new PlanPoint(0f, 0f), 0f);
                var spots = new List<KeyValuePair<float, Part>>();
                for (int w = 0; w < _site.Sides.Count; w++)
                {
                    Side side = _site.Sides[(w + from) % _site.Sides.Count];
                    float lo = probe.Width / 2f + _site.S.WallGap, hi = side.Length - lo;
                    for (float a = lo; a <= hi + 0.001f; a += 0.1f)
                    {
                        Part part = AtWall(_site, kind, side, Math.Min(a, hi));
                        if (apart > 0f && Items.Exists(i => i.Kind == kind && PlanGeometry.Dist(i.X, i.Z, part.Item.X, part.Item.Z) < apart)) continue;
                        if (!Fits(part, new[] { part })) continue;
                        float corner = Math.Min(a - lo, hi - a);
                        FootRect r = FootRect.Of(part.Item);
                        float beside = float.MaxValue;
                        foreach (FootRect s in _solid) beside = Math.Min(beside, Math.Max(0f, PlanGeometry.Dist(s.X, s.Z, r.X, r.Z) - s.HalfX - r.HalfX));
                        spots.Add(new KeyValuePair<float, Part>(Math.Min(corner, apart > 0f ? corner : beside) + w * 0.35f, part));
                    }
                }
                spots.Sort((a, b) => a.Key.CompareTo(b.Key));
                for (int i = 0, tried = 0; i < spots.Count && tried < 12; i += i < 4 ? 1 : 3, tried++) if (Add(true, spots[i].Value)) return true;
                return false;
            }
        }

        /// <summary>Вещь на стене (доска, картина): центр её задней стороны и поворот, в выпрямленной комнате.</summary>
        internal struct WallThing { public string Kind; public PlanPoint At; public float Y, Yaw; }

        private static Part AtWall(Site site, string kind, Side side, float along)
        {
            FloorItem f = site.Item(kind, new PlanPoint(0f, 0f), side.Yaw);
            PlanPoint p = side.At(along, f.Depth / 2f + site.S.WallGap);
            f.X = p.X; f.Z = p.Z;
            var part = new Part { Item = f };
            if (f.Opens) { part.Clear = ComfortCheck.FrontZone(f, site.S); part.MustReach = true; }
            else if (Fixtures.Contains(kind)) { part.Clear = Front(f, side, site.Comfort ? 0.6f : 0.45f); part.MustReach = true; }
            return part;
        }

        // Полоса длиной width у стены: нет ли на ней окна, двери или колонны.
        private static bool WallIsFree(Site site, Side side, float along, float width)
        {
            FootRect strip = FootRect.Of(new FloorItem { X = side.At(along, 0.06f).X, Z = side.At(along, 0.06f).Z, Yaw = side.Yaw, Width = width, Depth = 0.1f });
            return !site.Doors.Exists(d => d.Overlaps(strip, 0.01f)) && !site.Windows.Exists(w => w.Overlaps(strip, 0.01f)) && !site.Taken.Exists(t => t.Overlaps(strip, 0.01f));
        }

        private static float TurnTo(float dx, float dz) { return (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI); }

        // =====================================================================
        // Класс
        // =====================================================================

        private const float BoardWidth = 2f, DeskGap = 0.02f, Tuck = 0.2f;

        private static void Classes(Site site, List<Plan> found)
        {
            foreach (Side front in site.Sides)
            {
                if (front.Length < BoardWidth + 0.4f) continue;
                float board = -1f;
                for (float off = 0f; off <= front.Length / 2f - BoardWidth / 2f - 0.1f && board < 0f; off += 0.25f)
                    foreach (float sign in new[] { 1f, -1f })
                        if (board < 0f && WallIsFree(site, front, front.Length / 2f + sign * off, BoardWidth)) board = front.Length / 2f + sign * off;
                if (board < 0f) continue;
                foreach (float first in site.Comfort ? new[] { 2.3f, 2.8f } : new[] { 1.9f, 2.2f })
                    foreach (bool teacher in new[] { true, false })
                    {
                        Plan plan = ClassFacing(site, front, board, first, teacher);
                        if (plan != null) found.Add(plan);
                    }
            }
        }

        private static Plan ClassFacing(Site site, Side front, float board, float first, bool withTeacher)
        {
            var plan = new Plan(site);
            plan.OnWall.Add(new WallThing { Kind = "board_wall_01", At = front.At(board, 0.005f), Y = 1.5f, Yaw = front.Yaw });
            CatalogItem desk = site.Task.Catalog.GetItem("table_lecture_01"), chair = site.Task.Catalog.GetItem("chair_wood_01");
            bool teacher = false;
            if (withTeacher)
                foreach (float side in new[] { board + BoardWidth / 2f + 0.3f, board - BoardWidth / 2f - 0.3f, board })
                {
                    // Учитель сидит спиной к доске: кресло между стеной и столом.
                    FloorItem table = site.Item("table_desk_01", front.At(side, site.S.ChairPull + 0.05f + 0.64f + 0.41f), front.Yaw);
                    FloorItem seat = site.Item("chair_office_01", front.At(side, site.S.ChairPull + 0.05f + 0.33f), front.Yaw + 180f);
                    if (first < site.S.ChairPull + 0.05f + 0.64f + 0.81f + site.S.Passage - 0.3f) break;   // вплотную к первой парте не ставим
                    if (!AddPlace(plan, site, table, seat)) continue;
                    teacher = true;
                    break;
                }
            if (withTeacher && !teacher) return null;

            float lo, hi, deep;
            Extent(site, front, out lo, out hi, out deep);
            float seatOff = desk.Size.Z / 2f + chair.Size.Z / 2f - Tuck;
            float pitch = desk.Size.Z / 2f + seatOff + chair.Size.Z / 2f + site.S.ChairPull;
            List<float> columns = Columns(hi - lo, desk.Size.X, site.S.Passage + 0.06f);
            PlanPoint eye = front.At(board, 0.3f);
            for (float d = first; d + seatOff + chair.Size.Z / 2f + site.S.ChairPull <= deep + 0.001f; d += pitch)
                foreach (float c in columns)
                {
                    PlanPoint at = front.At(lo + c, d);
                    if (!Sees(site.Shape, at, eye)) continue;
                    FloorItem table = site.Item("table_lecture_01", at, front.Yaw + 180f);
                    // У деревянного стула сиденье смотрит по +Z: к доске.
                    FloorItem seat = site.Item("chair_wood_01", front.At(lo + c, d + seatOff), front.Yaw + 180f);
                    AddPlace(plan, site, table, seat);
                }
            plan.DropLost();
            int seats = plan.Count("table_lecture_01");
            if (seats == 0) return null;
            if (plan.AlongWalls("bookcase_01", 1) && site.Area > 35f) plan.AlongWalls("bookcase_01", 1);
            if (plan.AlongWalls("plant_floor_01", 2, 2f) && site.Area > 35f) plan.AlongWalls("plant_floor_01", 2, 2f);
            plan.Score = seats + (teacher ? 1.6f : 0f) + plan.Items.Count * 0.02f - first * 0.3f;
            return plan;
        }

        private static bool AddPlace(Plan plan, Site site, FloorItem table, FloorItem seat)
        {
            seat.Seat = true;
            return plan.Add(false, new Part { Item = table }, new Part { Item = seat, Clear = ComfortCheck.ChairZone(seat, table, site.S), MustReach = true });
        }

        // Насколько комната тянется вдоль стены и вглубь от неё.
        private static void Extent(Site site, Side front, out float lo, out float hi, out float deep)
        {
            lo = float.MaxValue; hi = float.MinValue; deep = 0f;
            foreach (PlanPoint p in site.Shape)
            {
                float along = (p.X - front.A.X) * front.Tx + (p.Z - front.A.Z) * front.Tz, off = (p.X - front.A.X) * front.Nx + (p.Z - front.A.Z) * front.Nz;
                lo = Math.Min(lo, along); hi = Math.Max(hi, along); deep = Math.Max(deep, off);
            }
        }

        // Где стоят колонны парт: посередине парами, у стены можно по одной. У каждого места проход хотя бы с одной стороны.
        private static List<float> Columns(float width, float desk, float aisle)
        {
            const float wall = 0.05f;
            var best = new List<float>();
            for (int ends = 0; ends < 3; ends++)   // сколько крайних колонн стоит вплотную к стене
                for (int pairs = 8; pairs >= 0; pairs--)
                {
                    float pair = 2f * desk + DeskGap, used = ends * (desk + wall) + pairs * pair;
                    int aisles = ends + pairs == 0 ? 0 : pairs + 1 - (pairs == 0 && ends == 1 ? 0 : 0);
                    float spare = width - used - aisles * aisle;
                    if (spare < -0.001f || ends * 1 + pairs * 2 <= best.Count) continue;
                    float way = aisles > 0 ? (width - used) / aisles : 0f;
                    if (way > aisle * 1.6f && pairs + ends > 1) way = aisle * 1.6f;
                    var now = new List<float>();
                    float middle = pairs * pair + Math.Max(0, pairs - 1) * way, x = ends == 1 ? desk + wall + way : (width - middle) / 2f;
                    if (ends > 0) now.Add(wall + desk / 2f);
                    if (ends > 1) now.Add(width - wall - desk / 2f);
                    for (int i = 0; i < pairs; i++, x += pair + way) { now.Add(x + desk / 2f); now.Add(x + desk * 1.5f + DeskGap); }
                    best = now;
                }
            return best;
        }

        private static bool Sees(List<PlanPoint> room, PlanPoint from, PlanPoint to)
        {
            for (int i = 0; i <= 20; i++)
            {
                float t = i / 20f;
                if (!PlanGeometry.Contains(room, from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t)) return false;
            }
            return true;
        }

        // =====================================================================
        // Гостиная
        // =====================================================================

        private static void Livings(Site site, List<Plan> found)
        {
            CatalogItem tv = site.Task.Catalog.GetItem("tv_stand_01"), sofa = site.Task.Catalog.GetItem("sofa_3seat_01");
            var starts = new List<Plan>();
            foreach (Side wall in site.Sides)
            {
                float half = tv.Size.X / 2f + 0.05f;
                float lo, hi, deep;
                Extent(site, wall, out lo, out hi, out deep);
                for (float a = half; a <= wall.Length - half + 0.001f; a += 0.2f)
                {
                    float tvFront = 0.05f + tv.Size.Z;
                    float flush = deep - 0.05f - sofa.Size.Z - tvFront;   // диван у стены напротив
                    foreach (float distance in new[] { flush, 2.6f, 2.2f, 1.9f, 3f })
                    {
                        if (distance < 1.8f || distance > 4f) continue;
                        bool atWall = Math.Abs(distance - flush) < 0.01f;
                        if (!atWall && flush - distance < site.S.Passage) continue;   // за диваном либо стена, либо проход
                        Plan plan = Corner(site, wall, a, tvFront, distance, sofa);
                        if (plan == null) continue;
                        plan.Score = 10f - Math.Abs(distance - 2.6f) * 1.2f - Math.Abs(a - wall.Length / 2f) * 0.5f + (atWall ? 0.5f : 0f) + plan.Count("armchair_01") * 0.8f;
                        starts.Add(plan);
                    }
                }
            }
            starts.Sort((a, b) => b.Score.CompareTo(a.Score));
            // Похожие начала (сдвиг на 20 см) не нужны: берём лучшее у каждой стены и ещё немного.
            var used = new List<FloorItem>();
            foreach (Plan plan in starts)
            {
                if (found.Count >= 8) break;
                FloorItem t = plan.Items[0];
                if (used.Exists(u => Math.Abs(Math.Cos((u.Yaw - t.Yaw) * Math.PI / 180.0) - 1.0) < 0.1 && PlanGeometry.Dist(u.X, u.Z, t.X, t.Z) < 1.1f)) continue;
                used.Add(t);
                Dining(site, plan, new PlanPoint(plan.Items[1].X, plan.Items[1].Z), 99f);
                foreach (string kind in site.Comfort ? new[] { "bookcase_01", "plant_floor_01", "cabinet_low_01", "bookcase_01" }
                    : new[] { "bookcase_01", "plant_floor_01", "cabinet_low_01", "bookcase_01", "wardrobe_01", "bookcase_01", "plant_floor_01", "cabinet_low_01", "armchair_01" })
                    if (plan.AlongWalls(kind, 0, kind == "plant_floor_01" ? 2f : 0f)) plan.Score += site.Comfort ? 0.3f : 1f;
                found.Add(plan);
            }
        }

        // Телевизор, диван напротив, столик, ковёр, кресла по бокам, торшер.
        private static Plan Corner(Site site, Side wall, float a, float tvFront, float distance, CatalogItem sofa)
        {
            var plan = new Plan(site);
            FloorItem tv = site.Item("tv_stand_01", wall.At(a, 0.05f + (tvFront - 0.05f) / 2f), wall.Yaw);
            if (!plan.Add(false, new Part { Item = tv })) return null;
            float front = tvFront + distance;
            FloorItem seat = site.Item("sofa_3seat_01", wall.At(a, front + sofa.Size.Z / 2f), wall.Yaw + 180f);
            FootRect legs = FootRect.Of(new FloorItem { X = wall.At(a, front - 0.18f).X, Z = wall.At(a, front - 0.18f).Z, Yaw = wall.Yaw, Width = sofa.Size.X, Depth = 0.34f });
            if (!plan.Add(false, new Part { Item = seat, Clear = legs, MustReach = true })) return null;
            float tableAt = front - 0.38f - 0.3f;
            plan.Add(false, new Part { Item = site.Item("table_coffee_01", wall.At(a, tableAt), wall.Yaw) });
            plan.Add(false, new Part { Item = site.Item("rug_01", wall.At(a, tableAt), wall.Yaw) });
            if (!plan.WayIsOpen()) return null;
            foreach (float side in new[] { 1f, -1f })
            {
                // Кресло боком к телевизору, лицом к столику.
                PlanPoint at = wall.At(a + side * (0.5f + 0.4f + 0.43f), tableAt - 0.15f);
                FloorItem chair = site.Item("armchair_01", at, TurnTo(-side * wall.Tx, -side * wall.Tz));
                plan.Add(true, new Part { Item = chair });
            }
            foreach (float side in new[] { 1f, -1f })
                if (plan.Add(true, new Part { Item = site.Item("lamp_floor_01", wall.At(a + side * (sofa.Size.X / 2f + 0.25f), front + sofa.Size.Z - 0.25f), 0f) })) break;
            return plan;
        }

        // Обеденный стол и четыре стула там, где для них есть место: лучше подальше от дивана.
        // Обеденный стол на расстоянии near от точки from. Не помещается на четверых - ставим к стене на двоих.
        private static void Dining(Site site, Plan plan, PlanPoint from, float near)
        {
            CatalogItem table = site.Task.Catalog.GetItem("table_dining_01"), chair = site.Task.Catalog.GetItem("chair_wood_01");
            float x0, x1, z0, z1;
            PlanGeometry.Bounds(site.Shape, out x0, out x1, out z0, out z1);
            // Стулья с четырёх сторон, с двух напротив или с двух в углу комнаты.
            foreach (int[] seats in new[] { new[] { 0, 1, 2, 3 }, new[] { 0, 1 }, new[] { 2, 3 }, new[] { 0, 2 }, new[] { 0, 3 }, new[] { 1, 2 }, new[] { 1, 3 } })
            {
                bool four = seats.Length == 4, wallX = !four && seats[1] >= 2, wallZ = !four && seats[0] < 2;   // стол вплотную к стене по X или по Z
                float edgeX = wallX ? table.Size.X / 2f + 0.05f : 1.5f, edgeZ = wallZ ? table.Size.Z / 2f + 0.05f : 1.5f;
                var spots = new List<PlanPoint>();
                for (float x = x0 + edgeX; x <= x1 - edgeX + 0.001f; x += wallX ? Math.Max(0.1f, x1 - x0 - 2f * edgeX) : 0.25f)
                    for (float z = z0 + edgeZ; z <= z1 - edgeZ + 0.001f; z += wallZ ? Math.Max(0.1f, z1 - z0 - 2f * edgeZ) : 0.25f)
                        spots.Add(new PlanPoint(x, z));
                spots.Sort((a, b) => Math.Abs(PlanGeometry.Dist(a.X, a.Z, from.X, from.Z) - near).CompareTo(Math.Abs(PlanGeometry.Dist(b.X, b.Z, from.X, from.Z) - near)));
                foreach (PlanPoint at in spots)
                {
                    FloorItem top = site.Item("table_dining_01", at, 0f);
                    var parts = new List<Part> { new Part { Item = top } };
                    foreach (int i in seats)
                    {
                        float dx = i == 0 ? 1f : i == 1 ? -1f : 0f, dz = i == 2 ? 1f : i == 3 ? -1f : 0f;
                        float off = (dx != 0f ? table.Size.X : table.Size.Z) / 2f + chair.Size.Z / 2f - Tuck;
                        FloorItem seat = site.Item("chair_wood_01", new PlanPoint(at.X + dx * off, at.Z + dz * off), TurnTo(-dx, -dz));
                        seat.Seat = true;
                        parts.Add(new Part { Item = seat, Clear = ComfortCheck.ChairZone(seat, top, site.S), MustReach = true });
                    }
                    if (!plan.Add(true, parts.ToArray())) continue;
                    plan.Score += four ? 3f : 2f;
                    return;
                }
            }
        }

        // =====================================================================
        // Коридор
        // =====================================================================

        private static void Corridors(Site site, List<Plan> found)
        {
            // Куда и без мебели не дойти, того и не требуем: например, коридор уже 1,2 м.
            var empty = new Plan(site);
            empty.WayIsOpen();
            var open = new List<FootRect>();
            foreach (Side s in site.Sides)
                foreach (float share in new[] { 0.5f })
                {
                    PlanPoint p = s.At(s.Length * share, 0.65f);
                    var spot = new FootRect { X = p.X, Z = p.Z, HalfX = 0.05f, HalfZ = 0.05f, Cos = 1f, Sin = 0f };
                    if (s.Length < 4f && PlanGeometry.Contains(site.Shape, p.X, p.Z) && empty.Reaches(spot)) open.Add(spot);   // торцы
                }
            for (int i = 1; i < site.Doors.Count; i++) if (empty.Reaches(site.Doors[i])) open.Add(site.Doors[i]);

            float length = 0f;
            foreach (Side s in site.Sides) length += s.Length / 2f;
            int sets = Math.Max(1, (int)Math.Round(length / (site.Comfort ? 6f : 3.5f)));
            for (int from = 0; from < site.Sides.Count; from++)
                foreach (bool seats in new[] { true, false })
                {
                    var plan = new Plan(site);
                    plan.KeepOpen.AddRange(open);
                    for (int i = 0; i < sets; i++)
                    {
                        plan.AlongWalls("wardrobe_01", from + i);
                        plan.AlongWalls("cabinet_low_01", from + i, 1.5f);
                        if (seats && plan.AlongWalls("bench_01", from + i, 2f)) Above(site, plan, "coat_rack_wall_01", 1.65f);
                        else plan.AlongWalls("armchair_01", from + i, 1f);
                        plan.AlongWalls("plant_floor_01", from + i, 2f);
                        if (!site.Comfort) { plan.AlongWalls("bookcase_01", from + i); plan.AlongWalls("cabinet_low_01", from + i); }
                    }
                    Pictures(site, plan, sets * 2);
                    var kinds = new HashSet<string>();
                    foreach (FloorItem f in plan.Items) kinds.Add(f.Kind);
                    plan.Score = plan.Items.Count + kinds.Count;
                    found.Add(plan);
                }
        }

        // Картины на длинных стенах: не над шкафами и не на окнах.
        private static void Pictures(Site site, Plan plan, int count)
        {
            foreach (Side s in site.Sides)
                for (float a = 1f; a <= s.Length - 1f && plan.OnWall.Count < count; a += 2f)
                {
                    PlanPoint p = s.At(a, 0.3f);
                    if (s.Length < 3f || !WallIsFree(site, s, a, 0.9f)) continue;
                    if (plan.Items.Exists(i => i.Height > 1f && PlanGeometry.Dist(i.X, i.Z, p.X, p.Z) < 1.1f)) continue;
                    plan.OnWall.Add(new WallThing { Kind = "picture_wall_01", At = s.At(a, 0.005f), Y = 1.55f, Yaw = s.Yaw });
                }
        }
    }
}
