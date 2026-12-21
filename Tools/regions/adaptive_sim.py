"""Offline comparison of rules that combine the hand stream and the environment streams (no participants needed).

Every trial logs all 13 analysis views whatever the condition, so any combination rule can be replayed on the same
behaviour. The streams are rebuilt from the per-view signals the way RegionHapticsController does it
(area compensation, max over views, sliding min-max envelope, left/right split), checked against the logged
amplitudes, then each rule gives an output per hand and is scored on:

  tool_dev     mean |out - hand| on a hand while its tool is running   (0 = the tool feels the same as in Hand)
  ev_idle      mean output during background events while no tool runs (higher = events come through)
  ev_active    mean (out - hand)+ during background events on the hand whose tool runs (the event on top of the tool)
  ev_use_any   mean of the larger (out - hand)+ of the two hands during events while any tool runs (free hand counts)
  quiet_idle   mean output in the quiet window while no tool runs     (lower = less buzz)
  lateral      (correct - wrong hand) / (sum) of the environment part for events on one side (1 = perfect)

"Switch (Hand / Around)" is the Switch condition of the experiment, rebuilt from the logged tool levels.

Usage:  python Tools/regions/adaptive_sim.py <session folder> [area_compensation=1.0]
"""
import glob
import os
import sys

import numpy as np
import pandas as pd

FACES = ['front', 'back', 'left', 'right', 'up', 'down']
LATERAL_GAIN = 1.3
ENV_WINDOW, FLOOR, LOGGED_K = 4.0, 0.1, 0.5
ACTIVE = 0.1          # hand amplitude above which the hand's tool counts as running
IDLE = 0.05
# Switch condition (RegionHapticsController): tool level threshold, hold after the tool stops, cross-fade (seconds)
SWITCH_TOOL, SWITCH_HOLD, SWITCH_FADE = 0.1, 0.5, 0.25
# events: (start, end, side) side -1 left, +1 right, 0 front/back
SCENES = {
    'railwaysite': (30, {'passenger train': (1, 6.5, 0), 'pile driver': (9.3, 13.5, -1), 'freight train': (14, 20.5, 0),
                         'jackhammer': (22.3, 27.5, 1)}, (27.8, 30)),
    'shootingrange': (20, {'shooter left': (2.1, 7.5, -1), 'shooter right': (11.1, 16.5, 1)}, (17, 20)),
    'workshop': (30, {'table saw': (2.2, 8.5, 0), 'scroll saw': (10.2, 14.5, 0), 'compressor': (16.2, 21.5, 1),
                      'hammering': (23.2, 29.5, -1)}, (0.3, 1.9)),
}


def envelope(s, t, window=ENV_WINDOW, floor=FLOOR):
    ser = pd.Series(s, index=pd.to_datetime(t, unit='s'))
    r = ser.rolling(f'{int(window * 1000)}ms')
    hi, lo = r.max().to_numpy(), r.min().to_numpy()
    return np.clip((s - lo) / np.maximum(hi - lo, floor), 0, 1)


def slow_median(x, t, window=3.0):
    ser = pd.Series(x, index=pd.to_datetime(t, unit='s'))
    return ser.rolling(f'{int(window * 1000)}ms').median().to_numpy()


def view(df, name, k):
    v = df['view_' + name].to_numpy(float)
    cov = df['cov_' + name].to_numpy(float)
    gain = np.where(cov > 0, np.maximum(cov, 0.01) ** (LOGGED_K - k), 1.0)
    return np.clip(np.nan_to_num(v) * gain, 0, 1)


def split(amp, pan):
    p = np.clip(np.nan_to_num(pan) * LATERAL_GAIN, -9, 9)
    return amp * np.clip(1 - p, 0, 1), amp * np.clip(1 + p, 0, 1)


def streams(df, t, k):
    s = {}
    for h, tag in (('L', 'l'), ('R', 'r')):
        sig = np.max(np.vstack([view(df, f'hand_{tag}_{a}', k) for a in 'xyz']), axis=0)
        held = df['held_left' if h == 'L' else 'held_right'].fillna('').to_numpy() != ''
        sig = np.where(held, sig, 0)
        s['hand' + h] = np.where(held, envelope(sig, t), 0)
    around = envelope(np.max(np.vstack([view(df, 'around_' + f, k) for f in FACES]), axis=0), t)
    eye = envelope(view(df, 'eye', k), t)
    s['aroundL'], s['aroundR'] = split(around, df['pan_around'].to_numpy(float))
    s['eyeL'], s['eyeR'] = split(eye, df['pan_eye'].to_numpy(float))
    s['seesL'] = df['eye_sees_left'].to_numpy(float) > 0
    s['seesR'] = df['eye_sees_right'].to_numpy(float) > 0
    for h, side in (('L', 'left'), ('R', 'right')):
        held = df['held_' + side].fillna('').to_numpy() != ''
        tool = df['tool_' + side].to_numpy(float) if 'tool_' + side in df else s['hand' + h]  # older logs: hand amplitude
        s['switchW' + h] = switch_weight(np.nan_to_num(tool), held, t)
    return s


