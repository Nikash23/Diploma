using System;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using XRInterior.Contracts;

namespace XRInterior.Alignment
{
    /// <summary>
    /// Привязка проекта к комнате (A-05). Владелец: разработчик A.
    /// Двигает projectRoot. Поворот делается вокруг начала координат проекта.
    /// Между запусками привязку хранит AnchorStore (A-06).
    /// </summary>
    public class AlignmentService : MonoBehaviour, IAlignmentService
    {
        [SerializeField] private Transform projectRoot;
        [Tooltip("AnchorStore (A-06). Если пусто, ищется на этом же объекте.")]
        [SerializeField] private AnchorStore anchorStore;

        [Tooltip("Высота пола, если MRUK ещё не загрузил комнату. При Floor-origin это 0.")]
        [SerializeField] private float fallbackFloorY = 0f;

        [Tooltip("Отказ, если расстояние A–B отличается от проектного больше этого значения, м.")]
        [SerializeField] private float maxBaselineError = 0.10f;

        public AlignmentResult Current { get; private set; }
        public event Action<AlignmentResult> AlignmentChanged;

        private void Awake()
        {
            if (projectRoot != null) projectRoot.gameObject.SetActive(false);
        }

        // Метод из контракта: угол + направление стены (проектная ось X).
        public AlignmentResult Calibrate(Vector3 cornerPosition, Vector3 wallDirection)
        {
            wallDirection.y = 0f;
            if (wallDirection.sqrMagnitude < 1e-6f)
            {
                Debug.LogWarning("[Align] Calibrate: wall direction is zero");
                return new AlignmentResult { Success = false };
            }
            Vector3 b = cornerPosition + wallDirection.normalized;
            return CalibrateTwoPoints(cornerPosition, Vector2.zero, b, Vector2.right);
        }

        // Основной метод: две точки с известными проектными координатами (X, Z).
        public AlignmentResult CalibrateTwoPoints(Vector3 worldA, Vector2 localA,
                                                  Vector3 worldB, Vector2 localB)
        {
            Vector2 worldVec = new Vector2(worldB.x - worldA.x, worldB.z - worldA.z);
            Vector2 localVec = localB - localA;

            if (worldVec.magnitude < 0.5f || localVec.magnitude < 0.5f)
            {
                Debug.LogWarning("[Align] points are too close, calibration rejected");
                return new AlignmentResult { Success = false };
            }

            float worldAngle = Mathf.Atan2(worldVec.y, worldVec.x) * Mathf.Rad2Deg;
            float localAngle = Mathf.Atan2(localVec.y, localVec.x) * Mathf.Rad2Deg;
            float rotY = Mathf.DeltaAngle(worldAngle, localAngle);

            // Опора на середину отрезка A–B: ошибка базы делится поровну между A и B.
            Quaternion rot = Quaternion.Euler(0f, rotY, 0f);
            Vector3 midWorld = (worldA + worldB) * 0.5f;
            Vector2 midLocal2 = (localA + localB) * 0.5f;
            Vector3 midLocal = new Vector3(midLocal2.x, 0f, midLocal2.y);
            Vector3 pos = midWorld - rot * midLocal;
            // Пол проекта = пол комнаты (а не высота контроллера в руке).
            pos.y = GetFloorY();

            float lengthError = Mathf.Abs(worldVec.magnitude - localVec.magnitude);
            Debug.Log($"[Align] distance between points: measured {worldVec.magnitude:F3} m, expected {localVec.magnitude:F3} m");
            if (lengthError > maxBaselineError)
            {
                Debug.LogWarning($"[Align] REJECTED: distance differs by {lengthError:F3} m (limit {maxBaselineError:F2} m). Check marks or Ref A/Ref B");
                return new AlignmentResult { Success = false };
            }
            float quality = Mathf.Clamp01(1f - lengthError / 0.10f) * 100f;

            Debug.Log($"[Align] calibrated: offset={pos.ToString("F3")} rotY={rotY:F2} " +
                      $"baseline error={lengthError:F3} m quality={quality:F0}");

            return Apply(pos, rotY, quality);
        }

        // Высота пола: из MRUK (пол комнаты), если комната загружена, иначе fallbackFloorY.
        private float GetFloorY()
        {
            MRUK mruk = MRUK.Instance;
            if (mruk != null)
            {
                MRUKRoom room = mruk.GetCurrentRoom();
                if (room != null && room.FloorAnchor != null)
                    return room.FloorAnchor.transform.position.y;
            }
            Debug.Log($"[Align] MRUK floor not found, using fallback floor y={fallbackFloorY:F2}");
            return fallbackFloorY;
        }

        // Ручная коррекция: сдвиг в метрах (мировые оси) и поворот вокруг начала проекта.
        public void ApplyManualOffset(Vector3 offset, float rotationYDegrees)
        {
            if (!Current.Success) return;
            Apply(Current.Offset + offset, Current.RotationY + rotationYDegrees, Current.Quality);
        }

        // Сохранить текущую привязку как spatial anchor (A-06).
        public void SaveAnchor()
        {
            var store = anchorStore != null ? anchorStore : GetComponent<AnchorStore>();
            if (store == null)
            {
                Debug.LogWarning("[Align] SaveAnchor: set AnchorStore in the Inspector or add it to this object");
                return;
            }
            store.Save();
        }

        // Применить привязку, восстановленную по anchor (вызывает AnchorStore).
        public AlignmentResult ApplyRestored(Vector3 position, float rotationY,
                                             float quality, string anchorId)
        {
            return Apply(position, rotationY, quality, anchorId);
        }

        public void Reset()
        {
            Current = default;
            if (projectRoot != null) projectRoot.gameObject.SetActive(false);
            Debug.Log("[Align] reset");
            AlignmentChanged?.Invoke(Current);
        }

        private AlignmentResult Apply(Vector3 pos, float rotY, float quality, string anchorId = "")
        {
            projectRoot.SetPositionAndRotation(pos, Quaternion.Euler(0f, rotY, 0f));
            projectRoot.gameObject.SetActive(true);
            Current = new AlignmentResult
            {
                Success = true,
                Offset = pos,
                RotationY = rotY,
                Quality = quality,
                AnchorId = anchorId
            };
            AlignmentChanged?.Invoke(Current);
            return Current;
        }
    }
}