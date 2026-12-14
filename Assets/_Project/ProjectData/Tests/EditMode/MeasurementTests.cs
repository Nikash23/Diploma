// Тесты измерения (B-14, FR-109): расстояние между двумя точками, притяжение к углам, быстрые размеры комнаты.
// «Контрольное измерение» здесь - заранее известные размеры шаблонной комнаты: результат инструмента должен с ними совпасть.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using XrInterior.ProjectData;

namespace XrInterior.ProjectData.Tests
{
    public class MeasurementTests
    {
        private const float Eps = 0.001f;
        private string _dir;

        [SetUp]
        public void SetUp() { _dir = Path.Combine(Path.GetTempPath(), "xri_meas_" + Guid.NewGuid().ToString("N")); }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        // Прямоугольная комната 8 x 6 м по осям стен, стены 0,2 м: в чистоте 7,8 x 5,8 м.
        private Project Rect(float width = 8f, float depth = 6f)
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            var spec = new RoomSpec
            {
                Name = "Комната",
                Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, width }, { TemplateParam.Depth, depth } }
            };
            return TemplateProjectBuilder.CreateFromTemplate(projects, "T", spec);
        }

        // Г-образная 10 x 8 м с вырезом 4 x 3 м, стены 0,2 м.
        private Project LShaped()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            var spec = new RoomSpec
            {
                Name = "Г",
                Template = RoomTemplate.LShaped,
                Params = new Dictionary<string, float>
                {
                    { TemplateParam.Width, 10f }, { TemplateParam.Depth, 8f },
                    { TemplateParam.CutWidth, 4f }, { TemplateParam.CutDepth, 3f }
                }
            };
            return TemplateProjectBuilder.CreateFromTemplate(projects, "T", spec);
        }

        // ---------- расстояние ----------

        [Test]
        public void Distance_3_4_5()
        {
            var a = new Vec3(1f, 0f, 1f);
            var b = new Vec3(4f, 0f, 5f);
            Assert.AreEqual(5f, Measurement.Distance(a, b), Eps);
            Assert.AreEqual(5f, Measurement.HorizontalDistance(a, b), Eps);
            Assert.AreEqual(0f, Measurement.VerticalDistance(a, b), Eps);
        }

        [Test]
        public void Distance_SplitsIntoHorizontalAndVertical()
        {
            var r = new MeasureResult(new Vec3(0f, 2f, 0f), new Vec3(3f, 0f, 4f));
            Assert.AreEqual(Math.Sqrt(29.0), r.Distance, Eps);
            Assert.AreEqual(5f, r.Horizontal, Eps);
            Assert.AreEqual(2f, r.Vertical, Eps);
            StringAssert.Contains("по высоте 2,00 м", r.Describe());
        }

        [Test]
        public void Format_CentimetersWithComma()
        {
            Assert.AreEqual("2,35 м", Measurement.Format(2.345f));
            Assert.AreEqual("0,00 м", Measurement.Format(0f));
            Assert.AreEqual("7,80 м", Measurement.Format(7.8f));
            Assert.AreEqual("12,00 м²", Measurement.FormatArea(12f));
        }

        [Test]
        public void Describe_StraightLine_NoBreakdown()
        {
            var r = new MeasureResult(new Vec3(0f, 0f, 0f), new Vec3(2f, 0f, 0f));
            Assert.AreEqual("2,00 м", r.Describe());
        }

        // ---------- инструмент ----------

        [Test]
        public void Tool_Inactive_IgnoresPoints()
        {
            var tool = new MeasureTool();
            Assert.IsNull(tool.AddPoint(null, new Vec3(1f, 0f, 1f)));
            Assert.IsNull(tool.FirstPoint);
            Assert.IsNull(tool.Last);
        }

        [Test]
        public void Tool_TwoPoints_GiveResult_ThirdStartsNew()
        {
            var tool = new MeasureTool();
            int changes = 0;
            tool.Changed += () => changes++;
            tool.SetActive(true);

            Assert.IsNull(tool.AddPoint(null, new Vec3(0f, 0f, 0f)));
            Assert.IsNotNull(tool.FirstPoint);

            MeasureResult r = tool.AddPoint(null, new Vec3(0f, 0f, 3f));
            Assert.IsNotNull(r);
            Assert.AreEqual(3f, r.Distance, Eps);
            Assert.IsNull(tool.FirstPoint);
            Assert.AreSame(r, tool.Last);

            Assert.IsNull(tool.AddPoint(null, new Vec3(1f, 0f, 0f)));
            Assert.IsNotNull(tool.FirstPoint);
            Assert.AreSame(r, tool.Last, "Старый результат виден, пока не закончено новое измерение.");
            Assert.AreEqual(4, changes);
        }

        [Test]
        public void Tool_History_KeepsLastFive()
        {
            var tool = new MeasureTool();
            tool.SetActive(true);
            for (int i = 1; i <= 7; i++)
            {
                tool.AddPoint(null, new Vec3(0f, 0f, 0f));
                tool.AddPoint(null, new Vec3(i, 0f, 0f));
            }
            Assert.AreEqual(MeasureTool.HistoryLimit, tool.History.Count);
            Assert.AreEqual(3f, tool.History[0].Distance, Eps);
            Assert.AreEqual(7f, tool.History[4].Distance, Eps);
        }

        [Test]
        public void Tool_CancelAndClear()
        {
            var tool = new MeasureTool();
            tool.SetActive(true);
            tool.AddPoint(null, new Vec3(0f, 0f, 0f));
            tool.AddPoint(null, new Vec3(1f, 0f, 0f));
            tool.AddPoint(null, new Vec3(2f, 0f, 0f));

            tool.CancelPoint();
            Assert.IsNull(tool.FirstPoint);
            Assert.IsNotNull(tool.Last);

            tool.Clear();
            Assert.IsNull(tool.Last);
            Assert.AreEqual(0, tool.History.Count);
            Assert.IsTrue(tool.Active, "Сброс не выключает режим.");
        }

        [Test]
        public void Tool_TurnOff_DropsFirstPoint_KeepsResult()
        {
            var tool = new MeasureTool();
            tool.SetActive(true);
            tool.AddPoint(null, new Vec3(0f, 0f, 0f));
            tool.AddPoint(null, new Vec3(1f, 0f, 0f));
            tool.AddPoint(null, new Vec3(5f, 0f, 0f));
            tool.SetActive(false);
            Assert.IsNull(tool.FirstPoint);
            Assert.AreEqual(1f, tool.Last.Distance, Eps);
        }

        // ---------- притяжение к углам ----------

        [Test]
        public void Snap_NearInnerCorner_SnapsToIt()
        {
            Project p = Rect();
            string snapped;
            Vec3 s = Measurement.SnapToCorner(p, new Vec3(0.15f, 0.04f, 0.13f), 0.1f, out snapped);
            Assert.AreEqual(0.1f, s.X, Eps);
            Assert.AreEqual(0f, s.Y, Eps);
            Assert.AreEqual(0.1f, s.Z, Eps);
            StringAssert.Contains("пол", snapped);
        }

        [Test]
        public void Snap_CeilingCorner()
        {
            Project p = Rect();
            float h = p.Rooms[0].Height;
            string snapped;
            Vec3 s = Measurement.SnapToCorner(p, new Vec3(7.85f, h - 0.03f, 5.88f), 0.1f, out snapped);
            Assert.AreEqual(7.9f, s.X, Eps);
            Assert.AreEqual(h, s.Y, Eps);
            Assert.AreEqual(5.9f, s.Z, Eps);
            StringAssert.Contains("потолок", snapped);
        }

        [Test]
        public void Snap_FarFromCorners_PointUnchanged()
        {
            Project p = Rect();
            string snapped;
            var point = new Vec3(3f, 0f, 2f);
            Vec3 s = Measurement.SnapToCorner(p, point, 0.1f, out snapped);
            Assert.IsNull(snapped);
            Assert.AreEqual(3f, s.X, Eps);
            Assert.AreEqual(2f, s.Z, Eps);
        }

        [Test]
        public void Snap_RespectsRoomElevation()
        {
            Project p = Rect();
            p.Rooms[0].Elevation = 3.3f;   // второй этаж
            string snapped;
            Vec3 s = Measurement.SnapToCorner(p, new Vec3(0.12f, 3.32f, 0.1f), 0.1f, out snapped);
            Assert.IsNotNull(snapped);
            Assert.AreEqual(3.3f, s.Y, Eps);
        }

        // ---------- контрольное измерение ----------

        [Test]
        public void Control_WallToWall_MatchesKnownInnerSize()
        {
            // Пользователь ставит точки в углах пола неточно (в пределах 5 см); результат - точная длина стены в чистоте.
            Project p = Rect();
            var tool = new MeasureTool();
            tool.SetActive(true);
            tool.AddPoint(p, new Vec3(0.13f, 0.02f, 0.07f));
            MeasureResult r = tool.AddPoint(p, new Vec3(7.86f, 0f, 0.12f));
            Assert.AreEqual(7.8f, r.Distance, Eps);
            Assert.AreEqual("7,80 м", Measurement.Format(r.Distance));
        }

        [Test]
        public void Control_FloorToCeilingDiagonal()
        {
            Project p = Rect();
            float h = p.Rooms[0].Height;
            var tool = new MeasureTool();
            tool.SetActive(true);
            tool.AddPoint(p, new Vec3(0.1f, 0f, 0.1f));
            MeasureResult r = tool.AddPoint(p, new Vec3(7.9f, h, 5.9f));
            Assert.AreEqual(Math.Sqrt(7.8 * 7.8 + 5.8 * 5.8 + h * h), r.Distance, Eps);
            Assert.AreEqual(h, r.Vertical, Eps);
        }

        [Test]
        public void Control_SnapOff_MeasuresRawPoints()
        {
            Project p = Rect();
            var tool = new MeasureTool { SnapToCorners = false };
            tool.SetActive(true);
            tool.AddPoint(p, new Vec3(0.13f, 0f, 0.1f));
            MeasureResult r = tool.AddPoint(p, new Vec3(7.86f, 0f, 0.1f));
            Assert.AreEqual(7.73f, r.Distance, Eps);
            Assert.IsNull(tool.LastSnap);
        }

        // ---------- быстрые размеры комнаты ----------

        [Test]
        public void Room_Rectangular_InnerAndAxisSizes()
        {
            Project p = Rect();
            RoomDimensions d = RoomDimensions.Compute(p, p.Rooms[0]);
            Assert.AreEqual(8f, d.AxisWidth, Eps);
            Assert.AreEqual(6f, d.AxisDepth, Eps);
            Assert.AreEqual(7.8f, d.Width, Eps);
            Assert.AreEqual(5.8f, d.Depth, Eps);
            Assert.AreEqual(7.8f * 5.8f, d.FloorArea, 0.01f);
            Assert.AreEqual(2f * (7.8f + 5.8f), d.Perimeter, 0.01f);
            Assert.AreEqual(d.FloorArea * d.Height, d.Volume, 0.01f);
            Assert.AreEqual(4, d.SideLengths.Count);
            Assert.AreEqual(7.8f, d.SideLengths[0], Eps);
            Assert.AreEqual(5.8f, d.SideLengths[1], Eps);
            StringAssert.StartsWith("7,80 × 5,80 м, высота", d.Summary());
        }

        [Test]
        public void Room_LShaped_InnerCornerCorrect()
        {
            Project p = LShaped();
            RoomDimensions d = RoomDimensions.Compute(p, p.Rooms[0]);
            // Внутренний контур: (0.1,0.1) (9.9,0.1) (9.9,4.9) (5.9,4.9) (5.9,7.9) (0.1,7.9).
            Assert.AreEqual(6, d.InnerBoundary.Count);
            Assert.AreEqual(5.9f, d.InnerBoundary[3].X, Eps);
            Assert.AreEqual(4.9f, d.InnerBoundary[3].Z, Eps);
            Assert.AreEqual(9.8f, d.Width, Eps);
            Assert.AreEqual(7.8f, d.Depth, Eps);
            Assert.AreEqual(9.8f * 7.8f - 4f * 3f, d.FloorArea, 0.01f);
            Assert.AreEqual(9.8f + 4.8f + 4f + 3f + 5.8f + 7.8f, d.Perimeter, 0.01f);
        }

        [Test]
        public void Room_ClockwiseBoundary_SameResult()
        {
            Project p = Rect();
            Room room = p.Rooms[0];
            room.Boundary.Reverse();
            RoomDimensions d = RoomDimensions.Compute(p, room);
            Assert.AreEqual(7.8f, d.Width, Eps);
            Assert.AreEqual(5.8f, d.Depth, Eps);
        }

        [Test]
        public void Room_ThickerWall_ChangesOnlyThatSide()
        {
            Project p = Rect();
            Room room = p.Rooms[0];
            // Стена вдоль Z=0 (первая сторона) толщиной 0,4 м: глубина в чистоте 6 - 0,2 - 0,1 = 5,7 м.
            Wall first = p.Walls.Find(w => w.RoomId == room.Id && w.A.Z == 0f && w.B.Z == 0f);
            first.Thickness = 0.4f;
            RoomDimensions d = RoomDimensions.Compute(p, room);
            Assert.AreEqual(7.8f, d.Width, Eps);
            Assert.AreEqual(5.7f, d.Depth, Eps);
            Assert.AreEqual(0.4f, d.SideThickness[0], Eps);
        }

        [Test]
        public void Room_WithoutWalls_InnerEqualsAxis()
        {
            var room = new Room
            {
                Id = "r",
                Height = 3f,
                Boundary = new List<PlanPoint> { new PlanPoint(0, 0), new PlanPoint(4, 0), new PlanPoint(4, 3), new PlanPoint(0, 3) }
            };
            var p = new Project();
            p.Rooms.Add(room);
            RoomDimensions d = RoomDimensions.Compute(p, room);
            Assert.AreEqual(4f, d.Width, Eps);
            Assert.AreEqual(12f, d.FloorArea, Eps);
            Assert.AreEqual(36f, d.Volume, Eps);
        }

        [Test]
        public void Room_DegenerateBoundary_ReturnsNull()
        {
            var room = new Room { Id = "r", Boundary = new List<PlanPoint> { new PlanPoint(0, 0), new PlanPoint(1, 0) } };
            Assert.IsNull(RoomDimensions.Compute(new Project(), room));
            Assert.IsNull(RoomDimensions.Compute(new Project(), null));
        }
    }
}
