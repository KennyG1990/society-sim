"""Cross host update frequency with page size for 256 workers sharing two supply waves."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from collections import Counter, defaultdict
from hashlib import sha256
import json
import sys
from check_commitments import base
from check_procedures import stock,status
from check_social import denied

ids=[f"user{i:03}" for i in range(256)]


def setup(g):
    g.call("defineNeed",needId="energy",capacity=10,decay=0)
    g.call("defineResource",resourceId="material",capacity=256)
    g.call("supplyTarget",targetId="supply",resourceId="material",units=128,revision=1)
    g.call("setupAutonomy",execution="host",sites=[dict(siteId="s",neighbors=["d"],targets=["supply"]),
                                                    dict(siteId="d",neighbors=[],targets=[])])
    g.call("defineProcedure",id="p",version=1,operations=[dict(id="fit",input="raw",output="done",
           tool="tool",resource="material",units=1,duration=2)])
    for who in reversed(ids):
        g.call("bindActor",actorId=who,hostKey=who,kind="worker")
        g.call("addNeed",actorId=who,needId="energy",level=10)
        g.call("enrollActor",actorId=who,home="s")
        g.call("setRouteLearning",actorId=who,revision=1,context="carrying")
        g.call("openOrder",actorId=who,orderId=who,subjectId="item-"+who,quantity=1,condition="raw",
               final="done",procedureId="p",version=1,destination="d",deadline=24,authority="observer")
        for site in ("s","d"):
            g.call("reportFacility",actorId=who,siteId=site,source="observer",tick=0,revision=1,
                   access=True,accepting=True,tools=["tool"] if site=="s" else [])


def wave(g,until,budget,counts,history):
    number=g.call("autonomyStatus")["batch"]
    widths=[]
    for i in range(1,4097):
        req=dict(batch=number+i,until=until,budget=budget)
        page=g.call("advanceAutonomy",**req)
        assert page==g.call("advanceAutonomy",**req)
        assert page["batch"]==req["batch"] and page["tick"]<=until
        widths.append(len(page["events"]))
        assert widths[-1]<=budget
        for event in page["events"]:
            assert event["tick"]<=page["tick"]
            who=event["actorId"]
            history[who].append(event)
            if event["kind"]!="awaiting": continue
            s=event["step"]
            assert s["dueTick"]==event["tick"]
            data=dict(actorId=who,token=s["token"],success=True)
            if "work" in s:
                assert s["work"]["subjectId"]=="item-"+who
                data.update(work=dict(orderId=who,subjectId="item-"+who,quantity=1,condition="done",
                                      siteId=event["siteId"],source="observer"))
                if who in (ids[0],ids[128]) and s["work"]["units"]:
                    before=stock(g),status(g,who)
                    wrong=data["work"] | dict(subjectId="item-"+ids[-1])
                    denied(g,"respondAutonomy",**(data | dict(work=wrong)))
                    assert before==(stock(g),status(g,who))
                    counts["rejected"]+=1
            outcome=g.call("respondAutonomy",**data)
            assert outcome==g.call("respondAutonomy",**data)
            assert outcome["actorId"]==who and outcome["tick"]==event["tick"] and outcome["step"]==s
            history[who].append(outcome)
            counts[outcome["kind"]]+=1
        if page["caughtUp"] and not page["waiting"]:
            assert page["tick"]==until
            return widths
    raise AssertionError("Did not catch up")


def snapshot(g,expected_pending=()):
    inventory=stock(g)
    orders={who:status(g,who) for who in ids}
    for who,row in orders.items():
        assert row["holder"]==row["order"]["actorId"]==row["order"]["orderId"]==who
        assert row["order"]["subjectId"]=="item-"+who
        # The record retains attribution after the worker relinquishes custody.
        active=None if row["status"]=="delivered" else who
        assert row.get("physicalHolder")==row.get("assignee")==active
    reserved=sum((row.get("pending") or {}).get("units",0) for row in orders.values())
    assert inventory[1]==reserved
    assert [who for who,row in orders.items() if row["status"]=="pending"]==list(expected_pending)
    for who in expected_pending:
        work=orders[who]["pending"]
        assert work["units"]==1 and work["orderId"]==who and work["subjectId"]=="item-"+who
    return inventory,orders


def run(root):
    path=root/"crowd.sim"
    with GameConnection(cfg,path) as g:
        setup(g)
        wave(g,1,31,Counter(),defaultdict(list))
        assert stock(g)==(128,128)
        initial=snapshot(g,ids[:128])
        g.call("save")
    original=path.read_bytes()
    reference=None
    for budget,every_tick in ((7,False),(256,False),(7,True),(256,True)):
        path.write_bytes(original)
        counts=Counter()
        history=defaultdict(list)
        widths=[]

        def advance(g,start,end):
            ticks=range(start+1,end+1) if every_tick else (end,)
            for tick in ticks:
                widths.extend(wave(g,tick,budget,counts,history))

        with GameConnection(cfg,path) as g:
            assert snapshot(g,ids[:128])==initial
            advance(g,1,4)
            assert stock(g)==(0,0) and counts==dict(processed=128,arrived=128,delivered=128,rejected=1),counts
            first=snapshot(g)
            g.call("supplyTarget",targetId="supply",resourceId="material",units=128,revision=2)
            advance(g,4,6)
            mid=snapshot(g,ids[128:])
            assert mid[0]==(128,128)
            g.call("save")
        with GameConnection(cfg,path) as g:
            assert snapshot(g,ids[128:])==mid
            advance(g,6,12)
            assert stock(g)==(0,0) and counts==dict(processed=256,arrived=256,delivered=256,rejected=2),counts
            final=snapshot(g)
            assert all(s["completed"]==1 and s["status"]=="delivered" and s["siteId"]=="d" for s in final[1].values())
            assert all(g.call("routeStatus",actorId=w,siteId="d")["history"][0]["arrivals"]==1 for w in ids)
        # Calls and batches vary. Retain the exact order of each actor's events and physical replies.
        assert max(widths)==7 if budget==7 else max(widths)>7
        assert set(history)==set(ids)
        for events in history.values():
            replies=[e["kind"] for e in events if e["kind"] in ("processed","arrived","delivered")]
            assert replies==["processed","arrived","delivered"]
        trace=(first,mid,final,history)
        if reference is None: reference=trace
        assert trace==reference,(budget,every_tick)
        digest=sha256(json.dumps(trace,sort_keys=True).encode()).hexdigest()
        print("PASS budget",budget,"targets",11 if every_tick else 3,"pages",len(widths),"widest",max(widths),counts,
              "stock/reserved",[state[0] for state in (initial,first,mid,final)],digest)
    print("PASS identical individual orders and receipts at two page sizes and two update frequencies")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        run(root)
