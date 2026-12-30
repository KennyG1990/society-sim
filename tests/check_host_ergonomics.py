"""Host ergonomics: capabilities, zero-overhead parity, delta feed, counterfactual forks, and epistemic inspector."""
from __future__ import annotations

import argparse
import hashlib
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
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _cfg(
    root: Path,
    name: str,
    enable: list[str],
    provides: list[str],
    encoding: str | None = None,
    compaction: dict | None = None,
) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "judgment": "exact", "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
    cfg_path.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg_path, cfg_path.with_suffix(".sim")


def _cli(root: Path, dotnet: str, *args: str) -> dict:
    res = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), *args],
        text=True,
        capture_output=True,
        timeout=30,
        check=True,
    )
    return json.loads(res.stdout)


def test_capabilities_and_zero_overhead_parity(root: Path, dotnet: str, GameConnection) -> None:
    modules = _cli(root, dotnet, "modules")
    assert modules.get("deltaFeedVersion") == 1
    assert modules.get("forkSessionVersion") == 1
    assert modules.get("inspectorVersion") == 1
    caps = modules.get("capabilities", {})
    for key in ("deltaFeed", "forkSession", "inspector", "socialExchange"):
        assert caps.get(key, {}).get("version") == 1, f"Missing capability {key}: {caps}"
    by_mod = {m["id"]: m for m in modules["modules"]}
    assert by_mod["social"].get("socialExchangeVersion") == 1, by_mod["social"]
    expected_ops = {
        "configure", "sessionStats", "limitStatus",
        "beginDeltaFeed", "pollDeltas", "endDeltaFeed", "deltaFeedStatus",
        "forkSession", "forkCall", "forkStatus", "closeFork",
        "inspectActor", "applyHostFrame", "save", "beginSave", "saveStatus", "exportCheckpoint",
    }
    assert set(modules["sessionOperations"]) == expected_ops

    for encoding in (None, "br2"):
        label = encoding or "plain"
        compaction = {"retainObservations": 1, "retainTransfers": 1, "retainUses": 1} if encoding == "br2" else None
        cfg_off, slot_off = _cfg(
            root, f"parity-{label}",
            ["identity", "economy", "memory", "social"],
            ["actorIds", "witnesses", "accountIds", "openingBalances"],
            encoding=encoding, compaction=compaction,
        )
        cfg_on, slot_on = _cfg(
            root, f"parity-{label}",
            ["identity", "economy", "memory", "social"],
            ["actorIds", "witnesses", "accountIds", "openingBalances"],
            encoding=encoding, compaction=compaction,
        )
        # Keep identical filenames inside separate subdirs so slots use independent paths.
        (root / f"dir-off-{label}").mkdir()
        (root / f"dir-on-{label}").mkdir()
        slot_off = root / f"dir-off-{label}" / "world.sim"
        slot_on = root / f"dir-on-{label}" / "world.sim"

        for idx, (cfg, slot, exercise) in enumerate(((cfg_off, slot_off, False), (cfg_on, slot_on, True))):
            with GameConnection(cfg, slot) as g:
                if exercise:
                    assert g.call("beginDeltaFeed")["active"]
                g.call("bindActor", actorId="alice", hostKey="alice", kind="person", capabilities=["witness"])
                g.call("bindActor", actorId="bob", hostKey="bob", kind="person", capabilities=["witness"])
                g.call("openAccount", account="alice", currency="coin", amount=100)
                g.call("openAccount", account="bob", currency="coin", amount=20)
                for n in range(1, 5):
                    g.call("transfer", **{"eventId": f"tx-{n}", "from": "alice", "to": "bob", "amount": 5})
                    g.call("observe", eventId=f"obs-{n}", tick=n, text=f"Obs {n}", witnesses=["alice"])
                g.call("recordSocial", eventId="see-1", tick=4, actorId="alice", kind="see",
                       subject="mill", predicate="flour", value="steady")

                if exercise:
                    fk = g.call("forkSession", maxOperations=8, maxTickAdvance=10)
                    g.call("forkCall", forkId=fk["forkId"], op="transfer",
                           data={"eventId": "fork-only", "from": "alice", "to": "bob", "amount": 50})
                    insp = g.call("inspectActor", actorId="alice", view="world")
                    assert insp["truth"]["balance"]["amount"] == 80
                    assert g.call("closeFork", forkId=fk["forkId"])["closed"]
                    assert g.call("pollDeltas")["entries"]
                    assert g.call("endDeltaFeed")["ended"]

                g.call("save")

        assert slot_off.read_bytes() == slot_on.read_bytes(), f"{label} parity checkpoint bytes diverged!"


