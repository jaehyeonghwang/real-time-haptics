using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Streaming version of HapticLens haptic.create_hap_signal():
    ///   envelope  = (s - min) / max(max - min, 0.05)
    ///   accel     = diff(s)  (per frame)
    ///   frequency = 220 + 180 * accel
    ///   output    = sin(cumsum(2 pi f / fs)) * envelope
    /// This class produces one (envelope, frequency) pair per analysis frame. The outputs render the carrier
    /// (audio actuators) or send amplitude + frequency to the controller runtime.
    /// </summary>
    public sealed class HapticSignalSynthesizer
    {
        readonly SlidingExtrema _max = new SlidingExtrema(true);
        readonly SlidingExtrema _min = new SlidingExtrema(false);
        float _prevSignal;
        bool _hasPrev;

        public void Reset()
        {
            _max.Clear();
            _min.Clear();
            _hasPrev = false;
            _prevSignal = 0f;
        }

        /// <param name="forceAbsolute">Use the Absolute envelope (signal x absoluteGain) whatever s.envelopeMode says
        /// (global scale: the signal is already on one fixed scale for every object).</param>
        public HapticFrame Push(float signal, double time, float analysisRate, SynthesisSettings s, bool forceAbsolute = false)
        {
            float envelope;
            if (s.envelopeMode == EnvelopeMode.SlidingMinMax && !forceAbsolute)
            {
                float hi = _max.Push(time, signal, s.envelopeWindowSec);
                float lo = _min.Push(time, signal, s.envelopeWindowSec);
                float range = Mathf.Max(hi - lo, s.envelopeRangeFloor);
                envelope = Mathf.Clamp01((signal - lo) / range);
            }
            else
            {
                envelope = Mathf.Clamp01(signal * s.absoluteGain);
            }

            float derivative = 0f;
            if (_hasPrev)
            {
                float perFrame = signal - _prevSignal;
                float refFps = s.derivativeReferenceFps > 0f ? s.derivativeReferenceFps : analysisRate;
                derivative = perFrame * analysisRate / refFps;
            }
            _prevSignal = signal;
            _hasPrev = true;

            float freq = s.baseFrequencyHz + s.frequencySpanHz * derivative;
            freq = Mathf.Clamp(freq, s.frequencyClampHz.x, s.frequencyClampHz.y);

            float amplitude = envelope < s.noiseGate ? 0f : envelope;
            amplitude = Mathf.Clamp01(amplitude * s.outputGain);

            return new HapticFrame
            {
                active = true,
                signal = signal,
                envelope = envelope,
                derivative = derivative,
                frequencyHz = freq,
                amplitude = amplitude,
            };
        }
    }
}
