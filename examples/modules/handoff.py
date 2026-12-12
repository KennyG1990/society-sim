"""One in-flight action, two host timelines, one durable physical effect per successful step."""
import argparse
import json
from pathlib import Path
import sqlite3
from tempfile import TemporaryDirectory

from autonomy import MANIFEST, add_actor, site
from client import GameConnection
from paired_save import archive_pair, durable_receipt


def switch(game, actor, executor, *, unexecuted=False):
    current = game.call("executionStatus", actorId=actor)
    if current["executor"] == executor:
        return current
    game.call("setExecutor", sessionId=current["sessionId"], actorId=actor, executor=executor,
              revision=current["revision"] + 1, turns=current["turns"], batch=current["batch"],
              token=current.get("step", {}).get("token"), unexecuted=unexecuted)
    return game.call("executionStatus", actorId=actor)


def respond(current, success):
    return dict(actorId=current["actorId"], sessionId=current["sessionId"], revision=current["revision"],
                token=current["step"]["token"], success=success)


def apply_once(path, timeline, current, accepted):
    # In this tiny host, inserting the row IS the physical change (one marker in the scene).
    # A real adapter needs an atomic game write or an equally reliable effect query.
    if current["executor"] != "host" or not current["waiting"]:
        raise ValueError("No physical decision due")
    key = (timeline, current["actorId"], current["step"]["token"])
    db = sqlite3.connect(path)
    try:
        with db:
            db.execute("CREATE TABLE IF NOT EXISTS marker (timeline TEXT, actor TEXT, token TEXT, "
                       "placed INTEGER NOT NULL, PRIMARY KEY(timeline, actor, token))")
            db.execute("INSERT OR IGNORE INTO marker VALUES(?,?,?,?)", (*key, int(accepted)))
            result = db.execute("SELECT placed FROM marker WHERE timeline=? AND actor=? AND token=?", key).fetchone()
            total = db.execute("SELECT SUM(placed) FROM marker WHERE timeline=?", (timeline,)).fetchone()
        return bool(result[0]), total[0]
    finally:
        db.close()


def lookup(path, timeline, current):
    """A missing journal or unknown outcome must never create a decision."""
    if current["executor"] != "host" or not current["waiting"]:
        raise ValueError("No physical decision due")
    try:
        db = sqlite3.connect(path.resolve().as_uri() + "?mode=ro", uri=True)
        try:
            key = timeline, current["actorId"], current["step"]["token"]
            row = db.execute("SELECT placed FROM marker WHERE timeline=? AND actor=? AND token=?", key).fetchone()
            if row is None or row[0] not in (0, 1):
                raise RuntimeError("No confirmed physical outcome. Keep the step pending.")
            count = db.execute("SELECT SUM(placed) FROM marker WHERE timeline=?", (timeline,)).fetchone()
            return bool(row[0]), count[0]
        finally:
            db.close()
    except sqlite3.Error as error:
        raise RuntimeError("Journal unavailable. Keep the step pending.") from error


def run(folder, dotnet="dotnet"):
    manifest = folder / "adapter.json"
    manifest.write_text(json.dumps(MANIFEST), encoding="utf-8")
    slot, pair = folder / "live.sim", folder / "before"
    journal = folder / "markers.db"
    with GameConnection(manifest, slot, dotnet) as game:
        game.call("defineNeed", needId="progress", capacity=100, decay=0)
        game.call("defineResource", resourceId="tile", capacity=3)
        game.call("defineAction", actionId="place", version=1, resourceId="tile", units=1, duration=2,
                  effects=[dict(needId="progress", delta=100)])
        game.call("supplyTarget", targetId="yard", resourceId="tile", revision=1, units=3)
        game.call("setupAutonomy", execution="mixed", sites=[site("nest", targets=["yard"])])
        add_actor(game, "maker", "builder", "progress", 0)
        session = game.call("executionStatus")["sessionId"]
        game.call("advanceAutonomy", until=1, budget=8, batch=1, sessionId=session)
        held = switch(game, "maker", "host")
        game.call("advanceAutonomy", until=3, budget=8, batch=2, sessionId=session)
        due = game.call("executionStatus", actorId="maker")
        if not due["waiting"] or due["step"] != held["step"]:
            raise RuntimeError("The original job was lost")
        ticket = game.call("beginSave")["ticket"]
        archive_pair(pair, slot, dict(timeline="first", actor="maker", token=due["step"]["token"]),
                     durable_receipt(game, ticket))
        apply_once(journal, "first", due, True)
        # Disconnect after committing the marker and before reporting the result.
        discarded = respond(due, True)

    boundary = json.loads((pair / "pair.json").read_text(encoding="utf-8"))
    original = boundary["host"]
    results = []
    # Reopen twice without updating the pair, then deliberately branch at the same save.
    for timeline in [original["timeline"], original["timeline"], "alternate"]:
        with GameConnection(manifest, pair / "world.sim", dotnet, boundary["payloadSha256"]) as game:
            try:
                game.call("respondExecution", **discarded)
            except ValueError:
                pass
            else:
                raise RuntimeError("The discarded session still controls this actor")
            live = game.call("executionStatus", actorId=original["actor"])
            if live["step"]["token"] != original["token"]:
                raise RuntimeError("Wrong host boundary")
            if timeline == original["timeline"]:
                placed, count = lookup(journal, timeline, live)
            else:
                # Only a deliberate branch from before execution may make a new decision.
                placed, count = apply_once(journal, timeline, live, False)
            event = game.call("respondExecution", **respond(live, placed))
            switch(game, "maker", "sim")
            stock = game.call("behaviorStatus", targetId="yard")["stock"]
            expected = int(timeline == "first")
            if (count, stock["units"], stock["reserved"]) != (expected, 3 - expected, 0):
                raise RuntimeError("Unbalanced physical markers or units")
            results.append(dict(timeline=timeline, outcome=event["kind"], markers=count, stock=stock["units"]))
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    with TemporaryDirectory() as tmp:
        print(json.dumps(run(Path(tmp), parser.parse_args().dotnet), indent=2))
