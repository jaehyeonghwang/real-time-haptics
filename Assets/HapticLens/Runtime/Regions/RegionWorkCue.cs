using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Work / rest cue of the region scenes: tells the participant when to use the tool and when to stop. Each
    /// background loop is cut into blocksPerLoop blocks that alternate work and rest, and the next loop runs the
    /// complement, so over two loops every background event happens once while the participant works and once while
    /// they rest (the conditions differ most while the hands rest: the environment then reaches the hands; while a
    /// tool runs it masks the environment on that hand).
    /// The rest blocks are enforced: <see cref="RegionGrabbable.Trigger"/> is 0 while Phase is 0, so the tools stop
    /// by themselves and the participant is only asked to keep working. Optional cues (off by default): a short tone at
    /// every switch (two short high beeps = work, one long low beep = rest) and a small "작업 / 대기" text low in the
    /// view, on the UI layer, which the lens never sees. Pulling the trigger during rest flashes a red "대기 구간" straight
    /// ahead for flashSec, and each rest block is
    /// announced there for switchSec: "대기 구간 시작" (red) when it starts, "대기 구간 종료" (green) when it ends. <see cref="Phase"/> is logged by <see cref="RegionHapticsController"/>.
    /// </summary>
    public class RegionWorkCue : MonoBehaviour
    {
        [Tooltip("Length of the scene's background loop, seconds (railway 30, range 20, workshop 30).")]
        public float loopSec = 30f;
        [Tooltip("Work and rest blocks per loop (even: the loop starts with work, the next loop with rest).")]
        public int blocksPerLoop = 4;
        [Tooltip("Work / rest blocks only in experiment trials (RegionExperiment running); free play keeps the tools on.")]
        public bool onlyInExperiment = true;

        [Header("Tone")]
        public bool beep = false;
        [Range(0f, 1f)] public float volume = 0.5f;
        [Tooltip("Work: two short beeps at this pitch, Hz.")]
        public float workHz = 1200f;
        [Tooltip("Rest: one long beep at this pitch, Hz.")]
        public float restHz = 500f;

        [Header("Text (off: tone only)")]
        public bool showText = false;
        [Tooltip("The text shows this long after a switch, then hides (0 = always shown), seconds.")]
        public float showSec = 2.5f;
        [Tooltip("Where the text sits in front of the head (metres, head frame): low, out of the way.")]
        public Vector3 offset = new Vector3(0f, -0.27f, 0.5f);

        [Header("Pull during rest")]
        [Tooltip("Pulling the trigger of a held tool during a rest block flashes a red \"대기 구간\" straight ahead.")]
        public bool flashOnPull = true;
        [Tooltip("How long the flash shows, seconds.")]
        public float flashSec = 0.5f;
        public Vector3 flashOffset = new Vector3(0f, -0.03f, 0.6f);
        [Tooltip("At the start and the end of each rest block \"대기 구간 시작\" / \"대기 구간 종료\" shows this long at the " +
                 "same place, seconds (0 = off).")]
        public float switchSec = 1f;
        public Camera head;

        /// <summary>1 = work, 0 = rest, -1 = no cue in the scene.</summary>
        public static int Phase { get; private set; } = -1;

        TextMesh _text, _flash;
        bool _wasBlocked;
        float _flashUntil = -1f, _switchUntil = -1f;
        string _switchText = "";
        AudioSource _audio;
        AudioClip _workClip, _restClip;
        int _lastPhase = -1;
        bool _shownText;

        void OnEnable() => Phase = -1;

        void OnDisable() => Phase = -1;

        void Start()
        {
            if (beep)
            {
                _audio = gameObject.AddComponent<AudioSource>();
                _audio.playOnAwake = false;
                _audio.spatialBlend = 0f; // in the head, the same in both ears
                _audio.bypassEffects = _audio.bypassListenerEffects = _audio.bypassReverbZones = true;
                _workClip = Tone("Work Cue", workHz, 0.08f, 2, 0.07f);
                _restClip = Tone("Rest Cue", restHz, 0.35f, 1, 0f);
            }
            if (head == null)
            {
                var lens = FindAnyObjectByType<RegionLens>();
                head = lens != null && lens.viewCamera != null ? lens.viewCamera : Camera.main;
            }
            if (head == null) return;
            if (showText) _text = MakeText("[Work Cue]", offset, 0.0022f);
            if (flashOnPull) _flash = MakeText("[Rest Flash]", flashOffset, 0.0026f);
        }

        /// <summary>Head-locked text on the UI layer (never rendered by the region lens), empty at first.</summary>
        TextMesh MakeText(string name, Vector3 at, float size)
        {
            var go = new GameObject(name) { layer = 5 };
            go.transform.SetParent(head.transform, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.LookRotation(at); // faces the eye
            var text = go.AddComponent<TextMesh>();
            var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 64);
            text.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.fontSize = 64;
            text.characterSize = size;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.richText = true;
            text.text = "";
            return text;
        }

        /// <summary>The trigger of a held tool is pulled (as pulled, the tool itself is stopped in rest).</summary>
        static bool Pulled()
        {
            foreach (var h in new[] { HapticHand.Left, HapticHand.Right })
            {
                var t = RegionGrabRegistry.Held(h);
                var g = t != null ? t.GetComponentInParent<RegionGrabbable>() : null;
                if (g != null && g.RawTrigger > 0.5f) return true;
            }
            return false;
        }

        /// <summary>Sine beeps with 5 ms ramps: count beeps of beepSec, gapSec apart.</summary>
        static AudioClip Tone(string name, float hz, float beepSec, int count, float gapSec)
        {
            const int rate = 44100;
            int beepN = Mathf.RoundToInt(beepSec * rate), gapN = Mathf.RoundToInt(gapSec * rate), ramp = rate / 200;
            var data = new float[count * beepN + (count - 1) * gapN];
            for (int k = 0; k < count; k++)
            {
                int start = k * (beepN + gapN);
                for (int i = 0; i < beepN; i++)
                {
                    float env = Mathf.Min(1f, Mathf.Min(i, beepN - 1 - i) / (float)ramp);
                    data[start + i] = env * Mathf.Sin(2f * Mathf.PI * hz * i / rate);
                }
            }
            var clip = AudioClip.Create(name, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Work (1) or rest (0) at scene time t.</summary>
        public int PhaseAt(float t)
        {
            float block = loopSec / Mathf.Max(1, blocksPerLoop);
            int b = Mathf.FloorToInt(t / block), loop = Mathf.FloorToInt(t / loopSec);
            return (b + loop) % 2 == 0 ? 1 : 0;
        }

        void Update()
        {
            if (loopSec <= 0f || (onlyInExperiment && (RegionExperiment.Instance == null || !RegionExperiment.Instance.Running)))
            {
                Phase = -1;
                return;
            }
            float t = Time.timeSinceLevelLoad;
            int phase = PhaseAt(t);
            Phase = phase;
            if (phase != _lastPhase)
            {
                if (_lastPhase >= 0 && switchSec > 0f) // a real switch, not the start of the trial
                {
                    _switchUntil = Time.time + switchSec;
                    _switchText = phase == 0 ? "<color=#ff4040>대기 구간 시작</color>" : "<color=#40e070>대기 구간 종료</color>";
                }
                _lastPhase = phase;
                if (_audio != null) _audio.PlayOneShot(phase == 1 ? _workClip : _restClip, volume);
            }
            if (_flash == null && switchSec > 0f && head != null) _flash = MakeText("[Rest Flash]", flashOffset, 0.0026f);
            if (_flash != null)
            {
                bool blocked = phase == 0 && Pulled();
                if (blocked && !_wasBlocked) _flashUntil = Time.time + flashSec; // on each new pull
                _wasBlocked = blocked;
                string want = Time.time < _switchUntil ? _switchText
                            : Time.time < _flashUntil ? "<color=#ff4040>대기 구간</color>" : "";
                if (_flash.text != want) _flash.text = want;
            }
            if (_text == null) return;
            float block = loopSec / Mathf.Max(1, blocksPerLoop);
            bool show = showSec <= 0f || Mathf.Repeat(t, block) < showSec;
            if (show == _shownText && !show) return;
            _shownText = show;
            _text.text = !show ? "" : phase == 1 ? "<color=#40e070>● 작업</color>" : "<color=#ff5050>● 대기</color>";
        }
    }
}
