import pytest

from ml import dataset, train


@pytest.fixture(scope="module")
def weather():
    return dataset.generate("weather", seed=2)


@pytest.fixture(autouse=True)
def small_grid(monkeypatch):
    monkeypatch.setattr(train, "REGRESSION_GRID", {"learning_rate": [0.1]})


def test_forecast_beats_persistence_and_is_cross_validated(weather):
    _, report = train.train_forecast(weather, "temperature")
    assert report["model"]["mae"] < report["persistence"]["mae"]
    assert report["model"]["rmse"] >= report["model"]["mae"]
    assert report["cv_mae"] > 0 and report["params"] == {"learning_rate": 0.1}
