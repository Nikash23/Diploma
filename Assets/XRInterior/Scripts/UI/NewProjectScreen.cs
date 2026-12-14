using TMPro;
using UnityEngine;
using UnityEngine.UI;
using XRInterior.Data;

namespace XRInterior.UI
{
    /// <summary>Макеты Q-04 / Q-05: мастер создания проекта, 3 шага.</summary>
    public class NewProjectScreen
    {
        static readonly string[] Buildings =
            { "Учебный корпус A", "Учебный корпус B", "Лабораторный корпус", "Административное здание" };

        readonly XRMenuManager m;
        readonly RectTransform root;
        string projectName = "";
        int bld, step = 1;
        LengthUnits units = LengthUnits.Meters;
        ProjectSource source = ProjectSource.Template;
        Button nextBtn;

        public NewProjectScreen(XRMenuManager manager, Transform parent)
        {
            m = manager;
            root = UIF.Rect("NewProject", parent);
            UIF.Stretch(root);
            UIF.AddV(root.gameObject, 14, 0);
            root.gameObject.SetActive(false);
        }

        public void Open()
        {
            projectName = ""; bld = 0; step = 1; units = LengthUnits.Meters; source = ProjectSource.Template;
            root.gameObject.SetActive(true);
            Rebuild();
        }
        public void Hide() { root.gameObject.SetActive(false); }

        void Rebuild()
        {
            UIF.Clear(root);
            m.BuildHeader(root, step == 2 ? "Откуда взять помещение?" : "Новый проект");
            BuildStepper(root);
            if (step == 1) BuildStep1(root);
            else if (step == 2) BuildStep2(root);
            else BuildStep3(root);
            BuildFooter(root);
            RefreshNext();
        }

        // ---------- общие части ----------
        void BuildStepper(Transform parent)
        {
            var h = UIF.HGroup(parent, "Stepper", 10);
            UIF.Size(h, -1, 34);
            string[] names = { "Параметры", "Помещение", "Создание" };
            for (int i = 1; i <= 3; i++)
            {
                bool done = i < step, active = i == step;
                var c = UIF.Circle(h.transform, "Dot" + i, (done || active) ? Theme.Accent : Theme.Hex("2C354B"), 30);
                var n = UIF.Text(c.transform, done ? "√" : i.ToString(), 18, Theme.Text, FontStyles.Bold, TextAlignmentOptions.Center);
                UIF.Stretch(n.rectTransform);
                UIF.Text(h.transform, names[i - 1], 20, (done || active) ? Theme.Text : Theme.Muted);
                if (i < 3)
                {
                    var line = UIF.Box(h.transform, "Line", Theme.CardBorder, 1);
                    UIF.Size(line, 0, 2, 1);
                }
            }
        }

        void BuildFooter(Transform parent)
        {
            var f = UIF.HGroup(parent, "Footer", 12);
            UIF.Size(f, -1, 52);
            UIF.Btn(f.transform, "←  Назад", BtnStyle.Secondary, Back, 140, 52, 22);
            UIF.Spacer(f.transform);
            nextBtn = UIF.Btn(f.transform, step == 3 ? "Создать проект" : "Далее  →", BtnStyle.Primary, Next,
                step == 3 ? 240 : 150, 52, 22);
        }

        void RefreshNext() { if (nextBtn != null) UIF.SetInteractable(nextBtn, step != 1 || !string.IsNullOrWhiteSpace(projectName)); }

        void Back()
        {
            if (step == 1) m.ShowList(); else { step--; Rebuild(); }
        }

        void Next()
        {
            if (step < 3) { step++; Rebuild(); return; }
            var p = m.Service.Create(projectName.Trim(), Buildings[bld], units, source);
            Hide();
            m.ShowList();
            m.OpenProject(p); // MR-проекту потребитель событий запустит сканирование по p.Source
        }

        static TextMeshProUGUI Label(Transform parent, string s)
        {
            var t = UIF.Text(parent, s, 20, Theme.Text);
            UIF.Size(t, -1, 26);
            return t;
        }

        // ---------- шаг 1: параметры ----------
        void BuildStep1(Transform parent)
        {
            var body = UIF.HGroup(parent, "Body", 20, TextAnchor.UpperLeft);
            UIF.Size(body, -1, -1, 0, 1);

            var left = UIF.VGroup(body.transform, "Left", 10);
            UIF.Size(left, 408, -1);

            Label(left.transform, "Название проекта");
            var field = UIF.Input(left.transform, "Введите название", 24, 52, out var border);
            field.text = projectName;
            field.onValueChanged.AddListener(v => { projectName = v; RefreshNext(); });

            Label(left.transform, "Здание");
            var cyc = UIF.HGroup(left.transform, "Building", 8);
            UIF.Size(cyc, -1, 52);
            UIF.Btn(cyc.transform, "‹", BtnStyle.Secondary, null, 52, 52, 28);
            var val = UIF.Box(cyc.transform, "Value", Theme.Field, 12);
            UIF.Size(val, 0, 52, 1);
            var vt = UIF.Text(val.transform, Buildings[bld], 22, Theme.Text);
            UIF.Stretch(vt.rectTransform, 16, 0, 16, 0);
            var prev = cyc.transform.GetChild(0).GetComponent<Button>();
            prev.onClick.AddListener(() => { bld = (bld + Buildings.Length - 1) % Buildings.Length; vt.text = Buildings[bld]; });
            UIF.Btn(cyc.transform, "›", BtnStyle.Secondary, () => { bld = (bld + 1) % Buildings.Length; vt.text = Buildings[bld]; }, 52, 52, 28);

            Label(left.transform, "Единицы измерения");
            var seg = UIF.HGroup(left.transform, "Units", 6);
            UIF.Size(seg, -1, 52);
            foreach (LengthUnits u in new[] { LengthUnits.Meters, LengthUnits.Centimeters })
            {
                var lu = u;
                var b = UIF.Btn(seg.transform, (u == units ? "√  " : "") + Loc.Units(u),
                    u == units ? BtnStyle.Primary : BtnStyle.Secondary, () => { units = lu; Rebuild(); }, 0, 52, 22);
                UIF.Size(b, 0, 52, 1);
            }

            var kb = OnScreenKeyboard.Create(body.transform, "Русская клавиатура", projectName.Length == 0);
            kb.SetTarget(field, border);
            UIF.Size(kb.Root, 524, -1);
        }

