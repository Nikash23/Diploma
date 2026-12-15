// Связка редактора B с сервисами A в шлеме: настоящий скан комнаты и режим VR/MR.
// Подключается сам при загрузке любой сцены, где есть ProjectPreview, ничего в сцену добавлять не нужно.
//
//  - ScanSource: «Сканировать комнату» и «Новый проект -> По скану» берут настоящий скан через RealityService A
//    (MRUK; при необходимости шлем просит пройти настройку пространства) и SpaceSnapshotBuilder A;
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
using XRInterior.Contracts;
using XRInterior.Reality;
using XrInterior.ProjectData;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Integration
{
    public sealed class RealScanSource : IScanSource
    {
        private readonly RealityService _reality;

        public RealScanSource(RealityService reality)
        {
            _reality = reality;
        }

        public bool Available
        {
            get { return _reality != null && _reality.isActiveAndEnabled && MRUK.Instance != null; }
        }

        public async void Capture(Action<SpaceSnapshot> done, Action<string> failed)
        {
            try
            {
                if (!Available) { failed("нет сервиса реальности или MRUK в сцене."); return; }

                // 1) Скан может уже загружаться (Load Scene On Startup) - ждём. 2) Иначе просим шлем загрузить комнату.
                if (!await WaitForPlanes(5f))
                {
                    MRUK.LoadDeviceResult result = await MRUK.Instance.LoadSceneFromDevice();
                    Debug.Log("[B scan] LoadSceneFromDevice: " + result);
                    if (result != MRUK.LoadDeviceResult.Success && result != MRUK.LoadDeviceResult.DiscoveryOngoing)
                    {
                        failed("шлем не отдал скан комнаты (" + result + "). Пройдите настройку пространства (Space Setup) и повторите.");
                        return;
                    }
                    if (!await WaitForPlanes(10f))
                    {
                        failed("в скане нет стен и пола. Пройдите настройку пространства (Space Setup) и повторите.");
                        return;
                    }
                }

                SpaceSnapshot snapshot = SpaceSnapshotBuilder.Build(_reality);
                Debug.Log("[B scan] snapshot " + snapshot.Id + ": planes " + snapshot.Planes.Count + ", boundary " + snapshot.FloorBoundary.Count);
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
            }

            ModeService mode = UnityEngine.Object.FindFirstObjectByType<ModeService>(FindObjectsInactive.Include);
            if (mode != null && mode != _mode)
            {
                if (_mode != null) _mode.ModeChanged -= OnModeChanged;
                _mode = mode;
                mode.ModeChanged += OnModeChanged;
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
