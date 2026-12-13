"""Paid claims, losses, recovery and independent allocation checks via the extracted starter."""
from fractions import Fraction
import hashlib
import json
from pathlib import Path
import random
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commerce import trade
from check_social import denied


def config(root, name, compact=False):
    path=root/(name+".json")
    manifest=dict(version=1, world=name, enable=["commerce","economy"],
                  provides=["accountIds","openingBalances"])
    if compact:
        manifest["checkpointEncoding"]="br1"
    path.write_text(json.dumps(manifest))
    return path


def open_accounts(g, **accounts):
    for actor,amount in accounts.items():
        g.call("openAccount",account=actor,amount=amount,currency="coin")


def cash(g, actor):
    return g.call("balance",accountId=actor)["amount"]


def seed(g):
    open_accounts(g, a=40,b=20,c=100,firm=0,worker=0)
    trade(g,"saving1","deposit","a",other="firm",price=40,due=5)
    trade(g,"saving2","deposit","b",other="firm",price=20,due=5)
    trade(g,"loan1","loan","c",other="firm",price=100,due=5,interestBps=1000)
    trade(g,"partial","repay","firm",tick=1,reference="loan1",price=10)
    trade(g,"shift","wage","firm",tick=2,other="worker",price=100)
    trade(g,"failure","default","firm",tick=6,reference="loan1")
    assert cash(g,"firm")==50
    g.call("save")


def query(**overrides):
    return dict(eventId="case1",actorId="firm",tick=6,priority="equal",authority="host-approval")|overrides


def terms(q, plan):
    return dict(eventId=q["eventId"],actorId=q["actorId"],tick=q["tick"],kind="settleDebts",
                settlement=dict(priority=q["priority"],authority=q["authority"],token=plan["token"]))


def baseline(root):
    path=config(root,"claims")
    slot=path.with_suffix(".sim")
    with GameConnection(path,slot) as g:
        seed(g)
    with GameConnection(path,slot) as g:
        denied(g,"previewSettlement",**query())
        denied(g,"trade",eventId="later",actorId="firm",tick=7,kind="repay",reference="loan1",price=50)
        assert cash(g,"firm")==50
        assert sum(x["balance"] for x in g.call("tradeStatus")["agreements"])==160
    print("BASELINE 160 outstanding including defaulted 100. Remaining 50. Preview and further repayment refused.")


def allocate(rows, pool, priority):
    # Exact Fraction oracle, independent of the runtime's integer implementation.
    result={k:0 for k in rows}
    for tier in (("deposit",),("loan",)) if priority=="depositsFirst" else (("deposit","loan"),):
        claims={k:n for k,(kind,n) in rows.items() if kind in tier}
        if not claims:
            continue
        total=sum(claims.values())
        budget=min(pool,total)
        shares={k:Fraction(n*budget,total) for k,n in claims.items()}
        for k,v in shares.items():
            result[k]=int(v)
        extra=budget-sum(int(x) for x in shares.values())
        for k in sorted(shares,key=lambda k: (int(shares[k])-shares[k],k))[:extra]:
            result[k]+=1
        pool-=budget
    assert not pool
    return result


def snapshot(g):
    return [cash(g,x) for x in ["a","b","c","firm","worker"]],g.call("tradeStatus")


def corrupt(path,slot):
    original=slot.read_bytes()
    header,rest=original.split(b"\n",1)
    for change in ("lostMarket","lostLedger","lostEvent","moreCash","lessDebt","approval","order",
                   "journalOrder","swap","currency","unearned","cooked","hide","fake","unknown"):
        obj=json.loads(rest[32:])
        log=obj["commerce"]["events"]
        journal=obj["economy"]["transfers"]
        found=next(row for row in journal if row.get("port")=="settlement")
        settlement=found["settlement"]
        if change=="lostMarket": del obj["commerce"]
        if change=="lostLedger": journal.remove(found)
        if change=="lostEvent": log.pop()
        if change=="moreCash": obj["economy"]["accounts"][3]["amount"]+=1
        if change=="lessDebt": log[2]["input"]["interestBps"]-=100
        if change=="approval": log[-1]["input"]["settlement"]["authority"]="other"
        if change=="order": log[-1],log[-2]=log[-2],log[-1]
        if change=="journalOrder": journal[-2],journal[-3]=journal[-3],journal[-2]
        if change=="swap": settlement["claims"][0]["creditor"]="worker"
        if change=="currency": settlement["currency"]="wrong"
        if change=="unearned": settlement["claims"][0]["loss"]+=1
        if change=="cooked": found["hold"]=False
        if change in ("fake","unknown"):
            journal.insert(-2,{"eventId":hashlib.sha256(b"failure").hexdigest().upper(),
                               "port":"trade" if change=="fake" else "other","from":"worker","to":"a","amount":1})
        if change=="hide": found["port"]="trade"
        raw=json.dumps(obj).encode()
        slot.write_bytes(header+b"\n"+hashlib.sha256(raw).digest()+raw)
        try:
            with GameConnection(path,slot,expected_sha256=hashlib.sha256(raw).hexdigest()):
                raise AssertionError("Contradictory recovery "+change)
        except ValueError:
            pass
    slot.write_bytes(original)


