"""Public planner comparison under a route change. No world facts supplied to the planner."""
import argparse
import hashlib
import heapq
import json
import math
import random
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def world(seed, case):
    rng = random.Random(seed)
    size = 3 + seed % 3
    names = rng.sample(range(10000), size)
    jobs = [dict(key=f"p{key}", site="lab" if i == size-1 else "hub",
                 cost=rng.randint(7, 13), duration=rng.randint(1, 3)) for i, key in enumerate(names)]
    # Arrival from the lab gives the actor firsthand knowledge of its store.
    roads = dict(lab=["bridge"], bridge=["hub", "lab"], hub=["bridge", "bypass"], bypass=["lab"])
    if case == "missing":
        jobs[1]["absent"] = True
    elif case == "undefined":
        jobs[1]["undefined"] = True
    return jobs, roads


def reference(jobs, roads, case):
    # Full map, no search budget. Stage i requires exactly the predecessor's output.
    queue = [(0, "lab", 0)]
    visited = set()
    while queue:
        tick, site, stage = heapq.heappop(queue)
        if (site, stage) in visited:
            continue
        visited.add((site, stage))
        if stage == len(jobs):
            return tick + (case in ("detour", "trapped"))
        job = jobs[stage]
        if job["site"] == site and not job.get("absent") and not job.get("undefined"):
            heapq.heappush(queue, (tick+job["duration"], site, stage+1))
        for target in roads[site]:
            if site == "hub" and (case == "trapped" or case == "detour" and target == "bridge"):
                continue
            heapq.heappush(queue, (tick+1, target, stage))
    return None


def prepare(g, seed, jobs, roads, baseline):
    g.call("bindActor",actorId="x",hostKey="unit",kind="individual")
    for i in range(len(jobs)):
        g.call("defineNeed",needId=f"n{i}",capacity=100 if i == len(jobs)-1 else 1,decay=0)
        g.call("addNeed",actorId="x",needId=f"n{i}",level=0)
    order = list(enumerate(jobs))
    random.Random(seed+1).shuffle(order)
    for i, job in order:
        key = job["key"]
        g.call("defineResource",resourceId=key,capacity=1)
        effects = [dict(needId=f"n{i}",delta=100 if i == len(jobs)-1 else 1)]
        if i:
            effects.append(dict(needId=f"n{i-1}",delta=-1))
        if not job.get("undefined"):
            g.call("defineAction",actionId=key,version=1,resourceId=key,units=1,
                   duration=job["duration"],cost=job["cost"],effects=effects)
        if not job.get("absent"):
            g.call("supplyTarget",targetId=key,resourceId=key,units=1,revision=1)
    sites = [dict(siteId=k,neighbors=v,targets=[j["key"] for _,j in order if j["site"]==k])
             for k,v in roads.items()]
    g.call("setupAutonomy",sites=sites,retention=80)
    g.call("enrollActor",actorId="x",home="lab")
    if not baseline:
        g.call("setAmbition",actorId="x",needId=f"n{len(jobs)-1}",revision=1,deadline=36,
               budget=256,depth=len(jobs),rivals=[])


def inventory(g, jobs):
    return {j["key"]: g.call("behaviorStatus",targetId=j["key"])["stock"]
            for j in jobs if not j.get("absent")}


