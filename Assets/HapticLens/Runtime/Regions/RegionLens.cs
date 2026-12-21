using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens
{
    /// <summary>The scene regions whose motion can drive the vibration (Switch: Hand or Around, by what each hand does).</summary>
    public enum RegionCondition
    {
        /// <summary>Motion inside what the user sees (the head camera's real view).</summary>
        Eye,
        /// <summary>Motion of the object each hand holds, in the object's own frame (moving the hand is compensated).</summary>
        Hand,
        /// <summary>Motion all around the user (360 degrees) except the held objects.</summary>
        Around,
        /// <summary>Hand + Around.</summary>
        World,
        /// <summary>Per hand, switched by what that hand does: its Hand region while its tool runs (and a moment after),
        /// otherwise the Around of its side. Hand and Around take turns instead of being combined as in World.</summary>
        Switch,
        /// <summary>Per hand: what it holds (as Hand); an empty hand gets the nearest moving thing as seen from the eye:
        /// a box around it in a camera at the eye point (far things are small in it), the nearest one when several move.</summary>
        Nearest,
        /// <summary>As Nearest, on the thing the user looks at (after a moment); looking at another thing moves it there,
        /// looking at nothing keeps it (the vibration then comes from the side the thing is on).</summary>
        GazeLock,
        /// <summary>As Nearest, on a thing coming nearer by at least a threshold; nothing otherwise.</summary>
        Approach,
    }

    /// <summary>
    /// Renders the images of the four scene regions every analysis frame; every image is its own analysis view and
    /// belongs to exactly one region:
    /// <list type="bullet">
    /// <item>Eye (1): its own wide camera at a stabilised eye point that slowly turns after the head (critically
    /// damped: turning the head makes only a glide far below the motion band), masked to what the head camera really
    /// shows (its projection, both eyes in stereo);</item>
    /// <item>Hand L / Hand R (3 + 3): views of the object each hand holds, alone (isolated), on the axes of its own
    /// frame (HapticLens MultiView, ObjectLocal): they move and turn with it;</item>
    /// <item>Around (6): cube faces around the stabilised eye point, axes fixed at the start, without the held objects.</item>
    /// </list>
    /// World is Hand + Around. Turning or moving the head makes no image motion, nor does carrying a held object.
    /// The Eye mask is for <see cref="HapticLensMotionGPU.EnqueueAnalysis"/>: (tan of the image's half fov, 1 if
    /// stereo, 0, +2 keep what the head camera sees) with <see cref="MaskMatrix"/> (and <see cref="MaskMatrix2"/>).
    /// </summary>
    public class RegionLens : MonoBehaviour
    {
        public const int EyeFirst = 0, EyeCount = 1,
                         HandFirst = 1, HandPerHand = 3, HandCount = 2 * HandPerHand,
                         AroundFirst = HandFirst + HandCount, AroundCount = 6,
                         TargetFirst = AroundFirst + AroundCount, TargetCount = 3,
                         ViewCount = TargetFirst + TargetCount;
        /// <summary>Every view is one rendered image.</summary>
        public const int RenderCount = ViewCount, FaceCount = AroundCount;
        static readonly string[] s_faces = { "Front", "Back", "Left", "Right", "Up", "Down" };
        static readonly string[] s_axes = { "X", "Y", "Z" };
        public static string FaceName(int f) => f >= 0 && f < FaceCount ? s_faces[f] : f.ToString();
        public static bool IsEyeView(int v) => v >= EyeFirst && v < EyeFirst + EyeCount;
        public static bool IsHandView(int v) => v >= HandFirst && v < HandFirst + HandCount;
        public static bool IsAroundView(int v) => v >= AroundFirst && v < AroundFirst + AroundCount;
        public static bool IsTargetView(int v) => v >= TargetFirst && v < TargetFirst + TargetCount;
        /// <summary>The target condition of a target view.</summary>
        public static RegionCondition TargetOf(int v) => TargetConditions[v - TargetFirst];
        /// <summary>Which hand a Hand view belongs to.</summary>
        public static HapticHand HandOf(int v) => !IsHandView(v) ? HapticHand.None : v - HandFirst < HandPerHand ? HapticHand.Left : HapticHand.Right;
        public static int HandView(HapticHand h, int axis) => HandFirst + (h == HapticHand.Left ? 0 : HandPerHand) + axis;
        public static string ImageName(int v) =>
            IsEyeView(v) ? "Eye"
            : IsHandView(v) ? $"Hand {(HandOf(v) == HapticHand.Left ? "L" : "R")} {s_axes[(v - HandFirst) % HandPerHand]}"
            : IsAroundView(v) ? s_faces[v - AroundFirst]
            : IsTargetView(v) ? TargetOf(v).ToString() : v.ToString();
        /// <summary>Name of view v, e.g. eye, hand_l_x, around_up.</summary>
        public static string ViewName(int v) =>
            IsEyeView(v) ? "eye"
            : IsHandView(v) ? $"hand_{(HandOf(v) == HapticHand.Left ? "l" : "r")}_{s_axes[(v - HandFirst) % HandPerHand].ToLowerInvariant()}"
            : IsAroundView(v) ? "around_" + s_faces[v - AroundFirst].ToLowerInvariant()
            : IsTargetView(v) ? TargetOf(v).ToString().ToLowerInvariant() : v.ToString();
        /// <summary>The rendered image view v reads (the same index).</summary>
        public static int Source(int v) => v;

        [Tooltip("The user's view camera (HMD). Empty = Camera.main.")]
        public Camera viewCamera;
        [Tooltip("The right hand (follows the right controller in VR, the scripted hand on the desktop).")]
        public Transform handAnchor;
        [Tooltip("The left hand.")]
        public Transform leftHandAnchor;
        [Tooltip("Take the held objects from RegionGrabRegistry every frame (grip in VR, scripted hands on the desktop).")]
        public bool followGrabs = true;
        [Tooltip("Object held in the left / right hand: its frame carries that hand's cameras, its renderers are that hand's image.")]
        public Transform heldLeft, heldRight;
        [Tooltip("The body: the cube takes its yaw once, at the start (empty = the view camera's root, the XR rig).")]
        public Transform bodyBasis;

        [Header("Stabilised eye point (Eye and Around)")]
        [Tooltip("How slowly the eye point follows the head, seconds (critically damped). Head bobs stay out of the motion band.")]
        [Range(0.1f, 3f)] public float eyeFollowTime = 0.6f;
        [Tooltip("Farther than this from the head (teleport, recentre), the eye point jumps to the head and the filters restart, metres.")]
        public float eyeSnapDistance = 0.6f;
        [Tooltip("On: the Eye and Around cameras stand still where the head was, and jump to the head (their filters restart " +
                 "cleanly) once it is farther than positionHoldDistance. A camera gliding after the head makes near things " +
                 "shift against far ones (parallax) and shadows shimmer: motion of the user's own, not of the scene. " +
                 "Off: they glide after the head (eyeFollowTime).")]
        public bool holdPosition = true;
        [Tooltip("Hold mode: farther than this from the cameras, metres, they jump to the head.")]
        [Range(0.05f, 1f)] public float positionHoldDistance = 0.3f;

        [Header("Eye camera")]
        [Tooltip("Field of view of the Eye camera, degrees: wider than the headset's so the real view stays inside while the head turns within the hold range.")]
        [Range(60f, 150f)] public float eyeFov = 140f;
        [Tooltip("On: the Eye camera stands still in the world while the head looks around inside it, and jumps to the head's direction " +
                 "(its filter restarts cleanly) once the head turns farther than eyeHoldAngle: it never turns continuously, so " +
                 "turning the head makes no image motion (a continuously turning camera moves the whole wide image, which the " +
                 "global-average subtraction cannot cancel: perspective makes that motion uneven). Off: it turns after the head " +
                 "(eyeTurnTime).")]
        public bool eyeHoldStill = true;
        [Tooltip("Hold mode: farther than this from the camera's direction (or rolled more than this), degrees, the camera jumps to the head.")]
        [Range(5f, 60f)] public float eyeHoldAngle = 25f;
        [Tooltip("How slowly the Eye camera turns after the head, seconds (critically damped): head turns become a glide below the motion band.")]
        [Range(0.05f, 2f)] public float eyeTurnTime = 0.4f;
        [Tooltip("Farther than this from the head's direction, degrees, the Eye camera jumps to it and its filter restarts.")]
        [Range(20f, 90f)] public float eyeSnapAngle = 60f;

        [Header("Hand (held objects)")]
        [Tooltip("Hand camera distance in object radii (HapticLens multiViewDistance).")]
        [Range(1.3f, 10f)] public float handViewDistance = 3f;
        [Tooltip("Extra space around the object in the Hand images (HapticLens lensPadding).")]
        [Range(1f, 2f)] public float handViewPadding = 1.15f;
        [Tooltip("Layers used while rendering to isolate the held objects (left, right). Pick layers nothing else uses.")]
        [Range(0, 31)] public int isolationLayerLeft = 30;
        [Range(0, 31)] public int isolationLayerRight = 31;

        [Header("Common")]
        [Tooltip("Layers the lens never sees (the in-VR panel, toasts and hand models live on UI).")]
        public LayerMask neverRender = 1 << 5;
        [Tooltip("Moves every renderer of the rig (controller rays, reticles, poke points, controller models) and of the hand " +
                 "anchors to the first neverRender layer: the user still sees them, the lens never does. A ray sweeping with " +
                 "the hand is the largest motion in the Eye and Around images (it moves whenever the hand or the body moves, " +
                 "e.g. when the head turns).")]
        public bool hideRigFromLens = true;
        public Color background = Color.black;
        [Tooltip("Far clip plane of the Eye camera and the cube faces, metres.")]
        public float farClip = 300f;

        sealed class Held
        {
            public Transform obj, cachedFor, lastRendered;
            public readonly List<Renderer> renderers = new List<Renderer>();
            public Vector3 localCenter;
            public float localRadius = 0.05f;
            public bool changed;
        }

        Camera _cam;
        RenderTexture[] _rts = new RenderTexture[0];
        readonly Vector4[] _masks = new Vector4[ViewCount];
        readonly Matrix4x4[] _maskRot = new Matrix4x4[ViewCount], _maskRot2 = new Matrix4x4[ViewCount];
        Matrix4x4 _eyePV1, _eyePV2;
        bool _eyeStereo;
        int _eyeMatricesFrame = -1;
        // Last frame the head camera finished rendering in stereo: only then are its stereo matrices set (asking
        // earlier, e.g. while the XR session starts, logs a warning on every call and stalls the editor).
        Camera _watchedHead;
        int _headStereoFrame = -1000;
        readonly Vector3[] _pos = new Vector3[RenderCount];
        readonly Quaternion[] _rot = new Quaternion[RenderCount];
        readonly float[] _fov = new float[RenderCount];
        readonly Vector2[] _clip = new Vector2[RenderCount];
        readonly Held _left = new Held(), _right = new Held();
        readonly Held[] _targets = { new Held(), new Held(), new Held() };
        readonly List<(GameObject go, int layer)> _layerCache = new List<(GameObject, int)>();
        bool _init;
        Vector3 _cubePos, _cubeVel;
        Quaternion _cubeBasis = Quaternion.identity;
        Vector3 _eyeFwd, _eyeUp, _eyeFwdVel, _eyeUpVel;
        double _lastRender = -1;

        public int Size => _rts.Length > 0 ? _rts[0].width : 0;
        public RenderTexture Image(int img) => img >= 0 && img < _rts.Length ? _rts[img] : null;
        /// <summary>The image view v reads.</summary>
        public RenderTexture Texture(int v) => Image(Source(v));
        /// <summary>Region mask of view v (see the class summary; zero = the whole image).</summary>
        public Vector4 Mask(int v) => _masks[v];
        public Matrix4x4 MaskMatrix(int v) => _maskRot[v];
        /// <summary>Second eye's matrix of the Eye mask (stereo; see <see cref="Mask"/>.y).</summary>
        public Matrix4x4 MaskMatrix2(int v) => _maskRot2[v];
        /// <summary>True once after the eye point jumped to the head: the Eye and Around filters must restart.</summary>
        public bool CubeJumped { get; private set; }
        /// <summary>True once after the Eye camera jumped to the head's direction: the Eye filter must restart.</summary>
        public bool EyeJumped { get; private set; }
        /// <summary>True once after what that hand holds changed: its filters must restart.</summary>
        public bool HeldChanged(HapticHand h) => h == HapticHand.Left ? _left.changed : h == HapticHand.Right && _right.changed;
        public Vector3 CubeCenter => _cubePos;
        public Quaternion ImageRotation(int img) => _rot[img];
        public float ImageTanHalf(int img) => Mathf.Tan(_fov[img] * 0.5f * Mathf.Deg2Rad);
        public Quaternion CubeBasis => _cubeBasis;
        public Camera Head => viewCamera != null ? viewCamera : Camera.main;
        public Vector3 HandCenter => handAnchor != null ? handAnchor.position : (Head != null ? Head.transform.position + Head.transform.forward * 0.4f : transform.position);
        public Transform Body => bodyBasis != null ? bodyBasis : (Head != null ? Head.transform.root : transform);
        /// <summary>Yaw-only orientation of the body.</summary>
        public Quaternion BodyYaw => Quaternion.Euler(0f, Body.eulerAngles.y, 0f);
        public Transform HeldBy(HapticHand h) => h == HapticHand.Left ? heldLeft : h == HapticHand.Right ? heldRight : null;
        public Transform AnchorOf(HapticHand h) => h == HapticHand.Left ? leftHandAnchor : handAnchor;
        /// <summary>Centre and radius of the bounds of what hand h holds (taken in its own frame), world units.</summary>
        public Vector3 HeldCenter(HapticHand h)
        {
            var s = Sync(h);
            if (s?.obj != null) return s.obj.TransformPoint(s.localCenter);
            var a = AnchorOf(h);
            return a != null ? a.position : HandCenter;
        }
        public float HeldRadius(HapticHand h)
        {
            var s = Sync(h);
            return s?.obj != null ? s.localRadius * MaxAbs(s.obj.lossyScale) : 0.1f;
        }

        static float MaxAbs(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));

        /// <summary>Does the mask of a view keep pixel (x, y) (pixel centres at +0.5)? The CPU twin of the GPU MaskField.</summary>
        public static bool Keeps(Vector4 m, Matrix4x4 rot, Matrix4x4 rot2, float px, float py, int n)
        {
            if (m.w == 0f) return true;
            if (m.w > 1.5f)
            {
                var ray = new Vector4((px / n * 2f - 1f) * m.x, (py / n * 2f - 1f) * m.x, 1f, 0f);
                return InClip(rot * ray) || (m.y > 0.5f && InClip(rot2 * ray));
            }
            float dx = px - m.x, dy = py - m.y;
            bool inside = dx * dx + dy * dy <= m.z * m.z;
            return m.w > 0f ? inside : !inside;
        }

        public void Configure(int size)
        {
            if (_cam == null)
            {
                var go = new GameObject("Region Lens Camera") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                _cam = go.AddComponent<Camera>();
                _cam.enabled = false;
                _cam.stereoTargetEye = StereoTargetEyeMask.None;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.allowMSAA = false;
                _cam.allowHDR = false;
                _cam.useOcclusionCulling = false;
                _cam.aspect = 1f;
            }
            if (_rts.Length == RenderCount && _rts[0] != null && _rts[0].width == size) return;
            Release();
            _rts = new RenderTexture[RenderCount];
            for (int i = 0; i < RenderCount; i++)
            {
                _rts[i] = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                {
                    name = $"Region Lens {ImageName(i)}",
                    antiAliasing = 1,
                    filterMode = FilterMode.Point,
                };
                _rts[i].Create();
            }
        }

        void OnEnable()
        {
            Camera.onPostRender += OnCameraRendered;
            RenderPipelineManager.endCameraRendering += OnCameraRenderedSrp;
        }

        void OnDisable()
        {
            Camera.onPostRender -= OnCameraRendered;
            RenderPipelineManager.endCameraRendering -= OnCameraRenderedSrp;
        }

        void OnCameraRenderedSrp(ScriptableRenderContext _, Camera c) => OnCameraRendered(c);

        void OnCameraRendered(Camera c)
        {
            if (c != null && c == Head && c.stereoEnabled) _headStereoFrame = Time.frameCount;
        }

        void OnDestroy() => Release();

        void Release()
        {
            foreach (var t in _rts)
                if (t != null)
                {
                    t.Release();
                    if (Application.isPlaying) Destroy(t); else DestroyImmediate(t);
                }
            _rts = new RenderTexture[0];
        }

        Held Sync(HapticHand h)
        {
            var s = h == HapticHand.Left ? _left : h == HapticHand.Right ? _right : null;
            if (s == null) return null;
            s.obj = HeldBy(h);
            if (s.cachedFor != s.obj) Collect(s);
            return s;
        }

        /// <summary>Collects the held object's renderers and its bounds in its own frame.</summary>
        void Collect(Held s)
        {
            s.cachedFor = s.obj;
            s.renderers.Clear();
            if (s.obj == null) return;
            var inv = s.obj.worldToLocalMatrix;
            Bounds b = default;
            bool any = false;
            foreach (var r in s.obj.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || (neverRender.value & (1 << r.gameObject.layer)) != 0) continue;
                s.renderers.Add(r);
                var wb = r.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var c = wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    var lc = inv.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(lc, Vector3.zero); any = true; }
                    else b.Encapsulate(lc);
                }
            }
            s.localCenter = any ? b.center : Vector3.zero;
            s.localRadius = any ? Mathf.Max(0.01f, b.extents.magnitude) : 0.05f;
        }

        /// <summary>Recollects the held objects' renderers and bounds (after their geometry changed).</summary>
        public void RefreshHeld()
        {
            _left.cachedFor = null;
            _right.cachedFor = null;
        }

        static bool InClip(Vector4 c) => c.w > 0f && Mathf.Abs(c.x) <= c.w && Mathf.Abs(c.y) <= c.w;

        /// <summary>
        /// The view the user really sees: the head camera's projection x view (its real field of view and aspect,
        /// Game view or headset); in stereo both eyes, the Eye region being what either eye sees.
        /// </summary>
        void UpdateEyeMatrices(Camera head)
        {
            if (_eyeMatricesFrame == Time.frameCount && _watchedHead == head) return; // once per frame
            _eyeMatricesFrame = Time.frameCount;
            _watchedHead = head;
            _eyeStereo = head.stereoEnabled && Time.frameCount - _headStereoFrame <= 2;
            if (_eyeStereo)
            {
                _eyePV1 = head.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left) * head.GetStereoViewMatrix(Camera.StereoscopicEye.Left);
                _eyePV2 = head.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right) * head.GetStereoViewMatrix(Camera.StereoscopicEye.Right);
            }
            else
            {
                _eyePV1 = head.projectionMatrix * head.worldToCameraMatrix;
                _eyePV2 = _eyePV1;
            }
        }

        [Tooltip("Target conditions (Nearest, GazeLock, Onset, Approach): field of view of their camera at the eye point, degrees (a far thing is small in it).")]
        [Range(20f, 120f)] public float nearFov = 60f;
        [Tooltip("A thing moves when one of its parts moves faster than this, m/s.")]
        public float nearMoveSpeed = 0.02f;
        [Tooltip("Nearest: another moving thing takes over when it is nearer by this much, metres.")]
        public float nearSwitchMargin = 0.1f;
        [Tooltip("GazeLock: looking at a thing this long locks it, seconds.")]
        public float gazeDwellSec = 0.3f;
        [Tooltip("GazeLock: the thing is looked at when its centre is within this angle of the view direction (or inside its own angular size), degrees.")]
        public float gazeAngle = 15f;
        [Tooltip("Approach: the thing must come this much nearer within approachWindowSec, metres (less: no vibration).")]
        public float approachDistance = 0.3f;
        public float approachWindowSec = 1f;

        /// <summary>Target conditions, in the order of their views.</summary>
        public static readonly RegionCondition[] TargetConditions = { RegionCondition.Nearest, RegionCondition.GazeLock, RegionCondition.Approach };
        public static int TargetIndex(RegionCondition c) => System.Array.IndexOf(TargetConditions, c);
        public static bool IsTargetCondition(RegionCondition c) => TargetIndex(c) >= 0;

        Held T(RegionCondition c) { int k = TargetIndex(c); return k >= 0 ? _targets[k] : null; }
        /// <summary>The thing the box of target condition c is on (null: none now).</summary>
        public Transform Target(RegionCondition c) => T(c)?.obj;
        /// <summary>True once after the target of c changed or its camera turned: its filters must restart.</summary>
        public bool TargetChanged(RegionCondition c) => T(c)?.changed ?? false;
        public Vector3 TargetCenter(RegionCondition c) { var s = T(c); return s?.obj != null ? s.obj.TransformPoint(s.localCenter) : _cubePos; }
        public float TargetRadius(RegionCondition c) { var s = T(c); return s?.obj != null ? s.localRadius * MaxAbs(s.obj.lossyScale) : 0.1f; }
        public float TargetDistance(RegionCondition c) => Vector3.Distance(TargetCenter(c), _cubePos);
        /// <summary>Is t part of the target of c?</summary>
        public bool InTarget(RegionCondition c, Transform t) => t != null && Target(c) != null && Thing(t) == Target(c);

        /// <summary>A thing of the scene: the ancestor right below the scene root (a washer with its drum and load, a
        /// person with all limbs).</summary>
        static Transform Thing(Transform t)
        {
            while (t.parent != null && t.parent.parent != null) t = t.parent;
            return t;
        }

        bool IsHeldThing(Transform g)
        {
            foreach (var h in new[] { heldLeft, heldRight })
                if (h != null && (h.IsChildOf(g) || g.IsChildOf(h))) return true;
            return false;
        }

        sealed class ThingState
        {
            public Vector3 localCenter;
            public float radius, dist, moveDist, gaze, partAngle;
            public bool moving, held;
            public readonly Queue<(float t, float d)> history = new Queue<(float, float)>();
        }
        readonly Dictionary<Transform, ThingState> _things = new Dictionary<Transform, ThingState>();
        float _thingsTime = -1f;

        /// <summary>Updates per thing: moving now (a part faster than nearMoveSpeed), distance of its moving parts and of
        /// its whole bounds (taken once, in the root's frame: only moving the whole thing changes it), how long it has
        /// been looked at.</summary>
        void UpdateThings(Camera head)
        {
            float now = Time.time, dt = _thingsTime < 0f ? 0f : now - _thingsTime;
            _thingsTime = now;
            Vector3 hp = head.transform.position, hf = head.transform.forward;
            foreach (var st in _things.Values) { st.moving = false; st.moveDist = float.MaxValue; st.partAngle = 180f; }
            foreach (var src in RegionMotionSource.All)
            {
                if (src == null) continue;
                var g = Thing(src.transform);
                if (!_things.TryGetValue(g, out var st))
                {
                    st = _things[g] = new ThingState();
                    var tmp = new Held { obj = g };
                    Collect(tmp);
                    st.localCenter = tmp.localCenter;
                    st.radius = tmp.localRadius * MaxAbs(g.lossyScale);
                }
                st.partAngle = Mathf.Min(st.partAngle, Vector3.Angle(hf, src.Center - hp)); // looking at a moving part (a fan's head) counts
                if (src.Speed >= nearMoveSpeed)
                {
                    st.moving = true;
                    st.moveDist = Mathf.Min(st.moveDist, Vector3.Distance(src.Center, _cubePos));
                }
            }
            foreach (var kv in _things)
            {
                var st = kv.Value;
                st.held = IsHeldThing(kv.Key) || kv.Key.GetComponentInChildren<RegionGrabbable>(true) != null; // a tool: only ever felt through Hand
                Vector3 c = kv.Key.TransformPoint(st.localCenter);
                st.dist = Vector3.Distance(c, _cubePos);
                st.history.Enqueue((now, st.dist));
                while (st.history.Count > 0 && st.history.Peek().t < now - approachWindowSec) st.history.Dequeue();
                Vector3 to = c - hp;
                float ang = Vector3.Angle(hf, to), size = Mathf.Atan2(st.radius, Mathf.Max(0.01f, to.magnitude)) * Mathf.Rad2Deg;
                st.gaze = !st.held && (ang <= Mathf.Max(gazeAngle, size) || st.partAngle <= gazeAngle) ? st.gaze + dt : 0f;
            }
        }

        /// <summary>Picks the targets: Nearest = the nearest moving thing (kept until another is nearer by
        /// nearSwitchMargin); GazeLock = the thing looked at for gazeDwellSec, the nearest of them if several (kept while
        /// the user looks at nothing); Approach = the nearest thing coming at least approachDistance
        /// nearer within approachWindowSec. Held things are never targets.</summary>
        void PickTargets()
        {
            Transform near = null, gaze = null, appr = null;
            float nd = float.MaxValue, gd = float.MaxValue, ad = float.MaxValue;
            foreach (var kv in _things)
            {
                var st = kv.Value;
                if (st.held) continue;
                if (st.moving && st.moveDist < nd) { near = kv.Key; nd = st.moveDist; }
                if (st.gaze >= gazeDwellSec && st.dist < gd) { gaze = kv.Key; gd = st.dist; }
                if (st.moving && st.history.Count > 0 && st.history.Peek().d - st.dist >= approachDistance && st.dist < ad) { appr = kv.Key; ad = st.dist; }
            }
            var cur = _targets[0].obj;
            if (near != null && cur != null && near != cur && _things.TryGetValue(cur, out var cs) && cs.moving && !cs.held && cs.moveDist - nd < nearSwitchMargin)
                near = cur;
            var lockedGaze = _targets[1].obj;
            if (gaze == null && lockedGaze != null && _things.TryGetValue(lockedGaze, out var gs) && !gs.held) gaze = lockedGaze;
            var picks = new[] { near, gaze, appr };
            for (int k = 0; k < _targets.Length; k++)
            {
                var s = _targets[k];
                if (picks[k] != s.obj)
                    Debug.Log($"[HapticLens] {TargetConditions[k]}: {(picks[k] != null ? picks[k].name : "-")}");
                s.obj = picks[k];
                if (s.cachedFor != s.obj) Collect(s);
                s.changed = s.obj != s.lastRendered;
                s.lastRendered = s.obj;
            }
        }

        /// <summary>A target camera: at the eye point, aimed at its thing when it was taken (re-aimed when it leaves the
        /// middle of the image).</summary>
        void PlaceTarget(int k, Vector3 eye)
        {
            int i = TargetFirst + k;
            var s = _targets[k];
            Vector3 dir = (s.obj != null ? s.obj.TransformPoint(s.localCenter) : eye) - eye;
            if (s.obj != null && dir.sqrMagnitude > 1e-6f
                && (s.changed || Vector3.Angle(_rot[i] * Vector3.forward, dir) > nearFov * 0.25f))
            {
                _rot[i] = Quaternion.LookRotation(dir.normalized, Vector3.up);
                s.changed = true;
            }
            _pos[i] = eye;
            _fov[i] = nearFov;
            _clip[i] = new Vector2(0.03f, farClip);
        }

        /// <summary>The box of a target: a disc mask around its bounds (none: an empty disc).</summary>
        void MaskTarget(int k, int n)
        {
            int i = TargetFirst + k;
            var s = _targets[k];
            _masks[i] = new Vector4(0f, 0f, 0f, 1f);
            if (s.obj == null) return;
            float t = ImageTanHalf(i);
            Vector3 local = Quaternion.Inverse(_rot[i]) * (s.obj.TransformPoint(s.localCenter) - _pos[i]);
            if (local.z <= 0.01f) return;
            float px = (local.x / local.z / t * 0.5f + 0.5f) * n, py = (local.y / local.z / t * 0.5f + 0.5f) * n;
            float r = Mathf.Max(3f, s.localRadius * MaxAbs(s.obj.lossyScale) / local.z / t * 0.5f * n * 1.2f);
            _masks[i] = new Vector4(px, py, r, 1f);
        }

        /// <summary>Is a world point inside what the user sees (the Eye region)?</summary>
        public bool InEye(Vector3 p)
        {
            var head = Head;
            if (head == null) return false;
            UpdateEyeMatrices(head);
            var w = new Vector4(p.x, p.y, p.z, 1f);
            return InClip(_eyePV1 * w) || (_eyeStereo && InClip(_eyePV2 * w));
        }

        /// <summary>Which hand holds this transform (None = not held).</summary>
        public HapticHand HeldHand(Transform t)
        {
            if (t == null) return HapticHand.None;
            if (heldRight != null && t.IsChildOf(heldRight)) return HapticHand.Right;
            if (heldLeft != null && t.IsChildOf(heldLeft)) return HapticHand.Left;
            return HapticHand.None;
        }

        void UpdateStabiliser(Transform head)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float dt = _lastRender > 0 ? Mathf.Clamp((float)(now - _lastRender), 0f, 0.25f) : 0f;
            _lastRender = now;
            CubeJumped = false;
            EyeJumped = false;
            Vector3 eye = head.position, fwd = head.forward, up = head.up;
            if (!_init)
            {
                _init = true;
                _cubePos = eye;
                _cubeVel = Vector3.zero;
                _cubeBasis = BodyYaw; // fixed from now on: turning (or snap-turning) never rotates the cube
                _eyeFwd = fwd; _eyeUp = up; _eyeFwdVel = _eyeUpVel = Vector3.zero;
                return;
            }
            if (holdPosition)
            {
                if ((eye - _cubePos).magnitude > positionHoldDistance)
                {
                    _cubePos = eye;
                    _cubeVel = Vector3.zero;
                    CubeJumped = true;
                }
            }
            else if ((eye - _cubePos).magnitude > eyeSnapDistance)
            {
                _cubePos = eye;
                _cubeVel = Vector3.zero;
                CubeJumped = true;
            }
            else if (dt > 0f) _cubePos = Vector3.SmoothDamp(_cubePos, eye, ref _cubeVel, eyeFollowTime, Mathf.Infinity, dt);

            if (eyeHoldStill)
            {
                if (Vector3.Angle(_eyeFwd, fwd) > eyeHoldAngle || Vector3.Angle(_eyeUp, up) > eyeHoldAngle)
                {
                    _eyeFwd = fwd; _eyeUp = up; _eyeFwdVel = _eyeUpVel = Vector3.zero;
                    EyeJumped = true;
                }
            }
            else if (Vector3.Angle(_eyeFwd, fwd) > eyeSnapAngle)
            {
                _eyeFwd = fwd; _eyeUp = up; _eyeFwdVel = _eyeUpVel = Vector3.zero;
                EyeJumped = true;
            }
            else if (dt > 0f)
            {
                _eyeFwd = Vector3.SmoothDamp(_eyeFwd, fwd, ref _eyeFwdVel, eyeTurnTime, Mathf.Infinity, dt);
                _eyeUp = Vector3.SmoothDamp(_eyeUp, up, ref _eyeUpVel, eyeTurnTime, Mathf.Infinity, dt);
            }
            if (_eyeFwd.sqrMagnitude < 1e-6f) _eyeFwd = fwd;
            if (_eyeUp.sqrMagnitude < 1e-6f || Vector3.Cross(_eyeFwd, _eyeUp).sqrMagnitude < 1e-6f) _eyeUp = up;
        }

        float _nextRigSweep;
        bool _rigSweepLogged;

        /// <summary>See <see cref="hideRigFromLens"/>. Every half second: XRI turns visuals on and off and creates some at run time.</summary>
        void HideRigFromLens(Camera head)
        {
            if (!hideRigFromLens || Time.unscaledTime < _nextRigSweep) return;
            _nextRigSweep = Time.unscaledTime + 0.5f;
            int layer = -1;
            for (int l = 0; l < 32; l++) if ((neverRender.value & (1 << l)) != 0) { layer = l; break; }
            if (layer < 0) return;
            int moved = 0;
            foreach (var root in new[] { bodyBasis, head.transform.root, handAnchor, leftHandAnchor })
            {
                if (root == null) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var go = r.gameObject;
                    if (go.layer == layer || go.layer == isolationLayerLeft || go.layer == isolationLayerRight) continue;
                    if (r.GetComponentInParent<RegionGrabbable>() != null) continue; // a held tool is scene content
                    go.layer = layer;
                    moved++;
                }
            }
            if (moved > 0 && !_rigSweepLogged)
            {
                _rigSweepLogged = true;
                Debug.Log($"[HapticLens] {moved} rig renderers (controller rays, reticles, models) moved to layer {layer}: hidden from the lens.");
            }
        }

        /// <summary>Takes what each hand holds from <see cref="RegionGrabRegistry"/> (when <see cref="followGrabs"/>).</summary>
        public void UpdateHeld()
        {
            if (!followGrabs) return;
            heldLeft = RegionGrabRegistry.Held(HapticHand.Left);
            heldRight = RegionGrabRegistry.Held(HapticHand.Right);
        }

        /// <summary>Places and renders all images and sets the masks. Returns false when nothing can be rendered.</summary>
        public bool RenderAll()
        {
            var head = Head;
            if (_cam == null || _rts.Length != RenderCount || head == null) return false;
            HideRigFromLens(head);
            UpdateHeld();
            foreach (var s in new[] { _left, _right })
            {
                Sync(s == _left ? HapticHand.Left : HapticHand.Right);
                s.changed = s.obj != s.lastRendered;
                s.lastRendered = s.obj;
            }
            int n = _rts[0].width;
            UpdateStabiliser(head.transform);
            Vector3 eye = _cubePos;

            // Eye: its own camera, standing still while the head looks around inside it (eyeHoldStill)
            _pos[EyeFirst] = eye;
            _rot[EyeFirst] = Quaternion.LookRotation(_eyeFwd.normalized, _eyeUp.normalized);
            _fov[EyeFirst] = eyeFov;
            _clip[EyeFirst] = new Vector2(0.03f, farClip);

            // Around: cube faces (axes fixed at the start)
            Vector3 f = _cubeBasis * Vector3.forward, r = _cubeBasis * Vector3.right, u = Vector3.up;
            Vector3[] look = { f, -f, -r, r, u, -u };
            Vector3[] up = { u, u, u, u, -f, f };
            for (int k = 0; k < AroundCount; k++)
            {
                int i = AroundFirst + k;
                _pos[i] = eye;
                _rot[i] = Quaternion.LookRotation(look[k], up[k]);
                _fov[i] = 90f;
                _clip[i] = new Vector2(0.03f, farClip);
            }

            // Hand: three cameras on each held object's own axes (they move and turn with it)
            PlaceHeld(HapticHand.Left);
            PlaceHeld(HapticHand.Right);
            // Target conditions: a camera at the eye on the thing each one picks
            UpdateThings(head);
            PickTargets();
            for (int k = 0; k < TargetCount; k++) PlaceTarget(k, eye);

            // Masks: only Eye has one (what the user sees, the head camera's real projection on the Eye image)
            UpdateEyeMatrices(head);
            for (int v = 0; v < ViewCount; v++) { _masks[v] = Vector4.zero; _maskRot[v] = _maskRot2[v] = Matrix4x4.identity; }
            var eyeRot = Matrix4x4.Rotate(_rot[EyeFirst]); // image ray -> world direction (w = 0: positions do not matter)
            _masks[EyeFirst] = new Vector4(ImageTanHalf(EyeFirst), _eyeStereo ? 1f : 0f, 0f, 2f);
            _maskRot[EyeFirst] = _eyePV1 * eyeRot;
            _maskRot2[EyeFirst] = _eyePV2 * eyeRot;
            for (int k = 0; k < TargetCount; k++) MaskTarget(k, n);

            _cam.backgroundColor = background;
            _cam.aspect = 1f;
            int layerL = isolationLayerLeft, layerR = isolationLayerRight;
            bool same = heldLeft != null && heldLeft == heldRight;
            if (same) layerL = layerR; // one object in both hands
            int sceneMask = head.cullingMask & ~neverRender.value;
            int isolated = (1 << isolationLayerLeft) | (1 << isolationLayerRight);
            Draw(EyeFirst, sceneMask & ~isolated); // the held objects too: the user sees them
            Isolate(_right, layerR);
            if (!same) Isolate(_left, layerL);
            try
            {
                for (int k = 0; k < AroundCount; k++) Draw(AroundFirst + k, sceneMask & ~isolated);

                for (int k = 0; k < HandPerHand; k++)
                {
                    Draw(HandView(HapticHand.Left, k), _left.obj != null && _left.renderers.Count > 0 ? 1 << layerL : 0);
                    Draw(HandView(HapticHand.Right, k), _right.obj != null && _right.renderers.Count > 0 ? 1 << layerR : 0);
                }
                for (int k = 0; k < TargetCount; k++) Draw(TargetFirst + k, sceneMask & ~isolated); // what the eye sees there, without the held objects
            }
            finally
            {
                RestoreLayers();
            }
            _cam.targetTexture = null;
            return true;
        }

        void PlaceHeld(HapticHand h) => PlaceObject(h == HapticHand.Left ? _left : _right, HandView(h, 0), HeldCenter(h), HeldRadius(h));

        void PlaceObject(Held s, int first, Vector3 oc, float radius)
        {
            Quaternion basis = s.obj != null ? s.obj.rotation : Quaternion.identity;
            Vector3 ax = basis * Vector3.right, ay = basis * Vector3.up, az = basis * Vector3.forward;
            Vector3[] hLook = { ax, -ay, az };
            Vector3[] hUp = { ay, az, ay };
            float or = Mathf.Max(0.01f, radius);
            float camDist = or * Mathf.Max(1.3f, handViewDistance);
            float hFov = Mathf.Clamp(2f * Mathf.Atan(or * handViewPadding / camDist) * Mathf.Rad2Deg, 1f, 150f);
            for (int k = 0; k < HandPerHand; k++)
            {
                int i = first + k;
                _pos[i] = oc - hLook[k] * camDist;
                _rot[i] = Quaternion.LookRotation(hLook[k], hUp[k]);
                _fov[i] = hFov;
                _clip[i] = new Vector2(Mathf.Max(0.005f, camDist - or * 1.5f), camDist + or * 2f);
            }
        }

        void Draw(int i, int mask)
        {
            _cam.cullingMask = mask;
            _cam.transform.SetPositionAndRotation(_pos[i], _rot[i]);
            _cam.fieldOfView = _fov[i];
            _cam.nearClipPlane = _clip[i].x;
            _cam.farClipPlane = _clip[i].y;
            _cam.targetTexture = _rts[i];
            RenderCamera(_rts[i]);
        }

        void Isolate(Held s, int layer)
        {
            if (s.obj == null) return;
            foreach (var r in s.renderers)
            {
                if (r == null) continue;
                var go = r.gameObject;
                _layerCache.Add((go, go.layer));
                go.layer = layer;
            }
        }

        void RestoreLayers()
        {
            // Reverse order: a GameObject cached twice gets its original layer back last.
            for (int i = _layerCache.Count - 1; i >= 0; i--)
            {
                var (go, layer) = _layerCache[i];
                if (go != null) go.layer = layer;
            }
            _layerCache.Clear();
        }

        void RenderCamera(RenderTexture destination)
        {
            bool submitted = false;
#if UNITY_2023_2_OR_NEWER
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                var request = new RenderPipeline.StandardRequest { destination = destination };
                if (RenderPipeline.SupportsRenderRequest(_cam, request))
                {
                    RenderPipeline.SubmitRenderRequest(_cam, request);
                    submitted = true;
                }
            }
#endif
            if (!submitted) _cam.Render();
        }
    }
}
