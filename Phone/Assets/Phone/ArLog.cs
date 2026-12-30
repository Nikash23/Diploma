// Запись того, что думает телефон: где он, где комната, терял ли место. Уходит в журнал Android (adb logcat), строки [AR].
// Отдельно пишется датчик поворота: он не знает про ARCore, и если они разошлись, видно, кто из них ошибся.

using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using XrInterior.ProjectData;

namespace XrInterior.Mobile.Ar
{
    public sealed class ArLog
    {
        private const float Every = 0.2f, JumpMeters = 0.10f, JumpDegrees = 6f;

        private AttitudeSensor _sensor;
        private float _next;
        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;
        private bool _started;
        private Quaternion _lastSensor;
        private float _sensorChanged;

        public void Start()
        {
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            _sensor = InputSystem.GetDevice("AndroidGameRotationVector") as AttitudeSensor ?? AttitudeSensor.current;
            if (_sensor != null)
            {
                InputSystem.EnableDevice(_sensor);
                _sensor.samplingFrequency = 100f;   // камера 30 кадров в секунду, датчик не должен отставать
            }
            _started = false;
            Debug.Log("[AR] start " + SystemInfo.deviceModel + " | датчик " + (_sensor != null ? _sensor.name : "нет"));
        }

        /// <summary>Датчик поворота как есть. false - его нет или он ещё не прислал ни одного значения.</summary>
        public bool TryReadSensor(out Quaternion value)
        {
            value = _sensor != null ? _sensor.attitude.ReadValue() : new Quaternion(0f, 0f, 0f, 0f);
            float length = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
            // В руке значение хоть немного меняется всегда. Замерло - датчик больше не работает, верить ему нельзя.
            bool same = value.x == _lastSensor.x && value.y == _lastSensor.y && value.z == _lastSensor.z && value.w == _lastSensor.w;
            if (!same) { _lastSensor = value; _sensorChanged = Time.unscaledTime; }
            return length > 0.9f && length < 1.1f && Time.unscaledTime - _sensorChanged < 0.5f;
        }

        public void Frame(Transform camera, PoseGuard guard, Transform room, float floor, int planes)
        {
            Vector3 p = camera.localPosition;         // как считает ARCore, без нашей поправки
            Quaternion q = camera.localRotation;
            float moved = Vector3.Distance(p, _position), turned = Quaternion.Angle(q, _rotation);
            bool jump = _started && (moved > JumpMeters || turned > JumpDegrees);
            _started = true;
            _position = p;
            _rotation = q;
            if (!jump && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            Quaternion s = _sensor != null ? _sensor.attitude.ReadValue() : new Quaternion(0f, 0f, 0f, 0f);
            Debug.Log("[AR] " + (jump ? "JUMP " : "pose ") + F(Time.unscaledTime) + " dt " + F(Time.unscaledDeltaTime)
                + " " + ARSession.state + "/" + ARSession.notTrackingReason
                + " cam " + F(p) + " rot " + F(q) + " gyro " + F(s)
                + " room " + F(room.position) + " " + F(room.eulerAngles.y)
                + " fix " + F(guard.Yaw) + " " + F(new Vector3(guard.X, guard.Y, guard.Z)) + " jumps " + guard.Jumps + (guard.Doubt ? " doubt" : "")
                + " floor " + F(floor) + " planes " + planes);
        }

        private static string F(float v) { return v.ToString("0.000", CultureInfo.InvariantCulture); }
        private static string F(Vector3 v) { return F(v.x) + "," + F(v.y) + "," + F(v.z); }
        private static string F(Quaternion q)
        {
            return q.x.ToString("0.0000", CultureInfo.InvariantCulture) + "," + q.y.ToString("0.0000", CultureInfo.InvariantCulture) + ","
                + q.z.ToString("0.0000", CultureInfo.InvariantCulture) + "," + q.w.ToString("0.0000", CultureInfo.InvariantCulture);
        }
    }
}
