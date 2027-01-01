// Картинки мебели для каталога: модель фотографируется отдельной камерой далеко под сценой, один раз за запуск.
// Готовых картинок не нужно: поменяли модель - поменялась и картинка. Если снимок не получился, в каталоге будет иконка.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace XrInterior.ProjectData.UnityIntegration
{
    public static class ItemPictures
    {
        private const int Size = 256;
        private static readonly Vector3 Studio = new Vector3(0f, -500f, 0f);
        private static readonly Dictionary<string, Texture2D> Ready = new Dictionary<string, Texture2D>();

        /// <summary>Картинка предмета или null. mayDraw: можно ли сейчас снимать (за один раз - не больше одного предмета).</summary>
        public static Texture2D Get(CatalogItem item, ref bool mayDraw)
        {
            if (item == null || string.IsNullOrEmpty(item.PrefabKey)) return null;
            Texture2D picture;
            if (Ready.TryGetValue(item.Id, out picture) || !mayDraw) return picture;

            GameObject prefab = ContentLibrary.GetPrefab(item.PrefabKey);
            if (prefab != null || ItemLook.Has(item.Id))
            {
                mayDraw = false;
                // Снимаем всегда при дневном свете: в проекте сейчас может быть ночь.
                try { using (new ProjectPreview.PlainLight()) picture = Shoot(prefab, item); }
                catch (Exception ex) { Debug.LogWarning("Картинка для «" + item.Name + "» не снята: " + ex.Message); }
            }
            Ready[item.Id] = picture;   // запоминаем и неудачу, чтобы не пробовать снова
            return picture;
        }

        private static Texture2D Shoot(GameObject prefab, CatalogItem item)
        {
            var root = new GameObject("Съёмка для каталога");
            RenderTexture target = null;
            RenderTexture before = RenderTexture.active;
            try
            {
                root.transform.position = Studio;
                GameObject model = prefab != null ? ContentLibrary.Spawn(prefab, root.transform, item.Id) : ItemLook.Draw(root.transform, item, Vector3.one, null);
                foreach (Collider c in model.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(c);

                Renderer[] parts = model.GetComponentsInChildren<Renderer>();
                if (parts.Length == 0) return null;
                Bounds bounds = parts[0].bounds;
                foreach (Renderer r in parts) bounds.Encapsulate(r.bounds);

                var lamp = new GameObject("Свет").AddComponent<Light>();
                lamp.transform.SetParent(root.transform, false);
                lamp.transform.rotation = Quaternion.Euler(40f, 200f, 0f);
                lamp.type = LightType.Directional;
                lamp.intensity = 0.9f;
                lamp.shadows = LightShadows.None;

                var camera = new GameObject("Камера").AddComponent<Camera>();
                camera.enabled = false;   // снимает только по команде ниже, в шлем не выводится
                camera.transform.SetParent(root.transform, false);
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = UiTheme.PlanBack;
                camera.fieldOfView = 25f;
                float distance = Mathf.Max(0.1f, bounds.extents.magnitude) / Mathf.Sin(12.5f * Mathf.Deg2Rad);
                Vector3 side = new Vector3(0.7f, 0.55f, 1f).normalized;   // спереди, чуть сбоку и сверху
                camera.transform.position = bounds.center + side * distance;
                camera.transform.rotation = Quaternion.LookRotation(-side, Vector3.up);
                camera.nearClipPlane = Mathf.Max(0.02f, distance * 0.2f);
                camera.farClipPlane = distance * 2f;

                target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
                camera.targetTexture = target;
                camera.Render();
                camera.targetTexture = null;

                RenderTexture.active = target;
                var picture = new Texture2D(Size, Size, TextureFormat.RGBA32, true);
                picture.name = "Каталог: " + item.Id;
                picture.hideFlags = HideFlags.HideAndDontSave;
                picture.wrapMode = TextureWrapMode.Clamp;
                picture.ReadPixels(new Rect(0f, 0f, Size, Size), 0, 0);

                Color32[] pixels = picture.GetPixels32();
                bool empty = true;
                Color32 first = pixels[0];
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (empty && (pixels[i].r != first.r || pixels[i].g != first.g || pixels[i].b != first.b)) empty = false;
                    pixels[i].a = 255;
                }
                if (empty)   // модель не нарисовалась
                {
                    UnityEngine.Object.DestroyImmediate(picture);
                    return null;
                }
                picture.SetPixels32(pixels);
                picture.Apply(true, true);
                return picture;
            }
            finally
            {
                RenderTexture.active = before;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(root);   // сразу, чтобы модель и свет не попали в кадр
            }
        }
    }
}
