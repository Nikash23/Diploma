using System.Collections;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using XRInterior.Contracts;

namespace XRInterior.Reality
{
    /// <summary>
    /// Цифровой двойник комнаты (модель кабинета от C) ставится по скану этой же комнаты. Владелец: разработчик A.
    /// В VR видна модель кабинета ровно на месте настоящего: можно ходить ногами, мебель проекта стоит там же, где в MR.
    /// Как ставится:
    ///  1) у модели берётся пол (объект Floor Name, по умолчанию «floor»): центр, размеры, высота верхней грани;
    ///     и дверь (объект Door Name, по умолчанию «door group»);
    ///  2) у скана: направление стен (средний угол рёбер контура пола с точностью до 90°), прямоугольник вокруг контура,
    ///     высота пола, двери скана (RealityService.GetPlanes, тип Door);
    ///  3) из четырёх поворотов (через 90°) остаются два, где стороны модели совпадают со сторонами скана,
    ///     из них выбирается тот, где дверь модели ближе к двери скана; без двери в скане берётся первый (Flip 180 поправит);
    ///  4) центр пола модели ставится в центр прямоугольника скана, верх пола модели на пол скана.
    ///  5) Fit To Room: если комната другая, стены, пол и потолок модели растягиваются до размеров скана,
    ///     а мебель лаборатории переставляется без изменения размера (LabFitLayout).
    /// Модель обычно лежит внутри VirtualEnvironment: ModeService сам прячет её в MR и показывает в VR.
    /// После нового скана во время работы (кнопка скана в меню, Space Setup) модель ставится заново.
    /// </summary>
    public class TwinAligner : MonoBehaviour
    {
        [Tooltip("Модель кабинета в сцене (корень импортированного FBX).")]
        [SerializeField] private Transform twin;
        [SerializeField] private RealityService reality;

        [Header("Объекты модели")]
        [Tooltip("Имя объекта пола в модели (без учёта регистра).")]
        [SerializeField] private string floorName = "floor";
        [Tooltip("Имя объекта двери в модели (без учёта регистра). Пусто: дверь не используется.")]
        [SerializeField] private string doorName = "door group";

        [Header("Подстройка")]
        [Tooltip("Повернуть модель ещё на 180° (если дверь модели оказалась у противоположной стены).")]
        [SerializeField] private bool flip180 = false;
        [Tooltip("Дополнительный сдвиг модели после совмещения, м (x, y, z мира).")]
        [SerializeField] private Vector3 extraOffset = Vector3.zero;
        [Tooltip("Рёбра контура короче этого не влияют на направление стен, м.")]
        [SerializeField] private float minEdge = 0.3f;
        [Tooltip("Сколько ждать скан, с.")]
        [SerializeField] private float giveUpAfter = 300f;

        [Header("Под любую комнату")]
        [Tooltip("Подогнать лабораторию под скан: стены, пол и потолок растягиваются, мебель переставляется без искажений.")]
        [SerializeField] private bool fitToRoom = true;
        [Tooltip("Показывать мебель лаборатории (выкл: только стены, пол и потолок).")]
        [SerializeField] private bool showLabFurniture = true;
        [Tooltip("Прятать мебель лаборатории там, где по скану стоит настоящая.")]
        [SerializeField] private bool avoidRealFurniture = true;
        [Tooltip("Часть имени объектов, которые надо считать стенами (растягивать), если скрипт принял их за мебель.")]
        [SerializeField] private string[] forceShell = new string[0];
        [Tooltip("Часть имени объектов, которые надо считать мебелью (не растягивать), если скрипт принял их за стены.")]
        [SerializeField] private string[] forceFurniture = new string[0];

        public bool Done { get; private set; }

        // Модель, измеренная один раз в исходном виде (потом её части двигаются, и мерить заново нельзя).
        private bool _measured;
        private Bounds _floor;
        private Vector3? _twinDoor;
        private Transform _fitRoot, _shellRoot;
        private List<LabFitLayout.Group> _groups;
        private readonly List<Transform> _groupRoots = new List<Transform>();

        private bool _subscribed;

        private void OnDestroy()
        {
            if (_subscribed && MRUK.Instance != null) MRUK.Instance.SceneLoadedEvent.RemoveListener(OnSceneLoaded);
        }

        // Новый скан во время работы: поставить модель по нему (после того как RealityService его перечитает).
        private void OnSceneLoaded()
        {
            if (!Done || !isActiveAndEnabled) return;
            StartCoroutine(RealignLater());
        }

