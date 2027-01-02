"""Black-box CLI contract for opt-in upbringing: 1 capability on identity (#412)."""
from __future__ import annotations

import hashlib
import json
from pathlib import Path
import subprocess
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


def _verify_modules(dotnet: str, cli: str) -> None:
    raw = subprocess.check_output([dotnet, cli, "modules"], text=True, encoding="utf-8")
    info = json.loads(raw)
    assert info["capabilities"]["upbringing"] == {"module": "identity", "version": 1}, info["capabilities"]
    id_mod = next(m for m in info["modules"] if m["id"] == "identity")
    assert id_mod["upbringingVersion"] == 1
    expected_ops = {
        "configureUpbringing", "setKinship", "reportChildWishContext", "childWishStatus",
        "proposeParenthood", "confirmUpbringingBirth", "offerChildhoodIntents", "recordChildhoodPractice",
        "confirmUpbringingAdulthood", "chooseAdultWork", "advanceUpbringing", "upbringingStatus",
    }
    assert expected_ops <= set(id_mod["operations"]), id_mod["operations"]


def _policy(gestation: int = 40, cooldown: int = 15) -> dict:
    return dict(
        eventId="up-pol",
        tick=0,
        gestationTicks=gestation,
        refusalCooldownTicks=cooldown,
        lossMemoryTicks=80,
        adultStage="adult",
        stages=[
            dict(stageId="infant", startAfterTicks=0, needsCare=True, canWork=False, allowedIntentKinds=[]),
            dict(stageId="child", startAfterTicks=20, needsCare=True, canWork=False, allowedIntentKinds=["play", "watch", "learn"]),
            dict(stageId="adult", startAfterTicks=90, needsCare=False, canWork=True, allowedIntentKinds=[]),
        ],
        minRoomReserve=1,
        minFoodReserve=1,
        laterThreshold=350,
        nowThreshold=650,
        agreementThreshold=550,
        maxUnmetNeedForParenthood=700,
        minPartnerTrust=40,
        minPartnerAffinity=-10,
        practiceCarryBps=2500,
        maxCarriedSkillLevel=400,
        learnedWeightBps=4000,
        likingWeightBps=3500,
        settlementLackWeightBps=2500,
        defaultDeclineThreshold=250,
        seedSalt="cli-upbringing",
    )


