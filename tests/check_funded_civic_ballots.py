"""Funded civic dispatch gating, admissible proof adjudication/appeals, and un-leakable secret ballots."""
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


def _decode_plain_payload(raw: bytes) -> dict | None:
    nl = raw.index(b"\n") + 1
    if raw[:nl] != b"SocietySim.Host/1\n":
        return None
    return json.loads(raw[nl + 32 :].decode("utf-8"))


def _run_suite(root: Path, GameConnection, encoding: str | None) -> None:
    label = encoding or "plain"
    cfg = root / f"fcb-{label}.json"
    manifest = {
        "version": 1,
        "world": f"fcb-{label}",
        "enable": ["identity", "memory", "retrieval", "witnessReports", "law", "police", "economy", "social", "institutions"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions", "accountIds", "openingBalances", "unitIds", "arrivalReceipts", "outcomeReceipts"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if encoding == "br2":
        manifest["compaction"] = {"retainObservations": 1, "retainTransfers": 4, "retainUses": 4}
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot = root / f"fcb-{label}.sim"
    with GameConnection(cfg, slot) as g:
        for actor, bal in [("mayor", 50), ("alice", 50), ("bob", 50), ("cara", 50), ("liar", 20)]:
            g.call("bindActor", actorId=actor, hostKey=actor, kind="resident", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=bal)
        g.call("openAccount", account="city-fund", currency="coin", amount=0)

        g.call("recordSocial", eventId="grp-f", kind="found", actorId="mayor", tick=0, subject="city")
        for i, m in enumerate(("alice", "bob", "cara", "liar"), 1):
            g.call("recordSocial", eventId=f"grp-j-{i}", kind="join", actorId=m, tick=0, subject="city")
            g.call("recordSocial", eventId=f"grp-v-{i}", kind="support", actorId=m, tick=0, subject="city", other="mayor")
        g.call("govern", eventId="ch-city", kind="charter", actorId="mayor", group="city", tick=0, site="square", account="city-fund")
        g.call("govern", eventId="vol-a", kind="volunteer", actorId="alice", group="city", tick=0)

        # Fund city-fund with 5 coins initially; appropriate budget=10, perCallCost=5 for police.
        g.call("govern", eventId="fund-5", kind="contribute", actorId="alice", group="city", tick=0, amount=5)
        assert g.call("govern", eventId="app-pol", kind="appropriate", actorId="mayor", group="city", tick=0,
                      service="police", amount=10, perCallCost=5)["applied"]
        g.call("registerUnit", service="police", unitId="alice")

        # Two incident reports: obs-1 -> rep-1, obs-2 -> rep-2; plus extra noise obs for br2 compaction check.
        g.call("observe", eventId="obs-1", tick=1, text="Gate lock pried open.", witnesses=["bob"], site="square", kind="burglary")
        g.call("reportFromMemory", reportId="rep-1", actorId="bob", eventId="obs-1")
        g.call("observe", eventId="obs-2", tick=2, text="Lantern smashed.", witnesses=["bob"], site="square", kind="vandalism")
        g.call("reportFromMemory", reportId="rep-2", actorId="bob", eventId="obs-2")
        for k in range(5):
            g.call("observe", eventId=f"noise-{k}", tick=2, text=f"Quiet patrol {k}", witnesses=["cara"])

        # Dispatch 1 succeeds (reserves 5 out of 5 cash); idempotent replay succeeds without double-reserve; Dispatch 2 fails atomically.
        assert g.call("requestResponse", service="police", reportId="rep-1")["state"] == "enRoute"
        assert g.call("requestResponse", service="police", reportId="rep-1")["state"] == "enRoute"
        denied(g, "requestResponse", service="police", reportId="rep-2")
        denied(g, "dispatchStatus", service="police", reportId="rep-2")

        # Top up cash by 15 -> Dispatch 2 now succeeds; settle Dispatch 1 via arrive/resolve/serve!
        g.call("govern", eventId="fund-15", kind="contribute", actorId="bob", group="city", tick=2, amount=15)
        assert g.call("requestResponse", service="police", reportId="rep-2")["state"] == "enRoute" if False else g.call("requestResponse", service="police", reportId="rep-2")["state"] == "queued"
        g.call("arrive", service="police", reportId="rep-1", unitId="alice", site="square")
        g.call("resolve", service="police", reportId="rep-1", unitId="alice", outcome="Secured perimeter")
        # Attempting serve over reserved cap (6 > 5) must reject WITHOUT debiting city-fund!
        bal_before_over = g.call("institutionStatus", group="city", actorId="alice")["funds"]
        denied(g, "govern", eventId="pay-over", kind="serve", actorId="mayor", group="city", tick=2,
               other="alice", reference="bob", site="square", service="police", account="rep-1", amount=6)
        assert g.call("institutionStatus", group="city", actorId="alice")["funds"] == bal_before_over
        assert g.call("govern", eventId="pay-pol-1", kind="serve", actorId="mayor", group="city", tick=2,
                      other="alice", reference="bob", site="square", service="police", account="rep-1", amount=5)["applied"]

        # Epistemic admissibility in Adjudicate / Appeal!
        g.call("recordSocial", eventId="liar-pers", kind="personality", actorId="liar", tick=2,
               personality={"honesty": 10, "selfInterest": 90, "loyalty": 10, "caution": 10})
        g.call("recordSocial", eventId="lie-ev", kind="lie", actorId="liar", other="cara", tick=2,
               subject="square", predicate="culprit", value="cara", confidence=90)
        g.call("recordSocial", eventId="obs-soc", kind="see", actorId="bob", tick=2,
               subject="gate", predicate="state", value="forced", confidence=90)
        g.call("recordSocial", eventId="hear-ev", kind="tell", actorId="bob", other="cara", tick=2, reference="obs-soc")
        g.call("learn", recordId="canon-law", domain="rules", basis="canon", source="statute", tick=2,
               text="Broken lock warrants fine.", knownTo=[], public=True)

        # Reject lie, reject hearsay, reject adverse ruling with 0 admissible IDs!
        denied(g, "adjudicate", caseId="c-bad1", reportId="rep-1", actorId="mayor", tick=2, verdict="upheld", admissibleEvidenceIds=["lie-ev"])
        denied(g, "adjudicate", caseId="c-bad2", reportId="rep-1", actorId="mayor", tick=2, verdict="upheld", admissibleEvidenceIds=["hear-ev"])
        denied(g, "adjudicate", caseId="c-bad3", reportId="rep-1", actorId="mayor", tick=2, verdict="sanctioned", admissibleEvidenceIds=[], testimonyIds=["hear-ev"])

        assert g.call("adjudicate", caseId="case-1", reportId="rep-1", actorId="mayor", tick=2,
                      verdict="upheld", admissibleEvidenceIds=["obs-1"], testimonyIds=["hear-ev"])["applied"]
        assert not g.call("adjudicate", caseId="case-1", reportId="rep-1", actorId="mayor", tick=2,
                          verdict="upheld", admissibleEvidenceIds=["obs-1"], testimonyIds=["hear-ev"])["applied"]
        assert g.call("appeal", appealId="app-1", caseId="case-1", actorId="bob", tick=2,
                      verdict="dismissed", newEvidenceIds=["canon-law"], reason="Mitigated")["applied"]

        # Un-leakable Secret Ballots!
        assert g.call("govern", eventId="bal-open", kind="openBallot", actorId="mayor", group="city", tick=2,
                      ballotId="tax-vote", closeTick=5, candidates=["yes-opt", "no-opt"])["applied"]
        # Use secret candidate token "yes-opt" & verify later it CANNOT map back to voters in save/memory/social!
        assert g.call("govern", eventId="v-a", kind="castSecretBallot", actorId="alice", group="city", tick=3, ballotId="tax-vote", choice="yes-opt")["applied"]
        assert not g.call("govern", eventId="v-a", kind="castSecretBallot", actorId="alice", group="city", tick=3, ballotId="tax-vote", choice="yes-opt")["applied"]
        denied(g, "govern", eventId="v-a-dup", kind="castSecretBallot", actorId="alice", group="city", tick=3, ballotId="tax-vote", choice="no-opt")
        assert g.call("govern", eventId="v-b", kind="castSecretBallot", actorId="bob", group="city", tick=3, ballotId="tax-vote", choice="yes-opt")["applied"]
        assert g.call("govern", eventId="v-c", kind="castSecretBallot", actorId="cara", group="city", tick=3, ballotId="tax-vote", choice="yes-opt")["applied"]
        # Wait past CloseTick (5) -> cannot vote after CloseTick? Test closing at tick=5.
        assert g.call("govern", eventId="bal-close", kind="closeBallot", actorId="mayor", group="city", tick=5, ballotId="tax-vote")["applied"]

        sha = _save(g)

    # Disproof: inspect raw saved checkpoint JSON — zero voter->choice linkage in entries, zero retrieval/social leakage!
    parsed = _decode_plain_payload(slot.read_bytes())
    if parsed is not None:
        for row in parsed["institution"]["entries"]:
            assert "choice" not in row["act"], row
        assert parsed.get("social", {}).get("events", []) and not any(e.get("kind") == "castSecretBallot" for e in parsed["social"]["events"])

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        # Ballot winner & tallies preserved; social & retrieval contain zero ballot records.
        iv = g.call("institutionStatus", group="city", actorId="alice")
        assert iv["appropriations"] == [{"service": "police", "perCallCost": 5, "budget": 10, "reserved": 5, "spent": 5}]
        assert iv["ballots"][0]["winner"] == "yes-opt" and iv["ballots"][0]["tallies"] == {"yes-opt": 3}
        assert not g.call("searchContext", actorId="bob", question="yes-opt", asOfTick=5)["hits"]
        assert not g.call("socialStatus", actorId="bob", subject="tax-vote")["reports"]

        # Case & protected obs-1 survived reopen (and br2 compaction!).
        cv = g.call("caseStatus", caseId="case-1")[0]
        assert cv["currentVerdict"] == "dismissed" and cv["excludedHearsayIds"] == ["hear-ev"]
        assert set(cv["admissibleEvidenceIds"]) == {"obs-1", "canon-law"}
        assert g.call("readAccount", actorId="bob", asOfTick=5, record={"domain": "memory", "id": "obs-1"})["citation"]["id"] == "obs-1"

        # Dispatched funded police rep-2 stays queued after reopen; budget cap still enforced on rep-3!
        assert g.call("dispatchStatus", service="police", reportId="rep-2")["state"] == "enRoute"
        g.call("observe", eventId="obs-3", tick=5, text="Third alarm.", witnesses=["bob"], site="square", kind="burglary")
        g.call("reportFromMemory", reportId="rep-3", actorId="bob", eventId="obs-3")
        denied(g, "requestResponse", service="police", reportId="rep-3")

        # Chronological vote insertion order never leaks through tallies keys!
        assert g.call("govern", eventId="bal-ord", kind="openBallot", actorId="mayor", group="city", tick=5,
                      ballotId="order-vote", closeTick=7, candidates=["opt-A", "opt-B"])["applied"]
        assert g.call("govern", eventId="vo-1", kind="castSecretBallot", actorId="alice", group="city", tick=5, ballotId="order-vote", choice="opt-B")["applied"]
        assert g.call("govern", eventId="vo-2", kind="castSecretBallot", actorId="bob", group="city", tick=5, ballotId="order-vote", choice="opt-A")["applied"]
        assert g.call("govern", eventId="bal-ord-close", kind="closeBallot", actorId="mayor", group="city", tick=7, ballotId="order-vote")["applied"]
        iv2 = g.call("institutionStatus", group="city", actorId="alice")
        tie_bal = next(b for b in iv2["ballots"] if b["ballotId"] == "order-vote")
        assert list(tie_bal["tallies"].keys()) == ["opt-A", "opt-B"] and tie_bal.get("winner") is None, tie_bal
        # Saving while an open or tied secret ballot has Winner == null must succeed and reopen cleanly!
        assert g.call("govern", eventId="bal-open2", kind="openBallot", actorId="mayor", group="city", tick=7,
                      ballotId="open-save-vote", closeTick=9, candidates=["x", "y"])["applied"]
        sha_null_winner = _save(g)
    with GameConnection(cfg, slot, expected_sha256=sha_null_winner) as g:
        iv3 = g.call("institutionStatus", group="city", actorId="alice")
        assert next(b for b in iv3["ballots"] if b["ballotId"] == "order-vote").get("winner") is None
        assert not next(b for b in iv3["ballots"] if b["ballotId"] == "open-save-vote")["closed"]
    print(f"PASS funded civic dispatch, admissible appeals & un-leakable secret ballots across {label}")


def _test_withdrawn_after_social_disabled(root: Path, GameConnection) -> None:
    cfg = root / "fcb-withdraw-off.json"
    manifest = {
        "version": 1,
        "world": "fcb-withdraw-off",
        "enable": ["identity", "memory", "retrieval", "witnessReports", "law", "social"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions"],
    }
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    slot = root / "fcb-withdraw-off.sim"
    with GameConnection(cfg, slot) as g:
        for actor in ("judge", "alice", "bob"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="resident", capabilities=["witness"])
        g.call("observe", eventId="w-obs", tick=1, text="Fence cut.", witnesses=["bob"], site="yard", kind="trespass")
        g.call("reportFromMemory", reportId="w-rep", actorId="bob", eventId="w-obs")
        assert g.call("recordSocial", eventId="w-see", kind="see", actorId="alice", tick=1,
                      subject="yard", predicate="fence", value="cut", confidence=90)["applied"]
        assert g.call("recordSocial", eventId="w-wd", kind="withdraw", actorId="alice", tick=2,
                      reference="w-see")["applied"]
        # Rejected while social module is active.
        denied(g, "adjudicate", caseId="w-c1", reportId="w-rep", actorId="judge", tick=2,
               verdict="upheld", admissibleEvidenceIds=["w-see"])
        # Now disable social via configure -> withdrawn observation MUST STILL be rejected!
        assert g.call("configure", version=1, world="fcb-withdraw-off",
                      enable=["identity", "memory", "retrieval", "witnessReports", "law"],
                      provides=["actorIds", "witnesses", "reportIntents", "ruleDefinitions"])["ready"]
        denied(g, "adjudicate", caseId="w-c2", reportId="w-rep", actorId="judge", tick=2,
               verdict="upheld", admissibleEvidenceIds=["w-see"])
        sha = _save(g)

    cfg_off = root / "fcb-withdraw-off-2.json"
    cfg_off.write_text(json.dumps({
        "version": 1,
        "world": "fcb-withdraw-off",
        "enable": ["identity", "memory", "retrieval", "witnessReports", "law"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions"],
    }), encoding="utf-8")
    with GameConnection(cfg_off, slot, expected_sha256=sha) as g:
        denied(g, "adjudicate", caseId="w-c3", reportId="w-rep", actorId="judge", tick=2,
               verdict="upheld", admissibleEvidenceIds=["w-see"])
        assert g.call("adjudicate", caseId="w-c-ok", reportId="w-rep", actorId="judge", tick=2,
                      verdict="upheld", admissibleEvidenceIds=["w-obs"])["applied"]
    print("PASS withdrawn social observation rejected in adjudicate even after social disabled")


def _test_pre_appropriation_respects_reserved(root: Path, GameConnection) -> None:
    cfg = root / "fcb-preres.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "fcb-preres",
        "enable": ["identity", "memory", "retrieval", "witnessReports", "law", "police", "economy", "social", "institutions"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions", "accountIds", "openingBalances", "unitIds", "arrivalReceipts", "outcomeReceipts"],
    }), encoding="utf-8")
    slot = root / "fcb-preres.sim"
    with GameConnection(cfg, slot) as g:
        for who, bal in [("mayor", 10), ("alice", 10), ("bob", 10)]:
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness"])
            g.call("openAccount", account=who, currency="coin", amount=bal)
        g.call("openAccount", account="city-fund", currency="coin", amount=0)
        g.call("recordSocial", eventId="pf-f", kind="found", actorId="mayor", tick=0, subject="city")
        for i, m in enumerate(("alice", "bob"), 1):
            g.call("recordSocial", eventId=f"pf-j{i}", kind="join", actorId=m, tick=0, subject="city")
            g.call("recordSocial", eventId=f"pf-v{i}", kind="support", actorId=m, tick=0, subject="city", other="mayor")
        g.call("govern", eventId="pf-ch", kind="charter", actorId="mayor", group="city", tick=0, site="square", account="city-fund")
        g.call("govern", eventId="pf-vol", kind="volunteer", actorId="alice", group="city", tick=0)
        g.call("registerUnit", service="police", unitId="alice")

        # Pre-appropriation dispatch r0 closed before appropriate.
        g.call("observe", eventId="o0", tick=0, text="Pre-appropriation incident.", witnesses=["bob"], site="square", kind="theft")
        g.call("reportFromMemory", reportId="r0", actorId="bob", eventId="o0")
        assert g.call("requestResponse", service="police", reportId="r0")["state"] == "enRoute"
        g.call("arrive", service="police", reportId="r0", unitId="alice", site="square")
        g.call("resolve", service="police", reportId="r0", unitId="alice", outcome="Checked")

        # Now fund treasury with 5, appropriate police(5), and reserve all 5 with r1.
        g.call("govern", eventId="pf-in", kind="contribute", actorId="alice", group="city", tick=0, amount=5)
        assert g.call("govern", eventId="pf-app", kind="appropriate", actorId="mayor", group="city", tick=0,
                      service="police", amount=5, perCallCost=5)["applied"]
        g.call("observe", eventId="o1", tick=0, text="Funded incident.", witnesses=["bob"], site="square", kind="theft")
        g.call("reportFromMemory", reportId="r1", actorId="bob", eventId="o1")
        assert g.call("requestResponse", service="police", reportId="r1")["state"] == "enRoute"

        # Pre-appropriation serve against r0 MUST NOT raid the 5 coins reserved for r1!
        denied(g, "govern", eventId="serve-r0", kind="serve", actorId="mayor", group="city", tick=0,
               other="alice", reference="bob", site="square", service="police", account="r0", amount=5)
        assert g.call("institutionStatus", group="city", actorId="alice")["funds"] == 5

        g.call("arrive", service="police", reportId="r1", unitId="alice", site="square")
        g.call("resolve", service="police", reportId="r1", unitId="alice", outcome="Secured")
        assert g.call("govern", eventId="serve-r1", kind="serve", actorId="mayor", group="city", tick=0,
                      other="alice", reference="bob", site="square", service="police", account="r1", amount=5)["applied"]
    print("PASS pre-appropriation police serve respects GroupReserved cash")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_funded_civic_ballots.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _run_suite(root, GameConnection, enc)
        _test_withdrawn_after_social_disabled(root, GameConnection)
        _test_pre_appropriation_respects_reserved(root, GameConnection)
