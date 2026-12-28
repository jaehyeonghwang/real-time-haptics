using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// The front monitor shows a neutral ring in experiment 1. In experiment 2 it shows the source that
    /// will act (ball, hammer, machine: Source Known) or a neutral ring of the same size (Source Unknown). With a temporal
    /// cue it flashes 3, 2, 1 on successive beats. The event is on the next, silent beat. The icons
    /// are drawn here (white line art on the dark screen, all the same size and colour), so nothing but the shape tells
    /// them apart.
    /// </summary>
    public class EventStudyMonitor : MonoBehaviour
    {
        [Tooltip("Quad that shows the icon (a transparent unlit material).")]
        public Renderer icon;
        [Tooltip("Where the countdown digit or the Self signal appears (right tile).")]
        public Transform countAnchor;
        public float digitSize = 0.011f;
        [Range(32, 512)] public int iconPixels = 256;

        public const int Neutral = 3;

        Texture2D[] _icons;
        TextMesh _count;
        MaterialPropertyBlock _mpb;
        double _eventAt = -1;
        bool _countOn;

        /// <summary>The time (Time.timeAsDouble) the countdown runs to, or -1.</summary>
        public double EventAt => _eventAt;
        public int Digit { get; private set; }
        public bool GoLit { get; private set; }

        // Do not put an extra visual transient at the time of contact. The last half
        // second is blank in both conditions, while the icon remains unchanged.
        public static int DigitAt(double secondsLeft, bool cued)
        {
            if (!cued || secondsLeft <= 0.5 || secondsLeft > 3) return 0;
            int beat = (int)System.Math.Ceiling(secondsLeft);
            return beat - secondsLeft < 0.5 ? beat : 0;
        }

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
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Malgun Gothic", "맑은 고딕", "Arial" }, 96);
                _count.font = font;
                go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                _count.fontSize = 96;
                _count.characterSize = digitSize;
                _count.fontStyle = FontStyle.Bold;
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

        /// <summary>Mirror the Self button's yellow lamp in the participant's field of view.</summary>
        public void ShowGoLight(bool lit)
        {
            if (GoLit == lit || _count == null) return;
            GoLit = lit;
            _count.color = lit ? new Color(1f, 0.82f, 0.04f) : Color.white;
            _count.text = lit ? "●" : "";
        }

        /// <summary>Blank screen: no icon, no digit.</summary>
        public void Clear()
        {
            if (icon != null) icon.enabled = false;
            _countOn = false;
            _eventAt = -1;
            Digit = 0;
            ShowGoLight(false);
            if (_count != null) _count.text = "";
        }

        void Update()
        {
            if (_count == null) return;
            int next = DigitAt(_eventAt - Time.timeAsDouble, _countOn);
            if (next == Digit) return;
            Digit = next;
            _count.text = next > 0 ? next.ToString() : "";
        }

        // ------------------------------------------------------------------ icons

        /// <summary>White line art on a transparent background, from signed distances (antialiased). 0 ball drop,
        /// 1 hammer, 2 machine, 3 neutral ring.</summary>
        public static Texture2D DrawIcon(int kind, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, name = $"Monitor Icon {kind}" };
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
            tex.Apply(true, true); // with mip levels: the icon is seen small in the headset
            return tex;
        }

        // The three sources stand on the same plate line; every stroke has about the same weight, so the icons differ
        // in shape only. Coordinates: -1..1, y up.
        static float Shape(int kind, Vector2 p)
        {
            float plate = Box(p, new Vector2(0f, -0.74f), new Vector2(0.84f, 0.055f), 0f, 0.055f);
            switch (kind)
            {
                case 0: // a ball falling onto the plate, three streaks behind it
                    return Min(plate, Circle(p, new Vector2(0f, -0.30f), 0.27f),
                               Seg(p, new Vector2(-0.17f, 0.20f), new Vector2(-0.17f, 0.50f), 0.035f),
                               Seg(p, new Vector2(0f, 0.14f), new Vector2(0f, 0.74f), 0.035f),
                               Seg(p, new Vector2(0.17f, 0.20f), new Vector2(0.17f, 0.50f), 0.035f));
                case 1: // a hammer with its face on the plate, two arcs where it swings
                {
                    const float tilt = 18f;
                    var head = new Vector2(-0.40f, -0.34f);
                    var along = new Vector2(Mathf.Cos(tilt * Mathf.Deg2Rad), Mathf.Sin(tilt * Mathf.Deg2Rad));
                    return Min(plate, Box(p, head, new Vector2(0.17f, 0.33f), tilt, 0.05f),
                               Seg(p, head, head + 1.05f * along, 0.062f),
                               Arc(p, head, 1.22f, 0.034f, tilt + 14f, tilt + 34f),
                               Arc(p, head, 1.44f, 0.034f, tilt + 16f, tilt + 32f));
                }
                case 2: // a machine (vented housing with a cap) shaking on the plate
                {
                    var c = new Vector2(0f, -0.30f);
                    float body = Box(p, c, new Vector2(0.42f, 0.31f), 0f, 0.09f);
                    float slots = Min(Box(p, c + new Vector2(0f, 0.13f), new Vector2(0.24f, 0.036f), 0f, 0.036f),
                                      Box(p, c, new Vector2(0.24f, 0.036f), 0f, 0.036f),
                                      Box(p, c - new Vector2(0f, 0.13f), new Vector2(0.24f, 0.036f), 0f, 0.036f));
                    return Min(plate, Mathf.Max(body, -slots),
                               Box(p, new Vector2(-0.26f, -0.645f), new Vector2(0.09f, 0.04f)), Box(p, new Vector2(0.26f, -0.645f), new Vector2(0.09f, 0.04f)),
                               Box(p, new Vector2(0f, 0.10f), new Vector2(0.07f, 0.09f)), Box(p, new Vector2(0f, 0.21f), new Vector2(0.22f, 0.05f), 0f, 0.05f),
                               Min(Arc(p, c, 0.66f, 0.034f, -26f, 26f), Arc(p, c, 0.84f, 0.034f, -18f, 18f),
                                   Arc(p, c, 0.66f, 0.034f, 154f, 206f), Arc(p, c, 0.84f, 0.034f, 162f, 198f)));
                }
                default: // neutral: a ring of the same size, no source
                    return Mathf.Abs((p - new Vector2(0f, -0.12f)).magnitude - 0.5f) - 0.068f;
            }
        }

        static float Min(params float[] d)
        {
            float m = d[0];
            for (int i = 1; i < d.Length; i++) m = Mathf.Min(m, d[i]);
            return m;
        }

        static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        /// <summary>Signed distance to a box with half size <paramref name="h"/> and corner radius <paramref name="r"/>,
        /// turned <paramref name="deg"/> degrees counter-clockwise about its centre.</summary>
        static float Box(Vector2 p, Vector2 c, Vector2 h, float deg = 0f, float r = 0f)
        {
            p -= c;
            float a = -deg * Mathf.Deg2Rad, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            p = new Vector2(p.x * cs - p.y * sn, p.x * sn + p.y * cs);
            var d = new Vector2(Mathf.Abs(p.x) - (h.x - r), Mathf.Abs(p.y) - (h.y - r));
            return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f) - r;
        }

        /// <summary>A line from a to b with round ends, half width w.</summary>
        static float Seg(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude - w;
        }

        /// <summary>A piece of a ring about c (radius r, half width w) from angle a0 to a1 (degrees, counter-clockwise
        /// from +x), with round ends.</summary>
        static float Arc(Vector2 p, Vector2 c, float r, float w, float a0, float a1)
        {
            p -= c;
            float mid = (a0 + a1) * 0.5f * Mathf.Deg2Rad, half = (a1 - a0) * 0.5f * Mathf.Deg2Rad;
            float cs = Mathf.Cos(mid), sn = Mathf.Sin(mid);
            var q = new Vector2(p.x * cs + p.y * sn, Mathf.Abs(-p.x * sn + p.y * cs));
            if (Mathf.Atan2(q.y, q.x) <= half) return Mathf.Abs(p.magnitude - r) - w;
            return (q - new Vector2(r * Mathf.Cos(half), r * Mathf.Sin(half))).magnitude - w;
        }
    }
}
