using UnityEditor;
using UnityEngine;
using XRInterior.UI;

namespace XRInterior.EditorTools
{
    public static class XRMenuSetup
    {
        [MenuItem("XR Interior/Add Project Menu to Scene")]
        static void AddMenu()
        {
            if (Object.FindFirstObjectByType<XRMenuManager>() != null)
            {
                EditorUtility.DisplayDialog("XR Interior", "XRMenuManager уже есть в сцене.", "OK");
                return;
            }
            var go = new GameObject("XR Project Menu");
            go.AddComponent<XRMenuManager>();
            Undo.RegisterCreatedObjectUndo(go, "Add XR Project Menu");
            Selection.activeObject = go;
        }
    }
}
