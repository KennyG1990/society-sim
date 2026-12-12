"""Supply a small world, then give the simulation elapsed time. No scripted turn order."""
import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection

MANIFEST = dict(version=1, world="meadow", provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"],
                enable=["identity", "behavior", "memory"])


def site(name, exits=(), targets=()):
    return dict(siteId=name, neighbors=list(exits), targets=list(targets))


def add_actor(g, actor, kind, need, level, home="nest", **options):
    g.call("bindActor", actorId=actor, hostKey="world/" + actor, kind=kind, capabilities=["witness"])
    g.call("addNeed", actorId=actor, needId=need, level=level)
    g.call("enrollActor", actorId=actor, home=home, **options)


def seed(g):
    for need, resource, action in [("energy", "nectar", "sip"), ("moisture", "dew", "soak")]:
        g.call("defineNeed", needId=need, capacity=100, decay=1)
        g.call("defineResource", resourceId=resource, capacity=100)
        g.call("defineAction", actionId=action, resourceId=resource, version=1, units=1, duration=1,
               effects=[dict(needId=need, delta=45)])
    for target, resource, units in [("flower", "nectar", 7), ("grove", "nectar", 20), ("moss", "dew", 9)]:
        g.call("supplyTarget", targetId=target, resourceId=resource, units=units, revision=1)
    g.call("setupAutonomy", sites=[site("nest", ["bank"]), site("bank", ["nest", "hill"], ["flower", "moss"]),
                                   site("hill", ["bank"], ["grove"])],
           trials=[dict(resourceId="nectar", resistance=146, leverage=2)])
    add_actor(g, "scout", "butterfly", "energy", 60)
    add_actor(g, "worm", "worm", "moisture", 60)


def advance(g, until, budget=64):
    batch = g.call("autonomyStatus")["batch"]
    events = []
    while True:
        batch += 1
        result = g.call("advanceAutonomy", batch=batch, until=until, budget=budget)
        events.extend(result["events"])
        if result["caughtUp"] or any(e["kind"] == "awaiting" for e in result["events"]):
            return events


def run(dotnet="dotnet"):
    with TemporaryDirectory() as tmp:
        manifest = Path(tmp) / "garden.json"
        manifest.write_text(json.dumps(MANIFEST))
        args = manifest, Path(tmp) / "garden.sim", dotnet
        with GameConnection(*args) as g:
            seed(g)
            first = advance(g, 8)
            g.call("save")
        with GameConnection(*args) as g:
            add_actor(g, "newcomer", "butterfly", "energy", 60)
            later = advance(g, 36)
            g.call("save")
            return dict(trials=[(e["actorId"], e["step"]["setting"], e["kind"]) for e in first + later
                                if e["kind"] in ("tooLow", "tooHigh", "completed") and "setting" in e["step"]],
                        lessons=g.call("autonomyStatus", actorId="newcomer")["actor"]["techniques"],
                        arrivals=[(e["tick"], e["actorId"], e["siteId"]) for e in first + later if e["kind"] == "arrived"],
                        stock={t: g.call("behaviorStatus", targetId=t)["stock"]["units"]
                               for t in ("flower", "grove", "moss")})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    print(json.dumps(run(parser.parse_args().dotnet), indent=2))
