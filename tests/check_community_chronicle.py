"""Community Chronicle CLI contract, live fixture replay, legacy ResidentClock upgrade, visibility, and tamper guards."""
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
    fixture_path = ROOT / "docs" / "fixtures" / "community-chronicle-v1.json"
    fixture = json.loads(fixture_path.read_text(encoding="utf-8"))

    mod_proc = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), "modules"],
        capture_output=True,
        text=True,
        timeout=30,
        check=True,
    )
    modules_doc = json.loads(mod_proc.stdout)
    assert modules_doc["capabilities"]["communityChronicle"] == fixture["probe"]["capability"], modules_doc

    cfg = root / "fixture-replay.json"
    slot = root / "fixture-replay.sim"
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
        mem = reopened.call("communityMemorials", world="vale-fixture", communityId="north-vale", audience="public")
        assert mem["totalCount"] == 1 and mem["memorials"][0]["actorId"] == "nv-bramble", mem


def test_resident_clock_upgrade_and_isolation(root: Path, dotnet: str, GameConnection) -> None:
    legacy_cfg, slot = _write_cfg(
        root,
        "resident-clock",
        ["identity", "behavior", "memory"],
        ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
    )
    with GameConnection(legacy_cfg, slot, dotnet) as game:
        game.call("bindActor", actorId="ada", hostKey="ada-1", kind="person", displayName="Ada", capabilities=["witness"])
        game.call("defineNeed", needId="rest", capacity=100, decay=1)
        game.call("addNeed", actorId="ada", needId="rest", level=5)
        for op, payload in (
            ("recordCommunityFact", dict(eventId="f1", tick=1, communityId="oak", kind="joinCommunity", actorId="ada")),
            ("communityHistory", dict(world="resident-clock", communityId="oak", audience="public")),
            ("communityFamilies", dict(world="resident-clock", communityId="oak", audience="public")),
            ("communityCensus", dict(world="resident-clock", communityId="oak", audience="public")),
            ("communityMemorials", dict(world="resident-clock", communityId="oak", audience="public")),
        ):
            msg = _denied(game, op, **payload)
            assert "Module 'chronicle' is disabled." in msg, (op, msg)
        game.call("save")

    _, legacy_rest = slot.read_bytes().split(b"\n", 1)
    legacy_img = json.loads(legacy_rest[32:])
    assert "chronicle" not in legacy_img, legacy_img.keys()

    upgraded_manifest = {
        "version": 1,
        "world": "resident-clock",
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "memory", "chronicle"],
        "requiresCapabilities": {"communityChronicle": 1},
    }
    upgraded_cfg = root / "resident-clock-upgraded.json"
    upgraded_cfg.write_text(json.dumps(upgraded_manifest), encoding="utf-8")

    with GameConnection(legacy_cfg, slot, dotnet) as game:
        plan = game.call("configure", **upgraded_manifest)
        assert plan["ready"] and "chronicle" in plan["enabled"], plan
        game.call("recordCommunityFact", eventId="seed-ada", tick=2, communityId="oak", kind="joinCommunity",
                  actorId="ada", stage="adult", occupation="miller", outcome="seed")
        game.call("recordCommunityFact", eventId="death-ada", tick=9, communityId="oak", kind="death",
                  actorId="ada", outcome="confirmed", evidenceIds=["cert-ada"])
        game.call("save")

    _, up_rest = slot.read_bytes().split(b"\n", 1)
    up_sha = hashlib.sha256(up_rest[32:]).hexdigest()
    with GameConnection(upgraded_cfg, slot, dotnet, expected_sha256=up_sha) as game:
        mem = game.call("communityMemorials", world="resident-clock", communityId="oak", audience="public")
        assert mem["memorials"][0]["displayName"] == "Ada" and mem["memorials"][0]["lastRoles"] == ["miller"], mem


