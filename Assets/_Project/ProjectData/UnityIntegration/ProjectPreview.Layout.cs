// «Расставить мебель» на странице «Варианты»: режимы «Максимум» и «Удобно» в шлеме (FR-004, FR-105).
// Комната, двери и окна берутся из проекта, мебель - из готового набора по типу комнаты или из любого проекта. Считает RoomLayout в фоне, чтобы картинка в шлеме
// не замирала. Готовая расстановка становится новым вариантом планировки, прежние не меняются, «Отменить» работает.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string LayoutSource = "google_lab";

        private const string LayoutSourceName = "Тест";

        private const string SourceTest = "test", SourceKit = "kit:";

        private string _sourceId;              // откуда мебель: набор (kit:Class), тестовый кабинет, id проекта; null - набор по типу комнаты
        private string _sourceName = "";
        private string _sourceFor;             // для какого открытого проекта это выбрано
        private List<MaterialOverride> _layoutColors;   // материалы мебели из другого проекта
        private bool _sourceOpen;              // раскрыт список, откуда брать мебель
        private bool? _layoutAvoid;            // обходить настоящую мебель; null - человек не выбирал: в MR да, в VR нет
        private Task<LayoutResult> _layoutRun;
        private LayoutTask _layoutTask;
        private Project _layoutProject;
        private bool _layoutComfort, _layoutKeepReal;
        private string _layoutFrom, _layoutTitle;
        private int _layoutUndo;
        private string _layoutUndoName;

        private List<LayoutVariant> _layoutFound;   // что нашлось в последний раз и что из этого показано
        private int _layoutIndex;
        private ArrangeRoomCommand _layoutShown;
        private string _layoutNote;                 // почему не получилось

        private void AddLayoutBlock(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            if (p.Rooms.Count == 0) return;
            if (_layoutProject != null && _layoutProject != p) ForgetLayout();
            bool busy = _layoutRun != null, shown = LayoutOnScreen();
            m.Add(Title("Расставить мебель"));
            AddSourcePicker(m, p, busy);
            m.Add(MenuBlock.Row(
                Outlined(TwoLines("Удобно", "ко всему есть проход", () => StartLayout(true), !busy, MenuTone.Normal)),
                TwoLines("Максимум", "больше мебели", () => StartLayout(false), !busy, MenuTone.Normal)));
            if (RoomLayout.HasRealFurniture(p))
            {
                bool avoid = LayoutAvoids();
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Обходить мою мебель", () => _layoutAvoid = true, !busy, avoid),
                    MenuBlock.Button("Комната пустая", () => _layoutAvoid = false, !busy, !avoid)));
            }

            if (busy) m.Add(MenuBlock.Status("Считаю расстановку" + new string('.', 1 + (int)(Time.unscaledTime * 2f) % 3)));
            else if (_layoutNote != null) m.Add(MenuBlock.Status(_layoutNote));
            else if (shown) AddLayoutResult(m);
            else m.Add(MenuBlock.Label("«Максимум» - как можно больше мебели. «Удобно» - меньше, зато ко всему есть проход. Получится новый вариант."));
        }

        private void AddLayoutResult(List<MenuBlock> m)
        {
            LayoutVariant v = _layoutFound[_layoutIndex];
            RoomKind? kit = _layoutTask.Kit;
            if (kit.HasValue)
            {
                m.Add(MenuBlock.Info("Элементов мебели", v.Fit.Items.Count.ToString()));
                int desks = v.CountOf(_layoutTask, "table_lecture_01");
                if (desks > 0) m.Add(MenuBlock.Info("Мест за партами", desks.ToString()));
            }
            else m.Add(MenuBlock.Info("Вошло элементов мебели", v.Fit.Items.Count + " из " + _layoutTask.Items.Count));
            if (v.Report != null && !kit.HasValue)
            {
                m.Add(MenuBlock.Info("Рабочих мест", v.Report.Workplaces
                    + (v.Report.Unreachable > 0 ? ", без прохода " + v.Report.Unreachable : "")));
                if (v.Report.NarrowestPassage > 0f)
                    m.Add(MenuBlock.Info("Самый узкий проход", v.Report.IsWide ? "шире 2 м"
                        : Mathf.RoundToInt(v.Report.NarrowestPassage * 100f) + " см"));
            }
            if (_layoutFound.Count > 1)
                m.Add(MenuBlock.Button("Другая расстановка (" + (_layoutIndex + 1) + " из " + _layoutFound.Count + ")", NextLayout).WithIcon("next"));
        }

        // Голубая рамка: главный из двух режимов.
        private static MenuBlock Outlined(MenuBlock b)
        {
            b.Ring = true;
            return b;
        }

        private static MenuBlock TwoLines(string text, string note, Action action, bool enabled, MenuTone tone)
        {
            MenuBlock b = MenuBlock.Button(text, action, enabled).As(tone);
            b.Note = note;
            return b;
        }

        // ---------- откуда мебель ----------

        private void AddSourcePicker(List<MenuBlock> m, Project p, bool busy)
        {
            if (_sourceFor != p.Id) { _sourceFor = p.Id; PickSource(null, null); _sourceOpen = false; }
            bool gone = _sourceId != null && _sourceId != p.Id && _sourceId != SourceTest && !_sourceId.StartsWith(SourceKit)
                && !new List<ProjectInfo>(ProjectListCached()).Exists(i => i.Id == _sourceId);
            if (_sourceId == null || gone) PickKit(RoomKits.KindOf(p));   // проект с мебелью удалили - снова набор
            m.Add(MenuBlock.Button("Мебель: " + _sourceName, () => _sourceOpen = !_sourceOpen, !busy, _sourceOpen).As(MenuTone.Primary, "open"));
            if (!_sourceOpen) return;
            m.Add(MenuBlock.Label("Готовые наборы. У каждой комнаты свои правила, мебели столько, сколько нужно по размеру."));
            foreach (bool work in new[] { true, false })
            {
                m.Add(MenuBlock.Label(work ? "Для работы и учёбы" : "Для дома"));
                var kits = new List<MenuBlock>();
                foreach (RoomKind kind in RoomKits.All)
                {
                    if (RoomKits.IsWork(kind) != work) continue;
                    RoomKind k = kind;
                    MenuBlock b = TwoLines(RoomKits.NameOf(k), RoomKits.About(k), () => { PickKit(k); _sourceOpen = false; }, !busy, MenuTone.Normal);
                    b.On = _sourceId == SourceKit + k;
                    kits.Add(b);
                }
                AddCells(m, kits, 2);
            }
            m.Add(MenuBlock.Label("Или мебель из проекта"));
            m.Add(MenuBlock.Button("Тест (пример кабинета)", () => PickSource(SourceTest, LayoutSourceName), !busy, _sourceId == SourceTest));
            m.Add(MenuBlock.Button("Этот проект, открытый вариант", () => PickSource(p.Id, p.Name), !busy, _sourceId == p.Id));
            foreach (ProjectInfo info in ProjectListCached())
            {
                string id = info.Id, name = info.Name;
                if (id != p.Id) m.Add(MenuBlock.Button(name, () => PickSource(id, name), !busy, _sourceId == id));
            }
        }

        private void PickKit(RoomKind kind)
        {
            _sourceId = SourceKit + kind;
            _sourceName = RoomKits.NameOf(kind);
            _layoutNote = null;
        }

        private void PickSource(string id, string name)
        {
            _sourceId = id;
            _sourceName = name;
            _sourceOpen = false;
            _layoutNote = null;
        }

        private RoomKind? PickedKit()
        {
            RoomKind kind;
            return _sourceId != null && _sourceId.StartsWith(SourceKit) && Enum.TryParse(_sourceId.Substring(SourceKit.Length), out kind) ? kind : (RoomKind?)null;
        }

        // Мебель и комната, из которой она взята. Чужой проект только читаем с диска, он не открывается и не меняется.
        private bool LoadSource(Project open, out List<PlacedObject> objects, out Room room)
        {
            objects = null;
            room = null;
            _layoutColors = null;
            if (_sourceId == SourceTest)
            {
                BimModel lab = BimModels().Find(b => b.Id == LayoutSource) ?? SelectedBim();
                if (lab == null) { _layoutNote = "В приложении нет тестового кабинета."; return false; }
                ScanBuildResult built = BimProjectBuilder.Build(lab, _catalog);
                objects = built.Objects;
                room = built.Room;
                return true;
            }
            Project from = open;
            bool own = _sourceId == open.Id;
            if (!own)
            {
                try { from = _storage.Read(_sourceId); }
                catch (Exception ex)
                {
                    Debug.LogWarning("[B] проект с мебелью не прочитан: " + ex);
                    _layoutNote = "Не удалось прочитать проект «" + _sourceName + "».";
                    return false;
                }
            }
            if (from.Rooms.Count == 0) { _layoutNote = "В проекте «" + _sourceName + "» нет комнаты."; return false; }
            room = from.Rooms[0];
            _layoutColors = new List<MaterialOverride>(from.MaterialOverrides);
            // В своём проекте мебель из скана - настоящая, её не переставишь. Из чужого берём и её, кроме безымянных коробок.
            objects = from.Objects.FindAll(o => o.CatalogId != ScanRoomBuilder.ScanObjectCatalogId && !(own && ScanRoomBuilder.IsFromScan(o))
                && !LightingRules.IsLamp(o, _catalog));
            if (objects.Exists(o => { CatalogItem i = _catalog.GetItem(o.CatalogId); return i != null && i.Placement == PlacementRule.Floor && !StructureRules.IsStructure(o); })) return true;
            _layoutNote = own ? "В открытом варианте нет мебели, которую можно переставить." : "В проекте «" + _sourceName + "» нет мебели.";
            return false;
        }

        private bool LayoutAvoids() { return _layoutAvoid ?? mixedReality; }

        // Открыт именно тот вариант, который мы сделали последним.
        private bool LayoutOnScreen()
        {
            return _layoutShown != null && _layoutFound != null && _projects.Current.ActiveVariantId == _layoutShown.VariantId;
        }

        private void StartLayout(bool comfort)
        {
            if (!ToolsReady() || _layoutRun != null) return;
            bool avoid = LayoutAvoids();
            // Ещё раз та же кнопка, а на экране её расстановка: добавляем следующую новым вариантом («Тест · Удобно 2»).
            if (LayoutOnScreen() && LayoutUntouched() && _layoutComfort == comfort && _layoutKeepReal == avoid && _layoutFrom == _sourceId)
            {
                if (_layoutFound.Count < 2) { _status = "Других расстановок для этой комнаты не нашлось."; return; }
                _layoutIndex = (_layoutIndex + 1) % _layoutFound.Count;
                ShowLayout();
                return;
            }

            ForgetLayout();
            Project p = _projects.Current;
            _layoutProject = p;
            LayoutTask task;
            RoomKind? kit = PickedKit();
            if (kit.HasValue)
            {
                _layoutColors = null;
                task = RoomLayout.PrepareKit(p, _catalog, kit.Value, avoid);
            }
            else
            {
                List<PlacedObject> objects;
                Room room;
                if (!LoadSource(p, out objects, out room)) return;
                task = RoomLayout.Prepare(p, _catalog, objects, room, avoid);
            }
            if (task.Problem != null) { _layoutNote = task.Problem; return; }
            if (comfort && task.Door == null)
            {
                _layoutNote = "«Удобно» считает проходы от двери, а её в комнате нет. Добавьте дверь: «Окна и двери».";
                return;
            }
            _layoutTask = task;
            _layoutComfort = comfort;
            _layoutKeepReal = avoid;
            _layoutFrom = _sourceId;
            _layoutTitle = _sourceName + " · " + (comfort ? "Удобно" : "Максимум");
            _layoutUndo = _commands.UndoCount;
            _layoutUndoName = _commands.NextUndoName;
            _layoutRun = Task.Run(() => RoomLayout.Run(task, !comfort, comfort));
        }

        private void TickLayout()
        {
            if (_layoutRun == null || !_layoutRun.IsCompleted) return;
            _pending.Enqueue(FinishLayout);
        }

        private void FinishLayout()
        {
            Task<LayoutResult> run = _layoutRun;
            if (run == null) return;
            _layoutRun = null;
            if (run.IsFaulted)
            {
                Debug.LogException(run.Exception);
                _layoutNote = "Не удалось посчитать расстановку.";
                return;
            }
            if (_projects.Current != _layoutProject) { ForgetLayout(); return; }   // уже открыт другой проект
            if (_commands.UndoCount != _layoutUndo || _commands.NextUndoName != _layoutUndoName)
            {
                _layoutNote = "Пока шёл расчёт, комната изменилась. Нажмите ещё раз.";
                return;
            }
            List<LayoutVariant> found = _layoutComfort ? run.Result.Comfort : run.Result.Max;
            if (found.Count == 0)
            {
                _layoutNote = !_layoutKeepReal || !RoomLayout.HasRealFurniture(_layoutProject) ? "В эту комнату ничего не поместилось."
                    : "Между вашей мебелью ничего не поместилось. Попробуйте «Комната пустая».";
                return;
            }
            _layoutFound = found;
            _layoutIndex = 0;
            ShowLayout();
        }

        private void NextLayout()
        {
            if (!LayoutOnScreen()) return;
            // Расстановку не трогали - заменяем её следующей. Успели подвинуть - оставляем, следующая станет новым вариантом.
            if (LayoutUntouched()) _commands.Undo();
            _layoutIndex = (_layoutIndex + 1) % _layoutFound.Count;
            ShowLayout();
        }

        private bool LayoutUntouched()
        {
            return _commands.UndoCount == _layoutUndo && _commands.NextUndoName == _layoutShown.Name;
        }

        private void ShowLayout()
        {
            LayoutVariant v = _layoutFound[_layoutIndex];
            List<MaterialOverride> colors;
            List<PlacedObject> objects = RoomLayout.Objects(_layoutTask, v, _layoutColors, out colors);
            var command = new ArrangeRoomCommand(objects, _layoutKeepReal, _layoutTitle, RoomLayout.Hanging(_projects.Current, _catalog, v), colors);
            _commands.Execute(command);
            _layoutShown = command;
            _layoutUndo = _commands.UndoCount;
            _selection.Refresh(_projects.Current);
            _status = "Расставлено элементов мебели: " + v.Fit.Items.Count + ". Это новый вариант, прежние не изменились.";
        }

        private void ForgetLayout()
        {
            _layoutRun = null;
            _layoutProject = null;
            _layoutTask = null;
            _layoutFound = null;
            _layoutShown = null;
            _layoutNote = null;
        }
    }
}
