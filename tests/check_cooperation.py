"""Black box controls for autonomous formation. Accept a fresh starter as argv[1]."""
from pathlib import Path
import json
import hashlib
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied

MANIFEST = dict(version=1, judgment="exact", world="local",
                enable=["cooperation","institutions","social","identity","economy","behavior"],
                provides=["actorIds","opportunities","actionOutcomes","accountIds","openingBalances"])


def policy(actor, need="charge", **kw):
    worker = actor=="w"
    return dict(actorId=actor, needId=need, revision=1, initiative={"a":80,"b":60}.get(actor,0),
                trustFloor=35, maxContribution=3 if actor in "ab" else 0, reserve=5,
                fee=5 if worker else 0, maxShare=12 if worker else 0) | kw


def setup(g, mode, need):
    g.call("setupAutonomy",sites=[site("hall"),site("away")],execution="mixed" if mode=="host" else "sim")
    g.call("defineNeed",needId=need,capacity=100,decay=1)
    for a in ("wrba" if mode=="reverse" else "abrw") + ("z" if mode in ("race","dissent") else ""):
        g.call("bindActor",actorId=a,hostKey=a,kind="member")
        money = 6 if mode=="poor" else 20
        if mode=="overflow" and a=="w": money=2**63-1
        g.call("openAccount",account=a,amount=money,currency="other" if mode=="currency" and a=="w" else "coin")
        level = 67 if (a=="r" or a=="z" and mode=="race") and mode!="content" else 90
        g.call("addNeed",actorId=a,needId=need,level=level)
        g.call("enrollActor",actorId=a,home="away" if mode=="apart" and a=="r" else "hall")
        if mode=="absent": continue
        p=policy(a,need)
        if mode=="unwilling" and a=="w": p.update(maxShare=0,fee=0)
        if mode=="refuse" and a in "wr": p.update(active=False)
        if mode=="split" and a in "wr": p.update(trustFloor=75)
        if mode=="partial" and a=="w": p.update(maxShare=2)
        if mode=="noLeader": p.update(initiative=0)
        assert g.call("setCooperation",**p)["applied"]
        assert not g.call("setCooperation",**p)["applied"]
        denied(g,"setCooperation",**(p | dict(revision=3)))
        denied(g,"setCooperation",**(p | dict(revision=2,reserve=-1)))
    if mode=="host":
        switch(g,"w","host")
    if mode=="dissent":
        g.call("recordSocial",eventId="lie",tick=0,actorId="a",other="r",kind="deception")


def step(g, until, budget):
    v=g.call("autonomyStatus")
    batch=v["batch"]
    for _ in range(100):
        batch+=1
        q=dict(until=until,budget=budget,batch=batch)
        if mixed:
            q["sessionId"]=g.call("executionStatus")["sessionId"]
        page=g.call("advanceAutonomy",**q)
        assert g.call("advanceAutonomy",**q)==page
        if page["caughtUp"]: return
    raise AssertionError("scheduler stalled")


def balances(g, who="abrw"):
    return [g.call("balance",accountId=a)["amount"] for a in who]


def levels(g, who="abrw"):
    return [g.call("behaviorStatus",actorId=a)["levels"][0]["level"] for a in who]


