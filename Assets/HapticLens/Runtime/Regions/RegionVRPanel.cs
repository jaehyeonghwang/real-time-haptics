using System.Text;
using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// World-space panel beside the hand for the region comparison (<see cref="RegionHapticsController"/>):
    /// the 13 rendered images (Eye's own camera with what the user really sees, the 3 views of what each hand holds,
    /// the 6 fixed cube faces of Around), a yellow frame on those the selected condition uses (dark = outside the
    /// real view in Eye); the scrolling plot of the selected
    /// condition's signal, amplitude and carrier; the amplitude of all four conditions. A ring around each held object
    /// shows whether the condition uses it (yellow) or leaves it out (red). Everything is on the UI layer,
    /// which the lens never renders. A button (right controller) / H key shows or hides it.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public class RegionVRPanel : MonoBehaviour
    {
        public RegionHapticsController controller;
        public bool show = true;
        [Tooltip("Right controller A button toggles the panel.")]
        public bool useAButton = true;
        public KeyCode toggleKey = KeyCode.H;
        [Tooltip("Panel width, metres.")]
        [Range(0.1f, 0.8f)] public float width = 0.28f;
        [Tooltip("Beside the hand: x = to the right (seen from the head), y = up, z = toward the head (metres).")]
        public Vector3 offset = new Vector3(0.36f, 0.1f, 0.05f);
        [Tooltip("How quickly the panel follows the hand (1/s).")]
        public float followSharpness = 6f;
        [Tooltip("Ring around the held object (yellow = the condition uses it, red = removed from it).")]
        public bool showHandSphere = true;
        [Tooltip("Materials (set by the scene builder so builds keep the shaders): opaque texture, alpha-blended tinted texture, flat colour.")]
        public Material textureMaterial, overlayMaterial, colorMaterial;

        const int UiLayer = 5;
        const int PlotW = 256, PlotH = 64;
        const int Views = RegionLens.AroundFirst + RegionLens.AroundCount; // one tile per image of Eye, Hand, Around (not Near)
        static readonly Color Yellow = new Color(1f, 0.85f, 0.29f);
        static readonly Color Dim = new Color(0.32f, 0.32f, 0.34f, 1f);
        static readonly Color32 Dropped = new Color32(150, 0, 0, 150);
        static readonly Color32 Clear = new Color32(0, 0, 0, 0);
        static readonly Color32 OutOfView = new Color32(0, 0, 0, 175);

        Transform _root;
        readonly Transform[] _ring = new Transform[2];
        readonly LineRenderer[] _ringLine = new LineRenderer[2];
        Renderer _bg;
        readonly Renderer[] _tile = new Renderer[Views], _mask = new Renderer[Views], _frame = new Renderer[Views];
        readonly Material[] _tileMat = new Material[Views], _maskMat = new Material[Views];
        readonly Texture2D[] _maskTex = new Texture2D[Views];
        readonly Vector4[] _maskShown = new Vector4[Views];
        readonly Matrix4x4[] _maskRotShown = new Matrix4x4[Views];
        readonly TextMesh[] _caption = new TextMesh[Views];
        TextMesh _title, _info, _legend;
        Material _bgMat, _frameMat, _plotMat, _ringMat;
        HapticSignalPlot _plot;
        bool _placed, _aWasDown;
        readonly StringBuilder _sb = new StringBuilder(512);
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _aAction;
#endif

        public bool Visible => show;

        void OnEnable()
        {
            if (controller == null) controller = GetComponent<RegionHapticsController>() ?? FindAnyObjectByType<RegionHapticsController>();
            if (controller != null) controller.FrameReady += OnFrame;
            _plot = new HapticSignalPlot(PlotW, PlotH);
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _aAction = new InputAction("Toggle region panel", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
            _aAction.Enable();
#endif
            _aWasDown = true; // a press that is still held from the previous scene does not toggle
            Build();
        }

        void OnDisable()
        {
            if (controller != null) controller.FrameReady -= OnFrame;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _aAction?.Disable();
            _aAction?.Dispose();
            _aAction = null;
#endif
            _plot?.Dispose();
            _plot = null;
            if (_root != null) Destroy(_root.gameObject);
            foreach (var r in _ring) if (r != null) Destroy(r.gameObject);
            foreach (var m in new[] { _bgMat, _frameMat, _plotMat, _ringMat }) if (m != null) Destroy(m);
            for (int i = 0; i < Views; i++)
            {
                if (_tileMat[i] != null) Destroy(_tileMat[i]);
                if (_maskMat[i] != null) Destroy(_maskMat[i]);
                if (_maskTex[i] != null) Destroy(_maskTex[i]);
            }
            _placed = false;
        }

        void OnFrame(HapticFrame f) => _plot?.Push(f);

        /// <summary>Is analysis view v part of condition c? (Eye = eye view + held-object views of what is in view, Hand =
        /// held-object views, Around = around views, World and Switch = Hand + Around.)</summary>
        public static bool InCondition(RegionCondition c, int view)
        {
            switch (c)
            {
                case RegionCondition.Eye: return RegionLens.IsEyeView(view) || RegionLens.IsHandView(view);
                case RegionCondition.Hand: return RegionLens.IsHandView(view);
                case RegionCondition.Around: return RegionLens.IsAroundView(view);
                case RegionCondition.Nearest:
                case RegionCondition.GazeLock:
                case RegionCondition.Approach: return RegionLens.IsHandView(view) || RegionLens.IsEyeView(view); // the Eye tile shows the target image
                default: return RegionLens.IsHandView(view) || RegionLens.IsAroundView(view);
            }
        }

        /// <summary>Does condition c use view v now? (Hand views only while that hand holds something.)</summary>
        bool Member(RegionCondition c, int v, RegionLens lens)
        {
            if (!InCondition(c, v)) return false;
            if (RegionLens.IsTargetCondition(c) && RegionLens.IsEyeView(v)) return lens.Target(c) != null;
            if (!RegionLens.IsHandView(v)) return true;
            var hand = RegionLens.HandOf(v);
            if (lens.HeldBy(hand) == null) return false;
            return c != RegionCondition.Eye || Sees(hand);
        }

        bool Sees(HapticHand hand) =>
            controller != null && controller.eyeIncludesHeld && (hand == HapticHand.Left ? controller.EyeSeesLeft : controller.EyeSeesRight);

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

        Material TextureMat() => textureMaterial != null ? new Material(textureMaterial)
            : FindShader("Unlit/Texture", "Universal Render Pipeline/Unlit", "Sprites/Default") is Shader s ? new Material(s) : null;

        Material OverlayMat() => overlayMaterial != null ? new Material(overlayMaterial)
            : FindShader("Sprites/Default", "UI/Default") is Shader s ? new Material(s) : null;

        Material ColorMat(Color c)
        {
            var m = colorMaterial != null ? new Material(colorMaterial)
                : FindShader("Unlit/Color", "Universal Render Pipeline/Unlit", "Sprites/Default") is Shader s ? new Material(s) : null;
            if (m != null) m.color = c;
            return m;
        }

        Renderer Quad(string name, Vector2 c, Vector2 size, float z, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = UiLayer;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(c.x, c.y, z);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        TextMesh Text(string name, Vector2 pos, float charSize, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var go = new GameObject(name) { layer = UiLayer };
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, -0.008f);
            var tm = go.AddComponent<TextMesh>();
            tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
            tm.fontSize = 64;
            tm.characterSize = charSize;
            tm.anchor = anchor;
            tm.alignment = TextAlignment.Left;
            tm.richText = true;
            tm.color = Color.white;
            return tm;
        }

        /// <summary>Tile layout in panel units (1 = panel width): Eye in the middle of the top row with the left hand's
        /// 3 views to its left and the right hand's to its right; the 6 fixed cube faces of Around below
        /// (Left Front Right / Back Up Down).</summary>
        static void TileRect(int v, out Vector2 c, out float s)
        {
            if (RegionLens.IsEyeView(v)) { s = 0.3f; c = new Vector2(0f, 0.56f); return; }
            if (RegionLens.IsHandView(v))
            {
                s = 0.14f;
                int k = (v - RegionLens.HandFirst) % RegionLens.HandPerHand; // X Y on top, Z below
                bool left = RegionLens.HandOf(v) == HapticHand.Left;
                float x0 = left ? -0.42f : 0.27f;
                c = new Vector2(x0 + (k == 1 ? 0.15f : 0f), k == 2 ? 0.475f : 0.645f);
                return;
            }
            s = 0.3f;
            int f = v - RegionLens.AroundFirst; // 0 Front, 1 Back, 2 Left, 3 Right, 4 Up, 5 Down
            int[] col = { 1, 0, 0, 2, 1, 2 };
            int[] row = { 0, 1, 0, 0, 1, 1 };
            c = new Vector2(-0.33f + col[f] * 0.33f, row[f] == 0 ? 0.17f : -0.2f);
        }

        void Build()
        {
            _root = new GameObject("[Region Panel]") { layer = UiLayer }.transform;
            _bgMat = ColorMat(new Color(0.06f, 0.06f, 0.08f));
            _frameMat = ColorMat(Yellow);
            _plotMat = TextureMat();
            _bg = Quad("Background", new Vector2(0f, -0.045f), new Vector2(1.04f, 1.79f), 0.003f, _bgMat);

            _title = Text("Title", new Vector2(-0.49f, 0.83f), 0.0046f);
            for (int i = 0; i < Views; i++)
            {
                TileRect(i, out var c, out float s);
                string name = RegionLens.ImageName(i);
                _frame[i] = Quad($"Frame {name}", c, new Vector2(s + 0.022f, s + 0.022f), 0.001f, _frameMat);
                _tileMat[i] = OverlayMat();
                _tile[i] = Quad($"Image {name}", c, new Vector2(s, s), -0.002f, _tileMat[i]);
                _maskMat[i] = OverlayMat();
                _mask[i] = Quad($"Mask {name}", c, new Vector2(s, s), -0.006f, _maskMat[i]);
                _mask[i].enabled = false;
                bool small = s < 0.2f;
                _caption[i] = Text($"Caption {name}", new Vector2(c.x - s * 0.5f, c.y + s * 0.5f + (small ? 0.03f : 0.036f)), small ? 0.0026f : 0.0034f);
                _maskShown[i] = new Vector4(float.NaN, 0f, 0f, 0f);
            }
            Text("Note", new Vector2(-0.49f, 0.398f), 0.0029f).text =
                "<color=#9a9a9a>top: Eye's own camera (dark = not on screen), the held objects on their own axes (carrying = no motion)\n" +
                "below: Around, fixed cube faces without the held objects.  Grip: grab   Trigger: use</color>";

            Quad("Plot", new Vector2(0f, -0.48f), new Vector2(0.98f, 0.2f), -0.001f, _plotMat);
            if (_plotMat != null) _plotMat.mainTexture = _plot.Texture;
            _legend = Text("Legend", new Vector2(-0.49f, -0.59f), 0.0034f);
            _legend.text = "<color=#5ac8ff>signal</color>   <color=#ffc828>amplitude</color>   <color=#ff5aa0>carrier 40-400 Hz</color>   <color=#9a9a9a>(selected condition)</color>";
            _info = Text("Info", new Vector2(-0.49f, -0.635f), 0.0042f);

            _root.localScale = Vector3.one * width;

            _ringMat = OverlayMat();
            for (int h = 0; h < 2; h++)
            {
                _ring[h] = new GameObject(h == 0 ? "[Held Object Ring L]" : "[Held Object Ring R]") { layer = UiLayer }.transform;
                var line = _ringLine[h] = _ring[h].gameObject.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.loop = true;
                line.positionCount = 64;
                for (int k = 0; k < 64; k++)
                {
                    float a = k * Mathf.PI * 2f / 64f;
                    line.SetPosition(k, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
                }
                line.widthMultiplier = 0.004f;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.sharedMaterial = _ringMat;
                _ring[h].gameObject.SetActive(false);
            }

            _root.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            bool toggle = DesktopInput.KeyDown(toggleKey);
            if (useAButton)
            {
                bool down = ADown();
                if (down && !_aWasDown) toggle = true;
                _aWasDown = down;
            }
            if (toggle) show = !show;
        }

        bool ADown()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_aAction != null && _aAction.controls.Count > 0) return _aAction.IsPressed();
#endif
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            return dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool b) && b;
        }

        void LateUpdate()
        {
            var lens = controller != null ? controller.lens : null;
            var head = lens != null ? lens.Head : Camera.main;
            bool visible = show && controller != null && lens != null && head != null;
            if (_root.gameObject.activeSelf != visible) _root.gameObject.SetActive(visible);
            var sel = controller != null ? controller.selected : RegionCondition.Hand;
            for (int h = 0; h < 2; h++)
            {
                var hand = h == 0 ? HapticHand.Left : HapticHand.Right;
                var held = visible ? lens.HeldBy(hand) : null;
                // Target conditions: the ring of an empty hand (the right one if both are empty) marks the target
                bool near = held == null && visible && RegionLens.IsTargetCondition(sel) && lens.Target(sel) != null
                            && (h == 1 || lens.heldRight != null);
                if (near) held = lens.Target(sel);
                bool ring = held != null && showHandSphere
                            && !(h == 0 && lens.heldLeft == lens.heldRight); // one ring for an object in both hands
                if (_ring[h].gameObject.activeSelf != ring) _ring[h].gameObject.SetActive(ring);
                if (!ring) continue;
                Vector3 hc = near ? lens.TargetCenter(sel) : lens.HeldCenter(hand);
                _ring[h].SetPositionAndRotation(hc, Quaternion.LookRotation(hc - head.transform.position, head.transform.up));
                _ring[h].localScale = Vector3.one * ((near ? lens.TargetRadius(sel) : lens.HeldRadius(hand)) * 1.1f);
                bool used = sel == RegionCondition.Hand || sel == RegionCondition.World || RegionLens.IsTargetCondition(sel) || (sel == RegionCondition.Eye && Sees(hand))
                            || (sel == RegionCondition.Switch && (h == 0 ? controller.SwitchWeightLeft : controller.SwitchWeightRight) >= 0.5f);
                Color rc = used ? Yellow : new Color(1f, 0.3f, 0.3f);
                _ringLine[h].startColor = rc;
                _ringLine[h].endColor = rc;
            }
            if (!visible) { _placed = false; return; }

            Place(head.transform.position, lens.HandCenter);

            for (int i = 0; i < Views; i++)
            {
                bool member = Member(sel, i, lens);
                // Target conditions: the Eye tile shows the target camera with its box
                bool nearTile = RegionLens.IsTargetCondition(sel) && RegionLens.IsEyeView(i);
                int img = nearTile ? RegionLens.TargetFirst + RegionLens.TargetIndex(sel) : i;
                var tex = lens.Image(img);
                if (_tileMat[i] != null)
                {
                    if (_tileMat[i].mainTexture != tex) _tileMat[i].mainTexture = tex;
                    _tileMat[i].color = member ? Color.white : Dim;
                }
                if (_frame[i].enabled != member) _frame[i].enabled = member;
                UpdateMask(i, lens.Mask(img), lens.MaskMatrix(img), lens.MaskMatrix2(img), lens.Size);
                float s = controller.ViewSignal[img];
                string col = member ? "#ffd84a" : "#8a8a8a";
                string val = s < 0f ? "" : $"  <color=#5ac8ff>{s:0.00}</color>";
                if (nearTile)
                    _caption[i].text = $"<color={col}>{sel}</color>  <color=#9a9a9a>{(lens.Target(sel) != null ? $"{lens.Target(sel).name} {lens.TargetDistance(sel):0.0} m" : "none")}</color>{val}";
                else if (RegionLens.IsEyeView(i))
                    _caption[i].text = $"<color={col}>Eye</color>  <color=#9a9a9a>{controller.EyeShare * 100f:0}% on screen</color>{val}";
                else if (RegionLens.IsHandView(i))
                {
                    var hh = RegionLens.HandOf(i);
                    var held = lens.HeldBy(hh);
                    int k = (i - RegionLens.HandFirst) % RegionLens.HandPerHand;
                    string axis = "XYZ"[k].ToString();
                    _caption[i].text = k == 0
                        ? $"<color={col}>{(hh == HapticHand.Left ? "L" : "R")} {axis}</color> <color=#9a9a9a>{(held != null ? held.name : "empty")}</color>"
                        : $"<color={col}>{axis}</color>{val}";
                }
                else _caption[i].text = $"<color={col}>{RegionLens.ImageName(i)}</color>{val}";
            }

            int si = (int)sel;
            _title.text = $"<b>{controller.scenarioName}</b>   condition <color=#ffd84a><b>{si + 1}/{RegionHapticsController.ConditionCount} {sel}</b></color>  <color=#8a8a8a>[B]</color>";
            _plot.Redraw();
            FillInfo(sel);
        }

        void UpdateMask(int i, Vector4 m, Matrix4x4 rot, Matrix4x4 rot2, int n)
        {
            if (n <= 0) return;
            Vector4 shown = _maskShown[i];
            bool same = !float.IsNaN(shown.x) && Mathf.Abs(shown.x - m.x) < 0.3f && Mathf.Abs(shown.y - m.y) < 0.3f
                        && Mathf.Abs(shown.z - m.z) < 0.3f && shown.w == m.w;
            if (same && m.w > 1.5f)
            {
                var a = _maskRotShown[i];
                for (int k = 0; k < 16 && same; k++)
                    if (Mathf.Abs(a[k] - rot[k]) > 0.004f * Mathf.Max(1f, Mathf.Abs(rot[k]))) same = false; // ~0.25 degrees
            }
            if (same) return;
            _maskShown[i] = m;
            _maskRotShown[i] = rot;
            bool any = m.w != 0f;
            _mask[i].enabled = any;
            if (!any) return;
            var tex = _maskTex[i];
            if (tex == null || tex.width != n)
            {
                if (tex != null) Destroy(tex);
                tex = _maskTex[i] = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = $"Region Mask {i}" };
                if (_maskMat[i] != null) _maskMat[i].mainTexture = tex;
            }
            var px = new Color32[n * n];
            var drop = m.w > 1.5f ? OutOfView : Dropped;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    px[y * n + x] = RegionLens.Keeps(m, rot, rot2, x + 0.5f, y + 0.5f, n) ? Clear : drop;
            tex.SetPixels32(px);
            tex.Apply(false);
        }

        void FillInfo(RegionCondition sel)
        {
            _sb.Clear();
            for (int c = 0; c < RegionHapticsController.ConditionCount; c++)
            {
                bool on = c == (int)sel;
                float a = Mathf.Clamp01(controller.RegionAmplitude[c]);
                int bars = Mathf.RoundToInt(a * 16f);
                _sb.Append(on ? "<color=#ffd84a><b>" : "<color=#9a9a9a>")
                   .Append(c + 1).Append(' ').Append(((RegionCondition)c).ToString().PadRight(7))
                   .Append(on ? "</b>" : "").Append("  ")
                   .Append(new string('|', bars)).Append("<color=#3a3a3a>").Append(new string('|', 16 - bars)).Append("</color>")
                   .Append("  ").Append(a.ToString("0.00")).Append("   <color=#707070>gt ").Append(controller.TruthSpeed[c].ToString("0.0"))
                   .Append(" m/s</color></color>\n");
            }
            int bl = Mathf.RoundToInt(Mathf.Clamp01(controller.OutLeft) * 10f), br = Mathf.RoundToInt(Mathf.Clamp01(controller.OutRight) * 10f);
            _sb.Append("<color=#c8c8c8>hands  L </color><color=#7fd0ff>").Append(new string('|', bl)).Append("</color><color=#3a3a3a>")
               .Append(new string('|', 10 - bl)).Append("</color> ").Append(controller.OutLeft.ToString("0.00"))
               .Append("   <color=#c8c8c8>R </color><color=#7fd0ff>").Append(new string('|', br)).Append("</color><color=#3a3a3a>")
               .Append(new string('|', 10 - br)).Append("</color> ").Append(controller.OutRight.ToString("0.00"))
               .Append("   <color=#707070>side ").Append(controller.RegionPan[(int)sel].ToString("+0.00;-0.00;0.00")).Append("</color>\n")
               .Append("<color=#707070>hand L ").Append(controller.HandAmpLeft.ToString("0.00")).Append("   hand R ")
               .Append(controller.HandAmpRight.ToString("0.00"))
               .Append("   area comp ").Append(controller.AreaCompensated ? controller.areaCompensation.ToString("0.00") : "off")
               .Append("</color>\n");
            if (!string.IsNullOrEmpty(controller.LastError)) _sb.Append("<color=#ff6060>").Append(controller.LastError).Append("</color>\n");
            _sb.Append("<color=#707070>Grip grab  Trigger use  B / 1-4 condition  A / H panel  X / N next scene  C area comp</color>");
            _info.text = _sb.ToString();
        }

        void Place(Vector3 headPos, Vector3 hand)
        {
            Vector3 toHand = hand - headPos;
            toHand.y = 0f;
            if (toHand.sqrMagnitude < 1e-6f) toHand = Vector3.forward;
            toHand.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, toHand);
            Vector3 goal = hand + right * offset.x + Vector3.up * offset.y - toHand * offset.z;
            float t = _placed ? 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime) : 1f;
            _root.position = Vector3.Lerp(_root.position, goal, t);
            Vector3 look = _root.position - headPos;
            if (look.sqrMagnitude > 1e-6f) _root.rotation = Quaternion.LookRotation(look, Vector3.up);
            _root.localScale = Vector3.one * width;
            _placed = true;
        }
    }
}
