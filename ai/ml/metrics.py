"""Scores of an anomaly detector against the labels, per reading."""

from __future__ import annotations

import numpy as np
from sklearn.metrics import precision_recall_fscore_support

from ml.dataset import KINDS


def classification(kinds: np.ndarray, predicted: np.ndarray) -> dict[str, float]:
    """Precision, recall and F1 of `predicted` (bool per reading) against the anomaly labels, and
    the recall of each anomaly kind (what share of its readings was caught)."""
    labels = kinds > 0
    precision, recall, f1, _ = precision_recall_fscore_support(
        labels, predicted, average="binary", zero_division=0
    )
    scores = {"precision": float(precision), "recall": float(recall), "f1": float(f1)}
    for code, kind in enumerate(KINDS[1:], start=1):
        of_kind = kinds == code
        if of_kind.any():
            scores[f"recall_{kind}"] = float(predicted[of_kind].mean())
    return scores


def mean_scores(per_sensor: dict[str, dict[str, float]]) -> dict[str, float]:
    """Unweighted mean of each score over the sensors (macro average)."""
    keys = {k for scores in per_sensor.values() for k in scores}
    return {k: float(np.mean([s[k] for s in per_sensor.values() if k in s])) for k in sorted(keys)}


def runs(mask: np.ndarray) -> list[tuple[int, int]]:
    """(start, end) of each run of True, end exclusive."""
    edges = np.diff(np.concatenate([[0], mask.astype(np.int8), [0]]))
    return list(zip(np.flatnonzero(edges == 1), np.flatnonzero(edges == -1), strict=True))


def episodes(kinds: np.ndarray, predicted: np.ndarray, days: float) -> dict[str, float]:
    """What an operator sees, since an alert opens per episode: the share of anomaly episodes with
    at least one reading flagged, and alarms per day that overlap no anomaly (false alarms)."""
    labelled = runs(kinds > 0)
    alarms = runs(predicted)
    detected = sum(predicted[a:b].any() for a, b in labelled)
    false_alarms = sum(not (kinds[a:b] > 0).any() for a, b in alarms)
    return {
        "episodes_detected": detected / len(labelled) if labelled else 0.0,
        "false_alarms_per_day": false_alarms / days,
    }
