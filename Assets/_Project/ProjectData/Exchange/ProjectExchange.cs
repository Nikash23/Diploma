// Обмен проектом между Quest и Android (B-05, FR-005, FR-302). Не зависит от Unity.
//
// Формат обмена - тот же JSON-файл проекта, что лежит в хранилище (схема B-01). Отдельного формата нет:
// любой файл проекта можно открыть на другом устройстве.
//
// Как это работает:
//  - экспорт пишет файл с понятным именем «название_id.json» в папку обмена;
//  - на другом устройстве папка обмена просматривается (ListFolder читает только заголовок файла, проект целиком
//    не загружается) и выбранный файл импортируется;
//  - режим импорта решает, что делать, если на устройстве уже есть проект с тем же id:
//      KeepBoth      - сохранить отдельной копией с новым id (как раньше);
//      UpdateIfNewer - заменить, только если файл новее (по UpdatedAt), иначе оставить как есть;
//      Replace       - заменить в любом случае (старая версия остаётся в резервной копии .bak).
//    При замене id и время изменения из файла сохраняются, поэтому оба устройства видят одну и ту же версию.
//  - ProjectFingerprint даёт короткий «отпечаток» содержимого: если на двух устройствах он совпадает,
//    объекты проекта совпадают (проверка FR-005).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace XrInterior.ProjectData
{
    /// <summary>Что делать при импорте, если проект с тем же id уже есть на устройстве.</summary>
    public enum ImportMode
    {
        /// <summary>Сохранить отдельной копией с новым id.</summary>
        KeepBoth,
        /// <summary>Заменить, только если файл новее того, что на устройстве.</summary>
        UpdateIfNewer,
        /// <summary>Заменить в любом случае.</summary>
        Replace
    }

    /// <summary>Чем закончился импорт.</summary>
    public enum ImportOutcome
    {
        /// <summary>Такого проекта на устройстве не было, он добавлен.</summary>
        Created,
        /// <summary>Проект уже был, добавлена отдельная копия с новым id.</summary>
        Copied,
        /// <summary>Проект уже был и заменён версией из файла.</summary>
        Updated,
        /// <summary>На устройстве та же или более новая версия, ничего не изменено.</summary>
        Skipped
    }

    public sealed class ImportResult
    {
        public ImportOutcome Outcome { get; set; }
        /// <summary>Открытый после импорта проект (при Skipped - версия, что уже была на устройстве).</summary>
        public Project Project { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Заголовок файла проекта: что показать в списке, не загружая проект целиком.</summary>
    public sealed class ExchangeFileInfo
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public string ProjectId { get; set; }
        public string Name { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int Version { get; set; }
        public string Source { get; set; }
        /// <summary>Не null - файл не читается (повреждён, не проект, более новая схема).</summary>
        public string Error { get; set; }

        public bool IsReadable { get { return Error == null; } }

        /// <summary>Строка для списка: «Квартира · 14.12.2026 13:40 (UTC)».</summary>
        public string Describe()
        {
            if (Error != null) return FileName + ": " + Error;
            return (string.IsNullOrEmpty(Name) ? ProjectId : Name) + " · " + UpdatedAt.ToString("dd.MM.yyyy HH:mm") + " (UTC)";
        }
    }

    public static class ProjectExchange
    {
        /// <summary>Расширение файлов обмена.</summary>
        public const string Extension = ".json";

        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>
        /// Имя файла для экспорта: «название_id.json». Из названия остаются буквы (любого языка), цифры,
        /// «-» и «_»; остальное (пробелы, знаки) заменяется на «_», повторы «_» схлопываются. Название обрезается до 40 знаков.
        /// </summary>
        public static string FileNameFor(Project project)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            var sb = new StringBuilder();
            foreach (char c in project.Name ?? "")
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
                else sb.Append('_');
                if (sb.Length >= 40) break;
            }
            string name = sb.ToString();
            while (name.Contains("__")) name = name.Replace("__", "_");
            name = name.Trim('_');
            if (name.Length == 0) name = "project";
            return name + "_" + project.Id + Extension;
        }

        /// <summary>Пишет проект в папку обмена. Возвращает путь к файлу.</summary>
        public static string WriteToFolder(Project project, string folder)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("Не указана папка обмена.", nameof(folder));
            Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, FileNameFor(project));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ProjectSerializer.ToJson(project), Utf8NoBom);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return path;
        }

        /// <summary>Читает заголовок файла проекта. Не бросает исключений: ошибка - в поле Error.</summary>
        public static ExchangeFileInfo ReadHeader(string path)
        {
            var info = new ExchangeFileInfo { Path = path, FileName = System.IO.Path.GetFileName(path) };
            JObject root;
            try
            {
                using (var reader = new JsonTextReader(new StreamReader(path, Utf8NoBom)) { DateParseHandling = DateParseHandling.None })
                    root = JObject.Load(reader);
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException)
            {
                info.Error = "файл не читается";
                return info;
            }

            JToken version = root["version"];
            JToken id = root["id"];
            if (version == null || version.Type != JTokenType.Integer || id == null || id.Type != JTokenType.String)
            {
                info.Error = "это не файл проекта";
                return info;
            }
            info.Version = version.Value<int>();
            info.ProjectId = id.Value<string>();
            info.Name = root["name"] != null && root["name"].Type == JTokenType.String ? root["name"].Value<string>() : null;
            info.Source = root["source"] != null ? root["source"].ToString() : null;
            DateTime updated;
            if (root["updatedAt"] != null && DateTime.TryParse(root["updatedAt"].ToString(),
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out updated))
                info.UpdatedAt = updated;
            if (info.Version > Project.CurrentSchemaVersion)
                info.Error = "создан более новой версией приложения (схема " + info.Version + ")";
            return info;
        }

        /// <summary>
        /// Файлы проектов в папке обмена, новые сверху. Служебные файлы (.tmp, .bak) пропускаются.
        /// Нет папки - пустой список.
        /// </summary>
        public static List<ExchangeFileInfo> ListFolder(string folder)
        {
            var result = new List<ExchangeFileInfo>();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return result;
            foreach (string path in Directory.GetFiles(folder, "*" + Extension))
            {
                if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(ReadHeader(path));
            }
            result.Sort((a, b) =>
            {
                if (a.IsReadable != b.IsReadable) return a.IsReadable ? -1 : 1;
                int byDate = b.UpdatedAt.CompareTo(a.UpdatedAt);
                return byDate != 0 ? byDate : string.CompareOrdinal(a.FileName, b.FileName);
            });
            return result;
        }

        internal static Encoding Encoding { get { return Utf8NoBom; } }
    }

    // Импорт и экспорт для обмена в сервисе проектов. Интерфейс IProjectService не меняется:
    // эти методы есть только у ProjectService.
    public sealed partial class ProjectService
    {
        /// <summary>
        /// Экспортирует проект в папку обмена с понятным именем файла (B-05). Открытый проект перед этим сохраняется.
        /// </summary>
        public string ExportToFolder(string projectId, string folder)
        {
            Project project;
            if (Current != null && Current.Id == projectId)
            {
                SaveIfDirty();
                project = Current;
            }
            else project = _storage.Read(projectId);
            return ProjectExchange.WriteToFolder(project, folder);
        }

        /// <summary>Импортирует файл проекта с выбранным режимом (B-05). Импортированный проект становится открытым.</summary>
        public ImportResult Import(string filePath, ImportMode mode)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Не указан файл.", nameof(filePath));
            return ImportJson(File.ReadAllText(filePath, ProjectExchange.Encoding), mode);
        }

        /// <summary>
        /// Импортирует проект из JSON-текста (например, файл пришёл на Android через «Поделиться»).
        /// Ошибки формата - ProjectFormatException (в том числе UnsupportedProjectVersionException); на устройстве
        /// при этом ничего не меняется.
        /// </summary>
        public ImportResult ImportJson(string json, ImportMode mode)
        {
            Project incoming = ProjectSerializer.FromJson(json);
            var errors = ProjectValidator.Validate(incoming);
            if (errors.Count > 0)
                throw new ProjectFormatException("Файл проекта содержит ошибки: " + string.Join("; ", errors));

            SaveIfDirty();
            bool exists = !string.IsNullOrEmpty(incoming.Id) && _storage.Exists(incoming.Id);

            if (!exists)
            {
                _storage.Write(incoming);
                SetCurrent(incoming);
                return new ImportResult { Outcome = ImportOutcome.Created, Project = incoming,
                    Message = "Проект «" + incoming.Name + "» добавлен." };
            }

            if (mode == ImportMode.KeepBoth)
            {
                incoming.Id = IdGenerator.New("project");
                incoming.Name = incoming.Name + " (копия)";
                incoming.UpdatedAt = DateTime.UtcNow;
                _storage.Write(incoming);
                SetCurrent(incoming);
                return new ImportResult { Outcome = ImportOutcome.Copied, Project = incoming,
                    Message = "Такой проект уже есть, сохранена отдельная копия «" + incoming.Name + "»." };
            }

            if (mode == ImportMode.UpdateIfNewer)
            {
                Project local = Current != null && Current.Id == incoming.Id ? Current : _storage.Read(incoming.Id);
                if (local.UpdatedAt >= incoming.UpdatedAt)
                {
                    if (Current == null || Current.Id != local.Id) SetCurrent(local);
                    return new ImportResult { Outcome = ImportOutcome.Skipped, Project = local,
                        Message = local.UpdatedAt == incoming.UpdatedAt
                            ? "На устройстве уже эта версия проекта, ничего не изменено."
                            : "На устройстве более новая версия проекта, файл не применён." };
                }
            }

            // Замена: id и время изменения из файла сохраняются, прежняя версия остаётся в резервной копии.
            _storage.Write(incoming);
            SetCurrent(incoming);
            return new ImportResult { Outcome = ImportOutcome.Updated, Project = incoming,
                Message = "Проект «" + incoming.Name + "» обновлён из файла." };
        }
    }
}
