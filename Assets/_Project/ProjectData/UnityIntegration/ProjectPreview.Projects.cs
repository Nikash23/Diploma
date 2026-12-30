// Главный экран - вкладка «Проекты» (FR-001, FR-002, FR-007, FR-402): список сохранённых проектов,
// открыть / переименовать / удалить, мастер «Новый проект» и экранная клавиатура для названия.
// Работает и лучом в шлеме, и мышью в редакторе: всё сделано теми же блоками меню, что и остальные вкладки.
//
// Новый проект создаётся из одного из источников (FR-007):
//  - «Комната по шаблону» - прямоугольная, Г-образная или коридор, размеры задаются здесь же;
//  - «По скану» - в шлеме сканируется комната вокруг (сервис A, ScanSource), по скану строится помещение;
//    в редакторе Unity без шлема - пример: настоящий скан тестовой комнаты (Resources/scan_test_room.json);
//  - «BIM-модель» - готовое помещение здания (кабинет Google Lab от C), описание в Resources/bim, см. ProjectPreview.Bim.cs.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private enum NewSource { Template, Scan, Bim }
        private bool _wizardNewScan = true;
        private enum KeyboardTarget { None, NewName, Rename }

        // Список проектов читается с диска целиком, поэтому не на каждую перерисовку меню (10 раз в секунду),
        // а раз в 5 с или сразу после создания, удаления, переименования и открытия (замечание A от 15.12).
        private IReadOnlyList<ProjectInfo> _projectList;
        private float _projectListAt = -100f;

        private IReadOnlyList<ProjectInfo> ProjectListCached()
        {
            if (_projects == null) return new List<ProjectInfo>();
            if (_projectList == null || Time.unscaledTime - _projectListAt > 5f)
            {
                _projectList = _projects.ListProjects();
                _projectListAt = Time.unscaledTime;
            }
            return _projectList;
        }

        private bool _wizard;
        private string _newName = "";
        private NewSource _newSource = NewSource.Template;
        private string _deleteId;
        private string _renameId;

        private KeyboardTarget _kbTarget = KeyboardTarget.None;
        private string _kbText = "";
        private bool _kbShift;
        private bool _kbLatin;

        // ---------------------------------------------------------------------
        // Вкладка
        // ---------------------------------------------------------------------

        private void AddProjectsTab(List<MenuBlock> m)
        {
            if (_kbTarget != KeyboardTarget.None) { AddKeyboard(m); return; }
            if (_wizard) { AddWizard(m); return; }

            m.Add(MenuBlock.Button("Новый проект", StartWizard).As(MenuTone.Primary, "plus"));
            m.Add(MenuBlock.Space());

            IReadOnlyList<ProjectInfo> list = ProjectListCached();
            if (list.Count == 0)
            {
                m.Add(MenuBlock.Label("Проектов пока нет. Нажмите «Новый проект»."));
                return;
            }

            m.Add(MenuBlock.Status("Мои проекты (" + list.Count + "), последние сверху"));
            foreach (ProjectInfo info in list)
            {
                string id = info.Id;
                string name = info.Name;
                bool open = _projects.Current != null && _projects.Current.Id == id;
                m.Add(MenuBlock.Label((open ? "• " : "") + name + "   " + info.UpdatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                    + SourceName(info.Source) + (open ? "  (открыт)" : "")));

                if (_deleteId == id)
                {
                    m.Add(MenuBlock.Status("Удалить «" + name + "»? Это нельзя отменить.").As(MenuTone.Warning));
                    m.Add(MenuBlock.Row(
                        MenuBlock.Button("Да, удалить", () => DeleteProject(id)).As(MenuTone.Danger, "delete"),
                        MenuBlock.Button("Нет", () => _deleteId = null)));
                    continue;
                }
                m.Add(MenuBlock.Row(
                    MenuBlock.Button(open ? "Открыт" : "Открыть", () => { OpenProject(id); OpenTab(TabEdit); }, !open, open).WithIcon(open ? "check" : "open"),
                    MenuBlock.Button("Переименовать", () => StartKeyboard(KeyboardTarget.Rename, name, id)).WithIcon("edit"),
                    MenuBlock.Button("Удалить", () => _deleteId = id).As(MenuTone.Danger, "delete")));
            }
        }

        // ---------------------------------------------------------------------
        // Мастер «Новый проект»
        // ---------------------------------------------------------------------

        private void StartWizard()
        {
            _wizard = true;
            _deleteId = null;
            _newSource = NewSource.Template;
            _newName = "Проект " + DateTime.Now.ToString("dd.MM HH:mm");
        }

        private void AddWizard(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Status("Новый проект"));
            m.Add(MenuBlock.Label("Название: " + _newName));
            m.Add(MenuBlock.Button("Изменить название", () => StartKeyboard(KeyboardTarget.NewName, _newName, null)).WithIcon("edit"));

            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Label("Откуда взять помещение:"));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Шаблон", () => _newSource = NewSource.Template, true, _newSource == NewSource.Template),
                MenuBlock.Button("По скану", () => _newSource = NewSource.Scan, true, _newSource == NewSource.Scan),
                MenuBlock.Button("BIM-модель", () => _newSource = NewSource.Bim, true, _newSource == NewSource.Bim)));

            bool canCreate = true;
            switch (_newSource)
            {
                case NewSource.Scan:
                    if (_scanning) { m.Add(MenuBlock.Status("Сканирую комнату…")); canCreate = false; }
                    else if (CanScanForReal)
                    {
                        m.Add(MenuBlock.Label("По скану комнаты, в которой вы стоите, построятся стены, пол, потолок, окна, двери и мебель (столы, диваны, шкафы)."));
                        m.Add(MenuBlock.Row(
                            MenuBlock.Button("Сканировать заново", () => _wizardNewScan = true, true, _wizardNewScan),
                            MenuBlock.Button("Готовый скан шлема", () => _wizardNewScan = false, true, !_wizardNewScan)));
                        m.Add(MenuBlock.Label(_wizardNewScan
                            ? "Откроется настройка пространства Quest: обойдите комнату, отметьте стены и мебель, нажмите «Готово»."
                            : "Возьмётся скан, который уже сохранён в шлеме. Если его нет, шлем предложит отсканировать."));
                    }
                    else if (SampleAllowed)
                        m.Add(MenuBlock.Label("Сканера здесь нет (редактор Unity). Для проверки возьмётся настоящий скан тестовой комнаты от A: Г-образная комната 10 × 6 м."));
                    else
                    {
                        m.Add(MenuBlock.Label("Сканирование доступно в режиме MR после настройки пространства в шлеме (Space Setup)."));
                        canCreate = false;
                    }
                    break;
                case NewSource.Bim:
                    canCreate = AddBimControls(m);
                    break;
                default:
                    AddTemplateControls(m);
                    break;
            }

            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Создать и открыть", CreateFromWizard, canCreate).As(MenuTone.Primary, "plus"),
                MenuBlock.Button("Отмена", () => _wizard = false)));
        }

        private void CreateFromWizard()
        {
            if (_projects == null) return;
            string name = string.IsNullOrWhiteSpace(_newName) ? "Проект" : _newName.Trim();
            SaveNow();
            _projects.ProjectChanged -= Rebuild;
            try
            {
                Project created;
                if (_newSource == NewSource.Scan)
                {
                    _projects.ProjectChanged += Rebuild;
                    if (CanScanForReal) CaptureScan(_wizardNewScan, snapshot => CreateProjectFromScan(name, snapshot));
                    else
                    {
                        SpaceSnapshot sample = SampleAllowed ? LoadSampleSnapshot() : null;
                        if (sample != null) CreateProjectFromScan(name, sample);
                    }
                    return;
                }
                else if (_newSource == NewSource.Bim)
                {
                    BimModel bim = SelectedBim();
                    if (bim == null) throw new InvalidOperationException("нет BIM-модели.");
                    created = BimProjectBuilder.CreateFromBim(_projects, name, bim, _catalog);
                }
                else
                {
                    var spec = new RoomSpec { Name = "Комната", Template = template, Params = ParamsFor(template) };
                    created = TemplateProjectBuilder.CreateFromTemplate(_projects, name, spec);
                }
                _projects.ProjectChanged += Rebuild;
                _wizard = false;
                _projectList = null;
                OpenProject(created.Id);
                OpenTab(TabEdit);
                _status = "Создан проект «" + created.Name + "».";
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                _projects.ProjectChanged += Rebuild;
                _status = "Не удалось создать проект: " + ex.Message;
            }
        }

        // Проект по снимку (настоящему или примеру): помещение строит CreateFromScan.
        private void CreateProjectFromScan(string name, SpaceSnapshot snapshot)
        {
            SaveNow();
            _projects.ProjectChanged -= Rebuild;
            Project created;
            try { created = _projects.CreateFromScan(name, snapshot); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                _projects.ProjectChanged += Rebuild;
                _status = "Не удалось создать проект по скану: " + ex.Message;
                return;
            }
            _projects.ProjectChanged += Rebuild;
            _wizard = false;
            _projectList = null;
            OpenProject(created.Id);
            OpenTab(TabEdit);
            _status = "Создан проект «" + created.Name + "»." + (_projects.LastScanBuild != null ? " " + _projects.LastScanBuild.Summary() : "");
        }

        // ---------------------------------------------------------------------
        // Удаление
        // ---------------------------------------------------------------------

        private void DeleteProject(string id)
        {
            _deleteId = null;
            bool wasOpen = _projects.Current != null && _projects.Current.Id == id;
            string name = "";
            foreach (ProjectInfo info in ProjectListCached()) if (info.Id == id) name = info.Name;
            try
            {
                _projects.Delete(id);
            }
            catch (Exception ex) when (ex is IOException || ex is ProjectNotFoundException || ex is UnauthorizedAccessException)
            {
                _status = "Не удалось удалить: " + ex.Message;
                return;
            }
            _projectList = null;
            _status = "Проект «" + name + "» удалён.";
            if (!wasOpen) return;

            // Удалили открытый: открываем следующий, а если проектов не осталось - главный экран без проекта.
            var left = _projects.ListProjects();
            if (left.Count > 0) OpenProject(left[0].Id);
            else
            {
                _selection.Clear();
                Rebuild();
            }
            OpenTab(TabProjects);
        }

        // ---------------------------------------------------------------------
        // Экранная клавиатура
        // ---------------------------------------------------------------------

        private static readonly string[] CyrillicRows = { "йцукенгшщзх", "фывапролджэ", "ячсмитьбю" };
        private static readonly string[] LatinRows = { "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        private const string DigitRow = "1234567890";
        private const int MaxNameLength = 60;

        private void StartKeyboard(KeyboardTarget target, string text, string renameId)
        {
            _kbTarget = target;
            _kbText = text ?? "";
            _renameId = renameId;
            _kbShift = false;
        }

        private void AddKeyboard(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Status(_kbTarget == KeyboardTarget.Rename ? "Новое название проекта" : "Название нового проекта"));
            m.Add(MenuBlock.Status(_kbText + "|"));

            m.Add(KeyRow(DigitRow));
            foreach (string row in _kbLatin ? LatinRows : CyrillicRows) m.Add(KeyRow(row));
            m.Add(MenuBlock.Row(
                MenuBlock.Button(_kbShift ? "ABC" : "abc", () => _kbShift = !_kbShift, true, _kbShift),
                MenuBlock.Button(_kbLatin ? "РУС" : "ENG", () => _kbLatin = !_kbLatin),
                MenuBlock.Button("Пробел", () => Type(" ")),
                MenuBlock.Button("-", () => Type("-")),
                MenuBlock.Button("Стереть", Backspace)));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Готово", FinishKeyboard, _kbText.Trim().Length > 0).As(MenuTone.Primary, "check"),
                MenuBlock.Button("Очистить", () => _kbText = ""),
                MenuBlock.Button("Отмена", () => _kbTarget = KeyboardTarget.None)));
        }

        private MenuBlock KeyRow(string keys)
        {
            var buttons = new List<MenuBlock>();
            foreach (char c in keys)
            {
                string key = _kbShift ? char.ToUpperInvariant(c).ToString() : c.ToString();
                buttons.Add(MenuBlock.Button(key, () => Type(key)));
            }
            return MenuBlock.Row(buttons.ToArray());
        }

        private void Type(string s)
        {
            if (_kbText.Length >= MaxNameLength) return;
            _kbText += s;
            if (_kbShift && s.Trim().Length > 0) _kbShift = false;   // как на телефоне: заглавная - одна буква
        }

        private void Backspace()
        {
            if (_kbText.Length > 0) _kbText = _kbText.Substring(0, _kbText.Length - 1);
        }

        private void FinishKeyboard()
        {
            string text = _kbText.Trim();
            KeyboardTarget target = _kbTarget;
            _kbTarget = KeyboardTarget.None;
            if (text.Length == 0) return;

            if (target == KeyboardTarget.NewName)
            {
                _newName = text;
                return;
            }
            try
            {
                _projects.Rename(_renameId, text);
                _projectList = null;
                _status = "Проект переименован: «" + text + "».";
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is ProjectNotFoundException)
            {
                _status = "Не удалось переименовать: " + ex.Message;
            }
        }
    }
}
