// Геометрия для показа проекта (приложение для телефона, A-14). Без Unity, поэтому проверяется тестами.
//  - WallPieces: стена с настоящими отверстиями под окна и двери (несколько брусков вместо одного);
//  - FloorShape: пол любой формы, разбитый на треугольники;
//  - WallCutaway: какие стены спрятать, чтобы заглянуть в комнату снаружи, как в кукольный домик.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Кусок стены: от From до To вдоль стены (от точки A), от Bottom до Top по высоте, метры.</summary>
    public struct WallPiece
    {
        public float From, To, Bottom, Top;

        public WallPiece(float from, float to, float bottom, float top) { From = from; To = to; Bottom = bottom; Top = top; }
        public float Width { get { return To - From; } }
        public float Height { get { return Top - Bottom; } }
    }

    public static class WallPieces
    {
        private const float Min = 0.005f;

        /// <summary>
        /// Делит стену на бруски вокруг проёмов. На концах стена длиннее оси на половину толщины, чтобы углы были закрыты.
        /// </summary>
        public static List<WallPiece> Build(Wall wall, IEnumerable<Opening> openings)
        {
            var result = new List<WallPiece>();
            float length = WallRules.Length(wall), end = length + wall.Thickness / 2f, cursor = -wall.Thickness / 2f;

            var sorted = new List<Opening>();
            if (openings != null) foreach (Opening o in openings) if (o != null && o.WallId == wall.Id) sorted.Add(o);
            sorted.Sort((a, b) => a.Offset.CompareTo(b.Offset));

            foreach (Opening o in sorted)
            {
                float from = Math.Max(cursor, Math.Max(0f, o.Offset)), to = Math.Min(length, o.Offset + o.Width);
                if (to - from < Min) continue;
                Add(result, cursor, from, 0f, wall.Height);
                Add(result, from, to, 0f, Math.Min(o.SillHeight, wall.Height));
                Add(result, from, to, o.SillHeight + o.Height, wall.Height);
                cursor = to;
            }
            Add(result, cursor, end, 0f, wall.Height);
            return result;
        }

        private static void Add(List<WallPiece> into, float from, float to, float bottom, float top)
        {
            if (to - from >= Min && top - bottom >= Min) into.Add(new WallPiece(from, to, bottom, top));
        }
    }

    public static class FloorShape
    {
        /// <summary>Треугольники контура (номера точек, по три), обход положительный. Плохой контур - пустой массив.</summary>
        public static int[] Triangulate(IList<PlanPoint> pts)
        {
            var result = new List<int>();
            if (pts == null || pts.Count < 3) return result.ToArray();
            var left = new List<int>();
            for (int i = 0; i < pts.Count; i++) left.Add(i);
            if (RoomDimensions.SignedArea(new List<PlanPoint>(pts)) < 0f) left.Reverse();

            while (left.Count > 3)
            {
                bool cut = false;
                for (int i = 0; i < left.Count && !cut; i++)
                {
                    int a = left[(i + left.Count - 1) % left.Count], b = left[i], c = left[(i + 1) % left.Count];
                    float turn = Cross(pts[a], pts[b], pts[c]);
                    if (Math.Abs(turn) < 1e-7f) { left.RemoveAt(i); cut = true; break; }   // точка на прямой
                    if (turn < 0f) continue;
                    bool free = true;
                    foreach (int k in left)
                        if (k != a && k != b && k != c && Inside(pts[k], pts[a], pts[b], pts[c])) { free = false; break; }
                    if (!free) continue;
                    result.Add(a); result.Add(b); result.Add(c);
                    left.RemoveAt(i);
                    cut = true;
                }
                if (!cut) return new int[0];
            }
            result.AddRange(left);
            return result.ToArray();
        }

        private static float Cross(PlanPoint a, PlanPoint b, PlanPoint c)
        {
            return (b.X - a.X) * (c.Z - b.Z) - (b.Z - a.Z) * (c.X - b.X);
        }

        private static bool Inside(PlanPoint p, PlanPoint a, PlanPoint b, PlanPoint c)
        {
            return Cross(a, b, p) >= 0f && Cross(b, c, p) >= 0f && Cross(c, a, p) >= 0f;
        }
    }

    public static class WallCutaway
    {
        /// <summary>
        /// Внешняя нормаль стены помещения (куда «смотрит» улица) или false, если стена не на границе комнаты:
        /// перегородки не прячутся.
        /// </summary>
        public static bool TryOutward(Wall wall, Room room, out float nx, out float nz)
        {
            nx = nz = 0f;
            float length = WallRules.Length(wall);
            if (room == null || length < 0.001f) return false;
            float x = -(wall.B.Z - wall.A.Z) / length, z = (wall.B.X - wall.A.X) / length;
            float mx = (wall.A.X + wall.B.X) / 2f, mz = (wall.A.Z + wall.B.Z) / 2f, step = wall.Thickness / 2f + 0.05f;
            bool plus = PlanGeometry.Contains(room.Boundary, mx + x * step, mz + z * step);
            bool minus = PlanGeometry.Contains(room.Boundary, mx - x * step, mz - z * step);
            if (plus == minus) return false;
            nx = plus ? -x : x;
            nz = plus ? -z : z;
            return true;
        }

        /// <summary>Камера снаружи этой стены: стена загораживает комнату.</summary>
        public static bool Hides(Wall wall, float nx, float nz, float cameraX, float cameraZ)
        {
            return (cameraX - wall.A.X) * nx + (cameraZ - wall.A.Z) * nz > 0f;
        }
    }
}
