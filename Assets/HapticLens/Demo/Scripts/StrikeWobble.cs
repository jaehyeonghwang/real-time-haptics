using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Hammer-like impact: when the strike point hits a collider (or stops abruptly in the air), the
    /// wobble part rings with a decaying oscillation whose amplitude follows the impact speed.
    /// </summary>
    public class StrikeWobble : DemoMotionBase
    {
        public Transform strikePoint;
        public float strikeRadius = 0.03f;
        [Tooltip("Part that rings after an impact (e.g. the hammer head).")]
        public Transform wobblePart;
        public float wobbleFrequencyHz = 14f;
        public float decayPerSecond = 7f;
        public float degreesPerMetrePerSecond = 4f;
        public float maxWobbleDeg = 18f;
        [Tooltip("Deceleration (m/s^2) that counts as an impact without contact.")]
        public float airImpactAccel = 90f;
        public float cooldown = 0.2f;
        public ParticleSystem impactParticles;

        MotionProbe _probe;
        Quaternion _baseRot;
        Vector3 _baseScale;
        float _amp, _phase, _lastHit = -10f;
        bool _wasTouching;
        readonly Collider[] _hits = new Collider[8];

        protected override void Awake()
        {
            base.Awake();
            if (wobblePart == null) wobblePart = transform;
            _baseRot = wobblePart.localRotation;
            _baseScale = wobblePart.localScale;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (strikePoint != null && dt > 0f)
            {
                Vector3 prevVel = _probe.Velocity;
                _probe.Update(strikePoint.position, dt);
                bool touching = Touching();
                float speed = prevVel.magnitude;
                bool contactHit = touching && !_wasTouching && speed > 0.4f;
                bool airHit = Live && _probe.Acceleration.magnitude > airImpactAccel && speed > 1.0f;
                if ((contactHit || airHit) && Time.time - _lastHit > cooldown)
                {
                    _lastHit = Time.time;
                    _amp = Mathf.Min(maxWobbleDeg, _amp + speed * degreesPerMetrePerSecond * (contactHit ? 1f : 0.6f));
                    _phase = 0f;
                    if (impactParticles != null) impactParticles.Emit(Mathf.RoundToInt(10 + speed * 6));
                    RaiseEngineEvent(HapticEventKind.Contact, Mathf.Sqrt(Mathf.Clamp01(speed / 3f)) * (contactHit ? 1f : 0.6f),
                        false, speed, contactHit ? "strike" : "swing stop");
                }
                _wasTouching = touching;
            }

            _phase += dt * wobbleFrequencyHz * 2f * Mathf.PI;
            _amp *= Mathf.Exp(-decayPerSecond * dt);
            float s = Mathf.Sin(_phase) * _amp;
            wobblePart.localRotation = _baseRot * Quaternion.Euler(s, 0f, s * 0.3f);
            float squash = 1f + Mathf.Abs(s) * 0.004f;
            wobblePart.localScale = new Vector3(_baseScale.x * squash, _baseScale.y / squash, _baseScale.z * squash);
        }

        bool Touching()
        {
            int n = Physics.OverlapSphereNonAlloc(strikePoint.position, strikeRadius, _hits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = _hits[i];
                if (Target != null && c.transform.IsChildOf(Target.transform)) continue;
                return true;
            }
            return false;
        }
    }
}
