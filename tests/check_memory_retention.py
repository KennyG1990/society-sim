"""End-to-end starter & CLI checks for #442 Part 1 weight-aware memory retention & folded summaries."""
from __future__ import annotations

import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import time
from zipfile import ZipFile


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


def check_memory_retention(starter_zip: Path) -> None:
    with TemporaryDirectory(prefix="soc-mem-ret-") as tmp:
        root = Path(tmp)
        with ZipFile(starter_zip) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        try:
            from client import GameConnection
        finally:
            sys.path.pop(0)

        cfg = root / "mem-br2.json"
        cfg.write_text(
            json.dumps(
                {
                    "version": 1,
                    "world": "mem-ret-cli",
                    "provides": ["actorIds", "witnesses"],
                    "enable": ["identity", "memory"],
                    "checkpointEncoding": "br2",
                    "compaction": {"retainObservations": 3, "retainTransfers": 1, "retainUses": 1},
                }
            ),
            encoding="utf-8",
        )
        slot = root / "mem.sim"
        mods = json.loads(
            subprocess.run(
                ["dotnet", str(root / "SocietySim.Cli.dll"), "modules"],
                check=True,
                capture_output=True,
                text=True,
                timeout=30,
            ).stdout
        )
        mem_mod = next(m for m in mods["modules"] if m["id"] == "memory")
        assert mem_mod.get("memoryRetentionVersion") == 1, mem_mod
        assert "setMemoryPolicy" in mem_mod["operations"] and "recallSummaries" in mem_mod["operations"], mem_mod

        with GameConnection(cfg, slot) as g:
            for a in ("ada", "bob"):
                g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            assert g.call("setMemoryPolicy", revision=1, retainWeighty=2, fadePerWindow=10, fadeWindowTicks=10, lifetimeFloorWeight=800, maxRoutineSummaries=8)["applied"]
            assert g.call("observe", eventId="heavy", tick=1, text="Life-defining promise.", witnesses=["ada"], site="plaza", kind="oath", subject="guild", weight=900)["applied"]
            for i in range(25):
                g.call("observe", eventId=f"r-{i:02d}", tick=2 + i, text=f"Routine step {i}.", witnesses=["ada"], site="yard", kind="chore", subject="logs")

            by_w = g.call("recall", actorId="ada", limit=5, orderBy="weight")
            assert by_w[0]["eventId"] == "heavy" and by_w[0]["weight"] == 900 and by_w[0]["effectiveWeight"] == 900, by_w
            rec_at = g.call("recall", actorId="ada", limit=5, orderBy="recent", asOfTick=10)
            assert len(rec_at) == 5 and all(r["tick"] <= 10 and "effectiveWeight" in r for r in rec_at), rec_at
            assert len(g.call("recallSummaries", actorId="ada")) == 0, "Running world must not fold before br2 save"
            digest = _durable(g)

        with GameConnection(cfg, slot, expected_sha256=digest) as g:
            # 1 heavy + 3 recent (r-22..r-24); remaining 22 (r-00..r-21) folded into routine summary!
            recalled = g.call("recall", actorId="ada", limit=10, orderBy="weight")
            ids = [r["eventId"] for r in recalled]
            assert ids[0] == "heavy" and set(ids[1:]) == {"r-22", "r-23", "r-24"}, ids

            sums = g.call("recallSummaries", actorId="ada")
            assert len(sums) == 1 and sums[0]["count"] == 22 and sums[0]["firstTick"] == 2 and sums[0]["lastTick"] == 23 and sums[0]["latestText"] == "Routine step 21.", sums
            assert g.call("recallSummaries", actorId="ada", asOfTick=15) == []
            assert g.call("recallSummaries", actorId="ada", asOfTick=23) == sums
            assert len(g.call("recallSummaries", actorId="ada", subject="logs", kind="chore", limit=1)) == 1
            assert g.call("recallSummaries", actorId="ada", subject="other") == []

            insp = g.call("inspectActor", actorId="ada", view="actor", memoryOrderBy="weight", memoryLimit=6)
            assert insp["epistemic"]["memories"][0]["eventId"] == "heavy", insp["epistemic"]["memories"]
            assert len(insp["epistemic"]["routineSummaries"]) == 1, insp["epistemic"]["routineSummaries"]
            insp_15 = g.call("inspectActor", actorId="ada", view="actor", asOfTick=15, memoryLimit=6)
            assert insp_15["epistemic"]["routineSummaries"] == [], insp_15["epistemic"]
            insp_peer = g.call("inspectActor", actorId="ada", view="actor", observerId="bob", memoryLimit=6)
            assert insp_peer["epistemic"].get("routineSummaries") is None, insp_peer["epistemic"]

            sha_after = g.call("exportCheckpoint", path=str(root / "exp1.sim"))["payloadSha256"]
            sha_after2 = g.call("exportCheckpoint", path=str(root / "exp2.sim"))["payloadSha256"]

        with GameConnection(cfg, root / "exp1.sim", expected_sha256=sha_after) as g1, \
             GameConnection(cfg, root / "exp2.sim", expected_sha256=sha_after2) as g2:
            assert g1.call("recall", actorId="ada", limit=10, orderBy="weight") == recalled
            assert g2.call("recall", actorId="ada", limit=10, orderBy="weight") == recalled
            assert g1.call("recallSummaries", actorId="ada") == sums
            assert g2.call("recallSummaries", actorId="ada") == sums
            st1 = g1.call("sessionStats")["epoch"]
            st2 = g2.call("sessionStats")["epoch"]
            assert st1["foldedObservations"] == 22 and st2["foldedObservations"] == 22
            assert st2["sequence"] == st1["sequence"] + 1, (st1, st2)

        # Zero-diff legacy parity check via CLI when setMemoryPolicy is never called.
        plain_cfg = root / "mem-plain.json"
        plain_cfg.write_text(
            json.dumps({"version": 1, "world": "mem-legacy", "provides": ["actorIds", "witnesses"], "enable": ["memory"]}),
            encoding="utf-8",
        )
        p_slot = root / "plain.sim"
        with GameConnection(plain_cfg, p_slot) as gp:
            gp.call("registerActor", actorId="ada")
            gp.call("observe", eventId="o1", tick=1, text="Plain note.", witnesses=["ada"])
            rec = gp.call("recall", actorId="ada", limit=4)
            assert "weight" not in rec[0] and "effectiveWeight" not in rec[0], rec
            assert gp.call("recallSummaries", actorId="ada") == []
            gp.call("save")

    print("PASS: check_memory_retention (#442 Part 1 weighty recall, br2 summaries, inspectActor, idempotent export, and zero-diff legacy CLI).")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: check_memory_retention.py <starter.zip>")
    check_memory_retention(Path(sys.argv[1]))
