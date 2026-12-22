"""Dynamic price discovery, mandate taxation, BigInteger conservation, covert trade isolation, due-process seizure, and tamper bounds."""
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
MARKET_MODULES = ["identity", "memory", "economy", "commerce", "institutions", "social", "law", "markets"]
MARKET_PROVIDES = ["actorIds", "witnesses", "accountIds", "openingBalances", "incidentReports", "ruleDefinitions"]


def denied(game, op, **fields):
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _write_cfg(root: Path, name: str, enable: list[str], provides: list[str],
               encoding: str | None = None, compaction: dict | None = None) -> tuple[Path, Path]:
    cfg_path = root / f"{name}.json"
    manifest: dict = {"version": 1, "world": name, "provides": provides, "enable": enable}
    if encoding:
        manifest["checkpointEncoding"] = encoding
    if compaction:
        manifest["compaction"] = compaction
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


def _setup_settlement(g):
    for a in ("mayor", "buyer", "seller", "watcher", "outsider", "witness"):
        g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
    g.call("openAccount", account="mayor", currency="coin", amount=1000)
    g.call("openAccount", account="buyer", currency="coin", amount=2000)
    g.call("openAccount", account="seller", currency="coin", amount=500)
    g.call("openAccount", account="outsider", currency="coin", amount=500)
    g.call("openAccount", account="treasury", currency="coin", amount=0)
    g.call("openAccount", account="treasury_other", currency="coin", amount=0)

    g.call("recordSocial", eventId="s-f", actorId="mayor", tick=0, kind="found", subject="council")
    g.call("recordSocial", eventId="s-j1", actorId="buyer", tick=0, kind="join", subject="council")
    g.call("recordSocial", eventId="s-j2", actorId="outsider", tick=0, kind="join", subject="council")
    g.call("recordSocial", eventId="s-v1", actorId="buyer", tick=0, kind="support", subject="council", other="mayor")
    g.call("recordSocial", eventId="s-v2", actorId="outsider", tick=0, kind="support", subject="council", other="mayor")
    g.call("govern", eventId="g-ch", tick=0, group="council", actorId="mayor", kind="charter", site="hub", account="treasury")

    g.call("recordSocial", eventId="o-f", actorId="outsider", tick=0, kind="found", subject="harbor-council")
    g.call("recordSocial", eventId="o-j1", actorId="buyer", tick=0, kind="join", subject="harbor-council")
    g.call("recordSocial", eventId="o-j2", actorId="witness", tick=0, kind="join", subject="harbor-council")
    g.call("recordSocial", eventId="o-v1", actorId="buyer", tick=0, kind="support", subject="harbor-council", other="outsider")
    g.call("recordSocial", eventId="o-v2", actorId="witness", tick=0, kind="support", subject="harbor-council", other="outsider")
    g.call("govern", eventId="g-ch-other", tick=0, group="harbor-council", actorId="outsider", kind="charter",
           site="other-site", account="treasury_other")


