using System;
using System.Collections.Generic;
using System.Text;

namespace HapticLens
{
    /// <summary>Is there a solid path for vibration from the impact plate to the handle the user holds?</summary>
    public enum EventConnectivity { Connected, Disconnected }

    /// <summary>Who releases the ball / hammer: the user's trigger, or the automatic dispenser.</summary>
    public enum EventCausation { Self, External, Unknown }

    /// <summary>Pilot 3: what happens at the event. NoImpact: nothing falls (catch trial).</summary>
    public enum EventHapticCondition { ImpactHaptic, ImpactOnly, NoImpact }

    /// <summary>Where the plate is at the moment of impact: in front (in view) or behind (out of view, heard only).</summary>
    public enum EventVisibility { InView, OutOfView }

    /// <summary>
    /// The motor of the handle: Idle (off), Operating (running, its own vibration in the hands) or OperatingSilentHand
    /// (running and heard / seen, but its vibration is not delivered: the diagnostic condition of Study 1).
    /// </summary>
    public enum EventDeviceState { Idle, Operating, OperatingSilentHand }

    /// <summary>The event at the plate: a steel ball dropped from the hopper (single impact), the pendulum hammer
    /// swinging down onto the plate (study 1), a motor-driven hammer striking the plate several times (repeated
    /// impact), or a small machine on the plate that runs for a while on its own (continuous vibration).</summary>
    public enum EventStimulus { Ball, Pendulum, Hammer, Machine }

    /// <summary>Practice (rated, not analysed), Main (the 4 x 16 blocks), Diagnostic (motor runs, its vibration
    /// withheld), Detection (did the hands feel the impact?).</summary>
    public enum EventTrialKind { Practice, Main, Diagnostic, Detection }

    /// <summary>One trial of Study 1. environmentHaptics is IV5: the impact's own vibration delivered (On) or not (Off).</summary>
    [Serializable]
    public struct EventTrial
    {
        public int number;      // 1-based over the whole session
        public int block;       // 1-based position in the session
        public int round;       // pilot: repetition round 1-3 (0 = none)
        public string blockName; // A-D for the main blocks, P (practice), X (diagnostic), T (detection)
        public EventTrialKind kind;
        public EventConnectivity connectivity;
        public EventCausation causation;
        public EventVisibility visibility;
        public EventDeviceState device;
        public bool environmentHaptics;
        public EventStimulus stimulus;
        public bool sound;      // pilot 2: the impact is audible (spatial sound at the plate)
        public bool triggerHidden; // pilot 1b: the drop button on the left is not shown (the cue lamp is at the marker)
        public bool noImpact;   // pilot 3: nothing falls (Event-Haptic condition No Impact)
        public bool sourceKnown; // experiment 2: the monitor shows the icon of the source (else a neutral icon)
        public bool temporalCue; // experiment 2: the monitor counts 3, 2, 1 before the event
        public float eventAt;   // experiment 2: the event (impact / onset) this many seconds after the start (0 = not used)

        public EventHapticCondition EventHaptic => noImpact ? EventHapticCondition.NoImpact
            : environmentHaptics ? EventHapticCondition.ImpactHaptic : EventHapticCondition.ImpactOnly;

        public bool MotorRuns => device != EventDeviceState.Idle;
        public bool HandHaptics => device == EventDeviceState.Operating;
        public bool Rated => kind != EventTrialKind.Detection;

        public string Code =>
            $"{(connectivity == EventConnectivity.Connected ? "Con" : "Dis")}-{(causation == EventCausation.Self ? "Self" : causation == EventCausation.External ? "Ext" : "Unk")}-" +
            $"{(visibility == EventVisibility.InView ? "In" : "Out")}-{device}-{(environmentHaptics ? "On" : "Off")}-{stimulus}" + (sound ? "-Snd" : "") + (triggerHidden && causation != EventCausation.Unknown && eventAt <= 0f ? "-NoBtn" : "") + (noImpact ? "-NoImpact" : "") +
            (eventAt > 0f ? $"-{(sourceKnown ? "Known" : "Unknown")}-{(temporalCue ? "Cued" : "Uncued")}-T{eventAt:0}" : "");

