"""Personality adherence, deliberate lying vs honest error, non-omniscient exposure and dialogue veracity."""
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied


def social(g, eid, who, kind, tick=0, **fields):
    data = dict(eventId=eid, tick=tick, actorId=who, kind=kind, **fields)
    assert g.call("recordSocial", **data)["applied"]
    assert not g.call("recordSocial", **data)["applied"]


def cfg(root, name, modules, extra_provides=(), encoding=None):
    path = root / (name + ".json")
    manifest = dict(
        version=1,judgment="exact",
        world=name,
        enable=["identity", "social", *modules],
        provides=["actorIds", *extra_provides],
    )
    if encoding:
        manifest["checkpointEncoding"] = encoding
    path.write_text(json.dumps(manifest))
    return path, path.with_suffix(".sim")


def bind_all(g, actors):
    for a in actors:
        g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["witness"])


def test_personality_and_caution(root):
    pair = cfg(root, "personality", [])
    with GameConnection(*pair) as g:
        bind_all(g, ["honest", "situ", "lowloy", "habit", "cautious", "friend", "rival", "target", "bystander"])
        # Default unset personality (Honesty=100) and explicit honest (Honesty=90) forbid lying.
        denied(g, "recordSocial", eventId="l0", tick=0, actorId="honest", kind="lie",
               other="friend", subject="gate", predicate="state", value="open")
        social(g, "p-honest", "honest", "personality", personality=dict(honesty=90, selfInterest=90, loyalty=10, caution=10))
        denied(g, "recordSocial", eventId="l1", tick=0, actorId="honest", kind="lie",
               other="friend", subject="gate", predicate="state", value="open")
        # Extraneous personality payload on non-personality events is rejected.
        denied(g, "recordSocial", eventId="bad-pers", tick=0, actorId="honest", kind="see",
               subject="gate", predicate="state", value="open",
               personality=dict(honesty=10, selfInterest=90, loyalty=10, caution=10))

        # Situational (Honesty=50, SelfInterest=70): refused to neutral friend without motive.
        social(g, "p-situ", "situ", "personality", personality=dict(honesty=50, selfInterest=70, loyalty=45, caution=30))
        denied(g, "recordSocial", eventId="l2", tick=0, actorId="situ", kind="lie",
               other="friend", subject="gate", predicate="state", value="open")
        # Situational with SelfInterest < Honesty and Loyalty > 40 refuses even with rivalry.
        social(g, "p-lowloy", "lowloy", "personality", personality=dict(honesty=60, selfInterest=40, loyalty=60, caution=20))
        social(g, "g-low", "lowloy", "found", subject="club")
        social(g, "g-riv", "rival", "join", subject="club")
        social(g, "c-low", "lowloy", "contest", subject="club", other="rival", private=True)
        social(g, "r-low", "lowloy", "rival", subject="club", other="rival", reference="c-low")
        social(g, "obs-low", "lowloy", "see", subject="gate", predicate="state", value="locked")
        denied(g, "recordSocial", eventId="l-low-refused", tick=0, actorId="lowloy", kind="lie",
               other="rival", subject="gate", predicate="state", value="open")
        # Lowering loyalty <= 40 permits situational lie even when SelfInterest < Honesty.
        social(g, "p-lowloy2", "lowloy", "personality", personality=dict(honesty=60, selfInterest=40, loyalty=40, caution=20))
        social(g, "l-low-ok", "lowloy", "lie", other="rival", subject="gate", predicate="state", value="open")

        # Situational motive 1: active rivalry against rival.
        social(g, "grp1", "situ", "found", subject="guild")
        social(g, "grp2", "rival", "join", subject="guild")
        social(g, "c-sr", "situ", "contest", subject="guild", other="rival", private=True)
        social(g, "r-sr", "situ", "rival", subject="guild", other="rival", reference="c-sr")
        # Situational actor cannot fabricate without prior knowledge.
        denied(g, "recordSocial", eventId="situ-fab", tick=0, actorId="situ", kind="lie",
               other="rival", subject="gate", predicate="state", value="open")
        social(g, "obs-gate", "situ", "see", subject="gate", predicate="state", value="locked", private=True)
        social(g, "lie-rival", "situ", "lie", other="rival", subject="gate", predicate="state", value="open")
        assert g.call("socialVeracity", eventId="lie-rival")["motive"] == "rivalry"

        # Situational motive 2: concealing contrary private firsthand observation even to a friend.
        social(g, "lie-conceal", "situ", "lie", other="friend", subject="gate", predicate="state", value="open")
        assert g.call("socialVeracity", eventId="lie-conceal")["motive"] == "concealment"

        # Situational motive 3: distrust (via broken promise).
        social(g, "prom-f", "friend", "promise", other="situ")
        social(g, "brk-f", "friend", "broken", other="situ", reference="prom-f")
        social(g, "obs-door", "situ", "see", subject="door", predicate="lock", value="shut")
        social(g, "lie-distrust", "situ", "lie", other="friend", subject="door", predicate="lock", value="open")
        assert g.call("socialVeracity", eventId="lie-distrust")["motive"] == "distrust"

        # Lying with the exact value known firsthand or via belief is refused.
        denied(g, "recordSocial", eventId="same-val", tick=0, actorId="situ", kind="lie",
               other="rival", subject="gate", predicate="state", value="locked")
        social(g, "bel-src", "bystander", "see", subject="bridge", predicate="status", value="intact")
        social(g, "bel-tell", "bystander", "tell", other="situ", reference="bel-src")
        denied(g, "recordSocial", eventId="same-bel", tick=0, actorId="situ", kind="lie",
               other="rival", subject="bridge", predicate="status", value="intact")

        # Habitual liar (Honesty=15): fabrication with zero prior knowledge, plus deliberateLie.
        social(g, "p-habit", "habit", "personality", personality=dict(honesty=15, selfInterest=60, loyalty=20, caution=20))
        social(g, "fab-1", "habit", "lie", other="friend", subject="vault", predicate="color", value="gold")
        v_fab = g.call("socialVeracity", eventId="fab-1")
        assert v_fab["classification"] == "fabrication" and v_fab["motive"] == "habitual"
        assert "knownValue" not in v_fab and "contradictedOrigin" not in v_fab

        # Reckless liar (Caution=20) can self-contradict to the same listener.
        social(g, "fab-2", "habit", "lie", other="friend", subject="vault", predicate="color", value="silver")

        # Cautious liar (Caution=85): avoids self-contradiction even if victim privately checked truth.
        social(g, "p-caut", "cautious", "personality", personality=dict(honesty=20, selfInterest=80, loyalty=20, caution=85))
        social(g, "c-obs", "cautious", "see", subject="well", predicate="water", value="clean", until=10)
        social(g, "c-lie1", "cautious", "lie", other="target", subject="well", predicate="water", value="dry", until=10)
        social(g, "t-obs", "target", "see", tick=1, subject="well", predicate="water", value="clean", private=True, until=10)
        denied(g, "recordSocial", eventId="c-contradict", tick=2, actorId="cautious", kind="lie",
               other="target", subject="well", predicate="water", value="poisoned")
        # Extraneous fields on expose are rejected.
        denied(g, "recordSocial", eventId="t-bad-exp", tick=2, actorId="target", kind="expose",
               other="cautious", reference="c-lie1", predicate="water")
        social(g, "t-exp", "target", "expose", tick=2, other="cautious", reference="c-lie1")
        denied(g, "recordSocial", eventId="c-repeat", tick=3, actorId="cautious", kind="lie",
               other="target", subject="other", predicate="state", value="empty")
    print("PASS personality, motives, caution non-leakage and validation guards")


