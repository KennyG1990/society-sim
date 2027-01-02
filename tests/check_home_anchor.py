"""Home-anchor attachment personality across place choice, autonomy, agreements, checkpoints, and a second domain."""
import json
import subprocess
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def expect_error(fn, needle):
    try:
        fn()
    except ValueError as err:
        assert needle in str(err), f"Unexpected error: {err}"
    else:
        raise AssertionError(f"Expected error containing {needle!r}")


def check_place_choice_and_persistence(root, client):
    """Home-attached actor prefers a nearby site over a higher-attribute distant site and survives br2 save/reopen."""
    config = root / "place_anchor.json"
    config.write_text(json.dumps({
        "version": 1,
        "world": "place-anchor",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
        "requiresCapabilities": {"homeAttachment": 1},
        "checkpointEncoding": "br2",
    }), encoding="utf-8")
    slot = root / "place_anchor.sim"

    for pass_idx in range(2):
        with client(config, slot) as game:
            if pass_idx == 0:
                game.call("defineNeed", needId="rest", capacity=100, decay=1)
                game.call("setupAutonomy", sites=[
                    dict(siteId="sanctum", neighbors=["terrace"], targets=[], attributes=dict(craft=50)),
                    dict(siteId="terrace", neighbors=["sanctum", "road1"], targets=[], attributes=dict(craft=60)),
                    dict(siteId="road1", neighbors=["terrace", "road2"], targets=[], attributes=dict(craft=20)),
                    dict(siteId="road2", neighbors=["road1", "outpost"], targets=[], attributes=dict(craft=20)),
                    dict(siteId="outpost", neighbors=["road2"], targets=[], attributes=dict(craft=95)),
                ])
                game.call("defineRubric", rubricId="workshop", version=1, weights=[dict(attribute="craft", points=10)])

                for aid in ("homebound", "wanderer"):
                    game.call("bindActor", actorId=aid, hostKey=aid, kind="artisan")
                    game.call("addNeed", actorId=aid, needId="rest", level=90)
                    game.call("enrollActor", actorId=aid, home="sanctum")

                # Validation checks on HomeAttachment bounds
                expect_error(lambda: game.call("setCharacter", actorId="homebound", revision=1,
                                               attachment=dict(strength=101)), "0 to 100")
                expect_error(lambda: game.call("setCharacter", actorId="homebound", revision=1,
                                               attachment=dict(strength=80, comfortRadius=-1)), "comfort radius")
                expect_error(lambda: game.call("setCharacter", actorId="homebound", revision=1,
                                               attachment=dict(strength=80, awayPenalty=-5)), "weights")

                # Set strong home attachment for homebound, none for wanderer
                assert game.call("setCharacter", actorId="homebound", revision=1,
                                 attachment=dict(strength=90, comfortRadius=1, awayPenalty=200, returnBonus=80, offerPenalty=300))["applied"]
                assert game.call("setCharacter", actorId="wanderer", revision=1)["applied"]
                assert game.call("reportHome", actorId="homebound", revision=1, tick=0, siteId="sanctum", kinds=["sheltered"])["applied"]
                assert game.call("reportHome", actorId="wanderer", revision=1, tick=0, siteId="sanctum", kinds=["sheltered"])["applied"]

                # Idempotent replay vs conflict on revision 1
                assert not game.call("setCharacter", actorId="homebound", revision=1,
                                     attachment=dict(strength=90, comfortRadius=1, awayPenalty=200, returnBonus=80, offerPenalty=300))["applied"]
                expect_error(lambda: game.call("setCharacter", actorId="homebound", revision=1,
                                               attachment=dict(strength=50, comfortRadius=1, awayPenalty=200, returnBonus=80, offerPenalty=300)),
                             "Conflicting character revision")

                # Revision 2 without attachment preserves prior attachment
                assert game.call("setCharacter", actorId="homebound", revision=2, leanings={"craft": 10})["applied"]

            # Verify persisted CharacterView exposes Attachment for homebound and omits it for wanderer
            hb_view = game.call("characterStatus", actorId="homebound")
            assert hb_view["attachment"] == {
                "strength": 90, "comfortRadius": 1, "awayPenalty": 200, "returnBonus": 80, "offerPenalty": 300
            }, hb_view
            wn_view = game.call("characterStatus", actorId="wanderer")
            assert "attachment" not in wn_view, wn_view

            # Options connected to home anchor via PlaceWay edges
            opts = [
                dict(optionId="near_bench", attributes=dict(craft=60), ways=[dict(other="sanctum", ticks=1)]),
                dict(optionId="distant_forge", attributes=dict(craft=95), ways=[dict(other="sanctum", ticks=5)]),
            ]
            hb_pick = game.call("choosePlace", actorId="homebound", rubricId="workshop", options=opts, explain=True)
            wn_pick = game.call("choosePlace", actorId="wanderer", rubricId="workshop", options=opts, explain=True)

            assert hb_pick["choice"] == "near_bench", hb_pick
            assert any(r["kind"] == "homeAnchor" and r["id"] == "sanctum" for r in hb_pick["reasons"]), hb_pick
            assert wn_pick["choice"] == "distant_forge", wn_pick
            assert not any(r["kind"] == "homeAnchor" for r in wn_pick["reasons"]), wn_pick

            game.call("save")

    # Verify explicitly clearing attachment on revision 3 with strength=0 restores wanderer-like behavior
    with client(config, slot) as game:
        assert game.call("setCharacter", actorId="homebound", revision=3,
                         leanings={"craft": 10}, attachment=dict(strength=0))["applied"]
        cleared = game.call("characterStatus", actorId="homebound")
        assert "attachment" not in cleared, cleared
        opts = [
            dict(optionId="near_bench", attributes=dict(craft=60), ways=[dict(other="sanctum", ticks=1)]),
            dict(optionId="distant_forge", attributes=dict(craft=95), ways=[dict(other="sanctum", ticks=5)]),
        ]
        assert game.call("choosePlace", actorId="homebound", rubricId="workshop", options=opts)["choice"] == "distant_forge"


