// Быстрые размеры комнаты (B-14, FR-109): ширина, глубина, высота, площадь, периметр, объём и длины стен.
// Контур помещения (Room.Boundary) проходит по осям стен, а рулетка в реальной комнате меряет от поверхности
// до поверхности. Поэтому считаем и размеры «по осям», и «в чистоте» (внутренний контур: каждая сторона
// сдвинута внутрь на половину толщины своей стены). Для Г-образной комнаты внутренний угол считается верно.
// Не зависит от Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class RoomDimensions
    {
        public string RoomId { get; private set; }

        /// <summary>Внутренний контур (по поверхностям стен), тот же порядок обхода, что у Room.Boundary.</summary>
        public List<PlanPoint> InnerBoundary { get; private set; }

        /// <summary>Ширина (по X) и глубина (по Z) в чистоте: габариты внутреннего контура, метры.</summary>
        public float Width { get; private set; }
        public float Depth { get; private set; }

        /// <summary>Ширина и глубина по осям стен, метры.</summary>
        public float AxisWidth { get; private set; }
        public float AxisDepth { get; private set; }

        public float Height { get; private set; }

        /// <summary>Площадь пола в чистоте, м².</summary>
        public float FloorArea { get; private set; }

        /// <summary>Периметр в чистоте, метры.</summary>
        public float Perimeter { get; private set; }

        /// <summary>Объём помещения, м³.</summary>
        public float Volume { get; private set; }

        /// <summary>Длина каждой стороны в чистоте, метры: сторона i идёт от угла i к углу i+1 контура.</summary>
        public List<float> SideLengths { get; private set; }

        /// <summary>Толщина стены на каждой стороне (0, если стены нет).</summary>
        public List<float> SideThickness { get; private set; }

        /// <summary>Размеры помещения; null, если в контуре меньше трёх точек.</summary>
        public static RoomDimensions Compute(Project project, Room room)
        {
            if (room == null || room.Boundary == null || room.Boundary.Count < 3) return null;
            IList<PlanPoint> boundary = room.Boundary;
            int n = boundary.Count;

            var thickness = new List<float>(n);
            for (int i = 0; i < n; i++)
                thickness.Add(SideThicknessOf(project, room, boundary[i], boundary[(i + 1) % n]));

            List<PlanPoint> inner = Offset(boundary, thickness);

            float axisMinX, axisMaxX, axisMinZ, axisMaxZ, minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(boundary, out axisMinX, out axisMaxX, out axisMinZ, out axisMaxZ);
            PlanGeometry.Bounds(inner, out minX, out maxX, out minZ, out maxZ);

            var sides = new List<float>(n);
            float perimeter = 0f;
            for (int i = 0; i < n; i++)
            {
                PlanPoint a = inner[i], b = inner[(i + 1) % n];
                float len = PlanGeometry.Dist(a.X, a.Z, b.X, b.Z);
                sides.Add(len);
                perimeter += len;
            }

            float area = Math.Abs(SignedArea(inner));
            return new RoomDimensions
            {
                RoomId = room.Id,
                InnerBoundary = inner,
                Width = maxX - minX,
                Depth = maxZ - minZ,
                AxisWidth = axisMaxX - axisMinX,
                AxisDepth = axisMaxZ - axisMinZ,
                Height = room.Height,
                FloorArea = area,
                Perimeter = perimeter,
                Volume = area * room.Height,
                SideLengths = sides,
                SideThickness = thickness
            };
        }

        /// <summary>Контур пола между стенами, отодвинутый от них внутрь на gap метров (для рамки выбора).</summary>
        public static List<PlanPoint> Inset(Project project, Room room, float gap)
        {
            IList<PlanPoint> boundary = room.Boundary;
            int n = boundary.Count;
            var shift = new List<float>(n);   // Offset сдвигает сторону на половину толщины стены
            for (int i = 0; i < n; i++)
                shift.Add(SideThicknessOf(project, room, boundary[i], boundary[(i + 1) % n]) + gap * 2f);
            return Offset(boundary, shift);
        }

        /// <summary>Короткая сводка для меню: «7,80 × 5,80 м, высота 2,70 м».</summary>
        public string Summary()
        {
            return Measurement.Format(Width).Replace(" м", "") + " × " + Measurement.Format(Depth)
                   + ", высота " + Measurement.Format(Height);
        }

        /// <summary>Площадь со знаком (обход против часовой стрелки в осях X-Z даёт плюс).</summary>
        public static float SignedArea(IList<PlanPoint> polygon)
        {
            double sum = 0;
            for (int i = 0, n = polygon.Count; i < n; i++)
            {
                PlanPoint a = polygon[i], b = polygon[(i + 1) % n];
                sum += (double)a.X * b.Z - (double)b.X * a.Z;
            }
            return (float)(sum / 2);
        }

        // Толщина стены помещения, которая лежит на стороне a-b (в любом направлении). Нет такой стены - 0.
        private static float SideThicknessOf(Project project, Room room, PlanPoint a, PlanPoint b)
        {
            if (project == null) return 0f;
            const float eps = 0.01f;
            foreach (Wall w in project.Walls)
            {
                if (w.RoomId != room.Id) continue;
                bool same = Near(w.A, a, eps) && Near(w.B, b, eps);
                bool reversed = Near(w.A, b, eps) && Near(w.B, a, eps);
                if (same || reversed) return Math.Max(0f, w.Thickness);
            }
            return 0f;
        }

        private static bool Near(PlanPoint p, PlanPoint q, float eps)
        {
            return Math.Abs(p.X - q.X) <= eps && Math.Abs(p.Z - q.Z) <= eps;
        }

        // Сдвигает каждую сторону внутрь на половину её толщины и находит новые углы как пересечения соседних сторон.
        private static List<PlanPoint> Offset(IList<PlanPoint> boundary, List<float> thickness)
        {
            int n = boundary.Count;
            float orientation = SignedArea(boundary) >= 0f ? 1f : -1f;

            // Для каждой стороны: точка на сдвинутой линии и направление.
            var px = new double[n]; var pz = new double[n];
            var dx = new double[n]; var dz = new double[n];
            for (int i = 0; i < n; i++)
            {
                PlanPoint a = boundary[i], b = boundary[(i + 1) % n];
                double ex = b.X - a.X, ez = b.Z - a.Z;
                double len = Math.Sqrt(ex * ex + ez * ez);
                if (len < 1e-6) { ex = 0; ez = 0; }
                else { ex /= len; ez /= len; }
                // Нормаль влево от направления обхода; при обходе против часовой стрелки она смотрит внутрь.
                double nx = -ez * orientation, nz = ex * orientation;
                double shift = thickness[i] / 2.0;
                px[i] = a.X + nx * shift; pz[i] = a.Z + nz * shift;
                dx[i] = ex; dz[i] = ez;
            }

            var inner = new List<PlanPoint>(n);
            for (int i = 0; i < n; i++)
            {
                int prev = (i - 1 + n) % n;
                // Пересечение линии prev (px,pz)+t*(dx,dz) и линии i.
                double cross = dx[prev] * dz[i] - dz[prev] * dx[i];
                if (Math.Abs(cross) < 1e-9)
                {
                    // Стороны на одной прямой (или сторона нулевой длины): берём начало сдвинутой стороны i.
                    inner.Add(new PlanPoint((float)px[i], (float)pz[i]));
                    continue;
                }
                double qx = px[i] - px[prev], qz = pz[i] - pz[prev];
                double t = (qx * dz[i] - qz * dx[i]) / cross;
                inner.Add(new PlanPoint((float)(px[prev] + t * dx[prev]), (float)(pz[prev] + t * dz[prev])));
            }
            return inner;
        }
    }
}
