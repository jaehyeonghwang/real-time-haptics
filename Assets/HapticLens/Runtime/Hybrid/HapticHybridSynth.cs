using System;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// GatedHybrid output stage (HapticGate + HapticSynth of the design):
    /// <list type="bullet">
    /// <item>HapticGate: engine events (ContactHook, ParticleHook, ActivationHook, custom) of a held object open the
    /// gate of the holding hand in the same frame. One-off events keep it open for <see cref="tailWindowSec"/>;
    /// sustained events keep it open while they last. Closed gate = no vibration, whatever the image does.</item>
    /// <item>HapticSynth: the onset is the engine value, held until the screen curve of that moment can arrive
    /// (temporal-filter delay + readback), then faded; the tail is the HapticLens curve of the hand camera, inside
    /// the gate. Output = max(onset, gate x tail), per hand, every rendered frame.</item>
    /// </list>
    /// Active only when the controller's mode is GatedHybrid; in Baseline the controller drives the outputs itself.
    /// </summary>
    [DefaultExecutionOrder(110)]
    public class HapticHybridSynth : MonoBehaviour
    {
        public enum OnsetHold
        {
            /// <summary>Hold the engine onset for the measured pipeline delay, so the screen curve takes over seamlessly.</summary>
            UntilScreenCatchesUp,
            /// <summary>Hold it for <see cref="fixedOnsetHoldSec"/>.</summary>
            Fixed,
        }

        public HapticLensController controller;

        [Header("HapticGate: which engine values open the gate")]
        public bool contacts = true;
        public bool particles = true;
        [Tooltip("Trigger / function on (drill motor, fan ...). Not in the original sketch: untick to follow it strictly.")]
        public bool activation = true;
        public bool custom = true;
        [Tooltip("After a one-off event (contact, burst) the gate stays open this long: the screen tail plays inside it, s.")]
        [Range(0.05f, 3f)] public float tailWindowSec = 0.6f;
        [Tooltip("After a sustained source stops, the gate stays open this long, s.")]
        [Range(0f, 2f)] public float sustainReleaseSec = 0.25f;
        [Tooltip("Fade-out when the gate closes, s.")]
        [Range(0.005f, 0.5f)] public float gateFadeSec = 0.08f;

        [Header("HapticSynth: onset from the engine, tail from the screen")]
        public OnsetHold onsetHold = OnsetHold.UntilScreenCatchesUp;
        [Range(0f, 0.5f)] public float fixedOnsetHoldSec = 0.05f;
        [Tooltip("Decay of the engine onset after its hold, s.")]
        [Range(0.005f, 0.5f)] public float onsetFadeSec = 0.06f;
        [Range(0f, 2f)] public float onsetGain = 1f;
        [Range(0f, 2f)] public float tailGain = 1f;
        [Tooltip("Carrier of the onset when the event gives none, Hz.")]
        public float onsetFrequencyHz = 250f;
        [Tooltip("Amplitudes below this are sent as silence.")]
        [Range(0f, 0.2f)] public float minOutput = 0.02f;
        [Tooltip("Add Contact / Particle / Activation hooks to every HapticLensTarget in the scene that lacks them.")]
        public bool autoAddHooks = true;
        [Tooltip("Write one 'output' row per frame with sound (onset, gate, tail) to the recorder.")]
        public bool logOutputs = true;

        const float SustainHoldSec = 0.1f;   // a sustained source must re-raise within this time
        const float StaleScreenSec = 0.25f;  // screen frames older than this are ignored

        sealed class HandState
        {
            public float onsetAmp, onsetFreq;
            public double onsetTime = -1e9, lastTransient = -1e9, lastSustained = -1e9;
            public float lastSent = -1f;
            public float onset, gate, tail, output, frequency;
            public string lastEvent = "-";
        }

        readonly HandState[] _hands = { new HandState(), new HandState(), new HandState() }; // index = HapticHand
        HapticFrame _screen;
        double _screenTime = -1e9;
        bool _wasDriving;

        public float OutputAmplitude(HapticHand h) => h == HapticHand.None ? 0f : _hands[(int)h].output;

        public string Status
        {
            get
            {
                if (controller == null) return "";
                if (controller.IsBaseline) return "Baseline (no gate)";
                string s = "";
                for (int hi = 1; hi <= 2; hi++)
                {
                    var h = _hands[hi];
                    if (h.gate <= 0f && h.output <= 0f) continue;
                    string g = h.gate > 0.99f ? "open" : h.gate > 0f ? "fading" : "shut";
                    s += $"{(hi == 1 ? "L" : "R")} gate {g}  onset {h.onset:0.00}  tail {h.tail:0.00}  out {h.output:0.00} ({h.lastEvent})  ";
                }
                return s.Length > 0 ? s : "gate shut (no engine event)";
            }
        }

        void OnEnable()
        {
            if (controller == null) controller = GetComponent<HapticLensController>() ?? FindAnyObjectByType<HapticLensController>();
            HapticEventBus.Raised += OnEvent;
            if (controller != null) controller.FrameReady += OnScreenFrame;
            if (autoAddHooks) AddHooks();
        }

        void OnDisable()
        {
            HapticEventBus.Raised -= OnEvent;
            if (controller != null) controller.FrameReady -= OnScreenFrame;
            if (_wasDriving) Silence();
            _wasDriving = false;
        }

        /// <summary>Adds the engine hooks to every HapticLensTarget of the loaded scenes that lacks them.</summary>
        public static void AddHooks()
        {
            foreach (var t in FindObjectsByType<HapticLensTarget>(FindObjectsInactive.Include))
            {
                if (t.GetComponent<ContactHook>() == null) t.gameObject.AddComponent<ContactHook>();
                if (t.GetComponent<ParticleHook>() == null && t.GetComponentInChildren<ParticleSystem>(true) != null)
                    t.gameObject.AddComponent<ParticleHook>();
                if (t.GetComponent<ActivationHook>() == null && t.activation != ActivationType.None)
                    t.gameObject.AddComponent<ActivationHook>();
            }
        }

        bool Allowed(HapticEventKind k)
        {
            switch (k)
            {
                case HapticEventKind.Contact: return contacts;
                case HapticEventKind.ParticleStart: return particles;
                case HapticEventKind.Activation: return activation;
                default: return custom;
            }
        }

        float HoldSeconds => onsetHold == OnsetHold.Fixed || controller == null
            ? fixedOnsetHoldSec
            : controller.PipelineDelaySeconds + controller.UpdatePeriod;

        float OnsetAt(HandState h, double now)
        {
            double t = now - h.onsetTime;
            if (t < 0 || h.onsetAmp <= 0f) return 0f;
            float hold = HoldSeconds;
            if (t <= hold) return h.onsetAmp;
            return h.onsetAmp * Mathf.Exp(-(float)(t - hold) / onsetFadeSec);
        }

        void OnEvent(HapticEvent e)
        {
            if (controller == null || controller.IsBaseline || !Allowed(e.kind)) return;
            if (e.target == null || !e.target.IsHeld) return;
            var hand = e.target.HeldBy;
            var h = _hands[(int)hand];
            double now = Time.realtimeSinceStartupAsDouble;
            if (e.sustained)
            {
                h.lastSustained = now;
                return;
            }
            h.lastTransient = now;
            float s = Mathf.Clamp01(e.strength * onsetGain);
            if (s >= OnsetAt(h, now))
            {
                h.onsetAmp = s;
                h.onsetTime = now;
                h.onsetFreq = e.frequencyHz;
            }
            h.lastEvent = e.kind.ToString();
            controller.recorder?.LogEvent("engine_" + e.kind.ToString().ToLowerInvariant(), e.target.displayName, hand,
                $"strength={e.strength:0.###} raw={e.raw:0.####} source={e.source}");
        }

        void OnScreenFrame(HapticFrame f)
        {
            _screen = f;
            _screenTime = Time.realtimeSinceStartupAsDouble;
        }

        void LateUpdate()
        {
            if (controller == null) return;
            if (controller.IsBaseline)
            {
                if (_wasDriving) Silence();
                _wasDriving = false;
                return;
            }
            _wasDriving = true;

            double now = Time.realtimeSinceStartupAsDouble;
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-3f);
            bool screenFresh = now - _screenTime < StaleScreenSec && _screen.active;

            for (int hi = 1; hi <= 2; hi++)
            {
                var hand = (HapticHand)hi;
                var h = _hands[hi];

                float onset = OnsetAt(h, now);
                bool sustained = now - h.lastSustained < SustainHoldSec;
                double gateEnd = Math.Max(h.lastTransient + tailWindowSec, sustained ? now : h.lastSustained + sustainReleaseSec);
                float gate = now <= gateEnd ? 1f : Mathf.Exp(-(float)(now - gateEnd) / gateFadeSec);
                if (gate < 0.01f) gate = 0f;

                bool analysed = controller.ActiveTarget != null && controller.ActiveHand == hand && screenFresh;
                float tail = analysed ? _screen.amplitude * tailGain : 0f;
                float gatedTail = gate * tail;

                float amp = Mathf.Clamp01(Mathf.Max(onset, gatedTail));
                if (amp < minOutput) amp = 0f;
                float freq = onset >= gatedTail
                    ? (h.onsetFreq > 0f ? h.onsetFreq : onsetFrequencyHz)
                    : (_screen.frequencyHz > 0f ? _screen.frequencyHz : onsetFrequencyHz);

                h.onset = onset; h.gate = gate; h.tail = tail; h.output = amp; h.frequency = freq;
                if (amp <= 0f && h.lastSent == 0f) continue; // already silent: send nothing
                h.lastSent = amp;

                var frame = new HapticFrame
                {
                    tick = Time.frameCount, captureTime = now, deliverTime = now, hand = hand,
                    active = amp > 0f, signal = tail, envelope = amp, frequencyHz = freq, amplitude = amp,
                };
                foreach (var o in controller.outputs)
                    if (o != null && o.isActiveAndEnabled) o.SubmitHand(frame, dt);
                if (logOutputs) controller.recorder?.LogOutput(hand, controller.ActiveTarget, amp, freq, onset, gate, tail,
                    onset >= gatedTail ? "engine" : "screen");
            }
        }

        void Silence()
        {
            for (int hi = 1; hi <= 2; hi++)
            {
                var h = _hands[hi];
                h.lastSent = 0f;
                h.output = h.onset = h.gate = h.tail = 0f;
            }
            if (controller != null)
                foreach (var o in controller.outputs)
                    if (o != null) o.Silence();
        }
    }
}
