# -*- coding: utf-8 -*-
"""Afford2Hap Exp. 1 (Study 1): per object-affordance vibration expectations.

Reads the anonymised Exp. 1 responses of the Afford2Hap repository (participant
codes P01..P80 only, no names) and writes, for each of the 434 object-affordance
pairs and each of the 66 affordances, what people expected of vibration:
whether it should vibrate, how strongly, and its texture.

Inputs (in the Afford2Hap repository, --repo):
  supplementary/exp1/exp1_raw_results.xlsx   sheet "Responses" (7200 rows, anonymised)
  figures/study1/clusters_450_slim.json      item -> object, sentence, canonical action
  figures/study1/study1_final_figures.py     fine_affordance()/display_name(): the paper's
                                             66-affordance labels, reused, not re-implemented

The 16 PUT items (canonical action CONTAIN) are dropped, as in the paper:
434 items x 16 responses = 6944.

Coding of the intensity: weak = 0.5, strong = 1.5, so that 1 is the reference (the ungated output). Raters who
said vibration is needed
but chose "any" (either is fine) or no intensity count as ON for vib_rate, but are left
out of every intensity figure (they expressed no intensity).
  amplitude_if_on    = mean intensity of the ON raters who chose weak or strong (0.5..1.5), used as the
                       multiplier of the screen curve by the affordance gate
  expected_amplitude = vib_rate x amplitude_if_on (0..1.5)

Outputs:
  <out-json>  (default Assets/HapticLens/Resources/Afford2Hap/vibration_expectations.json)
  Tools/afford2hap/vibration_expectations_items.csv       items, temperature variants merged
  Tools/afford2hap/vibration_expectations_items_raw.csv   the 434 pairs as rated
  Tools/afford2hap/vibration_expectations_affordances.csv

Virtual objects have no temperature, so "Hold a cold bottle" and "Hold a hot bottle" (and a
plain "... steel cup" with its cold and hot versions) are one item whose responses are
pooled: items with the same affordance, object and material are merged.

Run:  python Tools/afford2hap/extract_vibration_expectations.py --repo C:/git/affordance2hap
"""

import argparse
import collections
import json
import math
import os
import re
import sys

import pandas as pd

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))

INTENSITY = {"weak": 0.5, "strong": 1.5}   # "any" and missing: excluded from intensity


def is_true(v):
    if isinstance(v, str):
        return v.strip().lower() == "true"
    return bool(v) and not (isinstance(v, float) and math.isnan(v))


def clean(v):
    if v is None or (isinstance(v, float) and math.isnan(v)):
        return None
    return str(v).strip().lower()


def share(counter, key, keys):
    n = sum(counter[k] for k in keys)
    return None if n == 0 else round(counter[key] / n, 4)