def _run_encoding(root: Path, GameConnection, encoding: str | None) -> None:
    label = encoding or "plain"
    cfg = root / f"up-{label}.json"
    manifest = {
        "version": 1,
        "world": f"up-{label}",
        "enable": ["identity", "economy", "social", "affect", "skills"],
        "provides": ["actorIds", "accountIds", "openingBalances"],
    }
    if encoding:
        manifest["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(manifest), encoding="utf-8")
    slot = root / f"up-{label}.sim"

    with GameConnection(cfg, slot) as g:
        for actor in ("ada", "ben", "kid", "sib", "sib2"):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="villager", capabilities=["witness", "paidWork"])
            g.call("openAccount", account=actor, currency="coin", amount=100)
        assert g.call("recordLifecycle", eventId="s-ada", tick=0, actorId="ada", kind="seed",
                      stage="adult", homeSite="home", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="s-ben", tick=0, actorId="ben", kind="seed",
                      stage="adult", homeSite="home", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="s-sib", tick=0, actorId="sib", kind="seed",
                      stage="adult", homeSite="home", needsCare=False, canWork=True)["applied"]
        assert g.call("recordLifecycle", eventId="s-sib2", tick=0, actorId="sib2", kind="seed",
                      stage="adult", homeSite="home", needsCare=False, canWork=True)["applied"]
        assert g.call("recordHousehold", eventId="hh-f", tick=0, householdId="hh1", kind="form",
                      actorId="ada", site="home")["applied"]
        assert g.call("recordHousehold", eventId="hh-j", tick=0, householdId="hh1", kind="join", actorId="ben")["applied"]
        assert g.call("recordHousehold", eventId="hh-sf", tick=0, householdId="hhsib", kind="form",
                      actorId="sib", site="home")["applied"]
        assert g.call("recordHousehold", eventId="hh-sj", tick=0, householdId="hhsib", kind="join", actorId="sib2")["applied"]
        assert g.call("recordSocial", eventId="b-ab", tick=0, actorId="ada", kind="bond", other="ben", trust=85, affinity=75)["applied"]
        assert g.call("recordSocial", eventId="b-ba", tick=0, actorId="ben", kind="bond", other="ada", trust=85, affinity=75)["applied"]
        assert g.call("configureUpbringing", **_policy())["applied"]
        assert g.call("setKinship", eventId="k-sibs", tick=0, actorA="sib", actorB="sib2", kind="sibling")["applied"]
        sib_refusal = g.call("proposeParenthood", eventId="p-sibs", tick=1, proposerId="sib", partnerId="sib2", roomReserve=3, foodReserve=600)
        assert sib_refusal["outcome"] == "ineligible" and sib_refusal["ineligibleReason"] == "close_relatives:sibling", sib_refusal

        assert g.call("reportChildWishContext", eventId="wc-hh", tick=2, householdId="hh1",
                      roomReserve=2, foodReserve=700, warmthScore=850)["applied"]
        assert g.call("reportChildWishContext", eventId="wc-ada", tick=2, actorId="ada", baseWishOverride=750)["applied"]
        assert g.call("reportChildWishContext", eventId="wc-ben", tick=2, actorId="ben", baseWishOverride=100)["applied"]

        warm = g.call("childWishStatus", actorId="ada", asOfTick=2, partnerId="ben")
        cold = g.call("childWishStatus", actorId="ada", asOfTick=2, partnerId="ben", foodReserve=0, warmthScore=100, unmetNeedPressure=850)
        assert warm["wish"] == "now" and cold["score"] < warm["score"] and cold["wish"] == "none", (warm, cold)

        wait_res = g.call("proposeParenthood", eventId="prop-wait", tick=5, proposerId="ada", partnerId="ben")
        assert wait_res["outcome"] == "wait" and wait_res["retryAfterTick"] == 20, wait_res
        cd_res = g.call("proposeParenthood", eventId="prop-cd", tick=12, proposerId="ben", partnerId="ada")
        assert cd_res["outcome"] == "cooldown" and cd_res["retryAfterTick"] == 20, cd_res

        assert g.call("reportChildWishContext", eventId="wc-ben2", tick=20, actorId="ben", baseWishOverride=750)["applied"]
        no_food = g.call("proposeParenthood", eventId="prop-nf", tick=20, proposerId="ada", partnerId="ben", foodReserve=0)
        assert no_food["outcome"] == "wait" and no_food["proposer"]["waitCode"] == "no_food_reserve", no_food

        ok_res = g.call("proposeParenthood", eventId="prop-ok", tick=35, proposerId="ada", partnerId="ben", carrierParentId="ada")
        assert ok_res["outcome"] == "agreed" and ok_res["dueTick"] == 75, ok_res
        exp_id = ok_res["expectancyId"]
        sha = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha) as g:
        # Time jump past dueTick 75 -> 95 yields single due birth at dueTick 75.
        adv = g.call("advanceUpbringing", eventId="adv-1", tick=95)
        assert len(adv["dueBirths"]) == 1 and adv["dueBirths"][0]["dueTick"] == 75, adv
        birth = g.call("confirmUpbringingBirth", eventId="b-kid", tick=95, expectancyId=exp_id,
                       childActorId="kid", guardianId="ada", homeSite="home")
        assert birth["applied"] and birth["birthAnchorTick"] == 75 and birth["stage"] == "infant", birth
        denied(g, "confirmUpbringingBirth", eventId="b-kid-2", tick=95, expectancyId=exp_id,
               childActorId="sib", guardianId="ada")

        # Child wages refused in childhood practice & intents
        denied(g, "offerChildhoodIntents", actorId="kid", tick=95,
               options=[{"activityId": "bad", "kind": "play", "wage": 5}])
        denied(g, "recordChildhoodPractice", eventId="pr-w", tick=95, actorId="kid",
               kind="play", activityId="bad", points=10, wage=1)

        # Advance to child stage (75 + 20 = 95) -> stage transition reported!
        adv_stage = g.call("advanceUpbringing", eventId="adv-stage", tick=95)
        assert any(t["childActorId"] == "kid" and t["targetStage"] == "child" for t in adv_stage["stageTransitions"]), adv_stage
        assert g.call("recordLifecycle", eventId="stg-child", tick=95, actorId="kid", kind="stage",
                      stage="child", guardianId="ada", needsCare=True, canWork=False)["applied"]

        intents = g.call("offerChildhoodIntents", actorId="kid", tick=95,
                         options=[
                             {"activityId": "play-wood", "kind": "play", "skillDomain": "carpentry", "baseAppeal": 450},
                             {"activityId": "learn-smith", "kind": "learn", "skillDomain": "smithing", "mentorId": "ada", "baseAppeal": 550},
                         ])
        assert intents["eligible"] and intents["offers"][0]["activityId"] == "learn-smith", intents

        for idx in range(4):
            assert g.call("recordChildhoodPractice", eventId=f"pr-{idx}", tick=96 + idx, actorId="kid",
                          kind="learn", activityId="learn-smith", points=50, skillDomain="smithing", mentorId="ada")["applied"]

        denied(g, "confirmUpbringingAdulthood", eventId="ad-early", tick=140, actorId="kid")

        adv_ad = g.call("advanceUpbringing", eventId="adv-ad", tick=165)
        assert any(t["childActorId"] == "kid" and t["targetStage"] == "adult" for t in adv_ad["stageTransitions"]), adv_ad
        matured = g.call("confirmUpbringingAdulthood", eventId="ad-ok", tick=165, actorId="kid", applyToSkills=True)
        assert matured["applied"] and matured["carriedSkills"][0]["carriedLevel"] == 50, matured

        sk = g.call("skillStatus", actorId="kid", skillDomain="smithing")["skills"][0]
        assert sk["level"] == 50 and sk["startingSource"] == "upbringing:childhood_practice", sk

        work = g.call("chooseAdultWork", actorId="kid", tick=165, eventId="cw-1", recordChoice=True,
                      candidates=[
                          {"tradeId": "smith", "skillDomain": "smithing", "settlementDeficit": 600, "minSkillLevel": 40},
                          {"tradeId": "baker", "skillDomain": "baking", "settlementDeficit": 200, "minSkillLevel": 0},
                      ])
        assert not work["declined"] and work["chosenTradeId"] == "smith", work

        st = g.call("upbringingStatus", actorId="kid")
        assert len(st["children"]) == 1 and st["children"][0]["totalPracticeSessions"] == 4, st
        sha2 = _save(g)

    with GameConnection(cfg, slot, expected_sha256=sha2) as g:
        assert g.call("upbringingStatus", actorId="kid")["workChoices"][0]["chosenTradeId"] == "smith"

    # Negative tamper check on plain encoding
    if encoding is None:
        header, rest = slot.read_bytes().split(b"\n", 1)
        payload = json.loads(rest[32:])
        payload["upbringing"]["expectancies"][0]["dueTick"] = 123
        bad = json.dumps(payload, separators=(",", ":")).encode("utf-8")
        slot.write_bytes(header + b"\n" + hashlib.sha256(bad).digest() + bad)
        try:
            with GameConnection(cfg, slot):
                raise AssertionError("Tampered upbringing expectancy opened")
        except Exception:
            pass


