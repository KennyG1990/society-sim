"""One packaged trade journal, counterfactual runs from the same checkpoint."""
import hashlib
import json
import random
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commerce import trade, setup
from check_social import denied

manifest=dict(version=1,world="procurement",enable=["commerce","economy","identity","social"],
              provides=["actorIds","openingBalances","accountIds"])
opening=dict(buyer=100,rival=100,primary=0,backup=0,first=0,second=0,third=0)


def inventory(g,good="cloth",hiring=False):
    if not hiring:
        setup(g,opening)
    else:
        for a,n in opening.items():
            g.call("openAccount",account=a,amount=n,currency="coin")
            g.call("bindActor",actorId=a,hostKey=a,kind="agent",capabilities=["paidWork"])
    for actor,site,n,price in [("primary","near",6,3),("backup","far",4,4)]:
        trade(g,site,"stock",actor,site=site,good=good,units=n)
        trade(g,site+"-offer","offer",actor,reference=site,units=n,price=price)


def audit(g):
    v=g.call("tradeStatus")
    assert sum(l["units"] for l in v["lots"]+v["orders"])==10
    cash={a:g.call("balance",accountId=a)["amount"] for a in opening}
    assert min(cash.values())>=0 and sum(cash.values())+v["held"]==200
    assert sum((o["wage"]+o["price"])*o["units"] for o in v["orders"])==v["held"]
    return v,cash


def baseline(client,path,root):
    slot=root/"old.sim"
    with client(path,slot) as g:
        inventory(g)
        terms=dict(kind="buy",actorId="buyer",units=4,good="cloth",price=5,wage=2,site="hub",due=20,tick=0)
        denied(g,"trade",eventId="automatic",**terms)
        g.call("trade",eventId="chosen",other="first",**terms)
        assert audit(g)[0]["orders"][0]["seller"]=="primary"
        trade(g,"lost","cancel","buyer",1,reference="chosen")
        g.call("save")
    with client(path,slot) as g:
        v,cash=audit(g)
        assert not v["orders"] and cash==opening and len(v["offers"])==2
        trade(g,"asked","shortage","buyer",2,site="hub",good="cloth")
        assert not audit(g)[0]["orders"]
        print("BASELINE unstaffed buy refused, cancellation releases 20, two live offers, no replacement after restart or shortage")


def bid(g,who,site,t=0,good="cloth",**kw):
    terms=dict(site=site,destination="hub",units=4,wage=2,transit=1,due=20,good=good)
    return trade(g,"bid-"+who,"freightBid",who,t,**(terms|kw))


def want(g,who="buyer",good="cloth",**kw):
    terms=dict(good=good,site="hub",units=4,price=5,wage=2,due=20)
    return trade(g,"plan-"+who,"procure",who,**(terms|kw))


def pulse(g,event,t,who="buyer"):
    return trade(g,event,"source",who,t,reference="plan-"+who)


def plan(g,who="buyer"):
    return next(p for p in audit(g)[0]["procurement"] if p["id"]=="plan-"+who)


