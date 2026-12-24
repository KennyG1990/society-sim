"""CLI and starter ZIP checks for persistent-world resilience (#284, #285, #287, #288)."""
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
    for _ in range(32):
        batch_box[0] += 1
        kw: dict = {"until": until, "budget": 64, "batch": batch_box[0]}
        if session_id is not None:
            kw["sessionId"] = session_id
        res = g.call("advanceAutonomy", **kw)
        events.extend(res["events"])
        if res["tick"] >= until and res["caughtUp"]:
            return events
    raise RuntimeError(f"Failed to advance to tick {until}")


def test_catalog_and_opt_out(root: Path, dotnet: str) -> None:
    mods = json.loads(
        subprocess.check_output([dotnet, str(root / "SocietySim.Cli.dll"), "modules"], text=True, encoding="utf-8")
    )
    caps = mods["capabilities"]
    assert caps["sustainedEventCompaction"] == {"module": "behavior", "version": 1}, caps
    assert caps["executionPreemption"] == {"module": "behavior", "version": 1}, caps
    assert caps["targetReplenishment"] == {"module": "behavior", "version": 1}, caps
    assert caps["runtimeLongevity"] == {"module": "behavior", "version": 1}, caps

    beh = next(m for m in mods["modules"] if m["id"] == "behavior")
    assert {"preemptExecution", "setTargetReplenishment"} <= set(beh["operations"]), beh["operations"]
    assert (root / "persistent-world-resilience.md").is_file()


def test_exploration_and_replenishment_parity(root: Path, GameConnection) -> None:
    # 1. #284 CLI verification: urgent uncovered need explores unknown exit rather than repeating local rest
    cfg, slot = _cfg(
        root, "cli-exp", ["identity", "behavior"],
        ["actorIds", "opportunities", "actionOutcomes"],
        world="cli-exp", encoding="br2",
        extra={"requiresCapabilities": {"targetReplenishment": 1, "stepAttribution": 1}},
    )
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="forager")
        g.call("defineNeed", needId="rest", capacity=100, decay=1, weight=1)
        g.call("defineNeed", needId="hydration", capacity=100, decay=1, weight=2)
        g.call("defineResource", resourceId="r-nap", capacity=50)
        g.call("defineResource", resourceId="r-water", capacity=50)
        g.call("defineAction", actionId="nap", version=1, resourceId="r-nap", units=1, duration=1,
               effects=[dict(needId="rest", delta=30)])
        g.call("defineAction", actionId="drink", version=1, resourceId="r-water", units=1, duration=1,
               effects=[dict(needId="hydration", delta=50)])
        g.call("supplyTarget", targetId="t-nap", resourceId="r-nap", units=10, revision=1,
               regenUnits=5, regenIntervalTicks=5, regenCap=50)
        g.call("supplyTarget", targetId="t-water", resourceId="r-water", units=10, revision=1,
               regenUnits=5, regenIntervalTicks=5, regenCap=50)
        g.call("setupAutonomy", sites=[
            dict(siteId="den", neighbors=["spring"], targets=["t-nap"]),
            dict(siteId="spring", neighbors=["den"], targets=["t-water"]),
        ], retention=10, execution="sim", attributeCauses=True)
        g.call("addNeed", actorId="a1", needId="rest", level=90)
        g.call("addNeed", actorId="a1", needId="hydration", level=15)
        g.call("enrollActor", actorId="a1", home="den", threshold=95)

        batch_box = [0]
        evs = _advance_to(g, 0, batch_box)
        exp = next(e["step"] for e in evs if e["actorId"] == "a1" and "step" in e)
        assert exp.get("purpose") == "explore" and exp["destination"] == "spring", exp
        assert exp["attribution"]["primaryKind"] == "explore"
        assert any(c["kind"] == "need" and c["referenceId"] == "hydration" for c in exp["attribution"]["causes"])

    # 2. #288 CLI sparse vs frequent semantic parity + setTargetReplenishment update/disable
    configs: dict[str, tuple[Path, Path]] = {}
    snapshots: dict[str, dict] = {}
    for mode in ("sparse", "freq"):
        mc, ms = _cfg(
            root, f"cli-rep-{mode}", ["identity", "behavior"],
            ["actorIds", "opportunities", "actionOutcomes"],
            world="cli-rep", encoding="br2",
            extra={"requiresCapabilities": {"targetReplenishment": 1}},
        )
        configs[mode] = (mc, ms)
        with GameConnection(mc, ms) as g:
            g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="worker")
            g.call("defineNeed", needId="energy", capacity=100, decay=1, weight=2)
            g.call("defineResource", resourceId="cell", capacity=20)
            g.call("defineAction", actionId="recharge", version=1, resourceId="cell", units=2, duration=1,
                   effects=[dict(needId="energy", delta=40)])
            g.call("supplyTarget", targetId="pad", resourceId="cell", units=3, revision=1,
                   regenUnits=2, regenIntervalTicks=4, regenCap=10)
            g.call("setupAutonomy", sites=[dict(siteId="hub", neighbors=[], targets=["pad"])], execution="sim")
            g.call("addNeed", actorId="a1", needId="energy", level=40)
            g.call("enrollActor", actorId="a1", home="hub", threshold=80)
            batch_box = [0]
            if mode == "sparse":
                _advance_to(g, 16, batch_box)
            else:
                for t in range(1, 17):
                    _advance_to(g, t, batch_box)
            snap16_b = g.call("behaviorStatus", actorId="a1", targetId="pad")
            snap16_a = g.call("autonomyStatus", actorId="a1")
            assert g.call("setTargetReplenishment", world="cli-rep", targetId="pad", revision=1, tick=16,
                          source="ctrl", reason="pauseRegen")["applied"]
            if mode == "sparse":
                _advance_to(g, 24, batch_box)
            else:
                for t in range(17, 25):
                    _advance_to(g, t, batch_box)
            snap24_b = g.call("behaviorStatus", actorId="a1", targetId="pad")
            snap24_a = g.call("autonomyStatus", actorId="a1")
            stock = snap24_b["stock"]
            assert stock["replenishmentRevision"] == 1 and "replenishment" not in stock, stock
            g.call("save")
        snapshots[mode] = {
            "b16": snap16_b,
            "a16": snap16_a["actor"],
            "b24": snap24_b,
            "a24": snap24_a["actor"],
        }
    assert snapshots["sparse"] == snapshots["freq"], snapshots
    post_reload: dict[str, tuple[dict, dict]] = {}
    for mode in ("sparse", "freq"):
        mc, ms = configs[mode]
        with GameConnection(mc, ms) as g:
            batch_box = [g.call("autonomyStatus")["batch"]]
            _advance_to(g, 32, batch_box)
            post_reload[mode] = (
                g.call("behaviorStatus", actorId="a1", targetId="pad"),
                g.call("autonomyStatus", actorId="a1")["actor"],
            )
    assert post_reload["sparse"] == post_reload["freq"], post_reload


