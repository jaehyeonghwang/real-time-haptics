using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>"Lub-dub" scale pulse. Squeezing (trigger) raises the heart rate.</summary>
    public class HeartbeatPulse : DemoMotionBase
    {
        public float restingBpm = 70f;
        public float excitedBpm = 150f;
        public float pulseAmount = 0.12f;

        Vector3 _baseScale;
        float _beatPhase;

        protected override void Awake()
        {
            base.Awake();
            _baseScale = transform.localScale;
            runWhenNotHeld = true;
        }

        void Update()
        {
            float bpm = Mathf.Lerp(restingBpm, excitedBpm, Activation);
            float prev = _beatPhase;
            _beatPhase = (_beatPhase + Time.deltaTime * bpm / 60f) % 1f;
            if (_beatPhase < prev) RaiseEngineEvent(HapticEventKind.Custom, 0.7f, false, bpm, "heartbeat lub");
            else if (prev < 0.22f && _beatPhase >= 0.22f) RaiseEngineEvent(HapticEventKind.Custom, 0.45f, false, bpm, "heartbeat dub");
            float p = Pulse(_beatPhase, 0f) + 0.6f * Pulse(_beatPhase, 0.22f);
            transform.localScale = _baseScale * (1f + pulseAmount * p);
        }

        static float Pulse(float phase, float offset)
        {
            float x = (phase - offset) / 0.09f;
            return x < 0f || x > 1f ? 0f : Mathf.Sin(x * Mathf.PI);
        }
    }
}
