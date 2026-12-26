using System;
using UnityEngine;

namespace HapticLens
{
    public enum HapticHand { None = 0, Left = 1, Right = 2 }

    /// <summary>How the controller turns analysis frames into vibration.</summary>
    public enum HapticPipelineMode
    {
        /// <summary>The first version: every HapticLens frame of the held object goes straight to the outputs
        /// (continuous, vision only, ~filter-delay late).</summary>
        Baseline,
        /// <summary>Engine hooks (contacts, particle starts, activation) open a gate and give the onset in the same
        /// frame; the HapticLens curve of a hand camera gives the tail. Nothing plays while the gate is closed.</summary>
        GatedHybrid,
    }

    /// <summary>Pyramid presets of HapticLens motion_mag_api.create_tensors().</summary>
    public enum PyramidType
    {
        /// <summary>8 orientations, 2 filters per octave, twidth 0.75 (HapticLens default).</summary>
        HalfOctave,
        /// <summary>4 orientations, 1 filter per octave, twidth 1.0 (about 3x cheaper).</summary>
        FullOctave,
    }

    public enum MotionAlgorithm
    {
        /// <summary>HapticLens "Acceleration Phase" (default in the HapticLens GUI): DoG on phase + shift correction.</summary>
        AccelerationPhase,
        /// <summary>HapticLens "Linear Phase Based" with a causal IIR band-pass instead of the offline FFT band-pass.</summary>
        LinearPhase,
    }

    public enum AnalysisResolution { R64 = 64, R128 = 128, R256 = 256 }

    /// <summary>How the analysis camera follows the held object.</summary>
    public enum LensMode
    {
        /// <summary>Camera at the eye, aimed at the held object, field of view fitted to the object. Removes the
        /// object's translation in the image, so the signal comes from intrinsic motion (moving parts, rotation).</summary>
        ObjectCentered,
        /// <summary>Camera copies the head pose with a fixed field of view; the region of interest moves with the
        /// object in the image (closest to HapticLens' region picked on a fixed video). Includes hand motion.</summary>
        HeadView,
        /// <summary>Camera at the eye, aimed at the holding hand (the object's grip point), field of view fitted to a
        /// fixed radius around it: the image shows the hand's surroundings, whatever the object's size.</summary>
        HandCentered,
        /// <summary>Camera fixed in the world (a scene anchor, or the eye pose frozen shortly after the grab): like
        /// HapticLens' fixed-camera video, the object's own translation and the hand's motion appear in the image.</summary>
        WorldFixed,
        /// <summary>Three orthogonal cameras around the object (see HapticLensLens.multiViewAxes), each analysed by
        /// its own HapticLens pipeline; the per-view signals are combined (HapticLensLens.multiViewCombine). Motion
        /// along any axis lies in the image plane of at least two views. With object-local axes the object's rigid
        /// motion cancels and only its internal motion remains.</summary>
        MultiView,
    }

    /// <summary>Axes of the three MultiView cameras.</summary>
    public enum MultiViewAxes
    {
        /// <summary>The object's own axes: the cameras move with it (rigid motion cancels, internal motion stays).</summary>
        ObjectLocal,
        /// <summary>World axes centred on the object: translation cancels, the object's rotation stays.</summary>
        World,
    }

    /// <summary>How the normalised signals of the MultiView cameras become one signal.</summary>
    public enum MultiViewCombine
    {
        /// <summary>The view that sees the most motion.</summary>
        Max,
        /// <summary>Root mean square over the views that see the region.</summary>
        Rms,
        /// <summary>Mean over the views that see the region.</summary>
        Mean,
    }

    /// <summary>What part of the held object the region of interest covers.</summary>
    public enum RoiSource
    {
        /// <summary>The functional part declared by the object's affordance (drill chuck, brush head ...).</summary>
        AffordanceRegion,
        /// <summary>The whole object (bounding sphere).</summary>
        WholeObject,
    }

    /// <summary>Temporal kernel of the acceleration mode.</summary>
    public enum AccelKernel
    {
        /// <summary>HapticLens: centred difference of Gaussians sized by motionFreqHz (60 Hz, 8 Hz: 9 taps, 4 frames of delay).</summary>
        DoG,
        /// <summary>Second difference of the last three frames (1 -2 1): the shortest acceleration kernel, 1 frame of
        /// delay, but no smoothing (more sensitive to aliasing and single-frame noise).</summary>
        SecondDifference,
    }

