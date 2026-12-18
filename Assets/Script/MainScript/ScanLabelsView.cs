using System.Collections;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using XRInterior.Contracts;

namespace XRInterior.Reality
{
    /// <summary>
    /// Отладка без компьютера: над каждым предметом из скана (объёмы RealityService) висит надпись
    /// «пометка размер», например «STORAGE 0.50x0.54 h0.70». Владелец: разработчик A.
    /// Нужна, чтобы в шлеме узнать, с какой пометкой Quest записал колонну (для MrArchitectureView → Structure Labels).
    /// Надписи всегда повёрнуты к голове. Перед показом компонент выключить.
    /// </summary>
    public class ScanLabelsView : MonoBehaviour
    {
        [SerializeField] private RealityService reality;
        [SerializeField] private Color color = new Color(1f, 0.9f, 0.2f, 1f);
        [Tooltip("Высота букв, м")]
        [SerializeField] private float charSize = 0.025f;
        [Tooltip("Насколько выше верха предмета, м")]
        [SerializeField] private float lift = 0.15f;

        private readonly List<Transform> _labels = new List<Transform>();
        private Transform _root;
        private Font _font;
        private bool _subscribed;

        private void Start()
        {
            if (reality == null) reality = FindFirstObjectByType<RealityService>();
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (MRUK.Instance != null)
            {
                // После RealityService (он подписан раньше), поэтому объёмы уже прочитаны.
                MRUK.Instance.RegisterSceneLoadedCallback(OnSceneLoaded);
                _subscribed = true;
            }
        }

        private void OnDestroy()
        {
            if (_subscribed && MRUK.Instance != null) MRUK.Instance.SceneLoadedEvent.RemoveListener(OnSceneLoaded);
        }

        private void OnDisable()
        {
            if (_root != null) _root.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (_root != null) _root.gameObject.SetActive(true);
        }

        // RealityService читает скан в том же событии: подождать, пока он закончит.
        private void OnSceneLoaded()
        {
            if (isActiveAndEnabled) StartCoroutine(RebuildLater());
        }

        private IEnumerator RebuildLater()
        {
            yield return new WaitForSeconds(0.5f);
            Rebuild();
        }

        private void Rebuild()
        {
            if (reality == null) return;
            if (_root != null) Destroy(_root.gameObject);
            _labels.Clear();
            _root = new GameObject("ScanLabels").transform;

            IReadOnlyList<RealVolume> volumes = reality.GetVolumes();
            foreach (RealVolume v in volumes)
            {
                float top = v.Center.y + HalfHeight(v);
                var go = new GameObject("label " + v.Id);
                go.transform.SetParent(_root, false);
                go.transform.position = new Vector3(v.Center.x, top + lift, v.Center.z);

                TextMesh t = go.AddComponent<TextMesh>();
                t.text = $"{v.Label}\n{Mathf.Abs(v.Size.x):F2}x{Mathf.Abs(v.Size.y):F2} h{Height(v):F2}";
                t.font = _font;
                t.fontSize = 64;
                t.characterSize = charSize;
                t.anchor = TextAnchor.LowerCenter;
                t.alignment = TextAlignment.Center;
                t.color = color;
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (_font != null) mr.sharedMaterial = _font.material;
                _labels.Add(go.transform);
            }
            Debug.Log($"[ScanLabels] {volumes.Count} labels");
        }

        // У объёмов MRUK высота — третья компонента размера (z), у колонн из граней (RealityService) — вторая (y).
        private static float Height(RealVolume v)
        {
            return v.Label == "COLUMN" || v.Label == "INNER_WALL" ? Mathf.Abs(v.Size.y) : Mathf.Abs(v.Size.z);
        }

        private static float HalfHeight(RealVolume v) => Height(v) * 0.5f;

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            foreach (Transform l in _labels)
            {
                if (l == null) continue;
                Vector3 d = l.position - eye;
                d.y = 0f;
                if (d.sqrMagnitude > 1e-4f) l.rotation = Quaternion.LookRotation(d, Vector3.up);
            }
        }
    }
}