"""Spatial regions, contested control, spillover, gating, wakeups, and two-domain contract (#260 V6-S2)."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import step
from check_social import denied

PLAIN_HEADER = b"SocietySim.Host/1\n"


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def verify_modules(dotnet: str) -> None:
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["regions"]["version"] == 1
    reg = next(m for m in info["modules"] if m["id"] == "regions")
    assert reg["regionsVersion"] == 1
    assert reg["requiresModules"] == ["identity"]
    assert set(reg["owns"]) == {"spatialRegions", "territorialControl"}
    expected_ops = {
        "defineRegion", "defineRegionEdge", "updateRegionEdge", "setRegionPolicy",
        "bindRegionSite", "reportRegionPresence", "advanceRegions", "evaluateRegionAccess",
        "regionRoute", "regionStatus",
    }
    assert set(reg["operations"]) == expected_ops


def run_domain_scenario(
    root: Path,
    GameConnection,
    label: str,
    encoding: str,
    vocab: dict,
    dotnet: str,
) -> None:
    # 1. Sparse-vs-dense clock invariance + spillover + hysteresis + gating + wakeups
    slot_sparse = root / f"reg-{label}-{encoding}-sparse.sim"
    slot_dense = root / f"reg-{label}-{encoding}-dense.sim"
    cfg = root / f"reg-{label}-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-reg-{label}-{encoding}",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "regions", "behavior"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gs, GameConnection(cfg, slot_dense, dotnet=dotnet) as gd:
        for g in (gs, gd):
            g.call("beginDeltaFeed", categories=["regions"])
            g.call("defineNeed", needId=vocab["need"], capacity=100, decay=1, weight=3)
            g.call("defineResource", resourceId=vocab["resource"], capacity=100)
            g.call("defineAction", actionId=vocab["action"], version=1, resourceId=vocab["resource"],
                   units=1, duration=2, effects=[{"needId": vocab["need"], "delta": 50}])
            g.call("supplyTarget", targetId=vocab["target"], resourceId=vocab["resource"], units=30, revision=1)
            g.call("setupAutonomy", execution="host", retention=50, sites=[
                {"siteId": vocab["site_a"], "neighbors": [vocab["site_b"]], "targets": []},
                {"siteId": vocab["site_b"], "neighbors": [vocab["site_a"]], "targets": [vocab["target"]]},
            ])
            g.call("bindActor", actorId=vocab["worker"], hostKey=vocab["worker"], kind=vocab["actor_kind"],
                   affiliations=[vocab["aff_a"]], capabilities=["witness"])
            g.call("bindActor", actorId=vocab["rival_actor"], hostKey=vocab["rival_actor"], kind=vocab["actor_kind"],
                   affiliations=[vocab["aff_b"]])
            g.call("addNeed", actorId=vocab["worker"], needId=vocab["need"], level=60)
            g.call("enrollActor", actorId=vocab["worker"], home=vocab["site_a"], threshold=80)

            assert g.call("defineRegion", eventId="r-a", tick=0, regionId=vocab["reg_a"],
                          weight=100, maxInfluence=100, captureThreshold=80, holdThreshold=50,
                          contestThreshold=30, decayPerTick=2, spilloverBps=2000,
                          initialControllerId=vocab["aff_a"], initialInfluence=90,
                          siteIds=[vocab["site_a"]])["applied"]
            assert g.call("defineRegion", eventId="r-b", tick=0, regionId=vocab["reg_b"],
                          weight=100, maxInfluence=100, captureThreshold=80, holdThreshold=50,
                          contestThreshold=30, decayPerTick=2, spilloverBps=0,
                          gateOperations=True, gateTransit=True, allowNeutralAccess=False,
                          initialControllerId=vocab["aff_b"], initialInfluence=85,
                          siteIds=[vocab["site_b"]])["applied"]
            assert g.call("defineRegionEdge", eventId="e-ab", tick=0, edgeId="edge-ab",
                          fromRegionId=vocab["reg_a"], toRegionId=vocab["reg_b"],
                          cost=3, open=True, bidirectional=True)["applied"]

        # Duplicate site across regions must reject atomically
        denied(gs, "bindRegionSite", eventId="dup-site", tick=5, regionId=vocab["reg_a"],
               siteId=vocab["site_b"], action="bind")
        assert gs.call("regionStatus")["tick"] == 0

        # Check denied transit access initially for aff_a worker into hostile reg_b
        acc0 = gs.call("evaluateRegionAccess", actionKind="transit", actorId=vocab["worker"], siteId=vocab["site_b"])
        assert acc0["allowed"] is False and acc0["reason"] == "deniedControlled"
        rt0 = gs.call("regionRoute", fromRegionId=vocab["reg_a"], toRegionId=vocab["reg_b"],
                      actorId=vocab["worker"], respectGating=True)
        assert rt0["reachable"] is False and rt0["blockedReason"] == "deniedTransit"

        # Step gs behavior to tick 3 while reg_b is still controlled by aff_b (hostile -> worker sleeps!)
        ev_0_3 = step(gs, 3, 32)
        assert all(e["actorId"] != vocab["worker"] or e["kind"] == "idle" for e in ev_0_3)

        # reg_a spills +20 aff_a into reg_b every tick (aff_b P=0 => delta(aff_b) = -20 - 2 = -22/tick; delta(aff_a) = +20/tick).
        # At t=0: reg_b has aff_b=85, aff_a=0
        # t=1: aff_b=63, aff_a=20
        # t=2: aff_b=41 (>=30), aff_a=40 (>=30) -> CONTESTED!
        # t=3: aff_b=19 (<30), aff_a=60 (>=30, Hold=50<=60<80, stays CONTESTED!)
        # t=4: aff_b=0, aff_a=80 (>=Capture=80) -> CONTROLLED(aff_a)!
        for t in range(1, 5):
            gd.call("advanceRegions", eventId=f"adv-{t}", tick=t)
        sp_adv = gs.call("advanceRegions", eventId="adv-4", tick=4)
        assert sp_adv["applied"] is True
        assert sp_adv["transitions"][-1]["newState"] == "controlled"
        assert sp_adv["transitions"][-1]["newControllerId"] == vocab["aff_a"]
        assert sp_adv["transitions"][-1]["tick"] == 4

        st_s = gs.call("regionStatus", includeHistory=True)
        st_d = gd.call("regionStatus", includeHistory=True)
        assert st_s == st_d, f"Sparse-vs-dense divergence: {st_s} vs {st_d}"

        # At flip tick 4, worker wakes immediately from sleep and walks to site_b!
        ev_at_4 = step(gs, 4, 32)
        assert any(e["actorId"] == vocab["worker"] and e["kind"] in ("explore", "seek") and e["step"]["destination"] == vocab["site_b"]
                   and e["tick"] == 4 for e in ev_at_4), f"Expected wakeup walk to gated site_b at flip tick 4: {ev_at_4}"

        # Test DeltaFeed and Fork isolation
        deltas = gs.call("pollDeltas", sinceCursor=0, categories=["regions"])
        assert any(d["kind"] == "regionContested" for d in deltas["entries"])
        assert any(d["kind"] == "regionControlled" and d["actorId"] == vocab["aff_a"] for d in deltas["entries"])

        fk = gs.call("forkSession", maxOperations=4, maxTickAdvance=20, readOnly=False)
        gs.call("forkCall", forkId=fk["forkId"], op="updateRegionEdge",
                data={"eventId": "fk-blk", "tick": 5, "edgeId": "edge-ab", "open": False, "blockadeReason": "storm"})
        fk_rt = gs.call("forkCall", forkId=fk["forkId"], op="regionRoute",
                        data={"fromRegionId": vocab["reg_a"], "toRegionId": vocab["reg_b"]})
        assert fk_rt["reachable"] is False and fk_rt["blockedReason"] == "blockaded"
        gs.call("closeFork", forkId=fk["forkId"])

        # Parent edge still open!
        p_rt = gs.call("regionRoute", fromRegionId=vocab["reg_a"], toRegionId=vocab["reg_b"],
                       actorId=vocab["worker"], respectGating=True)
        assert p_rt["reachable"] is True and p_rt["totalCost"] == 3

        gs.call("save")
        gd.call("save")

    # Reload & replay idempotence
    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as g:
        rep = g.call("advanceRegions", eventId="adv-4", tick=4)
        assert rep["applied"] is False and rep["tick"] == 4
        st_reload = g.call("regionStatus", includeHistory=True)
        assert st_reload["tick"] == 4 and len(st_reload["recentTransitions"]) == 4

    # Opt-out parity check (omitting regions produces byte-identical checkpoints)
    opt_a = root / f"reg-opt-{label}-{encoding}-a.sim"
    opt_b = root / f"reg-opt-{label}-{encoding}-b.sim"
    opt_cfg = root / f"reg-opt-{label}-{encoding}.json"
    opt_m = {"version": 1, "world": f"w-opt-{label}-{encoding}", "provides": ["actorIds"], "enable": ["identity"]}
    if encoding == "br2":
        opt_m["checkpointEncoding"] = "br2"
    opt_cfg.write_text(json.dumps(opt_m), encoding="utf-8")
    for p in (opt_a, opt_b):
        with GameConnection(opt_cfg, p, dotnet=dotnet) as g:
            g.call("bindActor", actorId=vocab["worker"], hostKey=vocab["worker"], kind=vocab["actor_kind"])
            g.call("save")
    assert opt_a.read_bytes() == opt_b.read_bytes()

    if encoding == "plain":
        tampered = root / f"reg-{label}-tampered.sim"
        payload_obj = json.loads(slot_sparse.read_bytes().split(b"\n", 1)[1][32:])
        payload_obj["regions"]["regions"][1]["state"] = "neutral"
        payload_obj["regions"]["regions"][1]["controllerId"] = None
        raw, sha = _seal_plain(payload_obj)
        tampered.write_bytes(raw)
        from client import CLI
        proc = subprocess.run(
            [dotnet, CLI, "connect", str(cfg), str(tampered), sha],
            input="", text=True, capture_output=True, check=False,
        )
        assert proc.returncode != 0 and '"ready":true' not in proc.stdout


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pos_starter", nargs="?")
    parser.add_argument("--starter", dest="opt_starter")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    starter_path = Path(args.opt_starter or args.pos_starter)

    vocab_ecology = {
        "need": "pollen_energy", "resource": "nectar", "action": "forage", "target": "clover_patch",
        "site_a": "nest_1", "site_b": "bloom_2", "actor_kind": "pollinator",
        "worker": "bee_1", "rival_actor": "wasp_2",
        "aff_a": "hive_alpha", "aff_b": "swarm_beta",
        "reg_a": "meadow_core", "reg_b": "grove_edge",
    }
    vocab_orbital = {
        "need": "coolant", "resource": "cryo_cell", "action": "vent", "target": "tank_east",
        "site_a": "berth_1", "site_b": "dock_2", "actor_kind": "courier_rig",
        "worker": "rig_7", "rival_actor": "rig_9",
        "aff_a": "relay_syndicate", "aff_b": "free_traders",
        "reg_a": "inner_orbit", "reg_b": "lagrange_hub",
    }

    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter_path) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        for enc in ("plain", "br2"):
            run_domain_scenario(root, GameConnection, "ecology", enc, vocab_ecology, args.dotnet)
            run_domain_scenario(root, GameConnection, "orbital", enc, vocab_orbital, args.dotnet)
        print("PASS: V6-S2 spatial regions (plain & br2), ecology & orbital domains, spillover, hysteresis, sparse-vs-dense invariance, gating/wakeups, fork isolation, parity & tamper rejection.")
