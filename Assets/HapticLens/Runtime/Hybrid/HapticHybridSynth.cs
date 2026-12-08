using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// GatedHybrid output stage (HapticGate + HapticSynth of the design):
    /// <list type="bullet">
    /// <item>HapticGate: engine events (ContactHook, ParticleHook, ActivationHook, custom) of a held object open the
    /// gate of the holding hand. One-off events keep it open for <see cref="tailWindowSec"/>; sustained events keep
    /// it open while they last. Closed gate = no vibration, whatever the image does. The gate is evaluated at the
    /// moment the screen frame shows (its capture time minus the temporal-filter delay), so the window passes the
    /// image of the event and what follows it, never the image from before it.</item>
    /// <item>HapticSynth: by default (<see cref="engineOnset"/> off) the output is the HapticLens screen curve
    /// inside the gate: amplitude and frequency come only from the screen, the engine only decides when it may pass.
    /// With <see cref="engineOnset"/> on, the event strength is also played at once as an onset (held until the
    /// screen curve of that moment arrives, then faded): output = max(onset, gate x tail).</item>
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
        [Tooltip("After a one-off event (contact, burst) the gate stays open this long (screen time), s.")]
        [Range(0.05f, 3f)] public float tailWindowSec = 0.6f;
        [Tooltip("After a sustained source stops, the gate stays open this long, s.")]
        [Range(0f, 2f)] public float sustainReleaseSec = 0.25f;
        [Tooltip("Fade-out when the gate closes, s.")]
        [Range(0.005f, 0.5f)] public float gateFadeSec = 0.08f;
        [Tooltip("Evaluate the gate at the moment the screen frame shows (capture time - filter delay). Off = at the " +
                 "time the frame arrives (the first ~0.1 s of a window then passes the image from before the event).")]
        public bool alignGateToScreen = true;

        [Header("HapticSynth")]
        [Tooltip("Off (default): vibration comes only from the screen; engine events only open the gate. " +
                 "On: the event strength also plays at once as an onset (vibration not derived from the screen, " +
                 "but ~0.1 s earlier).")]
        public bool engineOnset = false;
        public OnsetHold onsetHold = OnsetHold.UntilScreenCatchesUp;
        [Range(0f, 0.5f)] public float fixedOnsetHoldSec = 0.05f;
        [Tooltip("Decay of the engine onset after its hold, s.")]
        [Range(0.005f, 0.5f)] public float onsetFadeSec = 0.06f;
        [Range(0f, 2f)] public float onsetGain = 1f;
        [Range(0f, 2f)] public float tailGain = 1f;
        [Tooltip("Carrier of the onset when the event gives none, Hz (also used while the screen gives none).")]
        public float onsetFrequencyHz = 250f;
        [Tooltip("Amplitudes below this are sent as silence.")]
        [Range(0f, 0.2f)] public float minOutput = 0.02f;
        [Tooltip("Add Contact / Particle / Activation hooks to every HapticLensTarget in the scene that lacks them.")]
        public bool autoAddHooks = true;
        [Tooltip("Write one 'output' row per frame with sound (onset, gate, tail) to the recorder.")]
        public bool logOutputs = true;

        const float SustainHoldSec = 0.1f;   // a sustained source must re-raise within this time
        const float StaleScreenSec = 0.25f;  // screen frames older than this are ignored
        const float HistorySec = 5f;         // event history kept for the screen-aligned gate

        sealed class HandState
        {
            public float onsetAmp, onsetFreq;
            public double onsetTime = -1e9;
            public readonly List<double> transients = new List<double>();
            public readonly List<Vector2Double> spans = new List<Vector2Double>(); // sustained (start, last raise)
            public float lastSent = -1f;
            public float onset, gate, tail, output, frequency;
            public string lastEvent = "-";
        }

        struct Vector2Double
        {
            public double start, last;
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
                string s = engineOnset ? "" : "screen only  ";
                bool any = false;
                for (int hi = 1; hi <= 2; hi++)
                {
                    var h = _hands[hi];
                    if (h.gate <= 0f && h.output <= 0f) continue;
                    any = true;
                    string g = h.gate > 0.99f ? "open" : h.gate > 0f ? "fading" : "shut";
                    s += engineOnset
                        ? $"{(hi == 1 ? "L" : "R")} gate {g}  onset {h.onset:0.00}  tail {h.tail:0.00}  out {h.output:0.00} ({h.lastEvent})  "
                        : $"{(hi == 1 ? "L" : "R")} gate {g}  screen {h.tail:0.00}  out {h.output:0.00} ({h.lastEvent})  ";
                }
                return any ? s : s + "gate shut (no engine event)";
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

        /// <summary>Gate value at time t (realtimeSinceStartup), from the event history of the hand.</summary>
        float GateAt(HandState h, double t)
        {
            double end = double.NegativeInfinity;
            foreach (double e in h.transients)
                if (e <= t) end = Math.Max(end, e + tailWindowSec);
            foreach (var s in h.spans)
                if (s.start <= t) end = Math.Max(end, s.last + sustainReleaseSec); // on from its start to its last raise
            if (double.IsNegativeInfinity(end)) return 0f;
            if (t <= end) return 1f;
            float g = Mathf.Exp(-(float)(t - end) / gateFadeSec);
            return g < 0.01f ? 0f : g;
        }

        static void Prune(HandState h, double before)
        {
            h.transients.RemoveAll(e => e < before);
            h.spans.RemoveAll(s => s.last < before);
        }

        void OnEvent(HapticEvent e)
        {
            if (controller == null || controller.IsBaseline || !Allowed(e.kind)) return;
            if (e.target == null || !e.target.IsHeld) return;
            var hand = e.target.HeldBy;
            var h = _hands[(int)hand];
            double now = Time.realtimeSinceStartupAsDouble;
            Prune(h, now - HistorySec);
            if (e.sustained)
            {
                int last = h.spans.Count - 1;
                if (last >= 0 && now - h.spans[last].last < SustainHoldSec)
                    h.spans[last] = new Vector2Double { start = h.spans[last].start, last = now };
                else
                    h.spans.Add(new Vector2Double { start = now, last = now });
                return;
            }
            h.transients.Add(now);
            if (engineOnset)
            {
                float s = Mathf.Clamp01(e.strength * onsetGain);
                if (s >= OnsetAt(h, now))
                {
                    h.onsetAmp = s;
                    h.onsetTime = now;
                    h.onsetFreq = e.frequencyHz;
                }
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
            // The moment the current screen frame shows: its capture time minus the (centred) temporal-filter delay.
            double filterDelay = controller.Pipeline != null ? controller.Pipeline.FilterDelaySeconds : 0.0;
            double screenMoment = alignGateToScreen && screenFresh ? _screen.captureTime - filterDelay : now;

            for (int hi = 1; hi <= 2; hi++)
            {
                var hand = (HapticHand)hi;
                var h = _hands[hi];

                float onset = engineOnset ? OnsetAt(h, now) : 0f;
                float gate = GateAt(h, screenMoment);

                bool analysed = controller.ActiveTarget != null && controller.ActiveHand == hand && screenFresh;
                float tail = analysed ? _screen.amplitude * tailGain : 0f;
                float gatedTail = gate * tail;

                float amp = Mathf.Clamp01(Mathf.Max(onset, gatedTail));
                if (amp < minOutput) amp = 0f;
                bool fromEngine = onset > gatedTail;
                float freq = fromEngine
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
                    fromEngine ? "engine" : "screen");
            }
        }

        void Silence()
        {
            for (int hi = 1; hi <= 2; hi++)
            {
                var h = _hands[hi];
                h.lastSent = 0f;
                h.output = h.onset = h.gate = h.tail = 0f;
                h.onsetAmp = 0f;
                h.transients.Clear();
                h.spans.Clear();
            }
            if (controller != null)
                foreach (var o in controller.outputs)
                    if (o != null) o.Silence();
        }
    }
}