def compare(root):
    path=config(root,"claims")
    slot=path.with_suffix(".sim")
    if len(sys.argv)>2:
        import subprocess
        subprocess.run([sys.executable,"-B",__file__,sys.argv[2],"--seed",str(root)],check=True)
    else:
        with GameConnection(path,slot) as g: seed(g)
    original=slot.read_bytes()
    for priority in ("equal","depositsFirst"):
        slot.write_bytes(original)
        with GameConnection(path,slot) as g:
            before=snapshot(g)
            q=query(priority=priority)
            plan=g.call("previewSettlement",**q)
            assert plan==g.call("previewSettlement",**q)
            assert snapshot(g)==before
            expected=[13,6,31] if priority=="equal" else [33,17,0]
            amounts={x["id"]:x["paid"] for x in plan["claims"]}
            assert [amounts[x] for x in ["saving1","saving2","loan1"]]==expected
            assert sum(x["loss"] for x in plan["claims"])==110
            action=terms(q,plan)
            for override in (dict(tick=5),dict(tick=7),dict(actorId="c"),dict(eventId="new"),dict(price=1),
                             dict(settlement=None),dict(kind="tax"),dict(other="a")):
                denied(g,"trade",**(action|override))
            for override in (dict(priority="user"),dict(authority=""),dict(authority="changed"),dict(token="forged"),
                             dict(priority="equal" if priority=="depositsFirst" else "depositsFirst")):
                denied(g,"trade",**(action|dict(settlement=action["settlement"]|override)))
            assert snapshot(g)==before
            assert g.call("trade",**action)["applied"]
            assert not g.call("trade",**action)["applied"]
            denied(g,"trade",**(action|dict(settlement=action["settlement"]|dict(authority="changed"))))
            assert snapshot(g)[0]==[expected[0],expected[1],10+expected[2],0,100]
            assert all(x["balance"]==0 and x["settlement"]["paid"]==amounts[x["id"]]
                       for x in g.call("tradeStatus")["agreements"])
            g.call("transfer",**{"eventId":"income","from":"worker","to":"firm","amount":7})
            after=snapshot(g)
            g.call("save")
        corrupt(path,slot)
        with GameConnection(path,slot) as g:
            assert not g.call("trade",**action)["applied"]
            assert snapshot(g)==after and sum(after[0])==160 and cash(g,"firm")==7
            print("PASS",priority,expected,"loss 110, income 7, retry, 15 corruptions")


def stale(root):
    path=config(root,"stale")
    slot=path.with_suffix(".sim")
    with GameConnection(path,slot) as g:
        seed(g)
        q=query()
        old=terms(q,g.call("previewSettlement",**q))
        g.call("transfer",**{"eventId":"income","from":"worker","to":"firm","amount":1})
        denied(g,"trade",**old)
        now=terms(q,g.call("previewSettlement",**q))
        trade(g,"part","repay","firm",6,reference="saving1",price=1)
        g.call("transfer",**{"eventId":"cash","from":"worker","to":"firm","amount":1})
        assert cash(g,"firm")==51
        denied(g,"trade",**now)
        assert g.call("trade",**terms(q,g.call("previewSettlement",**q)))["applied"]
        trade(g,"again","loan","worker",7,other="firm",price=2,due=8,interestBps=5000)
        denied(g,"previewSettlement",**query(tick=9,eventId="second"))
        assert g.call("previewSettlement",**query(tick=9,eventId="second",authority="new"))["available"]==2
    print("PASS changed cash and changed claims at identical balances, authority cannot be reused")


def edge(root):
    path=config(root,"bounds")
    with GameConnection(path,path.with_suffix(".sim")) as g:
        limit=2**63-1
        open_accounts(g,firm=0,a=limit,b=5)
        g.call("openAccount",account="alien",currency="different",amount=100)
        denied(g,"trade",kind="loan",actorId="alien",other="firm",price=1,eventId="x",due=2,tick=0)
        for i in (1,2):
            trade(g,"p"+str(i),"loan","a",other="firm",price=4,due=5)
        denied(g,"previewSettlement",**query(tick=5))
        denied(g,"previewSettlement",**query())
        trade(g,"fund","wage","firm",1,other="b",price=3)
        denied(g,"previewSettlement",**query(tick=5))
        action=terms(query(),g.call("previewSettlement",**query()))
        g.call("transfer",**{"eventId":"increase","from":"b","to":"a","amount":5})
        denied(g,"previewSettlement",**query())
        denied(g,"trade",**action)
        assert cash(g,"firm")==5 and cash(g,"a")==limit-3 and cash(g,"b")==3
        g.call("transfer",**{"eventId":"room","from":"a","to":"b","amount":2})
        assert g.call("trade",**action)["applied"]
        assert cash(g,"a")==limit
    print("PASS repeated-creditor overflow atomic, solvent, future and currency controls")


