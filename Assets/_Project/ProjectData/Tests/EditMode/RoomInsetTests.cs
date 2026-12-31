// Рамка выбора пола и потолка: она должна идти между стенами, а не внутри них.

using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace XrInterior.ProjectData.Tests
{
    public class RoomInsetTests
    {
        [TestCase(RoomTemplate.Rectangular)]
        [TestCase(RoomTemplate.LShaped)]
        [TestCase(RoomTemplate.Corridor)]
        public void FrameStaysBetweenWalls(RoomTemplate template)
        {
            GeneratedRoom made = RoomGenerator.Generate(new RoomSpec { Name = "Комната", Template = template });
            var project = new Project();
            project.Rooms.Add(made.Room);
            project.Walls.AddRange(made.Walls);

            List<PlanPoint> frame = RoomDimensions.Inset(project, made.Room, 0.03f);

            Assert.AreEqual(made.Room.Boundary.Count, frame.Count);
            foreach (PlanPoint point in frame)
            {
                Assert.IsTrue(PlanGeometry.Contains(made.Room.Boundary, point.X, point.Z));
                float along;
                float free = made.Walls.Min(w => PlanGeometry.DistanceToSegment(point, w.A, w.B, out along) - w.Thickness / 2f);
                Assert.Greater(free, 0.025f);
            }
        }
    }
}
