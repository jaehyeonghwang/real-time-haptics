using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens
{
    /// <summary>
    /// The "lens": an off-screen camera at the user's eye that follows the held object every analysis
    /// frame and renders a small square image for the motion analysis. It also computes the region of
    /// interest (HapticLens extract_point / extract_radius) in analysis pixels.
    /// </summary>
    public class HapticLensLens : MonoBehaviour
    {
        public LensMode mode = LensMode.MultiView;

        [Tooltip("The user's view camera (HMD). Empty = Camera.main.")]
        public Camera viewCamera;

        [Tooltip("HeadView mode: vertical field of view of the analysis camera.")]
        [Range(20f, 120f)] public float headViewFov = 70f;

        [Tooltip("Render only the held object (black background). Removes the hands and the scene behind it.")]
        public bool isolateTarget = true;

        [Tooltip("Layer used temporarily for isolation. Pick a layer that nothing else uses.")]
        [Range(0, 31)] public int isolationLayer = 31;

        public Color background = Color.black;

        [Tooltip("Layers the lens never sees when the target is not isolated (the in-VR panel lives on UI).")]
        public LayerMask neverRender = 1 << 5;

        [Tooltip("HandCentered framing: radius around the hand covered by the image, metres.")]
        [Range(0.03f, 0.5f)] public float handRegionRadius = 0.2f;

        [Header("WorldFixed framing")]
        [Tooltip("Camera pose for WorldFixed. Empty = the eye pose, aimed at the object, frozen shortly after each grab.")]
        public Transform worldAnchor;
        [Tooltip("WorldFixed vertical field of view, degrees. 0 = fitted at the freeze to the object's radius x worldPadding " +
                 "(60 degrees with an anchor).")]
        [Range(0f, 120f)] public float worldFov = 0f;
        [Tooltip("Auto field of view: the image covers the object's radius times this, leaving room for it to move.")]
        [Range(1f, 10f)] public float worldPadding = 3f;
        [Tooltip("Without an anchor: the camera follows the object for this long after the grab (pull into the hand), " +
                 "then stays fixed in the world until the object is released.")]
        [Range(0f, 2f)] public float worldFreezeDelaySec = 0.35f;

        [Header("MultiView framing (3 orthogonal cameras)")]
        [Tooltip("ObjectLocal: the cameras ride on the object (its swing and turn cancel, moving parts stay). " +
                 "World: world axes centred on the object (translation cancels, rotation stays).")]
        public MultiViewAxes multiViewAxes = MultiViewAxes.ObjectLocal;
        [Tooltip("How the three normalised view signals become one: Max = the view that sees the most motion.")]
        public MultiViewCombine multiViewCombine = MultiViewCombine.Max;
        [Tooltip("Camera distance from the object centre, in object radii (field of view fitted to the object).")]
        [Range(1.3f, 10f)] public float multiViewDistance = 3f;

        public const int MultiViewCount = 3;
        static readonly string[] s_viewNames = { "X", "Y", "Z" };
        public static string ViewName(int i) => i >= 0 && i < s_viewNames.Length ? s_viewNames[i] : i.ToString();

        /// <summary>True for the frame where the WorldFixed camera was frozen (the image jumps: temporal history should restart).</summary>
        public bool FramingJumped { get; private set; }

        Camera _cam;
        RenderTexture _rt;
        RenderTexture[] _rts = new RenderTexture[0];
        RectInt[] _viewRois = new RectInt[1];
        bool[] _viewVisible = new bool[1];
        Vector3[] _viewPos = new Vector3[1];
        Quaternion[] _viewRot = new Quaternion[1];
        Vector2[] _viewGrip = new Vector2[1];

        /// <summary>Number of images rendered per analysis frame (3 in MultiView, otherwise 1).</summary>
        public int ViewCount => Mathf.Max(1, _rts.Length);
        public RenderTexture ViewTexture(int i) => i >= 0 && i < _rts.Length ? _rts[i] : _rt;
        /// <summary>Region of interest of view i in its analysis pixels (valid when <see cref="ViewVisible"/>).</summary>
        public RectInt ViewRoi(int i) => _viewRois[i];
        /// <summary>Whether the region of interest of view i was in front of its camera at the last render.</summary>
        public bool ViewVisible(int i) => _viewVisible[i];
        /// <summary>Where the hand holds the object (<see cref="HapticLensTarget.gripPoint"/>) in view i, in normalised
        /// image coordinates [-1, 1] (x right, y up; may lie outside the image).</summary>
        public Vector2 ViewGrip(int i) => i >= 0 && i < _viewGrip.Length ? _viewGrip[i] : Vector2.zero;
        HapticLensTarget _frozenFor;
        float _freezeAt;
        bool _frozen;
        Vector3 _frozenPos;
        Quaternion _frozenRot;
        float _frozenFov;

        /// <summary>Forget the frozen WorldFixed pose (called when the analysed object changes).</summary>
        public void ResetFraming()
        {
            _frozenFor = null;
            _frozen = false;
        }
        readonly List<(GameObject go, int layer)> _layerCache = new List<(GameObject, int)>();

        public RenderTexture Texture => _rt;
        public Camera LensCamera => _cam;
        public float CurrentFov { get; private set; }

        /// <param name="size">Image size (power of two).</param>
        /// <param name="views">Images per analysis frame: <see cref="MultiViewCount"/> for MultiView, otherwise 1.</param>
        public void Configure(int size, int views = 1)
        {
            views = Mathf.Max(1, views);
            if (_cam == null)
            {
                var go = new GameObject("HapticLens Lens Camera");
                go.transform.SetParent(transform, false);
                go.hideFlags = HideFlags.DontSave;
                _cam = go.AddComponent<Camera>();
                _cam.enabled = false;
                _cam.stereoTargetEye = StereoTargetEyeMask.None;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.allowMSAA = false;
                _cam.allowHDR = false;
                _cam.useOcclusionCulling = false;
                _cam.aspect = 1f;
            }

            if (_rts.Length != views || _rt == null || _rt.width != size)
            {
                ReleaseTextures();
                _rts = new RenderTexture[views];
                for (int i = 0; i < views; i++)
                {
                    _rts[i] = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                    {
                        name = views == 1 ? "HapticLens Lens" : $"HapticLens Lens {ViewName(i)}",
                        antiAliasing = 1,
                        filterMode = FilterMode.Point,
                    };
                    _rts[i].Create();
                }
                _rt = _rts[0];
                _viewRois = new RectInt[views];
                _viewVisible = new bool[views];
                _viewPos = new Vector3[views];
                _viewRot = new Quaternion[views];
                _viewGrip = new Vector2[views];
            }
            _cam.targetTexture = _rt;
        }

        void ReleaseTextures()
        {
            foreach (var t in _rts)
                if (t != null) { t.Release(); DestroySafe(t); }
            _rts = new RenderTexture[0];
            _rt = null;
        }

        /// <summary>True when the project renders in linear colour space (the luma capture then gamma-encodes).</summary>
        public static bool SourceIsLinear => QualitySettings.activeColorSpace == ColorSpace.Linear;

        /// <summary>
        /// Aims the lens at the target, renders it and returns the region of interest in analysis pixels
        /// (origin bottom-left). Returns false when the object is not in front of the camera.
        /// </summary>
        public bool RenderTarget(HapticLensTarget target, RoiSource roiSource, out RectInt roi) =>
            RenderTarget(target, roiSource, out roi, mode, handRegionRadius);

        /// <summary>Same, with the framing given by the caller (used by the GatedHybrid hand camera).</summary>
        public bool RenderTarget(HapticLensTarget target, RoiSource roiSource, out RectInt roi, LensMode framing, float handRadius)
        {
            roi = default;
            FramingJumped = false;
            if (_cam == null || _rt == null || target == null) return false;

            Camera view = viewCamera != null ? viewCamera : Camera.main;
            Vector3 eye = view != null ? view.transform.position : transform.position;
            Quaternion headRot = view != null ? view.transform.rotation : transform.rotation;
            Vector3 up = headRot * Vector3.up;

            Vector3 objCenter = target.ObjectCenterWorld;
            float objRadius = Mathf.Max(0.01f, target.ObjectRadiusWorld);
            Vector3 toObj = objCenter - eye;
            float dist = toObj.magnitude;
            if (dist < 1e-4f) return false;

            for (int i = 0; i < _viewVisible.Length; i++) _viewVisible[i] = false;
            if (framing == LensMode.MultiView && _rts.Length >= MultiViewCount)
                return RenderMultiView(target, roiSource, out roi, view, objCenter, objRadius);
            if (framing == LensMode.MultiView) framing = LensMode.ObjectCentered; // not configured for 3 views

            if (framing == LensMode.HandCentered)
            {
                // Camera at the eye, aimed at the hand (grip point), framing a fixed radius around it.
                Vector3 hand = target.gripPoint != null ? target.gripPoint.position : objCenter;
                float rad = Mathf.Max(0.01f, handRadius);
                Vector3 toHand = hand - eye;
                float hd = toHand.magnitude;
                if (hd < 1e-4f) return false;
                float camDist = Mathf.Max(hd, rad * 1.2f);
                Vector3 dir = toHand / hd;
                _cam.transform.SetPositionAndRotation(hand - dir * camDist, Quaternion.LookRotation(dir, up));
                CurrentFov = Mathf.Clamp(2f * Mathf.Atan(rad / camDist) * Mathf.Rad2Deg, 1f, 150f);
                float reach = Vector3.Distance(hand, objCenter) + objRadius; // whole object within the depth range
                _cam.nearClipPlane = Mathf.Max(0.005f, camDist - reach * 1.2f);
                _cam.farClipPlane = isolateTarget ? camDist + reach * 1.2f : Mathf.Max(50f, camDist * 4f);
            }
            else if (framing == LensMode.ObjectCentered)
            {
                // Keep the camera outside the bounding sphere.
                float camDist = Mathf.Max(dist, objRadius * 1.2f);
                Vector3 dir = toObj / dist;
                Vector3 camPos = objCenter - dir * camDist;
                _cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(dir, up));
                float half = Mathf.Atan(objRadius * target.lensPadding / camDist) * Mathf.Rad2Deg;
                CurrentFov = Mathf.Clamp(2f * half, 1f, 150f);
                _cam.nearClipPlane = Mathf.Max(0.005f, camDist - objRadius * 1.5f);
                _cam.farClipPlane = isolateTarget ? camDist + objRadius * 2f : Mathf.Max(50f, camDist * 4f);
            }
            else if (framing == LensMode.WorldFixed)
            {
                Vector3 pos;
                Quaternion rot;
                float fov;
                if (worldAnchor != null)
                {
                    pos = worldAnchor.position;
                    rot = worldAnchor.rotation;
                    fov = worldFov > 0f ? worldFov : 60f;
                }
                else
                {
                    if (_frozenFor != target)
                    {
                        _frozenFor = target;
                        _frozen = false;
                        _freezeAt = Time.unscaledTime + worldFreezeDelaySec;
                    }
                    if (!_frozen)
                    {
                        _frozenPos = eye;
                        _frozenRot = Quaternion.LookRotation(toObj / dist, up);
                        _frozenFov = worldFov > 0f ? worldFov
                            : Mathf.Clamp(2f * Mathf.Atan(objRadius * worldPadding / dist) * Mathf.Rad2Deg, 1f, 150f);
                        if (Time.unscaledTime >= _freezeAt)
                        {
                            _frozen = true;
                            FramingJumped = true;
                        }
                    }
                    pos = _frozenPos;
                    rot = _frozenRot;
                    fov = _frozenFov;
                }
                _cam.transform.SetPositionAndRotation(pos, rot);
                CurrentFov = fov;
                _cam.nearClipPlane = 0.02f;
                _cam.farClipPlane = 100f;
            }
            else
            {
                _cam.transform.SetPositionAndRotation(eye, headRot);
                CurrentFov = headViewFov;
                _cam.nearClipPlane = 0.02f;
                _cam.farClipPlane = 100f;
            }
            _cam.fieldOfView = CurrentFov;
            _cam.aspect = 1f;
            _cam.backgroundColor = background;
            _cam.cullingMask = CullingMask(view);

            if (!ComputeRoi(target, roiSource, objCenter, objRadius, out roi)) return false;
            _viewRois[0] = roi;
            _viewGrip[0] = GripInView(target, objCenter);
            _viewVisible[0] = true;
            _viewPos[0] = _cam.transform.position;
            _viewRot[0] = _cam.transform.rotation;

            RenderViews(target, 1);
            return true;
        }

        int CullingMask(Camera view) =>
            isolateTarget ? (1 << isolationLayer) : ((view != null ? view.cullingMask : ~0) & ~neverRender.value);

        /// <summary>
        /// MultiView: three cameras on orthogonal axes around the object centre (X from the side, Y from above, Z from
        /// the front of the basis), all with the same distance and field of view. Returns false when no view sees the
        /// region of interest; <paramref name="roi"/> is the first visible view's region.
        /// </summary>
        bool RenderMultiView(HapticLensTarget target, RoiSource roiSource, out RectInt roi, Camera view, Vector3 objCenter, float objRadius)
        {
            roi = default;
            Quaternion basis = multiViewAxes == MultiViewAxes.ObjectLocal ? target.transform.rotation : Quaternion.identity;
            Vector3 ax = basis * Vector3.right, ay = basis * Vector3.up, az = basis * Vector3.forward;
            // Look direction and image-up of each view.
            Vector3[] look = { ax, -ay, az };
            Vector3[] up = { ay, az, ay };

            float camDist = objRadius * Mathf.Max(1.3f, multiViewDistance);
            CurrentFov = Mathf.Clamp(2f * Mathf.Atan(objRadius * target.lensPadding / camDist) * Mathf.Rad2Deg, 1f, 150f);
            _cam.fieldOfView = CurrentFov;
            _cam.aspect = 1f;
            _cam.backgroundColor = background;
            _cam.cullingMask = CullingMask(view);
            _cam.nearClipPlane = Mathf.Max(0.005f, camDist - objRadius * 1.5f);
            _cam.farClipPlane = isolateTarget ? camDist + objRadius * 2f : Mathf.Max(50f, camDist * 4f);

            bool any = false;
            for (int i = 0; i < MultiViewCount; i++)
            {
                _viewPos[i] = objCenter - look[i] * camDist;
                _viewRot[i] = Quaternion.LookRotation(look[i], up[i]);
                _cam.transform.SetPositionAndRotation(_viewPos[i], _viewRot[i]);
                _viewVisible[i] = ComputeRoi(target, roiSource, objCenter, objRadius, out _viewRois[i]);
                _viewGrip[i] = GripInView(target, objCenter);
                if (_viewVisible[i] && !any) { roi = _viewRois[i]; any = true; }
            }
            if (any) RenderViews(target, MultiViewCount);
            return any;
        }

        /// <summary>The grip point (object centre when none is set) in the current camera pose, normalised to [-1, 1].</summary>
        Vector2 GripInView(HapticLensTarget target, Vector3 objCenter)
        {
            Vector3 grip = target.gripPoint != null ? target.gripPoint.position : objCenter;
            Vector3 vp = _cam.WorldToViewportPoint(grip);
            if (vp.z <= 1e-4f) return Vector2.zero;
            return new Vector2(vp.x * 2f - 1f, vp.y * 2f - 1f);
        }

        /// <summary>Region of interest (HapticLens extract_point / extract_radius) for the current camera pose.</summary>
        bool ComputeRoi(HapticLensTarget target, RoiSource roiSource, Vector3 objCenter, float objRadius, out RectInt roi)
        {
            roi = default;
            Vector3 focus;
            float focusRadius;
            if (roiSource == RoiSource.AffordanceRegion && target.focusRegion != null)
            {
                focus = target.FocusCenterWorld;
                focusRadius = target.FocusRadiusWorld;
            }
            else
            {
                focus = objCenter;
                focusRadius = objRadius;
            }

            Vector3 vp = _cam.WorldToViewportPoint(focus);
            if (vp.z <= _cam.nearClipPlane * 0.5f) return false;

            int n = _rt.width;
            float tanHalf = Mathf.Tan(CurrentFov * 0.5f * Mathf.Deg2Rad);
            float rPx = focusRadius / (vp.z * tanHalf) * (n * 0.5f);
            int r = Mathf.Clamp(Mathf.RoundToInt(rPx), 1, n / 2);
            int cx = Mathf.RoundToInt(vp.x * n);
            int cy = Mathf.RoundToInt(vp.y * n);
            if (cx < -r || cx > n + r || cy < -r || cy > n + r) return false; // fully outside the image
            // get_average_in_radius: centre clipped to [r, size - r], box [c - r, c + r)
            cx = Mathf.Clamp(cx, r, n - r);
            cy = Mathf.Clamp(cy, r, n - r);
            roi = new RectInt(cx - r, cy - r, 2 * r, 2 * r);
            return true;
        }

        /// <summary>Renders views 0..count-1 that are visible, each from its stored pose into its own texture.</summary>
        void RenderViews(HapticLensTarget target, int count)
        {
            if (isolateTarget) MoveToIsolationLayer(target);
            try
            {
                for (int i = 0; i < count && i < _rts.Length; i++)
                {
                    if (!_viewVisible[i]) continue;
                    _cam.transform.SetPositionAndRotation(_viewPos[i], _viewRot[i]);
                    _cam.targetTexture = _rts[i];
                    RenderCamera(_rts[i]);
                }
            }
            finally
            {
                if (isolateTarget) RestoreLayers();
                _cam.targetTexture = _rt;
            }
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

        void MoveToIsolationLayer(HapticLensTarget target)
        {
            _layerCache.Clear();
            foreach (var r in target.Renderers)
            {
                if (r == null) continue;
                var go = r.gameObject;
                _layerCache.Add((go, go.layer));
                go.layer = isolationLayer;
            }
        }

        void RestoreLayers()
        {
            // Reverse order: a GameObject with two renderers is cached twice, the first entry holds the original layer.
            for (int i = _layerCache.Count - 1; i >= 0; i--)
            {
                var (go, layer) = _layerCache[i];
                if (go != null) go.layer = layer;
            }
            _layerCache.Clear();
        }

        void OnDestroy()
        {
            ReleaseTextures();
            if (_cam != null) DestroySafe(_cam.gameObject);
        }

        static void DestroySafe(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
