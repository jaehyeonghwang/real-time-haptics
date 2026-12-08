using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Engine value "the object's function is on" (trigger of the holding hand: drill motor, fan, toothbrush ...).
    /// Not in the original design sketch, which only has contacts and particles: without it, tools whose motion is
    /// driven by the trigger would never open the gate. Remove the component (or untick Activation on the synth)
    /// to follow the sketch strictly.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(105)]
    [RequireComponent(typeof(HapticLensTarget))]
    public class ActivationHook : MonoBehaviour
    {
        [Tooltip("Trigger values above this count as on.")]
        [Range(0f, 1f)] public float threshold = 0.05f;
        [Tooltip("Onset carrier, Hz (0 = synthesiser default).")]
        public float frequencyHz = 0f;

        HapticLensTarget _target;
        bool _was;

        void Awake() => _target = GetComponent<HapticLensTarget>();

        void LateUpdate()
        {
            if (_target == null || !_target.IsHeld || _target.activation == ActivationType.None)
            {
                _was = false;
                return;
            }
            float a = _target.Activation;
            bool on = a > threshold;
            if (on && !_was) Raise(a, false);
            if (on) Raise(a, true);
            _was = on;
        }

        void Raise(float a, bool sustained)
        {
            HapticEventBus.Raise(new HapticEvent
            {
                kind = HapticEventKind.Activation, target = _target, strength = a, raw = a, sustained = sustained,
                point = _target.transform.position, source = "trigger", frequencyHz = frequencyHz,
            });
        }
    }
}