        // ---------- шаг 2: источник помещения ----------
        void BuildStep2(Transform parent)
        {
            var body = UIF.VGroup(parent, "Body", 12);
            UIF.Size(body, -1, -1, 0, 1);

            var row = UIF.HGroup(body.transform, "Cards", 14, TextAnchor.UpperLeft);
            UIF.Size(row, -1, 230);
            SourceCard(row.transform, ProjectSource.Template, "VR", "Шаблон помещения", "Создать в VR");
            SourceCard(row.transform, ProjectSource.Scan, "MR", "Сканирование", "Отсканировать реальную комнату в MR");
            SourceCard(row.transform, ProjectSource.Bim, "BIM", "BIM-модель", "Выбрать этаж или зону здания");

            string hint = source == ProjectSource.Template ? "Шаблон позволяет задать форму и размеры комнаты вручную."
                : source == ProjectSource.Scan ? "Сканирование запустит Space Setup и построит помещение по реальной комнате."
                : "Помещение будет взято из подготовленной BIM-модели здания.";
            UIF.Size(UIF.Text(body.transform, hint, 18, Theme.Muted), -1, 28);
        }

        void SourceCard(Transform parent, ProjectSource s, string badge, string title, string desc)
        {
            bool sel = s == source;
            var border = UIF.Box(parent, "Src_" + s, Color.white, 16);
            UIF.Size(border, 0, 230, 1);
            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = border;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            var cb = ColorBlock.defaultColorBlock;
            cb.normalColor = sel ? Theme.Accent : Theme.CardBorder;
            cb.highlightedColor = sel ? Theme.Accent : Theme.Hex("5A6A90");
            cb.pressedColor = Theme.AccentDark; cb.selectedColor = cb.normalColor; cb.colorMultiplier = 1f;
            btn.colors = cb;
            btn.onClick.AddListener(() => { source = s; Rebuild(); });

            var body = UIF.Box(border.transform, "Body", sel ? Theme.Hex("23304F") : Theme.Card, 14);
            UIF.Stretch(body.rectTransform, 2, 2, 2, 2); body.raycastTarget = false;
            UIF.AddV(body.gameObject, 10, 18);

            var top = UIF.HGroup(body.transform, "Top", 8);
            UIF.Size(top, -1, 48);
            var ic = UIF.Box(top.transform, "Badge", Theme.Hex("2F4C86"), 12);
            UIF.Size(ic, 56, 48);
            var bt = UIF.Text(ic.transform, badge, 20, Theme.Hex("9CC2FF"), FontStyles.Bold, TextAlignmentOptions.Center);
            UIF.Stretch(bt.rectTransform);
            UIF.Spacer(top.transform);
            if (sel)
            {
                var ck = UIF.Circle(top.transform, "Check", Theme.Accent, 28);
                var ct = UIF.Text(ck.transform, "√", 18, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
                UIF.Stretch(ct.rectTransform);
            }

            UIF.Size(UIF.Text(body.transform, title, 26, Theme.Text, FontStyles.Bold), -1, 34);
            UIF.Size(UIF.Text(body.transform, desc, 19, Theme.Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft), -1, 52);
            if (sel) UIF.Size(UIF.Text(body.transform, "Выбрано", 18, Theme.Accent, FontStyles.Bold), -1, 24);
        }

        // ---------- шаг 3: создание ----------
        void BuildStep3(Transform parent)
        {
            var card = UIF.Box(parent, "Summary", Theme.Card, 16);
            UIF.Size(card, -1, -1, 0, 1);
            UIF.AddV(card.gameObject, 14, 28);
            Row(card.transform, "Название", projectName.Trim());
            Row(card.transform, "Здание", Buildings[bld]);
            Row(card.transform, "Единицы", Loc.Units(units));
            Row(card.transform, "Источник помещения", Loc.Source(source));
            UIF.Spacer(card.transform);
            string note = source == ProjectSource.Scan ? "После создания запустится сканирование комнаты (Space Setup)."
                : source == ProjectSource.Bim ? "После создания откроется выбор этажа или зоны BIM-модели."
                : "После создания откроется редактор с выбранным шаблоном помещения.";
            UIF.Size(UIF.Text(card.transform, note, 19, Theme.Muted), -1, 28);
        }

        static void Row(Transform parent, string label, string value)
        {
            var h = UIF.HGroup(parent, "Row", 12);
            UIF.Size(h, -1, 36);
            UIF.Size(UIF.Text(h.transform, label, 22, Theme.Muted), 260, 36);
            UIF.Size(UIF.Text(h.transform, value, 24, Theme.Text, FontStyles.Bold), 0, 36, 1);
        }
    }
}
