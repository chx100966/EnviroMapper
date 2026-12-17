"""Threshold baseline (task 45), the yardstick of the hypothesis: like the alarm thresholds of the
app, a reading below min or above max is an anomaly. Min and max are percentiles of the training
readings, the pair (p, 100 - p) that scores the best F1 on the training part, so the baseline is
tuned as well as a threshold can be, not set by guess.

python -m ml.thresholds       # fit on the training part, score on the test part, per sensor
"""

from __future__ import annotations

import json

import numpy as np
from sklearn.metrics import f1_score

from ml import dataset, metrics, tracking
from ml.explore import RESULTS
from simulators.sensors import MODES

PERCENTILES = (0.1, 0.25, 0.5, 1.0, 2.0, 3.0, 5.0)


def predict(values: np.ndarray, low: float, high: float) -> np.ndarray:
    return (values < low) | (values > high)


def fit(values: np.ndarray, labels: np.ndarray) -> tuple[float, float]:
    best = (-1.0, 0.0, 0.0)
    for p in PERCENTILES:
        low, high = np.percentile(values, [p, 100 - p])
        f1 = f1_score(labels, predict(values, low, high), zero_division=0)
        if f1 > best[0]:
            best = (f1, float(low), float(high))
    return best[1], best[2]


def evaluate(mode: str) -> dict[str, dict]:
    data = dataset.load(mode)
    split = data.split()
    results = {}
    for sensor, values in data.values.items():
        kinds = data.kinds[sensor]
        low, high = fit(values[:split], kinds[:split] > 0)
        scores = metrics.classification(kinds[split:], predict(values[split:], low, high))
        results[sensor] = {"min": round(low, 2), "max": round(high, 2), **scores}
    return results


def main() -> None:
    RESULTS.mkdir(exist_ok=True)
    everything = {}
    for mode in MODES:
        everything[mode] = evaluate(mode)
        for sensor, r in everything[mode].items():
            print(
                f"{mode:<12} {sensor:<14} [{r['min']}, {r['max']}]  "
                f"P={r['precision']:.3f} R={r['recall']:.3f} F1={r['f1']:.3f}"
            )
        scores = {
            s: {k: v for k, v in r.items() if k not in ("min", "max")}
            for s, r in everything[mode].items()
        }
        tracking.record(
            f"thresholds-{mode}", {"percentiles": PERCENTILES}, metrics.mean_scores(scores)
        )
    path = RESULTS / "thresholds.json"
    path.write_text(json.dumps(everything, indent=2), encoding="utf-8")
    print(f"-> {path}")


if __name__ == "__main__":
    main()
