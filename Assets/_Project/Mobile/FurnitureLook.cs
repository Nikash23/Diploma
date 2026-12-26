// Чтобы мебель на телефоне не выглядела белым макетом:
//  - цвета по названиям материалов из модели (цвета и текстуры при экспорте FBX потерялись, остался один серый);
//  - мягкая тень под каждым предметом: без неё кажется, что он висит в воздухе, и размер не читается.
// Если в проекте у предмета выбран материал, цвета отсюда не используются.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XrInterior.Mobile
{
    public static class FurnitureLook
    {
        private struct Look
        {
            public string Name; public Color Color; public float Smoothness;
            public Look(string name, float grey, float smoothness) { Name = name; Color = new Color(grey, grey, grey * 1.03f); Smoothness = smoothness; }
        }

        // Начало названия материала в модели. Хотите другой цвет - меняйте здесь.
        private static readonly Look[] Looks =
        {
            new Look("monitor_screen_mat", 0.025f, 0.85f),   // экран монитора
            new Look("monitor_main_mat", 0.16f, 0.45f),      // корпус и ножка монитора
            new Look("hm_eames_mat", 0.12f, 0.40f),          // офисное кресло
            new Look("Material.017", 0.10f, 0.50f)           // корпус телевизора
        };

        private static readonly Dictionary<Material, Material> Cache = new Dictionary<Material, Material>();
        private static Mesh _shadowMesh;
        private static Material _shadowMaterial;

        public static void Apply(GameObject model, Transform root)
        {
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
            {
                Material[] all = r.sharedMaterials;
                for (int i = 0; i < all.Length; i++) all[i] = Find(all[i]);
                r.sharedMaterials = all;
                // Экран телевизора в модели утоплен почти вровень с корпусом (0,2 мм), и издалека они мерцают.
                if (r.name == "monitor") r.transform.position += root.forward * 0.005f;
            }
        }

        private static Material Find(Material source)
        {
            if (source == null) return null;
            Material result;
            if (Cache.TryGetValue(source, out result) && result != null) return result;
            result = source;
            foreach (Look look in Looks)
            {
                if (!source.name.StartsWith(look.Name)) continue;
                result = new Material(source) { color = look.Color };
                result.SetFloat("_Smoothness", look.Smoothness);
                break;
            }
            Cache[source] = result;
            return result;
        }

        public static void AddContactShadow(Transform root, Vector3 size)
        {
            if (_shadowMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default");   // встроенный, всегда в сборке; берёт прозрачность из цвета вершин
                if (shader == null) return;
                _shadowMaterial = new Material(shader) { name = "Мягкая тень" };
            }
            if (_shadowMesh == null) _shadowMesh = BuildShadowMesh();
            var go = new GameObject("Тень");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0f, 0.01f, 0f);
            go.transform.localScale = new Vector3(size.x + 0.3f, 1f, size.z + 0.3f);
            go.AddComponent<MeshFilter>().sharedMesh = _shadowMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _shadowMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        // Квадрат 1 x 1 м, тёмный в середине и прозрачный к краям.
        private static Mesh BuildShadowMesh()
        {
            const int n = 12;
            var vertices = new Vector3[(n + 1) * (n + 1)];
            var colors = new Color[vertices.Length];
            var triangles = new int[n * n * 6];
            for (int z = 0, i = 0, t = 0; z <= n; z++)
                for (int x = 0; x <= n; x++, i++)
                {
                    float u = (float)x / n, v = (float)z / n;
                    vertices[i] = new Vector3(u - 0.5f, 0f, v - 0.5f);
                    colors[i] = new Color(0f, 0f, 0f, 0.5f * Edge(u) * Edge(v));
                    if (x == n || z == n) continue;
                    triangles[t++] = i; triangles[t++] = i + n + 1; triangles[t++] = i + 1;
                    triangles[t++] = i + 1; triangles[t++] = i + n + 1; triangles[t++] = i + n + 2;
                }
            var mesh = new Mesh { name = "Мягкая тень", vertices = vertices, colors = colors, uv = new Vector2[vertices.Length], triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float Edge(float u) { return Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) / 0.35f); }
    }
}
