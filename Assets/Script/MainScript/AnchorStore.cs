using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using XRInterior.Contracts;

namespace XRInterior.Alignment
{
    /// <summary>
    /// A-06 (FR-205): сохраняет привязку как spatial anchor и восстанавливает её при запуске.
    /// Правый B коротко: сохранить. Правый B держать 2 с: удалить сохранённое.
    /// Левый курок: измерить метку (правый контроллер стоит на метке).
    /// Привязка лежит в отдельном файле, не в геометрии проекта.
    /// </summary>
    public class AnchorStore : MonoBehaviour
    {
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private Transform projectRoot;
        [SerializeField] private Transform rightController;
        [SerializeField] private Transform head;

        private const float HoldToErase = 2f;
        private const float Tolerance = 0.10f;
        private const int Marks = 5;

        [Serializable]
        private class AnchorData
        {
            public string platform = "quest";
            public string anchorId;
            public Vector3 offset;      // начало проекта в координатах anchor
            public float rotationY;     // поворот проекта относительно anchor, градусы
            public float quality;
            public string savedAt;
            public List<Vector3> reference = new List<Vector3>(); // метки в координатах проекта
        }

        private enum Run { None, Baseline, Restored }

        private InputAction saveButton;
        private InputAction measureButton;
        private AnchorData data;
        private OVRSpatialAnchor anchor;
        private Run run = Run.None;
        private bool busy, measuring, following, applying, holdHandled;
        private float pressTime = -1f;
        private int externalChanges;
        private readonly List<float> shifts = new List<float>();

        private string FilePath => Path.Combine(Application.persistentDataPath, "alignment_anchor.json");

        // ---------- для переноса VR→MR (A-09) ----------

        /// <summary>Есть сохранённая привязка (файл alignment_anchor.json).</summary>
        public bool HasSavedAnchor => data != null;
        /// <summary>Id сохранённого anchor или null.</summary>
        public string SavedAnchorId => data != null ? data.anchorId : null;
        /// <summary>Начало проекта в координатах anchor, м.</summary>
        public Vector3 SavedOffset => data != null ? data.offset : Vector3.zero;
        /// <summary>Поворот проекта относительно anchor, градусы.</summary>
        public float SavedRotationY => data != null ? data.rotationY : 0f;
        /// <summary>Идёт восстановление anchor после запуска (до 5 попыток).</summary>
        public bool IsRestoring { get; private set; }
        /// <summary>Проект сейчас следует за восстановленным или сохранённым anchor.</summary>
        public bool IsFollowing => following;
        /// <summary>Сохранение закончилось: успех и id anchor (null при ошибке).</summary>
        public event Action<bool, string> SaveFinished;
        /// <summary>Восстановление закончилось: true, если anchor найден и применён.</summary>
        public event Action<bool> RestoreFinished;

        private void OnEnable()
        {
            saveButton = new InputAction(type: InputActionType.Button, binding: "<XRController>{RightHand}/secondaryButton");
            measureButton = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/triggerPressed");
            saveButton.Enable();
            measureButton.Enable();
            alignment.AlignmentChanged += OnAlignmentChanged;
        }

        private void OnDisable()
        {
            alignment.AlignmentChanged -= OnAlignmentChanged;
            saveButton.Dispose();
            measureButton.Dispose();
        }

        private async void Start()
        {
            data = ReadFile();
            if (data == null)
            {
                Log("no saved anchor. Calibrate, then press right B");
                return;
            }
            IsRestoring = true;
            await Restore();
        }

        private void Update()
        {
            if (saveButton.WasPressedThisFrame())
            {
                pressTime = Time.time;
                holdHandled = false;
            }
            if (saveButton.IsPressed() && !holdHandled && pressTime >= 0f && Time.time - pressTime >= HoldToErase)
            {
                holdHandled = true;
                Erase();
            }
            if (saveButton.WasReleasedThisFrame() && !holdHandled && pressTime >= 0f)
                alignment.SaveAnchor();

            if (measureButton.WasPressedThisFrame() && !measuring)
                StartCoroutine(Measure());
        }

        private void LateUpdate()
        {
            // Шлем уточняет положение anchor: проект следует за ним.
            if (following && anchor != null) ApplyFromAnchor(false);
        }

        // Привязку изменил кто-то другой (калибровка, стики, сброс): за anchor больше не следуем.
        private void OnAlignmentChanged(AlignmentResult result)
        {
            if (applying) return;
            externalChanges++;
            if (!following && run == Run.None) return;
            following = false;
            run = Run.None;
            Log("alignment changed by user. Press right B to save the new one");
        }

