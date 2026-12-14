// Слои и группы в предпросмотре (B-13, FR-108, FR-110): раздел меню, отметки предметов для группы и подсветка группы.
// Правила (что скрыто, что заблокировано, как двигается группа) - в LayerRules, GroupRules и EditorTools
// (сборка ProjectData, без Unity). Здесь только кнопки и маркеры.
//
// Скрытый слой не рисуется (у скрытой архитектуры пол остаётся невидимым, но твёрдым: на нём стоит XR-риг).
// Заблокированный слой рисуется, но его элементы не выбираются: это проверяет XR-надстройка через IsEditable.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private readonly GroupPicker _groupPicker = new GroupPicker();

        /// <summary>Предметы, отмеченные для будущей группы.</summary>
        public GroupPicker GroupPicker { get { return _groupPicker; } }

        /// <summary>Элемент (предмет, стена, помещение) можно выбрать и изменить: его слой виден и не заблокирован.</summary>
        public bool IsEditable(string elementId)
        {
            Project p = _projects != null ? _projects.Current : null;
            return p != null && LayerRules.IsElementEditable(p, elementId);
        }

        /// <summary>Почему элемент нельзя выбрать (слой скрыт или заблокирован), или null.</summary>
        public string LockReason(string elementId)
        {
            Project p = _projects != null ? _projects.Current : null;
            return p == null ? null : LayerRules.LockReason(p, elementId);
        }

        private bool LayerVisible(string layerId)
        {
            Project p = _projects != null ? _projects.Current : null;
            return p == null || LayerRules.IsVisible(p, layerId);
        }

        // Какие маркеры горят: выбранный элемент, вся его группа и отмеченные для группы предметы.
        private HashSet<string> HighlightedKeys(string selectedKey)
        {
            var keys = new HashSet<string>();
            if (selectedKey != null) keys.Add(selectedKey);
            Project p = _projects != null ? _projects.Current : null;
            if (p != null && _selection.SelectedPart == null && _selection.SelectedId != null)
                foreach (string id in GroupRules.MemberIds(p, _selection.SelectedId)) keys.Add(id);
            foreach (string id in _groupPicker.Ids) keys.Add(id);
            return keys;
        }

        private void AddLayersSection(List<MenuBlock> m, UiState ui)
        {
            Project p = _projects.Current;

            m.Add(MenuBlock.Label("Скрытый слой не виден и не выбирается. Заблокированный виден, но выбрать и изменить его нельзя. Состояние сохраняется в проекте, отмена работает."));
            foreach (string layer in LayerRules.ListLayers(p))
            {
                string id = layer;
                bool visible = LayerRules.IsVisible(p, id);
                bool locked = LayerRules.IsLocked(p, id);
                m.Add(MenuBlock.Label(LayerIds.NameOf(id) + " (элементов: " + LayerRules.CountElements(p, id) + ")"));
                m.Add(MenuBlock.Row(
                    MenuBlock.Check("Виден", visible, () => SetLayerVisible(id, !visible)),
                    MenuBlock.Check("Заблокирован", locked, () => SetLayerLocked(id, !locked))));
            }

            // ---- группы ----
            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Label("Группы: " + GroupRules.CountGroups(p) + ". Предмет группы двигается, поворачивается, удаляется и дублируется вместе со всей группой."));

            bool objectSelected = ui.Kind == SelectionKind.Object;
            string selected = objectSelected ? _selection.SelectedId : null;
            int groupSize = selected != null ? GroupRules.Members(p, selected).Count : 0;

            if (selected != null && groupSize >= GroupRules.MinMembers)
            {
                m.Add(MenuBlock.Status("Выбранный предмет в группе из " + groupSize + " предметов."));
                m.Add(MenuBlock.Button("Разгруппировать", UngroupSelected));
            }

            m.Add(MenuBlock.Label("Создать группу: выбирайте предметы по одному и нажимайте «Отметить», потом «Сгруппировать». Предметы на стене в группы не входят."));
            bool marked = selected != null && _groupPicker.Contains(selected);
            m.Add(MenuBlock.Button(marked ? "Снять отметку с выбранного" : "Отметить выбранный предмет",
                ToggleMarkSelected, objectSelected, marked));
            m.Add(MenuBlock.Label("Отмечено: " + _groupPicker.Count));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Сгруппировать отмеченные (" + _groupPicker.Count + ")", GroupMarked,
                    _groupPicker.Count >= GroupRules.MinMembers),
                MenuBlock.Button("Снять все отметки", ClearMarks, _groupPicker.Count > 0)));
        }

        private void SetLayerVisible(string layerId, bool visible)
        {
            if (!ToolsReady()) return;
            Report(_tools.SetLayerVisible(layerId, visible));
            AfterLayerChange();
        }

        private void SetLayerLocked(string layerId, bool locked)
        {
            if (!ToolsReady()) return;
            Report(_tools.SetLayerLocked(layerId, locked));
            AfterLayerChange();
        }

        private void AfterLayerChange()
        {
            Project p = _projects.Current;
            _selection.Refresh(p);
            _groupPicker.Refresh(p);
            OnSelectionChanged(_selection.Key);
        }

        private void ToggleMarkSelected()
        {
            if (_selection.KindOf(_projects.Current) != SelectionKind.Object) { _status = "Сначала выберите предмет."; return; }
            bool on = _groupPicker.Toggle(_selection.SelectedId);
            _status = (on ? "Предмет отмечен для группы" : "Отметка снята") + ". Отмечено: " + _groupPicker.Count + ".";
            OnSelectionChanged(_selection.Key);
        }

        private void GroupMarked()
        {
            if (!ToolsReady()) return;
            ToolResult r = _tools.Group(new List<string>(_groupPicker.Ids));
            Report(r);
            if (!r.Success) return;
            _groupPicker.Clear();
            OnSelectionChanged(_selection.Key);
        }

        private void ClearMarks()
        {
            _groupPicker.Clear();
            _status = "Отметки сняты.";
            OnSelectionChanged(_selection.Key);
        }

        private void UngroupSelected()
        {
            if (!ToolsReady() || !_selection.HasSelection) return;
            Report(_tools.Ungroup(_selection.SelectedId));
            OnSelectionChanged(_selection.Key);
        }
    }
}
