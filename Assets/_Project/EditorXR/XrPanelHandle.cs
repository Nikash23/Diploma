// Ручка под окном меню, как у окон Quest: навести луч, зажать триггер и перенести окно туда, где удобно.
// Здесь только события луча; само движение считает XrMenuPanel (XrMenuPanel.Place.cs).

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace XrInterior.EditorXR
{
    public sealed class XrPanelHandle : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public XrMenuPanel Owner;
        public Image Pill;   // видимая чёрточка; сама ручка шире, чтобы в неё было легко попасть

        private bool _hover, _held;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (Owner != null) Owner.GrabWithRay(this, eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (Owner != null) Owner.ReleaseWindow(this);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hover = true;
            Paint();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hover = false;
            Paint();
        }

        public void SetHeld(bool held)
        {
            _held = held;
            Paint();
        }

        private void OnDisable()
        {
            _hover = false;
            if (Owner != null) Owner.ReleaseWindow(this);
            Paint();
        }

        private void Paint()
        {
            if (Pill != null) Pill.color = new Color(1f, 1f, 1f, _held ? 1f : _hover ? 0.85f : 0.45f);
        }
    }
}
