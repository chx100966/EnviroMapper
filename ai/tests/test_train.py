import pytest

from ml import dataset, thresholds, train


@pytest.fixture(scope="module")
def weather():
    return dataset.generate("weather", seed=2)


@pytest.fixture(autouse=True)
def small_grid(monkeypatch):
    monkeypatch.setattr(train, "REGRESSION_GRID", {"learning_rate": [0.1]})
    monkeypatch.setattr(train, "CLASSIFIER_GRID", {"learning_rate": [0.1]})


def test_forecast_beats_persistence_and_is_cross_validated(weather):
    _, report = train.train_forecast(weather, "temperature")
    assert report["model"]["mae"] < report["persistence"]["mae"]
    assert report["model"]["rmse"] >= report["model"]["mae"]
    assert report["cv_mae"] > 0 and report["params"] == {"learning_rate": 0.1}


def test_anomaly_classifier_beats_the_tuned_threshold(weather):
    model, report = train.train_anomaly(weather, "temperature")
    split = weather.split()
    values, kinds = weather.values["temperature"], weather.kinds["temperature"]
    low, high = thresholds.fit(values[:split], kinds[:split] > 0)
    baseline = thresholds.predict(values[split:], low, high)
    assert report["f1"] > thresholds.metrics.classification(kinds[split:], baseline)["f1"]
    assert 0.5 < report["roc_auc"] <= 1
    (tn, fp), (fn, tp) = report["confusion"]
    assert tp + fn == (kinds[split:] > 0).sum() and tn + fp + tp + fn == len(kinds) - split
    assert model.predict_proba([[0.0] * len(train.features.NAMES)]).shape == (1, 2)
