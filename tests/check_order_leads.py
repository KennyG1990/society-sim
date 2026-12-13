"""Exercise commitment leads competing with work on the public, extracted host."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import sys
from check_commitments import base,actor,step
from check_procedures import status,receipt,accept
from check_social import denied


def seed(g,home="A",order=0,accepts=True,access=True,stock=1,blocked=False,linked=False,revoke=False,
         delayed=False,wall=False,expired=False,stale=False,detour=False,fixed=False):
    g.call("defineNeed",needId="reserve",capacity=100,weight=3,decay=0)
    g.call("defineNeed",needId="task",capacity=100,weight=1,decay=0)
    g.call("defineResource",resourceId="r",capacity=1)
    if stock:
        g.call("supplyTarget",targetId="t",resourceId="r",units=1,revision=1)
    g.call("defineAction",actionId="use",version=1,resourceId="r",units=1,duration=2,
           effects=[dict(needId="reserve",delta=40)])
    sites=[dict(siteId="A",neighbors=["B"],targets=[]),dict(siteId="B",neighbors=["A"],targets=["t"])]
    if detour:
        sites[0]["neighbors"].append("C")
        sites.append(dict(siteId="C",neighbors=["A"],targets=[]))
    g.call("setupAutonomy",execution="host",retention=1 if stale else 100,sites=sites)
    g.call("bindActor",actorId="a",hostKey="a",kind="unit")
    for n,v in (("reserve",90),("task",100 if stale else 0)):
        g.call("addNeed",actorId="a",needId=n,level=v)
    g.call("enrollActor",actorId="a",home=home)
    g.call("setCommitment",actorId="a",goalId="g",authority="group",revision=1,actionId="use",
           targetId="t",start=2 if delayed else 0,end=4 if delayed or stale else 3,importance=80,urgency=20)
    if accepts is not None:
        f=dict(actorId="a",siteId="B",source="group",revision=1,tick=0,access=access,
               accepting=accepts,tools=[],resources=["r"])
        g.call("reportFacility",**f)
    d=dict(actorId="a",goalId="g",goalRevision=1,revision=1,tick=0,until=3,siteId="B",
           targetId="t",source="group",basis="reported")
    if delayed or stale: d.update(until=4)
    if expired: d.update(until=1)
    if wall: g.call("setPassage",**{"from":"A","to":"B","open":False,"revision":1})
    if linked:
        denied(g,"reportDirection",**d,facilityRevision=2)
        d.update(facilityRevision=1)
    assert g.call("reportDirection",**d)["applied"]
    assert not g.call("reportDirection",**d)["applied"]
    if revoke:
        g.call("reportDirection",**(d|dict(active=False,revision=2)))
    if order:
        g.call("defineProcedure",id="p",version=1,operations=[
            dict(id="finish",input="raw",output="ready",duration=2 if delayed else 1,tool="press")])
        g.call("openOrder",actorId="a",subjectId="parcel",orderId="job",procedureId="p",
               version=1,condition="raw",final="ready",quantity=1,destination="C" if detour else "A",authority="group",
               deadline=96,importance=order)
        g.call("reportFacility",actorId="a",siteId="C" if detour else "A",source="group",revision=1,tick=0,
               access=True,accepting=fixed,tools=[] if blocked else ["press"])
        if fixed:
            g.call("depositOrder",orderId="job",actorId="a",siteId="A",source="group",subjectId="parcel",
                   condition="raw",quantity=1,assignment=0,revision=1,survey=1,tick=0,readyAt=4)
    step(g,0)
    return actor(g)["choice"]["reason"]


def baseline():
    for n,params,result in [
            ("free",dict(accepts=None),"investigate"),("order",dict(order=1,accepts=None),"order"),
            ("open",dict(home="B"),"commitment"),("refusal",dict(home="B",accepts=False),"leadUnavailable")]:
        with GameConnection(path,root/(n+".sim")) as g:
            reason=seed(g,**params)
            print("BASELINE",n,reason,actor(g)["choice"].get("value"))
            assert reason==result


def recycled():
    from check_handoff import advance,change,view,reply,stock
    from autonomy import add_actor,site
    from handoff import apply_once,lookup
    db=root/"reuse.sim"
    journal=root/"scene.db"
    with GameConnection(path,db) as g:
        g.call("defineNeed",needId="n",capacity=100,decay=0)
        g.call("defineResource",resourceId="r",capacity=2)
        g.call("defineAction",actionId="use",version=1,resourceId="r",units=1,duration=2,
               effects=[dict(needId="n",delta=90)])
        g.call("supplyTarget",targetId="t",resourceId="r",revision=1,units=2)
        g.call("setupAutonomy",execution="mixed",sites=[site("nest",["away"]),site("away",["nest"],["t"])])
        for key in ("a0","a1"): add_actor(g,key,"unit","n",5)
        slots={7:"world/a0"}
        advance(g,0)
        owner=g.call("resolveActor",hostKey=slots[7])["identity"]["actorId"]
        assert owner=="a0" and view(g)["step"]["destination"]=="away"
        g.call("setExecutor",**change(view(g)))
        advance(g,1)
        old=view(g)
        assert old["waiting"]
        assert apply_once(journal,"paired",old,True)==(True,1)
        g.call("save")
        slots.clear()
    with GameConnection(path,db) as g:
        slots[7]="world/a1"
        replacement=g.call("resolveActor",hostKey=slots[7])["identity"]["actorId"]
        assert replacement=="a1"
        before=view(g,replacement)
        current=view(g)
        assert current["sessionId"]!=old["sessionId"] and current["step"]==old["step"]
        denied(g,"respondExecution",**reply(old))
        denied(g,"respondExecution",**(reply(current)|dict(actorId=replacement)))
        assert view(g,replacement)==before and view(g)==current
        assert lookup(journal,"paired",current)==(True,1)
        confirm=reply(current)
        assert g.call("respondExecution",**confirm)==g.call("respondExecution",**confirm)
        assert view(g,replacement)==before and actor(g,owner)["place"]=="away"
        assert apply_once(journal,"paired",old,False)==(True,1)
        assert stock(g)[0]==2
    print("PASS synthetic scene unload, recycled handle, old callback denied, paired marker reconciled once")


def run():
    for name,options,want in [
        ("urgent",dict(order=1),"investigate"),("local",dict(home="B",accepts=False),"commitment"),
        ("adjacent",dict(accepts=False,linked=True),"investigate"),("higher",dict(order=95),"order"),
        ("noTool",dict(order=90,blocked=True),"investigate"),("access",dict(order=1,access=False),"order"),
        ("revoked",dict(order=1,revoke=True),"order"),("empty",dict(home="B",stock=0),None),
        ("denied",dict(home="B",access=False),None),("wall",dict(order=1,wall=True),"order"),
        ("expired",dict(order=1,expired=True),"order"),
        ("delayed",dict(order=1,delayed=True),"awaitDeparture"),
        ("detour",dict(order=1,delayed=True,detour=True),"awaitDeparture"),
        ("fixed",dict(order=1,fixed=True),"investigate"),
        ("stale",dict(stale=True,home="B",access=False),None)]:
        with GameConnection(path,root/(name+".sim")) as g:
            reason=seed(g,**options)
            if want: assert reason==want,(name,reason,actor(g))
            else: assert reason not in ("investigate","commitment"),(name,reason)
            if reason=="investigate": assert actor(g)["step"]["destination"]=="B"
            if name=="fixed":
                assert "cargo" not in actor(g)["step"] and status(g)["deposit"]["siteId"]=="A"
            if name=="stale":
                step(g,1)
                assert actor(g)["choice"]["reason"]=="commitment"
            if name in ("delayed","detour"):
                g.call("save")
                step(g,1)
                assert actor(g)["choice"]["reason"]=="investigate"
    print("PASS 15 paired order, access, evidence and priority cases")
    db=root/"resume.sim"
    with GameConnection(path,db) as g:
        assert seed(g,order=1,accepts=False,linked=True)=="investigate"
        step(g,1)
        before=actor(g)["step"]
        assert before["cargo"] and "actionId" not in before
        assert status(g)["condition"]=="raw" and not status(g).get("pending")
        g.call("save")
    with GameConnection(path,db) as g:
        assert actor(g)["step"]==before
        for at in (1,3,4):
            step(g,at)
            args=dict(actorId="a",token=actor(g)["step"]["token"],success=True)
            denied(g,"respondAutonomy",**(args|dict(token="another")))
            assert g.call("respondAutonomy",**args)==g.call("respondAutonomy",**args)
            denied(g,"respondAutonomy",**(args|dict(success=False)))
            assert status(g)["order"]["subjectId"]=="parcel" and status(g)["completed"]==0
        assert g.call("behaviorStatus",targetId="t")["stock"]["units"]==0
        step(g,5)
        assert accept(g,*receipt(g,False))=="processed"
        assert status(g)["completed"]==1 and status(g)["blocker"]=="destinationFull",status(g)
        g.call("save")
    with GameConnection(path,db) as g:
        g.call("reportFacility",actorId="a",siteId="A",source="group",revision=2,tick=5,
               access=True,accepting=True,tools=["press"])
        step(g,6)
        assert accept(g,*receipt(g,False))=="delivered"
        assert status(g)["completed"]==1
    print("PASS same cargo across reconnect, duty tick 3, processed once, refusal and delivery tick 6")
    recycled()


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"leads.json"
        path.write_text(json.dumps(base))
        if "--baseline" in sys.argv: baseline()
        else: run()
