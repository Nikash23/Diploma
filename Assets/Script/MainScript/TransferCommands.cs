using System.Collections.Generic;
using XrInterior.ProjectData;
using ProjectAlignment = XrInterior.ProjectData.Alignment;

namespace XRInterior.Transfer
{
    /// <summary>
    /// Команда редактора (ICommand B): положить снимок пространства в проект (A-09, FR-212, FR-213).
    /// replaceExisting = true: в проекте остаётся один снимок (старый заменяется новым).
    /// Undo возвращает прежний список снимков.
    /// </summary>
    public sealed class SetSpaceSnapshotCommand : ICommand
    {
        private readonly SpaceSnapshot _snapshot;
        private readonly bool _replaceExisting;
        private List<SpaceSnapshot> _before;

        public SetSpaceSnapshotCommand(SpaceSnapshot snapshot, bool replaceExisting)
        {
            _snapshot = snapshot;
            _replaceExisting = replaceExisting;
        }

        public string Name => "Сохранить снимок пространства";

        public void Execute(Project project)
        {
            _before = new List<SpaceSnapshot>(project.SpaceSnapshots);
            if (_replaceExisting) project.SpaceSnapshots.Clear();
            project.SpaceSnapshots.Add(_snapshot);
        }

        public void Undo(Project project)
        {
            project.SpaceSnapshots.Clear();
            if (_before != null) project.SpaceSnapshots.AddRange(_before);
        }
    }

    /// <summary>
    /// Команда редактора: записать привязку проекта для платформы (Quest).
    /// Запись с той же платформой заменяется. Undo возвращает прежний список.
    /// </summary>
    public sealed class SetAlignmentCommand : ICommand
    {
        private readonly ProjectAlignment _alignment;
        private List<ProjectAlignment> _before;

        public SetAlignmentCommand(ProjectAlignment alignment)
        {
            _alignment = alignment;
        }

        public string Name => "Сохранить привязку к комнате";

        public void Execute(Project project)
        {
            _before = new List<ProjectAlignment>(project.Alignments);
            project.Alignments.RemoveAll(a => a != null && a.Platform == _alignment.Platform);
            project.Alignments.Add(_alignment);
        }

        public void Undo(Project project)
        {
            project.Alignments.Clear();
            if (_before != null) project.Alignments.AddRange(_before);
        }
    }
}