def pair(client,path,root,good):
    slot=root/(good+".sim")
    with client(path,slot) as g:
        inventory(g,good,True)
        want(g,good=good)
        want(g,"rival",good)
        bid(g,"first","near",good=good)
        bid(g,"second","far",good=good)
        bid(g,"third","near",good=good)
        pulse(g,"original",0)
        v,c=audit(g)
        assert [(o["carrier"],o["seller"]) for o in v["orders"]]==[("first","primary")]
        assert c["buyer"]==80 and v["held"]==20
        pulse(g,"duplicate",0)
        assert audit(g)==(v,c)
        g.call("save")
    with client(path,slot) as g:
        lost=trade(g,"failed","supplierFailed","buyer",1,reference="original")
        v,c=audit(g)
        assert c==opening and not v["orders"] and len(v["offers"])==2
        g.call("save")
    saved=slot.read_bytes()
    for mode in ("open","closed","broke","noWorker"):
        slot.write_bytes(saved)
        with client(path,slot) as g:
            assert not g.call("trade",**lost)["applied"]
            # Different offer, same failed business, sufficient units and a willing worker.
            trade(g,"tempting","offer","primary",1,reference="failed",units=4,price=1)
            if mode=="closed": trade(g,"close","close","backup",1,reference="far-offer")
            if mode=="broke":
                g.call("transfer",eventId="out",**{"from":"buyer","to":"rival"},amount=77)
            if mode=="noWorker": trade(g,"quit","withdrawBid","second",1,reference="bid-second")
            receipt=pulse(g,"next",1)
            assert plan(g)["state"]==dict(open="ordered",closed="noSupplier",broke="unfunded",noWorker="noCarrier")[mode]
            v,c=audit(g)
            assert len(v["orders"])==int(mode=="open")
            assert v["held"]==(24 if mode=="open" else 0)
            if mode=="open":
                assert (v["orders"][0]["seller"],v["orders"][0]["carrier"])==("backup","second")
                pulse(g,"contended",1,"rival")
                assert len(audit(g)[0]["orders"])==2 and plan(g,"rival")["state"]=="ordered"
                trade(g,"retire","cancel","rival",1,reference="contended")
                denied(g,"trade",kind="pickup",eventId="stale",actorId="first",reference="original",tick=1,site="near")
            g.call("save")
        with client(path,slot) as g:
            assert not g.call("trade",**receipt)["applied"]
            if mode=="open":
                for kind,t,extra in [("pickup",2,dict(site="far")),("move",3,dict(site="hub")),("deliver",4,dict(units=4))]:
                    trade(g,kind,kind,"second",t,reference="next",**extra)
                    audit(g)
                assert plan(g)["remaining"]==0 and plan(g)["state"]=="fulfilled"
                assert audit(g)[1]==opening|dict(buyer=76,backup=16,second=8)
            print("PAIR",good,mode,plan(g)["state"],audit(g)[0]["held"])


def refused(g,event,kind,who,t,**fields):
    before=audit(g)
    denied(g,"trade",eventId=event,kind=kind,actorId=who,tick=t,**fields)
    assert audit(g)==before


def disruption(client,path,root):
    for picked in (True,False):
        slot=root/f"disruption-{picked}.sim"
        ref=dict(reference="contract")
        with client(path,slot) as g:
            inventory(g,hiring=True)
            want(g)
            bid(g,"first","near")
            pulse(g,"contract",0)
            if picked:
                trade(g,"take","pickup","first",1,site="near",**ref)
                trade(g,"leg","move","first",2,site="crossing",**ref)
                refused(g,"fiction","supplierFailed","buyer",2,**ref)
            failed=trade(g,"unable","carrierFailed","first",2,**ref)
            pulse(g,"hold",2)
            assert plan(g)["state"]=="stranded"
            refused(g,"stale","pickup","first",3,site="near",**ref)
            assert audit(g)[0]["held"]==20
            g.call("save")
        old=slot.read_bytes()
        for variant in ("finish","withdraw","timeout") if picked else ("finish",):
            slot.write_bytes(old)
            with client(path,slot) as g:
                assert not g.call("trade",**failed)["applied"]
                bid(g,"second","crossing" if picked else "near",3)
                pulse(g,"staff",3)
                order=audit(g)[0]["orders"][0]
                assert order["id"]=="contract" and order["carrier"]==("first" if picked else "second")
                assert order["picked"]==picked and audit(g)[1]["second"]==0
                refused(g,"hijack","buy","rival",3,units=1,good="cloth",price=5,site="hub",wage=2,
                        other="second",due=20)
                g.call("save")
            with client(path,slot) as g:
                if picked:
                    assert plan(g)["replacement"]=="second"
                    refused(g,"wrong","handover","first",4,other="second",site="near",**ref)
                    refused(g,"wrong2","handover","first",4,other="third",site="crossing",**ref)
                    if variant!="finish":
                        if variant=="withdraw":
                            trade(g,"left","withdrawBid","second",4,reference="bid-second")
                        refused(g,"late","handover","first",19 if variant=="timeout" else 4,
                                other="second",site="crossing",**ref)
                        trade(g,"refund","cancel","buyer",21,**ref)
                        v,c=audit(g)
                        assert c==opening and next(l for l in v["lots"] if l["id"]=="refund")["holder"]=="first"
                        continue
                    trade(g,"handoff","handover","first",4,other="second",site="crossing",**ref)
                else:
                    trade(g,"take","pickup","second",4,site="near",**ref)
                refused(g,"old","move","first",5,site="hub",**ref)
                trade(g,"arrive","move","second",5,site="hub",**ref)
                refused(g,"rush","deliver","second",5,units=2,**ref)
                paid=trade(g,"part","deliver","second",6,units=2,**ref)
                v,c=audit(g)
                assert c==opening|dict(buyer=80,primary=6,second=4) and v["held"]==10
                assert plan(g)["remaining"]==2
                g.call("save")
            with client(path,slot) as g:
                assert not g.call("trade",**paid)["applied"]
                refused(g,"late","deliver","second",21,units=2,**ref)
                trade(g,"refund","cancel","buyer",21,**ref)
                v,c=audit(g)
                assert c==opening|dict(buyer=90,primary=6,second=4) and v["held"]==0
                lot=next(l for l in v["lots"] if l["id"]=="refund")
                assert (lot["owner"],lot["holder"],lot["site"],lot["units"])==("primary","second","hub",2)
                trade(g,"restore","return","second",22,site="hub",reference="refund")
                assert plan(g)["state"]=="stopped"
                g.call("save")
            with client(path,slot) as g:
                assert next(l for l in audit(g)[0]["lots"] if l["id"]=="refund")["holder"]=="primary"
        print("PASS",picked,"rehire, receipts, 2 delivered, 2 refunded, physical return")


