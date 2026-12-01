"""Protocol checks for writer replacement failures and recovery on the Windows starter."""
import argparse
import hashlib
import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep

from check_modules import GameConnection, rejected, require, checkpoint
from paired_save import durable_receipt


def run(dotnet, folder):
    manifest = folder / "game.json"
    manifest.write_text(json.dumps(dict(version=1, world="errors", enable=["memory"], provides=["actorIds", "witnesses"])), encoding="utf-8")
    slot = folder / "test.sim"
    with GameConnection(manifest, slot, dotnet) as game:
        game.call("registerActor", actorId="trainer")
        game.call("save")
        previous = slot.read_bytes()
        game.call("observe", eventId="met", tick=1, text="Hello", witnesses=["trainer"])
        rejected(lambda: game.call("saveStatus", ticket="never-issued"), "Unknown")
        if os.name == "nt":
            # Windows denies replacing this open target. Force the real writer's OS error.
            with slot.open("rb"):
                failed = game.call("beginSave")
                until = monotonic() + 10
                while monotonic() < until:
                    receipt = game.call("saveStatus", **failed)
                    if receipt["state"] != "writing":
                        break
                    sleep(.002)
                require(receipt["state"] == "failed" and receipt["error"] and "payloadSha256" not in receipt, "False durability on a locked slot")
            require(slot.read_bytes() == previous and not list(folder.glob("*.tmp")), "Failed save damaged old state")
        second = game.call("beginSave")
        digest = durable_receipt(game, second["ticket"])["payloadSha256"]
        require(hashlib.sha256(slot.read_bytes().split(b"\n", 1)[1][32:]).hexdigest() == digest, "Digest did not identify payload")
        if os.name == "nt":
            rejected(lambda: game.call("saveStatus", **failed), "superseded")
        require(game.call("saveStatus", **second)["payloadSha256"] == digest, "Repeated poll changed receipt")
        game.call("observe", eventId="later", tick=2, text="Goodbye", witnesses=["trainer"])
        game.call("beginSave")
        # EOF/dispose must finish the active write before it releases the slot.
    require(len(checkpoint(slot)["memory"]["events"]) == 2, "Shutdown did not drain the writer")
    with GameConnection(manifest, slot, dotnet) as resumed:
        require(len(resumed.call("recall", actorId="trainer")) == 2, "Recovery failed")
    for file, expected, error in ((slot, digest, "generation"), (slot, "malformed", "64-digit"),
                                  (folder / "missing.sim", digest, "ready")):
        rejected(lambda: GameConnection(manifest, file, dotnet, expected_sha256=expected), error)
    require(not (folder / "missing.sim").exists(), "Missing paired state silently created a new world")
    print("PASS: checkpoint status, failure recovery, content receipt, verified restore and writer drain.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        run(args.dotnet, Path(temp))
