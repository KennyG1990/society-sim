"""Epoch compaction (br2): Host/1 -> br2, size savings, folded duplicate/conflict guards, conservation, and crash recovery."""
from __future__ import annotations

import base64
import hashlib
import json
import random
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from zipfile import ZipFile

from check_social import denied

EPOCH_HEADER = b"SocietySim.Host/E\n"
COMPACT_HEADER = b"SocietySim.Host/B\n"


def _durable(g) -> str:
    ticket = g.call("beginSave")["ticket"]
    deadline = time.monotonic() + 20.0
    while time.monotonic() < deadline:
        st = g.call("saveStatus", ticket=ticket)
        if st["state"] != "writing":
            assert st["state"] == "durable", st
            return st["payloadSha256"]
        time.sleep(0.005)
    raise TimeoutError("Timed out polling saveStatus")


def _rejected_connect(root: Path, cfg: Path, slot: Path, expected: str | None = None, substr: str | None = None) -> bytes:
    before = slot.read_bytes()
    args = ["dotnet", str(root / "SocietySim.Cli.dll"), "connect", str(cfg), str(slot)]
    if expected:
        args.append(expected)
    res = subprocess.run(args, input="", text=True, capture_output=True, timeout=20, check=False)
    assert res.returncode != 0 and '"ready":true' not in res.stdout, res
    if substr:
        assert substr.lower() in (res.stdout + res.stderr).lower(), res
    assert slot.read_bytes() == before
    return before


