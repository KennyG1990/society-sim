"""Activity inclinations across work choices, offers, and diagnostics (#191)."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, base, step
from check_procedures import receipt, accept
from check_social import denied


def verify_modules(dotnet):
    from client import CLI

    raw = subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["inclination"]["version"] == 1
    assert info["capabilities"]["passiveChange"]["version"] == 1
    assert info["capabilities"]["behavior"]["version"] == 1
    assert info["capabilities"]["preference"]["version"] == 1
    beh = next(m for m in info["modules"] if m["id"] == "behavior")
    assert beh["inclinationVersion"] == 1
    assert beh["inclinationRolloverVersion"] == 1
    assert info["capabilities"]["inclinationRollover"] == {"module": "behavior", "version": 1}
    assert info["capabilities"]["delayedOutcome"] == {"module": "behavior", "version": 1}
    for op in ("setInclination", "recordFamilyExperience", "inclinationStatus", "reportActionOutcome"):
        assert op in beh["operations"]


def verify_late_results(root, client):
    """#312: a launched attack that is later lost must lower that choice, over JSON and across a reopened save."""
    cfg = root / "late.json"
    cfg.write_text(json.dumps({"version": 1, "world": "late-cli", "provides": ["actorIds", "opportunities", "actionOutcomes"],
                               "enable": ["identity", "behavior"], "checkpointEncoding": "br2"}))
    slot = root / "late.sim"

    def waiting(g):
        while True:
            view = g.call("autonomyStatus", actorId="cmdr")
            if view["actor"]["waiting"]:
                return view["actor"]["step"], view["tick"]
            g.call("advanceAutonomy", until=max(view["tick"], view["nextTick"]), budget=8, batch=view["batch"] + 1)

    with client(cfg, slot) as g:
        g.call("defineNeed", needId="pressure", capacity=10000, decay=0)
        for action, resource, relief in (("strike", "east", 11), ("raid", "west", 10)):
            g.call("defineResource", resourceId=resource, capacity=50)
            g.call("defineAction", actionId=action, version=1, resourceId=resource, units=1, duration=1,
                   effects=[dict(needId="pressure", delta=relief)], family=action + "s")
            g.call("supplyTarget", targetId=resource + "1", resourceId=resource, units=50, revision=1)
        g.call("setupAutonomy", execution="host", sites=[dict(siteId="hq", neighbors=[], targets=["east1", "west1"])])
        g.call("bindActor", actorId="cmdr", hostKey="cmdr", kind="person")
        g.call("addNeed", actorId="cmdr", needId="pressure", level=100)
        g.call("enrollActor", actorId="cmdr", home="hq")
        step, _ = waiting(g)
        assert step["actionId"] == "strike"
        refused = g.call("tryRespondAutonomy", actorId="cmdr", token=step["token"], success=False, outcomePending=True)
        assert not refused["accepted"] and refused["errorCode"] == "invalidReceipt"
        g.call("respondAutonomy", actorId="cmdr", token=step["token"], success=True, outcomePending=True)
        mind = g.call("autonomyStatus", actorId="cmdr")["actor"]
        assert mind["experience"] == [] and [p["token"] for p in mind["delayed"]["pending"]] == [step["token"]]
        g.call("save")
    with client(cfg, slot) as g:
        tick = g.call("autonomyStatus")["tick"]
        report = dict(actorId="cmdr", token=step["token"], tick=tick, success=False)
        denied(g, "reportActionOutcome", **(report | dict(token="0" * 64)))
        assert g.call("reportActionOutcome", **report)["applied"] is True
        assert g.call("reportActionOutcome", **report)["applied"] is False
        denied(g, "reportActionOutcome", **(report | dict(success=True)))
        assert [(e["wins"], e["losses"]) for e in g.call("autonomyStatus", actorId="cmdr")["actor"]["experience"]] == [(0, 1)]
        family = g.call("inclinationStatus", actorId="cmdr")["actors"][0]["familyExperience"]
        assert [(f["family"], f["wins"], f["losses"]) for f in family] == [("strikes", 0, 1)]
        assert waiting(g)[0]["actionId"] == "raid"


