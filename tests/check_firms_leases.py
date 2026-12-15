"""Multi-site firms, enforceable leases (default/solvency & conservation), and multi-heir estates across checkpoints."""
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


def _verify_encoding(root: Path, GameConnection, encoding: str | None) -> None:
    label = encoding or "plain"
    cfg = root / f"fl-{label}.json"
    manifest = {
        "version": 1,
        "world": f"fl-{label}",
        "enable": ["identity", "economy", "social", "commerce", "institutions"],
        "provides": ["actorIds", "accountIds", "openingBalances"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot = root / f"fl-{label}.sim"
    with GameConnection(cfg, slot) as g:
        for who, bal in [("landlord", 100), ("tenant", 45), ("sink", 100), ("founder", 100),
                         ("heir1", 10), ("heir2", 10), ("dep", 0)]:
            g.call("bindActor", actorId=who, hostKey=who, kind="resident")
            g.call("openAccount", account=who, currency="coin", amount=bal)
        g.call("openAccount", account="civic-chest", currency="coin", amount=0)

        # Social group for multi-heir estate + care
        g.call("recordSocial", eventId="g-found", kind="found", actorId="landlord", tick=0, subject="guild")
        for i, m in enumerate(("tenant", "founder", "heir1", "heir2", "dep"), 1):
            g.call("recordSocial", eventId=f"g-j-{i}", kind="join", actorId=m, tick=0, subject="guild")
            if m != "landlord":
                g.call("recordSocial", eventId=f"g-v-{i}", kind="support", actorId=m, tick=0, subject="guild", other="landlord")
        g.call("govern", eventId="ch-1", kind="charter", actorId="landlord", group="guild", tick=0, site="plaza", account="civic-chest")
        g.call("govern", eventId="dep-h1", kind="dependent", actorId="landlord", group="guild", tick=0, other="heir1")
        g.call("govern", eventId="dep-h2", kind="dependent", actorId="landlord", group="guild", tick=0, other="heir2")
        g.call("govern", eventId="dep-kid", kind="dependent", actorId="landlord", group="guild", tick=0, other="dep")

        # 1. Multi-site firm + branches + leases + rent/repairs
        assert g.call("trade", eventId="op-firm", kind="openFirm", actorId="tenant", tick=0, firmId="bakery-co", site="plaza")["applied"]
        assert not g.call("trade", eventId="op-firm", kind="openFirm", actorId="tenant", tick=0, firmId="bakery-co", site="plaza")["applied"]
        denied(g, "trade", eventId="op-firm-dup-br", kind="addBranch", actorId="tenant", tick=0, firmId="bakery-co", site="plaza")
        assert g.call("trade", eventId="br-harbor", kind="addBranch", actorId="tenant", tick=0, firmId="bakery-co", site="harbor")["applied"]
        denied(g, "trade", eventId="br-unauth", kind="addBranch", actorId="landlord", tick=0, firmId="bakery-co", site="dock")

        assert g.call("trade", eventId="lease-1", kind="grantLease", actorId="landlord", other="tenant", tick=0,
                      site="plaza", due=30, lease={"rent": 20, "period": 5, "repairCost": 3, "maxMissed": 2, "firmId": "bakery-co"})["applied"]
        # Failed grantLease against protected treasury must not add phantom LeaseId onto firm.
        denied(g, "trade", eventId="bad-prot-lease", kind="grantLease", actorId="civic-chest", other="tenant", tick=0,
               site="harbor", due=10, lease={"rent": 5, "period": 5, "firmId": "bakery-co"})
        assert "bad-prot-lease" not in next(f for f in g.call("tradeStatus")["firms"] if f["firmId"] == "bakery-co")["leaseIds"]
        # Overlapping active lease on plaza must fail.
        denied(g, "trade", eventId="lease-dup", kind="grantLease", actorId="sink", other="tenant", tick=0,
               site="plaza", due=20, lease={"rent": 10, "period": 5, "maxMissed": 2})

        # Tenant stocks lots at plaza and lists one open offer
        g.call("trade", eventId="lot-p", kind="stock", actorId="tenant", tick=0, site="plaza", good="flour", units=8)
        g.call("trade", eventId="off-p", kind="offer", actorId="tenant", tick=0, reference="lot-p", price=5, units=4)

        # Pay first rent (20) & repair (3) -> tenant balance 22.
        assert g.call("trade", eventId="rent-1", kind="payRent", actorId="tenant", tick=3, reference="lease-1")["applied"]
        assert g.call("trade", eventId="rep-1", kind="payRepair", actorId="tenant", other="sink", tick=3, reference="lease-1", price=3)["applied"]

        # Solvent tenant (>= 20) cannot be defaulted even after nextDue (10).
        denied(g, "trade", eventId="def-sol", kind="defaultLease", actorId="landlord", tick=11, reference="lease-1")

        # Drain tenant cash down to 5 -> tenant is insolvent for rent (20).
        g.call("trade", eventId="drain", kind="wage", actorId="tenant", other="sink", tick=11, price=17)
        assert g.call("trade", eventId="def-1", kind="defaultLease", actorId="landlord", tick=11, reference="lease-1")["applied"]
        # Cannot default twice in the same overdue period (nextDue advanced 10 -> 15).
        denied(g, "trade", eventId="def-twice", kind="defaultLease", actorId="landlord", tick=12, reference="lease-1")
        assert g.call("trade", eventId="def-2", kind="defaultLease", actorId="landlord", tick=16, reference="lease-1")["applied"]

        # Verify default state: lease inactive/defaulted, firm defaulted, offer cleared, lots & cash 100% conserved!
        tv = g.call("tradeStatus")
        firm = next(f for f in tv["firms"] if f["firmId"] == "bakery-co")
        lease = next(l for l in tv["leases"] if l["leaseId"] == "lease-1")
        assert firm["defaulted"] and firm["rentPaid"] == 20 and firm["repairsPaid"] == 3 and set(firm["sites"]) == {"plaza", "harbor"}
        assert lease["defaulted"] and not lease["active"] and lease["missed"] == 2
        assert [o for o in tv["offers"] if o["id"] == "off-p"] == []
        assert sum(l["units"] for l in tv["lots"] if l["id"] == "lot-p") == 8
        assert sum(g.call("balance", accountId=w)["amount"] for w in ("landlord", "tenant", "sink")) == 100 + 45 + 100

        # 2. Multi-heir estate with guardian care + Commerce lot division (7 units -> 4 + 3 == 7!)
        g.call("trade", eventId="f-lot", kind="stock", actorId="founder", tick=16, site="harbor", good="ore", units=7)
        allocs = [
            {"heirId": "heir1", "shareBps": 6000, "careForDependent": "dep"},
            {"heirId": "heir2", "shareBps": 4000},
        ]
        # Sum != 10000 rejected; valid multi-heir nominate succeeds idempotently.
        denied(g, "govern", eventId="nom-bad", kind="nominate", actorId="founder", group="guild", tick=16,
               allocations=[{"heirId": "heir1", "shareBps": 5000}, {"heirId": "heir2", "shareBps": 4000}])
        assert g.call("govern", eventId="nom-m", kind="nominate", actorId="founder", group="guild", tick=16, allocations=allocs)["applied"]
        assert not g.call("govern", eventId="nom-m", kind="nominate", actorId="founder", group="guild", tick=16, allocations=allocs)["applied"]

        g.call("govern", eventId="mat-1", kind="mature", actorId="landlord", group="guild", tick=16, other="heir1")
        g.call("govern", eventId="mat-2", kind="mature", actorId="landlord", group="guild", tick=16, other="heir2")
        assert g.call("govern", eventId="acc-1", kind="acceptEstate", actorId="heir1", other="founder", group="guild", tick=16, reference="nom-m")["applied"]
        # Partial acceptance cannot settle estate yet!
        denied(g, "govern", eventId="est-early", kind="settleEstate", actorId="founder", group="guild", tick=16, reference="nom-m", amount=100)
        assert g.call("govern", eventId="acc-2", kind="acceptEstate", actorId="heir2", other="founder", group="guild", tick=16, reference="nom-m")["applied"]
        assert g.call("govern", eventId="est-ok", kind="settleEstate", actorId="founder", group="guild", tick=16, reference="nom-m", amount=100)["applied"]
        assert not g.call("govern", eventId="est-ok", kind="settleEstate", actorId="founder", group="guild", tick=16, reference="nom-m", amount=100)["applied"]

        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        # Founder balance closed at 0; heirs received 60 + 40 (+10 each opening); lots divided 4 + 3 == 7; dep guarded by heir1.
        assert g.call("balance", accountId="founder")["amount"] == 0
        assert g.call("balance", accountId="heir1")["amount"] == 70
        assert g.call("balance", accountId="heir2")["amount"] == 50
        lots = {l["id"]: l for l in g.call("tradeStatus")["lots"]}
        assert lots["f-lot/h0"]["owner"] == "heir1" and lots["f-lot/h0"]["units"] == 5
        assert lots["f-lot/h1"]["owner"] == "heir2" and lots["f-lot/h1"]["units"] == 2
        assert g.call("institutionStatus", group="guild", actorId="heir1")["guardians"] == {"dep": "heir1"}
        assert g.call("tradeStatus")["firms"][0]["defaulted"]
        assert g.call("tradeStatus")["leases"][0]["defaulted"]
        # Matured paid lease at TermEnd cannot be defaulted afterward even when tenant has 0 balance!
        assert g.call("trade", eventId="lease-paid", kind="grantLease", actorId="landlord", other="tenant", tick=16,
                      site="east-stall", due=21, lease={"rent": 5, "period": 5, "maxMissed": 1})["applied"]
        assert g.call("trade", eventId="paid-ok", kind="payRent", actorId="tenant", tick=21, reference="lease-paid")["applied"]
        assert g.call("balance", accountId="tenant")["amount"] == 0
        denied(g, "trade", eventId="def-after-end", kind="defaultLease", actorId="landlord", tick=22, reference="lease-paid")
        assert g.call("trade", eventId="end-paid", kind="endLease", actorId="tenant", tick=22, reference="lease-paid")["applied"]
    print(f"PASS firms, leases, default conservation & multi-heir estates across {label}")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_firms_leases.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _verify_encoding(root, GameConnection, enc)