def trial(root, manifest, seed, case, baseline, restart):
    jobs, roads = world(seed,case)
    # Fix the shock to the same world tick even for a planner that never dispatches.
    shock = 2 + sum(j["duration"] for j in jobs[:-1])
    slot = root/f"{seed}-{case}-{baseline}-{restart}.sim"
    game = GameConnection(manifest,slot)
    events, expansions, spent, snapshots = [], [], [], []
    finish, batch, turns = None, 0, 0
    available = [j["key"] for j in jobs if not j.get("absent")]
    try:
        prepare(game, seed, jobs, roads, baseline)
        for tick in range(37):
            for _ in range(8):
                batch += 1
                args = dict(until=tick,batch=batch,budget=1)
                page = game.call("advanceAutonomy",**args)
                assert game.call("advanceAutonomy",**args)==page
                mind = game.call("autonomyStatus",actorId="x")["actor"]
                if mind["turns"] != turns:
                    assert mind["turns"] == turns+1
                    turns += 1
                    if not baseline:
                        search = mind["search"]
                        assert search["expansions"] <= 256 and search.get("rechecked",0) <= len(jobs)-1
                        expansions.append(search["expansions"])
                for e in page["events"]:
                    events.append(e)
                    if e["kind"] == "completed":
                        job = jobs[len(spent)]
                        assert e["step"]["actionId"] == job["key"] and e["siteId"] == job["site"]
                        spent.append(job["key"])
                        if len(spent) == len(jobs):
                            finish = tick
                    if e["kind"] == "blocked":
                        assert e["siteId"] == "hub" and tick == shock+1
                        assert e["step"]["destination"] == "bridge"
                        assert inventory(game,jobs) == snapshots[-1][2]
                if page["caughtUp"]:
                    break
            else:
                raise AssertionError("Scheduler failed to catch up")
            if tick == shock and case in ("detour", "trapped"):
                if not baseline:
                    step = mind["step"]
                    assert len(spent) == len(jobs)-1 and mind["place"] == "hub"
                    assert (step["purpose"],step["destination"],step["nextAction"]) == ("seek","bridge",jobs[-1]["key"])
                for edge in (["bridge","bypass"] if case=="trapped" else ["bridge"]):
                    change = {"from":"hub","to":edge,"revision":1,"open":False}
                    assert game.call("setPassage",**change)["applied"]
                    assert not game.call("setPassage",**change)["applied"]
                    denied(game,"setPassage",**(change|dict(open=True)))
            if tick in (2,shock,shock+1,36):
                stocks = inventory(game,jobs)
                expected = mind.get("step",{})
                reserved = expected.get("targetId") if expected.get("purpose")=="act" else None
                for k in available:
                    assert stocks[k]["units"] == int(k not in spent)
                    assert stocks[k]["reserved"] == int(k == reserved)
                levels = game.call("behaviorStatus",actorId="x")["levels"]
                snapshots.append((mind,levels,stocks))
                if restart and tick in (2,shock):
                    game.call("save")
                    game.close()
                    game = GameConnection(manifest,slot)
                    assert game.call("autonomyStatus",actorId="x")["actor"] == mind
                    assert inventory(game,jobs) == stocks
                    assert game.call("behaviorStatus",actorId="x")["levels"] == levels
                    assert game.call("advanceAutonomy",**args) == page
        game.call("save")
    finally:
        game.close()
    assert all(s["reserved"]==0 for s in stocks.values())
    assert [(e["kind"], e["siteId"]) for e in events[:4]]==[
        ("explore","lab"),("arrived","bridge"),("explore","bridge"),("arrived","hub")]
    blocked = [e for e in events if e["kind"]=="blocked"]
    assert len(blocked)==int(not baseline and case in ("detour","trapped"))
    route = [e["siteId"] for e in events if e["kind"]=="arrived" and e["tick"]>shock]
    if not baseline:
        if case=="trapped":
            assert not route
        if case in ("direct","detour"):
            assert route[:2]==["bypass" if case=="detour" else "bridge", "lab"]
    correct_time = reference(jobs,roads,case)
    assert finish == (None if baseline else correct_time), (seed,case,baseline,finish,correct_time)
    by_key = {item["needId"]:item["level"] for item in levels}
    assert by_key[f"n{len(jobs)-1}"] == (0 if finish is None else 100)
    expected_units = 0 if baseline or case in ("missing","undefined") else len(jobs)-int(case=="trapped")
    assert len(spent) == expected_units
    for i in range(len(jobs)-1):
        assert by_key[f"n{i}"] == int(i+1==expected_units)
    cost = sum(j["cost"] for j in jobs if j["key"] in spent)
    # Score the objective in need units, without equating information with income.
    gap = 100 * int(correct_time is not None and finish is None)
    row = dict(seed=seed, size=len(jobs), planner="ordinary" if baseline else "extended",
               case=case, closure=shock if case in ("detour","trapped") else None,
               oracle=correct_time, tick=finish, cost=cost, spent=len(spent), regret=gap,
               steps=turns, events=len(events), blocked=len(blocked), batches=batch,
               digest=hashlib.sha256(slot.read_bytes()).hexdigest())
    return row, events, expansions, snapshots


