using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>How the object's form invites the hand to hold it.</summary>
    public enum GraspType
    {
        PowerGrip,        // whole hand around a handle (hammer, drill grip)
        CylindricalGrip,  // fingers around a cylinder (bottle, spray can)
        PrecisionGrip,    // fingertips (phone, toothbrush)
        SphericalGrip,    // palm around a ball (stress toy)
        HookGrip,         // fingers hooked under a handle (hand mixer)
        PinchGrip,        // thumb and index (small items)
    }

    /// <summary>What the object invites the user to do once it is held.</summary>
    public enum ActivationType
    {
        None,       // no action (control condition)
        Trigger,    // press a trigger or button (drill, toothbrush, spray)
        Shake,      // shake it (rattle, bottle)
        Strike,     // hit something with it (hammer)
        Crank,      // turn a crank (grinder)
        Autonomous, // moves on its own (heartbeat toy, playing video)
    }

    /// <summary>
    /// Marks an object that HapticLens can track while it is held, and describes its affordance:
    /// where it is gripped, how it is activated and which region carries the motion that should be felt.
    /// </summary>
    [DisallowMultipleComponent]
    public class HapticLensTarget : MonoBehaviour
    {
        [Header("Affordance")]
        public string displayName = "Object";
        public GraspType grasp = GraspType.PowerGrip;
        public ActivationType activation = ActivationType.None;
        [TextArea(2, 4)] public string affordanceNote;
        [Tooltip("Afford2Hap affordance (taxonomy name, e.g. Turn on, Press, Shake, Hit, Rotate) of the object's " +
                 "action, looked up by the affordance gate while the action happens. Empty = from the activation " +
                 "type: Trigger -> Turn on, Shake -> Shake, Strike -> Hit, Crank -> Rotate, Autonomous -> Press.")]
        public string actionAffordance = "";
        [Tooltip("The action is one event per trigger pull (a shot), not a state that lasts while the trigger is " +
                 "held: it is labelled for the synth's tail window after each pull.")]
        public bool oneShotAction = false;
        [Tooltip("Afford2Hap affordance while the object is held and nothing else happens. Empty = the synth's " +
                 "default (Hold). E.g. Aim for a pistol.")]
        public string idleAffordance = "";
        [Tooltip("What the object is made of: sets the material-aware carrier frequency (with the object's size and mass).")]
        public HapticMaterial material = HapticMaterial.Unknown;

        [Tooltip("Where the hand holds the object. +Z = controller forward, +Y = controller up. " +
                 "Used as the attach transform of the grab interactable.")]
        public Transform gripPoint;

        [Header("HapticLens region of interest")]
        [Tooltip("Centre of the functional region (e.g. drill chuck). Empty = whole object.")]
        public Transform focusRegion;
        [Tooltip("Radius of the functional region in metres.")]
        [Min(0.005f)] public float focusRadius = 0.05f;
        [Tooltip("Extra margin around the object for the object-centred lens.")]
        [Min(1f)] public float lensPadding = 1.2f;

        [Header("Runtime state (read only)")]
        [SerializeField, Range(0f, 1f)] float _activation;
        [SerializeField] HapticHand _heldBy;

        /// <summary>Afford2Hap affordance of the object's action (see <see cref="actionAffordance"/>), null for none.</summary>
        public string ActionAffordance
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(actionAffordance)) return actionAffordance.Trim();
                switch (activation)
                {
                    case ActivationType.Trigger: return "Turn on";
                    case ActivationType.Shake: return "Shake";
                    case ActivationType.Strike: return "Hit";
                    case ActivationType.Crank: return "Rotate";
                    case ActivationType.Autonomous: return "Press";
                    default: return null;
                }
            }
        }

        /// <summary>Affordance while held with nothing else happening, or null for the synth's default.</summary>
        public string IdleAffordance => string.IsNullOrWhiteSpace(idleAffordance) ? null : idleAffordance.Trim();

        public float Activation => _activation;
        public HapticHand HeldBy => _heldBy;
        public bool IsHeld => _heldBy != HapticHand.None;

        public event Action<HapticLensTarget, HapticHand> Grabbed;
        public event Action<HapticLensTarget, HapticHand> Released;
        public event Action<float> ActivationChanged;

        Renderer[] _renderers = Array.Empty<Renderer>();
        Vector3 _localCenter;
        float _localRadius = 0.1f;

        public IReadOnlyList<Renderer> Renderers => _renderers;

        void Awake()
        {
            RefreshBounds();
        }

        /// <summary>Recomputes the object's bounding sphere in local space (call after changing geometry).</summary>
        public void RefreshBounds()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            Bounds world = default;
            bool any = false;
            foreach (var r in _renderers)
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!any) { world = r.bounds; any = true; }
                else world.Encapsulate(r.bounds);
            }
            if (!any) world = new Bounds(transform.position, Vector3.one * 0.1f);
            _localCenter = transform.InverseTransformPoint(world.center);
            float scale = Mathf.Max(1e-4f, MaxAbs(transform.lossyScale));
            _localRadius = world.extents.magnitude / scale;
        }

        public Vector3 ObjectCenterWorld => transform.TransformPoint(_localCenter);
        Rigidbody _body;
        /// <summary>Mass of the object's rigidbody (0.3 kg if it has none).</summary>
        public float Mass
        {
            get
            {
                if (_body == null) _body = GetComponent<Rigidbody>();
                return _body != null ? _body.mass : 0.3f;
            }
        }

        /// <summary>Size of the functional part (focus region diameter, capped at the object size; the whole object if none), m.</summary>
        public float FunctionalPartSizeWorld => focusRegion != null
            ? Mathf.Min(2f * focusRadius, 2f * ObjectRadiusWorld) : 2f * ObjectRadiusWorld;

        public float ObjectRadiusWorld => _localRadius * MaxAbs(transform.lossyScale);

        public Vector3 FocusCenterWorld => focusRegion != null ? focusRegion.position : ObjectCenterWorld;
        public float FocusRadiusWorld => focusRegion != null ? focusRadius : ObjectRadiusWorld;

        /// <summary>Called by the input bridge (XR, desktop simulator, or your own code).</summary>
        public void SetActivation(float value)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, _activation)) return;
            _activation = value;
            ActivationChanged?.Invoke(value);
        }

        /// <summary>Report that a hand grabbed this object. Forwards to the active HeldObjectTracker.</summary>
        public void NotifyGrabbed(HapticHand hand)
        {
            _heldBy = hand;
            Grabbed?.Invoke(this, hand);
            HeldObjectTracker.NotifyGrab(this, hand);
        }

        public void NotifyReleased(HapticHand hand)
        {
            if (_heldBy == hand || hand == HapticHand.None) _heldBy = HapticHand.None;
            SetActivation(0f);
            Released?.Invoke(this, hand);
            HeldObjectTracker.NotifyRelease(this, hand);
        }

        static float MaxAbs(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.1f, 0.8f);
            Gizmos.DrawWireSphere(FocusCenterWorld, FocusRadiusWorld);
            if (gripPoint != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(gripPoint.position, gripPoint.position + gripPoint.forward * 0.08f);
                Gizmos.color = Color.green;
                Gizmos.DrawLine(gripPoint.position, gripPoint.position + gripPoint.up * 0.05f);
            }
        }
    }
}