def summarise(responses):
    """responses: list of dicts with on, intensity, density, sharp, hard, na."""
    n = len(responses)
    on = [r for r in responses if r["on"]]
    inten = collections.Counter(r["intensity"] for r in on)
    dens = collections.Counter(r["density"] for r in on)
    sharp = collections.Counter(r["sharp"] for r in on)
    hard = collections.Counter(r["hard"] for r in on)

    amps_on = [INTENSITY[r["intensity"]] for r in on if r["intensity"] in INTENSITY]
    rate = len(on) / n if n else 0.0
    amp_on = sum(amps_on) / len(amps_on) if amps_on else None
    p_strong = share(inten, "strong", ("weak", "strong"))
    return {
        "n": n,
        "vib_rate": round(rate, 4),
        "vib_on": rate >= 0.5,                      # paper: ON if at least 8 of 16
        "agreement": round(max(rate, 1 - rate), 4),
        "n_weak": inten["weak"],
        "n_strong": inten["strong"],
        "n_any": inten["any"],
        "p_strong": p_strong,                       # among ON, "any" excluded
        "intensity": None if p_strong is None else ("strong" if p_strong > 0.5 else "weak"),
        "n_intensity": len(amps_on),                # ON raters with weak or strong
        "amplitude_if_on": None if amp_on is None else round(amp_on, 4),
        "expected_amplitude": 0.0 if amp_on is None else round(rate * amp_on, 4),
        "p_dense": share(dens, "dense", ("dense", "sparse")),
        "p_sharp": share(sharp, "sharp", ("sharp", "blunt")),
        "p_rough": share(hard, "rough", ("rough", "soft")),
        "n_feel_na": sum(1 for r in on if r["na"]),
    }


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--repo", default="C:/git/affordance2hap", help="Afford2Hap repository root")
    ap.add_argument("--out-json", default=os.path.join(
        PROJECT, "Assets", "HapticLens", "Resources", "Afford2Hap", "vibration_expectations.json"))
    args = ap.parse_args()

    study1 = os.path.join(args.repo, "figures", "study1")
    sys.path.insert(0, study1)
    import study1_final_figures as s1  # noqa: E402  (paper's affordance labels)

    with open(os.path.join(study1, "clusters_450_slim.json"), encoding="utf-8") as fh:
        clusters = {int(r["cluster"]): r for r in json.load(fh)}
    items = {k: r for k, r in clusters.items() if r["canonical_action"] != "CONTAIN"}
    if len(items) != 434:
        raise SystemExit("expected 434 items, found %d" % len(items))

    df = pd.read_excel(os.path.join(args.repo, "supplementary", "exp1", "exp1_raw_results.xlsx"),
                       sheet_name="Responses")
    by_item = collections.defaultdict(list)
    for row in df.itertuples(index=False):
        rec = dict(zip(df.columns, row))
        item = int(rec["Item ID"])
        if item not in items:
            continue
        by_item[item].append({
            "on": is_true(rec["Vibration Needed"]),
            "intensity": clean(rec["Vib. Intensity"]),
            "density": clean(rec["Vib. Density"]),
            "sharp": clean(rec["Vib. Sharp/Blunt"]),
            "hard": clean(rec["Vib. Hard/Soft"]),
            "na": is_true(rec["Vib. Feel N/A"]),
        })
    total = sum(len(v) for v in by_item.values())
    if total != 434 * 16 or any(len(v) != 16 for v in by_item.values()):
        raise SystemExit("expected 434 items x 16 responses, found %d responses" % total)

    raw_rows, by_aff = [], collections.defaultdict(list)
    groups = collections.OrderedDict()
    for item_id in sorted(items):
        meta = items[item_id]
        affordance = s1.display_name(s1.fine_affordance(meta))
        row = {
            "item_id": item_id,
            "affordance": affordance,
            "canonical_action": meta["canonical_action"],
            "object_ko": meta["object"],
            "sentence_en": meta["representative_sentence_en"],
            "material": meta.get("material"),
            "thermal": meta.get("thermal"),
        }
        row.update(summarise(by_item[item_id]))
        raw_rows.append(row)
        by_aff[affordance].extend(by_item[item_id])
        groups.setdefault((affordance, meta["object"], meta.get("material")), []).append(row)

    # Virtual objects have no temperature: the hot / cold / plain variants of the same
    # object-affordance (same object and material) are one item, their responses pooled.
    item_rows = []
    for (affordance, obj, material), members in groups.items():
        plain = [m for m in members if not m["thermal"]]
        sentence = (plain[0] if plain else members[0])["sentence_en"]
        if not plain:
            sentence = re.sub(r"\b(cold|hot) ", "", sentence)
            sentence = re.sub(r"\ban ([^aeiou])", r"a \1", sentence)
        row = {
            "item_id": min(m["item_id"] for m in members),
            "item_ids": [m["item_id"] for m in members],
            "affordance": affordance,
            "canonical_action": members[0]["canonical_action"],
            "object_ko": obj,
            "sentence_en": sentence,
            "material": material,
            "merged_thermal": [m["thermal"] for m in members if m["thermal"]],
        }
        pooled = [r for m in members for r in by_item[m["item_id"]]]
        row.update(summarise(pooled))
        item_rows.append(row)

    aff_rows = []
    for affordance in sorted(by_aff):
        row = {"affordance": affordance,
               "n_items": sum(1 for r in item_rows if r["affordance"] == affordance)}
        row.update(summarise(by_aff[affordance]))
        aff_rows.append(row)
    if len(aff_rows) != 66:
        raise SystemExit("expected 66 affordances, found %d" % len(aff_rows))

    overall = sum(r["vib_rate"] * r["n"] for r in item_rows) / total
    meta = {
        "source": "Afford2Hap Exp. 1 (anonymised responses), 434 object-affordance pairs x 16 raters",
        "items": "hot / cold / plain variants of the same object and affordance merged "
                 "(virtual objects have no temperature); items_raw = the 434 pairs as rated",
        "intensity_coding": {**INTENSITY, "any": "excluded", "missing": "excluded",
                             "expected_amplitude": "vib_rate x amplitude_if_on"},
        "vib_on_rule": "vib_rate >= 0.5 (at least 8 of 16 raters)",
        "overall_vib_rate": round(overall, 4),
        "n_responses": total,
    }

    os.makedirs(os.path.dirname(args.out_json), exist_ok=True)
    with open(args.out_json, "w", encoding="utf-8") as fh:
        json.dump({"meta": meta, "items": item_rows, "affordances": aff_rows,
                   "items_raw": raw_rows}, fh, ensure_ascii=False, indent=1)
    pd.DataFrame(item_rows).to_csv(os.path.join(HERE, "vibration_expectations_items.csv"),
                                   index=False, encoding="utf-8-sig")
    pd.DataFrame(raw_rows).to_csv(os.path.join(HERE, "vibration_expectations_items_raw.csv"),
                                  index=False, encoding="utf-8-sig")
    pd.DataFrame(aff_rows).to_csv(os.path.join(HERE, "vibration_expectations_affordances.csv"),
                                  index=False, encoding="utf-8-sig")
    stale = os.path.join(HERE, "vibration_expectations_affordances_no_thermal.csv")
    if os.path.exists(stale):
        os.remove(stale)

    # Compact table read by Unity (AffordanceTable.cs): one row per affordance, no nulls
    # (JsonUtility cannot read them): -1 = not available.
    def num(v):
        return -1.0 if v is None else v
    gate_rows = [{"name": r["affordance"], "nItems": r["n_items"], "n": r["n"],
                  "vibRate": r["vib_rate"], "vibOn": r["vib_on"],
                  "amplitudeIfOn": num(r["amplitude_if_on"]), "pStrong": num(r["p_strong"])}
                 for r in aff_rows]
    gate_json = os.path.join(os.path.dirname(args.out_json), "affordance_gate.json")
    with open(gate_json, "w", encoding="utf-8") as fh:
        json.dump({"source": meta["source"], "vibOnRule": meta["vib_on_rule"],
                   "amplitudeIfOn": "mean intensity (weak 0.5, strong 1.5; 1 = no gate) of the raters who wanted "
                                    "vibration and chose an intensity",
                   "affordances": gate_rows}, fh, ensure_ascii=False, indent=1)
    print("wrote", gate_json)

    print("responses %d, overall vibration rate %.1f%%" % (total, overall * 100))
    print("items %d merged from %d (ON %d), affordances %d" % (
        len(item_rows), len(raw_rows), sum(r["vib_on"] for r in item_rows), len(aff_rows)))
    print("wrote", args.out_json)


if __name__ == "__main__":
    main()