def test_epistemic_exposure_and_persistence(root, encoding=None):
    pair = cfg(root, "epistemic_" + (encoding or "plain"), ["behavior"],
               extra_provides=("opportunities", "actionOutcomes"), encoding=encoding)
    with GameConnection(*pair) as g:
        bind_all(g, ["liar", "relay", "victim"])
        g.call("defineNeed", needId="n", capacity=100, decay=0)
        g.call("defineResource", resourceId="food", capacity=5)
        g.call("defineAction", actionId="eat", version=1, resourceId="food", units=1, duration=2,
               effects=[dict(needId="n", delta=80)])
        g.call("setupAutonomy", sites=[site("hub", ["east", "west"]), site("east", ["hub"], ["x"]),
                                         site("west", ["hub"], ["y"])])
        for target_id in ("x", "y"):
            g.call("supplyTarget", targetId=target_id, resourceId="food", units=2, revision=1)
        for who in ("liar", "relay", "victim"):
            g.call("addNeed", actorId=who, needId="n", level=10 if who in ("liar", "victim") else 100)
            g.call("enrollActor", actorId=who, home="hub")

        social(g, "p-liar", "liar", "personality", personality=dict(honesty=20, selfInterest=90, loyalty=10, caution=40))
        social(g, "see-east", "liar", "see", subject="east", predicate="availability", value="available", until=10)
        social(g, "lie-east", "liar", "lie", other="relay", subject="east", predicate="availability",
               value="empty", until=10)
        social(g, "tell-rv", "relay", "tell", other="victim", reference="lie-east")
        # Direct lie -> see truth -> expose at tick 0 before travel (-8 + -22 = -30 total trust, +1 greeting - 25 = -24 affinity).
        social(g, "lie-direct", "liar", "lie", tick=0, other="victim", subject="south", predicate="gate", value="shut")
        social(g, "v-south", "victim", "see", tick=0, subject="south", predicate="gate", value="open")
        social(g, "exp-direct", "victim", "expose", tick=0, other="liar", reference="lie-direct")

        # World truth & liar's firsthand knowledge stay intact; listener sees only reported claim and NO deceptions field.
        liar_view = g.call("socialStatus", actorId="liar")
        victim_view = g.call("socialStatus", actorId="victim")
        assert len(liar_view["deceptions"]) == 2 and "deceptions" not in victim_view
        assert liar_view["beliefs"][0]["value"] == "available"
        assert any(r["origin"] == "lie-east" and r["channel"] == "reported" and r["speaker"] == "relay"
                   for r in victim_view["reports"])

        v_lie = g.call("socialVeracity", eventId="lie-east")
        v_tell = g.call("socialVeracity", eventId="tell-rv")
        assert v_lie["classification"] == "deliberateLie" and v_lie["knownValue"] == "available"
        assert v_lie["claimedValue"] == "empty" and v_lie["contradictedOrigin"] == "see-east" and not v_lie["exposed"]
        assert v_tell["classification"] == "honestError" and v_tell["knownValue"] == "available"

        # Unbacked exposure refused before victim holds proof.
        denied(g, "recordSocial", eventId="no-proof", tick=0, actorId="victim", kind="expose",
               other="liar", reference="lie-east")

        # Autonomy: victim diverts to west due to the lie, while liar goes straight to east.
        step0 = g.call("advanceAutonomy", until=0, budget=10, batch=1)
        by_actor = {e["actorId"]: e["step"]["destination"] for e in step0["events"] if "step" in e}
        assert by_actor["liar"] == "east" and by_actor["victim"] == "west", by_actor

        # Victim sees truth firsthand at tick 0 -> penalizes immediate speaker relay by -8 (50 -> 42).
        social(g, "v-check", "victim", "see", subject="east", predicate="availability", value="available")
        # Innocent relay CANNOT be exposed as an intentional liar.
        denied(g, "recordSocial", eventId="wrong-target", tick=0, actorId="victim", kind="expose",
               other="relay", reference="lie-east")
        # Exposing the actual author (liar) succeeds and applies full -30 trust, -25 affinity (no double penalty).
        social(g, "exp-liar", "victim", "expose", other="liar", reference="lie-east")
        denied(g, "recordSocial", eventId="exp-twice", tick=0, actorId="victim", kind="expose",
               other="liar", reference="lie-east")

        v_rels = {r["other"]: r for r in g.call("socialStatus", actorId="victim")["relationships"]}
        assert v_rels["relay"]["trust"] == 42 and "caughtLies" not in v_rels["relay"]
        assert v_rels["liar"]["trust"] == 0 and v_rels["liar"]["affinity"] == -49 and v_rels["liar"]["caughtLies"] == 2
        assert g.call("socialVeracity", eventId="lie-east")["exposed"] is True
        g.call("save")
        expected_v = g.call("socialVeracity", eventId="lie-east")
        expected_s = g.call("socialStatus", actorId="victim")
    with GameConnection(*pair) as g:
        assert g.call("socialVeracity", eventId="lie-east") == expected_v
        assert g.call("socialStatus", actorId="victim") == expected_s
    print("PASS epistemic isolation, honestError vs deliberateLie, exposure and", encoding or "plain")


