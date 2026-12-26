// Инструменты редактора для колонн: поставить вручную, подогнать под настоящую, закрепить.
// В отличие от мебели, колонна не прыгает по сетке 0,05 м и 15°: её подгоняют под реальную с точностью до 1 см и 1°.

using System;

namespace XrInterior.ProjectData
{
    public sealed partial class EditorTools
    {
        public const float StructureMinSize = 0.1f;
        public const float StructureMaxSize = 5f;
        private const float DefaultColumnSize = 0.5f;

        /// <summary>
        /// Ставит колонну рядом с точкой near (не вплотную, чтобы не оказаться внутри неё): высота - как у помещения,
        /// поворот - вдоль ближайшей стены. Колонна появляется незакреплённой, её id - в ObjectId.
        /// </summary>
        public ToolResult AddColumn(PlanPoint near)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            if (p.Rooms.Count == 0) return ToolResult.Fail("В проекте нет помещения.");
            string layerBlock = LayerRules.LayerLockReason(p, LayerIds.Architecture);
            if (layerBlock != null) return ToolResult.Fail("Нельзя поставить колонну: " + layerBlock);
            CatalogItem item = _catalog.GetItem(StructureRules.ColumnCatalogId);
            if (item == null) return ToolResult.Fail("В каталоге нет колонны.");

            Room room = RoomFor(p, near);
            if (!PlanGeometry.Contains(room.Boundary, near.X, near.Z)) near = PlanGeometry.InteriorPoint(room.Boundary);

            var column = new PlacedObject
            {
                Id = IdGenerator.New("obj"),
                CatalogId = item.Id,
                Rotation = new Vec3(0f, YawOfNearestWall(p, near, room.Floor), 0f),
                Scale = new Vec3(DefaultColumnSize / item.Size.X, room.Height / item.Size.Y, DefaultColumnSize / item.Size.Z),
                Position = new Vec3(near.X, room.Elevation, near.Z),
                Layer = LayerIds.Architecture,
                State = ElementState.Existing
            };

            // Ближайшее свободное место по кругам вокруг точки. С настоящей комнатой не сверяемся:
            // колонну как раз и ставят туда, где стоит настоящая.
            bool found = false;
            for (float r = 0.8f; r <= 3f && !found; r += 0.3f)
                for (int i = 0; i < 12 && !found; i++)
                {
                    double a = i * Math.PI / 6.0;   // первая попытка - вперёд по оси Z
                    float x = near.X + (float)Math.Sin(a) * r, z = near.Z + (float)Math.Cos(a) * r;
                    if (!PlanGeometry.Contains(room.Boundary, x, z)) continue;
                    var position = new Vec3(Round(x), room.Elevation, Round(z));
                    PlacedObject probe = CloneFull(column, position, column.Rotation);
                    if (CollisionService.CheckObject(p, probe, _catalog, null, room.Floor).HasCollisions) continue;
                    column.Position = position;
                    found = true;
                }

            string error = Exec(new AddObjectCommand(column, "Поставить колонну"));
            if (error != null) return ToolResult.Fail("Не удалось поставить колонну: " + error);
            return ToolResult.Ok("Колонна поставлена. Подгоните её под настоящую и нажмите «Закрепить».", null, column.Id);
        }

        /// <summary>
        /// Подгонка колонны: сдвиг вдоль её ширины и глубины, изменение ширины и глубины (метры), поворот (градусы).
        /// </summary>
        public ToolResult AdjustStructure(string objectId, float side, float forward, float width, float depth, float yaw)
        {
            Project p; PlacedObject obj; CatalogItem item;
            ToolResult fail = Resolve(objectId, out p, out obj, out item);
            if (fail != null) return fail;
            if (!StructureRules.IsStructure(obj)) return ToolResult.Fail("Так подгоняются только колонны.");

            float w = Clamp(Math.Abs(obj.Scale.X) * item.Size.X + width), d = Clamp(Math.Abs(obj.Scale.Z) * item.Size.Z + depth);
            double t = obj.Rotation.Y * Math.PI / 180.0;
            float x = obj.Position.X + (float)(Math.Cos(t) * side + Math.Sin(t) * forward);
            float z = obj.Position.Z + (float)(-Math.Sin(t) * side + Math.Cos(t) * forward);
            return ApplyStructure(p, obj, x, z, obj.Rotation.Y + yaw,
                new Vec3(w / item.Size.X, obj.Scale.Y, d / item.Size.Z), "Подогнать колонну");
        }

        /// <summary>Закрепляет предмет (его нельзя будет сдвинуть, повернуть и удалить) или открепляет.</summary>
        public ToolResult SetLocked(string objectId, bool locked)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            PlacedObject obj = p.Objects.Find(o => o.Id == objectId);
            if (obj == null) return ToolResult.Fail("Предмет не найден.");
            string layer = LayerRules.LockReason(p, objectId);
            if (layer != null) return ToolResult.Fail("Нельзя изменить: " + layer);
            if (locked && GroupRules.IsGrouped(p, objectId)) return ToolResult.Fail("Предмет в группе: сначала разгруппируйте её.");
            if (obj.Locked == locked) return ToolResult.Ok(locked ? "Уже закреплено." : "Не закреплено.");
            string error = Exec(new SetObjectLockedCommand(objectId, locked));
            if (error != null) return ToolResult.Fail("Не удалось: " + error);
            return ToolResult.Ok("«" + NameOf(obj) + "»: " + (locked ? "закреплено, сдвинуть нельзя." : "откреплено."));
        }

        private ToolResult ApplyStructure(Project p, PlacedObject obj, float x, float z, float yaw, Vec3 scale, string name)
        {
            if (!InsideRoom(p, FloorOf(p), x, z)) return ToolResult.Fail("Нельзя: колонна окажется за стенами помещения.");
            float a = yaw % 360f;
            if (a < 0f) a += 360f;
            string error = Exec(new SetObjectTransformCommand(obj.Id, new Vec3(Round(x), obj.Position.Y, Round(z)),
                new Vec3(0f, a, 0f), scale, name));
            return error != null ? ToolResult.Fail("Не удалось: " + error) : ToolResult.Ok("Колонна подогнана.");
        }

        private static float Clamp(float v) { return Math.Max(StructureMinSize, Math.Min(StructureMaxSize, v)); }

        // Угол ближайшей стены, приведённый к -45..45°: стены скана почти никогда не идут ровно по осям.
        private static float YawOfNearestWall(Project p, PlanPoint near, int floor)
        {
            float best = float.MaxValue, yaw = 0f;
            foreach (Wall w in PlacementService.WallsOnFloor(p, floor))
            {
                float along;
                if (WallRules.Length(w) < MinWallLength) continue;
                float d = PlanGeometry.DistanceToSegment(near, w.A, w.B, out along);
                if (d >= best) continue;
                best = d;
                yaw = (float)(Math.Atan2(-(w.B.Z - w.A.Z), w.B.X - w.A.X) * 180.0 / Math.PI);
            }
            yaw -= 90f * (float)Math.Round(yaw / 90f);
            return (float)Math.Round(yaw, 2);
        }
    }
}
