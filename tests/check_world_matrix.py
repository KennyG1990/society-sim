"""One packaged client with three data profiles, an empty host and a memory-only client."""
import hashlib
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied
from check_handoff import advance
from check_commerce import trade

PROFILES=[
    ("habitat","glider","hydration","dew","drink","sim",False),
    ("settlement","steward","warmth","cloth","insulate","sim",True),
    ("station","relay","continuity","cell","service","mixed",False),
]


def config(name,modules,provides):
    path=root/(name+".json")
    path.write_text(json.dumps(dict(version=1,judgment="exact",world=name,enable=modules,provides=provides)))
    return path,path.with_suffix(".sim")


def controls():
    with GameConnection(*config("empty",[],[])) as g:
        assert not g.call("sessionStats")["enabled"]
        denied(g,"registerActor",actorId="none")
        denied(g,"advanceAutonomy",until=1,budget=1,batch=1)
    pair=config("replay",["memory"],["actorIds","witnesses"])
    with GameConnection(*pair) as g:
        for key in "ab":g.call("registerActor",actorId=key)
        g.call("observe",eventId="first",tick=0,text="Only A saw it.",witnesses=["a"])
        denied(g,"tradeStatus")
        denied(g,"bindActor",actorId="x",hostKey="other",kind="thing")
        g.call("save")
    with GameConnection(*pair) as g:
        assert len(g.call("recall",actorId="a"))==1 and not g.call("recall",actorId="b")
    print("PASS empty, memory-only and observer isolation")


def run(profile,taught):
    domain,kind,need,good,action,mode,paid=profile
    modules=["identity","social","behavior"]
    provides=["actorIds","opportunities","actionOutcomes"]
    if paid:
        modules+=["economy","commerce"]
        provides+=["accountIds","openingBalances"]
    manifest,_=config(domain,modules,provides)
    pair=manifest,root/(domain+str(taught)+".sim")
    def tick(g,until):
        if mode=="mixed": return advance(g,until)
        return g.call("advanceAutonomy",until=until,batch=g.call("autonomyStatus")["batch"]+1,budget=32)
    def control(g):
        return g.call("behaviorStatus",targetId="stock")["stock"]
    def inspect(g,confirmed):
        assert g.call("behaviorStatus",actorId="next")["levels"][0]["level"]==(95 if confirmed else 5)
        assert not g.call("socialStatus",actorId="bystander")["reports"]
        stock=control(g)
        assert stock["units"]==stock["reserved"]==int(not confirmed)
    with GameConnection(*pair) as g:
        assert set(g.call("sessionStats")["enabled"])==set(modules)
        for who in ("first","next","bystander"):
            g.call("bindActor",actorId=who,hostKey="id/"+who,kind=kind,capabilities=["witness"])
        g.call("defineNeed",needId=need,capacity=100,decay=0)
        g.call("defineResource",resourceId=good,capacity=1)
        g.call("defineAction",actionId=action,version=1,resourceId=good,units=1,
               duration=2,effects=[dict(needId=need,delta=90)])
        g.call("supplyTarget",targetId="stock",resourceId=good,units=1,revision=1)
        g.call("setupAutonomy",execution=mode,sites=[site("hub",["east","west"]),
            site("east",["hub"]),site("west",["hub"],["stock"])])
        g.call("recordSocial",actorId="first",eventId="found",kind="see",tick=0,
               subject="east",predicate="availability",value="empty")
        if taught:
            g.call("recordSocial",actorId="first",eventId="pass",kind="tell",other="next",reference="found",tick=0)
        g.call("recordSocial",actorId="first",eventId="leave",kind="exit",tick=0)
        g.call("addNeed",actorId="next",needId=need,level=5)
        g.call("enrollActor",actorId="next",home="hub")
        if paid:
            for key in ("next","sponsor"):g.call("openAccount",account=key,amount=10,currency="coin")
            trade(g,"input","stock","sponsor",site="hub",good="fibre",units=3)
            trade(g,"press","stock","sponsor",site="hub",good="press",units=1)
        else: denied(g,"balance",accountId="next")
        g.call("save")
    with GameConnection(*pair) as g:
        reports=g.call("socialStatus",actorId="next")["reports"]
        assert len(reports)==int(taught)
        if taught: assert reports[0]["observer"]=="first"
        tick(g,0)
        step=g.call("autonomyStatus",actorId="next")["actor"]["step"]
        assert step["destination"]==("west" if taught else "east"),step
        tick(g,1 if taught else 3)
        inspect(g,False)
        assert g.call("autonomyStatus",actorId="next")["actor"]["place"]=="west"
        if mode=="mixed":
            switch(g,"next","host")
            tick(g,8)
            old=g.call("executionStatus",actorId="next")
            assert old["waiting"] and control(g)["units"]==1
            inspect(g,False)
        g.call("save")
    with GameConnection(*pair) as g:
        inspect(g,False)
        if mode=="mixed":
            denied(g,"respondExecution",**respond(old,True))
            inspect(g,False)
            current=g.call("executionStatus",actorId="next")
            receipt=respond(current,True)
            assert g.call("respondExecution",**receipt)==g.call("respondExecution",**receipt)
        tick(g,9)
        inspect(g,True)
        if paid:
            assert g.call("autonomyStatus",actorId="next")["actor"]["place"]=="hub"
            production=dict(other="next",reference="input",tool="press",good="panel",units=3,waste=1,wage=2)
            denied(g,"trade",actorId="sponsor",eventId="unfunded",kind="produce",tick=9,**(production|dict(wage=11)))
            assert g.call("balance",accountId="next")["amount"]==10
            trade(g,"paid","produce","sponsor",9,**production)
        g.call("save")
    with GameConnection(*pair) as g:
        inspect(g,True)
        if paid:
            assert [g.call("balance",accountId=k)["amount"] for k in ("sponsor","next")]==[8,12]
            assert sorted((x["good"],x["units"],x["condition"],x["site"]) for x in
                          g.call("tradeStatus")["lots"])==[("panel",2,100,"hub"),("press",1,99,"hub")]
        print("PASS",domain,"taught",taught,"first exit",step["destination"],"stock 0, reserved 0, checkpoint",pair[1].stat().st_size)


if __name__=="__main__":
    if not __debug__:raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with Path(sys.argv[1]).open("rb") as stream:
            assert hashlib.file_digest(stream,"sha256").hexdigest()==sys.argv[2].lower()
            stream.seek(0)
            with ZipFile(stream) as z:z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from autonomy import site
        from handoff import switch,respond
        controls()
        for profile in PROFILES:
            for taught in (False,True):run(profile,taught)