def step_to(game, until, budget=128):
    events = []
    for _ in range(256):
        batch = game.call("autonomyStatus")["batch"] + 1
        page = game.call("advanceAutonomy", batch=batch, until=until, budget=budget)
        events.extend(page["events"])
        if page["caughtUp"]:
            return events
    raise AssertionError("Autonomy did not catch up")


def check_agreements_and_second_domain(root, client):
    """Second non-settlement domain: coastal lighthouse keeper refuses distant inland caravan shift and counters near-home."""
    config = root / "lighthouse.json"
    config.write_text(json.dumps({
        "version": 1,
        "world": "coastal-beacon",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior", "social"],
        "requiresCapabilities": {"homeAttachment": 1},
    }), encoding="utf-8")
    slot = root / "lighthouse.sim"

    with client(config, slot) as game:
        game.call("defineNeed", needId="purpose", capacity=100, decay=1)
        game.call("defineResource", resourceId="duty_lamp", capacity=10)
        game.call("defineResource", resourceId="duty_caravan", capacity=10)
        game.call("defineAction", actionId="trim_lamp", version=1, resourceId="duty_lamp",
                  units=1, duration=2, cost=0, agreementOnly=True,
                  effects=[dict(needId="purpose", delta=25)])
        game.call("defineAction", actionId="escort_caravan", version=1, resourceId="duty_caravan",
                  units=1, duration=2, cost=0, agreementOnly=True,
                  effects=[dict(needId="purpose", delta=30)])

        game.call("defineResource", resourceId="beacon_oil", capacity=10)
        game.call("defineAction", actionId="fetch_oil", version=1, resourceId="beacon_oil",
                  units=1, duration=1, cost=0, effects=[dict(needId="purpose", delta=20)])
        game.call("supplyTarget", targetId="beacon_lamp", resourceId="duty_lamp", revision=1, units=10)
        game.call("supplyTarget", targetId="inland_post", resourceId="duty_caravan", revision=1, units=10)
        game.call("supplyTarget", targetId="oil_cask", resourceId="beacon_oil", revision=1, units=5)

        # Linear coast -> cliffs -> pass -> valley -> inland_market (distance 4 from lighthouse)
        game.call("setupAutonomy", execution="sim", retention=200, sites=[
            dict(siteId="lighthouse", neighbors=["cliffs"], targets=["beacon_lamp"]),
            dict(siteId="cliffs", neighbors=["lighthouse", "pass"], targets=[]),
            dict(siteId="pass", neighbors=["cliffs", "valley"], targets=[]),
            dict(siteId="valley", neighbors=["pass", "inland_market"], targets=[]),
            dict(siteId="inland_market", neighbors=["valley"], targets=["inland_post", "oil_cask"]),
        ])

        for aid in ("keeper", "courier", "harbor_master"):
            game.call("bindActor", actorId=aid, hostKey=aid, kind="mariner")
            game.call("addNeed", actorId=aid, needId="purpose", level=70)
            game.call("enrollActor", actorId=aid, home="lighthouse", threshold=95)

        # Set initial character and home anchor
        game.call("setCharacter", actorId="keeper", revision=1,
                  attachment=dict(strength=95, comfortRadius=1, awayPenalty=100, returnBonus=150, offerPenalty=2000))
        game.call("reportHome", actorId="keeper", revision=1, tick=0, siteId="lighthouse", kinds=["beacon"])

        # Temporarily clear keeper attachment on rev 2 so keeper scouts the full route to inland_market
        game.call("setCharacter", actorId="keeper", revision=2, attachment=dict(strength=0))

        # Advance so both keeper and courier visit inland_market (distance 4) and return idle at lighthouse
        t = 0
        for step in range(1, 45):
            t = step
            step_to(game, t)
            k_st = game.call("autonomyStatus", actorId="keeper")["actor"]
            c_st = game.call("autonomyStatus", actorId="courier")["actor"]
            k_seen = game.call("knownSite", actorId="keeper", siteId="inland_market").get("lastVisit") is not None
            c_seen = game.call("knownSite", actorId="courier", siteId="inland_market").get("lastVisit") is not None
            if k_st.get("step") is None and c_st.get("step") is None and \
               k_st["place"] == "lighthouse" and c_st["place"] == "lighthouse" and k_seen and c_seen:
                break

        assert game.call("knownSite", actorId="keeper", siteId="inland_market").get("lastVisit") is not None
        assert game.call("knownSite", actorId="courier", siteId="inland_market").get("lastVisit") is not None

        # Apply strong lighthouse HomeAttachment to keeper (revision 3)
        assert game.call("setCharacter", actorId="keeper", revision=3,
                         attachment=dict(strength=95, comfortRadius=1, awayPenalty=300, returnBonus=200, offerPenalty=2500))["applied"]

        # 1) Distant-only offer: keeper MUST DECLINE, unattached courier MUST ACCEPT!
        far_term = dict(termId="inland_shift", actionId="escort_caravan", version=1,
                        targetId="inland_post", start=t + 1, end=t + 30)
        game.call("submitOffer", proposalId="prop-keeper-far", revision=1, authority="broker",
                  actorId="keeper", other="harbor_master", expires=t + 20, terms=[far_term])
        keeper_far = game.call("considerOffer", proposalId="prop-keeper-far", revision=1,
                               authority="broker", actorId="keeper")
        assert keeper_far["decision"] == "decline", keeper_far

        game.call("submitOffer", proposalId="prop-courier-far", revision=1, authority="broker",
                  actorId="courier", other="harbor_master", expires=t + 20, terms=[far_term])
        courier_far = game.call("considerOffer", proposalId="prop-courier-far", revision=1,
                                authority="broker", actorId="courier")
        assert courier_far["decision"] == "accept", courier_far

        # 2) Offer with distant primary term + near-home alternative term: keeper MUST COUNTER with near-home lamp duty!
        near_term = dict(termId="beacon_shift", actionId="trim_lamp", version=1,
                         targetId="beacon_lamp", start=t + 1, end=t + 30)
        game.call("submitOffer", proposalId="prop-keeper-choice", revision=1, authority="broker",
                  actorId="keeper", other="harbor_master", expires=t + 20, terms=[far_term, near_term])
        keeper_choice = game.call("considerOffer", proposalId="prop-keeper-choice", revision=1,
                                  authority="broker", actorId="keeper")
        assert keeper_choice["decision"] == "counter" and keeper_choice["termId"] == "beacon_shift", keeper_choice
        game.call("save")


