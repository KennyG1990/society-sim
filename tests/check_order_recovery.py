"""Negative controls, scarcity and restart under the packaged public API."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import hashlib
import json
import sys
from check_commitments import base,step,actor
from check_procedures import receipt,accept,stock,status
from check_social import denied


def test(g):
    g.call("defineNeed",needId="energy",capacity=100,decay=0)
    g.call("defineResource",resourceId="r",capacity=100)
    g.call("supplyTarget",targetId="supply",resourceId="r",units=1,revision=1)
    g.call("setupAutonomy",execution="host",sites=[dict(siteId="origin",neighbors=["next"],targets=["supply"]),
                                                     dict(siteId="next",neighbors=["origin"],targets=[])])
    g.call("defineProcedure",id="make",version=1,operations=[
        dict(id="assemble",input="part",output="done",resource="r",units=1,duration=1,end=3),
        dict(id="recover",input="altered",output="done",duration=2)])
    for who in "ab":
        g.call("bindActor",actorId=who,hostKey=who,kind="agent")
        g.call("addNeed",actorId=who,needId="energy",level=100)
        g.call("enrollActor",actorId=who,home="origin")
        g.call("setRouteLearning",actorId=who,revision=1,context="plain")
        g.call("openOrder",orderId=who,actorId=who,subjectId="part-"+who,quantity=1,procedureId="make",
               version=1,condition="part",final="done",destination="next",authority="principal",source="sensor",deadline=8)
        for site in ("origin","next"):
            f=dict(actorId=who,siteId=site,tick=0,access=True,accepting=True,tools=[],revision=1)
            denied(g,"reportFacility",source="principal",**f)
            g.call("reportFacility",source="sensor",**f)
    step(g,1,1)
    assert stock(g)==(1,1) and status(g,"b")["blocker"]=="stock"
    g.call("save")


def corrupt(path):
    header,raw=path.read_bytes().split(b"\n",1)
    data=json.loads(raw[32:])
    data["behavior"]["autonomy"]["minds"][0]["lastReceipt"]["work"]["quantity"]=8
    payload=json.dumps(data).encode()
    path.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
    try:
        with GameConnection(cfg,path,expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Contradictory receipt accepted")
    except ValueError as e:
        assert "behavior" in str(e)
    print("PASS inconsistent last proof rejected despite recomputed file checksum")


def run(path):
    with GameConnection(cfg,path) as g: test(g)
    saved=path.read_bytes()
    for branch in ("late","changed","normal","unload"):
        path.write_bytes(saved)
        with GameConnection(cfg,path) as g:
            if branch=="late":
                step(g,9)
                denied(g,receipt(g,False)[0],**receipt(g,False)[1])
                assert accept(g,*receipt(g,False,failure="interrupted"))=="refused"
                assert stock(g)==(1,0) and status(g,"a")["blocker"]=="deadline"
                r=dict(orderId="a",actorId="a",authority="principal",assignment=0,siteId="origin",
                       subjectId="part-a",quantity=1,condition="part")
                denied(g,"returnOrder",**(r|dict(assignment=1)))
                assert g.call("returnOrder",**r)["applied"]
                assert not g.call("returnOrder",**r)["applied"]
                g.call("save")
            else:
                if branch=="changed":
                    op,r=receipt(g,False,failure="changed")
                    r["work"]["condition"]="done"
                    denied(g,op,**r)
                    r["work"]["condition"]="altered"
                    assert accept(g,op,r)=="refused"
                    assert stock(g)==(1,0)
                    step(g,3,1)
                    assert status(g,"a")["pending"]["operation"]=="recover"
                assert accept(g,*receipt(g,False))=="processed"
                t=3 if branch=="changed" else 1
                step(g,t+1,1)
                assert actor(g)["step"]["destination"]=="next"
                assert status(g,"a")["siteId"]=="origin" and stock(g)[0]==int(branch=="changed")
                g.call("save")
        with GameConnection(cfg,path) as g:
            if branch=="late":
                assert status(g,"a")["status"]=="returned" and stock(g)==(1,0)
                print("PASS late success refused, inputs released, authorized return survived restart")
                continue
            travel=dict(actorId="a",token=actor(g)["step"]["token"],success=branch!="unload")
            g.call("respondAutonomy",**travel)
            assert status(g,"a")["siteId"]==("origin" if branch=="unload" else "next")
            if branch=="unload":
                assert status(g,"a")["condition"]=="done" and stock(g)==(0,0)
                print("PASS blocked crossing after unload retained processed subject at origin")
                continue
            step(g,t+2,1)
            assert accept(g,*receipt(g,False))=="delivered"
            assert status(g,"a")["completed"]==1 and status(g,"a")["siteId"]=="next"
            print("PASS",branch,"contention, unseen destination, custody, delivery")
            g.call("save")
        corrupt(path)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        run(root/"trial.sim")
