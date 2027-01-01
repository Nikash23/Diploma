// Расстановка мебели по комнате проекта: «Максимум» и «Удобно» в шлеме (FR-105, FR-004). Без Unity.
//
// На телефоне комнату отмечают касаниями, а в шлеме она уже есть: стены, двери и окна построены по скану или шаблону.
// Prepare собирает из проекта всё нужное (в главном потоке), Run считает (можно в фоне), Objects отдаёт готовые предметы.
// Настоящую мебель (она в проекте из скана) можно обойти или считать, что комната пустая. Колонны обходятся всегда.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Что в комнате уже занято. Координаты - как у углов комнаты.</summary>
    public sealed class RoomLimits
    {
        /// <summary>Настоящая мебель и колонны: сквозь них не пройти и на них ничего не поставить.</summary>
        public List<FloorItem> Obstacles = new List<FloorItem>();
        /// <summary>Места, где мебель не ставится, но ходить можно: перед второй и следующими дверями.</summary>
        public List<List<PlanPoint>> KeepClear = new List<List<PlanPoint>>();
    }

    public sealed class LayoutTask
    {
        /// <summary>Почему расставить нельзя. null - всё готово.</summary>
        public string Problem;
        public List<FloorItem> Items = new List<FloorItem>();
        public List<PlanPoint> Shape;
        public DoorSpot Door;           // null - в помещении нет двери, считается только «Максимум»
        public List<WindowSpot> Windows = new List<WindowSpot>();
        public RoomLimits Limits = new RoomLimits();
        public ComfortSettings Rules;
        /// <summary>Готовый набор со своими правилами. null - обычный расчёт: мебель проекта или кабинет.</summary>
        public RoomKind? Kit;
        internal ICatalogService Catalog;
        internal float StraightYaw, Lift;
        internal List<PlanPoint> Walls;
        internal Dictionary<string, PlacedObject> Source = new Dictionary<string, PlacedObject>();
    }

    public sealed class LayoutVariant
    {
        public RoomFitResult Fit;
        /// <summary>Проходы и рабочие места. null - нет двери.</summary>
        public ComfortReport Report;
        /// <summary>Доска или картины: id в Source и место. Кладутся в проект вместе с мебелью.</summary>
        internal List<PlacedObject> OnWall = new List<PlacedObject>();

        /// <summary>Сколько в расстановке предметов этого вида.</summary>
        public int CountOf(LayoutTask task, string catalogId) { return task.Items.FindAll(i => i.Kind == catalogId && Fit.Items.Contains(i.Id)).Count; }
    }

    public sealed class LayoutResult
    {
        public List<LayoutVariant> Max = new List<LayoutVariant>(), Comfort = new List<LayoutVariant>();
    }

    public static class RoomLayout
    {
        private const float FlatHeight = 0.05f;
        /// <summary>Настоящий предмет, который висит выше, стоять под ним не мешает (полка, картина).</summary>
        private const float HangsAbove = 1.4f;
        /// <summary>Мебель может заходить на стену не больше этого: стены скана не бывают идеально ровными.</summary>
        private const float IntoWall = 0.04f;

        /// <summary>
        /// target - проект с комнатой, source и sourceRoom - откуда берётся мебель (например, Google Lab).
        /// avoidReal - обходить мебель из скана, иначе комната считается пустой.
        /// </summary>
        public static LayoutTask Prepare(Project target, ICatalogService catalog, IList<PlacedObject> source, Room sourceRoom, bool avoidReal,
            ComfortSettings rules = null)
        {
            var task = new LayoutTask { Rules = rules ?? new ComfortSettings() };
            FillRoom(task, target, catalog, avoidReal);
            if (task.Problem != null) return task;
            Room room = target.Rooms[0];
            task.StraightYaw = RoomFit.StraightYaw(sourceRoom.Boundary);
            task.Lift = room.Elevation - sourceRoom.Elevation;

            foreach (PlacedObject o in source)
            {
                CatalogItem item = catalog.GetItem(o.CatalogId);
                if (item == null || item.Placement != PlacementRule.Floor || StructureRules.IsStructure(o)) continue;
                FloorItem f = ItemOf(o, item);
                f.AgainstWall = (item.AlignToWall && item.CategoryId != "tables") || item.Id == "plant_floor_01";
                f.Opens = item.CategoryId == "storage";
                task.Items.Add(f);
                task.Source[o.Id] = o;
            }
            if (task.Items.Count == 0) { task.Problem = "Нет мебели, которую можно расставить."; return task; }
            RoomFit.PairSeats(task.Items, i => Category(catalog, i) == "seating", i => Category(catalog, i) == "tables");

            return task;
        }

        // Стены, двери, окна и то, что уже стоит.
        private static void FillRoom(LayoutTask task, Project target, ICatalogService catalog, bool avoidReal)
        {
            if (target == null || target.Rooms.Count == 0) { task.Problem = "В проекте ещё нет помещения."; return; }
            Room room = target.Rooms[0];
            task.Walls = RoomDimensions.Inset(target, room, 0f);
            if (RoomShape.Problem(task.Walls) != null) task.Walls = new List<PlanPoint>(room.Boundary);
            task.Problem = RoomShape.Problem(task.Walls);
            if (task.Problem != null) return;
            task.Shape = task.Walls;
            AddOpenings(task, target, room);
            foreach (PlacedObject o in Standing(target))
            {
                CatalogItem item = catalog.GetItem(o.CatalogId);
                if (item == null || (!StructureRules.IsStructure(o) && !avoidReal)) continue;
                FloorItem f = ItemOf(o, item);
                if (!f.Flat && o.Position.Y - room.Elevation < HangsAbove) task.Limits.Obstacles.Add(f);
            }
        }

        /// <summary>Готовый набор: класс, гостиная или коридор. Мебель появляется при расчёте (Run), её количество зависит от комнаты.</summary>
        public static LayoutTask PrepareKit(Project target, ICatalogService catalog, RoomKind kind, bool avoidReal, ComfortSettings rules = null)
        {
            Room room = null;
            if (kind == RoomKind.Office)
            {
                float area = target != null && target.Rooms.Count > 0 ? Math.Abs(RoomDimensions.SignedArea(target.Rooms[0].Boundary)) : 0f;
                List<PlacedObject> office = RoomKits.Office(area, out room);
                return Prepare(target, catalog, office, room, avoidReal, rules);
            }
            var task = new LayoutTask { Rules = rules ?? new ComfortSettings(), Kit = kind, Catalog = catalog };
            FillRoom(task, target, catalog, avoidReal);
            if (task.Problem == null) task.Lift = target.Rooms[0].Elevation;
            return task;
        }

        // Расстановка набора в выпрямленной комнате становится обычным вариантом: turn возвращает её на место.
        internal static LayoutVariant FromKit(LayoutTask task, List<FloorItem> items, List<RoomKits.WallThing> onWall, float turn)
        {
            var fit = new RoomFitResult { Yaw = turn };
            foreach (FloorItem f in items)
            {
                task.Items.Add(f);
                bool lamp = task.Catalog.GetItem(f.Kind).CategoryId == LightingRules.Category;
                task.Source[f.Id] = new PlacedObject { Id = f.Id, CatalogId = f.Kind, Layer = lamp ? LayerIds.Lighting : LayerIds.Furniture };
                fit.Items.Add(f.Id);
                fit.Score += f.Width * f.Depth;
            }
            var list = new List<LayoutVariant>();
            Add(list, task, fit);
            if (list.Count == 0) return null;
            foreach (RoomKits.WallThing w in onWall)
            {
                PlanPoint p = RoomAlignment.Rotate(w.At, turn);
                list[0].OnWall.Add(new PlacedObject
                {
                    CatalogId = w.Kind, Position = new Vec3(p.X, w.Y + task.Lift, p.Z), Rotation = new Vec3(0f, Turn(w.Yaw + turn), 0f)
                });
            }
            return list[0];
        }

        /// <summary>SourceId у того, что на стену повесил готовый набор.</summary>
        public const string KitMark = "kit";

        /// <summary>Что висит на стенах и потолке открытого варианта: расстановка мебели это не трогает.</summary>
        /// next - что сейчас поставят: старую доску или картины заменит новая, вторые поверх не вешаем.
        public static List<string> Hanging(Project p, ICatalogService catalog, LayoutVariant next = null)
        {
            var ids = new List<string>();
            foreach (PlacedObject o in p.Objects)
            {
                CatalogItem item = catalog.GetItem(o.CatalogId);
                if (o.SourceId == KitMark) continue;   // картина от прошлого набора
                if (item != null && item.Placement != PlacementRule.Floor && !StructureRules.IsStructure(o)
                    && (next == null || !next.OnWall.Exists(w => w.CatalogId == o.CatalogId))) ids.Add(o.Id);
            }
            return ids;
        }

        /// <summary>В проекте есть мебель, найденная сканом: есть что обходить.</summary>
        public static bool HasRealFurniture(Project p)
        {
            foreach (PlacedObject o in Standing(p)) if (!StructureRules.IsStructure(o)) return true;
            return false;
        }

        // Колонны и мебель из скана. Мебель ищем и среди спрятанной: в открытом варианте комнату могли считать пустой.
        private static IEnumerable<PlacedObject> Standing(Project p)
        {
            foreach (PlacedObject o in p.Objects) if (StructureRules.IsStructure(o) || ScanRoomBuilder.IsFromScan(o)) yield return o;
            foreach (PlacedObject o in p.InactiveObjects) if (ScanRoomBuilder.IsFromScan(o)) yield return o;
        }

        private static string Category(ICatalogService catalog, FloorItem i) { return catalog.GetItem(i.Kind).CategoryId; }

        private static FloorItem ItemOf(PlacedObject o, CatalogItem item)
        {
            float height = Math.Abs(item.Size.Y * o.Scale.Y);
            return new FloorItem
            {
                Id = o.Id, Kind = o.CatalogId, X = o.Position.X, Z = o.Position.Z, Yaw = o.Rotation.Y,
                Width = Math.Abs(item.Size.X * o.Scale.X), Depth = Math.Abs(item.Size.Z * o.Scale.Z), Height = height, Flat = height < FlatHeight
            };
        }

        private static void AddOpenings(LayoutTask task, Project target, Room room)
        {
            float widest = 0f;
            foreach (Wall w in target.Walls)
            {
                if (w.RoomId != room.Id) continue;
                float length = Math.Max(0.001f, PlanGeometry.Dist(w.A.X, w.A.Z, w.B.X, w.B.Z)), dx = (w.B.X - w.A.X) / length, dz = (w.B.Z - w.A.Z) / length;
                foreach (Opening o in target.Openings)
                {
                    if (o.WallId != w.Id) continue;
                    var from = new PlanPoint(w.A.X + dx * o.Offset, w.A.Z + dz * o.Offset);
                    var to = new PlanPoint(from.X + dx * o.Width, from.Z + dz * o.Width);
                    if (o.Type != OpeningType.Door)
                    {
                        WindowSpot window = WindowSpot.Find(task.Shape, from, to, task.Rules);
                        if (window != null) task.Windows.Add(window);
                        continue;
                    }
                    DoorSpot door = DoorSpot.Find(task.Shape, new PlanPoint((from.X + to.X) / 2f, (from.Z + to.Z) / 2f), task.Rules);
                    if (door == null) continue;
                    // Вход - самая широкая дверь, от неё считаются проходы. Место перед остальными просто остаётся свободным.
                    if (o.Width > widest)
                    {
                        if (task.Door != null) task.Limits.KeepClear.Add(task.Door.Clear);
                        task.Door = door;
                        widest = o.Width;
                    }
                    else task.Limits.KeepClear.Add(door.Clear);
                }
            }
        }

        /// <summary>Считает нужные режимы. Долго (до нескольких секунд): вызывать не в главном потоке.</summary>
        public static LayoutResult Run(LayoutTask task, bool max = true, bool comfort = true)
        {
            var result = new LayoutResult();
            if (task.Problem != null) return result;
            if (task.Kit.HasValue)
            {
                if (max) result.Max = RoomKits.Find(task, false);
                if (comfort && task.Door != null) result.Comfort = RoomKits.Find(task, true);
                // Теснее - не всегда больше: тогда «Максимумом» становится «Удобно».
                if (max && task.Door != null && !comfort)
                    foreach (LayoutVariant v in RoomKits.Find(task, true))
                        if (result.Max.Count == 0 || v.Fit.Items.Count > result.Max[0].Fit.Items.Count) result.Max.Insert(0, v);
                return result;
            }
            var clear = new List<List<PlanPoint>>(task.Limits.KeepClear);
            if (task.Door != null) clear.Add(task.Door.Clear);
            foreach (FloorItem o in task.Limits.Obstacles)
            {
                FootRect r = FootRect.Of(o);
                clear.Add(new List<PlanPoint> { r.Corner(-1f, -1f), r.Corner(1f, -1f), r.Corner(1f, 1f), r.Corner(-1f, 1f) });
            }
            if (max) foreach (RoomFitResult fit in RoomFit.Find(task.Items, task.StraightYaw, task.Shape, clear, task.Windows, task.Rules.BlocksWindow)) Add(result.Max, task, fit);
            if (task.Door == null) return result;
            foreach (ComfortResult r in ComfortFit.Find(task.Items, task.StraightYaw, task.Shape, task.Door, task.Rules, task.Windows, task.Limits))
                Add(result.Comfort, task, r.Fit);
            // «Максимум» ставит мебель целыми кусками, поэтому «Удобно» иногда вмещает больше. Тогда это и есть максимум.
            if (max)
                foreach (LayoutVariant v in result.Comfort)
                    if (result.Max.Count == 0 || v.Fit.Items.Count > result.Max[0].Fit.Items.Count) result.Max.Insert(0, v);
            if (!comfort) result.Comfort.Clear();
            return result;
        }

        private static void Add(List<LayoutVariant> list, LayoutTask task, RoomFitResult fit)
        {
            // Расчёт выпрямляет стены. Если настоящая стена косая, предмет у неё мог зайти в стену: такой убираем, со стулом вместе.
            List<FloorItem> placed = ComfortCheck.InRoom(task.Items, fit);
            foreach (FloorItem o in placed)
            {
                if (Inside(FootRect.Of(o), task.Walls)) continue;
                foreach (FloorItem other in placed) if (other.Id == o.Id || (o.Group != null && other.Group == o.Group)) fit.Items.Remove(other.Id);
            }
            if (fit.Items.Count == 0) return;
            list.Add(new LayoutVariant
            {
                Fit = fit,
                Report = task.Door == null ? null
                    : ComfortCheck.Check(task.Shape, task.Door, ComfortCheck.InRoom(task.Items, fit), task.Rules, task.Windows, task.Limits)
            });
        }

        private static bool Inside(FootRect r, List<PlanPoint> room)
        {
            foreach (float x in new[] { -1f, 0f, 1f })
                foreach (float z in new[] { -1f, 0f, 1f })
                {
                    PlanPoint p = r.Corner(x, z);
                    if (PlanGeometry.Contains(room, p.X, p.Z)) continue;
                    float near = float.MaxValue, along;
                    for (int i = 0; i < room.Count; i++) near = Math.Min(near, PlanGeometry.DistanceToSegment(p, room[i], room[(i + 1) % room.Count], out along));
                    if (near > IntoWall) return false;
                }
            return true;
        }

        /// <summary>Предметы варианта, готовые встать в проект: с новыми id, на своих местах.</summary>
        public static List<PlacedObject> Objects(LayoutTask task, LayoutVariant variant)
        {
            List<MaterialOverride> colors;
            return Objects(task, variant, null, out colors);
        }

        /// <summary>То же вместе с материалами мебели: source - материалы проекта, из которого она взята.</summary>
        public static List<PlacedObject> Objects(LayoutTask task, LayoutVariant variant, IList<MaterialOverride> source, out List<MaterialOverride> colors)
        {
            colors = new List<MaterialOverride>();
            var result = new List<PlacedObject>();
            foreach (PlacedObject o in variant.OnWall)
                result.Add(new PlacedObject { Id = IdGenerator.New("obj"), CatalogId = o.CatalogId, Position = o.Position, Rotation = o.Rotation, SourceId = KitMark });
            foreach (FloorItem f in ComfortCheck.InRoom(task.Items, variant.Fit))
            {
                PlacedObject o = task.Source[f.Id];
                result.Add(new PlacedObject
                {
                    Id = IdGenerator.New("obj"), CatalogId = o.CatalogId, Layer = o.Layer, State = ElementState.Proposed, Scale = o.Scale,
                    Position = new Vec3(f.X, o.Position.Y + task.Lift, f.Z), Rotation = new Vec3(o.Rotation.X, Turn(f.Yaw), o.Rotation.Z)
                });
                if (source == null) continue;
                foreach (MaterialOverride m in source)
                    if (m.TargetId == o.Id) colors.Add(new MaterialOverride { TargetId = result[result.Count - 1].Id, Slot = m.Slot, MaterialId = m.MaterialId });
            }
            return result;
        }

        private static float Turn(float yaw) { yaw %= 360f; return yaw < 0f ? yaw + 360f : yaw; }
    }
}
