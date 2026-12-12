"""Exercise authorization, payment and continuity without a privileged participant."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied


def act(g, key, kind, actor, **kw):
    fields=dict(eventId=key,kind=kind,actorId=actor,group="circle",tick=1,**kw)
    assert g.call("govern",**fields)["applied"]
    assert not g.call("govern",**fields)["applied"]


def social(g, key, actor, kind, **kw):
    g.call("recordSocial",eventId=key,tick=1,actorId=actor,kind=kind,**kw)


def view(g, actor="s"):
    return g.call("institutionStatus",group="circle",actorId=actor)


def society():
    with GameConnection(path,db) as g:
        for actor in "fwsr":
            g.call("bindActor",actorId=actor,hostKey=actor,kind="member",capabilities=["witness"])
            g.call("openAccount",account=actor,currency="coin",amount=25)
        g.call("openAccount",account="fund",currency="coin",amount=0)
        denied(g,"govern",eventId="no-group",tick=1,actorId="f",kind="charter",group="circle",account="fund",site="park")
        social(g,"found","f","found",subject="circle")
        for a in "wsr":
            social(g,"join"+a,a,"join",subject="circle")
        denied(g,"govern",eventId="no-vote",tick=1,actorId="f",kind="charter",group="circle",account="fund",site="park")
        for a in "wsr":
            social(g,"back"+a,a,"support",subject="circle",other="f")
        act(g,"charter","charter","f",account="fund",site="park")
        denied(g,"bindActor",actorId="fund",hostKey="ghost",kind="member")
        denied(g,"trade",eventId="treasury",tick=1,kind="stock",actorId="fund",units=1,good="tool",site="park")
        g.call("trade",eventId="tile",tick=1,kind="stock",actorId="s",units=1,good="tile",site="park")
        g.call("trade",eventId="offer",tick=1,kind="offer",actorId="s",units=1,reference="tile",price=1)
        denied(g,"trade",eventId="reserve",tick=1,kind="buy",actorId="r",units=1,price=1,
               other="fund",good="tile",wage=1,due=2,site="park")
        assert g.call("tradeStatus")["held"]==0
        job=dict(eventId="lesson",actorId="f",tick=1,kind="serve",group="circle",service="lesson",site="park",
                 other="w",reference="r",amount=8)
        denied(g,"govern",**job)
        act(g,"staff","volunteer","w")
        denied(g,"govern",**job)
        act(g,"collect","contribute","s",amount=10)
        denied(g,"transfer",**dict(eventId="bypass",to="w",amount=3),**{"from":"fund"})
        denied(g,"govern",**(job|dict(actorId="w")))
        denied(g,"govern",**(job|dict(site="elsewhere")))
        denied(g,"govern",**(job|dict(service="fire",account="unreported")))
        assert g.call("govern",**job)["applied"]
        assert not g.call("govern",**job)["applied"]
        denied(g,"govern",**(job|dict(eventId="double",amount=1)))
        assert view(g)["funds"]==2 and g.call("balance",accountId="w")["amount"]==33
        assert sum(g.call("balance",accountId=a)["amount"] for a in [*"fwsr","fund"])==100
        act(g,"dependent","dependent","f",other="s")
        denied(g,"govern",eventId="child",tick=1,group="circle",kind="volunteer",actorId="s")
        act(g,"mature","mature","f",other="s")
        social(g,"story","f","see",subject="song",predicate="rhythm",value="three")
        social(g,"private","f","see",subject="song",predicate="origin",value="secret",private=True)
        denied(g,"govern",eventId="private",tick=1,group="circle",kind="archive",actorId="f",reference="private")
        act(g,"book","archive","f",reference="story")
        act(g,"withdraw","review","r",reference="lesson")
        assert "leader" not in view(g)
        denied(g,"govern",**(job|dict(eventId="lost",amount=1)))
        g.call("save")
    prior=db.read_bytes()
    with GameConnection(path,db) as g:
        social(g,"exit","f","exit")
        for a in "wr":
            social(g,"new"+a,a,"support",subject="circle",other="s")
        assert view(g)["leader"]=="s"
        assert not view(g)["lessons"]
        act(g,"read","study","s",reference="book")
        assert g.call("socialStatus",actorId="s")["reports"][0]["channel"]=="archive"
        assert not g.call("socialStatus",actorId="w")["reports"]
        assert view(g)["lessons"][0]["observer"]=="f" and not view(g,"w")["lessons"]
        denied(g,"govern",eventId="unwritten",tick=1,group="circle",kind="study",actorId="r",reference="private")
        denied(g,"govern",eventId="after",tick=1,group="circle",kind="contribute",actorId="f",amount=1)
        last=view(g)
        g.call("save")
    with GameConnection(path,db) as g:
        assert view(g)==last
        denied(g,"transfer",**{"eventId":"late","from":"fund","to":"s","amount":2})
        denied(g,"configure",version=1,world="public",enable=["economy"],provides=["accountIds","openingBalances"])
    db.write_bytes(prior)
    with GameConnection(path,db) as g:
        assert "leader" not in view(g) and not view(g)["lessons"]
        act(g,"renew","contribute","f",amount=1)
    print("PASS mandate, staff, funding, jurisdiction, no invented report, wage once, lost support, succession, archive and rewind")


def emergency(root, service):
    manifest = json.loads((root/"witness-dispatch.json").read_text())
    manifest["enable"] = ["memory", "witnessReports", "law", service, "identity", "economy", "social", "institutions"]
    manifest["provides"] += ["accountIds", "openingBalances"]
    config = root/(service+".json")
    config.write_text(json.dumps(manifest))
    slot = config.with_suffix(".sim")
    response = dict(reportId="signal", service=service)
    job = dict(eventId="paid", actorId="f", tick=1, kind="serve", group="circle", service=service,
               site="park", other="w", reference="r", amount=8, account="signal")
    with GameConnection(config, slot) as g:
        for actor in "fwrs":
            g.call("bindActor", actorId=actor, hostKey=actor, kind="member", capabilities=["witness"])
            g.call("openAccount", account=actor, currency="coin", amount=25)
        g.call("openAccount", account="fund", currency="coin", amount=0)
        social(g,"found","f","found",subject="circle")
        for a in "wrs":
            social(g,"join"+a,a,"join",subject="circle")
            social(g,"back"+a,a,"support",subject="circle",other="f")
        act(g,"charter","charter","f",account="fund",site="park")
        act(g,"staff","volunteer","w")
        act(g,"collect","contribute","s",amount=20)
        g.call("registerUnit", service=service, unitId="w")
        denied(g,"requestResponse",**response)
        denied(g,"govern",**job)
        g.call("observe", eventId="smoke", tick=1, text="Smoke by the path.", site="park", kind="smoke", witnesses=["r"])
        denied(g,"reportFromMemory",reportId="signal",actorId="s",eventId="smoke")
        denied(g,"requestResponse",**response)
        g.call("reportFromMemory",reportId="signal",actorId="r",eventId="smoke")
        assert "subject" not in g.call("reviewReport",reportId="signal")["report"]
        assert g.call("requestResponse",**response)["unitId"]=="w"
        denied(g,"govern",**job)
        g.call("arrive",**response,unitId="w",site="park")
        denied(g,"govern",**job)
        assert view(g)["funds"]==20
        g.call("save")
    with GameConnection(config, slot) as g:
        g.call("resolve",**response,unitId="w",outcome="checked")
        assert g.call("govern",**job)["applied"]
        assert g.call("recall",actorId="s")==[]
        g.call("save")
    with GameConnection(config, slot) as g:
        assert not g.call("govern",**job)["applied"]
        denied(g,"govern",**(job|dict(eventId="repeat",tick=2)))
        assert view(g)["funds"]==12 and g.call("balance",accountId="w")["amount"]==33
        assert len(view(g)["services"])==1
    print("PASS", service, "witness to paid dispatch, restart, no double wage, unnamed subject")


if __name__=="__main__":
    if not __debug__:raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"people.json"
        db=root/"people.sim"
        path.write_text(json.dumps(dict(version=1,world="public",enable=["identity","social","commerce","economy","institutions"],
                                      provides=["accountIds","openingBalances","actorIds"])))
        society()
        for service in ("fire","police"):
            emergency(root, service)
