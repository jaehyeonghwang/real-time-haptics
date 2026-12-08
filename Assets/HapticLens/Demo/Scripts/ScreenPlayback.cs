using UnityEngine;
using UnityEngine.Video;

namespace HapticLens.Demo
{
    /// <summary>
    /// A phone screen that plays "video" - HapticLens' original use case. With a VideoClip assigned it plays
    /// the clip; otherwise it draws a procedural clip (a bouncing ball with impacts over a moving background).
    /// The trigger toggles play / pause.
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class ScreenPlayback : DemoMotionBase
    {
        public VideoClip clip;
        public int width = 96;
        public int height = 176;
        public bool playOnStart = true;

        Texture2D _tex;
        RenderTexture _videoRT;
        VideoPlayer _player;
        Color32[] _px;
        bool _playing;
        bool _triggerWasDown;
        float _t;
        Vector2 _ball, _ballVel;
        float _squash;

        void Start()
        {
            var r = GetComponent<Renderer>();
            if (clip != null)
            {
                _videoRT = new RenderTexture(512, 1024, 0) { name = "Phone Screen" };
                _player = gameObject.AddComponent<VideoPlayer>();
                _player.clip = clip;
                _player.isLooping = true;
                _player.renderMode = VideoRenderMode.RenderTexture;
                _player.targetTexture = _videoRT;
                _player.audioOutputMode = VideoAudioOutputMode.None;
                r.material.mainTexture = _videoRT;
            }
            else
            {
                _tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "Phone Screen" };
                _px = new Color32[width * height];
                r.material.mainTexture = _tex;
                _ball = new Vector2(width * 0.5f, height * 0.8f);
                _ballVel = new Vector2(35f, 0f);
            }
            SetPlaying(playOnStart);
        }

        void SetPlaying(bool play)
        {
            _playing = play;
            if (_player != null) { if (play) _player.Play(); else _player.Pause(); }
        }

        void Update()
        {
            bool down = Activation > 0.5f;
            if (down && !_triggerWasDown) SetPlaying(!_playing);
            _triggerWasDown = down;
            // Engine value: the screen is playing (the gate stays open; what plays comes from the image).
            if (_playing) RaiseEngineEvent(HapticEventKind.Custom, 0.3f, true, 1f, "video playing");
            if (_tex == null) return;
            if (_playing) Step(Time.deltaTime);
            Draw();
        }

        void Step(float dt)
        {
            _t += dt;
            _ballVel.y -= 220f * dt;
            _ball += _ballVel * dt;
            float r = 10f;
            float floor = 22f;
            if (_ball.y < floor + r) { _ball.y = floor + r; _ballVel.y = Mathf.Abs(_ballVel.y) * 0.92f; _squash = 1f; if (_ballVel.y < 60f) _ballVel.y = 190f; }
            if (_ball.x < r || _ball.x > width - r) { _ballVel.x = -_ballVel.x; _ball.x = Mathf.Clamp(_ball.x, r, width - r); }
            _squash = Mathf.Max(0f, _squash - dt * 8f);
        }

        void Draw()
        {
            int w = width, h = height;
            float shift = _t * 20f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    // scrolling diagonal stripes as background
                    bool stripe = (((int)((x + y + shift) / 8f)) & 1) == 0;
                    byte g = stripe ? (byte)40 : (byte)25;
                    _px[y * w + x] = y < 22 ? new Color32(70, 60, 50, 255) : new Color32(g, (byte)(g + 10), (byte)(g + 30), 255);
                }
            }
            float rx = 10f * (1f + _squash * 0.35f), ry = 10f * (1f - _squash * 0.35f);
            int x0 = Mathf.Max(0, (int)(_ball.x - rx - 1)), x1 = Mathf.Min(w - 1, (int)(_ball.x + rx + 1));
            int y0 = Mathf.Max(0, (int)(_ball.y - ry - 1)), y1 = Mathf.Min(h - 1, (int)(_ball.y + ry + 1));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x - _ball.x) / rx, dy = (y - _ball.y) / ry;
                    if (dx * dx + dy * dy <= 1f)
                    {
                        bool check = ((x / 3 + y / 3) & 1) == 0;
                        _px[y * w + x] = check ? new Color32(255, 210, 60, 255) : new Color32(230, 80, 40, 255);
                    }
                }
            _tex.SetPixels32(_px);
            _tex.Apply(false);
        }

        void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
            if (_videoRT != null) { _videoRT.Release(); Destroy(_videoRT); }
        }
    }
}
