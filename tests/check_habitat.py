"""A changing map through a real adapter, including a rewind in transit."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import hashlib
import json
import sys
from check_commitments import actor,step,base
from check_social import denied


def edit(g,revision,kind,siteId,**extras):
    r=dict(revision=revision,kind=kind,siteId=siteId,**extras)
    assert g.call("reviseHabitat",**r)["applied"]
    assert not g.call("reviseHabitat",**r)["applied"]


def known(g,site,a="a"):
    return g.call("knownSite",actorId=a,siteId=site)


def setup(g,kind,mixed=False):
    g.call("defineResource",resourceId=kind,capacity=4)
    g.call("defineNeed",needId="n",capacity=100,decay=0)
    g.call("defineAction",actionId="use",resourceId=kind,version=1,duration=3,units=4,effects=[dict(needId="n",delta=95)])
    g.call("setupAutonomy",sites=[dict(siteId=s,neighbors=[],targets=[]) for s in ["base","other"]],
           execution="mixed" if mixed else "sim")
    for a in "ab":
        g.call("bindActor",actorId=a,hostKey=a,kind=kind)
        g.call("addNeed",actorId=a,needId="n",level=5)
        g.call("enrollActor",actorId=a,home="base" if a=="a" else "other")
    step(g,0,mixed=mixed)
    g.call("supplyTarget",targetId="t",resourceId=kind,units=4,revision=1)
    edit(g,1,"add",kind)
    denied(g,"reviseHabitat",kind="add",siteId="x",revision=1)
    denied(g,"reviseHabitat",kind="connect",siteId="base",other=kind,cost=0,revision=2)
    edit(g,2,"connect","base",other=kind,cost=3)
    edit(g,3,"attach",kind,other="t")
    denied(g,"reviseHabitat",kind="attach",siteId="other",other="t",revision=4)
    assert known(g,kind)["state"]==known(g,kind,"b")["state"]=="unknown"
    step(g,1,mixed=mixed)
    trip=actor(g)["step"]
    assert trip["dueTick"]==4 and trip["destination"]==kind
    assert known(g,kind)["travelTicks"]==3 and known(g,kind,"b")["state"]=="unknown"
    return trip


def run(kind):
    slot=root/(kind+".sim")
    with GameConnection(path,slot) as g:
        setup(g,kind)
        g.call("save")
    start=slot.read_bytes()
    for branch in ["retire","disconnect","detach","arrive"]:
        slot.write_bytes(start)
        with GameConnection(path,slot) as g:
            if branch=="retire": edit(g,4,"retire",kind)
            if branch=="disconnect": edit(g,4,"disconnect","base",other=kind)
            if branch=="arrive": edit(g,4,"connect","base",other=kind,cost=8)
            assert known(g,kind)["travelTicks"]==3
            g.call("save")
        with GameConnection(path,slot) as g:
            events=step(g,4,1)
            assert known(g,kind,"b")["state"]=="unknown"
            if branch in ("retire","disconnect"):
                assert actor(g)["place"]=="base" and any(e["kind"]=="blocked" for e in events)
                assert known(g,kind)["state"]==("removed" if branch=="retire" else "unreachable")
                if branch=="disconnect":
                    edit(g,5,"connect","base",other=kind,cost=2)
                    step(g,5)
                    assert actor(g)["step"]["dueTick"]==7
                continue
            assert actor(g)["place"]==kind
            assert g.call("behaviorStatus",targetId="t")["stock"]["reserved"]==4
            if branch=="detach":
                denied(g,"reviseHabitat",revision=4,kind="retire",siteId=kind)
                edit(g,4,"detach",kind,other="t")
            step(g,7)
            s=g.call("behaviorStatus",targetId="t")["stock"]
            assert s["units"]==(4 if branch=="detach" else 0) and s["reserved"]==0
            if branch=="detach":
                edit(g,5,"attach",kind,other="t")
                step(g,11)
                assert g.call("behaviorStatus",targetId="t")["stock"]["units"]==0
            g.call("save")
        with GameConnection(path,slot) as g:
            assert known(g,kind)["state"]=="here"
    print("PASS",kind,"private map, interrupted trip, reconnect, retirement, repricing, detachment, paired restore")


def weighted():
    with GameConnection(path,root/"weight.sim") as g:
        setup(g,"first")
        edit(g,4,"disconnect","base",other="first")
        edit(g,5,"connect","base",other="first",cost=8)
        edit(g,6,"add","z")
        edit(g,7,"connect","base",other="z",cost=2)
        step(g,5)
        assert actor(g)["place"]=="base" and actor(g)["step"]["destination"]=="z"
        assert actor(g)["step"]["dueTick"]==6 and known(g,"first")["travelTicks"]==8
        assert known(g,"z","b")["state"]=="unknown"
    print("PASS shorter route, reconnect cannot authorize old crossing")


def damaged():
    slot=root/"bad.sim"
    with GameConnection(path,slot) as g:
        setup(g,"station")
        step(g,4)
        edit(g,4,"detach","station",other="t")
        g.call("save")
    header,raw=slot.read_bytes().split(b"\n",1)
    data=json.loads(raw[32:])
    data["behavior"]["autonomy"]["minds"][0]["step"]["mapRevision"]=4
    payload=json.dumps(data).encode()
    slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
    try:
        with GameConnection(path,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Altered action revision accepted")
    except ValueError as error:
        assert "Orphan action" in str(error) or "behavior" in str(error)
    print("PASS recomputed checkpoint cannot retarget a reservation")


def host():
    with GameConnection(path,root/"host.sim") as g:
        trip=setup(g,"pier",True)
        o=switch(g,"a","host")
        edit(g,4,"retire","pier")
        step(g,4,mixed=True)
        reply=dict(sessionId=o["sessionId"],revision=o["revision"],actorId="a",token=trip["token"])
        denied(g,"respondExecution",**reply,success=True)
        assert actor(g)["waiting"]
        assert g.call("respondExecution",**reply,success=False)["kind"]=="blocked"
        assert actor(g)["place"]=="base"
    print("PASS rejected conflicting arrival, retained unresolved trip")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from handoff import switch
        path=root/"config.json"
        path.write_text(json.dumps(base))
        run("flower")
        run("dock")
        weighted()
        damaged()
        host()
