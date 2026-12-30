"""Audited external need deltas, threshold/help wake, priority updates, and opt-in br2 compaction."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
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
    compaction: dict | None = None,
    extra: dict | None = None,
) -> tuple[Path, Path]:
    manifest: dict = {
        "version": 1,
        "judgment": "exact",
        "world": world or name,
        "provides": provides if provides is not None else ["actorIds", "opportunities", "actionOutcomes"],
        "enable": enable if enable is not None else ["identity", "behavior"],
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
        time.sleep(0.005)
    raise TimeoutError("Timed out polling saveStatus")


def test_capabilities_and_zero_overhead_parity(root: Path, dotnet: str, GameConnection) -> None:
    mods = json.loads(_cli(root, dotnet, "modules").stdout)
    beh = {m["id"]: m for m in mods["modules"]}["behavior"]
    assert beh.get("needDeltaVersion") == 1, beh
    assert "reportNeedDelta" in beh["operations"], beh

    caps = mods.get("capabilities", {})
    assert caps.get("needDelta") == {"module": "behavior", "version": 1}, caps

    ok_cfg, _ = _cfg(root, "cap-nd-ok", extra={"requiresCapabilities": {"needDelta": 1}})
    assert json.loads(_cli(root, dotnet, "check-config", str(ok_cfg)).stdout)["ready"] is True

    bad_mode, _ = _cfg(root, "bad-nd-mode", encoding="br1", compaction={"retainNeedDeltas": 10})
    assert _cli(root, dotnet, "check-config", str(bad_mode), check=False).returncode != 0

    for bad_val in (-1, 65537):
        bad_range, _ = _cfg(root, f"bad-nd-{bad_val}", encoding="br2", compaction={"retainNeedDeltas": bad_val})
        res = _cli(root, dotnet, "check-config", str(bad_range), check=False)
        assert res.returncode != 0 and "0..65536" in res.stdout, res

    # Zero-overhead parity on plain and br2 when reportNeedDelta / retainNeedDeltas are omitted
    plain_cfg, plain_slot = _cfg(root, "nd-parity-plain")
    with GameConnection(plain_cfg, plain_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("addNeed", actorId="a1", needId="energy", level=50)
        g.call("save")
    plain_json = json.loads(plain_slot.read_bytes()[len(PLAIN_HEADER) + 32:].decode("utf-8"))
    assert "needDeltas" not in plain_json["behavior"], plain_json["behavior"]
    assert "compactedNeedDeltas" not in plain_json["behavior"], plain_json["behavior"]

    br2_cfg, br2_slot = _cfg(
        root, "nd-parity-br2",
        encoding="br2",
        compaction={"retainObservations": 16, "retainTransfers": 16, "retainUses": 16},
    )
    with GameConnection(br2_cfg, br2_slot, dotnet=dotnet) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("addNeed", actorId="a1", needId="energy", level=50)
        g.call("save")
        ep = g.call("sessionStats")["epoch"]
        assert "foldedNeedDeltas" not in ep, ep


def test_need_delta_semantics_replay_and_controls(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "nd-core", world="nd-core-w",
        enable=["identity", "behavior", "network"],
    )
    world = "nd-core-w"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for actor in ("a1", "a2", "trader", "deceased", "retired"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("defineNeed", needId="warmth", capacity=80, decay=1)
        g.call("addNeed", actorId="a1", needId="energy", level=80)
        g.call("addNeed", actorId="a2", needId="energy", level=40)
        g.call("addNeed", actorId="trader", needId="energy", level=50)
        g.call("addNeed", actorId="deceased", needId="energy", level=50)
        g.call("addNeed", actorId="retired", needId="energy", level=50)
        g.call("setupAutonomy", sites=[{"siteId": "s0", "neighbors": [], "targets": []}], execution="host")
        g.call("enrollActor", actorId="retired", home="s0")

        g.call("beginDeltaFeed", capacity=32)
        assert g.call("reportNeedDelta", world=world, eventId="nd-1", actorId="a1", needId="energy",
                      delta=50, tick=0, source="meal", reason="shared stew") == {"applied": True}
        assert g.call("behaviorStatus", actorId="a1")["levels"][0]["level"] == 100

        deltas = g.call("pollDeltas", sinceCursor=0, limit=16)["entries"]
        nd_entries = [d for d in deltas if d["kind"] == "needDelta"]
        assert len(nd_entries) == 1
        assert nd_entries[0]["category"] == "behavior"
        assert nd_entries[0]["eventId"] == "nd-1"
        assert nd_entries[0]["actorId"] == "a1"
        assert nd_entries[0]["subjectId"] == "energy"
        assert nd_entries[0]["referenceId"] == "meal"
        assert nd_entries[0]["amount"] == 50

        # Exact replay returns applied=False without emitting duplicate delta
        assert g.call("reportNeedDelta", world=world, eventId="nd-1", actorId="a1", needId="energy",
                      delta=50, tick=0, source="meal", reason="shared stew") == {"applied": False}
        assert g.call("pollDeltas", sinceCursor=deltas[-1]["cursor"], limit=16)["entries"] == []

        # Negative clamping
        assert g.call("reportNeedDelta", world=world, eventId="nd-2", actorId="a1", needId="energy",
                      delta=-100, tick=0, source="storm", reason="chill") == {"applied": True}
        assert g.call("behaviorStatus", actorId="a1")["levels"][0]["level"] == 0

        # Conflicting payload for applied eventId throws
        denied(g, "reportNeedDelta", world=world, eventId="nd-1", actorId="a1", needId="energy",
               delta=49, tick=0, source="meal", reason="shared stew")

        # Retired actor: pre-retire delta replays idempotently; new delta or conflict fails
        assert g.call("reportNeedDelta", world=world, eventId="nd-ret", actorId="retired", needId="energy",
                      delta=-10, tick=0, source="host", reason="injury") == {"applied": True}
        assert g.call("retireActor", world=world, eventId="ret-1", actorId="retired",
                      identityRevision=1, revision=0, tick=0, reason="departed")["applied"]
        assert g.call("reportNeedDelta", world=world, eventId="nd-ret", actorId="retired", needId="energy",
                      delta=-10, tick=0, source="host", reason="injury") == {"applied": False}
        denied(g, "reportNeedDelta", world=world, eventId="nd-ret-new", actorId="retired", needId="energy",
               delta=10, tick=0, source="host", reason="after retire")
        denied(g, "reportNeedDelta", world=world, eventId="nd-ret", actorId="retired", needId="energy",
               delta=-20, tick=0, source="host", reason="injury")

        # Deceased actor via recordLifecycle death
        assert g.call("recordLifecycle", eventId="lc-arr", tick=0, actorId="deceased", kind="arrive")["applied"]
        assert g.call("reportNeedDelta", world=world, eventId="nd-die", actorId="deceased", needId="energy",
                      delta=10, tick=0, source="host", reason="aid") == {"applied": True}
        assert g.call("recordLifecycle", eventId="lc-die", tick=0, actorId="deceased", kind="death", reason="illness")["applied"]
        assert g.call("reportNeedDelta", world=world, eventId="nd-die", actorId="deceased", needId="energy",
                      delta=10, tick=0, source="host", reason="aid") == {"applied": False}
        denied(g, "reportNeedDelta", world=world, eventId="nd-die-2", actorId="deceased", needId="energy",
               delta=10, tick=0, source="host", reason="posthumous")

        # In-transit actor via dispatchCaravan
        g.call("defineSettlement", eventId="s-a", tick=0, siteId="alpha", kind="settlement")
        g.call("defineSettlement", eventId="s-b", tick=0, siteId="beta", kind="settlement")
        g.call("defineRoute", eventId="rt-ab", tick=0, routeId="r-ab", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=2, travelTicks=4)
        g.call("dispatchCaravan", eventId="c-1", tick=0, caravanId="car-1", routeId="r-ab",
               fromSiteId="alpha", toSiteId="beta", leaderId="trader")
        denied(g, "reportNeedDelta", world=world, eventId="nd-transit", actorId="trader", needId="energy",
               delta=-5, tick=0, source="host", reason="transit")

        # Input boundary negative controls
        denied(g, "reportNeedDelta", world="wrong", eventId="b1", actorId="a2", needId="energy", delta=5, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b2", actorId="missing", needId="energy", delta=5, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b3", actorId="a2", needId="missing", delta=5, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b4", actorId="a2", needId="warmth", delta=5, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b5", actorId="a2", needId="energy", delta=0, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b6", actorId="a2", needId="energy", delta=101, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b7", actorId="a2", needId="energy", delta=-101, tick=0, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b8", actorId="a2", needId="energy", delta=5, tick=1, source="h", reason="r")
        denied(g, "reportNeedDelta", world=world, eventId="b9", actorId="a2", needId="energy", delta=5, tick=0, source="h", reason="  ")
        denied(g, "reportNeedDelta", world=world, eventId="b10", actorId="a2", needId="energy", delta=5, tick=0, source="h", reason="r" * 257)

        fk = g.call("forkSession", readOnly=True)
        denied(g, "forkCall", forkId=fk["forkId"], op="reportNeedDelta",
               data={"world": world, "eventId": "f1", "actorId": "a2", "needId": "energy", "delta": 5, "tick": 0, "source": "h", "reason": "r"})
        g.call("closeFork", forkId=fk["forkId"])

        g.call("save")

    # Plain checkpoint reopen preserves replay/conflict guards; tamper rejected on connect
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        assert g.call("reportNeedDelta", world=world, eventId="nd-1", actorId="a1", needId="energy",
                      delta=50, tick=0, source="meal", reason="shared stew") == {"applied": False}
        denied(g, "reportNeedDelta", world=world, eventId="nd-1", actorId="a1", needId="energy",
               delta=40, tick=0, source="meal", reason="shared stew")

    raw = slot.read_bytes()
    doc = json.loads(raw[len(PLAIN_HEADER) + 32:].decode("utf-8"))
    for idx, mut in enumerate([
        lambda d: d["behavior"]["needDeltas"][0].__setitem__("delta", 0),
        lambda d: d["behavior"]["needDeltas"][0].__setitem__("tick", 999),
        lambda d: d["behavior"]["needDeltas"][0].__setitem__("world", "evil"),
    ]):
        bad = json.loads(json.dumps(doc))
        mut(bad)
        payload = json.dumps(bad, separators=(",", ":")).encode("utf-8")
        digest = hashlib.sha256(payload).digest()
        bad_slot = root / f"bad-plain-nd-{idx}.sim"
        bad_slot.write_bytes(PLAIN_HEADER + digest + payload)
        res = subprocess.run([dotnet, str(root / "SocietySim.Cli.dll"), "connect", str(cfg), str(bad_slot), digest.hex()],
                             input="", text=True, capture_output=True, timeout=30, check=False)
        assert res.returncode != 0 and '"ready":true' not in res.stdout, res


def test_autonomy_wake_help_step_and_br2_compaction(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "nd-auto", world="nd-auto-w", encoding="br2",
        compaction={"retainObservations": 16, "retainTransfers": 16, "retainUses": 16, "retainNeedDeltas": 15},
    )
    world = "nd-auto-w"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for actor in ("sleeper", "relief", "helper", "listener"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("defineNeed", needId="hydration", capacity=100, decay=0)
        g.call("defineResource", resourceId="ration", capacity=20)
        g.call("defineAction", actionId="dine", resourceId="ration", version=1, duration=3, units=1,
               effects=[{"needId": "energy", "delta": 40}, {"needId": "hydration", "delta": -15}])
        g.call("supplyTarget", targetId="pantry", resourceId="ration", units=10, revision=1)

        for actor, e in (("sleeper", 90), ("relief", 90), ("helper", 85), ("listener", 95)):
            g.call("addNeed", actorId=actor, needId="energy", level=e)
            g.call("addNeed", actorId=actor, needId="hydration", level=85)

        g.call("setupAutonomy", sites=[{"siteId": "hall", "neighbors": [], "targets": ["pantry"]}], execution="host")
        g.call("enrollActor", actorId="sleeper", home="hall", threshold=75, importance=0)
        g.call("enrollActor", actorId="relief", home="hall", threshold=75, importance=0)
        g.call("enrollActor", actorId="helper", home="hall", threshold=50, importance=0)
        g.call("enrollActor", actorId="listener", home="hall", threshold=50, importance=0)

        g.call("setHelpPolicy", actorId="helper", revision=1, tick=0, until=200, needId="energy", below=80,
               delay=1, outcome="share", contacts=[{"actorId": "listener", "outcome": "share", "permitted": True}])

        # Advance to tick 2: everyone settles initial turn and sleeps (>2)
        g.call("advanceAutonomy", until=2, budget=16, batch=1)
        st_sleep = g.call("autonomyStatus", actorId="sleeper")["actor"]
        assert st_sleep["due"] == 16 and g.call("behaviorStatus", targetId="pantry")["stock"]["units"] == 10

        # wake=False lowers level below threshold and boosts priority without waking early
        assert g.call("reportNeedDelta", world=world, eventId="slp-no-wake", actorId="sleeper", needId="energy",
                      delta=-30, tick=2, source="weather", reason="draft", wake=False) == {"applied": True}
        after_nw = g.call("autonomyStatus", actorId="sleeper")["actor"]
        assert after_nw["due"] == 16 and after_nw["priority"] > st_sleep["priority"]

        # Default wake omitted (=True) triggers immediate wake at current tick 2
        assert g.call("reportNeedDelta", world=world, eventId="slp-wake", actorId="sleeper", needId="energy",
                      delta=-5, tick=2, source="weather", reason="freeze") == {"applied": True}
        assert g.call("autonomyStatus", actorId="sleeper")["actor"]["due"] == 2

        # HelpPolicy below=80 (> threshold=50): draining helper from 83 -> 74 wakes helper even above threshold=50
        assert g.call("reportNeedDelta", world=world, eventId="hlp-drain", actorId="helper", needId="energy",
                      delta=-9, tick=2, source="chore", reason="fatigue") == {"applied": True}
        assert g.call("autonomyStatus", actorId="helper")["actor"]["due"] == 2

        # Advance tick 2: sleeper starts 'dine' (host Step due=5, hydration=20 -> needs >=15); helper triggers help episode!
        adv2 = g.call("advanceAutonomy", until=2, budget=16, batch=2)
        assert adv2["tick"] == 2
        hlp_mind = g.call("autonomyStatus", actorId="helper")["actor"]
        assert hlp_mind["help"]["state"] in ("watching", "delivered"), hlp_mind["help"]
        # External positive delta >= below=80 immediately resolves active help episode
        assert g.call("reportNeedDelta", world=world, eventId="hlp-relief", actorId="helper", needId="energy",
                      delta=15, tick=2, source="aid", reason="tonic") == {"applied": True}
        assert g.call("autonomyStatus", actorId="helper")["actor"]["help"]["state"] == "resolved"

        # Sleeper has active pending Step token; drain hydration by -75 (85 -> 10 < 15 cost!) while keeping Step intact
        step_tok = g.call("autonomyStatus", actorId="sleeper")["actor"]["step"]["token"]
        assert g.call("reportNeedDelta", world=world, eventId="hyd-drain", actorId="sleeper", needId="hydration",
                      delta=-75, tick=2, source="heat", reason="dehydrated") == {"applied": True}
        assert g.call("autonomyStatus", actorId="sleeper")["actor"]["step"]["token"] == step_tok

        # Replay of slp-wake after Save/Advance later (let's advance clock to 5 first)
        g.call("advanceAutonomy", until=5, budget=16, batch=3)
        assert g.call("reportNeedDelta", world=world, eventId="slp-wake", actorId="sleeper", needId="energy",
                      delta=-5, tick=2, source="weather", reason="freeze") == {"applied": False}

        # At tick 5, sleeper hydration is 10 (< 15 cost) -> respondAutonomy(success=True) fails; decline succeeds & frees bin!
        denied(g, "respondAutonomy", actorId="sleeper", token=step_tok, success=True)
        ev_dec = g.call("respondAutonomy", actorId="sleeper", token=step_tok, success=False)
        assert ev_dec["kind"] == "declined"
        units_before_relief = g.call("behaviorStatus", targetId="pantry")["stock"]["units"]
        assert units_before_relief == 10

        # Relief actor drained below threshold at tick 5 and immediately fed above threshold -> does NOT eat from pantry!
        assert g.call("reportNeedDelta", world=world, eventId="rel-drain", actorId="relief", needId="energy",
                      delta=-30, tick=5, source="work", reason="sprint") == {"applied": True}
        assert g.call("reportNeedDelta", world=world, eventId="rel-feed", actorId="relief", needId="energy",
                      delta=35, tick=5, source="host", reason="supper") == {"applied": True}
        assert g.call("reportNeedDelta", world=world, eventId="slp-feed", actorId="sleeper", needId="energy",
                      delta=35, tick=5, source="host", reason="supper") == {"applied": True}
        g.call("advanceAutonomy", until=6, budget=16, batch=4)
        assert g.call("behaviorStatus", targetId="pantry")["stock"]["units"] == 10

        # Fold 120 need deltas across 2 br2 epochs (retainNeedDeltas = 15)
        for i in range(113):
            assert g.call("reportNeedDelta", world=world, eventId=f"fold-{i}", actorId="relief", needId="energy",
                          delta=-1 if i % 2 == 0 else 1, tick=6, source="loop", reason="churn") == {"applied": True}
        # Total applied so far: slp-no-wake, slp-wake, hlp-drain, hlp-relief, hyd-drain, rel-drain, rel-feed, slp-feed (8) + 113 = 121 -> retain 15 => 106 folded!
        sha1 = _durable(g)
        ep1 = g.call("sessionStats")["epoch"]
        assert ep1["foldedNeedDeltas"] == 106 and ep1["sequence"] == 1, ep1

    with GameConnection(cfg, slot, dotnet=dotnet, expected_sha256=sha1) as g:
        for i in range(113, 123):
            assert g.call("reportNeedDelta", world=world, eventId=f"fold-{i}", actorId="relief", needId="energy",
                          delta=-1 if i % 2 == 0 else 1, tick=6, source="loop", reason="churn2") == {"applied": True}
        sha2 = _durable(g)
        ep2 = g.call("sessionStats")["epoch"]
        assert ep2["foldedNeedDeltas"] == 116 and ep2["sequence"] == 2, ep2

    with GameConnection(cfg, slot, dotnet=dotnet, expected_sha256=sha2) as g:
        # Folded idempotent replay & conflict enforcement after restart
        assert g.call("reportNeedDelta", world=world, eventId="fold-0", actorId="relief", needId="energy",
                      delta=-1, tick=6, source="loop", reason="churn") == {"applied": False}
        assert g.call("reportNeedDelta", world=world, eventId="fold-115", actorId="relief", needId="energy",
                      delta=1, tick=6, source="loop", reason="churn2") == {"applied": False}
        denied(g, "reportNeedDelta", world=world, eventId="fold-0", actorId="relief", needId="energy",
               delta=-2, tick=6, source="loop", reason="churn")

    # C# probe verifying exact retained count == 15 and br2 tamper rejection
    probe = root / "need-delta-probe"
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

var inspect = JsonNode.Parse(jsonText)!.AsObject();
if (inspect["behavior"]!["needDeltas"]!.AsArray().Count != 15)
    throw new Exception("Expected 15 retained needDeltas.");
if (inspect["behavior"]!["compactedNeedDeltas"]!["foldedCount"]!.GetValue<int>() != 116)
    throw new Exception("Expected compactedNeedDeltas.foldedCount == 116.");

var cases = new (string Name, Action<JsonObject> Mutate, bool AsPlain)[]
{
    ("bad-folded-count", o => o["epoch"]!["foldedNeedDeltas"] = 115, false),
    ("bad-folded-hash", o => o["behavior"]!["compactedNeedDeltas"]!["foldedHashes"]!["fold-0"] = "zzzz", false),
    ("plain-with-compacted", o => o.Remove("epoch"), true),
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
    string outPath = Path.Combine(args[1], $"tamper-nd-{c.Name}.sim");
    using (var fs = File.Create(outPath)) { fs.Write(hdr); fs.Write(digest); fs.Write(payload); }
    var m = new HostManifest(1, "nd-auto-w", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
    {
        CheckpointEncoding = c.AsPlain ? null : "br2",
        Compaction = c.AsPlain ? null : new(16, 16, 16) { RetainNeedDeltas = 15 }
    };
    try
    {
        EngineSession.OpenVerified(m, outPath, Convert.ToHexStringLower(digest));
        throw new Exception($"Tampered checkpoint {c.Name} was accepted!");
    }
    catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
    {
        Console.WriteLine($"PASS rejected tampered need-delta checkpoint {c.Name}: {ex.Message}");
    }
}
""", encoding="utf-8")
    (probe / "Probe.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>{root / 'SocietySim.dll'}</HintPath></Reference></ItemGroup></Project>""", encoding="utf-8")
    subprocess.run([dotnet, "build", str(probe / "Probe.csproj"), "-c", "Release", "--disable-build-servers", "-m:1", "-p:NuGetAudit=false"],
                   check=True, cwd=probe, timeout=180)
    subprocess.run([dotnet, "run", "--no-build", "--project", str(probe / "Probe.csproj"), "-c", "Release", "--", str(slot), str(root)],
                   check=True, cwd=probe, timeout=120)


