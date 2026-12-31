// Створка двери или окна на петле: плавно открывается и закрывается.

using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    [DisallowMultipleComponent]
    public sealed class OpeningSwing : MonoBehaviour
    {
        public float OpenAngle = 85f;   // знак - в какую сторону
        private const float Speed = 130f;   // градусов в секунду

        private float _angle, _target;

        public void Set(bool open, bool instantly)
        {
            _target = open ? OpenAngle : 0f;
            if (instantly) Turn(_target);
            enabled = !instantly;
        }

        private void Update()
        {
            if (Mathf.Abs(_target - _angle) < 0.01f) { enabled = false; return; }
            // К концу хода медленнее, как настоящая дверь.
            float speed = Speed * Mathf.Clamp(Mathf.Abs(_target - _angle) / 25f, 0.25f, 1f);
            Turn(Mathf.MoveTowards(_angle, _target, speed * Time.deltaTime));
        }

        private void Turn(float angle)
        {
            _angle = angle;
            transform.localRotation = Quaternion.Euler(0f, angle, 0f);
        }
    }
}
