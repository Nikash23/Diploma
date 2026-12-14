// Тесты соответствия моделей и текстур C каталогу (B-08, B-12).

using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace XrInterior.ProjectData.Tests
{
    public class ContentMapTests
    {
        private static CatalogService Load()
        {
            return CatalogService.FromFile(
                Path.Combine(Application.dataPath, "_Project/ProjectData/Samples/catalog_sample.json"));
        }

        [Test]
        public void EveryModel_HasCatalogItem_WithMatchingPrefabKey()
        {
            CatalogService catalog = Load();
            foreach (ModelPart part in ContentMap.FurnitureSet01)
            {
                CatalogItem item = catalog.GetItem(part.CatalogId);
                Assert.IsNotNull(item, part.CatalogId);
                Assert.AreEqual(ContentMap.PrefabPath(part.CatalogId), item.PrefabKey, part.CatalogId);
                Assert.IsNotEmpty(part.Nodes, part.CatalogId);
                Assert.AreEqual(0f, part.YawDegrees % 90f, 0.001, "поворот кратен 90°: " + part.CatalogId);
            }
        }

        [Test]
        public void EveryCatalogItem_UsesFurnitureFolder()
        {
            foreach (CatalogItem item in Load().Search())
                Assert.AreEqual(ContentMap.PrefabPath(item.Id), item.PrefabKey, item.Id);
        }

        [Test]
        public void TextureSets_MapToCatalogMaterials()
        {
            CatalogService catalog = Load();
            foreach (string kind in new[] { "Metal", "Plastic", "Wall", "Wood" })
                for (int n = 1; n <= 4; n++)
                {
                    string id = ContentMap.MaterialIdForTextureSet(kind + "_0" + n + ".zip");
                    Assert.IsNotNull(id, kind + n);
                    Assert.IsNotNull(catalog.GetMaterial(id), id);
                }
            Assert.AreEqual("mat_tex_wall_02", ContentMap.MaterialIdForTextureSet("Wall_02"));
        }

        [Test]
        public void TextureSets_UnknownNames_AreNull()
        {
            Assert.IsNull(ContentMap.MaterialIdForTextureSet("Fabric_01"));
            Assert.IsNull(ContentMap.MaterialIdForTextureSet("Metal"));
            Assert.IsNull(ContentMap.MaterialIdForTextureSet("Metal_x"));
            Assert.IsNull(ContentMap.MaterialIdForTextureSet(null));
        }

        [Test]
        public void WallTextures_AreForWalls_WoodForFloor()
        {
            CatalogService catalog = Load();
            Assert.AreEqual(MaterialSurface.Wall, catalog.GetMaterial("mat_tex_wall_01").Surfaces);
            Assert.IsTrue((catalog.GetMaterial("mat_tex_wood_01").Surfaces & MaterialSurface.Floor) != MaterialSurface.None);
        }
    }
}
