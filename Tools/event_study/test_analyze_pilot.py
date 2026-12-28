"""Regression checks for the event-study CSV analysis. Run with unittest discovery."""
from contextlib import redirect_stdout
from io import StringIO
from itertools import product
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import pandas as pd

if __package__:
    from . import analyze_pilot as analysis
else:
    import analyze_pilot as analysis


class StudyAnalysisTest(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def simulate(self, generator):
        return pd.read_csv(Path(generator(self.root / "generated")) / "trials.csv")

    def analyse(self, *sessions):
        paths = []
        for i, records in enumerate(sessions):
            path = self.root / str(i)
            path.mkdir()
            records.to_csv(path / "trials.csv", index=False)
            paths.append(str(path))
        argv = ["analyze_pilot.py", *paths, "--out", str(self.root), "--exclude-gaze"]
        with patch("sys.argv", argv), redirect_stdout(StringIO()):
            analysis.main()

    def result(self, name):
        return pd.read_csv(self.root / (name + ".csv"))

    @staticmethod
    def exp1_v3(rear=False):
        rows = []
        for vis, device, st in product(("InView", "OutOfView"), ("Idle", "Operating"), ("Ball", "Hammer", "Machine")):
            if rear and vis == "InView":
                continue
            at = 3 + ("Ball", "Hammer", "Machine").index(st) + 3 * (device == "Operating")
            extra = (20 if device == "Idle" else 12) if vis == "OutOfView" else 6
            for init, cue in (("Self", None), ("AutoCued", "Cued"), ("AutoUncued", "Uncued")):
                if rear and init == "Self":
                    continue
                gain = 25 if init == "Self" else 5 + (extra if init == "AutoCued" else 0)
                for on in (True, False):
                    rows.append(dict(participant=1, trial=len(rows) + 1, round=1, block=1 if on else 2,
                                     design_version="E1v3-rear" if rear else "E1v3", kind="Main", status="done",
                                     visibility=vis, device=device, stimulus=st, initiation=init,
                                     source_info=None, temporal_cue=cue, event_at=at if cue else None,
                                     go_at=None if cue else 2.5, env_haptics="On" if on else "Off",
                                     event_haptic="ImpactHaptic" if on else "ImpactOnly", gaze_ok=True,
                                     impact_detected="예" if on else "아니오", realism=40 + gain * on))
        return pd.DataFrame(rows)

    def test_exp1_v3_matched_contrast_and_self_across_sessions(self):
        d = self.exp1_v3()
        self.analyse(d[d.block == 1], d[d.block == 2])
        context = self.result("exp1_context_by_participant")
        self.assertEqual(context.n_pairs.tolist(), [3] * 12)
        self.assertEqual(context.loc[context.initiation == "Self", "dR"].tolist(), [25] * 4)
        self.assertEqual(self.result("exp1_stimulus_by_participant").n_pairs.tolist(), [12] * 3)
        ct = self.result("exp1_contrasts").set_index("device")
        self.assertEqual(ct.loc["all", "n_matched"], 6)
        self.assertEqual(ct.complete_mean.to_dict(), {"Idle": 14, "Operating": 6, "all": 10})
        det = self.result("exp1_detection")
        self.assertEqual((det.hits.sum(), det.false_alarms.sum(), det.n_off.sum()), (36, 0, 36))

    def test_exp1_v3_rear_only(self):
        self.analyse(self.exp1_v3(rear=True))
        self.assertEqual(self.result("exp1_context_by_participant").n_pairs.tolist(), [3] * 4)
        ct = self.result("exp1_contrasts").set_index("device")
        self.assertTrue(ct.contrast.eq("rear_cue_effect").all())
        self.assertEqual(ct.complete_mean.to_dict(), {"Idle": 20, "Operating": 12, "all": 16})

    def test_exp1_v3_missing_pairs_never_cross_people_or_stimuli(self):
        d = self.exp1_v3()
        d.loc[d.visibility.eq("InView") & d.stimulus.eq("Ball") & d.initiation.eq("AutoCued"), "gaze_ok"] = False
        d.loc[d.visibility.eq("OutOfView") & d.stimulus.eq("Machine") & d.initiation.eq("AutoUncued"), "gaze_ok"] = False
        self.analyse(d, d[d.visibility == "OutOfView"].assign(participant=2))
        overall = self.result("exp1_contrasts").query("device == 'all'").set_index("participant")
        self.assertEqual(overall.n_matched.to_dict(), {1: 2, 2: 0})
        self.assertTrue(overall.complete_mean.isna().all())
        self.assertTrue(pd.isna(overall.loc[2, "matched_mean"]))

    def test_exp1_v3_timing_must_match_across_automatic_conditions(self):
        d = self.exp1_v3()
        change = d.initiation.eq("AutoCued") & d.event_at.eq(3)
        d.loc[change, "event_at"] = 4
        with self.assertRaisesRegex(SystemExit, "event_at"):
            self.analyse(d)

    def test_exp1_v3_go_lamp_must_match_within_self_pairs(self):
        d = self.exp1_v3()
        d.loc[0, "go_at"] = 4
        with self.assertRaisesRegex(SystemExit, "go_at"):
            self.analyse(d)

    def test_exp1_v3_mixed_rear_and_full_rejected(self):
        with self.assertRaisesRegex(SystemExit, "Mixed"):
            self.analyse(self.exp1_v3(), self.exp1_v3(rear=True))

    def test_exp1_catch_separated_and_resumed(self):
        d = self.simulate(analysis.simulate3)
        d["realism"] = d.event_haptic.map({"ImpactHaptic": 70, "ImpactOnly": 50, "NoImpact": 100})
        d["impact_detected"] = d.event_haptic.map({"ImpactHaptic": "예", "ImpactOnly": "아니오", "NoImpact": "예"})
        # Resume midway through a block, repeating the last trial.
        self.analyse(d.iloc[:15], d.iloc[14:])
        self.assertEqual(self.result("pilot3_coverage").n_complete_triples.item(), 36)
        self.assertEqual(self.result("pilot_dR_by_round").dR.tolist(), [20] * 36)
        context = self.result("exp1_context_by_participant")
        self.assertEqual(context.n_pairs.tolist(), [3] * 12)
        self.assertEqual(context.dR.tolist(), [20] * 12)
        det = self.result("pilot3_detection")
        self.assertTrue(det.hit_rate.eq(1).all())
        self.assertTrue(det.fa_no_impact.eq(1).all())
        self.assertTrue(det.fa_impact_only.eq(0).all())

    def test_partial_people_cannot_make_an_exp1_pair(self):
        d = self.simulate(analysis.simulate3)
        self.analyse(d[d.env_haptics.eq("On")], d[d.env_haptics.eq("Off")].assign(participant=2))
        self.assertTrue(self.result("pilot3_realism_by_event").dR_haptic.isna().all())

    def test_exp2_pair_across_rounds_and_session_folders(self):
        d = self.simulate(analysis.simulate_exp2)
        self.assertEqual(d.groupby(["round", "env_haptics"]).size().tolist(), [12] * 4)
        self.assertEqual(d.groupby(["round", "event_at", "env_haptics"]).size().tolist(), [2] * 24)
        d["realism"] = d.env_haptics.map({"On": 90, "Off": 20})
        self.analyse(d.iloc[:24], d.iloc[24:])
        self.assertEqual(self.result("exp2_cells").dR.tolist(), [70] * 24)
        self.assertEqual(self.result("exp2_source_cue_by_participant").n_pairs.tolist(), [6] * 4)
        det = self.result("exp2_detection")
        self.assertEqual((det.n_on.sum(), det.n_off.sum()), (24, 24))

    def test_timing_only_vs_source_only(self):
        d = self.simulate(analysis.simulate_exp2)
        d["realism"] = 50
        timing = d.source_info.eq("Unknown") & d.temporal_cue.eq("Cued")
        source = d.source_info.eq("Known") & d.temporal_cue.eq("Uncued")
        d.loc[timing & d.env_haptics.eq("On"), "realism"] = 75
        d.loc[source & d.env_haptics.eq("On"), "realism"] = 60
        self.analyse(d[timing | source])
        contrasts = self.result("exp2_contrasts")
        direct = contrasts[contrasts.contrast.eq("timing only - source only")]
        self.assertEqual(direct["mean"].tolist(), [15] * 3)
        self.assertTrue(contrasts[contrasts.contrast.eq("source x cue")]["mean"].isna().all())

    def test_exp2_exclusions_leave_missing_values(self):
        d = self.simulate(analysis.simulate_exp2)
        d.loc[d.env_haptics.eq("Off"), "gaze_ok"] = False
        d.loc[d.env_haptics.eq("On").idxmax(), "impact_detected"] = "skipped"
        self.analyse(d)
        self.assertTrue(self.result("exp2_source_cue")["mean"].isna().all())
        self.assertTrue(self.result("exp2_contrasts").n_participants.eq(0).all())
        det = self.result("exp2_detection")
        self.assertEqual(det.n_on.sum(), 23)
        self.assertTrue(det.d_prime.isna().all())
        self.assertTrue(det.false_alarm_rate.isna().all())

    def test_legacy_96_trials_pair_within_round(self):
        d = self.simulate(analysis.simulate_exp2).drop(columns="design_version")
        flipped = d.assign(env_haptics=d.env_haptics.map({"On": "Off", "Off": "On"}),
                           event_haptic=d.env_haptics.map({"On": "ImpactOnly", "Off": "ImpactHaptic"}),
                           trial=d.trial + 48)
        self.analyse(pd.concat([d, flipped]))
        self.assertEqual(self.result("exp2_cells").dR.count(), 48)

    def test_legacy_all_on(self):
        d = self.simulate(analysis.simulate_exp2).drop(columns="design_version")
        self.analyse(d.assign(env_haptics="On", event_haptic="ImpactHaptic", realism=64))
        self.assertEqual(self.result("exp2_source_cue")["mean"].tolist(), [64] * 4)
        self.assertNotIn("d_prime", self.result("exp2_detection"))

    def test_mixed_versions_rejected_before_deduplication(self):
        d = self.simulate(analysis.simulate_exp2)
        with self.assertRaisesRegex(SystemExit, "Mixed"):
            self.analyse(d, d.drop(columns="design_version"))

    def test_different_legacy_plans_cannot_overwrite_each_other(self):
        d = self.simulate(analysis.simulate3).drop(columns="design_version", errors="ignore")
        with self.assertRaisesRegex(SystemExit, "Mixed"):
            self.analyse(d, d.drop(columns="event_haptic"))

    def test_conflicting_resume_codes(self):
        d = self.simulate(analysis.simulate3)
        with self.assertRaisesRegex(SystemExit, "Conflicting"):
            self.analyse(d.assign(code="old"), d.assign(code="new"))

    def test_inconsistent_scheduled_onsets_rejected(self):
        d = self.simulate(analysis.simulate_exp2)
        d.loc[0, "event_at"] = 3 if d.loc[0, "event_at"] != 3 else 4
        with self.assertRaisesRegex(SystemExit, "event times"):
            self.analyse(d)

    def test_rendering_qc_counts_by_stimulus(self):
        d = self.simulate(analysis.simulate_exp2)
        on = d.env_haptics.eq("On")
        d["env_onset_s"] = d.event_at.where(on)
        d.loc[on.idxmax(), "env_onset_s"] = None
        d.loc[(~on).idxmax(), "env_onset_s"] = 4
        d["env_onset_error_ms"] = -5
        d["clipped_frames"] = 1
        d["digits_shown"] = 3
        d["digits_in_view"] = 2
        self.analyse(d)
        qc = self.result("rendering_qc")
        self.assertEqual((qc.n_on_missing.sum(), qc.n_off_with_output.sum(), qc.n_early.sum()), (1, 1, 23))
        self.assertEqual((qc.n_all_digits_shown.sum(), qc.n_all_digits_in_view.sum()), (24, 0))
        self.assertEqual(qc.clipped_frames.sum(), 48)
