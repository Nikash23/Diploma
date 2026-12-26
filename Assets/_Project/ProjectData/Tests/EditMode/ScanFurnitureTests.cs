// Тесты: мебель из скана (столы, диваны, шкафы MRUK) становится существующими предметами проекта,
// чтобы в VR на их местах не было пусто, и не считается «пересечением» с самой собой.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class ScanFurnitureTests
    {
        private string _dir;
        private CatalogService _catalog;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "xri_scanf_" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/catalog.json");
            _catalog = new CatalogService(CatalogSerializer.FromJson(File.ReadAllText(path)));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (IOException) { }
        }

        // Комната 6 × 4 м, пол на высоте 0,5 (как в скане: координаты мира шлема).
        private static SpaceSnapshot Room()
        {
            var s = new SpaceSnapshot { Id = "snap", RoomHeight = 2.6f, FloorHeight = 0.5f };
            s.FloorBoundary.AddRange(new[] { new PlanPoint(0, 0), new PlanPoint(6, 0), new PlanPoint(6, 4), new PlanPoint(0, 4) });
            return s;
        }

        private static SnapshotVolume Volume(string id, string label, float x, float z, float w, float h, float d, float yaw = 0f, float floor = 0.5f)
        {
            return new SnapshotVolume
            {
                Id = id, Label = label, RotationY = yaw,
                Center = new Vec3(x, floor + h / 2f, z), Size = new Vec3(w, h, d)
            };
        }

        private static SpaceSnapshot RealScan()
        {
            string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/scan_test_room.json");
            return ProjectSerializer.FromJson(File.ReadAllText(path)).SpaceSnapshots[0];
        }

        [Test]
        public void Table_BecomesExistingCatalogItem_StretchedToScan()
        {
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("v1", "table", 2f, 1.5f, 1.6f, 0.75f, 0.8f, 90f));
            ScanBuildResult r = ScanRoomBuilder.Build(s, new ScanBuildOptions { Catalog = _catalog });

            Assert.AreEqual(1, r.Objects.Count);
            PlacedObject o = r.Objects[0];
            Assert.AreEqual("table_dining_01", o.CatalogId);
            Assert.AreEqual(ElementState.Existing, o.State);
            Assert.AreEqual("v1", o.SourceId);
            Assert.IsTrue(ScanRoomBuilder.IsFromScan(o));
            // основание на полу скана, центр в плане - центр объёма
            Assert.AreEqual(0.5f, o.Position.Y, 0.001f);
            Assert.AreEqual(2f, o.Position.X, 0.001f);
            Assert.AreEqual(1.5f, o.Position.Z, 0.001f);
            Assert.AreEqual(90f, o.Rotation.Y, 0.01f);
            // размер предмета = размер объёма
            CatalogItem item = _catalog.GetItem(o.CatalogId);
            Assert.AreEqual(1.6f, item.Size.X * o.Scale.X, 0.01f);
            Assert.AreEqual(0.75f, item.Size.Y * o.Scale.Y, 0.01f);
            Assert.AreEqual(0.8f, item.Size.Z * o.Scale.Z, 0.01f);
            StringAssert.Contains("предметов 1", r.Summary());
        }

        [Test]
        public void Labels_MapToCatalog_NoiseAndWallArtSkipped()
        {
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("a", "couch", 1, 1, 2.2f, 0.8f, 0.9f));
            s.Volumes.Add(Volume("b", "storage", 3, 1, 0.5f, 1.9f, 0.4f));
            s.Volumes.Add(Volume("c", "storage", 4, 1, 0.8f, 0.6f, 0.4f));
            s.Volumes.Add(Volume("d", "screen", 5, 1, 0.6f, 0.4f, 0.1f));
            s.Volumes.Add(Volume("e", "table", 2, 3, 1.0f, 0.4f, 0.6f));
            s.Volumes.Add(Volume("f", "wall_art", 2, 0.1f, 0.8f, 0.6f, 0.05f));
            s.Volumes.Add(Volume("g", "table", 4, 3, 0.7f, 0.02f, 0.5f));     // плоский шум скана
            s.Volumes.Add(Volume("h", "something_new", 5, 3, 0.5f, 0.5f, 0.5f));
            ScanBuildResult r = ScanRoomBuilder.Build(s, new ScanBuildOptions { Catalog = _catalog });

            var bySource = new Dictionary<string, string>();
            foreach (PlacedObject o in r.Objects) bySource[o.SourceId] = o.CatalogId;
            Assert.AreEqual("sofa_3seat_01", bySource["a"]);
            Assert.AreEqual("wardrobe_01", bySource["b"]);
            Assert.AreEqual("cabinet_low_01", bySource["c"]);
            Assert.AreEqual(ScanRoomBuilder.ScanObjectCatalogId, bySource["d"]);
            Assert.AreEqual("table_coffee_01", bySource["e"]);
            Assert.AreEqual(ScanRoomBuilder.ScanObjectCatalogId, bySource["h"]);
            Assert.IsFalse(bySource.ContainsKey("f"));
            Assert.IsFalse(bySource.ContainsKey("g"));
            Assert.AreEqual(6, r.Objects.Count);
        }

        [Test]
        public void WithoutCatalog_OnlyRoomIsBuilt()
        {
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("v1", "table", 2f, 1.5f, 1.6f, 0.75f, 0.8f));
            ScanBuildResult r = ScanRoomBuilder.Build(s);
            Assert.IsNotNull(r.Room);
            Assert.AreEqual(0, r.Objects.Count);
        }

        [Test]
        public void RealScan_AllFurnitureInsideRoom()
        {
            SpaceSnapshot s = RealScan();
            ScanBuildResult r = ScanRoomBuilder.Build(s, new ScanBuildOptions { Catalog = _catalog });
            Assert.AreEqual(25, s.Volumes.Count);
            // один «стол» высотой 2 см - шум скана, один стол стоит за стеклянной перегородкой (вне помещения)
            Assert.AreEqual(23, r.Objects.Count);
            Assert.IsTrue(r.Warnings.Exists(w => w.Contains("вне помещения пропущено: 1")));
            foreach (PlacedObject o in r.Objects)
            {
                Assert.IsNotNull(_catalog.GetItem(o.CatalogId), o.CatalogId);
                Assert.IsTrue(PlanGeometry.Contains(r.Room.Boundary, o.Position.X, o.Position.Z),
                    "предмет " + o.SourceId + " вне помещения");
            }
        }

        [Test]
        public void CreateFromScan_WithCatalog_AddsFurniture_SavedAndReloaded()
        {
            var service = new ProjectService(new ProjectStorage(_dir)) { ScanCatalog = _catalog };
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("v1", "couch", 3f, 2f, 2.2f, 0.8f, 0.9f));
            Project p = service.CreateFromScan("Скан", s);
            Assert.AreEqual(1, p.Objects.Count);

            Project loaded = new ProjectService(new ProjectStorage(_dir)).Load(p.Id);
            Assert.AreEqual(1, loaded.Objects.Count);
            Assert.AreEqual("v1", loaded.Objects[0].SourceId);
            Assert.AreEqual(ElementState.Existing, loaded.Objects[0].State);
        }

        [Test]
        public void UserObject_SourceIdNotWrittenToFile()
        {
            var p = new Project { Id = "p", Name = "P" };
            p.Objects.Add(new PlacedObject { Id = "o", CatalogId = "chair_office_01" });
            string json = ProjectSerializer.ToJson(p);
            StringAssert.DoesNotContain("sourceId", json);
            Assert.IsFalse(ScanRoomBuilder.IsFromScan(p.Objects[0]));
        }

        [Test]
        public void Replace_SwapsScanFurniture_KeepsUserFurniture_UndoRestores()
        {
            var p = new Project { Id = "p", Name = "P" };
            SpaceSnapshot s1 = Room();
            s1.Volumes.Add(Volume("old", "table", 2f, 1.5f, 1.2f, 0.75f, 0.8f));
            new BuildRoomFromScanCommand(ScanRoomBuilder.Build(s1, new ScanBuildOptions { Catalog = _catalog }), false).Execute(p);
            var mine = new PlacedObject { Id = "mine", CatalogId = "chair_office_01", Position = new Vec3(5f, 0.5f, 3f) };
            p.Objects.Add(mine);
            Assert.AreEqual(2, p.Objects.Count);

            SpaceSnapshot s2 = Room();
            s2.Volumes.Add(Volume("new1", "table", 2f, 1.5f, 1.2f, 0.75f, 0.8f));
            s2.Volumes.Add(Volume("new2", "couch", 4f, 3f, 2.0f, 0.8f, 0.9f));
            var cmd = new BuildRoomFromScanCommand(ScanRoomBuilder.Build(s2, new ScanBuildOptions { Catalog = _catalog }), true);
            cmd.Execute(p);
            Assert.AreEqual(3, p.Objects.Count);
            Assert.IsTrue(p.Objects.Contains(mine));
            Assert.IsFalse(p.Objects.Exists(o => o.SourceId == "old"));
            StringAssert.Contains("предметов из скана 1", cmd.ReplacedSummary());

            cmd.Undo(p);
            Assert.AreEqual(2, p.Objects.Count);
            Assert.IsTrue(p.Objects.Exists(o => o.SourceId == "old"));
        }

        private static bool HasKind(CollisionReport report, CollisionKind kind)
        {
            foreach (Collision c in report.Collisions) if (c.Kind == kind) return true;
            return false;
        }

        // Реальность «всё занято»: так отвечала бы проверка A для стола из скана, стоящего ровно на настоящем столе.
        private sealed class AlwaysBlocked : IRealityCollisionChecker
        {
            public int Calls;
            public bool IsBlocked(float cx, float cy, float cz, float sx, float sy, float sz, float yaw, out string reason)
            {
                Calls++;
                reason = "Пересекается с реальным объектом: TABLE.";
                return true;
            }
        }

        [Test]
        public void ScanFurniture_NotRedAgainstReality_UserObjectStillChecked()
        {
            var p = new Project { Id = "p", Name = "P" };
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("t", "table", 2f, 1.5f, 1.6f, 0.75f, 0.8f));
            s.Volumes.Add(Volume("m", "screen", 2f, 1.5f, 0.6f, 0.4f, 0.1f, 0f, 1.2f));   // монитор на столе
            p.SpaceSnapshots.Add(s);
            new BuildRoomFromScanCommand(ScanRoomBuilder.Build(s, new ScanBuildOptions { Catalog = _catalog }), false).Execute(p);
            var reality = new AlwaysBlocked();

            foreach (PlacedObject o in p.Objects)
                Assert.IsFalse(CollisionService.CheckObject(p, o, _catalog, reality).HasCollisions, o.SourceId);
            Assert.AreEqual(0, reality.Calls);

            // Стул пользователя, задвинутый в стол из скана: красный и из-за стола проекта, и из-за реальности.
            var chair = new PlacedObject { Id = "c", CatalogId = "chair_office_01", Position = new Vec3(2f, 0.5f, 1.5f) };
            p.Objects.Add(chair);
            CollisionReport report = CollisionService.CheckObject(p, chair, _catalog, reality);
            Assert.IsTrue(report.HasCollisions);
            Assert.IsTrue(HasKind(report, CollisionKind.Object));
            Assert.IsTrue(HasKind(report, CollisionKind.Reality));
        }

        [Test]
        public void MovedScanFurniture_TurnsRed_AndMarksTheOneItHits()
        {
            var p = new Project { Id = "p", Name = "P" };
            SpaceSnapshot s = Room();
            s.Volumes.Add(Volume("t1", "table", 2f, 1.5f, 1.2f, 0.75f, 0.8f));
            s.Volumes.Add(Volume("t2", "table", 4.5f, 1.5f, 1.2f, 0.75f, 0.8f));
            p.SpaceSnapshots.Add(s);
            new BuildRoomFromScanCommand(ScanRoomBuilder.Build(s, new ScanBuildOptions { Catalog = _catalog }), false).Execute(p);
            PlacedObject t1 = p.Objects.Find(o => o.SourceId == "t1");
            PlacedObject t2 = p.Objects.Find(o => o.SourceId == "t2");
            Assert.IsTrue(ScanRoomBuilder.IsAtScanPlace(p, t1));
            Assert.IsFalse(CollisionService.CheckObject(p, t1, _catalog).HasCollisions);

            // второй стол из скана наложили на первый
            t2.Position = new Vec3(2.3f, t2.Position.Y, 1.5f);
            Assert.IsFalse(ScanRoomBuilder.IsAtScanPlace(p, t2));
            Assert.IsTrue(CollisionService.CheckObject(p, t2, _catalog).HasCollisions, "подвинутый стол красный");
            Assert.IsTrue(CollisionService.CheckObject(p, t1, _catalog).HasCollisions, "стол, на который наехали, тоже красный");

            // повернули на месте - тоже уже не «как в скане»
            t2.Position = new Vec3(4.5f, t2.Position.Y, 1.5f);
            Assert.IsTrue(ScanRoomBuilder.IsAtScanPlace(p, t2));
            t2.Rotation = new Vec3(0f, 30f, 0f);
            Assert.IsFalse(ScanRoomBuilder.IsAtScanPlace(p, t2));
        }
    }
}
