using UnityEngine;

namespace HapticLens
{
    /// <summary>Something that reacts when a <see cref="RegionGun"/> hits it (a steel plate swinging and ringing).</summary>
    public class RegionHitReact : MonoBehaviour
    {
        public RegionImpulse[] impulses = new RegionImpulse[0];
        public float strength = 1f;

        public void Hit(Vector3 point, Vector3 direction)
        {
            foreach (var i in impulses) if (i != null) i.Kick(strength);
        }
    }
}