    public enum EnvelopeMode
    {
        /// <summary>Streaming version of create_hap_signal's min-max normalisation (sliding window).</summary>
        SlidingMinMax,
        /// <summary>Envelope = signal * gain (no adaptive normalisation; comparable across objects).</summary>
        Absolute,
    }

    [Serializable]
    public class AnalysisSettings
    {
        [Tooltip("Analysis image size (power of two). 128 for PC VR, 64 for standalone headsets.")]
        public AnalysisResolution resolution = AnalysisResolution.R128;
        public PyramidType pyramid = PyramidType.HalfOctave;
        public MotionAlgorithm algorithm = MotionAlgorithm.AccelerationPhase;

        [Tooltip("Frames per second of the analysis camera. Temporal filters are designed for this rate.")]
        [Range(15f, 120f)] public float analysisRateHz = 60f;

        [Tooltip("Acceleration mode: estimated motion frequency used to size the DoG kernel (HapticLens: 4 Hz). " +
                 "Higher values = shorter kernel = lower latency (kernel delay ~ 1 / (2 * motionFreq)).")]
        [Range(1f, 15f)] public float motionFreqHz = 4f;

        [Tooltip("Acceleration mode: temporal kernel. DoG = HapticLens; SecondDifference = lowest latency (1 frame).")]
        public AccelKernel accelKernel = AccelKernel.DoG;

        [Tooltip("Acceleration mode: phase_bound_perc of shift correction (HapticLens default 0.1).")]
        [Range(0f, 1f)] public float phaseBoundPerc = 0.1f;

        [Tooltip("Reproduce the level-0 term of the reference loop (compares the finest level with zeros). " +
                 "Keep on for parity with HapticLens.")]
        public bool includeFinestLevelQuirk = true;

        [Tooltip("Use the reference phase-history unwrap rule (single 2 pi correction when a step exceeds 1.5 pi). " +
                 "Off = continuous unwrap, which avoids periodic 2 pi glitches on continuously moving parts " +
                 "(spinning chucks, fans). Turn on only for parity checks against the offline tool.")]
        public bool referencePhaseUnwrap = false;

        [Tooltip("Ignore phase where the sub-band amplitude is below this value (luma units, soft ramp up to 2x). " +
                 "Flat or black regions (e.g. the background of the isolated lens) have almost no band energy and " +
                 "therefore random phase. HapticLens targets natural video and has no such guard: 0 = reference behaviour.")]
        [Min(0f)] public float amplitudeMask = 0.004f;

        [Tooltip("Linear mode band-pass, Hz (HapticLens GUI defaults 1..11 Hz).")]
        public float linearLowHz = 1f;
        public float linearHighHz = 11f;

        public int Size => (int)resolution;

        public AnalysisSettings Clone() => (AnalysisSettings)MemberwiseClone();
    }

    /// <summary>Analysis overrides of the GatedHybrid mode ("HandCamera" + "FeaturePass").</summary>
    [Serializable]
    public class HandCameraSettings
    {
        public LensMode lensMode = LensMode.MultiView;
        [Tooltip("HandCamera image size (64 x 64 in the design).")]
        public AnalysisResolution resolution = AnalysisResolution.R64;
        [Tooltip("HandCentered: radius around the hand that the image covers, metres.")]
        [Range(0.03f, 0.5f)] public float handRegionRadius = 0.2f;
        [Tooltip("FeaturePass DoG motion frequency. Higher = shorter kernel = fewer frames of delay " +
                 "(60 Hz analysis: 4 Hz -> 133 ms, 8 Hz -> 67 ms, 15 Hz -> 33 ms) but a higher motion band.")]
        [Range(1f, 15f)] public float motionFreqHz = 8f;
    }

    [Serializable]
    public class ExtractionSettings
    {
        public RoiSource roiSource = RoiSource.AffordanceRegion;

        [Tooltip("gui.py subtract_global_avg (default on): removes motion common to the whole frame.")]
        public bool subtractGlobalAverage = true;

        [Tooltip("gui.py rms_instead_of_mean.")]
        public bool rmsInsteadOfMean = false;

        [Tooltip("gui.py use_ang_extraction: average the motion vectors first, then take the magnitude.")]
        public bool useAngleExtraction = false;

        [Tooltip("Seconds of history for the global min-max normalisation of the motion magnitude " +
                 "(HapticLens normalises over the whole clip).")]
        [Range(1f, 60f)] public float normalizationWindowSec = 10f;

