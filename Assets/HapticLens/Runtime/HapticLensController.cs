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

        /// <summary>The pipeline of the first view (the only one unless the lens mode is MultiView).</summary>
        public HapticLensMotionGPU Pipeline => _gpu;
        /// <summary>Framing in use: <see cref="HapticLensLens.mode"/> in Baseline, the hand camera's in GatedHybrid.</summary>
        public LensMode ActiveLensMode => IsBaseline ? (lens != null ? lens.mode : LensMode.ObjectCentered) : handCamera.lensMode;
        /// <summary>Number of analysed views (3 in MultiView, otherwise 1).</summary>
        public int ViewCount => _views.Length;
        public HapticLensMotionGPU ViewPipeline(int i) => i >= 0 && i < _views.Length ? _views[i].gpu : null;
        /// <summary>Normalised signal of view i at the last frame (-1 when that view did not see the region).</summary>
        public float ViewSignal(int i) => i >= 0 && i < _views.Length ? _views[i].signal : -1f;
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

        /// <summary>One analysed camera image: its own GPU pipeline (temporal history) and normalisation window.</summary>
        sealed class View
        {
            public HapticLensMotionGPU gpu;
            public MotionSignalExtractor extractor;
            public float signal = -1f;
        }

        /// <summary>Statistics of one analysis tick, collected from every view's readback.</summary>
        sealed class PendingTick
        {
            public int tick, epoch, remaining;
            public double captureTime;
            public HapticHand hand;
            public float period;
            public bool failed;
            public float[][] stats;
            public bool[] seen;
        }

        View[] _views = new View[0];
        HapticLensMotionGPU _gpu;
        CommandBuffer _cmd;
        MotionSignalExtractor _extractor = new MotionSignalExtractor();
        float _calibrationPeak;
        readonly HapticSignalSynthesizer _synth = new HapticSignalSynthesizer();
        HapticLensTarget _target;
        HapticHand _hand;
        float _accumulator;
        int _tick;
        int _epoch;
        HapticPipelineMode _lastMode;
        LensMode _lastFraming;
        bool _lastIsolate;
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
            _lastFraming = ActiveLensMode;
            _lastIsolate = lens != null && lens.isolateTarget;
            Rebuild();
        }

        void OnDisable()
        {
            SilenceAll();
            DisposeViews();
            _cmd?.Release();
            _cmd = null;
            _configKey = null;
        }

        /// <summary>Re-creates the GPU pipeline (call after changing analysis settings at runtime).</summary>
        [ContextMenu("Rebuild Pipeline")]
        public void Rebuild()
        {
            DisposeViews();
            LastError = null;
            try
            {
                var a = EffectiveAnalysis;
                int n = WantedViewCount;
                var views = new View[n];
                long bytes = 0;
                for (int i = 0; i < n; i++)
                {
                    views[i] = new View
                    {
                        gpu = new HapticLensMotionGPU(fftShader, motionShader, a),
                        extractor = new MotionSignalExtractor(),
                    };
                    bytes += views[i].gpu.GpuBytes;
                }
                _views = views;
                _gpu = views[0].gpu;
                _extractor = views[0].extractor;
                if (lens != null) lens.Configure(a.Size, n);
                _configKey = ConfigKey();
                Debug.Log($"[HapticLens] Pipeline ready ({mode}, {ActiveLensMode}{(n > 1 ? $", {n} views" : "")}): " +
                          $"{a.Size}x{a.Size}, {_gpu.Pyramid.NumLevels} levels x " +
                          $"{_gpu.Pyramid.Orientations} orientations, {a.algorithm}, {a.analysisRateHz:0} Hz, " +
                          $"filter delay {_gpu.FilterDelaySeconds * 1000:0} ms, GPU memory {bytes / (1024f * 1024f):0.0} MB");
            }
            catch (Exception e)
            {
                DisposeViews();
                LastError = e.Message;
                Debug.LogError($"[HapticLens] Could not create the pipeline: {e}");
            }
            ResetState();
        }

        int WantedViewCount => ActiveLensMode == LensMode.MultiView ? HapticLensLens.MultiViewCount : 1;

        void DisposeViews()
        {
            foreach (var v in _views) v?.gpu?.Dispose();
            _views = new View[0];
            _gpu = null;
        }

        string ConfigKey() =>
            $"{mode}|{WantedViewCount}|{handCamera.resolution}|{handCamera.motionFreqHz}|{analysis.resolution}|{analysis.pyramid}|{analysis.algorithm}|{analysis.analysisRateHz}|{analysis.motionFreqHz}|" +
            $"{analysis.phaseBoundPerc}|{analysis.includeFinestLevelQuirk}|{analysis.linearLowHz}|{analysis.linearHighHz}|" +
            $"{analysis.referencePhaseUnwrap}|{analysis.amplitudeMask}";

        void ResetState()
        {
            _epoch++;
            foreach (var v in _views)
            {
                v.gpu?.ResetHistory();
                v.extractor.Reset();
                v.signal = -1f;
            }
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
            _calibrationPeak = 0f;
            foreach (var v in _views) v.extractor.BeginCalibration(Time.realtimeSinceStartupAsDouble, seconds);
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
            if (_lastFraming != ActiveLensMode || _lastIsolate != lens.isolateTarget)
            {
                // Another camera or another image content: the temporal history and normalisation no longer apply.
                _lastFraming = ActiveLensMode;
                _lastIsolate = lens.isolateTarget;
                lens.ResetFraming();
                ResetState();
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

            LensMode framing = ActiveLensMode;
            float handRadius = IsBaseline ? lens.handRegionRadius : handCamera.handRegionRadius;
            bool rendered = lens.RenderTarget(_target, extraction.roiSource, out RectInt roi, framing, handRadius);
            if (lens.FramingJumped) // WorldFixed camera just froze: restart the temporal filters
                foreach (var v in _views) v.gpu.ResetHistory();
            if (!rendered)
            {
                Deliver(HapticFrame.Silent(_hand), period);
                return;
            }
            LastRoi = roi;

            int n = Mathf.Min(_views.Length, lens.ViewCount);
            var pending = new PendingTick
            {
                tick = ++_tick, epoch = _epoch, captureTime = Time.realtimeSinceStartupAsDouble,
                hand = _hand, period = period, stats = new float[n][], seen = new bool[n],
            };

            _cmd.Clear();
            for (int i = 0; i < n; i++)
            {
                if (!lens.ViewVisible(i))
                {
                    _views[i].gpu.ResetHistory(); // its history has a gap: start over when it sees the region again
                    continue;
                }
                pending.seen[i] = true;
                pending.stats[i] = new float[MotionStats.FloatCount];
                pending.remaining++;
                _views[i].gpu.EnqueueCapture(_cmd, lens.ViewTexture(i), HapticLensLens.SourceIsLinear);
                _views[i].gpu.EnqueueAnalysis(_cmd, lens.ViewRoi(i), _views[i].extractor.WindowMin, visualize, visualizationScale);
            }

            if (SystemInfo.supportsAsyncGPUReadback)
            {
                for (int i = 0; i < n; i++)
                {
                    if (!pending.seen[i]) continue;
                    int view = i;
                    _cmd.RequestAsyncReadback(_views[i].gpu.StatsBuffer, req => OnReadback(req, pending, view));
                }
                Graphics.ExecuteCommandBuffer(_cmd);
            }
            else
            {
                Graphics.ExecuteCommandBuffer(_cmd);
                for (int i = 0; i < n; i++)
                    if (pending.seen[i]) _views[i].gpu.StatsBuffer.GetData(pending.stats[i]);
                Process(pending);
            }
        }

        void OnReadback(AsyncGPUReadbackRequest req, PendingTick p, int view)
        {
            if (req.hasError) p.failed = true;
            else
            {
                var data = req.GetData<float>();
                for (int i = 0; i < MotionStats.FloatCount; i++) p.stats[view][i] = data[i];
            }
            if (--p.remaining > 0) return;
            if (p.failed || p.epoch != _epoch || _gpu == null) return;
            Process(p);
        }

        /// <summary>Extracts every view's signal, combines them (MultiView) and synthesises the frame.</summary>
        void Process(PendingTick p)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float signal = 0f, sum = 0f, sum2 = 0f;
            int count = 0, first = -1;
            MotionStats firstStats = default;

            for (int i = 0; i < p.stats.Length && i < _views.Length; i++)
            {
                var v = _views[i];
                if (!p.seen[i]) { v.signal = -1f; continue; }
                var stats = MotionStats.FromArray(p.stats[i], v.gpu.PixelCount);
                if (v.extractor.Process(stats, extraction, p.captureTime, out float s))
                {
                    _calibrationPeak = Mathf.Max(_calibrationPeak, v.extractor.LastCalibrationPeak);
                    extraction.minMotionRange = Mathf.Max(1e-3f, _calibrationPeak);
                    Debug.Log($"[HapticLens] Noise floor calibrated: minMotionRange = {extraction.minMotionRange:0.###}");
                }
                v.signal = s;
                if (first < 0) { first = i; firstStats = stats; }
                signal = Mathf.Max(signal, s);
                sum += s;
                sum2 += s * s;
                count++;
            }
            if (count == 0) return;
            if (count > 1 && lens != null)
            {
                switch (lens.multiViewCombine)
                {
                    case MultiViewCombine.Rms: signal = Mathf.Sqrt(sum2 / count); break;
                    case MultiViewCombine.Mean: signal = sum / count; break;
                }
            }
            LastStats = firstStats;

            HapticFrame frame = _synth.Push(signal, p.captureTime, analysis.analysisRateHz, synthesis);
            frame.tick = p.tick;
            frame.captureTime = p.captureTime;
            frame.deliverTime = now;
            frame.hand = p.hand;
            LastLatencyMs = (float)((now - p.captureTime) * 1000.0);
            Deliver(frame, p.period);
            recorder?.LogFrame(frame, firstStats, LastRoi, _views[first].extractor, _target, _views.Length > 1 ? ViewNote() : "");
        }

        string ViewNote()
        {
            var sb = new System.Text.StringBuilder("views");
            for (int i = 0; i < _views.Length; i++)
            {
                sb.Append(' ').Append(HapticLensLens.ViewName(i)).Append('=');
                sb.Append(_views[i].signal < 0f ? "-" : _views[i].signal.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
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
