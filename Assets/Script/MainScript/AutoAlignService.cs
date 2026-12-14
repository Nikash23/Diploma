using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using XRInterior.Contracts;
using XRInterior.Reality;

namespace XRInterior.Alignment
{
    /// <summary>Результат автосовмещения (A-08).</summary>
    public struct AutoAlignResult
    {
        public bool Applied;           // проект поставлен (чистовое или черновое положение)
        public bool NeedsCalibration;  // качество ниже порога: предложить ручную калибровку (A-05)
        public float Quality;          // 0..100
        public float RotationY;        // градусы, как в AlignmentService
        public Vector3 Offset;         // позиция ProjectRoot
        public float Coverage;         // доля длины стен скана, совпавшая со стенами проекта (0..1)
        public float MeanError;        // среднее отклонение совпавших стен, м
        public string Message;         // текст для пользователя (для меню C)
    }

    /// <summary>
    /// Автосовмещение проекта со сканом комнаты (A-08, часть FR-213). Владелец: разработчик A.
    /// 1) Угол стен скана по модулю 90°, четыре стартовых поворота (0, 90, 180, 270° от него).
    /// 2) Для каждого поворота: перебор сдвига по сетке, затем уточнение поворота и сдвига
    ///    (ICP «точка стены скана к стене проекта»).
    /// 3) Оценка качества 0..100. Ниже порога предлагается ручная калибровка (A-05),
    ///    проект при этом ставится в найденное положение как черновик (можно поправить стиками).
    /// Сопоставление идёт от стен скана к стенам проекта: стена проекта, которой нет в скане,
    /// не штрафуется; лишние стены скана отбрасываются как выбросы.
    /// Вариант отбрасывается, если дверь скана не лежит на стене проекта.
    /// Применение: AlignmentService.ApplyRestored (поворот вокруг начала проекта).
    /// </summary>
    public class AutoAlignService : MonoBehaviour
    {
        [Header("Ссылки")]
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private RealityService reality;
        [SerializeField] private ProjectOutline outline;

        [Header("Решение")]
        [Tooltip("Ниже этого качества предлагается ручная калибровка (A-05)")]
        [SerializeField] private float qualityThreshold = 70f;
        [Tooltip("При низком качестве всё равно поставить проект в найденное положение как черновик")]
        [SerializeField] private bool applyDraftWhenLow = true;

        [Header("Параметры расчёта (м, градусы)")]
        [SerializeField] private float sampleStep = 0.05f;
        [SerializeField] private float coarseStep = 0.25f;
        [SerializeField] private float gridStep = 0.20f;
        [SerializeField] private float gridGate = 0.25f;
        [SerializeField] private float inlierGate = 0.20f;
        [SerializeField] private float maxWallAngle = 20f;
        [SerializeField] private float errorForZeroQuality = 0.15f;
        [SerializeField] private float coverageForFullQuality = 0.60f;
        [SerializeField] private float ambiguityMargin = 0.30f;
        [SerializeField] private float doorTolerance = 0.30f;
        [SerializeField] private int icpIterations = 40;

        public bool IsRunning { get; private set; }
        public AutoAlignResult Last { get; private set; }
        public event Action<AutoAlignResult> AutoAlignFinished;

        private struct Seg
        {
            public Vector2 A, B, U, N;
            public float Len;
        }

        private struct Sample
        {
            public Vector2 P, N;
            public float W;
        }

        private class Hypothesis
        {
            public int StartDeg;
            public float Th;          // поворот скан -> проект (математический, радианы)
            public Vector2 T;         // сдвиг скан -> проект
            public float Coverage;
            public float MeanError = 9f;
            public float Score;
            public bool DoorOk = true;
        }

        // ------------------------------------------------------------------
        // Запуск
        // ------------------------------------------------------------------

        /// <summary>Запустить автосовмещение. Результат придёт событием AutoAlignFinished.</summary>
        public void Run()
        {
            if (IsRunning)
            {
                Debug.LogWarning("[AutoAlign] already running");
                return;
            }
            StartCoroutine(RunRoutine());
        }

