// Импорт моделей и текстур от C в каталог (B-08, B-12). Работает только в редакторе Unity.
// Меню: XR Interior -> Контент.
//
// 1. «Префабы мебели из FBX…» - выбрать файл FBX. Он копируется в Assets/_Project/Content/Models, из него по таблице
//    ContentMap.FurnitureSet01 собираются отдельные префабы: Assets/_Project/Content/Resources/furniture/<id>.prefab.
//    У каждого префаба точка привязки в центре основания, передняя сторона по +Z.
//
// 2. «Материалы из папки с архивами…» - выбрать папку, где лежат Metal_01.zip, Wood_02.zip и т. п. (или такие же
//    распакованные папки). Из каждого набора берутся только нужные карты, уменьшаются до 1024 (иначе репозиторий
//    вырастет на сотни мегабайт), собираются в материал URP Lit:
//    Assets/_Project/Content/Resources/materials/mat_tex_<вид>_<номер>.mat; текстуры - в Content/Textures/<набор>.
//
// 3. «Проверить» - пишет в Console, у каких предметов и материалов каталога уже есть модель или текстура.
//
// Повторный импорт заменяет файлы, ссылки на них (GUID) сохраняются.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.ContentImport
{
    public static class ContentImporter
    {
        private const string ContentRoot = "Assets/_Project/Content";
        private const string ModelsFolder = ContentRoot + "/Models";
        private const string TexturesFolder = ContentRoot + "/Textures";
        private const string ResourcesFolder = ContentRoot + "/Resources";
        private const string FurnitureSetAsset = ModelsFolder + "/furniture_set_01.fbx";

        /// <summary>Размер текстур в проекте. 2048 разрешено ТЗ, но 1024 вчетверо легче для Quest и репозитория.</summary>
        private const int TextureSize = 1024;

        private static string CatalogPath
        {
            get { return Path.Combine(Application.dataPath, "_Project/ProjectData/Samples/catalog_sample.json"); }
        }

        // =====================================================================
        // Модели
        // =====================================================================

        [MenuItem("XR Interior/Контент/Префабы мебели из FBX…")]
        public static void ImportFurniture()
        {
            string source = EditorUtility.OpenFilePanel("Файл FBX с мебелью от C", "", "fbx");
            if (string.IsNullOrEmpty(source)) return;

            EnsureFolder(ModelsFolder);
            EnsureFolder(ResourcesFolder + "/" + ContentMap.FurnitureFolder);
            File.Copy(source, ToFullPath(FurnitureSetAsset), true);
            AssetDatabase.ImportAsset(FurnitureSetAsset, ImportAssetOptions.ForceUpdate);

            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(FurnitureSetAsset);
            if (asset == null)
            {
                Debug.LogError("Не удалось загрузить модель " + FurnitureSetAsset + ".");
                return;
            }

            CatalogService catalog = TryLoadCatalog();
            GameObject scene = UnityEngine.Object.Instantiate(asset);
            int made = 0;
            var report = new List<string>();
            try
            {
                foreach (ModelPart part in ContentMap.FurnitureSet01)
                {
                    string line = BuildPrefab(scene.transform, part, catalog);
                    report.Add(line);
                    if (!line.StartsWith("НЕТ")) made++;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(scene);
            }

            AssetDatabase.SaveAssets();
            ContentLibrary.ClearCache();
            Debug.Log("Префабы мебели: готово " + made + " из " + ContentMap.FurnitureSet01.Length + ".\n" + string.Join("\n", report));
            EditorUtility.DisplayDialog("Префабы мебели",
                "Готово префабов: " + made + " из " + ContentMap.FurnitureSet01.Length + ".\nПодробности - в Console.", "OK");
        }

        // Собирает один префаб. Возвращает строку отчёта.
        private static string BuildPrefab(Transform scene, ModelPart part, CatalogService catalog)
        {
            var root = new GameObject(part.CatalogId);
            try
            {
                var holder = new GameObject("Модель");
                holder.transform.SetParent(root.transform, false);

                var missing = new List<string>();
                foreach (string node in part.Nodes)
                {
                    Transform t = FindDeep(scene, node);
                    if (t == null) { missing.Add(node); continue; }
                    GameObject copy = UnityEngine.Object.Instantiate(t.gameObject, t.parent, true);
                    copy.name = t.name;
                    copy.transform.SetParent(holder.transform, true);   // мировое положение, поворот и масштаб сохраняются
                }
                if (holder.transform.childCount == 0)
                    return "НЕТ " + part.CatalogId + ": в FBX не найдены объекты " + string.Join(", ", part.Nodes) + ".";

                // Поворот: передняя сторона по +Z. Потом точку привязки - в центр основания.
                holder.transform.rotation = Quaternion.Euler(0f, part.YawDegrees, 0f) * holder.transform.rotation;
                Bounds b;
                if (!TryBounds(holder, out b))
                    return "НЕТ " + part.CatalogId + ": у объектов нет видимой геометрии.";
                holder.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z);

                string path = ResourcesFolder + "/" + ContentMap.PrefabPath(part.CatalogId) + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);

                string line = part.CatalogId + ": " + Size(b.size) + " -> " + path;
                CatalogItem item = catalog != null ? catalog.GetItem(part.CatalogId) : null;
                if (item != null)
                {
                    var expected = new Vector3(item.Size.X, item.Size.Y, item.Size.Z);
                    if (Mathf.Abs(expected.x - b.size.x) > 0.03f || Mathf.Abs(expected.y - b.size.y) > 0.03f
                        || Mathf.Abs(expected.z - b.size.z) > 0.03f)
                        line += "  ВНИМАНИЕ: в каталоге " + Size(expected) + " - проверьте масштаб модели или поправьте каталог.";
                }
                if (missing.Count > 0) line += "  Не найдены: " + string.Join(", ", missing) + ".";
                return line;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child;
                Transform found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static bool TryBounds(GameObject go, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        private static string Size(Vector3 s)
        {
            return s.x.ToString("0.00") + " × " + s.y.ToString("0.00") + " × " + s.z.ToString("0.00") + " м";
        }

        // =====================================================================
        // Материалы
        // =====================================================================

        private sealed class TextureSet
        {
            public string Name;          // Metal_01
            public string MaterialId;    // mat_tex_metal_01
            public readonly Dictionary<string, byte[]> Maps = new Dictionary<string, byte[]>();
        }

        private static readonly string[] MapKinds = { "Color", "NormalGL", "Roughness", "Metalness", "AmbientOcclusion" };

        [MenuItem("XR Interior/Контент/Материалы из папки с архивами…")]
        public static void ImportMaterials()
        {
            string folder = EditorUtility.OpenFolderPanel("Папка с архивами текстур (Metal_01.zip и т. п.)", "", "");
            if (string.IsNullOrEmpty(folder)) return;

            List<TextureSet> sets = FindSets(folder);
            if (sets.Count == 0)
            {
                EditorUtility.DisplayDialog("Материалы", "В папке нет наборов вида Metal_01.zip, Wood_02.zip, Wall_03, Plastic_04.", "OK");
                return;
            }

            EnsureFolder(ResourcesFolder + "/" + ContentMap.MaterialsFolder);
            var report = new List<string>();
            int made = 0;
            try
            {
                for (int i = 0; i < sets.Count; i++)
                {
                    TextureSet set = sets[i];
                    if (EditorUtility.DisplayCancelableProgressBar("Материалы", set.Name, (float)i / sets.Count)) break;
                    string line;
                    try { line = BuildMaterial(set); }
                    catch (Exception ex) { line = "НЕТ " + set.Name + ": " + ex.Message; }   // один плохой набор не останавливает остальные
                    report.Add(line);
                    if (!line.StartsWith("НЕТ")) made++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            ContentLibrary.ClearCache();
            Debug.Log("Материалы: готово " + made + " из " + sets.Count + ".\n" + string.Join("\n", report));
            EditorUtility.DisplayDialog("Материалы", "Готово материалов: " + made + " из " + sets.Count + ".\nПодробности - в Console.", "OK");
        }

        // Наборы в папке: архивы *.zip и уже распакованные папки (на любой глубине).
        private static List<TextureSet> FindSets(string folder)
        {
            var sets = new List<TextureSet>();
            foreach (string zip in Directory.GetFiles(folder, "*.zip", SearchOption.AllDirectories))
            {
                string id = ContentMap.MaterialIdForTextureSet(Path.GetFileName(zip));
                if (id == null) continue;
                var set = new TextureSet { Name = Path.GetFileNameWithoutExtension(zip), MaterialId = id };
                using (FileStream stream = File.OpenRead(zip))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string kind = MapKindOf(entry.Name);
                        if (kind == null || set.Maps.ContainsKey(kind)) continue;
                        using (Stream s = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            set.Maps[kind] = ms.ToArray();
                        }
                    }
                }
                sets.Add(set);
            }
            foreach (string dir in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories))
            {
                string id = ContentMap.MaterialIdForTextureSet(Path.GetFileName(dir));
                if (id == null || sets.Exists(s => s.MaterialId == id)) continue;
                var set = new TextureSet { Name = Path.GetFileName(dir), MaterialId = id };
                foreach (string file in Directory.GetFiles(dir))
                {
                    string kind = MapKindOf(Path.GetFileName(file));
                    if (kind != null && !set.Maps.ContainsKey(kind)) set.Maps[kind] = File.ReadAllBytes(file);
                }
                if (set.Maps.Count > 0) sets.Add(set);
            }
            sets.Sort((a, b) => string.CompareOrdinal(a.MaterialId, b.MaterialId));
            return sets;
        }

        // «Metal052A_2K-PNG_NormalGL.png» -> «NormalGL». Только PNG и JPG.
        private static string MapKindOf(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") return null;
            string stem = Path.GetFileNameWithoutExtension(fileName);
            foreach (string kind in MapKinds)
                if (stem.EndsWith("_" + kind, StringComparison.OrdinalIgnoreCase)) return kind;
            return null;
        }

        private static string BuildMaterial(TextureSet set)
        {
            byte[] colorBytes;
            if (!set.Maps.TryGetValue("Color", out colorBytes))
                return "НЕТ " + set.Name + ": нет карты цвета (_Color).";

            string texFolder = TexturesFolder + "/" + set.Name;
            EnsureFolder(texFolder);

            string colorPath = texFolder + "/" + set.Name + "_Color.png";
            WriteResized(colorBytes, colorPath);

            string normalPath = null;
            byte[] normalBytes;
            if (set.Maps.TryGetValue("NormalGL", out normalBytes))
            {
                normalPath = texFolder + "/" + set.Name + "_Normal.png";
                WriteResized(normalBytes, normalPath);
            }

            string aoPath = null;
            byte[] aoBytes;
            if (set.Maps.TryGetValue("AmbientOcclusion", out aoBytes))
            {
                aoPath = texFolder + "/" + set.Name + "_AO.png";
                WriteResized(aoBytes, aoPath);
            }

            // Металличность и гладкость в одной текстуре (как ждёт URP Lit): R - металл, A - гладкость = 1 - шероховатость.
            string maskPath = null;
            byte[] roughBytes, metalBytes;
            bool hasRough = set.Maps.TryGetValue("Roughness", out roughBytes);
            bool hasMetal = set.Maps.TryGetValue("Metalness", out metalBytes);
            if (hasRough || hasMetal)
            {
                maskPath = texFolder + "/" + set.Name + "_MetallicSmoothness.png";
                WriteMask(hasMetal ? metalBytes : null, hasRough ? roughBytes : null, maskPath);
            }

            AssetDatabase.Refresh();
            ConfigureTexture(colorPath, TextureImporterType.Default, true);
            if (normalPath != null) ConfigureTexture(normalPath, TextureImporterType.NormalMap, false);
            if (aoPath != null) ConfigureTexture(aoPath, TextureImporterType.Default, false);
            if (maskPath != null) ConfigureTexture(maskPath, TextureImporterType.Default, false);

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return "НЕТ " + set.Name + ": не найден шейдер URP Lit.";
            var material = new Material(shader) { name = set.MaterialId };
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(colorPath));
            material.SetColor("_BaseColor", Color.white);
            if (normalPath != null)
            {
                material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
                material.SetFloat("_BumpScale", 1f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (maskPath != null)
            {
                material.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath));
                material.SetFloat("_Smoothness", 1f);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Smoothness", 0.3f);
            }
            if (aoPath != null)
            {
                material.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(aoPath));
                material.SetFloat("_OcclusionStrength", 1f);
                material.EnableKeyword("_OCCLUSIONMAP");
            }

            string matPath = ResourcesFolder + "/" + ContentMap.MaterialPath(set.MaterialId) + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(material, existing);   // GUID прежний: ссылки на материал не рвутся
                existing.name = set.MaterialId;
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(material);
            }
            else AssetDatabase.CreateAsset(material, matPath);

            var maps = new List<string> { "цвет" };
            if (normalPath != null) maps.Add("нормали");
            if (maskPath != null) maps.Add(hasMetal ? "металл+гладкость" : "гладкость");
            if (aoPath != null) maps.Add("затенение");
            return set.Name + " -> " + set.MaterialId + " (" + string.Join(", ", maps) + ")";
        }

        // Читает картинку, уменьшает до TextureSize (усреднением) и пишет PNG.
        private static void WriteResized(byte[] source, string assetPath)
        {
            Texture2D tex = Load(source);
            try
            {
                int ow, oh;
                Color32[] pixels = Downscale(tex, TextureSize, out ow, out oh);
                var output = new Texture2D(ow, oh, TextureFormat.RGBA32, false);
                output.SetPixels32(pixels);
                output.Apply();
                File.WriteAllBytes(ToFullPath(assetPath), output.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(output);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static void WriteMask(byte[] metal, byte[] rough, string assetPath)
        {
            // Размер маски - по карте шероховатости (или металла). Если у второй карты другой размер,
            // её пиксели берутся по ближайшей точке.
            Color32[] m = null, r = null;
            int mw = 0, mh = 0, rw = 0, rh = 0;
            if (metal != null)
            {
                Texture2D t = Load(metal);
                m = Downscale(t, TextureSize, out mw, out mh);
                UnityEngine.Object.DestroyImmediate(t);
            }
            if (rough != null)
            {
                Texture2D t = Load(rough);
                r = Downscale(t, TextureSize, out rw, out rh);
                UnityEngine.Object.DestroyImmediate(t);
            }
            int w = r != null ? rw : mw, h = r != null ? rh : mh;
            var outPixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte metalValue = m != null ? m[Sample(x, y, w, h, mw, mh)].r : (byte)0;
                    byte smooth = r != null ? (byte)(255 - r[Sample(x, y, w, h, rw, rh)].r) : (byte)128;
                    outPixels[y * w + x] = new Color32(metalValue, 0, 0, smooth);
                }
            var output = new Texture2D(w, h, TextureFormat.RGBA32, false);
            output.SetPixels32(outPixels);
            output.Apply();
            File.WriteAllBytes(ToFullPath(assetPath), output.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(output);
        }

        private static Texture2D Load(byte[] bytes)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);   // linear: значения карт не искажаются
            if (!tex.LoadImage(bytes)) throw new InvalidDataException("Картинка не читается.");
            return tex;
        }

        // Индекс пикселя карты размером sw × sh, соответствующего пикселю (x, y) картинки w × h.
        private static int Sample(int x, int y, int w, int h, int sw, int sh)
        {
            int sx = Math.Min(sw - 1, x * sw / w);
            int sy = Math.Min(sh - 1, y * sh / h);
            return sy * sw + sx;
        }

        // Текстура уменьшается в целое число раз усреднением блоков (2048 -> 1024: блок 2 × 2), пока обе стороны
        // не станут не больше maxSize. Картинка может быть не квадратной. Размер результата - в ow × oh.
        private static Color32[] Downscale(Texture2D tex, int maxSize, out int ow, out int oh)
        {
            Color32[] src = tex.GetPixels32();
            int w = tex.width, h = tex.height;
            int factor = 1;
            while (w / factor > maxSize || h / factor > maxSize) factor *= 2;
            ow = w / factor;
            oh = h / factor;
            if (factor == 1) return src;

            var dst = new Color32[ow * oh];
            int n = factor * factor;
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    int sr = 0, sg = 0, sb = 0, sa = 0;
                    for (int dy = 0; dy < factor; dy++)
                    {
                        int row = (y * factor + dy) * w + x * factor;
                        for (int dx = 0; dx < factor; dx++)
                        {
                            Color32 c = src[row + dx];
                            sr += c.r; sg += c.g; sb += c.b; sa += c.a;
                        }
                    }
                    dst[y * ow + x] = new Color32((byte)(sr / n), (byte)(sg / n), (byte)(sb / n), (byte)(sa / n));
                }
            return dst;
        }

        private static void ConfigureTexture(string assetPath, TextureImporterType type, bool srgb)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            importer.textureType = type;
            if (type == TextureImporterType.Default) importer.sRGBTexture = srgb;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = TextureSize;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android",
                overridden = true,
                maxTextureSize = TextureSize,
                format = TextureImporterFormat.ASTC_6x6
            });
            importer.SaveAndReimport();
        }

        // =====================================================================
        // Проверка
        // =====================================================================

        [MenuItem("XR Interior/Контент/Проверить (что уже импортировано)")]
        public static void Check()
        {
            ContentLibrary.ClearCache();
            CatalogService catalog = TryLoadCatalog();
            if (catalog == null) return;
            var withModel = new List<string>();
            var withoutModel = new List<string>();
            foreach (CatalogItem item in catalog.Search())
                (ContentLibrary.GetPrefab(item.PrefabKey) != null ? withModel : withoutModel).Add(item.Id);
            var withTexture = new List<string>();
            var colorOnly = new List<string>();
            foreach (MaterialInfo m in catalog.GetMaterials())
                (ContentLibrary.GetMaterial(m.Id) != null ? withTexture : colorOnly).Add(m.Id);
            Debug.Log("Модели есть (" + withModel.Count + "): " + string.Join(", ", withModel)
                + "\nМоделей нет, рисуется блок (" + withoutModel.Count + "): " + string.Join(", ", withoutModel)
                + "\nТекстурные материалы (" + withTexture.Count + "): " + string.Join(", ", withTexture)
                + "\nТолько цвет (" + colorOnly.Count + "): " + string.Join(", ", colorOnly));
        }

        // ---------- вспомогательное ----------

        private static CatalogService TryLoadCatalog()
        {
            try { return CatalogService.FromFile(CatalogPath); }
            catch (Exception ex)
            {
                Debug.LogWarning("Каталог не прочитан: " + ex.Message);
                return null;
            }
        }

        private static string ToFullPath(string assetPath)
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath);
        }

        private static void EnsureFolder(string assetPath)
        {
            string full = ToFullPath(assetPath);
            if (Directory.Exists(full)) return;
            Directory.CreateDirectory(full);
            AssetDatabase.Refresh();
        }
    }
}