def test_preemption_and_sustained_compaction_cli(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "cli-pre-comp", ["identity", "behavior"],
        ["actorIds", "opportunities", "actionOutcomes"],
        world="cli-pc", encoding="br2",
        compaction={"retainSustainedEvents": 4},
        extra={"requiresCapabilities": {"sustainedEventCompaction": 1, "executionPreemption": 1, "sustainedActivity": 1}},
    )
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="a1", hostKey="hk-a1", kind="worker")
        g.call("defineNeed", needId="focus", capacity=100, decay=0, weight=2)
        g.call("defineResource", resourceId="slot", capacity=10)
        g.call("supplyTarget", targetId="bin-s", resourceId="slot", units=5, revision=1)
        g.call("defineAction", actionId="train", version=1, resourceId="slot", units=1, duration=2,
               effects=[dict(needId="focus", delta=20)])
        g.call("setupAutonomy", sites=[dict(siteId="hub", neighbors=[], targets=["bin-s"])], execution="mixed")
        g.call("defineSustainedActivity", activityId="drill", version=1, siteId="hub", intervalTicks=1,
               minDuration=1, maxDuration=20, effectsPerInterval=[dict(needId="focus", delta=10)],
               windowStart=0, windowEnd=9, stopThreshold=99, importance=80, safeToInterruptBeforeMin=True)
        g.call("addNeed", actorId="a1", needId="focus", level=30)
        g.call("enrollActor", actorId="a1", home="hub", threshold=80)

        sid = g.call("executionStatus")["sessionId"]
        batch_box = [0]
        first_ent_occ = ""
        last_rel_occ = ""

        # 6 settled sustained cycles then one active occupied cycle preempted atomically
        for i in range(6):
            _advance_to(g, i, batch_box, sid)
            occ_id = g.call("sustainedActivityStatus", actorId="a1")["active"][0]["occurrenceId"]
            if i == 0:
                first_ent_occ = occ_id
            g.call("reportSustainedActivity", world="cli-pc", eventId=f"ent-{i}", actorId="a1",
                   occurrenceId=occ_id, activityId="drill", phase="entered", tick=i, sessionId=sid)
            _advance_to(g, i + 1, batch_box, sid)
            g.call("reportSustainedActivity", world="cli-pc", eventId=f"rel-{i}", actorId="a1",
                   occurrenceId=occ_id, activityId="drill", phase="released", tick=i + 1, elapsed=1, reason="cycle",
                   sessionId=sid)
            if i == 5:
                last_rel_occ = occ_id
            g.call("reconcileNeedLevel", world="cli-pc", actorId="a1", needId="focus", level=30,
                   revision=i + 1, tick=i + 1, source="host", reason="reset")

        _advance_to(g, 6, batch_box, sid)
        occ_live = g.call("sustainedActivityStatus", actorId="a1")["active"][0]["occurrenceId"]
        g.call("reportSustainedActivity", world="cli-pc", eventId="ent-live", actorId="a1",
               occurrenceId=occ_live, activityId="drill", phase="entered", tick=6, sessionId=sid)
        _advance_to(g, 8, batch_box, sid)

        # Fork isolation on preemptExecution
        ro = g.call("forkSession", readOnly=True)["forkId"]
        denied(g, "forkCall", forkId=ro, op="preemptExecution", data=dict(
            sessionId=sid, eventId="pe-fk", actorId="a1", executor="host", revision=1, tick=8,
            reason="fork", releaseSustained=True, sustainedElapsed=2,
        ))

        pr = g.call("preemptExecution", sessionId=sid, eventId="pe-1", actorId="a1", executor="host",
                    revision=1, tick=8, reason="alert", releaseSustained=True, sustainedElapsed=2, reasonCode="alert")
        assert pr["applied"] and pr["executor"] == "host" and pr["sustainedRelease"]["creditedIntervals"] == 2, pr

        # Host runs "train" due at 10 -> settle due step back to sim atomically!
        evs = _advance_to(g, 8, batch_box, sid)
        train_step = next(e["step"] for e in evs if e["actorId"] == "a1" and "step" in e)
        assert train_step["actionId"] == "train", train_step
        _advance_to(g, 10, batch_box, sid)

        bk = g.call("preemptExecution", sessionId=sid, eventId="pe-2", actorId="a1", executor="sim",
                    revision=2, tick=10, reason="returnToSim", settleDueStep=True, disposition="transient")
        assert bk["applied"] and bk["settledStep"]["kind"] == "declined", bk
        assert g.call("behaviorStatus", targetId="bin-s")["stock"]["reserved"] == 0
        g.call("save")

    # Verify compacted save & preemptExecution/sustained replay after reload
    raw = slot.read_bytes()
    assert raw.startswith(b"SocietySim.Host/E\n")
    with GameConnection(cfg, slot) as g:
        sid2 = g.call("executionStatus")["sessionId"]
        rep = g.call("preemptExecution", sessionId=sid2, eventId="pe-2", actorId="a1", executor="sim",
                     revision=2, tick=10, reason="returnToSim", settleDueStep=True, disposition="transient")
        assert not rep["applied"] and rep["settledStep"]["kind"] == "declined", rep
        rep_rel = g.call("reportSustainedActivity", world="cli-pc", eventId="rel-5", actorId="a1",
                         occurrenceId=last_rel_occ, activityId="drill", phase="released", tick=6, elapsed=1,
                         reason="cycle", sessionId=sid2)
        assert not rep_rel["applied"], rep_rel
        denied(g, "reportSustainedActivity", world="cli-pc", eventId="ent-0", actorId="a1",
               occurrenceId=first_ent_occ, activityId="drill", phase="entered", tick=0, sessionId=sid2)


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
        test_catalog_and_opt_out(root, args.dotnet)
        test_exploration_and_replenishment_parity(root, GameConnection)
        test_preemption_and_sustained_compaction_cli(root, GameConnection)
    print("PASS persistent-world resilience (#284 exploration, #285 sustainedEventCompaction, #287 preemptExecution, #288 targetReplenishment).")


if __name__ == "__main__":
    main()
