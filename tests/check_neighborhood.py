"""Exercise the neighborhood through JSON lines, including saved branches and conservation."""

import argparse
from copy import deepcopy
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]


def check(condition, message):
    if not condition:
        raise AssertionError(message)


def rejected(call):
    try:
        call()
    except ValueError:
        return
    raise AssertionError("Invalid request succeeded")


def branch_checks(rows):
    check(len({r["openingSha256"] for r in rows}) == 1, "Branches must start from identical bytes")
    check(len({r["finalSha256"] for r in rows}) == 3, "The road change must affect saved outcomes")
    for row, expected in zip(rows, [(5, 0, 10, 0), (3, 2, 0, 6), (1, 4, 0, 0)], strict=True):
        eaten, missed, primary, backup = expected
        wallets = row["wallets"]
        check(sum(wallets.values()) == 158, "Money conservation")
        check((wallets["Mara"], wallets["Nia"]) == (primary, backup), "Wrong carrier paid")
        for m in row["meals"]:
            actor = m["actor"]
            check((m["eaten"], m["missed"]) == (eaten, missed), "Meal outcomes")
            check(wallets[actor] == 36 - eaten * 6, "Payment without eating or food without payment")
            memories = row["memories"][actor]
            check(len(memories) == eaten + missed and sum("no bread" in a["text"] for a in memories) == missed,
                  "Personal accounts disagree with checkout")
        first, second = [set(m["eventId"] for m in row["memories"][a]) for a in ("Ada", "Bo")]
        check(first.isdisjoint(second) and row["memories"]["bystander"] == [], "A private receipt leaked")
        check(row["reloadMatched"], "Final bytes disagree after restart")


def controls(folder, domain, dotnet):
    from client import GameConnection
    from workday import advance, initialize
    from neighborhood import balances, configure

    start = configure(domain, 71)
    manifest = folder / "manifest.json"
    manifest.write_text(json.dumps(domain["manifest"]))

    def stock(view, good):
        return next(row["onHand"] for row in view["stock"] if row["good"] == good)

    def worker(view, actor):
        return next(w for w in view["workers"] if w["actor"] == actor)

    def road(g, route, opened, revision):
        return g.call("setWorkRoad", route=route, open=opened, revision=revision)["applied"]

    interrupted = folder / "stranded.sim"
    with GameConnection(manifest, interrupted, dotnet) as g:
        for account in domain["accounts"]:
            g.call("openAccount", **account)
        invalid = deepcopy(domain["workday"])
        invalid["routes"][1]["input"]["seller"] = "bakery"
        rejected(lambda: g.call("setupWorkday", **invalid))
        initialize(g, domain)
        # Before anyone buys, all three buffers are full and nobody is working.
        earlier = advance(g, start - 1)
        check(all(w["trip"] == 0 for w in earlier["workers"]), "Production without demand")
        # At checkout two loaves are eaten, two flour are used, and four grain go into the mill.
        first = advance(g, start)
        check([stock(first, k) for k in ("bread", "flour", "grain")] == [0, 0, 0], "Recipe deductions")
        check(worker(first, "Mara")["units"] == worker(first, "Ivo")["units"] == 2, "Output batches")
        check(balances(g, domain)["miller"] == 32, "Mill must collect six for flour and spend four for grain")
        loaded = advance(g, start + 1)
        check(worker(loaded, "Mara")["cargo"] == 2, "Loading")
        check(road(g, "main-street", False, 0) and not road(g, "main-street", False, 0), "Closure replay")
        stopped = advance(g, start + 4)
        stranded = worker(stopped, "Mara")
        check((stranded["phase"], stranded["cargo"], stranded["remaining"]) == ("roadWait", 2, 2),
              "An interrupted load moved or disappeared")
        check(stock(stopped, "bread") == 0 and balances(g, domain)["Mara"] == 0 and worker(stopped, "Nia")["trip"] == 0,
              "An unpaid shipment was copied or delivered")
        g.call("save")
    with GameConnection(manifest, interrupted, dotnet) as g:
        check(g.call("workdayStatus") == stopped, "Road, cargo or obligations changed during a closure across restart")
        check(road(g, "main-street", True, 1), "Reopen")
        rejected(lambda: road(g, "main-street", False, 0))
        before = advance(g, start + 5)
        check(worker(before, "Mara")["cargo"] == 2 and balances(g, domain)["Mara"] == 0, "Early delivery")
        delivered = advance(g, start + 6)
        check(worker(delivered, "Mara")["phase"] == "returning" and balances(g, domain)["Mara"] == 2,
              "Original worker did not settle on time")
        check(stock(delivered, "bread") == 0 and all(m["eaten"] == 2 for m in delivered["meals"]),
              "Due meals must use the actual arriving stock")

    poor = deepcopy(domain)
    for a in poor["accounts"]:
        if a["account"] in ("Ada", "Bo"):
            a["amount"] = 0
    with GameConnection(manifest, None, dotnet) as g:
        initialize(g, poor)
        v = advance(g, 30)
        check(stock(v, "bread") == 2 and all(m["lastOutcome"] == "cannotPay" for m in v["meals"]), "Cash control")
        check(all(w["trip"] == 0 for w in v["workers"]), "A failed purchase generated restock demand")

    starved = deepcopy(domain)
    for r in starved["workday"]["routes"]:
        r["initialStock"] = 0
    with GameConnection(manifest, None, dotnet) as g:
        initialize(g, starved)
        road(g, "grain-run", False, 0)
        v = advance(g, 30)
        check(all(w["trip"] == 0 for w in v["workers"]) and all(m["eaten"] == 0 for m in v["meals"]),
              "Downstream jobs produced goods without raw inputs")

    working_buyer = deepcopy(domain)
    m = working_buyer["workday"]["meals"][0]
    m.update(actor="Mara", account="Mara", firstTick=start + 1)
    with GameConnection(manifest, None, dotnet) as g:
        initialize(g, working_buyer)
        v = advance(g, start + 1)
        check(worker(v, "Mara")["phase"] == "hauling" and
              next(m for m in v["meals"] if m["actor"] == "Mara")["lastOutcome"] == "away",
              "A hauling resident cannot also be shopping")
        recalled = g.call("recall", actorId="Mara")[-1]
        check("away" in recalled["text"] and recalled.get("site") is None, "The absent buyer learned shop inventory")

    manifest.write_text(json.dumps(domain["manifest"] | {"enable": ["workday", "economy"]}))
    with GameConnection(manifest, None, dotnet) as g:
        initialize(g, domain)
        v = advance(g, 30)
        check(all(m["eaten"] == 5 for m in v["meals"]), "Optional memory changed the food economy")
        rejected(lambda: g.call("recall", actorId="Ada"))