def samples(root):
    rng=random.Random(88124)
    path=config(root,"samples",True)
    slot=path.with_suffix(".sim")
    cases=[]
    with GameConnection(path,slot) as g:
        for i in range(48):
            base=4*i
            borrower="firm"+str(i)
            who=[str(i)+"-c"+str(j) for j in range(3)]
            rows={}
            for j in range(1+i%10):
                rows[str(i)+"_"+chr(90-j)]=(rng.choice(["loan","deposit"]),rng.randrange(1,181))
            if i==47:
                rows={"a":("deposit",2**62+1),"b":("loan",2**62+10)}
            total=sum(n for _,n in rows.values())
            pool=0 if i%8==0 else rng.randrange(min(total,2**63-1))
            if i==47: pool=2**61
            lenders={k:who[j%3] for j,k in enumerate(rows)}
            funds={a:sum(rows[k][1] for k in rows if lenders[k]==a) for a in who}
            sink="sink"+str(i)
            open_accounts(g,**{borrower:0,sink:0},**funds)
            for j,(k,(kind,n)) in enumerate(rows.items()):
                trade(g,k,kind,lenders[k],base,other=borrower,price=n,due=base+1)
                if i==47 and j==0:
                    trade(g,"earlyspend","wage",borrower,base,other=sink,price=n)
            spent=total-pool-(rows["a"][1] if i==47 else 0)
            trade(g,"wage"+str(i),"wage",borrower,base+1,other=sink,price=spent)
            q=query(eventId="case"+str(i),actorId=borrower,tick=base+2,authority="grant"+str(i),
                    priority="equal" if i%2 else "depositsFirst")
            plan=g.call("previewSettlement",**q)
            expected=allocate(rows,pool,q["priority"])
            assert {c["id"]:c["paid"] for c in plan["claims"]}==expected
            action=terms(q,plan)
            assert g.call("trade",**action)["applied"]
            assert cash(g,borrower)==0 and cash(g,sink)==total-pool
            for a in who:
                assert cash(g,a)==sum(expected[k] for k in expected if lenders[k]==a)
            cases.append(action)
        status=g.call("tradeStatus")
        g.call("save")
    with GameConnection(path,slot) as g:
        for action in reversed(cases):
            assert not g.call("trade",**action)["applied"]
        assert g.call("tradeStatus")==status
    print("PASS 48 Fraction comparisons, seed 88124, repeated creditors, zero funds, wide totals and br1 replay")


def clocks(root):
    path=config(root,"time")
    base=json.loads(path.read_text())
    base["provides"]+=["actorIds","opportunities","actionOutcomes"]
    active=base|dict(enable=base["enable"]+["behavior","identity"])
    path.write_text(json.dumps(active))
    with GameConnection(path,path.with_suffix(".sim")) as g:
        open_accounts(g,a=10,firm=0)
        trade(g,"money","deposit","a",other="firm",price=10,due=2,interestBps=1000)
        g.call("setupAutonomy",sites=[dict(siteId="hub",neighbors=[],targets=[])])
        denied(g,"previewSettlement",**query())
        g.call("configure",**base)
        denied(g,"previewSettlement",**query())
        g.call("configure",**active)
        g.call("advanceAutonomy",until=6,budget=10,batch=1)
        action=terms(query(),g.call("previewSettlement",**query()))
        trade(g,"default","default","firm",6,reference="money")
        denied(g,"trade",**action)
        fresh=terms(query(),g.call("previewSettlement",**query()))
        g.call("advanceAutonomy",until=7,budget=10,batch=2)
        denied(g,"trade",**fresh)
    path=config(root,"long")
    with GameConnection(path,path.with_suffix(".sim")) as g:
        seed(g)
        q=query(tick=10**12+1)
        assert g.call("trade",**terms(q,g.call("previewSettlement",**q)))["applied"]
    print("PASS active and parked time, changed default, late acceptance and long market-only clock")


def run(root):
    compare(root)
    stale(root)
    edge(root)
    samples(root)
    clocks(root)


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as folder:
        root=Path(folder)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,folder)
        from client import GameConnection
        if "--baseline" in sys.argv:
            baseline(root)
        elif "--seed" in sys.argv:
            output=config(Path(sys.argv[3]),"claims")
            with GameConnection(output,output.with_suffix(".sim")) as g: seed(g)
        else:
            run(root)
