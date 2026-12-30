"""The guide for relations that change with time says what the engine does, over the same JSON lines that a host sends (#441)."""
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
    with client(config, slot) as game:
        given = [(line["op"], game.call(line["op"], **line["data"])) for line in lines]
        assert [reply for op, reply in given if op == "socialStatus"] == answers and len(answers) == 2, "\n".join(json.dumps(reply) for op, reply in given if op == "socialStatus")
        assert given[5] == ("recordTogether", {"counted": 1}), given[5]
        game.call("save")
        saved = slot.read_bytes()
        assert game.call("socialStatus", **ask) == answers[-1]
        game.call("save")
        assert slot.read_bytes() == saved, "A question changed the save"
    with client(config, slot) as game:
        assert game.call("socialStatus", **ask) == answers[-1], "Opening changed what they think of each other"
        assert "reasons" not in game.call("socialStatus", actorId="ada")["relationships"][0]
        rules = next(line["data"] for line in lines if line["op"] == "setRelationRules")
        assert game.call("setRelationRules", **rules) == {"applied": False}


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        social = next(m for m in json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))["modules"] if m["id"] == "social")
        assert social["relationsVersion"] == 1 and all(op in social["operations"] for op in ("setRelationRules", "recordTogether"))
        check_example(root, GameConnection, (root / "starter/relations.md").read_text(encoding="utf-8"))
    print("PASS: relations change with time (#441)")


if __name__ == "__main__":
    main()
