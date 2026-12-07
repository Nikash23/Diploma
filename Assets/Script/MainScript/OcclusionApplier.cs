using System.Collections.Generic;
using Meta.XR.EnvironmentDepth;
using UnityEngine;
using XRInterior.Contracts;

namespace XRInterior.Reality
{
    /// <summary>
    /// Перекрытие виртуального реальной геометрией (A-07, FR-208). Владелец: разработчик A.
    /// Находит объекты внутри заданных корней (ProjectRoot и др.) и подменяет их материалы
    /// на материал с шейдером EnvironmentDepth (цвет и текстура переносятся).
    /// Работает и для объектов, созданных кодом B позже: корни просматриваются раз в интервал.
    /// В VR глубина выключается (реальные предметы не должны закрывать виртуальную комнату).
    /// </summary>
    public class OcclusionApplier : MonoBehaviour
    {
        [Header("Материал-образец с шейдером EnvironmentDepth/OcclusionLit (или Unlit)")]
        [SerializeField] private Material occlusionTemplate;

        [Header("Что обрабатывать")]
        [Tooltip("Корни, внутри которых подменяются материалы (ProjectRoot и т.д.).")]
        [SerializeField] private Transform[] roots;
        [Tooltip("Как часто просматривать корни на новые объекты, с.")]
        [SerializeField] private float scanInterval = 1f;

        [Header("Режимы")]
        [SerializeField] private EnvironmentDepthManager depthManager;
        [SerializeField] private ModeService modeService;
        [Tooltip("Включать глубину только в MR.")]
        [SerializeField] private bool depthOnlyInMr = true;

        private readonly HashSet<Renderer> _done = new HashSet<Renderer>();
        private readonly Dictionary<Material, Material> _map = new Dictionary<Material, Material>();
        private float _next;

        private void Awake()
        {
            if (modeService == null) modeService = FindFirstObjectByType<ModeService>();
            if (depthManager == null) depthManager = FindFirstObjectByType<EnvironmentDepthManager>();
        }

        private void OnEnable()
        {
            if (modeService != null) modeService.ModeChanged += OnModeChanged;
        }

        private void OnDisable()
        {
            if (modeService != null) modeService.ModeChanged -= OnModeChanged;
        }

        private void Start()
        {
            if (modeService != null) OnModeChanged(modeService.CurrentMode);
        }

        private void OnModeChanged(AppMode mode)
        {
            if (!depthOnlyInMr || depthManager == null) return;
            depthManager.enabled = mode == AppMode.MR;
            Debug.Log($"[Occlusion] depth {(depthManager.enabled ? "on" : "off")} (mode {mode})");
        }

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + scanInterval;
            if (occlusionTemplate == null || roots == null) return;

            int changed = 0;
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null) continue;
                Renderer[] renderers = roots[i].GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                    changed += Process(renderers[r]);
            }
            if (changed > 0) Debug.Log($"[Occlusion] materials replaced: {changed}");
        }

        private int Process(Renderer rend)
        {
            if (!(rend is MeshRenderer) && !(rend is SkinnedMeshRenderer)) return 0;
            if (!_done.Add(rend)) return 0;

            Material[] mats = rend.sharedMaterials;
            int count = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !IsReplaceable(m)) continue;
                if (!_map.TryGetValue(m, out Material occ))
                {
                    occ = MakeOcclusionMaterial(m);
                    _map[m] = occ;
                }
                mats[i] = occ;
                count++;
            }
            if (count > 0) rend.sharedMaterials = mats;
            return count;
        }

        // Меняем только обычные непрозрачные материалы URP и встроенные.
        private bool IsReplaceable(Material m)
        {
            if (m.shader == occlusionTemplate.shader) return false;
            if (m.renderQueue >= 3000) return false; // прозрачные (стекло и т.п.) не трогаем
            string n = m.shader.name;
            return n.StartsWith("Universal Render Pipeline/Lit")
                || n.StartsWith("Universal Render Pipeline/Simple Lit")
                || n.StartsWith("Universal Render Pipeline/Unlit")
                || n == "Standard";
        }

        private Material MakeOcclusionMaterial(Material src)
        {
            var m = new Material(occlusionTemplate) { name = src.name + " (Occlusion)" };

            Color c = Color.white;
            if (src.HasProperty("_BaseColor")) c = src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) c = src.GetColor("_Color");
            c.a = 1f;
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);

            Texture tex = null;
            if (src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
            else if (src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
            if (tex != null)
            {
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            }
            return m;
        }
    }
}