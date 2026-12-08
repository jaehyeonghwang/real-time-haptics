"""
Line-by-line NumPy transcription of the parts of HapticLens (MIT, John & Seifi 2026; based on code by
Isaac Berrios) that produce the motion field used for haptics:
  steerable_pyramid.SteerablePyramid.get_filters (complex, uncropped)
  pyramid_utils.get_polar_grid / build_level_batch
  acceleration_based.make_temporal_kernel / AccelBased.process_single_channel (phase_accels_sum only)
Kept in the same loop structure (batches of 2 filters, previous-level buffer) so that the GPU port's
re-arrangement of that loop can be checked against it. Used by hapticlens_reference.py --impl port.
"""
import math

import numpy as np
from math import factorial


# ---------------------------------------------------------------- pyramid_utils
def get_polar_grid(h, w):
    h2 = h // 2
    w2 = w // 2
    wx, wy = np.meshgrid(np.arange(-w2, w2 + (w % 2)) / w2, np.arange(-h2, h2 + (h % 2)) / h2)
    angle = np.arctan2(wy, wx)
    radius = np.sqrt(wx ** 2 + wy ** 2)
    radius[h2][w2] = radius[h2][w2 - 1]
    return angle, radius


def build_level_batch(image_dft, filt):
    return np.fft.ifft2(np.fft.ifftshift(image_dft * filt, axes=(1, 2)), axes=(1, 2))


# ---------------------------------------------------------------- steerable_pyramid
class SteerablePyramid:
    def __init__(self, depth, orientations, filters_per_octave=1, twidth=1.0, complex_pyr=True):
        self.depth = depth
        self.orientations = orientations
        self.twidth = twidth
        self.complex_pyr = complex_pyr
        self.num_filts = depth * filters_per_octave
        self.octave_bw = 1.0 / filters_per_octave
        self.pyr_scale_factor = 2 ** (1.0 / filters_per_octave)

    def _get_radial_mask(self, radius, r):
        log_rad = np.log2(radius) - np.log2(r)
        hi_mask = np.clip(log_rad, -self.twidth, 0)
        hi_mask = np.abs(np.cos(hi_mask * np.pi / (2 * self.twidth)))
        lo_mask = np.sqrt(1.0 - hi_mask ** 2)
        return lo_mask, hi_mask

    def _get_angle_mask(self, angle, b):
        order = self.orientations - 1
        const = np.power(2, (2 * order)) * np.power(factorial(order), 2) / (self.orientations * factorial(2 * order))
        angle = np.mod(np.pi + angle - np.pi * b / self.orientations, 2 * np.pi) - np.pi
        return 2 * np.sqrt(const) * np.power(np.cos(angle), order) * (np.abs(angle) < np.pi / 2)

    def get_filters(self, h, w):
        angle, radius = get_polar_grid(h, w)
        radial_vals = 2.0 ** np.arange(-self.depth, self.octave_bw, self.octave_bw)[::-1]
        lo_mask_prev, hi_mask = self._get_radial_mask(radius, r=radial_vals[0])
        filters = [hi_mask]
        motion_dirs = [[0, 0]]
        for rval in radial_vals[1:]:
            lo_mask, hi_mask = self._get_radial_mask(radius, rval)
            rad_mask = hi_mask * lo_mask_prev
            for b in range(self.orientations):
                filters.append(rad_mask * self._get_angle_mask(angle, b) / 2)
                motion_dirs.append([-np.sin(np.pi * b / self.orientations), np.cos(np.pi * b / self.orientations)])
            lo_mask_prev = lo_mask
        filters.append(lo_mask)
        motion_dirs.append([0, 0])
        return filters, motion_dirs


# ---------------------------------------------------------------- acceleration_based
def make_temporal_kernel(frame_rate, time_interval, sigma1_ratio=0.5, sigma2_ratio=2.0):
    frame_interval = int(math.ceil(frame_rate * time_interval))
    window_size = 2 * frame_interval
    signal_len = 2 * window_size
    sigma = frame_interval / 2
    x = np.linspace(-signal_len / 2, signal_len / 2, num=signal_len + 1)
    gauss1 = np.exp(-np.power(x, 2) / (2 * (sigma * sigma1_ratio) ** 2)); gauss1 /= gauss1.sum()
    gauss2 = np.exp(-np.power(x, 2) / (2 * (sigma * sigma2_ratio) ** 2)); gauss2 /= gauss2.sum()
    dog = gauss1 - gauss2
    return dog / np.abs(dog).sum()


