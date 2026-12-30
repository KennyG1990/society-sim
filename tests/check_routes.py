"""Two travellers, identical topology. Only the measured durations differ."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import sys
from check_commitments import actor,step,base
from check_social import denied


def report(g,who):
    return g.call("routeStatus",actorId=who,siteId="z")


def setup(g,kind,mode,learning):
    g.call("defineNeed",needId="n",capacity=100,decay=0)
    g.call("defineResource",resourceId="r",capacity=100)
    g.call("supplyTarget",targetId="t",resourceId="r",revision=1,units=100)
    edges={"o":["a","b"],"a":["z"],"b":["z"],"z":["o"]}
    g.call("setupAutonomy",execution=mode,retention=100,sites=[
        dict(siteId=s,neighbors=e,targets=["t"] if s=="z" else []) for s,e in edges.items()])
    for who in "xy":
        g.call("bindActor",actorId=who,hostKey=who,kind=kind)
        g.call("addNeed",needId="n",actorId=who,level=10)
        g.call("enrollActor",actorId=who,home="o")
        if learning:
            policy=dict(actorId=who,revision=1,context=kind)
            assert g.call("setRouteLearning",**policy)["applied"]
            assert not g.call("setRouteLearning",**policy)["applied"]
            denied(g,"setRouteLearning",**(policy|dict(context="other")))
        if mode=="mixed":
            g.call("setExecutor",actorId=who,executor="host",revision=1,batch=0,turns=0,
                   sessionId=g.call("executionStatus")["sessionId"])
        assert "via" not in report(g,who)


def run(folder,kind,mode,learning):
    slot=folder/f"{kind}{mode}{learning}.sim"
    mixed=mode=="mixed"
    with GameConnection(cfg,slot) as g:
        setup(g,kind,mode,learning)
        time=0
        for dest in "azobzo":
            step(g,time+1,1,mixed)
            for who in "xy":
                m=actor(g,who)
                assert m["waiting"] and m["step"]["destination"]==dest,m
            time+=1
            if dest in "ab":
                time+=8
                step(g,time,1,mixed)
            for who in "xy":
                m=actor(g,who)
                ref=dict(actorId=who,token=m["step"]["token"],success=True)
                op="respondExecution" if mixed else "respondAutonomy"
                if mixed: ref.update(sessionId=g.call("executionStatus")["sessionId"],revision=1)
                denied(g,op,**ref,elapsed=30)
                if learning and dest==("a" if who=="x" else "b"):
                    ref["elapsed"]=9
                result=g.call(op,**ref)
                assert result==g.call(op,**ref)
                denied(g,op,**(ref|dict(elapsed=0)))
        assert time==22
        g.call("defineAction",actionId="use",version=1,resourceId="r",units=1,duration=1,
               effects=[dict(needId="n",delta=80)])
        for who in "xy":
            view=report(g,who)
            assert view["travelTicks"]==2 and view["via"]==("b" if learning and who=="x" else "a"),view
            assert len(view["history"])==(5 if learning else 0)
            if learning:
                assert sum(c["arrivals"] for c in view["history"])==6
                assert [c["mean"] for c in view["history"] if c["from"]=="o"]==([9,1] if who=="x" else [1,9])
        g.call("save")
    saved=slot.read_bytes()
    if mode=="host" and learning:
        with GameConnection(cfg,slot) as g:
            step(g,time,1)
            remembered=actor(g,"y")["step"]["token"]
            assert actor(g,"y")["step"]["destination"]=="a"
    for branch in ("unchanged","close","shortcut","reset","refused","reopen","deadline","delivery","aging","multiDeadline"):
        slot.write_bytes(saved)
        with GameConnection(cfg,slot) as g:
            if branch=="reset" and mode=="host" and learning:
                g.call("setRouteLearning",actorId="y",revision=2,context="heavy")
                step(g,time+1,1)
                assert actor(g,"y")["step"]["destination"]=="a"
                denied(g,"respondAutonomy",actorId="y",token=remembered,success=True)
                assert not report(g,"y")["history"]
                print("PASS fixed-host receipt rejected for identical trip in new context")
                continue
            if branch in ("close","reopen"): g.call("setPassage",revision=1,to="b",open=False,**{"from":"o"})
            if branch=="reopen": g.call("setPassage",revision=2,to="b",open=True,**{"from":"o"})
            if branch=="deadline":
                g.call("reviseHabitat",revision=1,kind="connect",siteId="o",other="b",cost=2)
                g.call("setCommitment",actorId="x",goalId="deadline",authority="source",revision=1,actionId="use",
                       start=time,end=time+3,importance=100)
            if branch=="delivery":
                g.call("defineProcedure",id="p",version=1,operations=[dict(id="make",input="initial",output="done",duration=1)])
                g.call("openOrder",actorId="x",orderId="batch",subjectId="cargo",quantity=1,condition="done",procedureId="p",
                       version=1,final="done",destination="z",authority="local",deadline=time+5,importance=100)
                g.call("reportFacility",actorId="x",siteId="z",source="local",revision=1,tick=time,access=True,accepting=True,tools=[])
            if branch=="multiDeadline":
                g.call("reviseHabitat",revision=1,kind="connect",siteId="o",other="b",cost=2)
                g.call("defineProcedure",id="p",version=1,operations=[dict(id="make",input="raw",output="ready",duration=1,tool="fixture")])
                g.call("openOrder",actorId="x",orderId="q",subjectId="unit",quantity=1,condition="raw",procedureId="p",
                       version=1,final="ready",destination="o",authority="local",deadline=time+5,importance=100)
                for site in "zo":
                    g.call("reportFacility",actorId="x",siteId=site,source="local",revision=1,tick=time,
                           access=True,accepting=True,tools=["fixture"] if site=="z" else [])
            if branch=="shortcut": g.call("reviseHabitat",revision=1,kind="connect",siteId="o",other="z")
            if branch=="reset" and learning:
                g.call("setRouteLearning",actorId="x",revision=2,context="loaded")
                assert not report(g,"x")["history"] and report(g,"y")["history"]
            step(g,time,1,mixed)
            hops="".join(actor(g,a)["step"]["destination"] for a in "xy")
            expect="zz" if branch=="shortcut" else "ba" if learning and branch not in ("reset","close","deadline","multiDeadline") else "aa"
            assert hops==expect,(hops,expect,branch)
            assert actor(g,"x")["step"]["dueTick"]==time+1
            if branch=="multiDeadline":
                assert actor(g,"x")["choice"]["reason"]=="order"
                for offset in range(1,6):
                    step(g,time+offset,1,mixed)
                    m=actor(g,"x")
                    ref=dict(actorId="x",token=m["step"]["token"],success=True)
                    if mixed: ref.update(sessionId=g.call("executionStatus")["sessionId"],revision=1)
                    if offset in (3,5):
                        ref["work"]=dict(orderId="q",subjectId="unit",quantity=1,condition="ready",siteId=m["place"],source="local")
                    g.call("respondExecution" if mixed else "respondAutonomy",**ref)
                assert g.call("orderStatus",orderId="q")["status"]=="delivered"
            if branch=="aging":
                step(g,time+102,1,mixed)
                assert "via" not in report(g,"x")
            if branch=="delivery":
                assert actor(g,"x")["choice"]["reason"]=="order"
                g.call("save")
                for t in (time+1,time+2,time+3):
                    step(g,t,1,mixed)
                    m=actor(g,"x")
                    ref=dict(actorId="x",token=m["step"]["token"],success=True)
                    if mixed: ref.update(sessionId=g.call("executionStatus")["sessionId"],revision=1)
                    if t==time+3:
                        assert m["step"]["purpose"]=="deliver"
                        ref["work"]=dict(orderId="batch",subjectId="cargo",quantity=1,condition="done",siteId="z",source="local")
                    g.call("respondExecution" if mixed else "respondAutonomy",**ref)
                assert g.call("orderStatus",orderId="batch")["status"]=="delivered"
            if branch=="refused":
                step(g,time+1,1,mixed)
                ref=dict(actorId="x",token=actor(g,"x")["step"]["token"],success=False)
                if mixed: ref.update(sessionId=g.call("executionStatus")["sessionId"],revision=1)
                g.call("respondExecution" if mixed else "respondAutonomy",**ref)
                step(g,time+1,1,mixed)
                assert actor(g,"x")["step"]["destination"]!=hops[0]
                if learning:
                    assert sum(c["refusals"] for c in report(g,"x")["history"])==1
                assert not any(c["refusals"] for c in report(g,"y")["history"])
            print("PASS",kind,mode,learning,branch,hops)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base | dict(judgment="exact")))
        run(root,"courier","host",True)
        run(root,"insect","mixed",True)
        run(root,"control","host",False)