def switch_weight(tool, held, t):
    """Weight of Hand (1) vs Around (0) for one hand, as the runtime Switch condition computes it."""
    w = np.zeros_like(t)
    until, cur = -1.0, 0.0
    for i in range(len(t)):
        dt = t[i] - t[i - 1] if i else 0.0
        if held[i] and tool[i] > SWITCH_TOOL:
            until = t[i] + SWITCH_HOLD
        if not held[i]:
            until = -1.0
        goal = 1.0 if held[i] and t[i] <= until else 0.0
        step = dt / SWITCH_FADE if SWITCH_FADE > 0 else 1.0
        cur = min(goal, cur + step) if goal > cur else max(goal, cur - step)
        w[i] = cur
    return w


def rules(s, t):
    out = {}
    hL, hR = s['handL'], s['handR']
    aL, aR = s['aroundL'], s['aroundR']
    eL, eR = s['eyeL'], s['eyeR']
    out['Hand'] = (hL, hR)
    out['Around'] = (aL, aR)
    out['Eye (max)'] = (np.maximum(np.where(s['seesL'], hL, 0), eL), np.maximum(np.where(s['seesR'], hR, 0), eR))
    out['World (max)'] = (np.maximum(hL, aL), np.maximum(hR, aR))
    out['World (power sum)'] = (np.clip(np.hypot(hL, aL), 0, 1), np.clip(np.hypot(hR, aR), 0, 1))
    # Switch: per hand Hand while its tool runs (+ hold, cross-faded), else its Around (the runtime condition)
    wL, wR = s['switchWL'], s['switchWR']
    out['Switch (Hand / Around)'] = (wL * hL + (1 - wL) * aL, wR * hR + (1 - wR) * aR)

    # onsets: the environment above its own recent median (sudden events pass, steady ones fade)
    onL, onR = np.clip(aL - slow_median(aL, t), 0, 1), np.clip(aR - slow_median(aR, t), 0, 1)

    def adaptive(h, a, on, duck=False, boost=1.5):
        active = h > ACTIVE
        env_active = np.clip(on * boost, 0, 1)           # while the tool runs only sudden events, a little boosted
        o = np.where(active, np.maximum(h, env_active), np.maximum(h, a))
        if duck:                                          # a sudden event clearly above the tool: tool at half for it
            strong = active & (env_active > h * 0.8) & (env_active > 0.25)
            o = np.where(strong, np.maximum(h * 0.5, env_active), o)
        return o

    out['Adaptive A (tool first + onsets)'] = (adaptive(hL, aL, onL), adaptive(hR, aR, onR))
    out['Adaptive B (A + ducking)'] = (adaptive(hL, aL, onL, duck=True), adaptive(hR, aR, onR, duck=True))
    # free hand: while one hand's tool runs and the other is idle, the idle hand gets the environment of both sides
    busyL, busyR = hL > ACTIVE, hR > ACTIVE
    both = np.maximum(aL, aR)
    out['Adaptive D (free hand gets events)'] = (np.where(busyR & ~busyL, np.maximum(hL, both), np.maximum(hL, aL)),
                                                 np.where(busyL & ~busyR, np.maximum(hR, both), np.maximum(hR, aR)))

    # strong ducking: at an environment onset the tool drops to 40 % and the event is doubled
    def duck_hard(h, a, on):
        trig = (h > ACTIVE) & (on > 0.08)
        return np.where(trig, np.maximum(h * 0.4, np.clip(a * 2, 0, 1)), np.maximum(h, a))

    out['Adaptive E (hard ducking)'] = (duck_hard(hL, aL, onL), duck_hard(hR, aR, onR))
    # gaze weighting: what is in view at full strength, the rest at half
    gL, gR = np.maximum(eL, 0.5 * aL), np.maximum(eR, 0.5 * aR)
    gonL, gonR = np.clip(gL - slow_median(gL, t), 0, 1), np.clip(gR - slow_median(gR, t), 0, 1)
    out['Adaptive C (A, unseen at half)'] = (adaptive(hL, gL, gonL), adaptive(hR, gR, gonR))
    return out


