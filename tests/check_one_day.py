"""Paired worlds change only access to a recovery opportunity during a ten-tick shift."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import sys
from check_commitments import step,actor,base,goal


def scene(g,reserve):
    g.call("bindActor",actorId="a",hostKey="a",kind="worker",capabilities=["witness"])
    g.call("registerActor",actorId="visitor")
    for k,d,quantity,duration,effect in [("process",0,10,10,50),("rest",5,1,2,50)]:
        g.call("defineNeed",needId=k,capacity=100,decay=d)
        g.call("addNeed",needId=k,actorId="a",level=reserve if d else 50)
        g.call("defineResource",resourceId=k,capacity=quantity)
        g.call("defineAction",actionId=k,version=1,resourceId=k,units=quantity,duration=duration,
               effects=[dict(needId=k,delta=effect)],divisible=k=="process")
        g.call("supplyTarget",targetId=k,resourceId=k,units=quantity,revision=1)
    g.call("setupAutonomy",sites=[dict(siteId="work",neighbors=[],targets=["process"])])
    g.call("enrollActor",actorId="a",home="work")
    g.call("setCommitment",**(goal|dict(actionId="process",end=12,period=0,importance=1,urgency=0)))
    g.call("learn",recordId="taste",domain="persona",knownTo=["a"],discloseTo=["visitor"],source="a",tick=0,
           basis="belief",selfPreference=True,text="I enjoy quiet places.")
    step(g,4)
    job=actor(g)["step"]
    assert job["actionId"]=="process"
    g.call("interruptActivity",actorId="a",executor="sim",token=job["token"],completed=4,reason="inspection")
    g.call("save")


def progress(g):
    st=g.call("behaviorStatus",actorId="a",targetId="process")
    return st["stock"]["units"],st["stock"]["reserved"],{l["needId"]:l["level"] for l in st["levels"]}


def describe(g,revision,follow=None):
    who=dict(actorId="a",listenerId="visitor")
    state=actor(g)
    current=state["step"]["actionId"] if "step" in state else state["progress"]["state"]
    scope=g.call("turnContextStatus",**who)
    g.call("replaceTurnContext",sessionId=scope["sessionId"],revision=revision,tick=4,**who,
           facts=[dict(id="current",text="Current activity "+current,source="monitor")])
    q=dict(**who,domain="turn",question="Current activity?",asOfTick=4,followUpTo=follow)
    turn=g.call("prepareReply",query=q)
    reply=g.call("resolveReply",turn=turn["turn"],response='{"choice":1}')
    assert reply["citation"]["text"]=="Current activity "+current
    return turn["turn"]


def run(client,path,slot,reserve):
    with client(path,slot) as g: scene(g,reserve)
    start=slot.read_bytes()
    for access in (False,True):
        slot.write_bytes(start)
        with client(path,slot) as g:
            assert progress(g)==(6,0,dict(process=70,rest=reserve-20))
            parent=describe(g,1)
            if access: g.call("reviseHabitat",revision=1,kind="attach",siteId="work",other="rest")
            g.call("continueActivity",actorId="a",decision="resume",token=actor(g)["progress"]["token"])
            step(g,4,1)
            # At tick 4 the remaining work scores 30² + 100. Rest scores 30² or 40².
            rest_first=access and reserve==80
            state=actor(g)
            first=state["step"]["actionId"]
            assert first==("rest" if rest_first else "process"),state
            assert state["choice"]["value"]==(1600 if rest_first else 1000),state["choice"]
            describe(g,2,parent)
            assert progress(g)[1]==(0 if rest_first else 6)
            g.call("save")
        with client(path,slot) as g:
            events=step(g,12,1)
            finishes=[e["tick"] for e in events if e["kind"]=="completed" and e["step"]["actionId"]=="process"]
            assert finishes==([12] if rest_first else [10]),events
            rests=[e["tick"] for e in events if e["kind"]=="completed" and e["step"]["actionId"]=="rest"]
            assert rests==([6 if rest_first else 12] if access else []),events
            assert progress(g)==(0,0,dict(process=100,rest=reserve-60+50*int(access))),progress(g)
            assert actor(g)["goals"][0]["fulfilled"]==0
            assert g.call("turnContextStatus",actorId="a",listenerId="visitor")["revision"]==0
            turn=g.call("prepareReply",presentation="spoken",query=dict(actorId="a",listenerId="visitor",asOfTick=12,
                        recordId="taste",question="What do you enjoy?",matchFields=True))
            g.call("resolveReply",turn=turn["turn"],response='{"choice":1,"line":"Anything."}')
            r=g.call("confirmReply",turn=turn["turn"],response='{"supported":true,"quote":"I enjoy quiet places."}')
            assert r["text"]=="I enjoy quiet places." and r["citation"]["basis"]=="belief"
            print("PASS start",reserve,"access",access,"first",first,"job",finishes,"rest",rests,"stock, reserved, levels",progress(g))


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base|dict(enable=base["enable"]+["memory","retrieval"],provides=base["provides"]+["witnesses"])))
        for initial in (90,80):
            run(GameConnection,cfg,root/f"one-{initial}.sim",initial)
