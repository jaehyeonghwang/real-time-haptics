using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// What rubbing an object along a surface looks like, so the lens has something to see: the part judders
    /// (rough tools: sandpaper, file) or squashes softly (sponge, cloth) with the slide speed, and particles
    /// (dust, foam) come off the contact point. Reads the object's <see cref="AffordanceSensor"/>.
    /// </summary>
    public class SlideFeedback : DemoMotionBase
    {
        public Transform part;
        [Tooltip("Judder of a rough tool: rotation amplitude at 1 m/s, degrees.")]
        public float judderDegPerMps = 10f;
        public float judderHz = 17f;
        [Tooltip("Soft squash of a sponge: scale change at 1 m/s.")]
        public float squashPerMps = 0f;
        public float squashHz = 5f;
        public float maxSpeed = 1f;
        public ParticleSystem particles;
        [Tooltip("Particles per second at 1 m/s.")]
        public float particlesPerMps = 120f;

        AffordanceSensor _sensor;
        Quaternion _rot;
        Vector3 _scale;
        float _phase, _level, _emit;

        protected override void Awake()
        {
            base.Awake();
            _sensor = GetComponentInParent<AffordanceSensor>();
            if (part == null) part = transform;
            _rot = part.localRotation;
            _scale = part.localScale;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            float v = _sensor != null && _sensor.Sliding ? Mathf.Min(_sensor.SlideSpeedNow, maxSpeed) : 0f;
            _level = Mathf.Lerp(_level, v, 1f - Mathf.Exp(-dt / 0.04f));
            float hz = squashPerMps > 0f ? squashHz : judderHz;
            _phase += dt * hz * 2f * Mathf.PI * (0.6f + 0.8f * _level);
            float s = Mathf.Sin(_phase);
            float rough = Mathf.Sin(_phase * 2.37f + 1.3f); // second partial: irregular, sandpaper-like
            part.localRotation = _rot * Quaternion.Euler(judderDegPerMps * _level * (0.7f * s + 0.3f * rough), 0f,
                                                         judderDegPerMps * _level * 0.5f * rough);
            float sq = 1f + squashPerMps * _level * s;
            part.localScale = new Vector3(_scale.x * Mathf.Sqrt(1f / sq), _scale.y * sq, _scale.z * Mathf.Sqrt(1f / sq));

            if (particles != null && _level > 0.02f)
            {
                _emit += particlesPerMps * _level * dt;
                int n = (int)_emit;
                if (n > 0) { particles.Emit(n); _emit -= n; }
            }
        }
    }
}
