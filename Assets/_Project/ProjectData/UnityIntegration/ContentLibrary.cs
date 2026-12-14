// Модели мебели и текстурные материалы из Resources (B-08, B-12). Их создаёт кнопка импорта в редакторе
// (меню XR Interior -> Контент). Если модели или материала нет, предпросмотр рисует цветной блок, как раньше.
//
// Где лежит:  Resources/furniture/<id предмета>.prefab   (PrefabKey предмета каталога)
//             Resources/materials/<id материала>.mat
// Префаб: точка привязки в центре основания, передняя сторона смотрит по +Z, размер - как в каталоге.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class ContentLibrary
    {
        private static readonly Dictionary<string, GameObject> Prefabs = new Dictionary<string, GameObject>();
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

        /// <summary>Префаб модели по PrefabKey каталога или null.</summary>
        public static GameObject GetPrefab(string prefabKey)
        {
            if (string.IsNullOrEmpty(prefabKey)) return null;
            GameObject prefab;
            if (!Prefabs.TryGetValue(prefabKey, out prefab))
            {
                prefab = Resources.Load<GameObject>(prefabKey);
                Prefabs[prefabKey] = prefab;   // запоминаем и «нет», чтобы не искать каждый кадр
            }
            return prefab;
        }

        /// <summary>Текстурный материал по id материала каталога или null.</summary>
        public static Material GetMaterial(string materialId)
        {
            if (string.IsNullOrEmpty(materialId)) return null;
            Material material;
            if (!Materials.TryGetValue(materialId, out material))
            {
                material = Resources.Load<Material>(ContentMap.MaterialPath(materialId));
                Materials[materialId] = material;
            }
            return material;
        }

        /// <summary>Забыть найденное (после импорта новых моделей и материалов).</summary>
        public static void ClearCache()
        {
            Prefabs.Clear();
            Materials.Clear();
        }

        /// <summary>
        /// Красит поверхность: текстурным материалом, если он есть (копия с повтором текстуры tiling раз),
        /// иначе условным цветом.
        /// </summary>
        public static void Apply(Renderer renderer, string materialId, Color fallback, Vector2 tiling)
        {
            Material textured = GetMaterial(materialId);
            if (textured == null)
            {
                renderer.material.color = fallback;
                return;
            }
            var instance = new Material(textured) { name = textured.name + " (копия)" };
            instance.mainTextureScale = tiling;
            renderer.material = instance;
        }
    }
}
