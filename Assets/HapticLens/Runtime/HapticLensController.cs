using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens
{
    /// <summary>
    /// Real-time HapticLens for held objects.
    /// Every analysis tick: the lens camera renders the held object -> GPU phase-based motion analysis ->
    /// region statistics (async readback) -> signal_at_coords -> envelope + carrier frequency -> outputs.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class HapticLensController : MonoBehaviour
    {
        [Header("Scene")]
        public HeldObjectTracker tracker;
        public HapticLensLens lens;
        [Tooltip("Outputs that receive every frame. Empty = all HapticOutputBase components under this object.")]
        public List<HapticOutputBase> outputs = new List<HapticOutputBase>();
        public HapticLensRecorder recorder;

        [Header("Pipeline")]
        [Tooltip("Baseline = the first version (every HapticLens frame goes to the outputs). GatedHybrid = engine hooks " +
                 "gate the vibration and give its onset, the HapticLens curve of a hand camera gives its tail " +
                 "(see HapticHybridSynth). Switch back to Baseline at any time, also in play mode.")]
        public HapticPipelineMode mode = HapticPipelineMode.GatedHybrid;
        [Tooltip("GatedHybrid only: hand camera and feature pass overrides of the analysis settings below.")]
        public HandCameraSettings handCamera = new HandCameraSettings();

        [Header("HapticLens algorithm")]
        public AnalysisSettings analysis = new AnalysisSettings();
        public ExtractionSettings extraction = new ExtractionSettings();
        public SynthesisSettings synthesis = new SynthesisSettings();

        [Header("Runtime")]
        [Tooltip("Keep analysing the last object after it is released (for debugging).")]
        public bool analyseWhenNotHeld = false;
        [Tooltip("Write the motion-field visualisation texture.")]
        public bool visualize = true;
        [Tooltip("Scale of the visualisation (1 / motion magnitude shown as full brightness).")]
        public float visualizationScale = 0.5f;

        [Header("Shaders (empty = loaded from Resources)")]
        public ComputeShader fftShader;
        public ComputeShader motionShader;

        public HapticLensMotionGPU Pipeline => _gpu;
        public HapticLensTarget ActiveTarget => _target;
        public HapticHand ActiveHand => _hand;
        public HapticFrame LastFrame { get; private set; }
        public MotionStats LastStats { get; private set; }
        public RectInt LastRoi { get; private set; }
        public float LastLatencyMs { get; private set; }
        public MotionSignalExtractor Extractor => _extractor;
        public float UpdatePeriod => 1f / Mathf.Max(1f, analysis.analysisRateHz);
        public bool IsBaseline => mode == HapticPipelineMode.Baseline;
        /// <summary>Analysis settings in use: <see cref="analysis"/> in Baseline, with the hand-camera overrides in GatedHybrid.</summary>
        public AnalysisSettings EffectiveAnalysis
        {
            get
            {
                if (IsBaseline) return analysis;
                var a = analysis.Clone();
                a.resolution = handCamera.resolution;
                a.motionFreqHz = handCamera.motionFreqHz;
                return a;
            }
        }
        /// <summary>Time from a moment on screen to its haptic frame: temporal-filter delay + measured readback latency.</summary>
        public float PipelineDelaySeconds => (_gpu != null ? (float)_gpu.FilterDelaySeconds : 0f) + LastLatencyMs * 0.001f;
        public string LastError { get; private set; }

        /// <summary>Raised on the main thread for every synthesised frame.</summary>
        public event Action<HapticFrame> FrameReady;

        HapticLensMotionGPU _gpu;
        CommandBuffer _cmd;
        readonly MotionSignalExtractor _extractor = new MotionSignalExtractor();
        readonly HapticSignalSynthesizer _synth = new HapticSignalSynthesizer();
        HapticLensTarget _target;
        HapticHand _hand;
        float _accumulator;
        int _tick;
        int _epoch;
        HapticPipelineMode _lastMode;
        float[] _statsScratch = new float[16];
        string _configKey;

        void OnEnable()
        {
            if (tracker == null) tracker = GetComponentInChildren<HeldObjectTracker>() ?? FindAnyObjectByType<HeldObjectTracker>();
            if (lens == null) lens = GetComponentInChildren<HapticLensLens>();
            if (outputs.Count == 0) outputs.AddRange(GetComponentsInChildren<HapticOutputBase>());
            if (recorder == null) recorder = GetComponentInChildren<HapticLensRecorder>();
            if (fftShader == null) fftShader = Resources.Load<ComputeShader>("HapticLensFFT");
            if (motionShader == null) motionShader = Resources.Load<ComputeShader>("HapticLensMotion");
            _cmd = new CommandBuffer { name = "HapticLens" };
            _lastMode = mode;
            Rebuild();
        }

        void OnDisable()
        {
            SilenceAll();
            _gpu?.Dispose();
            _gpu = null;
            _cmd?.Release();
            _cmd = null;
            _configKey = null;
        }

        /// <summary>Re-creates the GPU pipeline (call after changing analysis settings at runtime).</summary>
        [ContextMenu("Rebuild Pipeline")]
        public void Rebuild()
        {
            _gpu?.Dispose();
            _gpu = null;
            LastError = null;
            try
            {
                var a = EffectiveAnalysis;
                _gpu = new HapticLensMotionGPU(fftShader, motionShader, a);
                if (lens != null) lens.Configure(a.Size);
                _configKey = ConfigKey();
                Debug.Log($"[HapticLens] Pipeline ready ({mode}): {a.Size}x{a.Size}, {_gpu.Pyramid.NumLevels} levels x " +
                          $"{_gpu.Pyramid.Orientations} orientations, {a.algorithm}, {a.analysisRateHz:0} Hz, " +
                          $"filter delay {_gpu.FilterDelaySeconds * 1000:0} ms, GPU memory {_gpu.GpuBytes / (1024f * 1024f):0.0} MB");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError($"[HapticLens] Could not create the pipeline: {e}");
            }
            ResetState();
        }

        string ConfigKey() =>
            $"{mode}|{handCamera.resolution}|{handCamera.motionFreqHz}|{analysis.resolution}|{analysis.pyramid}|{analysis.algorithm}|{analysis.analysisRateHz}|{analysis.motionFreqHz}|" +
            $"{analysis.phaseBoundPerc}|{analysis.includeFinestLevelQuirk}|{analysis.linearLowHz}|{analysis.linearHighHz}|" +
            $"{analysis.referencePhaseUnwrap}|{analysis.amplitudeMask}";

        void ResetState()
        {
            _epoch++;
            _gpu?.ResetHistory();
            _extractor.Reset();
            _synth.Reset();
            _accumulator = 0f;
        }

        /// <summary>
        /// Records the noise floor: hold the object still (or keep the scene static) for a few seconds.
        /// Sets extraction.minMotionRange to the peak motion observed.
        /// </summary>
        [ContextMenu("Calibrate Noise Floor (3 s)")]
        public void CalibrateNoiseFloor() => CalibrateNoiseFloor(3f);

        public void CalibrateNoiseFloor(float seconds)
        {
            _extractor.BeginCalibration(Time.realtimeSinceStartupAsDouble, seconds);
            Debug.Log($"[HapticLens] Calibrating noise floor for {seconds:0.0} s - keep the held object still.");
        }

        void LateUpdate()
        {
            if (_configKey != null && _configKey != ConfigKey()) Rebuild();
            if (_gpu == null || lens == null || tracker == null) return;

            HapticLensTarget current = tracker.Current;
            HapticHand hand = tracker.CurrentHand;
            if (current == null && analyseWhenNotHeld && _target != null) { current = _target; hand = _hand; }

            if (_lastMode != mode)
            {
                _lastMode = mode;
                SilenceAll(); // the other path owns the outputs from now on
            }

            if (current != _target || hand != _hand)
            {
                bool hadTarget = _target != null;
                _target = current;
                _hand = hand;
                lens.ResetFraming();
                ResetState();
                recorder?.LogEvent(current != null ? "target" : "release", current != null ? current.displayName : "", hand);
                if (current == null && hadTarget) SilenceAll();
            }
            if (_target == null) return;

            float period = UpdatePeriod;
            _accumulator += Time.unscaledDeltaTime;
            if (_accumulator < period) return;
            _accumulator = Mathf.Min(_accumulator - period, period);

            bool rendered = IsBaseline
                ? lens.RenderTarget(_target, extraction.roiSource, out RectInt roi)
                : lens.RenderTarget(_target, extraction.roiSource, out roi, handCamera.lensMode, handCamera.handRegionRadius);
            if (lens.FramingJumped) _gpu.ResetHistory(); // WorldFixed camera just froze: restart the temporal filters
            if (!rendered)
            {
                Deliver(HapticFrame.Silent(_hand), period);
                return;
            }
            LastRoi = roi;

            _cmd.Clear();
            _gpu.EnqueueCapture(_cmd, lens.Texture, HapticLensLens.SourceIsLinear);
            _gpu.EnqueueAnalysis(_cmd, roi, _extractor.WindowMin, visualize, visualizationScale);

            int tick = ++_tick;
            int epoch = _epoch;
            double captureTime = Time.realtimeSinceStartupAsDouble;
            HapticHand frameHand = _hand;

            if (SystemInfo.supportsAsyncGPUReadback)
            {
                _cmd.RequestAsyncReadback(_gpu.StatsBuffer, req => OnReadback(req, tick, epoch, captureTime, frameHand, period));
                Graphics.ExecuteCommandBuffer(_cmd);
            }
            else
            {
                Graphics.ExecuteCommandBuffer(_cmd);
                _gpu.StatsBuffer.GetData(_statsScratch);
                Process(_statsScratch, tick, captureTime, frameHand, period);
            }
        }

        void OnReadback(AsyncGPUReadbackRequest req, int tick, int epoch, double captureTime, HapticHand hand, float period)
        {
            if (req.hasError || epoch != _epoch || _gpu == null) return;
            var data = req.GetData<float>();
            for (int i = 0; i < MotionStats.FloatCount; i++) _statsScratch[i] = data[i];
            Process(_statsScratch, tick, captureTime, hand, period);
        }

        void Process(float[] raw, int tick, double captureTime, HapticHand hand, float period)
        {
            var stats = MotionStats.FromArray(raw, _gpu.PixelCount);
            LastStats = stats;
            double now = Time.realtimeSinceStartupAsDouble;

            if (_extractor.Process(stats, extraction, captureTime, out float signal))
            {
                extraction.minMotionRange = Mathf.Max(1e-3f, _extractor.LastCalibrationPeak);
                Debug.Log($"[HapticLens] Noise floor calibrated: minMotionRange = {extraction.minMotionRange:0.###}");
            }

            HapticFrame frame = _synth.Push(signal, captureTime, analysis.analysisRateHz, synthesis);
            frame.tick = tick;
            frame.captureTime = captureTime;
            frame.deliverTime = now;
            frame.hand = hand;
            LastLatencyMs = (float)((now - captureTime) * 1000.0);
            Deliver(frame, period);
            recorder?.LogFrame(frame, stats, LastRoi, _extractor, _target);
        }

        void Deliver(in HapticFrame frame, float period)
        {
            LastFrame = frame;
            // GatedHybrid: the frame is only the screen curve; HapticHybridSynth decides what reaches the outputs.
            if (IsBaseline)
                foreach (var o in outputs)
                    if (o != null && o.isActiveAndEnabled) o.Submit(frame, period);
            FrameReady?.Invoke(frame);
        }

        void SilenceAll()
        {
            foreach (var o in outputs)
                if (o != null) o.Silence();
            LastFrame = HapticFrame.Silent(HapticHand.None);
        }
    }
}
