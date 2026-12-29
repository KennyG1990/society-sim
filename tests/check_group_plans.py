"""The guide for what a group lacks says what the engine does, over the same JSON lines that a host sends (#309)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

OPS = ("setGroupPlan", "offerProject", "reportProject", "groupPlanStatus")


def blocks(guide, kind):
    return [[json.loads(line) for line in text.strip().splitlines()] for text in re.findall(rf"```{kind}\n(.*?)```", guide, re.S)]


def check_example(root, client, guide):
    """Every line of the example, and exactly the answers that the guide prints. Asking changes nothing, and opened again it's the same."""
    config = root / "example.json"
    config.write_text(json.dumps({"version": 1, "world": "example", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior"]}))
    [lines, later], [*answers, working] = blocks(guide, "jsonl"), [answer for [answer] in blocks(guide, "json")]
    assert len(answers) == 2, answers
    ask, slot = lines[-1]["data"], root / "example.sim"
    with client(config, slot) as game:
        given = [(line["op"], game.call(line["op"], **line["data"])) for line in lines]
        assert [reply for op, reply in given if op == "groupPlanStatus"] == answers, given
        game.call("save")
        saved = slot.read_bytes()
        assert game.call("groupPlanStatus", **ask) == answers[-1]
        game.call("save")
        assert slot.read_bytes() == saved, "A question changed the save"
    # The second half of the example goes on with a copy: they do the work by themselves.
    copy = root / "working.sim"
    copy.write_bytes(slot.read_bytes())
    with client(config, copy) as game:
        given = {line["op"]: game.call(line["op"], **line["data"]) for line in later}
        assert given["groupPlanStatus"] == working, given["groupPlanStatus"]
        shares = [e["actorId"] for e in given["advanceAutonomy"]["events"] if e["kind"] == "completed" and e["step"].get("actionId") == "raise"]
        assert set(shares) == {"ada", "bob"} and len(shares) == 4, shares
        goals = game.call("autonomyStatus", actorId="ada")["actor"]["goals"]
        assert [g["rule"]["projectId"] for g in goals] == ["more-places"], goals
    with client(config, slot) as game:
        assert game.call("groupPlanStatus", **ask) == answers[-1], "Opening changed the plan"
        # Two meals are safe, but not enough yet.
        game.call("reviseHabitat", revision=2, kind="measure", siteId="camp", other="meals", value=2)
        assert game.call("groupPlanStatus", **ask)["choice"] == "gather"
        game.call("reviseHabitat", revision=3, kind="measure", siteId="camp", other="meals", value=6)
        assert game.call("groupPlanStatus", **ask)["choice"] == "more-places"
        report = dict(affiliationId="north", projectId="more-places", revision=1, tick=10, outcome="failed", reason="ground")
        assert game.call("reportProject", **report)["applied"] and not game.call("reportProject", **report)["applied"]
        answer = game.call("groupPlanStatus", **ask)
        assert "choice" not in answer and answer["projects"][1] == dict(projectId="more-places", revision=1, state="failed", score=16, reason="ground", losses=1), answer


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["groupPlanVersion"] == 2 and all(op in behavior["operations"] for op in OPS)
        check_example(root, GameConnection, (root / "starter/group-plans.md").read_text(encoding="utf-8"))
    print("PASS: what a group lacks (#309)")


if __name__ == "__main__":
    main()
