using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Two motions of very different spatial scale on one object, picked by how far the trigger is pressed:
    /// a half press makes a finely ribbed pad buzz fast and small (energy in the fine pyramid levels),
    /// a full press makes a large plain ball thump slowly with a long stroke (energy in the coarse levels).
    /// (Built for the scale-based carrier, since removed; the two modes now differ only in their rhythm.)
    /// </summary>
    public class DualModeMassager : DemoMotionBase
    {
        public enum Mode { Off, Buzz, Thump }

        [Header("Trigger zones")]
        [Range(0f, 1f)] public float lightThreshold = 0.1f;
        [Tooltip("At or above this trigger value the thump mode replaces the buzz.")]
        [Range(0f, 1f)] public float fullThreshold = 0.75f;

        [Header("Buzz (half press): fine ribs, small and fast")]
        public Transform buzzPart;
        public float buzzHz = 12f;
        public Vector3 buzzAmplitude = new Vector3(0f, 0.0008f, 0.0015f);

        [Header("Thump (full press): large plain ball, long and slow")]
        public Transform thumpPart;
        public float thumpHz = 4f;
        public Vector3 thumpTravel = new Vector3(0f, 0f, 0.016f);
        public Vector3 thumpTiltDeg = new Vector3(-3f, 0f, 0f);
        [Tooltip("Fraction of each cycle spent on the forward stroke; the rest is the slower return.")]
        [Range(0.05f, 0.5f)] public float strokeFraction = 0.2f;

        public float rampTime = 0.05f;

        public Mode Current { get; private set; }

        Vector3 _buzzPos, _thumpPos;
        Quaternion _thumpRot;
        float _buzzLevel, _thumpLevel, _buzzPhase, _thumpPhase;

        protected override void Awake()
        {
            base.Awake();
            if (buzzPart != null) _buzzPos = buzzPart.localPosition;
            if (thumpPart != null) { _thumpPos = thumpPart.localPosition; _thumpRot = thumpPart.localRotation; }
        }

        void Update()
        {
            float a = Live ? Activation : 0f;
            Current = a >= fullThreshold ? Mode.Thump : a >= lightThreshold ? Mode.Buzz : Mode.Off;

            float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, rampTime));
            _buzzLevel += ((Current == Mode.Buzz ? 1f : 0f) - _buzzLevel) * k;
            _thumpLevel += ((Current == Mode.Thump ? 1f : 0f) - _thumpLevel) * k;

            if (buzzPart != null)
            {
                _buzzPhase = (_buzzPhase + Time.deltaTime * buzzHz) % 1f;
                float s = Mathf.Sin(_buzzPhase * 2f * Mathf.PI) * _buzzLevel;
                buzzPart.localPosition = _buzzPos + buzzAmplitude * s;
            }

            if (thumpPart != null)
            {
                // Restart the cycle on entry so the first stroke lands right away.
                if (Current != Mode.Thump && _thumpLevel < 0.02f) _thumpPhase = 0f;
                else _thumpPhase = (_thumpPhase + Time.deltaTime * thumpHz) % 1f;
                float x = StrokeProfile(_thumpPhase, strokeFraction) * _thumpLevel;
                thumpPart.localPosition = _thumpPos + thumpTravel * x;
                thumpPart.localRotation = _thumpRot * Quaternion.Euler(thumpTiltDeg * x);
            }
        }

        /// <summary>0 -> 1 fast (quarter sine), then an eased return to 0 over the rest of the cycle.</summary>
        static float StrokeProfile(float u, float f)
        {
            if (u < f) return Mathf.Sin(0.5f * Mathf.PI * u / f);
            return 0.5f * (1f + Mathf.Cos(Mathf.PI * (u - f) / (1f - f)));
        }
    }
}
