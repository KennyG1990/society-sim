"""Exercise succession through the published JSON-lines adapter."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied
from check_commerce import trade


def civic(g, who, key, kind, **kw):
    act=dict(group="family",tick=0,actorId=who,eventId=key,kind=kind,**kw)
    assert g.call("govern",**act)["applied"]
    assert not g.call("govern",**act)["applied"]


def social(g, who, key, kind, **kw):
    g.call("recordSocial",actorId=who,eventId=key,tick=0,kind=kind,**kw)


def setup(g, busy=False, overflow=False, external=False):
    for a in "fhjk":
        g.call("bindActor",actorId=a,hostKey=a,kind="member",capabilities=["witness"])
        cash = 2**63-1 if a=="h" and overflow else 30
        g.call("openAccount",account=a,currency="coin",amount=cash)
    g.call("openAccount",account="fund",currency="coin",amount=0)
    social(g,"f","home","found",subject="family")
    for a in "hjk":
        social(g,a,"join"+a,"join",subject="family")
        social(g,a,"vote"+a,"support",subject="family",other="f")
    civic(g,"f","char","charter",account="fund",site="place")
    civic(g,"f","child","dependent",other="h")
    civic(g,"f","will","nominate",other="h")
    denied(g,"govern",eventId="early",tick=0,group="family",actorId="h",kind="acceptEstate",other="f",reference="will")
    civic(g,"f","adult","mature",other="h")
    denied(g,"govern",eventId="usurp",tick=0,group="family",actorId="j",kind="acceptEstate",other="f",reference="will")
    social(g,"f","notes","see",subject="place",predicate="season",value="wet")
    social(g,"f","secret","see",subject="choice",predicate="way",value="right",private=True)
    civic(g,"f","archive","archive",reference="notes")
    trade(g,"tile","stock","f",good="tile",units=7,site="yard")
    trade(g,"ore","stock","f",good="ore",units=4,site="pit")
    g.call("defineNeed",needId="n",capacity=100,decay=0)
    if busy:
        g.call("defineResource",resourceId="r",capacity=1)
        g.call("defineAction",actionId="produce",version=1,resourceId="r",units=1,duration=2,effects=[dict(needId="n",delta=90)])
        g.call("supplyTarget",targetId="bench",resourceId="r",units=1,revision=1)
    g.call("setupAutonomy",sites=[site("place",targets=["bench"] if busy else [])],execution="mixed")
    for a in "fhjk":
        if external and a=="f": continue
        g.call("addNeed",actorId=a,needId="n",level=1 if busy and a=="f" else 80)
        g.call("enrollActor",actorId=a,home="place")


def state(g):
    return (g.call("tradeStatus"),[g.call("balance",accountId=a) for a in "fhjk"],
            g.call("socialStatus",actorId="h"),g.call("institutionStatus",group="family",actorId="h"),
            g.call("autonomyStatus",actorId="f"))


def refuse(g, **changes):
    before=state(g)
    denied(g,"govern",**(settlement | changes))
    assert state(g)==before


def damaged(slot):
    saved=slot.read_bytes()
    header,raw=saved.split(b"\n",1)
    for change in ("retire","title","exit"):
        data=json.loads(raw[32:])
        if change=="title":
            data["commerce"]["events"].pop()
        elif change=="exit":
            data["social"]["events"].pop()
        else:
            next(m for m in data["behavior"]["autonomy"]["minds"] if m["profile"]["actorId"]=="f").pop("retiredAt")
        payload=json.dumps(data).encode()
        slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
        try:
            with GameConnection(config,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
                raise AssertionError("Inconsistent estate "+change)
        except ValueError as error:
            assert "estate" in str(error)
    slot.write_bytes(saved)


def run():
    acts=[("observe","eventId",dict(eventId="sight",text="Smoke.",witnesses=["f"],site="place",kind="smoke",tick=0)),
          ("reportFromMemory","reportId",dict(reportId="file",actorId="f",eventId="sight")),
          ("teach","lessonId",dict(lessonId="lesson",teacherId="f",learnerId="h",tick=0,
              **{"from":dict(domain="lore",id="book")}))]
    for mode in ["pending","overflow","host","debt","revoked","rejoin","owes","owed","parked","success"]:
        slot=root/(mode+".sim")
        with GameConnection(config,slot) as g:
            setup(g,mode=="pending",mode=="overflow",mode=="parked")
            if mode!="parked": refuse(g)
            civic(g,"h","accept","acceptEstate",other="f",reference="will")
            if mode=="parked":
                full=json.loads(config.read_text())
                paused=full|dict(enable=[a for a in full["enable"] if a!="behavior"])
                g.call("configure",**paused)
                denied(g,"govern",**(settlement|dict(tick=1)))
                denied(g,"recordSocial",actorId="f",eventId="later",tick=1,kind="see",subject="a",predicate="b",value="c")
                g.call("configure",**full)
                print("PASS parked clock can resume")
                continue
            if mode in ("owes","owed"):
                a,b="fj" if mode=="owes" else "jf"
                social(g,a,"pledge","promise",other=b)
            if mode=="pending":
                advance(g,0)
                assert g.call("behaviorStatus",targetId="bench")["stock"]["reserved"]==1
            if mode=="host": switch(g,"f","host")
            if mode=="debt":
                trade(g,"loan","loan","k",other="f",price=5,due=4)
            if mode=="revoked": civic(g,"f","cancel","revokeEstate",other="h",reference="will")
            if mode=="rejoin":
                social(g,"h","depart","leave",subject="family")
                social(g,"h","rejoin","join",subject="family")
                social(g,"h","again","support",subject="family",other="f")
                refuse(g)
                civic(g,"f","cancel","revokeEstate",other="h",reference="will")
                civic(g,"f","another","dependent",other="j")
                civic(g,"f","next","nominate",other="j")
            if mode!="success":
                refuse(g,amount=35 if mode=="debt" else 30)
                print("PASS rejected without mutation",mode)
                continue
            trade(g,"listing","offer","f",reference="tile",price=1,units=4)
            refuse(g)
            trade(g,"withdraw","close","f",reference="listing")
            refuse(g,amount=29)
            denied(g,"trade",actorId="f",kind="inherit",eventId="spoof",other="h",tick=0)
            social(g,"f","pledge","promise",other="j")
            social(g,"f","honored","kept",other="j",reference="pledge")
            g.call("learn",recordId="book",domain="lore",basis="canon",source="author",tick=0,text="Notes.",knownTo=["f"])
            for op,key,args in acts:
                assert g.call(op,**args)["applied"]
            g.call("save")
        original=slot.read_bytes()
        with GameConnection(config,slot) as g:
            assert g.call("govern",**settlement)["applied"]
            assert not g.call("govern",**settlement)["applied"]
            g.call("save")
        damaged(slot)
        with GameConnection(config,slot) as g:
            assert not g.call("govern",**settlement)["applied"]
            for op,key,args in acts:
                assert not g.call(op,**args)["applied"]
                denied(g,op,**(args|{key:"late"}))
            book,wallets,history,office,mind=state(g)
            assert [b["amount"] for b in wallets]==[0,60,30,30]
            assert sorted((l["id"],l["units"],l["owner"],l["holder"],l["site"]) for l in book["lots"])==[
                ("ore",4,"h","h","pit"),("tile",7,"h","h","yard")]
            assert "leader" not in office and not history["reports"] and "f" not in history["groups"][0]["members"]
            assert mind["actor"]["retiredAt"]==0
            denied(g,"transfer",**{"eventId":"ghost","from":"j","to":"f","amount":2})
            denied(g,"recordSocial",eventId="vote",actorId="f",tick=0,kind="support",other="h",subject="family")
            denied(g,"trade",eventId="ghost",actorId="f",kind="stock",site="place",good="new",units=1,tick=0)
            civic(g,"h","study","study",reference="archive")
            assert [r["origin"] for r in g.call("socialStatus",actorId="h")["reports"]]==["notes"]
            for a in "jk": social(g,a,"new"+a,"support",other="h",subject="family")
            assert g.call("institutionStatus",group="family",actorId="h")["leader"]=="h"
            assert {e["actorId"] for e in advance(g,40)["events"]}==set("hjk")
            g.call("save")
        with GameConnection(config,slot) as g:
            assert g.call("autonomyStatus",actorId="f")["actor"]["turns"]==0
            assert g.call("balance",accountId="h")["amount"]==60
        slot.write_bytes(original)
        with GameConnection(config,slot) as g:
            assert g.call("balance",accountId="h")["amount"]==30
            assert {l["owner"] for l in g.call("tradeStatus")["lots"]}=={"f"}
            assert {e["actorId"] for e in advance(g,40)["events"]}==set("fhjk")
        print("PASS separate inheritance, office and archive. Cash, two lots, retired scheduler, reopen and rewind")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        from autonomy import site
        from handoff import switch
        from check_handoff import advance
        config=root/"estate.json"
        config.write_text(json.dumps(dict(version=1,world="life",
            enable=["identity","social","institutions","economy","commerce","behavior","memory","retrieval","witnessReports"],
            provides=["accountIds","openingBalances","actorIds","opportunities","actionOutcomes","witnesses","reportIntents"])))
        settlement=dict(eventId="estate",kind="settleEstate",group="family",tick=0,actorId="f",other="h",reference="will",amount=30)
        run()
