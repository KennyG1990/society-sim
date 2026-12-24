"""Coalitions, boycotts, labor strikes, voting-bloc endorsements, non-omniscient norms, ostracism, br2 pinning, and tamper bounds."""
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
BASE_MODULES = ["identity", "memory", "economy", "commerce", "institutions", "social", "markets", "coalitions"]
BASE_PROVIDES = ["actorIds", "witnesses", "accountIds", "openingBalances"]


def denied(game, op, **fields):
    try:
        game.call(op, **fields)
    except ValueError as exc:
        return str(exc)
    raise AssertionError(f"Expected {op} to fail with fields {fields}")


def _cfg(root: Path, name: str, enable: list[str], provides: list[str],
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


def _cooperation_group_id(site: str, need: str, currency: str) -> str:
    payload = json.dumps([site, need, currency], separators=(",", ":")).encode("utf-8")
    return "mutual/" + hashlib.sha256(payload).hexdigest()


def test_coalition_lifecycle_and_boycotts(root: Path, dotnet: str, GameConnection) -> None:
    cfg, slot = _cfg(root, "coalition-boycott", BASE_MODULES, BASE_PROVIDES)
    with GameConnection(cfg, slot) as g:
        for a in ("alice", "bob", "carl", "dana", "exiter", "courier", "courier2", "mig1", "mig2"):
            caps = ["witness", "paidWork"] if a in ("bob", "carl", "courier", "courier2") else ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
            g.call("openAccount", account=a, currency="coin", amount=1000)

        # Form clique & pledge join/leave/idempotency + non-member checks.
        f_req = dict(eventId="cf-1", tick=0, coalitionId="guild-a", founderId="alice", kind="guild", site="hub", purpose="Fair grain trade")
        assert g.call("formCoalition", **f_req)["applied"]
        assert not g.call("formCoalition", **f_req)["applied"]
        assert g.call("pledgeCoalition", eventId="cp-j1", tick=0, coalitionId="guild-a", actorId="bob", kind="join")["applied"]
        assert g.call("pledgeCoalition", eventId="cp-j2", tick=0, coalitionId="guild-a", actorId="carl", kind="join")["applied"]

        denied(g, "declareAction", eventId="da-nm", tick=0, coalitionId="guild-a", actorId="dana",
               actionId="boy-bad", kind="boycott", targetActor="carl")
        denied(g, "pledgeCoalition", eventId="cp-dis-nm", tick=0, coalitionId="guild-a", actorId="bob", kind="dissolve")
        denied(g, "defineNorm", eventId="dn-nm", tick=0, normId="n-bad", kind="hoard",
               trustPenalty=10, affinityPenalty=10, ostracismThreshold=2, description="No hoarding",
               coalitionId="guild-a", actorId="dana")

        # Declare boycott against dana (site="hub", good="grain").
        b_req = dict(eventId="da-boy", tick=0, coalitionId="guild-a", actorId="bob", actionId="boy-dana",
                     kind="boycott", targetActor="dana", site="hub", good="grain")
        assert g.call("declareAction", **b_req)["applied"]
        assert not g.call("declareAction", **b_req)["applied"]

        # Stock lots for dana & carl & barter lots.
        g.call("trade", eventId="lot-dana-g", kind="stock", actorId="dana", tick=0, site="hub", good="grain", units=4)
        g.call("trade", eventId="lot-dana-g2", kind="stock", actorId="dana", tick=0, site="hub", good="grain", units=6)
        g.call("trade", eventId="lot-dana-out", kind="stock", actorId="dana", tick=0, site="outpost", good="grain", units=3)
        g.call("trade", eventId="lot-carl-g", kind="stock", actorId="carl", tick=0, site="hub", good="grain", units=4)
        g.call("trade", eventId="lot-dana-i", kind="stock", actorId="dana", tick=0, site="hub", good="iron", units=4)
        g.call("trade", eventId="lot-bob-g", kind="stock", actorId="bob", tick=0, site="hub", good="grain", units=2)
        g.call("trade", eventId="lot-bob-i", kind="stock", actorId="bob", tick=0, site="hub", good="iron", units=2)
        g.call("trade", eventId="off-dana-g", kind="offer", actorId="dana", tick=0, reference="lot-dana-g", units=2, price=20)
        g.call("trade", eventId="off-carl-g", kind="offer", actorId="carl", tick=0, reference="lot-carl-g", units=2, price=50)

        # Commerce barter blocks BOTH outgoing grain leg AND incoming grain leg, while unrelated iron<->iron succeeds!
        denied(g, "trade", eventId="bar-blk-out", kind="barter", actorId="bob", other="dana",
               tick=0, reference="lot-bob-g", tool="lot-dana-i")
        denied(g, "trade", eventId="bar-blk-in", kind="barter", actorId="bob", other="dana",
               tick=0, reference="lot-bob-i", tool="lot-dana-g2")
        assert g.call("trade", eventId="bar-ok-iron", kind="barter", actorId="bob", other="dana",
                      tick=0, reference="lot-bob-i", tool="lot-dana-i")["applied"]
        # Wrong-site trade succeeds cleanly while hub-scoped boycott is active!
        assert g.call("marketTrade", eventId="mt-outpost", tick=0, buyer="bob", seller="dana",
                      site="outpost", good="grain", lotId="lot-dana-out", units=1, unitPrice=25)["applied"]
        # Commerce buy by bob skips cheaper dana grain offer and matches carl grain offer!
        assert g.call("trade", eventId="buy-1", kind="buy", actorId="bob", other="courier", tick=0,
                      site="hub", good="grain", units=1, price=60, wage=5, due=5)["applied"]
        order = next(d for d in g.call("tradeStatus")["orders"] if d["id"] == "buy-1")
        assert order["seller"] == "carl"
        # Buyer->carrier unrestricted boycott blocks buy & handover!
        assert g.call("declareAction", eventId="da-boy-car", tick=0, coalitionId="guild-a", actorId="bob",
                      actionId="boy-courier2", kind="boycott", targetActor="courier2", site="hub")["applied"]
        denied(g, "trade", eventId="buy-car-blk", kind="buy", actorId="bob", other="courier2", tick=0,
               site="hub", good="grain", units=1, price=60, wage=5, due=5)
        assert g.call("trade", eventId="pick-1", kind="pickup", actorId="courier", tick=0, reference="buy-1", site="hub")["applied"]
        denied(g, "trade", eventId="ho-car-blk", kind="handover", actorId="courier", other="courier2", tick=0, reference="buy-1", site="hub")
        assert g.call("declareAction", eventId="da-end-car", tick=0, coalitionId="guild-a", actorId="alice",
                      actionId="boy-courier2", kind="endBoycott")["applied"]
        # Markets marketTrade for grain with dana rejected while active, iron allowed!
        denied(g, "marketTrade", eventId="mt-blk", tick=0, buyer="bob", seller="dana",
               site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)
        # dana owns lot-bob-i after bar-ok-iron; iron trade succeeds despite grain boycott!
        assert g.call("marketTrade", eventId="mt-iron", tick=0, buyer="bob", seller="dana",
                      site="hub", good="iron", lotId="lot-bob-i", units=1, unitPrice=30)["applied"]

        # Procurement skips cheaper boycotted dana offer and chooses carl; buyer->carrier boycott filters carrier bids.
        g.call("trade", eventId="bid-c", kind="freightBid", actorId="courier2", tick=1, site="hub",
               destination="hub", good="grain", units=1, wage=5, transit=1, due=5)
        g.call("declareAction", eventId="da-boy-c2-proc", tick=1, coalitionId="guild-a", actorId="alice",
               actionId="boy-c2-proc", kind="boycott", targetActor="courier2", site="hub")["applied"]
        g.call("trade", eventId="proc-blk", kind="procure", actorId="alice", tick=1, site="hub",
               good="grain", units=1, price=60, wage=5, due=5)
        assert g.call("trade", eventId="src-blk", kind="source", actorId="alice", tick=1, reference="proc-blk")["applied"]
        assert next(p for p in g.call("tradeStatus")["procurement"] if p["id"] == "proc-blk")["state"] == "noCarrier"
        assert g.call("declareAction", eventId="da-end-c2-proc", tick=1, coalitionId="guild-a", actorId="alice",
                      actionId="boy-c2-proc", kind="endBoycott")["applied"]
        g.call("trade", eventId="proc-1", kind="procure", actorId="alice", tick=1, site="hub",
               good="grain", units=1, price=60, wage=5, due=5)
        g.call("trade", eventId="src-1", kind="source", actorId="alice", tick=1, reference="proc-1")
        st_tr = g.call("tradeStatus")
        proc = next(p for p in st_tr["procurement"] if p["id"] == "proc-1")
        assert proc["state"] == "ordered"
        assert next(d for d in st_tr["orders"] if d["id"] == proc["orderId"])["seller"] == "carl"

        # Ending boycott restores trade eligibility with dana cleanly.
        assert g.call("declareAction", eventId="da-endb", tick=2, coalitionId="guild-a", actorId="alice",
                      actionId="boy-dana", kind="endBoycott")["applied"]
        assert g.call("marketTrade", eventId="mt-unblk", tick=2, buyer="bob", seller="dana",
                      site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)["applied"]

        # Bounded untilTick boycott expires automatically at tick == untilTick & historical asOfTick works accurately.
        assert g.call("declareAction", eventId="da-tmpb", tick=2, coalitionId="guild-a", actorId="bob",
                      actionId="boy-temp", kind="boycott", targetActor="dana", untilTick=4)["applied"]
        st_at1 = {a["actionId"]: a["active"] for a in g.call("coalitionStatus", coalitionId="guild-a", asOfTick=1)["actions"]}
        assert st_at1["boy-dana"] is True and st_at1["boy-temp"] is False, st_at1
        st_at2 = {a["actionId"]: a["active"] for a in g.call("coalitionStatus", coalitionId="guild-a", asOfTick=2)["actions"]}
        assert st_at2["boy-dana"] is False and st_at2["boy-temp"] is True, st_at2
        denied(g, "marketTrade", eventId="mt-tmp-blk", tick=3, buyer="carl", seller="dana",
               site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)
        assert g.call("marketTrade", eventId="mt-tmp-exp", tick=4, buyer="carl", seller="dana",
                      site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)["applied"]

        # Leave by last active member auto-dissolves coalition and ends active actions cleanly!
        assert g.call("formCoalition", eventId="cf-lv", tick=4, coalitionId="tmp-leave", founderId="exiter", kind="clique")["applied"]
        assert g.call("pledgeCoalition", eventId="cp-lvj", tick=4, coalitionId="tmp-leave", actorId="bob", kind="join")["applied"]
        assert g.call("declareAction", eventId="da-lvb", tick=4, coalitionId="tmp-leave", actorId="exiter",
                      actionId="boy-lv", kind="boycott", targetActor="dana")["applied"]
        # Founder exit leaves coalition active & lets surviving member dissolve OR leave!
        assert g.call("formCoalition", eventId="cf-2", tick=4, coalitionId="tmp-c", founderId="exiter", kind="clique")["applied"]
        assert g.call("pledgeCoalition", eventId="cp-2j", tick=4, coalitionId="tmp-c", actorId="bob", kind="join")["applied"]
        assert g.call("pledgeCoalition", eventId="cp-2j2", tick=4, coalitionId="tmp-c", actorId="carl", kind="join")["applied"]
        assert g.call("declareAction", eventId="da-2b", tick=4, coalitionId="tmp-c", actorId="exiter",
                      actionId="boy-c2", kind="boycott", targetActor="dana")["applied"]
        g.call("recordSocial", eventId="soc-ex", actorId="exiter", tick=4, kind="exit")
        st_ex = g.call("coalitionStatus", coalitionId="tmp-c")
        assert st_ex["coalitions"][0]["activeMembers"] == ["bob", "carl"]
        assert g.call("pledgeCoalition", eventId="cp-lv-last", tick=4, coalitionId="tmp-leave", actorId="bob", kind="leave")["applied"]
        st_lv = g.call("coalitionStatus", coalitionId="tmp-leave")
        assert st_lv["coalitions"][0]["dissolved"] and st_lv["coalitions"][0]["activeMembers"] == []
        assert not st_lv["actions"][0]["active"] and st_lv["actions"][0]["endedTick"] == 4
        # Surviving member bob dissolves tmp-c after founder exited; boycott ends immediately!
        assert g.call("pledgeCoalition", eventId="cp-2dis", tick=5, coalitionId="tmp-c", actorId="bob", kind="dissolve")["applied"]
        assert g.call("marketTrade", eventId="mt-after-dis", tick=5, buyer="carl", seller="dana",
                      site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)["applied"]

        # Stale-tick Trade/MarketTrade behind CoalitionsTick (5) must fail cleanly!
        denied(g, "trade", eventId="tr-stale", kind="stock", actorId="bob", tick=4, site="hub", good="grain", units=1)
        denied(g, "marketTrade", eventId="mt-stale", tick=4, buyer="carl", seller="dana",
               site="hub", good="grain", lotId="lot-dana-g2", units=1, unitPrice=25)

        # Lifecycle migrate -> dissolve -> arrive round-trip AND migrate -> arrive requiring explicit rejoin!
        g.call("recordLifecycle", eventId="lf-mig1-a", tick=5, actorId="mig1", kind="arrive")
        g.call("recordLifecycle", eventId="lf-mig2-a", tick=5, actorId="mig2", kind="arrive")
        assert g.call("pledgeCoalition", eventId="cp-g-mig2", tick=5, coalitionId="guild-a", actorId="mig2", kind="join")["applied"]
        assert g.call("formCoalition", eventId="cf-mig", tick=5, coalitionId="mig-dis", founderId="mig1", kind="clique")["applied"]
        assert g.call("pledgeCoalition", eventId="cp-migj", tick=5, coalitionId="mig-dis", actorId="mig2", kind="join")["applied"]
        g.call("recordLifecycle", eventId="lf-mig1-m", tick=6, actorId="mig1", kind="migrate")
        assert g.call("pledgeCoalition", eventId="cp-mig-dis", tick=6, coalitionId="mig-dis", actorId="mig2", kind="dissolve")["applied"]
        g.call("recordLifecycle", eventId="lf-mig1-ret", tick=7, actorId="mig1", kind="arrive")

        # mig2 migrates out of guild-a and returns: membership MUST remain revoked until mig2 explicitly joins again!
        g.call("recordLifecycle", eventId="lf-mig2-m", tick=7, actorId="mig2", kind="migrate")
        assert "mig2" not in g.call("coalitionStatus", coalitionId="guild-a")["coalitions"][0]["activeMembers"]
        g.call("recordLifecycle", eventId="lf-mig2-r", tick=8, actorId="mig2", kind="arrive")
        assert "mig2" not in g.call("coalitionStatus", coalitionId="guild-a")["coalitions"][0]["activeMembers"]
        denied(g, "declareAction", eventId="da-mig2-nr", tick=8, coalitionId="guild-a", actorId="mig2",
               actionId="boy-nr", kind="boycott", targetActor="dana")
        assert g.call("pledgeCoalition", eventId="cp-mig2-rej", tick=8, coalitionId="guild-a", actorId="mig2", kind="join")["applied"]
        assert "mig2" in g.call("coalitionStatus", coalitionId="guild-a")["coalitions"][0]["activeMembers"]
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        st = g.call("coalitionStatus", coalitionId="tmp-c")
        assert st["coalitions"][0]["dissolved"] and not st["actions"][0]["active"]
        st_m = g.call("coalitionStatus", coalitionId="mig-dis")
        assert st_m["coalitions"][0]["dissolved"]

    # Configure guard: enabling behavior while coalitions.Tick > 0 must be rejected!
    cfg_t, slot_t = _cfg(root, "coalition-beh-clock", ["identity", "social", "coalitions"], ["actorIds"])
    with GameConnection(cfg_t, slot_t) as g:
        g.call("bindActor", actorId="p1", hostKey="p1", kind="person")
        assert g.call("formCoalition", eventId="cf-clk", tick=2, coalitionId="c-clk", founderId="p1", kind="clique")["applied"]
        denied(g, "configure", version=1, world="coalition-beh-clock",
               provides=["actorIds", "opportunities", "actionOutcomes"],
               enable=["identity", "behavior", "social", "coalitions"])


def test_strikes_workday_workshops_and_cooperation(root: Path, GameConnection) -> None:
    # 1) Workday strike with in-flight shift & minWage threshold + automatic untilTick resumption.
    w_cfg, w_slot = _cfg(
        root,
        "coalition-workday",
        ["identity", "economy", "social", "workday", "coalitions"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(w_cfg, w_slot) as g:
        for a in ("emp1", "worker", "w2", "w3"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["paidWork", "witness"])
            g.call("openAccount", account=a, currency="coin", amount=500)
        g.call("setupWorkday", residents=[
            dict(actor="worker", home="mill", account="worker"),
            dict(actor="w2", home="outpost", account="w2"),
            dict(actor="w3", home="mill", account="w3"),
        ], routes=[
            dict(id="r-main", source="mill", destination="hub", good="flour", employer="emp1",
                 targetStock=5, batch=1, productionTicks=2, travelTicks=1, wage=10, initialStock=0, carrier="worker"),
            dict(id="r-outpost", source="outpost", destination="hub", good="grain", employer="emp1",
                 targetStock=5, batch=1, productionTicks=2, travelTicks=1, wage=10, initialStock=0, carrier="w2"),
            dict(id="r-high", source="mill", destination="hub", good="iron", employer="emp1",
                 targetStock=5, batch=1, productionTicks=2, travelTicks=1, wage=20, initialStock=0, carrier="w3"),
        ])
        g.call("advanceWorkday", targetTick=1)
        wd1 = {w["actor"]: w for w in g.call("workdayStatus")["workers"]}
        assert wd1["worker"]["phase"] == "producing" and wd1["worker"]["trip"] == 1
        # Declare strike at tick 1 (minWage=15 > worker wage=10 at mill) until tick 8!
        assert g.call("formCoalition", eventId="u-f", tick=1, coalitionId="mill-union", founderId="worker", kind="union")["applied"]
        assert g.call("pledgeCoalition", eventId="u-j2", tick=1, coalitionId="mill-union", actorId="w2", kind="join")["applied"]
        assert g.call("pledgeCoalition", eventId="u-j3", tick=1, coalitionId="mill-union", actorId="w3", kind="join")["applied"]
        assert g.call("declareAction", eventId="u-s", tick=1, coalitionId="mill-union", actorId="worker",
                      actionId="st-1", kind="strike", targetActor="emp1", site="mill", minWage=15, untilTick=8)["applied"]
        # Advance to tick 7: worker finishes trip 1 and stays idle, while w2 (wrong site) & w3 (wage >= minWage) keep working!
        g.call("advanceWorkday", targetTick=7)
        wd7 = {w["actor"]: w for w in g.call("workdayStatus")["workers"]}
        assert wd7["worker"]["phase"] == "idle" and wd7["worker"]["trip"] == 1
        assert wd7["w2"]["trip"] >= 2 and wd7["w3"]["trip"] >= 2, wd7
        assert g.call("balance", accountId="worker")["amount"] == 510
        # Advance across tick 8 (untilTick expired): worker immediately resumes trip 2!
        g.call("advanceWorkday", targetTick=9)
        wd9 = {w["actor"]: w for w in g.call("workdayStatus")["workers"]}
        assert wd9["worker"]["trip"] == 2 and wd9["worker"]["phase"] == "producing"
        # A target before coalition history stays refused. Reaching that history lets the workday catch up (#292).
        assert g.call("pledgeCoalition", eventId="u-dis10", tick=10, coalitionId="mill-union", actorId="worker", kind="dissolve")["applied"]
        denied(g, "advanceWorkday", targetTick=9)
        assert g.call("advanceWorkday", targetTick=10) == {"tick": 10, "reached": True}
        g.call("save")

    # 2) Workshop strike + Cooperation voting-bloc endorsement & volunteer strike + SecretBallot invariance:
    from autonomy import site as autonomy_site
    c_cfg, c_slot = _cfg(
        root,
        "coalition-coop-shop",
        ["identity", "economy", "behavior", "social", "commerce", "institutions", "cooperation", "coalitions"],
        ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    )
    with GameConnection(c_cfg, c_slot) as g:
        def step(until: int) -> None:
            batch = g.call("autonomyStatus")["batch"]
            for _ in range(100):
                batch += 1
                page = g.call("advanceAutonomy", until=until, budget=128, batch=batch)
                if page["caughtUp"]:
                    return
            raise AssertionError(f"Autonomy scheduler stalled before tick {until}")

        g.call("setupAutonomy", sites=[autonomy_site("camp")], execution="sim")
        g.call("defineNeed", needId="hunger", capacity=100, decay=1)
        for a, level in (("m1", 90), ("m2", 90), ("m3", 90), ("needy", 67), ("boss", 90)):
            caps = ["witness", "paidWork"] if a != "needy" else ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
            g.call("openAccount", account=a, currency="coin", amount=500)
            g.call("openAccount", account=f"trs-{a}", currency="coin", amount=0)
            if a != "boss":
                g.call("addNeed", actorId=a, needId="hunger", level=level)
                g.call("enrollActor", actorId=a, home="camp")
        g.call("recordSocial", eventId="p-r", actorId="needy", tick=0, kind="help", other="m1")
        # Workshop strike: m1 applies for work, boss permits workshop & records demand; strike skips m1 until ended!
        g.call("trade", eventId="w-in", kind="stock", actorId="boss", tick=0, site="camp", good="wool", units=4)
        g.call("trade", eventId="w-tl", kind="stock", actorId="boss", tick=0, site="camp", good="loom", units=1)
        g.call("trade", eventId="w-perm", kind="workshop", actorId="boss", tick=0, site="camp", good="cloth",
               reference="w-in", tool="w-tl", units=4, price=30, unitCost=1, wage=5, due=5)
        g.call("trade", eventId="w-app", kind="applyWork", actorId="m1", tick=0, site="camp", good="cloth",
               units=4, wage=5, due=5)
        g.call("trade", eventId="w-d1", kind="shortage", actorId="m2", tick=0, site="camp", good="cloth")
        g.call("trade", eventId="w-d2", kind="shortage", actorId="m3", tick=0, site="camp", good="cloth")

        assert g.call("formCoalition", eventId="sc-f", tick=0, coalitionId="bloc-1", founderId="m1", kind="bloc")["applied"]
        assert g.call("pledgeCoalition", eventId="sc-j2", tick=0, coalitionId="bloc-1", actorId="m3", kind="join")["applied"]
        assert g.call("pledgeCoalition", eventId="sc-j3", tick=0, coalitionId="bloc-1", actorId="needy", kind="join")["applied"]
        # Good-filtered boycott (good="grain") MUST NOT block unrelated "cloth" workshop or cooperation aid!
        assert g.call("declareAction", eventId="sc-boy-g", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="boy-boss-grain", kind="boycott", targetActor="boss", site="camp", good="grain")["applied"]
        assert g.call("declareAction", eventId="sc-boy-ng", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="boy-needy-grain", kind="boycott", targetActor="needy", site="camp", good="grain")["applied"]
        # Strike at wrong site or minWage <= bid.Wage (5) leaves workshop ready; minWage=10 (> 5) blocks it!
        assert g.call("declareAction", eventId="sc-ws-wsite", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="wk-str-other", kind="strike", targetActor="boss", site="other-site", minWage=10)["applied"]
        assert g.call("declareAction", eventId="sc-ws-low", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="wk-str-low", kind="strike", targetActor="boss", site="camp", minWage=5)["applied"]
        assert g.call("planWorkshop", eventId="pw-0", tick=0, site="camp", good="cloth")["state"] == "ready"
        assert g.call("declareAction", eventId="sc-ws", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="wk-strike", kind="strike", targetActor="boss", site="camp", minWage=10)["applied"]
        assert g.call("planWorkshop", eventId="pw-1", tick=0, site="camp", good="cloth")["state"] == "idle"
        assert g.call("declareAction", eventId="sc-we", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="wk-strike", kind="endStrike")["applied"]
        assert g.call("planWorkshop", eventId="pw-2", tick=0, site="camp", good="cloth")["state"] == "ready"

        # Cooperation voting bloc endorsement + strike withholding:
        # m3 has higher initiative (90) than m2 (40), so without endorsement voters choose m3; with endorse(m2), bloc {m1,m3,needy} elects m2!
        coop_group = _cooperation_group_id("camp", "hunger", "coin")
        assert g.call("declareAction", eventId="sc-end", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="end-m2", kind="endorse", targetActor="m2", group=coop_group)["applied"]
        # m1 strikes against needy -> refuses to serve needy's cooperation aid!
        assert g.call("declareAction", eventId="sc-str-n", tick=0, coalitionId="bloc-1", actorId="m1",
                      actionId="str-needy", kind="strike", targetActor="needy", site="camp")["applied"]
        g.call("setCooperation", actorId="needy", needId="hunger", revision=1, initiative=50, trustFloor=20, maxContribution=20, reserve=10, maxShare=0, fee=0)
        g.call("setCooperation", actorId="m1", needId="hunger", revision=1, initiative=60, trustFloor=20, maxContribution=20, reserve=10, maxShare=20, fee=5)
        g.call("setCooperation", actorId="m2", needId="hunger", revision=1, initiative=40, trustFloor=20, maxContribution=20, reserve=10, maxShare=0, fee=0)
        g.call("setCooperation", actorId="m3", needId="hunger", revision=1, initiative=90, trustFloor=20, maxContribution=20, reserve=10, maxShare=0, fee=0)

        # Tick 0 registers waiting; Tick 1 runs TryOrganize -> bloc {m1, m3, needy} votes endorsed m2 (3/4 > majority),
        # m2 wins mandate ("noWorker" because m1 strikes against needy)!
        step(0)
        step(1)
        coop_v = g.call("cooperationStatus", actorId="needy")
        votes_by = {b["actor"]: b.get("choice") for b in coop_v["last"]["votes"]}
        assert votes_by["m1"] == "m2" and votes_by["m3"] == "m2" and coop_v["last"]["leader"] == "m2" and coop_v["last"]["reason"] == "noWorker", coop_v

        # End strike against needy at tick 1 -> m1 immediately serves needy on tick 2!
        assert g.call("declareAction", eventId="sc-str-end", tick=1, coalitionId="bloc-1", actorId="m1",
                      actionId="str-needy", kind="endStrike")["applied"]
        step(2)
        coop_v2 = g.call("cooperationStatus", actorId="needy")
        assert coop_v2["last"]["reason"] == "served" and coop_v2["last"]["worker"] == "m1", coop_v2

        # Formal secret ballots remain invariant to coalition endorse!
        g.call("recordSocial", eventId="i-f", actorId="m1", tick=2, kind="found", subject="town-council")
        g.call("recordSocial", eventId="i-j2", actorId="m2", tick=2, kind="join", subject="town-council")
        g.call("recordSocial", eventId="i-j3", actorId="m3", tick=2, kind="join", subject="town-council")
        g.call("recordSocial", eventId="i-v2", actorId="m2", tick=2, kind="support", subject="town-council", other="m1")
        g.call("recordSocial", eventId="i-v3", actorId="m3", tick=2, kind="support", subject="town-council", other="m1")
        g.call("govern", eventId="i-ch", tick=2, group="town-council", actorId="m1", kind="charter", site="camp", account="trs-m1")
        g.call("govern", eventId="i-sb", tick=2, group="town-council", actorId="m1", kind="openBallot",
               ballotId="bal-1", closeTick=3, candidates=["m2", "m3"])
        g.call("govern", eventId="i-vbal", tick=2, group="town-council", actorId="m1", kind="castSecretBallot",
               ballotId="bal-1", choice="m3")
        g.call("govern", eventId="i-vbal2", tick=2, group="town-council", actorId="m2", kind="castSecretBallot",
               ballotId="bal-1", choice="m3")
        step(3)
        g.call("govern", eventId="i-cbal", tick=3, group="town-council", actorId="m1", kind="closeBallot", ballotId="bal-1")
        iv = g.call("institutionStatus", group="town-council", actorId="m1")
        assert iv["ballots"][0]["winner"] == "m3", iv
        g.call("save")

    # 3) Host-mode retireActor removes actor from active coalition membership cleanly:
    r_cfg, r_slot = _cfg(
        root,
        "coalition-retire",
        ["identity", "behavior", "social", "coalitions"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(r_cfg, r_slot) as g:
        g.call("setupAutonomy", sites=[autonomy_site("camp")], execution="host")
        g.call("defineNeed", needId="rest", capacity=100, decay=1)
        for a in ("ret1", "ally", "tgt"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("addNeed", actorId="ret1", needId="rest", level=50)
        g.call("enrollActor", actorId="ret1", home="camp")
        assert g.call("formCoalition", eventId="rf-1", tick=0, coalitionId="ret-c", founderId="ret1", kind="clique")["applied"]
        assert g.call("pledgeCoalition", eventId="rj-1", tick=0, coalitionId="ret-c", actorId="ally", kind="join")["applied"]
        # Parking social & coalitions while coalitions has events must block retireActor until restored!
        g.call("configure", version=1, world="coalition-retire",
               enable=["identity", "behavior"],
               provides=["actorIds", "opportunities", "actionOutcomes"])
        denied(g, "retireActor", world="coalition-retire", eventId="ret-parked", actorId="ret1",
               identityRevision=1, revision=0, tick=0, reason="retired")
        g.call("configure", version=1, world="coalition-retire",
               enable=["identity", "behavior", "social", "coalitions"],
               provides=["actorIds", "opportunities", "actionOutcomes"])
        assert g.call("retireActor", world="coalition-retire", eventId="ret-ev", actorId="ret1",
                      identityRevision=1, revision=0, tick=0, reason="retired")["applied"]
        st_r = g.call("coalitionStatus", coalitionId="ret-c")
        assert st_r["coalitions"][0]["activeMembers"] == ["ally"]
        denied(g, "declareAction", eventId="rda-1", tick=0, coalitionId="ret-c", actorId="ret1",
               actionId="rb-1", kind="boycott", targetActor="tgt")
        g.call("save")
    _, rrest = r_slot.read_bytes().split(b"\n", 1)
    with GameConnection(r_cfg, r_slot, expected_sha256=hashlib.sha256(rrest[32:]).hexdigest()) as g:
        assert g.call("coalitionStatus", coalitionId="ret-c")["coalitions"][0]["activeMembers"] == ["ally"]


def test_norms_ostracism_br2_and_tamper(root: Path, dotnet: str, GameConnection) -> None:
    # Dependency check + pay-for-what-you-enable check:
    bad_cfg, _ = _cfg(root, "bad-coalition-dep", ["identity", "coalitions"], ["actorIds"])
    chk = subprocess.run([dotnet, str(root / "SocietySim.Cli.dll"), "check-config", str(bad_cfg)],
                         text=True, capture_output=True, timeout=30, check=False)
    assert chk.returncode != 0
    plan_obj = json.loads(chk.stdout)
    assert not plan_obj["ready"] and any(p["module"] == "coalitions" and p["code"] == "missingModule" and "social" in p["detail"]
                                         for p in plan_obj["problems"])

    mem_cfg, mem_slot = _cfg(root, "mem-no-coalitions", ["memory"], ["actorIds", "witnesses"])
    with GameConnection(mem_cfg, mem_slot) as g:
        g.call("registerActor", actorId="a")
        g.call("save")
    _, mrest = mem_slot.read_bytes().split(b"\n", 1)
    assert "coalitions" not in json.loads(mrest[32:])

    # Full non-omniscient norm + ostracism + br2 pinning scenario:
    cfg, slot = _cfg(
        root,
        "coalitions-br2",
        BASE_MODULES,
        BASE_PROVIDES,
        encoding="br2",
        compaction={"retainObservations": 1, "retainTransfers": 8, "retainUses": 8},
    )
    with GameConnection(cfg, slot) as g:
        for a in ("obs1", "obs2", "rogue", "liar", "deceased"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
            g.call("openAccount", account=a, currency="coin", amount=500)

        # Site-scoped norms (site="hub"), coalition-scoped norm, and settlement-wide norm (site=None):
        assert g.call("formCoalition", eventId="nc-f", tick=0, coalitionId="honest-guild", founderId="obs1", kind="guild", site="hub")["applied"]
        assert g.call("pledgeCoalition", eventId="nc-j", tick=0, coalitionId="honest-guild", actorId="obs2", kind="join")["applied"]
        assert g.call("defineNorm", eventId="dn-1", tick=0, normId="honest-trade", kind="fraud",
                      trustPenalty=14, affinityPenalty=10, ostracismThreshold=2,
                      description="Penalize adulteration", coalitionId="honest-guild", actorId="obs1", site="hub")["applied"]
        assert g.call("defineNorm", eventId="dn-wide", tick=0, normId="civic-trust", kind="conduct",
                      trustPenalty=10, affinityPenalty=6, ostracismThreshold=2,
                      description="General conduct norm")["applied"]
        assert g.call("defineNorm", eventId="dn-prewd", tick=0, normId="pre-wd-norm", kind="conduct",
                      trustPenalty=4, affinityPenalty=2, ostracismThreshold=3,
                      description="Historical pre-withdrawal norm")["applied"]
        denied(g, "defineNorm", eventId="dn-bad", tick=0, normId="bad-p", kind="fraud",
               trustPenalty=0, affinityPenalty=0, ostracismThreshold=2, description="Zero penalties invalid")
        # Non-member cannot define or enforce coalition-scoped norm.
        denied(g, "defineNorm", eventId="dn-nonmem", tick=0, normId="nonmem-n", kind="fraud",
               trustPenalty=5, affinityPenalty=5, ostracismThreshold=2, description="No nonmember norm",
               coalitionId="honest-guild", actorId="rogue")
        # Dissolve temporary coalition & check dissolved coalition norm cannot accept new breaches!
        assert g.call("formCoalition", eventId="nc-dis-f", tick=0, coalitionId="gone-guild", founderId="obs1", kind="clique")["applied"]
        assert g.call("defineNorm", eventId="dn-gone", tick=0, normId="gone-norm", kind="fraud",
                      trustPenalty=6, affinityPenalty=4, ostracismThreshold=2,
                      description="Gone coalition norm", coalitionId="gone-guild", actorId="obs1")["applied"]
        assert g.call("pledgeCoalition", eventId="nc-dis-p", tick=0, coalitionId="gone-guild", actorId="obs1", kind="dissolve")["applied"]

        # Record valid & invalid evidence:
        g.call("observe", eventId="obs-cited", tick=0, text="Caught rogue adulterating sacks.", witnesses=["obs1"],
               site="hub", kind="fraud", subject="rogue")
        g.call("observe", eventId="obs-cited-2", tick=2, text="Caught rogue second time at hub.", witnesses=["obs1"],
               site="hub", kind="fraud", subject="rogue")
        g.call("observe", eventId="obs-nosite", tick=0, text="Unsited memory event.", witnesses=["obs1"],
               kind="fraud", subject="rogue")
        g.call("observe", eventId="obs-other-site", tick=0, text="Out of jurisdiction.", witnesses=["obs1"],
               site="other-site", kind="fraud", subject="rogue")
        g.call("observe", eventId="obs-wrong-subj", tick=0, text="Innocent act.", witnesses=["obs1"],
               site="hub", kind="fraud", subject="obs2")
        g.call("recordSocial", eventId="see-exp", actorId="obs1", tick=0, kind="see", subject="rogue",
               predicate="conduct", value="cheat", until=2)
        g.call("recordSocial", eventId="see-wd", actorId="obs1", tick=0, kind="see", subject="rogue",
               predicate="conduct", value="shortweight", until=10)
        g.call("recordSocial", eventId="wd-see", actorId="obs1", tick=0, kind="withdraw", reference="see-wd")
        g.call("recordLifecycle", eventId="lf-arr", tick=0, actorId="deceased", kind="arrive")
        g.call("recordSocial", eventId="see-ok", actorId="obs1", tick=0, kind="see", subject="rogue",
               predicate="conduct", value="bribe", until=10)
        g.call("recordSocial", eventId="tell-h", actorId="obs1", tick=0, kind="tell", other="obs2", reference="see-ok")
        # Charter a council & archive a social observation for study/reading hearsay norm citation!
        g.call("recordSocial", eventId="arch-f", actorId="obs1", tick=0, kind="found", subject="arch-council")
        g.call("recordSocial", eventId="arch-j", actorId="obs2", tick=0, kind="join", subject="arch-council")
        g.call("recordSocial", eventId="arch-j3", actorId="liar", tick=0, kind="join", subject="arch-council")
        g.call("recordSocial", eventId="arch-v2", actorId="obs2", tick=0, kind="support", subject="arch-council", other="obs1")
        g.call("recordSocial", eventId="arch-v3", actorId="liar", tick=0, kind="support", subject="arch-council", other="obs1")
        g.call("openAccount", account="arch-trs", currency="coin", amount=0)
        g.call("govern", eventId="arch-ch", tick=0, group="arch-council", actorId="obs1", kind="charter", site="hub", account="arch-trs")
        g.call("recordSocial", eventId="see-arch", actorId="obs1", tick=0, kind="see", subject="rogue",
               predicate="archiveLog", value="tamper", until=10)
        g.call("govern", eventId="arch-put", tick=0, group="arch-council", actorId="obs1", kind="archive", reference="see-arch")

        # Belief weighting vs effective edge: rogue tells obs1 a grain-quality rumor (conf=80) before norm penalties!
        g.call("recordSocial", eventId="see-r-claim", actorId="rogue", tick=0, kind="see", subject="hub-grain",
               predicate="quality", value="pure", until=10, confidence=80)
        g.call("recordSocial", eventId="tell-r-claim", actorId="rogue", tick=0, kind="tell", other="obs1", reference="see-r-claim")
        bel_pre = next(b for b in g.call("socialStatus", actorId="obs1", subject="hub-grain")["beliefs"] if b["predicate"] == "quality")
        assert bel_pre["confidence"] == 36, bel_pre  # (80 * 9 / 10) * 50 / 100

        # Liar tells obs1 a fabrication blaming rogue! Unexposed lie must NEVER smear rogue!
        g.call("recordSocial", eventId="l-pers", actorId="liar", tick=0, kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("recordSocial", eventId="lie-rogue", actorId="liar", tick=0, kind="lie", other="obs1",
               subject="rogue", predicate="conduct", value="thief", until=10)

        # Tick=1 events (after all tick=0 social events): un-relayed withdrawal scenario + study/reading hearsay!
        g.call("recordSocial", eventId="see-wd-unrel", actorId="obs1", tick=1, kind="see", subject="rogue",
               predicate="conduct", value="late-wd", until=10)
        g.call("recordSocial", eventId="tell-wd-unrel", actorId="obs1", tick=1, kind="tell", other="obs2", reference="see-wd-unrel")
        g.call("govern", eventId="arch-read", tick=1, group="arch-council", actorId="obs2", kind="study", reference="arch-put")

        # Negative norm breach controls -> zero stigma on rogue!
        denied(g, "reportNormBreach", eventId="nb-unk", tick=1, normId="honest-trade", observerId="obs1",
               offenderId="rogue", evidenceId="fabricated-id", site="hub")
        denied(g, "reportNormBreach", eventId="nb-site", tick=1, normId="honest-trade", observerId="obs1",
               offenderId="rogue", evidenceId="obs-other-site", site="hub")
        denied(g, "reportNormBreach", eventId="nb-nosite", tick=1, normId="honest-trade", observerId="obs1",
               offenderId="rogue", evidenceId="obs-nosite", site="hub")
        denied(g, "reportNormBreach", eventId="nb-soc-site", tick=1, normId="honest-trade", observerId="obs2",
               offenderId="rogue", evidenceId="tell-h", site="hub")
        denied(g, "reportNormBreach", eventId="nb-wide-nosite", tick=1, normId="civic-trust", observerId="obs1",
               offenderId="rogue", evidenceId="obs-nosite", site="hub")
        denied(g, "reportNormBreach", eventId="nb-wide-socsite", tick=1, normId="civic-trust", observerId="obs2",
               offenderId="rogue", evidenceId="tell-h", site="hub")
        denied(g, "reportNormBreach", eventId="nb-self", tick=1, normId="civic-trust", observerId="rogue",
               offenderId="rogue", evidenceId="see-r-claim")
        denied(g, "reportNormBreach", eventId="nb-nm-enf", tick=1, normId="honest-trade", observerId="liar",
               offenderId="rogue", evidenceId="obs-cited", site="hub")
        denied(g, "reportNormBreach", eventId="nb-gone-live", tick=1, normId="gone-norm", observerId="obs1",
               offenderId="rogue", evidenceId="obs-cited")
        denied(g, "reportNormBreach", eventId="nb-subj", tick=1, normId="honest-trade", observerId="obs1",
               offenderId="rogue", evidenceId="obs-wrong-subj", site="hub")
        denied(g, "reportNormBreach", eventId="nb-wd", tick=1, normId="civic-trust", observerId="obs1",
               offenderId="rogue", evidenceId="see-wd")
        denied(g, "reportNormBreach", eventId="nb-lie", tick=1, normId="civic-trust", observerId="obs1",
               offenderId="rogue", evidenceId="lie-rogue")
        rel_zero = next(r for r in g.call("socialStatus", actorId="obs1")["relationships"] if r["other"] == "rogue")
        assert rel_zero["trust"] == 50 and rel_zero["affinity"] == 1, rel_zero

        # Pre-withdrawal breach on obs2 works at tick=1; then obs1 withdraws see-wd-unrel without telling obs2 -> tick=2 rejected!
        assert g.call("reportNormBreach", eventId="nb-prewd", tick=1, normId="pre-wd-norm", observerId="obs2",
                      offenderId="rogue", evidenceId="tell-wd-unrel")["applied"]
        # Settlement-wide hearsay breach on obs2 -> half penalty (10/2 = 5 trust, 6/2 = 3 affinity) plus pre-wd (2, 1)!
        assert g.call("reportNormBreach", eventId="nb-h1", tick=1, normId="civic-trust", observerId="obs2",
                      offenderId="rogue", evidenceId="tell-h")["applied"]
        # Citing underlying origin see-ok after citing its receipt tell-h MUST BE REJECTED!
        denied(g, "reportNormBreach", eventId="nb-alias-orig", tick=1, normId="civic-trust", observerId="obs2",
               offenderId="rogue", evidenceId="see-ok")
        # Archive reading citation works on site=None norm as hearsay!
        assert g.call("reportNormBreach", eventId="nb-arch", tick=1, normId="civic-trust", observerId="obs2",
                      offenderId="rogue", evidenceId="arch-read")["applied"]
        rel_h = next(r for r in g.call("socialStatus", actorId="obs2")["relationships"] if r["other"] == "rogue")
        assert rel_h["trust"] == 38 and rel_h["affinity"] == -7

        # Firsthand breach #1 (obs-cited) on obs1 at tick=1 + duplicate check before advancing social tick to 2!
        assert g.call("reportNormBreach", eventId="nb-w1", tick=1, normId="honest-trade", observerId="obs1",
                      offenderId="rogue", evidenceId="obs-cited", site="hub")["applied"]
        denied(g, "reportNormBreach", eventId="nb-w1-dup", tick=1, normId="honest-trade", observerId="obs1",
               offenderId="rogue", evidenceId="obs-cited", site="hub")

        # Withdraw see-wd-unrel at tick=2 without telling obs2 -> un-relayed tell-wd-unrel MUST be rejected!
        g.call("recordSocial", eventId="wd-unrel", actorId="obs1", tick=2, kind="withdraw", reference="see-wd-unrel")
        denied(g, "reportNormBreach", eventId="nb-postwd-unrel", tick=2, normId="civic-trust", observerId="obs2",
               offenderId="rogue", evidenceId="tell-wd-unrel")

        # Expired observation rejected at tick=2 (until=2 exclusive); breach #2 triggers ostracism at threshold=2!
        denied(g, "reportNormBreach", eventId="nb-exp", tick=2, normId="civic-trust", observerId="obs1",
               offenderId="rogue", evidenceId="see-exp")
        assert g.call("reportNormBreach", eventId="nb-w2", tick=2, normId="honest-trade", observerId="obs1",
                      offenderId="rogue", evidenceId="obs-cited-2", site="hub")["applied"]

        rel_w = next(r for r in g.call("socialStatus", actorId="obs1")["relationships"] if r["other"] == "rogue")
        assert rel_w["trust"] == 22 and rel_w["affinity"] == -19  # +1 affinity from tell-r-claim
        # Social.Beliefs reflects penalized effective trust (72 * 22 / 100 = 15)!
        bel_post = next(b for b in g.call("socialStatus", actorId="obs1", subject="hub-grain")["beliefs"] if b["predicate"] == "quality")
        assert bel_post["confidence"] == 15, bel_post
        assert len(g.call("coalitionStatus", actorId="obs1")["ostracisms"]) == 1

        # Multi-norm ostracism: second distinct norm ostracism preserves BOTH entries instead of overwriting!
        assert g.call("defineNorm", eventId="dn-2", tick=2, normId="polite-conduct", kind="conduct",
                      trustPenalty=2, affinityPenalty=2, ostracismThreshold=1,
                      description="Penalize abusive conduct", site="hub")["applied"]
        assert g.call("reportNormBreach", eventId="nb-p1", tick=2, normId="polite-conduct", observerId="obs1",
                      offenderId="rogue", evidenceId="obs-cited", site="hub")["applied"]
        osts = [o["normId"] for o in g.call("coalitionStatus", actorId="obs1", targetActor="rogue")["ostracisms"]]
        assert sorted(osts) == ["honest-trade", "polite-conduct"], osts

        # Exposed lie can cite expose/lie on site=None norm to penalize LIAR; duplicate lie citation after expose is REJECTED!
        g.call("observe", eventId="obs-truth", tick=2, text="Saw rogue clean at east.", witnesses=["obs1"])
        g.call("recordSocial", eventId="see-clean", actorId="obs1", tick=2, kind="see", subject="rogue",
               predicate="conduct", value="honest", until=10)
        g.call("recordSocial", eventId="exp-liar", actorId="obs1", tick=2, kind="expose", other="liar", reference="lie-rogue")
        assert g.call("reportNormBreach", eventId="nb-liar", tick=2, normId="civic-trust", observerId="obs1",
                      offenderId="liar", evidenceId="exp-liar")["applied"]
        denied(g, "reportNormBreach", eventId="nb-liar-alias", tick=2, normId="civic-trust", observerId="obs1",
               offenderId="liar", evidenceId="lie-rogue")

        # Ostracism blocks obs1 trading with rogue!
        g.call("trade", eventId="lot-rogue", kind="stock", actorId="rogue", tick=2, site="hub", good="grain", units=2)
        denied(g, "marketTrade", eventId="mt-ost", tick=2, buyer="obs1", seller="rogue",
               site="hub", good="grain", lotId="lot-rogue", units=1, unitPrice=10)

        # Flood memory past retainObservations=1 -> obs-cited & obs-cited-2 must remain pinned across br2 compaction!
        for i in range(15):
            g.call("observe", eventId=f"spam-{i}", tick=2, text=f"Spam event {i}.", witnesses=["obs1"])
        g.call("recordLifecycle", eventId="lf-die", tick=2, actorId="deceased", kind="death")
        g.call("save")

    _, rest2 = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest2[32:]).hexdigest()) as g:
        st_b = g.call("coalitionStatus", actorId="obs1")
        assert len(st_b["ostracisms"]) == 2
        assert any(o["normId"] == "pre-wd-norm" and o["evidenceId"] == "tell-wd-unrel"
                   for o in g.call("coalitionStatus", actorId="obs2")["breaches"])
        # Toggle coalitions parked off -> NormImpact disappears while social history stays intact; re-enable restores it!
        g.call("configure", version=1, world="coalitions-br2", provides=BASE_PROVIDES,
               enable=["identity", "memory", "economy", "commerce", "institutions", "social", "markets"],
               checkpointEncoding="br2", compaction={"retainObservations": 1, "retainTransfers": 8, "retainUses": 8})
        denied(g, "coalitionStatus")
        rel_parked = next(r for r in g.call("socialStatus", actorId="obs1")["relationships"] if r["other"] == "rogue")
        assert rel_parked["trust"] == 50 and rel_parked["affinity"] == 1, rel_parked
        g.call("save")

    # Re-enable coalitions from parked checkpoint -> NormImpact and ostracisms restore cleanly!
    with GameConnection(cfg, slot) as g:
        rel_re = next(r for r in g.call("socialStatus", actorId="obs1")["relationships"] if r["other"] == "rogue")
        assert rel_re["trust"] == 20 and rel_re["affinity"] == -21
        assert len(g.call("coalitionStatus", actorId="obs1")["ostracisms"]) == 2

    # Plain checkpoint tamper checks across active and parked configs:
    plain_cfg, plain_slot = _cfg(root, "coalitions-tamper", ["identity", "memory", "social", "coalitions"], ["actorIds", "witnesses"])
    with GameConnection(plain_cfg, plain_slot) as g:
        for a in ("a1", "a2", "off"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("observe", eventId="m-ev", tick=0, text="Observed breach.", witnesses=["a1"], site="hub", kind="norm", subject="off")
        g.call("recordSocial", eventId="d-pers", actorId="a2", tick=0, kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("recordSocial", eventId="d-lie", actorId="a2", tick=0, kind="lie", other="a1",
               subject="off", predicate="act", value="cheat", until=10)
        g.call("formCoalition", eventId="f1", tick=0, coalitionId="c1", founderId="a1", kind="guild")
        g.call("declareAction", eventId="act1", tick=0, coalitionId="c1", actorId="a1", actionId="b1",
               kind="boycott", targetActor="off", untilTick=5)
        g.call("defineNorm", eventId="n1", tick=0, normId="n-id", kind="norm", trustPenalty=10, affinityPenalty=10,
               ostracismThreshold=1, description="Test norm", coalitionId="c1", actorId="a1", site="hub")
        g.call("reportNormBreach", eventId="b-ev", tick=0, normId="n-id", observerId="a1", offenderId="off",
               evidenceId="m-ev", site="hub")
        g.call("recordLifecycle", eventId="a2-arr", tick=0, actorId="a2", kind="arrive")
        g.call("recordLifecycle", eventId="a2-die", tick=1, actorId="a2", kind="death")
        g.call("save")

    _, p_rest = plain_slot.read_bytes().split(b"\n", 1)
    base_img = json.loads(p_rest[32:])
    parked_cfg, _ = _cfg(root, "coalitions-tamper", ["identity", "memory", "social"], ["actorIds", "witnesses"])

    def check_tamper(label: str, mutator):
        obj = json.loads(json.dumps(base_img))
        mutator(obj)
        raw, sha = _seal_plain(obj)
        p = root / f"tamper-{label}.sim"
        p.write_bytes(raw)
        _rejected_open(root, dotnet, plain_cfg, p, sha, f"active/{label}")
        _rejected_open(root, dotnet, parked_cfg, p, sha, f"parked/{label}")

    # 1) Forged non-existent evidenceId in breach
    check_tamper("fake-ev", lambda o: o["coalitions"]["events"][-1]["breach"].__setitem__("evidenceId", "nonexistent"))
    # 2) Forged unexposed lie as evidenceId in breach
    check_tamper("lie-ev", lambda o: o["coalitions"]["events"][-1]["breach"].__setitem__("evidenceId", "d-lie"))
    # 3) Forged non-member declareAction
    check_tamper("non-member", lambda o: o["coalitions"]["events"][1]["action"].__setitem__("actorId", "a2"))
    # 4) Forged post-death action (tick=2 > a2-die tick=1)
    def post_death(o):
        o["coalitions"]["events"].append({"form": {
            "eventId": "f-dead", "tick": 2, "coalitionId": "c-dead", "founderId": "a2", "kind": "clique"
        }, "socialCount": len(o["social"]["events"]), "lifecycleCount": len(o["lifecycle"]["events"])})
    check_tamper("post-death", post_death)
    # 5) Forged expired-at-start untilTick <= tick
    check_tamper("bad-until", lambda o: o["coalitions"]["events"][1]["action"].__setitem__("untilTick", 0))
    # 6) Duplicate cited evidence across two breaches
    def dup_breach(o):
        b = dict(o["coalitions"]["events"][-1]["breach"])
        b["eventId"] = "b-ev-dup"
        o["coalitions"]["events"].append({"breach": b})
    check_tamper("dup-evidence", dup_breach)
    # 7) Forged breach appended after coalition dissolved
    def post_dissolve_breach(o):
        sc = len(o["social"]["events"])
        lc = len(o["lifecycle"]["events"])
        o["coalitions"]["events"].append({"pledge": {
            "eventId": "dis-c1", "tick": 1, "coalitionId": "c1", "actorId": "a1", "kind": "dissolve"
        }, "socialCount": sc, "lifecycleCount": lc})
        o["coalitions"]["events"].append({"breach": {
            "eventId": "b-after-dis", "tick": 1, "normId": "n-id", "observerId": "a1", "offenderId": "off",
            "evidenceId": "m-ev", "site": "hub"
        }, "socialCount": sc, "lifecycleCount": lc})
    check_tamper("post-dissolve-breach", post_dissolve_breach)
    # 8) Forged post-death TargetActor on boycott
    def dead_target(o):
        sc = len(o["social"]["events"])
        lc = len(o["lifecycle"]["events"])
        o["coalitions"]["events"].append({"action": {
            "eventId": "act-dead-tgt", "tick": 2, "coalitionId": "c1", "actorId": "a1",
            "actionId": "b-dead", "kind": "boycott", "targetActor": "a2"
        }, "socialCount": sc, "lifecycleCount": lc})
    check_tamper("dead-target", dead_target)

    # Migration-window & forged lifecycleCount tamper check:
    mig_cfg, mig_slot = _cfg(root, "coalitions-mig-tamper", ["identity", "social", "coalitions"], ["actorIds"])
    with GameConnection(mig_cfg, mig_slot) as g:
        for a in ("m1", "m2"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
        g.call("recordLifecycle", eventId="ml-a1", tick=0, actorId="m1", kind="arrive")
        g.call("recordLifecycle", eventId="ml-m1", tick=1, actorId="m1", kind="migrate")
        g.call("recordLifecycle", eventId="ml-r1", tick=2, actorId="m1", kind="arrive")
        assert g.call("formCoalition", eventId="mf-ok", tick=2, coalitionId="mc", founderId="m1", kind="clique")["applied"]
        g.call("save")
    _, m_rest = mig_slot.read_bytes().split(b"\n", 1)
    m_base = json.loads(m_rest[32:])
    # Tamper 9a: form while migrated (tick=1 with lifecycleCount=2 after migrate, before arrive) -> REJECTED!
    m_obj1 = json.loads(json.dumps(m_base))
    m_obj1["coalitions"]["events"].insert(0, {"form": {
        "eventId": "mf-bad", "tick": 1, "coalitionId": "mc-bad", "founderId": "m1", "kind": "clique"
    }, "socialCount": 0, "lifecycleCount": 2})
    raw1, sha1 = _seal_plain(m_obj1)
    p1 = root / "tamper-mig-window.sim"
    p1.write_bytes(raw1)
    _rejected_open(root, dotnet, mig_cfg, p1, sha1, "mig-window")
    # Tamper 9b: backdated lifecycleCount (1 < 3) on tick=2 entry -> REJECTED!
    m_obj2 = json.loads(json.dumps(m_base))
    m_obj2["coalitions"]["events"][0]["lifecycleCount"] = 1
    raw2, sha2 = _seal_plain(m_obj2)
    p2 = root / "tamper-mig-lc.sim"
    p2.write_bytes(raw2)
    _rejected_open(root, dotnet, mig_cfg, p2, sha2, "mig-lc-backdate")

    # Determinism guard under norm penalties: situational norm-only distrust cannot mint a non-replayable lie,
    # and habitual liar belief contradiction follows base Social belief while SocialView reflects EffectiveEdge!
    rep_cfg, rep_slot = _cfg(root, "coalitions-lie-replay", ["identity", "memory", "social", "coalitions"], ["actorIds", "witnesses"])
    with GameConnection(rep_cfg, rep_slot) as g:
        for a in ("sit", "liar2", "vic", "s1", "s2"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])
        g.call("defineNorm", eventId="rl-n", tick=0, normId="n-lie", kind="conduct",
               trustPenalty=15, affinityPenalty=10, ostracismThreshold=5, description="No lying or rudeness")
        g.call("recordSocial", eventId="rl-ps", actorId="sit", tick=0, kind="personality",
               personality=dict(honesty=50, selfInterest=80, loyalty=20, caution=20))
        g.call("recordSocial", eventId="rl-pl", actorId="liar2", tick=0, kind="personality",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))
        g.call("observe", eventId="rl-o-vic", tick=0, text="Saw vic cheat.", witnesses=["sit"], kind="conduct", subject="vic")
        g.call("observe", eventId="rl-o-s1a", tick=0, text="Saw s1 cheat 1.", witnesses=["liar2"], kind="conduct", subject="s1")
        g.call("observe", eventId="rl-o-s1b", tick=0, text="Saw s1 cheat 2.", witnesses=["liar2"], kind="conduct", subject="s1")
        g.call("recordSocial", eventId="rl-s1-see", actorId="s1", tick=0, kind="see", subject="k", predicate="p", value="A", until=10, confidence=80)
        g.call("recordSocial", eventId="rl-s1-tell", actorId="s1", tick=0, kind="tell", other="liar2", reference="rl-s1-see")
        g.call("recordSocial", eventId="rl-s2-see", actorId="s2", tick=0, kind="see", subject="k", predicate="p", value="B", until=10, confidence=60)
        g.call("recordSocial", eventId="rl-s2-tell", actorId="s2", tick=0, kind="tell", other="liar2", reference="rl-s2-see")

        # Situational sit penalizes vic (EffectiveEdge 35 / -10, raw Edge 50 / 0) -> lie MUST remain refused!
        assert g.call("reportNormBreach", eventId="rl-b-vic", tick=1, normId="n-lie", observerId="sit",
                      offenderId="vic", evidenceId="rl-o-vic")["applied"]
        denied(g, "recordSocial", eventId="rl-sit-lie", actorId="sit", tick=1, kind="lie", other="vic",
               subject="k", predicate="p", value="Z", until=10)

        # Two breaches against s1 drop liar2's EffectiveEdge trust to 20 -> live view belief flips from "A" (14) to "B" (27)!
        assert g.call("reportNormBreach", eventId="rl-b-s1a", tick=1, normId="n-lie", observerId="liar2",
                      offenderId="s1", evidenceId="rl-o-s1a")["applied"]
        assert g.call("reportNormBreach", eventId="rl-b-s1b", tick=1, normId="n-lie", observerId="liar2",
                      offenderId="s1", evidenceId="rl-o-s1b")["applied"]
        live_b = next(b for b in g.call("socialStatus", actorId="liar2", subject="k")["beliefs"] if b["predicate"] == "p")
        assert live_b["value"] == "B" and live_b["confidence"] == 27, live_b
        # ApplyLie validates against base Social belief ("A"), allowing lie value="B" that STILL replays cleanly with NormImpact=null!
        assert g.call("recordSocial", eventId="rl-liar-b", actorId="liar2", tick=1, kind="lie", other="vic",
                      subject="k", predicate="p", value="B", until=10)["applied"]
        g.call("save")

    _, rep_rest = rep_slot.read_bytes().split(b"\n", 1)
    with GameConnection(rep_cfg, rep_slot, expected_sha256=hashlib.sha256(rep_rest[32:]).hexdigest()) as g:
        # Park coalitions -> save -> OpenVerified -> re-enable coalitions!
        parked_rep_cfg, _ = _cfg(root, "coalitions-lie-replay", ["identity", "memory", "social"], ["actorIds", "witnesses"])
        g.call("configure", version=1, world="coalitions-lie-replay",
               enable=["identity", "memory", "social"], provides=["actorIds", "witnesses"])
        raw_b = next(b for b in g.call("socialStatus", actorId="liar2", subject="k")["beliefs"] if b["predicate"] == "p")
        assert raw_b["value"] == "A" and raw_b["confidence"] == 36, raw_b
        g.call("save")
    _, rep_rest2 = rep_slot.read_bytes().split(b"\n", 1)
    with GameConnection(parked_rep_cfg, rep_slot, expected_sha256=hashlib.sha256(rep_rest2[32:]).hexdigest()) as g:
        g.call("configure", version=1, world="coalitions-lie-replay",
               enable=["identity", "memory", "social", "coalitions"], provides=["actorIds", "witnesses"])
        restored_b = next(b for b in g.call("socialStatus", actorId="liar2", subject="k")["beliefs"] if b["predicate"] == "p")
        assert restored_b["value"] == "B" and restored_b["confidence"] == 27, restored_b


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
        test_coalition_lifecycle_and_boycotts(root, args.dotnet, GameConnection)
        test_strikes_workday_workshops_and_cooperation(root, GameConnection)
        test_norms_ostracism_br2_and_tamper(root, args.dotnet, GameConnection)
    print("PASS coalitions: lifecycle, boycotts, strikes, voting blocs, non-omniscient norms, ostracism, br2, and tamper checks")


if __name__ == "__main__":
    main()
