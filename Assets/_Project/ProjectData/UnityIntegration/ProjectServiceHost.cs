// Мост между сервисом проектов и Unity: создаёт ProjectService, хранит файлы проектов
// в папке приложения и сохраняет проект при паузе и выходе (FR-003).
// B-05: папка обмена с другим устройством (Quest <-> Android) и экспорт/импорт в неё.
// Добавляется на пустой объект сцены. Сейчас в общую сцену НЕ добавляем - подключим на интеграции.

using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public class ProjectServiceHost : MonoBehaviour
    {
        public static ProjectServiceHost Instance { get; private set; }

        public ProjectService Service { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            string root = Path.Combine(Application.persistentDataPath, "Projects");
            Service = new ProjectService(new ProjectStorage(root));
            Service.ScanCatalog = Catalog;   // мебель из скана (столы, диваны, шкафы) становится предметами проекта
        }

        private CatalogService _catalog;

        /// <summary>Каталог мебели и материалов (из Resources, работает и в шлеме). null - не загрузился, причина в Console.</summary>
        public CatalogService Catalog
        {
            get
            {
                if (_catalog == null)
                {
                    try { _catalog = CatalogLoader.Load(); }
                    catch (System.Exception ex) { Debug.LogWarning("Каталог не загружен: " + ex.Message); }
                }
                return _catalog;
            }
        }

        /// <summary>
        /// Папка обмена с другими устройствами (B-05): папка Exchange внутри persistentDataPath. На Quest и Android это
        /// Android/data/(имя пакета)/files/Exchange - её видно по USB с компьютера, туда кладут файлы с другого устройства.
        /// </summary>
        public string ExchangeFolder
        {
            get { return Path.Combine(Application.persistentDataPath, "Exchange"); }
        }

        /// <summary>Экспортирует открытый проект в папку обмена. Возвращает путь к файлу или null, если проекта нет.</summary>
        public string ExportCurrent()
        {
            if (Service == null || Service.Current == null) return null;
            return Service.ExportToFolder(Service.Current.Id, ExchangeFolder);
        }

        /// <summary>Файлы проектов в папке обмена, новые сверху.</summary>
        public System.Collections.Generic.List<ExchangeFileInfo> ListExchange()
        {
            return ProjectExchange.ListFolder(ExchangeFolder);
        }

        /// <summary>Импортирует файл (обычно из ListExchange). По умолчанию заменяет проект, только если файл новее.</summary>
        public ImportResult Import(string path, ImportMode mode = ImportMode.UpdateIfNewer)
        {
            return Service.Import(path, mode);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && Service != null) Service.SaveIfDirty();
        }

        private void OnApplicationQuit()
        {
            if (Service != null) Service.SaveIfDirty();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
