"""Reusable capacity coordination across concurrent operations without consuming stock."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, base, step
from check_procedures import accept, receipt, status, stock
from check_social import denied


def survey(g, who, site_id, revision, access=True):
    return g.call("reportFacility", actorId=who, siteId=site_id, source="observer",
                  revision=revision, tick=g.call("autonomyStatus")["tick"],
                  access=access, accepting=True, tools=[])["applied"]


def set_session(g, mixed):
    return dict(sessionId=g.call("executionStatus")["sessionId"], revision=1) if mixed else {}


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["reusableCapacity"]["version"] == 1
    assert info["capabilities"]["procedure"]["version"] == 1
    assert info["capabilities"]["stationaryCustody"]["version"] == 1
    assert info["capabilities"]["operationCancellation"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["reusableCapacityVersion"] == 1
    assert {"reportCapacity", "releaseCapacity", "capacityStatus"} <= set(beh["operations"])


def verify_cradle_and_unknown_outcome(root, cfg_path, client):
    slot = root / "cradle.sim"
    with client(cfg_path, slot) as g:
        g.call("defineNeed", needId="charge", capacity=100, decay=0)
        g.call("defineResource", resourceId="cell", capacity=20)
        g.call("supplyTarget", targetId="supply", resourceId="cell", units=8, revision=1)
        g.call("defineAction", actionId="rest", duration=1, resourceId="cell", units=1,
               effects=[dict(needId="charge", delta=50)], version=1)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="bay-1", neighbors=["bay-2"], targets=["supply"]),
            dict(siteId="bay-2", neighbors=["bay-1"], targets=[]),
        ])
        for who in ("a", "b"):
            g.call("bindActor", actorId=who, hostKey=who, kind="unit")
            g.call("addNeed", actorId=who, needId="charge", level=100)
            g.call("enrollActor", actorId=who, home="bay-1")
            assert survey(g, who, "bay-1", 1)
        g.call("defineProcedure", id="p", version=1, operations=[
            dict(id="chargeOp", input="flat", output="charged", duration=3, capacity=dict(capacityId="cradle"))
        ])
        cradle1 = dict(siteId="bay-1", capacityId="cradle-1", kind="cradle", source="observer",
                       revision=1, tick=0, slots=1, access=True, scope="operation")
        assert g.call("reportCapacity", **cradle1)["applied"]
        assert not g.call("reportCapacity", **cradle1)["applied"]
        for who in ("a", "b"):
            g.call("openOrder", orderId=f"job-{who}", actorId=who, subjectId=f"dev-{who}",
                   quantity=1, condition="flat", procedureId="p", version=1, final="charged",
                   destination="bay-1", authority="observer", source="observer", deadline=40)

        step(g, 4)
        claim_a = status(g, "job-a")["capacityClaim"]
        assert claim_a["capacityId"] == "cradle-1" and claim_a["actorId"] == "a" and claim_a["state"] == "active"
        assert status(g, "job-b")["blocker"] == "capacity"
        assert status(g, "job-b")["recovery"] == "waitOrRelease"
        assert stock(g) == (8, 0)

        # Active operation with unknown outcome cannot be force-released and persists across save/reopen.
        denied(g, "releaseCapacity", claimId=claim_a["claimId"], token=claim_a["token"],
               siteId="bay-1", capacityId="cradle-1", orderId="job-a", authority="observer",
               assignment=0, tick=g.call("autonomyStatus")["tick"], evidenceId="rel-unsafe", actorId="a")
        g.call("save")

    with client(cfg_path, slot) as g:
        step(g, 6)
        assert actor(g, "a")["waiting"]
        assert status(g, "job-a")["capacityClaim"] == claim_a
        assert status(g, "job-b")["blocker"] == "capacity"
        assert g.call("capacityStatus", siteId="bay-1")["pools"][0]["occupied"] == 1

        # Confirm completion -> frees slot -> B reuses slot without minting stock; old token rejected.
        op, rec_a = receipt(g, False, "a")
        assert accept(g, op, rec_a) == "processed"
        assert g.call("capacityStatus", siteId="bay-1")["pools"][0]["available"] == 1
        step(g, 7)
        claim_b = actor(g, "b")["step"]["work"]["capacityClaim"]
        assert claim_b["capacityId"] == "cradle-1" and claim_b["actorId"] == "b"
        assert claim_b["claimId"] != claim_a["claimId"] and claim_b["token"] != claim_a["token"]
        assert stock(g) == (8, 0)
        assert g.call(op, **rec_a)["kind"] == "processed"
        assert status(g, "job-b")["capacityClaim"] == claim_b
        denied(g, op, **(rec_a | dict(actorId="b")))

    # Disproof: corrupt work checkpoint -> rejected even with recomputed file envelope hash.
    header, raw = slot.read_bytes().split(b"\n", 1)
    broken = slot.with_suffix(".broken")
    data = json.loads(raw[32:])
    data["behavior"]["autonomy"]["work"]["capacityClaims"][0]["slots"] = 0
    payload = json.dumps(data).encode()
    broken.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with client(cfg_path, broken, expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Tampered capacity claim accepted")
    except ValueError:
        pass
    print("PASS cradle 1-slot contention, unknown outcome persistence, reuse without stock, and tamper check")


def verify_centrifuge_mixed_and_cancel(root, path, client):
    cfg = root / "mixed_br1.json"
    cfg.write_text(json.dumps(base | dict(world="centrifuge", checkpointEncoding="br1")))
    slot = root / "centrifuge.sim"
    with client(cfg, slot) as g:
        g.call("defineNeed", needId="n", capacity=100, decay=0)
        g.call("setupAutonomy", execution="mixed", sites=[dict(siteId="lab", neighbors=[], targets=[])])
        g.call("defineProcedure", id="spin", version=1, operations=[
            dict(id="spinOp", input="raw", output="spun", duration=4,
                 capacity=dict(capacityId="centrifuge", slots=1))
        ])
        assert g.call("reportCapacity", siteId="lab", capacityId="centrifuge-pool", kind="centrifuge",
                      source="observer", revision=1, tick=0, slots=2, access=True, scope="operation")["applied"]
        fence = set_session(g, True)
        for who in ("a", "b", "c"):
            g.call("bindActor", actorId=who, hostKey=who, kind="tech")
            g.call("addNeed", actorId=who, needId="n", level=100)
            g.call("enrollActor", actorId=who, home="lab")
            g.call("setExecutor", actorId=who, executor="host", turns=0, batch=0, **fence)
            assert survey(g, who, "lab", 1)
            g.call("openOrder", orderId=f"job-{who}", actorId=who, subjectId=f"sample-{who}",
                   quantity=1, condition="raw", procedureId="spin", version=1, final="spun",
                   destination="lab", authority="observer", source="observer", deadline=40)

        step(g, 1, mixed=True)
        ca = actor(g, "a")["step"]["work"]["capacityClaim"]
        cb = actor(g, "b")["step"]["work"]["capacityClaim"]
        assert ca["capacityId"] == cb["capacityId"] == "centrifuge-pool" and ca["claimId"] != cb["claimId"]
        assert status(g, "job-c")["blocker"] == "capacity"
        pool = g.call("capacityStatus", siteId="lab")["pools"][0]
        assert pool["occupied"] == 2 and pool["available"] == 0

        # Cancel A pre-due -> slot opens immediately for C; replay cancel keeps C safe.
        step_a = actor(g, "a")["step"]
        cancel_req = dict(actorId="a", token=step_a["token"], orderId="job-a", authority="observer",
                          assignment=0, identity=1, tick=1, evidenceId="cancel-a", unconsumed=True,
                          work=dict(orderId="job-a", subjectId="sample-a", quantity=1, siteId="lab",
                                    source="observer", condition="raw", failure="interrupted"),
                          **fence)
        ev = g.call("cancelOperation", **cancel_req)
        assert ev["kind"] == "cancelled"
        step(g, 1, mixed=True)
        cc = actor(g, "c")["step"]["work"]["capacityClaim"]
        assert cc["capacityId"] == "centrifuge-pool" and cc["actorId"] == "c"
        assert g.call("cancelOperation", **cancel_req) == ev
        assert status(g, "job-c")["capacityClaim"] == cc
        g.call("save")
    print("PASS centrifuge 2-slot br1/mixed pool, 3rd candidate blocked, cancel release & replay safety")


def verify_cavity_custody_revoke_and_replay(root, cfg_path, client):
    slot = root / "cavity.sim"
    with client(cfg_path, slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="sleep", capacity=10)
        g.call("supplyTarget", targetId="bed", resourceId="sleep", units=4, revision=1)
        g.call("defineAction", actionId="nap", duration=1, resourceId="sleep", units=1,
               effects=[dict(needId="rest", delta=70)], version=1)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="nest", neighbors=["roost"], targets=[]),
            dict(siteId="roost", neighbors=["nest"], targets=["bed"]),
        ])
        g.call("defineProcedure", id="hatch", version=1, operations=[
            dict(id="incubate", input="laid", output="settled", duration=2,
                 capacity=dict(capacityId="cavity-1"))
        ])
        assert g.call("reportCapacity", siteId="nest", capacityId="cavity-1", kind="cavity",
                      source="observer", revision=1, tick=0, slots=1, access=True, scope="custody",
                      allowedActors=["a", "b", "c"])["applied"]
        for who in ("a", "b", "c"):
            g.call("bindActor", actorId=who, hostKey=who, kind="bird")
            g.call("addNeed", actorId=who, needId="rest", level=30 if who == "a" else 100)
            g.call("enrollActor", actorId=who, home="roost" if who == "b" else "nest", threshold=75)
            if who != "b":
                assert survey(g, who, "nest", 1)
        g.call("openOrder", orderId="egg-a", actorId="a", subjectId="clutch-a", quantity=1,
               condition="laid", procedureId="hatch", version=1, final="settled",
               destination="nest", authority="observer", source="observer", deadline=50, importance=80)
        g.call("openOrder", orderId="egg-c", actorId="c", subjectId="clutch-c", quantity=1,
               condition="laid", procedureId="hatch", version=1, final="settled",
               destination="nest", authority="observer", source="observer", deadline=50, importance=80)

        # Revoke permission mid-use at tick 1 (Access=False), then re-grant at tick 2 (allowedActors=["a","b","c"])
        step(g, 1)
        old_step = actor(g, "a")["step"]
        assert g.call("reportCapacity", siteId="nest", capacityId="cavity-1", kind="cavity",
                      source="observer", revision=2, tick=1, slots=1, access=False, scope="custody",
                      allowedActors=["a", "b", "c"])["applied"]
        assert status(g, "egg-a")["capacityClaim"]["revoked"] is True
        step(g, 2)
        assert g.call("reportCapacity", siteId="nest", capacityId="cavity-1", kind="cavity",
                      source="observer", revision=3, tick=2, slots=1, access=True, scope="custody",
                      allowedActors=["a", "b", "c"])["applied"]

        # Stale pre-revocation token CANNOT complete successfully even after rev 3 re-grant!
        op_fail, ok_try = receipt(g, False, "a")
        denied(g, op_fail, **ok_try)
        assert accept(g, *receipt(g, False, "a", "access")) == "refused"

        # Wait & retry under rev 3 -> completes -> held -> depositOrder -> operator walks away & transfers!
        step(g, 4)
        new_step = actor(g, "a")["step"]
        assert new_step["work"]["capacityClaim"]["capacityRevision"] == 3 and new_step["token"] != old_step["token"]
        assert accept(g, *receipt(g, False, "a")) == "processed"
        denied(g, op_fail, **ok_try)

        held = status(g, "egg-a")["capacityClaim"]
        assert held["state"] == "held" and status(g, "egg-a")["blocker"] == "capacityHeld"
        assert status(g, "egg-c")["blocker"] == "capacity"
        denied(g, "transferOrder", orderId="egg-a", actorId="a", recipient="b", authority="observer", revision=1)

        assert g.call("depositOrder", orderId="egg-a", actorId="a", subjectId="clutch-a", quantity=1,
                      condition="settled", siteId="nest", source="observer", assignment=0, revision=1,
                      tick=4, readyAt=6, survey=1, capacityClaimId=held["claimId"])["applied"]
        dep_claim = status(g, "egg-a")["capacityClaim"]
        assert dep_claim["state"] == "deposited" and dep_claim["token"] != held["token"]

        # Operator A leaves nest to nap while cavity stays occupied
        step(g, 5)
        walk = actor(g, "a")["step"]
        assert walk["destination"] == "roost"
        g.call("respondAutonomy", actorId="a", token=walk["token"], success=True)
        assert g.call("capacityStatus", siteId="nest")["pools"][0]["occupied"] == 1

        # Transfer deposited batch to B -> pre-transfer token rejected; B's releaseCapacity succeeds & replays idempotently after C claims!
        assert g.call("transferOrder", orderId="egg-a", actorId="a", recipient="b", authority="observer", revision=1)["applied"]
        claim_b = status(g, "egg-a")["capacityClaim"]
        assert claim_b["actorId"] == "b" and claim_b["token"] != dep_claim["token"]
        denied(g, "releaseCapacity", claimId=claim_b["claimId"], token=dep_claim["token"], siteId="nest",
               capacityId="cavity-1", orderId="egg-a", authority="observer", assignment=0, tick=5,
               evidenceId="old-tok", actorId="a", depositRevision=1)
        denied(g, "releaseCapacity", claimId=claim_b["claimId"], token=claim_b["token"], siteId="nest",
               capacityId="cavity-1", orderId="egg-a", authority="observer", assignment=1, tick=5,
               evidenceId="wrong-owner", actorId="a", depositRevision=1)

        rel_b = dict(claimId=claim_b["claimId"], token=claim_b["token"], siteId="nest", capacityId="cavity-1",
                     orderId="egg-a", authority="observer", assignment=1, tick=5, evidenceId="rel-b-1",
                     actorId="b", depositRevision=1)
        assert g.call("releaseCapacity", **rel_b)["applied"]
        step(g, 5)
        claim_c = actor(g, "c")["step"]["work"]["capacityClaim"]
        assert claim_c["actorId"] == "c" and claim_c["capacityId"] == "cavity-1"
        assert not g.call("releaseCapacity", **rel_b)["applied"]
        assert status(g, "egg-c")["capacityClaim"] == claim_c
        g.call("save")

    with client(cfg_path, slot) as g:
        assert not g.call("releaseCapacity", **rel_b)["applied"]
        assert g.call("capacityStatus", siteId="nest")["pools"][0]["occupied"] == 1
        assert status(g, "egg-c")["capacityClaim"] == claim_c
    print("PASS cavity custody persistence, revocation+regrant token check, transfer, and idempotent release replay")


def verify_site_switch_and_slot_drop(root, cfg_path, client):
    slot = root / "switch_drop.sim"
    with client(cfg_path, slot) as g:
        g.call("defineNeed", needId="n", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="bay-1", neighbors=["bay-2"], targets=[]),
            dict(siteId="bay-2", neighbors=["bay-1"], targets=[]),
        ])
        for who in ("a", "b"):
            g.call("bindActor", actorId=who, hostKey=who, kind="unit")
            g.call("addNeed", actorId=who, needId="n", level=100)
            g.call("enrollActor", actorId=who, home="bay-1", importance=900 if who == "a" else 0)
            assert survey(g, who, "bay-1", 1)
            assert survey(g, who, "bay-2", 1)
        g.call("defineProcedure", id="p", version=1, operations=[
            dict(id="chargeOp", input="flat", output="charged", duration=3, capacity=dict(capacityId="cradle"))
        ])
        assert g.call("reportCapacity", siteId="bay-1", capacityId="cradle-1", kind="cradle",
                      source="observer", revision=1, tick=0, slots=2, access=True, scope="operation")["applied"]
        assert g.call("reportCapacity", siteId="bay-2", capacityId="cradle-2", kind="cradle",
                      source="observer", revision=1, tick=0, slots=1, access=True, scope="operation")["applied"]
        # Drop bay-1 slots from 2 -> 1 while both occupy? First fill both, then drop slots, then verify re-granted success still blocked.
        for who in ("a", "b"):
            g.call("openOrder", orderId=f"job-{who}", actorId=who, subjectId=f"dev-{who}", quantity=1,
                   condition="flat", procedureId="p", version=1, final="charged",
                   destination="bay-1", authority="observer", source="observer", deadline=40)
        step(g, 1)
        assert g.call("capacityStatus", siteId="bay-1")["pools"][0]["occupied"] == 2
        assert g.call("reportCapacity", siteId="bay-1", capacityId="cradle-1", kind="cradle",
                      source="observer", revision=2, tick=1, slots=1, access=True, scope="operation")["applied"]
        assert status(g, "job-a")["capacityClaim"]["revoked"] is True
        step(g, 3)
        assert g.call("reportCapacity", siteId="bay-1", capacityId="cradle-1", kind="cradle",
                      source="observer", revision=3, tick=3, slots=1, access=True, scope="operation")["applied"]
        # Stale Rev 1 success rejected even after Rev 3; confirm refusals on both -> A wins Rev 3 bay-1, B switches to bay-2!
        op, stale = receipt(g, False, "a")
        denied(g, op, **stale)
        assert accept(g, *receipt(g, False, "a", "unavailable")) == "refused"
        assert accept(g, *receipt(g, False, "b", "unavailable")) == "refused"
        step(g, 3)
        assert actor(g, "a")["step"]["work"]["capacityClaim"]["capacityId"] == "cradle-1"
        assert actor(g, "b")["step"]["destination"] == "bay-2"
        step(g, 4)
        g.call("respondAutonomy", actorId="b", token=actor(g, "b")["step"]["token"], success=True)
        step(g, 4)
        assert actor(g, "b")["place"] == "bay-2" and actor(g, "b")["step"]["work"]["capacityClaim"]["capacityId"] == "cradle-2"
    print("PASS site-switch fallback and slot-count drop revocation")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection

        cfg = root / "cfg.json"
        cfg.write_text(json.dumps(base))
        verify_modules("dotnet")
        verify_cradle_and_unknown_outcome(root, cfg, GameConnection)
        verify_site_switch_and_slot_drop(root, cfg, GameConnection)
        verify_centrifuge_mixed_and_cancel(root, tmp, GameConnection)
        verify_cavity_custody_revoke_and_replay(root, cfg, GameConnection)
