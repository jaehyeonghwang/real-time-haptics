using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Experiment 2: the monitor in front of the participant. From the start of a trial it shows an icon: the source that
    /// will act (ball, hammer, machine: Source Known) or a neutral ring of the same size (Source Unknown). With a temporal
    /// cue it counts 3, 2, 1 over the last three seconds before the event; the event comes when the 1 goes out. The icons
    /// are drawn here (white line art on the dark screen, all the same size and colour), so nothing but the shape tells
    /// them apart.
    /// </summary>
    public class EventStudyMonitor : MonoBehaviour
    {
        [Tooltip("Quad that shows the icon (a transparent unlit material).")]
        public Renderer icon;
        [Tooltip("Where the countdown digit stands (under the icon).")]
        public Transform countAnchor;
        public float digitSize = 0.0045f;
        [Range(32, 512)] public int iconPixels = 128;

        public const int Neutral = 3;

        Texture2D[] _icons;
        TextMesh _count;
        MaterialPropertyBlock _mpb;
        double _eventAt = -1;
        bool _countOn;

        /// <summary>The time (Time.timeAsDouble) the countdown runs to, or -1.</summary>
        public double EventAt => _eventAt;

        void Awake()
        {
            Build();
            Clear();
        }

        void Build()
        {
            if (_icons != null) return;
            _icons = new Texture2D[4];
            for (int k = 0; k < _icons.Length; k++) _icons[k] = DrawIcon(k, iconPixels);
            if (countAnchor != null && _count == null)
            {
                var go = new GameObject("Countdown") { layer = countAnchor.gameObject.layer };
                go.transform.SetParent(countAnchor, false);
                _count = go.AddComponent<TextMesh>();
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Arial" }, 96);
                _count.font = font;
                go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                _count.fontSize = 96;
                _count.characterSize = digitSize;
                _count.anchor = TextAnchor.MiddleCenter;
                _count.alignment = TextAlignment.Center;
                _count.color = Color.white;
                _count.text = "";
            }
        }

        /// <summary>Shows the icon of <paramref name="stimulus"/> (known source) or the neutral ring.</summary>
        public void Show(EventStimulus stimulus, bool known)
        {
            Build();
            int k = !known ? Neutral : stimulus == EventStimulus.Hammer ? 1 : stimulus == EventStimulus.Machine ? 2 : 0;
            if (icon == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            icon.GetPropertyBlock(_mpb);
            _mpb.SetTexture("_MainTex", _icons[k]);
            icon.SetPropertyBlock(_mpb);
            icon.enabled = true;
        }

        /// <summary>The countdown to <paramref name="eventAt"/> (Time.timeAsDouble): 3, 2, 1 in the last three seconds,
        /// when <paramref name="on"/>; otherwise no digits.</summary>
        public void Countdown(double eventAt, bool on)
        {
            _eventAt = eventAt;
            _countOn = on;
            Update();
        }

        /// <summary>Blank screen: no icon, no digit.</summary>
        public void Clear()
        {
            if (icon != null) icon.enabled = false;
            _countOn = false;
            _eventAt = -1;
            if (_count != null) _count.text = "";
        }

        void Update()
        {
            if (_count == null) return;
            double rem = _eventAt - Time.timeAsDouble;
            _count.text = _countOn && rem > 0 && rem <= 3 ? Mathf.CeilToInt((float)rem).ToString() : "";
        }

        // ------------------------------------------------------------------ icons

        /// <summary>White line art on a transparent background, from signed distances (antialiased). 0 ball drop,
        /// 1 hammer, 2 machine, 3 neutral ring.</summary>
        public static Texture2D DrawIcon(int kind, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = $"Monitor Icon {kind}" };
            var px = new Color32[size * size];
            float aa = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                float a = Mathf.Clamp01(0.5f - Shape(kind, p) * aa);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static float Shape(int kind, Vector2 p)
        {
            float plate = Box(p, new Vector2(0f, -0.72f), new Vector2(0.82f, 0.06f));
            switch (kind)
            {
                case 0: // ball falling onto the plate
                    return Min(plate, Circle(p, new Vector2(0f, 0.22f), 0.27f),
                               Box(p, new Vector2(0f, -0.2f), new Vector2(0.03f, 0.07f)), Box(p, new Vector2(0f, -0.42f), new Vector2(0.03f, 0.05f)));
                case 1: // hammer striking the plate
                    return Min(plate, Box(p, new Vector2(-0.1f, -0.42f), new Vector2(0.3f, 0.15f)),
                               Box(p, new Vector2(0.077f, 0.11f), new Vector2(0.06f, 0.42f), -25f),
                               Box(p, new Vector2(-0.55f, -0.56f), new Vector2(0.025f, 0.07f), 35f), Box(p, new Vector2(0.35f, -0.56f), new Vector2(0.025f, 0.07f), -35f));
                case 2: // machine with a rotor, shaking
                    return Min(plate, Box(p, new Vector2(0f, -0.36f), new Vector2(0.35f, 0.23f)) - 0.05f,
                               Box(p, new Vector2(0f, -0.04f), new Vector2(0.04f, 0.07f)), Box(p, new Vector2(0f, 0.06f), new Vector2(0.3f, 0.04f)),
                               Box(p, new Vector2(0.2f, 0.15f), new Vector2(0.07f, 0.06f)),
                               Box(p, new Vector2(-0.6f, -0.36f), new Vector2(0.03f, 0.18f)), Box(p, new Vector2(0.6f, -0.36f), new Vector2(0.03f, 0.18f)),
                               Box(p, new Vector2(-0.74f, -0.36f), new Vector2(0.03f, 0.11f)), Box(p, new Vector2(0.74f, -0.36f), new Vector2(0.03f, 0.11f)));
                default: // neutral: a ring of the same size, no source
                    return Mathf.Abs((p - new Vector2(0f, -0.05f)).magnitude - 0.5f) - 0.07f;
            }
        }

        static float Min(params float[] d)
        {
            float m = d[0];
            for (int i = 1; i < d.Length; i++) m = Mathf.Min(m, d[i]);
            return m;
        }

        static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        /// <summary>Signed distance to a box with half size <paramref name="h"/>, turned <paramref name="deg"/> degrees
        /// counter-clockwise about its centre.</summary>
        static float Box(Vector2 p, Vector2 c, Vector2 h, float deg = 0f)
        {
            p -= c;
            float a = -deg * Mathf.Deg2Rad, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            p = new Vector2(p.x * cs - p.y * sn, p.x * sn + p.y * cs);
            var d = new Vector2(Mathf.Abs(p.x) - h.x, Mathf.Abs(p.y) - h.y);
            return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f);
        }
    }
}
