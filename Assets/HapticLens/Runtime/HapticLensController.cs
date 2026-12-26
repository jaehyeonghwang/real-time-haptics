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
        public HapticPipelineMode mode = HapticPipelineMode.Baseline;
        [Tooltip("GatedHybrid only: hand camera and feature pass overrides of the analysis settings below.")]
        public HandCameraSettings handCamera = new HandCameraSettings();

        [Header("HapticLens algorithm")]
        public AnalysisSettings analysis = new AnalysisSettings();
        public ExtractionSettings extraction = new ExtractionSettings();
        public SynthesisSettings synthesis = new SynthesisSettings();
        [Tooltip("Remove the rigid motion the hand gives the object before the signal is extracted (see RigidMotionSettings).")]
        public RigidMotionSettings rigidMotion = new RigidMotionSettings();
        [Tooltip("Output gain from how far from the hand the motion happens (moment about the grip, see LeverSettings).")]
        public LeverSettings lever = new LeverSettings();
        [Tooltip("One fixed scale for every object instead of the per-object sliding min-max normalisation.")]
        public GlobalScaleSettings globalScale = new GlobalScaleSettings();
        [Tooltip("Short strong bursts where the screen motion jumps (event layer on top of the continuous vibration).")]
        public EventLayerSettings events = new EventLayerSettings();
        [Tooltip("Carrier frequency from the held object's material, size, functional part and mass (one per object).")]
        [UnityEngine.Serialization.FormerlySerializedAs("timbre")]
        public CarrierSettings carrier = new CarrierSettings();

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
        /// <summary>Smoothed lever ratio (where the motion happens relative to the grip; 1 = spread like the object).</summary>
        public float LeverRatio { get; private set; } = 1f;
        /// <summary>Gain the lever ratio gives: applied when <see cref="LeverSettings.enabled"/>, otherwise 1.</summary>
        public float LeverGain => Mathf.Clamp(Mathf.Pow(Mathf.Max(LeverRatio, 1e-3f), lever.exponent), lever.minGain, Mathf.Max(lever.minGain, lever.maxGain));
        public float AppliedLeverGain => lever.enabled ? LeverGain : 1f;
        double _leverTime;
        /// <summary>Raw signal (before any normalisation) of the last frame, max over the views.</summary>
        public float LastRawSignal { get; private set; }
        /// <summary>Range the global scale divides by for the active camera.</summary>
        public float GlobalRange => globalScale.RangeFor(ActiveLensMode);
        /// <summary>99th percentile and maximum of the raw signal since the camera changed (all objects held).</summary>
        public float SessionRawP99 { get; private set; }
        public float SessionRawMax { get; private set; }
        public int SessionRawCount => _rawHistory.Count;
        readonly List<float> _rawHistory = new List<float>();
        float[] _rawSort = new float[0];
        double _rawStatsTime;
        const int RawHistoryMax = 60 * 60 * 10; // 10 minutes at 60 Hz

        /// <summary>Material + object carrier of the active target (valid when its material is known).</summary>
        public MaterialCarrier.Result CarrierResult { get; private set; }
        public bool MaterialKnown => _target != null && _target.material != HapticMaterial.Unknown;
        /// <summary>Base frequency that replaces HapticLens' 220 Hz this frame (0 = nothing sent, runtime default).</summary>
        public float SentCarrierHz => carrier.enabled && MaterialKnown ? CarrierResult.carrierHz : 0f;
        /// <summary>Frequency of the last frame: base + span x derivative, clamped (what is sent when the carrier is on).</summary>
        public float LastFrequencyHz { get; private set; }

        /// <summary>z-score of the last frame's raw signal against its recent history (event detector).</summary>
        public float EventZ { get; private set; }
        /// <summary>Events detected since the target changed (played only when the event layer is on).</summary>
        public int EventCount { get; private set; }
        public double LastEventTime => _lastEventTime;
        public bool LastFrameFiredEvent { get; private set; }
        readonly Queue<(double t, float v)> _eventHistory = new Queue<(double, float)>();
        double _lastEventTime = -1e9;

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
        bool _lastRigid, _lastLever, _lastGlobal;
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
            _lastRigid = rigidMotion.enabled;
            _lastLever = lever.enabled;
            _lastGlobal = globalScale.enabled;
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
            $"{mode}|{WantedViewCount}|{handCamera.resolution}|{handCamera.motionFreqHz}|{analysis.resolution}|{analysis.pyramid}|{analysis.algorithm}|{analysis.analysisRateHz}|{analysis.motionFreqHz}|{analysis.accelKernel}|" +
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
            LeverRatio = 1f;
            _eventHistory.Clear();
            _lastEventTime = -1e9;
            EventCount = 0;
            EventZ = 0f;
        }

        /// <summary>Forgets the normalisation windows (not the temporal filter history): the field's scale changed.</summary>
        public void ResetNormalization()
        {
            foreach (var v in _views) v.extractor.Reset();
            _extractor.Reset();
            _synth.Reset();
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
                ClearSessionRaw(); // the raw scale differs per camera
            }

            if (_lastRigid != rigidMotion.enabled || _lastLever != lever.enabled || _lastGlobal != globalScale.enabled)
            {
                // Another scale: start the normalisation windows over.
                _lastRigid = rigidMotion.enabled;
                _lastLever = lever.enabled;
                _lastGlobal = globalScale.enabled;
                ResetNormalization();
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
                _views[i].gpu.EnqueueAnalysis(_cmd, lens.ViewRoi(i), _views[i].extractor.WindowMin, visualize, visualizationScale,
                    rigidMotion.enabled ? rigidMotion : null, lever, lens.ViewGrip(i));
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
            float signal = 0f, sum = 0f, sum2 = 0f, leverSum = 0f, leverW = 0f, raw = 0f;
            float fixedRange = globalScale.enabled ? GlobalRange : 0f;
            int count = 0, first = -1;
            MotionStats firstStats = default;

            for (int i = 0; i < p.stats.Length && i < _views.Length; i++)
            {
                var v = _views[i];
                if (!p.seen[i]) { v.signal = -1f; continue; }
                var stats = MotionStats.FromArray(p.stats[i], v.gpu.PixelCount);
                bool calibrated = v.extractor.Process(stats, extraction, p.captureTime, out float s, fixedRange);
                raw = Mathf.Max(raw, v.extractor.LastRaw);
                if (calibrated)
                {
                    _calibrationPeak = Mathf.Max(_calibrationPeak, v.extractor.LastCalibrationPeak);
                    extraction.minMotionRange = Mathf.Max(1e-3f, _calibrationPeak);
                    Debug.Log($"[HapticLens] Noise floor calibrated: minMotionRange = {extraction.minMotionRange:0.###}");
                }
                v.signal = s;
                leverSum += s * stats.leverRatio; // views that see more motion say more about where it is
                leverW += s;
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

            LastRawSignal = raw;
            PushSessionRaw(raw, now);
            HapticFrame frame = _synth.Push(signal, p.captureTime, analysis.analysisRateHz, synthesis, globalScale.enabled);

            // Lever gain after the normalisation: amplitude = envelope x headroom x gain (gain 1 in Baseline).
            if (leverW > 1e-4f)
            {
                float dt = _leverTime > 0.0 ? (float)(p.captureTime - _leverTime) : 0f;
                float k = lever.smoothingSec > 1e-4f ? 1f - Mathf.Exp(-Mathf.Max(dt, 0f) / lever.smoothingSec) : 1f;
                if (_leverTime <= 0.0) k = 1f;
                LeverRatio += (leverSum / leverW - LeverRatio) * k;
            }
            _leverTime = p.captureTime;
            if (lever.enabled) frame.amplitude = Mathf.Clamp01(frame.amplitude * lever.headroom * LeverGain);

            // Carrier: from the object's material and properties only (computed always, sent when on).
            if (MaterialKnown)
                CarrierResult = MaterialCarrier.Compute(_target.material, 2f * _target.ObjectRadiusWorld,
                    _target.FunctionalPartSizeWorld, _target.Mass, carrier);
            // Only HapticLens' fixed 220 Hz base is replaced; its variable part (span x derivative) stays as is.
            if (carrier.enabled && MaterialKnown)
            {
                frame.frequencyHz = Mathf.Clamp(CarrierResult.carrierHz + synthesis.frequencySpanHz * frame.derivative,
                    synthesis.frequencyClampHz.x, synthesis.frequencyClampHz.y);
                frame.sendFrequency = true;
            }

            // Event layer: a jump of the raw signal fires a decaying burst on top (detected always, played when on).
            DetectEvent(raw, p.captureTime);
            if (events.enabled)
            {
                float burst = EventBurstAt(p.captureTime);
                if (burst > frame.amplitude) frame.amplitude = burst;
            }
            LastFrequencyHz = frame.frequencyHz;
            frame.tick = p.tick;
            frame.captureTime = p.captureTime;
            frame.deliverTime = now;
            frame.hand = p.hand;
            LastLatencyMs = (float)((now - p.captureTime) * 1000.0);
            Deliver(frame, p.period);
            recorder?.LogFrame(frame, firstStats, LastRoi, _views[first].extractor, _target, _views.Length > 1 ? ViewNote() : "",
                rigidMotion.enabled && rigidMotion.strength > 0f, lever.enabled, LeverRatio, AppliedLeverGain,
                globalScale.enabled, raw, events.enabled, LastFrameFiredEvent, EventZ,
                carrier.enabled, MaterialKnown ? _target.material.ToString() : "", MaterialKnown ? CarrierResult : default, SentCarrierHz);
        }

        void DetectEvent(float raw, double t)
        {
            while (_eventHistory.Count > 0 && t - _eventHistory.Peek().t > events.windowSec) _eventHistory.Dequeue();
            int n = _eventHistory.Count;
            float mean = 0f, var = 0f;
            foreach (var e in _eventHistory) mean += e.v;
            if (n > 0) mean /= n;
            foreach (var e in _eventHistory) var += (e.v - mean) * (e.v - mean);
            float sd = n > 0 ? Mathf.Sqrt(var / n) : 0f;
            bool ready = n >= 10;
            EventZ = ready ? (raw - mean) / Mathf.Max(sd, events.minSd) : 0f;
            LastFrameFiredEvent = ready && EventZ > events.thresholdSd && raw > mean * events.minRiseRatio &&
                                  raw > events.minRaw && t - _lastEventTime > events.refractorySec;
            if (LastFrameFiredEvent)
            {
                _lastEventTime = t;
                EventCount++;
            }
            _eventHistory.Enqueue((t, raw));
        }

        /// <summary>Burst amplitude at time t: decays exponentially from the last event.</summary>
        public float EventBurstAt(double t)
        {
            float dt = (float)(t - _lastEventTime);
            return dt >= 0f && dt < events.decaySec * 5f ? events.amplitude * Mathf.Exp(-dt / Mathf.Max(1e-3f, events.decaySec)) : 0f;
        }

        void PushSessionRaw(float raw, double now)
        {
            if (_rawHistory.Count >= RawHistoryMax) _rawHistory.RemoveRange(0, RawHistoryMax / 10);
            _rawHistory.Add(raw);
            if (now - _rawStatsTime < 1.0) return; // percentiles once a second
            _rawStatsTime = now;
            int n = _rawHistory.Count;
            if (_rawSort.Length < n) _rawSort = new float[RawHistoryMax];
            _rawHistory.CopyTo(_rawSort);
            Array.Sort(_rawSort, 0, n);
            SessionRawP99 = _rawSort[Mathf.Min(n - 1, (int)(0.99f * n))];
            SessionRawMax = _rawSort[n - 1];
        }

        void ClearSessionRaw()
        {
            _rawHistory.Clear();
            SessionRawP99 = SessionRawMax = 0f;
            _rawStatsTime = 0.0;
        }

        /// <summary>Sets the active camera's global range to the 99th percentile of the raw signal seen since the
        /// camera changed. Hold and use several objects first (the strongest events should be in the history).</summary>
        [ContextMenu("Set Global Range From Session (p99)")]
        public void SetGlobalRangeFromSession()
        {
            if (_rawHistory.Count < 60) { Debug.LogWarning("[HapticLens] Not enough frames for the global range yet."); return; }
            globalScale.SetRange(ActiveLensMode, SessionRawP99);
            Debug.Log($"[HapticLens] Global range for {ActiveLensMode} = {GlobalRange:0.###} (session p99 of {_rawHistory.Count} frames, max {SessionRawMax:0.###})");
        }

        [ContextMenu("Clear Session Raw Statistics")]
        public void ClearSessionRawStatistics() => ClearSessionRaw();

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
