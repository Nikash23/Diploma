// Помещение проекта по снимку пространства (B-03, FR-007, FR-211). Не зависит от Unity.
//
// Снимок (SpaceSnapshot) пишет A после сканирования MRUK: контур пола, высота, плоскости стен, дверей и окон.
// Отсюда строятся Room, Wall и Opening проекта - так же, как у помещения по шаблону, только размеры реальные.
//
// Как строится:
//  1. Контур пола из снимка чистится: убираются повторы, очень короткие рёбра (шум скана, меньше MinEdge) и почти
//     прямые изломы (меньше StraightenDegrees). Настоящие выступы и ниши (рёбра от MinEdge) остаются.
//     Если контура нет, берётся прямоугольник плоскости пола.
//  2. Скан видит внутреннюю поверхность стен, а у нас контур помещения - это оси стен (как у шаблонов:
//     «по осям 8 м, от стены до стены 7,8 м»). Поэтому контур сдвигается наружу на половину толщины стены,
//     и внутренняя поверхность наших стен совпадает с реальной.
//  3. Стены - по рёбрам сдвинутого контура. Высота - из снимка (RoomHeight, иначе по потолку, иначе 2,7 м).
//  4. Двери и окна - из плоскостей снимка: каждый проём ставится на ближайшую стену (не дальше MaxOpeningDistance
//     от её оси). Проём, который не помещается или перекрывает соседний, пропускается с объяснением.
//  5. Всё построенное - «существующее» (ElementState.Existing): это то, что уже есть в комнате.
// Предметы снимка (столы, диваны) в проект не переносятся: это реальная мебель, её видно в MR и в сравнении (A-11).

using System;
using System.Collections.Generic;
using System.Globalization;

namespace XrInterior.ProjectData
{
    public sealed class ScanBuildOptions
    {
        public float WallThickness { get; set; } = 0.2f;
        /// <summary>Рёбра контура короче этого считаются шумом скана, м.</summary>
        public float MinEdge { get; set; } = 0.15f;
        /// <summary>Излом контура меньше этого угла выпрямляется, градусы.</summary>
        public float StraightenDegrees { get; set; } = 10f;
        /// <summary>Проём ставится на стену, ось которой не дальше этого расстояния от плоскости проёма, м.</summary>
        public float MaxOpeningDistance { get; set; } = 0.45f;
        /// <summary>Высота, если в снимке её нет, м.</summary>
        public float DefaultHeight { get; set; } = 2.7f;
        public int Floor { get; set; } = 1;
        public string RoomName { get; set; } = "Помещение по скану";
        public ElementState State { get; set; } = ElementState.Existing;
        /// <summary>
        /// Каталог для мебели из скана (столы, диваны, шкафы и т. п. из MRUK). null - мебель не добавляется,
        /// строятся только помещение, стены и проёмы.
        /// </summary>
        public ICatalogService Catalog { get; set; }
        /// <summary>Объёмы скана меньше этого по любой стороне считаются шумом, м.</summary>
        public float MinVolumeSize { get; set; } = 0.05f;
    }

    /// <summary>Что получилось построить по снимку (ещё не добавлено в проект).</summary>
    public sealed class ScanBuildResult
    {
        public Room Room { get; set; }
        public List<Wall> Walls { get; } = new List<Wall>();
        public List<Opening> Openings { get; } = new List<Opening>();
        /// <summary>Мебель из скана (существующая): каждый объём MRUK - предмет каталога, растянутый по размеру объёма.</summary>
        public List<PlacedObject> Objects { get; } = new List<PlacedObject>();
        /// <summary>Что пропущено или упрощено, понятными словами.</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>Id снимка, по которому построено.</summary>
        public string SnapshotId { get; set; }
        /// <summary>Размер внутреннего пространства по крайним точкам, м (как измерил бы человек рулеткой).</summary>
        public float InnerWidth { get; set; }
        public float InnerDepth { get; set; }

