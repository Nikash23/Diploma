using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace XRInterior.UI
{
    /// <summary>Экранная русская клавиатура (RU / EN / цифры) для ввода лучом контроллера.</summary>
    public class OnScreenKeyboard
    {
        enum Mode { RU, EN, NUM }
        static readonly string[] RU = { "йцукенгшщзх", "фывапролджэ", "ячсмитьбюъ" };
        static readonly string[] EN = { "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        static readonly string[] NUM = { "1234567890", "-_.,:;!?()", "+=*/%#@&\"'" };

        public RectTransform Root;
        Transform rows;
        Mode mode = Mode.RU, lastAlpha = Mode.RU;
        bool shift;
        float keyH;
        TMP_InputField target;
        Image targetBorder;

        public static OnScreenKeyboard Create(Transform parent, string caption, bool startShift, float keyH = 44f)
        {
            var k = new OnScreenKeyboard { keyH = keyH, shift = startShift };
            var box = UIF.Box(parent, "Keyboard", Theme.Card, 16);
            k.Root = box.rectTransform;
            UIF.AddV(box.gameObject, 6, 12);
            UIF.Size(UIF.Text(box.transform, caption, 18, Theme.Muted), -1, 22);
            k.rows = UIF.VGroup(box.transform, "Rows", 6, 0, TextAnchor.UpperCenter).transform;
            UIF.Size(UIF.Text(box.transform, "Ввод лучом контроллера", 16, Theme.Muted), -1, 20);
            k.Rebuild();
            return k;
        }

        public void SetTarget(TMP_InputField f, Image border)
        {
            if (targetBorder != null) targetBorder.color = Theme.CardBorder;
            target = f; targetBorder = border;
            if (border != null) border.color = Theme.Accent;
        }

        void Rebuild()
        {
            UIF.Clear(rows);
            string[] layout = mode == Mode.RU ? RU : mode == Mode.EN ? EN : NUM;
            foreach (var row in layout)
            {
                var h = UIF.HGroup(rows, "Row", 6, TextAnchor.MiddleCenter);
                UIF.Size(h, -1, keyH);
                foreach (char ch in row)
                {
                    string s = (mode != Mode.NUM && shift) ? ch.ToString().ToUpper() : ch.ToString();
                    UIF.Btn(h.transform, s, BtnStyle.Key, () => Type(s), 40, keyH, 22);
                }
            }
            var b = UIF.HGroup(rows, "Row", 6, TextAnchor.MiddleCenter);
            UIF.Size(b, -1, keyH);
            UIF.Btn(b.transform, "Aa", shift ? BtnStyle.Primary : BtnStyle.Key, () => { shift = !shift; Rebuild(); }, 56, keyH, 20);
            UIF.Btn(b.transform, mode == Mode.NUM ? "АБВ" : "123", BtnStyle.Key, () =>
            {
                if (mode == Mode.NUM) mode = lastAlpha; else { lastAlpha = mode; mode = Mode.NUM; }
                Rebuild();
            }, 64, keyH, 20);
            UIF.Btn(b.transform, mode == Mode.EN ? "EN" : "РУ", BtnStyle.Key, () =>
            {
                mode = (mode == Mode.EN) ? Mode.RU : Mode.EN; lastAlpha = mode; Rebuild();
            }, 56, keyH, 20);
            var space = UIF.Btn(b.transform, "Пробел", BtnStyle.Key, () => Type(" "), 0, keyH, 20);
            UIF.Size(space, 0, keyH, 1);
            UIF.Btn(b.transform, "←", BtnStyle.Key, Back, 64, keyH, 24);
        }

        void Type(string s)
        {
            if (target == null) return;
            target.text += s;
            target.caretPosition = target.text.Length;
            if (shift && mode != Mode.NUM) { shift = false; Rebuild(); }
        }

        void Back()
        {
            if (target == null || target.text.Length == 0) return;
            target.text = target.text.Substring(0, target.text.Length - 1);
            if (target.text.Length == 0 && !shift) { shift = true; Rebuild(); }
        }
    }
}
