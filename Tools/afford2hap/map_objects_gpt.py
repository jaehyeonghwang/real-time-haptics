# -*- coding: utf-8 -*-
"""Map objects not in Afford2Hap Exp. 1 onto its object-affordance items with GPT.

For each (object, action) of the input file, GPT sees the Exp. 1 items of the action's
affordances (id + sentence) and picks the up to three most similar items with weights.
The items are the temperature-merged ones (virtual objects have no temperature):
"Hold a cold bottle" and "Hold a hot bottle" are offered as one "Hold a bottle".
GPT only chooses among the given ids (enforced by a JSON schema); the vibration
figures come from the human responses of the chosen items
(vibration_expectations.json, built by extract_vibration_expectations.py):

  vib_rate        = sum w_i * vib_rate_i
  amplitude_if_on = sum (w_i * vib_rate_i * amp_i) / sum (w_i * vib_rate_i)
                    (items weighted by how many of their raters wanted vibration)
  expected        = vib_rate * amplitude_if_on
  vib_on          = vib_rate >= 0.5

The API key is read from OPENAI_API_KEY or from the project's .env (git-ignored).
Results are cached in the output file; --force re-asks GPT.

Run:  python Tools/afford2hap/map_objects_gpt.py
"""

import argparse
import datetime
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.normpath(os.path.join(HERE, "..", ".."))
RES = os.path.join(PROJECT, "Assets", "HapticLens", "Resources", "Afford2Hap")

SYSTEM = (
    "You match a virtual handheld object and an action performed with it to the most similar "
    "object-action statements of a survey dataset, so that the haptic expectations people gave for "
    "those statements can be reused. Judge similarity by what the action physically does with this "
    "kind of object (mechanism, motor, contact, material, size), not by wording. The virtual "
    "objects have no temperature: they are neither hot nor cold, so ignore temperature. Choose 1 to 3 "
    "candidate ids, most similar first, with weights that sum to 1. Give a single candidate "
    "weight 1 when it describes essentially the same object and action.")


def load_env_key():
    if os.environ.get("OPENAI_API_KEY"):
        return os.environ["OPENAI_API_KEY"]
    path = os.path.join(PROJECT, ".env")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as fh:
            for line in fh:
                if line.startswith("OPENAI_API_KEY="):
                    return line.split("=", 1)[1].strip().strip('"').strip("'")
    raise SystemExit("OPENAI_API_KEY not set and no .env in %s" % PROJECT)


def ask(client, model, obj, action, candidates):
    ids = [c["item_id"] for c in candidates]
    listing = "\n".join("%d: %s" % (c["item_id"], c["sentence_en"]) for c in candidates)
    user = ("Object: %s\nDescription: %s\nAction: %s\n\nCandidates (id: statement):\n%s"
            % (obj["name"], obj["description"], action["action"], listing))
    schema = {
        "type": "object", "additionalProperties": False, "required": ["matches"],
        "properties": {"matches": {"type": "array", "items": {
            "type": "object", "additionalProperties": False,
            "required": ["item_id", "weight", "reason"],
            "properties": {"item_id": {"type": "integer", "enum": ids},
                           "weight": {"type": "number"},
                           "reason": {"type": "string"}}}}},
    }
    resp = client.chat.completions.create(
        model=model, temperature=0, seed=0,
        messages=[{"role": "system", "content": SYSTEM}, {"role": "user", "content": user}],
        response_format={"type": "json_schema",
                         "json_schema": {"name": "matches", "strict": True, "schema": schema}})
    matches = json.loads(resp.choices[0].message.content)["matches"]
    seen, out = set(), []
    for m in matches:
        if m["item_id"] in ids and m["item_id"] not in seen and m["weight"] > 0:
            seen.add(m["item_id"])
            out.append(m)
    out = out[:3]
    if not out:
        raise RuntimeError("GPT returned no valid candidate for %s / %s" % (obj["name"], action["action"]))
    total = sum(m["weight"] for m in out)
    for m in out:
        m["weight"] = round(m["weight"] / total, 4)
    return out, resp.model


