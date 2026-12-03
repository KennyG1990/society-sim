"""Run the same small food district with three outbound road configurations."""

import argparse
import hashlib
import json
import random
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection
from workday import advance, initialize


def configure(domain, seed):
    # The seed selects the first local mealtime. All later choices belong to the engine.
    first = random.Random(seed).randint(1, 3)
    for buyer in domain["workday"]["meals"]:
        buyer["firstTick"] = first
    return first


def balances(game, domain):
    return {a["account"]: game.call("balance", accountId=a["account"])["amount"]
            for a in domain["accounts"]}


def checkpoint(slot):
    return hashlib.sha256(slot.read_bytes()).hexdigest()


def run_case(domain, manifest, directory, label, closed, seed, dotnet):
    first = configure(domain, seed)
    slot = directory / (label + ".sim")
    buyers = [m["actor"] for m in domain["workday"]["meals"]]
    with GameConnection(manifest, slot, dotnet) as game:
        initialize(game, domain)
        for actor in buyers + ["bystander"]:
            game.call("registerActor", actorId=actor)
        game.call("save")
        opening_hash = checkpoint(slot)
        for route in closed:
            game.call("setWorkRoad", route=route, open=False, revision=0)
        mid = advance(game, first + 2)
        game.call("save")
        restart = directory / (label + "-restart.sim")
        restart.write_bytes(slot.read_bytes())
        end = advance(game, 30)
        wallet = balances(game, domain)
        memories = {a: game.call("recall", actorId=a, limit=100) for a in buyers + ["bystander"]}
        game.call("save")

    with GameConnection(manifest, restart, dotnet) as resumed:
        if resumed.call("workdayStatus") != mid:
            raise AssertionError("The reopened checkpoint lost the in-flight state")
        if advance(resumed, 30, budget=1) != end:
            raise AssertionError("A different time-slice budget changed the final workday")
        resumed.call("save")
    digest = checkpoint(slot)
    if checkpoint(restart) != digest:
        raise AssertionError("Uninterrupted and reopened checkpoints differ")
    return {"case": label, "seed": seed, "firstMeal": first, "tick": end["tick"],
            "openingSha256": opening_hash, "finalSha256": digest, "reloadMatched": True,
            "midpoint": [{"actor": w["actor"], "route": w.get("route"), "cargo": w["cargo"]}
                         for w in mid["workers"] if w["cargo"]],
            "wallets": wallet, "stock": end["stock"], "meals": end["meals"], "memories": memories}


def compare(domain_path, seed, dotnet):
    domain = json.loads(domain_path.read_text(encoding="utf-8"))
    with TemporaryDirectory() as temp:
        directory = Path(temp)
        manifest = directory / "manifest.json"
        manifest.write_text(json.dumps(domain["manifest"]))
        return [run_case(domain, manifest, directory, name, routes, seed, dotnet)
                for name, routes in [("open", []), ("detour", ["main-street"]),
                                     ("cut-off", ["main-street", "long-road"])]]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--domain", type=Path, default=Path(__file__).with_name("neighborhood-food.json"))
    parser.add_argument("--seed", type=int, default=71)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    print(json.dumps(compare(args.domain, args.seed, args.dotnet), indent=2))
