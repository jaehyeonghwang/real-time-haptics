using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Another road user. Its distance along the road follows the same kind of stop-and-go profile as the ego car with
    /// its own speed and phase; its position relative to the ego car wraps within a window, so traffic never runs out.
    /// </summary>
    public class TrafficAgent : MonoBehaviour
    {
        [Tooltip("Lateral position on the road (lane centre), metres.")]
        public float lane = 0f;
        [Tooltip("Position along the road relative to the ego car at t = 0, metres.")]
        public float startZ = 10f;
        public float maxSpeed = 9f;
        public float stopGoPeriodSec = 14f;
        public float phaseSec = 0f;
        [Tooltip("Window of the relative position, metres (wraps around).")]
        public Vector2 window = new Vector2(-40f, 110f);
        [Tooltip("Sideways weave (a motorbike filtering through traffic), metres and Hz.")]
        public float weaveAmplitude = 0f;
        public float weaveHz = 0.15f;
        [Tooltip("Lane changes of its own: lateral offset every cycle (0 = none).")]
        public float laneChangeOffset = 0f;
        public float laneChangeCycleSec = 30f;
        public float laneChangePhaseSec = 0f;

        void Update()
        {
            var ego = EgoDrive.Instance;
            float t = Time.timeSinceLevelLoad;
            float egoD = ego != null ? ego.EgoDistance(t) : 0f;
            float d = EgoDrive.Distance(t, maxSpeed, stopGoPeriodSec, phaseSec);
            float z = window.x + Mathf.Repeat(startZ + d - egoD - window.x, window.y - window.x);
            float x = lane + weaveAmplitude * Mathf.Sin(2f * Mathf.PI * weaveHz * t);
            if (laneChangeOffset != 0f)
            {
                float u = Mathf.Repeat(t + laneChangePhaseSec, laneChangeCycleSec) / laneChangeCycleSec;
                float s = Mathf.Clamp01((u - 0.3f) * 8f) - Mathf.Clamp01((u - 0.8f) * 8f);
                x += laneChangeOffset * s * s * (3f - 2f * s);
            }
            transform.localPosition = new Vector3(x, transform.localPosition.y, z);
        }
    }
}
