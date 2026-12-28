// Standalone regression check. Compile alongside EventStudyPlan.cs, without the Unity Editor.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HapticLens;

static class CheckStudyPlan
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static List<EventTrial> MainTrials(int p, bool exp2)
    {
        var all = exp2 ? EventStudyPlan.MakeExp2(p) : EventStudyPlan.MakePilot3(p);
        var main = all.Where(t => t.kind == EventTrialKind.Main).ToList();
        var practice = all.Where(t => t.kind == EventTrialKind.Practice).ToList();
        Require(practice.Count == (exp2 ? 4 : 3) && practice.Any(t => t.environmentHaptics)
                && practice.Any(t => !t.environmentHaptics), "Practice balance");
        Require(all.Select((t, i) => t.number == i + 1).All(x => x), "Trial numbering");
        var repeat = exp2 ? EventStudyPlan.MakeExp2(p, false) : EventStudyPlan.MakePilot3(p, false);
        Require(main.Select(t => t.Code).SequenceEqual(repeat.Select(t => t.Code)), "Unstable main order");
        int group = EventStudyPlan.StudyGroup(p, exp2);
        var csv = new StringBuilder();
        EventStudyPlan.AppendCsv(csv, p, main.First(), group);
        Require(csv.ToString().StartsWith($"{p},{group},") && group == (p - 1) % (exp2 ? 2 : 6) + 1, "Group assignment");

        Require(EventStudyPlan.Keeps(main), "Repeated context, adjacent catches or long haptic/stimulus runs");
        for (int i = 1; i < main.Count; i++)
        {
            if (exp2) Require(main[i].eventAt != main[i - 1].eventAt, "Repeated onset");
            if (!exp2 && i >= 2) Require(main.GetRange(i - 2, 3).Select(t => t.EventHaptic).Distinct().Count() > 1, "Event run");
            if (i < 3) continue;
            var four = main.GetRange(i - 3, 4);
            Require(four.Select(t => t.device).Distinct().Count() > 1, "Device run");
            if (exp2) Require(four.Select(t => t.temporalCue).Distinct().Count() > 1 &&
                              four.Select(t => t.sourceKnown).Distinct().Count() > 1, "Monitor run");
            else Require(four.Select(t => t.visibility).Distinct().Count() > 1, "Visibility run");
        }
        return main;
    }

    static void CheckPilot3(int p)
    {
        var main = MainTrials(p, false);
        Require(main.Count == 108 && main.GroupBy(t => new { t.causation, t.visibility, t.device, t.stimulus, t.EventHaptic }).Count() == 108, "Exp 1 factorial");
        var blocks = main.GroupBy(t => t.block).ToArray();
        Require(blocks.Length == 3 && blocks.All(b => b.Count() == 36 && b.All(t => t.causation == b.First().causation)), "Context blocks");
        Require(string.Concat(blocks.Select(b => b.First().causation.ToString()[0])) == EventStudyPlan.Pilot3Order(p, 0), "Block order");
    }

    static float Delay(EventTrial t) => t.causation == EventCausation.Self ? t.goAt : t.eventAt;

    static void CheckExp1(int p, bool pilot)
    {
        var all = EventStudyPlan.MakeExp1(p, true, pilot);
        var main = all.Where(t => t.kind == EventTrialKind.Main).ToList();
        var practice = all.Where(t => t.kind == EventTrialKind.Practice).ToList();
        int group = EventStudyPlan.StudyGroup(p, pilot);
        Require(all.Select((t, i) => t.number == i + 1).All(x => x) && all.All(t => t.exp1 && !t.noImpact && !t.sourceKnown &&
            !t.sound && t.connectivity == EventConnectivity.Disconnected && (!pilot || t.visibility == EventVisibility.OutOfView)), "Exp 1 scene");
        Require(practice.Count == (pilot ? 4 : 6) && practice.All(t => t.blockName == "P" && t.round == 0) &&
                practice.GroupBy(t => new { t.Initiation, t.environmentHaptics }).Count() == practice.Count, "Exp 1 practices");
        Require(main.Count == (pilot ? 24 : 72) && main.All(t => t.round == 1) &&
                main.GroupBy(t => new { t.Initiation, t.visibility, t.device, t.stimulus, t.environmentHaptics }).Count() == main.Count, "Exp 1 factorial");
        Require(main.Select(t => t.Code).SequenceEqual(EventStudyPlan.MakeExp1(p, false, pilot).Select(t => t.Code)), "Exp 1 practice toggle");
        var blocks = main.GroupBy(t => t.block).ToArray();
        var expected = new List<string> { "AutoA", "AutoB" };
        if (!pilot) expected.Insert((p - 1) % 6 / 2, "Self");
        Require(blocks.Select(b => b.First().blockName).SequenceEqual(expected) &&
            blocks.All(b => b.Count() == (pilot ? 12 : 24) && b.All(t => t.blockName == b.First().blockName)), "Exp 1 blocks");
        var partner = EventStudyPlan.MakeExp1(p % 2 == 1 ? p + 1 : p - 1, false, pilot);
        foreach (var t in main)
        {
            var twin = main.Single(x => x.environmentHaptics != t.environmentHaptics && x.SameSituation(t));
            Require(Math.Abs(twin.number - t.number) >= 6 && Delay(twin) == Delay(t), "Exp 1 pair distance/time");
            var matched = partner.First(x => x.SameSituation(t));
            Require(matched.environmentHaptics != main.First(x => x.SameSituation(t)).environmentHaptics &&
                    Delay(matched) == Delay(t), "Exp 1 participant pair");
            var csv = new StringBuilder();
            EventStudyPlan.AppendCsv(csv, p, t, group);
            var fields = csv.ToString().Split(',');
            bool self = t.causation == EventCausation.Self;
            Require(t.triggerHidden != self && fields.Length == EventStudyPlan.CsvHeader.Split(',').Length && fields[17] == "", "Exp 1 source info");
            if (self)
                Require(t.Initiation == "Self" && t.eventAt == 0 && !t.temporalCue && fields[18] == "" && fields[19] == "" &&
                        t.Code.EndsWith($"Go{t.goAt:0}"), "Self timing");
            else
            {
                Require(t.causation == EventCausation.External && t.goAt == 0 &&
                        fields[18] == (t.temporalCue ? "Cued" : "Uncued") && fields[19] == $"{t.eventAt:0}" &&
                        t.Initiation == "Auto" + fields[18], "Automatic timing");
                Require(main.Single(x => x.block == t.block && x.visibility == t.visibility && x.stimulus == t.stimulus &&
                    x.device == t.device && x.temporalCue != t.temporalCue).eventAt == t.eventAt, "Exp 1 cue timing");
            }
        }
        foreach (var block in blocks)
        {
            var cells = block.Select((t, i) => new { trial = t, half = t.blockName == "Self" ? i / 12 : 0 });
            foreach (var g in cells.GroupBy(x => new { x.half, x.trial.visibility, x.trial.Initiation }))
                Require(g.Count(x => x.trial.environmentHaptics) == 3 &&
                    g.Select(x => Delay(x.trial)).OrderBy(x => x).SequenceEqual(EventStudyPlan.Exp2Times), "Exp 1 timing balance");
            foreach (var g in cells.GroupBy(x => new { x.half, x.trial.device, x.trial.stimulus }))
                Require(g.Count(x => x.trial.environmentHaptics) * 2 == g.Count(), "Exp 1 haptic balance");
        }
        Require(EventStudyPlan.Keeps(main), "Exp 1 run lengths");
        for (int i = 1; i < main.Count; i++)
        {
            Require(Delay(main[i]) != Delay(main[i - 1]), "Exp 1 consecutive onsets");
            if (i < 3) continue;
            var four = main.GetRange(i - 3, 4);
            Require((pilot || four.Select(t => t.visibility).Distinct().Count() > 1) &&
                    four.Select(t => t.device).Distinct().Count() > 1 &&
                    (four.All(t => t.Initiation == "Self") || four.Select(t => t.Initiation).Distinct().Count() > 1), "Exp 1 context run");
        }
    }

    static void CheckExp2(int p)
    {
        var main = MainTrials(p, true);
        Require(main.Count == 48 && main.All(t => !t.noImpact && t.triggerHidden && !t.sound &&
            t.connectivity == EventConnectivity.Disconnected && t.causation == EventCausation.External &&
            t.visibility == EventVisibility.OutOfView), "Exp 2 scene");
        var partner = EventStudyPlan.MakeExp2(p % 2 == 1 ? p + 1 : p - 1, false);
        foreach (var t in main)
        {
            var twin = main.Single(x => x.round != t.round && x.SameSituation(t));
            var matched = partner.Single(x => x.round == t.round && x.SameSituation(t));
            Require(new[] { twin, matched }.All(x => x.environmentHaptics != t.environmentHaptics &&
                                                  x.eventAt == t.eventAt), "Unmatched haptic pair");
        }
        foreach (var round in main.GroupBy(t => t.round))
        {
            Require(round.Count() == 24, "Exp 2 round size");
            foreach (var g in round.GroupBy(t => new { t.sourceKnown, t.temporalCue }))
                Require(g.Count(t => t.environmentHaptics) == 3 &&
                        g.Select(t => t.eventAt).OrderBy(x => x).SequenceEqual(EventStudyPlan.Exp2Times), "Cue cell balance");
            foreach (Func<EventTrial, int> key in new Func<EventTrial, int>[] { t => (int)t.device, t => (int)t.stimulus, t => (int)t.eventAt })
                Require(round.GroupBy(key).All(g => g.Count(t => t.environmentHaptics) * 2 == g.Count()), "On/Off balance");
        }
    }

    static void Main()
    {
        Require(Enumerable.Range(1, 6).Select(p => EventStudyPlan.Pilot3Order(p, 0)).Distinct().Count() == 6, "Williams rows");
        for (int p = 1; p <= 120; p++)
        {
            CheckPilot3(p);
            CheckExp1(p, false);
            CheckExp1(p, true);
            CheckExp2(p);
        }
        Console.WriteLine("Experiment 1 (full and rear pilot), experiment 2 and legacy Pilot 3 passed for 120 participant IDs.");
    }
}
