// Тесты вариантов планировки (B-04, FR-004): три различающихся варианта создаются и переключаются,
// отмена и повтор не рассинхронизируют проект, варианты переживают сохранение и загрузку.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using XrInterior.ProjectData;

namespace XrInterior.ProjectData.Tests
{
    public class VariantTests
    {
        private string _dir;

        [SetUp]
        public void SetUp() { _dir = Path.Combine(Path.GetTempPath(), "xri_var_" + Guid.NewGuid().ToString("N")); }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private ProjectService NewProjects() { return new ProjectService(new ProjectStorage(_dir)); }

        private static PlacedObject Obj(string id, float x)
        {
            return new PlacedObject { Id = id, CatalogId = "chair_01", Position = new Vec3(x, 0, 1) };
        }

        private static string Snap(Project p)
        {
            JObject o = JObject.Parse(ProjectSerializer.ToJson(p));
            o.Remove("updatedAt");
            return o.ToString();
        }

        private static string Ids(Project p)
        {
            return string.Join(",", p.Objects.Select(o => o.Id).OrderBy(x => x));
        }

        private static float X(Project p, string id)
        {
            return p.Objects.Find(o => o.Id == id).Position.X;
        }

        // Проект с тремя вариантами:
        //  V1: a (x=1), b (x=2)
        //  V2: копия V1, a сдвинут на x=5
        //  V3: пустой, в нём только c
        private static void BuildThree(ProjectService projects, CommandService cmds, out string v1, out string v2, out string v3)
        {
            projects.Create("T", ProjectSource.Template);
            cmds.Execute(new AddObjectCommand(Obj("a", 1)));
            cmds.Execute(new AddObjectCommand(Obj("b", 2)));
            v1 = projects.Current.ActiveVariantId;

            var c2 = new CreateVariantCommand(true);
            cmds.Execute(c2);
            v2 = c2.VariantId;
            cmds.Execute(new SetObjectTransformCommand("a", new Vec3(5, 0, 1), Vec3.Zero, Vec3.One));

            var c3 = new CreateVariantCommand(false);
            cmds.Execute(c3);
            v3 = c3.VariantId;
            cmds.Execute(new AddObjectCommand(Obj("c", 3)));
        }

        [Test]
        public void ThreeVariants_AreCreated_AndSwitchKeepsEachLayout()
        {
            var projects = NewProjects();
            var cmds = new CommandService(projects);
            string v1, v2, v3;
            BuildThree(projects, cmds, out v1, out v2, out v3);
            Project p = projects.Current;

            Assert.AreEqual(3, p.Variants.Count);
            Assert.AreEqual(v3, p.ActiveVariantId);
            Assert.AreEqual("c", Ids(p));

            cmds.Execute(new SwitchVariantCommand(v1));
            Assert.AreEqual("a,b", Ids(p));
            Assert.AreEqual(1f, X(p, "a"), 1e-4f);

            cmds.Execute(new SwitchVariantCommand(v2));
            Assert.AreEqual("a,b", Ids(p));
            Assert.AreEqual(5f, X(p, "a"), 1e-4f);

            cmds.Execute(new SwitchVariantCommand(v3));
            Assert.AreEqual("c", Ids(p));

            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("\n", ProjectValidator.Validate(p)));
            Assert.AreEqual(new[] { "Вариант 1", "Вариант 2", "Вариант 3" }, p.Variants.Select(v => v.Name).ToArray());
        }

        [Test]
        public void VariantCommands_UndoRedo_WithoutDesync()
        {
            var projects = NewProjects();
            projects.Create("T", ProjectSource.Template);
            var cmds = new CommandService(projects);
            Project p = projects.Current;
            var snaps = new List<string> { Snap(p) };
            void Do(ICommand c) { cmds.Execute(c); snaps.Add(Snap(p)); }

            string v1 = p.ActiveVariantId;
            Do(new AddObjectCommand(Obj("a", 1)));
            Do(new AddObjectCommand(Obj("b", 2)));
            var c2 = new CreateVariantCommand(true);
            Do(c2);
            Do(new SetObjectTransformCommand("b", new Vec3(4, 0, 4), new Vec3(0, 90, 0), Vec3.One));
            Do(new HideObjectInVariantCommand("a"));
            var c3 = new CreateVariantCommand(false);
            Do(c3);
            Do(new AddObjectCommand(Obj("c", 3)));
            Do(new SwitchVariantCommand(v1));
            Do(new RenameVariantCommand(v1, "Базовый"));
            Do(new SwitchVariantCommand(c2.VariantId));
            Do(new DeleteVariantCommand(c3.VariantId));
            Do(new SwitchVariantCommand(v1));

            int n = snaps.Count - 1;
            for (int k = n; k >= 1; k--)
            {
                cmds.Undo();
                Assert.AreEqual(snaps[k - 1], Snap(p), "после отмены шага " + k);
            }
            for (int k = 1; k <= n; k++)
            {
                cmds.Redo();
                Assert.AreEqual(snaps[k], Snap(p), "после повтора шага " + k);
            }
        }