def counter(client,path,root,mode):
    with client(path,root/("review-"+mode+".sim")) as g:
        inventory(g,hiring=True)
        want(g,price=3 if mode=="price" else 5)
        if mode=="price":
            trade(g,"stop","close","primary",0,reference="near-offer")
        if mode=="ranking":
            trade(g,"stop","close","backup",0,reference="far-offer")
            trade(g,"zz","offer","backup",0,reference="far",units=4,price=3)
        if mode in ("route","capacity","wage","tooSlow","earlyExpiry","price"):
            extra={"route":dict(destination="other"),"capacity":dict(units=3),"wage":dict(wage=3),
                   "tooSlow":dict(transit=20),"earlyExpiry":dict(due=2)}.get(mode,{})
            bid(g,"first","near",**extra)
        else:
            bid(g,"first","near",transit=8 if mode=="transit" else 1)
        if mode=="ranking": bid(g,"second","far",wage=1)
        if mode=="prior":
            trade(g,"manual","buy","rival",units=1,good="cloth",price=5,site="hub",wage=2,
                  other="first",due=20,reference="far-offer")
        pulse(g,"main",0)
        if mode in ("route","capacity","wage","tooSlow","earlyExpiry","prior","price"):
            assert plan(g)["state"]==("noSupplier" if mode=="price" else "noCarrier")
            assert audit(g)[1]["buyer"]==100
        if mode=="ranking": assert audit(g)[0]["orders"][0]["carrier"]=="second"
        if mode=="competition":
            want(g,"rival",units=2)
            trade(g,"secondbid","freightBid","first",good="cloth",units=2,wage=1,site="near",
                  destination="hub",transit=1,due=20)
            pulse(g,"rivalorder",0,"rival")
            assert plan(g,"rival")["state"]=="noCarrier"
            bid(g,"third","near")
            pulse(g,"paid",0,"rival")
            assert len(audit(g)[0]["orders"])==2 and audit(g)[0]["held"]==30
        if mode in ("transit","double","expiry"):
            trade(g,"pick","pickup","first",1,reference="main",site="near")
            if mode=="transit":
                refused(g,"ahead","move","first",2,site="hub",reference="main")
            if mode=="double":
                trade(g,"stock","stock","rival",1,units=1,good="input",site="near")
                denied(g,"trade",kind="produce",tick=1,eventId="collision",actorId="rival",reference="stock",
                       units=1,good="output",other="first",wage=1)
            if mode=="expiry":
                pulse(g,"check",21)
                assert plan(g)["state"]=="expired" and audit(g)[0]["held"]==20
                trade(g,"refund","cancel","buyer",21,reference="main")
                assert audit(g)[1]==opening
        if mode=="overflow":
            g.call("openAccount",account="reserve",currency="coin",amount=2**63-1)
            g.call("transfer",eventId="topup",**{"from":"reserve","to":"buyer"},amount=2**63-1-80)
            before=g.call("tradeStatus")
            denied(g,"trade",kind="supplierFailed",eventId="failure",actorId="buyer",tick=1,reference="main")
            assert before==g.call("tradeStatus")
        g.call("save")
    with client(path,root/("review-"+mode+".sim")) as g:
        assert g.call("tradeStatus")["procurement"]


