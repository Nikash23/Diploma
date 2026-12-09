using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Meta.XR.MRUtilityKit;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XRInterior.Reality;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;
using ProjectAlignment = XrInterior.ProjectData.Alignment;

namespace XRInterior.Transfer
{
    /// <summary>Этап переноса VR→MR (для экрана хода у C).</summary>
    public enum TransferStage
    {
        Idle,                      // ничего не происходит
        OpeningProject,            // открываю проект
        SwitchingToMR,             // включаю passthrough
        LoadingScan,               // разрешение, загрузка скана, при необходимости Space Setup
        RestoringAnchor,           // жду anchor (A-06); кнопка «Совместить заново» = SkipAnchorWait()
        Aligning,                  // автосовмещение (A-08)
        WaitingForCalibration,     // ручная калибровка (A-05) и «Готово» = ConfirmAlignment()
        WaitingForSnapshotReplace, // «Заменить снимок?» = ConfirmSnapshotReplace(true/false)
        Saving,                    // anchor, привязка, снимок
        Done,
        Failed,
        Cancelled
    }

    /// <summary>Чем совмещён проект.</summary>
    public enum AlignmentSource { None, Anchor, Auto, Manual }

    /// <summary>Ход переноса для экрана C.</summary>
    public struct TransferProgress
    {
        public TransferStage Stage;
        public float Progress;      // 0..1
        public string Message;      // текст для пользователя
        public int SecondsLeft;     // для RestoringAnchor: сколько ещё ждать, иначе -1
        public bool NoScan;         // скана нет: работает только ручная калибровка, снимок не сохранится
    }

    /// <summary>Итог переноса.</summary>
    public struct TransferResult
    {
        public bool Success;
        public TransferStage Stage;          // Done, Failed или Cancelled
        public string ProjectId;
        public string ProjectName;
        public AlignmentSource AlignedBy;
        public float Quality;                // 0..100
        public string SnapshotId;            // пусто, если снимок не сохранялся
        public bool SnapshotSaved;
        public string AnchorId;              // пусто, если anchor не сохранён
        public float Seconds;
        public string Message;
    }

    /// <summary>
    /// A-09 (FR-213): команда «Перенести в MR». Владелец: разработчик A.
    /// Шаги: проект → MR (passthrough) → разрешение и скан (MRUK, при необходимости Space Setup) →
    /// контур проекта → anchor (A-06) или автосовмещение (A-08) → при низком качестве или без скана
    /// ручная калибровка (A-05) и «Готово» → (подтверждение замены снимка) → anchor →
    /// привязка и снимок в координатах проекта (команды B).
    /// Если скана нет (отказ в разрешении, Space Setup не пройден), перенос не зависает:
    /// предлагается ручная калибровка, снимок не сохраняется.
    /// Логи: фильтр [Transfer].
    /// </summary>
    public class TransferService : MonoBehaviour
    {
        private const string ScenePermission = "com.oculus.permission.USE_SCENE";

        [Header("Ссылки (если пусто, ищутся в сцене)")]
        [SerializeField] private ModeService modeService;
        [SerializeField] private RealityService reality;
        [SerializeField] private AlignmentService alignment;
        [SerializeField] private AutoAlignService autoAlign;
        [SerializeField] private AnchorStore anchorStore;
        [SerializeField] private ProjectOutline outline;
        [Tooltip("Тот же ProjectRoot, что у AlignmentService")]
        [SerializeField] private Transform projectRoot;

        [Header("Сканирование")]
        [Tooltip("Если комната не отсканирована, сразу открыть Space Setup")]
        [SerializeField] private bool autoSpaceSetup = true;
        [Tooltip("Сколько ждать загрузку скана (Space Setup может идти долго), с")]
        [SerializeField] private float scanTimeout = 180f;
        [Tooltip("Нет скана (отказ, ошибка): предложить ручную калибровку вместо ошибки")]
        [SerializeField] private bool manualWhenNoScan = true;
        [Tooltip("Сколько ждать ответа на запрос разрешения, с (Quest может не показать окно повторно)")]
        [SerializeField] private float permissionTimeout = 15f;

        [Header("Совмещение")]
        [Tooltip("Если у проекта сохранён anchor и он восстановился, автосовмещение не запускать")]
        [SerializeField] private bool preferAnchor = true;
        [Tooltip("Сколько ждать восстановления anchor, с (можно прервать SkipAnchorWait)")]
        [SerializeField] private float anchorWaitSeconds = 60f;
        [Tooltip("Брать контур для автосовмещения из помещения проекта B (Rooms[0].Boundary)")]
        [SerializeField] private bool outlineFromProject = true;
        [Tooltip("При хорошем качестве сохранять сразу, без кнопки «Готово»")]
        [SerializeField] private bool autoConfirmWhenGood = true;