        /// <summary>Same situation apart from the haptics (On / Off twins).</summary>
        public bool SameSituation(in EventTrial o) =>
            connectivity == o.connectivity && causation == o.causation && visibility == o.visibility && device == o.device && stimulus == o.stimulus && sound == o.sound && triggerHidden == o.triggerHidden
            && sourceKnown == o.sourceKnown && temporalCue == o.temporalCue;
    }

    /// <summary>
    /// Study 1 plan. Within subjects; Connectivity x Causation are blocked (the participant has to understand the
    /// situation: what is bolted to what, who drops the ball), the rest is randomised inside each block:
    /// <list type="bullet">
    /// <item>Practice: 2 rated trials before the first block (left out of the analysis).</item>
    /// <item>Main: 4 blocks of 16 = Visibility x Device (Idle, Operating) x EnvironmentHaptics x Stimulus.
    /// A = Disconnected / External, B = Disconnected / Self, C = Connected / External, D = Connected / Self.
    /// Block order from the Williams design for 4 (row = (participant - 1) mod 4: ABDC, BCAD, CDBA, DACB), so every
    /// block is in every position once and follows every other block once over 4 participants.</item>
    /// <item>Inside a block the order is shuffled with the participant's seed under three rules: the On / Off twins of
    /// one situation never follow each other directly, no more than 3 On (or Off) in a row, no more than 3 of the same
    /// stimulus in a row.</item>
    /// <item>Diagnostic (after the main blocks): Disconnected, the motor runs but its vibration is withheld:
    /// Visibility x EnvironmentHaptics x Stimulus = 8 per causation, as two mini blocks (External / Self, order
    /// alternating over participants) = 16.</item>
    /// <item>Detection (optional, last): Disconnected; Visibility x Device (Idle, Operating) x EnvironmentHaptics x
    /// Stimulus = 16 per causation, two mini blocks = 32. Only "did the hands feel the impact?".</item>
    /// </list>
    /// The plan depends only on the participant number (and the two switches), so a session can be resumed anywhere.
    /// </summary>
    public static class EventStudyPlan
    {
        public const int MainTrials = 64;
        public const int PilotTrials = 48;

