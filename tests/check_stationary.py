"""Real packaged adapter. Fixed-site work, delayed pickup and handoff."""
from pathlib import Path
import sys,json
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_commitments import base,actor,step
from check_social import denied
from check_procedures import status,receipt,accept


def survey(g,who,revision,access=True):
    g.call("reportFacility",actorId=who,siteId="s",source="observer",revision=revision,
           tick=g.call("autonomyStatus")["tick"],tools=[],access=access,accepting=True)


def prepare(g,item,retention=100):
    g.call("defineNeed",needId="reserve",capacity=100,decay=0)
    g.call("defineResource",resourceId="power",capacity=10)
    g.call("supplyTarget",targetId="supply",resourceId="power",units=8,revision=1)
    g.call("defineAction",actionId="rest",duration=1,resourceId="power",units=1,
           effects=[dict(needId="reserve",delta=95)],version=1)
    g.call("setupAutonomy",execution="host",retention=retention,sites=[
        dict(siteId="s",neighbors=["t"],targets=[]),dict(siteId="t",neighbors=["s"],targets=["supply"])])
    for who in "ab":
        g.call("bindActor",actorId=who,hostKey=who,kind="agent")
        g.call("addNeed",actorId=who,needId="reserve",level=20 if who=="a" else 100)
        g.call("enrollActor",actorId=who,home="s" if who=="a" else "t")
        survey(g,who,1)
    g.call("defineProcedure",id="p",version=1,operations=[dict(id="process",input="raw",output="final",duration=1)])
    cargo=dict(orderId="job",actorId="a",subjectId=item,quantity=2,condition="final",source="observer")
    g.call("openOrder",**cargo,authority="owner",deadline=50,procedureId="p",version=1,final="final",destination="s")
    data=cargo|dict(assignment=0,siteId="s",survey=1,tick=0,revision=1)
    deposit=data|dict(readyAt=2)
    for err in [dict(quantity=1),dict(actorId="b"),dict(source="owner"),dict(survey=2),dict(siteId="t")]:
        denied(g,"depositOrder",**(deposit|err))
    assert g.call("depositOrder",**deposit)["applied"]
    assert not g.call("depositOrder",**deposit)["applied"]
    pickup=data|dict(depositRevision=1,state="ready")
    denied(g,"reportPickup",**pickup)
    assert status(g)["blocker"]=="observation"
    g.call("reportPickup",**(pickup|dict(state="waiting")))
    assert status(g)["blocker"]=="waiting"
    step(g,1,1)
    assert actor(g)["step"]["destination"]=="t" and not actor(g)["step"].get("cargo")
    return deposit,pickup


def respond(g,who):
    m=actor(g,who)
    assert m["waiting"],m
    g.call("respondAutonomy",actorId=who,token=m["step"]["token"],success=True)