        private IEnumerator RealignLater()
        {
            yield return new WaitForSeconds(1f);
            if (reality.GetFloorOutline().Count >= 3)
            {
                Debug.Log("[Twin] new scan loaded: aligning again");
                Align();
            }
        }

        private IEnumerator Start()
        {
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (twin == null || reality == null)
            {
                Debug.LogWarning($"[Twin] missing: twin {twin != null}, reality {reality != null}");
                yield break;
            }

            float waited = 0f;
            while (reality.GetTrackingState() != TrackingState.Good || reality.GetFloorOutline().Count < 3)
            {
                yield return new WaitForSeconds(0.5f);
                waited += 0.5f;
                if (waited > giveUpAfter) { Debug.LogWarning("[Twin] FAILED: no scan"); yield break; }
            }
            yield return null;
            Align();

            if (MRUK.Instance != null)
            {
                MRUK.Instance.SceneLoadedEvent.AddListener(OnSceneLoaded);
                _subscribed = true;
            }
        }

        /// <summary>Поставить модель по текущему скану (можно вызвать повторно).</summary>
        public void Align()
        {
            // ---------- модель ----------
            if (!_measured && !Measure()) return;
            Vector3 twinCenter = new Vector3(_floor.center.x, _floor.max.y, _floor.center.z);   // центр верхней грани пола
            float twinW = _floor.size.x, twinD = _floor.size.z;
            Vector3? twinDoor = _twinDoor;

            // ---------- скан ----------
            IReadOnlyList<Vector2> pts = reality.GetFloorOutline();
            int n = pts.Count;
            double sx = 0, sy = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 e = pts[(i + 1) % n] - pts[i];
                float len = e.magnitude;
                if (len < minEdge) continue;
                double a = 4.0 * System.Math.Atan2(e.y, e.x);
                sx += len * System.Math.Cos(a);
                sy += len * System.Math.Sin(a);
            }
            float theta = (float)(System.Math.Atan2(sy, sx) / 4.0);
            var u = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
            var v = new Vector2(-u.y, u.x);
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            foreach (Vector2 p in pts)
            {
                float pu = Vector2.Dot(p, u), pv = Vector2.Dot(p, v);
                minU = Mathf.Min(minU, pu); maxU = Mathf.Max(maxU, pu);
                minV = Mathf.Min(minV, pv); maxV = Mathf.Max(maxV, pv);
            }
            float scanW = maxU - minU, scanD = maxV - minV;
            Vector2 c2 = u * ((minU + maxU) / 2f) + v * ((minV + maxV) / 2f);
            Vector3 scanCenter = new Vector3(c2.x, reality.FloorY, c2.y);

            var scanDoors = new List<Vector3>();
            foreach (RealPlane pl in reality.GetPlanes())
                if (pl.Type == RealSurfaceType.Door) scanDoors.Add(pl.Center);

            // ---------- выбор поворота ----------
            float thetaDeg = theta * Mathf.Rad2Deg;
            float bestScore = float.MaxValue, bestYaw = 0f, bestSize = 0f, bestDoor = -1f;
            bool bestSwapped = false;
            for (int k = 0; k < 4; k++)
            {
                // Ось X модели смотрит вдоль направления thetaDeg + 90k. В Unity поворот на yaw переводит
                // ось X в (cos yaw, -sin yaw) по (x, z), поэтому yaw = -(угол направления).
                float yaw = -(thetaDeg + 90f * k);
                bool swapped = (k % 2) == 1;
                float sizeErr = Mathf.Abs(twinW - (swapped ? scanD : scanW)) + Mathf.Abs(twinD - (swapped ? scanW : scanD));

                float doorErr = 0f;
                if (twinDoor.HasValue && scanDoors.Count > 0)
                {
                    Vector3 pos = Place(yaw, twinCenter, scanCenter);
                    Vector3 local = twinDoor.Value;
                    if (fitToRoom)
                    {
                        // Дверь сдвинется вместе с растянутой стеной.
                        local.x = twinCenter.x + (local.x - twinCenter.x) * (swapped ? scanD : scanW) / twinW;
                        local.z = twinCenter.z + (local.z - twinCenter.z) * (swapped ? scanW : scanD) / twinD;
                    }
                    Vector3 dw = pos + Quaternion.Euler(0f, yaw, 0f) * local;
                    doorErr = float.MaxValue;
                    foreach (Vector3 sd in scanDoors)
                        doorErr = Mathf.Min(doorErr, Vector2.Distance(new Vector2(dw.x, dw.z), new Vector2(sd.x, sd.z)));
                }
                // Своя комната: сначала стороны, потом дверь. Любая комната: длинная сторона модели вдоль длинной
                // стороны комнаты (если комната почти квадратная, решает дверь).
                float ratio = (swapped ? scanD / scanW : scanW / scanD) / (twinW / twinD);
                float score = (fitToRoom ? Mathf.Max(ratio, 1f / ratio) - 1f : sizeErr) * 10f + doorErr;
                Debug.Log($"[Twin] option yaw {Norm(yaw):F1}: size error {sizeErr:F2} m, door error {(twinDoor.HasValue && scanDoors.Count > 0 ? doorErr.ToString("F2") + " m" : "n/a")}");
                if (score < bestScore) { bestScore = score; bestYaw = yaw; bestSize = sizeErr; bestDoor = doorErr; bestSwapped = swapped; }
            }
            if (flip180) bestYaw += 180f;

