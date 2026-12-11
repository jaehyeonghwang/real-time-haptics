"""Generate 1 s HapticGen vibration clips for every (demo object, affordance) the HapticLens demo can label,
and write them as amplitude envelopes Unity plays on the controllers (HapticHybridSynth, source = HapticGen).

This is the Afford2Hap vibration baseline: the affordance gate decides WHETHER it vibrates, and the clip that
plays is what HapticGen made from a text prompt -- nothing in it comes from the screen.

Run with the HapticGen venv of the generative-haptics repo (Python 3.10, CUDA torch, audiocraft fork):

    C:/git/generative-haptics/.venv/Scripts/python.exe Tools/hapticgen/generate_demo_clips.py \
        --hapticgen C:/git/generative-haptics

Prompt: Afford2Hap's "natural" style (pipeline/vibration_prompt_generator):
    "<action sentence>: <strength>, <frequency> <material> vibration, <sharpness> attack."
The action sentence uses Afford2Hap's instrument framing ("Hit something with a hammer", not "Hit a hammer").
Strength / sharpness / roughness come from the Afford2Hap study 1 ratings of the affordance
(Assets/HapticLens/Resources/Afford2Hap/vibration_expectations.json), material from the object.

Selection: HapticGen's own "single" rule (audiogen-beam-serve.py): draw 5 at once, keep the first whose peak is
>= 0.05 and 99.5th-percentile amplitude >= 0.02, else the one with the largest 99.5th percentile. The torch seed
is fixed so a re-run gives the same clips.
"""
from __future__ import annotations

import argparse
import json
import re
import pathlib
import sys
import time

import numpy as np

ROOT = pathlib.Path(__file__).resolve().parents[2]
EXPECT = ROOT / "Assets/HapticLens/Resources/Afford2Hap/vibration_expectations.json"
OUT_JSON = ROOT / "Assets/HapticLens/Resources/HapticGen/hapticgen_clips.json"
OUT_WAV = ROOT / "Tools/hapticgen/clips"

MODEL_ID = "51eabea7_d684b3a7"  # the fine-tuned HapticGen model (HAPTIC_MODEL_IDS in audiogen-beam-serve.py)
DURATION = 1.0                  # Afford2Hap uses 2.0 s; 1 s here so a clip follows the action closely enough
N_AT_ONCE = 5
MIN_PEAK, MIN_995 = 0.05, 0.02
ENV_RATE = 100.0                # envelope samples per second (10 ms bins, HapticGen's own WANTED_BIN_SIZE_SEC)

MATERIAL_WORDS = {  # Afford2Hap _MATERIAL_WORDS
    "metallic": "metallic", "wooden": "woody", "plastic": "plastic-like", "glass": "glassy",
    "ceramic": "ceramic", "rubber": "rubbery, damped", "fabric": "soft, muffled", "paper": "papery, dry",
    "organic": "dull, fleshy", "generic": "mechanical",
}

# Demo objects (HapticLensDemoBuilder): display name, English noun phrase, material, action affordance and
# the sentence of that action. Every object can also be labelled Hit (contact); Hold never vibrates.
OBJECTS = [
    ("Power Drill", "power drill", "generic", "Turn on", "Turn on a power drill"),
    ("Electric Toothbrush", "electric toothbrush", "plastic", "Turn on", "Turn on an electric toothbrush"),
    ("Hand Mixer", "hand mixer", "metallic", "Turn on", "Turn on a hand mixer"),
    ("Spray Can", "spray can", "metallic", "Press", "Press the nozzle of a spray can"),
    ("Handheld Fan", "handheld fan", "plastic", "Turn on", "Turn on a handheld fan"),
    ("Crank Grinder", "crank grinder", "wooden", "Rotate", "Rotate the crank of a grinder"),
    ("Hammer", "hammer", "metallic", "Hit", "Hit something with a hammer"),
    ("Clear Rattle", "rattle", "plastic", "Shake", "Shake a rattle"),
    ("Water Bottle", "water bottle", "plastic", "Shake", "Shake a water bottle"),
    ("Smartphone", "smartphone", "glass", "Press", "Press the screen of a smartphone"),
    ("Squishy Heart", "squishy heart", "rubber", "Press", "Press a squishy heart"),
    ("Wooden Block", "wooden block", "wooden", None, None),
    ("Pistol", "pistol", "metallic", "Fire", "Fire a pistol"),
    ("Sanding Block", "sanding block", "paper", "File / abrade", "Sand a wooden surface with a sanding block"),
    ("Kitchen Sponge", "kitchen sponge", "fabric", "Wipe", "Wipe the table with a kitchen sponge"),
]