def previous_reader(folder, previous, current, dotnet):
    old = folder / "previous"
    with ZipFile(previous) as archive:
        archive.extractall(old)

    def run(modules, slot, until):
        command = [sys.executable, modules / "workday.py", modules / "workday-market.json",
                   "--until", str(until), "--slot", slot, "--dotnet", dotnet]
        return json.loads(subprocess.check_output(command, text=True))

    reference = folder / "old.sim"
    portable = folder / "upgraded.sim"
    expected = run(old, reference, 5)
    portable.write_bytes(reference.read_bytes())
    check(run(current, portable, 5) == expected and portable.read_bytes() == reference.read_bytes(),
          "Older in-flight workday changed on reopen")
    check(run(current, portable, 10) == run(old, reference, 10) and portable.read_bytes() == reference.read_bytes(),
          "Old-format workday diverged after delivery")
    check(run(old, portable, 10) == run(current, reference, 10) and portable.read_bytes() == reference.read_bytes(),
          "Older reader failed to reopen a v1-only workday")
    print("PASS previous starter: in-flight reopen, delivery and downgrade have byte-identical saves")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--starter", type=Path)
    parser.add_argument("--previous-starter", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        folder = Path(temp)
        modules = ROOT / "examples/modules"
        if args.starter:
            modules = folder / "starter"
            with ZipFile(args.starter) as archive:
                archive.extractall(modules)
        sys.path.insert(0, str(modules))
        from neighborhood import compare
        path = modules / "neighborhood-food.json"
        rows = compare(path, 71, args.dotnet)
        branch_checks(rows)
        controls(folder, json.loads(path.read_text()), args.dotnet)
        if args.previous_starter:
            previous_reader(folder, args.previous_starter, modules, args.dotnet)
        for r in rows:
            print(r["case"], r["openingSha256"], r["finalSha256"], r["wallets"]["Mara"], r["wallets"]["Nia"])
        print("PASS neighborhood: common opening, three outcomes, paid recipes, interrupted cargo, replay, cash, witness isolation, restore")


if __name__ == "__main__":
    main()
