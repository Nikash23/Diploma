// Рисует проект для просмотра на телефоне: пол, стены с настоящими окнами и дверями, мебель, колонны.
// Только показывает: проект не меняет. Всё лежит внутри одного корня Root, поэтому в AR (следующий шаг)
// достаточно будет поставить этот корень на настоящий пол.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Mobile
{
    /// <summary>Метка на объекте сцены: какой это элемент проекта.</summary>
    public sealed class ProjectElement : MonoBehaviour
    {
        public string Id;
        public bool IsFloor;
    }

    public sealed class ProjectSceneView
    {
        private sealed class CutWall
        {
            public GameObject Root;
            public Wall Wall;
            public float Nx, Nz;
        }

        private static readonly Color SkyColor = new Color(0.80f, 0.89f, 0.97f, 1f);
        private static readonly Color SelectColor = new Color(0.24f, 0.86f, 0.59f, 0.35f);

        private readonly ICatalogService _catalog;
        private readonly List<CutWall> _cutWalls = new List<CutWall>();
        private readonly Dictionary<string, GameObject> _objects = new Dictionary<string, GameObject>();
        private readonly Dictionary<Color, Material> _transparent = new Dictionary<Color, Material>();
        private Project _project;
        private bool _sky;
        private GameObject _selection;

        public Transform Root { get; private set; }

        public ProjectSceneView(ICatalogService catalog) { _catalog = catalog; }

        public void Clear()
        {
            if (Root != null) Object.Destroy(Root.gameObject);
            Root = null;
            _selection = null;
            _cutWalls.Clear();
            _objects.Clear();
        }

        /// <summary>
        /// Рисует проект заново внутри stage. hiddenLayers - слои, которые пользователь скрыл.
        /// floorVisible = false - пол не рисуется (в AR виден настоящий), но касания по нему работают.
        /// fitted - проект подогнан под чужую комнату: видно только то, что поместилось, часть предметов переставлена. sky - за окнами небо, а не то, что видит камера.
        /// </summary>
        public void Show(Project project, ICollection<string> hiddenLayers, Transform stage, bool floorVisible = true,
            RoomFitResult fitted = null, bool sky = false)
        {
            Clear();
            _project = project;
            _sky = sky;
            Root = new GameObject("Проект " + project.Name).transform;
            Root.SetParent(stage, false);

            bool architecture = !hiddenLayers.Contains(LayerIds.Architecture);
            foreach (Room r in project.Rooms)
            {
                DrawPlane(r, true);
                if (!floorVisible) Root.GetChild(Root.childCount - 1).GetComponent<Renderer>().enabled = false;
                if (architecture) DrawPlane(r, false);
            }
            if (architecture) foreach (Wall w in project.Walls) DrawWall(w);
            foreach (PlacedObject o in project.Objects)
                if (!hiddenLayers.Contains(o.Layer ?? LayerIds.Furniture) && (fitted == null || fitted.Items.Contains(o.Id))) DrawObject(o, fitted);
        }

        /// <summary>Прячет стены между камерой и комнатой. cutaway = false - показать все (вид изнутри).</summary>
        public void UpdateCutaway(Vector3 camera, bool cutaway)
        {
            if (Root == null) return;
            Vector3 local = Root.InverseTransformPoint(camera);
            foreach (CutWall c in _cutWalls)
            {
                bool visible = !cutaway || !WallCutaway.Hides(c.Wall, c.Nx, c.Nz, local.x, local.z);
                if (c.Root.activeSelf != visible) c.Root.SetActive(visible);
            }
        }

        /// <summary>Подсвечивает предмет. null - снять подсветку.</summary>
        public void Select(string objectId)
        {
            if (_selection != null) Object.Destroy(_selection);
            _selection = null;
            GameObject target;
            if (objectId == null || !_objects.TryGetValue(objectId, out target)) return;
            var box = target.GetComponentInChildren<BoxCollider>();
            if (box == null) return;
            _selection = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _selection.name = "Выбрано";
            Object.DestroyImmediate(_selection.GetComponent<Collider>());
            _selection.transform.SetParent(box.transform, false);
            _selection.transform.localPosition = box.center;
            _selection.transform.localScale = box.size * 1.02f;
            Paint(_selection, SelectColor);
        }

        // ---------- архитектура ----------

        private Room RoomOf(Wall w) { return w.RoomId == null ? null : _project.Rooms.Find(r => r.Id == w.RoomId); }

        private void DrawWall(Wall w)
        {
            Vector3 a = new Vector3(w.A.X, 0f, w.A.Z), d = new Vector3(w.B.X - w.A.X, 0f, w.B.Z - w.A.Z);
            if (d.magnitude < 0.001f) return;
            Room room = RoomOf(w);
            a.y = room != null ? room.Elevation : (_project.Rooms.Count > 0 ? _project.Rooms[0].Elevation : 0f);

            var root = new GameObject("Стена");
            root.transform.SetParent(Root, false);
            root.transform.localPosition = a;
            root.transform.localRotation = Quaternion.Euler(0f, Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg, 0f);

            string material = MaterialRules.GetMaterialId(_project, w.Id, MaterialSlots.Surface);
            Color color = material != null ? ProjectPreview.MaterialColor(material) : new Color(0.88f, 0.86f, 0.82f);
            List<Opening> openings = WallRules.OpeningsOf(_project, w.Id);
            foreach (WallPiece p in WallPieces.Build(w, openings))
            {
                GameObject piece = Box(root.transform, new Vector3((p.From + p.To) / 2f, (p.Bottom + p.Top) / 2f, 0f),
                    new Vector3(p.Width, p.Height, w.Thickness));
                ContentLibrary.Apply(piece.GetComponent<Renderer>(), material, color, new Vector2(p.Width, p.Height));
            }
            int inside = OpeningLook.InsideOf(w, room);
            foreach (Opening o in openings)
            {
                GameObject view = OpeningLook.Build(root.transform, o, new Vector3(o.Offset + o.Width / 2f, o.SillHeight, 0f),
                    w.Thickness, inside, _sky ? Transparent(SkyColor) : null);
                var box = view.AddComponent<BoxCollider>();   // сквозь окно предметы касанием не выбираются
                box.center = new Vector3(0f, o.Height / 2f, 0f);
                box.size = new Vector3(o.Width, o.Height, 0.05f);
            }

            float nx, nz;
            if (WallCutaway.TryOutward(w, room, out nx, out nz))
                _cutWalls.Add(new CutWall { Root = root, Wall = w, Nx = nx, Nz = nz });
        }

        private void DrawPlane(Room r, bool floor)
        {
            int[] triangles = FloorShape.Triangulate(r.Boundary);
            int n = r.Boundary.Count;
            var vertices = new Vector3[n];
            var normals = new Vector3[n];
            var uv = new Vector2[n];
            float y = r.Elevation + (floor ? 0f : r.Height);
            for (int i = 0; i < n; i++)
            {
                vertices[i] = new Vector3(r.Boundary[i].X, y, r.Boundary[i].Z);
                normals[i] = floor ? Vector3.up : Vector3.down;
                uv[i] = new Vector2(r.Boundary[i].X, r.Boundary[i].Z);
            }
            // В Unity видна та сторона, где обход по часовой: у пола сверху, у потолка только снизу.
            if (floor)
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int t = triangles[i + 1];
                    triangles[i + 1] = triangles[i + 2];
                    triangles[i + 2] = t;
                }
            if (triangles.Length == 0) Debug.LogWarning("[Телефон] контур помещения «" + r.Name + "» неправильный, пол не нарисован.");
            var mesh = new Mesh { name = floor ? "Пол" : "Потолок", vertices = vertices, normals = normals, uv = uv, triangles = triangles };
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = mesh.name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(Root, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<Renderer>();
            string material = MaterialRules.GetMaterialId(_project, r.Id, floor ? MaterialSlots.Floor : MaterialSlots.Ceiling);
            Color fallback = floor ? new Color(0.55f, 0.53f, 0.50f) : new Color(0.93f, 0.93f, 0.95f);
            ContentLibrary.Apply(renderer, material, material != null ? ProjectPreview.MaterialColor(material) : fallback, Vector2.one);
            if (floor)
            {
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
                go.AddComponent<ProjectElement>().IsFloor = true;
            }
            else renderer.shadowCastingMode = ShadowCastingMode.Off;   // иначе потолок закрыл бы комнату от света
        }

        // ---------- предметы ----------

        private void DrawObject(PlacedObject o, RoomFitResult fitted)
        {
            CatalogItem item = _catalog != null ? _catalog.GetItem(o.CatalogId) : null;
            Vector3 scale = new Vector3(Mathf.Abs(o.Scale.X), Mathf.Abs(o.Scale.Y), Mathf.Abs(o.Scale.Z));
            Vector3 size = item != null ? new Vector3(item.Size.X, item.Size.Y, item.Size.Z) : Vector3.one * 0.8f;
            size = Vector3.Scale(size, scale);
            PlacementRule rule = item != null ? item.Placement : PlacementRule.Floor;
            // Точка привязки: пол - центр основания, стена - центр задней стороны, потолок - центр верха.
            Vector3 center = rule == PlacementRule.Wall ? new Vector3(0f, 0f, size.z / 2f)
                : new Vector3(0f, rule == PlacementRule.Ceiling ? -size.y / 2f : size.y / 2f, 0f);

            var root = new GameObject(item != null ? item.Name : o.CatalogId);
            root.transform.SetParent(Root, false);
            root.transform.localPosition = new Vector3(o.Position.X, o.Position.Y, o.Position.Z);
            root.transform.localRotation = Quaternion.Euler(o.Rotation.X, o.Rotation.Y, o.Rotation.Z);
            ItemPlace moved;
            if (fitted != null && fitted.Moved.TryGetValue(o.Id, out moved))
            {
                root.transform.localPosition = new Vector3(moved.X, o.Position.Y, moved.Z);
                root.transform.localRotation = Quaternion.Euler(o.Rotation.X, moved.Yaw, o.Rotation.Z);
            }
            root.AddComponent<ProjectElement>().Id = o.Id;
            _objects[o.Id] = root;

            string materialId = MaterialRules.GetMaterialId(_project, o.Id, MaterialSlots.Surface);
            GameObject prefab = item != null && rule == PlacementRule.Floor ? ContentLibrary.GetPrefab(item.PrefabKey) : null;
            if (prefab != null)
            {
                GameObject model = ContentLibrary.Spawn(prefab, root.transform, item.Id);
                model.transform.localScale = Vector3.Scale(model.transform.localScale, scale);
                foreach (Collider c in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
                if (materialId != null)
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
                        Dress(r, materialId);
                else FurnitureLook.Apply(model, root.transform);
            }
            else if (ItemLook.Draw(root.transform, item, scale, materialId) == null)
            {
                GameObject block = Box(root.transform, center, size);
                Object.DestroyImmediate(block.GetComponent<Collider>());
                Color color = StructureRules.IsStructure(o) ? new Color(0.72f, 0.72f, 0.70f) : new Color(0.62f, 0.55f, 0.46f);
                ContentLibrary.Apply(block.GetComponent<Renderer>(), materialId,
                    materialId != null ? ProjectPreview.MaterialColor(materialId) : color, Vector2.one);
            }

            if (rule == PlacementRule.Floor && !StructureRules.IsStructure(o)) FurnitureLook.AddContactShadow(root.transform, size);

            var box = root.AddComponent<BoxCollider>();   // по нему предмет выбирают касанием
            box.center = center;
            box.size = size;
        }

        private static void Dress(Renderer renderer, string materialId)
        {
            Material textured = ContentLibrary.GetMaterial(materialId);
            if (textured == null) { renderer.material.color = ProjectPreview.MaterialColor(materialId); return; }
            var all = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < all.Length; i++) all[i] = textured;
            renderer.sharedMaterials = all;
        }

        private static GameObject Box(Transform parent, Vector3 center, Vector3 size)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            return go;
        }

        // Полупрозрачный цвет: свой шейдер из Resources, он всегда попадает в сборку.
        private Material Transparent(Color color)
        {
            Material m;
            if (_transparent.TryGetValue(color, out m) && m != null) return m;
            m = ProjectPreview.MakeShellMaterial("Прозрачный");
            m.color = color;
            _transparent[color] = m;
            return m;
        }

        public void Paint(GameObject go, Color color)
        {
            var renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = Transparent(color);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }
}
