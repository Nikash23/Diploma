using System.Collections.Generic;
using UnityEngine;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XrInterior.ProjectData;

namespace XRInterior.Reality
{
    /// <summary>
    /// Проверка запретных зон (A-07, FR-207 и FR-105). Владелец: разработчик A.
    /// Реализует интерфейс B IRealityCollisionChecker поверх данных скана (RealityService).
    /// Запрещено: пересекать стену, пересекать крупный реальный объём (стол и т.п.),
    /// выходить за контур комнаты (колонны входят в контур), пересекать пол и потолок.
    /// Координаты в вызове от B - проектные (внутри ProjectRoot). Внутри пересчитываются в мир.
    /// </summary>
    public class RealityCollisionChecker : MonoBehaviour, IRealityCollisionChecker
    {
        [Header("Ссылки (если пусто, ищутся в сцене)")]
        [SerializeField] private RealityService reality;
        [SerializeField] private Transform projectRoot;
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private ModeService modeService;

        [Header("Допуски")]
        [Tooltip("Касание или заход меньше этого значения не считается пересечением, м.")]
        [SerializeField] private float tolerance = 0.02f;

        [Header("Что проверять")]
        [SerializeField] private bool checkWalls = true;
        [SerializeField] private bool checkVolumes = true;
        [SerializeField] private bool checkRoomContour = true;
        [SerializeField] private bool checkFloorAndCeiling = true;

        [Header("Когда данных нет")]
        [Tooltip("MR без привязки проекта: ставить нельзя.")]
        [SerializeField] private bool blockWithoutAlignment = true;
        [Tooltip("Скан не загружен: ставить нельзя.")]
        [SerializeField] private bool blockWithoutScan = true;
        [Tooltip("В VR реальность не проверяется.")]
        [SerializeField] private bool checkInVr = false;

        [Header("Тонкости скана")]
        [Tooltip("Метки объёмов MRUK, которые не считаются препятствием.")]
        [SerializeField] private string[] ignoredVolumeLabels = { "WALL_ART", "GLOBAL_MESH", "INVISIBLE_WALL_FACE" };
        [Tooltip("Минимальный размер объёма по каждой оси, м (мелкие шумы скана игнорируются).")]
        [SerializeField] private float minVolumeSize = 0.05f;

        private void Awake()
        {
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (alignment == null) alignment = FindFirstObjectByType<AlignmentService>();
            if (modeService == null) modeService = FindFirstObjectByType<ModeService>();
        }

        // ---------- интерфейс B (проектные координаты) ----------

        public bool IsBlocked(float centerX, float centerY, float centerZ,
                              float sizeX, float sizeY, float sizeZ,
                              float yawDegrees, out string reason)
        {
            reason = null;

            if (!checkInVr && modeService != null && modeService.CurrentMode == AppMode.VR)
                return false;

            if (projectRoot == null)
            {
                reason = "Проект не привязан к комнате (нет ProjectRoot).";
                return blockWithoutAlignment;
            }
            if (alignment != null && !alignment.Current.Success)
            {
                reason = "Проект не совмещён с комнатой. Сначала выполните калибровку.";
                return blockWithoutAlignment;
            }

            Vector3 scale = projectRoot.lossyScale;
            Vector3 worldCenter = projectRoot.TransformPoint(new Vector3(centerX, centerY, centerZ));
            Quaternion worldYaw = Quaternion.Euler(0f, projectRoot.eulerAngles.y + yawDegrees, 0f);
            Vector3 worldSize = new Vector3(
                sizeX * Mathf.Abs(scale.x), sizeY * Mathf.Abs(scale.y), sizeZ * Mathf.Abs(scale.z));

            return IsBlockedWorld(worldCenter, worldYaw, worldSize, out reason);
        }

        // ---------- ядро (мировые координаты) ----------

