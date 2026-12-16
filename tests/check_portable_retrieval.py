"""Offline package-level retrieval contract. Use only disposable synthetic checkpoints."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied
from check_gossip_contests_packets import _save


def world(root, label, *, encoding=None, modules=None):
    cfg = root / (label + ".json")
    data = dict(version=1, world=label, enable=modules or [
        "identity", "memory", "retrieval", "behavior", "deliberation", "chronicle"],
        provides=["actorIds", "witnesses", "opportunities", "actionOutcomes"])
    if encoding:
        data["checkpointEncoding"] = encoding
    cfg.write_text(json.dumps(data), encoding="utf8")
    return cfg, cfg.with_suffix(".sim")


def setup(g, *, host=False):
    for who in ("writer", "peer", "guest", "successor"):
        g.call("bindActor", actorId=who, hostKey=who, kind="agent", capabilities=["witness"])
    g.call("defineNeed", needId="focus", capacity=100, decay=0)
    g.call("defineResource", resourceId="supply", capacity=50)
    g.call("defineAction", actionId="carry", version=1, resourceId="supply", units=1,
           duration=1, effects=[dict(needId="focus", delta=1)])
    g.call("supplyTarget", targetId="bench-78", resourceId="supply", units=32, revision=1)
    g.call("setupAutonomy", sites=[dict(siteId="home", neighbors=[], targets=["bench-78"])],
           **({"execution": "host"} if host else {}))
    for who in ("writer", "peer"):
        g.call("addNeed", actorId=who, needId="focus", level=50)
    g.call("enrollActor", actorId="writer", home="home")
    if host:
        return
    g.call("setCommitment", actorId="writer", goalId="promise-21", authority="peer", revision=1,
           actionId="carry", targetId="bench-78", start=1, end=30, importance=99)


def learn(g, key, text, **opts):
    data = dict(recordId=key, domain="quest", basis="canon", source="journal", tick=0,
                text=text, knownTo=["writer"])
    return g.call("learn", **(data | opts))


def decision(g, **opts):
    return g.call("prepareDecision", **(dict(actorId="writer", tick=0) | opts))


def dialogue(g, question, **opts):
    return g.call("compileContext", **(dict(actorId="writer", asOfTick=0, question=question) | opts))


def ids(packet):
    return [e["id"] for e in packet.get("visibleEvidence", packet.get("evidence", []))]


def unified(root, client):
    cfg, slot = world(root, "decision")
    with client(cfg, slot) as g:
        setup(g)
        learn(g, "owed", "I promised to carry medicine.", tick=0)
        g.call("advanceAutonomy", batch=1, until=1, budget=128)
        for i in range(14):
            learn(g, f"news{i}", f"Cloud formation {i}", tick=1)
        q = "Who promised to carry medicine?"
        focus = decision(g, tick=1)
        spoken = dialogue(g, q, asOfTick=1)
        print("buried promise", ids(focus), ids(spoken), flush=True)
        assert ids(spoken) == ["owed"] and ids(focus)[:1] == ["owed"], focus
        assert ids(decision(g, tick=1, question=q)) == ids(spoken)
        assert not ids(decision(g, tick=1, question="amphibians"))
        assert not ids(decision(g, tick=1, maxEvidence=0))
        assert not ids(decision(g, tick=1, domains=["lore"]))
        assert decision(g, tick=1, question=q)["legalMoves"] == focus["legalMoves"]
        learn(g, "private", "scarlet", discloseTo=["peer"])
        learn(g, "both", "scarlet shared", discloseTo=["peer", "guest"])
        learn(g, "expired", "scarlet expired", untilTick=1)
        pair = dict(listenerId="peer")
        group = dict(listenerId="peer", additionalListeners=["guest"])
        assert set(ids(decision(g, tick=1, question="scarlet", **pair))) == {"private", "both"}
        assert ids(decision(g, tick=1, question="scarlet", **group)) == ["both"]
        assert ids(dialogue(g, "scarlet", asOfTick=1, **group)) == ["both"]
        denied(g, "prepareDecision", actorId="writer", tick=1, additionalListeners=["ghost"])
        denied(g, "prepareDecision", actorId="writer", tick=1, domains=["quest", "quest"])
        learn(g, "huge", "ocean " * 500)
        assert not ids(decision(g, tick=1, question="ocean", maxBytes=512))
        stale = decision(g, tick=1, actorId="peer")
        assert stale["legalMoves"]
        g.call("reconcileTarget", targetId="bench-78", world="decision", units=1, revision=1,
               tick=1, source="host", reason="empty")
        denied(g, "resolveDecision", packetId=stale["packetId"], response='{"choice":1}')
    print("PASS unified focus, opt-out, bounded audience and stale menu")


def episode(root, client):
    cfg, slot = world(root, "episode", encoding="br2")
    audience = dict(listenerId="writer", episodeId="accepted")
    with client(cfg, slot) as g:
        setup(g)
        learn(g, "accepted", "unrelated host card", domain="event")
        def event(key, *parents, witnesses=("writer",)):
            g.call("recordChronicle", entryId=key, kind=key, tick=0, salience=50,
                   summary="material " + key, witnesses=list(witnesses), causeIds=list(parents))
        event("shortage", witnesses=["writer", "peer"])
        event("requested", "shortage")
        event("accepted", "requested", witnesses=["writer", "peer"])
        event("unrelated")
        assert ids(decision(g, **audience)) == ["accepted", "requested", "shortage"]
        assert not ids(dialogue(g, "material", episodeId="missing"))
        assert not ids(dialogue(g, "material", episodeId="accepted", listenerId="guest"))
        assert ids(dialogue(g, "material", episodeId="accepted", listenerId="peer")) == ["accepted"]
        assert not ids(dialogue(g, "material", episodeId="accepted", listenerId="peer",
                                additionalListeners=["guest"]))
        assert not ids(decision(g, **audience, domains=["quest"]))
        assert not ids(decision(g, listenerId="writer", episodeId="delivered"))
        before = _save(g)
    rewind = root / "before.sim"
    rewind.write_bytes(slot.read_bytes())
    with client(cfg, slot, expected_sha256=before) as g:
        assert ids(decision(g, **audience)) == ["accepted", "requested", "shortage"]
        event("delivered", "accepted")
        packet = dialogue(g, "material", episodeId="delivered", listenerId="writer")
        assert ids(packet) == ["delivered", "accepted", "requested", "shortage"]
        assert [e.get("causeOf") for e in packet["evidence"]] == [None, "delivered", "accepted", "requested"]
        assert all(e["chronicleId"] == e["id"] for e in packet["evidence"])
        assert ids(decision(g, **audience)) == ["accepted", "requested", "shortage"]
        assert not ids(decision(g, actorId="peer", listenerId="peer", episodeId="delivered"))
    with client(cfg, rewind, expected_sha256=before) as g:
        assert not ids(decision(g, listenerId="writer", episodeId="delivered"))
        assert ids(decision(g, **audience)) == ["accepted", "requested", "shortage"]
    cfg, slot = world(root, "noepisode", modules=["identity", "memory", "retrieval"])
    with client(cfg, slot) as g:
        g.call("bindActor", actorId="writer", hostKey="writer", kind="agent", capabilities=["witness"])
        denied(g, "compileContext", actorId="writer", asOfTick=0, question="material", episodeId="missing")
    print("PASS exact episode, missing cause, hidden path, actual outcome, separate process and rewind")


def practice(root, client):
    cfg, slot = world(root, "guidance")
    scope = dict(actionId="carry", institutionId="north")
    other = dict(scope, institutionId="south")
    with client(cfg, slot) as g:
        setup(g)
        original = decision(g)["legalMoves"]
        learn(g, "old", "cargo was unrestricted", domain="rules", practice=scope, untilTick=1)
        learn(g, "north", "cargo needs a writ", domain="rules", practice=scope,
              links=[dict(domain="rules", id="south")])
        learn(g, "south", "cargo needs no writ", domain="rules", practice=other)
        learn(g, "task", "cargo weighs one unit", domain="skill", practice=dict(actionId="weigh", institutionId="north"))
        learn(g, "peer", "cargo needs no writ", source="peer", domain="rules", basis="reported",
              practice=scope, discloseTo=["peer"])
        assert not ids(dialogue(g, "cargo"))
        assert ids(dialogue(g, "cargo", practice=scope, asOfTick=1, linkDepth=2,
                            anchors=[dict(domain="rules", id="south")])) == ["north"]
        assert ids(dialogue(g, "cargo", practice=other)) == ["south"]
        assert not ids(dialogue(g, "cargo", practice=dict(actionId="carry")))
        assert not ids(decision(g, actorId="peer", practice=scope))
        assert set(ids(decision(g, practice=scope))) == {"old", "north"}
        assert decision(g, practice=scope)["legalMoves"] == original
        denied(g, "prepareDecision", actorId="writer", tick=0, practice={})
        denied(g, "prepareDecision", actorId="writer", tick=0, practice=scope, episodeId="wrong")
        sha = _save(g)
    with client(cfg, slot, expected_sha256=sha) as g:
        options = g.call("prepareReply", query=dict(actorId="writer", listenerId="peer",
                         question="cargo", practice=scope, asOfTick=1), presentation="sourced")["options"]
        assert {o["account"]["basis"] for o in options} == {"canon", "reported"}, options
        assert all(o["account"]["practice"] == scope for o in options)
        assert decision(g, practice=scope)["legalMoves"] == original
    print("PASS institutional scope, explicit authority boundary, conflict, expiry and restore")


def legacy(root, client):
    cfg, slot = world(root, "legacy")
    scope = dict(actionId="carry", institutionId="north")
    first = dict(lessonId="middle", teacherId="writer", learnerId="peer", tick=0,
                 **{"from": dict(domain="rules", id="source")})
    second = dict(lessonId="after", teacherId="peer", learnerId="successor", tick=0,
                  **{"from": dict(domain="rules", id="middle")})
    with client(cfg, slot) as g:
        setup(g, host=True)
        learn(g, "source", "catalogue the cargo", domain="rules", practice=scope,
              discloseTo=["peer", "successor"], untilTick=8)
        g.call("addNeed", actorId="successor", needId="focus", level=50)
        before = decision(g, actorId="successor")["legalMoves"]
        assert g.call("teach", **first)["applied"]
        assert g.call("retireActor", world="legacy", actorId="writer", identityRevision=1, revision=0,
                      tick=0, eventId="retired", reason="retired")["applied"]
        denied(g, "teach", **(first | dict(lessonId="retiredLesson")))
        assert not g.call("teach", **first)["applied"]
        assert g.call("teach", **second)["applied"]
        assert decision(g, actorId="successor")["legalMoves"] == before
        denied(g, "teach", **(second | dict(lessonId="leak", learnerId="guest")))
        denied(g, "learn", recordId="counterfeit", domain="skill", source="peer", text="copied",
               knownTo=["guest"], tick=0, basis="reported", lessonDepth=2)
        sha = _save(g)
    with client(cfg, slot, expected_sha256=sha) as g:
        assert not g.call("teach", **second)["applied"]
        q = dict(actorId="successor", listenerId="successor", practice=scope)
        evidence = decision(g, **q)["visibleEvidence"]
        assert len(evidence) == 1, evidence
        e = evidence[0]
        assert (e["originId"], e["source"], e["lessonDepth"], e["basis"]) == ("source", "peer", 2, "reported")
        assert not ids(dialogue(g, "catalogue", **q, asOfTick=8))
        assert not ids(dialogue(g, "catalogue", **(q | dict(listenerId="guest"))))
        assert not ids(dialogue(g, "catalogue", **(q | dict(actorId="guest"))))
        assert not ids(dialogue(g, "catalogue", actorId="successor", listenerId="successor"))
        learn(g, "dispute", "do not catalogue cargo", domain="rules", source="guest",
              knownTo=["successor"], practice=scope, basis="reported")
        assert set(ids(dialogue(g, "catalogue", **q))) == {"after", "dispute"}
    print("PASS two teaching hops, teacher retired, report and restriction retained, no skill authorization")


def main():
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        unified(root, GameConnection)
        episode(root, GameConnection)
        practice(root, GameConnection)
        legacy(root, GameConnection)


if __name__ == "__main__":
    main()
