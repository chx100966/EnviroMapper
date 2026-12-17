import json
import random
from datetime import UTC, datetime, timedelta
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator, FormatChecker

from analytics.detector import MIN_HISTORY, Detector, format_time
from simulators.sensors import FAULT_SPREADS, MODES, SENSORS
from simulators.telemetry import SimulatedDevice

START = datetime(2026, 11, 6, 20, 0, tzinfo=UTC)
STEP = timedelta(seconds=15)
AI_SCHEMA = Path(__file__).resolve().parents[2] / "schemas" / "ai" / "v1.schema.json"


@pytest.fixture(scope="module")
def ai_validator():
    schema = json.loads(AI_SCHEMA.read_text(encoding="utf-8"))
    return Draft202012Validator(schema, format_checker=FormatChecker())


def validated(message):
    # The shape ingest republishes (ValidatedTelemetry, .NET web JSON: offset instead of Z).
    return {**message, "timestamp": message["timestamp"].replace("Z", "+00:00")}


def stream(mode, ticks, seed=1, fault_rate=0.0):
    device = SimulatedDevice(f"sim-{mode}-01", mode, random.Random(seed), START, fault_rate)
    return [validated(device.next_message(START + STEP * (i + 1))) for i in range(ticks)]


def anomalies(result):
    return [r for r in result["results"] if r.get("isAnomaly")] if result else []


@pytest.mark.parametrize("mode", MODES)
def test_results_match_the_ai_schema(ai_validator, mode):
    detector = Detector()
    results = [detector.evaluate(m) for m in stream(mode, 300, fault_rate=0.05)]
    assert results[0] is None  # warming up
    for result in filter(None, results):
        assert list(ai_validator.iter_errors(result)) == [], result


@pytest.mark.parametrize("mode", MODES)
def test_normal_readings_are_rarely_flagged(mode):
    detector = Detector()
    flagged = sum(len(anomalies(detector.evaluate(m))) for m in stream(mode, 2000, seed=7))
    assert flagged == 0  # of ~6000 verdicts


@pytest.mark.parametrize("mode", MODES)
def test_every_fault_sized_spike_is_caught(mode):
    detector = Detector()
    injected = caught = 0
    for i, message in enumerate(stream(mode, 1500, seed=5)):
        readings = dict(message["readings"])
        if i > MIN_HISTORY and i % 37 == 0:
            sensor = sorted(readings)[i % len(readings)]
            model = SENSORS[mode][sensor]
            # The simulator's fault: FAULT_SPREADS spreads, towards the side with room left.
            room_up = readings[sensor] + FAULT_SPREADS * model.spread <= model.maximum
            readings[sensor] += (1 if room_up else -1) * FAULT_SPREADS * model.spread
            injected += 1
            message = {**message, "readings": readings}
            caught += sensor in {r["sensor"] for r in anomalies(detector.evaluate(message))}
        else:
            assert anomalies(detector.evaluate(message)) == []
    assert caught == injected


def test_a_level_shift_is_accepted_after_a_few_readings():
    detector = Detector()
    messages = stream("industry", 60, seed=3)
    for message in messages[:40]:
        detector.evaluate(message)
    shifted = [
        {**m, "readings": {**m["readings"], "pressure": m["readings"]["pressure"] + 5}}
        for m in messages[40:]
    ]
    verdicts = [bool(anomalies(detector.evaluate(m))) for m in shifted]
    assert verdicts[:3] == [True, True, True]
    assert not any(verdicts[4:])


def test_a_spike_is_flagged_and_does_not_skew_the_trend():
    detector = Detector()
    messages = stream("industry", 60, seed=3)
    for message in messages[:-2]:
        detector.evaluate(message)
    spike = {**messages[-2], "readings": {**messages[-2]["readings"], "vibration": 40.0}}
    assert [r["sensor"] for r in anomalies(detector.evaluate(spike))] == ["vibration"]
    assert anomalies(detector.evaluate(messages[-1])) == []


def test_forecast_follows_a_trend():
    detector = Detector()
    result = None
    for i in range(30):
        moment = START + STEP * i
        result = detector.evaluate(
            {
                "deviceId": "d",
                "mode": "weather",
                "timestamp": format_time(moment),
                "readings": {"temperature": 10 + 0.1 * i},
            }
        )
    forecast = next(r for r in result["results"] if r["kind"] == "prediction")
    # 5 minutes = 20 more steps of +0.1 after the last reading (12.9)
    assert forecast["value"] == pytest.approx(14.9, abs=0.01)
    assert not anomalies(result)


def test_a_spike_during_warm_up_does_not_blind_the_detector():
    detector = Detector()
    messages = stream("industry", MIN_HISTORY + 1, seed=3)
    for i, message in enumerate(messages[:-1]):
        if i == 5:  # a fault before any verdict: it goes into the history
            message = {**message, "readings": {**message["readings"], "vibration": 0.5}}
        detector.evaluate(message)
    spike = {**messages[-1], "readings": {**messages[-1]["readings"], "vibration": 7.5}}
    assert [r["sensor"] for r in anomalies(detector.evaluate(spike))] == ["vibration"]
