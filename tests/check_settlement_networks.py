"""Inter-settlement topology, treaties/embargoes, conserved caravan custody, delayed rumors/false claims, settlement signals, cross-module transit guards, br2 compaction, and tamper checks."""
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


def denied(game, op: str, **fields) -> str:
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _cfg(root: Path, name: str, enable: list[str], provides: list[str],
         encoding: str | None = None, compaction: dict | None = None,
         retrieval_domains: list[str] | None = None) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
    if retrieval_domains:
        manifest["retrievalDomains"] = retrieval_domains
    cfg_path.write_text(json.dumps(manifest), encoding="utf-8")
    return cfg_path, cfg_path.with_suffix(".sim")


def _seal_plain(payload_obj: dict) -> tuple[bytes, str]:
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
    assert "NullReferenceException" not in res.stderr and "Object reference not set" not in res.stderr, (
        f"{label} raised NullReferenceException: {res.stderr}"
    )


def _cli(root: Path, dotnet: str, *args: str) -> dict:
    res = subprocess.run(
        [dotnet, str(root / "SocietySim.Cli.dll"), *args],
        text=True,
        capture_output=True,
        timeout=30,
        check=True,
    )
    return json.loads(res.stdout)


def test_catalog_and_disabled_parity(root: Path, dotnet: str, GameConnection) -> None:
    modules = _cli(root, dotnet, "modules")
    by_id = {m["id"]: m for m in modules["modules"]}
    net = by_id["network"]
    assert net["settlementNetworkVersion"] == 1
    assert net["requiresModules"] == ["identity"]
    assert net["owns"] == ["settlementNetwork"]
    assert set(net["operations"]) == {
        "defineSettlement", "defineRoute", "setSettlementRelation",
        "dispatchCaravan", "reportCaravanEvent", "arriveCaravan",
        "sendDelayedMessage", "deliverDelayedMessages",
        "networkStatus", "settlementSignals",
    }
    assert modules["capabilities"]["settlementNetwork"]["version"] == 1

    # Single-settlement run without network emits zero network state.
    cfg_off, slot_off = _cfg(
        root, "net-off", ["identity", "economy", "commerce", "social"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(cfg_off, slot_off) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person", capabilities=["witness"])
        g.call("openAccount", account="a1", currency="coin", amount=50)
        g.call("trade", eventId="st-1", kind="stock", actorId="a1", tick=0, site="haven", good="grain", units=10)
        g.call("recordSocial", eventId="see-1", tick=0, actorId="a1", kind="see",
               subject="mill", predicate="status", value="open", confidence=90)
        g.call("save")
    _, rest = slot_off.read_bytes().split(b"\n", 1)
    saved = json.loads(rest[32:])
    assert "network" not in saved
    assert all(p.get("port") != "caravan" for p in saved["economy"]["transfers"])
    assert all(e["input"]["kind"] not in ("caravanLoad", "caravanLoss", "caravanDeliver", "caravanReturn")
               for e in saved["commerce"]["events"])
    assert all(e["kind"] != "courier" for e in saved["social"]["events"])


def test_topology_treaties_embargoes_and_authority(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "net-diplomacy",
        ["identity", "economy", "commerce", "social", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(cfg, slot) as g:
        for actor in ("mayor", "envoy", "trader"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=500)
        g.call("openAccount", account="tariff-h", currency="coin", amount=0)
        g.call("openAccount", account="tariff-p", currency="coin", amount=0)
        g.call("recordSocial", eventId="f-h", tick=0, actorId="mayor", kind="found", subject="council-h")
        g.call("recordSocial", eventId="j-h", tick=0, actorId="envoy", kind="join", subject="council-h")
        g.call("recordSocial", eventId="j-t", tick=0, actorId="trader", kind="join", subject="council-h")
        g.call("recordSocial", eventId="sup-h", tick=0, actorId="envoy", kind="support", subject="council-h", other="mayor")
        g.call("recordSocial", eventId="sup-t", tick=0, actorId="trader", kind="support", subject="council-h", other="mayor")

        assert g.call("defineSettlement", eventId="s-h", tick=0, siteId="haven", kind="settlement",
                      authorityGroup="council-h", tariffAccount="tariff-h", region="coast", capacity=5)["applied"]
        assert g.call("defineSettlement", eventId="s-r", tick=0, siteId="ridge", kind="outpost",
                      region="highlands", capacity=3)["applied"]
        # Idempotent replay vs conflict:
        assert not g.call("defineSettlement", eventId="s-h", tick=0, siteId="haven", kind="settlement",
                          authorityGroup="council-h", tariffAccount="tariff-h", region="coast", capacity=5)["applied"]
        denied(g, "defineSettlement", eventId="s-h", tick=0, siteId="haven", kind="port")

        assert g.call("defineRoute", eventId="rt-1", tick=0, routeId="r-hr", fromSiteId="haven", toSiteId="ridge",
                      latencyTicks=2, travelTicks=5, riskBps=250, tariffBps=500, bidirectional=True, capacity=2, status="open")["applied"]

        # Authority group enforcement: trader cannot change haven->ridge relations, mayor can.
        assert "authority" in denied(g, "setSettlementRelation", eventId="rel-bad", tick=0, actorId="trader",
                                       fromSiteId="haven", toSiteId="ridge", kind="embargo", bilateral=False).lower()
        assert g.call("setSettlementRelation", eventId="rel-emb-uni", tick=0, actorId="mayor",
                      fromSiteId="haven", toSiteId="ridge", kind="embargo", bilateral=False, reason="dispute")["applied"]

        # Unidirectional embargo blocks haven->ridge caravan, still allows ridge->haven and delayed courier haven->ridge!
        assert "embargo" in denied(g, "dispatchCaravan", eventId="c-blk1", tick=0, caravanId="car-blk1",
                                     routeId="r-hr", fromSiteId="haven", toSiteId="ridge", leaderId="trader").lower()
        assert g.call("recordSocial", eventId="obs-u", tick=0, actorId="mayor", kind="see",
                      subject="pass", predicate="snow", value="clear", confidence=90)["applied"]
        assert g.call("sendDelayedMessage", eventId="msg-emb-ok", tick=0, senderId="mayor", recipientId="envoy",
                      fromSiteId="haven", toSiteId="ridge", routeId="r-hr", sourceEventId="obs-u")["applied"]
        assert g.call("dispatchCaravan", eventId="c-rev-ok", tick=0, caravanId="car-rev",
                      routeId="r-hr", fromSiteId="ridge", toSiteId="haven", leaderId="trader")["applied"]
        assert g.call("arriveCaravan", eventId="a-rev-ok", tick=5, caravanId="car-rev")["applied"]

        # Bilateral embargo blocks both directions:
        assert g.call("setSettlementRelation", eventId="rel-emb-bi", tick=5, actorId="mayor",
                      fromSiteId="haven", toSiteId="ridge", kind="embargo", bilateral=True)["applied"]
        denied(g, "dispatchCaravan", eventId="c-blk2", tick=5, caravanId="car-blk2",
               routeId="r-hr", fromSiteId="haven", toSiteId="ridge", leaderId="trader")
        denied(g, "dispatchCaravan", eventId="c-blk3", tick=5, caravanId="car-blk3",
               routeId="r-hr", fromSiteId="ridge", toSiteId="haven", leaderId="trader")

        # Lifting embargo with treaty overrides tariff to 100 bps cleanly:
        assert g.call("setSettlementRelation", eventId="rel-treaty", tick=6, actorId="mayor",
                      fromSiteId="haven", toSiteId="ridge", kind="treaty", bilateral=True, tariffBpsOverride=100)["applied"]
        assert g.call("dispatchCaravan", eventId="c-tr-ok", tick=6, caravanId="car-tr",
                      routeId="r-hr", fromSiteId="haven", toSiteId="ridge", leaderId="trader",
                      coinEscrow=100, coinAccount="trader")["applied"]
        # Blocked route rejects dispatches while already-dispatched caravan stays active:
        assert g.call("defineRoute", eventId="rt-blk", tick=6, routeId="r-hr", fromSiteId="haven", toSiteId="ridge",
                      latencyTicks=2, travelTicks=5, riskBps=250, tariffBps=500, bidirectional=True, capacity=2, status="blocked")["applied"]
        assert "blocked" in denied(g, "dispatchCaravan", eventId="c-rt-blk", tick=6, caravanId="car-rt-blk",
                                     routeId="r-hr", fromSiteId="haven", toSiteId="ridge", leaderId="envoy").lower()
        assert g.call("arriveCaravan", eventId="a-tr-ok", tick=11, caravanId="car-tr")["applied"]


def test_caravan_custody_delay_reroute_loss_save_reopen_and_abort(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "net-custody",
        ["identity", "economy", "commerce", "social", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(cfg, slot) as g:
        for actor in ("leader1", "escort1", "migrant1", "leader2", "migrant2", "buyer"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=1500)
        for acc in ("tariff-p", "loss-sink", "payout-acct"):
            g.call("openAccount", account=acc, currency="coin", amount=0)

        # Track migrant1 & migrant2 in lifecycle at haven:
        g.call("recordLifecycle", eventId="lc-m1", tick=0, actorId="migrant1", kind="seed", homeSite="haven")
        g.call("recordLifecycle", eventId="lc-m2", tick=0, actorId="migrant2", kind="seed", homeSite="haven")

        # Stock cargo at haven:
        g.call("trade", eventId="lot-wood", kind="stock", actorId="leader1", tick=0, site="haven", good="wood", units=40)
        g.call("trade", eventId="lot-ore", kind="stock", actorId="escort1", tick=0, site="haven", good="ore", units=20)
        g.call("trade", eventId="lot-salt", kind="stock", actorId="leader2", tick=0, site="haven", good="salt", units=25)

        g.call("defineSettlement", eventId="s-h", tick=0, siteId="haven", kind="settlement")
        g.call("defineSettlement", eventId="s-p", tick=0, siteId="portc", kind="port", tariffAccount="tariff-p")
        g.call("defineRoute", eventId="rt-main", tick=0, routeId="r-main", fromSiteId="haven", toSiteId="portc",
               latencyTicks=2, travelTicks=6, tariffBps=500)
        g.call("defineRoute", eventId="rt-alt", tick=0, routeId="r-alt", fromSiteId="haven", toSiteId="portc",
               latencyTicks=3, travelTicks=8, tariffBps=500)

        # Treaty sets 100 bps tariff for haven->portc:
        g.call("setSettlementRelation", eventId="rel-hp", tick=0, actorId="leader1",
               fromSiteId="haven", toSiteId="portc", kind="treaty", tariffBpsOverride=100)

        assert g.call("dispatchCaravan", eventId="disp-1", tick=1, caravanId="car-1",
                      routeId="r-main", fromSiteId="haven", toSiteId="portc",
                      leaderId="leader1", escortIds=["escort1"], migrantIds=["migrant1"],
                      cargo=[
                          dict(lotId="lot-wood", good="wood", units=40, ownerId="leader1"),
                          dict(lotId="lot-ore", good="ore", units=20, ownerId="escort1"),
                      ],
                      coinEscrow=1000, coinAccount="leader1")["applied"]

        assert g.call("balance", accountId="leader1")["amount"] == 500
        # Locked lots cannot be offered or transferred mid-transit:
        denied(g, "trade", eventId="bad-offer", kind="offer", actorId="leader1", tick=1, reference="lot-wood", units=10, price=5)

        # Delay (+3 => eta 10), reroute to r-alt (+2 => eta 12), partial wood loss (10) & full ore loss (20) & 200 coin lost:
        assert g.call("reportCaravanEvent", eventId="ce-del", tick=2, caravanId="car-1", kind="delay", delayTicks=3)["applied"]
        assert g.call("reportCaravanEvent", eventId="ce-rer", tick=3, caravanId="car-1", kind="reroute",
                      newRouteId="r-alt", delayTicks=2)["applied"]
        assert g.call("reportCaravanEvent", eventId="ce-loss", tick=4, caravanId="car-1", kind="loss",
                      cargoLosses=[dict(lotId="lot-wood", lostUnits=10), dict(lotId="lot-ore", lostUnits=20)],
                      coinLost=200, coinLossAccount="loss-sink")["applied"]
        assert g.call("balance", accountId="loss-sink")["amount"] == 200

        mid_status = g.call("networkStatus", caravanId="car-1")
        mid_digest = mid_status["caravans"][0]["manifestDigest"]
        assert mid_status["caravans"][0]["etaTick"] == 12
        assert mid_status["caravans"][0]["remainingCoinEscrow"] == 800
        g.call("save")

    # Reopen mid-transit and verify manifest digest parity:
    with GameConnection(cfg, slot) as g:
        reopened = g.call("networkStatus", caravanId="car-1")
        assert reopened["caravans"][0]["manifestDigest"] == mid_digest
        assert reopened["caravans"][0]["routeId"] == "r-alt"

        # Premature arrival rejected before etaTick 12:
        assert "ETA" in denied(g, "arriveCaravan", eventId="arr-early", tick=11, caravanId="car-1", payoutAccount="payout-acct")

        # Arrival at tick 12 delivers 30 wood at portc, settles 1% (8) tariff, 792 payout, returns migrant1 active at portc:
        assert g.call("arriveCaravan", eventId="arr-1", tick=12, caravanId="car-1", payoutAccount="payout-acct")["applied"]
        assert g.call("balance", accountId="tariff-p")["amount"] == 8
        assert g.call("balance", accountId="payout-acct")["amount"] == 792
        lc_m1 = [a for a in g.call("lifecycleStatus", actorId="migrant1")["actors"] if a["actorId"] == "migrant1"][0]
        assert lc_m1["status"] == "active" and lc_m1["homeSite"] == "portc"

        # Delivered lot at portc is now freely tradable:
        lots = g.call("tradeStatus")["lots"]
        wood_portc = [l for l in lots if l["site"] == "portc" and l["good"] == "wood" and l["units"] == 30]
        assert len(wood_portc) == 1
        assert g.call("trade", eventId="sell-portc", kind="offer", actorId="leader1", tick=12,
                      reference=wood_portc[0]["id"], price=10, units=30)["applied"]

        # Dispatch car-abort carrying salt, coin escrow, migrant2, AND bundled caravan mail, then abort:
        assert g.call("dispatchCaravan", eventId="disp-2", tick=13, caravanId="car-2",
                      routeId="r-main", fromSiteId="haven", toSiteId="portc",
                      leaderId="leader2", migrantIds=["migrant2"],
                      cargo=[dict(lotId="lot-salt", good="salt", units=25, ownerId="leader2")],
                      coinEscrow=400, coinAccount="leader2")["applied"]
        g.call("recordSocial", eventId="see-salt", tick=13, actorId="buyer", kind="see",
               subject="salt", predicate="supply", value="high", confidence=85)
        # Wait: sender must be active & not on a different caravan; leader2 is in car-2!
        g.call("recordSocial", eventId="see-l2", tick=13, actorId="leader2", kind="see",
               subject="salt", predicate="grade", value="fine", confidence=90)
        assert g.call("sendDelayedMessage", eventId="msg-car2", tick=13, senderId="leader2", recipientId="buyer",
                      fromSiteId="haven", toSiteId="portc", caravanId="car-2", sourceEventId="see-l2")["applied"]

        assert g.call("reportCaravanEvent", eventId="ce-abort", tick=14, caravanId="car-2", kind="abort", reason="storm")["applied"]
        # 100% coin refunded & 100% salt returned to haven & migrant2 returned active at haven:
        assert g.call("balance", accountId="leader2")["amount"] == 1500
        ret_salt = [l for l in g.call("tradeStatus")["lots"] if l["site"] == "haven" and l["good"] == "salt" and l["units"] == 25]
        assert len(ret_salt) == 1
        lc_m2 = [a for a in g.call("lifecycleStatus", actorId="migrant2")["actors"] if a["actorId"] == "migrant2"][0]
        assert lc_m2["status"] == "active" and lc_m2["homeSite"] == "haven"

        deliv = g.call("deliverDelayedMessages", eventId="dm-abort", tick=20)
        assert deliv["deliveredCount"] == 0
        msg2 = g.call("networkStatus", messageId="msg-car2")["messages"][0]
        assert msg2["status"] == "failed"


def test_delayed_rumors_epistemic_precedence_and_false_claims(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "net-epistemic",
        ["identity", "memory", "chronicle", "social", "network"],
        ["actorIds", "witnesses", "placeIds"],
    )
    with GameConnection(cfg, slot) as g:
        for actor in ("alice", "loki", "bob", "carol", "dave"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person", capabilities=["witness"])
            g.call("registerActor", actorId=actor)

        # Honest alice (honesty=90) vs dishonest loki (honesty=30):
        g.call("recordSocial", eventId="p-alice", tick=0, actorId="alice", kind="personality",
               personality=dict(honesty=90, selfInterest=30, loyalty=80, caution=60))
        g.call("recordSocial", eventId="p-loki", tick=0, actorId="loki", kind="personality",
               personality=dict(honesty=30, selfInterest=85, loyalty=20, caution=40))

        g.call("defineSettlement", eventId="s-a", tick=0, siteId="alpha", kind="settlement")
        g.call("defineSettlement", eventId="s-b", tick=0, siteId="beta", kind="settlement")
        g.call("defineRoute", eventId="rt-fast", tick=0, routeId="r-fast", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=2, travelTicks=4)
        g.call("defineRoute", eventId="rt-slow", tick=0, routeId="r-slow", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=6, travelTicks=10)

        # Honest personality blocks fabricated false claims:
        assert "honesty" in denied(g, "sendDelayedMessage", eventId="bad-lie-a", tick=0, senderId="alice",
                                     recipientId="bob", fromSiteId="alpha", toSiteId="beta", routeId="r-fast",
                                     subject="grain", predicate="supply", value="shortage", isFalseClaim=True).lower()

        # Private / withdrawn reports cannot be relayed via courier:
        g.call("recordSocial", eventId="see-priv", tick=1, actorId="alice", kind="see",
               subject="vault", predicate="code", value="open", private=True, confidence=95)
        denied(g, "sendDelayedMessage", eventId="bad-priv", tick=1, senderId="alice", recipientId="bob",
               fromSiteId="alpha", toSiteId="beta", routeId="r-fast", sourceEventId="see-priv")

        g.call("recordSocial", eventId="see-ret", tick=1, actorId="alice", kind="see",
               subject="bridge", predicate="state", value="cracked", confidence=85)
        g.call("recordSocial", eventId="ret-1", tick=1, actorId="alice", kind="withdraw", reference="see-ret")
        denied(g, "sendDelayedMessage", eventId="bad-ret", tick=1, senderId="alice", recipientId="bob",
               fromSiteId="alpha", toSiteId="beta", routeId="r-fast", sourceEventId="see-ret")

        # True origin event at tick 1, slow relay dispatched at tick 2 (arrives tick 8) + Chronicle POV check:
        g.call("observe", eventId="ev-true", tick=1, witnesses=["alice"], text="Alpha harvest is bountiful.")
        g.call("recordSocial", eventId="see-true", tick=1, actorId="alice", kind="see",
               subject="harvest", predicate="state", value="bountiful", confidence=95)
        g.call("recordChronicle", entryId="chr-1", tick=1, kind="event", salience=80,
               summary="Alpha harvest observed bountiful", actors=["alice"], site="alpha",
               visibility="witnessed", evidenceIds=["see-true"], witnesses=["alice"])
        # At tick 1, bob at beta cannot see witnessed chronicle chr-1:
        assert not g.call("explainChronicle", view="actor", actorId="bob", entryId="chr-1", asOfTick=1)["found"]

        assert g.call("sendDelayedMessage", eventId="msg-true-slow", tick=2, senderId="alice", recipientId="bob",
                      fromSiteId="alpha", toSiteId="beta", routeId="r-slow", sourceEventId="see-true",
                      chronicleEntryId="chr-1")["applied"]

        # Dishonest loki sends fast false claim at tick 2 (arrives tick 4!) to carol and dave:
        assert g.call("sendDelayedMessage", eventId="msg-false-c", tick=2, senderId="loki", recipientId="carol",
                      fromSiteId="alpha", toSiteId="beta", routeId="r-fast", subject="harvest", predicate="state",
                      value="ruined", confidence=95, isFalseClaim=True)["applied"]
        assert g.call("sendDelayedMessage", eventId="msg-false-d", tick=2, senderId="loki", recipientId="dave",
                      fromSiteId="alpha", toSiteId="beta", routeId="r-fast", subject="harvest", predicate="state",
                      value="ruined", confidence=95, isFalseClaim=True)["applied"]

        # Slow stale false rumor queued at tick 3 (arrives tick 9!) before advancing to tick 4:
        assert g.call("sendDelayedMessage", eventId="msg-slow-stale-d", tick=3, senderId="loki", recipientId="dave",
                      fromSiteId="alpha", toSiteId="beta", routeId="r-slow", subject="harvest", predicate="state",
                      value="plague", confidence=99, isFalseClaim=True)["applied"]

        # Destination firsthand observation by carol at tick 3 (truth: abundant, newer than originTick 2):
        g.call("recordSocial", eventId="carol-local", tick=3, actorId="carol", kind="see",
               subject="harvest", predicate="state", value="abundant", confidence=90)
        # Local firsthand observation by dave at tick 5 (after false claim arrives at tick 4!):
        d4 = g.call("deliverDelayedMessages", eventId="del-t4", tick=4)
        assert set(d4["deliveredMessageIds"]) == {"msg-false-c", "msg-false-d"}

        # Firsthand destination truth on carol (Observed 3 >= rumor Observed 2) is NEVER erased:
        carol_beliefs = {b["predicate"]: b["value"] for b in g.call("socialStatus", actorId="carol", subject="harvest")["beliefs"]}
        assert carol_beliefs["state"] == "abundant"

        # Dave received fast false rumor at tick 4:
        dave_beliefs4 = {b["predicate"]: b["value"] for b in g.call("socialStatus", actorId="dave", subject="harvest")["beliefs"]}
        assert dave_beliefs4["state"] == "ruined"
        # World memory was NOT polluted with fake observation:
        assert g.call("recall", actorId="dave") == []

        # Newer local truth by dave at tick 5 immediately supersedes the fast rumor:
        g.call("recordSocial", eventId="dave-local", tick=5, actorId="dave", kind="see",
               subject="harvest", predicate="state", value="healthy", confidence=92)
        dave_beliefs5 = {b["predicate"]: b["value"] for b in g.call("socialStatus", actorId="dave", subject="harvest")["beliefs"]}
        assert dave_beliefs5["state"] == "healthy"

        d8 = g.call("deliverDelayedMessages", eventId="del-t8", tick=8)
        assert "msg-true-slow" in d8["deliveredMessageIds"]
        bob_msg = g.call("networkStatus", messageId="msg-true-slow")["messages"][0]
        assert bob_msg["observedOriginTick"] == 1 and bob_msg["sendTick"] == 2 and bob_msg["deliveredTick"] == 8
        bob_beliefs = {b["predicate"]: b["value"] for b in g.call("socialStatus", actorId="bob", subject="harvest")["beliefs"]}
        assert bob_beliefs["state"] == "bountiful"

        d9 = g.call("deliverDelayedMessages", eventId="del-t9", tick=9)
        assert "msg-slow-stale-d" in d9["deliveredMessageIds"]
        # Stale arriving rumor (Observed=3) cannot outrank dave's newer firsthand truth (Observed=5)!
        dave_beliefs9 = {b["predicate"]: b["value"] for b in g.call("socialStatus", actorId="dave", subject="harvest")["beliefs"]}
        assert dave_beliefs9["state"] == "healthy"

        # Courier retraction clears bob's received report cleanly upon delivery:
        assert g.call("sendDelayedMessage", eventId="msg-retract-b", tick=9, senderId="alice", recipientId="bob",
                      fromSiteId="alpha", toSiteId="beta", routeId="r-fast", retracts="msg-true-slow")["applied"]
        d11 = g.call("deliverDelayedMessages", eventId="del-t11", tick=11)
        assert "msg-retract-b" in d11["deliveredMessageIds"]
        assert g.call("socialStatus", actorId="bob", subject="harvest")["beliefs"] == []


def test_settlement_signals_and_br2_continuity(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "net-br2",
        ["identity", "economy", "commerce", "social", "institutions", "markets", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
        encoding="br2",
        compaction=dict(retainObservations=2, retainTransfers=2, retainUses=2),
    )
    with GameConnection(cfg, slot) as g:
        for a in ("mayor", "trader", "mob", "buyer"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            g.call("openAccount", account=a, currency="coin", amount=1000)
        g.call("recordLifecycle", eventId="lc-m", tick=0, actorId="mob", kind="seed", homeSite="alpha")
        g.call("recordSocial", eventId="f-c", tick=0, actorId="mayor", kind="found", subject="civic")
        g.call("recordSocial", eventId="j-c", tick=0, actorId="buyer", kind="join", subject="civic")
        g.call("recordSocial", eventId="j-c2", tick=0, actorId="trader", kind="join", subject="civic")
        g.call("recordSocial", eventId="s-c", tick=0, actorId="buyer", kind="support", subject="civic", other="mayor")
        g.call("recordSocial", eventId="s-c2", tick=0, actorId="trader", kind="support", subject="civic", other="mayor")
        g.call("trade", eventId="stk-1", kind="stock", actorId="trader", tick=0, site="alpha", good="grain", units=20)
        g.call("configureMarket", eventId="mk-1", tick=0, site="alpha", good="grain", basePrice=10,
               minPrice=5, maxPrice=50, stepBps=1000)
        g.call("recordMarketSignal", eventId="ms-1", tick=0, site="alpha", good="grain", kind="shortage", units=10)

        g.call("defineSettlement", eventId="s-a", tick=0, siteId="alpha", kind="settlement")
        g.call("defineSettlement", eventId="s-b", tick=0, siteId="beta", kind="port")
        g.call("defineRoute", eventId="r-1", tick=0, routeId="r1", fromSiteId="alpha", toSiteId="beta",
               latencyTicks=2, travelTicks=4)
        g.call("setSettlementRelation", eventId="rel-1", tick=0, actorId="mayor", fromSiteId="alpha", toSiteId="beta",
               kind="treaty", bilateral=True)
        g.call("dispatchCaravan", eventId="d-1", tick=0, caravanId="c-sig", routeId="r1", fromSiteId="alpha",
               toSiteId="beta", leaderId="trader", migrantIds=["mob"],
               cargo=[dict(lotId="stk-1", good="grain", units=20, ownerId="trader")],
               coinEscrow=100, coinAccount="trader")
        g.call("recordSocial", eventId="see-s", tick=0, actorId="buyer", kind="see",
               subject="grain", predicate="need", value="high", confidence=80)
        g.call("sendDelayedMessage", eventId="m-sig", tick=0, senderId="buyer", recipientId="mayor",
               fromSiteId="alpha", toSiteId="beta", routeId="r1", sourceEventId="see-s")

        # Generate host transfers to exercise br2 compaction:
        for i in range(6):
            g.call("transfer", eventId=f"hx-{i}", **{"from": "mayor", "to": "buyer", "amount": 5})

        sig = g.call("settlementSignals")
        by_site = {s["siteId"]: s for s in sig["settlements"]}
        assert by_site["alpha"]["marketStressScore"] > 0
        assert by_site["alpha"]["outboundCaravans"] == 1
        assert by_site["beta"]["inboundCaravans"] == 1
        assert by_site["beta"]["pendingInboundMessages"] == 1
        assert by_site["alpha"]["activeTreaties"] >= 1
        pre_dig = g.call("networkStatus")["networkDigest"]
        g.call("save")

    with GameConnection(cfg, slot) as g:
        assert g.call("networkStatus")["networkDigest"] == pre_dig
        assert g.call("arriveCaravan", eventId="a-sig", tick=4, caravanId="c-sig")["applied"]
        post_sig = g.call("settlementSignals")
        by_site2 = {s["siteId"]: s for s in post_sig["settlements"]}
        assert by_site2["beta"]["activePopulation"] == 1
        assert by_site2["beta"]["arrivedCaravans"] == 1


def test_cross_module_transit_guards_live_and_parked_and_tamper_vectors(
    root: Path, dotnet: str, GameConnection
) -> None:
    cfg, slot = _cfg(
        root, "net-guards",
        ["identity", "economy", "commerce", "social", "institutions", "behavior", "skills", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(cfg, slot) as g:
        for a in ("leader", "escort", "mig", "heir", "other", "master"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=a, currency="coin", amount=1000)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="meal", capacity=10)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="haven", targets=[], neighbors=[])])
        for a in ("leader", "escort", "mig", "other", "master"):
            g.call("addNeed", actorId=a, needId="rest", level=90)
        g.call("recordLifecycle", eventId="lc-m", tick=0, actorId="mig", kind="seed", homeSite="haven")
        g.call("recordLifecycle", eventId="lc-l", tick=0, actorId="leader", kind="seed", homeSite="haven")
        g.call("recordSocial", eventId="f-g", tick=0, actorId="leader", kind="found", subject="town")
        g.call("recordSocial", eventId="j-g", tick=0, actorId="heir", kind="join", subject="town")
        g.call("recordSocial", eventId="j-g2", tick=0, actorId="other", kind="join", subject="town")
        g.call("recordSocial", eventId="s-g", tick=0, actorId="heir", kind="support", subject="town", other="leader")
        g.call("recordSocial", eventId="s-g2", tick=0, actorId="other", kind="support", subject="town", other="leader")
        g.call("openAccount", account="town-bank", currency="coin", amount=0)
        g.call("govern", eventId="ch-t", group="town", actorId="leader", kind="charter",
               account="town-bank", site="haven", tick=0)
        g.call("govern", eventId="dep-l", group="town", actorId="leader", kind="dependent", other="heir", tick=0)
        g.call("govern", eventId="nom-l", group="town", actorId="leader", kind="nominate", other="heir", tick=0)
        g.call("govern", eventId="mat-l", group="town", actorId="leader", kind="mature", other="heir", tick=0)
        g.call("govern", eventId="acc-l", group="town", actorId="heir", kind="acceptEstate", other="leader",
               reference="nom-l", tick=0)
        g.call("startApprenticeship", eventId="app-1", tick=0, contractId="app1", masterId="master",
               apprenticeId="escort", skillDomain="trade", site="haven", targetShifts=3)
        g.call("createCrewProject", eventId="cp-1", tick=0, projectId="cp1", coordinatorId="other", title="Build",
               stages=[dict(stageId="st1", skillDomain="trade", minSkillLevel=0, site="haven")])
        g.call("assignCrewMember", eventId="as-1", tick=0, projectId="cp1", stageId="st1", actorId="escort", assignedBy="other")
        g.call("trade", eventId="wk-raw", kind="stock", actorId="other", tick=0, site="haven", good="clay", units=24)
        g.call("trade", eventId="wk-tool", kind="stock", actorId="other", tick=0, site="haven", good="tool", units=1)
        g.call("trade", eventId="wk-permit", kind="workshop", actorId="other", tick=0, reference="wk-raw", tool="wk-tool",
               site="haven", good="brick", price=12, units=5, wage=3, unitCost=1, waste=1, due=50)
        g.call("trade", eventId="wk-apply", kind="applyWork", actorId="escort", tick=0, site="haven", good="brick",
               units=5, wage=2, due=50)
        g.call("trade", eventId="wk-short", kind="shortage", actorId="heir", tick=0, site="haven", good="brick", units=5)
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        g.call("defineSettlement", eventId="s-1", tick=1, siteId="haven", kind="settlement")
        g.call("defineSettlement", eventId="s-2", tick=1, siteId="out", kind="outpost")
        g.call("defineRoute", eventId="r-1", tick=1, routeId="r1", fromSiteId="haven", toSiteId="out",
               latencyTicks=2, travelTicks=5)
        g.call("dispatchCaravan", eventId="d-g", tick=1, caravanId="car-g", routeId="r1", fromSiteId="haven",
               toSiteId="out", leaderId="leader", escortIds=["escort"], migrantIds=["mig"],
               coinEscrow=50, coinAccount="leader")

        # Live transit guards across Autonomy, Skills, Workshops, Social.exit, RetireActor, SettleEstate, Lifecycle:
        denied(g, "trade", eventId="t-blk", kind="stock", actorId="leader", tick=1, site="haven", good="grain", units=5)
        denied(g, "chooseAction", actorId="escort", tick=1, opportunities=[])
        denied(g, "enrollActor", actorId="escort", home="haven")
        denied(g, "retireActor", eventId="ret-blk", actorId="escort", tick=1, reason="away")
        denied(g, "recordSocial", eventId="exit-blk", tick=1, actorId="leader", kind="exit")
        denied(g, "govern", eventId="est-blk", group="town", actorId="leader", kind="settleEstate", other="heir",
               reference="nom-l", amount=10, tick=1)
        denied(g, "recordLifecycle", eventId="mig-arr-blk", tick=1, actorId="mig", kind="arrive", homeSite="haven")
        denied(g, "recordLifecycle", eventId="ldr-die-blk", tick=1, actorId="leader", kind="death")
        denied(g, "recordLifecycle", eventId="esc-mig-blk", tick=1, actorId="escort", kind="migrate")
        denied(g, "completeApprenticeshipShift", eventId="sh-blk", tick=1, contractId="app1", site="haven")
        denied(g, "completeCrewStage", eventId="cs-blk", tick=1, projectId="cp1", stageId="st1", actorId="escort")
        ws_plan = g.call("planWorkshop", eventId="ws-blk", tick=1, site="haven", good="brick")
        assert ws_plan["state"] == "idle" and ws_plan.get("batch") is None

        # Park network mid-session -> in-transit participants STILL protected by parkedNetworkTransit, and Workday cannot backdate history:
        g.call("configure", version=1, world="net-guards",
               enable=["identity", "economy", "commerce", "social", "institutions", "behavior", "skills"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"])
        denied(g, "chooseAction", actorId="escort", tick=1, opportunities=[])
        denied(g, "recordSocial", eventId="exit-park-blk", tick=1, actorId="leader", kind="exit")
        denied(g, "retireActor", eventId="ret-park-blk", actorId="escort", tick=1, reason="away")
        denied(g, "govern", eventId="est-park-blk", group="town", actorId="leader", kind="settleEstate", other="heir",
               reference="nom-l", amount=10, tick=1)
        denied(g, "recordLifecycle", eventId="park-arr-blk", tick=1, actorId="mig", kind="arrive", homeSite="haven")
        g.call("configure", version=1, world="net-guards",
               enable=["identity", "economy", "workday", "commerce", "social", "institutions", "behavior", "skills"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"])
        denied(g, "setupWorkday", residents=[dict(actor="escort", account="escort", home="haven")], routes=[], meals=[])

        # Re-enable network and save for tamper tests:
        g.call("configure", version=1, world="net-guards",
               enable=["identity", "economy", "commerce", "social", "institutions", "behavior", "skills", "network"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"])
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    good_obj = json.loads(rest[32:])

    # Tamper 1: summary digest mismatch:
    t1 = json.loads(json.dumps(good_obj))
    t1["network"]["summary"]["networkDigest"] = "0" * 64
    b1, s1 = _seal_plain(t1)
    p1 = root / "tamper-net-digest.sim"
    p1.write_bytes(b1)
    _rejected_open(root, dotnet, cfg, p1, s1, "tampered-network-digest")

    # Tamper 2: orphaned caravan payment without network module state:
    t2 = json.loads(json.dumps(good_obj))
    t2["network"] = None
    b2, s2 = _seal_plain(t2)
    p2 = root / "tamper-orphan-caravan.sim"
    p2.write_bytes(b2)
    _rejected_open(root, dotnet, cfg, p2, s2, "orphaned-caravan-without-network")

    # Tamper 3: external arrive inserted for in-transit migrant:
    t3 = json.loads(json.dumps(good_obj))
    t3["lifecycle"]["events"].append({"eventId": "rogue-arr", "tick": 1, "actorId": "mig", "kind": "arrive", "homeSite": "haven"})
    b3, s3 = _seal_plain(t3)
    p3 = root / "tamper-rogue-arrive.sim"
    p3.write_bytes(b3)
    _rejected_open(root, dotnet, cfg, p3, s3, "rogue-arrive-while-in-transit")

    # Tamper 4: SocialCount out of order:
    t4 = json.loads(json.dumps(good_obj))
    t4["network"]["events"][0]["socialCount"] = 99
    b4, s4 = _seal_plain(t4)
    p4 = root / "tamper-social-count.sim"
    p4.write_bytes(b4)
    _rejected_open(root, dotnet, cfg, p4, s4, "bad-social-count")

    # Clean reopen still advances behavior clock and arrives caravan cleanly at tick 6:
    with GameConnection(cfg, slot) as g:
        g.call("advanceAutonomy", until=6, budget=10, batch=2)
        assert g.call("arriveCaravan", eventId="a-g", tick=6, caravanId="car-g")["applied"]
        assert g.call("trade", eventId="wk-wd", kind="withdrawWork", actorId="escort", tick=6, reference="wk-apply")["applied"]
        assert g.call("recordSocial", eventId="exit-after", tick=6, actorId="escort", kind="exit")["applied"]


def test_round1_diplomacy_custody_retractions_and_deception(root: Path, dotnet: str, GameConnection) -> None:
    # Covers H1, H2 (commerce.Tick preflight), H3, M1, L1, L2, L3, L5:
    cfg, slot = _cfg(
        root, "net-round1-core",
        ["identity", "economy", "commerce", "social", "memory", "chronicle", "institutions", "markets", "affect", "coalitions", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses"],
    )
    large_escrow = 1_000_000_000_000_000_000  # large_escrow * 2500 overflows Int64 without Int128
    with GameConnection(cfg, slot) as g:
        for a, bal in (("leadA", 5000), ("leadB", 5000), ("liar", 5000), ("victim", 5000),
                       ("rogue", 5000), ("rich", 2_000_000_000_000_000_000), ("taxB", 0)):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=a, currency="coin", amount=bal)
            g.call("registerActor", actorId=a)
        g.call("recordLifecycle", eventId="r1-lc-va", tick=0, actorId="victim", kind="seed", homeSite="siteB")
        g.call("recordLifecycle", eventId="r1-lc-la", tick=0, actorId="leadA", kind="seed", homeSite="siteA")

        # Authority groups on A (leadA), B (leadB), and C (leadA) with >=2/3 member support:
        g.call("recordSocial", eventId="r1-fa", tick=0, actorId="leadA", kind="found", subject="gA")
        g.call("recordSocial", eventId="r1-ja1", tick=0, actorId="rich", kind="join", subject="gA")
        g.call("recordSocial", eventId="r1-ja2", tick=0, actorId="rogue", kind="join", subject="gA")
        g.call("recordSocial", eventId="r1-sa-v1", tick=0, actorId="rich", kind="support", subject="gA", other="leadA")
        g.call("recordSocial", eventId="r1-sa-v2", tick=0, actorId="rogue", kind="support", subject="gA", other="leadA")

        g.call("recordSocial", eventId="r1-fb", tick=0, actorId="leadB", kind="found", subject="gB")
        g.call("recordSocial", eventId="r1-jb1", tick=0, actorId="victim", kind="join", subject="gB")
        g.call("recordSocial", eventId="r1-jb2", tick=0, actorId="rich", kind="join", subject="gB")
        g.call("recordSocial", eventId="r1-sb-v1", tick=0, actorId="victim", kind="support", subject="gB", other="leadB")
        g.call("recordSocial", eventId="r1-sb-v2", tick=0, actorId="rich", kind="support", subject="gB", other="leadB")

        g.call("recordSocial", eventId="r1-fc", tick=0, actorId="leadA", kind="found", subject="gC")
        g.call("recordSocial", eventId="r1-jc1", tick=0, actorId="victim", kind="join", subject="gC")
        g.call("recordSocial", eventId="r1-jc2", tick=0, actorId="rogue", kind="join", subject="gC")
        g.call("recordSocial", eventId="r1-sc-v1", tick=0, actorId="victim", kind="support", subject="gC", other="leadA")
        g.call("recordSocial", eventId="r1-sc-v2", tick=0, actorId="rogue", kind="support", subject="gC", other="leadA")
        g.call("recordSocial", eventId="r1-p-liar", tick=0, actorId="liar", kind="personality",
               personality=dict(honesty=20, selfInterest=90, loyalty=10, caution=30))
        g.call("recordSocial", eventId="r1-p-vic", tick=0, actorId="victim", kind="personality",
               personality=dict(honesty=95, selfInterest=20, loyalty=80, caution=60))

        g.call("defineSettlement", eventId="r1-sa", tick=0, siteId="siteA", kind="settlement", authorityGroup="gA")
        g.call("defineSettlement", eventId="r1-sb", tick=0, siteId="siteB", kind="settlement", authorityGroup="gB", tariffAccount="taxB")
        g.call("defineSettlement", eventId="r1-sc", tick=0, siteId="siteC", kind="outpost", authorityGroup="gC")
        g.call("defineRoute", eventId="r1-slow", tick=0, routeId="rt-slow", fromSiteId="siteA", toSiteId="siteB",
               latencyTicks=10, travelTicks=12, tariffBps=2500)
        g.call("defineRoute", eventId="r1-fast", tick=0, routeId="rt-fast", fromSiteId="siteA", toSiteId="siteB",
               latencyTicks=2, travelTicks=5, tariffBps=500)
        g.call("defineRoute", eventId="r1-ac", tick=0, routeId="rt-ac", fromSiteId="siteA", toSiteId="siteC",
               latencyTicks=2, travelTicks=4)

        # H1: leadA cannot force bilateral relation onto B (different authorityGroup gB), but unilateral A->B and mutual A<->C succeed:
        assert "gb" in denied(g, "setSettlementRelation", eventId="r1-h1-bad", tick=0, actorId="leadA",
                              fromSiteId="siteA", toSiteId="siteB", kind="embargo", bilateral=True).lower()
        assert g.call("setSettlementRelation", eventId="r1-uni-ok", tick=0, actorId="leadA",
                      fromSiteId="siteA", toSiteId="siteB", kind="treaty", bilateral=False, tariffBpsOverride=100)["applied"]
        assert g.call("setSettlementRelation", eventId="r1-bi-ok", tick=0, actorId="leadA",
                      fromSiteId="siteA", toSiteId="siteC", kind="treaty", bilateral=True, tariffBpsOverride=0)["applied"]
        # Clear A->B back to neutral so rt-slow's 2500 bps applies for L1 test:
        assert g.call("setSettlementRelation", eventId="r1-neu-ok", tick=0, actorId="leadA",
                      fromSiteId="siteA", toSiteId="siteB", kind="neutral", bilateral=False)["applied"]
        # L3: neutral relation with tariffBpsOverride must be rejected:
        denied(g, "setSettlementRelation", eventId="r1-l3-neu", tick=0, actorId="leadA",
               fromSiteId="siteA", toSiteId="siteB", kind="neutral", tariffBpsOverride=100)

        # L3/L5 market signal at tick=1 so historical signal comparison has tick=1 vs tick=6 differences:
        g.call("configureMarket", eventId="r1-mkt", tick=1, site="siteB", good="grain",
               basePrice=100, minPrice=50, maxPrice=400, stepBps=1000)
        g.call("recordMarketSignal", eventId="r1-sig1", tick=1, site="siteB", good="grain", kind="shortage", units=5)

        # L1 + L2: Int128 tariff arithmetic on huge escrow & reject CoinLossAccount == CoinAccount:
        assert g.call("dispatchCaravan", eventId="r1-d-big", tick=1, caravanId="car-big", routeId="rt-slow",
                      fromSiteId="siteA", toSiteId="siteB", leaderId="rich",
                      coinEscrow=large_escrow, coinAccount="rich")["applied"]
        denied(g, "reportCaravanEvent", eventId="r1-l2-self", tick=2, caravanId="car-big", kind="loss",
               coinLost=100, coinLossAccount="rich")
        # L3: dispatch caravan for message ETA sync & fast retraction tests (starts at tick=2, ETA=7):
        g.call("recordSocial", eventId="r1-see-br", tick=2, actorId="rogue", kind="see",
               subject="bridge-7", predicate="status", value="closed", until=50, confidence=90)
        assert g.call("dispatchCaravan", eventId="r1-d-h3", tick=2, caravanId="car-h3", routeId="rt-fast",
                      fromSiteId="siteA", toSiteId="siteB", leaderId="leadA", coinEscrow=100, coinAccount="leadA")["applied"]
        assert g.call("sendDelayedMessage", eventId="r1-m-slow", tick=2, senderId="rogue", recipientId="victim",
                      fromSiteId="siteA", toSiteId="siteB", caravanId="car-h3", sourceEventId="r1-see-br")["applied"]
        # L3: attaching caravan mail at tick > dispatchTick must be rejected:
        denied(g, "sendDelayedMessage", eventId="r1-l3-latecar", tick=3, senderId="rogue", recipientId="victim",
               fromSiteId="siteA", toSiteId="siteB", caravanId="car-h3", sourceEventId="r1-see-br")
        # L3: delay car-h3 by 4 -> attached message ScheduledArrivalTick updates from 7 to 11:
        assert g.call("reportCaravanEvent", eventId="r1-h3-del", tick=3, caravanId="car-h3", kind="delay", delayTicks=4)["applied"]
        m_slow_view = g.call("networkStatus", messageId="r1-m-slow")["messages"][0]
        assert m_slow_view["scheduledArrivalTick"] == 11, m_slow_view
        # L3: retracts with incompatible fields rejected:
        denied(g, "sendDelayedMessage", eventId="r1-l3-retfld", tick=3, senderId="rogue", recipientId="victim",
               fromSiteId="siteA", toSiteId="siteB", routeId="rt-fast", retracts="r1-m-slow", subject="bridge-7")
        # H3: fast courier retraction sent at tick=3 (arrives tick=5 before slow caravan ETA=11):
        assert g.call("sendDelayedMessage", eventId="r1-m-ret", tick=3, senderId="rogue", recipientId="victim",
                      fromSiteId="siteA", toSiteId="siteB", routeId="rt-fast", retracts="r1-m-slow")["applied"]

        d_t5 = g.call("deliverDelayedMessages", eventId="r1-del5", tick=5)
        assert d_t5["deliveredMessageIds"] == ["r1-m-ret"]

        # Signals at tick=5 before market surge & arrival:
        sig_t5 = {s["siteId"]: s for s in g.call("settlementSignals", asOfTick=5)["settlements"]}

        # Escalate siteB stress, arrive car-h3 at tick=11 -> slow target must become "retracted", never in beliefs!
        g.call("recordMarketSignal", eventId="r1-sig6", tick=6, site="siteB", good="grain", kind="shortage", units=20)
        assert g.call("arriveCaravan", eventId="r1-a-h3", tick=11, caravanId="car-h3")["applied"]
        assert g.call("deliverDelayedMessages", eventId="r1-del11", tick=11)["deliveredMessageIds"] == []
        m_slow_after = g.call("networkStatus", messageId="r1-m-slow")["messages"][0]
        assert m_slow_after["status"] == "retracted", m_slow_after
        assert not any(b["subject"] == "bridge-7" for b in g.call("socialStatus", actorId="victim", subject="bridge-7")["beliefs"])

        # Complete large caravan at tick=13 (1 + 12) and check exact Int128 tariff & payout:
        assert g.call("arriveCaravan", eventId="r1-a-big", tick=13, caravanId="car-big")["applied"]
        big_view = g.call("networkStatus", caravanId="car-big")["caravans"][0]
        assert big_view["tariffPaid"] == 250_000_000_000_000_000
        assert big_view["payoutCoin"] == 750_000_000_000_000_000
        assert g.call("balance", accountId="taxB")["amount"] == 250_000_000_000_000_005

        # L3 historical signals at asOfTick=5 differ from tick=13:
        sig_t5_late = {s["siteId"]: s for s in g.call("settlementSignals", asOfTick=5)["settlements"]}
        assert sig_t5_late["siteB"] == sig_t5["siteB"]
        sig_now = {s["siteId"]: s for s in g.call("settlementSignals")["settlements"]}
        assert sig_now["siteB"]["marketStressScore"] > sig_t5_late["siteB"]["marketStressScore"]
        assert sig_t5_late["siteB"]["arrivedCaravans"] == 0 and sig_now["siteB"]["arrivedCaravans"] == 2

        # M1: courier FalseClaim integrates with Social.deceptions, blocks relay/norm/affect until exposed, supports expose + socialVeracity:
        g.call("formCoalition", eventId="r1-cf", tick=13, coalitionId="civic-watch", founderId="victim", kind="guild", site="siteB")
        g.call("defineNorm", eventId="r1-dn", tick=13, normId="n-conduct", kind="conduct",
               trustPenalty=15, affinityPenalty=10, ostracismThreshold=2, description="Fair dealing")
        assert g.call("sendDelayedMessage", eventId="r1-m-lie", tick=13, senderId="liar", recipientId="victim",
                      fromSiteId="siteA", toSiteId="siteB", routeId="rt-fast",
                      subject="rogue", predicate="conduct", value="thief", until=40, isFalseClaim=True)["applied"]
        d_t15 = g.call("deliverDelayedMessages", eventId="r1-del15", tick=15)
        assert d_t15["deliveredMessageIds"] == ["r1-m-lie"]
        courier_soc_id = d_t15["socialEventIds"][0]
        msg_lie_origin = g.call("networkStatus", messageId="r1-m-lie")["messages"][0]["msgOrigin"]

        ver = g.call("socialVeracity", eventId=courier_soc_id)
        assert ver["classification"] == "fabrication" and ver["motive"] == "courier" and not ver["exposed"]
        # Honest victim cannot relay courier deception onward:
        denied(g, "sendDelayedMessage", eventId="r1-m-relay", tick=15, senderId="victim", recipientId="leadA",
               fromSiteId="siteB", toSiteId="siteA", routeId="rt-fast", sourceEventId=msg_lie_origin)
        # Unexposed courier lie cannot smear rogue via norms or affect (even without site filter):
        denied(g, "reportNormBreach", eventId="r1-nb-lie", tick=15, normId="n-conduct", observerId="victim",
               offenderId="rogue", evidenceId=msg_lie_origin)
        denied(g, "recordAffect", eventId="r1-af-lie", tick=15, actorId="victim", kind="betrayal",
               evidenceId=msg_lie_origin, otherActorId="rogue")

        # Victim gets contradicting firsthand observation and exposes liar via msgOrigin!
        g.call("recordSocial", eventId="r1-vic-see", tick=16, actorId="victim", kind="see",
               subject="rogue", predicate="conduct", value="honest", until=40)
        assert g.call("recordSocial", eventId="r1-exp", tick=16, actorId="victim", kind="expose",
                      other="liar", reference=msg_lie_origin)["applied"]
        ver_after = g.call("socialVeracity", eventId=courier_soc_id)
        assert ver_after["exposed"] is True, ver_after
        assert g.call("reportNormBreach", eventId="r1-nb-liar", tick=16, normId="n-conduct", observerId="victim",
                      offenderId="liar", evidenceId=msg_lie_origin)["applied"]
        assert any(
            c["kind"] == "betrayal" and c.get("otherActorId") == "liar"
            for c in g.call("affectStatus", actorId="victim")["actors"][0]["visibleCauses"]
        )

        # H2: advance commerce clock past network tick, verify stale dispatch fails atomically without stranding escrow!
        g.call("trade", eventId="r1-stk-20", kind="stock", actorId="leadA", tick=20, site="siteA", good="iron", units=5)
        pre_bal = g.call("balance", accountId="leadA")["amount"]
        assert "commerce" in denied(g, "dispatchCaravan", eventId="r1-d-stalecomm", tick=17, caravanId="car-stale",
                                    routeId="rt-fast", fromSiteId="siteA", toSiteId="siteB", leaderId="leadA",
                                    coinEscrow=200, coinAccount="leadA").lower()
        assert g.call("balance", accountId="leadA")["amount"] == pre_bal

        # L5: reject chronicleEntryId referencing a chronicle entry whose tick postdates the network event:
        g.call("recordSocial", eventId="r1-see-f", tick=20, actorId="leadA", kind="see",
               subject="pass", predicate="status", value="snow", until=50)
        g.call("recordChronicle", entryId="chr-future", tick=30, kind="event", salience=60,
               summary="Future storm forecast", actors=["leadA"], site="siteA",
               visibility="witnessed", evidenceIds=["r1-see-f"], witnesses=["leadA"])
        denied(g, "setSettlementRelation", eventId="r1-l5-bad", tick=21, actorId="leadA",
               fromSiteId="siteA", toSiteId="siteC", kind="embargo", chronicleEntryId="chr-future")
        g.call("save")

    # Verify save/reopen parity plus tampered future chronicle ref rejection:
    _, rest = slot.read_bytes().split(b"\n", 1)
    good_obj = json.loads(rest[32:])
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        assert g.call("socialVeracity", eventId=courier_soc_id)["exposed"] is True
        assert g.call("networkStatus", messageId="r1-m-slow")["messages"][0]["status"] == "retracted"

    # Rebind valid chr-at-t25 on a fresh save and tamper its chronicle entry tick to postdate relation:
    cfg_chr, slot_chr = _cfg(root, "net-round1-chr", ["identity", "social", "memory", "chronicle", "network"], ["actorIds", "witnesses"])
    with GameConnection(cfg_chr, slot_chr) as g:
        g.call("bindActor", actorId="l1", hostKey="l1", kind="person", capabilities=["witness"])
        g.call("recordSocial", eventId="c-f", tick=2, actorId="l1", kind="found", subject="g1")
        g.call("recordSocial", eventId="c-see", tick=2, actorId="l1", kind="see", subject="x", predicate="p", value="v")
        g.call("recordChronicle", entryId="chr-ok", tick=2, kind="event", salience=50, summary="s",
               actors=["l1"], visibility="witnessed", evidenceIds=["c-see"], witnesses=["l1"])
        g.call("defineSettlement", eventId="c-s1", tick=2, siteId="n1")
        g.call("defineSettlement", eventId="c-s2", tick=2, siteId="n2")
        g.call("setSettlementRelation", eventId="c-rel", tick=3, actorId="l1", fromSiteId="n1", toSiteId="n2",
               kind="treaty", chronicleEntryId="chr-ok")
        g.call("save")
    _, crest = slot_chr.read_bytes().split(b"\n", 1)
    bad_chr = json.loads(crest[32:])
    bad_chr["chronicle"]["entries"][0]["tick"] = 99
    bc, sc = _seal_plain(bad_chr)
    pc = root / "tamper-chr-tick.sim"
    pc.write_bytes(bc)
    _rejected_open(root, dotnet, cfg_chr, pc, sc, "chronicle-postdates-network")


def test_round1_guards_tamper_and_parked_estate_m2_m6(root: Path, dotnet: str, GameConnection) -> None:
    # Covers M2, M3, M4, M5, M6, H2(3) UsesAccount estate guard + legal post-arrival estate reopen, L4:
    # 1) L4: External caravan: / caravanAbort: lifecycle reasons rejected even when network module is disabled:
    cfg_dis, slot_dis = _cfg(root, "net-l4-dis", ["identity"], ["actorIds"])
    with GameConnection(cfg_dis, slot_dis) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="person")
        g.call("recordLifecycle", eventId="l4-s", tick=0, actorId="a1", kind="seed", homeSite="h")
        denied(g, "recordLifecycle", eventId="l4-b1", tick=1, actorId="a1", kind="migrate", reason="caravan:spoof")
        denied(g, "recordLifecycle", eventId="l4-b2", tick=1, actorId="a1", kind="arrive", reason="caravanAbort:spoof")

    # 2) Full cross-module guards (M2, M3, M4, M5, M6, UsesAccount):
    cfg, slot = _cfg(
        root, "net-round1-guards",
        ["identity", "economy", "commerce", "social", "memory", "retrieval", "institutions", "behavior", "deliberation", "skills", "markets", "affect", "workday", "network"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses", "opportunities", "actionOutcomes"],
        retrieval_domains=["skill", "lore"],
    )
    with GameConnection(cfg, slot) as g:
        actors = ("lead", "esc", "mig", "dep", "other", "taxOwner", "heir", "otherHeir", "master", "wit", "worker")
        for a in actors:
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=a, currency="coin", amount=1000)
            g.call("registerActor", actorId=a)
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="meal", capacity=10)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="haven", targets=[], neighbors=[]),
                                                        dict(siteId="out", targets=[], neighbors=[])])
        for a in actors:
            g.call("addNeed", actorId=a, needId="rest", level=90)
        for a in ("lead", "esc", "mig", "dep", "taxOwner", "master"):
            g.call("recordLifecycle", eventId="g-lc-" + a, tick=0, actorId=a, kind="seed",
                   homeSite="haven", needsCare=(a == "dep"), canWork=(a != "dep"),
                   guardianId=("esc" if a == "dep" else None))
        g.call("recordSocial", eventId="g-f", tick=0, actorId="lead", kind="found", subject="town")
        for a in ("heir", "otherHeir", "taxOwner", "other"):
            g.call("recordSocial", eventId="g-j-" + a, tick=0, actorId=a, kind="join", subject="town")
            g.call("recordSocial", eventId="g-s-" + a, tick=0, actorId=a, kind="support", subject="town", other="lead")
        g.call("openAccount", account="trs2", currency="coin", amount=0)
        g.call("govern", eventId="g-ch", group="town", actorId="lead", kind="charter", account="trs", site="haven", tick=0)
        g.call("recordSocial", eventId="g-f-th", tick=0, actorId="taxOwner", kind="found", subject="tax-house")
        for m in ("otherHeir", "master"):
            g.call("recordSocial", eventId="g-j-th-" + m, tick=0, actorId=m, kind="join", subject="tax-house")
            g.call("recordSocial", eventId="g-s-th-" + m, tick=0, actorId=m, kind="support", subject="tax-house", other="taxOwner")
        g.call("govern", eventId="g-ch-th", group="tax-house", actorId="taxOwner", kind="charter", account="trs2", site="haven", tick=0)

        # Prepare estates for both lead (owner of completed caravan) and taxOwner (holds tariffAccount):
        for grp, who, h in (("town", "lead", "heir"), ("tax-house", "taxOwner", "otherHeir")):
            g.call("govern", eventId="g-dep-" + who, group=grp, actorId=who, kind="dependent", other=h, tick=0)
            g.call("govern", eventId="g-nom-" + who, group=grp, actorId=who, kind="nominate", other=h, tick=0)
            g.call("govern", eventId="g-mat-" + who, group=grp, actorId=who, kind="mature", other=h, tick=0)
            g.call("govern", eventId="g-acc-" + who, group=grp, actorId=h, kind="acceptEstate",
                   other=who, reference="g-nom-" + who, tick=0)

        g.call("learn", recordId="rec-1", domain="lore", text="Joinery manual.", tick=0,
               knownTo=["master"], discloseTo=["lead"], untilTick=30, source="library", basis="canon")
        g.call("trade", eventId="g-mkt-lot", kind="stock", actorId="other", tick=0, site="haven", good="grain", units=10)
        g.call("configureMarket", eventId="g-mk", tick=0, site="haven", good="grain",
               basePrice=10, minPrice=5, maxPrice=50, stepBps=500)
        g.call("defineProcedure", id="proc1", version=1,
               operations=[dict(id="op1", input="raw", output="done", duration=1)])
        g.call("enrollActor", actorId="other", home="haven")
        g.call("enrollActor", actorId="wit", home="haven")
        g.call("openOrder", orderId="wo-busy", actorId="other", subjectId="sub-busy", quantity=1, condition="raw",
               procedureId="proc1", version=1, final="done", destination="haven", authority="auth", deadline=50)
        g.call("openOrder", orderId="wo-open", actorId="wit", subjectId="sub-wit", quantity=1, condition="raw",
               procedureId="proc1", version=1, final="done", destination="haven", authority="auth", deadline=50)
        g.call("setupWorkday",
               residents=[dict(actor="worker", home="haven", account="worker")],
               routes=[dict(id="w-rt", source="haven", destination="out", good="grain", employer="taxOwner",
                            targetStock=5, batch=1, productionTicks=2, travelTicks=1, wage=10, initialStock=0, carrier="worker")])

        g.call("startApprenticeship", eventId="g-app", tick=0, contractId="ac1", masterId="master",
               apprenticeId="esc", skillDomain="craft", site="haven", targetShifts=2)
        g.call("createCrewProject", eventId="g-cp", tick=0, projectId="cp1", coordinatorId="other", title="Hall",
               stages=[dict(stageId="s1", skillDomain="craft", minSkillLevel=0, site="haven",
                            materials=[dict(good="grain", requiredUnits=4)])])
        g.call("trade", eventId="g-esc-lot", kind="stock", actorId="esc", tick=0, site="haven", good="grain", units=4)
        g.call("commitCrewPool", eventId="g-cmt", tick=0, projectId="cp1", stageId="s1",
               contributorId="esc", lotId="g-esc-lot", good="grain", units=2, site="haven")
        g.call("trade", eventId="g-lead-lot", kind="stock", actorId="lead", tick=0, site="haven", good="grain", units=4)

        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        g.call("defineSettlement", eventId="g-s1", tick=1, siteId="haven", kind="settlement", tariffAccount="taxOwner")
        g.call("defineSettlement", eventId="g-s2", tick=1, siteId="out", kind="outpost")
        g.call("defineRoute", eventId="g-rt", tick=1, routeId="rt1", fromSiteId="haven", toSiteId="out",
               latencyTicks=2, travelTicks=5)

        # M5: Actor holding open workOrder ("wit") cannot board a caravan!
        assert "work order" in denied(g, "dispatchCaravan", eventId="g-d-wo", tick=1, caravanId="car-wo", routeId="rt1",
                                      fromSiteId="haven", toSiteId="out", leaderId="wit").lower()

        assert g.call("dispatchCaravan", eventId="g-d-ok", tick=1, caravanId="car-1", routeId="rt1",
                      fromSiteId="haven", toSiteId="out", leaderId="lead", escortIds=["esc"],
                      migrantIds=["mig"], coinEscrow=50, coinAccount="lead",
                      cargo=[dict(lotId="g-lead-lot", good="grain", units=2)])["applied"]

        # M2: Skills booking & project management APIs reject in-transit participants:
        assert "in-transit" in denied(g, "startApprenticeship", eventId="m2-a", tick=1, contractId="ac2", masterId="master",
                                      apprenticeId="esc", skillDomain="craft", site="haven", targetShifts=2).lower()
        assert "in-transit" in denied(g, "manageApprenticeship", eventId="m2-ma", tick=1, contractId="ac1", kind="terminate").lower()
        assert "in-transit" in denied(g, "createCrewProject", eventId="m2-cp", tick=1, projectId="cp-bad", coordinatorId="lead",
                                      title="X", stages=[dict(stageId="s", skillDomain="craft", minSkillLevel=0, site="haven")]).lower()
        assert "in-transit" in denied(g, "assignCrewMember", eventId="m2-as", tick=1, projectId="cp1", stageId="s1",
                                      actorId="esc", assignedBy="other").lower()
        assert "in-transit" in denied(g, "commitCrewPool", eventId="m2-cm", tick=1, projectId="cp1", stageId="s1",
                                      contributorId="esc", lotId="g-esc-lot", good="grain", units=1, site="haven").lower()
        assert "in-transit" in denied(g, "manageCrewProject", eventId="m2-mcp", tick=1, projectId="cp1",
                                      kind="refund", commitId="g-cmt").lower()

        # M3: AdvanceWorkday clock check & TransferWorkdayStock guards:
        assert "network" in denied(g, "advanceWorkday", targetTick=1).lower()
        assert "in-transit" in denied(g, "transferWorkdayStock", eventId="m3-tw", actorId="lead", tick=1, place="haven",
                                      good="grain", units=1, direction="toCommerce").lower()

        # M4 + L4: Lifecycle stage, assignGuardian, handoffCare & GuardianId rejected while in transit:
        assert "in-transit" in denied(g, "recordLifecycle", eventId="m4-st", tick=1, actorId="lead", kind="stage",
                                      stage="elder", needsCare=True, canWork=False, guardianId="other").lower()
        assert "in-transit" in denied(g, "recordLifecycle", eventId="m4-ag", tick=1, actorId="lead",
                                      kind="assignGuardian", guardianId="other").lower()
        assert "in-transit" in denied(g, "recordLifecycle", eventId="m4-hc", tick=1, actorId="dep",
                                      kind="handoffCare", guardianId="lead").lower()
        assert "reserved" in denied(g, "recordLifecycle", eventId="l4-live", tick=1, actorId="other",
                                    kind="migrate", reason="caravan:x").lower()

        # M5: MarketTrade witnesses, SetTaxPolicy, SeizeCovert, SupportAffect, Contests, Deliberation, Teaching, Procedures, Processes, DebtSettlement:
        assert "in-transit" in denied(g, "marketTrade", eventId="m5-mtw", tick=1, buyer="taxOwner", seller="other", site="haven",
                                      good="grain", lotId="g-mkt-lot", units=1, unitPrice=10, covert=True, witnesses=["lead"]).lower()
        assert "in-transit" in denied(g, "setTaxPolicy", eventId="m5-tx", tick=1, group="town", actorId="lead", site="haven", rateBps=100).lower()
        assert "in-transit" in denied(g, "seizeCovert", eventId="m5-sz", tick=1, group="town", actorId="lead",
                                      covertTradeId="none", caseId="c1", targetActor="other").lower()
        assert "in-transit" in denied(g, "supportAffect", eventId="m5-af", tick=1, supporterId="lead", recipientId="other", strength=1).lower()
        assert "inactive" in denied(g, "recordContest", contestId="m5-con", tick=1, kind="duel", site="haven",
                                    participants=["lead", "other"], winners=["other"], witnesses=["esc"]).lower()
        assert "in-transit" in denied(g, "prepareDecision", actorId="lead", tick=1).lower()
        assert "in-transit" in denied(g, "prepareDecision", actorId="other", tick=1, listenerId="lead").lower()
        assert "in-transit" in denied(g, "suggestAction", actorId="lead", revision=1, adviceId="adv1", actionId="rest", until=5, cost=0).lower()
        assert "in-transit" in denied(g, "setAmbition", actorId="lead", needId="rest", revision=1, deadline=10).lower()
        assert "in-transit" in denied(g, "measure", eventId="m5-ms", study="st", actorId="lead", input=1, output=1).lower()
        assert "in-transit" in denied(g, "teach", **{
            "lessonId": "m5-t", "teacherId": "master", "learnerId": "lead", "tick": 1,
            "from": {"domain": "lore", "id": "rec-1"},
        }).lower()
        assert "shared tick" in denied(g, "planProcess", eventId="m5-pr", actorId="lead", tick=1, batch="b1", tool="t1", goal="g",
                                      materials=[], operations=[]).lower()
        assert "shared tick" in denied(g, "previewSettlement", eventId="m5-ds", actorId="lead", tick=1, priority="equal", authority="a").lower()
        assert "in-transit" in denied(g, "reportFacility", actorId="lead", siteId="haven", source="auth", revision=1, tick=1,
                                      access=True, accepting=True, tools=[]).lower()
        assert "in-transit" in denied(g, "openOrder", orderId="m5-oo", actorId="esc", subjectId="sub-esc", quantity=1, condition="raw",
                                      procedureId="proc1", version=1, final="done", destination="haven", authority="auth", deadline=50).lower()
        assert "in-transit" in denied(g, "transferOrder", orderId="wo-busy", actorId="lead", recipient="other", authority="auth", revision=1).lower()
        assert "in-transit" in denied(g, "returnOrder", orderId="wo-busy", actorId="other", authority="auth", assignment=0,
                                      siteId="haven", subjectId="sub-busy", quantity=1, condition="raw", reclaimedBy="lead").lower()
        assert "in-transit" in denied(g, "depositOrder", orderId="wo-busy", actorId="lead", subjectId="sub-busy", quantity=1,
                                      condition="raw", siteId="haven", source="auth", assignment=0, revision=1, tick=1, readyAt=2, survey=1).lower()
        assert "in-transit" in denied(g, "reportPickup", orderId="wo-busy", actorId="lead", subjectId="sub-busy", quantity=1,
                                      condition="raw", siteId="haven", source="auth", assignment=0, depositRevision=1, revision=1,
                                      tick=1, survey=1, state="done").lower()
        assert "in-transit" in denied(g, "cancelOperation", actorId="lead", token="tk1", orderId="wo-busy", authority="auth",
                                      assignment=0, identity=0, tick=1, evidenceId="ev-c1", unconsumed=True,
                                      work=dict(orderId="wo-busy", subjectId="sub-busy", quantity=1, condition="raw",
                                                siteId="haven", source="auth", failure="interrupted")).lower()

        # H2(3): SettleEstate blocked for Settlement.TariffAccount BOTH live AND when network is parked!
        assert "conflicting" in denied(g, "govern", eventId="h2-est-live", group="tax-house", actorId="taxOwner", kind="settleEstate",
                                       other="otherHeir", reference="g-nom-taxOwner", amount=1000, tick=1).lower()

        # Park network and verify M2, M4, H2(3) UsesAccount still hold!
        g.call("configure", version=1, world="net-round1-guards",
               enable=["identity", "economy", "commerce", "social", "memory", "retrieval", "institutions", "behavior", "deliberation", "skills", "markets", "affect"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses", "opportunities", "actionOutcomes"],
               retrievalDomains=["skill", "lore"])
        assert "in-transit" in denied(g, "manageApprenticeship", eventId="m2-park-ma", tick=1, contractId="ac1", kind="terminate").lower()
        assert "in-transit" in denied(g, "manageCrewProject", eventId="m2-park-mcp", tick=1, projectId="cp1", kind="cancel").lower()
        assert "in-transit" in denied(g, "recordLifecycle", eventId="m4-park-st", tick=1, actorId="esc", kind="assignGuardian", guardianId="other").lower()
        assert "conflicting" in denied(g, "govern", eventId="h2-est-park", group="tax-house", actorId="taxOwner", kind="settleEstate",
                                       other="otherHeir", reference="g-nom-taxOwner", amount=1000, tick=1).lower()
        g.call("configure", version=1, world="net-round1-guards",
               enable=["identity", "economy", "commerce", "social", "memory", "retrieval", "institutions", "behavior", "deliberation", "skills", "markets", "affect", "network"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses", "opportunities", "actionOutcomes"],
               retrievalDomains=["skill", "lore"])

        # Advance behavior clock past ETA 6 and arrive car-1, then run legal estate settlement on completed caravan owner "lead":
        g.call("advanceAutonomy", until=6, budget=10, batch=2)
        assert g.call("arriveCaravan", eventId="g-a-ok", tick=6, caravanId="car-1")["applied"]
        lead_bal = g.call("balance", accountId="lead")["amount"]
        assert g.call("govern", eventId="g-est-legal", group="town", actorId="lead", kind="settleEstate",
                      other="heir", reference="g-nom-lead", amount=lead_bal, tick=6)["applied"]
        g.call("save")

    # Verify clean reopen after legal estate closure on completed caravan owner!
    _, rest = slot.read_bytes().split(b"\n", 1)
    good_obj = json.loads(rest[32:])
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        assert g.call("networkStatus", caravanId="car-1")["caravans"][0]["status"] == "arrived"

    # M6 tamper check: binding civic treasury ("trs") into Settlement.TariffAccount fails BOTH on full open AND when institutions is parked!
    t_trs = json.loads(json.dumps(good_obj))
    t_trs["network"]["events"][0]["defineSettlement"]["tariffAccount"] = "trs"
    t_trs["network"]["summary"]["settlements"][0]["tariffAccount"] = "trs"
    bt, st = _seal_plain(t_trs)
    pt = root / "tamper-treasury-tariff.sim"
    pt.write_bytes(bt)
    _rejected_open(root, dotnet, cfg, pt, st, "treasury-as-tariff-account")

    # Even with network parked in config (relies on RestoreNetworkFromImage + Institution restore), untampered opens while tampered fails!
    cfg_park_net = root / "net-round1-parknet.json"
    cfg_park_net.write_text(json.dumps({
        "version": 1,
        "world": "net-round1-guards",
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses", "opportunities", "actionOutcomes"],
        "retrievalDomains": ["skill", "lore"],
        "enable": ["identity", "economy", "commerce", "social", "memory", "retrieval", "institutions", "behavior", "deliberation", "skills", "markets", "affect"],
    }), encoding="utf-8")
    with GameConnection(cfg_park_net, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        assert g.call("balance", accountId="lead")["amount"] >= 0
    _rejected_open(root, dotnet, cfg_park_net, pt, st, "treasury-tariff-when-network-parked")


def test_round2_household_social_and_behavior_guards(root, dotnet, GameConnection):
    # 1. R2-M1: Households <-> SettlementNetwork symmetry (live and when network is parked)
    cfg_hh = root / "net-r2-hh.json"
    cfg_hh.write_text(json.dumps({
        "version": 1,
        "world": "net-r2-hh",
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
        "enable": ["identity", "economy", "commerce", "social", "institutions", "network"],
    }), encoding="utf-8")
    slot_hh = root / "r2-hh.sim"
    with GameConnection(cfg_hh, slot_hh) as g:
        for a in ("lead", "esc", "hhOwner", "hhMember", "sitter", "kid", "kid2", "extra"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=1000)
        for acc in ("hhAcct", "freeAcct", "escrowAcct", "newAcct"):
            g.call("openAccount", account=acc, currency="coin", amount=1000)
        for a in ("lead", "esc", "hhOwner", "hhMember", "sitter", "kid", "kid2"):
            g.call("recordLifecycle", eventId="r2h-lc-" + a, tick=0, actorId=a, kind="seed",
                   homeSite="haven", needsCare=(a in ("kid", "kid2")), canWork=(a not in ("kid", "kid2")),
                   guardianId=("hhOwner" if a in ("kid", "kid2") else None))
        assert g.call("recordHousehold", eventId="r2h-form", tick=0, householdId="hh-1", kind="form",
                      actorId="hhOwner", site="haven", account="hhAcct")["applied"]
        assert g.call("recordHousehold", eventId="r2h-jm", tick=0, householdId="hh-1", kind="join",
                      actorId="hhMember")["applied"]
        assert g.call("recordHousehold", eventId="r2h-jk1", tick=0, householdId="hh-1", kind="join",
                      actorId="kid")["applied"]
        assert g.call("recordHousehold", eventId="r2h-jk2", tick=0, householdId="hh-1", kind="join",
                      actorId="kid2")["applied"]
        assert g.call("recordHousehold", eventId="r2h-cc", tick=0, householdId="hh-1", kind="coverCare",
                      dependentId="kid", caregiverId="sitter", untilTick=10)["applied"]

        assert g.call("defineSettlement", eventId="r2h-s1", tick=1, siteId="haven", tariffAccount="freeAcct")["applied"]
        assert g.call("defineSettlement", eventId="r2h-s2", tick=1, siteId="out")["applied"]
        assert g.call("defineRoute", eventId="r2h-rt", tick=1, routeId="rt1", fromSiteId="haven", toSiteId="out",
                      latencyTicks=2, travelTicks=5)["applied"]

        assert "household account" in denied(g, "defineSettlement", eventId="r2h-bad-s", tick=1,
                                             siteId="badSite", tariffAccount="hhAcct").lower()
        assert "household account" in denied(g, "dispatchCaravan", eventId="r2h-bad-c", tick=1, caravanId="car-bad",
                                             routeId="rt1", fromSiteId="haven", toSiteId="out", leaderId="lead",
                                             coinEscrow=10, coinAccount="hhAcct").lower()
        assert "household" in denied(g, "dispatchCaravan", eventId="r2h-hm-l", tick=1, caravanId="car-bad",
                                     routeId="rt1", fromSiteId="haven", toSiteId="out", leaderId="hhMember").lower()
        assert "household" in denied(g, "dispatchCaravan", eventId="r2h-ho-e", tick=1, caravanId="car-bad",
                                     routeId="rt1", fromSiteId="haven", toSiteId="out", leaderId="lead", escortIds=["hhOwner"]).lower()
        assert "household" in denied(g, "dispatchCaravan", eventId="r2h-sit-l", tick=1, caravanId="car-bad",
                                     routeId="rt1", fromSiteId="haven", toSiteId="out", leaderId="sitter").lower()
        assert "household" in denied(g, "dispatchCaravan", eventId="r2h-sit-e", tick=1, caravanId="car-bad",
                                     routeId="rt1", fromSiteId="haven", toSiteId="out", leaderId="lead", escortIds=["sitter"]).lower()

        assert g.call("dispatchCaravan", eventId="r2h-ok", tick=2, caravanId="car-1", routeId="rt1",
                      fromSiteId="haven", toSiteId="out", leaderId="lead", escortIds=["esc"],
                      coinEscrow=20, coinAccount="escrowAcct")["applied"]

        assert "predates" in denied(g, "recordHousehold", eventId="r2h-old", tick=1, householdId="hh-bad",
                                    kind="form", actorId="extra", site="haven", account="newAcct").lower()
        assert "in-transit" in denied(g, "recordHousehold", eventId="r2h-tr-f", tick=2, householdId="hh-bad",
                                      kind="form", actorId="lead", site="haven", account="newAcct").lower()
        assert "in-transit" in denied(g, "recordHousehold", eventId="r2h-tr-j", tick=2, householdId="hh-1",
                                      kind="join", actorId="esc").lower()
        assert "in-transit" in denied(g, "recordHousehold", eventId="r2h-tr-cc", tick=2, householdId="hh-1",
                                      kind="coverCare", dependentId="kid2", caregiverId="esc", untilTick=10).lower()
        assert "network account" in denied(g, "recordHousehold", eventId="r2h-tr-acct1", tick=2, householdId="hh-bad",
                                           kind="form", actorId="extra", site="haven", account="freeAcct").lower()
        assert "network account" in denied(g, "recordHousehold", eventId="r2h-tr-acct2", tick=2, householdId="hh-bad",
                                           kind="form", actorId="extra", site="haven", account="escrowAcct").lower()
        g.call("save")

    cfg_hh_park = root / "net-r2-hh-park.json"
    cfg_hh_park.write_text(json.dumps({
        "version": 1,
        "world": "net-r2-hh",
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
        "enable": ["identity", "economy", "commerce", "social", "institutions"],
    }), encoding="utf-8")
    with GameConnection(cfg_hh_park, slot_hh) as g:
        assert "in-transit" in denied(g, "recordHousehold", eventId="r2h-pk-f", tick=2, householdId="hh-bad",
                                      kind="form", actorId="lead", site="haven", account="newAcct").lower()
        assert "in-transit" in denied(g, "recordHousehold", eventId="r2h-pk-cc", tick=2, householdId="hh-1",
                                      kind="coverCare", dependentId="kid2", caregiverId="esc", untilTick=10).lower()
        assert "network account" in denied(g, "recordHousehold", eventId="r2h-pk-acct1", tick=2, householdId="hh-bad",
                                           kind="form", actorId="extra", site="haven", account="freeAcct").lower()
        assert "network account" in denied(g, "recordHousehold", eventId="r2h-pk-acct2", tick=2, householdId="hh-bad",
                                           kind="form", actorId="extra", site="haven", account="escrowAcct").lower()

    # 2. R2-M2 Part A (behavior disabled): unilateral `see` succeeds; two-party contact kinds fail when in transit:
    cfg_soc = root / "net-r2-soc.json"
    cfg_soc.write_text(json.dumps({
        "version": 1,
        "world": "net-r2-soc",
        "provides": ["actorIds", "placeIds", "witnesses"],
        "enable": ["identity", "social", "network"],
    }), encoding="utf-8")
    with GameConnection(cfg_soc, root / "r2-soc.sim") as g:
        for a in ("alice", "bob", "carl"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("recordSocial", eventId="rs-p-a", tick=0, actorId="alice", kind="personality",
               personality=dict(honesty=20, selfInterest=90, loyalty=10, caution=30))
        g.call("recordSocial", eventId="rs-f", tick=0, actorId="alice", kind="found", subject="g1")
        g.call("recordSocial", eventId="rs-jb", tick=0, actorId="bob", kind="join", subject="g1")
        g.call("recordSocial", eventId="rs-jc", tick=0, actorId="carl", kind="join", subject="g1")
        g.call("recordSocial", eventId="rs-see0", tick=0, actorId="alice", kind="see",
               subject="crop", predicate="yield", value="high", until=20)
        g.call("recordSocial", eventId="rs-see-bob", tick=0, actorId="bob", kind="see",
               subject="well", predicate="water", value="clear", until=20)
        g.call("recordSocial", eventId="rs-prom0", tick=0, actorId="bob", other="alice", kind="promise")
        g.call("recordSocial", eventId="rs-con0", tick=0, actorId="alice", other="bob", kind="contest", subject="g1", until=20)
        g.call("defineSettlement", eventId="rs-s1", tick=0, siteId="haven")
        g.call("defineSettlement", eventId="rs-s2", tick=0, siteId="out")
        g.call("defineRoute", eventId="rs-rt", tick=0, routeId="rt1", fromSiteId="haven", toSiteId="out",
               latencyTicks=2, travelTicks=5)
        assert g.call("dispatchCaravan", eventId="rs-car", tick=1, caravanId="car-s", routeId="rt1",
                      fromSiteId="haven", toSiteId="out", leaderId="alice", escortIds=["carl"])["applied"]
        assert g.call("recordSocial", eventId="rs-see-tr", tick=1, actorId="alice", kind="see",
                      subject="road", predicate="mud", value="deep", until=20)["applied"]
        for ev, kw in [
            ("rs-tell-ab", dict(actorId="alice", other="bob", kind="tell", reference="rs-see0")),
            ("rs-tell-ba", dict(actorId="bob", other="alice", kind="tell", reference="rs-see-bob")),
            ("rs-lie", dict(actorId="alice", other="bob", kind="lie", subject="gate", predicate="state", value="open")),
            ("rs-help-ab", dict(actorId="alice", other="bob", kind="help")),
            ("rs-help-ba", dict(actorId="bob", other="alice", kind="help")),
            ("rs-prom", dict(actorId="alice", other="bob", kind="promise")),
            ("rs-kept", dict(actorId="bob", other="alice", kind="kept", reference="rs-prom0")),
            ("rs-con", dict(actorId="alice", other="bob", kind="contest", subject="g1")),
            ("rs-riv", dict(actorId="alice", other="bob", kind="rival", subject="g1", reference="rs-con0")),
        ]:
            assert "in-transit" in denied(g, "recordSocial", eventId=ev, tick=1, **kw).lower()

    # 3. R2-M2 Part B (behavior enabled, Step == null) + R2-L1 (govern clock & enrollFacility, chooseAction clock, commitments, directions, agreements, help, external reach/offer, cooperation):
    cfg_gov = root / "net-r2-gov.json"
    cfg_gov.write_text(json.dumps({
        "version": 1,
        "world": "net-r2-gov",
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds"],
        "enable": ["identity", "economy", "social", "institutions", "network"],
    }), encoding="utf-8")
    with GameConnection(cfg_gov, root / "r2-gov.sim") as g:
        for a in ("mayor", "m2", "m3", "enr"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=500)
        g.call("openAccount", account="trsG", currency="coin", amount=0)
        g.call("recordLifecycle", eventId="rg-lc-m2", tick=0, actorId="m2", kind="seed", homeSite="haven")
        g.call("recordLifecycle", eventId="rg-lc-enr", tick=0, actorId="enr", kind="seed", homeSite="haven")
        g.call("recordSocial", eventId="rg-f", tick=0, actorId="mayor", kind="found", subject="govGrp")
        for a in ("m2", "m3", "enr"):
            g.call("recordSocial", eventId="rg-j-" + a, tick=0, actorId=a, kind="join", subject="govGrp")
            g.call("recordSocial", eventId="rg-s-" + a, tick=0, actorId=a, kind="support", subject="govGrp", other="mayor")
        g.call("govern", eventId="rg-ch", group="govGrp", actorId="mayor", kind="charter", account="trsG", site="haven", tick=0)
        g.call("govern", eventId="rg-op", group="govGrp", actorId="mayor", kind="openFacility",
               facilityId="fac1", site="haven", service="clinic", units=2, staffMin=1, amount=0, tick=0)
        g.call("defineSettlement", eventId="rg-s1", tick=2, siteId="haven")
        g.call("defineSettlement", eventId="rg-s2", tick=2, siteId="out")
        g.call("defineRoute", eventId="rg-rt", tick=2, routeId="rt1", fromSiteId="haven", toSiteId="out",
               latencyTicks=2, travelTicks=5)
        assert g.call("dispatchCaravan", eventId="rg-car", tick=2, caravanId="car-g", routeId="rt1",
                      fromSiteId="haven", toSiteId="out", leaderId="enr")["applied"]
        assert "predates" in denied(g, "govern", eventId="rg-old-op", group="govGrp", actorId="mayor", kind="openFacility",
                                    facilityId="fac2", site="haven", service="clinic", units=2, staffMin=1, amount=0, tick=1).lower()
        assert "in-transit" in denied(g, "govern", eventId="rg-enr-f", group="govGrp", actorId="mayor", kind="enrollFacility",
                                      facilityId="fac1", reference="enr", tick=2).lower()
        assert "in-transit" in denied(g, "govern", eventId="rg-miss-f", group="govGrp", actorId="mayor", kind="missFacility",
                                      facilityId="fac1", reference="enr", tick=2).lower()

    cfg_beh = root / "net-r2-beh.json"
    cfg_beh.write_text(json.dumps({
        "version": 1,
        "world": "net-r2-beh",
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "economy", "social", "institutions", "cooperation", "behavior", "network"],
    }), encoding="utf-8")
    with GameConnection(cfg_beh, root / "r2-beh.sim") as g:
        for n in ("energy", "reserve"):
            g.call("defineNeed", needId=n, capacity=100, decay=0)
        g.call("defineResource", resourceId="slot", capacity=20)
        g.call("supplyTarget", targetId="desk", resourceId="slot", units=12, revision=1)
        g.call("defineAction", actionId="use", version=1, resourceId="slot", units=1, duration=2,
               effects=[dict(needId="energy", delta=20)])
        g.call("defineAction", actionId="deal", version=1, resourceId="slot", units=1, duration=2, agreementOnly=True,
               effects=[dict(needId="energy", delta=40), dict(needId="reserve", delta=-1)])
        g.call("setupAutonomy", execution="sim", sites=[dict(siteId="haven", neighbors=["out"], targets=["desk"]),
                                                        dict(siteId="out", neighbors=["haven"], targets=[])])
        for a in ("b1", "b2", "b3"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            g.call("openAccount", account=a, currency="coin", amount=500)
            for n in ("energy", "reserve"):
                g.call("addNeed", actorId=a, needId=n, level=(85 if a == "b1" else 40 if a == "b3" else 100) if n == "energy" else 100)
            g.call("enrollActor", actorId=a, home="haven", threshold=(80 if a == "b1" else 95))
        for ext in ("extPeer", "ext2"):
            g.call("bindActor", actorId=ext, hostKey="outside-" + ext, kind="external")
            g.call("openAccount", account=ext, currency="coin", amount=500)

        # Prepare pre-transit commitment, agreements, help policies, and talk/see at tick=0:
        g.call("setCommitment", actorId="b1", goalId="g1", authority="group", revision=1,
               actionId="use", targetId="desk", start=20, end=40, importance=80)
        p1 = dict(proposalId="p1", revision=1, actorId="b1", other="b2", authority="broker", expires=10,
                  terms=[dict(termId="t1", actionId="deal", version=1, targetId="desk", start=0, end=12)])
        p3 = dict(proposalId="p3", revision=1, actorId="b1", other="b2", authority="broker", expires=10,
                  terms=[dict(termId="t1", actionId="deal", version=1, targetId="desk", start=0, end=12)])
        assert g.call("submitOffer", **p1)["applied"]
        assert g.call("submitOffer", **p3)["applied"]
        dec1 = g.call("considerOffer", proposalId="p1", revision=1, actorId="b1", authority="broker")
        assert dec1["decision"] == "accept"
        assert g.call("setHelpPolicy", actorId="b1", revision=1, tick=0, until=25, needId="energy",
                      below=90, delay=2, outcome="rest",
                      contacts=[dict(actorId="ext2", identityRevision=1, outcome="rest", permitted=True)])["applied"]
        assert g.call("setHelpPolicy", actorId="b3", revision=1, tick=0, until=25, needId="energy",
                      below=90, delay=2, outcome="rest",
                      contacts=[dict(actorId="extPeer", identityRevision=1, outcome="rest", permitted=True)])["applied"]
        g.call("recordSocial", eventId="rb-talk1", tick=0, actorId="b1", kind="talk", value="on")
        g.call("recordSocial", eventId="rb-talk3", tick=0, actorId="b3", kind="talk", value="on")
        g.call("defineSettlement", eventId="rb-s1", tick=0, siteId="haven")
        g.call("defineSettlement", eventId="rb-s2", tick=0, siteId="out")
        g.call("defineRoute", eventId="rb-rt", tick=0, routeId="rt1", fromSiteId="haven", toSiteId="out",
               latencyTicks=2, travelTicks=5)
        g.call("advanceAutonomy", until=2, budget=10, batch=1)

        # Dispatch b1 (leader), b2 (escort), and extPeer (escort) on caravan at tick=2, then b1 records unilateral observation while in transit:
        assert g.call("dispatchCaravan", eventId="rb-car", tick=2, caravanId="car-b", routeId="rt1",
                      fromSiteId="haven", toSiteId="out", leaderId="b1", escortIds=["b2", "extPeer"])["applied"]
        assert g.call("recordSocial", eventId="rb-see1", tick=2, actorId="b1", kind="see",
                      subject="rumor", predicate="price", value="low", until=20)["applied"]

        # Both b1 and b3 are still enrolled at "haven" with Step == null, yet in-transit contact is rejected:
        assert "in-transit" in denied(g, "recordSocial", eventId="rb-tell", tick=2,
                                        actorId="b1", other="b3", kind="tell", reference="rb-see1").lower()
        assert "predates" in denied(g, "chooseAction", actorId="b3", turn=1, tick=1, opportunities=[]).lower()
        assert "in-transit" in denied(g, "setCommitment", actorId="b1", goalId="g2", authority="group", revision=1,
                                      actionId="use", targetId="desk", start=20, end=40, importance=80).lower()
        assert "in-transit" in denied(g, "reportDirection", actorId="b1", goalId="g1", goalRevision=1, revision=1,
                                      tick=2, until=30, siteId="haven", targetId="desk", source="group", basis="reported").lower()
        assert "unavailable party" in denied(g, "submitOffer", proposalId="p2", revision=1, actorId="b3", other="b2",
                                             authority="broker", expires=10,
                                             terms=[dict(termId="t1", actionId="deal", version=1, targetId="desk", start=2, end=12)]).lower()
        assert "unavailable party" in denied(g, "considerOffer", proposalId="p3", revision=1, actorId="b1", authority="broker").lower()
        assert "unavailable party" in denied(g, "authorizeOffer", proposalId="p1", revision=1, actorId="b1", authority="broker",
                                             termId=dec1["termId"], token=dec1["token"], approved=True).lower()
        assert "scoped contact" in denied(g, "reportReach", world="net-r2-beh", actorId="b1", listener="ext2",
                                          identityRevision=1, revision=1, tick=2, until=10, siteId="haven",
                                          outcome="rest", available=True, permitted=True).lower()
        assert "scoped contact" in denied(g, "reportReach", world="net-r2-beh", actorId="b3", listener="extPeer",
                                          identityRevision=1, revision=1, tick=2, until=10, siteId="haven",
                                          outcome="rest", available=True, permitted=True).lower()
        assert "in-transit" in denied(g, "setHelpPolicy", actorId="b1", revision=2, tick=2, until=25, needId="energy",
                                      below=85, delay=2, outcome="rest",
                                      contacts=[dict(actorId="ext2", identityRevision=1, outcome="rest", permitted=True)]).lower()
        assert "in-transit" in denied(g, "setCooperation", actorId="b1", needId="energy", revision=1,
                                      initiative=80, trustFloor=30, maxContribution=20, reserve=10, maxShare=10, fee=1).lower()
        g.call("advanceAutonomy", until=6, budget=30, batch=2)
        b3_social = g.call("socialStatus", actorId="b3")
        assert all(rep["origin"] != "rb-see1" for rep in b3_social["reports"])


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
        test_catalog_and_disabled_parity(root, args.dotnet, GameConnection)
        test_topology_treaties_embargoes_and_authority(root, GameConnection)
        test_caravan_custody_delay_reroute_loss_save_reopen_and_abort(root, GameConnection)
        test_delayed_rumors_epistemic_precedence_and_false_claims(root, GameConnection)
        test_settlement_signals_and_br2_continuity(root, GameConnection)
        test_cross_module_transit_guards_live_and_parked_and_tamper_vectors(root, args.dotnet, GameConnection)
        test_round1_diplomacy_custody_retractions_and_deception(root, args.dotnet, GameConnection)
        test_round1_guards_tamper_and_parked_estate_m2_m6(root, args.dotnet, GameConnection)
        test_round2_household_social_and_behavior_guards(root, args.dotnet, GameConnection)
    print("PASS network: settlements, embargoes/treaties, caravan custody, delayed rumors/precedence, signals, br2, and tamper checks")


if __name__ == "__main__":
    main()