def test_departed_exposure(root):
    pair = cfg(root, "departed_liar", [])
    with GameConnection(*pair) as g:
        bind_all(g, ["departed", "victim"])
        social(g, "p-dep", "departed", "personality", personality=dict(honesty=20, selfInterest=90, loyalty=10, caution=40))
        # Truth-first -> direct lie -> expose totals -30 trust (50 -> 20).
        social(g, "v-north", "victim", "see", tick=0, subject="north", predicate="gate", value="shut")
        social(g, "lie-dep", "departed", "lie", tick=0, other="victim", subject="north", predicate="gate", value="open")
        social(g, "dep-exit", "departed", "exit", tick=0)
        social(g, "exp-dep", "victim", "expose", tick=0, other="departed", reference="lie-dep")
        g.call("save")
        expected_v = g.call("socialVeracity", eventId="lie-dep")
        expected_s = g.call("socialStatus", actorId="victim")
    with GameConnection(*pair) as g:
        assert expected_v["exposed"] is True and g.call("socialVeracity", eventId="lie-dep") == expected_v
        v_rels = {r["other"]: r for r in g.call("socialStatus", actorId="victim")["relationships"]}
        assert v_rels["departed"]["trust"] == 20 and v_rels["departed"]["caughtLies"] == 1
        assert g.call("socialStatus", actorId="victim") == expected_s
    print("PASS departed liar exposure and restore")


