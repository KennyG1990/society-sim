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
        prompt = g.call("prepareReply", query=dict(actorId="writer", asOfTick=0, question="why?", **audience))
        assert '"causeOf":"accepted"' in prompt["messages"][1]["content"]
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
        g.call("recordChronicle", entryId="other-receipt", kind="delivered", tick=1, salience=99,
               summary="Newer material receipt", witnesses=["writer"])
        assert ids(dialogue(g, "material", listenerId="writer", episodeId="delivered", asOfTick=1)) == [
            "delivered", "accepted", "requested", "shortage"]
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
        prompt = g.call("prepareReply", query=dict(question="catalogue", asOfTick=0, **q))
        assert '"lessonDepth":2' in prompt["messages"][1]["content"]
        assert '"originId":"source"' in prompt["messages"][1]["content"]
        assert not ids(dialogue(g, "catalogue", **q, asOfTick=8))
        assert not ids(dialogue(g, "catalogue", **(q | dict(listenerId="guest"))))
        assert not ids(dialogue(g, "catalogue", **(q | dict(actorId="guest"))))
        assert not ids(dialogue(g, "catalogue", actorId="successor", listenerId="successor"))
        learn(g, "dispute", "do not catalogue cargo", domain="rules", source="guest",
              knownTo=["successor"], practice=scope, basis="reported")
        assert set(ids(dialogue(g, "catalogue", **q))) == {"after", "dispute"}
    print("PASS two teaching hops, teacher retired, report and restriction retained, no skill authorization")


def boundaries(root, client):
    cfg, slot = world(root, "parked")
    with client(cfg, slot) as g:
        setup(g)
        scope = dict(actionId="carry")
        learn(g, "policy", "carry the parcel", practice=scope)
        learn(g, "notes", "carry supplies")
        g.call("observe", eventId="direct", tick=0, witnesses=["writer"], text="carry cases")
        g.call("recordChronicle", entryId="order-77", tick=0, kind="arrival", salience=5,
               summary="The parcel arrived", witnesses=["writer"])
        query = dict(listenerId="writer", episodeId="order-77")
        assert ids(decision(g, question="Did order-77 arrive?", **query)) == ["order-77"]
        wrong = "Did order-79 arrive?"
        d = ids(decision(g, question=wrong, **query))
        c = ids(dialogue(g, wrong, **query))
        r = g.call("prepareReply", query=dict(actorId="writer", question=wrong, asOfTick=0, **query))
        parked = json.loads(cfg.read_text(encoding="utf8"))
        parked["enable"].remove("retrieval")
        g.call("configure", **parked)
        ordinary = ids(decision(g, question="carry"))
        print("near ID decision/dialogue/options", d, c, len(r["options"]), "parked", ordinary)
        assert not d and not c and not r["options"]
        assert ordinary == ["direct"]
        denied(g, "prepareDecision", actorId="writer", tick=0, practice=scope)
        denied(g, "prepareDecision", actorId="writer", tick=0, **query)
        g.call("configure", **(json.loads(cfg.read_text(encoding="utf8")) | dict(retrievalDomains=["lore"])))
        assert not ids(decision(g, question="carry"))
        assert not ids(decision(g, practice=scope))
        assert not ids(decision(g, **query))
        g.call("configure", **json.loads(cfg.read_text(encoding="utf8")))
        assert ids(decision(g, practice=scope)) == ["policy"]
    cfg, slot = world(root, "no-memory", modules=["identity", "behavior", "deliberation"])
    with client(cfg, slot) as g:
        setup(g)
        assert not ids(decision(g, actorId="peer"))
        denied(g, "prepareDecision", actorId="peer", tick=0, practice=scope)
    print("PASS neighbor ID, parked capabilities, memory-free host and manifest allowlist")


def version_change(root, client):
    cfg, slot = world(root, "version")
    with client(cfg, slot) as g:
        setup(g)
        pending = decision(g, actorId="peer", listenerId="guest")
        g.call("bindActor", hostKey="guest", actorId="guest", kind="agent", capabilities=["witness"],
               roles=["auditor"], expectedRevision=1)
        denied(g, "resolveDecision", packetId=pending["packetId"], response='{"choice":0}')
        pending = decision(g)
        g.call("setCommitment", actorId="writer", goalId="promise-21", authority="peer", revision=2,
               actionId="carry", targetId="bench-78", start=1, end=30, importance=25)
        denied(g, "resolveDecision", packetId=pending["packetId"], response='{"choice":0}')
        packet = decision(g, actorId="peer")
        assert packet["legalMoves"]
        g.call("defineAction", actionId="carry", version=2, resourceId="supply", units=2,
               duration=1, effects=[dict(needId="focus", delta=1)])
        assert packet["legalMoves"] == decision(g, actorId="peer")["legalMoves"]
        denied(g, "resolveDecision", packetId=packet["packetId"], response='{"choice":1}')
    print("PASS same-tick changes to listener identity, commitment and action behind an unchanged menu")


