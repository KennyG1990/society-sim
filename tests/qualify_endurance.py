"""Paced, single-session public client probe. The default short run cannot qualify ten hours."""
import argparse
from collections import Counter
import hashlib
import json
from math import ceil
from pathlib import Path
import shutil
import sys
from tempfile import TemporaryDirectory
from time import perf_counter, sleep
from zipfile import ZipFile

import psutil


def latency(rows):
    samples = sorted(rows)
    return {name: round(samples[ceil(p * len(samples)) - 1], 3)
            for p, name in [(0.50, "p50"), (0.95, "p95"), (0.99, "p99"), (1, "max")]}


def resources(root, processes):
    if psutil.virtual_memory().available < 2**31 or shutil.disk_usage(root).free < 2**31:
        raise RuntimeError("Insufficient scratch space or free memory")
    rss = [p.memory_info().rss for p in processes]
    if max(rss) >= 2**31:
        raise RuntimeError("Process memory limit")
    return sum(rss)


def measure(root, args):
    from autonomy import MANIFEST, add_actor, site
    from client import GameConnection

    period, pulses = (10, 3600) if args.ten_hours else (0, 3600) if args.accelerated else (0.25, 12)
    manifest, slot = root / "world.json", root / "endurance.sim"
    manifest.write_text(json.dumps(MANIFEST))
    actors = [f"actor-{i:05d}" for i in range(1000)]
    capacity, batch, peak, max_gap, retries = 1_000_000, 0, 0, 0, 0
    times, events, served = [], Counter(), Counter()
    pending, started = {}, set()
    known = set(actors)

    def stock(g):
        return g.call("behaviorStatus", targetId="store")["stock"]

    def snapshot(g):
        return (g.call("autonomyStatus")["batch"], stock(g),
                [g.call("behaviorStatus", actorId=a)["levels"] for a in actors])

    setup = perf_counter()
    if psutil.virtual_memory().available < 4 * 2**30:
        raise RuntimeError("Insufficient free memory before simulation")
    with GameConnection(manifest, slot, args.dotnet) as g:
        processes = [psutil.Process(), psutil.Process(g.process.pid)]
        resources(root, processes)
        g.call("defineNeed", needId="level", capacity=100, decay=1)
        g.call("defineResource", resourceId="pool", capacity=capacity)
        g.call("defineAction", actionId="use", resourceId="pool", version=1, units=1,
               duration=2, effects=[dict(needId="level", delta=40)])
        g.call("supplyTarget", resourceId="pool", targetId="store", revision=1, units=capacity)
        g.call("setupAutonomy", sites=[site("hub", targets=["store"])], retention=48)
        for i, key in enumerate(actors):
            add_actor(g, key, "unit", "level", 5 if i % 20 == 0 else 60 + i % 40, home="hub", threshold=60)
        start = last = perf_counter()
        for pulse in range(1, pulses + 1):
            deadline = start + pulse * period
            while (delay := deadline - perf_counter()) > 0:
                sleep(min(1, delay))
                peak = max(peak, resources(root, processes))
            now = perf_counter()
            max_gap = max(max_gap, now - last)
            if period and (now - deadline > max(5, period) or now - last > 2 * period + 5):
                raise RuntimeError("Lost wall-time continuity")
            last = now
            for _ in range(100):
                batch += 1
                request = dict(batch=batch, until=pulse, budget=128)
                before = perf_counter()
                result = g.call("advanceAutonomy", **request)
                times.append(1000 * (perf_counter() - before))
                if batch % 11 == 0:
                    assert g.call("advanceAutonomy", **request) == result
                    retries += 1
                for event in result["events"]:
                    kind, actor = event["kind"], event["actorId"]
                    assert actor in known and kind in ("idle", "act", "completed")
                    events[kind] += 1
                    if kind == "act":
                        step = event["step"]
                        assert step["targetId"] == "store" and step["actionId"] == "use"
                        assert actor not in pending and step["token"] not in started
                        started.add(step["token"])
                        pending[actor] = step
                    elif kind == "completed":
                        assert pending.pop(actor) == event["step"]
                        assert event["tick"] == event["step"]["dueTick"]
                        served[actor] += 1
                if result["caughtUp"]:
                    break
            else:
                raise RuntimeError("Unbounded scheduler backlog")
            remaining = stock(g)
            assert remaining["units"] == capacity - events["completed"]
            assert remaining["reserved"] == g.call("behaviorStatus")["pending"] == len(pending)
            assert len(started) == len(pending) + events["completed"]
            assert all(step["dueTick"] > pulse for step in pending.values())
            peak = max(peak, resources(root, processes))
            if pulse % 180 == 0:
                print("heartbeat", pulse, round(perf_counter() - start, 2), events["completed"], peak, flush=True)
        elapsed = perf_counter() - start
        assert elapsed >= period * pulses and served and batch >= pulses
        if args.ten_hours or args.accelerated:
            assert set(actors) == set(served) and min(served.values()) >= 80
        state = snapshot(g)
        before = perf_counter()
        g.call("save")
        save_ms = 1000 * (perf_counter() - before)
        calls = g.sequence
    digest = hashlib.sha256(slot.read_bytes().split(b"\n", 1)[1][32:]).hexdigest()
    if psutil.virtual_memory().available < 4 * 2**30:
        raise RuntimeError("Insufficient free memory before restore")
    before = perf_counter()
    with GameConnection(manifest, slot, args.dotnet, digest) as cold:
        open_ms = 1000 * (perf_counter() - before)
        assert state == snapshot(cold)
        for actor in actors:
            assert cold.call("autonomyStatus", actorId=actor)["actor"].get("step") == pending.get(actor)
        resources(root, [psutil.Process(), psutil.Process(cold.process.pid)])
        calls += cold.sequence
    result = dict(seconds=elapsed, maxGap=max_gap, pulses=pulses, pages=batch, retries=retries,
                  setupSeconds=start-setup, events=events, served=len(served), minServed=min(served.values()),
                  requests=calls, pageMs=latency(times), sampledPeakCombinedRss=peak, saveMs=save_ms,
                  coldOpenMs=open_ms, slotBytes=slot.stat().st_size, slotDigest=digest)
    print(json.dumps(result, sort_keys=True))
    assert sorted(times)[ceil(0.99 * len(times))-1] < 250
    print("PASS ten hours" if args.ten_hours else "PASS accelerated only" if args.accelerated else "PASS smoke only")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("sha256")
    parser.add_argument("--dotnet", default="dotnet")
    duration = parser.add_mutually_exclusive_group()
    duration.add_argument("--ten-hours", action="store_true", help="Requires an authorized long-running worker")
    duration.add_argument("--accelerated", action="store_true", help="Exercise the long workload without wall-time proof")
    args = parser.parse_args()
    if psutil.virtual_memory().available < 4 * 2**30:
        raise RuntimeError("Insufficient free memory at start")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        resources(root, [psutil.Process()])
        with args.archive.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != args.sha256.lower():
                raise ValueError("Starter digest mismatch")
            stream.seek(0)
            with ZipFile(stream) as archive:
                archive.extractall(root)
        sys.path.insert(0, tmp)
        measure(root, args)