def test_temporal_veracity_and_withdrawals(root):
    pair = cfg(root, "temporal", [])
    with GameConnection(*pair) as g:
        bind_all(g, ["a", "b", "c", "d"])
        # Expired observation (Until=5) must not taint later sincere tell at tick 10.
        social(g, "old-obs", "c", "see", tick=0, subject="shop", predicate="stock", value="full", until=5)
        social(g, "obs-1", "a", "see", tick=1, subject="bin", predicate="state", value="empty", until=15)
        social(g, "tell-sincere", "a", "tell", tick=1, other="b", reference="obs-1")
        assert g.call("socialVeracity", eventId="tell-sincere")["classification"] == "sincere"

        # World changes at tick 2 (c sees bin=full); stale relay by a to d at tick 3 is honestError,
        # while tick-1 tell remains historically sincere!
        social(g, "obs-2", "c", "see", tick=2, subject="bin", predicate="state", value="full", until=15)
        social(g, "tell-stale", "a", "tell", tick=3, other="d", reference="obs-1")
        assert g.call("socialVeracity", eventId="tell-sincere")["classification"] == "sincere"
        v_stale = g.call("socialVeracity", eventId="tell-stale")
        assert v_stale["classification"] == "honestError" and v_stale["knownValue"] == "full"

        # Forwarding a withdrawal notice is sincere, not an honestError.
        social(g, "wd-1", "a", "withdraw", tick=4, reference="obs-1")
        social(g, "tell-wd", "a", "tell", tick=4, other="b", reference="wd-1")
        assert g.call("socialVeracity", eventId="tell-wd")["classification"] == "sincere"

        # After old-obs expired at 5, tick-10 tell of shop=empty is sincere.
        social(g, "obs-shop", "a", "see", tick=10, subject="shop", predicate="stock", value="empty", until=20)
        social(g, "tell-shop", "a", "tell", tick=10, other="b", reference="obs-shop")
        assert g.call("socialVeracity", eventId="tell-shop")["classification"] == "sincere"

        # Changing personality later preserves historical speakerHonesty on earlier events.
        social(g, "p-a1", "a", "personality", tick=11, personality=dict(honesty=25, selfInterest=80, loyalty=20, caution=30))
        social(g, "lie-hist", "a", "lie", tick=11, other="b", subject="shop", predicate="stock", value="full")
        social(g, "p-a2", "a", "personality", tick=12, personality=dict(honesty=95, selfInterest=20, loyalty=90, caution=90))
        assert g.call("socialVeracity", eventId="lie-hist")["speakerHonesty"] == 25
        assert g.call("socialVeracity", eventId="tell-shop")["speakerHonesty"] == 100
    print("PASS temporal veracity, historical speakerHonesty and withdrawal relay classification")