def combine(matches, items):
    w = [(m["weight"], items[m["item_id"]]) for m in matches]
    rate = sum(wi * it["vib_rate"] for wi, it in w)
    on_w = [(wi * it["vib_rate"], it) for wi, it in w if it["amplitude_if_on"] is not None]
    den = sum(x for x, _ in on_w)
    amp = sum(x * it["amplitude_if_on"] for x, it in on_w) / den if den > 0 else None
    ps = [(x, it["p_strong"]) for x, it in on_w if it["p_strong"] is not None]
    pden = sum(x for x, _ in ps)
    return {
        "vib_rate": round(rate, 4),
        "vib_on": rate >= 0.5,
        "p_strong": round(sum(x * p for x, p in ps) / pden, 4) if pden > 0 else None,
        "amplitude_if_on": None if amp is None else round(amp, 4),
        "expected_amplitude": 0.0 if amp is None else round(rate * amp, 4),
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--objects", default=os.path.join(HERE, "demo_objects.json"))
    ap.add_argument("--expectations", default=os.path.join(RES, "vibration_expectations.json"))
    ap.add_argument("--out", default=os.path.join(HERE, "object_mapping.json"))
    ap.add_argument("--model", default="gpt-4o-2024-11-20")
    ap.add_argument("--force", action="store_true", help="ask GPT again for cached pairs")
    args = ap.parse_args()

    with open(args.expectations, encoding="utf-8") as fh:
        exp = json.load(fh)
    items = {it["item_id"]: it for it in exp["items"]}
    by_aff = {}
    for it in exp["items"]:
        by_aff.setdefault(it["affordance"], []).append(it)
    with open(args.objects, encoding="utf-8") as fh:
        objects = json.load(fh)["objects"]

    cache = {}
    if os.path.exists(args.out) and not args.force:
        with open(args.out, encoding="utf-8") as fh:
            for row in json.load(fh)["pairs"]:
                cache[(row["object"], row["action"], tuple(row["affordances"]), row["model"])] = row

    from openai import OpenAI
    client = None
    rows = []
    for obj in objects:
        for action in obj["actions"]:
            affs = action["affordances"]
            missing = [a for a in affs if a not in by_aff]
            if missing:
                raise SystemExit("unknown affordance(s) %s for %s" % (missing, obj["name"]))
            key = (obj["name"], action["action"], tuple(affs), args.model)
            if key in cache:
                row = cache[key]
            else:
                if client is None:
                    client = OpenAI(api_key=load_env_key())
                candidates = [c for a in affs for c in by_aff[a]]
                matches, served = ask(client, args.model, obj, action, candidates)
                row = {"object": obj["name"], "action": action["action"], "affordances": affs,
                       "model": args.model, "served_model": served,
                       "date": datetime.date.today().isoformat(), "matches": matches}
                print("asked %s / %s" % (obj["name"], action["action"]))
            for m in row["matches"]:
                m["sentence_en"] = items[m["item_id"]]["sentence_en"]
            row.update(combine(row["matches"], items))
            rows.append(row)

    os.makedirs(os.path.dirname(args.out), exist_ok=True)
    with open(args.out, "w", encoding="utf-8") as fh:
        json.dump({"meta": {"source": "GPT mapping onto Afford2Hap Exp. 1 items; vibration figures "
                                      "are the human responses of the chosen items",
                            "system_prompt": SYSTEM},
                   "pairs": rows}, fh, ensure_ascii=False, indent=1)

    lines = ["| 물체 | 행동 | GPT가 고른 항목 (가중치) | 진동 기대 | 게이트 | 기대 세기 | strong 비율 |",
             "| --- | --- | --- | --- | --- | --- | --- |"]
    for r in rows:
        picks = "<br>".join("%s (%.2f)" % (m["sentence_en"].rstrip("."), m["weight"]) for m in r["matches"])
        amp = "—" if r["amplitude_if_on"] is None else "%.2f" % r["amplitude_if_on"]
        ps = "—" if r["p_strong"] is None else "%.0f%%" % (100 * r["p_strong"])
        lines.append("| %s | %s | %s | %.0f%% | %s | %s | %s |" % (
            r["object"], r["action"], picks, 100 * r["vib_rate"], "열림" if r["vib_on"] else "닫힘", amp, ps))
    table = os.path.splitext(args.out)[0] + "_table.md"
    with open(table, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    print("wrote", args.out)
    print("wrote", table)


if __name__ == "__main__":
    main()