def test_epistemic_boundaries_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _write_cfg(
        root,
        "boundary",
        ["identity", "memory", "social", "chronicle"],
        ["actorIds", "witnesses"],
        requires_capabilities={"communityChronicle": 1},
    )
    with GameConnection(cfg, slot, dotnet) as game:
        for aid, name in [("w1", "Wren"), ("v1", "Wren"), ("hid", "Leaf"), ("ext", "Viewer")]:
            game.call("bindActor", actorId=aid, hostKey=aid, kind="person", displayName=name, capabilities=["witness"])
        game.call("recordCommunityFact", eventId="j-w1", tick=1, communityId="east", kind="joinCommunity",
                  actorId="w1", stage="adult", outcome="seed")
        game.call("recordCommunityFact", eventId="j-v1", tick=1, communityId="west", kind="joinCommunity",
                  actorId="v1", stage="adult", outcome="seed")
        game.call("observe", eventId="obs-priv", tick=2, text="Private sighting", witnesses=["w1"])
        game.call("recordSocial", eventId="pers-ext", actorId="ext", tick=2, kind="personality",
                  personality={"honesty": 20, "selfInterest": 80, "loyalty": 20, "caution": 90})
        game.call("recordSocial", eventId="lie-ext", actorId="ext", tick=2, kind="lie",
                  other="v1", subject="bridge", predicate="state", value="fallen")
        game.call("recordCommunityFact", eventId="j-hid", tick=3, communityId="east", kind="joinCommunity",
                  actorId="hid", stage="infant", outcome="birth", visibility="witnessed",
                  witnesses=["w1"], evidenceIds=["obs-priv"])
        game.call("recordCommunityFact", eventId="acc-pub", tick=4, communityId="east", kind="accomplishment",
                  actorId="w1", targetId="orchard", summary="Planted orchard.", visibility="public",
                  evidenceIds=["doc-orchard", "obs-priv", "lie-ext"])

        pub_fam = game.call("communityFamilies", world="boundary", communityId="east", audience="public")
        assert [m["actorId"] for m in pub_fam["members"]] == ["w1"], pub_fam
        pub_cen = game.call("communityCensus", world="boundary", communityId="east", audience="public")
        assert pub_cen["reconciled"] and pub_cen["closing"] == 1 and pub_cen["births"] == 0, pub_cen
        pub_hist = game.call("communityHistory", world="boundary", communityId="east", audience="public")
        assert pub_hist["items"][-1]["evidenceIds"] == ["doc-orchard"], pub_hist

        # Grant then revoke chronicler access; revoked cursor and backdated snapshot must deny immediately.
        game.call("recordCommunityFact", eventId="grant", tick=5, communityId="east", kind="setAccess",
                  actorId="ext", authorized=True)
        page1 = game.call("communityHistory", world="boundary", communityId="east", audience="authorized",
                          viewerId="ext", limit=1)
        assert page1["authorized"] and page1["nextCursor"], page1
        game.call("recordCommunityFact", eventId="revoke", tick=6, communityId="east", kind="setAccess",
                  actorId="ext", authorized=False)
        revoked = game.call("communityHistory", world="boundary", communityId="east", audience="authorized",
                            viewerId="ext", cursor=page1["nextCursor"], limit=1)
        assert not revoked["authorized"] and revoked["deniedReason"] == "unauthorized_viewer", revoked
        backdated = game.call("communityHistory", world="boundary", communityId="east", audience="authorized",
                              viewerId="ext", asOfTick=4)
        assert not backdated["authorized"] and backdated["deniedReason"] == "unauthorized_viewer", backdated
        game.call("save")

    # Tamper checks against serialized checkpoint.
    _, raw_rest = slot.read_bytes().split(b"\n", 1)
    base_img = json.loads(raw_rest[32:])

    bad_actor_img = json.loads(json.dumps(base_img))
    bad_actor_img["chronicle"]["community"]["facts"].append(
        dict(eventId="bad-actor", tick=7, communityId="east", kind="event", actorId="nobody",
             summary="Tampered", salience=50, visibility="public")
    )
    bad_leave_img = json.loads(json.dumps(base_img))
    bad_leave_img["chronicle"]["community"]["facts"].append(
        dict(eventId="bad-leave", tick=7, communityId="east", kind="leaveCommunity", actorId="v1", outcome="dismissal")
    )
    extra_field_img = json.loads(json.dumps(base_img))
    extra_field_img["chronicle"]["community"]["unexpected"] = True

    for label, mutated in [("unknown-actor", bad_actor_img), ("forged-leave", bad_leave_img), ("extra-field", extra_field_img)]:
        blob, sha_hex = _seal_plain_payload(mutated)
        t_slot = root / f"tamper-{label}.sim"
        t_slot.write_bytes(blob)
        _rejected_open(root, dotnet, cfg, t_slot, sha_hex, label)

    corrupt_bytes = bytearray(slot.read_bytes())
    corrupt_bytes[-1] ^= 0xFF
    corrupt_slot = root / "corrupt-bytes.sim"
    corrupt_slot.write_bytes(corrupt_bytes)
    _rejected_open(root, dotnet, cfg, corrupt_slot, hashlib.sha256(b"bad").hexdigest(), "corrupt-tail")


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
        test_resident_clock_upgrade_and_isolation(root, args.dotnet, GameConnection)
        test_epistemic_boundaries_and_tamper(root, args.dotnet, GameConnection)
    print("PASS community-chronicle: CLI probe, fixture replay, ResidentClock upgrade, epistemic visibility, and tamper checks")


if __name__ == "__main__":
    main()
