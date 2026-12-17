"""Labelled training sets (tasks 41-43): the simulator's signals with injected anomalies.

The simulator's own faults are one-off spikes only, which any detector catches. Real sensors also
drift away, freeze or turn noisy, so each sensor gets episodes of four kinds, labelled per reading:

- spike: one reading 3-8 spreads off (a glitch),
- drift: a ramp to 3-6 spreads off over 30-120 minutes (calibration loss, a clogged filter),
- stuck: the reading frozen for 20-60 minutes (a hung sensor),
- noise: extra noise of 0.5-1.5 spreads for 10-30 minutes (a loose contact, interference).

The clean signal is kept too: forecasts are trained to predict it, not the faults.

python -m ml.dataset          # every mode, 21 days each, into data/processed/<mode>.npz
"""

from __future__ import annotations

import argparse
import random
from dataclasses import dataclass
from datetime import UTC, datetime, timedelta
from pathlib import Path

import numpy as np

from simulators.sensors import MODES, SENSORS, Sensor, SensorModel

INTERVAL = 15  # seconds between readings, as the simulator sends them
KINDS = ("normal", "spike", "drift", "stuck", "noise")  # index = kind code in Dataset.kinds
EPISODES_PER_DAY = 4  # per sensor
DAYS = 21
TRAIN_FRACTION = 0.7  # the first 70% of the time trains, the rest tests (no shuffling: time series)
SEEDS = {"agriculture": 41, "industry": 42, "weather": 43}
DATA_DIR = Path(__file__).resolve().parents[1] / "data" / "processed"
START = datetime(2026, 1, 1, tzinfo=UTC)


@dataclass
class Dataset:
    mode: str
    times: np.ndarray  # epoch seconds
    values: dict[str, np.ndarray]  # what the device sent, anomalies included
    clean: dict[str, np.ndarray]  # the signal without the injected anomalies
    kinds: dict[str, np.ndarray]  # int8 index into KINDS per reading, 0 = normal

    def labels(self, sensor: str) -> np.ndarray:
        return self.kinds[sensor] > 0

    def split(self) -> int:
        """Index of the first test reading."""
        return int(len(self.times) * TRAIN_FRACTION)


def inject(
    clean: np.ndarray, model: SensorModel, rng: random.Random, episodes: int
) -> tuple[np.ndarray, np.ndarray]:
    values = clean.copy()
    kinds = np.zeros(len(clean), dtype=np.int8)
    spread = model.spread
    placed = 0
    while placed < episodes:
        kind = rng.randrange(1, len(KINDS))
        length = {1: 1, 2: rng.randint(120, 480), 3: rng.randint(80, 240), 4: rng.randint(40, 120)}
        length = length[kind]
        start = rng.randrange(0, len(clean) - length)
        # A gap of an hour on both sides keeps episodes apart, so each is judged on its own.
        if kinds[max(start - 240, 0) : start + length + 240].any():
            continue
        window = slice(start, start + length)
        sign = rng.choice((-1, 1))
        if kind == 1:
            values[start] += sign * rng.uniform(3, 8) * spread
        elif kind == 2:
            values[window] += np.linspace(0, sign * rng.uniform(3, 6) * spread, length)
        elif kind == 3:
            values[window] = values[start]
        else:
            np_rng = np.random.default_rng(rng.randrange(2**32))
            values[window] += np_rng.normal(0, rng.uniform(0.5, 1.5) * spread, length)
        kinds[window] = kind
        placed += 1
    return np.round(np.clip(values, model.minimum, model.maximum), 2), kinds


def generate(mode: str, days: int = DAYS, seed: int | None = None) -> Dataset:
    rng = random.Random(SEEDS[mode] if seed is None else seed)
    count = days * 86400 // INTERVAL
    times = START.timestamp() + np.arange(count, dtype=np.float64) * INTERVAL
    moments = [START + timedelta(seconds=i * INTERVAL) for i in range(count)]
    values, clean, kinds = {}, {}, {}
    for sensor, model in SENSORS[mode].items():
        signal = Sensor(model, rng, START)
        clean[sensor] = np.array([signal.read(moment) for moment in moments])
        values[sensor], kinds[sensor] = inject(clean[sensor], model, rng, days * EPISODES_PER_DAY)
    return Dataset(mode, times, values, clean, kinds)


def save(dataset: Dataset, directory: Path = DATA_DIR) -> Path:
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / f"{dataset.mode}.npz"
    arrays = {"times": dataset.times}
    for sensor in dataset.values:
        arrays[sensor] = dataset.values[sensor]
        arrays[f"clean_{sensor}"] = dataset.clean[sensor]
        arrays[f"kind_{sensor}"] = dataset.kinds[sensor]
    np.savez_compressed(path, **arrays)
    return path


def load(mode: str, directory: Path = DATA_DIR) -> Dataset:
    """The saved training set of the mode; generated (and saved) on first use."""
    path = directory / f"{mode}.npz"
    if not path.exists():
        save(generate(mode), directory)
    with np.load(path) as data:
        sensors = list(SENSORS[mode])
        return Dataset(
            mode,
            data["times"],
            {s: data[s] for s in sensors},
            {s: data[f"clean_{s}"] for s in sensors},
            {s: data[f"kind_{s}"] for s in sensors},
        )


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate the labelled training sets.")
    parser.add_argument("--mode", choices=(*MODES, "all"), default="all")
    parser.add_argument("--days", type=int, default=DAYS)
    args = parser.parse_args()
    for mode in MODES if args.mode == "all" else (args.mode,):
        dataset = generate(mode, args.days)
        path = save(dataset)
        for sensor, kinds in dataset.kinds.items():
            counts = {KINDS[k]: int((kinds == k).sum()) for k in range(1, len(KINDS))}
            print(f"{mode:<12} {sensor:<14} {len(kinds)} readings, anomalous: {counts}")
        print(f"-> {path}")


if __name__ == "__main__":
    main()
