using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens
{
    /// <summary>One analysis frame of <see cref="EventStudyHaptics"/>.</summary>
    public struct EventHapticsSample
    {
        public double time, sceneTime; // real time for analysis, Unity time for comparison with the rig
        public float sigHand, sigEnv;   // normalised phase signal of each view
        public float rawHand, rawEnv;   // before the per-view normalisation
        public float ampHand, ampEnv;   // after the envelope
        public float gateHand, gateEnv; // 0 / 1 (what the condition delivers)
        public float output;            // what the right controller (the tool hand) got
        public float outputLeft;        // what the left controller got (impact only with envToLeftHand)
        public float frequencyHz;
        public double latencyMs;        // capture to software submission, excludes kernel and hardware
        public float filterDelayMs;
        public float mixBeforeClamp;
        public bool clipped;
    }

    public enum EventHapticsCombine { Sum, Max }

    /// <summary>
    /// Study 1 vibration, phase-based as everywhere in HapticLens. Two views, each a camera of its own that renders one
    /// layer only, so nothing else in the scene can leak into it:
    /// <list type="bullet">
    /// <item>Hand: the power tool in the right hand (layer <see cref="handLayer"/>), the camera fixed to the tool, as in
    /// the Hand region: carrying or turning the tool is no motion, only its motor moves in the image.</item>
    /// <item>Environment: the vibrating plate (older pilots include the apparatus on eventLayer), the camera fixed to the
    /// rig, so the impact looks the same in front and behind, on the bench and on the stand.</item>
    /// </list>
    /// Experiments 1 and 2 extract phase acceleration and an envelope from each view every frame.
    /// The only manipulation is whether to include the plate signal for the entire trial.
    /// Right = gain * (tool + On * plate). Left = gain * On * plate.
    /// An idle tool and a stationary plate give zero naturally. No event times enter the renderer.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class EventStudyHaptics : MonoBehaviour
    {
        [Header("Views")]
        [Tooltip("Pose of the hand camera (child of the tool).")]
        public Transform handView;
        [Tooltip("Pose of the environment camera (child of the impact rig).")]
        public Transform eventView;
        [Range(0, 31)] public int handLayer = 30;
        [Range(0, 31)] public int eventLayer = 29;
        [Range(10f, 120f)] public float handFov = 50f;
        [Range(10f, 120f)] public float eventFov = 50f;
        public Color background = Color.black;

        [Header("HapticLens algorithm (the same for both views)")]
        public AnalysisSettings analysis = new AnalysisSettings { resolution = AnalysisResolution.R64, motionFreqHz = 8f, accelKernel = AccelKernel.SecondDifference };
        public ExtractionSettings extraction = new ExtractionSettings();
        public SynthesisSettings synthesis = new SynthesisSettings { envelopeRangeFloor = 0.1f };
        public ComputeShader fftShader;
        public ComputeShader motionShader;

        [Header("Latency")]
        [Tooltip("Analyse every rendered frame (at the display rate) instead of at analysisRateHz: no waiting for the next " +
                 "analysis tick, and the temporal kernel runs at the headset's rate.")]
        public bool everyFrame = true;
        [Tooltip("Read the statistics back in the same frame (waits for the GPU, about 1 ms at 64 x 64) instead of " +
                 "asynchronously (1 to 3 frames later).")]
        public bool immediateReadback = true;

        [Header("Output")]
        public List<HapticOutputBase> outputs = new List<HapticOutputBase>();
        [Tooltip("Controllers that vibrate (pilot: the right hand only, where the tool is).")]
        public bool rightHandOutput = true, leftHandOutput = false;
        [Tooltip("The left controller also gets the environment (impact) vibration, without the tool's: g gate_env amp_env.")]
        public bool envToLeftHand = true;
        [Tooltip("Sum: g (hand + environment), clipped at 1 (the design's formula). Max: the larger of the two.")]
        public EventHapticsCombine combine = EventHapticsCombine.Sum;
        [Tooltip("Common gain g, the same in every condition (set once per participant in the calibration).")]
        [Range(0f, 2f)] public float gain = 1f;

        [Header("Gates (set by the experiment per trial)")]
        [Range(0f, 1f)] public float gateHand = 1f;
        [Range(0f, 1f)] public float gateEnv = 1f;

        /// <summary>Experiments 1 and 2 use a fixed plate ROI. Older pilots include the apparatus.</summary>
        public bool PlateOnly { get; set; }

        public event Action<EventHapticsSample> Sampled;
        public EventHapticsSample Last { get; private set; }
        public string LastError { get; private set; }
        /// <summary>Delay of the temporal kernel, ms (SecondDifference: one analysis frame).</summary>
        public double FilterDelayMs => _views[0] == null ? 0.0 :
            analysis.algorithm == MotionAlgorithm.AccelerationPhase && RateHz > 0f
                ? TemporalKernels.DoGDelaySeconds(_views[0].gpu.KernelLength, RateHz) * 1000.0
                : _views[0].gpu.FilterDelaySeconds * 1000.0;
        /// <summary>Analysis rate in use (the display rate with everyFrame).</summary>
        public float RateHz { get; private set; }
        public RenderTexture HandImage => _rt[0];
        public RenderTexture EventImage => _rt[1];

        sealed class View
        {
            public HapticLensMotionGPU gpu;
            public MotionSignalExtractor extractor;
            public HapticSignalSynthesizer synth;
        }

        sealed class Pending
        {
            public int epoch, remaining;
            public double time, sceneTime;
            public float period, rate, handGate, envGate, gain, filterDelayMs;
            public EventHapticsCombine combine;
            public bool failed;
            public readonly float[][] stats = { new float[MotionStats.FloatCount], new float[MotionStats.FloatCount] };
        }

        readonly Pending _immediate = new Pending();
        readonly HapticFrame[] _frames = new HapticFrame[2];
        readonly View[] _views = new View[2];
        readonly RenderTexture[] _rt = new RenderTexture[2];
        Camera _cam;
        CommandBuffer _cmd;
        float _accumulator, _frameDt;
        int _epoch;
        bool _ready;

        float Period => 1f / Mathf.Max(1f, analysis.analysisRateHz);

        void OnEnable()
        {
            if (fftShader == null) fftShader = Resources.Load<ComputeShader>("HapticLensFFT");
            if (motionShader == null) motionShader = Resources.Load<ComputeShader>("HapticLensMotion");
            if (outputs.Count == 0) outputs.AddRange(GetComponentsInChildren<HapticOutputBase>());
            _cmd = new CommandBuffer { name = "HapticLens Event Study" };
            Build();
        }

        void OnDisable()
        {
            Silence();
            for (int i = 0; i < 2; i++)
            {
                _views[i]?.gpu?.Dispose();
                _views[i] = null;
                if (_rt[i] != null) { _rt[i].Release(); Destroy(_rt[i]); _rt[i] = null; }
            }
            _cmd?.Release();
            _cmd = null;
            if (_cam != null) Destroy(_cam.gameObject);
            _ready = false;
        }

        /// <summary>Refresh rate of the headset (0 without one).</summary>
        static float DisplayRate()
        {
            var displays = new List<UnityEngine.XR.XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays)
                if (d.running && d.TryGetDisplayRefreshRate(out float hz) && hz > 1f) return hz;
            return 0f;
        }

        void Build()
        {
            LastError = null;
            try
            {
                if (everyFrame)
                {
                    float hz = DisplayRate();
                    if (hz <= 0f) hz = (float)Screen.currentResolution.refreshRateRatio.value;
                    if (hz > 1f) analysis.analysisRateHz = Mathf.Clamp(hz, 15f, 120f);
                }
                RateHz = analysis.analysisRateHz;
                for (int i = 0; i < 2; i++)
                    _views[i] = new View
                    {
                        gpu = new HapticLensMotionGPU(fftShader, motionShader, analysis),
                        extractor = new MotionSignalExtractor(),
                        synth = new HapticSignalSynthesizer(),
                    };
                int n = analysis.Size;
                for (int i = 0; i < 2; i++)
                {
                    _rt[i] = new RenderTexture(n, n, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                    {
                        name = i == 0 ? "Event Study Hand View" : "Event Study Environment View",
                        antiAliasing = 1,
                        filterMode = FilterMode.Point,
                    };
                    _rt[i].Create();
                }
                var go = new GameObject("Event Study Lens Camera") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                _cam = go.AddComponent<Camera>();
                _cam.enabled = false;
                _cam.stereoTargetEye = StereoTargetEyeMask.None;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.allowMSAA = false;
                _cam.allowHDR = false;
                _cam.useOcclusionCulling = false;
                _cam.aspect = 1f;
                _cam.nearClipPlane = 0.02f;
                _cam.farClipPlane = 10f;
                _ready = true;
                Debug.Log($"[HapticLens] Event study pipeline: 2 views of {n}x{n}, {analysis.analysisRateHz:0} Hz{(everyFrame ? " (every frame)" : "")}, kernel {analysis.accelKernel}, " +
                          $"readback {(immediateReadback ? "immediate" : "async")}, filter delay {_views[0].gpu.FilterDelaySeconds * 1000:0} ms");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError($"[HapticLens] Could not create the event study pipeline: {e}");
            }
        }

        /// <summary>Start of a trial: filters, normalisation windows and envelopes start over, so every trial begins from
        /// the same state.</summary>
        public void ResetSignals()
        {
            foreach (var v in _views)
            {
                if (v == null) continue;
                v.gpu.ResetHistory();
                v.extractor.Reset();
                v.synth.Reset();
            }
            Silence();
        }

        public void Silence()
        {
            _epoch++; // never submit a pending frame after a reset, abort or end of trial
            foreach (var o in outputs)
                if (o != null) o.Silence();
        }

        void LateUpdate()
        {
            if (!_ready || handView == null || eventView == null) return;
            float period;
            if (everyFrame)
            {
                // the period of this frame (smoothed: the impulse length and the carrier derivative use it)
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 1f / 144f, 1f / 15f);
                _frameDt = _frameDt <= 0f ? dt : Mathf.Lerp(_frameDt, dt, 0.1f);
                period = _frameDt;
                RateHz = 1f / period;
            }
            else
            {
                period = Period;
                _accumulator += Time.unscaledDeltaTime;
                if (_accumulator < period) return;
                _accumulator = Mathf.Min(_accumulator - period, period);
            }

            // The gates are trial constants. Keep the settings from the captured frame.
            bool deferred = !immediateReadback && SystemInfo.supportsAsyncGPUReadback;
            var p = deferred ? new Pending() : _immediate;
            p.time = Time.realtimeSinceStartupAsDouble;
            p.sceneTime = Time.timeAsDouble;
            p.epoch = _epoch;
            p.remaining = 2;
            p.period = period;
            p.rate = 1f / period;
            p.filterDelayMs = (float)FilterDelayMs;
            p.gain = gain;
            p.combine = combine;
            p.handGate = gateHand;
            p.envGate = gateEnv;
            _cam.backgroundColor = background;
            Draw(0, handView, handFov, 1 << handLayer);
            int plateMask = 1 << EventStudyRig.PlateLayer;
            Draw(1, eventView, eventFov, PlateOnly ? plateMask : plateMask | (1 << eventLayer));

            var full = new RectInt(0, 0, analysis.Size, analysis.Size);
            _cmd.Clear();
            for (int i = 0; i < 2; i++)
            {
                _views[i].gpu.EnqueueCapture(_cmd, _rt[i], HapticLensLens.SourceIsLinear);
                _views[i].gpu.EnqueueAnalysis(_cmd, full, _views[i].extractor.WindowMin, false, 1f);
            }
            if (deferred)
            {
                for (int i = 0; i < 2; i++)
                {
                    int view = i;
                    _cmd.RequestAsyncReadback(_views[i].gpu.StatsBuffer, req => OnReadback(req, p, view));
                }
                Graphics.ExecuteCommandBuffer(_cmd);
            }
            else
            {
                Graphics.ExecuteCommandBuffer(_cmd);
                for (int i = 0; i < 2; i++) _views[i].gpu.StatsBuffer.GetData(p.stats[i]);
                Process(p);
            }
        }

        void Draw(int i, Transform pose, float fov, int mask)
        {
            _cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
            _cam.fieldOfView = fov;
            _cam.cullingMask = mask;
            _cam.targetTexture = _rt[i];
            _cam.Render();
            _cam.targetTexture = null;
        }

        void OnReadback(AsyncGPUReadbackRequest req, Pending p, int view)
        {
            if (req.hasError) p.failed = true;
            else
            {
                var data = req.GetData<float>();
                for (int k = 0; k < MotionStats.FloatCount; k++) p.stats[view][k] = data[k];
            }
            if (--p.remaining > 0) return;
            if (p.failed || p.epoch != _epoch || !_ready) return;
            Process(p);
        }

        void Process(Pending p)
        {
            var frames = _frames;
            float rate = p.rate;
            for (int i = 0; i < 2; i++)
            {
                var v = _views[i];
                var stats = MotionStats.FromArray(p.stats[i], v.gpu.PixelCount);
                v.extractor.Process(stats, extraction, p.time, out var signal);
                frames[i] = v.synth.Push(signal, p.time, rate, synthesis);
            }
            float hand = p.handGate * frames[0].amplitude, env = p.envGate * frames[1].amplitude;
            float mixed = p.gain * (p.combine == EventHapticsCombine.Sum ? hand + env : Mathf.Max(hand, env));
            float outAmp = Mathf.Clamp01(mixed);
            float outLeft = leftHandOutput ? outAmp : envToLeftHand ? Mathf.Clamp01(p.gain * env) : 0f;
            // carrier: from the stronger delivered term (the same rule as the region conditions)
            var lead = hand >= env ? frames[0] : frames[1];

            double deliver = Time.realtimeSinceStartupAsDouble;
            var f = lead;
            f.active = true;
            f.amplitude = outAmp;
            f.captureTime = p.time;
            f.deliverTime = deliver;
            foreach (var o in outputs)
            {
                if (o == null || !o.isActiveAndEnabled) continue;
                o.routing = HandRouting.HoldingHand; // each frame goes to the hand it names
                f.hand = HapticHand.Left;
                if (leftHandOutput) o.SubmitHand(f, p.period);
                else if (envToLeftHand)
                {
                    var fl = frames[1];
                    fl.active = true;
                    fl.amplitude = outLeft;
                    fl.captureTime = p.time;
                    fl.deliverTime = deliver;
                    fl.hand = HapticHand.Left;
                    o.SubmitHand(fl, p.period);
                }
                f.hand = HapticHand.Right;
                if (rightHandOutput) o.SubmitHand(f, p.period);
            }

            var s = new EventHapticsSample
            {
                time = p.time,
                sceneTime = p.sceneTime,
                sigHand = frames[0].signal, sigEnv = frames[1].signal,
                rawHand = _views[0].extractor.LastRaw, rawEnv = _views[1].extractor.LastRaw,
                ampHand = frames[0].amplitude, ampEnv = frames[1].amplitude,
                gateHand = p.handGate, gateEnv = p.envGate,
                output = rightHandOutput ? outAmp : 0f,
                outputLeft = outLeft,
                mixBeforeClamp = mixed,
                clipped = mixed > 1f,
                filterDelayMs = p.filterDelayMs,
                frequencyHz = lead.frequencyHz,
                latencyMs = (deliver - p.time) * 1000.0,
            };
            Last = s;
            Sampled?.Invoke(s);
        }
    }
}
