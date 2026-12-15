// Тесты B-05: обмен проектом между устройствами (FR-005, FR-302) и отпечаток проекта.
// «Два устройства» - два ProjectService с разными папками хранилища и общей папкой обмена.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace XrInterior.ProjectData.Tests
{
    public class ExchangeTests
    {
        private string _root;
        private string _exchange;
        private ProjectService _quest;
        private ProjectService _phone;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "xri_exchange_" + Guid.NewGuid().ToString("N"));
            _exchange = Path.Combine(_root, "exchange");
            _quest = new ProjectService(new ProjectStorage(Path.Combine(_root, "quest")));
            _phone = new ProjectService(new ProjectStorage(Path.Combine(_root, "phone")));
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
            catch (IOException) { }
        }

        // Проект на «Quest»: комната по шаблону, три предмета, группа, скрытый слой, второй вариант.
        private Project MakeQuestProject()
        {
            var spec = new RoomSpec
            {
                Name = "Комната",
                Template = RoomTemplate.Rectangular,
                Params = new Dictionary<string, float> { { TemplateParam.Width, 6f }, { TemplateParam.Depth, 5f } }
            };
            TemplateProjectBuilder.CreateFromTemplate(_quest, "Квартира №5: гостиная", spec);
            Project p = _quest.Current;
            var commands = new CommandService(_quest);
            commands.Execute(new AddObjectCommand(new PlacedObject { Id = "sofa", CatalogId = "sofa", Position = new Vec3(2f, 0f, 2f) }));
            commands.Execute(new AddObjectCommand(new PlacedObject { Id = "chair1", CatalogId = "chair", Position = new Vec3(3f, 0f, 2f), Rotation = new Vec3(0f, 45f, 0f) }));
            commands.Execute(new AddObjectCommand(new PlacedObject { Id = "chair2", CatalogId = "chair", Position = new Vec3(3.5f, 0f, 2f) }));
            commands.Execute(new GroupObjectsCommand(new[] { "chair1", "chair2" }));
            commands.Execute(new SetLayerStateCommand(LayerIds.Lighting, false, false));
            commands.Execute(new CreateVariantCommand(true));
            _quest.Save();
            return p;
        }

        // ---------- обмен ----------

        [Test]
        public void FileName_IsReadableAndSafe()
        {
            var p = new Project { Id = "project_abc", Name = "Квартира №5: гостиная/кухня" };
            string name = ProjectExchange.FileNameFor(p);
            Assert.AreEqual("Квартира_5_гостиная_кухня_project_abc.json", name);
            foreach (char c in Path.GetInvalidFileNameChars()) Assert.IsFalse(name.IndexOf(c) >= 0, "недопустимый знак " + (int)c);

            Assert.AreEqual("project_project_x.json", ProjectExchange.FileNameFor(new Project { Id = "project_x", Name = "///" }));
        }

        [Test]
        public void QuestToPhone_SameObjectsAndFingerprint()
        {
            Project quest = MakeQuestProject();
            string path = _quest.ExportToFolder(quest.Id, _exchange);
            Assert.IsTrue(File.Exists(path));

            ImportResult r = _phone.Import(path, ImportMode.UpdateIfNewer);
            Assert.AreEqual(ImportOutcome.Created, r.Outcome);
            Project phone = _phone.Current;

            Assert.AreEqual(quest.Id, phone.Id, "id сохраняется: оба устройства знают, что это один проект");
            Assert.AreEqual(quest.UpdatedAt, phone.UpdatedAt, "время изменения из файла");
            Assert.AreEqual(ProjectFingerprint.Compute(quest), ProjectFingerprint.Compute(phone));
            Assert.IsEmpty(ProjectFingerprint.Compare(quest, phone));

            // Группа, слои и варианты пережили перенос.
            Assert.AreEqual(2, GroupRules.Members(phone, "chair1").Count);
            Assert.IsFalse(LayerRules.IsVisible(phone, LayerIds.Lighting));
            Assert.AreEqual(2, phone.Variants.Count);
        }

        [Test]
        public void EditOnPhone_ThenBackToQuest_UpdatesQuest()
        {
            Project quest = MakeQuestProject();
            _phone.Import(_quest.ExportToFolder(quest.Id, _exchange), ImportMode.UpdateIfNewer);

            // На телефоне сдвинули стул (FR-308) и сохранили.
            var phoneCommands = new CommandService(_phone);
            PlacedObject chair = _phone.Current.Objects.Find(o => o.Id == "sofa");
            phoneCommands.Execute(new SetObjectTransformCommand("sofa", new Vec3(2.5f, 0f, 2f), chair.Rotation, chair.Scale));
            _phone.Current.UpdatedAt = quest.UpdatedAt.AddMinutes(1);   // время телефона позже
            _phone.Save();

            ImportResult back = _quest.Import(_phone.ExportToFolder(_phone.Current.Id, _exchange), ImportMode.UpdateIfNewer);
            Assert.AreEqual(ImportOutcome.Updated, back.Outcome, back.Message);
            Assert.AreEqual(2.5f, _quest.Current.Objects.Find(o => o.Id == "sofa").Position.X, 0.0001);
            Assert.AreEqual(1, _quest.ListProjects().Count, "копии не появилось");
            Assert.AreEqual(ProjectFingerprint.Compute(_phone.Current), ProjectFingerprint.Compute(_quest.Current));
        }

        [Test]
        public void UpdateIfNewer_SameOrOlderFile_IsSkipped()
        {
            Project quest = MakeQuestProject();
            string path = _quest.ExportToFolder(quest.Id, _exchange);

            ImportResult same = _quest.Import(path, ImportMode.UpdateIfNewer);
            Assert.AreEqual(ImportOutcome.Skipped, same.Outcome);
            StringAssert.Contains("эта версия", same.Message);

            // Проект на Quest изменили после экспорта: старый файл его не затирает.
            _quest.Current.Objects[0].Position = new Vec3(1f, 0f, 1f);
            _quest.MarkChanged();
            ImportResult older = _quest.Import(path, ImportMode.UpdateIfNewer);
            Assert.AreEqual(ImportOutcome.Skipped, older.Outcome);
            StringAssert.Contains("более новая", older.Message);
            Assert.AreEqual(1f, _quest.Current.Objects[0].Position.X, 0.0001);
        }

        [Test]
        public void Replace_OverwritesEvenNewerLocalCopy()
        {
            Project quest = MakeQuestProject();
            string path = _quest.ExportToFolder(quest.Id, _exchange);
            _quest.Current.Objects.Clear();
            _quest.MarkChanged();

            ImportResult r = _quest.Import(path, ImportMode.Replace);
            Assert.AreEqual(ImportOutcome.Updated, r.Outcome);
            Assert.AreEqual(3, _quest.Current.Objects.Count);
            Assert.AreEqual(1, _quest.ListProjects().Count);
        }

        [Test]
        public void KeepBoth_CreatesCopyWithNewId()
        {
            Project quest = MakeQuestProject();
            string path = _quest.ExportToFolder(quest.Id, _exchange);

            ImportResult r = _quest.Import(path, ImportMode.KeepBoth);
            Assert.AreEqual(ImportOutcome.Copied, r.Outcome);
            Assert.AreNotEqual(quest.Id, r.Project.Id);
            StringAssert.Contains("(копия)", r.Project.Name);
            Assert.AreEqual(2, _quest.ListProjects().Count);
        }

        [Test]
        public void ListFolder_ReadsHeaders_NewestFirst_BrokenFilesLast()
        {
            Project quest = MakeQuestProject();
            _quest.ExportToFolder(quest.Id, _exchange);
            var old = new Project { Id = "project_old", Name = "Старый",
                UpdatedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
            ProjectExchange.WriteToFolder(old, _exchange);
            File.WriteAllText(Path.Combine(_exchange, "broken.json"), "{ это не json");
            File.WriteAllText(Path.Combine(_exchange, "other.json"), "{\"hello\": 1}");
            File.WriteAllText(Path.Combine(_exchange, "x.json.tmp"), "{}");

            List<ExchangeFileInfo> files = ProjectExchange.ListFolder(_exchange);
            Assert.AreEqual(4, files.Count, "служебный .tmp пропущен");
            Assert.AreEqual(quest.Id, files[0].ProjectId, "новый сверху");
            Assert.AreEqual("Старый", files[1].Name);
            Assert.IsFalse(files[2].IsReadable);
            Assert.IsFalse(files[3].IsReadable);
            StringAssert.Contains("Квартира", files[0].Describe());
        }

        [Test]
        public void ListFolder_MissingFolder_IsEmpty()
        {
            Assert.IsEmpty(ProjectExchange.ListFolder(Path.Combine(_root, "нет такой папки")));
        }

        [Test]
        public void NewerSchemaFile_IsRefused_NothingChanges()
        {
            string path = Path.Combine(_root, "future.json");
            Directory.CreateDirectory(_root);
            File.WriteAllText(path, "{\"version\": 99, \"id\": \"project_future\", \"name\": \"Будущее\"}");

            Assert.IsFalse(ProjectExchange.ReadHeader(path).IsReadable);
            Assert.Throws<UnsupportedProjectVersionException>(() => _phone.Import(path, ImportMode.UpdateIfNewer));
            Assert.AreEqual(0, _phone.ListProjects().Count);
            Assert.IsFalse(_phone.HasProject);
        }

        [Test]
        public void BrokenJson_IsRefused()
        {
            Assert.Throws<ProjectFormatException>(() => _phone.ImportJson("{ не json", ImportMode.KeepBoth));
            Assert.AreEqual(0, _phone.ListProjects().Count);
        }

        [Test]
        public void ImportJson_FromText_WorksLikeFile()
        {
            Project quest = MakeQuestProject();
            ImportResult r = _phone.ImportJson(ProjectSerializer.ToJson(quest), ImportMode.UpdateIfNewer);
            Assert.AreEqual(ImportOutcome.Created, r.Outcome);
            Assert.IsEmpty(ProjectFingerprint.Compare(quest, _phone.Current));
        }

        [Test]
        public void ControlProject_OpensIdenticallyOnTwoDevices()
        {
            string sample = Path.Combine(UnityEngine.Application.dataPath, "_Project/ProjectData/Samples/control_project.json");
            ImportResult a = _quest.Import(sample, ImportMode.UpdateIfNewer);
            ImportResult b = _phone.Import(sample, ImportMode.UpdateIfNewer);
            Assert.AreEqual(ProjectFingerprint.Compute(a.Project), ProjectFingerprint.Compute(b.Project));
            Assert.IsEmpty(ProjectFingerprint.Compare(a.Project, b.Project));
        }

        // ---------- отпечаток ----------

        [Test]
        public void Fingerprint_Format_AndStable()
        {
            Project p = MakeQuestProject();
            string f = ProjectFingerprint.Compute(p);
            Assert.AreEqual(9, f.Length);
            Assert.AreEqual('-', f[4]);
            Assert.AreEqual(f, ProjectFingerprint.Compute(ProjectSerializer.Clone(p)), "копия через JSON - тот же отпечаток");
        }

        [Test]
        public void Fingerprint_IgnoresOrderTimeAndTinyNoise()
        {
            Project p = MakeQuestProject();
            string before = ProjectFingerprint.Compute(p);

            Project q = ProjectSerializer.Clone(p);
            q.Objects.Reverse();
            q.Walls.Reverse();
            q.UpdatedAt = q.UpdatedAt.AddDays(3);
            q.Objects[0].Position = new Vec3(q.Objects[0].Position.X + 0.0001f, q.Objects[0].Position.Y, q.Objects[0].Position.Z);
            Assert.AreEqual(before, ProjectFingerprint.Compute(q));
        }

        [Test]
        public void Fingerprint_ChangesWhenObjectMoves_CompareExplains()
        {
            Project p = MakeQuestProject();
            Project q = ProjectSerializer.Clone(p);
            PlacedObject sofa = q.Objects.Find(o => o.Id == "sofa");
            sofa.Position = new Vec3(sofa.Position.X + 0.05f, sofa.Position.Y, sofa.Position.Z);
            q.Objects.Find(o => o.Id == "chair2").Rotation = new Vec3(0f, 90f, 0f);
            q.Objects.RemoveAll(o => o.Id == "chair1");

            Assert.AreNotEqual(ProjectFingerprint.Compute(p), ProjectFingerprint.Compute(q));
            List<string> diff = ProjectFingerprint.Compare(p, q);
            Assert.AreEqual(3, diff.Count, string.Join(" / ", diff));
            StringAssert.Contains("сдвинут на 0,05 м", diff[0]);
            StringAssert.Contains("только в первой", diff[1]);
            StringAssert.Contains("повёрнут на 90", diff[2]);
        }

        [Test]
        public void Fingerprint_SeesLayerAndMaterialChanges()
        {
            Project p = MakeQuestProject();
            Project q = ProjectSerializer.Clone(p);
            q.Layers.Clear();
            q.MaterialOverrides.Add(new MaterialOverride { TargetId = q.Rooms[0].Id, Slot = MaterialSlots.Floor, MaterialId = "oak" });
            Assert.AreNotEqual(ProjectFingerprint.Compute(p), ProjectFingerprint.Compute(q));
            List<string> diff = ProjectFingerprint.Compare(p, q);
            Assert.Contains("Материалы различаются.", diff);
            Assert.Contains("Слои скрыты или заблокированы по-разному.", diff);
        }
    }
}
