using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// Runs the rear pilot, Experiment 1, Experiment 2, or a legacy protocol.
    /// Trials control plate motion, the transmitted vibration and advance cues independently.
    /// Ratings follow each trial, with matched on/off trials defined in EventStudyPlan.
    /// Output (Application.persistentDataPath/HapticLensLogs/event_study/P&lt;nn&gt;_&lt;date&gt;/): session.txt, plan.csv,
    /// trials.csv (one row per trial: factors, timing, gaze check, vibration summary, ratings), blocks.csv (checks),
    /// frames/T&lt;nnn&gt;.csv (every analysis frame of the trial: both phase signals, gates, output, head, hands).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public partial class EventStudyExperiment : MonoBehaviour
    {
        public enum ItemType { Slider, Options }

        // Append only. The scene and saved setups serialize these numbers.
        public enum Mode { Pilot, Study1, Pilot2, Pilot1b, Pilot3, Exp2, Exp1, RearPilot }

        [Serializable]
        public class Item
        {
            public string key;
            public ItemType type;
            [TextArea(2, 3)] public string question;
            public string low, high;
            public string[] options;
            public bool enabled = true;
        }

        [Header("Scene")]
        public EventStudyRig rig;
        public EventStudyHaptics haptics;
        public Material colorMaterial;
        [Tooltip("Front monitor for both experiments. Only experiment 2 shows source icons.")]
        public EventStudyMonitor monitor;

        [Header("Session")]
        public Mode mode = Mode.RearPilot;
        [Tooltip("Pilot 2: the tool's state in every trial (Idle: no motor vibration to mask the impact).")]
        public EventDeviceState pilot2Device = EventDeviceState.Idle;
        public int participant = 1;
        public int firstTrial = 1;
        public bool practice;
        public bool diagnostic = true;
        public bool detection = true;

        [Header("Timing (seconds)")]
        [Tooltip("From the start (hands on the handle, eyes on the gauge) to the cue: the motor settles, the signals warm up.")]
        public float baselineSec = 0.83f;
        public float postSec = 2.5f;
        [Tooltip("External: the dispenser releases this long after the cue (uniform, seeded by participant and trial).")]
        public Vector2 autoDelaySec = new Vector2(1.0f, 1.8f);
        [Tooltip("Self: the cue beeps again if the trigger is not pulled within this time.")]
        public float pressReminderSec = 5f;
        [Tooltip("Hands on the handle and eyes on the gauge this long before a trial starts by itself.")]
        public float holdToStartSec = 0.8f;
        [Tooltip("The cue lamp (Self: yellow, External: blue; Unknown: the start of its random delay) comes exactly cueDelaySec after " +
                 "the last answer (or the block page), whatever the hands and the head do (they are logged). Off = the old way: the " +
                 "trial waits for the hands in place and the eyes on the marker.")]
        public bool fixedCueTiming = true;
        public float cueDelaySec = 5f;
        [Tooltip("Both monitor studies: duration of the ready page before the ring or icon appears.")]
        public float exp2ReadySec = 2f;
        [Tooltip("Both monitor studies: after onset, wait the longest event duration plus this interval for every stimulus.")]
        public float exp2AfterSec = 2f;

        [Header("Questionnaire")]
        public Item[] items = DefaultItems();

        static Item[] DefaultItems() => new[]
        {
            new Item { key = "realism", type = ItemType.Slider,
                question = "방금 상황에서 손에 느껴진 감각은 현실에서 같은 상황을 경험할 때와 얼마나 비슷했습니까?",
                low = "전혀 비슷하지 않음", high = "매우 비슷함" },
            new Item { key = "impact_detected", type = ItemType.Options,
                question = "방금 손에서 순간적인 충격 진동을 느꼈습니까?",
                options = new[] { "예", "아니오" } },
            new Item { key = "awareness", type = ItemType.Options,
                question = "방금 시행에서 구슬이 철판에 부딪힌 것을 알아챘습니까?",
                options = new[] { "알아챘다", "알아채지 못했다" } },
            new Item { key = "attribution", type = ItemType.Options,
                question = "손에 느껴진 진동의 원인은 무엇이라고 생각합니까?",
                options = new[] { "구슬과 철판의 충돌", "전동공구", "잘 모르겠다", "진동을 느끼지 못했다" } },
            new Item { key = "appropriate", type = ItemType.Slider,
                question = "이 상황에서 손에 전달된 진동(또는 진동이 없었던 것)은 적절했습니까?",
                low = "전혀 적절하지 않음", high = "매우 적절함" },
            new Item { key = "distraction", type = ItemType.Slider,
                question = "손의 진동이 거슬리거나 방해가 되었습니까?",
                low = "전혀 아님", high = "매우 그렇다" },
        };
        public Item detectionItem = new Item
        {
            key = "detected", type = ItemType.Options,
            question = "충격이 일어난 순간 손에서 진동을 느꼈습니까?",
            options = new[] { "느꼈다", "느끼지 못했다" },
        };
        public Item[] blockChecks =
        {
            new Item { key = "check_connected", type = ItemType.Options,
                question = "이번 블록에서 철판은 공구 받침이 있는 작업대에 붙어 있었습니까?",
                options = new[] { "작업대에 붙어 있었다", "따로 떨어진 받침대에 있었다" } },
            new Item { key = "check_cause", type = ItemType.Options,
                question = "이번 블록에서 구슬이나 진자를 떨어뜨린 것은 누구였습니까?",
                options = new[] { "내가 트리거로 떨어뜨렸다", "자동 장치가 떨어뜨렸다" } },
        };

        [Header("Output")]
        [Tooltip("Empty = Application.persistentDataPath/HapticLensLogs/event_study")]
        public string folder = "";

        enum State { Setup, Intro, Ready, Running, Rating, Check, Done, Test, Tutorial }
        enum Phase { Wait, Baseline, Cue, Released, Post }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        State _state = State.Setup;
        Phase _phase;
        List<EventTrial> _plan = new List<EventTrial>();
        int _cursor;
        string _dir;
        StreamWriter _trials, _blocks, _frames;
        RegionExperimentScreen _screen;

        // trial
        EventTrial _t;
        DateTime _wallStart;
        double _start, _cueAt = -1, _pressAt = -1, _autoAt = -1, _lastBeep, _readySince = -1, _fixWaitSince = -1;
        bool _motorStarted;
        float _maxAbsYaw, _outPeakEvent, _envAmpPeak, _baselineSum, _gainUsed;
        int _baselineN;
        bool _seenAtImpact, _sawOutOfView, _fixAtImpact;
        bool _impactObserved;
        double _envOnset, _iconSeenSec, _lastIconSample;
        int _clippedFrames, _digitsShown, _digitsInView;
        float _fixWaitTotal;

        // rating
        List<Item> _pages = new List<Item>();
        int _page;
        float _slider = -1f;
        int _option = -1;
        string[] _answers;
        float[] _rts;
        float _pageShownAt;

        // input
        float _armedAt;
        bool _confirmWas = true, _backWas = true, _triggerWas = true;
        int _stickDir;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _stick, _confirm, _back, _leftTrigger, _rightTrigger;
#endif

        // experimenter GUI
        string _pText, _firstText;
        GUIStyle _style, _bold;

        void Awake()
        {
            if (rig == null) rig = FindAnyObjectByType<EventStudyRig>();
            if (haptics == null) haptics = FindAnyObjectByType<EventStudyHaptics>();
            AddMissingItems();
            _screen = new RegionExperimentScreen(transform, colorMaterial, 11);
            _pText = participant.ToString(Inv);
            _firstText = firstTrial.ToString(Inv);
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _stick = new InputAction("Event study stick", InputActionType.Value, expectedControlType: "Vector2");
            _stick.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
            _stick.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
            _confirm = new InputAction("Event study trigger", InputActionType.Button);
            _confirm.AddBinding("<XRController>{RightHand}/{TriggerButton}");
            _confirm.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
            _back = new InputAction("Event study back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
            _leftTrigger = new InputAction("Event study drop button", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");
            _rightTrigger = new InputAction("Event study start", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
            _stick.Enable();
            _confirm.Enable();
            _back.Enable();
            _leftTrigger.Enable();
            _rightTrigger.Enable();
#endif
            if (haptics != null)
            {
                haptics.Sampled += OnSample;
                haptics.gateHand = haptics.gateEnv = 0f;
            }
            DisableLocomotion();
        }

        void OnDestroy()
        {
            HideWorld(false);
            if (_pointer != null) Destroy(_pointer.gameObject);
            if (haptics != null) haptics.Sampled -= OnSample;
            CloseFrames();
            _trials?.Dispose();
            _blocks?.Dispose();
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _stick?.Dispose();
            _confirm?.Dispose();
            _back?.Dispose();
            _leftTrigger?.Dispose();
            _rightTrigger?.Dispose();
#endif
        }

        /// <summary>The participant stays where the scene puts them: no turning, moving, teleporting or jumping.</summary>
        static void DisableLocomotion()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (mb == null) continue;
                string n = mb.GetType().Name;
                if (n.Contains("TurnProvider") || n.Contains("MoveProvider") || n.Contains("TeleportationProvider") || n == "JumpProvider")
                    mb.enabled = false;
            }
        }

        // ------------------------------------------------------------------ session

        List<EventTrial> MakePlan() => mode == Mode.Pilot ? EventStudyPlan.MakePilot(participant, practice)
            : IsExp1 ? EventStudyPlan.MakeExp1(participant, practice, mode == Mode.RearPilot)
            : mode == Mode.Pilot1b ? EventStudyPlan.MakePilot1b(participant, practice)
            : mode == Mode.Pilot3 ? EventStudyPlan.MakePilot3(participant, practice)
            : mode == Mode.Exp2 ? EventStudyPlan.MakeExp2(participant, practice)
            : mode == Mode.Pilot2 ? EventStudyPlan.MakePilot2(participant, practice, pilot2Device)
            : EventStudyPlan.Make(participant, practice, diagnostic, detection);

        static readonly string[] Pilot2Items = { "realism", "awareness", "attribution", "appropriate" };
        static readonly string[] Pilot1bItems = { "realism", "impact_detected" };
        static readonly string[] Exp2Items = { "realism", "impact_detected" };
        static readonly string[] ItemOrder = { "realism", "impact_detected", "awareness", "attribution", "appropriate", "distraction" };

        static int Order(string key)
        {
            int k = Array.IndexOf(ItemOrder, key);
            return k >= 0 ? k : ItemOrder.Length;
        }

        /// <summary>Items asked after a rated trial: pilot 1 realism only; pilot 2 realism, awareness, attribution,
        /// appropriateness; study 1 every enabled item.</summary>
        bool Uses(Item it) => it.enabled && (mode == Mode.Study1 ? it.key != "impact_detected"
                                             : UsesMonitor ? Array.IndexOf(Exp2Items, it.key) >= 0
                                             : it.key == "realism"
                                               || (mode == Mode.Pilot2 && Array.IndexOf(Pilot2Items, it.key) >= 0)
                                               || ((mode == Mode.Pilot1b || mode == Mode.Pilot3) && Array.IndexOf(Pilot1bItems, it.key) >= 0));

        /// <summary>Scenes built before an item existed get it (the serialized list keeps its own items).</summary>
        void AddMissingItems()
        {
            var defaults = DefaultItems();
            var list = new List<Item>(items);
            list.RemoveAll(x => x.key == "source_certainty" || x.key == "temporal_predictability"); // dropped from experiment 2
            foreach (var d in defaults)
            {
                // the pilot 2 measures always use the wording of the design (an older scene may hold other text)
                int k = list.FindIndex(x => x.key == d.key);
                if (k >= 0 && (Array.IndexOf(Pilot2Items, d.key) >= 0 || Array.IndexOf(Pilot1bItems, d.key) >= 0 || Array.IndexOf(Exp2Items, d.key) >= 0))
                {
                    d.enabled = list[k].enabled;
                    list[k] = d;
                }
            }
            foreach (var d in defaults)
                if (list.FindIndex(x => x.key == d.key) < 0) list.Insert(Mathf.Min(Array.IndexOf(defaults, d), list.Count), d);
            // the pilot 2 items in the order of the design: realism, awareness, attribution, appropriateness
            var sorted = new List<Item>(list);
            list.Sort((a, b) => Order(a.key) != Order(b.key) ? Order(a.key).CompareTo(Order(b.key)) : sorted.IndexOf(a).CompareTo(sorted.IndexOf(b)));
            items = list.ToArray();
        }


        bool IsExp1 => mode == Mode.Exp1 || mode == Mode.RearPilot;
        bool UsesMonitor => IsExp1 || mode == Mode.Exp2;
        bool CurrentStudy => UsesMonitor || mode == Mode.Pilot3;
        string DesignVersion => mode == Mode.RearPilot ? "E1v3-rear" : mode == Mode.Exp1 ? "E1v3"
            : mode == Mode.Pilot3 ? "E1v2" : mode == Mode.Exp2 ? "E2v2" : "legacy";
        int Group => CurrentStudy ? EventStudyPlan.StudyGroup(participant, mode == Mode.Exp2 || mode == Mode.RearPilot)
                                  : EventStudyPlan.Group(participant);

        string SetupError()
        {
            if (rig == null || haptics == null || haptics.handView == null || haptics.eventView == null)
                return "Missing event rig or haptic camera.";
            if (!string.IsNullOrEmpty(haptics.LastError)) return haptics.LastError;
            if (CurrentStudy && haptics.analysis.algorithm != MotionAlgorithm.AccelerationPhase)
                return "Experiments 1 and 2 use AccelerationPhase.";
            if (CurrentStudy && (rig.plate == null || rig.plate.gameObject.layer != EventStudyRig.PlateLayer))
                return "Update the EventStudy scene. The plate must be isolated on layer 28.";
            if (UsesMonitor && (monitor == null || monitor.icon == null || monitor.countAnchor == null))
                return "This study needs the front monitor, icon and countdown.";
            if (mode == Mode.Exp1 && (rig.triggerDevice == null || rig.cueLamp == null))
                return "Self trials need the left button and its yellow lamp.";
            return null;
        }

        const float MaxStudyGain = 0.5f; // headroom for two normalised signals

        void ConfigureRendering()
        {
            haptics.PlateOnly = CurrentStudy;
            if (!CurrentStudy) return;
            haptics.combine = EventHapticsCombine.Sum;
            haptics.gain = Mathf.Min(haptics.gain, MaxStudyGain);
        }

        public void StartSession()
        {
            string error = SetupError();
            if (error != null) { Debug.LogError(error); return; }
            ConfigureRendering();
            _plan = MakePlan();
            rig.ShowPendulum(mode == Mode.Study1);
            if (CurrentStudy)
            {
                var q1 = Array.Find(items, x => x.key == "realism");
                q1.question = "방금 손의 감각은 실제로 같은 상황에 있을 때와 얼마나 비슷했습니까?";
                q1.low = "전혀 비슷하지 않음";
                q1.high = "매우 비슷함";
                q1.enabled = true;
                var q2 = Array.Find(items, x => x.key == "impact_detected");
                q2.question = "공구 자체의 진동 외에 철판 쪽에서 온 진동을 손에서 느꼈습니까?";
                q2.enabled = true;
            }
            if (monitor != null) { monitor.gameObject.SetActive(UsesMonitor); monitor.Clear(); }
            _cursor = Mathf.Max(0, _plan.FindIndex(t => t.number >= firstTrial));
            if (_plan.FindIndex(t => t.number >= firstTrial) < 0) _cursor = _plan.Count;
            string root = string.IsNullOrEmpty(folder) ? Path.Combine(Application.persistentDataPath, "HapticLensLogs", "event_study") : folder;
            _dir = Path.Combine(root, $"P{participant:00}_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(Path.Combine(_dir, "frames"));
            WriteInterviewSheet();

            var sb = new StringBuilder();
            sb.AppendLine($"mode={mode}");
            sb.AppendLine($"design_version={DesignVersion}");
            sb.AppendLine($"participant={participant}");
            sb.AppendLine($"group={Group}");
            if (IsExp1)
            {
                sb.AppendLine(mode == Mode.RearPilot
                    ? "design=Experiment 1 rear pilot, AutoA and AutoB x 12. All events behind the participant."
                    : $"design=Experiment 1, 3 blocks of 24. Self at position {(Group - 1) / 2 + 1}, AutoA before AutoB. Front and rear.");
                sb.AppendLine("conditions=Always an event. Silent, disconnected. Neutral ring. AutoCued / AutoUncued x Idle / Operating x Ball / Hammer / Machine x environment On / Off. AutoA and AutoB match onset and reverse haptics.");
                if (mode == Mode.Exp1) sb.AppendLine("self=go_at is the planned yellow lamp time. cue_s is the observed lamp time. Actual release requires the left trigger.");
            }
            else if (mode == Mode.Pilot3)
                sb.AppendLine($"design=Experiment 1, blocks {EventStudyPlan.Pilot3Order(participant, 0)} (S self trigger, E blue warning and automatic arm, U automatic without warning). Each block crosses visibility x device x event (ImpactHaptic, ImpactOnly, NoImpact) x stimulus. 3 x 36 main trials, disconnected, silent. NoImpact impact_s is virtual. Automatic release delay matched by situation.");
            else if (mode == Mode.Exp2)
                sb.AppendLine("design=Experiment 2, rear automatic event every trial, disconnected, silent. Source icon / neutral ring x countdown / none x tool x stimulus x environment On / Off. 2 x 24 main trials. Each situation repeats with opposite haptics at the same onset across rounds. Each icon x cue cell uses 3-8 s once per round.");
            else if (mode == Mode.Pilot1b) sb.AppendLine($"design=pilot 1b: Disconnected, ball, no sound; 3 rounds x 4 blocks (Causation x drop button Shown/Hidden; Williams row (participant - 1 + round) mod 4); Visibility x Device x EnvHaptics shuffled in each block of 8 = 96 trials; button hidden: the cue lamp is next to the marker; Q1 realism then Q2 impact detection; impact vibration also to the left controller");
            else if (mode == Mode.Pilot2) sb.AppendLine($"design=pilot 2: Disconnected, ball, tool {pilot2Device}; rounds Self/External, External/Self, Self/External; Visibility x Sound x EnvHaptics shuffled in each block of 8; spatial impact sound at the plate when sound=On");
            else if (mode == Mode.Pilot) sb.AppendLine("design=pilot: Disconnected, ball; rounds Self/External, External/Self, Self/External; Visibility x Device x EnvHaptics shuffled in each block of 8");
            else sb.AppendLine($"block_order={EventStudyPlan.BlockOrder(participant)} (A Disconnected/External, B Disconnected/Self, C Connected/External, D Connected/Self; Williams 4x4)");
            sb.AppendLine($"started={DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"first_trial={firstTrial}");
            sb.AppendLine($"practice={practice} diagnostic={diagnostic} detection={detection}");
            if (CurrentStudy)
                sb.AppendLine($"stimuli=Ball, Hammer ({rig.hammerStrikes} strikes every {F(rig.hammerPeriod)} s), Machine ({F(rig.machineHz)} Hz for {F(rig.machineSec)} s)");
            sb.AppendLine($"fixed_timing={fixedCueTiming} hold_to_start_sec={F(holdToStartSec)}");
            if (UsesMonitor)
                sb.AppendLine($"cue_timing=ready {F(exp2ReadySec)} s if fixed, ring or icon at 0, digits at -3/-2/-1 s for 0.5 s each if cued. Automatic cue_s is first digit. Ratings {F(MonitorPostSec)} s after onset for all stimuli.");
            else
                sb.AppendLine($"cue_delay_sec={F(cueDelaySec)} baseline_sec={F(baselineSec)} post_sec={F(postSec)} auto_delay_sec={F(autoDelaySec.x)}-{F(autoDelaySec.y)}");
            if (haptics != null)
            {
                sb.AppendLine($"gain={F(haptics.gain)} combine={haptics.combine}");
                sb.AppendLine($"analysis={haptics.analysis.Size}x{haptics.analysis.Size}, {(haptics.everyFrame ? "every frame" : F(haptics.RateHz) + " Hz")}, kernel {haptics.analysis.accelKernel}, readback {(haptics.immediateReadback || !SystemInfo.supportsAsyncGPUReadback ? "immediate" : "async")}, envelope floor {F(haptics.synthesis.envelopeRangeFloor)}");
                sb.AppendLine("latency_ms=capture to command preparation only. filter_delay_ms is estimated separately. No hardware latency measurement.");
                sb.AppendLine($"vibration={haptics.analysis.algorithm}, {(CurrentStudy ? "tool + trial On/Off * plate, phase only" : "full rig")}, right enabled={haptics.rightHandOutput}, left={(haptics.leftHandOutput ? "mix" : haptics.envToLeftHand ? "environment" : "off")}. Gaze fields are HMD pose proxies.");
            }
            sb.AppendLine(mode == Mode.Pilot2 ? "sound=per trial" : "sound=none");
            foreach (var it in items) if (Uses(it)) sb.AppendLine($"item_{it.key}={it.question}" + (it.type == ItemType.Slider ? $" [0 {it.low} .. 100 {it.high}]" : $" [{string.Join(" | ", it.options)}]"));
            sb.AppendLine($"item_{detectionItem.key}={detectionItem.question} [{string.Join(" | ", detectionItem.options)}]");
            File.WriteAllText(Path.Combine(_dir, "session.txt"), sb.ToString(), new UTF8Encoding(true));

            string planHeader = EventStudyPlan.CsvHeader + (IsExp1 ? ",initiation,go_at" : "");
            sb.Clear().AppendLine(planHeader);
            foreach (var t in _plan) { AppendCondition(sb, t); sb.AppendLine(); }
            File.WriteAllText(Path.Combine(_dir, "plan.csv"), sb.ToString(), new UTF8Encoding(true));

            _trials = new StreamWriter(Path.Combine(_dir, "trials.csv"), false, new UTF8Encoding(true));
            sb.Clear().Append(planHeader)
              .Append(",status,start,duration_s,fix_wait_s,cue_s,press_s,release_s,impact_s,press_to_impact_s,plate_in_view_at_impact,saw_plate_out_of_view,fixation_at_impact,max_abs_yaw,gaze_ok,env_amp_peak,out_peak_event,out_mean_baseline,gain,combine");
            foreach (var it in items) if (Uses(it)) sb.Append(',').Append(it.key);
            sb.Append(',').Append(detectionItem.key);
            foreach (var it in items) if (Uses(it)) sb.Append(",rt_").Append(it.key);
            sb.Append(",rt_").Append(detectionItem.key);
            foreach (var it in items) if (Uses(it) && it.type == ItemType.Slider) sb.Append(",init_").Append(it.key);
            sb.Append(",frame_log,design_version,env_onset_s,env_onset_error_ms,clipped_frames,icon_s,digits_shown,digits_in_view,icon_in_view_s");
            _trials.WriteLine(sb.ToString());
            _trials.Flush();

            _blocks = new StreamWriter(Path.Combine(_dir, "blocks.csv"), false, new UTF8Encoding(true));
            sb.Clear().Append("participant,group,block,block_name,connectivity,causation");
            foreach (var c in blockChecks) sb.Append(',').Append(c.key).Append(",correct_").Append(c.key);
            _blocks.WriteLine(sb.ToString());
            _blocks.Flush();

            Debug.Log($"[HapticLens] {ModeName} {DesignVersion} P{participant:00}: {_plan.Count} trials. Output {_dir}");
            if (_cursor >= _plan.Count) Enter(State.Done);
            else if (tutorial) StartTutorial();
            else Enter(State.Intro);
        }

        void AppendCondition(StringBuilder sb, EventTrial trial)
        {
            EventStudyPlan.AppendCsv(sb, participant, trial, Group);
            if (IsExp1) sb.Append(',').Append(trial.Initiation).Append(',').Append(trial.goAt > 0 ? F(trial.goAt) : "");
        }

        void Enter(State s)
        {
            _state = s;
            _armedAt = Time.unscaledTime + 0.6f;
            HideWorld(s == State.Rating || s == State.Check);
            if (s == State.Ready) { PrepareTrial(); _rightWas = true; _hintCode = -1; _readyAt = Time.timeAsDouble; } // a trigger still held does not start the trial
            ShowPage();
        }

        bool NewBlock => _cursor == 0 || _plan[_cursor - 1].block != _plan[_cursor].block;

        // ------------------------------------------------------------------ trial

        void PrepareTrial()
        {
            _t = _plan[_cursor];
            _sawOutOfView = false;
            if (_t.stimulus == EventStimulus.Pendulum) rig.ShowPendulum(true);
            ConfigureRig(_t);
            if (monitor != null) monitor.Clear();
            haptics.gateHand = haptics.gateEnv = 0f;
            _readySince = -1;
        }

        void BeginTrial()
        {
            _state = State.Running;
            _phase = Phase.Baseline;
            _screen.Hide();
            _start = Time.timeAsDouble;
            _wallStart = DateTime.Now;
            _cueAt = _pressAt = _autoAt = _virtualImpact = -1;
            _motorStarted = false;
            _maxAbsYaw = _outPeakEvent = _envAmpPeak = _baselineSum = 0f;
            _baselineN = 0;
            _seenAtImpact = _fixAtImpact = _impactObserved = false;
            _envOnset = -1;
            _iconSeenSec = 0;
            _lastIconSample = _start;
            _clippedFrames = _digitsShown = _digitsInView = 0;
            _fixWaitTotal = 0f;
            _fixWaitSince = -1;
            _lastBeep = -1;
            _gainUsed = haptics.gain;
            rig.ResetEvent();
            _eventAt = -1;
            if (UsesMonitor)
            {
                monitor.Show(_t.stimulus, mode == Mode.Exp2 && _t.sourceKnown);
                // Schedule the visible motion only. Self always waits for a real trigger press.
                if (_t.causation == EventCausation.External)
                {
                    _eventAt = _start + _t.eventAt;
                    rig.ScheduleAuto(_eventAt - rig.FallSeconds, true, !IsExp1);
                    monitor.Countdown(_eventAt, _t.temporalCue);
                }
            }
            haptics.ResetSignals();
            // A stationary tool produces zero phase motion. Only the legacy diagnostic mutes a moving tool.
            haptics.gateHand = CurrentStudy || _t.HandHaptics ? 1f : 0f;
            haptics.gateEnv = _t.environmentHaptics ? 1f : 0f;
            if (_state == State.Running && _dir != null && _t.number > 0) OpenFrames();
        }

        bool ExternalPress => !CurrentStudy;

        /// <summary>Automatic trials in Experiment 1 share the same apparatus with no advance lever motion.</summary>
        void ConfigureRig(EventTrial t)
        {
            rig.ExternalPress = ExternalPress;
            rig.Configure(t);
            if (UsesMonitor && rig.markerCueLamp != null) rig.markerCueLamp.gameObject.SetActive(false);
            if (rig.autoLamp != null) rig.autoLamp.enabled = !UsesMonitor;
            if (IsExp1 && rig.autoArm != null) rig.autoArm.gameObject.SetActive(false);
        }

        double _eventAt = -1;
        float MonitorPostSec => (rig != null ? rig.LongestEventSec : 0f) + exp2AfterSec;

        // The rig and monitor animate in Update after the experiment's input handling.
        // Observe their final pose in the same frame, before EventStudyHaptics.LateUpdate.
        void LateUpdate()
        {
            if (IsExp1 && !XRSettings.isDeviceActive && _screen.Root.gameObject.activeSelf)
                PositionDesktopCard();
            if (IsExp1 && (_state == State.Running || _state == State.Tutorial) && rig.Trial.causation == EventCausation.Self)
                monitor.ShowGoLight(rig.CueLit);
            if (_state != State.Running && _state != State.Ready) return;
            if (_t.visibility == EventVisibility.OutOfView && rig.PlateInView) _sawOutOfView = true;
            if (_state != State.Running) return;
            double now = Time.timeAsDouble;
            if (UsesMonitor && (_eventAt > 0 ? now < _eventAt : ImpactRef < 0))
            {
                if (monitor.icon.enabled && rig.InHeadView(monitor.icon.transform))
                    _iconSeenSec += now - _lastIconSample;
                _lastIconSample = now;
                if (monitor.Digit > 0)
                {
                    if (_cueAt < 0) { _cueAt = now; _phase = Phase.Cue; }
                    int bit = 1 << (monitor.Digit - 1);
                    _digitsShown |= bit;
                    if (rig.InHeadView(monitor.countAnchor)) _digitsInView |= bit;
                }
            }
            if (_impactObserved) return;
            if (rig.Released && _phase != Phase.Released)
            {
                if (mode != Mode.Exp2) rig.Cue(false);
                _phase = Phase.Released;
            }
            if (ImpactRef < 0 || now < ImpactRef) return;
            _impactObserved = true;
            _phase = Phase.Post;
            _seenAtImpact = rig.PlateInView;
            _fixAtImpact = rig.HeadOnFixation;
        }

        static int DigitCount(int mask) => (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1);

        void UpdateTrial(bool trigger)
        {
            double now = Time.timeAsDouble, el = now - _start;
            if (el > 0.05 && _t.MotorRuns && !_motorStarted) { rig.StartMotor(); _motorStarted = true; }
            _maxAbsYaw = Mathf.Max(_maxAbsYaw, Mathf.Abs(rig.HeadYawFromFixation));
            if (UsesMonitor && _eventAt > 0)
            {
                // The appearance of the questionnaire must not reveal the hidden source.
                if (_impactObserved && now - ImpactRef >= MonitorPostSec) EndTrial("done");
                return;
            }
            bool self = _t.causation == EventCausation.Self;
            bool pressCounts = self || (_t.causation == EventCausation.External && ExternalPress);

            switch (_phase)
            {
                case Phase.Baseline:
                    if (el < (IsExp1 ? _t.goAt : baselineSec)) break;
                    // the event waits until the participant looks at the marker again (not with the fixed cue timing)
                    if (!IsExp1 && !fixedCueTiming && !rig.HeadOnFixation)
                    {
                        if (_fixWaitSince < 0) _fixWaitSince = now;
                        break;
                    }
                    if (_fixWaitSince >= 0) { _fixWaitTotal += (float)(now - _fixWaitSince); _fixWaitSince = -1; }
                    _phase = Phase.Cue;
                    if (_t.causation != EventCausation.Unknown) _cueAt = now;
                    _lastBeep = now;
                    // the yellow lamp: Self always, External only when the press is asked for; Unknown never
                    if (pressCounts) rig.Cue(true);
                    else if (_t.causation == EventCausation.External) rig.Cue(true, true); // pilot 3: blue, nothing to press
                    if (!self)
                    {
                        // A matched trio (On, Off, catch) has the same automatic release delay.
                        int timingKey = mode == Mode.Pilot3 && _t.kind == EventTrialKind.Main
                            ? 100 * (int)_t.visibility + 10 * (int)_t.device + (int)_t.stimulus
                            : _t.number;
                        var rng = new System.Random(unchecked(participant * 1009 + timingKey * 31 + 7));
                        _autoAt = now + Mathf.Lerp(autoDelaySec.x, autoDelaySec.y, (float)rng.NextDouble());
                        rig.ScheduleAuto(_autoAt, !_t.noImpact, _t.causation == EventCausation.External);
                    }
                    break;
                case Phase.Cue:
                    if (trigger && _pressAt < 0 && pressCounts)
                    {
                        _pressAt = now;
                        rig.PressButton();
                        if (self && !_t.noImpact) rig.Release();
                    }
                    if (self && _pressAt < 0 && now - _lastBeep > pressReminderSec)
                    {
                        _lastBeep = now;
                        rig.Remind(); // the lamp blinks
                    }
                    if (rig.Released)
                    {
                        _phase = Phase.Released;
                        rig.Cue(false);
                    }
                    else if (_t.noImpact && (self ? _pressAt > 0 : now >= _autoAt))
                    {
                        // No Impact: the moment it would have fallen; the planned impact follows after the fall time
                        _virtualImpact = (self ? _pressAt : _autoAt) + rig.FallSeconds;
                        _phase = Phase.Released;
                        rig.Cue(false);
                    }
                    break;
                case Phase.Released:
                    if (trigger && _pressAt < 0 && pressCounts) { _pressAt = now; rig.PressButton(); } // a late press is still recorded
                    break;
                case Phase.Post:
                    if (trigger && _pressAt < 0 && pressCounts) { _pressAt = now; rig.PressButton(); }
                    if (now - ImpactRef >= (IsExp1 ? MonitorPostSec : postSec)) EndTrial("done");
                    break;
            }
        }

        double _virtualImpact = -1;

        /// <summary>The impact, or in a No Impact trial the moment it would have happened.</summary>
        double ImpactRef => rig.ImpactTime > 0 ? rig.ImpactTime : _virtualImpact;

        void EndTrial(string status)
        {
            if (monitor != null) monitor.Clear();
            rig.StopMotor();
            rig.Cue(false);
            haptics.gateHand = haptics.gateEnv = 0f;
            haptics.Silence();
            CloseFrames();
            _status = status;
            _durationS = (float)(Time.timeAsDouble - _start);
            if (status != "done") { WriteRow(status); Enter(State.Ready); return; }
            _pages.Clear();
            if (_t.Rated) { foreach (var it in items) if (Uses(it)) _pages.Add(it); }
            else _pages.Add(detectionItem);
            _answers = new string[_pages.Count];
            _rts = new float[_pages.Count];
            _inits = new float[_pages.Count];
            _page = 0;
            InitPage();
            Enter(State.Rating);
        }

        string _status = "";
        float _durationS;
        string _frameName = "";

        void AfterTrial()
        {
            WriteRow(_status);
            bool blockEnds = _cursor + 1 >= _plan.Count || _plan[_cursor + 1].block != _t.block;
            if (blockEnds && _t.kind == EventTrialKind.Main && mode == Mode.Study1)
            {
                _pages.Clear();
                _pages.AddRange(blockChecks);
                _answers = new string[_pages.Count];
                _rts = new float[_pages.Count];
                _inits = new float[_pages.Count];
                _page = 0;
                InitPage();
                Enter(State.Check);
                return;
            }
            Advance();
        }

        void Advance()
        {
            _cursor++;
            if (_cursor >= _plan.Count) { Enter(State.Done); return; }
            Enter(NewBlock ? State.Intro : State.Ready);
        }

        /// <summary>Experimenter: stop the running trial; it is run again.</summary>
        public void AbortTrial()
        {
            if (_state != State.Running) return;
            EndTrial("aborted");
        }

        public void SkipTrial()
        {
            if (_state != State.Ready && _state != State.Intro) return;
            _t = _plan[_cursor];
            _status = "skipped";
            _wallStart = DateTime.Now;
            _durationS = 0f;
            _answers = null;
            _frameName = "";
            WriteRow("skipped");
            Advance();
        }

        // ------------------------------------------------------------------ logs

        void OpenFrames()
        {
            CloseFrames();
            string stem = $"T{_t.number:000}_{_t.Code}";
            _frameName = stem + ".csv";
            for (int attempt = 2; File.Exists(Path.Combine(_dir, "frames", _frameName)); attempt++)
                _frameName = $"{stem}_attempt{attempt}.csv";
            _frames = new StreamWriter(Path.Combine(_dir, "frames", _frameName), false, new UTF8Encoding(false), 1 << 16);
            _frames.WriteLine("t,phase,sig_hand,sig_env,raw_hand,raw_env,amp_hand,amp_env,gate_hand,gate_env,out,out_left,freq_hz,latency_ms,motor,released,since_impact,plate_in_view,head_on_fixation,head_yaw_fix,hands_on,env_command,clipped,filter_delay_ms,countdown_digit");
        }

        void CloseFrames()
        {
            _frames?.Flush();
            _frames?.Dispose();
            _frames = null;
        }

        void OnSample(EventHapticsSample s)
        {
            if (_state == State.Test)
            {
                _testPeak = Mathf.Max(_testPeak, s.mixBeforeClamp);
                if (s.clipped) _testClips++;
                return;
            }
            double t = s.sceneTime - _start;
            double since = s.sceneTime - ImpactRef;
            float env = Mathf.Clamp01(s.gateEnv * s.ampEnv * _gainUsed);
            if (_state == State.Running)
            {
                if (t > 0.5 * baselineSec && t <= baselineSec) { _baselineSum += s.output; _baselineN++; }
                if (_envOnset < 0 && env > 0.05f) _envOnset = t;
                if (s.clipped) _clippedFrames++;
                if (ImpactRef > 0 && since >= 0 && since <= Mathf.Max(1f, rig.EventDurationSec + 5f * rig.plateRingTau))
                {
                    _outPeakEvent = Mathf.Max(_outPeakEvent, s.output);
                    _envAmpPeak = Mathf.Max(_envAmpPeak, s.ampEnv);
                }
            }
            if (_frames == null) return;
            var sb = new StringBuilder(256);
            sb.Append(F(t)).Append(',').Append(_phase).Append(',')
              .Append(F(s.sigHand)).Append(',').Append(F(s.sigEnv)).Append(',').Append(F(s.rawHand)).Append(',').Append(F(s.rawEnv)).Append(',')
              .Append(F(s.ampHand)).Append(',').Append(F(s.ampEnv)).Append(',').Append(F(s.gateHand)).Append(',').Append(F(s.gateEnv)).Append(',')
              .Append(F(s.output)).Append(',').Append(F(s.outputLeft)).Append(',').Append(F(s.frequencyHz)).Append(',').Append(F(s.latencyMs)).Append(',')
              .Append(F(rig.MotorLevel)).Append(',').Append(rig.Released ? 1 : 0).Append(',')
              .Append(ImpactRef > 0 ? F(since) : "").Append(',')
              .Append(rig.PlateInView ? 1 : 0).Append(',').Append(rig.HeadOnFixation ? 1 : 0).Append(',')
              .Append(F(rig.HeadYawFromFixation)).Append(',').Append(rig.HandsInPlace ? 1 : 0).Append(',')
              .Append(F(env)).Append(',').Append(s.clipped ? 1 : 0).Append(',').Append(F(s.filterDelayMs)).Append(',')
              .Append(UsesMonitor ? EventStudyMonitor.DigitAt(_eventAt - s.sceneTime, _t.temporalCue) : 0);
            _frames.WriteLine(sb.ToString());
        }

        void WriteRow(string status)
        {
            if (_trials == null) return;
            var sb = new StringBuilder(512);
            AppendCondition(sb, _t);
            bool ran = status != "skipped";
            double cue = ran && _cueAt > 0 ? _cueAt - _start : -1, press = ran && _pressAt > 0 ? _pressAt - _start : -1;
            double rel = ran && rig.ReleaseTime > 0 ? rig.ReleaseTime - _start : -1, imp = ran && ImpactRef > 0 ? ImpactRef - _start : -1; // No Impact: the planned time
            bool gazeOk = _t.visibility == EventVisibility.InView ? _seenAtImpact : !_sawOutOfView;
            sb.Append(',').Append(status).Append(',').Append(_wallStart.ToString("yyyy-MM-dd HH:mm:ss.fff", Inv)).Append(',').Append(F(_durationS))
              .Append(',').Append(F(_fixWaitTotal))
              .Append(',').Append(Opt(cue)).Append(',').Append(Opt(press)).Append(',').Append(Opt(rel)).Append(',').Append(Opt(imp))
              .Append(',').Append(press >= 0 && imp >= 0 ? F(imp - press) : "")
              .Append(',').Append(ran ? (_seenAtImpact ? "1" : "0") : "").Append(',').Append(ran ? (_sawOutOfView ? "1" : "0") : "")
              .Append(',').Append(ran ? (_fixAtImpact ? "1" : "0") : "").Append(',').Append(ran ? F(_maxAbsYaw) : "")
              .Append(',').Append(ran ? (gazeOk ? "1" : "0") : "")
              .Append(',').Append(ran ? F(_envAmpPeak) : "").Append(',').Append(ran ? F(_outPeakEvent) : "")
              .Append(',').Append(ran && _baselineN > 0 ? F(_baselineSum / _baselineN) : "")
              .Append(',').Append(F(_gainUsed)).Append(',').Append(haptics != null ? haptics.combine.ToString() : "");
            // answers: the rating items, then detection (whichever the trial had)
            var byKey = new Dictionary<string, (string a, float rt)>();
            if (status == "done" && _answers != null)
                for (int i = 0; i < _pages.Count && i < _answers.Length; i++) byKey[_pages[i].key] = (_answers[i], _rts[i]);
            foreach (var it in items) if (Uses(it)) sb.Append(',').Append(byKey.TryGetValue(it.key, out var v) ? v.a : "");
            sb.Append(',').Append(byKey.TryGetValue(detectionItem.key, out var d) ? d.a : "");
            foreach (var it in items) if (Uses(it)) sb.Append(',').Append(byKey.TryGetValue(it.key, out var v) ? F(v.rt) : "");
            sb.Append(',').Append(byKey.TryGetValue(detectionItem.key, out var d2) ? F(d2.rt) : "");
            var initByKey = new Dictionary<string, float>();
            if (status == "done" && _inits != null)
                for (int i = 0; i < _pages.Count && i < _inits.Length; i++) initByKey[_pages[i].key] = _inits[i];
            foreach (var it in items)
                if (Uses(it) && it.type == ItemType.Slider) sb.Append(',').Append(initByKey.TryGetValue(it.key, out float iv) && iv >= 0f ? F(iv) : "");
            bool hasIcon = ran && UsesMonitor;
            sb.Append(',').Append(ran ? _frameName : "").Append(',').Append(DesignVersion)
              .Append(',').Append(ran ? Opt(_envOnset) : "")
              .Append(',').Append(imp >= 0 && _envOnset >= 0 ? F(1000.0 * (_envOnset - imp)) : "")
              .Append(',').Append(ran ? _clippedFrames.ToString(Inv) : "")
              .Append(',').Append(hasIcon ? "0" : "")
              .Append(',').Append(hasIcon ? DigitCount(_digitsShown).ToString(Inv) : "")
              .Append(',').Append(hasIcon ? DigitCount(_digitsInView).ToString(Inv) : "")
              .Append(',').Append(hasIcon ? F(_iconSeenSec) : "");
            _trials.WriteLine(sb.ToString());
            _trials.Flush();
        }

        void WriteChecks()
        {
            if (_blocks == null) return;
            var sb = new StringBuilder();
            sb.Append(participant).Append(',').Append(Group).Append(',').Append(_t.block).Append(',').Append(_t.blockName)
              .Append(',').Append(_t.connectivity).Append(',').Append(_t.causation);
            for (int i = 0; i < blockChecks.Length; i++)
            {
                string a = _answers != null && i < _answers.Length ? _answers[i] : "";
                int truth = i == 0 ? (_t.connectivity == EventConnectivity.Connected ? 0 : 1) : (_t.causation == EventCausation.Self ? 0 : 1);
                string correct = a == blockChecks[i].options[truth] ? "1" : "0";
                sb.Append(',').Append(a).Append(',').Append(correct);
            }
            _blocks.WriteLine(sb.ToString());
            _blocks.Flush();
        }

        static string F(double v) => v.ToString("0.####", Inv);
        static string Opt(double v) => v >= 0 ? F(v) : "";

        // ------------------------------------------------------------------ update

        void Update()
        {
            bool ready = Time.unscaledTime >= _armedAt;
            bool confirmDown = ConfirmHeld(), backDown = BackHeld();
            bool confirm = confirmDown && !_confirmWas && ready;
            bool back = backDown && !_backWas && ready;
            bool leftDown = LeftTriggerHeld();
            bool trigger = leftDown && !_triggerWas;
            _confirmWas = confirmDown;
            _backWas = backDown;
            _triggerWas = leftDown;
            if (DesktopInput.KeyDown(KeyCode.Space)) trigger = true;

            switch (_state)
            {
                case State.Intro:
                    if (ready && (confirm || DesktopInput.KeyDown(KeyCode.Return))) Enter(State.Ready);
                    break;
                case State.Ready:
                    // starts by itself when the participant holds the handle and looks at the gauge
                    // (or at once with the right trigger, when the hands cannot be placed exactly)
                    if (fixedCueTiming)
                    {
                        // fixed timing: the trial starts so that the cue comes cueDelaySec after the page appeared
                        double wait = UsesMonitor ? exp2ReadySec : Mathf.Max(0f, cueDelaySec - baselineSec);
                        if (Time.timeAsDouble - _readyAt >= wait || DesktopInput.KeyDown(KeyCode.Return)) BeginTrial();
                        else ShowReadyHint((rig.LeftInPlace ? 1 : 0) | (rig.RightInPlace ? 2 : 0) | (rig.HeadOnFixation ? 4 : 0));
                        break;
                    }
                    bool set = rig.HandsInPlace && rig.HeadOnFixation;
                    if (!set) _readySince = -1;
                    else if (_readySince < 0) _readySince = Time.timeAsDouble;
                    bool rightTrigger = RightTriggerHeld();
                    bool startNow = rightTrigger && !_rightWas && ready;
                    _rightWas = rightTrigger;
                    if ((set && Time.timeAsDouble - _readySince >= holdToStartSec && ready) || startNow || DesktopInput.KeyDown(KeyCode.Return)) BeginTrial();
                    else ShowReadyHint((rig.LeftInPlace ? 1 : 0) | (rig.RightInPlace ? 2 : 0) | (rig.HeadOnFixation ? 4 : 0));
                    break;
                case State.Running:
                    if (DesktopInput.KeyDown(KeyCode.R)) { AbortTrial(); break; }
                    UpdateTrial(trigger);
                    break;
                case State.Test:
                    UpdateTest(trigger);
                    break;
                case State.Tutorial:
                    UpdateTutorial(trigger);
                    break;
                case State.Rating:
                case State.Check:
                    UpdatePages(confirm, back);
                    break;
            }
            if (_state != State.Running && _state != State.Test && (!IsExp1 || XRSettings.isDeviceActive))
                _screen.Follow(Camera.main);
        }

        // The desktop viewer is pitched down toward the workbench. Anchor the card after the
        // scripted camera moves, leaving the lower part of the view clear for live demonstrations.
        void PositionDesktopCard()
        {
            var head = Camera.main;
            if (head == null) return;
            bool demo = _state == State.Tutorial && _tut[_tutStep].scene != TutScene.None;
            float height = 0.75f * Mathf.Tan(0.5f * head.fieldOfView * Mathf.Deg2Rad);
            var card = _screen.Root;
            card.localScale = Vector3.one * Mathf.Min(height * (demo ? 1.04f : 1.65f), height * head.aspect * 1.45f);
            card.SetPositionAndRotation(head.transform.TransformPoint(0, demo ? height * 0.54f : 0f, 0.75f), head.transform.rotation);
        }

        void UpdatePages(bool confirm, bool back)
        {
            var it = _pages[_page];
            bool changed = false;
            if (it.type == ItemType.Slider)
            {
                float x = StickX();
                if (DesktopInput.GetKey(KeyCode.LeftArrow)) x = -1f;
                if (DesktopInput.GetKey(KeyCode.RightArrow)) x = 1f;
                if (Mathf.Abs(x) > 0.15f)
                {
                    float speed = DesktopInput.GetKey(KeyCode.LeftShift) ? 15f : 45f;
                    _slider = _slider < 0f ? 50f : Mathf.Clamp(_slider + Mathf.Sign(x) * Mathf.InverseLerp(0.15f, 1f, Mathf.Abs(x)) * speed * Time.unscaledDeltaTime, 0f, 100f);
                    changed = true;
                }
            }
            else
            {
                int step = StickStep();
                if (DesktopInput.KeyDown(KeyCode.LeftArrow)) step = -1;
                if (DesktopInput.KeyDown(KeyCode.RightArrow)) step = 1;
                for (int k = 0; k < it.options.Length && k < 9; k++)
                    if (DesktopInput.KeyDown(KeyCode.Alpha1 + k)) { _option = k; changed = true; }
                if (step != 0)
                {
                    _option = _option < 0 ? (step > 0 ? 0 : it.options.Length - 1) : Mathf.Clamp(_option + step, 0, it.options.Length - 1);
                    changed = true;
                }
            }
            if (DesktopInput.KeyDown(KeyCode.Return)) confirm = Time.unscaledTime >= _armedAt;
            if (DesktopInput.KeyDown(KeyCode.Backspace)) back = true;

            if (back && _page > 0)
            {
                _page--;
                LoadAnswer();
                ShowPage();
                return;
            }
            bool chosen = it.type == ItemType.Slider ? _slider >= 0f : _option >= 0;
            if (confirm && chosen)
            {
                _answers[_page] = it.type == ItemType.Slider ? Mathf.RoundToInt(_slider).ToString(Inv) : it.options[_option];
                _rts[_page] = Time.unscaledTime - _pageShownAt;
                _page++;
                _armedAt = Time.unscaledTime + 0.3f;
                if (_page >= _pages.Count)
                {
                    if (_state == State.Check) { WriteChecks(); Advance(); }
                    else AfterTrial();
                    return;
                }
                InitPage();
                ShowPage();
                return;
            }
            if (changed) ShowPage();
        }

        /// <summary>A new page: a slider starts at a random value (0..100, logged as init_&lt;item&gt;), an option page with
        /// nothing chosen.</summary>
        void InitPage()
        {
            var it = _pages[_page];
            _slider = it.type == ItemType.Slider ? Mathf.Round(UnityEngine.Random.Range(0f, 100f)) : -1f;
            _option = -1;
            if (_inits != null && _page < _inits.Length) _inits[_page] = _slider;
            _pageShownAt = Time.unscaledTime;
        }

        float[] _inits;

        void LoadAnswer()
        {
            var it = _pages[_page];
            string a = _answers[_page];
            _slider = -1f;
            _option = -1;
            if (string.IsNullOrEmpty(a)) return;
            if (it.type == ItemType.Slider) float.TryParse(a, NumberStyles.Float, Inv, out _slider);
            else _option = Array.IndexOf(it.options, a);
            _pageShownAt = Time.unscaledTime;
        }

        // ------------------------------------------------------------------ calibration test (experimenter)

        double _testStart;
        float _testPeak;
        int _testClips;
        string _testLabel;

        /// <summary>Calibration: an impact in front, the motor running, both vibrations on, released by the dispenser
        /// (nothing is logged). The experimenter sets the gain with the participant's feedback.</summary>
        public void RunTest()
        {
            if (_state != State.Setup && _state != State.Intro && _state != State.Ready) return;
            ConfigureRendering();
            _resumeAfterTest = _state;
            _t = new EventTrial { number = 0, blockName = "test", kind = EventTrialKind.Practice, connectivity = EventConnectivity.Disconnected,
                                  causation = EventCausation.External, visibility = EventVisibility.InView, device = EventDeviceState.Operating,
                                   environmentHaptics = true, stimulus = CurrentStudy ? EventStudyPlan.Pilot3Stimuli[_testStimulus++ % 3]
                                       : _testBall ? EventStimulus.Ball : EventStimulus.Pendulum };
            _testBall = !_testBall;
            _testPeak = 0f;
            _testClips = 0;
            _testLabel = $"{_t.stimulus} {haptics.combine} g={haptics.gain:0.00}";
            ConfigureRig(_t);
            haptics.ResetSignals();
            haptics.gateHand = haptics.gateEnv = 1f;
            rig.StartMotor();
            _testStart = Time.timeAsDouble;
            rig.ScheduleAuto(_testStart + 2.5);
            _screen.Hide();
            _state = State.Test;
        }

        State _resumeAfterTest = State.Setup;
        bool _testBall = true;
        int _testStimulus;

        void UpdateTest(bool trigger)
        {
            if (rig.ImpactTime > 0 && Time.timeAsDouble - rig.ImpactTime > 2.0)
            {
                rig.StopMotor();
                haptics.gateHand = haptics.gateEnv = 0f;
                haptics.Silence();
                Enter(_resumeAfterTest);
            }
        }

        // ------------------------------------------------------------------ pages

        void ShowReadyHint(int code)
        {
            if (_hintCode == code && _screen.Root.gameObject.activeSelf) return;
            _hintCode = code;
            ShowPage();
        }

        int _hintCode = -1;
        bool _rightWas = true;
        double _readyAt;

        string ReadyFooter()
        {
            bool leftFree = _cursor < _plan.Count && _plan[_cursor].triggerHidden;
            if ((_hintCode | (leftFree ? 1 : 0)) == 7) return fixedCueTiming ? "곧 시작합니다" : "시작합니다...";
            var miss = new List<string>();
            if ((_hintCode & 1) == 0 && !leftFree) miss.Add("왼손을 노란 버튼 위로");
            if ((_hintCode & 2) == 0) miss.Add("오른손 공구를 받침 위로");
            if ((_hintCode & 4) == 0) miss.Add(UsesMonitor ? "앞쪽 모니터를 보세요" : "앞쪽 빨간 표시를 보세요");
            return string.Join("   ", miss) + (fixedCueTiming ? "" : "\n(오른손 트리거: 바로 시작)");
        }

        void ShowPage()
        {
            switch (_state)
            {
                case State.Setup:
                    _screen.ShowText("준비 중", "실험자가 설정하는 동안 잠시 기다려 주세요.", "");
                    break;
                case State.Intro:
                {
                    var t = _plan[_cursor];
                    _screen.ShowText(IntroTitle(t), IntroBody(t), "다 읽었으면 트리거를 당기세요");
                    break;
                }
                case State.Ready:
                {
                    var t = _plan[_cursor];
                    int n = 0, total = 0;
                    foreach (var x in _plan) if (x.block == t.block) { total++; if (x.number < t.number) n++; }
                    if (IsExp1)
                    {
                        // Keep both automatic conditions indistinguishable until the first countdown digit.
                        string location = t.visibility == EventVisibility.InView ? "장치는 앞쪽에 있습니다." : "장치는 등 뒤에 있습니다. 돌아보지 마세요.";
                        string action = t.causation == EventCausation.Self
                            ? "노란 불이 켜지면 왼손 트리거를 당기세요."
                            : "자동으로 작동합니다. 모니터를 보며 기다리세요.";
                        _screen.ShowText($"{BlockLabel(t)}  {n + 1} / {total}", $"{location}\n{action}\n\n오른손 공구를 받침 위에 두세요.", ReadyFooter());
                        break;
                    }
                    if (mode == Mode.Exp2)
                    {
                        _screen.ShowText($"{BlockLabel(t)}  {n + 1} / {total}",
                                         "장치는 등 뒤에 있습니다. 돌아보지 말고 앞쪽 모니터를 봐 주세요.\n\n오른손 공구를 받침 위에 두세요.\n잠시 뒤 시작됩니다.", ReadyFooter());
                        break;
                    }
                    string where = t.visibility == EventVisibility.InView ? "철판: 앞쪽" : "철판: 등 뒤쪽 (돌아보지 마세요)";
                    string lamp = t.triggerHidden ? "빨간 표시 옆의 노란 불" : "버튼의 노란 불";
                    string who = mode == Mode.Pilot3
                        ? t.causation == EventCausation.Self ? "버튼의 노란 불이 켜지면 왼손 트리거를 당겨 장치를 작동시키세요."
                        : t.causation == EventCausation.External ? "버튼에 파란 불이 켜지면 곧 장치가 레버를 눌러 스스로 작동합니다.\n버튼은 누르지 않아도 됩니다."
                        : "버튼도 자동 장치도 없습니다.\n언제 무슨 일이 일어날지 알 수 없습니다. 그냥 기다려 주세요."
                        : t.causation == EventCausation.Self
                        ? $"{lamp}이 켜지면 왼손 트리거를 당겨 구슬을 떨어뜨리세요."
                        : t.causation == EventCausation.Unknown
                        ? "버튼도 자동 장치도 없습니다.\n구슬이 언제 떨어질지 알 수 없습니다. 그냥 기다려 주세요."
                        : ExternalPress
                        ? $"{lamp}이 켜지면 왼손 트리거를 당겨 주세요(기록용).\n구슬은 장치가 떨어뜨립니다."
                        : "파란 불이 켜진 자동 장치가 레버를 눌러 구슬을 떨어뜨립니다.\n버튼은 누르지 않아도 됩니다.";
                    string hands = t.triggerHidden ? "오른손 공구를 받침 위에 두고" : "오른손 공구는 받침 위에, 왼손은 버튼 위에 두고";
                    _screen.ShowText($"{BlockLabel(t)}  {n + 1} / {total}", $"{where}\n{who}\n\n{hands}\n" + (fixedCueTiming ? "앞쪽의 빨간 표시를 봐 주세요. 잠시 뒤 자동으로 시작됩니다." : "앞쪽의 빨간 표시를 보면 시작됩니다."),
                                     ReadyFooter());
                    break;
                }
                case State.Rating:
                case State.Check:
                {
                    var it = _pages[_page];
                    string title = _pages.Count == 1 ? "" : _state == State.Check ? $"블록 확인 질문  {_page + 1} / {_pages.Count}" : $"방금 시행 평가  {_page + 1} / {_pages.Count}";
                    string footer = it.type == ItemType.Slider
                        ? "스틱 좌우: 조절      트리거: 확인      B: 이전 문항"
                        : (_option < 0 ? "스틱을 좌우로 움직여 고르세요" : "스틱 좌우: 선택      트리거: 확인      B: 이전 문항");
                    if (it.type == ItemType.Slider) _screen.ShowSlider(title, it.question, _slider, it.low, it.high, footer);
                    else _screen.ShowOptions(title, it.question, it.options, _option, footer);
                    break;
                }
                case State.Done:
                    _screen.ShowText("실험이 끝났습니다", "참여해 주셔서 감사합니다.\n헤드셋을 벗어 주세요.", "");
                    break;
                default:
                    _screen.Hide();
                    break;
            }
        }

        string BlockLabel(EventTrial t) =>
            t.kind == EventTrialKind.Practice ? "연습" : t.kind == EventTrialKind.Diagnostic ? "추가 시행" : t.kind == EventTrialKind.Detection ? "진동 탐지"
            : IsExp1 ? (t.causation == EventCausation.Self ? "직접 작동" : t.blockName == "AutoA" ? "자동 작동 A" : "자동 작동 B")
            : mode == Mode.Exp2 && t.round > 0 ? $"{t.round}라운드"
            : t.round > 0 ? (MultiRound ? $"{t.round}라운드 " : "") + CauseLabel(t) : $"블록 {t.blockName}";

        bool MultiRound => _plan.Exists(x => x.round > 1);

        string CauseLabel(EventTrial t) =>
            t.causation == EventCausation.Self ? (mode == Mode.Pilot3 ? "직접 작동" : "직접 떨어뜨리기") + (t.triggerHidden ? " (버튼 없음)" : "")
            : t.causation == EventCausation.External ? (mode == Mode.Pilot3 ? "자동 작동" : "자동 장치") + (t.triggerHidden ? " (버튼 없음)" : "")
            : "원인 모름";

        string IntroTitle(EventTrial t)
        {
            if (t.kind == EventTrialKind.Practice) return "연습";
            if (t.kind == EventTrialKind.Main)
            {
                // position of this block among the main blocks
                int order = 0, last = -1;
                foreach (var x in _plan)
                {
                    if (x.kind != EventTrialKind.Main || x.block == last) continue;
                    order++;
                    last = x.block;
                    if (x.block == t.block) break;
                }
                int blocks = 0;
                last = -1;
                foreach (var x in _plan) if (x.kind == EventTrialKind.Main && x.block != last) { blocks++; last = x.block; }
                if (mode == Mode.Exp2) return $"라운드 {order} / {blocks}";
                if (IsExp1) return $"{BlockLabel(t)}    블록 {order} / {blocks}";
                return $"블록 {order} / {blocks}" + (t.round > 0 && MultiRound ? $"  ({t.round}라운드)" : "") + (mode == Mode.Pilot3 ? $"  {CauseLabel(t)}" : "");
            }
            return t.kind == EventTrialKind.Diagnostic ? "추가 시행" : "진동 탐지";
        }

        string IntroBody(EventTrial t)
        {
            var sb = new StringBuilder();
            if (IsExp1)
            {
                bool training = t.kind == EventTrialKind.Practice;
                if (training) sb.Append("연습 응답은 분석에서 제외합니다.\n");
                else if (_cursor > 0) sb.Append("준비가 될 때까지 잠시 쉬세요.\n");
                sb.Append(mode == Mode.RearPilot ? "매번 등 뒤에서 장치 하나가 작동합니다.\n"
                    : "매번 앞이나 등 뒤에서 장치 하나가 작동합니다.\n");
                sb.Append("돌아보지 말고 정면 모니터를 보세요.\n");
                if (mode == Mode.Exp1 && (training || t.causation == EventCausation.Self))
                    sb.Append("노란 불이 켜지면 왼손 트리거를 당기세요.\n");
                if (training || t.causation != EventCausation.Self)
                    sb.Append("자동 작동에서는 버튼을 누르지 마세요.\n3, 2, 1 다음 박자 또는 예고 없이 작동합니다.\n");
                sb.Append("진동 유무와 관계없이 실제와 비슷한 정도를 평가하세요.");
                return sb.ToString();
            }
            if (mode == Mode.Exp2)
            {
                bool firstMain = t.kind == EventTrialKind.Main && !_plan.Exists(x => x.kind == EventTrialKind.Main && x.block < t.block);
                if (t.kind == EventTrialKind.Practice)
                    sb.Append("연습에서는 평가 방법도 익힙니다. 응답은 분석에서 제외합니다.\n\n");
                else if (!firstMain)
                    sb.Append("잠시 쉬세요. 준비되면 다음 라운드를 시작하세요.\n\n");
                sb.Append("등 뒤에서 구슬, 망치, 기계 중 하나가 작동합니다.\n돌아보지 말고 앞쪽 모니터를 봐 주세요.\n\n");
                sb.Append("그림은 작동할 장치를 알려 줍니다. 빈 고리일 때는 알 수 없습니다.\n");
                sb.Append("3, 2, 1이 보이면 1 다음 박자에 충격이나 기계 작동이 시작됩니다.\n숫자가 없으면 시작 시점을 알려 주지 않습니다.\n\n");
                sb.Append("오른손 공구는 켜지거나 꺼져 있습니다.\n진동이 없어도 손의 감각을 그대로 평가해 주세요.");
                return sb.ToString();
            }
            if (mode == Mode.Pilot3)
            {
                if (t.kind == EventTrialKind.Practice)
                    sb.Append("직접 작동, 자동 작동, 원인 모름을 한 번씩 연습합니다.\n연습 응답은 분석에서 제외합니다.\n\n");
                else
                    sb.Append(t.causation == EventCausation.Self
                        ? "직접 작동\n버튼의 노란 불이 켜지면 왼손 트리거를 당기세요.\n\n"
                        : t.causation == EventCausation.External
                        ? "자동 작동\n파란 불이 켜지면 장치가 레버를 누릅니다. 기다려 주세요.\n\n"
                        : "원인 모름\n작동 신호가 없습니다. 빨간 표시를 보며 기다려 주세요.\n\n");
                sb.Append("구슬은 한 번, 망치는 여러 번 철판을 칩니다.\n기계가 돌면 철판이 잠시 떨립니다.\n\n");
                sb.Append("철판이 등 뒤에 있어도 앞쪽의 빨간 표시를 봐 주세요.\n오른손 공구는 켜지거나 꺼져 있습니다.\n\n");
                sb.Append("장치가 작동하지 않거나 진동이 오지 않을 수 있습니다.\n그때도 같은 기준으로 손의 감각을 평가해 주세요.");
                return sb.ToString();
            }
            bool ballOnly = mode != Mode.Study1;
            string obj = ballOnly ? "구슬을" : "구슬이나 진자를", topic = ballOnly ? "구슬은" : "구슬이나 진자는";
            string lamp = t.triggerHidden ? "앞쪽 빨간 표시 옆의 노란 불" : "버튼의 노란 불";
            if (t.kind == EventTrialKind.Detection)
                sb.Append("이번에는 충격이 일어난 순간 손에서 진동을 느꼈는지만 답합니다.\n\n");
            if (t.kind == EventTrialKind.Practice)
                sb.Append("실험 방식을 익히는 연습입니다. 평가도 해 보지만 결과에는 쓰지 않습니다.\n\n");
            sb.Append(t.connectivity == EventConnectivity.Connected
                ? "철판은 공구 받침이 있는 작업대에 볼트로 고정되어 있습니다.\n"
                : "철판은 작업대와 떨어진 별도의 받침대 위에 있습니다.\n");
            if (t.causation == EventCausation.Unknown)
                sb.Append("이번 블록에서는 버튼도 자동 장치도 없습니다. 구슬이 언제 떨어질지 알 수 없으니, 앞쪽의 빨간 표시를 보며 기다려 주세요.\n");
            else
            {
                if (t.triggerHidden) sb.Append("이번 블록에서는 왼쪽 버튼이 보이지 않습니다.\n");
                sb.Append(t.causation == EventCausation.Self
                    ? $"{lamp}이 켜지면 왼손 트리거를 당겨 직접 {obj} 떨어뜨립니다.\n"
                    : ExternalPress
                    ? $"{topic} 자동 장치가 떨어뜨립니다. {lamp}이 켜지면 왼손 트리거를 한 번 당겨 주세요(기록용).\n"
                    : $"{topic} 자동 장치가 레버를 눌러 떨어뜨립니다. 파란 불이 켜져 있으면 자동 장치가 작동 중입니다. 버튼은 누르지 않아도 됩니다.\n");
            }
            sb.Append("\n철판은 앞쪽이나 등 뒤쪽에 놓입니다. 등 뒤쪽일 때도 돌아보지 말고 앞쪽의 빨간 표시를 봐 주세요.");
            sb.Append(mode == Mode.Pilot2 ? "\n충돌 소리가 나는 시행도 있고, 나지 않는 시행도 있습니다." : "\n오른손의 공구는 켜져 있을 때도 있고, 꺼져 있을 때도 있습니다.");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ input

        bool ConfirmHeld()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_confirm != null && _confirm.IsPressed()) return true;
#endif
            return Feature(XRNode.RightHand, UnityEngine.XR.CommonUsages.triggerButton) || Feature(XRNode.LeftHand, UnityEngine.XR.CommonUsages.triggerButton);
        }

        /// <summary>The drop button: the left trigger.</summary>
        bool RightTriggerHeld()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_rightTrigger != null && _rightTrigger.IsPressed()) return true;
#endif
            return Feature(XRNode.RightHand, UnityEngine.XR.CommonUsages.triggerButton);
        }

        bool LeftTriggerHeld()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_leftTrigger != null && _leftTrigger.IsPressed()) return true;
