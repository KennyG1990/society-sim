"""Indivisible offers of linked rights and recurring duties, contention, host denial, withdrawal and tamper checks (#192)."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, base, step
from check_social import denied


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["linkedAgreement"]["version"] == 1
    assert info["capabilities"]["agreement"]["version"] == 1
    assert info["capabilities"]["externalOffer"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["linkedAgreementVersion"] == 1
    for op in ("reportEntitlement", "withdrawAgreement", "entitlementStatus"):
        assert op in beh["operations"]


def resign_tamper(slot: Path, mutate):
    raw = slot.read_bytes()
    header, rest = raw.split(b"\n", 1)
    assert header == b"SocietySim.Host/1", f"Expected uncompressed envelope, got {header!r}"
    payload = json.loads(rest[32:].decode("utf-8"))
    mutate(payload["behavior"])
    new_bytes = json.dumps(payload, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(new_bytes).digest()
    slot.write_bytes(header + b"\n" + digest + new_bytes)


def setup_domain(g, world, execution, site, duty_action, duty_res, duty_target, right_action, right_res, right_target, right_need, shelter=False):
    for n in (right_need, "energy", "service"):
        g.call("defineNeed", needId=n, capacity=100, decay=0)
    g.call("defineResource", resourceId=duty_res, capacity=50)
    g.call("defineResource", resourceId=right_res, capacity=50)
    g.call("defineAction", actionId=duty_action, version=1, resourceId=duty_res, units=1, duration=2,
           agreementOnly=True, cost=10, effects=[dict(needId="service", delta=1), dict(needId="energy", delta=-5)])
    g.call("defineAction", actionId=right_action, version=1, resourceId=right_res, units=1, duration=2,
           agreementOnly=True, effects=[dict(needId=right_need, delta=30)])
    g.call("supplyTarget", targetId=duty_target, resourceId=duty_res, units=30, revision=1)
    g.call("supplyTarget", targetId=right_target, resourceId=right_res, units=30, revision=1)
    g.call("setupAutonomy", execution=execution, sites=[
        dict(siteId=site, neighbors=[], targets=[duty_target, right_target], sheltered=shelter if shelter else None)
    ])
    for who in ("worker", "other", "steward"):
        g.call("bindActor", actorId=who, hostKey=who, kind="member")
        g.call("addNeed", actorId=who, needId=right_need, level=50 if who in ("worker", "other") else 100)
        g.call("addNeed", actorId=who, needId="energy", level=100)
        g.call("addNeed", actorId=who, needId="service", level=100)
        g.call("enrollActor", actorId=who, home=site, threshold=95)


def stock_units(g, target_id):
    return g.call("behaviorStatus", targetId=target_id)["stock"]["units"]


def verify_lab_research_suite(root, client):
    cfg_path = root / "lab_cfg.json"
    cfg_data = dict(base, world="lab-world", enable=base["enable"] + ["social"])
    cfg_path.write_text(json.dumps(cfg_data), encoding="utf-8")

    # 1. Access-only acceptance + zero ungranted duty + budget invariance (1 vs 128) + counter + withdrawal
    runs = []
    for budget in (1, 128):
        slot = root / f"lab-b{budget}.sim"
        with client(cfg_path, slot) as g:
            setup_domain(g, "lab-world", "sim", "station", "researchShift", "shiftSlot", "shiftDesk",
                         "useLab", "labBench", "bay1", "researchAccess")
            assert g.call("reportEntitlement", world="lab-world", entitlementId="lab-ent", authority="board",
                          revision=1, tick=0, until=40, available=True, exclusive=False, siteId="station", targetId="bay1")["applied"]

            # Access-only offer: zero duty authority granted!
            access_offer = dict(
                proposalId="p-access-only", revision=1, actorId="other", other="steward", authority="board", expires=5,
                terms=[dict(termId="accessOnly", validUntil=12,
                            rights=[dict(rightId="r-access", entitlementId="lab-ent", start=0, end=10,
                                         exclusive=False, actionId="useLab", version=1, targetId="bay1", maxUses=1)])]
            )
            assert g.call("submitOffer", **access_offer)["applied"]
            acc_dec = g.call("considerOffer", proposalId="p-access-only", revision=1, actorId="other", authority="board")
            assert acc_dec["decision"] == "accept" and acc_dec["termId"] == "accessOnly"
            assert g.call("authorizeOffer", proposalId="p-access-only", revision=1, actorId="other", authority="board",
                          termId="accessOnly", token=acc_dec["token"], approved=True)["applied"]
            st_acc = g.call("offerStatus", proposalId="p-access-only", revision=1, actorId="other", authority="board")
            assert st_acc["goalIds"] == [] and st_acc["rightIds"] == ["r-access"]

            # Linked exchange offer: heavy vs balanced (field research shifts <-> exclusive lab access)
            assert g.call("reportEntitlement", world="lab-world", entitlementId="lab-excl", authority="board",
                          revision=1, tick=0, until=40, available=True, exclusive=True, siteId="station", targetId="bay1",
                          eligibleActors=["worker"])["applied"]
            exchange = dict(
                proposalId="p-lab-exch", revision=1, actorId="worker", other="steward", authority="board", expires=5,
                terms=[
                    dict(termId="heavy", validUntil=30,
                         duties=[dict(dutyId="d1", actionId="researchShift", version=1, targetId="shiftDesk",
                                      start=0, end=4, period=10, estimatedCost=2000)],
                         rights=[dict(rightId="r1", entitlementId="lab-excl", start=0, end=30, exclusive=True,
                                      actionId="useLab", version=1, targetId="bay1", maxUses=2)]),
                    dict(termId="fair", validUntil=30,
                         duties=[dict(dutyId="d1", actionId="researchShift", version=1, targetId="shiftDesk",
                                      start=0, end=4, period=10, importance=85, estimatedCost=5)],
                         rights=[dict(rightId="r1", entitlementId="lab-excl", start=0, end=30, exclusive=True,
                                      actionId="useLab", version=1, targetId="bay1", maxUses=2)])
                ]
            )
            assert g.call("submitOffer", **exchange)["applied"]
            dec = g.call("considerOffer", proposalId="p-lab-exch", revision=1, actorId="worker", authority="board")
            assert dec["decision"] == "counter" and dec["termId"] == "fair"
            auth = dict(proposalId="p-lab-exch", revision=1, actorId="worker", authority="board",
                        termId="fair", token=dec["token"], approved=True)
            assert g.call("authorizeOffer", **auth)["applied"]
            assert not g.call("authorizeOffer", **auth)["applied"]

            # Fork isolation inside CLI: withdrawing inside fork does not affect live agreement
            fork = g.call("forkSession", maxOperations=8, maxTickAdvance=10)
            res_f = g.call("forkCall", forkId=fork["forkId"], op="withdrawAgreement",
                           data=dict(world="lab-world", proposalId="p-lab-exch", revision=1, actorId="worker",
                                     authority="board", requestedBy="steward", tick=0, reason="whatif"))
            assert res_f["applied"]
            assert g.call("offerStatus", proposalId="p-lab-exch", revision=1, actorId="worker", authority="board")["status"] == "authorized"
            g.call("closeFork", forkId=fork["forkId"])

            events = step(g, 14, budget)
            runs.append(events)
            assert actor(g, "other").get("goals") is None
            assert g.call("offerStatus", proposalId="p-access-only", revision=1, actorId="other", authority="board")["rights"][0]["uses"] == 1
            assert actor(g, "worker")["goals"][0]["fulfilled"] == 10
            assert stock_units(g, "shiftDesk") == 28  # tick 0 and tick 10 research shifts

            # Withdrawal at tick 14 prevents tick 20 shift while preserving settled ticks 0 & 10
            assert g.call("withdrawAgreement", world="lab-world", proposalId="p-lab-exch", revision=1,
                          actorId="worker", authority="board", requestedBy="worker", tick=14, reason="completedTerm")["applied"]
            step(g, 25, budget)
            assert stock_units(g, "shiftDesk") == 28
            assert actor(g, "worker")["goals"][0]["fulfilled"] == 10
            g.call("save")

        # Tamper rejection on stdlib JSON save
        if budget == 128:
            saved_bytes = slot.read_bytes()
            resign_tamper(slot, lambda b: b["autonomy"]["agreements"]["entries"][1].__setitem__("withdrawnEffectiveAt", 99))
            try:
                with client(cfg_path, slot):
                    raise AssertionError("Tampered agreement checkpoint opened")
            except (ConnectionError, ValueError):
                pass
            slot.write_bytes(saved_bytes)
            with client(cfg_path, slot) as g:
                assert not g.call("authorizeOffer", **auth)["applied"]
                assert len(actor(g, "worker")["goals"]) == 1

    assert runs[0] == runs[1], "Budget invariance failed."
    print("PASS: access-only, linked counter, budget invariance, fork isolation, withdrawal and tamper checks")


def verify_pollination_shelter_host_and_external(root, client):
    # 2. Pollination visits <-> exclusive protected shelter (notice period, conflict half-activation, host access denial, external permit)
    cfg_br2 = root / "pollinate_br2.json"
    cfg_br2.write_text(json.dumps(dict(base, world="meadow", checkpointEncoding="br2")), encoding="utf-8")
    slot = root / "meadow.sim"

    with client(cfg_br2, slot) as g:
        setup_domain(g, "meadow", "host", "hive", "pollinate", "bloom", "orchard",
                     "useShelter", "shelterBay", "alcove", "shelterNeed", shelter=True)
        g.call("bindActor", actorId="arbiter", hostKey="ext-arb", kind="keeper")
        assert g.call("reportEntitlement", world="meadow", entitlementId="shelter-excl", authority="keeper",
                      revision=1, tick=0, until=60, available=True, exclusive=True, siteId="hive", targetId="alcove")["applied"]

        # Contention: worker and other both consider exclusive shelter-excl; worker authorizes first -> other blocked without half-activation
        p_w = dict(
            proposalId="p-w-pol", revision=1, actorId="worker", other="arbiter", identityRevision=1,
            authority="keeper", expires=5,
            terms=[dict(termId="t1", validUntil=35,
                        duties=[dict(dutyId="d1", actionId="pollinate", version=1, targetId="orchard",
                                     start=0, end=4, period=10, importance=90)],
                        rights=[dict(rightId="r1", entitlementId="shelter-excl", start=0, end=35, exclusive=True,
                                     actionId="useShelter", version=1, targetId="alcove")],
                        withdrawal=dict(actorCanWithdraw=False, counterpartyCanWithdraw=True, authorityCanWithdraw=True,
                                        noticeTicks=3, terminateOnEntitlementLoss=True))]
        )
        p_o = dict(
            proposalId="p-o-pol", revision=1, actorId="other", other="steward",
            authority="keeper", expires=5,
            terms=[dict(termId="t1", validUntil=35,
                        duties=[dict(dutyId="d1", actionId="pollinate", version=1, targetId="orchard", start=0, end=4)],
                        rights=[dict(rightId="r1", entitlementId="shelter-excl", start=5, end=30, exclusive=True,
                                     actionId="useShelter", version=1, targetId="alcove")])]
        )
        denied(g, "submitOffer", **p_w)  # requires external permit first!
        assert g.call("permitOffer", world="meadow", proposal=p_w, revision=1, tick=0, until=4, permitted=True)["applied"]
        assert g.call("submitOffer", **p_w)["applied"]
        assert g.call("submitOffer", **p_o)["applied"]

        dw = g.call("considerOffer", proposalId="p-w-pol", revision=1, actorId="worker", authority="keeper")
        do = g.call("considerOffer", proposalId="p-o-pol", revision=1, actorId="other", authority="keeper")
        assert dw["decision"] == "accept" and do["decision"] == "accept"

        assert g.call("authorizeOffer", proposalId="p-w-pol", revision=1, actorId="worker", authority="keeper",
                      termId="t1", token=dw["token"], approved=True)["applied"]
        denied(g, "authorizeOffer", proposalId="p-o-pol", revision=1, actorId="other", authority="keeper",
               termId="t1", token=do["token"], approved=True)
        assert actor(g, "other").get("goals") is None
        assert len(g.call("entitlementStatus", entitlementId="shelter-excl")["entitlements"][0]["activeClaims"]) == 1

        # Host step 1: duty pollinate at tick 0
        b1 = g.call("advanceAutonomy", until=2, budget=16, batch=1)
        s1 = next(e["step"] for e in b1["events"] if e["kind"] == "act")
        assert s1["actionId"] == "pollinate" and not s1.get("rightProposalId")
        g.call("advanceAutonomy", until=2, budget=16, batch=2)
        assert g.call("respondAutonomy", actorId="worker", token=s1["token"], success=True)["kind"] == "completed"

        # Host step 2: right useShelter at tick 2 -> revoke entitlement mid-flight -> reject success=True, accept success=False
        b3 = g.call("advanceAutonomy", until=4, budget=16, batch=3)
        s2 = next(e["step"] for e in b3["events"] if e["kind"] == "act")
        assert s2["actionId"] == "useShelter" and s2.get("rightProposalId") == "p-w-pol" and s2.get("rightId") == "r1"
        g.call("advanceAutonomy", until=4, budget=16, batch=4)
        assert g.call("reportEntitlement", world="meadow", entitlementId="shelter-excl", authority="keeper",
                      revision=2, tick=4, until=60, available=False, exclusive=True, siteId="hive", targetId="alcove",
                      reason="stormDamage")["applied"]
        denied(g, "respondAutonomy", actorId="worker", token=s2["token"], success=True)
        assert g.call("respondAutonomy", actorId="worker", token=s2["token"], success=False)["kind"] == "declined"
        st = g.call("offerStatus", proposalId="p-w-pol", revision=1, actorId="worker", authority="keeper")
        assert st["status"] == "terminated" and st["terminatedAt"] == 4
        assert g.call("entitlementStatus", entitlementId="shelter-excl")["entitlements"][0]["activeClaims"] == []
        assert stock_units(g, "alcove") == 30  # declined right did not consume stock
        g.call("save")

    # Reload br2 checkpoint cleanly
    with client(cfg_br2, slot) as g:
        st2 = g.call("offerStatus", proposalId="p-w-pol", revision=1, actorId="worker", authority="keeper")
        assert st2["status"] == "terminated" and st2["terminatedAt"] == 4
        assert actor(g, "worker")["goals"][0]["fulfilled"] == 0

    print("PASS: pollination/shelter host effects, external permit, exclusive contention, br2 reload and termination")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules("dotnet")
        verify_lab_research_suite(root, GameConnection)
        verify_pollination_shelter_host_and_external(root, GameConnection)
