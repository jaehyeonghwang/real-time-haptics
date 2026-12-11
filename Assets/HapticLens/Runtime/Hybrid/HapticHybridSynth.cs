using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// GatedHybrid output stage (HapticGate + HapticSynth of the design):
    /// <list type="bullet">
    /// <item>HapticGate, <see cref="GateSource.Affordance"/> (default): every frame the action performed with the
    /// held object is classified into an Afford2Hap affordance (trigger -> the object's
    /// <see cref="HapticLensTarget.ActionAffordance"/>, contact -> Hit, shaking -> Shake, otherwise Hold). The gate
    /// is open when most Afford2Hap Exp. 1 raters expected vibration for that affordance
    /// (<see cref="AffordanceTable"/>), and the screen curve is scaled by the intensity they expected.</item>
    /// <item>HapticGate, <see cref="GateSource.EngineEvents"/>: engine events (ContactHook, ParticleHook,
    /// ActivationHook, custom) of a held object open the gate of the holding hand. One-off events keep it open for
    /// <see cref="tailWindowSec"/>; sustained events keep it open while they last.</item>
    /// <item>Either way the gate is evaluated at the moment the screen frame shows (its capture time minus the
    /// temporal-filter delay), so it passes the image of the action and what follows it, never the image from
    /// before it. Closed gate = no vibration, whatever the image does. <see cref="gateEnabled"/> off (left X
    /// button) = no gate: the screen curve always passes, unscaled.</item>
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

        public enum GateSource
        {
            /// <summary>Afford2Hap vibration expectation of the affordance being performed.</summary>
            Affordance,
            /// <summary>Engine events (contact, particles, trigger) open the gate for a time window.</summary>
            EngineEvents,
        }

        public enum VibrationSource
        {
            /// <summary>HapticLens: the curve measured on the screen (the proposed method).</summary>
            Screen,
            /// <summary>Afford2Hap baseline: the 1 s HapticGen clip of (held object, affordance), started at the
            /// affordance's onset and looped while a sustained action lasts. Nothing comes from the screen.</summary>
            HapticGen,
        }

        public HapticLensController controller;

        [Tooltip("Where the vibration comes from (left Y button switches): the screen, or pre-generated HapticGen clips.")]
        public VibrationSource source = VibrationSource.Screen;

        [Header("HapticGate")]
        [Tooltip("Off = no gate: the screen curve always passes, unscaled (toggled by the left X button).")]
        public bool gateEnabled = true;
        public GateSource gateSource = GateSource.Affordance;

        public enum IntensityRule
        {
            /// <summary>Majority of the raters who chose an intensity: strong x strongScale, weak x weakScale.</summary>
            Majority,
            /// <summary>Mean of their choices (weak 0.5, strong 1.5).</summary>
            Mean,
        }
        [Tooltip("Affordance gate: multiply the screen curve by the intensity Afford2Hap raters expected for the " +
                 "affordance, coded weak 0.5 / strong 1.5 so that 1 is the no-gate output.")]
        public bool scaleByExpectedIntensity = true;
        [Tooltip("How the expected intensity of an affordance is read from the raters: majority (strong 1.5 / weak 0.5) " +
                 "or the mean of their choices.")]
        public IntensityRule intensityRule = IntensityRule.Majority;
        [Tooltip("Majority rule: multiplier of an affordance most raters expected strong (no gate = 1).")]
        [Range(1f, 3f)] public float strongScale = 2f;
        [Tooltip("Majority rule: multiplier of an affordance most raters expected weak (no gate = 1).")]
        [Range(0f, 1f)] public float weakScale = 0.5f;
        [Tooltip("Overall strength of the vibration in every condition (Gate, No gate, HapticGen). 0.5 with " +
                 "strongScale 2: strong = the full range (screen curve x 1, never clipped), no gate = 1/2, weak = 1/4.")]
        [Range(0f, 3f)] public float strengthGain = 0.5f;
        [Tooltip("Affordance of the held object when no action happens.")]
        public string holdAffordance = "Hold";
        [Tooltip("Affordance of a contact (for objects whose own action is not Strike).")]
        public string contactAffordance = "Hit";
        [Tooltip("Shake-type objects: smoothed acceleration of the object above this counts as shaking, m/s^2.")]
        [Min(0f)] public float shakeAccel = 15f;

        [Header("Which engine events count (contacts and the trigger also drive the affordance gate)")]
        public bool contacts = true;
        public bool particles = true;
        [Tooltip("Trigger / function on (drill motor, fan ...). Not in the original sketch: untick to follow it strictly.")]
        public bool activation = true;
        public bool custom = true;
        [Tooltip("After a one-off event (contact, burst) the gate stays open this long (screen time), s. " +
                 "Affordance gate: a contact counts as Hit this long.")]
        [Range(0.05f, 3f)] public float tailWindowSec = 0.6f;
        [Tooltip("After a sustained source (trigger, shaking) stops, the gate stays open this long, s.")]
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
            public readonly List<Transient> transients = new List<Transient>();
            public readonly List<Vector2Double> spans = new List<Vector2Double>(); // sustained (start, last raise)
            public float lastSent = -1f;
            public float onset, gate, tail, output, frequency;
            public string lastEvent = "-";
            // affordance gate
            public string affordance, prevAffordance;
            public float scale = 1f;
            public bool rowFound, vibOn;
            public AffordanceTable.Row row;
            public float vibRate = -1f, expected = -1f;
            // HapticGen clip playback
            public HapticGenClips.Clip clip;
            public string clipAffordance;
            public double clipStart;
            public float clipScale = 1f;
            // shake detection
            public HapticLensTarget tracked;
            public Vector3 lastPos, lastVel;
            public float accel;
            public int samples;
        }

        struct Transient
        {
            public double time;
            public bool contact;
        }

        struct Vector2Double
        {
            public double start, last;
        }

        readonly HashSet<string> _unknownAffordances = new HashSet<string>();

        readonly HandState[] _hands = { new HandState(), new HandState(), new HandState() }; // index = HapticHand
        HapticFrame _screen;
        double _screenTime = -1e9;
        bool _wasDriving;

        public float OutputAmplitude(HapticHand h) => h == HapticHand.None ? 0f : _hands[(int)h].output;
        /// <summary>Afford2Hap affordance the gate used for the hand this frame (null: no held object analysed).</summary>
        public string CurrentAffordance(HapticHand h) => h == HapticHand.None ? null : _hands[(int)h].affordance;

        /// <summary>Short name of the gate condition, for the panel, toast and recorder.</summary>
        public string GateLabel => (source == VibrationSource.HapticGen ? "HapticGen clips, " : "")
            + (!gateEnabled ? "No gate" : gateSource == GateSource.Affordance ? "Affordance gate" : "Engine gate");

        /// <summary>What the side panel shows for one hand: the affordance being performed and how the vibration
        /// strength was scaled for it.</summary>
        public struct HandReadout
        {
            public string affordance;     // null: no held object analysed
            public bool known;            // affordance found in the Afford2Hap table
            public bool vibOn;            // Afford2Hap: >= 8 of 16 raters expected vibration
            public float vibRate;         // share of raters who expected vibration
            public float expected;        // expected intensity if on (weak 0.5 ... strong 1), -1 unknown
            public bool affordanceGate;   // the affordance gate is what decides
            public bool shut;             // gate shut by the affordance -> no vibration
            public bool scaled;           // strength scaled by the expected intensity
            public float scale;           // expected intensity, 1 when not scaled, 0 when shut
            public float gain, total;     // strengthGain, scale x gain
            public float gate, tail, output;
            public string clip;           // HapticGen clip playing, or null
            public float clipTime, clipDuration;
        }

        public bool TryGetReadout(HapticHand hand, out HandReadout r)
        {
            r = default;
            if (hand == HapticHand.None || controller == null || controller.IsBaseline) return false;
            var h = _hands[(int)hand];
            r.affordance = h.affordance;
            r.known = h.rowFound;
            r.vibOn = h.vibOn;
            r.vibRate = h.vibRate;
            r.expected = h.expected;
            r.affordanceGate = gateEnabled && gateSource == GateSource.Affordance;
            r.shut = r.affordanceGate && h.rowFound && !h.vibOn;
            r.scaled = r.affordanceGate && h.rowFound && h.vibOn && scaleByExpectedIntensity && h.expected > 0f;
            r.scale = r.shut ? 0f : r.scaled ? h.expected : 1f;
            r.gain = strengthGain;
            r.total = r.scale * strengthGain;
            r.gate = h.gate;
            r.tail = h.tail;
            r.output = h.output;
            if (source == VibrationSource.HapticGen && h.clip != null)
            {
                r.clip = h.clip.slug;
                r.clipDuration = h.clip.DurationSec;
                r.clipTime = (float)Math.Min(Time.realtimeSinceStartupAsDouble - h.clipStart, r.clipDuration);
            }
            return h.affordance != null;
        }

        public string Status
        {
            get
            {
                if (controller == null) return "";
                if (controller.IsBaseline) return "Baseline (no gate)";
                string s = GateLabel + (engineOnset ? " + engine onset  " : "  ");
                bool any = false;
                for (int hi = 1; hi <= 2; hi++)
                {
                    var h = _hands[hi];
                    bool affordance = gateEnabled && gateSource == GateSource.Affordance;
                    if (!affordance && h.gate <= 0f && h.output <= 0f) continue;
                    if (affordance && h.affordance == null) continue;
                    any = true;
                    string g = !gateEnabled ? "off" : h.gate > 0.99f ? "open" : h.gate > 0f ? "fading" : "shut";
                    string what = affordance ? $"{h.affordance} x{h.scale:0.00}" : h.lastEvent;
                    s += engineOnset
                        ? $"{(hi == 1 ? "L" : "R")} gate {g}  onset {h.onset:0.00}  tail {h.tail:0.00}  out {h.output:0.00} ({what})  "
                        : $"{(hi == 1 ? "L" : "R")} gate {g}  screen {h.tail:0.00}  out {h.output:0.00} ({what})  ";
                }
                if (any) return s;
                return s + (!gateEnabled ? "" : gateSource == GateSource.Affordance ? "no held object" : "gate shut (no engine event)");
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

        /// <summary>Engine gate value at time t (realtimeSinceStartup), from the event history of the hand.</summary>
        float GateAt(HandState h, double t)
        {
            double end = double.NegativeInfinity;
            foreach (var e in h.transients)
                if (e.time <= t) end = Math.Max(end, e.time + tailWindowSec);
            foreach (var s in h.spans)
                if (s.start <= t) end = Math.Max(end, s.last + sustainReleaseSec); // on from its start to its last raise
            if (double.IsNegativeInfinity(end)) return 0f;
            if (t <= end) return 1f;
            float g = Mathf.Exp(-(float)(t - end) / gateFadeSec);
            return g < 0.01f ? 0f : g;
        }

        /// <summary>Afford2Hap affordance performed with the target at time t (realtimeSinceStartup), from the
        /// event history: a contact counts as Hit for <see cref="tailWindowSec"/>, the trigger or shaking as the
        /// object's action until <see cref="sustainReleaseSec"/> after it stops, otherwise Hold.</summary>
        /// <summary>Multiplier of an affordance's expected intensity (majority: strongScale / weakScale; mean of weak
        /// 0.5 / strong 1.5), 1 = no gate, -1 when unknown.</summary>
        public float Intensity(AffordanceTable.Row row)
        {
            if (intensityRule == IntensityRule.Majority)
                return row.pStrong < 0f ? -1f : row.pStrong > 0.5f ? strongScale : weakScale;
            return row.amplitudeIfOn;
        }

        string AffordanceAt(HandState h, HapticLensTarget target, double t)
        {
            // pose / motion (slide on a surface, drink, pour) first: rubbing makes contacts all the time
            var sensor = target.GetComponent<AffordanceSensor>();
            string sensed = sensor != null && sensor.isActiveAndEnabled ? sensor.LabelAt(t) : null;
            if (sensed != null) return sensed;
            foreach (var e in h.transients)
                if (e.contact && e.time <= t && t <= e.time + tailWindowSec)
                    return target.activation == ActivationType.Strike ? target.ActionAffordance : contactAffordance;
            string action = target.ActionAffordance;
            if (action != null)
                foreach (var s in h.spans)
                    if (target.oneShotAction
                            ? s.start <= t && t <= s.start + tailWindowSec   // a shot: one event per pull
                            : s.start <= t && t <= s.last + sustainReleaseSec)
                        return action;
            return target.IdleAffordance ?? holdAffordance;
        }

        static void Prune(HandState h, double before)
        {
            h.transients.RemoveAll(e => e.time < before);
            h.spans.RemoveAll(s => s.last < before);
        }

        static void RaiseSpan(HandState h, double now)
        {
            int last = h.spans.Count - 1;
            if (last >= 0 && now - h.spans[last].last < SustainHoldSec)
                h.spans[last] = new Vector2Double { start = h.spans[last].start, last = now };
            else
                h.spans.Add(new Vector2Double { start = now, last = now });
        }

        /// <summary>Shake-type objects: smoothed acceleration of the held object above <see cref="shakeAccel"/>
        /// raises a sustained "shaking" span (there is no engine event for shaking).</summary>
        void TrackShake(HandState h, HapticLensTarget target, double now, float dt)
        {
            if (target != h.tracked)
            {
                h.tracked = target;
                h.samples = 0;
                h.accel = 0f;
            }
            if (target == null) return;
            var pos = target.transform.position;
            if (h.samples > 0)
            {
                var vel = (pos - h.lastPos) / dt;
                if (h.samples > 1)
                {
                    float a = (vel - h.lastVel).magnitude / dt;
                    h.accel = Mathf.Lerp(h.accel, a, 1f - Mathf.Exp(-dt / 0.05f));
                }
                h.lastVel = vel;
            }
            h.lastPos = pos;
            h.samples++;
            if (target.activation == ActivationType.Shake && h.accel > shakeAccel)
            {
                Prune(h, now - HistorySec);
                RaiseSpan(h, now);
            }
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
                RaiseSpan(h, now);
                return;
            }
            h.transients.Add(new Transient { time = now, contact = e.kind == HapticEventKind.Contact });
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
                var target = controller.ActiveHand == hand ? controller.ActiveTarget : null;
                TrackShake(h, target, now, dt);

                float onset = engineOnset ? OnsetAt(h, now) : 0f;
                h.affordance = target != null ? AffordanceAt(h, target, source == VibrationSource.HapticGen ? now : screenMoment) : null;
                h.rowFound = h.affordance != null && AffordanceTable.TryGet(h.affordance, out h.row);
                h.vibOn = h.rowFound && h.row.vibOn;
                h.vibRate = h.rowFound ? h.row.vibRate : -1f;
                h.expected = h.rowFound ? Intensity(h.row) : -1f;
                float gate, scale = 1f;
                if (!gateEnabled)
                    gate = 1f;
                else if (gateSource == GateSource.EngineEvents)
                    gate = GateAt(h, screenMoment);
                else
                {
                    float open = 0f;
                    scale = h.scale;
                    if (h.affordance != null)
                    {
                        if (h.rowFound)
                        {
                            var row = h.row;
                            open = row.vibOn ? 1f : 0f;
                            // weak 0.5 ... strong 1.5, no gate = 1
                            if (row.vibOn) scale = scaleByExpectedIntensity && Intensity(row) > 0f ? Intensity(row) : 1f;
                        }
                        else
                        {
                            open = 1f;
                            scale = 1f;
                            if (AffordanceTable.Loaded && _unknownAffordances.Add(h.affordance))
                                Debug.LogWarning($"[HapticLens] Affordance '{h.affordance}' is not in the Afford2Hap table: gate left open.");
                        }
                    }
                    // Opens at once, closes with a fade (as the engine gate does).
                    gate = open >= h.gate ? open : h.gate * Mathf.Exp(-dt / gateFadeSec);
                    if (open <= 0f && gate < 0.01f) gate = 0f;
                }
                h.scale = scale;

                bool analysed = target != null && screenFresh;
                float tail, gatedTail;
                if (source == VibrationSource.HapticGen)
                {
                    // The clip of (object, affordance) starts when that affordance starts and the gate lets it
                    // through, then plays to its end (a contact's clip outlives the 0.6 s Hit label); it loops
                    // while the same sustained action goes on.
                    tail = ClipAt(h, target, now, gate > 0.99f ? scale : 0f) * strengthGain;
                    gatedTail = h.clip != null ? h.clipScale * tail : 0f;
                }
                else
                {
                    tail = analysed ? _screen.amplitude * tailGain * strengthGain : 0f;
                    gatedTail = gate * scale * tail;
                }

                float amp = Mathf.Clamp01(Mathf.Max(onset, gatedTail));
                if (amp < minOutput) amp = 0f;
                bool fromEngine = onset > gatedTail;
                float freq = fromEngine
                    ? (h.onsetFreq > 0f ? h.onsetFreq : onsetFrequencyHz)
                    : source == VibrationSource.HapticGen
                        ? (h.clip != null && h.clip.frequencyHz > 0f ? h.clip.frequencyHz : onsetFrequencyHz)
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
                if (logOutputs) controller.recorder?.LogOutput(hand, controller.ActiveTarget, amp, freq, onset, gate * scale, tail,
                    fromEngine ? "engine"
                    : (source == VibrationSource.HapticGen ? "hapticgen" : "screen")
                      + (!gateEnabled ? "|no_gate" : h.affordance != null ? "|" + h.affordance : ""));
            }
        }

        /// <summary>HapticGen envelope for the hand now. <paramref name="startScale"/> &gt; 0 = the gate lets a new
        /// clip start, with that strength scale.</summary>
        float ClipAt(HandState h, HapticLensTarget target, double now, float startScale)
        {
            string a = h.affordance;
            bool onset = a != null && a != h.prevAffordance;
            h.prevAffordance = a;
            if (target == null) { h.clip = null; return 0f; }

            if (onset && startScale > 0f && HapticGenClips.TryGet(target.displayName, a, out var c))
            {
                h.clip = c; h.clipAffordance = a; h.clipStart = now; h.clipScale = startScale;
            }
            if (h.clip == null) return 0f;
            double t = now - h.clipStart;
            if (t >= h.clip.DurationSec)
            {
                bool sustained = a == h.clipAffordance && a != contactAffordance && startScale > 0f && !target.oneShotAction;
                if (!sustained) { h.clip = null; return 0f; }
                h.clipStart = now; // same action still going on: loop
                t = 0;
            }
            return h.clip.Sample(t);
        }

        void Silence()
        {
            for (int hi = 1; hi <= 2; hi++)
            {
                var h = _hands[hi];
                h.lastSent = 0f;
                h.output = h.onset = h.gate = h.tail = 0f;
                h.onsetAmp = 0f;
                h.affordance = h.prevAffordance = null;
                h.scale = 1f;
                h.clip = null;
                h.clipAffordance = null;
                h.transients.Clear();
                h.spans.Clear();
            }
            if (controller != null)
                foreach (var o in controller.outputs)
                    if (o != null) o.Silence();
        }
    }
}
