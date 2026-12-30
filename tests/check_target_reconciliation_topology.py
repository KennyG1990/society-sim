"""Target reconciliation, scaled habitat topology bounds, and opt-in br2 habitat compaction."""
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
    encoding: str | None = None,
    compaction: dict | None = None,
    extra: dict | None = None,
) -> tuple[Path, Path]:
    manifest: dict = {
        "version": 1,
        "judgment": "exact",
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


def _cli(root: Path, dotnet: str, *args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), *args],
        text=True,
        capture_output=True,
        timeout=30,
        check=check,
    )


def _durable(g) -> str:
    ticket = g.call("beginSave")["ticket"]
    for _ in range(400):
        st = g.call("saveStatus", ticket=ticket)
        if st["state"] != "writing":
            assert st["state"] == "durable", st
            return st["payloadSha256"]
        import time
        time.sleep(0.005)
    raise TimeoutError("Timed out polling saveStatus")


def _rejected_connect(root: Path, dotnet: str, cfg: Path, slot: Path, expected: str | None = None) -> None:
    args = [dotnet, str(root / "SocietySim.Cli.dll"), "connect", str(cfg), str(slot)]
    if expected:
        args.append(expected)
    res = subprocess.run(args, input="", text=True, capture_output=True, timeout=30, check=False)
    assert res.returncode != 0 and '"ready":true' not in res.stdout, res


