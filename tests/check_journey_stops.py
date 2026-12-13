"""Drive host-owned travel on a late-bound segment via the extracted client."""
import json
import hashlib
import importlib.util
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_commitments import actor, base, step
from check_habitat import edit
from check_social import denied


def start(g, mixed=False, kind="person", duration=5):
    g.call("defineResource",resourceId="goods",capacity=4)
    g.call("defineNeed",needId="n",capacity=100,decay=0)
    g.call("defineAction",actionId="use",resourceId="goods",version=1,duration=3,units=1,
           effects=[dict(needId="n",delta=95)])
    g.call("supplyTarget",targetId="t",resourceId="goods",units=4,revision=1)
    g.call("setupAutonomy",sites=[dict(siteId=s,neighbors=[],targets=["t"] if s=="B" else [])
           for s in ["A","B","other"]],execution="mixed" if mixed else "host")
    edit(g,1,"connect","A",other="B",cost=duration)
    for a in "ab":
        g.call("bindActor",actorId=a,hostKey=a,kind=kind)
        g.call("addNeed",actorId=a,needId="n",level=5)
        g.call("enrollActor",actorId=a,home="A")
    step(g,0,mixed=mixed)
    if mixed:
        e=g.call("executionStatus",actorId="a")
        g.call("setExecutor",actorId="a",sessionId=e["sessionId"],executor="host",
               batch=e["batch"],turns=e["turns"],revision=1,token=e["step"]["token"])
    return actor(g)["step"]


def segment(g):
    edit(g,2,"add","C")
    edit(g,3,"connect","A",other="C",cost=2)
    edit(g,4,"connect","C",other="B",cost=3)
    edit(g,5,"connect","A",other="B",cost=1)


