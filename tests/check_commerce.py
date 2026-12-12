"""Exercise the extracted starter across real process boundaries."""
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied


def open_world(name, enabled=("commerce","economy","social","identity")):
    path=root/(name+".json")
    conf=dict(world=name,version=1,enable=enabled,provides=["accountIds","openingBalances","actorIds"])
    path.write_text(json.dumps(conf))
    return GameConnection(path,root/(name+".sim"))


def trade(g, event, kind, who, tick=0, **kw):
    args=dict(eventId=event,kind=kind,actorId=who,tick=tick,**kw)
    assert g.call("trade",**args)["applied"]
    assert not g.call("trade",**args)["applied"]
    return args


def setup(g, balances):
    for a,n in balances.items():
        g.call("openAccount",account=a,amount=n,currency="coin")
        g.call("bindActor",actorId=a,hostKey=a,kind="resident")


def check(g):
    v=g.call("tradeStatus")
    assert sum(x["units"] for x in v["lots"]+v["orders"])==10
    cash={a:g.call("balance",accountId=a)["amount"] for a in "abcdef"}
    assert min(cash.values())>=0 and sum(cash.values())+v["held"]==200
    return cash


def market():
    with open_world("market") as g:
        setup(g,dict(a=100,b=100,c=0,d=0,e=0,f=0))
        trade(g,"grain","stock","c",units=10,site="field",good="grain")
        trade(g,"offer","offer","c",units=10,reference="grain",price=8)
        buy=trade(g,"purchase","buy","a",units=10,price=8,good="grain",site="town",other="d",wage=2,due=8)
        denied(g,"trade",**(buy|dict(eventId="competitor",actorId="b")))
        denied(g,"transfer",eventId="overspend",**{"from":"a","to":"b"},amount=1)
        denied(g,"configure",world="market",version=1,provides=[],enable=[])
        assert check(g)["a"]==0
        g.call("save")
    steps=[("take","pickup","d",1,dict(site="field")),("road","move","d",2,dict(site="bridge")),
           ("move2","handover","d",3,dict(site="bridge",other="e")),("city","move","e",5,dict(site="town")),
           ("sell","deliver","e",6,dict(units=6)),("stop","cancel","a",9,{})]
    for event,kind,actor,tick,extra in steps:
        with open_world("market") as g:
            check(g)
            if event=="city":
                denied(g,"trade",eventId="stale",actorId="d",tick=5,kind="move",reference="purchase",site="town")
            if event=="stop":
                denied(g,"trade",eventId="late",actorId="e",tick=9,kind="deliver",reference="purchase",units=4)
            trade(g,event,kind,actor,tick,reference="purchase",**extra)
            check(g)
            g.call("save")
    with open_world("market") as g:
        cash=check(g)
        assert cash==dict(a=40,b=100,c=48,d=0,e=12,f=0)
        parcels={x["owner"]:(x["units"],x["holder"],x["site"]) for x in g.call("tradeStatus")["lots"]}
        assert parcels==dict(c=(4,"e","town"),a=(6,"a","town"))
        assert not g.call("trade",**buy)["applied"]
        trade(g,"restore","return","e",10,site="town",reference="stop")
        g.call("configure",world="market",version=1,enable=["economy"],provides=["accountIds","openingBalances"])
        g.call("configure",world="market",version=1,enable=[],provides=[])
        g.call("save")
        print("PASS competition, handover, 6 delivered, 4 returned, escrow, accounts",cash)
    with open_world("market") as g:
        assert check(g)==cash


def trust():
    for broken in [False,True]:
        with open_world("trust"+str(broken)) as g:
            setup(g,dict(a=10,b=0,c=0,d=0))
            g.call("openAccount",account="x",currency="other",amount=0)
            for seller in ("x","no-account"):
                trade(g,"stock"+seller,"stock",seller,good="cells",units=2,site="hub")
                trade(g,"low"+seller,"offer",seller,price=1,reference="stock"+seller,units=2)
            for seller in "bc":
                trade(g,"goods"+seller,"stock",seller,good="cells",units=2,site="hub")
                trade(g,"offer"+seller,"offer",seller,price=5,reference="goods"+seller,units=2)
            if broken:
                for event,kind,ref in [("p","promise",None),("f","broken","p")]:
                    g.call("recordSocial",eventId=event,actorId="b",kind=kind,tick=0,other="a",reference=ref)
            trade(g,"sale","buy","a",price=5,units=1,other="d",good="cells",site="hub",due=2)
            g.call("save")
        with open_world("trust"+str(broken)) as g:
            assert g.call("tradeStatus")["orders"][0]["seller"]==("c" if broken else "b")
    print("PASS equal offers: supplier b until broken promise, then c")


