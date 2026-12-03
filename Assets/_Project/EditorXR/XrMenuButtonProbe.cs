// Сторож кнопки VR-панели (XrMenuPanel): ловит нажатие и отпускание и выполняет действие кнопки ровно один раз.
// Обычный «клик» uGUI теряется, если луч чуть сдвинулся или кнопку пересоздали между нажатием и отпусканием,
// поэтому действие запускается и по клику, и (запасной путь) по отпусканию над той же кнопкой, но не дважды.
// Каждое событие пишется в Console (если включено logClicks у панели): так видно, на каком шаге обрыв.

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace XrInterior.EditorXR
{
    public sealed class XrMenuButtonProbe : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public XrMenuPanel Owner;
        public string Label = "";
        public UnityAction Action;   // null у недоступной кнопки

        private bool _fired;

        public void OnPointerDown(PointerEventData eventData)
        {
            _fired = false;
            if (Owner != null) Owner.NotePress(Label, true);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (Owner != null) Owner.NotePress(Label, false);

            // Отпустили над той же кнопкой и не перетаскивали (перетаскивание - это прокрутка списка).
            GameObject over = eventData.pointerCurrentRaycast.gameObject;
            bool sameButton = over != null && (over == gameObject || over.transform.IsChildOf(transform));
            if (sameButton && !eventData.dragging) Fire("отпускание");
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            Fire("клик");
        }

        /// <summary>Нажатие мышью (XrMenuPanel.HandleMouse): выполняет действие, как клик лучом.</summary>
        public void FireFromMouse()
        {
            _fired = false;
            Fire("мышь");
        }

        private void Fire(string how)
        {
            if (_fired) return;
            _fired = true;
            if (Owner != null && !Owner.TryBeginFire())
            {
                if (Owner.logClicks) Debug.Log("XrMenuPanel: кнопка «" + Label + "» уже сработала только что, повтор (" + how + ") пропущен.");
                return;
            }
            if (Owner != null) Owner.NoteFire(Label, how, Action != null);
            if (Action != null) Action();
        }
    }
}