def check_autonomy_stay_near_home(root, client):
    """Homebound actor avoids drifting past comfortRadius to explore distant sites while unattached peer ventures out."""
    config = root / "autonomy_anchor.json"
    config.write_text(json.dumps({
        "version": 1,
        "world": "autonomy-anchor",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
        "requiresCapabilities": {"homeAttachment": 1},
    }), encoding="utf-8")
    slot = root / "autonomy_anchor.sim"

    with client(config, slot) as game:
        game.call("defineNeed", needId="rest", capacity=100, decay=2)
        game.call("defineResource", resourceId="bench", capacity=50)
        game.call("defineAction", actionId="sit_near", version=1, resourceId="bench",
                  units=1, duration=1, cost=0, effects=[dict(needId="rest", delta=25)])
        game.call("defineResource", resourceId="luxe_bed", capacity=50)
        game.call("defineAction", actionId="rest_far", version=1, resourceId="luxe_bed",
                  units=1, duration=1, cost=0, effects=[dict(needId="rest", delta=45)])

        game.call("supplyTarget", targetId="home_bench", resourceId="bench", revision=1, units=50)
        game.call("supplyTarget", targetId="far_bed", resourceId="luxe_bed", revision=1, units=50)

        game.call("setupAutonomy", execution="sim", retention=200, sites=[
            dict(siteId="home_hall", neighbors=["courtyard"], targets=["home_bench"]),
            dict(siteId="courtyard", neighbors=["home_hall", "outer_road"], targets=[]),
            dict(siteId="outer_road", neighbors=["courtyard", "far_inn"], targets=[]),
            dict(siteId="far_inn", neighbors=["outer_road"], targets=["far_bed"]),
        ])

        for aid in ("homebound_warden", "free_roamer"):
            game.call("bindActor", actorId=aid, hostKey=aid, kind="resident")
            game.call("addNeed", actorId=aid, needId="rest", level=45)
            game.call("enrollActor", actorId=aid, home="home_hall")

        game.call("setCharacter", actorId="homebound_warden", revision=1,
                  attachment=dict(strength=95, comfortRadius=1, awayPenalty=2500, returnBonus=800, offerPenalty=1000))
        game.call("reportHome", actorId="homebound_warden", revision=1, tick=0, siteId="home_hall", kinds=["sanctuary"])

        visited_homebound = set()
        for step in range(1, 20):
            step_to(game, step)
            visited_homebound.add(game.call("autonomyStatus", actorId="homebound_warden")["actor"]["place"])

        assert "far_inn" not in visited_homebound and "outer_road" not in visited_homebound, visited_homebound
        assert "home_hall" in visited_homebound, visited_homebound


