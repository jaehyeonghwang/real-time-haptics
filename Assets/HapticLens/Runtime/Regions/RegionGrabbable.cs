using UnityEngine;
#if HAPTICLENS_XRI3
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
#endif

namespace HapticLens
{
    /// <summary>What each hand holds right now (the Hand region of that hand). Set by <see cref="RegionGrabbable"/>.</summary>
    public static class RegionGrabRegistry
    {
        static Transform s_left, s_right;
        /// <summary>Increments whenever a hand takes or drops something.</summary>
        public static int Version { get; private set; }

        public static Transform Held(HapticHand hand) => hand == HapticHand.Left ? s_left : hand == HapticHand.Right ? s_right : null;

        public static void Set(HapticHand hand, Transform t)
        {
            if (hand == HapticHand.Left) { if (s_left == t) return; s_left = t; }
            else if (hand == HapticHand.Right) { if (s_right == t) return; s_right = t; }
            else return;
            Version++;
        }

        /// <summary>Drops t from the hand (only if the hand holds t).</summary>
        public static void Clear(HapticHand hand, Transform t)
        {
            if (Held(hand) == t && t != null) Set(hand, null);
        }

        public static void ClearAll(Transform t)
        {
            Clear(HapticHand.Left, t);
            Clear(HapticHand.Right, t);
        }
    }

    /// <summary>
    /// A thing either hand picks up with the grip button (XR Interaction Toolkit) and, if it is a tool, runs with the
    /// trigger. While held it is that hand's Hand region (<see cref="RegionGrabRegistry"/>); the trigger drives its
    /// <see cref="RegionActivation"/> (the motor of a drill, the trigger of a gun), which runs its own motions and the
    /// effects where it touches (<see cref="RegionContactEffect"/>). Let go, it falls and lies where it lands; if it
    /// falls out of the scene it comes back to where it started. <see cref="fixedInPlace"/> things (a steering wheel)
    /// are held without moving.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    public class RegionGrabbable : MonoBehaviour
    {
        [Tooltip("Held without moving (steering wheel): grip = hold, the object stays where it is.")]
        public bool fixedInPlace;
        [Tooltip("The trigger runs its motions (a tool); off = they keep their own timing (a wheel buzzing on the road).")]
        public bool triggerRuns = true;
        [Tooltip("Back to the start pose when it ends up this far below it, metres.")]
        public float respawnDrop = 2f;

        public RegionActivation Activation { get; private set; }
        public bool IsHeld => _heldLeft || _heldRight;
        /// <summary>The trigger of the holding hand(s), 0..1, without ramp, as pulled.</summary>
        public float RawTrigger => Mathf.Max(_heldLeft ? _triggerLeft : 0f, _heldRight ? _triggerRight : 0f);
        /// <summary>The trigger that runs the tool: 0 during a rest block of the scene's <see cref="RegionWorkCue"/>
        /// (the tool stops by itself; the participant just keeps working).</summary>
        public float Trigger => RegionWorkCue.Phase == 0 ? 0f : RawTrigger;

        Vector3 _startPos;
        Quaternion _startRot;
        Rigidbody _rb;
        float _triggerLeft, _triggerRight;
        bool _heldLeft, _heldRight;
#if HAPTICLENS_XRI3
        XRBaseInteractable _interactable;
        XRBaseInputInteractor _inLeft, _inRight;
#endif

        void Awake()
        {
            _startPos = transform.position;
            _startRot = transform.rotation;
            _rb = GetComponent<Rigidbody>();
            Activation = GetComponent<RegionActivation>();
            if (Activation == null) Activation = gameObject.AddComponent<RegionActivation>();
            Activation.controlled = triggerRuns;
#if HAPTICLENS_XRI3
            _interactable = GetComponent<XRBaseInteractable>();
#endif
        }

        void OnEnable()
        {
#if HAPTICLENS_XRI3
            if (_interactable != null)
            {
                _interactable.selectEntered.AddListener(OnSelectEntered);
                _interactable.selectExited.AddListener(OnSelectExited);
                _interactable.activated.AddListener(OnActivated);
                _interactable.deactivated.AddListener(OnDeactivated);
            }
#endif
        }

        void OnDisable()
        {
#if HAPTICLENS_XRI3
            if (_interactable != null)
            {
                _interactable.selectEntered.RemoveListener(OnSelectEntered);
                _interactable.selectExited.RemoveListener(OnSelectExited);
                _interactable.activated.RemoveListener(OnActivated);
                _interactable.deactivated.RemoveListener(OnDeactivated);
            }
#endif
            _heldLeft = _heldRight = false;
            RegionGrabRegistry.ClearAll(transform);
        }

        void Update()
        {
            Activation.controlled = triggerRuns;
#if HAPTICLENS_XRI3
            // Analog trigger of the holding controller(s)
            if (_inLeft != null && _inLeft.activateInput != null) _triggerLeft = _inLeft.activateInput.ReadValue();
            if (_inRight != null && _inRight.activateInput != null) _triggerRight = _inRight.activateInput.ReadValue();
#endif
            Activation.target = Trigger;
            if (!IsHeld && !fixedInPlace && transform.position.y < _startPos.y - respawnDrop) Respawn();
        }

        public void Respawn()
        {
            if (_rb != null && !_rb.isKinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            transform.SetPositionAndRotation(_startPos, _startRot);
            if (_rb != null) { _rb.position = _startPos; _rb.rotation = _startRot; }
        }

#if HAPTICLENS_XRI3
        static HapticHand ToHand(IXRInteractor interactor)
        {
            if (interactor == null) return HapticHand.None;
            switch (interactor.handedness)
            {
                case InteractorHandedness.Left: return HapticHand.Left;
                case InteractorHandedness.Right: return HapticHand.Right;
            }
            for (var t = interactor.transform; t != null; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("left")) return HapticHand.Left;
                if (n.Contains("right")) return HapticHand.Right;
            }
            return HapticHand.None;
        }

        void OnSelectEntered(SelectEnterEventArgs args)
        {
            var h = ToHand(args.interactorObject);
            var input = args.interactorObject as XRBaseInputInteractor;
            if (h == HapticHand.Left) { _heldLeft = true; _inLeft = input; }
            else if (h == HapticHand.Right) { _heldRight = true; _inRight = input; }
            else return;
            RegionGrabRegistry.Set(h, transform);
        }

        void OnSelectExited(SelectExitEventArgs args)
        {
            var h = ToHand(args.interactorObject);
            if (h == HapticHand.Left) { _heldLeft = false; _inLeft = null; _triggerLeft = 0f; }
            else if (h == HapticHand.Right) { _heldRight = false; _inRight = null; _triggerRight = 0f; }
            RegionGrabRegistry.Clear(h, transform);
        }

        void OnActivated(ActivateEventArgs args)
        {
            if (args.interactorObject is XRBaseInputInteractor i && i.activateInput != null) return; // read analog in Update
            var h = ToHand(args.interactorObject);
            if (h == HapticHand.Left) _triggerLeft = 1f; else if (h == HapticHand.Right) _triggerRight = 1f;
        }

        void OnDeactivated(DeactivateEventArgs args)
        {
            if (args.interactorObject is XRBaseInputInteractor i && i.activateInput != null) return;
            var h = ToHand(args.interactorObject);
            if (h == HapticHand.Left) _triggerLeft = 0f; else if (h == HapticHand.Right) _triggerRight = 0f;
        }
#endif
    }
}
