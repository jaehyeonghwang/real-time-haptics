using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// World-space panel for the headset: what the lens sees of the held object (the only input of the haptics),
    /// the motion field with the region of interest (yellow box), and scrolling plots of the signal, amplitude and
    /// carrier frequency. By default it floats beside the held object, turned toward the head, and only shows while
    /// something is held. Lives on the UI layer, which the lens never renders.
    /// </summary>
    public class HapticLensVRPanel : MonoBehaviour
    {
        public enum Placement { BesideHeldObject, FixedInWorld }

        public HapticLensController controller;
        public Placement placement = Placement.BesideHeldObject;
        public bool onlyWhileHolding = true;
        [Tooltip("Panel width in metres.")]
        [Range(0.1f, 0.8f)] public float width = 0.26f;
        [Tooltip("BesideHeldObject: x = outward from the holding hand's side, y = up, z = toward the head (metres).")]
        public Vector3 offset = new Vector3(0.17f, 0.07f, 0.04f);
        public Vector3 fixedPosition = new Vector3(0f, 1.4f, 1.05f);
        [Tooltip("How quickly the panel follows (1/s). Higher = stiffer.")]
        public float followSharpness = 8f;
        public bool showMotionField = true;
        [Tooltip("Optional: materials for builds (otherwise Unlit/Texture and Unlit/Color are looked up by name).")]
        public Material textureMaterial, colorMaterial;

        const int UiLayer = 5;
        const int PlotW = 256, PlotH = 64;
        // Info table under the plot, in panel units (1 = panel width): a key column and a value column.
        const float InfoLeft = -0.49f, InfoRight = 0.49f, InfoTop = -0.315f;
        const float InfoGap = 0.03f, InfoBottomPad = 0.03f;
        const float InfoCharSize = 0.0056f, InfoMinCharSize = 0.0036f;

        Transform _root;
        Material _lensMat, _fieldMat, _plotMat, _bgMat;
        Renderer _fieldQuad, _lensQuad, _bgQuad;
        TextMesh _keys, _vals, _capLens, _capField;
        MeshRenderer _keysR, _valsR;
        float _infoSize = InfoCharSize, _bgTop = 0.49f;
        readonly System.Text.StringBuilder _kb = new System.Text.StringBuilder(), _vb = new System.Text.StringBuilder();
        // MultiView: one lens image and one motion field per view.
        const int Views = HapticLensLens.MultiViewCount;
        readonly Renderer[] _viewLens = new Renderer[Views], _viewField = new Renderer[Views];
        readonly Material[] _viewLensMat = new Material[Views], _viewFieldMat = new Material[Views];
        readonly TextMesh[] _viewLabel = new TextMesh[Views];
        bool _multiLayout;
        HapticSignalPlot _plot;
        bool _placed;
        Camera _head;

        void OnEnable()
        {
            if (controller == null) controller = GetComponent<HapticLensController>() ?? FindAnyObjectByType<HapticLensController>();
            if (controller != null) controller.FrameReady += OnFrame;
            _plot = new HapticSignalPlot(PlotW, PlotH);
            Build();
        }

        void OnDisable()
        {
            if (controller != null) controller.FrameReady -= OnFrame;
            _plot?.Dispose();
            _plot = null;
            if (_root != null) Destroy(_root.gameObject);
            foreach (var m in new[] { _lensMat, _fieldMat, _plotMat, _bgMat })
                if (m != null) Destroy(m);
            for (int i = 0; i < Views; i++)
            {
                if (_viewLensMat[i] != null) Destroy(_viewLensMat[i]);
                if (_viewFieldMat[i] != null) Destroy(_viewFieldMat[i]);
            }
            _placed = false;
        }

        HapticHybridSynth _hybrid;

        void OnFrame(HapticFrame f)
        {
            if (_hybrid == null && controller != null) _hybrid = controller.GetComponent<HapticHybridSynth>();
            bool hybrid = _hybrid != null && _hybrid.isActiveAndEnabled && controller != null && !controller.IsBaseline;
            _plot?.Push(f, hybrid ? _hybrid.OutputAmplitude(controller.ActiveHand) : -1f);
        }

        // ------------------------------------------------------------------ construction

        static Shader FindShader(params string[] names)
        {
            foreach (var n in names)
            {
                var s = Shader.Find(n);
                if (s != null) return s;
            }
            return null;
        }

        Material NewTextureMaterial()
        {
            if (textureMaterial != null) return new Material(textureMaterial);
            var s = FindShader("Unlit/Texture", "Universal Render Pipeline/Unlit", "Sprites/Default");
            return s != null ? new Material(s) : null;
        }

        Material NewColorMaterial(Color c)
        {
            Material m = colorMaterial != null ? new Material(colorMaterial)
                : FindShader("Unlit/Color", "Universal Render Pipeline/Unlit", "Sprites/Default") is Shader s ? new Material(s) : null;
            if (m != null) m.color = c;
            return m;
        }

        Renderer Quad(string name, Vector2 center, Vector2 size, float z, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = UiLayer;
            Destroy(go.GetComponent<Collider>()); // never block the XR rays
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(center.x, center.y, z);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        TextMesh Text(string name, Vector2 pos, TextAnchor anchor, float charSize)
        {
            var go = new GameObject(name) { layer = UiLayer };
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, -0.003f);
            var tm = go.AddComponent<TextMesh>();
            tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
            tm.fontSize = 64;
            tm.characterSize = charSize;
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.UpperLeft ? TextAlignment.Left : TextAlignment.Center;
            tm.richText = true;
            tm.color = Color.white;
            return tm;
        }

        void Build()
        {
            _root = new GameObject("[HapticLens VR Panel]") { layer = UiLayer }.transform;
            // Layout in panel units: 1 unit = panel width. Quads face the viewer on -Z.
            _bgMat = NewColorMaterial(new Color(0.06f, 0.06f, 0.08f));
            _lensMat = NewTextureMaterial();
            _fieldMat = NewTextureMaterial();
            _plotMat = NewTextureMaterial();

            _bgQuad = Quad("Background", new Vector2(0f, -0.06f), new Vector2(1.04f, 1.1f), 0.002f, _bgMat);
            _lensQuad = Quad("Lens", new Vector2(-0.25f, 0.18f), new Vector2(0.48f, 0.48f), 0f, _lensMat);
            _fieldQuad = Quad("Motion Field", new Vector2(0.25f, 0.18f), new Vector2(0.48f, 0.48f), 0f, _fieldMat);
            Quad("Plot", new Vector2(0f, -0.195f), new Vector2(0.98f, 0.21f), 0f, _plotMat);
            _capLens = Text("Caption Lens", new Vector2(-0.25f, 0.475f), TextAnchor.UpperCenter, 0.0055f);
            _capField = Text("Caption Field", new Vector2(0.25f, 0.475f), TextAnchor.UpperCenter, 0.0055f);
            _keys = Text("Info Keys", new Vector2(InfoLeft, InfoTop), TextAnchor.UpperLeft, InfoCharSize);
            _keys.color = new Color(0.55f, 0.55f, 0.58f);
            _vals = Text("Info Values", new Vector2(InfoLeft + 0.2f, InfoTop), TextAnchor.UpperLeft, InfoCharSize);
            _keysR = _keys.GetComponent<MeshRenderer>();
            _valsR = _vals.GetComponent<MeshRenderer>();

            // MultiView grid: lens images on top, their motion fields below.
            for (int i = 0; i < Views; i++)
            {
                float x = (i - 1) * 0.33f;
                _viewLensMat[i] = NewTextureMaterial();
                _viewFieldMat[i] = NewTextureMaterial();
                _viewLens[i] = Quad($"Lens {HapticLensLens.ViewName(i)}", new Vector2(x, 0.41f), new Vector2(0.31f, 0.31f), 0f, _viewLensMat[i]);
                _viewField[i] = Quad($"Motion Field {HapticLensLens.ViewName(i)}", new Vector2(x, 0.08f), new Vector2(0.31f, 0.31f), 0f, _viewFieldMat[i]);
                _viewLabel[i] = Text($"Label {HapticLensLens.ViewName(i)}", new Vector2(x - 0.15f, 0.56f), TextAnchor.UpperLeft, 0.005f);
            }

            ApplyLayout(false);
            if (_plotMat != null) _plotMat.mainTexture = _plot.Texture;
            _root.localScale = Vector3.one * width;
            _root.gameObject.SetActive(false);
        }

        /// <summary>Single view: lens image and motion field side by side. MultiView: a 3 x 2 grid, the panel grows upward.</summary>
        void ApplyLayout(bool multi)
        {
            _multiLayout = multi;
            _lensQuad.enabled = !multi;
            if (multi) _fieldQuad.enabled = false;
            for (int i = 0; i < Views; i++)
            {
                _viewLens[i].enabled = multi;
                _viewField[i].enabled = multi;
                _viewLabel[i].gameObject.SetActive(multi);
            }
            _bgTop = multi ? 0.68f : 0.49f; // the bottom follows the info table (FitInfo)
            if (multi)
            {
                _capLens.transform.localPosition = new Vector3(0f, 0.665f, -0.003f);
                _capLens.text = "3 views (haptic input): view + its motion field";
                _capField.text = "";
            }
            else
            {
                _capLens.transform.localPosition = new Vector3(-0.25f, 0.475f, -0.003f);
                _capLens.text = "lens view (haptic input)";
                _capField.text = "motion field + ROI";
            }
        }

        // ------------------------------------------------------------------ update

        void LateUpdate()
        {
            if (_root == null || controller == null) return;
            var target = controller.ActiveTarget;
            bool visible = target != null || !onlyWhileHolding;
            if (_root.gameObject.activeSelf != visible) _root.gameObject.SetActive(visible);
            if (!visible) { _placed = false; return; }

            _root.localScale = Vector3.one * width;
            Place(target);

            var lens = controller.lens;
            bool multi = controller.ViewCount > 1 && lens != null && lens.ViewCount > 1;
            if (multi != _multiLayout) ApplyLayout(multi);
            if (multi)
            {
                bool fields = showMotionField && controller.visualize;
                for (int i = 0; i < Views; i++)
                {
                    var tex = lens.ViewTexture(i);
                    if (_viewLensMat[i] != null && _viewLensMat[i].mainTexture != tex) _viewLensMat[i].mainTexture = tex;
                    var vtex = controller.ViewPipeline(i)?.VisualizationTexture;
                    if (_viewField[i].enabled != (fields && vtex != null)) _viewField[i].enabled = fields && vtex != null;
                    if (_viewFieldMat[i] != null && _viewFieldMat[i].mainTexture != vtex) _viewFieldMat[i].mainTexture = vtex;
                    float s = controller.ViewSignal(i);
                    _viewLabel[i].text = s < 0f ? $"{HapticLensLens.ViewName(i)}  <color=#888888>not seen</color>"
                                                : $"{HapticLensLens.ViewName(i)}  <color=#5ac8ff>{s:0.00}</color>";
                }
            }
            else
            {
                if (_lensMat != null && lens != null && _lensMat.mainTexture != lens.Texture) _lensMat.mainTexture = lens.Texture;
                var gpu = controller.Pipeline;
                var vis = gpu != null ? gpu.VisualizationTexture : null;
                bool field = showMotionField && controller.visualize && vis != null;
                if (_fieldQuad.enabled != field) _fieldQuad.enabled = field;
                if (_fieldMat != null && _fieldMat.mainTexture != vis) _fieldMat.mainTexture = vis;
            }

            _plot.Redraw();
            FillInfo(target);
            FitInfo();
        }

        /// <summary>Lines the value column up after the widest key, shrinks both columns when a value would run past
        /// the right edge, and stretches the background down to the last line.</summary>
        void FitInfo()
        {
            Bounds kb = _keysR.localBounds, vb = _valsR.localBounds;
            float keyW = Mathf.Max(0f, kb.max.x), valW = Mathf.Max(0f, vb.max.x);
            if (keyW > 0f && valW > 0f)
            {
                float fit = (InfoRight - InfoLeft - InfoGap) / (keyW + valW);
                float goal = Mathf.Clamp(_infoSize * fit, InfoMinCharSize, InfoCharSize);
                // shrink at once, grow back slowly (the numbers change width a little every frame)
                _infoSize = goal < _infoSize ? goal : Mathf.Min(goal, _infoSize * 1.01f);
                if (fit > 1f && fit < 1.04f) _infoSize = Mathf.Min(_infoSize, goal); // keep a small margin
            }
            _keys.characterSize = _infoSize;
            _vals.characterSize = _infoSize;
            _vals.transform.localPosition = new Vector3(InfoLeft + keyW + InfoGap, InfoTop, -0.003f);

            float h = Mathf.Max(kb.size.y, vb.size.y);
            float bottom = InfoTop - h - InfoBottomPad;
            var bg = _bgQuad.transform;
            bg.localPosition = new Vector3(0f, 0.5f * (_bgTop + bottom), bg.localPosition.z);
            bg.localScale = new Vector3(1.04f, _bgTop - bottom, 1f);
        }

        void Place(HapticLensTarget target)
        {
            if (_head == null || !_head.isActiveAndEnabled) _head = Camera.main;
            if (_head == null) return;
            Vector3 headPos = _head.transform.position;

            Vector3 goal;
            if (placement == Placement.FixedInWorld || target == null)
            {
                goal = fixedPosition;
            }
            else
            {
                Vector3 obj = target.ObjectCenterWorld;
                Vector3 toObj = obj - headPos;
                toObj.y = 0f;
                if (toObj.sqrMagnitude < 1e-6f) toObj = _head.transform.forward;
                toObj.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, toObj);
                float side = controller.ActiveHand == HapticHand.Left ? -1f : 1f;
                goal = obj + right * (offset.x * side) + Vector3.up * offset.y - toObj * offset.z;
            }

            float t = _placed ? 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime) : 1f;
            _root.position = Vector3.Lerp(_root.position, goal, t);
            Vector3 look = _root.position - headPos;
            if (look.sqrMagnitude > 1e-6f) _root.rotation = Quaternion.LookRotation(look, Vector3.up);
            _placed = true;
        }

        void Row(string key, string value)
        {
            if (_kb.Length > 0) { _kb.Append('\n'); _vb.Append('\n'); }
            _kb.Append(key);
            _vb.Append(string.IsNullOrEmpty(value) ? " " : value.Replace('\n', ' '));
        }

        static string Hint(string button) => $"   <color=#707070>[{button}]</color>";
        static string Khz(float hz) => hz >= 1000f ? $"{hz / 1000f:0.#} kHz" : $"{hz:0} Hz";

        void FillInfo(HapticLensTarget target)
        {
            _kb.Clear();
            _vb.Clear();
            var f = controller.LastFrame;
            bool hybrid = _hybrid != null && !controller.IsBaseline;

            Row("Object", target != null
                ? $"<b>{target.displayName}</b>   <color=#aaaaaa>{controller.ActiveHand} hand, trigger {target.Activation:0.00}</color>"
                : "<color=#aaaaaa>nothing held</color>");
            var preset = PipelinePresetSwitcher.Instance;
            string mode = controller.mode.ToString();
            if (preset != null && preset.CurrentName != null)
                mode = $"<color=#ffd84a>{preset.Current + 1}/{preset.Presets.Count} {preset.CurrentName}</color>   " +
                       $"<color=#aaaaaa>{controller.mode}</color>{Hint("X")}";
            Row("Camera", mode);
            if (controller.ViewCount > 1 && controller.lens != null)
                Row("Views", $"MultiView {controller.lens.multiViewAxes} axes, {controller.lens.multiViewCombine} of {controller.ViewCount}");

            if (!hybrid)
            {
                var lv = controller.lever;
                bool global = controller.globalScale.enabled;
                string idx = preset != null && preset.CurrentMotion >= 0
                    ? $"{preset.CurrentMotion + 1}/{preset.motionConditions.Count} " : "";
                string name = preset != null ? preset.MotionName : (global ? "Global scale" : "Per-object");
                var ev = controller.events;
                var tb = controller.carrier;
                string what = global ? "one fixed range for every object"
                    : "per-object normalisation" + (ev.enabled ? " + bursts" : "") + (tb.enabled ? " + material carrier" : "");
                Row("Condition", $"<color={(ev.enabled || tb.enabled ? "#7fe07f" : "#ff9a5a")}><b>{idx}{name}</b></color>   <color=#aaaaaa>{what}</color>{Hint("B")}");
                Row("Raw", $"<b>{controller.LastRawSignal:0.00}</b>   <color=#aaaaaa>session p99 {controller.SessionRawP99:0.00}  max {controller.SessionRawMax:0.00}</color>" +
                           (global ? $"   / range {controller.GlobalRange:0.00} = <color=#ffd84a><b>{Mathf.Clamp01(controller.LastRawSignal / controller.GlobalRange):0.00}</b></color>" : ""));
                var held = target;
                if (held != null)
                {
                    if (controller.MaterialKnown)
                    {
                        var mr = controller.CarrierResult;
                        Row("Carrier", $"<b>{held.material}</b> <color=#aaaaaa>{mr.objectSizeM * 100f:0} cm, part {mr.partSizeM * 100f:0} cm, {mr.massKg:0.00} kg</color>   " +
                                       $"part {Khz(mr.partHz)} <color=#aaaaaa>-></color> {mr.partCarrierHz:0}  " +
                                       $"body {mr.bodyHz:0} Hz <color=#aaaaaa>-></color> {mr.bodyCarrierHz:0}  " +
                                       $"<color=#aaaaaa>w</color> {mr.bodyWeight:0.00} -> " +
                                       $"base <b>{mr.carrierHz:0}</b> <color=#aaaaaa>(instead of {controller.synthesis.baseFrequencyHz:0})</color>  " +
                                       (tb.enabled ? $"<color=#ff5aa0><b>{controller.LastFrequencyHz:0} Hz</b></color> <color=#aaaaaa>sent (base + derivative)</color>"
                                                   : $"<color=#aaaaaa>not sent (runtime default)</color>"));
                    }
                    else Row("Carrier", "<color=#aaaaaa>material unknown (runtime default)</color>");
                }
                if (lv.enabled)
                {
                    string where = controller.LeverRatio > 1.15f ? "far end" : controller.LeverRatio < 0.85f ? "near the hand" : "spread";
                    Row("Lever", $"motion at <b>{controller.LeverRatio:0.00}</b> x mean distance <color=#aaaaaa>({where})</color>   " +
                                 $"<color=#ffd84a><b>x{controller.LeverGain:0.00}</b></color> <color=#aaaaaa>x {lv.headroom:0.0} headroom</color>");
                }
            }

            if (hybrid)
            {
                bool hg = _hybrid.source == HapticHybridSynth.VibrationSource.HapticGen;
                string cond = hg ? "<color=#c8a0ff><b>3/3 HapticGen</b></color>   <color=#aaaaaa>gate x HapticGen clip</color>"
                    : _hybrid.gateEnabled ? "<color=#7fe07f><b>1/3 Gate</b></color>   <color=#aaaaaa>screen x affordance gate</color>"
                    : "<color=#ff9a5a><b>2/3 No gate</b></color>   <color=#aaaaaa>screen only</color>";
                Row("Condition", cond + Hint("X"));

                bool has = _hybrid.TryGetReadout(controller.ActiveHand, out var r);
                if (has)
                {
                    string state = !_hybrid.gateEnabled ? "<color=#ff9a5a>no gate</color>"
                        : !r.affordanceGate ? "<color=#aaaaaa>engine gate</color>"
                        : !r.known ? "<color=#7fe07f>open</color> <color=#aaaaaa>(not in table)</color>"
                        : r.vibOn ? "<color=#7fe07f>open</color>" : "<color=#ff6060>shut</color>";
                    string rate = r.known ? $"<color=#aaaaaa>vib {r.vibRate * 100f:0}%</color>   " : "";
                    Row("Affordance", $"<b>{r.affordance}</b>   {rate}{state}");

                    string total = $"<color=#ffd84a><b>x{r.total:0.00}</b></color>";
                    Row("Strength", r.shut
                        ? "<color=#ff6060>x0</color>   <color=#aaaaaa>(gate shut)</color>"
                        : (r.scaled ? $"{r.scale:0.00} <color=#aaaaaa>{(_hybrid.intensityRule == HapticHybridSynth.IntensityRule.Majority ? (r.scale > 1f ? "strong" : "weak") : "expected")}</color>"
                                    : $"1.00 <color=#aaaaaa>no gate</color>")
                          + $"  x {r.gain:0.0} <color=#aaaaaa>gain</color>  = {total}");
                }
                if (_hybrid.source == HapticHybridSynth.VibrationSource.HapticGen)
                    Row("Clip", r.clip != null
                        ? $"<color=#c8a0ff>{r.clip}</color>   {r.clipTime:0.0} / {r.clipDuration:0.0} s"
                        : "<color=#707070>none</color>");
                Row("Drive", $"in {r.tail:0.00}   gate {r.gate:0.00}   out <b>{r.output:0.00}</b>");
            }

            Row("Signal", $"<color=#ffc828>amp {f.amplitude:0.00}</color>   <color=#ff5aa0>{f.frequencyHz:0} Hz</color>   <color=#5ac8ff>signal {f.signal:0.00}</color>");
            Row("Latency", $"{controller.Pipeline?.FilterDelaySeconds * 1000:0} + {controller.LastLatencyMs:0} ms");
            foreach (var o in controller.outputs)
                if (o != null && o.isActiveAndEnabled && !string.IsNullOrEmpty(o.Status))
                    Row("Device", $"<color=#aaaaaa>{o.Status}</color>");
            if (!string.IsNullOrEmpty(controller.LastError))
                Row("Error", $"<color=#ff6060>{controller.LastError}</color>");

            _keys.text = _kb.ToString();
            _vals.text = _vb.ToString();
        }
    }
}
