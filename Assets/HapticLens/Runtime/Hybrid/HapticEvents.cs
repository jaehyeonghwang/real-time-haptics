using System;
using UnityEngine;

namespace HapticLens
{
    public enum HapticEventKind
    {
        /// <summary>Collision / impact reported by the physics engine or a scripted simulation.</summary>
        Contact,
        /// <summary>Particles started (emission onset or a burst).</summary>
        ParticleStart,
        /// <summary>The object's function was switched on (trigger / activation value).</summary>
        Activation,
        Custom,
    }

    /// <summary>
    /// A value received from the engine (not from the image). Transient events give an onset; sustained events are
    /// re-raised every frame while their source is active and keep the gate open.
    /// </summary>
    public struct HapticEvent
    {
        public HapticEventKind kind;
        public HapticLensTarget target;
        /// <summary>Onset strength, 0..1 (already mapped from impulse, particle count, trigger value ...).</summary>
        public float strength;
        /// <summary>True while a continuous source is running (raise every frame); false for one-off events.</summary>
        public bool sustained;
        /// <summary>Optional carrier for the onset, Hz (0 = synthesiser default).</summary>
        public float frequencyHz;
        /// <summary>Raw engine quantity for logging (impulse N*s, particles, trigger value).</summary>
        public float raw;
        public Vector3 point;
        public double time;
        public string source;
    }

    /// <summary>Engine hooks raise events here; HapticHybridSynth (HapticGate) listens.</summary>
    public static class HapticEventBus
    {
        public static event Action<HapticEvent> Raised;

        public static void Raise(HapticEvent e)
        {
            if (e.time <= 0) e.time = Time.realtimeSinceStartupAsDouble;
            e.strength = Mathf.Clamp01(e.strength);
            Raised?.Invoke(e);
        }
    }
}
