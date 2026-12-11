using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Recognises the Afford2Hap affordance of a held object from its pose and motion, every frame:
    /// <list type="bullet">
    /// <item><b>Slide</b>: the contact point touches a surface and moves along it (sanding, wiping, scraping).</item>
    /// <item><b>Drink</b>: the container is tilted and its top is at the mouth (near the head camera).</item>
    /// <item><b>Pour</b>: the container is tipped past horizontal away from the head.</item>
    /// </list>
    /// HapticHybridSynth asks <see cref="LabelAt"/> for the screen moment and prefers this label over contacts and
    /// the trigger. Leave an affordance empty to switch its rule off.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(104)]
    [RequireComponent(typeof(HapticLensTarget))]
    public class AffordanceSensor : MonoBehaviour
    {
        [Header("Slide on a surface")]
        [Tooltip("Afford2Hap affordance while the object is rubbed along a surface (e.g. File / abrade, Wipe, Scrape).")]
        public string slideAffordance = "";
        [Tooltip("Point that touches the surface (e.g. the middle of the sandpaper).")]
        public Transform slidePoint;
        [Tooltip("Contact radius around the slide point, m.")]
        [Min(0.002f)] public float slideRadius = 0.03f;
        [Tooltip("Speed along the surface that counts as sliding, m/s.")]
        [Min(0f)] public float slideSpeed = 0.05f;

        [Header("Container")]
        [Tooltip("Afford2Hap affordance when tilted at the mouth (e.g. Drink).")]
        public string drinkAffordance = "";
        [Tooltip("Afford2Hap affordance when tipped to pour (e.g. Pour).")]
        public string pourAffordance = "";
        [Tooltip("Opening of the container (its top).")]
        public Transform mouth;
        [Tooltip("Container axis pointing out of the opening, local.")]
        public Vector3 localUp = Vector3.up;
        [Tooltip("Tilt from upright that counts as drinking, degrees.")]
        [Range(10f, 120f)] public float drinkTiltDeg = 45f;
        [Tooltip("Distance from the opening to the head camera that counts as at the mouth, m.")]
        [Min(0.05f)] public float mouthDistance = 0.22f;
        [Tooltip("Tilt from upright that counts as pouring (away from the mouth), degrees.")]
        [Range(45f, 180f)] public float pourTiltDeg = 95f;

        [Tooltip("A label stays this long after its condition ends, s (bridges single noisy frames).")]
        [Range(0f, 0.5f)] public float holdSec = 0.15f;

        /// <summary>Label now (null = none of the rules).</summary>
        public string Current { get; private set; }
        public bool Sliding { get; private set; }
        /// <summary>Speed of the slide point along the surface, m/s (0 when not touching).</summary>
        public float SlideSpeedNow { get; private set; }

        HapticLensTarget _target;
        Camera _head;
        Vector3 _lastSlidePos;
        bool _hasLast;
        float _velSmooth;
        double _slideUntil, _drinkUntil, _pourUntil;
        readonly Collider[] _hits = new Collider[16];
        readonly List<(double time, string label)> _history = new List<(double, string)>();

        void Awake() => _target = GetComponent<HapticLensTarget>();

        /// <summary>Label at time t (realtimeSinceStartup), from the last second of history.</summary>
        public string LabelAt(double t)
        {
            for (int i = _history.Count - 1; i >= 0; i--)
                if (_history[i].time <= t) return _history[i].label;
            return _history.Count > 0 ? _history[0].label : Current;
        }

        void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            string label = null;
            if (_target != null && _target.IsHeld)
            {
                label = Evaluate(now, dt);
            }
            else
            {
                _hasLast = false;
                Sliding = false;
                SlideSpeedNow = 0f;
            }

            if (label != Current || _history.Count == 0)
            {
                Current = label;
                _history.Add((now, label));
            }
            while (_history.Count > 1 && _history[1].time < now - 1.0) _history.RemoveAt(0);
        }

        string Evaluate(double now, float dt)
        {
            // slide
            if (!string.IsNullOrWhiteSpace(slideAffordance) && slidePoint != null)
            {
                Vector3 p = slidePoint.position;
                Vector3 v = _hasLast ? (p - _lastSlidePos) / dt : Vector3.zero;
                _lastSlidePos = p;
                _hasLast = true;
                bool touching = Touching(p, out Vector3 normal);
                float along = touching ? Vector3.ProjectOnPlane(v, normal).magnitude : 0f;
                _velSmooth = Mathf.Lerp(_velSmooth, along, 1f - Mathf.Exp(-dt / 0.05f));
                SlideSpeedNow = touching ? _velSmooth : 0f;
                if (touching && _velSmooth > slideSpeed) _slideUntil = now + holdSec;
                Sliding = now <= _slideUntil;
                if (Sliding) return slideAffordance.Trim();
            }

            // container
            bool drink = !string.IsNullOrWhiteSpace(drinkAffordance);
            bool pour = !string.IsNullOrWhiteSpace(pourAffordance);
            if (drink || pour)
            {
                Vector3 up = transform.TransformDirection(localUp.normalized);
                float tilt = Vector3.Angle(up, Vector3.up);
                if (_head == null || !_head.isActiveAndEnabled) _head = Camera.main;
                Vector3 m = mouth != null ? mouth.position : transform.position;
                bool atMouth = _head != null && Vector3.Distance(m, _head.transform.position) < mouthDistance;
                if (drink && atMouth && tilt > drinkTiltDeg) _drinkUntil = now + holdSec;
                else if (pour && !atMouth && tilt > pourTiltDeg) _pourUntil = now + holdSec;
                if (drink && now <= _drinkUntil) return drinkAffordance.Trim();
                if (pour && now <= _pourUntil) return pourAffordance.Trim();
            }
            return null;
        }

        bool Touching(Vector3 p, out Vector3 normal)
        {
            normal = Vector3.up;
            int n = Physics.OverlapSphereNonAlloc(p, slideRadius, _hits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = _hits[i];
                if (c.transform.IsChildOf(transform)) continue;
                if (c.attachedRigidbody != null && c.attachedRigidbody.GetComponent<HapticLensTarget>() != null) continue;
                if (!(c is MeshCollider mc) || mc.convex) // ClosestPoint needs a convex collider
                {
                    Vector3 d = p - c.ClosestPoint(p);
                    if (d.sqrMagnitude > 1e-8f) normal = d.normalized;
                }
                return true;
            }
            return false;
        }
    }
}
