using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>Puts the object back on the table if it falls off (or when Backspace is pressed).</summary>
    public class RespawnOnFall : MonoBehaviour
    {
        public float killHeight = -1f;
        public KeyCode resetAllKey = KeyCode.Backspace;

        Vector3 _pos;
        Quaternion _rot;
        Rigidbody _rb;
        HapticLensTarget _target;

        void Start()
        {
            _pos = transform.position;
            _rot = transform.rotation;
            _rb = GetComponent<Rigidbody>();
            _target = GetComponent<HapticLensTarget>();
        }

        void Update()
        {
            bool held = _target != null && _target.IsHeld;
            if (!held && (transform.position.y < killHeight || DesktopInput.KeyDown(resetAllKey))) Respawn();
        }

        public void Respawn()
        {
            if (_rb != null && !_rb.isKinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            transform.SetPositionAndRotation(_pos, _rot);
        }
    }
}
