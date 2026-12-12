"""Public v1 timeline contract. Use one extracted starter, no game or provider."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied

base=dict(version=1,world="choices",enable=["identity","behavior"],
          provides=["actorIds","opportunities","actionOutcomes"])
goal=dict(actorId="a",goalId="duty",authority="group",revision=1,actionId="carry",
          start=0,end=3,period=6,importance=40,urgency=5,interruptible=True)


def step(g,until,budget=128,mixed=False):
    events=[]
    for _ in range(256):
        batch=g.call("autonomyStatus")["batch"]+1
        data=dict(batch=batch,until=until,budget=budget)
        if mixed: data["sessionId"]=g.call("executionStatus")["sessionId"]
        page=g.call("advanceAutonomy",**data)
        assert page==g.call("advanceAutonomy",**data)
        events+=page["events"]
        if page["caughtUp"]: return events
    raise AssertionError("No progress")


def actor(g,who="a"):
    return g.call("autonomyStatus",actorId=who)["actor"]


def setup(g,level,job="carry",external=False):
    for n in ["reserve","task"]:
        g.call("defineNeed",needId=n,capacity=100,decay=0)
        g.call("defineResource",resourceId=n,capacity=12)
        g.call("supplyTarget",targetId=n,resourceId=n,units=12,revision=1)
        g.call("defineAction",actionId=job if n=="task" else "restore",version=1,resourceId=n,units=1,
               duration=2,effects=[dict(needId=n,delta=5 if n=="task" else 80)])
    g.call("setupAutonomy",sites=[dict(siteId="here",neighbors=[],targets=["task","reserve"])])
    for a in "ab":
        g.call("bindActor",actorId=a,hostKey=a,kind="courier" if job=="carry" else "organism",capabilities=["paidWork"])
        for n in ["reserve","task"]:
            g.call("addNeed",actorId=a,needId=n,level=(level if a=="a" else 5) if n=="reserve" else 90)
        if not external or a!="a": g.call("enrollActor",actorId=a,home="here")


def compare(root,path,client,job,level,mode):
    slot=root/f"{job}{level}{mode}.sim"
    rule=goal|dict(actionId=job)
    if mode=="cost": rule["estimatedCost"]=6000
    with client(path,slot) as g:
        setup(g,level,job)
        assert g.call("setCommitment",**rule)["applied"]
        assert not g.call("setCommitment",**rule)["applied"]
        denied(g,"setCommitment",**(rule|dict(revision=2,authority="other",active=False)))
        denied(g,"setCommitment",**(rule|dict(revision=3)))
        if mode=="withdraw":
            g.call("setCommitment",**(rule|dict(revision=2,active=False)))
        if mode=="pair":
            g.call("setCommitment",**(rule|dict(goalId="second",authority="partner")))
        g.call("save")
    old=slot.read_bytes()
    traces=[]
    for budget in (1,128):
        slot.write_bytes(old)
        with client(path,slot) as g:
            trace=step(g,0,budget)
            a=actor(g)
            assert actor(g,"b")["step"]["actionId"]=="restore"
            expected="need" if level==5 else "noFeasibleGoal" if mode in ("cost","withdraw") else "commitment"
            assert a["choice"]["reason"]==expected,a
            assert a.get("step",{}).get("actionId")=={"need":"restore","commitment":job}.get(expected)
            g.call("save")
        with client(path,slot) as g:
            trace+=step(g,5,budget)
            stock=g.call("behaviorStatus",targetId="task")["stock"]
            assert stock["units"]==12-int(expected=="commitment") and stock["reserved"]==0
            if mode=="pair":
                assert [r["fulfilled"] for r in actor(g)["goals"]]==[0,0]
            trace+=step(g,8,budget)
            traces.append((trace,actor(g),g.call("behaviorStatus",targetId="task")))
            if mode=="pair": assert traces[-1][2]["stock"]["units"]==10
    assert traces[0]==traces[1]
    print("PASS",job,level,mode,expected)


def cross(root,client):
    conf=base|dict(enable=base["enable"]+["economy","workday"],
                   provides=base["provides"]+["accountIds","openingBalances","placeIds","goodIds"])
    path=root/"roster.json"
    path.write_text(json.dumps(conf))
    roster=dict(residents=[dict(actor="a",home="here",account="a")],
                routes=[dict(id="line",source="here",destination="there",good="x",employer="boss",
                             targetStock=1,batch=1,productionTicks=1,travelTicks=1,wage=3)])
    for before in (True,False):
        with client(path,root/f"work{before}.sim") as g:
            setup(g,90,external=before)
            for a in ["boss","a"]: g.call("openAccount",account=a,currency="c",amount=30)
            if before:
                g.call("setupWorkday",**roster)
                denied(g,"enrollActor",actorId="a",home="here")
                denied(g,"setCommitment",**goal)
                g.call("configure",**base)
                denied(g,"enrollActor",actorId="a",home="here")
                denied(g,"setCommitment",**goal)
            else:
                denied(g,"setupWorkday",**roster)
                g.call("setCommitment",**goal)
                denied(g,"setupWorkday",**roster)
                g.call("configure",**(conf|dict(enable=["identity","economy","workday"])))
                denied(g,"setupWorkday",**roster)
    print("PASS both directions, active and parked workday exclusions")


def labor(root,client):
    path=root/"labor.json"
    conf=base|dict(enable=base["enable"]+["commerce","economy"],provides=base["provides"]+["accountIds","openingBalances"])
    path.write_text(json.dumps(conf))
    produce=dict(kind="produce",actorId="b",other="a",eventId="paid",reference="lot",units=1,wage=1,good="made",tick=0)
    for first in [True,False]:
        with client(path,root/f"labor{first}.sim") as g:
            setup(g,90)
            for a in "ab": g.call("openAccount",account=a,currency="c",amount=10)
            g.call("trade",kind="stock",actorId="b",eventId="lot",units=3,site="here",good="x",tick=0)
            g.call("setCommitment",**goal)
            if first:
                assert g.call("trade",**produce)["applied"]
                assert not g.call("trade",**produce)["applied"]
                denied(g,"trade",**(produce|dict(eventId="twice")))
            step(g,0)
            if first:
                assert actor(g)["choice"]["reason"]=="otherWork" and "step" not in actor(g)
            else:
                denied(g,"trade",**produce)
                g.call("setCommitment",**(goal|dict(goalId="late")))
                step(g,2)
                assert "fulfilled" not in actor(g)["goals"][1]
            assert g.call("balance",accountId="a")["amount"]==10+first
    with client(path,root/"urgency.sim") as g:
        setup(g,90)
        g.call("setCommitment",**(goal|dict(end=5,period=0,importance=1,urgency=10,estimatedCost=500)))
        step(g,0)
        assert "step" not in actor(g)
        step(g,1)
        assert actor(g)["step"]["actionId"]=="carry"
    print("PASS rising urgency, nonretroactive credit and paid production collision in both orders")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"config.json"
        path.write_text(json.dumps(base))
        cross(root,GameConnection)
        labor(root,GameConnection)
        for job in ["carry","forage"]:
            for level,mode in [(90,"pair"),(5,"urgent"),(90,"cost"),(90,"withdraw")]:
                compare(root,path,GameConnection,job,level,mode)
