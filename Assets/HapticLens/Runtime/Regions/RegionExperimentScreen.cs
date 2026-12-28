using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// The participant's screen in the experiment lobby (<see cref="RegionExperiment"/>): a board in front of the head
    /// with a title, a body text and, while rating, a row of numbered boxes with the two anchor labels. Built at run
    /// time on the UI layer; plain TextMesh with a system font that has Korean glyphs. Buttons, boxes and the slider's
    /// knob are quads with a rounded shape drawn into a texture (tinted per renderer); the texts lie above them.
    /// </summary>
    public class RegionExperimentScreen
    {
        const int UiLayer = 5;
        const float Distance = 1.1f;

        readonly Transform _root;
        readonly TextMesh _title, _body, _footer, _low, _high;
        readonly Transform[] _boxes;
        readonly TextMesh[] _numbers;
        readonly Renderer[] _boxRenderers;
        readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();
        bool _placed;

        static readonly Color Board = new Color(0.1f, 0.11f, 0.13f);
        static readonly Color Box = new Color(0.28f, 0.3f, 0.34f);
        static readonly Color Picked = new Color(1f, 0.78f, 0.2f);

        public Transform Root => _root;

        public RegionExperimentScreen(Transform parent, Material colorMaterial, int maxPoints)
        {
            var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 64);
            if (colorMaterial == null) colorMaterial = new Material(Shader.Find("Unlit/Color"));
            _font = font;
            _colorMaterial = colorMaterial;

            _root = new GameObject("[Experiment Screen]") { layer = UiLayer }.transform;
            _root.SetParent(parent, false);
            _board = Quad("Board", new Vector3(0f, 0f, 0.01f), new Vector2(1.2f, 0.74f), colorMaterial, Board);
            // a thin line in the accent colour along the top of the board (it goes with the board)
            var accent = Quad("Board Accent", new Vector3(0f, 0.5f - 0.5f * 0.012f, -0.0005f), new Vector2(1f, 0.012f), colorMaterial, Picked);
            accent.transform.SetParent(_board.transform, false);
            _title = Text(font, "Title", new Vector3(0f, 0.31f, 0f), 0.0085f, TextAnchor.UpperCenter, new Color(1f, 0.82f, 0.32f));
            _title.fontStyle = FontStyle.Bold;
            _body = Text(font, "Body", new Vector3(0f, 0.2f, 0f), 0.0062f, TextAnchor.UpperCenter, new Color(0.96f, 0.96f, 0.95f));
            _body.lineSpacing = 1.12f;
            _footer = Text(font, "Footer", new Vector3(0f, -0.3f, 0f), 0.0045f, TextAnchor.LowerCenter, new Color(0.65f, 0.67f, 0.7f));
            _low = Text(font, "Low", Vector3.zero, 0.0045f, TextAnchor.UpperCenter, new Color(0.8f, 0.82f, 0.85f));
            _high = Text(font, "High", Vector3.zero, 0.0045f, TextAnchor.UpperCenter, new Color(0.8f, 0.82f, 0.85f));

            _boxes = new Transform[maxPoints];
            _numbers = new TextMesh[maxPoints];
            _boxRenderers = new Renderer[maxPoints];
            for (int i = 0; i < maxPoints; i++)
            {
                var q = Shape($"Box {i + 1}", new Vector2(0.095f, 0.095f), 0.016f, Box);
                _boxes[i] = q.transform;
                _boxRenderers[i] = q.GetComponent<Renderer>();
                _numbers[i] = Text(font, $"Number {i + 1}", Vector3.zero, 0.007f, TextAnchor.MiddleCenter, Color.white);
                _numbers[i].fontStyle = FontStyle.Bold;
                _numbers[i].text = (i + 1).ToString();
            }
            ShowScale(0, -1, null, null);
            _root.gameObject.SetActive(false);
        }

        GameObject _board;

        /// <summary>Shows or hides the dark board behind the text (off: only the text and the scale float in view).</summary>
        public void SetBoard(bool on)
        {
            if (_board != null) _board.SetActive(on);
        }

        public void Hide()
        {
            _root.gameObject.SetActive(false);
            _placed = false;
        }

        /// <summary>A text page (no scale).</summary>
        public void ShowText(string title, string body, string footer)
        {
            _root.gameObject.SetActive(true);
            _title.text = title;
            _body.text = Wrap(body, 30);
            _footer.text = footer;
            ShowScale(0, -1, null, null);
            HideExtras();
        }

        /// <summary>A rating page: <paramref name="points"/> boxes, <paramref name="selected"/> highlighted (0-based).</summary>
        public void ShowRating(string title, string question, int points, int selected, string low, string high, string footer)
        {
            _root.gameObject.SetActive(true);
            _title.text = title;
            _body.text = Wrap(question, 26);
            _footer.text = footer;
            HideExtras();
            ShowScale(points, selected, low, high);
        }

        void ShowScale(int points, int selected, string low, string high)
        {
            const float step = 0.125f, y = -0.1f;
            float x0 = -0.5f * step * (points - 1);
            for (int i = 0; i < _boxes.Length; i++)
            {
                bool on = i < points;
                _boxes[i].gameObject.SetActive(on);
                _numbers[i].gameObject.SetActive(on);
                if (!on) continue;
                var p = new Vector3(x0 + i * step, y, 0.005f);
                _boxes[i].localPosition = p;
                _numbers[i].transform.localPosition = new Vector3(p.x, p.y, 0f);
                _mpb.SetColor("_Color", i == selected ? Picked : Box);
                _boxRenderers[i].SetPropertyBlock(_mpb);
                _numbers[i].color = i == selected ? Color.black : Color.white;
            }
            bool anchors = points > 0;
            _low.gameObject.SetActive(anchors);
            _high.gameObject.SetActive(anchors);
            if (!anchors) return;
            _low.text = Wrap(low ?? "", 12);
            _high.text = Wrap(high ?? "", 12);
            _low.transform.localPosition = new Vector3(x0, y - 0.065f, 0f);
            _high.transform.localPosition = new Vector3(-x0, y - 0.065f, 0f);
        }

        // ------------------------------------------------------------------ slider and options (event study)

        Transform _track, _fill, _knob, _knobDot;
        readonly Transform[] _ticks = new Transform[5];
        TextMesh _value;
        Transform[] _options = new Transform[0];
        Renderer[] _optionRenderers = new Renderer[0];
        TextMesh[] _optionTexts = new TextMesh[0];
        Font _font;
        Material _colorMaterial;

        /// <summary>A continuous 0..100 scale: <paramref name="value"/> &lt; 0 = nothing chosen yet (no knob).</summary>
        public void ShowSlider(string title, string question, float value, string low, string high, string footer)
        {
            ShowText(title, "", footer);
            _body.text = Wrap(question, 26);
            EnsureExtras();
            HideExtras();
            const float width = 0.9f, y = -0.09f, thick = 0.014f;
            _track.gameObject.SetActive(true);
            _track.localPosition = new Vector3(0f, y, 0.005f);
            _track.localScale = new Vector3(width, thick, 1f);
            for (int i = 0; i < _ticks.Length; i++)
            {
                // marks at 0, 25, 50, 75 and 100 under the track
                _ticks[i].gameObject.SetActive(true);
                _ticks[i].localPosition = new Vector3((i / 4f - 0.5f) * width, y - 0.022f, 0.005f);
            }
            bool has = value >= 0f;
            _fill.gameObject.SetActive(has);
            _knob.gameObject.SetActive(has);
            _knobDot.gameObject.SetActive(has);
            _value.gameObject.SetActive(true);
            float x = 0f;
            if (has)
            {
                float u = Mathf.Clamp(value, 0f, 100f) / 100f;
                x = (u - 0.5f) * width;
                // the part of the track up to the knob is filled
                _fill.localPosition = new Vector3(0.5f * (x - 0.5f * width), y, 0.004f);
                _fill.localScale = new Vector3(Mathf.Max(0.0001f, u * width), thick, 1f);
                _knob.localPosition = new Vector3(x, y, 0.003f);
                _knobDot.localPosition = new Vector3(x, y, 0.002f);
                _value.text = Mathf.RoundToInt(value).ToString();
            }
            else _value.text = "-";
            // the number stands over the knob
            _value.transform.localPosition = new Vector3(x, y + 0.075f, 0f);
            _low.gameObject.SetActive(true);
            _high.gameObject.SetActive(true);
            _low.text = Wrap("0\n" + (low ?? ""), 12);
            _high.text = Wrap("100\n" + (high ?? ""), 12);
            _low.transform.localPosition = new Vector3(-0.5f * width, y - 0.045f, 0f);
            _high.transform.localPosition = new Vector3(0.5f * width, y - 0.045f, 0f);
        }

        /// <summary>Up to 4 labelled choices side by side, <paramref name="selected"/> highlighted (0-based, -1 none).</summary>
        public void ShowOptions(string title, string question, string[] labels, int selected, string footer)
        {
            ShowText(title, "", footer);
            _body.text = Wrap(question, 26);
            EnsureExtras();
            HideExtras();
            int n = Mathf.Min(labels.Length, _options.Length);
            float w = n <= 2 ? 0.4f : n == 3 ? 0.33f : 0.26f, gap = 0.02f, y = -0.1f;
            float x0 = -0.5f * (n * w + (n - 1) * gap) + 0.5f * w;
            for (int i = 0; i < n; i++)
            {
                _options[i].gameObject.SetActive(true);
                _optionTexts[i].gameObject.SetActive(true);
                var p = new Vector3(x0 + i * (w + gap), y, 0.005f);
                _options[i].localPosition = p;
                _options[i].localScale = new Vector3(w, 0.14f, 1f);
                Reshape(_optionRenderers[i], new Vector2(w, 0.14f), 0.024f);
                _mpb.SetColor("_Color", i == selected ? Picked : Box);
                _optionRenderers[i].SetPropertyBlock(_mpb);
                _optionTexts[i].transform.localPosition = new Vector3(p.x, p.y, 0f);
                _optionTexts[i].text = Wrap(labels[i], n <= 2 ? 12 : 8);
                _optionTexts[i].color = i == selected ? Color.black : Color.white;
            }
        }

        void EnsureExtras()
        {
            if (_track != null) return;
            _track = Quad("Slider Track", Vector3.zero, Vector2.one, _colorMaterial, Box).transform;
            _fill = Quad("Slider Fill", Vector3.zero, Vector2.one, _colorMaterial, Picked).transform;
            for (int i = 0; i < _ticks.Length; i++)
                _ticks[i] = Quad($"Slider Tick {i}", Vector3.zero, new Vector2(0.004f, 0.012f), _colorMaterial, Box).transform;
            _knob = Shape("Slider Knob", new Vector2(0.056f, 0.056f), 0.028f, Picked).transform;
            _knobDot = Shape("Slider Knob Dot", new Vector2(0.02f, 0.02f), 0.01f, Board).transform;
            _knobDot.GetComponent<Renderer>().sortingOrder = 2;
            _value = Text(_font, "Slider Value", Vector3.zero, 0.01f, TextAnchor.MiddleCenter, Picked);
            _value.fontStyle = FontStyle.Bold;
            _options = new Transform[4];
            _optionRenderers = new Renderer[4];
            _optionTexts = new TextMesh[4];
            for (int i = 0; i < 4; i++)
            {
                var q = Shape($"Option {i + 1}", new Vector2(0.4f, 0.14f), 0.024f, Box);
                _options[i] = q.transform;
                _optionRenderers[i] = q.GetComponent<Renderer>();
                _optionTexts[i] = Text(_font, $"Option Text {i + 1}", Vector3.zero, 0.0052f, TextAnchor.MiddleCenter, Color.white);
            }
            HideExtras();
        }

        void HideExtras()
        {
            if (_track == null) return;
            _track.gameObject.SetActive(false);
            _fill.gameObject.SetActive(false);
            _knob.gameObject.SetActive(false);
            _knobDot.gameObject.SetActive(false);
            foreach (var t in _ticks) t.gameObject.SetActive(false);
            _value.gameObject.SetActive(false);
            for (int i = 0; i < _options.Length; i++)
            {
                _options[i].gameObject.SetActive(false);
                _optionTexts[i].gameObject.SetActive(false);
            }
        }

        /// <summary>Keeps the board in front of the head (placed level at eye height, follows when the head turns away).</summary>
        public void Follow(Camera head)
        {
            if (head == null || !_root.gameObject.activeSelf) return;
            var h = head.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(h.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(h.up, Vector3.up);
            fwd.Normalize();
            Vector3 goal = h.position + fwd * Distance;
            bool far = !_placed || Vector3.Angle(fwd, Vector3.ProjectOnPlane(_root.position - h.position, Vector3.up)) > 30f
                       || Mathf.Abs((_root.position - h.position).magnitude - Distance) > 0.4f;
            if (!_placed) _root.position = goal;
            else if (far) _root.position = Vector3.Lerp(_root.position, goal, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f));
            _placed = true;
            Vector3 look = _root.position - h.position;
            look.y = 0f;
            if (look.sqrMagnitude > 1e-6f) _root.rotation = Quaternion.LookRotation(look, Vector3.up);
        }

        GameObject Quad(string name, Vector3 pos, Vector2 size, Material mat, Color color)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            q.layer = UiLayer;
            Object.Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(_root, false);
            q.transform.localPosition = pos;
            q.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            _mpb.SetColor("_Color", color);
            r.SetPropertyBlock(_mpb);
            return q;
        }

        // ------------------------------------------------------------------ rounded shapes

        Shader _shapeShader;
        bool _shapeShaderLooked;
        readonly Dictionary<long, Texture2D> _shapeTextures = new Dictionary<long, Texture2D>();

        /// <summary>A quad of <paramref name="size"/> (metres) with corners rounded by <paramref name="radius"/>: the
        /// shape is in a texture, the colour is set per renderer. Without the sprite shader it is a plain quad.</summary>
        GameObject Shape(string name, Vector2 size, float radius, Color color)
        {
            if (!_shapeShaderLooked)
            {
                _shapeShader = Shader.Find("Sprites/Default");
                _shapeShaderLooked = true;
            }
            if (_shapeShader == null) return Quad(name, Vector3.zero, size, _colorMaterial, color);
            var q = Quad(name, Vector3.zero, size, new Material(_shapeShader), color);
            var r = q.GetComponent<Renderer>();
            r.sortingOrder = 1; // above the board, under the texts
            Reshape(r, size, radius);
            return q;
        }

        /// <summary>Fits the rounded shape of a quad to its size (a stretched texture would stretch the corners).</summary>
        void Reshape(Renderer r, Vector2 size, float radius)
        {
            if (_shapeShader == null || r.sharedMaterial.shader != _shapeShader) return;
            const int w = 192;
            int h = Mathf.Clamp(Mathf.RoundToInt(w * size.y / size.x), 8, 512);
            float rad = Mathf.Min(radius / size.x * w, 0.5f * Mathf.Min(w, h));
            long key = ((long)h << 20) | (long)Mathf.RoundToInt(rad * 16f);
            if (!_shapeTextures.TryGetValue(key, out var tex))
            {
                tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, name = "Rounded Shape" };
                var px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        // signed distance to the rounded box, in pixels
                        float dx = Mathf.Abs(x + 0.5f - 0.5f * w) - (0.5f * w - rad), dy = Mathf.Abs(y + 0.5f - 0.5f * h) - (0.5f * h - rad);
                        float d = new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f) - rad;
                        px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(0.5f - d) * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply(true, true);
                _shapeTextures[key] = tex;
            }
            if (r.sharedMaterial.mainTexture != tex) r.sharedMaterial.mainTexture = tex;
        }

        TextMesh Text(Font font, string name, Vector3 pos, float size, TextAnchor anchor, Color color)
        {
            var go = new GameObject(name) { layer = UiLayer };
            go.transform.SetParent(_root, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material;
            mr.sortingOrder = 3; // above the rounded shapes
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = anchor;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            tm.richText = true;
            return tm;
        }

        /// <summary>Line breaks at spaces so no line is longer than maxChars (existing line breaks are kept). A paragraph
        /// that needs several lines is broken into lines of about the same length, so no single word is left alone.</summary>
        static string Wrap(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length + 8);
            bool first = true;
            foreach (var para in text.Split('\n'))
            {
                if (!first) sb.Append('\n');
                first = false;
                var words = para.Split(' ');
                int lines = Lines(words, maxChars), width = maxChars;
                // the narrowest width that still needs no more lines
                while (lines > 1 && width > 4 && Lines(words, width - 1) == lines) width--;
                int line = 0;
                foreach (var word in words)
                {
                    if (line > 0 && line + 1 + word.Length > width) { sb.Append('\n'); line = 0; }
                    else if (line > 0) { sb.Append(' '); line++; }
                    sb.Append(word);
                    line += word.Length;
                }
            }
            return sb.ToString();
        }

        static int Lines(string[] words, int maxChars)
        {
            int lines = 1, line = 0;
            foreach (var word in words)
            {
                if (line > 0 && line + 1 + word.Length > maxChars) { lines++; line = 0; }
                else if (line > 0) line++;
                line += word.Length;
            }
            return lines;
        }
    }
}
