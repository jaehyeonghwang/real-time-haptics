"""Event study pilots: realism change from adding the environment haptic.

Experiment 1 (E1v3): Self / AutoCued / AutoUncued x Visibility x Device x Stimulus x EnvHaptics.
E1v3-rear is the rear-only pilot with the two automatic conditions. Match On/Off across blocks within
each participant, then compare the cue effect at fixed device and stimulus.
Pilot 1: Causation x Visibility x Device (tool Idle / Operating) x EnvHaptics.
Pilot 1b: pilot 1 x drop button shown / hidden (blocked) x 3 rounds, Q1 realism, Q2 impact detection (yes / no): hit rate (EnvHaptics On) and false alarm
rate (Off) per device state, realism by detection, and the pattern next to an earlier session (--compare).
Pilot 2: Causation x Visibility x Sound x EnvHaptics (tool fixed), and per trial: awareness of the event, causal
attribution of the hand vibration, appropriateness (0-100). The context factors are the ones that vary in the data.
Pilot 3: Causal context (Self / External / Unknown) x Visibility x Device x Event-haptic (Event+Haptic / Event only /
No event) x Stimulus (Ball single impact / Hammer repeated impact / Machine continuous vibration), 1 repetition, Q1
realism, Q2 detection of a vibration from the plate side (an earlier version: 3 rounds, ball only). dR = Impact+Haptic - Impact only (env_haptics On / Off); the
No impact trials stay out of dR and give a second false alarm rate (yes with nothing falling) and realism next to the
other two event conditions.
Experiment 2 (E2v2): Known / Unknown x Cued / Uncued x Device x Stimulus x EnvHaptics. Two complementary
blocks of 24 yield one On - Off pair per participant and cell. Legacy 96-trial sessions pair within rounds.
Legacy all-On sessions describe On realism and hit rates only. Run different protocols separately.

Input: one or more session folders written by EventStudyExperiment (P##_date/ with trials.csv) or trials.csv files.
Pass resumed session fragments in order. The last 'done' row per participant and Main trial counts.

    python Tools/event_study/analyze_pilot.py <session folder or trials.csv> [...] [--out DIR] [--exclude-gaze]
    python Tools/event_study/analyze_pilot.py --simulate        # a made-up session, to check the script (labelled SIMULATED)
    python Tools/event_study/analyze_pilot.py --simulate-exp2   # the same for experiment 2
"""
import argparse
import os
import sys

import numpy as np
import pandas as pd

ALL_FACTORS = ["causation", "trigger", "visibility", "device", "sound", "stimulus", "source_info", "temporal_cue"]
CONTEXT = ["causation", "visibility", "device"]  # set from the data in main()
EXP2_CONTEXT = ["source_info", "temporal_cue", "device", "stimulus"]


def load(paths):
    frames = []
    for p in paths:
        f = os.path.join(p, "trials.csv") if os.path.isdir(p) else p
        if not os.path.isfile(f):
            sys.exit(f"not found: {f}")
        d = pd.read_csv(f, encoding="utf-8-sig")
        d["source"] = os.path.dirname(os.path.abspath(f))
        session = os.path.join(os.path.dirname(f), "session.txt")
        if os.path.isfile(session):
            with open(session, encoding="utf-8-sig") as meta:
                d["_protocol"] = next((s.strip()[5:] for s in meta if s.startswith("mode=")), None)
        frames.append(d)
    return pd.concat(frames, ignore_index=True)


def clean(d, exclude_gaze):
    n0 = len(d)
    d = d[(d["kind"] == "Main") & (d["status"] == "done")].copy()
    # Check versions before deduplicating. Subjects and trial numbers can recur in different studies.
    versions = d["design_version"].fillna("legacy") if "design_version" in d else pd.Series("legacy", index=d.index)
    if (versions.nunique() > 1 or ("_protocol" in d and d["_protocol"].nunique() > 1)
            or any(k in d and d[k].notna().nunique() > 1 for k in ("source_info", "event_haptic"))):
        sys.exit("Mixed experiments or design versions. Analyse each protocol separately.")
    if "code" in d and d.groupby(["participant", "trial"]).code.nunique().gt(1).any():
        sys.exit("Conflicting trial codes. Check participant numbers and resume settings.")
    d = d.drop_duplicates(["participant", "trial"], keep="last")
    d["realism"] = pd.to_numeric(d["realism"], errors="coerce")
    d = d.dropna(subset=["realism"])
    notes = [f"rows read {n0}, main trials done {len(d)}"]
    if "gaze_ok" in d:
        bad = d["gaze_ok"].astype(str).str.lower().isin(["false", "0", "0.0"])
        notes.append(f"gaze check failed in {int(bad.sum())} trials" + (" (excluded)" if exclude_gaze else " (kept; --exclude-gaze drops them)"))
        if exclude_gaze:
            d = d[~bad]
    if "impact_detected" in d:
        # Missing or unrecognised responses cannot count as misses or correct rejections.
        responses = d["impact_detected"].astype(str).str.strip().str.lower()
        d["yes"] = responses.map({"예": 1., "아니오": 0., "아니요": 0., "yes": 1., "no": 0.})
    return d, notes


