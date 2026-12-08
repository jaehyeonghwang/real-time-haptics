using UnityEngine;

namespace HapticLens.Demo
{
    /// <summary>Emits a mist from the nozzle in proportion to the trigger value.</summary>
    [RequireComponent(typeof(ParticleSystem))]
    public class SprayOnActivate : DemoMotionBase
    {
        public float maxRate = 220f;
        ParticleSystem _ps;

        protected override void Awake()
        {
            base.Awake();
            _ps = GetComponent<ParticleSystem>();
        }

        void Update()
        {
            var em = _ps.emission;
            em.rateOverTime = Live ? maxRate * Activation : 0f;
            if (Live && Activation > 0.01f && !_ps.isPlaying) _ps.Play();
        }
    }
}
