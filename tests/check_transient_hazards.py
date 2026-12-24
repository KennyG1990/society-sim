"""Host-attested transient hazards and shelter-seeking across sim, host, mixed, and br1/br2."""
from __future__ import annotations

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


def _cli(root: Path, dotnet: str, *args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), *args],
        text=True,
        capture_output=True,
        timeout=30,
        check=check,
    )


def _setup_world(g, vocab: dict, execution: str = "sim", with_shelter: bool = True,
                 retention: int = 100, divisible: bool = True) -> None:
    open_site = vocab["open"]
    safe_site = vocab["safe"]
    need = vocab["need"]
    res = vocab["resource"]
    act = vocab["action"]
    target = vocab["target"]

    g.call("bindActor", actorId="w1", hostKey="hk-w1", kind=vocab["kind"], tags=["cert"])
    g.call("defineNeed", needId=need, capacity=100, decay=1)
    g.call("defineResource", resourceId=res, capacity=50)
    g.call(
        "defineAction",
        actionId=act,
        version=1,
        resourceId=res,
        units=6,
        duration=6,
        effects=[dict(needId=need, delta=60)],
        requiredTag="cert",
        divisible=divisible,
    )
    g.call("supplyTarget", targetId=target, resourceId=res, units=30, revision=1)
    g.call("addNeed", actorId="w1", needId=need, level=30)

    if with_shelter:
        sites = [
            dict(siteId=open_site, neighbors=[safe_site], targets=[target]),
            dict(siteId=safe_site, neighbors=[open_site], targets=[], sheltered=True),
        ]
    else:
        sites = [
            dict(siteId=open_site, neighbors=[safe_site], targets=[target]),
            dict(siteId=safe_site, neighbors=[open_site], targets=[]),
        ]
    g.call("setupAutonomy", sites=sites, execution=execution, retention=retention)
    g.call("enrollActor", actorId="w1", home=open_site, threshold=80)