def test_autonomous_conversation(root):
    results = {}
    for honest_mode in (True, False):
        name = "auto_" + ("honest" if honest_mode else "liar")
        pair = cfg(root, name, ["behavior"], extra_provides=("opportunities", "actionOutcomes"))
        with GameConnection(*pair) as g:
            bind_all(g, ["speaker", "listener", "bystander"])
            g.call("defineNeed", needId="n", capacity=100, decay=0)
            g.call("defineResource", resourceId="food", capacity=5)
            g.call("defineAction", actionId="eat", version=1, resourceId="food", units=1, duration=2,
                   effects=[dict(needId="n", delta=80)])
            g.call("setupAutonomy", sites=[site("hub", ["east", "west"]), site("east", ["hub"], ["x"]),
                                             site("west", ["hub"], ["y"])])
            for tid in ("x", "y"):
                g.call("supplyTarget", targetId=tid, resourceId="food", units=2, revision=1)
            g.call("addNeed", actorId="speaker", needId="n", level=100)
            g.call("addNeed", actorId="bystander", needId="n", level=100)
            g.call("addNeed", actorId="listener", needId="n", level=10)
            social(g, "p-spk", "speaker", "personality",
                   personality=dict(honesty=90 if honest_mode else 20, selfInterest=80, loyalty=10, caution=85))
            social(g, "obs", "speaker", "see", subject="east", predicate="availability", value="available", until=10)
            for who in ("speaker", "listener", "bystander"):
                social(g, "t-" + who, who, "talk", value="on")
                g.call("enrollActor", actorId=who, home="hub")
            ev = g.call("advanceAutonomy", until=0, budget=10, batch=1)["events"]
            results[honest_mode] = next(e["step"]["destination"] for e in ev if e["actorId"] == "listener")
            # Advance across additional ticks while speaker and bystander remain co-located;
            # liar must NOT blurt out contradicting obs on tick 1+.
            g.call("advanceAutonomy", until=3, budget=30, batch=2)
            reports = g.call("socialStatus", actorId="bystander")["reports"]
            if not honest_mode:
                decs = g.call("socialStatus", actorId="speaker")["deceptions"]
                assert len(decs) == 2 and all(d["classification"] == "deliberateLie" for d in decs)
                assert [r["value"] for r in reports] == ["empty"], reports
            else:
                assert [r["value"] for r in reports if r["channel"] == "reported"] == ["available"], reports
    assert results[True] == "east" and results[False] == "west", results
    print("PASS multi-tick autonomous personality-driven lying without self-snitch:", results)


