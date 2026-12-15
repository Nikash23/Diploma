// Какие модели и текстуры от C (C-01, C-02) становятся какими предметами и материалами каталога (B-08, B-12).
// Только данные, без Unity: их читает кнопка импорта в редакторе (ContentImport) и проверяют тесты.
//
// Модели: файл FBX со сценой, в которой несколько предметов. Каждый предмет каталога - это один или несколько
// объектов сцены (по имени). Импорт копирует их в отдельный префаб, поворачивает на YawDegrees так, чтобы передняя
// сторона смотрела по +Z (как у нас принято), и ставит точку привязки в центр основания.
// Повороты подобраны по расстановке в файле (стулья смотрят на стол, кресло на монитор) - проверить глазами.
//
// Текстуры: архивы вида Metal_01.zip (набор карт 2K: Color, NormalGL, Roughness, Metalness, AmbientOcclusion).

using System;

namespace XrInterior.ProjectData
{
    /// <summary>Предмет каталога, собранный из объектов сцены FBX.</summary>
    public sealed class ModelPart
    {
        public string CatalogId { get; private set; }
        /// <summary>Имена объектов в FBX (берутся вместе с дочерними).</summary>
        public string[] Nodes { get; private set; }
        /// <summary>Поворот вокруг вертикали, чтобы передняя сторона смотрела по +Z.</summary>
        public float YawDegrees { get; private set; }

        public ModelPart(string catalogId, float yawDegrees, params string[] nodes)
        {
            CatalogId = catalogId;
            YawDegrees = yawDegrees;
            Nodes = nodes;
        }
    }

    public static class ContentMap
    {
        /// <summary>
        /// Каталог в Resources: файл ProjectData/Resources/catalog.json. Через Resources он попадает в сборку для Quest
        /// и Android (путь Application.dataPath есть только в редакторе).
        /// </summary>
        public const string CatalogResource = "catalog";

        /// <summary>Папка префабов мебели в Resources: PrefabKey предмета каталога = "furniture/" + id.</summary>
        public const string FurnitureFolder = "furniture";

        /// <summary>Папка материалов в Resources: материал каталога лежит как "materials/" + id.</summary>
        public const string MaterialsFolder = "materials";

        /// <summary>Модели из файла C «For Yeva .fbx» (14.12.2026).</summary>
        public static readonly ModelPart[] FurnitureSet01 =
        {
            new ModelPart("chair_wood_01", 180f, "Chair"),
            new ModelPart("table_dining_01", 0f, "Table"),
            new ModelPart("sofa_3seat_01", 90f, "Sofa.002"),
            new ModelPart("table_desk_01", 90f, "clear_glass.002", "legs_white.001", "monitor_body", "screen_low.001", "stand", "bracket"),
            new ModelPart("chair_office_01", -90f, "hm_eames.001"),
            new ModelPart("tv_stand_01", 180f, "monitor"),
        };

        /// <summary>Путь префаба в Resources для предмета каталога.</summary>
        public static string PrefabPath(string catalogId)
        {
            return FurnitureFolder + "/" + catalogId;
        }

        /// <summary>Путь материала в Resources для материала каталога.</summary>
        public static string MaterialPath(string materialId)
        {
            return MaterialsFolder + "/" + materialId;
        }

        /// <summary>
        /// Id материала каталога для набора текстур: «Metal_01» -> «mat_tex_metal_01». Неизвестный вид или номер - null.
        /// </summary>
        public static string MaterialIdForTextureSet(string setName)
        {
            if (string.IsNullOrWhiteSpace(setName)) return null;
            string name = setName.Trim();
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            int sep = name.LastIndexOf('_');
            if (sep <= 0 || sep == name.Length - 1) return null;
            string kind = name.Substring(0, sep).ToLowerInvariant();
            string number = name.Substring(sep + 1);
            int n;
            if (!int.TryParse(number, out n) || n < 1 || n > 99) return null;
            if (kind != "metal" && kind != "plastic" && kind != "wall" && kind != "wood") return null;
            return "mat_tex_" + kind + "_" + n.ToString("00");
        }
    }
}
