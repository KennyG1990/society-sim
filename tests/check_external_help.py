"""A listener can be reachable without a simulated timeline."""
from check_journey_stops import exercise
from check_help import setup, receipt, read
from check_commitments import base, actor, step
from check_social import denied


def run(client,path,root,mode):
    slot=root/(mode+".sim")
    with client(path,slot) as g:
        p=setup(g,"care" if mode=="care" else "charge","assist")
        g.call("bindActor",actorId="operator",hostKey="outside",kind=mode)
        contact=dict(actorId="operator",outcome="assist",permitted=True)
        p["contacts"]=[contact]
        denied(g,"setHelpPolicy",**p)
        if mode=="baseline":
            print("BASELINE bound listener with no mind refused")
            return
        contact["identityRevision"]=1
        if mode=="peer": p["contacts"].append(dict(actorId="b",outcome="assist",permitted=True))
        assert g.call("setHelpPolicy",**p)["applied"]
        step(g,1)
        assert not read(g)
        evidence=dict(world=base["world"],actorId="a",listener="operator",identityRevision=1,
                      revision=1,tick=1,until=5,siteId="left",outcome="assist",available=True,permitted=True)
        denied(g,"reportReach",**(evidence|dict(identityRevision=7)))
        denied(g,"reportReach",**(evidence|dict(world="wrong")))
        assert g.call("reportReach",**evidence)["applied"]
        step(g,2)
        signal=read(g)
        if mode=="peer":
            assert signal["recipient"]=="b"
            return
        assert signal["recipient"]=="operator"
        assert set(signal)<=set("actorId episodeId revision recipient reason urgency outcome evidence".split())
        g.call("save")
    with client(path,slot) as g:
        assert not read(g)
        r=receipt(signal,2,"delivered")
        denied(g,"respondHelp",**r)
        denied(g,"reportReach",**evidence)
        for rev,bad in enumerate([dict(available=False),dict(permitted=False),dict(siteId="right"),
                                  dict(outcome="other"),{}],2):
            update=evidence|dict(revision=rev,tick=2)|bad
            assert g.call("reportReach",**update)["applied"]
            if bad:
                assert not read(g)
                denied(g,"respondHelp",**r)
        assert read(g)==signal
        if mode=="service":
            for a in ["operator","admin","member"]:
                if a!="operator": g.call("bindActor",actorId=a,hostKey=a,kind="adult")
                g.call("openAccount",account=a,currency="coin",amount=12)
            g.call("openAccount",account="fund",currency="coin",amount=0)
            def event(who,kind,**data):
                g.call("recordSocial",tick=2,eventId=kind+who,actorId=who,kind=kind,subject="circle",**data)
            event("admin","found")
            for a in ("operator","member"):
                event(a,"join")
                event(a,"support",other="admin")
            def govern(who,kind,**data):
                g.call("govern",tick=2,eventId=kind,group="circle",actorId=who,kind=kind,**data)
            govern("admin","charter",account="fund",site="left")
            govern("operator","volunteer")
            govern("member","contribute",amount=4)
            govern("admin","serve",service="lesson",other="operator",reference="member",amount=2,site="left")
            assert not read(g)
            denied(g,"respondHelp",**r)
        elif mode=="busy":
            g.call("trade",kind="stock",actorId="operator",eventId="lot",site="left",units=1,good="a",tick=2)
            g.call("trade",kind="produce",actorId="operator",eventId="job",reference="lot",units=1,good="b",tick=2)
            assert not read(g)
            assert g.call("reportReach",**(update|dict(revision=7,permitted=False)))["applied"]
            step(g,3)
            assert not read(g)
            denied(g,"respondHelp",**receipt(signal,3,"delivered"))
        elif mode=="rebind":
            g.call("bindActor",actorId="operator",hostKey="outside",kind="new",expectedRevision=1)
            assert not read(g)
            denied(g,"respondHelp",**r)
        elif mode=="expire":
            step(g,5)
            assert not read(g)
            denied(g,"respondHelp",**(r|dict(tick=5)))
        elif mode=="remedy":
            g.call("supplyTarget",targetId="empty",resourceId="supply",units=1,revision=1)
            assert not read(g)
            denied(g,"respondHelp",**r)
        else:
            assert g.call("respondHelp",**r)["applied"]
            assert actor(g)["help"]["state"]=="delivered"
            g.call("save")
    if mode in ("care","operator"):
        with client(path,slot) as g:
            assert not g.call("respondHelp",**r)["applied"] and not read(g)
            assert actor(g)["help"]["state"]=="delivered"
            assert g.call("autonomyStatus")["population"]==5
    print("PASS",mode,"contact scope, lost delivery and reconnect")


if __name__=="__main__":
    exercise(run,["service","busy","operator","care","peer","expire","rebind","remedy"],
             base|dict(enable=base["enable"]+["commerce","social","institutions","economy"],
                       provides=base["provides"]+["accountIds","openingBalances"]))
