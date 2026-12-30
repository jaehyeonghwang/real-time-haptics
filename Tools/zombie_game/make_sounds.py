"""Sounds of the zombie game that are not taken from Kenney's packs: gun shots, zombie voices, ghost, bells and the
music-box waltz. Everything here is synthesised, nothing is sampled.

  python Tools/zombie_game/make_sounds.py [project root]        (needs numpy, scipy, soundfile)
"""
import os, sys
import numpy as np
import soundfile as sf
from scipy.signal import butter, sosfilt, sosfiltfilt

SR = 44100
root = sys.argv[1] if len(sys.argv) > 1 else '.'
OUT = os.path.join(root, 'Assets', 'ZombieGame', 'Audio')
os.makedirs(OUT, exist_ok=True)


def T(d): return np.arange(int(d * SR)) / SR
def filt(x, lo=None, hi=None, order=2):
    if lo and hi: s = butter(order, [lo, hi], 'bandpass', fs=SR, output='sos')
    elif hi: s = butter(order, hi, 'lowpass', fs=SR, output='sos')
    else: s = butter(order, lo, 'highpass', fs=SR, output='sos')
    return sosfilt(s, x)
def sweep(d, f0, f1, tau):
    t = T(d); f = f1 + (f0 - f1) * np.exp(-t / tau)
    return np.sin(2 * np.pi * np.cumsum(f) / SR)
def dec(d, tau, attack=0.0008):
    t = T(d); return np.minimum(t / attack, 1) * np.exp(-t / tau)
def add(a, b, at=0.0, g=1.0):
    i = int(at * SR); n = max(len(a), i + len(b)); o = np.zeros(n); o[:len(a)] = a; o[i:i + len(b)] += b * g; return o
def fade(x, a=0.002, r=0.02):
    n = len(x); e = np.ones(n); na, nr = int(a * SR), int(r * SR)
    if na: e[:na] = np.linspace(0, 1, na)
    if nr: e[-nr:] *= np.linspace(1, 0, nr)
    return x * e
def save(name, x, peak=0.9, fmt='wav'):
    x = np.asarray(x, float); x = x / max(np.abs(x).max(), 1e-9) * peak
    p = os.path.join(OUT, f'{name}.{fmt}')
    with sf.SoundFile(p, 'w', SR, 1, subtype='PCM_16' if fmt == 'wav' else 'VORBIS') as f:
        for i in range(0, len(x), 4096): f.write(x[i:i + 4096])  # libsndfile overflows its stack on long Vorbis blocks
    print(f'{name:16s} {len(x) / SR:5.2f} s')


# ---- guns ---------------------------------------------------------------------------------------------------------
def shot(rng, d, burst, body, f0, f1, tail, cork, bright):
    n = rng.standard_normal(int(d * SR))
    click = filt(n, 2500, 9500) * dec(d, 0.0022, 0.0002)
    b = filt(n, 450, bright) * (dec(d, burst) + 0.3 * dec(d, burst * 3.5))
    th = sweep(d, f0, f1, 0.035) * dec(d, body)
    ck = np.sin(2 * np.pi * np.cumsum(420 + 11000 * T(d) * (T(d) < 0.05)) / SR) * dec(d, 0.016)
    tl = filt(rng.standard_normal(int(d * SR)), 150, 1300) * dec(d, tail, 0.01)
    x = 0.7 * click + 1.0 * b + 1.25 * th + cork * ck + 0.16 * tl
    for at, g in ((0.093, 0.06), (0.171, 0.035)): x = add(x, filt(b + th, None, 1600), at, g)[:len(x)]
    return fade(np.tanh(1.7 * x), 0, 0.03)

for i in range(3): save(f'pistol_{i}', shot(np.random.default_rng(10 + i), 0.42, 0.016, 0.055, 330 * (1 + .04 * (i - 1)), 74, 0.13, 0.42, 6800))
for i in range(4): save(f'mg_{i}', shot(np.random.default_rng(20 + i), 0.24, 0.010, 0.032, 250 * (1 + .05 * (i - 1.5)), 88, 0.06, 0.25, 7800), 0.85)

