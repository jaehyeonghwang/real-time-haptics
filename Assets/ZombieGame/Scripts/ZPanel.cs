using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// One of the eight fence panels around the player. Its boards rattle when a zombie bangs on it, come off one by one
    /// and fly back when it is repaired between two waves.
    /// </summary>
    public class ZPanel : MonoBehaviour
    {
        public int strength = 5;
        [Tooltip("Boards (pivot at the foot), the ones that come off first last.")] public Transform[] boards;
        public Transform[] rails;
        public ZHapticSource source;
        [Tooltip("Where the zombies stand, m outside the panel.")] public float standOff = 0.44f;

        public int Health { get; private set; }
        public bool Broken => Health <= 0;
        public float LastBang { get; private set; } = -10f;

        struct Piece
        {
            public Transform t;
            public Vector3 home, pos, vel, from;
            public Quaternion homeRot, rot, fromRot;
            public Vector3 spin;
            public ZSpring tilt, roll;
            public int state; // 0 in place, 1 flying, 2 gone, 3 coming back
            public float time, delay;
            public bool rail;
        }

        Piece[] _p;
        readonly ZZombie[] _guests = new ZZombie[2];
        float _live;

        void Awake()
        {
            _p = new Piece[boards.Length + rails.Length];
            for (int i = 0; i < _p.Length; i++)
            {
                var t = i < boards.Length ? boards[i] : rails[i - boards.Length];
                _p[i] = new Piece { t = t, home = t.localPosition, homeRot = t.localRotation, rail = i >= boards.Length };
            }
            Health = strength;
        }

        /// <summary>A zombie takes one of the two places at this panel (or queues behind).</summary>
        public int Join(ZZombie z)
        {
            for (int i = 0; i < 2; i++) if (_guests[i] == null || !_guests[i].Alive || _guests[i].Panel != this) { _guests[i] = z; return i; }
            return 2;
        }

        public void Leave(ZZombie z) { for (int i = 0; i < 2; i++) if (_guests[i] == z) _guests[i] = null; }

        public int Guests { get { int n = 0; foreach (var g in _guests) if (g != null && g.Alive && g.Panel == this) n++; return n; } }

        public Vector3 Spot(int slot)
        {
            float x = slot == 0 ? -0.29f : slot == 1 ? 0.29f : 0f;
            return transform.position + transform.right * x + transform.forward * (slot > 1 ? standOff + 0.75f : standOff);
        }

        /// <summary>A blow is coming: worth watching.</summary>
        public void Warn() => _live = Mathf.Max(_live, 0.8f);

        public void Bang(int damage, Vector3 at, Vector3 direction)
        {
            if (Broken) return;
            _live = 1.2f;
            LastBang = Time.time;
            int before = Health;
            Health = Mathf.Max(0, Health - damage);
            float x = transform.InverseTransformPoint(at).x;
            for (int i = 0; i < _p.Length; i++)
            {
                if (_p[i].state != 0) continue;
                float near = Mathf.Exp(-Mathf.Abs(_p[i].home.x - x) * (_p[i].rail ? 0f : 2.2f));
                _p[i].tilt.Kick(-(_p[i].rail ? 260f : 620f) * near * (0.8f + 0.4f * Random.value) * Mathf.Sqrt(damage));
                _p[i].roll.Kick(Random.Range(-1f, 1f) * 220f * near);
            }
            ZAudio.Play("wood", at, 1f, Random.Range(0.9f, 1.08f));
            ZFx.Puff(at, new Color(0.95f, 0.82f, 0.66f), 4, 0.07f, 0.6f);
            ZFx.Splinters(at, -direction * 0.4f, 2);

            // one board less per lost point, everything at the end
            int boardsLeft = Health <= 0 ? 0 : Mathf.CeilToInt(boards.Length * (Health / (float)strength));
            for (int i = boards.Length - 1; i >= boardsLeft; i--) Throw(i, direction);
            if (Health <= 0)
            {
                for (int i = boards.Length; i < _p.Length; i++) Throw(i, direction);
                ZAudio.Play("crack", at, 1f, 0.95f);
                ZFx.Puff(transform.position + Vector3.up * 0.35f, new Color(0.95f, 0.85f, 0.7f), 10, 0.13f, 1.3f);
                if (before > 0 && ZGame.I != null) ZGame.I.OnPanelBroken(this);
            }
        }

        void Throw(int i, Vector3 direction)
        {
            if (_p[i].state == 1 || _p[i].state == 2) return;
            var p = _p[i];
            p.state = 1; p.time = 0f;
            p.pos = p.t.position; p.rot = p.t.rotation;
            // to the outside and to the sides, never into the player's face
            p.vel = -direction * Random.Range(0.2f, 0.9f) + transform.right * Random.Range(-1f, 1f) + Vector3.up * Random.Range(1.6f, 2.6f);
            p.spin = Random.onUnitSphere * Random.Range(180f, 420f);
            _p[i] = p;
        }

        public void Repair(bool animated)
        {
            Health = strength;
            for (int i = 0; i < _p.Length; i++)
            {
                if (_p[i].state == 0) continue;
                if (!animated) { Home(i); continue; }
                _p[i].state = 3; _p[i].time = 0f; _p[i].delay = Random.Range(0f, 0.9f);
                _p[i].t.gameObject.SetActive(true);
                _p[i].from = transform.position + transform.forward * Random.Range(0.2f, 0.9f) + transform.right * Random.Range(-0.8f, 0.8f) + Vector3.down * 0.4f;
                _p[i].fromRot = Random.rotation;
                _p[i].t.SetPositionAndRotation(_p[i].from, _p[i].fromRot);
                _p[i].t.localScale = Vector3.one;
            }
        }

        void Home(int i)
        {
            _p[i].state = 0;
            _p[i].t.gameObject.SetActive(true);
            _p[i].t.localPosition = _p[i].home;
            _p[i].t.localRotation = _p[i].homeRot;
            _p[i].t.localScale = Vector3.one;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            _live = Mathf.Max(0f, _live - dt);
            source.Live = _live > 0f;
            source.Priority = Time.time - LastBang < 0.4f ? 2.5f : 1.9f;
            for (int i = 0; i < _p.Length; i++)
            {
                switch (_p[i].state)
                {
                    case 0:
                        if (Mathf.Abs(_p[i].tilt.x) + Mathf.Abs(_p[i].tilt.v) * 0.01f + Mathf.Abs(_p[i].roll.x) < 0.02f) break;
                        _p[i].tilt.Step(0f, _p[i].rail ? 9f : 6.5f + i * 0.45f, 0.16f, dt);
                        _p[i].roll.Step(0f, 8f, 0.16f, dt);
                        _p[i].t.localRotation = _p[i].homeRot * Quaternion.Euler(Mathf.Clamp(_p[i].tilt.x, -24f, 24f), 0f, Mathf.Clamp(_p[i].roll.x, -9f, 9f));
                        break;
                    case 1:
                        _p[i].time += dt;
                        _p[i].vel += Vector3.down * (9.8f * dt);
                        _p[i].pos += _p[i].vel * dt;
                        if (_p[i].pos.y < 0.04f && _p[i].vel.y < 0f)
                        {
                            _p[i].pos.y = 0.04f;
                            _p[i].vel = new Vector3(_p[i].vel.x * 0.5f, -_p[i].vel.y * 0.3f, _p[i].vel.z * 0.5f);
                            _p[i].spin *= 0.4f;
                        }
                        _p[i].rot = Quaternion.AngleAxis(_p[i].spin.magnitude * dt, _p[i].spin.normalized) * _p[i].rot;
                        _p[i].t.SetPositionAndRotation(_p[i].pos, _p[i].rot);
                        _p[i].t.localScale = Vector3.one * Mathf.Max(0.001f, 1f - ZMath.Smooth((_p[i].time - 1.1f) / 0.4f));
                        if (_p[i].time > 1.55f) { _p[i].state = 2; _p[i].t.gameObject.SetActive(false); }
                        break;
                    case 3:
                        _p[i].time += dt;
                        float k = Mathf.Clamp01((_p[i].time - _p[i].delay) / 0.45f), e = ZMath.Smooth(k);
                        Vector3 home = transform.TransformPoint(_p[i].home);
                        Quaternion hr = transform.rotation * _p[i].homeRot;
                        _p[i].t.SetPositionAndRotation(Vector3.Lerp(_p[i].from, home, e) + Vector3.up * (Mathf.Sin(Mathf.PI * e) * 0.7f), Quaternion.Slerp(_p[i].fromRot, hr, e));
                        if (k >= 1f)
                        {
                            Home(i);
                            _p[i].tilt.Reset(); _p[i].roll.Reset();
                            _p[i].tilt.Kick(180f);
                            ZAudio.Play("plank", home, 0.5f, Random.Range(0.95f, 1.2f));
                            ZFx.Puff(home + Vector3.up * 0.1f, new Color(0.9f, 0.85f, 0.95f), 2, 0.05f, 0.4f);
                        }
                        break;
                }
            }
        }
    }
}