        [Tooltip("Lower bound of the normalisation range (motion-field units). Prevents a still object from " +
                 "being normalised to full scale. Use Calibrate Noise Floor on the controller to set it.")]
        [Min(0f)] public float minMotionRange = 2f;
    }

    [Serializable]
    public class SynthesisSettings
    {
        public EnvelopeMode envelopeMode = EnvelopeMode.SlidingMinMax;

        [Tooltip("Sliding-window length for the envelope min-max normalisation.")]
        [Range(0.5f, 30f)] public float envelopeWindowSec = 4f;

        [Tooltip("Minimum envelope range (create_hap_signal uses 0.05).")]
        [Range(0.001f, 1f)] public float envelopeRangeFloor = 0.05f;

        [Tooltip("Gain for the Absolute envelope mode.")]
        [Min(0f)] public float absoluteGain = 1f;

        [Tooltip("Envelope values below this are output as zero (0 = off, as in HapticLens).")]
        [Range(0f, 1f)] public float noiseGate = 0f;

        [Tooltip("Carrier base frequency (create_hap_signal: 220 Hz).")]
        public float baseFrequencyHz = 220f;

        [Tooltip("Frequency change per unit of signal derivative (create_hap_signal: 180 Hz).")]
        public float frequencySpanHz = 180f;

        [Tooltip("Derivative is per frame at this frame rate (HapticLens uses per-video-frame differences; " +
                 "typical videos are 30 fps). Keeps the frequency mapping independent of the analysis rate.")]
        public float derivativeReferenceFps = 30f;

        [Tooltip("Safety clamp of the carrier frequency (not in HapticLens, which can produce negative values).")]
        public Vector2 frequencyClampHz = new Vector2(40f, 400f);

        [Tooltip("Final amplitude multiplier sent to the outputs.")]
        [Range(0f, 2f)] public float outputGain = 1f;
    }

    /// <summary>
    /// Removal of the motion the hand gives the held object (and the head gives the image). A held object is rigid,
    /// so that motion is an affine field over the image: translation, rotation (growing linearly with the distance
    /// from the hand), scale and shear. It is fitted to the phase-based motion field every frame and subtracted;
    /// what is left is the object's own motion (moving parts, particles, deformation). Pure image processing: no
    /// tracking data, engine events or object knowledge.
    /// </summary>
    [Serializable]
    public class RigidMotionSettings
    {
        [Tooltip("Fit and subtract the rigid field. Off by default: with the object-centred cameras (MultiView) the " +
                 "rigid motion is already removed by the camera, so it made no perceptible difference. Off = no fit runs.")]
        public bool enabled = false;
        [Tooltip("Fit passes: 1 = weighted least squares, each further pass is a robust (Cauchy) refit that " +
                 "down-weights pixels the previous fit could not explain, so a small moving part does not pull the fit.")]
        [Range(1, 4)] public int passes = 3;
        [Tooltip("Cauchy scale of the robust passes, in units of the previous pass's residual rms. Smaller = a moving " +
                 "part is excluded from the fit sooner.")]
        [Range(0.5f, 5f)] public float robustScale = 1.5f;
        [Tooltip("Share of the fitted rigid field that is subtracted.")]
        [Range(0f, 1f)] public float strength = 1f;
    }

    /// <summary>
    /// Event layer (from the screen only): a frame whose raw motion signal jumps above its recent mean by
    /// <see cref="thresholdSd"/> standard deviations fires a short, strong, exponentially decaying burst on top of the
    /// normalised continuous vibration (output = max(continuous, burst)). Follows the motion-effect literature
    /// (Gongora WHC'17: 2 SD bumps -> decaying burst; 4D effects: moving mean + 1.645 SD; Yun CHI'21: event + continuous
    /// layers beat either alone) and fixes the min-max normalisation's known miss of small events after a big peak.
    /// </summary>
    [Serializable]
    public class EventLayerSettings
    {
        [Tooltip("Play the bursts (B button). Off = events are still detected and shown, not played.")]
        public bool enabled = false;
        [Tooltip("History of the raw signal the threshold is computed from, s.")]
        [Range(0.3f, 5f)] public float windowSec = 1f;
        [Tooltip("Burst when raw > mean + thresholdSd x SD of the window.")]
        [Range(1f, 5f)] public float thresholdSd = 2f;
        [Tooltip("... and raw > mean x this (a jump, not noise around a flat level).")]
        [Range(1f, 5f)] public float minRiseRatio = 1.5f;
        [Tooltip("... and raw above this absolute level (raw motion-field units, see the panel's Raw row).")]
        [Min(0f)] public float minRaw = 0.2f;
        [Tooltip("Lower bound of the SD, so a very still history does not make noise an event.")]
        [Min(1e-4f)] public float minSd = 0.05f;
        [Tooltip("No new burst within this time after one, s.")]
        [Range(0.05f, 1f)] public float refractorySec = 0.15f;
        [Tooltip("Burst amplitude at its onset (0..1).")]
        [Range(0f, 1f)] public float amplitude = 1f;
        [Tooltip("Time constant of the burst's exponential decay, s (Gongora: e^-20t = 0.05 s).")]
        [Range(0.01f, 0.5f)] public float decaySec = 0.06f;
    }

