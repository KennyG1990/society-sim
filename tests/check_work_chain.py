"""One actor's paid effort changes a decision after a physical handoff. Restore historical pending work."""
from pathlib import Path
from tempfile import TemporaryDirectory
import json,sys
from check_cooperation_upgrade import load
from check_commitments import actor,step,base
from check_procedures import status,survey,stock,receipt,accept,fixture
from check_operation_effects import levels
from check_agreements import consider
from check_social import denied


def upgrade(root,old,current,cfg):
    path=root/"prior.sim"
    with old(cfg,path) as g:
        fixture(g,("collector","sample","prepare","seal","press","vice","material","done"),False)
        g.call("bindActor",actorId="a",hostKey="a",kind="collector",tags=["able","trained"],expectedRevision=1)
        g.call("supplyTarget",targetId="supply",resourceId="material",units=4,revision=1)
        survey(g,"a",1,["press"])
        step(g,2)
        assert stock(g)==(4,4)
        proof=receipt(g,False)
        g.call("save")
    original=path.read_bytes()
    results=[]
    for client in (current,old):
        path.write_bytes(original)
        with client(cfg,path) as g:
            assert receipt(g,False)==proof
            assert accept(g,*proof)=="processed"
            g.call("save")
        with client(cfg,path) as g:
            results.append((stock(g),levels(g),status(g)["completed"],status(g)["condition"]))
    assert results[0]==results[1]==((0,0),{"n":100},1,"ready")
    print("PASS prior pending token, reservation, processed once, paired rewind")


def chain(root,client,cfg):
    path=root/"chain.sim"
    with client(cfg,path) as g:
        g.call("defineNeed",needId="energy",capacity=100,decay=0)
        g.call("defineResource",resourceId="r",capacity=10)
        g.call("supplyTarget",targetId="supply",resourceId="r",units=8,revision=1)
        g.call("defineAction",actionId="exchange",version=1,resourceId="r",units=1,duration=1,
               agreementOnly=True,effects=[dict(needId="energy",delta=50)])
        g.call("setupAutonomy",execution="host",sites=[dict(siteId="s",neighbors=[],targets=["supply"])])
        for who in "ab":
            g.call("bindActor",hostKey=who,actorId=who,kind="client")
            g.call("addNeed",actorId=who,needId="energy",level=100)
            g.call("enrollActor",actorId=who,home="s",threshold=10)
        p=dict(proposalId="p",revision=1,actorId="a",other="b",authority="agency",expires=9,
               terms=[dict(termId="access",actionId="exchange",version=1,targetId="supply",start=0,end=10)])
        consider(g,p,"decline")
        g.call("defineProcedure",id="p",version=1,operations=[dict(id="prepare",input="raw",output="done",
               duration=1,resource="r",units=1,effects=[dict(needId="energy",delta=-70)])])
        g.call("openOrder",orderId="job",actorId="a",subjectId="item",quantity=2,condition="raw",procedureId="p",
               version=1,final="done",destination="s",authority="local",deadline=10)
        survey(g,"a",1)
        survey(g,"b",1)
        step(g,1)
        assert accept(g,*receipt(g,False))=="processed"
        data=dict(orderId="job",actorId="a",assignment=0,subjectId="item",quantity=2,condition="done",
                  siteId="s",source="local",revision=1,tick=1,survey=1)
        g.call("depositOrder",**data,readyAt=1)
        consider(g,p|dict(revision=2),"defer")
        g.call("transferOrder",orderId="job",actorId="a",recipient="b",authority="local",revision=1)
        g.call("reportPickup",**(data|dict(actorId="b",assignment=1,depositRevision=1,state="ready")))
        r=consider(g,p|dict(revision=3),"accept")
        g.call("authorizeOffer",**r)
        assert levels(g)=={"energy":30} and stock(g)==(6,0)
        step(g,2)
        assert actor(g)["step"]["actionId"]=="exchange" and actor(g,"b")["step"]["purpose"]=="collect"
        g.call("save")
    saved=path.read_bytes()
    outcomes=[]
    for order in ("ab","ba"):
        path.write_bytes(saved)
        with client(cfg,path) as g:
            for who in order:
                if who=="a":
                    g.call("respondAutonomy",actorId="a",token=actor(g)["step"]["token"],success=True)
                else:
                    assert accept(g,*receipt(g,False,"b"))=="collected"
            step(g,3)
            assert accept(g,*receipt(g,False,"b"))=="delivered"
            g.call("save")
        with client(cfg,path) as g:
            outcomes.append((levels(g),levels(g,"b"),stock(g),status(g)["status"]))
            denied(g,"transferOrder",orderId="job",actorId="b",recipient="a",authority="local",revision=2)
    assert outcomes[0]==outcomes[1]==({"energy":80},{"energy":100},(5,0),"delivered")
    print("PASS decline -> defer -> accept, two pending actors, reverse receipt order, energy 80/100, stock 5, delivered")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base))
        current=load(root/"current",sys.argv[1],"current_client")
        old=load(root/"old",sys.argv[2],"older_client")
        upgrade(root,old,current,cfg)
        chain(root,current,cfg)
