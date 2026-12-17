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


def test_episodes_count_detections_and_false_alarms():
    kinds = np.array([0, 2, 2, 0, 0, 3, 3, 0, 0, 0])
    predicted = np.array([0, 0, 1, 0, 0, 0, 0, 1, 1, 0], dtype=bool)
    scores = metrics.episodes(kinds, predicted, days=2)
    assert scores == {"episodes_detected": 0.5, "false_alarms_per_day": 0.5}
    assert metrics.runs(np.array([1, 1, 0, 1], dtype=bool)) == [(0, 2), (3, 4)]
