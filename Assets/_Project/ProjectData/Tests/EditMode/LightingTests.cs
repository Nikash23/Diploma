// Освещение (B-15, FR-114): время суток и светильники.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class LightingTests
    {
        private CatalogService _catalog;

        [SetUp]
        public void SetUp()
        {
            _catalog = CatalogService.FromJson(File.ReadAllText(Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/catalog.json")));
        }

        private static Project Room(RoomTemplate template = RoomTemplate.Rectangular)
        {
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec { Name = "Комната", Template = template });
            Project p = ProjectFactory.Create("Свет", ProjectSource.Template);
            p.Rooms.Add(made.Room);
            p.Walls.AddRange(made.Walls);
            return p;
        }

        private Project WithLamps(out List<string> ids)
        {
            Project p = Room();
            List<PlacedObject> lamps = LightingRules.CeilingLamps(p, _catalog);
            foreach (PlacedObject o in lamps) new AddObjectCommand(o).Execute(p);
            ids = lamps.Select(o => o.Id).ToList();
            return p;
        }

        [Test]
        public void Day_IsBright_Night_IsDark()
        {
            DayLight day = DayLight.At(13f), evening = DayLight.At(19f), night = DayLight.At(23f);
            Assert.Greater(day.SunHeight, 45f);
            Assert.Greater(evening.SunHeight, 0f);
            Assert.Less(evening.SunHeight, 20f, "вечером солнце низко");
            Assert.Less(night.SunHeight, 0f);
            Assert.AreEqual(0f, night.Sun);
            Assert.Greater(day.Sky.G, evening.Sky.G);
            Assert.Greater(evening.Sky.G, night.Sky.G);
            Assert.Less(evening.SunColor.B, day.SunColor.B, "вечерний свет теплее");
        }

        // Время на экране меняется плавно: соседние минуты не должны отличаться рывком, и через полночь тоже.
        [Test]
        public void Light_ChangesWithoutJumps()
        {
            DayLight was = DayLight.At(0f);
            for (int i = 1; i <= 24 * 30; i++)
            {
                DayLight now = DayLight.At(i / 30f);
                string at = LightingRules.Clock(i / 30f);
                Assert.Less(System.Math.Abs(now.Sun - was.Sun), 0.2f, at);
                Assert.Less(System.Math.Abs(now.Sky.G - was.Sky.G), 0.03f, at);
                Assert.Less(System.Math.Abs(now.SunHeight - was.SunHeight), 2f, at);
                was = now;
            }
        }

        [Test]
        public void Clock_And_PartOfDay()
        {
            Assert.AreEqual("13:30", LightingRules.Clock(13.5f));
            Assert.AreEqual("23:00", LightingRules.Clock(-1f));
            Assert.AreEqual("00:00", LightingRules.Clock(24f));
            Assert.AreEqual("утро", LightingRules.PartOfDay(8f));
            Assert.AreEqual("день", LightingRules.PartOfDay(13f));
            Assert.AreEqual("вечер", LightingRules.PartOfDay(19f));
            Assert.AreEqual("ночь", LightingRules.PartOfDay(23f));
        }

        [Test]
        public void Sun_StandsWhereWindowsAre()
        {
            foreach (int wall in new[] { 0, 1, 2, 3 })
            {
                Project p = Room();
                Wall w = p.Walls[wall];
                p.Openings.Add(new Opening { Id = "o", WallId = w.Id, Type = OpeningType.Window, Offset = 1f, Width = 1.5f, Height = 1.4f, SillHeight = 0.9f });
                float yaw = LightingRules.SunYawOf(p) * 0.0174533f;
                // Шаг от середины стены к солнцу выводит из комнаты.
                float x = (w.A.X + w.B.X) / 2f + (float)System.Math.Sin(yaw) * 0.5f, z = (w.A.Z + w.B.Z) / 2f + (float)System.Math.Cos(yaw) * 0.5f;
                Assert.IsFalse(PlanGeometry.Contains(p.Rooms[0].Boundary, x, z), "стена " + wall);
            }
        }

        [Test]
        public void DayLight_Command_SavesAndUndoes()
        {
            Project p = Room();
            string before = ProjectSerializer.ToJson(p);
            StringAssert.DoesNotContain("lighting\":", before.Replace(" ", ""));
            var command = new SetDayLightCommand(19f, -90f);
            command.Execute(p);
            Project copy = ProjectSerializer.FromJson(ProjectSerializer.ToJson(p));
            Assert.AreEqual(19f, LightingRules.HourOf(copy));
            Assert.AreEqual(270f, LightingRules.SunYawOf(copy));
            command.Undo(p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(p));
        }

        [TestCase(RoomTemplate.Rectangular)]
        [TestCase(RoomTemplate.LShaped)]
        [TestCase(RoomTemplate.Corridor)]
        public void CeilingLamps_HangInsideTheRoom(RoomTemplate template) { CheckHung(template); }

        [Test]
        public void CeilingLamps_HangInAllRooms()
        {
            foreach (RoomTemplate t in new[] { RoomTemplate.Rectangular, RoomTemplate.LShaped, RoomTemplate.Corridor }) CheckHung(t);
        }

        [Test]
        public void CeilingLamps_BigRoomGetsMore()
        {
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec
            {
                Name = "Комната", Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, 8f }, { TemplateParam.Depth, 6f } }
            });
            Project p = ProjectFactory.Create("Свет", ProjectSource.Template);
            p.Rooms.Add(made.Room);
            p.Walls.AddRange(made.Walls);
            Assert.AreEqual(6, LightingRules.CeilingLamps(p, _catalog).Count);
        }

        private void CheckHung(RoomTemplate template)
        {
            Project p = Room(template);
            List<PlacedObject> lamps = LightingRules.CeilingLamps(p, _catalog);
            Assert.Greater(lamps.Count, 0, template.ToString());
            Assert.LessOrEqual(lamps.Count, LightingRules.MaxCeilingLamps);
            foreach (PlacedObject o in lamps)
            {
                Assert.IsTrue(PlanGeometry.Contains(p.Rooms[0].Boundary, o.Position.X, o.Position.Z));
                Assert.AreEqual(p.Rooms[0].Elevation + p.Rooms[0].Height, o.Position.Y, 0.001f);
                Assert.AreEqual(LayerIds.Lighting, o.Layer);
                Lamp lamp = LightingRules.LampOf(p, o, _catalog.GetItem(o.CatalogId));
                Assert.IsTrue(lamp.On && lamp.Down);
                Assert.Less(lamp.From.Y, o.Position.Y);
            }
        }

        [Test]
        public void Switch_TurnsOffSavesAndUndoes()
        {
            List<string> ids;
            Project p = WithLamps(out ids);
            string before = ProjectSerializer.ToJson(p);
            var command = new SwitchLampsCommand(ids.Take(1), false);
            command.Execute(p);
            Assert.AreEqual(ids.Count - 1, LightingRules.Lamps(ProjectSerializer.FromJson(ProjectSerializer.ToJson(p)), _catalog).Count(l => l.On));
            command.Undo(p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(p));
            Assert.AreEqual(ids.Count, LightingRules.Lamps(p, _catalog).Select(l => l.Name).Distinct().Count(), "у одинаковых ламп номера");
            Assert.Throws<System.InvalidOperationException>(() => new SwitchLampsCommand(new[] { "нет" }, true).Execute(p));
        }

        [Test]
        public void Copy_OfSwitchedOffLamp_IsOff()
        {
            List<string> ids;
            Project p = WithLamps(out ids);
            new SwitchLampsCommand(ids, false).Execute(p);
            var copy = new DuplicateObjectCommand(ids[0], new Vec3(1f, 2.7f, 1f));
            copy.Execute(p);
            Assert.IsTrue(p.Objects.Find(o => o.Id == copy.NewObjectId).LightOff);
        }

        // Расстановка меняет мебель на полу, а лампы остаются висеть.
        [Test]
        public void Arranging_KeepsLamps()
        {
            List<string> ids;
            Project p = WithLamps(out ids);
            var chair = new PlacedObject { Id = "new", CatalogId = "chair_office_01", Position = new Vec3(2f, 0f, 2f) };
            List<string> hanging = RoomLayout.Hanging(p, _catalog);
            CollectionAssert.AreEquivalent(ids, hanging);
            string before = ProjectSerializer.ToJson(p);
            var command = new ArrangeRoomCommand(new List<PlacedObject> { chair }, false, "Тест · Удобно", hanging);
            command.Execute(p);
            Assert.AreEqual(ids.Count + 1, p.Objects.Count);
            Assert.AreEqual("Тест · Удобно", VariantRules.Active(p).Name);
            command.Undo(p);
            Assert.AreEqual(before, ProjectSerializer.ToJson(p));
        }
    }
}
