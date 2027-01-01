// Главный экран - вкладка «Проекты» (FR-001, FR-002, FR-007, FR-402): список сохранённых проектов,
// открыть / переименовать / удалить, мастер «Новый проект» и экранная клавиатура для названия.
// Вид - по Figma: Q-02 (список), Q-03 (удаление), Q-04 … Q-09 (мастер). Картинки на карточках - настоящие планы (PlanPicture).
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
        private enum KeyboardTarget { None, NewName, Rename, Search, ItemSearch, RenameVariant }
        private enum WizardStep { Name, Source, Template, Size, Scan, Bim }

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
        private RoomKind? _newKind;      // тип комнаты для готовой мебели; null - не выбран
        private WizardStep _step = WizardStep.Name;
        private string _deleteId;
        private string _pickedId;       // выбранная карточка; null - открытый проект
        private string _search = "";
        private string _renameId;

        private KeyboardTarget _kbTarget = KeyboardTarget.None;
        private string _kbText = "";
        private bool _kbShift;
        private bool _kbLatin;

        // ---------------------------------------------------------------------
        // Вкладка
        // ---------------------------------------------------------------------

        private void BuildProjectsScreen(MenuModel menu, bool hasProject)
        {
            menu.Wide = true;
            menu.Full = true;
            menu.Page = TabProjects + "/" + (_wizard ? _step.ToString() : _kbTarget.ToString());   // новый экран - прокрутка с начала
            if (hasProject) menu.Head.Add(MenuBlock.Button("К редактору", () => OpenTab(TabEdit)).WithIcon("select").Wide(212f));

            // Название нового проекта вводится прямо в мастере, а для поиска и переименования - отдельный экран с клавиатурой.
            if (_kbTarget == KeyboardTarget.Search || _kbTarget == KeyboardTarget.Rename) AddKeyboardScreen(menu);
            else if (_wizard) AddWizard(menu);
            else AddProjectList(menu);
        }

        private void AddProjectList(MenuModel menu)
        {
            menu.Title = "Проекты";
            if (_status.Length > 0) menu.Top.Add(MenuBlock.Status("» " + _status).As(MenuTone.Message));

            IReadOnlyList<ProjectInfo> all = ProjectListCached();
            var shown = new List<ProjectInfo>();
            foreach (ProjectInfo info in all)
                if (_search.Length == 0 || (info.Name ?? "").IndexOf(_search, StringComparison.CurrentCultureIgnoreCase) >= 0) shown.Add(info);

            var tools = new List<MenuBlock>
            {
                MenuBlock.Button("Новый проект", StartWizard).As(MenuTone.Primary, "plus").Wide(260f),
                MenuBlock.Button(_search.Length > 0 ? "Поиск: " + _search : "Поиск проектов",
                    () => StartKeyboard(KeyboardTarget.Search, _search, null)).WithIcon("search")
            };
            if (_search.Length > 0) tools.Add(MenuBlock.Button("Сбросить", () => _search = "").WithIcon("close").Wide(180f));
            menu.Top.Add(MenuBlock.Row(tools.ToArray()));

            if (shown.Count == 0)
            {
                menu.Body.Add(MenuBlock.Label(all.Count == 0
                    ? "Проектов пока нет. Нажмите «Новый проект»."
                    : "По запросу «" + _search + "» ничего не нашлось."));
                return;
            }

            ProjectInfo picked = null;
            string openId = _projects.Current != null ? _projects.Current.Id : null;
            foreach (ProjectInfo info in shown) if (info.Id == _pickedId) picked = info;
            if (picked == null) foreach (ProjectInfo info in shown) if (info.Id == openId) picked = info;
            if (picked == null) picked = shown[0];

            bool mayDraw = true;   // за один раз рисуем не больше одного плана, чтобы картинка в шлеме не дёргалась
            for (int start = 0; start < shown.Count; start += 3)
            {
                var cells = new List<MenuBlock>();
                for (int i = start; i < start + 3; i++)
                {
                    if (i >= shown.Count) { cells.Add(MenuBlock.Empty()); continue; }
                    ProjectInfo info = shown[i];
                    string id = info.Id;
                    MenuBlock card = MenuBlock.Card(info.Name,
                        info.UpdatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm") + (id == openId ? " · открыт" : ""),
                        info == picked, () => _pickedId = id);
                    card.Badge = SourceTitle(info.Source);
                    card.Icon = SourceIcon(info.Source);
                    card.Picture = PlanOf(info, ref mayDraw);
                    card.Height = 195f;
                    cells.Add(card);
                }
                menu.Body.Add(MenuBlock.Row(cells.ToArray()));
            }

            string pickedId = picked.Id;
            string pickedName = picked.Name;
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Открыть", () => OpenPicked(pickedId)).As(MenuTone.Primary, "open").Wide(216f),
                MenuBlock.Button("Переименовать", () => StartKeyboard(KeyboardTarget.Rename, pickedName, pickedId)).WithIcon("edit").Wide(280f),
                MenuBlock.Button("Удалить", () => _deleteId = pickedId).As(MenuTone.Danger, "delete").Wide(216f),
                MenuBlock.Label("Выбран: " + pickedName)));

            if (_deleteId == null) return;
            string deleteId = _deleteId;
            string deleteName = null;
            foreach (ProjectInfo info in all) if (info.Id == deleteId) deleteName = info.Name;
            if (deleteName == null) { _deleteId = null; return; }
            menu.Dialog.Add(MenuBlock.Status("Удалить проект?"));
            menu.Dialog.Add(MenuBlock.Label("Проект «" + deleteName + "» будет удалён без возможности восстановления."));
            menu.Dialog.Add(MenuBlock.Status("Это действие нельзя отменить.").As(MenuTone.Warning));
            menu.Dialog.Add(MenuBlock.Space());
            menu.Dialog.Add(MenuBlock.Row(
                MenuBlock.Button("Отмена", () => _deleteId = null).WithIcon("close"),
                MenuBlock.Button("Удалить", () => DeleteProject(deleteId)).As(MenuTone.Danger, "delete")));
        }

        private void OpenPicked(string id)
        {
            if (_projects.Current == null || _projects.Current.Id != id) OpenProject(id);
            if (_projects.Current != null && _projects.Current.Id == id) OpenTab(TabEdit);   // не открылся - остаёмся в списке, причина в сообщении
        }

        private static string SourceTitle(ProjectSource source)
        {
            switch (source)
            {
                case ProjectSource.Scan: return "Скан";
                case ProjectSource.Bim: return "BIM";
                default: return "Шаблон";
            }
        }

        private static string SourceIcon(ProjectSource source)
        {
            switch (source)
            {
                case ProjectSource.Scan: return "camera";
                case ProjectSource.Bim: return "building";
                default: return "template";
            }
        }

        // ---------------------------------------------------------------------
        // Планы на карточках
        // ---------------------------------------------------------------------

        private sealed class PlanEntry { public DateTime At; public Texture2D Picture; }

        private readonly Dictionary<string, PlanEntry> _plans = new Dictionary<string, PlanEntry>();
        private readonly Queue<Texture2D> _oldPlans = new Queue<Texture2D>();

        // План рисуется один раз и заново - только если проект с тех пор изменился.
        private Texture PlanOf(ProjectInfo info, ref bool mayDraw)
        {
            PlanEntry entry;
            _plans.TryGetValue(info.Id, out entry);
            if ((entry == null || entry.At != info.UpdatedAt) && mayDraw)
            {
                mayDraw = false;
                Texture2D picture = null;
                try
                {
                    bool open = _projects.Current != null && _projects.Current.Id == info.Id;
                    picture = PlanPicture.Draw(open ? _projects.Current : _storage.Read(info.Id), _catalog, 720, 208);
                }
                catch (Exception ex) { Debug.LogWarning("План проекта «" + info.Name + "» не нарисован: " + ex.Message); }
                if (entry != null) Retire(entry.Picture);
                entry = new PlanEntry { At = info.UpdatedAt, Picture = picture };
                _plans[info.Id] = entry;
            }
            return entry != null ? entry.Picture : null;
        }

        // Старую картинку панель может ещё показывать, поэтому удаляем её не сразу.
        private void Retire(Texture2D picture)
        {
            if (picture == null) return;
            _oldPlans.Enqueue(picture);
            while (_oldPlans.Count > 6) Destroy(_oldPlans.Dequeue());
        }

        // План новой комнаты по выбранному шаблону и размерам.
        private readonly Dictionary<RoomTemplate, Texture2D> _templatePlans = new Dictionary<RoomTemplate, Texture2D>();
        private Texture2D _sizePlan;
        private string _sizePlanKey;

        private static Texture2D DrawSpec(RoomSpec spec, int width, int height)
        {
            if (RoomTemplates.Validate(spec).Count > 0) return null;
            List<PlanPoint> outline = RoomTemplates.BuildBoundary(spec);
            var walls = new List<Wall>();
            for (int i = 0; i < outline.Count; i++)
                walls.Add(new Wall { Id = "w" + i, A = outline[i], B = outline[(i + 1) % outline.Count] });
            return PlanPicture.Draw(new List<Room> { new Room { Boundary = outline } }, walls, null, null, null, width, height);
        }

        private Texture TemplatePlan(RoomTemplate t)
        {
            Texture2D picture;
            if (!_templatePlans.TryGetValue(t, out picture))
            {
                picture = DrawSpec(new RoomSpec { Template = t }, 720, 260);
                _templatePlans[t] = picture;
            }
            return picture;
        }

        private Texture SizePlan(RoomSpec spec)
        {
            string key = spec.Template.ToString();
            foreach (KeyValuePair<string, float> kv in spec.Params) key += "|" + kv.Key + kv.Value.ToString("0.00");
            if (key != _sizePlanKey)
            {
                Retire(_sizePlan);
                _sizePlan = DrawSpec(spec, 1200, 640);
                _sizePlanKey = key;
            }
            return _sizePlan;
        }

        // ---------------------------------------------------------------------
        // Мастер «Новый проект»
        // ---------------------------------------------------------------------

        private void StartWizard()
        {
            _wizard = true;
            _step = WizardStep.Name;
            _deleteId = null;
            _newSource = NewSource.Template;
            _newKind = null;
            _newName = "Проект " + DateTime.Now.ToString("dd.MM HH:mm");
            StartKeyboard(KeyboardTarget.NewName, _newName, null);
        }

        private void CloseWizard()
        {
            _wizard = false;
            _kbTarget = KeyboardTarget.None;
        }

        private RoomSpec NewRoomSpec()
        {
            return new RoomSpec { Name = "Комната", Template = template, Params = ParamsFor(template), Height = roomHeight };
        }

        private void AddWizard(MenuModel menu)
        {
            List<MenuBlock> m = menu.Body;
            int number = _step == WizardStep.Name ? 1 : _step == WizardStep.Source ? 2 : 3;
            menu.Top.Add(MenuBlock.Steps(number, "Название", "Помещение", "Создание"));

            Action back = CloseWizard;
            MenuBlock next = null;
            switch (_step)
            {
                case WizardStep.Name:
                {
                    menu.Title = "Новый проект";
                    var left = new List<MenuBlock>
                    {
                        MenuBlock.Status("Название проекта"),
                        MenuBlock.Field(_kbText + "|", true),
                        MenuBlock.Button("Очистить", () => _kbText = "", _kbText.Length > 0).WithIcon("close"),
                        MenuBlock.Label("Наведите луч на букву и нажмите триггер. Название можно поменять и потом.")
                    };
                    var keys = new List<MenuBlock>();
                    AddKeys(keys);
                    m.Add(MenuBlock.Columns(MenuBlock.Stack(1f, false, left), MenuBlock.Stack(1.5f, true, keys)));
                    next = MenuBlock.Button("Далее", () =>
                    {
                        _newName = _kbText.Trim();
                        _kbTarget = KeyboardTarget.None;
                        _step = WizardStep.Source;
                    }, _kbText.Trim().Length > 0).As(MenuTone.Primary, "next");
                    break;
                }

                case WizardStep.Source:
                    menu.Title = "Откуда взять помещение?";
                    back = () => { _step = WizardStep.Name; StartKeyboard(KeyboardTarget.NewName, _newName, null); };
                    m.Add(MenuBlock.Row(
                        SourceCard(NewSource.Template, "Шаблон помещения", "Выбрать форму комнаты и задать размеры", "template"),
                        SourceCard(NewSource.Scan, "Сканирование", "Построить комнату, в которой вы стоите", "camera"),
                        SourceCard(NewSource.Bim, "BIM-модель", "Взять готовое помещение здания", "building")));
                    m.Add(MenuBlock.Status("Какая это комната?"));
                    foreach (bool work in new[] { true, false })
                    {
                    var kinds = new List<MenuBlock>();
                    foreach (RoomKind kind in RoomKits.All)
                    {
                        if (RoomKits.IsWork(kind) != work) continue;
                        RoomKind k = kind;
                        kinds.Add(MenuBlock.Button(RoomKits.NameOf(k), () => _newKind = _newKind == k ? (RoomKind?)null : k, true, _newKind == k));
                    }
                    m.Add(MenuBlock.Row(kinds.ToArray()));
                    }
                    m.Add(MenuBlock.Label("От этого зависит, какую мебель предложит кнопка «Удобно». Можно не выбирать и решить потом."));
                    next = MenuBlock.Button("Далее", () => _step = _newSource == NewSource.Scan ? WizardStep.Scan
                        : _newSource == NewSource.Bim ? WizardStep.Bim : WizardStep.Template).As(MenuTone.Primary, "next");
                    break;

                case WizardStep.Template:
                    menu.Title = "Шаблон помещения";
                    back = () => _step = WizardStep.Source;
                    m.Add(MenuBlock.Row(
                        TemplateCard(RoomTemplate.Rectangular, "Прямоугольная комната"),
                        TemplateCard(RoomTemplate.LShaped, "Г-образная комната"),
                        TemplateCard(RoomTemplate.Corridor, "Коридор")));
                    next = MenuBlock.Button("Далее", () => _step = WizardStep.Size).As(MenuTone.Primary, "next");
                    break;

                case WizardStep.Size:
                {
                    menu.Title = "Размеры помещения";
                    back = () => _step = WizardStep.Template;
                    RoomSpec spec = NewRoomSpec();
                    List<string> errors = RoomTemplates.Validate(spec);
                    var sizes = new List<MenuBlock>();
                    AddTemplateControls(sizes);
                    sizes.Add(StepperBlock("Высота", roomHeight, v => roomHeight = v, RoomTemplates.MinHeight, RoomTemplates.MaxHeight, 0.1f));

                    var plan = new List<MenuBlock> { MenuBlock.Status("План помещения") };
                    if (errors.Count > 0) plan.Add(MenuBlock.Status(errors[0]).As(MenuTone.Warning));
                    else
                    {
                        plan.Add(MenuBlock.Image(SizePlan(spec), 270f));
                        plan.Add(MenuBlock.Label("Площадь: " + SpecArea(spec).ToString("0.0") + " м²   ·   Высота: " + roomHeight.ToString("0.0") + " м"));
                    }
                    m.Add(MenuBlock.Columns(MenuBlock.Stack(1f, false, sizes), MenuBlock.Stack(1.35f, true, plan)));
                    next = CreateButton(errors.Count == 0);
                    break;
                }

                case WizardStep.Scan:
                    menu.Title = "Сканирование помещения";
                    back = () => _step = WizardStep.Source;
                    next = CreateButton(AddScanControls(m));
                    break;

                default:
                {
                    menu.Title = "BIM-модель";
                    back = () => _step = WizardStep.Source;
                    var models = new List<MenuBlock>();
                    bool ready = AddBimControls(models);
                    var plan = new List<MenuBlock> { MenuBlock.Status("План помещения") };
                    BimModel selected = SelectedBim();
                    Texture picture;
                    if (selected != null && _bimPlans.TryGetValue(selected.Id, out picture) && picture != null) plan.Add(MenuBlock.Image(picture, 320f));
                    m.Add(MenuBlock.Columns(MenuBlock.Stack(1f, false, models), MenuBlock.Stack(1.35f, true, plan)));
                    next = CreateButton(ready);
                    break;
                }
            }

            if (_step != WizardStep.Name && _status.StartsWith("Не удалось")) menu.Top.Add(MenuBlock.Status(_status).As(MenuTone.Warning));
            var actions = new List<MenuBlock>();
            if (_step != WizardStep.Name) actions.Add(MenuBlock.Button("Назад", back).WithIcon("back").Wide(196f));
            actions.Add(MenuBlock.Button("Отмена", CloseWizard).WithIcon("close").Wide(196f));
            actions.Add(MenuBlock.Empty());
            actions.Add(next.Wide(280f));
            menu.Bottom.Add(MenuBlock.Row(actions.ToArray()));
        }

        private MenuBlock CreateButton(bool enabled)
        {
            return MenuBlock.Button("Создать проект", CreateFromWizard, enabled).As(MenuTone.Primary, "plus");
        }

        private MenuBlock SourceCard(NewSource source, string title, string note, string icon)
        {
            MenuBlock card = MenuBlock.Card(title, note, _newSource == source, () => _newSource = source);
            card.Icon = icon;
            card.Height = 180f;
            return card;
        }

        private MenuBlock TemplateCard(RoomTemplate t, string title)
        {
            MenuBlock card = MenuBlock.Card(title, "", template == t, () => template = t);
            card.Picture = TemplatePlan(t);
            card.Height = 240f;
            return card;
        }

        private static float SpecArea(RoomSpec spec)
        {
            List<PlanPoint> b = RoomTemplates.BuildBoundary(spec);
            float twice = 0f;
            for (int i = 0; i < b.Count; i++)
            {
                PlanPoint q = b[i], w = b[(i + 1) % b.Count];
                twice += q.X * w.Z - w.X * q.Z;
            }
            return Mathf.Abs(twice) * 0.5f;
        }

        // Возвращает true, если проект можно создать.
        private bool AddScanControls(List<MenuBlock> m)
        {
            if (_scanning)
            {
                m.Add(MenuBlock.Status("Сканирую комнату…"));
                m.Add(MenuBlock.Label("Медленно обойдите помещение и посмотрите на все стены, пол и потолок."));
                return false;
            }
            if (CanScanForReal)
            {
                m.Add(MenuBlock.Label("По скану комнаты, в которой вы стоите, построятся стены, пол, потолок, окна, двери и мебель (столы, диваны, шкафы)."));
                MenuBlock fresh = MenuBlock.Card("Сканировать заново", "Обойдите комнату, отметьте стены и мебель, нажмите «Готово»", _wizardNewScan, () => _wizardNewScan = true);
                MenuBlock saved = MenuBlock.Card("Готовый скан шлема", "Возьмётся сохранённый скан. Если его нет, шлем предложит отсканировать", !_wizardNewScan, () => _wizardNewScan = false);
                fresh.Icon = "camera";
                saved.Icon = "save";
                fresh.Height = saved.Height = 220f;
                m.Add(MenuBlock.Row(fresh, saved));
                return true;
            }
            if (SampleAllowed)
            {
                m.Add(MenuBlock.Label("Сканера здесь нет (редактор Unity). Для проверки возьмётся настоящий скан тестовой комнаты: Г-образная комната 10 × 6 м."));
                return true;
            }
            m.Add(MenuBlock.Label("Сканирование доступно в режиме MR после настройки пространства в шлеме (Space Setup)."));
            return false;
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
                    RoomSpec spec = NewRoomSpec();
                    created = TemplateProjectBuilder.CreateFromTemplate(_projects, name, spec);
                }
                _projects.ProjectChanged += Rebuild;
                CloseWizard();
                _pickedId = null;
                _projectList = null;
                OpenProject(created.Id);
                SaveRoomKind();
                OpenTab(TabEdit);
                _status = "Создан проект «" + created.Name + "».";
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                _projects.ProjectChanged += Rebuild;
                _status = "Не удалось создать проект: " + ex.Message;
            }
        }

        private void SaveRoomKind()
        {
            if (!_newKind.HasValue || _projects.Current == null) return;
            _projects.Current.RoomKind = _newKind.Value.ToString();
            _projects.MarkChanged();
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
            CloseWizard();
            _pickedId = null;
            _projectList = null;
            OpenProject(created.Id);
            SaveRoomKind();
            OpenTab(TabEdit);
            _status = "Создан проект «" + created.Name + "»." + (_projects.LastScanBuild != null ? " " + _projects.LastScanBuild.Summary() : "");
        }

        // ---------------------------------------------------------------------
        // Удаление
        // ---------------------------------------------------------------------

        private void DeleteProject(string id)
        {
            _deleteId = null;
            _pickedId = null;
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

        // Экран с полем и клавиатурой: поиск и переименование.
        private void AddKeyboardScreen(MenuModel menu)
        {
            bool variant = _kbTarget == KeyboardTarget.RenameVariant, search = _kbTarget != KeyboardTarget.Rename && !variant;
            menu.Title = _kbTarget == KeyboardTarget.ItemSearch ? "Поиск мебели" : variant ? "Переименовать вариант" : search ? "Поиск проектов" : "Переименовать проект";
            menu.Body.Add(MenuBlock.Field(_kbText + "|", true, search ? "search" : "edit"));
            var keys = new List<MenuBlock>();
            AddKeys(keys);
            menu.Body.Add(MenuBlock.Stack(1f, true, keys));
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Отмена", () => _kbTarget = KeyboardTarget.None).WithIcon("back").Wide(196f),
                MenuBlock.Button("Очистить", () => _kbText = "", _kbText.Length > 0).WithIcon("close").Wide(196f),
                MenuBlock.Empty(),
                MenuBlock.Button(search ? "Найти" : "Готово", FinishKeyboard, search || _kbText.Trim().Length > 0)
                    .As(MenuTone.Primary, search ? "search" : "check").Wide(280f)));
        }

        private void AddKeys(List<MenuBlock> m)
        {
            m.Add(KeyRow(DigitRow));
            foreach (string row in _kbLatin ? LatinRows : CyrillicRows) m.Add(KeyRow(row));
            m.Add(MenuBlock.Row(
                MenuBlock.Button(_kbShift ? "ABC" : "abc", () => _kbShift = !_kbShift, true, _kbShift).Wide(84f),
                MenuBlock.Button(_kbLatin ? "РУС" : "ENG", () => _kbLatin = !_kbLatin).Wide(84f),
                MenuBlock.Button("Пробел", () => Type(" ")),
                MenuBlock.Button("-", () => Type("-")).Wide(64f),
                MenuBlock.Button("", Backspace).WithIcon("erase").Wide(96f)));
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
            if (target == KeyboardTarget.ItemSearch)
            {
                _itemSearch = text;
                _catalogCategory = null;   // ищем во всём каталоге
                return;
            }
            if (target == KeyboardTarget.Search)
            {
                _search = text;
                _pickedId = null;
                return;
            }
            if (text.Length == 0) return;
            if (target == KeyboardTarget.RenameVariant) { RenameVariant(_renameId, text); return; }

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
