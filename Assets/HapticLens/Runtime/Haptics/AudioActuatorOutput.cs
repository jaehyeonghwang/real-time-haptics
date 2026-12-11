using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Renders the HapticLens waveform sin(phase) * envelope at audio rate, for voice-coil / LRA actuators
    /// driven by an audio interface and amplifier (for example an actuator mounted on a tracked prop).
    /// This is the most faithful output: the carrier frequency follows create_hap_signal exactly, and the
    /// envelope and frequency are ramped linearly between analysis frames (the offline tool uses cubic
    /// interpolation over the whole clip, which is not causal).
    /// Left-hand frames go to audio channel 0 and right-hand frames to channel 1 (configurable).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class AudioActuatorOutput : HapticOutputBase
    {
        [Tooltip("Off (default) = nothing is played: the demo vibrates the controllers only, and the waveform " +
                 "would otherwise come out of the PC / headset speakers. On = drive an actuator through the audio output.")]
        public bool audible = false;
        [Range(0f, 1f)] public float masterVolume = 0.8f;
        [Tooltip("Audio channel that carries the left-hand signal (-1 = none).")]
        public int leftChannel = 0;
        [Tooltip("Audio channel that carries the right-hand signal (-1 = none).")]
        public int rightChannel = 1;
        [Tooltip("Write the signal to every channel regardless of hand (single actuator setups).")]
        public bool monoToAllChannels = false;
        [Tooltip("Fade out if no frame arrives within this many update periods.")]
        [Range(1f, 10f)] public float watchdogPeriods = 3f;

        class Voice
        {
            public float env, envTarget, envStep;
            public float freq = 220f, freqTarget = 220f, freqStep;
            public int rampLeft;
            public double phase;
            public int silentSamples;
        }

        readonly object _lock = new object();
        readonly Voice _left = new Voice();
        readonly Voice _right = new Voice();
        int _sampleRate = 48000;
        int _watchdogSamples = 4800;

        void Awake()
        {
            _sampleRate = AudioSettings.outputSampleRate;
            var src = GetComponent<AudioSource>();
            if (!audible)
            {
                src.playOnAwake = false;
                src.Stop();
                src.enabled = false;
                return;
            }
            src.playOnAwake = true;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 1f;
            if (!src.isPlaying) src.Play();
        }

        public override void Submit(in HapticFrame frame, float updatePeriod)
        {
            int ramp = Mathf.Max(1, Mathf.RoundToInt(updatePeriod * _sampleRate));
            lock (_lock)
            {
                _watchdogSamples = Mathf.RoundToInt(updatePeriod * watchdogPeriods * _sampleRate);
                Apply(_left, Targets(frame.hand, HapticHand.Left), frame, ramp);
                Apply(_right, Targets(frame.hand, HapticHand.Right), frame, ramp);
            }
        }

        public override void SubmitHand(in HapticFrame frame, float updatePeriod)
        {
            int ramp = Mathf.Max(1, Mathf.RoundToInt(updatePeriod * _sampleRate));
            lock (_lock)
            {
                _watchdogSamples = Mathf.RoundToInt(updatePeriod * watchdogPeriods * _sampleRate);
                if (frame.hand == HapticHand.Left && Targets(frame.hand, HapticHand.Left)) Apply(_left, true, frame, ramp);
                if (frame.hand == HapticHand.Right && Targets(frame.hand, HapticHand.Right)) Apply(_right, true, frame, ramp);
            }
        }

        static void Apply(Voice v, bool on, in HapticFrame f, int ramp)
        {
            v.envTarget = on && f.active ? f.amplitude : 0f;
            if (on && f.active) v.freqTarget = f.frequencyHz;
            v.rampLeft = ramp;
            v.envStep = (v.envTarget - v.env) / ramp;
            v.freqStep = (v.freqTarget - v.freq) / ramp;
            v.silentSamples = 0;
        }

        public override void Silence()
        {
            lock (_lock)
            {
                _left.env = _left.envTarget = 0f; _left.rampLeft = 0;
                _right.env = _right.envTarget = 0f; _right.rampLeft = 0;
            }
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            lock (_lock)
            {
                if (!audible)
                {
                    System.Array.Clear(data, 0, data.Length);
                    return;
                }
                int frames = data.Length / channels;
                for (int i = 0; i < frames; i++)
                {
                    float l = Next(_left);
                    float r = Next(_right);
                    int o = i * channels;
                    for (int c = 0; c < channels; c++)
                    {
                        float s;
                        if (monoToAllChannels) s = l + r;
                        else if (c == leftChannel) s = l;
                        else if (c == rightChannel) s = r;
                        else s = 0f;
                        data[o + c] = Mathf.Clamp(s * masterVolume, -1f, 1f);
                    }
                }
            }
        }

        float Next(Voice v)
        {
            if (v.rampLeft > 0)
            {
                v.env += v.envStep;
                v.freq += v.freqStep;
                v.rampLeft--;
            }
            else if (++v.silentSamples > _watchdogSamples)
            {
                v.env *= 0.999f; // no frames arriving: fade out
            }
            if (v.env <= 1e-5f) return 0f;
            v.phase += 2.0 * System.Math.PI * v.freq / _sampleRate;
            if (v.phase > 2.0 * System.Math.PI) v.phase -= 2.0 * System.Math.PI;
            return (float)System.Math.Sin(v.phase) * v.env;
        }
    }
}
