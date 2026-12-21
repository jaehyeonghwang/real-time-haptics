using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
using UnityEngine.InputSystem;
#endif

namespace HapticLens
{
    /// <summary>
    /// Runs the region comparison as an experiment (within subjects: the conditions that are on x 3 scenes; default
    /// Eye, Hand, World, Switch - Around is off).
    /// <list type="bullet">
    /// <item>Plan from the participant number: scene order from the 6 orders of 3 scenes (balanced over 6 participants),
    /// condition order in each scene block from a balanced design for the conditions that are on (four: 4 x 4 Williams;
    /// three: all 6 orders, Williams for an odd number), its row chosen by participant and scene; with more repetitions
    /// the next pass runs the row backwards. Optional practice trial (no vibration) before each scene block.</item>
    /// <item>Trial: the scene is loaded fresh (its background loop starts at 0), the condition is set and locked, the
    /// panel, toasts, condition keys and scene keys are off (the participant does not know the condition), the haptics
    /// log is named after participant / trial / condition. After loopsPerTrial background loops (else trialSec) the lobby comes back.</item>
    /// <item>Rating in the lobby: one item per page, 1..scalePoints; thumbstick left / right, trigger confirms,
    /// B goes back. Desktop: arrows or digits, Enter / Space, Backspace.</item>
    /// <item>Experimenter: the desktop (game view) shows the session, the current condition and the controls:
    /// Space starts the next trial, R aborts the running trial (it is run again), the session can be resumed from any
    /// trial number.</item>
    /// <item>Output: HapticLensLogs/experiment/P&lt;nn&gt;_&lt;date&gt;/ with session.txt, plan.csv, trials.csv
    /// (one row per trial: condition, ratings, response times, haptics log) and the per-trial haptics logs.</item>
    /// </list>
    /// Lives in the lobby scene and survives the scene changes (one instance).
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class RegionExperiment : MonoBehaviour
    {
        [Serializable]
        public class SceneTask
        {
            public string scene;
            public string title;
            [TextArea(2, 4)] public string task;
            [Tooltip("Background loop of the scene, seconds (used when the scene has no RegionWorkCue).")]
            public float loopSec;
        }

        [Serializable]
        public class RatingItem
        {
            public string key;
            [TextArea(2, 3)] public string question;
            public string low = "전혀 아니다";
            public string high = "매우 그렇다";
        }

        public struct Trial
        {
            public int number;      // 1-based, practice trials included
            public int block;       // scene block, 1-based
            public int sceneIndex;
            public bool practice;
            public RegionCondition condition;
            public int repetition;  // 1-based
        }

        [Header("Session (the experimenter sets these on the desktop before starting)")]
        public int participant = 1;
        [Tooltip("Resume a session: first trial to run (1-based, as numbered in plan.csv).")]
        public int firstTrial = 1;
        [Range(1, 3)] public int repetitions = 1;
        [Tooltip("Conditions to run (Eye, Hand, Around, World, Switch). The plan is a balanced design for the conditions " +
                 "that are on (four: Williams 4 x 4; three: all six orders). Default: Eye, Hand, World, Switch (Around off).")]
        public bool[] runConditions = (bool[])DefaultSet.Clone();
        [Tooltip("A trial without vibration before each scene block, to learn the tools.")]
        public bool practice = true;
        [Tooltip("Trial length in background loops of the scene (the work / rest cue complements itself on every second " +
                 "loop, so an even number puts every background event once into work and once into rest). 0 = trialSec.")]
        [Min(0)] public int loopsPerTrial = 0;
        [Tooltip("Seconds per trial when loopsPerTrial is 0 (the experimenter panel offers 30 and 60).")]
        [Min(5f)] public float trialSec = 60f;
        [Min(5f)] public float practiceSec = 30f;

        [Header("Stimulus")]
        [Tooltip("Also play the vibration as sound (off for the experiment: the sound would give the condition away).")]
        public bool audioActuator = false;
        [Tooltip("Area compensation of the region controller in every trial (-1 = keep the scene's value).")]
        public float areaCompensation = -1f;
        [Tooltip("Thumbstick turning / moving off in every scene: the participant stays where the scene puts them.")]
        public bool disableLocomotion = true;

        [Header("Scenes")]
        public string lobbyScene = "ExperimentLobby";
        public SceneTask[] scenes =
        {
            new SceneTask { scene = "RailwaySite", title = "철도 공사 현장",
                task = "오른쪽 상자 위의 로터리 해머를 그립으로 잡고, 트리거를 당겨 앞 왼쪽의 기둥을 뚫으세요.\n도구는 일정한 간격으로 멈췄다가 다시 작동합니다('대기 구간 시작' / '대기 구간 종료'가 잠깐 뜹니다). 시행 내내 도구를 들고 계속 작업해 주세요.\n주변에서 일어나는 일에도 주의를 기울여 주세요.", loopSec = 30f },
            new SceneTask { scene = "ShootingRange", title = "사격장",
                task = "앞 사대의 권총이나 기관단총을 그립으로 잡고, 트리거를 당겨 표적과 강철판을 쏘세요.\n도구는 일정한 간격으로 멈췄다가 다시 작동합니다('대기 구간 시작' / '대기 구간 종료'가 잠깐 뜹니다). 시행 내내 도구를 들고 계속 작업해 주세요.\n주변에서 일어나는 일에도 주의를 기울여 주세요.", loopSec = 20f },
            new SceneTask { scene = "Workshop", title = "작업장",
                task = "작업대의 드릴, 그라인더, 샌더를 그립으로 잡고, 트리거를 당겨 나무판과 쇠막대를 작업하세요.\n도구는 일정한 간격으로 멈췄다가 다시 작동합니다('대기 구간 시작' / '대기 구간 종료'가 잠깐 뜹니다). 시행 내내 도구를 들고 계속 작업해 주세요.\n주변에서 일어나는 일에도 주의를 기울여 주세요.", loopSec = 30f },
        };

        [Header("Questionnaire")]
        [Range(3, 11)] public int scalePoints = 7;
        public RatingItem[] items =
        {
            new RatingItem { key = "harmony", question = "진동이 장면에서 일어나는 일과 잘 맞았다." },
            new RatingItem { key = "tool", question = "손에 든 도구를 쓸 때의 진동이 실감 났다." },
            new RatingItem { key = "surround", question = "보이지 않는 곳에서 일어난 일을 진동으로 알아챌 수 있었다." },
            new RatingItem { key = "distraction", question = "필요 없는 진동이 거슬렸다." },
            new RatingItem { key = "presence", question = "그 장소에 실제로 있는 것 같았다." },
            new RatingItem { key = "overall", question = "이번 진동이 전반적으로 마음에 들었다." },
        };

        [Header("Output")]
        [Tooltip("Empty = Application.persistentDataPath/HapticLensLogs/experiment")]
        public string folder = "";
        public Material colorMaterial;
        [Tooltip("Show the running condition on the desktop (the participant never sees it).")]
        public bool showConditionToExperimenter = true;

        enum State { Setup, Ready, Running, Rating, Done }

        static RegionExperiment s_instance;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // 6 orders of 3 scenes (each scene in each position twice, each pair of neighbours in both directions)
        static readonly int[][] SceneOrders =
        {
            new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 },
            new[] { 2, 1, 0 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
        };
        // Williams design for 4 conditions: each condition once in each position, each one follows every other once
        static readonly int[][] ConditionOrders =
        {
            new[] { 0, 1, 3, 2 }, new[] { 1, 2, 0, 3 }, new[] { 2, 3, 1, 0 }, new[] { 3, 0, 2, 1 },
        };
        // Williams design for 3 conditions (odd: two Latin squares = all 6 orders): each condition twice in each
        // position, each one follows every other twice. Indices into the list of conditions that are run.
        static readonly int[][] ConditionOrders3 =
        {
            new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 },
            new[] { 2, 1, 0 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
        };

        State _state = State.Setup;
        List<Trial> _plan = new List<Trial>();
        int _cursor;
        bool _configured;
        float _duration;
        DateTime _trialStart;
        string _hapticsLog = "";
        float _comp = -1f; // area compensation of the trial (read in the trial scene; the row is written in the lobby)
        string _dir;
        StreamWriter _trials;
        RegionExperimentScreen _screen;

        // rating
        int _item, _selected;
        int[] _ratings;
        float[] _rts;
        float _itemShownAt;

        // input
        float _armedAt;
        bool _confirmWas = true, _backWas = true;
        int _stickDir;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
        InputAction _stick, _confirm, _back;
#endif

        // experimenter GUI
        string _pText, _firstText;
        static readonly float[] TrialChoices = { 30f, 60f };
        GUIStyle _style, _bold;

        public static RegionExperiment Instance => s_instance;
        public bool Running => _state == State.Running;

        // ------------------------------------------------------------------ plan

        /// <summary>
        /// Plan of a participant for the given conditions (all when null). The condition order of each scene block comes
        /// from a balanced design for that number of conditions: Williams 4 x 4 for four, all six orders (Williams for an
        /// odd number) for three, a rotation otherwise. The row is taken by (participant + scene), so every scene gets
        /// every row over 4 (four conditions) or 6 (three) participants and the blocks of one participant differ; scene
        /// orders repeat every 6 participants, so four conditions are complete over 12, three over 6.
        /// </summary>
        public static List<Trial> MakePlan(int participant, int sceneCount, int repetitions, bool practice, IList<RegionCondition> conditions = null)
        {
            var conds = new List<RegionCondition>();
            if (conditions == null || conditions.Count == 0)
                for (int c = 0; c < RegionHapticsController.ConditionCount; c++) conds.Add((RegionCondition)c);
            else conds.AddRange(conditions);
            int n = conds.Count;

            var plan = new List<Trial>();
            int p = Mathf.Max(0, participant - 1);
            int[] sceneOrder = new int[sceneCount];
            for (int i = 0; i < sceneCount; i++)
                sceneOrder[i] = sceneCount == 3 ? SceneOrders[p % 6][i] : (i + p) % sceneCount;
            for (int b = 0; b < sceneCount; b++)
            {
                if (practice)
                    plan.Add(new Trial { number = plan.Count + 1, block = b + 1, sceneIndex = sceneOrder[b], practice = true, condition = RegionCondition.World, repetition = 0 });
                // Row by scene: every scene gets every order over the participants (the blocks of one participant differ).
                int[] row = OrderRow(n, p + sceneOrder[b]);
                for (int r = 0; r < repetitions; r++)
                {
                    for (int k = 0; k < n; k++)
                    {
                        int c = r % 2 == 0 ? row[k] : row[n - 1 - k];
                        plan.Add(new Trial { number = plan.Count + 1, block = b + 1, sceneIndex = sceneOrder[b], practice = false, condition = conds[c], repetition = r + 1 });
                    }
                }
            }
            return plan;
        }

        /// <summary>Order (indices 0..n-1) of row <paramref name="index"/> of the balanced design for n conditions.</summary>
        static int[] OrderRow(int n, int index)
        {
            if (n == 4) return ConditionOrders[index % 4];
            if (n == 3) return ConditionOrders3[index % 6];
            var row = new int[n];
            for (int k = 0; k < n; k++) row[k] = (k + index) % n;
            return row;
        }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            if (s_instance != null && s_instance != this)
            {
                Destroy(gameObject); // the lobby is loaded again: the running session keeps its own instance
                return;
            }
            s_instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            _screen = new RegionExperimentScreen(transform, colorMaterial, 11);
            _pText = participant.ToString(Inv);
            _firstText = firstTrial.ToString(Inv);
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _stick = new InputAction("Experiment stick", InputActionType.Value, expectedControlType: "Vector2");
            _stick.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
            _stick.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
            _confirm = new InputAction("Experiment confirm", InputActionType.Button);
            _confirm.AddBinding("<XRController>{RightHand}/{TriggerButton}");
            _confirm.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
            _back = new InputAction("Experiment back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
            _stick.Enable();
            _confirm.Enable();
            _back.Enable();
#endif
            ApplySceneSettings(SceneManager.GetActiveScene());
        }

        void OnDestroy()
        {
            if (s_instance != this) return;
            s_instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _trials?.Dispose();
            _trials = null;
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            _stick?.Dispose();
            _confirm?.Dispose();
            _back?.Dispose();
#endif
        }

        public void StartSession()
        {
            _plan = SessionPlan();
            _cursor = FirstIndex(_plan);
            string root = string.IsNullOrEmpty(folder) ? Path.Combine(Application.persistentDataPath, "HapticLensLogs", "experiment") : folder;
            string only = IsDefaultSet ? "" : "_only_" + ConditionList('-');
            _dir = Path.Combine(root, $"P{participant:00}_{DateTime.Now:yyyyMMdd_HHmmss}{only}");
            Directory.CreateDirectory(_dir);

            var sb = new StringBuilder();
            sb.AppendLine($"participant={participant}");
            sb.AppendLine($"started={DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"first_trial={firstTrial}");
            sb.AppendLine($"repetitions={repetitions}");
            int nc = ActiveConditions().Count;
            sb.AppendLine($"conditions={ConditionList(' ')}");
            sb.AppendLine($"design={(nc == 4 ? "Williams 4x4" : nc == 3 ? "Williams 3 (all 6 orders)" : "rotation")}, " +
                          $"row = (participant - 1 + scene index) mod {(nc == 4 ? 4 : nc == 3 ? 6 : Math.Max(1, nc))}");
            sb.AppendLine($"practice={practice}");
            sb.AppendLine($"loops_per_trial={loopsPerTrial}");
            if (loopsPerTrial > 0)
                foreach (var st in scenes) sb.AppendLine($"trial_sec_{st.scene}={(loopsPerTrial * st.loopSec).ToString(Inv)} (loop {st.loopSec.ToString(Inv)} s; the scene's RegionWorkCue overrides)");
            else sb.AppendLine($"trial_sec={trialSec.ToString(Inv)}");
            sb.AppendLine("work_cue=work / rest blocks of the background loop, complemented on the next loop (column work_phase of the region logs: 1 work, 0 rest); the tools stop by themselves in rest blocks (trig_* = trigger as pulled)");
            sb.AppendLine($"practice_sec={practiceSec.ToString(Inv)}");
            sb.AppendLine($"audio_actuator={audioActuator}");
            sb.AppendLine($"area_compensation={(areaCompensation >= 0f ? areaCompensation.ToString(Inv) : "scene")}");
            sb.AppendLine($"scale_points={scalePoints}");
            for (int i = 0; i < items.Length; i++) sb.AppendLine($"item_{items[i].key}={items[i].question} [1 {items[i].low} .. {scalePoints} {items[i].high}]");
            File.WriteAllText(Path.Combine(_dir, "session.txt"), sb.ToString(), new UTF8Encoding(true));

            sb.Clear().AppendLine("participant,trial,block,scene,condition,practice,repetition");
            foreach (var t in _plan)
                sb.Append(participant).Append(',').Append(t.number).Append(',').Append(t.block).Append(',').Append(scenes[t.sceneIndex].scene).Append(',')
                  .Append(t.practice ? "none" : t.condition.ToString()).Append(',').Append(t.practice ? 1 : 0).Append(',').Append(t.repetition).AppendLine();
            File.WriteAllText(Path.Combine(_dir, "plan.csv"), sb.ToString(), new UTF8Encoding(true));

            _trials = new StreamWriter(Path.Combine(_dir, "trials.csv"), false, new UTF8Encoding(true));
            sb.Clear().Append("participant,trial,block,scene,condition,practice,repetition,status,start,end,duration_s,area_comp");
            foreach (var it in items) sb.Append(',').Append(it.key);
            foreach (var it in items) sb.Append(",rt_").Append(it.key);
            sb.Append(",haptics_log");
            _trials.WriteLine(sb.ToString());
            _trials.Flush();

            Debug.Log($"[HapticLens] Experiment P{participant:00}: {_plan.Count} trials, from trial {_cursor + 1}. Output {_dir}");
            Enter(_cursor >= _plan.Count ? State.Done : State.Ready);
        }

        void Enter(State s)
        {
            _state = s;
            _armedAt = Time.unscaledTime + 0.6f;
            ShowPage();
        }

        // ------------------------------------------------------------------ trials

        void BeginTrial()
        {
            if (_cursor >= _plan.Count) { Enter(State.Done); return; }
            var t = _plan[_cursor];
            string scene = scenes[t.sceneIndex].scene;
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[HapticLens] Scene '{scene}' is not in the build settings (HapticLens/Region Scenarios/Build All).");
                return;
            }
            _configured = false;
            _hapticsLog = "";
            _duration = TrialSeconds(t, scenes[t.sceneIndex].loopSec);
            _state = State.Running;
            _screen.Hide();
            SceneManager.LoadScene(scene);
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplySceneSettings(scene);
            if (_state != State.Running || _cursor >= _plan.Count) return;
            var t = _plan[_cursor];
            if (scene.name != scenes[t.sceneIndex].scene) return;

            var controller = FindAnyObjectByType<RegionHapticsController>();
            if (controller != null)
            {
                if (t.practice) controller.enabled = false; // no vibration
                else
                {
                    controller.locked = true;
                    controller.Select(t.condition, false);
                    if (areaCompensation >= 0f) controller.areaCompensation = areaCompensation;
                    controller.folder = _dir;
                    controller.scenarioName = $"P{participant:00}_T{t.number:00}_{scenes[t.sceneIndex].scene}_{t.condition}";
                }
                _comp = t.practice ? -1f : controller.AreaCompensated ? controller.areaCompensation : 0f;
            }
            else Debug.LogWarning($"[HapticLens] No RegionHapticsController in {scene.name}.");
            var cue = FindAnyObjectByType<RegionWorkCue>();
            if (cue != null) _duration = TrialSeconds(t, cue.loopSec); // the scene's own loop is the reference
            else if (loopsPerTrial > 0) Debug.LogWarning($"[HapticLens] No RegionWorkCue in {scene.name} (rebuild the scenes): no work / rest cue.");
            _trialStart = DateTime.Now;
            _configured = true;
        }

        /// <summary>Everything that would show the condition or let the participant leave the place is off.</summary>
        void ApplySceneSettings(Scene scene)
        {
            foreach (var panel in FindObjectsByType<RegionVRPanel>(FindObjectsInactive.Include))
            {
                panel.show = false;
                panel.useAButton = false;
                panel.toggleKey = KeyCode.None;
            }
            foreach (var cycler in FindObjectsByType<RegionSceneCycler>(FindObjectsInactive.Include)) cycler.enabled = false;
            foreach (var audio in FindObjectsByType<AudioActuatorOutput>(FindObjectsInactive.Include)) audio.enabled = audioActuator;
            if (disableLocomotion)
                foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
                {
                    if (mb == null) continue;
                    string n = mb.GetType().Name;
                    if (n.Contains("TurnProvider") || n.Contains("MoveProvider") || n.Contains("TeleportationProvider") || n == "JumpProvider")
                        mb.enabled = false;
                }
        }

        void EndTrial()
        {
            var t = _plan[_cursor];
            var controller = FindAnyObjectByType<RegionHapticsController>();
            if (controller != null && !t.practice) _hapticsLog = controller.LogPath ?? "";
            var end = DateTime.Now;
            if (t.practice)
            {
                WriteRow(t, "done", end, null, null);
                _cursor++;
                SceneManager.LoadScene(lobbyScene);
                Enter(_cursor >= _plan.Count ? State.Done : State.Ready);
                return;
            }
            _trialEnd = end;
            _ratings = new int[items.Length];
            _rts = new float[items.Length];
            _item = 0;
            _selected = -1;
            SceneManager.LoadScene(lobbyScene);
            Enter(State.Rating);
            _itemShownAt = Time.unscaledTime;
        }

        DateTime _trialEnd;

        /// <summary>Experimenter: stop the running trial; it is run again (the row says aborted).</summary>
        public void AbortTrial()
        {
            if (_state != State.Running) return;
            var controller = FindAnyObjectByType<RegionHapticsController>();
            if (controller != null && !_plan[_cursor].practice) _hapticsLog = controller.LogPath ?? "";
            WriteRow(_plan[_cursor], "aborted", DateTime.Now, null, null);
            SceneManager.LoadScene(lobbyScene);
            Enter(State.Ready);
        }

        /// <summary>Experimenter: leave out the next trial.</summary>
        public void SkipTrial()
        {
            if (_state != State.Ready || _cursor >= _plan.Count) return;
            _trialStart = DateTime.Now;
            _hapticsLog = "";
            WriteRow(_plan[_cursor], "skipped", _trialStart, null, null);
            _cursor++;
            Enter(_cursor >= _plan.Count ? State.Done : State.Ready);
        }

        void FinishRating()
        {
            WriteRow(_plan[_cursor], "done", _trialEnd, _ratings, _rts);
            _cursor++;
            Enter(_cursor >= _plan.Count ? State.Done : State.Ready);
        }

        void WriteRow(Trial t, string status, DateTime end, int[] ratings, float[] rts)
        {
            if (_trials == null) return;
            var sb = new StringBuilder(256);
            sb.Append(participant).Append(',').Append(t.number).Append(',').Append(t.block).Append(',').Append(scenes[t.sceneIndex].scene).Append(',')
              .Append(t.practice ? "none" : t.condition.ToString()).Append(',').Append(t.practice ? 1 : 0).Append(',').Append(t.repetition).Append(',')
              .Append(status).Append(',').Append(_trialStart.ToString("yyyy-MM-dd HH:mm:ss.fff", Inv)).Append(',')
              .Append(end.ToString("yyyy-MM-dd HH:mm:ss.fff", Inv)).Append(',').Append((end - _trialStart).TotalSeconds.ToString("0.00", Inv)).Append(',');
            sb.Append(t.practice || status == "skipped" ? "" : _comp.ToString("0.###", Inv));
            for (int i = 0; i < items.Length; i++) sb.Append(',').Append(ratings != null ? ratings[i].ToString(Inv) : "");
            for (int i = 0; i < items.Length; i++) sb.Append(',').Append(rts != null ? rts[i].ToString("0.000", Inv) : "");
            sb.Append(',').Append(Path.GetFileName(_hapticsLog ?? ""));
            _trials.WriteLine(sb.ToString());
            _trials.Flush();
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            bool ready = Time.unscaledTime >= _armedAt;
            bool confirmDown = ConfirmHeld(), backDown = BackHeld();
            bool confirm = confirmDown && !_confirmWas && ready;
            bool back = backDown && !_backWas && ready;
            _confirmWas = confirmDown;
            _backWas = backDown;
            int step = StickStep();

            switch (_state)
            {
                case State.Ready:
                    if (ready && (confirm || DesktopInput.KeyDown(KeyCode.Space) || DesktopInput.KeyDown(KeyCode.Return))) BeginTrial();
                    break;
                case State.Running:
                    if (DesktopInput.KeyDown(KeyCode.R)) { AbortTrial(); break; }
                    if (_configured && Time.timeSinceLevelLoad >= _duration) EndTrial();
                    break;
                case State.Rating:
                    UpdateRating(confirm, back, step);
                    break;
            }
            if (_state != State.Running) _screen.Follow(Camera.main);
        }

        void UpdateRating(bool confirm, bool back, int step)
        {
            int n = scalePoints;
            int before = _selected;
            if (step != 0) _selected = _selected < 0 ? n / 2 : Mathf.Clamp(_selected + step, 0, n - 1);
            if (DesktopInput.KeyDown(KeyCode.LeftArrow)) _selected = _selected < 0 ? n / 2 : Mathf.Max(0, _selected - 1);
            if (DesktopInput.KeyDown(KeyCode.RightArrow)) _selected = _selected < 0 ? n / 2 : Mathf.Min(n - 1, _selected + 1);
            for (int k = 0; k < Mathf.Min(n, 9); k++)
                if (DesktopInput.KeyDown(KeyCode.Alpha1 + k)) _selected = k;
            if (DesktopInput.KeyDown(KeyCode.Return) || DesktopInput.KeyDown(KeyCode.Space)) confirm = Time.unscaledTime >= _armedAt;
            if (DesktopInput.KeyDown(KeyCode.Backspace)) back = true;

            if (back && _item > 0)
            {
                _item--;
                _selected = _ratings[_item] - 1;
                _itemShownAt = Time.unscaledTime;
                ShowPage();
                return;
            }
            if (confirm && _selected >= 0)
            {
                _ratings[_item] = _selected + 1;
                _rts[_item] = Time.unscaledTime - _itemShownAt;
                _item++;
                _armedAt = Time.unscaledTime + 0.25f;
                if (_item >= items.Length) { FinishRating(); return; }
                _selected = -1;
                _itemShownAt = Time.unscaledTime;
                ShowPage();
                return;
            }
            if (_selected != before) ShowPage();
        }

        void ShowPage()
        {
            switch (_state)
            {
                case State.Setup:
                    _screen.ShowText("준비 중", "실험자가 설정하는 동안 잠시 기다려 주세요.", "");
                    break;
                case State.Ready:
                {
                    var t = _plan[_cursor];
                    var s = scenes[t.sceneIndex];
                    bool newBlock = _cursor == 0 || _plan[_cursor - 1].block != t.block;
                    var body = new StringBuilder();
                    if (newBlock && _cursor > 0) body.Append("새 장면입니다. 필요하면 잠시 쉬어도 됩니다.\n\n");
                    if (t.practice) body.Append("연습: 진동 없이 도구 사용법을 익힙니다.\n\n");
                    body.Append(s.task);
                    if (!t.practice) body.Append("\n\n시간이 끝나면 평가 화면으로 넘어갑니다.");
                    int rated = 0, ratedTotal = 0;
                    for (int i = 0; i < _plan.Count; i++)
                        if (!_plan[i].practice) { ratedTotal++; if (i < _cursor) rated++; }
                    string title = t.practice ? $"연습  ·  {s.title}" : $"{s.title}  ·  {rated + 1} / {ratedTotal}";
                    _screen.ShowText(title, body.ToString(), "준비되면 트리거를 당기세요");
                    break;
                }
                case State.Rating:
                {
                    var it = items[_item];
                    _screen.ShowRating($"방금 장면 평가  {_item + 1} / {items.Length}", it.question, scalePoints, _selected, $"1\n{it.low}", $"{scalePoints}\n{it.high}",
                                       _selected < 0 ? "스틱 ← → 로 고르세요" : "트리거: 확인      B: 이전 문항");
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

        // ------------------------------------------------------------------ input

        bool ConfirmHeld()
        {
#if ENABLE_INPUT_SYSTEM && HAPTICLENS_INPUTSYSTEM
            if (_confirm != null && _confirm.IsPressed()) return true;
#endif
            return Feature(XRNode.RightHand, UnityEngine.XR.CommonUsages.triggerButton) || Feature(XRNode.LeftHand, UnityEngine.XR.CommonUsages.triggerButton);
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

        /// <summary>-1 / +1 once per push of a thumbstick to the left / right (back to the middle re-arms).</summary>
        int StickStep()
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
            int dir = x > 0.6f ? 1 : x < -0.6f ? -1 : 0;
            if (Mathf.Abs(x) < 0.3f) _stickDir = 0;
            if (dir == 0 || dir == _stickDir) return 0;
            _stickDir = dir;
            return dir;
        }

        // ------------------------------------------------------------------ experimenter (desktop only; not in the headset)

        void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true, wordWrap = true };
                _bold = new GUIStyle(_style) { fontStyle = FontStyle.Bold, fontSize = 18 };
            }
            GUILayout.BeginArea(new Rect(10f, 10f, 560f, Screen.height - 20f), GUI.skin.box);
            GUILayout.Label("HapticLens region experiment (experimenter)", _bold);
            if (_state == State.Setup) SetupGui();
            else SessionGui();
            GUILayout.EndArea();
        }

        void SetupGui()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Participant", _style, GUILayout.Width(150f));
            _pText = GUILayout.TextField(_pText, GUILayout.Width(80f));
            GUILayout.Label("first trial", _style, GUILayout.Width(80f));
            _firstText = GUILayout.TextField(_firstText, GUILayout.Width(50f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Trial length", _style, GUILayout.Width(150f));
            foreach (float choice in TrialChoices)
            {
                bool on = loopsPerTrial == 0 && Mathf.Approximately(trialSec, choice);
                if (GUILayout.Toggle(on, $" {choice:0} s", _style, GUILayout.Width(70f)) && !on)
                {
                    loopsPerTrial = 0;
                    trialSec = choice;
                }
            }
            if (loopsPerTrial > 0)
            {
                var lens = new StringBuilder();
                foreach (var st in scenes) lens.Append(lens.Length > 0 ? ", " : "").Append(st.scene).Append(' ').Append((loopsPerTrial * st.loopSec).ToString("0", Inv)).Append(" s");
                GUILayout.Label($"<size=12>{loopsPerTrial} loops: {lens}</size>", _style, GUILayout.Width(300f));
            }
            GUILayout.Label($"repetitions {repetitions}", _style, GUILayout.Width(120f));
            if (GUILayout.Button("-", GUILayout.Width(28f))) repetitions = Mathf.Max(1, repetitions - 1);
            if (GUILayout.Button("+", GUILayout.Width(28f))) repetitions = Mathf.Min(3, repetitions + 1);
            GUILayout.EndHorizontal();
            practice = GUILayout.Toggle(practice, " practice trial before each scene (no vibration)", _style);
            audioActuator = GUILayout.Toggle(audioActuator, " vibration also as sound (keep off)", _style);

            if (int.TryParse(_pText, NumberStyles.Integer, Inv, out int pid) && pid > 0) participant = pid;
            if (int.TryParse(_firstText, NumberStyles.Integer, Inv, out int ft) && ft > 0) firstTrial = ft;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Run only", _style, GUILayout.Width(80f));
            EnsureRunConditions();
            for (int c = 0; c < runConditions.Length; c++) runConditions[c] = GUILayout.Toggle(runConditions[c], " " + (RegionCondition)c, _style, GUILayout.Width(90f));
            GUILayout.EndHorizontal();

            var plan = SessionPlan();
            GUILayout.Space(6f);
            GUILayout.Label($"Plan for P{participant:00} ({ConditionList(' ')}): " +
                            $"{plan.Count} trials, about {EstimateMinutes(plan):0} min", _bold);
            PlanList(plan, FirstIndex(plan));
            GUILayout.Space(6f);
            if (GUILayout.Button("Start session", GUILayout.Height(36f))) StartSession();
            if (_state == State.Setup && !_screen.Root.gameObject.activeSelf) ShowPage();
        }

        void SessionGui()
        {
            string st = _state.ToString();
            if (_cursor < _plan.Count)
            {
                var t = _plan[_cursor];
                string cond = t.practice ? "practice (no vibration)" : showConditionToExperimenter ? t.condition.ToString() : "(hidden)";
                GUILayout.Label($"P{participant:00}   trial {t.number}   ({_cursor + 1} / {_plan.Count} this session)   block {t.block}", _bold);
                GUILayout.Label($"{scenes[t.sceneIndex].scene}   <b>{cond}</b>{(t.practice ? "" : $"   rep {t.repetition}")}", _style);
                if (_state == State.Running)
                    GUILayout.Label($"Running: {Mathf.Max(0f, _duration - Time.timeSinceLevelLoad):0.0} s left", _style);
                else if (_state == State.Rating)
                    GUILayout.Label($"Rating item {_item + 1} / {items.Length}" + (_selected >= 0 ? $"   selected {_selected + 1}" : ""), _style);
                else GUILayout.Label($"{st}: the participant starts with the trigger (or Space here)", _style);
            }
            else GUILayout.Label("Session finished.", _bold);

            GUILayout.BeginHorizontal();
            GUI.enabled = _state == State.Ready;
            if (GUILayout.Button("Start trial (Space)", GUILayout.Height(30f))) BeginTrial();
            if (GUILayout.Button("Skip trial", GUILayout.Height(30f))) SkipTrial();
            GUI.enabled = _state == State.Running;
            if (GUILayout.Button("Abort + redo (R)", GUILayout.Height(30f))) AbortTrial();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label($"<size=12>{_dir}</size>", _style);
            PlanList(_plan, _cursor);
        }

        /// <summary>One entry per condition. A setting saved before Switch existed (4 entries: Eye, Hand, Around, World)
        /// keeps its values and gets Switch on.</summary>
        void EnsureRunConditions()
        {
            int n = RegionHapticsController.ConditionCount;
            if (runConditions != null && runConditions.Length == n) return;
            var next = new bool[n];
            for (int c = 0; c < n; c++) next[c] = runConditions != null && c < runConditions.Length ? runConditions[c] : c < DefaultSet.Length && DefaultSet[c];
            runConditions = next;
        }

        /// <summary>The study's set of conditions: Eye, Hand, World, Switch (Around off).</summary>
        static readonly bool[] DefaultSet = { true, true, false, true, true };

        bool IsDefaultSet
        {
            get
            {
                EnsureRunConditions();
                for (int c = 0; c < runConditions.Length; c++)
                    if (runConditions[c] != (c < DefaultSet.Length && DefaultSet[c])) return false;
                return true;
            }
        }

        string ConditionList(char sep)
        {
            var sb = new StringBuilder();
            foreach (var c in ActiveConditions()) { if (sb.Length > 0) sb.Append(sep); sb.Append(c); }
            return sb.ToString();
        }

        /// <summary>Conditions that are run, in enum order.</summary>
        List<RegionCondition> ActiveConditions()
        {
            EnsureRunConditions();
            var list = new List<RegionCondition>();
            for (int c = 0; c < runConditions.Length; c++)
                if (runConditions[c]) list.Add((RegionCondition)c);
            return list;
        }

        /// <summary>The plan of the participant: a balanced design for the conditions that are run.</summary>
        List<Trial> SessionPlan()
        {
            var conds = ActiveConditions();
            if (conds.Count == 0) return new List<Trial>();
            return MakePlan(participant, scenes.Length, repetitions, practice, conds);
        }

        /// <summary>Index of the first trial numbered firstTrial or later.</summary>
        int FirstIndex(List<Trial> plan)
        {
            int i = plan.FindIndex(t => t.number >= firstTrial);
            return i < 0 ? plan.Count : i;
        }

        void PlanList(List<Trial> plan, int current)
        {
            var sb = new StringBuilder();
            int lastBlock = -1;
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                if (t.block != lastBlock) { sb.Append($"<b>{scenes[t.sceneIndex].scene}</b>\n"); lastBlock = t.block; }
                string mark = i == current ? "> " : i < current ? "x " : "   ";
                string cond = t.practice ? "practice" : showConditionToExperimenter ? t.condition.ToString() : "?";
                sb.Append($"{mark}{t.number,2}  {cond}\n");
            }
            GUILayout.Label($"<size=13>{sb}</size>", _style);
        }

        /// <summary>Trial length: loopsPerTrial background loops (a practice trial: one loop), else trialSec / practiceSec.</summary>
        float TrialSeconds(Trial t, float loopSec)
        {
            if (loopsPerTrial > 0 && loopSec > 0f) return (t.practice ? 1 : loopsPerTrial) * loopSec;
            return t.practice ? practiceSec : trialSec;
        }

        float EstimateMinutes(List<Trial> plan)
        {
            float s = 0f;
            foreach (var t in plan)
                s += TrialSeconds(t, scenes[t.sceneIndex].loopSec) + 15f + (t.practice ? 0f : 6f * items.Length);
            return s / 60f;
        }
    }
}
