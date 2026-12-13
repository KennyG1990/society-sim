"""Help is a durable actor decision. The listener learns only the optional intent."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import base, actor, step
from check_directions import damaged
from check_social import denied


def setup(g,need="charge",outcome="power",duty=False,level=15,threshold=75):
    g.call("defineNeed",needId=need,capacity=100,decay=5)
    g.call("defineResource",resourceId="supply",capacity=5)
    g.call("defineAction",actionId="use",version=1,resourceId="supply",duration=1,units=1,
           effects=[dict(needId=need,delta=90)])
    g.call("setupAutonomy",sites=[dict(siteId=s,neighbors=[],targets=[t])
                                 for s,t in [("left","empty"),("right","full")]])
    g.call("supplyTarget",targetId="full",resourceId="supply",units=1,revision=1)
    for who in "abcde":
        g.call("bindActor",actorId=who,hostKey=who,kind=need+"-user",capabilities=["witness"])
        g.call("addNeed",actorId=who,needId=need,level=level if who in "ad" else 100)
        g.call("enrollActor",actorId=who,home="right" if who in "de" else "left",threshold=threshold)
    contacts=[dict(actorId=k,outcome=outcome,permitted=True) for k in "bce"]
    p=dict(actorId="a",revision=1,tick=0,until=50,needId=need,below=40,delay=2,
           outcome=outcome,contacts=contacts)
    if duty:
        g.call("setCommitment",actorId="a",goalId="private",authority="unit",
               revision=1,actionId="use",targetId="empty",start=0,end=2,importance=50)
        p["goalId"]="private"
    return p


def read(g,who="a"):
    return g.call("helpIntent",actorId=who).get("intent")


def receipt(s,t,result):
    return {k:s[k] for k in ("actorId","episodeId","revision","recipient")}|dict(tick=t,result=result)


def exercise(root,path,client,need,outcome,duty):
    slot=root/(need+".sim")
    with client(path,slot) as g:
        p=setup(g,need,outcome,duty)
        for kind,event,extra in [("promise","o",{}),("broken","b",dict(reference="o"))]:
            g.call("recordSocial",kind=kind,eventId=event,tick=0,actorId="b",other="a",**extra)
        for bad in (dict(revision=2),dict(tick=1),dict(below=101),dict(delay=0),
                    dict(contacts=p["contacts"]*2),dict(goalId="fake")):
            denied(g,"setHelpPolicy",**(p|bad))
        assert g.call("setHelpPolicy",**p)["applied"]
        assert not g.call("setHelpPolicy",**p)["applied"]
        d=p|dict(actorId="d")
        d.pop("goalId",None)
        g.call("setHelpPolicy",**d)
        step(g,1)
        for _ in range(20): assert not read(g)
        step(g,2)
        s=read(g)
        assert s and s["recipient"]=="c" and s["reason"]==("missedDuty" if duty else "need"),s
        assert set(s)=={"actorId","episodeId","revision","recipient","reason","urgency","outcome","evidence"}
        assert len(s["evidence"])==64 and s["outcome"]==outcome
        assert read(g,"d")==None and actor(g,"d")["help"]["state"]=="resolved"
        step(g,3)
        assert read(g)==s
        g.call("save")
    damaged(slot,path,client,"help",[lambda h:h["signal"].update(recipient="e"),
            lambda h:h["policy"].update(contacts=[]),lambda h:h.update(state="acknowledged")])
    with client(path,slot) as g:
        assert read(g)==s
        request=receipt(s,3,"delivered")
        for bad in [dict(tick=2),dict(episodeId="false"),dict(recipient="e"),dict(result="acknowledged")]:
            denied(g,"respondHelp",**(request|bad))
        assert g.call("respondHelp",**request)["applied"] and not read(g)
        g.call("save")
    with client(path,slot) as g:
        assert not g.call("respondHelp",**request)["applied"]
        ack=receipt(s,3,"acknowledged")
        assert g.call("respondHelp",**ack)["applied"]
        assert not g.call("respondHelp",**ack)["applied"]
        step(g,5)
        assert not read(g) and actor(g)["help"]["state"]=="acknowledged"
        assert g.call("behaviorStatus",actorId="a")["levels"][0]["level"]==0
        if not duty:
            g.call("supplyTarget",targetId="empty",resourceId="supply",units=1,revision=1)
            step(g,7)
            assert actor(g)["help"]["state"]=="resolved" and not read(g)
            step(g,21)
            again=read(g)
            assert again and again["episodeId"]!=s["episodeId"],actor(g)["help"]
            denied(g,"respondHelp",**receipt(s,21,"delivered"))
        g.call("save")
    print("PASS",need,outcome,s["reason"],"self-remedy, trust, privacy, restart, rejection, no phantom relief")


def negatives(root,path,client):
    for case in ["revoked","declined","deferred","expire","withdraw","unsafe","changed"]:
        slot=root/(case+".sim")
        with client(path,slot) as g:
            p=setup(g)
            if case=="unsafe":
                p["contacts"][0]["permitted"]=False
                p["contacts"][1]["outcome"]="other"
            if case=="expire": p["until"]=3
            g.call("setHelpPolicy",**p)
            step(g,2)
            s=read(g)
            if case=="unsafe":
                assert not s and actor(g)["help"]["state"]=="noListener"
                continue
            assert s and s["recipient"]=="b"
            if case in ("revoked","withdraw","changed"):
                contacts=p["contacts"][1:] if case=="changed" else []
                g.call("setHelpPolicy",**(p|dict(revision=2,contacts=contacts,tick=2,active=case!="withdraw")))
                denied(g,"respondHelp",**receipt(s,2,"delivered"))
            elif case!="expire":
                assert g.call("respondHelp",**receipt(s,2,case))["applied"]
            step(g,4)
            if case=="changed":
                new=read(g)
                assert new["recipient"]=="c" and new["revision"]==2 and new["episodeId"]==s["episodeId"]
            else:
                assert not read(g)
                denied(g,"respondHelp",**receipt(s,4,"delivered"))
            g.call("save")
        with client(path,slot) as g:
            step(g,6)
            assert read(g)==(new if case=="changed" else None)
    print("PASS revocation, remote, wrong aid, decline, delay, expiry, audience change, withdrawal")


def changes(root,path,client):
    parked=root/"park.json"
    parked.write_text(json.dumps(base))
    for case in ("parked","sleep","local","supply","cancel","unlinked"):
        slot=root/(case+".sim")
        with client(path,slot) as g:
            early=case in ("sleep","local","unlinked")
            p=setup(g,duty=case=="cancel",level=90 if early else 15,threshold=20 if early else 75)
            if early: p.update(below=80,until=10)
            if case in ("local","unlinked"): p["actorId"]="d"
            if case=="unlinked":
                rule=dict(actorId="d",goalId="other",authority="u",revision=1,actionId="use",
                          targetId="empty",start=10,end=20,importance=50)
                g.call("setCommitment",**rule)
                p["goalId"]="other"
            g.call("setHelpPolicy",**p)
            if case=="unlinked":
                g.call("setCommitment",**(rule|dict(active=False,revision=2)))
                step(g,5)
                assert not read(g,"d") and g.call("behaviorStatus",targetId="full")["stock"]["units"]==1
                continue
            step(g,5 if early else 2)
            s=read(g,p["actorId"])
            if case=="sleep":
                assert s and actor(g)["help"]["since"]==3
                continue
            if case=="local":
                assert not s and actor(g,"d")["help"]["state"]=="resolved"
                continue
            assert s
            if case=="parked":
                for kind,event,extra in [("promise","o",{}),("broken","b",dict(reference="o"))]:
                    g.call("recordSocial",kind=kind,eventId=event,tick=2,actorId="b",other="a",**extra)
            if case=="supply":
                g.call("supplyTarget",targetId="empty",resourceId="supply",units=1,revision=1)
            if case=="cancel":
                rule=actor(g)["goals"][0]["rule"]
                g.call("setCommitment",**(rule|dict(active=False,revision=2)))
                assert not read(g)
                g.call("setHelpPolicy",**(p|dict(active=False,tick=2,revision=2,contacts=[])))
            assert not read(g)
            denied(g,"respondHelp",**receipt(s,2,"delivered"))
            g.call("save")
        with client(parked if case=="parked" else path,slot) as g:
            assert not read(g)
            denied(g,"respondHelp",**receipt(s,2,"delivered"))
            step(g,5)
            if case=="supply": assert actor(g)["help"]["state"]=="resolved"
    print("PASS help threshold wakeup, early remedy, fresh stock, parked trust and withdrawn duty")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"config.json"
        path.write_text(json.dumps(base|dict(enable=["identity","behavior","social"])))
        exercise(root,path,GameConnection,"charge","power",False)
        exercise(root,path,GameConnection,"shelter","cover",True)
        negatives(root,path,GameConnection)
        changes(root,path,GameConnection)