        [Header("Сохранение")]
        [Tooltip("В проекте один снимок: новый заменяет старый")]
        [SerializeField] private bool replaceSnapshot = true;
        [Tooltip("Перед заменой существующего снимка спросить пользователя")]
        [SerializeField] private bool askBeforeReplace = true;
        [Tooltip("После подтверждения сохранить spatial anchor (A-06)")]
        [SerializeField] private bool saveAnchor = true;
        [SerializeField] private float anchorSaveTimeout = 20f;

        public TransferStage Stage { get; private set; } = TransferStage.Idle;
        public bool IsRunning { get; private set; }
        public TransferResult Last { get; private set; }

        /// <summary>Ход переноса (смена этапа, текста, обратный отсчёт anchor).</summary>
        public event Action<TransferProgress> ProgressChanged;
        /// <summary>Перенос закончен (успех, ошибка или отмена).</summary>
        public event Action<TransferResult> TransferFinished;

        private ICommandService _commands;
        private Coroutine _routine;
        private TransferResult _result;
        private float _startTime;
        private bool _confirmed;
        private bool _skipAnchor;
        private int _replaceAnswer;          // 0 = нет ответа, 1 = заменить, -1 = оставить старый
        private bool _userMovedProject;
        private bool _noScan;
        private bool _permissionDeniedThisSession;

