"""Zero-fork Host #2 adapter: turn-based deep-reef expedition using ONLY an immutable starter archive."""
from __future__ import annotations

import importlib.util
import json
import math
from pathlib import Path
import shutil
from time import monotonic, perf_counter, sleep


def _load_starter_client(starter_dir: Path):
    client_path = (starter_dir / "client.py").resolve()
    spec = importlib.util.spec_from_file_location("starter_client_reef", client_path)
    if spec is None or spec.loader is None:
        raise ImportError(f"Unable to load starter client from {client_path}")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


class HandleTable:
    """Ephemeral scene entity handles decoupled from durable simulation actor IDs."""

    def __init__(self, initial: dict[int, str]):
        self.by_handle: dict[int, str] = dict(initial)

    def unload_zone(self) -> None:
        self.by_handle.clear()

    def reload_zone(self, new_mapping: dict[int, str]) -> None:
        self.by_handle = dict(new_mapping)

    def resolve_actor(self, handle: int) -> str:
        return self.by_handle[handle]

    def resolve_callback(self, handle: int, expected_actor: str) -> str:
        current = self.by_handle.get(handle)
        return "ok" if current == expected_actor else f"stale_handle:{handle}:{current}"


class TimedConnection:
    """Thin latency-recording wrapper over the packaged GameConnection."""

    def __init__(self, conn, timings_ms: list[float]):
        self.conn = conn
        self.timings_ms = timings_ms

    def call(self, op: str, **data):
        t0 = perf_counter()
        result = self.conn.call(op, **data)
        self.timings_ms.append((perf_counter() - t0) * 1000.0)
        return result


def _durable_save(g: TimedConnection) -> str:
    ticket = g.call("beginSave")["ticket"]
    deadline = monotonic() + 15.0
    while monotonic() < deadline:
        st = g.call("saveStatus", ticket=ticket)
        if st["state"] != "writing":
            assert st["state"] == "durable", st
            return st["payloadSha256"]
        sleep(0.005)
    raise TimeoutError("Timed out waiting for durable br1 save")


def _expect_reject(fn, expected_substr: str) -> str:
    try:
        fn()
    except (ValueError, ConnectionError) as exc:
        msg = str(exc)
        assert expected_substr.lower() in msg.lower(), f"Expected '{expected_substr}', got: {msg}"
        return msg
    raise AssertionError(f"Expected rejection containing '{expected_substr}', but call succeeded")


def _stock_pair(g: TimedConnection, target_id: str) -> tuple[int, int]:
    st = g.call("behaviorStatus", targetId=target_id)["stock"]
    return st["units"], st["reserved"]


def _charge(g: TimedConnection, actor_id: str) -> int:
    return next(x["level"] for x in g.call("behaviorStatus", actorId=actor_id)["levels"] if x["needId"] == "charge")


