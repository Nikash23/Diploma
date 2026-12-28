// Где можно пройти (A-14): пол комнаты разбит на клетки, человек - круг, который не должен задевать мебель и стены.
// Без Unity.

using System;
using System.Collections.Generic;

namespace XrInterior.ProjectData
{
    public sealed class WalkMap
    {
        private readonly float _x0, _z0, _step;
        private readonly int _nx, _nz;
        private readonly float[] _wall;      // расстояние до стены, вне комнаты -1
        private readonly bool[] _door;       // клетки перед дверью, отсюда начинается путь
        private readonly bool[] _blocked, _reached;
        private readonly int[] _queue;

        public WalkMap(IList<PlanPoint> room, DoorSpot door, float step)
        {
            float maxX, maxZ;
            PlanGeometry.Bounds(room, out _x0, out maxX, out _z0, out maxZ);
            _step = step;
            _nx = (int)((maxX - _x0) / step) + 2;
            _nz = (int)((maxZ - _z0) / step) + 2;
            int n = _nx * _nz;
            _wall = new float[n]; _door = new bool[n]; _blocked = new bool[n]; _reached = new bool[n]; _queue = new int[n];
            FootRect clear = FootRect.FromCorners(door.Clear);
            for (int k = 0, i = 0; k < _nz; k++)
                for (int j = 0; j < _nx; j++, i++)
                {
                    float x = _x0 + j * step, z = _z0 + k * step, along;
                    _wall[i] = -1f;
                    if (!PlanGeometry.Contains(room, x, z)) continue;
                    float d = float.MaxValue;
                    for (int w = 0; w < room.Count; w++)
                        d = Math.Min(d, PlanGeometry.DistanceToSegment(new PlanPoint(x, z), room[w], room[(w + 1) % room.Count], out along));
                    _wall[i] = d;
                    _door[i] = clear.Distance(x, z) < 0.001f;
                }
        }

        /// <summary>
        /// Отмечает всё, куда от двери пройдёт человек шириной width. Клетки перед дверью - начало пути, даже если рядом
        /// мебель, но дойти «до места» прямо с такой тесной клетки нельзя: иначе засчитается дорога через щель.
        /// </summary>
        public void Walk(IList<FootRect> furniture, float width)
        {
            float r = width / 2f - 0.001f;
            for (int i = 0; i < _wall.Length; i++) { _blocked[i] = _wall[i] < r && !_door[i]; _reached[i] = false; }
            foreach (FootRect f in furniture)
            {
                int j0, j1, k0, k1;
                Window(f, r, out j0, out j1, out k0, out k1);
                for (int k = k0; k <= k1; k++)
                    for (int j = j0; j <= j1; j++)
                    {
                        int i = k * _nx + j;
                        if (!_blocked[i] && f.Distance(_x0 + j * _step, _z0 + k * _step) < r) _blocked[i] = true;
                    }
            }
            int head = 0, tail = 0;
            for (int i = 0; i < _door.Length; i++) if (_door[i]) { _reached[i] = true; _queue[tail++] = i; }
            while (head < tail)
            {
                int i = _queue[head++], j = i % _nx, k = i / _nx;
                if (j > 0) Visit(i - 1, ref tail);
                if (j < _nx - 1) Visit(i + 1, ref tail);
                if (k > 0) Visit(i - _nx, ref tail);
                if (k < _nz - 1) Visit(i + _nx, ref tail);
            }
        }

        private void Visit(int i, ref int tail)
        {
            if (_reached[i] || _blocked[i]) return;
            _reached[i] = true;
            _queue[tail++] = i;
        }

        /// <summary>После Walk: человек дошёл вплотную к этому месту. near - половина ширины прохода.</summary>
        public bool Reached(FootRect place, float near)
        {
            int j0, j1, k0, k1;
            Window(place, near, out j0, out j1, out k0, out k1);
            for (int k = k0; k <= k1; k++)
                for (int j = j0; j <= j1; j++)
                    if (_reached[k * _nx + j] && !_blocked[k * _nx + j] && place.Distance(_x0 + j * _step, _z0 + k * _step) <= near) return true;
            return false;
        }

        private void Window(FootRect f, float margin, out int j0, out int j1, out int k0, out int k1)
        {
            float hx = f.HalfX * Math.Abs(f.Cos) + f.HalfZ * Math.Abs(f.Sin) + margin, hz = f.HalfX * Math.Abs(f.Sin) + f.HalfZ * Math.Abs(f.Cos) + margin;
            j0 = Math.Max(0, (int)((f.X - hx - _x0) / _step)); j1 = Math.Min(_nx - 1, (int)((f.X + hx - _x0) / _step) + 1);
            k0 = Math.Max(0, (int)((f.Z - hz - _z0) / _step)); k1 = Math.Min(_nz - 1, (int)((f.Z + hz - _z0) / _step) + 1);
        }
    }
}
