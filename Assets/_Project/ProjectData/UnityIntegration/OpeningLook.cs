// Двери и окна проекта: рама, створка, ручка, стекло. Один и тот же вид в очках и на телефоне.
//
// Дверь - это дверь из модели Google Lab (C, google_lab.fbx, группа door_group): рама, створка, стекло и ручка
// лежат в Resources/models/google_lab_door.txt (вершины, нормали, треугольники в метрах).
// Проёмы бывают любого размера, поэтому модель не растягивается целиком (ручка и рама стали бы кривыми):
// раздвигаются только прямые части рамы, а толщина профиля и ручка остаются настоящими.
// Окно собрано из той же рамы: глухие стёкла со стойками, а у окна с подоконником ещё и створка с ручкой.
//
// Створка - отдельный объект на петле (OpeningSwing): дверь и окно с ручкой открываются внутрь комнаты.
// Коллайдеров здесь нет: их добавляет тот, кому нужен луч (очки или телефон).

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
            EnsureMaterials();
            var materials = new[] { _metal, glass != null ? glass : _glass, _sill };
            Dress(go, GetMesh(o, thickness, inside, false), materials);
            if (!CanOpen(o)) return go;

            Vector3 hinge;
            float angle;
            Hinge(o, inside, thickness, out hinge, out angle);
            var leaf = new GameObject("Створка");
            leaf.transform.SetParent(go.transform, false);
            leaf.transform.localPosition = hinge;
            Dress(leaf, GetMesh(o, thickness, inside, true), materials);
            leaf.AddComponent<OpeningSwing>().OpenAngle = angle;
            return go;
        }

        private static void Dress(GameObject go, Mesh mesh, Material[] materials)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;   // иначе стекло отбрасывало бы тень, как доска
        }

        /// <summary>Есть ли что открывать: у двери всегда, у окна - если есть створка с ручкой (сплошное остекление глухое).</summary>
        public static bool CanOpen(Opening o)
        {
            if (o == null) return false;
            if (o.Type == OpeningType.Door) return true;
            float k, bar, pane;
            int panes;
            WindowParts(o.Width, o.Height, out k, out bar, out pane, out panes);
            return o.SillHeight > 0.3f && pane > 0.35f && o.Height > 0.5f;
        }

        // Где петля и на какой угол поворачивается створка, чтобы открыться в комнату.
        private static void Hinge(Opening o, int inside, float thickness, out Vector3 hinge, out float angle)
        {
            if (o.Type == OpeningType.Door)
            {
                int side = inside == 0 ? 1 : inside;
                float x = o.Width / 2f - (ModelHalfWidth - 0.7075f) * DoorProfile(o.Width, o.Height);   // петли напротив ручки
                hinge = new Vector3(x, 0f, side * LeafHalf);
                angle = 85f * side;
                return;
            }
            float k, bar, pane;
            int panes;
            WindowParts(o.Width, o.Height, out k, out bar, out pane, out panes);
            int face = inside == 0 ? -1 : inside;
            hinge = new Vector3(-o.Width / 2f + bar, 0f, face * (Mathf.Min(0.04f, thickness / 2f) + 0.012f));
            angle = -75f * face;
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

        private static Mesh GetMesh(Opening o, float thickness, int inside, bool leaf)
        {
            bool door = o.Type == OpeningType.Door;
            bool sill = !door && o.SillHeight > 0.3f, opens = CanOpen(o);
            string key = (door ? "d" : sill ? "s" : "w") + Mm(o.Width) + "x" + Mm(o.Height) + "x" + Mm(thickness) + "i" + inside + (leaf ? "L" : "");
            Mesh mesh;
            if (Meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;

            if (Meshes.Count > 200)   // размеры меняют на ходу: старые формы не копим
            {
                foreach (Mesh old in Meshes.Values) if (old != null) Object.Destroy(old);
                Meshes.Clear();
            }
            var shape = new MeshShape();
            var origin = Vector3.zero;
            float angle;
            if (leaf) Hinge(o, inside, thickness, out origin, out angle);
            if (door && leaf) AddDoorLeaf(shape, o.Width, o.Height);
            else if (door) AddFrame(shape, "frame", 0f, 0f, o.Width, o.Height, DoorProfile(o.Width, o.Height), thickness / 2f + 0.012f);
            else AddWindow(shape, o.Width, o.Height, thickness, inside, sill, opens, leaf);
            mesh = shape.ToMesh((door ? "Дверь " : "Окно ") + key, origin);
            Meshes[key] = mesh;
            return mesh;
        }

        private static int Mm(float metres) { return Mathf.RoundToInt(metres * 1000f); }

        private const float LeafHalf = 0.03f;   // половина толщины дверного полотна

        // Масштаб профиля двери: у узкой двери рама тоньше, чем в модели.
        private static float DoorProfile(float w, float h)
        {
            float k = Mathf.Clamp(Mathf.Min(w / (2f * ModelHalfWidth), h / ModelHeight), 0.6f, 1f);
            return Mathf.Min(k, Mathf.Min(w, h) / 0.6f);   // совсем маленький проём: ещё тоньше
        }

        private static void AddDoorLeaf(MeshShape s, float w, float h)
        {
            float k = DoorProfile(w, h);
            const float leaf = LeafHalf;
            AddFrame(s, "leaf", 0f, 0f, w, h, k, leaf);
            float side = (ModelHalfWidth - 0.605f) * k;
            s.Box(1, new Vector3(-w / 2f + side, 0.142f * k, -0.006f), new Vector3(w / 2f - side, h - 0.118f * k, 0.006f));

            float x = -(w / 2f - (ModelHalfWidth + HandleX) * k);
            float y = Mathf.Min(Mathf.Clamp(h * HandleY / ModelHeight, 0.95f, 1.55f), h * 0.6f);
            float size = Mathf.Min(Mathf.Max(k, 0.8f), w / 0.6f);
            AddHandle(s, x, y, leaf, size, -1, false);
            AddHandle(s, x, y, leaf, size, 1, false);
        }

        private static void WindowParts(float w, float h, out float k, out float bar, out float pane, out int panes)
        {
            k = Mathf.Min(0.5f, Mathf.Min(w, h) / 0.8f);
            bar = ModelProfile * k;
            panes = Mathf.Max(1, Mathf.CeilToInt(w / 1.6f - 0.2f));
            pane = (w - bar * (panes + 1)) / panes;
        }

        // leaf - только открывающаяся створка (первая слева), иначе всё остальное.
        private static void AddWindow(MeshShape s, float w, float h, float thickness, int inside, bool sill, bool opens, bool leaf)
        {
            float k, bar, pane;
            int panes;
            WindowParts(w, h, out k, out bar, out pane, out panes);
            float depth = Mathf.Min(0.04f, thickness / 2f);
            if (!leaf) AddFrame(s, "frame", 0f, 0f, w, h, k, depth);

            for (int i = 0; i < panes; i++)
            {
                float from = -w / 2f + bar + i * (pane + bar);
                if (i > 0 && !leaf) s.Box(0, new Vector3(from - bar, bar * 0.5f, -depth * 0.95f), new Vector3(from, h - bar * 0.5f, depth * 0.95f));
                float bottom = 0.0955f * k, top = h - 0.0665f * k, edge = 0.004f;
                bool moving = opens && i == 0;
                if (moving != leaf) continue;
                if (leaf)
                {
                    const float sash = 0.035f;
                    float half = depth + 0.012f;
                    int side = inside == 0 ? -1 : inside;
                    s.Box(0, new Vector3(from, bottom, -half), new Vector3(from + sash, top, half));
                    s.Box(0, new Vector3(from + pane - sash, bottom, -half), new Vector3(from + pane, top, half));
                    s.Box(0, new Vector3(from + sash, bottom, -half), new Vector3(from + pane - sash, bottom + sash, half));
                    s.Box(0, new Vector3(from + sash, top - sash, -half), new Vector3(from + pane - sash, top, half));
                    AddHandle(s, from + pane - sash * 0.5f, h * 0.5f, half, 0.7f, side, true);
                    edge = -sash + 0.004f;   // стекло держится в створке и открывается вместе с ней
                }
                s.Box(1, new Vector3(from - edge, bottom - edge, -0.006f), new Vector3(from + pane + edge, top + edge, 0.006f));
            }
            if (leaf) return;

            if (!sill || inside == 0) return;
            float wall = thickness / 2f, front = wall + 0.12f;
            AddBoard(s, w / 2f, 0f, 0.02f, depth, front, inside);                       // доска в глубине проёма
            AddBoard(s, w / 2f + 0.05f, -0.02f, 0.0195f, wall, front, inside);          // выступ в комнату
        }

        // Доска подоконника от near до far (расстояние от оси стены) с той стороны, где комната.
        private static void AddBoard(MeshShape s, float halfWidth, float bottom, float top, float near, float far, int inside)
        {
            s.Box(2, new Vector3(-halfWidth, bottom, inside > 0 ? near : -far), new Vector3(halfWidth, top, inside > 0 ? far : -near));
        }

        /// <summary>Рама или створка из модели под размер w x h: k - масштаб профиля, half - половина глубины.</summary>
        private static void AddFrame(MeshShape s, string part, float cx, float y0, float w, float h, float k, float half)
        {
            Part p = Get(part);
            if (p == null) return;
            float middleZ = part == "frame" ? 0.029f : 0.030f;
            s.Add(0, p.v, p.n, p.t, v => new Vector3(
                cx + Mathf.Sign(v.x) * (w / 2f - (ModelHalfWidth - Mathf.Abs(v.x - 0.001f)) * k),
                y0 + (v.y < ModelHeight / 2f ? v.y * k : h - (ModelHeight - v.y) * k),
                v.z < middleZ ? -half : half), n => n, false);
        }

        /// <summary>Ручка из модели. side - с какой стороны полотна (-1 как в модели, +1 с обратной), down - рычагом вниз (окно).</summary>
        private static void AddHandle(MeshShape s, float x, float y, float face, float size, int side, bool down)
        {
            Part p = Get("handle");
            if (p == null) return;
            s.Add(0, p.v, p.n, p.t, v =>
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
    }
}