def test_migration_folding_and_guards(root: Path, GameConnection) -> None:
    modules = ["identity", "memory", "retrieval", "witnessReports", "law", "economy", "workday", "commerce"]
    provides = ["actorIds", "witnesses", "reportIntents", "ruleDefinitions", "accountIds", "openingBalances", "placeIds", "goodIds"]
    plain_cfg = root / "plain.json"
    br1_cfg = root / "br1.json"
    br2_cfg = root / "br2.json"
    plain_m = {"version": 1, "world": "epoch-w", "enable": modules, "provides": provides}
    br1_m = plain_m | {"checkpointEncoding": "br1"}
    br2_m = plain_m | {"checkpointEncoding": "br2", "compaction": {"retainObservations": 8, "retainTransfers": 8, "retainUses": 4}}
    plain_cfg.write_text(json.dumps(plain_m), encoding="utf-8")
    br1_cfg.write_text(json.dumps(br1_m), encoding="utf-8")
    br2_cfg.write_text(json.dumps(br2_m), encoding="utf-8")

    slot = root / "epoch.sim"
    rng = random.Random(101)
    sample_texts: dict[str, str] = {}
    with GameConnection(br1_cfg, slot) as g:
        for actor in ("alice", "bob"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="worker", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=actor, currency="coin", amount=5000)
        g.call("openAccount", account="emp", currency="coin", amount=50000)
        g.call("defineRule", ruleId="alert", kind="leak", description="Check leaks.", fromTick=0, untilTick=1000)
        g.call("observe", eventId="cited-obs", tick=0, text="Major pipe leak at sector 1.", witnesses=["alice"], site="sector1", kind="leak", subject="pipe")
        g.call("reportFromMemory", reportId="rep-1", actorId="alice", eventId="cited-obs")
        g.call("learn", recordId="canon-lore", domain="lore", basis="canon", source="archive", tick=0, text="Keep sector 1 valve dry.", knownTo=["alice"])

        g.call("setupWorkday",
               residents=[{"actor": "alice", "home": "mill", "account": "alice"}],
               routes=[{"id": "r1", "source": "mill", "destination": "shop", "good": "flour", "employer": "emp",
                        "targetStock": 100, "batch": 20, "productionTicks": 1, "travelTicks": 1, "wage": 10, "initialStock": 60}])

        # Seed commerce active escrow + un-settled delivery so compaction leaves escrow intact.
        g.call("trade", eventId="lot-1", kind="stock", actorId="bob", tick=0, site="mill", good="ore", units=5)
        g.call("trade", eventId="off-1", kind="offer", actorId="bob", tick=0, reference="lot-1", price=20, units=5)
        g.call("trade", eventId="buy-1", kind="buy", actorId="emp", tick=0, reference="off-1", other="bob", site="shop", good="ore", units=2, price=20, wage=0, due=10)

        for i in range(180):
            who = "alice" if i % 2 == 0 else "bob"
            txt = base64.b64encode(rng.randbytes(450)).decode("ascii")
            if i == 0:
                sample_texts["obs-0000"] = txt
            g.call("observe", eventId=f"obs-{i:04d}", tick=i + 1, text=txt, witnesses=[who])
        for i in range(80):
            src, dst = ("alice", "bob") if i % 2 == 0 else ("bob", "alice")
            g.call("transfer", eventId=f"xfer-{i:04d}", **{"from": src, "to": dst, "amount": 5})
        for i in range(40):
            g.call("consumeStock", eventId=f"use-{i:04d}", place="shop", good="flour", quantity=1)
        br1_sha = _durable(g)

    br1_size = slot.stat().st_size
    assert slot.read_bytes().startswith(COMPACT_HEADER)

    # Also test opening a plain Host/1 slot under br2!
    plain_slot = root / "plain-migrate.sim"
    with GameConnection(plain_cfg, plain_slot) as g:
        g.call("bindActor", actorId="alice", hostKey="alice", kind="worker", capabilities=["witness"])
        for i in range(20):
            g.call("observe", eventId=f"pobs-{i}", tick=i, text=f"plain {i}", witnesses=["alice"])
        plain_sha = _durable(g)
    with GameConnection(br2_cfg, plain_slot, expected_sha256=plain_sha) as g:
        p_br2_sha = _durable(g)
    assert plain_slot.read_bytes().startswith(EPOCH_HEADER)
    with GameConnection(br2_cfg, plain_slot, expected_sha256=p_br2_sha) as g:
        assert g.call("sessionStats")["epoch"]["foldedObservations"] == 12
        assert len(g.call("recall", actorId="alice", limit=16)) == 8

    # Migrate br1 -> br2 and verify shrink, epoch stats, and protected records.
    with GameConnection(br2_cfg, slot, expected_sha256=br1_sha) as g:
        br2_sha = _durable(g)
        stats = g.call("sessionStats")
        assert stats["epoch"]["encoding"] == "br2" and stats["epoch"]["sequence"] == 1, stats
        assert stats["epoch"]["foldedObservations"] == 164, stats
        assert stats["epoch"]["foldedTransfers"] == 72, stats
        assert stats["epoch"]["foldedUses"] == 36, stats

    br2_bytes = slot.read_bytes()
    assert br2_bytes.startswith(EPOCH_HEADER)
    assert len(br2_bytes) < br1_size, (len(br2_bytes), br1_size)

    # Plain and br1 readers must refuse the br2 epoch file safely.
    _rejected_connect(root, plain_cfg, slot, substr="br2")
    _rejected_connect(root, br1_cfg, slot, substr="br2")
    _rejected_connect(root, br2_cfg, slot, expected=br1_sha, substr="generation")

    with GameConnection(br2_cfg, slot, expected_sha256=br2_sha) as g:
        assert g.call("sessionStats")["epoch"] == {"encoding": "br2", "sequence": 1, "foldedObservations": 164, "foldedTransfers": 72, "foldedUses": 36}
        # Exact balances and active escrow preserved: alice/bob swapped even count (5000 each), emp paid 40 escrow -> 49960.
        assert g.call("balance", accountId="alice")["amount"] == 5000
        assert g.call("balance", accountId="bob")["amount"] == 5000
        assert g.call("balance", accountId="emp")["amount"] == 49960
        assert len(g.call("tradeStatus")["orders"]) == 1
        # Cited observation and durable canon knowledge survived compaction.
        assert g.call("reviewReport", reportId="rep-1")["report"]["witnessEventId"] == "cited-obs"
        assert g.call("readAccount", actorId="alice", asOfTick=200, record={"domain": "memory", "id": "cited-obs"})["citation"]["id"] == "cited-obs"
        assert g.call("readAccount", actorId="alice", asOfTick=200, record={"domain": "lore", "id": "canon-lore"})["citation"]["id"] == "canon-lore"

        # Folded duplicates return applied=False; mutated payloads with folded IDs are rejected!
        assert not g.call("observe", eventId="obs-0000", tick=1, text=sample_texts["obs-0000"], witnesses=["alice"])["applied"]
        denied(g, "observe", eventId="obs-0000", tick=1, text="Tampered text", witnesses=["alice"])
        assert not g.call("transfer", eventId="xfer-0000", **{"from": "alice", "to": "bob", "amount": 5})["applied"]
        denied(g, "transfer", eventId="xfer-0000", **{"from": "alice", "to": "bob", "amount": 6})
        assert not g.call("consumeStock", eventId="use-0000", place="shop", good="flour", quantity=1)["applied"]
        denied(g, "consumeStock", eventId="use-0000", place="shop", good="flour", quantity=2)

        # Save again cleanly -> epoch sequence increments to 2.
        br2_sha2 = _durable(g)
        assert br2_sha2 != br2_sha
        assert g.call("sessionStats")["epoch"]["sequence"] == 2
    print(f"PASS br2 migration: br1={br1_size}B -> br2={len(br2_bytes)}B, folded(164,72,36), protected & duplicate guards")


