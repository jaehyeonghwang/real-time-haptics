using System;
using System.Collections.Generic;
using HapticLens;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZombieGame
{
    /// <summary>
    /// Vibration of the game, made only from pictures. Every thing that can be felt has a small camera of its own
    /// (64 x 64, only that object, fixed to it on the player's side). HapticLens' phase-based motion analysis turns what
    /// moves in the picture into the strength of the vibration, in the same frame. No event of the game (shot, hit,
    /// explosion) triggers a vibration.
    ///
    /// The rule: a thing is felt only while the player sees it. Its middle must be in the view of one of the eyes and not
    /// behind a wall; a zombie banging on the fence behind the player is heard and pointed at, but not felt.
    ///
    /// One camera belongs to the gun in the hand, four go to the things in the scene that matter now: the zombie in the
    /// sights, those that wind up for a blow, the panel they bang on.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class ZHaptics : MonoBehaviour
    {
        public const int WorldViews = 4;
        const int Muted = 2; // frames after a camera moved to another object (the kernel has no past yet)

        [Tooltip("B button.")] public FeelMode mode = FeelMode.VisibleOnly;
        [Tooltip("The rule also holds for the gun in the hand: held out of sight, it does not vibrate.")]
        public bool gunNeedsToBeSeen = true;
        public ZRig rig;
        public ZGuns guns;

        [Header("HapticLens")]
        public AnalysisSettings analysis = new AnalysisSettings { resolution = AnalysisResolution.R64, motionFreqHz = 8f, accelKernel = AccelKernel.SecondDifference };
        public ExtractionSettings extraction = new ExtractionSettings();
        public SynthesisSettings synthesis = new SynthesisSettings { envelopeMode = EnvelopeMode.Absolute };
        public ComputeShader fftShader, motionShader;
        public Shader lensShader;
        public Texture palette;

        [Header("Strength")]
        [Range(0f, 2f)] public float gunGain = 1f;
        [Range(0f, 2f)] public float worldGain = 1f;
        [Tooltip("Time constant of the fall after a motion has ended, s.")] [Range(0f, 0.2f)] public float release = 0.038f;
        [Tooltip("Things closer than this are at full strength, m.")] public float nearDistance = 3f;
        [Tooltip("Fade when a thing enters or leaves the view, s.")] [Range(0f, 0.5f)] public float seenFade = 0.08f;

        public List<HapticOutputBase> outputs = new List<HapticOutputBase>();
        [Tooltip("Shows the pictures the cameras see on the monitor (V).")] public bool showViews;

        public float LeftOut { get; private set; }
        public float RightOut { get; private set; }
        public float GunLevel { get; private set; }
        public string LastError { get; private set; }
        /// <summary>Time from drawing the pictures to handing the vibration over, ms (smoothed).</summary>
        public float CostMs { get; private set; }
        public int Frames { get; private set; }

        public sealed class View
        {
            public ZHapticSource source;
            public RenderTexture image;
            public float raw, level, seen, distanceGain, left, right;
            internal HapticLensMotionGPU gpu;
            internal MotionSignalExtractor extractor;
            internal HapticSignalSynthesizer synth;
            internal readonly float[] stats = new float[MotionStats.FloatCount];
            internal int age;
            internal bool drawn;
        }

        /// <summary>0 = the gun, then the scene.</summary>
        public IReadOnlyList<View> Views => _views;

        readonly List<View> _views = new List<View>();
        readonly List<(ZHapticSource s, float score)> _rank = new List<(ZHapticSource, float)>();
        readonly Dictionary<ZHapticSource, bool> _inView = new Dictionary<ZHapticSource, bool>();
        CommandBuffer _cmd;
        Material _lens;
        float _dt = 1f / 72f;
        bool _ready;
        int _stereoFrame = -100;
        static readonly int VpId = Shader.PropertyToID("_ZLensVP"), DirId = Shader.PropertyToID("_ZLensDir"), TexId = Shader.PropertyToID("_MainTex");

        void OnEnable()
        {
            if (fftShader == null) fftShader = Resources.Load<ComputeShader>("HapticLensFFT");
            if (motionShader == null) motionShader = Resources.Load<ComputeShader>("HapticLensMotion");
            if (outputs.Count == 0) outputs.AddRange(GetComponentsInChildren<HapticOutputBase>());
            Camera.onPostRender += AfterCamera;
            try
            {
                _lens = new Material(lensShader) { hideFlags = HideFlags.DontSave };
                _lens.SetTexture(TexId, palette);
                _cmd = new CommandBuffer { name = "Zombie game lenses" };
                int n = analysis.Size;
                for (int i = 0; i < 1 + WorldViews; i++)
                {
                    var rt = new RenderTexture(n, n, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                    {
                        name = i == 0 ? "Lens gun" : "Lens " + i, antiAliasing = 1, filterMode = FilterMode.Point,
                    };
                    rt.Create();
                    _views.Add(new View
                    {
                        image = rt, gpu = new HapticLensMotionGPU(fftShader, motionShader, analysis),
                        extractor = new MotionSignalExtractor(), synth = new HapticSignalSynthesizer(),
                    });
                }
                _ready = true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError($"[ZombieGame] The haptic lenses could not be made: {e}");
            }
        }

        void OnDisable()
        {
            Camera.onPostRender -= AfterCamera;
            foreach (var o in outputs) if (o != null) o.Silence();
            foreach (var v in _views)
            {
                v.gpu?.Dispose();
                if (v.image != null) { v.image.Release(); Destroy(v.image); }
            }
            _views.Clear();
            _cmd?.Release();
            _cmd = null;
            if (_lens != null) Destroy(_lens);
            _ready = false;
            LeftOut = RightOut = GunLevel = 0f;
        }

        void AfterCamera(Camera c) { if (rig != null && c == rig.head && c.stereoEnabled) _stereoFrame = Time.frameCount; }

        // ---- what the player sees -------------------------------------------------------------------------------------------

        /// <summary>In the picture of either eye (of the camera without a headset).</summary>
        public bool InView(Vector3 p)
        {
            var c = rig.head;
            // the eye matrices are valid only after a stereo frame was drawn
            if (c.stereoEnabled && Time.frameCount - _stereoFrame <= 2)
                return Inside(c.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) * c.GetStereoViewMatrix(Camera.StereoscopicEye.Left), p)
                    || Inside(c.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right) * c.GetStereoViewMatrix(Camera.StereoscopicEye.Right), p);
            return Inside(c.projectionMatrix * c.worldToCameraMatrix, p);
        }

        static bool Inside(in Matrix4x4 m, Vector3 p)
        {
            Vector4 v = m * new Vector4(p.x, p.y, p.z, 1f);
            return v.w > 0f && Mathf.Abs(v.x) <= v.w && Mathf.Abs(v.y) <= v.w;
        }

        /// <summary>Share of three points of the thing (middle, top, bottom) that are in the view and not behind a wall.</summary>
        float SeenShare(ZHapticSource s)
        {
            Vector3 eye = rig.head.transform.position;
            float n = 0f;
            for (int k = -1; k <= 1; k++)
            {
                Vector3 p = s.Centre + Vector3.up * (k * 0.55f * s.radius);
                if (!InView(p)) continue;
                if (!s.held && Physics.Linecast(eye, p, ZLayers.SightMask, QueryTriggerInteraction.Ignore)) continue;
                n += 1f;
            }
            // two of three points are enough to see it fully
            return Mathf.Clamp01(n / 2f);
        }

        // ---- which things get a camera ------------------------------------------------------------------------------------------

        void Choose()
        {
            var gun = guns.Current != null ? guns.Current.source : null;
            Put(_views[0], gun);

            _rank.Clear();
            _inView.Clear();
            Vector3 eye = rig.head.transform.position;
            foreach (var s in ZHapticSource.All)
            {
                if (s.held || !s.Live) continue;
                Vector3 c = s.Centre;
                bool seen = InView(c);
                _inView[s] = seen;
                float score = s.Priority + 1f / (1f + 0.35f * Vector3.Distance(eye, c));
                // the thing in the sights is about to be hit: its camera must be running before that
                if (guns.isActiveAndEnabled)
                {
                    float a = Vector3.Angle(guns.AimDirection, c - guns.AimFrom);
                    if (a < 9f) score += 1.5f * (1f - a / 9f) + 0.4f;
                }
                if (mode == FeelMode.VisibleOnly && seen) score += 3f; // unseen things only get cameras that are left over
                foreach (var v in _views) if (v.source == s) score += 0.35f; // no flicker between two equals
                _rank.Add((s, score));
            }
            _rank.Sort((x, y) => y.score.CompareTo(x.score));
            int n = Mathf.Min(WorldViews, _rank.Count);
            // cameras of things that are not among the best any more become free
            for (int i = 1; i < _views.Count; i++)
            {
                bool keep = false;
                for (int k = 0; k < n && !keep; k++) keep = _rank[k].s == _views[i].source;
                if (!keep) Put(_views[i], null);
            }
            for (int k = 0; k < n; k++)
            {
                bool has = false;
                for (int i = 1; i < _views.Count && !has; i++) has = _views[i].source == _rank[k].s;
                if (has) continue;
                for (int i = 1; i < _views.Count; i++) if (_views[i].source == null) { Put(_views[i], _rank[k].s); break; }
            }
        }

        static void Put(View v, ZHapticSource s)
        {
            if (v.source == s) return;
            if (v.source != null) { v.source.Level = 0f; v.source.Seen = 0f; }
            v.source = s;
            v.age = 0;
            v.level = v.raw = v.seen = v.left = v.right = 0f;
            v.gpu.ResetHistory();
            v.extractor.Reset();
            v.synth.Reset();
        }

        // ---- one frame -------------------------------------------------------------------------------------------------------------

        void LateUpdate()
        {
            if (!_ready || rig == null || guns == null) return;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 1f / 144f, 1f / 15f);
            if (Time.captureFramerate > 0) dt = 1f / Time.captureFramerate;
            _dt = Mathf.Lerp(_dt, dt, 0.1f);
            if (mode == FeelMode.Off)
            {
                foreach (var v in _views) Put(v, null);
                Send(0f, 0f);
                return;
            }
            double t0 = Time.realtimeSinceStartupAsDouble;
            Choose();

            var full = new RectInt(0, 0, analysis.Size, analysis.Size);
            _cmd.Clear();
            bool any = false;
            foreach (var v in _views)
            {
                v.drawn = v.source != null && v.source.isActiveAndEnabled;
                if (!v.drawn) continue;
                any = true;
                Draw(v);
                v.gpu.EnqueueCapture(_cmd, v.image, HapticLensLens.SourceIsLinear);
                v.gpu.EnqueueAnalysis(_cmd, full, 0f, false, 1f);
            }
            if (any) Graphics.ExecuteCommandBuffer(_cmd);

            float left = 0f, right = 0f, gun = 0f;
            Vector3 eye = rig.head.transform.position;
            foreach (var v in _views)
            {
                if (!v.drawn) { v.level = 0f; continue; }
                var s = v.source;
                v.gpu.StatsBuffer.GetData(v.stats); // the first read waits for the GPU, the others are there
                var stats = MotionStats.FromArray(v.stats, v.gpu.PixelCount);
                // acceleration between frames grows with the frame time: the same strength at 72, 90 and 120 Hz
                float rate = Mathf.Clamp(1f / 72f / _dt, 0.55f, 1.8f);
                v.extractor.Process(stats, extraction, t0, out float signal, s.fullScale / rate);
                v.raw = v.extractor.LastRaw;
                var f = v.synth.Push(signal, t0, 1f / _dt, synthesis, true);
                float a = ++v.age <= Muted ? 0f : Mathf.Clamp01((f.amplitude - s.floor) / (1f - s.floor));
                v.level = Mathf.Max(a, release > 0f ? v.level * Mathf.Exp(-_dt / release) : 0f);

                float goal = mode == FeelMode.Everything || (s.held && !gunNeedsToBeSeen) ? 1f : SeenShare(s);
                v.seen = v.age <= Muted ? goal : seenFade > 0f ? Mathf.MoveTowards(v.seen, goal, _dt / seenFade) : goal;
                float d = Vector3.Distance(eye, s.Centre);
                v.distanceGain = s.held ? 1f : Mathf.Clamp01(nearDistance / Mathf.Max(0.1f, d));
                float o = v.level * v.seen * v.distanceGain * s.gain * (s.held ? gunGain : worldGain);
                s.Seen = v.seen;
                s.Level = o;
                if (s.held) { gun = Mathf.Clamp01(o); v.left = v.right = gun; continue; }

                // both hands feel the scene, the nearer one more
                float side = Vector3.Dot((s.Centre - eye).normalized, rig.head.transform.right);
                v.left = Mathf.Clamp01(o * Mathf.Clamp01(0.85f - 0.75f * side));
                v.right = Mathf.Clamp01(o * Mathf.Clamp01(0.85f + 0.75f * side));
                left = 1f - (1f - left) * (1f - v.left);
                right = 1f - (1f - right) * (1f - v.right);
            }
            GunLevel = gun;
            if (rig.GunHand == HapticHand.Left) left = Mathf.Max(left, gun); else right = Mathf.Max(right, gun);
            Send(left, right);
            Frames++;
            CostMs = Mathf.Lerp(CostMs, (float)(Time.realtimeSinceStartupAsDouble - t0) * 1000f, 0.05f);
        }

        void Draw(View v)
        {
            var s = v.source;
            Transform f = s.frame;
            Vector3 dir = f.TransformDirection(s.towardsCamera.normalized), c = s.Centre;
            float scale = s.held ? 1f : f.lossyScale.y, r = s.radius * scale, dist = r * 4f;
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, f.up)) > 0.95f ? f.forward : f.up;
            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(c + dir * dist, Quaternion.LookRotation(-dir, up), Vector3.one).inverse;
            var proj = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-r, r, -r, r, dist * 0.2f, dist * 2.2f), true);
            _cmd.SetRenderTarget(v.image);
            _cmd.ClearRenderTarget(true, true, Color.black);
            _cmd.DrawProcedural(Matrix4x4.identity, _lens, 1, MeshTopology.Triangles, 3); // grain: never a completely black picture
            _cmd.SetGlobalMatrix(VpId, proj * view);
            _cmd.SetGlobalVector(DirId, dir);
            foreach (var m in s.parts)
            {
                if (m == null || !m.gameObject.activeInHierarchy || m.sharedMesh == null) continue;
                var mesh = m.sharedMesh;
                for (int k = 0; k < mesh.subMeshCount; k++) _cmd.DrawMesh(mesh, m.transform.localToWorldMatrix, _lens, k, 0);
            }
        }

        void Send(float left, float right)
        {
            LeftOut = left;
            RightOut = right;
            foreach (var o in outputs)
            {
                if (o == null || !o.isActiveAndEnabled) continue;
                o.routing = HandRouting.HoldingHand; // each frame goes to the hand it names
                o.SubmitHand(new HapticFrame { hand = HapticHand.Left, active = left > 0f, amplitude = left, envelope = left }, _dt);
                o.SubmitHand(new HapticFrame { hand = HapticHand.Right, active = right > 0f, amplitude = right, envelope = right }, _dt);
            }
        }

        // ---- monitor -----------------------------------------------------------------------------------------------------------------

        void OnGUI()
        {
            if (!showViews || !_ready) return;
            const int s = 128, gap = 8;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = false };
            GUI.Box(new Rect(8, 8, _views.Count * (s + gap) + gap + 92, s + 74), "");
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                float x = 8 + gap + i * (s + gap);
                if (v.source != null)
                {
                    GUI.color = v.seen > 0.5f || mode == FeelMode.Everything ? Color.white : new Color(1f, 1f, 1f, 0.35f);
                    GUI.DrawTexture(new Rect(x, 34, s, s), v.image, ScaleMode.StretchToFill, false);
                    GUI.color = Color.white;
                }
                GUI.Label(new Rect(x, 12, s, 20), v.source != null ? v.source.name.Replace("(Clone)", "") : "-", style);
                Bar(new Rect(x, 34 + s + 4, s, 10), v.source != null ? v.source.Level : 0f, new Color(1f, 0.7f, 0.3f));
                GUI.Label(new Rect(x, 34 + s + 14, s, 20), v.source != null ? $"raw {v.raw:0.00}  seen {v.seen:0.0}" : "", style);
            }
            float bx = 8 + gap + _views.Count * (s + gap);
            GUI.Label(new Rect(bx, 12, 90, 20), "L / R", style);
            Tall(new Rect(bx, 34, 24, s), LeftOut);
            Tall(new Rect(bx + 34, 34, 24, s), RightOut);
            GUI.Label(new Rect(bx, 34 + s + 4, 110, 20), $"{CostMs:0.0} ms", style);
            GUI.Label(new Rect(bx, 34 + s + 20, 110, 20), mode.ToString(), style);
        }

        static void Bar(Rect r, float v, Color c)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.15f); GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = c; GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        static void Tall(Rect r, float v)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.15f); GUI.DrawTexture(r, Texture2D.whiteTexture);
            float h = r.height * Mathf.Clamp01(v);
            GUI.color = new Color(0.5f, 0.95f, 0.75f); GUI.DrawTexture(new Rect(r.x, r.yMax - h, r.width, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
    }
}
