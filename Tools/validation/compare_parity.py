"""
Compares the Unity GPU motion field (unity_field.f32, written by the Unity batch test) with the
reference field from hapticlens_reference.py.

Usage: python -I compare_parity.py --out out [--unity-file unity_field.f32]
"""
import argparse
import json
from pathlib import Path

import numpy as np


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="out")
    ap.add_argument("--unity-file", default="unity_field.f32")
    ap.add_argument("--skip", type=int, default=1, help="frames to skip at the start (reference frame)")
    args = ap.parse_args()

    out = Path(args.out)
    meta = json.loads((out / "meta.json").read_text())
    n, f = meta["size"], meta["frames"]
    ref = np.load(out / "reference_field.npy").astype(np.float64)
    uni = np.fromfile(out / args.unity_file, dtype="<f4").reshape(f, n, n, 2).astype(np.float64)

    s = slice(args.skip, None)
    diff = uni[s] - ref[s]
    rel = np.linalg.norm(diff) / max(np.linalg.norm(ref[s]), 1e-12)
    mag_r = np.linalg.norm(ref[s], axis=-1)
    mag_u = np.linalg.norm(uni[s], axis=-1)
    corr = np.corrcoef(mag_r.ravel(), mag_u.ravel())[0, 1]
    per_frame = np.linalg.norm(diff.reshape(diff.shape[0], -1), axis=1) / np.maximum(
        np.linalg.norm(ref[s].reshape(diff.shape[0], -1), axis=1), 1e-12)
    roi = meta["roi"]
    sl = (slice(None), slice(roi["y"], roi["y"] + roi["h"]), slice(roi["x"], roi["x"] + roi["w"]))
    roi_r = mag_r[sl].mean(axis=(1, 2))
    roi_u = mag_u[sl].mean(axis=(1, 2))
    roi_corr = np.corrcoef(roi_r, roi_u)[0, 1]

    print(f"field relative L2 error : {rel:.3e}")
    print(f"magnitude correlation   : {corr:.6f}")
    print(f"ROI mean |f| correlation: {roi_corr:.6f}")
    print(f"per-frame rel. error    : median {np.median(per_frame):.3e}  max {per_frame.max():.3e}")
    print(f"|f| reference max {mag_r.max():.4f} mean {mag_r.mean():.4f} | unity max {mag_u.max():.4f} mean {mag_u.mean():.4f}")
    ok = rel < 1e-2 and roi_corr > 0.999
    print("PARITY", "PASS" if ok else "CHECK")


if __name__ == "__main__":
    main()
