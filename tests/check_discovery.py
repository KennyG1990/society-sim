"""No generated answers are sent to the engine as definitions."""
from pathlib import Path
from tempfile import TemporaryDirectory
import json
import sys
from zipfile import ZipFile
from check_social import denied


def submit(g,name,index,x,y,observer="a"):
    packet=dict(eventId=f"{name}-{index}",study=name,actorId=observer,input=x,output=y)
    if index==0: packet.update(mode="compare")
    assert g.call("measure",**packet)["applied"]
    assert not g.call("measure",**packet)["applied"]
    denied(g,"measure",**(packet | dict(output=y+1)))


def discover(g,name,law,family,origin,target):
    seen=set()
    for i in range(12):
        if i:
            s=g.call("studyStatus",study=name,input=target)
            x=s["nextInput"]
            if s["status"]=="replicated":
                assert s["candidates"]==[family] and s["prediction"]==law(target),s
                assert s["author"]=="a" and s["replicator"]=="b" and i>=6
                return s
            if s["status"]=="comparing":
                assert "prediction" not in s and len(s["candidates"])>=2
            replica=s["status"]=="awaitingReplication"
            denied(g,"measure",actorId="a" if replica else "b",eventId="wrong",study=name,input=x,output=law(x))
            assert g.call("studyStatus",study=name,input=target)==s
        else:
            x=origin
            replica=False
        assert x not in seen
        seen.add(x)
        submit(g,name,i,x,law(x),"b" if replica else "a")
    raise AssertionError((name,s))


def run():
    samples=[
        ("flat",lambda x:12,"difference-0",5,-50),
        ("drift",lambda x:3*x+7,"difference-1",-9,20),
        ("acceleration",lambda x:2*x*x-3*x+17,"difference-2",2,19),
        ("curve",lambda x:x**3+3*x-7,"difference-3",-2,15),
        ("two",lambda x:[8,3][x%2],"period-2",0,-17),
        ("three",lambda x:[1,3,8][x%3],"period-3",-4,18),
        ("four",lambda x:[0,1,4,9][x%4],"period-4",0,19),
        ("backwards",lambda x:(1000000-x)**2,"difference-2",1000000,999988)]
    with GameConnection(path,db) as g:
        for a in "abc":
            g.call("bindActor",actorId=a,hostKey=a,kind="observer",capabilities=["witness"])
        denied(g,"measure",actorId="a",eventId="n",study="flat",input=0,output=0,mode="invent")
        for name,start,direction in [("upper",500000,1),("lower",500001,-1)]:
            for i in range(5):
                submit(g,name,i,start+direction*i,7 if i<4 else 8)
            assert g.call("studyStatus",study=name)["nextInput"]==start+direction*5
            denied(g,"measure",actorId="a",eventId="reuse",study=name,input=start+direction*3,output=7)
        for i in range(4):
            submit(g,"ambiguous",i,i,i*i)
        q=g.call("studyStatus",study="ambiguous")
        assert q["status"]=="comparing" and set(q["candidates"])=={"difference-2","period-4"}
        assert "prediction" not in q and q["nextInput"]==4
        g.call("save")
    ambiguous=db.read_bytes()
    for cycle in [False,True]:
        db.write_bytes(ambiguous)
        with GameConnection(path,db) as g:
            assert g.call("studyStatus",study="ambiguous")==q
            submit(g,"ambiguous",4,4,0 if cycle else 16)
            s=g.call("studyStatus",study="ambiguous",input=19)
            assert s["status"]=="predicting" and s["prediction"]==(9 if cycle else 361)
            print("PASS same four readings, sample 4 yielded",0 if cycle else 16,"forecast",s["prediction"])
    with GameConnection(path,db) as g:
        results = {name:discover(g,name,f,family,origin,target) for name,f,family,origin,target in samples}
        assert g.call("studyStatus",study="curve",input=1000000)["prediction"]==10**18+3*10**6-7
        g.call("save")
    with GameConnection(path,db) as g:
        for name,law,_,_,target in samples:
            s=g.call("studyStatus",study=name,input=target)
            assert s==results[name]
            x=s["nextInput"]
            submit(g,name,20,x,law(x),"c")
            x=g.call("studyStatus",study=name)["nextInput"]
            submit(g,name,21,x,law(x)+4,"c")
            updated=g.call("studyStatus",study=name,input=target)
            assert updated["contradictions"]==1 and updated["status"]=="sampling"
            assert "prediction" not in updated and "replicator" not in updated
        g.call("save")
    with GameConnection(path,db) as g:
        for name in results:
            assert g.call("studyStatus",study=name)["status"]=="sampling"
    print("PASS eight laws, novel predictions, observer controls, fresh tests and withdrawal after restore")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"manifest.json"
        db=root/"lab.sim"
        path.write_text(json.dumps(dict(version=1,world="lab",enable=["identity","behavior","deliberation"],
                                        provides=["actorIds","opportunities","actionOutcomes"])))
        run()
