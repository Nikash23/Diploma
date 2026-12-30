// Окно настоящей комнаты, отмеченное на полу двумя краями (A-14). Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class WindowSpot
    {
        /// <summary>Края окна на стене.</summary>
        public PlanPoint A, B;
        /// <summary>Четыре угла места перед окном, где не стоит высокая мебель: два у стены, два в комнате.</summary>
        public List<PlanPoint> Clear;

        /// <summary>
        /// Окно на стене, которая ближе всего к обоим краям. null - края отмечены почти в одном месте или на разных стенах.
        /// </summary>
        public static WindowSpot Find(IList<PlanPoint> room, PlanPoint first, PlanPoint second, ComfortSettings s)
        {
            if (RoomShape.Problem(room) != null) return null;
            float yaw;
            List<PlanPoint> shape = RoomShape.Straighten(room, out yaw);
            if (RoomShape.Problem(shape) != null) return null;
            PlanPoint p = RoomAlignment.Rotate(first, yaw), q = RoomAlignment.Rotate(second, yaw);
            float side = RoomDimensions.SignedArea(shape) > 0f ? 1f : -1f;

            WindowSpot best = null;
            float nearest = float.MaxValue;
            for (int i = 0; i < shape.Count; i++)
            {
                PlanPoint a = shape[i], b = shape[(i + 1) % shape.Count];
                float length = PlanGeometry.Dist(a.X, a.Z, b.X, b.Z), from, to;
                if (length < s.NarrowestWindow) continue;
                float distance = PlanGeometry.DistanceToSegment(p, a, b, out from) + PlanGeometry.DistanceToSegment(q, a, b, out to);
                if (distance >= nearest) continue;
                nearest = distance;
                float x0 = Math.Max(0f, Math.Min(from, to)), x1 = Math.Min(length, Math.Max(from, to));
                best = null;
                if (x1 - x0 < s.NarrowestWindow) continue;
                float dx = (b.X - a.X) / length, dz = (b.Z - a.Z) / length, nx = -dz * side * s.WindowDepth, nz = dx * side * s.WindowDepth;
                var left = new PlanPoint(a.X + dx * x0, a.Z + dz * x0);
                var right = new PlanPoint(a.X + dx * x1, a.Z + dz * x1);
                best = new WindowSpot
                {
                    A = left, B = right,
                    Clear = new List<PlanPoint> { left, right, new PlanPoint(right.X + nx, right.Z + nz), new PlanPoint(left.X + nx, left.Z + nz) }
                };
            }
            if (best == null) return null;
            best.A = RoomAlignment.Rotate(best.A, -yaw);
            best.B = RoomAlignment.Rotate(best.B, -yaw);
            best.Clear = best.Clear.ConvertAll(c => RoomAlignment.Rotate(c, -yaw));
            return best;
        }
    }
}