def continuations(root, client):
    cfg, slot = world(root, "combined", encoding="br2", modules=[
        "identity", "memory", "retrieval", "behavior", "deliberation", "chronicle", "skills"])
    policy = dict(actionId="carry", institutionId="north")
    with client(cfg, slot) as g:
        setup(g)
        assert not g.call("skillStatus", actorId="peer")["skills"]
        learn(g, "manual", "Verify the seal before transport", domain="lore", practice=policy)
        g.call("teach", teacherId="writer", learnerId="peer", tick=0, lessonId="classroom",
               **{"from": dict(domain="lore", id="manual")})
        learn(g, "promised", "I promised to carry supplies", knownTo=["peer"])
        g.call("recordChronicle", entryId="accepted", kind="accept", tick=0, salience=70,
               summary="Accepted the task", witnesses=["peer"])
        stale = decision(g, actorId="peer", practice=policy)["packetId"]
        sha = _save(g)
    results = []
    for n in range(2):
        fork = root / f"continuation{n}.sim"
        fork.write_bytes(slot.read_bytes())
        with client(cfg, fork, expected_sha256=sha) as g:
            denied(g, "resolveDecision", packetId=stale, response='{"choice":1}')
            q = dict(actorId="peer", listenerId="peer")
            assert ids(decision(g, **q, practice=policy)) == ["classroom"]
            assert not g.call("skillStatus", actorId="peer")["skills"]
            assert ids(decision(g, **q, question="promised")) == ["promised"]
            assert not ids(decision(g, **q, episodeId="arrival"))
            outcome = dict(entryId="arrival", kind="receipt", tick=0, salience=70,
                           summary="The delivery arrived", witnesses=["peer"], causeIds=["accepted"])
            assert g.call("recordChronicle", **outcome)["applied"]
            assert not g.call("recordChronicle", **outcome)["applied"]
            trace = dialogue(g, "What happened?", **q, episodeId="arrival")
            assert ids(trace) == ["arrival", "accepted"]
            results.append((trace, _save(g)))
    assert results[0] == results[1], "restored continuations diverged"
    print("PASS two restored continuations, identical trace and checkpoint", results[0][1])


def population(root, client, count):
    from time import perf_counter_ns
    import psutil
    cfg, _ = world(root, "population")
    # Each identity has its own goal-related fact. Public distractors are shared.
    with client(cfg) as g:
        setup(g)
        for n in range(24):
            learn(g, f"weather{n}", f"cloud formation {n}", domain="world", public=True, knownTo=[])
        for n in range(count):
            actor = f"person{n}"
            g.call("bindActor", actorId=actor, hostKey=actor, kind="agent", capabilities=["witness"])
            g.call("addNeed", actorId=actor, needId="focus", level=50)
            g.call("observe", eventId=f"promise{n}", text="carry sealed parcel", witnesses=[actor], tick=0)
        host = psutil.Process(g.process.pid)
        rss = host.memory_info().rss
        for op in ("prepareDecision", "compileContext"):
            elapsed = []
            for n in range(count):
                actor = f"person{n}"
                start = perf_counter_ns()
                if op == "prepareDecision":
                    out = decision(g, actorId=actor)
                    assert ids(out)[:1] == [f"promise{n}"], (n, op, ids(out))
                else:
                    out = dialogue(g, "carry sealed parcel", actorId=actor)
                    assert ids(out) == [f"promise{n}"], (n, op, ids(out))
                elapsed.append((perf_counter_ns() - start) / 1e6)
                if n % 100 == 0:
                    rss = max(rss, host.memory_info().rss)
            elapsed.sort()
            print(f"PASS {op} n={count} p50={elapsed[count//2]:.4f}ms "
                  f"p95={elapsed[int(count*.95)]:.4f}ms max={elapsed[-1]:.4f}ms "
                  f"sampled host RSS max={rss/2**20:.1f}MiB", flush=True)


def verify(root, client, count=1000):
    unified(root, client)
    episode(root, client)
    practice(root, client)
    legacy(root, client)
    version_change(root, client)
    boundaries(root, client)
    continuations(root, client)
    population(root, client, count)


def main():
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as zf:
            zf.extractall(root)
        sys.path.insert(0, str(root))
        from client import GameConnection
        verify(root, GameConnection, 10000 if "--large" in sys.argv else 1000)


if __name__ == "__main__":
    main()
