// Колонны и закреплённые предметы в меню: подгонка колонны, «Закрепить» / «Открепить», список колонн.
// Правила - в StructureRules и EditorTools.Structure (сборка ProjectData, без Unity).
//
// Список колонн («Настройки проекта») нужен для MR: закреплённая колонна там не рисуется и лучом не выбирается, видна настоящая.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        private const float StructureSizeStep = 0.05f;
        private const float StructureMoveStep = 0.01f;

        private PlacedObject SelectedObject()
        {
            Project p = _projects != null ? _projects.Current : null;
            return p == null || _selection.SelectedId == null ? null : p.Objects.Find(o => o.Id == _selection.SelectedId);
        }

        // Раздел выбранного предмета, если он закреплён или это колонна. false - обычный предмет, рисуется обычный раздел.
        private bool AddFixedSection(List<MenuBlock> m)
        {
            PlacedObject o = SelectedObject();
            if (o == null || (!o.Locked && !StructureRules.IsStructure(o))) return false;
            string id = o.Id;

            if (o.Locked)
            {
                m.Add(MenuBlock.Label("Закреплено на месте: сдвинуть, повернуть и удалить нельзя."));
                m.Add(MenuBlock.Button("Открепить", () => SetObjectLocked(id, false)));
                return true;
            }

            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            if (item != null)
            {
                float w = Mathf.Abs(o.Scale.X) * item.Size.X, d = Mathf.Abs(o.Scale.Z) * item.Size.Z;
                m.Add(MenuBlock.Label("Подгоните под настоящую колонну. Перенести её можно и лучом."));
                m.Add(Stepper("Ширина", w.ToString("0.00") + " м", v => Adjust(id, 0f, 0f, v * StructureSizeStep, 0f, 0f)));
                m.Add(Stepper("Глубина", d.ToString("0.00") + " м", v => Adjust(id, 0f, 0f, 0f, v * StructureSizeStep, 0f)));
                m.Add(Stepper("Сдвиг вдоль ширины", "1 см", v => Adjust(id, v * StructureMoveStep, 0f, 0f, 0f, 0f)));
                m.Add(Stepper("Сдвиг вдоль глубины", "1 см", v => Adjust(id, 0f, v * StructureMoveStep, 0f, 0f, 0f)));
                m.Add(Stepper("Поворот", o.Rotation.Y.ToString("0.#") + "°", v => Adjust(id, 0f, 0f, 0f, 0f, v)));
            }
            m.Add(MenuBlock.Button("Закрепить", () => SetObjectLocked(id, true)));
            m.Add(MenuBlock.Row(
                MenuBlock.Button("Дублировать", DuplicateSelected),
                MenuBlock.Button("Удалить", DeleteSelected).As(MenuTone.Danger, "delete")));
            return true;
        }

        private static MenuBlock Stepper(string title, string value, Action<float> change)
        {
            return MenuBlock.Stepper(title, value, () => change(-1f), () => change(1f));
        }

        private void AddColumnsSection(List<MenuBlock> m)
        {
            Project p = _projects.Current;
            m.Add(MenuBlock.Label("Колонны из скана закреплены сразу. Если скан колонну не нашёл, поставьте её вручную, подгоните в «Свойствах» и закрепите."));
            m.Add(MenuBlock.Button("Поставить колонну", () => AddItem(StructureRules.ColumnCatalogId), p.Rooms.Count > 0));
            int n = 0;
            foreach (PlacedObject o in p.Objects)
            {
                if (!StructureRules.IsStructure(o)) continue;
                n++;
                string id = o.Id;
                bool locked = o.Locked;
                CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
                m.Add(MenuBlock.Label(n + ". " + (item != null ? item.Name : o.CatalogId)
                    + (ScanRoomBuilder.IsFromScan(o) ? " (из скана)" : "")));
                m.Add(MenuBlock.Row(
                    MenuBlock.Button("Выбрать", () => { _selection.Select(id); OpenTab(TabProps); }),
                    MenuBlock.Check("Закреплена", locked, () => SetObjectLocked(id, !locked))));
            }
        }

        private void SetObjectLocked(string id, bool locked)
        {
            if (!ToolsReady()) return;
            Report(_tools.SetLocked(id, locked));
        }

        private void Adjust(string id, float side, float forward, float width, float depth, float yaw)
        {
            if (!ToolsReady()) return;
            Report(_tools.AdjustStructure(id, side, forward, width, depth, yaw));
        }
    }
}