        /// <summary>
        /// Pilot Study 1 (one participant): Disconnected, the ball only; Causation is blocked, Visibility x Device
        /// (Idle, Operating) x EnvironmentHaptics = 8 cells shuffled inside each block (the same ordering rules as the
        /// main study); 3 rounds of two blocks, Self / External, External / Self, Self / External = 48 trials. Optional
        /// 2 practice trials first (rated, not analysed).
        /// </summary>
        /// <param name="rounds">Repetitions (pilot 1: 3; the 4-round replication: 4). Round causation order
        /// alternates: Self/External, External/Self, ...</param>
        public static List<EventTrial> MakePilot(int participant, bool practice = true, int rounds = 3)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            if (practice)
            {
                block++;
                plan.Add(Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.Self, EventVisibility.InView, EventDeviceState.Idle, true, EventStimulus.Ball));
                plan.Add(Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.External, EventVisibility.OutOfView, EventDeviceState.Operating, false, EventStimulus.Ball));
            }
            for (int r = 0; r < Math.Max(1, rounds); r++)
                foreach (var cause in RoundOrder(r))
                {
                    block++;
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                    foreach (var env in new[] { true, false })
                    {
                        var c = Cell(block, $"R{r + 1}-{cause}", EventTrialKind.Main, EventConnectivity.Disconnected, cause, vis, dev, env, EventStimulus.Ball);
                        c.round = r + 1;
                        cells.Add(c);
                    }
                    AddShuffled(plan, cells, Seed(p, block));
                }
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        /// <summary>
        /// Pilot 2: Disconnected, ball, the tool held but its motor fixed (<paramref name="device"/>, Idle by default so
        /// that no motor vibration masks the impact). Causation blocked as in pilot 1 (rounds Self/External,
        /// External/Self, Self/External); inside each block of 8: Visibility x Sound x EnvironmentHaptics, shuffled.
        /// 2 x 2 x 2 x 2 x 3 = 48 trials. Sound makes an event behind the participant noticeable without the haptics.
        /// </summary>
        public static List<EventTrial> MakePilot2(int participant, bool practice = true, EventDeviceState device = EventDeviceState.Idle)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            if (practice)
            {
                block++;
                var a = Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.Self, EventVisibility.InView, device, true, EventStimulus.Ball);
                a.sound = true;
                plan.Add(a);
                plan.Add(Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.External, EventVisibility.OutOfView, device, false, EventStimulus.Ball));
            }
            var rounds = new[]
            {
                new[] { EventCausation.Self, EventCausation.External },
                new[] { EventCausation.External, EventCausation.Self },
                new[] { EventCausation.Self, EventCausation.External },
            };
            for (int r = 0; r < rounds.Length; r++)
                foreach (var cause in rounds[r])
                {
                    block++;
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var snd in new[] { true, false })
                    foreach (var env in new[] { true, false })
                    {
                        var c = Cell(block, $"R{r + 1}-{cause}", EventTrialKind.Main, EventConnectivity.Disconnected, cause, vis, device, env, EventStimulus.Ball);
                        c.round = r + 1;
                        c.sound = snd;
                        cells.Add(c);
                    }
                    AddShuffled(plan, cells, Seed(p, block));
                }
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        /// <summary>
        /// Pilot 1b: pilot 1 (Disconnected, ball, no sound; Visibility x Device x EnvHaptics shuffled in blocks of 8)
        /// with a second blocked factor: the drop button on the left shown or hidden. Every round has the 4 blocks
        /// Self/Shown, External/Shown, Self/Hidden, External/Hidden; their order is a row of the 4 x 4 Williams square,
        /// row (participant - 1 + round) mod 4. 3 rounds x 4 blocks x 8 = 96 trials.
        /// </summary>
        public static List<EventTrial> MakePilot1b(int participant, bool practice = true, int rounds = 3)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            if (practice)
            {
                block++;
                plan.Add(Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.Self, EventVisibility.InView, EventDeviceState.Idle, true, EventStimulus.Ball));
                plan.Add(Cell(block, "P", EventTrialKind.Practice, EventConnectivity.Disconnected, EventCausation.External, EventVisibility.OutOfView, EventDeviceState.Operating, false, EventStimulus.Ball));
            }
            var causes = new[] { EventCausation.Self, EventCausation.External, EventCausation.Self, EventCausation.External };
            var hidden = new[] { false, false, true, true };
            for (int r = 0; r < Math.Max(1, rounds); r++)
            {
                int row = (p - 1 + r) % 4;
                for (int k = 0; k < 4; k++)
                {
                    int b = WilliamsRows[row][k];
                    block++;
                    string name = $"R{r + 1}-{causes[b]}-{(hidden[b] ? "Hidden" : "Shown")}";
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                    foreach (var env in new[] { true, false })
                    {
                        var c = Cell(block, name, EventTrialKind.Main, EventConnectivity.Disconnected, causes[b], vis, dev, env, EventStimulus.Ball);
                        c.round = r + 1;
                        c.triggerHidden = hidden[b];
                        cells.Add(c);
                    }
                    AddShuffled(plan, cells, Seed(p, block));
                }
            }
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        /// <summary>Williams design for 3 (rows 0-2 a Latin square, rows 3-5 its mirror): a participant takes 3 rows in a
        /// row, so every context is in every position once per participant, and over two participants every context
        /// follows every other equally often.</summary>
        static readonly int[][] Williams3 = { new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 } };

        /// <summary>Block order of a pilot 3 round, as context letters (S = Self, E = External, U = Unknown).</summary>
        public static string Pilot3Order(int participant, int round, int rounds = 1)
        {
            var row = Williams3[((Math.Max(1, participant) - 1) * rounds + round) % 6];
            var sb = new StringBuilder();
            foreach (int k in row) sb.Append("SEU"[k]);
            return sb.ToString();
        }

        /// <summary>Event times of experiment 2, seconds after the start of the trial.</summary>
        public static readonly float[] Exp2Times = { 3f, 4f, 5f, 6f, 7f, 8f };

        /// <summary>
        /// Experiment 2 (mechanism): External, out of view, disconnected, no sound, no No Impact trials, the drop button
        /// hidden, no lamps. Source information (Known: the monitor shows the source's icon / Unknown: a neutral icon) x
        /// Temporal cue (Cued: 3, 2, 1 on the monitor before the event / Uncued) x Device x Stimulus (ball, hammer,
        /// machine) = 24, the environmental haptic always on; two rounds = 48 trials, each round ordered by the rules.
        /// Event time 3-8 s after the start: in each round every (cue, source) group of six (device x stimulus) takes the
        /// six times once, so each time comes twice per cue level, and equally often with both source levels. Practice: 4 trials, one per source x cue.
        /// </summary>
        public static List<EventTrial> MakeExp2(int participant, bool practice = true, int rounds = 2)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            var rng = new Random(unchecked(p * 7919 + 211));
            int block = 0;
            if (practice)
            {
                block++;
                var stims = new[] { EventStimulus.Ball, EventStimulus.Hammer, EventStimulus.Machine, EventStimulus.Ball };
                var known = new[] { true, true, false, false };
                var cued = new[] { true, false, true, false };
                var times = new[] { 4f, 6f, 5f, 3f };
                for (int k = 0; k < 4; k++)
                    plan.Add(Exp2Cell(block, "P", EventTrialKind.Practice, known[k], cued[k], k % 2 == 0 ? EventDeviceState.Idle : EventDeviceState.Operating, true, stims[k], times[k], 0));
            }
            for (int r = 0; r < Math.Max(1, rounds); r++)
            {
                block++;
                var cells = new List<EventTrial>();
                foreach (bool cue in new[] { true, false })
                foreach (bool known in new[] { true, false })
                {
                    var t = new List<float>(Exp2Times);
                    for (int i = t.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (t[i], t[j]) = (t[j], t[i]); }
                    int k = 0;
                    foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                    foreach (var stim in Pilot3Stimuli)
                        cells.Add(Exp2Cell(block, $"R{r + 1}", EventTrialKind.Main, known, cue, dev, true, stim, t[k++], r + 1));
                }
                AddShuffled(plan, cells, Seed(p, block));
            }
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        static EventTrial Exp2Cell(int block, string name, EventTrialKind kind, bool known, bool cue, EventDeviceState dev, bool env,
                                   EventStimulus stim, float at, int round)
        {
            var c = Cell(block, name, kind, EventConnectivity.Disconnected, EventCausation.External, EventVisibility.OutOfView, dev, env, stim);
            c.triggerHidden = true;
            c.sourceKnown = known;
            c.temporalCue = cue;
            c.eventAt = at;
            c.round = round;
            return c;
        }

        /// <summary>The stimuli of pilot 3: single impact, repeated impact, continuous vibration.</summary>
        public static readonly EventStimulus[] Pilot3Stimuli = { EventStimulus.Ball, EventStimulus.Hammer, EventStimulus.Machine };

        /// <summary>
        /// Pilot 3: Disconnected, no sound. Causal context blocked (Self: the participant presses the button; External:
        /// the dispenser's arm presses the lever, blue lamps; Unknown: no button, no lamp, no arm, the event just
        /// happens). Inside each block of 36: Visibility x Device x Event-Haptic (Event+Haptic, Event only, No event) x
        /// Stimulus (ball drop, hammer, machine), ordered by the rules. 1 round x 3 blocks x 36 = 108 trials.
        /// </summary>
        public static List<EventTrial> MakePilot3(int participant, bool practice = true, int rounds = 1)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            var causes = new[] { EventCausation.Self, EventCausation.External, EventCausation.Unknown };
            if (practice)
            {
                block++;
                plan.Add(Pilot3Cell(block, "P", EventTrialKind.Practice, EventCausation.Self, EventVisibility.InView, EventDeviceState.Idle, EventHapticCondition.ImpactHaptic, EventStimulus.Ball, 0));
                plan.Add(Pilot3Cell(block, "P", EventTrialKind.Practice, EventCausation.External, EventVisibility.InView, EventDeviceState.Operating, EventHapticCondition.ImpactOnly, EventStimulus.Hammer, 0));
                plan.Add(Pilot3Cell(block, "P", EventTrialKind.Practice, EventCausation.Unknown, EventVisibility.InView, EventDeviceState.Idle, EventHapticCondition.ImpactHaptic, EventStimulus.Machine, 0));
            }
            for (int r = 0; r < Math.Max(1, rounds); r++)
            {
                var row = Williams3[((p - 1) * rounds + r) % 6];
                foreach (int k in row)
                {
                    block++;
                    var cause = causes[k];
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                    foreach (EventHapticCondition ev in Enum.GetValues(typeof(EventHapticCondition)))
                    foreach (var stim in Pilot3Stimuli)
                        cells.Add(Pilot3Cell(block, rounds > 1 ? $"R{r + 1}-{cause}" : cause.ToString(), EventTrialKind.Main, cause, vis, dev, ev, stim, r + 1));
                    AddShuffled(plan, cells, Seed(p, block));
                }
            }
            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        static EventTrial Pilot3Cell(int block, string name, EventTrialKind kind, EventCausation cause, EventVisibility vis,
                                     EventDeviceState dev, EventHapticCondition ev, EventStimulus stim, int round)
        {
            var c = Cell(block, name, kind, EventConnectivity.Disconnected, cause, vis, dev, ev == EventHapticCondition.ImpactHaptic, stim);
            c.noImpact = ev == EventHapticCondition.NoImpact;
            c.triggerHidden = cause == EventCausation.Unknown;
            c.round = round;
            return c;
        }

        /// <summary>Causation order of round r (0-based): Self/External, External/Self, alternating.</summary>
        static EventCausation[] RoundOrder(int r) => r % 2 == 0
            ? new[] { EventCausation.Self, EventCausation.External }
            : new[] { EventCausation.External, EventCausation.Self };

        public static readonly string[] BlockNames = { "A", "B", "C", "D" };
        static readonly EventConnectivity[] BlockCon = { EventConnectivity.Disconnected, EventConnectivity.Disconnected, EventConnectivity.Connected, EventConnectivity.Connected };
        static readonly EventCausation[] BlockCause = { EventCausation.External, EventCausation.Self, EventCausation.External, EventCausation.Self };

        /// <summary>Williams design for 4 blocks (indices into A-D).</summary>
        public static readonly int[][] WilliamsRows =
        {
            new[] { 0, 1, 3, 2 }, new[] { 1, 2, 0, 3 }, new[] { 2, 3, 1, 0 }, new[] { 3, 0, 2, 1 },
        };

        public static int Group(int participant) => (Math.Max(1, participant) - 1) % 4 + 1;

        public static string BlockOrder(int participant)
        {
            var sb = new StringBuilder();
            foreach (int b in WilliamsRows[Group(participant) - 1]) sb.Append(BlockNames[b]);
            return sb.ToString();
        }

        public static void Describe(string name, out EventConnectivity con, out EventCausation cause)
        {
            int i = Array.IndexOf(BlockNames, name);
            con = i >= 0 ? BlockCon[i] : EventConnectivity.Disconnected;
            cause = i >= 0 ? BlockCause[i] : EventCausation.External;
        }

        public static List<EventTrial> Make(int participant, bool practice = true, bool diagnostic = true, bool detection = true)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            var row = WilliamsRows[Group(p) - 1];

            if (practice)
            {
                block++;
                var c0 = BlockCause[row[0]];
                plan.Add(Cell(block, "P", EventTrialKind.Practice, BlockCon[row[0]], c0, EventVisibility.InView, EventDeviceState.Idle, true, EventStimulus.Ball));
                plan.Add(Cell(block, "P", EventTrialKind.Practice, BlockCon[row[0]], c0, EventVisibility.OutOfView, EventDeviceState.Operating, false, EventStimulus.Pendulum));
            }

            foreach (int b in row)
            {
                block++;
                var cells = new List<EventTrial>();
                foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                foreach (var env in new[] { true, false })
                foreach (EventStimulus stim in Enum.GetValues(typeof(EventStimulus)))
                    cells.Add(Cell(block, BlockNames[b], EventTrialKind.Main, BlockCon[b], BlockCause[b], vis, dev, env, stim));
                AddShuffled(plan, cells, Seed(p, block));
            }

            var causes = p % 2 == 1 ? new[] { EventCausation.External, EventCausation.Self } : new[] { EventCausation.Self, EventCausation.External };
            if (diagnostic)
                foreach (var cause in causes)
                {
                    block++;
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var env in new[] { true, false })
                    foreach (EventStimulus stim in Enum.GetValues(typeof(EventStimulus)))
                        cells.Add(Cell(block, "X", EventTrialKind.Diagnostic, EventConnectivity.Disconnected, cause, vis, EventDeviceState.OperatingSilentHand, env, stim));
                    AddShuffled(plan, cells, Seed(p, block));
                }

            if (detection)
                foreach (var cause in causes)
                {
                    block++;
                    var cells = new List<EventTrial>();
                    foreach (EventVisibility vis in Enum.GetValues(typeof(EventVisibility)))
                    foreach (var dev in new[] { EventDeviceState.Idle, EventDeviceState.Operating })
                    foreach (var env in new[] { true, false })
                    foreach (EventStimulus stim in Enum.GetValues(typeof(EventStimulus)))
                        cells.Add(Cell(block, "T", EventTrialKind.Detection, EventConnectivity.Disconnected, cause, vis, dev, env, stim));
                    AddShuffled(plan, cells, Seed(p, block));
                }

            for (int i = 0; i < plan.Count; i++)
            {
                var t = plan[i];
                t.number = i + 1;
                plan[i] = t;
            }
            return plan;
        }

        static int Seed(int participant, int block) => unchecked(participant * 7919 + block * 104729 + 17);

        static EventTrial Cell(int block, string name, EventTrialKind kind, EventConnectivity con, EventCausation cause, EventVisibility vis,
                               EventDeviceState dev, bool env, EventStimulus stim) =>
            new EventTrial
            {
                block = block, blockName = name, kind = kind, connectivity = con, causation = cause, visibility = vis,
                device = dev, environmentHaptics = env, stimulus = stim,
            };

        /// <summary>Fisher-Yates with the given seed, redrawn until the order keeps the rules (deterministic: the same
        /// seed gives the same order). Blocks above 16 cells (pilot 3: 36), where a random draw almost never keeps the
        /// rules, are built trial by trial instead: a seeded depth-first search that tries the remaining cells in a
        /// shuffled order and backs up when a rule breaks. If neither finds an order the last draw is kept.</summary>
        static void AddShuffled(List<EventTrial> plan, List<EventTrial> cells, int seed)
        {
            var rng = new Random(seed);
            var order = new List<EventTrial>(cells);
            if (cells.Count > 16 && Search(cells, rng, out var found))
            {
                plan.AddRange(found);
                return;
            }
            for (int attempt = 0; attempt < 20000; attempt++)
            {
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                if (Keeps(order)) break;
            }
            plan.AddRange(order);
        }

        static bool Search(List<EventTrial> cells, Random rng, out List<EventTrial> order)
        {
            bool mixed = false, sounds = false, envs = false;
            foreach (var c in cells)
            {
                mixed |= c.stimulus != cells[0].stimulus;
                sounds |= c.sound != cells[0].sound;
                envs |= c.environmentHaptics != cells[0].environmentHaptics;
            }
            var left = new List<EventTrial>(cells);
            order = new List<EventTrial>(cells.Count);
            int steps = 0;
            return Extend(order, left, rng, mixed, sounds, envs, ref steps);
        }

        static bool Extend(List<EventTrial> order, List<EventTrial> left, Random rng, bool mixed, bool sounds, bool envs, ref int steps)
        {
            if (left.Count == 0) return true;
            if (++steps > 500000) return false;
            var idx = new List<int>();
            for (int i = 0; i < left.Count; i++) idx.Add(i);
            for (int i = idx.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (idx[i], idx[j]) = (idx[j], idx[i]); }
            var tried = new List<EventTrial>();
            foreach (int i in idx)
            {
                var c = left[i];
                bool same = false;
                foreach (var x in tried) same |= x.Equals(c); // identical cells (none in practice) are one choice
                if (same) continue;
                tried.Add(c);
                order.Add(c);
                if (Keeps(order, mixed, sounds, envs) && Feasible(order, left, i, mixed, sounds, envs))
                {
                    left.RemoveAt(i);
                    if (Extend(order, left, rng, mixed, sounds, envs, ref steps)) return true;
                    left.Insert(i, c);
                }
                order.RemoveAt(order.Count - 1);
                if (steps > 500000) return false;
            }
            return false;
        }

        /// <summary>The ordering rules: twins (same situation, On vs Off) never adjacent; at most 3 On or Off in a row;
        /// at most 3 of one stimulus in a row (when the block has both).</summary>
        public static bool Keeps(IList<EventTrial> order)
        {
            bool mixed = false, sounds = false, envs = false;
            for (int i = 1; i < order.Count; i++)
            {
                mixed |= order[i].stimulus != order[0].stimulus;
                sounds |= order[i].sound != order[0].sound;
                envs |= order[i].environmentHaptics != order[0].environmentHaptics;
            }
            return Keeps(order, mixed, sounds, envs);
        }

        /// <summary>Can the cells left (all but <paramref name="skip"/>) still follow <paramref name="order"/>? No
        /// Impact cells need a gap between each other; a run of 3 needs a cell of another kind after it.</summary>
        static bool Feasible(List<EventTrial> order, List<EventTrial> left, int skip, bool mixed, bool sounds, bool envs)
        {
            int n = left.Count - 1;
            if (n <= 0) return true;
            int noImpact = 0, on = 0, snd = 0;
            var stim = new int[4];
            for (int i = 0; i < left.Count; i++)
            {
                if (i == skip) continue;
                var c = left[i];
                if (c.noImpact) noImpact++;
                if (c.environmentHaptics) on++;
                if (c.sound) snd++;
                stim[(int)c.stimulus]++;
            }
            var last = order[order.Count - 1];
            if (noImpact > (last.noImpact ? n / 2 : (n + 1) / 2)) return false;
            if (envs && (!RoomFor(order, t => t.environmentHaptics ? 1 : 0, 1, on, n) || !RoomFor(order, t => t.environmentHaptics ? 1 : 0, 0, n - on, n))) return false;
            if (sounds && (!RoomFor(order, t => t.sound ? 1 : 0, 1, snd, n) || !RoomFor(order, t => t.sound ? 1 : 0, 0, n - snd, n))) return false;
            if (mixed)
                for (int k = 0; k < stim.Length; k++)
                    if (!RoomFor(order, t => (int)t.stimulus, k, stim[k], n)) return false;
            return true;
        }

        /// <summary><paramref name="count"/> cells of kind <paramref name="kind"/> among the <paramref name="n"/> left fit in
        /// runs of at most 3 (the run at the end of the order counts).</summary>
        static bool RoomFor(List<EventTrial> order, Func<EventTrial, int> key, int kind, int count, int n)
        {
            int run = 0;
            for (int i = order.Count - 1; i >= 0 && key(order[i]) == kind; i--) run++;
            return count <= (3 - run) + 3 * (n - count);
        }

        /// <summary>The rules with the varying factors given (a part of a block does not show them).</summary>
        static bool Keeps(IList<EventTrial> order, bool mixed, bool sounds, bool envs)
        {
            for (int i = 1; i < order.Count; i++)
                if (order[i].SameSituation(order[i - 1])) return false;
            for (int i = 1; i < order.Count; i++)
                if (order[i].noImpact && order[i - 1].noImpact) return false;
            // a run rule applies only to a factor that varies inside the block
            return (!envs || MaxRun(order, t => t.environmentHaptics ? 1 : 0) <= 3) && (!sounds || MaxRun(order, t => t.sound ? 1 : 0) <= 3)
                   && (!mixed || MaxRun(order, t => (int)t.stimulus) <= 3);
        }

        static int MaxRun(IList<EventTrial> list, Func<EventTrial, int> key)
        {
            int best = 0, run = 0, last = int.MinValue;
            foreach (var t in list)
            {
                int k = key(t);
                run = k == last ? run + 1 : 1;
                last = k;
                if (run > best) best = run;
            }
            return best;
        }

        public const string CsvHeader = "participant,group,trial,block,block_name,round,kind,code,connectivity,causation,visibility,device,env_haptics,stimulus,sound,trigger,event_haptic,source_info,temporal_cue,event_at";

        public static void AppendCsv(StringBuilder sb, int participant, EventTrial t)
        {
            sb.Append(participant).Append(',').Append(Group(participant)).Append(',').Append(t.number).Append(',').Append(t.block).Append(',')
              .Append(t.blockName).Append(',').Append(t.round).Append(',').Append(t.kind).Append(',').Append(t.Code).Append(',').Append(t.connectivity).Append(',')
              .Append(t.causation).Append(',').Append(t.visibility).Append(',').Append(t.device).Append(',')
              .Append(t.environmentHaptics ? "On" : "Off").Append(',').Append(t.stimulus).Append(',').Append(t.sound ? "On" : "Off").Append(',').Append(t.triggerHidden ? "Hidden" : "Shown").Append(',').Append(t.EventHaptic).Append(',')
              .Append(t.eventAt > 0f ? (t.sourceKnown ? "Known" : "Unknown") : "").Append(',').Append(t.eventAt > 0f ? (t.temporalCue ? "Cued" : "Uncued") : "").Append(',')
              .Append(t.eventAt > 0f ? t.eventAt.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "");
        }
    }
}
