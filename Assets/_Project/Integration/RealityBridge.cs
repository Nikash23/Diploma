// Связка редактора B с сервисами A в шлеме: настоящий скан комнаты, привязка проекта к стенам, режим VR/MR,
// красная подсветка настоящих предметов. Подключается сам при загрузке любой сцены, где есть ProjectPreview,
// ничего в сцену добавлять не нужно.
//
//  - ScanSource: «Сканировать комнату заново» открывает системную настройку пространства Quest (Space Setup:
//    пользователь обходит комнату, шлем сам находит стены, окна, двери и мебель), «Взять готовый скан» загружает
//    уже сохранённый скан. Затем MRUK загружает комнату, RealityService A её читает, SpaceSnapshotBuilder A
//    делает снимок;
//  - RoomBinder: проект по скану ставится ровно по стенам комнаты (по плоскости пола из скана);
//  - RealHitHighlighter: в MR настоящий стол, шкаф и т. п., в который въехал проектный предмет, подсвечивается красным;
//  - режим: когда ModeService A переключает VR/MR, редактор прячет или показывает свои стены
//    (ProjectPreview.MixedReality).
// Проверку реальности (RealityCollisionChecker -> ExternalReality) подключает A своим RealityEditorHookup.
//
// Файл лежит без asmdef (сборка Assembly-CSharp), потому что скрипты A тоже без asmdef: только отсюда видны
// и они, и сборки B. В сцене без сервисов A (например, ProjectPreview в редакторе) мост просто ничего не делает.

using System;
using System.Threading.Tasks;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.SceneManagement;
using XRInterior.Alignment;
using XRInterior.Contracts;
using XRInterior.Reality;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Integration
{
    public sealed class RealScanSource : IScanSource
    {
        private const string ScenePermission = "com.oculus.permission.USE_SCENE";

        private readonly RealityService _reality;

        public RealScanSource(RealityService reality)
        {
            _reality = reality;
        }

        public bool Available
        {
            get { return _reality != null && _reality.isActiveAndEnabled && MRUK.Instance != null; }
        }

        public async void Capture(bool newScan, Action<SpaceSnapshot> done, Action<string> failed)
        {
            try
            {
                if (!Available) { failed("нет сервиса реальности или MRUK в сцене."); return; }

                // 1) Разрешение на данные пространства (без него шлем не отдаёт и не делает скан).
                if (!await EnsureScenePermission())
                {
                    failed("нет разрешения на данные пространства. Разрешите его: Настройки Quest → Приложения → Разрешения → Пространственные данные.");
                    return;
                }

                // 2) Новый скан: системная настройка пространства Quest. Приложение уходит в паузу, пока человек сканирует.
                if (newScan)
                {
                    Debug.Log("[B scan] RequestSpaceSetup: открываю настройку пространства");
                    bool finished = await OVRScene.RequestSpaceSetup();
                    Debug.Log("[B scan] RequestSpaceSetup: " + finished);
                    if (!finished)
                    {
                        failed("настройка пространства не завершена (её закрыли или отменили). Повторите и дойдите до «Готово».");
                        return;
                    }
                }

                // 3) Загрузить комнату из шлема. Без нового скана шлем сам предложит отсканировать, если скана нет.
                MRUK.LoadDeviceResult result = await MRUK.Instance.LoadSceneFromDevice(!newScan);
                Debug.Log("[B scan] LoadSceneFromDevice: " + result);
                if (result == MRUK.LoadDeviceResult.NoScenePermission)
                {
                    failed("нет разрешения на данные пространства.");
                    return;
                }
                if (result != MRUK.LoadDeviceResult.Success && result != MRUK.LoadDeviceResult.DiscoveryOngoing)
                {
                    failed("шлем не отдал скан комнаты (" + result + "). Нажмите «Сканировать комнату заново».");
                    return;
                }

                // RealityService A перечитывает комнату по событию MRUK; даём ему кадр-другой.
                await Task.Delay(300);
                if (!await WaitForPlanes(10f))
                {
                    failed("в скане нет стен и пола. Нажмите «Сканировать комнату заново» и отметьте стены.");
                    return;
                }

                SpaceSnapshot snapshot = SpaceSnapshotBuilder.Build(_reality);
                Debug.Log("[B scan] snapshot " + snapshot.Id + ": planes " + snapshot.Planes.Count + ", volumes " + snapshot.Volumes.Count
                          + ", boundary " + snapshot.FloorBoundary.Count);
                done(snapshot);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                failed(ex.Message);
            }
        }

        private async Task<bool> WaitForPlanes(float seconds)
        {
            float waited = 0f;
            while (_reality.GetPlanes().Count == 0 && waited < seconds)
            {
                await Task.Delay(100);
                waited += 0.1f;
            }
            return _reality.GetPlanes().Count > 0;
        }

        private static async Task<bool> EnsureScenePermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission)) return true;
            int state = 0;
            var callbacks = new UnityEngine.Android.PermissionCallbacks();
            callbacks.PermissionGranted += _ => state = 1;
            callbacks.PermissionDenied += _ => state = -1;
            UnityEngine.Android.Permission.RequestUserPermission(ScenePermission, callbacks);
            float waited = 0f;
            while (state == 0 && waited < 20f)
            {
                await Task.Delay(100);
                waited += 0.1f;
            }
            Debug.Log("[B scan] разрешение на данные пространства: " + (state == 1 ? "дано" : state < 0 ? "отказ" : "нет ответа"));
            return state == 1 || UnityEngine.Android.Permission.HasUserAuthorizedPermission(ScenePermission);
