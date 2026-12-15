using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XRInterior.Reality
{
    /// <summary>
    /// Комната проекта по скану при запуске в MR (показ 18.12). Владелец: разработчик A.
    /// Ждёт скан (RealityService); если комнаты нет дольше Scan Wait, открывает Space Setup. Дальше два режима:
    ///
    /// ScanB03 (основной): снимок пространства A (SpaceSnapshotBuilder, координаты мира этого запуска) →
    ///   ProjectService.CreateFromScan B (B-03: помещение, стены, двери, окна по контуру скана, всё «существующее»).
    ///   Проект в координатах мира, поэтому привязка тождественная (0, 0°): проект сразу на месте.
    ///   Если B-03 не построил помещение (плохой скан), автоматически включается Rectangle.
    /// Rectangle (запасной): прямоугольная комната шаблона B вокруг контура скана, оси по стенам, привязка по углу.
    ///
    /// В обоих режимах редактор B не открывает последний сохранённый проект (openLastOnStart = false):
    /// старый проект снят в другом запуске, в других координатах, и встал бы мимо реальной комнаты.
    /// Код B не меняется; закрытые методы B (OpenProject, BuildProject) вызываются отражением, как кнопки меню.
    /// </summary>
    public class ScanRoomBootstrap : MonoBehaviour
    {
        public enum BuildMode { ScanB03, Rectangle }

        [Header("Ссылки (если пусто, ищутся в сцене)")]
        [SerializeField] private RealityService reality;
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private ProjectPreview preview;
        [SerializeField] private ProjectOutline outline;
        [SerializeField] private ProjectOutlineView outlineView;

        [Header("Запуск")]
        [Tooltip("Выключить, если совмещение пойдёт через перенос A-09.")]
        [SerializeField] private bool runOnStart = true;
        [Tooltip("ScanB03: помещение по скану кодом B-03. Rectangle: прямоугольник по скану (запасной).")]
        [SerializeField] private BuildMode mode = BuildMode.ScanB03;
        [Tooltip("Заменить привязку, если проект уже совмещён (например, восстановился старый anchor).")]
        [SerializeField] private bool overrideExistingAlignment = true;

        [Header("Скан")]
        [Tooltip("Через сколько секунд без скана открыть Space Setup, с.")]
        [SerializeField] private float scanWait = 15f;
        [SerializeField] private bool requestSpaceSetup = true;
        [Tooltip("Сколько всего ждать скан, с.")]
        [SerializeField] private float giveUpAfter = 300f;

        [Header("Rectangle (запасной режим)")]
        [Tooltip("Расширение прямоугольника с каждой стороны, м. Половина толщины стены B (0,2 м).")]
        [SerializeField] private float wallOutset = 0.10f;
        [Tooltip("Рёбра контура короче этого не влияют на направление стен, м.")]
        [SerializeField] private float minEdge = 0.3f;

        public bool Done { get; private set; }
        public BuildMode UsedMode { get; private set; }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private IEnumerator Start()
        {
            if (!runOnStart) { Debug.Log("[ScanRoom] off (Run On Start)"); yield break; }

            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (alignment == null) alignment = FindFirstObjectByType<AlignmentService>();
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (outline == null) outline = FindFirstObjectByType<ProjectOutline>(FindObjectsInactive.Include);
            if (outlineView == null) outlineView = FindFirstObjectByType<ProjectOutlineView>(FindObjectsInactive.Include);
            if (reality == null || alignment == null || preview == null)
            {
                Debug.LogWarning($"[ScanRoom] missing: reality {reality != null}, alignment {alignment != null}, preview {preview != null}");
                yield break;
            }

            // До запуска редактора: не открывать прошлый проект (другие координаты).
            preview.openLastOnStart = false;

            Debug.Log($"[ScanRoom] waiting for room scan, mode {mode}");
            float waited = 0f;
            bool setupAsked = false;
            while (!HasScan())
            {
                yield return new WaitForSeconds(0.5f);
                waited += 0.5f;
                if (requestSpaceSetup && !setupAsked && waited >= scanWait)
                {
                    setupAsked = true;
                    Debug.Log($"[ScanRoom] no room after {scanWait:F0} s, opening Space Setup");
                    RequestSetup();
                }
                if (waited >= giveUpAfter)
                {
                    Debug.LogWarning("[ScanRoom] FAILED: no scan. Do Space Setup in Quest settings and restart");
                    yield break;
                }
            }
            yield return null;   // RealityService дочитывает контур в том же кадре

            if (alignment.Current.Success && !overrideExistingAlignment)
            {
                Debug.Log("[ScanRoom] project already aligned, skipped (Override Existing Alignment off)");
                yield break;
            }

            if (mode == BuildMode.ScanB03)
            {
                bool ok = false;
                yield return BuildFromScanB03(result => ok = result);
                if (ok) yield break;
                Debug.LogWarning("[ScanRoom] B-03 room not built, fallback to Rectangle");
            }
            BuildRectangle();
        }

        private bool HasScan()
        {
            return reality.GetTrackingState() == TrackingState.Good && reality.GetFloorOutline().Count >= 3;
        }

        private async void RequestSetup()
        {
            bool ok = await OVRScene.RequestSpaceSetup();
            Debug.Log($"[ScanRoom] Space Setup finished: {ok}");
            if (MRUK.Instance != null)
            {
                var result = await MRUK.Instance.LoadSceneFromDevice();
                Debug.Log($"[ScanRoom] LoadSceneFromDevice: {result}");
            }
        }

        // ---------- ScanB03: помещение по скану кодом B ----------

        private IEnumerator BuildFromScanB03(System.Action<bool> done)
        {
            SpaceSnapshot snapshot = SpaceSnapshotBuilder.Build(reality);
            if (snapshot == null || snapshot.FloorBoundary == null || snapshot.FloorBoundary.Count < 3)
            {
                Debug.LogWarning("[ScanRoom] snapshot has no floor outline");
                done(false);
                yield break;
            }

            // Снимок в координатах мира, значит и проект в координатах мира: привязка тождественная.
            // Включает ProjectRoot, редактор B стартует (сначала со своей комнатой по шаблону).
            AlignmentResult r = alignment.ApplyRestored(Vector3.zero, 0f, 100f, "");
            Debug.Log($"[ScanRoom] aligned: success {r.Success}, identity (scan is in world coordinates)");

            float t = 0f;
            while ((preview.Projects == null || preview.Projects.Current == null) && t < 10f)
            {
                yield return null;
                t += Time.unscaledDeltaTime;
            }
            if (preview.Projects == null)
            {
                Debug.LogWarning("[ScanRoom] ProjectPreview did not start in 10 s");
                done(false);
                yield break;
            }

            Project project;
            try
            {
                project = preview.Projects.CreateFromScan("Помещение по скану " + System.DateTime.Now.ToString("dd.MM HH:mm"), snapshot);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[ScanRoom] CreateFromScan failed: " + ex.Message);
                done(false);
                yield break;
            }

            ScanBuildResult build = preview.Projects.LastScanBuild;
            if (build == null || build.Room == null)
            {
                if (build != null) foreach (string w in build.Warnings) Debug.LogWarning("[ScanRoom] B-03: " + w);
                done(false);
                yield break;
            }
            Debug.Log($"[ScanRoom] B-03: {build.Summary()}");
            foreach (string w in build.Warnings) Debug.Log("[ScanRoom] B-03 note: " + w);

            // Открыть проект в редакторе так же, как кнопка «Открыть» в «Мои проекты» (команды, выбор, перерисовка).
            MethodInfo open = typeof(ProjectPreview).GetMethod("OpenProject", Private);
            if (open != null) open.Invoke(preview, new object[] { project.Id });
            else { Debug.LogWarning("[ScanRoom] ProjectPreview.OpenProject not found, rebuild only"); preview.RequestRebuild(); }

            // Жёлтый контур (и автосовмещение A-08) по осям стен помещения (x = X проекта, y = Z проекта).
            if (outline != null && build.Room.Boundary != null)
            {
                var corners = new List<Vector2>();
                foreach (PlanPoint p in build.Room.Boundary) corners.Add(new Vector2(p.X, p.Z));
                outline.SetCorners(corners.ToArray());
            }
            // Пол помещения по скану на высоте реального пола (проект в координатах мира): контур туда же.
            if (outlineView != null) outlineView.SetFloorHeight(build.Room.Elevation);

            UsedMode = BuildMode.ScanB03;
            Done = true;
            Debug.Log($"[ScanRoom] DONE: B-03 room from scan, walls {build.Walls.Count}, openings {build.Openings.Count}, project {project.Id}");
            done(true);
        }

        // ---------- Rectangle: прямоугольник по скану (запасной) ----------

        /// <summary>Построить прямоугольную комнату по текущему скану и поставить её на место.</summary>
        public void BuildRectangle()
        {
            IReadOnlyList<Vector2> pts = reality.GetFloorOutline();
            int n = pts.Count;
            if (n < 3) { Debug.LogWarning("[ScanRoom] floor outline is empty"); return; }

            // 1) Направление стен: средний угол рёбер «по модулю 90°» (угол ×4, взвешено по длине).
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
            var u = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));   // ось X проекта в мире (x, z)
            float rotY = Mathf.Atan2(-u.y, u.x) * Mathf.Rad2Deg;      // Euler(0, rotY, 0) * right = u
            Vector3 vz = Quaternion.Euler(0f, rotY, 0f) * Vector3.forward;
            var v = new Vector2(vz.x, vz.z);                           // ось Z проекта

            // 2) Прямоугольник вокруг контура в этих осях + половина толщины стены.
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            foreach (Vector2 p in pts)
            {
                float pu = Vector2.Dot(p, u), pv = Vector2.Dot(p, v);
                minU = Mathf.Min(minU, pu); maxU = Mathf.Max(maxU, pu);
                minV = Mathf.Min(minV, pv); maxV = Mathf.Max(maxV, pv);
            }
            float scanW = maxU - minU, scanD = maxV - minV;
            minU -= wallOutset; maxU += wallOutset;
            minV -= wallOutset; maxV += wallOutset;
            float width = maxU - minU, depth = maxV - minV;
            Vector2 o2 = u * minU + v * minV;
            var origin = new Vector3(o2.x, reality.FloorY, o2.y);

            Debug.Log($"[ScanRoom] scan outline {n} points, walls angle {theta * Mathf.Rad2Deg:F1} deg, " +
                      $"scan {scanW:F2} x {scanD:F2} m, project room {width:F2} x {depth:F2} m (outset {wallOutset:F2}), " +
                      $"floor y {reality.FloorY:F2}, height {reality.RoomHeight:F2}");

            // 3) Редактор B: прямоугольная комната этих размеров.
            bool alreadyStarted = preview.Projects != null;
            preview.openLastOnStart = false;
            preview.source = ProjectPreview.PreviewSource.NewTemplateRoom;
            preview.template = RoomTemplate.Rectangular;
            preview.rectWidth = width;
            preview.rectDepth = depth;

            if (outline != null)
                outline.SetCorners(new[]
                {
                    new Vector2(0f, 0f), new Vector2(width, 0f), new Vector2(width, depth), new Vector2(0f, depth)
                });

            if (outlineView != null) outlineView.SetFloorHeight(0f);   // у шаблона пол на 0, привязка уже на высоте пола

            // 4) Привязка: начало проекта в углу прямоугольника. Включает ProjectRoot, редактор B стартует.
            AlignmentResult r = alignment.ApplyRestored(origin, rotY, 100f, "");
            Debug.Log($"[ScanRoom] aligned: success {r.Success}, origin {origin.ToString("F2")}, rotY {rotY:F1}");

            if (alreadyStarted)
            {
                MethodInfo build = typeof(ProjectPreview).GetMethod("BuildProject", Private);
                if (build != null) build.Invoke(preview, null);
                else Debug.LogWarning("[ScanRoom] ProjectPreview.BuildProject not found");
            }
            UsedMode = BuildMode.Rectangle;
            Done = true;
            Debug.Log($"[ScanRoom] DONE: rectangular room {width:F2} x {depth:F2} m from scan" + (alreadyStarted ? " (editor room recreated)" : ""));
        }
    }
}