        /// <summary>«Помещение 10,22 × 5,88 м, высота 2,48 м: стен 8, дверей 1, окон 5.»</summary>
        public string Summary()
        {
            if (Room == null) return "Помещение не построено.";
            int doors = 0, windows = 0, columns = 0;
            foreach (PlacedObject x in Objects) if (StructureRules.IsStructure(x)) columns++;
            foreach (Opening o in Openings) { if (o.Type == OpeningType.Door) doors++; else windows++; }
            return "Помещение " + M(InnerWidth) + " × " + M(InnerDepth) + " м, высота " + M(Room.Height) + " м: стен "
                + Walls.Count + ", дверей " + doors + ", окон " + windows
                + (columns > 0 ? ", колонн " + columns : "")
                + (Objects.Count > columns ? ", предметов " + (Objects.Count - columns) : "") + "."
                + (Warnings.Count > 0 ? " Замечаний: " + Warnings.Count + "." : "");
        }

        private static string M(float v)
        {
            return v.ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"));
        }
    }

    public static class ScanRoomBuilder
    {
        private const float Eps = 0.001f;
        /// <summary>Перекрытие соседних проёмов до этого размера считается шумом скана и убирается, м.</summary>
        private const float MaxTrim = 0.12f;

        /// <summary>
        /// Строит помещение по снимку. Не бросает исключений на «плохом» скане: если построить нельзя,
        /// Room = null, причина - в Warnings.
        /// </summary>
        public static ScanBuildResult Build(SpaceSnapshot snapshot, ScanBuildOptions options = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            ScanBuildOptions o = options ?? new ScanBuildOptions();
            var result = new ScanBuildResult { SnapshotId = snapshot.Id };

            // ---- контур ----
            List<PlanPoint> inner = null;
            if (snapshot.FloorBoundary != null && snapshot.FloorBoundary.Count >= 3)
                inner = Simplify(snapshot.FloorBoundary, o.MinEdge, o.StraightenDegrees);
            if (inner == null || inner.Count < 3)
            {
                SnapshotPlane floor = snapshot.Planes == null ? null : snapshot.Planes.Find(p => p.Kind == SnapshotPlaneKind.Floor);
                if (floor != null && floor.Size.Width > o.MinEdge && floor.Size.Height > o.MinEdge)
                {
                    inner = PlaneRectangle(floor);
                    result.Warnings.Add("В снимке нет контура пола, помещение построено прямоугольником по плоскости пола.");
                }
            }
            if (inner == null || inner.Count < 3)
            {
                result.Warnings.Add("В снимке нет ни контура пола, ни плоскости пола: построить помещение нельзя.");
                return result;
            }
            if (RoomDimensions.SignedArea(inner) < 0) inner.Reverse();   // обход как у шаблонов

            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(inner, out minX, out maxX, out minZ, out maxZ);
            result.InnerWidth = maxX - minX;
            result.InnerDepth = maxZ - minZ;

            List<PlanPoint> axes = OffsetOutward(inner, o.WallThickness / 2f);

            // ---- высота ----
            float height = snapshot.RoomHeight;
            if (!(height > 0.5f))
            {
                SnapshotPlane ceiling = snapshot.Planes == null ? null : snapshot.Planes.Find(p => p.Kind == SnapshotPlaneKind.Ceiling);
                height = ceiling != null ? ceiling.Center.Y - snapshot.FloorHeight : 0f;
                if (!(height > 0.5f))
                {
                    height = o.DefaultHeight;
                    result.Warnings.Add("В снимке нет высоты помещения, взята " + o.DefaultHeight.ToString("0.0#", CultureInfo.InvariantCulture) + " м.");
                }
            }
            height = Round(height, 2);

            // ---- помещение и стены ----
            var room = new Room
            {
                Id = IdGenerator.New("room"),
                Name = o.RoomName,
                Floor = o.Floor,
                Elevation = Round(snapshot.FloorHeight, 3),
                Boundary = axes,
                Height = height,
                Template = RoomTemplate.Custom,
                State = o.State
            };
            result.Room = room;
            for (int i = 0; i < axes.Count; i++)
            {
                result.Walls.Add(new Wall
                {
                    Id = IdGenerator.New("wall"),
                    RoomId = room.Id,
                    A = axes[i],
                    B = axes[(i + 1) % axes.Count],
                    Height = height,
                    Thickness = o.WallThickness,
                    State = o.State
                });
            }

            // ---- двери и окна ----
            if (snapshot.Planes != null)
            {
                var openingPlanes = snapshot.Planes.FindAll(p => p.Kind == SnapshotPlaneKind.Door || p.Kind == SnapshotPlaneKind.Window);
                openingPlanes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                foreach (SnapshotPlane plane in openingPlanes)
                {
                    string skip = PlaceOpening(result, plane, snapshot.FloorHeight, o);
                    if (skip != null) result.Warnings.Add(skip);
                }
            }

            // ---- мебель из скана ----
            if (o.Catalog != null && snapshot.Volumes != null)
            {
                var volumes = new List<SnapshotVolume>(snapshot.Volumes);
                volumes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                int outside = 0;
                foreach (SnapshotVolume v in volumes)
                {
                    string skip;
                    PlacedObject obj = FurnitureFromVolume(v, o, out skip);
                    if (obj != null && !PlanGeometry.Contains(axes, obj.Position.X, obj.Position.Z))
                    {
                        // например, стол за стеклянной перегородкой, в другой части офиса
                        outside++;
                        continue;
                    }
                    if (obj != null) result.Objects.Add(obj);
                    else if (skip != null) result.Warnings.Add(skip);
                }
                if (outside > 0)
                    result.Warnings.Add("Предметов скана вне помещения пропущено: " + outside + " (стоят за стенами скана).");
            }
            return result;
        }

