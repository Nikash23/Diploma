// Комната, отмеченная по углам телефоном (A-14): прямоугольная, Г-образная, с нишами и выступами, со скошенной стеной.
// Человек отмечает углы с ошибкой в несколько сантиметров, поэтому почти прямые углы выпрямляются. Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class RoomShape
    {
        private const float StraightDegrees = 12f, MinArea = 0.5f;

        private enum Dir { Along, Across, Slanted }

        /// <summary>Текст ошибки или null, если по углам получается комната.</summary>
        public static string Problem(IList<PlanPoint> corners)
        {
            if (corners == null || corners.Count < 3) return "Отмечено мало углов.";
            int n = corners.Count;
            for (int i = 0; i < n; i++)
                for (int k = i + 2; k < n; k++)
                    if ((k + 1) % n != i && Cross(corners[i], corners[i + 1], corners[k], corners[(k + 1) % n]))
                        return "Стены пересекаются. Отмечайте углы подряд, обходя комнату в одну сторону.";
            if (Math.Abs(RoomDimensions.SignedArea(corners)) < MinArea) return "Комната получилась слишком маленькой.";
            return null;
        }

        /// <summary>Комната, повёрнутая длинной стеной вдоль X, с выпрямленными углами. yaw - на сколько повернули.</summary>
        public static List<PlanPoint> Straighten(IList<PlanPoint> corners, out float yaw)
        {
            yaw = RoomFit.StraightYaw(corners);
            var pts = new List<PlanPoint>();
            foreach (PlanPoint p in corners) pts.Add(RoomAlignment.Rotate(p, yaw));

            // Лишний угол посреди прямой стены убираем.
            for (int i = 0; i < pts.Count && pts.Count > 3;)
            {
                PlanPoint a = pts[(i + pts.Count - 1) % pts.Count], b = pts[i], c = pts[(i + 1) % pts.Count];
                Dir d = Direction(a, b);
                bool forward = (b.X - a.X) * (c.X - b.X) + (b.Z - a.Z) * (c.Z - b.Z) > 0f;
                if (d != Dir.Slanted && d == Direction(b, c) && forward) { pts.RemoveAt(i); i = 0; }
                else i++;
            }

            var result = new List<PlanPoint>();
            for (int i = 0; i < pts.Count; i++)
            {
                PlanPoint a = pts[(i + pts.Count - 1) % pts.Count], b = pts[i], c = pts[(i + 1) % pts.Count];
                float x = b.X, z = b.Z;
                Dir before = Direction(a, b), after = Direction(b, c);
                if (before == Dir.Along) z = (a.Z + b.Z) / 2f;
                if (before == Dir.Across) x = (a.X + b.X) / 2f;
                if (after == Dir.Along) z = (b.Z + c.Z) / 2f;
                if (after == Dir.Across) x = (b.X + c.X) / 2f;
                result.Add(new PlanPoint(x, z));
            }
            return result;
        }

        /// <summary>Прямоугольник со сторонами вдоль осей целиком внутри контура (касаться стен можно).</summary>
        public static bool ContainsRect(IList<PlanPoint> room, float x0, float x1, float z0, float z1)
        {
            const float e = 0.002f;
            x0 += e; x1 -= e; z0 += e; z1 -= e;
            if (!PlanGeometry.Contains(room, (x0 + x1) / 2f, (z0 + z1) / 2f)) return false;
            for (int i = 0; i < room.Count; i++)
                if (Crosses(room[i], room[(i + 1) % room.Count], x0, x1, z0, z1)) return false;
            return true;
        }

        private static Dir Direction(PlanPoint a, PlanPoint b)
        {
            double x = Math.Abs(b.X - a.X), z = Math.Abs(b.Z - a.Z), limit = Math.Tan(StraightDegrees * Math.PI / 180.0);
            return z <= x * limit ? Dir.Along : x <= z * limit ? Dir.Across : Dir.Slanted;
        }

        // Отрезок проходит через прямоугольник (Лианг - Барский).
        private static bool Crosses(PlanPoint a, PlanPoint b, float x0, float x1, float z0, float z1)
        {
            if (Math.Max(a.X, b.X) < x0 || Math.Min(a.X, b.X) > x1 || Math.Max(a.Z, b.Z) < z0 || Math.Min(a.Z, b.Z) > z1) return false;
            float from = 0f, to = 1f, dx = b.X - a.X, dz = b.Z - a.Z;
            return Clip(-dx, a.X - x0, ref from, ref to) && Clip(dx, x1 - a.X, ref from, ref to)
                   && Clip(-dz, a.Z - z0, ref from, ref to) && Clip(dz, z1 - a.Z, ref from, ref to);
        }

        private static bool Clip(float p, float q, ref float from, ref float to)
        {
            if (Math.Abs(p) < 1e-9f) return q >= 0f;
            float t = q / p;
            if (p < 0f) from = Math.Max(from, t); else to = Math.Min(to, t);
            return from <= to;
        }

        private static bool Cross(PlanPoint a, PlanPoint b, PlanPoint c, PlanPoint d)
        {
            return Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;
        }

        private static float Side(PlanPoint a, PlanPoint b, PlanPoint p) { return (b.X - a.X) * (p.Z - a.Z) - (b.Z - a.Z) * (p.X - a.X); }
    }
}
