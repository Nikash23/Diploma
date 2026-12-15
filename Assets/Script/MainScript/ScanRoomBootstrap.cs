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
    /// Комната проекта по скану (запасной путь к показу 18.12). Владелец: разработчик A.
    /// Пока B-03 (стены по контуру скана) не готов, строит в редакторе B прямоугольную комнату по размерам скана
    /// и сразу ставит её на место: проект и реальная комната совпадают без ручной калибровки.
    /// 1) ждёт скан (RealityService); если комнаты нет дольше Scan Wait, открывает Space Setup;
    /// 2) по контуру пола находит направление стен (среднее по рёбрам с точностью до 90°) и прямоугольник вокруг контура;
    /// 3) расширяет его на половину толщины стены B (0,10 м), чтобы внутренние грани стен проекта легли на реальные стены;
    /// 4) задаёт ProjectPreview шаблон Rectangular с этими размерами, контур ProjectOutline, привязку AlignmentService.
    /// ProjectPreview лежит внутри ProjectRoot, который включается только после привязки, поэтому редактор B
    /// стартует уже с нужной комнатой. Если редактор уже был запущен, комната пересоздаётся.
    /// Код B не меняется.
    /// </summary>
    public class ScanRoomBootstrap : MonoBehaviour
    {
        [Header("Ссылки (если пусто, ищутся в сцене)")]
        [SerializeField] private RealityService reality;
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private ProjectPreview preview;
        [SerializeField] private ProjectOutline outline;

        [Header("Запуск")]
        [Tooltip("Выключить, когда B откроет в редакторе проект из скана (B-03) и совмещение пойдёт через перенос A-09.")]
        [SerializeField] private bool runOnStart = true;
        [Tooltip("Заменить привязку, если проект уже совмещён (например, восстановился старый anchor).")]
        [SerializeField] private bool overrideExistingAlignment = true;

        [Header("Скан")]
        [Tooltip("Через сколько секунд без скана открыть Space Setup, с.")]
        [SerializeField] private float scanWait = 15f;
        [SerializeField] private bool requestSpaceSetup = true;
        [Tooltip("Сколько всего ждать скан, с.")]
        [SerializeField] private float giveUpAfter = 300f;

        [Header("Комната")]
        [Tooltip("Расширение прямоугольника с каждой стороны, м. Половина толщины стены B (0,2 м): внутренняя грань стены проекта = реальная стена.")]
        [SerializeField] private float wallOutset = 0.10f;
        [Tooltip("Рёбра контура короче этого не влияют на направление стен, м.")]
        [SerializeField] private float minEdge = 0.3f;

        public bool Done { get; private set; }
        public float Width { get; private set; }
        public float Depth { get; private set; }

        private IEnumerator Start()
        {
            if (!runOnStart) { Debug.Log("[ScanRoom] off (Run On Start)"); yield break; }

            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (alignment == null) alignment = FindFirstObjectByType<AlignmentService>();
            if (preview == null) preview = FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (outline == null) outline = FindFirstObjectByType<ProjectOutline>(FindObjectsInactive.Include);
            if (reality == null || alignment == null || preview == null)
            {
                Debug.LogWarning($"[ScanRoom] missing: reality {reality != null}, alignment {alignment != null}, preview {preview != null}");
                yield break;
            }

            Debug.Log("[ScanRoom] waiting for room scan");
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
            Build();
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

        /// <summary>Построить комнату по текущему скану и поставить её на место (можно вызвать повторно).</summary>
        public void Build()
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
            float theta = (float)(System.Math.Atan2(sy, sx) / 4.0);   // радианы, от -45° до 45°
            var u = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)); // ось X проекта в мире (x, z)

            // Поворот проекта: Euler(0, rotY, 0) * right = u. Ось Z проекта: v.
            float rotY = Mathf.Atan2(-u.y, u.x) * Mathf.Rad2Deg;
            Vector3 vz = Quaternion.Euler(0f, rotY, 0f) * Vector3.forward;
            var v = new Vector2(vz.x, vz.z);

            // 2) Прямоугольник вокруг контура в этих осях.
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
            Width = maxU - minU;
            Depth = maxV - minV;

            Vector2 o2 = u * minU + v * minV;
            var origin = new Vector3(o2.x, reality.FloorY, o2.y);

            Debug.Log($"[ScanRoom] scan outline {n} points, walls angle {theta * Mathf.Rad2Deg:F1} deg, " +
                      $"scan {scanW:F2} x {scanD:F2} m, project room {Width:F2} x {Depth:F2} m (outset {wallOutset:F2}), " +
                      $"floor y {reality.FloorY:F2}, height {reality.RoomHeight:F2}");

            // 3) Редактор B: прямоугольная комната этих размеров.
            bool alreadyStarted = preview.Projects != null;
            preview.source = ProjectPreview.PreviewSource.NewTemplateRoom;
            preview.template = RoomTemplate.Rectangular;
            preview.rectWidth = Width;
            preview.rectDepth = Depth;

            // Жёлтый контур и автосовмещение A-08 тоже по этой комнате (x = X проекта, y = Z проекта).
            if (outline != null)
                outline.SetCorners(new[]
                {
                    new Vector2(0f, 0f), new Vector2(Width, 0f), new Vector2(Width, Depth), new Vector2(0f, Depth)
                });

            // 4) Привязка: начало проекта в углу прямоугольника. Включает ProjectRoot, редактор B стартует.
            AlignmentResult r = alignment.ApplyRestored(origin, rotY, 100f, "");
            Debug.Log($"[ScanRoom] aligned: success {r.Success}, origin {origin.ToString("F2")}, rotY {rotY:F1}");

            if (alreadyStarted) RebuildPreview();
            Done = true;
            Debug.Log($"[ScanRoom] DONE: rectangular room {Width:F2} x {Depth:F2} m from scan" + (alreadyStarted ? " (editor room recreated)" : ""));
        }

        // Редактор уже работал (например, со старой комнатой): пересоздать комнату с новыми размерами.
        // BuildProject у B закрытый; тот же метод вызывает кнопка меню «Создать комнату».
        private void RebuildPreview()
        {
            MethodInfo build = typeof(ProjectPreview).GetMethod("BuildProject", BindingFlags.Instance | BindingFlags.NonPublic);
            if (build == null)
            {
                Debug.LogWarning("[ScanRoom] ProjectPreview.BuildProject not found: press «Создать комнату» in the menu");
                return;
            }
            build.Invoke(preview, null);
        }
    }
}