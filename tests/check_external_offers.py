"""External permission is scoped to exact terms, identity and a short lease."""
from check_agreements import prepare, consider, key, units
from check_commitments import actor, base, step
from check_journey_stops import exercise
from check_social import denied


def run(client,path,root,mode):
    slot=root/(mode+".sim")
    with client(path,slot) as g:
        labels=("exchange","charge") if mode=="counter" else ("shift","watch")
        levels={"counter":(100,90),"decline":(100,100)}.get(mode,(90,100))
        p=prepare(g,labels,levels)|dict(other="operator")
        g.call("bindActor",actorId="operator",hostKey="outside",kind="dispatcher")
        denied(g,"submitOffer",**p)
        if mode=="baseline":
            print("BASELINE bound counterparty without autonomy rejected")
            return
        p["identityRevision"]=1
        grant=dict(world=base["world"],proposal=p,revision=1,tick=0,until=3,permitted=True)
        denied(g,"submitOffer",**p)
        denied(g,"permitOffer",**(grant|dict(proposal=p|dict(identityRevision=2))))
        assert g.call("permitOffer",**grant)["applied"]
        assert not g.call("permitOffer",**grant)["applied"]
        for swap in [dict(authority="other"),dict(actorId="b"),dict(terms=p["terms"][1:])]:
            denied(g,"submitOffer",**(p|swap))
        approval=consider(g,p,mode if mode in ("counter","decline") else "accept")
        assert units(g)==(12,0) and g.call("autonomyStatus")["population"]==2
        if mode=="decline": return
        if mode=="withdraw": assert g.call("withdrawOffer",**key)["applied"]
        g.call("save")
    with client(path,slot) as g:
        denied(g,"considerOffer",**key)
        denied(g,"authorizeOffer",**approval)
        denied(g,"permitOffer",**grant)
        grant["revision"]=2
        assert g.call("permitOffer",**grant)["applied"]
        if mode=="revoke":
            assert g.call("permitOffer",**(grant|dict(revision=3,permitted=False)))["applied"]
        if mode=="expire": step(g,3)
        if mode=="busy":
            g.call("trade",kind="stock",actorId="operator",eventId="lot",site="s",units=1,good="a",tick=0)
            g.call("trade",kind="produce",actorId="operator",eventId="job",reference="lot",units=1,good="b",tick=0)
            denied(g,"considerOffer",**key)
            assert g.call("permitOffer",**(grant|dict(revision=3,permitted=False)))["applied"]
            step(g,1)
        if mode=="rebind":
            g.call("bindActor",actorId="operator",hostKey="outside",kind="changed",expectedRevision=1)
        if mode in ("revoke","withdraw","expire","rebind","busy"):
            denied(g,"considerOffer",**key)
            denied(g,"authorizeOffer",**approval)
            assert not actor(g).get("goals")
        else:
            assert g.call("considerOffer",**key)["token"]==approval["token"]
            denied(g,"authorizeOffer",**(approval|dict(token="wrong")))
            assert g.call("authorizeOffer",**approval)["applied"]
            assert units(g)==(12,0)
            assert len(actor(g)["goals"])==1
        g.call("save")
    with client(path,slot) as g:
        if mode in ("accept","counter"):
            assert not g.call("authorizeOffer",**approval)["applied"]
            step(g,2)
            assert units(g)[0]==11
        else: denied(g,"authorizeOffer",**approval)
    print("PASS",mode,"external terms, reconnect and effect controls")


if __name__=="__main__":
    exercise(run,["busy","accept","counter","decline","expire","revoke","withdraw","rebind"],
             base|dict(enable=base["enable"]+["social","memory","commerce"],provides=base["provides"]+["witnesses"]))
