using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>Base for demo motions: reads the activation of the parent HapticLensTarget.</summary>
    public abstract class DemoMotionBase : MonoBehaviour
    {
        [Tooltip("Run even when nobody holds the object (useful for checking the visuals).")]
        public bool runWhenNotHeld = false;

        protected HapticLensTarget Target { get; private set; }

        protected virtual void Awake()
        {
            Target = GetComponentInParent<HapticLensTarget>();
        }

        /// <summary>Trigger value of the holding hand (0..1).</summary>
        protected float Activation => Target != null ? Target.Activation : 0f;

        protected bool Live => runWhenNotHeld || Target == null || Target.IsHeld;

        [Tooltip("Report this simulation's events (impacts, beats ...) to the GatedHybrid pipeline as engine values.")]
        public bool reportEngineEvents = true;

        /// <summary>Raises an engine event for the GatedHybrid pipeline (ignored unless the object is held).</summary>
        protected void RaiseEngineEvent(HapticEventKind kind, float strength, bool sustained, float raw, string source)
        {
            if (!reportEngineEvents || Target == null || !Target.IsHeld || strength <= 0f) return;
            HapticEventBus.Raise(new HapticEvent
            {
                kind = kind, target = Target, strength = strength, sustained = sustained, raw = raw,
                point = transform.position, source = source,
            });
        }
    }

    /// <summary>Tracks the world-space velocity and acceleration of a transform.</summary>
    public struct MotionProbe
    {
        Vector3 _lastPos, _lastVel;
        bool _init;
        public Vector3 Velocity;
        public Vector3 Acceleration;

        public void Update(Vector3 position, float dt)
        {
            if (dt <= 1e-5f) return;
            if (!_init)
            {
                _lastPos = position; _lastVel = Vector3.zero; _init = true;
                Velocity = Acceleration = Vector3.zero;
                return;
            }
            Velocity = (position - _lastPos) / dt;
            Acceleration = Vector3.Lerp(Acceleration, (Velocity - _lastVel) / dt, 0.5f);
            _lastPos = position;
            _lastVel = Velocity;
        }

        public void Reset() => _init = false;
    }
}