def run_reef_host(starter_dir: Path, work_dir: Path, dotnet: str = "dotnet") -> dict:
    """Execute full Host #2 lifecycle, handle recycling, veracity, dialogue, and paired rewind."""
    client_mod = _load_starter_client(starter_dir)
    GameConnection = client_mod.GameConnection
    manifest = {
        "version": 1,
        "world": "abyssal-reef",
        "checkpointEncoding": "br1",
        "enable": ["identity", "behavior", "memory", "retrieval", "social"],
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
    }
    cfg = work_dir / "reef.json"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    live_sim, g1_sim, g2_sim = work_dir / "reef-live.sim", work_dir / "reef-g1.sim", work_dir / "reef-g2.sim"
    handles = HandleTable({101: "drone/alpha", 102: "drone/beta", 103: "symbiont/gamma"})
    latencies: list[float] = []

    with GameConnection(cfg, live_sim, dotnet) as raw:
        g = TimedConnection(raw, latencies)
        g.call("defineNeed", needId="charge", capacity=100, decay=0)
        g.call("defineResource", resourceId="mineral", capacity=4)
        g.call("defineAction", actionId="harvest", version=1, resourceId="mineral", units=1, duration=2,
               effects=[{"needId": "charge", "delta": 70}])
        g.call("supplyTarget", targetId="vent-north", resourceId="mineral", units=3, revision=1)
        g.call("setupAutonomy", execution="mixed", sites=[
            {"siteId": "basin", "neighbors": ["ridge"], "targets": []},
            {"siteId": "ridge", "neighbors": ["basin"], "targets": ["vent-north"]},
        ])
        for aid, kind, chg in (("drone/alpha", "reef-drone", 10), ("drone/beta", "reef-drone", 100), ("symbiont/gamma", "reef-symbiont", 100)):
            g.call("bindActor", actorId=aid, hostKey=f"reef/{aid}", kind=kind, capabilities=["witness"])
            g.call("addNeed", actorId=aid, needId="charge", level=chg)
            g.call("enrollActor", actorId=aid, home="ridge")
        g.call("registerActor", actorId="operator")

        pre_sess = g.call("executionStatus")["sessionId"]
        g.call("setExecutor", sessionId=pre_sess, actorId="drone/alpha", executor="host", revision=1, batch=0, turns=0)
        g.call("recordSocial", eventId="p-alpha", tick=0, actorId="drone/alpha", kind="personality",
               personality={"honesty": 15, "selfInterest": 85, "loyalty": 15, "caution": 20})
        g.call("recordSocial", eventId="p-beta", tick=0, actorId="drone/beta", kind="personality",
               personality={"honesty": 85, "selfInterest": 40, "loyalty": 75, "caution": 60})
        g.call("recordSocial", eventId="p-gamma", tick=0, actorId="symbiont/gamma", kind="personality",
               personality={"honesty": 95, "selfInterest": 20, "loyalty": 85, "caution": 70})
        g.call("recordSocial", eventId="see-gamma", tick=0, actorId="symbiont/gamma", kind="see",
               subject="vent-south", predicate="state", value="cool", until=10)

        page = g.call("advanceAutonomy", batch=1, until=0, budget=16, sessionId=pre_sess)
        step = next(e["step"] for e in page["events"] if e["actorId"] == "drone/alpha" and e["kind"] == "act")
        pending_token, pending_handle = step["token"], 101
        assert handles.resolve_callback(pending_handle, "drone/alpha") == "ok"
        g1_sha = _durable_save(g)

    shutil.copyfile(live_sim, g1_sim)
    handles.unload_zone()
    handles.reload_zone({101: "drone/beta", 205: "drone/alpha", 206: "symbiont/gamma"})
    stale_check = handles.resolve_callback(pending_handle, "drone/alpha")
    assert stale_check.startswith("stale_handle:101:drone/beta"), stale_check

    with GameConnection(cfg, live_sim, dotnet, expected_sha256=g1_sha) as raw:
        g = TimedConnection(raw, latencies)
        sess = g.call("executionStatus")["sessionId"]
        g.call("advanceAutonomy", batch=2, until=1, budget=16, sessionId=sess)
        g.call("recordSocial", eventId="see-alpha-s", tick=1, actorId="drone/alpha", kind="see",
               subject="vent-south", predicate="state", value="hot", until=10)
        page3 = g.call("advanceAutonomy", batch=3, until=2, budget=16, sessionId=sess)
        assert any(e["actorId"] == "drone/alpha" and e["kind"] == "awaiting" and e["step"]["token"] == pending_token for e in page3["events"]), page3

        recycled_actor = handles.resolve_actor(101)
        err_sess = _expect_reject(lambda: g.call("respondExecution", sessionId=pre_sess, actorId="drone/alpha", revision=1, token=pending_token, success=True), "session")
        err_owner = _expect_reject(lambda: g.call("respondExecution", sessionId=sess, actorId=recycled_actor, revision=1, token=pending_token, success=True), "ownership")
        assert _stock_pair(g, "vent-north") == (3, 1) and _charge(g, "drone/alpha") == 10 and _charge(g, "drone/beta") == 100

        active_actor = handles.resolve_actor(205)
        assert handles.resolve_callback(205, active_actor) == "ok"
        done = g.call("respondExecution", sessionId=sess, actorId=active_actor, revision=1, token=pending_token, success=True)
        assert done["kind"] == "completed" and _stock_pair(g, "vent-north") == (2, 0) and _charge(g, active_actor) == 80

        g.call("recordSocial", eventId="see-alpha-n", tick=2, actorId="drone/alpha", kind="see",
               subject="vent-north", predicate="status", value="active", until=10)
        g.call("recordSocial", eventId="lie-alpha", tick=2, actorId="drone/alpha", kind="lie",
               other="drone/beta", subject="vent-north", predicate="status", value="dormant", until=10)
        g.call("recordSocial", eventId="tell-gamma", tick=2, actorId="symbiont/gamma", kind="tell",
               other="drone/beta", reference="see-gamma")
        v_lie, v_err = g.call("socialVeracity", eventId="lie-alpha"), g.call("socialVeracity", eventId="tell-gamma")
        assert v_lie["classification"] == "deliberateLie" and v_lie["motive"] == "habitual", v_lie
        assert v_err["classification"] == "honestError" and v_err["knownValue"] == "hot", v_err

        g.call("advanceAutonomy", batch=4, until=3, budget=16, sessionId=sess)
        _expect_reject(lambda: g.call("recordSocial", eventId="exp-early", tick=3, actorId="drone/beta", kind="expose", other="drone/alpha", reference="lie-alpha"), "contradicting evidence")
        g.call("recordSocial", eventId="see-beta-n", tick=3, actorId="drone/beta", kind="see",
               subject="vent-north", predicate="status", value="active", until=10)
        g.call("recordSocial", eventId="exp-beta", tick=3, actorId="drone/beta", kind="expose",
               other="drone/alpha", reference="lie-alpha")
        assert g.call("socialVeracity", eventId="lie-alpha")["exposed"]
        deception_after_expose = g.call("prepareReply", query={"actorId": "drone/alpha", "listenerId": "drone/beta", "asOfTick": 3, "question": "vent north", "basis": "deception"})
        assert not deception_after_expose["options"], deception_after_expose
        g.call("observe", eventId="obs-vent", tick=3, text="Vent north is active.", witnesses=["drone/beta"])

        bad_turn = g.call("prepareReply", query={"actorId": "drone/beta", "listenerId": "operator", "asOfTick": 3, "question": "vent north"})
        bad_res = g.call("resolveReply", turn=bad_turn["turn"], response='{"choice":99}')
        assert bad_res["status"] == "fallback" and bad_res["reason"] == "invalid-choice" and bad_res["text"] == "I don't know.", bad_res
        _expect_reject(lambda: g.call("resolveReply", turn=bad_turn["turn"], response='{"choice":1}'), "different response")

        s_turn = g.call("prepareReply", presentation="spoken", query={"actorId": "drone/beta", "listenerId": "operator", "asOfTick": 3, "question": "vent north"})
        rev = g.call("resolveReply", turn=s_turn["turn"], response='{"choice":1,"line":"Lava erupted out of nowhere."}')
        assert rev["status"] == "needs-review"
        hall = g.call("confirmReply", turn=s_turn["turn"], response='{"supported":false,"quote":""}')
        assert hall["veracity"] == "rejectedHallucination" and hall["text"] == "I don't know."

        f_turn = g.call("prepareReply", query={"actorId": "drone/beta", "listenerId": "operator", "asOfTick": 3, "question": "vent north"})
        obs_choice = next((o["choice"] for o in f_turn["options"] if o["account"]["id"] == "obs-vent"), None)
        assert obs_choice is not None, f_turn
        f_res = g.call("resolveReply", turn=f_turn["turn"], response=json.dumps({"choice": obs_choice}))
        assert f_res["status"] == "account" and f_res["citation"]["id"] == "obs-vent", f_res
        g2_sha = _durable_save(g)

    shutil.copyfile(live_sim, g2_sim)
    g2_bytes = g2_sim.read_bytes()
    mismatch_err = _expect_reject(lambda: GameConnection(cfg, g2_sim, dotnet, expected_sha256=g1_sha), "generation")
    assert g2_sim.read_bytes() == g2_bytes
    corrupt_sim = work_dir / "reef-corrupt.sim"
    corrupt_sim.write_bytes(g2_bytes[:-1] + bytes([g2_bytes[-1] ^ 1]))
    corrupt_err = _expect_reject(lambda: GameConnection(cfg, corrupt_sim, dotnet, expected_sha256=g2_sha), "checksum")

    with GameConnection(cfg, g1_sim, dotnet, expected_sha256=g1_sha) as raw:
        g = TimedConnection(raw, latencies)
        assert _stock_pair(g, "vent-north") == (3, 1) and _charge(g, "drone/alpha") == 10 and _charge(g, "drone/beta") == 100
        assert g.call("recall", actorId="drone/beta") == [] and g.call("recall", actorId="drone/alpha") == []
        sa = g.call("socialStatus", actorId="drone/alpha")
        sb = g.call("socialStatus", actorId="drone/beta")
        sg = g.call("socialStatus", actorId="symbiont/gamma")
        assert not sa.get("deceptions") and not sa["reports"] and not sa["beliefs"]
        assert not sb["reports"] and not sb["relationships"]
        assert [(b["subject"], b["value"]) for b in sg["beliefs"]] == [("vent-south", "cool")]
        _expect_reject(lambda: g.call("socialVeracity", eventId="lie-alpha"), "Unknown social event")
        _expect_reject(lambda: g.call("socialVeracity", eventId="tell-gamma"), "Unknown social event")

    ordered = sorted(latencies)
    pct = lambda p: round(ordered[math.ceil(p * len(ordered)) - 1], 3)
    return {
        "clientFile": str(Path(client_mod.__file__).resolve()),
        "cliFile": str(Path(client_mod.CLI).resolve()),
        "g1Sha256": g1_sha,
        "g2Sha256": g2_sha,
        "staleHandle": stale_check,
        "exposureBlockedDeception": not deception_after_expose["options"],
        "veracity": {"lie": v_lie["classification"], "motive": v_lie["motive"], "error": v_err["classification"], "hallucination": hall["veracity"]},
        "disproofs": {"mismatchError": mismatch_err, "corruptError": corrupt_err, "staleEngineErrors": [err_sess, err_owner], "rewindVerified": True},
        "latencyMs": {"count": len(ordered), "p50": pct(0.50), "p95": pct(0.95), "p99": pct(0.99), "max": round(ordered[-1], 3)},
    }
