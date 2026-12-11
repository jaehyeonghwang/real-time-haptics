using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Pistol shot: each trigger pull (rising edge above the threshold) fires once (semi-automatic).
    /// <list type="bullet">
    /// <item>Recoil: the gun is thrown back and up about the grip and settles on an underdamped spring (peak in about
    /// 30 ms, a short dip below rest, then still), with a little shot-to-shot variation.</item>
    /// <item>Slide: snaps fully back, stays back for a moment, runs forward again (about 80 ms in all).</item>
    /// <item>Muzzle flash: star-shaped, random size and roll every shot, with a short light that lights the gun.</item>
    /// <item>Smoke from the muzzle and the ejection port, and a brass casing thrown out to the right.</item>
    /// </list>
    /// All of it is visible to the lens camera, so the vibration (read from the screen) gets a sharp, strong onset
    /// and a decaying tail.
    /// </summary>
    public class RecoilOnTrigger : DemoMotionBase
    {
        [Range(0.05f, 1f)] public float threshold = 0.6f;
        [Tooltip("Minimum time between two shots, s.")]
        public float cooldown = 0.15f;

        [Header("Recoil")]
        [Tooltip("Part that recoils (the whole gun model, under the grip pivot).")]
        public Transform kickPart;
        [Tooltip("Muzzle rise at the peak of the recoil, degrees (local).")]
        public Vector3 kickDeg = new Vector3(-16f, 0f, 2.5f);
        [Tooltip("Rearward travel at the peak, metres (local).")]
        public Vector3 kickBack = new Vector3(0f, 0.002f, -0.016f);
        [Tooltip("Natural frequency of the recoil spring, Hz (higher = snappier).")]
        [Range(2f, 20f)] public float kickHz = 7f;
        [Tooltip("Damping ratio of the recoil spring (< 1: dips below rest once before settling).")]
        [Range(0.1f, 1f)] public float kickDamping = 0.42f;
        [Tooltip("Shot-to-shot variation of the recoil, fraction.")]
        [Range(0f, 0.6f)] public float kickVariation = 0.2f;

        [Header("Slide")]
        public Transform slide;
        public Vector3 slideTravel = new Vector3(0f, 0f, -0.03f);
        public float slideBackSec = 0.012f;
        public float slideHoldSec = 0.025f;
        public float slideReturnSec = 0.045f;

        [Header("Muzzle flash")]
        [Tooltip("Flash object (shown for flashSec after each shot).")]
        public GameObject flash;
        public Light flashLight;
        public float flashSec = 0.045f;
        public float flashLightIntensity = 6f;
        [Range(0f, 0.8f)] public float flashSizeVariation = 0.35f;

        [Header("Smoke and casing")]
        public ParticleSystem smoke;
        public int smokeCount = 30;
        public ParticleSystem portSmoke;
        public int portSmokeCount = 8;
        public ParticleSystem casing;

        Quaternion _kickRot;
        Vector3 _kickPos, _slideBase, _flashScale;
        float _x, _v, _amp = 1f, _lastShot = -10f, _flashUntil;
        bool _was;

        public int Shots { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            if (kickPart != null) { _kickRot = kickPart.localRotation; _kickPos = kickPart.localPosition; }
            if (slide != null) _slideBase = slide.localPosition;
            if (flash != null) { _flashScale = flash.transform.localScale; flash.SetActive(false); }
            if (flashLight != null) flashLight.enabled = false;
        }

        void Update()
        {
            float a = Live ? Activation : 0f;
            bool on = a > threshold;
            if (on && !_was && Time.time - _lastShot > cooldown) Fire();
            _was = on;

            float dt = Time.deltaTime;
            StepSpring(dt);
            if (kickPart != null)
            {
                float k = _x * _amp;
                kickPart.localRotation = _kickRot * Quaternion.Euler(kickDeg * k);
                kickPart.localPosition = _kickPos + kickBack * k;
            }
            if (slide != null) slide.localPosition = _slideBase + slideTravel * SlideAt(Time.time - _lastShot);

            float left = _flashUntil - Time.time;
            bool show = left > 0f;
            if (flash != null && flash.activeSelf != show) flash.SetActive(show);
            if (flashLight != null)
            {
                if (flashLight.enabled != show) flashLight.enabled = show;
                if (show) flashLight.intensity = flashLightIntensity * Mathf.Clamp01(left / flashSec);
            }
        }

        /// <summary>Underdamped spring x'' = -w^2 x - 2 z w x' (semi-implicit Euler, sub-stepped).</summary>
        void StepSpring(float dt)
        {
            float w = 2f * Mathf.PI * kickHz;
            int n = Mathf.Clamp(Mathf.CeilToInt(dt * w / 0.2f), 1, 16);
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                _v += (-w * w * _x - 2f * kickDamping * w * _v) * h;
                _x += _v * h;
            }
            if (Mathf.Abs(_x) < 1e-4f && Mathf.Abs(_v) < 1e-3f) { _x = 0f; _v = 0f; }
        }

        /// <summary>Initial velocity that makes the spring's first peak equal to 1.</summary>
        float PeakVelocity()
        {
            float w = 2f * Mathf.PI * kickHz;
            float z = Mathf.Clamp(kickDamping, 0.05f, 0.999f);
            float wd = Mathf.Sqrt(1f - z * z);
            float tPeak = Mathf.Atan2(wd, z) / (w * wd);
            return w / (Mathf.Exp(-z * w * tPeak) * Mathf.Sin(w * wd * tPeak) / wd);
        }

        float SlideAt(float t)
        {
            if (t < 0f) return 0f;
            if (t < slideBackSec) return t / Mathf.Max(1e-4f, slideBackSec);
            t -= slideBackSec;
            if (t < slideHoldSec) return 1f;
            t -= slideHoldSec;
            if (t < slideReturnSec) { float u = t / slideReturnSec; return 1f - u * u; } // accelerates forward under the spring
            t -= slideReturnSec;
            return t < 0.03f ? -0.08f * Mathf.Sin(t / 0.03f * Mathf.PI) : 0f; // small bounce into battery
        }

        void Fire()
        {
            _lastShot = Time.time;
            Shots++;
            _amp = 1f + Random.Range(-kickVariation, kickVariation);
            _x = 0f;
            _v = PeakVelocity();
            _flashUntil = Time.time + flashSec;
            if (flash != null)
            {
                flash.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                flash.transform.localScale = _flashScale * (1f + Random.Range(-flashSizeVariation, flashSizeVariation));
            }
            if (smoke != null) smoke.Emit(smokeCount);
            if (portSmoke != null) portSmoke.Emit(portSmokeCount);
            if (casing != null) casing.Emit(1);
            RaiseEngineEvent(HapticEventKind.Custom, 1f, false, 1f, "shot");
        }
    }
}