        /// <summary>Какой предмет каталога ставится вместо объёма скана с такой подписью. null - объём пропускается.</summary>
        public static string CatalogIdForVolume(string label, float width, float height, float depth)
        {
            switch ((label ?? "").Trim().ToLowerInvariant())
            {
                case "table": return height < 0.55f ? "table_coffee_01" : "table_dining_01";
                case "couch": return "sofa_3seat_01";
                case "storage": return height > 1.3f ? "wardrobe_01" : "cabinet_low_01";
                case "lamp": return "lamp_floor_01";
                case "plant": return "plant_floor_01";
                case "column": return StructureRules.ColumnCatalogId;
                case "inner_wall": return StructureRules.InnerWallCatalogId;
                case "screen":
                case "bed":
                case "other":
                case "":
                    return ScanObjectCatalogId;
                // не мебель: картины на стене, служебные объёмы MRUK
                case "wall_art":
                case "global_mesh":
                case "invisible_wall_face":
                case "door_frame":
                case "window_frame":
                case "wall_face":
                case "floor":
                case "ceiling":
                    return null;
                default:
                    return ScanObjectCatalogId;
            }
        }

        /// <summary>Предмет появился из скана (существующая мебель комнаты).</summary>
        public static bool IsFromScan(PlacedObject o)
        {
            return o != null && o.State == ElementState.Existing && !string.IsNullOrEmpty(o.SourceId);
        }

        /// <summary>
        /// Мебель из скана стоит там же, где её нашёл скан (её не двигали). Такая мебель - это и есть настоящий
        /// предмет комнаты: с реальностью, стенами и другой неподвинутой мебелью из скана она не сравнивается.
        /// Как только её подвинули или повернули, она проверяется как обычный предмет.
        /// </summary>
        public static bool IsAtScanPlace(Project project, PlacedObject o)
        {
            if (!IsFromScan(o) || project == null || project.SpaceSnapshots == null) return false;
            foreach (SpaceSnapshot snap in project.SpaceSnapshots)
            {
                if (snap.Volumes == null) continue;
                SnapshotVolume v = snap.Volumes.Find(x => x.Id == o.SourceId);
                if (v == null) continue;
                float h = StructureRules.UprightSize(v).Y;
                float dx = o.Position.X - v.Center.X, dy = o.Position.Y - (v.Center.Y - h / 2f), dz = o.Position.Z - v.Center.Z;
                if (dx * dx + dy * dy + dz * dz > ScanPlaceTolerance * ScanPlaceTolerance) return false;
                float dYaw = Math.Abs(Normalize(o.Rotation.Y) - Normalize(v.RotationY));
                if (dYaw > 180f) dYaw = 360f - dYaw;
                return dYaw <= 1f;
            }
            return false;   // снимка с этим объёмом в проекте нет - проверяем как обычный предмет
        }