def rendering_qc(d, out):
    """Describe software output and viewport exposure. These are not motor or eye-tracking measurements."""
    if "env_onset_s" not in d:
        return
    rows = []
    for (participant, stimulus), g in d.groupby(["participant", "stimulus"]):
        on = g.env_haptics.eq("On")
        onset = g.env_onset_s.ge(0)
        row = dict(participant=participant, stimulus=stimulus, n_trials=len(g), n_on=on.sum(),
                   n_on_missing=(on & ~onset).sum(), n_off_with_output=(~on & onset).sum())
        if "env_onset_error_ms" in g:
            error = g.loc[on & onset, "env_onset_error_ms"].dropna()
            row.update(n_early=error.lt(0).sum(), median_error_ms=error.median(),
                       p95_abs_error_ms=error.abs().quantile(0.95))
        if "clipped_frames" in g:
            row["clipped_frames"] = g.clipped_frames.sum(min_count=1)
        if "temporal_cue" in g and g.temporal_cue.notna().any():
            cued = g[g.temporal_cue.eq("Cued")]
            row["n_cued"] = len(cued)
            if "digits_shown" in g and "digits_in_view" in g:
                row.update(n_all_digits_shown=cued.digits_shown.eq(3).sum(),
                           n_all_digits_in_view=cued.digits_in_view.eq(3).sum())
            if "icon_in_view_s" in g:
                row["mean_icon_or_ring_in_view_s"] = g.icon_in_view_s.mean()
        rows.append(row)
    pd.DataFrame(rows).to_csv(os.path.join(out, "rendering_qc.csv"), index=False)


def delta(d, value="realism"):
    """Pair within participant across resumed session files. Round denotes the replication, not the block."""
    w = d.pivot_table(index=["participant"] + CONTEXT + ["round"], columns="env_haptics", values=value, aggfunc="mean")
    w = w.rename(columns={"On": "r_on", "Off": "r_off"}).reset_index()
    sources = d.groupby("participant")["source"].agg(lambda x: " | ".join(x.unique()))
    w.insert(0, "source", w["participant"].map(sources))
    for c in ("r_on", "r_off"):
        if c not in w:
            w[c] = np.nan
    w["dR"] = w["r_on"] - w["r_off"]
    return w


def per_context(w):
    def agg(g):
        x = g["dR"].dropna()
        return pd.Series({
            "n_reps": len(x),
            "r_off": g.loc[x.index, "r_off"].mean(),
            "r_on": g.loc[x.index, "r_on"].mean(),
            "dR_mean": x.mean() if len(x) else np.nan,
            "dR_sd": x.std(ddof=1) if len(x) > 1 else np.nan,
            "n_pos": int((x > 0).sum()),
            "n_neg": int((x < 0).sum()),
            "n_zero": int((x == 0).sum()),
        })

    t = w.groupby(["source", "participant"] + CONTEXT).apply(agg, include_groups=False).reset_index()
    for c in ("n_reps", "n_pos", "n_neg", "n_zero"):
        t[c] = t[c].astype(int)

    def consistency(r):
        if r.n_reps < 2:
            return ""
        if r.n_pos == r.n_reps:
            return "consistent +"
        if r.n_neg == r.n_reps:
            return "consistent -"
        return f"mixed ({int(r.n_pos)}+ / {int(r.n_neg)}- / {int(r.n_zero)}=)"

    t["direction"] = t.apply(consistency, axis=1)
    return t


def marginals(w):
    rows = []
    for f in CONTEXT:
        for lvl, g in w.groupby(f):
            x = g["dR"].dropna()
            rows.append({"factor": f, "level": lvl, "n": len(x), "dR_mean": x.mean(), "dR_sd": x.std(ddof=1),
                         "share_pos": (x > 0).mean()})
    return pd.DataFrame(rows)


def across_participants(t):
    """With more than one participant: mean of the per-participant context means, and a sign-flip check."""
    from scipy import stats

    rows = []
    for key, g in t.groupby(CONTEXT):
        x = g["dR_mean"].dropna().to_numpy()
        row = dict(zip(CONTEXT, key))
        row.update(n=len(x), dR_mean=x.mean() if len(x) else np.nan,
                   dR_se=x.std(ddof=1) / np.sqrt(len(x)) if len(x) > 1 else np.nan)
        row["wilcoxon_p"] = stats.wilcoxon(x).pvalue if len(x) >= 5 and np.any(x != 0) else np.nan
        rows.append(row)
    return pd.DataFrame(rows)


