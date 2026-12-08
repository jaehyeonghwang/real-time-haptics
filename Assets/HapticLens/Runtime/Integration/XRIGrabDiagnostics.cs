#if HAPTICLENS_XRI3
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HapticLens
{
    /// <summary>
    /// Logs why XR grabbing does or does not happen: per interactor its state, select (grip) / activate (trigger)
    /// input, what it hovers and holds, and the distance to the nearest grabbable object. Created automatically in
    /// play mode while an XR device is active; logs every <see cref="interval"/> s for <see cref="duration"/> s and on
    /// every grip press. Turn off with <see cref="Enabled"/> = false.
    /// </summary>
    public class XRIGrabDiagnostics : MonoBehaviour
    {
        public static bool Enabled = false; // set true (e.g. from a script with [RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]) to log grab diagnostics
        public float interval = 3f;
        public float duration = 90f;

        readonly List<XRBaseInputInteractor> _interactors = new List<XRBaseInputInteractor>();
        readonly Dictionary<XRBaseInputInteractor, bool> _pressed = new Dictionary<XRBaseInputInteractor, bool>();
        XRGrabInteractable[] _grabs;
        float _next, _t0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (!Enabled) return;
            var go = new GameObject("[HapticLens XRI Diagnostics]");
            go.AddComponent<XRIGrabDiagnostics>();
        }

        void Start()
        {
            _t0 = Time.realtimeSinceStartup;
            _grabs = FindObjectsByType<XRGrabInteractable>(FindObjectsInactive.Include);
            var managers = FindObjectsByType<XRInteractionManager>(FindObjectsInactive.Include);
            Debug.Log($"[HapticLens XRI] XR device active: {XRSettings.isDeviceActive} ({XRSettings.loadedDeviceName}), " +
                      $"interaction managers: {managers.Length}, grab interactables: {_grabs.Length}");
        }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _t0 > duration) { enabled = false; return; }

            _interactors.Clear();
            _interactors.AddRange(FindObjectsByType<XRBaseInputInteractor>(FindObjectsInactive.Include));

            bool pressEdge = false;
            foreach (var it in _interactors)
            {
                bool down = it.selectInput != null && it.selectInput.ReadIsPerformed();
                _pressed.TryGetValue(it, out bool was);
                if (down && !was) pressEdge = true;
                _pressed[it] = down;
            }

            if (!pressEdge && now < _next) return;
            _next = now + interval;
            Debug.Log(Report(pressEdge ? "grip pressed" : "periodic"));
        }

        string Report(string reason)
        {
            var sb = new StringBuilder();
            sb.Append($"[HapticLens XRI] ({reason}) XR active {XRSettings.isDeviceActive}, interactors {_interactors.Count}");
            foreach (var it in _interactors)
            {
                float sel = it.selectInput != null ? it.selectInput.ReadValue() : -1f;
                float act = it.activateInput != null ? it.activateInput.ReadValue() : -1f;
                string hovered = it.interactablesHovered.Count > 0 ? it.interactablesHovered[0].transform.name : "-";
                string held = it.interactablesSelected.Count > 0 ? it.interactablesSelected[0].transform.name : "-";
                float nearest = float.PositiveInfinity;
                string nearestName = "-";
                if (_grabs != null)
                    foreach (var g in _grabs)
                    {
                        if (g == null) continue;
                        float d = Vector3.Distance(it.transform.position, g.transform.position);
                        if (d < nearest) { nearest = d; nearestName = g.name; }
                    }
                sb.Append($"\n  {Path(it.transform)} [{it.GetType().Name}] active {it.isActiveAndEnabled}, " +
                          $"manager {(it.interactionManager != null ? "ok" : "none")}, layers {it.interactionLayers.value}, " +
                          $"grip {sel:0.00}, trigger {act:0.00}, hover {hovered}, holding {held}, " +
                          $"pos {it.transform.position:F2}, nearest {nearestName} {nearest:0.00} m");
            }
            return sb.ToString();
        }

        static string Path(Transform t)
        {
            string p = t.name;
            for (var x = t.parent; x != null && x.parent != null; x = x.parent) p = x.name + "/" + p;
            return p;
        }
    }
}
#endif
