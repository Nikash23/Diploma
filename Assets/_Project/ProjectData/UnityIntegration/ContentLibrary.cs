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
        private static Material _base;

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
        /// Красит куб или плоскость, созданные кодом, в один цвет. Стандартный материал таких кубов работает
        /// только в редакторе: в сборке на телефоне они розовые. Поэтому берём свой материал из Resources
        /// (SurfaceBase, URP Lit): всё, что лежит в Resources, попадает в сборку.
        /// </summary>
        public static void Paint(Renderer renderer, Color color)
        {
            if (_base == null) _base = Resources.Load<Material>("SurfaceBase");
            if (_base == null) Debug.LogWarning("[B] нет материала Resources/SurfaceBase, в сборке поверхности будут розовыми.");
            else renderer.sharedMaterial = _base;
            renderer.material.color = color;   // .material делает копию, общий материал не меняется
        }

        private static readonly Dictionary<Color, Material> Colors = new Dictionary<Color, Material>();

        /// <summary>Одноцветный материал, общий для всех, кто попросил этот цвет. null - нет SurfaceBase.</summary>
        public static Material Plain(Color color)
        {
            Material m;
            if (Colors.TryGetValue(color, out m) && m != null) return m;
            if (_base == null) _base = Resources.Load<Material>("SurfaceBase");
            if (_base == null) return null;
            m = new Material(_base) { name = "Цвет", color = color };
            Colors[color] = m;
            return m;
        }

        /// <summary>
        /// Ставит модель предмета. Диван при импорте повернули спинкой вперёд (спинка должна быть со стороны -Z), поэтому
        /// он стоял лицом к стене. Исправляем здесь, чтобы не импортировать модели заново.
        /// </summary>
        public static GameObject Spawn(GameObject prefab, Transform root, string catalogId)
        {
            GameObject model = Object.Instantiate(prefab, root, false);
            if (catalogId == "sofa_3seat_01") model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
            return model;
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
                Paint(renderer, fallback);
                return;
            }
            var instance = new Material(textured) { name = textured.name + " (копия)" };
            instance.mainTextureScale = tiling;
            renderer.material = instance;
        }
    }
}