def detection_rates(on, off):
    """Use only answered trials. A log-linear correction cannot replace a missing condition."""
    from scipy.stats import norm

    h = (on.yes.sum() + 0.5) / (len(on) + 1)
    f = (off.yes.sum() + 0.5) / (len(off) + 1)
    return dict(n_on=len(on), hits=int(on.yes.sum()), hit_rate=on.yes.mean(),
                n_off=len(off), false_alarms=int(off.yes.sum()), false_alarm_rate=off.yes.mean(),
                d_prime=norm.ppf(h) - norm.ppf(f) if len(on) and len(off) else np.nan)


def exp1_v3(d, out, rear_only):
    """One On/Off pair per context and stimulus across blocks, including Self with no temporal_cue."""
    auto = ["AutoCued", "AutoUncued"]
    levels = {
        "participant": d.participant.unique(),
        "initiation": auto if rear_only else ["Self", *auto],
        "visibility": ["OutOfView"] if rear_only else ["InView", "OutOfView"],
        "device": ["Idle", "Operating"],
        "stimulus": ["Ball", "Hammer", "Machine"],
    }
    required = [*levels, "round", "env_haptics", "event_haptic", "temporal_cue", "event_at", "go_at"]
    missing = [c for c in required if c not in d]
    if missing:
        sys.exit("Missing E1v3 columns: " + ", ".join(missing))
    for col, allowed in levels.items():
        if not d[col].isin(allowed).all():
            sys.exit(f"Invalid E1v3 {col}. Check the protocol and participant IDs.")
    if not d["round"].eq(1).all() or d.duplicated([*levels, "env_haptics"]).any():
        sys.exit("Repeated E1v3 cells or invalid round. Check participant IDs and resumed sessions.")
    event = d.env_haptics.map({"On": "ImpactHaptic", "Off": "ImpactOnly"})
    cue = d.initiation.map({"Self": "", "AutoCued": "Cued", "AutoUncued": "Uncued"})
    if not event.eq(d.event_haptic).all() or not cue.eq(d.temporal_cue.fillna("")).all():
        sys.exit("Inconsistent E1v3 haptic condition or cue labels.")
    # The scheduled event is yoked across both automatic conditions and On/Off. Self is yoked
    # by the go lamp, never by the participant's press or the actual event time.
    keys = ["participant", "visibility", "device", "stimulus"]
    self_trials = d.initiation.eq("Self")
    for which, column in ((self_trials, "go_at"), (~self_trials, "event_at")):
        rows = d[which]
        t = pd.to_numeric(rows[column], errors="coerce")
        valid = t.isin(range(3, 9)) if column == "event_at" else t.gt(0)
        if (not valid.all() or d.loc[~which, column].notna().any()
                or rows.groupby(keys)[column].nunique().gt(1).any()):
            sys.exit(f"Invalid or mismatched E1v3 {column}. Check participant IDs and resumed sessions.")

    # Explicitly include missing cells so interrupted recordings show zero coverage.
    idx = pd.MultiIndex.from_product(levels.values(), names=list(levels))
    pairs = d.pivot(index=list(levels), columns="env_haptics", values="realism").reindex(
        index=idx, columns=["On", "Off"])
    pairs["dR"] = pairs.On - pairs.Off
    pairs.to_csv(os.path.join(out, "exp1_cells.csv"))
    pairs["r_on"] = pairs.On.where(pairs.dR.notna())
    pairs["r_off"] = pairs.Off.where(pairs.dR.notna())
    context = ["participant", "initiation", "visibility", "device"]
    for name, by in (("context", context), ("stimulus", ["participant", "stimulus"])):
        summary = pairs.groupby(by).agg(n_on=("On", "count"), n_off=("Off", "count"), n_pairs=("dR", "count"),
                                        r_on=("r_on", "mean"), r_off=("r_off", "mean"), dR=("dR", "mean"))
        summary.to_csv(os.path.join(out, f"exp1_{name}_by_participant.csv"))
        print(f"\nOn - Off by {name} (matched trials)")
        print(summary.to_string())
    if "yes" in d:
        rows = []
        for key, trials in d.groupby(context):
            q = trials.dropna(subset=["yes"])
            rates = detection_rates(q[q.env_haptics.eq("On")], q[q.env_haptics.eq("Off")])
            rows.append(dict(zip(context, key), **rates))
        pd.DataFrame(rows).to_csv(os.path.join(out, "exp1_detection.csv"), index=False)

    # Subtract before averaging, so incomplete participants and unmatched stimuli cannot
    # contribute artificial differences between conditions.
    gains = pairs.dR.unstack("initiation")
    cue_effect = (gains.AutoCued - gains.AutoUncued).unstack("visibility")
    effect = cue_effect.OutOfView if rear_only else cue_effect.OutOfView - cue_effect.InView
    by_device = effect.groupby(["participant", "device"]).agg(["size", "count", "mean"]).reset_index()
    overall = effect.groupby("participant").agg(["size", "count", "mean"]).reset_index().assign(device="all")
    contrasts = pd.concat([overall, by_device], ignore_index=True).rename(
        columns={"size": "n_expected", "count": "n_matched", "mean": "matched_mean"})
    contrasts["contrast"] = "rear_cue_effect" if rear_only else "rear_minus_front_cue_effect"
    contrasts["complete_mean"] = contrasts.matched_mean.where(contrasts.n_matched == contrasts.n_expected)
    contrasts.to_csv(os.path.join(out, "exp1_contrasts.csv"), index=False)
    print("\nCue effect = dR(AutoCued) - dR(AutoUncued), matched by device and stimulus")
    print(contrasts.to_string(index=False))


