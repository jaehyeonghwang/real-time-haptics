"""Event study pilots: realism change from adding the environment haptic.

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
Experiment 2 (mechanism): Source information (Known / Unknown) x Temporal cue (Cued / Uncued) x Device x EnvHaptics x
Stimulus, 2 rounds, all out of view and External, the env haptic always on (a first version also had Off trials):
realism per Source x Cue (x Device) and the detection rate per Source x Cue (dR = On - Off when Off trials exist).

For every context (Causation x Visibility x Device = 8) and every round (1..3, one repetition each):
    dR = realism(EnvHaptics On) - realism(EnvHaptics Off)
Then per context: mean dR over the 3 rounds, SD, and direction consistency (how many rounds have dR > 0 / < 0).

Input: one or more session folders written by EventStudyExperiment (P##_date/ with trials.csv) or trials.csv files.
Uses Main trials with status 'done'; when a trial was aborted and redone, the last 'done' row counts.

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


def load(paths):
    frames = []
    for p in paths:
        f = os.path.join(p, "trials.csv") if os.path.isdir(p) else p
        if not os.path.isfile(f):
            sys.exit(f"not found: {f}")
        d = pd.read_csv(f, encoding="utf-8-sig")
        d["source"] = os.path.dirname(os.path.abspath(f))
        frames.append(d)
    return pd.concat(frames, ignore_index=True)


def clean(d, exclude_gaze):
    n0 = len(d)
    d = d[(d["kind"] == "Main") & (d["status"] == "done")].copy()
    d = d.drop_duplicates(["participant", "trial"], keep="last")
    d["realism"] = pd.to_numeric(d["realism"], errors="coerce")
    d = d.dropna(subset=["realism"])
    notes = [f"rows read {n0}, main trials done {len(d)}"]
    if "gaze_ok" in d:
        bad = d["gaze_ok"].astype(str).str.lower().isin(["false", "0"])
        notes.append(f"gaze check failed in {int(bad.sum())} trials" + (" (excluded)" if exclude_gaze else " (kept; --exclude-gaze drops them)"))
        if exclude_gaze:
            d = d[~bad]
    return d, notes


def delta(d, value="realism"):
    """dR (On - Off of <value>) per participant x context x round."""
    w = d.pivot_table(index=["source", "participant"] + CONTEXT + ["round"], columns="env_haptics", values=value, aggfunc="mean")
    w = w.rename(columns={"On": "r_on", "Off": "r_off"}).reset_index()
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
            "r_off": g["r_off"].mean(),
            "r_on": g["r_on"].mean(),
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
        if r.n_reps == 0:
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
        row.update(n=len(x), dR_mean=x.mean(), dR_se=x.std(ddof=1) / np.sqrt(len(x)) if len(x) > 1 else np.nan)
        row["wilcoxon_p"] = stats.wilcoxon(x).pvalue if len(x) >= 5 and np.any(x != 0) else np.nan
        rows.append(row)
    return pd.DataFrame(rows)


def detection(d, out, label):
    """Pilot 1b: Q2 'did you feel a momentary impact vibration?' Hit = yes with EnvHaptics On, false alarm = yes with
    Off; d' with the log-linear correction (counts + 0.5)."""
    from scipy.stats import norm

    d = d[d["impact_detected"].notna()]  # sessions without Q2 (pilot 1) are left out here
    d = d.assign(yes=(d["impact_detected"] == "예").astype(float))
    rows = []
    for key, g in d.groupby("device"):
        on, off = g[g.env_haptics == "On"], g[g.env_haptics == "Off"]
        h = (on.yes.sum() + 0.5) / (len(on) + 1)
        f = (off.yes.sum() + 0.5) / (len(off) + 1)
        rows.append(dict(device=key, n_on=len(on), hit_rate=on.yes.mean(), n_off=len(off), false_alarm_rate=off.yes.mean(),
                         d_prime=norm.ppf(h) - norm.ppf(f)))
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
    from scipy.stats import norm

    order = ["ImpactHaptic", "ImpactOnly", "NoImpact"]
    r = d.pivot_table(index=CONTEXT, columns="event_haptic", values="realism", aggfunc="mean").reindex(columns=order)
    r["dR_haptic"] = r["ImpactHaptic"] - r["ImpactOnly"]
    r["dR_visual"] = r["ImpactOnly"] - r["NoImpact"]
    r.to_csv(os.path.join(out, "pilot3_realism_by_event.csv"))
    print("\n" + label + "realism per event condition (dR_haptic = Impact+Haptic - Impact only, dR_visual = Impact only - No impact)")
    print(r.round(1).to_string())
    if "impact_detected" not in d or not d["impact_detected"].notna().any():
        return
    q = d[d["impact_detected"].notna()]
    q = q.assign(yes=(q["impact_detected"] == "예").astype(float))
    rows = []
    for f in [x for x in ("device", "causation", "stimulus", "visibility") if x in q and q[x].nunique() > 1]:
        for lvl, g in q.groupby(f):
            n = {e: g[g.event_haptic == e] for e in order}
            hit, fa = n["ImpactHaptic"], n["ImpactOnly"]
            h = (hit.yes.sum() + 0.5) / (len(hit) + 1)
            fr = (fa.yes.sum() + 0.5) / (len(fa) + 1)
            rows.append(dict(factor=f, level=lvl, hit_rate=hit.yes.mean(), fa_impact_only=fa.yes.mean(),
                             fa_no_impact=n["NoImpact"].yes.mean(), d_prime=norm.ppf(h) - norm.ppf(fr),
                             n=len(g)))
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