    /// <summary>
    /// Carrier base frequency from the held object's material and its own properties (size, functional part, mass),
    /// see <see cref="MaterialCarrier"/>. It replaces only HapticLens' fixed 220 Hz base: the sent frequency is
    /// base + frequencySpanHz x derivative (clamped), the variable part of create_hap_signal unchanged. Sent to the
    /// controller only while on and only for objects with a known material (otherwise the runtime default plays).
    /// </summary>
    [Serializable]
    public class CarrierSettings
    {
        [Tooltip("Send the material + object carrier (B button). Off = runtime default frequency.")]
        public bool enabled = false;
        [Tooltip("Stiffness of the grasping hand, N/m (body mode).")]
        [Min(1f)] public float handStiffness = 20000f;
        [Tooltip("Effective mass of the finger and palm tissue that moves with the object, kg (body mode).")]
        [Min(0f)] public float handMass = 0.1f;
        [Tooltip("Functional part size / object size at or below which the part rings on its own (pure part mode); " +
                 "a part as big as the object is pure body mode.")]
        [Range(0.01f, 0.99f)] public float smallPartRatio = 0.15f;
        [Tooltip("Loss factor at which a material has no part mode left (everything is body mode).")]
        [Range(0.01f, 1f)] public float dampingSaturation = 0.3f;
        [Tooltip("Part-mode physical range (Hz) mapped log-linearly onto partCarrier.")]
        public Vector2 partPhysical = new Vector2(500f, 5e4f);
        [Tooltip("Carrier range of the part mode, Hz.")]
        public Vector2 partCarrier = new Vector2(90f, 300f);
        [Tooltip("Body-mode physical range (Hz) mapped log-linearly onto bodyCarrier.")]
        public Vector2 bodyPhysical = new Vector2(15f, 60f);
        [Tooltip("Carrier range of the body mode, Hz.")]
        public Vector2 bodyCarrier = new Vector2(55f, 130f);
    }

    /// <summary>
    /// One fixed scale for every object instead of HapticLens' per-clip min-max normalisation (here two sliding
    /// windows, 10 s motion + 4 s envelope, which bring every object to full range and erase the differences between
    /// objects and events). The object-centred cameras fit their field of view to the object, so the motion is in
    /// units of the object's size, and phase does not depend on brightness or contrast: one range per camera maps
    /// the raw signal to 0..1 for all objects (signal = raw / range, envelope = signal x absoluteGain).
    /// </summary>
    [Serializable]
    public class GlobalScaleSettings
    {
        [Tooltip("Global scale (B button). Off = per-object sliding min-max normalisation (HapticLens).")]
        public bool enabled = false;
        [Tooltip("Raw signal that gives full vibration, per camera (motion-field units; see the panel's session p99, " +
                 "or the controller's context menu 'Set Global Range From Session').")]
        [Min(0.01f)] public float multiView = 4f;
        [Min(0.01f)] public float objectView = 4f;
        [Min(0.01f)] public float eyeView = 4f;
        [Min(0.01f)] public float otherCameras = 4f;

        public float RangeFor(LensMode m) =>
            m == LensMode.MultiView ? multiView : m == LensMode.ObjectCentered ? objectView
            : m == LensMode.HeadView ? eyeView : otherCameras;

        public void SetRange(LensMode m, float v)
        {
            v = Mathf.Max(0.01f, v);
            if (m == LensMode.MultiView) multiView = v;
            else if (m == LensMode.ObjectCentered) objectView = v;
            else if (m == LensMode.HeadView) eyeView = v;
            else otherCameras = v;
        }
    }