def detection(d, out, label):
    """Pilot 1b detection of an impact."""
    d = d.dropna(subset=["yes"])
    rows = []
    for key, g in d.groupby("device"):
        on, off = g[g.env_haptics == "On"], g[g.env_haptics == "Off"]
        rows.append(dict(device=key, **detection_rates(on, off)))
    t = pd.DataFrame(rows)
    t.to_csv(os.path.join(out, "pilot_detection_by_device.csv"), index=False)
    print("\n" + label + "impact detection per device state (hit = yes when On, false alarm = yes when Off)")
    print(t.round(2).to_string(index=False))
    c = d.pivot_table(index=CONTEXT, columns="env_haptics", values="yes", aggfunc="mean")
    c.to_csv(os.path.join(out, "pilot_detection_by_context.csv"))
    print("\n" + label + "share 'yes' per context")
    print(c.round(2).to_string())
    r = d.pivot_table(index=["device", "impact_detected"], columns="env_haptics", values="realism", aggfunc=["mean", "count"])
    r.to_csv(os.path.join(out, "pilot_realism_by_detection.csv"))
    print("\n" + label + "realism by detection x EnvHaptics (exploratory)")
    print(r.round(1).to_string())


def pilot3(d, out, label):
    """Pilot 3: realism per event condition, and Q2 per event condition (hit = Impact+Haptic, false alarm in Impact only
    and in No impact) per device state and per causal context. d' uses the Impact only false alarms."""
    order = ["ImpactHaptic", "ImpactOnly", "NoImpact"]
    # Subtract within each person's matched trials before pooling. Two incomplete participants
    # must never make up one apparent On/Off pair.
    pairs = d.pivot_table(index=["participant", "round"] + CONTEXT, columns="event_haptic",
                          values="realism", aggfunc="mean").reindex(columns=order)
    pairs["dR_haptic"] = pairs["ImpactHaptic"] - pairs["ImpactOnly"]
    pairs["dR_visual"] = pairs["ImpactOnly"] - pairs["NoImpact"]
    pairs["complete_triple"] = pairs[order].notna().all(axis=1)
    coverage = pairs.groupby("participant")[order + ["dR_haptic", "dR_visual"]].count().add_prefix("n_")
    coverage["n_complete_triples"] = pairs.groupby("participant").complete_triple.sum()
    coverage.to_csv(os.path.join(out, "pilot3_coverage.csv"))
    context = pairs.groupby(["participant", "causation", "visibility", "device"]).agg(
        n_pairs=("dR_haptic", "count"), dR=("dR_haptic", "mean"))
    context.to_csv(os.path.join(out, "exp1_context_by_participant.csv"))
    print("\n" + label + "event counts and complete pairs by participant")
    print(coverage.to_string())
    r = pairs.groupby(["participant"] + CONTEXT).mean().groupby(CONTEXT).mean().drop(columns="complete_triple")
    r["n_haptic_pairs"] = pairs.groupby(CONTEXT).dR_haptic.count()
    r["n_visual_pairs"] = pairs.groupby(CONTEXT).dR_visual.count()
    r.to_csv(os.path.join(out, "pilot3_realism_by_event.csv"))
    print("\n" + label + "realism per event condition (dR_haptic = Impact+Haptic - Impact only, dR_visual = Impact only - No impact)")
    print(r.round(1).to_string())
    if "yes" not in d or not d["yes"].notna().any():
        return
    q = d.dropna(subset=["yes"])
    rows = []
    for f in [x for x in ("device", "causation", "stimulus", "visibility") if x in q]:
        for lvl, g in q.groupby(f):
            n = {e: g[g.event_haptic == e] for e in order}
            rates = detection_rates(n["ImpactHaptic"], n["ImpactOnly"])
            rates["fa_impact_only"] = rates.pop("false_alarm_rate")
            rows.append(dict(factor=f, level=lvl, **rates, n_no_impact=len(n["NoImpact"]),
                             fa_no_impact=n["NoImpact"].yes.mean(), n=len(g)))
    t = pd.DataFrame(rows)
    t.to_csv(os.path.join(out, "pilot3_detection.csv"), index=False)
    print("\n" + label + "impact detection: yes share per event condition (hit = Impact+Haptic; false alarms in Impact only and No impact)")
    print(t.round(2).to_string(index=False))
    c = q.pivot_table(index=CONTEXT, columns="event_haptic", values="yes", aggfunc="mean").reindex(columns=order)
    c.to_csv(os.path.join(out, "pilot3_detection_by_context.csv"))
    print("\n" + label + "share 'yes' per context and event condition")
    print(c.round(2).to_string())
    rb = q.pivot_table(index=["event_haptic", "impact_detected"], values="realism", aggfunc=["mean", "count"])
    rb.to_csv(os.path.join(out, "pilot3_realism_by_detection.csv"))
    print("\n" + label + "realism by event condition x detection (exploratory)")
    print(rb.round(1).to_string())