def test_sim_mode_drain_withdrawn_help_and_tightened_wake(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(root, "nd-sim", world="nd-sim-w")
    world = "nd-sim-w"
    with GameConnection(cfg, slot, dotnet=dotnet) as g:
        for actor in ("s1", "slp", "goal_help"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=[])
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("defineNeed", needId="hydration", capacity=100, decay=0)
        g.call("defineResource", resourceId="food", capacity=20)
        g.call("defineResource", resourceId="water", capacity=20)
        g.call("defineAction", actionId="dine", resourceId="food", version=1, duration=2, units=1,
               effects=[{"needId": "energy", "delta": 40}, {"needId": "hydration", "delta": -15}])
        g.call("defineAction", actionId="sip", resourceId="water", version=1, duration=1, units=1,
               effects=[{"needId": "hydration", "delta": 30}])
        g.call("supplyTarget", targetId="bin", resourceId="food", units=10, revision=1)
        g.call("supplyTarget", targetId="well", resourceId="water", units=10, revision=1)

        g.call("addNeed", actorId="s1", needId="energy", level=50)
        g.call("addNeed", actorId="s1", needId="hydration", level=85)
        g.call("addNeed", actorId="slp", needId="energy", level=95)
        g.call("addNeed", actorId="slp", needId="hydration", level=100)
        g.call("addNeed", actorId="goal_help", needId="energy", level=85)
        g.call("addNeed", actorId="goal_help", needId="hydration", level=100)

        g.call("setupAutonomy", sites=[{"siteId": "s0", "neighbors": [], "targets": ["bin", "well"]}], execution="sim")
        g.call("enrollActor", actorId="s1", home="s0", threshold=75, importance=0)
        g.call("enrollActor", actorId="slp", home="s0", threshold=75, importance=0)
        g.call("enrollActor", actorId="goal_help", home="s0", threshold=50, importance=0)

        # Withdrawn goal-linked HelpPolicy (LOW 1): deactivate commitment, wake actor at tick 0 -> help withdraws -> later drain < below does NOT wake early
        g.call("setCommitment", actorId="goal_help", goalId="g1", authority="civic", revision=1, actionId="sip",
               start=0, end=50, importance=50)
        g.call("setHelpPolicy", actorId="goal_help", revision=1, tick=0, until=200, needId="energy", below=80,
               delay=1, outcome="share", contacts=[{"actorId": "slp", "outcome": "share", "permitted": True}], goalId="g1")
        g.call("setCommitment", actorId="goal_help", goalId="g1", authority="civic", revision=2, actionId="sip",
               start=0, end=50, importance=50, active=False)

        g.call("advanceAutonomy", until=0, budget=16, batch=1)
        assert g.call("autonomyStatus", actorId="s1")["actor"]["step"]["actionId"] == "dine"
        assert g.call("autonomyStatus", actorId="slp")["actor"]["due"] == 16
        gh_sleep = g.call("autonomyStatus", actorId="goal_help")["actor"]["due"]
        assert gh_sleep > 0, gh_sleep

        # Drain s1 hydration below dine -15 cost while step is in flight (HIGH 1)
        assert g.call("reportNeedDelta", world=world, eventId="sim-hyd-drain", actorId="s1", needId="hydration",
                      delta=-75, tick=0, source="heat", reason="dry", wake=False) == {"applied": True}

        # Advance to tick 1: test LOW 1 (goal_help drain to 75 < 80 yet >= 50 does NOT wake early) & LOW 2 (slp 94 -> 79 >= 75 tightens Due to 6)
        g.call("advanceAutonomy", until=1, budget=16, batch=2)
        assert g.call("reportNeedDelta", world=world, eventId="gh-drain", actorId="goal_help", needId="energy",
                      delta=-9, tick=1, source="work", reason="chore") == {"applied": True}
        assert g.call("autonomyStatus", actorId="goal_help")["actor"]["due"] == gh_sleep
        assert g.call("reportNeedDelta", world=world, eventId="slp-tighten", actorId="slp", needId="energy",
                      delta=-15, tick=1, source="work", reason="fatigue") == {"applied": True}
        assert g.call("autonomyStatus", actorId="slp")["actor"]["due"] == 6

        # Advance to tick 2: s1's dine declines cleanly without crashing or wedging queue; tick 3 recovers via sip
        g.call("advanceAutonomy", until=2, budget=16, batch=3)
        assert g.call("autonomyStatus", actorId="s1")["actor"]["lastResult"]["kind"] == "declined"
        bin_st = g.call("behaviorStatus", targetId="bin")["stock"]
        assert bin_st["units"] == 10 and bin_st["reserved"] == 0
        g.call("advanceAutonomy", until=3, budget=16, batch=4)
        assert g.call("behaviorStatus", targetId="well")["stock"]["units"] == 9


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
        test_need_delta_semantics_replay_and_controls(root, args.dotnet, GameConnection)
        test_autonomy_wake_help_step_and_br2_compaction(root, args.dotnet, GameConnection)
        test_sim_mode_drain_withdrawn_help_and_tightened_wake(root, args.dotnet, GameConnection)
    print("PASS audited external need deltas, threshold/help wake, priority refresh, br2 compaction, and tamper checks")


if __name__ == "__main__":
    main()
