// Измерение (B-14, FR-109): расстояние между двумя точками.
// Здесь только расчёты и состояние инструмента, без Unity: точки приходят из сцены (луч контроллера в VR,
// касание экрана на Android) уже в координатах проекта, метры, ось Y вверх.
// Точку рядом с углом комнаты можно «притянуть» к самому углу (внутреннему, на уровне пола или потолка):
// так результат не зависит от того, насколько точно пользователь попал лучом в угол, и его можно сравнить
// с контрольным измерением рулеткой.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace XrInterior.ProjectData
{
    /// <summary>Одно готовое измерение: две точки и расстояния между ними.</summary>
    public sealed class MeasureResult
    {
        public Vec3 A { get; private set; }
        public Vec3 B { get; private set; }
        /// <summary>Расстояние по прямой, метры.</summary>
        public float Distance { get; private set; }
        /// <summary>Расстояние в плане (без учёта высоты), метры.</summary>
        public float Horizontal { get; private set; }
        /// <summary>Разница высот, метры (всегда не меньше 0).</summary>
        public float Vertical { get; private set; }

        public MeasureResult(Vec3 a, Vec3 b)
        {
            A = a;
            B = b;
            Distance = Measurement.Distance(a, b);
            Horizontal = Measurement.HorizontalDistance(a, b);
            Vertical = Measurement.VerticalDistance(a, b);
        }

        /// <summary>Подпись для меню и метки в сцене: «2,35 м (по полу 2,00 м, по высоте 1,23 м)».</summary>
        public string Describe()
        {
            string text = Measurement.Format(Distance);
            bool sloped = Horizontal >= Measurement.DisplayStep && Vertical >= Measurement.DisplayStep;
            if (sloped)
                text += " (по горизонтали " + Measurement.Format(Horizontal) + ", по высоте " + Measurement.Format(Vertical) + ")";
            return text;
        }
    }

    public static class Measurement
    {
        /// <summary>Радиус притяжения к углу комнаты по умолчанию, метры.</summary>
        public const float DefaultSnapRadius = 0.10f;

        /// <summary>Точность показа: сантиметры.</summary>
        public const float DisplayStep = 0.01f;

        public static float Distance(Vec3 a, Vec3 b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static float HorizontalDistance(Vec3 a, Vec3 b)
        {
            return PlanGeometry.Dist(a.X, a.Z, b.X, b.Z);
        }

        public static float VerticalDistance(Vec3 a, Vec3 b)
        {
            return Math.Abs(b.Y - a.Y);
        }

        /// <summary>Метры с точностью до сантиметра и запятой: 2.345 → «2,35 м» (одинаково на любом языке системы).</summary>
        public static string Format(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters)) return "—";
            double rounded = Math.Round(meters, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " м";
        }

        /// <summary>Площадь: «47,96 м²».</summary>
        public static string FormatArea(float squareMeters)
        {
            double rounded = Math.Round(squareMeters, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " м²";
        }

        /// <summary>
        /// Притягивает точку к ближайшему внутреннему углу помещения (на уровне пола или потолка), если угол ближе radius.
        /// snappedTo - подпись угла («угол 2, пол») или null, если точка осталась как есть.
        /// </summary>
        public static Vec3 SnapToCorner(Project project, Vec3 point, float radius, out string snappedTo)
        {
            snappedTo = null;
            if (project == null || radius <= 0f) return point;

            float best = radius;
            Vec3 result = point;
            foreach (Room room in project.Rooms)
            {
                RoomDimensions dims = RoomDimensions.Compute(project, room);
                if (dims == null) continue;
                for (int i = 0; i < dims.InnerBoundary.Count; i++)
                {
                    PlanPoint c = dims.InnerBoundary[i];
                    for (int level = 0; level < 2; level++)
                    {
                        float y = level == 0 ? room.Elevation : room.Elevation + room.Height;
                        var corner = new Vec3(c.X, y, c.Z);
                        float d = Distance(point, corner);
                        if (d > best) continue;
                        best = d;
                        result = corner;
                        snappedTo = "угол " + (i + 1) + (level == 0 ? ", пол" : ", потолок");
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Инструмент «Измерить»: первая точка, вторая точка, результат. Третья точка начинает новое измерение.
    /// Последние измерения хранятся в истории (только на время работы, в файл проекта не пишутся).
    /// </summary>
    public sealed class MeasureTool
    {
        public const int HistoryLimit = 5;

        private readonly List<MeasureResult> _history = new List<MeasureResult>();

        /// <summary>Включён ли режим измерения (в нём луч ставит точки, а не выбирает и не двигает предметы).</summary>
        public bool Active { get; private set; }

        /// <summary>Притягивать точки к углам комнаты.</summary>
        public bool SnapToCorners { get; set; } = true;

        public float SnapRadius { get; set; } = Measurement.DefaultSnapRadius;

        /// <summary>Первая точка текущего измерения; null - ждём первую точку.</summary>
        public Vec3? FirstPoint { get; private set; }

        /// <summary>Последнее законченное измерение; null - ещё нет.</summary>
        public MeasureResult Last { get; private set; }

        /// <summary>Законченные измерения, последнее в конце.</summary>
        public IReadOnlyList<MeasureResult> History { get { return _history; } }

        /// <summary>Подпись угла, к которому притянута последняя точка; null - не притянута.</summary>
        public string LastSnap { get; private set; }

        /// <summary>Вызывается при любом изменении (точка, результат, сброс, вкл/выкл).</summary>
        public event Action Changed;

        public void SetActive(bool active)
        {
            if (Active == active) return;
            Active = active;
            FirstPoint = null;
            LastSnap = null;
            Notify();
        }

        public void Toggle() { SetActive(!Active); }

        /// <summary>
        /// Ставит точку (координаты проекта). Возвращает готовое измерение, если это была вторая точка, иначе null.
        /// В выключенном режиме ничего не делает и возвращает null.
        /// </summary>
        public MeasureResult AddPoint(Project project, Vec3 point)
        {
            if (!Active) return null;

            string snap = null;
            if (SnapToCorners) point = Measurement.SnapToCorner(project, point, SnapRadius, out snap);
            LastSnap = snap;

            if (FirstPoint == null)
            {
                FirstPoint = point;
                Notify();
                return null;
            }

            var result = new MeasureResult(FirstPoint.Value, point);
            FirstPoint = null;
            Last = result;
            _history.Add(result);
            if (_history.Count > HistoryLimit) _history.RemoveAt(0);
            Notify();
            return result;
        }

        /// <summary>Убирает поставленную первую точку (начать измерение заново).</summary>
        public void CancelPoint()
        {
            if (FirstPoint == null) return;
            FirstPoint = null;
            LastSnap = null;
            Notify();
        }

        /// <summary>Стирает точку, результат и историю. Режим (вкл/выкл) не меняется.</summary>
        public void Clear()
        {
            FirstPoint = null;
            Last = null;
            LastSnap = null;
            _history.Clear();
            Notify();
        }

        /// <summary>Что делать дальше: подсказка для меню.</summary>
        public string Hint()
        {
            if (!Active) return "Измерение выключено.";
            return FirstPoint == null
                ? "Наведите луч и нажмите триггер: первая точка."
                : "Первая точка поставлена. Нажмите триггер на второй точке.";
        }

        private void Notify()
        {
            Action handler = Changed;
            if (handler != null) handler();
        }
    }
}