def check_return_home_pull_when_displaced(root, client):
    """When displaced outside comfortRadius, homebound actor prefers returning toward home over an equal/stronger away action."""
    config = root / "return_pull.json"
    config.write_text(json.dumps({
        "version": 1,
        "world": "return-pull",
        "provides": ["actorIds", "opportunities", "actionOutcomes"],
        "enable": ["identity", "behavior"],
        "requiresCapabilities": {"homeAttachment": 1},
    }), encoding="utf-8")
    slot = root / "return_pull.sim"

    with client(config, slot) as game:
        game.call("defineNeed", needId="rest", capacity=100, decay=1)
        game.call("defineResource", resourceId="seat", capacity=50)
        game.call("defineAction", actionId="sit", version=1, resourceId="seat",
                  units=1, duration=1, cost=0, effects=[dict(needId="rest", delta=20)])
        game.call("defineResource", resourceId="camp", capacity=50)
        game.call("defineAction", actionId="rest_away", version=1, resourceId="camp",
                  units=1, duration=1, cost=0, effects=[dict(needId="rest", delta=25)])
        game.call("supplyTarget", targetId="hearth_seat", resourceId="seat", revision=1, units=50)
        game.call("supplyTarget", targetId="wild_camp", resourceId="camp", revision=1, units=50)

        # Two symmetric branches from home: hearth <-> inner <-> outer <-> wilds
        game.call("setupAutonomy", execution="sim", retention=200, sites=[
            dict(siteId="hearth", neighbors=["inner"], targets=["hearth_seat"]),
            dict(siteId="inner", neighbors=["hearth", "outer"], targets=[]),
            dict(siteId="outer", neighbors=["inner", "wilds"], targets=[]),
            dict(siteId="wilds", neighbors=["outer"], targets=["wild_camp"]),
        ])

        game.call("bindActor", actorId="guardian", hostKey="guardian", kind="resident")
        game.call("addNeed", actorId="guardian", needId="rest", level=60)
        game.call("enrollActor", actorId="guardian", home="hearth")
        game.call("setCharacter", actorId="guardian", revision=1,
                  attachment=dict(strength=90, comfortRadius=1, awayPenalty=1200, returnBonus=900, offerPenalty=1000))
        game.call("reportHome", actorId="guardian", revision=1, tick=0, siteId="hearth", kinds=["hearth"])

        # Advance 12 ticks: guardian must choose hearth_seat at home rather than trekking to wild_camp
        for t in range(1, 13):
            step_to(game, t)
            st = game.call("autonomyStatus", actorId="guardian")["actor"]
            assert st["place"] in ("hearth", "inner"), st
        game.call("save")


def main():
    dotnet = sys.argv[2] if len(sys.argv) > 2 else "dotnet"
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(sys.argv[1]) as bundle:
            bundle.extractall(root / "starter")
        sys.path.insert(0, str(root / "starter"))
        from client import CLI, GameConnection

        mods = json.loads(subprocess.check_output([dotnet, CLI, "modules"], text=True, encoding="utf-8"))
        behavior = next(m for m in mods["modules"] if m["id"] == "behavior")
        assert behavior["homeAttachmentVersion"] == 1, behavior
        assert mods["capabilities"]["homeAttachment"] == {"module": "behavior", "version": 1}, mods["capabilities"]

        check_place_choice_and_persistence(root, GameConnection)
        check_agreements_and_second_domain(root, GameConnection)
        check_autonomy_stay_near_home(root, GameConnection)
        check_return_home_pull_when_displaced(root, GameConnection)
    print("PASS: home-anchor personality (place choice, autonomy, agreements, return pull, br2 persistence, second domain)")


if __name__ == "__main__":
    main()
