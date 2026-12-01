"""Accelerated ten-hour NPC workloads over the packaged Windows API (Python 3 + psutil)."""
import argparse
from collections import defaultdict
import hashlib
import json
import math
import os
from pathlib import Path
from time import perf_counter_ns, sleep

import psutil

from profile_packaged_ram import sample, starter_client

COUNT = 10_000
PROBE_HOURS = {1, 5, 10}


def ms_since(start):
    return (perf_counter_ns() - start) / 1e6


def stats(values):
    data = sorted(values)
    return {"n": len(data), **{key: round(data[math.ceil(len(data) * p) - 1], 4)
                              for key, p in (("p50", .5), ("p95", .95), ("p99", .99), ("max", 1))}}


def require(value, reason):
    if not value:
        raise RuntimeError(reason)


def actor(number):
    return f"ped-{number:05d}"


def observation(hour, number):
    return f"h{hour:02d}/{actor(number)}"


def sweep(game, population, hour):
    timings = []
    start = perf_counter_ns()
    for number in population:
        before = perf_counter_ns()
        recalled = game.call("recall", actorId=actor(number), limit=1)
        timings.append(ms_since(before))
        require(len(recalled) == 1 and recalled[0]["eventId"] == observation(hour, number), "Identity changed")
    return {"totalMs": round(ms_since(start), 3), "recallMs": stats(timings)}


def queued_probe(game, number, hour, save_op=None):
    # Send both lines in one pipe write. Both replies are timed from this submission.
    requests = []
    for op in (save_op or "recall", "recall"):
        game.sequence += 1
        data = {"actorId": actor(number), "limit": 1} if op == "recall" else {}
        requests.append({"id": game.sequence, "op": op, "data": data})
    payload = "".join(json.dumps(request) + "\n" for request in requests)
    before = perf_counter_ns()
    latencies = []
    ticket = None
    for index, request in enumerate(requests):
        if index == 0:
            game.process.stdin.write(payload)
            game.process.stdin.flush()
        reply = json.loads(game.process.stdout.readline())
        latencies.append(round(ms_since(before), 3))
        require(reply["id"] == request["id"] and reply["ok"], "Pipeline reply failed")
        if request["op"] == "save":
            require(reply["result"]["saved"], "Missing durable checkpoint receipt")
        elif request["op"] == "beginSave":
            ticket = reply["result"]["ticket"]
        else:
            require(reply["result"][0]["eventId"] == observation(hour, number), "Queued recall changed identity")
    if ticket is None:
        return latencies, None
    first_state = None
    while ms_since(before) < 30_000:
        state = game.call("saveStatus", ticket=ticket)
        if first_state is None:
            first_state = state["state"]
        if state["state"] == "durable":
            return latencies, dict(firstStatusAfterRecall=first_state, durableObservedMs=round(ms_since(before), 3),
                                   payloadSha256=state["payloadSha256"])
        require(state["state"] == "writing", f"Failed background checkpoint: {state}")
        sleep(.001)
    raise TimeoutError("No durable checkpoint receipt")


def civic_response(game, hour, number, index, timings):
    source = actor(number)
    event = observation(hour, number)
    service = "fire" if index % 100 == 0 else "police"
    case = dict(reportId=event, service=service)
    unit = service + "-1"
    before = perf_counter_ns()
    require(game.call("reportFromMemory", reportId=event, actorId=source, eventId=event)["applied"], "Report not filed")
    require(len(game.call("reviewReport", reportId=event)["applicableRules"]) == 1, "Wrong effective rule")
    require(game.call("requestResponse", **case)["unitId"] == unit, "Wrong dispatch")
    require(game.call("arrive", **case, unitId=unit, site=f"block-{index % 37}")["applied"], "Arrival rejected")
    require(game.call("resolve", **case, unitId=unit, outcome="checked")["applied"], "Resolution rejected")
    timings.append(ms_since(before))


