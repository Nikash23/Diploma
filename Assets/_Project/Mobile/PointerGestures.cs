// Жесты: один палец крутит, два пальца сдвигают и приближают, короткое касание выбирает.
// На компьютере то же мышью: левая кнопка крутит, правая сдвигает, колесо приближает, щелчок выбирает.
// Движение, которое началось на кнопке интерфейса, сцену не двигает.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace XrInterior.Mobile
{
    public sealed class PointerGestures
    {
        private const float TapTime = 0.35f;

        /// <summary>Поворот, доли высоты экрана.</summary>
        public Vector2 Rotate { get; private set; }
        /// <summary>Сдвиг, доли высоты экрана.</summary>
        public Vector2 Pan { get; private set; }
        /// <summary>Приближение за кадр: 1 - без изменений, больше 1 - ближе.</summary>
        public float Zoom { get; private set; }
        public bool Tapped { get; private set; }
        public Vector2 TapPosition { get; private set; }

        private readonly List<RaycastResult> _hits = new List<RaycastResult>();
        private bool _down, _blocked, _moved;
        private Vector2 _start, _last;
        private float _startTime;
        private int _lastFingers;

        public void Enable() { EnhancedTouchSupport.Enable(); }
        public void Disable() { EnhancedTouchSupport.Disable(); }

        public void Read()
        {
            Rotate = Pan = Vector2.zero;
            Zoom = 1f;
            Tapped = false;

            var touches = Touch.activeTouches;
            if (touches.Count > 0) { ReadTouches(touches); return; }
            if (_lastFingers > 0) { Release(_last); _lastFingers = 0; return; }
            ReadMouse();
        }

        private void ReadTouches(UnityEngine.InputSystem.Utilities.ReadOnlyArray<Touch> touches)
        {
            Vector2 a = touches[0].screenPosition;
            if (!_down) Press(a);
            if (touches.Count >= 2)
            {
                _moved = true;   // двумя пальцами касание не засчитывается
                Vector2 b = touches[1].screenPosition;
                if (_lastFingers >= 2 && !_blocked)
                {
                    Vector2 a0 = a - touches[0].delta, b0 = b - touches[1].delta;
                    float before = Vector2.Distance(a0, b0), now = Vector2.Distance(a, b);
                    if (before > 1f && now > 1f) Zoom = now / before;
                    Pan = ((a + b) - (a0 + b0)) / 2f / Screen.height;
                }
            }
            else if (_lastFingers == 1) Drag(a);
            _last = a;
            _lastFingers = touches.Count;
        }

        private void ReadMouse()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 p = mouse.position.ReadValue();
            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f && !OverUi(p)) Zoom = wheel > 0f ? 1.1f : 1f / 1.1f;

            bool left = mouse.leftButton.isPressed, right = mouse.rightButton.isPressed;
            if (left || right)
            {
                if (!_down) Press(p);
                else if (right) { _moved = true; if (!_blocked) Pan = (p - _last) / Screen.height; }
                else Drag(p);
                _last = p;
            }
            else if (_down) Release(p);
        }

        private void Press(Vector2 p)
        {
            _down = true;
            _moved = false;
            _start = _last = p;
            _startTime = Time.unscaledTime;
            _blocked = OverUi(p);
        }

        private void Drag(Vector2 p)
        {
            if (_blocked) return;
            if (!_moved && Vector2.Distance(p, _start) > Screen.height * 0.012f) _moved = true;
            if (_moved) Rotate = (p - _last) / Screen.height;
        }

        private void Release(Vector2 p)
        {
            if (_down && !_blocked && !_moved && Time.unscaledTime - _startTime < TapTime)
            {
                Tapped = true;
                TapPosition = p;
            }
            _down = false;
        }

        private bool OverUi(Vector2 p)
        {
            if (EventSystem.current == null) return false;
            _hits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = p }, _hits);
            return _hits.Count > 0;
        }
    }
}