            Vector3 finalPos = Place(bestYaw, twinCenter, scanCenter) + extraOffset;
            twin.SetPositionAndRotation(finalPos, Quaternion.Euler(0f, bestYaw, 0f));
            if (fitToRoom) Fit(bestSwapped ? scanD : scanW, bestSwapped ? scanW : scanD, finalPos, bestYaw, pts);
            Done = true;

            Debug.Log($"[Twin] model floor {twinW:F2} x {twinD:F2} m, scan {scanW:F2} x {scanD:F2} m, scan doors {scanDoors.Count}, model door {(twinDoor.HasValue ? "yes" : "no")}");
            Debug.Log($"[Twin] DONE: yaw {Norm(bestYaw):F1}{(flip180 ? " (flip 180)" : "")}, position {finalPos.ToString("F2")}, size error {bestSize:F2} m" +
                      (bestDoor >= 0f && scanDoors.Count > 0 ? $", door error {bestDoor:F2} m" : ""));
            if (!fitToRoom && bestSize > 0.5f)
                Debug.LogWarning($"[Twin] model and scanned room differ by {bestSize:F2} m: is this the same room?");
        }

        // Измерить модель и разложить её части: оболочка отдельно, предметы мебели отдельно. Делается один раз.
        private bool Measure()
        {
            Transform floor = FindChild(twin, floorName);
            if (floor == null) { Debug.LogWarning($"[Twin] no object '{floorName}' in model"); return false; }

            // Временно модель без поворота и сдвига: так её размеры считаются в её собственных осях.
            Vector3 keepPos = twin.position;
            Quaternion keepRot = twin.rotation;
            twin.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            bool ok = WorldBounds(floor, out _floor);
            if (ok)
            {
                Transform door = string.IsNullOrEmpty(doorName) ? null : FindChild(twin, doorName);
                if (door != null) _twinDoor = WorldBounds(door, out Bounds db) ? db.center : door.position;
                if (fitToRoom) Split(floor, door);
                _measured = true;
            }
            else Debug.LogWarning("[Twin] floor has no mesh");
            twin.SetPositionAndRotation(keepPos, keepRot);
            return ok;
        }

        // Вызывается, пока модель стоит в нуле без поворота: координаты мира = оси модели.
        private void Split(Transform floor, Transform door)
        {
            _fitRoot = NewRoot("LabFit", twin);
            Vector3 ls = twin.lossyScale;
            _fitRoot.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);   // внутри LabFit метры мира
            _shellRoot = NewRoot("Shell", _fitRoot);

            var shell = new List<Transform>();
            var items = new List<Transform>();
            var bounds = new List<Bounds>();
            foreach (MeshFilter mf in twin.GetComponentsInChildren<MeshFilter>(true))
            {
                Transform t = mf.transform;
                if (mf.sharedMesh == null || !ActiveInModel(t)) continue;   // выключенные плоскости не трогаем
                Bounds b = MeshBounds(mf);
                bool isShell = LabFitLayout.IsShell(b, _floor);
                if (NameHas(t, forceFurniture)) isShell = false;
                if (NameHas(t, forceShell)) isShell = true;
                if (t == floor || t.IsChildOf(floor) || (door != null && (t == door || t.IsChildOf(door)))) isShell = true;
                if (isShell) shell.Add(t);
                else { items.Add(t); bounds.Add(b); }
            }

