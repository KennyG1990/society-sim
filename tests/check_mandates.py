"""Matched authority and funding branches on an unmodified portable host."""
import hashlib
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

import check_cooperation as coop
from check_institutions import social,act,view
from check_social import denied

two=dict(numerator=2,denominator=3)
strict=dict(numerator=4,denominator=5)


def threshold(name,rule,required):
    slot=root/(name+".sim")
    with GameConnection(cfg,slot) as g:
        for a in "fwsrz":
            g.call("bindActor",actorId=a,hostKey=a,kind="participant",capabilities=["witness"])
            g.call("openAccount",account=a,currency="coin",amount=20)
        g.call("openAccount",account="fund",currency="coin",amount=0)
        for bad in (dict(numerator=1,denominator=2),dict(numerator=1,denominator=1),
                    two|dict(minSupport=0),two|dict(denominator=0),two|dict(numerator=-2)):
            denied(g,"recordSocial",actorId="f",tick=1,eventId="bad",kind="found",subject="circle",mandate=bad)
        social(g,"found","f","found",subject="circle",mandate=rule)
        for a in "wsrz": social(g,"join"+a,a,"join",subject="circle")
        denied(g,"recordSocial",actorId="f",tick=1,eventId="self",kind="support",subject="circle",other="f")
        denied(g,"recordSocial",actorId="s",tick=1,eventId="rewrite",kind="support",
               subject="circle",other="f",mandate=strict)
        for i,a in enumerate("wsrz",1):
            social(g,"vote"+a,a,"support",subject="circle",other="f")
            group=g.call("socialStatus",actorId="r")["groups"][0]
            assert group["requiredSupport"]==required
            if i<required:
                assert "leader" not in group
                denied(g,"govern",eventId="no",tick=1,group="circle",kind="charter",actorId="f",
                       account="fund",site="room")
            elif i==required:
                act(g,"open","charter","f",account="fund",site="room")
                break
        job=dict(eventId="service",actorId="f",tick=1,kind="serve",group="circle",service="lesson",
                 site="room",other="w",reference="r",amount=4)
        denied(g,"govern",**job)
        act(g,"work","volunteer","w")
        denied(g,"govern",**job)
        act(g,"raise","contribute","s",amount=12)
        assert g.call("govern",**job)["applied"]
        assert not g.call("govern",**job)["applied"]
        g.call("save")
    paid=slot.read_bytes()
    for keep in (True,False,False):
        slot.write_bytes(paid)
        with GameConnection(cfg,slot) as g:
            act(g,"reaction","review","r",other="f" if keep else None,reference="service")
            assert (view(g).get("leader")=="f")==keep
            second=job|dict(eventId="next",tick=2)
            if keep: assert g.call("govern",**second)["applied"]
            else: denied(g,"govern",**second)
            state=view(g)
            assert len(state["services"])==1+int(keep)
            g.call("save")
        with GameConnection(cfg,slot) as g:
            assert view(g)==state
            assert g.call("balance",accountId="w")["amount"]==24+4*int(keep)
            assert g.call("balance",accountId="fund")["amount"]==8-4*int(keep)
        if not keep:
            if "earlier" in locals(): assert earlier==slot.read_bytes()
            earlier=slot.read_bytes()
    print("PASS",name,"requires",required,"of 5, retained or lost mandate, earned wages, rewind",hashlib.sha256(earlier).hexdigest())


def expired(leave):
    slot=root/f"loss{leave}.sim"
    with GameConnection(cfg,slot) as g:
        for a in "fwr":
            g.call("bindActor",actorId=a,hostKey=a,kind="participant")
            g.call("openAccount",account=a,currency="coin",amount=20)
            social(g,"in"+a,a,"found" if a=="f" else "join",subject="circle",mandate=two if a=="f" else None)
        for a in "wr": social(g,"vote"+a,a,"support",subject="circle",other="f",until=3)
        g.call("openAccount",account="fund",currency="coin",amount=0)
        act(g,"open","charter","f",account="fund",site="room")
        act(g,"staff","volunteer","w")
        act(g,"pay","contribute","f",amount=10)
        job=dict(group="circle",actorId="f",kind="serve",other="w",reference="r",
                 amount=4,site="room",service="lesson")
        assert g.call("govern",eventId="one",tick=2,**job)["applied"]
        if leave:
            g.call("recordSocial",eventId="out",tick=2,kind="leave",actorId="r",subject="circle")
        else:
            g.call("recordSocial",eventId="change",tick=3,kind="talk",actorId="r",value="on")
        assert "leader" not in view(g,"w")
        assert "leader" not in g.call("socialStatus",actorId="w")["groups"][0]
        g.call("save")
    with GameConnection(cfg,slot) as g:
        assert not g.call("govern",eventId="one",tick=2,**job)["applied"]
        denied(g,"govern",eventId="two",tick=3,**job)
        assert view(g,"w")["funds"]==6 and g.call("balance",accountId="w")["amount"]==24
        print("PASS two of three, wage retained after", "departure" if leave else "expiry")


