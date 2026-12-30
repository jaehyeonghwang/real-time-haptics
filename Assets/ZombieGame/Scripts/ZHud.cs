using TMPro;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// What the player reads while fighting: a small shelf with hearts, score and round that slides along the inside of the
    /// fence after the view, big words in front, arrows at the edge of the view towards zombies that are not in it.
    /// </summary>
    [DefaultExecutionOrder(40)]
    public class ZHud : MonoBehaviour
    {
        public ZGame game;
        public ZRig rig;

        [Header("Shelf")]
        public Transform shelf;
        public Transform[] hearts;
        public TextMeshPro scoreText, waveText, leftText;
        [Tooltip("Distance and height of the shelf, m.")] public float shelfRadius = 0.95f;
        public float shelfDrop = 0.62f;

        [Header("Words")]
        public TextMeshPro words;

        [Header("Edge")]
        public Transform arrowLeft;
        public Transform arrowRight;
        public Renderer vignette;

        float _yaw, _wordsAge = 10f, _wordsLife = 1f, _wordsSize = 1f, _hurt, _arrowL, _arrowR, _scorePop;
        bool _shown;
        readonly float[] _heartScale = new float[8];
        readonly float[] _heartGoal = new float[8];
        MaterialPropertyBlock _mpb;
        static readonly int ColorId = Shader.PropertyToID("_Color");

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            words.gameObject.SetActive(false);
            for (int i = 0; i < _heartScale.Length; i++) _heartScale[i] = _heartGoal[i] = 1f;
        }

        public void Show(bool on)
        {
            _shown = on;
            shelf.gameObject.SetActive(on);
            if (on) _yaw = rig.head.transform.eulerAngles.y;
        }

        public void Refresh()
        {
            scoreText.text = game.Score.ToString();
            waveText.text = $"라운드 {game.WaveIndex + 1}/{game.waves.Count}";
            for (int i = 0; i < hearts.Length; i++) _heartGoal[i] = i < game.Hearts ? 1f : 0.35f;
            _scorePop = 1f;
        }

        public void HeartLost() { _hurt = 1f; Refresh(); }

        public void HeartBack()
        {
            Refresh();
            ZFx.Hearts(shelf.position + Vector3.up * 0.1f, 4);
            ZAudio.Play("blip", shelf.position, 0.6f, 1.4f, 0.15f, 0.3f);
        }

        public void Announce(string s, float seconds, float size = 1f)
        {
            words.text = s;
            _wordsAge = 0f; _wordsLife = seconds; _wordsSize = size;
            words.gameObject.SetActive(true);
            PlaceWords(1f);
        }

        void PlaceWords(float follow)
        {
            var h = rig.head.transform;
            Vector3 f = ZMath.Flat(h.forward);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            Vector3 goal = h.position + f.normalized * 5.2f + Vector3.up * 0.75f;
            words.transform.position = follow >= 1f ? goal : Vector3.Lerp(words.transform.position, goal, follow);
            words.transform.rotation = Quaternion.LookRotation(words.transform.position - h.position);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            var h = rig.head.transform;

            if (words.gameObject.activeSelf)
            {
                _wordsAge += dt;
                if (_wordsAge > _wordsLife) words.gameObject.SetActive(false);
                else
                {
                    PlaceWords(1f - Mathf.Exp(-3f * dt));
                    float outK = Mathf.Clamp01((_wordsLife - _wordsAge) / 0.2f);
                    words.transform.localScale = Vector3.one * Mathf.Max(0.001f, _wordsSize * ZMath.PopIn(_wordsAge / 0.28f) * outK);
                }
            }

            if (_shown)
            {
                // follows the view only when it has left a 28 degree window: it does not swim with every small move
                Vector3 f = ZMath.Flat(h.forward);
                if (f.sqrMagnitude > 0.02f)
                {
                    float yaw = Quaternion.LookRotation(f).eulerAngles.y, d = Mathf.DeltaAngle(_yaw, yaw);
                    if (Mathf.Abs(d) > 28f) _yaw += (d - Mathf.Sign(d) * 28f) * (1f - Mathf.Exp(-7f * dt));
                }
                Vector3 at = ZMath.Flat(h.position) + Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward * shelfRadius;
                at.y = Mathf.Max(0.55f, h.position.y - shelfDrop);
                shelf.position = at;
                shelf.rotation = Quaternion.LookRotation(at - h.position);
                _scorePop = Mathf.MoveTowards(_scorePop, 0f, dt / 0.25f);
                scoreText.transform.localScale = Vector3.one * (1f + 0.25f * _scorePop * _scorePop);
                leftText.text = game.Now == ZGame.Phase.Wave ? $"남은 좀비 {game.Left}" : game.Now == ZGame.Phase.Break ? "울타리 고치는 중" : "준비";
                for (int i = 0; i < hearts.Length; i++)
                {
                    _heartScale[i] = Mathf.Lerp(_heartScale[i], _heartGoal[i], 1f - Mathf.Exp(-9f * dt));
                    float beat = i < game.Hearts && game.Hearts <= 2 ? 1f + 0.12f * Mathf.Max(0f, Mathf.Sin(Time.time * 8f)) : 1f;
                    hearts[i].localScale = Vector3.one * (_heartScale[i] * beat);
                }
            }

            // zombies that are close but out of the view
            float left = 0f, right = 0f;
            if (_shown && game.Now == ZGame.Phase.Wave)
                foreach (var z in game.Zombies)
                {
                    if (!z.Alive || (!z.Threat && z.DistanceToPlayer > 4.6f)) continue;
                    float a = ZMath.Yaw(h.forward, z.transform.position - h.position);
                    if (Mathf.Abs(a) < 42f) continue;
                    float u = z.Threat ? 1f : 0.55f;
                    if (a < 0f) left = Mathf.Max(left, u); else right = Mathf.Max(right, u);
                }
            Arrow(arrowLeft, ref _arrowL, left, -1f, dt);
            Arrow(arrowRight, ref _arrowR, right, 1f, dt);

            _hurt = Mathf.MoveTowards(_hurt, 0f, dt / 0.7f);
            bool low = _shown && game.Hearts == 1 && game.Now == ZGame.Phase.Wave;
            float v = Mathf.Max(_hurt, low ? 0.22f + 0.1f * Mathf.Sin(Time.time * 5f) : 0f);
            vignette.enabled = v > 0.01f;
            if (v > 0.01f) { _mpb.SetColor(ColorId, new Color(1f, 0.25f, 0.35f, v)); vignette.SetPropertyBlock(_mpb); }
        }

        void Arrow(Transform t, ref float level, float goal, float side, float dt)
        {
            level = Mathf.MoveTowards(level, goal, dt / 0.2f);
            bool on = level > 0.02f;
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            if (!on) return;
            float push = 1f + 0.06f * Mathf.Sin(Time.time * (level > 0.7f ? 14f : 7f));
            t.localPosition = new Vector3(side * 0.66f * push, 0.03f, 1f);
            t.localScale = Vector3.one * (0.6f + 0.4f * level);
        }
    }
}
