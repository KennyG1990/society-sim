"""Host-attested encounter accounting, posture rules, multi-party diplomacy & two-genre contract (#264 V6-S6)."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import step

PLAIN_HEADER = b"SocietySim.Host/1\n"


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def verify_modules(dotnet: str) -> None:
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["diplomacy"]["version"] == 1
    mod = next(m for m in info["modules"] if m["id"] == "diplomacy")
    assert mod["diplomacyVersion"] == 1
    assert mod["requiresModules"] == ["identity"]
    assert set(mod["owns"]) == {"encounters", "postureRules", "diplomaticTreaties"}
    expected_ops = {
        "defineDiplomaticTreaty", "reportTreatyBreach", "definePostureRule",
        "recordEncounter", "setCohesionState", "advanceDiplomacy",
        "evaluatePosture", "evaluateDiplomacyAccess", "diplomacyStatus",
    }
    assert set(mod["operations"]) == expected_ops


def run_domain_scenario(
    root: Path,
    GameConnection,
    label: str,
    encoding: str,
    vocab: dict,
    dotnet: str,
) -> None:
    slot_sparse = root / f"dip-{label}-{encoding}-sparse.sim"
    slot_dense = root / f"dip-{label}-{encoding}-dense.sim"
    cfg = root / f"dip-{label}-{encoding}.json"
    manifest = {
        "version": 1,
        "world": f"w-dip-{label}-{encoding}",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "command", "regions", "sensors", "supply", "diplomacy"],
    }
    if encoding == "br2":
        manifest["checkpointEncoding"] = "br2"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gs, \
         GameConnection(cfg, slot_dense, dotnet=dotnet) as gd:
        for g in (gs, gd):
            g.call("beginDeltaFeed", categories=["diplomacy"], capacity=128)
            g.call("defineNeed", needId=vocab["need"], capacity=100, decay=1, weight=3)
            g.call("defineResource", resourceId=vocab["resource"], capacity=100)
            g.call("defineAction", actionId=vocab["action"], version=1, resourceId=vocab["resource"],
                   units=1, duration=2, effects=[{"needId": vocab["need"], "delta": 40}])
            g.call("supplyTarget", targetId=vocab["target"], resourceId=vocab["resource"], units=20, revision=1)
            g.call("setupAutonomy", execution="host", retention=60, sites=[
                {"siteId": vocab["site_a"], "neighbors": [vocab["site_b"]], "targets": [vocab["target"]]},
                {"siteId": vocab["site_b"], "neighbors": [vocab["site_a"]], "targets": []},
            ])
            g.call("defineRegion", eventId="reg-1", tick=0, regionId=vocab["reg_a"], siteIds=[vocab["site_a"]])

            g.call("bindActor", actorId=vocab["actor_a1"], hostKey=vocab["actor_a1"],
                   kind=vocab["actor_kind"], affiliations=[vocab["aff_a"]])
            g.call("bindActor", actorId=vocab["actor_a2"], hostKey=vocab["actor_a2"],
                   kind=vocab["actor_kind"], affiliations=[vocab["aff_a"]])
            g.call("bindActor", actorId=vocab["actor_b1"], hostKey=vocab["actor_b1"],
                   kind=vocab["actor_kind"], affiliations=[vocab["aff_b"]])
            g.call("bindActor", actorId=vocab["actor_c1"], hostKey=vocab["actor_c1"],
                   kind=vocab["actor_kind"], affiliations=[vocab["aff_c"]])
            g.call("bindActor", actorId=vocab["witness"], hostKey=vocab["witness"],
                   kind=vocab["actor_kind"], affiliations=[vocab["aff_c"]])

            for aid in (vocab["actor_a1"], vocab["actor_b1"], vocab["actor_c1"]):
                g.call("addNeed", actorId=aid, needId=vocab["need"], level=92)
            g.call("enrollActor", actorId=vocab["actor_a1"], home=vocab["site_a"], threshold=50)
            g.call("enrollActor", actorId=vocab["actor_b1"], home=vocab["site_b"], threshold=50)
            g.call("enrollActor", actorId=vocab["actor_c1"], home=vocab["site_b"], threshold=50)
            step(g, 1)

            # Command + supply + sensor setup for live integrated posture checks
            g.call("defineCommandGroup", eventId="cmd-a", tick=0, groupId=vocab["group_a"],
                   leaderId=vocab["actor_a1"], affiliationId=vocab["aff_a"],
                   members=[{"actorId": vocab["actor_a2"], "roleTag": "crew"}],
                   siteId=vocab["site_a"])
            g.call("defineSupplyNode", eventId="sn-a", tick=0, nodeId=vocab["node_a"],
                   kind="depot", supplyKind=vocab["supply_kind"], capacityPerTick=0,
                   affiliationId=vocab["aff_a"], siteId=vocab["site_a"])
            g.call("registerSupplyConsumer", eventId="sc-a", tick=0, consumerId=vocab["cons_a"],
                   nodeId=vocab["node_a"], supplyKind=vocab["supply_kind"],
                   baseConsumptionPerTick=25, bufferCapacity=100, initialBuffer=70, targetBuffer=100,
                   groupId=vocab["group_a"], affiliationId=vocab["aff_a"], siteId=vocab["site_a"])

            # Multi-party treaties:
            # 1) 3-party pact (allowTransit=true, allowTrade=true, allowSharedAccess=true) until tick 20
            g.call("defineDiplomaticTreaty", eventId="tr-3p", tick=0, treatyId="pact-tripartite",
                   action="establish", relation="pact",
                   memberAffiliations=[vocab["aff_a"], vocab["aff_b"], vocab["aff_c"]],
                   breachPolicy="terminateToHostile", noticeTicks=3, untilTick=20,
                   reason="shared-corridor-accord")
            # 2) Bilateral truce between A and B until tick 6
            g.call("defineDiplomaticTreaty", eventId="tr-truce", tick=0, treatyId="truce-ab",
                   action="establish", relation="truce",
                   memberAffiliations=[vocab["aff_a"], vocab["aff_b"]],
                   untilTick=6, reason="temporary-armistice")
            # 3) Posture rules: rival private rule on B + aff_a rule
            g.call("definePostureRule", eventId="pr-a", tick=0, ruleId="rule-aff-a",
                   scope="affiliation", scopeId=vocab["aff_a"], priority=200,
                   defaultPosture="patrol", disengagePosture="withdraw",
                   minCohesion=55, maxAttritionBps=2500, minMorale=-20, minSupplyRatioBps=5000,
                   hostileContactTrigger=True, requiredReadinessTags=["fueled"],
                   fallbackSiteId=vocab["site_b"])
            g.call("definePostureRule", eventId="pr-b", tick=0, ruleId="rule-secret-b",
                   scope="affiliation", scopeId=vocab["aff_b"], priority=300,
                   defaultPosture="advance", disengagePosture="evade")

        # Initial access check at t=0: A->B has live truce (allowTrade=false) + pact (allowTrade=true) => allowed by grant
        acc0 = gs.call("evaluateDiplomacyAccess", fromId=vocab["actor_a1"], toId=vocab["actor_b1"], actionKind="trade")
        assert acc0["allowed"] is True and acc0["reason"] == "allowedByTreaty"

        # Initial posture check at t=0 (supply 70/100=7000 bps >= 5000, no hostile sensors, cohesion 100)
        p0 = gs.call("evaluatePosture", actorId=vocab["actor_a1"], readinessTags=["fueled"])
        assert p0["recommendedPosture"] == "patrol" and p0["disengageTriggered"] is False
        assert p0["winningRuleId"] == "rule-aff-a"

        # Missing readiness tag forces disengage
        p0_unread = gs.call("evaluatePosture", actorId=vocab["actor_a1"], readinessTags=[])
        assert p0_unread["disengageTriggered"] is True and "missingReadiness" in p0_unread["triggeredReasons"]
        assert p0_unread["recommendedPosture"] == "withdraw" and p0_unread["fallbackSiteId"] == vocab["site_b"]

        # Record encounter at tick 2 where aff_b initiates hostile action against aff_a -> auto-detect breaches pact & truce
        # Notice terminateToHostile breaks pact-tripartite and establishes synthetic hostile treaty for (aff_b, aff_a)
        for g in (gs, gd):
            g.call("recordEncounter", eventId="enc-1", tick=2, encounterId="clash-alpha",
                   category="interdiction", outcome="repelled",
                   siteId=vocab["site_a"], regionId=vocab["reg_a"],
                   witnessActorIds=[vocab["witness"]],
                   autoDetectBreaches=True,
                   sides=[
                       {"affiliationId": vocab["aff_a"], "result": "hold", "attritionBps": 3200,
                        "strainDelta": 25, "cohesionDelta": -50, "moraleDelta": -15,
                        "participantActorIds": [vocab["actor_a2"]]},
                       {"affiliationId": vocab["aff_b"], "result": "repelled", "attritionBps": 1800,
                        "strainDelta": 20, "cohesionDelta": -25, "moraleDelta": -20,
                        "initiator": True, "participantActorIds": [vocab["actor_b1"]]},
                   ])
            # Report hostile sensor contact at site_a referencing actor_b1 (now hostile via synthetic treaty)
            g.call("reportSensorDetection", eventId="det-b1", tick=2, trackId="trk-hostile-1",
                   affiliationId=vocab["aff_a"], fidelity="identified", confidence=90,
                   siteId=vocab["site_a"], subjectId=vocab["actor_b1"], category="contact")
            # Drain supply buffer below threshold (70 - 2*25 = 20 => 2000 < 5000 bps)
            g.call("advanceSupply", eventId="sup-adv", tick=2)

        # Posture at tick 2 must trigger multiple live reasons (lowCohesion, highAttrition, lowSupply, hostileContact, triagePending)
        p2 = gs.call("evaluatePosture", actorId=vocab["actor_a2"], readinessTags=["fueled"])
        assert p2["disengageTriggered"] is True and p2["triageRecommended"] is True
        assert p2["recommendedPosture"] == "withdraw"
        for expected_reason in ("lowCohesion", "highAttrition", "lowSupply", "hostileContact", "triagePending"):
            assert expected_reason in p2["triggeredReasons"], f"Missing {expected_reason} in {p2['triggeredReasons']}"

        # Synthetic hostile treaty now hard-blocks A<->B access; A<->C remains neutralDefault (transit allowed)
        acc_ab = gs.call("evaluateDiplomacyAccess", fromId=vocab["aff_a"], toId=vocab["aff_b"], actionKind="trade")
        assert acc_ab["allowed"] is False and acc_ab["effectiveRelation"] == "hostile"
        assert acc_ab["reason"] == "blockedByTreaty"
        acc_ac = gs.call("evaluateDiplomacyAccess", fromId=vocab["aff_a"], toId=vocab["aff_c"], actionKind="transit")
        assert acc_ac["allowed"] is True and acc_ac["reason"] == "neutralDefault"

        # Establish a new treaty with notice ticks, test giveNotice / cancelNotice / suspend / resume / untilTick expiry
        for g in (gs, gd):
            g.call("defineDiplomaticTreaty", eventId="tr-ac-est", tick=3, treatyId="accord-ac",
                   action="establish", relation="pact",
                   memberAffiliations=[vocab["aff_a"], vocab["aff_c"]],
                   noticeTicks=4, untilTick=14, breachPolicy="suspend")
            g.call("defineDiplomaticTreaty", eventId="tr-ac-susp", tick=4, treatyId="accord-ac", action="suspend")
            g.call("defineDiplomaticTreaty", eventId="tr-ac-res", tick=5, treatyId="accord-ac", action="resume")
            g.call("defineDiplomaticTreaty", eventId="tr-ac-not", tick=6, treatyId="accord-ac", action="giveNotice")
            g.call("defineDiplomaticTreaty", eventId="tr-ac-can", tick=7, treatyId="accord-ac", action="cancelNotice")
            # Direct cohesion boost + triage clear on actor_a2 so recovery rates take over cleanly
            g.call("setCohesionState", eventId="coh-fix", tick=8, scope="actor", scopeId=vocab["actor_a2"],
                   cohesionDelta=20, recoveryRatePerTick=4, clearTriage=True)
            step(g, 9)

        # Wakeup verification: actor_a1 sleeping beyond tick 14 should be woken on treaty expiry at tick 14
        pre_due = gs.call("autonomyStatus", actorId=vocab["actor_a1"])["actor"]["due"]
        assert pre_due >= 15, f"Expected sleeping actor beyond tick 14, got {pre_due}"

        # Sparse jump vs 1-tick dense steps from tick 8 to tick 16
        for t in range(9, 17):
            gd.call("advanceDiplomacy", eventId=f"adv-{t}", tick=t)
        sp_adv = gs.call("advanceDiplomacy", eventId="adv-16", tick=16)
        assert sp_adv["applied"] is True
        assert any(tr["kind"] == "treatyExpired" and tr["entityId"] == "accord-ac" and tr["tick"] == 14
                   for tr in sp_adv["transitions"])

        st_s = gs.call("diplomacyStatus", includeInactive=True, includeHistory=True)
        st_d = gd.call("diplomacyStatus", includeInactive=True, includeHistory=True)
        assert st_s == st_d, f"Sparse-vs-dense divergence: {st_s} vs {st_d}"

        woken_due = gs.call("autonomyStatus", actorId=vocab["actor_a1"])["actor"]["due"]
        assert woken_due <= 16 and woken_due < pre_due, f"Expected diplomacy wakeup, due={woken_due} (was {pre_due})"

        # POV isolation: aff_b sees clash-alpha and its private rule, NOT accord-ac; aff_c sees pact-tripartite breach
        pov_b = gs.call("diplomacyStatus", observerAffiliationId=vocab["aff_b"], includeInactive=True, includeHistory=True)
        assert all(t["treatyId"] != "accord-ac" for t in pov_b["treaties"])
        assert any(r["ruleId"] == "rule-secret-b" for r in pov_b["postureRules"])
        assert all(r["ruleId"] != "rule-aff-a" for r in pov_b["postureRules"])

        pov_c = gs.call("diplomacyStatus", observerAffiliationId=vocab["aff_c"], includeInactive=False, includeHistory=True)
        assert any(b["treatyId"] == "pact-tripartite" for b in pov_c["breaches"]), "Third-party member must see breach of broken treaty"

        pov_a = gs.call("diplomacyStatus", observerAffiliationId=vocab["aff_a"], includeInactive=True, includeHistory=True)
        assert all(r["ruleId"] != "rule-secret-b" for r in pov_a["postureRules"])

        # DeltaFeed check (L1: non-actor terms never match actorId filter)
        deltas = gs.call("pollDeltas", sinceCursor=0, categories=["diplomacy"])
        assert any(e["kind"] == "treatyBroken" and e["referenceId"] == "pact-tripartite" for e in deltas["entries"])
        assert any(e["kind"] == "treatyExpired" and e["referenceId"] == "accord-ac" for e in deltas["entries"])
        assert len(gs.call("pollDeltas", sinceCursor=0, categories=["diplomacy"], actorId="interdiction")["entries"]) == 0
        assert len(gs.call("pollDeltas", sinceCursor=0, categories=["diplomacy"], actorId="hostile")["entries"]) == 0

        # M5 sideLabel ally protection + L2 3rd-party detectedBreachIds redaction across sparse/dense parity
        for g in (gs, gd):
            g.call("defineDiplomaticTreaty", eventId="tr-ally-ac", tick=16, treatyId="allied-ac",
                   action="establish", relation="allied",
                   memberAffiliations=[vocab["aff_a"], vocab["aff_c"]], breachPolicy="terminateToHostile")
            g.call("defineDiplomaticTreaty", eventId="tr-sec-bc", tick=16, treatyId="secret-pact-bc",
                   action="establish", relation="pact",
                   memberAffiliations=[vocab["aff_b"], vocab["aff_c"]], breachPolicy="terminateToHostile")
            g.call("recordEncounter", eventId="enc-2", tick=17, encounterId="coalition-sortie",
                   category="offensive", outcome="victory", autoDetectBreaches=True,
                   sides=[
                       {"affiliationId": vocab["aff_a"], "result": "win", "initiator": True, "sideLabel": "coalition"},
                       {"affiliationId": vocab["aff_c"], "result": "win", "initiator": False, "sideLabel": "coalition"},
                       {"affiliationId": vocab["aff_b"], "result": "loss", "initiator": True, "sideLabel": "enemy"},
                   ])
        assert gs.call("evaluateDiplomacyAccess", fromId=vocab["aff_a"], toId=vocab["aff_c"], actionKind="mutualDefense")["allowed"] is True
        st_world_17 = gs.call("diplomacyStatus", includeInactive=True, includeHistory=True)
        assert st_world_17 == gd.call("diplomacyStatus", includeInactive=True, includeHistory=True)
        assert any(t["treatyId"] == "allied-ac" and t["status"] == "active" for t in st_world_17["treaties"])
        assert any(t["treatyId"] == "secret-pact-bc" and t["status"] == "broken" for t in st_world_17["treaties"])
        enc2_world = next(e for e in st_world_17["encounters"] if e["encounterId"] == "coalition-sortie")
        assert len(enc2_world["detectedBreachIds"]) == 1
        pov_a_17 = gs.call("diplomacyStatus", observerAffiliationId=vocab["aff_a"], includeInactive=True)
        enc2_pov_a = next(e for e in pov_a_17["encounters"] if e["encounterId"] == "coalition-sortie")
        assert enc2_pov_a["detectedBreachIds"] == [], f"Third party aff_a leaked breach IDs: {enc2_pov_a['detectedBreachIds']}"

        # Fork isolation check
        fk = gs.call("forkSession", maxOperations=4, maxTickAdvance=20, readOnly=False)
        gs.call("forkCall", forkId=fk["forkId"], op="defineDiplomaticTreaty", data={
            "eventId": "fk-tr", "tick": 16, "treatyId": "fork-only-treaty",
            "action": "establish", "relation": "allied",
            "memberAffiliations": [vocab["aff_a"], vocab["aff_c"]],
        })
        fk_acc = gs.call("forkCall", forkId=fk["forkId"], op="evaluateDiplomacyAccess", data={
            "fromId": vocab["aff_a"], "toId": vocab["aff_c"], "actionKind": "mutualDefense",
        })
        assert fk_acc["allowed"] is True
        gs.call("closeFork", forkId=fk["forkId"])
        assert all(t["treatyId"] != "fork-only-treaty"
                   for t in gs.call("diplomacyStatus", includeInactive=True)["treaties"])

        gs.call("save")
        gd.call("save")

    # Reload & replay idempotency
    with GameConnection(cfg, slot_sparse, dotnet=dotnet) as gr:
        rep = gr.call("advanceDiplomacy", eventId="adv-16", tick=16)
        assert rep["applied"] is False and rep["tick"] == 16
        assert gr.call("evaluateDiplomacyAccess", fromId=vocab["aff_a"], toId=vocab["aff_b"], actionKind="trade")["allowed"] is False

    # Inner-digest tamper rejection on plain save
    if encoding == "plain":
        raw = slot_sparse.read_bytes()
        nl = raw.index(b"\n")
        payload_obj = json.loads(raw[nl + 1 + 32:].decode("utf-8"))
        payload_obj["diplomacy"]["tick"] = 999
        sealed, sha = _seal_plain(payload_obj)
        tamper_slot = root / f"dip-{label}-tamper.sim"
        tamper_slot.write_bytes(sealed)
        from client import CLI
        proc = subprocess.run(
            [dotnet, CLI, "connect", str(cfg), str(tamper_slot), sha],
            input="", text=True, capture_output=True, check=False,
        )
        assert proc.returncode != 0 and '"ready":true' not in proc.stdout

    # Opt-out byte parity (omitting diplomacy yields byte-identical saves)
    opt_a = root / f"dip-opt-{label}-{encoding}-a.sim"
    opt_b = root / f"dip-opt-{label}-{encoding}-b.sim"
    cfg_opt = root / f"dip-opt-{label}-{encoding}.json"
    opt_manifest = {
        "version": 1,
        "world": f"w-dip-opt-{label}-{encoding}",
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
            g.call("bindActor", actorId=vocab["actor_a1"], hostKey=vocab["actor_a1"], kind=vocab["actor_kind"])
            g.call("addNeed", actorId=vocab["actor_a1"], needId=vocab["need"], level=70)
            g.call("enrollActor", actorId=vocab["actor_a1"], home=vocab["site_a"], threshold=80)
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

        maritime = {
            "need": "provisions", "resource": "chandlery", "action": "resupply", "target": "quay-store",
            "actor_kind": "mariner", "aff_a": "coral-league", "aff_b": "storm-guild", "aff_c": "beacon-house",
            "actor_a1": "captain-1", "actor_a2": "navigator-1", "actor_b1": "raider-1", "actor_c1": "harbormaster-1",
            "witness": "keeper-1", "site_a": "shoal-port", "site_b": "safe-anchorage", "reg_a": "outer-strait",
            "group_a": "convoy-7", "node_a": "berth-depot", "cons_a": "sloop-hull", "supply_kind": "ballast",
        }
        subterranean = {
            "need": "oxygen", "resource": "filter", "action": "scrub", "target": "air-bank",
            "actor_kind": "surveyor", "aff_a": "basalt-syndicate", "aff_b": "drift-collective", "aff_c": "guild-shaft",
            "actor_a1": "foreman-1", "actor_a2": "driller-1", "actor_b1": "claimjumper-1", "actor_c1": "warden-1",
            "witness": "archivist-1", "site_a": "seam-four", "site_b": "upper-gallery", "reg_a": "deep-vein",
            "group_a": "bore-team-2", "node_a": "shaft-vault", "cons_a": "rig-delta", "supply_kind": "power-cell",
        }

        for label, vocab in [("maritime", maritime), ("subterranean", subterranean)]:
            for encoding in ("plain", "br2"):
                run_domain_scenario(root, GameConnection, label, encoding, vocab, args.dotnet)

    print("PASS: check_diplomacy — 2 genres x plain/br2 diplomacy, encounters, posture, POV, wakeups & tamper gates verified.")


if __name__ == "__main__":
    main()