def test_interrupted_compaction_and_tamper_conservation(root: Path, GameConnection) -> None:
    br1_cfg = root / "kill-br1.json"
    br2_cfg = root / "kill-br2.json"
    base = {"version": 1, "world": "kill-epoch", "enable": ["memory", "economy"], "provides": ["actorIds", "witnesses", "accountIds", "openingBalances"]}
    br1_cfg.write_text(json.dumps(base | {"checkpointEncoding": "br1"}), encoding="utf-8")
    br2_cfg.write_text(json.dumps(base | {"checkpointEncoding": "br2", "compaction": {"retainObservations": 1024, "retainTransfers": 16, "retainUses": 16}}), encoding="utf-8")

    src = root / "kill-src.sim"
    rng = random.Random(404)
    with GameConnection(br1_cfg, src) as g:
        g.call("registerActor", actorId="a")
        g.call("openAccount", account="a", currency="coin", amount=1000)
        g.call("openAccount", account="b", currency="coin", amount=1000)
        for i in range(1536):
            txt = base64.b64encode(rng.randbytes(1536)).decode("ascii")
            g.call("observe", eventId=f"hi-{i}", tick=i, text=txt, witnesses=["a"])
        for i in range(20):
            g.call("transfer", eventId=f"t-{i}", **{"from": "a", "to": "b", "amount": 10})
        first_sha = _durable(g)
    original = src.read_bytes()

    killed_cleanly = False
    for attempt in range(6):
        slot = root / f"compact-attempt-{attempt}.sim"
        slot.write_bytes(original)
        with GameConnection(br2_cfg, slot, expected_sha256=first_sha) as g:
            g.call("observe", eventId="live-marker", tick=2000, text="marker", witnesses=["a"])
            ticket = g.call("beginSave")["ticket"]
            deadline = time.perf_counter() + 15.0
            temps = []
            while True:
                st = g.call("saveStatus", ticket=ticket)
                if st["state"] != "writing":
                    assert st["state"] == "durable", st
                    break
                assert time.perf_counter() < deadline
                temps = list(root.glob(slot.name + ".*.tmp"))
                if temps:
                    try:
                        if temps[0].stat().st_size > len(EPOCH_HEADER) + 32:
                            g.process.kill()
                            assert g.process.wait(timeout=5) != 0
                            break
                    except FileNotFoundError:
                        pass
                time.sleep(0.001)
        if slot.read_bytes() != original:
            assert slot.read_bytes().startswith(EPOCH_HEADER)
            continue
        assert temps and slot.read_bytes() == original
        # What is left has the one name that the next session looks for, and goes then (#595).
        digits = hashlib.sha256(("unfinished " + slot.name.lower()).encode()).hexdigest()[:32]
        assert temps[0].name == f"{slot.name}.{digits}.tmp" and temps[0].exists(), temps
        with GameConnection(br1_cfg, slot, expected_sha256=first_sha) as old_open:
            assert not temps[0].exists()
            assert old_open.call("balance", accountId="a")["amount"] == 800
            denied(old_open, "observe", eventId="hi-0", tick=0, text="changed", witnesses=["a"])
        with GameConnection(br2_cfg, slot, expected_sha256=first_sha) as retry:
            retry.call("observe", eventId="live-marker", tick=2000, text="marker", witnesses=["a"])
            done_sha = _durable(retry)
        assert slot.read_bytes().startswith(EPOCH_HEADER)
        with GameConnection(br2_cfg, slot, expected_sha256=done_sha) as cold:
            assert cold.call("balance", accountId="a")["amount"] == 800
            assert cold.call("sessionStats")["epoch"]["foldedObservations"] == 513
            assert cold.call("recall", actorId="a", limit=16)[-1]["eventId"] == "live-marker"
        killed_cleanly = True
        break
    assert killed_cleanly, "Missed compaction kill window in all attempts"

    # Disproof: tampered EpochLedger anchored balances breaking per-currency conservation must be rejected on Restore!
    probe = root / "conservation-probe"
    probe.mkdir()
    (probe / "Program.cs").write_text("""
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

byte[] header = "SocietySim.Host/E\\n"u8.ToArray();
byte[] raw = File.ReadAllBytes(args[0]);
byte[] compressed = raw[(header.Length + 32)..];
string jsonText;
using (var ms = new MemoryStream(compressed))
using (var br = new BrotliStream(ms, CompressionMode.Decompress))
using (var sr = new StreamReader(br, Encoding.UTF8))
    jsonText = sr.ReadToEnd();
var node = JsonNode.Parse(jsonText)!.AsObject();
node["economy"]!["compacted"]!["anchoredBalances"]![0]!["amount"] = 999999L;
string tampered = rootNode(node);
static string rootNode(JsonObject o) => o.ToJsonString();
var outMs = new MemoryStream();
outMs.Write(header);
outMs.Write(new byte[32]);
var payloadMs = new MemoryStream();
using (var bw = new BrotliStream(payloadMs, CompressionLevel.Fastest, true))
using (var sw = new StreamWriter(bw, new UTF8Encoding(false)))
    sw.Write(tampered);
byte[] payloadBytes = payloadMs.ToArray();
byte[] digest = SHA256.HashData(payloadBytes);
outMs.Position = header.Length;
outMs.Write(digest);
outMs.Position = header.Length + 32;
outMs.Write(payloadBytes);
string badSlot = Path.Combine(Path.GetDirectoryName(args[0])!, "bad-conservation.sim");
File.WriteAllBytes(badSlot, outMs.ToArray());
var m = new HostManifest(1, "kill-epoch", ["actorIds", "witnesses", "accountIds", "openingBalances"], ["memory", "economy"])
    { CheckpointEncoding = "br2", Compaction = new(16, 16, 16) };
try
{
    EngineSession.OpenVerified(m, badSlot, Convert.ToHexStringLower(digest));
    throw new Exception("Tampered conservation sum was accepted!");
}
catch (InvalidDataException ex) when (ex.Message.Contains("conservation", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("PASS rejected broken epoch conservation: " + ex.Message);
}
""", encoding="utf-8")
    (probe / "Probe.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<ItemGroup><Reference Include="SocietySim"><HintPath>{root / 'SocietySim.dll'}</HintPath></Reference></ItemGroup></Project>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", str(probe / "Probe.csproj"), "-c", "Release", "--disable-build-servers", "-m:1", "-p:NuGetAudit=false"],
                   check=True, cwd=probe, timeout=180)
    subprocess.run(["dotnet", "run", "--no-build", "--project", str(probe / "Probe.csproj"), "-c", "Release", "--", str(slot)],
                   check=True, cwd=probe, timeout=120)
    print("PASS interrupted compaction recovery + exact retry + broken-conservation rejection")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_epoch_compaction.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        test_migration_folding_and_guards(root, GameConnection)
        test_interrupted_compaction_and_tamper_conservation(root, GameConnection)
