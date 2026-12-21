using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// Compares the four scene regions (Eye, Hand, Around, World; see <see cref="RegionCondition"/>) on the same input:
    /// every analysis frame the <see cref="RegionLens"/> renders its 13 views, each runs the unchanged HapticLens phase
    /// pipeline (own temporal history and per-view sliding min-max normalisation, as for MultiView), and the views of
    /// each region are combined by their maximum: Eye = its own slowly turning camera masked to the head's real view,
    /// Hand = 3 views of the object each hand holds, in the object's frame (carrying it is no motion; each hand gets
    /// its own object), Around = 6 cube faces without the held objects, World = per hand the stronger of its Hand and
    /// the (lateralised) Around, Switch = per hand its Hand while that hand's tool runs (plus a hold, cross-faded),
    /// otherwise its Around. Eye and Around are lateralised: motion on the right drives the right hand.
    /// All conditions are computed and logged every frame; the selected one (B button / B key / 1-5) drives the
    /// controllers. The log also holds the ground truth: speed and acceleration of the tagged
    /// <see cref="RegionMotionSource"/>s summed per region, relative to the body (Eye, Around) or, for parts of a held
    /// object, relative to that object's own frame (Hand; World adds both).
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class RegionHapticsController : MonoBehaviour
    {
        public const int ConditionCount = 8;

        [Header("Scene")]
        public RegionLens lens;
        [Tooltip("Name written in the log and shown on the panel.")]
        public string scenarioName = "Scenario";
        [Tooltip("Outputs (controllers, audio actuator). Empty = all HapticOutputBase components under this object.")]
        public System.Collections.Generic.List<HapticOutputBase> outputs = new System.Collections.Generic.List<HapticOutputBase>();
        [Tooltip("Hand the FrameReady frame is addressed to.")]
        public HapticHand hand = HapticHand.Right;
        [Tooltip("Eye, Around, World: motion on the right drives the right hand, on the left the left hand, in front both " +
                 "(from where the motion is in each image, relative to the head's right). Off = both hands alike.")]
        public bool lateralise = true;
        [Tooltip("How strongly a side wins: 1 = a motion straight to the right silences the left hand; higher = sooner.")]
        [Range(0.5f, 3f)] public float lateralGain = 1.3f;
        [Tooltip("Smoothing of the left/right balance, seconds.")]
        [Range(0f, 1f)] public float lateralSmoothing = 0.12f;

        [Tooltip("Eye: a held object the user sees (its centre inside the headset's view) vibrates through its own Hand " +
                 "signal, exactly as in Hand and World: using a tool feels the same in every condition that includes it. " +
                 "The Eye camera itself never renders held objects (that would count them twice, and in the camera's frame, " +
                 "so carrying them would vibrate).")]
        public bool eyeIncludesHeld = true;

        [Header("Condition")]
        public RegionCondition selected = RegionCondition.Hand;
        [Tooltip("Right controller B button cycles the regions.")]
        public bool useBButton = true;
        [Tooltip("Keyboard: B cycles, 1-5 select.")]
        public KeyCode cycleKey = KeyCode.B;

        [Header("Switch condition (Hand while the hand's tool runs, else Around)")]
        [Tooltip("Level of the tool the hand holds (trigger, ramped; 0..1) above which the hand counts as working " +
                 "(the same threshold as the work / rest analysis).")]
        [Range(0.01f, 0.9f)] public float switchToolThreshold = 0.1f;
        [Tooltip("The hand stays on Hand this long after its tool stops, seconds: a shot's recoil and a tool's run-down " +
                 "belong to the tool.")]
        [Range(0f, 2f)] public float switchHoldSec = 0.5f;
        [Tooltip("Cross-fade between Hand and Around when a hand starts or stops working, seconds.")]
        [Range(0f, 1f)] public float switchFadeSec = 0.25f;

        [Header("HapticLens algorithm (the same for every view)")]
        public AnalysisSettings analysis = new AnalysisSettings { resolution = AnalysisResolution.R64, motionFreqHz = 8f };
        public ExtractionSettings extraction = new ExtractionSettings();
        [Tooltip("Envelope range floor 0.1 (HapticLens 0.05): the region signals are small, and with 0.05 a flicker of noise in a " +
                 "quiet scene is stretched to a third of full strength. Real use of a held tool spans 0.1-0.17 in 4 s (P01), so it " +
                 "keeps its full range. The same for every condition.")]
        public SynthesisSettings synthesis = new SynthesisSettings { envelopeRangeFloor = 0.1f };

        [Header("Area compensation (the same for every view)")]
        [Tooltip("The region signal is the mean over the box, so a motion that covers a small part of a big box comes out " +
                 "small (signal = intensity x share of the box it covers). This divides that share back out: 0 = plain " +
                 "mean (off), 1 = intensity only (the box size no longer matters), 0.5 = halfway (square root).")]
        [Range(0f, 1f)] public float areaCompensation = 1f; // P01 pilot: 1 lifts small background events (pile driver 0.05 -> 0.21) with quiet staying ~0.03-0.06
        [Tooltip("Smallest share of the box treated as moving, so a few noisy pixels cannot be blown up: caps the gain at " +
                 "minCoverage^-areaCompensation (0.01 and 0.5 = at most 10 x).")]
        [Range(0.001f, 0.2f)] public float minCoverage = 0.01f;
        [Tooltip("Keyboard: toggles the area compensation (for A/B comparison).")]
        public KeyCode areaToggleKey = KeyCode.C;
        public ComputeShader fftShader;
        public ComputeShader motionShader;

        [Header("Log")]
        public bool recordOnStart = true;
        [Tooltip("Empty = Application.persistentDataPath/HapticLensLogs")]
        public string folder = "";

        [Header("Toast")]
        [Tooltip("Distance of the condition toast in front of the eyes, metres (closer than anything that could hide it).")]
        public float toastDistance = 0.45f;

        /// <summary>The selected region's frame, every analysis frame (what the controllers receive).</summary>
        public event Action<HapticFrame> FrameReady;

        public string LastError { get; private set; }
        public string LogPath { get; private set; }
        /// <summary>Normalised signal of each view at the last frame (-1 = no data).</summary>
        public float[] ViewSignal { get; } = new float[RegionLens.ViewCount];
        public float[] ViewRaw { get; } = new float[RegionLens.ViewCount];
        /// <summary>Share of each view's box the motion covers (participation ratio of the excess motion, 0..1).</summary>
        public float[] ViewCoverage { get; } = new float[RegionLens.ViewCount];
        /// <summary>Eye condition: the held object of each hand is in view (it then vibrates as in Hand).</summary>
        public bool EyeSeesLeft { get; private set; }
        public bool EyeSeesRight { get; private set; }
        public bool AreaCompensated => areaCompensation > 0f && _areaOn;
        bool _areaOn = true;
        /// <summary>Left/right balance of each condition (-1 left .. +1 right) and the amplitude each hand got.</summary>
        public float[] RegionPan { get; } = new float[ConditionCount];
        public float OutLeft { get; private set; }
        public float OutRight { get; private set; }
        /// <summary>Eye: share of the Eye image inside the head's real view at the last frame.</summary>
        public float EyeShare { get; private set; }
        /// <summary>Hand condition per hand: signal and amplitude (0 when the hand holds nothing).</summary>
        public float HandSignalLeft { get; private set; }
        public float HandSignalRight { get; private set; }
        public float HandAmpLeft { get; private set; }
        public float HandAmpRight { get; private set; }
        /// <summary>Signal (combined views) and amplitude (after the envelope) of each region at the last frame.</summary>
        public float[] RegionSignal { get; } = new float[ConditionCount];
        public float[] RegionAmplitude { get; } = new float[ConditionCount];
        /// <summary>Ground truth of the last frame: summed speed / acceleration of the tagged sources per region.</summary>
        public float[] TruthSpeed { get; } = new float[ConditionCount];
        public float[] TruthAccel { get; } = new float[ConditionCount];
        /// <summary>Switch: weight of Hand per hand (0 = Around, 1 = Hand; cross-faded).</summary>
        public float SwitchWeightLeft => _switchW[0];
        public float SwitchWeightRight => _switchW[1];
        readonly float[] _switchW = new float[2];
        readonly double[] _workUntil = { -1, -1 };
        RegionCondition _applied; // the condition Select last applied (the Inspector dropdown changes selected directly)

        sealed class View
        {
            public HapticLensMotionGPU gpu;
            public MotionSignalExtractor extractor;
        }

        sealed class Pending
        {
            public int epoch, remaining;
            public double time;
            public float period;
            public bool failed;
            public float[][] stats;
            public float[] truthSpeed, truthAccel;
            public float headYaw, headPitch;
            public Vector3 handLocal;
            public Vector3 headRight;
            public bool eyeSeesLeft, eyeSeesRight; // the held object of that hand is in the user's view
        }

        View[] _views = new View[0];
        // Envelopes: Eye, Hand left, Hand right, Around (World takes per hand the stronger of Hand and Around).
        const int SynthEye = 0, SynthHandL = 1, SynthHandR = 2, SynthAround = 3, SynthTarget = 4, SynthCount = SynthTarget + RegionLens.TargetCount;
        readonly HapticSignalSynthesizer[] _synth = new HapticSignalSynthesizer[SynthCount];
        CommandBuffer _cmd;
        float _accumulator;
        int _epoch;
        double _lastTruthTime = -1;
        StreamWriter _writer;
        readonly StringBuilder _sb = new StringBuilder(1024);
        TextMesh _toast;
        float _toastUntil;
        bool _bWasDown;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _bAction;
#endif

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int UiLayer = 5;

        float UpdatePeriod => 1f / Mathf.Max(1f, analysis.analysisRateHz);

        void OnEnable()
        {
            if (lens == null) lens = GetComponentInChildren<RegionLens>();
            if (outputs.Count == 0) outputs.AddRange(GetComponentsInChildren<HapticOutputBase>());
            if (fftShader == null) fftShader = Resources.Load<ComputeShader>("HapticLensFFT");
            if (motionShader == null) motionShader = Resources.Load<ComputeShader>("HapticLensMotion");
            for (int c = 0; c < SynthCount; c++) _synth[c] = new HapticSignalSynthesizer();
            _cmd = new CommandBuffer { name = "HapticLens Regions" };
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction = new InputAction("Next region condition", InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
            _bAction.Enable();
#endif
            Rebuild();
            _applied = selected;
            if (recordOnStart && _started) StartRecording(); // re-enabled; the first start is in Start
        }

        bool _started;

        // Recording starts in Start, after SceneManager.sceneLoaded: an experiment can name the log first.
        void Start()
        {
            _started = true;
            if (recordOnStart && _writer == null) StartRecording();
        }

        /// <summary>Experiment: the condition is fixed (B, 1-4 and C do nothing, no toast).</summary>
        [NonSerialized] public bool locked;

        void OnDisable()
        {
            Silence();
            StopRecording();
            foreach (var v in _views) v?.gpu?.Dispose();
            _views = new View[0];
            _cmd?.Release();
            _cmd = null;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _bAction?.Disable();
            _bAction?.Dispose();
            _bAction = null;
#endif
            if (_toast != null) Destroy(_toast.gameObject);
        }

        [ContextMenu("Rebuild Pipeline")]
        public void Rebuild()
        {
            foreach (var v in _views) v?.gpu?.Dispose();
            _views = new View[0];
            LastError = null;
            try
            {
                var views = new View[RegionLens.ViewCount];
                for (int i = 0; i < views.Length; i++)
                    views[i] = new View { gpu = new HapticLensMotionGPU(fftShader, motionShader, analysis), extractor = new MotionSignalExtractor() };
                _views = views;
                if (lens != null) lens.Configure(analysis.Size);
                Debug.Log($"[HapticLens] Region pipeline ready: {RegionLens.ViewCount} views of {analysis.Size}x{analysis.Size}, " +
                          $"{analysis.analysisRateHz:0} Hz, DoG {analysis.motionFreqHz:0.#} Hz, filter delay {_views[0].gpu.FilterDelaySeconds * 1000:0} ms");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError($"[HapticLens] Could not create the region pipeline: {e}");
            }
            _epoch++;
            for (int i = 0; i < ViewSignal.Length; i++) ViewSignal[i] = -1f;
            foreach (var s in _synth) s?.Reset();
        }

        public void Select(RegionCondition c, bool announce = true)
        {
            selected = c;
            _applied = c;
            foreach (var s in _synth) s?.Reset(); // the envelope windows start over with the vibration
            if (announce) ShowToast($"{(int)c + 1}/{ConditionCount}  {c}");
            LogEvent("condition", c.ToString());
        }

        public void Next() => Select((RegionCondition)(((int)selected + 1) % ConditionCount));

        void Update()
        {
            if (locked) { UpdateToast(); return; }
            if (selected != _applied) Select(selected); // picked in the Inspector dropdown during Play
            bool pressed = DesktopInput.KeyDown(cycleKey);
            if (useBButton)
            {
                bool down = BDown();
                if (down && !_bWasDown) pressed = true;
                _bWasDown = down;
            }
            if (pressed) Next();
            for (int c = 0; c < ConditionCount; c++)
                if (DesktopInput.KeyDown(KeyCode.Alpha1 + c)) Select((RegionCondition)c);
            if (DesktopInput.KeyDown(areaToggleKey))
            {
                _areaOn = !_areaOn;
                ShowToast(_areaOn ? $"Area compensation {areaCompensation:0.##}" : "Area compensation off");
                LogEvent("area_compensation", _areaOn ? areaCompensation.ToString("0.##", Inv) : "0");
            }
            UpdateToast();
        }

        /// <summary>
        /// The extractor's signal is the excess motion summed over the box divided by the box's pixel count, i.e.
        /// intensity x coverage, where intensity = sum(c^2) / sum(c) (the excess-weighted mean excess: how strong the
        /// motion is where there is motion) and coverage = sum(c)^2 / (sum(c^2) N) (the share of the box it covers).
        /// Returns the signal with coverage^areaCompensation divided back out.
        /// </summary>
        float CompensateArea(float s, in MotionStats st, MotionSignalExtractor ex, int view)
        {
            float sc = st.roiSumClip, sc2 = st.roiSumClip2, n = st.roiCount;
            float cov = sc > 1e-12f && sc2 > 1e-20f && n >= 1f ? Mathf.Clamp01(sc * sc / (sc2 * n)) : 0f;
            ViewCoverage[view] = cov;
            if (!AreaCompensated || cov <= 0f || !extraction.subtractGlobalAverage || extraction.useAngleExtraction) return s;
            float gain = Mathf.Pow(Mathf.Max(cov, minCoverage), -areaCompensation);
            return Mathf.Clamp01(ex.LastRaw * gain / ex.Range);
        }

        bool BDown()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_bAction != null && _bAction.controls.Count > 0) return _bAction.IsPressed();
#endif
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            return dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool b) && b;
        }

        void LateUpdate()
        {
            if (_views.Length != RegionLens.ViewCount || lens == null) return;

            float period = UpdatePeriod;
            _accumulator += Time.unscaledDeltaTime;
            if (_accumulator < period) return;
            _accumulator = Mathf.Min(_accumulator - period, period);

            double now = Time.realtimeSinceStartupAsDouble;
            var p = new Pending
            {
                epoch = _epoch, time = now, period = period,
                stats = new float[RegionLens.ViewCount][],
                truthSpeed = new float[ConditionCount], truthAccel = new float[ConditionCount],
            };
            lens.UpdateHeld();
            SampleTruth(p, now);

            if (!lens.RenderAll()) return;
            for (int i = 0; i < _views.Length; i++)
            {
                // restart the filters of views whose camera jumped (teleport, recentre, a big head turn) or whose
                // hand took or dropped something
                bool restart = RegionLens.IsHandView(i) ? lens.HeldChanged(RegionLens.HandOf(i))
                             : RegionLens.IsTargetView(i) ? lens.TargetChanged(RegionLens.TargetOf(i))
                             : lens.CubeJumped || (RegionLens.IsEyeView(i) && lens.EyeJumped);
                if (!restart) continue;
                _views[i].gpu.ResetHistory();
                if (RegionLens.IsHandView(i) || RegionLens.IsTargetView(i)) _views[i].extractor.Reset();
            }
            var full = new RectInt(0, 0, lens.Size, lens.Size);
            _cmd.Clear();
            for (int i = 0; i < _views.Length; i++)
            {
                p.stats[i] = new float[MotionStats.FloatCount];
                p.remaining++;
                _views[i].gpu.EnqueueCapture(_cmd, lens.Texture(i), HapticLensLens.SourceIsLinear);
                float normMin = _views[i].extractor.WindowMin;
                _views[i].gpu.EnqueueAnalysis(_cmd, full, normMin, false, 1f, null, null, default, lens.Mask(i), lens.MaskMatrix(i), lens.MaskMatrix2(i));
            }
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                for (int i = 0; i < _views.Length; i++)
                {
                    int view = i;
                    _cmd.RequestAsyncReadback(_views[i].gpu.StatsBuffer, req => OnReadback(req, p, view));
                }
                Graphics.ExecuteCommandBuffer(_cmd);
            }
            else
            {
                Graphics.ExecuteCommandBuffer(_cmd);
                for (int i = 0; i < _views.Length; i++) _views[i].gpu.StatsBuffer.GetData(p.stats[i]);
                Process(p);
            }
        }

        void SampleTruth(Pending p, double now)
        {
            float dt = _lastTruthTime > 0 ? (float)(now - _lastTruthTime) : 0f;
            _lastTruthTime = now;
            Transform body = lens.Body;
            p.eyeSeesLeft = eyeIncludesHeld && lens.heldLeft != null && lens.InEye(lens.HeldCenter(HapticHand.Left));
            p.eyeSeesRight = eyeIncludesHeld && lens.heldRight != null && lens.InEye(lens.HeldCenter(HapticHand.Right));
            foreach (var src in RegionMotionSource.All)
            {
                if (src == null) continue;
                src.Sample(body, dt);
                Vector3 c = src.Center;
                var h = lens.HeldHand(src.transform);
                if (h != HapticHand.None)
                {
                    // Hand: motion inside a held object, in its own frame (carrying or turning it is no motion).
                    src.SampleInFrame(lens.HeldBy(h), dt);
                    Add(p, RegionCondition.Hand, src.FrameSpeed, src.FrameAcceleration);
                    Add(p, RegionCondition.World, src.FrameSpeed, src.FrameAcceleration);
                    foreach (var tc in RegionLens.TargetConditions) Add(p, tc, src.FrameSpeed, src.FrameAcceleration);
                    // Eye: the same, while the held object is in view
                    if (h == HapticHand.Left ? p.eyeSeesLeft : p.eyeSeesRight) Add(p, RegionCondition.Eye, src.FrameSpeed, src.FrameAcceleration);
                }
                else
                {
                    if (lens.InEye(c)) Add(p, RegionCondition.Eye, src.Speed, src.Acceleration);
                    Add(p, RegionCondition.Around, src.Speed, src.Acceleration);
                    Add(p, RegionCondition.World, src.Speed, src.Acceleration);
                    foreach (var tc in RegionLens.TargetConditions)
                        if (lens.InTarget(tc, src.transform)) Add(p, tc, src.Speed, src.Acceleration);
                }
            }
            var head = lens.Head;
            if (head != null)
            {
                Vector3 e = (Quaternion.Inverse(lens.BodyYaw) * head.transform.rotation).eulerAngles;
                p.headYaw = Mathf.DeltaAngle(0f, e.y);
                p.headPitch = Mathf.DeltaAngle(0f, e.x);
            }
            p.handLocal = body.InverseTransformPoint(lens.HandCenter);
            Vector3 hr = head != null ? head.transform.right : body.right;
            hr.y = 0f;
            p.headRight = hr.sqrMagnitude > 1e-6f ? hr.normalized : Vector3.right;
        }

        static void Add(Pending p, RegionCondition r, float speed, float accel)
        {
            p.truthSpeed[(int)r] += speed;
            p.truthAccel[(int)r] += accel;
        }

        void OnReadback(AsyncGPUReadbackRequest req, Pending p, int view)
        {
            if (req.hasError) p.failed = true;
            else
            {
                var data = req.GetData<float>();
                for (int i = 0; i < MotionStats.FloatCount; i++) p.stats[view][i] = data[i];
            }
            if (--p.remaining > 0) return;
            if (p.failed || p.epoch != _epoch || _views.Length == 0) return;
            Process(p);
        }

        void Process(Pending p)
        {
            float eyeSide = 0f, aroundSideW = 0f, aroundSideSum = 0f;
            float handL = 0f, handR = 0f, around = 0f, eyeSig = 0f;
            var target = new float[RegionLens.TargetCount];
            for (int i = 0; i < _views.Length; i++)
            {
                var v = _views[i];
                var stats = MotionStats.FromArray(p.stats[i], v.gpu.PixelCount);
                v.extractor.Process(stats, extraction, p.time, out float s);
                s = CompensateArea(s, stats, v.extractor, i);
                ViewSignal[i] = s;
                ViewRaw[i] = v.extractor.LastRaw;
                if (RegionLens.IsEyeView(i))
                {
                    EyeShare = stats.pixelCount > 0 ? Mathf.Clamp01(stats.roiCount / stats.pixelCount) : 0f;
                    eyeSig = s;
                    eyeSide = Side(i, stats, p.headRight);
                }
                else if (RegionLens.IsHandView(i))
                {
                    if (RegionLens.HandOf(i) == HapticHand.Left) handL = Mathf.Max(handL, s);
                    else handR = Mathf.Max(handR, s);
                }
                else if (RegionLens.IsTargetView(i))
                {
                    target[i - RegionLens.TargetFirst] = s;
                }
                else
                {
                    around = Mathf.Max(around, s);
                    // faces are normalised apart and combined by their maximum: the strongest face leads
                    float w = s * s * s * s;
                    aroundSideW += w;
                    aroundSideSum += w * Side(i, stats, p.headRight);
                }
            }
            if (lens.heldLeft == null) handL = 0f;
            if (lens.heldRight == null) handR = 0f;
            HandSignalLeft = handL;
            HandSignalRight = handR;
            EyeSeesLeft = p.eyeSeesLeft && lens.heldLeft != null;
            EyeSeesRight = p.eyeSeesRight && lens.heldRight != null;
            RegionSignal[(int)RegionCondition.Eye] = Mathf.Max(eyeSig, Mathf.Max(EyeSeesLeft ? handL : 0f, EyeSeesRight ? handR : 0f));
            RegionSignal[(int)RegionCondition.Hand] = Mathf.Max(handL, handR);
            RegionSignal[(int)RegionCondition.Around] = around;
            RegionSignal[(int)RegionCondition.World] = Mathf.Max(around, Mathf.Max(handL, handR));
            for (int t = 0; t < RegionLens.TargetCount; t++)
            {
                if (lens.Target(RegionLens.TargetConditions[t]) == null) target[t] = 0f;
                RegionSignal[(int)RegionLens.TargetConditions[t]] = Mathf.Max(Mathf.Max(handL, handR), target[t]);
            }
            Array.Copy(p.truthSpeed, TruthSpeed, ConditionCount);
            Array.Copy(p.truthAccel, TruthAccel, ConditionCount);

            // Envelopes
            float rate = analysis.analysisRateHz;
            var fEye = _synth[SynthEye].Push(eyeSig, p.time, rate, synthesis);
            var fHandL = _synth[SynthHandL].Push(handL, p.time, rate, synthesis);
            var fHandR = _synth[SynthHandR].Push(handR, p.time, rate, synthesis);
            var fAround = _synth[SynthAround].Push(around, p.time, rate, synthesis);
            var fTarget = new HapticFrame[RegionLens.TargetCount];
            for (int t = 0; t < RegionLens.TargetCount; t++)
            {
                fTarget[t] = _synth[SynthTarget + t].Push(target[t], p.time, rate, synthesis);
                if (lens.Target(RegionLens.TargetConditions[t]) == null) fTarget[t].amplitude = 0f;
            }
            if (lens.heldLeft == null) fHandL.amplitude = 0f;
            if (lens.heldRight == null) fHandR.amplitude = 0f;
            HandAmpLeft = fHandL.amplitude;
            HandAmpRight = fHandR.amplitude;

            // Left/right: Eye and Around from where their motion is (smoothed), Hand from the hand that holds.
            float blend = lateralSmoothing > 0f ? 1f - Mathf.Exp(-p.period / lateralSmoothing) : 1f;
            Smooth(RegionCondition.Eye, eyeSide, blend);
            Smooth(RegionCondition.Around, aroundSideW > 1e-12f ? aroundSideSum / aroundSideW : 0f, blend);
            float k = lateralise ? lateralGain : 0f;
            Split(fEye, RegionPan[(int)RegionCondition.Eye] * k, out var eyeL, out var eyeR);
            Split(fAround, RegionPan[(int)RegionCondition.Around] * k, out var aroundL, out var aroundR);
            // Target conditions: a hand that holds feels what it holds, an empty hand the target, from the side it is on
            var targetL = new HapticFrame[RegionLens.TargetCount];
            var targetR = new HapticFrame[RegionLens.TargetCount];
            for (int t = 0; t < RegionLens.TargetCount; t++)
            {
                var tc = RegionLens.TargetConditions[t];
                Vector3 nd = lens.TargetCenter(tc) - lens.CubeCenter;
                nd.y = 0f;
                Smooth(tc, lens.Target(tc) != null && nd.sqrMagnitude > 1e-6f ? Vector3.Dot(nd.normalized, p.headRight) : 0f, blend);
                Split(fTarget[t], RegionPan[(int)tc] * k, out var tl, out var tr);
                targetL[t] = lens.heldLeft != null ? fHandL : tl;
                targetR[t] = lens.heldRight != null ? fHandR : tr;
            }
            // World: each hand gets the stronger of what it holds and the motion around on its side
            var worldL = fHandL.amplitude >= aroundL.amplitude ? fHandL : aroundL;
            var worldR = fHandR.amplitude >= aroundR.amplitude ? fHandR : aroundR;
            // Eye: the same with what is in view: a held object in view through its Hand frame (as strong as in Hand and
            // World), the rest of the view through the Eye camera
            var seenL = EyeSeesLeft && fHandL.amplitude >= eyeL.amplitude ? fHandL : eyeL;
            var seenR = EyeSeesRight && fHandR.amplitude >= eyeR.amplitude ? fHandR : eyeR;
            // Switch: each hand takes its Hand while its tool runs (and switchHoldSec after), else its Around; cross-faded
            float wL = UpdateSwitch(0, HapticHand.Left, lens.heldLeft != null, p.time, p.period);
            float wR = UpdateSwitch(1, HapticHand.Right, lens.heldRight != null, p.time, p.period);
            var switchL = Mix(aroundL, fHandL, wL);
            var switchR = Mix(aroundR, fHandR, wR);
            int sw = (int)RegionCondition.Switch;
            RegionSignal[sw] = Mathf.Max(Mathf.Lerp(around, handL, wL), Mathf.Lerp(around, handR, wR));
            float wMax = Mathf.Max(wL, wR); // ground truth: the Hand truth while a hand works, else the Around truth
            p.truthSpeed[sw] = Mathf.Lerp(p.truthSpeed[(int)RegionCondition.Around], p.truthSpeed[(int)RegionCondition.Hand], wMax);
            p.truthAccel[sw] = Mathf.Lerp(p.truthAccel[(int)RegionCondition.Around], p.truthAccel[(int)RegionCondition.Hand], wMax);
            TruthSpeed[sw] = p.truthSpeed[sw];
            TruthAccel[sw] = p.truthAccel[sw];

            RegionAmplitude[(int)RegionCondition.Eye] = Mathf.Max(seenL.amplitude, seenR.amplitude);
            RegionAmplitude[(int)RegionCondition.Hand] = Mathf.Max(fHandL.amplitude, fHandR.amplitude);
            RegionAmplitude[(int)RegionCondition.Around] = fAround.amplitude;
            RegionAmplitude[(int)RegionCondition.World] = Mathf.Max(worldL.amplitude, worldR.amplitude);
            RegionAmplitude[sw] = Mathf.Max(switchL.amplitude, switchR.amplitude);
            RegionPan[(int)RegionCondition.Hand] = Balance(fHandL.amplitude, fHandR.amplitude);
            RegionPan[(int)RegionCondition.World] = Balance(worldL.amplitude, worldR.amplitude);
            RegionPan[sw] = Balance(switchL.amplitude, switchR.amplitude);
            for (int t = 0; t < RegionLens.TargetCount; t++)
                RegionAmplitude[(int)RegionLens.TargetConditions[t]] = Mathf.Max(targetL[t].amplitude, targetR[t].amplitude);

            HapticFrame left, right;
            switch (selected)
            {
                case RegionCondition.Eye: left = seenL; right = seenR; break;
                case RegionCondition.Hand: left = fHandL; right = fHandR; break;
                case RegionCondition.Around: left = aroundL; right = aroundR; break;
                case RegionCondition.Switch: left = switchL; right = switchR; break;
                case RegionCondition.World: left = worldL; right = worldR; break;
                default:
                    int ti = RegionLens.TargetIndex(selected);
                    left = ti >= 0 ? targetL[ti] : worldL;
                    right = ti >= 0 ? targetR[ti] : worldR;
                    break;
            }
            double deliver = Time.realtimeSinceStartupAsDouble;
            left.hand = HapticHand.Left;
            right.hand = HapticHand.Right;
            left.captureTime = right.captureTime = p.time;
            left.deliverTime = right.deliverTime = deliver;
            OutLeft = left.amplitude;
            OutRight = right.amplitude;
            foreach (var o in outputs)
                if (o != null && o.isActiveAndEnabled)
                {
                    o.routing = HandRouting.HoldingHand; // each frame goes to its own hand
                    o.SubmitHand(left, p.period);
                    o.SubmitHand(right, p.period);
                }
            var selectedFrame = hand == HapticHand.Left ? left : right;
            LogFrame(p);
            FrameReady?.Invoke(selectedFrame);
        }

        /// <summary>One frame for each hand: pan -1 = all left, +1 = all right (gains clamp at 1, so the near side keeps full strength).</summary>
        static void Split(in HapticFrame f, float pan, out HapticFrame left, out HapticFrame right)
        {
            left = f;
            right = f;
            left.amplitude *= Mathf.Clamp01(1f - pan);
            right.amplitude *= Mathf.Clamp01(1f + pan);
        }

        static float Balance(float l, float r) => l + r > 1e-6f ? (r - l) / (l + r) : 0f;

        /// <summary>Switch: weight of Hand for one hand (0 = Around, 1 = Hand). The hand works while it holds a tool whose
        /// level is above switchToolThreshold, and for switchHoldSec after; the weight moves toward that in switchFadeSec.</summary>
        float UpdateSwitch(int i, HapticHand h, bool holds, double now, float dt)
        {
            if (holds && ToolLevel(h) > switchToolThreshold) _workUntil[i] = now + switchHoldSec;
            bool working = holds && now <= _workUntil[i];
            if (!holds) _workUntil[i] = -1;
            float step = switchFadeSec > 0f ? dt / switchFadeSec : 1f;
            _switchW[i] = Mathf.MoveTowards(_switchW[i], working ? 1f : 0f, step);
            return _switchW[i];
        }

        /// <summary>Cross-fade of two frames of one hand: amplitude, envelope and signal blended, the rest from the
        /// stronger side of the blend.</summary>
        static HapticFrame Mix(in HapticFrame around, in HapticFrame hand, float w)
        {
            if (w <= 0f) return around;
            if (w >= 1f) return hand;
            var f = w >= 0.5f ? hand : around;
            f.amplitude = Mathf.Lerp(around.amplitude, hand.amplitude, w);
            f.envelope = Mathf.Lerp(around.envelope, hand.envelope, w);
            f.signal = Mathf.Lerp(around.signal, hand.signal, w);
            f.active = around.active || hand.active;
            return f;
        }

        void Smooth(RegionCondition c, float target, float a) => RegionPan[(int)c] = Mathf.Lerp(RegionPan[(int)c], target, a);

        /// <summary>Which side of the head the motion of view i is on (-1 left .. +1 right; 0 = none or straight ahead /
        /// behind), from the excess-weighted centre of the motion in the image.</summary>
        float Side(int i, in MotionStats s, Vector3 headRight)
        {
            if (s.roiSumClip <= 1e-9f || RegionLens.IsHandView(i)) return 0f;
            int img = RegionLens.Source(i);
            float t = lens.ImageTanHalf(img);
            var local = new Vector3(s.roiSumClipX / s.roiSumClip * t, s.roiSumClipY / s.roiSumClip * t, 1f);
            Vector3 dir = (lens.ImageRotation(img) * local).normalized;
            return Mathf.Clamp(Vector3.Dot(dir, headRight), -1f, 1f);
        }

        void Silence()
        {
            foreach (var o in outputs)
                if (o != null) o.Silence();
        }

        // ------------------------------------------------------------------ log

        [ContextMenu("Start Recording")]
        public void StartRecording()
        {
            StopRecording();
            string dir = string.IsNullOrEmpty(folder) ? Path.Combine(Application.persistentDataPath, "HapticLensLogs") : folder;
            Directory.CreateDirectory(dir);
            string safe = scenarioName;
            foreach (char ch in Path.GetInvalidFileNameChars()) safe = safe.Replace(ch, '_');
            LogPath = Path.Combine(dir, $"regions_{safe.Replace(' ', '_')}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _writer = new StreamWriter(LogPath, false, new UTF8Encoding(false), 1 << 16);
            _sb.Clear().Append("time,scene_time,scenario,event,selected");
            foreach (var r in Enum.GetNames(typeof(RegionCondition))) _sb.Append(",sig_").Append(r.ToLowerInvariant());
            foreach (var r in Enum.GetNames(typeof(RegionCondition))) _sb.Append(",amp_").Append(r.ToLowerInvariant());
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(",view_").Append(RegionLens.ViewName(i).ToLowerInvariant());
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(",raw_").Append(RegionLens.ViewName(i).ToLowerInvariant());
            foreach (var r in Enum.GetNames(typeof(RegionCondition))) _sb.Append(",gt_speed_").Append(r.ToLowerInvariant());
            foreach (var r in Enum.GetNames(typeof(RegionCondition))) _sb.Append(",gt_accel_").Append(r.ToLowerInvariant());
            _sb.Append(",head_yaw,head_pitch,hand_x,hand_y,hand_z");
            foreach (var r in Enum.GetNames(typeof(RegionCondition))) _sb.Append(",pan_").Append(r.ToLowerInvariant());
            _sb.Append(",out_left,out_right,sig_hand_left,sig_hand_right,amp_hand_left,amp_hand_right,eye_share,held_left,held_right,area_comp,eye_sees_left,eye_sees_right,work_phase,tool_left,tool_right,trig_left,trig_right");
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(",cov_").Append(RegionLens.ViewName(i).ToLowerInvariant());
            _sb.Append(",switch_w_left,switch_w_right");
            foreach (var tc in RegionLens.TargetConditions) _sb.Append(",target_").Append(tc.ToString().ToLowerInvariant()).Append(",target_dist_").Append(tc.ToString().ToLowerInvariant());
            _writer.WriteLine(_sb.ToString());
            Debug.Log($"[HapticLens] Region log: {LogPath}");
        }

        [ContextMenu("Stop Recording")]
        public void StopRecording()
        {
            _writer?.Flush();
            _writer?.Dispose();
            _writer = null;
        }

        void LogEvent(string kind, string value)
        {
            if (_writer == null) return;
            _sb.Clear().Append(F(Time.realtimeSinceStartupAsDouble)).Append(',').Append(F(Time.timeSinceLevelLoad)).Append(',')
               .Append(scenarioName).Append(',').Append(kind).Append(':').Append(value).Append(',').Append(selected);
            _writer.WriteLine(_sb.ToString());
        }

        void LogFrame(Pending p)
        {
            if (_writer == null) return;
            _sb.Clear().Append(F(p.time)).Append(',').Append(F(Time.timeSinceLevelLoad)).Append(',').Append(scenarioName).Append(",,").Append(selected);
            for (int c = 0; c < ConditionCount; c++) _sb.Append(',').Append(F(RegionSignal[c]));
            for (int c = 0; c < ConditionCount; c++) _sb.Append(',').Append(F(RegionAmplitude[c]));
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(',').Append(F(ViewSignal[i]));
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(',').Append(F(ViewRaw[i]));
            for (int c = 0; c < ConditionCount; c++) _sb.Append(',').Append(F(p.truthSpeed[c]));
            for (int c = 0; c < ConditionCount; c++) _sb.Append(',').Append(F(p.truthAccel[c]));
            _sb.Append(',').Append(F(p.headYaw)).Append(',').Append(F(p.headPitch))
               .Append(',').Append(F(p.handLocal.x)).Append(',').Append(F(p.handLocal.y)).Append(',').Append(F(p.handLocal.z));
            for (int c = 0; c < ConditionCount; c++) _sb.Append(',').Append(F(RegionPan[c]));
            _sb.Append(',').Append(F(OutLeft)).Append(',').Append(F(OutRight))
               .Append(',').Append(F(HandSignalLeft)).Append(',').Append(F(HandSignalRight))
               .Append(',').Append(F(HandAmpLeft)).Append(',').Append(F(HandAmpRight)).Append(',').Append(F(EyeShare))
               .Append(',').Append(Csv(lens.heldLeft)).Append(',').Append(Csv(lens.heldRight))
               .Append(',').Append(F(AreaCompensated ? areaCompensation : 0f))
               .Append(',').Append(EyeSeesLeft ? 1 : 0).Append(',').Append(EyeSeesRight ? 1 : 0)
               .Append(',').Append(RegionWorkCue.Phase)
               .Append(',').Append(F(ToolLevel(HapticHand.Left))).Append(',').Append(F(ToolLevel(HapticHand.Right)))
               .Append(',').Append(F(RawTrigger(HapticHand.Left))).Append(',').Append(F(RawTrigger(HapticHand.Right)));
            for (int i = 0; i < RegionLens.ViewCount; i++) _sb.Append(',').Append(F(ViewCoverage[i]));
            _sb.Append(',').Append(F(_switchW[0])).Append(',').Append(F(_switchW[1]));
            foreach (var tc in RegionLens.TargetConditions)
            {
                var tt = lens.Target(tc);
                _sb.Append(',').Append(tt != null ? tt.name : "").Append(',').Append(F(tt != null ? lens.TargetDistance(tc) : 0f));
            }
            _writer.WriteLine(_sb.ToString());
        }

        /// <summary>Running level (0..1) of the tool the hand holds, 0 when it holds none.</summary>
        float ToolLevel(HapticHand h)
        {
            var g = HeldGrabbable(h);
            return g != null && g.Activation != null ? g.Activation.Level : 0f;
        }

        /// <summary>The trigger as pulled on the tool the hand holds (also while the work cue stops the tool).</summary>
        float RawTrigger(HapticHand h)
        {
            var g = HeldGrabbable(h);
            return g != null ? g.RawTrigger : 0f;
        }

        RegionGrabbable HeldGrabbable(HapticHand h)
        {
            var t = lens != null ? lens.HeldBy(h) : null;
            return t != null ? t.GetComponentInParent<RegionGrabbable>() : null;
        }

        static string F(double v) => v.ToString("0.#####", Inv);
        static string Csv(Transform t) => t == null ? "" : t.name.Replace(',', ' ');

        // ------------------------------------------------------------------ toast (UI layer: never seen by the lens; the panel is RegionVRPanel)

        TextMesh MakeText(string name, float size, Color color)
        {
            var go = new GameObject(name) { layer = UiLayer };
            var tm = go.AddComponent<TextMesh>();
            tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Left;
            tm.color = color;
            tm.richText = true;
            return tm;
        }

        void ShowToast(string text)
        {
            if (_toast == null) _toast = MakeText("[Region Toast]", 0.0022f, new Color(1f, 0.85f, 0.2f));
            _toast.alignment = TextAlignment.Center;
            _toast.text = text;
            _toast.gameObject.SetActive(true);
            _toastUntil = Time.unscaledTime + 1.6f;
            UpdateToast();
        }

        void UpdateToast()
        {
            if (_toast == null || !_toast.gameObject.activeSelf) return;
            if (Time.unscaledTime > _toastUntil) { _toast.gameObject.SetActive(false); return; }
            var head = lens != null ? lens.Head : Camera.main;
            if (head == null) return;
            var t = head.transform;
            float d = Mathf.Max(0.2f, toastDistance);
            _toast.transform.SetPositionAndRotation(t.position + t.forward * d + t.up * (0.1f * d), t.rotation);
            _toast.characterSize = 0.0022f * d / 0.8f;
        }
    }
}
