// Группы (B-13, FR-110): несколько предметов объединяются и двигаются, поворачиваются, удаляются и дублируются вместе.
// Группа - это просто одинаковое поле GroupId у предметов. Отдельного списка групп в проекте нет.
// Не зависит от Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class GroupRules
    {
        /// <summary>Минимум предметов в группе.</summary>
        public const int MinMembers = 2;

        /// <summary>
        /// Предметы открытого варианта, которые двигаются вместе с этим: вся его группа (в порядке списка Objects)
        /// или только он сам. Пусто - предмета нет.
        /// </summary>
        public static List<PlacedObject> Members(Project project, string objectId)
        {
            var result = new List<PlacedObject>();
            if (project == null || objectId == null) return result;
            PlacedObject obj = project.Objects.Find(o => o.Id == objectId);
            if (obj == null) return result;
            if (string.IsNullOrEmpty(obj.GroupId)) { result.Add(obj); return result; }
            foreach (PlacedObject o in project.Objects)
                if (o.GroupId == obj.GroupId) result.Add(o);
            return result;
        }

        /// <summary>Предмет входит в группу хотя бы из двух предметов открытого варианта.</summary>
        public static bool IsGrouped(Project project, string objectId)
        {
            return Members(project, objectId).Count >= MinMembers;
        }

        /// <summary>Id всех предметов группы (или только самого предмета). Нужно для подсветки.</summary>
        public static List<string> MemberIds(Project project, string objectId)
        {
            var ids = new List<string>();
            foreach (PlacedObject o in Members(project, objectId)) ids.Add(o.Id);
            return ids;
        }

        /// <summary>Сколько групп в открытом варианте.</summary>
        public static int CountGroups(Project project)
        {
            if (project == null) return 0;
            var counts = new Dictionary<string, int>();
            foreach (PlacedObject o in project.Objects)
            {
                if (string.IsNullOrEmpty(o.GroupId)) continue;
                int n;
                counts.TryGetValue(o.GroupId, out n);
                counts[o.GroupId] = n + 1;
            }
            int groups = 0;
            foreach (int n in counts.Values) if (n >= MinMembers) groups++;
            return groups;
        }
    }

    /// <summary>
    /// Объединяет предметы в одну группу (FR-110). Предметы, уже входившие в другие группы, переходят в новую.
    /// Undo возвращает прежние группы.
    /// </summary>
    public sealed class GroupObjectsCommand : ICommand
    {
        private readonly List<string> _ids;
        private readonly string _groupId;
        private readonly Dictionary<string, string> _oldGroups = new Dictionary<string, string>();

        public GroupObjectsCommand(IEnumerable<string> objectIds, string groupId = null, string name = "Сгруппировать")
        {
            if (objectIds == null) throw new ArgumentNullException(nameof(objectIds));
            _ids = new List<string>();
            foreach (string id in objectIds)
                if (!string.IsNullOrWhiteSpace(id) && !_ids.Contains(id)) _ids.Add(id);
            if (_ids.Count < GroupRules.MinMembers)
                throw new ArgumentException("Для группы нужно не меньше " + GroupRules.MinMembers + " предметов.");
            _groupId = string.IsNullOrWhiteSpace(groupId) ? IdGenerator.New("grp") : groupId;
            Name = name;
        }

        public string Name { get; }

        /// <summary>Id создаваемой группы.</summary>
        public string GroupId { get { return _groupId; } }

        public void Execute(Project project)
        {
            var found = new List<PlacedObject>();
            foreach (string id in _ids)
            {
                PlacedObject o = project.Objects.Find(x => x.Id == id);
                if (o == null) throw new InvalidOperationException("Предмет '" + id + "' не найден.");
                found.Add(o);
            }
            _oldGroups.Clear();
            foreach (PlacedObject o in found)
            {
                _oldGroups[o.Id] = o.GroupId;
                o.GroupId = _groupId;
            }
        }

        public void Undo(Project project)
        {
            foreach (KeyValuePair<string, string> pair in _oldGroups)
            {
                PlacedObject o = FindAnywhere(project, pair.Key);
                if (o != null) o.GroupId = pair.Value;
            }
        }

        internal static PlacedObject FindAnywhere(Project project, string id)
        {
            PlacedObject o = project.Objects.Find(x => x.Id == id);
            if (o == null && project.InactiveObjects != null) o = project.InactiveObjects.Find(x => x.Id == id);
            return o;
        }
    }

    /// <summary>
    /// Разгруппировывает: убирает GroupId у всех предметов группы, в том числе у тех, что сейчас в других вариантах.
    /// Undo собирает группу обратно.
    /// </summary>
    public sealed class UngroupCommand : ICommand
    {
        private readonly string _groupId;
        private readonly List<string> _members = new List<string>();

        public UngroupCommand(string groupId, string name = "Разгруппировать")
        {
            if (string.IsNullOrWhiteSpace(groupId)) throw new ArgumentException("Не указана группа.");
            _groupId = groupId;
            Name = name;
        }

        public string Name { get; }

        public void Execute(Project project)
        {
            _members.Clear();
            foreach (PlacedObject o in project.Objects)
                if (o.GroupId == _groupId) _members.Add(o.Id);
            if (project.InactiveObjects != null)
                foreach (PlacedObject o in project.InactiveObjects)
                    if (o.GroupId == _groupId) _members.Add(o.Id);
            if (_members.Count == 0) throw new InvalidOperationException("Группа не найдена.");

            foreach (string id in _members) GroupObjectsCommand.FindAnywhere(project, id).GroupId = null;
        }

        public void Undo(Project project)
        {
            foreach (string id in _members)
            {
                PlacedObject o = GroupObjectsCommand.FindAnywhere(project, id);
                if (o != null) o.GroupId = _groupId;
            }
        }
    }
}
