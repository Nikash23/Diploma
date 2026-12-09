using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;
using InputDevice = UnityEngine.XR.InputDevice;

namespace XRInterior.Transfer
{
    /// <summary>
    /// Отладочный запуск A-09. Владелец: разработчик A.
    /// Работает только при галочке Debug Input и только в Development Build (или в редакторе),
    /// и только сочетанием: ДЕРЖАТЬ ЛЕВЫЙ GRIP + нажать ЛЕВУЮ ≡. Одна ≡ остаётся свободной для меню C.
    ///   grip + ≡ коротко:  перенос не идёт → «Перенести в MR»;
    ///                      ждём anchor → «Совместить заново»;
    ///                      ждём калибровку → «Готово»;
    ///                      вопрос о снимке → «Заменить».
    ///   grip + ≡ 2 с:      перенос не идёт → «Перенести в MR» с пересканированием (Space Setup);
    ///                      вопрос о снимке → «Оставить старый»;
    ///                      иначе → «Отмена».
    /// Вибрация левого контроллера: 1 длинная = готово, 2 коротких = ждёт ответа, 3 коротких = ошибка.
    /// Тестовый проект: открывается или создаётся по Г-образному шаблону B (как в VR).
    /// </summary>
    public class TransferTest : MonoBehaviour
    {
        [SerializeField] private TransferService service;
        [Tooltip("Отладочные кнопки включены")]
        [SerializeField] private bool debugInput = true;
        [Tooltip("Работать только в Development Build (и в редакторе)")]
        [SerializeField] private bool developmentBuildOnly = true;
        [SerializeField] private float holdSeconds = 2f;

        [Header("Тестовый проект «из VR»")]
        [SerializeField] private bool useTestProject = true;
        [SerializeField] private string testProjectName = "A-09 VR test room";
        [Tooltip("Г-образный шаблон B. Width = S6 10,04; Depth = S1 5,83; вырез 3,57 x 3,00 (стены S4 и S3)")]
        [SerializeField] private float width = 10.04f;
        [SerializeField] private float depth = 5.83f;
        [SerializeField] private float cutWidth = 3.57f;
        [SerializeField] private float cutDepth = 3.00f;
        [SerializeField] private float height = 2.50f;

        private InputAction _menu;
        private InputAction _grip;
        private float _pressTime = -1f;
        private bool _holdHandled;
        private bool _active;

        private void OnEnable()
        {
            if (service == null) service = FindFirstObjectByType<TransferService>();
            _active = debugInput && (!developmentBuildOnly || Debug.isDebugBuild);
            Debug.Log($"[Transfer] test buttons {(_active ? "ON (left grip + menu)" : "OFF")}, debug build {Debug.isDebugBuild}");

            _menu = new InputAction(type: InputActionType.Button);
            _menu.AddBinding("<XRController>{LeftHand}/menu");
            _menu.AddBinding("<XRController>{LeftHand}/menuButton");
            _grip = new InputAction(type: InputActionType.Button, binding: "<XRController>{LeftHand}/gripPressed");
            _menu.Enable();
            _grip.Enable();

            if (service != null)
            {
                service.ProgressChanged += OnProgress;
                service.TransferFinished += OnFinished;
            }
        }

        private void OnDisable()
        {
            if (service != null)
            {
                service.ProgressChanged -= OnProgress;
                service.TransferFinished -= OnFinished;
            }
            _menu?.Dispose();
            _grip?.Dispose();
        }

        private void Update()
        {
            if (!_active || service == null || _menu == null) return;

            // Нажатие засчитывается, только если в этот момент держится левый grip.
            if (_menu.WasPressedThisFrame() && _grip.IsPressed())
            {
                _pressTime = Time.time;
                _holdHandled = false;
            }
            if (_pressTime < 0f) return;

            if (_menu.IsPressed() && !_holdHandled && Time.time - _pressTime >= holdSeconds)
            {
                _holdHandled = true;
                OnHold();
            }

            if (_menu.WasReleasedThisFrame())
            {
                if (!_holdHandled) OnShort();
                _pressTime = -1f;
            }
        }