def case(mode, need="charge", budget=128):
    global mixed
    mixed=mode=="host"
    slot=root/f"{mode}-{need}-{budget}.sim"
    with GameConnection(config,slot) as g:
        setup(g,mode,need)
        money=balances(g)
        if mode=="reverse":
            g.call("configure",**(MANIFEST|dict(enable=MANIFEST["enable"]+["commerce"])))
            g.call("trade",kind="shortage",eventId="unrelated",tick=0,actorId="a",good="unrelated",site="hall")
            g.call("configure",**MANIFEST)
        step(g,0,budget)
        assert balances(g)==money and not g.call("socialStatus",actorId="r")["groups"]
        g.call("save")
    base=slot.read_bytes()
    with GameConnection(config,slot) as g:
        step(g,1,budget)
        if mode in ("refuse","content","absent"):
            assert not g.call("socialStatus",actorId="r")["groups"] and balances(g)==money
            return
        last = g.call("cooperationStatus",actorId="r")["last"]
        reasons=dict(overflow="noWorker",apart="contact",host="noWorker",unwilling="noWorker",
                     split="noMandate",noLeader="noMandate",currency="noWorker",poor="unfunded")
        if mode in reasons:
            assert last["reason"]==reasons[mode],(mode,last)
            assert levels(g)==[89,89,66,89] and money==balances(g)
            if mode in ("split","noLeader","apart"):
                assert "group" not in last
            else:
                assert not g.call("institutionStatus",group=last["group"],actorId="r")["services"]
            if mode=="host":
                switch(g,"w","sim")
                step(g,2,budget)
                assert g.call("cooperationStatus",actorId="r")["last"]["reason"]=="served"
            return
        assert (last["leader"],last["reason"],last["worker"])==("a","served","w"),last
        assert g.call("autonomyStatus",actorId="w")["actor"]["due"]<=2
        assert balances(g)==[17,18,20,25]
        group=last["group"]
        council=g.call("institutionStatus",group=group,actorId="r")
        assert council["funds"]==0 and len(council["services"])==1
        if mode=="partial":
            assert levels(g)==[89,89,68,87] and "leader" not in council
            step(g,2,budget)
            assert g.call("cooperationStatus",actorId="r")["last"]["reason"]=="noMandate"
            assert balances(g)==[17,18,20,25]
            return
        if mode=="dissent":
            assert next(b for b in last["votes"] if b["actor"]=="r")["choice"]=="b"
            g.call("recordSocial",eventId="lie2",actorId="a",other="z",kind="deception",tick=1)
            step(g,3,budget)
            assert g.call("cooperationStatus",actorId="r")["last"]["leader"]=="b"
            return
        assert levels(g)==[89,89,75,80]
        if mode=="race":
            assert g.call("cooperationStatus",actorId="z")["last"]["reason"]=="noWorker"
            assert levels(g,"z")==[66]
            return
        denied(g,"govern",eventId="spoof",tick=1,actorId="a",kind="contribute",group=group,amount=1)
        denied(g,"recordSocial",eventId="spoof",tick=1,actorId="b",other="r",subject=group,kind="support")
        denied(g,"transfer",eventId="spoof",amount=1,**{"from":"a","to":group})
        g.call("save")
    if mode=="full" and budget==128:
        original=slot.read_bytes()
        header,raw=original.split(b"\n",1)
        for field,bad in [("units",99),("receipt","missing"),("worker","a"),("payments",[])]:
            data=json.loads(raw[32:])
            row=next(p for p in data["cooperation"]["people"] if p["policy"]["actorId"]=="r")
            row["last"][field]=bad
            payload=json.dumps(data).encode()
            slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
            try:
                with GameConnection(config,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
                    raise AssertionError("Accepted altered meeting "+field)
            except ValueError as error:
                assert "cooperation checkpoint" in str(error)
        slot.write_bytes(original)
    with GameConnection(config,slot) as g:
        assert g.call("cooperationStatus",actorId="r")["last"]==last
        for who in "wr":
            g.call("recordSocial",eventId="incident"+who,actorId="a",kind="deception",other=who,tick=1)
        step(g,3,budget)
        next_vote=g.call("cooperationStatus",actorId="r")["last"]
        assert next_vote["leader"]=="b" and next_vote["group"]==group,next_vote
        assert sum(balances(g))==80 and levels(g)==[87,87,75,76]
        assert g.call("institutionStatus",group=group,actorId="b")["leader"]=="b"
        g.call("save")
    with GameConnection(config,slot) as g:
        assert g.call("cooperationStatus",actorId="r")["last"]==next_vote
        before=balances(g)
        g.call("configure",**(MANIFEST|dict(enable=MANIFEST["enable"][1:])))
        denied(g,"cooperationStatus",actorId="r")
        step(g,6,budget)
        assert balances(g)==before
    slot.write_bytes(base)
    with GameConnection(config,slot) as g:
        assert balances(g)==money and not g.call("socialStatus",actorId="r")["groups"]
        step(g,1,budget)
        assert g.call("cooperationStatus",actorId="r")["last"]==last
    return last,next_vote


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from autonomy import site
        from handoff import switch
        config=root/"groups.json"
        config.write_text(json.dumps(MANIFEST))
        for mode in ("content","absent","refuse","apart","noLeader","split","poor","unwilling",
                     "host","currency","overflow","partial","race","dissent"):
            case(mode,budget=1)
            print("PASS",mode)
        for label in ("charge","ration"):
            normal=case("full",label)
            assert normal==case("reverse",label,1)==case("full",label,2)
            print("PASS",label,"leader a then b, restart, rewind, suspension, contact order and page sizes")
