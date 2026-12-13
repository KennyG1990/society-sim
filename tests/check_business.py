"""Black-box business cycles on a portable starter with independent cash and inventory checks."""
import hashlib
import importlib.util
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commerce import trade
from check_social import denied

policy=dict(maxInput=3,maxTool=5,freight=1,budget=50,lossLimit=2,deliveryTicks=12)
actors="OWXYZABCHK"
local=dict(site="home",good="part")


def config(name):
    path=root/(name+".json")
    path.write_text(json.dumps(dict(world=name,version=1,enable=["economy","commerce"],
                                    provides=["accountIds","openingBalances"])))
    return path,path.with_suffix(".sim")


def open_market(g,cash=50):
    for a in actors:
        g.call("openAccount",account=a,currency="unit",amount=cash if a=="O" else 100)


def offer(g,name,who,good,price,units=10):
    trade(g,name,"stock",who,good=good,site="yard",units=units)
    trade(g,name+"Offer","offer",who,reference=name,units=units,price=price)


def freight(g,name,who="H",good="raw",at=0):
    trade(g,name,"freightBid",who,at,site="yard",destination="home",good=good,units=2,
          transit=1,due=200,wage=1)


def seed(g,cash=50,terms=policy,wear=False,price=15,bids=True,stock=True,work=True,demand=True,units=9):
    open_market(g,cash)
    trade(g,"initial","stock","O",site="home",good="raw",units=2)
    trade(g,"machine","stock","O",site="home",good="tool",units=1)
    if wear:
        trade(g,"wearInput","stock","O",site="home",good="old",units=99)
        for i in range(99):
            trade(g,"old"+str(i),"produce","O",reference="wearInput",good="oldOutput",units=1,tool="machine")
    trade(g,"p","workshop","O",reference="initial",tool="machine",price=price,wage=2,unitCost=1,
          units=units,due=200,waste=1,business=terms,**local)
    if work:
        trade(g,"hire","applyWork","W",units=1,wage=2,due=150,term=dict(permitId="p",shifts=2),**local)
    if demand:
        for a in "ABCK":
            trade(g,"report"+a,"shortage",a,**local)
    if stock:
        offer(g,"cheap","X","raw",2)
        offer(g,"backup","Y","raw",3)
    if bids:
        for i in range(5):
            freight(g,"trip"+str(i))


def status(g):
    v=g.call("tradeStatus")
    return v,v["workshops"][0],v["workshops"][0]["business"]


def audit(g,total=950):
    v,s,b=status(g)
    balances={a:g.call("balance",accountId=a)["amount"] for a in actors}
    assert sum(balances.values())+v["held"]==total and min(balances.values())>=0
    assert sum(l["units"] for l in v["lots"]+v["orders"] if l["good"]=="raw")+s["produced"]*2==22
    assert sum(l["units"] for l in v["lots"]+v["orders"] if l["good"]=="part")==s["produced"]
    return v,balances


def look(g,key,at):
    return g.call("planBusiness",eventId=key,permitId="p",tick=at)


def pulse(g,key,at,want):
    x=look(g,key,at)
    assert x["state"]==want,x
    if "next" in x:
        assert g.call("trade",**x["next"])["applied"]
        assert not g.call("trade",**x["next"])["applied"]
    return x


def batch(g,key,at):
    x=g.call("planWorkshop",eventId=key,tick=at,**local)
    assert x["state"]=="ready",x
    b=x["batch"]
    assert g.call("trade",**b)["applied"]
    assert not g.call("trade",**b)["applied"]
    return x


def take(g,order,at,who="H"):
    trade(g,"take"+order,"pickup",who,at,site="yard",reference=order)
    trade(g,"move"+order,"move",who,at+1,site="home",reference=order)


def finish(g,order,at,units=1,who="H"):
    return trade(g,"finish"+order+str(at),"deliver",who,at,units=units,reference=order)


def supply(g,k,at,good="materials"):
    pulse(g,k+"want",at,good)
    pulse(g,k,at,"source")
    take(g,k,at+1)
    finish(g,k,at+3,2 if good=="materials" else 1)


