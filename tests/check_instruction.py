"""An attended transfer, two wages and one divergent decision via the packaged host."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def civic(g, event, kind, who="L", at=0, **extra):
    return g.call("govern", actorId=who, tick=at, group="circle", eventId=event, kind=kind, **extra)["applied"]


def record(g, event, kind, who="A", at=0, **extra):
    return g.call("recordSocial", actorId=who, tick=at, eventId=event, kind=kind, **extra)["applied"]


def ledger(g):
    return [g.call("balance", accountId=i)["amount"] for i in [*"LABCD", "fund"]]


def reports(g, actor):
    return g.call("socialStatus", actorId=actor)["reports"]


def state(g):
    return ledger(g), [reports(g, who) for who in "LABCD"], g.call("institutionStatus", group="circle", actorId="B")


def refuse(g, lesson, **extra):
    before = state(g)
    denied(g, "govern", **(lesson | extra))
    assert state(g) == before


def seed(g, good, manual=False):
    for a in "LABCD":
        g.call("bindActor", actorId=a, hostKey=a, kind=good+"-user",
               capabilities=["witness"] if a=="A" else ["paidWork"])
        g.call("openAccount", account=a, amount=25, currency="credit")
    g.call("openAccount", account="fund", amount=0, currency="credit")
    record(g, "found", "found", "L", subject="circle")
    for who in "ABCD":
        record(g, "join"+who, "join", who, subject="circle")
        record(g, "vote"+who, "support", who, subject="circle", other="L")
    civic(g, "open", "charter", site="hub", account="fund")
    for origin in ["notice", "elsewhere", "private", "discarded", "short"]:
        record(g, origin, "see", subject="east" if origin=="notice" else origin, predicate="availability",
               value="empty", until=1 if origin=="short" else 10, private=origin=="private")
    record(g, "correct", "withdraw", reference="discarded")
    g.call("trade", eventId="stock", kind="stock", tick=0, actorId="B", site="hub", good=good, units=3)
    g.call("defineNeed", needId="n", capacity=100, decay=0)
    if manual:
        return
    g.call("defineResource", resourceId=good, capacity=3)
    g.call("defineAction", actionId="use", version=1, resourceId=good, units=1, duration=2,
           effects=[dict(needId="n", delta=90)])
    g.call("setupAutonomy", sites=[site("hub", ["east","west"]), site("east", ["hub"], ["x"]),
                                  site("west", ["hub"], ["y"]), site("away")])
    for name in ["x","y"]:
        g.call("supplyTarget", targetId=name, resourceId=good, units=2, revision=1)


def damage(path, slot, competing):
    saved = slot.read_bytes()
    header, raw = saved.split(b"\n", 1)
    for change in ("overlap", "unearned", "busy", "receipt", "origin", "amount", "missing", "target",
                   "boundary", "orphan", "payment"):
        data = json.loads(raw[32:])
        events = data["social"]["events"]
        row = data["institution"]["entries"][-1]
        assert row["act"]["kind"] == "instruct"
        if change == "receipt":
            events[-1]["eventId"] = "unrelated"
        elif change == "missing":
            events.pop()
        elif change == "target":
            events[-1]["other"] = "D"
        elif change == "boundary":
            row["socialCount"] -= 1
        elif change == "origin":
            row["act"]["origin"] = "private"
        elif change == "orphan":
            data.pop("institution")
        elif change == "payment":
            data["economy"]["transfers"].pop()
        elif change == "overlap":
            data["commerce"]=competing
        elif change == "unearned":
            events.pop()
            data["institution"]["entries"].pop()
        elif change == "busy":
            next(m for m in data["behavior"]["autonomy"]["minds"] if m["profile"]["actorId"]=="C").pop("busyAt")
        else:
            row["act"]["amount"] += 1
        payload = json.dumps(data).encode()
        slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
        try:
            with GameConnection(path,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
                raise AssertionError("Accepted contradictory instruction "+change)
        except ValueError:
            pass
    slot.write_bytes(saved)


def run(root, good, baseline):
    path = root/(good+".json")
    path.write_text(json.dumps(dict(version=1, judgment="exact", world=good,
        enable=["identity","economy","institutions","social","behavior","memory","retrieval","commerce","workday"],
        provides=["actorIds","accountIds","openingBalances","opportunities","actionOutcomes","witnesses","placeIds","goodIds"])))
    slot = path.with_suffix(".sim")
    lesson = dict(eventId="paid", kind="instruct", tick=0, group="circle", actorId="L",
                  other="A", reference="B", service=good, amount=4, site="hub", origin="notice")
    with GameConnection(path,slot) as g:
        seed(g,good)
        refuse(g,lesson)
        civic(g,"available","volunteer","A")
        refuse(g,lesson)
        civic(g,"raise","contribute",amount=10)
        if baseline:
            refuse(g,lesson)
            print("BASELINE instruction unavailable",good)
            return
        civic(g,"backup","volunteer","B")
        civic(g,"away","resign","A")
        refuse(g,lesson)
        civic(g,"return","volunteer","A")
        for fields in (dict(origin="private"),dict(origin="discarded"),dict(origin="absent"),
                       dict(other="B",reference="C"),dict(actorId="C"),dict(reference="A"),
                       dict(eventId="notice"),dict(tick=1),dict(site="away"),dict(amount=11),
                       dict(origin=None),dict(service="fire"),dict(kind="serve")):
            refuse(g,lesson,**fields)
        denied(g,"recordSocial",eventId="free",tick=0,actorId="A",kind="instruction",other="B",reference="notice")
        g.call("save")
    checkpoint=slot.read_bytes()
    with GameConnection(path,slot) as g:
        g.call("advanceAutonomy",until=1,budget=32,batch=1)
        refuse(g,lesson)
        assert g.call("govern",**(lesson|dict(tick=1)))["applied"]
    slot.write_bytes(checkpoint)
    roster=dict(residents=[dict(actor="B",home="hub",account="B")],
        routes=[dict(id="line",source="hub",destination="east",good=good,employer="L",
                     targetStock=2,batch=1,productionTicks=2,travelTicks=1,wage=1)])
    with GameConnection(path,root/(good+"-manual.sim")) as g:
        seed(g,good,manual=True)
        civic(g,"raise","contribute",amount=10)
        civic(g,"available","volunteer","A")
        g.call("addNeed",actorId="B",needId="n",level=5)
        turn=dict(actorId="B",tick=0,turn=1,opportunities=[])
        previous=g.call("chooseAction",**turn)
        assert g.call("govern",**lesson)["applied"]
        assert g.call("chooseAction",**turn)==previous
        denied(g,"chooseAction",**(turn|dict(turn=2)))
        assert g.call("chooseAction",**(turn|dict(turn=2,tick=1)))["state"]=="idle"
    with GameConnection(path,slot) as g:
        assert g.call("setupWorkday",**roster)["applied"]
        refuse(g,lesson)
        g.call("save")
    parked = root/"parked.json"
    config = json.loads(path.read_text())
    config["enable"].remove("workday")
    parked.write_text(json.dumps(config))
    with GameConnection(parked,slot) as g:
        refuse(g,lesson)
    slot.write_bytes(checkpoint)
    with GameConnection(path,slot) as g:
        assert g.call("govern",**lesson)["applied"]
        denied(g,"setupWorkday",**roster)
        g.call("addNeed",actorId="B",needId="n",level=5)
        g.call("enrollActor",actorId="B",home="hub")
        g.call("save")
    with GameConnection(path,slot) as g:
        assert reports(g,"B")[0]["channel"]=="instruction"
    slot.write_bytes(checkpoint)
    make = dict(eventId="make",kind="produce",actorId="B",tick=0,units=1,reference="stock",good="part")
    with GameConnection(path,slot) as g:
        assert g.call("trade",**make)["applied"]
        refuse(g,lesson)
        g.call("save")
    competing=json.loads(slot.read_bytes().split(b"\n",1)[1][32:])["commerce"]
    with GameConnection(path,slot) as g:
        refuse(g,lesson)
    slot.write_bytes(checkpoint)
    with GameConnection(path,slot) as g:
        assert g.call("govern",**(lesson|dict(origin="short")))["applied"]
        g.call("advanceAutonomy",until=1,budget=32,batch=1)
        refuse(g,lesson,eventId="expired",origin="short",other="B",reference="C",tick=1)
    slot.write_bytes(checkpoint)
    with GameConnection(path,slot) as g:
        record(g,"previous","tell",other="B",reference="notice")
        refuse(g,lesson)
    for origin in ("notice","elsewhere",None):
        learn=origin is not None
        lesson["origin"]=origin or "notice"
        slot.write_bytes(checkpoint)
        with GameConnection(path,slot) as g:
            if learn:
                assert g.call("govern",**lesson)["applied"]
                assert not g.call("govern",**lesson)["applied"]
                assert ledger(g)==[15,29,25,25,25,6]
                refuse(g,lesson,eventId="teachAgain",reference="C")
                refuse(g,lesson,eventId="double",other="B",reference="C")
                denied(g,"trade",**make)
                assert reports(g,"B")[0]["speaker"]=="A"
            record(g,"exit","exit")
            refuse(g,lesson,eventId="retired",reference="C")
            g.call("advanceAutonomy",until=1,budget=32,batch=1)
            for who in "BCD":
                g.call("addNeed",actorId=who,needId="n",level=5 if who=="C" else 100)
                g.call("enrollActor",actorId=who,home="away" if who=="D" else "hub")
            g.call("save")
        second=lesson|dict(eventId="relay",other="B",reference="C",tick=1)
        with GameConnection(path,slot) as g:
            refuse(g,second,reference="D")
            if learn:
                assert not g.call("govern",**lesson)["applied"]
                assert g.call("govern",**second)["applied"]
                entry=reports(g,"C")[0]
                assert (entry["observer"],entry["speaker"],entry["receipt"],entry["parent"],
                        entry["channel"],entry["hops"])==("A","B","relay","paid","instruction",2)
                assert g.call("institutionStatus",group="circle",actorId="C")["lessons"]==[entry]
                denied(g,"recordSocial",eventId="invent",kind="see",actorId="C",subject="east",
                       predicate="availability",value="empty",tick=1)
                assert ledger(g)==[15,29,29,25,25,2]
                evidence=g.call("compileContext",actorId="C",listenerId="D",question="east availability",asOfTick=1)["evidence"]
                assert any(r["basis"]=="reported" and r["source"]=="B" for r in evidence)
            else:
                refuse(g,second)
                assert not reports(g,"C") and ledger(g)==[15,25,25,25,25,10]
            assert sum(ledger(g))==125 and not reports(g,"D") and not reports(g,"L")
            expected=state(g)
            g.call("save")
        if learn:
            damage(path,slot,competing)
        with GameConnection(path,slot) as g:
            assert state(g)==expected
            if learn:
                assert not g.call("govern",**second)["applied"]
            events=g.call("advanceAutonomy",until=2,budget=64,batch=2)["events"]
            moves=[e for e in events if e["actorId"]=="C" and e.get("step",{}).get("destination")]
            assert moves and moves[0]["step"]["destination"]==("west" if origin=="notice" else "east"),events
            assert moves[0]["tick"]==(2 if learn else 1), moves
            print("PASS",good,"transmitted",origin,"destination",moves[0]["step"]["destination"],ledger(g))


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as folder:
        root=Path(folder)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,folder)
        from client import GameConnection
        from autonomy import site
        for good in ["resin","signal"]:
            run(root,good,"--baseline" in sys.argv)
