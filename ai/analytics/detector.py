"""Baseline model over each sensor's recent readings.

A reading that jumps from the last accepted one by far more than the usual step is an anomaly; a
linear trend through the recent readings, extended forward, is the forecast. It needs no training,
so it works from the first minutes of a device's life and is the yardstick the trained models
(tasks 52/53/47) have to beat.
"""

from __future__ import annotations

import statistics
import uuid
from collections import deque
from datetime import UTC, datetime, timedelta
from typing import Any

MODEL = "baseline-trend@1"
WINDOW = 40  # readings kept per sensor (10 minutes at the simulator's 15 s interval)
MIN_HISTORY = 12  # no verdict before this many readings
THRESHOLD = 10.0  # usual steps (standard deviations); the score is 0.5 exactly here
# After this many anomalies in a row the new level is real (a shift, not a spike): accept it.
STREAK_LIMIT = 3
NOISE_FLOOR = 0.02  # readings come rounded to 0.01, so smaller deviations mean nothing
HORIZON = timedelta(minutes=5)


def parse_time(value: str) -> datetime:
    return datetime.fromisoformat(value.replace("Z", "+00:00")).astimezone(UTC)


def format_time(moment: datetime) -> str:
    return moment.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%S.%fZ")


def fit(points: deque[tuple[float, float]]) -> tuple[float, float]:
    """Least-squares line through (seconds, value): returns slope and intercept."""
    n = len(points)
    mean_t = sum(t for t, _ in points) / n
    mean_v = sum(v for _, v in points) / n
    var_t = sum((t - mean_t) ** 2 for t, _ in points)
    slope = sum((t - mean_t) * (v - mean_v) for t, v in points) / var_t if var_t else 0.0
    return slope, mean_v - slope * mean_t


def step_std(points: deque[tuple[float, float]]) -> float:
    """Standard deviation of the steps, from their median, so a spike in the history (one that
    came during warm-up) doesn't inflate it: for normal steps median |step| = 0.6745 sigma."""
    # shortcut: assumes evenly spaced readings; scale steps by sqrt(dt) for irregular devices.
    steps = [abs(b - a) for (_, a), (_, b) in zip(points, list(points)[1:], strict=False)]
    return statistics.median(steps) / 0.6745


class SensorState:
    def __init__(self) -> None:
        self.accepted: deque[tuple[float, float]] = deque(maxlen=WINDOW)
        self.streak = 0


class Detector:
    def __init__(self) -> None:
        self.sensors: dict[tuple[str, str], SensorState] = {}

    def evaluate(self, telemetry: dict[str, Any]) -> dict[str, Any] | None:
        """ValidatedTelemetry message in, schemas/ai v1 message out (None while warming up)."""
        moment = parse_time(telemetry["timestamp"])
        t = moment.timestamp()
        results = []
        for sensor, value in telemetry["readings"].items():
            state = self.sensors.setdefault((telemetry["deviceId"], sensor), SensorState())
            history = state.accepted
            if len(history) < MIN_HISTORY:
                history.append((t, float(value)))
                continue
            z = abs(value - history[-1][1]) / max(step_std(history), NOISE_FLOOR)
            is_anomaly = z >= THRESHOLD
            state.streak = state.streak + 1 if is_anomaly else 0
            # A spike stays out of the history, so it neither moves the trend nor makes the
            # next, normal reading look like a jump back.
            if not is_anomaly or state.streak >= STREAK_LIMIT:
                history.append((t, float(value)))
                state.streak = 0
            slope, intercept = fit(history)
            target = moment + HORIZON
            results.append(
                {
                    "sensor": sensor,
                    "kind": "anomaly",
                    "score": round(z / (z + THRESHOLD), 4),
                    "isAnomaly": is_anomaly,
                }
            )
            results.append(
                {
                    "sensor": sensor,
                    "kind": "prediction",
                    "value": round(slope * target.timestamp() + intercept, 2),
                    "targetTime": format_time(target),
                }
            )
        if not results:
            return None
        return {
            "schemaVersion": 1,
            "messageId": str(uuid.uuid4()),
            "deviceId": telemetry["deviceId"],
            "mode": telemetry["mode"],
            "timestamp": format_time(moment),
            "model": MODEL,
            "results": results,
        }
