"""Causal chronicle DAG, epistemic POV isolation, deception boundary, br2 pinning, and tamper guards."""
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


def denied(game, op, **fields):
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _write_cfg(root: Path, name: str, enable: list[str], provides: list[str], encoding: str | None = None,
               compaction: dict | None = None) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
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
    assert res.returncode != 0 and '"ready":true' not in res.stdout, f"{label} unexpectedly succeeded: {res.stdout}"


def test_pov_isolation_hearsay_and_deception(root: Path, GameConnection) -> None:
    cfg, slot = _write_cfg(
        root,
        "chronicle-pov",
        ["identity", "memory", "social", "chronicle"],
        ["actorIds", "witnesses"],
    )
    with GameConnection(cfg, slot) as g:
        for actor in ("alice", "carol", "relay", "liar", "bystander"):
            assert g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=["witness"])["applied"]

        # Alice saw obs-bridge and obs-closure, NOT middle obs-shortage.
        assert g.call("observe", eventId="obs-bridge", tick=1, text="North bridge collapsed.",
                      witnesses=["alice"], site="bridge", kind="collapse", subject="bridge")["applied"]
        assert g.call("observe", eventId="obs-closure", tick=4, text="Bakery closed due to shortage.",
                      witnesses=["alice"], site="bakery", kind="closure", subject="bakery")["applied"]
        # Carol observed grain shortage via social observation.
        assert g.call("recordSocial", eventId="soc-shortage", actorId="carol", tick=2, kind="see",
                      subject="market", predicate="grain", value="empty")["applied"]

        c1 = dict(entryId="c-bridge", tick=1, kind="collapse", salience=90, summary="Bridge collapsed.",
                  site="bridge", actors=["alice"], evidenceIds=["obs-bridge"], witnesses=["alice"], visibility="witnessed")
        assert g.call("recordChronicle", **c1)["applied"]
        assert not g.call("recordChronicle", **c1)["applied"]

        assert g.call("recordChronicle", entryId="c-shortage", tick=2, kind="shortage", salience=75,
                      summary="Grain ran short.", site="market", actors=["carol"],
                      causeIds=["c-bridge"], evidenceIds=["soc-shortage"], witnesses=["carol"],
                      visibility="witnessed")["applied"]
        assert g.call("recordChronicle", entryId="c-closure", tick=4, kind="closure", salience=85,
                      summary="Bakery closed.", site="bakery", actors=["alice", "carol"],
                      causeIds=["c-shortage"], evidenceIds=["obs-closure"], witnesses=["alice"],
                      visibility="witnessed")["applied"]
        # Replaying with different array ordering resolves identically as idempotent no-op.
        assert not g.call("recordChronicle", entryId="c-closure", tick=4, kind="closure", salience=85,
                          summary="Bakery closed.", site="bakery", actors=["carol", "alice"],
                          causeIds=["c-shortage"], evidenceIds=["obs-closure"], witnesses=["alice"],
                          visibility="witnessed")["applied"]
        assert g.call("recordChronicle", entryId="c-notice", tick=2, kind="notice", salience=40,
                      summary="Public toll notice.", site="gate", causeIds=["c-bridge"],
                      visibility="public")["applied"]

        # World view sees the entire 3-node causal chain with witnesses and visibility.
        world_exp = g.call("explainChronicle", entryId="c-closure", view="world")
        assert world_exp["found"] and world_exp["view"] == "world"
        assert [n["entryId"] for n in world_exp["nodes"]] == ["c-closure", "c-shortage", "c-bridge"]
        assert world_exp["nodes"][0]["depth"] == 0 and world_exp["nodes"][2]["depth"] == 2
        assert world_exp["nodes"][0]["basis"] == "world"
        assert world_exp["nodes"][1]["witnesses"] == ["carol"]
        assert world_exp["nodes"][1]["visibility"] == "witnessed"
        assert world_exp["edges"] == [
            {"causeId": "c-bridge", "effectId": "c-shortage"},
            {"causeId": "c-shortage", "effectId": "c-closure"},
        ]

        # Actor view for Alice blocks transitive hop across unseen c-shortage and omits hidden count/witnesses.
        alice_pre = g.call("explainChronicle", entryId="c-closure", view="actor", actorId="alice", asOfTick=4)
        assert alice_pre["found"] and [n["entryId"] for n in alice_pre["nodes"]] == ["c-closure"]
        assert alice_pre["edges"] == []
        node0 = alice_pre["nodes"][0]
        assert node0["causeIds"] == [] and node0["basis"] == "witnessed"
        assert "witnesses" not in node0 and "visibility" not in node0

        alice_status = g.call("chronicleStatus", view="actor", actorId="alice", asOfTick=4)
        assert alice_status["totalEntries"] == 3, alice_status  # c-bridge, c-notice (public), c-closure (NOT c-shortage!)
        assert [e["entryId"] for e in alice_status["entries"]] == ["c-bridge", "c-notice", "c-closure"]

        # Unknown and hidden entries are indistinguishable for bystander.
        hidden = g.call("explainChronicle", entryId="c-closure", view="actor", actorId="bystander")
        missing = g.call("explainChronicle", entryId="does-not-exist", view="actor", actorId="bystander")
        assert hidden == {"found": False, "view": "actor", "rootEntryId": "c-closure", "nodes": [], "edges": []}
        assert missing == {"found": False, "view": "actor", "rootEntryId": "does-not-exist", "nodes": [], "edges": []}

        # Public visibility never reveals hidden causal parents.
        byst_pub = g.call("explainChronicle", entryId="c-notice", view="actor", actorId="bystander")
        assert byst_pub["found"] and len(byst_pub["nodes"]) == 1
        assert byst_pub["nodes"][0]["basis"] == "public" and byst_pub["nodes"][0]["causeIds"] == []
        assert byst_pub["edges"] == []

        # Carol tells Alice about soc-shortage at tick=5 -> middle link appears as hearsay and reconnects chain!
        assert g.call("recordSocial", eventId="tell-shortage", actorId="carol", other="alice",
                      tick=5, kind="tell", reference="soc-shortage")["applied"]
        # Historical asOfTick=4 still hides tick=5 hearsay.
        assert [n["entryId"] for n in g.call("explainChronicle", entryId="c-closure", view="actor",
                                             actorId="alice", asOfTick=4)["nodes"]] == ["c-closure"]
        alice_post = g.call("explainChronicle", entryId="c-closure", view="actor", actorId="alice", asOfTick=5)
        assert [n["entryId"] for n in alice_post["nodes"]] == ["c-closure", "c-shortage", "c-bridge"]
        by_id = {n["entryId"]: n for n in alice_post["nodes"]}
        assert by_id["c-shortage"]["basis"] == "hearsay"
        assert by_id["c-bridge"]["basis"] == "witnessed"
        assert len(alice_post["edges"]) == 2

        # Default asOfTick (omitted) preserves non-expiring hearsay (SocialReport.Until == long.MaxValue)!
        alice_default_tick = g.call("explainChronicle", entryId="c-closure", view="actor", actorId="alice")
        assert [n["entryId"] for n in alice_default_tick["nodes"]] == ["c-closure", "c-shortage", "c-bridge"]
        assert {n["entryId"]: n["basis"] for n in alice_default_tick["nodes"]}["c-shortage"] == "hearsay"

        # Expiring social observation & hearsay hides cleanly at until=10. Without asOfTick it is tick 5 now, so it still counts (#581).
        assert g.call("recordSocial", eventId="soc-exp", actorId="carol", tick=5, kind="see",
                      subject="dock", predicate="boat", value="gone", until=10)["applied"]
        assert g.call("recordSocial", eventId="tell-exp", actorId="carol", other="alice",
                      tick=5, kind="tell", reference="soc-exp", until=10)["applied"]
        assert g.call("recordChronicle", entryId="c-exp", tick=5, kind="dockNotice", salience=55,
                      summary="Temporary dock report.", evidenceIds=["soc-exp"], witnesses=["carol"],
                      visibility="witnessed")["applied"]
        assert g.call("explainChronicle", entryId="c-exp", view="actor", actorId="alice", asOfTick=9)["nodes"][0]["basis"] == "hearsay"
        assert not g.call("explainChronicle", entryId="c-exp", view="actor", actorId="alice", asOfTick=10)["found"]
        assert g.call("explainChronicle", entryId="c-exp", view="actor", actorId="alice")["nodes"][0]["basis"] == "hearsay"

        # Withdrawing & relaying retraction hides the hearsay link again (both at tick=7 and omitted asOfTick).
        assert g.call("recordSocial", eventId="wd-shortage", actorId="carol", tick=6,
                      kind="withdraw", reference="soc-shortage")["applied"]
        assert g.call("recordSocial", eventId="tell-wd", actorId="carol", other="alice",
                      tick=7, kind="tell", reference="wd-shortage")["applied"]
        alice_after_wd = g.call("explainChronicle", entryId="c-closure", view="actor", actorId="alice", asOfTick=7)
        assert [n["entryId"] for n in alice_after_wd["nodes"]] == ["c-closure"]
        alice_wd_status = g.call("chronicleStatus", view="actor", actorId="alice")
        assert {e["entryId"] for e in alice_wd_status["entries"]} == {"c-bridge", "c-notice", "c-closure", "c-exp"}
        assert alice_wd_status["totalEntries"] == 4
        alice_later = g.call("chronicleStatus", view="actor", actorId="alice", asOfTick=10)
        assert [e["entryId"] for e in alice_later["entries"]] == ["c-bridge", "c-notice", "c-closure"]

        # Deliberate deception isolation (direct AND relayed Receipt): unexposed lie never grants hearsay visibility.
        assert g.call("recordSocial", eventId="p-liar", actorId="liar", tick=8, kind="personality",
                      personality=dict(honesty=15, selfInterest=85, loyalty=15, caution=20))["applied"]
        assert g.call("recordSocial", eventId="lie-stock", actorId="liar", other="relay", tick=8,
                      kind="lie", subject="mill", predicate="flour", value="spoiled", until=10)["applied"]
        assert g.call("recordSocial", eventId="tell-relay-lie", actorId="relay", other="alice", tick=8,
                      kind="tell", reference="lie-stock")["applied"]
        assert g.call("recordChronicle", entryId="c-lie", tick=8, kind="deception", salience=70,
                      summary="Liar claimed flour spoiled.", actors=["liar", "alice"],
                      evidenceIds=["lie-stock"], witnesses=["liar"], visibility="witnessed")["applied"]
        assert g.call("recordChronicle", entryId="c-lie-relayed", tick=8, kind="deception", salience=70,
                      summary="Relayed spoiled flour deception.", actors=["liar", "relay", "alice"],
                      evidenceIds=["tell-relay-lie"], witnesses=["liar"], visibility="witnessed")["applied"]

        assert not g.call("explainChronicle", entryId="c-lie", view="actor", actorId="alice", asOfTick=8)["found"]
        assert not g.call("explainChronicle", entryId="c-lie-relayed", view="actor", actorId="alice", asOfTick=8)["found"]
        assert not g.call("explainChronicle", entryId="c-lie-relayed", view="actor", actorId="alice")["found"]
        assert not g.call("explainChronicle", entryId="c-lie", view="actor", actorId="bystander", asOfTick=8)["found"]
        assert g.call("chronicleStatus", view="actor", actorId="alice")["totalEntries"] == 4  # Unexposed deception excluded! The dock report still counts until 10.
        liar_view = g.call("explainChronicle", entryId="c-lie", view="actor", actorId="liar", asOfTick=8)
        assert liar_view["found"] and liar_view["nodes"][0]["basis"] == "witnessed"

        # Alice exposes lie-stock at tick=9 -> Alice gains witnessed visibility on both Origin & Receipt even after until=10; bystander stays excluded.
        assert g.call("recordSocial", eventId="alice-truth", actorId="alice", tick=9, kind="see",
                      subject="mill", predicate="flour", value="fresh")["applied"]
        assert g.call("recordSocial", eventId="exp-stock", actorId="alice", other="liar", tick=9,
                      kind="expose", reference="lie-stock")["applied"]
        assert g.call("recordChronicle", entryId="c-exposed", tick=9, kind="exposure", salience=80,
                      summary="Alice exposed spoiled flour lie.", actors=["alice", "liar"],
                      causeIds=["c-lie"], evidenceIds=["exp-stock"], witnesses=["alice", "bystander"],
                      visibility="witnessed")["applied"]

        assert not g.call("explainChronicle", entryId="c-lie", view="actor", actorId="alice", asOfTick=8)["found"]
        alice_exp_chain = g.call("explainChronicle", entryId="c-exposed", view="actor", actorId="alice", asOfTick=9)
        assert [n["entryId"] for n in alice_exp_chain["nodes"]] == ["c-exposed", "c-lie"]
        assert alice_exp_chain["nodes"][1]["basis"] == "witnessed"
        assert g.call("explainChronicle", entryId="c-lie-relayed", view="actor", actorId="alice", asOfTick=10)["nodes"][0]["basis"] == "witnessed"
        assert g.call("explainChronicle", entryId="c-lie-relayed", view="actor", actorId="alice")["nodes"][0]["basis"] == "witnessed"
        byst_exp_chain = g.call("explainChronicle", entryId="c-exposed", view="actor", actorId="bystander", asOfTick=9)
        assert [n["entryId"] for n in byst_exp_chain["nodes"]] == ["c-exposed"]
        assert byst_exp_chain["nodes"][0]["causeIds"] == []
        # Historical asOfTick=4 hides later exposed events in chronicleStatus.
        assert g.call("chronicleStatus", view="actor", actorId="alice", asOfTick=4)["totalEntries"] == 3
        assert g.call("chronicleStatus", view="actor", actorId="alice")["totalEntries"] == 7
        assert g.call("chronicleStatus", view="actor", actorId="alice", asOfTick=10)["totalEntries"] == 6

        # Depth limits & query filters
        d0 = g.call("explainChronicle", entryId="c-closure", view="world", maxDepth=0)
        assert [n["entryId"] for n in d0["nodes"]] == ["c-closure"] and d0["edges"] == []
        filtered = g.call("chronicleStatus", view="world", site="bridge", minSalience=80, limit=1)
        assert filtered["totalEntries"] == 1 and filtered["entries"][0]["entryId"] == "c-bridge"


