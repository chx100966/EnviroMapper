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
