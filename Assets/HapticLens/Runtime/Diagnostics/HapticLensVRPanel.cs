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

        Transform _root;
        Material _lensMat, _fieldMat, _plotMat, _bgMat;
        Renderer _fieldQuad, _lensQuad, _bgQuad;
        TextMesh _info, _capLens, _capField;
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
            _info = Text("Info", new Vector2(-0.49f, -0.31f), TextAnchor.UpperLeft, 0.0062f);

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
            var bg = _bgQuad.transform;
            bg.localPosition = new Vector3(0f, multi ? 0.035f : -0.06f, bg.localPosition.z);
            bg.localScale = new Vector3(1.04f, multi ? 1.29f : 1.1f, 1f);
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
            _info.text = InfoText(target);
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

        string InfoText(HapticLensTarget target)
        {
            var f = controller.LastFrame;
            string head = target != null
                ? $"<b>{target.displayName}</b>  <color=#aaaaaa>[{controller.ActiveHand}] trigger {target.Activation:0.00}  {controller.mode}</color>"
                : "<color=#aaaaaa>nothing held</color>";
            var preset = PipelinePresetSwitcher.Instance;
            if (preset != null && preset.CurrentName != null)
                head += $"\n<color=#ffd84a>{preset.Current + 1}/{preset.Presets.Count} {preset.CurrentName}</color>  <color=#888888>(B: next)</color>";
            if (controller.ViewCount > 1 && controller.lens != null)
                head += $"\n<color=#aaaaaa>MultiView {controller.lens.multiViewAxes} axes, {controller.lens.multiViewCombine} of {controller.ViewCount} views</color>";
            string outs = "";
            if (_hybrid != null && !controller.IsBaseline) outs += $"\n<color=#dddddd>{_hybrid.Status}</color>";
            foreach (var o in controller.outputs)
                if (o != null && o.isActiveAndEnabled && !string.IsNullOrEmpty(o.Status)) outs += $"\n<color=#aaaaaa>{o.Status}</color>";
            string err = string.IsNullOrEmpty(controller.LastError) ? "" : $"\n<color=#ff6060>{controller.LastError}</color>";
            return head + "\n" +
                   $"<color=#ffc828>amp {f.amplitude:0.00}</color>   <color=#ff5aa0>{f.frequencyHz:0} Hz</color>   <color=#5ac8ff>signal {f.signal:0.00}</color>\n" +
                   $"<color=#aaaaaa>delay {controller.Pipeline?.FilterDelaySeconds * 1000:0}+{controller.LastLatencyMs:0} ms</color>" + outs + err;
        }
    }
}
