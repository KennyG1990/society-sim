"""Runtime longevity, need reconciliation, open-ended hazards, eviction, and lockless checkpoint export (#269/#272/#273)."""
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
    world: str | None = None,
    encoding: str | None = None,
    compaction: dict | None = None,
    extra: dict | None = None,
) -> tuple[Path, Path]:
    manifest: dict = {
        "version": 1,
        "world": world or name,
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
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


def test_capabilities_and_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(
        subprocess.check_output([dotnet, str(root / "SocietySim.Cli.dll"), "modules"], text=True, encoding="utf-8")
    )
    caps = mods["capabilities"]
    assert caps["needReconciliation"] == {"module": "behavior", "version": 1}, caps
    assert caps["runtimeLongevity"] == {"module": "behavior", "version": 1}, caps
    assert caps["locklessCheckpointExport"] == {"version": 1}, caps
    assert "exportCheckpoint" in mods["sessionOperations"], mods["sessionOperations"]

    beh = next(m for m in mods["modules"] if m["id"] == "behavior")
    assert beh["needReconciliationVersion"] == 1 and beh["runtimeLongevityVersion"] == 1
    assert "reconcileNeedLevel" in beh["operations"]

    ok_cfg, _ = _cfg(
        root,
        "cap-longevity",
        extra={"requiresCapabilities": {"needReconciliation": 1, "runtimeLongevity": 1, "locklessCheckpointExport": 1}},
    )
    chk = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(ok_cfg)],
        capture_output=True, text=True, check=True,
    )
    assert json.loads(chk.stdout)["ready"] is True

    for bad_orders in (-1, 4097):
        bad_cfg, _ = _cfg(root, f"bad-ord-{bad_orders}", encoding="br2", compaction={"retainSettledOrders": bad_orders})
        res = subprocess.run([dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(bad_cfg)], capture_output=True, text=True)
        assert res.returncode != 0 and "0..4096" in res.stdout, res
    for bad_hz in (-1, 257):
        bad_cfg, _ = _cfg(root, f"bad-hz-{bad_hz}", encoding="br2", compaction={"retainSettledHazards": bad_hz})
        res = subprocess.run([dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(bad_cfg)], capture_output=True, text=True)
        assert res.returncode != 0 and "0..256" in res.stdout, res

    # Byte-identical opt-out parity when unused
    plain_a, slot_a = _cfg(root, "rl-par-a", world="rl-par")
    plain_b, slot_b = _cfg(root, "rl-par-b", world="rl-par")
    for cfg, slot in ((plain_a, slot_a), (plain_b, slot_b)):
        with GameConnection(cfg, slot, dotnet=dotnet) as g:
            g.call("bindActor", actorId="w1", hostKey="w1", kind="worker")
            g.call("defineNeed", needId="energy", capacity=100, decay=1)
            g.call("addNeed", actorId="w1", needId="energy", level=60)
            g.call("save")
    raw = slot_a.read_bytes()
    assert raw == slot_b.read_bytes()
    assert b"lastReconciliation" not in raw and b"reconciliationRevision" not in raw