def test_delta_feed_cursors_privacy_and_eviction(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "delta-feed",
        ["identity", "memory", "retrieval", "economy", "social", "institutions", "affect", "chronicle", "network"],
        ["actorIds", "witnesses", "accountIds", "openingBalances"],
    )
    with GameConnection(cfg, slot) as g:
        st0 = g.call("deltaFeedStatus")
        assert not st0["active"] and st0["latestCursor"] == 0
        denied(g, "pollDeltas")
        denied(g, "beginDeltaFeed", capacity=15)
        denied(g, "beginDeltaFeed", capacity=65537)
        denied(g, "beginDeltaFeed", categories=[])
        denied(g, "beginDeltaFeed", categories=["bogusCategory"])

        for who, bal in (("mayor", 50), ("alice", 100), ("bob", 50)):
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness"])
            g.call("openAccount", account=who, currency="coin", amount=bal)
        g.call("openAccount", account="city-fund", currency="coin", amount=0)
        g.call("recordSocial", eventId="p-alice", tick=0, actorId="alice", kind="personality",
               personality=dict(honesty=15, selfInterest=85, loyalty=20, caution=20))
        g.call("recordSocial", eventId="grp-f", kind="found", actorId="mayor", tick=0, subject="city")
        g.call("recordSocial", eventId="grp-j1", kind="join", actorId="alice", tick=0, subject="city")
        g.call("recordSocial", eventId="grp-j2", kind="join", actorId="bob", tick=0, subject="city")
        g.call("recordSocial", eventId="grp-v1", kind="support", actorId="alice", tick=0, subject="city", other="mayor")
        g.call("recordSocial", eventId="grp-v2", kind="support", actorId="bob", tick=0, subject="city", other="mayor")
        g.call("govern", eventId="ch-city", kind="charter", actorId="mayor", group="city", tick=0,
               site="alpha", account="city-fund")
        g.call("defineSettlement", eventId="s-a", tick=0, siteId="alpha", kind="settlement")
        g.call("defineSettlement", eventId="s-b", tick=0, siteId="beta", kind="settlement")
        g.call("defineRoute", eventId="rt-ab", tick=0, routeId="r-ab", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=2, travelTicks=4)

        st1 = g.call("beginDeltaFeed", capacity=16, includePrivate=False)
        assert st1["active"] and st1["capacity"] == 16 and not st1["includePrivate"]
        # Idempotent with identical options; rejects changed options while active.
        assert g.call("beginDeltaFeed", capacity=16, includePrivate=False)["capacity"] == 16
        denied(g, "beginDeltaFeed", capacity=32)

        g.call("govern", eventId="bal-open", kind="openBallot", actorId="mayor", group="city", tick=1,
               ballotId="vote-1", closeTick=5, candidates=["yes", "no"])
        # Private secret ballot, private observe, private learn, private lie, witnessed chronicle, private affect, false courier:
        g.call("govern", eventId="bal-a", kind="castSecretBallot", actorId="alice", group="city", tick=2,
               ballotId="vote-1", choice="yes")
        g.call("observe", eventId="obs-priv", tick=2, text="Hidden door.", witnesses=["alice"], site="alpha", kind="secret")
        g.call("learn", recordId="card-priv", domain="rules", basis="canon", source="edict", tick=2,
               text="Quiet bylaw.", knownTo=["alice"], public=False)
        g.call("recordSocial", eventId="lie-priv", tick=2, actorId="alice", kind="lie", other="bob",
               subject="gate", predicate="lock", value="broken", until=20)
        g.call("recordChronicle", entryId="chr-priv", tick=2, kind="incident", salience=60,
               summary="Private ledger note", site="alpha", actors=["alice"], evidenceIds=["obs-priv"],
               witnesses=["alice"], visibility="witnessed")
        g.call("recordChronicle", entryId="chr-pub", tick=2, kind="notice", salience=50,
               summary="Public plaza bell", site="alpha", actors=["alice", "bob"], visibility="public")
        g.call("sendDelayedMessage", eventId="cour-false", tick=2, senderId="alice", recipientId="bob",
               fromSiteId="alpha", toSiteId="beta", routeId="r-ab",
               subject="grain", predicate="stock", value="empty", confidence=90, isFalseClaim=True)
        g.call("recordSocial", eventId="see-priv-w", tick=2, actorId="alice", kind="see",
               subject="vault", predicate="code", value="alpha", private=True)
        g.call("recordSocial", eventId="wd-priv-w", tick=2, actorId="alice", kind="withdraw", reference="see-priv-w")
        g.call("recordAffect", eventId="aff-priv", tick=2, actorId="alice", kind="hardship",
               evidenceId="obs-priv", site="alpha", intensity=2, private=True)
        g.call("recordSocial", eventId="hlp-pub", tick=3, actorId="alice", other="bob", kind="help")
        g.call("recordAffect", eventId="aff-pub", tick=3, actorId="bob", kind="recognition",
               evidenceId="hlp-pub", otherActorId="alice", intensity=2, private=False)
        g.call("transfer", **{"eventId": "tx-pub", "from": "alice", "to": "bob", "amount": 5})

        denied(g, "pollDeltas", sinceCursor=-1)
        denied(g, "pollDeltas", sinceCursor=999_999)
        denied(g, "pollDeltas", categories=[])
        denied(g, "pollDeltas", categories=["notACategory"])

        collected = []
        cursor = 0
        pages = 0
        while True:
            page = g.call("pollDeltas", sinceCursor=cursor, limit=2)
            pages += 1
            assert not page["gapDetected"]
            collected.extend(page["entries"])
            cursor = page["nextCursor"]
            if not page["truncated"]:
                break
        assert pages >= 3 and len(collected) > 0
        private_kinds = {"observe", "learn", "lie", "castSecretBallot", "personality", "sendDelayedMessage"}
        assert all(not e.get("private", False) for e in collected)
        assert all(e["kind"] not in private_kinds for e in collected)
        assert all(e.get("eventId") not in {"chr-priv", "aff-priv", "see-priv-w", "wd-priv-w"} for e in collected)
        assert any(e.get("eventId") == "chr-pub" for e in collected)
        assert any(e.get("eventId") == "aff-pub" for e in collected)
        assert any(e.get("eventId") == "tx-pub" for e in collected)

        filtered = g.call("pollDeltas", sinceCursor=0, categories=["economy"], actorId="bob", sinceTick=3)
        assert any(e.get("eventId") == "tx-pub" for e in filtered["entries"])
        assert all(e["category"] == "economy" and e["tick"] >= 3 for e in filtered["entries"])

        # Overflow capacity=16 ring and verify gap detection:
        for i in range(25):
            g.call("transfer", **{"eventId": f"tx-ov-{i}", "from": "alice", "to": "bob", "amount": 1})
        gap = g.call("pollDeltas", sinceCursor=2, limit=100)
        assert gap["gapDetected"] and gap["droppedBeforeCursor"] > 0
        assert len(gap["entries"]) == 16
        assert gap["oldestAvailableCursor"] == gap["latestCursor"] - 15

        assert g.call("endDeltaFeed")["ended"]
        assert not g.call("endDeltaFeed")["ended"]

        # Opt into includePrivate=True:
        assert g.call("beginDeltaFeed", capacity=64, includePrivate=True)["includePrivate"]
        g.call("observe", eventId="obs-priv-2", tick=4, text="Secret passage.", witnesses=["alice"], site="alpha", kind="secret")
        g.call("recordSocial", eventId="lie-priv-2", tick=4, actorId="alice", kind="lie", other="bob",
               subject="gate", predicate="guard", value="asleep", until=20)
        g.call("recordChronicle", entryId="chr-priv-2", tick=4, kind="incident", salience=70,
               summary="Private chronicle entry", site="alpha", actors=["alice"], evidenceIds=["obs-priv-2"],
               witnesses=["alice"], visibility="witnessed")
        priv_entries = g.call("pollDeltas", sinceCursor=0, limit=50)["entries"]
        priv_ids = {e.get("eventId") for e in priv_entries if e.get("private")}
        assert {"obs-priv-2", "lie-priv-2", "chr-priv-2"} <= priv_ids


