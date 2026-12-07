using Meta.XR.EnvironmentDepth;
using UnityEngine;

namespace XRInterior.Reality
{
    /// <summary>A-07: раз в 3 секунды пишет в лог, доступна ли глубина.</summary>
    public class DepthCheck : MonoBehaviour
    {
        [SerializeField] private EnvironmentDepthManager depth;
        private float nextLog;

        private void Update()
        {
            if (Time.time < nextLog) return;
            nextLog = Time.time + 3f;

            if (depth == null)
            {
                Debug.LogWarning("[Depth] manager is not assigned");
                return;
            }
            Debug.Log($"[Depth] enabled={depth.enabled}, available={depth.IsDepthAvailable}");
        }
    }
}