def timeline(client,root):
    config=manifest|dict(enable=manifest["enable"]+["behavior","workday"],
                         provides=manifest["provides"]+["opportunities","actionOutcomes","placeIds","goodIds"])
    path=root/"timeline.json"
    path.write_text(json.dumps(config))
    roster=dict(residents=[dict(actor="first",home="near",account="first")],
                routes=[dict(id="route",source="near",destination="hub",good="cloth",employer="buyer",
                             targetStock=1,batch=1,productionTicks=1,travelTicks=1,wage=2)])
    for case in ("roster","newRoster","goal","mixed","revoked","away","parked","social"):
        slot=root/(case+".sim")
        with client(path,slot) as g:
            inventory(g,hiring=True)
            g.call("defineNeed",needId="rest",capacity=100,decay=0)
            g.call("defineResource",resourceId="x",capacity=1)
            g.call("defineAction",actionId="pause",version=1,resourceId="x",units=1,duration=2,
                   effects=[dict(needId="rest",delta=30)])
            g.call("setupAutonomy",sites=[dict(siteId=x,neighbors=[],targets=[]) for x in ("near","hub")])
            if case in ("goal","mixed","away","parked"):
                for who in ("first","third") if case=="mixed" else ("first",):
                    g.call("addNeed",actorId=who,needId="rest",level=90)
                    g.call("enrollActor",actorId=who,home="hub" if case=="away" else "near")
            if case=="goal":
                g.call("setCommitment",actorId="first",goalId="other",authority="team",revision=1,
                       actionId="pause",start=0,end=5,importance=100)
            want(g)
            bid(g,"first","near")
            bid(g,"second","near")
            if case=="social":
                for kind,event,extra in [("promise","yes",{}),("broken","no",dict(reference="yes"))]:
                    g.call("recordSocial",eventId=event,kind=kind,tick=0,actorId="first",other="buyer",**extra)
            if case=="roster":
                g.call("setupWorkday",**roster)
            if case in ("roster","parked"):
                g.call("configure",**manifest)
            if case=="revoked":
                g.call("bindActor",actorId="first",hostKey="first",kind="agent",expectedRevision=1)
                refused(g,"newbid","freightBid","first",0,site="near",destination="hub",good="cloth",
                        wage=1,units=1,due=9,transit=1)
            pulse(g,"assignment",0)
            actual=audit(g)[0]["orders"][0]["carrier"]
            assert actual==("first" if case in ("mixed","newRoster") else "second"),(case,actual)
            if case=="newRoster": denied(g,"setupWorkday",**roster)
            if case=="mixed":
                trade(g,"take","pickup","first",0,site="near",reference="assignment")
                trade(g,"fail","carrierFailed","first",0,reference="assignment")
                bid(g,"third","near")
                pulse(g,"recruit",0)
                assert plan(g)["replacement"]=="third"
                g.call("advanceAutonomy",batch=1,until=1,budget=128)
                trade(g,"give","handover","first",1,site="near",reference="assignment",other="third")
                assert audit(g)[0]["orders"][0]["carrier"]=="third"
            g.call("save")
        with client(path,slot) as g:
            assert audit(g)[0]["held"]==20
    print("PASS active and parked workday, enrollment, mixed position authorities, revoked capability, goal, social trust")


