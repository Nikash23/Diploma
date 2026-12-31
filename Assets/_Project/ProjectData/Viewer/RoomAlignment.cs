// Совмещение виртуальной комнаты с настоящей (A-14, FR-304). Без Unity, проверяется тестами.
//  - RoomAlignment: человек отмечает два угла одной стены, мы находим такую же стену в проекте и считаем,
//    как повернуть и сдвинуть проект, чтобы стены совпали;
//  - FloorPick: какая из найденных телефоном плоскостей - пол.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    /// <summary>Один вариант: стена проекта встала на отмеченную. Точка проекта p попадает в Rotate(p, Yaw) + Shift.</summary>
    public struct WallFit
    {
        /// <summary>Длина стены в проекте по внутренней стороне, м.</summary>
        public float Length;
        /// <summary>Поворот вокруг вертикали, градусы (как в Unity, по часовой стрелке сверху).</summary>
        public float Yaw;
        public PlanPoint Shift;
    }

    public static class RoomAlignment
    {
        /// <summary>Если длины расходятся не больше, ошибка делится поровну между углами; иначе совпадает левый угол.</summary>
        public const float SameWall = 0.4f;

        /// <summary>
        /// left, right - углы настоящей стены, если стоять в комнате лицом к ней. Контур помещения проходит по осям стен,
        /// а человек видит внутреннюю сторону, поэтому он сужается на половину толщины. Первой идёт самая похожая по длине стена.
        /// viewer - где стоит человек. Он всегда остаётся внутри: перепутанные углы меняются местами, а если стены разной длины
        /// и человек оказался бы сбоку от комнаты, она сдвигается вдоль стены.
        /// </summary>
        public static List<WallFit> Fit(IList<PlanPoint> boundary, float wallThickness, PlanPoint left, PlanPoint right, PlanPoint? viewer = null)
        {
            if (viewer.HasValue) FaceViewer(ref left, ref right, viewer.Value);
            var result = new List<WallFit>();
            float measured = Distance(left, right);
            if (boundary == null || boundary.Count < 3 || measured < 0.05f) return result;

            List<PlanPoint> inner = Inset(boundary, wallThickness / 2f);
            float realYaw = Heading(left, right);
            for (int i = 0; i < inner.Count; i++)
            {
                // Обход положительный, комната слева по ходу: если смотреть на стену изнутри, ход идёт справа налево.
                PlanPoint wallRight = inner[i], wallLeft = inner[(i + 1) % inner.Count];
                float length = Distance(wallLeft, wallRight);
                if (length < 0.3f) continue;
                float yaw = realYaw - Heading(wallLeft, wallRight);
                bool same = Math.Abs(length - measured) <= SameWall;
                PlanPoint from = Rotate(same ? Middle(wallLeft, wallRight) : wallLeft, yaw), to = same ? Middle(left, right) : left;
                if (!same && viewer.HasValue)
                {
                    float x = (right.X - left.X) / measured, z = (right.Z - left.Z) / measured;
                    float along = (viewer.Value.X - left.X) * x + (viewer.Value.Z - left.Z) * z, gap = Math.Min(0.7f, length / 2f);
                    float slide = along < gap ? along - gap : Math.Max(0f, along - (length - gap));
                    to = new PlanPoint(to.X + x * slide, to.Z + z * slide);
                }
                result.Add(new WallFit { Length = length, Yaw = yaw, Shift = new PlanPoint(to.X - from.X, to.Z - from.Z) });
            }
            result.Sort((a, b) => Math.Abs(a.Length - measured).CompareTo(Math.Abs(b.Length - measured)));
            return result;
        }

        /// <summary>Углы отмечены справа налево - меняет их местами. Комната всегда с той стороны стены, где стоит человек.</summary>
        public static void FaceViewer(ref PlanPoint left, ref PlanPoint right, PlanPoint viewer)
        {
            if (RoomFit.Depth(left, right, viewer) >= 0f) return;
            PlanPoint t = left;
            left = right;
            right = t;
        }

        /// <summary>Точка внутри комнаты, поставленной вариантом fit.</summary>
        public static bool Contains(IList<PlanPoint> boundary, WallFit fit, PlanPoint point)
        {
            PlanPoint p = Rotate(new PlanPoint(point.X - fit.Shift.X, point.Z - fit.Shift.Z), -fit.Yaw);
            return PlanGeometry.Contains(boundary, p.X, p.Z);
        }

        public static PlanPoint Rotate(PlanPoint p, float yaw)
        {
            double a = yaw * Math.PI / 180.0;
            float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
            return new PlanPoint(p.X * cos + p.Z * sin, -p.X * sin + p.Z * cos);
        }

        /// <summary>Контур, сдвинутый внутрь на d. Обход результата всегда положительный.</summary>
        public static List<PlanPoint> Inset(IList<PlanPoint> boundary, float d)
        {
            var pts = new List<PlanPoint>(boundary);
            if (RoomDimensions.SignedArea(pts) < 0f) pts.Reverse();
            var result = new List<PlanPoint>();
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                PlanPoint a = pts[(i + n - 1) % n], b = pts[i], c = pts[(i + 1) % n];
                float l1 = Distance(a, b), l2 = Distance(b, c);
                if (l1 < 1e-4f || l2 < 1e-4f) continue;
                float x1 = (b.X - a.X) / l1, z1 = (b.Z - a.Z) / l1, x2 = (c.X - b.X) / l2, z2 = (c.Z - b.Z) / l2;
                float turn = 1f + x1 * x2 + z1 * z2;   // 2 - точка на прямой, 1 - прямой угол, 0 - разворот назад
                if (turn < 0.05f) { result.Add(b); continue; }
                result.Add(new PlanPoint(b.X + (-z1 - z2) * d / turn, b.Z + (x1 + x2) * d / turn));
            }
            return result;
        }

        private static float Heading(PlanPoint from, PlanPoint to)
        {
            return (float)(Math.Atan2(to.X - from.X, to.Z - from.Z) * 180.0 / Math.PI);
        }

        private static float Distance(PlanPoint a, PlanPoint b)
        {
            float x = a.X - b.X, z = a.Z - b.Z;
            return (float)Math.Sqrt(x * x + z * z);
        }

        private static PlanPoint Middle(PlanPoint a, PlanPoint b) { return new PlanPoint((a.X + b.X) / 2f, (a.Z + b.Z) / 2f); }
    }

    /// <summary>Горизонтальная плоскость, которую нашёл телефон.</summary>
    public struct FoundPlane
    {
        public float Y, Area;
        public FoundPlane(float y, float area) { Y = y; Area = area; }
    }

    public static class FloorPick
    {
        /// <summary>Ниже телефона хотя бы на столько: иначе это, скорее всего, стол, а не пол.</summary>
        public const float MinBelowPhone = 0.7f;
        /// <summary>
        /// Телефон в руках не бывает выше. Плоскость ещё ниже - ложная: ламинат отражает комнату, и ARCore находит «пол»
        /// под настоящим полом, иногда большой.
        /// </summary>
        public const float MaxBelowPhone = 1.9f;
        private const float MinArea = 0.3f, BigEnough = 0.4f, SameFloor = 0.08f;

        /// <summary>
        /// Пол - самая низкая из больших плоскостей. Просто самую большую брать нельзя: в маленькой комнате это бывает кровать.
        /// Просто самую низкую тоже: отражения в блестящем полу дают маленькие ложные плоскости под ним.
        /// Настоящий пол ARCore часто видит кусками на разной высоте: берём среднюю, иначе пол всегда ниже настоящего.
        /// </summary>
        public static bool TryChoose(IList<FoundPlane> planes, float phoneY, out float floorY)
        {
            floorY = 0f;
            float largest = 0f;
            foreach (FoundPlane p in planes) if (IsCandidate(p, phoneY)) largest = Math.Max(largest, p.Area);
            bool found = false;
            foreach (FoundPlane p in planes)
            {
                if (!IsCandidate(p, phoneY) || p.Area < largest * BigEnough || (found && p.Y >= floorY)) continue;
                floorY = p.Y;
                found = true;
            }
            if (!found) return false;
            float sum = 0f, area = 0f;
            foreach (FoundPlane p in planes)
            {
                if (!IsCandidate(p, phoneY) || p.Y < floorY || p.Y > floorY + SameFloor) continue;
                sum += p.Y * p.Area;
                area += p.Area;
            }
            floorY = sum / area;
            return true;
        }

        private static bool IsCandidate(FoundPlane p, float phoneY) { return p.Area >= MinArea && phoneY - p.Y >= MinBelowPhone && phoneY - p.Y <= MaxBelowPhone; }
    }
}
