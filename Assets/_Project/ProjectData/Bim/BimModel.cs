// Описание помещения из BIM-модели (B-03, FR-007). Не зависит от Unity.
//
// Сама модель здания (FBX от C) в проект не копируется: ТЗ, раздел 6 - «JSON не содержит бинарные модели».
// Рядом с приложением лежит её описание Resources/bim/<id>.json: контур пола, высота, колонны, двери, окна и мебель
// с размерами, снятыми с модели. По нему BimProjectBuilder строит обычный проект.
//
// Координаты: метры, X вправо, Z вперёд, ноль - центр пола модели, высота 0 - верх пола.

using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace XrInterior.ProjectData
{
    /// <summary>Дверь или окно BIM-модели. X, Z - середина проёма на внутренней поверхности стены.</summary>
    public sealed class BimOpening
    {
        public OpeningType Type { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public float SillHeight { get; set; }
    }

    /// <summary>Прямоугольная колонна от пола до потолка: та её часть, которая видна внутри помещения.</summary>
    public sealed class BimColumn
    {
        public float MinX { get; set; }
        public float MaxX { get; set; }
        public float MinZ { get; set; }
        public float MaxZ { get; set; }
    }

    /// <summary>Предмет мебели BIM-модели: какой это предмет каталога и где стоит (центр основания, на полу).</summary>
    public sealed class BimItem
    {
        public string CatalogId { get; set; }
        /// <summary>Что это в модели, для сообщений.</summary>
        public string Name { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float RotationY { get; set; }
        /// <summary>Размер в модели, м. null - предмет каталога ставится в своём размере.</summary>
        public Vec3? Size { get; set; }
    }

    public sealed class BimModel
    {
        public const int CurrentFormatVersion = 1;

        public int FormatVersion { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>Здание проекта (Project.BuildingId, FR-001).</summary>
        public string BuildingId { get; set; }
        /// <summary>Из какого файла и когда сняты размеры.</summary>
        public string Source { get; set; }
        public int Floor { get; set; } = 1;
        public float Height { get; set; }
        /// <summary>Контур пола по внутренним поверхностям стен, по порядку обхода.</summary>
        public List<PlanPoint> Contour { get; set; } = new List<PlanPoint>();
        public List<BimColumn> Columns { get; set; } = new List<BimColumn>();
        public List<BimOpening> Openings { get; set; } = new List<BimOpening>();
        public List<BimItem> Items { get; set; } = new List<BimItem>();
        public string WallMaterialId { get; set; }
        public string FloorMaterialId { get; set; }
        public string CeilingMaterialId { get; set; }

        /// <summary>Читает описание. Ошибка формата - ProjectFormatException с понятным текстом.</summary>
        public static BimModel FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ProjectFormatException("Описание BIM-модели пустое.");
            BimModel model;
            try
            {
                model = JsonConvert.DeserializeObject<BimModel>(json, new JsonSerializerSettings
                {
                    ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
                    Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) }
                });
            }
            catch (JsonException ex)
            {
                throw new ProjectFormatException("Описание BIM-модели повреждено: " + ex.Message, ex);
            }
            if (model == null) throw new ProjectFormatException("Описание BIM-модели пустое.");
            if (model.FormatVersion != CurrentFormatVersion)
                throw new ProjectFormatException("Версия описания BIM-модели " + model.FormatVersion
                    + ", поддерживается " + CurrentFormatVersion + ".");
            if (model.Contour == null || model.Contour.Count < 3)
                throw new ProjectFormatException("В описании BIM-модели нет контура помещения.");
            if (!(model.Height > 0.5f))
                throw new ProjectFormatException("В описании BIM-модели нет высоты помещения.");
            return model;
        }
    }
}