#else
            await Task.Yield();
            return true;
#endif
        }
    }

    public static class RealityBridge
    {
        private static ProjectPreview _preview;
        private static ModeService _mode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Hook();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Hook();
        }

        private static void Hook()
        {
            ProjectPreview preview = UnityEngine.Object.FindFirstObjectByType<ProjectPreview>(FindObjectsInactive.Include);
            if (preview == null) return;
            _preview = preview;

            RealityService reality = UnityEngine.Object.FindFirstObjectByType<RealityService>(FindObjectsInactive.Include);
            if (reality != null)
            {
                preview.ScanSource = new RealScanSource(reality);
                Debug.Log("[B scan] ScanSource = RealityService");

                // Привязка к стенам и подсветка настоящих предметов: один служебный объект на сцену (вне ProjectRoot,
                // потому что ProjectRoot A выключает, пока проект не привязан).
                RoomBinder existing = preview.RoomBinding as RoomBinder;
                if (existing == null)   // ещё не подключено (Unity-сравнение: уничтоженный объект тоже null)
                {
                    var host = new GameObject("B: привязка к комнате");
                    RoomBinder binder = host.AddComponent<RoomBinder>();
                    binder.Init(preview, reality);
                    preview.RoomBinding = binder;
                    host.AddComponent<RealHitHighlighter>().Init(preview, reality);
                }
            }

            ModeService mode = UnityEngine.Object.FindFirstObjectByType<ModeService>(FindObjectsInactive.Include);
            if (mode != null && mode != _mode)
            {
                if (_mode != null) _mode.ModeChanged -= OnModeChanged;
                _mode = mode;
                mode.ModeChanged += OnModeChanged;
                preview.ModeSwitch = mr => { if (mode != null) mode.SetMode(mr ? AppMode.MR : AppMode.VR); };   // кнопки VR и MR в строке редактора
                OnModeChanged(mode.CurrentMode);
            }
        }

        private static void OnModeChanged(AppMode mode)
        {
            if (_preview == null) return;
            _preview.MixedReality = mode == AppMode.MR;
            Debug.Log("[B] MixedReality = " + _preview.MixedReality + " (mode " + mode + ")");
        }
    }
}