        private const float ScanPlaceTolerance = 0.03f;

        /// <summary>Предмет каталога «Объект из скана» (коробка) для того, чему нет подходящей модели.</summary>
        public const string ScanObjectCatalogId = "scan_object_01";

        private static PlacedObject FurnitureFromVolume(SnapshotVolume v, ScanBuildOptions o, out string skip)
        {
            skip = null;
            if (v == null) return null;
            Vec3 size = StructureRules.UprightSize(v);
            float w = size.X, h = size.Y, d = size.Z;
            if (w < o.MinVolumeSize || h < o.MinVolumeSize || d < o.MinVolumeSize) return null;   // шум скана, молча
            string catalogId = CatalogIdForVolume(v.Label, w, h, d);
            if (catalogId == null) return null;
            CatalogItem item = o.Catalog.GetItem(catalogId) ?? o.Catalog.GetItem(ScanObjectCatalogId);
            if (item == null || item.Size.X <= 0f || item.Size.Y <= 0f || item.Size.Z <= 0f)
            {
                skip = "Предмет скана «" + v.Label + "» пропущен: в каталоге нет «" + catalogId + "».";
                return null;
            }

            return new PlacedObject
            {
                Id = IdGenerator.New("obj"),
                CatalogId = item.Id,
                // Точка привязки напольного предмета - центр основания. Координаты те же, что у скана (как стены).
                Position = new Vec3(Round(v.Center.X, 3), Round(v.Center.Y - h / 2f, 3), Round(v.Center.Z, 3)),
                Rotation = new Vec3(0f, Round(Normalize(v.RotationY), 2), 0f),
                Scale = new Vec3(Round(w / item.Size.X, 3), Round(h / item.Size.Y, 3), Round(d / item.Size.Z, 3)),
                Layer = StructureRules.IsStructureId(catalogId) ? LayerIds.Architecture : LayerIds.Furniture,
                State = ElementState.Existing,
                SourceId = v.Id,
                Locked = StructureRules.IsStructureId(catalogId)   // колонна после скана неподвижна
            };
        }

        private static float Normalize(float degrees)
        {
            float a = degrees % 360f;
            return a < 0f ? a + 360f : a;
        }