def test_counterfactual_forks_and_budgets(root: Path, GameConnection) -> None:
    for encoding in (None, "br2"):
        label = encoding or "plain"
        sub = root / f"fk-{label}"
        sub.mkdir()
        compaction = {"retainObservations": 1, "retainTransfers": 1, "retainUses": 1} if encoding == "br2" else None
        cfg, _ = _cfg(
            sub, f"fk-{label}",
            ["identity", "economy", "behavior", "social", "institutions", "cooperation"],
            ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
            encoding=encoding, compaction=compaction,
        )
        slot = sub / "world.sim"
        with GameConnection(cfg, slot) as g:
            g.call("setupAutonomy", sites=[dict(siteId="s", neighbors=[], targets=[])], execution="host")
            g.call("defineNeed", needId="charge", capacity=100, decay=0)
            for who in ("a", "b"):
                g.call("bindActor", actorId=who, hostKey=who, kind="person", capabilities=["witness"])
                g.call("openAccount", account=who, currency="coin", amount=100)
                g.call("addNeed", actorId=who, needId="charge", level=50)
                g.call("enrollActor", actorId=who, home="s")
            g.call("setCooperation", actorId="a", needId="charge", revision=1, initiative=80,
                   trustFloor=35, maxContribution=3, reserve=5, fee=0, maxShare=0)
            assert g.call("retireActor", world=f"fk-{label}", actorId="a", identityRevision=1,
                          revision=0, eventId="ret-a", tick=0, reason="loss")["applied"]
            g.call("save")

            disk_before = slot.read_bytes()
            locks = list(sub.glob("*.lock"))
            assert len(locks) == 1

            fk = g.call("forkSession", maxOperations=2, maxTickAdvance=5)
            assert fk["snapshotBytes"] > 0 and len(fk["snapshotSha256"]) == 64
            assert len(list(sub.glob("*.lock"))) == 1  # Forks never create .lock files.

            # Parameterless forkCall (no data field) works:
            stats = g.call("forkCall", forkId=fk["forkId"], op="sessionStats")
            assert stats["world"] == f"fk-{label}"

            # Retired actor remains retired in fork:
            denied(g, "forkCall", forkId=fk["forkId"], op="bindActor",
                   data=dict(actorId="a", hostKey="a2", kind="person"))

            # Fork mutations isolate from parent and disk:
            g.call("forkCall", forkId=fk["forkId"], op="transfer",
                   data={"eventId": "f-tx-1", "from": "b", "to": "a", "amount": 25})
            g.call("forkCall", forkId=fk["forkId"], op="recordSocial",
                   data=dict(eventId="f-soc-1", tick=0, actorId="b", kind="see", subject="road", predicate="state", value="clear"))
            assert g.call("forkCall", forkId=fk["forkId"], op="balance", data={"accountId": "b"})["amount"] == 75
            assert g.call("balance", accountId="b")["amount"] == 100

            fstat = g.call("forkStatus", forkId=fk["forkId"])["forks"][0]
            assert fstat["operationsUsed"] == 2 and fstat["currentTick"] == 0

            # Budget overflow, save refusal, and nested fork refusal:
            denied(g, "forkCall", forkId=fk["forkId"], op="transfer",
                   data={"eventId": "f-tx-over", "from": "b", "to": "a", "amount": 1})
            denied(g, "forkCall", forkId=fk["forkId"], op="save")
            denied(g, "forkCall", forkId=fk["forkId"], op="beginSave")
            denied(g, "forkCall", forkId=fk["forkId"], op="saveStatus", data={"ticket": "missing"})
            denied(g, "forkCall", forkId=fk["forkId"], op="forkSession")
            denied(g, "forkCall", forkId=fk["forkId"], op="forkStatus")
            assert slot.read_bytes() == disk_before

            # ReadOnly fork & maxTickAdvance & maxMemoryBytes:
            ro = g.call("forkSession", readOnly=True)
            assert g.call("forkCall", forkId=ro["forkId"], op="balance", data={"accountId": "b"})["amount"] == 100
            denied(g, "forkCall", forkId=ro["forkId"], op="transfer",
                   data={"eventId": "ro-tx", "from": "b", "to": "a", "amount": 1})
            denied(g, "forkCall", forkId=ro["forkId"], op="configure",
                   data={"version": 1, "judgment": "exact", "world": f"fk-{label}", "enable": ["economy"], "provides": ["accountIds", "openingBalances"]})

            tb = g.call("forkSession", maxTickAdvance=5)
            # Idempotent advanceAutonomy replay in a fork does not double-spend operation budget:
            adv_req = dict(until=1, batch=1, budget=16)
            g.call("forkCall", forkId=tb["forkId"], op="advanceAutonomy", data=adv_req)
            assert g.call("forkStatus", forkId=tb["forkId"])["forks"][0]["operationsUsed"] == 1
            g.call("forkCall", forkId=tb["forkId"], op="advanceAutonomy", data=adv_req)
            assert g.call("forkStatus", forkId=tb["forkId"])["forks"][0]["operationsUsed"] == 1

            denied(g, "forkCall", forkId=tb["forkId"], op="advanceAutonomy",
                   data=dict(until=10, batch=2, budget=16))

            denied(g, "forkSession", maxMemoryBytes=256)

            # 8 concurrent open forks limit:
            extras = [g.call("forkSession")["forkId"] for _ in range(5)]
            assert len(g.call("forkStatus")["forks"]) == 8
            denied(g, "forkSession")
            assert g.call("closeFork", forkId=extras[0])["closed"]
            assert not g.call("closeFork", forkId=extras[0])["closed"]
            denied(g, "forkStatus", forkId=extras[0])
            reopened = g.call("forkSession")
            assert len(g.call("forkStatus")["forks"]) == 8
            for fid in [fk["forkId"], ro["forkId"], tb["forkId"], *extras[1:], reopened["forkId"]]:
                assert g.call("closeFork", forkId=fid)["closed"]
            assert slot.read_bytes() == disk_before


