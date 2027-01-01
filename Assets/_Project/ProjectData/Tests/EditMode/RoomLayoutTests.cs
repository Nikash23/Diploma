// Расстановка в шлеме: «Максимум» и «Удобно» по комнате проекта, с настоящей мебелью и без неё.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class RoomLayoutTests
    {
        private CatalogService _catalog;
        private ScanBuildResult _lab;

        [SetUp]
        public void SetUp()
        {
            string res = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources");
            _catalog = new CatalogService(CatalogSerializer.FromJson(File.ReadAllText(Path.Combine(res, "catalog.json"))));
            _lab = BimProjectBuilder.Build(BimModel.FromJson(File.ReadAllText(Path.Combine(res, "bim/google_lab.json"))), _catalog);
        }

        // Настоящий скан заставленной комнаты: столы, диваны, шкафы.
        private Project Scanned()
        {
            string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/scan_test_room.json");
            SpaceSnapshot snapshot = ProjectSerializer.FromJson(File.ReadAllText(path)).SpaceSnapshots[0];
            var p = new Project();
            p.SpaceSnapshots.Add(snapshot);
            new BuildRoomFromScanCommand(ScanRoomBuilder.Build(snapshot, new ScanBuildOptions { Catalog = _catalog }), false).Execute(p);
            return p;
        }

        private static Project Empty(RoomTemplate template)
        {
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec { Name = "Комната", Template = template });
            var p = new Project();
            p.Rooms.Add(made.Room);
            p.Walls.AddRange(made.Walls);
            return p;
        }

        private static void AddOpening(Project p, int wall, OpeningType type, float offset, float width)
        {
            var o = new Opening { Id = "o" + p.Openings.Count, WallId = p.Walls[wall].Id, Type = type, Offset = offset, Width = width, Height = 2f };
            p.Openings.Add(o);
            p.Walls[wall].OpeningIds.Add(o.Id);
        }

        private LayoutTask Task(Project p, bool avoid) { return RoomLayout.Prepare(p, _catalog, _lab.Objects, _lab.Room, avoid); }

        private FootRect Foot(PlacedObject o)
        {
            CatalogItem item = _catalog.GetItem(o.CatalogId);
            return FootRect.Of(new FloorItem { X = o.Position.X, Z = o.Position.Z, Yaw = o.Rotation.Y, Width = item.Size.X * o.Scale.X, Depth = item.Size.Z * o.Scale.Z });
        }

        [Test]
        public void FurnishedRoom_NewItemsNeverTouchRealOnes()
        {
            Project p = Scanned();
            Assert.IsTrue(RoomLayout.HasRealFurniture(p));
            LayoutTask task = Task(p, true);
            Assert.IsNull(task.Problem);
            Assert.IsNotNull(task.Door, "дверь берётся из скана");
            Assert.Greater(task.Windows.Count, 0, "окна берутся из скана");
            Assert.Greater(task.Limits.Obstacles.Count, 10);
            LayoutResult r = RoomLayout.Run(task);
            Assert.Greater(r.Max.Count, 0);
            Assert.Greater(r.Comfort.Count, 0);
            foreach (LayoutVariant v in r.Max.Concat(r.Comfort))
                foreach (PlacedObject o in RoomLayout.Objects(task, v))
                    foreach (FloorItem real in task.Limits.Obstacles)
                        Assert.IsFalse(Foot(o).Overlaps(FootRect.Of(real), 0.01f), o.CatalogId + " попал в " + real.Kind);
        }

        [Test]
        public void EmptiedRoom_HoldsMoreThanFurnished()
        {
            Project p = Scanned();
            LayoutTask empty = Task(p, false);
            Assert.AreEqual(0, empty.Limits.Obstacles.Count);
            LayoutResult all = RoomLayout.Run(empty), around = RoomLayout.Run(Task(p, true));
            Assert.Greater(all.Max[0].Fit.Items.Count, around.Max[0].Fit.Items.Count);
            Assert.Greater(all.Comfort[0].Report.Workplaces, around.Comfort[0].Report.Workplaces);
        }

        [Test] public void Comfort_KeepsAllRules() { CheckComfort(true); CheckComfort(false); }

        private void CheckComfort(bool avoid)
        {
            foreach (LayoutVariant v in RoomLayout.Run(Task(Scanned(), avoid), false).Comfort)
            {
                Assert.IsEmpty(v.Report.Problems);
                Assert.AreEqual(0, v.Report.Unreachable);
            }
        }

        // Все двери свободны, а не только та, от которой считаются проходы.
        [Test]
        public void EveryDoorStaysFree()
        {
            Project p = Empty(RoomTemplate.Rectangular);
            AddOpening(p, 0, OpeningType.Door, 0.5f, 0.9f);
            AddOpening(p, 2, OpeningType.Door, 1f, 1.2f);
            LayoutTask task = Task(p, true);
            Assert.AreEqual(1, task.Limits.KeepClear.Count);
            LayoutResult r = RoomLayout.Run(task);
            var doors = new[] { FootRect.FromCorners(task.Door.Clear), FootRect.FromCorners(task.Limits.KeepClear[0]) };
            foreach (LayoutVariant v in r.Max.Concat(r.Comfort))
                foreach (PlacedObject o in RoomLayout.Objects(task, v))
                    foreach (FootRect d in doors) Assert.IsFalse(Foot(o).Overlaps(d, 0.01f));
        }

        // В самой лаборатории «Удобно» вмещает всё: «Максимум» не должен показать меньше.
        [Test]
        public void Maximum_IsNeverSmallerThanComfort()
        {
            var p = new Project();
            p.Rooms.Add(_lab.Room);
            p.Walls.AddRange(_lab.Walls);
            p.Openings.AddRange(_lab.Openings);
            LayoutResult r = RoomLayout.Run(Task(p, true));
            Assert.GreaterOrEqual(r.Max[0].Fit.Items.Count, r.Comfort.Max(v => v.Fit.Items.Count));
        }

        [Test]
        public void NoDoor_OnlyMaximum()
        {
            LayoutResult r = RoomLayout.Run(Task(Empty(RoomTemplate.Rectangular), true));
            Assert.Greater(r.Max.Count, 0);
            Assert.AreEqual(0, r.Comfort.Count);
            Assert.IsNull(r.Max[0].Report);
        }

        // Новая мебель стоит на полу этой комнаты, а не на полу Google Lab.
        [Test]
        public void ItemsStandOnTheFloor_InsideWalls()
        {
            Project p = Scanned();
            LayoutTask task = Task(p, false);
            List<PlanPoint> walls = RoomDimensions.Inset(p, p.Rooms[0], -0.05f);
            foreach (LayoutVariant v in RoomLayout.Run(task, true, false).Max)
                foreach (PlacedObject o in RoomLayout.Objects(task, v))
                {
                    Assert.AreEqual(p.Rooms[0].Elevation, o.Position.Y, 0.02f);
                    FootRect f = Foot(o);
                    foreach (float x in new[] { -1f, 1f })
                        foreach (float z in new[] { -1f, 1f }) Assert.IsTrue(PlanGeometry.Contains(walls, f.Corner(x, z).X, f.Corner(x, z).Z), o.CatalogId);
                }
        }

        [Test]
        public void Command_MakesNewVariant_AndUndoReturnsEverything()
        {
            Project p = Scanned();
            LayoutTask task = Task(p, true);
            LayoutVariant v = RoomLayout.Run(task, false).Comfort[0];
            string before = ProjectSerializer.ToJson(p);
            int real = p.Objects.Count;

            var command = new ArrangeRoomCommand(RoomLayout.Objects(task, v), true, "Удобно");
            command.Execute(p);
            Assert.AreEqual("Удобно", VariantRules.Active(p).Name);
            Assert.AreEqual(real + v.Fit.Items.Count, p.Objects.Count, "настоящая мебель осталась, новая добавилась");
            string after = ProjectSerializer.ToJson(p);
            command.Undo(p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(p));
            command.Execute(p);
            Assert.AreEqual(after, ProjectSerializer.ToJson(p), "повтор даёт то же самое");
        }

        [Test]
        public void Command_EmptyRoom_HidesRealFurnitureOnlyInItsVariant()
        {
            Project p = Scanned();
            int real = p.Objects.Count;
            LayoutTask task = Task(p, false);
            LayoutVariant v = RoomLayout.Run(task, true, false).Max[0];
            new ArrangeRoomCommand(RoomLayout.Objects(task, v), false, "Максимум").Execute(p);
            Assert.AreEqual(v.Fit.Items.Count, p.Objects.Count);
            Assert.IsTrue(RoomLayout.HasRealFurniture(p), "скан не потерян: можно снова выбрать «Обходить»");
            new ArrangeRoomCommand(RoomLayout.Objects(task, v), false, "Максимум").Execute(p);
            Assert.AreEqual("Максимум 2", VariantRules.Active(p).Name);
            new SwitchVariantCommand(p.Variants[0].Id).Execute(p);
            Assert.AreEqual(real, p.Objects.Count, "в прежнем варианте всё на месте");
        }
    }
}
