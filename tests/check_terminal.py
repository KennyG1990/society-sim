"""Permanent loss uses the host's existing settlement and identity authorities."""
import json
from check_journey_stops import exercise, start
from check_commitments import actor, step, base
from check_social import denied
from check_cooperation import MANIFEST,policy


def parked(client,path,root):
    path.write_text(json.dumps(MANIFEST))
    slot=root/"parked.sim"
    with client(path,slot) as g:
        g.call("setupAutonomy",sites=[dict(siteId="s",neighbors=[],targets=[])],execution="host")
        g.call("defineNeed",needId="charge",capacity=100,decay=0)
        g.call("bindActor",actorId="a",hostKey="a",kind="member")
        g.call("openAccount",account="a",amount=10,currency="coin")
        g.call("addNeed",actorId="a",needId="charge",level=50)
        g.call("enrollActor",actorId="a",home="s")
        g.call("setCooperation",**policy("a"))
        g.call("configure",**(MANIFEST|dict(enable=MANIFEST["enable"][1:])))
        r=dict(world="local",actorId="a",identityRevision=1,revision=0,eventId="retired",tick=0,reason="loss")
        denied(g,"retireActor",**r)
        assert actor(g).get("retiredAt") is None
        g.call("configure",**MANIFEST)
        assert g.call("retireActor",**r)["applied"]
        g.call("save")
    with client(path,slot) as g:
        assert actor(g)["retiredAt"]==0 and not g.call("retireActor",**r)["applied"]
    print("PASS parked cooperation refuses loss, active policy removed, restart")


def unanswered(client,path,root,kind):
    # Nobody can answer the step of a lost actor. One call ends both, on the way and at work, and the peer goes on.
    mixed=kind.startswith("mixed")
    works=kind.endswith("Work")
    slot=root/(kind+".sim")
    with client(path,slot) as g:
        start(g,mixed,kind,1)
        step(g,1,mixed=mixed)
        def session(): return dict(sessionId=g.call("executionStatus")["sessionId"]) if mixed else {}
        if works:
            g.call("respondExecution" if mixed else "respondAutonomy",actorId="a",token=actor(g)["step"]["token"],success=True,
                   **(session()|dict(revision=1) if mixed else {}))
            step(g,2,mixed=mixed)
        tick=g.call("autonomyStatus")["tick"]
        lost=actor(g)["step"]
        assert (lost.get("actionId")=="use")==works
        r=dict(eventId="loss",actorId="a",identityRevision=1,world=base["world"],revision=int(mixed),tick=tick,reason="lost",openStep="unknown")
        stock=g.call("behaviorStatus",targetId="t")["stock"]
        held=stock["reserved"]
        peer=actor(g,"b")
        denied(g,"retireActor",**({k:v for k,v in r.items() if k!="openStep"}|session()))
        denied(g,"retireActor",**(r|session()|dict(openStep="arrived")))
        if mixed: denied(g,"retireActor",**r)
        assert actor(g)["step"]==lost and g.call("behaviorStatus",targetId="t")["stock"]==stock
        assert g.call("retireActor",**(r|session()))["applied"]
        after=g.call("behaviorStatus",targetId="t")["stock"]
        assert after["units"]==stock["units"] and after["reserved"]==held-int(works),(stock,after)
        assert actor(g,"b")==peer
        g.call("save")
    with client(path,slot) as g:
        snap=actor(g)
        assert snap["retiredAt"]==tick and "step" not in snap and snap["terminal"]["loss"]["openStep"]=="unknown"
        assert snap["lastResult"]["kind"]=="unknown" and snap["lastResult"]["step"]==lost
        assert not g.call("retireActor",**(r|session()))["applied"]
        assert all(e["actorId"]=="b" for e in step(g,tick+1,mixed=mixed)) and actor(g)==snap
    print("PASS",kind,"an unanswered step ends with its lost actor, nothing is used up")


def run(client,path,root,kind):
    if kind=="parked": return parked(client,path,root)
    if "Trip" in kind or "Work" in kind: return unanswered(client,path,root,kind)
    slot=root/(kind+".sim")
    mixed=kind=="machine"
    with client(path,slot) as g:
        start(g,mixed,kind,1)
        step(g,1,mixed=mixed)
        r=dict(eventId="loss",actorId="a",identityRevision=1,world=base["world"],
               revision=int(mixed),tick=1,reason="endOfLife" if not mixed else "decommissioned")
        if mixed:
            r["sessionId"]=g.call("executionStatus")["sessionId"]
        if kind=="baseline":
            denied(g,"retireActor",**r)
            assert actor(g)["waiting"]
            print("BASELINE no terminal operation for a host actor")
            return
        def resolve(success):
            op="respondExecution" if mixed else "respondAutonomy"
            fields={k:r[k] for k in ("sessionId","revision")} if mixed else {}
            return g.call(op,actorId="a",token=actor(g)["step"]["token"],success=success,**fields)
        denied(g,"retireActor",**r)
        assert actor(g)["waiting"]
        resolve(True)
        step(g,1,mixed=mixed)
        assert actor(g)["step"]["actionId"]=="use"
        step(g,4,mixed=mixed)
        r["tick"]=4
        stock=g.call("behaviorStatus",targetId="t")["stock"]
        assert stock["reserved"]>0
        denied(g,"retireActor",**r)
        assert g.call("behaviorStatus",targetId="t")["stock"]==stock
        resolve(kind=="machine")
        peer=actor(g,"b")
        before=g.call("behaviorStatus",targetId="t")["stock"]
        for wrong in (dict(tick=3),dict(identityRevision=2),dict(revision=3),dict(world="wrong")):
            denied(g,"retireActor",**(r|wrong))
        assert g.call("retireActor",**r)["applied"]
        assert actor(g,"b")==peer
        assert actor(g)["retiredAt"]==4
        assert g.call("behaviorStatus",targetId="t")["stock"]==before
        g.call("save")
    with client(path,slot) as g:
        if mixed:
            denied(g,"retireActor",**r)
            r["sessionId"]=g.call("executionStatus")["sessionId"]
        assert not g.call("retireActor",**r)["applied"]
        denied(g,"retireActor",**(r|dict(reason="different")))
        snap=actor(g)
        denied(g,"setCommitment",actorId="a",revision=1,authority="s",goalId="later",
               actionId="use",start=5,end=12,importance=50)
        denied(g,"trade",actorId="a",eventId="late",kind="stock",tick=4,site="B",good="x",units=1)
        denied(g,"bindActor",actorId="a",kind="replacement",hostKey="a",expectedRevision=1)
        if not mixed:
            g.call("respondAutonomy",actorId="b",token=peer["step"]["token"],success=True)
        events=step(g,max(10,peer["due"]),mixed=mixed)
        assert events and all(e["actorId"]=="b" for e in events),(peer,events)
        assert actor(g)==snap
        g.call("save")
    with client(path,slot) as g:
        assert actor(g)==snap
    print("PASS",kind,"pending trip and indivisible step refused, terminal once, peer continued")


if __name__=="__main__":
    exercise(run,["organism","machine","hostTrip","hostWork","mixedTrip","mixedWork","parked"],base|dict(enable=base["enable"]+["commerce"]))
