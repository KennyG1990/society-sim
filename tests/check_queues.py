"""Concurrent facility queues, capability DAGs, conserved escrow, rates, wakeups & two-genre contract (#263 V6-S5)."""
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
    assert info["capabilities"]["queues"]["version"] == 1
    q = next(m for m in info["modules"] if m["id"] == "queues")
    assert q["queuesVersion"] == 1
    assert q["requiresModules"] == ["identity"]
    assert set(q["owns"]) == {"facilityQueues", "capabilityTrees"}
    expected_ops = {
        "defineCapability", "setCapabilityGrant", "defineFacility", "setFacilityRate",
        "defineQueueRecipe", "enqueueFacilityItem", "manageQueueItem", "advanceQueues",
        "evaluateCapabilities", "queueStatus",
    }
    assert set(q["operations"]) == expected_ops


def run_domain_scenario(
    root: Path,
    GameConnection,
    label: str,
    encoding: str,
    vocab: dict,
    dotnet: str,
) -> None:
    slot_sparse = root / f"q-{label}-{encoding}-sparse.sim"
    slot_dense = root / f"q-{label}-{encoding}-dense.sim"
    cfg = root / f"q-{label}-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-q-{label}-{encoding}",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "queues", "behavior"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gs, GameConnection(cfg, slot_dense, dotnet=dotnet) as gd:
        for g in (gs, gd):
            g.call("beginDeltaFeed", categories=["queues"])
            g.call("defineNeed", needId=vocab["need"], capacity=100, decay=1, weight=3)
            g.call("defineResource", resourceId=vocab["resource"], capacity=100)
            g.call("defineAction", actionId=vocab["action"], version=1, resourceId=vocab["resource"],
                   units=1, duration=2, effects=[{"needId": vocab["need"], "delta": 40}])
            g.call("supplyTarget", targetId=vocab["target"], resourceId=vocab["resource"], units=30, revision=1)
            g.call("setupAutonomy", execution="host", retention=50, sites=[
                {"siteId": vocab["site_a"], "neighbors": [vocab["site_b"]], "targets": [vocab["target"]]},
                {"siteId": vocab["site_b"], "neighbors": [vocab["site_a"]], "targets": []},
            ])
            g.call("bindActor", actorId=vocab["worker"], hostKey=vocab["worker"], kind=vocab["actor_kind"],
                   affiliations=[vocab["aff_a"]])
            g.call("bindActor", actorId=vocab["rival"], hostKey=vocab["rival"], kind=vocab["actor_kind"],
                   affiliations=[vocab["aff_b"]])
            g.call("addNeed", actorId=vocab["worker"], needId=vocab["need"], level=95)
            g.call("enrollActor", actorId=vocab["worker"], home=vocab["site_a"], threshold=50)

            assert g.call("defineCapability", eventId="dc-root", tick=0, capabilityId=vocab["cap_root"],
                          category="core", active=True)["applied"]
            assert g.call("defineCapability", eventId="dc-leaf", tick=0, capabilityId=vocab["cap_leaf"],
                          prerequisites=[vocab["cap_root"]], category="advanced", active=True)["applied"]
            assert g.call("setCapabilityGrant", eventId="sg-root", tick=0, grantId="gr-aff-root",
                          scope="affiliation", scopeId=vocab["aff_a"], capabilityId=vocab["cap_root"],
                          granted=True)["applied"]
            assert g.call("setCapabilityGrant", eventId="sg-rival", tick=0, grantId="gr-rival-act",
                          scope="actor", scopeId=vocab["rival"], capabilityId=vocab["cap_root"],
                          granted=True)["applied"]

            assert g.call("defineFacility", eventId="df-a", tick=0, facilityId=vocab["fac_a"],
                          facilityKind=vocab["fac_kind"], concurrencySlots=1, maxQueueDepth=8,
                          baseRateBps=10_000, enabled=True, paused=False,
                          affiliationId=vocab["aff_a"], siteId=vocab["site_a"], regionId=vocab["reg_a"],
                          actorId=vocab["worker"])["applied"]
            assert g.call("defineFacility", eventId="df-b", tick=0, facilityId=vocab["fac_b"],
                          facilityKind=vocab["fac_kind"], concurrencySlots=1, maxQueueDepth=4,
                          baseRateBps=10_000, enabled=True, paused=False,
                          affiliationId=vocab["aff_b"], siteId=vocab["site_b"], actorId=vocab["rival"])["applied"]

            assert g.call("defineQueueRecipe", eventId="dr-a", tick=0, recipeId=vocab["rec_a"],
                          facilityKind=vocab["fac_kind"], workRequired=10,
                          requiredCapabilities=[vocab["cap_root"]],
                          grantsCapabilityId=vocab["cap_leaf"], grantsScope="affiliation",
                          escrowCosts=[{"resourceKind": vocab["escrow_res"], "amount": 40}],
                          cancelRefundBps=7500, outputKind=vocab["rec_a"], outputQuantity=1)["applied"]
            assert g.call("defineQueueRecipe", eventId="dr-b", tick=0, recipeId=vocab["rec_b"],
                          facilityKind=vocab["fac_kind"], workRequired=6,
                          requiredCapabilities=[vocab["cap_leaf"]],
                          escrowCosts=[{"resourceKind": vocab["escrow_res"], "amount": 20}],
                          cancelRefundBps=5000, outputKind=vocab["rec_b"], outputQuantity=2)["applied"]

            assert g.call("setFacilityRate", eventId="mr-reg", tick=0, modifierId="mod-reg",
                          scope="region", scopeId=vocab["reg_a"], facilityKind=vocab["fac_kind"],
                          rateMultiplierBps=20_000, untilTick=5)["applied"]

            assert g.call("enqueueFacilityItem", eventId="enq-1", tick=0, itemId="item-1",
                          facilityId=vocab["fac_a"], recipeId=vocab["rec_a"], priority=100)["applied"]
            assert g.call("enqueueFacilityItem", eventId="enq-cancel", tick=0, itemId="item-cancel",
                          facilityId=vocab["fac_a"], recipeId=vocab["rec_a"], priority=10)["applied"]
            assert g.call("enqueueFacilityItem", eventId="enq-2", tick=0, itemId="item-2",
                          facilityId=vocab["fac_a"], recipeId=vocab["rec_b"], priority=50,
                          requireCapabilitiesOnEnqueue=False)["applied"]

        # Cycle detection must reject atomically
        denied(gs, "defineCapability", eventId="cyc", tick=0, capabilityId=vocab["cap_root"],
               prerequisites=[vocab["cap_leaf"]])
        assert gs.call("queueStatus")["tick"] == 0

        # Cancel item-cancel -> 75% refunded, 25% forfeited
        for g in (gs, gd):
            assert g.call("manageQueueItem", eventId="m-can", tick=0, itemId="item-cancel",
                          action="cancel", reason="reallocated")["applied"]

        # Step worker into sleep at tick 1 before capability completes
        step(gs, 1, 16)
        step(gd, 1, 16)
        pre_due = gs.call("autonomyStatus", actorId=vocab["worker"])["actor"]["due"]
        assert pre_due >= 15, f"Expected worker sleeping before completion, due={pre_due}"

        # Compare sparse jump vs 1-tick dense steps up to tick 15
        # With rate 2.0x for t=0..5 (work=10/10 done -> item-1 finishes at t=5!)
        # At t=5: item-1 completes, grants cap_leaf, item-2 resumes & starts, finishes at 5+6=11!
        for t in range(1, 16):
            gd.call("advanceQueues", eventId=f"adv-{t}", tick=t)
        sp_res = gs.call("advanceQueues", eventId="adv-15", tick=15)
        assert sp_res["applied"] is True
        assert any(tr["kind"] == "capabilityGranted" and tr["capabilityId"] == vocab["cap_leaf"] and tr["tick"] == 5
                   for tr in sp_res["transitions"])

        st_s = gs.call("queueStatus", includeTerminal=True, includeHistory=True)
        st_d = gd.call("queueStatus", includeTerminal=True, includeHistory=True)
        assert st_s == st_d, f"Sparse-vs-dense divergence: {st_s} vs {st_d}"

        it1 = next(it for it in st_s["items"] if it["itemId"] == "item-1")
        itc = next(it for it in st_s["items"] if it["itemId"] == "item-cancel")
        it2 = next(it for it in st_s["items"] if it["itemId"] == "item-2")
        assert it1["status"] == "completed" and it1["completedTick"] == 5
        assert it1["escrow"][0]["consumed"] == 40 and it1["escrow"][0]["refunded"] == 0
        assert itc["status"] == "cancelled" and itc["escrow"][0]["refunded"] == 30 and itc["escrow"][0]["forfeited"] == 10
        assert it2["status"] == "completed" and it2["completedTick"] == 11

        # Wakeup occurred on completion/unlock
        woken_due = gs.call("autonomyStatus", actorId=vocab["worker"])["actor"]["due"]
        assert woken_due < pre_due and woken_due <= 15, f"Expected behavior wakeup for worker, due={woken_due} (was {pre_due})"

        # Affiliation isolation on status and evaluateCapabilities
        aff_a_st = gs.call("queueStatus", affiliationId=vocab["aff_a"])
        assert [f["facilityId"] for f in aff_a_st["facilities"]] == [vocab["fac_a"]]
        assert all(gr["grantId"] != "gr-rival-act" for gr in aff_a_st["grants"])
        cross_eval = gs.call("evaluateCapabilities", affiliationId=vocab["aff_a"], actorId=vocab["rival"])
        assert cross_eval["unlockedCapabilities"] == [] and cross_eval["checks"] == []

        # DeltaFeed check
        deltas = gs.call("pollDeltas", sinceCursor=0, categories=["queues"])
        assert any(e["kind"] == "capabilityGranted" and e["subjectId"] == vocab["cap_leaf"] for e in deltas["entries"])

        # Fork isolation check
        fk = gs.call("forkSession", maxOperations=4, maxTickAdvance=20, readOnly=False)
        gs.call("forkCall", forkId=fk["forkId"], op="enqueueFacilityItem", data={
            "eventId": "fk-enq", "tick": 15, "itemId": "it-fork",
            "facilityId": vocab["fac_a"], "recipeId": vocab["rec_a"],
        })
        gs.call("closeFork", forkId=fk["forkId"])
        assert all(it["itemId"] != "it-fork"
                   for it in gs.call("queueStatus", includeTerminal=True)["items"])

        gs.call("save")
        gd.call("save")

    # Reload & replay idempotency
    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gr:
        rep = gr.call("advanceQueues", eventId="adv-15", tick=15)
        assert rep["applied"] is False and rep["tick"] == 15
        ev_chk = gr.call("evaluateCapabilities", facilityId=vocab["fac_a"])
        assert vocab["cap_leaf"] in ev_chk["unlockedCapabilities"]

    # Inner-digest tamper rejection on plain save
    if encoding == "plain":
        raw = slot_sparse.read_bytes()
        nl = raw.index(b"\n")
        payload_obj = json.loads(raw[nl + 1 + 32:].decode("utf-8"))
        payload_obj["queues"]["tick"] = 999
        sealed, sha = _seal_plain(payload_obj)
        tamper_slot = root / f"q-{label}-tamper.sim"
        tamper_slot.write_bytes(sealed)
        from client import CLI
        proc = subprocess.run(
            [dotnet, CLI, "connect", str(cfg), str(tamper_slot), sha],
            input="", text=True, capture_output=True, check=False,
        )
        assert proc.returncode != 0 and '"ready":true' not in proc.stdout

    # Opt-out byte parity (omitting queues produces byte-identical checkpoints)
    opt_a = root / f"q-opt-{label}-{encoding}-a.sim"
    opt_b = root / f"q-opt-{label}-{encoding}-b.sim"
    cfg_opt = root / f"q-opt-{label}-{encoding}.json"
    opt_manifest = {
        "version": 1,
        "world": f"w-q-opt-{label}-{encoding}",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
    }
    if encoding == "br2":
        opt_manifest["checkpointEncoding"] = "br2"
    cfg_opt.write_text(json.dumps(opt_manifest), encoding="utf-8")
    for p in (opt_a, opt_b):
        with GameConnection(cfg_opt, p, dotnet=dotnet) as g:
            g.call("defineNeed", needId=vocab["need"], capacity=100, decay=1, weight=3)
            g.call("defineResource", resourceId=vocab["resource"], capacity=100)
            g.call("defineAction", actionId=vocab["action"], version=1, resourceId=vocab["resource"],
                   units=1, duration=2, effects=[{"needId": vocab["need"], "delta": 40}])
            g.call("supplyTarget", targetId=vocab["target"], resourceId=vocab["resource"], units=20, revision=1)
            g.call("setupAutonomy", execution="host", retention=50, sites=[
                {"siteId": vocab["site_a"], "neighbors": [], "targets": [vocab["target"]]},
            ])
            g.call("bindActor", actorId=vocab["worker"], hostKey=vocab["worker"], kind=vocab["actor_kind"])
            g.call("addNeed", actorId=vocab["worker"], needId=vocab["need"], level=70)
            g.call("enrollActor", actorId=vocab["worker"], home=vocab["site_a"], threshold=80)
            step(g, 8, 16)
            g.call("save")
    assert opt_a.read_bytes() == opt_b.read_bytes()


