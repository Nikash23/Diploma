using System.Collections;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XRInterior.Reality
{
    /// <summary>
    /// Диагностика «проект по скану стоит не на месте». Владелец: разработчик A. Только для отладки, на показе выключить.
    /// Каждые Interval секунд (Duration секунд после запуска) пишет в лог [ScanDiag]:
    ///  - сколько комнат в MRUK и какая текущая, где пол скана;
    ///  - привязку AlignmentService, позу ProjectRoot и XR Origin (видно, кто и как часто её меняет);
    ///  - насколько контур помещения проекта (оси стен) в мире отстоит от контура пола скана сейчас
    ///    (ожидается около 0,10 м: оси стен на полстены за реальной стеной);
    ///  - совпадает ли жёлтый контур (ProjectOutline) с помещением проекта.
    /// Итог: VERDICT ...
    /// </summary>
    public class ScanAlignDiagnostics : MonoBehaviour
    {
        [SerializeField] private RealityService reality;
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private ProjectOutline outline;
        [SerializeField] private ProjectPreview preview;
        [SerializeField] private float interval = 3f;
        [SerializeField] private float duration = 30f;

        private IEnumerator Start()
        {
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (alignment == null) alignment = FindFirstObjectByType<AlignmentService>(FindObjectsInactive.Include);
            if (outline == null) outline = FindFirstObjectByType<ProjectOutline>(FindObjectsInactive.Include);
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            Debug.Log("[ScanDiag] started");

            float t = 0f;
            while (t < duration)
            {
                yield return new WaitForSeconds(interval);
                t += interval;
                Report(t);
            }
            Debug.Log("[ScanDiag] finished");
        }

        private void Report(float t)
        {
            // --- MRUK ---
            string mruk = "MRUK none";
            if (MRUK.Instance != null)
            {
                MRUKRoom cur = MRUK.Instance.GetCurrentRoom();
                Vector3 fl = cur != null && cur.FloorAnchor != null ? cur.FloorAnchor.transform.position : Vector3.zero;
                float fy = cur != null && cur.FloorAnchor != null ? cur.FloorAnchor.transform.eulerAngles.y : 0f;
                mruk = $"rooms {MRUK.Instance.Rooms.Count}, current {(cur != null ? cur.name : "none")}, floor anchor {fl.ToString("F2")} yaw {fy:F1}";
            }

            // --- привязка и позы ---
            Transform projectRoot = preview != null ? preview.transform.parent : null;
            string root = projectRoot != null
                ? $"ProjectRoot {projectRoot.position.ToString("F2")} yaw {projectRoot.eulerAngles.y:F1} active {projectRoot.gameObject.activeInHierarchy}"
                : "ProjectRoot none";
            string align = "alignment none";
            if (alignment != null)
            {
                AlignmentResult a = alignment.Current;
                align = $"alignment success {a.Success}, offset {a.Offset.ToString("F2")}, rotY {a.RotationY:F1}, quality {a.Quality:F0}";
            }
            // XR Origin = корень иерархии камеры (WorldLock двигает именно его).
            Transform rig = Camera.main != null ? Camera.main.transform.root : null;
            string xr = rig != null
                ? $"rig '{rig.name}' {rig.position.ToString("F2")} yaw {rig.eulerAngles.y:F1}"
                : "rig none";

            Debug.Log($"[ScanDiag] t {t:F0}s | {mruk}");
            Debug.Log($"[ScanDiag] t {t:F0}s | {align} | {root} | {xr}");

            // --- контур пола скана сейчас (мир) ---
            IReadOnlyList<Vector2> scan = reality != null ? reality.GetFloorOutline() : null;
            if (scan == null || scan.Count < 3) { Debug.Log("[ScanDiag] scan outline empty"); return; }
            Debug.Log($"[ScanDiag] scan outline {scan.Count} pts, bounds {Bounds2(scan)}");

            // --- помещение проекта (оси стен) в мире ---
            Project p = preview != null && preview.Projects != null ? preview.Projects.Current : null;
            if (p == null || p.Rooms.Count == 0 || projectRoot == null) { Debug.Log("[ScanDiag] project room none"); return; }
            var roomWorld = new List<Vector2>();
            foreach (PlanPoint pt in p.Rooms[0].Boundary)
            {
                Vector3 w = projectRoot.TransformPoint(new Vector3(pt.X, 0f, pt.Z));
                roomWorld.Add(new Vector2(w.x, w.z));
            }
            float mean, max;
            Distance(roomWorld, scan, out mean, out max);
            Debug.Log($"[ScanDiag] project room '{p.Name}' {roomWorld.Count} pts, bounds {Bounds2(roomWorld)}, to scan outline mean {mean:F2} m, max {max:F2} m");

            // --- жёлтый контур (ProjectOutline) против помещения проекта ---
            string yellow = "outline none";
            float outMean = -1f;
            if (outline != null && outline.Corners.Count >= 3)
            {
                var outWorld = new List<Vector2>();
                foreach (Vector2 c in outline.Corners)
                {
                    Vector3 w = projectRoot.TransformPoint(new Vector3(c.x, 0f, c.y));
                    outWorld.Add(new Vector2(w.x, w.z));
                }
                float om;
                Distance(outWorld, roomWorld, out outMean, out om);
                yellow = $"yellow outline {outWorld.Count} pts, bounds {Bounds2(outWorld)}, to project room mean {outMean:F2} m";
            }
            Debug.Log("[ScanDiag] " + yellow);

            // --- итог ---
            string verdict;
            if (mean <= 0.2f) verdict = "project room ON the scan (ok, ~0.10 expected)";
            else verdict = $"project room SHIFTED from scan by ~{mean:F2} m";
            if (outMean > 0.15f) verdict += "; yellow outline is NOT the project room (stale outline)";
            else if (outMean >= 0f) verdict += "; yellow outline = project room";
            Debug.Log("[ScanDiag] VERDICT: " + verdict);
        }

        private static string Bounds2(IReadOnlyList<Vector2> pts)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vector2 v in pts)
            {
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minZ = Mathf.Min(minZ, v.y); maxZ = Mathf.Max(maxZ, v.y);
            }
            return $"x {minX:F2}..{maxX:F2} z {minZ:F2}..{maxZ:F2} ({maxX - minX:F2} x {maxZ - minZ:F2} m)";
        }

        // Расстояние от каждой точки a до ближайшего ребра многоугольника b: среднее и максимум.
        private static void Distance(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b, out float mean, out float max)
        {
            mean = 0f; max = 0f;
            if (a.Count == 0 || b.Count < 2) return;
            foreach (Vector2 p in a)
            {
                float best = float.MaxValue;
                for (int i = 0; i < b.Count; i++)
                {
                    Vector2 s = b[i], e = b[(i + 1) % b.Count];
                    Vector2 d = e - s;
                    float k = d.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - s, d) / d.sqrMagnitude) : 0f;
                    best = Mathf.Min(best, Vector2.Distance(p, s + d * k));
                }
                mean += best;
                max = Mathf.Max(max, best);
            }
            mean /= a.Count;
        }
    }
}