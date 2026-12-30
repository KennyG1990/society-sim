"""End-to-end packaged starter test for V4-S5 discretionary off-duty intents (`discretionaryIntentsVersion: 1`)."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def require(cond, msg="Assertion failed."):
    if not cond:
        raise AssertionError(msg)


def rejected(fn, expected=""):
    try:
        fn()
    except Exception as ex:
        if expected and expected.lower() not in str(ex).lower():
            raise AssertionError(f"Expected error containing '{expected}', got: {ex}")
        return
    raise AssertionError("Expected rejection, call succeeded.")


def run_checks(root: Path, dotnet: str, GameConnection):
    cli_dll = root / "SocietySim.Cli.dll"
    require(cli_dll.exists(), f"Missing SocietySim.Cli.dll in extracted starter: {cli_dll}")

    # 1. Verify capabilities via CLI modules
    mods = json.loads(subprocess.check_output([dotnet, str(cli_dll), "modules"], text=True, encoding="utf-8"))
    require(mods["capabilities"].get("discretionaryIntents") == {"module": "behavior", "version": 1},
            f"Unexpected discretionaryIntents capability: {mods['capabilities'].get('discretionaryIntents')}")

    full_manifest = {
        "version": 1,
        "world": "v4-s5-cli",
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "social", "coalitions", "affect", "memory"],
        "checkpointEncoding": "br2",
        "compaction": {"retainHabitatChanges": 1},
        "requiresCapabilities": {"discretionaryIntents": 1},
    }
    mpath = root / "main.manifest.json"
    slot = root / "main.sim"
    mpath.write_text(json.dumps(full_manifest), encoding="utf-8")

    with GameConnection(mpath, slot, dotnet) as g:
        g.call("beginDeltaFeed", capacity=128)
        g.call("bindActor", hostKey="hk-a1", actorId="a1", kind="resident", tags=["permitted"], capabilities=["witness"])
        g.call("bindActor", hostKey="hk-peer", actorId="peer", kind="resident", capabilities=["witness"])
        g.call("bindActor", hostKey="hk-ost", actorId="ost", kind="resident", capabilities=["witness"])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("defineNeed", needId="calm", capacity=100, decay=1)
        g.call("defineResource", resourceId="tonic", capacity=30)
        g.call("defineAction", actionId="drinkTea", version=1, resourceId="tonic", units=2, duration=2,
               effects=[{"needId": "calm", "delta": 20}], requiredTag="permitted", discretionary=True, reserveFloor=6, divisible=True)
        g.call("supplyTarget", targetId="kettle", resourceId="tonic", units=8, revision=1)
        g.call("addNeed", actorId="a1", needId="energy", level=95)
        g.call("addNeed", actorId="a1", needId="calm", level=92)
        g.call("addNeed", actorId="peer", needId="energy", level=95)
        g.call("addNeed", actorId="ost", needId="energy", level=95)

        g.call("setupAutonomy", sites=[
            {"siteId": "hub", "neighbors": ["plaza", "shunned"], "targets": []},
            {"siteId": "plaza", "neighbors": ["hub"], "targets": ["kettle"], "tags": ["commons"]},
            {"siteId": "shunned", "neighbors": ["hub"], "targets": [], "tags": ["commons"]},
        ], execution="sim")

        g.call("enrollActor", actorId="a1", home="hub", threshold=75, discretionary={
            "enabled": True, "cooldown": 2, "dwellTicks": 2, "socialWeight": 110,
            "gatheringWeight": 80, "selfMaintenanceWeight": 70, "minStockReserve": 4, "gatheringTags": ["commons"]
        })
        g.call("enrollActor", actorId="peer", home="plaza", threshold=75)
        g.call("enrollActor", actorId="ost", home="shunned", threshold=75)

        # Ostracize 'ost' so neither 'ost' nor 'shunned' is visited; give 'peer' positive memory at plaza
        g.call("observe", eventId="see-ost", tick=0, text="ost breached norm", witnesses=["a1"], site="shunned")
        g.call("recordSocial", eventId="ev-ost", tick=0, actorId="a1", kind="see", subject="ost", predicate="conduct", value="breach")
        g.call("defineNorm", eventId="n-1", tick=0, normId="conduct-norm", kind="conduct",
               trustPenalty=15, affinityPenalty=15, ostracismThreshold=1, description="Respect public peace")
        g.call("reportNormBreach", eventId="nb-ost", tick=0, normId="conduct-norm",
               observerId="a1", offenderId="ost", evidenceId="ev-ost")
        g.call("observe", eventId="m-ost", tick=0, text="ost lingers at shunned", witnesses=["a1"],
               site="shunned", kind="social", subject="ost")
        g.call("observe", eventId="m-peer", tick=0, text="chatted pleasantly with peer at plaza", witnesses=["a1"],
               site="plaza", kind="social", subject="peer")

        # Habitat tag edit + invalid duplicate rejected
        require(g.call("reviseHabitat", revision=1, kind="tag", siteId="hub", other="courtyard")["applied"], "tag 1 failed")
        require(g.call("reviseHabitat", revision=2, kind="tag", siteId="hub", other="hearth")["applied"], "tag 2 failed")
        rejected(lambda: g.call("reviseHabitat", revision=3, kind="tag", siteId="hub", other="courtyard"), "Duplicate")

        # Advance 0->4: a1 visits peer at plaza (arrives 1, dwells 1..3), finishes 3, walks back to hub (4)
        g.call("advanceAutonomy", until=4, budget=32, batch=1)
        deltas = g.call("pollDeltas", sinceCursor=0, limit=128)["entries"]
        disc_deltas = [d for d in deltas if str(d.get("kind", "")).startswith("discretionary")]
        require(not any(d.get("siteId") == "shunned" or d.get("referenceId") == "ost" for d in disc_deltas),
                f"Ostracized actor/site leaked into discretionary activity: {disc_deltas}")
        require(any(d.get("kind") == "discretionaryCompleted" and d.get("actorId") == "a1" for d in disc_deltas),
                f"Expected discretionary completion in deltas: {disc_deltas}")

        # Enable selfMaintenance only with cooldown=0; setDiscretionaryPolicy wakes a1 at tick=4 -> walks hub->plaza (4->5) and starts drinkTea (5..7)
        g.call("setDiscretionaryPolicy", actorId="a1", revision=1, policy={
            "enabled": True, "cooldown": 0, "dwellTicks": 2, "socialWeight": 0,
            "gatheringWeight": 0, "selfMaintenanceWeight": 120, "minStockReserve": 4
        })
        g.call("advanceAutonomy", until=6, budget=32, batch=2)
        mid = g.call("autonomyStatus", actorId="a1")["actor"]
        require(mid["place"] == "plaza" and (mid.get("step") or {}).get("actionId") == "drinkTea",
                f"Expected a1 actively running drinkTea at plaza at tick 6: {mid}")
        # Negative control: reportNeedDelta at tick=6 mid-action (elapsed=1) must preempt drinkTea cleanly!
        g.call("reportNeedDelta", world="v4-s5-cli", eventId="drain-1", actorId="a1", needId="energy",
               delta=-25, tick=6, source="env", reason="fatigue", wake=True)
        g.call("advanceAutonomy", until=7, budget=32, batch=3)
        st = g.call("discretionaryStatus", actorId="a1")["actors"][0]
        require(st.get("active") is None and st.get("lastPreemptReason") == "need",
                f"Need deficit failed to preempt discretionary leisure cleanly: {st}")
        # Negative control: scarce stock ReserveFloor=6 -> kettle started at 8, lost 1 unit on interrupt -> 7 >= 6
        tea = g.call("behaviorStatus", actorId="a1", targetId="kettle")["stock"]
        require(tea["units"] == 7 and tea["reserved"] == 0 and tea["units"] >= 6,
                f"Expected partial drinkTea consumption (8->7) preserving ReserveFloor=6: {tea}")
        g.call("save")

    # 2. Reconnect & verify br2 persistence
    with GameConnection(mpath, slot, dotnet) as g:
        st = g.call("discretionaryStatus", actorId="a1")["actors"][0]
        require(st.get("revision") == 1 and len(st.get("preferences", [])) >= 1,
                f"Reload lost discretionary state/preferences: {st}")

    # 3. Mixed execution non-forgery & hostInterruptSuggested
    mixed_manifest = {
        "version": 1,
        "world": "v4-s5-cli-mixed",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
        "requiresCapabilities": {"discretionaryIntents": 1},
    }
    mm_path = root / "mixed.manifest.json"
    mm_slot = root / "mixed.sim"
    mm_path.write_text(json.dumps(mixed_manifest), encoding="utf-8")
    with GameConnection(mm_path, mm_slot, dotnet) as g:
        g.call("bindActor", hostKey="hk-w1", actorId="w1", kind="worker", tags=["p"])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineResource", resourceId="tonic", capacity=20)
        g.call("defineAction", actionId="loungeAct", version=1, resourceId="tonic", units=4, duration=4,
               effects=[{"needId": "energy", "delta": 12}], requiredTag="p", discretionary=True, divisible=True)
        g.call("supplyTarget", targetId="urn", resourceId="tonic", units=10, revision=1)
        g.call("addNeed", actorId="w1", needId="energy", level=90)
        g.call("setupAutonomy", sites=[{"siteId": "hub", "neighbors": [], "targets": ["urn"]}], execution="mixed")
        g.call("defineProcedure", id="p1", version=1, operations=[{"id": "op1", "input": "raw", "output": "done", "duration": 1}])
        g.call("enrollActor", actorId="w1", home="hub", threshold=75, discretionary={
            "enabled": True, "socialWeight": 0, "gatheringWeight": 0, "selfMaintenanceWeight": 100
        })
        sid = g.call("executionStatus")["sessionId"]
        require(g.call("setExecutor", sessionId=sid, actorId="w1", executor="host", revision=1, batch=0, turns=0)["applied"], "setExecutor failed")
        ev0 = g.call("advanceAutonomy", until=0, budget=16, batch=1, sessionId=sid)["events"][0]
        require(ev0["kind"] == "act" and ev0["step"]["actionId"] == "loungeAct", f"Expected host act: {ev0}")
        g.call("advanceAutonomy", until=1, budget=16, batch=2, sessionId=sid)
        g.call("postShortageOrder", ticketId="st-m", orderId="ord-m", subjectId="sub-m", quantity=1,
               condition="raw", procedureId="p1", version=1, final="done", destination="hub",
               authority="auth", deadline=20, importance=20)
        dv = g.call("discretionaryStatus", actorId="w1", activeOnly=True)["actors"][0]
        require(dv.get("hostInterruptSuggested") is True and dv.get("preemptReason") == "shortage",
                f"Expected hostInterruptSuggested=True and preemptReason='shortage': {dv}")
        require(g.call("autonomyStatus", actorId="w1")["actor"]["step"]["token"] == ev0["step"]["token"],
                "Host step token unexpectedly altered.")

    # 4. Opt-out bit-identical parity on CLI starter
    min_manifest = {
        "version": 1, "world": "v4-s5-opt", "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"]
    }
    hashes = []
    for tag in ("o1", "o2"):
        om = root / f"{tag}.manifest.json"
        os_path = root / f"{tag}.sim"
        om.write_text(json.dumps(min_manifest), encoding="utf-8")
        with GameConnection(om, os_path, dotnet) as g:
            g.call("bindActor", hostKey="hk1", actorId="w1", kind="worker", tags=["p"])
            g.call("defineNeed", needId="n", capacity=100, decay=1)
            g.call("defineResource", resourceId="r", capacity=20)
            g.call("defineAction", actionId="act", version=1, resourceId="r", units=2, duration=2,
                   effects=[{"needId": "n", "delta": 20}], requiredTag="p")
            g.call("supplyTarget", targetId="t", resourceId="r", units=10, revision=1)
            g.call("addNeed", actorId="w1", needId="n", level=85)
            g.call("setupAutonomy", sites=[{"siteId": "s1", "neighbors": [], "targets": ["t"]}])
            g.call("enrollActor", actorId="w1", home="s1", threshold=75)
            g.call("advanceAutonomy", until=5, budget=16, batch=1)
            g.call("save")
        hashes.append(hashlib.sha256(os_path.read_bytes()).hexdigest())
    require(hashes[0] == hashes[1], f"Opt-out CLI checkpoints diverged: {hashes}")

    check_company(root, dotnet, GameConnection, mods)
    print("PASS: V4-S5 discretionary intents CLI starter suite (all 3 modes, exclusions, reserveFloor, need preemption, mixed HostInterruptSuggested, br2 reload, opt-out parity).")


def check_company(root, dotnet, GameConnection, mods):
    """Ben likes Ada and goes along to the well and back, over the same lines that a host sends (#668)."""
    behavior = next(m for m in mods["modules"] if m["id"] == "behavior")
    require(behavior["companyVersion"] == 1, f"Unexpected companyVersion: {behavior.get('companyVersion')}")
    config, slot = root / "company.json", root / "company.sim"
    config.write_text(json.dumps({"version": 1, "world": "company", "provides": ["actorIds", "opportunities", "actionOutcomes"], "enable": ["identity", "behavior", "social"]}), encoding="utf-8")
    with GameConnection(config, slot, dotnet) as g:
        g.call("defineNeed", needId="water", capacity=100, decay=2)
        g.call("defineResource", resourceId="water", capacity=1000)
        g.call("defineAction", actionId="drink", version=1, resourceId="water", units=1, duration=3, effects=[{"needId": "water", "delta": 60}])
        g.call("supplyTarget", targetId="spring", resourceId="water", units=900, revision=1)
        g.call("setupAutonomy", sites=[{"siteId": "home", "neighbors": ["well"], "targets": []}, {"siteId": "well", "neighbors": ["home"], "targets": ["spring"]}])
        for revision, (here, there) in enumerate((("home", "well"), ("well", "home")), 1):
            g.call("reviseHabitat", revision=revision, kind="connect", siteId=here, other=there, cost=3)
        for who, level in (("ada", 60), ("ben", 100)):
            g.call("bindActor", hostKey=who, actorId=who, kind="person")
            g.call("addNeed", actorId=who, needId="water", level=level)
        free = {"enabled": True, "socialWeight": 0, "gatheringWeight": 0, "selfMaintenanceWeight": 0, "companyWeight": 100}
        g.call("enrollActor", actorId="ada", home="home", threshold=75)
        rejected(lambda: g.call("enrollActor", actorId="ben", home="home", threshold=50, discretionary=free | {"companyWeight": 201}))
        g.call("enrollActor", actorId="ben", home="home", threshold=50, discretionary=free)
        g.call("recordSocial", eventId="like", tick=0, actorId="ben", kind="bond", other="ada", affinity=50)
        g.call("advanceAutonomy", until=1, budget=64, batch=1)
        actors = [g.call("autonomyStatus", actorId=who)["actor"] for who in ("ada", "ben")]
        require(all(a["step"]["destination"] == "well" for a in actors) and actors[0]["step"]["dueTick"] == actors[1]["step"]["dueTick"], f"They don't set out together: {actors}")
        active = g.call("discretionaryStatus", actorId="ben")["actors"][0]["active"]
        require(active["kind"] == "goAlong" and active["peerActorId"] == "ada" and active["targetSiteId"] == "well" and "together" not in active, f"Unexpected intent: {active}")
        g.call("advanceAutonomy", until=4, budget=64, batch=2)
        active = g.call("discretionaryStatus", actorId="ben")["actors"][0]["active"]
        require(active["together"] is True, f"They've come there together: {active}")
        g.call("save")
    with GameConnection(config, slot, dotnet) as g:
        require(g.call("discretionaryStatus", actorId="ben")["actors"][0]["active"] == active, "Opening changed it.")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("starter", nargs="?", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as td:
        tmp = Path(td)
        starter = args.starter
        if starter is None:
            repo = Path(__file__).resolve().parents[1]
            starter = tmp / "starter.zip"
            subprocess.check_call([sys.executable, str(repo / "tools/build_starter.py"), str(starter)], cwd=repo)
        root = tmp / "extracted"
        with ZipFile(starter) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection

        run_checks(root, args.dotnet, GameConnection)