def exp2_pairs(d):
    """In E2v2, rounds are complementary time blocks. Each pair of blocks is a replication."""
    d = d.copy()
    v2 = "design_version" in d and d["design_version"].eq("E2v2").all()
    keys = ["participant", "round", *EXP2_CONTEXT]
    if v2:
        d["round"] = (d["round"] + 1) // 2
        if "event_at" in d and d.groupby(keys).event_at.nunique().gt(1).any():
            sys.exit("Mismatched E2v2 event times. Check participant IDs and resumed sessions.")
    if d.duplicated([*keys, "env_haptics"]).any():
        sys.exit("Repeated Experiment 2 cells. Check participant IDs and input design versions.")
    return d, v2 or d.env_haptics.eq("Off").any()


def exp2(d, pairs, paired, out, label):
    """Experiment 2. Use only matched values for gains, but count every valid detection response."""
    m = "dR" if paired else "realism"
    w = pairs.drop(columns="source").rename(columns={"r_on": "On", "r_off": "Off"}).copy()
    w["v"] = w.dR if paired else w.On
    w.to_csv(os.path.join(out, "exp2_cells.csv"), index=False)

    cues = ["source_info", "temporal_cue"]
    # Missing Off or On must not skew the baseline of a paired comparison.
    w["r_off"] = w.Off.where(w.v.notna())
    w["r_on"] = w.On.where(w.v.notna())
    w["positive"] = (w.v > 0).astype(float).where(w.v.notna())
    by_subject = w.groupby(["participant", *cues]).agg(
        n_on=("On", "count"), n_off=("Off", "count"), n_pairs=("dR", "count"),
        r_on=("r_on", "mean"), r_off=("r_off", "mean"), dR=("dR", "mean"))
    # Show all four cells even when a recording stopped before a cue combination appeared.
    idx = pd.MultiIndex.from_product([d.participant.unique(), ("Known", "Unknown"), ("Cued", "Uncued")],
                                     names=["participant", *cues])
    by_subject = by_subject.reindex(idx)
    for col in ("n_on", "n_off", "n_pairs"):
        by_subject[col] = by_subject[col].fillna(0).astype(int)
    by_subject.to_csv(os.path.join(out, "exp2_source_cue_by_participant.csv"))
    print("\n" + label + "source x cue per participant (E2v2 full coverage = 6 pairs per row)")
    print(by_subject.to_string())

    def table(by, name, title):
        # Equal weight per participant if gaze filtering or an interrupted session leaves missing pairs.
        subjects = w.groupby(["participant"] + by)[["v", "r_off", "r_on", "positive"]].mean()
        agg = dict(n_participants=("v", "count"), mean=("v", "mean"), sd=("v", "std"))
        if paired:
            agg.update(r_off=("r_off", "mean"), r_on=("r_on", "mean"), share_pos=("positive", "mean"))
        t = subjects.groupby(by).agg(**agg)
        t["n"] = w.groupby(by).v.count()
        t["metric"] = m
        t.to_csv(os.path.join(out, name))
        print("\n" + label + m + " " + title)
        print(t.to_string())

    table(["source_info"], "exp2_source.csv", "by source information")
    table(["temporal_cue"], "exp2_cue.csv", "by temporal cue")
    table(["source_info", "temporal_cue"], "exp2_source_cue.csv", "by source x cue")
    table(["device", "source_info"], "exp2_source_by_device.csv", "by source, per device state")
    table(["device", "temporal_cue"], "exp2_cue_by_device.csv", "by cue, per device state")
    table(["device", "source_info", "temporal_cue"], "exp2_source_cue_by_device.csv", "by source x cue, per device state")
    table(["stimulus"], "exp2_stimulus.csv", "by stimulus")

    # Match within person, device, stimulus and repetition before averaging.
    c = w.pivot(index=["participant", "device", "stimulus", "round"], columns=cues, values="v")
    c = c.reindex(columns=pd.MultiIndex.from_product([("Known", "Unknown"), ("Cued", "Uncued")]))
    rows = []
    for dev in [None] + sorted(w["device"].unique()):
        g = c if dev is None else c[c.index.get_level_values("device") == dev]
        # The two single-cue conditions can be compared even if a different condition is missing.
        timing_vs_source = (g["Unknown", "Cued"] - g["Known", "Uncued"]).groupby("participant").mean()
        g = g.dropna().groupby("participant").mean()
        kc, ku = g.get(("Known", "Cued")), g.get(("Known", "Uncued"))
        uc, uu = g.get(("Unknown", "Cued")), g.get(("Unknown", "Uncued"))
        for name, x in (("source (Known - Unknown)", (kc + ku - uc - uu) / 2), ("cue (Cued - Uncued)", (kc + uc - ku - uu) / 2),
                        ("source x cue", (kc - ku) - (uc - uu)),
                        ("timing only - source only", timing_vs_source)):
            x = x.dropna()
            row = dict(device=dev or "all", contrast=name, metric=m, n_participants=len(x), mean=x.mean())
            if len(x) >= 2:
                from scipy import stats
                row["t_p"] = stats.ttest_1samp(x, 0).pvalue
            rows.append(row)
    ct = pd.DataFrame(rows)
    ct.to_csv(os.path.join(out, "exp2_contrasts.csv"), index=False)
    print("\n" + label + f"contrasts on {m} (per participant, then averaged; p only with 2+ participants)")
    print(ct.to_string(index=False))

    if "yes" in d and d["yes"].notna().any():
        q = d.dropna(subset=["yes"])
        rows = []
        for key, g in q.groupby(["device", "source_info", "temporal_cue"]):
            on, off = g[g.env_haptics == "On"], g[g.env_haptics == "Off"]
            rates = detection_rates(on, off) if paired else dict(n_on=len(on), hits=int(on.yes.sum()), hit_rate=on.yes.mean())
            rows.append(dict(zip(["device", *cues], key), **rates, n=len(g)))
        t = pd.DataFrame(rows)
        t.to_csv(os.path.join(out, "exp2_detection.csv"), index=False)
        print("\n" + label + "detection (hit = yes with On" + (", false alarm = yes with Off)" if paired else "; all trials On)"))
        print(t.round(2).to_string(index=False))
    if "event_at" in d and d["event_at"].notna().any():
        t = d.pivot_table(index=["temporal_cue", "event_at"], columns="env_haptics", values="realism", aggfunc="mean")
        t.to_csv(os.path.join(out, "exp2_realism_by_time.csv"))
        print("\n" + label + "realism by cue x event time (exploratory)")
        print(t.to_string())


