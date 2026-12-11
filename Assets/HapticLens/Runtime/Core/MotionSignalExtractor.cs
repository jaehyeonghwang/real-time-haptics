using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Turns per-frame GPU statistics into signal_at_coords of HapticLens gui.py:
    ///   mag_norm = (|f| - min) / (max - min)          (global over the clip -> sliding window here)
    ///   mag_norm_sub = clip(mag_norm - frame_mean(mag_norm), 0)   (subtract_global_avg)
    ///   signal = box mean (or RMS) of mag_norm[_sub] inside the region.
    /// With use_ang_extraction the normalised vectors are averaged first and the magnitude is taken afterwards.
    /// </summary>
    public sealed class MotionSignalExtractor
    {
        readonly SlidingExtrema _max = new SlidingExtrema(true);
        readonly SlidingExtrema _min = new SlidingExtrema(false);

        public float WindowMin { get; private set; }
        public float WindowMax { get; private set; }
        public float Range { get; private set; } = 1f;
        /// <summary>Signal of the last frame before the division by the range (motion-field units).</summary>
        public float LastRaw { get; private set; }

        // Noise-floor calibration
        bool _calibrating;
        double _calibrationEnd;
        float _calibrationPeak;
        public bool IsCalibrating => _calibrating;
        public float LastCalibrationPeak { get; private set; }

        public void Reset()
        {
            _max.Clear();
            _min.Clear();
            WindowMin = 0f;
            WindowMax = 0f;
            Range = 1f;
        }

        public void BeginCalibration(double now, float seconds)
        {
            _calibrating = true;
            _calibrationEnd = now + seconds;
            _calibrationPeak = 0f;
        }

        /// <param name="fixedRange">&gt; 0: divide by this fixed range (one scale for every object, no min offset)
        /// instead of the sliding min-max window.</param>
        /// <returns>True when a calibration has just finished (see LastCalibrationPeak).</returns>
        public bool Process(in MotionStats s, ExtractionSettings x, double time, out float signal, float fixedRange = 0f)
        {
            bool calibrationDone = false;
            if (_calibrating)
            {
                float roiMean = s.roiCount > 0 ? s.roiSumMag / s.roiCount : 0f;
                _calibrationPeak = Mathf.Max(_calibrationPeak, Mathf.Max(s.maxMag * 0.25f, roiMean));
                if (time >= _calibrationEnd)
                {
                    _calibrating = false;
                    LastCalibrationPeak = _calibrationPeak;
                    calibrationDone = true;
                }
            }

            WindowMax = _max.Push(time, s.maxMag, x.normalizationWindowSec);
            WindowMin = _min.Push(time, s.minMag, x.normalizationWindowSec);
            Range = Mathf.Max(WindowMax - WindowMin, Mathf.Max(x.minMotionRange, 1e-6f));

            if (s.roiCount < 1f)
            {
                signal = 0f;
                LastRaw = 0f;
                return calibrationDone;
            }

            bool fixedScale = fixedRange > 0f;
            float cnt = s.roiCount;
            float g = fixedScale ? 0f : WindowMin;
            float r = 1f; // every formula below is linear in 1 / range: compute the raw value, divide at the end

            if (x.useAngleExtraction)
            {
                float ax = s.roiSumNx / cnt / r;
                float ay = s.roiSumNy / cnt / r;
                if (x.subtractGlobalAverage)
                {
                    ax -= s.sumNx / s.pixelCount / r;
                    ay -= s.sumNy / s.pixelCount / r;
                }
                signal = Mathf.Sqrt(ax * ax + ay * ay);
            }
            else if (x.rmsInsteadOfMean)
            {
                if (x.subtractGlobalAverage)
                {
                    signal = Mathf.Sqrt(Mathf.Max(0f, s.roiSumClip2 / cnt)) / r;
                }
                else
                {
                    float m1 = s.roiSumMag / cnt;
                    float m2 = s.roiSumMag2 / cnt;
                    signal = Mathf.Sqrt(Mathf.Max(0f, m2 - 2f * g * m1 + g * g)) / r;
                }
            }
            else
            {
                signal = x.subtractGlobalAverage
                    ? (s.roiSumClip / cnt) / r
                    : (s.roiSumMag / cnt - g) / r;
            }

            LastRaw = Mathf.Max(0f, signal);
            signal = Mathf.Clamp(signal / (fixedScale ? fixedRange : Range), 0f, 1f);
            return calibrationDone;
        }
    }
}
