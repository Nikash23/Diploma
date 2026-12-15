// Тесты B-03: помещение проекта по снимку пространства (FR-007, FR-211).
// Настоящий снимок - скан тестовой комнаты от A (Docs/project_ace9d8808c91.json, 09.12.2026):
// Г-образная комната около 10,2 × 5,9 м с нишей, 1 дверь, 5 окон.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class ScanBuildTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "xri_scan_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (IOException) { }
        }

        private static SpaceSnapshot RealScan()
        {
            string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Samples/scan_test_room_2026-12-09.json");
            Project p = ProjectSerializer.FromJson(File.ReadAllText(path));
            Assert.AreEqual(1, p.SpaceSnapshots.Count);
            return p.SpaceSnapshots[0];
        }

        // Прямоугольная комната inner: 0..w по X, 0..d по Z; дверь и окно.
        private static SpaceSnapshot Rectangle(float w, float d, float h = 2.6f)
        {
            var s = new SpaceSnapshot { Id = "snap", RoomHeight = h };
            s.FloorBoundary.AddRange(new[] { new PlanPoint(0, 0), new PlanPoint(w, 0), new PlanPoint(w, d), new PlanPoint(0, d) });
            s.Planes.Add(new SnapshotPlane { Id = "door", Kind = SnapshotPlaneKind.Door, Center = new Vec3(1.5f, 1.0f, 0f), Size = new Size2(0.9f, 2.0f) });
            s.Planes.Add(new SnapshotPlane { Id = "win", Kind = SnapshotPlaneKind.Window, Center = new Vec3(w, 1.5f, d / 2f), Size = new Size2(1.2f, 1.2f) });
            return s;
        }

        private static float Inner(ScanBuildResult r, bool alongX)
        {
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(r.Room.Boundary, out minX, out maxX, out minZ, out maxZ);
            float t = r.Walls[0].Thickness;
            return (alongX ? maxX - minX : maxZ - minZ) - t;
        }

        // ---------- прямоугольник ----------

        [Test]
        public void Rectangle_WallsOnAxes_InnerSizeMatchesScan()
        {
            ScanBuildResult r = ScanRoomBuilder.Build(Rectangle(4f, 3f));
            Assert.IsNotNull(r.Room);
            Assert.AreEqual(4, r.Walls.Count);
            Assert.AreEqual(4f, Inner(r, true), 0.002, "от стены до стены по X - как в скане");
            Assert.AreEqual(3f, Inner(r, false), 0.002);
            Assert.AreEqual(2.6f, r.Room.Height, 0.001);
            Assert.Greater(RoomDimensions.SignedArea(r.Room.Boundary), 0f, "обход как у шаблонов");
            foreach (Wall w in r.Walls) Assert.AreEqual(ElementState.Existing, w.State);
            Assert.AreEqual(ElementState.Existing, r.Room.State);
        }

        [Test]
        public void Rectangle_DoorAndWindow_OnRightWalls()
        {
            ScanBuildResult r = ScanRoomBuilder.Build(Rectangle(4f, 3f));
            Assert.AreEqual(2, r.Openings.Count, string.Join(" / ", r.Warnings));

            Opening door = r.Openings.Find(o => o.Type == OpeningType.Door);
            Wall doorWall = r.Walls.Find(w => w.Id == door.WallId);
            Assert.AreEqual(-0.1f, doorWall.A.Z, 0.002, "дверь на стене z = 0 (ось сдвинута наружу)");
            Assert.AreEqual(0f, door.SillHeight, 0.001);
            Assert.AreEqual(0.9f, door.Width, 0.001);
            // Ось стены начинается в (-0,1; -0,1): центр двери 1,5 м от внутреннего угла -> 1,6 м от A.
            Assert.AreEqual(1.6f - 0.45f, door.Offset, 0.005);
            Assert.IsTrue(doorWall.OpeningIds.Contains(door.Id));

            Opening window = r.Openings.Find(o => o.Type == OpeningType.Window);
            Assert.AreEqual(0.9f, window.SillHeight, 0.001, "подоконник = центр - половина высоты");
            Assert.AreEqual(4.1f, r.Walls.Find(w => w.Id == window.WallId).A.X, 0.002);
        }

        [Test]
        public void ReversedBoundary_IsNormalized()
        {
            SpaceSnapshot s = Rectangle(4f, 3f);
            s.FloorBoundary.Reverse();
            ScanBuildResult r = ScanRoomBuilder.Build(s);
            Assert.Greater(RoomDimensions.SignedArea(r.Room.Boundary), 0f);
            Assert.AreEqual(4f, Inner(r, true), 0.002);
        }

        [Test]
        public void NoBoundary_UsesFloorPlane()
        {
            var s = new SpaceSnapshot { Id = "s", RoomHeight = 2.5f };
            s.Planes.Add(new SnapshotPlane { Id = "f", Kind = SnapshotPlaneKind.Floor, Center = new Vec3(2f, 0f, 1.5f), RotationY = 90f, Size = new Size2(3f, 4f) });
            ScanBuildResult r = ScanRoomBuilder.Build(s);
            Assert.IsNotNull(r.Room);
            Assert.AreEqual(4, r.Walls.Count);
            // MRUK: ширина вдоль локальной X; при повороте на 90° она идёт по Z мира.
            Assert.AreEqual(4f, Inner(r, true), 0.01);
            Assert.AreEqual(3f, Inner(r, false), 0.01);
            StringAssert.Contains("прямоугольником", r.Warnings[0]);
        }

        [Test]
        public void NoBoundaryNoFloor_NothingBuilt_Explained()
        {
            ScanBuildResult r = ScanRoomBuilder.Build(new SpaceSnapshot { Id = "s" });
            Assert.IsNull(r.Room);
            Assert.IsNotEmpty(r.Warnings);
            Assert.Throws<ArgumentException>(() => new BuildRoomFromScanCommand(r, false));
        }

        [Test]
        public void NoHeight_UsesCeilingPlane_ThenDefault()
        {
            SpaceSnapshot s = Rectangle(3f, 3f, 0f);
            s.Planes.Add(new SnapshotPlane { Id = "c", Kind = SnapshotPlaneKind.Ceiling, Center = new Vec3(1.5f, 2.42f, 1.5f), Size = new Size2(3f, 3f) });
            Assert.AreEqual(2.42f, ScanRoomBuilder.Build(s).Room.Height, 0.001);

            SpaceSnapshot bare = Rectangle(3f, 3f, 0f);
            ScanBuildResult r = ScanRoomBuilder.Build(bare);
            Assert.AreEqual(2.7f, r.Room.Height, 0.001);
            Assert.IsTrue(r.Warnings.Exists(w => w.Contains("высоты")));
        }

        [Test]
        public void Simplify_DropsNoiseKeepsRealNiche()
        {
            var pts = new List<PlanPoint>
            {
                new PlanPoint(0, 0), new PlanPoint(2f, 0.01f), new PlanPoint(4, 0),   // почти прямая линия
                new PlanPoint(4, 3), new PlanPoint(4.05f, 3.02f),                       // шум: ребро 5 см
                new PlanPoint(2.5f, 3), new PlanPoint(2.5f, 3.5f), new PlanPoint(1.5f, 3.5f), new PlanPoint(1.5f, 3), // ниша 1 × 0,5
                new PlanPoint(0, 3)
            };
            List<PlanPoint> clean = ScanRoomBuilder.Simplify(pts, 0.15f, 10f);
            Assert.AreEqual(8, clean.Count, "4 угла + 4 угла ниши");
            Assert.IsFalse(clean.Exists(p => Math.Abs(p.X - 2f) < 0.01f && Math.Abs(p.Z) < 0.05f), "излом на прямой убран");
        }

        [Test]
        public void Opening_TooFarFromWalls_SkippedWithReason()
        {
            SpaceSnapshot s = Rectangle(4f, 3f);
            s.Planes.Add(new SnapshotPlane { Id = "lost", Kind = SnapshotPlaneKind.Window, Center = new Vec3(2f, 1.5f, 1.5f), Size = new Size2(1f, 1f) });
            ScanBuildResult r = ScanRoomBuilder.Build(s);
            Assert.AreEqual(2, r.Openings.Count);
            Assert.IsTrue(r.Warnings.Exists(w => w.Contains("lost") && w.Contains("рядом нет стены")));
        }

        [Test]
        public void Opening_Overlapping_SecondSkipped()
        {
            SpaceSnapshot s = Rectangle(4f, 3f);
            s.Planes.Add(new SnapshotPlane { Id = "door2", Kind = SnapshotPlaneKind.Door, Center = new Vec3(1.8f, 1f, 0f), Size = new Size2(0.9f, 2f) });
            ScanBuildResult r = ScanRoomBuilder.Build(s);
            Assert.AreEqual(2, r.Openings.Count);
            Assert.IsTrue(r.Warnings.Exists(w => w.Contains("door2") && w.Contains("перекрывает")));
        }

        // ---------- настоящий скан тестовой комнаты ----------

        [Test]
        public void RealScan_TestRoom_SizeHeightOpenings()
        {
            ScanBuildResult r = ScanRoomBuilder.Build(RealScan());
            Assert.IsNotNull(r.Room, string.Join(" / ", r.Warnings));
            TestContextLog(r);

            // Рулеткой (Docs/Test_room_measurements.md у A) комната около 10,0 × 5,8 м; скан - 10,2 × 5,9 м.
            Assert.AreEqual(10.25f, r.InnerWidth, 0.15f);
            Assert.AreEqual(5.9f, r.InnerDepth, 0.15f);
            Assert.AreEqual(2.48f, r.Room.Height, 0.01f);
            Assert.GreaterOrEqual(r.Walls.Count, 6, "Г-образная комната: не меньше 6 стен");
            Assert.LessOrEqual(r.Walls.Count, 10);

            int doors = r.Openings.FindAll(o => o.Type == OpeningType.Door).Count;
            int windows = r.Openings.FindAll(o => o.Type == OpeningType.Window).Count;
            Assert.AreEqual(1, doors, string.Join(" / ", r.Warnings));
            Assert.AreEqual(5, windows, string.Join(" / ", r.Warnings));

            // Все проёмы проходят те же проверки, что и проёмы, добавленные руками.
            foreach (Opening o in r.Openings)
            {
                Wall w = r.Walls.Find(x => x.Id == o.WallId);
                var others = r.Openings.FindAll(x => x.WallId == w.Id && x.Id != o.Id);
                Assert.IsNull(WallRules.CheckOpening(WallRules.Length(w), w.Height, others, o.Offset, o.Width, o.Height, o.SillHeight), o.Id);
            }
        }

        private static void TestContextLog(ScanBuildResult r)
        {
            // Видно в выводе теста: удобно сверять с рулеткой.
            Console.WriteLine(r.Summary());
            foreach (string w in r.Warnings) Console.WriteLine("  " + w);
        }

        [Test]
        public void RealScan_ProjectValidates_AndSavesAndOpens()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            Project p = projects.CreateFromScan("Скан тестовой комнаты", RealScan());

            Assert.AreEqual(ProjectSource.Scan, p.Source);
            Assert.AreEqual(1, p.Rooms.Count);
            Assert.IsNotEmpty(p.Walls);
            Assert.AreEqual(6, p.Openings.Count);
            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("; ", ProjectValidator.Validate(p)));
            Assert.IsNotNull(projects.LastScanBuild);

            Project reopened = projects.Load(p.Id);
            Assert.AreEqual(p.Walls.Count, reopened.Walls.Count);
            Assert.AreEqual(6, reopened.Openings.Count);
            Assert.AreEqual(1, reopened.SpaceSnapshots.Count, "снимок сохранён в проекте");
        }

        [Test]
        public void RealScan_RoomDimensions_LikeTapeMeasure()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            Project p = projects.CreateFromScan("Скан", RealScan());
            RoomDimensions dims = RoomDimensions.Compute(p, p.Rooms[0]);
            // «От стены до стены» у нас = по внутренним поверхностям = размер из скана.
            Assert.AreEqual(ScanRoomBuilder.Build(RealScan()).InnerWidth, dims.Width, 0.03f);
        }

        // ---------- команды ----------

        [Test]
        public void BuildCommand_ReplacesTemplateRoom_UndoRestores()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            var spec = new RoomSpec
            {
                Name = "Шаблон",
                Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, 6f }, { TemplateParam.Depth, 5f } }
            };
            TemplateProjectBuilder.CreateFromTemplate(projects, "Проект", spec);
            Project p = projects.Current;
            var commands = new CommandService(projects);
            p.Objects.Add(new PlacedObject { Id = "sofa", CatalogId = "sofa_3seat_01", Position = new Vec3(2f, 0f, 2f) });
            string oldRoom = p.Rooms[0].Id;
            int oldWalls = p.Walls.Count;

            ScanBuildResult r = ScanRoomBuilder.Build(Rectangle(4f, 3f));
            commands.Execute(new BuildRoomFromScanCommand(r, true));
            Assert.AreEqual(1, p.Rooms.Count);
            Assert.AreEqual(r.Room.Id, p.Rooms[0].Id);
            Assert.AreEqual(4, p.Walls.Count);
            Assert.AreEqual(2, p.Openings.Count);
            Assert.AreEqual(1, p.Objects.Count, "мебель не трогаем");

            commands.Undo();
            Assert.AreEqual(oldRoom, p.Rooms[0].Id);
            Assert.AreEqual(oldWalls, p.Walls.Count);
            Assert.AreEqual(0, p.Openings.Count);

            commands.Redo();
            Assert.AreEqual(r.Room.Id, p.Rooms[0].Id);
        }

        [Test]
        public void BuildCommand_AddMode_KeepsExisting()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            projects.Create("Пусто", ProjectSource.Scan);
            var commands = new CommandService(projects);
            commands.Execute(new BuildRoomFromScanCommand(ScanRoomBuilder.Build(Rectangle(4f, 3f)), false));
            Assert.AreEqual(1, projects.Current.Rooms.Count);
        }

        [Test]
        public void SetSnapshotCommand_AddsAndReplaces_WithUndo()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            projects.Create("Пусто", ProjectSource.Template);
            var commands = new CommandService(projects);
            Project p = projects.Current;

            commands.Execute(new SetSpaceSnapshotCommand(Rectangle(4f, 3f)));
            Assert.AreEqual(1, p.SpaceSnapshots.Count);
            SpaceSnapshot newer = Rectangle(5f, 3f);
            commands.Execute(new SetSpaceSnapshotCommand(newer));
            Assert.AreEqual(1, p.SpaceSnapshots.Count, "тот же id - замена");
            Assert.AreSame(newer, p.SpaceSnapshots[0]);

            commands.Undo();
            Assert.AreNotSame(newer, p.SpaceSnapshots[0]);
            commands.Undo();
            Assert.AreEqual(0, p.SpaceSnapshots.Count);
        }
    }
}
