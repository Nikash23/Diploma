// Отметка углов по потолку (A-14, FR-303). В жилой комнате углы у пола закрыты диваном и шкафами, а под потолком - почти никогда.
// Один угол отмечают на полу и тот же самый вверху: так узнаём высоту потолка. Дальше любой луч до потолка даёт точку плана.
// Все координаты - комнаты: пол на высоте 0, вверх Y. Без Unity.

using System;

namespace XrInterior.ProjectData
{
    public static class CeilingAim
    {
        public const float Lowest = 1.9f, Highest = 6f;
        /// <summary>Ближе этого до угла по полу высоту не измерить: луч идёт почти вертикально.</summary>
        public const float MinDistance = 0.7f;
        private const float MinRise = 0.12f, MaxDistance = 12f;

        /// <summary>
        /// Высота потолка: телефон (x, y, z) смотрит вдоль (dx, dy, dz) на место прямо над точкой пола floor.
        /// Человек целится чуть мимо, поэтому берём высоту луча на том же расстоянии, что и до точки.
        /// </summary>
        public static bool TryHeight(float x, float y, float z, float dx, float dy, float dz, PlanPoint floor, out float height)
        {
            height = 0f;
            float flat = (float)Math.Sqrt(dx * dx + dz * dz), away = PlanGeometry.Dist(x, z, floor.X, floor.Z);
            if (dy <= 0f || flat < 1e-3f || away < MinDistance) return false;
            // Смотрит совсем в другую сторону: это не тот угол.
            float toward = (dx * (floor.X - x) + dz * (floor.Z - z)) / (flat * away);
            if (toward < 0.94f) return false;   // 20 градусов
            height = y + dy / flat * away;
            return height >= Lowest && height <= Highest;
        }

        /// <summary>Место под точкой потолка, на которую смотрит телефон.</summary>
        public static bool TryPoint(float x, float y, float z, float dx, float dy, float dz, float height, out PlanPoint point)
        {
            point = new PlanPoint(0f, 0f);
            float length = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 1e-6f || dy / length < MinRise || height <= y) return false;
            float k = (height - y) / dy;
            point = new PlanPoint(x + dx * k, z + dz * k);
            return PlanGeometry.Dist(x, z, point.X, point.Z) <= MaxDistance;
        }
    }
}
