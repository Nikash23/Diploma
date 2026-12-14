using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// High / Medium / Low: авто по p95 времени кадра + ручная кнопка
public class QualityManager : MonoBehaviour
{
    public enum Level { Low = 0, Medium = 1, High = 2 }

    [Serializable]
    public class LevelSettings
    {
        public float renderScale = 1f;
        public int msaa = 4;
        public float shadowDistance = 20f;
        [Tooltip("Quest: 0 выкл, 1 низкое, 2 среднее, 3 высокое")]
        public int foveation = 1;
    }

    public LevelSettings high = new LevelSettings { renderScale = 1f, msaa = 4, shadowDistance = 20f, foveation = 1 };
    public LevelSettings medium = new LevelSettings { renderScale = 0.85f, msaa = 2, shadowDistance = 0f, foveation = 2 };
    public LevelSettings low = new LevelSettings { renderScale = 0.7f, msaa = 1, shadowDistance = 0f, foveation = 3 };

    [Header("Авто")]
    public bool auto = true;
    public float downAfterSeconds = 3f;   // p95 выше бюджета столько секунд → ниже
    public float upAfterSeconds = 10f;    // p95 ниже 80 % бюджета столько секунд → выше
    public float upThreshold = 0.8f;

    public Level Current { get; private set; } = Level.High;
    public static event Action<Level, string> LevelChanged;

    UniversalRenderPipelineAsset urp;
    float origScale, origShadow; int origMsaa;
    float overTime, underTime, tick;
    int manualIndex;   // 0 = Auto, 1 = High, 2 = Medium, 3 = Low
    InputAction cycle;

    void Start()
    {
        urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            origScale = urp.renderScale;
            origMsaa = urp.msaaSampleCount;
            origShadow = urp.shadowDistance;
        }
        else Debug.LogWarning("[Quality] URP-ассет не найден");

        cycle = new InputAction("QualityCycle", InputActionType.Button);
        cycle.AddBinding("<XRController>{RightHand}/secondaryButton"); // кнопка B
        cycle.AddBinding("<Keyboard>/f1");
        cycle.performed += _ => Cycle();
        cycle.Enable();

        Apply(Level.High, "start");
    }

    void Update()
    {
        var log = FrameTimeLogger.Instance;
        if (!auto || log == null) return;

        tick += Time.unscaledDeltaTime;
        if (tick < 0.5f) return;
        float dt = tick; tick = 0f;

        if (log.P95FrameMs > log.BudgetMs * 1.2f || log.MissedPct > 5f) { overTime += dt; underTime = 0f; }
        else if (log.P95FrameMs < log.BudgetMs * 1.05f && log.MissedPct < 1f) { underTime += dt; overTime = 0f; }
        else { overTime = 0f; underTime = 0f; }

        if (overTime >= downAfterSeconds && Current > Level.Low)
        { overTime = 0f; Apply(Current - 1, "auto: p95 > budget"); }
        else if (underTime >= upAfterSeconds && Current < Level.High)
        { underTime = 0f; Apply(Current + 1, "auto: back"); }
    }

    // Нажатие: Auto → High → Medium → Low → Auto
    void Cycle()
    {
        manualIndex = (manualIndex + 1) % 4;
        auto = manualIndex == 0;
        overTime = underTime = 0f;
        Level l = manualIndex == 2 ? Level.Medium : manualIndex == 3 ? Level.Low : Level.High;
        Apply(l, auto ? "manual: auto on" : "manual");
    }

    void Apply(Level level, string reason)
    {
        Current = level;
        var s = level == Level.High ? high : level == Level.Medium ? medium : low;

        if (urp != null)
        {
            urp.renderScale = s.renderScale;
            urp.msaaSampleCount = s.msaa;
            urp.shadowDistance = s.shadowDistance;
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        try { OVRManager.foveatedRenderingLevel = (OVRManager.FoveatedRenderingLevel)s.foveation; }
        catch (Exception e) { Debug.LogWarning("[Quality] foveation: " + e.Message); }
#endif
        FrameTimeLogger.QualityLabel = (auto ? "Auto-" : "") + level;
        Debug.Log("[Quality] " + FrameTimeLogger.QualityLabel + " (" + reason + ")");
        LevelChanged?.Invoke(level, reason);
    }

    // В редакторе изменения URP-ассета сохраняются, поэтому возвращаем как было
    void OnDestroy()
    {
        cycle?.Disable();
        if (urp != null)
        {
            urp.renderScale = origScale;
            urp.msaaSampleCount = origMsaa;
            urp.shadowDistance = origShadow;
        }
    }
}