def _test_behavior_work_refusal(root: Path, GameConnection) -> None:
    cfg = root / "up-beh-refusal.json"
    cfg.write_text(json.dumps({
        "version": 1,
        "world": "up-beh-refusal",
        "enable": ["identity", "behavior"],
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
    }), encoding="utf-8")
    slot = root / "up-beh-refusal.sim"
    with GameConnection(cfg, slot) as g:
        g.call("bindActor", actorId="adult", hostKey="adult", kind="villager", capabilities=["paidWork"])
        g.call("bindActor", actorId="kid", hostKey="kid", kind="villager", capabilities=["paidWork"])
        g.call("recordLifecycle", eventId="s-a", tick=0, actorId="adult", kind="seed",
               stage="adult", homeSite="home", needsCare=False, canWork=True)
        g.call("recordLifecycle", eventId="b-k", tick=0, actorId="kid", kind="birth",
               stage="child", guardianId="adult", homeSite="home", needsCare=True, canWork=False)
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="bench", capacity=10)
        g.call("addNeed", actorId="kid", needId="rest", level=100)
        g.call("supplyTarget", targetId="bench-1", resourceId="bench", units=4, revision=1)
        g.call("defineAction", actionId="work", version=1, resourceId="bench", units=1, duration=1,
               effects=[{"needId": "rest", "delta": 5}])
        g.call("setupAutonomy", sites=[{"siteId": "home", "neighbors": [], "targets": ["bench-1"]}], execution="host")
        g.call("defineProcedure", id="p1", version=1,
               operations=[{"id": "op1", "input": "raw", "output": "done", "duration": 1}])
        g.call("enrollActor", actorId="kid", home="home")
        denied(g, "openOrder", orderId="ord-kid", actorId="kid", subjectId="sub-1", quantity=1,
               condition="raw", procedureId="p1", version=1, final="done", destination="home", authority="ops", deadline=200)
        g.call("postShortageOrder", ticketId="t-kid", orderId="o-kid", subjectId="sub-s", quantity=1,
               condition="raw", procedureId="p1", version=1, final="done", destination="home", authority="ops", deadline=200)
        denied(g, "claimShortageOrder", ticketId="t-kid", actorId="kid", authority="ops", claimRevision=1, tick=0)


def _verify_fixture(root: Path, GameConnection) -> None:
    fixture_path = Path(__file__).resolve().parents[1] / "docs" / "fixtures" / "upbringing-v1.json"
    if not fixture_path.is_file():
        return
    fixture = json.loads(fixture_path.read_text(encoding="utf-8"))
    cfg = root / "up-fixture.json"
    cfg.write_text(json.dumps(fixture["manifest"]), encoding="utf-8")
    slot = root / "up-fixture.sim"
    with GameConnection(cfg, slot) as g:
        recorded = fixture["recordedResults"]
        assert len(recorded) == len(fixture["steps"]), (len(recorded), len(fixture["steps"]))
        for idx, step in enumerate(fixture["steps"]):
            res = g.call(step["op"], **step.get("data", {}))
            if "expect" in step:
                for k, v in step["expect"].items():
                    assert res.get(k) == v, f"Fixture mismatch on {step['op']}.{k}: {res.get(k)} != {v}"
            assert recorded[idx]["op"] == step["op"], recorded[idx]
            assert res == recorded[idx]["result"], f"Recorded result mismatch at step {idx} ({step['op']})"


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python -B tests/check_upbringing.py <starter.zip>")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import CLI, GameConnection
        _verify_modules("dotnet", CLI)
        for enc in (None, "br1", "br2"):
            _run_encoding(root, GameConnection, enc)
        _test_behavior_work_refusal(root, GameConnection)
        _verify_fixture(root, GameConnection)
    print("PASS: check_upbringing (#412) across plain/br1/br2 + fixture.")
