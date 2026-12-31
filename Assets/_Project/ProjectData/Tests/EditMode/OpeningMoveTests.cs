using NUnit.Framework;

namespace XrInterior.ProjectData.Tests
{
    /// <summary>Перенос окон и дверей вдоль стены лучом.</summary>
    public class OpeningMoveTests
    {
        private static Project Make(out Opening door, out Opening window)
        {
            var p = new Project();
            p.Walls.Add(new Wall { Id = "w", A = new PlanPoint(0f, 0f), B = new PlanPoint(5f, 0f), Height = 2.7f, Thickness = 0.2f });
            door = new Opening { Id = "d", WallId = "w", Type = OpeningType.Door, Offset = 0.5f, Width = 0.9f, Height = 2.1f };
            window = new Opening { Id = "o", WallId = "w", Type = OpeningType.Window, Offset = 3f, Width = 1.2f, Height = 1.2f, SillHeight = 0.9f };
            p.Openings.Add(door);
            p.Openings.Add(window);
            return p;
        }

        [Test]
        public void MovesToFreePlaceOnGrid()
        {
            Opening door, window;
            Project p = Make(out door, out window);
            float offset, sill;
            Assert.IsTrue(OpeningMove.Fit(p, "d", 1.23f, 0f, 0.05f, out offset, out sill));
            Assert.AreEqual(1.25f, offset, 0.001f);
        }

        [Test]
        public void StopsAtWallEdges()
        {
            Opening door, window;
            Project p = Make(out door, out window);
            float offset, sill;
            Assert.IsTrue(OpeningMove.Fit(p, "d", -2f, 0f, 0.05f, out offset, out sill));
            Assert.AreEqual(0f, offset, 0.001f);
            Assert.IsTrue(OpeningMove.Fit(p, "o", 9f, 0.9f, 0.05f, out offset, out sill));
            Assert.AreEqual(3.8f, offset, 0.001f);
        }

        [Test]
        public void DoesNotOverlapNeighbour()
        {
            Opening door, window;
            Project p = Make(out door, out window);
            float offset, sill;
            Assert.IsTrue(OpeningMove.Fit(p, "d", 2.5f, 0f, 0.05f, out offset, out sill));
            Assert.AreEqual(2.1f, offset, 0.001f, "вплотную к окну");
            Assert.IsNull(WallRules.CheckOpening(5f, 2.7f, WallRules.OpeningsOf(p, "w", "d"), offset, 0.9f, 2.1f, 0f));
        }

        [Test]
        public void WindowMovesUpDoorDoesNot()
        {
            Opening door, window;
            Project p = Make(out door, out window);
            float offset, sill;
            Assert.IsTrue(OpeningMove.Fit(p, "o", 3f, 1.2f, 0.05f, out offset, out sill));
            Assert.AreEqual(1.2f, sill, 0.001f);
            Assert.IsTrue(OpeningMove.Fit(p, "o", 3f, 5f, 0.05f, out offset, out sill));
            Assert.AreEqual(1.5f, sill, 0.001f, "не выше стены");
            Assert.IsTrue(OpeningMove.Fit(p, "d", 0.5f, 1f, 0.05f, out offset, out sill));
            Assert.AreEqual(0f, sill, 0.001f, "дверь стоит на полу");
        }

        [Test]
        public void KeepsPlaceWhenNothingFits()
        {
            Opening door, window;
            Project p = Make(out door, out window);
            door.Width = 6f;
            float offset, sill;
            Assert.IsFalse(OpeningMove.Fit(p, "d", 1f, 0f, 0.05f, out offset, out sill));
            Assert.AreEqual(0.5f, offset, 0.001f);
        }
    }
}
