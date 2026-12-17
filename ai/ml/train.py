"""Training (tasks 47-49, 52-54): per sensor of a mode, an anomaly classifier of each reading and
a forecast model of the reading an hour ahead, both tuned by time-series cross-validation on the
training part and scored on the test part.

python -m ml.train                 # every mode -> models/<mode>.joblib, ml/results/<mode>.json
python -m ml.train --mode weather
"""

from __future__ import annotations

import argparse
import json
import time
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

import joblib
import numpy as np
from sklearn.ensemble import HistGradientBoostingClassifier, HistGradientBoostingRegressor
from sklearn.metrics import average_precision_score, confusion_matrix, roc_auc_score
from sklearn.model_selection import GridSearchCV, TimeSeriesSplit

from ml import dataset, features, metrics, tracking
from ml.explore import RESULTS
from simulators.sensors import MODES

MODELS_DIR = Path(__file__).resolve().parents[1] / "models"
HORIZON_STEPS = 240  # forecast an hour ahead (240 readings of 15 s)
STRIDE = 4  # train on every 4th reading: neighbours are nearly identical, this is 4x faster
FOLDS = 3
REGRESSION_GRID = {"learning_rate": [0.05, 0.1], "max_leaf_nodes": [15, 31]}
CLASSIFIER_GRID = {"learning_rate": [0.05, 0.1], "max_leaf_nodes": [15, 31]}
THRESHOLD = 0.5  # probability from which a reading is an anomaly


def tune(model: Any, grid: dict, x: np.ndarray, y: np.ndarray, scoring: str) -> GridSearchCV:
    """Grid search with forward-chaining folds: each fold validates on data after its training
    data, as the model will be used. The best parameters are refitted on all of x."""
    search = GridSearchCV(model, grid, cv=TimeSeriesSplit(FOLDS), scoring=scoring, n_jobs=-1)
    return search.fit(x, y)


def regression_scores(truth: np.ndarray, predicted: np.ndarray) -> dict[str, float]:
    error = predicted - truth
    return {"mae": float(np.abs(error).mean()), "rmse": float(np.sqrt((error**2).mean()))}


def train_forecast(data: dataset.Dataset, sensor: str) -> tuple[Any, dict[str, Any]]:
    """Predicts the clean signal HORIZON_STEPS ahead as a change from the current reading."""
    x = features.series_features(data.values[sensor], data.times)
    value = data.values[sensor]
    target = np.full(len(value), np.nan)
    target[:-HORIZON_STEPS] = data.clean[sensor][HORIZON_STEPS:] - value[:-HORIZON_STEPS]
    usable = ~np.isnan(x).any(axis=1) & ~np.isnan(target)
    split = data.split()
    train = np.flatnonzero(usable[:split])[::STRIDE]
    test = split + np.flatnonzero(usable[split:])

    search = tune(
        HistGradientBoostingRegressor(max_iter=200, random_state=0),
        REGRESSION_GRID,
        x[train],
        target[train],
        "neg_mean_absolute_error",
    )
    truth = value[test] + target[test]
    slope = x[test, features.NAMES.index("slope_short")]
    report = {
        "params": search.best_params_,
        "cv_mae": float(-search.best_score_),
        "model": regression_scores(truth, value[test] + search.predict(x[test])),
        "persistence": regression_scores(truth, value[test]),
        "linear_trend": regression_scores(truth, value[test] + slope * HORIZON_STEPS),
    }
    return search.best_estimator_, report


def train_anomaly(data: dataset.Dataset, sensor: str) -> tuple[Any, dict[str, Any]]:
    """Probability that a reading is anomalous (any kind), from its features."""
    x = features.series_features(data.values[sensor], data.times)
    kinds = data.kinds[sensor]
    usable = ~np.isnan(x).any(axis=1)
    split = data.split()
    train = np.flatnonzero(usable[:split])[::STRIDE]
    test = split + np.flatnonzero(usable[split:])

    search = tune(
        HistGradientBoostingClassifier(max_iter=200, random_state=0),
        CLASSIFIER_GRID,
        x[train],
        kinds[train] > 0,
        "f1",
    )
    probability = search.predict_proba(x[test])[:, 1]
    labels, predicted = kinds[test] > 0, probability >= THRESHOLD
    report = {
        "params": search.best_params_,
        "cv_f1": float(search.best_score_),
        **metrics.classification(kinds[test], predicted),
        "roc_auc": float(roc_auc_score(labels, probability)),
        "average_precision": float(average_precision_score(labels, probability)),
        # [[true negatives, false positives], [false negatives, true positives]]
        "confusion": confusion_matrix(labels, predicted).tolist(),
    }
    return search.best_estimator_, report


def train_mode(mode: str) -> dict[str, Any]:
    started = time.monotonic()
    data = dataset.load(mode)
    bundle: dict[str, Any] = {
        "mode": mode,
        "version": 1,
        "trained": datetime.now(UTC).isoformat(timespec="seconds"),
        "context": features.CONTEXT,
        "horizon_seconds": HORIZON_STEPS * dataset.INTERVAL,
        "threshold": THRESHOLD,
        "anomaly": {},
        "forecast": {},
    }
    report: dict[str, Any] = {"anomaly": {}, "forecast": {}}
    for sensor in data.values:
        bundle["anomaly"][sensor], report["anomaly"][sensor] = train_anomaly(data, sensor)
        a = report["anomaly"][sensor]
        print(
            f"{mode:<12} {sensor:<14} anomaly  P={a['precision']:.3f} R={a['recall']:.3f} "
            f"F1={a['f1']:.3f} AUC={a['roc_auc']:.3f}"
        )
        bundle["forecast"][sensor], report["forecast"][sensor] = train_forecast(data, sensor)
        r = report["forecast"][sensor]
        print(
            f"{mode:<12} {sensor:<14} forecast MAE {r['model']['mae']:.3f} "
            f"(persistence {r['persistence']['mae']:.3f}, trend {r['linear_trend']['mae']:.3f})"
        )
    MODELS_DIR.mkdir(exist_ok=True)
    joblib.dump(bundle, MODELS_DIR / f"{mode}.joblib", compress=3)
    RESULTS.mkdir(exist_ok=True)
    (RESULTS / f"{mode}.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    tracking.record(
        f"train-{mode}",
        {"horizon_steps": HORIZON_STEPS, "stride": STRIDE, "grid": REGRESSION_GRID},
        {f"forecast_mae_{s}": r["model"]["mae"] for s, r in report["forecast"].items()}
        | {"seconds": round(time.monotonic() - started)},
    )
    return report


def main() -> None:
    parser = argparse.ArgumentParser(description="Train the models of each mode.")
    parser.add_argument("--mode", choices=(*MODES, "all"), default="all")
    args = parser.parse_args()
    for mode in MODES if args.mode == "all" else (args.mode,):
        train_mode(mode)


if __name__ == "__main__":
    main()
