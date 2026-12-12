"""Release only the selected unconsumed operation. One clock, two owners, one shared target."""
from pathlib import Path
from tempfile import TemporaryDirectory
import hashlib,json,sys
from check_cooperation_upgrade import load
from check_commitments import base,actor,step
from check_operation_effects import levels
from check_procedures import stock,status,accept,receipt
from check_social import denied


def session(g,mixed):
    return dict(sessionId=g.call("executionStatus")["sessionId"],revision=1) if mixed else {}


def setup(g,mixed,name):
    g.call("defineNeed",needId="reserve",capacity=100,decay=0)
    g.call("defineResource",resourceId="materials",capacity=10)
    g.call("supplyTarget",targetId="supply",revision=1,units=8,resourceId="materials")
    g.call("setupAutonomy",execution="mixed" if mixed else "host",
           sites=[dict(siteId="s",targets=["supply"],neighbors=[])])
    op=dict(id=name,input="raw",output="done",duration=23,tool="slow",resource="materials",units=1,
            effects=[dict(needId="reserve",delta=-10)])
    g.call("defineProcedure",id="p",version=1,operations=[op,op|dict(id="alternate",tool="fast",duration=2)])
    for who in "ab":
        g.call("bindActor",actorId=who,hostKey=who,kind="unit")
        g.call("addNeed",actorId=who,needId="reserve",level=100)
        g.call("enrollActor",actorId=who,home="s")
        if mixed: g.call("setExecutor",actorId=who,executor="host",turns=0,batch=0,**session(g,mixed))
        g.call("openOrder",actorId=who,orderId="job" if who=="a" else "other",condition="raw",authority="dispatch",
               subjectId=name+who,quantity=3,procedureId="p",version=1,final="done",destination="s",deadline=40)
        g.call("reportFacility",actorId=who,siteId="s",revision=1,tick=0,source="dispatch",access=True,
               accepting=True,tools=["slow"])
    step(g,1,1,mixed)
    assert stock(g)==(8,6)
    s=actor(g)["step"]
    assert s["dueTick"]==23 and not actor(g)["waiting"]
    proof=dict(orderId="job",subjectId=name+"a",quantity=3,siteId="s",source="dispatch",
               condition="raw",failure="interrupted")
    old=dict(actorId="a",token=s["token"],success=False,work=proof)
    denied(g,"respondExecution" if mixed else "respondAutonomy",**old,**session(g,mixed))
    return dict(actorId="a",token=s["token"],orderId="job",authority="dispatch",assignment=0,identity=1,
                tick=1,evidenceId="receipt",unconsumed=True,work=proof)


def run(client,path,name,mixed,prior=False):
    with client(cfg,path) as g:
        data=setup(g,mixed,name)
        fence=session(g,mixed)
        if prior:
            denied(g,"cancelOperation",**data,**fence)
            print("BASELINE 23-tick pending at t1. Early refusal and cancellation unavailable")
            return
        other=actor(g,"b")
        current=data|fence
        for patch in [dict(actorId="b"),dict(authority="untrusted"),dict(identity=2),dict(assignment=1),
                      dict(unconsumed=False),dict(evidenceId=""),dict(tick=0),dict(orderId="other"),
                      dict(token="x"),dict(revision=3),dict(sessionId="bad")]:
            denied(g,"cancelOperation",**(current|patch))
        for patch in [dict(condition="changed"),dict(quantity=2),dict(source="other"),dict(siteId="t"),
                      dict(failure="unknown"),dict(subjectId="wrong"),dict(failure="changed")]:
            denied(g,"cancelOperation",**(current|dict(work=data["work"]|patch)))
        assert stock(g)==(8,6) and actor(g,"b")==other
        g.call("save")
        original=path.read_bytes()
        g.call("reportFacility",actorId="a",siteId="s",source="dispatch",revision=2,tick=1,
               access=True,accepting=True,tools=["slow"])
        g.call("save")
    with client(cfg,path) as g:
        if mixed: denied(g,"cancelOperation",**current)
        current=data|session(g,mixed)
        result=g.call("cancelOperation",**current)
        assert result["kind"]=="cancelled" and result["tick"]==1 and result["step"]["dueTick"]==23
        assert status(g)["blocker"]=="interrupted"
        assert stock(g)==(8,3) and actor(g,"b")==other and levels(g)=={"reserve":100}
        assert not actor(g).get("step") and actor(g)["due"]==1
        g.call("save")
    if name=="sample":
        header,raw=path.read_bytes().split(b"\n",1)
        broken=path.with_suffix(".broken")
        state=json.loads(raw[32:])
        state["behavior"]["autonomy"]["minds"][0]["lastResult"]["tick"]=0
        payload=json.dumps(state).encode()
        broken.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
        try:
            with client(cfg,broken,expected_sha256=hashlib.sha256(payload).hexdigest()):
                raise AssertionError("Damaged cancellation accepted")
        except ValueError as error:
            assert "behavior" in str(error)
    with client(cfg,path) as g:
        if mixed: denied(g,"cancelOperation",**current)
        current=data|session(g,mixed)
        assert result==g.call("cancelOperation",**current)
        denied(g,"cancelOperation",**(current|dict(evidenceId="other")))
        g.call("reportFacility",actorId="a",siteId="s",source="dispatch",revision=3,tick=1,
               access=True,accepting=True,tools=["fast"])
        step(g,3,1,mixed)
        assert actor(g)["step"]["work"]["operation"]=="alternate" and stock(g)==(8,6)
        assert g.call("cancelOperation",**current)==result and stock(g)==(8,6)
        op,replacement=receipt(g,mixed)
        denied(g,op,**(replacement|dict(token=data["token"])))
        assert accept(g,op,replacement)=="processed"
        denied(g,"cancelOperation",**current)
        assert levels(g)=={"reserve":90} and stock(g)==(5,3)
        step(g,4,1,mixed)
        assert accept(g,*receipt(g,mixed))=="delivered"
        step(g,23,1,mixed)
        assert accept(g,*receipt(g,mixed,"b"))=="processed"
        step(g,24,1,mixed)
        assert accept(g,*receipt(g,mixed,"b"))=="delivered"
        assert stock(g)==(2,0)
        g.call("save")
    with client(cfg,path) as g:
        assert status(g)["status"]==status(g,"other")["status"]=="delivered"
        assert levels(g)==levels(g,"b")=={"reserve":90}
    path.write_bytes(original)
    with client(cfg,path) as g:
        step(g,23,1,mixed)
        denied(g,"cancelOperation",**(data|dict(tick=23)|session(g,mixed)))
        assert stock(g)==(8,6)
        assert accept(g,*receipt(g,mixed))=="processed"
        denied(g,"cancelOperation",**(data|dict(tick=23)|session(g,mixed)))
    print("PASS",name,mixed,"t1 cancelled, t3 alternate, t4 and t24 delivered, rewind due refusal")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        if len(sys.argv)>2:
            run(load(root/"prior",sys.argv[2],"prior"),root/"prior.sim","sample",False,True)
        current=load(root/"current",sys.argv[1],"candidate")
        for name in ("sample","freight"):
            for mixed in (False,True):
                cfg.write_text(json.dumps(base if name=="sample" else base|dict(checkpointEncoding="br1")))
                run(current,root/(name+str(mixed)+".sim"),name,mixed)
