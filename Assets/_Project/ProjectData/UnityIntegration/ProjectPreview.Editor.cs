// Экраны редактора (Figma, Q-10 … Q-18, Q-20). Обычно на виду одна полоска с главными кнопками (Bar), она раскрывается
// в полную раскладку, как в Figma: сверху строка с названием, VR/MR, отменой,
// главным меню и сохранением; слева шесть инструментов; справа разделы; открытый раздел - отдельное окно справа.
// Снизу полоска: сообщение и действия с выбранным предметом, стеной или группой.
// Здесь только описание блоков меню; сами действия - в остальных частях ProjectPreview и в EditorTools.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string TabProps = "props";
        private const string TabMaterials = "materials";
        private const string TabWalls = "walls";
        private const string TabOpenings = "openings";
        private const string TabLight = "light";

        private const string ToolSelect = "select";
        private const string ToolMove = "move";
        private const string ToolRotate = "rotate";
        private const string ToolMeasure = "measure";
        private const string ToolWall = "wall";
        private const string ToolOpening = "opening";
        private string _tool = ToolSelect;

        private const float MessageSeconds = 7f;   // сколько держится сообщение внизу
        private string _shownStatus = "";
        private float _statusUntil;

        // Шаг сетки и поворота (Q-17). Один и тот же объект получает EditorTools, поэтому шаг действует и на луч, и на кнопки.
        private readonly SnapSettings _snapSteps = new SnapSettings();
        private static readonly float[] GridSteps = { 0.05f, 0.10f, 0.25f, 0.50f };
        private static readonly float[] AngleSteps = { 15f, 30f, 45f };

        private static string Num(float v, string format = "0.00") { return v.ToString(format).Replace('.', ','); }

        private static void AddCells(List<MenuBlock> m, List<MenuBlock> cells, int perRow)
        {
            for (int start = 0; start < cells.Count; start += perRow)
            {
                var row = new List<MenuBlock>();
                for (int i = start; i < start + perRow; i++) row.Add(i < cells.Count ? cells[i] : MenuBlock.Empty());
                m.Add(MenuBlock.Row(row.ToArray()));
            }
        }

        private void BuildEditorScreen(MenuModel menu, UiState ui)
        {
            Project p = _projects.Current;
            menu.Arc = true;
            menu.Page = _tab + (_tab == TabAdd && _itemDetails ? "/item" : "");
            menu.Title = p.Name;
            menu.Subtitle = (ui.ActiveVariantName.Length > 0 ? ui.ActiveVariantName : "Проект") + SaveMark();

            menu.Modes.Add(MenuBlock.Button("VR", () => SwitchMode(false), true, !mixedReality).Wide(76f));
            menu.Modes.Add(MenuBlock.Button("MR", () => SwitchMode(true), true, mixedReality).Wide(76f));
            menu.Head.Add(IconButton("undo", "Отменить", UndoAction, ui.CanUndo));
            menu.Head.Add(IconButton("redo", "Повторить", RedoAction, ui.CanRedo));
            menu.Head.Add(MenuBlock.Button("Главное меню", () => OpenTab(TabProjects)).WithIcon("home").Wide(240f));
            menu.Head.Add(MenuBlock.Button("Сохранить", SaveFromMenu).WithIcon("save").Wide(196f));

            menu.Tools.Add(ToolButton(ToolSelect, "Выбрать", "select"));
            menu.Tools.Add(ToolButton(ToolMove, "Двигать", "move"));
            menu.Tools.Add(ToolButton(ToolRotate, "Вращать", "rotate_l"));
            menu.Tools.Add(ToolButton(ToolMeasure, "Измерить", "measure"));
            menu.Tools.Add(ToolButton(ToolWall, "Стена", "wall"));
            menu.Tools.Add(ToolButton(ToolOpening, "Проём", "window"));

            menu.Sections.Add(SectionButton(TabAdd, "Каталог", "catalog"));
            menu.Sections.Add(SectionButton(TabProps, "Свойства", "settings"));
            menu.Sections.Add(SectionButton(TabMaterials, "Материалы", "materials"));
            menu.Sections.Add(SectionButton(TabLayers, "Слои", "layers"));
            menu.Sections.Add(SectionButton(TabLight, "Свет", "light"));
            menu.Sections.Add(SectionButton(TabVariants, "Варианты", "variants"));

            // Свёрнутая полоска: только то, что нужно чаще всего. Остальное - в раскрытом виде.
            menu.Bar.AddRange(menu.Sections);
            menu.Bar.Add(MenuBlock.Button("Измерить", () => PickTool(_measure.Active ? ToolSelect : ToolMeasure), true, _measure.Active).WithIcon("measure"));
            menu.Bar.Add(MenuBlock.Button("Отменить", UndoAction, ui.CanUndo).WithIcon("undo"));
            menu.Bar.Add(MenuBlock.Button("Повторить", RedoAction, ui.CanRedo).WithIcon("redo"));

            menu.ClosePage = () => OpenTab(TabEdit);
            switch (_tab)
            {
                case TabAdd: menu.PageTitle = "Каталог"; AddCatalogPage(menu, ui); break;
                case TabProps: AddPropertiesPage(menu, ui); break;
                case TabMaterials: menu.PageTitle = "Материалы"; AddMaterialsPage(menu, ui); break;
                case TabLayers: menu.PageTitle = "Слои"; AddLayersPage(menu.Body); break;
                case TabLight: menu.PageTitle = "Освещение"; AddLightPage(menu); break;
                case TabVariants: menu.PageTitle = "Варианты"; AddVariantsPage(menu, ui); break;
                case TabMeasure: menu.PageTitle = "Измерение"; AddMeasurePage(menu); break;
                case TabWalls: menu.PageTitle = "Стены"; AddWallsPage(menu, ui); break;
                case TabOpenings: menu.PageTitle = "Окна и двери"; AddOpeningsPage(menu, ui); break;
                case TabProject: menu.PageTitle = "Настройки проекта"; AddMorePage(menu.Body, ui); break;
            }
            AddStrip(menu.Strip, ui);
        }

        private static MenuBlock IconButton(string icon, string name, Action action, bool enabled = true)
        {
            MenuBlock b = MenuBlock.Button("", action, enabled).WithIcon(icon).Wide(68f);
            b.Note = name;   // подпись для экранного меню и Console
            return b;
        }

        private MenuBlock SectionButton(string tab, string title, string icon)
        {
            string t = tab;
            return MenuBlock.Button(title, () => OpenTab(_tab == t ? TabEdit : t), true, _tab == tab).WithIcon(icon);   // повторное нажатие закрывает
        }

        private MenuBlock ToolButton(string tool, string title, string icon)
        {
            string t = tool;
            return MenuBlock.Button(title, () => PickTool(t), true, _tool == tool).WithIcon(icon);
        }

        private void PickTool(string tool)
        {
            if (tool != ToolMeasure && _measure.Active) ToggleMeasure();   // выбран другой инструмент - измерение закончено
            switch (tool)
            {
                case ToolMove:
                case ToolRotate: OpenTab(TabProps); break;
                case ToolMeasure:
                    OpenTab(TabMeasure);
                    if (!_measure.Active) ToggleMeasure();
                    break;
                case ToolWall: OpenTab(TabWalls); break;
                case ToolOpening: OpenTab(TabOpenings); break;
                default: OpenTab(TabEdit); break;
            }
            _tool = tool;
        }

        private void SaveFromMenu()
        {
            bool dirty = _projects.IsDirty;
            _status = "";
            SaveNow();
            if (_status.Length == 0) _status = dirty ? "Проект сохранён." : "Всё уже сохранено: проект сохраняется сам после каждого изменения.";
        }

        // ---------------------------------------------------------------------
        // Полоска снизу: сообщение, вопрос, действия с выбранным
        // ---------------------------------------------------------------------

        private void AddStrip(List<MenuBlock> m, UiState ui)
        {
            if (_status != _shownStatus)
            {
                _shownStatus = _status;
                _statusUntil = Time.unscaledTime + MessageSeconds;
            }
            if (_status.Length > 0 && Time.unscaledTime < _statusUntil) m.Add(MenuBlock.Status("» " + _status).As(MenuTone.Message));
            if (mixedReality && RoomBinding != null && !RoomBinding.Bound)
                m.Add(MenuBlock.Status("Привязка к комнате: " + RoomBinding.Status).As(MenuTone.Warning));
            if (ConfirmPending)
            {
                m.Add(MenuBlock.Status("Внимание: " + _confirmText).As(MenuTone.Warning));
                m.Add(MenuBlock.Row(MenuBlock.Button("Оставить здесь", KeepHere), MenuBlock.Button("Вернуть", PutBack)));
                return;
            }
            if (_measure.Active)
            {
                if (_tab != TabMeasure)
                    m.Add(MenuBlock.Row(MenuBlock.Label("Идёт измерение: луч ставит точки.").Wide(1f),
                        MenuBlock.Button("Закончить", () => PickTool(ToolSelect)).WithIcon("close").Wide(200f)));
                return;
            }
            if (_groupPicker.Count > 0) { AddGroupStrip(m, ui); return; }

            Opening opening = SelectedOpening();
            if (opening != null) { AddOpeningStrip(m, opening); return; }

            switch (ui.Kind)
            {
                case SelectionKind.Object: if (_tab != TabProps) AddObjectStrip(m, ui); break;
                case SelectionKind.Wall:
                    if (_tab == TabWalls || _tab == TabOpenings || _tab == TabProps) break;
                    m.Add(MenuBlock.Row(
                        MenuBlock.Label(ui.WallIsMain ? "Основная стена" : "Перегородка").Wide(1f),
                        MenuBlock.Button("Материал", () => OpenTab(TabMaterials)).WithIcon("materials").Wide(190f),
                        MenuBlock.Button("Окно или дверь", () => OpenTab(TabOpenings)).WithIcon("window").Wide(250f),
                        IconButton("close", "Снять выбор", _selection.Clear)));
                    break;
                case SelectionKind.Floor:
                case SelectionKind.Ceiling:
                    if (_tab == TabMaterials) break;
                    m.Add(MenuBlock.Row(
                        MenuBlock.Label(ui.SelectionLabel).Wide(1f),
                        MenuBlock.Button("Материал", () => OpenTab(TabMaterials)).WithIcon("materials").Wide(190f),
                        IconButton("close", "Снять выбор", _selection.Clear)));
                    break;
            }
        }

        private void AddObjectStrip(List<MenuBlock> m, UiState ui)
        {
            PlacedObject o = SelectedObject();
            if (o == null) return;
            string id = o.Id;
            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            string name = item != null ? item.Name : o.CatalogId;
            int group = GroupRules.Members(_projects.Current, id).Count;
            bool grouped = group >= GroupRules.MinMembers;

            var row = new List<MenuBlock> { MenuBlock.Label(grouped ? name + " · группа из " + group : name).Wide(1f) };
            if (o.Locked)
                row.Add(MenuBlock.Button("Открепить", () => SetObjectLocked(id, false)).WithIcon("unlock").Wide(200f));
            else
            {
                float angle = _snapSteps.RotationStepDegrees;
                string text = angle.ToString("0") + "°";
                if (grouped) row.Add(MenuBlock.Button("Разгруппировать", UngroupSelected).WithIcon("ungroup").Wide(250f));
                else if (!ui.IsWallItem && !StructureRules.IsStructure(o)) row.Add(MenuBlock.Button("Ещё", StartCollecting).WithIcon("plus").Wide(128f));
                if (!ui.IsWallItem)
                {
                    row.Add(MenuBlock.Button(text, () => RotateSelected(-angle)).WithIcon("rotate_l").Wide(112f));
                    row.Add(MenuBlock.Button(text, () => RotateSelected(angle)).WithIcon("rotate_r").Wide(112f));
                }
                if (LightingRules.IsLamp(o, _catalog))
                {
                    MenuBlock lamp = IconButton("light", o.LightOff ? "Включить" : "Выключить", () => SwitchLamps(new[] { id }, SelectedObject() != null && SelectedObject().LightOff));
                    lamp.On = !o.LightOff;
                    row.Add(lamp);
                }
                row.Add(IconButton("duplicate", "Дублировать", DuplicateSelected));
                row.Add(IconButton("lock", "Закрепить на месте", () => SetObjectLocked(id, true)));
                MenuBlock delete = IconButton("delete", "Удалить", DeleteSelected);
                delete.Tone = MenuTone.Danger;
                row.Add(delete);
            }
            m.Add(MenuBlock.Row(row.ToArray()));
        }

        private void AddGroupStrip(List<MenuBlock> m, UiState ui)
        {
            int count = _groupPicker.Count;
            bool marked = ui.Kind == SelectionKind.Object && _groupPicker.Contains(_selection.SelectedId);
            m.Add(MenuBlock.Row(
                MenuBlock.Label("Отмечено: " + count).Wide(1f),
                MenuBlock.Button("Сгруппировать", GroupMarked, count >= GroupRules.MinMembers).As(MenuTone.Primary, "group").Wide(250f),
                MenuBlock.Button("Убрать этот", UnmarkSelected, marked).WithIcon("minus").Wide(210f),
                MenuBlock.Button("Снять все", ClearMarks).WithIcon("close").Wide(180f)));
            if (count < GroupRules.MinMembers) m.Add(MenuBlock.Label("Выберите лучом остальные предметы. Предметы на стене в группы не входят."));
        }

        // ---------------------------------------------------------------------
        // Свойства выбранного (Q-13, Q-17)
        // ---------------------------------------------------------------------

        private void AddPropertiesPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            menu.PageTitle = "Свойства";
            switch (ui.Kind)
            {
                case SelectionKind.Object: AddObjectProperties(menu, ui); break;
                case SelectionKind.Wall: AddWallProperties(menu, ui); break;
                case SelectionKind.Floor:
                case SelectionKind.Ceiling:
                    menu.PageTitle = ui.SelectionLabel;
                    AddMaterialLine(m, ui);
                    break;
                default:
                    m.Add(MenuBlock.Label("Ничего не выбрано. Наведите луч на предмет, стену, пол или потолок и нажмите триггер. Или выберите кнопками ниже."));
                    AddSnapControls(m);
                    break;
            }

            m.Add(MenuBlock.Space());
            if (!AddHeader(m, "pick", "Выбрать кнопками")) return;
            m.Add(MenuBlock.Row(
                MenuBlock.Button("← Предмет", () => SelectCycle(SelectionKind.Object, -1)),
                MenuBlock.Button("Предмет →", () => SelectCycle(SelectionKind.Object, 1))));
            AddWallPicker(m);
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Пол", SelectFloor, ui.HasRoom, ui.Kind == SelectionKind.Floor),
                MenuBlock.Button("Потолок", SelectCeiling, ui.HasRoom, ui.Kind == SelectionKind.Ceiling),
                MenuBlock.Button("Снять выбор", _selection.Clear, ui.Kind != SelectionKind.None)));
        }

        private void AddWallPicker(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Row(
                MenuBlock.Button("← Стена", () => SelectCycle(SelectionKind.Wall, -1)),
                MenuBlock.Button("Стена →", () => SelectCycle(SelectionKind.Wall, 1))));
        }

        // Значение и две кнопки под ним, как поля X, Y, Z в Figma.
        private static MenuBlock Axis(string title, string value, Action<float> change)
        {
            return MenuBlock.Stack(1f, true, new List<MenuBlock>
            {
                MenuBlock.Label(title),
                Title(value),
                MenuBlock.Row(
                    MenuBlock.Button("", () => change(-1f)).WithIcon("minus"),
                    MenuBlock.Button("", () => change(1f)).WithIcon("plus"))
            });
        }

        private void AddObjectProperties(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            Project p = _projects.Current;
            PlacedObject o = SelectedObject();
            if (o == null) return;
            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            int group = GroupRules.Members(p, o.Id).Count;

            menu.PageTitle = item != null ? item.Name : o.CatalogId;
            m.Add(MenuBlock.Label("Состояние: " + (o.State == ElementState.Existing ? "существующее" : "проектируемое")
                + " · слой «" + LayerIds.NameOf(o.Layer) + "»"
                + (group >= GroupRules.MinMembers ? " · в группе из " + group : "")));

            if (AddFixedSection(m)) return;   // колонна или закреплённый предмет

            float step = _snapSteps.PositionStep;
            if (ui.IsWallItem)
            {
                float floor = p.Rooms.Count > 0 ? p.Rooms[0].Elevation : 0f;
                m.Add(Stepper("Вдоль стены", "шаг " + Num(step) + " м", v => SlideSelected(v * step)));
                m.Add(Stepper("Высота над полом", Num(o.Position.Y - floor) + " м", v => RaiseSelected(v * step)));
            }
            else
            {
                m.Add(MenuBlock.Columns(
                    Axis("Вбок", Num(o.Position.X) + " м", v => MoveSelected(v * step, 0f)),
                    Axis("Вперёд", Num(o.Position.Z) + " м", v => MoveSelected(0f, v * step)),
                    Axis("Поворот", Num(o.Rotation.Y, "0.#") + "°", v => RotateSelected(v * _snapSteps.RotationStepDegrees))));
            }
            AddSnapControls(m);

            AddMaterialLine(m, ui);
            string id = o.Id;
            m.Add(MenuBlock.Button("Закрепить на месте", () => SetObjectLocked(id, true)).WithIcon("lock"));
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Дублировать", DuplicateSelected).WithIcon("duplicate"),
                MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
        }

        private void AddWallProperties(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            Wall w = _projects.Current.Walls.Find(x => x.Id == _selection.SelectedId);
            if (w == null) return;

            if (_tab == TabProps) menu.PageTitle = ui.WallIsMain ? "Основная стена" : "Перегородка";
            else m.Add(Title(ui.WallIsMain ? "Основная стена" : "Перегородка"));
            if (ui.WallIsMain)
            {
                m.Add(MenuBlock.Label("Её можно покрасить и добавить окно или дверь. Двигать и удалять нельзя."));
                m.Add(MenuBlock.Info("Длина", Num(WallRules.Length(w)) + " м"));
                m.Add(MenuBlock.Info("Толщина", Num(w.Thickness) + " м"));
            }
            else
            {
                float step = _snapSteps.PositionStep;
                m.Add(Stepper("Влево / вправо", Num((w.A.X + w.B.X) * 0.5f) + " м", v => MoveSelected(v * step, 0f)));
                m.Add(Stepper("Назад / вперёд", Num((w.A.Z + w.B.Z) * 0.5f) + " м", v => MoveSelected(0f, v * step)));
                m.Add(Stepper("Длина", Num(WallRules.Length(w)) + " м", v => ResizeSelected(v * EditorTools.LengthStep, 0f)));
                m.Add(Stepper("Толщина", Num(w.Thickness) + " м", v => ResizeSelected(0f, v * EditorTools.ThicknessStep)));
                m.Add(Stepper("Поворот", "по 90°", v => RotateSelected(v * EditorTools.WallRotationStep)));
            }
            m.Add(MenuBlock.Button("Окна и двери", () => OpenTab(TabOpenings)).WithIcon("window"));
            AddMaterialLine(m, ui);
            if (!ui.WallIsMain)
                menu.Bottom.Add(MenuBlock.Row(MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
        }

        // ---------------------------------------------------------------------
        // Инструменты «Стена» и «Проём»
        // ---------------------------------------------------------------------

        private void AddWallsPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            menu.Top.Add(MenuBlock.Button("Добавить перегородку", AddPartitionAction, ui.HasRoom).As(MenuTone.Primary, "plus"));
            AddWallPicker(menu.Top);
            if (ui.Kind == SelectionKind.Wall) { AddWallProperties(menu, ui); return; }
            m.Add(MenuBlock.Label("Выберите стену лучом или кнопками. Перегородку можно двигать, поворачивать и менять её размер, основную стену - покрасить."));
        }

        private void AddOpeningsPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            bool wall = ui.Kind == SelectionKind.Wall;
            AddWallPicker(menu.Top);
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Добавить окно", () => AddOpeningToSelected(OpeningType.Window), wall).As(wall ? MenuTone.Primary : MenuTone.Normal, "window"),
                MenuBlock.Button("Добавить дверь", () => AddOpeningToSelected(OpeningType.Door), wall).As(wall ? MenuTone.Primary : MenuTone.Normal, "plus")));
            if (!wall)
            {
                m.Add(MenuBlock.Label("Выберите стену лучом или кнопками выше: на ней появится окно или дверь."));
                return;
            }

            m.Add(Title(ui.WallIsMain ? "Основная стена" : "Перегородка"));
            List<Opening> openings = WallRules.OpeningsOf(_projects.Current, _selection.SelectedId);
            if (openings.Count == 0) m.Add(MenuBlock.Label("Окон и дверей на этой стене пока нет."));
            float step = Mathf.Max(0.05f, _snapSteps.PositionStep);
            foreach (Opening opening in openings)
            {
                Opening o = opening;
                MenuBlock delete = IconButton("delete", "Удалить", () => RemoveOpening(o));
                delete.Tone = MenuTone.Danger;
                var row = new List<MenuBlock>
                {
                    MenuBlock.Label((o.Type == OpeningType.Door ? "Дверь " : "Окно ") + Num(o.Width) + "×" + Num(o.Height)).Wide(1f)
                };
                if (OpeningLook.CanOpen(o)) row.Add(OpenButton(o, 156f));
                row.Add(IconButton("back", "Сдвинуть к началу стены", () => ShiftOpening(o, -step)));
                row.Add(IconButton("next", "Сдвинуть к концу стены", () => ShiftOpening(o, step)));
                row.Add(delete);
                m.Add(MenuBlock.Plate(row.ToArray()));
            }
            if (openings.Count > 0) m.Add(MenuBlock.Label("Окно или дверь можно взять лучом и провести вдоль стены. Стрелки двигают на " + Num(step) + " м."));
        }

        private void AddMaterialLine(List<MenuBlock> m, UiState ui)
        {
            if (ui.Swatches.Count == 0) return;
            m.Add(MenuBlock.ColorLine(ui.SelectionColor, "Материал: " + ui.SelectionMaterialText, () => OpenTab(TabMaterials)));
        }

        // Шаг сетки и поворота. Действует и на луч, и на кнопки «−» и «+».
        private void AddSnapControls(List<MenuBlock> m)
        {
            var grid = new List<MenuBlock> { MenuBlock.Label("Шаг, см").Wide(1f) };
            foreach (float value in GridSteps)
            {
                float v = value;
                grid.Add(MenuBlock.Button(Mathf.RoundToInt(v * 100f).ToString(), () => _snapSteps.PositionStep = v, true,
                    Mathf.Abs(_snapSteps.PositionStep - v) < 0.001f).Wide(92f));
            }
            var angles = new List<MenuBlock> { MenuBlock.Label("Шаг поворота").Wide(1f) };
            foreach (float value in AngleSteps)
            {
                float v = value;
                angles.Add(MenuBlock.Button(v.ToString("0") + "°", () => _snapSteps.RotationStepDegrees = v, true,
                    Mathf.Abs(_snapSteps.RotationStepDegrees - v) < 0.1f).Wide(92f));
            }
            if (_tool != ToolRotate) m.Add(MenuBlock.Row(grid.ToArray()));
            m.Add(MenuBlock.Row(angles.ToArray()));
            if (_tool == ToolRotate) m.Add(MenuBlock.Row(grid.ToArray()));
        }

        // ---------------------------------------------------------------------
        // Каталог и карточка предмета (Q-11, Q-12)
        // ---------------------------------------------------------------------

        private string _catalogCategory;     // null - все
        private string _itemSearch = "";
        private string _pickedItem;
        private string _pickedMaterial;      // материал, с которым поставить предмет; null - обычный
        private bool _itemDetails;

        private static string SizeText(CatalogItem item)
        {
            return Mathf.RoundToInt(item.Size.X * 100f) + "×" + Mathf.RoundToInt(item.Size.Z * 100f) + "×" + Mathf.RoundToInt(item.Size.Y * 100f) + " см";
        }

        private void PickItem(string id)
        {
            if (_pickedItem != id) _pickedMaterial = null;
            _pickedItem = id;
        }

        private void AddCatalogPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            if (_catalog == null)
            {
                m.Add(MenuBlock.Label("Каталог не загружен."));
                return;
            }
            bool mayShoot = true;
            CatalogItem picked = _pickedItem != null ? _catalog.GetItem(_pickedItem) : null;
            if (_itemDetails && picked != null) { AddItemDetails(menu, picked); return; }
            _itemDetails = false;

            var found = new List<CatalogItem>();
            foreach (CatalogItem item in _catalog.Search(null, _catalogCategory))
            {
                if (item.Id == StructureRules.InnerWallCatalogId) continue;   // только из скана; вручную - «Перегородка»
                if (_itemSearch.Length > 0 && item.Name.IndexOf(_itemSearch, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                found.Add(item);
            }

            var search = new List<MenuBlock>
            {
                MenuBlock.Button(_itemSearch.Length > 0 ? "Поиск: " + _itemSearch : "Поиск мебели",
                    () => StartKeyboard(KeyboardTarget.ItemSearch, _itemSearch, null)).WithIcon("search")
            };
            if (_itemSearch.Length > 0) search.Add(MenuBlock.Button("Сбросить", () => _itemSearch = "").WithIcon("close").Wide(180f));
            menu.Top.Add(MenuBlock.Row(search.ToArray()));

            var categories = new List<MenuBlock> { MenuBlock.Button("Все", () => _catalogCategory = null, true, _catalogCategory == null) };
            foreach (CatalogCategory c in _catalog.GetCategories())
            {
                string id = c.Id;
                categories.Add(MenuBlock.Button(c.Name, () => _catalogCategory = id, true, _catalogCategory == id));
            }
            AddCells(m, categories, 4);

            var cards = new List<MenuBlock>();
            foreach (CatalogItem item in found)
            {
                string id = item.Id;
                MenuBlock card = MenuBlock.Card(item.Name, SizeText(item), id == _pickedItem, () => PickItem(id));
                card.Picture = ItemPictures.Get(item, ref mayShoot);
                card.Icon = "catalog";
                card.Height = 176f;
                cards.Add(card);
            }
            if (cards.Count == 0) m.Add(MenuBlock.Label("Ничего не нашлось."));
            AddCells(m, cards, 3);

            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Подробнее", () => _itemDetails = true, picked != null).WithIcon("search"),
                MenuBlock.Button("Разместить", PlacePicked, picked != null).As(MenuTone.Primary, "place")));
        }

        private void AddItemDetails(MenuModel menu, CatalogItem item)
        {
            bool mayShoot = true;
            string category = item.CategoryId;
            foreach (CatalogCategory c in _catalog.GetCategories()) if (c.Id == item.CategoryId) category = c.Name;

            Texture picture = ItemPictures.Get(item, ref mayShoot);
            var left = new List<MenuBlock>();
            if (picture != null) left.Add(MenuBlock.Image(picture, 300f));
            else left.Add(MenuBlock.Label("Картинки модели пока нет."));

            var right = new List<MenuBlock>
            {
                Title(item.Name),
                MenuBlock.Label("Категория: " + category),
                MenuBlock.Info("Ш × Г × В", SizeText(item)),
                MenuBlock.Info("Размещение", item.Placement == PlacementRule.Wall ? "На стену"
                    : item.Placement == PlacementRule.Ceiling ? "На потолок" : item.Placement == PlacementRule.Floor ? "На пол" : "Любое")
            };
            menu.Body.Add(MenuBlock.Columns(MenuBlock.Stack(1f, false, left), MenuBlock.Stack(1.15f, false, right)));

            var materials = new List<MenuBlock>();
            if (item.AllowedMaterialIds != null)
            {
                foreach (string id in item.AllowedMaterialIds)
                {
                    MaterialInfo info = _catalog.GetMaterial(id);
                    if (info == null) continue;
                    string materialId = id;
                    materials.Add(MaterialCell(id, info.Name, _pickedMaterial == id,
                        () => _pickedMaterial = _pickedMaterial == materialId ? null : materialId));
                }
            }
            if (materials.Count > 0)
            {
                menu.Body.Add(Title("Допустимые материалы"));
                AddCells(menu.Body, materials, 4);
            }

            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Закрыть", () => _itemDetails = false).WithIcon("close"),
                MenuBlock.Button("Разместить", PlacePicked).As(MenuTone.Primary, "place")));
        }

        private void PlacePicked()
        {
            string id = _pickedItem;
            if (id == null) return;
            int before = _projects.Current.Objects.Count;
            AddItem(id);
            if (_projects.Current.Objects.Count > before) OpenTab(TabEdit);   // предмет поставлен - каталог больше не закрывает комнату
            // Есть вопрос «оставить или вернуть» - материал не трогаем: он бы снял вопрос.
            if (_projects.Current.Objects.Count == before || _pickedMaterial == null || ConfirmPending) return;
            PlacedObject added = SelectedObject();
            if (added == null || added.CatalogId != id) return;
            _commands.Execute(new SetMaterialCommand(added.Id, MaterialSlots.Surface, _pickedMaterial, _catalog));
        }

        // ---------------------------------------------------------------------
        // Материалы (Q-14)
        // ---------------------------------------------------------------------

        private static MenuBlock MaterialCell(string materialId, string name, bool on, Action action)
        {
            Color tint = MaterialColor(materialId);
            Texture picture = null;
            Material material = ContentLibrary.GetMaterial(materialId);
            if (material != null && material.HasProperty("_BaseMap"))
            {
                picture = material.GetTexture("_BaseMap");
                if (picture != null && material.HasProperty("_BaseColor")) tint = material.GetColor("_BaseColor");
            }
            tint.a = 1f;
            MenuBlock cell = MenuBlock.Swatch(tint, name.Replace(" (текстура)", ""), on, action);
            cell.Picture = picture;
            cell.Height = 124f;
            return cell;
        }

        private void AddMaterialsPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            menu.Top.Add(MenuBlock.Row(
                MenuBlock.Button("Пол", SelectFloor, ui.HasRoom, ui.Kind == SelectionKind.Floor),
                MenuBlock.Button("Стена", () => SelectCycle(SelectionKind.Wall, 1), true, ui.Kind == SelectionKind.Wall),
                MenuBlock.Button("Потолок", SelectCeiling, ui.HasRoom, ui.Kind == SelectionKind.Ceiling),
                MenuBlock.Button("Предмет", () => SelectCycle(SelectionKind.Object, 1), true, ui.Kind == SelectionKind.Object)));

            if (ui.Kind == SelectionKind.None)
            {
                m.Add(MenuBlock.Label("Выберите, что красить: кнопкой выше или лучом. Повторное нажатие «Стена» или «Предмет» переходит к следующему."));
                return;
            }
            m.Add(Title(ui.SelectionLabel));
            if (ui.Swatches.Count == 0)
            {
                m.Add(MenuBlock.Label("Для этого элемента материал менять нельзя (в каталоге нет допустимых)."));
                return;
            }
            if (ui.Kind == SelectionKind.Wall && ui.WallInRoom)
                m.Add(MenuBlock.Check("На все стены комнаты сразу", _wallsAll, () => _wallsAll = !_wallsAll));

            var cells = new List<MenuBlock>();
            foreach (SwatchUi s in ui.Swatches)
            {
                string id = s.Id;
                cells.Add(MaterialCell(id, s.Name, s.Current, () => ApplyMaterial(id)));
            }
            AddCells(m, cells, 4);
            menu.Bottom.Add(MenuBlock.Row(MenuBlock.Button("Сбросить к обычному", ResetMaterial, ui.CanResetMaterial).WithIcon("undo")));
        }

        // ---------------------------------------------------------------------
        // Слои (Q-15)
        // ---------------------------------------------------------------------

        private void AddLayersPage(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            foreach (string layer in LayerRules.ListLayers(p))
            {
                string id = layer;
                bool visible = LayerRules.IsVisible(p, id);
                bool locked = LayerRules.IsLocked(p, id);
                string state = (visible ? "" : " · скрыт") + (locked ? " · заблокирован" : "");
                m.Add(MenuBlock.Plate(
                    MenuBlock.Label(LayerIds.NameOf(id) + "  (" + LayerRules.CountElements(p, id) + ")" + state).Wide(1f),
                    MenuBlock.Button("", () => SetLayerVisible(id, !visible), true, !visible).WithIcon(visible ? "eye" : "eye_off").Wide(76f),
                    MenuBlock.Button("", () => SetLayerLocked(id, !locked), true, locked).WithIcon(locked ? "lock" : "unlock").Wide(76f)));
            }
            m.Add(MenuBlock.Label("Глаз - показать или скрыть слой. Замок - слой виден, но его нельзя случайно выбрать и изменить."));
        }

        // ---------------------------------------------------------------------
        // Варианты планировки (Q-16)
        // ---------------------------------------------------------------------

        private sealed class VariantPlan { public long Key; public Texture2D Picture; }
        private readonly Dictionary<string, VariantPlan> _variantPlans = new Dictionary<string, VariantPlan>();

        private void AddVariantsPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            Project p = _projects.Current;
            AddLayoutBlock(m);
            m.Add(MenuBlock.Space());
            m.Add(Title("Варианты планировки"));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Копия открытого", () => CreateVariant(true)).WithIcon("duplicate"),
                MenuBlock.Button("Пустой", () => CreateVariant(false)).WithIcon("plus")));
            bool mayDraw = true;
            foreach (VariantUi v in ui.Variants)
            {
                string id = v.Id;
                MenuBlock card = MenuBlock.Card(v.Name, "Элементов мебели: " + v.Objects + (v.Active ? " · открыт" : ""), v.Active,
                    () => { if (_projects.Current.ActiveVariantId != id) SwitchVariant(id); });
                card.Picture = VariantPicture(p, VariantRules.Find(p, id), ref mayDraw);
                card.Icon = "variants";
                card.Height = 124f;
                m.Add(card);
            }
            m.Add(MenuBlock.Label("У каждого варианта своя мебель и свои материалы стен, пола и потолка. Сами стены, окна и двери общие. Нажмите на вариант, чтобы открыть его."));
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Переименовать", () => StartKeyboard(KeyboardTarget.RenameVariant, ui.ActiveVariantName, _projects.Current.ActiveVariantId), ui.Variants.Count > 0).WithIcon("edit"),
                MenuBlock.Button("Удалить", () => _deleteVariantId = _projects.Current.ActiveVariantId, ui.Variants.Count > 1)
                    .As(MenuTone.Danger, "delete")));
            AskDeleteVariant(menu, p);
        }

        private void RenameVariant(string id, string name)
        {
            Project p = _projects.Current;
            Variant v = VariantRules.Find(p, id);
            if (v == null || v.Name == name) return;
            if (p.Variants.Exists(x => x.Id != id && x.Name == name)) { _status = "Вариант «" + name + "» уже есть. Выберите другое название."; return; }
            _commands.Execute(new RenameVariantCommand(id, name));
            _status = "Вариант переименован: «" + name + "».";
        }

        // Сколько мебели в варианте: без колонн и светильников.
        private int FurnitureCount(Project p, Variant v)
        {
            int count = 0;
            foreach (PlacedObject o in PlanPicture.ObjectsOf(p, v)) if (!StructureRules.IsStructure(o) && !LightingRules.IsLamp(o, _catalog)) count++;
            return count;
        }

        private string _deleteVariantId;   // какой вариант просят удалить, ждём ответа

        private void AskDeleteVariant(MenuModel menu, Project p)
        {
            if (_deleteVariantId == null) return;
            Variant v = VariantRules.Find(p, _deleteVariantId);
            if (v == null || p.ActiveVariantId != _deleteVariantId) { _deleteVariantId = null; return; }   // уже открыт другой
            menu.Dialog.Add(MenuBlock.Status("Точно удалить вариант?"));
            menu.Dialog.Add(MenuBlock.Label("«" + v.Name + "» пропадёт вместе со своей расстановкой. Остальные варианты останутся. Удаление можно вернуть кнопкой «Отменить» в меню."));
            menu.Dialog.Add(MenuBlock.Row(
                MenuBlock.Button("Оставить", () => _deleteVariantId = null).WithIcon("close"),
                MenuBlock.Button("Удалить", () => { _deleteVariantId = null; DeleteActiveVariant(); }).As(MenuTone.Danger, "delete")));
        }

        private Texture VariantPicture(Project p, Variant v, ref bool mayDraw)
        {
            if (v == null) return null;
            List<PlacedObject> objects = PlanPicture.ObjectsOf(p, v);
            long key = PlanPicture.KeyOf(p, objects);

            VariantPlan plan;
            _variantPlans.TryGetValue(v.Id, out plan);
            if ((plan == null || plan.Key != key) && mayDraw)
            {
                mayDraw = false;
                if (plan != null) Retire(plan.Picture);
                plan = new VariantPlan { Key = key, Picture = PlanPicture.Draw(p.Rooms, p.Walls, p.Openings, objects, _catalog, 340, 200) };
                _variantPlans[v.Id] = plan;
            }
            return plan != null ? plan.Picture : null;
        }

        // ---------------------------------------------------------------------
        // Измерение (Q-18)
        // ---------------------------------------------------------------------

        private void AddMeasurePage(MenuModel menu)
        {
            List<MenuBlock> m = menu.Body;
            m.Add(MenuBlock.Button(_measure.Active ? "Закончить измерение" : "Новое измерение", ToggleMeasure, true, _measure.Active)
                .As(_measure.Active ? MenuTone.Normal : MenuTone.Primary, _measure.Active ? "close" : "plus"));
            m.Add(MenuBlock.Label(_measure.Active
                ? _measure.Hint() + " Пока идёт измерение, луч не выбирает и не двигает предметы."
                : "Включите и поставьте лучом две точки: на полу, стене, потолке или предмете."));
            if (_measure.Last != null) m.Add(MenuBlock.Info("Расстояние", _measure.Last.Describe()));
            for (int i = _measure.History.Count - 2, shown = 0; i >= 0 && shown < 3; i--, shown++)
                m.Add(MenuBlock.Info("Раньше", Measurement.Format(_measure.History[i].Distance)));
            m.Add(MenuBlock.Check("Притягивать к углам комнаты", _measure.SnapToCorners, () => _measure.SnapToCorners = !_measure.SnapToCorners));

            Project p = _projects.Current;
            RoomDimensions d = p.Rooms.Count > 0 ? RoomDimensions.Compute(p, p.Rooms[0]) : null;
            if (d != null)
            {
                m.Add(MenuBlock.Space());
                m.Add(Title("Размеры комнаты"));
                m.Add(MenuBlock.Info("Ширина", Num(d.Width) + " м"));
                m.Add(MenuBlock.Info("Глубина", Num(d.Depth) + " м"));
                m.Add(MenuBlock.Info("Высота", Num(d.Height) + " м"));
                m.Add(MenuBlock.Info("Площадь пола", Measurement.FormatArea(d.FloorArea)));
                m.Add(MenuBlock.Info("Периметр", Measurement.Format(d.Perimeter)));
                m.Add(MenuBlock.Info("Объём", Num(d.Volume, "0.0") + " м³"));
                m.Add(MenuBlock.Label("Размеры в чистоте, от стены до стены."));
            }
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Убрать точку", _measure.CancelPoint, _measure.FirstPoint != null).WithIcon("undo"),
                MenuBlock.Button("Очистить", _measure.Clear, _measure.Last != null || _measure.FirstPoint != null).WithIcon("close")));
        }

        // ---------------------------------------------------------------------
        // Ещё
        // ---------------------------------------------------------------------

        private void AddMorePage(List<MenuBlock> m, UiState ui)
        {
            if (AddHeader(m, "mr", "Режим MR")) AddMixedRealitySection(m);
            if (AddHeader(m, "scan", "Помещение по скану")) AddScanSection(m);
            if (AddHeader(m, "columns", "Колонны")) AddColumnsSection(m);
            if (AddHeader(m, "room", "Потолок"))
                m.Add(MenuBlock.Check("Показывать потолок", showCeiling, ToggleCeiling));
            if (AddHeader(m, "exchange", "Обмен с телефоном (Android)")) AddExchangeSection(m);
            // «Реальный стол» - имитация для проверки без шлема: только в редакторе и только пока A не подключила
            // настоящую проверку реальности (ExternalReality). В шлеме заглушку не показываем.
            if (Application.isEditor && ExternalReality == null && AddHeader(m, "reality", "Имитация реального стола (только в редакторе)"))
            {
                m.Add(MenuBlock.Button(_fakeReality ? "Убрать «реальный стол»" : "Показать «реальный стол»", ToggleReality));
                m.Add(MenuBlock.Label("Предмет, который пересекается с «реальным столом», становится красным (как и при пересечении со стеной или другим предметом)."));
            }

            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Button("Сохранить и открыть заново", ReopenFromDisk).WithIcon("save"));
            m.Add(MenuBlock.Label("Источник: " + SourceTitle(_projects.Current.Source) + " · стен " + ui.Walls + " · предметов " + ui.Objects + " · действий в истории " + ui.UndoCount));
            m.Add(MenuBlock.Label(EditorVersion + (_tools != null && _tools.BlockOnReality ? " · запрет ставить в реальные предметы включён" : "")));
        }
    }
}
