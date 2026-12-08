using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>Moves a button / trigger / nozzle in proportion to the trigger value.</summary>
    public class PressOnActivate : DemoMotionBase
    {
        public Vector3 pressedOffset = new Vector3(0f, 0f, -0.01f);
        public Vector3 pressedRotationDeg = Vector3.zero;

        Vector3 _basePos;
        Quaternion _baseRot;

        protected override void Awake()
        {
            base.Awake();
            _basePos = transform.localPosition;
            _baseRot = transform.localRotation;
        }

        void Update()
        {
            float a = Live ? Activation : 0f;
            transform.localPosition = _basePos + pressedOffset * a;
            transform.localRotation = _baseRot * Quaternion.Euler(pressedRotationDeg * a);
        }
    }
}
