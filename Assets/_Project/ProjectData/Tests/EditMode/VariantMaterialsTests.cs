// У каждого варианта свои материалы стен, пола, потолка и мебели.

using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class VariantMaterialsTests
    {
        private CatalogService _catalog;
        private Project _p;
        private string _room, _wall, _first;

        [SetUp]
        public void SetUp()
        {
            _catalog = CatalogService.FromJson(File.ReadAllText(Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/catalog.json")));
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec { Name = "Комната", Template = RoomTemplate.Rectangular });
            _p = ProjectFactory.Create("Цвета", ProjectSource.Template);
            _p.Rooms.Add(made.Room);
            _p.Walls.AddRange(made.Walls);
            _p.Objects.Add(new PlacedObject { Id = "chair", CatalogId = "chair_wood_01", Position = new Vec3(1f, 0f, 1f) });
            _room = made.Room.Id;
            _wall = made.Walls[0].Id;
            _first = _p.Variants.Count > 0 ? _p.ActiveVariantId : null;
        }

        private void Paint(string target, string slot, string material) { new SetMaterialCommand(target, slot, material, _catalog).Execute(_p); }
        private string Floor() { return MaterialRules.GetMaterialId(_p, _room, MaterialSlots.Floor); }

        private string Second(bool copy = true)
        {
            new CreateVariantCommand(copy).Execute(_p);
            if (_first == null) _first = _p.Variants[0].Id;
            return _p.ActiveVariantId;
        }

        [Test]
        public void PaintingOneVariant_LeavesOthers()
        {
            Paint(_room, MaterialSlots.Floor, "mat_laminate_grey_01");
            string second = Second();
            Assert.AreEqual("mat_laminate_grey_01", Floor(), "копия начинает с тех же материалов");
            Paint(_room, MaterialSlots.Floor, "mat_tile_dark_01");
            Paint(_wall, MaterialSlots.Surface, "mat_brick_01");
            Paint("chair", MaterialSlots.Surface, "mat_wood_walnut_01");

            new SwitchVariantCommand(_first).Execute(_p);
            Assert.AreEqual("mat_laminate_grey_01", Floor());
            Assert.IsNull(MaterialRules.GetMaterialId(_p, _wall, MaterialSlots.Surface));
            Assert.IsNull(MaterialRules.GetMaterialId(_p, "chair", MaterialSlots.Surface));

            new SwitchVariantCommand(second).Execute(_p);
            Assert.AreEqual("mat_tile_dark_01", Floor());
            Assert.AreEqual("mat_brick_01", MaterialRules.GetMaterialId(_p, _wall, MaterialSlots.Surface));
            Assert.AreEqual("mat_wood_walnut_01", MaterialRules.GetMaterialId(_p, "chair", MaterialSlots.Surface));
            Assert.IsEmpty(ProjectValidator.Validate(_p));
        }

        // Проект, сохранённый до этой версии: материалы были общими, своих списков у вариантов нет.
        [Test]
        public void OldProject_SplitsOnFirstPaint_AndUndoes()
        {
            Paint(_room, MaterialSlots.Floor, "mat_laminate_grey_01");
            string second = Second();
            foreach (Variant v in _p.Variants) v.Materials = null;
            _p = ProjectSerializer.FromJson(ProjectSerializer.ToJson(_p));
            string before = ProjectSerializer.ToJson(_p);

            var paint = new SetMaterialCommand(_room, MaterialSlots.Floor, "mat_tile_dark_01", _catalog);
            paint.Execute(_p);
            var back = new SwitchVariantCommand(_first);
            back.Execute(_p);
            Assert.AreEqual("mat_laminate_grey_01", Floor());
            back.Undo(_p);
            Assert.AreEqual("mat_tile_dark_01", Floor());
            paint.Undo(_p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(_p));
            Assert.AreEqual(second, _p.ActiveVariantId);
        }

        [Test]
        public void EmptyVariant_KeepsWalls()
        {
            Paint(_wall, MaterialSlots.Surface, "mat_brick_01");
            Paint("chair", MaterialSlots.Surface, "mat_wood_walnut_01");
            Second(false);
            Assert.AreEqual("mat_brick_01", MaterialRules.GetMaterialId(_p, _wall, MaterialSlots.Surface));
            Assert.AreEqual(1, _p.MaterialOverrides.Count, "материал стула остался в его варианте");
        }

        [Test]
        public void WallRemovedMeanwhile_IsForgotten()
        {
            new AddWallCommand(new PlanPoint(1f, 1f), new PlanPoint(2f, 1f), roomId: _room).Execute(_p);
            string partition = _p.Walls.Last().Id;
            Paint(partition, MaterialSlots.Surface, "mat_brick_01");
            Second();
            new RemoveWallCommand(partition).Execute(_p);
            new SwitchVariantCommand(_first).Execute(_p);
            Assert.IsEmpty(ProjectValidator.Validate(_p));
        }

        [Test]
        public void Arranging_KeepsWalls_AndBringsFurnitureColors()
        {
            Paint(_room, MaterialSlots.Floor, "mat_tile_dark_01");
            string before = ProjectSerializer.ToJson(_p);
            var desk = new PlacedObject { Id = "desk", CatalogId = "table_desk_01", Position = new Vec3(2f, 0f, 2f) };
            var color = new MaterialOverride { TargetId = "desk", Slot = MaterialSlots.Surface, MaterialId = "mat_wood_walnut_01" };
            var command = new ArrangeRoomCommand(new System.Collections.Generic.List<PlacedObject> { desk }, false, "Кабинет · Удобно", null,
                new System.Collections.Generic.List<MaterialOverride> { color });
            command.Execute(_p);
            Assert.AreEqual("mat_tile_dark_01", Floor());
            Assert.AreEqual("mat_wood_walnut_01", MaterialRules.GetMaterialId(_p, "desk", MaterialSlots.Surface));
            command.Undo(_p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(_p));
        }
    }
}
