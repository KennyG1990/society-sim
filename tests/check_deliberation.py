"""Bounded longer plans through the same packaged session."""
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied


def chain(name, depth=3, budget=128, enabled=True, missing=False, restart=False, slow=False):
    slot = root / (name+".sim")
    with GameConnection(path,slot) as g:
        for i in range(depth):
            level=(2 if slow else 100) if i==depth-1 else 1
            g.call("defineNeed",needId="n"+str(i),capacity=level,decay=0)
            g.call("defineResource",resourceId="r"+str(i),capacity=1)
            effects=[dict(needId="n"+str(i),delta=level)]
            if i: effects.append(dict(needId="n"+str(i-1),delta=-1))
            g.call("defineAction",actionId="op"+str(i),version=1,resourceId="r"+str(i),units=1,
                   duration=4 if slow else 1,cost=1 if slow else 10,effects=effects)
            if not missing or i!=1:g.call("supplyTarget",targetId="t"+str(i),resourceId="r"+str(i),units=1,revision=1)
        g.call("setupAutonomy",sites=[site("base",targets=["t"+str(i) for i in range(depth)])])
        g.call("bindActor",actorId="x",hostKey="1",kind="agent",capabilities=["witness"])
        for i in range(depth):g.call("addNeed",actorId="x",needId="n"+str(i),level=0)
        g.call("enrollActor",actorId="x",home="base")
        if enabled:
            goal=dict(actorId="x",needId="n"+str(depth-1),revision=1,deadline=30,depth=max(3,depth),budget=budget)
            denied(g,"setAmbition",**goal,suggestion="not-an-action")
            assert g.call("setAmbition",**goal)["applied"]
            assert not g.call("setAmbition",**goal)["applied"]
        g.call("advanceAutonomy",until=0,batch=1,budget=32)
        initial=g.call("autonomyStatus",actorId="x")["actor"].get("search",{})
        assert initial.get("expansions",0)<=budget
        if restart:g.call("save")
        else:return finish(g,initial)
    with GameConnection(path,slot) as g:return finish(g,initial)


def finish(g,stats):
    steps=g.call("advanceAutonomy",until=12,batch=2,budget=64)
    levels=g.call("behaviorStatus",actorId="x")["levels"]
    return stats,steps,levels[-1]["level"]


def compete(deadline, restart):
    """A longer horizon must not reward doing a mastered prerequisite forever."""
    slot = root / f"compete-{deadline}-{restart}.sim"
    with GameConnection(path, slot) as g:
        g.call("bindActor", actorId="x", hostKey="x", kind="unit")
        for key in ("power", "screen", "gate", "seal"):
            g.call("defineNeed", needId=key, capacity=100 if key=="power" else 3,
                   weight=8 if key=="power" else 1, decay=0)
            g.call("addNeed", actorId="x", needId=key, level=0)
        ops = [("cheap", dict(power=6)), ("align", dict(screen=1)), ("route", dict(screen=-1, gate=1)),
               ("cycle", dict(gate=-1, seal=1)), ("restore", dict(seal=-1, power=91))]
        targets = []
        for i, (verb, changes) in enumerate(ops):
            src = f"src{i}"
            targets.append(src)
            g.call("defineResource", resourceId=src, capacity=99)
            g.call("defineAction", actionId=verb, resourceId=src, version=1, units=1, duration=1,
                   effects=[dict(needId=k, delta=v) for k,v in changes.items()])
            g.call("supplyTarget", targetId=src, resourceId=src, units=99, revision=1)
        g.call("setupAutonomy", sites=[site("h", targets=targets)])
        g.call("enrollActor", actorId="x", home="h")
        g.call("setAmbition", actorId="x", needId="power", depth=4, revision=1, budget=240,
               importance=3, deadline=deadline)
        g.call("advanceAutonomy", until=0, batch=1, budget=32)
        if not restart:
            return check_progress(g, deadline, targets)
        g.call("save")
    with GameConnection(path, slot) as g:
        return check_progress(g, deadline, targets)


def check_progress(g, deadline, targets):
    result = g.call("advanceAutonomy", until=4, batch=2, budget=64)
    levels = {v["needId"]: v["level"] for v in g.call("behaviorStatus", actorId="x")["levels"]}
    spent = [99-g.call("behaviorStatus", targetId=t)["stock"]["units"] for t in targets]
    if deadline > 4:
        g.call("advanceAutonomy", until=deadline, batch=3, budget=64)
    final = g.call("behaviorStatus", actorId="x")["levels"]
    assert levels["power"] == 91 and spent == [0,1,1,1,1], (deadline, levels, spent, final)
    assert next(v["level"] for v in final if v["needId"] == "power") >= 91
    return result, final


def science():
    db=root/"experiment.sim"
    with GameConnection(path,db) as g:
        for x in "aab":
            g.call("bindActor",actorId=x,hostKey=x,kind="observer",capabilities=["witness"])
        for x in range(3):
            g.call("measure",eventId=str(x),actorId="a",study="elasticity",input=x,output=3*x+7)
        s=g.call("studyStatus",study="elasticity",input=19)
        assert s["status"]=="awaitingReplication" and s["prediction"]==64
        denied(g,"measure",eventId="again",actorId="a",study="elasticity",input=3,output=16)
        g.call("save")
    with GameConnection(path,db) as g:
        assert g.call("studyStatus",study="elasticity",input=19)==s
        test=dict(eventId="peer",actorId="b",study="elasticity",input=3,output=16)
        g.call("measure",**test)
        assert not g.call("measure",**test)["applied"]
        assert g.call("studyStatus",study="elasticity")["status"]=="replicated"
        g.call("measure",eventId="change",actorId="b",study="elasticity",input=4,output=800)
        revised=g.call("studyStatus",study="elasticity")
        assert revised["status"]=="sampling" and revised["contradictions"]==1 and "prediction" not in revised
        for x,y in enumerate([0,1,4]):
            g.call("measure",eventId="bad"+str(x),actorId="a",study="spurious",input=x,output=y)
        assert g.call("studyStatus",study="spurious")["contradictions"]==1
    print("PASS novel input, distinct replication, restart, revoked finding, spurious fit and duplicate receipt")


if __name__=="__main__":
    if not __debug__:raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from autonomy import site
        path=root/"research.json"
        path.write_text(json.dumps(dict(version=1,world="lab",enable=["identity","behavior","deliberation"],
                                      provides=["actorIds","opportunities","actionOutcomes"])))
        assert chain("control",enabled=False)[-1]==0
        assert chain("no-input",missing=True)[-1]==0
        assert chain("minimal",budget=1)[-1]==0
        for depth in range(3,7):
            sequence=chain("chain"+str(depth),depth,512)
            assert sequence==chain("resume"+str(depth),depth,512,restart=True)
            assert sequence[-1]==100,sequence
            print("PASS paid sequence length",depth,sequence[0])
        for deadline in [4, 12]:
            assert compete(deadline, False) == compete(deadline, True)
            print("PASS competing alternative and abundant stock, power 91 by tick 4, deadline", deadline)
        slow=chain("slow", slow=True)
        assert slow[-1]==2 and slow==chain("slow-restored", slow=True, restart=True),slow
        print("PASS small positive gain across 12 ticks and restart")
        science()
