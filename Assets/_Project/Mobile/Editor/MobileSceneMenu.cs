// Меню XR Interior -> Телефон: создаёт и открывает сцену приложения для телефона.

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace XrInterior.Mobile.EditorTools
{
    public static class MobileSceneMenu
    {
        private const string ScenePath = "Assets/_Project/Mobile/MobileViewer.unity";

        // В проекте Phone этой папки нет: там своя сцена и своё меню.
        [MenuItem("XR Interior/Телефон/Открыть сцену приложения", true)]
        public static bool CanOpenScene() { return Directory.Exists("Assets/_Project/Mobile"); }

        [MenuItem("XR Interior/Телефон/Открыть сцену приложения")]
        public static void OpenScene()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Телефон", "Сначала остановите Play.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                return;
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Приложение для телефона").AddComponent<MobileApp>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("Сцена приложения для телефона создана: " + ScenePath);
        }
    }
}
