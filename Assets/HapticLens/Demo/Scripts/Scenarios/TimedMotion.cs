using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Scenario motion that is a pure function of the scene time (Time.timeSinceLevelLoad): every run of a scenario
    /// shows the same motion at the same moment, so the region conditions can be compared on identical input.
    /// <list type="bullet">
    /// <item>Sine: position / rotation oscillation (swinging pans, wipers, an excavator boom).</item>
    /// <item>Spin: constant rotation about an axis (turntable, mixer, crane jib, beacon).</item>
    /// <item>Rattle: smooth jitter plus impulsive hits at pseudo-random times (a pot lid, cups on a cart, a jackhammer).</item>
    /// <item>Path: constant-speed travel along local waypoints, then a wait (trains, carts, a robot moving plates).</item>
    /// <item>Hammer: slow lift, fast drop and a ringing impact, once per cycle (a pile driver, hammering); impactOnly =
    /// only the ring (the struck pile or anvil).</item>
    /// <item>Flip: a fast turn to the amplitudes and back each cycle (turning targets).</item>
    /// </list>
    /// Every kind can be gated on and off periodically (bursts).
    /// </summary>
    public class TimedMotion : MonoBehaviour
    {
        public enum Kind { Sine, Spin, Rattle, Path, Hammer, Flip }
        public Kind kind = Kind.Sine;

        [Header("Sine / Rattle")]
        public float frequencyHz = 1f;
        [Tooltip("Phase, in cycles.")]
        public float phase;
        public Vector3 positionAmplitude;
        public Vector3 rotationAmplitudeDeg;

        [Header("Spin")]
        public Vector3 spinAxis = Vector3.up;
        public float revPerSec = 0.5f;

        [Header("Rattle hits")]
        [Tooltip("Mean number of hits per second (0 = jitter only).")]
        public float hitsPerSecond = 0f;
        [Tooltip("Displacement of a hit relative to the amplitudes.")]
        public float hitScale = 2f;
        public int seed = 1;

        [Header("Hammer / Flip (frequencyHz = cycles per second)")]
        [Tooltip("Hammer: only the impact ring (the struck thing).")]
        public bool impactOnly;
        [Tooltip("Hammer: size of the ring after the impact, relative to the amplitudes.")]
        public float ringAmount = 0.15f;
        [Tooltip("Flip: duration of one turn, seconds.")]
        public float flipSec = 0.15f;

        [Header("Path")]
        [Tooltip("Waypoints in the parent's space; the object starts at the first one.")]
        public Vector3[] waypoints = new Vector3[0];
        public float speed = 1f;
        [Tooltip("Seconds per cycle: travel, then wait at the last waypoint (0 = travel time only, i.e. loop).")]
        public float cycleSec = 0f;
        [Tooltip("Hide the renderers while waiting (a train that has left).")]
        public bool hideWhileWaiting = false;
        [Tooltip("Turn to face the travel direction.")]
        public bool faceTravel = false;

        [Header("Gate (bursts)")]
        [Tooltip("0 = always on.")]
        public float gatePeriodSec = 0f;
        [Range(0f, 1f)] public float gateOnFraction = 0.5f;
        public float gateOffsetSec = 0f;
        [Tooltip("Fade in / out at the gate edges, seconds.")]
        public float gateRampSec = 0.15f;
        [Tooltip("Time offset of the whole motion, seconds.")]
        public float timeOffsetSec = 0f;

        Vector3 _p0;
        Quaternion _r0;
        Renderer[] _renderers;
        bool _hidden;
        RegionActivation _activation;
        float _activeTime;

        void Awake()
        {
            _p0 = transform.localPosition;
            _r0 = transform.localRotation;
            _renderers = GetComponentsInChildren<Renderer>(true);
            _activation = GetComponentInParent<RegionActivation>(true);
        }

        /// <summary>A tool the user drives (VR trigger): the gate is its level instead of the time bursts.</summary>
        bool UserDriven => _activation != null && _activation.controlled;

        void Update() => Apply(Time.timeSinceLevelLoad);

        float Gate(float t)
        {
            if (gatePeriodSec <= 0f) return 1f;
            float on = gatePeriodSec * gateOnFraction;
            float u = Mathf.Repeat(t + gateOffsetSec, gatePeriodSec);
            if (u >= on) return 0f;
            float r = Mathf.Max(1e-3f, gateRampSec);
            return Mathf.Clamp01(Mathf.Min(u / r, (on - u) / r));
        }

        /// <summary>Time the gate has been on up to t (the spin angle integrates the gate).</summary>
        float GatedTime(float t)
        {
            if (gatePeriodSec <= 0f) return t;
            float on = gatePeriodSec * gateOnFraction;
            float x = t + gateOffsetSec;
            float n = Mathf.Floor(x / gatePeriodSec);
            return n * on + Mathf.Min(x - n * gatePeriodSec, on);
        }

        static float Noise(int s, float x) => Mathf.PerlinNoise(s * 17.31f + 0.5f, x) * 2f - 1f;

        static float Hash(int k, int s)
        {
            uint h = (uint)(k * 374761393 + s * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
        }

        public void Apply(float time)
        {
            float t = time + timeOffsetSec;
            bool user = UserDriven;
            float g = user ? _activation.Level : Gate(t);
            if (user) _activeTime += Time.deltaTime * g;
            switch (kind)
            {
                case Kind.Sine:
                {
                    float s = Mathf.Sin(2f * Mathf.PI * (frequencyHz * t + phase)) * g;
                    transform.localPosition = _p0 + positionAmplitude * s;
                    transform.localRotation = _r0 * Quaternion.Euler(rotationAmplitudeDeg * s);
                    break;
                }
                case Kind.Spin:
                    transform.localRotation = _r0 * Quaternion.AngleAxis(360f * revPerSec * (user ? _activeTime : GatedTime(t)), spinAxis.normalized);
                    break;
                case Kind.Rattle:
                {
                    float x = frequencyHz * t;
                    var jp = new Vector3(Noise(seed, x), Noise(seed + 1, x), Noise(seed + 2, x));
                    var jr = new Vector3(Noise(seed + 3, x), Noise(seed + 4, x), Noise(seed + 5, x));
                    float hit = 0f;
                    if (hitsPerSecond > 0f)
                    {
                        // One possible hit per slot, at a hashed time inside it: a decaying 25 Hz ring.
                        float slot = 1f / hitsPerSecond;
                        int k = Mathf.FloorToInt(t / slot);
                        for (int j = k - 1; j <= k; j++)
                        {
                            float th = (j + 0.7f * Hash(j, seed)) * slot;
                            float dt = t - th;
                            if (dt >= 0f && dt < 0.25f) hit += Mathf.Exp(-dt / 0.04f) * Mathf.Sin(2f * Mathf.PI * 25f * dt);
                        }
                    }
                    float a = g * (1f + hitScale * hit);
                    transform.localPosition = _p0 + Vector3.Scale(positionAmplitude, jp) * a;
                    transform.localRotation = _r0 * Quaternion.Euler(Vector3.Scale(rotationAmplitudeDeg, jr) * a);
                    break;
                }
                case Kind.Path:
                    ApplyPath(t);
                    break;
                case Kind.Hammer:
                case Kind.Flip:
                {
                    float cycle = 1f / Mathf.Max(1e-3f, frequencyHz);
                    float u = Mathf.Repeat(t / cycle + phase, 1f);
                    float sh = (kind == Kind.Hammer ? HammerShape(u, cycle) : FlipShape(u, cycle)) * g;
                    transform.localPosition = _p0 + positionAmplitude * sh;
                    transform.localRotation = _r0 * Quaternion.Euler(rotationAmplitudeDeg * sh);
                    break;
                }
            }
        }

        /// <summary>Lift (0 .. 0.7 of the cycle), hold, drop (0.75 .. 0.8, accelerating) and a decaying 22 Hz ring.</summary>
        float HammerShape(float u, float cycle)
        {
            const float drop = 0.75f, hit = 0.8f;
            float dtHit = (u - hit) * cycle;
            float ring = dtHit >= 0f ? ringAmount * Mathf.Exp(-dtHit / 0.06f) * Mathf.Sin(2f * Mathf.PI * 22f * dtHit) : 0f;
            if (impactOnly) return dtHit >= 0f ? Mathf.Exp(-dtHit / 0.06f) * Mathf.Sin(2f * Mathf.PI * 22f * dtHit) : 0f;
            if (u < 0.7f) return Mathf.SmoothStep(0f, 1f, u / 0.7f);
            if (u < drop) return 1f;
            if (u < hit) { float f = (u - drop) / (hit - drop); return 1f - f * f; }
            return ring;
        }

        /// <summary>Turn (flipSec) at the start of the cycle, back at the half.</summary>
        float FlipShape(float u, float cycle)
        {
            float f = Mathf.Clamp(flipSec / cycle, 1e-3f, 0.45f);
            return u < 0.5f ? Mathf.SmoothStep(0f, 1f, u / f) : 1f - Mathf.SmoothStep(0f, 1f, (u - 0.5f) / f);
        }

        void ApplyPath(float t)
        {
            if (waypoints == null || waypoints.Length < 2 || speed <= 0f) return;
            float length = 0f;
            for (int i = 1; i < waypoints.Length; i++) length += Vector3.Distance(waypoints[i - 1], waypoints[i]);
            float travel = length / speed;
            float cycle = Mathf.Max(cycleSec, travel);
            float u = Mathf.Repeat(t, cycle);
            bool waiting = u >= travel;
            float s = Mathf.Min(u, travel) * speed;
            Vector3 pos = waypoints[waypoints.Length - 1], dir = waypoints[waypoints.Length - 1] - waypoints[waypoints.Length - 2];
            for (int i = 1; i < waypoints.Length; i++)
            {
                float seg = Vector3.Distance(waypoints[i - 1], waypoints[i]);
                if (s <= seg || i == waypoints.Length - 1)
                {
                    float f = seg > 1e-5f ? Mathf.Clamp01(s / seg) : 1f;
                    pos = Vector3.Lerp(waypoints[i - 1], waypoints[i], f);
                    dir = waypoints[i] - waypoints[i - 1];
                    break;
                }
                s -= seg;
            }
            transform.localPosition = pos;
            if (faceTravel && dir.sqrMagnitude > 1e-8f) transform.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up) * _r0;
            if (hideWhileWaiting && waiting != _hidden)
            {
                _hidden = waiting;
                foreach (var r in _renderers) if (r != null) r.enabled = !waiting;
            }
        }
    }
}
