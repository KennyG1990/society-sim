"""Borrowed reusable assets and return obligations across orders (#195)."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def digest_file(path):
    raw = Path(path).read_bytes()
    nl = raw.index(b"\n")
    return raw[nl + 1 : nl + 33].hex()


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["borrowedAssets"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["borrowedAssetsVersion"] == 1
    for op in ("borrowAsset", "handoffAsset", "updateAssetReturn", "reportAssetState", "assetStatus"):
        assert op in beh["operations"], f"Missing behavior op {op}"


def step_to_purpose(g, actor_id, purpose, max_until, session_id=None, awaiting=False):
    for _ in range(96):
        cur = g.call("autonomyStatus", actorId=actor_id)
        actor = cur["actor"]
        step = actor.get("step")
        if step and step.get("purpose") == purpose and (not awaiting or actor.get("waiting")):
            return cur["tick"], step
        if step and actor.get("waiting") and step.get("purpose") == "seek" and purpose != "seek":
            if session_id:
                rev = actor["owner"]["revision"]
                g.call("respondExecution", sessionId=session_id, actorId=actor_id, revision=rev, token=step["token"], success=True)
            else:
                g.call("respondAutonomy", actorId=actor_id, token=step["token"], success=True)
            continue
        tick = cur["tick"]
        if tick >= max_until and not (step and step.get("purpose") == purpose and (not awaiting or actor.get("waiting"))):
            break
        kwargs = dict(sessionId=session_id) if session_id else {}
        g.call("advanceAutonomy", batch=cur["batch"] + 1, until=tick + 1, budget=64, **kwargs)
    raise AssertionError(f"{actor_id} did not reach purpose={purpose} (awaiting={awaiting}) before {max_until}")


def verify_prearranged_return_and_recovery(root, client, dotnet="dotnet"):
    for enc in (None, "br2"):
        tag = enc or "plain"
        cfg_path = root / f"ba-pre-{tag}.json"
        cfg = dict(version=1, world=f"ba-pre-{tag}",
                   provides=["actorIds", "opportunities", "actionOutcomes"],
                   enable=["identity", "behavior"])
        if enc:
            cfg["checkpointEncoding"] = enc
        cfg_path.write_text(json.dumps(cfg), encoding="utf-8")
        slot = root / f"ba-pre-{tag}.sim"

        with client(cfg_path, slot, dotnet=dotnet) as g:
            g.call("setupAutonomy", execution="host", retention=100,
                   sites=[dict(siteId="depot", neighbors=["branch"], targets=[]),
                          dict(siteId="branch", neighbors=["depot"], targets=[])])
            g.call("defineNeed", needId="energy", capacity=100, decay=0)
            g.call("bindActor", actorId="owner", hostKey="hk-owner", kind="institution")
            g.call("bindActor", actorId="lead", hostKey="hk-lead", kind="custodian", capabilities=["witness"])
            g.call("bindActor", actorId="deputy", hostKey="hk-dep", kind="custodian", capabilities=["witness"])
            g.call("bindActor", actorId="tech", hostKey="hk-tech", kind="tech", capabilities=["witness"])
            for who in ("lead", "deputy", "tech"):
                g.call("addNeed", actorId=who, needId="energy", level=95)
            g.call("enrollActor", actorId="lead", home="depot", threshold=90, importance=0)
            g.call("enrollActor", actorId="deputy", home="branch", threshold=90, importance=0)
            g.call("enrollActor", actorId="tech", home="depot", threshold=90, importance=0)
            g.call("reportFacility", actorId="tech", siteId="depot", source="lab",
                   revision=1, tick=0, access=True, accepting=True, tools=[])
            g.call("reportFacility", actorId="tech", siteId="branch", source="lab",
                   revision=1, tick=0, access=True, accepting=True, tools=[])
            g.call("defineProcedure", id="prep", version=1,
                   operations=[dict(id="run", input="raw", output="done", duration=6)])
            g.call("openOrder", orderId="ord-1", actorId="tech", subjectId="sample-1", quantity=1,
                   condition="raw", procedureId="prep", version=1, final="done",
                   destination="depot", authority="lab", deadline=80, importance=45, source="lab")

            res = g.call("borrowAsset", assetId="rig-cli", kind="sensorRig", ownerId="owner",
                         lenderId="lead", holderId="tech", authority="lab",
                         transferEventId="ev-b1", tick=0, originSiteId="depot",
                         initialCondition="calibrated", dueTick=40, dueOnOrderId="ord-1",
                         returnSites=[dict(siteId="depot", preference=20), dict(siteId="branch", preference=5)],
                         permittedRecipients=["lead", "deputy"], importance=75)
            assert res["applied"]
            st0 = g.call("assetStatus", assetId="rig-cli")["assets"][0]
            assert st0["status"] == "borrowed" and st0["useRightsActive"] and not st0["returnDue"]

            # Double borrow rejected while active
            denied(g, "borrowAsset", assetId="rig-cli", kind="sensorRig", ownerId="owner",
                   lenderId="lead", holderId="tech", authority="lab",
                   transferEventId="ev-b2", tick=0, originSiteId="depot",
                   initialCondition="calibrated", dueTick=40,
                   returnSites=[dict(siteId="depot", preference=10)],
                   permittedRecipients=["lead"])

            # Cancel ord-1 & retire lead at depot -> obligation persists, becomes returnDue, routes to deputy@branch!
            _, op_step = step_to_purpose(g, "tech", "operate", 4)
            id_rev = g.call("resolveActor", actorId="tech")["identity"]["revision"]
            lead_rev = g.call("resolveActor", actorId="lead")["identity"]["revision"]
            cur_t = g.call("autonomyStatus")["tick"]
            if cur_t == 0:
                g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=1, budget=16)
                cur_t = 1
            g.call("cancelOperation", actorId="tech", token=op_step["token"], orderId="ord-1",
                   authority="lab", assignment=0, identity=id_rev, tick=cur_t,
                   evidenceId="can-cli-1", unconsumed=True,
                   work=dict(orderId="ord-1", subjectId="sample-1", quantity=1,
                             condition="raw", siteId="depot", source="lab", failure="interrupted"))
            g.call("retireActor", world=cfg["world"], eventId="loss-lead", actorId="lead",
                   identityRevision=lead_rev, revision=0, tick=cur_t, reason="departed")

            # Report rig-cli worn on transit/pre-return, test overdue updateAssetReturn + useRightsActive==False, then missing -> recover -> return!
            st_due = g.call("assetStatus", assetId="rig-cli")["assets"][0]
            assert st_due["status"] == "borrowed" and st_due["returnDue"] and not st_due["useRightsActive"]
            assert g.call("updateAssetReturn", assetId="rig-cli", authority="lab", updateRevision=1,
                          tick=cur_t, returnRequested=True)["applied"]
            g.call("reportAssetState", assetId="rig-cli", eventId="ev-miss", authority="lab",
                   tick=cur_t, siteId="depot", condition="missing", state="missing",
                   loanRevision=1, possessionConfirmed=False, actorId="tech", reason="misplaced")
            assert g.call("assetStatus", assetId="rig-cli")["assets"][0]["blocker"] == "missing"

            # Save & reopen verified while missing
            g.call("save")

        dig = digest_file(slot)
        with client(cfg_path, slot, dotnet=dotnet, expected_sha256=dig) as g:
            t_rec = g.call("autonomyStatus")["tick"]
            assert g.call("assetStatus", assetId="rig-cli")["assets"][0]["status"] == "missing"
            assert g.call("reportAssetState", assetId="rig-cli", eventId="ev-rec", authority="lab",
                          tick=t_rec, siteId="depot", condition="weathered", state="recovered",
                          loanRevision=1, possessionConfirmed=True, actorId="tech")["applied"]

            _, ret_step = step_to_purpose(g, "tech", "returnAsset", t_rec + 8, awaiting=True)
            assert ret_step["asset"]["recipientId"] == "deputy" and ret_step["asset"]["siteId"] == "branch"
            ev = g.call("respondAutonomy", actorId="tech", token=ret_step["token"], success=True,
                        asset=dict(assetId="rig-cli", holderId="tech", recipientId="deputy",
                                   siteId="branch", condition="good", source="lab",
                                   loanRevision=2, possessionConfirmed=True))
            assert ev["kind"] == "assetReturned"
            settled = g.call("assetStatus", assetId="rig-cli")["assets"][0]
            assert settled["status"] == "available" and settled["holderId"] == "deputy"
            g.call("save")
        print(f"PASS ({tag}): prearranged return, DueOnOrderId independence, lender failover, missing recovery, verified reload")


def verify_handoff_update_and_mixed(root, client, dotnet="dotnet"):
    cfg_path = root / "ba-mixed.json"
    cfg_path.write_text(json.dumps(dict(
        version=1, world="ba-mix",
        provides=["actorIds", "opportunities", "actionOutcomes"],
        enable=["identity", "behavior"],
        checkpointEncoding="br2")), encoding="utf-8")
    slot = root / "ba-mixed.sim"

    with client(cfg_path, slot, dotnet=dotnet) as g:
        g.call("setupAutonomy", execution="mixed", retention=100,
               sites=[dict(siteId="hub", neighbors=["outpost"], targets=[]),
                      dict(siteId="outpost", neighbors=["hub"], targets=[])])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("bindActor", actorId="hub", hostKey="hk-hub", kind="institution")
        for who, role in (("rec", "keeper"), ("c1", "courier"), ("c2", "courier")):
            g.call("bindActor", actorId=who, hostKey=f"hk-{who}", kind=role)
            g.call("addNeed", actorId=who, needId="energy", level=95)
            g.call("enrollActor", actorId=who, home="outpost", threshold=90, importance=0)
        g.call("reportFacility", actorId="c2", siteId="outpost", source="ctrl",
               revision=1, tick=0, access=True, accepting=True, tools=[])

        sid = g.call("executionStatus")["sessionId"]
        assert g.call("setExecutor", sessionId=sid, actorId="c1", executor="host", revision=1, batch=0, turns=0)["applied"]
        assert g.call("setExecutor", sessionId=sid, actorId="c2", executor="host", revision=1, batch=0, turns=0)["applied"]

        assert g.call("borrowAsset", assetId="kit-mix", kind="kit", ownerId="hub",
                      lenderId="rec", holderId="c1", authority="ctrl",
                      transferEventId="ev-bm-1", tick=0, originSiteId="outpost",
                      initialCondition="good", dueTick=10,
                      returnSites=[dict(siteId="outpost", preference=5)],
                      permittedRecipients=["rec"], useUntilTick=8,
                      sessionId=sid, revision=1)["applied"]
        assert g.call("handoffAsset", assetId="kit-mix", eventId="ev-ho-mix",
                      fromHolderId="c1", toHolderId="c2", authority="ctrl", tick=0,
                      siteId="outpost", condition="good", loanRevision=1,
                      possessionConfirmed=True, sessionId=sid, revision=1)["applied"]
        assert g.call("updateAssetReturn", assetId="kit-mix", authority="ctrl",
                      updateRevision=1, tick=0, returnRequested=True,
                      sessionId=sid, revision=1)["applied"]

        _, ret_step = step_to_purpose(g, "c2", "returnAsset", 5, session_id=sid, awaiting=True)
        proof = dict(assetId="kit-mix", holderId="c2", recipientId="rec",
                     siteId="outpost", condition="good", source="ctrl",
                     loanRevision=2, possessionConfirmed=True)
        ev = g.call("respondExecution", sessionId=sid, actorId="c2", revision=1,
                    token=ret_step["token"], success=True, asset=proof)
        assert ev["kind"] == "assetReturned"
        ev_replay = g.call("respondExecution", sessionId=sid, actorId="c2", revision=1,
                           token=ret_step["token"], success=True, asset=proof)
        assert ev_replay == ev
        g.call("save")

    dig = digest_file(slot)
    with client(cfg_path, slot, dotnet=dotnet, expected_sha256=dig) as g:
        st = g.call("assetStatus", assetId="kit-mix")["assets"][0]
        assert st["status"] == "available" and st["holderId"] == "rec" and st["loanRevision"] == 2
    print("PASS: mobile handoffAsset, updateAssetReturn, mixed respondExecution, idempotent replay, verified br2 reload")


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
        verify_prearranged_return_and_recovery(root, GameConnection, args.dotnet)
        verify_handoff_update_and_mixed(root, GameConnection, args.dotnet)