def test_negative_boundaries(root: Path, GameConnection) -> None:
    cfg, slot = _write_cfg(root, "chronicle-neg", ["identity", "memory", "chronicle"], ["actorIds", "witnesses"])
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="may", hostKey="may", kind="person", capabilities=["witness"])
        g.call("recordChronicle", entryId="root-e", tick=10, kind="event", salience=50,
               summary="Root event.", actors=["may"], witnesses=["may"])

        denied(g, "recordChronicle", entryId="self-e", tick=10, kind="event", salience=50,
               summary="Self cycle.", causeIds=["self-e"])
        denied(g, "recordChronicle", entryId="miss-e", tick=10, kind="event", salience=50,
               summary="Missing parent.", causeIds=["nope"])
        denied(g, "recordChronicle", entryId="back-e", tick=9, kind="event", salience=50,
               summary="Child older than parent.", causeIds=["root-e"])
        denied(g, "recordChronicle", entryId="root-e", tick=10, kind="event", salience=51,
               summary="Root event.", actors=["may"], witnesses=["may"])
        denied(g, "recordChronicle", entryId="dup-arr", tick=10, kind="event", salience=50,
               summary="Dup array.", actors=["may", "may"])
        denied(g, "recordChronicle", entryId="bad-sal0", tick=10, kind="event", salience=0, summary="Zero.")
        denied(g, "recordChronicle", entryId="bad-sal101", tick=10, kind="event", salience=101, summary="Too high.")
        denied(g, "recordChronicle", entryId="bad-sum", tick=10, kind="event", salience=50, summary="   ")
        denied(g, "recordChronicle", entryId="long-sum", tick=10, kind="event", salience=50, summary="x" * 513)
        denied(g, "recordChronicle", entryId="bad-vis", tick=10, kind="event", salience=50,
               summary="Bad visibility.", visibility="secret")
        denied(g, "recordChronicle", entryId="unk-actor", tick=10, kind="event", salience=50,
               summary="Unknown actor.", actors=["ghost"])
        denied(g, "recordChronicle", entryId="unk-witness", tick=10, kind="event", salience=50,
               summary="Unknown witness.", witnesses=["ghost"])
        denied(g, "recordChronicle", entryId="neg-tick", tick=-1, kind="event", salience=50, summary="Neg tick.")
        denied(g, "recordChronicle", entryId="many-actors", tick=10, kind="event", salience=50,
               summary="Too many.", actors=[f"a{i}" for i in range(65)])
        denied(g, "explainChronicle", entryId="root-e", view="world", actorId="may")
        denied(g, "explainChronicle", entryId="root-e", view="actor")
        denied(g, "explainChronicle", entryId="root-e", view="global")
        denied(g, "explainChronicle", entryId="root-e", view="world", asOfTick=-1)
        denied(g, "explainChronicle", entryId="root-e", view="world", maxDepth=-1)
        denied(g, "explainChronicle", entryId="root-e", view="world", maxDepth=65)
        denied(g, "chronicleStatus", view="world", limit=0)
        denied(g, "chronicleStatus", view="world", limit=257)
        denied(g, "chronicleStatus", view="world", sinceTick=-1)
        denied(g, "chronicleStatus", view="world", sinceTick=10, untilTick=5)

    # Disabling chronicle rejects chronicle operations while memory-only check enforces witnesses.
    mem_chr_cfg, mem_chr_slot = _write_cfg(root, "mem-chron", ["memory", "chronicle"], ["actorIds", "witnesses"])
    with GameConnection(mem_chr_cfg, mem_chr_slot) as g:
        g.call("registerActor", actorId="reg-only")
        denied(g, "recordChronicle", entryId="unreg-w", tick=1, kind="k", salience=20,
               summary="Unregistered witness.", witnesses=["unreg"])
        assert g.call("recordChronicle", entryId="reg-ok", tick=1, kind="k", salience=20,
                      summary="Registered witness.", witnesses=["reg-only"])["applied"]
        g.call("configure", version=1, world="mem-chron", provides=["actorIds", "witnesses"], enable=["memory"])
        denied(g, "recordChronicle", entryId="disabled-e", tick=2, kind="k", salience=20, summary="Disabled.")
        denied(g, "explainChronicle", entryId="reg-ok", view="world")
        denied(g, "chronicleStatus", view="world")
        g.call("save")
        g.call("configure", version=1, world="mem-chron", provides=["actorIds", "witnesses"], enable=["memory", "chronicle"])
        assert g.call("explainChronicle", entryId="reg-ok", view="world")["found"]


