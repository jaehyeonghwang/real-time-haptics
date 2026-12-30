using UnityEngine;

namespace ZombieGame
{
    /// <summary>A soft glow around a lamp: a quad that always faces the player and flickers a little.</summary>
    [DefaultExecutionOrder(60)]
    public class ZHalo : MonoBehaviour
    {
        public Color color = Color.white;
        public float size = 0.5f;
        [Range(0f, 1f)] public float flicker = 0.12f;

        static MaterialPropertyBlock _mpb;
        static readonly int ColorId = Shader.PropertyToID("_Color");
        Renderer _r;
        float _seed;

        void Awake()
        {
            _r = GetComponent<Renderer>();
            _seed = transform.position.x * 3.7f + transform.position.z * 1.9f;
            _mpb ??= new MaterialPropertyBlock();
            _mpb.SetColor(ColorId, color);
            _r.SetPropertyBlock(_mpb);
        }

        void LateUpdate()
        {
            var cam = ZRig.I != null ? ZRig.I.head : Camera.main;
            if (cam == null) return;
            Vector3 d = transform.position - cam.transform.position;
            if (d.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.LookRotation(d);
            float k = 1f - flicker + 2f * flicker * Mathf.PerlinNoise(Time.time * 2.7f, _seed);
            float parent = transform.parent != null ? Mathf.Max(1e-4f, transform.parent.lossyScale.y) : 1f;
            transform.localScale = Vector3.one * (size * k * Mathf.Min(1f, parent) / parent); // shrinks with its thing, does not grow
        }
    }
}
