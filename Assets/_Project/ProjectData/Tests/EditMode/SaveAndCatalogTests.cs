// Тесты автосохранения (IsDirty) и каталога в Resources (замечание A: в шлеме нет Application.dataPath).

using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class SaveAndCatalogTests
    {
        private string _dir;

        [SetUp]
        public void SetUp() { _dir = Path.Combine(Path.GetTempPath(), "xri_dirty_" + Guid.NewGuid().ToString("N")); }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
            catch (IOException) { }
        }

        [Test]
        public void IsDirty_AfterChange_ClearedBySave()
        {
            var projects = new ProjectService(new ProjectStorage(_dir));
            Assert.IsFalse(projects.IsDirty, "нет проекта - нечего сохранять");
            projects.Create("Проект", ProjectSource.Template);
            Assert.IsFalse(projects.IsDirty, "новый проект сразу сохранён");

            var commands = new CommandService(projects);
            commands.Execute(new AddObjectCommand(new PlacedObject { Id = "o1", CatalogId = "chair_wood_01" }));
            Assert.IsFalse(projects.IsDirty, "по умолчанию каждое изменение сохраняется сразу (FR-003)");

            projects.AutoSaveOnChange = false;   // режим «копить изменения»: тогда их сохраняет предпросмотр по таймеру
            commands.Execute(new AddObjectCommand(new PlacedObject { Id = "o2", CatalogId = "chair_wood_01" }));
            Assert.IsTrue(projects.IsDirty);
            projects.SaveIfDirty();
            Assert.IsFalse(projects.IsDirty);

            var reopened = new ProjectService(new ProjectStorage(_dir));
            reopened.Load(projects.Current.Id);
            Assert.AreEqual(2, reopened.Current.Objects.Count, "изменения пережили перезапуск");
        }

        [Test]
        public void Catalog_LivesInResources_AndLoads()
        {
            string path = Path.Combine(Application.dataPath, "_Project/ProjectData/Resources/" + ContentMap.CatalogResource + ".json");
            Assert.IsTrue(File.Exists(path), "каталог должен лежать в Resources, иначе в шлеме его не будет");
            CatalogService catalog = CatalogService.FromJson(File.ReadAllText(path));
            Assert.AreEqual(22, catalog.Search().Count);
            Assert.IsFalse(File.Exists(Path.Combine(Application.dataPath, "_Project/ProjectData/Samples/catalog_sample.json")),
                "старая копия каталога удалена, чтобы не было двух разных каталогов");
        }
    }
}
