"""Converged town domains on EngineSession: households, care shifts, utilities, facilities & market zoning."""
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
    cfg = root / f"townconv-{label}.json"
    manifest = {
        "version": 1,
        "world": f"townconv-{label}",
        "enable": ["identity", "memory", "witnessReports", "law", "police", "economy", "social", "commerce", "institutions"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions", "accountIds", "openingBalances",
                     "unitIds", "arrivalReceipts", "outcomeReceipts"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(manifest), encoding="utf-8")

    slot = root / f"townconv-{label}.sim"
    opening = [
        ("mayor", 100), ("tech", 10), ("doc", 10), ("op", 10), ("pol", 10),
        ("p1", 50), ("p2", 50), ("sitter", 20), ("landlord", 100), ("t1", 50), ("t2", 50), ("t3", 50),
    ]
    extra_accts = [("hh1-acct", 40), ("city-fund", 0)]
    expected_total = sum(v for _, v in opening) + sum(v for _, v in extra_accts)

    with GameConnection(cfg, slot) as g:
        for who, bal in opening:
            caps = ["witness", "paidWork"] if who != "p2" else ["witness"]
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=caps)
            g.call("openAccount", account=who, currency="coin", amount=bal)
        for who in ("kid", "helper"):
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=[])
        for acct, bal in extra_accts:
            g.call("openAccount", account=acct, currency="coin", amount=bal)

        # Lifecycle initial cohort + infant dependent
        for actor, site in [("mayor", "south"), ("tech", "south"), ("doc", "south"), ("op", "south"),
                            ("pol", "south"), ("p1", "north"), ("p2", "north"), ("sitter", "east"),
                            ("helper", "east"), ("landlord", "south"), ("t1", "south"), ("t2", "south"), ("t3", "south")]:
            assert g.call("recordLifecycle", eventId=f"seed-{actor}", tick=0, actorId=actor, kind="seed",
                          stage="adult", homeSite=site, needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="b-kid", tick=1, actorId="kid", kind="birth",
                      stage="child", homeSite="north", needsCare=True, canWork=False)["applied"]

        # Council charter + treasury isolation checks
        g.call("recordSocial", eventId="cg-f", kind="found", actorId="mayor", tick=1, subject="city")
        for i, m in enumerate(("tech", "doc", "op", "pol", "p1", "p2", "sitter", "helper", "landlord"), 1):
            g.call("recordSocial", eventId=f"cg-j-{i}", kind="join", actorId=m, tick=1, subject="city")
            g.call("recordSocial", eventId=f"cg-v-{i}", kind="support", actorId=m, tick=1, subject="city", other="mayor")
        denied(g, "govern", eventId="ch-hh-acct", kind="charter", actorId="mayor", group="city", tick=1,
               site="south", account="city-fund-not-yet-open")
        assert g.call("govern", eventId="ch-city", kind="charter", actorId="mayor", group="city", tick=1,
                      site="south", account="city-fund")["applied"]
        for i, v in enumerate(("tech", "doc", "op", "pol"), 1):
            assert g.call("govern", eventId=f"vol-{i}", kind="volunteer", actorId=v, group="city", tick=1)["applied"]
        g.call("registerUnit", service="police", unitId="pol")

        # 1. Households & care coverage
        assert g.call("recordHousehold", eventId="hh-form", tick=1, householdId="hh-1", kind="form",
                      actorId="p1", site="north", account="hh1-acct")["applied"]
        assert not g.call("recordHousehold", eventId="hh-form", tick=1, householdId="hh-1", kind="form",
                          actorId="p1", site="north", account="hh1-acct")["applied"]
        # Protected treasury account cannot back a household; duplicate household account fails.
        denied(g, "recordHousehold", eventId="hh-prot", tick=1, householdId="hh-bad", kind="form",
               actorId="p2", site="north", account="city-fund")
        denied(g, "recordHousehold", eventId="hh-dupa", tick=1, householdId="hh-bad2", kind="form",
               actorId="p2", site="north", account="hh1-acct")
        assert g.call("recordHousehold", eventId="hh-j1", tick=1, householdId="hh-1", kind="join", actorId="p2")["applied"]
        assert g.call("recordHousehold", eventId="hh-j2", tick=1, householdId="hh-1", kind="join", actorId="kid")["applied"]
        denied(g, "recordHousehold", eventId="hh-rel-out", tick=1, householdId="hh-1", kind="relocate", actorId="sitter", site="south")
        assert g.call("recordHousehold", eventId="hh-rel", tick=1, householdId="hh-1", kind="relocate", actorId="p1", site="south")["applied"]

        # Cross-household sitter covers kid until tick 10; blocks duplicate coverage, missCare, leave & sitter death!
        assert g.call("recordHousehold", eventId="care-1", tick=2, householdId="hh-1", kind="coverCare",
                      dependentId="kid", caregiverId="sitter", untilTick=10)["applied"]
        denied(g, "recordHousehold", eventId="care-dup", tick=2, householdId="hh-1", kind="coverCare",
               dependentId="kid", caregiverId="helper", untilTick=8)
        denied(g, "recordHousehold", eventId="care-miss-blk", tick=2, householdId="hh-1", kind="missCare", dependentId="kid")
        denied(g, "recordSocial", eventId="sit-leave-blk", kind="exit", actorId="sitter", tick=2)
        denied(g, "recordHousehold", eventId="kid-leave-blk", tick=2, householdId="hh-1", kind="leave", actorId="kid")
        denied(g, "recordLifecycle", eventId="sit-death-blk", tick=2, actorId="sitter", kind="death", reason="oldAge")
        # Release care early -> missCare records cleanly!
        assert g.call("recordHousehold", eventId="care-rel", tick=3, householdId="hh-1", kind="releaseCare",
                      dependentId="kid", caregiverId="sitter")["applied"]
        assert g.call("recordHousehold", eventId="care-miss-1", tick=3, householdId="hh-1", kind="missCare", dependentId="kid")["applied"]

        # 2. Municipal utilities & GroupReserved treasury protection
        assert g.call("govern", eventId="u-def", kind="defineUtility", actorId="mayor", group="city", tick=3,
                      utilityId="water-1", site="south", service="water", units=100, amount=10)["applied"]
        assert g.call("govern", eventId="u-out", kind="recordOutage", actorId="tech", group="city", tick=3,
                      utilityId="water-1", units=40)["applied"]
        # Fund 15, appropriate 5, reserve 5 with police -> free=10 < repairCost 12 -> maintainUtility MUST FAIL!
        g.call("govern", eventId="cf-15", kind="contribute", actorId="mayor", group="city", tick=3, amount=15)
        g.call("govern", eventId="cf-app", kind="appropriate", actorId="mayor", group="city", tick=3, service="police", amount=5, perCallCost=5)
        g.call("observe", eventId="obs-u", tick=3, text="Pipe tamper.", witnesses=["p1"], site="south", kind="vandalism")
        g.call("reportFromMemory", reportId="rep-u", actorId="p1", eventId="obs-u")
        assert g.call("requestResponse", service="police", reportId="rep-u")["state"] == "enRoute"
        denied(g, "govern", eventId="u-rep-fail", kind="maintainUtility", actorId="mayor", group="city", tick=3,
               utilityId="water-1", other="tech", amount=12)
        # Contribute 5 more (cash=20, reserved=5, free=15 >= 12) -> maintainUtility succeeds!
        g.call("govern", eventId="cf-5", kind="contribute", actorId="mayor", group="city", tick=3, amount=5)
        assert g.call("govern", eventId="u-rep-ok", kind="maintainUtility", actorId="mayor", group="city", tick=3,
                      utilityId="water-1", other="tech", amount=12)["applied"]

        # 3. Public staffed facilities & relief threshold
        assert g.call("govern", eventId="f-open", kind="openFacility", actorId="mayor", group="city", tick=3,
                      facilityId="clinic-1", site="south", service="clinic", units=2, staffMin=2, amount=3)["applied"]
        assert g.call("govern", eventId="f-s1", kind="staffFacility", actorId="mayor", group="city", tick=3,
                      facilityId="clinic-1", other="doc")["applied"]
        assert g.call("govern", eventId="f-en1", kind="enrollFacility", actorId="doc", group="city", tick=3,
                      facilityId="clinic-1", reference="p2")["applied"]
        # Understaffed (1 < StaffMin=2): serveFacility rejected; missFacility increments & flags reliefNeeded; resign blocked!
        denied(g, "govern", eventId="f-srv-under", kind="serveFacility", actorId="mayor", group="city", tick=3,
               facilityId="clinic-1", other="doc", reference="p2", amount=2)
        assert g.call("govern", eventId="f-miss-1", kind="missFacility", actorId="p2", group="city", tick=3,
                      facilityId="clinic-1", reference="p2")["applied"]
        assert g.call("govern", eventId="f-s2", kind="staffFacility", actorId="mayor", group="city", tick=3,
                      facilityId="clinic-1", other="op")["applied"]
        denied(g, "govern", eventId="doc-resign-blk", kind="resign", actorId="doc", group="city", tick=3)
        # Same tick=3 shift conflict blocks tech, while doc succeeds at tick=4!
        denied(g, "govern", eventId="f-srv-dup-tick", kind="serveFacility", actorId="mayor", group="city", tick=3,
               facilityId="clinic-1", other="tech", reference="p2", amount=0)
        assert g.call("govern", eventId="f-srv-ok", kind="serveFacility", actorId="mayor", group="city", tick=4,
                      facilityId="clinic-1", other="doc", reference="p2", amount=2)["applied"]

        # 4. Market zoning & multi-concession leases
        assert g.call("trade", eventId="ls-1", kind="grantLease", actorId="landlord", other="t1", tick=4,
                      site="south", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})["applied"]
        # Unzoned south defaults to 1 concession -> ls-2 refused!
        denied(g, "trade", eventId="ls-2", kind="grantLease", actorId="landlord", other="t2", tick=4,
               site="south", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})
        # zoneMarket(south, 2) opens 2nd concession; 3rd fails! zoneMarket(north, 0) blocks leases!
        assert g.call("govern", eventId="zm-south", kind="zoneMarket", actorId="mayor", group="city", tick=4, site="south", units=2)["applied"]
        assert g.call("trade", eventId="ls-2", kind="grantLease", actorId="landlord", other="t2", tick=4,
                      site="south", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})["applied"]
        denied(g, "trade", eventId="ls-3", kind="grantLease", actorId="landlord", other="t3", tick=4,
               site="south", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})
        assert g.call("govern", eventId="zm-north", kind="zoneMarket", actorId="mayor", group="city", tick=4, site="north", units=0)["applied"]
        denied(g, "trade", eventId="ls-n0", kind="grantLease", actorId="landlord", other="t3", tick=4,
               site="north", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})

        # Dissolve city while facility/zone active must fail cleanly.
        denied(g, "govern", eventId="dis-blk", kind="dissolve", actorId="mayor", group="city", tick=4)

        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        hv = g.call("householdStatus", householdId="hh-1")["households"][0]
        assert hv["site"] == "south" and hv["missedCareCount"] == 1 and hv["members"] == ["kid", "p1", "p2"], hv
        iv = g.call("institutionStatus", group="city", actorId="mayor")
        u = next(x for x in iv["utilities"] if x["utilityId"] == "water-1")
        assert u["availableCapacity"] == 100 and u["outageCount"] == 1 and u["maintenanceSpent"] == 12, u
        f = next(x for x in iv["facilities"] if x["facilityId"] == "clinic-1")
        assert f["servedCount"] == 1 and f["missedCount"] == 1 and not f["reliefNeeded"], f
        assert {z["site"]: z["maxConcessions"] for z in iv["marketZones"]} == {"north": 0, "south": 2}, iv["marketZones"]
        assert len(g.call("tradeStatus")["leases"]) == 2
        # Unzone south -> cap drops back to 1 -> new lease on vacant slot even if ls-1 ended fails if 1 still active.
        assert g.call("govern", eventId="uz-south", kind="unzoneMarket", actorId="mayor", group="city", tick=4, site="south")["applied"]
        assert g.call("trade", eventId="end-1", kind="endLease", actorId="landlord", tick=4, reference="ls-1")["applied"]
        denied(g, "trade", eventId="ls-3-after", kind="grantLease", actorId="landlord", other="t3", tick=4,
               site="south", due=20, lease={"rent": 5, "period": 5, "maxMissed": 2})
        # Conserve total coin exactly across all personal, household, and municipal accounts.
        all_accts = [w for w, _ in opening] + [w for w, _ in extra_accts]
        total = sum(g.call("balance", accountId=a)["amount"] for a in all_accts)
        assert total == expected_total, (total, expected_total)
    print(f"PASS converged households, care coverage, utilities, facilities & market zoning across {label}")


