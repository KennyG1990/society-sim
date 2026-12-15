"""Gossip-to-dialogue projection, atomic generic contests & stakes, and portable LLM decision-packet validation."""
from __future__ import annotations

import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def _save(g) -> str:
    ticket = g.call("beginSave")["ticket"]
    while (st := g.call("saveStatus", ticket=ticket))["state"] == "writing":
        pass
    assert st["state"] == "durable", st
    return st["payloadSha256"]


def _verify(root: Path, GameConnection, encoding: str | None) -> None:
    label = encoding or "plain"
    cfg = root / f"gcp-{label}.json"
    manifest = {
        "version": 1,
        "world": f"gcp-{label}",
        "enable": ["identity", "memory", "retrieval", "social", "economy", "commerce", "behavior", "deliberation"],
        "provides": ["actorIds", "witnesses", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot = root / f"gcp-{label}.sim"
    with GameConnection(cfg, slot) as g:
        for actor in ("a", "b", "c", "w", "liar"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="agent", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=100)

        g.call("defineNeed", needId="rest", capacity=100, decay=1)
        g.call("defineResource", resourceId="bench", capacity=10)
        g.call("defineAction", actionId="sit", version=1, resourceId="bench", units=1, duration=1,
               effects=[{"needId": "rest", "delta": 25}])
        g.call("supplyTarget", targetId="b-east", resourceId="bench", units=3, revision=1)
        g.call("addNeed", actorId="c", needId="rest", level=40)

        # 1. Gossip-to-dialogue bridge (multi-hop projection + exposed-lie mute)
        g.call("recordSocial", eventId="see-well", kind="see", actorId="a", tick=0, subject="well", predicate="state", value="frozen", until=20)
        g.call("recordSocial", eventId="tell-1", kind="tell", actorId="a", other="b", tick=0, reference="see-well")
        g.call("recordSocial", eventId="tell-2", kind="tell", actorId="b", other="c", tick=0, reference="see-well")

        turn = g.call("prepareReply", presentation="sourced", query={"actorId": "c", "listenerId": "b", "question": "What happened to the well?", "asOfTick": 0})
        assert len(turn["options"]) == 1, turn
        assert "told me (via 2 hops from a) well state frozen" in turn["options"][0]["account"]["text"], turn

        # Exposed deception must disappear from retrieval for the victim!
        g.call("recordSocial", eventId="l-pers", kind="personality", actorId="liar", tick=0,
               personality={"honesty": 10, "selfInterest": 90, "loyalty": 10, "caution": 10})
        g.call("recordSocial", eventId="lie-1", kind="lie", actorId="liar", other="c", tick=0,
               subject="well", predicate="state", value="boiling", confidence=90, until=20)
        before_exp = g.call("prepareReply", presentation="sourced", query={"actorId": "c", "question": "What state is the well in?", "asOfTick": 0})
        assert any("boiling" in o["account"]["text"] for o in before_exp["options"]), before_exp
        g.call("recordSocial", eventId="c-see", kind="see", actorId="c", tick=0, subject="well", predicate="state", value="frozen", until=20)
        g.call("recordSocial", eventId="exp-1", kind="expose", actorId="c", other="liar", tick=0, reference="lie-1", subject="c-see")
        after_exp = g.call("prepareReply", presentation="sourced", query={"actorId": "c", "question": "What state is the well in?", "asOfTick": 0})
        assert not any("boiling" in o["account"]["text"] for o in after_exp["options"]), after_exp

        # 2. Generic contest atomicity & stakes (failing preflight mutates NOTHING!)
        g.call("trade", eventId="trophy", kind="stock", actorId="b", tick=0, site="arena", good="cup", units=5)
        denied(g, "recordContest", contestId="con-bad", tick=0, kind="duel", site="arena",
               participants=["a", "b"], winners=["a"],
               stakes=[{"from": "b", "to": "a", "amount": 25}, {"from": "b", "to": "a", "amount": 999}])
        denied(g, "recordContest", contestId="x" * 250, tick=0, kind="duel", site="arena",
               participants=["a", "b"], winners=["a"], witnesses=["w"],
               stakes=[{"from": "b", "to": "a", "amount": 10}])
        # Overlong witness observation summary (> 4096 chars from 18 long winners) must fail BEFORE stakes commit!
        long_winners = [f"w{i:02d}_" + ("z" * 250) for i in range(18)]
        for lw in long_winners:
            g.call("bindActor", actorId=lw, hostKey=lw, kind="resident", capabilities=[])
        denied(g, "recordContest", contestId="con-long-sum", tick=0, kind="duel", site="arena",
               participants=long_winners, winners=long_winners, witnesses=["w"],
               stakes=[{"from": "b", "to": "a", "amount": 25}, {"from": "b", "to": "a", "lotId": "trophy", "units": 3}])
        assert g.call("balance", accountId="a")["amount"] == 100 and g.call("balance", accountId="b")["amount"] == 100
        assert {l["id"]: l["units"] for l in g.call("tradeStatus")["lots"]}["trophy"] == 5
        assert not g.call("contestStatus")["contests"]

        assert g.call("recordContest", contestId="con-1", tick=0, kind="duel", site="arena",
                      participants=["a", "b"], winners=["a"], witnesses=["w"],
                      stakes=[{"from": "b", "to": "a", "amount": 25}, {"from": "b", "to": "a", "lotId": "trophy", "units": 3}],
                      notes="Clean match")["applied"]
        # Exact replay returns applied=False; conflicting payload rejected!
        assert not g.call("recordContest", contestId="con-1", tick=0, kind="duel", site="arena",
                          participants=["a", "b"], winners=["a"], witnesses=["w"],
                          stakes=[{"from": "b", "to": "a", "amount": 25}, {"from": "b", "to": "a", "lotId": "trophy", "units": 3}],
                          notes="Clean match")["applied"]
        denied(g, "recordContest", contestId="con-1", tick=0, kind="duel", site="arena", participants=["a", "b"], winners=["b"])

        assert g.call("balance", accountId="a")["amount"] == 125 and g.call("balance", accountId="b")["amount"] == 75
        lots = {l["id"]: l for l in g.call("tradeStatus")["lots"]}
        assert lots["trophy"]["units"] == 2 and lots["con-1/lot/1"]["owner"] == "a" and lots["con-1/lot/1"]["units"] == 3
        assert g.call("recall", actorId="w", limit=4)[-1]["eventId"] == "contest/con-1"

        # 3. Portable LLM Decision Packet & Fail-Closed Validation
        pkt = g.call("prepareDecision", actorId="c", tick=0, maxCandidates=4, maxEvidence=5)
        assert len(pkt["legalMoves"]) == 1 and pkt["legalMoves"][0]["choice"] == 1 and pkt["legalMoves"][0]["actionId"] == "sit", pkt
        # Reject out-of-range, extra fields, non-int, and malformed JSON!
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='{"choice": 99}')
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='{"choice": 1, "cheat": true}')
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='{"choice": 99, "choice": 1}')
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='{"choice": "1"}')
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='not json')

        acc = g.call("resolveDecision", packetId=pkt["packetId"], response='{"choice": 1, "reason": "Rest needed"}')
        assert acc["status"] == "accepted" and acc["selected"]["actionId"] == "sit", acc
        assert g.call("resolveDecision", packetId=pkt["packetId"], response='{"choice": 1, "reason": "Rest needed"}') == acc
        denied(g, "resolveDecision", packetId=pkt["packetId"], response='{"choice": 0}')

        # Abstain on a fresh packet & reject stale packet after clock advances!
        pkt2 = g.call("prepareDecision", actorId="c", tick=0)
        assert g.call("resolveDecision", packetId=pkt2["packetId"], response='{"choice": 0}')["status"] == "abstained"
        pkt3 = g.call("prepareDecision", actorId="c", tick=0)
        g.call("chooseAction", actorId="c", tick=1, turn=1, opportunities=[{"targetId": "b-east", "cost": 0}])
        denied(g, "resolveDecision", packetId=pkt3["packetId"], response='{"choice": 1}')

        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        cv = g.call("contestStatus", kind="duel")
        assert len(cv["contests"]) == 1 and [s["rating"] for s in cv["standings"]] == [1016, 984], cv
        assert g.call("balance", accountId="a")["amount"] == 125 and g.call("balance", accountId="b")["amount"] == 75
    print(f"PASS gossip bridge, atomic contests & portable decision packets across {label}")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_gossip_contests_packets.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _verify(root, GameConnection, enc)