def test_capabilities_and_zero_overhead_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(_cli(root, dotnet, "modules").stdout)
    beh = {m["id"]: m for m in mods["modules"]}["behavior"]
    assert beh.get("targetReconciliationVersion") == 1, beh
    assert beh.get("habitatCompactionVersion") == 2, beh
    assert "reconcileTarget" in beh["operations"], beh

    caps = mods.get("capabilities", {})
    assert caps.get("targetReconciliation") == {"module": "behavior", "version": 1}, caps
    assert caps.get("habitatCompaction") == {"module": "behavior", "version": 2}, caps

    ok_cfg, _ = _cfg(
        root, "cap-ok",
        extra={"requiresCapabilities": {"targetReconciliation": 1, "habitatCompaction": 1}},
    )
    res_ok = _cli(root, dotnet, "check-config", str(ok_cfg))
    assert json.loads(res_ok.stdout)["ready"] is True

    bad_mode_cfg, _ = _cfg(root, "bad-hab-mode", encoding="br1", compaction={"retainHabitatChanges": 10})
    assert _cli(root, dotnet, "check-config", str(bad_mode_cfg), check=False).returncode != 0

    for bad_val in (-1, 65537):
        bad_range, _ = _cfg(root, f"bad-hab-{bad_val}", encoding="br2", compaction={"retainHabitatChanges": bad_val})
        assert _cli(root, dotnet, "check-config", str(bad_range), check=False).returncode != 0

    # Zero-overhead parity: br2 without retainHabitatChanges and without reconcileTarget omits new JSON/epoch fields.
    parity_cfg, parity_slot = _cfg(
        root, "parity-br2",
        encoding="br2",
        compaction={"retainObservations": 16, "retainTransfers": 16, "retainUses": 16},
    )
    with GameConnection(parity_cfg, parity_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a", hostKey="a", kind="person", capabilities=[])
        g.call("defineNeed", needId="n", capacity=100, decay=1)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("defineAction", actionId="act", resourceId="r", version=1, duration=1, units=1, effects=[{"needId": "n", "delta": 10}])
        g.call("addNeed", actorId="a", needId="n", level=50)
        g.call("supplyTarget", targetId="t", resourceId="r", units=5, revision=1)
        g.call("setupAutonomy", sites=[{"siteId": "A", "neighbors": ["B"], "targets": ["t"]}, {"siteId": "B", "neighbors": ["A"], "targets": []}])
        g.call("reviseHabitat", revision=1, kind="connect", siteId="A", other="B", cost=2)
        g.call("save")

        ep = g.call("sessionStats")["epoch"]
        assert "foldedHabitatChanges" not in ep, ep
        st = g.call("behaviorStatus", targetId="t")["stock"]
        assert "reconciliationRevision" not in st, st

    # Verify raw plain JSON also omits lastReconciliation/reconciliationRevision when unused.
    plain_cfg, plain_slot = _cfg(root, "parity-plain")
    with GameConnection(plain_cfg, plain_slot, dotnet=dotnet) as g:
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("supplyTarget", targetId="t", resourceId="r", units=5, revision=1)
        g.call("save")
    plain_json = json.loads(plain_slot.read_bytes()[len(PLAIN_HEADER) + 32:].decode("utf-8"))
    assert "lastReconciliation" not in plain_json["behavior"]["targets"][0], plain_json["behavior"]["targets"]


def test_reconcile_target_and_autonomy_perception(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(root, "rec-w")
    world = "rec-w"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="hunger", capacity=100, decay=1)
        g.call("defineResource", resourceId="grain", capacity=20)
        g.call("defineAction", actionId="eat", resourceId="grain", version=1, duration=2, units=2,
               effects=[{"needId": "hunger", "delta": 40}])
        g.call("addNeed", actorId="a1", needId="hunger", level=20)
        g.call("supplyTarget", targetId="bin-a", resourceId="grain", units=6, revision=1)
        g.call("supplyTarget", targetId="bin-b", resourceId="grain", units=6, revision=1)
        g.call("setupAutonomy", sites=[
            {"siteId": "A", "neighbors": ["B"], "targets": ["bin-a"]},
            {"siteId": "B", "neighbors": ["A"], "targets": ["bin-b"]},
        ])
        g.call("enrollActor", actorId="a1", home="A")

        g.call("beginDeltaFeed", capacity=32)
        res = g.call("reconcileTarget", world=world, targetId="bin-a", units=0, revision=1, tick=0,
                     source="container-audit", reason="spoiled")
        assert res == {"applied": True}
        stock_a = g.call("behaviorStatus", targetId="bin-a")["stock"]
        assert stock_a["units"] == 0 and stock_a["reconciliationRevision"] == 1

        deltas = g.call("pollDeltas", sinceCursor=0, limit=16)["entries"]
        rec_deltas = [d for d in deltas if d["kind"] == "reconcileTarget"]
        assert len(rec_deltas) == 1
        assert rec_deltas[0]["category"] == "behavior"
        assert rec_deltas[0]["siteId"] == "A"
        assert rec_deltas[0]["subjectId"] == "bin-a"
        assert rec_deltas[0]["referenceId"] == "container-audit"
        assert rec_deltas[0]["amount"] == 0

        # Actor perceives bin-a has available == 0 and walks to bin-b instead.
        adv = g.call("advanceAutonomy", until=1, budget=8, batch=1)
        assert adv["tick"] == 1
        mind = g.call("autonomyStatus", actorId="a1")["actor"]
        seen_a = [t for s in mind["sightings"] if s["siteId"] == "A" for t in s["targets"] if t["targetId"] == "bin-a"]
        assert seen_a and seen_a[0]["available"] == 0, seen_a
        assert mind["step"] and mind["step"]["destination"] == "B", mind["step"]

        # Exact replay of revision 1 after behavior clock moved to tick 1 still returns applied=False!
        replay = g.call("reconcileTarget", world=world, targetId="bin-a", units=0, revision=1, tick=0,
                        source="container-audit", reason="spoiled")
        assert replay == {"applied": False}

        # Complete walk & start eating at bin-b -> bin-b reserves 2 units at tick 2 (due tick 4)
        g.call("advanceAutonomy", until=2, budget=8, batch=2)
        bin_b_pending = g.call("behaviorStatus", targetId="bin-b")["stock"]
        assert bin_b_pending["reserved"] == 2 and bin_b_pending["units"] == 6

        # Negative: cannot reconcile bin-b below Reserved=2
        denied(g, "reconcileTarget", world=world, targetId="bin-b", units=1, revision=1, tick=2, source="host", reason="steal reserved")
        # Can reconcile down to exact Reserved=2
        assert g.call("reconcileTarget", world=world, targetId="bin-b", units=2, revision=1, tick=2, source="host", reason="trim to reserved") == {"applied": True}

        # Advance to tick 5 to settle eating at bin-b
        g.call("advanceAutonomy", until=5, budget=8, batch=3)
        assert g.call("behaviorStatus", targetId="bin-b")["stock"]["units"] == 0

        # Negative controls
        denied(g, "reconcileTarget", world="wrong", targetId="bin-a", units=5, revision=2, tick=5, source="host", reason="wrong world")
        denied(g, "reconcileTarget", world=world, targetId="missing", units=5, revision=1, tick=5, source="host", reason="unknown")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=-1, revision=2, tick=5, source="host", reason="neg")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=21, revision=2, tick=5, source="host", reason="cap")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=5, revision=3, tick=5, source="host", reason="skip rev")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=5, revision=1, tick=5, source="host", reason="conflict rev1")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=5, revision=2, tick=4, source="host", reason="wrong tick")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=5, revision=2, tick=5, source="host", reason="")
        denied(g, "reconcileTarget", world=world, targetId="bin-a", units=5, revision=2, tick=5, source="host", reason="x" * 257)

        fk = g.call("forkSession", readOnly=True)
        denied(g, "forkCall", forkId=fk["forkId"], op="reconcileTarget",
               data={"world": world, "targetId": "bin-a", "units": 5, "revision": 2, "tick": 5, "source": "host", "reason": "ro"})
        g.call("closeFork", forkId=fk["forkId"])

        # Upward reconciliation + supplyTarget retains reconciliationRevision
        assert g.call("reconcileTarget", world=world, targetId="bin-a", units=10, revision=2, tick=5, source="host", reason="restock") == {"applied": True}
        assert g.call("supplyTarget", targetId="bin-a", resourceId="grain", units=4, revision=2) == {"applied": True}
        st_a = g.call("behaviorStatus", targetId="bin-a")["stock"]
        assert st_a["units"] == 14 and st_a["revision"] == 2 and st_a["reconciliationRevision"] == 2
        g.call("save")

    # Reopen preserves lastReconciliation; plain checkpoint tampering MUST fail on connect
    raw = slot.read_bytes()
    doc = json.loads(raw[len(PLAIN_HEADER) + 32:].decode("utf-8"))
    for idx, mutate in enumerate([
        lambda d: d["behavior"]["targets"][0]["lastReconciliation"].__setitem__("units", 999),
        lambda d: d["behavior"]["targets"][0]["lastReconciliation"].__setitem__("tick", 999999),
        lambda d: d["behavior"]["targets"][0]["lastReconciliation"].__setitem__("world", "tampered"),
    ]):
        bad = json.loads(json.dumps(doc))
        mutate(bad)
        payload = json.dumps(bad, separators=(",", ":")).encode("utf-8")
        digest = hashlib.sha256(payload).digest()
        bad_slot = root / f"bad-plain-rec-{idx}.sim"
        bad_slot.write_bytes(PLAIN_HEADER + digest + payload)
        _rejected_connect(root, dotnet, cfg, bad_slot, digest.hex())