def scenario(client, root, dotnet, turnover, save_op):
    slot = root / f"turnover-{turnover}.sim"
    manifest = json.loads((root / "witness-dispatch.json").read_text(encoding="utf-8"))
    manifest["enable"].append("fire")
    source = root / "session-profile.json"
    source.write_text(json.dumps(manifest), encoding="utf-8")
    offset = 0
    rows = []
    start = perf_counter_ns()
    with client.GameConnection(source, slot, dotnet) as game:
        child = psutil.Process(game.process.pid)
        child.nice(psutil.BELOW_NORMAL_PRIORITY_CLASS)
        require(len(child.cpu_affinity()) == 1, "Worker must stay pinned to one logical CPU")
        for number in range(COUNT):
            game.call("registerActor", actorId=actor(number))
        game.call("defineRule", ruleId="check", kind="incident", description="Review the report.", fromTick=0)
        for service in ("police", "fire"):
            game.call("registerUnit", service=service, unitId=service + "-1")

        for hour in range(1, 11):
            if hour > 1:
                for number in range(offset + COUNT, offset + COUNT + turnover):
                    game.call("registerActor", actorId=actor(number))
                offset += turnover
            timings = defaultdict(list)
            population = range(offset, offset + COUNT)
            for index, number in enumerate(population):
                who = actor(number)
                event = observation(hour, number)
                at = (hour - 1) * 3600 + index * 3600 // COUNT
                data = dict(eventId=event, tick=at, text=f"I passed block {index % 37} at {at}.",
                            witnesses=[who], site=f"block-{index % 37}")
                if index % 50 == 0:
                    data["kind"] = "incident"
                before = perf_counter_ns()
                applied = game.call("observe", **data)
                timings["observe"].append(ms_since(before))
                require(applied["applied"], "Dropped or duplicate event")
                if index % 50 == 0:
                    civic_response(game, hour, number, index, timings["fiveCallResponse"])
            row = dict(hour=hour, identities=offset + COUNT, observations=hour * COUNT,
                       writesMs=stats(timings["observe"]), responseMs=stats(timings["fiveCallResponse"]))
            if hour in PROBE_HOURS:
                row["sweep"] = sweep(game, population, hour)
                row["ordinaryPairMs"], _ = queued_probe(game, offset, hour)
                row["saveThenRecallMs"], receipt = queued_probe(game, offset, hour, save_op)
                row["fileSha256"] = hashlib.sha256(slot.read_bytes()).hexdigest()
                if receipt:
                    row["background"] = receipt
                row["saveBytes"] = slot.stat().st_size
                row["process"] = sample(child, "afterSave")
                print(f"{turnover=} hour={hour} saved={row['saveBytes']} "
                      f"recallP99={row['sweep']['recallMs']['p99']}ms queued={row['saveThenRecallMs'][1]}ms", flush=True)
            rows.append(row)
    cold = perf_counter_ns()
    with client.GameConnection(source, slot, dotnet) as game:
        cold_ms = round(ms_since(cold), 3)
        verified = sweep(game, range(offset, offset + COUNT), 10)
        oldest = game.call("recall", actorId=actor(0), limit=12)
        require(len(oldest) == (1 if turnover else 10) and oldest[0]["eventId"] == observation(1, 0),
                "A reused or departed identity lost its history")
        try:
            game.call("reportFromMemory", reportId="forged", actorId=actor(1), eventId=observation(1, 0))
        except ValueError as err:
            require("No witnessed" in str(err), "Unexpected rejection")
        else:
            raise RuntimeError("Non-witness filed an incident")
        require(game.call("dispatchStatus", service="fire", reportId=observation(1, 0))["state"] == "closed",
                "A resolved case changed on cold restore")
    return dict(turnoverPerHour=turnover, activeActors=COUNT, hours=rows, coldStartMs=cold_ms,
                restoredSweep=verified, elapsedSeconds=round(ms_since(start) / 1000, 2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--background", action="store_true", help="Send beginSave, recall, then poll for durability.")
    args = parser.parse_args()
    if os.name != "nt" or args.output.exists():
        raise SystemExit("Use Windows and choose a fresh results path.")
    os.environ["DOTNET_PROCESSOR_COUNT"] = "1"
    runner = psutil.Process()
    runner.nice(psutil.BELOW_NORMAL_PRIORITY_CLASS)
    runner.cpu_affinity([runner.cpu_affinity()[-1]])
    with starter_client(args.archive) as (root, client):
        save_op = "beginSave" if args.background else "save"
        runs = [scenario(client, root, args.dotnet, turnover, save_op) for turnover in (0, 1000)]
    evidence = dict(saveOperation=save_op, packageSha256=hashlib.sha256(args.archive.read_bytes()).hexdigest(), logicalCpu=runner.cpu_affinity()[0],
                    runs=runs)
    with args.output.open("x", encoding="utf-8") as output:
        json.dump(evidence, output, indent=2)
        output.write("\n")


if __name__ == "__main__":
    main()
