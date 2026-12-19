"""Sustained activity duration, occupancy crediting and safe release (#213)."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import base, step
from check_social import denied


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["sustainedActivity"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["sustainedActivityVersion"] == 1
    for op in ("defineSustainedActivity", "reportSustainedActivity", "sustainedActivityStatus"):
        assert op in beh["operations"]


def run_vocab_suite(root, GameConnection, cfg, label, actor_low, actor_mid, need_id, site_rest, site_work, target_rest, target_work, action_duty, encoding):
    # 1. Differential depletion comparison + denied/paused-clock guards + save/replay + obligation & custody release
    slot = root / f"sus-{label}-{encoding}.sim"
    world_name = f"w-{label}-{encoding}"
    with GameConnection(cfg, slot) as g:
        g.call("defineNeed", needId=need_id, capacity=100, decay=0)
        g.call("defineNeed", needId="dutySat", capacity=100, decay=0)
        g.call("defineResource", resourceId="slot", capacity=20)
        g.call("defineAction", actionId=action_duty, resourceId="slot", units=1, version=1, duration=1,
               effects=[dict(needId=need_id, delta=-10), dict(needId="dutySat", delta=15)])
        g.call("supplyTarget", targetId=target_rest, resourceId="slot", units=5, revision=1)
        g.call("supplyTarget", targetId=target_work, resourceId="slot", units=10, revision=1)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId=site_rest, neighbors=[site_work], targets=[target_rest]),
            dict(siteId=site_work, neighbors=[site_rest], targets=[target_work]),
        ])
        g.call("bindActor", actorId=actor_mid, hostKey=actor_mid, kind=label)
        g.call("bindActor", actorId=actor_low, hostKey=actor_low, kind=label)
        g.call("addNeed", actorId=actor_mid, needId=need_id, level=60)
        g.call("addNeed", actorId=actor_low, needId=need_id, level=20)
        g.call("addNeed", actorId=actor_mid, needId="dutySat", level=80)
        g.call("addNeed", actorId=actor_low, needId="dutySat", level=80)
        g.call("enrollActor", actorId=actor_mid, home=site_rest, threshold=75)
        g.call("enrollActor", actorId=actor_low, home=site_rest, threshold=75)

        assert g.call("defineSustainedActivity", activityId="sustain", version=1, siteId=site_rest, targetId=target_rest,
                      intervalTicks=2, minDuration=2, maxDuration=24,
                      effectsPerInterval=[dict(needId=need_id, delta=10)],
                      windowStart=0, windowEnd=40, checkInterval=2, stopThreshold=90,
                      safeInterruptInterval=2, importance=50)["applied"]

        b0 = step(g, 0, 16)
        assert len([e for e in b0 if e["kind"] == "sustainedStart"]) == 2
        st0 = g.call("sustainedActivityStatus")
        occ_mid = next(x["occurrenceId"] for x in st0["active"] if x["actorId"] == actor_mid)
        occ_low = next(x["occurrenceId"] for x in st0["active"] if x["actorId"] == actor_low)

        # Confirm entryDenied yields zero recovery for actor_mid, then retry on tick 1
        d_den = g.call("reportSustainedActivity", world=world_name, eventId="ev-den", actorId=actor_mid,
                       occurrenceId=occ_mid, activityId="sustain", phase="entryDenied", tick=0, reason="occupied")
        assert d_den["state"] == "denied" and d_den["creditedIntervals"] == 0
        assert next(l["level"] for l in g.call("behaviorStatus", actorId=actor_mid)["levels"] if l["needId"] == need_id) == 60
        assert g.call("reportSustainedActivity", world=world_name, eventId="ev-en-low", actorId=actor_low,
                      occurrenceId=occ_low, activityId="sustain", phase="entered", tick=0)["state"] == "occupied"

        # Paused clock rejects elapsed > clock delta
        denied(g, "reportSustainedActivity", world=world_name, eventId="ev-bad-pause", actorId=actor_low,
               occurrenceId=occ_low, activityId="sustain", phase="occupied", tick=0, elapsed=2)

        b1 = step(g, 1, 16)
        assert any(e["actorId"] == actor_mid and e["kind"] == "sustainedStart" for e in b1)
        occ_mid = g.call("sustainedActivityStatus", actorId=actor_mid)["active"][0]["occurrenceId"]
        assert g.call("reportSustainedActivity", world=world_name, eventId="ev-en-mid", actorId=actor_mid,
                      occurrenceId=occ_mid, activityId="sustain", phase="entered", tick=1)["state"] == "occupied"

        # At tick 7: mid has elapsed=6 (60 + 30 = 90 >= 90 -> endEarly recovered), low has elapsed=7 -> continues!
        step(g, 7, 16)
        dec_mid = g.call("reportSustainedActivity", world=world_name, eventId="ev-occ-mid", actorId=actor_mid,
                         occurrenceId=occ_mid, activityId="sustain", phase="occupied", tick=7, elapsed=6, safeInterrupt=True)
        dec_low = g.call("reportSustainedActivity", world=world_name, eventId="ev-occ-low", actorId=actor_low,
                         occurrenceId=occ_low, activityId="sustain", phase="occupied", tick=7, elapsed=7, safeInterrupt=True)
        assert dec_mid["decision"] == "endEarly" and dec_mid["reason"] == "recovered" and dec_mid["state"] == "releasing"
        assert dec_low["decision"] == "continue" and dec_low["state"] == "occupied"
        assert g.call("reportSustainedActivity", world=world_name, eventId="ev-rel-mid", actorId=actor_mid,
                      occurrenceId=occ_mid, activityId="sustain", phase="released", tick=7, elapsed=6)["state"] == "released"
        g.call("save")

    # Reopen verified, replay observation (no double credit), add obligation, hold releaseBlocked, then release
    with GameConnection(cfg, slot) as g:
        rep = g.call("reportSustainedActivity", world=world_name, eventId="ev-occ-low", actorId=actor_low,
                     occurrenceId=occ_low, activityId="sustain", phase="occupied", tick=7, elapsed=7, safeInterrupt=True)
        assert rep["applied"] is False
        lvls = {l["needId"]: l["level"] for l in g.call("behaviorStatus", actorId=actor_low)["levels"]}
        assert lvls[need_id] == 50

        g.call("setCommitment", actorId=actor_low, goalId="urgent-1", authority="ops", revision=1,
               actionId=action_duty, start=8, end=30, importance=80, targetId=target_work)
        step(g, 8, 16)
        dec_blk = g.call("reportSustainedActivity", world=world_name, eventId="ev-occ-8", actorId=actor_low,
                         occurrenceId=occ_low, activityId="sustain", phase="occupied", tick=8, elapsed=8, safeInterrupt=True)
        assert dec_blk["state"] == "releasing" and dec_blk["decision"] == "endEarly" and dec_blk["reason"] == "obligation"
        assert dec_blk["resume"]["commitmentGoalId"] == "urgent-1"

        step(g, 9, 16)
        still_blk = g.call("reportSustainedActivity", world=world_name, eventId="ev-rblk", actorId=actor_low,
                           occurrenceId=occ_low, activityId="sustain", phase="releaseBlocked", tick=9, elapsed=8, reason="locked")
        assert still_blk["state"] == "releasing"
        b_hold = step(g, 10, 16)
        assert all(e["actorId"] != actor_low or e["kind"] not in ("act", "seek") for e in b_hold)

        assert g.call("reportSustainedActivity", world=world_name, eventId="ev-rel-low", actorId=actor_low,
                      occurrenceId=occ_low, activityId="sustain", phase="released", tick=10, elapsed=8)["state"] == "released"
        b_walk = step(g, 10, 16)
        walk = next(e["step"] for e in b_walk if e["actorId"] == actor_low and e["kind"] in ("seek", "explore"))
        b_await = step(g, 11, 16)
        assert any(e["actorId"] == actor_low and e["kind"] == "awaiting" and e["step"]["token"] == walk["token"] for e in b_await)
        g.call("respondAutonomy", actorId=actor_low, token=walk["token"], success=True)
        b_act = step(g, 11, 16)
        act = next(e["step"] for e in b_act if e["actorId"] == actor_low and e["kind"] == "act")
        assert act["actionId"] == action_duty


def run_sparse_vs_dense(root, GameConnection, cfg):
    levels = []
    for sparse in (False, True):
        slot = root / f"sus-sd-{sparse}.sim"
        with GameConnection(cfg, slot) as g:
            g.call("defineNeed", needId="charge", capacity=100, decay=1)
            g.call("setupAutonomy", execution="host", sites=[dict(siteId="bay", neighbors=[], targets=[])])
            g.call("bindActor", actorId="v", hostKey="v", kind="drone")
            g.call("addNeed", actorId="v", needId="charge", level=25)
            g.call("enrollActor", actorId="v", home="bay", threshold=75)
            g.call("defineSustainedActivity", activityId="charge", version=1, siteId="bay",
                   intervalTicks=2, minDuration=4, maxDuration=20,
                   effectsPerInterval=[dict(needId="charge", delta=10)],
                   checkInterval=2, stopThreshold=85)
            step(g, 0, 16)
            occ = g.call("sustainedActivityStatus", actorId="v")["active"][0]["occurrenceId"]
            g.call("reportSustainedActivity", world="w-sd", eventId="e0", actorId="v",
                   occurrenceId=occ, activityId="charge", phase="entered", tick=0)
            if not sparse:
                for t in (2, 4, 6, 8):
                    step(g, t, 16)
                    g.call("reportSustainedActivity", world="w-sd", eventId=f"ef-{t}", actorId="v",
                           occurrenceId=occ, activityId="charge", phase="occupied", tick=t, elapsed=t, safeInterrupt=True)
            else:
                step(g, 8, 16)
                g.call("reportSustainedActivity", world="w-sd", eventId="es-8", actorId="v",
                       occurrenceId=occ, activityId="charge", phase="occupied", tick=8, elapsed=8, safeInterrupt=True)
            levels.append(g.call("behaviorStatus", actorId="v")["levels"][0]["level"])
    assert levels[0] == levels[1]


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pos_starter", nargs="?")
    parser.add_argument("--starter", dest="opt_starter")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    starter_path = Path(args.opt_starter or args.pos_starter)

    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter_path) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        for enc in ("plain", "br2"):
            for vocab in (
                ("creature", "c_low", "c_mid", "stamina", "den", "meadow", "bed", "forageSpot", "forage"),
                ("vehicle", "v_low", "v_mid", "battery", "charger", "depot", "bay", "dispatch", "haul"),
            ):
                label, a_low, a_mid, n_id, s_rest, s_work, t_rest, t_work, act_id = vocab
                cfg = root / f"cfg-{label}-{enc}.json"
                cfg.write_text(json.dumps(base | dict(world=f"w-{label}-{enc}",
                                                      checkpointEncoding=None if enc == "plain" else "br2")),
                               encoding="utf-8")
                run_vocab_suite(root, GameConnection, cfg, label, a_low, a_mid, n_id, s_rest, s_work, t_rest, t_work, act_id, enc)

        cfg_sd = root / "cfg-sd.json"
        cfg_sd.write_text(json.dumps(base | dict(world="w-sd")), encoding="utf-8")
        run_sparse_vs_dense(root, GameConnection, cfg_sd)
        print("PASS: sustained activities (plain & br2), creature resting & vehicle charging, differential depletion, denied/paused guards, custody/obligation release, sparse/dense parity.")
