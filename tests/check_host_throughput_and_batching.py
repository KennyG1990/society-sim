"""CLI and starter ZIP checks for host throughput, batching, safe responses & placement deltas (#270/#286)."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def denied(game, op: str, /, **fields) -> str:
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with {fields}")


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


def _advance_to(g, until: int, batch_box: list[int], session_id: str | None = None) -> list[dict]:
    events: list[dict] = []
    for _ in range(16):
        batch_box[0] += 1
        kw: dict = {"until": until, "budget": 32, "batch": batch_box[0]}
        if session_id is not None:
            kw["sessionId"] = session_id
        res = g.call("advanceAutonomy", **kw)
        events.extend(res["events"])
        if res["tick"] >= until and res["caughtUp"]:
            return events
    raise RuntimeError(f"Failed to advance to tick {until}")


def test_catalog_and_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(
        subprocess.check_output([dotnet, str(root / "SocietySim.Cli.dll"), "modules"], text=True, encoding="utf-8")
    )
    caps = mods["capabilities"]
    assert caps["hostFrameBatch"] == {"version": 1}, caps
    assert caps["batchStatus"] == {"module": "behavior", "version": 1}, caps
    assert caps["safeResponse"] == {"module": "behavior", "version": 1}, caps
    assert "applyHostFrame" in mods["sessionOperations"]

    beh = next(m for m in mods["modules"] if m["id"] == "behavior")
    assert beh["batchStatusVersion"] == 1
    assert beh["safeResponseVersion"] == 1
    assert {"behaviorStatuses", "autonomyStatuses", "tryRespondAutonomy", "tryRespondExecution"} <= set(beh["operations"])
    assert (root / "host-throughput-and-batching.md").is_file()

    # Exact save parity between standalone CLI calls and applyHostFrame (plain and br2)
    for enc in (None, "br2"):
        tag = enc or "plain"
        comp = {"retainNeedDeltas": 8} if enc == "br2" else None
        extra = {"requiresCapabilities": {"hostFrameBatch": 1, "batchStatus": 1, "safeResponse": 1}}
        c_seq, s_seq = _cfg(root, f"par-seq-{tag}", ["identity", "memory", "behavior"],
                            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
                            world="par-w", encoding=enc, compaction=comp, extra=extra)
        c_bat, s_bat = _cfg(root, f"par-bat-{tag}", ["identity", "memory", "behavior"],
                            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
                            world="par-w", encoding=enc, compaction=comp, extra=extra)

        def setup_world(g):
            g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="worker", tags=["ops"])
            g.call("defineNeed", needId="focus", capacity=100, decay=1, weight=2)
            g.call("defineResource", resourceId="tool", capacity=20)
            g.call("defineAction", actionId="craft", version=1, resourceId="tool", units=1, duration=2,
                   effects=[dict(needId="focus", delta=30)], requiredTag="ops")
            g.call("supplyTarget", targetId="t1", resourceId="tool", units=10, revision=1)
            g.call("setupAutonomy", sites=[dict(siteId="hub", neighbors=[], targets=["t1"])], execution="host")
            g.call("addNeed", actorId="a1", needId="focus", level=60)
            g.call("enrollActor", actorId="a1", home="hub")

        with GameConnection(c_seq, s_seq) as g:
            setup_world(g)
            g.call("beginDeltaFeed", includePrivate=True)
            g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="worker", tags=["ops"], capabilities=["witness"], expectedRevision=1)
            g.call("reconcileTarget", world="par-w", targetId="t1", units=8, revision=1, tick=0, source="host", reason="sync")
            g.call("reconcileNeedLevel", world="par-w", actorId="a1", needId="focus", level=45, revision=1, tick=0, source="host", reason="sync")
            g.call("reportNeedDelta", world="par-w", eventId="nd-1", actorId="a1", needId="focus", delta=-5, tick=0, source="host", reason="hit")
            g.call("observe", eventId="ob-1", tick=0, text="Depot ready.", witnesses=["a1"], site="hub", kind="note")
            seq_deltas = g.call("pollDeltas", sinceCursor=0)["entries"]
            g.call("save")

        with GameConnection(c_bat, s_bat) as g:
            setup_world(g)
            g.call("beginDeltaFeed", includePrivate=True)
            res = g.call(
                "applyHostFrame",
                tick=0,
                bindActors=[dict(actorId="a1", hostKey="hk-a1", kind="worker", tags=["ops"], capabilities=["witness"], expectedRevision=1)],
                reconcileTargets=[dict(world="par-w", targetId="t1", units=8, revision=1, tick=0, source="host", reason="sync")],
                reconcileNeeds=[dict(world="par-w", actorId="a1", needId="focus", level=45, revision=1, tick=0, source="host", reason="sync")],
                needDeltas=[dict(world="par-w", eventId="nd-1", actorId="a1", needId="focus", delta=-5, tick=0, source="host", reason="hit")],
                observations=[dict(eventId="ob-1", tick=0, text="Depot ready.", witnesses=["a1"], site="hub", kind="note")],
            )
            assert res == dict(tick=0, actorsBound=1, targetsReconciled=1, needsReconciled=1,
                               needDeltasApplied=1, observationsRecorded=1, totalApplied=5), res
            bat_deltas = g.call("pollDeltas", sinceCursor=0)["entries"]
            # Query operations must be read-only on checkpoint
            assert len(g.call("autonomyStatuses")["actors"]) == 1
            assert len(g.call("behaviorStatuses")["actorSnapshots"]) == 1
            g.call("save")

        assert seq_deltas == bat_deltas, (seq_deltas, bat_deltas)
        assert hashlib.sha256(s_seq.read_bytes()).hexdigest() == hashlib.sha256(s_bat.read_bytes()).hexdigest()


def test_batching_safe_response_and_deltas(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "cli-sc", ["identity", "memory", "behavior"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        world="cli-sc", encoding="br2",
        extra={"requiresCapabilities": {"hostFrameBatch": 1, "batchStatus": 1, "safeResponse": 1}},
    )
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="worker", capabilities=["witness"])
        g.call("bindActor", actorId="a2", hostKey="hk-a2", kind="worker")
        g.call("defineNeed", needId="focus", capacity=100, decay=0, weight=3)
        g.call("defineNeed", needId="energy", capacity=100, decay=0, weight=1)
        g.call("defineResource", resourceId="tool", capacity=20)
        g.call("defineAction", actionId="craft", version=1, resourceId="tool", units=1, duration=2,
               effects=[dict(needId="focus", delta=35), dict(needId="energy", delta=-20)])
        g.call("supplyTarget", targetId="t1", resourceId="tool", units=10, revision=1)
        g.call("setupAutonomy", sites=[
            dict(siteId="hub", neighbors=["outpost", "relay"], targets=[]),
            dict(siteId="relay", neighbors=["hub", "outpost"], targets=[]),
            dict(siteId="outpost", neighbors=["hub", "relay"], targets=["t1"]),
        ], execution="host")
        g.call("addNeed", actorId="a1", needId="focus", level=40)
        g.call("addNeed", actorId="a1", needId="energy", level=30)
        g.call("addNeed", actorId="a2", needId="focus", level=90)
        g.call("addNeed", actorId="a2", needId="energy", level=50)
        g.call("enrollActor", actorId="a1", home="hub", threshold=80)
        g.call("enrollActor", actorId="a2", home="outpost", threshold=80)

        # Atomic applyHostFrame rejection via forkCall and main session
        fk = g.call("forkSession", maxOperations=1)["forkId"]
        ro = g.call("forkSession", readOnly=True)["forkId"]
        denied(g, "forkCall", forkId=ro, op="applyHostFrame", data=dict(tick=0))
        fk_res = g.call("forkCall", forkId=fk, op="applyHostFrame", data=dict(
            tick=0,
            needDeltas=[dict(world="cli-sc", eventId="nd-fk", actorId="a2", needId="energy", delta=-5, tick=0, source="host", reason="fk")],
        ))
        assert fk_res["totalApplied"] == 1
        denied(g, "forkCall", forkId=fk, op="applyHostFrame", data=dict(tick=0))

        g.call("beginDeltaFeed", capacity=64)
        batch_box = [0]
        evs0 = _advance_to(g, 0, batch_box)
        step_a1 = next(e["step"] for e in evs0 if e["actorId"] == "a1" and "step" in e)
        assert step_a1.get("actionId") is None and step_a1["destination"] == "outpost"

        # Stop a1 at intermediate relay and verify actorMoved(journeyStopped)
        assert g.call("stopJourney", world="cli-sc", eventId="st-1", actorId="a1", revision=0,
                      token=step_a1["token"], origin="hub", destination="outpost",
                      siteId="relay", tick=0, mapRevision=0, reason="divert")["applied"]
        deltas0 = g.call("pollDeltas", sinceCursor=0)["entries"]
        assert any(d["category"] == "behavior" and d["kind"] == "actorMoved" and
                   d.get("actorId") == "a1" and d.get("subjectId") == "hub" and
                   d.get("siteId") == "relay" and d.get("referenceId") == "journeyStopped" for d in deltas0), deltas0

        # Let a1 walk relay -> outpost and complete arrival
        evs_walk2 = _advance_to(g, 0, batch_box)
        walk2 = next(e["step"] for e in evs_walk2 if e["actorId"] == "a1" and "step" in e)
        assert walk2.get("actionId") is None and walk2["destination"] == "outpost"
        _advance_to(g, 1, batch_box)
        assert g.call("tryRespondAutonomy", actorId="a1", token=walk2["token"], success=True)["accepted"]

        # Let a1 start craft at outpost (due=3), drop energy to 5, verify tryRespondAutonomy returns insufficientNeedLevel, then clamps!
        evs_craft = _advance_to(g, 1, batch_box)
        craft_step = next(e["step"] for e in evs_craft if e["actorId"] == "a1" and "step" in e)
        assert craft_step.get("actionId") == "craft" and craft_step["dueTick"] == 3
        _advance_to(g, 3, batch_box)

        g.call("reconcileNeedLevel", world="cli-sc", actorId="a1", needId="energy", level=5, revision=1, tick=3, source="host", reason="drain")
        bad_un = g.call("tryRespondAutonomy", actorId="unknown", token=craft_step["token"], success=True)
        assert not bad_un["accepted"] and bad_un["errorCode"] == "unknownActor", bad_un
        bad_in = g.call("tryRespondAutonomy", actorId="a1", token=craft_step["token"], success=True)
        assert not bad_in["accepted"] and bad_in["errorCode"] == "insufficientNeedLevel", bad_in

        ok = g.call("tryRespondAutonomy", actorId="a1", token=craft_step["token"], success=True, clampNeedUnderflow=True)
        assert ok["accepted"] and not ok["replayed"] and ok["event"]["kind"] == "completed", ok
        rep = g.call("tryRespondAutonomy", actorId="a1", token=craft_step["token"], success=True, clampNeedUnderflow=True)
        assert rep["accepted"] and rep["replayed"], rep

        au = g.call("autonomyStatuses", actorIds=["a2", "a1"], includeNeedLevels=True, includeSightings=False)
        assert [a["actorId"] for a in au["actors"]] == ["a2", "a1"]
        a1_energy = next(l["level"] for l in au["actors"][1]["needLevels"] if l["needId"] == "energy")
        assert a1_energy == 0, au
        bh = g.call("behaviorStatuses", targetIds=["t1"], includeDecisions=True)
        assert len(bh["targetSnapshots"]) == 1 and bh["actorSnapshots"][0]["lastDecision"]["outcome"]["clampNeedUnderflow"] is True

        g.call("save")

    # Reload persisted ClampNeedUnderflow cleanly
    with GameConnection(cfg, slot) as g:
        assert g.call("autonomyStatus", actorId="a1")["actor"]["lastReceipt"]["clampNeedUnderflow"] is True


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
        test_catalog_and_parity(root, args.dotnet, GameConnection)
        test_batching_safe_response_and_deltas(root, args.dotnet, GameConnection)
    print("PASS host throughput & batching (applyHostFrame, scalar/batch queries, clampNeedUnderflow, safe responses, actorMoved).")


if __name__ == "__main__":
    main()