def reject_history(client,path,slot,original,edit,data):
    raw=json.dumps(data).encode()
    slot.write_bytes(original.split(b"\n",1)[0]+b"\n"+hashlib.sha256(raw).digest()+raw)
    try:
        with client(path,slot,expected_sha256=hashlib.sha256(raw).hexdigest()):
            raise AssertionError("Unexpected recovery "+edit)
    except (ValueError,ConnectionError):
        pass
    finally:
        slot.write_bytes(original)


def labor_history(client,path,root):
    # Move the earlier production job, leaving the dispatch and its proof unchanged.
    for role in ("hire","relief","giver","receiver"):
        slot=root/(role+"-clock.sim")
        with client(path,slot) as g:
            inventory(g,hiring=True)
            trade(g,"stock","stock","rival",units=1,good="input",site="near")
            want(g)
            bid(g,"first","near")
            if role!="hire":
                pulse(g,"main",0)
                trade(g,"pick","pickup","first",0,site="near",reference="main")
                trade(g,"out","carrierFailed","first",0,reference="main")
                bid(g,"second","near")
                if role!="relief":
                    pulse(g,"replace",0)
            worker="first" if role in ("hire","giver") else "second"
            trade(g,"labor","produce","rival",1,reference="stock",units=1,good="output",other=worker,wage=1)
            if role in ("hire","relief"):
                pulse(g,"main" if role=="hire" else "replace",2)
            else:
                trade(g,"give","handover","first",2,site="near",reference="main",other="second")
            expected=g.call("tradeStatus")
            assert expected["orders"][0]["carrier"]==("first" if role in ("hire","relief") else "second")
            if role=="relief": assert expected["procurement"][0]["replacement"]=="second"
            g.call("save")
        original=slot.read_bytes()
        data=json.loads(original.split(b"\n",1)[1][32:])
        labor=next(e["input"] for e in data["commerce"]["events"] if e["input"]["eventId"]=="labor")
        labor["tick"]=2
        reject_history(client,path,slot,original,role,data)
        with client(path,slot) as g:
            assert g.call("tradeStatus")==expected
    print("PASS hiring, relief and both handover roles refuse replay overlap and reopen the valid control")


def consistency(client,path,root):
    slot=root/"replay.sim"
    with client(path,slot) as g:
        inventory(g,hiring=True)
        want(g)
        bid(g,"first","near")
        trade(g,"stock","stock","rival",units=1,good="input",site="near")
        pulse(g,"main",0)
        trade(g,"labor","produce","rival",1,reference="stock",units=1,good="output",other="first",wage=1)
        denied(g,"trade",eventId="pick",kind="pickup",reference="main",site="near",actorId="first",tick=1)
        trade(g,"pick","pickup","first",2,reference="main",site="near")
        g.call("save")
    original=slot.read_bytes()
    body=original.split(b"\n",1)[1]
    for edit in ("clock","swap","terms","paid","lost","omit","bid"):
        data=json.loads(body[32:])
        events=data["commerce"]["events"]
        by_id={e["input"]["eventId"]:e for e in events}
        if edit=="clock": by_id["pick"]["input"]["tick"]=1
        if edit=="swap": by_id["main"]["dispatch"]["offer"]="far-offer"
        if edit=="terms": by_id["plan-buyer"]["input"]["wage"]=1
        if edit=="bid": by_id["bid-first"]["input"]["units"]=1
        if edit=="paid": data["economy"]["transfers"][0]["amount"]+=1
        if edit=="lost": events.remove(by_id["main"])
        if edit=="omit": del by_id["main"]["dispatch"]
        reject_history(client,path,slot,original,edit,data)
    with client(path,slot) as g:
        assert g.call("tradeStatus")["orders"][0]["picked"]
    print("PASS seven inconsistent histories refused and original matched save reopened")
    labor_history(client,path,root)


