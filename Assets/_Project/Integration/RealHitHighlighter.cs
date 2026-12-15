// MR: настоящий предмет комнаты (стол, шкаф, диван из скана шлема), в который въехал проектный предмет,
// подсвечивается полупрозрачным красным. Создаёт RealityBridge.
//
// Проверка идёт по тому, что видно сейчас: формам предметов в сцене редактора (они едут вместе с предметом,
// пока его несут в руке) и объёмам скана RealityService A. Поэтому подсветка появляется сразу, ещё до того,
// как предмет отпустили. Сам запрет или вопрос «Оставить здесь / Вернуть» - у редактора (FR-207).

using System.Collections.Generic;
using UnityEngine;
using XRInterior.Contracts;
using XRInterior.Reality;
using XrInterior.ProjectData.UnityIntegration;

namespace XrInterior.Integration
{
    public sealed class RealHitHighlighter : MonoBehaviour
    {
        private const float CheckInterval = 0.1f;
        private const float Tolerance = 0.02f;   // касание до 2 см пересечением не считается (как у A)
        private const float MinVolumeSize = 0.05f;
        private static readonly string[] IgnoredLabels = { "WALL_ART", "GLOBAL_MESH", "INVISIBLE_WALL_FACE" };

        private ProjectPreview _preview;
        private RealityService _reality;
        private readonly List<GameObject> _boxes = new List<GameObject>();
        private readonly List<Transform> _bodies = new List<Transform>();
        private Material _material;
        private float _next;

        public void Init(ProjectPreview preview, RealityService reality)
        {
            _preview = preview;
            _reality = reality;
        }

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + CheckInterval;

            int shown = 0;
            if (_preview != null && _preview.MixedReality && _reality != null
                && _reality.GetTrackingState() == TrackingState.Good && _preview.ViewRoot != null)
            {
                CollectBodies();
                IReadOnlyList<RealVolume> volumes = _reality.GetVolumes();
                for (int i = 0; i < volumes.Count; i++)
                {
                    RealVolume v = volumes[i];
                    if (Ignored(v)) continue;
                    if (!HitByProject(v)) continue;
                    Show(shown++, v);
                }
            }
            for (int i = shown; i < _boxes.Count; i++)
                if (_boxes[i].activeSelf) _boxes[i].SetActive(false);
        }

        // Формы проектных предметов («Форма» с коллайдером; у невидимой в MR мебели из скана коллайдера нет).
        private void CollectBodies()
        {
            _bodies.Clear();
            Transform root = _preview.ViewRoot;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform obj = root.GetChild(i);
                if (!obj.gameObject.activeInHierarchy || !obj.name.StartsWith("Объект")) continue;
                Transform body = obj.Find("Форма");
                if (body != null && body.GetComponent<Collider>() != null) _bodies.Add(body);
            }
        }

        private bool HitByProject(RealVolume v)
        {
            Vector3 vHalf = Shrink(v.Size * 0.5f);
            foreach (Transform body in _bodies)
            {
                Vector3 half = Shrink(Abs(body.lossyScale) * 0.5f);
                if (ZoneMath.BoxesIntersect(body.position, body.rotation, half, v.Center, v.Rotation, vHalf)) return true;
            }
            return false;
        }

        private void Show(int index, RealVolume v)
        {
            while (_boxes.Count <= index)
            {
                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "B: настоящий предмет задет";
                Destroy(box.GetComponent<Collider>());   // луч проходит сквозь
                box.transform.SetParent(transform, false);
                Renderer r = box.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = HighlightMaterial();
                _boxes.Add(box);
            }
            GameObject b = _boxes[index];
            b.transform.SetPositionAndRotation(v.Center, v.Rotation);
            b.transform.localScale = Abs(v.Size) + new Vector3(0.03f, 0.03f, 0.03f);
            if (!b.activeSelf) b.SetActive(true);
        }

        // Прозрачный красный на встроенном Sprites/Default: он есть в любой сборке (прозрачный URP Lit в сборке
        // для Quest может стать сплошным).
        private Material HighlightMaterial()
        {
            if (_material != null) return _material;
            var color = new Color(0.95f, 0.15f, 0.15f, 0.35f);
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            _material = new Material(shader) { name = "Подсветка настоящего предмета", color = color };
            _material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return _material;
        }

        private static bool Ignored(RealVolume v)
        {
            if (v.Size.x < MinVolumeSize || v.Size.y < MinVolumeSize || v.Size.z < MinVolumeSize) return true;
            if (string.IsNullOrEmpty(v.Label)) return false;
            foreach (string label in IgnoredLabels)
                if (v.Label.Contains(label)) return true;
            return false;
        }

        private static Vector3 Shrink(Vector3 half)
        {
            return new Vector3(Mathf.Max(0f, half.x - Tolerance), Mathf.Max(0f, half.y - Tolerance), Mathf.Max(0f, half.z - Tolerance));
        }

        private static Vector3 Abs(Vector3 v)
        {
            return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        }
    }
}
