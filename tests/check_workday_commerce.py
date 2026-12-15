"""Workday <-> Commerce unification: stock bridge conservation, dynamic pricing, schedule collision guard, and br2/Host1/br1 parity."""
from __future__ import annotations

import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def _run_unified(root: Path, GameConnection, encoding: str | None) -> None:
    label = encoding or "plain"
    cfg = root / f"wc-{label}.json"
    workday_only = {
        "version": 1,
        "world": f"wc-{label}",
        "enable": ["identity", "economy", "workday"],
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    }
    if encoding:
        workday_only["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(workday_only), encoding="utf-8")
    both_manifest = workday_only | {"enable": ["identity", "economy", "workday", "commerce"]}

    slot = root / f"wc-{label}.sim"
    with GameConnection(cfg, slot) as g:
        for who in ("jules", "sup", "b1", "b2", "car"):
            caps = ["paidWork"] if who == "jules" else []
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=caps)
            g.call("openAccount", account=who, currency="coin", amount=100)
        g.call("openAccount", account="bakery", currency="coin", amount=200)
        g.call("setupWorkday",
               residents=[{"actor": "jules", "home": "mill", "account": "jules"}],
               routes=[{"id": "bake", "source": "mill", "destination": "shop", "good": "bread", "employer": "bakery",
                        "targetStock": 10, "batch": 4, "productionTicks": 1, "travelTicks": 1, "wage": 5, "initialStock": 2}])
        # Legacy workday advances from tick 0 -> 3 (produces 4 -> total 6 at shop, jules paid 5 -> 105, bakery 195).
        assert g.call("advanceWorkday", targetTick=3)["reached"]
        assert g.call("workdayStatus")["stock"] == [{"good": "bread", "onHand": 6, "place": "shop"}]

        # Enable commerce mid-campaign!
        plan = g.call("configure", **both_manifest)
        assert plan["ready"]

        # Workday-scheduled worker jules cannot take overlapping commerce work (produce or hired carrier on buy)!
        g.call("trade", eventId="ext-lot", kind="stock", actorId="sup", tick=0, site="shop", good="bread", units=4)
        denied(g, "trade", eventId="bad-prod", kind="produce", actorId="jules", tick=0, reference="ext-lot", good="bread", units=1)
        g.call("trade", eventId="bak-free", kind="stock", actorId="bakery", tick=0, site="shop", good="bread", units=1)
        denied(g, "transferWorkdayStock", eventId="bak-free", direction="toCommerce", actorId="bakery", tick=0, place="shop", good="bread", units=1)
        g.call("trade", eventId="free-sup", kind="offer", actorId="sup", tick=0, reference="ext-lot", price=7, units=2)
        denied(g, "trade", eventId="buy-jules", kind="buy", actorId="b1", tick=0, reference="free-sup", other="jules", site="shop", good="bread", units=1, price=10, wage=1, due=5)
        g.call("trade", eventId="cl-sup", kind="close", actorId="sup", tick=0, reference="free-sup")
        assert g.call("workdayStatus")["stock"] == [{"good": "bread", "onHand": 6, "place": "shop"}]

        # Bridge 4 units of bread from workday shelf to commerce market, verify conservation + validation bounds.
        assert g.call("transferWorkdayStock", eventId="br-to-com", direction="toCommerce", actorId="bakery", tick=0, place="shop", good="bread", units=4)["applied"]
        assert not g.call("transferWorkdayStock", eventId="br-to-com", direction="toCommerce", actorId="bakery", tick=0, place="shop", good="bread", units=4)["applied"]
        denied(g, "transferWorkdayStock", eventId="br-to-com", direction="toCommerce", actorId="bakery", tick=0, place="shop", good="bread", units=3)
        denied(g, "transferWorkdayStock", eventId="bad-owner", direction="toCommerce", actorId="b1", tick=0, place="shop", good="bread", units=1)
        denied(g, "transferWorkdayStock", eventId="overdraft", direction="toCommerce", actorId="bakery", tick=0, place="shop", good="bread", units=9)
        denied(g, "trade", eventId="direct-export", kind="exportWorkday", actorId="bakery", tick=0, reference="br-to-com", site="shop", good="bread", units=1)

        assert g.call("workdayStatus")["stock"] == [{"good": "bread", "onHand": 2, "place": "shop"}]

        # Competing market pricing: bakery and sup compete with supplyPolicy for b1+b2 shortages; b1 buys from cheaper supplier!
        g.call("trade", eventId="sh-b1", kind="shortage", actorId="b1", tick=0, site="shop", good="bread")
        g.call("trade", eventId="sh-b2", kind="shortage", actorId="b2", tick=0, site="shop", good="bread")
        g.call("trade", eventId="pol-sup", kind="supplyPolicy", actorId="sup", tick=0, reference="ext-lot", units=4, unitCost=6, price=12)
        g.call("trade", eventId="pol-bak", kind="supplyPolicy", actorId="bakery", tick=0, reference="br-to-com", units=4, unitCost=8, price=15)
        offers = {o["id"]: o for o in g.call("tradeStatus")["offers"]}
        assert offers["pol-sup"]["price"] == 7 and offers["pol-bak"]["price"] == 9, offers

        g.call("trade", eventId="buy-1", kind="buy", actorId="b1", tick=0, other="car", site="shop", good="bread", units=2, price=10, wage=1, due=5)
        g.call("trade", eventId="pk-1", kind="pickup", actorId="car", tick=0, reference="buy-1", site="shop")
        g.call("trade", eventId="dl-1", kind="deliver", actorId="car", tick=1, reference="buy-1", site="shop", units=2)
        # Withdraw bakery's unsold 4-unit lot back to workday shelf.
        g.call("trade", eventId="ret-pol", kind="retirePolicy", actorId="bakery", tick=1, reference="pol-bak")
        assert g.call("transferWorkdayStock", eventId="br-to-work", direction="toWorkday", actorId="bakery", tick=1, place="shop", good="bread", units=4, lotId="br-to-com")["applied"]
        assert not g.call("transferWorkdayStock", eventId="br-to-work", direction="toWorkday", actorId="bakery", tick=1, place="shop", good="bread", units=4, lotId="br-to-com")["applied"]

        cfg.write_text(json.dumps(both_manifest), encoding="utf-8")
        ticket = g.call("beginSave")["ticket"]
        while (st := g.call("saveStatus", ticket=ticket))["state"] == "writing":
            pass
        assert st["state"] == "durable", st
        sha = st["payloadSha256"]

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        # Conservation check: initial(2+4 baked)+ext(4)=10 -> workday(6) + sup_left(2) + b1_delivered(2) = 10!
        wd_stock = g.call("workdayStatus")["stock"][0]["onHand"]
        lots = {l["id"]: l for l in g.call("tradeStatus")["lots"]}
        assert wd_stock == 6 and lots["ext-lot"]["units"] == 2 and lots["dl-1"]["units"] == 2 and lots["bak-free"]["units"] == 1 and "br-to-com" not in lots, (wd_stock, lots)
        # Disallow direct commerce schedule for jules even after reopen!
        denied(g, "trade", eventId="bad-post-reopen", kind="produce", actorId="jules", tick=2, reference="ext-lot", good="bread", units=1)
        assert not g.call("transferWorkdayStock", eventId="br-to-work", direction="toWorkday", actorId="bakery", tick=1, place="shop", good="bread", units=4, lotId="br-to-com")["applied"]
        assert g.call("balance", accountId="b1")["amount"] == 100 - 16
        assert g.call("balance", accountId="sup")["amount"] == 100 + 14
        assert g.call("balance", accountId="car")["amount"] == 100 + 2
    print(f"PASS workday-commerce bridge & conservation across {label}")


