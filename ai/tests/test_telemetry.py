import random
from datetime import UTC, datetime, timedelta

import pytest

from simulators.sensors import MODES, SENSORS
from simulators.telemetry import SimulatedDevice, utc_timestamp

START = datetime(2026, 11, 6, 20, 0, tzinfo=UTC)


def run(mode, ticks, interval=timedelta(seconds=15), seed=1):
    device = SimulatedDevice(f"sim-{mode}-01", mode, random.Random(seed), START)
    return [device.next_message(START + interval * (i + 1)) for i in range(ticks)]


@pytest.mark.parametrize("mode", MODES)
def test_messages_match_the_schema(validator, mode):
    for message in run(mode, 2000):
        assert list(validator.iter_errors(message)) == [], message


@pytest.mark.parametrize("mode", MODES)
def test_sensors_match_the_schema(schema, mode):
    readings = schema["$defs"][f"{mode}Readings"]["properties"]
    assert set(SENSORS[mode]) == set(readings)
    for name, model in SENSORS[mode].items():
        assert (model.minimum, model.maximum) == (
            readings[name]["minimum"],
            readings[name]["maximum"],
        )
        assert model.minimum <= model.baseline <= model.maximum


@pytest.mark.parametrize("mode", MODES)
def test_readings_stay_in_range_after_a_long_gap(validator, mode):
    for message in run(mode, 50, interval=timedelta(days=3)):
        assert list(validator.iter_errors(message)) == []


def test_consecutive_readings_change_smoothly():
    temperatures = [m["readings"]["temperature"] for m in run("industry", 500)]
    steps = [abs(b - a) for a, b in zip(temperatures, temperatures[1:], strict=False)]
    # 15 s apart, a bearing temperature (spread 3 °C) moves by tenths of a degree, not degrees.
    assert max(steps) < 2


def test_a_seed_reproduces_the_run():
    assert run("weather", 20, seed=7) == run("weather", 20, seed=7)
    assert run("weather", 20, seed=7) != run("weather", 20, seed=8)


def test_timestamps_are_utc_with_milliseconds():
    moment = datetime(2026, 11, 6, 21, 15, 30, 123456, tzinfo=UTC).astimezone()
    assert utc_timestamp(moment) == "2026-11-06T21:15:30.123Z"


def test_faults_jump_away_from_the_signal_and_stay_in_range(validator):
    clean = run("industry", 400)
    device = SimulatedDevice("sim-industry-01", "industry", random.Random(1), START, 0.05)
    faulty = [device.next_message(START + timedelta(seconds=15) * (i + 1)) for i in range(400)]
    for message in faulty:
        assert list(validator.iter_errors(message)) == []
    jumps = [
        b["readings"]["vibration"] - a["readings"]["vibration"]
        for a, b in zip(faulty, faulty[1:], strict=False)
    ]
    assert any(abs(j) > 3 for j in jumps)
    assert clean == run("industry", 400)  # fault_rate 0 keeps the readings as before
