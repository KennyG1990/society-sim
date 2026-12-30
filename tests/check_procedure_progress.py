"""Resumable procedures with uneven irreversible setup costs (#194)."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor
from check_social import denied


def digest_file(path):
    raw = Path(path).read_bytes()
    nl = raw.index(b"\n")
    return raw[nl + 1 : nl + 33].hex()


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["procedureProgress"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["procedureProgressVersion"] == 1
    assert "checkpointOperation" in beh["operations"]
    assert "continueOperation" in beh["operations"]


def step_to_purpose(g, actor_id, purpose, max_until, session_id=None):
    for _ in range(64):
        cur = g.call("autonomyStatus", actorId=actor_id)
        step = cur["actor"].get("step")
        if step and step.get("purpose") == purpose:
            return cur["tick"], step
        tick = cur["tick"]
        assert tick < max_until, f"{actor_id} did not reach purpose {purpose} before tick {max_until}"
        kwargs = dict(sessionId=session_id) if session_id else {}
        g.call("advanceAutonomy", batch=cur["batch"] + 1, until=tick + 1, budget=64, **kwargs)
    raise AssertionError(f"Timed out waiting for {purpose}")


def advance_to_awaiting(g, actor_id, max_until, session_id=None):
    for _ in range(64):
        cur = g.call("autonomyStatus", actorId=actor_id)
        if cur["actor"].get("waiting") and cur["actor"].get("step"):
            return cur["tick"], cur["actor"]["step"]
        tick = cur["tick"]
        assert tick < max_until, f"{actor_id} did not reach awaiting step before tick {max_until}"
        nxt = cur.get("nextTick")
        until = max(tick + 1, min(max_until, nxt if nxt is not None else max_until))
        kwargs = dict(sessionId=session_id) if session_id else {}
        g.call("advanceAutonomy", batch=cur["batch"] + 1, until=until, budget=64, **kwargs)
    raise AssertionError(f"Timed out waiting for awaiting step on {actor_id}")


def verify_lab_disproof(root, client, dotnet="dotnet"):
    for enc in (None, "br2"):
        tag = enc or "plain"
        cfg_path = root / f"pp-lab-{tag}.json"
        cfg = dict(version=1, judgment="exact", world=f"pp-lab-{tag}",
                   provides=["actorIds", "opportunities", "actionOutcomes"],
                   enable=["identity", "behavior"])
        if enc:
            cfg["checkpointEncoding"] = enc
        cfg_path.write_text(json.dumps(cfg), encoding="utf-8")

        slot = root / f"pp-lab-{tag}.sim"
        with client(cfg_path, slot, dotnet=dotnet) as g:
            g.call("setupAutonomy", execution="host", retention=100,
                   sites=[dict(siteId="lab", neighbors=[], targets=["bin-reagent", "bin-ration"])])
            g.call("defineNeed", needId="energy", capacity=100, decay=0)
            g.call("defineResource", resourceId="reagent", capacity=30)
            g.call("defineResource", resourceId="ration", capacity=20)
            g.call("supplyTarget", targetId="bin-reagent", resourceId="reagent", units=10, revision=1)
            g.call("supplyTarget", targetId="bin-ration", resourceId="ration", units=5, revision=1)
            g.call("defineAction", actionId="rest", version=1, resourceId="ration", units=1, duration=1,
                   effects=[dict(needId="energy", delta=50)])
            g.call("bindActor", actorId="a", hostKey="hk-a", kind="tech")
            g.call("addNeed", actorId="a", needId="energy", level=30)
            g.call("enrollActor", actorId="a", home="lab", threshold=75, importance=0)
            g.call("reportFacility", actorId="a", siteId="lab", source="supervisor",
                   revision=1, tick=0, access=True, accepting=True, tools=[])
            g.call("defineProcedure", id="lab-prep", version=1, operations=[
                dict(id="prep", input="raw", output="prepped", duration=5,
                     resource="reagent", units=4, resumable=True)
            ])
            g.call("openOrder", orderId="ord-lab", actorId="a", subjectId="sample-1", quantity=1,
                   condition="raw", procedureId="lab-prep", version=1, final="prepped",
                   destination="lab", authority="supervisor", deadline=40, importance=90, source="supervisor")

            _, step = step_to_purpose(g, "a", "operate", 5)
            id_rev = g.call("resolveActor", actorId="a")["identity"]["revision"]
            g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=2, budget=16)

            cp_args = dict(
                actorId="a", orderId="ord-lab", subjectId="sample-1", authority="supervisor",
                assignment=0, identity=id_rev, token=step["token"], checkpointId="cp-lab-1",
                tick=2, siteId="lab", source="supervisor", procedureId="lab-prep", version=1,
                operationId="prep", progress=50, remainingDuration=3, intermediateCondition="extracted",
                reason="restBreak", consumedUnits=3, remainingUnits=1
            )
            ev1 = g.call("checkpointOperation", **cp_args)
            assert ev1["kind"] == "checkpointed" and ev1["step"]["token"] == step["token"]
            assert g.call("checkpointOperation", **cp_args) == ev1

            stock = g.call("behaviorStatus", targetId="bin-reagent")["stock"]
            assert stock["units"] == 7 and stock["reserved"] == 0
            st = g.call("orderStatus", orderId="ord-lab")
            assert st["status"] == "blocked" and st["blocker"] == "paused" and st["recovery"] == "resumeOrAbandon"
            assert st["condition"] == "extracted"
            assert st["operationProgress"]["state"] == "paused"
            assert st["operationProgress"]["consumedUnits"] == 3
            assert st["operationProgress"]["remainingUnits"] == 1

            # Negative guards while paused
            denied(g, "checkpointOperation", **{**cp_args, "checkpointId": "cp-lab-2"})
            denied(g, "continueOperation", actorId="a", orderId="ord-lab", authority="supervisor",
                   assignment=0, checkpointId="cp-lab-1", decision="resume", tick=99)
            g.call("save")

        # Verified reopen mid-pause -> replay survives -> actor rests -> resume -> 1 remaining unit -> 4 total!
        digest = digest_file(slot)
        with client(cfg_path, slot, dotnet=dotnet, expected_sha256=digest) as g:
            assert g.call("checkpointOperation", **cp_args)["kind"] == "checkpointed"
            t_rest, rest_step = advance_to_awaiting(g, "a", 10)
            assert rest_step["actionId"] == "rest"
            g.call("respondAutonomy", actorId="a", token=rest_step["token"], success=True)
            paused_after_rest = g.call("orderStatus", orderId="ord-lab")
            assert paused_after_rest["status"] == "blocked" and paused_after_rest["blocker"] == "paused"

            t_cur = g.call("autonomyStatus")["tick"]
            cont_args = dict(actorId="a", orderId="ord-lab", authority="supervisor",
                             assignment=0, checkpointId="cp-lab-1", decision="resume", tick=t_cur)
            assert g.call("continueOperation", **cont_args)["applied"] is True
            assert g.call("continueOperation", **cont_args)["applied"] is False

            t_res, res_step = step_to_purpose(g, "a", "operate", t_cur + 5)
            assert res_step["work"]["checkpointId"] == "cp-lab-1"
            assert res_step["work"]["units"] == 1
            assert res_step["dueTick"] == res_step["work"]["started"] + 3

            t_due, done_step = advance_to_awaiting(g, "a", t_res + 5)
            assert actor(g, "a")["waiting"] is True
            # Unknown physical outcome at DueTick blocks ContinueOperation
            denied(g, "continueOperation", actorId="a", orderId="ord-lab", authority="supervisor",
                   assignment=0, checkpointId="cp-lab-1", decision="abandon", tick=t_due)

            g.call("respondAutonomy", actorId="a", token=done_step["token"], success=True,
                   work=dict(orderId="ord-lab", subjectId="sample-1", quantity=1,
                             condition="prepped", siteId="lab", source="supervisor"))
            stock_done = g.call("behaviorStatus", targetId="bin-reagent")["stock"]
            assert stock_done["units"] == 6 and stock_done["reserved"] == 0

            # Confirm explicit deliver step before asserting delivered
            t_deliv, deliv_step = advance_to_awaiting(g, "a", t_due + 5)
            assert deliv_step["purpose"] == "deliver"
            g.call("respondAutonomy", actorId="a", token=deliv_step["token"], success=True,
                   work=dict(orderId="ord-lab", subjectId="sample-1", quantity=1,
                             condition="prepped", siteId="lab", source="supervisor"))

            done = g.call("orderStatus", orderId="ord-lab")
            assert done["status"] == "delivered" and done.get("operationProgress") is None

            # Verify duplicate checkpointId rejected on a new order even after prior order delivered
            g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=t_deliv + 1, budget=16)
            g.call("openOrder", orderId="ord-lab-2", actorId="a", subjectId="sample-2", quantity=1,
                   condition="raw", procedureId="lab-prep", version=1, final="prepped",
                   destination="lab", authority="supervisor", deadline=40, importance=90, source="supervisor")
            t_dup, dup_step = step_to_purpose(g, "a", "operate", t_deliv + 10)
            denied(g, "checkpointOperation", actorId="a", orderId="ord-lab-2", subjectId="sample-2",
                   authority="supervisor", assignment=0, identity=id_rev, token=dup_step["token"],
                   checkpointId="cp-lab-1", tick=t_dup, siteId="lab", source="supervisor",
                   procedureId="lab-prep", version=1, operationId="prep", progress=50, remainingDuration=3,
                   intermediateCondition="extracted", reason="dupCheck", consumedUnits=1, remainingUnits=3)
    print("PASS: lab 3+1 setup/completion disproof across plain and br2 save/reopen, rest-while-paused, and replay immunity")


def verify_bom_mixed_and_abandonment(root, client, dotnet="dotnet"):
    cfg_path = root / "pp-fab.json"
    cfg_path.write_text(json.dumps(dict(
        version=1, judgment="exact", world="pp-fab",
        provides=["actorIds", "opportunities", "actionOutcomes"],
        enable=["identity", "behavior"]
    )), encoding="utf-8")

    slot = root / "pp-fab.sim"
    with client(cfg_path, slot, dotnet=dotnet) as g:
        g.call("setupAutonomy", execution="mixed", retention=100,
               sites=[dict(siteId="bay", neighbors=[], targets=["bin-alloy", "bin-seal"])])
        g.call("defineNeed", needId="stamina", capacity=100, decay=0)
        g.call("defineResource", resourceId="alloy", capacity=30)
        g.call("defineResource", resourceId="seal", capacity=30)
        g.call("supplyTarget", targetId="bin-alloy", resourceId="alloy", units=10, revision=1)
        g.call("supplyTarget", targetId="bin-seal", resourceId="seal", units=10, revision=1)
        g.call("bindActor", actorId="w1", hostKey="hk-w1", kind="fabricator")
        g.call("addNeed", actorId="w1", needId="stamina", level=100)
        g.call("enrollActor", actorId="w1", home="bay", threshold=90)
        g.call("reportFacility", actorId="w1", siteId="bay", source="ops",
               revision=1, tick=0, access=True, accepting=True, tools=[])

        sid = g.call("executionStatus")["sessionId"]
        assert g.call("setExecutor", sessionId=sid, actorId="w1", executor="host", revision=1, batch=0, turns=0)["applied"]
        g.call("defineProcedure", id="fab", version=1, operations=[
            dict(id="mill", input="ingot", output="milled", duration=6,
                 inputs=[dict(resourceId="alloy", units=2), dict(resourceId="seal", units=1)],
                 effects=[dict(needId="stamina", delta=-20)], resumable=True),
            dict(id="finish", input="milled", output="complete", duration=2)
        ])
        # Non-resumable duration < 2 check
        denied(g, "defineProcedure", id="bad-dur", version=1,
               operations=[dict(id="op", input="a", output="b", duration=1, resumable=True)])

        g.call("openOrder", orderId="ord-fab", actorId="w1", subjectId="frame-1", quantity=2,
               condition="ingot", procedureId="fab", version=1, final="complete",
               destination="bay", authority="ops", deadline=60, source="ops")
        id_rev = g.call("resolveActor", actorId="w1")["identity"]["revision"]
        _, st1 = step_to_purpose(g, "w1", "operate", 5, sid)
        g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=2, budget=16, sessionId=sid)

        # Negative conservation guard
        denied(g, "checkpointOperation", actorId="w1", orderId="ord-fab", subjectId="frame-1", authority="ops",
               assignment=0, identity=id_rev, token=st1["token"], checkpointId="cp-bad",
               tick=2, siteId="bay", source="ops", procedureId="fab", version=1, operationId="mill",
               progress=50, remainingDuration=4, intermediateCondition="roughCut", reason="swap",
               consumedInputs=[dict(resourceId="alloy", units=3), dict(resourceId="seal", units=0)],
               remainingInputs=[dict(resourceId="alloy", units=0), dict(resourceId="seal", units=2)],
               appliedEffects=[dict(needId="stamina", delta=-10)], sessionId=sid, revision=1)

        g.call("checkpointOperation", actorId="w1", orderId="ord-fab", subjectId="frame-1", authority="ops",
               assignment=0, identity=id_rev, token=st1["token"], checkpointId="cp-f1",
               tick=2, siteId="bay", source="ops", procedureId="fab", version=1, operationId="mill",
               progress=40, remainingDuration=4, intermediateCondition="roughCut", reason="swap",
               consumedInputs=[dict(resourceId="alloy", units=4), dict(resourceId="seal", units=0)],
               remainingInputs=[dict(resourceId="alloy", units=0), dict(resourceId="seal", units=2)],
               appliedEffects=[dict(needId="stamina", delta=-12)],
               remainingEffects=[dict(needId="stamina", delta=-8)],
               sessionId=sid, revision=1)

        assert g.call("behaviorStatus", targetId="bin-alloy")["stock"] == {"targetId": "bin-alloy", "resourceId": "alloy", "units": 6, "reserved": 0, "revision": 1}
        assert g.call("behaviorStatus", targetId="bin-seal")["stock"]["reserved"] == 0
        assert g.call("behaviorStatus", actorId="w1")["levels"][0]["level"] == 88

        assert g.call("continueOperation", actorId="w1", orderId="ord-fab", authority="ops",
                      assignment=0, checkpointId="cp-f1", decision="resume", tick=2,
                      sessionId=sid, revision=1)["applied"]
        _, st2 = step_to_purpose(g, "w1", "operate", 6, sid)
        # Alloy remainder is 0 so only seal is reserved
        assert [(r["resourceId"], r["units"]) for r in st2["work"]["inputReservations"]] == [("seal", 2)]

        t_milled, op_done = advance_to_awaiting(g, "w1", 10, sid)
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=1, token=op_done["token"], success=True,
               work=dict(orderId="ord-fab", subjectId="frame-1", quantity=2,
                         condition="milled", siteId="bay", source="ops"))
        assert g.call("behaviorStatus", actorId="w1")["levels"][0]["level"] == 80
        assert g.call("behaviorStatus", targetId="bin-seal")["stock"]["units"] == 8

        t_fin, fin_done = advance_to_awaiting(g, "w1", 20, sid)
        assert fin_done["work"]["operation"] == "finish"
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=1, token=fin_done["token"], success=True,
               work=dict(orderId="ord-fab", subjectId="frame-1", quantity=2,
                         condition="complete", siteId="bay", source="ops"))

        t_deliv, deliv_done = advance_to_awaiting(g, "w1", 25, sid)
        assert deliv_done["purpose"] == "deliver"
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=1, token=deliv_done["token"], success=True,
               work=dict(orderId="ord-fab", subjectId="frame-1", quantity=2,
                         condition="complete", siteId="bay", source="ops"))
        assert g.call("orderStatus", orderId="ord-fab")["status"] == "delivered"

        # Abandonment + non-deposited returnOrder flow
        g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=t_deliv + 1, budget=16, sessionId=sid)
        g.call("openOrder", orderId="ord-ab", actorId="w1", subjectId="frame-2", quantity=1,
               condition="ingot", procedureId="fab", version=1, final="complete",
               destination="bay", authority="ops", deadline=60, source="ops")
        _, sab = step_to_purpose(g, "w1", "operate", t_deliv + 5, sid)
        t_ab = g.call("autonomyStatus")["tick"]
        g.call("checkpointOperation", actorId="w1", orderId="ord-ab", subjectId="frame-2", authority="ops",
               assignment=0, identity=id_rev, token=sab["token"], checkpointId="cp-ab",
               tick=t_ab, siteId="bay", source="ops", procedureId="fab", version=1, operationId="mill",
               progress=25, remainingDuration=5, intermediateCondition="scored", reason="scrap",
               consumedInputs=[dict(resourceId="alloy", units=1), dict(resourceId="seal", units=0)],
               remainingInputs=[dict(resourceId="alloy", units=1), dict(resourceId="seal", units=1)],
               appliedEffects=[dict(needId="stamina", delta=-5)],
               sessionId=sid, revision=1)
        assert g.call("continueOperation", actorId="w1", orderId="ord-ab", authority="ops",
                      assignment=0, checkpointId="cp-ab", decision="abandon", tick=t_ab,
                      sessionId=sid, revision=1)["applied"]
        ab_st = g.call("orderStatus", orderId="ord-ab")
        assert ab_st["status"] == "blocked" and ab_st["blocker"] == "unrecoverable"
        assert ab_st["recovery"] == "returnOrder" and ab_st["condition"] == "scored"
        assert ab_st["operationProgress"]["state"] == "abandoned"
        assert g.call("returnOrder", orderId="ord-ab", actorId="w1", authority="ops", assignment=0,
                      siteId="bay", subjectId="frame-2", quantity=1, condition="scored")["applied"]
        assert g.call("orderStatus", orderId="ord-ab")["status"] == "returned"

        # Passive change while deposited clears operationProgress while preserving cp-ab uniqueness & resumable salvage
        g.call("defineProcedure", id="cureSalvage", version=1, operations=[
            dict(id="prep", input="raw", output="prepped", duration=5, resource="alloy", units=4, resumable=True),
            dict(id="salvage", input="stale", output="prepped", duration=3, resource="alloy", units=2, resumable=True),
        ], passiveTransitions=[dict(id="pt-s", input="halfCured", output="stale")])
        g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=t_ab + 1, budget=16, sessionId=sid)
        g.call("openOrder", orderId="ord-pas", actorId="w1", subjectId="frame-pas", quantity=1,
               condition="raw", procedureId="cureSalvage", version=1, final="prepped",
               destination="bay", authority="ops", deadline=80, source="ops")
        _, spas = step_to_purpose(g, "w1", "operate", t_ab + 5, sid)
        t_p1 = g.call("autonomyStatus")["tick"]
        g.call("checkpointOperation", actorId="w1", orderId="ord-pas", subjectId="frame-pas", authority="ops",
               assignment=0, identity=id_rev, token=spas["token"], checkpointId="cp-pas-1",
               tick=t_p1, siteId="bay", source="ops", procedureId="cureSalvage", version=1, operationId="prep",
               progress=40, remainingDuration=3, intermediateCondition="halfCured", reason="pause",
               consumedUnits=2, remainingUnits=2, sessionId=sid, revision=1)
        assert g.call("depositOrder", orderId="ord-pas", actorId="w1", subjectId="frame-pas", quantity=1,
                      condition="halfCured", siteId="bay", source="ops", assignment=0,
                      revision=1, tick=t_p1, readyAt=t_p1, survey=1)["applied"]
        g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=t_p1 + 1, budget=16, sessionId=sid)
        t_p2 = g.call("autonomyStatus")["tick"]
        assert g.call("reportPassiveChange", orderId="ord-pas", observationId="obs-pas-1", source="ops",
                      tick=t_p2, siteId="bay", depositRevision=1, subjectId="frame-pas", quantity=1,
                      priorCondition="halfCured", observedCondition="stale")["applied"]
        pst = g.call("orderStatus", orderId="ord-pas")
        assert pst["condition"] == "stale" and pst.get("operationProgress") is None
        assert g.call("reportPickup", orderId="ord-pas", actorId="w1", subjectId="frame-pas", quantity=1,
                      condition="stale", siteId="bay", source="ops", assignment=0,
                      depositRevision=1, revision=1, tick=t_p2, survey=1, state="ready")["applied"]
        t_col, col_step = advance_to_awaiting(g, "w1", t_p2 + 5, sid)
        assert col_step["purpose"] == "collect"
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=1, token=col_step["token"], success=True,
               work=dict(orderId="ord-pas", subjectId="frame-pas", quantity=1,
                         condition="stale", siteId="bay", source="ops"))
        _, ssal = step_to_purpose(g, "w1", "operate", t_col + 5, sid)
        assert ssal["work"]["operation"] == "salvage" and ssal["work"].get("checkpointId") is None
        t_p3 = g.call("autonomyStatus")["tick"]
        denied(g, "checkpointOperation", actorId="w1", orderId="ord-pas", subjectId="frame-pas", authority="ops",
               assignment=0, identity=id_rev, token=ssal["token"], checkpointId="cp-pas-1",
               tick=t_p3, siteId="bay", source="ops", procedureId="cureSalvage", version=1, operationId="salvage",
               progress=50, remainingDuration=2, intermediateCondition="warm", reason="dup",
               consumedUnits=1, remainingUnits=1, sessionId=sid, revision=1)
        g.call("save")
    digest_fab = digest_file(slot)
    with client(cfg_path, slot, dotnet=dotnet, expected_sha256=digest_fab) as g:
        assert g.call("orderStatus", orderId="ord-pas")["condition"] == "stale"
    print("PASS: fabrication BOM multi-pass + final seal + mixed execution + abandonment + returnOrder + passive reopen")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    parser = argparse.ArgumentParser()
    parser.add_argument("starter_pos", nargs="?")
    parser.add_argument("--starter", dest="starter_flag")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    starter = args.starter_flag or args.starter_pos
    if not starter:
        parser.error("Supply starter ZIP path positionally or via --starter")
    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(starter) as z:
            z.extractall(root)
        sys.path.insert(0, temp)
        from client import GameConnection

        verify_modules(args.dotnet)
        verify_lab_disproof(root, GameConnection, args.dotnet)
        verify_bom_mixed_and_abandonment(root, GameConnection, args.dotnet)
