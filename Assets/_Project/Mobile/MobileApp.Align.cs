// Точная установка в AR. Человек отмечает углы на настоящем полу, дальше два способа:
//  - «Под мою комнату»: два угла стены и противоположная стена. Комната любая: в неё встаёт столько мебели из проекта,
//    сколько поместится в настоящем размере (RoomFit). Так показывают здание, которого ещё нет;
//  - «Совместить стену»: два угла. Стена проекта встаёт на такую же настоящую (RoomAlignment). Для построенных зданий.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Mobile
{
    public sealed partial class MobileApp
    {
        private enum Step { None, LeftCorner, RightCorner, FarWall }

        private Step _step;
        private Vector3 _left;
        private float _measured;
        private readonly List<WallFit> _fits = new List<WallFit>();   // стены проекта, самая похожая первая
        private int _fit;
        private bool _realInFront = true, _skyInWindows = true;
        private bool _forRoom;                  // сейчас отмечаем всю комнату, а не одну стену
        private Vector3 _right;
        private float _depth;
        private List<RoomFitResult> _rooms = new List<RoomFitResult>();
        private RoomFitResult _room;            // не null - проект стоит «под мою комнату»
        private string _alignMessage;
        private Text _live;            // надпись, которая меняется каждый кадр
        private GameObject _crosshair, _leftMark, _rightMark, _aimMark, _line;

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
            _forRoom = forRoom;
            _alignMessage = null;
            if (_room != null) { _room = null; Draw(); }
            _adjusting = false;
            _panel = Panel.None;
            _fits.Clear();
            _ar.Lift();
            _step = Step.LeftCorner;
            _crosshair.SetActive(true);
            RefreshBars();
        }

        private void StopAlign()
        {
            _step = Step.None;
            _live = null;
            if (_crosshair != null) _crosshair.SetActive(false);
            if (_leftMark != null) Destroy(_leftMark);
            if (_rightMark != null) Destroy(_rightMark);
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
            if (_step == Step.FarWall)
            {
                _depth = RoomFit.Depth(Plan(_left), Plan(_right), Plan(point));
                if (_depth < 0.8f) return;
                StopAlign();
                FitRoom();
                Draw();
                _adjusting = _room != null;
                RefreshBars();
                return;
            }
            Room room = _project.Rooms[0];
            Wall wall = _project.Walls.Find(w => w.RoomId == room.Id);
            _measured = Flat(point - _left).magnitude;
            if (_measured < 0.5f) return;   // нажали два раза в одном месте
            // Углы могли отметить справа налево: тогда меняем их местами, иначе человек окажется за стеной.
            PlanPoint first = Plan(_left), second = Plan(point), viewer = Plan(_ar.Camera.transform.position);
            RoomAlignment.FaceViewer(ref first, ref second, viewer);
            _left = new Vector3(first.X, point.y, first.Z);
            _right = new Vector3(second.X, point.y, second.Z);
            if (_forRoom)
            {
                _rightMark = Mark("Правый угол", PrimitiveType.Cylinder, new Vector3(0.10f, 0.004f, 0.10f));
                _rightMark.transform.position = point;
                _step = Step.FarWall;
                RefreshBars();
                return;
            }
            _fits.Clear();
            _fits.AddRange(RoomAlignment.Fit(room.Boundary, wall != null ? wall.Thickness : 0f,
                first, second, viewer));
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
                    Width = Mathf.Abs(item.Size.X * o.Scale.X), Depth = Mathf.Abs(item.Size.Z * o.Scale.Z)
                });
            }
            _floorItems = items.Count;
            RoomFit.PairSeats(items, i => CategoryOf(i) == "seating", i => CategoryOf(i) == "tables");
            _rooms = RoomFit.Find(items, RoomFit.StraightYaw(room.Boundary), Plan(_left), Plan(_right), _depth);
            _roomIndex = 0;
            _room = _rooms.Count > 0 ? _rooms[0] : null;
            if (_room != null) { PutInRoom(); return; }
            _ar.Lift();
            _alignMessage = "В это место не поместился ни один предмет. Отметьте место побольше.";
        }

        private int _roomIndex, _floorItems;

        private string CategoryOf(FloorItem i) { return _catalog.GetItem(i.Kind).CategoryId; }

        private void PutInRoom()
        {
            _ar.PlaceAt(new Vector3(_room.Shift.X, 0f, _room.Shift.Z), _room.Yaw, _project.Rooms[0].Elevation);
        }

        private void NextRoomFit()
        {
            _roomIndex = (_roomIndex + 1) % _rooms.Count;
            _room = _rooms[_roomIndex];
            Draw();
            PutInRoom();
            RefreshBars();
        }

        private static PlanPoint Plan(Vector3 v) { return new PlanPoint(v.x, v.z); }

        // ---------- панели ----------

        private void FillAlignBar()
        {
            MobileUi.Label(_bottom, _step == Step.LeftCorner
                    ? "Встаньте лицом к стене. Наведите крестик на её ЛЕВЫЙ угол, где стены сходятся с полом."
                    : _step == Step.RightCorner ? "Теперь на ПРАВЫЙ угол той же стены. Идите медленно, телефон не опускайте."
                    : "Повернитесь и наведите крестик на пол у ПРОТИВОПОЛОЖНОЙ стены, в любом месте.",
                36, Color.white, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 40, MobileUi.Accent, FontStyle.Bold, TextAnchor.MiddleCenter);
            RectTransform row = MobileUi.Row(_bottom);
            MobileUi.Button(row, "Отмена", CancelAlign);
            MobileUi.Button(row, "Отметить", MarkCorner, true);
        }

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
                MobileUi.Label(_bottom, "Ваша комната " + M(Flat(_right - _left).magnitude) + " × " + M(_depth) + ". Поместилось предметов: "
                    + _room.Items.Count + " из " + _floorItems, 34, MobileUi.Accent, FontStyle.Normal, TextAnchor.MiddleCenter);
            _live = MobileUi.Label(_bottom, " ", 34, MobileUi.Dim, FontStyle.Normal, TextAnchor.MiddleCenter);
            RectTransform floor = MobileUi.Row(_bottom);
            MobileUi.Button(floor, "Пол ниже", () => _ar.MoveFloor(-0.02f));
            MobileUi.Button(floor, "Пол выше", () => _ar.MoveFloor(0.02f));
            if (_room == null) MobileUi.Button(floor, "Войти внутрь", StandInRoom);
            RectTransform wall = MobileUi.Row(_bottom);
            MobileUi.Button(wall, "Под мою комнату", () => StartAlign(true));
            if (_room != null)
            {
                if (_rooms.Count > 1) MobileUi.Button(wall, "Другой вариант", NextRoomFit);
                MobileUi.Button(wall, "Войти внутрь", StandInRoom);
                return;
            }
            MobileUi.Button(wall, "Совместить стену", () => StartAlign(false));
            if (_fits.Count > 1) MobileUi.Button(wall, "Другая стена", NextWall);
        }

        private void UpdateAlign()
        {
            if (_live == null) return;
            if (_step == Step.None) { _live.text = "Телефон в " + M(_ar.PhoneHeight) + " от пола"; return; }

            Vector3 point;
            bool aim = _ar.TryAim(out point);
            if (_aimMark == null) _aimMark = Mark("Прицел на полу", PrimitiveType.Cylinder, new Vector3(0.06f, 0.004f, 0.06f));
            _aimMark.SetActive(aim);
            if (aim) _aimMark.transform.position = point;

            if (_step == Step.LeftCorner) { _live.text = aim ? "Можно отмечать" : "Наведите крестик ниже, на пол"; return; }
            if (_step == Step.FarWall)
            {
                float depth = aim ? RoomFit.Depth(Plan(_left), Plan(_right), Plan(point)) : 0f;
                _live.text = !aim ? "Наведите крестик ниже, на пол" : depth < 0.8f ? "Это слишком близко к первой стене" : "До стены " + M(depth);
                return;
            }
            if (_line == null) _line = Mark("Стена", PrimitiveType.Cube, Vector3.one);
            Vector3 d = Flat(point - _left);
            _line.SetActive(aim && d.magnitude > 0.05f);
            _live.text = aim ? "Длина стены " + M(d.magnitude) : "Наведите крестик ниже, на пол";
            if (!_line.activeSelf) return;
            _line.transform.SetPositionAndRotation(_left + d / 2f, Quaternion.LookRotation(d));
            _line.transform.localScale = new Vector3(0.02f, 0.004f, d.magnitude);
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