def verify_explorer_work_offers_and_preferences(root, client):
    cfg = root / "exp.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "explorer-cli",
        "provides": ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "skills", "affect", "social", "memory", "retrieval"],
    }))
    slot = root / "exp.sim"
    with client(cfg, slot) as g:
        g.call("defineNeed", needId="focus", capacity=100, decay=0)
        g.call("defineResource", resourceId="surveyTool", capacity=20)
        g.call("defineResource", resourceId="labBench", capacity=20)
        g.call("defineAction", actionId="agreeSurvey", version=1, resourceId="surveyTool", units=1, duration=1,
               effects=[dict(needId="focus", delta=20)], agreementOnly=True)
        g.call("defineAction", actionId="agreeAnalyze", version=1, resourceId="labBench", units=1, duration=1,
               effects=[dict(needId="focus", delta=20)], agreementOnly=True)
        g.call("supplyTarget", targetId="st-1", resourceId="surveyTool", units=10, revision=1)
        g.call("supplyTarget", targetId="lb-1", resourceId="labBench", units=10, revision=1)
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="base", neighbors=["ridge"], targets=["st-1", "lb-1"]),
            dict(siteId="ridge", neighbors=["base"], targets=[]),
        ])
        for who in ("exA", "exB", "partner"):
            g.call("bindActor", actorId=who, hostKey=who, kind="explorer", capabilities=["witness"])
            g.call("registerActor", actorId=who)
            g.call("addNeed", actorId=who, needId="focus", level=60)
            g.call("enrollActor", actorId=who, home="base")
            g.call("reportFacility", actorId=who, siteId="base", source="dispatch", revision=1, tick=0, access=True, accepting=True, tools=[])
            g.call("reportFacility", actorId=who, siteId="ridge", source="dispatch", revision=1, tick=0, access=True, accepting=True, tools=[])

        assert g.call("setInclination", actorId="exA", family="survey", affinity=85, revision=1, tick=0, source="host",
                      reason="field-interest", disclosable=True, discloseTo=["exB"])["applied"]
        assert g.call("setInclination", actorId="exA", family="analysis", affinity=-85, revision=1, tick=0, source="host",
                      reason="private-aversion", disclosable=False)["applied"]
        assert g.call("setInclination", actorId="exB", family="survey", affinity=-85, revision=1, tick=0, source="host")["applied"]
        assert g.call("setInclination", actorId="exB", family="analysis", affinity=85, revision=1, tick=0, source="host")["applied"]

        # Offers: exA accepts term-survey, exB counters term-analysis cleanly
        g.call("submitOffer", proposalId="pA", revision=1, actorId="exA", other="partner", authority="dispatch", expires=10,
               terms=[dict(termId="t-surv", actionId="agreeSurvey", version=1, targetId="st-1", start=0, end=10, family="survey"),
                      dict(termId="t-anal", actionId="agreeAnalyze", version=1, targetId="lb-1", start=0, end=10, family="analysis")])
        g.call("submitOffer", proposalId="pB", revision=1, actorId="exB", other="partner", authority="dispatch", expires=10,
               terms=[dict(termId="t-surv", actionId="agreeSurvey", version=1, targetId="st-1", start=0, end=10, family="survey"),
                      dict(termId="t-anal", actionId="agreeAnalyze", version=1, targetId="lb-1", start=0, end=10, family="analysis")])
        decA = g.call("considerOffer", proposalId="pA", revision=1, actorId="exA", authority="dispatch")
        decB = g.call("considerOffer", proposalId="pB", revision=1, actorId="exB", authority="dispatch")
        assert (decA["decision"], decA["termId"]) == ("accept", "t-surv")
        assert (decB["decision"], decB["termId"]) == ("counter", "t-anal")

        # Reluctant-yet-capable offer: only analysis offered to exA (-85 affinity) -> still accepts!
        g.call("submitOffer", proposalId="pRel", revision=1, actorId="exA", other="partner", authority="dispatch", expires=10,
               terms=[dict(termId="t-only", actionId="agreeAnalyze", version=1, targetId="lb-1", start=0, end=10, family="analysis")])
        decRel = g.call("considerOffer", proposalId="pRel", revision=1, actorId="exA", authority="dispatch")
        assert decRel["decision"] == "accept" and decRel["termId"] == "t-only"

        # Procedure multi-branch FindWork: exA chooses surveyOp, exB chooses analyzeOp
        g.call("defineProcedure", id="expedition", version=1, operations=[
            dict(id="surveyOp", input="raw", output="done", duration=2, family="survey"),
            dict(id="analyzeOp", input="raw", output="done", duration=2, family="analysis"),
        ])
        g.call("openOrder", orderId="oA", actorId="exA", subjectId="subA", quantity=1, condition="raw",
               procedureId="expedition", version=1, final="done", destination="base", authority="dispatch", deadline=30)
        g.call("openOrder", orderId="oB", actorId="exB", subjectId="subB", quantity=1, condition="raw",
               procedureId="expedition", version=1, final="done", destination="base", authority="dispatch", deadline=30)
        step(g, 1)
        assert actor(g, "exA")["step"]["work"]["operation"] == "surveyOp"
        assert actor(g, "exB")["step"]["work"]["operation"] == "analyzeOp"
        step(g, 2)
        op_a, rec_a = receipt(g, False, "exA")
        op_b, rec_b = receipt(g, False, "exB")
        assert accept(g, op_a, rec_a) == "processed"
        assert accept(g, op_b, rec_b) == "processed"
        step(g, 3)
        assert accept(g, *receipt(g, False, "exA")) == "delivered"
        assert accept(g, *receipt(g, False, "exB")) == "delivered"
        assert g.call("recordSkillGain", eventId="sk-exA", tick=3, actorId="exA", skillDomain="fieldwork",
                      sourceKind="procedure", receiptId=f"oA/{rec_a['token']}", baseGain=50)["applied"]
        assert g.call("recordSkillGain", eventId="sk-exB", tick=3, actorId="exB", skillDomain="fieldwork",
                      sourceKind="procedure", receiptId=f"oB/{rec_b['token']}", baseGain=50)["applied"]

        # #35 selfPreference natural spoken disclosure interop + inspectActor listener check
        pref_text = "I prefer field surveying over lab analysis."
        g.call("learn", recordId="pref-speech", domain="persona", basis="belief", source="exA", tick=3,
               knownTo=["exA"], discloseTo=["exB"], selfPreference=True, text=pref_text)
        spoke = g.call("prepareReply", presentation="spoken", query=dict(
            actorId="exA", listenerId="exB", asOfTick=3, recordId="pref-speech", matchFields=True,
            question="Why survey?"))
        assert len(spoke["options"]) == 1
        assert g.call("prepareReply", presentation="spoken", query=dict(
            actorId="exA", listenerId="partner", asOfTick=3, recordId="pref-speech", matchFields=True,
            question="Why survey?"))["options"] == []
        res_turn = g.call("resolveReply", turn=spoke["turn"], response=json.dumps({"choice": 1, "line": pref_text}))
        assert res_turn["status"] == "needs-review"
        confirmed = g.call("confirmReply", turn=spoke["turn"], response=json.dumps({"supported": True, "quote": pref_text}))
        assert confirmed["text"] == pref_text and confirmed["citation"]["kind"] == "selfPreference"

        world_diag = g.call("inspectActor", actorId="exA", view="world", asOfTick=3)
        assert len(world_diag["truth"]["needs"]) == 1
        assert world_diag["truth"]["skills"][0]["level"] > 0
        assert len(world_diag["truth"]["inclinations"]["inclinations"]) == 2
        obs_b = g.call("inspectActor", actorId="exA", view="actor", observerId="exB", asOfTick=3)
        assert [i["family"] for i in obs_b["epistemic"]["inclinations"]["inclinations"]] == ["survey"]
        assert "discloseTo" not in obs_b["epistemic"]["inclinations"]["inclinations"][0]
        assert "factors" not in obs_b["epistemic"]["inclinations"]
        obs_p = g.call("inspectActor", actorId="exA", view="actor", observerId="partner", asOfTick=3)
        assert "inclinations" not in obs_p["epistemic"]
        g.call("save")

    # Reload & test unfamiliar destination 'ridge' still picks according to saved inclination!
    with client(cfg, slot) as g:
        g.call("openOrder", orderId="oA2", actorId="exA", subjectId="subA2", quantity=1, condition="raw",
               procedureId="expedition", version=1, final="done", destination="ridge", authority="dispatch", deadline=30)
        g.call("openOrder", orderId="oB2", actorId="exB", subjectId="subB2", quantity=1, condition="raw",
               procedureId="expedition", version=1, final="done", destination="ridge", authority="dispatch", deadline=30)
        step(g, 4)
        assert actor(g, "exA")["step"]["work"]["operation"] == "surveyOp"
        assert actor(g, "exB")["step"]["work"]["operation"] == "analyzeOp"
    print("PASS explorer survey vs analysis across offers, procedures, #35 disclosure, and reload")


