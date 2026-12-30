// Обмен проектом с другим устройством в предпросмотре (B-05, FR-005, FR-302): экспорт в папку обмена, список файлов
// в ней, импорт и отпечаток проекта для сравнения на двух устройствах. Логика - в ProjectExchange и ProjectFingerprint
// (сборка ProjectData, без Unity); здесь только раздел меню.
//
// Папка обмена - Exchange внутри Application.persistentDataPath (как у ProjectServiceHost). На компьютере это
// AppData/LocalLow/(компания)/(продукт)/Exchange, на Quest и телефоне - Android/data/(пакет)/files/Exchange.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const int ExchangeListLimit = 6;
        private List<ExchangeFileInfo> _exchangeFiles;

        /// <summary>Папка обмена с другими устройствами.</summary>
        public string ExchangeFolder
        {
            get { return Path.Combine(Application.persistentDataPath, "Exchange"); }
        }

        private void AddExchangeSection(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            m.Add(MenuBlock.Label("Файл проекта один и тот же на Quest и на телефоне. Экспортируйте его в папку обмена, перенесите файл в такую же папку на другом устройстве и импортируйте. Если отпечатки на двух устройствах совпадают, объекты проекта совпадают."));
            m.Add(MenuBlock.Status("Отпечаток проекта: " + FingerprintCached(p) + " (" + ProjectFingerprint.Summary(p) + ")"));
            m.Add(MenuBlock.Button("Экспортировать в папку обмена", ExportToExchange));
            m.Add(MenuBlock.Label("Папка обмена: " + ExchangeFolder));

            m.Add(MenuBlock.Space());
            if (_exchangeFiles == null) _exchangeFiles = SafeList();
            m.Add(MenuBlock.Row(
                MenuBlock.Label("Файлы в папке: " + _exchangeFiles.Count),
                MenuBlock.Button("Обновить список", () => { _exchangeFiles = SafeList(); _status = "Список файлов обновлён."; })));

            int shown = 0;
            foreach (ExchangeFileInfo f in _exchangeFiles)
            {
                if (shown++ >= ExchangeListLimit)
                {
                    m.Add(MenuBlock.Label("…и ещё " + (_exchangeFiles.Count - ExchangeListLimit) + "."));
                    break;
                }
                ExchangeFileInfo file = f;
                bool same = p != null && file.ProjectId == p.Id;
                m.Add(MenuBlock.Label(file.Describe() + (same ? "  [открытый проект]" : "")));
                if (!file.IsReadable) continue;
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Открыть, если новее", () => ImportFromExchange(file, ImportMode.UpdateIfNewer)),
                    MenuBlock.Button("Заменить", () => ImportFromExchange(file, ImportMode.Replace)),
                    MenuBlock.Button("Копией", () => ImportFromExchange(file, ImportMode.KeepBoth))));
            }
        }

        // Отпечаток пересчитывается, только когда проект изменился (а не при каждой перерисовке меню).
        private string _fingerprint;
        private string _fingerprintKey;

        private string FingerprintCached(Project p)
        {
            string key = p.Id + "|" + p.UpdatedAt.Ticks;
            if (_fingerprint == null || _fingerprintKey != key)
            {
                _fingerprint = ProjectFingerprint.Compute(p);
                _fingerprintKey = key;
            }
            return _fingerprint;
        }

        private List<ExchangeFileInfo> SafeList()
        {
            try { return ProjectExchange.ListFolder(ExchangeFolder); }
            catch (Exception ex)
            {
                Debug.LogWarning("Папка обмена не читается: " + ex.Message);
                return new List<ExchangeFileInfo>();
            }
        }

        private void ExportToExchange()
        {
            if (_projects == null || _projects.Current == null) { _status = "Нет открытого проекта."; return; }
            try
            {
                string path = _projects.ExportToFolder(_projects.Current.Id, ExchangeFolder);
                _exchangeFiles = SafeList();
                _status = "Экспортировано: " + Path.GetFileName(path) + ". Отпечаток " + ProjectFingerprint.Compute(_projects.Current) + ".";
                Debug.Log("Проект экспортирован: " + path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _status = "Не удалось экспортировать: " + ex.Message;
            }
        }

        private void ImportFromExchange(ExchangeFileInfo file, ImportMode mode)
        {
            ImportResult r;
            try
            {
                _projects.ProjectChanged -= Rebuild;
                r = _projects.Import(file.Path, mode);
            }
            catch (Exception ex) when (ex is ProjectFormatException || ex is IOException || ex is UnauthorizedAccessException)
            {
                _projects.ProjectChanged += Rebuild;
                _status = "Не удалось импортировать: " + ex.Message;
                return;
            }

            // Открыт другой (или обновлённый) проект: история отмены и инструменты - заново, как при открытии с диска.
            AttachCommands();
            _collect = false;
            _groupPicker.Clear();
            _measure.Clear();
            _framed = false;
            PlaceFakeTable();
            Rebuild();
            if (ProjectReopened != null) ProjectReopened();
            _exchangeFiles = SafeList();
            _status = r.Message + " Отпечаток " + ProjectFingerprint.Compute(_projects.Current) + ".";
        }
    }
}
