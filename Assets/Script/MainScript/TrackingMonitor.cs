using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using XRInterior.Contracts;

// Потеря трекинга головы: сообщение + пауза. F2 = имитация
public class TrackingMonitor : MonoBehaviour
{
    public static TrackingState Current { get; private set; } = TrackingState.Unknown;
    public static event Action<TrackingState> TrackingChanged;
    // true, пока идёт загрузка скана / Space Setup: потерю трекинга не показываем
    public static bool Suppressed;

    public float lostAfterSeconds = 0.3f;
    public float recoverAfterSeconds = 1f;
    public float startupGrace = 3f;      // первые секунды не проверяем
    public bool pauseTime = true;

    InputAction simulate;
    bool simulated;
    float badTime, goodTime;
    GameObject panel;

    void Start()
    {
        simulate = new InputAction("SimTrackingLost", InputActionType.Button, "<Keyboard>/f2");
        simulate.performed += _ => { simulated = !simulated; Debug.Log("[Tracking] simulate " + simulated); };
        simulate.Enable();
        CreatePanel();
    }

    void Update()
    {
        if (Time.realtimeSinceStartup < startupGrace) return;

        bool ok = Suppressed || !Application.isFocused || (!simulated && IsHeadTracked());
        float dt = Time.unscaledDeltaTime;
        if (ok) { goodTime += dt; badTime = 0f; } else { badTime += dt; goodTime = 0f; }

        if (Current != TrackingState.Lost && badTime >= lostAfterSeconds) SetState(TrackingState.Lost);
        else if (Current != TrackingState.Good && goodTime >= recoverAfterSeconds) SetState(TrackingState.Good);
    }

    static bool IsHeadTracked()
    {
        // Input System (так видит и симулятор на ПК)
        var hmd = InputSystem.GetDevice<XRHMD>();
        if (hmd != null)
        {
            int st = hmd.trackingState.ReadValue();          // 1 = позиция, 2 = поворот
            return hmd.isTracked.isPressed && (st & 1) != 0;
        }
        // Запасной путь через UnityEngine.XR
        var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
        if (head.isValid && head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trackingState,
                out UnityEngine.XR.InputTrackingState ts))
            return (ts & UnityEngine.XR.InputTrackingState.Position) != 0;
        return false;
    }

    void SetState(TrackingState s)
    {
        Current = s;
        bool lost = s == TrackingState.Lost;
        if (panel != null) panel.SetActive(lost);
        if (pauseTime) Time.timeScale = lost ? 0f : 1f;
        FrameTimeLogger.Mark(lost ? "tracking LOST" : "tracking ok");
        Debug.Log("[Tracking] " + s);
        TrackingChanged?.Invoke(s);
    }

    void CreatePanel()
    {
        var cam = Camera.main;
        if (cam == null) return;
        panel = new GameObject("TrackingLostPanel");
        panel.transform.SetParent(cam.transform, false);
        panel.transform.localPosition = new Vector3(0f, 0f, 0.8f);
        var t = panel.AddComponent<TextMeshPro>();
        t.fontSize = 0.6f;
        t.alignment = TextAlignmentOptions.Center;
        t.rectTransform.sizeDelta = new Vector2(0.9f, 0.4f);
        t.color = new Color(1f, 0.3f, 0.3f);
        t.text = "TRACKING LOST\n<size=60%>Look around slowly, check lighting.\nPaused until tracking returns.</size>";
        panel.SetActive(false);
    }

    void OnDestroy()
    {
        simulate?.Disable();
        Time.timeScale = 1f;
    }
}