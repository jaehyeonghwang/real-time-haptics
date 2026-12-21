using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>
    /// Desktop stand-in for the right hand (the Hand region's centre and the parent of the hand-held prop, through
    /// <see cref="HandAnchorDriver"/>): a pure function of the scene time in its parent's space.
    /// Hold = stays at its pose; Stir = circles in the horizontal plane (a ladle in a pot);
    /// Press = small rhythmic push down (bearing on a rotary hammer).
    /// </summary>
    public class ScriptedHand : MonoBehaviour
    {
        public enum Pattern { Hold, Stir, Press }
        public Pattern pattern = Pattern.Hold;
        public float radius = 0.06f;
        public float frequencyHz = 0.8f;

        Vector3 _p0;
        Quaternion _r0;

        void Awake()
        {
            _p0 = transform.localPosition;
            _r0 = transform.localRotation;
        }

        void Update()
        {
            float t = Time.timeSinceLevelLoad;
            float w = 2f * Mathf.PI * frequencyHz * t;
            switch (pattern)
            {
                case Pattern.Stir:
                    transform.localPosition = _p0 + new Vector3(Mathf.Cos(w), 0f, Mathf.Sin(w)) * radius;
                    transform.localRotation = _r0 * Quaternion.Euler(8f * Mathf.Sin(w), 0f, 8f * Mathf.Cos(w));
                    break;
                case Pattern.Press:
                    transform.localPosition = _p0 + Vector3.down * radius * (0.5f - 0.5f * Mathf.Cos(w));
                    transform.localRotation = _r0;
                    break;
                default:
                    transform.localPosition = _p0;
                    transform.localRotation = _r0;
                    break;
            }
        }
    }
}
