"""The guide for the goals of a group says what the engine does, over the same JSON lines that a host sends (#470)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

OPS = ("defineLadder", "planCapabilities")
MODULES = {"version": 1, "world": "example", "provides": ["actorIds", "opportunities", "actionOutcomes"]}


def blocks(guide, kind):
    return [[json.loads(line) for line in text.strip().splitlines()] for text in re.findall(rf"```{kind}\n(.*?)```", guide, re.S)]


def check_example(root, client, guide):
    """Every line of the example, and exactly the answers that the guide prints. They're the same after reopening, and no question changes the save."""
    config = root / "example.json"
    config.write_text(json.dumps({**MODULES, "enable": ["identity", "behavior", "social", "queues"]}))
    [lines], answers = blocks(guide, "jsonl"), [answer for [answer] in blocks(guide, "json")]
    assert len(answers) == 2, answers
    slot = root / "example.sim"
    with client(config, slot) as game:
        given = [(line["op"], game.call(line["op"], **line["data"])) for line in lines]
        assert [reply for op, reply in given if op == "planCapabilities"] == answers, given
        game.call("save")
        saved = slot.read_bytes()
        assert game.call("planCapabilities", **lines[-1]["data"]) == answers[-1]
        game.call("save")
        assert slot.read_bytes() == saved, "A question changed the save"
    with client(config, slot) as game:
        assert game.call("planCapabilities", **lines[-1]["data"]) == answers[-1], "reopening changed the plan"
        # Reed that they're sure of beats smelting. Before, it's only worth a look.
        bold = game.call("planCapabilities", **lines[-1]["data"], sure=30)
        assert (bold["choice"], bold["wayId"], bold["score"]) == ("sailing", "rafts", 80), bold
        assert game.call("planCapabilities", **lines[-1]["data"], sure=30, current="smelting", stay=30)["choice"] == "smelting"


def check_quiet(root, client):
    """A world without social answers from what its people saw."""
    config = root / "quiet.json"
    config.write_text(json.dumps({**MODULES, "enable": ["identity", "behavior", "queues"], "checkpointEncoding": "br2"}))
    with client(config, root / "quiet.sim") as game:
        game.call("defineNeed", needId="rest", capacity=10, decay=0)
        game.call("setupAutonomy", execution="host", sites=[dict(siteId="nest", neighbors=[], targets=[], attributes=dict(seeds=7))])
        game.call("defineCapability", eventId="c", tick=0, capabilityId="larder")
        game.call("defineLadder", capabilityId="larder", version=1, use=5, ways=[dict(wayId="carry", supplies=[dict(kind="seeds", amount=7)])])
        ask = dict(affiliationId="hill", siteId="nest")
        assert "choice" not in game.call("planCapabilities", **ask), "nobody is there"
        game.call("bindActor", actorId="ant", hostKey="ant", kind="ant", affiliations=["hill"])
        game.call("addNeed", actorId="ant", needId="rest", level=10)
        game.call("enrollActor", actorId="ant", home="nest")
        game.call("advanceAutonomy", until=1, budget=8, batch=1)
        assert game.call("planCapabilities", **ask)["choice"] == "larder"


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["capabilityLadderVersion"] == 1 and all(op in behavior["operations"] for op in OPS)
        check_example(root, GameConnection, (root / "starter/group-goals.md").read_text(encoding="utf-8"))
        check_quiet(root, GameConnection)
    print("PASS: goals of a group (#470)")


if __name__ == "__main__":
    main()
