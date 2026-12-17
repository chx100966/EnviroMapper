"""Features of one reading from the readings before it (task 44). The same function serves
training (a whole series at once) and the analytics service (the last CONTEXT readings plus the new
one), so the model sees identical inputs in both.

Per reading, against the half hour before it (CONTEXT readings) and its last 10 minutes (SHORT):
- value, hour of day (sin/cos): what is normal depends on the time of day,
- jump: step from the previous reading in usual steps (median-based, like the baseline detector),
- dev_short / dev_long: distance from the recent mean in standard deviations,
- trend_dev: distance from the recent linear trend extended to now (drift vs. noise),
- slope_short / slope_long: the recent trends themselves (drift),
- std_short, step_std, std_long: how much the signal moves,
- flat_recent: share of zero steps among the last 10 (a stuck sensor),
- vol_ratio: recent step size against the usual one (a noise burst).
"""

from __future__ import annotations

import numpy as np
from numpy.lib.stride_tricks import sliding_window_view

CONTEXT = 120  # readings before the evaluated one (30 minutes at 15 s)
SHORT = 40  # the detector's window: last 10 minutes
RECENT = 10
FLOOR = 0.01  # readings are rounded to 0.01: smaller spreads mean nothing
NAMES = (
    "value",
    "hour_sin",
    "hour_cos",
    "jump",
    "dev_short",
    "trend_dev",
    "slope_short",
    "std_short",
    "step_std",
    "flat_recent",
    "vol_ratio",
    "dev_long",
    "slope_long",
    "std_long",
)


def _slope(windows: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Least-squares slope per row (per reading) and the fitted value one step past the row."""
    length = windows.shape[1]
    t = np.arange(length) - (length - 1) / 2
    mean = windows.mean(axis=1)
    slope = (windows - mean[:, None]) @ t / (t @ t)
    return slope, mean + slope * (length - (length - 1) / 2)


def series_features(values: np.ndarray, times: np.ndarray) -> np.ndarray:
    """(len(values), len(NAMES)) features; rows without CONTEXT readings before them are NaN."""
    values = np.asarray(values, dtype=np.float64)
    out = np.full((len(values), len(NAMES)), np.nan)
    if len(values) <= CONTEXT:
        return out
    x = values[CONTEXT:]
    long = sliding_window_view(values[:-1], CONTEXT)
    short = long[:, -SHORT:]
    steps = np.diff(short, axis=1)
    last_steps = np.concatenate([steps[:, -(RECENT - 1) :], (x - short[:, -1])[:, None]], axis=1)

    step_std = np.maximum(np.median(np.abs(steps), axis=1) / 0.6745, FLOOR)
    std_short = np.maximum(short.std(axis=1), FLOOR)
    std_long = np.maximum(long.std(axis=1), FLOOR)
    slope_short, trend_now = _slope(short)
    residual = short - (
        short.mean(axis=1)[:, None] + slope_short[:, None] * (np.arange(SHORT) - (SHORT - 1) / 2)
    )
    slope_long, _ = _slope(long)
    hours = (times[CONTEXT:] % 86400) / 3600

    out[CONTEXT:] = np.column_stack(
        [
            x,
            np.sin(2 * np.pi * hours / 24),
            np.cos(2 * np.pi * hours / 24),
            (x - short[:, -1]) / step_std,
            (x - short.mean(axis=1)) / std_short,
            (x - trend_now) / np.maximum(residual.std(axis=1), FLOOR),
            slope_short,
            std_short,
            step_std,
            (last_steps == 0).mean(axis=1),
            last_steps.std(axis=1) / step_std,
            (x - long.mean(axis=1)) / std_long,
            slope_long,
            std_long,
        ]
    )
    return out


def latest_features(values: np.ndarray, times: np.ndarray) -> np.ndarray:
    """Features of the last reading, given it and the CONTEXT readings before it."""
    return series_features(values[-CONTEXT - 1 :], times[-CONTEXT - 1 :])[-1]
