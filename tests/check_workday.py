"""Check both host vocabularies, replay, interruption and legacy save compatibility through the public process."""

import argparse
import hashlib
import json
import shutil
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]


def require(value, message):
    if not value:
        raise AssertionError(message)


def rejects(action):
    try:
        action()
    except ValueError:
        return
    raise AssertionError("Invalid request accepted")


def run_case(dotnet, folder, modules, name):
    from client import GameConnection
    from workday import advance, initialize

    domain = json.loads((modules / f"workday-{name}.json").read_text())
    manifest = folder / "manifest.json"
    manifest.write_text(json.dumps(domain["manifest"]))
    (route,) = domain["workday"]["routes"]
    (worker,) = domain["workday"]["residents"]
    actor = worker["actor"]

    def state(game):
        view = game.call("workdayStatus")
        (w,) = view["workers"]
        (stock,) = view["stock"]
        paid = game.call("balance", accountId=worker["account"])["amount"]
        return (view["tick"], w["actor"], w["phase"], w["cargo"], stock["onHand"], paid)

    mid = folder / "mid.sim"
    end = folder / "end.sim"
    live = folder / "uninterrupted.sim"
    with GameConnection(manifest, live, dotnet) as g:
        rejects(lambda: g.call("setupWorkday", **domain["workday"]))
        initialize(g, domain)
        require(not g.call("setupWorkday", **domain["workday"])["applied"], "setup replay")
        rejects(lambda: g.call("setupWorkday", residents=[worker, worker], routes=[route]))
        rejects(lambda: g.call("setupWorkday", residents=[worker], routes=[dict(route, wage=0)]))
        rejects(lambda: g.call("setupWorkday", residents=[worker], routes=[dict(route, good="changed")]))
        advance(g, 5)
        require(state(g) == (5, actor, "hauling", 4, 0, 0), "mid-trip state")
        g.call("save")
        shutil.copyfile(live, mid)
        uninterrupted = advance(g, 17)
        require(state(g) == (17, actor, "idle", 0, 4, 5), "delivery and return")
        g.call("save")
    invalid = folder / "invalid-trip.sim"
    header, envelope = mid.read_bytes().split(b"\n", 1)
    image = json.loads(envelope[32:])
    image["workday"]["view"]["workers"][0]["due"] = 2  # Already past at tick five.
    payload = json.dumps(image).encode()
    digest = hashlib.sha256(payload)
    invalid.write_bytes(header + b"\n" + digest.digest() + payload)
    rejects(lambda: GameConnection(manifest, invalid, dotnet, expected_sha256=digest.hexdigest()))
    shutil.copyfile(mid, end)

    def restore(path):
        return GameConnection(manifest, path, dotnet)

    with restore(end) as g:
        step = g.call("advanceWorkday", targetTick=17, maxSteps=1)
        require(step == {"tick": 10, "reached": False}, "advancement budget")
        require(advance(g, 17, 1) == uninterrupted and state(g)[-1] == 5, "bounded continuation")
        g.call("save")
        require(live.read_bytes() == end.read_bytes(), "different checkpoint bytes after resuming")
        rejects(lambda: g.call("advanceWorkday", targetTick=16))
        use = dict(eventId="sale-1", place=route["destination"], good=route["good"], quantity=2)
        rejects(lambda: g.call("consumeStock", **dict(use, quantity=5)))
        require(g.call("consumeStock", **use)["applied"], "first withdrawal")
        require(not g.call("consumeStock", **use)["applied"], "duplicate withdrawal")
        rejects(lambda: g.call("consumeStock", **dict(use, quantity=1)))
        advance(g, 27)
        require(state(g) == (27, actor, "returning", 0, 4, 10), "automatic replenishment")
        g.call("save")
    with restore(end) as g:
        require(not g.call("consumeStock", **use)["applied"] and state(g)[-2:] == (4, 10), "persisted use")

    paused = folder / "paused.sim"
    shutil.copyfile(mid, paused)
    with restore(paused) as g:
        change = dict(actor=actor, trip=1, revision=0, pause=True)
        require(g.call("controlHaul", **change)["applied"], "pause")
        require(not g.call("controlHaul", **change)["applied"], "pause replay")
        advance(g, 17)
        require(state(g) == (17, actor, "paused", 4, 0, 0), "interrupted delivery")
        require(g.call("workdayStatus")["workers"][0]["remaining"] == 5, "position on route")
        g.call("configure", **dict(domain["manifest"], enable=["economy"]))
        rejects(lambda: g.call("workdayStatus"))
        g.call("save")
    with restore(paused) as g:
        require(state(g) == (17, actor, "paused", 4, 0, 0), "dormant checkpoint")
        rejects(lambda: g.call("controlHaul", **dict(change, trip=2)))
        resume = dict(change, revision=1, pause=False)
        require(g.call("controlHaul", **resume)["applied"], "resume")
        rejects(lambda: g.call("controlHaul", **change))
        require(not g.call("controlHaul", **resume)["applied"], "resume replay")
        advance(g, 21)
        require(state(g)[-2:] == (0, 0), "no early delivery")
        advance(g, 22)
        require(state(g) == (22, actor, "returning", 0, 4, 5), "resumed settlement")
    # A real external purchase can exhaust cash in transit. An arrival without pay retains the consignment.
    with restore(mid) as g:
        g.call("openAccount", account="outside", currency=domain["accounts"][0]["currency"], amount=0)
        # Identical to the engine's first payroll receipt in the host namespace.
        g.call("transfer", eventId=actor + "/1", **{"from": route["employer"], "to": "outside", "amount": 20})
        advance(g, 10)
        require(state(g) == (10, actor, "awaitingPay", 4, 0, 0), "underfunded arrival")
        g.call("transfer", eventId="refinance", **{"from": "outside", "to": route["employer"], "amount": 5})
        advance(g, 10)
        advance(g, 10)
        require(state(g) == (10, actor, "returning", 0, 4, 5), "payment recovery")
        g.call("save")
    with restore(mid) as g:
        require(state(g)[-2:] == (4, 5), "independent payment namespaces")
    with GameConnection(manifest, None, dotnet) as g:
        for account in domain["accounts"]:
            g.call("openAccount", **account)
        g.call("openAccount", account="helper-pay", currency=domain["accounts"][0]["currency"], amount=0)
        helper = dict(worker, actor="zz-helper", account="helper-pay")
        idle_route = dict(route, id="unserved", source="remote", destination="remote-shop")
        g.call("setupWorkday", residents=[helper, worker], routes=[route, idle_route])
        view = advance(g, 5)
        require(
            [(w["actor"], w["phase"]) for w in view["workers"]]
            == [(actor, "hauling"), ("zz-helper", "idle")],
            "one worker chosen",
        )
        view = advance(g, 17)
        require(
            {s["place"]: s["onHand"] for s in view["stock"]} == {route["destination"]: 4, "remote-shop": 0},
            "unstaffed site",
        )
    return [
        name,
        actor,
        route["good"],
        "uninterrupted 10: 4 stock/5 wage; paused 17: 0/0, 4 cargo; resumed 22: 4/5",
        hashlib.sha256(live.read_bytes()).hexdigest(),
    ]