def cycles(cancel):
    pair=config("partial"+str(cancel))
    with GameConnection(*pair) as g:
        seed(g)
        assert pulse(g,"before",0,"supplied")==dict(state="supplied")
        first=batch(g,"start",0)
        assert first["batch"]["other"]=="W"
        assert first["inputs"]==[dict(lotId="initial",units=2,unitCost=1)]
        tentative=look(g,"want",1)["next"]
        for wrong in [dict(price=4),dict(units=4),dict(reference="other"),dict(wage=2),dict(due=75)]:
            denied(g,"trade",**(tentative|wrong))
        pulse(g,"want",1,"materials")
        pulse(g,"reserve",1,"source")
        v,m=audit(g)
        assert v["held"]==6 and v["orders"][0]["seller"]=="X" and m["O"]==42
        assert pulse(g,"again",1,"inTransit")==dict(state="inTransit")
        trade(g,"failure","supplierFailed","O",1,reference="reserve")
        pulse(g,"new",1,"source")
        v,m=audit(g)
        assert v["held"]==8 and v["orders"][0]["seller"]=="Y" and m["O"]==40
        take(g,"new",2)
        delivered=finish(g,"new",4)
        assert status(g)[2]["spent"]==4
        assert g.call("planWorkshop",tick=4,eventId="early",**local)["state"]=="idle"
        snapshot=audit(g)
        g.call("save")
    with GameConnection(*pair) as g:
        assert audit(g)==snapshot
        assert not g.call("trade",**delivered)["applied"]
        assert not pulse(g,"retry",5,"inTransit").get("next")
        if cancel:
            trade(g,"cancel","cancel","O",14,reference="new")
            assert pulse(g,"one",15,"materials")["next"]["units"]==1
            pulse(g,"topup",15,"source")
            take(g,"topup",16)
            finish(g,"topup",18)
        else:
            finish(g,"new",5)
        b=batch(g,"b2",19)
        assert sorted(r["unitCost"] for r in b["inputs"])==([3,4] if cancel else [4,4])
        assert len(b["inputs"])==2 and b["batch"]["other"]=="W"
        v,s,company=status(g)
        assert s["expenses"]==(13 if cancel else 14) and company["spent"]==(7 if cancel else 8)
        assert not v.get("applications") and pulse(g,"need",20,"noWorker")==dict(state="noWorker")
        trade(g,"newWorker","applyWork","Z",20,units=1,wage=1,due=180,**local)
        supply(g,"more",20)
        assert batch(g,"b3",24)["batch"]["other"]=="Z"
        final=audit(g)
        assert final[1]["W"]==104 and final[1]["Z"]==101
        g.call("save")
    with GameConnection(*pair) as g: assert audit(g)==final
    print("PASS cancellation",cancel,"linked partial deliveries, worker rotation, expenses",s["expenses"])
    damage(*pair)


