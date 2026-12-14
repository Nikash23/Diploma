using UnityEngine;
using UnityEngine.XR;

namespace XRInterior.Reality
{
    /// <summary>
    /// Испытательный куб для A-07. Вешается на куб (например, OcclusionProbe на Main Camera).
    /// Зелёный = можно ставить, красный = запретная зона. Причина пишется в лог с меткой [Zone].
    /// В момент входа в запретную зону правый контроллер коротко вибрирует.
    /// Не часть приложения: перед сдачей можно удалить.
    /// </summary>
    public class RealityProbe : MonoBehaviour
    {
        [SerializeField] private RealityCollisionChecker checker;
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Color freeColor = new Color(0.1f, 0.9f, 0.2f, 1f);
        [SerializeField] private Color blockedColor = new Color(1f, 0.1f, 0.1f, 1f);
        [SerializeField] private float interval = 0.1f;

        private float _next;
        private bool _hasState;
        private bool _lastBlocked;
        private string _lastReason;
        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            if (checker == null) checker = FindFirstObjectByType<RealityCollisionChecker>();
            if (targetRenderer == null) targetRenderer = GetComponent<Renderer>();
            _mpb = new MaterialPropertyBlock();
        }

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + interval;
            if (checker == null) return;

            bool blocked = checker.IsBlockedWorld(
                transform.position, transform.rotation, transform.lossyScale, out string reason);

            SetColor(blocked ? blockedColor : freeColor);

            if (!_hasState || blocked != _lastBlocked || reason != _lastReason)
            {
                Debug.Log(blocked
                    ? $"[Zone] BLOCKED at {transform.position.ToString("F2")}: {reason}"
                    : $"[Zone] FREE at {transform.position.ToString("F2")}");
                if (blocked && (!_hasState || !_lastBlocked)) Buzz();
                _hasState = true;
                _lastBlocked = blocked;
                _lastReason = reason;
            }
        }

        private void SetColor(Color c)
        {
            if (targetRenderer == null) return;
            targetRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor("_Color", c);
            _mpb.SetColor("_BaseColor", c);
            targetRenderer.SetPropertyBlock(_mpb);
        }

        private static void Buzz()
        {
            InputDevice hand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (hand.isValid) hand.SendHapticImpulse(0, 0.5f, 0.15f);
        }
    }
}