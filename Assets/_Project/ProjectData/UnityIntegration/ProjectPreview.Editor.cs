// Экраны редактора (Figma, Q-10 … Q-18, Q-20): каталог, карточка предмета, свойства выбранного, материалы, слои,
// группы, варианты и шаги привязки. Слева - колонка разделов, сверху - «Проекты», «Отменить», «Повторить».
// Здесь только описание блоков меню; сами действия - в остальных частях ProjectPreview и в EditorTools.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const string TabMaterials = "materials";
        private const string TabGroups = "groups";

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
            menu.Page = _tab + (_tab == TabAdd && _itemDetails ? "/item" : "");
            menu.Title = p.Name;
            menu.Subtitle = (mixedReality ? "MR" : "VR") + (ui.ActiveVariantName.Length > 0 ? " · " + ui.ActiveVariantName : "") + SaveMark();

            menu.Rail.Add(TabButton(TabEdit, "Правка", "select"));
            menu.Rail.Add(TabButton(TabAdd, "Каталог", "catalog"));
            menu.Rail.Add(TabButton(TabMaterials, "Материалы", "materials"));
            menu.Rail.Add(TabButton(TabLayers, "Слои", "layers"));
            menu.Rail.Add(TabButton(TabGroups, "Группы", "group"));
            menu.Rail.Add(TabButton(TabVariants, "Варианты", "variants"));
            menu.Rail.Add(TabButton(TabMeasure, "Измерить", "measure"));
            menu.Rail.Add(TabButton(TabProject, "Ещё", "settings"));

            List<MenuBlock> top = menu.Top;
            top.Add(MenuBlock.Row(
                TabButton(TabProjects, "Проекты", "open"),
                MenuBlock.Button("Отменить", UndoAction, ui.CanUndo).WithIcon("undo"),
                MenuBlock.Button("Повторить", RedoAction, ui.CanRedo).WithIcon("redo")));
            if (_status.Length > 0) top.Add(MenuBlock.Status("» " + _status).As(MenuTone.Message));
            if (mixedReality && RoomBinding != null && !RoomBinding.Bound)
                top.Add(MenuBlock.Status("Привязка к комнате: " + RoomBinding.Status).As(MenuTone.Warning));
            if (ConfirmPending)
            {
                top.Add(MenuBlock.Status("Внимание: " + _confirmText).As(MenuTone.Warning));
                top.Add(MenuBlock.Row(MenuBlock.Button("Оставить здесь", KeepHere), MenuBlock.Button("Вернуть", PutBack)));
            }
            if (_measure.Active && _tab != TabMeasure)
                top.Add(MenuBlock.Button("Идёт измерение. Выключить", ToggleMeasure, true, true).WithIcon("measure"));

            switch (_tab)
            {
                case TabAdd: AddCatalogPage(menu, ui); break;
                case TabMaterials: AddMaterialsPage(menu, ui); break;
                case TabLayers: AddLayersPage(menu.Body); break;
                case TabGroups: AddGroupsPage(menu, ui); break;
                case TabVariants: AddVariantsPage(menu, ui); break;
                case TabMeasure: AddMeasurePage(menu); break;
                case TabProject: AddMorePage(menu.Body, ui); break;
                default: AddEditPage(menu, ui); break;
            }
        }

        // ---------------------------------------------------------------------
        // Правка (Q-13, Q-17)
        // ---------------------------------------------------------------------

        private void AddEditPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            switch (ui.Kind)
            {
                case SelectionKind.Object: AddObjectProperties(menu, ui); break;
                case SelectionKind.Wall: AddWallProperties(menu, ui); break;
                case SelectionKind.Floor:
                case SelectionKind.Ceiling:
                    m.Add(Title(ui.SelectionLabel));
                    AddMaterialLine(m, ui);
                    break;
                default:
                    m.Add(Title("Ничего не выбрано"));
                    m.Add(MenuBlock.Label("Наведите луч на предмет, стену, пол или потолок и нажмите триггер. Или выберите кнопками ниже."));
                    break;
            }

            m.Add(MenuBlock.Space());
            if (AddHeader(m, "snap", "Шаг сетки и поворота")) AddSnapControls(m);
            if (AddHeader(m, "pick", "Выбрать кнопками"))
            {
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("← Предмет", () => SelectCycle(SelectionKind.Object, -1)),
                    MenuBlock.Button("Предмет →", () => SelectCycle(SelectionKind.Object, 1))));
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("← Стена", () => SelectCycle(SelectionKind.Wall, -1)),
                    MenuBlock.Button("Стена →", () => SelectCycle(SelectionKind.Wall, 1))));
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Пол", SelectFloor, ui.HasRoom, ui.Kind == SelectionKind.Floor),
                    MenuBlock.Button("Потолок", SelectCeiling, ui.HasRoom, ui.Kind == SelectionKind.Ceiling),
                    MenuBlock.Button("Снять выбор", _selection.Clear, ui.Kind != SelectionKind.None)));
            }
        }

        private void AddObjectProperties(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            Project p = _projects.Current;
            PlacedObject o = SelectedObject();
            if (o == null) return;
            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            int group = GroupRules.Members(p, o.Id).Count;

            m.Add(Title(item != null ? item.Name : o.CatalogId));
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
                m.Add(Stepper("Влево / вправо", Num(o.Position.X) + " м", v => MoveSelected(v * step, 0f)));
                m.Add(Stepper("Назад / вперёд", Num(o.Position.Z) + " м", v => MoveSelected(0f, v * step)));
                m.Add(Stepper("Поворот", Num(o.Rotation.Y, "0.#") + "°", v => RotateSelected(v * _snapSteps.RotationStepDegrees)));
            }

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

            m.Add(Title(ui.WallIsMain ? "Основная стена" : "Перегородка"));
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
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Окно", () => AddOpeningToSelected(OpeningType.Window)).WithIcon("window"),
                MenuBlock.Button("Дверь", () => AddOpeningToSelected(OpeningType.Door)).WithIcon("plus")));
            AddMaterialLine(m, ui);
            if (!ui.WallIsMain)
                menu.Bottom.Add(MenuBlock.Row(MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
        }

        private void AddMaterialLine(List<MenuBlock> m, UiState ui)
        {
            if (ui.Swatches.Count == 0) return;
            m.Add(MenuBlock.ColorLine(ui.SelectionColor, "Материал: " + ui.SelectionMaterialText, () => OpenTab(TabMaterials)));
        }

        private void AddSnapControls(List<MenuBlock> m)
        {
            m.Add(MenuBlock.Label("Шаг сетки, м. Действует на луч и на кнопки «−» и «+»."));
            var grid = new List<MenuBlock>();
            foreach (float value in GridSteps)
            {
                float v = value;
                grid.Add(MenuBlock.Button(Num(v), () => _snapSteps.PositionStep = v, true, Mathf.Abs(_snapSteps.PositionStep - v) < 0.001f));
            }
            m.Add(MenuBlock.Row(grid.ToArray()));
            m.Add(MenuBlock.Label("Шаг поворота"));
            var angles = new List<MenuBlock>();
            foreach (float value in AngleSteps)
            {
                float v = value;
                angles.Add(MenuBlock.Button(v.ToString("0") + "°", () => _snapSteps.RotationStepDegrees = v, true, Mathf.Abs(_snapSteps.RotationStepDegrees - v) < 0.1f));
            }
            m.Add(MenuBlock.Row(angles.ToArray()));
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
                card.Height = 100f;
                cards.Add(card);
            }
            if (cards.Count == 0) m.Add(MenuBlock.Label("Ничего не нашлось."));
            AddCells(m, cards, 2);
            m.Add(MenuBlock.Button("Добавить перегородку", AddPartitionAction, ui.HasRoom).WithIcon("wall"));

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
            m.Add(Title("Слои"));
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
        // Группы (Q-20)
        // ---------------------------------------------------------------------

        private void AddGroupsPage(MenuModel menu, UiState ui)
        {
            List<MenuBlock> m = menu.Body;
            Project p = _projects.Current;
            string selected = ui.Kind == SelectionKind.Object ? _selection.SelectedId : null;
            int groupSize = selected != null ? GroupRules.Members(p, selected).Count : 0;
            bool grouped = groupSize >= GroupRules.MinMembers;
            bool marked = selected != null && _groupPicker.Contains(selected);

            m.Add(Title("Отмечено предметов: " + _groupPicker.Count));
            m.Add(MenuBlock.Label("Выберите предмет лучом и отметьте его, потом следующий. Когда отмечены все, нажмите «Сгруппировать»: они будут двигаться вместе."));
            m.Add(MenuBlock.Info("Выбран сейчас", selected != null ? ObjectName(p, selected) : "нет"));
            m.Add(MenuBlock.Button(marked ? "Снять отметку" : "Отметить выбранный", ToggleMarkSelected, selected != null, marked)
                .WithIcon(marked ? "minus" : "check"));
            foreach (string id in _groupPicker.Ids) m.Add(MenuBlock.Label("•  " + ObjectName(p, id)));
            m.Add(MenuBlock.Button("Снять все отметки", ClearMarks, _groupPicker.Count > 0).WithIcon("close"));
            m.Add(MenuBlock.Space());
            m.Add(MenuBlock.Info("Групп в проекте", GroupRules.CountGroups(p).ToString()));
            if (grouped) m.Add(MenuBlock.Info("Выбранный предмет", "в группе из " + groupSize));
            m.Add(MenuBlock.Label("Предметы, которые висят на стене, в группы не входят."));

            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Сгруппировать", GroupMarked, _groupPicker.Count >= GroupRules.MinMembers).As(MenuTone.Primary, "group"),
                MenuBlock.Button("Разгруппировать", UngroupSelected, grouped).WithIcon("ungroup")));
        }

        private string ObjectName(Project p, string objectId)
        {
            PlacedObject o = p.Objects.Find(x => x.Id == objectId);
            CatalogItem item = o != null && _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            return item != null ? item.Name : "предмет";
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
            m.Add(Title("Варианты планировки"));
            bool mayDraw = true;
            foreach (VariantUi v in ui.Variants)
            {
                string id = v.Id;
                MenuBlock card = MenuBlock.Card(v.Name, "Предметов: " + v.Objects + (v.Active ? " · открыт" : ""), v.Active,
                    () => { if (_projects.Current.ActiveVariantId != id) SwitchVariant(id); });
                card.Picture = VariantPicture(p, VariantRules.Find(p, id), v.Active, ref mayDraw);
                card.Icon = "variants";
                card.Height = 124f;
                m.Add(card);
            }
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Копия открытого", () => CreateVariant(true)).WithIcon("duplicate"),
                MenuBlock.Button("Пустой", () => CreateVariant(false)).WithIcon("plus")));
            m.Add(MenuBlock.Label("Варианты отличаются расстановкой мебели. Стены, окна, двери и материалы общие. Нажмите на вариант, чтобы открыть его."));
            menu.Bottom.Add(MenuBlock.Row(
                MenuBlock.Button("Удалить открытый вариант", DeleteActiveVariant, ui.Variants.Count > 1).As(MenuTone.Danger, "delete")));
        }

        // План варианта: у открытого - нынешняя расстановка, у остальных - сохранённая в варианте.
        private Texture VariantPicture(Project p, Variant v, bool active, ref bool mayDraw)
        {
            if (v == null) return null;
            List<PlacedObject> objects = p.Objects;
            if (!active)
            {
                objects = new List<PlacedObject>();
                foreach (ObjectState s in v.ObjectStates)
                {
                    if (!s.Present) continue;
                    PlacedObject source = p.Objects.Find(o => o.Id == s.ObjectId) ?? p.InactiveObjects.Find(o => o.Id == s.ObjectId);
                    if (source != null)
                        objects.Add(new PlacedObject { CatalogId = source.CatalogId, Position = s.Position, Rotation = s.Rotation, Scale = s.Scale });
                }
            }

            long key = objects.Count * 31L + p.Walls.Count * 7L + p.Openings.Count;
            foreach (PlacedObject o in objects)
                key = key * 31L + Mathf.RoundToInt(o.Position.X * 100f) * 73L + Mathf.RoundToInt(o.Position.Z * 100f) * 19L + Mathf.RoundToInt(o.Rotation.Y);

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
            m.Add(Title("Измерение"));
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
