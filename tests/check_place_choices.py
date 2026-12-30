"""The guide for choosing a place says what the engine does, over the same JSON lines that a host sends (#471)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

OPS = ("defineRubric", "setCharacter", "reportHome", "characterStatus", "choosePlace", "knownRelations")


def blocks(guide, kind):
    return [[json.loads(line) for line in text.strip().splitlines()] for text in re.findall(rf"```{kind}\n(.*?)```", guide, re.S)]


def check_example(root, client, guide):
    """Every line of the example, and exactly the answers that the guide prints."""
    config = root / "example.json"
    config.write_text(json.dumps({"version": 1, "world": "example", "provides": ["actorIds", "opportunities", "actionOutcomes"],
                                  "enable": ["identity", "behavior", "social"]}))
    [lines, *_], [answers, _, [enough]] = blocks(guide, "jsonl"), blocks(guide, "json")
    with client(config, root / "example.sim") as game:
        given = [(line["op"], game.call(line["op"], **line["data"])) for line in lines]
        assert [reply for op, reply in given if op == "choosePlace"] == answers, given
        # The block about patience is part of a rubric.
        rubric = next(line["data"] for line in lines if line["op"] == "defineRubric")
        assert game.call("defineRubric", **{**rubric, "version": 2, "enough": enough})["applied"]
        ask = lines[-1]["data"]
        assert game.call("choosePlace", **ask)["mark"] == 500 + (2000 - 500) * 50 // 100
        assert game.call("choosePlace", **ask, urgency=100)["mark"] == 500
        assert game.call("choosePlace", **ask, explain=True)["places"], "explain lists the places"


def check_relations(root, client, guide):
    """The examples about how places relate: what can be seen and heard from where, and two people who choose by it."""
    config = root / "relations.json"
    config.write_text(json.dumps({"version": 1, "world": "relations", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior"]}))
    [_, relate, rubrics, *_], [_, [option], _] = blocks(guide, "jsonl"), blocks(guide, "json")
    for _ in range(2):
        with client(config, root / "relations.sim") as game:
            if not game.call("behaviorStatus")["actors"]:
                game.call("defineNeed", needId="rest", capacity=100, decay=1)
                game.call("setupAutonomy", sites=[dict(siteId=site, neighbors=[n for n in ("forge", "hill", "lot-b", "road") if n != site], targets=[]) for site in ("forge", "hill", "lot-b", "road")])
                game.call("bindActor", actorId="ada", hostKey="ada", kind="person")
                game.call("addNeed", actorId="ada", needId="rest", level=100)
                game.call("enrollActor", actorId="ada", home="hill")
                for line in relate + rubrics:
                    game.call(line["op"], **line["data"])
                game.call("reviseHabitat", revision=3, kind="tag", siteId="hill", other="workshop")
            known = game.call("knownRelations", **relate[-1]["data"])
            assert known == {"actorId": "ada", "tick": 0, "relations": [{"from": "hill", "to": "road", "relation": "sees", "value": 800, "tick": 0}]}, known
            watch = game.call("choosePlace", actorId="ada", rubricId="watch", explain=True)
            assert watch["choice"] == "hill" and watch["score"] == 2400 and watch["reasons"] == [{"kind": "relationTo", "id": "sees", "points": 2400, "other": "road"}], watch
            # She has never been to the forge, so she can't know that it's a workshop. The hill is one, for once.
            assert game.call("choosePlace", actorId="ada", rubricId="sleep", options=[option])["score"] == 0
            loud = json.loads(json.dumps(option).replace("forge", "hill"))
            assert game.call("choosePlace", actorId="ada", rubricId="sleep", options=[loud])["blocker"] == "limits"
            game.call("save")


def check_map(root, client):
    """Attributes on a map: given at the start, changed later, and known only from a visit."""
    config = root / "map.json"
    config.write_text(json.dumps({"version": 1, "world": "map", "provides": ["actorIds", "opportunities", "actionOutcomes"],
                                  "enable": ["identity", "behavior"], "checkpointEncoding": "br2"}))
    for _ in range(2):
        with client(config, root / "map.sim") as game:
            if not game.call("behaviorStatus")["actors"]:
                game.call("defineNeed", needId="rest", capacity=100, decay=1)
                game.call("setupAutonomy", sites=[dict(siteId="pier", neighbors=["cove"], targets=[], attributes=dict(depth=4)),
                                                  dict(siteId="cove", neighbors=["pier"], targets=[], attributes=dict(depth=9))])
                game.call("bindActor", actorId="cap", hostKey="cap", kind="captain")
                game.call("addNeed", actorId="cap", needId="rest", level=10)
                game.call("enrollActor", actorId="cap", home="pier")
                game.call("defineRubric", rubricId="berth", version=1, weights=[dict(attribute="depth", points=1)])
                assert game.call("choosePlace", actorId="cap", rubricId="berth")["known"] == 1, "at first they only see where they are"
                for tick in range(1, 6):
                    game.call("advanceAutonomy", until=tick, budget=8, batch=tick)
                there = game.call("autonomyStatus", actorId="cap")["actor"]["place"]
                away = "cove" if there == "pier" else "pier"
                game.call("reviseHabitat", revision=1, kind="measure", siteId=away, other="depth", value=50)
                game.call("reviseHabitat", revision=2, kind="unmeasure", siteId=there, other="depth")
                game.call("setCharacter", actorId="cap", revision=1, likings={"calm": 20}, upbringing=dict(until=100, weight=2, settle=10))
                assert game.call("reportHome", actorId="cap", revision=1, tick=5, siteId="cove", kinds=["open"])["applied"]
            answer = game.call("choosePlace", actorId="cap", rubricId="berth")
            assert (answer["choice"], answer["score"], answer["known"]) == ("cove", 9, 2), answer
            assert game.call("characterStatus", actorId="cap") == {"actorId": "cap", "tick": 5, "revision": 1, "leanings": {}, "likings": {"calm": 20, "open": 0},
                                                                   "home": {"actorId": "cap", "revision": 1, "tick": 5, "siteId": "cove", "kinds": ["open"]}}
            game.call("save")


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["placeChoiceVersion"] == 1 and behavior["placeRelationVersion"] == 1 and all(op in behavior["operations"] for op in OPS)
        guide = (root / "starter/place-choices.md").read_text(encoding="utf-8")
        check_example(root, GameConnection, guide)
        check_relations(root, GameConnection, guide)
        check_map(root, GameConnection)
    print("PASS: place choices (#471)")


if __name__ == "__main__":
    main()