def test_dialogue_veracity_and_hallucination(root):
    pair = cfg(root, "dialogue", ["memory", "retrieval"], extra_provides=("witnesses",))
    with GameConnection(*pair) as g:
        bind_all(g, ["liar", "victim", "bystander", "honest"])
        social(g, "p-l", "liar", "personality", personality=dict(honesty=20, selfInterest=80, loyalty=20, caution=30))
        social(g, "obs-l", "liar", "see", subject="bin", predicate="availability", value="available", until=5)
        social(g, "lie-lb", "liar", "lie", other="victim", subject="bin", predicate="availability", value="empty", until=5)
        g.call("observe", eventId="obs-h", tick=0, text="The bin is stocked with grain.", witnesses=["honest"])

        # Lie option is exposed ONLY when listenerId matches the lie's recipient and before expiry.
        for other_listener in (None, "bystander", "liar"):
            q = dict(actorId="liar", asOfTick=0, question="bin availability", basis="deception")
            if other_listener is not None:
                q["listenerId"] = other_listener
            assert not g.call("prepareReply", query=q)["options"]
        assert not g.call("prepareReply", query=dict(actorId="liar", listenerId="victim", asOfTick=5,
                                                     question="bin availability", basis="deception"))["options"]

        turn = g.call("prepareReply", presentation="spoken",
                      query=dict(actorId="liar", listenerId="victim", asOfTick=0,
                                 question="What is the bin availability?", basis="deception"))
        assert len(turn["options"]) == 1 and turn["options"][0]["account"]["basis"] == "deception"
        pending = g.call("resolveReply", turn=turn["turn"],
                         response='{"choice":1,"line":"The bin is completely empty."}')
        assert pending["status"] == "needs-review"
        final = g.call("confirmReply", turn=turn["turn"],
                       response='{"supported":true,"quote":"bin availability empty"}')
        assert final["status"] == "account" and final["text"] == "The bin is completely empty."
        assert final["veracity"] == "deliberateLie"
        assert "deliberateLie" not in final["text"] and "deception" not in final["text"]

        # Once exposed, the lie no longer surfaces in prepareReply.
        social(g, "v-proof", "victim", "see", tick=1, subject="bin", predicate="availability", value="available")
        social(g, "v-exp", "victim", "expose", tick=1, other="liar", reference="lie-lb")
        assert not g.call("prepareReply", query=dict(actorId="liar", listenerId="victim", asOfTick=1,
                                                     question="bin availability", basis="deception"))["options"]

        # Confirmed truth cannot pass through sourced mode on a deception.
        social(g, "lie-src", "liar", "lie", tick=2, other="bystander", subject="gate", predicate="state", value="open", until=10)
        src_turn = g.call("prepareReply", presentation="sourced", intent="confirm",
                          query=dict(actorId="liar", listenerId="bystander", asOfTick=2,
                                     question="What is the gate state?", basis="deception"))
        assert g.call("resolveReply", turn=src_turn["turn"],
                      response='{"outcome":"confirmed","choices":[1]}')['status'] == "fallback"

        # Unsupported LLM hallucination on honest actor is rejected with rejectedHallucination.
        h_turn = g.call("prepareReply", presentation="spoken",
                        query=dict(actorId="honest", listenerId="victim", asOfTick=0,
                                   question="What is in the bin?"))
        g.call("resolveReply", turn=h_turn["turn"],
               response='{"choice":1,"line":"Aliens stole the entire bin."}')
        hall = g.call("confirmReply", turn=h_turn["turn"], response='{"supported":false,"quote":""}')
        assert hall["status"] == "unknown" and hall["reason"] == "support-rejected"
        assert hall["veracity"] == "rejectedHallucination" and hall["text"] == "I don't know."
    print("PASS dialogue veracity, expiry/exposure scoping and hallucination guard")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(tmp)
        sys.path.insert(0, tmp)
        from client import GameConnection
        from autonomy import site
        test_personality_and_caution(root)
        test_epistemic_exposure_and_persistence(root, None)
        test_epistemic_exposure_and_persistence(root, "br1")
        test_departed_exposure(root)
        test_temporal_veracity_and_withdrawals(root)
        test_autonomous_conversation(root)
        test_dialogue_veracity_and_hallucination(root)