# Further affordances of an object, recognised from pose / motion (AffordanceSensor). Only those whose gate is open
# need a clip: in the HapticGen condition a shut affordance (Hold, Aim, Drink) plays nothing.
EXTRA = [
    ("Water Bottle", "water bottle", "plastic", "Pour", "Pour water from a water bottle"),
]


def descriptors(aff: dict, material: str) -> dict:
    # Afford2Hap _words(): strength > 0.6 strong, > 0.3 moderate; sharp / rough above 0.5.
    # Strength = expected intensity if on (weak 0.5 ... strong 1.5) rescaled to 0 ... 1.
    strength = (aff["amplitude_if_on"] - 0.5) / 1.0
    return {
        "strong": "strong" if strength > 0.6 else ("moderate" if strength > 0.3 else "light"),
        "sharp": "sharp, crisp" if aff["p_sharp"] > 0.5 else "dull, soft",
        "rough": "rough, textured" if aff["p_rough"] > 0.5 else "smooth",
        # The ratings have no frequency question; a dense (continuous) expectation stands in for high frequency.
        "freq": "high-frequency" if aff["p_dense"] > 0.5 else "low-frequency",
        "mat": MATERIAL_WORDS.get(material, "mechanical"),
    }


def prompt_for(sentence: str, w: dict) -> str:
    # Afford2Hap "natural" style, word for word (plus the roughness word, which "natural" drops but the
    # ratings measure).
    return f"{sentence}: {w['strong']}, {w['rough']}, {w['freq']} {w['mat']} vibration, {w['sharp']} attack."


def requests(affs: dict) -> list[dict]:
    out = []
    for name, noun, material, action, sentence in OBJECTS:
        pairs = []
        if action:
            pairs.append((action, sentence))
        if action != "Hit":
            pairs.append(("Hit", f"Hit something with {'an' if noun[0] in 'aeiou' else 'a'} {noun}"))
        for a, s in pairs:
            w = descriptors(affs[a], material)
            out.append({"object": name, "affordance": a, "prompt": prompt_for(s, w), "slug": slug(name, a)})
    for name, noun, material, a, s in EXTRA:
        w = descriptors(affs[a], material)
        out.append({"object": name, "affordance": a, "prompt": prompt_for(s, w), "slug": slug(name, a)})
    return out


def slug(name: str, affordance: str) -> str:
    return re.sub(r"[^a-z0-9]+", "_", f"{name}_{affordance}".lower()).strip("_")


