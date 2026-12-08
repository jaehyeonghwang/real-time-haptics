# Validation

Checks that the Unity GPU port computes the same motion field as HapticLens.

| File | Purpose |
|---|---|
| `hapticlens_numpy_port.py` | Line-by-line NumPy transcription of the HapticLens filter construction and acceleration-phase loop (batches of 2 filters, previous-level buffer, shift correction, unwrap). |
| `hapticlens_reference.py` | Makes a synthetic clip, computes the reference field (`--impl port` or `--impl original`), writes `frames.f32`, `meta.json`, `reference_field.npy`. |
| `compare_parity.py` | Compares `unity_field*.f32` written by Unity with the reference. |

## Steps

```bash
# 1. reference (NumPy transcription)
python -I hapticlens_reference.py --impl port --out out

# 2. Unity GPU run (needs a GPU: do not pass -nographics). -refUnwrap 1 = HapticLens unwrap rule.
Unity -batchmode -projectPath <project> -executeMethod HapticLens.EditorTools.HapticLensBatch.Parity \
      -parityDir <abs path>/out -refUnwrap 1 -logFile parity.log
#    (also prints a GPU benchmark into the log)

# 3. compare
python -I compare_parity.py --out out --unity-file unity_field_refunwrap.f32
```

Result on the development PC: relative L2 error 5.2e-6, ROI-signal correlation 1.000 (PASS).

## Against the original HapticLens code

`--impl original` runs the original `acceleration_based.py` / `steerable_pyramid.py` on the CPU with NumPy standing
in for CuPy (and a tiny `cv2.getGaussianKernel` stand-in if OpenCV is missing). It executes code from a clone of the
HapticLens repository, so review that code first:

```bash
git clone https://github.com/HapticLens-Interactive/HapticLens
python -I hapticlens_reference.py --impl original --hapticlens-src HapticLens/src --out out_original
# then step 2 with -parityDir out_original, and step 3 with --out out_original
```
