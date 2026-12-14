using UnityEngine;

namespace XRInterior.Reality
{
    /// <summary>
    /// Геометрия для проверки запретных зон (A-07). Без состояния, не зависит от MRUK.
    /// Коробка = центр + поворот + половины размеров по её осям.
    /// </summary>
    public static class ZoneMath
    {
        private static readonly Vector3[] AxesA = new Vector3[3];
        private static readonly Vector3[] AxesB = new Vector3[3];

        /// <summary>
        /// Пересечение двух повёрнутых коробок (метод разделяющих осей, 15 осей).
        /// Касание пересечением не считается.
        /// </summary>
        public static bool BoxesIntersect(
            Vector3 centerA, Quaternion rotA, Vector3 halfA,
            Vector3 centerB, Quaternion rotB, Vector3 halfB)
        {
            AxesA[0] = rotA * Vector3.right; AxesA[1] = rotA * Vector3.up; AxesA[2] = rotA * Vector3.forward;
            AxesB[0] = rotB * Vector3.right; AxesB[1] = rotB * Vector3.up; AxesB[2] = rotB * Vector3.forward;
            Vector3 t = centerB - centerA;

            // 3 оси первой коробки и 3 оси второй
            for (int i = 0; i < 3; i++)
                if (Separated(AxesA[i], t, halfA, halfB)) return false;
            for (int i = 0; i < 3; i++)
                if (Separated(AxesB[i], t, halfA, halfB)) return false;

            // 9 осей: векторные произведения рёбер
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    Vector3 axis = Vector3.Cross(AxesA[i], AxesB[j]);
                    if (axis.sqrMagnitude < 1e-8f) continue; // рёбра параллельны, ось не нужна
                    if (Separated(axis.normalized, t, halfA, halfB)) return false;
                }
            return true;
        }

        private static bool Separated(Vector3 axis, Vector3 t, Vector3 halfA, Vector3 halfB)
        {
            float ra = halfA.x * Mathf.Abs(Vector3.Dot(AxesA[0], axis))
                     + halfA.y * Mathf.Abs(Vector3.Dot(AxesA[1], axis))
                     + halfA.z * Mathf.Abs(Vector3.Dot(AxesA[2], axis));
            float rb = halfB.x * Mathf.Abs(Vector3.Dot(AxesB[0], axis))
                     + halfB.y * Mathf.Abs(Vector3.Dot(AxesB[1], axis))
                     + halfB.z * Mathf.Abs(Vector3.Dot(AxesB[2], axis));
            return Mathf.Abs(Vector3.Dot(t, axis)) > ra + rb;
        }

        /// <summary>Точка (x, z) внутри многоугольника (контур пола, в Vector2: x и y = z мира).</summary>
        public static bool PointInPolygon(Vector2 p, System.Collections.Generic.IReadOnlyList<Vector2> poly)
        {
            bool inside = false;
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) &&
                    p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// Отрезок (a, b) пересекает прямоугольник с центром в нуле и половинами hx, hz
        /// (координаты уже переведены в систему прямоугольника).
        /// </summary>
        public static bool SegmentHitsRect(Vector2 a, Vector2 b, float hx, float hz)
        {
            float tMin = 0f, tMax = 1f;
            Vector2 d = b - a;
            if (!Clip(a.x, d.x, hx, ref tMin, ref tMax)) return false;
            if (!Clip(a.y, d.y, hz, ref tMin, ref tMax)) return false;
            return true;
        }

        private static bool Clip(float a, float d, float h, ref float tMin, ref float tMax)
        {
            if (Mathf.Abs(d) < 1e-9f) return Mathf.Abs(a) < h;
            float t1 = (-h - a) / d, t2 = (h - a) / d;
            if (t1 > t2) { float s = t1; t1 = t2; t2 = s; }
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            return tMin < tMax;
        }
    }
}