def _verify_challenger_boundaries(root: Path, GameConnection) -> None:
    cfg = root / "townconv-edge.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "townconv-edge",
        "checkpointEncoding": "br2",
        "enable": ["identity", "memory", "witnessReports", "law", "police", "economy", "social", "institutions", "behavior"],
        "provides": ["actorIds", "witnesses", "reportIntents", "ruleDefinitions", "accountIds", "openingBalances",
                     "unitIds", "arrivalReceipts", "outcomeReceipts", "opportunities", "actionOutcomes"],
    }), encoding="utf-8")
    slot = root / "townconv-edge.sim"
    with GameConnection(cfg, slot) as g:
        for who, bal in [("mayor", 50), ("alice", 20), ("p1", 10), ("sitter", 10), ("sitter2", 10), ("doc", 10), ("op", 10), ("pol", 10), ("child2", 0)]:
            g.call("bindActor", actorId=who, hostKey=who, kind="resident", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=who, currency="coin", amount=bal)
        g.call("openAccount", account="city-fund", currency="coin", amount=0)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", sites=[{"siteId": "south", "neighbors": [], "targets": []}], execution="host")
        g.call("addNeed", actorId="sitter", needId="rest", level=80)
        g.call("enrollActor", actorId="sitter", home="south")

        for a in ("mayor", "alice", "p1", "sitter", "sitter2", "doc", "op", "pol"):
            assert g.call("recordLifecycle", eventId=f"s-{a}", tick=0, actorId=a, kind="seed", stage="adult",
                          homeSite="south", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="b-c2", tick=0, actorId="child2", kind="birth", stage="child",
                      homeSite="south", needsCare=True, canWork=False)["applied"]

        g.call("recordSocial", eventId="ef", kind="found", actorId="mayor", tick=0, subject="city")
        for idx, m in enumerate(("alice", "p1", "doc", "op", "pol"), 1):
            g.call("recordSocial", eventId=f"ej-{idx}", kind="join", actorId=m, tick=0, subject="city")
            g.call("recordSocial", eventId=f"ev-{idx}", kind="support", actorId=m, tick=0, subject="city", other="mayor")
        assert g.call("govern", eventId="ech", kind="charter", actorId="mayor", group="city", tick=0, site="south", account="city-fund")["applied"]
        assert g.call("govern", eventId="econt", kind="contribute", actorId="mayor", group="city", tick=0, amount=10)["applied"]
        assert g.call("govern", eventId="edv1", kind="volunteer", actorId="doc", group="city", tick=0)["applied"]
        assert g.call("govern", eventId="edv2", kind="volunteer", actorId="op", group="city", tick=0)["applied"]
        g.call("registerUnit", service="police", unitId="pol")
        assert g.call("govern", eventId="eapp", kind="appropriate", actorId="mayor", group="city", tick=0,
                      service="police", amount=5, perCallCost=5)["applied"]
        g.call("observe", eventId="eobs", tick=0, text="Alarm", witnesses=["p1"], site="south", kind="theft")
        g.call("reportFromMemory", reportId="erep", actorId="p1", eventId="eobs")
        assert g.call("requestResponse", service="police", reportId="erep")["state"] == "enRoute"

        # Facility with staffMin=2 & fee=4: alice & p1 enroll; GroupReserved caps paid serveFacility!
        assert g.call("govern", eventId="efac", kind="openFacility", actorId="mayor", group="city", tick=0,
                      facilityId="clinic-b", site="south", service="clinic", units=4, staffMin=2, amount=4)["applied"]
        assert g.call("govern", eventId="est1", kind="staffFacility", actorId="mayor", group="city", tick=0, facilityId="clinic-b", other="doc")["applied"]
        assert g.call("govern", eventId="est2", kind="staffFacility", actorId="mayor", group="city", tick=0, facilityId="clinic-b", other="op")["applied"]
        assert g.call("govern", eventId="een1", kind="enrollFacility", actorId="doc", group="city", tick=0, facilityId="clinic-b", reference="alice")["applied"]
        assert g.call("govern", eventId="een2", kind="enrollFacility", actorId="doc", group="city", tick=0, facilityId="clinic-b", reference="p1")["applied"]
        assert next(x for x in g.call("institutionStatus", group="city", actorId="mayor")["facilities"] if x["facilityId"] == "clinic-b")["fee"] == 4

        # MEDIUM-2: staff ("op") & enrolled patient ("p1") cannot call recordSocial("leave") until relieved/released!
        denied(g, "recordSocial", eventId="leave-op-blk", kind="leave", actorId="op", subject="city", tick=0)
        denied(g, "recordSocial", eventId="leave-p1-blk", kind="leave", actorId="p1", subject="city", tick=0)

        # GroupReserved (5 out of 10): serveFacility paying 6 > free 5 fails; paying 4 succeeds!
        denied(g, "govern", eventId="esrv-over", kind="serveFacility", actorId="mayor", group="city", tick=0,
               facilityId="clinic-b", other="doc", reference="alice", amount=6)
        assert g.call("govern", eventId="esrv-ok", kind="serveFacility", actorId="mayor", group="city", tick=0,
                      facilityId="clinic-b", other="doc", reference="alice", amount=4)["applied"]

        # Households + LOW-3 hygiene + MEDIUM-1 non-blocking aging while residing/enrolled
        assert g.call("recordHousehold", eventId="hf", tick=0, householdId="hh-b", kind="form", actorId="alice", site="south")["applied"]
        denied(g, "recordHousehold", eventId="bad-site-join", tick=0, householdId="hh-b", kind="join", actorId="p1", site="south")
        denied(g, "recordHousehold", eventId="bad-dep-leave", tick=0, householdId="hh-b", kind="leave", actorId="alice", dependentId="alice")
        assert g.call("recordHousehold", eventId="hj1", tick=0, householdId="hh-b", kind="join", actorId="p1")["applied"]
        assert g.call("recordHousehold", eventId="hj2", tick=0, householdId="hh-b", kind="join", actorId="child2")["applied"]
        assert g.call("householdStatus", householdId="hh-b", actorId="nomember")["households"] == []

        # MEDIUM-1: alice resides in hh-b AND is enrolled in clinic-b, yet CAN become elder needing care + get guardian!
        assert g.call("recordLifecycle", eventId="st-elder", tick=0, actorId="alice", kind="stage",
                      stage="elder", needsCare=True, canWork=False)["applied"]
        assert g.call("recordLifecycle", eventId="ag-elder", tick=0, actorId="alice", kind="assignGuardian",
                      guardianId="p1")["applied"]
        # Active facility staff ("doc") CANNOT drop work eligibility while staffed!
        denied(g, "recordLifecycle", eventId="st-doc-blk", tick=0, actorId="doc", kind="stage",
               stage="elder", needsCare=True, canWork=False)

        # retireActor blocked by active care duty, then succeeds once care is released (at matching tick=0)
        assert g.call("recordHousehold", eventId="cov-sit", tick=0, householdId="hh-b", kind="coverCare",
                      dependentId="alice", caregiverId="sitter", untilTick=2)["applied"]
        denied(g, "retireActor", world="townconv-edge", eventId="ret-sit-blk", actorId="sitter", identityRevision=1, revision=0, tick=0, reason="end")
        denied(g, "recordLifecycle", eventId="st-sit-blk", tick=0, actorId="sitter", kind="stage",
               stage="elder", needsCare=True, canWork=False)
        assert g.call("recordHousehold", eventId="rel-sit", tick=0, householdId="hh-b", kind="releaseCare",
                      dependentId="alice", caregiverId="sitter")["applied"]
        assert g.call("retireActor", world="townconv-edge", eventId="ret-sit-ok", actorId="sitter", identityRevision=1, revision=0, tick=0, reason="end")["applied"]

        # Self-reliant non-working caregiver ("sitter2") is also blocked from assignGuardian while covering active shift!
        assert g.call("recordLifecycle", eventId="st-sit2-ret", tick=1, actorId="sitter2", kind="stage",
                      stage="retired", needsCare=False, canWork=False)["applied"]

        # Care shift [2..5) on sitter2: overlapping 2nd dependent rejected; active=True at tick=2, active=False at LastTick=6 & asOfTick=1, active=True at asOfTick=3!
        assert g.call("recordHousehold", eventId="cov-a", tick=2, householdId="hh-b", kind="coverCare",
                      dependentId="alice", caregiverId="sitter2", untilTick=5)["applied"]
        denied(g, "recordHousehold", eventId="cov-ov", tick=2, householdId="hh-b", kind="coverCare",
               dependentId="child2", caregiverId="sitter2", untilTick=6)
        denied(g, "recordLifecycle", eventId="st-sit2-blk", tick=2, actorId="sitter2", kind="stage",
               stage="elder", needsCare=True, canWork=False)
        denied(g, "recordLifecycle", eventId="ag-sit2-blk", tick=2, actorId="sitter2", kind="assignGuardian",
               guardianId="p1", needsCare=True)
        denied(g, "recordLifecycle", eventId="d-sit2-blk", tick=2, actorId="sitter2", kind="death", reason="oldAge")
        s2_at_2 = [c for c in g.call("householdStatus", householdId="hh-b")["households"][0]["careShifts"] if c["caregiverId"] == "sitter2"]
        assert len(s2_at_2) == 1 and s2_at_2[0]["startTick"] == 2 and s2_at_2[0]["active"]
        assert g.call("recordHousehold", eventId="hj-late", tick=6, householdId="hh-b", kind="join", actorId="op")["applied"]
        assert not [c for c in g.call("householdStatus", householdId="hh-b")["households"][0]["careShifts"] if c["caregiverId"] == "sitter2"][0]["active"]
        assert not [c for c in g.call("householdStatus", householdId="hh-b", asOfTick=1)["households"][0]["careShifts"] if c["caregiverId"] == "sitter2"][0]["active"]
        assert [c for c in g.call("householdStatus", householdId="hh-b", asOfTick=3)["households"][0]["careShifts"] if c["caregiverId"] == "sitter2"][0]["active"]
        # Now at tick=6, shift [2..5) is expired -> releaseCare rejected, missCare & sitter2 death unblocked!
        denied(g, "recordHousehold", eventId="rel-after-exp", tick=6, householdId="hh-b", kind="releaseCare",
               dependentId="alice", caregiverId="sitter2")
        assert g.call("recordHousehold", eventId="miss-after-exp", tick=6, householdId="hh-b", kind="missCare", dependentId="alice")["applied"]
        assert g.call("recordLifecycle", eventId="d-sit2-ok", tick=6, actorId="sitter2", kind="death", reason="oldAge")["applied"]

        # Cleanup & positive dissolve + social leave after facility release
        for ev_i, dep_m in enumerate(("p1", "child2", "op"), 1):
            assert g.call("recordHousehold", eventId=f"hl-{ev_i}", tick=6, householdId="hh-b", kind="leave", actorId=dep_m)["applied"]
        assert g.call("recordHousehold", eventId="hdiss", tick=6, householdId="hh-b", kind="dissolve", actorId="alice")["applied"]
        assert g.call("householdStatus", householdId="hh-b")["households"][0]["dissolved"]
        assert g.call("govern", eventId="rel-op", kind="relieveFacility", actorId="mayor", group="city", tick=0, facilityId="clinic-b", other="op")["applied"]
        assert g.call("govern", eventId="rel-p1", kind="releaseFacility", actorId="p1", group="city", tick=0, facilityId="clinic-b", reference="p1")["applied"]
        assert g.call("recordSocial", eventId="leave-op-ok", kind="leave", actorId="op", subject="city", tick=0)["applied"]
        assert g.call("recordSocial", eventId="leave-p1-ok", kind="leave", actorId="p1", subject="city", tick=0)["applied"]

        sha = _save(g)
    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        assert g.call("householdStatus", householdId="hh-b")["households"][0]["dissolved"]
    print("PASS C6 Challenger boundary & lifecycle-household isolation suite")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_town_convergence.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        for enc in (None, "br1", "br2"):
            _verify_encoding(root, GameConnection, enc)
        _verify_challenger_boundaries(root, GameConnection)
