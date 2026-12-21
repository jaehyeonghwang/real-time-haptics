using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// First-person driving without moving the XR rig: the user's car stays at the origin and the world moves past it.
    /// The ego motion is a pure function of the scene time: stop-and-go speed (cosine between 0 and maxSpeed, as in
    /// congested traffic) and a lane change to the right and back every cycle. <see cref="Scenery"/> (periodic road,
    /// buildings, lamps) is shifted by the travelled distance modulo its period, <see cref="Traffic"/> (other cars,
    /// bikes, pedestrians: <see cref="TrafficAgent"/>) only laterally; the agents place themselves relative to the ego car.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public class EgoDrive : MonoBehaviour
    {
        public static EgoDrive Instance { get; private set; }

        [Header("Speed (stop and go)")]
        public float maxSpeed = 9f;
        public float stopGoPeriodSec = 14f;

        [Header("Lane change")]
        public float laneWidth = 3.5f;
        public float laneCycleSec = 40f;
        [Tooltip("Start of the change to the right and of the change back, seconds into the cycle.")]
        public Vector2 laneChangeAt = new Vector2(9f, 29f);
        public float laneChangeSec = 4f;

        [Header("World")]
        public Transform scenery;
        [Tooltip("Period of the scenery along the road, metres (everything in it repeats with this period).")]
        public float sceneryPeriod = 20f;
        public Transform traffic;
        [Tooltip("Steering wheel: turns with the lane change.")]
        public Transform steeringWheel;
        public Vector3 steeringAxis = Vector3.forward;
        public float steeringGain = 9f;

        Quaternion _wheel0;

        void OnEnable() => Instance = this;
        void OnDisable() { if (Instance == this) Instance = null; }

        void Awake()
        {
            if (steeringWheel != null) _wheel0 = steeringWheel.localRotation;
        }

        /// <summary>Distance a car with this speed profile has travelled at time t (closed form of the cosine speed).</summary>
        public static float Distance(float t, float vmax, float period, float phaseSec = 0f)
        {
            float x = t + phaseSec;
            float w = 2f * Mathf.PI / Mathf.Max(1e-3f, period);
            float d = vmax * (x * 0.5f - Mathf.Sin(w * x) / (2f * w));
            float d0 = vmax * (phaseSec * 0.5f - Mathf.Sin(w * phaseSec) / (2f * w));
            return d - d0;
        }

        public float EgoDistance(float t) => Distance(t, maxSpeed, stopGoPeriodSec);
        public float EgoSpeed(float t) => maxSpeed * 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * t / Mathf.Max(1e-3f, stopGoPeriodSec)));

        public float Lateral(float t)
        {
            float u = Mathf.Repeat(t, laneCycleSec);
            float a = Smooth((u - laneChangeAt.x) / laneChangeSec);
            float b = Smooth((u - laneChangeAt.y) / laneChangeSec);
            return laneWidth * (a - b);
        }

        static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * x * (x * (x * 6f - 15f) + 10f);
        }

        /// <summary>Heading of the ego car, degrees (from the lateral speed over the forward speed).</summary>
        public float Yaw(float t)
        {
            const float h = 0.05f;
            float lat = (Lateral(t + h) - Lateral(t - h)) / (2f * h);
            return Mathf.Atan2(lat, Mathf.Max(1.5f, EgoSpeed(t))) * Mathf.Rad2Deg;
        }

        void Update()
        {
            float t = Time.timeSinceLevelLoad;
            float yaw = Yaw(t);
            Quaternion inv = Quaternion.Euler(0f, -yaw, 0f);
            Vector3 lateral = new Vector3(-Lateral(t), 0f, 0f);
            if (scenery != null)
            {
                float z = -Mathf.Repeat(EgoDistance(t), Mathf.Max(1f, sceneryPeriod));
                scenery.SetPositionAndRotation(inv * (lateral + new Vector3(0f, 0f, z)), inv);
            }
            if (traffic != null) traffic.SetPositionAndRotation(inv * lateral, inv);
            if (steeringWheel != null)
                steeringWheel.localRotation = _wheel0 * Quaternion.AngleAxis(Mathf.Clamp(yaw * steeringGain, -120f, 120f), steeringAxis);
        }
    }
}
