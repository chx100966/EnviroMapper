"""AI pipeline end to end, in process (task 60): simulator messages in the shape ingest republishes
-> the analytics service's handler -> messages valid against schemas/ai, from a trained model where
the mode has one and from the baseline detector where it doesn't."""

import json
import random
from datetime import UTC, datetime, timedelta
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator, FormatChecker

from analytics.models import Detectors
from analytics.service import process
from ml import features, train
from simulators.telemetry import SimulatedDevice

START = datetime(2026, 11, 6, 20, 0, tzinfo=UTC)
STEP = timedelta(seconds=15)
AI_SCHEMA = Path(__file__).resolve().parents[2] / "schemas" / "ai" / "v1.schema.json"


@pytest.fixture(scope="module")
def models_dir(tmp_path_factory):
    directory = tmp_path_factory.mktemp("models")
    with pytest.MonkeyPatch.context() as patch:
        patch.setattr(train, "MODELS_DIR", directory)
        patch.setattr(train, "RESULTS", tmp_path_factory.mktemp("results"))
        patch.setattr(train.tracking, "record", lambda *args: None)
        patch.setattr(train, "REGRESSION_GRID", {"learning_rate": [0.1]})
        patch.setattr(train, "CLASSIFIER_GRID", {"learning_rate": [0.1]})
        train.train_mode("industry")
    return directory


@pytest.fixture(scope="module")
def ai_validator():
    schema = json.loads(AI_SCHEMA.read_text(encoding="utf-8"))
    return Draft202012Validator(schema, format_checker=FormatChecker())


def bodies(mode, ticks, stuck_from=None):
    device = SimulatedDevice(f"sim-{mode}-01", mode, random.Random(3), START)
    frozen = None
    for i in range(ticks):
        message = device.next_message(START + STEP * (i + 1))
        if stuck_from is not None and i >= stuck_from:
            frozen = frozen or message["readings"]["vibration"]
            message["readings"]["vibration"] = frozen
        message["timestamp"] = message["timestamp"].replace("Z", "+00:00")  # .NET web JSON
        yield json.dumps(message).encode()


def outputs(detectors, mode, ticks, **kwargs):
    return [process(detectors, body) for body in bodies(mode, ticks, **kwargs)]


def test_trained_mode_is_served_by_its_models(models_dir, ai_validator):
    detectors = Detectors(models_dir)
    results = outputs(detectors, "industry", features.CONTEXT + 40)
    assert results[features.CONTEXT - 1] is None  # warming up: half an hour of history first
    published = [o for o in results if o]
    assert len(published) == 40
    for key, body in published:
        message = json.loads(body)
        assert key == "industry.sim-industry-01"
        assert message["model"] == "industry-ml@1"
        assert list(ai_validator.iter_errors(message)) == [], message
        forecast = next(r for r in message["results"] if r["kind"] == "prediction")
        moment = datetime.fromisoformat(message["timestamp"].replace("Z", "+00:00"))
        assert datetime.fromisoformat(forecast["targetTime"].replace("Z", "+00:00")) == (
            moment + timedelta(hours=1)
        )


def test_mode_without_models_keeps_the_baseline(models_dir, ai_validator):
    published = [o for o in outputs(Detectors(models_dir), "weather", 30) if o]
    assert published
    for _, body in published:
        message = json.loads(body)
        assert message["model"] == "baseline-trend@1"
        assert list(ai_validator.iter_errors(message)) == []


def test_a_stuck_sensor_is_flagged_by_the_model(models_dir):
    stuck_from = features.CONTEXT + 50
    results = outputs(Detectors(models_dir), "industry", stuck_from + 60, stuck_from=stuck_from)
    flagged = [
        any(r["sensor"] == "vibration" and r.get("isAnomaly") for r in json.loads(o[1])["results"])
        for o in results[stuck_from + 20 :]
    ]
    assert sum(flagged) > len(flagged) / 2


def test_unreadable_messages_raise_for_the_dead_letter_queue(models_dir):
    detectors = Detectors(models_dir)
    with pytest.raises(ValueError):
        process(detectors, b"not json")
    with pytest.raises(KeyError):
        process(detectors, json.dumps({"mode": "industry"}).encode())
