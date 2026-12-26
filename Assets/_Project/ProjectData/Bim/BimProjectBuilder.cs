// Проект по BIM-модели (B-03, FR-007): источник Bim, помещение, стены, колонны, двери, окна и мебель.
//
// Стены и проёмы строит тот же ScanRoomBuilder, что и для скана: и там, и тут на входе контур по внутренним
// поверхностям стен и проёмы. Поэтому помещение из BIM ведёт себя как любое другое: редактор, материалы, варианты,
// отмена, сохранение, экспорт и открытие в VR и MR работают без особых случаев.
//
// Всё построенное - «существующее» (Existing): модель описывает то, что уже есть в здании. Мебель при этом обычная:
// её можно двигать, удалять и перекрашивать. SourceId у неё пустой, это не мебель из скана.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public static class BimProjectBuilder
    {
        /// <summary>
        /// Создаёт проект по описанию BIM-модели и делает его текущим.
        /// Если по описанию построить помещение нельзя, бросает ArgumentException и проект НЕ создаёт.
        /// </summary>
        public static Project CreateFromBim(IProjectService projects, string projectName, BimModel model, ICatalogService catalog)
        {
            if (projects == null) throw new ArgumentNullException(nameof(projects));

            // Сначала строим, чтобы при ошибке не остался пустой проект.
            ScanBuildResult built = Build(model, catalog);
            if (built.Room == null)
                throw new ArgumentException("По BIM-модели не построить помещение: " + string.Join(" ", built.Warnings));

            Project project = projects.Create(projectName, ProjectSource.Bim, model.BuildingId);
            project.Rooms.Add(built.Room);
            project.Walls.AddRange(built.Walls);
            project.Openings.AddRange(built.Openings);
            project.Objects.AddRange(built.Objects);

            AddMaterial(project, built.Room.Id, MaterialSlots.Floor, model.FloorMaterialId);
            AddMaterial(project, built.Room.Id, MaterialSlots.Ceiling, model.CeilingMaterialId);
            foreach (Wall w in built.Walls) AddMaterial(project, w.Id, MaterialSlots.Surface, model.WallMaterialId);

            projects.MarkChanged();
            projects.Save();
            return project;
        }

        /// <summary>Строит помещение и мебель, в проект не добавляет. Что пропущено - в Warnings.</summary>
        public static ScanBuildResult Build(BimModel model, ICatalogService catalog)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));

            var shape = new SpaceSnapshot { Id = "bim_" + model.Id, RoomHeight = model.Height, FloorHeight = 0f };
            shape.FloorBoundary.AddRange(model.Contour);
            for (int i = 0; i < model.Openings.Count; i++)
            {
                BimOpening o = model.Openings[i];
                shape.Planes.Add(new SnapshotPlane
                {
                    Id = "bim_opening_" + i.ToString("00"),
                    Kind = o.Type == OpeningType.Door ? SnapshotPlaneKind.Door : SnapshotPlaneKind.Window,
                    Center = new Vec3(o.X, o.SillHeight + o.Height / 2f, o.Z),
                    Size = new Size2(o.Width, o.Height)
                });
            }

            ScanBuildResult result = ScanRoomBuilder.Build(shape, new ScanBuildOptions { RoomName = model.Name, Floor = model.Floor });
            if (result.Room == null) return result;

            foreach (BimColumn c in model.Columns) AddColumn(result, c, catalog);

            foreach (BimItem item in model.Items)
            {
                string skip;
                PlacedObject obj = MakeObject(item, catalog, out skip);
                if (obj != null) result.Objects.Add(obj);
                else result.Warnings.Add(skip);
            }
            return result;
        }

        // Колонна - закреплённый предмет, а не стена (см. StructureRules).
        private static void AddColumn(ScanBuildResult result, BimColumn c, ICatalogService catalog)
        {
            CatalogItem item = catalog != null ? catalog.GetItem(StructureRules.ColumnCatalogId) : null;
            if (item == null) { result.Warnings.Add("Колонна пропущена: в каталоге нет «" + StructureRules.ColumnCatalogId + "»."); return; }
            result.Objects.Add(new PlacedObject
            {
                Id = IdGenerator.New("obj"),
                CatalogId = item.Id,
                Position = new Vec3((c.MinX + c.MaxX) / 2f, 0f, (c.MinZ + c.MaxZ) / 2f),
                Scale = new Vec3((c.MaxX - c.MinX) / item.Size.X, result.Room.Height / item.Size.Y, (c.MaxZ - c.MinZ) / item.Size.Z),
                Layer = LayerIds.Architecture,
                State = ElementState.Existing,
                Locked = true
            });
        }

        private static PlacedObject MakeObject(BimItem item, ICatalogService catalog, out string skip)
        {
            skip = null;
            CatalogItem known = catalog != null ? catalog.GetItem(item.CatalogId) : null;
            if (known == null)
            {
                skip = "Предмет «" + (item.Name ?? item.CatalogId) + "» пропущен: в каталоге нет «" + item.CatalogId + "».";
                return null;
            }
            Vec3 scale = Vec3.One;
            if (item.Size.HasValue && known.Size.X > 0f && known.Size.Y > 0f && known.Size.Z > 0f)
                scale = new Vec3(item.Size.Value.X / known.Size.X, item.Size.Value.Y / known.Size.Y, item.Size.Value.Z / known.Size.Z);
            return new PlacedObject
            {
                Id = IdGenerator.New("obj"),
                CatalogId = known.Id,
                Position = new Vec3(item.X, 0f, item.Z),
                Rotation = new Vec3(0f, item.RotationY, 0f),
                Scale = scale,
                Layer = LayerIds.Furniture,
                State = ElementState.Existing
            };
        }

        private static void AddMaterial(Project project, string targetId, string slot, string materialId)
        {
            if (string.IsNullOrEmpty(materialId)) return;
            project.MaterialOverrides.Add(new MaterialOverride { TargetId = targetId, Slot = slot, MaterialId = materialId });
        }
    }
}