def _test_commerce_before_workday(root: Path, GameConnection) -> None:
    cfg = root / "cbw.json"
    cfg.write_text(json.dumps({
        "version": 1, "world": "cbw", "checkpointEncoding": "br2",
        "enable": ["identity", "economy", "commerce", "workday"],
        "provides": ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    }), encoding="utf-8")
    with GameConnection(cfg, root / "cbw.sim") as g:
        for who in ("eve", "boss"):
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["paidWork"])
            g.call("openAccount", account=who, currency="coin", amount=100)
        g.call("trade", eventId="m-lot", kind="stock", actorId="eve", tick=0, site="mill", good="flour", units=2)
        g.call("trade", eventId="m-prod", kind="produce", actorId="eve", tick=0, reference="m-lot", good="bread", units=1)
        denied(g, "setupWorkday",
               residents=[{"actor": "eve", "home": "mill", "account": "eve"}],
               routes=[{"id": "r1", "source": "mill", "destination": "shop", "good": "bread", "employer": "boss",
                        "targetStock": 4, "batch": 1, "productionTicks": 1, "travelTicks": 1, "wage": 1, "initialStock": 0}])
    print("PASS commerce worker history rejected by setupWorkday")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_workday_commerce.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _run_unified(root, GameConnection, enc)
        _test_commerce_before_workday(root, GameConnection)
