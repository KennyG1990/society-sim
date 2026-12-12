"""Procedural work via the extracted adapter. No game content or external services."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import sys
from check_commitments import actor,step,base
from check_social import denied


def fixture(g,names,mixed):
    kind,item,prep,finish,tool,other,resource,final=names
    g.call("defineNeed",needId="n",capacity=100,decay=0)
    g.call("defineResource",resourceId=resource,capacity=8)
    g.call("setupAutonomy",execution="mixed" if mixed else "host",
           sites=[dict(siteId="s",neighbors=[],targets=["supply"])])
    for who in "abc":
        g.call("bindActor",actorId=who,hostKey=who,kind=kind,tags=["inspector"] if who!="a" else ["able"],
               capabilities=["witness"] if who=="c" else [])
        g.call("addNeed",actorId=who,needId="n",level=100)
        g.call("enrollActor",actorId=who,home="s")
        if mixed:
            g.call("setExecutor",actorId=who,executor="host",revision=1,batch=0,turns=0,
                   sessionId=g.call("executionStatus")["sessionId"])
    first=dict(id=prep,input="raw",output="ready",duration=2,tool=tool,resource=resource,units=2,
               capability="able",knowledge="trained")
    operations=[first,first|dict(id="alternate",tool=other),
                dict(id=finish,input="ready",output=final,duration=1,capability="inspector")]
    rules=dict(id="p",version=1,operations=operations)
    assert g.call("defineProcedure",**rules)["applied"]
    assert not g.call("defineProcedure",**rules)["applied"]
    denied(g,"defineProcedure",**(rules|dict(operations=operations[1:])))
    g.call("defineProcedure",id="p",version=2,operations=operations[:1])
    req=dict(orderId="job",actorId="a",subjectId=item,quantity=2,condition="raw",procedureId="p",
             version=1,final=final,destination="s",authority="local",deadline=30)
    assert g.call("openOrder",**req)["applied"]
    assert not g.call("openOrder",**req)["applied"]
    denied(g,"openOrder",**(req|dict(actorId="b",orderId="copy")))
    return req


def survey(g,who,revision,tools=(),accept=True):
    f=dict(actorId=who,siteId="s",source="local",revision=revision,tick=g.call("autonomyStatus")["tick"],
           access=True,accepting=accept,tools=list(tools))
    assert g.call("reportFacility",**f)["applied"]
    assert not g.call("reportFacility",**f)["applied"]
    if status(g)["holder"]==who: denied(g,"reportFacility",**(f|dict(revision=revision+1,source="stranger")))


def status(g,key="job"):
    return g.call("orderStatus",orderId=key)


def stock(g):
    s=g.call("behaviorStatus",targetId="supply")["stock"]
    return s["units"],s["reserved"]


def receipt(g,mixed,who="a",failure=None):
    m=actor(g,who)
    assert m["waiting"],m
    s=m["step"]
    w=s["work"]
    proof=dict(orderId=w["orderId"],subjectId=w["subjectId"],quantity=w["quantity"],
               condition=w["input" if failure else "output"],source=w["source"],siteId=m["place"])
    if failure: proof["failure"]=failure
    data=dict(actorId=who,token=s["token"],success=not failure,work=proof)
    if mixed: data.update(sessionId=g.call("executionStatus")["sessionId"],revision=1)
    return ("respondExecution" if mixed else "respondAutonomy"),data


def accept(g,op,data):
    result=g.call(op,**data)
    assert result==g.call(op,**data)
    denied(g,op,**(data|dict(success=not data["success"])))
    return result["kind"]


def run(root,names,mixed):
    kind,item,prep,finish,tool,other,resource,final=names
    path=root/(kind+".sim")
    with GameConnection(cfg,path) as g:
        req=fixture(g,names,mixed)
        survey(g,"a",1,[tool])
        assert status(g)["blocker"]=="knowledge",status(g)
        g.call("bindActor",actorId="a",hostKey="a",kind=kind,tags=["able","trained"],expectedRevision=1)
        assert status(g)["blocker"]=="stock"
        g.call("supplyTarget",targetId="supply",resourceId=resource,units=4,revision=1)
        survey(g,"a",2,[])
        assert status(g)["blocker"]=="equipment"
        survey(g,"a",3,[other])
        step(g,1,1,mixed)
        assert status(g)["pending"]["operation"]=="alternate"
        assert stock(g)==(4,4)
        denied(g,"transferOrder",actorId="a",recipient="b",orderId="job",revision=1,authority="local")
        if mixed:
            view=g.call("executionStatus",actorId="a")
            denied(g,"setExecutor",actorId="a",executor="sim",revision=2,batch=view["batch"],turns=view["turns"],
                   token=view["step"]["token"],sessionId=view["sessionId"],unexecuted=True)
        g.call("save")
    start=path.read_bytes()
    with GameConnection(cfg,path) as g:
        assert stock(g)==(4,4)
        step(g,2,1,mixed)
        op,old=receipt(g,mixed)
        survey(g,"a",4,[tool])
        denied(g,op,**old)
        assert accept(g,*receipt(g,mixed,failure="unavailable"))=="refused"
        assert stock(g)==(4,0)
        step(g,2,1,mixed)
        assert status(g)["pending"]["operation"]==prep
        print("PASS",kind,"equipment change replanned without consumption")
    path.write_bytes(start)
    with GameConnection(cfg,path) as g:
        step(g,2,1,mixed)
        op,data=receipt(g,mixed)
        if mixed: denied(g,op,**old)
        denied(g,op,**{k:v for k,v in data.items() if k!="work"})
        for field,value in dict(quantity=1,subjectId="copy",source="fake",condition="raw",siteId="other",witness="b").items():
            denied(g,op,**(data|dict(work=data["work"]|{field:value})))
            assert stock(g)==(4,4)
        data["work"]["witness"]="c"
        assert accept(g,op,data)=="processed"
        assert status(g)["blocker"]=="capability"
        assert stock(g)==(0,0)
        assert g.call("orderFact",orderId="job",witness="c")["fact"]["condition"]=="ready"
        assert not g.call("orderFact",orderId="job",witness="b").get("fact")
        transfer=dict(actorId="a",recipient="b",orderId="job",revision=1,authority="local")
        denied(g,"transferOrder",**(transfer|dict(authority="stranger")))
        assert g.call("transferOrder",**transfer)["applied"]
        assert not g.call("transferOrder",**transfer)["applied"]
        survey(g,"b",1)
        step(g,3,1,mixed)
        assert accept(g,*receipt(g,mixed,"b"))=="processed"
        assert status(g)["condition"]==final and status(g)["completed"]==2
        step(g,4,1,mixed)
        assert accept(g,*receipt(g,mixed,"b","destinationFull"))=="refused"
        assert status(g)["blocker"]=="destinationFull",status(g)
        g.call("save")
    branch=path.read_bytes()
    for revision in (2,3):
        path.write_bytes(branch)
        with GameConnection(cfg,path) as g:
            assert status(g)["holder"]=="b" and status(g)["completed"]==2
            step(g,7,1,mixed)
            assert "step" not in actor(g,"b")
            if revision==3: survey(g,"b",2,accept=False)
            survey(g,"b",revision)
            step(g,8,1,mixed)
            op,data=receipt(g,mixed,"b")
            assert actor(g,"b")["step"]["purpose"]=="deliver"
            assert accept(g,op,data)=="delivered"
            assert status(g)["completed"]==2 and stock(g)==(0,0)
            g.call("save")
        with GameConnection(cfg,path) as g:
            assert status(g)["status"]=="delivered"
            assert g.call("orderFact",orderId="job",witness="c")["fact"]["condition"]=="ready"
            if mixed: denied(g,op,**data)
            else: assert g.call(op,**data)["kind"]=="delivered"
            denied(g,"openOrder",**(req|dict(orderId="copy")))
            assert stock(g)==(0,0)
            print("PASS",kind,"transferred",item,"2 steps, blocked then delivered once",revision)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        run(root,("technician","instrument","repair","certify","jig","clamp","seal","tested"),True)
        run(root,("forager","cache","gather","wrap","leaf","bark","food","packed"),False)
