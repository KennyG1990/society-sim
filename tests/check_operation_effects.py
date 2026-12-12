"""Confirmed operations use the same needs and clock as ordinary recovery."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import sys
from zipfile import ZipFile
from check_commitments import base,step,actor
from check_procedures import status,receipt,accept,survey,stock
from check_social import denied


def levels(g,who="a"):
    return {r["needId"]:r["level"] for r in g.call("behaviorStatus",actorId=who)["levels"]}


def setup(g,name,initial=90,decay=0):
    for need in (name,"experience"):
        g.call("defineNeed",needId=need,capacity=100,decay=decay if need==name else 0)
    for r in ("supplies","rest"):
        g.call("defineResource",resourceId=r,capacity=8)
        g.call("supplyTarget",targetId="supply" if r=="supplies" else r,resourceId=r,units=8,revision=1)
    g.call("defineAction",actionId="recover",resourceId="rest",units=1,duration=1,version=1,
           effects=[dict(needId=name,delta=90)])
    g.call("setupAutonomy",execution="host",sites=[dict(siteId="s",neighbors=[],targets=["supply","rest"])])
    for who in "ab":
        g.call("bindActor",hostKey=who,actorId=who,kind=name)
        for need,value in [(name,initial if who=="a" else 100),("experience",95)]:
            g.call("addNeed",actorId=who,needId=need,level=value)
        g.call("enrollActor",actorId=who,home="s",threshold=50)
    op=dict(id="process",input="raw",output="finished",duration=2,resource="supplies",units=1)
    cost=dict(needId=name,delta=-70)
    for invalid in ([cost,cost],[dict(needId=name,delta=101)],[dict(needId="undefined",delta=-70)],[]):
        denied(g,"defineProcedure",id="p",version=1,operations=[op|dict(effects=invalid)])
    alternatives=[op|dict(id="unavailable",tool="absent")] if initial==60 else []
    g.call("defineProcedure",id="p",version=1,operations=alternatives+[op|dict(effects=[cost,dict(needId="experience",delta=9)])])
    g.call("openOrder",actorId="a",orderId="job",subjectId="package",quantity=3,condition="raw",final="finished",
           procedureId="p",version=1,destination="s",authority="local",deadline=40)
    survey(g,"a",1)
    survey(g,"b",1)


def respond_recovery(g):
    s=actor(g)["step"]
    assert s["actionId"]=="recover"
    g.call("respondAutonomy",actorId="a",token=s["token"],success=True)


def test(root,name):
    path=root/(name+".sim")
    with GameConnection(cfg,path) as g:
        setup(g,name)
        g.call("save")
    original=path.read_bytes()
    for branch in ("accepted","refused","transfer"):
        path.write_bytes(original)
        who="b" if branch=="transfer" else "a"
        with GameConnection(cfg,path) as g:
            if who=="b": g.call("transferOrder",orderId="job",actorId="a",recipient="b",authority="local",revision=1)
            step(g,2,1)
            assert stock(g)==(8,3)
            assert levels(g)[name]==90
            g.call("save")
        with GameConnection(cfg,path) as g:
            op,r=receipt(g,False,who)
            denied(g,op,**(r|dict(work=r["work"]|dict(witness="b"))))
            assert levels(g)[name]==90 and stock(g)==(8,3)
            if branch=="refused":
                accept(g,*receipt(g,False,who,"interrupted"))
                assert levels(g)[name]==90 and stock(g)==(8,0)
                continue
            assert accept(g,op,r)=="processed"
            assert levels(g,who)=={name:30 if who=="b" else 20,"experience":100}
            assert stock(g)==(5,0)
            g.call("save")
        with GameConnection(cfg,path) as g:
            assert g.call(op,**r)["kind"]=="processed"
            assert levels(g)[name]==(90 if who=="b" else 20)
            step(g,3,1)
            selected=actor(g,who)
            assert selected["choice"]["tick"]==2
            if who=="a":
                assert selected["step"]["actionId"]=="recover" and selected["choice"]["value"]==6400
                respond_recovery(g)
                step(g,4,1)
                assert accept(g,*receipt(g,False))=="delivered"
                assert levels(g)[name]==100
            else:
                assert selected["step"]["purpose"]=="deliver" and selected["choice"]["value"]==5000
                assert accept(g,*receipt(g,False,who))=="delivered"
    with GameConnection(cfg,root/(name+"low.sim")) as g:
        setup(g,name,60)
        assert status(g)["blocker"]=="equipment"  # the other operation still needs recovery
        step(g,1)
        respond_recovery(g)
        step(g,3)
        assert accept(g,*receipt(g,False))=="processed"
        assert levels(g)[name]==30
    with GameConnection(cfg,root/(name+"late.sim")) as g:
        setup(g,name,75,1)
        step(g,2)
        step(g,8)
        op,r=receipt(g,False)
        denied(g,op,**r)
        assert stock(g)==(8,3) and levels(g)[name]==67
        accept(g,*receipt(g,False,failure="interrupted"))
        assert stock(g)==(8,0) and levels(g)[name]==67
    print("PASS",name,"3 units one charge, transfer, refusal, reopen, late decay, recovery before and after")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        for name in ("charge","stamina"): test(root,name)
