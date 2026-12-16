"""Authorized delivery endpoints across courier and forager domains (#193)."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, step
from check_social import denied


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["deliveryEndpoints"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["deliveryEndpointsVersion"] == 1
    assert "updateOrderEndpoints" in beh["operations"]


def advance_to_awaiting(g, actor_id, max_until):
    while True:
        cur = g.call("autonomyStatus", actorId=actor_id)
        if cur["actor"].get("waiting") and cur["actor"].get("step"):
            return cur["tick"], cur["actor"]["step"]
        tick = cur["tick"]
        assert tick < max_until, f"{actor_id} did not reach awaiting step before tick {max_until}"
        nxt = cur.get("nextTick")
        until = max(tick + 1, min(max_until, nxt if nxt is not None else max_until))
        batch = cur["batch"] + 1
        g.call("advanceAutonomy", batch=batch, until=until, budget=64)


def drive_to_delivery(g, actor_id, order_id, max_until):
    for _ in range(32):
        st = g.call("orderStatus", orderId=order_id)
        if st["status"] == "delivered":
            return st
        tick, pending = advance_to_awaiting(g, actor_id, max_until)
        place = actor(g, actor_id)["place"]
        purpose = pending["purpose"]
        if purpose in ("seek", "return", "explore") and not pending.get("work"):
            extra = dict(elapsed=pending["travelTicks"]) if pending.get("travelTicks") is not None else {}
            g.call("respondAutonomy", actorId=actor_id, token=pending["token"], success=True, **extra)
        elif purpose in ("deliver", "operate", "collect"):
            w = pending["work"]
            g.call("respondAutonomy", actorId=actor_id, token=pending["token"], success=True,
                   work=dict(orderId=w["orderId"], subjectId=w["subjectId"], quantity=w["quantity"],
                             condition=w["output"], siteId=place, source=w["source"]))
        else:
            raise AssertionError(f"Unexpected purpose {purpose}")
    raise AssertionError(f"Order {order_id} did not finish")


def verify_courier_domain(root, client):
    cfg_plain = root / "courier-plain.json"
    cfg_br2 = root / "courier-br2.json"
    for p, enc in ((cfg_plain, None), (cfg_br2, "br2")):
        cfg = dict(version=1, world=f"courier-{enc or 'plain'}",
                   provides=["actorIds", "opportunities", "actionOutcomes"],
                   enable=["identity", "behavior"])
        if enc:
            cfg["checkpointEncoding"] = enc
        p.write_text(json.dumps(cfg), encoding="utf-8")

    def setup_courier(g):
        g.call("setupAutonomy", execution="host", retention=100, sites=[
            dict(siteId="origin", neighbors=["depotC", "depotA", "depotB"], targets=[]),
            dict(siteId="depotC", neighbors=["origin", "depotA"], targets=[]),
            dict(siteId="depotA", neighbors=["origin", "depotC", "depotB"], targets=[]),
            dict(siteId="depotB", neighbors=["origin", "depotA"], targets=[]),
        ])
        g.call("reviseHabitat", revision=1, kind="connect", siteId="origin", other="depotA", cost=2)
        g.call("reviseHabitat", revision=2, kind="connect", siteId="origin", other="depotB", cost=3)
        g.call("reviseHabitat", revision=3, kind="connect", siteId="depotA", other="depotB", cost=3)
        g.call("defineProcedure", id="courier", version=1,
               operations=[dict(id="seal", input="raw", output="sealed", duration=1)])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("bindActor", actorId="c1", hostKey="c1", kind="courier")
        g.call("addNeed", actorId="c1", needId="energy", level=100)
        g.call("enrollActor", actorId="c1", home="origin", threshold=90)

    # 1. Opt-out parity + Disproof #1 ([depotA] only, close depotA -> retains subject + access blocker)
    slot1 = root / "courier-opt-d1.sim"
    with client(cfg_plain, slot1) as g:
        setup_courier(g)
        g.call("openOrder", orderId="ord-exact", actorId="c1", subjectId="sub-exact", quantity=1,
               condition="sealed", procedureId="courier", version=1, final="sealed",
               destination="depotA", authority="dispatch", deadline=30)
        v_ex = g.call("orderStatus", orderId="ord-exact")
        assert v_ex.get("endpoints") is None and v_ex.get("endpointRevision") is None
        denied(g, "updateOrderEndpoints", orderId="ord-exact", authority="dispatch",
               revision=1, tick=0, endpoints=[dict(siteId="depotB")])
        g.call("reportFacility", actorId="c1", siteId="depotA", source="dispatch",
               revision=1, tick=0, access=True, accepting=True, tools=[])
        done_ex = drive_to_delivery(g, "c1", "ord-exact", 20)
        assert done_ex["siteId"] == "depotA" and done_ex["deliveredSiteId"] == "depotA"

        # New order with only [depotA] authorized on fresh courier c2 at origin; close depotA after departure
        t_cur = g.call("autonomyStatus")["tick"]
        g.call("bindActor", actorId="c2", hostKey="c2", kind="courier")
        g.call("addNeed", actorId="c2", needId="energy", level=100)
        g.call("enrollActor", actorId="c2", home="origin", threshold=90)
        g.call("openOrder", orderId="ord-d1", actorId="c2", subjectId="sub-d1", quantity=1,
               condition="sealed", procedureId="courier", version=1, final="sealed",
               destination="depotA", authority="dispatch", deadline=50,
               endpoints=[dict(siteId="depotA")])
        g.call("reportFacility", actorId="c2", siteId="depotA", source="dispatch",
               revision=1, tick=t_cur, access=True, accepting=True, tools=[])
        g.call("reportFacility", actorId="c2", siteId="depotC", source="dispatch",
               revision=1, tick=t_cur, access=True, accepting=True, tools=[])
        t_cur, m1 = advance_to_awaiting(g, "c2", 25)
        assert m1["purpose"] == "seek" and m1["destination"] == "depotA"
        extra = dict(elapsed=m1["travelTicks"]) if m1.get("travelTicks") is not None else {}
        g.call("respondAutonomy", actorId="c2", token=m1["token"], success=True, **extra)
        t_cur = g.call("autonomyStatus")["tick"]
        g.call("reportFacility", actorId="c2", siteId="depotA", source="dispatch",
               revision=2, tick=t_cur, access=False, accepting=True, tools=[])
        v_d1 = g.call("orderStatus", orderId="ord-d1")
        assert v_d1["status"] == "blocked" and v_d1["blocker"] == "access"
        assert v_d1["holder"] == "c2" and v_d1.get("deliveredSiteId") is None

    # 2. Disproofs #2-#6 + capacity claim + br2 save/reload + receipt replay
    slot2 = root / "courier-br2.sim"
    receipt = None
    first_outcome = None
    upd_replay = None
    with client(cfg_br2, slot2) as g:
        setup_courier(g)
        g.call("openOrder", orderId="ord-flex", actorId="c1", subjectId="sub-flex", quantity=2,
               condition="sealed", procedureId="courier", version=1, final="sealed",
               destination="depotA", authority="dispatch", deadline=60,
               endpoints=[
                   dict(siteId="depotA", preference=10),
                   dict(siteId="depotB", preference=5, capacity=dict(capacityId="bay", slots=1, perUnit=True)),
               ])
        g.call("reportFacility", actorId="c1", siteId="depotC", source="dispatch",
               revision=1, tick=0, access=True, accepting=True, tools=[])
        g.call("reportFacility", actorId="c1", siteId="depotA", source="dispatch",
               revision=1, tick=0, access=True, accepting=True, tools=[])
        g.call("reportFacility", actorId="c1", siteId="depotB", source="dispatch",
               revision=1, tick=0, access=True, accepting=True, tools=[])
        g.call("reportCapacity", siteId="depotB", capacityId="bay", source="dispatch",
               revision=1, tick=0, slots=2, access=True, scope="custody")

        # Ambiguous delivery (waiting=True) at depotA while depotB opens -> reconcile before reroute (Disproof #6)
        _, m_a = advance_to_awaiting(g, "c1", 10)
        assert m_a["purpose"] == "seek" and m_a["destination"] == "depotA"
        extra_a = dict(elapsed=m_a["travelTicks"]) if m_a.get("travelTicks") is not None else {}
        g.call("respondAutonomy", actorId="c1", token=m_a["token"], success=True, **extra_a)
        t_cur, d_a = advance_to_awaiting(g, "c1", 10)
        assert d_a["purpose"] == "deliver"
        g.call("reportFacility", actorId="c1", siteId="depotA", source="dispatch",
               revision=2, tick=t_cur, access=False, accepting=True, tools=[])
        denied(g, "respondAutonomy", actorId="c1", token=d_a["token"], success=True,
               work=dict(orderId="ord-flex", subjectId="sub-flex", quantity=2,
                         condition="sealed", siteId="depotA", source="dispatch"))
        assert g.call("respondAutonomy", actorId="c1", token=d_a["token"], success=False,
                      work=dict(orderId="ord-flex", subjectId="sub-flex", quantity=2,
                                condition="sealed", siteId="depotA", source="dispatch", failure="access"))["kind"] == "refused"

        # Now excludes closer unauthorized depotC and routes toward depotB
        while True:
            t_cur, stp = advance_to_awaiting(g, "c1", 25)
            if stp["purpose"] == "deliver":
                break
            assert stp["destination"] != "depotC", "Unauthorized closer depotC must be excluded"
            extra_s = dict(elapsed=stp["travelTicks"]) if stp.get("travelTicks") is not None else {}
            g.call("respondAutonomy", actorId="c1", token=stp["token"], success=True, **extra_s)

        assert actor(g, "c1")["place"] == "depotB"
        cap_mid = g.call("capacityStatus", siteId="depotB", capacityId="bay")["pools"][0]
        assert cap_mid["occupied"] == 2 and cap_mid["claims"][0].get("operationId") is None

        # Disproof #4: revoke depotB while deliver step + active capacity claim is pending, save br2 & reload
        upd_replay = dict(orderId="ord-flex", authority="dispatch", revision=1, tick=t_cur,
                          endpoints=[dict(siteId="depotA", preference=10)], deadline=60)
        assert g.call("updateOrderEndpoints", **upd_replay)["applied"]
        g.call("save")

    with client(cfg_br2, slot2) as g:
        st_rel = g.call("orderStatus", orderId="ord-flex")
        assert st_rel["status"] == "pending" and st_rel["endpointRevision"] == 1
        d_b = actor(g, "c1")["step"]
        denied(g, "respondAutonomy", actorId="c1", token=d_b["token"], success=True,
               work=dict(orderId="ord-flex", subjectId="sub-flex", quantity=2,
                         condition="sealed", siteId="depotB", source="dispatch"))
        assert g.call("respondAutonomy", actorId="c1", token=d_b["token"], success=False,
                      work=dict(orderId="ord-flex", subjectId="sub-flex", quantity=2,
                                condition="sealed", siteId="depotB", source="dispatch", failure="unavailable"))["kind"] == "refused"
        assert g.call("capacityStatus", siteId="depotB", capacityId="bay")["pools"][0]["occupied"] == 0

        # Re-authorize depotB alongside reopened depotA and deliver once at depotB
        t_cur = g.call("autonomyStatus")["tick"]
        g.call("advanceAutonomy", batch=g.call("autonomyStatus")["batch"] + 1, until=t_cur + 1, budget=64)
        # Re-check later-tick replay of revision 1 returns applied=False!
        assert not g.call("updateOrderEndpoints", **upd_replay)["applied"]

        t_cur = g.call("autonomyStatus")["tick"]
        assert g.call("updateOrderEndpoints", orderId="ord-flex", authority="dispatch",
                      revision=2, tick=t_cur, endpoints=[dict(siteId="depotB", preference=12)])["applied"]
        # Deliver at depotB and verify Disproof #5 (reload + exact replay single completion)
        t_cur, d_b2 = advance_to_awaiting(g, "c1", 40)
        while d_b2["purpose"] == "seek":
            extra_b = dict(elapsed=d_b2["travelTicks"]) if d_b2.get("travelTicks") is not None else {}
            g.call("respondAutonomy", actorId="c1", token=d_b2["token"], success=True, **extra_b)
            t_cur, d_b2 = advance_to_awaiting(g, "c1", 40)
        assert d_b2["purpose"] == "deliver" and actor(g, "c1")["place"] == "depotB"
        receipt = dict(actorId="c1", token=d_b2["token"], success=True,
                       work=dict(orderId="ord-flex", subjectId="sub-flex", quantity=2,
                                 condition="sealed", siteId="depotB", source="dispatch"))
        first_outcome = g.call("respondAutonomy", **receipt)
        assert first_outcome["kind"] == "delivered"
        g.call("save")

    with client(cfg_br2, slot2) as g:
        assert g.call("respondAutonomy", **receipt) == first_outcome
        v_done = g.call("orderStatus", orderId="ord-flex")
        assert v_done["status"] == "delivered" and v_done["siteId"] == "depotB" and v_done["deliveredSiteId"] == "depotB"
    print("PASS: courier endpoints opt-out, Disproofs #1-#6, preference/capacity claims, plain/br2 reloads")


def verify_forager_domain(root, client):
    cfg_path = root / "forager.json"
    cfg_path.write_text(json.dumps(dict(
        version=1, world="forager",
        provides=["actorIds", "opportunities", "actionOutcomes"],
        enable=["identity", "behavior"],
        checkpointEncoding="br2",
    )), encoding="utf-8")
    slot = root / "forager.sim"
    with client(cfg_path, slot) as g:
        g.call("setupAutonomy", execution="host", retention=100, sites=[
            dict(siteId="camp", neighbors=["cacheC", "cacheA", "cacheB"], targets=[]),
            dict(siteId="cacheC", neighbors=["camp"], targets=[]),
            dict(siteId="cacheA", neighbors=["camp"], targets=[]),
            dict(siteId="cacheB", neighbors=["camp"], targets=[]),
        ])
        g.call("reviseHabitat", revision=1, kind="connect", siteId="camp", other="cacheA", cost=2)
        g.call("reviseHabitat", revision=2, kind="connect", siteId="camp", other="cacheB", cost=3)
        g.call("defineProcedure", id="pack", version=1,
               operations=[dict(id="dry", input="raw", output="packed", duration=1)])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("bindActor", actorId="forager", hostKey="forager", kind="forager")
        g.call("addNeed", actorId="forager", needId="energy", level=100)
        g.call("enrollActor", actorId="forager", home="camp", threshold=90)

        g.call("postShortageOrder", ticketId="tkt-f", orderId="ord-f", subjectId="lot-f", quantity=1,
               condition="raw", procedureId="pack", version=1, final="packed", destination="cacheA",
               authority="warden", deadline=45,
               endpoints=[dict(siteId="cacheA", preference=10), dict(siteId="cacheB", preference=5)])
        for site, acc in (("camp", False), ("cacheC", True), ("cacheA", True), ("cacheB", True)):
            g.call("reportFacility", actorId="forager", siteId=site, source="warden",
                   revision=1, tick=0, access=True, accepting=acc, tools=[])

        t_cur, op_step = advance_to_awaiting(g, "forager", 10)
        assert op_step["purpose"] == "operate"
        g.call("respondAutonomy", actorId="forager", token=op_step["token"], success=True,
               work=dict(orderId="ord-f", subjectId="lot-f", quantity=1, condition="packed",
                         siteId="camp", source="warden"))
        t_cur = g.call("autonomyStatus")["tick"]
        assert g.call("depositOrder", orderId="ord-f", actorId="forager", subjectId="lot-f", quantity=1,
                      condition="packed", siteId="camp", source="warden", assignment=0,
                      revision=1, tick=t_cur, readyAt=t_cur, survey=1)["applied"]
        assert g.call("reviseHabitat", revision=3, kind="retire", siteId="cacheA")["applied"]
        assert g.call("shortageStatus", ticketId="tkt-f")["tickets"][0]["status"] == "claimed"
        assert g.call("reportPickup", orderId="ord-f", actorId="forager", subjectId="lot-f", quantity=1,
                      condition="packed", siteId="camp", source="warden", assignment=0,
                      depositRevision=1, revision=1, tick=t_cur, survey=1, state="ready")["applied"]

        v_done = drive_to_delivery(g, "forager", "ord-f", 30)
        assert v_done["status"] == "delivered" and v_done["siteId"] == "cacheB" and v_done["deliveredSiteId"] == "cacheB"
        sh_done = g.call("shortageStatus", ticketId="tkt-f")["tickets"][0]
        assert sh_done["status"] == "delivered" and sh_done["deliveredSiteId"] == "cacheB"
    print("PASS: forager flexible shortage order, stationary custody deposit/pickup, retired cacheA failover to cacheB")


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
        verify_courier_domain(root, GameConnection)
        verify_forager_domain(root, GameConnection)