        private void OnShort()
        {
            switch (service.Stage)
            {
                case TransferStage.RestoringAnchor:
                    Debug.Log("[Transfer] test: short, skip anchor wait");
                    service.SkipAnchorWait();
                    return;
                case TransferStage.WaitingForCalibration:
                    Debug.Log("[Transfer] test: short, confirm");
                    service.ConfirmAlignment();
                    return;
                case TransferStage.WaitingForSnapshotReplace:
                    Debug.Log("[Transfer] test: short, replace snapshot");
                    service.ConfirmSnapshotReplace(true);
                    return;
            }
            if (service.IsRunning)
            {
                Debug.Log($"[Transfer] test: busy (stage {service.Stage})");
                return;
            }
            Debug.Log("[Transfer] test: short, transfer");
            StartTransfer(false);
        }

        private void OnHold()
        {
            if (service.Stage == TransferStage.WaitingForSnapshotReplace)
            {
                Debug.Log("[Transfer] test: hold, keep old snapshot");
                service.ConfirmSnapshotReplace(false);
            }
            else if (service.IsRunning)
            {
                Debug.Log("[Transfer] test: hold, cancel");
                service.Cancel();
            }
            else
            {
                Debug.Log("[Transfer] test: hold, transfer with rescan");
                StartTransfer(true);
            }
        }

        private void StartTransfer(bool rescan)
        {
            string projectId = useTestProject ? EnsureTestProject() : null;
            service.TransferToMR(projectId, rescan);
        }

        /// <summary>Открыть тестовый проект или создать его по Г-образному шаблону B (как в VR).</summary>
        private string EnsureTestProject()
        {
            ProjectServiceHost host = ProjectServiceHost.Instance;
            if (host == null || host.Service == null)
            {
                Debug.LogWarning("[Transfer] test: ProjectServiceHost not found");
                return null;
            }
            ProjectService svc = host.Service;
            if (svc.Current != null && svc.Current.Name == testProjectName) return svc.Current.Id;

            foreach (ProjectInfo info in svc.ListProjects())
            {
                if (info.Name != testProjectName) continue;
                Debug.Log($"[Transfer] test: opening saved test project {info.Id}");
                return info.Id;
            }

            var spec = new RoomSpec
            {
                Name = "Тестовая комната",
                Template = RoomTemplate.LShaped,
                Params = new Dictionary<string, float>
                {
                    { TemplateParam.Width, width },
                    { TemplateParam.Depth, depth },
                    { TemplateParam.CutWidth, cutWidth },
                    { TemplateParam.CutDepth, cutDepth }
                },
                Height = height
            };
            try
            {
                Project p = TemplateProjectBuilder.CreateFromTemplate(svc, testProjectName, spec);
                Debug.Log($"[Transfer] test: created VR test project {p.Id} from L-shaped template " +
                          $"{width:F2} x {depth:F2}, cut {cutWidth:F2} x {cutDepth:F2}, height {height:F2}");
                return p.Id;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Transfer] test: cannot create test project: " + e.Message);
                return null;
            }
        }

        private TransferStage _lastBuzzStage = TransferStage.Idle;

        private void OnProgress(TransferProgress p)
        {
            bool asks = p.Stage == TransferStage.WaitingForCalibration || p.Stage == TransferStage.WaitingForSnapshotReplace;
            if (asks && p.Stage != _lastBuzzStage) StartCoroutine(Buzz(2, 0.08f));
            _lastBuzzStage = p.Stage;
        }

        private void OnFinished(TransferResult r)
        {
            _lastBuzzStage = TransferStage.Idle;
            Debug.Log($"[Transfer] test: finished {r.Stage}, success {r.Success}, by {r.AlignedBy}, quality {r.Quality:F0}, " +
                      $"snapshot {(r.SnapshotSaved ? r.SnapshotId : "not saved")}, anchor {r.AnchorId}, {r.Seconds:F1} s");
            if (r.Success) StartCoroutine(Buzz(1, 0.4f));
            else if (r.Stage == TransferStage.Failed) StartCoroutine(Buzz(3, 0.08f));
        }

        private IEnumerator Buzz(int count, float seconds)
        {
            for (int i = 0; i < count; i++)
            {
                InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (left.isValid) left.SendHapticImpulse(0, 0.6f, seconds);
                yield return new WaitForSeconds(seconds + 0.12f);
            }
        }
    }
}