def parked(module):
    basic=json.loads(cfg.read_text())
    active=basic|dict(enable=basic["enable"]+[module],provides=basic["provides"]+["opportunities","actionOutcomes"])
    profile=root/(module+".json")
    slot=profile.with_suffix(".sim")
    profile.write_text(json.dumps(active))
    with GameConnection(profile,slot) as g:
        if module=="behavior":
            g.call("setupAutonomy",sites=[dict(siteId="room",neighbors=[],targets=[])])
            g.call("advanceAutonomy",until=1,budget=8,batch=1)
        for a in "fwr":
            g.call("bindActor",actorId=a,hostKey=a,kind="participant")
            g.call("openAccount",account=a,currency="coin",amount=20)
            social(g,"in"+a,a,"found" if a=="f" else "join",subject="circle",mandate=two if a=="f" else None)
        for a in "wr": social(g,"vote"+a,a,"support",subject="circle",other="f",until=3)
        g.call("openAccount",account="fund",currency="coin",amount=0)
        act(g,"open","charter","f",account="fund",site="room")
        act(g,"staff","volunteer","w")
        act(g,"pay","contribute","f",amount=10)
        if module=="behavior":
            g.call("advanceAutonomy",until=3,budget=8,batch=2)
        else:
            g.call("trade",eventId="store",kind="stock",actorId="r",units=1,site="room",good="bag",tick=3)
        assert "leader" not in view(g,"w")
        g.call("configure",**basic)
        assert "leader" not in view(g,"w")
        g.call("save")
    with GameConnection(cfg,slot) as g:
        assert "leader" not in view(g,"w")
        denied(g,"recordSocial",kind="support",subject="circle",actorId="r",other="f",eventId="late",tick=2)
        denied(g,"govern",group="circle",actorId="f",kind="serve",other="w",reference="r",
               amount=4,site="room",service="lesson",eventId="old",tick=2)
        assert view(g,"w")["funds"]==10
        print("PASS no earlier spending or election when parking",module)


def autonomous(name,rule,expected,disagree=False):
    slot=root/("auto"+name+".sim")
    with GameConnection(auto,slot) as g:
        agree=name=="agree"
        coop.setup(g,"normal" if agree else "dissent","charge")
        for a in ("abrw" if agree else "abrwz"):
            p=coop.policy(a,revision=2,mandate=None if disagree and a=="w" else rule)
            assert g.call("setCooperation",**p)["applied"]
        coop.step(g,0,1)
        g.call("save")
    with GameConnection(auto,slot) as g:
        coop.step(g,1,1)
        state=g.call("cooperationStatus",actorId="r")["last"]
        assert state["reason"]==expected,state
        assert len(g.call("socialStatus",actorId="r")["groups"])==int(expected=="served")
        assert g.call("balance",accountId="w")["amount"]==(25 if expected=="served" else 20)
        g.call("save")
    with GameConnection(auto,slot) as g:
        assert g.call("cooperationStatus",actorId="r")["last"]==state
        if agree:
            assert g.call("socialStatus",actorId="r")["groups"][0]["mandate"]["numerator"]==2
            g.call("setCooperation",**coop.policy("a",revision=3,active=False))
            g.call("setCooperation",**coop.policy("b",revision=3,mandate=strict))
            coop.step(g,5,1)
            group=g.call("socialStatus",actorId="r")["groups"][0]
            assert "leader" not in group and "a" not in group["members"],group
            assert g.call("cooperationStatus",actorId="r")["last"]["reason"]=="procedureConflict"
    print("PASS",name,"autonomous group",expected)


def abstention(encoding):
    config=coop.MANIFEST.copy()
    if encoding: config["checkpointEncoding"]=encoding
    profile=root/("single"+encoding+".json")
    profile.write_text(json.dumps(config))
    slot=profile.with_suffix(".sim")
    with GameConnection(profile,slot) as g:
        g.call("defineNeed",needId="balance",capacity=100,decay=0)
        g.call("setupAutonomy",sites=[dict(siteId="hall",neighbors=[],targets=[])])
        for who,value in zip("abc",(68,100,90)):
            g.call("bindActor",actorId=who,hostKey=who,kind="member")
            g.call("openAccount",account=who,currency="coin",amount=20)
            g.call("addNeed",actorId=who,needId="balance",level=value)
            g.call("enrollActor",actorId=who,home="hall")
            policy=coop.policy(who,need="balance",initiative=90 if who=="a" else 0,
                maxShare=12 if who=="b" else 0,fee=4 if who=="b" else 0,maxContribution=4,mandate=two)
            g.call("setCooperation",**policy)
        coop.step(g,3,64)
        record=g.call("cooperationStatus",actorId="a")
        votes=record["last"]["votes"]
        assert sorted(v.get("choice","-") for v in votes)==["-","a","a"] and record["last"]["units"]==7
        g.call("save")
    with GameConnection(profile,slot) as g:
        assert g.call("cooperationStatus",actorId="a")==record
        assert g.call("balance",accountId="b")["amount"]==24
        print("PASS single candidate, two votes and an abstention restored",encoding or "plain")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(tmp)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from autonomy import site
        coop.site=site
        coop.mixed=False
        cfg=root/"groups.json"
        cfg.write_text(json.dumps(dict(version=1,judgment="exact",world="five",enable=["identity","social","economy","institutions"],
            provides=["actorIds","accountIds","openingBalances"])))
        auto=root/"aid.json"
        auto.write_text(json.dumps(coop.MANIFEST))
        abstention("")
        abstention("br1")
        threshold("default",None,3)
        threshold("qualified",two,4)
        threshold("floor",dict(numerator=3,denominator=5,minSupport=4),4)
        expired(False)
        expired(True)
        parked("behavior")
        parked("commerce")
        autonomous("agree",two,"served")
        autonomous("default",None,"served")
        autonomous("qualified",two,"noMandate")
        autonomous("disagree",two,"procedureConflict",True)
