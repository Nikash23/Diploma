// Окна и двери в редакторе: выбор, перенос лучом вдоль стены (окно ещё и по высоте), открыть и закрыть.
// Куда можно передвинуть, решает OpeningMove (сборка ProjectData, без Unity). Луч обрабатывает XrEditorBridge.
// Открыта дверь или закрыта - это только вид: в проект и в историю отмены не пишется.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        // Нарисованная стена с проёмами: пока проём ведут лучом, отверстие в стене едет вместе с ним.
        private sealed class WallView
        {
            public Transform Root;
            public Wall Wall;
            public float Length, BaseY;
            public string Material;
            public Color Color;
            public readonly List<GameObject> Pieces = new List<GameObject>();
        }

        private readonly Dictionary<string, WallView> _wallViews = new Dictionary<string, WallView>();
        private readonly Dictionary<string, GameObject> _openingViews = new Dictionary<string, GameObject>();
        private readonly HashSet<string> _openNow = new HashSet<string>();
        private string _openingId;
        private bool _pickingOpening;

        /// <summary>Окно или дверь нарисованы: сюда XR-мост вешает луч.</summary>
        public event Action<GameObject, Opening> OpeningViewBuilt;

        /// <summary>Выбранное окно или дверь, или null.</summary>
        public string SelectedOpeningId { get { return _openingId; } }

        private Opening SelectedOpening()
        {
            Project p = _projects != null ? _projects.Current : null;
            Opening o = p == null || _openingId == null ? null : p.Openings.Find(x => x.Id == _openingId);
            if (o == null) _openingId = null;   // удалили или отменили добавление
            return o;
        }

        /// <summary>Выбрать окно или дверь. Вместе с ним выбирается стена: на ней работают «Окна и двери» и материалы.</summary>
        public void SelectOpening(string openingId)
        {
            Project p = _projects != null ? _projects.Current : null;
            Opening o = p == null ? null : p.Openings.Find(x => x.Id == openingId);
            if (o == null) return;
            _pickingOpening = true;
            try
            {
                _openingId = openingId;
                _selection.Select(o.WallId);
            }
            finally { _pickingOpening = false; }
            OnSelectionChanged(_selection.Key);
        }

        /// <summary>Снять выбор с окна или двери (выбрали что-то другое, например саму стену).</summary>
        public void ClearOpening()
        {
            if (_openingId == null) return;
            _openingId = null;
            OnSelectionChanged(_selection.Key);
        }

        private void OnSelectionPicked(string key)
        {
            if (!_pickingOpening) _openingId = null;
        }

        // ---------- открыть и закрыть ----------

        public void ToggleOpening(string openingId)
        {
            Project p = _projects != null ? _projects.Current : null;
            Opening o = p == null ? null : p.Openings.Find(x => x.Id == openingId);
            if (o == null) return;
            bool door = o.Type == OpeningType.Door;
            if (!OpeningLook.CanOpen(o)) { _status = "Это окно глухое, оно не открывается."; return; }
            bool open = _openNow.Add(openingId);
            if (!open) _openNow.Remove(openingId);

            GameObject view;
            OpeningSwing swing = _openingViews.TryGetValue(openingId, out view) && view != null ? view.GetComponentInChildren<OpeningSwing>() : null;
            if (swing != null) swing.Set(open, false);
            _status = door ? (open ? "Дверь открыта." : "Дверь закрыта.") : (open ? "Окно открыто." : "Окно закрыто.");
        }

        // ---------- рисование ----------

        private void DrawWallOpenings(WallView view, Wall w, Room room, List<Opening> openings)
        {
            int inside = OpeningLook.InsideOf(w, room);
            foreach (Opening o in openings)
            {
                if (GhostInMr(o.State)) continue;
                GameObject go = OpeningLook.Build(view.Root, o, OpeningPlace(view, o, o.Offset, o.SillHeight), w.Thickness, inside);
                _openingViews[o.Id] = go;
                OpeningSwing swing = go.GetComponentInChildren<OpeningSwing>();
                if (swing != null) swing.Set(_openNow.Contains(o.Id), true);
                Mark(o.Id, SelectionLook.Opening(go.transform, o.Width, o.Height, w.Thickness, o.Type == OpeningType.Window));
            }
        }

        private static Vector3 OpeningPlace(WallView view, Opening o, float offset, float sill)
        {
            return new Vector3(offset + o.Width / 2f - view.Length / 2f, view.BaseY + sill, 0f);
        }

        // Куски стены вокруг проёмов. Готовые куски переставляются, а не создаются заново: при переносе это каждый кадр.
        private static void DrawWallPieces(WallView view, List<WallPiece> pieces)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                WallPiece part = pieces[i];
                var tiling = new Vector2(part.Width, part.Height);
                GameObject go;
                if (i < view.Pieces.Count)
                {
                    go = view.Pieces[i];
                    go.SetActive(true);
                    go.GetComponent<Renderer>().material.mainTextureScale = tiling;
                }
                else
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "Кусок стены";
                    DestroyImmediate(go.GetComponent<Collider>());   // луч ловит «Форма»
                    go.transform.SetParent(view.Root, false);
                    ContentLibrary.Apply(go.GetComponent<Renderer>(), view.Material, view.Color, tiling);
                    view.Pieces.Add(go);
                }
                go.transform.localPosition = new Vector3((part.From + part.To) / 2f - view.Length / 2f, view.BaseY + (part.Bottom + part.Top) / 2f, 0f);
                go.transform.localScale = new Vector3(part.Width, part.Height, view.Wall.Thickness);
            }
            for (int i = pieces.Count; i < view.Pieces.Count; i++) view.Pieces[i].SetActive(false);
        }

        // ---------- перенос ----------

        /// <summary>Показать проём на новом месте, пока его ведут лучом. Проект не меняется. false - туда нельзя.</summary>
        public bool DragOpening(string openingId, float wantedOffset, float wantedSill, out float offset, out float sill)
        {
            Project p = _projects != null ? _projects.Current : null;
            if (!OpeningMove.Fit(p, openingId, wantedOffset, wantedSill, _snapSteps.PositionStep, out offset, out sill)) return false;
            Opening o = p.Openings.Find(x => x.Id == openingId);
            WallView view;
            GameObject go;
            if (!_wallViews.TryGetValue(o.WallId, out view) || view.Root == null || !_openingViews.TryGetValue(openingId, out go) || go == null) return false;

            go.transform.localPosition = OpeningPlace(view, o, offset, sill);
            List<Opening> shown = WallRules.OpeningsOf(p, o.WallId, openingId);
            shown.Add(new Opening { Id = o.Id, WallId = o.WallId, Type = o.Type, Offset = offset, Width = o.Width, Height = o.Height, SillHeight = sill });
            DrawWallPieces(view, WallPieces.Build(view.Wall, shown));
            return true;
        }

        /// <summary>Поставить проём (одно действие в истории отмены).</summary>
        public void PlaceOpening(string openingId, float offset, float sill)
        {
            Project p = _projects != null ? _projects.Current : null;
            Opening o = p == null ? null : p.Openings.Find(x => x.Id == openingId);
            if (o == null) return;
            if (Mathf.Abs(offset - o.Offset) < 0.001f && Mathf.Abs(sill - o.SillHeight) < 0.001f) return;
            RunOnOpening(o, new UpdateOpeningCommand(o.Id, offset, o.Width, o.Height, sill, o.MaterialId,
                o.Type == OpeningType.Door ? "Передвинуть дверь" : "Передвинуть окно"), o.Type == OpeningType.Door ? "Дверь передвинута." : "Окно передвинуто.");
        }

        private void ShiftOpening(Opening o, float delta)
        {
            float offset, sill;
            if (!OpeningMove.Fit(_projects.Current, o.Id, o.Offset + delta, o.SillHeight, 0f, out offset, out sill)
                || Mathf.Abs(offset - o.Offset) < 0.001f) { _status = "Дальше некуда: край стены или другой проём."; return; }
            PlaceOpening(o.Id, offset, o.SillHeight);
        }

        private void RemoveOpening(Opening o)
        {
            RunOnOpening(o, new RemoveOpeningCommand(o.Id), o.Type == OpeningType.Door ? "Дверь удалена." : "Окно удалено.");
        }

        private void RunOnOpening(Opening o, ICommand command, string done)
        {
            if (!ToolsReady()) return;
            if (!IsEditable(o.WallId)) { _status = "Стену нельзя менять: " + LockReason(o.WallId); return; }
            try { _commands.Execute(command); _status = done; }
            catch (Exception ex) { _status = "Не получилось: " + ex.Message; }   // край стены или другой проём
        }

        // ---------- меню ----------

        private MenuBlock OpenButton(Opening o, float width)
        {
            string id = o.Id;
            bool open = _openNow.Contains(id);
            return MenuBlock.Button(open ? "Закрыть" : "Открыть", () => ToggleOpening(id), true, open).WithIcon("door").Wide(width);
        }

        private void AddOpeningStrip(List<MenuBlock> m, Opening o)
        {
            float step = Mathf.Max(0.05f, _snapSteps.PositionStep);
            var row = new List<MenuBlock>
            {
                MenuBlock.Label((o.Type == OpeningType.Door ? "Дверь " : "Окно ") + Num(o.Width) + "×" + Num(o.Height) + " м").Wide(1f)
            };
            if (OpeningLook.CanOpen(o)) row.Add(OpenButton(o, 172f));
            row.Add(IconButton("back", "Сдвинуть к началу стены", () => ShiftOpening(o, -step)));
            row.Add(IconButton("next", "Сдвинуть к концу стены", () => ShiftOpening(o, step)));
            MenuBlock delete = IconButton("delete", "Удалить", () => RemoveOpening(o));
            delete.Tone = MenuTone.Danger;
            row.Add(delete);
            row.Add(IconButton("close", "Снять выбор", _selection.Clear));
            m.Add(MenuBlock.Row(row.ToArray()));
        }

        // ---------- панели у стен ----------

        /// <summary>Сколько метров свободно до ближайшей стены по направлению взгляда (не больше limit): панели не должны уходить за стену.</summary>
        public float FreeDistance(Vector3 eyes, Vector3 direction, float limit)
        {
            Project p = _projects != null ? _projects.Current : null;
            if (p == null || _viewRoot == null) return limit;
            Vector3 from = _viewRoot.transform.InverseTransformPoint(eyes), dir = _viewRoot.transform.InverseTransformDirection(direction);
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return limit;
            dir = dir.normalized;
            float free = limit;
            foreach (Wall w in p.Walls)
            {
                // Пересечение луча from + dir * t с отрезком A + (B - A) * s на плане.
                float ex = w.B.X - w.A.X, ez = w.B.Z - w.A.Z, den = dir.x * ez - dir.z * ex;
                if (Mathf.Abs(den) < 0.0001f) continue;
                float ax = w.A.X - from.x, az = w.A.Z - from.z;
                float t = (ax * ez - az * ex) / den, s = (ax * dir.z - az * dir.x) / den;
                if (t > 0f && s >= 0f && s <= 1f) free = Mathf.Min(free, t - w.Thickness / 2f);
            }
            return Mathf.Max(0f, free);
        }
    }
}
