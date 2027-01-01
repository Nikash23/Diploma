// Готовые наборы мебели: кабинет, класс, гостиная, коридор.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class RoomKitsTests
    {
        private CatalogService _catalog;

        [SetUp]
        public void SetUp()
        {
            _catalog = CatalogService.FromJson(File.ReadAllText(Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/catalog.json")));
        }

        private static Project Room(RoomTemplate template, string a, float x, string b, float z)
        {
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec { Name = "Комната", Template = template, Params = new Dictionary<string, float> { { a, x }, { b, z } } });
            Project p = ProjectFactory.Create("Набор", ProjectSource.Template);
            p.Rooms.Add(made.Room);
            p.Walls.AddRange(made.Walls);
            return p;
        }

        private static void Open(Project p, int wall, OpeningType type, float offset, float width)
        {
            var o = new Opening { Id = "o" + p.Openings.Count, WallId = p.Walls[wall].Id, Type = type, Offset = offset, Width = width, Height = 1.4f, SillHeight = type == OpeningType.Door ? 0f : 0.9f };
            p.Openings.Add(o);
            p.Walls[wall].OpeningIds.Add(o.Id);
        }

        private static Project Box(float x, float z)
        {
            Project p = Room(RoomTemplate.Rectangular, TemplateParam.Width, x, TemplateParam.Depth, z);
            Open(p, 0, OpeningType.Door, 0.5f, 0.9f);
            Open(p, 2, OpeningType.Window, 0.8f, 1.4f);
            return p;
        }

        private static Project Hall(float length, float width)
        {
            Project p = Room(RoomTemplate.Corridor, TemplateParam.Length, length, TemplateParam.Width, width);
            Open(p, 1, OpeningType.Door, 0.6f, 0.9f);
            Open(p, 0, OpeningType.Door, 4f, 0.8f);
            return p;
        }

        private LayoutTask Run(Project p, RoomKind kind, bool comfort, out List<LayoutVariant> found)
        {
            LayoutTask task = RoomLayout.PrepareKit(p, _catalog, kind, false);
            Assert.IsNull(task.Problem);
            LayoutResult r = RoomLayout.Run(task, !comfort, comfort);
            found = comfort ? r.Comfort : r.Max;
            return task;
        }

        // Стул смотрит на стол, если шаг от него вперёд приближает к столу. У офисного кресла перед модели - сторона -Z.
        private static bool Faces(PlacedObject who, float x, float z)
        {
            double yaw = who.Rotation.Y * Math.PI / 180.0;
            double side = who.CatalogId == "chair_office_01" ? -1.0 : 1.0;
            return Math.Sin(yaw) * side * (x - who.Position.X) + Math.Cos(yaw) * side * (z - who.Position.Z) > 0.0;
        }

        [Test]
        public void Comfort_KeepsRules_InAllRooms()
        {
            foreach (Project p in new[] { Box(4f, 3.5f), Box(6f, 4f), Box(8f, 6f), Box(11f, 8f) })
                foreach (RoomKind kind in RoomKits.All)
                {
                    if (kind == RoomKind.Corridor || (kind == RoomKind.Meeting && p.Rooms[0].Boundary.Max(c => c.X) < 5f)) continue;
                    List<LayoutVariant> found;
                    LayoutTask task = Run(p, kind, true, out found);
                    string name = kind + " " + p.Rooms[0].Boundary.Max(c => c.X);
                    Assert.Greater(found.Count, 0, name);
                    foreach (LayoutVariant v in found)
                    {
                        Assert.IsEmpty(v.Report.Problems, name);
                        foreach (PlacedObject o in RoomLayout.Objects(task, v))
                            Assert.IsTrue(PlanGeometry.Contains(p.Rooms[0].Boundary, o.Position.X, o.Position.Z), name + " " + o.CatalogId);
                    }
                }
        }

        // Мебель набора в редакторе не красная: стул под столом - не ошибка, шкаф не закрывает экран.
        [Test]
        public void Kits_HaveNoCollisions()
        {
            foreach (Project empty in new[] { Box(3f, 2.5f), Box(4f, 3.5f), Box(6f, 4f), Box(8f, 6f), Hall(12f, 2.5f) })
                foreach (RoomKind kind in RoomKits.All)
                    foreach (bool comfort in new[] { true, false })
                    {
                        List<LayoutVariant> found;
                        LayoutTask task = Run(empty, kind, comfort, out found);
                        foreach (LayoutVariant v in found)
                        {
                            Project p = ProjectSerializer.FromJson(ProjectSerializer.ToJson(empty));
                            p.Objects.AddRange(RoomLayout.Objects(task, v));
                            foreach (PlacedObject o in p.Objects)
                                foreach (Collision c in CollisionService.CheckObject(p, o, _catalog).Collisions)
                                    Assert.Fail(kind + " " + empty.Rooms[0].Boundary.Max(b => b.X) + ": " + o.CatalogId + ", " + c.Message);
                        }
                    }
        }

        [Test]
        public void Chair_GoesUnderTheTable_ButNotThroughIt()
        {
            Project p = Box(6f, 4f);
            Func<string, float, PlacedObject> put = (id, z) =>
            {
                var o = new PlacedObject { Id = IdGenerator.New("obj"), CatalogId = id, Position = new Vec3(3f, 0f, z) };
                p.Objects.Add(o);
                return o;
            };
            put("table_dining_01", 2f);
            float half = _catalog.GetItem("table_dining_01").Size.Z / 2f, chair = _catalog.GetItem("chair_wood_01").Size.Z / 2f;
            PlacedObject seat = put("chair_wood_01", 2f - half - chair + 0.2f);
            Assert.IsEmpty(CollisionService.CheckObject(p, seat, _catalog).Collisions);
            Assert.IsEmpty(CollisionService.CheckObject(p, p.Objects[0], _catalog).Collisions, "и стол при этом не красный");
            seat.Position = new Vec3(3f, 0f, 2f);
            Assert.IsNotEmpty(CollisionService.CheckObject(p, seat, _catalog).Collisions, "стул посреди стола");
        }

        [Test]
        public void Bedroom_HasWayToTheBed_AndKitchenIsOneRow()
        {
            List<LayoutVariant> found;
            LayoutTask task = Run(Box(4f, 3.5f), RoomKind.Bedroom, true, out found);
            Assert.AreEqual(1, found[0].CountOf(task, "bed_double_01"));
            Assert.AreEqual(2, found[0].CountOf(task, "nightstand_01"));
            task = Run(Box(5f, 4f), RoomKind.Kitchen, true, out found);
            foreach (LayoutVariant v in found)
            {
                List<PlacedObject> row = RoomLayout.Objects(task, v).FindAll(o => o.CatalogId == "fridge_01" || o.CatalogId == "kitchen_sink_01" || o.CatalogId == "kitchen_stove_01");
                Assert.AreEqual(3, row.Count);
                Assert.IsTrue(row.All(o => Math.Abs(o.Rotation.Y - row[0].Rotation.Y) < 0.1f));
            }
        }

        // Картины одного набора не остаются, когда ставят другой; то, что повесил человек, остаётся.
        [Test]
        public void KitPictures_LeaveWithTheKit()
        {
            Project p = Box(6f, 4f);
            List<LayoutVariant> found;
            LayoutTask task = Run(p, RoomKind.Class, true, out found);
            new ArrangeRoomCommand(RoomLayout.Objects(task, found[0]), false, "Класс", RoomLayout.Hanging(p, _catalog, found[0])).Execute(p);
            int hung = p.Objects.Count(o => o.SourceId == RoomLayout.KitMark);
            Assert.Greater(hung, 0);
            PlacedObject own = p.Objects.First(o => o.SourceId == RoomLayout.KitMark);
            own.SourceId = null;
            task = Run(p, RoomKind.Meeting, true, out found);
            List<string> keep = RoomLayout.Hanging(p, _catalog, found[0]);
            Assert.AreEqual(1, keep.Count);
            Assert.AreEqual(own.Id, keep[0]);
        }

        [Test]
        public void Class_EveryoneLooksAtTheBoard()
        {
            List<LayoutVariant> found;
            LayoutTask task = Run(Box(8f, 6f), RoomKind.Class, true, out found);
            foreach (LayoutVariant v in found)
            {
                List<PlacedObject> all = RoomLayout.Objects(task, v);
                PlacedObject board = all.Single(o => o.CatalogId == "board_wall_01");
                List<PlacedObject> pupils = all.FindAll(o => o.CatalogId == "chair_wood_01");
                Assert.Greater(pupils.Count, 3);
                Assert.AreEqual(pupils.Count, v.CountOf(task, "table_lecture_01"));
                foreach (PlacedObject c in pupils) Assert.IsTrue(Faces(c, board.Position.X, board.Position.Z), "стул спиной к доске");
            }
            Assert.GreaterOrEqual(found[0].CountOf(task, "table_lecture_01"), 9);
        }

        [Test]
        public void Living_SofaAndTvFaceEachOther()
        {
            List<LayoutVariant> found;
            LayoutTask task = Run(Box(8f, 6f), RoomKind.Living, true, out found);
            foreach (LayoutVariant v in found)
            {
                List<PlacedObject> all = RoomLayout.Objects(task, v);
                PlacedObject tv = all.Single(o => o.CatalogId == "tv_stand_01"), sofa = all.Single(o => o.CatalogId == "sofa_3seat_01");
                Assert.IsTrue(Faces(tv, sofa.Position.X, sofa.Position.Z) && Faces(sofa, tv.Position.X, tv.Position.Z));
                float apart = PlanGeometry.Dist(tv.Position.X, tv.Position.Z, sofa.Position.X, sofa.Position.Z);
                Assert.Less(apart, 5f);
                Assert.Greater(apart, 2.4f);
                Assert.IsTrue(all.Where(o => o.CatalogId == "lamp_floor_01").All(o => o.Layer == LayerIds.Lighting));
            }
        }

        // По коридору проходят от двери до обоих торцов и до второй двери, и проход не уже 1,2 м.
        [Test]
        public void Corridor_StaysWide()
        {
            foreach (Project p in new[] { Hall(12f, 2.5f), Hall(8f, 2f), Hall(15f, 3.5f) })
            {
                List<LayoutVariant> found;
                LayoutTask task = Run(p, RoomKind.Corridor, true, out found);
                Assert.Greater(found.Count, 0);
                foreach (LayoutVariant v in found)
                {
                    var walk = new WalkMap(task.Shape, task.Door, 0.05f);
                    walk.Walk(ComfortCheck.InRoom(task.Items, v.Fit).Where(i => !i.Flat).Select(FootRect.Of).ToList(), 1.2f);
                    Assert.AreEqual(1, task.Limits.KeepClear.Count);
                    Assert.IsTrue(walk.Reached(FootRect.FromCorners(task.Limits.KeepClear[0]), 0.6f), "ко второй двери не пройти");
                }
            }
        }

        [Test]
        public void Maximum_IsNotSmallerThanComfort()
        {
            foreach (RoomKind kind in RoomKits.All)
            {
                List<LayoutVariant> max, comfort;
                Run(Box(8f, 6f), kind, false, out max);
                Run(Box(8f, 6f), kind, true, out comfort);
                Assert.GreaterOrEqual(max[0].Fit.Items.Count, comfort[0].Fit.Items.Count, kind.ToString());
            }
        }

        // Комната стоит в проекте под углом и не в нуле, пол на втором этаже: мебель всё равно внутри и на полу.
        [Test]
        public void TurnedRoom_Works()
        {
            Project p = Box(8f, 6f);
            Func<PlanPoint, PlanPoint> move = c => { PlanPoint r = RoomAlignment.Rotate(c, 34f); return new PlanPoint(r.X + 20f, r.Z - 7f); };
            p.Rooms[0].Boundary = p.Rooms[0].Boundary.ConvertAll(c => move(c));
            p.Rooms[0].Elevation = 3f;
            foreach (Wall w in p.Walls) { w.A = move(w.A); w.B = move(w.B); }
            foreach (RoomKind kind in RoomKits.All)
            {
                List<LayoutVariant> found;
                LayoutTask task = Run(p, kind, true, out found);
                Assert.Greater(found.Count, 0, kind.ToString());
                foreach (PlacedObject o in RoomLayout.Objects(task, found[0]))
                {
                    Assert.IsTrue(PlanGeometry.Contains(p.Rooms[0].Boundary, o.Position.X, o.Position.Z), kind + " " + o.CatalogId);
                    if (_catalog.GetItem(o.CatalogId).Placement == PlacementRule.Floor) Assert.AreEqual(3f, o.Position.Y, 0.1f);
                    else Assert.AreEqual(4.6f, o.Position.Y, 0.25f);
                }
            }
        }

        [Test]
        public void SecondBoard_ReplacesTheFirst()
        {
            Project p = Box(8f, 6f);
            List<LayoutVariant> found;
            LayoutTask task = Run(p, RoomKind.Class, true, out found);
            for (int i = 0; i < 2; i++)
                new ArrangeRoomCommand(RoomLayout.Objects(task, found[i]), false, "Класс", RoomLayout.Hanging(p, _catalog, found[i])).Execute(p);
            Assert.AreEqual(1, p.Objects.Count(o => o.CatalogId == "board_wall_01"));
            Assert.IsEmpty(ProjectValidator.Validate(p));
        }

        [Test]
        public void Kind_IsSavedOrGuessed()
        {
            Project p = Box(6f, 4f);
            Assert.AreEqual(RoomKind.Office, RoomKits.KindOf(p));
            Assert.AreEqual(RoomKind.Corridor, RoomKits.KindOf(Hall(12f, 2.5f)));
            p.RoomKind = RoomKind.Living.ToString();
            Assert.AreEqual(RoomKind.Living, RoomKits.KindOf(ProjectSerializer.FromJson(ProjectSerializer.ToJson(p))));
            p.RoomKind = "Сауна";
            Assert.AreEqual(RoomKind.Office, RoomKits.KindOf(p), "неизвестный тип из новой версии не ломает проект");
        }
    }
}
