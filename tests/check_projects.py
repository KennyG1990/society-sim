"""Public protocol checks for goals, delayed advice and resumable search."""
import json
import random
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied


def task(g, operations, urgent=0,exit=False):
    g.call("bindActor",actorId="x",hostKey="unit",kind="individual")
    for key in ("finish","repair","bond","grain","spark","rest"):
        cap=2 if key in ("bond","grain","spark") else 100
        g.call("defineNeed",needId=key,capacity=cap,decay=(10 if urgent==26 else 1) if urgent and key=="rest" else 0)
        g.call("addNeed",actorId="x",needId=key,level=1 if cap==2 else urgent if urgent and key=="rest" else 50)
    targets=[]
    for name,effects in operations:
        src="src"+name
        g.call("defineResource",resourceId=src,capacity=1)
        g.call("defineAction",actionId=name,version=1,resourceId=src,units=1,duration=3 if urgent>=2 and name=="fix" else 1,
               effects=[dict(needId=k,delta=v) for k,v in effects.items()])
        g.call("supplyTarget",targetId=src,units=1,revision=1,resourceId=src)
        targets.append(src)
    sites=[dict(siteId="h",neighbors=["void"] if exit else [],targets=targets)]
    if exit: sites.append(dict(siteId="void",neighbors=[],targets=[]))
    g.call("setupAutonomy",sites=sites)
    g.call("enrollActor",actorId="x",home="h",threshold=25)


def read(g):
    return g.call("autonomyStatus",actorId="x")["actor"]


def turn(g,t):
    g.call("advanceAutonomy",until=t,batch=t+1,budget=64)
    return read(g)


def compete(name,confidence=100,cost=0,deadline=6,urgent=False):
    with GameConnection(path,root/(name+".sim")) as g:
        task(g,[("make",dict(finish=50)),("fix",dict(repair=50)),("restUp",dict(rest=40))],int(urgent))
        if not urgent: assert not turn(g,0).get("step")
        alt=dict(needId="repair",importance=10 if urgent>=2 else 5,confidence=confidence,opportunityCost=cost,deadline=deadline)
        goal=dict(actorId="x",needId="finish",revision=1,deadline=9,rivals=[alt],adviceLimit=3)
        for bad in ([alt,alt],[alt|dict(confidence=0)],[alt|dict(needId="wrong")],[alt|dict(needId="finish")]):
            denied(g,"setAmbition",**(goal|dict(rivals=bad)))
        assert g.call("setAmbition",**goal)["applied"]
        assert not g.call("setAmbition",**goal)["applied"]
        g.call("advanceAutonomy",until=0,batch=1 if urgent else 2,budget=64)
        m=read(g)
        print(name,m.get("search"),m.get("step",{}).get("actionId"))
        return m["step"]["actionId"]


def advice():
    db=root/"advice.sim"
    hint=dict(actorId="x",revision=1,adviceId="result",until=2,cost=1,actionId="fix")
    goal=dict(actorId="x",needId="finish",revision=1,deadline=12,budget=1,
              rivals=[dict(needId="repair",deadline=8)])
    with GameConnection(path,db) as g:
        task(g,[("make",dict(finish=50)),("fix",dict(repair=50))])
        g.call("setAmbition",**goal)
        denied(g,"suggestAction",**hint)
        goal.update(revision=2,adviceLimit=1)
        g.call("setAmbition",**goal)
        denied(g,"suggestAction",**hint)
        hint.update(revision=2)
        for bad in [dict(until=0),dict(cost=2),dict(cost=-1),dict(actionId="absent"),dict(until=13),dict(actorId="y")]:
            denied(g,"suggestAction",**(hint|bad))
        assert g.call("suggestAction",**hint)["applied"]
        denied(g,"suggestAction",**(hint|dict(adviceId="new")))
        assert not read(g).get("step")
        g.call("save")
    with GameConnection(path,db) as g:
        assert not g.call("suggestAction",**hint)["applied"]
        m=turn(g,0)
        assert m["step"]["actionId"]=="fix" and m["search"]["adviceId"]=="result",m
        assert g.call("behaviorStatus",targetId="srcfix")["stock"]["units"]==1
        old=m["step"]
        goal.update(revision=3)
        g.call("setAmbition",**goal)
        assert read(g)["step"]==old
        denied(g,"suggestAction",**hint)
        g.call("advanceAutonomy",until=2,batch=2,budget=64)
        denied(g,"suggestAction",**(hint|dict(revision=3)))
        assert g.call("behaviorStatus",targetId="srcfix")["stock"]["units"]==0
    print("PASS advisory limits, expiry, disabled, stale, repeated, restart, pending action retained")


