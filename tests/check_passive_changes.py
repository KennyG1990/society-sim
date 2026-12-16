"""Passive condition evolution for stationary deposited subjects (#190)."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, base, step
from check_procedures import accept, receipt, status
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
    assert info["capabilities"]["passiveChange"]["version"] == 1
    assert info["capabilities"]["stationaryCustody"]["version"] == 1
    assert info["capabilities"]["reusableCapacity"]["version"] == 1
    assert info["capabilities"]["procedure"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["passiveChangeVersion"] == 1
    assert "reportPassiveChange" in beh["operations"]


def verify_lab_curing_and_tamper(root, cfg_path, client):
    slot = root / "lab.sim"
    obs = dict(orderId="job-lab", observationId="obs-cure-1", source="observer", tick=2, siteId="lab",
               depositRevision=1, subjectId="sample-1", quantity=2, priorCondition="raw",
               observedCondition="cured", expiresAt=20, observerId="sensor-1")
    with client(cfg_path, slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="sleep", capacity=10)
        g.call("supplyTarget", targetId="bed", resourceId="sleep", units=4, revision=1)
        g.call("defineAction", actionId="nap", duration=1, resourceId="sleep", units=1,
               effects=[dict(needId="rest", delta=70)], version=1)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="lab", neighbors=["lounge"], targets=[]),
            dict(siteId="lounge", neighbors=["lab"], targets=["bed"]),
        ])
        g.call("bindActor", actorId="a", hostKey="a", kind="tech")
        g.call("bindActor", actorId="sensor-1", hostKey="sensor-1", kind="sensor", capabilities=["witness"])
        g.call("addNeed", actorId="a", needId="rest", level=30)
        g.call("enrollActor", actorId="a", home="lab", threshold=75)
        assert survey(g, "a", "lab", 1)
        g.call("defineProcedure", id="p", version=1,
               operations=[dict(id="prep", input="init", output="raw", duration=1)],
               passiveTransitions=[dict(id="cure", input="raw", output="cured")])
        g.call("openOrder", orderId="job-lab", actorId="a", subjectId="sample-1", quantity=2,
               condition="raw", procedureId="p", version=1, final="cured", destination="lab",
               authority="observer", source="observer", deadline=50, importance=80)
        g.call("depositOrder", orderId="job-lab", actorId="a", subjectId="sample-1", quantity=2,
               condition="raw", siteId="lab", source="observer", assignment=0, revision=1,
               tick=0, readyAt=2, survey=1)
        g.call("reportPickup", orderId="job-lab", actorId="a", subjectId="sample-1", quantity=2,
               condition="raw", siteId="lab", source="observer", assignment=0, depositRevision=1,
               revision=1, tick=0, survey=1, state="waiting")
        assert status(g, "job-lab")["blocker"] == "waiting"

        # Leave batch & perform unrelated work; advance past readyAt=2.
        step(g, 1)
        walk = actor(g, "a")["step"]
        assert walk["destination"] == "lounge"
        g.call("respondAutonomy", actorId="a", token=walk["token"], success=True)
        step(g, 2)
        nap = actor(g, "a")["step"]
        assert nap["actionId"] == "nap"
        g.call("respondAutonomy", actorId="a", token=nap["token"], success=True)

        # Passing time alone supplies no proof!
        assert status(g, "job-lab")["condition"] == "raw"
        denied(g, "reportPickup", orderId="job-lab", actorId="a", subjectId="sample-1", quantity=2,
               condition="cured", siteId="lab", source="observer", assignment=0, depositRevision=1,
               revision=2, tick=2, survey=1, state="ready")

        assert g.call("reportPassiveChange", **obs)["applied"]
        assert not g.call("reportPassiveChange", **obs)["applied"]
        st = status(g, "job-lab")
        assert st["condition"] == "cured" and st["completed"] == 0 and st["conditionExpiresAt"] == 20
        assert st["lastPassiveChange"] == obs and st["blocker"] == "observation"
        g.call("save")

    # Tamper disproof with recomputed outer envelope checksum:
    header, raw = slot.read_bytes().split(b"\n", 1)
    broken = slot.with_suffix(".broken")
    data = json.loads(raw[32:])
    data["behavior"]["autonomy"]["work"]["passiveChanges"][0]["observedCondition"] = "forged"
    payload = json.dumps(data).encode()
    broken.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with client(cfg_path, broken, expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Tampered passive change accepted")
    except ValueError:
        pass

    with client(cfg_path, slot) as g:
        g.call("reportPickup", orderId="job-lab", actorId="a", subjectId="sample-1", quantity=2,
               condition="cured", siteId="lab", source="observer", assignment=0, depositRevision=1,
               revision=2, tick=2, survey=1, state="ready")
        step(g, 3)
        back = actor(g, "a")["step"]
        assert back["destination"] == "lab"
        g.call("respondAutonomy", actorId="a", token=back["token"], success=True)
        step(g, 4)
        assert accept(g, *receipt(g, False, "a")) == "collected"
        step(g, 5)
        assert accept(g, *receipt(g, False, "a")) == "delivered"
        done = status(g, "job-lab")
        assert done["status"] == "delivered" and done["completed"] == 0
        assert not g.call("reportPassiveChange", **obs)["applied"]
    print("PASS lab curing, unrelated work, time-alone proof rejection, tamper check, reopen, and replay immunity")


def verify_cargo_recovery_mixed_and_expiry(root, path, client):
    cfg = root / "mixed_br1.json"
    cfg.write_text(json.dumps(base | dict(world="cargo", checkpointEncoding="br1")))
    slot = root / "cargo.sim"
    with client(cfg, slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="mixed", sites=[
            dict(siteId="dock", neighbors=["depot"], targets=[]),
            dict(siteId="depot", neighbors=["dock"], targets=[]),
        ])
        fence = set_session(g, True)
        g.call("bindActor", actorId="a", hostKey="a", kind="handler")
        g.call("addNeed", actorId="a", needId="rest", level=100)
        g.call("enrollActor", actorId="a", home="dock")
        g.call("setExecutor", actorId="a", executor="host", turns=0, batch=0, **fence)
        assert survey(g, "a", "dock", 1)
        assert survey(g, "a", "depot", 1)
        g.call("defineProcedure", id="coldChain", version=1,
               operations=[dict(id="rechill", input="warm", output="chilled", duration=2)],
               passiveTransitions=[dict(id="coolLoss", input="chilled", output="warm"),
                                   dict(id="spoil", input="warm", output="spoiled", terminal=True)])
        # Order 1: rescue before readyAt=20 -> rechill -> deliver
        g.call("openOrder", orderId="cargo-1", actorId="a", subjectId="crate-1", quantity=1,
               condition="chilled", procedureId="coldChain", version=1, final="chilled",
               destination="depot", authority="observer", source="observer", deadline=50)
        g.call("depositOrder", orderId="cargo-1", actorId="a", subjectId="crate-1", quantity=1,
               condition="chilled", siteId="dock", source="observer", assignment=0, revision=1,
               tick=0, readyAt=20, survey=1)
        g.call("reportPickup", orderId="cargo-1", actorId="a", subjectId="crate-1", quantity=1,
               condition="chilled", siteId="dock", source="observer", assignment=0, depositRevision=1,
               revision=1, tick=0, survey=1, state="waiting")
        step(g, 3, mixed=True)
        assert g.call("reportPassiveChange", orderId="cargo-1", observationId="obs-warm", source="observer",
                      tick=3, siteId="dock", depositRevision=1, subjectId="crate-1", quantity=1,
                      priorCondition="chilled", observedCondition="warm", expiresAt=12)["applied"]
        assert g.call("reportPickup", orderId="cargo-1", actorId="a", subjectId="crate-1", quantity=1,
                      condition="warm", siteId="dock", source="observer", assignment=0, depositRevision=1,
                      revision=2, tick=3, survey=1, state="ready")["applied"]
        step(g, 4, mixed=True)
        assert accept(g, *receipt(g, True, "a")) == "collected"
        step(g, 6, mixed=True)
        assert actor(g, "a")["step"]["work"]["operation"] == "rechill"
        assert accept(g, *receipt(g, True, "a")) == "processed"
        assert status(g, "cargo-1")["condition"] == "chilled" and "conditionExpiresAt" not in status(g, "cargo-1")
        step(g, 7, mixed=True)
        g.call("respondExecution", actorId="a", token=actor(g, "a")["step"]["token"], success=True, **fence)
        step(g, 8, mixed=True)
        assert accept(g, *receipt(g, True, "a")) == "delivered"

        # Return to home ("dock") first, then test expired final batch NEVER counts as delivered.
        step(g, 9, mixed=True)
        g.call("respondExecution", actorId="a", token=actor(g, "a")["step"]["token"], success=True, **fence)
        g.call("defineProcedure", id="cureFinal", version=1,
               operations=[dict(id="prep", input="init", output="raw", duration=1)],
               passiveTransitions=[dict(id="cure", input="raw", output="cured")])
        g.call("openOrder", orderId="cargo-exp", actorId="a", subjectId="crate-exp", quantity=1,
               condition="raw", procedureId="cureFinal", version=1, final="cured",
               destination="dock", authority="observer", source="observer", deadline=50)
        g.call("depositOrder", orderId="cargo-exp", actorId="a", subjectId="crate-exp", quantity=1,
               condition="raw", siteId="dock", source="observer", assignment=0, revision=1,
               tick=9, readyAt=10, survey=1)
        step(g, 10, mixed=True)
        g.call("reportPassiveChange", orderId="cargo-exp", observationId="obs-exp", source="observer",
               tick=10, siteId="dock", depositRevision=1, subjectId="crate-exp", quantity=1,
               priorCondition="raw", observedCondition="cured", expiresAt=13)
        g.call("reportPickup", orderId="cargo-exp", actorId="a", subjectId="crate-exp", quantity=1,
               condition="cured", siteId="dock", source="observer", assignment=0, depositRevision=1,
               revision=1, tick=10, survey=1, state="ready")
        step(g, 11, mixed=True)
        assert accept(g, *receipt(g, True, "a")) == "collected"
        step(g, 12, mixed=True)
        deliv_op, deliv_rec = receipt(g, True, "a")
        step(g, 13, mixed=True)
        denied(g, deliv_op, **deliv_rec)
        assert accept(g, *receipt(g, True, "a", "unavailable")) == "refused"
        assert status(g, "cargo-exp")["blocker"] == "expired" and status(g, "cargo-exp")["recovery"] == "returnOrder"
        assert g.call("returnOrder", orderId="cargo-exp", actorId="a", authority="observer", assignment=0,
                      siteId="dock", subjectId="crate-exp", quantity=1, condition="cured", depositRevision=1)["applied"]
        g.call("save")
    print("PASS mixed/br1 cooling recovery before readyAt and expired-final delivery rejection")


def verify_spoilage_capacity_and_disproof_guards(root, cfg_path, client):
    slot = root / "nest.sim"
    with client(cfg_path, slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="nest", neighbors=["away"], targets=[]),
            dict(siteId="away", neighbors=["nest"], targets=[]),
        ])
        g.call("bindActor", actorId="a", hostKey="a", kind="bird")
        g.call("bindActor", actorId="away-w", hostKey="away-w", kind="bird", capabilities=["witness"])
        g.call("bindActor", actorId="plain", hostKey="plain", kind="bird")
        for who in ("a", "away-w", "plain"):
            g.call("addNeed", actorId=who, needId="rest", level=100)
            g.call("enrollActor", actorId=who, home="away" if who == "away-w" else "nest")
        assert survey(g, "a", "nest", 1)
        g.call("defineProcedure", id="hatch", version=1,
               operations=[dict(id="place", input="laid", output="incubating", duration=1)],
               passiveTransitions=[dict(id="develop", input="incubating", output="developed", minElapsed=2),
                                   dict(id="spoil", input="developed", output="spoiled", terminal=True)])
        g.call("reportCapacity", siteId="nest", capacityId="cavity-1", source="observer",
               revision=1, tick=0, slots=1, access=True, scope="custody")
        g.call("openOrder", orderId="egg-1", actorId="a", subjectId="clutch-1", quantity=2,
               condition="incubating", procedureId="hatch", version=1, final="developed",
               destination="nest", authority="observer", source="observer", deadline=50)
        g.call("depositOrder", orderId="egg-1", actorId="a", subjectId="clutch-1", quantity=2,
               condition="incubating", siteId="nest", source="observer", assignment=0, revision=1,
               tick=0, readyAt=10, survey=1, capacityId="cavity-1")

        step(g, 2)
        base_obs = dict(orderId="egg-1", observationId="obs-ok", source="observer", tick=2, siteId="nest",
                        depositRevision=1, subjectId="clutch-1", quantity=2, priorCondition="incubating",
                        observedCondition="developed")
        for patch in [dict(source="stranger"), dict(depositRevision=2), dict(siteId="away"),
                      dict(subjectId="other"), dict(quantity=1), dict(priorCondition="laid"),
                      dict(observedCondition="impossible"), dict(observerId="away-w"), dict(observerId="plain")]:
            denied(g, "reportPassiveChange", **(base_obs | patch))

        assert g.call("reportPassiveChange", **base_obs)["applied"]
        assert g.call("reportPassiveChange", orderId="egg-1", observationId="obs-spoil", source="observer",
                      tick=2, siteId="nest", depositRevision=1, subjectId="clutch-1", quantity=2,
                      priorCondition="developed", observedCondition="spoiled")["applied"]
        assert status(g, "egg-1")["blocker"] == "unrecoverable"
        assert g.call("capacityStatus", siteId="nest")["pools"][0]["occupied"] == 1
        assert g.call("returnOrder", orderId="egg-1", actorId="a", authority="observer", assignment=0,
                      siteId="nest", subjectId="clutch-1", quantity=2, condition="spoiled",
                      depositRevision=1, reclaimedBy="observer")["applied"]
        assert g.call("capacityStatus", siteId="nest")["pools"][0]["occupied"] == 0

        # Unclaimed deposited shortage batch hits terminal spoilage -> plain cancel denied, reclaim cancel frees capacity:
        step(g, 3)
        g.call("defineProcedure", id="hatch2", version=1,
               operations=[dict(id="turn", input="incubating", output="developed", duration=1),
                           dict(id="warmOp", input="developed", output="finalized", duration=1)],
               passiveTransitions=[dict(id="dev", input="incubating", output="developed"),
                                   dict(id="spoil", input="developed", output="spoiled", terminal=True),
                                   dict(id="unspoil", input="spoiled", output="developed")])
        g.call("postShortageOrder", ticketId="t-spoil", orderId="egg-shortage", subjectId="clutch-s", quantity=1,
               condition="incubating", procedureId="hatch2", version=1, final="finalized", destination="nest",
               authority="observer", source="observer", deadline=50)
        g.call("claimShortageOrder", ticketId="t-spoil", actorId="a", authority="observer", claimRevision=1, tick=3)
        assign_s = status(g, "egg-shortage")["assignment"]
        g.call("depositOrder", orderId="egg-shortage", actorId="a", subjectId="clutch-s", quantity=1,
               condition="incubating", siteId="nest", source="observer", assignment=assign_s, revision=1,
               tick=3, readyAt=10, survey=1, capacityId="cavity-1")
        g.call("releaseShortageOrder", ticketId="t-spoil", actorId="a", authority="observer", claimRevision=2, tick=3,
               reason="leave-unclaimed", siteId="nest", depositRevision=1)
        g.call("reportPassiveChange", orderId="egg-shortage", observationId="obs-s1", source="observer",
               tick=3, siteId="nest", depositRevision=1, subjectId="clutch-s", quantity=1,
               priorCondition="incubating", observedCondition="developed", expiresAt=15)
        assert status(g, "egg-shortage")["conditionExpiresAt"] == 15
        g.call("reportPassiveChange", orderId="egg-shortage", observationId="obs-s2", source="observer",
               tick=3, siteId="nest", depositRevision=1, subjectId="clutch-s", quantity=1,
               priorCondition="developed", observedCondition="spoiled")
        denied(g, "reportPassiveChange", orderId="egg-shortage", observationId="obs-s3-unspoil", source="observer",
               tick=3, siteId="nest", depositRevision=1, subjectId="clutch-s", quantity=1,
               priorCondition="spoiled", observedCondition="developed")
        denied(g, "cancelShortageOrder", ticketId="t-spoil", authority="observer", tick=3, reason="spoiled")
        assert g.call("cancelShortageOrder", ticketId="t-spoil", authority="observer", tick=3, reason="spoiled",
                      siteId="nest", depositRevision=1, reclaimedBy="observer")["applied"]
        assert g.call("capacityStatus", siteId="nest")["pools"][0]["occupied"] == 0

        # Lifecycle departed un-enrolled witness rejection (pre-departure replay still idempotent):
        g.call("bindActor", actorId="w-ext", hostKey="w-ext", kind="bird", capabilities=["witness"])
        g.call("recordLifecycle", eventId="arr-wext", tick=3, actorId="w-ext", kind="arrive")
        g.call("openOrder", orderId="egg-w", actorId="a", subjectId="clutch-w", quantity=1,
               condition="incubating", procedureId="hatch2", version=1, final="finalized", destination="nest",
               authority="observer", source="observer", deadline=50)
        g.call("depositOrder", orderId="egg-w", actorId="a", subjectId="clutch-w", quantity=1,
               condition="incubating", siteId="nest", source="observer", assignment=0, revision=1,
               tick=3, readyAt=10, survey=1)
        pre_obs = dict(orderId="egg-w", observationId="obs-wext-pre", source="observer", tick=3, siteId="nest",
                       depositRevision=1, subjectId="clutch-w", quantity=1, priorCondition="incubating",
                       observedCondition="developed", observerId="w-ext")
        assert g.call("reportPassiveChange", **pre_obs)["applied"]
        g.call("recordLifecycle", eventId="mig-wext", tick=3, actorId="w-ext", kind="migrate")
        assert not g.call("reportPassiveChange", **pre_obs)["applied"]
        denied(g, "reportPassiveChange", orderId="egg-w", observationId="obs-wext-mig", source="observer",
               tick=3, siteId="nest", depositRevision=1, subjectId="clutch-w", quantity=1,
               priorCondition="developed", observedCondition="spoiled", observerId="w-ext")
        g.call("save")
    print("PASS nest spoilage, capacity release on reclaim, unclaimed shortage cancel, departed witness guard, and disproof guards")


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
        verify_lab_curing_and_tamper(root, cfg, GameConnection)
        verify_cargo_recovery_mixed_and_expiry(root, tmp, GameConnection)
        verify_spoilage_capacity_and_disproof_guards(root, cfg, GameConnection)