def legacy(dotnet, archive, folder):
    from client import CLI

    old = folder / "old"
    with ZipFile(archive) as bundle:
        bundle.extractall(old)
    slot = folder / "legacy.sim"

    def invoke(dll, ops):
        rows = [json.dumps(dict(id=i, op=op, data=data)) for i, (op, data) in enumerate(ops, 1)]
        run = subprocess.run(
            [dotnet, dll, "connect", old / "economy.json", slot],
            input="\n".join(rows) + "\n",
            capture_output=True,
            text=True,
            check=True,
        )
        ready, *replies = map(json.loads, run.stdout.splitlines())
        require(ready["ready"] and len(replies) == len(ops) and all(x["ok"] for x in replies), replies)
        return [row["result"] for row in replies]

    previous = old / "SocietySim.Cli.dll"
    names = []
    for dll in (previous, CLI):
        catalog = json.loads(subprocess.check_output([dotnet, dll, "modules"], text=True))
        names.append({module["id"] for module in catalog["modules"]})
    require(names[1] - names[0] == {"workday"} and names[0] <= names[1], "catalog compatibility")
    invoke(
        previous,
        [
            ("openAccount", dict(account="A", currency="coin", amount=7)),
            ("openAccount", dict(account="B", currency="coin", amount=0)),
            ("transfer", dict(eventId="worker/1", **{"from": "A", "to": "B", "amount": 3})),
            ("save", {}),
        ],
    )
    first = slot.read_bytes()
    ops = [("balance", dict(accountId="B")), ("save", {})]
    for binary in (CLI, previous):
        require(invoke(binary, ops)[0]["amount"] == 3 and slot.read_bytes() == first, "legacy ledger changed")
    return hashlib.sha256(first).hexdigest()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--starter", type=Path)
    parser.add_argument("--previous-starter", type=Path)
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        base = Path(temp)
        modules = ROOT / "examples/modules"
        if args.starter:
            modules = base / "new"
            with ZipFile(args.starter) as bundle:
                bundle.extractall(modules)
        sys.path.insert(0, str(modules))
        for name in ("market", "station"):
            folder = base / name
            folder.mkdir()
            print(json.dumps(run_case(args.dotnet, folder, modules, name)))
        if args.previous_starter:
            print("legacy ledger SHA-256", legacy(args.dotnet, args.previous_starter, base))
        print("PASS portable workday, two vocabularies, checkpoints, stock, payroll and replay")
