using UnityEngine;
using XRInterior.Contracts;
using XRInterior.Transfer;

// Пишет в CSV этапы переноса и смену режима
public class PerfStepMarks : MonoBehaviour
{
    public TransferService transfer;
    public ModeService mode;
    string lastStage = "";

    void OnEnable()
    {
        if (transfer != null) transfer.ProgressChanged += OnProgress;
        if (mode != null) mode.ModeChanged += OnMode;
    }

    void OnDisable()
    {
        if (transfer != null) transfer.ProgressChanged -= OnProgress;
        if (mode != null) mode.ModeChanged -= OnMode;
    }

    void OnProgress(TransferProgress p)
    {
        string s = p.Stage.ToString();
        TrackingMonitor.Suppressed = s == "LoadingScan";
        if (s == lastStage) return;   // обратный отсчёт шлёт много событий
        lastStage = s;
        FrameTimeLogger.Mark("transfer " + s);
    }

    void OnMode(AppMode m) => FrameTimeLogger.Mark("mode " + m);
}