def test_capabilities_and_zero_overhead(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(_cli(root, dotnet, "modules").stdout)
    beh = {m["id"]: m for m in mods["modules"]}["behavior"]
    assert beh.get("transientHazardsVersion") == 1, beh
    assert "reportHazard" in beh["operations"] and "hazardStatus" in beh["operations"], beh

    caps = mods.get("capabilities", {})
    assert caps.get("transientHazards") == {"module": "behavior", "version": 1}, caps

    ok_cfg, _ = _cfg(root, "hz-cap-ok", extra={"requiresCapabilities": {"transientHazards": 1}})
    assert json.loads(_cli(root, dotnet, "check-config", str(ok_cfg)).stdout)["ready"] is True

    # Identical plain/br2 worlds without hazards or shelter produce byte-identical saves with zero new fields
    vocab = dict(open="yard", safe="hall", need="energy", resource="supply", action="work", target="crate-1", kind="artisan")
    for enc in (None, "br2"):
        w = f"hz-zero-{enc or 'plain'}"
        cfg_a, slot_a = _cfg(root, f"hz-zero-a-{enc or 'plain'}", world=w, encoding=enc)
        cfg_b, slot_b = _cfg(root, f"hz-zero-b-{enc or 'plain'}", world=w, encoding=enc)
        for cfg, slot in ((cfg_a, slot_a), (cfg_b, slot_b)):
            with GameConnection(cfg, slot) as g:
                _setup_world(g, vocab, with_shelter=False)
                g.call("advanceAutonomy", until=4, budget=16, batch=1)
                g.call("save")
        raw = slot_a.read_bytes()
        assert raw == slot_b.read_bytes(), enc
        if enc is None:
            for absent in (b'"hazards"', b'"shelter"', b'"sheltered"'):
                assert absent not in raw, f"Unexpected {absent!r} in zero-overhead plain checkpoint"


def test_validation_and_monotonic_fences(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(root, "hz-val")
    vocab = dict(open="ridge", safe="cave", need="warmth", resource="fuel", action="gather", target="pile-1", kind="scout")
    with GameConnection(cfg, slot) as g:
        _setup_world(g, vocab, with_shelter=True)
        h1 = dict(
            conditionId="front-1",
            scope="site",
            siteIds=["cave", "ridge"],
            severity=45,
            kind="gust",
            tick=0,
            until=12,
            revision=1,
            source="beacon",
        )
        assert g.call("reportHazard", **h1)["applied"] is True
        assert g.call("reportHazard", **(h1 | dict(siteIds=["ridge", "cave"])))["applied"] is False

        g.call("advanceAutonomy", until=2, budget=16, batch=1)
        # Conflicting replay at same revision must be rejected BEFORE clock check
        err = denied(g, "reportHazard", **(h1 | dict(severity=50)))
        assert "Conflicting hazard revision" in err, err

        assert g.call("reportHazard", **(h1 | dict(tick=2, revision=2, severity=55)))["applied"] is True
        err_stale = denied(g, "reportHazard", **(h1 | dict(tick=2, revision=1, severity=55)))
        assert "Stale hazard revision" in err_stale, err_stale

        denied(g, "reportHazard", conditionId="g-sites", scope="global", siteIds=["ridge"], severity=20,
               kind="gust", tick=2, until=6, revision=1, source="beacon")
        denied(g, "reportHazard", conditionId="s-empty", scope="site", siteIds=[], severity=20,
               kind="gust", tick=2, until=6, revision=1, source="beacon")
        denied(g, "reportHazard", conditionId="s-unk", scope="site", siteIds=["missing"], severity=20,
               kind="gust", tick=2, until=6, revision=1, source="beacon")
        denied(g, "reportHazard", conditionId="s-sev", scope="global", severity=0,
               kind="gust", tick=2, until=6, revision=1, source="beacon")
        denied(g, "reportHazard", conditionId="s-clk", scope="global", severity=20,
               kind="gust", tick=1, until=6, revision=1, source="beacon")
        denied(g, "reportHazard", conditionId="s-wld", scope="global", world="wrong-world", severity=20,
               kind="gust", tick=2, until=6, revision=1, source="beacon")


def test_sim_preemption_expiry_resumption_and_encodings(root: Path, GameConnection) -> None:
    vocab = dict(open="dock-9", safe="bay-2", need="charge", resource="cell", action="draw", target="bank-a", kind="drone")
    for enc in (None, "br1", "br2"):
        cfg, slot = _cfg(
            root,
            f"hz-sim-{enc or 'plain'}",
            encoding=enc,
            compaction=dict(retainHabitatChanges=1) if enc == "br2" else None,
        )
        with GameConnection(cfg, slot) as g:
            _setup_world(g, vocab, execution="sim", with_shelter=True)
            g.call("beginDeltaFeed", capacity=64)
            # Tick 0: starts divisible 6-tick 'draw' (elapsed==0)
            ev0 = g.call("advanceAutonomy", until=0, budget=16, batch=1)["events"]
            assert len(ev0) == 1 and ev0[0]["kind"] == "act", ev0
            # Report high-severity global hazard at tick 0 -> NextHazardEventTick wakes at tick 1
            assert g.call("reportHazard", conditionId="flare-1", scope="global", severity=60,
                          kind="surge", tick=0, until=8, revision=1, source="array")["applied"] is True
            d1 = [e["kind"] for e in g.call("pollDeltas", sinceCursor=0, limit=64)["entries"]
                  if e.get("referenceId") == "flare-1"]
            assert d1 == ["hazardReported"], d1
            g.call("save")

        with GameConnection(cfg, slot) as g:
            g.call("beginDeltaFeed", capacity=64)
            # Advance to tick 3 -> preempts at tick 1 (Completed=1), seeks shelter, arrives sheltered at bay-2
            g.call("advanceAutonomy", until=3, budget=16, batch=2)
            st3 = g.call("autonomyStatus", actorId="w1")["actor"]
            assert st3["place"] == "bay-2", st3
            assert st3["shelter"]["status"] == "sheltered", st3
            assert st3["progress"]["state"] == "ready" and st3["progress"]["completed"] == 1, st3
            d2 = [e["kind"] for e in g.call("pollDeltas", sinceCursor=0, limit=64)["entries"]
                  if e.get("referenceId") == "flare-1"]
            assert d2 == ["hazardInterrupted"], d2
            g.call("save")

        with GameConnection(cfg, slot) as g:
            g.call("beginDeltaFeed", capacity=64)
            # Advance past until=8 -> expires hazard, returns & completes remaining 5 ticks cleanly
            g.call("advanceAutonomy", until=15, budget=32, batch=3)
            st_end = g.call("autonomyStatus", actorId="w1")["actor"]
            assert st_end["place"] == "dock-9", st_end
            assert "shelter" not in st_end, st_end
            assert st_end["progress"]["state"] == "finished", st_end
            assert g.call("behaviorStatus", actorId="w1", targetId="bank-a")["stock"]["units"] == 24
            hview = g.call("hazardStatus", activeOnly=True)
            assert len(hview["hazards"]) == 0, hview

            d3 = [e["kind"] for e in g.call("pollDeltas", sinceCursor=0, limit=64)["entries"]
                  if e.get("referenceId") == "flare-1"]
            assert d3 == ["hazardExpired"], d3


def test_host_non_forgery_antipingpong_and_site_override(root: Path, GameConnection, switch) -> None:
    vocab = dict(open="outpost", safe="bunker", need="stamina", resource="crate", action="assemble", target="bench", kind="tech")
    # 1. Mixed mode: host actor never auto-interrupted, attested interrupt + early clear + continue
    cfg, slot = _cfg(root, "hz-host")
    with GameConnection(cfg, slot) as g:
        _setup_world(g, vocab, execution="mixed", with_shelter=True)
        owner = switch(g, "w1", "host")
        sid = owner["sessionId"]
        rev = owner["revision"]
        g.call("beginDeltaFeed", capacity=64)
        ev0 = g.call("advanceAutonomy", until=0, budget=16, batch=1, sessionId=sid)["events"]
        tok = ev0[0]["step"]["token"]
        g.call("advanceAutonomy", until=2, budget=16, batch=2, sessionId=sid)
        g.call("reportHazard", conditionId="ash-1", scope="global", severity=75, kind="ash",
               tick=2, until=25, revision=1, source="mast")

        cur = g.call("autonomyStatus", actorId="w1")["actor"]
        assert cur["step"]["token"] == tok, cur
        hv = g.call("hazardStatus", activeOnly=True)
        assert hv["exposedActors"][0]["hostInterruptSuggested"] is True, hv

        assert g.call("interruptActivity", actorId="w1", token=tok, completed=2, reason="ash",
                      executor="host", revision=rev, sessionId=sid)["applied"] is True
        walk = g.call("advanceAutonomy", until=2, budget=16, batch=3, sessionId=sid)["events"][0]["step"]
        assert walk["purpose"] == "shelter" and walk["destination"] == "bunker", walk
        g.call("advanceAutonomy", until=3, budget=16, batch=4, sessionId=sid)
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=rev, token=walk["token"], success=True)
        assert g.call("autonomyStatus", actorId="w1")["actor"]["place"] == "bunker"

        # Clear early (active=False) -> ContinueActivity("resume") -> completes
        assert g.call("reportHazard", conditionId="ash-1", scope="global", severity=0, kind="ash",
                      tick=3, until=3, revision=2, source="mast", active=False)["applied"] is True
        assert g.call("continueActivity", actorId="w1", token=tok, decision="resume",
                      revision=rev, sessionId=sid)["applied"] is True
        seek = g.call("advanceAutonomy", until=3, budget=16, batch=5, sessionId=sid)["events"][0]["step"]
        assert seek["purpose"] == "seek" and seek["destination"] == "outpost", seek
        g.call("advanceAutonomy", until=4, budget=16, batch=6, sessionId=sid)
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=rev, token=seek["token"], success=True)
        rem = g.call("advanceAutonomy", until=4, budget=16, batch=7, sessionId=sid)["events"][0]["step"]
        g.call("advanceAutonomy", until=8, budget=16, batch=8, sessionId=sid)
        g.call("respondExecution", sessionId=sid, actorId="w1", revision=rev, token=rem["token"], success=True)
        assert g.call("behaviorStatus", actorId="w1", targetId="bench")["stock"]["units"] == 24
        deltas = g.call("pollDeltas", sinceCursor=0, limit=64)["entries"]
        assert any(e["kind"] == "hazardCleared" and e["referenceId"] == "ash-1" for e in deltas), deltas

    # 2. Anti-ping-pong + dynamic reviseHabitat('shelter') recovery + site-scoped eviction
    cfg_pp, slot_pp = _cfg(root, "hz-pp")
    with GameConnection(cfg_pp, slot_pp) as g:
        _setup_world(g, vocab, execution="sim", with_shelter=False, retention=4)
        g.call("reportHazard", conditionId="storm-pp", scope="global", severity=75, kind="gale",
               tick=0, until=60, revision=1, source="mast")
        events = g.call("advanceAutonomy", until=20, budget=64, batch=1)["events"]
        assert sum(e["kind"] == "shelter" for e in events) == 1, events
        st = g.call("autonomyStatus", actorId="w1")["actor"]
        assert st["shelter"]["status"] == "blocked" and st["choice"]["reason"] == "shelterBlocked", st

        assert g.call("reviseHabitat", revision=1, kind="shelter", siteId="outpost")["applied"] is True
        g.call("advanceAutonomy", until=22, budget=64, batch=2)
        st2 = g.call("autonomyStatus", actorId="w1")["actor"]
        assert st2["place"] == "outpost" and st2["shelter"]["status"] == "sheltered", st2

        # Site hazard at sheltered outpost still evicts to bunker (unsheltered site name in non-sheltered fixture)
        g.call("reportHazard", conditionId="spill-1", scope="site", siteIds=["outpost"], severity=85,
               kind="spill", tick=22, until=40, revision=1, source="mast")
        g.call("advanceAutonomy", until=24, budget=64, batch=3)
        assert g.call("autonomyStatus", actorId="w1")["actor"]["place"] == "bunker"


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection
        from handoff import switch

        dotnet = "dotnet"
        test_capabilities_and_zero_overhead(root, dotnet, GameConnection)
        test_validation_and_monotonic_fences(root, GameConnection)
        test_sim_preemption_expiry_resumption_and_encodings(root, GameConnection)
        test_host_non_forgery_antipingpong_and_site_override(root, GameConnection, switch)
        print("PASS V4-S4 transient hazards & shelter-seeking (sim/host/mixed, br1/br2, anti-ping-pong, non-forgery)")
