using System.Collections.Generic;
using UnityEngine;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XRInterior.Reality
{
    /// <summary>
    /// Модели мебели и мягкая тень для предметов редактора B (вид «как настоящее»). Владелец: разработчик A.
    /// Редактор B рисует предмет коробкой («Форма») размером из каталога. Здесь, по событию ObjectViewBuilt:
    /// 1) по prefabKey предмета из каталога (например, furniture/chair_office_01) грузится префаб
    ///    Resources/furniture/chair_office_01 и вписывается ровно в коробку предмета (размер = каталог);
    ///    коробка становится невидимой, но коллайдер остаётся (за него берёт луч и хват XRI);
    /// 2) под напольным предметом кладётся мягкая тень (квад с материалом XRInterior/OcclusionBlobShadow);
    /// 3) предмет с пересечением (B пишет в имени «[пересечение]») подкрашивается красным.
    /// Если префаба нет, остаётся коробка B (с тенью). Если модель уже поставил редактор B (B-08), здесь только тень.
    /// Код B не меняется.
    /// Префаб: корень без поворота и масштаба, перед мебели смотрит в +Z (от стены в комнату), без коллайдеров.
    /// </summary>
    public class FurnitureModelSkin : MonoBehaviour
    {
        [Tooltip("Редактор B. Если пусто, ищется в сцене.")]
        [SerializeField] private ProjectPreview preview;

        [Header("Модели")]
        [Tooltip("Ставить модели вместо коробок.")]
        [SerializeField] private bool useModels = true;
        [Tooltip("Сохранять пропорции модели (true) или растягивать точно по размеру каталога (false).")]
        [SerializeField] private bool keepProportions = true;
        [Tooltip("Цвет подсветки предмета, который пересекается со стеной, предметом или реальностью.")]
        [SerializeField] private Color collisionTint = new Color(1f, 0.3f, 0.3f, 1f);

        [Header("Тень")]
        [Tooltip("Материал с шейдером XRInterior/OcclusionBlobShadow. Пусто: без тени.")]
        [SerializeField] private Material shadowMaterial;
        [Tooltip("Тень больше основания предмета во столько раз.")]
        [SerializeField] private float shadowScale = 1.3f;
        [Tooltip("Высота тени над полом, м (чтобы не мерцала на полу).")]
        [SerializeField] private float shadowLift = 0.01f;

        private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>();
        private readonly HashSet<string> _missingLogged = new HashSet<string>();
        private MaterialPropertyBlock _tint;
        private bool _subscribed;

        private void Awake()
        {
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (preview == null)
            {
                Debug.LogWarning("[Furniture] ProjectPreview not found, models are off");
                enabled = false;
                return;
            }
            preview.ObjectViewBuilt += OnObjectViewBuilt;
            _subscribed = true;
            Debug.Log($"[Furniture] ready: models {useModels}, shadow {(shadowMaterial != null ? shadowMaterial.shader.name : "off")}");
        }

        private void OnDestroy()
        {
            if (_subscribed && preview != null) preview.ObjectViewBuilt -= OnObjectViewBuilt;
        }

        private void OnObjectViewBuilt(GameObject root, PlacedObject o)
        {
            CatalogItem item = preview.Catalog != null ? preview.Catalog.GetItem(o.CatalogId) : null;
            Transform body = root.transform.Find("Форма");
            if (item == null || body == null) return;

            bool collides = root.name.Contains("[пересечение]");
            Vector3 center = body.localPosition;   // центр коробки предмета в координатах корня
            Vector3 size = body.localScale;        // размер из каталога

            // Редактор B (B-08) сам ставит модель напольной мебели («Модель»): тогда только тень.
            bool hasModelFromB = root.transform.Find("Модель") != null;
            GameObject prefab = useModels && !hasModelFromB ? LoadPrefab(item.PrefabKey) : null;
            if (prefab != null)
            {
                GameObject model = Instantiate(prefab, root.transform, false);
                model.name = "Модель";
                // Коллайдеры модели убрать сразу: хват XRI собирает коллайдеры при создании и должен взять только коробку B.
                foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);

                if (Fit(model.transform, root.transform, center, size, item.Placement))
                {
                    Renderer box = body.GetComponent<Renderer>();
                    if (box != null) box.enabled = false;
                    if (collides) Tint(model);
                }
                else
                {
                    Destroy(model);
                }
            }

            if (shadowMaterial != null && item.Placement == PlacementRule.Floor)
                AddShadow(root.transform, center, size);
        }

        private GameObject LoadPrefab(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_prefabs.TryGetValue(key, out GameObject cached)) return cached;
            GameObject prefab = Resources.Load<GameObject>(key);
            _prefabs[key] = prefab;
            if (prefab == null && _missingLogged.Add(key))
                Debug.Log($"[Furniture] no model Resources/{key}, box is used");
            else if (prefab != null)
                Debug.Log($"[Furniture] model loaded: {key}");
            return prefab;
        }

        // Вписать модель в коробку предмета: центр в центр, размер по каталогу.
        private bool Fit(Transform model, Transform root, Vector3 center, Vector3 size, PlacementRule placement)
        {
            if (!LocalBounds(model, root, out Bounds b)) return false;
            Vector3 s = new Vector3(
                size.x / Mathf.Max(b.size.x, 0.001f),
                size.y / Mathf.Max(b.size.y, 0.001f),
                size.z / Mathf.Max(b.size.z, 0.001f));
            if (keepProportions)
            {
                float k = Mathf.Min(s.x, Mathf.Min(s.y, s.z));
                s = new Vector3(k, k, k);
            }
            model.localScale = Vector3.Scale(model.localScale, s);

            if (!LocalBounds(model, root, out b)) return false;
            Vector3 shift = center - b.center;
            if (keepProportions)
            {
                // Модель меньше коробки: прижать к той стороне, которой предмет крепится (пол, потолок, стена).
                if (placement == PlacementRule.Ceiling) shift.y = (center.y + size.y / 2f) - b.max.y;
                else shift.y = (center.y - size.y / 2f) - b.min.y;
                if (placement == PlacementRule.Wall) shift.z = (center.z - size.z / 2f) - b.min.z;
            }
            model.localPosition += shift;
            return true;
        }

        // Границы всех Renderer модели в координатах корня предмета.
        private static bool LocalBounds(Transform model, Transform root, out Bounds result)
        {
            result = new Bounds();
            bool any = false;
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                Bounds lb = r.localBounds;
                Matrix4x4 m = toRoot * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = lb.center + Vector3.Scale(lb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                    else result.Encapsulate(p);
                }
            }
            return any;
        }

        private void Tint(GameObject model)
        {
            if (_tint == null) _tint = new MaterialPropertyBlock();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                r.GetPropertyBlock(_tint);
                _tint.SetColor("_BaseColor", collisionTint);
                _tint.SetColor("_Color", collisionTint);
                r.SetPropertyBlock(_tint);
            }
        }

        private void AddShadow(Transform root, Vector3 center, Vector3 size)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Тень";
            DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(root, false);
            quad.transform.localPosition = new Vector3(center.x, center.y - size.y / 2f + shadowLift, center.z);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(size.x * shadowScale, size.z * shadowScale, 1f);
            Renderer r = quad.GetComponent<Renderer>();
            r.sharedMaterial = shadowMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }
}