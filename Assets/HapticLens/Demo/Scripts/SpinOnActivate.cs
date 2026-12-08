using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>Spins a part around a local axis while the trigger is pressed (drill chuck, fan blades, crank).</summary>
    public class SpinOnActivate : DemoMotionBase
    {
        public Vector3 localAxis = Vector3.forward;
        [Tooltip("Revolutions per second at full trigger. Keep (rev/s x stripes) below half the analysis rate to avoid aliasing.")]
        public float maxRevPerSec = 3f;
        [Tooltip("Speed when held but the trigger is released.")]
        public float idleRevPerSec = 0f;
        [Tooltip("Time constant of spin-up / spin-down (s).")]
        public float spinUpTime = 0.25f;
        public float spinDownTime = 0.6f;

        float _speed;

        void Update()
        {
            float target = Live ? Mathf.Lerp(idleRevPerSec, maxRevPerSec, Activation) : 0f;
            float tau = target > _speed ? spinUpTime : spinDownTime;
            _speed += (target - _speed) * (1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, tau)));
            transform.Rotate(localAxis, _speed * 360f * Time.deltaTime, Space.Self);
        }
    }
}
