"""Pokémon-style memory and rewind walkthrough with synthetic game state. No ROM required."""
import argparse
import json
import os
from pathlib import Path
import shutil
from tempfile import TemporaryDirectory
from time import monotonic, sleep

from client import GameConnection

TRAINER = "town/route-1/trainer-a"
BYSTANDER = "town/route-1/trainer-b"


def durable_receipt(game, ticket):
    deadline = monotonic() + 30
    while monotonic() < deadline:
        receipt = game.call("saveStatus", ticket=ticket)
        if receipt["state"] == "durable":
            return receipt
        if receipt["state"] != "writing":
            raise RuntimeError(receipt)
        sleep(.005)
    raise TimeoutError("Keep the previous game-save pair; the writer has not confirmed this one.")


def archive_pair(folder, slot, captured_host_state, receipt):
    # This example is the sole host. It starts no other save while archiving.
    folder.mkdir()
    with slot.open("rb") as source, (folder / "world.sim").open("xb") as target:
        shutil.copyfileobj(source, target)
        target.flush()
        os.fsync(target.fileno())
    marker = dict(host=captured_host_state, payloadSha256=receipt["payloadSha256"])
    pending = folder / "pair.pending"
    with pending.open("x", encoding="utf-8") as target:
        json.dump(marker, target)
        target.flush()
        os.fsync(target.fileno())
    # A generation becomes selectable only when its complete marker appears.
    pending.rename(folder / "pair.json")


def run(dotnet, root):
    manifest = Path(__file__).with_name("memory.json")
    slot = root / "live.sim"
    early, late = root / "early", root / "late"
    with GameConnection(manifest, slot, dotnet) as game:
        for person in (TRAINER, BYSTANDER):
            game.call("registerActor", actorId=person)
        game.call("observe", eventId="met", tick=1, text="I met the visitor on Route 1.", witnesses=[TRAINER])
        # In a real adapter both captures must occur at the same game boundary.
        early_host = {"place": "route-1", "badgeCount": 0}
        ticket = game.call("beginSave")["ticket"]
        game.call("observe", eventId="badge", tick=2, text="I saw the visitor return with a badge.", witnesses=[TRAINER])
        archive_pair(early, slot, early_host, durable_receipt(game, ticket))
        late_host = {"place": "gym-exit", "badgeCount": 1}
        ticket = game.call("beginSave")["ticket"]
        archive_pair(late, slot, late_host, durable_receipt(game, ticket))

    for folder, expected in ((late, ["met", "badge"]), (early, ["met"])):
        marker = json.loads((folder / "pair.json").read_text(encoding="utf-8"))
        with GameConnection(manifest, folder / "world.sim", dotnet, expected_sha256=marker["payloadSha256"]) as game:
            recalled = [e["eventId"] for e in game.call("recall", actorId=TRAINER)]
            if recalled != expected or game.call("recall", actorId=BYSTANDER) or marker["host"]["badgeCount"] != len(expected) - 1:
                raise RuntimeError("Game state, witness or checkpoint generation changed")
            print(f"{folder.name}: badges={marker['host']['badgeCount']}, trainer={recalled}, bystander=[]")
    early_hash = json.loads((early / "pair.json").read_text(encoding="utf-8"))["payloadSha256"]
    try:
        with GameConnection(manifest, late / "world.sim", dotnet, expected_sha256=early_hash):
            raise RuntimeError("A mismatched game-save pair opened")
    except ValueError as error:
        if "expected game-save generation" not in str(error):
            raise
    print("PASS: paired rewind and wrong-generation rejection")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as directory:
        run(args.dotnet, Path(directory))
