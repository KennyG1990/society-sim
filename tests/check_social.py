"""Public adapter only. Run with a fresh starter zip."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def denied(g, op, **data):
    try:
        g.call(op, **data)
    except ValueError:
        return
    raise AssertionError((op, data))


def scenario(root, key, mode, good):
    path = root / (key+".json")
    slot = path.with_suffix(".sim")
    config = dict(version=1, judgment="exact", world="shared", enable=["identity","memory","behavior","retrieval","social"],
                  provides=["actorIds","opportunities","actionOutcomes","witnesses"])
    path.write_text(json.dumps(config))
    with GameConnection(path, slot) as g:
        def record(event, who, kind, **extra):
            return g.call("recordSocial", eventId=event, tick=0, actorId=who, kind=kind, **extra)["applied"]
        for who in "ABCD":
            g.call("bindActor", actorId=who, hostKey=who, kind=good+"-user", capabilities=["witness"])
        g.call("defineNeed", needId="n", capacity=100, decay=0)
        g.call("defineResource", resourceId=good, capacity=3)
        g.call("defineAction", actionId="consume", version=1, resourceId=good, units=1, duration=2,
               effects=[dict(needId="n", delta=90)])
        for who in "ABCD":
            g.call("addNeed", actorId=who, needId="n", level=5 if who=="C" else 100)
        g.call("setupAutonomy", sites=[site("hub",["east","west"]),site("east",["hub"],["x"]),
                                        site("west",["hub"],["y"]),site("isolated")])
        g.call("supplyTarget", targetId="y", resourceId=good, units=2, revision=1)
        record("seen","A","see",subject="east",predicate="availability",value="empty",until=5)
        record("secret","A","see",subject="vault",predicate="pass",value="violet",private=True)
        for who in "ABCD":
            g.call("enrollActor", actorId=who, home="isolated" if who=="D" else "hub")
        for other, ref in [("D","seen"),("B","secret")]:
            denied(g,"recordSocial",eventId="no",tick=0,actorId="A",kind="tell",other=other,reference=ref)
        if mode=="auto":
            for who in "AC":
                record("opt"+who,who,"talk",value="on")
        elif mode!="alone":
            record("ab","A","tell",other="B",reference="seen")
            record("bc","B","tell",other="C",reference="seen")
            if mode=="warned" and good=="bread":
                for i in range(1000):
                    assert not record("loop"+str(i),"C","tell",other="A",reference="seen")
                assert g.call("socialStatus",actorId="C")["beliefs"][0]["sources"]==1
            if mode=="withdraw":
                record("withdraw","A","withdraw",reference="seen")
                record("wa","A","tell",other="B",reference="withdraw")
                record("wb","B","tell",other="C",reference="withdraw")
        if mode!="reliable":
            g.call("supplyTarget", targetId="x", resourceId=good, units=2, revision=1)
        if mode in ("corrected","reliable"):
            record("check","C","see",subject="east",predicate="availability",
                   value="empty" if mode=="reliable" else "available",confidence=100)
        if mode=="broken":
            record("offer","B","promise",other="C")
            record("failed","B","broken",other="C",reference="offer")
            denied(g,"recordSocial",eventId="late",actorId="B",other="C",kind="kept",reference="offer",tick=0)
        g.call("save")
    with GameConnection(path,slot) as g:
        if mode=="warned":
            g.call("configure",**(config|dict(enable=["identity","social"])))
            denied(g,"recordSocial",eventId="parked",actorId="A",other="D",reference="seen",kind="tell",tick=0)
            g.call("configure",**(config|dict(enable=["identity","behavior","memory"])))
            denied(g,"socialStatus",actorId="C")
            g.call("configure",**config)
        state=g.call("advanceAutonomy",until=0,budget=20,batch=1)
        actor=g.call("socialStatus",actorId="C")
        assert not g.call("socialStatus",actorId="D")["reports"]
        assert g.call("recall",actorId="C")==[]
        for who in "ABCD":
            prompt=g.call("compileContext",actorId=who,listenerId="D",question="east vault availability",asOfTick=0)
            assert "violet" not in json.dumps(prompt)
            if who=="C" and mode=="warned":
                assert any(e["basis"]=="reported" and e["source"]=="B" for e in prompt["evidence"]),prompt
        assert not g.call("socialStatus",actorId="D")["beliefs"]
        dst=next(e["step"]["destination"] for e in state["events"] if e["actorId"]=="C")
        if mode in ("warned","auto","reliable"): assert dst=="west",(mode,dst)
        else: assert dst=="east",(mode,dst)
        if mode in ("warned","corrected","reliable","broken"):
            assert actor["relationships"][0]["trust"]==dict(warned=50,corrected=42,reliable=54,broken=25)[mode]
        denied(g,"recordSocial",eventId="remote",kind="tell",actorId="A",other="C",tick=0,reference="seen")
        g.call("save")
    with GameConnection(path,slot) as g:
        assert g.call("socialStatus",actorId="C")==actor
        g.call("advanceAutonomy",until=6,budget=100,batch=2)
        assert g.call("behaviorStatus",actorId="C")["levels"][0]["level"]==95
        if mode=="warned": assert not g.call("socialStatus",actorId="C")["beliefs"]
    return dst,slot.stat().st_size


def crowded(root):
    path = root/"crowd.json"
    path.write_text(json.dumps(dict(version=1, judgment="exact", world="crowd", enable=["identity","behavior","social"],
                                   provides=["actorIds","opportunities","actionOutcomes"])))
    base = root/"crowd.sim"
    people = [f"unit{i:04d}" for i in range(1000)]
    with GameConnection(path, base) as g:
        g.call("defineNeed", needId="n", capacity=10, decay=0)
        g.call("setupAutonomy", sites=[site("room")])
        for i, actor in enumerate(people):
            g.call("bindActor", actorId=actor, hostKey=actor, kind="unit", capabilities=["witness"])
            g.call("addNeed", actorId=actor, needId="n", level=1)
            g.call("enrollActor", actorId=actor, home="room")
            for scope in ("public", "private"):
                g.call("recordSocial", actorId=actor, eventId=scope+actor, tick=0, kind="see",
                       subject=actor, predicate="color", value="red", private=scope=="private")
            if i%10:
                g.call("recordSocial", actorId=actor, eventId="opt"+actor, tick=0, kind="talk", value="on")
        g.call("save")

    def step(g, batch, until):
        while True:
            batch += 1
            page = g.call("advanceAutonomy", until=until, budget=128, batch=batch)
            assert batch <= 80
            if page["caughtUp"]:
                return batch

    def finish(g, batch):
        step(g, batch, 8)
        count = 0
        speakers = set()
        for i, actor in enumerate(people):
            rows = g.call("socialStatus", actorId=actor)["reports"]
            incoming = [r for r in rows if r["observer"]!=actor]
            assert len(rows) == len(incoming)+2 == len({r["origin"] for r in rows})
            assert all(r["channel"]=="reported" and not r["private"] and 1<=r["hops"]<=4 and
                       r["origin"]=="public"+r["observer"] for r in incoming)
            assert len({r["received"] for r in incoming}) == len(incoming)
            if i%10:
                assert 0 < len(incoming) <= 9
            else:
                assert not incoming
            speakers.update(r["speaker"] for r in incoming)
            count += len(incoming)
        assert speakers.difference(people[:8]), "The contact window never advanced"
        assert speakers.isdisjoint(people[::10]), "An opted-out speaker was used"
        g.call("save")
        return count

    runs = []
    for restart in (False, True):
        slot = root/f"crowd-{restart}.sim"
        slot.write_bytes(base.read_bytes())
        with GameConnection(path, slot) as g:
            batch = step(g, 0, 3)
            if restart:
                g.call("save")
            else:
                count = finish(g, batch)
        if restart:
            with GameConnection(path, slot) as g:
                count = finish(g, batch)
        runs.append((count, slot.read_bytes()))
    assert runs[0] == runs[1]
    print("PASS 1000 co-located, 100 opted out,", count, "new reports per run, byte-identical restart, bytes", len(runs[0][1]))


def succession(root):
    path=root/"succession.json"
    path.write_text(json.dumps(dict(version=1,judgment="exact",world="peers",provides=["actorIds"],enable=["identity","social"])))
    with GameConnection(path,root/"peers.sim") as g:
        for who in "ABCD":
            g.call("bindActor",actorId=who,hostKey=who,kind="unit",capabilities=["witness"])
        def event(who,kind,**fields):
            g.call("recordSocial",eventId=who+kind+str(fields),tick=1,actorId=who,kind=kind,**fields)
        event("A","found",subject="school")
        event("A","found",subject="studio",reference="school")
        event("A","see",subject="song",predicate="key",value="minor",private=True)
        for who in "BCD": event(who,"join",subject="school")
        for who in "BC": event(who,"support",subject="school",other="A")
        assert "leader" not in g.call("socialStatus",actorId="B")["groups"][0]
        event("D","support",subject="school",other="A")
        assert g.call("socialStatus",actorId="B")["groups"][0]["leader"]=="A"
        event("A","exit")
        for who in "CD": event(who,"support",subject="school",other="B")
        g.call("save")
    with GameConnection(path,root/"peers.sim") as g:
        result=g.call("socialStatus",actorId="B")
        assert result["groups"][0]["leader"]=="B" and not result["reports"]
        denied(g,"recordSocial",eventId="dead",actorId="A",kind="join",subject="school",tick=2)
    print("PASS group contest, founder exit and successor without inherited private knowledge")


def announcements(root):
    path = root / "announcements.json"
    slot = path.with_suffix(".sim")
    config = dict(version=1, judgment="exact", world="ann-public", enable=["identity", "memory", "behavior", "retrieval", "social"],
                  provides=["actorIds", "opportunities", "actionOutcomes", "witnesses"])
    path.write_text(json.dumps(config))
    with GameConnection(path, slot) as g:
        for who in ("ada", "bob", "carl", "player"):
            g.call("bindActor", actorId=who, hostKey=who, kind="unit", capabilities=["witness"])
        g.call("defineNeed", needId="rest", capacity=100, decay=0)
        g.call("defineResource", resourceId="bed", capacity=2)
        g.call("defineAction", actionId="sleep", version=1, resourceId="bed", units=1, duration=2,
               effects=[dict(needId="rest", delta=50)])
        g.call("addNeed", actorId="ada", needId="rest", level=100)
        g.call("addNeed", actorId="bob", needId="rest", level=100)
        g.call("addNeed", actorId="carl", needId="rest", level=100)
        g.call("setupAutonomy", sites=[site("square", ["inn"]), site("inn", ["square"])])
        g.call("enrollActor", actorId="ada", home="square")
        g.call("enrollActor", actorId="bob", home="inn")
        g.call("enrollActor", actorId="carl", home="inn")
        # Non-enrolled bound actor ("player") fails if wrong name is also present, succeeds when all valid.
        denied(g, "announceSocial", announcementId="bad-1", tick=0, siteId="square",
               subject="gate", predicate="state", value="closed", learnUntil=10,
               presentActors=["ada", "missing-actor"])
        assert g.call("socialStatus", actorId="ada")["reports"] == []
        res = g.call("announceSocial", announcementId="ann-gate", tick=0, siteId="square",
                     subject="gate", predicate="state", value="closed", learnUntil=10, until=20,
                     text="the north gate is closed", presentActors=["ada", "player"])
        assert res["applied"] and set(res["recipients"]) == {"ada", "player"}
        # Shared occurrence allows matching witness reports and relay while rejecting disagreeing claims.
        g.call("recordSocial", eventId="see-a", tick=0, actorId="ada", kind="see",
               subject="bridge", predicate="span", value="intact", until=20, occurrence="occ-br")
        g.call("recordSocial", eventId="see-b", tick=0, actorId="bob", kind="see",
               subject="bridge", predicate="span", value="intact", until=20, occurrence="occ-br")
        assert g.call("recordSocial", eventId="ab-tell", tick=0, actorId="bob", kind="tell", other="carl", reference="see-b")["applied"]
        denied(g, "recordSocial", eventId="occ-bad", tick=0, actorId="carl", kind="see",
               subject="bridge", predicate="span", value="broken", occurrence="occ-br")
        prompt = g.call("compileContext", actorId="ada", question="north gate closed", asOfTick=0)
        assert any(e["basis"] == "reported" and e["source"] == "square" and "I heard at square: " in e["text"]
                   for e in prompt["evidence"]), prompt
        g.call("save")
    print("PASS site announcements and shared occurrences via public CLI/starter API")


if __name__=="__main__":
    if not __debug__:raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        folder=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(folder)
        sys.path.insert(0,tmp)
        from autonomy import site
        from client import GameConnection
        for good in ("bread","power"):
            for mode in ("alone","warned","auto","withdraw","corrected","reliable","broken"):
                print(good,mode,*scenario(folder,good+mode,mode,good))
        succession(folder)
        print("PASS 14 route cases, 1000 repeats, provenance, disclosure, correction, obligations and reload")
        crowded(folder)
        announcements(folder)
