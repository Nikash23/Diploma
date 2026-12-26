// Тесты: колонны как закреплённые предметы - из скана и поставленные вручную.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class StructureTests
    {
        private string _dir;
        private CatalogService _catalog;
        private ProjectService _projects;
        private CommandService _commands;
        private EditorTools _tools;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "xri_col_" + Guid.NewGuid().ToString("N"));
            _catalog = new CatalogService(CatalogSerializer.FromJson(File.ReadAllText(
                Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/catalog.json"))));
            _projects = new ProjectService(new ProjectStorage(_dir)) { ScanCatalog = _catalog };
            _commands = new CommandService(_projects);
            _tools = new EditorTools(_projects, _commands, _catalog);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        // Комната 6 × 4 м, пол на 0,5. Колонна 0,6 × 0,4 м, высота 2,6 - так, как её сейчас пишет SpaceSnapshotBuilder:
        // высота и глубина переставлены.
        private static SpaceSnapshot Scan(bool swapped = true)
        {
            var s = new SpaceSnapshot { Id = "snap", RoomHeight = 2.6f, FloorHeight = 0.5f };
            s.FloorBoundary.AddRange(new[] { new PlanPoint(0, 0), new PlanPoint(6, 0), new PlanPoint(6, 4), new PlanPoint(0, 4) });
            s.Volumes.Add(new SnapshotVolume
            {
                Id = "snap_volume_05", Label = "column", RotationY = 1.3f, Center = new Vec3(3f, 1.8f, 2f),
                Size = swapped ? new Vec3(0.6f, 0.4f, 2.6f) : new Vec3(0.6f, 2.6f, 0.4f)
            });
            return s;
        }

        private PlacedObject Column() { return _projects.Current.Objects.Single(StructureRules.IsStructure); }

        private Vec3 SizeOf(PlacedObject o)
        {
            CatalogItem i = _catalog.GetItem(o.CatalogId);
            return new Vec3(i.Size.X * o.Scale.X, i.Size.Y * o.Scale.Y, i.Size.Z * o.Scale.Z);
        }

        [Test]
        public void ScanColumn_StandsUpright_WhateverOrderSnapshotHas()
        {
            foreach (bool swapped in new[] { true, false })
            {
                Project p = _projects.CreateFromScan("Скан", Scan(swapped));
                PlacedObject c = Column();
                Vec3 size = SizeOf(c);
                Assert.AreEqual(0.6f, size.X, 0.01f);
                Assert.AreEqual(2.6f, size.Y, 0.01f);
                Assert.AreEqual(0.4f, size.Z, 0.01f);
                Assert.AreEqual(0.5f, c.Position.Y, 0.001f, "стоит на полу");
                Assert.IsTrue(ScanRoomBuilder.IsAtScanPlace(p, c));
                Assert.AreEqual(4, p.Walls.Count, "колонна - не стена");
                StringAssert.Contains("колонн 1", _projects.LastScanBuild.Summary());
            }
        }

        [Test]
        public void ScanColumn_CannotBeMovedRotatedDeletedOrGrouped()
        {
            Project p = _projects.CreateFromScan("Скан", Scan());
            PlacedObject c = Column();
            Assert.IsTrue(c.Locked);
            Vec3 before = c.Position;
            Assert.IsFalse(_tools.MoveTo(c.Id, new PlanPoint(1f, 1f)).Success);
            Assert.IsFalse(_tools.MoveBy(c.Id, 0.5f, 0f).Success);
            Assert.IsFalse(_tools.RotateBy(c.Id, 15f).Success);
            Assert.IsFalse(_tools.AdjustStructure(c.Id, 0.1f, 0f, 0f, 0f, 0f).Success);
            Assert.IsFalse(_tools.Duplicate(c.Id).Success);
            Assert.IsFalse(_tools.Delete(c.Id).Success);
            string chair = _tools.AddFromCatalog("chair_office_01", new PlanPoint(1f, 1f)).ObjectId;
            Assert.IsFalse(_tools.Group(new[] { c.Id, chair }).Success);
            Assert.AreEqual(before.X, c.Position.X, 0.0001f);
            Assert.AreEqual(2, p.Objects.Count);
        }

        [Test]
        public void Lock_SurvivesSaveAndOpen_AndUndo()
        {
            Project p = _projects.CreateFromScan("Скан", Scan());
            StringAssert.Contains("\"locked\": true", ProjectSerializer.ToJson(p));
            Assert.IsTrue(new ProjectService(new ProjectStorage(_dir)).Load(p.Id).Objects.Single().Locked);

            Assert.IsTrue(_tools.SetLocked(Column().Id, false).Success);
            StringAssert.DoesNotContain("\"locked\"", ProjectSerializer.ToJson(p));
            Assert.IsTrue(_tools.MoveBy(Column().Id, 0.5f, 0f).Success);
            _commands.Undo();
            _commands.Undo();
            Assert.IsTrue(Column().Locked);
        }

        [Test]
        public void ManualColumn_AddAdjustLock()
        {
            _projects.CreateFromScan("Скан", new SpaceSnapshot
            {
                Id = "s", RoomHeight = 2.6f, FloorHeight = 0.5f, FloorBoundary = Scan().FloorBoundary
            });
            ToolResult r = _tools.AddFromCatalog(StructureRules.ColumnCatalogId, new PlanPoint(3f, 2f));
            Assert.IsTrue(r.Success, r.Message);
            PlacedObject c = Column();
            Assert.IsFalse(c.Locked);
            Assert.AreEqual(LayerIds.Architecture, c.Layer);
            Assert.AreEqual(2.6f, SizeOf(c).Y, 0.001f, "высота помещения");
            Assert.AreEqual(0.5f, c.Position.Y, 0.001f);
            Assert.Greater(PlanGeometry.Dist(c.Position.X, c.Position.Z, 3f, 2f), 0.7f, "не на голове у пользователя");

            Assert.IsTrue(_tools.MoveTo(c.Id, new PlanPoint(1.23f, 1.17f)).Success);
            Assert.IsTrue(_tools.AdjustStructure(c.Id, 0.01f, -0.01f, 0.1f, -0.05f, 1f).Success);
            Assert.AreEqual(1.24f, c.Position.X, 0.001f, "без сетки 5 см");
            Assert.AreEqual(1.16f, c.Position.Z, 0.001f);
            Assert.AreEqual(0.6f, SizeOf(c).X, 0.001f);
            Assert.AreEqual(0.45f, SizeOf(c).Z, 0.001f);
            Assert.AreEqual(1f, c.Rotation.Y, 0.001f);
            Assert.IsFalse(_tools.MoveTo(c.Id, new PlanPoint(20f, 1f)).Success, "за стенами нельзя");

            Assert.IsTrue(_tools.SetLocked(c.Id, true).Success);
            Assert.IsFalse(_tools.MoveTo(c.Id, new PlanPoint(2f, 2f)).Success);
            Assert.IsTrue(StructureRules.IsFixedStructure(c));
        }

        [Test]
        public void ManualColumn_AlignsToSkewedWall()
        {
            SpaceSnapshot s = Scan();
            s.Volumes.Clear();
            double t = 10.0 * Math.PI / 180.0;   // комната повёрнута на 10°
            for (int i = 0; i < s.FloorBoundary.Count; i++)
            {
                PlanPoint q = s.FloorBoundary[i];
                s.FloorBoundary[i] = new PlanPoint((float)(q.X * Math.Cos(t) + q.Z * Math.Sin(t)), (float)(-q.X * Math.Sin(t) + q.Z * Math.Cos(t)));
            }
            _projects.CreateFromScan("Скан", s);
            Assert.IsTrue(_tools.AddColumn(new PlanPoint(3.3f, 1.4f)).Success);
            Assert.AreEqual(10f, Column().Rotation.Y, 0.2f);
        }

        [Test]
        public void Furniture_CollidesWithColumn()
        {
            Project p = _projects.CreateFromScan("Скан", Scan());
            string id = _tools.AddFromCatalog("chair_office_01", new PlanPoint(1f, 1f)).ObjectId;
            Assert.IsTrue(_tools.MoveTo(id, new PlanPoint(3f, 2f)).Success);
            Assert.IsTrue(CollisionService.CheckObject(p, p.Objects.Find(o => o.Id == id), _catalog).HasCollisions);
        }

        [Test]
        public void Column_IsInEveryVariant_AndDeletedFromAll()
        {
            Project p = _projects.CreateFromScan("Скан", Scan());
            string first = p.ActiveVariantId;
            _commands.Execute(new CreateVariantCommand(false));
            Assert.AreEqual(1, p.Objects.Count, "в пустом варианте колонна есть");
            string id = _tools.AddColumn(new PlanPoint(1f, 1f)).ObjectId;
            _commands.Execute(new SwitchVariantCommand(first));
            Assert.IsTrue(p.Objects.Exists(o => o.Id == id), "новая колонна есть и в первом варианте");
            Assert.IsTrue(_tools.Delete(id).Success);
            Assert.IsFalse(p.Objects.Exists(o => o.Id == id) || p.InactiveObjects.Exists(o => o.Id == id));
            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("; ", ProjectValidator.Validate(p)));
        }

        [Test]
        public void AnyFurniture_CanBeLocked()
        {
            _projects.CreateFromScan("Скан", Scan());
            string id = _tools.AddFromCatalog("chair_office_01", new PlanPoint(1f, 1f)).ObjectId;
            Assert.IsTrue(_tools.SetLocked(id, true).Success);
            Assert.IsFalse(_tools.MoveBy(id, 0.5f, 0f).Success);
            Assert.IsTrue(_tools.SetLocked(id, false).Success);
            Assert.IsTrue(_tools.MoveBy(id, 0.5f, 0f).Success);
        }
    }
}
