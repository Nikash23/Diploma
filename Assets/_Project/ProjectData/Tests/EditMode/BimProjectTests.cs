// Тесты: проект из BIM-модели (B-03, FR-007, FR-008) на настоящем описании кабинета Google Lab.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class BimProjectTests
    {
        private string _dir;
        private CatalogService _catalog;
        private BimModel _lab;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "xri_bim_" + Guid.NewGuid().ToString("N"));
            string res = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources");
            _catalog = new CatalogService(CatalogSerializer.FromJson(File.ReadAllText(Path.Combine(res, "catalog.json"))));
            _lab = BimModel.FromJson(File.ReadAllText(Path.Combine(res, "bim/google_lab.json")));
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private ProjectService Service() { return new ProjectService(new ProjectStorage(_dir)); }

        [Test]
        public void Lab_SizeAndContents_LikeModel()
        {
            ScanBuildResult r = BimProjectBuilder.Build(_lab, _catalog);
            Console.WriteLine(r.Summary());
            Assert.IsEmpty(r.Warnings, string.Join("; ", r.Warnings));
            Assert.AreEqual(12.13f, r.InnerWidth, 0.01f);
            Assert.AreEqual(8.45f, r.InnerDepth, 0.01f);
            Assert.AreEqual(3.48f, r.Room.Height, 0.001f);
            Assert.AreEqual(4, r.Walls.Count, "колонны - не стены");
            Assert.AreEqual(6, r.Objects.Count(StructureRules.IsFixedStructure));
            Assert.AreEqual(1, r.Openings.Count(o => o.Type == OpeningType.Door));
            Assert.AreEqual(4, r.Openings.Count(o => o.Type == OpeningType.Window));
            Assert.AreEqual(16, r.Objects.Count(o => o.CatalogId == "table_desk_01"));
            Assert.AreEqual(16, r.Objects.Count(o => o.CatalogId == "chair_office_01"));
            Assert.AreEqual(6, r.Objects.Count(o => o.CatalogId == "bookcase_01"));
            Assert.AreEqual(2, r.Objects.Count(o => o.CatalogId == "tv_stand_01"));
        }

        [Test]
        public void Lab_Door_KeepsPlaceAndSize()
        {
            ScanBuildResult r = BimProjectBuilder.Build(_lab, _catalog);
            Opening door = r.Openings.Single(o => o.Type == OpeningType.Door);
            Wall w = r.Walls.Find(x => x.Id == door.WallId);
            float t = (door.Offset + door.Width / 2f) / WallRules.Length(w);
            Assert.AreEqual(-4.285f, w.A.X + (w.B.X - w.A.X) * t, 0.01f);
            Assert.AreEqual(1.65f, door.Width, 0.01f);
            Assert.AreEqual(2.91f, door.Height, 0.01f);
        }

        [Test]
        public void Lab_Project_Validates_NoCollisions()
        {
            Project p = BimProjectBuilder.CreateFromBim(Service(), "Лаборатория", _lab, _catalog);
            Assert.AreEqual(ProjectSource.Bim, p.Source);
            Assert.AreEqual("google_lab", p.BuildingId);
            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("; ", ProjectValidator.Validate(p)));
            foreach (PlacedObject o in p.Objects.Where(x => !StructureRules.IsStructure(x)))
                Assert.IsFalse(CollisionService.CheckObject(p, o, _catalog).HasCollisions,
                    o.CatalogId + " в (" + o.Position.X + "; " + o.Position.Z + ") с чем-то пересекается");
        }

        [Test]
        public void Lab_Materials_AllowedByCatalog()
        {
            Project p = BimProjectBuilder.CreateFromBim(Service(), "Лаборатория", _lab, _catalog);
            Assert.AreEqual(p.Walls.Count + 2, p.MaterialOverrides.Count);
            foreach (MaterialOverride m in p.MaterialOverrides)
                Assert.IsNull(MaterialRules.Check(p, _catalog, m.TargetId, m.Slot, m.MaterialId));
        }

        [Test]
        public void Lab_SaveAndReopen_SameContents()
        {
            Project p = BimProjectBuilder.CreateFromBim(Service(), "Лаборатория", _lab, _catalog);
            Project back = Service().Load(p.Id);
            Assert.AreEqual(ProjectSource.Bim, back.Source);
            Assert.AreEqual(ProjectSerializer.ToJson(p), ProjectSerializer.ToJson(back));
        }

        [Test]
        public void Lab_Furniture_IsEditable_WithUndoAndVariants()
        {
            ProjectService projects = Service();
            Project p = BimProjectBuilder.CreateFromBim(projects, "Лаборатория", _lab, _catalog);
            var commands = new CommandService(projects);
            PlacedObject chair = p.Objects.Find(o => o.CatalogId == "chair_office_01");
            Assert.IsFalse(ScanRoomBuilder.IsFromScan(chair), "мебель BIM не прячется в MR как мебель из скана");
            Vec3 before = chair.Position;

            string first = p.ActiveVariantId;
            commands.Execute(new CreateVariantCommand(true));
            commands.Execute(new SetObjectTransformCommand(chair.Id, new Vec3(0f, 0f, 1f), chair.Rotation, chair.Scale));
            commands.Execute(new SwitchVariantCommand(first));
            Assert.AreEqual(46, p.Objects.Count);
            Assert.AreEqual(before.X, p.Objects.Find(o => o.Id == chair.Id).Position.X, 0.001f);

            commands.Undo();
            Assert.AreEqual(0f, p.Objects.Find(o => o.Id == chair.Id).Position.X, 0.001f);
            commands.Undo();
            Assert.AreEqual(before.X, p.Objects.Find(o => o.Id == chair.Id).Position.X, 0.001f);
        }

        [Test]
        public void UnknownCatalogItem_SkippedWithWarning()
        {
            _lab.Items.Add(new BimItem { CatalogId = "нет_такого", Name = "Робот" });
            ScanBuildResult r = BimProjectBuilder.Build(_lab, _catalog);
            Assert.AreEqual(46, r.Objects.Count);
            Assert.AreEqual(1, r.Warnings.Count);
            StringAssert.Contains("Робот", r.Warnings[0]);
        }

        [Test]
        public void BrokenDescription_ClearError_AndNoProjectLeft()
        {
            Assert.Throws<ProjectFormatException>(() => BimModel.FromJson("{"));
            Assert.Throws<ProjectFormatException>(() => BimModel.FromJson("{\"formatVersion\":1,\"height\":3}"));
            Assert.Throws<ProjectFormatException>(() => BimModel.FromJson("{\"formatVersion\":99}"));

            _lab.Contour.Clear();
            ProjectService projects = Service();
            Assert.Throws<ArgumentException>(() => BimProjectBuilder.CreateFromBim(projects, "X", _lab, _catalog));
            Assert.IsEmpty(projects.ListProjects());
        }
    }
}
