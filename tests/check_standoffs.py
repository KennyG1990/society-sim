"""The guide for who gives way to whom says what the engine does, over the same JSON lines that a host sends (#667)."""
import json
import re
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def check_example(root, client, guide):
    """Every line of the example, and exactly the answers that the guide prints. Asking changes nothing, and opened again it's the same."""
    config, slot = root / "example.json", root / "example.sim"
    config.write_text(json.dumps({"version": 1, "world": "example", "provides": ["actorIds"], "enable": ["identity", "social"]}))
    [lines] = [[json.loads(line) for line in text.strip().splitlines()] for text in re.findall(r"```jsonl\n(.*?)```", guide, re.S)]
    answers = [json.loads(text) for text in re.findall(r"```json\n(.*?)```", guide, re.S)]
    ask = lines[-1]["data"]
    asks = ("weighStandoff", "standoffStatus")
    with client(config, slot) as game:
        given = [(line["op"], game.call(line["op"], **line["data"])) for line in lines]
        assert [reply for op, reply in given if op in asks] == answers and len(answers) == 3, "\n".join(json.dumps(reply, separators=(",", ":")) for op, reply in given if op in asks)
        assert given[5] == ("recordStandoff", {"applied": True}), given[5]
        game.call("save")
        saved = slot.read_bytes()
        assert game.call("standoffStatus", **ask) == answers[-1] and game.call("weighStandoff", **lines[4]["data"]) == answers[1]
        game.call("save")
        assert slot.read_bytes() == saved, "A question changed the save"
    with client(config, slot) as game:
        assert game.call("standoffStatus", **ask) == answers[-1] and game.call("weighStandoff", **lines[4]["data"]) == answers[1], "Opening changed who gives way to whom"
        rules = next(line["data"] for line in lines if line["op"] == "setStandoffRules")
        assert game.call("setStandoffRules", **rules) == {"applied": False}


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        social = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "social")
        assert social["standoffVersion"] == 1 and all(op in social["operations"] for op in ("setStandoffRules", "recordStandoff", "weighStandoff", "standoffStatus"))
        check_example(root, GameConnection, (root / "starter/standoffs.md").read_text(encoding="utf-8"))
    print("PASS: who gives way to whom (#667)")


if __name__ == "__main__":
    main()