def test(root,item,change):
    path=root/(item+str(change)+".sim")
    transfer=dict(orderId="job",actorId="a",recipient="b",authority="owner",revision=1)
    with GameConnection(cfg,path) as g:
        deposit,pickup=prepare(g,item)
        g.call("save")
    with GameConnection(cfg,path) as g:
        if change:
            assert g.call("transferOrder",**transfer)["applied"]
            assert not g.call("transferOrder",**transfer)["applied"]
            g.call("save")
    who="b" if change else "a"
    with GameConnection(cfg,path) as g:
        respond(g,"a")
        assert actor(g)["place"]=="t"
        s=status(g)
        assert s["siteId"]=="s" and s["assignee"]==who and not s.get("holder") and not s.get("physicalHolder")
        denied(g,"reviseHabitat",revision=1,kind="retire",siteId="s")
        denied(g,"returnOrder",orderId="job",actorId=who,authority="owner",assignment=int(change),
               siteId="t",subjectId=item,quantity=2,condition="final")
        step(g,2)
        assert actor(g)["step"]["actionId"]=="rest"
        respond(g,"a")
        p=pickup|dict(tick=2,actorId=who,assignment=int(change),revision=1 if change else 2)
        for err in [dict(assignment=2),dict(depositRevision=2),dict(tick=1),dict(source="owner"),dict(quantity=3)]:
            denied(g,"reportPickup",**(p|err))
        g.call("reportPickup",**(p|dict(state="missing")))
        assert status(g)["blocker"]=="missing"
        survey(g,who,2,False)
        assert status(g)["blocker"]=="access"
        survey(g,who,3)
        assert status(g)["blocker"]=="observation"
        p.update(revision=p["revision"]+1,survey=3)
        assert g.call("reportPickup",**p)["applied"]
        assert not g.call("reportPickup",**p)["applied"]
        step(g,3)
        assert actor(g,who)["step"]["destination"]=="s"
        respond(g,who)
        step(g,4)
        assert actor(g,who)["step"]["purpose"]=="collect"
        op,r=receipt(g,False,who)
        g.call("save")
    unknown=path.read_bytes()
    with GameConnection(cfg,path) as g:
        assert status(g)["pending"]["pickup"]==p
        denied(g,"transferOrder",**(transfer|dict(actorId=who,recipient="a" if change else "b",revision=2 if change else 1)))
        denied(g,op,**(r|dict(actorId="a" if change else "b")))
        g.call("reportPickup",**(p|dict(revision=p["revision"]+1,tick=4,state="missing")))
        g.call("save")
    with GameConnection(cfg,path) as g:
        denied(g,op,**r)
        assert accept(g,*receipt(g,False,who,"unavailable"))=="refused"
        assert status(g)["deposit"]==deposit
    path.write_bytes(unknown)
    with GameConnection(cfg,path) as g:
        step(g,6)
        assert status(g)["pending"]["pickup"]==p
        assert accept(g,op,r)=="collected"
        assert status(g)["completed"]==0 and status(g)["physicalHolder"]==who
        denied(g,"depositOrder",**(deposit|dict(tick=6,readyAt=6,actorId=who,assignment=int(change),survey=3)))
        g.call("save")
    with GameConnection(cfg,path) as g:
        assert g.call(op,**r)["kind"]=="collected"
        step(g,7)
        assert accept(g,*receipt(g,False,who))=="delivered"
        assert not status(g).get("physicalHolder")
        g.call("save")
    with GameConnection(cfg,path) as g:
        assert status(g)["status"]=="delivered"
    print("PASS",item,"transfer" if change else "return","rest, reopen, stale and concurrent pickups, one delivery")


def recovery(root):
    path=root/"expired.sim"
    with GameConnection(cfg,path) as g:
        d,p=prepare(g,"item")
        respond(g,"a")
        step(g,2)
        respond(g,"a")
        step(g,3)
        respond(g,"a")
        step(g,51)
        assert status(g)["blocker"]=="deadline"
        back={k:d[k] for k in ("orderId","actorId","subjectId","quantity","condition","siteId","assignment")}
        back.update(authority="owner",depositRevision=1,reclaimedBy="observer")
        for err in (dict(depositRevision=2),dict(siteId="t"),dict(reclaimedBy="wrong")):
            denied(g,"returnOrder",**(back|err))
        assert g.call("returnOrder",**back)["applied"]
        g.call("save")
    with GameConnection(cfg,path) as g:
        assert status(g)["status"]=="returned" and not g.call("returnOrder",**back)["applied"]
    with GameConnection(cfg,root/"brief.sim") as g:
        d,p=prepare(g,"item",1)
        respond(g,"a")
        step(g,2)
        respond(g,"a")
        step(g,3)
        respond(g,"a")
        survey(g,"a",2)
        g.call("reportPickup",**(p|dict(tick=3,revision=2,survey=2)))
        step(g,4)
        assert accept(g,*receipt(g,False))=="collected"
    print("PASS owner reclaim after expiry and single-tick retention")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        recovery(root)
        for item in ("sample","freight"):
            for change in (False,True): test(root,item,change)
