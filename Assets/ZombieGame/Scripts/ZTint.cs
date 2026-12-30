using UnityEngine;

namespace ZombieGame
{
    /// <summary>Colour of one renderer without a material of its own.</summary>
    public class ZTint : MonoBehaviour
    {
        public Color color = Color.white;
        void Awake()
        {
            var m = new MaterialPropertyBlock();
            m.SetColor("_Color", color);
            GetComponent<Renderer>().SetPropertyBlock(m);
        }
    }
}
