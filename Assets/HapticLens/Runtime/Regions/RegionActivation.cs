using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// On/off state of a tool (a blender's motor, a drill's chuck) driven by the user: while <see cref="controlled"/>
    /// the tool's scripted motions (TimedMotion) run only as much as <see cref="Level"/> (trigger held = 1, ramped);
    /// otherwise they keep their own time-based bursts (desktop runs stay reproducible). Set by
    /// <see cref="RegionGrabbable"/> in VR.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public class RegionActivation : MonoBehaviour
    {
        [Tooltip("The user drives the tool (VR); off = its motions follow their own time gate.")]
        public bool controlled;
        [Tooltip("Wanted level, 0..1 (the trigger).")]
        [Range(0f, 1f)] public float target;
        [Tooltip("Spin-up / spin-down time, seconds.")]
        public float rampSec = 0.12f;

        /// <summary>Current level, 0..1 (ramped toward <see cref="target"/>).</summary>
        public float Level { get; private set; }

        void Update()
        {
            float goal = controlled ? Mathf.Clamp01(target) : 0f;
            Level = Mathf.MoveTowards(Level, goal, Time.deltaTime / Mathf.Max(1e-3f, rampSec));
        }
    }
}