def shift_correction(finer, coarser, lam, perc, num_levels, current_level):
    if coarser is not None:
        phi = np.arctan2(np.sin(finer - lam * coarser), np.cos(finer - lam * coarser))
        finer = np.where(np.abs(phi) > np.pi / 2.0, lam * coarser, finer)
    if perc > 0.0:
        limit = perc * np.pi * lam ** (num_levels - current_level)
        finer = np.where(np.abs(finer) > limit, lam * coarser if coarser is not None else 0, finer)
    return finer


def phase_unwrap(shifted, original, cutoff=np.pi):
    dp = original - shifted
    dps = ((dp + np.pi) % (2 * np.pi)) - np.pi
    dps = np.where((dps == -np.pi) & (dp > 0), np.pi, dps)
    dp_corr = dps - dp
    dp_corr = np.where(np.abs(dp) < cutoff, 0, dp_corr)
    return original + dp_corr


def accel_phase_field(frames, video_fs, orientations=8, filters_per_octave=2, twidth=0.75,
                      batch_size=2, phase_bound_perc=0.1, ref_idx=0):
    frames = np.asarray(frames, dtype=np.float32)
    num_frames, h, w = frames.shape
    depth = int(np.floor(np.log2(min(h, w))) - 2)
    csp = SteerablePyramid(depth, orientations, filters_per_octave, twidth, True)
    filters, dirs = csp.get_filters(h, w)
    filters_tensor = np.array(filters, dtype=np.float32)
    filter_dir_tensor = np.array(dirs, dtype=np.float32)
    video_dft = np.fft.fftshift(np.fft.fft2(frames, axes=(1, 2)), axes=(1, 2)).astype(np.complex64)
    num_filters = filters_tensor.shape[0]

    phase_accels = np.zeros((batch_size, num_frames, h, w), dtype=np.float32)
    phase_accels_sum = np.zeros((num_frames, h, w, 2), dtype=np.float32)
    nfl = csp.orientations
    prev_level_phases_diff = np.zeros((nfl, num_frames, h, w), dtype=np.float32)

    motion_freq = 4
    time_interval = 1 / 4 * 1 / motion_freq
    frame_interval = math.ceil(video_fs * time_interval)
    norder = 2 * frame_interval * 2
    dog_kernel = make_temporal_kernel(video_fs, time_interval).reshape(-1, 1, 1, 1)

    for filt_i_lo in range(1, num_filters - 1, batch_size):
        idx1, idx2 = filt_i_lo, filt_i_lo + batch_size
        level_idx1 = (filt_i_lo - 1) % nfl
        level_idx2 = level_idx1 + batch_size
        current_level = (filt_i_lo - 1) // nfl + 1
        filter_batch = filters_tensor[idx1:idx2]
        motion_dirs_batch = filter_dir_tensor[idx1:idx2]
        ref_pyr = build_level_batch(video_dft[ref_idx].reshape(1, h, w), filter_batch)
        buf = np.tile(np.angle(ref_pyr), (norder + 1, 1, 1, 1))
        for vid_idx in range(num_frames):
            curr_pyr = build_level_batch(video_dft[vid_idx].reshape(1, h, w), filter_batch)
            prev_orig = prev_level_phases_diff[level_idx1:level_idx2, vid_idx].copy()
            buf = np.roll(buf, shift=-1, axis=0)
            buf[-1] = np.angle(curr_pyr)
            d = buf[-1] - buf[-2]
            buf[-1] += np.where(d > 1.5 * np.pi, -2 * np.pi, 0) + np.where(d < -1.5 * np.pi, 2 * np.pi, 0)
            phase_conv = np.sum(buf * dog_kernel, axis=0)
            prev_level_phase = shift_correction(prev_orig, phase_conv, csp.pyr_scale_factor, phase_bound_perc,
                                                csp.num_filts, current_level)
            phase_accels[:, vid_idx] = phase_unwrap(prev_level_phase, prev_orig, cutoff=2)
            prev_level_phases_diff[level_idx1:level_idx2, vid_idx] = phase_conv
        phase_accels_sum += np.einsum("bfyx,bd->fyxd", phase_accels.real, motion_dirs_batch)
    return phase_accels_sum, csp
