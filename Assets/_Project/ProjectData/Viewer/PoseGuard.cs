// Защита от скачков AR (A-14, FR-304). Без Unity, проверяется тестами и записью с настоящего телефона.
//
// ARCore узнаёт место по картинке с камеры. Если смотреть в однотонный пол или быстро повернуться, он теряет место,
// а потом «находит» его неправильно: за один кадр телефон в его расчётах переносится на несколько метров и поворачивается.
// Комната при этом стоит на месте, но человеку кажется, что улетела она.
//
// Скачок виден сразу: рука не может за кадр сдвинуть телефон на полметра. Насколько телефон повернулся за этот кадр
// на самом деле, говорит датчик поворота. Верить ему можно только в этот миг: за минуту он сам уплывает на 20 градусов
// (запись с Xiaomi 15T от 29 декабря, 18:39), поэтому между скачками комнату по нему не поворачиваем никогда.
// Если ARCore сам вернулся на правильное место, поправка снимается.
// Результат - поправка: правильное место = Rotate(место по ARCore, Yaw) + (X, Y, Z).

using System;

namespace XrInterior.ProjectData
{
    public struct Turn
    {
        public float X, Y, Z, W;
        public Turn(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Turn Back { get { return new Turn(-X, -Y, -Z, W); } }

        public static Turn operator *(Turn a, Turn b)
        {
            return new Turn(a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y, a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W, a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
        }

        public float Angle { get { return (float)(2.0 * Math.Acos(Math.Min(1.0, Math.Abs(W))) * 180.0 / Math.PI); } }
        /// <summary>Поворот вокруг вертикали, градусы.</summary>
        public float Heading { get { return PoseGuard.Wrap((float)(2.0 * Math.Atan2(Y, W) * 180.0 / Math.PI)); } }
    }

    public sealed class PoseGuard
    {
        /// <summary>За кадр телефон не сдвигается дальше: 15 см и ещё 2 м/с.</summary>
        public const float JumpMeters = 0.15f, HandSpeed = 2f;
        private const float HomeHeading = 12f, DoubtAt = 0.5f, MaxUnsure = 2f, SettledTime = 1f;

        private bool _started, _hadSensor, _homeKnown, _gap, _home, _canGoHome;
        private float _time, _heading, _homeTime, _homeHeading, _unsure;
        private float _homeYaw, _homeX, _homeZ;   // поправка на верном месте: не ноль, если человек показывал углы
        private float _px, _py, _pz;
        private Turn _sensor;

        public float Yaw { get; private set; }
        public float X { get; private set; }
        public float Y { get; private set; }
        public float Z { get; private set; }
        /// <summary>Телефон терял место надолго. Направление верное, а сдвиг мог потеряться: пусть человек покажет любой угол.</summary>
        public bool Doubt { get { return _unsure >= DoubtAt; } }
        /// <summary>Сколько скачков отменено.</summary>
        public int Jumps { get; private set; }

        public PoseGuard() { Reset(); }

        public void Reset()
        {
            Yaw = X = Y = Z = _homeYaw = _homeX = _homeZ = 0f;
            _started = _gap = _homeKnown = false;
            _home = _canGoHome = true;
            _homeTime = _unsure = 0f;
            Jumps = 0;
        }

        /// <summary>
        /// Каждый кадр. x, y, z, camera - где камера по мнению ARCore (оси Unity); sensor - датчик поворота Android как есть,
        /// null - датчика нет: тогда отменяются только скачки.
        /// </summary>
        public void Frame(float time, bool tracking, float x, float y, float z, Turn camera, Turn? sensor)
        {
            if (!tracking) { if (_started) _gap = true; return; }
            Turn s = sensor ?? new Turn(0f, 0f, 0f, 1f);
            float heading = (sensor.HasValue ? camera * ToUnity(s).Back : camera).Heading;
            if (_started && _hadSensor != sensor.HasValue) _homeKnown = false;
            bool changed = _started && _hadSensor != sensor.HasValue;   // датчик пропал или появился: сравнивать не с чем
            _hadSensor = sensor.HasValue;
            if (!_started || changed)
            {
                _started = true;
                Remember(time, x, y, z, heading, s);
                return;
            }
            float dt = Math.Max(1e-3f, time - _time), limit = JumpMeters + HandSpeed * Math.Min(dt, 0.25f);
            float dx = x - _px, dy = y - _py, dz = z - _pz;
            if (_gap || dx * dx + dy * dy + dz * dz > limit * limit)
            {
                if (_gap) _unsure += 0.3f + dt; else _unsure += 0.15f;
                _unsure = Math.Min(_unsure, MaxUnsure);
                Jumps++;
                Cancel(x, y, z, heading, sensor.HasValue, limit);
                _gap = false;
                _homeTime = 0f;
            }
            else if (_home && !Doubt)
            {
                if ((_homeTime += dt) > SettledTime) _unsure = 0f;
                // На быстром повороте датчик и камера расходятся из-за запаздывания, поэтому запоминаем только в покое.
                bool calm = (s * _sensor.Back).Angle < 20f * dt;
                if (calm) _homeHeading = !_homeKnown ? heading : Wrap(_homeHeading + Wrap(heading - _homeHeading) * Math.Min(1f, dt / 2f));
                _homeKnown |= calm;
            }
            Remember(time, x, y, z, heading, s);
        }

        /// <summary>Человек показал настоящую точку: камера сдвигается на dx, dz, сомнений больше нет.</summary>
        public void Settle(float dx, float dz)
        {
            X += dx;
            Z += dz;
            Settled();
        }

        /// <summary>Человек показал вторую точку: всё поворачивается вокруг первой (x, z).</summary>
        public void TurnAround(float x, float z, float degrees)
        {
            PlanPoint p = RoomAlignment.Rotate(new PlanPoint(X - x, Z - z), degrees);
            Yaw = Wrap(Yaw + degrees);
            X = p.X + x;
            Z = p.Z + z;
            Settled();
        }

        private void Settled()
        {
            _unsure = 0f;
            if (!_home) return;
            _homeYaw = Yaw; _homeX = X; _homeZ = Z;
        }

        /// <summary>Комнату передвинули руками: прежнее «правильное» место ARCore к ней больше не подходит.</summary>
        public void ForgetHome()
        {
            if (!_home) _canGoHome = false;
            _unsure = 0f;
        }

        // Скачок. Либо ARCore вернулся на верное место, либо остаёмся там, где были до скачка.
        private void Cancel(float x, float y, float z, float heading, bool sensor, float limit)
        {
            float wx, wy, wz;
            Apply(_px, _py, _pz, out wx, out wy, out wz);
            float yaw = Wrap(Yaw + _heading - heading);
            PlanPoint h = RoomAlignment.Rotate(new PlanPoint(x, z), _homeYaw);
            float ex = h.X + _homeX - wx, ey = y - wy, ez = h.Z + _homeZ - wz, far = limit + _unsure * 1.5f;
            // Поворот сошёлся сам или показания датчика такие же, как были на верном месте.
            bool known = sensor && _homeKnown && Math.Abs(Wrap(heading - _homeHeading)) < HomeHeading;
            bool same = known || Math.Abs(Wrap(yaw - _homeYaw)) < HomeHeading + 5f * _unsure;
            // Резкий поворот ровно в прежнее направление случайным не бывает: пока место было потеряно, наша оценка могла уйти далеко.
            if (known && Math.Abs(Wrap(heading - _heading)) > 30f) far += 1f;
            if (!_home && _canGoHome && same && ex * ex + ey * ey + ez * ez < far * far)
            {
                Yaw = _homeYaw; X = _homeX; Z = _homeZ; Y = 0f;
                _home = true;
                return;
            }
            _home = false;
            Yaw = yaw;
            KeepAt(x, y, z, wx, wy, wz);
        }

        // Поворот уже выбран: подбирает сдвиг, чтобы место x, y, z попало в wx, wy, wz.
        private void KeepAt(float x, float y, float z, float wx, float wy, float wz)
        {
            PlanPoint p = RoomAlignment.Rotate(new PlanPoint(x, z), Yaw);
            X = wx - p.X;
            Y = wy - y;
            Z = wz - p.Z;
        }

        public void Apply(float x, float y, float z, out float wx, out float wy, out float wz)
        {
            PlanPoint p = RoomAlignment.Rotate(new PlanPoint(x, z), Yaw);
            wx = p.X + X;
            wy = y + Y;
            wz = p.Z + Z;
        }

        private void Remember(float time, float x, float y, float z, float heading, Turn sensor)
        {
            _sensor = sensor;
            _time = time;
            _px = x; _py = y; _pz = z;
            _heading = heading;
        }

        // Android: оси правые, вверх Z, экран смотрит по +Z. Unity: левые, вверх Y, камера смотрит по +Z.
        private static Turn ToUnity(Turn s)
        {
            const float h = 0.70710678f;
            return new Turn(h, 0f, 0f, h) * new Turn(-s.X, -s.Y, s.Z, s.W);
        }

        internal static float Wrap(float a)
        {
            a %= 360f;
            return a > 180f ? a - 360f : a <= -180f ? a + 360f : a;
        }
    }
}