            _groups = LabFitLayout.MakeGroups(bounds);
            foreach (Transform t in shell) t.SetParent(_shellRoot, true);
            for (int g = 0; g < _groups.Count; g++)
            {
                Transform root = NewRoot("Item " + g, _fitRoot);
                _groupRoots.Add(root);
                string names = "";
                foreach (int i in _groups[g].Items)
                {
                    items[i].SetParent(root, true);
                    if (names.Length < 80) names += items[i].name + "; ";
                }
                Vector3 s = _groups[g].Original.size;
                Debug.Log($"[Twin] item {g}: {s.x:F2} x {s.z:F2} m, height {s.y:F2}, parts {_groups[g].Items.Count}: {names}");
            }
            Debug.Log($"[Twin] split: shell parts {shell.Count}, furniture parts {items.Count} in {_groups.Count} items");
        }

        // Растянуть оболочку до размеров скана и расставить мебель. width, depth: стороны скана по осям X и Z модели.
        private void Fit(float width, float depth, Vector3 pos, float yaw, IReadOnlyList<Vector2> outline)
        {
            float sx = width / _floor.size.x, sz = depth / _floor.size.z;
            _shellRoot.localScale = new Vector3(sx, 1f, sz);
            _shellRoot.localPosition = new Vector3(_floor.center.x * (1f - sx), 0f, _floor.center.z * (1f - sz));

            // Скан в осях модели.
            Quaternion inv = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f));
            var poly = new List<Vector2>();
            float area2 = 0f;
            for (int i = 0; i < outline.Count; i++)
            {
                Vector2 p = outline[i], q = outline[(i + 1) % outline.Count];
                area2 += p.x * q.y - q.x * p.y;
                Vector3 l = inv * (new Vector3(p.x, pos.y, p.y) - pos);
                poly.Add(new Vector2(l.x, l.z));
            }
            float fill = Mathf.Abs(area2) * 0.5f / (width * depth);

            var obstacles = new List<Bounds>();
            if (avoidRealFurniture)
                foreach (RealVolume v in reality.GetVolumes())
                {
                    var b = new Bounds(inv * (v.Center - pos), Vector3.zero);
                    for (int i = 0; i < 8; i++)
                    {
                        var e = new Vector3(((i & 1) == 0 ? -0.5f : 0.5f) * v.Size.x,
                            ((i & 2) == 0 ? -0.5f : 0.5f) * v.Size.y, ((i & 4) == 0 ? -0.5f : 0.5f) * v.Size.z);
                        b.Encapsulate(inv * (v.Center + v.Rotation * e - pos));
                    }
                    obstacles.Add(b);
                }

            LabFitLayout.Place(_groups, _floor, width, depth, obstacles, poly);
            int shown = 0;
            string hidden = "";
            for (int g = 0; g < _groups.Count; g++)
            {
                bool on = showLabFurniture && _groups[g].Visible;
                _groupRoots[g].localPosition = _groups[g].Shift;
                _groupRoots[g].gameObject.SetActive(on);
                if (on) shown++;
                else if (showLabFurniture && hidden.Length < 600) hidden += $"{g} ({_groups[g].HiddenWhy}), ";
            }
            Debug.Log($"[Twin] FIT: room {width:F2} x {depth:F2} m, walls scaled x {sx:F2}, z {sz:F2}; furniture shown {shown} of {_groups.Count}, real obstacles {obstacles.Count}");
            if (hidden.Length > 0) Debug.Log("[Twin] FIT hidden items: " + hidden);
            if (fill < 0.9f)
                Debug.LogWarning($"[Twin] room is not rectangular (outline fills {fill * 100f:F0}% of rectangle): lab walls do not match real walls in the cut-out");
        }

        private static Transform NewRoot(string name, Transform parent)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private bool ActiveInModel(Transform t)
        {
            for (; t != null && t != twin; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        private static bool NameHas(Transform t, string[] parts)
        {
            if (parts == null) return false;
            foreach (string p in parts)
                if (!string.IsNullOrEmpty(p) && t.name.IndexOf(p.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Позиция корня модели, при которой центр её пола (в осях модели) попадает в центр скана.
        private static Vector3 Place(float yaw, Vector3 twinCenterLocal, Vector3 scanCenter)
        {
            return scanCenter - Quaternion.Euler(0f, yaw, 0f) * twinCenterLocal;
        }

        private static float Norm(float a)
        {
            a %= 360f;
            return a < 0f ? a + 360f : a;
        }

        private static Transform FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (string.Equals(t.name.Trim(), name.Trim(), System.StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        // Границы мешей объекта и его детей в координатах мира (по 8 углам локальных границ).
        private static bool WorldBounds(Transform t, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds m = MeshBounds(mf);
                if (!any) { b = m; any = true; }
                else b.Encapsulate(m);
            }
            return any;
        }

        private static Bounds MeshBounds(MeshFilter mf)
        {
            Bounds lb = mf.sharedMesh.bounds;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            var b = new Bounds(m.MultiplyPoint3x4(lb.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                b.Encapsulate(m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            return b;
        }
    }
}