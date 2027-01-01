// Точная установка в AR. Человек отмечает углы на настоящем полу, дальше два способа:
//  - «Под мою комнату»: все углы подряд, обходя комнату (Г-образная, с нишами, с выступами), а для прямоугольной
//    хватает двух углов и противоположной стены. В комнату встаёт столько мебели из проекта, сколько поместится
//    в настоящем размере. Потом отмечают дверь (по ней считаются проходы) и окна (их не загораживают шкафы). Два режима для одной и той же комнаты:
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
        private enum Step { None, LeftCorner, RightCorner, Corner, FarWall, Door, Window, CheckStart, CheckEnd }

        private Step _step;
        private Vector3 _left;
        private float _measured;
        private readonly List<WallFit> _fits = new List<WallFit>();   // стены проекта, самая похожая первая
        private int _fit;
        private bool _realInFront = true, _skyInWindows = true;
        private readonly List<Vector3> _corners = new List<Vector3>();        // отмеченные углы комнаты
        private readonly List<GameObject> _cornerMarks = new List<GameObject>();   // по два на угол: точка и линия от прошлого
        private List<PlanPoint> _shape;         // комната, под которую подогнан проект
        private readonly List<GameObject> _outline = new List<GameObject>();   // её стены на полу
        private DoorSpot _door;                 // null - дверь не отметили
        private List<WindowSpot> _windows;      // null - про окна ещё не спрашивали
        private readonly List<WindowSpot> _marked = new List<WindowSpot>();   // отмеченные сейчас, до «Готово»
        private Vector3? _windowEdge;           // первый край окна уже отмечен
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

        // ---------- проверка точности ----------

        // Человек отмечает точку, обходит комнату и отмечает её же ещё раз. На сколько промахнулся - на столько
        // телефон ошибается, и ровно так же съедет мебель. Работает на любом телефоне, программа тут ни при чём.
        private Vector3 _checkPoint;
        private bool _moveRoom;   // контур двигается пальцами только после кнопки, а не от случайного касания
        private bool _fixAsked;   // угол попросило само приложение, а не человек нажал кнопку
        private int _fixCorner = -1;   // первый угол уже показали, это его номер; -1 - ещё нет
        private bool _fixing;     // человек показывает угол, чтобы вернуть комнату на место
        private bool _ceiling;    // целимся в потолок: углы у пола закрыты мебелью
        private bool _askCeiling; // ждём верх последнего угла, чтобы узнать высоту потолка
        private float _ceilingY;  // высота потолка, 0 - ещё не знаем
        private int _lost;
        private bool _wasLost;

        private void StartCheck()
        {
            StartAlign(false);
            _step = Step.CheckStart;
            RefreshBars();
        }

        private void MarkCheck(Vector3 point)
        {
            if (_step == Step.CheckStart)
            {
                _checkPoint = point;
                _lost = 0;
                _wasLost = false;
                _ar.Hold();
                _step = Step.CheckEnd;   // самой отметки не показываем: по ней целились бы, а не по полу
                RefreshBars();
                return;
            }
            float miss = Flat(point - _checkPoint).magnitude;
            StopAlign();
            _ar.Release();
            _alignMessage = "Промах " + Mathf.RoundToInt(miss * 100f) + " см. "
                + (miss <= 0.07f ? "Отлично, мебель будет стоять на месте." : miss <= 0.2f ? "Нормально, мебель может немного съезжать."
                    : "Плохо: телефон ошибается, и мебель съедет на столько же.")
                + (_lost > 0 ? " Телефон терял место, раз: " + _lost + "." : "");
            RefreshBars();
        }

        private void StartAlign(bool forRoom)
        {
            _alignMessage = null;
            _job = null;
            if (_room != null) { _room = null; Draw(); }
            _adjusting = false;
            _panel = Panel.None;
            _fits.Clear();
            _ceilingY = 0f;   // комнату могли сменить
            _ar.Lift();
            _ar.Release();
            _step = forRoom ? Step.Corner : Step.LeftCorner;
            _crosshair.SetActive(true);
            RefreshBars();
        }

        private void StopAlign()
        {
            _step = Step.None;
            _moveRoom = _fixing = _fixAsked = _ceiling = _askCeiling = false;
            _live = null;
            if (_crosshair != null) _crosshair.SetActive(false);
            if (_leftMark != null) Destroy(_leftMark);
            foreach (GameObject mark in _cornerMarks) Destroy(mark);
            _cornerMarks.Clear();
            _windowMarks.Clear();
            _corners.Clear();
            if (_aimMark != null) Destroy(_aimMark);
            if (_line != null) Destroy(_line);
            _leftMark = _aimMark = _line = null;
            ClearOutline();
        }

        private void CancelAlign()
        {
            StopAlign();
            RefreshBars();
        }

        private void MarkCorner()
        {
            Vector3 point;
            if (_askCeiling) { MarkCeiling(); return; }
            if (!Aim(out point)) return;
            _ar.LockFloor();
            Debug.Log("[AR] mark " + (_fixing ? "Fix" : _step.ToString()) + (_ceiling ? "Ceiling" : "") + " " + point.ToString("F3") + " human " + _ar.Camera.transform.position.ToString("F3"));
            if (_fixing) { MarkFix(point); return; }
            if (_step == Step.LeftCorner || _step == Step.CheckStart || (_step == Step.Corner && _corners.Count == 0))
                _ar.Settle(point, point);   // отметки начинаются с этой точки, прошлые сбои уже не важны
            if (_step == Step.LeftCorner)
            {
                _left = point;
                _leftMark = Mark("Левый угол", PrimitiveType.Cylinder, new Vector3(0.10f, 0.004f, 0.10f));
                _leftMark.transform.localPosition = point;
                _step = Step.RightCorner;
                RefreshBars();
                return;
            }
            if (_step == Step.Corner) { AddCorner(point); return; }
            if (_step == Step.CheckStart || _step == Step.CheckEnd) { MarkCheck(point); return; }
            if (_step == Step.Door) { MarkDoor(point); return; }
            if (_step == Step.Window) { MarkWindow(point); return; }
            if (_step == Step.FarWall)
            {
                PlanPoint left = Plan(_corners[0]), right = Plan(_corners[1]);
                RoomAlignment.FaceViewer(ref left, ref right, Viewer);
                float depth = RoomFit.Depth(left, right, Plan(point));
                if (depth < 0.8f) return;
                UseRoom(RoomFit.Rectangle(left, right, depth));
                return;
            }
            Room room = _project.Rooms[0];
            Wall wall = _project.Walls.Find(w => w.RoomId == room.Id);
            _measured = Flat(point - _left).magnitude;
            if (_measured < 0.5f) return;   // нажали два раза в одном месте
            _ar.Hold();
            // Углы могли отметить справа налево: Fit сам разберётся, с какой стороны стены стоит человек.
            _fits.Clear();
            _fits.AddRange(RoomAlignment.Fit(room.Boundary, wall != null ? wall.Thickness : 0f,
                Plan(_left), Plan(point), Viewer));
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

        // ---------- по потолку ----------

        // Куда показывает крестик: точка на полу или место под точкой потолка.
        private bool Aim(out Vector3 point)
        {
            if (!_ceiling || _ceilingY <= 0f) return _ar.TryAim(out point);
            point = Vector3.zero;
            if (!_ar.CanPlace) return false;
            Vector3 from, to;
            Look(out from, out to);
            PlanPoint p;
            if (!CeilingAim.TryPoint(from.x, from.y, from.z, to.x, to.y, to.z, _ceilingY, out p)) return false;
            point = new Vector3(p.X, 0f, p.Z);
            return true;
        }

        private void Look(out Vector3 from, out Vector3 direction)
        {
            Ray ray = _ar.Camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            from = _ar.Room.InverseTransformPoint(ray.origin);
            direction = _ar.Room.InverseTransformDirection(ray.direction);
        }

        private bool TryCeiling(out float height)
        {
            Vector3 from, to;
            Look(out from, out to);
            height = 0f;
            return _ar.CanPlace && _corners.Count > 0
                && CeilingAim.TryHeight(from.x, from.y, from.z, to.x, to.y, to.z, Plan(_corners[_corners.Count - 1]), out height);
        }

        private void MarkCeiling()
        {
            float height;
            if (!TryCeiling(out height)) return;
            _ceilingY = height;
            _askCeiling = false;
            _ceiling = true;
            Debug.Log("[AR] ceiling " + height.ToString("F3"));
            DropAim();
            RefreshBars();
        }

        private void SwitchCeiling()
        {
            if (_askCeiling || _ceiling) _ceiling = _askCeiling = false;
            else if (_ceilingY > 0f) _ceiling = true;
            else _askCeiling = true;
            _alignMessage = null;
            DropAim();
            RefreshBars();
        }

        private bool CanUseCeiling
        {
            get
            {
                if (_fixing || _step == Step.Window) return _ceilingY > 0f;
                return (_step == Step.Corner || _step == Step.FarWall) && (_corners.Count > 0 || _ceilingY > 0f);
            }
        }

        private void FillCeilingButton()
        {
            if (!CanUseCeiling) return;
            bool on = _ceiling || _askCeiling;
            MobileUi.Choice(_bottom, on ? "Целюсь в потолок. Вернуться к полу" : "Мебель мешает? По потолку", SwitchCeiling, on, "up");
        }

        // Отметки рисуются там, куда целятся: на полу их закрыла бы мебель.
        private Vector3 Shown(Vector3 point) { return _ceiling ? new Vector3(point.x, _ceilingY - 0.02f, point.z) : point; }

        // ---------- вернуть на место ----------

        // Два настоящих угла: первый ставит комнату на место, второй поворачивает. Второй можно пропустить.
        private void StartFix()
        {
            _fixing = true;
            _fixCorner = -1;
            _moveRoom = _adjusting = _ceiling = _askCeiling = false;
            DropAim();
            _panel = Panel.None;
            _alignMessage = null;
            _crosshair.SetActive(true);
            RefreshBars();
        }

        private void StopFix()
        {
            _fixing = _moveRoom = _fixAsked = _ceiling = false;
            _crosshair.SetActive(_step != Step.None);
            DropAim();
            RefreshBars();
        }

        private void DropAim()
        {
            if (_aimMark != null) Destroy(_aimMark);
            if (_line != null) Destroy(_line);
            _aimMark = _line = null;
        }

        private bool CanFix { get { return _room != null || _step == Step.Door || _step == Step.Window || (_corners.Count > 0 && (_step == Step.Corner || _step == Step.FarWall)); } }

        private void MarkFix(Vector3 point)
        {
            bool marking = _corners.Count > 0;   // комната ещё не готова: только первые два отмеченных угла
            if (_fixCorner < 0)
            {
                _fixCorner = marking ? 0 : RoomShape.CornerInView(_shape, Viewer, Plan(point));
                _ar.Settle(point, FixCorner(_fixCorner));
                _fixAsked = false;
                if (marking && _corners.Count < 2) StopFix(); else RefreshBars();
                return;
            }
            Vector3 first = FixCorner(_fixCorner);
            if (Flat(point - first).magnitude < 0.7f)
            {
                _alignMessage = "Это тот же угол. Наведите на другой, подальше.";
                RefreshBars();
                return;
            }
            _alignMessage = null;
            _ar.TurnAround(first, point, FixCorner(marking ? 1 : RoomShape.CornerInView(_shape, Viewer, Plan(point), _fixCorner)));
            StopFix();
        }

        private Vector3 FixCorner(int i)
        {
            return _corners.Count > 0 ? _corners[i] : new Vector3(_shape[i].X, 0f, _shape[i].Z);
        }

        // Пока отмечают, крестик бесполезен, если место потеряно: сразу просим показать угол.
        private void UpdateFix()
        {
            if (_fixAsked && !_ar.Doubt) { StopFix(); return; }   // ARCore сам вернулся на верное место
            if (!_ar.Doubt || _fixing || !_ar.CanPlace) return;
            if (_step == Step.RightCorner)
            {
                StartAlign(false);
                _alignMessage = "Телефон потерял место. Отметьте левый угол ещё раз.";
                RefreshBars();
            }
            else if (_step != Step.None && CanFix) { _fixAsked = true; StartFix(); }
        }

        private void FillFixBar()
        {
            bool second = _fixCorner >= 0;
            string hint = _ceiling ? (second ? "Если стены ещё повёрнуты криво, наведите на другой угол под потолком. Если всё ровно, нажмите «Готово»."
                    : _corners.Count > 0 ? "Наведите крестик на ПЕРВЫЙ угол, который отметили, но вверху, под потолком." : "Наведите крестик на любой угол под потолком.")
                : second ? (_corners.Count > 0 ? "Теперь наведите на ВТОРОЙ угол, который отметили." : "Если стены ещё повёрнуты криво, наведите на другой настоящий угол, подальше.") + " Если всё ровно, нажмите «Готово»."
                : _fixAsked && _corners.Count == 0 ? "Телефон терял место. Если контур съехал, наведите крестик на любой настоящий угол."
                : _corners.Count > 0 ? "Телефон потерял место. С середины комнаты наведите крестик на ПЕРВЫЙ угол, который отметили. Близко не подходите."
                : "С середины комнаты наведите крестик на любой настоящий угол, где стены сходятся с полом, и нажмите кнопку. Близко не подходите.";
            MobileUi.Label(_bottom, hint, 36, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 40, MobileUi.AccentText, FontStyle.Bold, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(_alignMessage)) MobileUi.Label(_bottom, _alignMessage, 36, Problem, FontStyle.Bold, TextAnchor.MiddleCenter);
            FillCeilingButton();
            if (_corners.Count == 0 && !second)
            {
                MobileUi.Label(_bottom, "Вблизи всё ровно, а издалека контур ближе стены? Нажимайте «Пол выше».", 30, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
                RectTransform floor = MobileUi.Row(_bottom);
                MobileUi.Button(floor, "Пол ниже", () => _ar.MoveFloor(-0.02f), false, 96f, "down");
                MobileUi.Button(floor, "Пол выше", () => _ar.MoveFloor(0.02f), false, 96f, "up");
                MobileUi.Choice(_bottom, _moveRoom ? "Один палец поворачивает, два двигают" : "Подвинуть пальцами", () => { _moveRoom = !_moveRoom; RefreshBars(); }, _moveRoom, "move");
            }
            RectTransform row = MobileUi.Row(_bottom);
            if (second) MobileUi.Button(row, "Готово", () => { _alignMessage = null; StopFix(); });
            else if (_corners.Count > 0) MobileUi.Button(row, "Углы заново", () => { StopAlign(); StartAlign(true); });
            else MobileUi.Button(row, _moveRoom ? "Готово" : "Контур на месте", () => { _ar.Settle(Vector3.zero, Vector3.zero); StopFix(); });
            MobileUi.Button(row, "Навела на угол", MarkCorner, true, 110f, "check");
        }

        // ---------- под мою комнату ----------

        private void AddCorner(Vector3 point)
        {
            if (_corners.Count > 0 && Flat(point - _corners[_corners.Count - 1]).magnitude < 0.15f) return;   // нажали два раза
            GameObject dot = Mark("Угол " + (_corners.Count + 1), PrimitiveType.Cylinder, new Vector3(0.10f, 0.004f, 0.10f));
            dot.transform.localPosition = Shown(point);
            GameObject wall = Mark("Стена", PrimitiveType.Cube, Vector3.one);
            wall.SetActive(_corners.Count > 0);
            if (_corners.Count > 0) Stretch(wall, Shown(_corners[_corners.Count - 1]), Shown(point));
            _cornerMarks.Add(dot);
            _cornerMarks.Add(wall);
            _corners.Add(point);
            _alignMessage = null;
            RefreshBars();
        }

        private void RemoveCorner()
        {
            if (_step == Step.FarWall) { _step = Step.Corner; RefreshBars(); return; }
            if (_askCeiling) { _askCeiling = false; RefreshBars(); return; }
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
            int wrong;
            float miss;
            _shape = RoomShape.Tidy(shape, out wrong, out miss);   // дальше все работают с выпрямленной, и контур на полу такой же
            _door = null;
            _windows = null;
            _comfort = false;
            _ar.Hold();
            // Дверь нужна обоим режимам: иначе «Максимум» может закрыть её шкафом. Сразу после неё спросим про окна.
            AskDoor();
            Debug.Log("[AR] shape " + string.Join(" ", _shape.ConvertAll(p => "(" + p.X.ToString("F3") + ", " + p.Z.ToString("F3") + ")")) + " wrong " + wrong + " miss " + miss.ToString("F2"));
            if (wrong < 0) return;
            _alignMessage = "Угол " + (wrong + 1) + " не сошёлся с остальными на " + Mathf.RoundToInt(miss * 100f)
                + " см. Поставила его по остальным. Если на полу он стоит неверно, отметьте углы заново.";
            RefreshBars();
        }

        // Дверь отмечают сразу после углов. Можно пропустить: «Без двери».
        private void AskDoor() { Ask(Step.Door); }

        private void AskWindows()
        {
            _marked.Clear();
            _windowEdge = null;
            Ask(Step.Window);
        }

        // Мебель убирается, на полу видны стены комнаты, крестик показывает место.
        private void Ask(Step step)
        {
            StopAlign();
            _job = null;
            _room = null;
            _adjusting = false;
            _alignMessage = null;
            _panel = Panel.None;
            _ar.Lift();
            _step = step;
            _ar.Occlude = false;   // контур на полу должен быть виден целиком
            _crosshair.SetActive(true);
            RefreshBars();
        }

        // Контур виден, пока отмечают дверь и окна и пока комнату подвигают: по нему заметно, что она съехала.
        private void UpdateOutline()
        {
            bool show = (_fixing && _room != null) || _step == Step.Door || _step == Step.Window || (_adjusting && _room != null);
            if (show == _outline.Count > 0) return;
            ClearOutline();
            for (int i = 0; show && i < _shape.Count; i++)
            {
                PlanPoint a = _shape[i], b = _shape[(i + 1) % _shape.Count];
                GameObject wall = Mark("Стена", PrimitiveType.Cube, Vector3.one);
                Stretch(wall, new Vector3(a.X, 0f, a.Z), new Vector3(b.X, 0f, b.Z));
                _outline.Add(wall);
                if (_ceilingY <= 0f) continue;   // под потолком контур не закрыт мебелью, по нему легче проверить стены
                GameObject top = Mark("Стена под потолком", PrimitiveType.Cube, Vector3.one);
                float y = _ceilingY - 0.02f;
                Stretch(top, new Vector3(a.X, y, a.Z), new Vector3(b.X, y, b.Z));
                _outline.Add(top);
            }
        }

        private void ClearOutline()
        {
            foreach (GameObject wall in _outline) Destroy(wall);
            _outline.Clear();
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
            if (_windows == null) { AskWindows(); return; }
            StopAlign();
            FitRoom();
            RefreshBars();
        }

        // Два касания на окно: один край, потом другой. Порядок не важен.
        private void MarkWindow(Vector3 point)
        {
            _alignMessage = null;
            if (_windowEdge == null) { _windowEdge = point; RefreshBars(); return; }
            WindowSpot spot = WindowSpot.Find(_shape, Plan(_windowEdge.Value), Plan(point), _rules);
            _windowEdge = null;
            if (spot == null) _alignMessage = "Края окна отметились почти в одном месте. Отметьте это окно ещё раз.";
            else
            {
                _marked.Add(spot);
                GameObject mark = Mark("Окно", PrimitiveType.Cube, Vector3.one);
                _view.Paint(mark, ZoneColor);
                Lay(mark, spot.Clear);
                _windowMarks.Add(mark);
                _cornerMarks.Add(mark);   // отсюда всё убирает StopAlign
            }
            RefreshBars();
        }

        private readonly List<GameObject> _windowMarks = new List<GameObject>();

        private void UndoWindow()
        {
            _alignMessage = null;
            if (_windowEdge != null) _windowEdge = null;
            else if (_marked.Count > 0)
            {
                _marked.RemoveAt(_marked.Count - 1);
                GameObject mark = _windowMarks[_windowMarks.Count - 1];
                _windowMarks.RemoveAt(_windowMarks.Count - 1);
                _cornerMarks.Remove(mark);
                Destroy(mark);
            }
            RefreshBars();
        }

        private void FinishWindows()
        {
            _windows = new List<WindowSpot>(_marked);
            StopAlign();
            FitRoom();
            RefreshBars();
        }

        private void SkipDoor()
        {
            if (_door == null) _comfort = false;   // без двери проходы считать неоткуда
            if (_windows == null) { AskWindows(); return; }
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
                    AgainstWall = item.AlignToWall && item.CategoryId != "tables", Flat = item.Size.Y * Mathf.Abs(o.Scale.Y) < 0.05f,
                    Opens = item.CategoryId == "storage", Height = item.Size.Y * Mathf.Abs(o.Scale.Y)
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
            List<WindowSpot> windows = _windows;
            ComfortSettings rules = _rules;
            _job = Task.Run(() => Compute(items, yaw, shape, door, windows, rules));   // внутри нет ничего из Unity
        }

        private static Fits Compute(List<FloorItem> items, float yaw, List<PlanPoint> shape, DoorSpot door,
            List<WindowSpot> windows, ComfortSettings rules)
        {
            var r = new Fits();
            foreach (RoomFitResult f in RoomFit.Find(items, yaw, shape, door == null ? null : new[] { door.Clear }, windows, rules.BlocksWindow))
            {
                r.Max.Add(f);
                r.MaxReports.Add(door == null ? null : ComfortCheck.Check(shape, door, ComfortCheck.InRoom(items, f), rules, windows));
            }
            foreach (ComfortResult f in ComfortFit.Find(items, yaw, shape, door, rules, windows))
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
            if (comfort && _windows == null) { _comfort = true; AskWindows(); return; }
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
                MobileUi.Label(_bottom, passage, 34, report.Unreachable > 0 ? Problem : MobileUi.AccentText, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_door == null) MobileUi.Label(_bottom, "Дверь не отмечена: мебель может её закрыть.", 34, Problem, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_fitNote != null) MobileUi.Label(_bottom, _fitNote, 34, Problem, FontStyle.Normal, TextAnchor.MiddleCenter);
            RectTransform row = MobileUi.Row(_bottom);
            MobileUi.Choice(row, "Удобно", () => ShowMode(true), _comfort);
            MobileUi.Choice(row, "Максимум", () => ShowMode(false), !_comfort);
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

        // Где стоит человек, в координатах отмеченной комнаты.
        private PlanPoint Viewer { get { return Plan(_ar.Room.InverseTransformPoint(_ar.Camera.transform.position)); } }

        private static PlanPoint Plan(Vector3 v) { return new PlanPoint(v.x, v.z); }

        // ---------- панели ----------

        private string StepName()
        {
            switch (_step)
            {
                case Step.Corner: return "Шаг 1. Углы" + (_corners.Count > 0 ? " · отмечено " + _corners.Count : "");
                case Step.FarWall: return "Шаг 1. Противоположная стена";
                case Step.Door: return "Шаг 2. Дверь";
                case Step.Window: return "Шаг 3. Окна" + (_marked.Count > 0 ? " · отмечено " + _marked.Count : "");
                case Step.CheckStart:
                case Step.CheckEnd: return "Проверка точности";
                case Step.LeftCorner:
                case Step.RightCorner: return "Совместить стену";
                default: return null;
            }
        }

        private void FillAlignBar()
        {
            if (_fixing) { FillFixBar(); return; }
            int n = _corners.Count;
            string hint = _step == Step.CheckStart ? "Наведите крестик на заметную точку пола: угол плитки, край ковра. Запомните её."
                : _step == Step.CheckEnd ? "Теперь обойдите комнату, вернитесь и наведите крестик на ту же самую точку."
                : _step == Step.LeftCorner ? "Встаньте лицом к стене, в паре метров от неё. Наведите крестик на её ЛЕВЫЙ угол, где стены сходятся с полом."
                : _step == Step.RightCorner ? "Теперь на ПРАВЫЙ угол той же стены. Подходить не нужно, поверните телефон."
                : _askCeiling ? "Теперь наведите на ТОТ ЖЕ угол, который отметили последним, но вверху, под самым потолком. Так телефон узнает высоту потолка."
                : _ceiling && _step == Step.FarWall ? "Наведите крестик туда, где ПРОТИВОПОЛОЖНАЯ стена сходится с потолком, в любом месте."
                : _ceiling && _step == Step.Corner ? "Наводите крестик на углы вверху, где стены сходятся с потолком. Идите по порядку, мебель не мешает."
                : _ceiling && _step == Step.Window ? (_windowEdge != null ? "Теперь на потолок над другим краем этого же окна." : "Окна: наведите крестик на потолок над одним краем окна, потом над другим.")
                : _step == Step.Window ? _windowEdge != null ? "Теперь наведите на другой край этого же окна."
                    : "Окна: наведите крестик на пол под одним краем окна, потом под другим. Шкафы их не загородят."
                : _step == Step.Door ? "Теперь дверь: наведите крестик на пол под ней. Зелёный квадрат останется свободным."
                : _step == Step.FarWall ? "Повернитесь и наведите крестик на пол у ПРОТИВОПОЛОЖНОЙ стены, в любом месте."
                : n == 0 ? "Встаньте посередине комнаты и оттуда наведите крестик на угол, который ВИДЕН у пола. Подходить к углам не нужно. Проверьте число ниже: если до пола на самом деле не столько, поводите телефоном над полом."
                : n == 1 ? "Теперь соседний угол. Не подходите к нему: медленно поверните телефон и наведите издалека."
                : n == 2 ? "Комната прямоугольная - нажмите кнопку ниже. Если есть ниши или она Г-образная, отмечайте углы дальше."
                : "Отмечайте все углы подряд, и ниши, и выступы. Угол закрыт мебелью - нажмите «По потолку».";
            string step = StepName();
            if (step != null) MobileUi.Label(_bottom, step, 30, MobileUi.AccentText, FontStyle.Bold, TextAnchor.MiddleCenter);
            MobileUi.Label(_bottom, hint, 36, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (!string.IsNullOrEmpty(_alignMessage))
                MobileUi.Label(_bottom, _alignMessage, 36, Problem, FontStyle.Bold, TextAnchor.MiddleCenter);
            if (_step == Step.Door || _step == Step.Window)
            {
                MobileUi.Button(_bottom, "Контур съехал? Поправить", StartFix, false, 96f, "undo");
            }
            _live = MobileUi.Label(_bottom, " ", 40, MobileUi.AccentText, FontStyle.Bold, TextAnchor.MiddleCenter);
            FillCeilingButton();
            if (_step == Step.Corner && n == 2 && !_askCeiling)
                MobileUi.Button(_bottom, "Комната прямоугольная", () => { _step = Step.FarWall; RefreshBars(); }, false, 110f, "template");
            if (_step == Step.Corner && n >= 4 && !_askCeiling) MobileUi.Button(_bottom, "Готово, это все углы: " + n, FinishCorners, false, 110f, "check");
            RectTransform row = MobileUi.Row(_bottom);
            if (_step == Step.Door)
            {
                MobileUi.Button(row, "Углы заново", () => StartAlign(true), false, 120f);
                MobileUi.Button(row, _door == null ? "Без двери" : "Отмена", SkipDoor, false, 120f);
                MobileUi.Button(row, "Отметить", MarkCorner, true, 120f, "plus");
                return;
            }
            if (_step == Step.Window)
            {
                if (_marked.Count > 0 || _windowEdge != null) MobileUi.Button(row, "Шаг назад", UndoWindow, false, 120f, "undo");
                if (_windowEdge == null) MobileUi.Button(row, _marked.Count == 0 ? "Без окон" : "Готово", FinishWindows, false, 120f);
                MobileUi.Button(row, "Отметить", MarkCorner, true, 120f, "plus");
                return;
            }
            MobileUi.Button(row, "Отмена", CancelAlign, false, 120f, "close");
            if (n > 0) MobileUi.Button(row, "Шаг назад", RemoveCorner, false, 120f, "undo");
            MobileUi.Button(row, "Отметить", MarkCorner, true, 120f, "plus");
        }

        private static readonly Color Problem = MobileUi.Warning;

        private void FillAdjustRows()
        {
            MobileUi.Label(_bottom, "Один палец поворачивает, два пальца двигают.", 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            if (_fits.Count > 0)
            {
                float length = _fits[_fit].Length;
                bool same = Mathf.Abs(length - _measured) <= RoomAlignment.SameWall;
                MobileUi.Label(_bottom, "Стена в жизни " + M(_measured) + ", в проекте " + M(length) + (same ? "" : ". Это разные стены"),
                    34, same ? MobileUi.AccentText : MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
                if (!RoomAlignment.Contains(_project.Rooms[0].Boundary, _fits[_fit], Viewer))
                    MobileUi.Label(_bottom, "Вы стоите за пределами комнаты: она меньше вашей. Подойдите к отмеченной стене или нажмите «Войти внутрь».",
                        34, MobileUi.AccentText, FontStyle.Normal, TextAnchor.MiddleCenter);
            }
            if (_room != null)
                MobileUi.Label(_bottom, ShapeText(), 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            RectTransform floor = MobileUi.Row(_bottom);
            MobileUi.Button(floor, "Пол ниже", () => _ar.MoveFloor(-0.02f), false, 110f, "down");
            MobileUi.Button(floor, "Пол выше", () => _ar.MoveFloor(0.02f), false, 110f, "up");
            if (_room == null) MobileUi.Button(floor, "Войти внутрь", StandInRoom);
            else if (_door != null) MobileUi.Button(floor, "Окна заново", AskWindows);
            RectTransform wall = MobileUi.Row(_bottom);
            MobileUi.Button(wall, "Под мою комнату", () => StartAlign(true));
            if (_room != null)
            {
                MobileUi.Button(wall, _door == null ? "Отметить дверь" : "Другая дверь", AskDoor);
                MobileUi.Button(wall, "Войти внутрь", StandInRoom);
                MobileUi.Button(_bottom, "Комната съехала? Показать угол", StartFix, false, 110f, "undo");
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

        // Пока не отмечен первый угол, видно, какой пол нашёл телефон. Если число явно не то, отмечать рано.
        private string FloorText() { return "Пол на " + M(_ar.PhoneHeight) + " ниже телефона"; }

        private void UpdateAlign()
        {
            bool lost = _ar.Status.Length > 0;
            if (_step == Step.CheckEnd && lost && !_wasLost) _lost++;
            _wasLost = lost;
            if (_live == null) return;
            if (_fixing)
            {
                Vector3 at;
                bool ok = Aim(out at);
                Dot(ok, at);
                _live.text = ok ? "Можно нажимать" : Lower;
                WarnClose(ok, at);
                return;
            }
            if (_step == Step.None) { _live.text = "Телефон в " + M(_ar.PhoneHeight) + " от пола"; return; }

            Vector3 point;
            if (_askCeiling)
            {
                float height;
                bool ready = TryCeiling(out height);
                _live.color = MobileUi.AccentText;
                _live.text = ready ? "Потолок " + M(height) : "Наведите выше, на тот же угол под потолком";
                return;
            }
            bool aim = Aim(out point);
            UpdateStep(aim, point);
            WarnClose(aim, point);
        }

        // Вплотную к углу камера видит только гладкую стену, и ARCore теряет место через пару секунд после отметки:
        // в записях с Xiaomi 15T от 29 декабря все сбои были после отметок ближе полуметра и ни одного - издалека.
        private const float TooClose = 0.7f;

        private string Lower { get { return _ceiling ? "Наведите крестик выше, на потолок" : "Наведите крестик ниже, на пол"; } }

        private void WarnClose(bool aim, Vector3 point)
        {
            PlanPoint v = Viewer;
            bool close = aim && PlanGeometry.Dist(v.X, v.Z, point.x, point.z) < TooClose;
            _live.color = close ? Problem : MobileUi.AccentText;
            if (close) _live.text = "Слишком близко, телефон собьётся. Отойдите на пару шагов";
        }

        private void UpdateStep(bool aim, Vector3 point)
        {
            if (_step == Step.CheckStart || _step == Step.CheckEnd)
            {
                Dot(aim, point);
                _live.text = !aim ? Lower : FloorText();
                return;
            }
            if (_step == Step.Door) { UpdateDoor(aim, point); return; }
            if (_step == Step.Window && _windowEdge == null)
            {
                Dot(aim, point);
                if (_line != null) _line.SetActive(false);
                _live.text = !aim ? Lower : _marked.Count == 0 ? "Можно отмечать" : "Отмечено окон: " + _marked.Count;
                return;
            }
            Dot(aim, point);

            if (_step == Step.LeftCorner || (_step == Step.Corner && _corners.Count == 0))
            {
                if (_line != null) _line.SetActive(false);
                _live.text = !aim ? Lower : FloorText();
                return;
            }
            if (_step == Step.FarWall)
            {
                PlanPoint left = Plan(_corners[0]), right = Plan(_corners[1]);
                RoomAlignment.FaceViewer(ref left, ref right, Viewer);
                float depth = aim ? RoomFit.Depth(left, right, Plan(point)) : 0f;
                if (_line != null) _line.SetActive(false);
                _live.text = !aim ? Lower : depth < 0.8f ? "Это слишком близко к первой стене" : "До стены " + M(depth);
                return;
            }
            if (_line == null) _line = Mark("Стена", PrimitiveType.Cube, Vector3.one);
            Vector3 from = _step == Step.Window ? _windowEdge.Value : _step == Step.Corner ? _corners[_corners.Count - 1] : _left, d = Flat(point - from);
            _line.SetActive(aim && d.magnitude > 0.05f);
            _live.text = aim ? (_step == Step.Window ? "Ширина окна " : "Длина стены ") + M(d.magnitude) : Lower;
            if (!_line.activeSelf) return;
            Stretch(_line, Shown(from), Shown(point));
        }

        // Квадрат, который останется свободным: сам прилипает к ближайшей стене.
        private void UpdateDoor(bool aim, Vector3 point)
        {
            DoorSpot spot = aim ? DoorSpot.Find(_shape, Plan(point), _rules) : null;
            if (_aimMark == null)
            {
                _aimMark = Mark("Место перед дверью", PrimitiveType.Cube, Vector3.one);
                _view.Paint(_aimMark, ZoneColor);
            }
            _aimMark.SetActive(spot != null);
            _live.text = aim ? "Можно отмечать" : Lower;
            if (spot == null) return;
            Lay(_aimMark, spot.Clear);
        }

        private void Dot(bool aim, Vector3 point)
        {
            if (_aimMark == null) _aimMark = Mark("Прицел на полу", PrimitiveType.Cylinder, new Vector3(0.06f, 0.004f, 0.06f));
            _aimMark.SetActive(aim);
            if (aim) _aimMark.transform.localPosition = Shown(point);
        }

        // Кладёт на пол прямоугольник по четырём углам.
        private static void Lay(GameObject mark, List<PlanPoint> corners)
        {
            PlanPoint a = corners[0], b = corners[1], c = corners[2];
            mark.transform.SetLocalPositionAndRotation(new Vector3((a.X + c.X) / 2f, 0f, (a.Z + c.Z) / 2f),
                Quaternion.LookRotation(new Vector3(b.X - a.X, 0f, b.Z - a.Z)));
            mark.transform.localScale = new Vector3(PlanGeometry.Dist(b.X, b.Z, c.X, c.Z), 0.004f, PlanGeometry.Dist(a.X, a.Z, b.X, b.Z));
        }

        private static void Stretch(GameObject line, Vector3 from, Vector3 to)
        {
            Vector3 d = Flat(to - from);
            line.transform.SetLocalPositionAndRotation(from + d / 2f, Quaternion.LookRotation(d));
            line.transform.localScale = new Vector3(0.02f, 0.004f, d.magnitude);
        }

        private static Vector3 Flat(Vector3 v) { return new Vector3(v.x, 0f, v.z); }

        private static readonly Color ZoneColor = new Color(0.24f, 0.86f, 0.59f, 0.45f);   // сквозь неё виден пол

        // Отметка на полу. Она часть комнаты и едет вместе с ней, когда телефон уточняет карту.
        private GameObject Mark(string name, PrimitiveType shape, Vector3 size)
        {
            GameObject go = GameObject.CreatePrimitive(shape);
            go.name = name;
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(_ar.Room, false);
            go.transform.localScale = size;
            var renderer = go.GetComponent<Renderer>();
            ContentLibrary.Paint(renderer, MobileUi.Accent);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }
    }
}
