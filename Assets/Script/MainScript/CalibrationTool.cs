using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Тестовый инструмент A-05.
    /// Левый X: записать опорную точку A, затем B (калибровка). Повторное нажатие начинает заново.
    /// Левый Y: записать контрольную точку (P1..P5 по порядку).
    /// Правый стик: сдвиг проекта относительно взгляда. Левый стик влево/вправо: поворот.
    /// Левый стик нажать: сбросить калибровку.
    /// Правый стик нажать: начать проверку точек сначала (сброс индекса и ошибок).
    /// Левый grip: удерживать для активной ручной коррекции стиками (отпусти для фиксации).
    /// </summary>
    public class CalibrationTool : MonoBehaviour
    {
        private enum Stage { WaitA, WaitB, Done }

        [Header("Ссылки")]
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private Transform projectRoot;
        [SerializeField] private Transform rightController;
        [SerializeField] private Transform head;
        [SerializeField] private Material lineMaterial;

        [Header("Опорные точки (проектные X, Z в метрах)")]
        [SerializeField] private Vector2 refA = new Vector2(0f, 0f);
        [SerializeField] private Vector2 refB = new Vector2(5.83f, 0f);

        [Header("Контрольные точки P1..P5 (X, Z)")]
        [SerializeField]
        private Vector2[] checkPoints =
        {
            new Vector2(0f, 0f), new Vector2(5.83f, 0f), new Vector2(0f, 6.47f),
            new Vector2(5.83f, 10.04f), new Vector2(3.00f, 10.04f)
        };

        [Header("Длины для линий-подсказок (стены S1 и S2)")]
        [SerializeField] private float lengthX = 5.83f;
        [SerializeField] private float lengthZ = 6.47f;

        [Header("Ручная коррекция")]
        [SerializeField] private float shiftSpeed = 0.05f;   // м/с
        [SerializeField] private float rotateSpeed = 2f;     // градусов/с
        [SerializeField] private float deadzone = 0.25f;
        [SerializeField] private float limit = 0.10f;        // допуск ТЗ, м

        private InputAction recordRef, recordCheck, resetBtn, shiftStick, rotStick, restartChecks, adjustHold;
        private Stage stage = Stage.WaitA;
        private Vector3 worldA;
        private int checkIndex;
        private readonly List<float> errors = new List<float>();
        private bool adjusting;

        private void OnEnable()
        {
            recordRef = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/primaryButton");
            recordCheck = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/secondaryButton");
            resetBtn = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/thumbstickClicked");
            shiftStick = new InputAction(type: InputActionType.Value, binding: "<XRController>{RightHand}/thumbstick", expectedControlType: "Vector2");
            rotStick = new InputAction(type: InputActionType.Value, binding: "<XRController>{LeftHand}/thumbstick", expectedControlType: "Vector2");
            restartChecks = new InputAction(type: InputActionType.Button, binding: "<XRController>{RightHand}/thumbstickClicked");

            adjustHold = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/gripPressed");
            adjustHold.Enable();

            recordRef.Enable();
            recordCheck.Enable();
            resetBtn.Enable();
            shiftStick.Enable();
            rotStick.Enable();
            restartChecks.Enable();
        }

        private void OnDisable()
        {
            recordRef.Dispose();
            recordCheck.Dispose();
            resetBtn.Dispose();
            shiftStick.Dispose();
            rotStick.Dispose();
            restartChecks.Dispose();
            adjustHold.Dispose();
        }

        private void Start()
        {
            BuildVisuals();
            Debug.Log("[Align] ready. Put controller on point A and press left X");
        }

        private void Update()
        {
            if (recordRef.WasPressedThisFrame()) OnRecordReference();
            if (recordCheck.WasPressedThisFrame()) OnRecordCheck();
            if (resetBtn.WasPressedThisFrame()) OnReset();

            if (restartChecks.WasPressedThisFrame())
            {
                checkIndex = 0;
                errors.Clear();
                Debug.Log("[Align] checks restarted. Stand on P1 and press left Y");
            }

            ManualAdjust();
        }

        private void OnRecordReference()
        {
            Vector3 p = rightController.position;
            if (stage == Stage.Done) stage = Stage.WaitA;

            if (stage == Stage.WaitA)
            {
                worldA = p;
                stage = Stage.WaitB;
                Debug.Log($"[Align] point A recorded {p.ToString("F3")}. Now go to point B and press left X");
            }
            else
            {
                var res = alignment.CalibrateTwoPoints(worldA, refA, p, refB);
                stage = res.Success ? Stage.Done : Stage.WaitA;
                checkIndex = 0;
                errors.Clear();
                Debug.Log(res.Success
                    ? "[Align] calibration done. Look at the red/blue lines, then check points with left Y"
                    : "[Align] calibration failed, start again from point A");
            }
        }

        private void OnRecordCheck()
        {
            if (!alignment.Current.Success)
            {
                Debug.LogWarning("[Align] calibrate first (left X on points A and B)");
                return;
            }

            Vector3 local = projectRoot.InverseTransformPoint(rightController.position);
            Vector2 expected = checkPoints[checkIndex];
            float err = new Vector2(local.x - expected.x, local.z - expected.y).magnitude;
            errors.Add(err);

            Debug.Log($"[Align] CHECK P{checkIndex + 1}: expected ({expected.x:F2}; {expected.y:F2}) " +
                      $"measured ({local.x:F3}; {local.z:F3}) error={err:F3} m");

            checkIndex++;
            if (checkIndex < checkPoints.Length)
                Debug.Log($"[Align] next: stand on P{checkIndex + 1} ({checkPoints[checkIndex].x:F2}; {checkPoints[checkIndex].y:F2}) and press left Y");
            if (checkIndex >= checkPoints.Length)
            {
                float max = 0f, sum = 0f;
                foreach (float e in errors) { max = Mathf.Max(max, e); sum += e; }
                Debug.Log($"[Align] RESULT: max={max:F3} m mean={sum / errors.Count:F3} m " +
                          $"{(max <= limit ? "PASS" : "FAIL")} (limit {limit:F2} m)");
                checkIndex = 0;
                errors.Clear();
            }
        }

        private void OnReset()
        {
            alignment.Reset();
            stage = Stage.WaitA;
            checkIndex = 0;
            errors.Clear();
        }

        private void ManualAdjust()
        {
            if (!alignment.Current.Success) return;

            if (!adjustHold.IsPressed())
            {
                if (adjusting)
                {
                    var c = alignment.Current;
                    Debug.Log($"[Align] manual correction: offset={c.Offset.ToString("F3")} rotY={c.RotationY:F2}");
                }
                adjusting = false;
                return;
            }

            Vector2 s = shiftStick.ReadValue<Vector2>();
            float r = rotStick.ReadValue<Vector2>().x;
            if (s.magnitude < deadzone) s = Vector2.zero;
            if (Mathf.Abs(r) < deadzone) r = 0f;

            bool now = s != Vector2.zero || r != 0f;
            if (now)
            {
                Vector3 fwd = head.forward; fwd.y = 0f; fwd.Normalize();
                Vector3 right = head.right; right.y = 0f; right.Normalize();
                Vector3 offset = (right * s.x + fwd * s.y) * shiftSpeed * Time.deltaTime;
                alignment.ApplyManualOffset(offset, r * rotateSpeed * Time.deltaTime);
            }

            adjusting = now;
        }

        // Линии вдоль стен S1 (красная, ось X) и S2 (синяя, ось Z), жёлтые метки на P1..P5, шарик на контроллере.
        private void BuildVisuals()
        {
            MakeBox(projectRoot, new Vector3(lengthX * 0.5f, 0.01f, 0f), new Vector3(lengthX, 0.02f, 0.02f), Color.red);
            MakeBox(projectRoot, new Vector3(0f, 0.01f, lengthZ * 0.5f), new Vector3(0.02f, 0.02f, lengthZ), Color.blue);
            foreach (Vector2 p in checkPoints)
                MakeBox(projectRoot, new Vector3(p.x, 0.005f, p.y), new Vector3(0.12f, 0.01f, 0.12f), Color.yellow);

            GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(ball.GetComponent<Collider>());
            ball.transform.SetParent(rightController, false);
            ball.transform.localScale = Vector3.one * 0.02f;
            ball.GetComponent<Renderer>().material = new Material(lineMaterial) { color = Color.green };
        }

        private void MakeBox(Transform parent, Vector3 localPos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().material = new Material(lineMaterial) { color = color };
        }
    }
}