def test_scaled_topology_and_br2_folding(root: Path, dotnet: str, GameConnection) -> None:
    # 1. Scaled topology (200 sites, 24 outgoing neighbors, 32 targets/site) + 520 edits
    br1_cfg, br1_slot = _cfg(root, "scale-br1", world="scale-w", encoding="br1")
    br2_cfg, br2_slot = _cfg(
        root, "scale-br2", world="scale-w", encoding="br2",
        compaction={"retainObservations": 16, "retainTransfers": 16, "retainUses": 16, "retainHabitatChanges": 25},
    )

    with GameConnection(br1_cfg, br1_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="n", capacity=100, decay=1)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("defineAction", actionId="act", resourceId="r", version=1, duration=1, units=1, effects=[{"needId": "n", "delta": 20}])
        g.call("addNeed", actorId="a1", needId="n", level=40)
        for t in range(32):
            g.call("supplyTarget", targetId=f"hub-t{t}", resourceId="r", units=5, revision=1)
        g.call("supplyTarget", targetId="temp-t", resourceId="r", units=3, revision=1)

        hub_neighbors = [f"s{i}" for i in range(1, 25)]
        hub_targets = [f"hub-t{t}" for t in range(32)]
        sites = [{"siteId": "s0", "neighbors": hub_neighbors, "targets": hub_targets}]
        for i in range(1, 200):
            t_list = ["pre-supply-t"] if i == 2 else (["temp-t"] if i == 199 else [])
            sites.append({"siteId": f"s{i}", "neighbors": ["s0"] if i <= 24 else [], "targets": t_list})
        sites.append({"siteId": "s-retire", "neighbors": [], "targets": []})
        g.call("setupAutonomy", sites=sites, execution="sim")
        g.call("enrollActor", actorId="a1", home="s0")

        # Execute & complete one action at early MapRevision=10, ensuring completed LastDecision does NOT freeze folding!
        for rev in range(1, 10):
            g.call("reviseHabitat", revision=rev, kind="connect", siteId="s0", other=f"s{rev}", cost=(rev % 4) + 1)
        g.call("reviseHabitat", revision=10, kind="connect", siteId="s0", other="s-retire", cost=2)
        g.call("advanceAutonomy", until=1, budget=8, batch=1)
        g.call("advanceAutonomy", until=2, budget=8, batch=2)
        assert g.call("behaviorStatus", actorId="a1")["lastDecision"]["state"] == "completed"

        rev = 11
        g.call("reviseHabitat", revision=rev, kind="add", siteId="s-extra"); rev += 1
        g.call("reviseHabitat", revision=rev, kind="connect", siteId="s0", other="s-extra", cost=3); rev += 1
        g.call("reviseHabitat", revision=rev, kind="retire", siteId="s-retire"); rev += 1
        g.call("reviseHabitat", revision=rev, kind="disconnect", siteId="s1", other="s0"); rev += 1
        g.call("reviseHabitat", revision=rev, kind="detach", siteId="s199", other="temp-t"); rev += 1
        while rev <= 4200:
            g.call("reviseHabitat", revision=rev, kind="connect", siteId="s0", other=f"s{(rev % 24) + 1}", cost=(rev % 5) + 1)
            rev += 1

        # Advance past sleep Due=6 so a1 wakes, observes updated s0 exits/retired, and finishes act at tick 7
        g.call("advanceAutonomy", until=6, budget=8, batch=3)
        g.call("advanceAutonomy", until=7, budget=8, batch=4)
        assert g.call("behaviorStatus", actorId="a1")["lastDecision"]["state"] == "completed"
        br1_sha = _durable(g)

    br2_slot.write_bytes(br1_slot.read_bytes())

    with GameConnection(br2_cfg, br2_slot, dotnet=dotnet, expected_sha256=br1_sha) as g:
        br2_sha1 = _durable(g)
        assert br2_slot.read_bytes().startswith(EPOCH_HEADER)
        ep1 = g.call("sessionStats")["epoch"]
        assert ep1["foldedHabitatChanges"] == 4175 and ep1["sequence"] == 1, ep1  # 4200 - retainHabitatChanges(25)

    with GameConnection(br2_cfg, br2_slot, dotnet=dotnet, expected_sha256=br2_sha1) as g:
        for r in range(4201, 4211):
            g.call("reviseHabitat", revision=r, kind="connect", siteId="s0", other=f"s{(r % 24) + 1}", cost=(r % 5) + 1)
        br2_sha = _durable(g)
        ep2 = g.call("sessionStats")["epoch"]
        assert ep2["foldedHabitatChanges"] == 4185 and ep2["sequence"] == 2, ep2

    with GameConnection(br2_cfg, br2_slot, dotnet=dotnet, expected_sha256=br2_sha) as g:
        assert g.call("knownSite", actorId="a1", siteId="s24")["state"] == "reachable"
        assert g.call("knownSite", actorId="a1", siteId="s-extra")["state"] == "reachable"
        assert g.call("knownSite", actorId="a1", siteId="s-retire")["state"] == "removed"
        assert g.call("behaviorStatus", targetId="temp-t")["stock"]["units"] == 3
        # The newest 25 changes are still known. Older ones are refused, so they can't be applied twice (#378).
        assert g.call("reviseHabitat", revision=4186, kind="connect", siteId="s0", other=f"s{(4186 % 24) + 1}", cost=(4186 % 5) + 1) == {"applied": False}
        denied(g, "reviseHabitat", revision=4186, kind="connect", siteId="s0", other=f"s{(4186 % 24) + 1}", cost=9)
        denied(g, "reviseHabitat", revision=4185, kind="connect", siteId="s0", other=f"s{(4185 % 24) + 1}", cost=(4185 % 5) + 1)
        denied(g, "reviseHabitat", revision=1, kind="connect", siteId="s0", other="s1", cost=2)
        denied(g, "reviseHabitat", revision=4211, kind="add", siteId="s-retire")  # Retired stays permanent

    # Cannot reopen br2 FoldedMap slot under br1 or plain!
    _rejected_connect(root, dotnet, br1_cfg, br2_slot, br2_sha)
    plain_cfg, _ = _cfg(root, "scale-plain", world="scale-w")
    _rejected_connect(root, dotnet, plain_cfg, br2_slot, br2_sha)

    # 2. Neither a step under way (#482) nor a finished JourneyStop (#332) holds back its map.
    pin_cfg, pin_slot = _cfg(
        root, "pin-br2", world="pin-w", encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8, "retainHabitatChanges": 2},
    )
    with GameConnection(pin_cfg, pin_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="n", capacity=100, decay=1)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("defineAction", actionId="act", resourceId="r", version=1, duration=2, units=1, effects=[{"needId": "n", "delta": 50}])
        g.call("addNeed", actorId="a1", needId="n", level=10)
        g.call("supplyTarget", targetId="t", resourceId="r", units=5, revision=1)
        g.call("setupAutonomy", sites=[
            {"siteId": "A", "neighbors": [], "targets": []},
            {"siteId": "B", "neighbors": [], "targets": ["t"]},
            {"siteId": "X", "neighbors": [], "targets": []},
        ], execution="host")
        g.call("reviseHabitat", revision=1, kind="connect", siteId="A", other="B", cost=9)
        g.call("reviseHabitat", revision=2, kind="connect", siteId="B", other="A", cost=9)
        g.call("reviseHabitat", revision=3, kind="connect", siteId="A", other="B", cost=10)
        g.call("reviseHabitat", revision=4, kind="connect", siteId="B", other="A", cost=10)
        g.call("enrollActor", actorId="a1", home="A")
        g.call("setRouteLearning", actorId="a1", revision=1, context="walk")

        g.call("advanceAutonomy", until=0, budget=8, batch=1)
        trip = g.call("autonomyStatus", actorId="a1")["actor"]["step"]
        assert trip["mapRevision"] == 4 and trip["destination"] == "B" and trip["travelTicks"] == 10

        g.call("advanceAutonomy", until=2, budget=8, batch=2)
        g.call("reviseHabitat", revision=5, kind="add", siteId="C")
        g.call("reviseHabitat", revision=6, kind="connect", siteId="A", other="C", cost=3)
        g.call("reviseHabitat", revision=7, kind="connect", siteId="C", other="B", cost=4)
        _durable(g)
        ep = g.call("sessionStats")["epoch"]
        assert ep["foldedHabitatChanges"] == 5, f"A step under way must not hold back folding. Expected 7 - 2, got {ep}"
        stop = dict(world="pin-w", eventId="stop-1", actorId="a1", revision=0, token=trip["token"], origin="A",
                    destination="B", siteId="C", tick=2, mapRevision=7, reason="detour", elapsed=2)
        g.call("stopJourney", **stop)

        for r in range(8, 28):
            g.call("reviseHabitat", revision=r, kind="add", siteId=f"aux-{r}")

        pin_sha = _durable(g)
        ep = g.call("sessionStats")["epoch"]
        assert ep["foldedHabitatChanges"] == 25, f"A finished stop must not hold back folding. Expected 27 - 2, got {ep}"

    with GameConnection(pin_cfg, pin_slot, dotnet=dotnet, expected_sha256=pin_sha) as g:
        assert g.call("sessionStats")["epoch"]["foldedHabitatChanges"] == 25
        assert g.call("stopJourney", **stop) == {"applied": False}
        denied(g, "stopJourney", **{**stop, "reason": "other"})
        assert g.call("knownSite", actorId="a1", siteId="aux-27")["state"] == "unknown"

    # 3. Exact boundary retainHabitatChanges=0 with active Step created AT foldedThrough == CurrentMapRevision
    bound_cfg, bound_slot = _cfg(
        root, "bound-br2", world="bound-w", encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8, "retainHabitatChanges": 0},
    )
    with GameConnection(bound_cfg, bound_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="n", capacity=100, decay=1)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("defineAction", actionId="act", resourceId="r", version=1, duration=5, units=1, effects=[{"needId": "n", "delta": 50}])
        g.call("addNeed", actorId="a1", needId="n", level=10)
        g.call("supplyTarget", targetId="t", resourceId="r", units=5, revision=1)
        g.call("setupAutonomy", sites=[
            {"siteId": "A", "neighbors": [], "targets": ["t"]},
            {"siteId": "B", "neighbors": [], "targets": []},
        ], execution="host")
        for r in range(1, 16):
            g.call("reviseHabitat", revision=r, kind="connect", siteId="A", other="B", cost=(r % 3) + 1)
        sha1 = _durable(g)
        assert g.call("sessionStats")["epoch"]["foldedHabitatChanges"] == 15

        # Enroll and start a step when CurrentMapRevision == foldedThrough == 15
        g.call("enrollActor", actorId="a1", home="A")
        g.call("advanceAutonomy", until=0, budget=8, batch=1)
        st = g.call("autonomyStatus", actorId="a1")["actor"]["step"]
        assert st["mapRevision"] == 15
        sha2 = _durable(g)

    with GameConnection(bound_cfg, bound_slot, dotnet=dotnet, expected_sha256=sha2) as g:
        st = g.call("autonomyStatus", actorId="a1")["actor"]["step"]
        assert st["mapRevision"] == 15
        g.call("advanceAutonomy", until=5, budget=8, batch=2)
        res = g.call("respondAutonomy", actorId="a1", token=st["token"], success=True)
        assert res["kind"] == "completed" and g.call("behaviorStatus", targetId="t")["stock"]["units"] == 4

    # 4. Negative tamper checks on FoldedMap (brokenAt missing, detachedAt missing, foldedHashes bad, unexpected FoldedMap on plain)
    probe = root / "folded-tamper-probe"
    probe.mkdir()
    (probe / "Program.cs").write_text("""
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

byte[] header = "SocietySim.Host/E\\n"u8.ToArray();
byte[] raw = File.ReadAllBytes(args[0]);
string jsonText;
using (var ms = new MemoryStream(raw, header.Length + 32, raw.Length - header.Length - 32))
using (var br = new BrotliStream(ms, CompressionMode.Decompress))
using (var sr = new StreamReader(br, Encoding.UTF8))
    jsonText = sr.ReadToEnd();

var inspectNode = JsonNode.Parse(jsonText)!.AsObject();
if (inspectNode["behavior"]!["autonomy"]!["changes"]!.AsArray().Count != 25)
    throw new Exception("Expected exactly 25 retained changes in br2 FoldedMap save.");
if (inspectNode["behavior"]!["autonomy"]!["foldedMap"]!["foldedThroughRevision"]!.GetValue<int>() != 4185)
    throw new Exception("Expected foldedThroughRevision == 4185.");
if (inspectNode["behavior"]!["autonomy"]!["foldedMap"]!.AsObject().ContainsKey("foldedHashes"))
    throw new Exception("Folded changes must leave no fingerprints.");

var cases = new (string Name, Action<JsonObject> Mutate, bool AsPlain)[]
{
    ("missing-brokenAt", o => o["behavior"]!["autonomy"]!["foldedMap"]!["brokenAt"]!.AsArray().Clear(), false),
    ("missing-detachedAt", o => o["behavior"]!["autonomy"]!["foldedMap"]!["detachedAt"]!.AsArray().Clear(), false),
    ("bad-hashes", o => o["behavior"]!["autonomy"]!["foldedMap"]!["foldedHashes"] = new JsonObject { ["1"] = "zzzz" }, false),
    ("plain-with-foldedMap", o => o.Remove("epoch"), true),
};

foreach (var c in cases)
{
    var node = JsonNode.Parse(jsonText)!.AsObject();
    c.Mutate(node);
    byte[] payload;
    if (c.AsPlain)
    {
        payload = Encoding.UTF8.GetBytes(node.ToJsonString());
    }
    else
    {
        var pms = new MemoryStream();
        using (var bw = new BrotliStream(pms, CompressionLevel.Fastest, true))
        using (var sw = new StreamWriter(bw, new UTF8Encoding(false)))
            sw.Write(node.ToJsonString());
        payload = pms.ToArray();
    }
    byte[] hdr = c.AsPlain ? "SocietySim.Host/1\\n"u8.ToArray() : header;
    byte[] digest = SHA256.HashData(payload);
    string outPath = Path.Combine(args[1], $"tamper-{c.Name}.sim");
    using (var fs = File.Create(outPath))
    {
        fs.Write(hdr);
        fs.Write(digest);
        fs.Write(payload);
    }
    var m = new HostManifest(1, "scale-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
    {
        CheckpointEncoding = c.AsPlain ? null : "br2",
        Compaction = c.AsPlain ? null : new(16, 16, 16) { RetainHabitatChanges = 25 }
    };
    try
    {
        EngineSession.OpenVerified(m, outPath, Convert.ToHexStringLower(digest));
        throw new Exception($"Tampered checkpoint {c.Name} was accepted!");
    }
    catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
    {
        Console.WriteLine($"PASS rejected tampered checkpoint {c.Name}: {ex.Message}");
    }
}

// A saved trip whose map revision was edited no longer matches its token, also when that revision is folded
byte[] pinRaw = File.ReadAllBytes(args[2]);
string pinJson;
using (var ms = new MemoryStream(pinRaw, header.Length + 32, pinRaw.Length - header.Length - 32))
using (var br = new BrotliStream(ms, CompressionMode.Decompress))
using (var sr = new StreamReader(br, Encoding.UTF8))
    pinJson = sr.ReadToEnd();
var pinNode = JsonNode.Parse(pinJson)!.AsObject();
pinNode["behavior"]!["autonomy"]!["stops"]![0]!["trip"]!["mapRevision"] = 2;
var pinMs = new MemoryStream();
using (var bw = new BrotliStream(pinMs, CompressionLevel.Fastest, true))
using (var sw = new StreamWriter(bw, new UTF8Encoding(false)))
    sw.Write(pinNode.ToJsonString());
byte[] pinPayload = pinMs.ToArray();
byte[] pinDigest = SHA256.HashData(pinPayload);
string pinTamperPath = Path.Combine(args[1], "tamper-route-learned-trip-pin.sim");
using (var fs = File.Create(pinTamperPath))
{
    fs.Write(header);
    fs.Write(pinDigest);
    fs.Write(pinPayload);
}
var pinManifest = new HostManifest(1, "pin-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
{
    CheckpointEncoding = "br2",
    Compaction = new(8, 8, 8) { RetainHabitatChanges = 2 }
};
try
{
    EngineSession.OpenVerified(pinManifest, pinTamperPath, Convert.ToHexStringLower(pinDigest));
    throw new Exception("Tampered unpinned TravelTicks trip was accepted!");
}
catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
{
    Console.WriteLine($"PASS rejected unpinned route-learned trip: {ex.Message}");
}
""", encoding="utf-8")
    (probe / "Probe.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>{root / 'SocietySim.dll'}</HintPath></Reference></ItemGroup></Project>""", encoding="utf-8")
    subprocess.run([dotnet, "build", str(probe / "Probe.csproj"), "-c", "Release", "--disable-build-servers", "-m:1", "-p:NuGetAudit=false"],
                   check=True, cwd=probe, timeout=180)
    subprocess.run([dotnet, "run", "--no-build", "--project", str(probe / "Probe.csproj"), "-c", "Release", "--", str(br2_slot), str(root), str(pin_slot)],
                   check=True, cwd=probe, timeout=120)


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
        test_reconcile_target_and_autonomy_perception(root, args.dotnet, GameConnection)
        test_scaled_topology_and_br2_folding(root, args.dotnet, GameConnection)
    print("PASS target reconciliation, scaled habitat topology, br2 habitat compaction, and tamper checks")


if __name__ == "__main__":
    main()
