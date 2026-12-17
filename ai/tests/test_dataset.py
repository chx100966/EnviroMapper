import numpy as np
import pytest

from ml import dataset
from simulators.sensors import SENSORS


@pytest.fixture(scope="module")
def industry():
    return dataset.generate("industry", days=3)


def test_same_seed_same_data(industry):
    again = dataset.generate("industry", days=3)
    for sensor in industry.values:
        assert np.array_equal(industry.values[sensor], again.values[sensor])


def test_every_kind_is_labelled_and_values_stay_in_range(industry):
    for sensor, model in SENSORS["industry"].items():
        kinds = industry.kinds[sensor]
        assert set(np.unique(kinds)) <= set(range(len(dataset.KINDS)))
        assert 0 < industry.labels(sensor).mean() < 0.3
        values = industry.values[sensor]
        assert values.min() >= model.minimum and values.max() <= model.maximum


def test_readings_outside_episodes_are_the_clean_signal(industry):
    for sensor in industry.values:
        normal = ~industry.labels(sensor)
        assert np.allclose(industry.values[sensor][normal], industry.clean[sensor][normal])


def test_stuck_episodes_are_flat():
    data = dataset.generate("weather", days=7)
    for sensor, kinds in data.kinds.items():
        stuck = np.flatnonzero(kinds == dataset.KINDS.index("stuck"))
        if len(stuck):
            # each stuck episode holds one value (episodes are apart, so split on gaps)
            for run in np.split(stuck, np.flatnonzero(np.diff(stuck) > 1) + 1):
                assert np.ptp(data.values[sensor][run]) == 0


def test_saved_set_loads_back(tmp_path, industry):
    dataset.save(industry, tmp_path)
    loaded = dataset.load("industry", tmp_path)
    assert np.array_equal(loaded.times, industry.times)
    assert np.array_equal(loaded.kinds["vibration"], industry.kinds["vibration"])
    assert 0 < loaded.split() < len(loaded.times)
