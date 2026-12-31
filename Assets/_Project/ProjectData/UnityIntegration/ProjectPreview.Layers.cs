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
            if (SelectedOpening() != null) { keys.Add(_openingId); return keys; }   // светится проём, а не вся стена
            if (selectedKey != null) keys.Add(selectedKey);
            Project p = _projects != null ? _projects.Current : null;
            if (p != null && _selection.SelectedPart == null && _selection.SelectedId != null)
                foreach (string id in GroupRules.MemberIds(p, _selection.SelectedId)) keys.Add(id);
            foreach (string id in _groupPicker.Ids) keys.Add(id);
            return keys;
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

        private bool _collect;   // «Ещё»: каждый следующий выбранный предмет сам добавляется к отмеченным

        private void StartCollecting()
        {
            if (_selection.KindOf(_projects.Current) != SelectionKind.Object) { _status = "Сначала выберите предмет."; return; }
            _collect = true;
            OnSelectionChanged(_selection.Key);
            _status = "Выберите лучом остальные предметы, потом нажмите «Сгруппировать».";
        }

        // Вызывается при каждой смене выбора.
        private void CollectForGroup()
        {
            Project p = _projects != null ? _projects.Current : null;
            if (!_collect || p == null || _selection.KindOf(p) != SelectionKind.Object) return;
            if (_groupPicker.Contains(_selection.SelectedId)) return;
            _groupPicker.Toggle(_selection.SelectedId);
            _status = "Отмечено предметов: " + _groupPicker.Count + ".";
        }

        private void UnmarkSelected()
        {
            _collect = false;
            if (_groupPicker.Contains(_selection.SelectedId)) _groupPicker.Toggle(_selection.SelectedId);
            _status = "Отметка снята. Отмечено: " + _groupPicker.Count + ".";
            _collect = _groupPicker.Count > 0;
            _selection.Clear();
        }

        private void GroupMarked()
        {
            if (!ToolsReady()) return;
            ToolResult r = _tools.Group(new List<string>(_groupPicker.Ids));
            Report(r);
            if (!r.Success) return;
            _collect = false;
            _groupPicker.Clear();
            OnSelectionChanged(_selection.Key);
        }

        private void ClearMarks()
        {
            _collect = false;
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