def test_actor_inspector_epistemic_and_historical(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "inspector",
        ["identity", "economy", "memory", "social",
         "affect", "commerce", "coalitions", "chronicle", "network"],
        ["actorIds", "witnesses", "accountIds", "openingBalances"],
    )
    with GameConnection(cfg, slot) as g:
        for actor, bal in (("alice", 150), ("bob", 80), ("carol", 40)):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=bal)
            g.call("recordLifecycle", eventId=f"lc-{actor}", tick=0, actorId=actor, kind="arrive", homeSite="alpha")

        g.call("recordHousehold", eventId="hh-f", tick=0, householdId="hh-1", kind="form", actorId="alice", site="alpha", account="alice")
        g.call("formCoalition", eventId="cf-1", tick=0, coalitionId="guild-a", founderId="alice", kind="guild", site="alpha", purpose="Trade")
        g.call("trade", eventId="lot-a1", kind="stock", actorId="alice", tick=0, site="alpha", good="timber", units=5)
        g.call("recordSocial", eventId="p-alice", tick=0, actorId="alice", kind="personality",
               personality=dict(honesty=20, selfInterest=85, loyalty=20, caution=20))

        # Asymmetric relationship: Alice's trust toward Bob drops (+0 vs broken promise), while Bob helps Alice? Wait:
        # Bob breaks promise to Alice -> Alice's trust toward Bob drops! Alice helps Bob -> Bob's trust toward Alice rises!
        g.call("recordSocial", eventId="pr-ba", tick=1, actorId="bob", other="alice", kind="promise")
        g.call("recordSocial", eventId="br-ba", tick=1, actorId="bob", other="alice", kind="broken", reference="pr-ba")
        g.call("recordSocial", eventId="hlp-ab", tick=1, actorId="alice", other="bob", kind="help")

        g.call("defineSettlement", eventId="s-a", tick=1, siteId="alpha", kind="settlement")
        g.call("defineSettlement", eventId="s-b", tick=1, siteId="beta", kind="settlement")
        g.call("defineRoute", eventId="rt-1", tick=1, routeId="r-fast", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=2, travelTicks=4)

        g.call("observe", eventId="obs-secret", tick=2, text="Alice hid spare keys.", witnesses=["alice"], site="alpha", kind="secret")
        g.call("recordAffect", eventId="aff-priv", tick=2, actorId="alice", kind="hardship",
               evidenceId="obs-secret", site="alpha", intensity=2, private=True)
        g.call("recordChronicle", entryId="chr-priv", tick=2, kind="incident", salience=75,
               summary="Secret vault audit.", site="alpha", actors=["alice"], evidenceIds=["obs-secret"],
               witnesses=["alice"], visibility="witnessed")
        g.call("recordChronicle", entryId="chr-pub", tick=3, kind="notice", salience=50,
               summary="Alpha market charter.", site="alpha", actors=["alice", "bob"], visibility="public")

        # Unexposed direct lie (tick 4) + courier false claim (sent tick 4, arrives tick 6):
        g.call("recordSocial", eventId="lie-1", tick=4, actorId="alice", other="bob", kind="lie",
               subject="mill", predicate="flour", value="ruined", until=30)
        g.call("sendDelayedMessage", eventId="msg-lie", tick=4, senderId="alice", recipientId="bob",
               fromSiteId="alpha", toSiteId="beta", routeId="r-fast",
               subject="bridge", predicate="tolls", value="doubled", confidence=90, isFalseClaim=True)
        d6 = g.call("deliverDelayedMessages", eventId="del-6", tick=6)
        assert "msg-lie" in d6["deliveredMessageIds"]

        # Pre-exposure inspection at asOfTick=6:
        w6 = g.call("inspectActor", actorId="alice", view="world", asOfTick=6)
        assert w6["truth"] is not None
        assert w6["truth"]["balance"]["amount"] == 150
        assert w6["truth"]["household"]["householdId"] == "hh-1"
        assert w6["truth"]["personality"]["honesty"] == 20
        assert w6["truth"]["memoryCount"] == 1
        assert len(w6["truth"]["custody"]["ownedLots"]) == 1
        assert {d["eventId"] for d in w6["truth"]["deceptions"]} >= {"lie-1"}
        assert len(w6["truth"]["deceptions"]) == 2
        assert all(not d["exposed"] for d in w6["truth"]["deceptions"])
        assert w6["identity"]["coalitionIds"] == ["guild-a"]
        assert {e["entryId"] for e in w6["epistemic"]["chronicle"]["entries"]} == {"chr-priv", "chr-pub"}

        denied(g, "inspectActor", actorId="alice", view="world", observerId="bob")
        denied(g, "inspectActor", actorId="alice", view="god")
        denied(g, "inspectActor", actorId="alice", view="actor", asOfTick=-1)
        denied(g, "inspectActor", actorId="nobody", view="actor")

        # Self actor view: truth omitted/None, sees own memories and chr-priv, still no god-mode truth section.
        self6 = g.call("inspectActor", actorId="alice", view="actor", asOfTick=6, chronicleLimit=256)
        assert "truth" not in self6 and self6["epistemic"]["perspective"] == "self"
        assert len(self6["epistemic"]["memories"]) == 1
        assert {e["entryId"] for e in self6["epistemic"]["chronicle"]["entries"]} == {"chr-priv", "chr-pub"}
        denied(g, "inspectActor", actorId="alice", view="actor", chronicleLimit=257)

        # External observer (Bob) BEFORE exposure: no truth, no memories/beliefs/reports/unexposed lies, no chr-priv, no private affect!
        bob6 = g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=6)
        assert "truth" not in bob6 and bob6["epistemic"]["perspective"] == "observer"
        assert bob6["epistemic"]["observerId"] == "bob"
        assert bob6["epistemic"]["memories"] == []
        assert bob6["epistemic"]["beliefs"] == []
        assert bob6["epistemic"]["reports"] == []
        assert bob6["epistemic"]["knownDeceptions"] == []
        assert [e["entryId"] for e in bob6["epistemic"]["chronicle"]["entries"]] == ["chr-pub"]
        assert bob6["epistemic"]["affect"]["visibleCauses"] == []
        # Asymmetric relationship: Bob sees Bob->Alice trust (>50 after help), NOT Alice->Bob broken-promise trust (<50)!
        bob_rel = [r for r in bob6["epistemic"]["relationships"] if r["other"] == "alice"]
        alice_rel_to_bob = [r for r in w6["epistemic"]["relationships"] if r["other"] == "bob"]
        assert len(bob_rel) == 1 and len(alice_rel_to_bob) == 1
        assert bob_rel[0]["trust"] > 50 and alice_rel_to_bob[0]["trust"] < 50

        # Bob records contradicting evidence and exposes lie-1 at tick 10 and courier msgOrigin at tick 12:
        g.call("recordSocial", eventId="bob-truth-1", tick=10, actorId="bob", kind="see",
               subject="mill", predicate="flour", value="fresh")
        g.call("recordSocial", eventId="exp-1", tick=10, actorId="bob", other="alice", kind="expose", reference="lie-1")
        msg_lie_origin = g.call("networkStatus", messageId="msg-lie")["messages"][0]["msgOrigin"]
        g.call("recordSocial", eventId="bob-truth-2", tick=12, actorId="bob", kind="see",
               subject="bridge", predicate="tolls", value="unchanged")
        g.call("recordSocial", eventId="exp-2", tick=12, actorId="bob", other="alice", kind="expose", reference=msg_lie_origin)

        # Historical immutability at asOfTick=6 STILL shows 0 exposed deceptions!
        assert g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=6)["epistemic"]["knownDeceptions"] == []
        w6_later = g.call("inspectActor", actorId="alice", view="world", asOfTick=6)
        assert all(not d["exposed"] for d in w6_later["truth"]["deceptions"])

        # At asOfTick=10 only lie-1 is exposed:
        bob10 = g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=10)
        assert [d["eventId"] for d in bob10["epistemic"]["knownDeceptions"]] == ["lie-1"]
        assert bob10["epistemic"]["knownDeceptions"][0]["exposed"] is True

        # At asOfTick=12 both lie-1 and courier msg-lie are exposed:
        bob12 = g.call("inspectActor", actorId="alice", view="actor", observerId="bob", asOfTick=12)
        assert len(bob12["epistemic"]["knownDeceptions"]) == 2
        assert all(d["exposed"] for d in bob12["epistemic"]["knownDeceptions"])

    # Memory-only profile: CurrentMaxTick() tracks observe tick for default InspectActor & Fork BaseTick.
    mem_cfg, mem_slot = _cfg(root, "mem-tick", ["identity", "memory"], ["actorIds", "witnesses"])
    with GameConnection(mem_cfg, mem_slot) as g:
        g.call("bindActor", actorId="m1", hostKey="m1", kind="person", capabilities=["witness"])
        g.call("observe", eventId="m-obs", tick=10, text="Saw beacon at tick 10.", witnesses=["m1"])
        insp = g.call("inspectActor", actorId="m1", view="world")
        assert insp["asOfTick"] == 10 and insp["truth"]["memoryCount"] == 1 and len(insp["epistemic"]["memories"]) == 1
        mfk = g.call("forkSession", maxTickAdvance=5)
        assert mfk["baseTick"] == 10
        assert g.call("forkCall", forkId=mfk["forkId"], op="observe",
                      data=dict(eventId="m-obs-f", tick=15, text="In budget.", witnesses=["m1"]))["applied"]
        denied(g, "forkCall", forkId=mfk["forkId"], op="observe",
               data=dict(eventId="m-obs-over", tick=16, text="Over budget.", witnesses=["m1"]))


