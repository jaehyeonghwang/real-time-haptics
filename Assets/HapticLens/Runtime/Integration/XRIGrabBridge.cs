#if HAPTICLENS_XRI3
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Attachment;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace HapticLens
{
    /// <summary>
    /// Connects an XR Interaction Toolkit grab interactable to HapticLens: grab / release events go to the
    /// tracker, and the trigger of the holding controller drives the object's activation (analog when the
    /// interactor exposes an activate input, otherwise on/off from activate events).
    /// </summary>
    [RequireComponent(typeof(HapticLensTarget))]
    [RequireComponent(typeof(XRGrabInteractable))]
    public class XRIGrabBridge : MonoBehaviour
    {
        [Tooltip("Read the analog trigger value of the holding controller every frame.")]
        public bool analogTrigger = true;

        [Tooltip("A ray (far) grab pulls the object into the hand at its grip point instead of holding it at the end of the ray.")]
        public bool pullToHand = true;

        HapticLensTarget _target;
        XRGrabInteractable _grab;
        IXRSelectInteractor _holder;

        void Awake()
        {
            _target = GetComponent<HapticLensTarget>();
            _grab = GetComponent<XRGrabInteractable>();
            if (_target.gripPoint != null && _grab.attachTransform == null)
                _grab.attachTransform = _target.gripPoint;
            if (pullToHand)
            {
                _grab.farAttachMode = InteractableFarAttachMode.Near;
                _grab.useDynamicAttach = false; // hold it at the grip point, not where the ray hit it
            }
        }

        void OnEnable()
        {
            _grab.selectEntered.AddListener(OnSelectEntered);
            _grab.selectExited.AddListener(OnSelectExited);
            _grab.activated.AddListener(OnActivated);
            _grab.deactivated.AddListener(OnDeactivated);
        }

        void OnDisable()
        {
            _grab.selectEntered.RemoveListener(OnSelectEntered);
            _grab.selectExited.RemoveListener(OnSelectExited);
            _grab.activated.RemoveListener(OnActivated);
            _grab.deactivated.RemoveListener(OnDeactivated);
        }

        static HapticHand ToHand(IXRInteractor interactor)
        {
            if (interactor == null) return HapticHand.None;
            switch (interactor.handedness)
            {
                case InteractorHandedness.Left: return HapticHand.Left;
                case InteractorHandedness.Right: return HapticHand.Right;
            }
            // Fallback on the GameObject hierarchy name.
            var t = interactor.transform;
            while (t != null)
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("left")) return HapticHand.Left;
                if (n.Contains("right")) return HapticHand.Right;
                t = t.parent;
            }
            return HapticHand.None;
        }

        void OnSelectEntered(SelectEnterEventArgs args)
        {
            _holder = args.interactorObject;
            _target.NotifyGrabbed(ToHand(args.interactorObject));
        }

        void OnSelectExited(SelectExitEventArgs args)
        {
            if (_holder == args.interactorObject) _holder = null;
            _target.NotifyReleased(ToHand(args.interactorObject));
        }

        void OnActivated(ActivateEventArgs args)
        {
            if (!analogTrigger || !(args.interactorObject is XRBaseInputInteractor)) _target.SetActivation(1f);
        }

        void OnDeactivated(DeactivateEventArgs args)
        {
            if (!analogTrigger || !(args.interactorObject is XRBaseInputInteractor)) _target.SetActivation(0f);
        }

        void Update()
        {
            if (!analogTrigger || _holder == null) return;
            if (_holder is XRBaseInputInteractor input && input.activateInput != null)
                _target.SetActivation(input.activateInput.ReadValue());
        }
    }
}
#endif
