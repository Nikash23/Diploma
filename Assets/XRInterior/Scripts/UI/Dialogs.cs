using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace XRInterior.UI
{
    /// <summary>Модальные окна поверх меню: подтверждение и ввод текста.</summary>
    public static class Dialogs
    {
        static RectTransform Overlay(XRMenuManager m)
        {
            var o = UIF.Box(m.Canvas.transform, "Overlay", new Color(0.02f, 0.03f, 0.06f, 0.7f), 28);
            UIF.Stretch(o.rectTransform);
            o.rectTransform.SetAsLastSibling(); // блокирует лучи к экрану под окном
            return o.rectTransform;
        }

        static RectTransform DialogBox(RectTransform overlay, Vector2 size)
        {
            var d = UIF.Box(overlay, "Dialog", Theme.Raised, 22);
            var rt = d.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.sizeDelta = size; rt.anchoredPosition = Vector2.zero;
            UIF.AddV(d.gameObject, 12, 24);
            return rt;
        }

        /// <summary>Макет Q-03: «Удалить проект?»</summary>
        public static void Confirm(XRMenuManager m, string title, string message, string note,
            string confirmLabel, Action onConfirm, bool danger = true)
        {
            var ov = Overlay(m);
            var dlg = DialogBox(ov, new Vector2(600, 300));

            var head = UIF.HGroup(dlg, "Head", 14);
            UIF.Size(head, -1, 48);
            var icon = UIF.Box(head.transform, "Icon", danger ? Theme.DangerSoft : Theme.AccentDark, 12);
            UIF.Size(icon, 48, 48);
            var bang = UIF.Text(icon.transform, "!", 30, danger ? Theme.DangerText : Theme.Text, FontStyles.Bold, TextAlignmentOptions.Center);
            UIF.Stretch(bang.rectTransform);
            var tt = UIF.Text(head.transform, title, 30, Theme.Text, FontStyles.Bold);
            UIF.Size(tt, 0, -1, 1);

            UIF.Size(UIF.Text(dlg, message, 22, Theme.Text, FontStyles.Normal, TextAlignmentOptions.TopLeft), -1, 60);
            if (!string.IsNullOrEmpty(note))
                UIF.Size(UIF.Text(dlg, note, 18, Theme.Muted), -1, 26);
            UIF.Spacer(dlg);

            var row = UIF.HGroup(dlg, "Buttons", 12, TextAnchor.MiddleRight);
            UIF.Size(row, -1, 52);
            UIF.Spacer(row.transform);
            UIF.Btn(row.transform, "Отмена", BtnStyle.Secondary, () => UnityEngine.Object.Destroy(ov.gameObject), 160, 52, 22);
            UIF.Btn(row.transform, confirmLabel, danger ? BtnStyle.Danger : BtnStyle.Primary, () =>
            {
                UnityEngine.Object.Destroy(ov.gameObject);
                onConfirm?.Invoke();
            }, 170, 52, 22);
        }

        /// <summary>Ввод текста с экранной клавиатурой (переименование, поиск).</summary>
        public static void TextInput(XRMenuManager m, string title, string initial, string okLabel,
            Action<string> onOk, bool allowEmpty = false, string placeholder = "Введите текст")
        {
            initial = initial ?? "";
            var ov = Overlay(m);
            var dlg = DialogBox(ov, new Vector2(600, 540));
            dlg.GetComponent<VerticalLayoutGroup>().spacing = 10;

            UIF.Size(UIF.Text(dlg, title, 30, Theme.Text, FontStyles.Bold), -1, 40);
            var field = UIF.Input(dlg, placeholder, 24, 52, out var border);
            field.text = initial;
            var kb = OnScreenKeyboard.Create(dlg, "Русская клавиатура", initial.Length == 0);
            kb.SetTarget(field, border);
            UIF.Spacer(dlg);

            var row = UIF.HGroup(dlg, "Buttons", 12, TextAnchor.MiddleRight);
            UIF.Size(row, -1, 52);
            UIF.Spacer(row.transform);
            UIF.Btn(row.transform, "Отмена", BtnStyle.Secondary, () => UnityEngine.Object.Destroy(ov.gameObject), 160, 52, 22);
            var ok = UIF.Btn(row.transform, okLabel, BtnStyle.Primary, () =>
            {
                string v = field.text.Trim();
                UnityEngine.Object.Destroy(ov.gameObject);
                onOk?.Invoke(v);
            }, 170, 52, 22);
            UIF.SetInteractable(ok, allowEmpty || initial.Trim().Length > 0);
            field.onValueChanged.AddListener(v => UIF.SetInteractable(ok, allowEmpty || !string.IsNullOrWhiteSpace(v)));
        }
    }
}
