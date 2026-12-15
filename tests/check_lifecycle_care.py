"""Portable lifecycle stages, cross-address guardianship, care handoff, migration return & demographic accounting."""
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
    cfg = root / f"life-{label}.json"
    manifest = {
        "version": 1,
        "world": f"life-{label}",
        "enable": ["identity", "memory", "economy", "workday", "commerce", "social", "institutions", "behavior"],
        "provides": ["actorIds", "witnesses", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot = root / f"life-{label}.sim"
    with GameConnection(cfg, slot) as g:
        for actor in ("elder", "guard1", "guard2", "nomad", "infant", "newcomer"):
            caps = ["witness", "paidWork"] if actor != "infant" else []
            g.call("bindActor", actorId=actor, hostKey=actor, kind="villager", capabilities=caps)
            g.call("openAccount", account=actor, currency="coin", amount=100)
        g.call("openAccount", account="employer", currency="coin", amount=200)

        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="bed", capacity=10)
        g.call("defineAction", actionId="sleep", version=1, resourceId="bed", units=1, duration=1,
               effects=[{"needId": "rest", "delta": 20}])
        g.call("supplyTarget", targetId="bed-1", resourceId="bed", units=4, revision=1)

        # Initial seed cohort at tick 0 (elder, guard1, guard2, nomad) -> opening = 4
        for actor, site in [("elder", "farm"), ("guard1", "farm"), ("guard2", "port"), ("nomad", "farm")]:
            assert g.call("recordLifecycle", eventId=f"seed-{actor}", tick=0, actorId=actor, kind="seed",
                          stage="adult", homeSite=site, needsCare=False, canWork=True)["applied"]

        # Birth & cross-address guardianship (infant at farm guarded by guard2 at port!)
        assert g.call("recordLifecycle", eventId="b-inf", tick=1, actorId="infant", kind="birth",
                      stage="child", homeSite="farm", needsCare=True, canWork=False)["applied"]
        assert g.call("recordLifecycle", eventId="cg-1", tick=1, actorId="infant", kind="assignGuardian",
                      guardianId="guard1")["applied"]
        # guard1 cannot migrate while sole guardian of infant!
        denied(g, "recordLifecycle", eventId="mig-abandon", tick=2, actorId="guard1", kind="migrate", reason="leave")
        assert g.call("recordLifecycle", eventId="cg-2", tick=2, actorId="infant", kind="handoffCare",
                      guardianId="guard2")["applied"]

        care = g.call("lifecycleStatus")["care"]
        assert care == [{"dependentId": "infant", "guardianId": "guard2", "dependentSite": "farm",
                         "guardianSite": "port", "sinceTick": 2}], care

        # Now guard1 can migrate cleanly; newcomer arrives; nomad migrates then returns!
        assert g.call("recordLifecycle", eventId="mig-g1", tick=3, actorId="guard1", kind="migrate", reason="travel")["applied"]
        assert g.call("recordLifecycle", eventId="arr-new", tick=4, actorId="newcomer", kind="arrive",
                      stage="adult", homeSite="farm", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="mig-nom", tick=5, actorId="nomad", kind="migrate", reason="voyage")["applied"]
        # Migrated actor rejected for trade / behavior / social!
        g.call("trade", eventId="lot-n", kind="stock", actorId="guard2", tick=0, site="port", good="wood", units=2)
        denied(g, "trade", eventId="bad-mig-tr", kind="produce", actorId="nomad", tick=0, reference="lot-n", good="plank", units=1)
        denied(g, "addNeed", actorId="nomad", needId="rest", level=50)
        assert g.call("recordLifecycle", eventId="ret-nom", tick=6, actorId="nomad", kind="arrive", homeSite="port")["applied"]

        # Elder passes away -> deceased! Must NEVER accept shifts, trade, govern, or observations.
        g.call("openAccount", account="town-fund", currency="coin", amount=0)
        g.call("recordSocial", eventId="lg-f", kind="found", actorId="guard2", tick=0, subject="town")
        g.call("recordSocial", eventId="lg-j1", kind="join", actorId="elder", tick=0, subject="town")
        g.call("recordSocial", eventId="lg-j2", kind="join", actorId="newcomer", tick=0, subject="town")
        g.call("recordSocial", eventId="lg-v1", kind="support", actorId="elder", tick=0, subject="town", other="guard2")
        g.call("recordSocial", eventId="lg-v2", kind="support", actorId="newcomer", tick=0, subject="town", other="guard2")
        assert g.call("govern", eventId="lg-ch", kind="charter", actorId="guard2", group="town", tick=0, site="farm", account="town-fund")["applied"]
        assert g.call("govern", eventId="live-gov", kind="contribute", actorId="guard2", group="town", tick=0, amount=1)["applied"]
        assert g.call("recordLifecycle", eventId="d-eld", tick=7, actorId="elder", kind="death", reason="oldAge")["applied"]
        assert not g.call("recordLifecycle", eventId="d-eld", kind="death", tick=7, actorId="elder", reason="oldAge")["applied"]
        denied(g, "govern", eventId="dead-gov", kind="contribute", actorId="elder", group="town", tick=0, amount=1)
        denied(g, "recordLifecycle", eventId="bad-flags", tick=7, actorId="infant", kind="stage", stage="child", needsCare=True, canWork=True)
        denied(g, "trade", eventId="inf-bid", kind="freightBid", actorId="infant", tick=0, site="farm", destination="port", good="wood", wage=1, units=1, due=5, transit=1)
        denied(g, "setupWorkday",
               residents=[{"actor": "elder", "home": "farm", "account": "elder"}],
               routes=[{"id": "r1", "source": "farm", "destination": "port", "good": "grain", "employer": "employer",
                        "targetStock": 5, "batch": 1, "productionTicks": 1, "travelTicks": 1, "wage": 1, "initialStock": 0}])
        denied(g, "setupWorkday",
               residents=[{"actor": "infant", "home": "farm", "account": "infant"}],
               routes=[{"id": "r2", "source": "farm", "destination": "port", "good": "grain", "employer": "employer",
                        "targetStock": 5, "batch": 1, "productionTicks": 1, "travelTicks": 1, "wage": 1, "initialStock": 0}])
        denied(g, "addNeed", actorId="elder", needId="rest", level=50)
        denied(g, "observe", eventId="dead-obs", tick=7, text="Ghost", witnesses=["elder"])
        denied(g, "trade", eventId="dead-tr", kind="produce", actorId="elder", tick=0, reference="lot-n", good="plank", units=1)

        # Demographic accounting whole window (0..7): opening=4, births=1, arrivals=2, deaths=1, departures=2 -> closing=4!
        lv = g.call("lifecycleStatus", periodStart=0, periodEnd=7)
        assert lv["demographics"] == {
            "periodStart": 0, "periodEnd": 7, "opening": 4, "births": 1,
            "arrivals": 2, "deaths": 1, "departures": 2, "closing": 4, "reconciled": True
        }, lv
        # Sub-window (4..7): before tick 4 -> seed(4)+birth(1)-mig_g1(1) = opening 4; arrivals=2, deaths=1, departures=1 -> closing=4!
        assert g.call("lifecycleStatus", periodStart=4, periodEnd=7)["demographics"]["closing"] == 4

        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        # Deceased actor block (workday + govern) survives reopen!
        denied(g, "govern", eventId="dead-gov-2", kind="contribute", actorId="elder", group="town", tick=0, amount=1)
        assert g.call("govern", eventId="live-gov-2", kind="contribute", actorId="guard2", group="town", tick=0, amount=1)["applied"]
        denied(g, "setupWorkday",
               residents=[{"actor": "elder", "home": "farm", "account": "elder"}],
               routes=[{"id": "r1", "source": "farm", "destination": "port", "good": "grain", "employer": "employer",
                        "targetStock": 5, "batch": 1, "productionTicks": 1, "travelTicks": 1, "wage": 1, "initialStock": 0}])
        # Child grows up -> becomes eligible for work and Guardian clears!
        assert g.call("recordLifecycle", eventId="inf-adult", tick=8, actorId="infant", kind="stage",
                      stage="adult", needsCare=False, canWork=True)["applied"]
        assert g.call("bindActor", actorId="infant", hostKey="infant", kind="villager", capabilities=["paidWork"], expectedRevision=1)["applied"]
        assert g.call("lifecycleStatus", actorId="infant")["care"] == []
        assert g.call("setupWorkday",
                      residents=[{"actor": "infant", "home": "farm", "account": "infant"}],
                      routes=[{"id": "r-new", "source": "farm", "destination": "port", "good": "grain", "employer": "employer",
                               "targetStock": 5, "batch": 1, "productionTicks": 1, "travelTicks": 1, "wage": 1, "initialStock": 0}])["applied"]
    print(f"PASS portable lifecycle, care handoff, return & demographic conservation across {label}")


def _test_nonzero_seed_tick(root: Path, GameConnection) -> None:
    cfg = root / "life-nzseed.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "life-nzseed",
        "checkpointEncoding": "br2",
        "enable": ["identity"],
        "provides": ["actorIds"],
    }), encoding="utf-8")
    slot = root / "life-nzseed.sim"
    with GameConnection(cfg, slot) as g:
        for actor in ("a1", "b1"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="villager", capabilities=[])
        assert g.call("recordLifecycle", eventId="s-5", tick=5, actorId="a1", kind="seed",
                      stage="adult", homeSite="farm", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="b-6", tick=6, actorId="b1", kind="birth",
                      stage="child", homeSite="farm", needsCare=True, canWork=False)["applied"]
        dem = g.call("lifecycleStatus", periodStart=0, periodEnd=7)["demographics"]
        assert dem == {
            "periodStart": 0, "periodEnd": 7, "opening": 1, "births": 1,
            "arrivals": 0, "deaths": 0, "departures": 0, "closing": 2, "reconciled": True,
        }, dem
        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        dem2 = g.call("lifecycleStatus", periodStart=0, periodEnd=7)["demographics"]
        assert dem2 == {
            "periodStart": 0, "periodEnd": 7, "opening": 1, "births": 1,
            "arrivals": 0, "deaths": 0, "departures": 0, "closing": 2, "reconciled": True,
        }, dem2
    print("PASS nonzero seed tick demographic reconciliation across br2 save/reopen")


