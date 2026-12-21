using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// A damped spring a part follows after a kick: a gun's slide and body after a shot, a steel plate after a hit.
    /// Kick() starts a decaying oscillation along <see cref="kickPosition"/> / <see cref="kickRotationDeg"/> (local),
    /// optionally with a fast ring on top (steel). Sharp, fast motion: what the 8 Hz phase pipeline sees best.
    /// </summary>
    public class RegionImpulse : MonoBehaviour
    {
        [Tooltip("Local displacement at a full kick, metres.")]
        public Vector3 kickPosition = new Vector3(0f, 0f, -0.02f);
        [Tooltip("Local rotation at a full kick, degrees.")]
        public Vector3 kickRotationDeg = new Vector3(-6f, 0f, 0f);
        [Tooltip("Frequency of the spring, Hz.")]
        public float frequencyHz = 9f;
        [Range(0.05f, 1f)] public float damping = 0.3f;
        [Tooltip("Fast ring on top of the kick (steel), Hz and relative size (0 = none).")]
        public float ringHz = 0f;
        public float ringAmount = 0f;

        Vector3 _p0;
        Quaternion _r0;
        float _x, _v, _ring, _ringT;

        void Awake()
        {
            _p0 = transform.localPosition;
            _r0 = transform.localRotation;
        }

        public void Kick(float strength = 1f)
        {
            _v += strength * 2f * Mathf.PI * frequencyHz; // peak displacement ~ strength
            _ring = Mathf.Max(_ring, strength);
            _ringT = 0f;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float w = 2f * Mathf.PI * frequencyHz;
            int n = Mathf.Max(1, Mathf.CeilToInt(dt / 0.001f));
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                _v += (-w * w * _x - 2f * damping * w * _v) * h;
                _x += _v * h;
            }
            _ringT += dt;
            float ring = 0f;
            if (ringAmount > 0f && _ring > 1e-4f)
            {
                _ring *= Mathf.Exp(-dt / 0.06f);
                ring = _ring * ringAmount * Mathf.Sin(2f * Mathf.PI * ringHz * _ringT);
            }
            float s = _x + ring;
            transform.localPosition = _p0 + kickPosition * s;
            transform.localRotation = _r0 * Quaternion.Euler(kickRotationDeg * s);
        }
    }
}
