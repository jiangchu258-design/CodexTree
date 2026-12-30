"""Synthetic status regressions. No Codex account or real history required."""
import json
import os
from pathlib import Path
import sqlite3
import sys
import tempfile
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from activity import Activity


def run(home):
    sessions = home / "sessions"
    sessions.mkdir()
    now = int(time.time())
    stale = now - 17000
    path = sessions / "rollout-test.jsonl"
    def log(kind, extra=None):
        event = {"timestamp": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(now)),
                 "type": "event_msg", "payload": {"type": kind, **(extra or {})}}
        with path.open("a", encoding="utf-8") as f:
            print(json.dumps(event), file=f)
        os.utime(path, (stale, stale))

    a = Activity(home)
    a.bind({"test": ("notLoaded", path)})
    log("task_started", {"started_at": now - 58})
    assert a.snapshot() == ["test"] and a.started["test"] == now - 58
    log("exec_approval_request", {"call_id": "run"})
    a.snapshot()
    assert a.waiting == {"test": "approval"}
    log("task_complete")
    assert not a.snapshot() and a.finished == ["test"] and not a.waiting
    assert not a.snapshot() and not a.finished
    print("PASS unchanged Windows mtime, waiting, completion exactly once")

    db = sqlite3.connect(home / "thread_history_1.sqlite")
    db.execute("create table thread_turns(thread_id,rollout_ordinal,status,started_at,completed_at)")
    def turn(seq, status, start):
        db.execute("insert into thread_turns values(?,?,?,?,?)",
                   ("test", seq, status, start, None if status == "inProgress" else now))
        db.commit()

    turn(1, "inProgress", now - 88)
    turn(2, "completed", now - 58)
    a = Activity(home)
    a.bind({"test": ("notLoaded", None)})
    assert not a.snapshot() and not a.finished
    turn(3, "inProgress", now - 33)
    assert a.snapshot() == ["test"] and a.busy_for_archive()
    assert a.started["test"] == now - 33
    turn(4, "interrupted", now - 33)
    assert not a.snapshot() and not a.finished and not a.busy_for_archive()
    turn(5, "inProgress", now - 30)
    assert a.snapshot() == ["test"]
    turn(6, "completed", now - 30)
    assert not a.snapshot() and a.finished == ["test"]
    assert not a.snapshot() and not a.finished
    print("PASS missing log, latest turn only, archive guard, interruption and startup")

    a.bind({"test": ("notLoaded", path)})
    log("task_started", {"started_at": now - 16})
    turn(7, "inProgress", now - 16)
    assert a.snapshot() == ["test"]
    turn(8, "completed", now - 16)
    assert not a.snapshot() and a.finished == ["test"]
    log("task_complete")
    assert not a.snapshot() and not a.finished
    turn(9, "inProgress", now - 10)
    log("task_started", {"started_at": now - 10})
    assert a.snapshot() == ["test"]
    log("task_complete")
    assert not a.snapshot() and a.finished == ["test"]
    turn(10, "completed", now - 10)
    assert not a.snapshot() and not a.finished
    print("PASS log leads or trails index, no duplicate reminders")
    db.execute("drop table thread_turns")
    db.commit()
    db.close()
    log("task_started", {"started_at": now - 1})
    assert a.snapshot() == ["test"]
    log("task_failed")
    assert not a.snapshot() and not a.finished
    print("PASS incompatible local index, log fallback, no false completion")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        run(Path(folder))