def exp2(d, out, label):
    """Experiment 2: realism per Source x Cue, alone and per device state, and detection per Source x Cue. With
    EnvHaptics Off trials in the log (the first version) the measure is dR = realism(On) - realism(Off) and detection
    has false alarms; the current version has the env haptic always on, so the measure is realism itself."""
    from scipy.stats import norm

    d = d.copy()
    has_off = (d["env_haptics"] == "Off").any()
    m = "dR" if has_off else "realism"
    # one value per participant x source x cue x device x stimulus x round (dR: the On / Off pair), then averaged
    keys = ["participant", "source_info", "temporal_cue", "device", "stimulus", "round"]  # sessions of one participant merge
    w = d.pivot_table(index=keys, columns="env_haptics", values="realism", aggfunc="mean").reset_index()
    for c in ("On", "Off"):
        if c not in w:
            w[c] = np.nan
    w["v"] = w["On"] - w["Off"] if has_off else w["On"]
    w.to_csv(os.path.join(out, "exp2_cells.csv"), index=False)

    def table(by, name, title):
        agg = dict(n=("v", "count"), mean=("v", "mean"), sd=("v", "std"))
        if has_off:
            agg.update(r_off=("Off", "mean"), r_on=("On", "mean"), share_pos=("v", lambda x: (x > 0).mean()))
        t = w.groupby(by).agg(**agg).reset_index()
        t.to_csv(os.path.join(out, name), index=False)
        print("\n" + label + m + " " + title)
        print(t.to_string(index=False))

    table(["source_info"], "exp2_source.csv", "by source information")
    table(["temporal_cue"], "exp2_cue.csv", "by temporal cue")
    table(["source_info", "temporal_cue"], "exp2_source_cue.csv", "by source x cue")
    table(["device", "source_info"], "exp2_source_by_device.csv", "by source, per device state")
    table(["device", "temporal_cue"], "exp2_cue_by_device.csv", "by cue, per device state")
    table(["device", "source_info", "temporal_cue"], "exp2_source_cue_by_device.csv", "by source x cue, per device state")
    table(["stimulus"], "exp2_stimulus.csv", "by stimulus")

    # contrasts per participant (cell means first): Source effect, Cue effect, and their interaction
    c = w.groupby(["participant", "device", "source_info", "temporal_cue"])["v"].mean().unstack(["source_info", "temporal_cue"])
    rows = []
    for dev in [None] + sorted(w["device"].unique()):
        g = c if dev is None else c.xs(dev, level="device", drop_level=False)
        g = g.groupby("participant").mean()
        kc, ku = g.get(("Known", "Cued")), g.get(("Known", "Uncued"))
        uc, uu = g.get(("Unknown", "Cued")), g.get(("Unknown", "Uncued"))
        if any(x is None for x in (kc, ku, uc, uu)):
            continue
        for name, x in (("source (Known - Unknown)", (kc + ku - uc - uu) / 2), ("cue (Cued - Uncued)", (kc + uc - ku - uu) / 2),
                        ("source x cue", (kc - ku) - (uc - uu))):
            x = x.dropna()
            row = dict(device=dev or "all", contrast=name, n_participants=len(x), mean=x.mean())
            if len(x) >= 2:
                from scipy import stats
                row["t_p"] = stats.ttest_1samp(x, 0).pvalue
            rows.append(row)
    ct = pd.DataFrame(rows)
    ct.to_csv(os.path.join(out, "exp2_contrasts.csv"), index=False)
    print("\n" + label + f"contrasts on {m} (per participant, then averaged; p only with 2+ participants)")
    print(ct.to_string(index=False))

    if "impact_detected" in d and d["impact_detected"].notna().any():
        q = d[d["impact_detected"].notna()].assign(yes=lambda x: (x["impact_detected"] == "예").astype(float))
        rows = []
        for key, g in q.groupby(["device", "source_info", "temporal_cue"]):
            on, off = g[g.env_haptics == "On"], g[g.env_haptics == "Off"]
            h = (on.yes.sum() + 0.5) / (len(on) + 1)
            f = (off.yes.sum() + 0.5) / (len(off) + 1)
            row = dict(zip(["device", "source_info", "temporal_cue"], key), hit_rate=on.yes.mean(), n=len(g))
            if has_off:
                row.update(false_alarm_rate=off.yes.mean(), d_prime=norm.ppf(h) - norm.ppf(f))
            rows.append(row)
        t = pd.DataFrame(rows)
        t.to_csv(os.path.join(out, "exp2_detection.csv"), index=False)
        print("\n" + label + "detection (hit = yes with On" + (", false alarm = yes with Off)" if has_off else "; all trials On)"))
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
    if "impact_detected" in d and d["impact_detected"].notna().any():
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
                rows.append(dict(participant=0, group=1, trial=n, block=block, block_name=cause, round=r,
                                 kind="Main", code="", connectivity="Disconnected", causation=cause, visibility=v, device=dv,
                                 env_haptics="On" if e == "ImpactHaptic" else "Off", stimulus=st, sound="Off",
                                 trigger="Hidden" if cause == "Unknown" else "Shown", event_haptic=e, status="done",
                                 gaze_ok=True, realism=int(np.clip(round(score), 0, 100)),
                                 impact_detected="예" if rng.random() < p_yes else "아니오"))
    os.makedirs(path, exist_ok=True)
    pd.DataFrame(rows).to_csv(os.path.join(path, "trials.csv"), index=False)
    return path


