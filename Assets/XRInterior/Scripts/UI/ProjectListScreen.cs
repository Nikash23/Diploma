using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using XRInterior.Data;

namespace XRInterior.UI
{
    /// <summary>Макет Q-02: список проектов, поиск, Открыть / Переименовать / Удалить.</summary>
    public class ProjectListScreen
    {
        class Card { public string Id; public Button Btn; public GameObject Check; }

        readonly XRMenuManager m;
        readonly RectTransform root;
        RectTransform grid;
        TextMeshProUGUI searchLabel, countLabel;
        Button openBtn, renameBtn, deleteBtn;
        readonly List<Card> cards = new List<Card>();
        string search = "", selectedId;

        public ProjectListScreen(XRMenuManager manager, Transform parent)
        {
            m = manager;
            root = UIF.Rect("ProjectList", parent);
            UIF.Stretch(root);
            UIF.AddV(root.gameObject, 14, 0);
            Build();
            m.Service.Changed += Refresh;
        }

        public void Show() { root.gameObject.SetActive(true); Refresh(); }
        public void Hide() { root.gameObject.SetActive(false); }

        void Build()
        {
            m.BuildHeader(root, "Проекты");

            // строка: Назад + поиск
            var row = UIF.HGroup(root, "SearchRow", 12);
            UIF.Size(row, -1, 48);
            UIF.Btn(row.transform, "←  Назад", BtnStyle.Secondary, m.RequestMainMenu, 140, 48, 20);
            var sb = UIF.Btn(row.transform, "", BtnStyle.Field, OpenSearch, -1, 48, 22);
            UIF.Size(sb, 0, 48, 1);
            searchLabel = sb.GetComponentInChildren<TextMeshProUGUI>();
            searchLabel.alignment = TextAlignmentOptions.MidlineLeft;
            searchLabel.fontStyle = FontStyles.Normal;
            searchLabel.margin = new Vector4(16, 0, 16, 0);

            // прокручиваемая сетка карточек 3 в ряд
            var sv = UIF.Rect("Scroll", root);
            UIF.Size(sv, -1, -1, 0, 1);
            var hit = sv.gameObject.AddComponent<Image>(); hit.color = new Color(0, 0, 0, 0);
            var sr = sv.gameObject.AddComponent<ScrollRect>();
            var vp = UIF.Rect("Viewport", sv); UIF.Stretch(vp); vp.gameObject.AddComponent<RectMask2D>();
            grid = UIF.Rect("Grid", vp);
            grid.anchorMin = new Vector2(0, 1); grid.anchorMax = new Vector2(1, 1);
            grid.pivot = new Vector2(.5f, 1); grid.sizeDelta = Vector2.zero;
            var g = grid.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = new Vector2(308, 170); g.spacing = new Vector2(14, 14);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount; g.constraintCount = 3;
            g.childAlignment = TextAnchor.UpperLeft;
            grid.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.viewport = vp; sr.content = grid; sr.horizontal = false; sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 30f;

            // нижняя панель действий
            var f = UIF.HGroup(root, "Footer", 12);
            UIF.Size(f, -1, 52);
            openBtn = UIF.Btn(f.transform, "Открыть", BtnStyle.Primary, OnOpen, 160, 52, 22);
            renameBtn = UIF.Btn(f.transform, "Переименовать", BtnStyle.Secondary, OnRename, 210, 52, 22);
            deleteBtn = UIF.Btn(f.transform, "Удалить", BtnStyle.DangerSoft, OnDelete, 150, 52, 22);
            UIF.Spacer(f.transform);
            countLabel = UIF.Text(f.transform, "", 18, Theme.Muted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        }

        // ---------- данные ----------
        void Refresh()
        {
            var all = m.Service.GetAll();
            if (selectedId == null || !all.Any(p => p.Id == selectedId))
                selectedId = all.Count > 0 ? all[0].Id : null;
            RebuildGrid(); UpdateFooter(); UpdateSearchLabel();
        }

        bool Matches(ProjectInfo p) =>
            string.IsNullOrEmpty(search) || p.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        void RebuildGrid()
        {
            UIF.Clear(grid); cards.Clear();
            bool any = false;
            foreach (var p in m.Service.GetAll().Where(Matches)) { BuildCard(p); any = true; }
            if (!any)
            {
                var t = UIF.Text(grid, "Ничего не найдено", 22, Theme.Muted);
            }
            ApplySelection();
        }

        void BuildCard(ProjectInfo p)
        {
            var border = UIF.Box(grid, p.Name, Color.white, 16);
            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = border;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(() => { selectedId = p.Id; ApplySelection(); UpdateFooter(); });

            var body = UIF.Box(border.transform, "Body", Theme.Card, 14);
            UIF.Stretch(body.rectTransform, 2, 2, 2, 2); body.raycastTarget = false;

            if (p.Thumbnail == null) p.Thumbnail = UIF.Thumb(p.Id);
            var th = UIF.Rect("Thumb", body.transform);
            var im = th.gameObject.AddComponent<Image>(); im.sprite = p.Thumbnail; im.raycastTarget = false;
            UIF.TopStretch(th, 8, 8, 8, 76);

            var name = UIF.Text(body.transform, p.Name, 22, Theme.Text, FontStyles.Bold);
            UIF.TopStretch(name.rectTransform, 14, 90, 14, 30);

            var date = UIF.Text(body.transform, p.Modified.ToString("dd.MM.yyyy"), 17, Theme.Muted);
            UIF.TopLeft(date.rectTransform, 14, 128, 120, 24);
            var src = UIF.Text(body.transform, Loc.Source(p.Source), 17, Theme.Muted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            UIF.TopStretch(src.rectTransform, 140, 128, 14, 24);

            var check = UIF.Circle(body.transform, "Check", Theme.Accent, 28);
            var cr = check.rectTransform;
            cr.anchorMin = cr.anchorMax = cr.pivot = new Vector2(1, 1);
            cr.anchoredPosition = new Vector2(-16, -16);
            var ct = UIF.Text(check.transform, "√", 18, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            UIF.Stretch(ct.rectTransform);

            cards.Add(new Card { Id = p.Id, Btn = btn, Check = check.gameObject });
        }

        void ApplySelection()
        {
            foreach (var c in cards)
            {
                bool s = c.Id == selectedId;
                var cb = c.Btn.colors;
                cb.normalColor = s ? Theme.Accent : Theme.CardBorder;
                cb.highlightedColor = s ? Theme.Accent : Theme.Hex("5A6A90");
                cb.pressedColor = Theme.AccentDark;
                cb.selectedColor = cb.normalColor;
                cb.colorMultiplier = 1f; cb.fadeDuration = 0.06f;
                c.Btn.colors = cb;
                c.Check.SetActive(s);
            }
        }

        void UpdateFooter()
        {
            bool has = SelectedProject() != null;
            UIF.SetInteractable(openBtn, has);
            UIF.SetInteractable(renameBtn, has);
            UIF.SetInteractable(deleteBtn, has);
            countLabel.text = has ? "Выбран 1 проект" : "Проект не выбран";
        }

        void UpdateSearchLabel()
        {
            bool empty = string.IsNullOrEmpty(search);
            searchLabel.text = empty ? "Поиск проектов" : search;
            searchLabel.color = empty ? Theme.Muted : Theme.Text;
        }

        ProjectInfo SelectedProject() => m.Service.GetAll().FirstOrDefault(p => p.Id == selectedId);

        // ---------- действия ----------
        void OnOpen() { m.OpenProject(SelectedProject()); }

        void OnRename()
        {
            var p = SelectedProject(); if (p == null) return;
            Dialogs.TextInput(m, "Переименовать проект", p.Name, "Сохранить", n => m.Service.Rename(p.Id, n));
        }

        void OnDelete()
        {
            var p = SelectedProject(); if (p == null) return;
            Dialogs.Confirm(m, "Удалить проект?",
                $"Проект «{p.Name}» будет удалён без возможности восстановления.",
                "Это действие нельзя отменить.", "Удалить", () => m.Service.Delete(p.Id));
        }

        void OpenSearch()
        {
            Dialogs.TextInput(m, "Поиск проектов", search, "Найти", v => { search = v; Refresh(); },
                allowEmpty: true, placeholder: "Название проекта");
        }
    }
}
