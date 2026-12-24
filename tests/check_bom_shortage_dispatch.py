"""Multi-input BOM procedures and shortage-to-order dispatch across host and mixed worlds."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


PLAIN_HEADER = b"SocietySim.Host/1\n"
EPOCH_HEADER = b"SocietySim.Host/E\n"


def denied(game, op: str, /, **fields) -> str:
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with {fields}")


def _cfg(
    root: Path,
    name: str,
    world: str | None = None,
    enable: list[str] | None = None,
    provides: list[str] | None = None,
    encoding: str | None = None,
    extra: dict | None = None,
) -> tuple[Path, Path]:
    manifest: dict = {
        "version": 1,
        "world": world or name,
        "provides": provides if provides is not None else ["actorIds", "opportunities", "actionOutcomes"],
        "enable": enable if enable is not None else ["identity", "behavior"],
    }
    if encoding is not None:
        manifest["checkpointEncoding"] = encoding
    if extra:
        manifest.update(extra)
    cfg = root / f"{name}.json"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg, root / f"{name}.sim"


def _cli(root: Path, dotnet: str, *args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), *args],
        text=True,
        capture_output=True,
        timeout=30,
        check=check,
    )


def _stock(g, target_id: str) -> tuple[int, int]:
    s = g.call("behaviorStatus", targetId=target_id)["stock"]
    return s["units"], s["reserved"]


def _session(g, mixed: bool) -> dict:
    return {"sessionId": g.call("executionStatus")["sessionId"], "revision": 1} if mixed else {}


def _step_and_confirm(g, actor_id: str, until: int, batch: int, mixed: bool, condition: str, site: str, authority: str) -> dict:
    res = g.call("advanceAutonomy", until=until, budget=32, batch=batch)
    st = g.call("autonomyStatus", actorId=actor_id)["actor"]
    assert st["waiting"], (res, st)
    step = st["step"]
    w = step["work"]
    proof = dict(
        orderId=w["orderId"],
        subjectId=w["subjectId"],
        quantity=w["quantity"],
        condition=condition,
        source=w["source"],
        siteId=site,
    )
    payload = dict(actorId=actor_id, token=step["token"], success=True, work=proof) | _session(g, mixed)
    op = "respondExecution" if mixed else "respondAutonomy"
    return g.call(op, **payload)


def test_capabilities_and_zero_overhead_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(_cli(root, dotnet, "modules").stdout)
    beh = {m["id"]: m for m in mods["modules"]}["behavior"]
    assert beh.get("multiInputBomVersion") == 1, beh
    assert beh.get("shortageDispatchVersion") == 1, beh
    for op_name in ("postShortageOrder", "claimShortageOrder", "releaseShortageOrder", "cancelShortageOrder", "shortageStatus"):
        assert op_name in beh["operations"], beh

    caps = mods.get("capabilities", {})
    assert caps.get("multiInputBom") == {"module": "behavior", "version": 1}, caps
    assert caps.get("shortageDispatch") == {"module": "behavior", "version": 1}, caps

    ok_cfg, _ = _cfg(root, "cap-bom-ok", extra={"requiresCapabilities": {"multiInputBom": 1, "shortageDispatch": 1}})
    assert json.loads(_cli(root, dotnet, "check-config", str(ok_cfg)).stdout)["ready"] is True

    bad_cfg, _ = _cfg(
        root,
        "cap-bom-missing",
        provides=["actorIds"],
        enable=["identity"],
        extra={"requiresCapabilities": {"multiInputBom": 1}},
    )
    assert _cli(root, dotnet, "check-config", str(bad_cfg), check=False).returncode != 0

    parity_cfg, parity_slot = _cfg(root, "parity-legacy")
    with GameConnection(parity_cfg, parity_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="p1", hostKey="p1", kind="worker", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineResource", resourceId="part", capacity=10)
        g.call("addNeed", actorId="p1", needId="energy", level=100)
        g.call("supplyTarget", targetId="bin", resourceId="part", units=6, revision=1)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="s", neighbors=[], targets=["bin"])])
        g.call("enrollActor", actorId="p1", home="s")
        g.call("defineProcedure", id="legacy", version=1,
               operations=[dict(id="step1", input="raw", output="done", duration=1, tool="wrench", resource="part", units=1)])
        g.call("reportFacility", actorId="p1", siteId="s", source="ops", revision=1, tick=0, access=True, accepting=True, tools=["wrench"])
        g.call("openOrder", orderId="ord-p", actorId="p1", subjectId="sub-p", quantity=2, condition="raw",
               procedureId="legacy", version=1, final="done", destination="s", authority="ops", deadline=10)
        g.call("advanceAutonomy", until=0, budget=8, batch=1)
        g.call("save")
    raw = json.loads(parity_slot.read_bytes()[len(PLAIN_HEADER) + 32:].decode("utf-8"))
    work_node = raw["behavior"]["autonomy"]["work"]
    assert "shortagePool" not in work_node, work_node
    op_node = work_node["procedures"][0]["operations"][0]
    assert "inputs" not in op_node and "tools" not in op_node, op_node
    batch_node = work_node["batches"][0]
    assert "shortageTicketId" not in batch_node and "unclaimed" not in batch_node, batch_node
    step_work = raw["behavior"]["autonomy"]["minds"][0]["step"]["work"]
    assert "tools" not in step_work and "inputReservations" not in step_work, step_work


def test_host_bom_and_shortage_dispatch(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "alloy-host",
        world="v4s3-host",
        enable=["identity", "economy", "commerce", "institutions", "markets", "social", "workday", "behavior"],
        provides=["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes", "placeIds", "goodIds"],
        encoding="br2",
    )
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("openAccount", account="buyer", currency="coin", amount=100)
        g.call("openAccount", account="worker-acc", currency="coin", amount=10)
        g.call("bindActor", actorId="buyer", hostKey="buyer", kind="patron", tags=[], capabilities=[])
        g.call("bindActor", actorId="w0", hostKey="w0", kind="hauler", tags=["smelt", "inspect"], capabilities=["paidWork"])
        g.call("bindActor", actorId="w1", hostKey="w1", kind="artisan", tags=["smelt", "inspect"], capabilities=["paidWork"])
        g.call("bindActor", actorId="w2", hostKey="w2", kind="artisan", tags=["smelt", "inspect"], capabilities=["paidWork"])
        g.call("bindActor", actorId="w_far", hostKey="w_far", kind="artisan", tags=["inspect"], capabilities=["paidWork"])

        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        for res in ("ore", "flux", "bar"):
            g.call("defineResource", resourceId=res, capacity=20)
        for who in ("w1", "w2", "w_far"):
            g.call("addNeed", actorId=who, needId="energy", level=100)

        g.call("supplyTarget", targetId="bin-ore", resourceId="ore", units=6, revision=1)
        g.call("supplyTarget", targetId="bin-flux", resourceId="flux", units=1, revision=1)  # short for qty=2
        g.call("supplyTarget", targetId="stock-bar", resourceId="bar", units=5, revision=1)  # >= threshold 3

        g.call("setupWorkday",
               residents=[dict(actor="w0", home="bay", account="worker-acc")],
               routes=[dict(id="bay->depot", source="bay", destination="depot", good="bar", employer="buyer",
                            targetStock=2, batch=1, productionTicks=1, travelTicks=1, wage=1)])
        g.call("setupAutonomy", execution="host",
               sites=[dict(siteId="bay", neighbors=["annex"], targets=["bin-ore", "bin-flux", "stock-bar"]),
                      dict(siteId="annex", neighbors=["bay"], targets=[])])
        denied(g, "enrollActor", actorId="w0", home="bay")
        g.call("enrollActor", actorId="w1", home="bay")
        g.call("enrollActor", actorId="w2", home="bay")
        g.call("enrollActor", actorId="w_far", home="annex")

        # Procedure BOM validation negative controls
        denied(g, "defineProcedure", id="bad1", version=1, operations=[dict(id="op", input="a", output="b", duration=1, resource="ore", units=1, inputs=[dict(resourceId="ore", units=1)])])
        denied(g, "defineProcedure", id="bad2", version=1, operations=[dict(id="op", input="a", output="b", duration=1, tool="kiln", tools=["kiln"])])
        denied(g, "defineProcedure", id="bad3", version=1, operations=[dict(id="op", input="a", output="b", duration=1, inputs=[])])
        denied(g, "defineProcedure", id="bad4", version=1, operations=[dict(id="op", input="a", output="b", duration=1, inputs=[dict(resourceId="ore", units=1), dict(resourceId="ore", units=2)])])
        denied(g, "defineProcedure", id="bad5", version=1, operations=[dict(id="op", input="a", output="b", duration=1, tools=["kiln", "kiln"])])

        op_smelt = dict(
            id="smelt",
            input="raw",
            output="cast",
            duration=3,
            capability="smelt",
            inputs=[dict(resourceId="ore", units=2), dict(resourceId="flux", units=1)],
            tools=["crucible", "tongs"],
        )
        op_inspect = dict(id="inspect", input="cast", output="plate", duration=1, capability="inspect")
        assert g.call("defineProcedure", id="alloy", version=1, operations=[op_smelt, op_inspect])["applied"]

        # Commerce + Market shortage signal linkage
        g.call("trade", eventId="proc-1", kind="procure", actorId="buyer", tick=0, site="bay", good="plate", units=2, price=5, wage=1, due=40)
        g.call("configureMarket", eventId="mkt-cfg", site="bay", good="plate", basePrice=10, minPrice=5, maxPrice=30, stepBps=500, tick=0)
        g.call("recordMarketSignal", eventId="mkt-short", site="bay", good="plate", kind="shortage", units=2, tick=0)
        denied(g, "postShortageOrder", ticketId="bad-ref", orderId="so-bad", subjectId="sub-bad", quantity=2,
               condition="raw", procedureId="alloy", version=1, final="plate", destination="bay",
               authority="ops", deadline=40, commerceReference="no-such-ref")

        g.call("beginDeltaFeed", capacity=64)
        # Threshold-triggered ticket waits because stock-bar Available=5 >= threshold=3
        assert g.call("postShortageOrder", ticketId="tk-alloy", orderId="ord-alloy", subjectId="batch-alloy",
                      quantity=2, condition="raw", procedureId="alloy", version=1, final="plate",
                      destination="bay", authority="ops", deadline=40, importance=70, requirePaidWork=True,
                      shortageTargetId="stock-bar", shortageThreshold=3, commerceReference="mkt-short")["applied"]
        assert g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]["status"] == "waiting"
        denied(g, "claimShortageOrder", ticketId="tk-alloy", actorId="w1", authority="ops", claimRevision=1, tick=0)

        # Drop stock-bar via reconcileTarget below threshold (5 -> 2 < 3) => waiting -> open & delta emitted
        g.call("reconcileTarget", world="v4s3-host", targetId="stock-bar", units=2, revision=1, tick=0, source="ops", reason="drawdown")
        assert g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]["status"] == "open"
        opened_deltas = [e for e in g.call("pollDeltas", sinceCursor=0, limit=32)["entries"] if e["kind"] == "shortageOpened"]
        assert len(opened_deltas) == 1 and opened_deltas[0]["referenceId"] == "tk-alloy", opened_deltas

        # Workday actor excluded from manual ClaimShortageOrder
        assert "workday" in denied(g, "claimShortageOrder", ticketId="tk-alloy", actorId="w0", authority="ops", claimRevision=1, tick=0).lower()

        # Autonomous claim picks deterministically (w1 < w2); single claimant blocks w2
        g.call("reportFacility", actorId="w1", siteId="bay", source="ops", revision=1, tick=0, access=True, accepting=True, tools=["crucible"])
        g.call("advanceAutonomy", until=0, budget=8, batch=1)
        tv = g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]
        assert tv["status"] == "claimed" and tv["claimant"] == "w1", tv
        # Missing second tool ("tongs") blocks with zero partial reservations
        assert tv["blocker"] == "equipment", tv
        assert _stock(g, "bin-ore") == (6, 0) and _stock(g, "bin-flux") == (1, 0)
        denied(g, "claimShortageOrder", ticketId="tk-alloy", actorId="w2", authority="ops", claimRevision=1, tick=0)
        denied(g, "claimShortageOrder", ticketId="tk-alloy", actorId="w2", authority="ops", claimRevision=2, tick=0)

        # Report both tools while flux is short (1 < 2 required): stock blocker & STILL zero partial reservation on ore
        g.call("reportFacility", actorId="w1", siteId="bay", source="ops", revision=2, tick=0, access=True, accepting=True, tools=["crucible", "tongs"])
        ov = g.call("orderStatus", orderId="ord-alloy")
        assert ov["blocker"] == "stock" and _stock(g, "bin-ore") == (6, 0) and _stock(g, "bin-flux") == (1, 0)

        # Supply missing flux -> atomic multi-input reservation starts immediately at tick 0 (due=3)
        g.call("supplyTarget", targetId="bin-flux", resourceId="flux", units=3, revision=2)
        g.call("advanceAutonomy", until=0, budget=8, batch=2)
        st_w1 = g.call("autonomyStatus", actorId="w1")["actor"]
        assert st_w1["step"]["purpose"] == "operate" and st_w1["step"]["dueTick"] == 3
        assert len(st_w1["step"]["work"]["inputReservations"]) == 2
        assert _stock(g, "bin-ore") == (6, 4) and _stock(g, "bin-flux") == (4, 2)

        # ReconcileTarget guard covers BOTH BOM ingredients
        denied(g, "reconcileTarget", world="v4s3-host", targetId="bin-ore", units=3, revision=1, tick=0, source="ops", reason="short")
        denied(g, "reconcileTarget", world="v4s3-host", targetId="bin-flux", units=1, revision=1, tick=0, source="ops", reason="short")

        # Cancel pre-due at tick 1 -> atomic release of both BOM targets, save, reopen across process restart
        g.call("advanceAutonomy", until=1, budget=8, batch=3)
        proof_cancel = dict(orderId="ord-alloy", subjectId="batch-alloy", quantity=2, condition="raw", source="ops", siteId="bay", failure="interrupted")
        cev = g.call("cancelOperation", actorId="w1", token=st_w1["step"]["token"], orderId="ord-alloy",
                     authority="ops", assignment=0, identity=1, tick=1, evidenceId="cn-1", unconsumed=True, work=proof_cancel)
        assert cev["kind"] == "cancelled" and _stock(g, "bin-ore") == (6, 0) and _stock(g, "bin-flux") == (4, 0)

        # Restart step at tick 1 and save pending br2 checkpoint
        g.call("reportFacility", actorId="w1", siteId="bay", source="ops", revision=3, tick=1, access=True, accepting=True, tools=["crucible", "tongs"])
        g.call("advanceAutonomy", until=1, budget=8, batch=4)
        assert _stock(g, "bin-ore") == (6, 4) and _stock(g, "bin-flux") == (4, 2)
        g.call("save")

    # Fresh process reload mid-BOM: settle step 1, revoke w1 permissions -> preserves partial custody -> explicit release -> w2 completes & delivers
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        assert _stock(g, "bin-ore") == (6, 4) and _stock(g, "bin-flux") == (4, 2)
        res1 = _step_and_confirm(g, "w1", until=4, batch=5, mixed=False, condition="cast", site="bay", authority="ops")
        assert res1["kind"] == "processed"
        assert _stock(g, "bin-ore") == (2, 0) and _stock(g, "bin-flux") == (2, 0)
        # OpenOrder cannot collide with active shortage OrderId even with matching fields
        denied(g, "openOrder", orderId="ord-alloy", actorId="w2", subjectId="batch-alloy", quantity=2,
               condition="raw", procedureId="alloy", version=1, final="plate", destination="bay", authority="ops", deadline=40)

        # Revoke w1 inspect capability -> w1 holds partial custody (Completed=1, Condition="cast"); RetireActor rejects; Workday still rejects w1
        g.call("bindActor", actorId="w1", hostKey="w1", kind="artisan", tags=[], capabilities=[], expectedRevision=1)
        g.call("advanceAutonomy", until=5, budget=8, batch=6)
        tv_partial = g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]
        assert tv_partial["status"] == "claimed" and tv_partial["claimant"] == "w1" and "claimExpiresAt" not in tv_partial
        assert tv_partial["condition"] == "cast" and tv_partial["completed"] == 1
        assert "custody" in denied(g, "retireActor", world="v4s3-host", eventId="loss-w1", actorId="w1",
                                   identityRevision=2, revision=0, tick=5, reason="quit").lower()

        # Explicit host release at confirmed site preserves Condition, Completed & SiteId ("bay"), blocking remote teleportation by w_far at "annex"
        assert g.call("releaseShortageOrder", ticketId="tk-alloy", actorId="w1", authority="ops",
                      claimRevision=tv_partial["claimRevision"] + 1, tick=5, reason="revoked", siteId="bay")["applied"]
        tv_open = g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]
        assert tv_open["status"] == "open" and tv_open["condition"] == "cast" and tv_open["completed"] == 1
        assert g.call("orderStatus", orderId="ord-alloy")["siteId"] == "bay"
        denied(g, "claimShortageOrder", ticketId="tk-alloy", actorId="w_far", authority="ops", claimRevision=tv_open["claimRevision"] + 1, tick=5)

        # w2 claims (manually via open token or autonomously) & delivers final plate!
        g.call("reportFacility", actorId="w2", siteId="bay", source="ops", revision=1, tick=5, access=True, accepting=True, tools=[])
        res2 = _step_and_confirm(g, "w2", until=6, batch=7, mixed=False, condition="plate", site="bay", authority="ops")
        assert res2["kind"] == "processed"
        res3 = _step_and_confirm(g, "w2", until=7, batch=8, mixed=False, condition="plate", site="bay", authority="ops")
        assert res3["kind"] == "delivered"
        assert g.call("shortageStatus", ticketId="tk-alloy")["tickets"][0]["status"] == "delivered"
        assert g.call("orderStatus", orderId="ord-alloy")["status"] == "delivered"


def test_mixed_mode_timeout_retirement_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "circuit-mixed",
        world="v4s3-mixed",
        enable=["identity", "behavior"],
        encoding="br1",
    )
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for who, tags in (("w1", ["assemble"]), ("w2", ["assemble"]), ("w3", ["assemble"])):
            g.call("bindActor", actorId=who, hostKey=who, kind="tech", tags=tags, capabilities=[])
        for res in ("board", "chip"):
            g.call("defineResource", resourceId=res, capacity=20)
        g.call("defineNeed", needId="charge", capacity=100, decay=0)
        for who in ("w1", "w2", "w3"):
            g.call("addNeed", actorId=who, needId="charge", level=100)
        g.call("supplyTarget", targetId="bin-b", resourceId="board", units=6, revision=1)
        g.call("supplyTarget", targetId="bin-c", resourceId="chip", units=6, revision=1)
        g.call("setupAutonomy", execution="mixed", sites=[dict(siteId="bench", neighbors=[], targets=["bin-b", "bin-c"])])
        for who, imp in (("w1", 30), ("w2", 20), ("w3", 10)):
            g.call("enrollActor", actorId=who, home="bench", importance=imp)
            g.call("setExecutor", actorId=who, executor="host", batch=0, turns=0, **_session(g, True))
        g.call("defineProcedure", id="pcb", version=1, operations=[
            dict(id="solder", input="blank", output="assembled", duration=2, capability="assemble",
                 inputs=[dict(resourceId="board", units=1), dict(resourceId="chip", units=2)], tools=["iron"])
        ])
        # ClaimTimeout=3 -> w1 takes ticket without facility reports -> stalls -> timeout at tick 3 wakes w2
        assert g.call("postShortageOrder", ticketId="tk-pcb", orderId="ord-pcb", subjectId="sub-pcb",
                      quantity=2, condition="blank", procedureId="pcb", version=1, final="assembled",
                      destination="bench", authority="lab", deadline=30, claimTimeout=3)["applied"]
        g.call("advanceAutonomy", until=0, budget=16, batch=1, sessionId=g.call("executionStatus")["sessionId"])
        assert g.call("shortageStatus", ticketId="tk-pcb")["tickets"][0]["claimant"] == "w1"

        g.call("advanceAutonomy", until=3, budget=32, batch=2, sessionId=g.call("executionStatus")["sessionId"])
        t3 = g.call("shortageStatus", ticketId="tk-pcb")["tickets"][0]
        assert t3["status"] == "claimed" and t3["claimant"] == "w2" and t3["claimExpiresAt"] == 6, t3

        # Retiring untouched w2 auto-requeues tk-pcb to open ("retired"), letting w3 claim and finish across restart!
        g.call("retireActor", world="v4s3-mixed", eventId="ret-w2", actorId="w2", identityRevision=1,
               revision=1, tick=3, reason="reassigned", sessionId=g.call("executionStatus")["sessionId"])
        t_ret = g.call("shortageStatus", ticketId="tk-pcb")["tickets"][0]
        assert t_ret["status"] == "open" and t_ret["lastReleaseReason"] == "retired", t_ret

        g.call("reportFacility", actorId="w3", siteId="bench", source="lab", revision=1, tick=3, access=True, accepting=True, tools=["iron"])
        g.call("advanceAutonomy", until=3, budget=16, batch=3, sessionId=g.call("executionStatus")["sessionId"])
        assert g.call("shortageStatus", ticketId="tk-pcb")["tickets"][0]["claimant"] == "w3"
        assert _stock(g, "bin-b") == (6, 2) and _stock(g, "bin-c") == (6, 4)
        g.call("save")

    # Tamper copy check (corrupt br1 payload and confirm open fails loudly)
    plain_cfg, plain_slot = _cfg(root, "circuit-tamper", world="v4s3-tamper")
    with GameConnection(plain_cfg, plain_slot, dotnet=dotnet) as g:
        g.call("defineResource", resourceId="board", capacity=10)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="bench", neighbors=[], targets=[])])
        g.call("defineProcedure", id="p", version=1, operations=[dict(id="op", input="a", output="b", duration=1)])
        g.call("postShortageOrder", ticketId="tk-1", orderId="ord-1", subjectId="sub-1", quantity=1,
               condition="a", procedureId="p", version=1, final="b", destination="bench", authority="lab", deadline=10)
        g.call("save")
    raw_bytes = plain_slot.read_bytes()
    header, rest = raw_bytes.split(b"\n", 1)
    tampered = json.loads(rest[32:].decode("utf-8"))
    tampered["behavior"]["autonomy"]["work"]["shortagePool"][0]["status"] = "delivered"
    tampered_bytes = json.dumps(tampered).encode("utf-8")
    tamper_slot = root / "tamper-bad.sim"
    tamper_slot.write_bytes(header + b"\n" + hashlib.sha256(tampered_bytes).digest() + tampered_bytes)
    tamper_cfg, _ = _cfg(root, "circuit-tamper-cfg", world="v4s3-tamper")
    tamper_res = _cli(root, dotnet, "connect", str(tamper_cfg), str(tamper_slot), check=False)
    assert tamper_res.returncode != 0 and "behavior" in (tamper_res.stdout + tamper_res.stderr).lower(), tamper_res

    # Reopen mixed slot in a brand new process and verify new sessionId completes delivery
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        # Advance to due=5 with fresh mixed sessionId and settle
        sid = g.call("executionStatus")["sessionId"]
        g.call("advanceAutonomy", until=5, budget=16, batch=4, sessionId=sid)
        step = g.call("autonomyStatus", actorId="w3")["actor"]["step"]
        w = step["work"]
        res = g.call("respondExecution", actorId="w3", token=step["token"], success=True,
                     work=dict(orderId=w["orderId"], subjectId=w["subjectId"], quantity=w["quantity"],
                               condition="assembled", source=w["source"], siteId="bench"),
                     sessionId=sid, revision=1)
        assert res["kind"] == "processed"
        assert _stock(g, "bin-b") == (4, 0) and _stock(g, "bin-c") == (2, 0)
        g.call("advanceAutonomy", until=6, budget=16, batch=5, sessionId=sid)
        step_del = g.call("autonomyStatus", actorId="w3")["actor"]["step"]
        done = g.call("respondExecution", actorId="w3", token=step_del["token"], success=True,
                      work=dict(orderId=w["orderId"], subjectId=w["subjectId"], quantity=w["quantity"],
                                condition="assembled", source=w["source"], siteId="bench"),
                      sessionId=sid, revision=1)
        assert done["kind"] == "delivered"
        assert g.call("shortageStatus", ticketId="tk-pcb")["tickets"][0]["status"] == "delivered"


def main(argv: list[str] | None = None) -> None:
    if not __debug__:
        raise RuntimeError("Enable Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("starter", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args(argv)
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(args.starter) as archive:
            archive.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection
        test_capabilities_and_zero_overhead_parity(root, args.dotnet, GameConnection)
        test_host_bom_and_shortage_dispatch(root, args.dotnet, GameConnection)
        test_mixed_mode_timeout_retirement_and_tamper(root, args.dotnet, GameConnection)
    print("PASS V4-S3 multi-input BOM & shortage-to-order dispatch (host, mixed, br1/br2, Workday, timeout, retire, custody)")


if __name__ == "__main__":
    main()
