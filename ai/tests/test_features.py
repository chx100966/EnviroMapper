import numpy as np

from ml import features

N = 400
TIMES = np.arange(N, dtype=float) * 15


def column(rows: np.ndarray, name: str) -> np.ndarray:
    return rows[..., features.NAMES.index(name)]


def calm_signal(seed: int = 0) -> np.ndarray:
    return np.round(20 + np.cumsum(np.random.default_rng(seed).normal(0, 0.05, N)), 2)


def test_rows_without_enough_history_are_nan():
    rows = features.series_features(calm_signal(), TIMES)
    assert np.isnan(rows[: features.CONTEXT]).all()
    assert not np.isnan(rows[features.CONTEXT :]).any()


def test_online_features_equal_the_offline_ones():
    values = calm_signal()
    rows = features.series_features(values, TIMES)
    for i in (features.CONTEXT, 250, N - 1):
        assert np.allclose(features.latest_features(values[: i + 1], TIMES[: i + 1]), rows[i])


def test_a_spike_jumps_and_a_stuck_sensor_is_flat():
    values = calm_signal()
    values[300] += 5
    values[350:] = values[350]
    rows = features.series_features(values, TIMES)
    assert column(rows[300], "jump") > 20
    assert abs(column(rows[299], "jump")) < 5
    assert column(rows[365], "flat_recent") == 1
    assert column(rows[340], "flat_recent") < 0.5
