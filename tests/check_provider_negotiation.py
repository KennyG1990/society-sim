"""Capability version negotiation, cyclic dependency preflight rejection, and provider substitution."""
from __future__ import annotations

import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def _check_config(root: Path, manifest: dict) -> tuple[int, dict]:
    cfg = root / "cfg.json"
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    proc = subprocess.run(["dotnet", str(root / "SocietySim.Cli.dll"), "check-config", str(cfg)],
                          capture_output=True, text=True, encoding="utf-8", check=False)
    return proc.returncode, json.loads(proc.stdout)


def run_checks(root: Path, GameConnection) -> None:
    catalog = json.loads(subprocess.check_output(["dotnet", str(root / "SocietySim.Cli.dll"), "modules"], text=True, encoding="utf-8"))
    assert catalog["checkpointEncodings"] == ["br1", "br2"], catalog["checkpointEncodings"]
    caps = catalog["capabilities"]
    for key, mod in (("br2", None), ("epochCompaction", None), ("providerNegotiation", None),
                     ("workdayCommerceBridge", "workday"), ("autonomy", "behavior"), ("deception", "social")):
        assert caps[key].get("module") == mod and caps[key]["version"] >= 1, (key, caps.get(key))

    # 1. Valid capability negotiation + provider substitution
    valid = {
        "version": 1,
        "world": "neg-world",
        "checkpointEncoding": "br2",
        "compaction": {"retainObservations": 12, "retainTransfers": 12, "retainUses": 12},
        "provides": ["actorIds", "opportunities", "actionOutcomes", "incidentReports", "ruleDefinitions"],
        "enable": ["identity", "behavior", "social", "law"],
        "requiresCapabilities": {
            "autonomy": 2,
            "deception": 1,
            "br2": 1,
            "epochCompaction": 1,
            "providerNegotiation": 1,
        },
        "providerBindings": [
            {"capability": "travel", "provider": "host"},
            {"capability": "shifts", "provider": "host"},
            {"capability": "stock", "provider": "host"},
            {"capability": "incidentReports", "provider": "host"},
            {"capability": "dispatch", "provider": "host"},
        ],
    }
    rc, plan = _check_config(root, valid)
    assert rc == 0 and plan["ready"], (rc, plan)
    for slot_name in ("travel", "shifts", "stock", "incidentReports", "dispatch"):
        assert plan["providers"][slot_name] == "host"

    # 2. Invalid capability versions, unknown capabilities, missing capability module, bad compaction bounds
    bad_caps = [
        (valid | {"requiresCapabilities": {"autonomy": 99}}, "incompatibleCapabilityVersion"),
        (valid | {"requiresCapabilities": {"teleportation": 1}}, "unsupportedCapability"),
        (valid | {"requiresCapabilities": {"workdayCommerceBridge": 1}}, "missingCapabilityModule"),
        ({
            "version": 1, "world": "wcb-no-com", "enable": ["economy", "workday"],
            "provides": ["actorIds", "placeIds", "goodIds", "accountIds", "openingBalances"],
            "requiresCapabilities": {"workdayCommerceBridge": 1},
        }, "missingCapabilityModule"),
        (valid | {"checkpointEncoding": "br1", "compaction": {"retainObservations": 4}}, "invalidCompaction"),
    ]
    for manifest, expected_code in bad_caps:
        rc_b, plan_b = _check_config(root, manifest)
        assert rc_b == 2 and not plan_b["ready"] and any(p["code"] == expected_code for p in plan_b["problems"]), (expected_code, plan_b)

    # 3. Cyclic dependency detection (self, 2-node, 3-node, and module-capability cycle)
    cyclic_cases = [
        valid | {"providerBindings": [{"capability": "travel", "provider": "host", "dependsOn": ["travel"]}]},
        valid | {"providerBindings": [
            {"capability": "travel", "provider": "host", "dependsOn": ["shifts"]},
            {"capability": "shifts", "provider": "host", "dependsOn": ["travel"]},
        ]},
        valid | {"providerBindings": [
            {"capability": "travel", "provider": "host", "dependsOn": ["shifts"]},
            {"capability": "shifts", "provider": "host", "dependsOn": ["dispatch"]},
            {"capability": "dispatch", "provider": "host", "dependsOn": ["travel"]},
        ]},
        {
            "version": 1, "world": "cyc-mod", "enable": ["memory"],
            "provides": ["actorIds", "witnesses"],
            "providerBindings": [{"capability": "actorIds", "provider": "host", "dependsOn": ["personalMemory"]}],
        },
    ]
    for manifest in cyclic_cases:
        rc_c, plan_c = _check_config(root, manifest)
        assert rc_c == 2 and not plan_c["ready"] and any(p["code"] == "providerCycle" for p in plan_c["problems"]), plan_c

    # 4. Dual-owner conflict detection on provider substitutions (host vs workday/commerce/witnessReports/police)
    dual_owners = [
        {
            "version": 1, "world": "dual-shifts",
            "enable": ["economy", "workday"],
            "provides": ["actorIds", "placeIds", "goodIds", "accountIds", "openingBalances"],
            "providerBindings": [{"capability": "shifts", "provider": "host"}],
        },
        {
            "version": 1, "world": "dual-stock",
            "enable": ["commerce"],
            "provides": [],
            "providerBindings": [{"capability": "stock", "provider": "host"}],
        },
        {
            "version": 1, "world": "dual-reports",
            "enable": ["memory", "witnessReports"],
            "provides": ["actorIds", "witnesses", "reportIntents"],
            "providerBindings": [{"capability": "incidentReports", "provider": "host"}],
        },
        {
            "version": 1, "world": "dual-dispatch",
            "enable": ["police"],
            "provides": ["incidentReports", "unitIds", "arrivalReceipts", "outcomeReceipts"],
            "providerBindings": [{"capability": "dispatch", "provider": "host"}],
        },
        {
            "version": 1, "world": "dual-shifts-provides",
            "enable": ["economy", "workday"],
            "provides": ["actorIds", "placeIds", "goodIds", "accountIds", "openingBalances", "shifts"],
        },
        {
            "version": 1, "world": "dual-shifts-overwrite",
            "enable": ["economy", "workday"],
            "provides": ["actorIds", "placeIds", "goodIds", "accountIds", "openingBalances", "shifts"],
            "providerBindings": [{"capability": "shifts", "provider": "workday"}],
        },
        {
            "version": 1, "world": "dual-stock-provides",
            "enable": ["commerce"],
            "provides": ["stock"],
        },
        {
            "version": 1, "world": "dual-dispatch-provides",
            "enable": ["police"],
            "provides": ["incidentReports", "unitIds", "arrivalReceipts", "outcomeReceipts", "dispatch"],
        },
    ]
    for manifest in dual_owners:
        rc_d, plan_d = _check_config(root, manifest)
        assert rc_d == 2 and not plan_d["ready"] and any(p["code"] == "ownershipConflict" for p in plan_d["problems"]), plan_d

    # 5. Live configure rejection leaves active session state untouched
    live_cfg = root / "live.json"
    live_cfg.write_text(json.dumps({
        "version": 1, "world": "neg-world", "checkpointEncoding": "br2",
        "enable": ["memory"], "provides": ["actorIds", "witnesses"],
    }), encoding="utf-8")
    with GameConnection(live_cfg, root / "live.sim") as g:
        g.call("registerActor", actorId="may")
        g.call("observe", eventId="ev-1", tick=0, text="intact", witnesses=["may"])
        denied(g, "configure", **cyclic_cases[0])
        denied(g, "configure", **bad_caps[0][0])
        assert g.call("sessionStats")["enabled"] == ["memory"]
        assert [r["eventId"] for r in g.call("recall", actorId="may")] == ["ev-1"]
    print("PASS capability negotiation, preflight cycle rejection, provider substitution and live configure rollback")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_provider_negotiation.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        run_checks(root, GameConnection)
