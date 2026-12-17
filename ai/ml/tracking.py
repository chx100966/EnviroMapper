"""Experiment tracking: each training or experiment run appends one JSON line to ml/runs.jsonl
(git-ignored), so runs can be compared without running a tracking server.

python -m ml.tracking            # the runs so far, newest last
"""

from __future__ import annotations

import json
import subprocess
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

RUNS = Path(__file__).with_name("runs.jsonl")


def _commit() -> str | None:
    try:
        return subprocess.run(
            ["git", "rev-parse", "--short", "HEAD"], capture_output=True, text=True, check=True
        ).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return None


def record(
    name: str, params: dict[str, Any], metrics: dict[str, Any], path: Path = RUNS
) -> dict[str, Any]:
    run = {
        "name": name,
        "at": datetime.now(UTC).isoformat(timespec="seconds"),
        "commit": _commit(),
        "params": params,
        "metrics": metrics,
    }
    with path.open("a", encoding="utf-8") as file:
        file.write(json.dumps(run, ensure_ascii=False) + "\n")
    return run


def load(path: Path = RUNS) -> list[dict[str, Any]]:
    if not path.exists():
        return []
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line]


if __name__ == "__main__":
    for run in load():
        print(run["at"], run["name"], run["commit"] or "-", json.dumps(run["metrics"]))
