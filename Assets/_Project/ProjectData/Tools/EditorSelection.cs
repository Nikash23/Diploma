// Выбор элемента в редакторе (B-07, FR-103): предмет, стена, пол или потолок помещения.
// Не зависит от Unity: одинаково работает в VR, MR и на телефоне.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public enum SelectionKind { None, Object, Wall, Floor, Ceiling }

    public sealed class EditorSelection
    {
        public const string PartFloor = "floor";
        public const string PartCeiling = "ceiling";

        /// <summary>Id предмета, стены или помещения (если выбран пол или потолок).</summary>
        public string SelectedId { get; private set; }

        /// <summary>null для предмета и стены; "floor" или "ceiling" для частей помещения.</summary>
        public string SelectedPart { get; private set; }

        public bool HasSelection { get { return SelectedId != null; } }

        /// <summary>Уникальный ключ выбора: id или id#часть. Нужен, чтобы подсвечивать выбранное.</summary>
        public string Key { get { return SelectedId == null ? null : (SelectedPart == null ? SelectedId : SelectedId + "#" + SelectedPart); } }

        /// <summary>Вызывается при смене выбора; параметр: Key нового выбора или null, если выбор снят.</summary>
        public event Action<string> SelectionChanged;

        public void Select(string id) { Set(id, null); }

        public void SelectRoomPart(string roomId, string part) { Set(roomId, part); }

        public void Clear() { Set(null, null); }

        private void Set(string id, string part)
        {
            if (id == null) part = null;
            if (SelectedId == id && SelectedPart == part) return;
            SelectedId = id;
            SelectedPart = part;
            Action<string> handler = SelectionChanged;
            if (handler != null) handler(Key);
        }

        public SelectionKind KindOf(Project project)
        {
            if (project == null || SelectedId == null) return SelectionKind.None;
            if (SelectedPart == PartFloor) return SelectionKind.Floor;
            if (SelectedPart == PartCeiling) return SelectionKind.Ceiling;
            if (project.Objects.Exists(o => o.Id == SelectedId)) return SelectionKind.Object;
            if (project.Walls.Exists(w => w.Id == SelectedId)) return SelectionKind.Wall;
            return SelectionKind.None;
        }

        /// <summary>Выбирает следующий по списку предмет проекта (по кругу). Возвращает его id или null, если предметов нет.</summary>
        public string SelectNext(Project project) { return Cycle(project, SelectionKind.Object, 1); }

        /// <summary>Выбирает следующий (step = 1) или предыдущий (step = -1) предмет или стену по кругу. Возвращает id или null.</summary>
        public string Cycle(Project project, SelectionKind kind, int step)
        {
            if (project == null) { Clear(); return null; }
            if (step == 0) step = 1;

            // Скрытые и заблокированные слои (B-13) пропускаем. У группы выбирается один предмет, остальные пропускаем.
            if (kind == SelectionKind.Object)
            {
                var ids = new List<string>();
                var seenGroups = new HashSet<string>();
                string current = SelectedPart == null ? SelectedId : null;
                PlacedObject currentObj = current != null ? project.Objects.Find(o => o.Id == current) : null;
                foreach (PlacedObject o in project.Objects)
                {
                    if (!LayerRules.IsElementEditable(project, o.Id)) continue;
                    if (!string.IsNullOrEmpty(o.GroupId))
                    {
                        // Текущий выбранный предмет группы представляет свою группу, остальные её предметы пропускаем.
                        bool representsCurrent = currentObj != null && currentObj.GroupId == o.GroupId;
                        if (representsCurrent && o.Id != current) continue;
                        if (!representsCurrent && !seenGroups.Add(o.GroupId)) continue;
                    }
                    ids.Add(o.Id);
                }
                return CycleIds(ids, current, step);
            }

            if (kind == SelectionKind.Wall)
            {
                var ids = new List<string>();
                foreach (Wall w in project.Walls)
                    if (LayerRules.IsElementEditable(project, w.Id)) ids.Add(w.Id);
                return CycleIds(ids, SelectedPart == null ? SelectedId : null, step);
            }

            return null;
        }

        private string CycleIds(List<string> ids, string current, int step)
        {
            if (ids.Count == 0) { Clear(); return null; }
            int index = current != null ? ids.IndexOf(current) : -1;
            int next = Wrap(index, step, ids.Count);
            Select(ids[next]);
            return SelectedId;
        }

        // Из позиции -1 («ничего не выбрано») шаг вперёд даёт первый элемент, шаг назад - последний.
        private static int Wrap(int index, int step, int count)
        {
            if (index < 0) return step > 0 ? 0 : count - 1;
            return ((index + step) % count + count) % count;
        }

        /// <summary>
        /// Снимает выбор, если выбранного элемента больше нет в проекте (удалён или отменено добавление)
        /// либо его слой скрыт или заблокирован.
        /// </summary>
        public void Refresh(Project project)
        {
            if (SelectedId == null) return;
            if (project == null) { Clear(); return; }

            bool exists;
            if (SelectedPart != null) exists = project.Rooms.Exists(r => r.Id == SelectedId);
            else exists = project.Objects.Exists(o => o.Id == SelectedId) || project.Walls.Exists(w => w.Id == SelectedId);
            // Элемент скрытого или заблокированного слоя выбранным не остаётся (B-13).
            if (!exists || !LayerRules.IsElementEditable(project, SelectedId)) Clear();
        }
    }
}
