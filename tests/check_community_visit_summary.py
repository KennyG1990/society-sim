"""Community Visit Summary CLI contract, live fixture replay, compaction truncation, rewind, and tamper guards."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

PLAIN_HEADER = b"SocietySim.Host/1\n"
ROOT = Path(__file__).resolve().parents[1]


def _write_cfg(
    root: Path,
    name: str,
    enable: list[str],
    provides: list[str],
    *,
    encoding: str | None = None,
    compaction: dict | None = None,
    requires_capabilities: dict[str, int] | None = None,
) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
    if requires_capabilities:
        manifest["requiresCapabilities"] = requires_capabilities
    cfg_path.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg_path, cfg_path.with_suffix(".sim")


def _seal_plain_payload(payload_obj: dict) -> tuple[bytes, str]:
    payload = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    digest = hashlib.sha256(payload).digest()
    return PLAIN_HEADER + digest + payload, digest.hex()


def _rejected_open(root: Path, dotnet: str, cfg: Path, slot: Path, expected_sha: str, label: str) -> None:
    res = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "connect", str(cfg), str(slot), expected_sha],
        input="",
        text=True,
        capture_output=True,
        timeout=30,
        check=False,
    )
    assert res.returncode != 0 and '"ready":true' not in res.stdout, f"{label} unexpectedly opened: {res.stdout}"


def _denied(game, op: str, **data) -> str:
    try:
        game.call(op, **data)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with {data}")


def test_probe_and_fixture_replay(root: Path, dotnet: str, GameConnection) -> None:
    fixture_path = ROOT / "docs" / "fixtures" / "community-visit-summary-v1.json"
    fixture = json.loads(fixture_path.read_text(encoding="utf-8"))

    mod_proc = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "modules"],
        capture_output=True,
        text=True,
        timeout=30,
        check=True,
    )
    modules_doc = json.loads(mod_proc.stdout)
    assert modules_doc["capabilities"]["communityVisitSummary"] == fixture["probe"]["capability"], modules_doc

    cfg = root / "visit-fixture.json"
    slot = root / "visit-fixture.sim"
    cfg.write_text(json.dumps(fixture["manifest"]), encoding="utf-8")

    with GameConnection(cfg, slot, dotnet) as game:
        for step in fixture["steps"]:
            op = step["op"]
            data = step["data"]
            if step["ok"]:
                actual = game.call(op, **data)
                assert actual == step["response"], f"Mismatch on step '{step['label']}': {actual!r} != {step['response']!r}"
            else:
                err = _denied(game, op, **data)
                assert err == step["error"], f"Error mismatch on step '{step['label']}': {err!r} != {step['error']!r}"
        game.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    sha = hashlib.sha256(rest[32:]).hexdigest()
    with GameConnection(cfg, slot, dotnet, expected_sha256=sha) as reopened:
        again = reopened.call("communityVisitSummary", world="visit-fixture", communityId="north",
                              audience="authorized", viewerId="ada",
                              cursor=fixture["finalCursor"])
        assert again["authorized"] and again["unchanged"] and not again["historyGap"] and again["totalItems"] == 0, again


def test_truncation_rewind_revocation_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _write_cfg(
        root,
        "visit-br2",
        ["identity", "memory", "social", "diplomacy", "chronicle"],
        ["actorIds", "witnesses"],
        encoding="br2",
        compaction={"retainObservations": 8, "retainCommunityFacts": 2},
        requires_capabilities={"communityChronicle": 1, "communityVisitSummary": 1},
    )
    early_slot = root / "visit-br2-early.sim"

    with GameConnection(cfg, slot, dotnet) as game:
        game.call("bindActor", actorId="w1", hostKey="w1", kind="person", displayName="Wren", capabilities=["witness"])
        game.call("bindActor", actorId="w2", hostKey="w2", kind="person", displayName="Reed", capabilities=["witness"])
        game.call("recordCommunityFact", eventId="j-w1", tick=1, communityId="port", kind="joinCommunity",
                  actorId="w1", stage="adult", occupation="fisher", outcome="seed")
        game.call("recordCommunityFact", eventId="j-w2", tick=1, communityId="port", kind="joinCommunity",
                  actorId="w2", stage="adult", outcome="seed")
        game.call("recordCommunityFact", eventId="ev-1", tick=2, communityId="port", kind="event",
                  actorId="w1", targetId="pier", outcome="repaired")
        v1 = game.call("communityVisitSummary", world="visit-br2", communityId="port", audience="authorized", viewerId="w1")
        assert v1["authorized"] and not v1["historyGap"] and v1["totalItems"] == 3, v1
        old_cursor = v1["nextCursor"]
        game.call("save")

    shutil.copyfile(slot, early_slot)

    with GameConnection(cfg, slot, dotnet) as game:
        game.call("recordCommunityFact", eventId="ev-2", tick=3, communityId="port", kind="workOutcome",
                  actorId="w1", targetId="net", outcome="mended")
        game.call("recordCommunityFact", eventId="ev-3", tick=4, communityId="port", kind="defenseOutcome",
                  actorId="w1", targetId="watch", outcome="held", visibility="witnessed", witnesses=["w1"])
        game.call("recordCommunityFact", eventId="ev-4", tick=5, communityId="port", kind="constructionComplete",
                  actorId="w2", targetId="beacon", outcome="completed")
        game.call("recordCommunityFact", eventId="ev-5", tick=6, communityId="port", kind="event",
                  actorId="w2", targetId="beacon", outcome="lit", evidenceIds=["ev-3"])
        game.call("save")

    with GameConnection(cfg, slot, dotnet) as reopened:
        # Compacted save keeps structural j-w1/j-w2 and last 2 foldable facts, reporting truncated_retention cleanly.
        trunc = reopened.call("communityVisitSummary", world="visit-br2", communityId="port",
                              audience="authorized", viewerId="w1", cursor=old_cursor)
        assert trunc["historyGap"] and trunc["gapReason"] == "truncated_retention" and trunc["retainedFromTick"] == 4, trunc
        assert [i["eventId"] for i in trunc["items"]] == ["ev-4", "ev-5"], trunc["items"]
        assert trunc["populationNet"]["reconciled"] and trunc["populationNet"]["closingPopulation"] == 2, trunc
        # Protected folded evidence ev-3 must not leak to w2.
        w2_view = reopened.call("communityVisitSummary", world="visit-br2", communityId="port",
                                audience="authorized", viewerId="w2")
        ev5 = next(i for i in w2_view["items"] if i["eventId"] == "ev-5")
        assert ev5["evidenceIds"] == [], ev5

        # Conflicting replay against folded EventId rejects cleanly; identical replay returns applied: false.
        dup = reopened.call("recordCommunityFact", eventId="ev-1", tick=2, communityId="port", kind="event",
                            actorId="w1", targetId="pier", outcome="repaired")
        assert dup == {"applied": False}, dup
        msg = _denied(reopened, "recordCommunityFact", eventId="ev-1", tick=2, communityId="port", kind="event",
                      actorId="w1", targetId="pier", outcome="destroyed")
        assert "already identifies a different record" in msg, msg

    # Rewind to early_slot (pre-ev-2) detects rewound_or_diverged cleanly against post-truncation cursor.
    later_cursor = trunc["nextCursor"]
    with GameConnection(cfg, early_slot, dotnet) as rewound:
        rw = rewound.call("communityVisitSummary", world="visit-br2", communityId="port",
                          audience="authorized", viewerId="w1", cursor=later_cursor)
        assert rw["historyGap"] and rw["gapReason"] == "rewound_or_diverged" and rw["rewoundFromTick"] == 6, rw
        assert [i["eventId"] for i in rw["items"]] == ["j-w1", "j-w2", "ev-1"], rw["items"]

    # Plain checkpoint tamper checks for compacted metadata.
    plain_cfg, plain_slot = _write_cfg(
        root,
        "visit-tamper",
        ["identity", "chronicle"],
        ["actorIds"],
        requires_capabilities={"communityChronicle": 1, "communityVisitSummary": 1},
    )
    with GameConnection(plain_cfg, plain_slot, dotnet) as game:
        game.call("bindActor", actorId="a1", hostKey="a1", kind="person", displayName="A1")
        game.call("recordCommunityFact", eventId="j1", tick=1, communityId="hub", kind="joinCommunity",
                  actorId="a1", outcome="seed")
        game.call("save")

    _, rest = plain_slot.read_bytes().split(b"\n", 1)
    base_img = json.loads(rest[32:])
    bad_cmp = json.loads(json.dumps(base_img))
    bad_cmp["chronicle"]["community"]["compacted"] = {
        "foldedCount": 1,
        "foldedThroughTick": 1,
        "foldedHashes": {"bogus-id": "0" * 64},
        "byCommunity": {"other": {"foldedCount": 2, "foldedThroughTick": 1}},
    }
    blob, sha_hex = _seal_plain_payload(bad_cmp)
    t_slot = root / "tamper-cmp.sim"
    t_slot.write_bytes(blob)
    _rejected_open(root, dotnet, plain_cfg, t_slot, sha_hex, "bad-compacted-counts")


def test_resident_clock_upgrade(root: Path, dotnet: str, GameConnection) -> None:
    legacy_cfg, slot = _write_cfg(
        root,
        "rc-visit",
        ["identity", "behavior", "memory"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
    )
    with GameConnection(legacy_cfg, slot, dotnet) as game:
        game.call("bindActor", actorId="ada", hostKey="ada", kind="person", displayName="Ada", capabilities=["witness"])
        err = _denied(game, "communityVisitSummary", world="rc-visit", communityId="oak", audience="public")
        assert "Module 'chronicle' is disabled." in err, err
        game.call("save")

    up_manifest = {
        "version": 1,
        "world": "rc-visit",
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "memory", "chronicle"],
        "requiresCapabilities": {"communityChronicle": 1, "communityVisitSummary": 1},
    }
    with GameConnection(legacy_cfg, slot, dotnet) as game:
        plan = game.call("configure", **up_manifest)
        assert plan["ready"] and "chronicle" in plan["enabled"], plan
        game.call("recordCommunityFact", eventId="j-ada", tick=2, communityId="oak", kind="joinCommunity",
                  actorId="ada", outcome="seed")
        res = game.call("communityVisitSummary", world="rc-visit", communityId="oak", audience="authorized", viewerId="ada")
        assert res["authorized"] and res["totalItems"] == 1 and res["items"][0]["eventId"] == "j-ada", res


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
        test_probe_and_fixture_replay(root, args.dotnet, GameConnection)
        test_truncation_rewind_revocation_and_tamper(root, args.dotnet, GameConnection)
        test_resident_clock_upgrade(root, args.dotnet, GameConnection)
    print("PASS community-visit-summary: CLI probe, fixture replay, tied ticks, two readers, revocation, br2 truncation, rewind, ResidentClock upgrade, and tamper checks")


if __name__ == "__main__":
    main()
