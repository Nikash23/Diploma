// Простой вид мебели, у которой ещё нет модели: стеллаж с полками, шкаф с дверцами, парта, растение, доска и т. д.
// Раньше такие предметы были цветными коробками. Появится модель (prefab в Resources/furniture) - будет показана она.
//
// Каждый предмет - одна сетка, поэтому даже класс с двумя десятками парт шлем рисует легко.
// Точка привязки - как у моделей: пол - центр основания, стена - центр задней стороны. Передняя сторона смотрит по +Z.

using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class ItemLook
    {
        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();

        private static readonly Color Oak = new Color(0.72f, 0.56f, 0.39f), Metal = new Color(0.33f, 0.34f, 0.37f), White = new Color(0.93f, 0.93f, 0.91f);

        /// <summary>Рисует предмет. null - простого вида для него нет. main - выбранный материал, null - обычные цвета.</summary>
        public static GameObject Draw(Transform root, CatalogItem item, Vector3 scale, string materialId)
        {
            Color a, b, c;
            bool sameWood;   // вторая часть из того же материала, что и первая (дверцы шкафа)
            if (item == null || !Colors(item.Id, out a, out b, out c, out sameWood)) return null;
            Vector3 size = Vector3.Scale(new Vector3(item.Size.X, item.Size.Y, item.Size.Z), scale);
            string key = item.Id + size.ToString("F3");
            Mesh mesh;
            if (!Meshes.TryGetValue(key, out mesh) || mesh == null)
            {
                var shape = new MeshShape();
                Build(shape, item.Id, size);
                mesh = shape.ToMesh(item.Name, Vector3.zero);
                Meshes[key] = mesh;
            }
            Material first = ContentLibrary.Plain(a), second = ContentLibrary.Plain(b);
            if (materialId != null)
            {
                Color chosen = ProjectPreview.MaterialColor(materialId);
                first = ContentLibrary.GetMaterial(materialId) ?? ContentLibrary.Plain(chosen);
                if (sameWood) second = ContentLibrary.Plain(Color.Lerp(chosen, Color.white, 0.12f));
            }
            var go = new GameObject("Модель");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { first, second, ContentLibrary.Plain(c) };
            return go;
        }

        /// <summary>Есть ли для предмета простой вид.</summary>
        public static bool Has(string id)
        {
            Color a, b, c;
            bool same;
            return Colors(id, out a, out b, out c, out same);
        }

        private static bool Colors(string id, out Color a, out Color b, out Color c, out bool sameWood)
        {
            a = Oak; b = Color.Lerp(Oak, Color.white, 0.12f); c = Metal;
            sameWood = false;
            switch (id)
            {
                case "bookcase_01": b = Oak * 0.72f; c = new Color(0.27f, 0.38f, 0.52f); break;
                case "shelf_wall_01": c = new Color(0.55f, 0.30f, 0.24f); break;
                case "wardrobe_01":
                case "cabinet_low_01": sameWood = true; break;
                case "table_lecture_01":
                case "table_coffee_01": b = Metal; break;
                case "armchair_01": a = new Color(0.42f, 0.48f, 0.56f); b = new Color(0.50f, 0.56f, 0.64f); c = new Color(0.30f, 0.21f, 0.14f); break;
                case "plant_floor_01": a = new Color(0.86f, 0.84f, 0.80f); b = new Color(0.24f, 0.46f, 0.25f); c = new Color(0.36f, 0.60f, 0.33f); break;
                case "rug_01": a = new Color(0.70f, 0.66f, 0.60f); b = new Color(0.40f, 0.42f, 0.47f); break;
                case "board_wall_01": a = Metal; b = new Color(0.97f, 0.97f, 0.97f); break;
                case "picture_wall_01": a = new Color(0.16f, 0.15f, 0.15f); b = White; c = new Color(0.33f, 0.50f, 0.60f); break;
                case "bed_double_01":
                case "bed_single_01": b = new Color(0.93f, 0.92f, 0.89f); c = id == "bed_double_01" ? new Color(0.42f, 0.50f, 0.58f) : new Color(0.84f, 0.62f, 0.38f); break;
                case "nightstand_01":
                case "dresser_01": sameWood = true; break;
                case "toy_box_01": b = new Color(0.36f, 0.62f, 0.68f); c = new Color(0.90f, 0.66f, 0.32f); break;
                case "bench_01": b = new Color(0.47f, 0.50f, 0.54f); break;
                case "table_meeting_01": b = Metal; break;
                case "kitchen_base_01": a = new Color(0.90f, 0.89f, 0.86f); b = new Color(0.32f, 0.31f, 0.30f); break;
                case "kitchen_sink_01": a = new Color(0.90f, 0.89f, 0.86f); b = new Color(0.32f, 0.31f, 0.30f); c = new Color(0.66f, 0.68f, 0.70f); break;
                case "kitchen_wall_01": a = new Color(0.90f, 0.89f, 0.86f); b = new Color(0.95f, 0.94f, 0.92f); break;
                case "kitchen_stove_01": a = new Color(0.80f, 0.81f, 0.82f); b = new Color(0.10f, 0.10f, 0.11f); c = new Color(0.45f, 0.46f, 0.48f); break;
                case "fridge_01": a = new Color(0.82f, 0.84f, 0.86f); b = new Color(0.90f, 0.91f, 0.92f); break;
                case "toilet_01":
                case "bathtub_01": a = new Color(0.95f, 0.95f, 0.95f); b = new Color(0.86f, 0.88f, 0.90f); c = new Color(0.66f, 0.68f, 0.70f); break;
                case "washbasin_01": b = new Color(0.96f, 0.96f, 0.96f); c = new Color(0.66f, 0.68f, 0.70f); break;
                case "shower_01": a = new Color(0.94f, 0.94f, 0.94f); b = new Color(0.62f, 0.64f, 0.66f); c = new Color(0.70f, 0.80f, 0.84f); break;
                case "washer_01": a = new Color(0.93f, 0.93f, 0.94f); b = new Color(0.22f, 0.24f, 0.27f); c = new Color(0.62f, 0.64f, 0.66f); break;
                case "mirror_wall_01": a = Metal; b = new Color(0.72f, 0.81f, 0.86f); break;
                case "tv_wall_01": a = new Color(0.12f, 0.12f, 0.13f); b = new Color(0.16f, 0.21f, 0.28f); break;
                case "coat_rack_wall_01": break;
                default: return false;
            }
            a.a = b.a = c.a = 1f;
            return true;
        }

        private static void Build(MeshShape s, string id, Vector3 size)
        {
            float x = size.x / 2f, y = size.y, z = size.z / 2f;
            switch (id)
            {
                default: BuildHome(s, id, size); break;
                case "bookcase_01": Shelves(s, size); break;
                case "wardrobe_01": Cabinet(s, size, 2, true); break;
                case "cabinet_low_01": Cabinet(s, size, 2, false); break;
                case "table_lecture_01": Table(s, size, 0.03f, 0.035f); s.Box(1, new Vector3(-x + 0.05f, y - 0.32f, z - 0.05f), new Vector3(x - 0.05f, y - 0.03f, z - 0.03f)); break;
                case "table_coffee_01": Table(s, size, 0.04f, 0.045f); break;
                case "armchair_01":
                {
                    float arm = Mathf.Min(0.14f, size.x * 0.18f), seat = y * 0.48f, back = size.z * 0.24f;
                    s.Box(0, new Vector3(-x, 0.1f, -z), new Vector3(x, seat - 0.1f, z));
                    s.Box(0, new Vector3(-x, 0.1f, -z), new Vector3(-x + arm, y * 0.68f, z));
                    s.Box(0, new Vector3(x - arm, 0.1f, -z), new Vector3(x, y * 0.68f, z));
                    s.Box(0, new Vector3(-x, 0.1f, -z), new Vector3(x, y, -z + back));
                    s.Box(1, new Vector3(-x + arm + 0.01f, seat - 0.1f, -z + back), new Vector3(x - arm - 0.01f, seat, z + 0.0f));
                    s.Box(1, new Vector3(-x + arm + 0.01f, seat, -z + back), new Vector3(x - arm - 0.01f, y - 0.08f, -z + back + 0.1f));
                    Legs(s, 2, x - 0.05f, z - 0.05f, 0.1f, 0.04f);
                    break;
                }
                case "plant_floor_01":
                {
                    float pot = Mathf.Min(x, z) * 0.66f, rim = y * 0.28f;
                    Tube(s, 0, Vector3.zero, pot * 0.72f, pot, 0f, rim);
                    Tube(s, 2, Vector3.zero, 0.02f, 0.02f, rim, y * 0.6f);
                    // Крона: несколько перекрывающихся шаров двух оттенков.
                    Leaf(s, 1, 0f, y * 0.62f, 0f, x * 0.78f, y * 0.17f);
                    Leaf(s, 2, x * 0.35f, y * 0.52f, z * 0.3f, x * 0.5f, y * 0.11f);
                    Leaf(s, 1, -x * 0.4f, y * 0.50f, -z * 0.25f, x * 0.5f, y * 0.11f);
                    Leaf(s, 2, -x * 0.3f, y * 0.78f, z * 0.32f, x * 0.5f, y * 0.11f);
                    Leaf(s, 1, x * 0.3f, y * 0.80f, -z * 0.3f, x * 0.5f, y * 0.11f);
                    Leaf(s, 2, 0f, y * 0.9f, 0f, x * 0.45f, y * 0.1f);
                    break;
                }
                case "rug_01":
                    s.Box(1, new Vector3(-x, 0f, -z), new Vector3(x, y * 0.6f, z));
                    s.Box(0, new Vector3(-x + 0.1f, 0f, -z + 0.1f), new Vector3(x - 0.1f, y, z - 0.1f));
                    break;
                case "shelf_wall_01":
                    s.Box(0, new Vector3(-x, -y / 2f, 0f), new Vector3(x, -y / 2f + 0.03f, size.z));
                    Books(s, -x + 0.06f, x * 0.4f, -y / 2f + 0.03f, y - 0.06f, 0.02f, size.z * 0.75f);
                    break;
                case "board_wall_01":
                    s.Box(0, new Vector3(-x, -y / 2f, 0f), new Vector3(x, y / 2f, size.z * 0.6f));
                    s.Box(1, new Vector3(-x + 0.03f, -y / 2f + 0.03f, 0f), new Vector3(x - 0.03f, y / 2f - 0.03f, size.z * 0.7f));
                    s.Box(0, new Vector3(-x * 0.5f, -y / 2f - 0.02f, 0f), new Vector3(x * 0.5f, -y / 2f, size.z * 2f));
                    break;
                case "picture_wall_01":
                    s.Box(0, new Vector3(-x, -y / 2f, 0f), new Vector3(x, y / 2f, size.z * 0.7f));
                    s.Box(1, new Vector3(-x + 0.03f, -y / 2f + 0.03f, 0f), new Vector3(x - 0.03f, y / 2f - 0.03f, size.z * 0.8f));
                    s.Box(2, new Vector3(-x * 0.62f, -y * 0.28f, 0f), new Vector3(x * 0.1f, y * 0.28f, size.z * 0.9f));
                    s.Box(0, new Vector3(x * 0.2f, -y * 0.28f, 0f), new Vector3(x * 0.62f, y * 0.05f, size.z * 0.9f));
                    break;
            }
        }

        private static void BuildHome(MeshShape s, string id, Vector3 size)
        {
            float x = size.x / 2f, y = size.y, z = size.z / 2f;
            switch (id)
            {
                case "bed_double_01":
                case "bed_single_01":
                {
                    float top = 0.5f / 0.95f * y, board = 0.06f;
                    if (id == "bed_single_01") top = 0.48f / 0.85f * y;
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, y, -z + board));                                     // изголовье
                    s.Box(0, new Vector3(-x, 0.1f, -z + board), new Vector3(x, top - 0.2f, z));
                    Legs(s, 0, x - 0.06f, z - 0.06f, 0.1f, 0.07f);
                    s.Box(1, new Vector3(-x + 0.03f, top - 0.2f, -z + board), new Vector3(x - 0.03f, top, z - 0.03f));   // матрас
                    s.Box(2, new Vector3(-x - 0.0f, top - 0.14f, -z + size.z * 0.36f), new Vector3(x, top + 0.035f, z - 0.01f));   // одеяло
                    int pillows = id == "bed_double_01" ? 2 : 1;
                    float w = (size.x - 0.16f) / pillows;
                    for (int i = 0; i < pillows; i++)
                        Ball(s, 1, new Vector3(-x + 0.08f + w * (i + 0.5f), top + 0.04f, -z + 0.32f), new Vector3(w * 0.46f, 0.085f, 0.2f));
                    break;
                }
                case "nightstand_01": Drawers(s, size, 2, 1); break;
                case "dresser_01": Drawers(s, size, 3, 2); break;
                case "toy_box_01":
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, y - 0.04f, z));
                    s.Box(1, new Vector3(-x - 0.0f, y - 0.04f, -z), new Vector3(x, y, z));
                    for (int i = 0; i < 3; i++) s.Box(i == 1 ? 2 : 1, new Vector3(-x + 0.08f + i * 0.24f, y * 0.3f, z), new Vector3(-x + 0.24f + i * 0.24f, y * 0.65f, z + 0.01f));
                    break;
                case "bench_01":
                    Table(s, new Vector3(size.x, y - 0.06f, size.z), 0.05f, 0.05f, 0);
                    s.Box(1, new Vector3(-x + 0.02f, y - 0.06f, -z + 0.02f), new Vector3(x - 0.02f, y, z - 0.02f));
                    break;
                case "table_meeting_01":
                    s.Box(0, new Vector3(-x, y - 0.04f, -z), new Vector3(x, y, z));
                    foreach (float k in new[] { -0.62f, 0.62f })
                    {
                        s.Box(1, new Vector3(k * x - 0.05f, 0.03f, -z * 0.5f), new Vector3(k * x + 0.05f, y - 0.04f, z * 0.5f));
                        s.Box(1, new Vector3(k * x - 0.1f, 0f, -z * 0.7f), new Vector3(k * x + 0.1f, 0.03f, z * 0.7f));
                    }
                    break;
                case "kitchen_base_01":
                case "kitchen_sink_01":
                    s.Box(1, new Vector3(-x, 0f, -z), new Vector3(x, 0.08f, z - 0.06f));
                    s.Box(0, new Vector3(-x, 0.08f, -z), new Vector3(x, y - 0.04f, z - 0.04f));
                    s.Box(0, new Vector3(-x + 0.004f, 0.09f, z - 0.04f), new Vector3(x - 0.004f, y - 0.05f, z - 0.02f));
                    s.Box(2, new Vector3(-x * 0.5f, y - 0.12f, z - 0.02f), new Vector3(x * 0.5f, y - 0.10f, z));
                    s.Box(1, new Vector3(-x, y - 0.04f, -z), new Vector3(x, y, z));
                    if (id == "kitchen_base_01") break;
                    s.Box(2, new Vector3(-x * 0.72f, y - 0.03f, -z * 0.45f), new Vector3(x * 0.72f, y + 0.006f, z * 0.72f));
                    s.Box(1, new Vector3(-x * 0.6f, y - 0.03f, -z * 0.33f), new Vector3(x * 0.6f, y + 0.008f, z * 0.6f));
                    Tube(s, 2, new Vector3(0f, 0f, -z * 0.65f), 0.016f, 0.016f, y, y + 0.28f);
                    s.Box(2, new Vector3(-0.014f, y + 0.26f, -z * 0.65f), new Vector3(0.014f, y + 0.285f, z * 0.05f));
                    break;
                case "kitchen_stove_01":
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, y - 0.015f, z - 0.02f));
                    s.Box(1, new Vector3(-x, y - 0.015f, -z), new Vector3(x, y, z));
                    s.Box(1, new Vector3(-x + 0.06f, 0.2f, z - 0.02f), new Vector3(x - 0.06f, y - 0.24f, z - 0.005f));
                    s.Box(2, new Vector3(-x + 0.06f, y - 0.2f, z - 0.02f), new Vector3(x - 0.06f, y - 0.18f, z));
                    for (int i = 0; i < 4; i++)
                    {
                        Tube(s, 2, new Vector3((i % 2 == 0 ? -1f : 1f) * x * 0.48f, 0f, (i < 2 ? -1f : 1f) * z * 0.45f), 0.085f, 0.08f, y, y + 0.006f);
                        Tube(s, 1, new Vector3((i % 2 == 0 ? -1f : 1f) * x * 0.48f, 0f, (i < 2 ? -1f : 1f) * z * 0.45f), 0.06f, 0.06f, y, y + 0.008f);
                    }
                    for (int i = 0; i < 4; i++) s.Box(1, new Vector3(-x * 0.7f + i * x * 0.42f, y - 0.1f, z - 0.02f), new Vector3(-x * 0.7f + i * x * 0.42f + 0.035f, y - 0.065f, z));
                    break;
                case "fridge_01":
                    s.Box(0, new Vector3(-x, 0.03f, -z), new Vector3(x, y, z - 0.05f));
                    s.Box(1, new Vector3(-x, 0.05f, z - 0.045f), new Vector3(x, y * 0.36f, z));
                    s.Box(1, new Vector3(-x, y * 0.365f, z - 0.045f), new Vector3(x, y, z));
                    s.Box(2, new Vector3(-x + 0.03f, y * 0.20f, z), new Vector3(-x + 0.05f, y * 0.34f, z + 0.025f));
                    s.Box(2, new Vector3(-x + 0.03f, y * 0.39f, z), new Vector3(-x + 0.05f, y * 0.62f, z + 0.025f));
                    break;
                case "kitchen_wall_01":
                    s.Box(0, new Vector3(-x, -y / 2f, 0f), new Vector3(x, y / 2f, size.z - 0.02f));
                    s.Box(1, new Vector3(-x + 0.004f, -y / 2f + 0.004f, size.z - 0.02f), new Vector3(x - 0.004f, y / 2f - 0.004f, size.z));
                    s.Box(2, new Vector3(-x * 0.5f, -y / 2f + 0.03f, size.z), new Vector3(x * 0.5f, -y / 2f + 0.045f, size.z + 0.015f));
                    break;
                case "toilet_01":
                    s.Box(0, new Vector3(-x, y * 0.5f, -z), new Vector3(x, y, -z + 0.18f));
                    s.Box(0, new Vector3(-x * 0.55f, 0f, -z), new Vector3(x * 0.55f, y * 0.5f, 0f));
                    s.Box(1, new Vector3(-0.04f, y, -z + 0.06f), new Vector3(0.04f, y + 0.008f, -z + 0.12f));
                    Oval(s, 0, new Vector3(0f, 0f, 0.06f), new Vector2(x * 0.62f, z * 0.62f), new Vector2(x * 0.95f, z * 0.8f), 0f, y * 0.46f);
                    Oval(s, 1, new Vector3(0f, 0f, 0.06f), new Vector2(x * 0.97f, z * 0.82f), new Vector2(x * 0.97f, z * 0.82f), y * 0.46f, y * 0.52f);
                    break;
                case "washbasin_01":
                    s.Box(0, new Vector3(-x + 0.03f, 0.12f, -z), new Vector3(x - 0.03f, y - 0.14f, z - 0.05f));
                    s.Box(1, new Vector3(-x, y - 0.14f, -z), new Vector3(x, y, z));
                    Oval(s, 2, new Vector3(0f, 0f, 0.05f), new Vector2(x * 0.66f, z * 0.58f), new Vector2(x * 0.66f, z * 0.58f), y - 0.02f, y + 0.004f);
                    Tube(s, 2, new Vector3(0f, 0f, -z + 0.07f), 0.016f, 0.016f, y, y + 0.15f);
                    s.Box(2, new Vector3(-0.014f, y + 0.13f, -z + 0.07f), new Vector3(0.014f, y + 0.15f, -z + 0.2f));
                    break;
                case "bathtub_01":
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, y - 0.1f, z));
                    s.Box(0, new Vector3(-x, y - 0.1f, -z), new Vector3(x, y, -z + 0.08f));
                    s.Box(0, new Vector3(-x, y - 0.1f, z - 0.08f), new Vector3(x, y, z));
                    s.Box(0, new Vector3(-x, y - 0.1f, -z + 0.08f), new Vector3(-x + 0.1f, y, z - 0.08f));
                    s.Box(0, new Vector3(x - 0.1f, y - 0.1f, -z + 0.08f), new Vector3(x, y, z - 0.08f));
                    s.Box(1, new Vector3(-x + 0.1f, y - 0.1f, -z + 0.08f), new Vector3(x - 0.1f, y - 0.07f, z - 0.08f));
                    Tube(s, 2, new Vector3(-x + 0.05f, 0f, 0f), 0.018f, 0.018f, y, y + 0.16f);
                    s.Box(2, new Vector3(-x + 0.05f, y + 0.14f, -0.015f), new Vector3(-x + 0.24f, y + 0.165f, 0.015f));
                    break;
                case "shower_01":
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, 0.12f, z));
                    foreach (float a in new[] { -1f, 1f })
                        foreach (float b in new[] { -1f, 1f })
                            s.Box(1, new Vector3(a * (x - 0.015f) - 0.015f, 0.12f, b * (z - 0.015f) - 0.015f), new Vector3(a * (x - 0.015f) + 0.015f, y, b * (z - 0.015f) + 0.015f));
                    s.Box(1, new Vector3(-x, y - 0.04f, z - 0.03f), new Vector3(x, y, z));
                    s.Box(1, new Vector3(-x, y - 0.04f, -z), new Vector3(-x + 0.03f, y, z));
                    s.Box(1, new Vector3(x - 0.03f, y - 0.04f, -z), new Vector3(x, y, z));
                    s.Box(2, new Vector3(-x + 0.03f, 0.12f, -z), new Vector3(x - 0.03f, y - 0.04f, -z + 0.015f));
                    s.Box(1, new Vector3(-0.012f, 1f, -z + 0.03f), new Vector3(0.012f, y - 0.12f, -z + 0.055f));
                    Tube(s, 1, new Vector3(0f, 0f, -z + 0.16f), 0.1f, 0.1f, y - 0.14f, y - 0.12f);
                    break;
                case "washer_01":
                {
                    s.Box(0, new Vector3(-x, 0f, -z), new Vector3(x, y, z - 0.02f));
                    s.Box(2, new Vector3(-x + 0.02f, y - 0.13f, z - 0.02f), new Vector3(x - 0.02f, y - 0.03f, z - 0.008f));
                    Disc(s, 2, new Vector3(0f, y * 0.44f, z - 0.02f), 0.21f, 0.012f);
                    Disc(s, 1, new Vector3(0f, y * 0.44f, z - 0.02f), 0.165f, 0.02f);
                    break;
                }
                case "mirror_wall_01":
                case "tv_wall_01":
                    s.Box(0, new Vector3(-x, -y / 2f, 0f), new Vector3(x, y / 2f, size.z * 0.9f));
                    s.Box(1, new Vector3(-x + 0.018f, -y / 2f + 0.018f, 0f), new Vector3(x - 0.018f, y / 2f - 0.018f, size.z));
                    break;
                case "coat_rack_wall_01":
                    s.Box(0, new Vector3(-x, -0.05f, 0f), new Vector3(x, 0.07f, 0.02f));
                    for (int i = 0; i < 5; i++)
                    {
                        float at = -x + size.x * (i + 0.5f) / 5f;
                        s.Box(2, new Vector3(at - 0.01f, -0.02f, 0.02f), new Vector3(at + 0.01f, 0f, size.z * 0.8f));
                        s.Box(2, new Vector3(at - 0.01f, -0.02f, size.z * 0.65f), new Vector3(at + 0.01f, 0.04f, size.z * 0.8f));
                    }
                    break;
            }
        }

        // Комод: rows рядов ящиков по columns в ряду.
        private static void Drawers(MeshShape s, Vector3 size, int rows, int columns)
        {
            float x = size.x / 2f, y = size.y, z = size.z / 2f, foot = 0.08f, face = z - 0.018f;
            Legs(s, 0, x - 0.04f, z - 0.05f, foot, 0.04f);
            s.Box(0, new Vector3(-x, foot, -z), new Vector3(x, y, face));
            float h = (y - foot - 0.03f) / rows, w = size.x / columns;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    float a = -x + w * c, b = foot + 0.01f + h * r;
                    s.Box(1, new Vector3(a + 0.012f, b + 0.006f, face), new Vector3(a + w - 0.012f, b + h - 0.006f, z));
                    s.Box(2, new Vector3(a + w / 2f - 0.05f, b + h * 0.55f, z), new Vector3(a + w / 2f + 0.05f, b + h * 0.55f + 0.014f, z + 0.018f));
                }
        }

        // ---------- круглые детали ----------

        private const int Round = 14;

        private static void Tube(MeshShape s, int material, Vector3 at, float low, float high, float y0, float y1)
        {
            Oval(s, material, at, new Vector2(low, low), new Vector2(high, high), y0, y1);
        }

        // Стоячий цилиндр или конус с крышкой: low и high - полуоси внизу и вверху.
        private static void Oval(MeshShape s, int material, Vector3 at, Vector2 low, Vector2 high, float y0, float y1)
        {
            var v = new List<float>();
            var n = new List<float>();
            var t = new List<int>();
            for (int i = 0; i <= Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round, c = Mathf.Cos(a), d = Mathf.Sin(a);
                Point(v, n, new Vector3(c * low.x, y0, d * low.y), new Vector3(c, 0f, d));
                Point(v, n, new Vector3(c * high.x, y1, d * high.y), new Vector3(c, 0f, d));
                if (i == Round) break;
                int k = i * 2;
                t.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
            }
            int lid = v.Count / 3;
            Point(v, n, new Vector3(0f, y1, 0f), Vector3.up);
            for (int i = 0; i <= Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round;
                Point(v, n, new Vector3(Mathf.Cos(a) * high.x, y1, Mathf.Sin(a) * high.y), Vector3.up);
                if (i < Round) t.AddRange(new[] { lid, lid + i + 2, lid + i + 1 });
            }
            s.Add(material, v.ToArray(), n.ToArray(), t.ToArray(), p => p + at, p => p, false);
        }

        private static void Ball(MeshShape s, int material, Vector3 at, Vector3 radius)
        {
            const int rows = 7, columns = 10;
            var v = new List<float>();
            var n = new List<float>();
            var t = new List<int>();
            for (int r = 0; r <= rows; r++)
                for (int c = 0; c <= columns; c++)
                {
                    float up = Mathf.PI * r / rows, a = 2f * Mathf.PI * c / columns;
                    var d = new Vector3(Mathf.Sin(up) * Mathf.Cos(a), Mathf.Cos(up), Mathf.Sin(up) * Mathf.Sin(a));
                    Point(v, n, Vector3.Scale(d, radius), new Vector3(d.x / radius.x, d.y / radius.y, d.z / radius.z).normalized);
                    if (r == rows || c == columns) continue;
                    int k = r * (columns + 1) + c, below = k + columns + 1;
                    t.AddRange(new[] { k, k + 1, below + 1, k, below + 1, below });
                }
            s.Add(material, v.ToArray(), n.ToArray(), t.ToArray(), p => p + at, p => p, false);
        }

        // Круг на передней стороне: дверца стиральной машины.
        private static void Disc(MeshShape s, int material, Vector3 at, float radius, float thick)
        {
            var v = new List<float>();
            var n = new List<float>();
            var t = new List<int>();
            Point(v, n, new Vector3(0f, 0f, thick), Vector3.forward);
            for (int i = 0; i <= Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round;
                Point(v, n, new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, thick), Vector3.forward);
                if (i < Round) t.AddRange(new[] { 0, i + 1, i + 2 });
            }
            s.Add(material, v.ToArray(), n.ToArray(), t.ToArray(), p => p + at, p => p, false);
        }

        private static void Point(List<float> v, List<float> n, Vector3 at, Vector3 normal)
        {
            v.Add(at.x); v.Add(at.y); v.Add(at.z);
            n.Add(normal.x); n.Add(normal.y); n.Add(normal.z);
        }

        private static void Shelves(MeshShape s, Vector3 size)
        {
            float x = size.x / 2f, y = size.y, z = size.z / 2f, t = 0.025f;
            s.Box(0, new Vector3(-x, 0f, -z), new Vector3(-x + t, y, z));
            s.Box(0, new Vector3(x - t, 0f, -z), new Vector3(x, y, z));
            s.Box(1, new Vector3(-x + t, 0f, -z), new Vector3(x - t, y, -z + 0.015f));
            int rows = Mathf.Max(2, Mathf.RoundToInt(y / 0.38f));
            for (int i = 0; i <= rows; i++)
            {
                float at = i == rows ? y - t : 0.06f + (y - 0.06f) * i / rows;
                s.Box(0, new Vector3(-x + t, at, -z + 0.015f), new Vector3(x - t, at + t, z));
                if (i == rows) break;
                float high = (y - 0.06f) / rows - t;
                // Книги не на всех полках и не во всю ширину, иначе получится стена.
                float from = i % 2 == 0 ? -x + 0.05f : -x * 0.1f, to = i % 2 == 0 ? x * 0.35f : x - 0.05f;
                if (i % 3 != 2) Books(s, from, to, at + t, high * 0.82f, -z + 0.03f, z * 0.5f);
            }
        }

        private static void Books(MeshShape s, float from, float to, float bottom, float height, float back, float front)
        {
            int i = 0;
            for (float x = from; x < to - 0.03f; i++)
            {
                float w = 0.03f + 0.012f * (i * 7 % 3), h = height * (0.78f + 0.11f * (i * 5 % 3));
                s.Box(i % 4 == 3 ? 1 : 2, new Vector3(x, bottom, back), new Vector3(Mathf.Min(to, x + w - 0.004f), bottom + h, front));
                x += w;
            }
        }

        private static void Cabinet(MeshShape s, Vector3 size, int doors, bool tall)
        {
            float x = size.x / 2f, y = size.y, z = size.z / 2f, foot = 0.06f, face = z - 0.02f;
            s.Box(2, new Vector3(-x + 0.03f, 0f, -z + 0.03f), new Vector3(x - 0.03f, foot, face - 0.03f));
            s.Box(0, new Vector3(-x, foot, -z), new Vector3(x, y, face));
            float w = size.x / doors;
            for (int i = 0; i < doors; i++)
            {
                float a = -x + w * i;
                s.Box(1, new Vector3(a + 0.006f, foot + 0.01f, face), new Vector3(a + w - 0.006f, y - 0.02f, z));
                float handle = i == 0 ? a + w - 0.05f : a + 0.03f, middle = tall ? y * 0.5f : y * 0.72f, half = tall ? 0.12f : 0.05f;
                s.Box(2, new Vector3(handle, middle - half, z), new Vector3(handle + 0.018f, middle + half, z + 0.02f));
            }
        }

        private static void Table(MeshShape s, Vector3 size, float top, float leg, int legs = 1)
        {
            float x = size.x / 2f, z = size.z / 2f;
            s.Box(0, new Vector3(-x, size.y - top, -z), new Vector3(x, size.y, z));
            Legs(s, legs, x - leg, z - leg, size.y - top, leg);
        }

        private static void Legs(MeshShape s, int material, float x, float z, float height, float width)
        {
            float w = width / 2f;
            for (int i = -1; i <= 1; i += 2)
                for (int k = -1; k <= 1; k += 2)
                    s.Box(material, new Vector3(i * x - w, 0f, k * z - w), new Vector3(i * x + w, height, k * z + w));
        }

        private static void Leaf(MeshShape s, int material, float x, float y, float z, float half, float halfHeight)
        {
            Ball(s, material, new Vector3(x, y, z), new Vector3(half * 1.05f, halfHeight * 1.15f, half * 1.05f));
        }
    }
}
