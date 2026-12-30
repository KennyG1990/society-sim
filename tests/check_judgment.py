"""The guide for how people choose says what the engine does, over the same JSON lines that a host sends (#763)."""
import json
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

MEALS = {"stew": 30, "fish": 28, "bread": 26}


def took(game, first, level=50):
    """What sixty people take who have never eaten, all with the same level."""
    if first == 0:
        game.call("defineNeed", needId="food", capacity=100, decay=0)
        for meal, gives in MEALS.items():
            game.call("defineResource", resourceId=meal, capacity=1_000)
            game.call("defineAction", actionId=meal, version=1, resourceId=meal, units=1, duration=2, effects=[dict(needId="food", delta=gives)])
            game.call("supplyTarget", targetId=meal, resourceId=meal, units=900, revision=1)
    answers = Counter()
    for i in range(first, first + 60):
        who = f"p{i}"
        game.call("bindActor", actorId=who, hostKey=who, kind="person")
        game.call("addNeed", actorId=who, needId="food", level=level)
        answers[game.call("chooseAction", actorId=who, turn=1, tick=0, opportunities=[dict(targetId=meal) for meal in MEALS])["intent"]["actionId"]] += 1
    return answers


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["judgmentVersion"] == 1
        exact = json.loads(re.search(r"```json\n(.*?)```", (root / "starter/judgment.md").read_text(encoding="utf-8"), re.S)[1])

        def manifest(judgment):
            path = root / "manifest.json"
            path.write_text(json.dumps({**{k: v for k, v in exact.items() if k != "judgment"}, **({"judgment": judgment} if judgment else {})}))
            return path

        # A new world has people with an eye of their own. With half of it left, something may be worth 7.5 % less: that's the fish, but not the bread.
        with GameConnection(manifest(None), root / "own.sim") as game:
            answers = took(game, 0)
            assert set(answers) == {"stew", "fish"} and min(answers.values()) > 10, answers
            assert took(game, 60, level=0) == {"stew": 60}, "with nothing left they aren't picky"
            game.call("save")
        # The example in the guide: everybody weighs everything alike, and that stays with the save until a game changes it.
        assert exact["judgment"] == "exact"
        for first, judgment in enumerate(("exact", None, "own", None, "exact")):
            with GameConnection(manifest(judgment), root / "exact.sim") as game:
                answers = took(game, first * 60)
                assert (len(answers) == 1) == (first in (0, 1, 4)), (first, answers)
                game.call("save")
        checked = subprocess.run([dotnet, CLI, "check-config", manifest("wise")], capture_output=True, text=True, encoding="utf-8")
        assert checked.returncode == 2 and [p["code"] for p in json.loads(checked.stdout)["problems"]] == ["unsupportedJudgment"], checked.stdout
    # Everything that waits for somebody's threshold has to ask for the one of this person and this need. It's easy to forget in a new place, and hardly anybody would notice.
    source = Path(__file__).resolve().parents[1] / "src" / "SocietySim" / "Hosting"
    uses = {file.name: len(re.findall(r"\bThreshold\b", file.read_text(encoding="utf-8-sig"))) for file in source.glob("*.cs")}
    # The rule itself, where it's declared, where it's checked when somebody is enrolled, and two files with other thresholds.
    direct = {name: n for name, n in uses.items() if n > {"Autonomy.cs": 1, "AutonomyTypes.cs": 1, "CommandChains.cs": 99, "CoalitionsAndNorms.cs": 1, "Outlook.cs": 1}.get(name, 0)}
    assert not direct, f"Use Bothers instead of the threshold itself: {direct}"
    print("PASS: how people choose (#763)")


if __name__ == "__main__":
    main()
