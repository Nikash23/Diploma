// Хранение и автосохранение проектов в предпросмотре (B-02, FR-002, FR-003).
//
// Раньше предпросмотр держал проекты во временной папке и стирал её при выходе: после перезапуска всё пропадало.
// Теперь (keepProjects) проекты лежат в Application.persistentDataPath/Projects - там же, где у ProjectServiceHost,
// поэтому их видят меню проектов C и сервисы A. При запуске открывается последний проект (openLastOnStart).
// Каждое изменение сохраняется сразу (ProjectService.AutoSaveOnChange, FR-003). Если это выключено, предпросмотр
// сохраняет сам через autosaveDelay секунд после последнего действия. И в любом случае - при паузе
// (снят шлем, свёрнуто приложение) и при выходе.

using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        [Header("Сохранение (B-02)")]
        [Tooltip("Хранить проекты в persistentDataPath/Projects (переживают перезапуск). Выключено - временная папка, как раньше")]
        public bool keepProjects = true;
        [Tooltip("При запуске открыть последний сохранённый проект, а не создавать новую комнату")]
        public bool openLastOnStart = true;
        [Tooltip("Через сколько секунд после последнего изменения проект сохраняется сам")]
        public float autosaveDelay = 1.5f;

        private bool _startedOnce;
        private float _saveAt = -1f;

        /// <summary>Открывает последний сохранённый проект. false - проектов нет или он не открылся.</summary>
        private bool TryOpenLast()
        {
            var list = _projects.ListProjects();
            if (list.Count == 0) return false;
            try
            {
                _projects.Load(list[0].Id);
                _status = "Открыт последний проект «" + _projects.Current.Name + "». Новая комната - на вкладке «Проект».";
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("Последний проект не открылся (" + ex.Message + "), создаю новую комнату.");
                return false;
            }
        }

        /// <summary>Вызывается из Update: сохраняет проект, когда после последнего изменения прошло autosaveDelay.</summary>
        private void TickAutosave()
        {
            if (_projects == null || !_projects.IsDirty) { _saveAt = -1f; return; }
            if (_saveAt < 0f) { _saveAt = Time.unscaledTime + autosaveDelay; return; }
            if (Time.unscaledTime >= _saveAt)
            {
                _saveAt = -1f;
                SaveNow();
            }
        }

        private void SaveNow()
        {
            if (_projects == null || !_projects.IsDirty) return;
            try { _projects.SaveIfDirty(); }
            catch (System.Exception ex) { _status = "Не удалось сохранить: " + ex.Message; Debug.LogWarning(_status); }
        }

        // Список сохранённых проектов (последние сверху) с кнопкой «Открыть».
        private void AddProjectsList(System.Collections.Generic.List<MenuBlock> m)
        {
            var list = _projects.ListProjects();
            if (!keepProjects) m.Add(MenuBlock.Label("Проекты хранятся во временной папке (keepProjects выключен) и пропадут после выхода."));
            int shown = 0;
            foreach (ProjectInfo info in list)
            {
                if (shown++ >= 8) { m.Add(MenuBlock.Label("…и ещё " + (list.Count - 8) + ".")); break; }
                string id = info.Id;
                bool open = _projects.Current != null && _projects.Current.Id == id;
                string label = info.Name + " · " + info.UpdatedAt.ToLocalTime().ToString("dd.MM HH:mm") + SourceName(info.Source);
                m.Add(MenuBlock.Button(open ? label + "  (открыт)" : label, () => OpenProject(id), !open, open));
            }
        }

        private static string SourceName(ProjectSource source)
        {
            switch (source)
            {
                case ProjectSource.Scan: return " · скан";
                case ProjectSource.Bim: return " · BIM";
                default: return "";
            }
        }

        private void OpenProject(string id)
        {
            SaveNow();
            try
            {
                _projects.ProjectChanged -= Rebuild;
                _projects.Load(id);
            }
            catch (System.Exception ex)
            {
                _projects.ProjectChanged += Rebuild;
                _status = "Проект не открылся: " + ex.Message;
                return;
            }
            AttachCommands();
            _groupPicker.Clear();
            _measure.Clear();
            _framed = false;
            Rebuild();
            if (ProjectReopened != null) ProjectReopened();
            _status = "Открыт проект «" + _projects.Current.Name + "».";
        }

        /// <summary>Подпись для шапки меню: сохранён ли проект.</summary>
        private string SaveMark()
        {
            if (_projects == null) return "";
            return _projects.IsDirty ? " · сохраняю…" : " · сохранено";
        }
    }
}
