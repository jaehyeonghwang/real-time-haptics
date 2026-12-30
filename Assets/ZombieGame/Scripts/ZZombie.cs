using System.Collections.Generic;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// A toy zombie: six rigid parts moved by code. Climbs out of a grave, waddles to the fence, bangs on it, and after the
    /// fence is gone bonks the player. When it is beaten the parts pop apart and its ghost floats away.
    /// </summary>
    public class ZZombie : MonoBehaviour
    {
        public enum State { Off, Rising, Walking, AtFence, AtPlayer, Dying }

        public ZombieKind kind;

        [Header("Numbers")]
        public float health = 4f;
        public float speed = 0.75f;
        public float size = 1.15f;
        public int score = 10;
        public int bite = 1;
        [Tooltip("Voice pitch.")] public float voice = 1f;
        [Tooltip("Seconds between two attacks.")] public float rest = 1.3f;
        [Tooltip("Pushed back by a hit of damage 1, m.")] public float knock = 0.09f;
        [Tooltip("Hits the pumpkin helmet takes.")] public float helmetHealth;

        [Header("Parts")]
        public Transform body;
        public Transform legL, legR, torso, armL, armR, head, helmet;
        public Renderer[] renderers;
        public Collider[] boxes;
        public ZHapticSource source;

        public State Now { get; private set; } = State.Off;
        public ZPanel Panel { get; private set; }
        public float Health { get; private set; }
        public bool Alive => Now != State.Off && Now != State.Dying;
        /// <summary>Close enough to be dangerous.</summary>
        public bool Threat => Now == State.AtFence || Now == State.AtPlayer;
        public float DistanceToPlayer { get; private set; }

        static MaterialPropertyBlock _mpb;
        static readonly int FlashId = Shader.PropertyToID("_Flash");

        struct Piece { public Transform t, parent; public Vector3 pos, vel, spin; public Quaternion rot; public Vector3 home; public Quaternion homeRot; }

        Piece[] _pieces;
        ZGame _game;
        Vector3 _push;
        int _slot;
        float _t, _phase, _attack, _flash, _groan, _hitTime = -10f, _helmet, _stun, _sway, _stepSide;
        bool _struck, _voiced, _flashOn;
        ZSpring _lean, _squash, _twist, _nod;
        Vector3 _hipL, _hipR, _torso0, _armL0, _armR0, _head0;

        void Awake()
        {
            _hipL = legL.localPosition; _hipR = legR.localPosition; _torso0 = torso.localPosition;
            _armL0 = armL.localPosition; _armR0 = armR.localPosition; _head0 = head.localPosition;
            var parts = new List<Transform> { legL, legR, armL, armR, head, torso };
            _pieces = new Piece[parts.Count];
            for (int i = 0; i < parts.Count; i++)
                _pieces[i] = new Piece { t = parts[i], parent = parts[i].parent, home = parts[i].localPosition, homeRot = parts[i].localRotation };
        }

        public void Spawn(ZGame game, Transform grave, ZPanel panel, float speedFactor)
        {
            _game = game;
            Restore();
            transform.position = ZMath.Flat(grave.position);
            transform.rotation = Quaternion.LookRotation(ZMath.Flat(-grave.position));
            transform.localScale = Vector3.one;
            body.localScale = Vector3.one * size;
            Panel = panel;
            _slot = panel != null ? panel.Join(this) : 0;
            Health = health;
            _helmet = helmetHealth;
            if (helmet != null) helmet.gameObject.SetActive(true);
            _speed = speed * speedFactor * Random.Range(0.92f, 1.1f);
            _t = 0f; _phase = Random.value * 6f; _attack = 0.6f; _flash = 0f; _stun = 0f; _push = Vector3.zero;
            _groan = Random.Range(0.4f, 2.5f); _sway = Random.value * 10f; _hitTime = -10f; _stepSide = 1f;
            _lean.Reset(); _squash.Reset(); _twist.Reset(); _nod.Reset();
            foreach (var b in boxes) b.enabled = true;
            Now = State.Rising;
            source.Live = true;
            source.Priority = 0.3f;
            gameObject.SetActive(true);
            Pose(0f);
            ZFx.Dirt(transform.position + Vector3.up * 0.1f, 14);
            ZAudio.Play("dirt", transform.position, 0.9f, 0.8f);
            ZAudio.Play("rise", transform.position, 0.7f, voice);
        }

        float _speed;

        void Restore()
        {
            foreach (var p in _pieces)
            {
                p.t.SetParent(p.parent, false);
                p.t.localPosition = p.home;
                p.t.localRotation = p.homeRot;
                p.t.localScale = Vector3.one;
            }
        }

        public void Remove()
        {
            if (Now == State.Off) return;
            Leave();
            Now = State.Off;
            source.Live = false;
            Flash(0f);
            gameObject.SetActive(false);
        }

        void Leave() { if (Panel != null) Panel.Leave(this); Panel = null; }

        /// <summary>A shot or a blast. Returns true when it was the last one.</summary>
        public bool Hit(float damage, Vector3 point, Vector3 direction, bool headHit, bool blast = false)
        {
            if (!Alive) return false;
            bool shielded = headHit && _helmet > 0f && !blast;
            _hitTime = Time.time;
            _flash = 1f;
            // squash, lean back, knock back: this is what the lens of this zombie sees
            Vector3 local = transform.InverseTransformDirection(direction);
            float side = Vector3.Dot(transform.InverseTransformPoint(point), Vector3.right);
            float k = Mathf.Clamp(damage, 0.7f, 2.5f);
            _squash.Kick(-2.6f * Mathf.Sqrt(k));
            _lean.Kick(-local.z > -0.2f ? -260f * k : 200f * k);
            _twist.Kick(-Mathf.Sign(side + 0.001f) * 210f * k);
            if (headHit) _nod.Kick(-560f * Mathf.Sqrt(k));
            _push += ZMath.Flat(direction).normalized * (knock * k * 6f);
            _stun = Mathf.Max(_stun, kind == ZombieKind.Big ? 0.05f : 0.16f);

            if (shielded)
            {
                _helmet -= damage;
                ZFx.Puff(point, new Color(1f, 0.62f, 0.3f), 4, 0.08f);
                ZAudio.Play("pumpkin", point, 0.7f, Random.Range(0.95f, 1.2f));
                if (_helmet <= 0f)
                {
                    helmet.gameObject.SetActive(false);
                    ZFx.Splinters(helmet.position, direction * 1.5f, 5);
                    ZFx.Puff(helmet.position, new Color(1f, 0.6f, 0.25f), 12, 0.14f, 1.6f);
                    ZFx.Text(helmet.position + Vector3.up * 0.3f, "호박 깨짐!", new Color(1f, 0.75f, 0.4f), 0.8f);
                    _attack = Mathf.Max(_attack, 0.7f);
                }
                return false;
            }
            Health -= damage;
            ZFx.Puff(point, headHit ? new Color(1f, 0.95f, 0.6f) : new Color(0.75f, 1f, 0.7f), headHit ? 5 : 3, 0.075f, 0.8f, -direction * 0.4f);
            ZAudio.Play("hit", point, headHit ? 0.9f : 0.75f, Random.Range(0.92f, 1.12f));
            if (Health <= 0f) { Die(direction, headHit, blast); return true; }
            if (headHit)
            {
                ZFx.Stars(point, 3);
                ZAudio.Play("headshot", point, 0.35f, Random.Range(0.98f, 1.03f));
            }
            if (_groan > 0.25f) { ZAudio.Play("hurt", head.position, 0.75f, voice * Random.Range(0.94f, 1.08f)); _groan = Mathf.Max(_groan, 0.6f); }
            return false;
        }

        void Die(Vector3 direction, bool headHit, bool blast)
        {
            Now = State.Dying;
            _t = 0f;
            Leave();
            foreach (var b in boxes) b.enabled = false;
            if (helmet != null) helmet.gameObject.SetActive(false);
            Vector3 away = ZMath.Flat(direction).normalized;
            Vector3 mid = torso.position + Vector3.up * 0.1f;
            for (int i = 0; i < _pieces.Length; i++)
            {
                var p = _pieces[i];
                p.pos = p.t.position; p.rot = p.t.rotation;
                Vector3 o = p.pos - mid;
                p.vel = o.normalized * Random.Range(0.8f, 1.5f) + away * Random.Range(0.7f, 1.7f) + Vector3.up * Random.Range(1.5f, 2.7f);
                if (blast) p.vel += away * 1.4f + Vector3.up * 1.2f;
                if (p.t == head) p.vel = away * (headHit ? 1.6f : 0.7f) + Vector3.up * (headHit ? 4.2f : 3f);
                p.spin = Random.onUnitSphere * Random.Range(260f, 620f);
                _pieces[i] = p;
            }
            foreach (var p in _pieces) p.t.SetParent(transform, true);
            ZFx.Puff(mid, new Color(0.93f, 0.95f, 1f), 11, 0.16f * size, 1.7f);
            ZFx.Stars(mid, headHit ? 7 : 4);
            ZFx.Soul(mid, 0.55f * size);
            ZAudio.Play("pop", mid, 1f, Random.Range(0.85f, 1.1f) / Mathf.Sqrt(size));
            ZAudio.Play("die", mid, 0.8f, voice * Random.Range(0.94f, 1.06f));
            ZAudio.Play("ghost", mid, 0.35f, Random.Range(0.92f, 1.1f), 0.12f);
            _game.OnKilled(this, mid, headHit, blast);
        }

        void Update()
        {
            if (Now == State.Off) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            _t += dt;
            if (_flash > 0f) _flash = Mathf.Max(0f, _flash - dt / 0.11f);
            if (_flash > 0f || _flashOn) Flash(_flash);
            if (Now == State.Dying) { Fall(dt); return; }

            Vector3 player = _game.PlayerSpot;
            Vector3 toPlayer = ZMath.Flat(player - transform.position);
            DistanceToPlayer = toPlayer.magnitude;
            _lean.Step(0f, 3.2f, 0.32f, dt);
            _squash.Step(0f, 4.6f, 0.28f, dt);
            _twist.Step(0f, 3.4f, 0.30f, dt);
            _nod.Step(0f, 4f, 0.3f, dt);
            _stun = Mathf.Max(0f, _stun - dt);
            transform.position += _push * dt;
            _push *= Mathf.Exp(-9f * dt);
            if ((_groan -= dt) < 0f)
            {
                _groan = Random.Range(2.6f, 6f);
                ZAudio.Play("groan", head.position, 0.55f, voice * Random.Range(0.92f, 1.08f));
            }

            source.Priority = (Time.time - _hitTime < 0.45f ? 2.4f : 0f) + (Threat ? 0.6f : 0.15f);
            float raise = 0f, strike = 0f;
            switch (Now)
            {
                case State.Rising:
                    Rise();
                    break;
                case State.Walking:
                    Walk(dt, player);
                    break;
                case State.AtFence:
                    if (Panel == null || Panel.Broken) { Leave(); Now = State.Walking; _attack = 0.5f; break; }
                    Face(Panel.transform.position - transform.position, dt);
                    Attack(dt, ref raise, ref strike);
                    break;
                case State.AtPlayer:
                    Face(toPlayer, dt);
                    if (DistanceToPlayer > 1.35f) { Now = State.Walking; break; }
                    Attack(dt, ref raise, ref strike);
                    break;
            }
            Pose(dt, raise, strike);
        }

        void Rise()
        {
            const float time = 1.55f;
            float k = _t / time;
            if (Random.value < Time.deltaTime * 9f && k < 0.85f) ZFx.Dirt(transform.position + Vector3.up * 0.08f, 2, 1.2f);
            if (k >= 1f)
            {
                Now = State.Walking;
                _squash.Kick(-1.8f);
                ZFx.Dirt(transform.position + Vector3.up * 0.08f, 6);
            }
        }

        void Walk(float dt, Vector3 player)
        {
            bool fence = Panel != null && !Panel.Broken;
            if (Panel != null && Panel.Broken) Leave();
            Vector3 goal = fence ? Panel.Spot(_slot) : player;
            Vector3 d = ZMath.Flat(goal - transform.position);
            float stop = fence ? 0.06f : 1.0f;
            if (d.magnitude <= stop)
            {
                Now = fence ? State.AtFence : State.AtPlayer;
                _attack = fence ? 0.45f : 0.7f;
                return;
            }
            Vector3 dir = d.normalized;
            // keep out of props and of each other
            foreach (var o in _game.obstacles)
            {
                Vector3 r = ZMath.Flat(transform.position - new Vector3(o.x, 0f, o.y));
                float gap = r.magnitude - o.z;
                if (gap < 0.5f && Vector3.Dot(-r, dir) > 0f)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, r.normalized);
                    if (Vector3.Dot(side, dir) < 0f) side = -side;
                    dir = (dir + side * 1.4f * (1f - Mathf.Clamp01(gap / 0.5f)) + r.normalized * 0.5f * Mathf.Clamp01(-gap / 0.2f + 0.3f)).normalized;
                }
            }
            foreach (var z in _game.Zombies)
            {
                if (z == this || !z.Alive) continue;
                Vector3 r = ZMath.Flat(transform.position - z.transform.position);
                float need = 0.30f * (size + z.size), m = r.magnitude;
                if (m < need && m > 1e-3f) dir += r / m * (1f - m / need) * 1.2f;
            }
            Face(d.magnitude < 0.4f ? goal - transform.position : dir, dt);
            if (_stun > 0f) return;
            // a waddle: fast on the push of a leg, slow in between
            float step = 0.55f + 0.9f * Mathf.Abs(Mathf.Sin(_phase));
            float v = _speed * step;
            _phase += dt * _speed * 5.4f / Mathf.Sqrt(size);
            transform.position += dir.normalized * Mathf.Min(v * dt, d.magnitude);
            float s = Mathf.Sign(Mathf.Sin(_phase));
            if (s != _stepSide)
            {
                _stepSide = s;
                if (DistanceToPlayer < 6f) ZAudio.Play("step", transform.position, 0.20f * size, 1.1f / size);
                if (kind == ZombieKind.Big) ZFx.Puff(transform.position, new Color(0.6f, 0.55f, 0.75f), 2, 0.09f, 0.5f);
            }
        }

        void Face(Vector3 dir, float dt)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-5f * dt));
        }

        // the attack: arms up (0.36 s), down in 0.08 s, rest
        const float WindUp = 0.36f, Down = 0.08f, Recover = 0.35f;

        void Attack(float dt, ref float raise, ref float strike)
        {
            if (_stun > 0f && _attack > -WindUp) { _attack = Mathf.Max(_attack, 0.12f); return; }
            _attack -= dt;
            if (_attack > 0f) { _struck = _voiced = false; return; }
            float t = -_attack;
            if (!_voiced) { _voiced = true; ZAudio.Play("attack", head.position, 0.75f, voice * Random.Range(0.94f, 1.08f)); }
            source.Priority = Mathf.Max(source.Priority, 2.2f);
            if (Panel != null) Panel.Warn();
            if (t < WindUp) { raise = ZMath.Smooth(t / WindUp); return; }
            t -= WindUp;
            raise = 1f;
            if (t < Down) { strike = t / Down; return; }
            strike = 1f;
            if (!_struck)
            {
                _struck = true;
                _squash.Kick(-1.6f);
                if (Now == State.AtFence && Panel != null) Panel.Bang(bite, transform.position + transform.forward * 0.4f + Vector3.up * 0.5f * size, transform.forward);
                else if (Now == State.AtPlayer) { _game.PlayerHurt(this); _push -= transform.forward * 5.5f; }
            }
            t -= Down;
            float back = ZMath.Smooth(t / Recover);
            strike = 1f - back; raise = 1f - back;
            if (t >= Recover) _attack = rest * Random.Range(0.8f, 1.25f);
        }

        void Pose(float dt, float raise = 0f, float strike = 0f)
        {
            float time = Time.time + _sway;
            bool walking = Now == State.Walking && _stun <= 0f;
            float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase), w = walking ? 1f : 0f;
            float idle = Mathf.Sin(time * 2.1f);
            float y = 0f, up = 0f;
            if (Now == State.Rising)
            {
                float k = Mathf.Clamp01(_t / 1.55f);
                y = -0.98f * size * (1f - ZMath.Smooth((k - 0.12f) / 0.88f));
                up = 1f - ZMath.Smooth((k - 0.6f) / 0.4f);
                s = Mathf.Sin(_t * 13f) * (1f - k); w = 0.6f;
            }
            float sq = Mathf.Clamp(_squash.x, -0.32f, 0.32f);
            body.localPosition = new Vector3(0f, y + size * 0.035f * Mathf.Abs(c) * w, 0f);
            body.localScale = new Vector3(1f - sq * 0.6f, 1f + sq, 1f - sq * 0.6f) * size;
            float lean = Mathf.Clamp(_lean.x, -38f, 38f);
            body.localRotation = Quaternion.Euler(lean + 5f * w - 14f * raise * (1f - strike) + 20f * strike, Mathf.Clamp(_twist.x, -40f, 40f), s * 8f * w + idle * 1.5f * (1f - w));

            legL.localRotation = Quaternion.Euler(-s * 38f * w, 0f, 0f);
            legR.localRotation = Quaternion.Euler(s * 38f * w, 0f, 0f);
            torso.localRotation = Quaternion.Euler(0f, s * 9f * w, 0f);
            head.localRotation = Quaternion.Euler(Mathf.Clamp(_nod.x, -55f, 45f) + 6f * idle * (1f - w) - 10f * raise, Mathf.Sin(time * 1.3f) * 7f, -s * 9f * w + Mathf.Sin(time * 0.9f) * 6f);

            // arms straight ahead as zombies do; up when climbing out or winding up, down with the blow
            float bob = Mathf.Sin(_phase * 1f + 0.7f) * 9f * w + idle * 5f * (1f - w);
            float pitch = -6f + bob - 95f * raise * (1f - strike) + 42f * strike - 100f * up;
            float flap = Now == State.Rising ? Mathf.Sin(_t * 17f) * 22f * up : 0f;
            armL.localRotation = Quaternion.Euler(pitch + flap, 0f, 0f) * Quaternion.Euler(0f, 78f, 0f);
            armR.localRotation = Quaternion.Euler(pitch - flap - bob * 1.6f, 0f, 0f) * Quaternion.Euler(0f, -78f, 0f);
        }

        /// <summary>The parts of a beaten zombie fly, bounce once or twice and shrink away.</summary>
        void Fall(float dt)
        {
            source.Priority = _t < 0.55f ? 2.6f : 0f;
            if (_t > 0.7f) source.Live = false;
            float shrink = 1f - ZMath.Smooth((_t - 0.85f) / 0.35f);
            for (int i = 0; i < _pieces.Length; i++)
            {
                var p = _pieces[i];
                p.vel += Vector3.down * (9.8f * dt);
                p.pos += p.vel * dt;
                float floor = 0.09f * size;
                if (p.pos.y < floor && p.vel.y < 0f)
                {
                    p.pos.y = floor;
                    if (p.vel.y < -1f && i % 2 == 0) ZAudio.Play("step", p.pos, 0.25f, 1.3f);
                    p.vel = new Vector3(p.vel.x * 0.6f, -p.vel.y * 0.42f, p.vel.z * 0.6f);
                    p.spin *= 0.55f;
                }
                p.rot = Quaternion.AngleAxis(p.spin.magnitude * dt, p.spin.normalized) * p.rot;
                p.t.SetPositionAndRotation(p.pos, p.rot);
                p.t.localScale = Vector3.one * (size * Mathf.Max(0.001f, shrink));
                _pieces[i] = p;
            }
            if (_t > 1.25f) Remove();
        }

        void Flash(float v)
        {
            _flashOn = v > 0f;
            _mpb ??= new MaterialPropertyBlock();
            _mpb.SetFloat(FlashId, v);
            foreach (var r in renderers) if (r != null) r.SetPropertyBlock(v > 0f ? _mpb : null);
        }
    }
}
