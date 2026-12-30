using UnityEngine;

namespace ZombieGame
{
    /// <summary>A jack-o'-lantern that blows up when it is shot and takes the zombies around it along.</summary>
    public class ZPumpkin : MonoBehaviour
    {
        public Transform body;
        [Tooltip("Pieces that fly when it bursts, the stem last. They are what the camera of the pumpkin sees of the blast.")]
        public Transform[] chunks = new Transform[0];
        [Tooltip("The ball of fire of the blast.")] public Transform fire;
        public Collider box;
        public ZHapticSource source;
        public float blastRadius = 2.3f;

        public bool Ready => _state == 0 && gameObject.activeSelf;

        const float Swell = 0.26f, Burst = 1.45f; // time and size of the swelling

        struct Chunk { public Vector3 home, pos, vel, spin; public Quaternion homeRot, rot; }

        Chunk[] _c;
        int _state; // 0 waiting, 1 swelling, 2 gone, 3 growing back
        bool _flying;
        float _t, _phase;
        ZSpring _wobble;

        void Awake()
        {
            _phase = Random.value * 6f;
            _c = new Chunk[chunks.Length];
            for (int i = 0; i < _c.Length; i++)
            {
                _c[i] = new Chunk { home = chunks[i].localPosition, homeRot = chunks[i].localRotation };
                chunks[i].gameObject.SetActive(false);
            }
            fire.gameObject.SetActive(false);
        }

        public void Hit(Vector3 at)
        {
            if (_state != 0) return;
            _state = 1; _t = 0f;
            _wobble.Kick(500f);
            ZAudio.Play("pumpkin", at, 0.8f, 1.2f);
            ZFx.Puff(at, new Color(1f, 0.65f, 0.3f), 3, 0.07f);
        }

        public void GrowBack()
        {
            if (_state != 2) return;
            Clear();
            _state = 3; _t = -Random.Range(0.2f, 1.6f);
            body.gameObject.SetActive(true);
            body.localScale = Vector3.one * 0.001f;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            _t += dt;
            _wobble.Step(0f, 9f, 0.12f, dt);
            source.Live = _state == 0 || _state == 1 || (_flying && _t < 0.7f);
            source.Priority = _state == 0 ? -1f : 2.8f; // waiting: only if a camera is left, or when it is in the sights
            switch (_state)
            {
                case 0:
                    float b = 1f + 0.025f * Mathf.Sin(Time.time * 3.2f + _phase);
                    body.localScale = new Vector3(b, 2f - b, b);
                    body.localRotation = Quaternion.Euler(0f, 0f, _wobble.x * 0.2f);
                    break;
                case 1:
                    float k = _t / Swell;
                    body.localScale = Vector3.one * (1f + (Burst - 1f) * k + 0.07f * Mathf.Sin(_t * 95f));
                    body.localRotation = Quaternion.Euler(Mathf.Sin(_t * 80f) * 6f, 0f, _wobble.x * 0.3f);
                    if (k >= 1f) Blow();
                    break;
                case 2:
                    if (_flying) Fly(dt);
                    break;
                case 3:
                    if (_t < 0f) break;
                    body.localScale = Vector3.one * Mathf.Max(0.001f, ZMath.PopIn(_t / 0.4f));
                    if (_t > 0.4f) { _state = 0; box.enabled = true; ZAudio.Play("pop", transform.position, 0.5f, 0.8f); }
                    break;
            }
        }

        void Blow()
        {
            _state = 2; _t = 0f;
            box.enabled = false;
            body.gameObject.SetActive(false);
            Vector3 at = transform.position + Vector3.up * 0.25f;
            for (int i = 0; i < _c.Length; i++)
            {
                var c = _c[i];
                Vector3 o = transform.rotation * c.home * Burst;
                c.pos = transform.position + o;
                c.rot = transform.rotation * c.homeRot;
                bool stem = i == _c.Length - 1;
                c.vel = stem ? new Vector3(Random.Range(-0.4f, 0.4f), 5.4f, Random.Range(-0.4f, 0.4f)) : ZMath.Flat(o).normalized * Random.Range(1.7f, 3.4f) + Vector3.up * Random.Range(1.5f, 3.6f);
                c.spin = Random.onUnitSphere * Random.Range(280f, 720f);
                _c[i] = c;
                chunks[i].gameObject.SetActive(true);
            }
            _flying = true;
            fire.gameObject.SetActive(true);
            Fly(0f);
            ZFx.Burst(at, 2.7f, new Color(1f, 0.72f, 0.3f), 0.16f);
            ZFx.Glow(at, 3.2f, new Color(1f, 0.5f, 0.18f, 0.9f), 0.28f);
            ZFx.Light(at, new Color(1f, 0.6f, 0.25f), 3f, 8f, 0.3f);
            ZFx.Ring(transform.position + Vector3.up * 0.06f, Vector3.up, blastRadius * 2f, new Color(1f, 0.7f, 0.35f), 0.38f);
            ZFx.Puff(at, new Color(1f, 0.6f, 0.25f), 16, 0.32f, 3.2f);
            ZFx.Puff(at, new Color(1f, 0.9f, 0.6f), 8, 0.22f, 2.0f);
            ZFx.Stars(at, 10, 3.8f, 0.13f);
            ZAudio.Play("boom", at, 1f, Random.Range(1.05f, 1.2f));
            ZAudio.Play("thump", at, 0.9f, 0.9f);
            if (ZGame.I != null) ZGame.I.Blast(at, blastRadius);
        }

        /// <summary>The pieces of the shell fly, bounce and shrink away.</summary>
        void Fly(float dt)
        {
            // the fire is there at once, trembles and shrinks
            float f = _t / 0.55f, big = f < 1f ? (1f - ZMath.Smooth((f - 0.25f) / 0.75f)) * (1f + 0.20f * Mathf.Sin(_t * 82f + 1.2f) * Mathf.Exp(-_t / 0.22f)) : 0f;
            if (fire.gameObject.activeSelf && big <= 0f) fire.gameObject.SetActive(false);
            fire.localScale = new Vector3(big, big * (1f + 0.12f * Mathf.Sin(_t * 64f)), big) * Mathf.Lerp(0.7f, 1f, _t / 0.05f);
            fire.localRotation = Quaternion.Euler(18f * Mathf.Sin(_t * 58f) * (1f - f), _t * 300f, 14f * Mathf.Sin(_t * 71f) * (1f - f));

            float size = Burst * (1f - ZMath.Smooth((_t - 0.95f) / 0.4f));
            for (int i = 0; i < _c.Length; i++)
            {
                var c = _c[i];
                c.vel += Vector3.down * (9.8f * dt);
                c.pos += c.vel * dt;
                if (c.pos.y < 0.07f && c.vel.y < 0f)
                {
                    c.pos.y = 0.07f;
                    if (c.vel.y < -1.2f && i % 3 == 0) ZAudio.Play("step", c.pos, 0.2f, 1.5f);
                    c.vel = new Vector3(c.vel.x * 0.55f, -c.vel.y * 0.4f, c.vel.z * 0.55f);
                    c.spin *= 0.5f;
                }
                c.rot = Quaternion.AngleAxis(c.spin.magnitude * dt, c.spin.normalized) * c.rot;
                chunks[i].SetPositionAndRotation(c.pos, c.rot);
                chunks[i].localScale = Vector3.one * Mathf.Max(0.001f, size);
                _c[i] = c;
            }
            if (_t > 1.35f) Clear();
        }

        void Clear()
        {
            _flying = false;
            foreach (var c in chunks) c.gameObject.SetActive(false);
            fire.gameObject.SetActive(false);
        }
    }
}
