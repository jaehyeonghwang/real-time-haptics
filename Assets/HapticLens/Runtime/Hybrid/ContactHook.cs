using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// ContactHook: collisions of a held object, from the engine, raised as Contact events with a strength mapped
    /// from the impulse. Dynamic bodies use OnCollisionEnter (Collision.impulse). A held object moved kinematically
    /// (XRI Instantaneous / Kinematic movement) gets no collision callbacks against static geometry, so its
    /// colliders are tested for new penetrations every frame instead, and the impulse is mass x approach speed.
    /// Scripted simulations (a bead in a rattle, a hammer strike) report through <see cref="Report"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(105)]
    [RequireComponent(typeof(HapticLensTarget))]
    public class ContactHook : MonoBehaviour
    {
        [Tooltip("Impulse (N*s) that gives full onset strength.")]
        [Min(1e-4f)] public float impulseForFull = 0.6f;
        [Tooltip("Impulses below this are ignored (N*s).")]
        [Min(0f)] public float minImpulse = 0.01f;
        [Tooltip("strength = (impulse / impulseForFull) ^ exponent. < 1 compresses (light taps stay perceptible).")]
        [Range(0.2f, 1f)] public float responseExponent = 0.5f;
        [Tooltip("Minimum time between two contact events of this object, s.")]
        [Min(0f)] public float cooldown = 0.04f;
        [Tooltip("Detect contacts of kinematically held objects by penetration tests.")]
        public bool detectWhileKinematic = true;
        public LayerMask contactLayers = ~0;
        [Tooltip("Onset carrier for contacts, Hz (0 = synthesiser default).")]
        public float frequencyHz = 0f;

        HapticLensTarget _target;
        Rigidbody _rb;
        Collider[] _own;
        HashSet<Collider> _touching = new HashSet<Collider>(), _now = new HashSet<Collider>();
        readonly Collider[] _hits = new Collider[32];
        Matrix4x4 _prevLocalToWorld;
        bool _hasPrev, _wasHeld;
        double _lastEvent = -1e9;

        void Awake()
        {
            _target = GetComponent<HapticLensTarget>();
            _rb = GetComponent<Rigidbody>();
            var list = new List<Collider>();
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger) list.Add(c);
            _own = list.ToArray();
        }

        public float StrengthFromImpulse(float impulse) =>
            impulse < minImpulse ? 0f : Mathf.Pow(Mathf.Clamp01(impulse / impulseForFull), responseExponent);

        /// <summary>Reports a contact computed by a script, as an impulse (N*s): mapped by the object's ContactHook.</summary>
        public static void ReportImpulse(HapticLensTarget target, float impulse, Vector3 point, string source)
        {
            if (target == null) return;
            var hook = target.GetComponent<ContactHook>();
            float s = hook != null ? hook.StrengthFromImpulse(impulse) : Mathf.Sqrt(Mathf.Clamp01(impulse / 0.6f));
            Report(target, s, impulse, point, source, hook != null ? hook.frequencyHz : 0f);
        }

        /// <summary>Reports a contact with a strength already in 0..1.</summary>
        public static void Report(HapticLensTarget target, float strength, float raw, Vector3 point, string source, float frequencyHz = 0f)
        {
            if (target == null || strength <= 0f) return;
            HapticEventBus.Raise(new HapticEvent
            {
                kind = HapticEventKind.Contact, target = target, strength = strength, raw = raw,
                point = point, source = source, frequencyHz = frequencyHz,
            });
        }

        void Emit(float impulse, Vector3 point, string source)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastEvent < cooldown) return;
            float s = StrengthFromImpulse(impulse);
            if (s <= 0f) return;
            _lastEvent = now;
            Report(_target, s, impulse, point, source, frequencyHz);
        }

        static bool Ignored(Collider c) => c == null || c.isTrigger || c is CharacterController;

        bool IsOwn(Collider c) => c.transform == transform || c.transform.IsChildOf(transform);

        void OnCollisionEnter(Collision c)
        {
            if (_target == null || !_target.IsHeld || Ignored(c.collider)) return;
            float j = c.impulse.magnitude;
            Vector3 p = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
            if (j <= 0f && _rb != null)
            {
                Vector3 n = c.contactCount > 0 ? c.GetContact(0).normal : c.relativeVelocity.normalized;
                j = _rb.mass * Mathf.Abs(Vector3.Dot(c.relativeVelocity, n));
            }
            Emit(j, p, "physics");
        }

        void LateUpdate()
        {
            bool held = _target != null && _target.IsHeld;
            bool kinematic = _rb == null || _rb.isKinematic;
            if (!held || !detectWhileKinematic || !kinematic)
            {
                _touching.Clear();
                _hasPrev = false;
                _wasHeld = held;
                return;
            }

            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Matrix4x4 l2w = transform.localToWorldMatrix;
            Matrix4x4 w2l = transform.worldToLocalMatrix;
            bool first = !_hasPrev || !_wasHeld; // just grabbed: take current contacts as the baseline, no events
            float mass = _rb != null ? _rb.mass : 1f;
            float bestImpulse = 0f;
            Vector3 bestPoint = transform.position;
            _now.Clear();

            foreach (var own in _own)
            {
                if (own == null || !own.enabled || !own.gameObject.activeInHierarchy) continue;
                Bounds b = own.bounds;
                int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * 0.002f, _hits, Quaternion.identity,
                    contactLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var other = _hits[i];
                    if (Ignored(other) || IsOwn(other)) continue;
                    if (!Physics.ComputePenetration(own, own.transform.position, own.transform.rotation,
                            other, other.transform.position, other.transform.rotation, out Vector3 dir, out float _)) continue;
                    _now.Add(other);
                    if (first || _touching.Contains(other)) continue;

                    // Approach speed of this collider along the separation direction.
                    Vector3 p = b.center;
                    Vector3 pPrev = _prevLocalToWorld.MultiplyPoint3x4(w2l.MultiplyPoint3x4(p));
                    Vector3 v = (p - pPrev) / dt;
                    float approach = Mathf.Max(0f, -Vector3.Dot(v, dir));
                    float j = mass * approach;
                    if (j > bestImpulse) { bestImpulse = j; bestPoint = p; }
                }
            }
            (_touching, _now) = (_now, _touching);
            if (bestImpulse > 0f) Emit(bestImpulse, bestPoint, "penetration");

            _prevLocalToWorld = l2w;
            _hasPrev = true;
            _wasHeld = held;
        }
    }
}