        private IEnumerator RunRoutine()
        {
            IsRunning = true;
            float startTime = Time.realtimeSinceStartup;
            var result = new AutoAlignResult { NeedsCalibration = true };

            // 1. Данные
            var proj = new List<Seg>();
            var scanWalls = new List<Seg>();
            var doors = new List<Vector2>();
            string error = CollectData(proj, scanWalls, doors);
            if (error != null)
            {
                Finish(result, error, "Автосовмещение невозможно: нет данных скана или контура. Выполните ручную калибровку.");
                yield break;
            }

            float scanLength = 0f;
            foreach (var w in scanWalls) scanLength += w.Len;
            Debug.Log($"[AutoAlign] start: project walls {proj.Count}, scan walls {scanWalls.Count} ({scanLength:F2} m), doors {doors.Count}");

            var fine = SampleWalls(scanWalls, sampleStep);
            var coarse = SampleWalls(scanWalls, coarseStep);
            float baseTh = DominantAngle(proj) - DominantAngle(scanWalls);
            Debug.Log($"[AutoAlign] scan wall angle (mod 90): {DominantAngle(scanWalls) * Mathf.Rad2Deg:F2} deg");
            yield return null;

            // 2. Четыре стартовых поворота
            var hyps = new List<Hypothesis>();
            for (int k = 0; k < 4; k++)
            {
                float th0 = baseTh + k * Mathf.PI * 0.5f;
                Vector2 t0 = GridSearch(coarse, proj, th0);
                Hypothesis h = Refine(fine, proj, th0, t0);
                h.StartDeg = k * 90;
                Evaluate(h, fine, proj, doors);
                hyps.Add(h);
                Debug.Log($"[AutoAlign] start {h.StartDeg,3}: rotY {Mathf.DeltaAngle(0f, h.Th * Mathf.Rad2Deg):F2}, " +
                          $"coverage {h.Coverage * 100f:F1}%, mean error {h.MeanError * 100f:F1} cm, " +
                          $"door {(h.DoorOk ? "on wall" : "OFF WALL (rejected)")}, score {h.Score:F3}");
                yield return null;
            }

            // 3. Выбор и качество
            hyps.Sort((a, b) => b.Score.CompareTo(a.Score));
            Hypothesis best = hyps[0];
            float second = hyps[1].Score;
            if (best.Score <= 0f)
            {
                Finish(result, "no hypothesis matched", "Не удалось совместить: стены скана не совпали с проектом. Выполните ручную калибровку.");
                yield break;
            }

            float fit = Mathf.Clamp01(1f - best.MeanError / errorForZeroQuality);
            float cover = Mathf.Clamp01(best.Coverage / coverageForFullQuality);
            float unique = Mathf.Clamp01((1f - second / best.Score) / ambiguityMargin);
            float quality = 100f * fit * cover * unique;
            Debug.Log($"[AutoAlign] best start {best.StartDeg}: fit {fit:F2} x coverage {cover:F2} x uniqueness {unique:F2} " +
                      $"(2nd/1st {second / best.Score:F2}) => quality {quality:F0} (threshold {qualityThreshold:F0})");

            // 4. Перевод в позу ProjectRoot.
            // Найдено: проект = R(th)·скан + t. Нужно: мир = Offset + Euler(0, rotY, 0)·проект.
            // Euler(0, a, 0) в плоскости (x, z) = математический поворот на -a, поэтому rotY = th,
            // Offset = -R(-th)·t.
            float c = Mathf.Cos(best.Th), s = Mathf.Sin(best.Th);
            Vector2 w2 = new Vector2(-(c * best.T.x + s * best.T.y), -(-s * best.T.x + c * best.T.y));
            float rotY = Mathf.DeltaAngle(0f, best.Th * Mathf.Rad2Deg);
            Vector3 offset = new Vector3(w2.x, reality.FloorY, w2.y);

            bool good = quality >= qualityThreshold;
            result.Quality = quality;
            result.RotationY = rotY;
            result.Offset = offset;
            result.Coverage = best.Coverage;
            result.MeanError = best.MeanError;
            result.NeedsCalibration = !good;

            if (good || applyDraftWhenLow)
            {
                alignment.ApplyRestored(offset, rotY, quality, "");
                result.Applied = true;
                LogCorners(offset, rotY);
            }

            string message = good
                ? $"Проект совмещён автоматически. Качество {quality:F0} из 100."
                : (result.Applied
                    ? $"Качество совмещения низкое ({quality:F0} из 100). Проект поставлен приблизительно: поправьте его или выполните ручную калибровку."
                    : $"Качество совмещения низкое ({quality:F0} из 100). Выполните ручную калибровку.");

            string reason = (good ? "OK" : "LOW QUALITY, manual calibration suggested") +
                            $", applied {result.Applied}, offset {offset.ToString("F3")}, rotY {rotY:F2}, " +
                            $"time {(Time.realtimeSinceStartup - startTime) * 1000f:F0} ms";
            Finish(result, reason, message);
        }