        [Test]
        public void Variants_SurviveSaveAndLoad()
        {
            var projects = NewProjects();
            var cmds = new CommandService(projects);
            string v1, v2, v3;
            BuildThree(projects, cmds, out v1, out v2, out v3);
            projects.Save();
            string id = projects.Current.Id;

            var reopened = NewProjects();
            var cmds2 = new CommandService(reopened);
            Project p = reopened.Load(id);

            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("\n", ProjectValidator.Validate(p)));
            Assert.AreEqual(3, p.Variants.Count);
            Assert.AreEqual(v3, p.ActiveVariantId);
            Assert.AreEqual("c", Ids(p));
            Assert.AreEqual(2, p.InactiveObjects.Count);

            cmds2.Execute(new SwitchVariantCommand(v2));
            Assert.AreEqual("a,b", Ids(p));
            Assert.AreEqual(5f, X(p, "a"), 1e-4f);
        }

        [Test]
        public void DeleteVariant_RemovesObjectsLeftInNoVariant_UndoReturnsThem()
        {
            var projects = NewProjects();
            var cmds = new CommandService(projects);
            string v1, v2, v3;
            BuildThree(projects, cmds, out v1, out v2, out v3);
            Project p = projects.Current;
            p.MaterialOverrides.Add(new MaterialOverride { TargetId = "c", Slot = "surface", MaterialId = "mat_fabric_grey_01" });
            string before = Snap(p);

            cmds.Execute(new DeleteVariantCommand(v3));   // открыт V3: откроется соседний (V2)

            Assert.AreEqual(2, p.Variants.Count);
            Assert.AreEqual(v2, p.ActiveVariantId);
            Assert.AreEqual("a,b", Ids(p));
            Assert.IsFalse(p.InactiveObjects.Any(o => o.Id == "c"), "предмет c был только в V3");
            Assert.IsFalse(p.MaterialOverrides.Any(m => m.TargetId == "c"));
            Assert.IsEmpty(ProjectValidator.Validate(p), string.Join("\n", ProjectValidator.Validate(p)));

            cmds.Undo();
            Assert.AreEqual(before, Snap(p));
        }

        [Test]
        public void Delete_ObjectSharedWithOtherVariant_HidesOnlyHere()
        {
            var projects = NewProjects();
            var cmds = new CommandService(projects);
            string v1, v2, v3;
            BuildThree(projects, cmds, out v1, out v2, out v3);
            Project p = projects.Current;

            cmds.Execute(new SwitchVariantCommand(v2));
            Assert.IsTrue(VariantRules.IsPresentInOtherVariant(p, "b"));   // b есть и в V1
            Assert.IsFalse(VariantRules.IsPresentInOtherVariant(p, "zzz"));

            cmds.Execute(new HideObjectInVariantCommand("b"));
            Assert.AreEqual("a", Ids(p));

            cmds.Execute(new SwitchVariantCommand(v1));
            Assert.AreEqual("a,b", Ids(p), "в V1 предмет b остался");
        }

        [Test]
        public void InvalidOperations_Throw_AndDoNotChangeProject()
        {
            var projects = NewProjects();
            projects.Create("T", ProjectSource.Template);
            var cmds = new CommandService(projects);
            Project p = projects.Current;
            string before = Snap(p);

            Assert.Throws<InvalidOperationException>(() => cmds.Execute(new DeleteVariantCommand(p.ActiveVariantId)));
            Assert.Throws<InvalidOperationException>(() => cmds.Execute(new SwitchVariantCommand(p.ActiveVariantId)));
            Assert.Throws<InvalidOperationException>(() => cmds.Execute(new SwitchVariantCommand("variant_nope")));
            Assert.AreEqual(before, Snap(p));
            Assert.IsFalse(cmds.CanUndo);
        }

        [Test]
        public void OldProjectWithoutVariants_FirstNewVariant_KeepsCurrentLayoutAsVariant1()
        {
            var projects = NewProjects();
            projects.Create("T", ProjectSource.Template);
            var cmds = new CommandService(projects);
            Project p = projects.Current;
            p.Variants.Clear();
            p.ActiveVariantId = null;
            cmds.Execute(new AddObjectCommand(Obj("a", 1)));

            var create = new CreateVariantCommand(false);
            cmds.Execute(create);

            Assert.AreEqual(2, p.Variants.Count);
            Assert.AreEqual("Вариант 1", p.Variants[0].Name);
            Assert.AreEqual("Вариант 2", p.Variants[1].Name);
            Assert.AreEqual(0, p.Objects.Count);

            cmds.Execute(new SwitchVariantCommand(p.Variants[0].Id));
            Assert.AreEqual("a", Ids(p));
        }

        [Test]
        public void ProjectWithoutHiddenObjects_DoesNotWriteInactiveObjectsField()
        {
            var projects = NewProjects();
            projects.Create("T", ProjectSource.Template);
            JObject o = JObject.Parse(ProjectSerializer.ToJson(projects.Current));
            Assert.IsNull(o["inactiveObjects"]);
        }
    }
}
