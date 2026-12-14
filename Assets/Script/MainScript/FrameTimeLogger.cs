using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;

// Время кадра на экране + запись в CSV (Quest и ПК)
public class FrameTimeLogger : MonoBehaviour
{
    public static FrameTimeLogger Instance { get; private set; }
    public static string QualityLabel = "High";   // заполняет QualityManager
    static string currentStep = "start";

    [Header("Бюджет кадра")]
    public float questHz = 72f;
    public float pcHz = 60f;

    [Header("Счётчик на экране")]
    public bool showOverlay = true;
    public Vector3 overlayOffset = new Vector3(0f, -0.18f, 0.7f);

    public float BudgetMs { get; private set; }
    public float AvgFrameMs { get; private set; }
    public float P95FrameMs { get; private set; }
    public float P95WorkMs { get; private set; }  // max(CPU, GPU), для уровней качества

    readonly Queue<float> frameWin = new Queue<float>();
    readonly Queue<float> workWin = new Queue<float>();
    readonly List<float> tmp = new List<float>();
    readonly FrameTiming[] timings = new FrameTiming[1];
    StreamWriter writer;
    TextMeshPro overlay;
    float statTimer, flushTimer, startTime;
    long frame;

    public static void Mark(string step)
    {
        currentStep = step.Replace(',', ' ');
        Debug.Log("[Perf] step " + currentStep);
    }

    void Awake()
    {
        Instance = this;
        float hz = Application.platform == RuntimePlatform.Android ? questHz : pcHz;
        BudgetMs = 1000f / hz;

        string file = "perf_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv";
        string path = Path.Combine(Application.persistentDataPath, file);
        writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine("time_s,frame,frame_ms,cpu_ms,gpu_ms,budget_ms,quality,step,battery");
        Debug.Log("[Perf] CSV: " + path);
        startTime = Time.realtimeSinceStartup;
    }

    void Start()
    {
        if (showOverlay) CreateOverlay();
    }

    void Update()
    {
        float ms = Time.unscaledDeltaTime * 1000f;
        frame++;

        float cpu = 0f, gpu = 0f;
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
        {
            cpu = (float)timings[0].cpuFrameTime;
            gpu = (float)timings[0].gpuFrameTime;
        }
        float work = (cpu > 0f || gpu > 0f) ? Mathf.Max(cpu, gpu) : ms;

        Push(frameWin, ms);
        Push(workWin, work);

        statTimer += Time.unscaledDeltaTime;
        if (statTimer >= 0.5f)
        {
            statTimer = 0f;
            AvgFrameMs = Average(frameWin);
            P95FrameMs = P95(frameWin);
            P95WorkMs = P95(workWin);
            UpdateOverlay(cpu, gpu);
        }

        writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "{0:F3},{1},{2:F2},{3:F2},{4:F2},{5:F2},{6},{7},{8:F2}",
            Time.realtimeSinceStartup - startTime, frame, ms, cpu, gpu,
            BudgetMs, QualityLabel, currentStep, SystemInfo.batteryLevel));

        flushTimer += Time.unscaledDeltaTime;
        if (flushTimer >= 1f) { flushTimer = 0f; writer.Flush(); }
    }

    static void Push(Queue<float> q, float v)
    {
        q.Enqueue(v);
        while (q.Count > 120) q.Dequeue();   // последние ~1,5 с
    }

    static float Average(Queue<float> q)
    {
        float s = 0f;
        foreach (var v in q) s += v;
        return q.Count > 0 ? s / q.Count : 0f;
    }

    float P95(Queue<float> q)
    {
        if (q.Count == 0) return 0f;
        tmp.Clear();
        tmp.AddRange(q);
        tmp.Sort();
        return tmp[Mathf.FloorToInt(0.95f * (tmp.Count - 1))];
    }

    void CreateOverlay()
    {
        var cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[Perf] нет Main Camera"); return; }
        var go = new GameObject("PerfOverlay");
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = overlayOffset;
        overlay = go.AddComponent<TextMeshPro>();
        overlay.fontSize = 0.3f;
        overlay.alignment = TextAlignmentOptions.Center;
        overlay.rectTransform.sizeDelta = new Vector2(0.6f, 0.2f);
    }

    void UpdateOverlay(float cpu, float gpu)
    {
        if (overlay == null) return;
        overlay.color = P95WorkMs > BudgetMs ? Color.red : Color.green;
        overlay.text = string.Format(CultureInfo.InvariantCulture,
            "Frame {0:F1} ms  p95 {1:F1} / {2:F1}\nCPU {3:F1}  GPU {4:F1}  Q: {5}\n{6}",
            AvgFrameMs, P95WorkMs, BudgetMs, cpu, gpu, QualityLabel, currentStep);
    }

    void OnApplicationPause(bool paused) { if (paused) writer?.Flush(); }

    void OnDestroy()
    {
        writer?.Flush();
        writer?.Close();
        writer = null;
    }
}