// Привязка проекта по скану к настоящей комнате (MR и VR в шлеме). Создаёт RealityBridge.
//
// Почему так: проект «по скану» построен в координатах самого скана (стены, окна, мебель - там, где их нашёл шлем).
// Шлем запоминает скан комнаты якорями, и в каждом запуске плоскость пола из скана оказывается в том же месте
// настоящей комнаты, хотя координаты Unity могут быть другими. Поэтому проект ставится так, чтобы пол из снимка
// проекта совпал с полом комнаты сейчас: сдвиг и поворот вокруг вертикали. Ничего калибровать вручную не нужно,
// и проверка реальных предметов A (RealityCollisionChecker) работает в тех же координатах, что и проект.
//
// Проект ставится через AlignmentService A (ApplyRestored), то есть так же, как привязку ставят сам A и его якорь.
// Пока проект привязан по скану, AnchorStore A выключен (он хранит одну привязку на все проекты и
// перетягивал бы проект на чужое место). У проекта не по скану всё остаётся как у A: калибровка и якорь.
// Раз в полсекунды привязка проверяется: если шлем уточнил положение пола, проект едет за ним.

using System.Collections.Generic;
using UnityEngine;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XRInterior.Reality;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Integration
{
    public sealed class RoomBinder : MonoBehaviour, IRoomBinding
    {
        private const float CheckInterval = 0.5f;
        private const float PositionTolerance = 0.01f;   // м
        private const float AngleTolerance = 0.3f;       // градусы
        private const float OutlineTolerance = 0.25f;    // м: контур пола снимка и комнаты сейчас должны совпасть

        private ProjectPreview _preview;
        private RealityService _reality;
        private AlignmentService _alignment;
        private AnchorStore _anchorStore;
        private AutoAlignService _autoAlign;
        private ProjectOutline _outline;
        private bool _anchorStoreDisabledByUs;
        private float _nextCheck;

        public string Status { get; private set; } = "ещё не проверялась";
        public bool Bound { get; private set; }

        public void Init(ProjectPreview preview, RealityService reality)
        {
            _preview = preview;
            _reality = reality;
            _alignment = FindFirstObjectByType<AlignmentService>(FindObjectsInactive.Include);
            _anchorStore = FindFirstObjectByType<AnchorStore>(FindObjectsInactive.Include);
            _autoAlign = FindFirstObjectByType<AutoAlignService>(FindObjectsInactive.Include);
            _outline = FindFirstObjectByType<ProjectOutline>(FindObjectsInactive.Include);
            if (_alignment == null) Status = "нет AlignmentService A в сцене";
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + CheckInterval;
            Evaluate();
        }

        public void Rebind()
        {
            _nextCheck = 0f;
            if (Evaluate()) return;

            // Комната в шлеме другая (или проект не по скану): автосовмещение A по стенам, если оно есть.
            Project p = _preview != null && _preview.Projects != null ? _preview.Projects.Current : null;
            if (_autoAlign != null && p != null && p.Rooms.Count > 0 && !_autoAlign.IsRunning)
            {
                if (_outline != null)
                {
                    var corners = new List<Vector2>();
                    foreach (PlanPoint pt in p.Rooms[0].Boundary) corners.Add(new Vector2(pt.X, pt.Z));
                    _outline.SetCorners(corners);
                }
                _autoAlign.Run();
                Status = "запущено автосовмещение A по стенам (результат в логе [AutoAlign])";
            }
        }

        // true - проект стоит по скану.
        private bool Evaluate()
        {
            string before = Status;
            bool result = EvaluateCore();
            if (Status != before) Debug.Log("[B bind] " + (Bound ? "привязан: " : "НЕ привязан: ") + Status);
            return result;
        }

        // Жёлтый контур A (ProjectOutline) - это контур ЭТОГО проекта, а не тестовой комнаты: по нему видно в MR,
        // совпал ли проект со стенами. Для проекта по скану - контур пола скана (по лицу стен).
        private string _outlineKey;

        private void SyncOutline(Project p, SpaceSnapshot snap)
        {
            if (_outline == null || p == null) return;
            IList<PlanPoint> pts = null;
            string key = null;
            if (snap != null && snap.FloorBoundary != null && snap.FloorBoundary.Count >= 3 && BuiltFromSnapshot(p, snap))
            {
                pts = snap.FloorBoundary;
                key = p.Id + "|" + snap.Id;
            }
            else if (p.Rooms.Count > 0 && p.Rooms[0].Boundary.Count >= 3)
            {
                pts = p.Rooms[0].Boundary;
                key = p.Id + "|" + p.Rooms[0].Id + "|" + p.Rooms[0].Boundary.Count;
            }
            if (pts == null || key == _outlineKey) return;
            _outlineKey = key;
            var corners = new List<Vector2>();
            foreach (PlanPoint pt in pts) corners.Add(new Vector2(pt.X, pt.Z));
            _outline.SetCorners(corners);
        }

        private bool EvaluateCore()
        {
            Bound = false;
            if (_preview == null || _alignment == null) return false;
            Project p = _preview.Projects != null ? _preview.Projects.Current : null;
            if (p == null) { Release("проект не открыт"); return false; }

            SpaceSnapshot snap = Latest(p);
            SyncOutline(p, snap);
            if (snap == null) { Release("в проекте нет скана, привязка калибровкой A"); return false; }
            if (!BuiltFromSnapshot(p, snap)) { Release("помещение проекта не по скану, привязка калибровкой A"); return false; }

            SnapshotPlane thenFloor = snap.Planes != null ? snap.Planes.Find(x => x.Kind == SnapshotPlaneKind.Floor) : null;
            if (thenFloor == null) { Release("в снимке нет плоскости пола"); return false; }

            RealPlane nowFloor;
            if (!TryFloorNow(out nowFloor)) { Release("скан комнаты в шлеме не загружен"); return false; }

            // Поворот и сдвиг «пол тогда -> пол сейчас».
            float thenYaw = thenFloor.RotationY;
            float nowYaw = YawOfWidthAxis(nowFloor.Rotation);
            float dYaw = Mathf.DeltaAngle(thenYaw, nowYaw);
            Quaternion rot = Quaternion.Euler(0f, dYaw, 0f);
            Vector3 thenCenter = new Vector3(thenFloor.Center.X, thenFloor.Center.Y, thenFloor.Center.Z);
            Vector3 pos = nowFloor.Center - rot * thenCenter;

            // Та же ли это комната: контур пола из снимка после переноса должен лечь на контур пола сейчас.
            float mismatch = OutlineMismatch(snap, rot, pos);
            if (mismatch > OutlineTolerance)
            {
                Release("комната в шлеме не та, что в скане проекта (расхождение " + mismatch.ToString("0.00") + " м). "
                        + "Пересканируйте комнату или нажмите «Привязать к стенам заново»");
                return false;
            }

            HoldAnchorStore();
            AlignmentResult cur = _alignment.Current;
            bool same = cur.Success
                        && (cur.Offset - pos).magnitude < PositionTolerance
                        && Mathf.Abs(Mathf.DeltaAngle(cur.RotationY, dYaw)) < AngleTolerance;
            if (!same)
            {
                _alignment.ApplyRestored(pos, dYaw, 100f, "scan-floor");
                Debug.Log("[B bind] проект поставлен по полу скана: сдвиг " + pos.ToString("F3") + ", поворот " + dYaw.ToString("F2")
                          + "°, контур совпал до " + (mismatch * 100f).ToString("F0") + " см");
            }
            Bound = true;
            Status = "по скану (пол комнаты), точно" + (mismatch >= 0f ? ", контур совпал до " + Mathf.CeilToInt(mismatch * 100f) + " см" : "");
            return true;
        }

        private void Release(string why)
        {
            Status = why;
            if (_anchorStoreDisabledByUs && _anchorStore != null)
            {
                _anchorStore.enabled = true;
                _anchorStoreDisabledByUs = false;
            }
        }

        private void HoldAnchorStore()
        {
            if (_anchorStore != null && _anchorStore.enabled)
            {
                _anchorStore.enabled = false;
                _anchorStoreDisabledByUs = true;
                Debug.Log("[B bind] AnchorStore A выключен, пока проект привязан по скану");
            }
        }

        private bool TryFloorNow(out RealPlane floor)
        {
            floor = default(RealPlane);
            if (_reality == null || _reality.GetTrackingState() != TrackingState.Good) return false;
            bool found = false;
            float best = -1f;
            foreach (RealPlane plane in _reality.GetPlanes())
            {
                if (plane.Type != RealSurfaceType.Floor) continue;
                float area = plane.Size.x * plane.Size.y;
                if (area > best) { best = area; floor = plane; found = true; }
            }
            return found;
        }

        // Среднее расстояние от точек контура снимка (перенесённых) до контура пола сейчас, м. -1 - сравнить не с чем.
        private float OutlineMismatch(SpaceSnapshot snap, Quaternion rot, Vector3 pos)
        {
            IReadOnlyList<Vector2> now = _reality.GetFloorOutline();
            if (snap.FloorBoundary == null || snap.FloorBoundary.Count < 3 || now == null || now.Count < 3) return -1f;
            float sum = 0f;
            foreach (PlanPoint pt in snap.FloorBoundary)
            {
                Vector3 w = pos + rot * new Vector3(pt.X, 0f, pt.Z);
                sum += DistanceToPolygon(new Vector2(w.x, w.z), now);
            }
            return sum / snap.FloorBoundary.Count;
        }

        private static float DistanceToPolygon(Vector2 p, IReadOnlyList<Vector2> poly)
        {
            float best = float.MaxValue;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }
            return best;
        }

        // Помещение проекта построено по этому снимку: проект создан сканом или контур помещения лежит на контуре снимка.
        private static bool BuiltFromSnapshot(Project p, SpaceSnapshot snap)
        {
            if (p.Rooms.Count == 0) return false;
            if (p.Source == ProjectSource.Scan) return true;
            if (snap.FloorBoundary == null || snap.FloorBoundary.Count < 3) return false;
            float rminX, rmaxX, rminZ, rmaxZ, sminX, smaxX, sminZ, smaxZ;
            PlanGeometry.Bounds(p.Rooms[0].Boundary, out rminX, out rmaxX, out rminZ, out rmaxZ);
            PlanGeometry.Bounds(snap.FloorBoundary, out sminX, out smaxX, out sminZ, out smaxZ);
            const float tol = 0.6f;
            return Mathf.Abs(rminX - sminX) < tol && Mathf.Abs(rmaxX - smaxX) < tol
                   && Mathf.Abs(rminZ - sminZ) < tol && Mathf.Abs(rmaxZ - smaxZ) < tol;
        }

        private static SpaceSnapshot Latest(Project p)
        {
            if (p.SpaceSnapshots == null || p.SpaceSnapshots.Count == 0) return null;
            SpaceSnapshot latest = p.SpaceSnapshots[0];
            foreach (SpaceSnapshot s in p.SpaceSnapshots)
                if (s.CapturedAt > latest.CapturedAt) latest = s;
            return latest;
        }

        // Как в SpaceSnapshotBuilder A: угол Y, на который смотрит локальная ось X (ширина) плоскости.
        private static float YawOfWidthAxis(Quaternion rot)
        {
            Vector3 r = rot * Vector3.right;
            float yaw = Mathf.Atan2(-r.z, r.x) * Mathf.Rad2Deg;
            return yaw < 0f ? yaw + 360f : yaw;
        }
    }
}