def window(t, period, a, b):
    ph = np.mod(t, period)
    return (ph >= a) & (ph < b)


def score(o, s, t, spec):
    period, events, quiet = spec
    (oL, oR), hL, hR = o, s['handL'], s['handR']
    actL, actR = hL > ACTIVE, hR > ACTIVE
    idle = (hL < IDLE) & (hR < IDLE)
    ev = np.zeros_like(t, bool)
    for a, b, _ in events.values():
        ev |= window(t, period, a, b)
    q = window(t, period, *quiet)
    res = {}
    dev = np.concatenate([np.abs(oL - hL)[actL], np.abs(oR - hR)[actR]])
    res['tool_dev'] = dev.mean() if dev.size else np.nan
    m = ev & idle
    res['ev_idle'] = np.maximum(oL, oR)[m].mean() if m.sum() > 10 else np.nan
    exc = np.concatenate([np.clip(oL - hL, 0, None)[ev & actL], np.clip(oR - hR, 0, None)[ev & actR]])
    res['ev_active'] = exc.mean() if exc.size > 10 else np.nan
    m = ev & (actL | actR)  # events while a tool runs, on either hand (the free hand counts)
    both_exc = np.maximum(np.clip(oL - hL, 0, None), np.clip(oR - hR, 0, None))
    res['ev_use_any'] = both_exc[m].mean() if m.sum() > 10 else np.nan
    m = q & idle
    res['quiet_idle'] = np.maximum(oL, oR)[m].mean() if m.sum() > 10 else np.nan
    num = den = 0.0
    for a, b, side in events.values():
        if side == 0:
            continue
        m = window(t, period, a, b)
        envL, envR = np.clip(oL - hL, 0, None)[m].sum(), np.clip(oR - hR, 0, None)[m].sum()
        good, bad = (envL, envR) if side < 0 else (envR, envL)
        num += good - bad
        den += good + bad
    res['lateral'] = num / den if den > 1e-6 else np.nan
    return res


def main(folder, k):
    rows, check = [], []
    done = None
    trials = os.path.join(folder, 'trials.csv')
    if os.path.exists(trials):  # experiment session: only the trials that ran to the end
        tr = pd.read_csv(trials, encoding='utf-8-sig')
        done = set(tr.loc[tr['status'] == 'done', 'haptics_log'].dropna())
    for f in sorted(glob.glob(os.path.join(folder, 'regions_*.csv'))):
        if done is not None and os.path.basename(f) not in done:
            continue
        key = os.path.basename(f).replace('_', '').lower()
        scene = next((sc for sc in SCENES if sc in key), None)
        if scene is None:
            continue
        df = pd.read_csv(f)
        df = df[df['event'].isna()]
        if len(df) < 500 or 'eye_sees_left' not in df:
            continue
        t = df['scene_time'].to_numpy(float) + np.arange(len(df)) * 1e-7
        # rebuild check: the logged area compensation must reproduce the logged amplitudes
        s0 = streams(df, t, LOGGED_K)
        check.append([np.nanmean(np.abs(s0['handL'] - df['amp_hand_left'])), np.nanmean(np.abs(s0['handR'] - df['amp_hand_right'])),
                      np.nanmean(np.abs(np.maximum(s0['aroundL'], s0['aroundR']) * 0 + envelope(np.max(np.vstack([view(df, 'around_' + fc, LOGGED_K) for fc in FACES]), axis=0), t) - df['amp_around']))])
        s = streams(df, t, k)
        for name, o in rules(s, t).items():
            rows.append({'rule': name, 'trial': os.path.basename(f), **score(o, s, t, SCENES[scene])})
    if not rows:
        sys.exit('no usable logs (needs eye_sees_* columns)')
    c = np.array(check)
    print(f'rebuild check (mean |rebuilt - logged| amplitude): hand L {c[:, 0].mean():.3f}, hand R {c[:, 1].mean():.3f}, around {c[:, 2].mean():.3f}')
    res = pd.DataFrame(rows).groupby('rule', sort=False).mean(numeric_only=True)
    pd.set_option('display.width', 200)
    print(f'\narea compensation {k}; {len(rows) // len(res)} trials; mean over trials\n')
    print(res.round(3).to_string())
    print('\ntool_dev low, ev_idle / ev_active / ev_use_any high, quiet_idle low, lateral high')


if __name__ == '__main__':
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(sys.argv[1], float(sys.argv[2]) if len(sys.argv) > 2 else 1.0)