def production():
    with open_world("forge",["commerce"]) as g:
        for lot,who in [("fiber","a"),("stone","b"),("jig","b")]:
            trade(g,lot,"stock",who,units=4,site="yard",good=lot)
        trade(g,"swap","barter","a",other="b",reference="fiber",tool="stone")
        trade(g,"parts","produce","b",reference="fiber",tool="jig",good="cloth",units=4,waste=1)
        args=dict(eventId="firm",kind="venture",actorId="b",tick=0,price=4,wage=2,units=3,reference="parts")
        denied(g,"trade",**args)
        for who in "ac":
            trade(g,"need"+who,"shortage",who,good="cloth",site="yard")
        assert g.call("trade",**args)["applied"]
        g.call("save")
    with open_world("forge",["commerce"]) as g:
        v=g.call("tradeStatus")
        assert v["openFirms"]==["b"] and sum(i["units"] for i in v["lots"])==11
        assert next(i for i in v["lots"] if i["id"]=="jig")["condition"]==99
        trade(g,"closed","close","b",reference="firm")
    print("PASS barter, no cash provider, recorded waste and tool wear, demand and no-demand controls")


def finance():
    with open_world("priority") as g:
        setup(g,dict(a=80,b=0,c=20,d=0))
        trade(g,"shares","equity","a",other="b",price=60,due=10)
        trade(g,"savings","deposit","c",other="b",price=20,interestBps=500,due=3)
        trade(g,"tax","tax","b",1,other="d",price=5)
        denied(g,"trade",eventId="tooSoon",kind="dividend",actorId="b",tick=3,price=3,reference="shares")
        denied(g,"trade",eventId="solvent",kind="default",actorId="b",tick=4,reference="savings")
        trade(g,"repay","repay","b",4,reference="savings",price=21)
        trade(g,"payout","dividend","b",4,reference="shares",price=3)
        g.call("save")
    with open_world("priority") as g:
        assert [g.call("balance",accountId=a)["amount"] for a in "abcd"]==[23,51,21,5]
        assert {a["id"]:a["balance"] for a in g.call("tradeStatus")["agreements"]}=={"shares":60,"savings":0}
        denied(g,"trade",eventId="duplicate",kind="repay",actorId="b",tick=5,price=1,reference="savings")
    print("PASS deposit interest, tax, solvent default refusal, matured debt before dividend and reload")
    with open_world("finance") as g:
        setup(g,dict(a=110,b=0,c=0))
        trade(g,"credit","loan","a",other="b",price=100,interestBps=1000,due=10)
        trade(g,"job","wage","b",other="c",price=40)
        trade(g,"pay","repay","b",reference="credit",price=50)
        denied(g,"trade",eventId="early",kind="default",actorId="b",tick=10,reference="credit")
        trade(g,"bad","default","b",11,reference="credit")
        g.call("save")
    with open_world("finance") as g:
        assert [g.call("balance",accountId=a)["amount"] for a in "abc"]==[60,10,40]
        assert g.call("tradeStatus")["agreements"][0]["defaulted"]
    with open_world("overflow") as g:
        setup(g,dict(a=2,b=0,c=2**63-1))
        trade(g,"thing","stock","b",good="cell",units=1,site="hub")
        trade(g,"quote","offer","b",price=1,units=1,reference="thing")
        trade(g,"job","buy","a",other="c",good="cell",site="hub",price=1,wage=1,due=3,units=1)
        trade(g,"take","pickup","c",reference="job",site="hub")
        denied(g,"trade",eventId="over",actorId="c",kind="deliver",units=1,reference="job",tick=1)
        assert g.call("balance",accountId="b")["amount"]==0 and g.call("tradeStatus")["held"]==2
    print("PASS interest and default, wage overflow rejects both settlement legs")


if __name__=="__main__":
    if not __debug__:raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        market()
        trust()
        production()
        finance()