def changed():
    db=root/"version.sim"
    hint=dict(actorId="x",revision=1,adviceId="result",until=8,cost=1,actionId="fix")
    with GameConnection(path,db) as g:
        task(g,[("make",dict(finish=50)),("fix",dict(repair=50))])
        g.call("setAmbition",actorId="x",needId="finish",revision=1,deadline=1,rivals=[],adviceLimit=1)
        hint["until"]=1
        g.call("suggestAction",**hint)
        g.call("defineNeed",needId="foreign",capacity=5,decay=0)
        g.call("defineAction",actionId="fix",version=2,resourceId="srcfix",units=1,duration=1,
               effects=[dict(needId="foreign",delta=1)])
        g.call("save")
    with GameConnection(path,db) as g:
        assert not g.call("suggestAction",**hint)["applied"]
        m=turn(g,0)
        assert m["step"]["actionId"]=="make" and "adviceId" not in m["search"]
        assert turn(g,1)["search"]["reason"]=="satisfied"
    print("PASS changed definition does not reactivate advice or invalidate a checkpoint")


def sequence(seed,budget,restart=False,blocked=False,legacy=False):
    db=root/f"chain{seed}-{budget}-{restart}-{blocked}-{legacy}.sim"
    ops=[("shape",dict(grain=1)),("crest",dict(bond=1)),("join",dict(grain=-2,bond=-2,spark=1)),
         ("polish",dict(spark=-2,finish=50))]
    random.Random(seed).shuffle(ops)
    if blocked: ops=[p for p in ops if p[0]!="join"]
    ops=[("op"+str(i),effects) for i,(_,effects) in enumerate(ops)]
    def finish(g,stats):
        for t in range(2,65):
            m=turn(g,t)
            s=m.get("search",{})
            assert s.get("expansions",0)<=budget and s.get("rechecked",0)<=3
            stats.append((s.get("expansions",0),s.get("cursor"),m.get("step",{}).get("actionId")))
            if s.get("reason")=="satisfied": break
        levels={l["needId"]:l["level"] for l in g.call("behaviorStatus",actorId="x")["levels"]}
        spent=sum(1-g.call("behaviorStatus",targetId="src"+op)["stock"]["units"] for op,_ in ops)
        assert (levels["finish"],spent)==((50,0) if blocked or legacy else (100,4)),(seed,stats,levels)
        return stats,spent,t
    with GameConnection(path,db) as g:
        task(g,ops,exit=not blocked and not legacy)
        if not legacy:
            g.call("setAmbition",actorId="x",needId="finish",revision=1,deadline=64,budget=budget,depth=4,rivals=[])
        stats=[]
        for t in (0,1):
            m=turn(g,t)
            s=m.get("search",{})
            stats.append((s.get("expansions",0),s.get("cursor"),m.get("step",{}).get("actionId")))
        if not restart: return finish(g,stats)
        g.call("save")
    with GameConnection(path,db) as g: return finish(g,stats)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(tmp)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"world.json"
        path.write_text(json.dumps(dict(version=1,world="projects",enable=["identity","behavior","deliberation"],
            provides=["actorIds","opportunities","actionOutcomes"])))
        assert compete("deadline",deadline=0)=="make"
        assert compete("justInTime",deadline=1)=="fix"
        assert compete("priority")=="fix"
        assert compete("cost",cost=11000)=="make"
        assert compete("risk",confidence=20)=="make"
        assert compete("urgent",urgent=1)=="restUp"
        assert compete("long",urgent=2)=="restUp"
        assert compete("above",urgent=26)=="restUp"
        advice()
        changed()
        sequence(1,1,legacy=True)
        sequence(2,1,blocked=True)
        expansions=[]
        for seed in range(8):
            result=sequence(seed,1)
            assert result==sequence(seed,1,True)
            expansions.extend(s[0] for s in result[0])
            print("PASS seed",seed,"spent",result[1],"at",result[2])
        print("PASS blocked and ordinary controls, 8 pairs, p95",sorted(expansions)[len(expansions)*95//100],
              "max",max(expansions),"excess units 0")