def _test_behavior_estate_death_boundaries(root: Path, GameConnection) -> None:
    # 1. Engine-mode enrolled actor: future tick & parked behavior rejected; live current-tick death saves & reopens.
    cfg_bh = root / "life-bh.json"
    manifest_on = {
        "version": 1,
        "world": "life-bh",
        "checkpointEncoding": "br2",
        "enable": ["identity", "behavior"],
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
    }
    manifest_parked = {
        "version": 1,
        "world": "life-bh",
        "checkpointEncoding": "br2",
        "enable": ["identity"],
        "provides": ["actorIds"],
    }
    cfg_bh.write_text(json.dumps(manifest_on), encoding="utf-8")
    slot_bh = root / "life-bh.sim"
    with GameConnection(cfg_bh, slot_bh) as g:
        g.call("bindActor", actorId="a1", hostKey="a1", kind="villager", capabilities=[])
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", sites=[{"siteId": "farm", "neighbors": [], "targets": []}], execution="sim")
        g.call("addNeed", actorId="a1", needId="rest", level=50)
        g.call("enrollActor", actorId="a1", home="farm")
        assert g.call("recordLifecycle", eventId="s-a1", tick=0, actorId="a1", kind="seed",
                      stage="adult", homeSite="farm", needsCare=False, canWork=True)["applied"]
        denied(g, "recordLifecycle", eventId="d-fut", tick=7, actorId="a1", kind="death", reason="oldAge")
        assert g.call("configure", **manifest_parked)["ready"]
        denied(g, "recordLifecycle", eventId="d-parked", tick=0, actorId="a1", kind="death", reason="oldAge")
        assert g.call("configure", **manifest_on)["ready"]
        assert g.call("recordLifecycle", eventId="d-ok", tick=0, actorId="a1", kind="death", reason="oldAge")["applied"]
        sha = _save(g)
    with GameConnection(cfg_bh, slot_bh, expected_sha256=sha) as g:
        assert g.call("lifecycleStatus", actorId="a1")["actors"][0]["status"] == "deceased"
        assert g.call("autonomyStatus", actorId="a1")["actor"]["retiredAt"] == 0

    # 2. Host-mode actor: lifecycle death rejected; after retireActor, neither arrive nor death applies.
    cfg_host = root / "life-host.json"
    cfg_host.write_text(json.dumps({
        "version": 1,
        "world": "life-host",
        "enable": ["identity", "behavior"],
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
    }), encoding="utf-8")
    slot_host = root / "life-host.sim"
    with GameConnection(cfg_host, slot_host) as g:
        g.call("bindActor", actorId="h1", hostKey="h1", kind="villager", capabilities=[])
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", sites=[{"siteId": "s", "neighbors": [], "targets": []}], execution="host")
        g.call("addNeed", actorId="h1", needId="rest", level=50)
        g.call("enrollActor", actorId="h1", home="s")
        denied(g, "recordLifecycle", eventId="d-host", tick=0, actorId="h1", kind="death", reason="loss")
        assert g.call("retireActor", world="life-host", eventId="ret-h1", actorId="h1",
                      identityRevision=1, revision=0, tick=0, reason="loss")["applied"]
        denied(g, "recordLifecycle", eventId="arr-ret", tick=0, actorId="h1", kind="arrive", stage="adult")
        denied(g, "recordLifecycle", eventId="d-ret", tick=0, actorId="h1", kind="death", reason="loss")

    # 3. Estate interaction: post-settleEstate death/arrive rejected AND lifecycle-dead settleEstate rejected.
    cfg_est = root / "life-est.json"
    cfg_est.write_text(json.dumps({
        "version": 1,
        "world": "life-est",
        "checkpointEncoding": "br2",
        "enable": ["identity", "economy", "social", "institutions", "behavior"],
        "provides": ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    }), encoding="utf-8")
    slot_est = root / "life-est.sim"
    with GameConnection(cfg_est, slot_est) as g:
        for actor, bal in [("owner", 10), ("deadowner", 0), ("heir", 0), ("peer", 0)]:
            g.call("bindActor", actorId=actor, hostKey=actor, kind="villager", capabilities=[])
            g.call("openAccount", account=actor, currency="coin", amount=bal)
        g.call("openAccount", account="est-fund", currency="coin", amount=0)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", sites=[{"siteId": "farm", "neighbors": [], "targets": []}], execution="sim")
        for actor in ("owner", "deadowner", "heir", "peer"):
            g.call("addNeed", actorId=actor, needId="rest", level=50)
            g.call("enrollActor", actorId=actor, home="farm")
        assert g.call("recordLifecycle", eventId="s-own", tick=0, actorId="owner", kind="seed", stage="adult")["applied"]
        assert g.call("recordLifecycle", eventId="s-down", tick=0, actorId="deadowner", kind="seed", stage="adult")["applied"]
        g.call("recordSocial", eventId="eg-f", kind="found", actorId="peer", tick=0, subject="g1")
        for idx, m in enumerate(("owner", "deadowner", "heir"), 1):
            g.call("recordSocial", eventId=f"eg-j{idx}", kind="join", actorId=m, tick=0, subject="g1")
            g.call("recordSocial", eventId=f"eg-v{idx}", kind="support", actorId=m, tick=0, subject="g1", other="peer")
        assert g.call("govern", eventId="eg-ch", kind="charter", actorId="peer", group="g1", tick=0, site="farm", account="est-fund")["applied"]
        assert g.call("govern", eventId="eg-dep", kind="dependent", actorId="peer", group="g1", tick=0, other="heir")["applied"]
        assert g.call("govern", eventId="eg-nom1", kind="nominate", actorId="owner", group="g1", tick=0, other="heir")["applied"]
        assert g.call("govern", eventId="eg-nom2", kind="nominate", actorId="deadowner", group="g1", tick=0, other="heir")["applied"]
        assert g.call("govern", eventId="eg-mat", kind="mature", actorId="peer", group="g1", tick=0, other="heir")["applied"]
        assert g.call("govern", eventId="eg-acc1", kind="acceptEstate", actorId="heir", group="g1", tick=0, other="owner", reference="eg-nom1")["applied"]
        assert g.call("govern", eventId="eg-acc2", kind="acceptEstate", actorId="heir", group="g1", tick=0, other="deadowner", reference="eg-nom2")["applied"]
        assert g.call("govern", eventId="eg-set1", kind="settleEstate", actorId="owner", group="g1", tick=0, other="heir", reference="eg-nom1", amount=10)["applied"]
        denied(g, "recordLifecycle", eventId="d-post-est", tick=0, actorId="owner", kind="death", reason="oldAge")
        denied(g, "recordLifecycle", eventId="arr-post-est", tick=0, actorId="owner", kind="arrive", stage="adult")
        assert g.call("recordLifecycle", eventId="d-down", tick=0, actorId="deadowner", kind="death", reason="oldAge")["applied"]
        denied(g, "govern", eventId="eg-set-dead", kind="settleEstate", actorId="deadowner", group="g1", tick=0, other="heir", reference="eg-nom2", amount=0)
        sha_est = _save(g)
    with GameConnection(cfg_est, slot_est, expected_sha256=sha_est) as g:
        assert g.call("balance", accountId="heir")["amount"] == 10
        assert g.call("autonomyStatus", actorId="owner")["actor"]["retiredAt"] == 0
    print("PASS behavior/host/parked/estate lifecycle death boundaries")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_lifecycle_care.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _verify(root, GameConnection, enc)
        _test_nonzero_seed_tick(root, GameConnection)
        _test_behavior_estate_death_boundaries(root, GameConnection)
