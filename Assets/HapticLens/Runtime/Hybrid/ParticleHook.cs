using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// ParticleHook: particle systems of a held object, from the engine. A continuous emission raises a sustained
    /// ParticleStart event every frame (plus a one-off onset when it starts); a burst (Emit, bursts) raises a
    /// one-off event with a strength from the number of new particles.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(105)]
    [RequireComponent(typeof(HapticLensTarget))]
    public class ParticleHook : MonoBehaviour
    {
        [Tooltip("Emission rate (particles/s) that gives full strength.")]
        [Min(1f)] public float rateForFull = 200f;
        [Tooltip("Emission rates below this count as off.")]
        [Min(0f)] public float minRate = 1f;
        [Tooltip("New particles in one frame that give full strength for a burst.")]
        [Min(1f)] public float burstForFull = 30f;
        [Tooltip("New particles in one frame needed to count as a burst.")]
        [Min(1)] public int burstMin = 3;
        [Tooltip("Onset carrier, Hz (0 = synthesiser default).")]
        public float frequencyHz = 0f;

        HapticLensTarget _target;
        ParticleSystem[] _systems;
        int[] _prevCount;
        bool[] _wasEmitting;

        void Awake()
        {
            _target = GetComponent<HapticLensTarget>();
            _systems = GetComponentsInChildren<ParticleSystem>(true);
            _prevCount = new int[_systems.Length];
            _wasEmitting = new bool[_systems.Length];
        }

        void LateUpdate()
        {
            bool held = _target != null && _target.IsHeld;
            for (int i = 0; i < _systems.Length; i++)
            {
                var ps = _systems[i];
                if (ps == null) continue;
                int count = ps.particleCount;
                int born = count - _prevCount[i];
                _prevCount[i] = count;

                var em = ps.emission;
                float rate = ps.isEmitting && em.enabled ? em.rateOverTimeMultiplier : 0f;
                bool emitting = rate >= minRate;
                bool started = emitting && !_wasEmitting[i];
                _wasEmitting[i] = emitting;
                if (!held) continue;

                if (emitting)
                {
                    float s = Mathf.Clamp01(rate / rateForFull);
                    if (started) Raise(s, rate, false, ps);
                    Raise(s, rate, true, ps);
                }
                else if (born >= burstMin)
                {
                    Raise(Mathf.Sqrt(Mathf.Clamp01(born / burstForFull)), born, false, ps);
                }
            }
        }

        void Raise(float strength, float raw, bool sustained, ParticleSystem ps)
        {
            HapticEventBus.Raise(new HapticEvent
            {
                kind = HapticEventKind.ParticleStart, target = _target, strength = strength, raw = raw,
                sustained = sustained, point = ps.transform.position, source = ps.name, frequencyHz = frequencyHz,
            });
        }
    }
}