def test_reconcile_need_and_runtime_folding(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "rl-br2",
        world="rl-br2-w",
        encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8, "retainNeedDeltas": 6},
    )
    exp_path = root / "quicksave-br2.sim"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="w1", hostKey="w1", kind="worker")
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineNeed", needId="warmth", capacity=100, decay=0)
        g.call("addNeed", actorId="w1", needId="energy", level=90)
        g.call("addNeed", actorId="w1", needId="warmth", level=50)
        g.call("setupAutonomy", sites=[{"siteId": "s0", "neighbors": [], "targets": []}], execution="host")
        g.call("enrollActor", actorId="w1", home="s0", threshold=75)

        # Monotonic gauge reconciliations without filling NeedDelta quota
        for rev in range(1, 30):
            lvl = 78 + (rev % 20)
            assert g.call("reconcileNeedLevel", world="rl-br2-w", actorId="w1", needId="energy",
                          level=lvl, revision=rev, tick=0, source="gauge", reason="sync") == {"applied": True}
        assert g.call("reconcileNeedLevel", world="rl-br2-w", actorId="w1", needId="energy",
                      level=78 + (29 % 20), revision=29, tick=0, source="gauge", reason="sync") == {"applied": False}
        denied(g, "reconcileNeedLevel", world="rl-br2-w", actorId="w1", needId="energy",
               level=10, revision=29, tick=0, source="gauge", reason="sync")
        denied(g, "reconcileNeedLevel", world="rl-br2-w", actorId="w1", needId="energy",
               level=10, revision=31, tick=0, source="gauge", reason="skip")
        lv_map = {lv["needId"]: lv for lv in g.call("behaviorStatus", actorId="w1")["levels"]}
        assert lv_map["energy"]["reconciliationRevision"] == 29
        assert "reconciliationRevision" not in lv_map["warmth"]

        # Runtime NeedDelta rolling folding prior to save
        for i in range(320):
            delta = 1 if i % 2 == 0 else -1
            assert g.call("reportNeedDelta", world="rl-br2-w", eventId=f"d-{i}", actorId="w1",
                          needId="warmth", delta=delta, tick=0, source="loop", reason="tick") == {"applied": True}
        ep = g.call("sessionStats")["epoch"]
        assert ep["foldedNeedDeltas"] > 0, ep
        assert g.call("reportNeedDelta", world="rl-br2-w", eventId="d-0", actorId="w1",
                      needId="warmth", delta=1, tick=0, source="loop", reason="tick") == {"applied": False}
        denied(g, "reportNeedDelta", world="rl-br2-w", eventId="d-0", actorId="w1",
               needId="warmth", delta=5, tick=0, source="loop", reason="tick")

        exp_res = g.call("exportCheckpoint", path=str(exp_path))
        assert exp_res["exported"] is True and len(exp_res["payloadSha256"]) == 64
        assert not (root / "quicksave-br2.sim.lock").exists()
        exp_sha = exp_res["payloadSha256"]

    # Verified CLI reopen of locklessly exported br2 save
    with GameConnection(cfg, exp_path, dotnet=dotnet, expected_sha256=exp_sha) as g:
        assert g.call("behaviorStatus", actorId="w1")["levels"][0]["reconciliationRevision"] == 29
        assert g.call("reportNeedDelta", world="rl-br2-w", eventId="d-0", actorId="w1",
                      needId="warmth", delta=1, tick=0, source="loop", reason="tick") == {"applied": False}
        denied(g, "reportNeedDelta", world="rl-br2-w", eventId="d-0", actorId="w1",
               needId="warmth", delta=9, tick=0, source="loop", reason="tick")


def test_open_ended_hazards_and_eviction(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root,
        "rl-hz",
        encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8, "retainSettledHazards": 16},
    )
    exp = root / "hz-export.sim"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="w1", hostKey="w1", kind="worker")
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("addNeed", actorId="w1", needId="energy", level=90)
        g.call("setupAutonomy", execution="sim", sites=[
            {"siteId": "open", "neighbors": ["safe"], "targets": []},
            {"siteId": "safe", "neighbors": ["open"], "targets": [], "sheltered": True},
        ])
        g.call("enrollActor", actorId="w1", home="open", threshold=50)

        assert g.call("reportHazard", conditionId="hz-open", scope="site", siteIds=["open"],
                      severity=55, kind="storm", tick=0, until=None, revision=1, source="radar", active=True) == {"applied": True}
        g.call("advanceAutonomy", until=200, budget=64, batch=1)
        hv = g.call("hazardStatus", conditionId="hz-open", activeOnly=True)["hazards"][0]
        assert "until" not in hv and hv["effective"] is True
        assert g.call("autonomyStatus", actorId="w1")["actor"]["place"] == "safe"

        sha = g.call("exportCheckpoint", path=str(exp))["payloadSha256"]
        assert not (root / "hz-export.sim.lock").exists()

    with GameConnection(cfg, exp, dotnet=dotnet, expected_sha256=sha) as g:
        assert g.call("reportHazard", conditionId="hz-open", scope="site", siteIds=["open"],
                      severity=0, kind="storm", tick=200, until=None, revision=2, source="radar", active=False) == {"applied": True}
        assert g.call("hazardStatus", conditionId="hz-open", activeOnly=True)["hazards"] == []

        # Evict cleared hazards cleanly beyond MaxHazards=256 when retainSettledHazards=16 is enabled
        for i in range(270):
            assert g.call("reportHazard", conditionId=f"hz-old-{i:03d}", scope="global",
                          severity=0, kind="gust", tick=200, until=None, revision=1, source="radar", active=False) == {"applied": True}
        assert g.call("hazardStatus", conditionId="hz-old-000")["hazards"] == []
        assert len(g.call("hazardStatus", conditionId="hz-old-269")["hazards"]) == 1
        exp_sha2 = hashlib.sha256(exp.read_bytes()[50:]).hexdigest()
        assert len(exp_sha2) == 64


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
        test_capabilities_and_parity(root, args.dotnet, GameConnection)
        test_reconcile_need_and_runtime_folding(root, args.dotnet, GameConnection)
        test_open_ended_hazards_and_eviction(root, args.dotnet, GameConnection)
    print("PASS runtime longevity (reconcileNeedLevel, runtime br2 folding, open-ended hazards, eviction, lockless export).")


if __name__ == "__main__":
    main()
