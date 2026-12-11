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
    /// grab with A on the right controller instead of the grip (by default as a toggle: press A once to grab, press
    /// it again to drop), the left hand keeps the grip because X switches the HapticLens gate, and move with the
    /// right thumbstick (the left one then teleports and snap-turns). All can be switched back in the Inspector,
    /// also in play mode.
    /// </summary>
    public class XRInputLayout : MonoBehaviour
    {
        public enum GrabButton
        {
            /// <summary>Side grip button (XRI default).</summary>
            Grip,
            /// <summary>A on the right controller (X on the left unless <see cref="leftGrabOnGrip"/>).</summary>
            PrimaryButton,
        }

        public GrabButton grabButton = GrabButton.PrimaryButton;
        [Tooltip("Primary button grabs as a toggle: press once to grab, press again to drop. Off = hold the button.")]
        public bool toggleGrab = true;
        [Tooltip("The left hand keeps grabbing with the grip: its X button cycles the HapticLens camera " +
                 "(PipelinePresetSwitcher). Off = X grabs too (then turn the switcher's X toggle off).")]
        public bool leftGrabOnGrip = true;
        [Tooltip("Right thumbstick = continuous move. The left thumbstick then teleports (push forward) and snap-turns. " +
                 "Off = XRI default (left moves, right teleports / turns).")]
        public bool rightStickMoves = true;

        readonly Dictionary<XRBaseInputInteractor, XRInputButtonReader> _originalSelect = new Dictionary<XRBaseInputInteractor, XRInputButtonReader>();
        readonly Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType> _originalTrigger =
            new Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType>();
        readonly List<JumpProvider> _disabledJumps = new List<JumpProvider>();
        float _next;
        int _appliedGrab = -1;
        int _appliedMove = -1;

        int GrabState => (int)grabButton | (toggleGrab ? 2 : 0) | (leftGrabOnGrip ? 4 : 0);

        void Update()
        {
            bool changed = _appliedGrab != GrabState || _appliedMove != (rightStickMoves ? 1 : 0);
            if (!changed && Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f; // controllers can appear late; re-apply now and then
            ApplyGrab();
            ApplyMove();
            if (changed)
                Debug.Log($"[HapticLens] Controller layout: grab = " +
                          (grabButton == GrabButton.PrimaryButton
                              ? $"{(leftGrabOnGrip ? "A (right), grip (left)" : "A / X")}{(toggleGrab ? " as toggle" : "")}"
                              : "grip") +
                          $", move = {(rightStickMoves ? "right stick" : "left stick")}");
            _appliedGrab = GrabState;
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
            _appliedGrab = -1;
            _appliedMove = -1;
        }

        static string HandPath(InteractorHandedness h) => h == InteractorHandedness.Left ? "{LeftHand}" : "{RightHand}";

        void ApplyGrab()
        {
            foreach (var it in FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include))
            {
                if (it.handedness != InteractorHandedness.Left && it.handedness != InteractorHandedness.Right) continue;
                bool left = it.handedness == InteractorHandedness.Left;
                bool wantPrimary = grabButton == GrabButton.PrimaryButton && !(left && leftGrabOnGrip);
                bool remapped = _originalSelect.ContainsKey(it);
                if (wantPrimary && !remapped)
                {
                    _originalSelect[it] = it.selectInput;
                    _originalTrigger[it] = it.selectActionTrigger;
                    string path = $"<XRController>{HandPath(it.handedness)}/primaryButton";
                    var reader = new XRInputButtonReader("Select (primary button)", "Select Value (primary button)", false,
                        XRInputButtonReader.InputSourceMode.InputAction)
                    {
                        inputActionPerformed = new InputAction("Select", InputActionType.Button, path),
                        inputActionValue = new InputAction("Select Value", InputActionType.Value, path, expectedControlType: "Axis"),
                    };
                    it.selectInput = reader; // enables the embedded actions while playing
                }
                else if (!wantPrimary && remapped)
                {
                    it.selectInput = _originalSelect[it];
                    it.selectActionTrigger = _originalTrigger[it];
                    _originalSelect.Remove(it);
                    _originalTrigger.Remove(it);
                }
                if (wantPrimary)
                {
                    // Toggle: the first press grabs, the next press drops.
                    var trigger = toggleGrab ? XRBaseInputInteractor.InputTriggerType.Toggle : _originalTrigger[it];
                    if (it.selectActionTrigger != trigger) it.selectActionTrigger = trigger;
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
