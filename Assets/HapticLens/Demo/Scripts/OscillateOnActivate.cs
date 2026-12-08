using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Oscillates a part (brush head, motor housing) while active. Frequency should stay below half the
    /// analysis rate (e.g. &lt; 30 Hz at 60 Hz) or it will alias - real toothbrush motion (~260 Hz) cannot be seen.
    /// </summary>
    public class OscillateOnActivate : DemoMotionBase
    {
        public enum Drive { Trigger, Always }
        public Drive drive = Drive.Trigger;
        public float frequencyHz = 10f;
        public Vector3 positionAmplitude = Vector3.zero;
        public Vector3 rotationAmplitudeDeg = new Vector3(0f, 0f, 15f);
        [Tooltip("Optional on/off modulation (Hz). 0 = continuous.")]
        public float burstHz = 0f;
        public float rampTime = 0.1f;

        Vector3 _basePos;
        Quaternion _baseRot;
        float _level, _phase, _burstPhase;

        protected override void Awake()
        {
            base.Awake();
            _basePos = transform.localPosition;
            _baseRot = transform.localRotation;
        }

        void Update()
        {
            float target = !Live ? 0f : drive == Drive.Always ? 1f : Activation;
            _level += (target - _level) * (1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, rampTime)));
            _phase += Time.deltaTime * frequencyHz * 2f * Mathf.PI;
            float gate = 1f;
            if (burstHz > 0f)
            {
                _burstPhase += Time.deltaTime * burstHz;
                gate = (_burstPhase % 1f) < 0.5f ? 1f : 0f;
            }
            float s = Mathf.Sin(_phase) * _level * gate;
            transform.localPosition = _basePos + positionAmplitude * s;
            transform.localRotation = _baseRot * Quaternion.Euler(rotationAmplitudeDeg * s);
        }
    }
}
