// Дверь настоящей комнаты, отмеченная одним касанием (A-14). Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class DoorSpot
    {
        /// <summary>Середина двери на стене.</summary>
        public PlanPoint Center;
        /// <summary>Четыре угла места, которое должно быть свободно: два у стены, два в комнате.</summary>
        public List<PlanPoint> Clear;

        /// <summary>
        /// Дверь на стене, ближайшей к точке. Если она отмечена у самого угла, сдвигается вдоль стены, чтобы поместиться.
        /// null - в комнате нет стены, перед которой хватает места.
        /// </summary>
        public static DoorSpot Find(IList<PlanPoint> room, PlanPoint point, ComfortSettings s)
        {
            if (RoomShape.Problem(room) != null) return null;
            float yaw;
            List<PlanPoint> shape = RoomShape.Straighten(room, out yaw);
            if (RoomShape.Problem(shape) != null) return null;
            PlanPoint p = RoomAlignment.Rotate(point, yaw);
            float side = RoomDimensions.SignedArea(shape) > 0f ? 1f : -1f;   // с какой стороны от стены комната

            DoorSpot best = null;
            float nearest = float.MaxValue;
            for (int i = 0; i < shape.Count; i++)
            {
                PlanPoint a = shape[i], b = shape[(i + 1) % shape.Count];
                float length = PlanGeometry.Dist(a.X, a.Z, b.X, b.Z);
                if (length < s.DoorWidth - 0.001f) continue;
                float along;
                float distance = PlanGeometry.DistanceToSegment(p, a, b, out along);
                if (distance >= nearest) continue;

                float dx = (b.X - a.X) / length, dz = (b.Z - a.Z) / length, nx = -dz * side, nz = dx * side, half = s.DoorWidth / 2f;
                along = Math.Max(half, Math.Min(length - half, along));
                var c = new PlanPoint(a.X + dx * along, a.Z + dz * along);
                var clear = new List<PlanPoint>
                {
                    new PlanPoint(c.X - dx * half, c.Z - dz * half), new PlanPoint(c.X + dx * half, c.Z + dz * half),
                    new PlanPoint(c.X + dx * half + nx * s.DoorDepth, c.Z + dz * half + nz * s.DoorDepth),
                    new PlanPoint(c.X - dx * half + nx * s.DoorDepth, c.Z - dz * half + nz * s.DoorDepth)
                };
                if (!FootRect.FromCorners(clear).Inside(shape)) continue;
                nearest = distance;
                best = new DoorSpot { Center = c, Clear = clear };
            }
            if (best == null) return null;
            best.Center = RoomAlignment.Rotate(best.Center, -yaw);
            for (int i = 0; i < 4; i++) best.Clear[i] = RoomAlignment.Rotate(best.Clear[i], -yaw);
            return best;
        }
    }

    /// <summary>Прямоугольник на полу под любым углом.</summary>
    public struct FootRect
    {
        public float X, Z, HalfX, HalfZ, Cos, Sin;   // оси: (Cos, -Sin) и (Sin, Cos), как у предмета с поворотом yaw

        public static FootRect Of(FloorItem o)
        {
            double a = o.Yaw * Math.PI / 180.0;
            return new FootRect { X = o.X, Z = o.Z, HalfX = o.Width / 2f, HalfZ = o.Depth / 2f, Cos = (float)Math.Cos(a), Sin = (float)Math.Sin(a) };
        }

        /// <summary>Углы подряд; сторона 0-1 станет осью X прямоугольника.</summary>
        public static FootRect FromCorners(IList<PlanPoint> c)
        {
            float w = PlanGeometry.Dist(c[0].X, c[0].Z, c[1].X, c[1].Z), d = PlanGeometry.Dist(c[1].X, c[1].Z, c[2].X, c[2].Z);
            return new FootRect
            {
                X = (c[0].X + c[2].X) / 2f, Z = (c[0].Z + c[2].Z) / 2f, HalfX = w / 2f, HalfZ = d / 2f,
                Cos = (c[1].X - c[0].X) / w, Sin = -(c[1].Z - c[0].Z) / w
            };
        }

        public PlanPoint Corner(float x, float z)
        {
            return new PlanPoint(X + x * HalfX * Cos + z * HalfZ * Sin, Z - x * HalfX * Sin + z * HalfZ * Cos);
        }

        public float Distance(float x, float z)
        {
            float dx = x - X, dz = z - Z;
            float a = Math.Max(0f, Math.Abs(dx * Cos - dz * Sin) - HalfX), b = Math.Max(0f, Math.Abs(dx * Sin + dz * Cos) - HalfZ);
            return (float)Math.Sqrt(a * a + b * b);
        }

        /// <summary>Пересекаются глубже, чем на tolerance (касаться можно).</summary>
        public bool Overlaps(FootRect o, float tolerance)
        {
            return !Separated(this, o, Cos, -Sin, tolerance) && !Separated(this, o, Sin, Cos, tolerance)
                   && !Separated(this, o, o.Cos, -o.Sin, tolerance) && !Separated(this, o, o.Sin, o.Cos, tolerance);
        }

        private static bool Separated(FootRect a, FootRect b, float x, float z, float tolerance)
        {
            float centers = Math.Abs((b.X - a.X) * x + (b.Z - a.Z) * z);
            return centers >= a.Reach(x, z) + b.Reach(x, z) - tolerance;
        }

        private float Reach(float x, float z) { return HalfX * Math.Abs(Cos * x - Sin * z) + HalfZ * Math.Abs(Sin * x + Cos * z); }

        /// <summary>Целиком внутри комнаты (касаться стен можно).</summary>
        public bool Inside(IList<PlanPoint> room)
        {
            // Поворачиваем комнату в оси прямоугольника, дальше простая проверка.
            var local = new List<PlanPoint>(room.Count);
            foreach (PlanPoint p in room)
            {
                float dx = p.X - X, dz = p.Z - Z;
                local.Add(new PlanPoint(dx * Cos - dz * Sin, dx * Sin + dz * Cos));
            }
            return RoomShape.ContainsRect(local, -HalfX, HalfX, -HalfZ, HalfZ);
        }
    }
}
