"""Compare the region conditions (Eye, Hand, Around, World and, in newer logs, Switch) of a RegionHapticsController log.

For each regions_*.csv given (or found in the default log folder) it writes, next to --out:
  <scenario>_timeline.png  per condition: the vibration amplitude and that region's ground-truth speed (both 0..1)
  <scenario>_specificity.png  correlation of each condition's signal with each region's ground truth
  summary.csv  one row per scenario x condition

Ground truth is the summed speed (or acceleration) of the tagged RegionMotionSource objects in the region, relative
to the body. The signal lags it by the capture and smoothing delay, so the correlation is taken at the best lag in
0..max-lag seconds (the lag is reported).

  python Tools/regions/compare_regions.py [csv ...] [--out DIR] [--truth speed|accel] [--max-lag 1.0] [--skip 10]
"""
import argparse
import glob
import os
import sys

import numpy as np
import pandas as pd

CONDS = ["eye", "hand", "around", "world", "switch"]
NAMES = {"eye": "Eye", "hand": "Hand", "around": "Around", "world": "World", "switch": "Switch"}
# conditions made of other conditions: their correlation with their own parts is not a confusion
PARTS = {"world": ("hand", "around"), "switch": ("hand", "around")}


def related(a, b):
    return b in PARTS.get(a, ()) or a in PARTS.get(b, ()) or (a in PARTS and b in PARTS)
SIG = "#257de0"   # categorical slot 1
GT = "#f47230"    # categorical slot 2
INK, INK2, GRID = "#191919", "#666666", "#e6e6e6"


def default_log_dir():
    base = os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow")
    hits = glob.glob(os.path.join(base, "*", "*", "HapticLensLogs"))
    return hits[0] if hits else "."


def load(path, skip):
    df = pd.read_csv(path)
    df = df[df["event"].isna()].copy()
    for c in df.columns:
        if c not in ("scenario", "event", "selected"):
            df[c] = pd.to_numeric(df[c], errors="coerce")
    df = df[df["scene_time"] >= skip].reset_index(drop=True)
    return df


def lagged_corr(sig, gt, dt, max_lag):
    """Best Pearson r of sig(t) against gt(t - lag) for lag in [0, max_lag]."""
    best = (np.nan, 0.0)
    for k in range(0, int(round(max_lag / dt)) + 1):
        a = sig[k:]
        b = gt[: len(gt) - k] if k else gt
        if len(a) < 10 or np.std(a) < 1e-9 or np.std(b) < 1e-9:
            continue
        r = np.corrcoef(a, b)[0, 1]
        if np.isnan(best[0]) or r > best[0]:
            best = (r, k * dt)
    return best


def style(ax):
    for s in ("top", "right"):
        ax.spines[s].set_visible(False)
    for s in ("left", "bottom"):
        ax.spines[s].set_color(GRID)
    ax.tick_params(colors=INK2, labelsize=8, length=0)
    ax.grid(axis="y", color=GRID, linewidth=0.8)
    ax.set_axisbelow(True)


def timeline(df, scen, truth, out, conds):
    import matplotlib.pyplot as plt
    t = df["scene_time"].to_numpy()
    fig, axes = plt.subplots(len(conds), 1, figsize=(11, 1.9 * len(conds)), sharex=True)
    for ax, c in zip(axes, conds):
        g = df[f"gt_{truth}_{c}"].to_numpy()
        gmax = np.nanmax(g) if np.nanmax(g) > 0 else 1.0
        ax.plot(t, g / gmax, color=GT, linewidth=1.5)
        ax.plot(t, df[f"amp_{c}"], color=SIG, linewidth=2)
        style(ax)
        ax.set_ylim(-0.02, 1.08)
        ax.set_yticks([0, 0.5, 1])
        ax.set_ylabel(NAMES[c], color=INK, fontsize=10, rotation=0, ha="right", va="center", labelpad=10)
    axes[0].text(t[0], 1.13, "vibration amplitude", color=SIG, fontsize=9, fontweight="bold", transform=axes[0].transData)
    axes[0].text(t[0] + (t[-1] - t[0]) * 0.18, 1.13, f"ground-truth {truth} of the region (÷ its max)", color=GT,
                 fontsize=9, fontweight="bold", transform=axes[0].transData)
    axes[-1].set_xlabel("scene time (s)", color=INK2, fontsize=9)
    fig.suptitle(f"{scen}: what each region condition makes you feel", x=0.06, ha="left", color=INK, fontsize=12)
    fig.tight_layout(rect=(0, 0, 1, 0.96))
    fig.savefig(out, dpi=130, facecolor="white")
    plt.close(fig)


