// Колонны и внутренние стены как предметы (не стены помещения) и закрепление предметов. Не зависит от Unity.
//
// Колонна - часть здания, но не стена: она стоит отдельным предметом каталога column_01 в слое «Архитектура».
// Откуда берётся:
//  - из скана: колонну, которую в настройке пространства Quest обвели как внутреннюю стену, A собирает в объём
//    «column», а ScanRoomBuilder ставит её сразу закреплённой;
//  - вручную, если скан её не нашёл: «Добавить» - «Конструкции» - «Колонна», подогнать размер и закрепить;
//  - из BIM-модели (сразу закреплённой).
// Закреплённый предмет (PlacedObject.Locked) нельзя сдвинуть, повернуть, удалить и включить в группу, пока его не открепят.
// Колонна одна на все варианты планировки: варианты различаются мебелью, а не зданием.

using System;

namespace XrInterior.ProjectData
{
    public static class StructureRules
    {
        public const string ColumnCatalogId = "column_01";
        public const string InnerWallCatalogId = "inner_wall_01";

        public static bool IsStructureId(string catalogId)
        {
            return catalogId == ColumnCatalogId || catalogId == InnerWallCatalogId;
        }

        /// <summary>Предмет - колонна или внутренняя стена (часть здания, а не мебель).</summary>
        public static bool IsStructure(PlacedObject o)
        {
            return o != null && IsStructureId(o.CatalogId);
        }

        /// <summary>Существующая закреплённая конструкция: в MR её не рисуют, видна настоящая.</summary>
        public static bool IsFixedStructure(PlacedObject o)
        {
            return IsStructure(o) && o.Locked && o.State == ElementState.Existing;
        }

        private static bool IsStructureLabel(string label)
        {
            string l = (label ?? "").Trim().ToLowerInvariant();
            return l == "column" || l == "inner_wall";
        }

        /// <summary>
        /// Размер объёма скана, у которого Y - высота. У колонн и внутренних стен высота в снимке попадает в Z
        /// (SpaceSnapshotBuilder меняет Y и Z у всех объёмов, а у них высота и так была в Y), поэтому колонна
        /// «ложилась» балкой. Колонна и стена всегда выше своей глубины: если это не так, меняем обратно.
        /// Когда снимок станет правильным, замена просто не сработает.
        /// </summary>
        public static Vec3 UprightSize(SnapshotVolume v)
        {
            float w = Math.Abs(v.Size.X), h = Math.Abs(v.Size.Y), d = Math.Abs(v.Size.Z);
            return IsStructureLabel(v.Label) && h < d ? new Vec3(w, d, h) : new Vec3(w, h, d);
        }
    }

    /// <summary>Закрепляет предмет на месте или открепляет его.</summary>
    public sealed class SetObjectLockedCommand : ICommand
    {
        private readonly string _objectId;
        private readonly bool _locked;
        private bool _old;

        public SetObjectLockedCommand(string objectId, bool locked)
        {
            if (string.IsNullOrWhiteSpace(objectId)) throw new ArgumentException("Не указан id объекта.");
            _objectId = objectId;
            _locked = locked;
        }

        public string Name { get { return _locked ? "Закрепить" : "Открепить"; } }

        public void Execute(Project project)
        {
            PlacedObject o = Find(project);
            _old = o.Locked;
            o.Locked = _locked;
        }

        public void Undo(Project project) { Find(project).Locked = _old; }

        private PlacedObject Find(Project project)
        {
            PlacedObject o = project.Objects.Find(x => x.Id == _objectId);
            if (o == null) throw new InvalidOperationException("Объект '" + _objectId + "' не найден.");
            return o;
        }
    }
}