def simulate_exp2(path, seed=1):
    """A made-up experiment 2 session (48 trials, env haptic always on): realism highest with a known source and a countdown,
    mostly when the tool is off. Only for checking this script."""
    rng = np.random.default_rng(seed)
    rows, n = [], 0
    for r in (1, 2):
        cells = []
        for cue in ("Cued", "Uncued"):
            for known in ("Known", "Unknown"):
                times = rng.permutation([3, 4, 5, 6, 7, 8])
                for (dv, st), t in zip([(dv, st) for dv in ("Idle", "Operating") for st in ("Ball", "Hammer", "Machine")], times):
                    cells.append((known, cue, dv, "On", st, int(t)))
        rng.shuffle(cells)
        for known, cue, dv, e, st, t in cells:
            n += 1
            gain = 15 + (10 if known == "Known" else 0) + (8 if cue == "Cued" else 0) + (6 if known == "Known" and cue == "Cued" else 0)
            gain *= 1.0 if dv == "Idle" else 0.3
            score = 30 + (35 if dv == "Operating" else 0) + (gain if e == "On" else 0) + rng.normal(0, 8)
            p_yes = (0.95 if dv == "Idle" else 0.6) if e == "On" else 0.05
            rows.append(dict(participant=0, group=1, trial=n, block=r, block_name=f"R{r}", round=r, kind="Main", code="",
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
        here = os.path.dirname(os.path.abspath(__file__))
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
    if is_exp2 and not (d_all["env_haptics"] == "Off").any():
        # experiment 2 with the env haptic always on: no On / Off pairs, only the experiment 2 tables
        out = a.out or (a.paths[0] if os.path.isdir(a.paths[0]) else os.path.dirname(os.path.abspath(a.paths[0])))
        os.makedirs(out, exist_ok=True)
        pd.set_option("display.width", 160)
        pd.set_option("display.float_format", lambda v: f"{v:6.1f}")
        print(label + "; ".join(notes))
        exp2(d_all, out, label)
        print(f"\ntables written to {out}")
        return
    has_event = "event_haptic" in d_all and d_all["event_haptic"].notna().any() and not is_exp2
    d = d_all
    if has_event:
        if "trigger" in CONTEXT and (d_all.groupby("causation")["trigger"].nunique() <= 1).all():
            CONTEXT.remove("trigger")  # pilot 3: the button is hidden exactly in the Unknown blocks
        d = d_all[d_all["event_haptic"].fillna("") != "NoImpact"]  # dR: Impact+Haptic vs Impact only
        notes.append(f"No impact trials {len(d_all) - len(d)} (kept out of dR)")
    w = delta(d)
    t = per_context(w)
    m = marginals(w)
    out = a.out or (a.paths[0] if os.path.isdir(a.paths[0]) else os.path.dirname(os.path.abspath(a.paths[0])))
    os.makedirs(out, exist_ok=True)
    w.to_csv(os.path.join(out, "pilot_dR_by_round.csv"), index=False)
    t.to_csv(os.path.join(out, "pilot_dR_by_context.csv"), index=False)
    m.to_csv(os.path.join(out, "pilot_dR_marginals.csv"), index=False)

    pd.set_option("display.width", 160)
    pd.set_option("display.float_format", lambda v: f"{v:6.1f}")
    print(label + "; ".join(notes))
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
    if is_exp2:
        exp2(d_all, out, label)
    if t["source"].nunique() > 1:
        compare(t, out, label)
    print(f"\ntables written to {out}")


if __name__ == "__main__":
    main()