def forecasts(root, manifest, seeds):
    # Program a measurement change in the fixture. The API receives only samples.
    slot = root/"readings.sim"
    stable, changed, withheld = 0, 0, 0
    with GameConnection(manifest,slot) as g:
        for actor in ("x","y"):
            g.call("bindActor",actorId=actor,hostKey=actor,kind="observer",capabilities=["witness"])
        for seed in seeds:
            study = f"s{seed}"
            slope = 1+seed%7
            checked = False
            for i in range(20):
                if i == 0:
                    view = {}
                    x = 0
                else:
                    view = g.call("studyStatus",study=study)
                    x = view["nextInput"]
                y = slope*x + seed
                phase = view.get("status")
                if phase == "replicated":
                    assert view["prediction"] == y and view["replicator"]=="y"
                    assert view["author"]=="x"
                    if checked:
                        y += 17
                        changed += int(view["prediction"] != y)
                    else:
                        stable += 1
                elif phase in ("predicting","awaitingReplication"):
                    assert view["prediction"] == y
                    withheld += 1
                else:
                    assert "prediction" not in view
                sample = dict(eventId=f"{study}-{i}",study=study,input=x,output=y,
                              actorId="y" if phase=="awaitingReplication" else "x")
                if i == 0:
                    sample.update(mode="compare")
                if phase == "awaitingReplication":
                    denied(g,"measure",**(sample|dict(actorId="x",eventId="self")))
                assert g.call("measure",**sample)["applied"]
                assert not g.call("measure",**sample)["applied"]
                if phase == "replicated" and not checked:
                    checked = True
                    continue
                if phase == "replicated":
                    for replay in range(12):
                        denied(g,"measure",**(sample|dict(eventId=f"again{seed}-{replay}",output=y-17)))
                    break
            else:
                raise AssertionError("No independent confirmation")
        g.call("save")
    with GameConnection(manifest,slot) as cold:
        for seed in seeds:
            after = cold.call("studyStatus",study=f"s{seed}")
            assert after["contradictions"]==1 and after["status"]=="sampling"
            assert "replicator" not in after and "prediction" not in after
    assert stable == changed == len(seeds) and withheld == 2*len(seeds)
    print("PASS held-out and peer",withheld,"stable",stable,"unexpected failures 0,",
          "induced misses",changed,"stale readings refused",12*len(seeds))


def run(root, manifest, seeds):
    results = []
    expansions = []
    for seed in seeds:
        for case in ("direct","detour","trapped","missing","undefined"):
            for baseline in (True,False):
                live = trial(root,manifest,seed,case,baseline,False)
                cold = trial(root,manifest,seed,case,baseline,True)
                assert live == cold, (seed,case,baseline)
                row, _, counts, _ = live
                results.append(row)
                expansions.extend(counts)
                print(json.dumps(row,sort_keys=True))
    for planner in ("ordinary","extended"):
        group = [r for r in results if r["planner"]==planner]
        print("PASS",planner,"pairs",len(group),"feasible",sum(r["oracle"] is not None for r in group),
              "success",sum(r["tick"] is not None for r in group),
              "regret",sum(r["regret"] for r in group),
              "missed feasible",sum(r["regret"]>0 for r in group),
              "unreachable",sum(r["oracle"] is None for r in group),
              "operation cost",sum(r["cost"] for r in group),
              "sunk cost",sum(r["cost"] for r in group if r["tick"] is None),
              "events",sum(r["events"] for r in group),"pages",sum(r["batches"] for r in group))
    ordered = sorted(expansions)
    print("PASS extended search turns",len(ordered),"expansions p95",ordered[math.ceil(.95*len(ordered))-1],
          "worst",max(ordered))


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser()
    parser.add_argument("starter", type=Path)
    parser.add_argument("sha256")
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with args.starter.open("rb") as stream:
            assert hashlib.file_digest(stream,"sha256").hexdigest()==args.sha256.lower()
            stream.seek(0)
            with ZipFile(stream) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        manifest = root/"planner.json"
        manifest.write_text(json.dumps(dict(version=1,world="forks",enable=["identity","behavior","deliberation"],
            provides=["actorIds","opportunities","actionOutcomes"])))
        seeds = range(1200,1206)
        forecasts(root,manifest,seeds)
        run(root,manifest,seeds)