        // Ставит проём на ближайшую стену. Возвращает причину, если не получилось.
        private static string PlaceOpening(ScanBuildResult result, SnapshotPlane plane, float floorHeight, ScanBuildOptions o)
        {
            bool door = plane.Kind == SnapshotPlaneKind.Door;
            string what = (door ? "Дверь " : "Окно ") + plane.Id;
            float width = plane.Size.Width, height = plane.Size.Height;
            if (!(width >= WallRules.MinOpeningSize) || !(height >= WallRules.MinOpeningSize))
                return what + " пропущено: слишком маленькое.";

            var center = new PlanPoint(plane.Center.X, plane.Center.Z);
            Wall best = null;
            float bestDistance = float.MaxValue, bestAlong = 0f;
            foreach (Wall w in result.Walls)
            {
                float along;
                float d = PlanGeometry.DistanceToSegment(center, w.A, w.B, out along);
                if (d < bestDistance) { bestDistance = d; best = w; bestAlong = along; }
            }
            if (best == null || bestDistance > o.MaxOpeningDistance)
                return what + " пропущено: рядом нет стены (до ближайшей " + bestDistance.ToString("0.00", CultureInfo.InvariantCulture) + " м).";

            float length = WallRules.Length(best);
            if (width > length - 2 * Eps) return what + " пропущено: шире стены.";
            float offset = Clamp(bestAlong - width / 2f, 0f, length - width);

            float sill = door ? 0f : Math.Max(0f, plane.Center.Y - height / 2f - floorHeight);
            if (sill + height > best.Height) height = best.Height - sill;   // упирается в потолок - обрезаем
            if (height < WallRules.MinOpeningSize) return what + " пропущено: не помещается по высоте.";

            var others = result.Openings.FindAll(x => x.WallId == best.Id);

            // Шум скана у углов: проём, прижатый к углу, может залезть на соседний на несколько сантиметров.
            // Такое перекрытие (до MaxTrim) убираем, укорачивая этот проём; большее - честно пропускаем.
            foreach (Opening other in others)
            {
                float start = offset, end = offset + width;
                float oStart = other.Offset, oEnd = other.Offset + other.Width;
                float overlap = Math.Min(end, oEnd) - Math.Max(start, oStart);
                if (overlap <= 0f || overlap > MaxTrim) continue;
                if (oStart <= start) { offset = oEnd + Eps; width = end - offset; }
                else width = oStart - Eps - start;
                if (width < WallRules.MinOpeningSize) return what + " пропущено: перекрывает соседний проём.";
                result.Warnings.Add(what + ": укорочено на " + (overlap * 100f).ToString("0", CultureInfo.InvariantCulture)
                    + " см, чтобы не залезать на соседний проём (шум скана у угла).");
            }

            offset = Round(offset, 3); width = Round(width, 3); height = Round(height, 3); sill = Round(sill, 3);
            string problem = WallRules.CheckOpening(length, best.Height, others, offset, width, height, sill);
            if (problem != null) return what + " пропущено: " + problem;

            var opening = new Opening
            {
                Id = IdGenerator.New("opening"),
                WallId = best.Id,
                Type = door ? OpeningType.Door : OpeningType.Window,
                Offset = offset,
                Width = width,
                Height = height,
                SillHeight = sill,
                State = o.State
            };
            result.Openings.Add(opening);
            best.OpeningIds.Add(opening.Id);
            return null;
        }

        // ---------------------------------------------------------------------
        // Геометрия контура
        // ---------------------------------------------------------------------

        /// <summary>
        /// Чистит контур: убирает повторы, рёбра короче minEdge и изломы меньше straightenDegrees.
        /// Возвращает новый список (исходный не меняется).
        /// </summary>
        public static List<PlanPoint> Simplify(IList<PlanPoint> source, float minEdge, float straightenDegrees)
        {
            var pts = new List<PlanPoint>(source);
            bool changed = true;
            int guard = 0;
            while (changed && pts.Count > 3 && guard++ < 1000)
            {
                changed = false;
                // Повторы и очень короткие рёбра: убираем вершину короткого ребра (ту, у которой излом слабее).
                for (int i = 0; i < pts.Count && pts.Count > 3; i++)
                {
                    PlanPoint a = pts[i], b = pts[(i + 1) % pts.Count];
                    if (WallRules.Length(a, b) >= minEdge) continue;
                    int drop = Turn(pts, i) < Turn(pts, (i + 1) % pts.Count) ? i : (i + 1) % pts.Count;
                    pts.RemoveAt(drop);
                    changed = true;
                    break;
                }
                if (changed) continue;
                // Почти прямые изломы.
                for (int i = 0; i < pts.Count && pts.Count > 3; i++)
                {
                    if (Turn(pts, i) >= straightenDegrees) continue;
                    pts.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
            return pts;
        }

        // Угол поворота контура в вершине i, градусы (0 - прямая линия).
        private static float Turn(List<PlanPoint> pts, int i)
        {
            int n = pts.Count;
            PlanPoint prev = pts[(i - 1 + n) % n], cur = pts[i], next = pts[(i + 1) % n];
            double ax = cur.X - prev.X, az = cur.Z - prev.Z, bx = next.X - cur.X, bz = next.Z - cur.Z;
            double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
            if (la < 1e-6 || lb < 1e-6) return 0f;
            double cos = (ax * bx + az * bz) / (la * lb);
            return (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) * 180.0 / Math.PI);
        }

        /// <summary>
        /// Сдвигает контур (обход как у шаблонов: площадь положительная) наружу на distance.
        /// Углы - с прямым продолжением сторон (miter), как у стен.
        /// </summary>
        public static List<PlanPoint> OffsetOutward(IList<PlanPoint> polygon, float distance)
        {
            int n = polygon.Count;
            var result = new List<PlanPoint>(n);
            for (int i = 0; i < n; i++)
            {
                PlanPoint prev = polygon[(i - 1 + n) % n], cur = polygon[i], next = polygon[(i + 1) % n];
                double n1x, n1z, n2x, n2z;
                Normal(prev, cur, out n1x, out n1z);
                Normal(cur, next, out n2x, out n2z);
                double sx = n1x + n2x, sz = n1z + n2z;
                double dot = n1x * n2x + n1z * n2z;
                double k = 1.0 + dot;
                if (k < 0.05) k = 0.05;   // очень острый угол: ограничиваем вылет
                result.Add(new PlanPoint(Round((float)(cur.X + sx * distance / k), 3), Round((float)(cur.Z + sz * distance / k), 3)));
            }
            return result;
        }

        // Внешняя нормаль ребра a -> b при положительной площади контура.
        private static void Normal(PlanPoint a, PlanPoint b, out double nx, out double nz)
        {
            double dx = b.X - a.X, dz = b.Z - a.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-9) { nx = 0; nz = 0; return; }
            nx = dz / len;
            nz = -dx / len;
        }

