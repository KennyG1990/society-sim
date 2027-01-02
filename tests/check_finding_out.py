"""The guide for creatures that find out what's good for them says what the engine does, over the same JSON lines that a host sends (#770)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

MANIFEST = {"version": 1, "world": "meadow", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior"]}


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        behavior = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "behavior")
        assert behavior["findingOutVersion"] == 1
        example, shown, liking = re.findall(r"```json\n(.*?)```", (root / "starter/finding-out.md").read_text(encoding="utf-8"), re.S)
        manifest = root / "manifest.json"
        manifest.write_text(json.dumps(MANIFEST))

        def play(slot, lines):
            """Plays the lines of the guide and returns the last answer."""
            with GameConnection(manifest, root / slot) as game:
                for line in lines:
                    answer = game.call(line["op"], **line["data"])
                game.call("save")
            return answer

        lines = [json.loads(line) for line in example.splitlines()]
        found = {f["actionId"]: f for f in play("example.sim", lines)["actor"]["findings"]}
        shown = json.loads("{" + shown + "}")["findings"]
        assert all(found[f["actionId"]] == f for f in shown), (shown, found)
        assert found["tasteSunflower"]["effects"] == [{"needId": "food", "delta": 40}] and found["tasteSunflower"]["times"] > 1, found
        # The liking in the guide belongs to the same world. One more thing that's yellow, and one that isn't: they begin with the yellow one.
        liking = json.loads(liking)
        new = [("violet", ["violet", "cup"], 1), ("daffodil", ["yellow", "cup"], 1)]
        more = [liking]
        for kind, looks, _ in new:
            more += [
                {"op": "defineResource", "data": {"resourceId": kind, "capacity": 1000, "looks": looks}},
                {"op": "defineAction", "data": {"actionId": f"taste-{kind}", "version": 1, "resourceId": kind, "units": 1, "duration": 1, "effects": []}},
                {"op": "supplyTarget", "data": {"targetId": f"{kind}1", "resourceId": kind, "units": 900, "revision": 1}}]
        assert play("example.sim", more)["applied"]
        # Before anything is tried, a liking decides where they begin, and somebody who knows everything goes straight for what feeds them.
        for learns, likes, first in ((True, "yellow", {"tasteLily", "tasteSunflower"}), (True, "grey", {"tasteStone"}), (False, "grey", {"tasteSunflower"})):
            start = json.loads(json.dumps(lines[:-2]))
            start[-1]["data"]["learns"] = learns
            start += [{"op": "setInclination", "data": {**liking["data"], "family": likes, "tick": 0}}, {"op": "advanceAutonomy", "data": {"until": 1, "budget": 256, "batch": 1}}]
            did = [e["step"]["actionId"] for e in play(f"{learns}-{likes}.sim", start)["events"] if e.get("step", {}).get("actionId")]
            assert did[0] in first, (learns, likes, did)
        with GameConnection(manifest, root / "wrong.sim") as game:
            try:
                game.call("defineResource", resourceId="rose", capacity=5, looks=["red", "red"])
                raise AssertionError("the same look twice")
            except ValueError as e:
                assert "twice" in str(e), e
    print("PASS: creatures find out what's good for them (#770)")


if __name__ == "__main__":
    main()