        private void Finish(AutoAlignResult r, string logReason, string message)
        {
            r.Message = message;
            Last = r;
            IsRunning = false;
            Debug.Log($"[AutoAlign] RESULT: {logReason}; quality {r.Quality:F0}, needs calibration {r.NeedsCalibration}");
            AutoAlignFinished?.Invoke(r);
        }

        // ------------------------------------------------------------------
        // Данные
        // ------------------------------------------------------------------

        private string CollectData(List<Seg> proj, List<Seg> scan, List<Vector2> doors)
        {
            if (alignment == null || reality == null || outline == null)
                return "references not set (Alignment, Reality, Outline)";

            IReadOnlyList<Vector2> corners = outline.Corners;
            if (corners == null || corners.Count < 3)
                return "project outline has less than 3 corners";
            for (int i = 0; i < corners.Count; i++)
            {
                Seg g = MakeSeg(corners[i], corners[(i + 1) % corners.Count]);
                if (g.Len > 1e-3f) proj.Add(g);
            }

            IReadOnlyList<RealPlane> planes = reality.GetPlanes();
            if (planes == null || planes.Count == 0)
                return "scan not loaded (no planes)";

            foreach (RealPlane pl in planes)
            {
                if (pl.Type == RealSurfaceType.Wall)
                {
                    Vector3 right = pl.Rotation * Vector3.right;
                    Vector3 a = pl.Center - right * (pl.Size.x * 0.5f);
                    Vector3 b = pl.Center + right * (pl.Size.x * 0.5f);
                    Seg g = MakeSeg(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                    if (g.Len > 1e-3f) scan.Add(g);
                }
                else if (pl.Type == RealSurfaceType.Door)
                {
                    doors.Add(new Vector2(pl.Center.x, pl.Center.z));
                }
            }

            if (scan.Count < 2)
                return $"too few scan walls: {scan.Count}";
            return null;
        }

        private static Seg MakeSeg(Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            Vector2 u = len > 1e-6f ? d / len : Vector2.right;
            return new Seg { A = a, B = b, U = u, N = new Vector2(-u.y, u.x), Len = len };
        }

        private static List<Sample> SampleWalls(List<Seg> walls, float step)
        {
            var list = new List<Sample>();
            foreach (Seg g in walls)
            {
                int n = Mathf.Max(1, (int)(g.Len / step));
                float w = g.Len / n;
                for (int i = 0; i < n; i++)
                {
                    float t = (i + 0.5f) / n;
                    list.Add(new Sample { P = g.A + (g.B - g.A) * t, N = g.N, W = w });
                }
            }
            return list;
        }

        /// <summary>Преобладающее направление стен по модулю 90° (вес = длина), радианы.</summary>
        private static float DominantAngle(List<Seg> walls)
        {
            double sx = 0, cx = 0;
            foreach (Seg g in walls)
            {
                double ang = Math.Atan2(g.U.y, g.U.x);
                sx += g.Len * Math.Sin(4 * ang);
                cx += g.Len * Math.Cos(4 * ang);
            }
            return (float)(Math.Atan2(sx, cx) / 4.0);
        }

        // ------------------------------------------------------------------
        // Расчёт
        // ------------------------------------------------------------------

        private static Vector2 Rot(Vector2 v, float c, float s)
        {
            return new Vector2(c * v.x - s * v.y, s * v.x + c * v.y);
        }

        private static Vector2 Closest(Seg g, Vector2 p)
        {
            float t = Mathf.Clamp(Vector2.Dot(p - g.A, g.U), 0f, g.Len);
            return g.A + g.U * t;
        }

        private static float NearestAnySqr(Vector2 q, List<Seg> proj)
        {
            float best = float.MaxValue;
            foreach (Seg g in proj)
            {
                float d = (q - Closest(g, q)).sqrMagnitude;
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>Ближайшая стена проекта, почти параллельная стене скана.</summary>
        private static bool NearestParallel(Vector2 q, Vector2 nq, List<Seg> proj, float cosMin,
                                            out float dist, out Vector2 closest, out Vector2 normal)
        {
            dist = float.MaxValue;
            closest = Vector2.zero;
            normal = Vector2.zero;
            bool found = false;
            foreach (Seg g in proj)
            {
                if (Mathf.Abs(Vector2.Dot(g.N, nq)) < cosMin) continue;
                Vector2 cp = Closest(g, q);
                float d = (q - cp).magnitude;
                if (d < dist)
                {
                    dist = d;
                    closest = cp;
                    normal = g.N;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Перебор сдвига по сетке при заданном повороте: сколько точек скана легло на стены.</summary>
        private Vector2 GridSearch(List<Sample> coarse, List<Seg> proj, float th)
        {
            float c = Mathf.Cos(th), s = Mathf.Sin(th);
            var rotated = new Vector2[coarse.Count];
            Vector2 mean = Vector2.zero;
            for (int i = 0; i < coarse.Count; i++)
            {
                rotated[i] = Rot(coarse[i].P, c, s);
                mean += rotated[i];
            }
            mean /= Mathf.Max(1, rotated.Length);

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            foreach (Seg g in proj)
            {
                min = Vector2.Min(min, Vector2.Min(g.A, g.B));
                max = Vector2.Max(max, Vector2.Max(g.A, g.B));
            }

            float gate2 = gridGate * gridGate;
            int bestCount = -1;
            Vector2 bestT = Vector2.zero;
            for (float x = min.x - 1f; x <= max.x + 1f + 1e-4f; x += gridStep)
            {
                for (float z = min.y - 1f; z <= max.y + 1f + 1e-4f; z += gridStep)
                {
                    Vector2 t = new Vector2(x, z) - mean;
                    int count = 0;
                    for (int i = 0; i < rotated.Length; i++)
                        if (NearestAnySqr(rotated[i] + t, proj) < gate2) count++;
                    if (count > bestCount)
                    {
                        bestCount = count;
                        bestT = t;
                    }
                }
            }
            return bestT;
        }

        /// <summary>Уточнение поворота и сдвига (ICP «точка к стене»), порог сопоставления сужается.</summary>
        private Hypothesis Refine(List<Sample> pts, List<Seg> proj, float th, Vector2 t)
        {
            float cosMin = Mathf.Cos(maxWallAngle * Mathf.Deg2Rad);
            for (int it = 0; it < icpIterations; it++)
            {
                float gate = it < 10 ? 1.0f : (it < 20 ? 0.4f : inlierGate);
                float c = Mathf.Cos(th), s = Mathf.Sin(th);
                var m = new double[3, 3];
                var v = new double[3];
                var row = new double[3];
                int used = 0;

                foreach (Sample p in pts)
                {
                    Vector2 q = Rot(p.P, c, s) + t;
                    Vector2 nq = Rot(p.N, c, s);
                    if (!NearestParallel(q, nq, proj, cosMin, out float dist, out Vector2 cp, out Vector2 pn)) continue;
                    if (dist > gate) continue;

                    double r = Vector2.Dot(q - cp, pn);
                    row[0] = -q.y * pn.x + q.x * pn.y;
                    row[1] = pn.x;
                    row[2] = pn.y;
                    for (int i = 0; i < 3; i++)
                    {
                        for (int j = 0; j < 3; j++) m[i, j] += p.W * row[i] * row[j];
                        v[i] += p.W * row[i] * (-r);
                    }
                    used++;
                }

                if (used < 6) break;
                for (int i = 0; i < 3; i++) m[i, i] += 1e-6;
                if (!Solve3(m, v, out double d0, out double d1, out double d2)) break;

                float dth = (float)d0;
                th += dth;
                t = Rot(t, Mathf.Cos(dth), Mathf.Sin(dth)) + new Vector2((float)d1, (float)d2);
                if (Math.Abs(d0) < 1e-6 && Math.Abs(d1) < 1e-5 && Math.Abs(d2) < 1e-5) break;
            }
            return new Hypothesis { Th = th, T = t };
        }

        private void Evaluate(Hypothesis h, List<Sample> pts, List<Seg> proj, List<Vector2> doors)
        {
            float cosMin = Mathf.Cos(maxWallAngle * Mathf.Deg2Rad);
            float c = Mathf.Cos(h.Th), s = Mathf.Sin(h.Th);
            double wAll = 0, wIn = 0, dSum = 0;
            foreach (Sample p in pts)
            {
                wAll += p.W;
                Vector2 q = Rot(p.P, c, s) + h.T;
                Vector2 nq = Rot(p.N, c, s);
                if (NearestParallel(q, nq, proj, cosMin, out float dist, out _, out _) && dist < inlierGate)
                {
                    wIn += p.W;
                    dSum += p.W * dist;
                }
            }
            h.Coverage = wAll > 0 ? (float)(wIn / wAll) : 0f;
            h.MeanError = wIn > 0 ? (float)(dSum / wIn) : 9f;
            h.Score = h.Coverage * Mathf.Max(0f, 1f - h.MeanError / inlierGate);

            foreach (Vector2 d in doors)
            {
                Vector2 dq = Rot(d, c, s) + h.T;
                if (Mathf.Sqrt(NearestAnySqr(dq, proj)) > doorTolerance) h.DoorOk = false;
            }
            if (!h.DoorOk) h.Score = 0f;
        }

        /// <summary>Решение системы 3x3 методом Гаусса.</summary>
        private static bool Solve3(double[,] a, double[] b, out double x0, out double x1, out double x2)
        {
            var m = new double[3, 4];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++) m[i, j] = a[i, j];
                m[i, 3] = b[i];
            }
            for (int col = 0; col < 3; col++)
            {
                int piv = col;
                for (int r = col + 1; r < 3; r++)
                    if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
                if (Math.Abs(m[piv, col]) < 1e-12)
                {
                    x0 = x1 = x2 = 0;
                    return false;
                }
                if (piv != col)
                    for (int j = 0; j < 4; j++)
                    {
                        double tmp = m[col, j];
                        m[col, j] = m[piv, j];
                        m[piv, j] = tmp;
                    }
                for (int r = 0; r < 3; r++)
                {
                    if (r == col) continue;
                    double f = m[r, col] / m[col, col];
                    for (int j = col; j < 4; j++) m[r, j] -= f * m[col, j];
                }
            }
            x0 = m[0, 3] / m[0, 0];
            x1 = m[1, 3] / m[1, 1];
            x2 = m[2, 3] / m[2, 2];
            return true;
        }

        private void LogCorners(Vector3 offset, float rotY)
        {
            Quaternion q = Quaternion.Euler(0f, rotY, 0f);
            IReadOnlyList<Vector2> corners = outline.Corners;
            for (int i = 0; i < corners.Count; i++)
            {
                Vector3 w = offset + q * new Vector3(corners[i].x, 0f, corners[i].y);
                Debug.Log($"[AutoAlign] project corner {i} ({corners[i].x:F2}; {corners[i].y:F2}) -> world ({w.x:F2}; {w.z:F2})");
            }
        }
    }
}