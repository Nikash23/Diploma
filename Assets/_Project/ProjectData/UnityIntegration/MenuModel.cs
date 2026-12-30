// Описание меню в виде списка блоков (B-07, VR-интерфейс).
// ProjectPreview один раз собирает это описание из состояния проекта и выбранного элемента, а рисуют его два «рисовальщика»:
// экранное меню OnGUI (для проверки на компьютере) и панель в мире для VR (XrMenuPanel). Кнопки описаны в одном месте,
// поэтому меню на экране и в шлеме всегда одинаковы.
// Здесь нет зависимостей от XR-пакетов.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public enum MenuKind
    {
        Label,      // обычный текст
        Status,     // строка состояния (жёлтая)
        Header,     // заголовок раздела: нажатие сворачивает или разворачивает
        Button,     // кнопка
        Row,        // несколько блоков в одну строку (ячейки в Cells)
        ColorLine,  // цветной квадрат и текст; с действием это кнопка
        Swatch,     // кнопка с цветом материала
        Check,      // переключатель с галочкой
        Stepper,    // подпись, кнопка «-», значение, кнопка «+»
        Space       // небольшой отступ
    }

    /// <summary>Роль блока: от неё зависит цвет в VR-панели (сами цвета - в UiTheme).</summary>
    public enum MenuTone
    {
        Normal,
        Primary,   // главное действие на экране (синяя кнопка)
        Danger,    // удаление (красная кнопка)
        Warning,   // предупреждение (жёлтый текст)
        Message    // сообщение о последнем действии (плашка)
    }

    public sealed class MenuBlock
    {
        public MenuKind Kind;
        public string Text = "";
        public string Value = "";        // Stepper: показанное значение
        public Color Tint = Color.gray;  // ColorLine и Swatch: цвет
        public bool Enabled = true;
        public bool On;                  // Header: раздел открыт; Button: подсвечена; Swatch: текущий материал; Check: включён
        public Action Action;            // нажатие (у Stepper - кнопка «-»)
        public Action Action2;           // только Stepper: кнопка «+»
        public List<MenuBlock> Cells;    // только Row
        public MenuTone Tone = MenuTone.Normal;
        public string Icon = "";         // Button: имя иконки из Resources/ui/icons, пусто - без иконки

        /// <summary>Задать роль блока: MenuBlock.Button(...).As(MenuTone.Danger, "delete").</summary>
        public MenuBlock As(MenuTone tone, string icon = "")
        {
            Tone = tone;
            Icon = icon;
            return this;
        }

        public MenuBlock WithIcon(string icon)
        {
            Icon = icon;
            return this;
        }

        public static MenuBlock Label(string text)
        {
            return new MenuBlock { Kind = MenuKind.Label, Text = text };
        }

        public static MenuBlock Status(string text)
        {
            return new MenuBlock { Kind = MenuKind.Status, Text = text };
        }

        public static MenuBlock Header(string text, bool open, Action toggle)
        {
            return new MenuBlock { Kind = MenuKind.Header, Text = text, On = open, Action = toggle };
        }

        public static MenuBlock Button(string text, Action action, bool enabled = true, bool on = false)
        {
            return new MenuBlock { Kind = MenuKind.Button, Text = text, Action = action, Enabled = enabled, On = on };
        }

        public static MenuBlock Row(params MenuBlock[] cells)
        {
            return new MenuBlock { Kind = MenuKind.Row, Cells = new List<MenuBlock>(cells) };
        }

        public static MenuBlock ColorLine(Color tint, string text, Action action)
        {
            return new MenuBlock { Kind = MenuKind.ColorLine, Tint = tint, Text = text, Action = action };
        }

        public static MenuBlock Swatch(Color tint, string text, bool current, Action action)
        {
            return new MenuBlock { Kind = MenuKind.Swatch, Tint = tint, Text = text, On = current, Action = action };
        }

        public static MenuBlock Check(string text, bool on, Action toggle)
        {
            return new MenuBlock { Kind = MenuKind.Check, Text = text, On = on, Action = toggle };
        }

        public static MenuBlock Stepper(string title, string value, Action minus, Action plus)
        {
            return new MenuBlock { Kind = MenuKind.Stepper, Text = title, Value = value, Action = minus, Action2 = plus };
        }

        public static MenuBlock Space()
        {
            return new MenuBlock { Kind = MenuKind.Space };
        }

        /// <summary>Совпадает ли блок с другим по виду и значениям (сами действия не сравниваются).</summary>
        public bool SameAs(MenuBlock other)
        {
            if (other == null) return false;
            if (Kind != other.Kind || Text != other.Text || Value != other.Value) return false;
            if (Tone != other.Tone || Icon != other.Icon) return false;
            if (Tint != other.Tint || Enabled != other.Enabled || On != other.On) return false;
            if ((Action != null) != (other.Action != null) || (Action2 != null) != (other.Action2 != null)) return false;
            return SameBlocks(Cells, other.Cells);
        }

        public static bool SameBlocks(List<MenuBlock> a, List<MenuBlock> b)
        {
            int countA = a == null ? 0 : a.Count;
            int countB = b == null ? 0 : b.Count;
            if (countA != countB) return false;
            for (int i = 0; i < countA; i++)
                if (!a[i].SameAs(b[i])) return false;
            return true;
        }
    }

    /// <summary>Всё меню: верхняя часть (состояние, всегда на виду) и основная часть (с прокруткой).</summary>
    public sealed class MenuModel
    {
        public readonly List<MenuBlock> Top = new List<MenuBlock>();
        public readonly List<MenuBlock> Body = new List<MenuBlock>();

        /// <summary>Открытая вкладка. Когда она меняется, панель прокручивает список к началу.</summary>
        public string Page { get; set; }

        public bool SameAs(MenuModel other)
        {
            return other != null && Page == other.Page
                && MenuBlock.SameBlocks(Top, other.Top) && MenuBlock.SameBlocks(Body, other.Body);
        }
    }
}
