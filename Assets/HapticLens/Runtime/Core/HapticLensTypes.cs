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
        public LensMode lensMode = LensMode.HandCentered;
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
        public int pixelCount;

        public const int FloatCount = 12;

        public static MotionStats FromArray(float[] a, int pixelCount)
        {
            return new MotionStats
            {
                sumMag = a[0], maxMag = a[1], minMag = a[2], roiCount = a[3],
                roiSumMag = a[4], roiSumMag2 = a[5], roiSumClip = a[6], roiSumClip2 = a[7],
                roiSumNx = a[8], roiSumNy = a[9], sumNx = a[10], sumNy = a[11],
                pixelCount = pixelCount,
            };
        }
    }
}
