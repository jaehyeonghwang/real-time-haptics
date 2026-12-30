using System.Collections.Generic;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>Sounds by name ("groan", "wood" ...), placed in the scene so the player hears where a zombie is.</summary>
    public class ZAudio : MonoBehaviour
    {
        public static ZAudio I { get; private set; }

        public ZLibrary lib;
        public AudioSource music, night;
        [Range(0f, 1f)] public float musicVolume = 0.32f;
        [Range(4, 48)] public int voices = 28;

        readonly Dictionary<string, ZBank> _banks = new Dictionary<string, ZBank>();
        readonly Dictionary<string, int> _last = new Dictionary<string, int>();
        AudioSource[] _pool;
        double[] _until;
        float _musicGoal = 1f, _musicLevel, _nextOwl = 9f;

        void Awake()
        {
            I = this;
            foreach (var b in lib.sounds) _banks[b.name] = b;
            _pool = new AudioSource[voices];
            _until = new double[voices];
            for (int i = 0; i < voices; i++)
            {
                var go = new GameObject("Voice " + i);
                go.transform.SetParent(transform, false);
                var a = go.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.dopplerLevel = 0f;
                a.rolloffMode = AudioRolloffMode.Logarithmic;
                a.minDistance = 1.6f;
                a.maxDistance = 40f;
                a.spread = 25f;
                _pool[i] = a;
            }
        }

        void OnDestroy() { if (I == this) I = null; }

        void Update()
        {
            _musicLevel = Mathf.MoveTowards(_musicLevel, _musicGoal, Time.unscaledDeltaTime * 0.8f);
            if (music != null) music.volume = musicVolume * _musicLevel;
            if ((_nextOwl -= Time.deltaTime) < 0f)
            {
                _nextOwl = Random.Range(16f, 34f);
                float a = Random.Range(0f, 360f);
                Play("owl", Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 3f, 13f), 0.8f, Random.Range(0.94f, 1.06f));
            }
        }

        /// <summary>1 = title, less while fighting.</summary>
        public void MusicLevel(float level) => _musicGoal = level;

        /// <summary>Plays one clip of the bank, never the same one twice in a row. Negative <paramref name="spatial"/>: 1.</summary>
        public static void Play(string bank, Vector3 at, float volume = 1f, float pitch = 1f, float delay = 0f, float spatial = 1f)
        {
            if (I != null) I.PlayNow(bank, at, volume, pitch, delay, spatial);
        }

        /// <summary>Not placed in the scene (menus, jingles).</summary>
        public static void Play2D(string bank, float volume = 1f, float pitch = 1f, float delay = 0f) =>
            Play(bank, Vector3.zero, volume, pitch, delay, 0f);

        void PlayNow(string bank, Vector3 at, float volume, float pitch, float delay, float spatial)
        {
            if (!_banks.TryGetValue(bank, out var b) || b.clips == null || b.clips.Length == 0) return;
            int k = b.clips.Length == 1 ? 0 : Random.Range(0, b.clips.Length);
            if (b.clips.Length > 1 && _last.TryGetValue(bank, out int last) && k == last) k = (k + 1) % b.clips.Length;
            _last[bank] = k;
            var clip = b.clips[k];
            if (clip == null) return;

            double now = Time.unscaledTimeAsDouble;
            int best = 0;
            for (int i = 0; i < _pool.Length; i++)
            {
                if (_until[i] <= now) { best = i; break; }
                if (_until[i] < _until[best]) best = i;
            }
            var a = _pool[best];
            a.Stop();
            a.transform.position = at;
            a.clip = clip;
            a.volume = Mathf.Clamp01(b.volume * volume);
            a.pitch = pitch;
            a.spatialBlend = spatial;
            _until[best] = now + delay + clip.length / Mathf.Max(0.1f, pitch);
            if (delay > 0f) a.PlayDelayed(delay); else a.Play();
        }
    }
}
