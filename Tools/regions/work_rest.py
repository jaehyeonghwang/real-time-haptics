"""Work / rest analysis of an experiment session with the RegionWorkCue task.

The cue splits each background loop into work and rest blocks and swaps them on the next loop, so every background
event happens once while the participant works (a tool runs: under max-combination it masks the environment on that
hand) and once while they rest (the environment reaches the hands). Per trial and phase this prints:

  comply     work: share of time a tool runs (level > 0.1); rest: share of time no tool runs (level < 0.05; the
             experiment stops the tools in rest blocks, so this is 1 there)
  tries      share of time the trigger is pulled (> 0.5) although the tool is stopped (rest only)
  ev         mean output (larger hand) during background events
  non-ev     mean output outside the events
  contrast   ev - non-ev  (how much the background events come through)
  on-top     during events: mean of the larger (out - hand)+ of the two hands (the event above the tool / the free hand)

then the mean per condition x phase and the ratings per condition. The second and third seconds after a switch are
kept, the first second and the last half-second before a switch are dropped (reaction to the cue).
Logs without work_phase (before the cue) get the phase the cue would have shown, from scene_time.

Usage:  python Tools/regions/work_rest.py <session folder>
"""
import glob
import os
import sys

import numpy as np
import pandas as pd

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from adaptive_sim import SCENES  # noqa: E402  event windows per scene: (period, {name: (start, end, side)}, quiet)

BLOCKS = {'railwaysite': 4, 'shootingrange': 2, 'workshop': 4}  # RegionScenarioBuilder: cue.blocksPerLoop
RUN, IDLE = 0.1, 0.05
SETTLE, PRE = 1.0, 0.5


def cue_phase(t, loop, blocks):
    block = loop / blocks
    return ((np.floor(t / block) + np.floor(t / loop)) % 2 == 0).astype(int)


def main(folder):
    trials = None
    tpath = os.path.join(folder, 'trials.csv')
    if os.path.exists(tpath):
        trials = pd.read_csv(tpath, encoding='utf-8-sig')
        done = trials[(trials['status'] == 'done') & (trials['practice'] == 0)]
        logs = {r.haptics_log: r.condition for r in done.itertuples() if isinstance(r.haptics_log, str)}
    else:
        logs = None
    rows = []
    for f in sorted(glob.glob(os.path.join(folder, 'regions_*.csv'))):
        base = os.path.basename(f)
        if logs is not None and base not in logs:
            continue
        key = base.replace('_', '').lower()
        scene = next((sc for sc in SCENES if sc in key), None)
        if scene is None:
            continue
        loop, events, _ = SCENES[scene]
        df = pd.read_csv(f)
        df = df[df['event'].isna()]
        if len(df) < 300:
            continue
        cond = logs[base] if logs else next((c for c in ('Eye', 'Hand', 'Around', 'World') if f'_{c}_' in base), '?')
        t = df['scene_time'].to_numpy(float)
        block = loop / BLOCKS[scene]
        cued = 'work_phase' in df and (df['work_phase'] >= 0).any()
        phase = df['work_phase'].to_numpy(int) if cued else cue_phase(t, loop, BLOCKS[scene])
        into = np.mod(t, block)
        keep = (into >= SETTLE) & (into <= block - PRE) & (phase >= 0)
        if 'tool_left' in df:
            tool = np.maximum(df['tool_left'].to_numpy(float), df['tool_right'].to_numpy(float))
        else:  # before the cue: the hand stream as a stand-in for the trigger
            tool = np.maximum(df['amp_hand_left'].to_numpy(float), df['amp_hand_right'].to_numpy(float))
        outL, outR = df['out_left'].to_numpy(float), df['out_right'].to_numpy(float)
        hL, hR = df['amp_hand_left'].to_numpy(float), df['amp_hand_right'].to_numpy(float)
        out = np.maximum(outL, outR)
        top = np.maximum(np.clip(outL - hL, 0, None), np.clip(outR - hR, 0, None))
        ph = np.mod(t, loop)
        ev = np.zeros_like(t, bool)
        for a, b, _side in events.values():
            ev |= (ph >= a) & (ph < b)
        for p, name in ((1, 'work'), (0, 'rest')):
            m = keep & (phase == p)
            if m.sum() < 30:
                continue
            comply = np.mean(tool[m] > RUN) if p == 1 else np.mean(tool[m] < IDLE)
            tries = np.nan
            if p == 0 and 'trig_left' in df:
                trig = np.maximum(df['trig_left'].to_numpy(float), df['trig_right'].to_numpy(float))
                tries = np.mean(trig[m] > 0.5)
            e, n = m & ev, m & ~ev
            rows.append(dict(trial=base[len('regions_'):-len('_20261220_000000.csv')], scene=scene, condition=cond,
                             phase=name, cued=cued, comply=comply, tries=tries,
                             ev=np.nanmean(out[e]) if e.any() else np.nan,
                             non_ev=np.nanmean(out[n]) if n.any() else np.nan,
                             on_top=np.nanmean(top[e]) if e.any() else np.nan))
    if not rows:
        print('No region logs found in', folder)
        return
    r = pd.DataFrame(rows)
    r['contrast'] = r['ev'] - r['non_ev']
    pd.set_option('display.width', 220)
    pd.set_option('display.float_format', '{:.3f}'.format)
    if not r['cued'].all():
        print('NOTE: some logs have no work_phase column: phase taken from scene_time (the participant saw no cue).\n')
    print(r.drop(columns='cued').set_index(['trial', 'phase']).to_string())
    print('\nMean per condition x phase:')
    order = ['Hand', 'Eye', 'Around', 'World']
    s = r.groupby(['condition', 'phase'])[['comply', 'tries', 'ev', 'non_ev', 'contrast', 'on_top']].mean()
    s = s.reindex([(c, p) for c in order for p in ('work', 'rest') if (c, p) in s.index])
    print(s.to_string())
    if trials is not None:
        items = [c for c in ('harmony', 'tool', 'surround', 'distraction', 'presence', 'overall') if c in trials]
        d = trials[(trials['status'] == 'done') & (trials['practice'] == 0)]
        if len(d):
            print('\nRatings per condition (mean over trials):')
            print(d.groupby('condition')[items].mean().reindex([c for c in order if c in set(d['condition'])]).to_string())
    print('\nRead: rest contrast = events reaching an idle hand (Around / World / Eye should be > Hand);'
          '\n      work on_top = events felt above the running tool or on the free hand; comply should be > 0.8.')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