        public async void Save()
        {
            if (busy) { Log("busy, wait"); SaveFinished?.Invoke(false, null); return; }
            if (!alignment.Current.Success) { Log("SAVE FAILED: calibrate first"); SaveFinished?.Invoke(false, null); return; }

            busy = true;
            bool saved = false;
            following = false;
            run = Run.None;
            GameObject go = null;
            try
            {
                // Anchor ставится на пол под пользователем (точность лучше в пределах 3 м).
                go = new GameObject("ProjectAnchor");
                go.transform.SetPositionAndRotation(
                    new Vector3(head.position.x, projectRoot.position.y, head.position.z),
                    Quaternion.Euler(0f, Yaw(head.rotation), 0f));
                var created = go.AddComponent<OVRSpatialAnchor>();
                Log("creating anchor...");

                if (!await created.WhenLocalizedAsync())
                {
                    Log("SAVE FAILED: anchor not created");
                    Destroy(go);
                    return;
                }

                var result = await created.SaveAnchorAsync();
                if (!result.Success)
                {
                    Log($"SAVE FAILED: {result.Status}");
                    Destroy(go);
                    return;
                }

                if (!alignment.Current.Success)
                {
                    Log("SAVE CANCELLED: alignment was reset");
                    await created.EraseAnchorAsync();
                    Destroy(go);
                    return;
                }

                float anchorYaw = Yaw(created.transform.rotation);
                var fresh = new AnchorData
                {
                    anchorId = created.Uuid.ToString(),
                    offset = Quaternion.Inverse(Quaternion.Euler(0f, anchorYaw, 0f)) *
                             (projectRoot.position - created.transform.position),
                    rotationY = Mathf.DeltaAngle(anchorYaw, Yaw(projectRoot.rotation)),
                    quality = alignment.Current.Quality,
                    savedAt = DateTime.Now.ToString("s")
                };

                var previous = data;
                var previousAnchor = anchor;
                data = fresh;
                WriteFile();
                anchor = created;

                if (previousAnchor != null) Destroy(previousAnchor.gameObject);
                if (previous != null)
                {
                    var erased = await OVRSpatialAnchor.EraseAnchorsAsync(null, new[] { Guid.Parse(previous.anchorId) });
                    if (!erased.Success)
                        Log($"WARNING: old anchor {previous.anchorId} was not erased ({erased.Status})");
                }

                run = Run.Baseline;
                following = true;
                ApplyFromAnchor(true);
                saved = true;
                Log($"SAVED anchor {data.anchorId}");
                Log("now record reference marks M1..M5 with left trigger");
            }
            catch (Exception e)
            {
                Log($"SAVE FAILED: {e.Message}");
                if (go != null && (anchor == null || go != anchor.gameObject)) Destroy(go);
            }
            finally
            {
                busy = false;
                SaveFinished?.Invoke(saved, saved ? data.anchorId : null);
            }
        }

        private async Task Restore()
        {
            busy = true;
            IsRestoring = true;
            int changesAtStart = externalChanges;
            try
            {
                var uuid = Guid.Parse(data.anchorId);
                var unbound = new List<OVRSpatialAnchor.UnboundAnchor>();

                for (int attempt = 1; attempt <= 5; attempt++)
                {
                    await Task.Delay(3000);
                    if (this == null) return;
                    if (externalChanges != changesAtStart) { Log("restore skipped: user changed alignment"); return; }
                    Log($"restore attempt {attempt}/5, look around the room");

                    var result = await OVRSpatialAnchor.LoadUnboundAnchorsAsync(new[] { uuid }, unbound);
                    if (!result.Success || unbound.Count == 0)
                    {
                        Log($"anchor not loaded: {result.Status}, found {unbound.Count}");
                        continue;
                    }

                    var found = unbound[0];
                    if (!await found.LocalizeAsync(10.0)) { Log("anchor not localized"); continue; }
                    if (externalChanges != changesAtStart) { Log("restore skipped: user changed alignment"); return; }
                    if (!found.TryGetPose(out Pose pose)) { Log("anchor pose not available"); continue; }

                    var go = new GameObject("ProjectAnchor");
                    go.transform.SetPositionAndRotation(pose.position, pose.rotation);
                    anchor = go.AddComponent<OVRSpatialAnchor>();
                    found.BindTo(anchor);

                    run = Run.Restored;
                    shifts.Clear();
                    following = true;
                    ApplyFromAnchor(true);
                    Log($"RESTORED anchor {data.anchorId}, saved at {data.savedAt}");
                    Log($"reference marks: {data.reference.Count}. Measure them in the same order with left trigger");
                    return;
                }

                Log("RESTORE FAILED: calibrate manually and save again");
            }
            catch (Exception e)
            {
                Log($"RESTORE FAILED: {e.Message}");
            }
            finally
            {
                busy = false;
                IsRestoring = false;
                RestoreFinished?.Invoke(following);
            }
        }

