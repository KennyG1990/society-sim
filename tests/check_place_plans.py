"""The guide for planning places together says what the engine does, over the same JSON lines that a host sends (#742)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def blocks(guide, kind):
    return [[json.loads(line) for line in text.strip().splitlines()] for text in re.findall(rf"```{kind}\n(.*?)```", guide, re.S)]


def check_example(root, client, guide):
    """Every line of the example, exactly the answer that the guide prints, and what it says about building step by step."""
    config = root / "plans.json"
    config.write_text(json.dumps({"version": 1, "world": "plans", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior"]}))
    [lines], [[answer]] = blocks(guide, "jsonl"), blocks(guide, "json")
    with client(config, root / "plans.sim") as game:
        given = [game.call(line["op"], **line["data"]) for line in lines]
        assert given[-1] == answer, given[-1]
        ask = lines[-1]["data"]
        explained = game.call("planPlaces", **ask, explain=True)["things"]
        assert explained[1]["parts"] == [{"kind": "wayKind", "id": "well", "points": -10, "other": "p3"}], explained
        # One home and the well are there already. The rest goes where the plan had it, and there's no room for another two homes.
        stands = [{"thingId": "home", "optionId": "p2"}, {"thingId": "well", "optionId": "p3"}]
        things = [{**t, "count": n, "later": later} for t, n, later in zip(ask["things"], (1, 1, 0), (0, 1, 0))]
        rest = game.call("planPlaces", **{**ask, "things": things, "stands": stands})
        assert [(t["thingId"], t.get("optionId")) for t in rest["things"]] == [("forge", "p6"), ("home", "p4"), ("home", "p1")] and rest["score"] == answer["score"], rest
        things[1]["count"] = 3
        full = game.call("planPlaces", **{**ask, "things": things, "stands": stands})["things"]
        assert [t.get("blocker") for t in full if "optionId" not in t], full


def check_ways(root, client, guide):
    """The rubric about ways in the guide for choosing a place."""
    config = root / "ways.json"
    config.write_text(json.dumps({"version": 1, "world": "ways", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior"]}))
    rubric = next(line for block in blocks(guide, "jsonl") for line in block if line["data"].get("rubricId") == "near")
    with client(config, root / "ways.sim") as game:
        game.call("bindActor", actorId="ada", hostKey="ada", kind="person")
        game.call(rubric["op"], **rubric["data"])
        options = [{"optionId": "a", "ways": [{"other": "well", "ticks": 3}, {"other": "pit", "ticks": 4}]}, {"optionId": "b", "ways": [{"other": "a", "ticks": 2}]}, {"optionId": "far"},
                   {"optionId": "well", "kinds": ["well"]}, {"optionId": "pit", "kinds": ["smelly"]}]
        answer = game.call("choosePlace", actorId="ada", rubricId="near", options=options, explain=True)
        # At a itself it smells, there's no way from far, and the well isn't its own neighbour. Neither is the pit, so it would do. She has no friends, and that counts the same everywhere.
        assert (answer["choice"], answer["score"], answer["known"], answer["allowed"]) == ("b", -10 * 5 - 2 * 1000, 5, 2), answer
        assert sorted(p.get("siteId") or p.get("optionId") or p["id"] for p in answer["places"]) == ["b", "pit"], answer["places"]


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["placePlanVersion"] == 1 and "planPlaces" in behavior["operations"]
        check_example(root, GameConnection, (root / "starter/place-plans.md").read_text(encoding="utf-8"))
        check_ways(root, GameConnection, (root / "starter/place-choices.md").read_text(encoding="utf-8"))
    print("PASS: places planned together (#742)")


if __name__ == "__main__":
    main()
