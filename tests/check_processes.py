"""Confirm actual lot consumption, ownership, tool life and bounded search via the packaged protocol."""
import json
import random
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_social import denied
from check_commerce import trade


def trial(seed,restart):
    slot=root/f"{seed}-{restart}.sim"
    rng=random.Random(seed)
    names=rng.sample(range(1000),9)
    raw,flat,layer,final,wheel,dust,dead,extra,bad=["m"+str(i) for i in names]
    props={raw:"a",flat:"b",layer:"c",final:"d",wheel:"move",dust:"fine",dead:"void",extra:"coarse",bad:"wrong"}
    roles=rng.sample(["step"+str(i) for i in range(10)],5)
    def op(i,start,end,**kw):
        return dict(id=roles[i],requires=start,toolProperty="move",output=end,**kw)
    ops=[op(0,"a",flat),op(1,"b",layer,additiveProperty="fine",waste=1),op(2,"c",final,waste=1),
         op(3,"a",dead),op(4,"b",raw)]
    rng.shuffle(ops)
    q=dict(eventId="s1",actorId="maker",tick=1,batch="pile",tool="form",additive="grit",goal="d",
           materials=[dict(good=k,properties=[v]) for k,v in props.items()],operations=ops)
    def plan(g,**kw):
        return g.call("planProcess",**(q|kw))
    def apply(g,answer,step):
        assert answer["sequence"]==roles[step-1:3],answer
        v=answer["next"]
        before=g.call("tradeStatus")
        for bad in (dict(good=dead),dict(waste=3),dict(tick=8),dict(proof="stale")):
            denied(g,"trade",**(v|bad))
        assert g.call("tradeStatus")==before
        assert g.call("trade",**v)["applied"]
        assert not g.call("trade",**v)["applied"]
        lots={l["id"]:l for l in g.call("tradeStatus")["lots"]}
        assert lots["form"]["condition"]==100-step
        assert lots[v["eventId"]]["units"]==(2 if step==3 else 3)
        assert ("grit" in lots)==(step==1)
        assert sum(l["units"] for l in lots.values())==9-max(0,step-1),lots
        return v
    def finish(g,answer):
        first=apply(g,answer,1)
        assert plan(g,eventId="s2",batch="s1")["state"]=="busy"
        q.update(tick=2,eventId="s2",batch="s1")
        stale=plan(g)
        trade(g,"note","shortage","guest",2,good=raw,site="bench")
        denied(g,"trade",**stale["next"])
        apply(g,plan(g),2)
        q.update(tick=3,eventId="s3",batch="s2")
        del q["additive"]
        last=apply(g,plan(g),3)
        assert plan(g,tick=4,eventId="s4",batch="s3")["state"]=="satisfied"
        g.call("save")
        return first,last,g.call("tradeStatus")
    with GameConnection(cfg,slot) as g:
        for lot,good,n,who,site in [("pile",raw,3,"maker","bench"),("form",wheel,1,"maker","bench"),
              ("grit",dust,1,"maker","bench"),("rough",extra,1,"maker","bench"),
              ("away",dust,1,"maker","away"),("borrow",dust,1,"guest","bench"),("bent",bad,1,"maker","bench")]:
            trade(g,lot,"stock",who,units=n,site=site,good=good)
        before=g.call("tradeStatus")
        for kw in [dict(additive="away"),dict(additive="borrow"),dict(additive="pile"),
                   dict(depth=7),dict(budget=0),dict(operations=ops+ops[:1])]:
            denied(g,"planProcess",**(q|kw))
        for kw in [dict(depth=2),dict(tool="bent"),dict(additive="rough"),dict(additive=None)]:
            assert plan(g,**kw)["state"]=="noSequence"
        assert plan(g,budget=1)["state"]=="budget"
        answer=plan(g)
        assert plan(g,operations=list(reversed(ops)))==answer and g.call("tradeStatus")==before
        if restart: g.call("save")
        else: result=finish(g,answer)
    if restart:
        with GameConnection(cfg,slot) as g:
            assert plan(g)==answer
            result=finish(g,answer)
    with GameConnection(cfg,slot) as g:
        for receipt in result[:2]: assert not g.call("trade",**receipt)["applied"]
        assert g.call("tradeStatus")==result[2]
    return result,answer["attempts"]


def occupied():
    path=root/"shift.json"
    slot=root/"shift.sim"
    path.write_text(json.dumps(dict(version=1,world="shift",enable=["commerce","identity","behavior"],
        provides=["actorIds","opportunities","actionOutcomes"])))
    with GameConnection(path,slot) as g:
        g.call("bindActor",actorId="maker",hostKey="person",kind="individual")
        g.call("defineNeed",needId="energy",capacity=50,decay=0)
        g.call("addNeed",actorId="maker",needId="energy",level=1)
        g.call("defineResource",resourceId="food",capacity=1)
        g.call("defineAction",actionId="eat",resourceId="food",units=1,version=1,duration=1,
               effects=[dict(needId="energy",delta=40)])
        g.call("supplyTarget",resourceId="food",targetId="meal",units=1,revision=1)
        g.call("setupAutonomy",sites=[dict(siteId="bench",neighbors=[],targets=["meal"])])
        g.call("enrollActor",actorId="maker",home="bench")
        for key in ("raw","tool"):
            trade(g,key,"stock","maker",site="bench",units=1,good=key)
        q=dict(eventId="result",actorId="maker",tick=0,batch="raw",tool="tool",goal="done",
            materials=[dict(good=k,properties=[k]) for k in ("raw","tool","done")],
            operations=[dict(id="mix",requires="raw",output="done",toolProperty="tool")])
        trade0=g.call("planProcess",**q)["next"]
        assert g.call("trade",**trade0)["applied"]
        g.call("save")
    with GameConnection(path,slot) as g:
        assert not g.call("trade",**trade0)["applied"]
        g.call("advanceAutonomy",until=0,batch=1,budget=16)
        m=g.call("autonomyStatus",actorId="maker")["actor"]
        assert not m.get("step"),m
        g.call("advanceAutonomy",until=1,batch=2,budget=16)
        assert g.call("autonomyStatus",actorId="maker")["actor"]["step"]["actionId"]=="eat"
    print("PASS production shift blocks an ordinary action on the same tick after reopen")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(tmp)
        sys.path.insert(0,tmp)
        from client import GameConnection
        cfg=root/"process.json"
        cfg.write_text(json.dumps(dict(version=1,world="processing",enable=["commerce"],provides=[])))
        occupied()
        trials=[]
        for seed in range(4):
            full=trial(seed,False)
            assert trial(seed,True)==full
            trials.append(full[1])
        print("PASS 4 matched worlds, 24 conversions, 3+1 units to 2+2 waste, condition 97, attempts",trials)