        private static readonly JsonSerializer Json = JsonSerializer.Create(new JsonSerializerSettings
        {
            // Как ProjectSerializer у B: camelCase, enum строкой.
            ContractResolver = new DefaultContractResolver
            {
                NamingStrategy = new CamelCaseNamingStrategy { ProcessDictionaryKeys = false }
            },
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) },
            NullValueHandling = NullValueHandling.Ignore
        });

        // ------------------------------------------------------------------
        // Команды для меню C
        // ------------------------------------------------------------------

        /// <summary>Подключить общий ICommandService (когда B вынесет его в сцену).</summary>
        public void SetCommandService(ICommandService commands) => _commands = commands;

        /// <summary>«Перенести в MR» для открытого проекта.</summary>
        public void TransferToMR() => TransferToMR(null, false);

        /// <summary>«Перенести в MR». projectId = null: открытый проект. rescan = true: заново Space Setup.</summary>
        public void TransferToMR(string projectId, bool rescan = false)
        {
            if (IsRunning)
            {
                Debug.LogWarning($"[Transfer] already running (stage {Stage})");
                return;
            }
            _routine = StartCoroutine(Run(projectId, rescan));
        }

        /// <summary>«Совместить заново»: не ждать anchor, сразу автосовмещение.</summary>
        public void SkipAnchorWait()
        {
            if (Stage != TransferStage.RestoringAnchor) { Debug.Log($"[Transfer] skip ignored: stage {Stage}"); return; }
            _skipAnchor = true;
            Debug.Log("[Transfer] anchor wait skipped by user");
        }

        /// <summary>«Готово»: проект стоит на месте. Работает на этапе WaitingForCalibration.</summary>
        public void ConfirmAlignment()
        {
            if (Stage != TransferStage.WaitingForCalibration) { Debug.Log($"[Transfer] confirm ignored: stage {Stage}"); return; }
            _confirmed = true;
            Debug.Log("[Transfer] alignment confirmed by user");
        }

        /// <summary>Ответ на «Заменить снимок помещения?»: true = заменить, false = оставить старый.</summary>
        public void ConfirmSnapshotReplace(bool replace)
        {
            if (Stage != TransferStage.WaitingForSnapshotReplace) { Debug.Log($"[Transfer] replace answer ignored: stage {Stage}"); return; }
            _replaceAnswer = replace ? 1 : -1;
            Debug.Log($"[Transfer] snapshot replace answer: {(replace ? "replace" : "keep old")}");
        }

        /// <summary>«Отмена». Режим MR и положение проекта остаются, в проект ничего не пишется.</summary>
        public void Cancel()
        {
            if (!IsRunning) return;
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            if (alignment != null) alignment.AlignmentChanged -= OnAlignmentChanged;
            Finish(false, TransferStage.Cancelled, "Перенос в MR отменён.", "cancelled by user");
        }

        // ------------------------------------------------------------------
        // Основной ход
        // ------------------------------------------------------------------

        private void Awake()
        {
            if (modeService == null) modeService = FindFirstObjectByType<ModeService>();
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            if (alignment == null) alignment = FindFirstObjectByType<AlignmentService>();
            if (autoAlign == null) autoAlign = FindFirstObjectByType<AutoAlignService>();
            if (anchorStore == null) anchorStore = FindFirstObjectByType<AnchorStore>();
            if (outline == null) outline = FindFirstObjectByType<ProjectOutline>();
        }

        private void OnDisable()
        {
            if (alignment != null) alignment.AlignmentChanged -= OnAlignmentChanged;
        }

        private IEnumerator Run(string projectId, bool rescan)
        {
            IsRunning = true;
            _startTime = Time.realtimeSinceStartup;
            _result = new TransferResult();
            _noScan = false;
            Debug.Log($"[Transfer] START: project {(string.IsNullOrEmpty(projectId) ? "(current)" : projectId)}, rescan {rescan}");

            string missing = CheckReferences();
            if (missing != null)
            {
                Fail("Перенос невозможен: не настроена сцена (" + missing + ").", "references not set: " + missing);
                yield break;
            }

            // 1. Проект
            Report(TransferStage.OpeningProject, 0.05f, "Открываю проект...");
            Project project = OpenProject(projectId, out string openError);
            if (project == null)
            {
                Fail(openError, "no project: " + openError);
                yield break;
            }
            _result.ProjectId = project.Id;
            _result.ProjectName = project.Name;
            Debug.Log($"[Transfer] project '{project.Name}' ({project.Id}), source {project.Source}, " +
                      $"rooms {project.Rooms.Count}, walls {project.Walls.Count}, objects {project.Objects.Count}, " +
                      $"snapshots {project.SpaceSnapshots.Count}, alignments {project.Alignments.Count}");

            // 2. MR
            Report(TransferStage.SwitchingToMR, 0.10f, "Включаю режим MR (passthrough)...");
            if (modeService.CurrentMode != AppMode.MR) modeService.SetMode(AppMode.MR);
            yield return null;

            // 3. Разрешение и скан
            bool scanOk = false;
            string scanError = null;
            yield return LoadScan(rescan, (ok, err) => { scanOk = ok; scanError = err; });
            if (!scanOk)
            {
                if (!manualWhenNoScan)
                {
                    Fail(scanError, "scan failed");
                    yield break;
                }
                _noScan = true;
                Debug.Log("[Transfer] no scan, manual calibration offered");
            }
            else
            {
                Debug.Log($"[Transfer] scan ready: planes {reality.GetPlanes().Count}, volumes {reality.GetVolumes().Count}, " +
                          $"floorY {reality.FloorY:F2}, height {reality.RoomHeight:F2}");
            }

            // 4. Контур проекта (для автосовмещения и жёлтой линии)
            ApplyProjectOutline(project);

            // 5. Совмещение
            AlignmentSource by = AlignmentSource.None;
            float quality = 0f;
            bool needsCalibration = false;
            string alignMessage = null;

            ProjectAlignment saved = FindQuestAlignment(project);
            string projectAnchor = saved != null ? saved.AnchorId : null;

            // 5а. Anchor проекта (A-06)
            if (preferAnchor && !rescan && anchorStore != null && !string.IsNullOrEmpty(projectAnchor) &&
                projectAnchor == anchorStore.SavedAnchorId)
            {
                _skipAnchor = false;
                float waited = 0f;
                int lastShown = -1;
                while (anchorStore.IsRestoring && !_skipAnchor && waited < anchorWaitSeconds)
                {
                    int left = Mathf.CeilToInt(anchorWaitSeconds - waited);
                    if (left != lastShown)
                    {
                        lastShown = left;
                        Report(TransferStage.RestoringAnchor, 0.40f,
                            "Восстанавливаю сохранённую привязку. Осмотрите комнату. " +
                            "Чтобы не ждать, нажмите «Совместить заново».", left, quiet: left % 10 != 0);
                    }
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                AlignmentResult cur = alignment.Current;
                if (!_skipAnchor && cur.Success && cur.AnchorId == projectAnchor)
                {
                    by = AlignmentSource.Anchor;
                    quality = cur.Quality;
                    alignMessage = $"Привязка восстановлена по anchor. Качество {quality:F0} из 100.";
                    Debug.Log($"[Transfer] aligned by anchor {projectAnchor}, quality {quality:F0}, waited {waited:F1} s");
                }
                else
                {
                    Debug.Log($"[Transfer] anchor {projectAnchor} not used (skipped {_skipAnchor}, waited {waited:F1} s, " +
                              $"restoring {anchorStore.IsRestoring}, following {anchorStore.IsFollowing}, " +
                              $"alignment success {cur.Success}, alignment anchor '{cur.AnchorId}')");
                }
            }
            else if (rescan)
            {
                Debug.Log("[Transfer] rescan requested: anchor not used, running auto alignment");
            }
            else
            {
                Debug.Log($"[Transfer] no matching anchor (project '{projectAnchor ?? "none"}', store '{anchorStore?.SavedAnchorId ?? "none"}')");
            }

            // 5б. Автосовмещение (A-08), если есть скан
            if (by == AlignmentSource.None && !_noScan)
            {
                Report(TransferStage.Aligning, 0.55f, "Совмещаю проект со стенами комнаты...");
                if (alignment.Current.Success) alignment.Reset(); // старая привязка не должна мешать

                bool finished = false;
                AutoAlignResult ar = default;
                Action<AutoAlignResult> handler = r => { ar = r; finished = true; };
                autoAlign.AutoAlignFinished += handler;
                autoAlign.Run();
                float waited = 0f;
                while (!finished && waited < 30f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                autoAlign.AutoAlignFinished -= handler;

                if (!finished)
                {
                    needsCalibration = true;
                    alignMessage = "Автосовмещение не ответило.";
                    Debug.LogWarning("[Transfer] auto alignment timeout");
                }
                else
                {
                    quality = ar.Quality;
                    alignMessage = ar.Message;
                    needsCalibration = ar.NeedsCalibration || !ar.Applied;
                    by = ar.Applied ? AlignmentSource.Auto : AlignmentSource.None;
                    Debug.Log($"[Transfer] auto alignment: applied {ar.Applied}, quality {ar.Quality:F0}, " +
                              $"coverage {ar.Coverage * 100f:F1}%, mean error {ar.MeanError * 100f:F1} cm, needs calibration {ar.NeedsCalibration}");
                }
            }
            if (_noScan && by == AlignmentSource.None)
            {
                needsCalibration = true;
                alignMessage = scanError + " Автосовмещение без скана невозможно.";
            }

            // 6. Ручная калибровка (A-05) и «Готово»
            if (needsCalibration || !autoConfirmWhenGood)
            {
                _confirmed = false;
                _userMovedProject = false;
                alignment.AlignmentChanged += OnAlignmentChanged;

                string text;
                if (_noScan)
                    text = alignMessage + " Выполните ручную калибровку по двум точкам и нажмите «Готово». " +
                           "Снимок помещения в этот раз не сохранится.";
                else if (needsCalibration)
                    text = (alignMessage ?? "Качество совмещения низкое.") +
                           " Поправьте проект (калибровка по двум точкам или стики) и нажмите «Готово».";
                else
                    text = (alignMessage ?? "Проект совмещён.") + " Проверьте положение и нажмите «Готово».";
                Report(TransferStage.WaitingForCalibration, 0.70f, text);

                while (true)
                {
                    while (!_confirmed) yield return null;
                    _confirmed = false;
                    if (alignment.Current.Success) break;
                    Report(TransferStage.WaitingForCalibration, 0.70f,
                        "Проект ещё не совмещён. Выполните калибровку по двум точкам, затем нажмите «Готово».");
                }
                alignment.AlignmentChanged -= OnAlignmentChanged;

                if (_userMovedProject || by == AlignmentSource.None) by = AlignmentSource.Manual;
                quality = alignment.Current.Quality;
                Debug.Log($"[Transfer] confirmed: aligned by {by}, quality {quality:F0}, user moved project {_userMovedProject}");
            }

            // 7. Нужен ли новый снимок
            bool writeSnapshot = !_noScan;
            if (writeSnapshot && by == AlignmentSource.Anchor && project.SpaceSnapshots.Count > 0 && !rescan)
            {
                writeSnapshot = false; // комната та же, привязка та же: снимок не трогаем
                Debug.Log("[Transfer] aligned by anchor, existing snapshot kept");
            }
            if (writeSnapshot && replaceSnapshot && askBeforeReplace && project.SpaceSnapshots.Count > 0)
            {
                _replaceAnswer = 0;
                SpaceSnapshot old = project.SpaceSnapshots[project.SpaceSnapshots.Count - 1];
                Report(TransferStage.WaitingForSnapshotReplace, 0.80f,
                    $"В проекте уже есть снимок помещения от {old.CapturedAt.ToLocalTime():dd.MM.yyyy HH:mm}. " +
                    "Заменить его новым?");
                while (_replaceAnswer == 0) yield return null;
                writeSnapshot = _replaceAnswer > 0;
            }

            // 8. Сохранение: сначала anchor, чтобы привязка в снимке и в проекте была с anchorId
            ICommandService commands = GetCommands();
            if (commands == null)
            {
                Fail("Не найден сервис команд проекта, ничего не сохранено.", "no command service");
                yield break;
            }

            string anchorId = by == AlignmentSource.Anchor ? projectAnchor : null;
            if (anchorId == null && saveAnchor && anchorStore != null)
            {
                Report(TransferStage.Saving, 0.85f, "Сохраняю привязку (anchor)...");
                bool done = false, ok = false;
                string id = null;
                Action<bool, string> h = (s, i) => { done = true; ok = s; id = i; };
                anchorStore.SaveFinished += h;
                alignment.SaveAnchor();
                float waited = 0f;
                while (!done && waited < anchorSaveTimeout)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                anchorStore.SaveFinished -= h;
                if (ok) anchorId = id;
                Debug.Log($"[Transfer] anchor save: {(ok ? "OK " + id : done ? "FAILED" : "TIMEOUT")} ({waited:F1} s)");
            }

            Report(TransferStage.Saving, 0.92f, writeSnapshot
                ? "Сохраняю снимок помещения и привязку в проект..."
                : "Сохраняю привязку в проект...");
            ProjectAlignment record = BuildAlignmentRecord(anchorId, quality, by);

            try
            {
                commands.Execute(new SetAlignmentCommand(record));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Transfer] alignment record not saved: " + e.Message);
            }

            if (writeSnapshot)
            {
                SpaceSnapshot snapshot;
                try
                {
                    snapshot = BuildProjectSnapshot(quality, by, record);
                    commands.Execute(new SetSpaceSnapshotCommand(snapshot, replaceSnapshot));
                }
                catch (Exception e)
                {
                    Fail("Не удалось сохранить снимок: " + e.Message, "snapshot save failed: " + e);
                    yield break;
                }
                _result.SnapshotId = snapshot.Id;
                _result.SnapshotSaved = true;
                Debug.Log($"[Transfer] snapshot {snapshot.Id} saved: planes {snapshot.Planes.Count}, volumes {snapshot.Volumes.Count}, " +
                          $"boundary {snapshot.FloorBoundary.Count}, quality {snapshot.Quality}, frame project, " +
                          $"alignment anchor {record.AnchorId}, rotY {record.RotationY:F2}");
                LogSnapshotWalls(snapshot);
            }

            _result.AnchorId = anchorId ?? "";
            _result.AlignedBy = by;
            _result.Quality = quality;

            string doneText = $"Проект «{project.Name}» открыт в комнате. " +
                              $"Совмещение: {SourceText(by)}, качество {quality:F0} из 100." +
                              (_noScan ? " Скана нет, снимок помещения не сохранён." :
                               !writeSnapshot ? " Снимок помещения оставлен прежний." : "") +
                              (string.IsNullOrEmpty(anchorId) ? " Привязка без anchor: после перезапуска совмещение повторится." : "");
            Finish(true, TransferStage.Done, doneText,
                $"aligned by {by}, quality {quality:F0}, anchor {anchorId ?? "none"}, snapshot {(writeSnapshot ? "saved" : "not saved")}, no scan {_noScan}");
        }

        // ------------------------------------------------------------------
        // Шаги
        // ------------------------------------------------------------------

        private string CheckReferences()
        {
            var miss = new List<string>();
            if (modeService == null) miss.Add("ModeService");
            if (reality == null) miss.Add("RealityService");
            if (alignment == null) miss.Add("AlignmentService");
            if (autoAlign == null) miss.Add("AutoAlignService");
            if (outline == null) miss.Add("ProjectOutline");
            if (projectRoot == null) miss.Add("ProjectRoot");
            return miss.Count == 0 ? null : string.Join(", ", miss);
        }

        private Project OpenProject(string projectId, out string error)
        {
            error = null;
            ProjectServiceHost host = ProjectServiceHost.Instance;
            if (host == null || host.Service == null)
            {
                error = "Сервис проектов не найден (ProjectServiceHost).";
                return null;
            }
            ProjectService svc = host.Service;
            if (!string.IsNullOrEmpty(projectId) && (svc.Current == null || svc.Current.Id != projectId))
            {
                try { svc.Load(projectId); }
                catch (Exception e)
                {
                    error = "Не удалось открыть проект: " + e.Message;
                    return null;
                }
            }
            if (svc.Current == null)
            {
                error = "Нет открытого проекта. Откройте проект, созданный в VR, и повторите.";
                return null;
            }
            return svc.Current;
        }

        private IEnumerator LoadScan(bool rescan, Action<bool, string> done)
        {
            if (MRUK.Instance == null)
            {
                done(false, "Сканирование недоступно: в сцене нет MRUK.");
                yield break;
            }

            // Разрешение на пространственные данные (вопрос 18: отказ не должен вешать перенос)
            Report(TransferStage.LoadingScan, 0.15f, "Проверяю разрешение на пространственные данные...");
            int permission = 0; // 1 = есть, -1 = отказ
            yield return EnsureScenePermission(r => permission = r);
            if (permission < 0)
            {
                done(false, "Нет разрешения на пространственные данные (отказ пользователя). " +
                            "Его можно включить в настройках Quest: Приложения → разрешения.");
                yield break;
            }

            if (rescan)
            {
                Report(TransferStage.LoadingScan, 0.20f, "Запускаю сканирование комнаты (Space Setup)...");
                Task<bool> setup = RequestSpaceSetupAsync();
                while (!setup.IsCompleted) yield return null;
                bool setupOk = !setup.IsFaulted && setup.Result;
                Debug.Log($"[Transfer] Space Setup finished: {setupOk}" +
                          (setup.IsFaulted ? " (" + setup.Exception?.GetBaseException().Message + ")" : ""));
                if (!setupOk)
                {
                    done(false, "Сканирование комнаты не пройдено (отменено или ошибка).");
                    yield break;
                }
            }
            else if (reality.GetPlanes().Count > 0)
            {
                Report(TransferStage.LoadingScan, 0.30f, "Скан комнаты уже загружен.");
                done(true, null);
                yield break;
            }

            Report(TransferStage.LoadingScan, 0.25f, autoSpaceSetup && !rescan
                ? "Загружаю скан комнаты. Если комнаты нет, откроется настройка пространства..."
                : "Загружаю скан комнаты...");

            Task<MRUK.LoadDeviceResult> load = MRUK.Instance.LoadSceneFromDevice(autoSpaceSetup && !rescan);
            float waited = 0f;
            while (!load.IsCompleted && waited < scanTimeout)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!load.IsCompleted)
            {
                done(false, "Скан комнаты не загрузился вовремя.");
                yield break;
            }
            if (load.IsFaulted)
            {
                Debug.LogWarning("[Transfer] LoadSceneFromDevice error: " + load.Exception?.GetBaseException().Message);
                done(false, "Ошибка загрузки скана комнаты.");
                yield break;
            }

            MRUK.LoadDeviceResult result = load.Result;
            Debug.Log($"[Transfer] LoadSceneFromDevice: {result} ({waited:F1} s)");
            if (result == MRUK.LoadDeviceResult.NoScenePermission)
            {
                done(false, "Нет разрешения на пространственные данные.");
                yield break;
            }
            if (result == MRUK.LoadDeviceResult.NoRoomsFound)
            {
                done(false, "Комната не отсканирована (настройка пространства не пройдена).");
                yield break;
            }
            if (result != MRUK.LoadDeviceResult.Success && result != MRUK.LoadDeviceResult.DiscoveryOngoing)
            {
                done(false, "Скан комнаты не загружен (" + result + ").");
                yield break;
            }

            // RealityService обновляется по событию загрузки сцены MRUK.
            yield return new WaitForSecondsRealtime(0.5f);
            float t = 0f;
            while (reality.GetPlanes().Count == 0 && t < 10f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            if (reality.GetPlanes().Count == 0)
            {
                done(false, "В скане нет стен и пола.");
                yield break;
            }
            done(true, null);
        }

        /// <summary>Проверить и при необходимости запросить разрешение USE_SCENE. Ответ: 1 есть, -1 отказ.</summary>
        private IEnumerator EnsureScenePermission(Action<int> answer)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission))
            {
                answer(1);
                yield break;
            }
            if (_permissionDeniedThisSession)
            {
                // Повторно окно Quest часто не показывает: не ждём зря.
                Debug.Log("[Transfer] scene permission: DENIED earlier in this session, not asking again");
                answer(-1);
                yield break;
            }
            int state = 0;
            var callbacks = new UnityEngine.Android.PermissionCallbacks();
            callbacks.PermissionGranted += _ => state = 1;
            callbacks.PermissionDenied += _ => state = -1;
