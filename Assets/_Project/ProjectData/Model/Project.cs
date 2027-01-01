// Корневой объект: всё содержимое файла проекта.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public class Project : ExtensibleEntity
    {
        /// <summary>Текущая версия схемы. Увеличивается при любом несовместимом изменении формата.</summary>
        public const int CurrentSchemaVersion = 1;

        public int Version { get; set; } = CurrentSchemaVersion;
        public string Id { get; set; }
        public string Name { get; set; }
        public string Units { get; set; } = "meters";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public ProjectSource Source { get; set; } = ProjectSource.Template;
        /// <summary>Выбранное здание (FR-001).</summary>
        public string BuildingId { get; set; }

        public Reference Reference { get; set; } = new Reference();

        public List<Room> Rooms { get; set; } = new List<Room>();
        public List<Wall> Walls { get; set; } = new List<Wall>();
        public List<Opening> Openings { get; set; } = new List<Opening>();
        public List<PlacedObject> Objects { get; set; } = new List<PlacedObject>();
        public List<ProjectLight> Lights { get; set; } = new List<ProjectLight>();
        /// <summary>Тип комнаты для готовых наборов мебели (RoomKind: Office, Class, Living, Corridor). null - не выбран.</summary>
        public string RoomKind { get; set; }

        public bool ShouldSerializeRoomKind() { return !string.IsNullOrEmpty(RoomKind); }

        /// <summary>Время суток (FR-114). null - не меняли, обычный день. В файл null не пишется.</summary>
        public ProjectLighting Lighting { get; set; }

        public bool ShouldSerializeLighting() { return Lighting != null; }

        public List<MaterialOverride> MaterialOverrides { get; set; } = new List<MaterialOverride>();

        public List<Variant> Variants { get; set; } = new List<Variant>();
        public string ActiveVariantId { get; set; }

        /// <summary>
        /// Предметы, которых нет в открытом варианте планировки, но которые есть в других вариантах (B-04).
        /// В Objects всегда лежат только предметы открытого варианта, поэтому весь остальной код (сцена, выбор,
        /// коллизии, материалы) про варианты ничего не знает. Пустой список в JSON не пишется.
        /// </summary>
        public List<PlacedObject> InactiveObjects { get; set; } = new List<PlacedObject>();

        /// <summary>Newtonsoft вызывает этот метод сам: пустой список не попадает в файл (старые файлы не меняются).</summary>
        public bool ShouldSerializeInactiveObjects()
        {
            return InactiveObjects != null && InactiveObjects.Count > 0;
        }

        /// <summary>Скрытые и заблокированные слои (B-13, FR-108). Пустой список в JSON не пишется.</summary>
        public List<LayerState> Layers { get; set; } = new List<LayerState>();

        public bool ShouldSerializeLayers()
        {
            return Layers != null && Layers.Count > 0;
        }

        public List<Alignment> Alignments { get; set; } = new List<Alignment>();
        public List<SpaceSnapshot> SpaceSnapshots { get; set; } = new List<SpaceSnapshot>();
        public List<ComparisonResult> ComparisonResults { get; set; } = new List<ComparisonResult>();
    }
}
