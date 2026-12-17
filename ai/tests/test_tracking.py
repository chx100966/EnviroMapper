from ml import tracking


def test_runs_are_appended_and_read_back(tmp_path):
    path = tmp_path / "runs.jsonl"
    tracking.record("train-weather", {"seed": 1}, {"mae": 0.4}, path)
    tracking.record("train-industry", {"seed": 2}, {"f1": 0.9}, path)
    runs = tracking.load(path)
    assert [r["name"] for r in runs] == ["train-weather", "train-industry"]
    assert runs[1]["metrics"] == {"f1": 0.9}


def test_no_runs_yet(tmp_path):
    assert tracking.load(tmp_path / "missing.jsonl") == []
