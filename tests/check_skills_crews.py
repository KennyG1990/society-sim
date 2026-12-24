"""Verified-work skill mastery and rust, multi-shift apprenticeships, DAG crew projects, pooled material conservation, and tamper checks."""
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
    sk = by_id["skills"]
    assert sk["skillMasteryVersion"] == 1 and sk["skillProfileVersion"] == 1 and sk["apprenticeshipVersion"] == 1 and sk["crewProjectVersion"] == 1
    assert sk["requiresModules"] == ["identity"]
    assert set(sk["operations"]) == {
        "recordSkillGain", "skillStatus", "setSkillRustPolicy", "setSkillTalent", "setStartingSkill",
        "startApprenticeship", "completeApprenticeshipShift", "manageApprenticeship", "apprenticeshipStatus",
        "createCrewProject", "assignCrewMember", "commitCrewPool", "completeCrewStage", "manageCrewProject", "crewProjectStatus",
    }
    caps = modules["capabilities"]
    assert caps["skillMastery"]["version"] == 1 and caps["skillProfile"]["version"] == 1 and caps["apprenticeship"]["version"] == 1 and caps["crewProject"]["version"] == 1

    # Disabled skills retains zero extra JSON footprint on WorkImage:
    cfg_off, slot_off = _cfg(
        root, "skills-off", ["identity", "behavior"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(cfg_off, slot_off) as g:
        g.call("defineNeed", needId="reserve", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="bench", targets=[], neighbors=[])])
        g.call("defineProcedure", id="proc", version=1, operations=[dict(id="fit", input="raw", output="done", duration=1)])
        g.call("bindActor", actorId="w1", hostKey="w1", kind="person")
        g.call("addNeed", actorId="w1", needId="reserve", level=100)
        g.call("enrollActor", actorId="w1", home="bench")
        g.call("openOrder", orderId="ord-1", actorId="w1", subjectId="item-1", quantity=1, condition="raw",
               procedureId="proc", version=1, final="done", destination="bench", authority="dispatch", deadline=10)
        g.call("reportFacility", actorId="w1", siteId="bench", source="dispatch", revision=1, tick=0,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        tok = g.call("autonomyStatus", actorId="w1")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="w1", token=tok, success=True,
               work=dict(orderId="ord-1", subjectId="item-1", quantity=1, siteId="bench", source="dispatch", condition="done"))
        g.call("save")

    _, rest = slot_off.read_bytes().split(b"\n", 1)
    saved = json.loads(rest[32:])
    assert "skills" not in saved
    assert "completions" not in saved["behavior"]["autonomy"]["work"]