        // Прямоугольник плоскости пола (MRUK: ширина вдоль локальной X, «высота» - вдоль локальной Z).
        private static List<PlanPoint> PlaneRectangle(SnapshotPlane plane)
        {
            double t = plane.RotationY * Math.PI / 180.0;
            double ux = Math.Cos(t), uz = -Math.Sin(t);   // локальная X в мире (как поворот Unity вокруг Y)
            double vx = Math.Sin(t), vz = Math.Cos(t);    // локальная Z
            double hw = plane.Size.Width / 2.0, hh = plane.Size.Height / 2.0;
            var pts = new List<PlanPoint>();
            foreach (var s in new[] { new[] { -1, -1 }, new[] { 1, -1 }, new[] { 1, 1 }, new[] { -1, 1 } })
                pts.Add(new PlanPoint(
                    Round((float)(plane.Center.X + ux * hw * s[0] + vx * hh * s[1]), 3),
                    Round((float)(plane.Center.Z + uz * hw * s[0] + vz * hh * s[1]), 3)));
            return pts;
        }

        private static float Clamp(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        private static float Round(float v, int digits)
        {
            return (float)Math.Round(v, digits);
        }
    }

    /// <summary>
    /// Добавляет в проект помещение, построенное по снимку (B-03). Если replaceExisting, прежние помещения, стены и проёмы
    /// этого этажа убираются (предметы остаются). Undo возвращает всё как было.
    /// </summary>
    public sealed class BuildRoomFromScanCommand : ICommand
    {
        private readonly ScanBuildResult _result;
        private readonly bool _replace;
        private List<Room> _oldRooms;
        private List<Wall> _oldWalls;
        private List<Opening> _oldOpenings;
        private List<Room> _allRoomsBefore;
        private List<Wall> _allWallsBefore;
        private List<Opening> _allOpeningsBefore;
        private List<PlacedObject> _allObjectsBefore;
        private int _oldObjects;

        public BuildRoomFromScanCommand(ScanBuildResult result, bool replaceExisting, string name = null)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.Room == null) throw new ArgumentException("По снимку не построено помещение: " + string.Join(" ", result.Warnings));
            _result = result;
            _replace = replaceExisting;
            Name = name ?? (replaceExisting ? "Заменить помещение снимком" : "Построить помещение по снимку");
        }

        public string Name { get; }

        public string RoomId { get { return _result.Room.Id; } }

