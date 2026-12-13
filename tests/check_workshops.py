"""Public host exercises. Run with a fresh starter ZIP and optionally --baseline on p79."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import hashlib
import json
import random
import sys

from check_commerce import trade
from check_social import denied
from check_instruction import record, civic


def manifest(name, modules=()):
    path=root/(name+".json")
    path.write_text(json.dumps(dict(world=name,version=1,enable=["commerce","economy",*modules],
        provides=["accountIds","openingBalances","actorIds","opportunities","actionOutcomes","placeIds","goodIds"])))
    return path,path.with_suffix(".sim")


def plan(g, event="start", tick=0):
    return g.call("planWorkshop",eventId=event,tick=tick,**local).get("batch")


def commit(g,batch):
    assert g.call("trade",**batch)["applied"]
    assert not g.call("trade",**batch)["applied"]


def markets(g, owner="L", price=12, cost=1, waste=1, raw=24, **extra):
    trade(g,"feed"+owner,"stock",owner,site="hub",good="raw",units=raw)
    trade(g,"machine"+owner,"stock",owner,site="hub",good="tool",units=1)
    trade(g,"permit"+owner,"workshop",owner,reference="feed"+owner,tool="machine"+owner,
          price=price,units=10,wage=3,unitCost=cost,waste=waste,due=500,**local,**extra)


def apply(g,worker="B",wage=2):
    trade(g,"bid"+worker,"applyWork",worker,units=8,wage=wage,due=500,**local)


def gap(g,who="DE",at=0):
    for actor in who:
        trade(g,"want"+actor+str(at),"shortage",actor,at,**local)


def market(g, actors, budget=20):
    for a in actors:
        g.call("openAccount",account=a,currency="coin",amount=budget if a=="L" else 100)


def state(g):
    v=g.call("tradeStatus")
    cash={a:g.call("balance",accountId=a)["amount"] for a in people}
    assert sum(cash.values())+v["held"]==20+100*(len(people)-1)
    made=sum(s["produced"] for s in v.get("workshops",[]))
    assert sum(x["units"] for x in v["lots"]+v["orders"])==50-made,(v,made)
    return v,cash


def main_world(name,cancel):
    path,db=manifest(name)
    with GameConnection(path,db) as g:
        market(g,people)
        markets(g)
        markets(g,"A",price=14)
        apply(g,"C",3)
        apply(g)
        assert plan(g) is None
        gap(g,"D")
        trade(g,"twice","shortage","D",**local)
        assert plan(g) is None
        gap(g,"EFG")
        initial=state(g)
        batch=plan(g)
        assert batch["actorId"]=="L" and batch["other"]=="B" and batch["units"]==1
        for bad in [dict(wage=1),dict(other="C"),dict(units=2),dict(waste=0),dict(tool="machineA"),
                    dict(actorId="A"),dict(price=40),dict(reference="permitA"),dict(proof="wrong")]:
            denied(g,"trade",**(batch|bad))
        assert initial==state(g)
        g.call("save")
    with GameConnection(path,db) as g:
        assert batch==plan(g)
        trade(g,"exit","withdrawWork","B",reference="bidB")
        denied(g,"trade",**batch)
        batch=plan(g)
        assert batch["other"]=="C"
        commit(g,batch)
        v,cash=state(g)
        assert cash["C"]==103 and cash["L"]==17
        assert next(x for x in v["lots"] if x["id"]=="machineL")["condition"]==99
        assert plan(g,"other") is None
        denied(g,"trade",eventId="double",actorId="A",kind="produce",other="C",tick=0,
               reference="feedA",units=1,good="other",wage=1)
        trade(g,"order","buy","D",units=1,price=12,wage=2,other="H",due=8,**local)
        v,cash=state(g)
        assert v["held"]==14 and plan(g,"second",1)["units"]==1
        g.call("save")
    with GameConnection(path,db) as g:
        if cancel:
            trade(g,"refund","cancel","D",1,reference="order")
        else:
            trade(g,"pick","pickup","H",1,reference="order",site="hub")
            trade(g,"delivered","deliver","H",2,reference="order",units=1)
        v,cash=state(g)
        shop=v["workshops"][0]
        assert shop["expenses"]==5 and shop["revenue"]==(0 if cancel else 12)
        assert cash["H"]==(100 if cancel else 102)
        next_batch=plan(g,"second",3)
        assert next_batch["units"]==(1 if cancel else 2),next_batch
        commit(g,next_batch)
        if not cancel:
            trade(g,"another","buy","E",3,other="H",price=12,units=2,due=5,**local)
            trade(g,"load","pickup","H",4,reference="another",site="hub")
            trade(g,"part","deliver","H",5,reference="another",units=1)
            trade(g,"undo","cancel","E",6,reference="another")
            assert state(g)[0]["workshops"][0]["revenue"]==24
        trade(g,"end","shutWorkshop","L",7,reference="permitL")
        assert plan(g,"new",8)["actorId"]=="A"
        trade(g,"end2","shutWorkshop","A",8,reference="permitA")
        assert plan(g,"none",9) is None
        final=state(g)
        g.call("save")
    with GameConnection(path,db) as g:
        assert state(g)==final
        assert not g.call("trade",**batch)["applied"]
    corrupt(path,db)
    print("PASS",name,"paid",cash["C"]-100,"revenue",shop["revenue"],"next",next_batch["units"])


def chain():
    # The same accounts, one tool and one permit survive repeated procurement and credit.
    path,db=manifest("chain")
    path.write_text(json.dumps(json.loads(path.read_text())|dict(checkpointEncoding="br1")))
    for start in range(0,48,8):
        with GameConnection(path,db) as g:
            if start==0:
                market(g,"LABDEH",0)
                trade(g,"grant","wage","A",other="D",price=90)
                trade(g,"feed","stock","L",site="hub",good="raw",units=96)
                trade(g,"press","stock","L",site="hub",good="press",units=1)
                trade(g,"permit","workshop","L",reference="feed",tool="press",unitCost=0,
                      price=2,wage=1,waste=1,units=48,due=200,**local)
                trade(g,"single","applyWork","B",units=1,wage=1,due=200,**local)
                gap(g)
                assert not plan(g)
                trade(g,"fund","loan","A",other="L",price=1,due=200)
            for i in range(start,start+8):
                t=i*4
                k=str(i)
                if i: gap(g,"D",t)
                b=plan(g,"make"+k,t)
                assert b["units"]==1 and b["other"]=="B",(i,b)
                commit(g,b)
                trade(g,"mandate"+k,"procure","D",t,units=1,price=2,wage=1,due=t+3,**local)
                trade(g,"freight"+k,"freightBid","H",t,destination="hub",units=1,wage=1,
                      transit=1,due=t+3,**local)
                trade(g,"source"+k,"source","D",t,reference="mandate"+k)
                v=g.call("tradeStatus")
                assert v["held"]==3 and v["workshops"][0]["revenue"]==2*i
                for kind,offset,extra in (("pickup",1,dict(site="hub")),("move",2,dict(site="hub")),
                                          ("deliver",3,dict(units=1))):
                    trade(g,kind+k,kind,"H",t+offset,reference="source"+k,**extra)
                assert plan(g,"idle"+k,t+3) is None
            g.call("save")
    with GameConnection(path,db) as g:
        trade(g,"repay","repay","L",192,reference="fund",price=1)
        v=g.call("tradeStatus")
        cash={a:g.call("balance",accountId=a)["amount"] for a in "LABDEH"}
        assert cash==dict(L=48,A=10,B=148,D=46,E=100,H=148),cash
        assert v["held"]==0 and not v["orders"] and not v["offers"]
        assert len(v["procurement"])==48 and all(p["state"]=="fulfilled" for p in v["procurement"])
        assert len(v["lots"])==49 and next(l for l in v["lots"] if l["id"]=="press")["condition"]==52
        assert sum(l["units"] for l in v["lots"] if l["owner"]=="D")==48
        assert v["workshops"][0]["revenue"]==96 and v["workshops"][0]["expenses"]==48
        g.call("save")
    with GameConnection(path,db) as g: assert v==g.call("tradeStatus")
    print("PASS 48 funded batches, 48 freight hires, loan repaid, 500 conserved, 96 raw to 48 output + 48 waste")


def competition():
    rng=random.Random(8619)
    path,db=manifest("competition")
    wins=0
    with GameConnection(path,db) as g:
        market(g,people)
        balances={a:g.call("balance",accountId=a)["amount"] for a in people}
        for i in range(96):
            prefix=f"p{i}-"
            candidates=[]
            permits=[]
            bids=[]
            terms=dict(site="hub",good=prefix+"unit",due=i+1,units=1)
            for who in "LAF":
                supply=prefix+"raw"+who
                tool=prefix+"press"+who
                lot=prefix+"grant"+who
                pay=rng.randint(1,6)
                price=rng.randint(2,12)
                cost=rng.randint(0,4)
                waste=rng.randint(0,2)
                trade(g,supply,"stock",who,i,site="hub",good="raw",units=4)
                trade(g,tool,"stock",who,i,site="hub",good="tool",units=1)
                trade(g,lot,"workshop",who,i,reference=supply,tool=tool,price=price,wage=pay,
                      waste=waste,unitCost=cost,**terms)
                permits.append((price,cost*(waste+1),lot,who,pay))
            for worker in "BCH":
                wage=rng.randint(1,5)
                bid=prefix+"bid"+worker
                trade(g,bid,"applyWork",worker,i,wage=wage,**terms)
                bids.append((bid,worker,wage))
                for price,material,lot,owner,pay in permits:
                    if wage<=min(pay,balances[owner]) and material+wage<price:
                        candidates.append((price,material+wage,lot,bid,owner,worker,wage))
            for who in "DE":
                trade(g,prefix+who,"shortage",who,i,good=terms["good"],site="hub")
            batch=g.call("planWorkshop",eventId=prefix+"make",tick=i,site="hub",good=terms["good"]).get("batch")
            if candidates:
                price,_,lot,bid,owner,worker,wage=min(candidates)
                assert (batch["reference"],batch["bidId"],batch["wage"])==(lot,bid,wage)
                commit(g,batch)
                balances[owner]-=wage
                balances[worker]+=wage
                wins+=1
            else: assert batch is None
            for _,_,lot,owner,_ in permits:
                trade(g,"stop"+lot,"shutWorkshop",owner,i,reference=lot)
            for bid,worker,_ in bids:
                trade(g,"quit"+bid,"withdrawWork",worker,i,reference=bid)
        last=g.call("tradeStatus")
        assert not last["offers"] and not last.get("applications")
        assert 0<wins<96
        g.call("save")
    with GameConnection(path,db) as g:
        assert last==g.call("tradeStatus")
        assert balances=={a:g.call("balance",accountId=a)["amount"] for a in people}
    print("PASS 96 markets, seed 8619, 864 independently ranked pairs,",wins,"funded and",96-wins,"idle")


def corrupt(path,db):
    original=db.read_bytes()
    header,raw=original.split(b"\n",1)
    for change in ("proof","wage","study","bidId","unpaid"):
        data=json.loads(raw[32:])
        batch=next(e["input"] for e in data["commerce"]["events"] if e["input"]["kind"]=="makeBatch")
        if change=="unpaid":
            data["economy"]["transfers"].pop(0)
        else:
            batch[change]=1 if change=="wage" else "other"
        payload=json.dumps(data).encode()
        db.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
        try:
            with GameConnection(path,db,expected_sha256=hashlib.sha256(payload).hexdigest()):
                raise AssertionError("Accepted "+change)
        except ValueError:
            pass
    db.write_bytes(original)


def controls():
    for change in ("cash","cost","wage","tool","competing","due","withdraw","reports"):
        with GameConnection(*manifest(change)) as g:
            market(g,people,1 if change=="cash" else 20)
            markets(g,cost=5 if change=="cost" else 1)
            apply(g,wage=4 if change=="wage" else 2)
            gap(g)
            if change=="tool":
                trade(g,"take","give","L",reference="machineL",other="A",units=1)
            if change=="competing":
                trade(g,"stuff","stock","A",units=2,**local)
                trade(g,"supply","offer","A",reference="stuff",units=2,price=1)
            if change=="withdraw":
                trade(g,"stop","withdrawWork","B",reference="bidB")
            if change=="reports":
                for i in range(2):
                    b=plan(g,"b"+str(i),i)
                    commit(g,b)
                    trade(g,"close"+str(i),"close","L",i,reference=b["eventId"])
                trade(g,"repeat","shortage","E",2,**local)
            assert plan(g,tick=501 if change=="due" else 3) is None,change
    print("PASS 8 entry and repetition controls")


def evidence(g,group=False):
    for a in people:
        g.call("bindActor",actorId=a,hostKey=a,kind="participant",capabilities=["witness","paidWork"])
    market(g,people)
    if group:
        g.call("defineNeed",needId="energy",capacity=100,decay=0)
        g.call("setupAutonomy",sites=[dict(siteId="hub",neighbors=[],targets=[])])


def measure(g,x,observer="A",value=0):
    g.call("measure",eventId="run"+str(x),study="yield",actorId=observer,input=x,output=value)


def schedules():
    for case in ("busy","late","manual","workday","tool","venture"):
        modules=["identity","behavior","workday"]
        with GameConnection(*manifest(case,modules)) as g:
            evidence(g)
            markets(g)
            apply(g)
            gap(g)
            g.call("defineNeed",needId="e",capacity=100,decay=0)
            g.call("addNeed",actorId="B",needId="e",level=0)
            g.call("defineResource",resourceId="q",capacity=2)
            g.call("supplyTarget",targetId="t",resourceId="q",units=2,revision=1)
            g.call("defineAction",actionId="use",version=1,resourceId="q",units=1,duration=1,
                   effects=[dict(needId="e",delta=100)])
            g.call("setupAutonomy",sites=[dict(siteId="hub",neighbors=[],targets=["t"])])
            if case=="busy": g.call("enrollActor",actorId="B",home="hub")
            if case=="tool": apply(g,"C")
            commit(g,plan(g))
            if case=="late": g.call("enrollActor",actorId="B",home="hub")
            if case in ("busy","late"):
                g.call("advanceAutonomy",until=0,budget=32,batch=1)
                a=g.call("autonomyStatus",actorId="B")["actor"]
                assert "step" not in a,(case,a["step"])
                g.call("advanceAutonomy",until=1,budget=32,batch=2)
                assert g.call("autonomyStatus",actorId="B")["actor"]["step"]["actionId"]=="use"
            elif case=="manual":
                denied(g,"chooseAction",actorId="B",tick=0,turn=1,opportunities=[])
            elif case=="workday":
                denied(g,"setupWorkday",residents=[dict(actor="B",home="hub",account="B")],
                       routes=[dict(id="line",source="hub",destination="port",good="sheet",employer="L",
                               targetStock=2,batch=1,productionTicks=2,travelTicks=1,wage=1)])
            elif case=="tool":
                assert plan(g,"again") is None
            else:
                trade(g,"close","close","L",reference="start")
                trade(g,"new","venture","L",reference="start",units=1,price=9,wage=1)
                trade(g,"stop","close","L",reference="new")
                g.call("advanceAutonomy",until=1,budget=32,batch=1)
                gap(g,at=1)
                commit(g,plan(g,"second",1))
                g.call("advanceAutonomy",until=2,budget=32,batch=2)
                assert plan(g,"third",2)
    print("PASS enrollment before and after shift, manual and workday overlap, tool and fresh venture demand")


def science():
    spec=manifest("study",["identity","behavior","deliberation"])
    with GameConnection(*spec) as g:
        evidence(g,True)
        markets(g,price=5,cost=2,study="yield")
        apply(g,"A")
        gap(g)
        assert not plan(g)
        for x in range(3): measure(g,x)
        assert not plan(g)
        measure(g,3,"D")
        b=plan(g)
        assert b["study"]=="yield" and b["waste"]==0
        g.call("save")
    with GameConnection(*spec) as g:
        assert plan(g)==b
        measure(g,4,"D",9)
        assert not plan(g)
        denied(g,"trade",**b)
        assert g.call("balance",accountId="A")["amount"]==100
    print("PASS 3 samples no change, peer changed input cost, contradiction invalidated earlier proposal")


def referrals():
    spec=manifest("network",["identity","social"])
    with GameConnection(*spec) as g:
        evidence(g)
        markets(g)
        apply(g)
        apply(g,"C")
        gap(g)
        base=plan(g)
        assert base["other"]=="B"
        record(g,"heard","see",subject="C",predicate="work",value="recommend")
        record(g,"elsewhere","tell",other="F",reference="heard")
        assert plan(g)==base
        record(g,"told","tell",other="L",reference="heard")
        assert plan(g)["other"]=="C"
        denied(g,"trade",**base)
        record(g,"undo","withdraw",reference="heard")
        assert plan(g)["other"]=="C"
        g.call("save")
    with GameConnection(*spec) as g:
        record(g,"corrected","tell",other="L",reference="undo")
        assert plan(g)==base
        record(g,"helped","help","C",other="L")
        assert plan(g)["other"]=="C"
        record(g,"lied","deception","C",other="L")
        assert plan(g)["other"]=="B"
    print("PASS isolated referrals, delivered correction, help and deception changed recruitment")


def school(expiry=None):
    spec=manifest("school"+str(expiry),["identity","behavior","deliberation","social","institutions"])
    with GameConnection(*spec) as g:
        evidence(g,True)
        if expiry:
            markets(g,price=15,raw=1,study="yield",business=dict(maxInput=3,maxTool=5,freight=1,
                    budget=4,lossLimit=2,deliveryTicks=10))
        else:
            markets(g,price=5,cost=2,study="yield")
        apply(g)
        gap(g)
        for x in range(3): measure(g,x)
        measure(g,3,"D")
        assert plan(g) is None
        g.call("openAccount",account="fund",amount=0,currency="coin")
        record(g,"found","found","L",subject="circle")
        for a in "ABCD":
            record(g,"join"+a,"join",a,subject="circle")
            record(g,"vote"+a,"support",a,subject="circle",other="L")
        civic(g,"open","charter",site="hub",account="fund")
        civic(g,"teach","volunteer","A")
        record(g,"method","see",subject="yield",predicate="method",value="waste",until=expiry or 20)
        for a in "LAB":
            record(g,"change"+a,"support",a,subject="circle",other="C")
        lesson=dict(eventId="course",group="circle",tick=0,kind="instruct",site="hub",
                    service="method",origin="method",other="A",reference="B",amount=4)
        denied(g,"govern",actorId="C",**lesson)
        civic(g,"raise","contribute","L",amount=4)
        denied(g,"govern",actorId="L",**lesson)
        assert plan(g) is None
        assert g.call("govern",actorId="C",**lesson)["applied"]
        assert plan(g) is None
        g.call("save")
    with GameConnection(*spec) as g:
        g.call("advanceAutonomy",until=1,batch=1,budget=10)
        b=plan(g,tick=1)
        assert b["other"]=="B" and b["waste"]==0 and b["study"]=="yield"
        commit(g,b)
        if expiry:
            gap(g,"FGH",1)
            d=g.call("planBusiness",permitId="permitL",eventId="buy",tick=1)
            if expiry<=4:
                assert d==dict(state="budget"),d
            else:
                assert d["next"]["due"]==expiry-1 and d["next"]["units"]==1,d
                commit(g,d["next"])
            g.call("save")
            print("PASS taught resupply horizon",expiry,d["state"])
            return
        assert [g.call("balance",accountId=a)["amount"] for a in ("L","A","B","fund")]==[14,104,102,0]
        v=g.call("tradeStatus")
        assert next(x["units"] for x in v["lots"] if x["id"]=="feedL")==23
        measure(g,4,"D",9)
        g.call("save")
    with GameConnection(*spec) as g:
        assert g.call("tradeStatus")==v
        assert plan(g,"later",1) is None
        g.call("advanceAutonomy",until=2,batch=2,budget=10)
        assert plan(g,"later",2) is None
    path,slot=spec
    original=slot.read_bytes()
    header,raw=original.split(b"\n",1)
    data=json.loads(raw[32:])
    altered=json.loads(raw[32:])
    next(e for e in altered["social"]["events"] if e["eventId"]=="method")["until"]=1
    payload=json.dumps(altered).encode()
    slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
    try:
        with GameConnection(path,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Used expired instruction on restore")
    except ValueError:
        pass
    slot.write_bytes(original)
    del data["deliberation"]["readings"][3:]
    payload=json.dumps(data).encode()
    slot.write_bytes(header+b"\n"+hashlib.sha256(payload).digest()+payload)
    try:
        with GameConnection(path,slot,expected_sha256=hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Used an unreplicated finding on restore")
    except ValueError:
        pass
    slot.write_bytes(original)
    print("PASS new leader, funded instruction, no double shift, learner produced a saleable unit after restart")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as archive: archive.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        people="LABCDEFGH"
        local=dict(site="hub",good="cloth")
        if "--expiry" in sys.argv:
            school(4)
            school(5)
            school()
        elif "--shifts" in sys.argv:
            schedules()
        elif "--chain" in sys.argv:
            chain()
        elif "--baseline" in sys.argv:
            with GameConnection(*manifest("control")) as g:
                market(g,people)
                gap(g)
                denied(g,"planWorkshop",eventId="try",tick=0,**local)
                assert not g.call("tradeStatus")["openFirms"]
                print("BASELINE no autonomous production query")
        else:
            controls()
            for product in ("cloth","signal"):
                local["good"]=product
                main_world(product,False)
                main_world(product+"refund",True)
            science()
            referrals()
            school()
            school(4)
            school(5)
            schedules()
            chain()
            competition()
