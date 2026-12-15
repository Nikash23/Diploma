// Тесты режима «подтверждение» для пересечения с реальным объектом (FR-207, ТЗ 13.2 п. 5:
// «блокируется либо явно требует подтверждения»). Предмет не отскакивает: действие выполняется, предмет красный,
// пользователя спрашивают «Оставить здесь / Вернуть». «Вернуть» - обычная отмена.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace XrInterior.ProjectData.Tests
{
    public class RealityConfirmTests
    {
        // Реальный «стол» - квадрат 1 × 1 м с центром в (cx, cz).
        private sealed class RealTable : IRealityCollisionChecker
        {
            private readonly float _x, _z;
            public RealTable(float x, float z) { _x = x; _z = z; }

            public bool IsBlocked(float centerX, float centerY, float centerZ,
                float sizeX, float sizeY, float sizeZ, float yawDegrees, out string reason)
            {
                bool hit = Math.Abs(centerX - _x) < 0.5f + sizeX / 2f && Math.Abs(centerZ - _z) < 0.5f + sizeZ / 2f;
                reason = hit ? "реальный стол" : null;
                return hit;
            }
        }

        private string _dir;
        private ProjectService _projects;
        private CommandService _commands;
        private EditorTools _tools;
        private float _cx, _cz;

        [SetUp]
        public void SetUp()
        {
            var data = new CatalogData();
            data.Categories.Add(new CatalogCategory { Id = "seating", Name = "Сидения" });
            data.Items.Add(new CatalogItem { Id = "chair", Name = "Стул", CategoryId = "seating", PrefabKey = "furniture/chair", Size = new Vec3(0.5f, 0.9f, 0.5f) });
            _dir = Path.Combine(Path.GetTempPath(), "xri_confirm_" + Guid.NewGuid().ToString("N"));
            _projects = new ProjectService(new ProjectStorage(_dir));
            TemplateProjectBuilder.CreateFromTemplate(_projects, "Тест", new RoomSpec
            {
                Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, 6f }, { TemplateParam.Depth, 5f } }
            });
            _commands = new CommandService(_projects);
            _tools = new EditorTools(_projects, _commands, new CatalogService(data));
            float minX, maxX, minZ, maxZ;
            PlanGeometry.Bounds(_projects.Current.Rooms[0].Boundary, out minX, out maxX, out minZ, out maxZ);
            _cx = (float)Math.Round((minX + maxX) / 2f, 2);
            _cz = (float)Math.Round((minZ + maxZ) / 2f, 2);
            _projects.Current.Objects.Add(new PlacedObject { Id = "c", CatalogId = "chair", Position = new Vec3(_cx - 2f, 0f, _cz) });
            _tools.Reality = new RealTable(_cx, _cz);
            _tools.BlockOnReality = true;   // как в шлеме у A
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (IOException) { }
        }

        private PlacedObject Chair { get { return _projects.Current.Objects.Find(o => o.Id == "c"); } }

        [Test]
        public void ByDefault_MoveIntoRealObject_IsDone_AndAsksConfirmation()
        {
            Assert.IsTrue(_tools.ConfirmOnReality, "по умолчанию - подтверждение, а не запрет");
            ToolResult r = _tools.MoveTo("c", new PlanPoint(_cx, _cz));
            Assert.IsTrue(r.Success, "предмет не отскакивает");
            Assert.IsTrue(r.NeedsConfirmation);
            StringAssert.Contains("реальный стол", r.Warning);
            Assert.AreEqual(_cx, Chair.Position.X, 0.01);
        }

        [Test]
        public void Confirmation_Return_IsUndo()
        {
            _tools.MoveTo("c", new PlanPoint(_cx, _cz));
            _commands.Undo();   // кнопка «Вернуть»
            Assert.AreEqual(_cx - 2f, Chair.Position.X, 0.01, "предмет вернулся на прежнее место");
        }

        [Test]
        public void FreeSpot_NoConfirmation()
        {
            ToolResult r = _tools.MoveTo("c", new PlanPoint(_cx - 1.5f, _cz + 1.5f));
            Assert.IsTrue(r.Success);
            Assert.IsFalse(r.NeedsConfirmation);
        }

        [Test]
        public void Rotate_And_Duplicate_AlsoAsk()
        {
            _tools.MoveTo("c", new PlanPoint(_cx, _cz));
            ToolResult rot = _tools.RotateBy("c", 15f);
            Assert.IsTrue(rot.Success);
            Assert.IsTrue(rot.NeedsConfirmation);
        }

        [Test]
        public void StrictMode_StillRefuses()
        {
            _tools.ConfirmOnReality = false;
            ToolResult r = _tools.MoveTo("c", new PlanPoint(_cx, _cz));
            Assert.IsFalse(r.Success);
            Assert.AreEqual(_cx - 2f, Chair.Position.X, 0.01);
        }

        [Test]
        public void AddFromCatalog_PrefersFreeSpot_WithoutQuestion()
        {
            ToolResult r = _tools.AddFromCatalog("chair", new PlanPoint(_cx, _cz));
            Assert.IsTrue(r.Success, r.Message);
            Assert.IsFalse(r.NeedsConfirmation, "рядом есть место вне реального стола - ставим туда");
        }

        [Test]
        public void GroupMove_IntoRealObject_AsksConfirmation()
        {
            _projects.Current.Objects.Add(new PlacedObject { Id = "c2", CatalogId = "chair", Position = new Vec3(_cx - 2f, 0f, _cz + 1f) });
            Assert.IsTrue(_tools.Group(new[] { "c", "c2" }).Success);
            ToolResult r = _tools.MoveTo("c", new PlanPoint(_cx, _cz));
            Assert.IsTrue(r.Success, r.Message);
            Assert.IsTrue(r.NeedsConfirmation);
        }
    }
}