def specificity(mat, scen, truth, out, conds):
    import matplotlib.pyplot as plt
    from matplotlib.colors import LinearSegmentedColormap
    cmap = LinearSegmentedColormap.from_list("div", ["#f47230", "#efefef", "#257de0"])
    fig, ax = plt.subplots(figsize=(5.2, 4.4))
    ax.imshow(mat, cmap=cmap, vmin=-1, vmax=1)
    n = len(conds)
    for i in range(n):
        for j in range(n):
            v = mat[i, j]
            ax.text(j, i, "–" if np.isnan(v) else f"{v:.2f}", ha="center", va="center",
                    color=INK, fontsize=10, fontweight="bold" if i == j else "normal")
    ax.set_xticks(range(n), [NAMES[c] for c in conds])
    ax.set_yticks(range(n), [NAMES[c] for c in conds])
    ax.set_xlabel(f"ground-truth {truth} of region", color=INK2, fontsize=9)
    ax.set_ylabel("condition signal", color=INK2, fontsize=9)
    ax.tick_params(colors=INK, length=0)
    for s in ax.spines.values():
        s.set_visible(False)
    ax.set_title(f"{scen}: Pearson r (best lag), diagonal = own region", color=INK, fontsize=10, loc="left")
    fig.tight_layout()
    fig.savefig(out, dpi=130, facecolor="white")
    plt.close(fig)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("csv", nargs="*")
    ap.add_argument("--out", default="region_report")
    ap.add_argument("--truth", choices=["speed", "accel"], default="speed")
    ap.add_argument("--max-lag", type=float, default=1.0)
    ap.add_argument("--skip", type=float, default=10.0, help="seconds dropped at the start (normaliser warm-up)")
    ap.add_argument("--no-plots", action="store_true")
    a = ap.parse_args()

    paths = a.csv or sorted(glob.glob(os.path.join(default_log_dir(), "regions_*.csv")))
    if not paths:
        sys.exit("no regions_*.csv found")
    os.makedirs(a.out, exist_ok=True)
    rows = []
    for p in paths:
        df = load(p, a.skip)
        if len(df) < 20:
            print(f"skip {p}: {len(df)} rows")
            continue
        scen = str(df["scenario"].iloc[0])
        dt = float(np.median(np.diff(df["scene_time"])))
        conds = [c for c in CONDS if f"sig_{c}" in df.columns]  # older logs have no Switch
        n = len(conds)
        mat = np.full((n, n), np.nan)
        lags = np.zeros((n, n))
        for i, c in enumerate(conds):
            for j, r in enumerate(conds):
                mat[i, j], lags[i, j] = lagged_corr(df[f"sig_{c}"].to_numpy(), df[f"gt_{a.truth}_{r}"].to_numpy(), dt, a.max_lag)
        for i, c in enumerate(conds):
            amp = df[f"amp_{c}"].to_numpy()
            others = [mat[i, j] for j in range(n) if j != i and not related(conds[i], conds[j])]
            rows.append({
                "scenario": scen, "condition": NAMES[c], "rows": len(df), "dt": round(dt, 4),
                "mean_amp": round(float(amp.mean()), 3), "active_frac": round(float((amp > 0.15).mean()), 3),
                f"r_own_{a.truth}": round(float(mat[i, i]), 3), "lag_s": round(float(lags[i, i]), 3),
                "r_other_max": round(float(np.nanmax(others)), 3) if len(others) and not np.all(np.isnan(others)) else np.nan,
                "gt_active_frac": round(float((df[f"gt_{a.truth}_{c}"] > 0.05).mean()), 3),
            })
        if not a.no_plots:
            name = scen.replace(" ", "_")
            timeline(df, scen, a.truth, os.path.join(a.out, f"{name}_timeline.png"), conds)
            specificity(mat, scen, a.truth, os.path.join(a.out, f"{name}_specificity.png"), conds)
        print(f"{scen}: {len(df)} rows from {p}")
    res = pd.DataFrame(rows)
    res.to_csv(os.path.join(a.out, "summary.csv"), index=False)
    with pd.option_context("display.width", 160, "display.max_columns", 20):
        print(res.to_string(index=False))


if __name__ == "__main__":
    main()
