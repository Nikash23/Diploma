// Камера, которая облетает комнату: поворот одним пальцем, сдвиг и приближение двумя. Без Unity, только числа.

using System;

namespace XrInterior.ProjectData
{
    public sealed class OrbitView
    {
        public const float MinPitch = 20f, MaxPitch = 89f;

        /// <summary>Поворот вокруг вертикали и наклон вниз, градусы.</summary>
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        /// <summary>Расстояние до точки, на которую смотрит камера, м.</summary>
        public float Distance { get; private set; }
        public Vec3 Target { get; private set; }

        private float _minX, _maxX, _minZ, _maxZ, _minDistance = 1f, _maxDistance = 50f;

        public OrbitView() { Yaw = 30f; Pitch = 50f; Distance = 10f; }

        /// <summary>Ставит камеру так, чтобы помещение целиком вошло в кадр. fov - вертикальный угол камеры, aspect - ширина / высота.</summary>
        public void Fit(float minX, float maxX, float minZ, float maxZ, float floorY, float height, float fov, float aspect)
        {
            _minX = minX; _maxX = maxX; _minZ = minZ; _maxZ = maxZ;
            float w = maxX - minX, d = maxZ - minZ;
            float radius = (float)Math.Sqrt(w * w + d * d + height * height) / 2f;
            double half = fov * Math.PI / 360.0;
            double halfWide = Math.Atan(Math.Tan(half) * aspect);
            Target = new Vec3((minX + maxX) / 2f, floorY + height * 0.3f, (minZ + maxZ) / 2f);
            Distance = radius / (float)Math.Sin(Math.Min(half, halfWide));
            _minDistance = Math.Max(1f, radius * 0.25f);
            _maxDistance = Distance * 2f;
            Yaw = 30f;
            Pitch = 50f;
        }

        public void Rotate(float yaw, float pitch)
        {
            Yaw = (Yaw + yaw) % 360f;
            Pitch = Clamp(Pitch + pitch, MinPitch, MaxPitch);
        }

        /// <summary>factor больше 1 - ближе.</summary>
        public void Zoom(float factor)
        {
            if (factor > 0.01f) Distance = Clamp(Distance / factor, _minDistance, _maxDistance);
        }

        /// <summary>Сдвиг картинки за пальцем: доли высоты экрана вправо и вверх. За пределы помещения точка не уходит.</summary>
        public void Pan(float right, float up, float fov)
        {
            float k = 2f * Distance * (float)Math.Tan(fov * Math.PI / 360.0);
            double y = Yaw * Math.PI / 180.0;
            float cos = (float)Math.Cos(y), sin = (float)Math.Sin(y);
            Target = new Vec3(
                Clamp(Target.X - (cos * right + sin * up) * k, _minX, _maxX), Target.Y,
                Clamp(Target.Z - (-sin * right + cos * up) * k, _minZ, _maxZ));
        }

        public Vec3 Position
        {
            get
            {
                double y = Yaw * Math.PI / 180.0, p = Pitch * Math.PI / 180.0;
                float flat = Distance * (float)Math.Cos(p);
                return new Vec3(Target.X - (float)Math.Sin(y) * flat, Target.Y + Distance * (float)Math.Sin(p), Target.Z - (float)Math.Cos(y) * flat);
            }
        }

        private static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }
    }
}
