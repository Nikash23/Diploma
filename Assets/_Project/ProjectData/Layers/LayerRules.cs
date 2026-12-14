// Слои (B-13, FR-108): скрытие и блокировка выбора. Не зависит от Unity.
//
// К какому слою относится элемент:
//  - предметы и светильники - по своему полю Layer (обычно «мебель» и «освещение»);
//  - помещения (пол, потолок), стены, окна и двери - всегда «архитектура».
// Скрытый слой не рисуется и не выбирается. Заблокированный рисуется, но выбрать и изменить его элементы нельзя.

using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class LayerRules
    {
        /// <summary>Состояние слоя из проекта или null, если слой в обычном состоянии (виден, не заблокирован).</summary>
        public static LayerState Find(Project project, string layerId)
        {
            if (project == null || project.Layers == null || layerId == null) return null;
            return project.Layers.Find(l => l != null && l.Id == layerId);
        }

        public static bool IsVisible(Project project, string layerId)
        {
            LayerState s = Find(project, layerId);
            return s == null || s.Visible;
        }

        public static bool IsLocked(Project project, string layerId)
        {
            LayerState s = Find(project, layerId);
            return s != null && s.Locked;
        }

        /// <summary>Элементы слоя можно выбирать и менять: слой виден и не заблокирован.</summary>
        public static bool IsEditable(Project project, string layerId)
        {
            return IsVisible(project, layerId) && !IsLocked(project, layerId);
        }

        /// <summary>
        /// Слой элемента по его id: предмета, светильника, стены, проёма или помещения. null - элемента нет.
        /// </summary>
        public static string LayerOf(Project project, string elementId)
        {
            if (project == null || elementId == null) return null;
            PlacedObject o = project.Objects.Find(x => x.Id == elementId);
            if (o != null) return o.Layer ?? LayerIds.Furniture;
            ProjectLight l = project.Lights.Find(x => x.Id == elementId);
            if (l != null) return l.Layer ?? LayerIds.Lighting;
            if (project.Walls.Exists(x => x.Id == elementId)
                || project.Openings.Exists(x => x.Id == elementId)
                || project.Rooms.Exists(x => x.Id == elementId))
                return LayerIds.Architecture;
            return null;
        }

        /// <summary>Элемент виден (его слой не скрыт). Неизвестный элемент считается видимым.</summary>
        public static bool IsElementVisible(Project project, string elementId)
        {
            string layer = LayerOf(project, elementId);
            return layer == null || IsVisible(project, layer);
        }

        /// <summary>Элемент можно выбрать и изменить. Неизвестный элемент - нельзя.</summary>
        public static bool IsElementEditable(Project project, string elementId)
        {
            string layer = LayerOf(project, elementId);
            return layer != null && IsEditable(project, layer);
        }

        /// <summary>
        /// Почему элемент нельзя менять: «Слой «Мебель» заблокирован.» и т. п. null - менять можно (или элемента нет:
        /// это сообщат сами инструменты).
        /// </summary>
        public static string LockReason(Project project, string elementId)
        {
            string layer = LayerOf(project, elementId);
            return layer == null ? null : LayerLockReason(project, layer);
        }

        /// <summary>Почему в слой нельзя добавлять и в нём нельзя менять элементы. null - можно.</summary>
        public static string LayerLockReason(Project project, string layerId)
        {
            if (!IsVisible(project, layerId))
                return "Слой «" + LayerIds.NameOf(layerId) + "» скрыт. Включите его в разделе «Слои и группы».";
            if (IsLocked(project, layerId))
                return "Слой «" + LayerIds.NameOf(layerId) + "» заблокирован. Снимите блокировку в разделе «Слои и группы».";
            return null;
        }

        /// <summary>Слои для меню: сначала базовые, потом встретившиеся в проекте нестандартные.</summary>
        public static List<string> ListLayers(Project project)
        {
            var result = new List<string>(LayerIds.All);
            if (project == null) return result;
            foreach (PlacedObject o in project.Objects)
                if (o.Layer != null && !result.Contains(o.Layer)) result.Add(o.Layer);
            foreach (ProjectLight l in project.Lights)
                if (l.Layer != null && !result.Contains(l.Layer)) result.Add(l.Layer);
            return result;
        }

        /// <summary>Сколько элементов в слое (для подписи в меню).</summary>
        public static int CountElements(Project project, string layerId)
        {
            if (project == null) return 0;
            int n = 0;
            if (layerId == LayerIds.Architecture) n += project.Walls.Count + project.Openings.Count + project.Rooms.Count;
            foreach (PlacedObject o in project.Objects) if ((o.Layer ?? LayerIds.Furniture) == layerId) n++;
            foreach (ProjectLight l in project.Lights) if ((l.Layer ?? LayerIds.Lighting) == layerId) n++;
            return n;
        }
    }

    /// <summary>
    /// Скрывает или показывает слой и блокирует или разблокирует его (FR-108). Состояние сохраняется в проекте.
    /// Undo возвращает прежнее состояние. Слой в обычном состоянии (виден, не заблокирован) из списка убирается,
    /// чтобы файл проекта без скрытых слоёв не менялся.
    /// </summary>
    public sealed class SetLayerStateCommand : ICommand
    {
        private readonly string _layerId;
        private readonly bool _visible;
        private readonly bool _locked;

        private bool _hadEntry;
        private int _oldIndex;
        private LayerState _oldEntry;
        private bool _oldVisible;
        private bool _oldLocked;

        public SetLayerStateCommand(string layerId, bool visible, bool locked, string name = null)
        {
            if (string.IsNullOrWhiteSpace(layerId)) throw new System.ArgumentException("Не указан слой.");
            _layerId = layerId;
            _visible = visible;
            _locked = locked;
            Name = name ?? DefaultName(layerId, visible, locked);
        }

        public string Name { get; }

        private static string DefaultName(string layerId, bool visible, bool locked)
        {
            string what = !visible ? "Скрыть" : (locked ? "Заблокировать" : "Показать");
            return what + " слой «" + LayerIds.NameOf(layerId) + "»";
        }

        public void Execute(Project project)
        {
            if (project.Layers == null) project.Layers = new List<LayerState>();
            _oldIndex = project.Layers.FindIndex(l => l != null && l.Id == _layerId);
            _hadEntry = _oldIndex >= 0;
            _oldEntry = _hadEntry ? project.Layers[_oldIndex] : null;
            _oldVisible = _hadEntry ? _oldEntry.Visible : true;
            _oldLocked = _hadEntry && _oldEntry.Locked;

            bool normal = _visible && !_locked;
            if (normal)
            {
                if (_hadEntry) project.Layers.RemoveAt(_oldIndex);
                return;
            }
            if (_hadEntry)
            {
                _oldEntry.Visible = _visible;
                _oldEntry.Locked = _locked;
            }
            else project.Layers.Add(new LayerState { Id = _layerId, Visible = _visible, Locked = _locked });
        }

        public void Undo(Project project)
        {
            if (project.Layers == null) project.Layers = new List<LayerState>();
            int index = project.Layers.FindIndex(l => l != null && l.Id == _layerId);
            if (_hadEntry)
            {
                _oldEntry.Visible = _oldVisible;
                _oldEntry.Locked = _oldLocked;
                if (index < 0) project.Layers.Insert(System.Math.Min(_oldIndex, project.Layers.Count), _oldEntry);
            }
            else if (index >= 0) project.Layers.RemoveAt(index);
        }
    }
}
