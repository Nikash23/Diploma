// Загрузка каталога так, чтобы он работал и в редакторе, и в шлеме (замечание A от 15.12.2026).
// Файл каталога лежит в ProjectData/Resources/catalog.json: Unity кладёт Resources внутрь сборки (APK),
// а путь Application.dataPath + "..." существует только в редакторе.

using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class CatalogLoader
    {
        /// <summary>Каталог из Resources/catalog.json. Нет файла - FileNotFoundException, ошибка формата - исключение каталога.</summary>
        public static CatalogService Load()
        {
            TextAsset asset = Resources.Load<TextAsset>(ContentMap.CatalogResource);
            if (asset == null)
                throw new FileNotFoundException("Каталог не найден в Resources: " + ContentMap.CatalogResource + ".json");
            return CatalogService.FromJson(asset.text);
        }
    }
}
