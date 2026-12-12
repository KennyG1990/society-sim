"""Run the same supply contracts on an extracted starter and real checkpoint."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import sys
from check_commerce import setup, trade
from check_social import denied


def quote(g, expected=None):
    v=g.call("tradeStatus")
    assert sum(l["units"] for l in v["lots"]+v["orders"])==10
    assert sum(g.call("balance",accountId=a)["amount"] for a in "abcdef")+v["held"]==100
    assert v["openFirms"]==(["c"] if expected else [])
    assert [(o["price"],o["units"]) for o in v["offers"]]==([expected] if expected else []),v
    return v


def reject(g,kind,who="c",**data):
    before=g.call("tradeStatus")
    denied(g,"trade",kind=kind,eventId="invalid",actorId=who,tick=0,**data)
    assert g.call("tradeStatus")==before


def run():
    terms=dict(reference="batch",units=4,price=5,unitCost=3)
    local=dict(site="hub",good="cloth")
    order=dict(units=2,price=4,other="d",wage=1,due=3,**local)
    with GameConnection(path,db) as g:
        setup(g,dict(a=100,b=0,c=0,d=0,e=0,f=0))
        trade(g,"batch","stock","c",units=10,**local)
        reject(g,"supplyPolicy","a",**terms)
        for changes in [dict(units=11),dict(unitCost=5),dict(unitCost=-1),dict(unitCost=None)]:
            reject(g,"supplyPolicy",**(terms|changes))
        trade(g,"policy","supplyPolicy","c",**terms)
        reject(g,"offer",reference="batch",price=1,units=1)
        reject(g,"supplyPolicy",**terms)
        reject(g,"shortage","unknown",**local)
        for i,a in enumerate("caac"):
            trade(g,"demand"+str(i),"shortage",a,**local)
        trade(g,"remote","shortage","b",site="elsewhere",good="cloth")
        trade(g,"unrelated","shortage","b",site="hub",good="dye")
        quote(g)
        trade(g,"db","shortage","b",**local)
        quote(g,(4,4))
        denied(g,"recordSocial",kind="exit",tick=0,actorId="a",eventId="gone")
        g.call("configure",**(manifest|dict(enable=["social","identity","economy"])))
        denied(g,"recordSocial",kind="exit",tick=0,actorId="a",eventId="gone")
        g.call("configure",**manifest)
        reject(g,"give",reference="batch",other="b",units=1)
        reject(g,"close",reference="policy")
        reject(g,"retirePolicy","b",reference="policy")
        reject(g,"buy","b",**order)
        reject(g,"buy","a",**(order|dict(price=3)))
        for a in "ef":
            trade(g,"need"+a,"shortage",a,**local)
            quote(g,(5,4))
        for a in "efb": trade(g,"met"+a,"satisfied",a,**local)
        quote(g)
        trade(g,"again","shortage","b",**local)
        trade(g,"order","buy","a",**order)
        assert quote(g,(4,2))["held"]==10
        trade(g,"priority","shortage","e",**local)
        book=quote(g,(5,2))
        assert book["orders"][0]["price"]==4
        g.call("save")
    original=db.read_bytes()
    for cancel in (True,False):
        db.write_bytes(original)
        with GameConnection(path,db) as g:
            assert quote(g,(5,2))==book
            trade(g,"drop","satisfied","e",**local)
            if cancel:
                trade(g,"refund","cancel","a",reference="order")
                assert quote(g,(4,2))["held"]==0
                assert g.call("balance",accountId="a")["amount"]==100
                trade(g,"withdraw","retirePolicy","c",reference="policy")
                quote(g)
                trade(g,"renew","supplyPolicy","c",**terms)
                quote(g,(4,4))
            else:
                trade(g,"load","pickup","d",reference="order",site="hub")
                trade(g,"first","deliver","d",reference="order",units=1)
                assert quote(g,(4,2))["held"]==5
                trade(g,"last","deliver","d",reference="order",units=1)
                assert quote(g)["held"]==0
                assert [g.call("balance",accountId=a)["amount"] for a in "acd"]==[90,8,2]
                trade(g,"fresh","shortage","a",**local)
                quote(g,(4,2))
                trade(g,"next","buy","a",**order)
                assert not quote(g).get("supplyPolicies")
                trade(g,"againLoad","pickup","d",reference="next",site="hub")
                trade(g,"finish","deliver","d",reference="next",units=2)
                trade(g,"third","supplyPolicy","c",**terms)
                quote(g)
                trade(g,"gift","give","c",reference="batch",units=6,other="b")
                assert not quote(g).get("supplyPolicies")
            final=g.call("tradeStatus")
            g.call("save")
        with GameConnection(path,db) as g:
            assert g.call("tradeStatus")==final
        print("PASS", "refund and fresh consent" if cancel else "partial and full settlement, paid 8+2, cap and title change")
    print("PASS dormant until distinct local demand, cost, affordability, withdrawal, parked exit, repricing and restart")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as archive: archive.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path,db=root/"market.json",root/"market.sim"
        manifest=dict(world="market",version=1,enable=["identity","social","economy","commerce"],
                      provides=["actorIds","accountIds","openingBalances"])
        path.write_text(json.dumps(manifest))
        run()