def run(client,path,root,mode):
    slot=root/(mode+".sim")
    if mode=="upgrade":
        if "--prior" not in sys.argv: return
        old=root/"previous"
        with ZipFile(sys.argv[sys.argv.index("--prior")+1]) as z: z.extractall(old)
        module=importlib.util.spec_from_file_location("prior",old/"client.py")
        prior=importlib.util.module_from_spec(module)
        module.loader.exec_module(prior)
        with prior.GameConnection(path,slot) as g:
            trip=start(g)
            step(g,2)
            g.call("save")
        original=slot.read_bytes()
        with client(path,slot) as g:
            assert actor(g)["step"]==trip
            segment(g)
            g.call("stopJourney",world=base["world"],eventId="intermediate",actorId="a",revision=0,
                   token=trip["token"],origin="A",destination="B",siteId="C",tick=2,mapRevision=5,
                   reason="halt",elapsed=2)
            g.call("retireActor",world=base["world"],eventId="final",actorId="a",
                   identityRevision=1,revision=0,tick=2,reason="loss")
            g.call("save")
        valid=slot.read_bytes()
        header,raw=valid.split(b"\n",1)
        for change in ("site","retirement","missing"):
            state=json.loads(raw[32:])
            book=state["behavior"]["autonomy"]
            a=book["minds"][0]
            if change=="site": a["lastStop"]["siteId"]="B"
            if change=="retirement": a["terminal"]["loss"]["identityRevision"]=7
            if change=="missing": del book["stops"]
            altered=json.dumps(state).encode()
            slot.write_bytes(header+b"\n"+hashlib.sha256(altered).digest()+altered)
            try:
                with client(path,slot,expected_sha256=hashlib.sha256(altered).hexdigest()):
                    raise AssertionError("unexpected history "+change)
            except (ValueError,ConnectionError):
                pass
        slot.write_bytes(valid)
        with client(path,slot) as g:
            assert actor(g)["place"]=="C" and actor(g)["retiredAt"]==2
        slot.write_bytes(original)
        with prior.GameConnection(path,slot) as g:
            assert actor(g)["step"]==trip and actor(g)["place"]=="A"
        print("PASS prior in-flight slot, three rejected histories, restored new and prior generations")
        return
    if mode=="cargo":
        from check_order_recovery import test as prepare, status, receipt, accept
        with client(path,slot) as g:
            prepare(g)
            assert accept(g,*receipt(g,False))=="processed"
            step(g,2,1)
            trip=actor(g)["step"]
            assert trip["cargo"] and trip["destination"]=="next"
            edit(g,1,"add","relay")
            edit(g,2,"connect","origin",other="relay")
            edit(g,3,"connect","relay",other="next")
            before=status(g,"b")
            assert g.call("stopJourney",world=base["world"],revision=0,eventId="held",
                          tick=2,actorId="a",token=trip["token"],origin="origin",destination="next",
                          siteId="relay",mapRevision=3,reason="delay",elapsed=1)["applied"]
            denied(g,"retireActor",eventId="gone",world=base["world"],actorId="a",
                   revision=0,identityRevision=1,tick=2,reason="loss")
            assert status(g,"b")==before
            g.call("save")
        with client(path,slot) as g:
            order=status(g,"a")
            assert order["siteId"]=="relay" and order["condition"]=="done" and order["holder"]=="a"
            assert status(g,"b")==before and actor(g)["lastResult"]["step"]["cargo"]==trip["cargo"]
        print("PASS stopped with cargo, prohibited retirement, peer order intact")
        return
    mixed=mode=="mixed"
    now=5 if mode in ("due","baseline") else 2
    with client(path,slot) as g:
        trip=start(g,mixed,"carrier" if mixed else "person")
        segment(g)
        step(g,now,mixed=mixed)
        assert actor(g)["place"]=="A" and trip["destination"]=="B"
        if mode=="baseline":
            g.call("respondAutonomy",actorId="a",token=trip["token"],success=False)
            assert actor(g)["place"]=="A"
            print("BASELINE negative receipt leaves actor at A, not the physical stop C")
            return
        request=dict(world=base["world"],eventId="stop",actorId="a",revision=int(mixed),
                     token=trip["token"],origin="A",destination="B",siteId="C",tick=now,
                     mapRevision=5,reason="withdrawn",elapsed=2)
        if mixed: request["sessionId"]=g.call("executionStatus")["sessionId"]
        g.call("save")
    with client(path,slot) as g:
        if mixed:
            denied(g,"stopJourney",**request)
            request["sessionId"]=g.call("executionStatus")["sessionId"]
        before=g.call("autonomyStatus",actorId="a")
        peer=actor(g,"b")
        for bad in (dict(world="x"),dict(revision=7),dict(actorId="b"),dict(siteId="other"),
                    dict(elapsed=now+1),dict(token="wrong"),dict(origin="B"),dict(destination="C"),
                    dict(siteId="B"),dict(tick=0),dict(mapRevision=4)):
            denied(g,"stopJourney",**(request|bad))
        assert before==g.call("autonomyStatus",actorId="a")
        if mode=="retired":
            edit(g,6,"retire","C")
            denied(g,"stopJourney",**(request|dict(mapRevision=6)))
            assert actor(g)["step"]==trip
            return
        assert g.call("stopJourney",**request)["applied"]
        assert actor(g,"b")==peer
        assert g.call("autonomyStatus")["waiting"]==int(now==5)
        assert actor(g)["place"]=="C" and actor(g)["lastResult"]["kind"]=="stopped"
        assert g.call("behaviorStatus",targetId="t")["stock"]["units"]==4
        g.call("save")
    with client(path,slot) as g:
        if mixed: request["sessionId"]=g.call("executionStatus")["sessionId"]
        assert not g.call("stopJourney",**request)["applied"]
        denied(g,"stopJourney",**(request|dict(reason="other")))
        assert actor(g)["lastStop"]["elapsed"]==2
        step(g,now,mixed=mixed)
        assert actor(g)["place"]=="C" and actor(g)["step"]["dueTick"]==now+3
        assert not g.call("stopJourney",**request)["applied"]
    print("PASS",mode,"reopened at C, no B effects, peer intact, fresh trip")


def exercise(test, modes, manifest=base):
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"world.json"
        path.write_text(json.dumps(manifest))
        for mode in (["baseline"] if "--baseline" in sys.argv else modes):
            test(GameConnection,path,root,mode)


if __name__=="__main__":
    exercise(run,["early","due","mixed","retired","cargo","upgrade"])