        private async void Erase()
        {
            if (busy) { Log("busy, wait"); return; }
            if (data == null) { Log("nothing to erase"); return; }

            busy = true;
            try
            {
                var result = await OVRSpatialAnchor.EraseAnchorsAsync(null, new[] { Guid.Parse(data.anchorId) });
                if (!result.Success) Log($"erase warning: {result.Status}");

                following = false;
                run = Run.None;
                if (anchor != null) Destroy(anchor.gameObject);
                anchor = null;
                data = null;
                if (File.Exists(FilePath)) File.Delete(FilePath);
                Log("ERASED");
            }
            catch (Exception e)
            {
                Log($"ERASE FAILED: {e.Message}");
            }
            finally
            {
                busy = false;
            }
        }

        private IEnumerator Measure()
        {
            if (run == Run.None) { Log("measure ignored: save or restore an anchor first"); yield break; }
            if (run == Run.Baseline && data.reference.Count >= Marks) { Log("all reference marks recorded. Restart the app"); yield break; }
            if (run == Run.Restored && data.reference.Count == 0) { Log("no reference marks saved"); yield break; }

            measuring = true;
            Run startedIn = run;
            Log("hold still...");
            yield return new WaitForSeconds(0.5f);

            // Среднее за 1 с убирает дрожание руки.
            Vector3 sum = Vector3.zero;
            int count = 0;
            float end = Time.time + 1f;
            while (Time.time < end)
            {
                sum += projectRoot.InverseTransformPoint(rightController.position);
                count++;
                yield return null;
            }
            measuring = false;
            if (count == 0 || run != startedIn) { Log("measure cancelled"); yield break; }
            Vector3 point = sum / count;

            if (run == Run.Baseline)
            {
                data.reference.Add(point);
                WriteFile();
                Log($"REFERENCE M{data.reference.Count}: x={point.x:F3} y={point.y:F3} z={point.z:F3}");
                yield break;
            }

            int index = shifts.Count;
            Vector3 delta = point - data.reference[index];
            float shift = new Vector2(delta.x, delta.z).magnitude;
            shifts.Add(shift);
            float fromAnchor = Vector3.Distance(rightController.position, anchor.transform.position);
            Log($"SHIFT M{index + 1}: {shift:F3} m (vertical {delta.y:F3} m, from anchor {fromAnchor:F2} m)");

            if (shifts.Count < data.reference.Count) yield break;

            float max = 0f, total = 0f;
            foreach (float s in shifts) { max = Mathf.Max(max, s); total += s; }
            string verdict = shifts.Count < Marks ? "NOT ENOUGH MARKS" : max <= Tolerance ? "PASS" : "FAIL";
            Log($"RESULT: marks={shifts.Count} max={max:F3} m mean={total / shifts.Count:F3} m {verdict} (limit {Tolerance:F2} m)");
            shifts.Clear();
        }

        private void ApplyFromAnchor(bool force)
        {
            float anchorYaw = Yaw(anchor.transform.rotation);
            Vector3 position = anchor.transform.position + Quaternion.Euler(0f, anchorYaw, 0f) * data.offset;
            float rotationY = anchorYaw + data.rotationY;
            var current = alignment.Current;

            if (!force &&
                Vector3.Distance(position, current.Offset) < 0.002f &&
                Mathf.Abs(Mathf.DeltaAngle(rotationY, current.RotationY)) < 0.1f)
                return;

            applying = true;
            try { alignment.ApplyRestored(position, rotationY, data.quality, data.anchorId); }
            finally { applying = false; }
        }

        private static float Yaw(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        private AnchorData ReadFile()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var read = JsonUtility.FromJson<AnchorData>(File.ReadAllText(FilePath));
                return read != null && Guid.TryParse(read.anchorId, out _) ? read : null;
            }
            catch (Exception e)
            {
                Log($"cannot read file: {e.Message}");
                return null;
            }
        }

        // Атомарная запись: сначала временный файл, потом замена.
        private void WriteFile()
        {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(data, true));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }

        private static void Log(string message) => Debug.Log($"[Anchor] {message}");
    }
}