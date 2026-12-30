// Режим MR (смешанная реальность): нарисованные стены, пол, потолок, окна и двери не рисуются,
// потому что пользователь видит настоящие через камеры шлема, а наши их только загораживали бы.
// Коллайдеры остаются: на невидимый пол можно встать, о невидимые стены «спотыкается» мебель (проверка
// пересечений), по ним работает измерение. Выбрать и перекрасить невидимую стену нельзя.
// Мебель и всё, что пользователь добавил сам (проектные перегородки, State = Proposed), видно как обычно
// (галочка showProposedInMr). Перекрытие мебели реальными предметами делает A (Environment Depth, FR-208).
//
// Включает режим A при переходе в MR: preview.MixedReality = true (и false при возврате в VR).
// Пользователь переключает режим кнопками VR и MR в строке редактора (SwitchMode).

using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public partial class ProjectPreview
    {
        [Header("Режим MR")]
        [Tooltip("Смешанная реальность: стены, пол и потолок проекта невидимы (видны настоящие через камеры)")]
        public bool mixedReality = false;
        [Tooltip("В MR всё равно показывать проектные (новые) стены и перегородки - то, чего в реальности ещё нет")]
        public bool showProposedInMr = true;

        /// <summary>Режим MR. A ставит true при переходе в смешанную реальность и false при возврате в VR.</summary>
        public bool MixedReality
        {
            get { return mixedReality; }
            set
            {
                if (mixedReality == value) return;
                mixedReality = value;
                Rebuild();
                if (MixedRealityChanged != null) MixedRealityChanged(value);
            }
        }

        /// <summary>
        /// Настоящее переключение VR/MR вместе с камерами шлема (true - MR). Подключает RealityBridge, если в сцене есть
        /// ModeService (A). Без него кнопки VR и MR только прячут или показывают стены проекта: так режим проверяют без шлема.
        /// </summary>
        public System.Action<bool> ModeSwitch { get; set; }

        private void SwitchMode(bool mr)
        {
            if (mr == mixedReality) return;
            if (ModeSwitch != null) ModeSwitch(mr);
            else MixedReality = mr;
            _status = mr ? "MR: стены проекта скрыты, видна настоящая комната." : "VR: видны стены и пол проекта.";
        }

        /// <summary>Режим VR/MR сменился (true - MR). XR-мост по нему перестаёт или снова начинает ставить риг в комнату.</summary>
        public event System.Action<bool> MixedRealityChanged;

        // Элемент архитектуры с таким состоянием в MR не рисуется.
        private bool GhostInMr(ElementState state)
        {
            return mixedReality && !(showProposedInMr && state == ElementState.Proposed);
        }

        /// <summary>Стена, помещение (пол, потолок) или проём сейчас невидимы из-за режима MR.</summary>
        public bool IsGhost(string elementId)
        {
            Project p = _projects != null ? _projects.Current : null;
            if (!mixedReality || p == null || elementId == null) return false;
            Wall w = p.Walls.Find(x => x.Id == elementId);
            if (w != null) return GhostInMr(w.State);
            Room r = p.Rooms.Find(x => x.Id == elementId);
            if (r != null) return GhostInMr(r.State);
            Opening o = p.Openings.Find(x => x.Id == elementId);
            return o != null && GhostInMr(o.State);
        }

        // Прячет всё нарисованное у объекта, коллайдеры оставляет.
        private static void Ghost(GameObject root)
        {
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>()) r.enabled = false;
            root.name += " (MR: невидима)";
        }

        private void AddMixedRealitySection(System.Collections.Generic.List<MenuBlock> m)
        {
            m.Add(MenuBlock.Check("В MR показывать новые (проектные) стены", showProposedInMr, () => { showProposedInMr = !showProposedInMr; Rebuild(); }));
            m.Add(MenuBlock.Label("VR и MR переключаются в строке сверху. В MR стены проекта не видны, но по-прежнему мешают мебели и годятся для измерения."));
        }
    }
}
