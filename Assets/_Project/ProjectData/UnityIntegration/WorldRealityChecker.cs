// Переходник от проверки реальности «в координатах мира» к IRealityCollisionChecker (FR-105, FR-207).
// Координаты проекта (план x/z и высота y) считаются относительно корня предпросмотра (ProjectPreview.ViewRoot),
// а сервис реальности A (IRealityService.IsBlocked(Bounds)) работает в координатах мира сессии MR.
// Переходник берёт коробку предмета в координатах проекта, переводит её 8 углов в мир через корень
// (с учётом его поворота, сдвига и масштаба) и передаёт сервису осевую коробку Bounds, которая их охватывает.
//
// Сборка ProjectData.UnityIntegration не видит код A (он в Assembly-CSharp), поэтому сервис передаётся
// функцией. Подключение в сцене MR (скрипт рядом с кодом A):
//     preview.ExternalReality = new WorldRealityChecker(() => preview.ViewRoot, b => reality.IsBlocked(b));

using System;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public sealed class WorldRealityChecker : IRealityCollisionChecker
    {
        /// <summary>Сколько метров срезать с каждой стороны коробки: предмет вплотную к реальной стене не считается «в стене».</summary>
        public const float DefaultTolerance = 0.03f;

        private readonly Func<Transform> _root;
        private readonly Func<Bounds, bool> _isBlockedWorld;
        private readonly string _reason;

        public float Tolerance { get; set; }

        /// <param name="root">Корень проекта в сцене (ProjectPreview.ViewRoot). null - координаты проекта совпадают с миром.</param>
        /// <param name="isBlockedWorld">Проверка в координатах мира, например IRealityService.IsBlocked.</param>
        /// <param name="reason">Текст для пользователя, когда место занято.</param>
        public WorldRealityChecker(Func<Transform> root, Func<Bounds, bool> isBlockedWorld,
            string reason = "Пересекается с реальной стеной или крупным предметом.")
        {
            if (isBlockedWorld == null) throw new ArgumentNullException(nameof(isBlockedWorld));
            _root = root;
            _isBlockedWorld = isBlockedWorld;
            _reason = reason;
            Tolerance = DefaultTolerance;
        }

        public bool IsBlocked(float centerX, float centerY, float centerZ,
            float sizeX, float sizeY, float sizeZ, float yawDegrees, out string reason)
        {
            Bounds world = ToWorld(_root != null ? _root() : null, centerX, centerY, centerZ,
                sizeX, sizeY, sizeZ, yawDegrees, Tolerance);
            bool blocked = _isBlockedWorld(world);
            reason = blocked ? _reason : null;
            return blocked;
        }

        /// <summary>Осевая коробка в мире, охватывающая повёрнутую коробку проекта.</summary>
        public static Bounds ToWorld(Transform root, float centerX, float centerY, float centerZ,
            float sizeX, float sizeY, float sizeZ, float yawDegrees, float tolerance)
        {
            float hx = Mathf.Max(0.001f, sizeX / 2f - tolerance);
            float hy = Mathf.Max(0.001f, sizeY / 2f - tolerance);
            float hz = Mathf.Max(0.001f, sizeZ / 2f - tolerance);
            Quaternion yaw = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 center = new Vector3(centerX, centerY, centerZ);

            Bounds b = default(Bounds);
            for (int i = 0; i < 8; i++)
            {
                Vector3 local = center + yaw * new Vector3(
                    (i & 1) == 0 ? -hx : hx,
                    (i & 2) == 0 ? -hy : hy,
                    (i & 4) == 0 ? -hz : hz);
                Vector3 world = root != null ? root.TransformPoint(local) : local;
                if (i == 0) b = new Bounds(world, Vector3.zero);
                else b.Encapsulate(world);
            }
            return b;
        }
    }
}
