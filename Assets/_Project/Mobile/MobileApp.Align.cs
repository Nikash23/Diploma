// Точная установка в AR. Человек отмечает углы на настоящем полу, дальше два способа:
//  - «Под мою комнату»: все углы подряд, обходя комнату (Г-образная, с нишами, с выступами), а для прямоугольной
//    хватает двух углов и противоположной стены. В комнату встаёт столько мебели из проекта, сколько поместится
//    в настоящем размере. Потом отмечают дверь: по ней считаются проходы. Два режима для одной и той же комнаты:
//    «Максимум» (RoomFit) и «Удобно» (ComfortFit). Так показывают здание, которого ещё нет;
//  - «Совместить стену»: два угла. Стена проекта встаёт на такую же настоящую (RoomAlignment). Для построенных зданий.

using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Mobile
{
    public sealed partial class MobileApp
    {
        private enum Step { None, LeftCorner, RightCorner, Corner, FarWall, Door }

        private Step _step;
        private Vector3 _left;
        private float _measured;
        private readonly List<WallFit> _fits = new List<WallFit>();   // стены проекта, самая похожая первая
        private int _fit;
        private bool _realInFront = true, _skyInWindows = true;
        private readonly List<Vector3> _corners = new List<Vector3>();        // отмеченные углы комнаты
        private readonly List<GameObject> _cornerMarks = new List<GameObject>();   // по два на угол: точка и линия от прошлого
        private List<PlanPoint> _shape;         // комната, под которую подогнан проект
        private float _shapeY;                  // высота пола, на которой её отмечали
        private DoorSpot _door;                 // null - дверь не отметили
        private bool _comfort;                  // режим «Удобно»
        private readonly ComfortSettings _rules = new ComfortSettings();
        private Fits _found;                    // расстановки обоих режимов для этой комнаты
        private Task<Fits> _job;                // расчёт идёт в другом потоке, чтобы картинка с камеры не замирала
        private string _fitNote;
        private RoomFitResult _room;            // не null - проект стоит «под мою комнату»
        private string _alignMessage;
        private Text _live;            // надпись, которая меняется каждый кадр
        private GameObject _crosshair, _leftMark, _aimMark, _line;

        private void BuildCrosshair(Transform canvas)
        {
            RectTransform root = MobileUi.Rect("Прицел", canvas);   // в середине всего экрана, а не безопасной зоны: туда же смотрит луч
            root.sizeDelta = Vector2.zero;
            foreach (Vector2 size in new[] { new Vector2(90f, 6f), new Vector2(6f, 90f) })
            {
                RectTransform bar = MobileUi.Rect("Линия", root);
                bar.sizeDelta = size;
                var image = bar.gameObject.AddComponent<Image>();
                image.color = MobileUi.Accent;
                image.raycastTarget = false;
            }
            _crosshair = root.gameObject;
            _crosshair.SetActive(false);
        }

        private void StartAlign(bool forRoom)
        {
            _alignMessage = null;
            _job = null;
            if (_room != null) { _room = null; Draw(); }
            _adjusting = false;
            _panel = Panel.None;
            _fits.Clear();
            _ar.Lift();
            _step = forRoom ? Step.Corner : Step.LeftCorner;
            _crosshair.SetActive(true);
            RefreshBars();
        }

        private void StopAlign()
        {
            _step = Step.None;
            _live = null;
            if (_crosshair != null) _crosshair.SetActive(false);
            if (_leftMark != null) Destroy(_leftMark);
            foreach (GameObject mark in _cornerMarks) Destroy(mark);
            _cornerMarks.Clear();
            _corners.Clear();
            if (_aimMark != null) Destroy(_aimMark);
            if (_line != null) Destroy(_line);
        }

        private void CancelAlign()
        {
            StopAlign();
            RefreshBars();
        }

        private void MarkCorner()
        {
            Vector3 point;
            if (!_ar.TryAim(out point)) return;
            if (_step == Step.LeftCorner)
            {
                _left = point;
                _leftMark = Mark("Левый угол", PrimitiveType.Cylinder, new Vector3(0.10f, 0.004f, 0.10f));
                _leftMark.transform.position = point;
                _step = Step.RightCorner;
                RefreshBars();
                return;
            }
            if (_step == Step.Corner) { AddCorner(point); return; }
            if (_step == Step.Door) { MarkDoor(point); return; }
            if (_step == Step.FarWall)
            {
                PlanPoint left = Plan(_corners[0]), right = Plan(_corners[1]);
                RoomAlignment.FaceViewer(ref left, ref right, Plan(_ar.Camera.transform.position));
                float depth = RoomFit.Depth(left, right, Plan(point));
                if (depth >= 0.8f) UseRoom(RoomFit.Rectangle(left, right, depth));
                return;
            }
            Room room = _project.Rooms[0];
            Wall wall = _project.Walls.Find(w => w.RoomId == room.Id);
            _measured = Flat(point - _left).magnitude;
            if (_measured < 0.5f) return;   // нажали два раза в одном месте
            // Углы могли отметить справа налево: Fit сам разберётся, с какой стороны стены стоит человек.
            PlanPoint viewer = Plan(_ar.Camera.transform.position);
            _fits.Clear();
            _fits.AddRange(RoomAlignment.Fit(room.Boundary, wall != null ? wall.Thickness : 0f,
                Plan(_left), Plan(point), viewer));
            _fit = 0;
            StopAlign();
            if (_fits.Count > 0) { PutOnWall(); _adjusting = true; }   // сразу видно размеры и кнопку «Другая стена»
            RefreshBars();
        }

        private void PutOnWall()
        {
            WallFit f = _fits[_fit];
            _ar.PlaceAt(new Vector3(f.Shift.X, 0f, f.Shift.Z), f.Yaw, _project.Rooms[0].Elevation);
        }

        private void NextWall()
        {
            _fit = (_fit + 1) % _fits.Count;
            PutOnWall();
            RefreshBars();
        }

        // ---------- под мою комнату ----------

        private void AddCorner(Vector3 point)
        {
            if (_corners.Count > 0 && Flat(point - _corners[_corners.Count - 1]).magnitude < 0.15f) return;   // нажали два раза
            GameObject dot = Mark("Угол " + (_corners.Count + 1), PrimitiveType.Cylinder, new Vector3(0.10f, 0.004f, 0.10f));
            dot.transform.position = point;
            GameObject wall = Mark("Стена", PrimitiveType.Cube, Vector3.one);
            wall.SetActive(_corners.Count > 0);
            if (_corners.Count > 0) Stretch(wall, _corners[_corners.Count - 1], point);
            _cornerMarks.Add(dot);
            _cornerMarks.Add(wall);
            _corners.Add(point);
            _alignMessage = null;
            RefreshBars();
        }

        private void RemoveCorner()
        {
            if (_step == Step.FarWall) { _step = Step.Corner; RefreshBars(); return; }
            if (_corners.Count == 0) return;
            _corners.RemoveAt(_corners.Count - 1);
            for (int i = 0; i < 2; i++)
            {
                Destroy(_cornerMarks[_cornerMarks.Count - 1]);
                _cornerMarks.RemoveAt(_cornerMarks.Count - 1);
            }
            _alignMessage = null;
            RefreshBars();
        }

        private void FinishCorners()
        {
            var shape = new List<PlanPoint>();
            foreach (Vector3 c in _corners) shape.Add(Plan(c));
            _alignMessage = RoomShape.Problem(shape);
            if (_alignMessage != null) { RefreshBars(); return; }   // углы остаются, последний можно убрать и отметить заново
            UseRoom(shape);
        }

        private void UseRoom(List<PlanPoint> shape)
        {
            _shape = shape;
            _shapeY = _corners[0].y;
            _door = null;
            _comfort = false;
            AskDoor();
        }

        // Дверь отмечают после углов или позже, когда включают «Удобно».
        private void AskDoor()
        {
            StopAlign();
            _job = null;
            _room = null;
            _adjusting = false;
            _alignMessage = null;
            _panel = Panel.None;
            _ar.Lift();
            _step = Step.Door;
            _crosshair.SetActive(true);
            for (int i = 0; i < _shape.Count; i++)
            {
                PlanPoint a = _shape[i], b = _shape[(i + 1) % _shape.Count];
                GameObject wall = Mark("Стена", PrimitiveType.Cube, Vector3.one);
                Stretch(wall, new Vector3(a.X, _shapeY, a.Z), new Vector3(b.X, _shapeY, b.Z));
                _cornerMarks.Add(wall);
            }
            RefreshBars();
        }

        private void MarkDoor(Vector3 point)
        {
            DoorSpot spot = DoorSpot.Find(_shape, Plan(point), _rules);
            if (spot == null)
            {
                _alignMessage = "Ни перед одной стеной нет свободного места " + M(_rules.DoorWidth) + " × " + M(_rules.DoorDepth) + ".";
                RefreshBars();
                return;
            }
            _door = spot;
            StopAlign();
            FitRoom();
            RefreshBars();
        }

        private void SkipDoor()
        {
            if (_door == null) _comfort = false;   // без двери проходы считать неоткуда
            StopAlign();
            FitRoom();
            RefreshBars();
        }

        /// <summary>Что получилось в обоих режимах. reports - проверка по правилам «Удобно», null без двери.</summary>
        private sealed class Fits
        {
            public readonly List<RoomFitResult> Max = new List<RoomFitResult>(), Comfort = new List<RoomFitResult>();
            public readonly List<ComfortReport> MaxReports = new List<ComfortReport>(), ComfortReports = new List<ComfortReport>();
        }

        private void FitRoom()
        {
            Room room = _project.Rooms[0];
            var items = new List<FloorItem>();
            foreach (PlacedObject o in _project.Objects)
            {
                CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
                if (item == null || item.Placement != PlacementRule.Floor || StructureRules.IsStructure(o)) continue;
                items.Add(new FloorItem
                {
                    Id = o.Id, Kind = o.CatalogId, X = o.Position.X, Z = o.Position.Z, Yaw = o.Rotation.Y,
                    Width = Mathf.Abs(item.Size.X * o.Scale.X), Depth = Mathf.Abs(item.Size.Z * o.Scale.Z),
                    AgainstWall = item.AlignToWall && item.CategoryId != "tables", Flat = item.Size.Y * Mathf.Abs(o.Scale.Y) < 0.05f
                });
            }
            _floorItems = items.Count;
            RoomFit.PairSeats(items, i => CategoryOf(i) == "seating", i => CategoryOf(i) == "tables");

            _room = null;
            _adjusting = false;
            _fitNote = null;
            _alignMessage = "Считаю расстановку…";
            _ar.Lift();
            float yaw = RoomFit.StraightYaw(room.Boundary);
            List<PlanPoint> shape = _shape;
            DoorSpot door = _door;
            ComfortSettings rules = _rules;
            _job = Task.Run(() => Compute(items, yaw, shape, door, rules));   // внутри нет ничего из Unity
        }

        private static Fits Compute(List<FloorItem> items, float yaw, List<PlanPoint> shape, DoorSpot door, ComfortSettings rules)
        {
            var r = new Fits();
            foreach (RoomFitResult f in RoomFit.Find(items, yaw, shape))
            {
                r.Max.Add(f);
                r.MaxReports.Add(door == null ? null : ComfortCheck.Check(shape, door, ComfortCheck.InRoom(items, f), rules));
            }
            foreach (ComfortResult f in ComfortFit.Find(items, yaw, shape, door, rules))
            {
                r.Comfort.Add(f.Fit);
                r.ComfortReports.Add(f.Report);
            }
            return r;
        }

        // Расчёт закончился: показываем, как только телефон видит, где пол.
        private void UpdateJob()
        {
            if (_job == null || !_job.IsCompleted || (!_ar.CanPlace && !_job.IsFaulted)) return;
            Task<Fits> job = _job;
            _job = null;
            _alignMessage = null;
            if (job.IsFaulted)
            {
                Debug.LogException(job.Exception);
                _alignMessage = "Не получилось рассчитать расстановку. Отметьте комнату ещё раз.";
                RefreshBars();
                return;
            }
            _found = job.Result;
            ShowMode(_comfort);
        }

        private List<RoomFitResult> Rooms { get { return _comfort ? _found.Comfort : _found.Max; } }

        private void ShowMode(bool comfort)
        {
            if (comfort && _door == null) { _comfort = true; AskDoor(); return; }
            _comfort = comfort;
            _fitNote = null;
            if (comfort && _found.Comfort.Count == 0)
            {
                _comfort = false;
                _fitNote = "«Удобно»: по правилам сюда не входит ни один предмет. Показан «Максимум».";
            }
            _roomIndex = 0;
            if (Rooms.Count == 0)
            {
                _room = null;
                _ar.Lift();
                _alignMessage = "В это место не поместился ни один предмет. Отметьте место побольше.";
                RefreshBars();
                return;
            }
            _room = Rooms[0];
            if (_comfort && _found.ComfortReports[0].Workplaces == 0)
                _fitNote = "Рабочее место по правилам не входит: столу с креслом нужен проход и место, чтобы отодвинуть кресло.";
            Draw();
            PutInRoom();
            RefreshBars();
        }

        private int _roomIndex, _floorItems;

        private string CategoryOf(FloorItem i) { return _catalog.GetItem(i.Kind).CategoryId; }

        private void PutInRoom()
        {
            _ar.PlaceAt(new Vector3(_room.Shift.X, 0f, _room.Shift.Z), _room.Yaw, _project.Rooms[0].Elevation);
        }

        private void NextRoomFit()
        {
            _roomIndex = (_roomIndex + 1) % Rooms.Count;
            _room = Rooms[_roomIndex];
            Draw();
            PutInRoom();
            RefreshBars();
        }

        private void FillRoomRows()
        {
            ComfortReport report = (_comfort ? _found.ComfortReports : _found.MaxReports)[_roomIndex];
            string text = "Вошло предметов: " + _room.Items.Count + " из " + _floorItems;
            if (report != null && report.Workplaces > 0) text += ", рабочих мест: " + report.Workplaces;
            MobileUi.Label(_bottom, text, 36, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
            string passage = PassageText(report);
            if (passage != null)
                MobileUi.Label(_bottom, passage, 34, report.Unreachable > 0 ? Problem : MobileUi.Accent, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_fitNote != null) MobileUi.Label(_bottom, _fitNote, 34, Problem, FontStyle.Normal, TextAnchor.MiddleCenter);
            RectTransform row = MobileUi.Row(_bottom);
            MobileUi.Button(row, "Максимум", () => ShowMode(false), !_comfort);
            MobileUi.Button(row, "Удобно", () => ShowMode(true), _comfort);
            if (Rooms.Count > 1) MobileUi.Button(row, "Вариант " + (_roomIndex + 1) + " из " + Rooms.Count, NextRoomFit);
        }

        private string PassageText(ComfortReport r)
        {
            if (r == null || r.Workplaces == 0) return null;
            string lost = r.Unreachable > 0 ? "Не пройти к рабочим местам: " + r.Unreachable + " из " + r.Workplaces : null;
            if (r.Unreachable == r.Workplaces) return lost;
            string narrow = "Самый узкий проход " + (r.IsWide ? "шире 2 м" : M(r.NarrowestPassage));
            return lost == null ? narrow : lost + ". К остальным: " + M(r.NarrowestPassage);
        }

        private static PlanPoint Plan(Vector3 v) { return new PlanPoint(v.x, v.z); }

        // ---------- панели ----------

        private void FillAlignBar()
        {
            int n = _corners.Count;
            string hint = _step == Step.LeftCorner ? "Встаньте лицом к стене. Наведите крестик на её ЛЕВЫЙ угол, где стены сходятся с полом."
                : _step == Step.RightCorner ? "Теперь на ПРАВЫЙ угол той же стены. Идите медленно, телефон не опускайте."
                : _step == Step.Door ? "Теперь дверь: наведите крестик на пол под ней. Зелёный квадрат останется свободным."
                : _step == Step.FarWall ? "Повернитесь и наведите крестик на пол у ПРОТИВОПОЛОЖНОЙ стены, в любом месте."
                : n == 0 ? "Наведите крестик на любой угол комнаты, где стены сходятся с полом."
                : n == 1 ? "Теперь соседний угол. Идите вдоль стены медленно, телефон не опускайте."
                : n == 2 ? "Комната прямоугольная - нажмите кнопку ниже. Если есть ниши или она Г-образная, отмечайте углы дальше."
                : "Отмечайте все углы подряд, и ниши, и выступы. После последнего нажмите «Готово».";
            MobileUi.Label(_bottom, hint, 36, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(_alignMessage))
                MobileUi.Label(_bottom, _alignMessage, 36, Problem, FontStyle.Bold, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 40, MobileUi.Accent, FontStyle.Bold, TextAnchor.MiddleCenter);
            if (_step == Step.Corner && n == 2)
                MobileUi.Button(_bottom, "Комната прямоугольная", () => { _step = Step.FarWall; RefreshBars(); });
            if (_step == Step.Corner && n >= 4) MobileUi.Button(_bottom, "Готово, это все углы: " + n, FinishCorners);
            RectTransform row = MobileUi.Row(_bottom);
            if (_step == Step.Door)
            {
                MobileUi.Button(row, "Углы заново", () => StartAlign(true));
                MobileUi.Button(row, _door == null ? "Без двери" : "Отмена", SkipDoor);
                MobileUi.Button(row, "Отметить", MarkCorner, true);
                return;
            }
            MobileUi.Button(row, "Отмена", CancelAlign);
            if (n > 0) MobileUi.Button(row, "Шаг назад", RemoveCorner);
            MobileUi.Button(row, "Отметить", MarkCorner, true);
        }

        private static readonly Color Problem = new Color(1f, 0.62f, 0.35f);

        private void FillAdjustRows()
        {
            MobileUi.Label(_bottom, "Один палец поворачивает, два пальца двигают.", 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_fits.Count > 0)
            {
                float length = _fits[_fit].Length;
                bool same = Mathf.Abs(length - _measured) <= RoomAlignment.SameWall;
                MobileUi.Label(_bottom, "Стена в жизни " + M(_measured) + ", в проекте " + M(length) + (same ? "" : ". Это разные стены"),
                    34, same ? MobileUi.Accent : MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
                if (!RoomAlignment.Contains(_project.Rooms[0].Boundary, _fits[_fit], Plan(_ar.Camera.transform.position)))
                    MobileUi.Label(_bottom, "Вы стоите за пределами комнаты: она меньше вашей. Подойдите к отмеченной стене или нажмите «Войти внутрь».",
                        34, MobileUi.Accent, FontStyle.Normal, TextAnchor.MiddleCenter);
            }
            if (_room != null)
                MobileUi.Label(_bottom, ShapeText(), 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            RectTransform floor = MobileUi.Row(_bottom);
            MobileUi.Button(floor, "Пол ниже", () => _ar.MoveFloor(-0.02f));
            MobileUi.Button(floor, "Пол выше", () => _ar.MoveFloor(0.02f));
            if (_room == null) MobileUi.Button(floor, "Войти внутрь", StandInRoom);
            RectTransform wall = MobileUi.Row(_bottom);
            MobileUi.Button(wall, "Под мою комнату", () => StartAlign(true));
            if (_room != null)
            {
                MobileUi.Button(wall, _door == null ? "Отметить дверь" : "Другая дверь", AskDoor);
                MobileUi.Button(wall, "Войти внутрь", StandInRoom);
                return;
            }
            MobileUi.Button(wall, "Совместить стену", () => StartAlign(false));
            if (_fits.Count > 1) MobileUi.Button(wall, "Другая стена", NextWall);
        }

        private string ShapeText()
        {
            string area = Mathf.Abs(RoomDimensions.SignedArea(_shape)).ToString("0.0") + " м²";
            return _shape.Count == 4 ? "Ваша комната: " + area : "Ваша комната: углов " + _shape.Count + ", " + area;
        }

        private void UpdateAlign()
        {
            if (_live == null) return;
            if (_step == Step.None) { _live.text = "Телефон в " + M(_ar.PhoneHeight) + " от пола"; return; }

            Vector3 point;
            bool aim = _ar.TryAim(out point);
            if (_step == Step.Door) { UpdateDoor(aim, point); return; }
            if (_aimMark == null) _aimMark = Mark("Прицел на полу", PrimitiveType.Cylinder, new Vector3(0.06f, 0.004f, 0.06f));
            _aimMark.SetActive(aim);
            if (aim) _aimMark.transform.position = point;

            if (_step == Step.LeftCorner || (_step == Step.Corner && _corners.Count == 0))
            {
                if (_line != null) _line.SetActive(false);
                _live.text = aim ? "Можно отмечать" : "Наведите крестик ниже, на пол";
                return;
            }
            if (_step == Step.FarWall)
            {
                PlanPoint left = Plan(_corners[0]), right = Plan(_corners[1]);
                RoomAlignment.FaceViewer(ref left, ref right, Plan(_ar.Camera.transform.position));
                float depth = aim ? RoomFit.Depth(left, right, Plan(point)) : 0f;
                if (_line != null) _line.SetActive(false);
                _live.text = !aim ? "Наведите крестик ниже, на пол" : depth < 0.8f ? "Это слишком близко к первой стене" : "До стены " + M(depth);
                return;
            }
            if (_line == null) _line = Mark("Стена", PrimitiveType.Cube, Vector3.one);
            Vector3 from = _step == Step.Corner ? _corners[_corners.Count - 1] : _left, d = Flat(point - from);
            _line.SetActive(aim && d.magnitude > 0.05f);
            _live.text = aim ? "Длина стены " + M(d.magnitude) : "Наведите крестик ниже, на пол";
            if (!_line.activeSelf) return;
            Stretch(_line, from, point);
        }

        // Квадрат, который останется свободным: сам прилипает к ближайшей стене.
        private void UpdateDoor(bool aim, Vector3 point)
        {
            DoorSpot spot = aim ? DoorSpot.Find(_shape, Plan(point), _rules) : null;
            if (_aimMark == null) _aimMark = Mark("Место перед дверью", PrimitiveType.Cube, new Vector3(_rules.DoorDepth, 0.004f, _rules.DoorWidth));
            _aimMark.SetActive(spot != null);
            _live.text = aim ? "Можно отмечать" : "Наведите крестик ниже, на пол";
            if (spot == null) return;
            PlanPoint a = spot.Clear[0], b = spot.Clear[1], c = spot.Clear[2];
            _aimMark.transform.SetPositionAndRotation(new Vector3((a.X + c.X) / 2f, point.y, (a.Z + c.Z) / 2f),
                Quaternion.LookRotation(new Vector3(b.X - a.X, 0f, b.Z - a.Z)));
        }

        private static void Stretch(GameObject line, Vector3 from, Vector3 to)
        {
            Vector3 d = Flat(to - from);
            line.transform.SetPositionAndRotation(from + d / 2f, Quaternion.LookRotation(d));
            line.transform.localScale = new Vector3(0.02f, 0.004f, d.magnitude);
        }

        private static Vector3 Flat(Vector3 v) { return new Vector3(v.x, 0f, v.z); }

        private static GameObject Mark(string name, PrimitiveType shape, Vector3 size)
        {
            GameObject go = GameObject.CreatePrimitive(shape);
            go.name = name;
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.localScale = size;
            ContentLibrary.Paint(go.GetComponent<Renderer>(), MobileUi.Accent);
            return go;
        }
    }
}
