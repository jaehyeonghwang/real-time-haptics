using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// A loose bead inside a spherical chamber, simulated in the chamber's frame from the chamber's
    /// acceleration and gravity. Shaking the object makes the bead rattle visibly.
    /// </summary>
    public class RattleBody : DemoMotionBase
    {
        [Tooltip("The chamber (its local space is used for the simulation). Default: parent.")]
        public Transform chamber;
        [Tooltip("Free radius for the bead centre, in chamber local units.")]
        public float freeRadius = 0.35f;
        [Range(0f, 1f)] public float restitution = 0.55f;
        public float drag = 1.5f;
        public int substeps = 4;
        [Tooltip("Bead impacts slower than this (m/s) are not reported as contacts.")]
        public float minImpactSpeed = 0.15f;
        [Tooltip("Bead impact speed (m/s) that gives full contact strength.")]
        public float fullImpactSpeed = 1.0f;

        Vector3 _p, _v;
        MotionProbe _probe;
        float _lastReport = -10f;

        protected override void Awake()
        {
            base.Awake();
            if (chamber == null) chamber = transform.parent;
            _p = transform.localPosition;
            runWhenNotHeld = true; // physics always applies
        }

        void Update()
        {
            if (chamber == null) return;
            float dt = Time.deltaTime;
            _probe.Update(chamber.position, dt);
            if (dt <= 0f) return;

            // Pseudo-force in the chamber frame: gravity minus the chamber's own acceleration.
            Vector3 gWorld = Physics.gravity - _probe.Acceleration;
            Vector3 scale = chamber.lossyScale;
            float s = Mathf.Max(1e-4f, (Mathf.Abs(scale.x) + Mathf.Abs(scale.y) + Mathf.Abs(scale.z)) / 3f);
            Vector3 gLocal = chamber.InverseTransformDirection(gWorld) / s;

            float h = dt / substeps;
            float impact = 0f;
            for (int i = 0; i < substeps; i++)
            {
                _v += gLocal * h;
                _v *= Mathf.Exp(-drag * h);
                _p += _v * h;
                float d = _p.magnitude;
                if (d > freeRadius)
                {
                    Vector3 n = _p / d;
                    _p = n * freeRadius;
                    float vn = Vector3.Dot(_v, n);
                    if (vn > 0f)
                    {
                        impact = Mathf.Max(impact, vn);
                        _v -= (1f + restitution) * vn * n;
                    }
                }
            }
            transform.localPosition = _p;

            float impactWorld = impact * s; // chamber units/s -> m/s
            if (impactWorld > minImpactSpeed && Time.time - _lastReport > 0.03f)
            {
                _lastReport = Time.time;
                RaiseEngineEvent(HapticEventKind.Contact, Mathf.Sqrt(Mathf.Clamp01(impactWorld / fullImpactSpeed)), false,
                    impactWorld, "rattle bead");
            }
        }
    }
}
