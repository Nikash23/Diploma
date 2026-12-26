// Меню «Телефон»: настройка проекта одной кнопкой и сборка на телефон.
//  1. «Настроить проект» - включает ARCore для Android и учебную комнату (XR Simulation) для Play в редакторе,
//     ставит имя, значок сборки и создаёт сцену. Нажимается один раз, повторное нажатие безопасно.
//  2. «Собрать APK» и «Собрать и запустить на телефоне».

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;

namespace XrInterior.Mobile.Ar.EditorTools
{
    public static class PhoneSetup
    {
        private const string ScenePath = "Assets/Scenes/Phone.unity";
        private const string XrFolder = "Assets/XR";
        private const string XrAsset = XrFolder + "/XRGeneralSettingsPerBuildTarget.asset";
        private const string ArCoreLoader = "UnityEngine.XR.ARCore.ARCoreLoader";
        private const string SimulationLoader = "UnityEngine.XR.Simulation.SimulationLoader";
        private const string ApkPath = "Build/SIXSEVEN.apk";

        [MenuItem("Телефон/1. Настроить проект")]
        public static void Setup()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Телефон", "Сначала остановите Play.", "OK"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.sixseven.arviewer");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });

            var report = new List<string>();
            report.Add(Line(EnableLoader(BuildTargetGroup.Android, ArCoreLoader), "ARCore для телефона"));
            report.Add(Line(EnableLoader(BuildTargetGroup.Standalone, SimulationLoader), "учебная комната для Play в редакторе"));
            report.Add(Line(GraphicsSettings.defaultRenderPipeline != null, "графика URP"));
            CreateScene();
            report.Add(Line(File.Exists(ScenePath), "сцена приложения"));
            AssetDatabase.SaveAssets();

            string text = string.Join("\n", report);
            Debug.Log("[Телефон] настройка:\n" + text);
            EditorUtility.DisplayDialog("Телефон", text + "\n\nМожно нажимать Play.", "OK");
        }

        private static string Line(bool ok, string what) { return (ok ? "Готово: " : "НЕ ПОЛУЧИЛОСЬ: ") + what; }

        private static bool EnableLoader(BuildTargetGroup group, string loader)
        {
            XRGeneralSettingsPerBuildTarget all;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out all) || all == null)
            {
                all = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XrAsset);
                if (all == null)
                {
                    if (!AssetDatabase.IsValidFolder(XrFolder)) AssetDatabase.CreateFolder("Assets", "XR");
                    all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(all, XrAsset);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, all, true);
            }
            if (!all.HasSettingsForBuildTarget(group)) all.CreateDefaultSettingsForBuildTarget(group);
            if (!all.HasManagerSettingsForBuildTarget(group)) all.CreateDefaultManagerSettingsForBuildTarget(group);
            XRManagerSettings manager = all.ManagerSettingsForBuildTarget(group);
            all.SettingsForBuildTarget(group).InitManagerOnStart = true;
            bool ok = XRPackageMetadataStore.IsLoaderAssigned(loader, group)
                      || XRPackageMetadataStore.AssignLoader(manager, loader, group);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(all);
            return ok;
        }

        private static void CreateScene()
        {
            if (!File.Exists(ScenePath))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("Приложение для телефона").AddComponent<MobileApp>();
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            else EditorSceneManager.OpenScene(ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        [MenuItem("Телефон/2. Собрать и запустить на телефоне")]
        public static void BuildAndRun() { Build(BuildOptions.AutoRunPlayer); }

        [MenuItem("Телефон/3. Только собрать APK")]
        public static void BuildOnly() { Build(BuildOptions.ShowBuiltPlayer); }

        private static void Build(BuildOptions options)
        {
            if (!File.Exists(ScenePath) || !XRPackageMetadataStore.IsLoaderAssigned(ArCoreLoader, BuildTargetGroup.Android))
            {
                EditorUtility.DisplayDialog("Телефон", "Сначала нажмите «Телефон → 1. Настроить проект».", "OK");
                return;
            }
            Directory.CreateDirectory("Build");
            EditorUserBuildSettings.buildAppBundle = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = ApkPath, target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android, options = options
            });
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                EditorUtility.DisplayDialog("Телефон", "Сборка не получилась. Пришлите первую красную строку из Console.", "OK");
        }
    }
}