def verify_foraging_experience_until_and_tamper(root, client):
    cfg = root / "forage.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "foraging-plain",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
    }))
    slot = root / "forage.sim"
    with client(cfg, slot) as g:
        g.call("bindActor", actorId="orgA", hostKey="orgA", kind="forager")
        g.call("bindActor", actorId="orgB", hostKey="orgB", kind="forager")
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineResource", resourceId="canopy", capacity=20)
        g.call("defineResource", resourceId="ground", capacity=20)
        g.call("defineAction", actionId="forageCanopy", version=1, resourceId="canopy", units=1, duration=1,
               effects=[dict(needId="energy", delta=20)], family="forage-canopy")
        g.call("defineAction", actionId="forageGround", version=1, resourceId="ground", units=1, duration=1,
               effects=[dict(needId="energy", delta=20)], family="forage-ground")
        g.call("supplyTarget", targetId="c-1", resourceId="canopy", units=5, revision=1)
        g.call("supplyTarget", targetId="g-1", resourceId="ground", units=5, revision=1)
        g.call("supplyTarget", targetId="c-2", resourceId="canopy", units=5, revision=1)
        g.call("supplyTarget", targetId="g-2", resourceId="ground", units=5, revision=1)
        g.call("addNeed", actorId="orgA", needId="energy", level=50)
        g.call("addNeed", actorId="orgB", needId="energy", level=50)

        assert g.call("recordFamilyExperience", eventId="f1", actorId="orgA", family="forage-canopy", tick=0,
                      positive=True, source="witness", reason="fruit")["applied"]
        assert g.call("recordFamilyExperience", eventId="f2", actorId="orgA", family="forage-ground", tick=0,
                      positive=False, source="witness")["applied"]
        assert g.call("recordFamilyExperience", eventId="f3", actorId="orgB", family="forage-canopy", tick=0,
                      positive=False, source="witness")["applied"]
        assert g.call("recordFamilyExperience", eventId="f4", actorId="orgB", family="forage-ground", tick=0,
                      positive=True, source="witness", disclosable=True, discloseTo=["orgA"])["applied"]
        denied(g, "recordFamilyExperience", eventId="f4", actorId="orgB", family="forage-ground", tick=0,
               positive=False, source="witness")
        assert not g.call("recordFamilyExperience", eventId="f4", actorId="orgB", family="forage-ground", tick=0,
                          positive=True, source="witness", disclosable=True, discloseTo=["orgA"])["applied"]

        decA = g.call("chooseAction", actorId="orgA", turn=1, tick=0,
                      opportunities=[dict(targetId="c-1", cost=1), dict(targetId="g-1", cost=1)])
        decB = g.call("chooseAction", actorId="orgB", turn=1, tick=0,
                      opportunities=[dict(targetId="c-1", cost=1), dict(targetId="g-1", cost=1)])
        assert decA["intent"]["actionId"] == "forageCanopy" and decB["intent"]["actionId"] == "forageGround"
        g.call("resolveAction", actorId="orgA", intentId=decA["intent"]["intentId"], tick=1, success=True)
        g.call("resolveAction", actorId="orgB", intentId=decB["intent"]["intentId"], tick=1, success=True)
        g.call("save")

    # Tamper disproof with recomputed outer envelope checksum (stdlib JSON only, zero third-party deps)
    header, raw = slot.read_bytes().split(b"\n", 1)
    broken = slot.with_suffix(".broken")
    data = json.loads(raw[32:])
    data["behavior"]["inclinations"]["experience"][0]["wins"] = 42
    payload = json.dumps(data).encode()
    broken.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with client(cfg, broken, expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Tampered inclination checkpoint accepted")
    except ValueError:
        pass

    with client(cfg, slot) as g:
        decA2 = g.call("chooseAction", actorId="orgA", turn=2, tick=1,
                       opportunities=[dict(targetId="c-2", cost=1), dict(targetId="g-2", cost=1)])
        decB2 = g.call("chooseAction", actorId="orgB", turn=2, tick=1,
                       opportunities=[dict(targetId="c-2", cost=1), dict(targetId="g-2", cost=1)])
        assert decA2["intent"]["actionId"] == "forageCanopy" and decB2["intent"]["actionId"] == "forageGround"

    # Separate br2 save/reload verification (handled by runtime without requiring Python brotli module)
    br2_cfg = root / "forage-br2.json"
    br2_cfg.write_text(json.dumps({
        "version": 1,
        "world": "foraging-br2",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
        "checkpointEncoding": "br2",
    }))
    br2_slot = root / "forage-br2.sim"
    with client(br2_cfg, br2_slot) as g:
        g.call("bindActor", actorId="orgA", hostKey="orgA", kind="forager")
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineResource", resourceId="canopy", capacity=20)
        g.call("defineResource", resourceId="ground", capacity=20)
        g.call("defineAction", actionId="forageCanopy", version=1, resourceId="canopy", units=1, duration=1,
               effects=[dict(needId="energy", delta=20)], family="forage-canopy")
        g.call("defineAction", actionId="forageGround", version=1, resourceId="ground", units=1, duration=1,
               effects=[dict(needId="energy", delta=20)], family="forage-ground")
        g.call("supplyTarget", targetId="c-1", resourceId="canopy", units=5, revision=1)
        g.call("supplyTarget", targetId="g-1", resourceId="ground", units=5, revision=1)
        g.call("supplyTarget", targetId="c-2", resourceId="canopy", units=5, revision=1)
        g.call("supplyTarget", targetId="g-2", resourceId="ground", units=5, revision=1)
        g.call("addNeed", actorId="orgA", needId="energy", level=50)
        assert g.call("setInclination", actorId="orgA", family="forage-ground", affinity=90, revision=1, tick=0,
                      source="host", until=3)["applied"]
        dec = g.call("chooseAction", actorId="orgA", turn=1, tick=0,
                     opportunities=[dict(targetId="c-1", cost=1), dict(targetId="g-1", cost=1)])
        assert dec["intent"]["actionId"] == "forageGround"
        g.call("resolveAction", actorId="orgA", intentId=dec["intent"]["intentId"], tick=1, success=True)
        g.call("save")
    with client(br2_cfg, br2_slot) as g:
        dec_after = g.call("chooseAction", actorId="orgA", turn=2, tick=1,
                           opportunities=[dict(targetId="c-2", cost=1), dict(targetId="g-2", cost=1)])
        assert dec_after["intent"]["actionId"] == "forageGround"
    print("PASS foraging strategies, witnessed experiences, br2 reload, and tamper rejection")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection

        verify_modules("dotnet")
        verify_late_results(root, GameConnection)
        verify_explorer_work_offers_and_preferences(root, GameConnection)
        verify_foraging_experience_until_and_tamper(root, GameConnection)
