// Инструменты редактора для слоёв и групп (B-13, FR-108, FR-110). Продолжение EditorTools.
//
// Правила групп:
//  - в группу входят минимум два предмета открытого варианта; предметы на стене в группы не входят
//    (их положение задаёт стена, вместе с мебелью на полу они двигаться не могут);
//  - если выбранный предмет в группе, перемещение, поворот, удаление и дублирование действуют на всю группу
//    одной командой (одна запись в истории undo);
//  - группа сдвигается так, чтобы выбранный предмет встал в точку (с привязкой к сетке), остальные - на тот же сдвиг;
//  - группа поворачивается вокруг своего центра, каждый предмет - на тот же угол;
//  - пересечения предметов группы друг с другом не считаются; с остальным - как у одиночного предмета.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed partial class EditorTools
    {
        private const string GroupedWallItemMessage = "Предметы на стене не входят в группы. Сначала разгруппируйте.";

        // ---------------------------------------------------------------------
        // Слои
        // ---------------------------------------------------------------------

        /// <summary>Скрывает или показывает слой.</summary>
        public ToolResult SetLayerVisible(string layerId, bool visible)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            if (LayerRules.IsVisible(p, layerId) == visible)
                return ToolResult.Ok("Слой «" + LayerIds.NameOf(layerId) + "» уже " + (visible ? "виден." : "скрыт."));
            string error = Exec(new SetLayerStateCommand(layerId, visible, LayerRules.IsLocked(p, layerId),
                (visible ? "Показать" : "Скрыть") + " слой «" + LayerIds.NameOf(layerId) + "»"));
            if (error != null) return ToolResult.Fail(error);
            return ToolResult.Ok("Слой «" + LayerIds.NameOf(layerId) + "» " + (visible ? "показан." : "скрыт."));
        }

        /// <summary>Блокирует или разблокирует выбор элементов слоя.</summary>
        public ToolResult SetLayerLocked(string layerId, bool locked)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            if (LayerRules.IsLocked(p, layerId) == locked)
                return ToolResult.Ok("Слой «" + LayerIds.NameOf(layerId) + "» уже " + (locked ? "заблокирован." : "разблокирован."));
            string error = Exec(new SetLayerStateCommand(layerId, LayerRules.IsVisible(p, layerId), locked,
                (locked ? "Заблокировать" : "Разблокировать") + " слой «" + LayerIds.NameOf(layerId) + "»"));
            if (error != null) return ToolResult.Fail(error);
            return ToolResult.Ok("Слой «" + LayerIds.NameOf(layerId) + "» " + (locked ? "заблокирован." : "разблокирован."));
        }

        // Элемент скрытого или заблокированного слоя менять нельзя. null - можно.
        private static ToolResult LockCheck(Project p, string elementId)
        {
            string reason = LayerRules.LockReason(p, elementId);
            if (reason != null) return ToolResult.Fail("Нельзя изменить: " + reason);
            PlacedObject obj = p.Objects.Find(o => o.Id == elementId);
            return obj != null && obj.Locked ? ToolResult.Fail("Нельзя изменить: предмет закреплён. Сначала открепите его.") : null;
        }

        // ---------------------------------------------------------------------
        // Создание и роспуск групп
        // ---------------------------------------------------------------------

        /// <summary>
        /// Объединяет предметы в группу. Если какой-то из них уже был в группе, в новую группу попадает вся его старая
        /// группа. В ObjectId результата - id новой группы.
        /// </summary>
        public ToolResult Group(IEnumerable<string> objectIds)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            if (objectIds == null) return ToolResult.Fail("Не выбраны предметы.");

            var ids = new List<string>();
            foreach (string id in objectIds)
            {
                PlacedObject obj = p.Objects.Find(o => o.Id == id);
                if (obj == null) return ToolResult.Fail("Предмет не найден: " + id + ".");
                ToolResult locked = LockCheck(p, id);
                if (locked != null) return locked;
                if (StructureRules.IsStructure(obj)) return ToolResult.Fail("Колонны в группы не входят.");
                CatalogItem item = _catalog.GetItem(obj.CatalogId);
                if (item != null && item.Placement == PlacementRule.Wall)
                    return ToolResult.Fail("«" + item.Name + "» висит на стене: предметы на стене не входят в группы.");
                foreach (PlacedObject member in GroupRules.Members(p, id))
                    if (!ids.Contains(member.Id)) ids.Add(member.Id);
            }

            if (ids.Count < GroupRules.MinMembers)
                return ToolResult.Fail("Для группы нужно не меньше " + GroupRules.MinMembers + " предметов.");

            // Все выбранные уже в одной группе - делать нечего.
            string first = p.Objects.Find(o => o.Id == ids[0]).GroupId;
            if (!string.IsNullOrEmpty(first) && ids.TrueForAll(id => p.Objects.Find(o => o.Id == id).GroupId == first)
                && GroupRules.Members(p, ids[0]).Count == ids.Count)
                return ToolResult.Ok("Эти предметы уже в одной группе.", null, first);

            var command = new GroupObjectsCommand(ids, null, "Сгруппировать (" + ids.Count + ")");
            string error = Exec(command);
            if (error != null) return ToolResult.Fail("Не удалось сгруппировать: " + error);
            return ToolResult.Ok("Сгруппировано предметов: " + ids.Count + ".", null, command.GroupId);
        }

        /// <summary>Разгруппировывает группу, в которую входит предмет.</summary>
        public ToolResult Ungroup(string objectId)
        {
            Project p = _projects.Current;
            if (p == null) return ToolResult.Fail("Нет открытого проекта.");
            PlacedObject obj = p.Objects.Find(o => o.Id == objectId);
            if (obj == null) return ToolResult.Fail("Предмет не найден.");
            if (string.IsNullOrEmpty(obj.GroupId)) return ToolResult.Fail("Предмет не в группе.");
            ToolResult locked = LockCheck(p, objectId);
            if (locked != null) return locked;

            int count = GroupRules.Members(p, objectId).Count;
            string error = Exec(new UngroupCommand(obj.GroupId));
            if (error != null) return ToolResult.Fail("Не удалось разгруппировать: " + error);
            return ToolResult.Ok("Группа распущена (предметов: " + count + ").");
        }

        // ---------------------------------------------------------------------
        // Действия над группой
        // ---------------------------------------------------------------------

        // Проверка группы перед действием: все предметы можно менять и все есть в каталоге, на стене никого нет.
        private ToolResult CheckGroup(Project p, List<PlacedObject> members, out List<CatalogItem> items)
        {
            items = new List<CatalogItem>();
            foreach (PlacedObject m in members)
            {
                ToolResult locked = LockCheck(p, m.Id);
                if (locked != null) return locked;
                CatalogItem item = _catalog.GetItem(m.CatalogId);
                if (item == null)
                    return ToolResult.Fail("Предмета '" + m.CatalogId + "' нет в каталоге, действие с группой недоступно.");
                if (item.Placement == PlacementRule.Wall) return ToolResult.Fail(GroupedWallItemMessage);
                items.Add(item);
            }
            return null;
        }

        private ToolResult MoveGroupTo(Project p, PlacedObject leader, PlanPoint target)
        {
            List<PlacedObject> members = GroupRules.Members(p, leader.Id);
            List<CatalogItem> items;
            ToolResult fail = CheckGroup(p, members, out items);
            if (fail != null) return fail;

            float dx = GridSnap.Snap(target.X, _snap.PositionStep) - leader.Position.X;
            float dz = GridSnap.Snap(target.Z, _snap.PositionStep) - leader.Position.Z;
            if (Math.Abs(dx) < 0.0005f && Math.Abs(dz) < 0.0005f) return ToolResult.Ok("Группа уже на месте.");

            var moved = new List<PlacedObject>();
            foreach (PlacedObject m in members)
                moved.Add(CloneFull(m, new Vec3(Round(m.Position.X + dx), m.Position.Y, Round(m.Position.Z + dz)), m.Rotation));

            return ApplyGroupTransform(p, members, moved, "Переместить группу",
                "Группа перемещена (предметов: " + members.Count + ").", "Нельзя переместить группу");
        }

        private ToolResult RotateGroup(Project p, PlacedObject leader, float degrees)
        {
            List<PlacedObject> members = GroupRules.Members(p, leader.Id);
            List<CatalogItem> items;
            ToolResult fail = CheckGroup(p, members, out items);
            if (fail != null) return fail;

            // Угол - кратный шагу поворота, как у одиночного предмета.
            float step = _snap.RotationStepDegrees;
            float angle = step > 0f ? (float)Math.Round(degrees / step) * step : degrees;
            if (Math.Abs(angle) < 0.01f) return ToolResult.Ok("Группа не повёрнута: угол меньше шага.");

            // Центр группы - середина рамки, охватывающей точки привязки предметов.
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (PlacedObject m in members)
            {
                minX = Math.Min(minX, m.Position.X); maxX = Math.Max(maxX, m.Position.X);
                minZ = Math.Min(minZ, m.Position.Z); maxZ = Math.Max(maxZ, m.Position.Z);
            }
            float cx = (minX + maxX) / 2f, cz = (minZ + maxZ) / 2f;

            // Положительный угол - по часовой стрелке на плане (так же, как у предметов и стен).
            double t = angle * Math.PI / 180.0;
            float cos = (float)Math.Cos(t), sin = (float)Math.Sin(t);
            var moved = new List<PlacedObject>();
            foreach (PlacedObject m in members)
            {
                float vx = m.Position.X - cx, vz = m.Position.Z - cz;
                var position = new Vec3(Round(cx + vx * cos + vz * sin), m.Position.Y, Round(cz - vx * sin + vz * cos));
                float yaw = GridSnap.SnapYaw(m.Rotation.Y + angle, step);
                moved.Add(CloneFull(m, position, new Vec3(m.Rotation.X, yaw, m.Rotation.Z)));
            }

            return ApplyGroupTransform(p, members, moved, "Повернуть группу",
                "Группа повёрнута на " + angle.ToString("0.#") + "° (предметов: " + members.Count + ").", "Нельзя повернуть группу");
        }

        // Проверяет новые положения предметов группы и записывает их одной составной командой.
        private ToolResult ApplyGroupTransform(Project p, List<PlacedObject> members, List<PlacedObject> moved,
            string commandName, string okMessage, string failPrefix)
        {
            int floor = FloorOf(p);
            foreach (PlacedObject m in moved)
                if (!InsideRoom(p, floor, m.Position.X, m.Position.Z))
                    return ToolResult.Fail(failPrefix + ": предмет «" + NameOf(m) + "» окажется за стенами помещения.");

            string warning, realityHit;
            string blocking = CheckGroupCollisions(p, members, moved, out warning, out realityHit);
            if (blocking != null) return ToolResult.Fail(failPrefix + ": " + blocking);

            var commands = new List<ICommand>();
            for (int i = 0; i < members.Count; i++)
                commands.Add(new SetObjectTransformCommand(members[i].Id, moved[i].Position, moved[i].Rotation, members[i].Scale));
            string error = Exec(new CompositeCommand(commandName, commands));
            if (error != null) return ToolResult.Fail(failPrefix + ": " + error);
            if (realityHit != null)
                return ToolResult.Confirm(okMessage, "Группа внутри реального объекта (" + realityHit + "). Оставить здесь или вернуть?");
            return ToolResult.Ok(okMessage, warning);
        }

        private ToolResult DeleteGroup(Project p, PlacedObject leader)
        {
            List<PlacedObject> members = GroupRules.Members(p, leader.Id);
            foreach (PlacedObject m in members)
            {
                ToolResult locked = LockCheck(p, m.Id);
                if (locked != null) return locked;
            }

            // Как и у одиночного предмета: если предмет есть в другом варианте, убираем его только из открытого.
            var commands = new List<ICommand>();
            int kept = 0;
            foreach (PlacedObject m in members)
            {
                if (VariantRules.IsPresentInOtherVariant(p, m.Id)) { commands.Add(new HideObjectInVariantCommand(m.Id)); kept++; }
                else commands.Add(new RemoveObjectCommand(m.Id));
            }
            string error = Exec(new CompositeCommand("Удалить группу (" + members.Count + ")", commands));
            if (error != null) return ToolResult.Fail("Не удалось удалить группу: " + error);
            return ToolResult.Ok("Группа удалена (предметов: " + members.Count + ")."
                + (kept > 0 ? " В других вариантах планировки предметы остались." : ""));
        }

        private ToolResult DuplicateGroup(Project p, PlacedObject leader)
        {
            List<PlacedObject> members = GroupRules.Members(p, leader.Id);
            List<CatalogItem> items;
            ToolResult fail = CheckGroup(p, members, out items);
            if (fail != null) return fail;

            // Копия группы ставится справа (по оси X плана) на ширину группы и зазор.
            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < members.Count; i++)
            {
                OrientedBox box = ItemBounds.ForItem(items[i], members[i].Position, members[i].Rotation.Y, members[i].Scale);
                float extent = ExtentX(box);
                minX = Math.Min(minX, box.CenterX - extent);
                maxX = Math.Max(maxX, box.CenterX + extent);
            }
            float shift = GridSnap.Snap(maxX - minX + DuplicateGap, _snap.PositionStep);
            if (shift < maxX - minX + DuplicateGap - 0.0001f) shift += _snap.PositionStep;

            var commands = new List<ICommand>();
            var copies = new List<PlacedObject>();
            var newIds = new List<string>();
            foreach (PlacedObject m in members)
            {
                var position = new Vec3(Round(m.Position.X + shift), m.Position.Y, m.Position.Z);
                var dup = new DuplicateObjectCommand(m.Id, position, null, "Дублировать");
                commands.Add(dup);
                newIds.Add(dup.NewObjectId);
                PlacedObject copy = CloneFull(m, position, m.Rotation);
                copy.Id = dup.NewObjectId;
                copies.Add(copy);
            }

            int floor = FloorOf(p);
            foreach (PlacedObject c in copies)
                if (!InsideRoom(p, floor, c.Position.X, c.Position.Z))
                    return ToolResult.Fail("Нельзя дублировать группу: справа от неё нет места в помещении.");

            string warning;
            string blocking = CheckGroupCollisions(p, new List<PlacedObject>(), copies, out warning);
            if (blocking != null) return ToolResult.Fail("Нельзя дублировать группу: " + blocking);

            var group = new GroupObjectsCommand(newIds, null, "Сгруппировать копию");
            commands.Add(group);
            string error = Exec(new CompositeCommand("Дублировать группу (" + members.Count + ")", commands));
            if (error != null) return ToolResult.Fail("Не удалось дублировать группу: " + error);

            // В ObjectId - копия выбранного предмета, чтобы выбор перешёл на новую группу.
            int leaderIndex = members.FindIndex(m => m.Id == leader.Id);
            return ToolResult.Ok("Создана копия группы (предметов: " + members.Count + ").", warning,
                newIds[Math.Max(0, leaderIndex)]);
        }

        // Пересечения новых положений предметов группы со стенами, остальными предметами и реальностью.
        // Возвращает текст запрета (FR-207, если он включён) или null; предупреждение - в warning.
        private string CheckGroupCollisions(Project p, List<PlacedObject> members, List<PlacedObject> moved, out string warning)
        {
            string realityHit;
            return CheckGroupCollisions(p, members, moved, out warning, out realityHit);
        }

        // realityHit - в режиме подтверждения: какой предмет группы внутри реального объекта (null - никакой).
        private string CheckGroupCollisions(Project p, List<PlacedObject> members, List<PlacedObject> moved,
            out string warning, out string realityHit)
        {
            warning = null;
            realityHit = null;
            var memberIds = new HashSet<string>();
            foreach (PlacedObject m in members) memberIds.Add(m.Id);
            var movedIds = new HashSet<string>();
            foreach (PlacedObject m in moved) movedIds.Add(m.Id);

            // Временный проект: те же стены и помещения, предметы - остальные плюс новые положения группы.
            var probe = new Project { Rooms = p.Rooms, Walls = p.Walls, Openings = p.Openings };
            foreach (PlacedObject o in p.Objects)
                if (!memberIds.Contains(o.Id)) probe.Objects.Add(o);
            probe.Objects.AddRange(moved);

            int floor = FloorOf(p);
            var warnings = new List<string>();
            foreach (PlacedObject m in moved)
            {
                CollisionReport report = CollisionService.CheckObject(probe, m, _catalog, Reality, floor);
                bool hasOther = false;
                foreach (Collision c in report.Collisions)
                {
                    // Предметы одной группы друг другу не мешают (их расставили так нарочно).
                    if (c.Kind == CollisionKind.Object && c.OtherId != null && movedIds.Contains(c.OtherId)) continue;
                    if (BlockOnReality && c.IsBlocking)
                    {
                        if (!ConfirmOnReality) return "«" + NameOf(m) + "»: " + c.Message;
                        realityHit = "«" + NameOf(m) + "»: " + c.Message;
                    }
                    hasOther = true;
                }
                if (hasOther) warnings.Add("«" + NameOf(m) + "» пересекается");
            }
            if (warnings.Count > 0) warning = string.Join("; ", warnings) + ".";
            return null;
        }

        // ---------- вспомогательное ----------

        private static bool InsideRoom(Project p, int floor, float x, float z)
        {
            foreach (Room r in p.Rooms)
                if (r.Floor == floor && PlanGeometry.Contains(r.Boundary, x, z)) return true;
            return false;
        }

        private static float ExtentX(OrientedBox box)
        {
            double t = box.YawDegrees * Math.PI / 180.0;
            return (float)(Math.Abs(Math.Cos(t)) * box.HalfWidth + Math.Abs(Math.Sin(t)) * box.HalfDepth);
        }

        private static float Round(float v)
        {
            return (float)Math.Round(v, 3);
        }

        private static PlacedObject CloneFull(PlacedObject source, Vec3 position, Vec3 rotation)
        {
            return new PlacedObject
            {
                Id = source.Id,
                CatalogId = source.CatalogId,
                Position = position,
                Rotation = rotation,
                Scale = source.Scale,
                Layer = source.Layer,
                GroupId = source.GroupId,
                State = source.State
            };
        }

        private string NameOf(PlacedObject o)
        {
            CatalogItem item = _catalog.GetItem(o.CatalogId);
            return item != null ? item.Name : o.CatalogId;
        }
    }

    /// <summary>
    /// Предметы, отмеченные для будущей группы (B-13). В VR предметы выбираются по одному, поэтому сначала их
    /// отмечают кнопкой «Отметить для группы», а потом объединяют. Не зависит от Unity.
    /// </summary>
    public sealed class GroupPicker
    {
        private readonly List<string> _ids = new List<string>();

        public IReadOnlyList<string> Ids { get { return _ids; } }
        public int Count { get { return _ids.Count; } }

        public bool Contains(string objectId) { return objectId != null && _ids.Contains(objectId); }

        /// <summary>Отмечает предмет или снимает отметку. true - предмет теперь отмечен.</summary>
        public bool Toggle(string objectId)
        {
            if (objectId == null) return false;
            if (_ids.Remove(objectId)) return false;
            _ids.Add(objectId);
            return true;
        }

        public void Clear() { _ids.Clear(); }

        /// <summary>Убирает отметки с предметов, которых больше нет в открытом варианте или которые стали недоступны.</summary>
        public void Refresh(Project project)
        {
            if (project == null) { _ids.Clear(); return; }
            _ids.RemoveAll(id => !project.Objects.Exists(o => o.Id == id) || !LayerRules.IsElementEditable(project, id));
        }
    }
}