def sample(client,root):
    rng=random.Random(7501)
    p=root/"rank.json"
    p.write_text(json.dumps(manifest|dict(enable=["commerce","economy"],checkpointEncoding="br1")))
    slot=root/"rank.sim"
    with client(p,slot) as g:
        for actor in ("buyer","x","y","z","w","u","v"):
            g.call("openAccount",account=actor,currency="coin",amount=10000 if actor=="buyer" else 0)
        for i in range(64):
            prefix=f"trial{i}-"
            units=rng.randint(1,3)
            ceiling=rng.randint(2,8)
            pay=rng.randint(2,6)
            terms=dict(good=prefix,units=units,price=ceiling,wage=pay,site="hub",due=9)
            trade(g,prefix+"need","procure","buyer",**terms)
            prices={}
            workers={}
            for owner in "xyz":
                price=rng.randint(1,8)
                site=rng.choice(["near","far"])
                trade(g,prefix+owner,"stock",owner,site=site,good=prefix,units=3)
                quote=prefix+"sale-"+owner
                trade(g,quote,"offer",owner,reference=prefix+owner,price=price,units=3)
                prices[quote]=(owner,site,price)
            for worker in "wuv":
                site=rng.choice(["near","far"])
                wage=rng.randint(1,6)
                capacity=rng.randint(1,4)
                travel=rng.randint(1,10)
                key=prefix+"shift-"+worker
                trade(g,key,"freightBid",worker,site=site,destination="hub",transit=travel,units=capacity,
                      good=prefix,wage=wage,due=9)
                workers[key]=(worker,site,wage,capacity,travel)
            feasible=[(price,ask,q,k,owner,worker) for q,(owner,src,price) in prices.items()
                      for k,(worker,where,ask,cap,duration) in workers.items()
                      if src==where and price<=ceiling and ask<=pay and duration<9 and cap>=units]
            trade(g,prefix+"receipt","source","buyer",reference=prefix+"need")
            view=g.call("tradeStatus")
            if feasible:
                price,_,_,_,seller,worker=min(feasible)
                assert [(o["seller"],o["carrier"]) for o in view["orders"]]==[(seller,worker)]
                assert view["held"]==(pay+price)*units
                trade(g,prefix+"cancel","cancel","buyer",reference=prefix+"receipt")
            else:
                assert not view["orders"]
                trade(g,prefix+"stop","stopProcurement","buyer",reference=prefix+"need")
        final=g.call("tradeStatus")
        assert len(final["procurement"])==64 and sum(l["units"] for l in final["lots"])==576
        g.call("save")
    with client(p,slot) as g:
        assert g.call("tradeStatus")==final and g.call("balance",accountId="buyer")["amount"]==10000
    print("PASS 64 paired-ranking oracles seed 7501, 576 units intact and compressed restart")


def reviews(client,path,root):
    failed=[]
    for name in ("ranking","transit","expiry","double","competition","prior","price","route","capacity",
                 "wage","earlyExpiry","tooSlow","overflow"):
        try: counter(client,path,root,name)
        except AssertionError as error:
            print("FAIL",name,error)
            failed.append(name)
    assert not failed,failed
    print("PASS 13 route, wage, price, transit, overlap, expiry and atomicity controls")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        cfg=root/"world.json"
        cfg.write_text(json.dumps(manifest))
        if "--reviews" in sys.argv:
            reviews(GameConnection,cfg,root)
            sys.exit(0)
        if "--timeline" in sys.argv:
            timeline(GameConnection,root)
            sys.exit(0)
        if "--history" in sys.argv:
            consistency(GameConnection,cfg,root)
            sample(GameConnection,root)
            sys.exit(0)
        baseline(GameConnection,cfg,root)
        if "--baseline" not in sys.argv:
            disruption(GameConnection,cfg,root)
            for good in ("cloth","powerCell"): pair(GameConnection,cfg,root,good)
            reviews(GameConnection,cfg,root)
            timeline(GameConnection,root)
            consistency(GameConnection,cfg,root)
            sample(GameConnection,root)
