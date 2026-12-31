// Как выглядит выбранное: голубые тонкие рамки и контур вместо прежних жёлтых полос и кубиков.
//  - предмет: контур по форме модели и рамка с подсветкой на полу под ним;
//  - стена: тонкая рамка по краю и лёгкая голубая заливка с обеих сторон;
//  - дверь и окно: рамка вокруг проёма;
//  - пол и потолок: линия вдоль стен и заливка.
// Коллайдеров нет, чтобы не мешать лучу и хвату.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class SelectionLook
    {
        private static Material _line, _tint, _outline;
        private static bool _noOutline;

        private static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        private static Material Line
        {
            get
            {
                if (_line == null)
                {
                    _line = ProjectPreview.MakeShellMaterial("Рамка выбора");
                    _line.SetColor("_Color", UiTheme.Accent);
                }
                return _line;
            }
        }

        private static Material Tint
        {
            get
            {
                if (_tint == null)
                {
                    _tint = ProjectPreview.MakeShellMaterial("Заливка выбора");
                    _tint.SetColor("_Color", WithAlpha(UiTheme.Accent, 0.16f));
                }
                return _tint;
            }
        }

        private static Material Outline
        {
            get
            {
                if (_outline != null || _noOutline) return _outline;
                Shader shader = Shader.Find("XrInterior/SelectionOutline");
                if (shader == null || !shader.isSupported) { _noOutline = true; return null; }
                _outline = new Material(shader) { name = "Контур выбора" };
                _outline.SetColor("_Color", UiTheme.Accent);
                return _outline;
            }
        }

        // Сетка своя у каждой рамки: удаляется вместе с ней (OwnedMesh).
        private static GameObject Make(string name, Transform parent, MeshShape shape)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Mesh mesh = shape.ToMesh(name, Vector3.zero);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<OwnedMesh>().Mesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { Line, Tint, Line };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        // Прямоугольная рамка в плоскости XY: от min до max, полоса width внутрь, по глубине от z0 до z1.
        private static void Border(MeshShape s, Vector2 min, Vector2 max, float width, float z0, float z1)
        {
            s.Box(0, new Vector3(min.x, min.y, z0), new Vector3(max.x, min.y + width, z1));
            s.Box(0, new Vector3(min.x, max.y - width, z0), new Vector3(max.x, max.y, z1));
            s.Box(0, new Vector3(min.x, min.y + width, z0), new Vector3(min.x + width, max.y - width, z1));
            s.Box(0, new Vector3(max.x - width, min.y + width, z0), new Vector3(max.x, max.y - width, z1));
        }

        /// <summary>Стена. Корень стоит в её середине; pieces - куски стены вокруг проёмов (null - стена сплошная).</summary>
        public static GameObject Wall(Transform root, float length, float bottom, float height, float thickness, List<WallPiece> pieces)
        {
            var s = new MeshShape();
            float face = thickness / 2f + 0.004f, half = length / 2f - thickness / 2f;
            const float inset = 0.03f;   // от пола, потолка и углов, иначе рамка прячется в соседних стенах
            if (half < 0.05f) half = length / 2f;
            for (int side = -1; side <= 1; side += 2)
            {
                float z0 = side > 0 ? face : -face - 0.006f, z1 = side > 0 ? face + 0.006f : -face;
                Border(s, new Vector2(-half + inset, bottom + inset), new Vector2(half - inset, bottom + height - inset), 0.018f, z0, z1);
                float t0 = side > 0 ? thickness / 2f + 0.002f : -thickness / 2f - 0.0035f, t1 = t0 + 0.0015f;
                if (pieces == null) s.Box(1, new Vector3(-half, bottom, t0), new Vector3(half, bottom + height, t1));
                else
                    foreach (WallPiece p in pieces)
                        s.Box(1, new Vector3(Mathf.Max(-half, p.From - length / 2f), bottom + p.Bottom, t0),
                            new Vector3(Mathf.Min(half, p.To - length / 2f), bottom + p.Top, t1));
            }
            return Make("Выбрана", root, s);
        }

        /// <summary>Рамка вокруг окна или двери. Начало координат - середина нижнего края проёма.</summary>
        public static GameObject Opening(Transform view, float width, float height, float thickness, bool sill)
        {
            var s = new MeshShape();
            const float gap = 0.012f, line = 0.022f, deep = 0.008f;
            float z = thickness / 2f + 0.012f, left = -width / 2f - gap - line, right = width / 2f + gap + line, top = height + gap + line;
            for (int side = -1; side <= 1; side += 2)   // тонкая рамка с обеих сторон стены
            {
                float z0 = side > 0 ? z : -z - deep, z1 = z0 + deep;
                s.Box(0, new Vector3(left, 0f, z0), new Vector3(left + line, top, z1));
                s.Box(0, new Vector3(right - line, 0f, z0), new Vector3(right, top, z1));
                s.Box(0, new Vector3(left + line, top - line, z0), new Vector3(right - line, top, z1));
                if (sill) s.Box(0, new Vector3(left + line, 0f, z0), new Vector3(right - line, line, z1));   // у двери снизу порог
            }
            return Make("Выбран", view, s);
        }

        /// <summary>
        /// Пол или потолок: заливка по всему контуру и линия вдоль стен. triangles - разбиение контура boundary против часовой
        /// стрелки на плане; outer и inner - края линии (точки по порядку, как у контура).
        /// </summary>
        public static GameObject RoomPart(Transform root, IList<PlanPoint> boundary, int[] triangles, IList<PlanPoint> outer, IList<PlanPoint> inner, float y, bool floor)
        {
            var s = new MeshShape();
            float lift = floor ? 1f : -1f;   // пол виден сверху, потолок - снизу
            for (int i = 0; i + 2 < triangles.Length; i += 3)
                s.Flat(1, At(boundary[triangles[i]], y + lift * 0.004f), At(boundary[triangles[i + 1]], y + lift * 0.004f), At(boundary[triangles[i + 2]], y + lift * 0.004f), floor);
            float line = y + lift * 0.008f;
            for (int i = 0, n = outer.Count; i < n; i++)
            {
                int k = (i + 1) % n;
                s.Flat(0, At(outer[i], line), At(outer[k], line), At(inner[k], line), floor);
                s.Flat(0, At(outer[i], line), At(inner[k], line), At(inner[i], line), floor);
            }
            return Make("Выбран", root, s);
        }

        private static Vector3 At(PlanPoint p, float y) { return new Vector3(p.X, y, p.Z); }

        /// <summary>
        /// Предмет. Возвращает все части выделения (их включают и выключают вместе). model - модель или null: тогда рамка
        /// идёт по рёбрам блока. footprint - предмет стоит на полу, под ним рамка.
        /// </summary>
        public static List<GameObject> Item(Transform root, GameObject model, Vector3 center, Vector3 size, bool footprint)
        {
            var parts = new List<GameObject>();
            if (model != null && Outline != null)
            {
                foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.sharedMesh == null || filter.GetComponent<Renderer>() == null) continue;
                    var hull = new GameObject("Контур");
                    hull.transform.SetParent(filter.transform, false);
                    hull.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var renderer = hull.AddComponent<MeshRenderer>();
                    var all = new Material[Mathf.Max(1, filter.sharedMesh.subMeshCount)];
                    for (int i = 0; i < all.Length; i++) all[i] = Outline;
                    renderer.sharedMaterials = all;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    parts.Add(hull);
                }
            }

            var s = new MeshShape();
            if (parts.Count == 0) Edges(s, center, size + Vector3.one * 0.02f, 0.012f);
            if (footprint)
            {
                float x = size.x / 2f + 0.06f, z = size.z / 2f + 0.06f, y0 = 0.006f, y1 = 0.010f;
                const float line = 0.014f;
                s.Box(1, new Vector3(-x, y0, -z), new Vector3(x, y0 + 0.002f, z));
                s.Box(0, new Vector3(-x, y0, -z), new Vector3(x, y1, -z + line));
                s.Box(0, new Vector3(-x, y0, z - line), new Vector3(x, y1, z));
                s.Box(0, new Vector3(-x, y0, -z + line), new Vector3(-x + line, y1, z - line));
                s.Box(0, new Vector3(x - line, y0, -z + line), new Vector3(x, y1, z - line));
            }
            if (parts.Count == 0 || footprint) parts.Add(Make("Выбран", root, s));
            return parts;
        }

        // Двенадцать рёбер коробки.
        private static void Edges(MeshShape s, Vector3 c, Vector3 size, float line)
        {
            Vector3 h = size / 2f;
            for (int a = -1; a <= 1; a += 2)
                for (int b = -1; b <= 1; b += 2)
                {
                    Bar(s, new Vector3(c.x, c.y + a * h.y, c.z + b * h.z), new Vector3(size.x + line, line, line));
                    Bar(s, new Vector3(c.x + a * h.x, c.y, c.z + b * h.z), new Vector3(line, size.y - line, line));
                    Bar(s, new Vector3(c.x + a * h.x, c.y + b * h.y, c.z), new Vector3(line, line, size.z - line));
                }
        }

        private static void Bar(MeshShape s, Vector3 center, Vector3 size)
        {
            s.Box(0, center - size / 2f, center + size / 2f);
        }
    }
}
