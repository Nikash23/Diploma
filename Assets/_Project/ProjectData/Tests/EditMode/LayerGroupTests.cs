// Тесты B-13: слои (FR-108) и группы (FR-110). Используют настоящие сервисы проекта и команд.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace XrInterior.ProjectData.Tests
{
    public class LayerGroupTests
    {
        private sealed class AlwaysBlocked : IRealityCollisionChecker
        {
            public bool IsBlocked(float centerX, float centerY, float centerZ,
                float sizeX, float sizeY, float sizeZ, float yawDegrees, out string reason)
            {
                reason = "Занято реальным объектом.";
                return true;
            }
        }

        private string _dir;
        private ProjectService _projects;
        private CommandService _commands;
        private CatalogService _catalog;
        private EditorTools _tools;
        private Project _project;
        private float _cx;
        private float _cz;

        [SetUp]
        public void SetUp()
        {
            var data = new CatalogData();
            data.Categories.Add(new CatalogCategory { Id = "seating", Name = "Сидения" });
            data.Categories.Add(new CatalogCategory { Id = "decor", Name = "Декор" });
            data.Items.Add(new CatalogItem
            {
                Id = "chair", Name = "Стул", CategoryId = "seating", PrefabKey = "furniture/chair",
                Size = new Vec3(0.5f, 0.9f, 0.5f)
            });
            data.Items.Add(new CatalogItem
            {
                Id = "picture", Name = "Картина", CategoryId = "decor", PrefabKey = "furniture/picture",
                Placement = PlacementRule.Wall, MountHeight = 1.5f, Size = new Vec3(1.0f, 0.7f, 0.05f)
            });
            _catalog = new CatalogService(data);

            _dir = Path.Combine(Path.GetTempPath(), "xri_layers_" + Guid.NewGuid().ToString("N"));
            _projects = new ProjectService(new ProjectStorage(_dir));
            var spec = new RoomSpec
            {
                Name = "Комната",
                Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, 6f }, { TemplateParam.Depth, 5f } }
            };
            TemplateProjectBuilder.CreateFromTemplate(_projects, "Тест", spec);
            _project = _projects.Current;
            _commands = new CommandService(_projects);
            _tools = new EditorTools(_projects, _commands, _catalog);

            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(_project.Rooms[0].Boundary, out minX, out maxX, out minZ, out maxZ);
            _cx = (float)Math.Round((minX + maxX) / 2f, 2);
            _cz = (float)Math.Round((minZ + maxZ) / 2f, 2);
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (IOException) { }
        }

        private PlacedObject AddChair(string id, float x, float z, float yaw = 0f)
        {
            var o = new PlacedObject
            {
                Id = id, CatalogId = "chair",
                Position = new Vec3(x, 0f, z), Rotation = new Vec3(0f, yaw, 0f)
            };
            _project.Objects.Add(o);
            return o;
        }

        private PlacedObject Find(string id) { return _project.Objects.Find(o => o.Id == id); }

        // Три стула в ряд, объединённые в группу. Возвращает id группы.
        private string GroupOfThree()
        {
            AddChair("c1", _cx - 1f, _cz);
            AddChair("c2", _cx, _cz);
            AddChair("c3", _cx + 1f, _cz);
            ToolResult r = _tools.Group(new[] { "c1", "c2", "c3" });
            Assert.IsTrue(r.Success, r.Message);
            return r.ObjectId;
        }

        private static void AreClose(float expected, float actual, string what)
        {
            Assert.AreEqual(expected, actual, 0.002, what);
        }

        // =====================================================================
        // Слои (FR-108)
        // =====================================================================

        [Test]
        public void Layers_ByDefault_AllVisibleAndUnlocked_AndNotWrittenToFile()
        {
            foreach (string layer in LayerIds.All)
            {
                Assert.IsTrue(LayerRules.IsVisible(_project, layer), layer);
                Assert.IsFalse(LayerRules.IsLocked(_project, layer), layer);
            }
            string json = ProjectSerializer.ToJson(_project);
            Assert.IsFalse(json.Contains("\"layers\""), "пустой список слоёв не пишется в файл");
        }

        [Test]
        public void Layers_EveryBaseLayer_CanBeHiddenAndLocked_WithUndo()
        {
            foreach (string layer in LayerIds.All)
            {
                Assert.IsTrue(_tools.SetLayerVisible(layer, false).Success, layer);
                Assert.IsFalse(LayerRules.IsVisible(_project, layer), layer + " скрыт");
                Assert.IsTrue(_tools.SetLayerLocked(layer, true).Success, layer);
                Assert.IsTrue(LayerRules.IsLocked(_project, layer), layer + " заблокирован");
                Assert.IsFalse(LayerRules.IsVisible(_project, layer), "блокировка не показывает скрытый слой");

                _commands.Undo();
                _commands.Undo();
                Assert.IsTrue(LayerRules.IsVisible(_project, layer), layer + " после отмены");
                Assert.IsFalse(LayerRules.IsLocked(_project, layer), layer + " после отмены");
            }
            Assert.AreEqual(0, _project.Layers.Count, "после отмены всех изменений список слоёв пуст");
        }

        [Test]
        public void Layers_ReturnToNormal_RemovesEntry_RedoWorks()
        {
            _tools.SetLayerVisible(LayerIds.Furniture, false);
            Assert.AreEqual(1, _project.Layers.Count);
            _tools.SetLayerVisible(LayerIds.Furniture, true);
            Assert.AreEqual(0, _project.Layers.Count, "слой в обычном состоянии в файл не пишется");

            _commands.Undo();
            Assert.IsFalse(LayerRules.IsVisible(_project, LayerIds.Furniture));
            _commands.Redo();
            Assert.IsTrue(LayerRules.IsVisible(_project, LayerIds.Furniture));
        }

        [Test]
        public void Layers_StateSurvivesSaveAndReload()
        {
            _tools.SetLayerVisible(LayerIds.Lighting, false);
            _tools.SetLayerLocked(LayerIds.Architecture, true);

            Project loaded = ProjectSerializer.FromJson(ProjectSerializer.ToJson(_project));
            Assert.IsFalse(LayerRules.IsVisible(loaded, LayerIds.Lighting));
            Assert.IsTrue(LayerRules.IsLocked(loaded, LayerIds.Architecture));
            Assert.IsTrue(LayerRules.IsVisible(loaded, LayerIds.Architecture));
            Assert.IsTrue(LayerRules.IsEditable(loaded, LayerIds.Furniture));
        }

        [Test]
        public void Layers_OldFileWithoutLayers_OpensWithAllVisible()
        {
            string json = ProjectSerializer.ToJson(_project);
            Project loaded = ProjectSerializer.FromJson(json);
            Assert.IsNotNull(loaded.Layers);
            Assert.IsTrue(LayerRules.IsEditable(loaded, LayerIds.Furniture));
        }

        [Test]
        public void LayerOf_WallsRoomsOpenings_AreArchitecture_ObjectsUseOwnLayer()
        {
            PlacedObject chair = AddChair("o1", _cx, _cz);
            chair.Layer = LayerIds.Annotations;
            Assert.AreEqual(LayerIds.Architecture, LayerRules.LayerOf(_project, _project.Walls[0].Id));
            Assert.AreEqual(LayerIds.Architecture, LayerRules.LayerOf(_project, _project.Rooms[0].Id));
            Assert.AreEqual(LayerIds.Annotations, LayerRules.LayerOf(_project, "o1"));
            Assert.IsNull(LayerRules.LayerOf(_project, "нет такого"));
        }

        [Test]
        public void LockedFurniture_ObjectCannotBeMovedRotatedDuplicatedOrDeleted()
        {
            PlacedObject chair = AddChair("o1", _cx, _cz);
            _tools.SetLayerLocked(LayerIds.Furniture, true);
            int history = _commands.UndoCount;

            Assert.IsFalse(_tools.MoveBy("o1", 0.5f, 0f).Success);
            Assert.IsFalse(_tools.MoveTo("o1", new PlanPoint(_cx + 1f, _cz)).Success);
            Assert.IsFalse(_tools.RotateBy("o1", 15f).Success);
            Assert.IsFalse(_tools.Duplicate("o1").Success);
            ToolResult delete = _tools.Delete("o1");
            Assert.IsFalse(delete.Success);
            StringAssert.Contains("заблокирован", delete.Message);

            AreClose(_cx, chair.Position.X, "предмет стоит на месте");
            Assert.AreEqual(1, _project.Objects.Count);
            Assert.AreEqual(history, _commands.UndoCount, "в историю ничего не записано");
        }

        [Test]
        public void HiddenOrLockedFurniture_NewItemsAreNotAdded()
        {
            _tools.SetLayerVisible(LayerIds.Furniture, false);
            ToolResult hidden = _tools.AddFromCatalog("chair");
            Assert.IsFalse(hidden.Success);
            StringAssert.Contains("скрыт", hidden.Message);

            _tools.SetLayerVisible(LayerIds.Furniture, true);
            _tools.SetLayerLocked(LayerIds.Furniture, true);
            Assert.IsFalse(_tools.AddFromCatalog("chair").Success);
            Assert.AreEqual(0, _project.Objects.Count);

            _tools.SetLayerLocked(LayerIds.Furniture, false);
            Assert.IsTrue(_tools.AddFromCatalog("chair").Success, "после разблокировки добавлять снова можно");
        }

        [Test]
        public void LockedArchitecture_WallsAndOpeningsCannotBeChanged()
        {
            ToolResult partition = _tools.AddPartition(new PlanPoint(_cx, _cz));
            Assert.IsTrue(partition.Success, partition.Message);
            string wallId = partition.ObjectId;
            string mainWall = _project.Walls[0].Id;

            _tools.SetLayerLocked(LayerIds.Architecture, true);

            Assert.IsFalse(_tools.AddPartition(new PlanPoint(_cx + 1f, _cz + 1f)).Success);
            Assert.IsFalse(_tools.AddOpening(mainWall, OpeningType.Window).Success);
            Assert.IsFalse(_tools.MoveBy(wallId, 0.5f, 0f).Success);
            Assert.IsFalse(_tools.RotateBy(wallId, 90f).Success);
            Assert.IsFalse(_tools.ResizeWall(wallId, 0.25f, 0f).Success);
            Assert.IsFalse(_tools.Delete(wallId).Success);
            Assert.IsTrue(_project.Walls.Exists(w => w.Id == wallId));

            // Мебель при этом не заблокирована.
            Assert.IsTrue(_tools.AddFromCatalog("chair").Success);
        }

        [Test]
        public void Selection_Refresh_DropsElementOfLockedOrHiddenLayer()
        {
            AddChair("o1", _cx, _cz);
            var selection = new EditorSelection();

            selection.Select("o1");
            _tools.SetLayerLocked(LayerIds.Furniture, true);
            selection.Refresh(_project);
            Assert.IsFalse(selection.HasSelection, "заблокированный предмет не остаётся выбранным");

            _tools.SetLayerLocked(LayerIds.Furniture, false);
            selection.SelectRoomPart(_project.Rooms[0].Id, EditorSelection.PartFloor);
            _tools.SetLayerVisible(LayerIds.Architecture, false);
            selection.Refresh(_project);
            Assert.IsFalse(selection.HasSelection, "пол скрытой архитектуры не остаётся выбранным");
        }

        [Test]
        public void Selection_Cycle_SkipsLockedLayers()
        {
            AddChair("o1", _cx, _cz);
            PlacedObject lamp = AddChair("o2", _cx + 1f, _cz);
            lamp.Layer = LayerIds.Lighting;
            AddChair("o3", _cx - 1f, _cz);
            _tools.SetLayerLocked(LayerIds.Lighting, true);

            var selection = new EditorSelection();
            Assert.AreEqual("o1", selection.SelectNext(_project));
            Assert.AreEqual("o3", selection.SelectNext(_project), "предмет заблокированного слоя пропущен");
            Assert.AreEqual("o1", selection.SelectNext(_project));

            _tools.SetLayerLocked(LayerIds.Architecture, true);
            Assert.IsNull(selection.Cycle(_project, SelectionKind.Wall, 1), "стены заблокированы - выбрать нечего");
        }

        [Test]
        public void ListLayers_IncludesBaseAndCustomLayers_CountsElements()
        {
            AddChair("o1", _cx, _cz).Layer = "custom_layer";
            AddChair("o2", _cx + 1f, _cz);
            List<string> layers = LayerRules.ListLayers(_project);
            Assert.AreEqual(LayerIds.All.Length + 1, layers.Count);
            Assert.AreEqual("custom_layer", layers[layers.Count - 1]);
            Assert.AreEqual(1, LayerRules.CountElements(_project, LayerIds.Furniture));
            Assert.Greater(LayerRules.CountElements(_project, LayerIds.Architecture), 4);
        }

        // =====================================================================
        // Группы (FR-110)
        // =====================================================================

        [Test]
        public void Group_ThreeObjects_MoveAsOne_OneUndoStep()
        {
            string groupId = GroupOfThree();
            Assert.IsTrue(GroupRules.IsGrouped(_project, "c1"));
            Assert.AreEqual(3, GroupRules.Members(_project, "c2").Count);
            Assert.AreEqual(groupId, Find("c3").GroupId);
            int history = _commands.UndoCount;

            ToolResult r = _tools.MoveTo("c2", new PlanPoint(_cx + 0.5f, _cz + 0.75f));
            Assert.IsTrue(r.Success, r.Message);

            AreClose(_cx - 0.5f, Find("c1").Position.X, "c1.x");
            AreClose(_cx + 0.5f, Find("c2").Position.X, "c2.x");
            AreClose(_cx + 1.5f, Find("c3").Position.X, "c3.x");
            foreach (string id in new[] { "c1", "c2", "c3" }) AreClose(_cz + 0.75f, Find(id).Position.Z, id + ".z");
            Assert.AreEqual(history + 1, _commands.UndoCount, "перемещение группы - одна запись в истории");

            _commands.Undo();
            AreClose(_cx - 1f, Find("c1").Position.X, "после отмены c1");
            AreClose(_cx + 1f, Find("c3").Position.X, "после отмены c3");
            AreClose(_cz, Find("c2").Position.Z, "после отмены c2");
        }

        [Test]
        public void Group_MoveByButtons_MovesWholeGroup()
        {
            GroupOfThree();
            Assert.IsTrue(_tools.MoveBy("c1", 0f, EditorTools.MoveStep).Success);
            foreach (string id in new[] { "c1", "c2", "c3" }) AreClose(_cz + EditorTools.MoveStep, Find(id).Position.Z, id);
        }

        [Test]
        public void Group_Rotate90_RotatesAroundCenter_FourTimesReturnsBack()
        {
            GroupOfThree();
            Assert.IsTrue(_tools.RotateBy("c1", 90f).Success);

            // По часовой на плане: левый стул уходит вперёд (+Z), правый - назад.
            AreClose(_cx, Find("c1").Position.X, "c1.x");
            AreClose(_cz + 1f, Find("c1").Position.Z, "c1.z");
            AreClose(_cx, Find("c3").Position.X, "c3.x");
            AreClose(_cz - 1f, Find("c3").Position.Z, "c3.z");
            foreach (string id in new[] { "c1", "c2", "c3" }) AreClose(90f, Find(id).Rotation.Y, id + " поворот");

            for (int i = 0; i < 3; i++) Assert.IsTrue(_tools.RotateBy("c2", 90f).Success);
            AreClose(_cx - 1f, Find("c1").Position.X, "полный оборот c1.x");
            AreClose(_cz, Find("c1").Position.Z, "полный оборот c1.z");
            AreClose(0f, Find("c1").Rotation.Y % 360f, "полный оборот: угол");
        }

        [Test]
        public void Group_Delete_RemovesAll_UndoReturnsAll()
        {
            GroupOfThree();
            AddChair("other", _cx, _cz + 1.5f);

            Assert.IsTrue(_tools.Delete("c2").Success);
            Assert.AreEqual(1, _project.Objects.Count);
            Assert.AreEqual("other", _project.Objects[0].Id);

            _commands.Undo();
            Assert.AreEqual(4, _project.Objects.Count);
            Assert.AreEqual(3, GroupRules.Members(_project, "c1").Count, "группа вернулась целиком");
        }

        [Test]
        public void Group_Duplicate_CreatesNewGroupOfCopies()
        {
            string groupId = GroupOfThree();
            // Сдвигаем группу влево, чтобы справа хватило места для копии.
            Assert.IsTrue(_tools.MoveTo("c1", new PlanPoint(_cx - 2.5f, _cz)).Success);

            ToolResult r = _tools.Duplicate("c1");
            Assert.IsTrue(r.Success, r.Message);
            Assert.AreEqual(6, _project.Objects.Count);

            PlacedObject copy = Find(r.ObjectId);
            Assert.IsNotNull(copy);
            Assert.AreNotEqual(groupId, copy.GroupId, "у копии своя группа");
            Assert.AreEqual(3, GroupRules.Members(_project, copy.Id).Count);
            Assert.AreEqual(3, GroupRules.Members(_project, "c1").Count, "оригинал не изменился");
            Assert.Greater(copy.Position.X, Find("c3").Position.X, "копия справа от группы");

            _commands.Undo();
            Assert.AreEqual(3, _project.Objects.Count, "одна отмена убирает всю копию");
        }

        [Test]
        public void Ungroup_ThenObjectsMoveSeparately_UndoRegroups()
        {
            string groupId = GroupOfThree();
            Assert.IsTrue(_tools.Ungroup("c2").Success);
            foreach (string id in new[] { "c1", "c2", "c3" }) Assert.IsNull(Find(id).GroupId, id);

            Assert.IsTrue(_tools.MoveBy("c1", 0f, 0.5f).Success);
            AreClose(_cz + 0.5f, Find("c1").Position.Z, "c1 сдвинулся");
            AreClose(_cz, Find("c2").Position.Z, "c2 на месте");

            _commands.Undo();
            _commands.Undo();
            Assert.AreEqual(groupId, Find("c3").GroupId, "отмена разгруппировки возвращает группу");
        }

        [Test]
        public void Group_RequiresTwoObjects_AndRejectsWallItems()
        {
            AddChair("c1", _cx, _cz);
            Assert.IsFalse(_tools.Group(new[] { "c1" }).Success);
            Assert.Throws<ArgumentException>(() => new GroupObjectsCommand(new[] { "c1" }));

            ToolResult picture = _tools.AddFromCatalog("picture");
            Assert.IsTrue(picture.Success, picture.Message);
            ToolResult r = _tools.Group(new[] { "c1", picture.ObjectId });
            Assert.IsFalse(r.Success);
            StringAssert.Contains("на стене", r.Message);
            Assert.IsNull(Find("c1").GroupId);
        }

        [Test]
        public void Group_WithMemberOnLockedLayer_IsRefused()
        {
            AddChair("c1", _cx, _cz);
            AddChair("c2", _cx + 1f, _cz).Layer = LayerIds.Lighting;
            _tools.SetLayerLocked(LayerIds.Lighting, true);
            Assert.IsFalse(_tools.Group(new[] { "c1", "c2" }).Success);
        }

        [Test]
        public void Group_IncludingMemberOfOtherGroup_MergesWholeGroups()
        {
            GroupOfThree();
            AddChair("d1", _cx, _cz + 1.5f);
            ToolResult r = _tools.Group(new[] { "d1", "c1" });
            Assert.IsTrue(r.Success, r.Message);
            Assert.AreEqual(4, GroupRules.Members(_project, "d1").Count, "вся старая группа вошла в новую");
            Assert.AreEqual(1, GroupRules.CountGroups(_project));
        }

        [Test]
        public void Group_MoveOutsideRoom_IsRefused_NothingChanges()
        {
            GroupOfThree();
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(_project.Rooms[0].Boundary, out minX, out maxX, out minZ, out maxZ);
            int history = _commands.UndoCount;

            // c1 ставим у правой стены: c3 (на 2 м правее) окажется за ней.
            ToolResult r = _tools.MoveTo("c1", new PlanPoint(maxX - 0.5f, _cz));
            Assert.IsFalse(r.Success);
            AreClose(_cx - 1f, Find("c1").Position.X, "группа на месте");
            Assert.AreEqual(history, _commands.UndoCount);
        }

        [Test]
        public void Group_MembersDoNotCollideWithEachOther_ButWarnAboutOthers()
        {
            AddChair("c1", _cx, _cz);
            AddChair("c2", _cx + 0.3f, _cz);   // стулья нарочно стоят вплотную, с перекрытием
            Assert.IsTrue(_tools.Group(new[] { "c1", "c2" }).Success);

            ToolResult free = _tools.MoveBy("c1", 0f, 0.5f);
            Assert.IsTrue(free.Success);
            Assert.IsNull(free.Warning, "предметы группы друг другу не мешают");

            AddChair("other", _cx, _cz + 1f);
            ToolResult hit = _tools.MoveBy("c1", 0f, 0.5f);
            Assert.IsTrue(hit.Success, "пересечение с другим предметом - только предупреждение");
            Assert.IsNotNull(hit.Warning);
        }

        [Test]
        public void Group_BlockOnReality_RefusesMove()
        {
            GroupOfThree();
            _tools.Reality = new AlwaysBlocked();
            _tools.BlockOnReality = true;
            _tools.ConfirmOnReality = false;   // строгий запрет: действие отклоняется
            Assert.IsFalse(_tools.MoveBy("c1", 0f, 0.5f).Success);
            AreClose(_cz, Find("c1").Position.Z, "группа на месте");
        }

        [Test]
        public void Group_SurvivesSaveAndReload()
        {
            string groupId = GroupOfThree();
            Project loaded = ProjectSerializer.FromJson(ProjectSerializer.ToJson(_project));
            Assert.AreEqual(3, GroupRules.Members(loaded, "c1").Count);
            Assert.AreEqual(groupId, loaded.Objects.Find(o => o.Id == "c3").GroupId);
        }

        [Test]
        public void Selection_Cycle_StepsOverGroupAsOneItem()
        {
            GroupOfThree();
            AddChair("solo", _cx, _cz + 1.5f);
            var selection = new EditorSelection();

            Assert.AreEqual("c1", selection.SelectNext(_project), "группа представлена одним предметом");
            Assert.AreEqual("solo", selection.SelectNext(_project));
            Assert.AreEqual("c1", selection.SelectNext(_project));
        }

        [Test]
        public void GroupPicker_ToggleAndRefresh()
        {
            AddChair("c1", _cx, _cz);
            AddChair("c2", _cx + 1f, _cz);
            var picker = new GroupPicker();

            Assert.IsTrue(picker.Toggle("c1"));
            Assert.IsTrue(picker.Toggle("c2"));
            Assert.IsFalse(picker.Toggle("c2"), "повторное нажатие снимает отметку");
            Assert.AreEqual(1, picker.Count);

            picker.Toggle("c2");
            _project.Objects.RemoveAll(o => o.Id == "c2");
            picker.Refresh(_project);
            Assert.AreEqual(1, picker.Count, "удалённый предмет снят с отметки");
            Assert.IsTrue(picker.Contains("c1"));
        }

        [Test]
        public void Group_KeepsAcrossVariantSwitch()
        {
            string groupId = GroupOfThree();
            var create = new CreateVariantCommand(true);
            _commands.Execute(create);
            Assert.AreEqual(groupId, Find("c1").GroupId, "копия расстановки - те же предметы, та же группа");

            Assert.IsTrue(_tools.MoveBy("c1", 0f, 0.5f).Success);
            Variant first = _project.Variants[0];
            _commands.Execute(new SwitchVariantCommand(first.Id));
            AreClose(_cz, Find("c1").Position.Z, "в первом варианте группа на старом месте");
            AreClose(_cz, Find("c3").Position.Z, "в первом варианте группа на старом месте");
        }
    }
}