#pragma warning disable 618
            callbacks.PermissionDeniedAndDontAskAgain += _ => state = -1;
#pragma warning restore 618
            Debug.Log("[Transfer] requesting scene permission");
            UnityEngine.Android.Permission.RequestUserPermission(ScenePermission, callbacks);
            float waited = 0f;
            int lastShown = -1;
            while (state == 0 && waited < permissionTimeout)
            {
                int left = Mathf.CeilToInt(permissionTimeout - waited);
                if (left != lastShown)
                {
                    lastShown = left;
                    Report(TransferStage.LoadingScan, 0.15f,
                        "Разрешите доступ к пространственным данным в окне запроса.", left, quiet: true);
                }
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            // Окно может прийти после возврата в приложение: проверяем ещё раз напрямую.
            if (state == 0 && UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission)) state = 1;
            if (state <= 0) _permissionDeniedThisSession = true;
            Debug.Log($"[Transfer] scene permission: {(state > 0 ? "granted" : state < 0 ? "DENIED" : "NO ANSWER (" + permissionTimeout + " s), treated as denied")}");
            answer(state > 0 ? 1 : -1);
#else
            answer(1);
            yield break;
#endif
        }

        private static async Task<bool> RequestSpaceSetupAsync()
        {
            return await OVRScene.RequestSpaceSetup();
        }

        private void ApplyProjectOutline(Project project)
        {
            if (!outlineFromProject)
            {
                Debug.Log($"[Transfer] outline: inspector values ({outline.Corners.Count} corners)");
                return;
            }
            Room room = project.Rooms.Count > 0 ? project.Rooms[0] : null;
            if (room == null || room.Boundary == null || room.Boundary.Count < 3)
            {
                Debug.LogWarning($"[Transfer] project has no room outline, using inspector outline ({outline.Corners.Count} corners)");
                return;
            }
            var pts = new List<Vector2>(room.Boundary.Count);
            foreach (PlanPoint p in room.Boundary) pts.Add(new Vector2(p.X, p.Z));
            outline.SetCorners(pts);

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % pts.Count];
                sb.Append($" ({a.x:F2};{a.y:F2})->{Vector2.Distance(a, b):F2}m");
            }
            Debug.Log($"[Transfer] outline from project room '{room.Name}': {pts.Count} corners:{sb}");
        }

        private static ProjectAlignment FindQuestAlignment(Project project)
        {
            foreach (ProjectAlignment a in project.Alignments)
                if (a != null && a.Platform == XrPlatform.Quest) return a;
            return null;
        }

        private void OnAlignmentChanged(AlignmentResult r)
        {
            _userMovedProject = true;
        }

        private ICommandService GetCommands()
        {
            if (_commands != null) return _commands;
            ProjectServiceHost host = ProjectServiceHost.Instance;
            if (host == null || host.Service == null) return null;
            // Пока у B нет общего ICommandService в сцене, создаём свой на том же сервисе проектов.
            _commands = new CommandService(host.Service);
            Debug.Log("[Transfer] own CommandService created (no shared one set)");
            return _commands;
        }

        // ------------------------------------------------------------------
        // Снимок и привязка
        // ------------------------------------------------------------------

        /// <summary>
        /// Снимок по скану (SpaceSnapshotBuilder, A-04), переведённый в координаты проекта.
        /// В снимок записывается привязка, при которой он снят (поле "alignment", формат Alignment B):
        /// если калибровку потом поправят, снимок можно пересчитать.
        /// </summary>
        private SpaceSnapshot BuildProjectSnapshot(float quality, AlignmentSource by, ProjectAlignment record)
        {
            SpaceSnapshot snap = SpaceSnapshotBuilder.Build(reality);
            float rootYaw = projectRoot.eulerAngles.y;

            foreach (SnapshotPlane p in snap.Planes)
            {
                p.Center = ToProject(p.Center);
                p.RotationY = Normalize360(p.RotationY - rootYaw);
            }
            foreach (SnapshotVolume v in snap.Volumes)
            {
                v.Center = ToProject(v.Center);
                v.RotationY = Normalize360(v.RotationY - rootYaw);
            }
            for (int i = 0; i < snap.FloorBoundary.Count; i++)
            {
                PlanPoint b = snap.FloorBoundary[i];
                Vector3 local = projectRoot.InverseTransformPoint(new Vector3(b.X, reality.FloorY, b.Z));
                snap.FloorBoundary[i] = new PlanPoint(local.x, local.z);
            }
            snap.FloorHeight = reality.FloorY - projectRoot.position.y;
            snap.Quality = Mathf.RoundToInt(Mathf.Clamp(quality, 0f, 100f));
            snap.UnknownFields = new Dictionary<string, JToken>
            {
                { "frame", "project" },
                { "alignedBy", by.ToString().ToLowerInvariant() },
                { "createdBy", "A-09 transfer VR->MR" },
                // Когда B добавит поле Alignment в SpaceSnapshot с именем "alignment",
                // оно прочитается из этого же ключа без миграции.
                { "alignment", JObject.FromObject(record, Json) }
            };
            return snap;
        }

        private Vec3 ToProject(Vec3 world)
        {
            Vector3 l = projectRoot.InverseTransformPoint(new Vector3(world.X, world.Y, world.Z));
            return new Vec3(l.x, l.y, l.z);
        }

        private ProjectAlignment BuildAlignmentRecord(string anchorId, float quality, AlignmentSource by)
        {
            bool withAnchor = !string.IsNullOrEmpty(anchorId) && anchorStore != null && anchorStore.SavedAnchorId == anchorId;
            Vector3 offset = withAnchor ? anchorStore.SavedOffset : alignment.Current.Offset;
            float rotY = withAnchor ? anchorStore.SavedRotationY : alignment.Current.RotationY;
            return new ProjectAlignment
            {
                Platform = XrPlatform.Quest,
                AnchorId = withAnchor ? anchorId : "",
                Offset = new Vec3(offset.x, offset.y, offset.z),
                RotationY = rotY,
                Quality = Mathf.RoundToInt(Mathf.Clamp(quality, 0f, 100f)),
                UnknownFields = new Dictionary<string, JToken>
                {
                    // anchor: начало проекта в координатах anchor; session: мировые координаты этого запуска.
                    { "offsetFrame", withAnchor ? "anchor" : "session" },
                    { "alignedBy", by.ToString().ToLowerInvariant() },
                    { "alignedAt", DateTime.UtcNow.ToString("o") }
                }
            };
        }

        private static float Normalize360(float a)
        {
            a %= 360f;
            return a < 0f ? a + 360f : a;
        }

        private void LogSnapshotWalls(SpaceSnapshot snap)
        {
            foreach (SnapshotPlane p in snap.Planes)
            {
                if (p.Kind != SnapshotPlaneKind.Wall && p.Kind != SnapshotPlaneKind.Door) continue;
                Debug.Log($"[Transfer] snapshot {p.Kind} {p.Id}: center ({p.Center.X:F2}; {p.Center.Z:F2}), " +
                          $"rotY {p.RotationY:F1}, width {p.Size.Width:F2} m");
            }
        }

        // ------------------------------------------------------------------
        // События
        // ------------------------------------------------------------------

        private void Report(TransferStage stage, float progress, string message, int secondsLeft = -1, bool quiet = false)
        {
            if (!quiet || Stage != stage)
                Debug.Log($"[Transfer] stage {stage} ({progress * 100f:F0}%)" + (secondsLeft >= 0 ? $", {secondsLeft} s left" : ""));
            Stage = stage;
            ProgressChanged?.Invoke(new TransferProgress
            {
                Stage = stage,
                Progress = progress,
                Message = message,
                SecondsLeft = secondsLeft,
                NoScan = _noScan
            });
        }

        private void Fail(string message, string log)
        {
            Finish(false, TransferStage.Failed, message, log);
        }

        private void Finish(bool success, TransferStage stage, string message, string log)
        {
            _result.Success = success;
            _result.Stage = stage;
            _result.Message = message;
            _result.Seconds = Time.realtimeSinceStartup - _startTime;
            Last = _result;
            Stage = stage;
            IsRunning = false;
            _routine = null;
            Debug.Log($"[Transfer] RESULT {stage}: {log}; time {_result.Seconds:F1} s");
            ProgressChanged?.Invoke(new TransferProgress
            {
                Stage = stage,
                Progress = success ? 1f : 0f,
                Message = message,
                SecondsLeft = -1,
                NoScan = _noScan
            });
            TransferFinished?.Invoke(_result);
        }

        private static string SourceText(AlignmentSource s)
        {
            switch (s)
            {
                case AlignmentSource.Anchor: return "по сохранённому anchor";
                case AlignmentSource.Auto: return "автоматическое";
                case AlignmentSource.Manual: return "с ручной коррекцией";
                default: return "нет";
            }
        }
    }
}