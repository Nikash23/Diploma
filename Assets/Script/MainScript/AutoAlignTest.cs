using System.Collections;
using UnityEngine;
using UnityEngine.XR;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Отладочный запуск автосовмещения (A-08) в шлеме. Владелец: разработчик A.
    /// Удержание нажатия ПРАВОГО стика 1,5 с запускает AutoAlignService.Run().
    /// Вибрация правого контроллера:
    ///   слабый короткий импульс  = удержание принято, расчёт начат;
    ///   один длинный импульс     = совмещено, качество не ниже порога;
    ///   три коротких импульса    = качество низкое, нужна ручная калибровка (A-05).
    /// Работает только при включённой галочке Debug Input. Настоящая команда пойдёт через меню C.
    /// </summary>
    public class AutoAlignTest : MonoBehaviour
    {
        [SerializeField] private AutoAlignService service;
        [Tooltip("Отладочные кнопки включены")]
        [SerializeField] private bool debugInput = true;
        [SerializeField] private float holdSeconds = 1.5f;

        private float _held;
        private bool _fired;

        private void OnEnable()
        {
            if (service != null) service.AutoAlignFinished += OnFinished;
        }

        private void OnDisable()
        {
            if (service != null) service.AutoAlignFinished -= OnFinished;
        }

        private void Update()
        {
            if (!debugInput || service == null) return;

            InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool pressed = right.isValid &&
                           right.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool click) && click;

            if (pressed)
            {
                _held += Time.deltaTime;
                if (!_fired && _held >= holdSeconds)
                {
                    _fired = true;
                    Debug.Log("[AutoAlign] right stick held, running auto alignment");
                    right.SendHapticImpulse(0, 0.3f, 0.05f);
                    service.Run();
                }
            }
            else
            {
                _held = 0f;
                _fired = false;
            }
        }

        private void OnFinished(AutoAlignResult r)
        {
            StartCoroutine(Buzz(r.NeedsCalibration ? 3 : 1, r.NeedsCalibration ? 0.12f : 0.4f));
        }

        private IEnumerator Buzz(int count, float duration)
        {
            InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            for (int i = 0; i < count; i++)
            {
                if (right.isValid) right.SendHapticImpulse(0, 0.8f, duration);
                yield return new WaitForSeconds(duration + 0.15f);
            }
        }
    }
}