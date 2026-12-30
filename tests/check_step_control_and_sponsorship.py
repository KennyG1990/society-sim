"""CLI and starter ZIP checks for step attribution, rejection disposition, cancelStep, and caravan sponsorship (#271/#273)."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def _cfg(
    root: Path,
    name: str,
    enable: list[str],
    provides: list[str],
    world: str | None = None,
    encoding: str | None = None,
    compaction: dict | None = None,
    extra: dict | None = None,
) -> tuple[Path, Path]:
    manifest: dict = {
        "version": 1,
        "judgment": "exact",
        "world": world or name,
        "provides": provides,
        "enable": enable,
    }
    if encoding is not None:
        manifest["checkpointEncoding"] = encoding
    if compaction is not None:
        manifest["compaction"] = compaction
    if extra:
        manifest.update(extra)
    cfg = root / f"{name}.json"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg, root / f"{name}.sim"


def test_catalog_and_opt_out_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(
        subprocess.check_output([dotnet, str(root / "SocietySim.Cli.dll"), "modules"], text=True, encoding="utf-8")
    )
    caps = mods["capabilities"]
    for cap in ("stepAttribution", "rejectionDisposition", "stepCancellation"):
        assert caps[cap] == {"module": "behavior", "version": 1}, caps
    assert caps["caravanSponsorship"] == {"module": "network", "version": 1}, caps

    by_id = {m["id"]: m for m in mods["modules"]}
    beh = by_id["behavior"]
    assert beh["stepAttributionVersion"] == 1
    assert beh["rejectionDispositionVersion"] == 1
    assert beh["stepCancellationVersion"] == 1
    assert "cancelStep" in beh["operations"]
    assert by_id["network"]["caravanSponsorshipVersion"] == 1
    assert (root / "step-control-and-sponsorship.md").is_file()

    ok_cfg, _ = _cfg(
        root,
        "cap-check",
        ["identity", "behavior", "network"],
        ["actorIds", "opportunities", "actionOutcomes"],
        extra={
            "requiresCapabilities": {
                "stepAttribution": 1,
                "rejectionDisposition": 1,
                "stepCancellation": 1,
                "caravanSponsorship": 1,
            }
        },
    )
    chk = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(ok_cfg)],
        capture_output=True, text=True, check=True,
    )
    assert json.loads(chk.stdout)["ready"] is True

    for enc in (None, "br2"):
        label = enc or "plain"
        compaction = {
            "retainObservations": 1,
            "retainTransfers": 1,
            "retainUses": 1,
            "retainHabitatChanges": 1,
            "retainNeedDeltas": 1,
            "retainSettledOrders": 1,
            "retainSettledHazards": 1,
        } if enc == "br2" else None
        slot_bytes: list[bytes] = []
        for idx in ("a", "b"):
            cfg, slot = _cfg(
                root,
                f"parity-{label}-{idx}",
                ["identity", "behavior", "economy", "commerce", "network"],
                ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
                world=f"parity-{label}",
                encoding=enc,
                compaction=compaction,
            )
            with GameConnection(cfg, slot, dotnet=dotnet) as g:
                g.call("bindActor", actorId="w1", hostKey="w1", kind="worker")
                g.call("bindActor", actorId="lead", hostKey="lead", kind="courier")
                g.call("openAccount", account="lead", currency="coin", amount=40)
                g.call("trade", eventId="lot-1", kind="stock", actorId="lead", tick=0, site="origin", good="ore", units=3)
                g.call("defineNeed", needId="energy", capacity=100, decay=1, weight=3)
                g.call("defineResource", resourceId="ration", capacity=10)
                g.call("defineAction", actionId="eat", version=1, resourceId="ration", units=1, duration=2,
                       effects=[{"needId": "energy", "delta": 40}], retryDelay=2)
                g.call("supplyTarget", targetId="bin-1", resourceId="ration", units=5, revision=1)
                g.call("setupAutonomy", execution="host", sites=[
                    {"siteId": "origin", "neighbors": [], "targets": ["bin-1"]},
                    {"siteId": "dest", "neighbors": ["origin"], "targets": []},
                ])
                g.call("addNeed", actorId="w1", needId="energy", level=40)
                g.call("enrollActor", actorId="w1", home="origin", threshold=80)
                g.call("defineSettlement", eventId="ds-1", tick=0, siteId="origin")
                g.call("defineSettlement", eventId="ds-2", tick=0, siteId="dest")
                g.call("defineRoute", eventId="dr-1", tick=0, routeId="r-1", fromSiteId="origin", toSiteId="dest",
                       latencyTicks=1, travelTicks=2)
                step = g.call("advanceAutonomy", until=0, budget=8, batch=1)["events"][0]["step"]
                assert "attribution" not in step
                g.call("advanceAutonomy", until=step["dueTick"], budget=8, batch=2)
                g.call("respondAutonomy", actorId="w1", token=step["token"], success=False)
                g.call("dispatchCaravan", eventId="dc-1", tick=2, caravanId="c-1", routeId="r-1",
                       fromSiteId="origin", toSiteId="dest", leaderId="lead",
                       cargo=[{"lotId": "lot-1", "good": "ore", "units": 3}], coinEscrow=10, coinAccount="lead")
                g.call("advanceAutonomy", until=4, budget=8, batch=3)
                g.call("arriveCaravan", eventId="ac-1", tick=4, caravanId="c-1")
                g.call("save")
            slot_bytes.append(slot.read_bytes())
        assert slot_bytes[0] == slot_bytes[1], f"Opt-out byte parity mismatch on {label}"


def test_step_control_and_sponsorship_cli(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "cli-flow",
        ["identity", "memory", "affect", "economy", "commerce", "behavior", "network"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
        extra={
            "requiresCapabilities": {
                "stepAttribution": 1,
                "rejectionDisposition": 1,
                "stepCancellation": 1,
                "caravanSponsorship": 1,
            }
        },
    )
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for actor_id, caps in (("patron", ["witness"]), ("w1", []), ("lead", [])):
            g.call("bindActor", actorId=actor_id, hostKey=actor_id, kind="worker", capabilities=caps)
        g.call("registerActor", actorId="patron")
        g.call("openAccount", account="patron", currency="coin", amount=100)
        g.call("trade", eventId="lot-p", kind="stock", actorId="patron", tick=0, site="origin", good="ore", units=5)

        g.call("defineNeed", needId="energy", capacity=100, decay=0, weight=3)
        g.call("defineResource", resourceId="ration", capacity=20)
        g.call("defineAction", actionId="slowAct", version=1, resourceId="ration", units=2, duration=8,
               effects=[{"needId": "energy", "delta": 40}])
        g.call("defineAction", actionId="fastAct", version=1, resourceId="ration", units=1, duration=8,
               effects=[{"needId": "energy", "delta": 35}], cost=1)
        g.call("supplyTarget", targetId="bin-a", resourceId="ration", units=6, revision=1)
        g.call("supplyTarget", targetId="bin-b", resourceId="ration", units=6, revision=1)

        g.call("setupAutonomy", execution="mixed", attributeCauses=True, sites=[
            {"siteId": "origin", "neighbors": ["dest"], "targets": ["bin-a", "bin-b"]},
            {"siteId": "dest", "neighbors": ["origin"], "targets": []},
        ])
        for actor_id in ("patron", "w1"):
            g.call("addNeed", actorId=actor_id, needId="energy", level=40)
            g.call("enrollActor", actorId=actor_id, home="origin", threshold=80)

        g.call("observe", eventId="obs-1", tick=0, text="Shortage alert at origin.", witnesses=["patron"],
               site="origin", subject="ration")
        g.call("recordAffect", eventId="af-1", tick=0, actorId="patron", kind="hardship",
               evidenceId="obs-1", site="origin", intensity=2)

        sid = g.call("executionStatus")["sessionId"]
        g.call("setExecutor", sessionId=sid, actorId="patron", executor="host", revision=1, batch=0, turns=0)
        g.call("setExecutor", sessionId=sid, actorId="w1", executor="host", revision=1, batch=0, turns=0)

        g.call("defineSettlement", eventId="ds-1", tick=0, siteId="origin")
        g.call("defineSettlement", eventId="ds-2", tick=0, siteId="dest")
        g.call("defineRoute", eventId="dr-1", tick=0, routeId="r-1", fromSiteId="origin", toSiteId="dest",
               latencyTicks=1, travelTicks=3)

        # Sponsored caravan with omitted cargo ownerId defaults to SponsorId ("patron"), while patron stays free!
        assert g.call("dispatchCaravan", eventId="dc-1", tick=0, caravanId="car-sp", routeId="r-1",
                      fromSiteId="origin", toSiteId="dest", leaderId="lead",
                      cargo=[{"lotId": "lot-p", "good": "ore", "units": 5}],
                      coinEscrow=10, coinAccount="patron", sponsorId="patron") == {"applied": True}

        net_view = g.call("networkStatus", actorId="patron")
        assert len(net_view["caravans"]) == 1 and net_view["caravans"][0]["sponsorId"] == "patron", net_view

        adv = g.call("advanceAutonomy", until=0, budget=16, batch=1, sessionId=sid)
        by_actor = {e["actorId"]: e["step"] for e in adv["events"]}
        p_step = by_actor["patron"]
        w1_step = by_actor["w1"]
        assert p_step["attribution"]["primaryKind"] == "need", p_step
        assert any(c["kind"] == "affect" and c["referenceId"] == "obs-1" for c in p_step["attribution"]["causes"])

        # Cancel patron step pre-due via CLI cancelStep -> releases stock and replans cleanly
        denied(g, "cancelStep", actorId="patron", token=p_step["token"], tick=0, evidenceId="bad-fence", reason="test")
        c_ev = g.call("cancelStep", sessionId=sid, revision=1, actorId="patron", token=p_step["token"],
                      tick=0, evidenceId="c-cli-1", reason="urgentShift",
                      disposition="structural", reasonCode="padUnavailable")
        assert c_ev["kind"] == "stepCancelled" and c_ev["step"]["token"] == p_step["token"]
        assert g.call("behaviorStatus", actorId="patron", targetId="bin-a")["lastDecision"]["state"] == "cancelled"

        # Advance tick 0 again -> patron pivots immediately off structural slowAct@bin-a
        adv2 = g.call("advanceAutonomy", until=0, budget=16, batch=2, sessionId=sid)
        p_step2 = next(e["step"] for e in adv2["events"] if e["actorId"] == "patron")
        assert not (p_step2["actionId"] == "slowAct" and p_step2["targetId"] == "bin-a")

        # Advance to DueTick = 8 -> reject w1 with transient Disposition via respondExecution -> suppresses slowAct@bin-a
        g.call("advanceAutonomy", until=8, budget=16, batch=3, sessionId=sid)
        w1_ev = g.call("respondExecution", sessionId=sid, actorId="w1", revision=1, token=w1_step["token"],
                       success=False, disposition="transient", retryAfterTicks=3, reasonCode="busy")
        assert w1_ev["kind"] == "declined"
        assert g.call("autonomyStatus", actorId="w1")["actor"]["suppressions"][0]["reasonCode"] == "busy"

        # Complete sponsored caravan arrival at tick 8 while patron works concurrently
        assert g.call("arriveCaravan", eventId="ac-1", tick=8, caravanId="car-sp") == {"applied": True}
        assert any(lot["owner"] == "patron" and lot["site"] == "dest" and lot["units"] == 5
                   for lot in g.call("tradeStatus")["lots"])
        g.call("save")

    # Reload persisted state
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        patron_mind = g.call("autonomyStatus", actorId="patron")["actor"]
        assert len(patron_mind["suppressions"]) >= 1
        assert g.call("networkStatus", actorId="patron", includeCompleted=True)["caravans"][0]["sponsorId"] == "patron"

    # Reject tampered checkpoint with invalid attribution primaryKind
    header, body = slot.read_bytes().split(b"\n", 1)
    state = json.loads(body[32:])
    for mind in state["behavior"]["autonomy"]["minds"]:
        if mind["profile"]["actorId"] == "patron" and mind.get("step"):
            mind["step"]["attribution"]["primaryKind"] = "invalidKind"
    tampered = root / "tampered.sim"
    payload = json.dumps(state).encode("utf-8")
    tampered.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with GameConnection(cfg, tampered, dotnet=dotnet, expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Tampered attribution checkpoint should have failed restore")
    except ValueError:
        pass

    # Reject tampered empty stepCancellations array (alone or paired with evidence history)
    empty_state = json.loads(body[32:])
    empty_state["behavior"]["autonomy"]["stepCancellations"] = []
    empty_payload = json.dumps(empty_state).encode("utf-8")
    empty_tampered = root / "tampered-empty-cancellations.sim"
    empty_tampered.write_bytes(header + b"\n" + hashlib.sha256(empty_payload).digest() + empty_payload)
    try:
        with GameConnection(cfg, empty_tampered, dotnet=dotnet, expected_sha256=hashlib.sha256(empty_payload).hexdigest()):
            raise AssertionError("Tampered empty stepCancellations checkpoint should have failed restore")
    except ValueError:
        pass


def test_br2_opt_in_roundtrip(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "br2-optin",
        ["identity", "memory", "affect", "economy", "commerce", "behavior", "network"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
        encoding="br2",
        compaction={
            "retainObservations": 1,
            "retainTransfers": 1,
            "retainUses": 1,
            "retainHabitatChanges": 1,
            "retainNeedDeltas": 1,
            "retainSettledOrders": 1,
            "retainSettledHazards": 1,
        },
        extra={
            "requiresCapabilities": {
                "stepAttribution": 1,
                "rejectionDisposition": 1,
                "stepCancellation": 1,
                "caravanSponsorship": 1,
            }
        },
    )
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for actor_id, caps in (("patron", ["witness"]), ("worker", []), ("lead", [])):
            g.call("bindActor", actorId=actor_id, hostKey=actor_id, kind="worker", capabilities=caps)
        g.call("registerActor", actorId="patron")
        g.call("openAccount", account="patron", currency="coin", amount=100)
        g.call("trade", eventId="lot-br2", kind="stock", actorId="patron", tick=0, site="origin", good="ore", units=4)

        g.call("defineNeed", needId="energy", capacity=100, decay=0, weight=3)
        g.call("defineResource", resourceId="ration", capacity=20)
        g.call("defineAction", actionId="actA", version=1, resourceId="ration", units=2, duration=6,
               effects=[{"needId": "energy", "delta": 40}])
        g.call("defineAction", actionId="actB", version=1, resourceId="ration", units=1, duration=6,
               effects=[{"needId": "energy", "delta": 35}], cost=1)
        g.call("supplyTarget", targetId="bin-a", resourceId="ration", units=6, revision=1)
        g.call("supplyTarget", targetId="bin-b", resourceId="ration", units=6, revision=1)
        g.call("setupAutonomy", execution="host", attributeCauses=True, sites=[
            {"siteId": "origin", "neighbors": ["dest"], "targets": ["bin-a"]},
            {"siteId": "dest", "neighbors": ["origin"], "targets": ["bin-b"]},
        ])
        for actor_id in ("patron", "worker"):
            g.call("addNeed", actorId=actor_id, needId="energy", level=40)
            g.call("enrollActor", actorId=actor_id, home="origin", threshold=80)

        g.call("observe", eventId="obs-br2", tick=0, text="Shortage warning at origin.", witnesses=["patron"],
               site="origin", subject="ration")
        g.call("recordAffect", eventId="af-br2", tick=0, actorId="patron", kind="hardship",
               evidenceId="obs-br2", site="origin", intensity=2)

        g.call("defineSettlement", eventId="ds-1", tick=0, siteId="origin")
        g.call("defineSettlement", eventId="ds-2", tick=0, siteId="dest")
        g.call("defineRoute", eventId="dr-1", tick=0, routeId="r-1", fromSiteId="origin", toSiteId="dest",
               latencyTicks=1, travelTicks=4)
        assert g.call("dispatchCaravan", eventId="dc-br2", tick=0, caravanId="car-br2", routeId="r-1",
                      fromSiteId="origin", toSiteId="dest", leaderId="lead",
                      cargo=[{"lotId": "lot-br2", "good": "ore", "units": 4}],
                      coinEscrow=10, coinAccount="patron", sponsorId="patron") == {"applied": True}

        adv1 = g.call("advanceAutonomy", until=0, budget=8, batch=1)
        by_actor = {e["actorId"]: e["step"] for e in adv1["events"]}
        p_step1 = by_actor["patron"]
        w_step1 = by_actor["worker"]
        assert p_step1["attribution"]["primaryKind"] == "need", p_step1

        # Cancel patron step twice cleanly -> populates both stepCancellations AND historical stepCancellationEvidenceIds!
        g.call("cancelStep", actorId="patron", token=p_step1["token"], tick=0,
               evidenceId="c-br2-1", reason="retarget", disposition="structural", reasonCode="padUnavailable")
        p_step2 = g.call("advanceAutonomy", until=0, budget=8, batch=2)["events"][0]["step"]
        g.call("cancelStep", actorId="patron", token=p_step2["token"], tick=0,
               evidenceId="c-br2-2", reason="standDown", disposition="transient", retryAfterTicks=3, reasonCode="busy")
        # Attempt reusing overwritten evidenceId before save must be rejected
        denied(g, "cancelStep", actorId="worker", token=w_step1["token"], tick=0,
               evidenceId="c-br2-1", reason="dupEvidence")
        g.call("save")

    # Reopen br2 checkpoint and verify all Sprint B state & historical evidence IDs survived
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        patron_mind = g.call("autonomyStatus", actorId="patron")["actor"]
        assert len(patron_mind["suppressions"]) == 2
        assert any(s["disposition"] == "structural" and s.get("until") is None for s in patron_mind["suppressions"])
        assert any(s["disposition"] == "transient" and s["until"] == 3 for s in patron_mind["suppressions"])
        assert patron_mind["lastResult"]["kind"] == "stepCancelled"
        assert patron_mind["lastResult"]["step"]["attribution"]["primaryKind"] == "need"
        assert g.call("networkStatus", actorId="patron")["caravans"][0]["sponsorId"] == "patron"

        # Reuse of overwritten cancellation evidenceId across br2 reload must still fail!
        w_cur = g.call("autonomyStatus", actorId="worker")["actor"]["step"]
        denied(g, "cancelStep", actorId="worker", token=w_cur["token"], tick=0,
               evidenceId="c-br2-1", reason="dupAcrossReload")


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
        test_catalog_and_opt_out_parity(root, args.dotnet, GameConnection)
        test_step_control_and_sponsorship_cli(root, args.dotnet, GameConnection)
        test_br2_opt_in_roundtrip(root, args.dotnet, GameConnection)
    print("PASS step control & sponsorship (attribution, rejection disposition, cancelStep, caravan sponsorship, parity).")


if __name__ == "__main__":
    main()
