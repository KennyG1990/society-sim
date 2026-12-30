"""Run the same two-window host against an extracted starter, including process restarts."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import base, actor, step
from check_social import denied


def setup(g, local=False, shift=0, rest="rest", execution="host", energy=90, narrow=False):
    for n in ("task","energy"):
        g.call("defineNeed",needId=n,capacity=100,weight=3 if n=="energy" else 1,decay=0)
        g.call("defineResource",resourceId=n,capacity=10)
        g.call("supplyTarget",targetId=n,resourceId=n,units=1 if narrow else 10,revision=1)
    g.call("defineAction",actionId="work",version=1,resourceId="task",units=1,duration=2,
           effects=[dict(needId="task",delta=100),dict(needId="energy",delta=-8)])
    g.call("defineAction",actionId=rest,version=1,resourceId="energy",units=1,duration=2,
           effects=[dict(needId="energy",delta=40)])
    g.call("setupAutonomy",execution=execution,sites=[
        dict(siteId="A",neighbors=["B"],targets=["task","energy"] if local else ["task"]),
        dict(siteId="B",neighbors=["A"],targets=[] if local else ["energy"])])
    g.call("bindActor",actorId="a",hostKey="a",kind="unit")
    # Work only begins at 40 then. With nothing left of a need they wouldn't wait for that (#579).
    for n in ("task","energy"):
        g.call("addNeed",actorId="a",needId=n,level=energy if n=="energy" else 10 if narrow else 0)
    g.call("enrollActor",actorId="a",home="A")
    for i,(action,target) in enumerate([("work","task"),(rest,"energy")]):
        start=40 if narrow and not i else shift+i*6
        rule=dict(actorId="a",goalId=target,authority="group",revision=1,actionId=action,
                  targetId=target,start=start,end=start+(2 if narrow else 6),period=12,importance=80,urgency=20)
        g.call("setCommitment",**rule)
    return rule


facility=dict(actorId="a",siteId="B",source="group",revision=1,tick=0,access=True,
              accepting=True,tools=[],resources=["energy"])
lead=dict(actorId="a",goalId="energy",goalRevision=1,revision=1,tick=0,until=30,
          siteId="B",targetId="energy",source="group",basis="reported")


def run(root,client,path,mode,old=False):
    slot=root/(mode+".sim")
    with client(path,slot) as g:
        setup(g,local=mode=="local",shift=4 if mode=="shift" else 0)
        if mode!="blind": g.call("reportFacility",**facility)
        if mode=="lead": g.call("reportDirection",**lead)
        g.call("save")
    done=[]
    visits=[]
    stop=30 if mode=="shift" else 29
    for _ in range(64):
        with client(path,slot) as g:
            b=g.call("autonomyStatus")["batch"]+1
            page=g.call("advanceAutonomy",batch=b,until=stop,budget=128)
            assert page==g.call("advanceAutonomy",batch=b,until=stop,budget=128)
            a=actor(g)
            g.call("save")
            if not page["waiting"]:
                assert page["caughtUp"]
                break
        with client(path,slot) as g:
            assert actor(g)==a
            s=a["step"]
            args=dict(actorId="a",token=s["token"],success=True)
            r=g.call("respondAutonomy",**args)
            assert r==g.call("respondAutonomy",**args)
            if "actionId" in s: done.append((s["actionId"],r["tick"]))
            else: visits.append((s["destination"],r["tick"]))
            g.call("save")
    print(mode,done,visits,flush=True)
    times={"local":[2,8,14,20,26],"shift":[6,13,18,25,30],"lead":[2,8,14,20,26]}.get(mode,[2,14,21,26])
    # Without a lead they look for the place themselves in the first window (#382). Older engines only stumble on it.
    if mode=="facility" and not old: times=[2,9,14,21,26]
    assert [t for _,t in done]==times
    if mode in ("blind","facility"): assert visits[0]==("B",15 if old else 7)
    if mode=="lead": assert visits[0]==("B",6)


def damaged(slot,path,client,field,edits):
    original=slot.read_bytes()
    header,body=original.split(b"\n",1)
    for change in edits:
        data=json.loads(body[32:])
        change(data["behavior"]["autonomy"]["minds"][0][field])
        payload=json.dumps(data).encode()
        digest=hashlib.sha256(payload)
        slot.write_bytes(header+b"\n"+digest.digest()+payload)
        try:
            with client(path,slot,expected_sha256=digest.hexdigest()):
                raise AssertionError("Accepted edited "+field)
        except (ValueError,ConnectionError):
            pass
    slot.write_bytes(original)


def deadline(root,client,path):
    import check_routes
    with client(path,root/"weighted.sim") as g:
        check_routes.setup(g,"traveler","host",True)
        now=0
        for dest in "azobzo":
            now+=1
            step(g,now,1)
            if dest=="a":
                now+=8
                step(g,now,1)
            for who in "xy":
                trip=actor(g,who)["step"]
                assert trip["destination"]==dest
                g.call("respondAutonomy",actorId=who,token=trip["token"],success=True,
                       elapsed=9 if dest=="a" else 1)
        g.call("defineAction",actionId="use",version=1,resourceId="r",units=1,duration=1,
               effects=[dict(needId="n",delta=80)])
        g.call("reviseHabitat",revision=1,kind="connect",siteId="o",other="b",cost=2)
        for who in "xy":
            g.call("setCommitment",actorId=who,goalId="duty",authority="group",revision=1,
                   actionId="use",targetId="t",start=now+2,end=now+(3 if who=="x" else 6),importance=80)
            g.call("reportDirection",**(lead|dict(actorId=who,goalId="duty",siteId="z",targetId="t",tick=now)))
        step(g,now)
        assert [actor(g,who)["step"]["destination"] for who in "xy"]==["a","b"]
        assert actor(g,"x")["choice"]["reason"]=="investigate"
    print("PASS narrow window selects the faster path over the learned preference")


def revisit(root,client,path):
    for mode in ("early","revoked","reassign"):
        with client(path,root/(mode+".sim")) as g:
            # Rested people don't use what they no longer owe anybody for themselves (#579).
            rule=setup(g,execution="sim",narrow=True,energy=100 if mode=="reassign" else 90)
            g.call("reportDirection",**lead)
            step(g,2)
            assert actor(g)["place"]=="A" and actor(g)["directions"][0]["checkedAt"]==1
            if mode=="reassign":
                g.call("setCommitment",**(rule|dict(active=False,revision=2)))
                g.call("supplyTarget",targetId="second",resourceId="energy",units=1,revision=1)
                g.call("reviseHabitat",revision=1,kind="attach",siteId="B",other="second")
                g.call("setCommitment",**(rule|dict(goalId="new",targetId="second")))
                g.call("reportDirection",**(lead|dict(tick=2,goalId="new",targetId="second")))
                denied(g,"reportDirection",**lead)
            step(g,5)
            assert actor(g).get("step",{}).get("destination")=="B",mode
            if mode=="revoked":
                g.call("reportFacility",**(facility|dict(tick=5,access=False)))
            step(g,8)
            assert g.call("behaviorStatus",targetId="energy")["stock"]["units"]==1-(mode=="early")
            if mode=="reassign": assert g.call("behaviorStatus",targetId="second")["stock"]["units"]==0
    print("PASS narrow duty after early visit, access lost in transit and actual target reassignment")


def connected(root,client,path):
    for mode in ("closed","reopen","clear"):
        with client(path,root/("both-"+mode+".sim")) as g:
            setup(g,execution="sim",energy=55,narrow=True)
            for who in ("b","c"):
                g.call("bindActor",actorId=who,hostKey=who,kind="peer")
                g.call("addNeed",actorId=who,needId="energy",level=100)
                g.call("enrollActor",actorId=who,home="A")
            # The peer has the same duty, but only later. In the first window they would look for the place themselves (#382).
            g.call("setCommitment",**(actor(g)["goals"][0]["rule"]|dict(actorId="c",start=30,end=32)))
            g.call("setHelpPolicy",actorId="a",revision=1,tick=0,until=25,needId="energy",
                   below=70,delay=8,outcome="rest",goalId="energy",
                   contacts=[dict(actorId="b",outcome="rest",permitted=True)])
            if mode!="clear": g.call("reportFacility",**(facility|dict(access=False)))
            step(g,2)
            g.call("reportDirection",**(lead|dict(tick=2)))
            step(g,5)
            if mode=="reopen": g.call("reportFacility",**(facility|dict(tick=5,revision=2)))
            step(g,8)
            assert "directions" not in actor(g,"c") and all(s["siteId"]=="A" for s in actor(g,"c")["sightings"])
            assert g.call("behaviorStatus",targetId="energy")["stock"]["units"]==1-(mode!="closed")
            signal=g.call("helpIntent",actorId="a").get("intent")
            if mode=="closed": assert signal and signal["reason"]=="missedDuty",actor(g)["help"]
            else: assert not signal and actor(g)["help"]["state"]=="resolved"
    print("PASS same clock: personal lead, uninformed peer, earlier access denial, restoration and help")


def barriers(root,client,path):
    values=[]
    for mode in ("blocked","expire","wrong","observed","reported","deny","withdraw","retarget","urgent"):
        slot=root/(mode+".sim")
        with client(path,slot) as g:
            rule=setup(g,rest="maintain",execution="sim")
            g.call("reportFacility",**facility)
            for bad in (dict(source=""),dict(goalRevision=2),dict(tick=1),dict(revision=2),dict(basis="magic"),
                        dict(targetId="task"),dict(facilityRevision=2),dict(until=0)):
                denied(g,"reportDirection",**(lead|bad))
            report=lead|dict(basis="observed" if mode=="observed" else "reported")
            if mode=="expire": report["until"]=6
            if mode=="reported": report["facilityRevision"]=1
            if mode=="retarget": report["siteId"]="A"
            assert g.call("reportDirection",**report)["applied"]
            assert not g.call("reportDirection",**report)["applied"]
            denied(g,"reportDirection",**(report|dict(source="other",revision=2)))
            if mode=="withdraw":
                g.call("setCommitment",**(rule|dict(active=False,revision=2)))
                assert "directions" not in actor(g)
            if mode=="blocked": g.call("setPassage",**{"from":"A","to":"B","open":False,"revision":1})
            if mode=="deny": g.call("reportFacility",**(facility|dict(revision=2,access=False)))
            if mode=="wrong": g.call("reviseHabitat",revision=1,kind="detach",siteId="B",other="energy")
            if mode=="urgent":
                g.call("defineNeed",needId="safety",capacity=100,decay=6,weight=10)
                g.call("addNeed",actorId="a",needId="safety",level=100)
                g.call("defineAction",actionId="hide",version=1,resourceId="task",units=1,duration=2,
                       effects=[dict(needId="safety",delta=100)])
            step(g,2)
            if mode=="retarget": g.call("reportDirection",**(lead|dict(tick=2,revision=2)))
            step(g,5)
            a=actor(g)
            assert all(s["siteId"]=="A" for s in a["sightings"])
            assert g.call("behaviorStatus",targetId="energy")["stock"]["reserved"]==0
            g.call("save")
        if mode=="reported":
            damaged(slot,path,client,"directions",[lambda d:d[0]["report"].update(siteId="A"),
                    lambda d:d.append(d[0]),lambda d:d[0].update(checkedAt=4)])
        with client(path,slot) as g:
            assert actor(g)==a
            if mode in ("observed","reported","wrong","retarget"):
                assert a["choice"]["reason"]=="investigate" and a["step"]["destination"]=="B"
                if mode in ("observed","reported"): values.append(a["choice"]["value"])
                step(g,8)
                assert actor(g)["directions"][0]["checkedAt"]==6
                assert g.call("behaviorStatus",targetId="energy")["stock"]["units"]==9+(mode=="wrong")
            elif mode=="urgent":
                assert a["step"]["actionId"]=="hide",a
            else:
                step(g,8)
                # Nobody follows an expired lead, but without one they look for the place themselves (#382).
                assert actor(g)["place"]==("B" if mode=="expire" else "A")
                if mode=="expire": assert "checkedAt" not in actor(g)["directions"][0]
                if mode=="blocked": assert actor(g)["choice"]["reason"]=="leadUnreachable"
    assert values[0]>values[1]>0
    print("PASS direction revision, expiry, costs, denied access, blocked, wrong, urgent, corruption")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"config.json"
        path.write_text(json.dumps(base | dict(judgment="exact")))
        old="--baseline" in sys.argv
        for mode in (["facility","blind","local","shift"] if old else ["facility","lead"]):
            run(root,GameConnection,path,mode,old)
        if not old:
            revisit(root,GameConnection,path)
            deadline(root,GameConnection,path)
            connected(root,GameConnection,path)
            barriers(root,GameConnection,path)
