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

    /// <summary>Where the plate is at the moment of impact: in front (in view) or behind (out of view).</summary>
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
        public bool temporalCue; // automatic event with a visual countdown
        public float eventAt;   // planned automatic impact / onset in seconds from trial start (0 for Self)
        public bool exp1;       // 72-trial experiment 1 or its rear-only pilot
        public float goAt;      // Self: when the yellow lamp invites a trigger press; actual impact is recorded separately

        public string Initiation => !exp1 ? "" : causation == EventCausation.Self ? "Self" : temporalCue ? "AutoCued" : "AutoUncued";

        public EventHapticCondition EventHaptic => noImpact ? EventHapticCondition.NoImpact
            : environmentHaptics ? EventHapticCondition.ImpactHaptic : EventHapticCondition.ImpactOnly;

        public bool MotorRuns => device != EventDeviceState.Idle;
        public bool HandHaptics => device == EventDeviceState.Operating;
        public bool Rated => kind != EventTrialKind.Detection;

        public string Code => exp1
            ? $"E1-{Initiation}-{(visibility == EventVisibility.InView ? "In" : "Out")}-{device}-{(environmentHaptics ? "On" : "Off")}-{stimulus}-" +
              (causation == EventCausation.Self ? $"Go{goAt:0}" : $"T{eventAt:0}")
            :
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

        /// <summary>Williams design for 3, one row per participant for the 108-trial plan. Across six participants
        /// every context occurs twice in each position and follows every other context twice.</summary>
        static readonly int[][] Williams3 = { new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 } };

        /// <summary>One-based assignment. Six rows for the full Exp 1 and legacy Pilot 3, two orders for the
        /// rear-only pilot and Exp 2.</summary>
        public static int StudyGroup(int participant, bool exp2) => (Math.Max(1, participant) - 1) % (exp2 ? 2 : Williams3.Length) + 1;

        /// <summary>Block order of a pilot 3 round, as context letters (S = Self, E = External, U = Unknown).</summary>
        public static string Pilot3Order(int participant, int round, int rounds = 1)
        {
            var row = Williams3[((StudyGroup(participant, false) - 1) * rounds + round) % Williams3.Length];
            var sb = new StringBuilder();
            foreach (int k in row) sb.Append("SEU"[k]);
            return sb.ToString();
        }

        /// <summary>Scheduled event or go-lamp times, seconds after the start of the trial.</summary>
        public static readonly float[] Exp2Times = { 3f, 4f, 5f, 6f, 7f, 8f };

        /// <summary>Exp 1: Self, AutoCued and AutoUncued crossed with visibility, device, stimulus and environmental
        /// vibration. The two automatic conditions are interleaved in AutoA and AutoB. The short pilot keeps only
        /// rear automatic events. Every trial has an event, including trials with the environment vibration off.</summary>
        public static List<EventTrial> MakeExp1(int participant, bool practice = true, bool rearPilot = false)
        {
            int p = Math.Max(1, participant);
            int group = StudyGroup(p, rearPilot);
            bool reverse = group % 2 == 0;
            var plan = new List<EventTrial>();
            if (practice)
            {
                for (int i = rearPilot ? 1 : 0; i < 3; i++)
                for (int k = 0; k < 2; k++)
                {
                    var vis = rearPilot || k == 1 ? EventVisibility.OutOfView : EventVisibility.InView;
                    var dev = (k == 1) ^ (i == 0) ? EventDeviceState.Operating : EventDeviceState.Idle;
                    bool on = (k == 0) ^ (i == 2) ^ reverse;
                    plan.Add(Exp1Cell(1, "P", i == 0, i == 1, vis, dev, on, Pilot3Stimuli[(2 * i + k) % 3], 4 + k));
                }
            }

            int first = practice ? 2 : 1;
            int selfPosition = rearPilot ? -1 : (group - 1) / 2;
            int autoA = first + (selfPosition == 0 ? 1 : 0);
            int autoB = first + (rearPilot || selfPosition == 2 ? 1 : 2);
            // Each pair of participants shares the onset table and receives opposite first haptic assignments.
            int pair = (p - 1) / 2;
            var sections = new List<List<EventTrial>>();
            Exp1Pair(sections, new Random(Seed(pair, 21)), autoA, autoB, false, rearPilot, reverse);
            if (!rearPilot)
                Exp1Pair(sections, new Random(Seed(pair, 22)), first + selfPosition, first + selfPosition, true, false, reverse);

            // Shuffle each 12-trial Self half independently. If a previous section's tail blocks a valid next
            // section, restart the whole main order with the same assignments and a fresh permutation.
            var rng = new Random(Seed(p, 23));
            int start = plan.Count;
            for (int attempt = 0; attempt < 128; attempt++)
            {
                bool ok = true;
                foreach (var section in sections)
                    if (!TryStudyBlock(plan, section, rng, 64, rearPilot)) { ok = false; break; }
                if (ok)
                {
                    for (int i = 0; i < plan.Count; i++)
                    {
                        var t = plan[i];
                        t.number = i + 1;
                        plan[i] = t;
                    }
                    return plan;
                }
                plan.RemoveRange(start, plan.Count - start);
            }
            throw new InvalidOperationException($"No valid Exp 1 order for P{p}, rear pilot {rearPilot}.");
        }

        static void Exp1Pair(List<List<EventTrial>> sections, Random rng, int first, int second, bool self, bool rearPilot, bool reverse)
        {
            var a = new List<EventTrial>();
            var b = new List<EventTrial>();
            var times = (float[])Exp2Times.Clone();
            Shuffle(times, rng);
            var flipped = Pilot3Stimuli[rng.Next(Pilot3Stimuli.Length)];
            foreach (var vis in new[] { EventVisibility.InView, EventVisibility.OutOfView })
            {
                if (rearPilot && vis == EventVisibility.InView) continue;
                var stimuli = (EventStimulus[])Pilot3Stimuli.Clone();
                Shuffle(stimuli, rng);
                // Each set of three times includes all stimuli and both device states. Each device × stimulus
                // combination has a single planned time across the two cue levels and the On/Off twins.
                for (int i = 0; i < times.Length; i++)
                {
                    var stim = stimuli[i % stimuli.Length];
                    bool earlyGroup = i < stimuli.Length;
                    var dev = earlyGroup ^ (stim == flipped) ? EventDeviceState.Operating : EventDeviceState.Idle;
                    for (int c = 0; c < (self ? 1 : 2); c++)
                    {
                        bool cue = c == 1;
                        bool on = earlyGroup ^ (vis == EventVisibility.OutOfView) ^ cue ^ reverse;
                        a.Add(Exp1Cell(first, self ? "Self" : "AutoA", self, cue, vis, dev, on, stim, times[i]));
                        b.Add(Exp1Cell(second, self ? "Self" : "AutoB", self, cue, vis, dev, !on, stim, times[i]));
                    }
                }
            }
            if (self)
            {
                int pos = sections.FindIndex(s => s[0].block > first);
                if (pos < 0) pos = sections.Count;
                sections.Insert(pos, a);
                sections.Insert(pos + 1, b);
            }
            else { sections.Add(a); sections.Add(b); }
        }

        static EventTrial Exp1Cell(int block, string name, bool self, bool cue, EventVisibility vis,
                                   EventDeviceState dev, bool on, EventStimulus stim, float time)
        {
            var t = Cell(block, name, name == "P" ? EventTrialKind.Practice : EventTrialKind.Main, EventConnectivity.Disconnected,
                         self ? EventCausation.Self : EventCausation.External, vis, dev, on, stim);
            t.round = name == "P" ? 0 : 1;
            t.exp1 = true;
            t.triggerHidden = !self;
            t.temporalCue = cue;
            t.goAt = self ? time : 0f;
            t.eventAt = self ? 0f : time;
            return t;
        }

        /// <summary>
        /// Experiment 2: a silent, disconnected external event always occurs behind the participant. Each pair of
        /// rounds crosses source icon x countdown x device x stimulus x environmental haptics (48 trials). A situation
        /// occurs once per round, with the same onset and opposite haptics in its paired round. Each source x cue
        /// group has 3 On and 3 Off and uses the six onsets 3–8 s once each per round. Practice: 4 trials.
        /// </summary>
        public static List<EventTrial> MakeExp2(int participant, bool practice = true, int rounds = 2)
        {
            int p = Math.Max(1, participant);
            var plan = new List<EventTrial>();
            int block = 0;
            bool reverseOrder = StudyGroup(p, true) == 2;
            if (practice)
            {
                block++;
                var stims = new[] { EventStimulus.Ball, EventStimulus.Hammer, EventStimulus.Machine, EventStimulus.Ball };
                var known = new[] { true, true, false, false };
                var cued = new[] { true, false, true, false };
                var times = new[] { 4f, 6f, 5f, 3f };
                for (int k = 0; k < 4; k++)
                {
                    var device = k % 2 == 0 ? EventDeviceState.Idle : EventDeviceState.Operating;
                    bool on = (known[k] == cued[k]) ^ reverseOrder;
                    plan.Add(Exp2Cell(block, "P", EventTrialKind.Practice, known[k], cued[k], device, on, stims[k], times[k], 0));
                }
            }
            for (int r = 0; r < Math.Max(1, rounds); r++)
            {
                block++;
                var cells = new List<EventTrial>();
                // Both rounds and both members of a participant pair share the assignment. Reverse On/Off with
                // each round and each participant to balance order, while shuffling each block independently.
                var rng = new Random(Seed((p - 1) / 2, r / 2 + 1));
                bool reverse = reverseOrder ^ (r % 2 == 1);
                foreach (bool cue in new[] { true, false })
                {
                    var times = (float[])Exp2Times.Clone();
                    Shuffle(times, rng);
                    // Each half of the shuffled times contains all three stimuli. One stimulus has the opposite
                    // device assignment so neither device predicts haptics within a source × cue group.
                    var flipped = Pilot3Stimuli[rng.Next(Pilot3Stimuli.Length)];
                    foreach (bool known in new[] { true, false })
                    {
                        var stimuli = (EventStimulus[])Pilot3Stimuli.Clone();
                        Shuffle(stimuli, rng);
                        for (int i = 0; i < times.Length; i++)
                        {
                            var stim = stimuli[i % stimuli.Length];
                            bool first = i < stimuli.Length;
                            bool operating = first ^ (stim == flipped);
                            bool on = first ^ known ^ reverse;
                            var dev = operating ? EventDeviceState.Operating : EventDeviceState.Idle;
                            cells.Add(Exp2Cell(block, $"R{r + 1}", EventTrialKind.Main, known, cue, dev, on, stim, times[i], r + 1));
                        }
                    }
                }
                AddStudyBlock(plan, cells, Seed(p, r + 1));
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
                var row = Williams3[((StudyGroup(p, false) - 1) * rounds + r) % Williams3.Length];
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
                    AddStudyBlock(plan, cells, Seed(p, practice ? block - 1 : block));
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

        static void Shuffle<T>(T[] values, Random rng)
        {
            for (int i = values.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }

        // Current experiments use extra constraints and continue them across main block boundaries. Keep the
        // older shuffle below for reproducibility of the legacy plans. Practice never changes the main order.
        static void AddStudyBlock(List<EventTrial> plan, List<EventTrial> cells, int seed)
        {
            if (!TryStudyBlock(plan, cells, new Random(seed), 4096, false))
                throw new InvalidOperationException($"No valid trial order for {cells[0].blockName}, seed {seed}.");
        }

        static bool TryStudyBlock(List<EventTrial> plan, List<EventTrial> cells, Random rng, int attempts, bool rearPilot)
        {
            int start = plan.Count;
            var order = cells.ToArray();
            // Restart the block on a dead end. An invalid schedule must never be used as a fallback.
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                Shuffle(order, rng);
                for (int i = 0; i < order.Length; i++)
                {
                    int j = i;
                    while (j < order.Length && !MayAppend(plan, order[j], rearPilot)) j++;
                    if (j == order.Length) break;
                    (order[i], order[j]) = (order[j], order[i]);
                    plan.Add(order[i]);
                }
                if (plan.Count == start + order.Length) return true;
                plan.RemoveRange(start, plan.Count - start);
            }
            return false;
        }

        static bool MayAppend(List<EventTrial> plan, EventTrial trial, bool rearPilot)
        {
            int n = plan.Count;
            if (n == 0 || plan[n - 1].kind != EventTrialKind.Main) return true;
            var prev = plan[n - 1];
            if (trial.SameSituation(prev) || (trial.noImpact && prev.noImpact)) return false;
            bool exp2 = !trial.exp1 && trial.eventAt > 0f;
            if (trial.exp1)
            {
                // A matched On/Off pair is separated by at least five intervening main trials.
                for (int i = n - 2; i >= 0 && n - i < 6 && plan[i].kind == EventTrialKind.Main; i--)
                    if (trial.SameSituation(plan[i])) return false;
                if (trial.eventAt + trial.goAt == prev.eventAt + prev.goAt) return false;
            }
            else if (exp2 && trial.eventAt == prev.eventAt) return false;
            // Pilot 3 has three event conditions. Limit each to two consecutive trials, with single catches only.
            if (!trial.exp1 && !exp2 && n >= 2 && plan[n - 2].kind == EventTrialKind.Main &&
                trial.EventHaptic == prev.EventHaptic && trial.EventHaptic == plan[n - 2].EventHaptic) return false;
            if (n < 3 || plan[n - 3].kind != EventTrialKind.Main) return true;
            // Keep the original three-trial limit on runs without environmental haptics (including catch trials).
            // Also constrain device, the two independent monitor cues in Exp 2, and visibility in Exp 1.
            bool Run(Func<EventTrial, int> key)
            {
                int k = key(trial);
                return key(prev) == k && key(plan[n - 2]) == k && key(plan[n - 3]) == k;
            }
            if (Run(t => t.environmentHaptics ? 1 : 0) || Run(t => (int)t.stimulus) || Run(t => (int)t.device)) return false;
            if (trial.exp1)
                return (rearPilot || !Run(t => (int)t.visibility)) &&
                       (trial.causation == EventCausation.Self || !Run(t => t.causation == EventCausation.Self ? -1 : t.temporalCue ? 1 : 0));
            return exp2 ? !Run(t => t.sourceKnown ? 1 : 0) && !Run(t => t.temporalCue ? 1 : 0)
                        : !Run(t => (int)t.visibility);
        }

        /// <summary>Fisher-Yates with the given seed, redrawn until the order keeps the rules (deterministic: the same
        /// seed gives the same order). Blocks above 16 cells, where a random draw almost never keeps the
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

        public static void AppendCsv(StringBuilder sb, int participant, EventTrial t, int group = 0)
        {
            sb.Append(participant).Append(',').Append(group > 0 ? group : Group(participant)).Append(',').Append(t.number).Append(',').Append(t.block).Append(',')
              .Append(t.blockName).Append(',').Append(t.round).Append(',').Append(t.kind).Append(',').Append(t.Code).Append(',').Append(t.connectivity).Append(',')
              .Append(t.causation).Append(',').Append(t.visibility).Append(',').Append(t.device).Append(',')
              .Append(t.environmentHaptics ? "On" : "Off").Append(',').Append(t.stimulus).Append(',').Append(t.sound ? "On" : "Off").Append(',').Append(t.triggerHidden ? "Hidden" : "Shown").Append(',').Append(t.EventHaptic).Append(',')
              .Append(!t.exp1 && t.eventAt > 0f ? (t.sourceKnown ? "Known" : "Unknown") : "").Append(',').Append(t.eventAt > 0f ? (t.temporalCue ? "Cued" : "Uncued") : "").Append(',')
              .Append(t.eventAt > 0f ? t.eventAt.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "");
        }
    }
}
