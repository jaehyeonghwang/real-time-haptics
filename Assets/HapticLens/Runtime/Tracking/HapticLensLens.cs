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
        public LensMode mode = LensMode.ObjectCentered;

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

        /// <summary>True for the frame where the WorldFixed camera was frozen (the image jumps: temporal history should restart).</summary>
        public bool FramingJumped { get; private set; }

        Camera _cam;
        RenderTexture _rt;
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

        public void Configure(int size)
        {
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

            if (_rt == null || _rt.width != size)
            {
                if (_rt != null) { _rt.Release(); DestroySafe(_rt); }
                _rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                {
                    name = "HapticLens Lens",
                    antiAliasing = 1,
                    filterMode = FilterMode.Point,
                };
                _rt.Create();
            }
            _cam.targetTexture = _rt;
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
            _cam.cullingMask = isolateTarget ? (1 << isolationLayer) : ((view != null ? view.cullingMask : ~0) & ~neverRender.value);

            // Region of interest.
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

            Render(target);
            return true;
        }

        void Render(HapticLensTarget target)
        {
            if (isolateTarget) MoveToIsolationLayer(target);
            try
            {
                bool submitted = false;
#if UNITY_2023_2_OR_NEWER
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var request = new RenderPipeline.StandardRequest { destination = _rt };
                    if (RenderPipeline.SupportsRenderRequest(_cam, request))
                    {
                        RenderPipeline.SubmitRenderRequest(_cam, request);
                        submitted = true;
                    }
                }
#endif
                if (!submitted) _cam.Render();
            }
            finally
            {
                if (isolateTarget) RestoreLayers();
            }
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
            if (_rt != null) { _rt.Release(); DestroySafe(_rt); }
            if (_cam != null) DestroySafe(_cam.gameObject);
        }

        static void DestroySafe(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