        public void Execute(Project project)
        {
            if (project.Rooms.Exists(r => r.Id == _result.Room.Id))
                throw new InvalidOperationException("Помещение по снимку уже добавлено.");

            _allRoomsBefore = new List<Room>(project.Rooms);
            _allWallsBefore = new List<Wall>(project.Walls);
            _allOpeningsBefore = new List<Opening>(project.Openings);
            _allObjectsBefore = new List<PlacedObject>(project.Objects);

            if (_replace)
            {
                int floor = _result.Room.Floor;
                var roomIds = new HashSet<string>();
                foreach (Room r in project.Rooms) if (r.Floor == floor) roomIds.Add(r.Id);
                var wallIds = new HashSet<string>();
                foreach (Wall w in project.Walls)
                    if (w.RoomId == null || roomIds.Contains(w.RoomId)) wallIds.Add(w.Id);

                _oldRooms = project.Rooms.FindAll(r => roomIds.Contains(r.Id));
                _oldWalls = project.Walls.FindAll(w => wallIds.Contains(w.Id));
                _oldOpenings = project.Openings.FindAll(op => wallIds.Contains(op.WallId));

                project.Rooms.RemoveAll(r => roomIds.Contains(r.Id));
                project.Walls.RemoveAll(w => wallIds.Contains(w.Id));
                project.Openings.RemoveAll(op => wallIds.Contains(op.WallId));
                // мебель из прежнего скана заменяется новой; мебель пользователя остаётся
                _oldObjects = project.Objects.RemoveAll(ScanRoomBuilder.IsFromScan);
            }

            project.Rooms.Add(_result.Room);
            project.Walls.AddRange(_result.Walls);
            project.Openings.AddRange(_result.Openings);
            project.Objects.AddRange(_result.Objects);
        }

        public void Undo(Project project)
        {
            // Списки возвращаются целиком в прежнем порядке (те же объекты).
            project.Rooms.Clear(); project.Rooms.AddRange(_allRoomsBefore);
            project.Walls.Clear(); project.Walls.AddRange(_allWallsBefore);
            project.Openings.Clear(); project.Openings.AddRange(_allOpeningsBefore);
            project.Objects.Clear(); project.Objects.AddRange(_allObjectsBefore);
        }

        /// <summary>Сколько прежних помещений, стен и проёмов убрано при замене.</summary>
        public string ReplacedSummary()
        {
            if (!_replace || _oldRooms == null) return "";
            return "Убрано прежних: помещений " + _oldRooms.Count + ", стен " + _oldWalls.Count + ", проёмов " + _oldOpenings.Count
                + (_oldObjects > 0 ? ", предметов из скана " + _oldObjects : "") + ".";
        }
    }

    /// <summary>Кладёт снимок пространства в проект (или заменяет снимок с тем же id). Undo возвращает прежний.</summary>
    public sealed class SetSpaceSnapshotCommand : ICommand
    {
        private readonly SpaceSnapshot _snapshot;
        private int _index = -1;
        private SpaceSnapshot _old;

        public SetSpaceSnapshotCommand(SpaceSnapshot snapshot, string name = "Сохранить снимок пространства")
        {
            _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            if (string.IsNullOrEmpty(_snapshot.Id)) _snapshot.Id = IdGenerator.New("snapshot");
            Name = name;
        }

        public string Name { get; }

        public void Execute(Project project)
        {
            _index = project.SpaceSnapshots.FindIndex(s => s.Id == _snapshot.Id);
            if (_index >= 0)
            {
                _old = project.SpaceSnapshots[_index];
                project.SpaceSnapshots[_index] = _snapshot;
            }
            else project.SpaceSnapshots.Add(_snapshot);
        }

        public void Undo(Project project)
        {
            int i = project.SpaceSnapshots.FindIndex(s => ReferenceEquals(s, _snapshot));
            if (i < 0) return;
            if (_old != null) project.SpaceSnapshots[i] = _old;
            else project.SpaceSnapshots.RemoveAt(i);
        }
    }
}
