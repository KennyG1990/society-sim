"""Check accrued work through process loss, ownership changes and restart."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import sys
from check_commitments import actor,step,base,goal
from check_social import denied


def check(g,expected):
    result=g.call("behaviorStatus",actorId="a",targetId="store")
    got=(result["stock"]["units"],result["stock"]["reserved"],
         *(l["level"] for l in result["levels"]))
    assert got==expected,(got,expected)


def run(name,kind):
    slot=root/(name+".sim")
    with GameConnection(config,slot) as g:
        g.call("bindActor",actorId="a",hostKey="a",kind=kind,tags=["permitted"])
        g.call("defineResource",resourceId="stock",capacity=10)
        for n,amount in [("input",40),("output",5)]:
            g.call("defineNeed",needId=n,capacity=100,decay=0)
            g.call("addNeed",actorId="a",needId=n,level=amount)
        rule=dict(actionId=kind,resourceId="stock",units=10,duration=10,version=1,requiredTag="permitted",
                  effects=[dict(needId="output",delta=50),dict(needId="input",delta=-10)])
        denied(g,"defineAction",**(rule|dict(units=9,divisible=True)))
        g.call("defineAction",**rule,divisible=name!="atomic")
        g.call("supplyTarget",targetId="store",resourceId="stock",revision=1,units=10)
        g.call("setupAutonomy",sites=[dict(siteId="place",neighbors=[],targets=["store"])],execution="mixed")
        g.call("enrollActor",actorId="a",home="place")
        c=goal|dict(actionId=kind,period=0,end=50,importance=100,interruptible=name!="protected")
        g.call("setCommitment",**c)
        if name!="sim": switch(g,"a","host")
        step(g,4,mixed=True)
        owner=g.call("executionStatus",actorId="a")
        token=owner["step"]["token"]
        request=dict(actorId="a",executor=owner["executor"],revision=owner["revision"],token=token,
                     sessionId=owner["sessionId"],reason="changed",completed=4)
        check(g,(10,10,40,5))
        if name in ("atomic","protected"):
            g.call("setCommitment",**(c|dict(revision=2,interruptible=True)))
            denied(g,"interruptActivity",**request)
            check(g,(10,10,40,5))
            print("PASS refused",name)
            return
        g.call("save")
    with GameConnection(config,slot) as g:
        check(g,(10,10,40,5))
        denied(g,"interruptActivity",**request)
        tokenCheck=request|dict(sessionId=g.call("executionStatus")["sessionId"])
        g.call("reviseHabitat",revision=1,kind="detach",siteId="place",other="store")
        g.call("reviseHabitat",revision=2,kind="attach",siteId="place",other="store")
        denied(g,"interruptActivity",**tokenCheck)
        check(g,(10,10,40,5))
    with GameConnection(config,slot) as g:
        request.update(sessionId=g.call("executionStatus")["sessionId"])
        for change in [dict(completed=0),dict(completed=5),dict(revision=80),dict(token="wrong")]:
            denied(g,"interruptActivity",**(request|change))
        assert g.call("interruptActivity",**request)["applied"]
        assert not g.call("interruptActivity",**request)["applied"]
        denied(g,"interruptActivity",**(request|dict(completed=2)))
        check(g,(6,0,36,25))
        g.call("save")
    saved=slot.read_bytes()
    for branch in ["abandon","permission","revoked","twice","resume"]:
        slot.write_bytes(saved)
        with GameConnection(config,slot) as g:
            request.update(sessionId=g.call("executionStatus")["sessionId"])
            assert not g.call("interruptActivity",**request)["applied"]
            now=switch(g,"a","sim")
            resume=dict(actorId="a",token=token,decision="abandon" if branch=="abandon" else "resume",
                        sessionId=now["sessionId"],revision=now["revision"])
            denied(g,"continueActivity",**(resume|dict(sessionId=owner["sessionId"])))
            denied(g,"continueActivity",**(resume|dict(revision=99)))
            if branch=="permission":
                g.call("bindActor",actorId="a",hostKey="a",kind=kind,expectedRevision=1,tags=[])
            if branch=="revoked": g.call("setCommitment",**(c|dict(revision=2,active=False)))
            assert g.call("continueActivity",**resume)["applied"]
            assert not g.call("continueActivity",**resume)["applied"]
            step(g,6,mixed=True)
            # Once the duty is called off, they go on with it for themselves, because they still lack the output (#579).
            if branch in ("abandon","permission"):
                assert "step" not in actor(g)
                check(g,(6,0,36,25))
                continue
            check(g,(6,6,36,25))
            assert actor(g)["step"]["dueTick"]==10 and actor(g)["step"]["token"]!=token
            if branch=="twice":
                second=request|dict(token=actor(g)["step"]["token"],completed=6,executor="sim",
                                    revision=g.call("executionStatus",actorId="a")["revision"])
                g.call("interruptActivity",**second)
                check(g,(4,0,34,35))
                g.call("continueActivity",**(resume|dict(token=second["token"])))
                step(g,7,mixed=True)
                check(g,(4,4,34,35))
            g.call("save")
        with GameConnection(config,slot) as g:
            events=step(g,11,mixed=True)
            assert sum(e["kind"]=="completed" for e in events)==1
            check(g,(0,0,30,55))
            assert actor(g)["progress"]["state"]=="finished"
            g.call("save")
        with GameConnection(config,slot) as g:
            check(g,(0,0,30,55))
    print("PASS",kind,name,"4/10, abandonment, authority, two interruptions, restore and one completion")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from handoff import switch
        config=root/"config.json"
        config.write_text(json.dumps(base))
        for name in ["atomic","protected","host","sim"]:
            run(name,"process" if name=="host" else "charge")