    /// <summary>
    /// Lever (moment) gain: the same motion far from the hand loads the wrist more. The GPU measures where the motion
    /// happens: ratio = energy-weighted image distance from the grip point / mean distance over the object (1 = spread
    /// like the object, 2 = at the far end, 0.5 = at the hand). After the min-max normalisation (which would cancel any
    /// weighting of the field itself) the output is
    ///   amplitude = envelope x headroom x clamp(ratio^exponent, minGain, maxGain)    (Baseline: gain 1)
    /// so with headroom 0.5 and maxGain 2 the far end reaches the full range, Baseline sits at half, the hand at a quarter.
    /// Uses only the grip point's position in the image.
    /// </summary>
    [Serializable]
    public class LeverSettings
    {
        [Tooltip("Apply the gain (B button). Off = Baseline: gain 1; the ratio is still measured and shown.")]
        public bool enabled = false;
        [Tooltip("Output level of gain 1, in both conditions, so the gain has room up to the full range.")]
        [Range(0.1f, 1f)] public float headroom = 0.5f;
        [Tooltip("gain = ratio^exponent (1 = proportional to the lever arm; 2 = steeper, so the ratios of real objects, " +
                 "mostly 0.8 ... 1.4, become distinguishable).")]
        [Range(0f, 3f)] public float exponent = 2f;
        [Range(0.05f, 1f)] public float minGain = 0.5f;
        [Range(1f, 4f)] public float maxGain = 2f;
        [Tooltip("Time constant of the ratio smoothing, s.")]
        [Range(0f, 1f)] public float smoothingSec = 0.1f;
        [Tooltip("Upper clamp of r / mean r per pixel (far tips of long objects).")]
        [Range(1f, 10f)] public float pixelCap = 4f;
    }

    /// <summary>One synthesised haptic update (one analysis frame).</summary>
    public struct HapticFrame
    {
        public int tick;
        public double captureTime;
        public double deliverTime;
        public HapticHand hand;
        public bool active;
        /// <summary>Extracted, normalised motion signal (signal_at_coords).</summary>
        public float signal;
        /// <summary>Normalised envelope in [0, 1].</summary>
        public float envelope;
        /// <summary>Per-frame derivative of the signal (create_hap_signal "accel").</summary>
        public float derivative;
        /// <summary>Carrier frequency, Hz.</summary>
        public float frequencyHz;
        /// <summary>Send <see cref="frequencyHz"/> to the controller (material carrier); otherwise outputs use their own setting.</summary>
        public bool sendFrequency;
        /// <summary>Final amplitude after gate and gain, [0, 1].</summary>
        public float amplitude;

        public static HapticFrame Silent(HapticHand hand) => new HapticFrame { hand = hand, active = false };
    }

    /// <summary>Raw GPU statistics of one analysis frame (see ReduceStats in HapticLensMotion.compute).</summary>
    public struct MotionStats
    {
        public float sumMag, maxMag, minMag, roiCount;
        public float roiSumMag, roiSumMag2, roiSumClip, roiSumClip2;
        public float roiSumNx, roiSumNy, sumNx, sumNy;
        /// <summary>Rigid fit (computed before the subtraction): share of the field energy it explains, rms of the
        /// rigid part, rms of what is left.</summary>
        public float rigidShare, rigidRms, residualRms;
        /// <summary>Energy-weighted distance of the motion from the grip point / mean distance over the object.</summary>
        public float leverRatio;
        /// <summary>Where the motion is in the image: sums of the excess motion times the pixel position, x right and
        /// y up in [-1, 1]; divided by <see cref="roiSumClip"/> they give the motion's centre.</summary>
        public float roiSumClipX, roiSumClipY;
        public int pixelCount;

        public const int FloatCount = 18;

        public static MotionStats FromArray(float[] a, int pixelCount)
        {
            return new MotionStats
            {
                sumMag = a[0], maxMag = a[1], minMag = a[2], roiCount = a[3],
                roiSumMag = a[4], roiSumMag2 = a[5], roiSumClip = a[6], roiSumClip2 = a[7],
                roiSumNx = a[8], roiSumNy = a[9], sumNx = a[10], sumNy = a[11],
                rigidShare = a.Length > 12 ? a[12] : 0f,
                rigidRms = a.Length > 13 ? a[13] : 0f,
                residualRms = a.Length > 14 ? a[14] : 0f,
                leverRatio = a.Length > 15 && a[15] > 0f ? a[15] : 1f,
                roiSumClipX = a.Length > 16 ? a[16] : 0f,
                roiSumClipY = a.Length > 17 ? a[17] : 0f,
                pixelCount = pixelCount,
            };
        }
    }
}