def test_workday_procedure_receipts_and_rust_br2(root: Path, GameConnection) -> None:
    # 1. Workday receipt verification, duplicate block, lazy overflow-safe rust, and br2 compaction survival:
    w_cfg, w_slot = _cfg(
        root, "skills-workday",
        ["identity", "economy", "workday", "skills"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
        encoding="br2",
        compaction={"retainObservations": 8, "retainTransfers": 1, "retainUses": 8},
    )
    with GameConnection(w_cfg, w_slot) as g:
        g.call("bindActor", actorId="w1", hostKey="w1", kind="person", capabilities=["paidWork"])
        for a in ("emp", "byst"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
        g.call("openAccount", account="w1", currency="coin", amount=0)
        g.call("openAccount", account="emp", currency="coin", amount=100)
        g.call("openAccount", account="byst", currency="coin", amount=100)
        g.call("setupWorkday",
               residents=[dict(actor="w1", home="farm", account="w1")],
               routes=[dict(id="r1", source="farm", destination="shop", good="grain", employer="emp",
                            targetStock=8, batch=4, productionTicks=2, travelTicks=2, wage=5)])
        g.call("advanceWorkday", targetTick=3, maxSteps=32)
        # In-flight paused/unpaid trip cannot grant skill mastery:
        denied(g, "recordSkillGain", eventId="sk-early", tick=3, actorId="w1",
               skillDomain="farming", sourceKind="workday", receiptId="w1/1")

        g.call("advanceWorkday", targetTick=4, maxSteps=32)
        assert g.call("balance", accountId="w1")["amount"] == 5
        assert g.call("recordSkillGain", eventId="sk-w1", tick=4, actorId="w1",
                      skillDomain="farming", sourceKind="workday", receiptId="w1/1", baseGain=25)["applied"]
        assert not g.call("recordSkillGain", eventId="sk-w1", tick=4, actorId="w1",
                          skillDomain="farming", sourceKind="workday", receiptId="w1/1", baseGain=25)["applied"]
        # Duplicate receipt or wrong actor rejected:
        denied(g, "recordSkillGain", eventId="sk-w1-dup", tick=4, actorId="w1",
               skillDomain="farming", sourceKind="workday", receiptId="w1/1")
        denied(g, "recordSkillGain", eventId="sk-w1-other", tick=4, actorId="byst",
               skillDomain="farming", sourceKind="workday", receiptId="w1/1")

        # Lazy step-invariant rust: level=25 at tick=4 -> grace until tick=14, rust (-1/4) afterward, extreme tick safe!
        assert g.call("skillStatus", actorId="w1", asOfTick=14)["skills"][0]["level"] == 25
        assert g.call("skillStatus", actorId="w1", asOfTick=18)["skills"][0]["level"] == 24
        assert g.call("skillStatus", actorId="w1", asOfTick=34)["skills"][0]["level"] == 20
        huge = g.call("skillStatus", actorId="w1", asOfTick=999_999_999_999)["skills"][0]
        assert huge["level"] == 0 and huge["tier"] == "novice" and huge["efficiencyBps"] == 10000

        # Flood host transfers past retainTransfers=1 so w1/1 enters foldedWorkdayTrips under br2!
        g.call("transfer", **{"eventId": "tx-1", "from": "emp", "to": "byst", "amount": 1})
        g.call("transfer", **{"eventId": "tx-2", "from": "emp", "to": "byst", "amount": 1})
        g.call("transfer", **{"eventId": "tx-3", "from": "emp", "to": "byst", "amount": 1})
        g.call("save")

    _, w_rest = w_slot.read_bytes().split(b"\n", 1)
    with GameConnection(w_cfg, w_slot, expected_sha256=hashlib.sha256(w_rest[32:]).hexdigest()) as g:
        assert g.call("sessionStats")["epoch"]["foldedTransfers"] >= 1
        st = g.call("skillStatus", actorId="w1", asOfTick=18)["skills"][0]
        assert st["level"] == 24 and st["completions"] == 1
        denied(g, "recordSkillGain", eventId="sk-w1-postfold", tick=4, actorId="w1",
               skillDomain="farming", sourceKind="workday", receiptId="w1/1")

    # 2. Procedure receipt verification: cancelOperation and refusal yield ZERO gain; processed + delivered grant mastery!
    p_cfg, p_slot = _cfg(
        root, "skills-proc",
        ["identity", "behavior", "skills"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(p_cfg, p_slot) as g:
        g.call("defineNeed", needId="reserve", capacity=100, decay=0)
        g.call("defineResource", resourceId="mat", capacity=10)
        g.call("supplyTarget", targetId="sup", revision=1, units=10, resourceId="mat")
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="bench", targets=["sup"], neighbors=[])])
        g.call("defineProcedure", id="forge", version=1, operations=[
            dict(id="smelt", input="ore", output="bar", duration=5, resource="mat", units=1),
            dict(id="polish", input="bar", output="done", duration=1),
        ])
        for a in ("smith", "migrator"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("addNeed", actorId=a, needId="reserve", level=100)
            g.call("enrollActor", actorId=a, home="bench")

        # Cancel an unconsumed operation and confirm zero skill mastery:
        g.call("openOrder", orderId="ord-cancel", actorId="smith", subjectId="sub-c", quantity=1, condition="ore",
               procedureId="forge", version=1, final="done", destination="bench", authority="dispatch", deadline=30)
        g.call("reportFacility", actorId="smith", siteId="bench", source="dispatch", revision=1, tick=0,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        tok_c = g.call("autonomyStatus", actorId="smith")["actor"]["step"]["token"]
        g.call("cancelOperation", actorId="smith", orderId="ord-cancel", token=tok_c, authority="dispatch",
               assignment=0, identity=1, tick=1, evidenceId="ev-c1", unconsumed=True,
               work=dict(orderId="ord-cancel", subjectId="sub-c", quantity=1, siteId="bench",
                         source="dispatch", condition="ore", failure="interrupted"))
        denied(g, "recordSkillGain", eventId="sk-cancel", tick=1, actorId="smith",
               skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-cancel/{tok_c}")

        # Complete order on migrator via refusal (0 gain), then processed + delivered (gain!):
        g.call("openOrder", orderId="ord-run", actorId="migrator", subjectId="sub-r", quantity=1, condition="ore",
               procedureId="forge", version=1, final="done", destination="bench", authority="dispatch", deadline=40)
        g.call("reportFacility", actorId="migrator", siteId="bench", source="dispatch", revision=1, tick=1,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=6, budget=10, batch=2)
        tok_ref = g.call("autonomyStatus", actorId="migrator")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="migrator", token=tok_ref, success=False,
               work=dict(orderId="ord-run", subjectId="sub-r", quantity=1, siteId="bench",
                         source="dispatch", condition="ore", failure="unavailable"))
        denied(g, "recordSkillGain", eventId="sk-refused", tick=6, actorId="migrator",
               skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-run/{tok_ref}")

        g.call("reportFacility", actorId="migrator", siteId="bench", source="dispatch", revision=2, tick=6,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=11, budget=10, batch=3)
        tok_smelt = g.call("autonomyStatus", actorId="migrator")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="migrator", token=tok_smelt, success=True,
               work=dict(orderId="ord-run", subjectId="sub-r", quantity=1, siteId="bench",
                         source="dispatch", condition="bar"))
        assert g.call("recordSkillGain", eventId="sk-smelt", tick=11, actorId="migrator",
                      skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-run/{tok_smelt}", baseGain=30)["applied"]
        denied(g, "recordSkillGain", eventId="sk-smelt-dup", tick=11, actorId="migrator",
               skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-run/{tok_smelt}")

        g.call("advanceAutonomy", until=12, budget=10, batch=4)
        tok_pol = g.call("autonomyStatus", actorId="migrator")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="migrator", token=tok_pol, success=True,
               work=dict(orderId="ord-run", subjectId="sub-r", quantity=1, siteId="bench",
                         source="dispatch", condition="done"))
        g.call("advanceAutonomy", until=13, budget=10, batch=5)
        tok_del = g.call("autonomyStatus", actorId="migrator")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="migrator", token=tok_del, success=True,
               work=dict(orderId="ord-run", subjectId="sub-r", quantity=1, siteId="bench",
                         source="dispatch", condition="done"))
        assert g.call("recordSkillGain", eventId="sk-del", tick=13, actorId="migrator",
                      skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-run/{tok_del}", baseGain=25)["applied"]
        g.call("save")

    _, p_rest = p_slot.read_bytes().split(b"\n", 1)
    with GameConnection(p_cfg, p_slot, expected_sha256=hashlib.sha256(p_rest[32:]).hexdigest()) as g:
        st = g.call("skillStatus", actorId="migrator", asOfTick=13)["skills"][0]
        assert st["level"] == 55 and st["completions"] == 2
        g.call("retireActor", world="skills-proc", eventId="lc-mig", actorId="migrator",
               identityRevision=1, revision=0, tick=13, reason="done")
        denied(g, "recordSkillGain", eventId="sk-dead", tick=13, actorId="migrator",
               skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-run/{tok_pol}")


def test_apprenticeships_conflicts_and_custody(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "skills-apprenticeship",
        ["identity", "economy", "social", "institutions", "commerce", "behavior", "skills"],
        ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    )
    with GameConnection(cfg, slot) as g:
        for a in ("master1", "master2", "app1", "wk"):
            caps = ["witness", "paidWork"] if a == "app1" else ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
            g.call("openAccount", account=a, currency="coin", amount=200)
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="bench", capacity=10)
        g.call("defineAction", actionId="sweep", version=1, resourceId="bench", units=1, duration=1, cost=1,
               effects=[dict(needId="rest", delta=10)])
        g.call("addNeed", actorId="app1", needId="rest", level=100)
        g.call("supplyTarget", targetId="t-bench", resourceId="bench", units=5, revision=1)

        # Social group for cross-module instruction/service conflict checks:
        g.call("recordSocial", eventId="f-g", actorId="master1", tick=0, kind="found", subject="guild")
        g.call("recordSocial", eventId="j-m2", actorId="master2", tick=0, kind="join", subject="guild")
        g.call("recordSocial", eventId="j-a1", actorId="app1", tick=0, kind="join", subject="guild")
        g.call("recordSocial", eventId="sup-1", actorId="master2", tick=0, kind="support", subject="guild", other="master1")
        g.call("recordSocial", eventId="sup-2", actorId="app1", tick=0, kind="support", subject="guild", other="master1")
        g.call("govern", eventId="ch-g", group="guild", actorId="master1", kind="charter", account="trs", site="hub", tick=0)
        g.call("govern", eventId="ct-g", group="guild", actorId="master1", kind="contribute", amount=100, tick=0)
        g.call("govern", eventId="vol-m2", group="guild", actorId="master2", kind="volunteer", tick=0)
        g.call("govern", eventId="vol-m1", group="guild", actorId="master1", kind="volunteer", tick=0)

        # Grant master1 and master2 verified procedure skill (>=50) via 2 tiny orders each:
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="hub", targets=[], neighbors=[])])
        g.call("defineProcedure", id="craft", version=1, operations=[dict(id="work", input="raw", output="done", duration=1)])
        g.call("enrollActor", actorId="app1", home="hub")
        for m in ("master1", "master2"):
            g.call("addNeed", actorId=m, needId="rest", level=100)
            g.call("enrollActor", actorId=m, home="hub")
            g.call("openOrder", orderId=f"ord-{m}", actorId=m, subjectId=f"sub-{m}", quantity=1, condition="raw",
                   procedureId="craft", version=1, final="done", destination="hub", authority="dispatch", deadline=20)
            g.call("reportFacility", actorId=m, siteId="hub", source="dispatch", revision=1, tick=0,
                   access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        for m in ("master1", "master2"):
            tok1 = g.call("autonomyStatus", actorId=m)["actor"]["step"]["token"]
            g.call("respondAutonomy", actorId=m, token=tok1, success=True,
                   work=dict(orderId=f"ord-{m}", subjectId=f"sub-{m}", quantity=1, siteId="hub",
                             source="dispatch", condition="done"))
            assert g.call("recordSkillGain", eventId=f"sk-{m}-1", tick=1, actorId=m,
                          skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-{m}/{tok1}", baseGain=50)["applied"]
        g.call("advanceAutonomy", until=2, budget=10, batch=2)
        for m in ("master1", "master2"):
            tok2 = g.call("autonomyStatus", actorId=m)["actor"]["step"]["token"]
            g.call("respondAutonomy", actorId=m, token=tok2, success=True,
                   work=dict(orderId=f"ord-{m}", subjectId=f"sub-{m}", quantity=1, siteId="hub",
                             source="dispatch", condition="done"))
            assert g.call("recordSkillGain", eventId=f"sk-{m}-2", tick=2, actorId=m,
                          skillDomain="smithing", sourceKind="procedure", receiptId=f"ord-{m}/{tok2}", baseGain=50)["applied"]

        # Master1 owns tool-lot at hub; wk tries apprentice with low minMasterLevel refusal first:
        g.call("trade", eventId="tool-hammer", kind="stock", actorId="master1", tick=2, site="hub", good="hammer", units=1)
        g.call("trade", eventId="mat-m2", kind="stock", actorId="master2", tick=2, site="hub", good="ore", units=5)
        denied(g, "startApprenticeship", eventId="app-low", tick=2, contractId="c-bad", masterId="app1",
               apprenticeId="wk", skillDomain="smithing", site="hub", targetShifts=2, minMasterLevel=50)

        assert g.call("startApprenticeship", eventId="ap-st-1", tick=2, contractId="ap-1", masterId="master1",
                      apprenticeId="app1", skillDomain="smithing", site="hub", targetShifts=2,
                      tuitionPerShift=15, minMasterLevel=50, toolLotId="tool-hammer")["applied"]
        # Loaned tool cannot be sold/returned/re-loaned bypassing manageApprenticeship, nor can participants exit:
        denied(g, "trade", eventId="bypass-offer", kind="offer", actorId="master1", tick=2,
               reference="tool-hammer", units=1, price=10)
        denied(g, "trade", eventId="bypass-ret", kind="return", actorId="app1", tick=2,
               reference="tool-hammer", site="hub")
        denied(g, "recordSocial", eventId="exit-app", actorId="app1", tick=2, kind="exit")

        # Shift 1 at tick=2 succeeds (apprentice gains 20 + (10200-10000)/40 = 25; master gains +5 -> 105):
        assert g.call("completeApprenticeshipShift", eventId="ap-sh-1", tick=2, contractId="ap-1", site="hub", baseGain=20)["applied"]
        assert g.call("balance", accountId="app1")["amount"] == 185
        assert g.call("balance", accountId="master1")["amount"] == 115
        # Double-booking same tick across second shift, ProductionShift (produce), or Institution serve fails!
        denied(g, "completeApprenticeshipShift", eventId="ap-sh-dup", tick=2, contractId="ap-1", site="hub")
        denied(g, "govern", eventId="srv-col", group="guild", actorId="master1", kind="serve",
               other="master1", reference="app1", site="hub", service="aid", amount=5, tick=2)

        # At tick=3, ProductionShift or Institution serve blocks overlapping apprenticeship shift!
        g.call("advanceAutonomy", until=3, budget=10, batch=3)
        g.call("govern", eventId="srv-ok", group="guild", actorId="master1", kind="serve",
               other="master2", reference="app1", site="hub", service="aid", amount=5, tick=3)
        g.call("startApprenticeship", eventId="ap-st-2", tick=3, contractId="ap-2", masterId="master2",
               apprenticeId="wk", skillDomain="smithing", site="hub", targetShifts=2, stipendPerShift=10)
        denied(g, "completeApprenticeshipShift", eventId="ap2-col", tick=3, contractId="ap-2", site="hub")

        # Shift 2 graduates ap-1 at tick=4 -> automatically returns tool-hammer custody to master1!
        g.call("advanceAutonomy", until=4, budget=10, batch=4)
        assert g.call("completeApprenticeshipShift", eventId="ap-sh-2", tick=4, contractId="ap-1", site="hub", baseGain=20)["applied"]
        ap1 = g.call("apprenticeshipStatus", contractId="ap-1")["contracts"][0]
        assert ap1["status"] == "graduated" and ap1["completedShifts"] == 2 and ap1.get("toolLotId") is None
        lots = {l["id"]: l for l in g.call("tradeStatus")["lots"]}
        assert lots["tool-hammer"]["owner"] == "master1" and lots["tool-hammer"]["holder"] == "master1"

        # Reassign ap-3 after 1 shift while holding tool-hammer, and terminate ap-2 early:
        g.call("advanceAutonomy", until=5, budget=10, batch=5)
        assert g.call("startApprenticeship", eventId="ap-st-3", tick=5, contractId="ap-3", masterId="master1",
                      apprenticeId="wk", skillDomain="smithing", site="hub", targetShifts=3,
                      stipendPerShift=12, toolLotId="tool-hammer")["applied"]
        assert g.call("completeApprenticeshipShift", eventId="ap3-sh-1", tick=5, contractId="ap-3", site="hub")["applied"]
        assert g.call("manageApprenticeship", eventId="ap3-re", tick=5, contractId="ap-3", kind="reassign",
                      newMasterId="master2")["applied"]
        ap3 = g.call("apprenticeshipStatus", contractId="ap-3")["contracts"][0]
        assert ap3["masterId"] == "master2" and ap3["completedShifts"] == 1 and ap3.get("toolLotId") is None
        assert g.call("manageApprenticeship", eventId="ap2-term", tick=5, contractId="ap-2", kind="terminate")["applied"]
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        assert g.call("apprenticeshipStatus", contractId="ap-1")["contracts"][0]["status"] == "graduated"
        assert g.call("apprenticeshipStatus", contractId="ap-2")["contracts"][0]["status"] == "terminated"
        assert g.call("apprenticeshipStatus", contractId="ap-3")["contracts"][0]["masterId"] == "master2"


def test_crew_projects_dag_pooling_and_recovery(root: Path, GameConnection) -> None:
    cfg, slot = _cfg(
        root, "skills-crew",
        ["identity", "economy", "commerce", "behavior", "skills"],
        ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    )
    with GameConnection(cfg, slot) as g:
        for a in ("coord", "spec1", "spec2", "sup_mig", "contrib2", "lowbie"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("recordLifecycle", eventId="lc-supm-a", tick=0, actorId="sup_mig", kind="arrive")
        g.call("recordLifecycle", eventId="lc-c2-a", tick=0, actorId="contrib2", kind="arrive")
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="yard", targets=[], neighbors=[])])
        g.call("defineProcedure", id="prep", version=1, operations=[dict(id="cut", input="a", output="b", duration=1)])
        for sp in ("spec1", "spec2"):
            g.call("addNeed", actorId=sp, needId="rest", level=100)
            g.call("enrollActor", actorId=sp, home="yard")
            g.call("openOrder", orderId=f"o-{sp}", actorId=sp, subjectId=f"s-{sp}", quantity=1, condition="a",
                   procedureId="prep", version=1, final="b", destination="yard", authority="dispatch", deadline=20)
            g.call("reportFacility", actorId=sp, siteId="yard", source="dispatch", revision=1, tick=0,
                   access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        for sp in ("spec1", "spec2"):
            tok = g.call("autonomyStatus", actorId=sp)["actor"]["step"]["token"]
            g.call("respondAutonomy", actorId=sp, token=tok, success=True,
                   work=dict(orderId=f"o-{sp}", subjectId=f"s-{sp}", quantity=1, siteId="yard",
                             source="dispatch", condition="b"))
            assert g.call("recordSkillGain", eventId=f"g-{sp}", tick=1, actorId=sp,
                          skillDomain="building", sourceKind="procedure", receiptId=f"o-{sp}/{tok}", baseGain=30)["applied"]
        g.call("advanceAutonomy", until=2, budget=10, batch=2)
        for sp in ("spec1", "spec2"):
            tok_del = g.call("autonomyStatus", actorId=sp)["actor"]["step"]["token"]
            g.call("respondAutonomy", actorId=sp, token=tok_del, success=True,
                   work=dict(orderId=f"o-{sp}", subjectId=f"s-{sp}", quantity=1, siteId="yard",
                             source="dispatch", condition="b"))
        g.call("advanceAutonomy", until=3, budget=10, batch=3)

        # Cycle check on createCrewProject:
        denied(g, "createCrewProject", eventId="cp-cyc", tick=3, projectId="bad", coordinatorId="coord", title="Cycle",
               stages=[
                   dict(stageId="s1", skillDomain="building", minSkillLevel=0, site="yard", dependsOn=["s2"]),
                   dict(stageId="s2", skillDomain="building", minSkillLevel=0, site="yard", dependsOn=["s1"]),
               ])

        # Acyclic multi-stage DAG: prep -> (roof || fin) -> finish (depends on fin):
        assert g.call("createCrewProject", eventId="cp-1", tick=3, projectId="bridge", coordinatorId="coord", title="Bridge",
                      stages=[
                          dict(stageId="prep", skillDomain="building", minSkillLevel=20, site="yard",
                               materials=[dict(good="timber", requiredUnits=5)]),
                          dict(stageId="fin", skillDomain="building", minSkillLevel=20, site="yard",
                               materials=[dict(good="stone", requiredUnits=4)], dependsOn=["prep"]),
                          dict(stageId="roof", skillDomain="building", minSkillLevel=20, site="yard",
                               materials=[dict(good="iron", requiredUnits=3)], dependsOn=["prep"]),
                          dict(stageId="finish", skillDomain="building", minSkillLevel=20, site="yard",
                               materials=[], dependsOn=["fin"]),
                      ])["applied"]

        # Unskilled actor rejected; stage cannot complete before pooled materials or dependencies:
        denied(g, "assignCrewMember", eventId="as-low", tick=3, projectId="bridge", stageId="prep", actorId="lowbie", assignedBy="coord")
        assert g.call("assignCrewMember", eventId="as-prep", tick=3, projectId="bridge", stageId="prep", actorId="spec1", assignedBy="coord")["applied"]
        assert g.call("assignCrewMember", eventId="as-fin", tick=3, projectId="bridge", stageId="fin", actorId="spec1", assignedBy="coord")["applied"]
        assert g.call("assignCrewMember", eventId="as-roof", tick=3, projectId="bridge", stageId="roof", actorId="spec2", assignedBy="coord")["applied"]
        assert g.call("assignCrewMember", eventId="as-end", tick=3, projectId="bridge", stageId="finish", actorId="spec2", assignedBy="coord")["applied"]

        g.call("trade", eventId="lot-tim", kind="stock", actorId="coord", tick=3, site="yard", good="timber", units=5)
        g.call("trade", eventId="lot-stn", kind="stock", actorId="sup_mig", tick=3, site="yard", good="stone", units=4)
        g.call("trade", eventId="lot-irn", kind="stock", actorId="coord", tick=3, site="yard", good="iron", units=3)

        assert g.call("commitCrewPool", eventId="cm-t1", tick=3, projectId="bridge", stageId="prep",
                      contributorId="coord", lotId="lot-tim", good="timber", units=2, site="yard")["applied"]
        # Incomplete materials block stage completion; over-commit blocked:
        denied(g, "completeCrewStage", eventId="done-short", tick=3, projectId="bridge", stageId="prep", actorId="spec1")
        denied(g, "commitCrewPool", eventId="cm-over", tick=3, projectId="bridge", stageId="prep",
               contributorId="coord", lotId="lot-tim", good="timber", units=4, site="yard")
        assert g.call("commitCrewPool", eventId="cm-t2", tick=3, projectId="bridge", stageId="prep",
                      contributorId="coord", lotId="lot-tim", good="timber", units=3, site="yard")["applied"]
        # Original lot completely transferred into pool (cannot double-sell or double-commit!):
        denied(g, "trade", eventId="dsell", kind="offer", actorId="coord", tick=3, reference="lot-tim", units=1, price=5)

        assert g.call("commitCrewPool", eventId="cm-st", tick=3, projectId="bridge", stageId="fin",
                      contributorId="sup_mig", lotId="lot-stn", good="stone", units=4, site="yard")["applied"]
        assert g.call("commitCrewPool", eventId="cm-ir", tick=3, projectId="bridge", stageId="roof",
                      contributorId="coord", lotId="lot-irn", good="iron", units=3, site="yard")["applied"]
        # Contributor sup_mig migrates cleanly without losing escrowed pool!
        g.call("recordLifecycle", eventId="lc-cm-mig", tick=3, actorId="sup_mig", kind="migrate")

        # Stage finish blocked until prep completes!
        denied(g, "completeCrewStage", eventId="done-roof-early", tick=3, projectId="bridge", stageId="roof", actorId="spec2")
        assert g.call("completeCrewStage", eventId="done-prep", tick=3, projectId="bridge", stageId="prep", actorId="spec1")["applied"]
        # Same-tick shift conflict on spec1 for fin at tick=3!
        denied(g, "completeCrewStage", eventId="done-fin-dup", tick=3, projectId="bridge", stageId="fin", actorId="spec1")

        # Pause fin for spec1 absence -> finish shows blockedBy="fin", while parallel roof still completes!
        g.call("advanceAutonomy", until=4, budget=10, batch=4)
        assert g.call("manageCrewProject", eventId="abs-1", tick=4, projectId="bridge", kind="absence",
                      stageId="fin", actorId="spec1", reason="ill")["applied"]
        pv = g.call("crewProjectStatus", projectId="bridge")["projects"][0]
        stages = {s["stageId"]: s for s in pv["stages"]}
        assert stages["fin"]["status"] == "paused" and stages["finish"]["blockedBy"] == "fin"
        assert g.call("completeCrewStage", eventId="done-roof", tick=4, projectId="bridge", stageId="roof", actorId="spec2")["applied"]

        # Recover fin by reassigning spec2 -> pooled stone:4 stays intact and completes without duplication!
        assert g.call("assignCrewMember", eventId="reas-fin", tick=4, projectId="bridge", stageId="fin",
                      actorId="spec2", assignedBy="coord")["applied"]
        # Advance to tick 5 (spec2 used tick=4 for roof) -> complete fin and finish!
        g.call("advanceAutonomy", until=5, budget=10, batch=5)
        assert g.call("completeCrewStage", eventId="done-fin", tick=5, projectId="bridge", stageId="fin", actorId="spec2")["applied"]
        g.call("advanceAutonomy", until=6, budget=10, batch=6)
        assert g.call("completeCrewStage", eventId="done-finish", tick=6, projectId="bridge", stageId="finish", actorId="spec2")["applied"]
        assert g.call("crewProjectStatus", projectId="bridge")["projects"][0]["status"] == "completed"

        # Second project: refund one commit + cancel project with departed contributor refund to surviving recipient!
        assert g.call("createCrewProject", eventId="cp-can", tick=6, projectId="can-proj", coordinatorId="coord", title="Cancel",
                      stages=[dict(stageId="s1", skillDomain="building", minSkillLevel=0, site="yard",
                                   materials=[dict(good="brick", requiredUnits=10)])])["applied"]
        g.call("trade", eventId="lot-br1", kind="stock", actorId="coord", tick=6, site="yard", good="brick", units=4)
        g.call("trade", eventId="lot-br2", kind="stock", actorId="contrib2", tick=6, site="yard", good="brick", units=6)
        assert g.call("commitCrewPool", eventId="cm-br1", tick=6, projectId="can-proj", stageId="s1",
                      contributorId="coord", lotId="lot-br1", good="brick", units=4, site="yard")["applied"]
        assert g.call("commitCrewPool", eventId="cm-br2", tick=6, projectId="can-proj", stageId="s1",
                      contributorId="contrib2", lotId="lot-br2", good="brick", units=6, site="yard")["applied"]
        assert g.call("manageCrewProject", eventId="ref-br1", tick=6, projectId="can-proj", kind="refund",
                      commitId="cm-br1")["applied"]
        # Re-refunding same commit rejected!
        denied(g, "manageCrewProject", eventId="ref-br1-dup", tick=6, projectId="can-proj", kind="refund", commitId="cm-br1")
        # Retire/migrate not blocking contrib2 -> migrate contrib2, then cancel project refunding br2 to coord!
        g.call("recordLifecycle", eventId="lc-c2-m", tick=6, actorId="contrib2", kind="migrate")
        assert g.call("manageCrewProject", eventId="can-all", tick=6, projectId="can-proj", kind="cancel",
                      actorId="coord", recipientId="coord")["applied"]
        lots_after = {l["id"]: l for l in g.call("tradeStatus")["lots"]}
        assert lots_after["ref-br1"]["units"] == 4 and lots_after["ref-br1"]["owner"] == "coord"
        assert lots_after["can-all/ref/0"]["units"] == 6 and lots_after["can-all/ref/0"]["owner"] == "coord"
        g.call("save")

    _, rest = slot.read_bytes().split(b"\n", 1)
    with GameConnection(cfg, slot, expected_sha256=hashlib.sha256(rest[32:]).hexdigest()) as g:
        assert g.call("crewProjectStatus", projectId="bridge")["projects"][0]["status"] == "completed"
        assert g.call("crewProjectStatus", projectId="can-proj")["projects"][0]["status"] == "cancelled"


def test_retire_without_social_and_tamper_vectors(root: Path, dotnet: str, GameConnection) -> None:
    # 1. Host retireActor same tick without social + parked guard + clock alignment:
    rt_cfg, rt_slot = _cfg(
        root, "skills-retire",
        ["identity", "behavior", "skills"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(rt_cfg, rt_slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="camp", targets=[], neighbors=[])])
        g.call("defineProcedure", id="p", version=1, operations=[dict(id="op", input="a", output="b", duration=1)])
        g.call("bindActor", actorId="h1", hostKey="h1", kind="person")
        g.call("addNeed", actorId="h1", needId="rest", level=100)
        g.call("enrollActor", actorId="h1", home="camp")
        g.call("openOrder", orderId="o-h1", actorId="h1", subjectId="s-h1", quantity=1, condition="a",
               procedureId="p", version=1, final="b", destination="camp", authority="d", deadline=10)
        g.call("reportFacility", actorId="h1", siteId="camp", source="d", revision=1, tick=0, access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        tok = g.call("autonomyStatus", actorId="h1")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="h1", token=tok, success=True,
               work=dict(orderId="o-h1", subjectId="s-h1", quantity=1, siteId="camp", source="d", condition="b"))
        assert g.call("recordSkillGain", eventId="sk-h1", tick=1, actorId="h1", skillDomain="craft",
                      sourceKind="procedure", receiptId=f"o-h1/{tok}", baseGain=20)["applied"]
        # Return delivered item step first? Order has 1 op so returnOrder retires custody at tick=1!
        g.call("advanceAutonomy", until=2, budget=10, batch=2)
        tok2 = g.call("autonomyStatus", actorId="h1")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="h1", token=tok2, success=True,
               work=dict(orderId="o-h1", subjectId="s-h1", quantity=1, siteId="camp", source="d", condition="b"))
        assert g.call("recordSkillGain", eventId="sk-h2", tick=2, actorId="h1", skillDomain="craft",
                      sourceKind="procedure", receiptId=f"o-h1/{tok2}", baseGain=20)["applied"]
        # Park skills -> retireActor blocked while stored skills events exist; unpark -> same-tick retire succeeds & reopens!
        g.call("configure", version=1, world="skills-retire", enable=["identity", "behavior"],
               provides=["actorIds", "opportunities", "actionOutcomes"])
        denied(g, "retireActor", world="skills-retire", eventId="ret-blk", actorId="h1",
               identityRevision=1, revision=0, tick=2, reason="done")
        g.call("configure", version=1, world="skills-retire", enable=["identity", "behavior", "skills"],
               provides=["actorIds", "opportunities", "actionOutcomes"])
        assert g.call("retireActor", world="skills-retire", eventId="ret-ok", actorId="h1",
                      identityRevision=1, revision=0, tick=2, reason="done")["applied"]
        g.call("save")

    _, rt_rest = rt_slot.read_bytes().split(b"\n", 1)
    with GameConnection(rt_cfg, rt_slot, expected_sha256=hashlib.sha256(rt_rest[32:]).hexdigest()) as g:
        assert g.call("skillStatus", actorId="h1")["skills"][0]["level"] == 40
        denied(g, "recordSkillGain", eventId="sk-postret", tick=2, actorId="h1",
               skillDomain="craft", sourceKind="procedure", receiptId=f"o-h1/{tok}")

    # 2. Tamper checks across active and parked configs:
    t_cfg, t_slot = _cfg(
        root, "skills-tamper",
        ["identity", "economy", "social", "institutions", "workday", "commerce", "skills"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(t_cfg, t_slot) as g:
        for a in ("m", "app", "emp"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("bindActor", actorId="w1", hostKey="w1", kind="person", capabilities=["paidWork"])
        g.call("openAccount", account="w1", currency="coin", amount=100)
        g.call("setupWorkday",
               residents=[dict(actor="w1", home="f", account="w1")],
               routes=[dict(id="r1", source="f", destination="s", good="ore", employer="emp",
                            targetStock=4, batch=2, productionTicks=1, travelTicks=1, wage=5)])
        g.call("advanceWorkday", targetTick=2, maxSteps=32)
        assert g.call("recordSkillGain", eventId="g-w1", tick=2, actorId="w1", skillDomain="mining",
                      sourceKind="workday", receiptId="w1/1", baseGain=20)["applied"]
        assert g.call("startApprenticeship", eventId="a-s", tick=2, contractId="c1", masterId="m",
                      apprenticeId="app", skillDomain="mining", site="f", targetShifts=2, tuitionPerShift=10)["applied"]
        assert g.call("completeApprenticeshipShift", eventId="a-sh", tick=2, contractId="c1", site="f", baseGain=20)["applied"]
        assert g.call("createCrewProject", eventId="cr-p", tick=2, projectId="p1", coordinatorId="m", title="Mine",
                      stages=[dict(stageId="st1", skillDomain="mining", minSkillLevel=0, site="f",
                                   materials=[dict(good="wood", requiredUnits=3)])])["applied"]
        g.call("trade", eventId="lot-w", kind="stock", actorId="m", tick=2, site="f", good="wood", units=3)
        assert g.call("commitCrewPool", eventId="cm-w", tick=2, projectId="p1", stageId="st1",
                      contributorId="m", lotId="lot-w", good="wood", units=3, site="f")["applied"]
        g.call("save")

    _, t_rest = t_slot.read_bytes().split(b"\n", 1)
    base = json.loads(t_rest[32:])
    p_cfg, _ = _cfg(
        root, "skills-tamper",
        ["identity", "economy", "social", "institutions", "workday", "commerce"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )

    def check_tamper(label: str, mutator) -> None:
        obj = json.loads(json.dumps(base))
        mutator(obj)
        raw, sha = _seal_plain(obj)
        p = root / f"tamper-{label}.sim"
        p.write_bytes(raw)
        _rejected_open(root, dotnet, t_cfg, p, sha, f"active/{label}")
        _rejected_open(root, dotnet, p_cfg, p, sha, f"parked/{label}")

    check_tamper("level-oob", lambda o: o["skills"]["skills"][0].__setitem__("level", 1500))
    check_tamper("level-mismatch", lambda o: o["skills"]["skills"][0].__setitem__("level", 99))
    check_tamper("fake-wd-receipt", lambda o: o["skills"]["events"][0]["gain"].__setitem__("receiptId", "w1/99"))
    check_tamper("orphan-app-pay", lambda o: o["economy"]["transfers"].append(
        {"eventId": "forged-ap", "from": "app", "to": "m", "amount": 5, "port": "apprenticeship"}))
    check_tamper("orphan-crew-trade", lambda o: o["commerce"]["events"].append(
        {"input": {"eventId": "forged-cr", "kind": "crewCommit", "actorId": "m", "tick": 2,
                   "reference": "lot-w", "other": "st1", "site": "f", "good": "wood", "units": 1, "tool": "p1"}}))
    check_tamper("overlap-workday", lambda o: o["skills"]["events"].append({
        "assignCrew": {"eventId": "bad-wd", "tick": 2, "projectId": "p1", "stageId": "st1",
                       "actorId": "w1", "assignedBy": "m"},
        "socialCount": len((o.get("social") or {}).get("events") or []),
        "lifecycleCount": len((o.get("lifecycle") or {}).get("events") or []),
    }))

    # Missing dependency state on skills + workday/institution yields InvalidDataException (no NullReferenceException):
    check_tamper("missing-econ-for-wd", lambda o: o.__setitem__("economy", None))
    # Also test institution present + social null:
    inst_cfg, inst_slot = _cfg(
        root, "skills-dep-inst",
        ["identity", "economy", "social", "institutions", "skills"],
        ["actorIds", "accountIds", "openingBalances"],
    )
    with GameConnection(inst_cfg, inst_slot) as g:
        for a in ("ldr", "m1", "m2"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("recordSocial", eventId="f-i", actorId="ldr", tick=0, kind="found", subject="g")
        g.call("recordSocial", eventId="j1-i", actorId="m1", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="j2-i", actorId="m2", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="s1-i", actorId="m1", tick=0, kind="support", subject="g", other="ldr")
        g.call("recordSocial", eventId="s2-i", actorId="m2", tick=0, kind="support", subject="g", other="ldr")
        g.call("govern", eventId="c-i", group="g", actorId="ldr", kind="charter", account="trs", site="h", tick=0)
        g.call("startApprenticeship", eventId="ap-i", tick=0, contractId="c-i", masterId="ldr", apprenticeId="m1",
               skillDomain="craft", site="h", targetShifts=1)
        g.call("save")
    _, ir = inst_slot.read_bytes().split(b"\n", 1)
    inst_obj = json.loads(ir[32:])
    inst_obj["social"] = None
    iraw, isha = _seal_plain(inst_obj)
    ip = root / "tamper-missing-soc-inst.sim"
    ip.write_bytes(iraw)
    _rejected_open(root, dotnet, inst_cfg, ip, isha, "missing-social-for-inst")


def test_hardening_parked_overlap_refund_and_deliver(root: Path, dotnet: str, GameConnection) -> None:
    # 1. Procedure operation literally named "deliver" survives save/reopen cleanly + restore tamper vectors:
    d_cfg, d_slot = _cfg(
        root, "skills-deliver-op",
        ["identity", "behavior", "skills"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(d_cfg, d_slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="bench", targets=[], neighbors=[])])
        g.call("defineProcedure", id="custom_del", version=1,
               operations=[dict(id="deliver", input="a", output="b", duration=1)])
        g.call("bindActor", actorId="w1", hostKey="w1", kind="person")
        g.call("addNeed", actorId="w1", needId="rest", level=100)
        g.call("enrollActor", actorId="w1", home="bench")
        g.call("openOrder", orderId="o-del", actorId="w1", subjectId="s-del", quantity=1, condition="a",
               procedureId="custom_del", version=1, final="b", destination="bench", authority="dispatch", deadline=10)
        g.call("reportFacility", actorId="w1", siteId="bench", source="dispatch", revision=1, tick=0,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        tok = g.call("autonomyStatus", actorId="w1")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="w1", token=tok, success=True,
               work=dict(orderId="o-del", subjectId="s-del", quantity=1, siteId="bench", source="dispatch", condition="b"))
        assert g.call("recordSkillGain", eventId="sk-del-op", tick=1, actorId="w1", skillDomain="craft",
                      sourceKind="procedure", receiptId=f"o-del/{tok}", baseGain=30)["applied"]
        g.call("advanceAutonomy", until=2, budget=10, batch=2)
        tok2 = g.call("autonomyStatus", actorId="w1")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="w1", token=tok2, success=True,
               work=dict(orderId="o-del", subjectId="s-del", quantity=1, siteId="bench", source="dispatch", condition="b"))
        g.call("save")

    _, d_rest = d_slot.read_bytes().split(b"\n", 1)
    with GameConnection(d_cfg, d_slot, expected_sha256=hashlib.sha256(d_rest[32:]).hexdigest()) as g:
        st = g.call("skillStatus", actorId="w1", asOfTick=2)["skills"][0]
        assert st["level"] == 30 and st["completions"] == 1

    # 2. Live Autonomy + Cooperation (Goals=None) SkillsShift deferral, Step!=None rejection, and restore tamper checks:
    c_cfg, c_slot = _cfg(
        root, "skills-coop-sim",
        ["identity", "economy", "social", "institutions", "cooperation", "behavior", "skills"],
        ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
    )
    with GameConnection(c_cfg, c_slot) as g:
        for a in ("lead", "req", "w_auto", "d2", "d3", "app"):
            caps = ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("supplyTarget", targetId="t1", resourceId="r", units=1, revision=1)
        g.call("defineAction", actionId="act", version=1, resourceId="r", units=1, duration=3, cost=1,
               effects=[dict(needId="rest", delta=20)])
        g.call("setupAutonomy", execution="sim", sites=[dict(siteId="hub", targets=["t1"], neighbors=[])])
        # lead reserves the sole t1 unit at tick=0 under budget=1, leaving req needing cooperation and w_auto queued:
        g.call("addNeed", actorId="lead", needId="rest", level=10)
        g.call("addNeed", actorId="req", needId="rest", level=20)
        g.call("addNeed", actorId="w_auto", needId="rest", level=95)
        g.call("addNeed", actorId="d2", needId="rest", level=95)
        g.call("addNeed", actorId="d3", needId="rest", level=95)
        g.call("enrollActor", actorId="lead", home="hub", threshold=90, importance=200)
        g.call("enrollActor", actorId="req", home="hub", threshold=90, importance=100)
        g.call("enrollActor", actorId="w_auto", home="hub", threshold=90, importance=0)
        g.call("enrollActor", actorId="d2", home="hub", threshold=90, importance=0)
        g.call("enrollActor", actorId="d3", home="hub", threshold=90, importance=0)
        g.call("setCooperation", actorId="req", needId="rest", revision=1, initiative=80,
               trustFloor=0, maxContribution=5, reserve=5, fee=0, maxShare=0)
        g.call("setCooperation", actorId="w_auto", needId="rest", revision=1, initiative=0,
               trustFloor=0, maxContribution=0, reserve=5, fee=2, maxShare=10)
        g.call("setCooperation", actorId="d2", needId="rest", revision=1, initiative=40,
               trustFloor=0, maxContribution=5, reserve=5, fee=0, maxShare=0)
        g.call("setCooperation", actorId="d3", needId="rest", revision=1, initiative=20,
               trustFloor=0, maxContribution=5, reserve=5, fee=0, maxShare=0)
        g.call("advanceAutonomy", until=0, budget=1, batch=1)
        # lead now has an active Step (Step != None, Goals == None) -> skills shift blocked for lead!
        g.call("startApprenticeship", eventId="ap-lead", tick=0, contractId="c-lead", masterId="lead",
               apprenticeId="app", skillDomain="craft", site="hub", targetShifts=2)
        denied(g, "completeApprenticeshipShift", eventId="sh-lead-blk", tick=0, contractId="c-lead", site="hub")
        # w_auto completes skills shift at tick=0 before Autonomy processes w_auto:
        assert g.call("startApprenticeship", eventId="ap-wa", tick=0, contractId="c-wa", masterId="w_auto",
                      apprenticeId="app", skillDomain="craft", site="hub", targetShifts=2, tuitionPerShift=5)["applied"]
        assert g.call("completeApprenticeshipShift", eventId="sh-wa", tick=0, contractId="c-wa", site="hub")["applied"]
        # Second batch at tick=0: req organizes Cooperation (FreeAt skips w_auto) and Think defers w_auto -> otherWork!
        g.call("advanceAutonomy", until=0, budget=10, batch=2)
        wa = g.call("autonomyStatus", actorId="w_auto")["actor"]
        assert wa.get("step") is None and wa["choice"]["reason"] == "otherWork"
        g.call("save")

    _, c_rest = c_slot.read_bytes().split(b"\n", 1)
    with GameConnection(c_cfg, c_slot, expected_sha256=hashlib.sha256(c_rest[32:]).hexdigest()) as g:
        assert g.call("apprenticeshipStatus", contractId="c-wa")["contracts"][0]["completedShifts"] == 1

    # Tamper restore checks: strip w_auto's busyAt OR inject an active Step at shift tick == behavior.tick:
    c_base = json.loads(c_rest[32:])
    c_no_busy = json.loads(json.dumps(c_base))
    for m in c_no_busy["behavior"]["autonomy"]["minds"]:
        if m["profile"]["actorId"] == "w_auto":
            m.pop("busyAt", None)
    raw1, sha1 = _seal_plain(c_no_busy)
    p1 = root / "tamper-missing-busy.sim"
    p1.write_bytes(raw1)
    _rejected_open(root, dotnet, c_cfg, p1, sha1, "missing-busy-at")

    c_with_step = json.loads(json.dumps(c_base))
    for m in c_with_step["behavior"]["autonomy"]["minds"]:
        if m["profile"]["actorId"] == "w_auto":
            m["step"] = {"token": "0" * 64, "purpose": "act", "destination": "hub", "dueTick": 4}
    raw2, sha2 = _seal_plain(c_with_step)
    p2 = root / "tamper-active-step.sim"
    p2.write_bytes(raw2)
    _rejected_open(root, dotnet, c_cfg, p2, sha2, "active-step-on-shift")

    # 3. Same-session active->parked Configure, ProductionShift, TrackWorkCompletions, and unpark while parking economy:
    h_cfg, h_slot = _cfg(
        root, "skills-host-park",
        ["identity", "economy", "commerce", "social", "institutions", "behavior", "skills"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(h_cfg, h_slot) as g:
        for a in ("m1", "app", "prod", "obs"):
            caps = ["witness", "paidWork"] if a == "app" else ["witness"]
            g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=caps)
            g.call("openAccount", account=a, currency="coin", amount=100)
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="hub", targets=[], neighbors=[])])
        g.call("defineProcedure", id="work", version=1, operations=[dict(id="op", input="in", output="out", duration=1)])
        for a in ("m1", "prod", "obs"):
            g.call("addNeed", actorId=a, needId="rest", level=100)
            g.call("enrollActor", actorId=a, home="hub")
        # ProductionShift (trade kind="produce") blocks skills shift at tick=0:
        g.call("trade", eventId="lot-raw", kind="stock", actorId="prod", tick=0, site="hub", good="raw", units=2)
        g.call("trade", eventId="tr-prod", kind="produce", actorId="prod", tick=0, reference="lot-raw", good="out", units=1)
        g.call("startApprenticeship", eventId="ap-pr", tick=0, contractId="c-pr", masterId="prod", apprenticeId="app",
               skillDomain="smithing", site="hub", targetShifts=2)
        denied(g, "completeApprenticeshipShift", eventId="sh-pr-blk", tick=0, contractId="c-pr", site="hub")

        # Social/institution volunteer + paid shift on m1 at tick=0, then advance to tick=1:
        g.call("recordSocial", eventId="fg", actorId="m1", tick=0, kind="found", subject="g")
        g.call("recordSocial", eventId="jp", actorId="prod", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="ja", actorId="obs", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="sp", actorId="prod", tick=0, kind="support", subject="g", other="m1")
        g.call("recordSocial", eventId="sa", actorId="obs", tick=0, kind="support", subject="g", other="m1")
        g.call("govern", eventId="cg", group="g", actorId="m1", kind="charter", account="trs", site="hub", tick=0)
        g.call("govern", eventId="ctg", group="g", actorId="m1", kind="contribute", amount=20, tick=0)
        g.call("govern", eventId="vg", group="g", actorId="m1", kind="volunteer", tick=0)
        g.call("advanceAutonomy", until=1, budget=10, batch=1)
        assert g.call("startApprenticeship", eventId="ap-m1", tick=1, contractId="c-m1", masterId="m1", apprenticeId="app",
                      skillDomain="smithing", site="hub", targetShifts=2, tuitionPerShift=5)["applied"]
        assert g.call("completeApprenticeshipShift", eventId="sh-m1", tick=1, contractId="c-m1", site="hub")["applied"]

        # Park skills mid-session while skills was active (image.Skills is null!):
        g.call("configure", version=1, world="skills-host-park",
               enable=["identity", "economy", "commerce", "social", "institutions", "workday", "behavior"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"])
        # ParkedSkillsBusy still blocks institution serve on m1 at tick=1:
        denied(g, "govern", eventId="srv-park-blk", group="g", actorId="m1", kind="serve",
               other="m1", reference="prod", site="hub", service="aid", amount=1, tick=1)
        # ParkedSkillsActors still blocks setupWorkday for non-behavior apprentice app:
        denied(g, "setupWorkday",
               residents=[dict(actor="app", home="hub", account="app")],
               routes=[dict(id="r1", source="hub", destination="shop", good="raw", employer="m1",
                            targetStock=4, batch=2, productionTicks=1, travelTicks=1, wage=5)])
        # Clock check still blocks enrolling fresh behavior? No, complete a procedure op while skills is parked -> TrackWorkCompletions!
        g.call("openOrder", orderId="o-park", actorId="obs", subjectId="s-park", quantity=1, condition="in",
               procedureId="work", version=1, final="out", destination="hub", authority="dispatch", deadline=10)
        g.call("reportFacility", actorId="obs", siteId="hub", source="dispatch", revision=1, tick=1,
               access=True, accepting=True, tools=[])
        g.call("advanceAutonomy", until=2, budget=10, batch=2)
        tok_p = g.call("autonomyStatus", actorId="obs")["actor"]["step"]["token"]
        g.call("respondAutonomy", actorId="obs", token=tok_p, success=True,
               work=dict(orderId="o-park", subjectId="s-park", quantity=1, siteId="hub", source="dispatch", condition="out"))
        g.call("save")

    # Reopen with skills parked and dependencies live, then unpark skills while parking commerce:
    p_reopen_cfg, _ = _cfg(
        root, "skills-host-park",
        ["identity", "economy", "commerce", "social", "institutions", "behavior"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"],
    )
    _, h_rest = h_slot.read_bytes().split(b"\n", 1)
    with GameConnection(p_reopen_cfg, h_slot, expected_sha256=hashlib.sha256(h_rest[32:]).hexdigest()) as g:
        g.call("configure", version=1, world="skills-host-park",
               enable=["identity", "economy", "social", "institutions", "behavior", "skills"],
               provides=["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"])
        # TrackWorkCompletions preserved during parked session -> recordSkillGain succeeds now!
        assert g.call("recordSkillGain", eventId="sk-after-park", tick=2, actorId="obs", skillDomain="smithing",
                      sourceKind="procedure", receiptId=f"o-park/{tok_p}", baseGain=25)["applied"]

    # Unpark skills while simultaneously parking economy (repro Finding 2 without treasury conflict):
    u_cfg_live, u_slot = _cfg(
        root, "skills-unpark-dep",
        ["identity", "economy", "skills"],
        ["actorIds", "accountIds", "openingBalances"],
    )
    with GameConnection(u_cfg_live, u_slot) as g:
        for a in ("um", "ua"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=100)
        assert g.call("startApprenticeship", eventId="u-ap", tick=0, contractId="uc1", masterId="um",
                      apprenticeId="ua", skillDomain="craft", site="hub", targetShifts=2, tuitionPerShift=10)["applied"]
        assert g.call("completeApprenticeshipShift", eventId="u-sh", tick=0, contractId="uc1", site="hub")["applied"]
        g.call("save")
    u_cfg_park, _ = _cfg(
        root, "skills-unpark-dep",
        ["identity", "economy"],
        ["actorIds", "accountIds", "openingBalances"],
    )
    _, u_rest = u_slot.read_bytes().split(b"\n", 1)
    with GameConnection(u_cfg_park, u_slot, expected_sha256=hashlib.sha256(u_rest[32:]).hexdigest()) as g:
        g.call("configure", version=1, world="skills-unpark-dep",
               enable=["identity", "skills"],
               provides=["actorIds"])
        assert g.call("apprenticeshipStatus", contractId="uc1")["contracts"][0]["completedShifts"] == 1

    # 4. Manual chooseAction "pending" blocks skills shifts live & on restore:
    m_cfg, m_slot = _cfg(
        root, "skills-manual",
        ["identity", "behavior", "skills"],
        ["actorIds", "opportunities", "actionOutcomes"],
    )
    with GameConnection(m_cfg, m_slot) as g:
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="r", capacity=10)
        g.call("supplyTarget", targetId="t1", resourceId="r", units=5, revision=1)
        g.call("defineAction", actionId="act", version=1, resourceId="r", units=1, duration=1, cost=1,
               effects=[dict(needId="rest", delta=20)])
        for a in ("man", "app"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
        g.call("addNeed", actorId="man", needId="rest", level=10)
        g.call("startApprenticeship", eventId="ap-man", tick=0, contractId="c-man", masterId="man", apprenticeId="app",
               skillDomain="craft", site="hub", targetShifts=2)
        choice = g.call("chooseAction", actorId="man", turn=1, tick=0, opportunities=[dict(targetId="t1")])
        assert choice["state"] == "pending"
        denied(g, "completeApprenticeshipShift", eventId="sh-man-blk", tick=0, contractId="c-man", site="hub")
        g.call("save")

    _, m_rest = m_slot.read_bytes().split(b"\n", 1)
    m_bad = json.loads(m_rest[32:])
    m_bad["skills"]["events"].append({
        "apprenticeShift": {"eventId": "forged-sh", "tick": 0, "contractId": "c-man", "site": "hub", "baseGain": 20},
        "socialCount": 0, "lifecycleCount": 0,
    })
    m_raw, m_sha = _seal_plain(m_bad)
    mp = root / "tamper-manual-pending.sim"
    mp.write_bytes(m_raw)
    _rejected_open(root, dotnet, m_cfg, mp, m_sha, "manual-pending-shift")

    with GameConnection(m_cfg, m_slot, expected_sha256=hashlib.sha256(m_rest[32:]).hexdigest()) as g:
        g.call("resolveAction", actorId="man", intentId=choice["intent"]["intentId"],
               tick=choice["intent"]["dueTick"], success=True)
        assert g.call("completeApprenticeshipShift", eventId="sh-man-ok", tick=1, contractId="c-man", site="hub")["applied"]

    # 5. Crew refund recipientId/caller authority & active coordinator departure guard (including settleEstate live & parked):
    cs_cfg, cs_slot = _cfg(
        root, "skills-crew-sec",
        ["identity", "economy", "commerce", "social", "institutions", "skills"],
        ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
    )
    with GameConnection(cs_cfg, cs_slot) as g:
        for a in ("coord", "contrib", "attacker", "heir"):
            g.call("bindActor", actorId=a, hostKey=a, kind="person")
            g.call("openAccount", account=a, currency="coin", amount=50)
            g.call("recordLifecycle", eventId=f"arr-{a}", tick=0, actorId=a, kind="arrive")
        g.call("openAccount", account="trs", currency="coin", amount=0)
        g.call("recordSocial", eventId="fg-cs", actorId="coord", tick=0, kind="found", subject="g")
        g.call("recordSocial", eventId="jc-cs", actorId="contrib", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="jh-cs", actorId="heir", tick=0, kind="join", subject="g")
        g.call("recordSocial", eventId="sc-cs", actorId="contrib", tick=0, kind="support", subject="g", other="coord")
        g.call("recordSocial", eventId="sh-cs", actorId="heir", tick=0, kind="support", subject="g", other="coord")
        g.call("govern", eventId="ch-cs", group="g", actorId="coord", kind="charter", account="trs", site="yard", tick=0)
        assert g.call("govern", eventId="dep-cs", group="g", actorId="coord", kind="dependent", other="heir", tick=0)["applied"]
        assert g.call("govern", eventId="nom-cs", group="g", actorId="coord", kind="nominate", other="heir", tick=0)["applied"]
        assert g.call("govern", eventId="mat-cs", group="g", actorId="coord", kind="mature", other="heir", tick=0)["applied"]
        assert g.call("govern", eventId="acc-cs", group="g", actorId="heir", kind="acceptEstate",
                      other="coord", reference="nom-cs", tick=0)["applied"]

        assert g.call("createCrewProject", eventId="cp-sec", tick=0, projectId="p-sec", coordinatorId="coord", title="Sec",
                      stages=[dict(stageId="s1", skillDomain="building", minSkillLevel=0, site="yard",
                                   materials=[dict(good="stone", requiredUnits=4)])])["applied"]
        g.call("trade", eventId="lot-s", kind="stock", actorId="contrib", tick=0, site="yard", good="stone", units=4)
        assert g.call("commitCrewPool", eventId="cm-s", tick=0, projectId="p-sec", stageId="s1",
                      contributorId="contrib", lotId="lot-s", good="stone", units=4, site="yard")["applied"]
        denied(g, "manageCrewProject", eventId="ref-divert", tick=0, projectId="p-sec", kind="refund",
               commitId="cm-s", recipientId="attacker")
        denied(g, "manageCrewProject", eventId="ref-unauth", tick=0, projectId="p-sec", kind="refund",
               commitId="cm-s", actorId="attacker")
        denied(g, "recordSocial", eventId="ex-coord", actorId="coord", tick=0, kind="exit")
        denied(g, "recordLifecycle", eventId="mig-coord", tick=0, actorId="coord", kind="migrate")
        denied(g, "recordLifecycle", eventId="dead-coord", tick=0, actorId="coord", kind="death")
        assert "Conflicting" in denied(g, "govern", eventId="est-live-blk", group="g", actorId="coord", kind="settleEstate",
               other="heir", reference="nom-cs", amount=50, tick=0)
        # Park skills mid-session -> settleEstate must STILL remain blocked by parkedSkillsCoordinators!
        g.call("configure", version=1, world="skills-crew-sec",
               enable=["identity", "economy", "commerce", "social", "institutions"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"])
        assert "Conflicting" in denied(g, "govern", eventId="est-park-blk", group="g", actorId="coord", kind="settleEstate",
               other="heir", reference="nom-cs", amount=50, tick=0)
        g.call("configure", version=1, world="skills-crew-sec",
               enable=["identity", "economy", "commerce", "social", "institutions", "skills"],
               provides=["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"])
        g.call("save")

    # Tampered checkpoint with departed active project coordinator must be rejected on restore:
    _, cs_rest = cs_slot.read_bytes().split(b"\n", 1)
    cs_bad = json.loads(cs_rest[32:])
    cs_bad["lifecycle"]["events"].append({"eventId": "bad-mig-coord", "tick": 0, "actorId": "coord", "kind": "migrate"})
    cs_raw, cs_sha = _seal_plain(cs_bad)
    csp = root / "tamper-departed-coord.sim"
    csp.write_bytes(cs_raw)
    _rejected_open(root, dotnet, cs_cfg, csp, cs_sha, "departed-coordinator")

    with GameConnection(cs_cfg, cs_slot, expected_sha256=hashlib.sha256(cs_rest[32:]).hexdigest()) as g:
        assert g.call("manageCrewProject", eventId="can-sec", tick=0, projectId="p-sec", kind="cancel",
                      actorId="coord")["applied"]
        assert g.call("govern", eventId="est-after-can", group="g", actorId="coord", kind="settleEstate",
                      other="heir", reference="nom-cs", amount=50, tick=0)["applied"]
        assert g.call("createCrewProject", eventId="cp-m2", tick=0, projectId="p-m2", coordinatorId="attacker", title="M2",
                      stages=[dict(stageId="s1", skillDomain="building", minSkillLevel=0, site="yard")])["applied"]
        assert g.call("manageCrewProject", eventId="can-m2", tick=0, projectId="p-m2", kind="cancel",
                      actorId="attacker")["applied"]
        assert g.call("recordLifecycle", eventId="mig-coord-ok", tick=0, actorId="attacker", kind="migrate")["applied"]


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
        test_workday_procedure_receipts_and_rust_br2(root, GameConnection)
        test_apprenticeships_conflicts_and_custody(root, GameConnection)
        test_crew_projects_dag_pooling_and_recovery(root, GameConnection)
        test_retire_without_social_and_tamper_vectors(root, args.dotnet, GameConnection)
        test_hardening_parked_overlap_refund_and_deliver(root, args.dotnet, GameConnection)
        test_talent_starting_and_configurable_rust(root, args.dotnet, GameConnection)
    print("PASS skills: verified-work mastery/rust, talent/starting/floors, apprenticeships, crew DAG pooling/recovery, br2, and tamper checks")


def test_talent_starting_and_configurable_rust(root: Path, dotnet: str, GameConnection) -> None:
    for enc in (None, "br2"):
        tag = enc or "plain"
        cfg, slot = _cfg(
            root, f"skills-profile-{tag}",
            ["identity", "economy", "commerce", "skills"],
            ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
            encoding=enc,
            compaction={"retainObservations": 8, "retainTransfers": 8, "retainUses": 8} if enc == "br2" else None,
        )
        with GameConnection(cfg, slot) as g:
            for a in ("vet", "fast", "slow", "coord"):
                g.call("bindActor", actorId=a, hostKey=a, kind="person")
            # Starting level w/ source + talent scaling across apprenticeship shifts + piecewise rust floors:
            assert g.call("setSkillRustPolicy", eventId="rp-1", tick=0, skillDomain="smithing",
                          graceTicks=5, ticksPerDecay=2, floorMode="milestones", milestones=[100, 300, 700])["applied"]
            assert g.call("setStartingSkill", eventId="ss-vet", tick=0, actorId="vet",
                          skillDomain="smithing", level=750, source="guild-master")["applied"]
            # Cannot claim starting skill twice:
            denied(g, "setStartingSkill", eventId="ss-vet-2", tick=0, actorId="vet",
                   skillDomain="smithing", level=800, source="second")

            assert g.call("setSkillTalent", eventId="tl-fast", tick=0, actorId="fast",
                          skillDomain="smithing", talentBps=20_000, source="prodigy")["applied"]
            assert g.call("setSkillTalent", eventId="tl-slow", tick=0, actorId="slow",
                          skillDomain="smithing", talentBps=5_000, source="cautious")["applied"]

            assert g.call("startApprenticeship", eventId="ap-f", tick=0, contractId="c-f",
                          masterId="vet", apprenticeId="fast", skillDomain="smithing", site="forge",
                          targetShifts=4, minMasterLevel=700)["applied"]
            assert g.call("startApprenticeship", eventId="ap-s", tick=0, contractId="c-s",
                          masterId="vet", apprenticeId="slow", skillDomain="smithing", site="forge",
                          targetShifts=4, minMasterLevel=700)["applied"]
            assert g.call("completeApprenticeshipShift", eventId="sh-f1", tick=1, contractId="c-f",
                          site="forge", baseGain=20)["applied"]
            assert g.call("completeApprenticeshipShift", eventId="sh-s1", tick=2, contractId="c-s",
                          site="forge", baseGain=20)["applied"]

            st = g.call("skillStatus", skillDomain="smithing", asOfTick=200)
            by_actor = {row["actorId"]: row for row in st["skills"]}
            assert by_actor["vet"]["level"] == 700 and by_actor["vet"]["floorLevel"] == 700
            assert by_actor["vet"]["startingLevel"] == 750 and by_actor["vet"]["startingSource"] == "guild-master"
            # fast gained floor( (20 + (11500-10000)/40=37 => 57) * 2.0 ) = 100? 57*2=114 -> above 100 milestone -> floor 100!
            assert by_actor["fast"]["level"] == 100 and by_actor["fast"]["floorLevel"] == 100 and by_actor["fast"]["talentBps"] == 20_000
            assert by_actor["slow"]["level"] == 0 and by_actor["slow"]["talentBps"] == 5_000
            assert st["rustPolicies"][0]["milestones"] == [100, 300, 700]
            g.call("save")

        if enc is None:
            _, rest = slot.read_bytes().split(b"\n", 1)
            bad = json.loads(rest[32:])
            bad["skills"]["rustPolicies"][0]["floorMode"] = "fixed"
            bad["skills"]["rustPolicies"][0]["floorLevel"] = 300
            bad["skills"]["rustPolicies"][0].pop("milestones", None)
            bad_raw, bad_sha = _seal_plain(bad)
            bad_slot = root / "tamper-rust-policy.sim"
            bad_slot.write_bytes(bad_raw)
            _rejected_open(root, dotnet, cfg, bad_slot, bad_sha, "tampered-rust-policy")

        with GameConnection(cfg, slot) as g2:
            st2 = g2.call("skillStatus", skillDomain="smithing", asOfTick=200)
            by2 = {row["actorId"]: row for row in st2["skills"]}
            assert by2["vet"]["level"] == 700 and by2["fast"]["level"] == 100 and by2["vet"]["startingSource"] == "guild-master"


if __name__ == "__main__":
    main()