def compare(t, out, label):
    """dR per context next to each other, one column per session (the sessions' common contexts)."""
    t = t.copy()
    t["session"] = t["source"].map(os.path.basename)
    c = t.pivot_table(index=CONTEXT, columns="session", values="dR_mean")
    c.to_csv(os.path.join(out, "pilot_dR_compare.csv"))
    print("\n" + label + "dR per context, sessions side by side")
    print(c.round(1).to_string())
    if c.shape[1] == 2:
        a, b = c.columns
        both = c.dropna()
        print(f"  same sign in {int((np.sign(both[a]) == np.sign(both[b])).sum())} of {len(both)} contexts; "
              f"r = {both[a].corr(both[b]):.2f}")


def extra_items(d, out, label):
    """Pilot 2 measures: awareness, attribution, appropriateness (when the log has them)."""
    keys = CONTEXT + ["env_haptics"]
    if "yes" in d and d["yes"].notna().any():
        detection(d, out, label)
    if "awareness" in d:
        aw = d.assign(aware=(d["awareness"] == "알아챘다").astype(float))
        t = aw.pivot_table(index=CONTEXT, columns="env_haptics", values="aware", aggfunc="mean")
        t.to_csv(os.path.join(out, "pilot_awareness.csv"))
        print("\n" + label + "awareness: share of trials 'noticed the event'")
        print(t.round(2).to_string())
        # the participant's impression: haptics help when the event was noticed, hurt when it was not
        r = aw.pivot_table(index="awareness", columns="env_haptics", values="realism", aggfunc=["mean", "count"])
        r.to_csv(os.path.join(out, "pilot_realism_by_awareness.csv"))
        print("\n" + label + "realism by awareness x EnvHaptics (trial level)")
        print(r.round(1).to_string())
    if "attribution" in d:
        t = pd.crosstab([d[k] for k in keys], d["attribution"], normalize="index")
        t.to_csv(os.path.join(out, "pilot_attribution.csv"))
        print("\n" + label + "attribution of the hand vibration (row shares)")
        print(t.round(2).to_string())
    if "appropriate" in d:
        d = d.copy()
        d["appropriate"] = pd.to_numeric(d["appropriate"], errors="coerce")
        wa = delta(d.dropna(subset=["appropriate"]), "appropriate")
        ta = per_context(wa)
        ta.to_csv(os.path.join(out, "pilot_dA_by_context.csv"), index=False)
        print("\n" + label + "dA = appropriateness(On) - appropriateness(Off), per context")
        print(ta[["participant"] + CONTEXT + ["n_reps", "r_off", "r_on", "dR_mean", "dR_sd", "direction"]]
              .rename(columns={"r_off": "a_off", "r_on": "a_on", "dR_mean": "dA_mean", "dR_sd": "dA_sd"}).to_string(index=False))