def test_br2_compaction_standalone_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    # Pay-for-what-you-enable: memory-only world omits chronicle completely in checkpoint JSON.
    mem_cfg, mem_slot = _write_cfg(root, "mem-only", ["memory"], ["actorIds", "witnesses"])
    with GameConnection(mem_cfg, mem_slot) as g:
        g.call("registerActor", actorId="may")
        g.call("save")
    _, mem_payload = mem_slot.read_bytes().split(b"\n", 1)
    assert "chronicle" not in json.loads(mem_payload[32:])

    # Standalone chronicle (zero dependencies) + replay idempotency after enabling identity.
    solo_cfg, solo_slot = _write_cfg(root, "solo-chron", ["chronicle"], [])
    solo_entry = dict(entryId="solo-1", tick=1, kind="milestone", salience=50,
                      summary="Standalone chronicle works.", actors=["observer-1"], witnesses=["observer-1"])
    with GameConnection(solo_cfg, solo_slot) as g:
        assert g.call("recordChronicle", **solo_entry)["applied"]
        g.call("save")
    with GameConnection(solo_cfg, solo_slot) as g:
        assert g.call("explainChronicle", entryId="solo-1", view="actor", actorId="observer-1")["found"]
        g.call("configure", version=1, world="solo-chron", provides=["actorIds"], enable=["identity", "chronicle"])
        assert not g.call("recordChronicle", **solo_entry)["applied"]  # Idempotent replay succeeds without unknown-actor error.
        denied(g, "recordChronicle", entryId="solo-2", tick=2, kind="milestone", salience=50,
               summary="New unbound fails.", actors=["observer-1"], witnesses=["observer-1"])

    # br2 compaction pinning (both evidenceIds and entryId-matched observations, active and parked).
    br2_cfg, br2_slot = _write_cfg(
        root,
        "br2-pin",
        ["memory", "chronicle"],
        ["actorIds", "witnesses"],
        encoding="br2",
        compaction={"retainObservations": 1, "retainTransfers": 4, "retainUses": 4},
    )
    with GameConnection(br2_cfg, br2_slot) as g:
        g.call("registerActor", actorId="may")
        g.call("observe", eventId="cited-obs", tick=0, text="Early landmark event.", witnesses=["may"])
        g.call("observe", eventId="entry-linked-obs", tick=0, text="Direct entryId linked event.", witnesses=["may"])
        g.call("recordChronicle", entryId="chron-pin", tick=0, kind="landmark", salience=95,
               summary="Landmark recorded.", evidenceIds=["cited-obs"], visibility="witnessed")
        g.call("recordChronicle", entryId="entry-linked-obs", tick=0, kind="landmark", salience=95,
               summary="EntryId-matched observation.", visibility="witnessed")
        for i in range(1, 13):
            g.call("observe", eventId=f"filler-{i:02d}", tick=i, text=f"Filler {i}", witnesses=["may"])
        # Park chronicle right before compaction save to prove parked chronicle entries STILL pin observations!
        g.call("configure", version=1, world="br2-pin", provides=["actorIds", "witnesses"], enable=["memory"],
               checkpointEncoding="br2", compaction={"retainObservations": 1, "retainTransfers": 4, "retainUses": 4})
        g.call("save")
    _, br2_rest = br2_slot.read_bytes().split(b"\n", 1)
    br2_sha = hashlib.sha256(br2_rest[32:]).hexdigest()
    with GameConnection(br2_cfg, br2_slot, expected_sha256=br2_sha) as g:
        stats = g.call("sessionStats")
        assert stats["epoch"]["foldedObservations"] == 11, stats
        res1 = g.call("explainChronicle", entryId="chron-pin", view="actor", actorId="may")
        assert res1["found"] and res1["nodes"][0]["basis"] == "witnessed" and res1["nodes"][0]["evidenceIds"] == ["cited-obs"]
        res2 = g.call("explainChronicle", entryId="entry-linked-obs", view="actor", actorId="may")
        assert res2["found"] and res2["nodes"][0]["basis"] == "witnessed"

    # Deep reverse-topological causal chain (15,000 nodes) opens cleanly without stack overflow.
    tamper_cfg, tamper_slot = _write_cfg(root, "tamper-chron", ["chronicle"], [])
    with GameConnection(tamper_cfg, tamper_slot) as g:
        g.call("recordChronicle", entryId="seed", tick=1, kind="k", salience=50, summary="Seed.")
        g.call("save")
    _, raw_rest = tamper_slot.read_bytes().split(b"\n", 1)
    base_img = json.loads(raw_rest[32:])

    deep_entries = [
        dict(
            entryId=f"e{i:05d}",
            tick=i,
            kind="k",
            salience=50,
            summary=f"Node {i}",
            causeIds=[f"e{i - 1:05d}"] if i > 0 else [],
        )
        for i in range(14_999, -1, -1)
    ]
    deep_img = json.loads(json.dumps(base_img))
    deep_img["chronicle"] = {"entries": deep_entries}
    deep_blob, deep_sha = _seal_plain_payload(deep_img)
    deep_slot = root / "deep-15k.sim"
    deep_slot.write_bytes(deep_blob)
    with GameConnection(tamper_cfg, deep_slot, expected_sha256=deep_sha) as g:
        assert g.call("chronicleStatus", view="world", limit=1)["totalEntries"] == 15_000

    # Tamper resistance: inject same-tick 2-cycle/3-cycle, future parent, missing parent, invalid salience, missing field, extra JSON field.
    tampered_cases = [
        ("same-tick-cycle", [
            dict(entryId="a", tick=1, kind="k", salience=50, summary="A", causeIds=["b"]),
            dict(entryId="b", tick=1, kind="k", salience=50, summary="B", causeIds=["a"]),
        ]),
        ("three-node-cycle", [
            dict(entryId="a", tick=1, kind="k", salience=50, summary="A", causeIds=["c"]),
            dict(entryId="b", tick=1, kind="k", salience=50, summary="B", causeIds=["a"]),
            dict(entryId="c", tick=1, kind="k", salience=50, summary="C", causeIds=["b"]),
        ]),
        ("future-parent", [
            dict(entryId="p", tick=5, kind="k", salience=50, summary="P"),
            dict(entryId="c", tick=4, kind="k", salience=50, summary="C", causeIds=["p"]),
        ]),
        ("missing-parent", [
            dict(entryId="c", tick=2, kind="k", salience=50, summary="C", causeIds=["ghost"]),
        ]),
        ("invalid-salience", [
            dict(entryId="c", tick=2, kind="k", salience=0, summary="Bad"),
        ]),
        ("missing-salience", [
            dict(entryId="c", tick=2, kind="k", summary="Missing salience"),
        ]),
        ("extra-json-field", [
            dict(entryId="c", tick=2, kind="k", salience=50, summary="Extra field", unexpectedFlag=True),
        ]),
    ]
    empty_cfg, _ = _write_cfg(root, "tamper-chron", [], [])  # Same world ID, chronicle parked!
    for label, entries in tampered_cases:
        mutated = json.loads(json.dumps(base_img))
        mutated["chronicle"] = {"entries": entries}
        blob, sha_hex = _seal_plain_payload(mutated)
        t_slot = root / f"bad-{label}.sim"
        t_slot.write_bytes(blob)
        _rejected_open(root, dotnet, tamper_cfg, t_slot, sha_hex, f"active/{label}")
        _rejected_open(root, dotnet, empty_cfg, t_slot, sha_hex, f"parked/{label}")


