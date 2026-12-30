using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ZombieGame
{
    /// <summary>Rules: title, six waves, breaks between them, hearts, score, the end.</summary>
    [DefaultExecutionOrder(-30)]
    public class ZGame : MonoBehaviour
    {
        public enum Phase { Title, Ready, Wave, Break, Over, Won }

        [Serializable]
        public class Wave
        {
            public int normal = 6, kid, pumpkin, big;
            [Tooltip("Most zombies at the same time.")] public int together = 5;
            [Tooltip("Seconds between two graves opening.")] public float gap = 2.2f;
            public float speed = 1f;
            [Tooltip("Chance of a grave beside / behind the player.")] [Range(0f, 1f)] public float side = 0.3f, back;
            public int Count => normal + kid + pumpkin + big;
        }

        public static ZGame I { get; private set; }

        public ZLibrary lib;
        public ZRig rig;
        public ZGuns guns;
        public ZHud hud;
        public ZBoard board;
        public ZHaptics haptics;
        [Tooltip("Where zombies climb out; forward = towards the player.")] public Transform[] graves;
        public ZPanel[] panels;
        public ZPumpkin[] pumpkins;
        [Tooltip("Round obstacles on the ground: x, z, radius.")] public Vector3[] obstacles = new Vector3[0];
        public int startHearts = 5;
        public float breakSeconds = 7f;
        [Tooltip("Rounds for the machine gun at every break.")] public int roundsPerBreak = 80;

        public List<Wave> waves = new List<Wave>
        {
            new Wave { normal = 6, together = 4, gap = 2.4f, speed = 0.95f, side = 0.15f, back = 0f },
            new Wave { normal = 7, kid = 3, together = 5, gap = 2.1f, speed = 1f, side = 0.35f, back = 0f },
            new Wave { normal = 7, kid = 4, pumpkin = 2, together = 6, gap = 1.9f, speed = 1.05f, side = 0.35f, back = 0.15f },
            new Wave { normal = 8, kid = 4, pumpkin = 3, big = 1, together = 7, gap = 1.8f, speed = 1.1f, side = 0.35f, back = 0.2f },
            new Wave { normal = 8, kid = 6, pumpkin = 4, big = 2, together = 8, gap = 1.6f, speed = 1.15f, side = 0.35f, back = 0.22f },
            new Wave { normal = 9, kid = 7, pumpkin = 5, big = 3, together = 9, gap = 1.5f, speed = 1.2f, side = 0.35f, back = 0.25f },
        };

        public Phase Now { get; private set; } = Phase.Title;
        public int WaveIndex { get; private set; }
        public int Hearts { get; private set; }
        public int Score { get; private set; }
        public int Best { get; private set; }
        public int Kills { get; private set; }
        public int Combo { get; private set; }
        public int BestCombo { get; private set; }
        public IReadOnlyList<ZZombie> Zombies => _alive;
        public int Left => _queue.Count + _alive.Count;
        /// <summary>Feet of the player.</summary>
        public Vector3 PlayerSpot => ZMath.Flat(rig.head.transform.position);

        public event Action<ZZombie> Killed;
        public event Action Hurt;

        /// <summary>The player cannot lose hearts (pictures and measurements).</summary>
        [NonSerialized] public bool immortal;
        /// <summary>Nothing spawns by itself (pictures and measurements).</summary>
        [NonSerialized] public bool staged;

        readonly List<ZZombie> _alive = new List<ZZombie>();
        readonly List<ZZombie> _pool = new List<ZZombie>();
        readonly List<ZombieKind> _queue = new List<ZombieKind>();
        readonly List<int> _lastGraves = new List<int>();
        float _t, _spawn, _comboTime, _safeUntil;
        bool _warnedBack;

        void Awake()
        {
            I = this;
            Best = PlayerPrefs.GetInt("ZombieGame.Best", 0);
            Hearts = startHearts;
        }

        void Start()
        {
            // a few of every kind in advance, so nothing is created in the first fight
            foreach (ZombieKind k in Enum.GetValues(typeof(ZombieKind)))
                foreach (var prefab in lib.Variants(k))
                    for (int i = 0; i < (k == ZombieKind.Normal ? 3 : 2); i++) Make(prefab);
            ZAudio.I?.MusicLevel(1f);
            hud.Show(false);
            board.Title(Best);
        }

        void OnDestroy() { if (I == this) I = null; }

        ZZombie Make(ZZombie prefab)
        {
            var z = Instantiate(prefab, transform);
            z.name = prefab.name;
            z.gameObject.SetActive(false);
            _pool.Add(z);
            return z;
        }

        ZZombie Take(ZombieKind kind)
        {
            var v = lib.Variants(kind);
            var prefab = v[Random.Range(0, v.Length)];
            foreach (var z in _pool) if (z.name == prefab.name && z.Now == ZZombie.State.Off) return z;
            return Make(prefab);
        }

        // ---- flow -------------------------------------------------------------------------------------------------------

        public void StartGame()
        {
            foreach (var z in _pool) z.Remove();
            _alive.Clear();
            _queue.Clear();
            foreach (var p in panels) p.Repair(false);
            foreach (var p in pumpkins) p.GrowBack();
            Hearts = startHearts;
            Score = Kills = Combo = BestCombo = 0;
            WaveIndex = 0;
            guns.ResetForGame();
            board.Hide();
            hud.Show(true);
            hud.Refresh();
            ZAudio.Play2D("start", 0.8f);
            Begin(Phase.Ready);
        }

        void Begin(Phase p)
        {
            Now = p;
            _t = 0f;
            switch (p)
            {
                case Phase.Ready:
                    hud.Announce(WaveIndex == waves.Count - 1 ? "마지막 라운드!" : $"라운드 {WaveIndex + 1}", 1.9f);
                    ZAudio.Play2D("wave", 0.9f);
                    ZAudio.I?.MusicLevel(0.45f);
                    break;
                case Phase.Wave:
                    Fill(waves[WaveIndex]);
                    _spawn = 0f;
                    break;
                case Phase.Break:
                    hud.Announce("막아냈다!", 1.8f);
                    ZAudio.Play2D("clear", 0.9f);
                    ZAudio.I?.MusicLevel(0.8f);
                    foreach (var q in panels) q.Repair(true);
                    foreach (var q in pumpkins) q.GrowBack();
                    guns.machineGun.AddRounds(roundsPerBreak);
                    if (Hearts < startHearts) { Hearts++; hud.HeartBack(); }
                    ZFx.Confetti(PlayerSpot + rig.head.transform.forward * 2.2f + Vector3.up * 1.2f, 40);
                    hud.Refresh();
                    break;
                case Phase.Over:
                case Phase.Won:
                    if (Score > Best)
                    {
                        Best = Score;
                        if (!rig.scripted) { PlayerPrefs.SetInt("ZombieGame.Best", Best); PlayerPrefs.Save(); } // not the bot's
                    }
                    hud.Show(false);
                    board.Result(p == Phase.Won, this);
                    ZAudio.Play2D(p == Phase.Won ? "win" : "over", 1f);
                    ZAudio.I?.MusicLevel(1f);
                    if (p == Phase.Won) for (int i = 0; i < 4; i++) ZFx.Confetti(PlayerSpot + Quaternion.Euler(0f, i * 90f + 45f, 0f) * new Vector3(0f, 1.6f, 2.4f), 60);
                    else foreach (var z in _alive) if (z.Alive) ZFx.Hearts(z.head.position + Vector3.up * 0.3f, 2);
                    break;
            }
        }

        void Fill(Wave w)
        {
            _queue.Clear();
            _warnedBack = false;
            void Add(ZombieKind k, int n) { for (int i = 0; i < n; i++) _queue.Add(k); }
            Add(ZombieKind.Normal, w.normal); Add(ZombieKind.Kid, w.kid); Add(ZombieKind.Pumpkin, w.pumpkin);
            for (int i = _queue.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (_queue[i], _queue[j]) = (_queue[j], _queue[i]); }
            // the big ones come in the second half
            for (int i = 0; i < w.big; i++) _queue.Insert(Mathf.Min(_queue.Count, _queue.Count / 2 + Random.Range(1, 2 + _queue.Count / 2)), ZombieKind.Big);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _t += dt;
            if (Combo > 0 && Time.time > _comboTime) Combo = 0;
            for (int i = _alive.Count - 1; i >= 0; i--) if (_alive[i].Now == ZZombie.State.Off) _alive.RemoveAt(i);
            if (rig.FeelDown) ToggleFeel();
            if (rig.LensViewDown) haptics.showViews = !haptics.showViews;

            switch (Now)
            {
                case Phase.Title:
                    if (_t > 0.4f && rig.FireDown) { Hand(); StartGame(); }
                    break;
                case Phase.Ready:
                    if (_t > 2.2f) Begin(Phase.Wave);
                    break;
                case Phase.Wave:
                    if (staged) break;
                    Spawn(dt);
                    if (_queue.Count == 0 && !AnyAlive()) Begin(WaveIndex >= waves.Count - 1 ? Phase.Won : Phase.Break);
                    break;
                case Phase.Break:
                    if (_t > breakSeconds) { WaveIndex++; hud.Refresh(); Begin(Phase.Ready); }
                    break;
                case Phase.Over:
                case Phase.Won:
                    if (_t > 2.2f && rig.FireDown) { Hand(); StartGame(); }
                    break;
            }
        }

        /// <summary>The hand that pulled the trigger holds the gun; the player stands in the middle.</summary>
        void Hand()
        {
            rig.SetGunHand(rig.FireHand);
            rig.Recentre(false);
        }

        bool AnyAlive() { foreach (var z in _alive) if (z.Alive) return true; return false; }
        int AliveCount() { int n = 0; foreach (var z in _alive) if (z.Alive) n++; return n; }

        // ---- zombies -----------------------------------------------------------------------------------------------------

        void Spawn(float dt)
        {
            var w = waves[WaveIndex];
            _spawn -= dt;
            if (_queue.Count == 0 || _spawn > 0f || AliveCount() >= w.together) return;
            _spawn = w.gap * Random.Range(0.75f, 1.25f);
            var kind = _queue[0];
            _queue.RemoveAt(0);
            float r = Random.value;
            int sector = r < w.back && Behind() < 2 ? 2 : r < w.back + w.side ? 1 : 0;
            SpawnAt(kind, PickGrave(sector), w.speed);
        }

        int Behind()
        {
            int n = 0;
            foreach (var z in _alive) if (z.Alive && z.transform.position.z < -1f) n++;
            return n;
        }

        /// <summary>0 = in front, 1 = beside, 2 = behind (the front is the front of the graveyard).</summary>
        int PickGrave(int sector)
        {
            var c = new List<int>();
            for (int pass = 0; pass < 2 && c.Count == 0; pass++)
                for (int i = 0; i < graves.Length; i++)
                {
                    float a = Mathf.Abs(ZMath.Yaw(Vector3.forward, graves[i].position));
                    int s = a < 58f ? 0 : a < 122f ? 1 : 2;
                    if (s == sector && (pass > 0 || !_lastGraves.Contains(i))) c.Add(i);
                }
            int g = c.Count > 0 ? c[Random.Range(0, c.Count)] : Random.Range(0, graves.Length);
            _lastGraves.Add(g);
            if (_lastGraves.Count > 3) _lastGraves.RemoveAt(0);
            return g;
        }

        public ZZombie SpawnAt(ZombieKind kind, int grave, float speed)
        {
            var g = graves[grave];
            // the nearest panel that still has a free place
            ZPanel best = null;
            float bestCost = float.MaxValue;
            foreach (var p in panels)
            {
                float cost = Vector3.Angle(ZMath.Flat(p.transform.position), ZMath.Flat(g.position)) + p.Guests * 34f + (p.Broken ? 18f : 0f);
                if (cost < bestCost) { bestCost = cost; best = p; }
            }
            var z = Take(kind);
            z.Spawn(this, g, best, speed);
            _alive.Add(z);
            if (g.position.z < -3f && !_warnedBack) { _warnedBack = true; hud.Announce("뒤에서도 온다!", 1.4f, 0.75f); }
            return z;
        }

        public void OnKilled(ZZombie z, Vector3 at, bool headHit, bool blast)
        {
            Kills++;
            Combo++;
            _comboTime = Time.time + 2.2f;
            BestCombo = Mathf.Max(BestCombo, Combo);
            int points = z.score * (headHit ? 2 : 1) + (Combo >= 3 ? 5 * (Combo - 2) : 0);
            Score += points;
            ZFx.Text(at + Vector3.up * 0.45f, headHit ? $"머리! +{points}" : $"+{points}", headHit ? new Color(1f, 0.92f, 0.4f) : Color.white, headHit ? 1.1f : 0.9f);
            if (Combo >= 3) ZFx.Text(at + Vector3.up * 0.8f, $"{Combo} 연속!", new Color(1f, 0.6f, 0.85f), 0.85f, 1.1f);
            ZAudio.Play("blip", at, 0.55f, 0.9f + 0.06f * Mathf.Min(Combo, 9), 0f, 0.4f);
            if (headHit) ZAudio.Play("headshot", at, 0.6f);
            if (guns.machineGun.Reserve < 60 && Random.value < 0.3f)
            {
                guns.machineGun.AddRounds(10);
                ZFx.Text(at + Vector3.up * 0.2f, "총알 +10", new Color(0.6f, 1f, 0.75f), 0.75f, 1.2f);
                ZAudio.Play("magin", at, 0.5f, 1.3f);
            }
            hud.Refresh();
            Killed?.Invoke(z);
        }

        public void OnPanelBroken(ZPanel p)
        {
            if (hud != null) hud.Announce("울타리가 부서졌다!", 1.4f, 0.75f);
        }

        /// <summary>A pumpkin went off.</summary>
        public void Blast(Vector3 at, float radius)
        {
            for (int i = _alive.Count - 1; i >= 0; i--)
            {
                var z = _alive[i];
                if (!z.Alive) continue;
                Vector3 d = z.transform.position - at;
                float m = ZMath.Flat(d).magnitude;
                if (m > radius) continue;
                z.Hit(Mathf.Lerp(12f, 4f, m / radius), z.torso.position, ZMath.Flat(d).normalized + Vector3.up * 0.3f, false, true);
            }
            foreach (var p in pumpkins)
                if (p.Ready && ZMath.Flat(p.transform.position - at).magnitude < radius && (p.transform.position - at).sqrMagnitude > 0.2f) p.Hit(p.transform.position + Vector3.up * 0.2f);
        }

        public void PlayerHurt(ZZombie by)
        {
            if (Time.time < _safeUntil || Now != Phase.Wave) return;
            _safeUntil = Time.time + 1.4f;
            if (!immortal) Hearts--;
            ZAudio.Play("bonk", rig.head.transform.position + ZMath.Flat(by.transform.position - PlayerSpot).normalized * 0.4f, 1f);
            ZFx.Stars(by.transform.position + Vector3.up * 0.9f - ZMath.Flat(by.transform.position - PlayerSpot) * 0.4f, 5, 1.6f, 0.06f);
            hud.HeartLost();
            Hurt?.Invoke();
            if (Hearts <= 0) Begin(Phase.Over);
        }

        void ToggleFeel()
        {
            haptics.mode = (FeelMode)(((int)haptics.mode + 1) % 3);
            ZAudio.Play2D("toggle", 0.8f, haptics.mode == FeelMode.Off ? 0.8f : 1.1f);
            hud.Announce(haptics.mode switch
            {
                FeelMode.VisibleOnly => "진동: 보이는 것만",
                FeelMode.Everything => "진동: 안 보여도 전부",
                _ => "진동: 끔",
            }, 1.6f, 0.7f);
        }
    }
}
