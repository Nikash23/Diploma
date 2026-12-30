// Двери и окна проекта: рама, створка, ручка, стекло. Один и тот же вид в очках и на телефоне.
//
// Дверь - это дверь из модели Google Lab (C, google_lab.fbx, группа door_group): рама, створка, стекло и ручка
// лежат в Resources/models/google_lab_door.txt (вершины, нормали, треугольники в метрах).
// Проёмы бывают любого размера, поэтому модель не растягивается целиком (ручка и рама стали бы кривыми):
// раздвигаются только прямые части рамы, а толщина профиля и ручка остаются настоящими.
// Окно собрано из той же рамы: глухие стёкла со стойками, а у окна с подоконником ещё и створка с ручкой.
//
// Коллайдеров здесь нет: выбирается по-прежнему вся стена.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class OpeningLook
    {
        [Serializable] private class Part { public string name; public float[] v; public float[] n; public int[] t; }
        [Serializable] private class Model { public Part[] parts; }

        // Размеры двери в модели, метры.
        private const float ModelHalfWidth = 0.8235f, ModelHeight = 2.9744f, ModelProfile = 0.116f;
        private const float HandleX = -0.662f, HandleY = 1.5635f, HandleBack = -0.072f;

        // Цвета - из материалов модели: Material.006 (металл) и Realistic glass (стекло).
        private static readonly Color MetalColor = new Color(0.647f, 0.635f, 0.635f);
        private static readonly Color GlassColor = new Color(0.545f, 0.729f, 0.906f, 0.196f);
        private static readonly Color SillColor = new Color(0.92f, 0.92f, 0.90f);

        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        private static Model _model;
        private static Material _metal, _glass, _sill;

        /// <summary>
        /// Ставит дверь или окно в проём. at - середина нижнего края проёма на оси стены (в координатах parent,
        /// X вдоль стены). inside - где комната: +1 со стороны +Z, -1 со стороны -Z, 0 - неизвестно.
        /// glass - своё «стекло» (телефон показывает за окном небо), null - обычное.
        /// </summary>
        public static GameObject Build(Transform parent, Opening o, Vector3 at, float thickness, int inside, Material glass = null)
        {
            var go = new GameObject((o.Type == OpeningType.Door ? "Дверь " : "Окно ") + o.Id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = GetMesh(o, thickness, inside);
            var renderer = go.AddComponent<MeshRenderer>();
            EnsureMaterials();
            renderer.sharedMaterials = new[] { _metal, glass != null ? glass : _glass, _sill };
            renderer.shadowCastingMode = ShadowCastingMode.Off;   // иначе стекло отбрасывало бы тень, как доска
            return go;
        }

        /// <summary>С какой стороны стены комната: +1 - со стороны +Z стены, -1 - со стороны -Z, 0 - перегородка.</summary>
        public static int InsideOf(Wall w, Room room)
        {
            float nx, nz;
            if (!WallCutaway.TryOutward(w, room, out nx, out nz)) return 0;
            float outward = nx * -(w.B.Z - w.A.Z) + nz * (w.B.X - w.A.X);   // локальная ось Z стены
            return outward > 0f ? -1 : 1;
        }

        private static void EnsureMaterials()
        {
            if (_metal == null) _metal = Surface("Рама", MetalColor, 0.71f);
            if (_sill == null) _sill = Surface("Подоконник", SillColor, 0.45f);
            if (_glass != null) return;
            Shader shader = Shader.Find("XrInterior/OpeningGlass");
            _glass = shader != null && shader.isSupported ? new Material(shader) { name = "Стекло" } : ProjectPreview.MakeShellMaterial("Стекло");
            _glass.SetColor("_Color", GlassColor);
            _glass.renderQueue = (int)RenderQueue.Transparent;
        }

        private static Material Surface(string name, Color color, float smoothness)
        {
            var source = Resources.Load<Material>("SurfaceBase");
            Material m = source != null ? new Material(source) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = name;
            m.color = color;
            m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        // ---------- форма ----------

        private static Mesh GetMesh(Opening o, float thickness, int inside)
        {
            bool door = o.Type == OpeningType.Door;
            bool sill = !door && o.SillHeight > 0.3f;
            string key = (door ? "d" : sill ? "s" : "w") + Mm(o.Width) + "x" + Mm(o.Height) + "x" + Mm(thickness) + "i" + inside;
            Mesh mesh;
            if (Meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;

            if (Meshes.Count > 200)   // размеры меняют на ходу: старые формы не копим
            {
                foreach (Mesh old in Meshes.Values) if (old != null) Object.Destroy(old);
                Meshes.Clear();
            }
            var shape = new Shape();
            if (door) AddDoor(shape, o.Width, o.Height, thickness);
            else AddWindow(shape, o.Width, o.Height, thickness, inside, sill);
            mesh = shape.ToMesh((door ? "Дверь " : "Окно ") + key);
            Meshes[key] = mesh;
            return mesh;
        }

        private static int Mm(float metres) { return Mathf.RoundToInt(metres * 1000f); }

        private static void AddDoor(Shape s, float w, float h, float thickness)
        {
            float k = Mathf.Clamp(Mathf.Min(w / (2f * ModelHalfWidth), h / ModelHeight), 0.6f, 1f);
            k = Mathf.Min(k, Mathf.Min(w, h) / 0.6f);   // совсем маленький проём: профиль тоже тоньше
            const float leaf = 0.03f;
            AddFrame(s, "frame", 0f, 0f, w, h, k, thickness / 2f + 0.012f);
            AddFrame(s, "leaf", 0f, 0f, w, h, k, leaf);
            float side = (ModelHalfWidth - 0.605f) * k;
            s.Box(1, new Vector3(-w / 2f + side, 0.142f * k, -0.006f), new Vector3(w / 2f - side, h - 0.118f * k, 0.006f));

            float x = -(w / 2f - (ModelHalfWidth + HandleX) * k);
            float y = Mathf.Min(Mathf.Clamp(h * HandleY / ModelHeight, 0.95f, 1.55f), h * 0.6f);
            float size = Mathf.Min(Mathf.Max(k, 0.8f), w / 0.6f);
            AddHandle(s, x, y, leaf, size, -1, false);
            AddHandle(s, x, y, leaf, size, 1, false);
        }

        private static void AddWindow(Shape s, float w, float h, float thickness, int inside, bool sill)
        {
            float k = Mathf.Min(0.5f, Mathf.Min(w, h) / 0.8f);
            float bar = ModelProfile * k, depth = Mathf.Min(0.04f, thickness / 2f);
            AddFrame(s, "frame", 0f, 0f, w, h, k, depth);

            int panes = Mathf.Max(1, Mathf.CeilToInt(w / 1.6f - 0.2f));
            float pane = (w - bar * (panes + 1)) / panes;
            for (int i = 0; i < panes; i++)
            {
                float from = -w / 2f + bar + i * (pane + bar);
                if (i > 0) s.Box(0, new Vector3(from - bar, bar * 0.5f, -depth * 0.95f), new Vector3(from, h - bar * 0.5f, depth * 0.95f));
                float bottom = 0.0955f * k, top = h - 0.0665f * k, edge = 0.004f;
                if (sill && i == 0 && pane > 0.35f && h > 0.5f)   // открывающаяся створка с ручкой
                {
                    const float sash = 0.035f;
                    float half = depth + 0.012f;
                    int side = inside == 0 ? -1 : inside;
                    s.Box(0, new Vector3(from, bottom, -half), new Vector3(from + sash, top, half));
                    s.Box(0, new Vector3(from + pane - sash, bottom, -half), new Vector3(from + pane, top, half));
                    s.Box(0, new Vector3(from + sash, bottom, -half), new Vector3(from + pane - sash, bottom + sash, half));
                    s.Box(0, new Vector3(from + sash, top - sash, -half), new Vector3(from + pane - sash, top, half));
                    AddHandle(s, from + pane - sash * 0.5f, h * 0.5f, half, 0.7f, side, true);
                }
                s.Box(1, new Vector3(from - edge, bottom - edge, -0.006f), new Vector3(from + pane + edge, top + edge, 0.006f));
            }

            if (!sill || inside == 0) return;
            float wall = thickness / 2f, front = wall + 0.12f;
            AddBoard(s, w / 2f, 0f, 0.02f, depth, front, inside);                       // доска в глубине проёма
            AddBoard(s, w / 2f + 0.05f, -0.02f, 0.0195f, wall, front, inside);          // выступ в комнату
        }

        // Доска подоконника от near до far (расстояние от оси стены) с той стороны, где комната.
        private static void AddBoard(Shape s, float halfWidth, float bottom, float top, float near, float far, int inside)
        {
            s.Box(2, new Vector3(-halfWidth, bottom, inside > 0 ? near : -far), new Vector3(halfWidth, top, inside > 0 ? far : -near));
        }

        /// <summary>Рама или створка из модели под размер w x h: k - масштаб профиля, half - половина глубины.</summary>
        private static void AddFrame(Shape s, string part, float cx, float y0, float w, float h, float k, float half)
        {
            Part p = Get(part);
            if (p == null) return;
            float middleZ = part == "frame" ? 0.029f : 0.030f;
            s.Add(0, p, v => new Vector3(
                cx + Mathf.Sign(v.x) * (w / 2f - (ModelHalfWidth - Mathf.Abs(v.x - 0.001f)) * k),
                y0 + (v.y < ModelHeight / 2f ? v.y * k : h - (ModelHeight - v.y) * k),
                v.z < middleZ ? -half : half), n => n, false);
        }

        /// <summary>Ручка из модели. side - с какой стороны полотна (-1 как в модели, +1 с обратной), down - рычагом вниз (окно).</summary>
        private static void AddHandle(Shape s, float x, float y, float face, float size, int side, bool down)
        {
            Part p = Get("handle");
            if (p == null) return;
            s.Add(0, p, v =>
            {
                Vector3 d = Turn(new Vector3(v.x - HandleX, v.y - HandleY, 0f), down) * size;
                return new Vector3(x + d.x, y + d.y, side * (face + (HandleBack - v.z) * size));
            }, n =>
            {
                Vector3 d = Turn(n, down);
                return new Vector3(d.x, d.y, side > 0 ? -n.z : n.z);
            }, side > 0);
        }

        private static Vector3 Turn(Vector3 v, bool down) { return down ? new Vector3(v.y, -v.x, v.z) : v; }

        private static Part Get(string name)
        {
            if (_model == null || _model.parts == null)
            {
                var text = Resources.Load<TextAsset>("models/google_lab_door");
                if (text == null)
                {
                    Debug.LogWarning("[B] нет Resources/models/google_lab_door.txt, двери и окна будут без рам.");
                    _model = new Model { parts = new Part[0] };
                }
                else _model = JsonUtility.FromJson<Model>(text.text);
            }
            return Array.Find(_model.parts, p => p.name == name);
        }

        // Накопитель вершин: 0 - металл, 1 - стекло, 2 - подоконник.
        private sealed class Shape
        {
            private readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
            private readonly List<int>[] _t = { new List<int>(), new List<int>(), new List<int>() };

            public void Add(int material, Part p, Func<Vector3, Vector3> place, Func<Vector3, Vector3> turn, bool mirrored)
            {
                int start = _v.Count;
                for (int i = 0; i + 2 < p.v.Length; i += 3)
                {
                    _v.Add(place(new Vector3(p.v[i], p.v[i + 1], p.v[i + 2])));
                    _n.Add(turn(new Vector3(p.n[i], p.n[i + 1], p.n[i + 2])).normalized);
                }
                for (int i = 0; i + 2 < p.t.Length; i += 3)   // отражённую деталь обходим в другую сторону, иначе она вывернута
                {
                    _t[material].Add(start + p.t[i]);
                    _t[material].Add(start + p.t[i + (mirrored ? 2 : 1)]);
                    _t[material].Add(start + p.t[i + (mirrored ? 1 : 2)]);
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

            private void Face(int material, Vector3 corner, Vector3 up, Vector3 right)
            {
                int i = _v.Count;
                Vector3 normal = Vector3.Cross(up, right).normalized;
                _v.Add(corner); _v.Add(corner + up); _v.Add(corner + up + right); _v.Add(corner + right);
                for (int k = 0; k < 4; k++) _n.Add(normal);
                _t[material].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }

            public Mesh ToMesh(string name)
            {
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
}