# ---- voices: pulse source through moving formants --------------------------------------------------------------------
VOW = {'eu': (380, 1350, 2500), 'eo': (640, 1080, 2650), 'u': (340, 820, 2350), 'o': (520, 900, 2500), 'a': (860, 1420, 2750), 'm': (270, 900, 2100), 'e': (560, 1850, 2650)}
def curve(points, n):  # [(time share, value)] -> smooth curve
    p = np.array(points, float); x = np.linspace(0, 1, n); y = np.interp(x, p[:, 0], p[:, 1]); k = max(3, n // 24) | 1
    return np.convolve(np.pad(y, k // 2, mode='edge'), np.hanning(k + 2)[1:-1] / np.hanning(k + 2).sum(), 'valid')[:n]
def voice(d, pitch, vowels, amp, seed, size=1.2, vib=(5.0, 0.02), rough=0.25, breath=0.06):
    rng = np.random.default_rng(seed); n = int(d * SR); t = np.arange(n) / SR
    f0 = curve(pitch, n) * (1 + vib[1] * np.sin(2 * np.pi * vib[0] * t + rng.uniform(0, 6))) * (1 + 0.012 * filt(rng.standard_normal(n), None, 18) * 20)
    ph = np.cumsum(f0) / SR; fr = ph % 1.0
    src = np.where(fr < 0.62, 0.5 - 0.5 * np.cos(np.pi * fr / 0.62), np.cos(np.pi / 2 * (fr - 0.62) / 0.16) * (fr < 0.78))
    src = np.diff(src, prepend=src[0]) * 30
    src *= 1 + rough * np.sin(np.pi * ph) + 0.5 * rough * np.sin(2 * np.pi * ph / 3)
    src = src + breath * rng.standard_normal(n) * (0.4 + 0.6 * (fr < 0.6))
    F = [curve([(p, VOW[v][k] * size) for p, v in vowels], n) for k in range(3)]
    out = np.zeros(n)
    for k, (bw, g) in enumerate(((90, 1.0), (120, 0.6), (190, 0.28))):
        y1 = y2 = 0.0; y = np.empty(n); B = 128
        r = np.exp(-np.pi * bw * size / SR)
        for i in range(0, n, B):
            c = 2 * r * np.cos(2 * np.pi * F[k][i] / SR); norm = (1 - r) * np.sqrt(1 - 2 * r * np.cos(4 * np.pi * F[k][i] / SR) + r * r)
            for j in range(i, min(i + B, n)):
                y0 = norm * src[j] + c * y1 - r * r * y2; y[j] = y0; y2 = y1; y1 = y0
        out += g * y
    return fade(np.tanh(2.2 * out / np.abs(out).max()) * curve(amp, n), 0.004, 0.02)

SOFT = [(0, 0), (.12, .8), (.5, 1), (.8, .7), (1, 0)]
HIT = [(0, .2), (.06, 1), (.4, .8), (1, 0)]
save('groan_0', voice(1.15, [(0, 150), (.35, 196), (1, 136)], [(0, 'eu'), (.35, 'eo'), (1, 'eo')], SOFT, 1))
save('groan_1', voice(1.35, [(0, 128), (.4, 168), (1, 108)], [(0, 'u'), (.45, 'o'), (1, 'u')], SOFT, 2))
save('groan_2', voice(0.95, [(0, 140), (.5, 150), (1, 236)], [(0, 'eo'), (1, 'eo')], SOFT, 3))
save('groan_3', voice(1.30, [(0, 176), (.3, 150), (.6, 188), (1, 140)], [(0, 'm'), (.35, 'm'), (.5, 'eo'), (1, 'a')], SOFT, 4))
save('hurt_0', voice(0.26, [(0, 330), (1, 190)], [(0, 'eo'), (1, 'eo')], HIT, 5, vib=(0, 0)))
save('hurt_1', voice(0.24, [(0, 380), (1, 230)], [(0, 'a'), (1, 'eo')], HIT, 6, vib=(0, 0)))
save('hurt_2', voice(0.30, [(0, 270), (.3, 300), (1, 170)], [(0, 'u'), (1, 'eo')], HIT, 7, vib=(0, 0)))
save('die_0', voice(0.80, [(0, 440), (.2, 470), (1, 130)], [(0, 'eu'), (.3, 'a'), (1, 'eu')], [(0, .3), (.08, 1), (.6, .8), (1, 0)], 8, vib=(8, .05)))
save('die_1', voice(0.72, [(0, 360), (1, 110)], [(0, 'a'), (1, 'o')], [(0, .3), (.08, 1), (.6, .7), (1, 0)], 9, vib=(9, .06)))
save('die_2', voice(0.66, [(0, 520), (.5, 300), (.75, 360), (1, 210)], [(0, 'e'), (.6, 'eo'), (1, 'eu')], [(0, .3), (.08, 1), (.6, .7), (1, 0)], 10, vib=(10, .05)))
save('attack_0', voice(0.46, [(0, 170), (.45, 330), (1, 220)], [(0, 'u'), (.4, 'a'), (1, 'a')], [(0, .1), (.35, .7), (.5, 1), (1, 0)], 11, rough=.45))
save('attack_1', voice(0.42, [(0, 210), (.5, 380), (1, 260)], [(0, 'eu'), (.4, 'a'), (1, 'eo')], [(0, .1), (.35, .7), (.5, 1), (1, 0)], 12, rough=.45))
save('rise_0', voice(1.5, [(0, 96), (.5, 128), (.8, 200), (1, 150)], [(0, 'm'), (.4, 'eu'), (.8, 'eo'), (1, 'eo')], [(0, 0), (.3, .5), (.8, 1), (1, 0)], 13, rough=.4))

# ---- small toy sounds --------------------------------------------------------------------------------------------------
def pop(f0, f1, d=0.13):
    t = T(d); f = f0 + (f1 - f0) * np.minimum(t / 0.05, 1) ** 0.7
    return fade(np.sin(2 * np.pi * np.cumsum(f) / SR) * dec(d, 0.028) + 0.25 * filt(np.random.default_rng(3).standard_normal(len(t)), 1500, 7000) * dec(d, 0.004), 0, 0.02)
save('pop_0', pop(260, 1050)); save('pop_1', pop(320, 1300)); save('pop_2', pop(210, 860))
def bell(d, f, parts=((1, 1, .42), (2.0, .35, .22), (2.76, .5, .16), (5.4, .22, .06))):
    return fade(sum(g * np.sin(2 * np.pi * f * m * T(d)) * dec(d, tau) for m, g, tau in parts), 0, 0.05)
save('headshot', add(bell(0.7, 1318.5), bell(0.6, 1976), 0.055, 0.8))
save('blip', add(bell(0.22, 988, ((1, 1, .06), (2, .3, .03))), bell(0.3, 1319, ((1, 1, .09), (2, .3, .04))), 0.06))
t = T(1.5)
gh = np.sin(2 * np.pi * np.cumsum(np.interp(t, [0, .5, 1.5], [430, 760, 1040]) * (1 + .035 * np.sin(2 * np.pi * 6.2 * t))) / SR)
save('ghost', fade((gh + .18 * np.sin(2 * np.arcsin(np.clip(gh, -1, 1)))) * np.interp(t, [0, .25, .9, 1.5], [0, 1, .6, 0]), .01, .1), 0.6)
save('bonk', fade(np.sin(2 * np.pi * 300 * T(.35)) * dec(.35, .05) + .6 * np.sin(2 * np.pi * 790 * T(.35)) * dec(.35, .025) + .9 * sweep(.35, 160, 70, .03) * dec(.35, .07), 0, .05))
owl = lambda d, f: np.sin(2 * np.pi * np.cumsum(f * (1 - .06 * np.linspace(0, 1, int(d * SR)) ** 2)) / SR) * np.sin(np.pi * np.linspace(0, 1, int(d * SR))) ** .6
hoot = add(add(owl(.22, 392), owl(.16, 392), .34, .7), owl(.62, 370), .62)
save('owl', add(hoot, filt(hoot, None, 900), .16, .25), 0.7)

# ---- night air: crickets and wind, a loop --------------------------------------------------------------------------------
D = 14.0; X = 2.0; rng = np.random.default_rng(5); n = int((D + X) * SR); t = np.arange(n) / SR
wind = filt(rng.standard_normal(n), 120, 520) * (0.55 + 0.45 * np.sin(2 * np.pi * t / 6.7 + 1)) * 0.5
cr = np.zeros(n)
for f, rate, off, g in ((4150, 1.55, 0, .5), (4620, 1.23, .4, .35), (3870, .91, .8, .28)):
    gate = np.clip(np.sin(2 * np.pi * rate * (t - off)) * 3 - 1.4, 0, 1); cr += g * np.sin(2 * np.pi * f * t) * (0.5 + 0.5 * np.sin(2 * np.pi * 27 * t)) ** 2 * gate
x = wind + 0.22 * cr
nx, nd = int(X * SR), int(D * SR); w = np.linspace(0, 1, nx); loop = x[:nd].copy(); loop[:nx] = x[:nx] * np.sqrt(w) + x[nd:nd + nx] * np.sqrt(1 - w)
save('night', loop, 0.5, 'ogg')

# ---- music box waltz (own tune, A minor, 3/4) --------------------------------------------------------------------------------
N = {k: i for i, k in enumerate('C C# D D# E F F# G G# A A# B'.split())}
hz = lambda s: 440 * 2 ** ((N[s[:-1]] + 12 * (int(s[-1]) + 1) - 69) / 12)
BPM = 138; q = 60 / BPM
A1 = ['A4 C5 E5', 'A5:2 E5', 'F5 E5 D5', 'E5:2 C5', 'A4 C5 F5', 'E5:2 G5', 'E5 D5 B4', 'G#4:2 E5']
A2 = ['A4 C5 E5', 'A5:2 E5', 'F5 G5 F5', 'E5:2 C5', 'D5 C5 A4', 'B4 G#4 B4', 'A4:3', '-:2 E5']
B1 = ['G5 E5 C5', 'B4 D5 G5', 'E5 C5 A4', 'B4:2 E5', 'F5 A5 F5', 'E5 G5 E5', 'D5 F5 A5', 'G#5:2 E5']
A3 = A2[:6] + ['A5:3', '-:3']
CH = {'Am': ('A2', 'A3 C4 E4'), 'Dm': ('D3', 'A3 D4 F4'), 'F': ('F2', 'A3 C4 F4'), 'C': ('C3', 'G3 C4 E4'), 'E7': ('E2', 'G#3 B3 D4'), 'G': ('G2', 'G3 B3 D4'), 'Em': ('E2', 'G3 B3 E4')}
C1 = 'Am Am Dm Am F C E7 E7'.split(); C2 = 'Am Am Dm Am F E7 Am Am'.split(); C3 = 'C G Am Em F C Dm E7'.split()
bars = list(zip(A1 + A2 + B1 + A3, C1 + C2 + C3 + C2))
L = int(len(bars) * 3 * q * SR); mus = np.zeros(L + 3 * SR); rng = np.random.default_rng(8)
def note(f, d, parts, g):
    t = T(d); return g * sum(a * np.sin(2 * np.pi * f * m * (1 + rng.uniform(-.0006, .0006)) * t) * np.exp(-t / tau) for m, a, tau in parts) * np.minimum(t / .002, 1)
BOX = ((1, 1, .55), (2, .28, .25), (3.01, .16, .12), (6.2, .10, .035)); PIZ = ((1, 1, .22), (2, .45, .12), (3, .2, .07), (4, .08, .04)); PAD = ((1, 1, .16), (2, .25, .08))
def put(x, at): i = int(at * SR); mus[i:i + len(x)] += x[:len(mus) - i]
for b, (mel, ch) in enumerate(bars):
    t0 = b * 3 * q; bass, notes = CH[ch]; put(note(hz(bass), .9, PIZ, .5), t0 + rng.uniform(0, .008))
    for beat in (1, 2):
        for k, nt in enumerate(notes.split()): put(note(hz(nt), .5, PAD, .16), t0 + beat * q + k * .006 + rng.uniform(0, .008))
    at = 0
    for tok in mel.split():
        nm, _, ln = tok.partition(':'); ln = int(ln or 1)
        if nm != '-':
            put(note(hz(nm), 1.8, BOX, .42), t0 + at * q + rng.uniform(0, .012)); put(note(hz(nm) * 2, 1.0, BOX, .07), t0 + at * q + .01)
        at += ln
mus[:3 * SR] += mus[L:L + 3 * SR]  # the ring of the last bar continues over the start: a seamless loop
wet = np.zeros(L)
for dl, g in ((.031, .22), (.047, .18), (.071, .14), (.113, .10), (.173, .07)): wet += g * np.roll(filt(mus[:L], None, 3200), int(dl * SR))
save('waltz', mus[:L] + wet, 0.7, 'ogg')