#endif
            return Feature(XRNode.LeftHand, UnityEngine.XR.CommonUsages.triggerButton);
        }

        bool BackHeld()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_back != null && _back.IsPressed()) return true;
#endif
            return Feature(XRNode.RightHand, UnityEngine.XR.CommonUsages.secondaryButton);
        }

        static bool Feature(XRNode node, InputFeatureUsage<bool> usage)
        {
            var dev = InputDevices.GetDeviceAtXRNode(node);
            return dev.isValid && dev.TryGetFeatureValue(usage, out bool b) && b;
        }

        float StickX()
        {
            float x = 0f;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_stick != null && _stick.controls.Count > 0) x = _stick.ReadValue<Vector2>().x;
#endif
            foreach (var node in new[] { XRNode.RightHand, XRNode.LeftHand })
            {
                var dev = InputDevices.GetDeviceAtXRNode(node);
                if (dev.isValid && dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxis, out Vector2 v) && Mathf.Abs(v.x) > Mathf.Abs(x)) x = v.x;
            }
            return x;
        }

        /// <summary>-1 / +1 once per push of a thumbstick (back to the middle re-arms).</summary>
        int StickStep()
        {
            float x = StickX();
            int dir = x > 0.6f ? 1 : x < -0.6f ? -1 : 0;
            if (Mathf.Abs(x) < 0.3f) _stickDir = 0;
            if (dir == 0 || dir == _stickDir) return 0;
            _stickDir = dir;
            return dir;
        }

        // ------------------------------------------------------------------ experimenter (desktop only)

        static readonly string[] InterviewQuestions =
        {
            "1. 어떤 상황에서 진동이 가장 자연스러웠나요?",
            "2. 어떤 상황에서 진동이 오히려 어색했나요?",
            "3. 모터가 작동할 때 추가적인 충격을 구분할 수 있었나요?",
            "4. 진동의 원인을 알 수 없었던 순간이 있었나요?",
        };

        /// <summary>The end-of-session interview: the questions with room for the experimenter's notes.</summary>
        void WriteInterviewSheet()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"participant=P{participant:00} mode={mode}");
            sb.AppendLine("종료 후 인터뷰 (실험자가 답을 적습니다)");
            foreach (var q in InterviewQuestions) sb.AppendLine().AppendLine(q).AppendLine("답: ");
            File.WriteAllText(Path.Combine(_dir, "interview.txt"), sb.ToString(), new UTF8Encoding(true));
        }

        void OnGUI()
        {
            if (IsExp1 && !XRSettings.isDeviceActive && _state != State.Setup && _state != State.Done && _state != State.Test)
            {
                if (GUI.Button(new Rect(Screen.width - 126f, 10f, 116f, 30f), _panelOpen ? "Hide controls" : "Controls"))
                    _panelOpen = !_panelOpen;
                if (!_panelOpen) return;
            }
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, wordWrap = true };
                _bold = new GUIStyle(_style) { fontStyle = FontStyle.Bold, fontSize = 17 };
            }
            GUILayout.BeginArea(new Rect(10f, 10f, 600f, Screen.height - 20f), GUI.skin.box);
            GUILayout.Label($"Event study ({ModeName}), experimenter", _bold);
            if (_state == State.Setup) SetupGui();
            else SessionGui();
            GUILayout.EndArea();
        }

        bool _olderPilots, _showConditions, _panelOpen;
        List<EventTrial> _preview;
        (Mode, int, bool, bool, bool, EventDeviceState) _previewKey;

        string ModeName => mode == Mode.RearPilot ? "Exp 1 rear pilot" : mode == Mode.Exp1 ? "Experiment 1"
            : mode == Mode.Pilot3 ? "Exp 1 v2" : mode == Mode.Exp2 ? "Experiment 2" : mode.ToString();

        void ModeButton(Mode value, string label)
        {
            if (!GUILayout.Toggle(mode == value, label, GUI.skin.button, GUILayout.Height(30f), GUILayout.Width(188f)) || mode == value) return;
            mode = value;
            practice = mode != Mode.RearPilot;
            firstTrial = 1;
            _firstText = "1";
            _showConditions = false;
        }

        void SetupGui()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Participant", _style, GUILayout.Width(100f));
            _pText = GUILayout.TextField(_pText, GUILayout.Width(60f));
            GUILayout.Label("first trial", _style, GUILayout.Width(70f));
            _firstText = GUILayout.TextField(_firstText, GUILayout.Width(50f));
            GUILayout.EndHorizontal();
            bool validId = int.TryParse(_pText, NumberStyles.Integer, Inv, out int pid) && pid > 0;
            bool validTrial = int.TryParse(_firstText, NumberStyles.Integer, Inv, out int ft) && ft > 0;
            if (validId) participant = pid;
            if (validTrial) firstTrial = ft;

            // the two experiments; the earlier pilots under "older pilots"
            GUILayout.BeginHorizontal();
            ModeButton(Mode.RearPilot, "Exp 1 rear pilot (24)");
            ModeButton(Mode.Exp1, "Experiment 1 (72)");
            ModeButton(Mode.Exp2, "Experiment 2 (48)");
            GUILayout.EndHorizontal();
            GUILayout.Label(mode == Mode.RearPilot ? "2 × 12 rear events. Countdown × tool × ball / hammer / machine × env On/Off. Neutral ring."
                          : mode == Mode.Exp1 ? "3 × 24 events. Self + automatic with / without countdown. Front and rear. Neutral ring."
                          : mode == Mode.Pilot3 ? "Exp 1 v2 (108)   Self / External / Unknown with no-event trials."
                          : mode == Mode.Exp2 ? "Exp 2 (2 × 24)   Icon × countdown × tool × stimulus × env On/Off. Rear, automatic, silent. Matched onsets across rounds."
                          : $"older pilot: {mode}", _style);
            _olderPilots = GUILayout.Toggle(_olderPilots, " older pilots", _style);
            if (_olderPilots)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Toggle(mode == Mode.Pilot, " Pilot 1", _style, GUILayout.Width(90f))) mode = Mode.Pilot;
                if (GUILayout.Toggle(mode == Mode.Pilot1b, " Pilot 1b", _style, GUILayout.Width(100f))) mode = Mode.Pilot1b;
                if (GUILayout.Toggle(mode == Mode.Pilot2, " Pilot 2", _style, GUILayout.Width(90f))) mode = Mode.Pilot2;
                if (GUILayout.Toggle(mode == Mode.Study1, " Study 1", _style, GUILayout.Width(100f))) mode = Mode.Study1;
                if (GUILayout.Toggle(mode == Mode.Pilot3, " E1 v2 (108)", _style, GUILayout.Width(130f))) mode = Mode.Pilot3;
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            practice = GUILayout.Toggle(practice, " practice", GUILayout.Width(110f));
            if (UsesMonitor) tutorial = GUILayout.Toggle(tutorial, " tutorial", GUILayout.Width(100f));
            if (IsExp1) _showConditions = GUILayout.Toggle(_showConditions, " show trial details on desktop");
            if (mode == Mode.Study1)
            {
                diagnostic = GUILayout.Toggle(diagnostic, " diagnostic (16)", _style, GUILayout.Width(150f));
                detection = GUILayout.Toggle(detection, " detection (32)", _style, GUILayout.Width(150f));
            }
            GUILayout.EndHorizontal();
            if (mode == Mode.Study1)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Items", _style, GUILayout.Width(60f));
                foreach (var it in items)
                {
                    if (it.key == "realism") { GUILayout.Label("realism", _style, GUILayout.Width(80f)); continue; } // the primary measure stays
                    it.enabled = GUILayout.Toggle(it.enabled, " " + it.key, _style, GUILayout.Width(110f));
                }
                GUILayout.EndHorizontal();
            }
            CalibrationGui();

            var key = (mode, participant, practice, diagnostic, detection, pilot2Device);
            if (_preview == null || _previewKey != key) { _preview = MakePlan(); _previewKey = key; }
            var plan = _preview;
            int exercises = plan.FindAll(t => t.kind == EventTrialKind.Practice).Count;
            GUILayout.Space(6f);
            GUILayout.Label($"P{participant:00}  {DesignVersion}  Group {Group}   {exercises} practice + {plan.Count - exercises} trials   ~{Minutes(plan):0} min", _bold);
            string error = SetupError();
            if (!validId || !validTrial) error = "Use positive integers for participant and first trial.";
            if (firstTrial > plan.Count) error = "First trial exceeds the plan length.";
            if (error != null) GUILayout.Label($"<color=red>{error}</color>", _style);
            GUI.enabled = error == null;
            if (GUILayout.Button("Start session", GUILayout.Height(34f))) StartSession();
            GUI.enabled = true;
            if (!IsExp1 || _showConditions) PlanList(plan, -1);
        }

        void CalibrationGui()
        {
            if (haptics == null) return;
            GUILayout.BeginHorizontal();
            GUI.enabled = _state == State.Setup;
            GUILayout.Label($"Gain g {haptics.gain:0.00}", _style, GUILayout.Width(110f));
            haptics.gain = GUILayout.HorizontalSlider(haptics.gain, 0.2f, CurrentStudy ? MaxStudyGain : 2f, GUILayout.Width(200f));
            if (CurrentStudy)
                GUILayout.Label("Phase / Sum", _style, GUILayout.Width(130f));
            else
            {
                GUILayout.Label("combine", _style, GUILayout.Width(65f));
                if (GUILayout.Button(haptics.combine.ToString(), GUILayout.Width(60f)))
                    haptics.combine = haptics.combine == EventHapticsCombine.Sum ? EventHapticsCombine.Max : EventHapticsCombine.Sum;
            }
            GUI.enabled = (_state == State.Setup || _state == State.Intro || _state == State.Ready) && SetupError() == null;
            if (GUILayout.Button("Test impact", GUILayout.Width(100f))) RunTest();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            var s = haptics.Last;
            GUILayout.Label($"<size=12>hand {s.ampHand:0.00} ×{s.gateHand:0}   env {s.ampEnv:0.00} ×{s.gateEnv:0}   R {s.output:0.00} L {s.outputLeft:0.00}   {haptics.RateHz:0.0} Hz   analysis {s.latencyMs:0.00} ms   filter ~{s.filterDelayMs:0.0} ms" +
                            (string.IsNullOrEmpty(haptics.LastError) ? "" : $"   <color=red>{haptics.LastError}</color>") + "</size>", _style);
            if (CurrentStudy && (_state == State.Setup || _state == State.Test))
            {
                GUILayout.Label($"Next test  {EventStudyPlan.Pilot3Stimuli[_testStimulus % 3]}    Max gain  {MaxStudyGain:0.00}", _style);
                if (_testLabel != null)
                    GUILayout.Label($"Last test  {_testLabel}    Peak before clamp  {_testPeak:0.00}    Clipped frames  {_testClips}", _style);
            }
        }

        void SessionGui()
        {
            if (_cursor < _plan.Count)
            {
                var t = _plan[_cursor];
                GUILayout.Label($"P{participant:00}  trial {t.number} / {_plan.Count}   {BlockLabel(t)} ({t.kind})", _bold);
                if (!IsExp1 || _showConditions) GUILayout.Label($"<b>{t.Code}</b>", _style);
                string phase = _state == State.Running && (!IsExp1 || _showConditions) ? $"running ({_phase}, {Time.timeAsDouble - _start:0.0} s)" : _state.ToString();
                GUILayout.Label($"{phase}   hands {(rig.HandsInPlace ? "in place" : "OFF")}   gaze {(rig.HeadOnFixation ? "on marker" : "AWAY")}   yaw {rig.HeadYawFromFixation:0}°", _style);
            }
            else
            {
                GUILayout.Label("Session finished.", _bold);
                GUILayout.Label("Interview (write the answers into interview.txt in the session folder):", _style);
                foreach (var q in InterviewQuestions) GUILayout.Label("  " + q, _style);
            }
            if (!IsExp1 || _showConditions) CalibrationGui();
            GUILayout.BeginHorizontal();
            GUI.enabled = _state == State.Ready || _state == State.Intro;
            if (GUILayout.Button("Start trial (Enter)", GUILayout.Height(28f))) { if (_state == State.Intro) Enter(State.Ready); else BeginTrial(); }
            if (GUILayout.Button("Skip trial", GUILayout.Height(28f))) SkipTrial();
            GUI.enabled = _state == State.Running;
            if (GUILayout.Button("Abort + redo (R)", GUILayout.Height(28f))) AbortTrial();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            TutorialGui();
            GUILayout.Label($"<size=12>{_dir}</size>", _style);
            if (!IsExp1 || _showConditions) PlanList(_plan, _cursor);
        }

        void PlanList(List<EventTrial> plan, int current)
        {
            var sb = new StringBuilder();
            int last = -1, from = Mathf.Max(0, current - 3), to = Mathf.Min(plan.Count, (current < 0 ? 0 : current) + 14);
            for (int i = from; i < to; i++)
            {
                var t = plan[i];
                if (t.block != last) { sb.Append($"<b>{BlockLabel(t)}</b>\n"); last = t.block; }
                string mark = i == current ? "> " : i < current ? "x " : "   ";
                sb.Append($"{mark}{t.number,3}  {t.Code}\n");
            }
            GUILayout.Label($"<size=12>{sb}</size>", _style);
        }

        float Minutes(List<EventTrial> plan)
        {
            int enabled = 0;
            foreach (var it in items) if (Uses(it)) enabled++;
            float s = 0f;
            foreach (var t in plan)
            {
                float time = UsesMonitor ? exp2ReadySec + (t.goAt > 0f ? t.goAt + 0.5f : t.eventAt) + MonitorPostSec :
                    (fixedCueTiming ? cueDelaySec : baselineSec + 3f) + 1.5f + postSec;
                s += time + (t.Rated ? 5f * enabled : 3f);
            }
            return s / 60f + (mode != Mode.Study1 ? 3f : 8f);
        }
    }
}
