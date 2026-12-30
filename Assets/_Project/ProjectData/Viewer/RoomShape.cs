// Комната, отмеченная по углам телефоном (A-14): прямоугольная, Г-образная, с нишами и выступами, со скошенной стеной.
// Человек отмечает углы с ошибкой в несколько сантиметров, поэтому почти прямые углы выпрямляются. Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class RoomShape
    {
        private const float StraightDegrees = 12f, MinArea = 0.5f;
        private const float OffCorner = 0.12f, GoodCorner = 0.06f;   // угол «не сошёлся», остальные сошлись, м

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
        public static List<PlanPoint> Straighten(IList<PlanPoint> corners, out float yaw) { return Straighten(corners, -1, out yaw); }

        // Стены комнаты меряют с ошибкой в пару градусов. Верное направление - среднее по порядку, а не у самой длинной стены:
        // одна неточная отметка его не портит.
        private static float CommonYaw(IList<PlanPoint> corners, int skip)
        {
            float yaw = RoomFit.StraightYaw(corners);
            int n = corners.Count;
            var turns = new List<KeyValuePair<float, float>>();   // отклонение от прямого угла, длина стены
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i == skip || (i + 1) % n == skip) continue;
                PlanPoint a = RoomAlignment.Rotate(corners[i], yaw), b = RoomAlignment.Rotate(corners[(i + 1) % n], yaw);
                double angle = Math.Atan2(b.Z - a.Z, b.X - a.X) * 180.0 / Math.PI;
                float turn = (float)(angle - 90.0 * Math.Round(angle / 90.0)), length = PlanGeometry.Dist(a.X, a.Z, b.X, b.Z);
                if (Math.Abs(turn) > StraightDegrees * 1.5f) continue;   // скошенная стена
                turns.Add(new KeyValuePair<float, float>(turn, length));
                total += length;
            }
            if (turns.Count == 0) return yaw;
            turns.Sort((p, q) => p.Key.CompareTo(q.Key));
            float before = 0f;
            for (int i = 0; i < turns.Count; i++)
            {
                before += turns[i].Value;
                if (before < total / 2f) continue;
                bool even = i + 1 < turns.Count && before - total / 2f < total * 0.1f;   // середина между двумя стенами
                return yaw + (even ? (turns[i].Key + turns[i + 1].Key) / 2f : turns[i].Key);
            }
            return yaw;
        }

        // skip - угол, которому не верим: он получается из соседних стен. -1 - верим всем.
        private static List<PlanPoint> Straighten(IList<PlanPoint> corners, int skip, out float yaw)
        {
            yaw = CommonYaw(corners, skip);
            var pts = new List<PlanPoint>();
            foreach (PlanPoint p in corners) pts.Add(RoomAlignment.Rotate(p, yaw));

            // Лишний угол посреди прямой стены убираем.
            for (int i = 0; skip < 0 && i < pts.Count && pts.Count > 3;)
            {
                PlanPoint a = pts[(i + pts.Count - 1) % pts.Count], b = pts[i], c = pts[(i + 1) % pts.Count];
                Dir d = Direction(a, b);
                bool forward = (b.X - a.X) * (c.X - b.X) + (b.Z - a.Z) * (c.Z - b.Z) > 0f;
                if (d != Dir.Slanted && d == Direction(b, c) && forward) { pts.RemoveAt(i); i = 0; }
                else i++;
            }

            var result = new List<PlanPoint>();
            int n = pts.Count;
            Func<int, int, float, float, float> line = (p, q, u, v) => p == skip ? v : q == skip ? u : (u + v) / 2f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + n - 1) % n, k = (i + 1) % n;
                PlanPoint a = pts[j], b = pts[i], c = pts[k];
                float x = b.X, z = b.Z;
                Dir before = Direction(a, b), after = Direction(b, c);
                if (before == Dir.Along) z = line(j, i, a.Z, b.Z);
                if (before == Dir.Across) x = line(j, i, a.X, b.X);
                if (after == Dir.Along) z = line(i, k, b.Z, c.Z);
                if (after == Dir.Across) x = line(i, k, b.X, c.X);
                result.Add(new PlanPoint(x, z));
            }
            return result;
        }

        /// <summary>То же, но комната остаётся на своём месте. Если выпрямить не получилось, углы возвращаются как были.</summary>
        public static List<PlanPoint> Tidy(IList<PlanPoint> corners)
        {
            int wrong;
            float miss;
            return Tidy(corners, out wrong, out miss);
        }

        /// <summary>
        /// Если один угол не сошёлся с остальными, контур строится по остальным. Так бывает, когда угол закрыт мебелью:
        /// крестик попадает на стену над ней, а отметка - на пол дальше стены. wrong - номер такого угла или -1, miss - ошибка, м.
        /// </summary>
        public static List<PlanPoint> Tidy(IList<PlanPoint> corners, out int wrong, out float miss)
        {
            wrong = -1;
            miss = 0f;
            float yaw;
            List<PlanPoint> best = Back(Straighten(corners, out yaw), yaw);
            if (best.Count == corners.Count && corners.Count >= 4 && Worst(corners, best, -1) > OffCorner)
            {
                float least = GoodCorner;
                for (int k = 0; k < corners.Count; k++)
                {
                    List<PlanPoint> r = Back(Straighten(corners, k, out yaw), yaw);
                    float others = Worst(corners, r, k);
                    if (others >= least || Problem(r) != null) continue;
                    least = others;
                    best = r;
                    wrong = k;
                    miss = PlanGeometry.Dist(corners[k].X, corners[k].Z, r[k].X, r[k].Z);
                }
            }
            return Problem(best) != null ? new List<PlanPoint>(corners) : best;
        }

        private static List<PlanPoint> Back(List<PlanPoint> shape, float yaw) { return shape.ConvertAll(p => RoomAlignment.Rotate(p, -yaw)); }

        private static float Worst(IList<PlanPoint> marked, IList<PlanPoint> shape, int skip)
        {
            float worst = 0f;
            for (int i = 0; i < marked.Count; i++)
                if (i != skip) worst = Math.Max(worst, PlanGeometry.Dist(marked[i].X, marked[i].Z, shape[i].X, shape[i].Z));
            return worst;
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

        /// <summary>
        /// На какой угол показывает человек, если комната немного съехала. Одного расстояния мало: важнее, в какую сторону
        /// он смотрит, потому что поворот сбивается меньше, чем место. except - угол, который не предлагать. Возвращает номер угла.
        /// </summary>
        public static int CornerInView(IList<PlanPoint> shape, PlanPoint viewer, PlanPoint aim, int except = -1)
        {
            const float metersPerRightAngle = 3f;
            bool positive = RoomDimensions.SignedArea(shape) >= 0f;
            float lookX = aim.X - viewer.X, lookZ = aim.Z - viewer.Z;
            int best = 0, n = shape.Count;
            float bestScore = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (i == except) continue;
                PlanPoint a = shape[(i + n - 1) % n], b = shape[i], c = shape[(i + 1) % n];
                float l1 = Math.Max(1e-4f, PlanGeometry.Dist(a.X, a.Z, b.X, b.Z)), l2 = Math.Max(1e-4f, PlanGeometry.Dist(b.X, b.Z, c.X, c.Z));
                float x1 = (b.X - a.X) / l1, z1 = (b.Z - a.Z) / l1, x2 = (c.X - b.X) / l2, z2 = (c.Z - b.Z) / l2;
                float outX = z1 + z2, outZ = -x1 - x2;   // из комнаты в угол
                if (!positive) { outX = -outX; outZ = -outZ; }
                double angle = Math.Abs(Math.Atan2(lookX * outZ - lookZ * outX, lookX * outX + lookZ * outZ));
                float score = PlanGeometry.Dist(aim.X, aim.Z, b.X, b.Z) + metersPerRightAngle * (float)(angle / (Math.PI / 2.0));
                if (score >= bestScore) continue;
                bestScore = score;
                best = i;
            }
            return best;
        }
    }
}
