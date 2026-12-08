#if HAPTICLENS_XRI3
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HapticLens
{
    /// <summary>
    /// Hides the controller models of the XR rig so the held object appears to sit in the bare hand. The rays and
    /// reticles stay (they belong to the interactors). An optional small marker shows where the hand is while it
    /// holds nothing, so objects can still be picked up by touch.
    /// </summary>
    public class XRControllerVisualHider : MonoBehaviour
    {
        public bool hideControllers = true;
        public bool showHandMarker = true;
        [Range(0.005f, 0.05f)] public float markerDiameter = 0.018f;
        public Color markerColor = new Color(0.85f, 0.9f, 1f);

        readonly List<Renderer> _hidden = new List<Renderer>();
        readonly Dictionary<XRBaseInputInteractor, Transform> _markers = new Dictionary<XRBaseInputInteractor, Transform>();
        Material _markerMat;
        float _nextScan;
        bool _applied;

        void OnDisable()
        {
            foreach (var r in _hidden)
                if (r != null) r.enabled = true;
            _hidden.Clear();
            foreach (var m in _markers.Values)
                if (m != null) Destroy(m.gameObject);
            _markers.Clear();
            if (_markerMat != null) Destroy(_markerMat);
            _applied = false;
        }

        static bool IsHand(XRBaseInputInteractor it) =>
            it.handedness == InteractorHandedness.Left || it.handedness == InteractorHandedness.Right;

        void Update()
        {
            if (hideControllers != _applied)
            {
                if (!hideControllers) OnDisable();
                _applied = hideControllers;
                _nextScan = 0f;
            }
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f; // controller models can appear late (device connect, modality switch)
                Scan();
            }
            UpdateMarkers();
        }

        void Scan()
        {
            var interactors = FindObjectsByType<XRBaseInputInteractor>(FindObjectsInactive.Include);
            if (hideControllers)
            {
                foreach (var it in interactors)
                {
                    if (!IsHand(it) || it.transform.parent == null) continue;
                    Transform controllerRoot = it.transform.parent;
                    foreach (var r in controllerRoot.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!r.enabled || r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
                        if (r.GetComponentInParent<XRBaseInteractor>(true) != null) continue; // ray, reticle, poke point
                        if (r.GetComponentInParent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>(true) != null) continue;
                        r.enabled = false;
                        _hidden.Add(r);
                    }
                }
            }
            if (showHandMarker)
            {
                foreach (var it in interactors)
                {
                    if (!(it is NearFarInteractor) || !IsHand(it) || _markers.ContainsKey(it)) continue;
                    _markers[it] = CreateMarker(it.name);
                }
            }
        }

        Transform CreateMarker(string owner)
        {
            if (_markerMat == null)
            {
                var s = Shader.Find("Unlit/Color") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
                if (s != null) _markerMat = new Material(s) { color = markerColor };
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = $"[Hand Marker] {owner}";
            go.layer = 5; // UI: never seen by the HapticLens lens
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            if (_markerMat != null) r.sharedMaterial = _markerMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        void UpdateMarkers()
        {
            foreach (var kv in _markers)
            {
                var it = kv.Key;
                var marker = kv.Value;
                if (marker == null) continue;
                bool show = showHandMarker && it != null && it.isActiveAndEnabled && !it.hasSelection;
                if (marker.gameObject.activeSelf != show) marker.gameObject.SetActive(show);
                if (!show) continue;
                var attach = it.attachTransform != null ? it.attachTransform : it.transform;
                marker.SetPositionAndRotation(attach.position, attach.rotation);
                marker.localScale = Vector3.one * markerDiameter;
            }
        }
    }
}
#endif