def test_guide_example_of_telling_an_entry(root: Path, GameConnection) -> None:
    page = (Path(__file__).resolve().parent.parent / "docs" / "chronicle.md").read_text(encoding="utf-8")
    example = page.split("## Telling an entry", 1)[1].split("```jsonl\n", 1)[1].split("\n```", 1)[0]
    calls = [json.loads(line) for line in example.splitlines()]
    assert [call["op"] for call in calls] == ["recordChronicle", "recordSocial", "chronicleStatus"], calls
    cfg, slot = _write_cfg(root, "told", ["identity", "social", "chronicle"], ["actorIds", "witnesses"])
    with GameConnection(cfg, slot) as game:
        for who in ("ann", "bob"):
            game.call("bindActor", actorId=who, hostKey=who, kind="person", capabilities=["witness"])
        before, written, told, shown = game.call(calls[2]["op"], **calls[2]["data"]), *(game.call(call["op"], **call["data"]) for call in calls)
        assert before["entries"] == [] and written["applied"] and told["applied"], (before, written, told)
        assert [(row["entryId"], row["basis"]) for row in shown["entries"]] == [("fire", "hearsay")], shown
        again = game.call("recordSocial", **{**calls[1]["data"], "eventId": "t2"})
        assert not again["applied"], again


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
        test_pov_isolation_hearsay_and_deception(root, GameConnection)
        test_negative_boundaries(root, GameConnection)
        test_guide_example_of_telling_an_entry(root, GameConnection)
        test_br2_compaction_standalone_and_tamper(root, args.dotnet, GameConnection)
    print("PASS chronicle: DAG causality, strict actor POV, deception/withdraw isolation, br2 pinning, and checkpoint tamper checks")


if __name__ == "__main__":
    main()
