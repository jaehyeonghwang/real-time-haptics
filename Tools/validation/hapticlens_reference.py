"""
Parity reference for the Unity port.

1. Builds a synthetic clip (a textured disc that wobbles with sub-pixel motion over a static textured background).
2. Computes the reference motion field, either with
     --impl port      hapticlens_numpy_port.py, a line-by-line NumPy transcription of the HapticLens loop (default)
     --impl original  the ORIGINAL HapticLens code (src/acceleration_based.py, src/steerable_pyramid.py) on the
                      CPU, with NumPy standing in for CuPy. Needs a clone of the HapticLens repository.
3. Writes the frames for Unity (frames.f32 + meta.json) and the reference motion field (reference_field.npy),
   plus gui.py-style signal_at_coords and create_hap_signal output for information.

Usage:
    python -I hapticlens_reference.py --out out
    # or, against the original code:
    git clone https://github.com/HapticLens-Interactive/HapticLens  (MIT licence)
    python -I hapticlens_reference.py --impl original --hapticlens-src <HapticLens>/src --out out
Then run the Unity batch test (see Tools/validation/README.md) and compare_parity.py.
"""
import argparse
import json
import sys
import types
from pathlib import Path

import numpy as np
from scipy.ndimage import gaussian_filter, shift as nd_shift


def install_shims():
    """CuPy -> NumPy, and a minimal cv2 if OpenCV is not installed (only getGaussianKernel is needed)."""
    sys.modules["cupy"] = np
    try:
        import cv2  # noqa: F401
    except ImportError:
        cv2 = types.ModuleType("cv2")

        def getGaussianKernel(ksize, sigma):
            if sigma <= 0:
                sigma = 0.3 * ((ksize - 1) * 0.5 - 1) + 0.8
            x = np.arange(ksize) - (ksize - 1) / 2.0
            g = np.exp(-(x ** 2) / (2 * sigma ** 2))
            return (g / g.sum()).reshape(-1, 1)

        cv2.getGaussianKernel = getGaussianKernel
        sys.modules["cv2"] = cv2


def noise_texture(n, seed, sigma):
    r = np.random.default_rng(seed).random((n, n))
    r = gaussian_filter(r, sigma, mode="wrap")
    r = (r - r.min()) / (r.max() - r.min())
    return r


def make_clip(n, frames, fs):
    bg = 0.25 + 0.5 * noise_texture(n, 1, 1.5)
    obj = 0.1 + 0.8 * noise_texture(n, 2, 1.0)
    yy, xx = np.mgrid[0:n, 0:n].astype(np.float64)
    clip = []
    centre = (n * 0.55, n * 0.45)
    radius = n * 0.2
    for t in range(frames):
        time = t / fs
        # wobble with changing acceleration, and a burst in the second half
        burst = 1.0 if time > frames / fs * 0.5 else 0.3
        dx = burst * 1.5 * np.sin(2 * np.pi * 3.0 * time)
        dy = burst * 1.0 * np.sin(2 * np.pi * 5.0 * time + 0.5)
        cx, cy = centre[0] + dx, centre[1] + dy
        d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2)
        mask = np.clip((radius - d) / 2.0 + 0.5, 0.0, 1.0)
        tex = nd_shift(obj, (dy, dx), order=3, mode="wrap")
        clip.append((bg * (1 - mask) + tex * mask).astype(np.float32))
    roi_r = int(round(radius * 0.8))
    roi = dict(x=int(round(centre[0])) - roi_r, y=int(round(centre[1])) - roi_r, w=2 * roi_r, h=2 * roi_r)
    return np.stack(clip), roi


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--impl", choices=["port", "original"], default="port")
    ap.add_argument("--hapticlens-src", help="path to HapticLens/src (for --impl original)")
    ap.add_argument("--out", default="out")
    ap.add_argument("--size", type=int, default=64)
    ap.add_argument("--frames", type=int, default=72)
    ap.add_argument("--fs", type=float, default=60.0)
    args = ap.parse_args()

    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    n = args.size
    frames, roi = make_clip(n, args.frames, args.fs)

    if args.impl == "original":
        if not args.hapticlens_src:
            ap.error("--impl original needs --hapticlens-src")
        install_shims()
        sys.path.insert(0, str(Path(args.hapticlens_src).resolve()))
        from steerable_pyramid import SteerablePyramid  # noqa: E402
        from acceleration_based import AccelBased  # noqa: E402

        # motion_mag_api.create_tensors(pyramid_type="half_octave")
        max_depth = int(np.floor(np.log2(n)) - 2)
        csp = SteerablePyramid(depth=max_depth, orientations=8, filters_per_octave=2, twidth=0.75, complex_pyr=True)
        filters, _, motion_dirs = csp.get_filters(n, n, cropped=False)
        filters_tensor = np.array(filters, dtype=np.float32)
        filter_dir_tensor = np.array(motion_dirs, dtype=np.float32)
        frames_tensor = np.array(frames, dtype=np.float32)
        video_dft = np.fft.fftshift(np.fft.fft2(frames_tensor, axes=(1, 2)), axes=(1, 2)).astype(np.complex64)
        accel = AccelBased(0.0, args.fs, None, 8.0, False, 0, 2, 1e-6)  # gui.py defaults (sigma 0, phase_mag 8)
        _, field = accel.process_single_channel(frames_tensor, filters_tensor, video_dft, filter_dir_tensor, csp)
    else:
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        from hapticlens_numpy_port import accel_phase_field  # noqa: E402
        field, csp = accel_phase_field(frames, args.fs)
    field = np.asarray(field, dtype=np.float32)

    # gui.py extraction (default: subtract_global_avg, box mean)
    mag = np.sqrt(field[..., 0] ** 2 + field[..., 1] ** 2)
    mag_norm = (mag - mag.min()) / (mag.max() - mag.min())
    mag_sub = np.clip(mag_norm - mag_norm.mean(axis=(1, 2))[:, None, None], 0, None)
    y0, x0 = roi["y"], roi["x"]
    signal = mag_sub[:, y0:y0 + roi["h"], x0:x0 + roi["w"]].mean(axis=(1, 2))

    frames.astype("<f4").tofile(out / "frames.f32")
    np.save(out / "reference_field.npy", field)
    np.save(out / "reference_signal.npy", signal.astype(np.float32))
    meta = dict(impl=args.impl, size=n, frames=args.frames, fs=args.fs, roi=roi, levels=int(csp.num_filts), orientations=8,
                field_max=float(mag.max()), field_mean=float(mag.mean()))
    (out / "meta.json").write_text(json.dumps(meta, indent=2))
    print(json.dumps(meta, indent=2))
    print("signal_at_coords (first 12):", np.round(signal[:12], 4).tolist())


if __name__ == "__main__":
    main()
