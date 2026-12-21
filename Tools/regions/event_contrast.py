"""Does each region's vibration follow the scene's background events, or the user's own movement?

For every haptics log of an experiment session (RegionExperiment output folder), per region (Eye, Hand, Around):
  * amp during the background event windows of the scene vs. during its quiet window (Eye/Around should rise
    clearly during events and stay near 0 when quiet);
  * Hand: correlation of the hand signal with the ground-truth speed of the held object;
  * self-motion: mean raw Eye / Around motion while the user is still vs. moving (head turning or hand moving).
    These should be about equal: the lens must not see the user's own movement.

Usage:  python Tools/regions/event_contrast.py <session folder>
"""
import glob
import os
import sys

import numpy as np
import pandas as pd

FACES = ['front', 'back', 'left', 'right', 'up', 'down']
# Background event windows (seconds in the scene's loop) and a quiet window, from RegionScenarioBuilder.
SCENES = {
    'RailwaySite': dict(period=30, events={'passenger train': (1, 6.5), 'pile driver': (9.3, 13.5),
                                           'freight train': (14, 20.5), 'jackhammer': (22.3, 27.5)}, quiet=(27.8, 30)),
    'ShootingRange': dict(period=20, events={'shooter left': (2.1, 7.5), 'shooter right': (11.1, 16.5)}, quiet=(17, 20)),
    'Workshop': dict(period=30, events={'table saw': (2.2, 8.5), 'scroll saw': (10.2, 14.5),
                                        'compressor': (16.2, 21.5), 'hammering': (23.2, 29.5)}, quiet=(0.3, 1.9)),
}


def window(t, period, a, b):
    ph = np.mod(t, period)
    return (ph >= a) & (ph < b)


def main(folder):
    rows = []
    for f in sorted(glob.glob(os.path.join(folder, 'regions_*.csv'))):
        name = os.path.basename(f)[len('regions_'):-len('_20261220_000000.csv')]
        key = name.replace('_', '').replace(' ', '').lower()  # experiment logs: RailwaySite; free play: Railway_site
        scene = next((s for s in SCENES if s.lower() in key), None)
        if scene is None:
            continue
        spec = SCENES[scene]
        df = pd.read_csv(f)
        df = df[df['event'].isna()]
        t = df['scene_time'].to_numpy(float)
        quiet = window(t, spec['period'], *spec['quiet'])
        row = {'trial': name}
        for reg in ('eye', 'around'):
            amp = df['amp_' + reg].to_numpy(float)
            ev = np.zeros_like(t, bool)
            for a, b in spec['events'].values():
                ev |= window(t, spec['period'], a, b)
            row[f'{reg} event/quiet'] = f"{np.nanmean(amp[ev]):.2f}/{np.nanmean(amp[quiet]):.2f}"
        gt = df['gt_speed_hand'].to_numpy(float)
        sig = df['sig_hand'].to_numpy(float)
        ok = np.isfinite(gt) & np.isfinite(sig)
        row['hand r(gt)'] = f"{np.corrcoef(sig[ok], gt[ok])[0, 1]:+.2f}" if ok.sum() > 10 and np.nanstd(gt[ok]) > 0 else ''

        # self-motion: head angular speed and hand speed
        dt = np.gradient(t + np.arange(len(t)) * 1e-6)
        yaw = np.unwrap(np.radians(df['head_yaw'].to_numpy(float)))
        pitch = np.radians(df['head_pitch'].to_numpy(float))
        head = pd.Series(np.degrees(np.hypot(np.gradient(yaw) / dt, np.gradient(pitch) / dt))).rolling(9, center=True, min_periods=1).median().to_numpy()
        hand = np.c_[df.hand_x, df.hand_y, df.hand_z].astype(float)
        hand_speed = pd.Series(np.linalg.norm(np.gradient(hand, axis=0), axis=1) / dt).rolling(9, center=True, min_periods=1).median().to_numpy()
        still = (head < 5) & (hand_speed < 0.05) & quiet
        moving = ((head > 30) | (hand_speed > 0.3)) & quiet
        around_raw = np.nanmax(np.vstack([df['raw_around_' + fc].to_numpy(float) for fc in FACES]), axis=0)
        eye_raw = df['raw_eye'].to_numpy(float)
        if still.sum() > 10 and moving.sum() > 10:
            row['eye raw still/moving'] = f"{np.nanmean(eye_raw[still]):.3f}/{np.nanmean(eye_raw[moving]):.3f}"
            row['around raw still/moving'] = f"{np.nanmean(around_raw[still]):.3f}/{np.nanmean(around_raw[moving]):.3f}"
        rows.append(row)

    if not rows:
        print('No region logs found in', folder)
        return
    pd.set_option('display.width', 220)
    print(pd.DataFrame(rows).set_index('trial').fillna('').to_string())
    print('\nGood: event > quiet for eye/around (quiet near 0), hand r clearly > 0, still ~= moving for raw motion.')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
