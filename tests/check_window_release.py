"""Release unused window of a fulfilled one-shot agreement (#212)."""
import argparse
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
    assert info["capabilities"]["windowRelease"]["version"] == 1
    assert info["capabilities"]["agreement"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["windowReleaseVersion"] == 1
    assert "checkCommitmentConflict" in beh["operations"]


def setup_scenario(g, actor_id, other_id, need_a, need_b, action_a, action_b, target_id, host=True):
    for n in ("energy", need_a, need_b):
        g.call("defineNeed", needId=n, capacity=100, decay=0)
    g.call("defineResource", resourceId="slot", capacity=50)
    g.call("defineAction", actionId=action_a, resourceId="slot", units=1, version=1, duration=1,
           agreementOnly=True, effects=[dict(needId=need_a, delta=10)])
    g.call("defineAction", actionId=action_b, resourceId="slot", units=1, version=1, duration=1,
           agreementOnly=True, effects=[dict(needId=need_b, delta=10)])
    g.call("supplyTarget", targetId=target_id, resourceId="slot", units=20, revision=1)
    g.call("setupAutonomy", execution="host" if host else "sim",
           sites=[dict(siteId="site", neighbors=[], targets=[target_id])])
    for who in (actor_id, other_id):
        g.call("bindActor", actorId=who, hostKey=who, kind="participant")
        g.call("addNeed", actorId=who, needId="energy", level=100)
        g.call("addNeed", actorId=who, needId=need_a, level=80 if who == actor_id else 100)
        g.call("addNeed", actorId=who, needId=need_b, level=80 if who == actor_id else 100)
        g.call("enrollActor", actorId=who, home="site", threshold=75)


def run_vocabulary_suite(root, GameConnection, cfg, cfg_ex, label, actor_id, other_id, need_a, need_b, action_a, action_b, target_id, encoding):
    # 1. Early release option [0, 30) with pending/ambiguous retention -> confirm -> [10, 20) admissible + reopen/retry/crossed consent
    slot = root / f"wr-{label}-{encoding}.sim"
    key1 = dict(proposalId=f"p1-{label}", revision=1, actorId=actor_id, authority="desk")
    key2 = dict(proposalId=f"p2-{label}", revision=1, actorId=actor_id, authority="desk")
    with GameConnection(cfg, slot) as g:
        setup_scenario(g, actor_id, other_id, need_a, need_b, action_a, action_b, target_id, host=True)
        p1 = dict(key1, other=other_id, expires=10, terms=[
            dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=0, end=30, windowPolicy="releaseOnFulfillment")
        ])
        assert g.call("submitOffer", **p1)["applied"]
        dec1 = g.call("considerOffer", **key1)
        assert dec1["decision"] == "accept" and dec1["termId"] == "t1"
        assert g.call("authorizeOffer", **key1, termId="t1", token=dec1["token"], approved=True)["applied"]

        pre = g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)
        assert pre["conflicts"] and pre["reservedUntil"] == 30 and pre.get("freedAt") is None
        assert pre["blockingReservations"][0]["windowPolicy"] == "releaseOnFulfillment"

        # Pending step retains reservation
        b0 = step(g, 0, 16)
        pending = next(e["step"] for e in b0 if e["kind"] == "act")
        assert pending["actionId"] == action_a
        assert g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)["conflicts"]

        # Ambiguous / declined host reply at tick 1 retains reservation
        step(g, 1, 16)
        assert g.call("respondAutonomy", actorId=actor_id, token=pending["token"], success=False)["kind"] == "declined"
        assert g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)["conflicts"]
        p2_def = dict(proposalId=f"p2-def-{label}", revision=1, actorId=actor_id, other=other_id, authority="desk", expires=12,
                      terms=[dict(termId="t2", actionId=action_b, version=1, targetId=target_id, start=10, end=20)])
        assert g.call("submitOffer", **p2_def)["applied"]
        assert g.call("considerOffer", proposalId=f"p2-def-{label}", revision=1, actorId=actor_id, authority="desk")["decision"] == "defer"

        # Confirmed completion early at tick 2 frees [2, 30)
        b2 = step(g, 2, 16)
        st_ok = [e["step"] for e in b2 if e["kind"] == "act"][-1]
        receipt1 = dict(actorId=actor_id, token=st_ok["token"], success=True)
        assert g.call("respondAutonomy", **receipt1)["kind"] == "completed"

        ov1 = g.call("offerStatus", **key1)
        assert ov1["windowPolicy"] == "releaseOnFulfillment"
        assert ov1["reservationActive"] is False and ov1["reservedUntil"] == 2 and ov1["releasedAt"] == 2
        freed = g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)
        assert not freed["conflicts"] and freed.get("reservedUntil") is None and freed["freedAt"] == 2
        assert freed["relevantReservations"][0]["status"] == "releasedOnFulfillment"

        # Second duty in [10, 20) becomes admissible cleanly
        p2 = dict(key2, other=other_id, expires=12, terms=[
            dict(termId="t2", actionId=action_b, version=1, targetId=target_id, start=10, end=20)
        ])
        assert g.call("submitOffer", **p2)["applied"]
        dec2 = g.call("considerOffer", **key2)
        assert dec2["decision"] == "accept" and dec2["termId"] == "t2"
        end2 = dict(key2, termId="t2", token=dec2["token"], approved=True)
        assert g.call("authorizeOffer", **end2)["applied"]

        # Crossed consent: revising windowPolicy invalidates prior consent token
        p_cross_v1 = dict(proposalId=f"px-{label}", revision=1, actorId=actor_id, other=other_id, authority="desk", expires=8,
                          terms=[dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=21, end=30, windowPolicy="releaseOnFulfillment")])
        assert g.call("submitOffer", **p_cross_v1)["applied"]
        dx1 = g.call("considerOffer", proposalId=f"px-{label}", revision=1, actorId=actor_id, authority="desk")
        assert dx1["decision"] == "accept" and dx1["token"]
        p_cross_v2 = dict(p_cross_v1, revision=2,
                          terms=[dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=21, end=30, windowPolicy="exclusiveThroughEnd")])
        assert g.call("submitOffer", **p_cross_v2)["applied"]
        denied(g, "authorizeOffer", proposalId=f"px-{label}", revision=2, actorId=actor_id, authority="desk",
               termId="t1", token=dx1["token"], approved=True)
        denied(g, "authorizeOffer", proposalId=f"px-{label}", revision=1, actorId=actor_id, authority="desk",
               termId="t1", token=dx1["token"], approved=True)
        g.call("save")

    # Reopen, retry exact host + endorsement receipts (no double charge!), then execute second duty in [10, 20)
    with GameConnection(cfg, slot) as g:
        assert g.call("respondAutonomy", **receipt1)["kind"] == "completed"
        assert not g.call("authorizeOffer", **end2)["applied"]
        assert g.call("behaviorStatus", targetId=target_id)["stock"]["units"] == 19
        b_next = step(g, 11, 16)
        st2 = [e["step"] for e in b_next if e["kind"] == "act"][-1]
        assert st2["actionId"] == action_b
        assert g.call("respondAutonomy", actorId=actor_id, token=st2["token"], success=True)["kind"] == "completed"
        assert g.call("behaviorStatus", targetId=target_id)["stock"]["units"] == 18

    # 2. Exclusive standby contrast + external permit binding on windowPolicy
    slot_ex = root / f"wr-ex-{label}-{encoding}.sim"
    key_ex = dict(proposalId=f"pex-{label}", revision=1, actorId=actor_id, authority="desk")
    with GameConnection(cfg_ex, slot_ex) as g:
        setup_scenario(g, actor_id, other_id, need_a, need_b, action_a, action_b, target_id, host=True)
        g.call("bindActor", actorId="ext_ctrl", hostKey="hk_ext", kind="external")
        p_ext_ex = dict(proposalId=f"pext-{label}", revision=1, actorId=actor_id, other="ext_ctrl",
                        identityRevision=1, authority="desk", expires=6,
                        terms=[dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=0, end=30, windowPolicy="exclusiveThroughEnd")])
        p_ext_rel = dict(p_ext_ex, terms=[dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=0, end=30, windowPolicy="releaseOnFulfillment")])
        assert g.call("permitOffer", world=f"w-{label}-{encoding}-ex", proposal=p_ext_ex, revision=1, tick=0, until=6, permitted=True)["applied"]
        denied(g, "submitOffer", **p_ext_rel)

        p_ex = dict(key_ex, other=other_id, expires=10, terms=[
            dict(termId="t1", actionId=action_a, version=1, targetId=target_id, start=0, end=30, windowPolicy="exclusiveThroughEnd")
        ])
        assert g.call("submitOffer", **p_ex)["applied"]
        dec_ex = g.call("considerOffer", **key_ex)
        assert g.call("authorizeOffer", **key_ex, termId="t1", token=dec_ex["token"], approved=True)["applied"]
        b_ex = step(g, 1, 16)
        st_ex = [e["step"] for e in b_ex if e["kind"] == "act"][-1]
        assert g.call("respondAutonomy", actorId=actor_id, token=st_ex["token"], success=True)["kind"] == "completed"

        ov_ex = g.call("offerStatus", **key_ex)
        assert ov_ex["windowPolicy"] == "exclusiveThroughEnd" and ov_ex["reservationActive"] is True and ov_ex.get("releasedAt") is None
        conf_ex = g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)
        assert conf_ex["conflicts"] and conf_ex["reservedUntil"] == 30 and conf_ex.get("freedAt") is None
        p_late = dict(proposalId=f"p2-ex-{label}", revision=1, actorId=actor_id, other=other_id, authority="desk", expires=12,
                      terms=[dict(termId="t2", actionId=action_b, version=1, targetId=target_id, start=10, end=20)])
        assert g.call("submitOffer", **p_late)["applied"]
        assert g.call("considerOffer", proposalId=f"p2-ex-{label}", revision=1, actorId=actor_id, authority="desk")["decision"] == "defer"
        step(g, 30, 16)
        after_ex = g.call("checkCommitmentConflict", actorId=actor_id, start=10, end=20)
        assert not after_ex["conflicts"] and after_ex["freedAt"] == 30 and after_ex["relevantReservations"][0]["status"] == "expired"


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
                ("maint", "technician", "dispatcher", "panelCalibrated", "valveChecked", "inspectPanel", "calibrateValve", "panelBay"),
                ("forage", "forager", "keeper", "mineralNeed", "grazeNeed", "visitSaltLick", "grazeMeadow", "saltLick"),
            ):
                label, a_id, o_id, na, nb, act_a, act_b, tgt = vocab
                cfg_main_data = base | dict(world=f"w-{label}-{enc}", enable=base["enable"] + ["social"])
                cfg_ex_data = base | dict(world=f"w-{label}-{enc}-ex", enable=base["enable"] + ["social"])
                if enc == "br2":
                    cfg_main_data["checkpointEncoding"] = "br2"
                    cfg_ex_data["checkpointEncoding"] = "br2"
                cfg_main = root / f"cfg-{label}-{enc}.json"
                cfg_main.write_text(json.dumps(cfg_main_data), encoding="utf-8")
                # Also write dedicated world config for exclusive permitOffer test matching world id
                cfg_ex = root / f"cfg-{label}-{enc}-ex.json"
                cfg_ex.write_text(json.dumps(cfg_ex_data), encoding="utf-8")

                # Execute early-release path using cfg_main, and exclusive permit path using cfg_ex cleanly
                # Split neatly into helper call below
                run_vocabulary_suite(root, GameConnection, cfg_main, cfg_ex, label, a_id, o_id, na, nb, act_a, act_b, tgt, enc)
        print("PASS: window release (plain & br2), maintenance visit and resource occupancy, pending/ambiguous retention, exclusive standby, reopen/retry, crossed consent/permit.")