def damage(path,slot):
    original=slot.read_bytes()
    h,raw=original.split(b"\n",1)
    for edit in ("freight","limit","hours","lots"):
        data=json.loads(raw[32:])
        rows={r["input"]["eventId"]:r["input"] for r in data["commerce"]["events"]}
        if edit=="freight": rows["want"]["wage"]+=1
        if edit=="limit": rows["p"]["business"]["budget"]=1
        if edit=="hours": rows["hire"]["term"]["shifts"]=1
        if edit=="lots": rows["finishnew4"]["units"]=2
        payload=json.dumps(data).encode()
        slot.write_bytes(h+b"\n"+hashlib.sha256(payload).digest()+payload)
        try:
            with GameConnection(path,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
                raise AssertionError("Accepted "+edit)
        except ValueError:
            pass
    slot.write_bytes(original)


def equipment():
    pair=config("equipment")
    with GameConnection(*pair) as g:
        seed(g,wear=True)
        offer(g,"newTool","Y","tool",4,1)
        freight(g,"tools",good="tool")
        batch(g,"first",1)
        supply(g,"press",2,"equipment")
        assert status(g)[2]["currentTool"]=="finishpress5"
        supply(g,"materials",6)
        b=batch(g,"second",10)
        assert b["batch"]["tool"]=="finishpress5"
        v,s,company=status(g)
        assert company["spent"]==11 and s["expenses"]==17
        assert {l["id"]:l["condition"] for l in v["lots"] if l["good"]=="tool"}=={"machine":0,"finishpress5":99}
        final=audit(g)
        g.call("save")
    with GameConnection(*pair) as g: assert audit(g)==final
    print("PASS one exhausted tool, real replacement and input freight charged once")


def controls():
    for state,fields in [("budget",dict(terms=policy|dict(budget=7))),("noMargin",dict(price=10)),
                         ("unfunded",dict(cash=11)),("noSupplier",dict(stock=False)),
                         ("noCarrier",dict(bids=False)),("noDemand",dict(demand=False))]:
        with GameConnection(*config(state)) as g:
            seed(g,**fields)
            if state!="noDemand": batch(g,"start",0)
            if state in ("noCarrier","noSupplier"):
                pulse(g,"want",1,"materials")
                pulse(g,"try",1,"source")
                assert status(g)[0]["procurement"][0]["state"]==state
            else: assert pulse(g,"try",1,state)==dict(state=state)
            assert status(g)[0]["held"]==0
    print("PASS entry, margin, budget, lack of cash, supply and carrier controls")


def forecast():
    for case in ("expired","currency","withdraw","beforeSource","horizon","last","revision"):
        with GameConnection(*config(case)) as g:
            seed(g,units=1 if case=="last" else 9,wear=case=="horizon")
            batch(g,"first",1)
            if case=="last":
                assert pulse(g,"stop",1,"sellThrough")==dict(state="sellThrough")
                assert any(o["id"]=="first" for o in status(g)[0]["offers"])
                continue
            if case in ("beforeSource","revision"):
                pulse(g,"planned",2,"materials")
                previous=look(g,"place",2)["next"]
            trade(g,"quit","withdrawWork","W",2,reference="hire")
            if case=="currency":
                g.call("openAccount",account="outside",amount=0,currency="other")
                trade(g,"wrong","applyWork","outside",2,units=1,wage=1,due=30,**local)
            if case in ("expired","horizon","revision"):
                due={"expired":4,"horizon":7,"revision":50}[case]
                trade(g,"new","applyWork","Z",2,units=1,wage=1,due=due,**local)
            if case in ("beforeSource","revision"):
                denied(g,"trade",**previous)
                pulse(g,"end",2,"requirementsChanged" if case=="revision" else "noWorker")
                assert status(g)[0]["procurement"][0]["state"]=="stopped"
            else: assert pulse(g,"hold",2,"noWorker")==dict(state="noWorker")
            assert status(g)[0]["held"]==0
    print("PASS expired and withdrawn terms, foreign currency, changed application, two-trip horizon and final listing")


def improved():
    pair=config("lowerWaste")
    path=pair[0]
    path.write_text(json.dumps(json.loads(path.read_text())|dict(enable=["commerce","economy","identity","behavior","deliberation"],
        provides=["accountIds","openingBalances","actorIds","opportunities","actionOutcomes"])))
    with GameConnection(*pair) as g:
        for a in actors: g.call("bindActor",actorId=a,hostKey=a,kind="participant",capabilities=["paidWork","witness"])
        open_market(g)
        trade(g,"one","stock","O",site="home",good="raw",units=1)
        trade(g,"machine","stock","O",site="home",good="tool",units=1)
        trade(g,"p","workshop","O",reference="one",tool="machine",price=15,wage=2,unitCost=1,
              units=4,due=50,waste=1,business=policy,study="yield",**local)
        trade(g,"hire","applyWork","W",units=1,wage=2,due=40,**local)
        trade(g,"noLesson","applyWork","Z",units=1,wage=2,due=30,**local)
        for who in "ABC": trade(g,"need"+who,"shortage",who,**local)
        proposed=look(g,"plan",0)["next"]
        assert proposed["units"]==1
        for x in range(4): g.call("measure",eventId="m"+str(x),study="yield",actorId="W" if x<3 else "C",input=x,output=0)
        denied(g,"trade",**proposed)
        assert pulse(g,"safe",0,"supplied")==dict(state="supplied")
        assert batch(g,"first",0)["batch"]["waste"]==0
        assert pulse(g,"next",0,"materials")["next"]["units"]==1
        g.call("save")
    original=pair[1].read_bytes()
    h,raw=original.split(b"\n",1)
    data=json.loads(raw[32:])
    data["commerce"]["events"][-1]["input"]["bidId"]="noLesson"
    payload=json.dumps(data).encode()
    pair[1].write_bytes(h+b"\n"+hashlib.sha256(payload).digest()+payload)
    try:
        with GameConnection(*pair,expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Transferred measured waste to an untaught worker")
    except ValueError:
        pass
    pair[1].write_bytes(original)
    with GameConnection(*pair) as g:
        g.call("measure",eventId="m4",study="yield",actorId="A",input=4,output=5)
        pulse(g,"rethink",0,"requirementsChanged")
        assert pulse(g,"fresh",0,"materials")["next"]["units"]==2
        assert not status(g)[0]["held"]
        g.call("save")
    with GameConnection(*pair) as g: assert status(g)[2]["pendingId"]=="fresh"
    print("PASS measurement saves a purchase, partial historical evidence survives, contradiction replans")


def sell(g,lot,key,who,at,price=1):
    trade(g,"stop"+key,"close","O",at,reference=lot)
    trade(g,"sale"+key,"offer","O",at,reference=lot,units=1,price=price)
    trade(g,key,"buy",who,at,reference="sale"+key,units=1,price=price,other="Z",due=150,**local)


def wind_down():
    pair=config("loss")
    with GameConnection(*pair) as g:
        seed(g)
        trade(g,"continue","applyWork","Z",units=1,wage=2,due=200,**local)
        trade(g,"debt","loan","K",price=10,due=120,other="O")
        batch(g,"b1",0)
        supply(g,"s1",1)
        batch(g,"b2",5)
        sell(g,"b1","cheap1","A",6)
        assert status(g)[2]["losses"]==0
        trade(g,"back","cancel","A",6,reference="cheap1")
        assert status(g)[2]["losses"]==0
        trade(g,"again","offer","O",6,reference="back",price=1,units=1)
        trade(g,"refundSale","buy","A",6,reference="again",units=1,price=1,other="Z",due=40,**local)
        trade(g,"get1","pickup","Z",7,reference="refundSale",site="home")
        finish(g,"refundSale",8,who="Z")
        assert status(g)[2]["losses"]==1
        pulse(g,"p2",9,"materials")
        pulse(g,"open",9,"source")
        sell(g,"b2","cheap2","B",10)
        trade(g,"get2","pickup","Z",11,site="home",reference="cheap2")
        finish(g,"cheap2",12,who="Z")
        v,s,b=status(g)
        assert s["closed"] and b["closedBecause"]=="realizedLoss" and v["held"]==6
        assert pulse(g,"noMore",12,"inTransit")==dict(state="inTransit")
        g.call("save")
    with GameConnection(*pair) as g:
        take(g,"open",13)
        finish(g,"open",15,2)
        assert pulse(g,"after",16,"closed")==dict(state="closed")
        assert g.call("planWorkshop",eventId="bad",tick=16,**local)["state"]=="idle"
        assert status(g)[0]["agreements"][0]["balance"]==10
        trade(g,"paid","repay","O",16,price=10,reference="debt")
        final=audit(g)
        assert final[0]["held"]==0
        g.call("save")
    with GameConnection(*pair) as g: assert audit(g)==final
    print("PASS refund is not a loss, two losses stop entry, existing freight and debt settled after closure")


def part_loss():
    with GameConnection(*config("partLoss")) as g:
        open_market(g)
        trade(g,"raw","stock","O",site="home",good="raw",units=10)
        trade(g,"machine","stock","O",site="home",good="tool",units=1)
        trade(g,"p","workshop","O",reference="raw",tool="machine",price=15,wage=2,unitCost=1,
              units=9,due=100,waste=1,business=policy|dict(lossLimit=1),**local)
        trade(g,"job","applyWork","W",units=2,wage=2,due=50,**local)
        for a in "ABCK": trade(g,"ask"+a,"shortage",a,**local)
        batch(g,"start",0)
        trade(g,"sale","buy","A",reference="start",units=1,price=15,other="Z",due=20,**local)
        trade(g,"first","pickup","Z",1,reference="sale",site="home")
        finish(g,"sale",2,who="Z")
        assert batch(g,"b2",3)["batch"]["units"]==2
        sell(g,"b2","discount","B",4)
        trade(g,"next","pickup","Z",5,reference="discount",site="home")
        finish(g,"discount",6,who="Z")
        v,s,b=status(g)
        assert s["closed"] and b["losses"]==1
        assert next(l["units"] for l in v["lots"] if l["id"]=="b2")==1
    print("PASS one sold unit from two realizes its own loss, unsold unit remains owned")


def prior(path):
    with TemporaryDirectory() as tmp:
        with ZipFile(path) as z: z.extractall(tmp)
        spec=importlib.util.spec_from_file_location("previous",Path(tmp)/"client.py")
        old=importlib.util.module_from_spec(spec)
        spec.loader.exec_module(old)
        pair=config("previous")
        with old.GameConnection(*pair) as g:
            open_market(g)
            denied(g,"planBusiness",eventId="unsupported",permitId="p",tick=0)
            trade(g,"initial","stock","O",site="home",good="raw",units=4)
            trade(g,"tool","stock","O",site="home",good="tool",units=1)
            trade(g,"p","workshop","O",reference="initial",tool="tool",units=4,price=10,wage=2,
                  unitCost=2,waste=1,due=20,**local)
            trade(g,"worker","applyWork","W",wage=2,due=20,units=1,**local)
            for a in "ABC": trade(g,"want"+a,"shortage",a,**local)
            batch(g,"made",0)
            before=g.call("tradeStatus")
            g.call("save")
        save=pair[1].read_bytes()
        with GameConnection(*pair) as g:
            assert g.call("tradeStatus")==before
            batch(g,"next",1)
            g.call("save")
        pair[1].write_bytes(save)
        with old.GameConnection(*pair) as g: assert g.call("tradeStatus")==before
        print("PASS previous batch proof reopened, continued, original paired rollback")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(tmp)
        sys.path.insert(0,tmp)
        from client import GameConnection
        if "--measurement" in sys.argv:
            improved()
            sys.exit(0)
        controls()
        forecast()
        improved()
        cycles(False)
        cycles(True)
        equipment()
        wind_down()
        part_loss()
        if len(sys.argv)>2: prior(sys.argv[2])