def main() -> None:
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pos_starter", nargs="?")
    parser.add_argument("--starter", dest="opt_starter")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    raw_starter = args.opt_starter or args.pos_starter
    if not raw_starter:
        raise SystemExit("Starter zip path is required.")
    starter_path = Path(raw_starter)

    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        starter_dir = root / "starter"
        with ZipFile(starter_path) as zf:
            zf.extractall(starter_dir)
        sys.path.insert(0, str(starter_dir))
        from client import GameConnection

        verify_modules(args.dotnet)

        botanical = {
            "need": "hydration", "resource": "nutrient", "action": "irrigate", "target": "cistern",
            "actor_kind": "gardener", "aff_a": "greenhouse-coop", "aff_b": "orchard-syndicate",
            "worker": "botanist-1", "rival": "pruner-1", "site_a": "nursery-a", "site_b": "nursery-b",
            "reg_a": "terraces", "fac_a": "propagator-1", "fac_b": "propagator-2", "fac_kind": "propagator",
            "cap_root": "soil-prep", "cap_leaf": "hybrid-grafting",
            "rec_a": "seedling-tray", "rec_b": "graft-stock", "escrow_res": "compost",
        }
        orbital = {
            "need": "power", "resource": "coolant", "action": "recharge", "target": "manifold",
            "actor_kind": "technician", "aff_a": "dock-union", "aff_b": "salvage-corp",
            "worker": "rigger-1", "rival": "welder-1", "site_a": "gantry-1", "site_b": "gantry-2",
            "reg_a": "low-orbit", "fac_a": "lathe-1", "fac_b": "lathe-2", "fac_kind": "lathe",
            "cap_root": "vac-sealing", "cap_leaf": "alloy-sintering",
            "rec_a": "hull-plate", "rec_b": "thruster-ring", "escrow_res": "titanium",
        }

        for enc in ("plain", "br2"):
            run_domain_scenario(root, GameConnection, "botanical", enc, botanical, args.dotnet)
            run_domain_scenario(root, GameConnection, "orbital", enc, orbital, args.dotnet)

    print("PASS: check_queues two-genre starter CLI contract (plain & br2, parity, DAG, escrow, isolation & tamper).")


if __name__ == "__main__":
    main()
