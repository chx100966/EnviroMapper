import numpy as np

from ml import metrics, thresholds


def test_fit_puts_the_bounds_between_normal_and_anomalous_readings():
    rng = np.random.default_rng(0)
    values = rng.normal(50, 1, 5000)
    labels = np.zeros(5000, dtype=bool)
    labels[::100] = True
    values[labels] += 10
    low, high = thresholds.fit(values, labels)
    assert low < 48 and 52 < high < 60
    assert thresholds.predict(values, low, high)[labels].all()


def test_classification_scores_and_recall_per_kind():
    kinds = np.array([0, 0, 1, 2, 2, 0])
    predicted = np.array([False, True, True, True, False, False])
    scores = metrics.classification(kinds, predicted)
    assert scores["precision"] == 2 / 3
    assert scores["recall"] == 2 / 3
    assert scores["recall_spike"] == 1 and scores["recall_drift"] == 0.5
    assert "recall_stuck" not in scores