        /// <summary>
        /// Проверка коробки в мировых координатах. rotation берётся только по оси Y
        /// (предметы проекта повёрнуты вокруг вертикали).
        /// </summary>
        public bool IsBlockedWorld(Vector3 center, Quaternion rotation, Vector3 size, out string reason)
        {
            reason = null;

            if (reality == null || reality.GetTrackingState() != TrackingState.Good)
            {
                reason = "Скан помещения не загружен.";
                return blockWithoutScan;
            }

            Quaternion yaw = Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);
            Vector3 half = new Vector3(
                Mathf.Max(0f, size.x * 0.5f - tolerance),
                Mathf.Max(0f, size.y * 0.5f - tolerance),
                Mathf.Max(0f, size.z * 0.5f - tolerance));

            // 1) пол и потолок
            if (checkFloorAndCeiling && reality.RoomHeight > 0.5f)
            {
                if (center.y - half.y < reality.FloorY - tolerance)
                {
                    reason = "Ниже пола.";
                    return true;
                }
                if (center.y + half.y > reality.CeilingY + tolerance)
                {
                    reason = "Выше потолка.";
                    return true;
                }
            }

            // 2) крупные объёмы: стол, шкаф и т.п.
            if (checkVolumes)
            {
                IReadOnlyList<RealVolume> volumes = reality.GetVolumes();
                for (int i = 0; i < volumes.Count; i++)
                {
                    RealVolume v = volumes[i];
                    if (IsIgnored(v.Label)) continue;
                    if (v.Size.x < minVolumeSize || v.Size.y < minVolumeSize || v.Size.z < minVolumeSize) continue;

                    if (ZoneMath.BoxesIntersect(center, yaw, half, v.Center, v.Rotation, v.Size * 0.5f))
                    {
                        reason = $"Пересекается с реальным объектом: {v.Label} ({v.Id}).";
                        return true;
                    }
                }
            }

            // 3) стены (тонкая плоскость по лицевой поверхности стены)
            if (checkWalls)
            {
                IReadOnlyList<RealPlane> planes = reality.GetPlanes();
                for (int i = 0; i < planes.Count; i++)
                {
                    RealPlane p = planes[i];
                    if (p.Type != RealSurfaceType.Wall) continue;

                    Vector3 slabHalf = new Vector3(p.Size.x * 0.5f, p.Size.y * 0.5f, 0.005f);
                    if (ZoneMath.BoxesIntersect(center, yaw, half, p.Center, p.Rotation, slabHalf))
                    {
                        reason = $"Пересекается с реальной стеной ({p.Id}).";
                        return true;
                    }
                }
            }

            // 4) контур комнаты (стены между отсканированными участками и колонны)
            if (checkRoomContour)
            {
                IReadOnlyList<Vector2> outline = reality.GetFloorOutline();
                if (outline != null && outline.Count >= 3)
                {
                    if (!ZoneMath.PointInPolygon(new Vector2(center.x, center.z), outline))
                    {
                        reason = "Вне контура комнаты.";
                        return true;
                    }

                    // рёбра контура не должны заходить в основание предмета
                    float angle = yaw.eulerAngles.y * Mathf.Deg2Rad;
                    Vector2 right = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
                    Vector2 forward = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                    Vector2 c = new Vector2(center.x, center.z);

                    for (int i = 0; i < outline.Count; i++)
                    {
                        Vector2 a = ToLocal(outline[i] - c, right, forward);
                        Vector2 b = ToLocal(outline[(i + 1) % outline.Count] - c, right, forward);
                        if (ZoneMath.SegmentHitsRect(a, b, half.x, half.z))
                        {
                            reason = "Заходит за контур комнаты (стена или колонна).";
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static Vector2 ToLocal(Vector2 v, Vector2 right, Vector2 forward)
        {
            return new Vector2(Vector2.Dot(v, right), Vector2.Dot(v, forward));
        }

        private bool IsIgnored(string label)
        {
            if (ignoredVolumeLabels == null || string.IsNullOrEmpty(label)) return false;
            for (int i = 0; i < ignoredVolumeLabels.Length; i++)
                if (!string.IsNullOrEmpty(ignoredVolumeLabels[i]) && label.Contains(ignoredVolumeLabels[i]))
                    return true;
            return false;
        }
    }
}