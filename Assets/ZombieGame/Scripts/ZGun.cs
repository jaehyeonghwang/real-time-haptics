using TMPro;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// A gun as a toy with moving parts. Everything that moves when it fires (kick, slide, barrels, bolt, hammer,
    /// magazine) starts in the frame of the trigger, because this motion is also what the hand feels.
    /// </summary>
    public class ZGun : MonoBehaviour
    {
        public GunKind kind;

        [Header("Shooting")]
        public bool automatic;
        public float interval = 0.14f;
        public int magazineSize = 12;
        [Tooltip("Rounds besides the magazine at the start; -1 = endless.")] public int startReserve = -1;
        public float damage = 2f;
        public float headFactor = 2f;
        public float spreadDegrees = 0.15f;
        public float reloadSeconds = 0.8f;

        [Header("Kick")]
        public float kickBack = 3.2f;
        public float kickUp = 900f;
        public float kickSide = 60f;
        public float kickHz = 6.5f;
        [Range(0.05f, 0.95f)] public float kickDamping = 0.42f;

        [Header("Parts (all under the recoil root)")]
        public Transform recoil;
        [Tooltip("Pistol: the slide. Machine gun: the bolt handles.")] public Transform slide;
        public float slideTravel = 0.032f;
        [Tooltip("Machine gun: the two barrels kick back in turn.")] public Transform[] barrels = new Transform[0];
        public float barrelTravel = 0.03f;
        public Transform hammer, trigger, magazine;
        public Transform[] muzzles = new Transform[0];
        public Transform ejection;
        public Transform charmHook, charm;
        public float charmLength = 0.035f;
        public TextMeshPro counter;
        public ZHapticSource source;
        [Tooltip("Times of the slide: back, held back, forward, s.")] public Vector3 slideTimes = new Vector3(0.012f, 0.026f, 0.05f);

        public int Loaded { get; private set; }
        public int Reserve { get; private set; }
        public bool Reloading => _reload > 0f;
        public float Cooldown { get; private set; }
        public int ShotIndex { get; private set; }

        float _age = 10f, _reload, _show = 1f, _showGoal = 1f;
        bool _half, _racked;
        ZSpring _back, _up, _side, _roll;
        Vector3 _slide0, _mag0, _charmPos, _charmVel;
        Vector3[] _barrel0;
        Quaternion _hammer0, _trigger0;
        Vector3 _scale0 = Vector3.one;

        void Awake()
        {
            _scale0 = transform.localScale;
            if (slide != null) _slide0 = slide.localPosition;
            if (magazine != null) _mag0 = magazine.localPosition;
            if (hammer != null) _hammer0 = hammer.localRotation;
            if (trigger != null) _trigger0 = trigger.localRotation;
            _barrel0 = new Vector3[barrels.Length];
            for (int i = 0; i < barrels.Length; i++) _barrel0[i] = barrels[i].localPosition;
            Refill();
        }

        public void Refill()
        {
            Loaded = magazineSize;
            Reserve = startReserve;
            _reload = 0f;
            Count();
        }

        public void AddRounds(int n)
        {
            if (Reserve >= 0) Reserve = Mathf.Min(Reserve + n, 360);
            Count();
        }

        /// <summary>Which muzzle fires next.</summary>
        public Transform Muzzle => muzzles[ShotIndex % muzzles.Length];

        public void Show(bool on)
        {
            _showGoal = on ? 1f : 0f;
            if (on) { gameObject.SetActive(true); _show = Mathf.Min(_show, 0.02f); _roll.Kick(500f); }
            else if (!isActiveAndEnabled) _show = 0f;
            if (!on) _reload = 0f;
        }

        public bool Ready => _showGoal > 0.5f && _show > 0.6f && !Reloading && Cooldown <= 0f;

        /// <summary>One shot. The parts have already moved when this frame is drawn.</summary>
        public void Kick()
        {
            Loaded--;
            ShotIndex++;
            Cooldown = interval;
            _age = 0f;
            _back.Kick(-kickBack);
            _up.Kick(-kickUp);
            _side.Kick(Random.Range(-1f, 1f) * kickSide);
            _roll.Kick((ShotIndex % 2 == 0 ? 1f : -1f) * kickSide * 1.6f);
            _charmVel += -transform.forward * 0.9f + transform.up * 0.7f;
            Count();
        }

        public bool StartReload()
        {
            if (Reloading || Loaded >= magazineSize || Reserve == 0) return false;
            _reload = reloadSeconds;
            _half = _racked = false;
            ZAudio.Play("magout", transform.position, 0.7f);
            return true;
        }

        void Count()
        {
            if (counter == null) return;
            counter.text = Reloading ? "장전 중" : Reserve < 0 ? $"{Loaded}" : $"{Loaded}<size=55%> / {Reserve}</size>";
            counter.color = Loaded == 0 ? new Color(1f, 0.45f, 0.42f) : Loaded <= magazineSize / 4 ? new Color(1f, 0.82f, 0.4f) : Color.white;
        }

        /// <summary>Share of the way back at <paramref name="t"/> seconds after the shot, with a small bounce at the end.</summary>
        float Stroke(float t)
        {
            float a = slideTimes.x, b = a + slideTimes.y, c = b + slideTimes.z;
            if (t < a) return t / a;
            if (t < b) return 1f;
            if (t < c) { float k = (t - b) / slideTimes.z; return 1f - k * k; }
            float r = (t - c) / 0.03f;
            return r < 1f ? 0.10f * Mathf.Sin(Mathf.PI * r) : 0f;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Cooldown = Mathf.Max(0f, Cooldown - dt);
            _show = Mathf.MoveTowards(_show, _showGoal, dt / (_showGoal > 0.5f ? 0.20f : 0.09f));
            transform.localScale = _scale0 * Mathf.Max(0.001f, _showGoal > 0.5f ? ZMath.PopIn(_show) : _show);
            if (_showGoal < 0.5f && _show <= 0f) { gameObject.SetActive(false); return; }
        }

        /// <summary>Called by <see cref="ZGuns"/> after it handled the trigger, so the kick is in this frame.</summary>
        public void Animate(float dt, bool pulled)
        {
            dt = Mathf.Min(dt, 0.05f);
            // the first step after a shot covers a whole back stroke: no frame is lost
            _age += _age <= 0f ? Mathf.Max(dt, slideTimes.x) : dt;
            _back.Step(0f, kickHz, kickDamping, dt);
            _up.Step(0f, kickHz * 0.85f, kickDamping, dt);
            _side.Step(0f, kickHz * 1.6f, 0.3f, dt);
            _roll.Step(0f, kickHz * 1.8f, 0.3f, dt);

            float tiltX = 0f, tiltZ = 0f, magDown = 0f, rack = 0f;
            if (Reloading)
            {
                _reload -= dt;
                float k = 1f - Mathf.Clamp01(_reload / reloadSeconds);
                float hold = ZMath.Smooth(k / 0.18f) * (1f - ZMath.Smooth((k - 0.8f) / 0.2f));
                tiltX = -16f * hold; tiltZ = 24f * hold;
                magDown = k < 0.45f ? ZMath.Smooth((k - 0.06f) / 0.22f) : 1f - ZMath.Smooth((k - 0.45f) / 0.13f);
                if (!_half && k > 0.57f)
                {
                    _half = true;
                    _up.Kick(-kickUp * 0.45f); _back.Kick(kickBack * 0.35f);
                    ZAudio.Play("magin", transform.position, 0.8f);
                }
                rack = k > 0.74f && k < 0.9f ? Mathf.Sin(Mathf.PI * (k - 0.74f) / 0.16f) : 0f;
                if (!_racked && k > 0.8f) { _racked = true; _back.Kick(kickBack * 0.4f); ZAudio.Play("rack", transform.position, 0.8f); }
                if (_reload <= 0f)
                {
                    int need = magazineSize - Loaded, take = Reserve < 0 ? need : Mathf.Min(need, Reserve);
                    Loaded += take;
                    if (Reserve >= 0) Reserve -= take;
                    _reload = 0f;
                }
                Count();
            }

            recoil.localPosition = new Vector3(0f, 0f, Mathf.Clamp(_back.x, -0.09f, 0.03f));
            recoil.localRotation = Quaternion.Euler(Mathf.Clamp(_up.x, -26f, 8f) + tiltX, Mathf.Clamp(_side.x, -6f, 6f), Mathf.Clamp(_roll.x, -14f, 14f) + tiltZ);

            float stroke = Stroke(_age);
            if (slide != null) slide.localPosition = _slide0 + Vector3.back * (slideTravel * Mathf.Max(stroke, Mathf.Max(rack, Loaded == 0 && !Reloading ? 0.9f : 0f)));
            for (int i = 0; i < barrels.Length; i++)
            {
                bool mine = (ShotIndex - 1) % barrels.Length == i;
                barrels[i].localPosition = _barrel0[i] + Vector3.back * (mine ? barrelTravel * stroke : 0f);
            }
            if (hammer != null) hammer.localRotation = _hammer0 * Quaternion.Euler(stroke > 0.02f ? -42f * stroke : pulled ? 8f : -18f, 0f, 0f);
            if (trigger != null) trigger.localRotation = _trigger0 * Quaternion.Euler(pulled ? 22f : 0f, 0f, 0f);
            if (magazine != null)
            {
                magazine.localPosition = _mag0 + Vector3.down * (0.16f * magDown) + Vector3.up * (0.004f * Mathf.Sin(_age * 95f) * Mathf.Exp(-_age / 0.05f));
                magazine.localScale = Vector3.one * Mathf.Max(0.001f, 1f - 0.9f * ZMath.Smooth((magDown - 0.6f) / 0.4f));
            }
            Charm(dt);
        }

        /// <summary>The little figure on a string.</summary>
        void Charm(float dt)
        {
            if (charm == null || charmHook == null) return;
            Vector3 hook = charmHook.position;
            float len = charmLength * transform.lossyScale.x;
            if ((_charmPos - hook).sqrMagnitude > 1f) { _charmPos = hook + Vector3.down * len; _charmVel = Vector3.zero; }
            Vector3 old = _charmPos;
            _charmVel += Vector3.down * (9.8f * dt);
            _charmVel *= Mathf.Exp(-2.2f * dt);
            _charmPos += _charmVel * dt;
            Vector3 d = _charmPos - hook;
            _charmPos = hook + (d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.down) * len;
            _charmVel = Vector3.ClampMagnitude((_charmPos - old) / Mathf.Max(dt, 1e-4f), 4f);
            Vector3 down = (_charmPos - hook).normalized, fwd = Vector3.Cross(charmHook.right, -down);
            charm.SetPositionAndRotation(hook, fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd, -down) : charmHook.rotation);
        }
    }
}