def simulate3(path, seed=1):
    """A made-up pilot 3 session (108 trials). Only for checking this script."""
    rng = np.random.default_rng(seed)
    rows, n, block = [], 0, 0
    for r in range(1, 2):
        for cause in rng.permutation(["Self", "External", "Unknown"]):
            block += 1
            cells = [(v, dv, e, st) for v in ("InView", "OutOfView") for dv in ("Idle", "Operating")
                     for e in ("ImpactHaptic", "ImpactOnly", "NoImpact") for st in ("Ball", "Hammer", "Machine")]
            rng.shuffle(cells)
            for v, dv, e, st in cells:
                n += 1
                base = 30 + (40 if dv == "Operating" else 0) - (10 if e == "NoImpact" else 0)
                gain = (30 if dv == "Idle" else 2) + (8 if cause == "Self" else -6 if cause == "Unknown" else 0) + (5 if st == "Machine" else 0)
                score = base + (gain if e == "ImpactHaptic" else 0) + rng.normal(0, 8)
                p_yes = (0.95 if dv == "Idle" else 0.45) if e == "ImpactHaptic" else (0.15 if e == "ImpactOnly" else 0.08)
                rows.append(dict(participant=0, group=1, trial=n, block=block, block_name=cause, round=r, design_version="E1v2",
                                 kind="Main", code="", connectivity="Disconnected", causation=cause, visibility=v, device=dv,
                                 env_haptics="On" if e == "ImpactHaptic" else "Off", stimulus=st, sound="Off",
                                 trigger="Hidden" if cause == "Unknown" else "Shown", event_haptic=e, status="done",
                                 gaze_ok=True, realism=int(np.clip(round(score), 0, 100)),
                                 impact_detected="예" if rng.random() < p_yes else "아니오"))
    os.makedirs(path, exist_ok=True)
    pd.DataFrame(rows).to_csv(os.path.join(path, "trials.csv"), index=False)
    return path


def simulate_exp2(path, seed=1):
    """A made-up E2v2 session with complementary On/Off trials across the two blocks."""
    rng = np.random.default_rng(seed)
    rows, n = [], 0
    offsets = {cue: rng.permutation([3, 4, 5, 6, 7, 8]) for cue in ("Cued", "Uncued")}
    for r in (1, 2):
        cells = []
        for cue, times in offsets.items():
            for known in ("Known", "Unknown"):
                for i, dv in enumerate(("Idle", "Operating")):
                    for j, st in enumerate(("Ball", "Hammer", "Machine")):
                        on = (r + i + j + (known == "Known") + (cue == "Cued")) % 2
                        cells.append((known, cue, dv, "On" if on else "Off", st, int(times[i * 3 + j])))
        rng.shuffle(cells)
        for known, cue, dv, e, st, t in cells:
            n += 1
            gain = 15 + (10 if known == "Known" else 0) + (8 if cue == "Cued" else 0) + (6 if known == "Known" and cue == "Cued" else 0)
            gain *= 1.0 if dv == "Idle" else 0.3
            score = 30 + (35 if dv == "Operating" else 0) + (gain if e == "On" else 0) + rng.normal(0, 8)
            p_yes = (0.95 if dv == "Idle" else 0.6) if e == "On" else 0.05
            rows.append(dict(participant=0, group=1, trial=n, block=r, block_name=f"R{r}", round=r, kind="Main", code="", design_version="E2v2",
                             connectivity="Disconnected", causation="External", visibility="OutOfView", device=dv,
                             env_haptics=e, stimulus=st, sound="Off", trigger="Hidden",
                             event_haptic="ImpactHaptic" if e == "On" else "ImpactOnly",
                             source_info=known, temporal_cue=cue, event_at=t, status="done", gaze_ok=True,
                             realism=int(np.clip(round(score), 0, 100)),
                             impact_detected="예" if rng.random() < p_yes else "아니오"))
    os.makedirs(path, exist_ok=True)
    pd.DataFrame(rows).to_csv(os.path.join(path, "trials.csv"), index=False)
    return path