def test_social_exchange_deltas_privacy_and_controls(root: Path, GameConnection) -> None:
    provides = ["actorIds", "witnesses", "opportunities", "actionOutcomes"]
    enable = ["identity", "behavior", "social", "affect", "network", "memory"]

    # 1. Opt-out zero-overhead checkpoint parity in plain & br2
    for encoding in (None, "br2"):
        label = encoding or "plain"
        compaction = {"retainObservations": 1, "retainTransfers": 1} if encoding == "br2" else None
        bytes_by_mode = []
        for mode in ("off", "all", "kinds"):
            sub = root / f"ex-par-{label}-{mode}"
            sub.mkdir()
            cfg, _ = _cfg(sub, f"ex-par-{label}", enable, provides, encoding=encoding, compaction=compaction)
            slot = sub / "world.sim"
            with GameConnection(cfg, slot) as g:
                if mode == "all":
                    assert g.call("beginDeltaFeed", capacity=64)["active"]
                elif mode == "kinds":
                    assert g.call("beginDeltaFeed", capacity=64, kinds=["socialExchange"])["kinds"] == ["socialExchange"]
                for who in ("a1", "a2"):
                    g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness"])
                g.call("defineNeed", needId="energy", capacity=100, decay=0)
                g.call("addNeed", actorId="a1", needId="energy", level=95)
                g.call("addNeed", actorId="a2", needId="energy", level=95)
                g.call("setupAutonomy", sites=[dict(siteId="hub", neighbors=[], targets=[])], execution="sim")
                g.call("enrollActor", actorId="a1", home="hub")
                g.call("enrollActor", actorId="a2", home="hub")
                g.call("recordSocial", eventId="t1", tick=0, actorId="a1", kind="talk", value="on")
                g.call("recordSocial", eventId="t2", tick=0, actorId="a2", kind="talk", value="on")
                g.call("recordSocial", eventId="s1", tick=0, actorId="a1", kind="see", subject="mill", predicate="grain", value="full", until=20)
                g.call("recordSocial", eventId="h1", tick=0, actorId="a1", other="a2", kind="help")
                g.call("advanceAutonomy", until=1, budget=16, batch=1)
                if mode == "kinds":
                    rows = g.call("pollDeltas", sinceCursor=0, limit=64)["entries"]
                    assert len(rows) >= 2 and all(e["kind"] == "socialExchange" for e in rows)
                if mode != "off":
                    g.call("endDeltaFeed")
                g.call("save")
            bytes_by_mode.append(slot.read_bytes())
        assert bytes_by_mode[0] == bytes_by_mode[1] == bytes_by_mode[2], f"{label} socialExchange parity diverged!"

    # 2. All 4 exchangeKind values, kinds filter/validation, private affect tone non-leakage, deception privacy, Talk=off, NetworkInTransit
    cfg, slot = _cfg(root, "ex-live", enable, provides)
    with GameConnection(cfg, slot) as g:
        denied(g, "beginDeltaFeed", capacity=64, kinds=[])
        denied(g, "beginDeltaFeed", capacity=64, kinds=[""])
        denied(g, "beginDeltaFeed", capacity=64, kinds=["   "])
        reord = g.call("beginDeltaFeed", capacity=64, kinds=["transfer", "socialExchange", "transfer"])
        assert reord["kinds"] == ["socialExchange", "transfer"]
        assert g.call("beginDeltaFeed", capacity=64, kinds=["socialExchange", "transfer"])["kinds"] == ["socialExchange", "transfer"]
        assert g.call("endDeltaFeed")["ended"]

        st = g.call("beginDeltaFeed", capacity=128, includePrivate=False)
        assert st.get("kinds") is None
        denied(g, "pollDeltas", sinceCursor=0, kinds=[])
        denied(g, "pollDeltas", sinceCursor=0, kinds=[""])

        for who in ("alice", "bob", "carol", "mira", "target"):
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness"])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        for who in ("alice", "bob", "carol"):
            g.call("addNeed", actorId=who, needId="energy", level=95)
        g.call("addNeed", actorId="target", needId="energy", level=74)
        g.call("addNeed", actorId="mira", needId="energy", level=95)
        g.call("setupAutonomy", sites=[dict(siteId="hub", neighbors=[], targets=[])], execution="sim")
        for who in ("alice", "bob", "carol", "target"):
            g.call("enrollActor", actorId=who, home="hub")
        g.call("enrollActor", actorId="mira", home="hub",
               discretionary=dict(enabled=True, cooldown=0, dwellTicks=1, socialWeight=100, gatheringWeight=0, selfMaintenanceWeight=0))
        for who in ("alice", "bob", "carol", "mira", "target"):
            g.call("recordSocial", eventId=f"tk-{who}", tick=0, actorId=who, kind="talk", value="on")

        # Private affect on alice must stay tone="steady"; public hardship -> "distressed"; public support -> "uplifted" on carol
        g.call("observe", eventId="mem-priv", tick=0, text="Private worry", witnesses=["alice"], site="hub", kind="secret")
        g.call("recordAffect", eventId="aff-priv", tick=0, actorId="alice", kind="hardship", evidenceId="mem-priv", site="hub", intensity=3, private=True)
        g.call("recordSocial", eventId="obs-road", tick=0, actorId="alice", kind="see", subject="road", predicate="pass", value="open", until=30)
        g.call("recordSocial", eventId="tell-road", tick=0, actorId="alice", other="bob", kind="tell", reference="obs-road")
        g.call("recordSocial", eventId="wd-road", tick=0, actorId="alice", kind="withdraw", reference="obs-road")
        g.call("recordSocial", eventId="tell-wd", tick=0, actorId="alice", other="bob", kind="tell", reference="wd-road")

        g.call("observe", eventId="mem-pub", tick=0, text="Market fire", witnesses=["alice"], site="hub", kind="hazard")
        g.call("observe", eventId="mem-pub-2", tick=0, text="Storm damage", witnesses=["alice"], site="hub", kind="hazard")
        g.call("recordAffect", eventId="aff-pub", tick=0, actorId="alice", kind="hardship", evidenceId="mem-pub", site="hub", intensity=3, private=False)
        g.call("recordAffect", eventId="aff-pub-2", tick=0, actorId="alice", kind="hardship", evidenceId="mem-pub-2", site="hub", intensity=3, private=False)
        g.call("recordSocial", eventId="hlp-ab", tick=0, actorId="alice", other="bob", kind="help")
        g.call("supportAffect", eventId="sup-ac", tick=0, supporterId="alice", recipientId="carol", site="hub", strength=3)
        g.call("recordSocial", eventId="hlp-cb", tick=0, actorId="carol", other="bob", kind="help")
        g.call("recordSocial", eventId="f-g", tick=0, actorId="alice", kind="found", subject="guild")
        g.call("recordSocial", eventId="j-b", tick=0, actorId="bob", kind="join", subject="guild")
        g.call("recordSocial", eventId="cnt-ab", tick=0, actorId="alice", other="bob", kind="contest", subject="guild")
        g.call("recordSocial", eventId="prm-ab", tick=0, actorId="alice", other="bob", kind="promise")
        g.call("recordSocial", eventId="kpt-ab", tick=0, actorId="alice", other="bob", kind="kept", reference="prm-ab")
        g.call("recordSocial", eventId="sup-ab", tick=0, actorId="alice", other="bob", kind="support", subject="guild")

        # Deliberate place lie & autonomous Converse lie (habitual liar mira -> target)
        g.call("recordSocial", eventId="p-mira", tick=0, actorId="mira", kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("recordSocial", eventId="secret-obs", tick=0, actorId="mira", kind="see", subject="gate", predicate="lock", value="shut", until=30, private=True)
        g.call("recordSocial", eventId="secret-lie", tick=0, actorId="mira", other="target", kind="lie",
               subject="gate", predicate="lock", value="broken", reference="secret-obs", until=30, private=False)
        g.call("advanceAutonomy", until=2, budget=64, batch=1)
        g.call("recordSocial", eventId="priv-spring", tick=2, actorId="mira", kind="see",
               subject="spring", predicate="availability", value="available", until=30, private=True)
        g.call("advanceAutonomy", until=3, budget=64, batch=2)

        ex_only = g.call("pollDeltas", sinceCursor=0, limit=128, kinds=["socialExchange"])["entries"]
        assert any(e.get("actorId") == "alice" and e.get("exchangeKind") == "share" and e.get("subjectId") == "road" and e.get("tone") == "steady" for e in ex_only)
        assert any(e.get("actorId") == "alice" and e.get("exchangeKind") == "retract" and e.get("subjectId") == "road" for e in ex_only)
        assert any(e.get("actorId") == "alice" and e.get("exchangeKind") == "greet" and e.get("tone") == "distressed" for e in ex_only)
        assert any(e.get("actorId") == "carol" and e.get("exchangeKind") == "greet" and e.get("tone") == "uplifted" for e in ex_only)
        assert any(e.get("actorId") == "alice" and e.get("exchangeKind") == "contest" and e.get("subjectId") == "guild" for e in ex_only)
        assert any(e.get("actorId") == "mira" and e.get("exchangeKind") == "greet" and e.get("siteId") == "hub" for e in ex_only)
        assert any(e.get("actorId") == "mira" and e.get("otherActorId") == "target" and e.get("exchangeKind") == "share" and e.get("subjectId") == "gate" for e in ex_only)
        assert any(e.get("actorId") == "mira" and e.get("otherActorId") == "target" and e.get("exchangeKind") == "share" and e.get("subjectId") == "spring" for e in ex_only)
        assert any(e.get("actorId") == "alice" and e.get("otherActorId") == "bob" and e.get("exchangeKind") == "greet" and e.get("subjectId") == "guild" for e in ex_only)

        all_pub = g.call("pollDeltas", sinceCursor=0, limit=128)["entries"]
        for entry in all_pub:
            raw = json.dumps(entry)
            for forbidden in ("\"lie\"", "isLie", "motive", "concealment", "habitual", "secret-obs", "secret-lie", "priv-spring", "deliberateLie", "fabrication"):
                assert forbidden.lower() not in raw.lower(), f"Leak '{forbidden}' in {raw}"
            if entry["kind"] == "socialExchange":
                assert "eventId" not in entry and "referenceId" not in entry and not entry.get("private", False)
                if entry.get("subjectId") == "spring":
                    assert "available" not in raw.lower() and "empty" not in raw.lower()

        # Option A: talk="off" suppresses autonomous Converse & socialVisit greet while host-directed recordSocial still emits
        cur_before = g.call("deltaFeedStatus")["latestCursor"]
        g.call("recordSocial", eventId="tk-off", tick=3, actorId="target", kind="talk", value="off")
        g.call("recordSocial", eventId="tk-mira-off", tick=3, actorId="mira", kind="talk", value="off")
        g.call("recordSocial", eventId="obs-sil", tick=3, actorId="alice", kind="see", subject="well", predicate="water", value="clean", until=30)
        g.call("advanceAutonomy", until=5, budget=32, batch=3)
        after_talk_off = g.call("pollDeltas", sinceCursor=cur_before, limit=64, kinds=["socialExchange"])["entries"]
        assert not any(e.get("actorId") == "target" or e.get("otherActorId") == "target" for e in after_talk_off)
        assert not any(e.get("actorId") == "mira" and e.get("exchangeKind") == "greet" for e in after_talk_off)
        cur_host = g.call("deltaFeedStatus")["latestCursor"]
        g.call("recordSocial", eventId="host-hlp-off", tick=5, actorId="mira", other="bob", kind="help")
        host_off_ex = g.call("pollDeltas", sinceCursor=cur_host, limit=16, kinds=["socialExchange"])["entries"]
        assert len(host_off_ex) == 1 and host_off_ex[0]["exchangeKind"] == "greet" and host_off_ex[0]["actorId"] == "mira"

    # 3. NetworkInTransit suppresses socialExchange & rejects place-scoped RecordSocial
    tr_cfg, tr_slot = _cfg(root, "ex-transit", enable, provides)
    with GameConnection(tr_cfg, tr_slot) as g:
        g.call("beginDeltaFeed", capacity=64, kinds=["socialExchange"])
        for who in ("lead", "peer"):
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness"])
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("addNeed", actorId="lead", needId="energy", level=95)
        g.call("addNeed", actorId="peer", needId="energy", level=95)
        g.call("defineSettlement", eventId="sa", tick=0, siteId="alpha")
        g.call("defineSettlement", eventId="sb", tick=0, siteId="beta")
        g.call("defineRoute", eventId="rt", tick=0, routeId="rt1", fromSiteId="alpha", toSiteId="beta", latencyTicks=2, travelTicks=4)
        g.call("setupAutonomy", sites=[dict(siteId="alpha", neighbors=[], targets=[])], execution="sim")
        for who in ("lead", "peer"):
            g.call("enrollActor", actorId=who, home="alpha",
                   discretionary=dict(enabled=True, cooldown=0, dwellTicks=1, socialWeight=100, gatheringWeight=0, selfMaintenanceWeight=0))
            g.call("recordSocial", eventId=f"tk-{who}", tick=0, actorId=who, kind="talk", value="on")
        g.call("recordSocial", eventId="obs-tr", tick=0, actorId="lead", kind="see", subject="well", predicate="water", value="clean", until=30)
        g.call("dispatchCaravan", eventId="car-1", tick=0, caravanId="cv-1", routeId="rt1", fromSiteId="alpha", toSiteId="beta", leaderId="lead")
        denied(g, "recordSocial", eventId="hlp-tr", tick=0, actorId="lead", other="peer", kind="help")
        g.call("advanceAutonomy", until=3, budget=32, batch=1)
        assert g.call("pollDeltas", sinceCursor=0, limit=64)["entries"] == []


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
        test_delta_feed_cursors_privacy_and_eviction(root, GameConnection)
        test_counterfactual_forks_and_budgets(root, GameConnection)
        test_actor_inspector_epistemic_and_historical(root, GameConnection)
        test_social_exchange_deltas_privacy_and_controls(root, GameConnection)
    print("PASS host ergonomics: capabilities, zero-overhead parity, delta feed, social exchange events, counterfactual forks, and epistemic inspector")


if __name__ == "__main__":
    main()
