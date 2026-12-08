using UnityEngine;

namespace HapticLens
{
    /// <summary>Scrolling plot of the haptic signal, amplitude and carrier frequency, drawn into a small texture.</summary>
    public sealed class HapticSignalPlot
    {
        public readonly int width, height;
        public Texture2D Texture { get; }

        readonly Color32[] _pixels;
        readonly float[] _env, _sig, _freq, _out;
        bool _hasOut;
        int _head;
        bool _dirty = true;

        static readonly Color32 Bg = new Color32(20, 20, 24, 230);
        static readonly Color32 Grid = new Color32(45, 45, 52, 255);
        public static readonly Color32 SignalColor = new Color32(90, 200, 255, 255);
        public static readonly Color32 AmplitudeColor = new Color32(255, 200, 40, 255);
        public static readonly Color32 FrequencyColor = new Color32(255, 90, 160, 255);
        public static readonly Color32 OutputColor = new Color32(245, 245, 245, 255);

        public HapticSignalPlot(int width, int height)
        {
            this.width = width;
            this.height = height;
            _pixels = new Color32[width * height];
            _env = new float[width];
            _sig = new float[width];
            _freq = new float[width];
            _out = new float[width];
            Texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "HapticLens Signal Plot"
            };
        }

        /// <param name="output">Amplitude actually sent (GatedHybrid), or negative when not available.</param>
        public void Push(in HapticFrame f, float output = -1f)
        {
            _out[_head] = output;
            if (output >= 0f) _hasOut = true;
            _env[_head] = f.amplitude;
            _sig[_head] = f.signal;
            _freq[_head] = f.frequencyHz;
            _head = (_head + 1) % width;
            _dirty = true;
        }

        /// <summary>Uploads the plot if new frames arrived since the last call.</summary>
        public void Redraw()
        {
            if (!_dirty) return;
            _dirty = false;
            for (int y = 0; y < height; y++)
            {
                var c = (y == height / 2 || y == height / 4 || y == 3 * height / 4) ? Grid : Bg;
                for (int x = 0; x < width; x++) _pixels[y * width + x] = c;
            }
            for (int x = 0; x < width; x++)
            {
                int i = (_head + x) % width;
                Plot(x, _sig[i], SignalColor);
                Plot(x, Mathf.InverseLerp(40f, 400f, _freq[i]), FrequencyColor);
                Plot(x, _env[i], AmplitudeColor);
                if (_hasOut && _out[i] >= 0f) Plot(x, _out[i], OutputColor);
            }
            Texture.SetPixels32(_pixels);
            Texture.Apply(false);
        }

        void Plot(int x, float v, Color32 c)
        {
            int y = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(v) * (height - 1)), 0, height - 1);
            _pixels[y * width + x] = c;
            if (y > 0) _pixels[(y - 1) * width + x] = c;
        }

        public void Dispose()
        {
            if (Texture == null) return;
            if (Application.isPlaying) Object.Destroy(Texture);
            else Object.DestroyImmediate(Texture);
        }
    }
}
