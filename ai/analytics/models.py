"""Serving the trained models (ml/train.py): per mode with a model file in MODELS_DIR, each reading
is scored by the mode's anomaly classifier and forecast an hour ahead; modes without one keep the
baseline-trend detector, so the service works before (or without) training.
"""

from __future__ import annotations

import logging
import os
import uuid
from collections import deque
from datetime import timedelta
from pathlib import Path
from typing import Any

import joblib
import numpy as np

from analytics.detector import Detector, format_time, parse_time
from ml import features

MODELS_DIR = Path(os.environ.get("MODELS_DIR", Path(__file__).resolve().parents[1] / "models"))

log = logging.getLogger("analytics")


class ModelDetector:
    """The trained models of one mode. Each sensor needs features.CONTEXT readings (30 minutes at
    15 s) before the first verdict; the history is in memory, so a restart warms up again."""

    def __init__(self, bundle: dict[str, Any]) -> None:
        self.bundle = bundle
        self.model = f"{bundle['mode']}-ml@{bundle['version']}"
        self.horizon = timedelta(seconds=bundle["horizon_seconds"])
        self.history: dict[tuple[str, str], deque[tuple[float, float]]] = {}

    def evaluate(self, telemetry: dict[str, Any]) -> dict[str, Any] | None:
        moment = parse_time(telemetry["timestamp"])
        results = []
        for sensor, value in telemetry["readings"].items():
            history = self.history.setdefault(
                (telemetry["deviceId"], sensor), deque(maxlen=features.CONTEXT + 1)
            )
            history.append((moment.timestamp(), float(value)))
            if len(history) <= features.CONTEXT or sensor not in self.bundle["anomaly"]:
                continue
            times, values = np.array(history).T
            # shortcut: features assume readings 15 s apart, as trained; a device sending at
            # another interval needs models trained at its interval (dataset.INTERVAL).
            x = features.latest_features(values, times).reshape(1, -1)
            score = float(self.bundle["anomaly"][sensor].predict_proba(x)[0, 1])
            forecast = value + float(self.bundle["forecast"][sensor].predict(x)[0])
            results += [
                {
                    "sensor": sensor,
                    "kind": "anomaly",
                    "score": round(score, 4),
                    "isAnomaly": score >= self.bundle["threshold"],
                },
                {
                    "sensor": sensor,
                    "kind": "prediction",
                    "value": round(forecast, 2),
                    "targetTime": format_time(moment + self.horizon),
                },
            ]
        if not results:
            return None
        return {
            "schemaVersion": 1,
            "messageId": str(uuid.uuid4()),
            "deviceId": telemetry["deviceId"],
            "mode": telemetry["mode"],
            "timestamp": format_time(moment),
            "model": self.model,
            "results": results,
        }


class Detectors:
    """Routes each reading to its mode's trained models, or to the baseline detector."""

    def __init__(self, models_dir: Path = MODELS_DIR) -> None:
        self.baseline = Detector()
        self.trained = {
            path.stem: ModelDetector(joblib.load(path))
            for path in sorted(models_dir.glob("*.joblib"))
        }
        for mode, detector in self.trained.items():
            log.info("Mode %s: model %s", mode, detector.model)

    def evaluate(self, telemetry: dict[str, Any]) -> dict[str, Any] | None:
        return self.trained.get(telemetry["mode"], self.baseline).evaluate(telemetry)