def simulate(path, seed=1):
    """A made-up pilot session in the logger's format: hand haptics help when the device runs, the environment
    haptic helps more for self-caused and out-of-view drops. Only for checking this script."""
    rng = np.random.default_rng(seed)
    rows, n = [], 0
    for r, causes in enumerate([("Self", "External"), ("External", "Self"), ("Self", "External")], start=1):
        for b, cause in enumerate(causes):
            cells = [(v, dv, e) for v in ("InView", "OutOfView") for dv in ("Idle", "Operating") for e in ("On", "Off")]
            rng.shuffle(cells)
            for v, dv, e in cells:
                n += 1
                base = 45 + (8 if dv == "Operating" else 0)
                gain = 12 + (6 if cause == "Self" else 0) + (6 if v == "OutOfView" else 0) - (8 if dv == "Operating" else 0)
                score = base + (gain if e == "On" else 0) + rng.normal(0, 8)
                rows.append(dict(participant=0, group=1, trial=n, block=2 * (r - 1) + b + 1, block_name=f"R{r}-{cause}", round=r,
                                 kind="Main", code="", connectivity="Disconnected", causation=cause, visibility=v, device=dv,
                                 env_haptics=e, stimulus="Ball", status="done", gaze_ok=True,
                                 realism=int(np.clip(round(score), 0, 100))))
    os.makedirs(path, exist_ok=True)
    pd.DataFrame(rows).to_csv(os.path.join(path, "trials.csv"), index=False)
    return path


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="*")
    ap.add_argument("--out", help="folder for the result tables (default: next to the first input)")
    ap.add_argument("--exclude-gaze", action="store_true", help="drop trials whose gaze check failed")
    ap.add_argument("--simulate", action="store_true", help="analyse a made-up session (labelled SIMULATED)")
    ap.add_argument("--simulate3", action="store_true", help="the same for a made-up pilot 3 session")
    ap.add_argument("--simulate-exp2", action="store_true", help="the same for a made-up experiment 2 session")
    a = ap.parse_args()

    label = ""
    if a.simulate or a.simulate3 or a.simulate_exp2:
        here = a.out or os.path.dirname(os.path.abspath(__file__))
        a.paths = [simulate_exp2(os.path.join(here, "simulated_session_exp2")) if a.simulate_exp2
                   else simulate3(os.path.join(here, "simulated_session3")) if a.simulate3 else simulate(os.path.join(here, "simulated_session"))]
        label = "SIMULATED DATA (not a participant): "
    if not a.paths:
        ap.error("give a session folder or trials.csv (or --simulate)")

    d_all, notes = clean(load(a.paths), a.exclude_gaze)
    if d_all.empty:
        sys.exit("; ".join(notes) + ": no finished main trials to analyse")
    global CONTEXT
    CONTEXT = [c for c in ALL_FACTORS if c in d_all and d_all[c].nunique() > 1]
    is_exp2 = "source_info" in d_all and d_all["source_info"].notna().any()
    out = a.out or (a.paths[0] if os.path.isdir(a.paths[0]) else os.path.dirname(os.path.abspath(a.paths[0])))
    os.makedirs(out, exist_ok=True)
    pd.set_option("display.width", 160)
    pd.set_option("display.float_format", lambda v: f"{v:6.1f}")
    version = d_all["design_version"].iat[0] if "design_version" in d_all else None
    if version in ("E1v3", "E1v3-rear"):
        print(f"{version}: " + "; ".join(notes))
        exp1_v3(d_all, out, rear_only=version == "E1v3-rear")
        rendering_qc(d_all, out)
        print(f"\ntables written to {out}")
        return
    rendering_qc(d_all, out)
    has_event = "event_haptic" in d_all and d_all["event_haptic"].notna().any() and not is_exp2
    d = d_all
    if is_exp2:
        CONTEXT = EXP2_CONTEXT
        d, paired = exp2_pairs(d_all)
    elif has_event:
        # Preserve the experimental factors even if a partial file contains only one level.
        CONTEXT = [c for c in ALL_FACTORS if c in ("causation", "visibility", "device", "stimulus") or c in CONTEXT]
        if "trigger" in CONTEXT and (d_all.groupby("causation")["trigger"].nunique() <= 1).all():
            CONTEXT.remove("trigger")  # pilot 3: the button is hidden exactly in the Unknown blocks
        d = d_all[d_all["event_haptic"].fillna("") != "NoImpact"]  # dR: Impact+Haptic vs Impact only
        notes.append(f"No impact trials {len(d_all) - len(d)} (kept out of dR)")
    print(label + "; ".join(notes))
    if has_event and d.empty:
        pilot3(d_all, out, label)
        print("Only NoImpact trials are available. No On/Off comparisons.")
        return
    w = delta(d)
    if is_exp2:
        exp2(d, w, paired, out, label)
        if not paired:
            print(f"\ntables written to {out}")
            return
    t = per_context(w)
    m = marginals(w)
    w.to_csv(os.path.join(out, "pilot_dR_by_round.csv"), index=False)
    t.to_csv(os.path.join(out, "pilot_dR_by_context.csv"), index=False)
    m.to_csv(os.path.join(out, "pilot_dR_marginals.csv"), index=False)

    print("\n" + label + "dR = realism(On) - realism(Off), per context (mean of the rounds)")
    print(t[["participant"] + CONTEXT + ["n_reps", "r_off", "r_on", "dR_mean", "dR_sd", "direction"]].to_string(index=False))
    print("\n" + label + "dR by factor (all rounds and other factors pooled)")
    print(m.to_string(index=False))
    if t["participant"].nunique() > 1:
        x = across_participants(t)
        x.to_csv(os.path.join(out, "pilot_dR_across_participants.csv"), index=False)
        print("\n" + label + "across participants")
        print(x.to_string(index=False))
    extra_items(d, out, label)
    if has_event:
        pilot3(d_all, out, label)
    if t["source"].nunique() > 1:
        compare(t, out, label)
    print(f"\ntables written to {out}")


if __name__ == "__main__":
    main()