def envelope(x: np.ndarray, sr: int) -> tuple[list[float], float, float]:
    hop = int(round(sr / ENV_RATE))
    n = len(x) // hop
    bins = x[: n * hop].reshape(n, hop)
    env = np.sqrt(2.0) * np.sqrt(np.mean(bins ** 2, axis=1))  # RMS -> sine-equivalent amplitude
    peak = float(env.max()) if n else 0.0
    norm = env / peak if peak > 1e-6 else env
    # dominant frequency (the controller can take one carrier frequency)
    spec = np.abs(np.fft.rfft(x * np.hanning(len(x))))
    f = np.fft.rfftfreq(len(x), 1.0 / sr)
    band = (f >= 40) & (f <= 500)
    dom = float(f[band][np.argmax(spec[band])]) if band.any() else 0.0
    return [round(float(v), 4) for v in norm], peak, dom


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--hapticgen", default="C:/git/generative-haptics", help="generative-haptics repo")
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--only", help="comma-separated slugs to (re)generate")
    args = ap.parse_args()

    repo = pathlib.Path(args.hapticgen).resolve()
    sys.path.insert(0, str(repo))
    import torch  # noqa: E402
    import soundfile as sf  # noqa: E402
    from audiocraft.models import AudioGen  # noqa: E402

    data = json.loads(EXPECT.read_text(encoding="utf-8"))
    affs = {a["affordance"]: a for a in data["affordances"]}
    reqs = requests(affs)
    if args.only:
        keep = set(args.only.split(","))
        reqs = [r for r in reqs if r["slug"] in keep]

    t0 = time.time()
    model = AudioGen.get_pretrained(str(repo / "tag_out_weights" / MODEL_ID / "model"))
    model.set_generation_params(duration=DURATION, use_sampling=True, top_p=0.0, top_k=250,
                                temperature=1.0, cfg_coef=3.0)
    sr = model.sample_rate
    print(f"model loaded in {time.time() - t0:.1f}s, sample rate {sr}, device {model.device}")

    old = {}
    if OUT_JSON.exists():
        old = {c["slug"]: c for c in json.loads(OUT_JSON.read_text(encoding="utf-8"))["clips"]}
    OUT_WAV.mkdir(parents=True, exist_ok=True)
    for i, r in enumerate(reqs):
        torch.manual_seed(args.seed + i)
        t = time.time()
        wavs = [w.detach().cpu().squeeze().numpy().astype(np.float64) for w in model.generate([r["prompt"]] * N_AT_ONCE)]
        peaks = [float(np.max(np.abs(w))) for w in wavs]
        q995 = [float(np.quantile(np.abs(w), 0.995)) for w in wavs]
        ok = [k for k in range(len(wavs)) if peaks[k] >= MIN_PEAK and q995[k] >= MIN_995]
        pick = ok[0] if ok else int(np.argmax(q995))
        x = wavs[pick]
        sf.write(OUT_WAV / f"{r['slug']}.wav", x.astype(np.float32), sr, subtype="PCM_16")
        env, peak, dom = envelope(x, sr)
        old[r["slug"]] = {**r, "seed": args.seed + i, "pick": pick, "passed": len(ok), "peak": round(peak, 4),
                          "frequencyHz": round(dom, 1), "envelope": env}
        active = sum(v > 0.1 for v in env) / ENV_RATE
        print(f"[{i + 1}/{len(reqs)}] {r['slug']}: {time.time() - t:.1f}s, pick {pick} ({len(ok)}/5 passed), "
              f"peak {peak:.3f}, {dom:.0f} Hz, {active:.2f}s above 10%  | {r['prompt']}")

    order = {f"{n}_{a}": k for k, (n, a) in enumerate((r["object"], r["affordance"]) for r in requests(affs))}
    clips = sorted(old.values(), key=lambda c: order.get(f"{c['object']}_{c['affordance']}", 999))
    OUT_JSON.parent.mkdir(parents=True, exist_ok=True)
    OUT_JSON.write_text(json.dumps({
        "meta": {"model": f"HapticGen {MODEL_ID}", "durationSec": DURATION, "envelopeRate": ENV_RATE,
                 "selection": "first of 5 with peak >= 0.05 and q99.5 >= 0.02 (HapticGen 'single')",
                 "envelope": "10 ms RMS x sqrt(2), normalised to the clip's peak",
                 "seed": "per clip: torch.manual_seed(seed) before its 5 draws",
                 "promptStyle": "Afford2Hap natural"},
        "clips": clips}, indent=1), encoding="utf-8")
    print(f"wrote {OUT_JSON} ({len(clips)} clips)")


if __name__ == "__main__":
    main()
