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
    /// Работает и для объектов, созданных кодом B позже: корни просматриваются раз в интервал,
    /// а также сразу по вызову ApplyNow() (его вызывает RealityEditorHookup после перерисовки редактора B).
    /// Материалы с отсутствующим в сборке шейдером (розовые) тоже заменяются.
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
        // Один материал перекрытия на пару «цвет + текстура» (у B у каждой стены свой экземпляр материала).
        private readonly Dictionary<string, Material> _byLook = new Dictionary<string, Material>();
        private readonly HashSet<string> _loggedSkipped = new HashSet<string>();
        private float _next;
        private int _scans;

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
            ApplyNow();
        }

        /// <summary>Сразу просмотреть корни и подменить материалы у новых объектов.</summary>
        public void ApplyNow()
        {
            if (occlusionTemplate == null || roots == null) return;

            // Удалённые объекты (редактор B пересоздаёт сцену) убираем из списка.
            if (++_scans % 20 == 0) _done.RemoveWhere(r => r == null);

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
            if (rend == null) return 0;
            if (!(rend is MeshRenderer) && !(rend is SkinnedMeshRenderer)) return 0;
            if (!_done.Add(rend)) return 0;

            Material[] mats = rend.sharedMaterials;
            int count = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !IsReplaceable(m)) continue;
                mats[i] = GetOcclusionMaterial(m);
                count++;
            }
            if (count > 0) rend.sharedMaterials = mats;
            return count;
        }

        // Меняем обычные непрозрачные материалы URP и встроенные, а также материалы без шейдера в сборке (розовые).
        private bool IsReplaceable(Material m)
        {
            Shader s = m.shader;
            if (s == occlusionTemplate.shader) return false;

            string n = s != null ? s.name : "";
            bool broken = s == null || !s.isSupported || n.Contains("InternalErrorShader") || n.Contains("FallbackError");
            if (broken) return true;

            if (m.renderQueue >= 3000) return false; // прозрачные (стекло и т.п.) не трогаем
            bool known = n.StartsWith("Universal Render Pipeline/Lit")
                || n.StartsWith("Universal Render Pipeline/Simple Lit")
                || n.StartsWith("Universal Render Pipeline/Unlit")
                || n == "Standard";
            if (!known && _loggedSkipped.Add(n))
                Debug.Log($"[Occlusion] not replaced: shader '{n}' (material {m.name})");
            return known;
        }

        private Material GetOcclusionMaterial(Material src)
        {
            Color c = ReadColor(src);
            Texture tex = null;
            if (src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
            else if (src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");

            Color32 c32 = c;
            string key = $"{c32.r},{c32.g},{c32.b}|{(tex != null ? tex.GetHashCode() : 0)}";
            if (_byLook.TryGetValue(key, out Material cached) && cached != null) return cached;

            var m = new Material(occlusionTemplate) { name = src.name + " (Occlusion)" };
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (tex != null)
            {
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            }
            _byLook[key] = m;
            return m;
        }

        // Цвет исходного материала. У материала с потерянным шейдером свойств нет,
        // но значение, записанное через material.color, хранится под именем _Color.
        private static Color ReadColor(Material src)
        {
            Color c;
            if (src.HasProperty("_BaseColor")) c = src.GetColor("_BaseColor");
            else if (src.HasProperty("_Color")) c = src.GetColor("_Color");
            else
            {
                c = src.GetColor("_Color");
                if (c.r == 0f && c.g == 0f && c.b == 0f && c.a == 0f) c = src.GetColor("_BaseColor");
                if (c.r == 0f && c.g == 0f && c.b == 0f && c.a == 0f) c = new Color(0.85f, 0.85f, 0.85f);
            }
            c.a = 1f;
            return c;
        }
    }
}