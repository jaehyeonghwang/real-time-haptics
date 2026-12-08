#if HAPTICLENS_XRI3
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;

namespace HapticLens
{
    /// <summary>
    /// Controller layout of the demo, applied to the XRI Starter Assets rig at run time (no asset is modified):
    /// grab with A (right) / X (left) instead of the grip, and move with the right thumbstick (the left one then
    /// teleports and snap-turns). Both can be switched back in the Inspector, also in play mode.
    /// </summary>
    public class XRInputLayout : MonoBehaviour
    {
        public enum GrabButton
        {
            /// <summary>Side grip button (XRI default).</summary>
            Grip,
            /// <summary>A on the right controller, X on the left.</summary>
            PrimaryButton,
        }

        public GrabButton grabButton = GrabButton.PrimaryButton;
        [Tooltip("Right thumbstick = continuous move. The left thumbstick then teleports (push forward) and snap-turns. " +
                 "Off = XRI default (left moves, right teleports / turns).")]
        public bool rightStickMoves = true;

        readonly Dictionary<XRBaseInputInteractor, XRInputButtonReader> _originalSelect = new Dictionary<XRBaseInputInteractor, XRInputButtonReader>();
        readonly List<JumpProvider> _disabledJumps = new List<JumpProvider>();
        float _next;
        GrabButton _appliedGrab = (GrabButton)(-1);
        int _appliedMove = -1;

        void Update()
        {
            bool changed = _appliedGrab != grabButton || _appliedMove != (rightStickMoves ? 1 : 0);
            if (!changed && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f; // controllers can appear late; re-apply now and then
            ApplyGrab();
            ApplyMove();
            if (changed)
                Debug.Log($"[HapticLens] Controller layout: grab = {(grabButton == GrabButton.PrimaryButton ? "A / X" : "grip")}, " +
                          $"move = {(rightStickMoves ? "right stick" : "left stick")}");
            _appliedGrab = grabButton;
            _appliedMove = rightStickMoves ? 1 : 0;
        }

        void OnDisable()
        {
            // Back to the rig's own layout (the Inspector values are kept for the next enable).
            var grab = grabButton;
            bool move = rightStickMoves;
            grabButton = GrabButton.Grip;
            rightStickMoves = false;
            ApplyGrab();
            ApplyMove();
            grabButton = grab;
            rightStickMoves = move;
            _appliedGrab = (GrabButton)(-1);
            _appliedMove = -1;
        }

        static string HandPath(InteractorHandedness h) => h == InteractorHandedness.Left ? "{LeftHand}" : "{RightHand}";

        void ApplyGrab()
        {
            foreach (var it in FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include))
            {
                if (it.handedness != InteractorHandedness.Left && it.handedness != InteractorHandedness.Right) continue;
                bool remapped = _originalSelect.ContainsKey(it);
                if (grabButton == GrabButton.PrimaryButton && !remapped)
                {
                    _originalSelect[it] = it.selectInput;
                    string path = $"<XRController>{HandPath(it.handedness)}/primaryButton";
                    var reader = new XRInputButtonReader("Select (primary button)", "Select Value (primary button)", false,
                        XRInputButtonReader.InputSourceMode.InputAction)
                    {
                        inputActionPerformed = new InputAction("Select", InputActionType.Button, path),
                        inputActionValue = new InputAction("Select Value", InputActionType.Value, path, expectedControlType: "Axis"),
                    };
                    it.selectInput = reader; // enables the embedded actions while playing
                }
                else if (grabButton == GrabButton.Grip && remapped)
                {
                    it.selectInput = _originalSelect[it];
                    _originalSelect.Remove(it);
                }
            }

            // A is also the starter rig's jump button.
            if (grabButton == GrabButton.PrimaryButton)
            {
                foreach (var j in FindObjectsByType<JumpProvider>(FindObjectsInactive.Include))
                    if (j.enabled) { j.enabled = false; _disabledJumps.Add(j); }
            }
            else
            {
                foreach (var j in _disabledJumps) if (j != null) j.enabled = true;
                _disabledJumps.Clear();
            }
        }

        void ApplyMove()
        {
            // ControllerInputActionManager lives in the Starter Assets sample assembly: reached by reflection so this
            // package does not depend on the sample.
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (mb == null || mb.GetType().Name != "ControllerInputActionManager") continue;
                var prop = mb.GetType().GetProperty("smoothMotionEnabled");
                if (prop == null || !prop.CanWrite) continue;
                bool? left = IsLeft(mb.transform);
                if (left == null) continue;
                bool want = left.Value ? !rightStickMoves : rightStickMoves;
                try
                {
                    if ((bool)prop.GetValue(mb) != want) prop.SetValue(mb, want);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[HapticLens] Could not set smoothMotionEnabled on {mb.name}: {e.Message}");
                }
            }
        }

        static bool? IsLeft(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("left")) return true;
                if (n.Contains("right")) return false;
            }
            return null;
        }
    }
}
#endif
