using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Cheap sloshing: the liquid surface follows the effective gravity (gravity minus container
    /// acceleration) through a damped spring, so tilting or shaking the bottle makes it swing.
    /// </summary>
    public class LiquidSlosh : DemoMotionBase
    {
        [Tooltip("The container. Default: parent.")]
        public Transform container;
        public float naturalFrequencyHz = 2.5f;
        [Range(0.01f, 1f)] public float dampingRatio = 0.08f;
        [Range(0f, 80f)] public float maxTiltDeg = 35f;
        [Tooltip("Small surface ripple driven by slosh speed.")]
        public float rippleGain = 0.15f;

        Vector3 _normal = Vector3.up;
        Vector3 _normalVel;
        Vector3 _baseScale;
        MotionProbe _probe;
        bool _sloshing;

        protected override void Awake()
        {
            base.Awake();
            if (container == null) container = transform.parent;
            _baseScale = transform.localScale;
            runWhenNotHeld = true;
        }

        void LateUpdate()
        {
            if (container == null) return;
            float dt = Time.deltaTime;
            _probe.Update(container.position, dt);
            if (dt <= 0f) return;

            Vector3 gEff = Physics.gravity - _probe.Acceleration;
            Vector3 targetUp = gEff.sqrMagnitude > 1e-6f ? -gEff.normalized : Vector3.up;

            float w = 2f * Mathf.PI * naturalFrequencyHz;
            Vector3 accel = w * w * (targetUp - _normal) - 2f * dampingRatio * w * _normalVel;
            _normalVel += accel * dt;
            _normal = (_normal + _normalVel * dt).normalized;

            // Clamp the tilt relative to the container axis so the liquid stays inside.
            Vector3 axis = container.up;
            float angle = Vector3.Angle(axis, _normal);
            Vector3 n = angle > maxTiltDeg ? Vector3.Slerp(axis, _normal, maxTiltDeg / angle) : _normal;

            transform.rotation = Quaternion.FromToRotation(axis, n) * container.rotation;

            // Engine value: the liquid is moving (sustained while the surface swings noticeably).
            float sloshSpeed = _normalVel.magnitude;
            if (sloshSpeed > 0.4f)
            {
                float st = Mathf.Clamp01(sloshSpeed / 4f);
                if (!_sloshing) RaiseEngineEvent(HapticEventKind.Custom, st, false, sloshSpeed, "slosh");
                RaiseEngineEvent(HapticEventKind.Custom, st, true, sloshSpeed, "slosh");
            }
            _sloshing = sloshSpeed > 0.4f;
            float ripple = 1f + Mathf.Clamp(_normalVel.magnitude * rippleGain, 0f, 0.25f) * Mathf.Sin(Time.time * 40f);
            transform.localScale = new Vector3(_baseScale.x * ripple, _baseScale.y, _baseScale.z / ripple);
        }
    }
}
