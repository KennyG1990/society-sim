"""A mod supplies opportunities. The selector sees no species-specific code."""
import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection

EMPTY = dict(version=1, world="garden", provides=[], enable=[])
ACTIVE = EMPTY | dict(provides=["actorIds", "opportunities", "actionOutcomes", "witnesses"],
                      enable=["identity", "behavior", "memory"])


def introduce(game, actor, kind, tag, need, verb, resource, targets):
    game.call("bindActor", actorId=actor, hostKey="local/" + actor, kind=kind,
              tags=[tag], capabilities=["witness"])
    action = dict(actionId=verb, version=1, requiredTag=tag, resourceId=resource,
                  units=1, duration=2, retryDelay=4, effects=[dict(needId=need, delta=30)])
    # The adapter can generate these definitions on first encounter.
    ask = game.call("defineAction", **action)
    for name in ask["missingNeeds"]:
        game.call("defineNeed", needId=name, capacity=100, decay=1)
    for name in ask["missingResources"]:
        game.call("defineResource", resourceId=name, capacity=8)
    game.call("defineAction", **action)
    game.call("addNeed", actorId=actor, needId=need, level=25)
    for target in targets:
        game.call("supplyTarget", targetId=target, resourceId=resource, revision=1, units=1)
    return action


def receipt(choice, success):
    return dict(actorId=choice["actorId"], intentId=choice["intent"]["intentId"],
                tick=choice["intent"]["dueTick"], success=success)


def run(dotnet="dotnet"):
    with TemporaryDirectory() as tmp:
        path = Path(tmp) / "world.json"
        args = path, Path(tmp) / "world.sim", dotnet
        path.write_text(json.dumps(EMPTY))
        with GameConnection(*args) as game:
            game.call("configure", **ACTIVE)
            introduce(game, "a", "butterfly", "siphon", "energy", "sip", "nectar", ["east", "west"])
            introduce(game, "b", "worm", "absorb", "moisture", "soak", "dew", ["moss"])
            visible = [dict(targetId="west", cost=9), dict(targetId="east", cost=2), dict(targetId="moss")]
            choices = [game.call("chooseAction", actorId=actor, turn=1, tick=1, contextId="path-1", opportunities=visible)
                       for actor in ("a", "b")]
            game.call("save")
        path.write_text(json.dumps(ACTIVE))
        with GameConnection(*args) as game:
            # A real adapter obtains these results from the game. Here the eastern path closed.
            for choice, success in zip(choices, (False, True)):
                game.call("resolveAction", **receipt(choice, success))
            # Same targets and costs. The actor still remembers the refused visit.
            retry = game.call("chooseAction", actorId="a", turn=2, tick=3, contextId="path-1", opportunities=visible)
            game.call("resolveAction", **receipt(retry, True))
            game.call("save")
            return {"visits": [[c["actorId"], c["intent"]["actionId"], c["intent"]["targetId"]]
                               for c in [*choices, retry]],
                    "stocks": {t: game.call("behaviorStatus", targetId=t)["stock"]["units"]
                               for t in ("east", "west", "moss")},
                    "memories": {a: [e["text"] for e in game.call("recall", actorId=a)] for a in ("a", "b")}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    print(json.dumps(run(parser.parse_args().dotnet), indent=2))
