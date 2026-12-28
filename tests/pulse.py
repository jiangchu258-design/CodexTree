"""Exercise task state transitions offline using a synthetic session."""
import json
import sys
import tempfile
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from activity import Activity


def run(home):
    sessions = home / "sessions"
    sessions.mkdir()
    path = sessions / "rollout-test.jsonl"

    def append(kind, record="event_msg", **fields):
        event = {"type": record, "payload": {"type": kind, **fields}}
        with path.open("a", encoding="utf-8") as stream:
            print(json.dumps(event), file=stream)

    activity = Activity(home)

    def bind(status="notLoaded"):
        activity.bind({"test": (status, path)})

    started = int(time.time()) - 128
    append("task_started", started_at=started)
    append("function_call_output", "response_item", output="." * 3000000)
    bind()
    assert activity.snapshot() == ["test"]
    assert not activity.finished and activity.started["test"] == started

    append("function_call", "response_item", name="request_user_input_async", call_id="demo")
    append("function_call_output", "response_item", call_id="demo", output='{"accepted":true}')
    activity.snapshot()
    assert activity.waiting == {"test": "reply"}
    append("message", "response_item", role="user",
           content="<send_user_message_question_reply>demo</send_user_message_question_reply>")
    activity.snapshot()
    assert not activity.waiting
    append("exec_approval_request", call_id="run")
    activity.snapshot()
    assert activity.waiting == {"test": "approval"}
    append("exec_command_end", call_id="run")
    activity.snapshot()
    assert not activity.waiting

    for flag, kind in [("waitingOnApproval", "approval"), ("waitingOnUserInput", "reply")]:
        bind({"type": "active", "activeFlags": [flag]})
        activity.snapshot()
        assert activity.waiting.get("test") == kind

    bind()
    append("task_complete")
    assert activity.snapshot() == [] and activity.finished == ["test"]
    activity.snapshot()
    assert not activity.finished
    for end in ("turn_aborted", "task_failed"):
        append("task_started", started_at=started)
        assert activity.snapshot() == ["test"]
        append(end)
        assert activity.snapshot() == [] and not activity.finished

    restarted = Activity(home)
    restarted.bind({"test": ("notLoaded", path)})
    restarted.snapshot()
    assert not restarted.finished


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder:
        run(Path(folder))
    print("PASS duration, async reply, approval, native flags, completion, abort, failure and restart")
