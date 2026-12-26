// Измерение в предпросмотре (B-14, FR-109): режим «Измерить», точки и линия с подписью в сцене, раздел меню
// с результатом и быстрыми размерами комнаты. Расчёты и состояние инструмента - в MeasureTool и RoomDimensions
// (сборка ProjectData, без Unity). Точку ставит XR-надстройка (XrEditorBridge): луч контроллера + триггер
// в режиме измерения вызывает MeasureAt с точкой попадания луча.
// Измерения не меняют проект и не попадают в историю отмены.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private static readonly Color MeasureColor = new Color(1f, 0.45f, 0.1f);   // оранжевый: не путать с жёлтым выбором

        private readonly MeasureTool _measure = new MeasureTool();
        private GameObject _measureRoot;
        private Transform _measureLabel;

        /// <summary>Инструмент измерения: включён ли режим, точки, результат.</summary>
        public MeasureTool Measure { get { return _measure; } }

        /// <summary>
        /// Ставит точку измерения в месте попадания луча (мировые координаты). Возвращает false, если режим выключен.
        /// </summary>
        public bool MeasureAt(Vector3 worldPoint)
        {
            if (!_measure.Active || _projects == null || _projects.Current == null) return false;
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            MeasureResult r = _measure.AddPoint(_projects.Current, new Vec3(local.x, local.y, local.z));
            string snap = _measure.LastSnap != null ? " (притянуто: " + _measure.LastSnap + ")" : "";
            _status = r != null
                ? "Расстояние: " + r.Describe() + snap + "."
                : "Первая точка поставлена" + snap + ". Нажмите триггер на второй точке.";
            return true;
        }

        private void ToggleMeasure()
        {
            _measure.Toggle();
            _status = _measure.Active
                ? "Режим измерения включён: луч ставит точки, предметы не двигаются. " + _measure.Hint()
                : "Режим измерения выключен.";
        }

        // ---------- меню ----------

        private void AddMeasureSection(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Button(_measure.Active ? "Измерить: ВКЛ (нажмите, чтобы выключить)" : "Измерить расстояние", ToggleMeasure, true, _measure.Active));
            m.Add(MenuBlock.Label(_measure.Active
                ? _measure.Hint() + " Пока режим включён, луч не выбирает и не двигает предметы."
                : "Включите режим и поставьте лучом две точки: на полу, стене, потолке или предмете."));
            m.Add(MenuBlock.Check("Притягивать к углам комнаты (ближе " + Mathf.RoundToInt(_measure.SnapRadius * 100f) + " см)",
                _measure.SnapToCorners, () => _measure.SnapToCorners = !_measure.SnapToCorners));

            if (_measure.Last != null)
                m.Add(MenuBlock.Status("Расстояние: " + _measure.Last.Describe()));
            if (_measure.History.Count > 1)
            {
                var earlier = new List<string>();
                for (int i = _measure.History.Count - 2; i >= 0; i--) earlier.Add(Measurement.Format(_measure.History[i].Distance));
                m.Add(MenuBlock.Label("Предыдущие: " + string.Join(", ", earlier)));
            }
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Убрать первую точку", _measure.CancelPoint, _measure.FirstPoint != null),
                MenuBlock.Button("Очистить измерения", _measure.Clear, _measure.Last != null || _measure.FirstPoint != null)));

            Project p = _projects != null ? _projects.Current : null;
            RoomDimensions d = p != null && p.Rooms.Count > 0 ? RoomDimensions.Compute(p, p.Rooms[0]) : null;
            m.Add(MenuBlock.Space());
            if (d == null)
            {
                m.Add(MenuBlock.Label("Размеры комнаты: нет помещения."));
                return;
            }
            m.Add(MenuBlock.Label("Размеры комнаты (в чистоте, от стены до стены): " + d.Summary()));
            m.Add(MenuBlock.Label("Площадь пола: " + Measurement.FormatArea(d.FloorArea)
                                  + "   Периметр: " + Measurement.Format(d.Perimeter)
                                  + "   Объём: " + d.Volume.ToString("0.0").Replace('.', ',') + " м³"));
            var sides = new List<string>();
            foreach (float len in d.SideLengths) sides.Add(Measurement.Format(len).Replace(" м", ""));
            m.Add(MenuBlock.Label("Длины стен по порядку: " + string.Join(" / ", sides) + " м"));
            m.Add(MenuBlock.Label("По осям стен: " + Measurement.Format(d.AxisWidth).Replace(" м", "") + " × " + Measurement.Format(d.AxisDepth)));
        }

        // ---------- рисование точек и линии ----------

        private void OnMeasureChanged()
        {
            if (_measureRoot != null) Destroy(_measureRoot);
            _measureRoot = null;
            _measureLabel = null;
            if (_measure.FirstPoint == null && _measure.Last == null) return;

            _measureRoot = new GameObject("Измерение");
            _measureRoot.transform.SetParent(transform, false);

            if (_measure.Last != null)
            {
                Vector3 a = ToVector(_measure.Last.A);
                Vector3 b = ToVector(_measure.Last.B);
                MeasureDot(a);
                MeasureDot(b);
                MeasureLine(a, b);
                _measureLabel = MeasureText(_measure.Last.Describe(), (a + b) / 2f + Vector3.up * 0.12f);
            }
            if (_measure.FirstPoint != null)
                MeasureDot(ToVector(_measure.FirstPoint.Value));
        }

        // Подпись всегда повёрнута к пользователю.
        private void LateUpdate()
        {
            if (_measureLabel == null) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 away = _measureLabel.position - cam.transform.position;
            if (away.sqrMagnitude > 0.0001f) _measureLabel.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        private static Vector3 ToVector(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        // Точки и линия без коллайдеров: не мешают лучу ставить следующие точки.
        private void MeasureDot(Vector3 local)
        {
            GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "Точка";
            DestroyImmediate(dot.GetComponent<Collider>());
            dot.transform.SetParent(_measureRoot.transform, false);
            dot.transform.localPosition = local;
            dot.transform.localScale = Vector3.one * 0.06f;
            ContentLibrary.Paint(dot.GetComponent<Renderer>(), MeasureColor);
        }

        private void MeasureLine(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 0.001f) return;
            GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name = "Линия";
            DestroyImmediate(line.GetComponent<Collider>());
            line.transform.SetParent(_measureRoot.transform, false);
            line.transform.localPosition = (a + b) / 2f;
            line.transform.localRotation = Quaternion.LookRotation(d / len, Mathf.Abs(d.y) > 0.99f * len ? Vector3.forward : Vector3.up);
            line.transform.localScale = new Vector3(0.015f, 0.015f, len);
            ContentLibrary.Paint(line.GetComponent<Renderer>(), MeasureColor);
        }

        private Transform MeasureText(string text, Vector3 local)
        {
            var go = new GameObject("Подпись");
            go.transform.SetParent(_measureRoot.transform, false);
            go.transform.localPosition = local;
            TextMesh mesh = go.AddComponent<TextMesh>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            mesh.text = text;
            mesh.fontSize = 64;
            mesh.characterSize = 0.01f;   // высота букв около 6 см
            mesh.anchor = TextAnchor.LowerCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = MeasureColor;
            return go.transform;
        }
    }
}