def test_pricing_taxation_covert_and_seizure(root: Path, GameConnection) -> None:
    cfg, slot = _write_cfg(
        root,
        "markets-full",
        MARKET_MODULES,
        MARKET_PROVIDES,
        encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8},
    )
    with GameConnection(cfg, slot) as g:
        _setup_settlement(g)

        # Configure grain & iron markets.
        denied(g, "configureMarket", eventId="bad-b", tick=0, site="hub", good="grain", basePrice=70, minPrice=80, maxPrice=120)
        denied(g, "configureMarket", eventId="bad-s", tick=0, site="hub", good="grain", basePrice=100, minPrice=80, maxPrice=120, stepBps=5)
        cfg_req = dict(eventId="mc-grain", tick=0, site="hub", good="grain", basePrice=100, minPrice=80, maxPrice=120, stepBps=1000)
        assert g.call("configureMarket", **cfg_req)["applied"]
        assert not g.call("configureMarket", **cfg_req)["applied"]  # Idempotent replay
        denied(g, "configureMarket", eventId="mc-grain-2", tick=0, site="hub", good="grain", basePrice=95, minPrice=80, maxPrice=120)
        assert g.call("configureMarket", eventId="mc-iron", tick=0, site="hub", good="iron", basePrice=50, minPrice=20, maxPrice=100, stepBps=1000)["applied"]

        # Shortage rises clamped at maxPrice=120; surplus falls clamped at minPrice=80.
        assert g.call("recordMarketSignal", eventId="sig-1", tick=1, site="hub", good="grain", kind="shortage", units=5)["applied"]
        assert g.call("recordMarketSignal", eventId="sig-2", tick=1, site="hub", good="grain", kind="shortage", units=5)["applied"]
        assert g.call("recordMarketSignal", eventId="sig-3", tick=1, site="hub", good="grain", kind="shortage", units=5)["applied"]
        quotes = {(q["site"], q["good"]): q for q in g.call("marketStatus")["quotes"]}
        assert quotes[("hub", "grain")]["currentPrice"] == 120

        for i in range(1, 8):
            g.call("recordMarketSignal", eventId=f"sur-{i}", tick=2, site="hub", good="grain", kind="surplus", units=5)
        quotes = {(q["site"], q["good"]): q for q in g.call("marketStatus")["quotes"]}
        assert quotes[("hub", "grain")]["currentPrice"] == 80

        # Non-leader, wrong site, and out-of-range rate tax policies rejected.
        denied(g, "setTaxPolicy", eventId="tax-nl", tick=2, group="council", actorId="outsider", site="hub", rateBps=1000)
        denied(g, "setTaxPolicy", eventId="tax-ws", tick=2, group="council", actorId="mayor", site="other-site", rateBps=1000)
        denied(g, "setTaxPolicy", eventId="tax-hi", tick=2, group="council", actorId="mayor", site="hub", rateBps=5001)
        assert g.call("setTaxPolicy", eventId="tax-site", tick=2, group="council", actorId="mayor", site="hub", rateBps=1000)["applied"]
        assert g.call("setTaxPolicy", eventId="tax-grain", tick=2, group="council", actorId="mayor", site="hub", good="grain", rateBps=2500)["applied"]
        assert g.call("setTaxPolicy", eventId="tax-ban", tick=2, group="council", actorId="mayor", site="hub", good="spice", rateBps=2000, prohibited=True)["applied"]

        # Stock lots for seller.
        assert g.call("trade", eventId="lot-grain", kind="stock", actorId="seller", tick=2, site="hub", good="grain", units=10)["applied"]
        assert g.call("trade", eventId="lot-iron", kind="stock", actorId="seller", tick=2, site="hub", good="iron", units=5)["applied"]
        assert g.call("trade", eventId="lot-spice", kind="stock", actorId="seller", tick=2, site="hub", good="spice", units=5)["applied"]

        # Unconsented raw marketLot transfer & seller==buyer & invalid-unit rejections.
        denied(g, "trade", eventId="bad-mlot", kind="marketLot", actorId="seller", tick=2,
               reference="lot-grain", other="buyer", site="hub", good="grain", units=1)
        denied(g, "marketTrade", eventId="bad-self", tick=3, buyer="buyer", seller="buyer",
               site="hub", good="grain", lotId="lot-grain", units=1, unitPrice=100)
        denied(g, "marketTrade", eventId="bad-units", tick=3, buyer="buyer", seller="seller",
               site="hub", good="grain", lotId="lot-grain", units=11, unitPrice=100)
        denied(g, "marketTrade", eventId="bad-owner", tick=3, buyer="buyer", seller="outsider",
               site="hub", good="grain", lotId="lot-grain", units=1, unitPrice=100)

        # Atomic insufficient-funds failure preserves balances and lot stock.
        denied(g, "marketTrade", eventId="fail-funds", tick=3, buyer="outsider", seller="seller",
               site="hub", good="grain", lotId="lot-grain", units=6, unitPrice=100)  # outsider has 500 < 600
        assert g.call("balance", accountId="outsider")["amount"] == 500
        assert g.call("balance", accountId="seller")["amount"] == 500
        seller_lot = next(l for l in g.call("tradeStatus")["lots"] if l["id"] == "lot-grain")
        assert seller_lot["units"] == 10

        # Protected treasury rejected as trade counterparty.
        denied(g, "marketTrade", eventId="fail-treas", tick=3, buyer="treasury", seller="seller",
               site="hub", good="grain", lotId="lot-grain", units=1, unitPrice=100)

        # Public grain trade: 4 * 100 = 400 gross; grain override 25% -> tax 100, sellerNet 300.
        # buyer: 2000 -> 1600, seller: 500 -> 800, treasury: 0 -> 100; price 80 -> (80+100)/2 = 90.
        assert g.call("marketTrade", eventId="t-grain", tick=3, buyer="buyer", seller="seller",
                      site="hub", good="grain", lotId="lot-grain", units=4, unitPrice=100)["applied"]
        assert g.call("balance", accountId="buyer")["amount"] == 1600
        assert g.call("balance", accountId="seller")["amount"] == 800
        assert g.call("balance", accountId="treasury")["amount"] == 100

        # Public iron trade uses site-wide 10% rate: 2 * 50 = 100 gross; tax 10, sellerNet 90.
        assert g.call("marketTrade", eventId="t-iron", tick=3, buyer="buyer", seller="seller",
                      site="hub", good="iron", lotId="lot-iron", units=2, unitPrice=50)["applied"]
        assert g.call("balance", accountId="buyer")["amount"] == 1500
        assert g.call("balance", accountId="seller")["amount"] == 890
        assert g.call("balance", accountId="treasury")["amount"] == 110

        st_pub = g.call("marketStatus", view="public")
        assert st_pub["taxCollectedTotal"] == "110"
        assert "covertTrades" not in st_pub and "seizures" not in st_pub
        q_grain = next(q for q in st_pub["quotes"] if q["good"] == "grain")
        assert q_grain["currentPrice"] == 90 and q_grain["clearedUnits"] == 4

        # Prohibited spice refuses public trade; succeeds covertly with zero tax & zero public price impact!
        denied(g, "marketTrade", eventId="pub-spice", tick=4, buyer="buyer", seller="seller",
               site="hub", good="spice", lotId="lot-spice", units=2, unitPrice=50)
        g.call("bindActor", actorId="nonwit", hostKey="nonwit", kind="person", capabilities=[])
        denied(g, "marketTrade", eventId="cov-nw", tick=4, buyer="buyer", seller="seller", site="hub",
               good="spice", lotId="lot-spice", units=1, unitPrice=50, covert=True, witnesses=["nonwit"])
        denied(g, "marketTrade", eventId="cov-dup-w", tick=4, buyer="buyer", seller="seller", site="hub",
               good="spice", lotId="lot-spice", units=1, unitPrice=50, covert=True, witnesses=["watcher", "watcher"])
        denied(g, "marketTrade", eventId="cov-unk-w", tick=4, buyer="buyer", seller="seller", site="hub",
               good="spice", lotId="lot-spice", units=1, unitPrice=50, covert=True, witnesses=["ghost"])
        denied(g, "marketTrade", eventId="cov-65-w", tick=4, buyer="buyer", seller="seller", site="hub",
               good="spice", lotId="lot-spice", units=1, unitPrice=50, covert=True,
               witnesses=[f"w{i}" for i in range(65)])
        cov_req = dict(eventId="cov-1", tick=4, buyer="buyer", seller="seller", site="hub", good="spice",
                       lotId="lot-spice", units=3, unitPrice=50, covert=True, witnesses=["watcher"])
        assert g.call("marketTrade", **cov_req)["applied"]
        assert not g.call("marketTrade", **cov_req)["applied"]  # Idempotent replay
        assert g.call("balance", accountId="buyer")["amount"] == 1350  # 1500 - 150
        assert g.call("balance", accountId="seller")["amount"] == 1040  # 890 + 150
        assert g.call("balance", accountId="treasury")["amount"] == 110  # Unchanged
        assert next(q for q in g.call("marketStatus")["quotes"] if q["good"] == "grain")["currentPrice"] == 90

        # Epistemic covert visibility checks.
        assert g.call("marketStatus", view="actor", actorId="outsider")["covertTrades"] == []
        for visible_actor in ("buyer", "seller", "watcher"):
            vis = g.call("marketStatus", view="actor", actorId=visible_actor)
            assert len(vis["covertTrades"]) == 1 and vis["covertTrades"][0]["evadedTax"] == 30
        assert len(g.call("marketStatus", view="world")["covertTrades"]) == 1
        denied(g, "marketStatus", view="public", actorId="buyer")
        denied(g, "marketStatus", view="world", actorId="buyer")
        denied(g, "marketStatus", view="actor")
        denied(g, "marketStatus", view="secret")

        # Due-process seizeCovert enforcement.
        g.call("observe", eventId="obs-cov", tick=4, text="Observed covert spice delivery.", witnesses=["watcher"],
               site="hub", kind="smuggle", subject="seller")
        g.call("report", reportId="rep-hub", source="watcher", site="hub", kind="smuggle", tick=4, subject="seller",
               witnessEventId=None)
        g.call("report", reportId="rep-other", source="outsider", site="other-site", kind="smuggle", tick=4, subject="seller")
        g.call("report", reportId="rep-pre", source="watcher", site="hub", kind="smuggle", tick=3, subject="seller")
        g.call("report", reportId="rep-wrong-subj", source="watcher", site="hub", kind="smuggle", tick=4, subject="buyer")
        g.call("adjudicate", caseId="case-dismissed", reportId="rep-hub", actorId="mayor", tick=4, verdict="dismissed",
               admissibleEvidenceIds=["obs-cov"])
        g.call("adjudicate", caseId="case-other", reportId="rep-other", actorId="outsider", tick=4, verdict="upheld",
               admissibleEvidenceIds=["obs-cov"])
        g.call("adjudicate", caseId="case-pre", reportId="rep-pre", actorId="mayor", tick=4, verdict="upheld",
               admissibleEvidenceIds=["obs-cov"])
        g.call("adjudicate", caseId="case-subj", reportId="rep-wrong-subj", actorId="mayor", tick=4, verdict="upheld",
               admissibleEvidenceIds=["obs-cov"])
        g.call("adjudicate", caseId="case-hub", reportId="rep-hub", actorId="mayor", tick=4, verdict="upheld",
               admissibleEvidenceIds=["obs-cov"])

        denied(g, "seizeCovert", eventId="sz-pre", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-pre", targetActor="seller", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-subj", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-subj", targetActor="seller", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-dis", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-dismissed", targetActor="seller", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-site", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-other", targetActor="seller", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-nl", tick=5, group="council", actorId="outsider",
               covertTradeId="cov-1", caseId="case-hub", targetActor="seller", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-tgt", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-hub", targetActor="watcher", fineAmount=50)
        denied(g, "seizeCovert", eventId="sz-big", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-hub", targetActor="seller", fineAmount=2000)

        sz_req = dict(eventId="sz-ok", tick=5, group="council", actorId="mayor",
                      covertTradeId="cov-1", caseId="case-hub", targetActor="seller", fineAmount=75)
        assert g.call("seizeCovert", **sz_req)["applied"]
        assert not g.call("seizeCovert", **sz_req)["applied"]
        denied(g, "seizeCovert", eventId="sz-dup", tick=5, group="council", actorId="mayor",
               covertTradeId="cov-1", caseId="case-hub", targetActor="buyer", fineAmount=10)

        assert g.call("balance", accountId="seller")["amount"] == 965   # 1040 - 75
        assert g.call("balance", accountId="treasury")["amount"] == 185  # 110 + 75
        assert g.call("marketStatus", view="public")["taxCollectedTotal"] == "185"
        outsider_post = g.call("marketStatus", view="actor", actorId="outsider")
        assert len(outsider_post["covertTrades"]) == 1 and outsider_post["covertTrades"][0]["confiscated"]
        assert len(outsider_post["seizures"]) == 1

        # Post-seizure appeal reversing case-hub & mandate leadership change -> checkpoint restore must STILL honor historical adjudication and mandate!
        g.call("appeal", appealId="app-hub-dis", caseId="case-hub", actorId="mayor", tick=6, verdict="dismissed",
               newEvidenceIds=[], reason="post-seizure reversal")
        g.call("recordSocial", eventId="s-jw", actorId="watcher", tick=6, kind="join", subject="council")
        g.call("recordSocial", eventId="s-v3", actorId="buyer", tick=6, kind="support", subject="council", other="outsider")
        g.call("recordSocial", eventId="s-v4", actorId="watcher", tick=6, kind="support", subject="council", other="outsider")
        g.call("recordSocial", eventId="s-lv", actorId="mayor", tick=6, kind="leave", subject="council")
        # Live idempotent replays remain valid even after appeal & leadership turnover.
        assert not g.call("setTaxPolicy", eventId="tax-site", tick=2, group="council", actorId="mayor", site="hub", rateBps=1000)["applied"]
        assert not g.call("seizeCovert", **sz_req)["applied"]
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    br2_sha = hashlib.sha256(rest[32:]).hexdigest()
    with GameConnection(cfg, slot, expected_sha256=br2_sha) as g:
        w = g.call("marketStatus", view="world")
        assert w["taxCollectedTotal"] == "185" and w["covertTrades"][0]["confiscated"]
        assert g.call("balance", accountId="treasury")["amount"] == 185
        assert g.call("balance", accountId="seller")["amount"] == 965
        # Verify buyer owns exact lots totaling 4 grain + 2 iron + 3 spice.
        buyer_lots = [l for l in g.call("tradeStatus")["lots"] if l["owner"] == "buyer"]
        assert sorted((l["good"], l["units"]) for l in buyer_lots) == [("grain", 4), ("iron", 2), ("spice", 3)]


def test_parked_law_guard_and_tamper_rejection(root: Path, dotnet: str, GameConnection) -> None:
    # Dependency validation: omitting commerce or institutions fails check-config with missingModule.
    for missing_mod, mods in (("commerce", ["identity", "economy", "institutions", "social", "markets"]),
                              ("institutions", ["identity", "economy", "commerce", "social", "markets"])):
        bad_cfg, _ = _write_cfg(root, f"bad-missing-{missing_mod}", mods, MARKET_PROVIDES)
        chk = subprocess.run(
            [dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(bad_cfg)],
            text=True, capture_output=True, timeout=30, check=False,
        )
        assert chk.returncode != 0
        plan_obj = json.loads(chk.stdout)
        assert not plan_obj["ready"]
        assert any(p["module"] == "markets" and p["code"] == "missingModule" and missing_mod in p["detail"]
                   for p in plan_obj["problems"]), plan_obj

    # Law + appeal + seizure tamper checks (plain checkpoint so image JSON can be forged directly):
    law_cfg, law_slot = _write_cfg(root, "markets-law-plain", MARKET_MODULES, MARKET_PROVIDES)
    with GameConnection(law_cfg, law_slot) as g:
        _setup_settlement(g)
        g.call("setTaxPolicy", eventId="tp-l", tick=0, group="council", actorId="mayor", site="hub", rateBps=1000, good="spice", prohibited=True)
        g.call("trade", eventId="lot-l", kind="stock", actorId="seller", tick=0, site="hub", good="spice", units=2)
        g.call("marketTrade", eventId="cov-l", tick=1, buyer="buyer", seller="seller", site="hub",
               good="spice", lotId="lot-l", units=1, unitPrice=100, covert=True, witnesses=["watcher"])
        g.call("observe", eventId="obs-l", tick=1, text="Witnessed covert spice exchange.", witnesses=["watcher"],
               site="hub", kind="smuggle", subject="seller")
        g.call("report", reportId="rep-l", source="watcher", site="hub", kind="smuggle", tick=1, subject="seller")
        g.call("adjudicate", caseId="case-l", reportId="rep-l", actorId="mayor", tick=1, verdict="dismissed",
               admissibleEvidenceIds=["obs-l"])
        g.call("appeal", appealId="app-l", caseId="case-l", actorId="mayor", tick=2, verdict="upheld",
               newEvidenceIds=[], reason="corroborated")
        assert g.call("seizeCovert", eventId="sz-l", tick=2, group="council", actorId="mayor",
                      covertTradeId="cov-l", caseId="case-l", targetActor="seller", fineAmount=30)["applied"]
        # Second covert trade confiscated via 'sanctioned' verdict + departed target check.
        g.call("marketTrade", eventId="cov-s", tick=2, buyer="outsider", seller="seller", site="hub",
               good="spice", lotId="lot-l", units=1, unitPrice=80, covert=True, witnesses=["watcher"])
        g.call("observe", eventId="obs-s", tick=2, text="Witnessed second covert spice sale.", witnesses=["watcher"],
               site="hub", kind="smuggle", subject="outsider")
        g.call("report", reportId="rep-s", source="watcher", site="hub", kind="smuggle", tick=2, subject="outsider")
        g.call("adjudicate", caseId="case-s", reportId="rep-s", actorId="mayor", tick=2, verdict="sanctioned",
               admissibleEvidenceIds=["obs-s"])
        assert g.call("seizeCovert", eventId="sz-s", tick=2, group="council", actorId="mayor",
                      covertTradeId="cov-s", caseId="case-s", targetActor="outsider", fineAmount=20)["applied"]
        # Exiting covert buyer cannot have a subsequent unseized trade confiscated with fineAmount=0 either; exit works cleanly first.
        g.call("save")

    _, law_rest = law_slot.read_bytes().split(b"\n", 1)
    law_img = json.loads(law_rest[32:])

    # a) Mutating caseAppealCount back to 0 (dismissed initial ruling) fails OpenVerified.
    t_app0 = json.loads(json.dumps(law_img))
    sz_l_idx = next(i for i, e in enumerate(t_app0["markets"]["events"]) if (e.get("seizure") or {}).get("eventId") == "sz-l")
    t_app0["markets"]["events"][sz_l_idx]["caseAppealCount"] = 0
    b_a0, s_a0 = _seal_plain(t_app0)
    p_a0 = root / "tamper-appeal-0.sim"
    p_a0.write_bytes(b_a0)
    _rejected_open(root, dotnet, law_cfg, p_a0, s_a0, "tamper/appeal-0")

    # b) Dropping or out-of-range caseAppealCount fails OpenVerified.
    for label, bad_count in (("null", None), ("oob", 2)):
        t_apx = json.loads(json.dumps(law_img))
        t_apx["markets"]["events"][sz_l_idx]["caseAppealCount"] = bad_count
        b_ax, s_ax = _seal_plain(t_apx)
        p_ax = root / f"tamper-appeal-{label}.sim"
        p_ax.write_bytes(b_ax)
        _rejected_open(root, dotnet, law_cfg, p_ax, s_ax, f"tamper/appeal-{label}")

    # c) Forging seizure tick earlier than the appeal ruling tick (tick=1 < rulingTick=2) fails OpenVerified.
    t_early = json.loads(json.dumps(law_img))
    t_early["markets"]["events"][sz_l_idx]["seizure"]["tick"] = 1
    b_er, s_er = _seal_plain(t_early)
    p_er = root / "tamper-seize-early.sim"
    p_er.write_bytes(b_er)
    _rejected_open(root, dotnet, law_cfg, p_er, s_er, "tamper/seize-before-appeal")

    # Markets setup validation fails if required modules are absent; pay-for-what-you-enable leaves memory-only clean.
    mem_cfg, mem_slot = _write_cfg(root, "mem-only", ["memory"], ["actorIds", "witnesses"])
    with GameConnection(mem_cfg, mem_slot) as g:
        g.call("registerActor", actorId="may")
        g.call("save")
    _, mrest = mem_slot.read_bytes().split(b"\n", 1)
    assert "markets" not in json.loads(mrest[32:])

    no_law_cfg, no_law_slot = _write_cfg(
        root,
        "markets-nolaw",
        ["identity", "economy", "commerce", "institutions", "social", "markets"],
        ["actorIds", "accountIds", "openingBalances"],
    )
    with GameConnection(no_law_cfg, no_law_slot) as g:
        g.call("bindActor", actorId="mayor", hostKey="mayor", kind="person", capabilities=["witness"])
        g.call("bindActor", actorId="buyer", hostKey="buyer", kind="person", capabilities=["witness"])
        g.call("bindActor", actorId="seller", hostKey="seller", kind="person", capabilities=["witness"])
        g.call("openAccount", account="buyer", currency="coin", amount=1000)
        g.call("openAccount", account="seller", currency="coin", amount=0)
        g.call("openAccount", account="treasury", currency="coin", amount=0)
        g.call("recordSocial", eventId="f", actorId="mayor", tick=0, kind="found", subject="g")
        g.call("recordSocial", eventId="j1", actorId="buyer", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="j2", actorId="seller", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="v1", actorId="buyer", tick=0, kind="support", subject="g", other="mayor")
        g.call("recordSocial", eventId="v2", actorId="seller", tick=0, kind="support", subject="g", other="mayor")
        g.call("govern", eventId="ch", tick=0, group="g", actorId="mayor", kind="charter", site="hub", account="treasury")
        g.call("setTaxPolicy", eventId="tp", tick=0, group="g", actorId="mayor", site="hub", rateBps=1000)
        g.call("trade", eventId="lot1", kind="stock", actorId="seller", tick=0, site="hub", good="wood", units=5)
        g.call("marketTrade", eventId="mt1", tick=1, buyer="buyer", seller="seller", site="hub",
               good="wood", lotId="lot1", units=2, unitPrice=100)
        g.call("marketTrade", eventId="cov1", tick=1, buyer="buyer", seller="seller", site="hub",
               good="wood", lotId="lot1", units=1, unitPrice=100, covert=True)
        denied(g, "seizeCovert", eventId="sz1", tick=2, group="g", actorId="mayor",
               covertTradeId="cov1", caseId="c1", targetActor="seller", fineAmount=10)
        g.call("save")

        # Toggle markets off, save, reopen, re-enable -> state intact!
        g.call("configure", version=1, world="markets-nolaw",
               provides=["actorIds", "accountIds", "openingBalances"],
               enable=["identity", "economy", "commerce", "institutions", "social"])
        denied(g, "marketStatus")
        g.call("save")

    _, raw_rest = no_law_slot.read_bytes().split(b"\n", 1)
    base_img = json.loads(raw_rest[32:])

    re_enable_cfg, _ = _write_cfg(
        root,
        "markets-nolaw",
        ["identity", "economy", "commerce", "institutions", "social", "markets"],
        ["actorIds", "accountIds", "openingBalances"],
    )
    with GameConnection(re_enable_cfg, no_law_slot) as g:
        assert g.call("marketStatus", view="world")["taxCollectedTotal"] == "20"

    # Tamper checks against both active and parked markets configurations:
    parked_cfg, _ = _write_cfg(
        root,
        "markets-nolaw",
        ["identity", "economy", "commerce", "institutions", "social"],
        ["actorIds", "accountIds", "openingBalances"],
    )

    # 1) Altered tax rate in markets journal breaks HasExactSettlement tax verification.
    t_rate = json.loads(json.dumps(base_img))
    t_rate["markets"]["events"][0]["policy"]["rateBps"] = 2000
    b1, s1 = _seal_plain(t_rate)
    p1 = root / "tamper-rate.sim"
    p1.write_bytes(b1)
    _rejected_open(root, dotnet, re_enable_cfg, p1, s1, "active/tamper-rate")
    _rejected_open(root, dotnet, parked_cfg, p1, s1, "parked/tamper-rate")

    # 2) Forged tax policy SocialCount / actor breaks historical leader verification.
    t_lead = json.loads(json.dumps(base_img))
    t_lead["markets"]["events"][0]["policy"]["actorId"] = "seller"
    b2, s2 = _seal_plain(t_lead)
    p2 = root / "tamper-leader.sim"
    p2.write_bytes(b2)
    _rejected_open(root, dotnet, re_enable_cfg, p2, s2, "active/tamper-leader")
    _rejected_open(root, dotnet, parked_cfg, p2, s2, "parked/tamper-leader")

    # 3) Missing tax payment in ledger triggers MarketPaymentCount mismatch.
    t_pay = json.loads(json.dumps(base_img))
    t_pay["economy"]["transfers"] = [t for t in t_pay["economy"]["transfers"] if t.get("port") != "marketTax"]
    b3, s3 = _seal_plain(t_pay)
    p3 = root / "tamper-pay.sim"
    p3.write_bytes(b3)
    _rejected_open(root, dotnet, re_enable_cfg, p3, s3, "active/tamper-pay")
    _rejected_open(root, dotnet, parked_cfg, p3, s3, "parked/tamper-pay")

    # 4) Orphan marketLot in commerce with markets omitted fails ValidateMarkets.
    t_orp = json.loads(json.dumps(base_img))
    t_orp["markets"] = None
    b4, s4 = _seal_plain(t_orp)
    p4 = root / "tamper-orphan-lot.sim"
    p4.write_bytes(b4)
    _rejected_open(root, dotnet, parked_cfg, p4, s4, "parked/orphan-marketLot")

    # 5) Forged institutionCount (pre-charter 0 or missing null) fails OpenVerified on both active and parked.
    for label, bad_ic in (("ic0", 0), ("icnull", None)):
        t_ic = json.loads(json.dumps(base_img))
        t_ic["markets"]["events"][0]["institutionCount"] = bad_ic
        b_ic, s_ic = _seal_plain(t_ic)
        p_ic = root / f"tamper-{label}.sim"
        p_ic.write_bytes(b_ic)
        _rejected_open(root, dotnet, re_enable_cfg, p_ic, s_ic, f"active/tamper-{label}")
        _rejected_open(root, dotnet, parked_cfg, p_ic, s_ic, f"parked/tamper-{label}")


def test_dissolution_biginteger_precharter_and_behavior_clock(root: Path, GameConnection) -> None:
    # 1) Dissolving a taxing/banning group on same tick cleanly retires its policy and restores fallback!
    dis_cfg, dis_slot = _write_cfg(root, "markets-dissolve", MARKET_MODULES, MARKET_PROVIDES)
    with GameConnection(dis_cfg, dis_slot) as g:
        _setup_settlement(g)
        g.call("openAccount", account="treasury2", currency="coin", amount=0)
        g.call("recordSocial", eventId="g2-f", actorId="seller", tick=0, kind="found", subject="guild")
        g.call("recordSocial", eventId="g2-j1", actorId="mayor", tick=0, kind="join", subject="guild")
        g.call("recordSocial", eventId="g2-j2", actorId="watcher", tick=0, kind="join", subject="guild")
        g.call("recordSocial", eventId="g2-v1", actorId="mayor", tick=0, kind="support", subject="guild", other="seller")
        g.call("recordSocial", eventId="g2-v2", actorId="watcher", tick=0, kind="support", subject="guild", other="seller")
        g.call("govern", eventId="g2-ch", tick=0, group="guild", actorId="seller", kind="charter", site="hub", account="treasury2")

        g.call("setTaxPolicy", eventId="tp-site", tick=1, group="council", actorId="mayor", site="hub", rateBps=1000)
        g.call("setTaxPolicy", eventId="tp-good-ban", tick=1, group="guild", actorId="seller", site="hub", good="wood", rateBps=2000, prohibited=True)
        g.call("trade", eventId="lot-w", kind="stock", actorId="watcher", tick=1, site="hub", good="wood", units=4)
        g.call("openAccount", account="watcher", currency="coin", amount=100)
        # While guild active, public wood trade is prohibited (and another group's active tax applies if unprohibited).
        denied(g, "marketTrade", eventId="mt-ban", tick=1, buyer="buyer", seller="watcher",
               site="hub", good="wood", lotId="lot-w", units=1, unitPrice=100)
        # Remove prohibition and keep 20% guild override for first trade at tick 2, THEN dissolve guild on SAME tick 2!
        g.call("setTaxPolicy", eventId="tp-good-open", tick=2, group="guild", actorId="seller", site="hub", good="wood", rateBps=2000, prohibited=False)
        assert g.call("marketTrade", eventId="mt-pre-dis", tick=2, buyer="buyer", seller="watcher",
                      site="hub", good="wood", lotId="lot-w", units=1, unitPrice=100)["applied"]
        assert g.call("balance", accountId="treasury2")["amount"] == 20
        # Drain treasury2 cleanly back to watcher, then dissolve guild at tick 2!
        g.call("govern", eventId="g2-vol", tick=2, group="guild", actorId="watcher", kind="volunteer")
        g.call("govern", eventId="g2-srv", tick=2, group="guild", actorId="seller", kind="serve",
               site="hub", other="watcher", reference="mayor", amount=20, service="share", units=1)
        g.call("govern", eventId="g2-dis", tick=2, group="guild", actorId="seller", kind="dissolve")
        # Once guild is dissolved (still tick 2), marketStatus hides guild policy & public wood trade falls back to council 10%!
        pol_groups = {p["group"] for p in g.call("marketStatus")["taxPolicies"]}
        assert "guild" not in pol_groups and "council" in pol_groups
        assert g.call("marketTrade", eventId="mt-post-dis", tick=2, buyer="buyer", seller="watcher",
                      site="hub", good="wood", lotId="lot-w", units=1, unitPrice=100)["applied"]
        assert g.call("balance", accountId="treasury")["amount"] == 10
        assert g.call("balance", accountId="treasury2")["amount"] == 0

        # Departed targetActor is refused even with fineAmount=0.
        g.call("bindActor", actorId="exiter", hostKey="exiter", kind="person", capabilities=["witness"])
        g.call("openAccount", account="exiter", currency="coin", amount=100)
        g.call("trade", eventId="lot-ex", kind="stock", actorId="exiter", tick=3, site="hub", good="ore", units=1)
        g.call("marketTrade", eventId="cov-ex", tick=3, buyer="outsider", seller="exiter", site="hub",
               good="ore", lotId="lot-ex", units=1, unitPrice=50, covert=True, witnesses=["buyer"])
        g.call("observe", eventId="obs-ex", tick=3, text="Ore smuggled.", witnesses=["buyer"], site="hub", kind="smuggle", subject="exiter")
        g.call("report", reportId="rep-ex", source="buyer", site="hub", kind="smuggle", tick=3, subject="exiter")
        g.call("adjudicate", caseId="case-ex", reportId="rep-ex", actorId="mayor", tick=3, verdict="upheld", admissibleEvidenceIds=["obs-ex"])
        g.call("recordSocial", eventId="ex-o2", actorId="exiter", tick=3, kind="exit")
        denied(g, "seizeCovert", eventId="sz-dep-tgt", tick=3, group="council", actorId="mayor",
               covertTradeId="cov-ex", caseId="case-ex", targetActor="exiter", fineAmount=0)
        g.call("save")

    _, dis_rest = dis_slot.read_bytes().split(b"\n", 1)
    dis_sha = hashlib.sha256(dis_rest[32:]).hexdigest()
    with GameConnection(dis_cfg, dis_slot, expected_sha256=dis_sha) as g:
        assert g.call("marketStatus", view="world")["taxCollectedTotal"] == "30"

    # 2) Pre-charter rejection & BigInteger tax product (> long.MaxValue intermediate) & Behavior clock lock:
    big_cfg, big_slot = _write_cfg(
        root,
        "markets-big-clk",
        MARKET_MODULES + ["behavior"],
        MARKET_PROVIDES + ["opportunities", "actionOutcomes"],
    )
    with GameConnection(big_cfg, big_slot) as g:
        _setup_settlement(g)
        g.call("openAccount", account="whale_b", currency="coin", amount=50_000_000_000_000_000)
        g.call("openAccount", account="whale_s", currency="coin", amount=0)
        g.call("bindActor", actorId="whale_b", hostKey="whale_b", kind="person", capabilities=["witness"])
        g.call("bindActor", actorId="whale_s", hostKey="whale_s", kind="person", capabilities=["witness"])
        g.call("openAccount", account="max_s", currency="coin", amount=9_223_372_036_854_775_800)
        g.call("bindActor", actorId="max_s", hostKey="max_s", kind="person", capabilities=["witness"])

        # Shared behavior clock == 0 rejects tick=1 on markets!
        denied(g, "configureMarket", eventId="clk-1", tick=1, site="hub", good="gold", basePrice=100, minPrice=50, maxPrice=200)
        assert g.call("setTaxPolicy", eventId="tp-big", tick=0, group="council", actorId="mayor", site="hub", rateBps=2500)["applied"]
        assert g.call("trade", eventId="lot-big", kind="stock", actorId="whale_s", tick=0, site="hub", good="gold", units=10_000_000)["applied"]
        # gross = 10_000_000 * 1_000_000_000 = 1e16; gross * 2500 = 2.5e19 > long.MaxValue (9.22e18)!
        assert g.call("marketTrade", eventId="mt-big", tick=0, buyer="whale_b", seller="whale_s",
                      site="hub", good="gold", lotId="lot-big", units=10_000_000, unitPrice=1_000_000_000)["applied"]
        assert g.call("balance", accountId="treasury")["amount"] == 2_500_000_000_000_000
        assert g.call("balance", accountId="whale_s")["amount"] == 7_500_000_000_000_000

        # Seller balance overflow guard leaves buyer/seller untouched.
        assert g.call("trade", eventId="lot-ov", kind="stock", actorId="max_s", tick=0, site="hub", good="iron", units=1)["applied"]
        denied(g, "marketTrade", eventId="mt-ov", tick=0, buyer="buyer", seller="max_s",
               site="hub", good="iron", lotId="lot-ov", units=1, unitPrice=100)
        assert g.call("balance", accountId="buyer")["amount"] == 2000
        g.call("save")

    _, big_rest = big_slot.read_bytes().split(b"\n", 1)
    with GameConnection(big_cfg, big_slot, expected_sha256=hashlib.sha256(big_rest[32:]).hexdigest()) as g:
        assert g.call("marketStatus", view="world")["taxCollectedTotal"] == "2500000000000000"

    # Pre-charter check (no behavior): council chartered at tick=5 rejects setTaxPolicy(tick=3) while social.Tick==0.
    pre_cfg, pre_slot = _write_cfg(root, "markets-precharter", MARKET_MODULES, MARKET_PROVIDES)
    with GameConnection(pre_cfg, pre_slot) as g:
        for a in ("m", "b", "w"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("openAccount", account="t_late", currency="coin", amount=0)
        g.call("recordSocial", eventId="pf", actorId="m", tick=0, kind="found", subject="late")
        g.call("recordSocial", eventId="pj1", actorId="b", tick=0, kind="join", subject="late")
        g.call("recordSocial", eventId="pj2", actorId="w", tick=0, kind="join", subject="late")
        g.call("recordSocial", eventId="pv1", actorId="b", tick=0, kind="support", subject="late", other="m")
        g.call("recordSocial", eventId="pv2", actorId="w", tick=0, kind="support", subject="late", other="m")
        g.call("govern", eventId="pch", tick=5, group="late", actorId="m", kind="charter", site="hub", account="t_late")
        denied(g, "setTaxPolicy", eventId="ptp-early", tick=3, group="late", actorId="m", site="hub", rateBps=500)
        assert g.call("setTaxPolicy", eventId="ptp-ok", tick=5, group="late", actorId="m", site="hub", rateBps=500)["applied"]
        denied(g, "recordSocial", eventId="psoc-back", tick=4, actorId="b", kind="see", subject="hub", predicate="market", value="open", confidence=100)
        g.call("save")


def test_pricing_options(root: Path, GameConnection) -> None:
    """#293: signal size, return to base, surplus and later readings over JSON, with a real trade and a reopened save."""
    cfg, slot = _write_cfg(root, "markets-pricing", [*MARKET_MODULES, "network"], MARKET_PROVIDES, encoding="br2")

    def price(g, good, **query):
        return next(q for q in g.call("marketStatus", **query)["quotes"] if q["good"] == good)["currentPrice"]

    with GameConnection(cfg, slot) as g:
        _setup_settlement(g)
        g.call("defineSettlement", eventId="site", tick=0, siteId="hub")
        market = dict(tick=0, site="hub", basePrice=100, minPrice=50, maxPrice=200, stepBps=1000)
        denied(g, "configureMarket", eventId="bad-ref", good="grain", referenceUnits=0, **market)
        denied(g, "configureMarket", eventId="bad-rate", good="grain", meanReversionBpsPerTick=10001, **market)
        assert g.call("configureMarket", eventId="m-plain", good="iron", **market)["applied"]
        assert g.call("configureMarket", eventId="m-grain", good="grain", referenceUnits=100, meanReversionBpsPerTick=100, **market)["applied"]
        g.call("recordMarketSignal", eventId="p-iron", tick=0, site="hub", good="iron", kind="surplus", units=1000)
        g.call("recordMarketSignal", eventId="p-grain", tick=0, site="hub", good="grain", kind="shortage", units=1000)
        assert (price(g, "iron"), price(g, "grain")) == (90, 200)
        plain, scaled = sorted(g.call("marketStatus")["quotes"], key=lambda q: q["good"], reverse=True)
        assert "referenceUnits" not in plain and "meanReversionBpsPerTick" not in plain
        assert scaled["referenceUnits"] == 100 and scaled["meanReversionBpsPerTick"] == 100
        assert g.call("marketStatus", asOfTick=30)["asOfTick"] == 30 and "asOfTick" not in g.call("marketStatus")
        assert (price(g, "iron", asOfTick=30), price(g, "grain", asOfTick=30)) == (90, 170)

        # The trade blends with the returned price: 200 -> 150 after 50 ticks, then (150 + 100) / 2.
        g.call("trade", eventId="lot-p", kind="stock", actorId="seller", tick=50, site="hub", good="grain", units=10)
        assert g.call("marketTrade", eventId="t-p", tick=50, buyer="buyer", seller="seller", site="hub", good="grain",
                      lotId="lot-p", units=2, unitPrice=100)["applied"]
        assert price(g, "grain") == 125 and price(g, "grain", asOfTick=60) == 115
        denied(g, "marketStatus", asOfTick=49)

        signals = g.call("settlementSignals")["settlements"][0]
        assert signals["marketStressScore"] == 12 and "marketSurplusScore" not in signals
        signals = g.call("settlementSignals", includeSurplus=True)["settlements"][0]
        assert signals["marketStressScore"] == 12 and signals["marketSurplusScore"] == 5
        past = g.call("settlementSignals", includeSurplus=True, asOfTick=40)["settlements"][0]
        assert past["marketStressScore"] == 30 and past["marketSurplusScore"] == 5
        g.call("save")
        before = [g.call("marketStatus", asOfTick=60), g.call("settlementSignals", includeSurplus=True, asOfTick=40)]
    with GameConnection(cfg, slot) as g:
        assert [g.call("marketStatus", asOfTick=60), g.call("settlementSignals", includeSurplus=True, asOfTick=40)] == before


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
        test_pricing_taxation_covert_and_seizure(root, GameConnection)
        test_parked_law_guard_and_tamper_rejection(root, args.dotnet, GameConnection)
        test_dissolution_biginteger_precharter_and_behavior_clock(root, GameConnection)
        test_pricing_options(root, GameConnection)
    print("PASS markets: dynamic price bounds, mandate taxation, BigInteger conservation, covert isolation, due-process seizure, pricing options, and tamper checks")


if __name__ == "__main__":
    main()
