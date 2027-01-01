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
        Space,      // небольшой отступ
        Card,       // карточка-кнопка: картинка (Picture) или иконка, название, пояснение (Note)
        Empty,      // пустая ячейка строки, чтобы карточки не растягивались
        Columns,    // колонки рядом: каждая ячейка - Stack, ширины по долям (Width)
        Stack,      // блоки столбиком; On - на отдельной подложке
        Field,      // поле ввода с текстом
        Info,       // строка «название - значение» на подложке
        Picture,    // картинка во всю ширину, высота Height
        Steps       // шаги мастера: Cells - подписи, Value - номер текущего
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
        public bool Ring;                // Button: голубая рамка, главная из соседних кнопок
        public bool On;                  // Header: раздел открыт; Button: подсвечена; Swatch: текущий материал; Check: включён
        public Action Action;            // нажатие (у Stepper - кнопка «-»)
        public Action Action2;           // только Stepper: кнопка «+»
        public List<MenuBlock> Cells;    // только Row
        public string Note = "";         // Card: пояснение под названием
        public string Badge = "";        // Card: короткая пометка справа внизу
        public Texture Picture;          // Card и Picture: картинка
        public float Width;              // Button: ширина в единицах панели (0 - поровну); Stack внутри Columns: доля
        public float Height;             // Card, Picture: высота (0 - обычная)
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

        public static MenuBlock Card(string title, string note, bool on, Action action)
        {
            return new MenuBlock { Kind = MenuKind.Card, Text = title, Note = note, On = on, Action = action };
        }

        public static MenuBlock Info(string text, string value)
        {
            return new MenuBlock { Kind = MenuKind.Info, Text = text, Value = value };
        }

        /// <summary>Строка на общей подложке (например, слой: название и две кнопки).</summary>
        public static MenuBlock Plate(params MenuBlock[] cells)
        {
            MenuBlock row = Row(cells);
            row.On = true;
            return row;
        }

        public static MenuBlock Empty()
        {
            return new MenuBlock { Kind = MenuKind.Empty };
        }

        public static MenuBlock Columns(params MenuBlock[] stacks)
        {
            return new MenuBlock { Kind = MenuKind.Columns, Cells = new List<MenuBlock>(stacks) };
        }

        public static MenuBlock Stack(float share, bool plate, List<MenuBlock> blocks)
        {
            return new MenuBlock { Kind = MenuKind.Stack, Width = share, On = plate, Cells = blocks };
        }

        public static MenuBlock Field(string text, bool active, string icon = "")
        {
            return new MenuBlock { Kind = MenuKind.Field, Text = text, On = active, Icon = icon };
        }

        public static MenuBlock Image(Texture picture, float height)
        {
            return new MenuBlock { Kind = MenuKind.Picture, Picture = picture, Height = height };
        }

        public static MenuBlock Steps(int current, params string[] names)
        {
            var steps = new MenuBlock { Kind = MenuKind.Steps, Value = current.ToString(), Cells = new List<MenuBlock>() };
            foreach (string name in names) steps.Cells.Add(Label(name));
            return steps;
        }

        /// <summary>Button: ширина в единицах панели. Label в строке: доля свободного места.</summary>
        public MenuBlock Wide(float width)
        {
            Width = width;
            return this;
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
            if (Note != other.Note || Badge != other.Badge || Picture != other.Picture) return false;
            if (Width != other.Width || Height != other.Height) return false;
            if (Tint != other.Tint || Enabled != other.Enabled || On != other.On || Ring != other.Ring) return false;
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
        public readonly List<MenuBlock> Head = new List<MenuBlock>();     // кнопки экрана в шапке, рядом с названием
        // Только редактор (Arc): отдельные панели вокруг пользователя, как в Figma.
        public readonly List<MenuBlock> Modes = new List<MenuBlock>();    // VR и MR рядом с названием
        public readonly List<MenuBlock> Tools = new List<MenuBlock>();    // инструменты слева (иконка и подпись)
        public readonly List<MenuBlock> Sections = new List<MenuBlock>(); // разделы справа
        public readonly List<MenuBlock> Bar = new List<MenuBlock>();      // кнопки свёрнутой полоски
        public readonly List<MenuBlock> Strip = new List<MenuBlock>();    // полоска снизу: сообщение и действия с выбранным
        public readonly List<MenuBlock> Bottom = new List<MenuBlock>();   // действия внизу, всегда на виду
        public readonly List<MenuBlock> Dialog = new List<MenuBlock>();   // окно поверх панели; пока оно открыто, остальное не нажимается

        /// <summary>Название экрана в шапке.</summary>
        public string Title = "Меню";
        public string Subtitle = "";   // мелкая строка под названием

        /// <summary>Широкая панель (экраны проектов), а не узкая панель редактора.</summary>
        public bool Wide;

        /// <summary>Экран проектов: большое окно, комната за ним спрятана.</summary>
        public bool Full;

        /// <summary>Редактор: строка сверху, инструменты слева, разделы справа, страница отдельным окном.</summary>
        public bool Arc;
        public string PageTitle = "";   // название открытой страницы; пусто - страница закрыта, комната на виду
        public Action ClosePage;

        /// <summary>Открытая вкладка. Когда она меняется, панель прокручивает список к началу.</summary>
        public string Page { get; set; }

        public bool SameAs(MenuModel other)
        {
            return other != null && Page == other.Page && Title == other.Title && Subtitle == other.Subtitle && Wide == other.Wide
                && Arc == other.Arc && Full == other.Full && MenuBlock.SameBlocks(Bar, other.Bar) && PageTitle == other.PageTitle
                && MenuBlock.SameBlocks(Modes, other.Modes) && MenuBlock.SameBlocks(Tools, other.Tools)
                && MenuBlock.SameBlocks(Sections, other.Sections) && MenuBlock.SameBlocks(Strip, other.Strip)
                && MenuBlock.SameBlocks(Head, other.Head) && MenuBlock.SameBlocks(Bottom, other.Bottom) && MenuBlock.SameBlocks(Dialog, other.Dialog)
                && MenuBlock.SameBlocks(Top, other.Top) && MenuBlock.SameBlocks(Body, other.Body);
        }
    }
}
