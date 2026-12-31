// Простая сборка сеток из кода: коробки, полосы и готовые детали. Нужна дверям, окнам и рамкам выделения.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    /// <summary>Собирает одну форму из деталей и коробок. Номер материала - это номер подсетки (0 … 2).</summary>
    internal sealed class MeshShape
    {
        private readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
        private readonly List<int>[] _t = { new List<int>(), new List<int>(), new List<int>() };

        public void Add(int material, float[] v, float[] n, int[] t, Func<Vector3, Vector3> place, Func<Vector3, Vector3> turn, bool mirrored)
        {
            int start = _v.Count;
            for (int i = 0; i + 2 < v.Length; i += 3)
            {
                _v.Add(place(new Vector3(v[i], v[i + 1], v[i + 2])));
                _n.Add(turn(new Vector3(n[i], n[i + 1], n[i + 2])).normalized);
            }
            for (int i = 0; i + 2 < t.Length; i += 3)   // отражённую деталь обходим в другую сторону, иначе она вывернута
            {
                _t[material].Add(start + t[i]);
                _t[material].Add(start + t[i + (mirrored ? 2 : 1)]);
                _t[material].Add(start + t[i + (mirrored ? 1 : 2)]);
            }
        }

        public void Box(int material, Vector3 min, Vector3 max)
        {
            if (max.x - min.x < 0.001f || max.y - min.y < 0.001f || max.z - min.z < 0.001f) return;
            Face(material, new Vector3(min.x, min.y, min.z), new Vector3(0f, max.y - min.y, 0f), new Vector3(max.x - min.x, 0f, 0f));
            Face(material, new Vector3(max.x, min.y, max.z), new Vector3(0f, max.y - min.y, 0f), new Vector3(min.x - max.x, 0f, 0f));
            Face(material, new Vector3(min.x, min.y, max.z), new Vector3(0f, max.y - min.y, 0f), new Vector3(0f, 0f, min.z - max.z));
            Face(material, new Vector3(max.x, min.y, min.z), new Vector3(0f, max.y - min.y, 0f), new Vector3(0f, 0f, max.z - min.z));
            Face(material, new Vector3(min.x, max.y, min.z), new Vector3(0f, 0f, max.z - min.z), new Vector3(max.x - min.x, 0f, 0f));
            Face(material, new Vector3(min.x, min.y, max.z), new Vector3(0f, 0f, min.z - max.z), new Vector3(max.x - min.x, 0f, 0f));
        }

        /// <summary>Горизонтальный треугольник, видимый сверху (up) или снизу. Порядок точек любой.</summary>
        public void Flat(int material, Vector3 a, Vector3 b, Vector3 c, bool up)
        {
            float turn = (b.z - a.z) * (c.x - a.x) - (b.x - a.x) * (c.z - a.z);   // больше нуля - по часовой стрелке, если смотреть сверху
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c);
            for (int k = 0; k < 3; k++) _n.Add(up ? Vector3.up : Vector3.down);
            _t[material].AddRange((turn > 0f) == up ? new[] { i, i + 1, i + 2 } : new[] { i, i + 2, i + 1 });
        }

        private void Face(int material, Vector3 corner, Vector3 up, Vector3 right)
        {
            int i = _v.Count;
            Vector3 normal = Vector3.Cross(up, right).normalized;
            _v.Add(corner); _v.Add(corner + up); _v.Add(corner + up + right); _v.Add(corner + right);
            for (int k = 0; k < 4; k++) _n.Add(normal);
            _t[material].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        /// <summary>origin - точка, вокруг которой форма будет поворачиваться (петля двери).</summary>
        public Mesh ToMesh(string name, Vector3 origin)
        {
            for (int i = 0; i < _v.Count; i++) _v[i] -= origin;
            var mesh = new Mesh { name = name };
            mesh.SetVertices(_v);
            mesh.SetNormals(_n);
            mesh.SetUVs(0, new List<Vector2>(new Vector2[_v.Count]));
            mesh.subMeshCount = _t.Length;
            for (int i = 0; i < _t.Length; i++) mesh.SetTriangles(_t[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
