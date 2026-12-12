"""Replay the same changing graph continuously and across eight process boundaries."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import random
import sys
from tempfile import TemporaryDirectory
from time import monotonic
from zipfile import ZipFile


def simulate(root, restart, dotnet):
    from autonomy import MANIFEST, add_actor, site
    from client import GameConnection
    manifest = root / "world.json"
    manifest.write_text(json.dumps(MANIFEST | {"enable": ["identity", "behavior"]}))
    slot = root / ("restarted.sim" if restart else "continuous.sim")
    rng = random.Random(817)
    logs, checks = Counter(), []
    digest = hashlib.sha256()
    targets = [f"store{i}" for i in range(8)]
    available = dict.fromkeys(targets, 600)
    outstanding = {}
    sites = [site(f"p{i}", [f"p{(i-1)%16}", f"p{(i+1)%16}"], [targets[i//2]] if i % 2 else [])
             for i in range(16)]
    start = monotonic()
    g = GameConnection(manifest, slot, dotnet)
    try:
        g.call("defineResource", resourceId="pool", capacity=10000)
        g.call("defineNeed", needId="power", capacity=100, decay=1)
        g.call("defineAction", actionId="charge", version=1, resourceId="pool", units=1, duration=2,
               effects=[dict(needId="power", delta=39)])
        for target in targets:
            g.call("supplyTarget", resourceId="pool", targetId=target, revision=1, units=available[target])
        g.call("setupAutonomy", sites=sites, retention=48,
               trials=[dict(resourceId="pool", resistance=235, leverage=3)])
        for i in range(128):
            add_actor(g, f"a{i}", "device", "power", rng.randrange(101), home=f"p{i%16}",
                      threshold=rng.randint(60, 95), share=i%5 != 0)
        batch = 0
        for stage in range(9):
            if stage:
                if restart:
                    g.close()
                    g = GameConnection(manifest, slot, dotnet, checks[-1])
                g.call("setPassage", **{"from": "p0", "to": "p1", "open": stage % 2 == 0, "revision": stage})
                # Absolute timing, identical deliveries and identical budgets on both branches.
                for target in targets:
                    g.call("supplyTarget", resourceId="pool", targetId=target, revision=stage+1, units=400)
                    available[target] += 400
            while True:
                batch += 1
                request = dict(batch=batch, until=(stage+1)*180, budget=rng.randint(5, 256), contextId="trial")
                page = g.call("advanceAutonomy", **request)
                if batch % 5 == 0:
                    assert page == g.call("advanceAutonomy", **request)
                digest.update(json.dumps(page, sort_keys=True).encode())
                for e in page["events"]:
                    kind, actor = e["kind"], e["actorId"]
                    logs[kind] += 1
                    if kind == "test":
                        assert actor not in outstanding
                        outstanding[actor] = e["step"]
                    if kind in ("completed", "tooLow", "tooHigh"):
                        assert outstanding.pop(actor) == e["step"]
                        available[e["step"]["targetId"]] -= 1
                if page["caughtUp"]:
                    break
            reserved = Counter(step["targetId"] for step in outstanding.values())
            for target in targets:
                stock = g.call("behaviorStatus", targetId=target)["stock"]
                assert stock["units"] == available[target] >= stock["reserved"] == reserved[target]
            assert g.call("behaviorStatus")["pending"] == len(outstanding)
            g.call("save")
            checks.append(hashlib.sha256(slot.read_bytes().split(b"\n", 1)[1][32:]).hexdigest())
        assert logs["completed"] > 1000 and logs["tooLow"] and logs["tooHigh"] and logs["seek"]
        print("restarted" if restart else "continuous", batch, "batches", sum(logs.values()),
              "events", sorted(logs.items()), f"{monotonic()-start:.2f}s")
        return digest.hexdigest(), checks, hashlib.sha256(slot.read_bytes()).hexdigest()
    finally:
        g.close()


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Tests require assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(args.archive) as archive:
            archive.extractall(root)
        sys.path.insert(0, str(root))
        first = simulate(root, False, args.dotnet)
        second = simulate(root, True, args.dotnet)
        assert first == second
        print("PASS identical event stream, 9 checkpoint digests and full final file", first[-1])
