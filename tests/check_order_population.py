"""A supply wave across 256 hosts, including a save with 128 simultaneous reservations."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from collections import Counter
import json
import sys
from check_commitments import base
from check_procedures import stock,status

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


def wave(g,until,budget,counts):
    number=g.call("autonomyStatus")["batch"]
    for i in range(1,4097):
        req=dict(batch=number+i,until=until,budget=budget)
        page=g.call("advanceAutonomy",**req)
        assert page==g.call("advanceAutonomy",**req)
        for event in page["events"]:
            if event["kind"]!="awaiting": continue
            who=event["actorId"]
            s=event["step"]
            data=dict(actorId=who,token=s["token"],success=True)
            if "work" in s:
                assert s["work"]["subjectId"]=="item-"+who
                data.update(work=dict(orderId=who,subjectId="item-"+who,quantity=1,condition="done",
                                      siteId=event["siteId"],source="observer"))
            outcome=g.call("respondAutonomy",**data)
            assert outcome==g.call("respondAutonomy",**data)
            counts[outcome["kind"]]+=1
        if page["caughtUp"] and not page["waiting"]: return
    raise AssertionError("Did not catch up")


def run(root):
    path=root/"crowd.sim"
    with GameConnection(cfg,path) as g:
        setup(g)
        wave(g,1,31,Counter())
        assert stock(g)==(128,128)
        assert [who for who in ids if status(g,who)["status"]=="pending"]==ids[:128]
        g.call("save")
    original=path.read_bytes()
    traces=[]
    for budget in (7,256):
        path.write_bytes(original)
        counts=Counter()
        with GameConnection(cfg,path) as g:
            wave(g,4,budget,counts)
            assert stock(g)==(0,0) and counts==dict(processed=128,arrived=128,delivered=128),counts
            g.call("supplyTarget",targetId="supply",resourceId="material",units=128,revision=2)
            wave(g,6,budget,counts)
            g.call("save")
        with GameConnection(cfg,path) as g:
            wave(g,12,budget,counts)
            assert stock(g)==(0,0) and counts==dict(processed=256,arrived=256,delivered=256),counts
            results=[status(g,who) for who in ids]
            assert all(s["completed"]==1 and s["status"]=="delivered" and s["siteId"]=="d" for s in results)
            assert all(g.call("routeStatus",actorId=w,siteId="d")["history"][0]["arrivals"]==1 for w in ids)
            traces.append(results)
            print("PASS budget",budget,counts,"stock/reserved",stock(g))
    assert traces[0]==traces[1]
    print("PASS identical individual orders and receipts at two page sizes")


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
