"""No adapter scoring. Bounded offers and mutually exclusive duties on a single saved clock."""
import sys,json
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied
from check_commitments import base,step,actor

key=dict(proposalId="p",revision=1,actorId="a",authority="broker")


def rule(action,benefit):
    return dict(actionId=action,resourceId="slot",units=1,version=1,duration=2,agreementOnly=True,
                effects=[dict(needId=benefit,delta=10),dict(needId="reserve",delta=-1)])


def prepare(g,actions,levels=(90,100),broken=False,host=False,cost=0):
    for n in ("access","security","reserve"):
        g.call("defineNeed",needId=n,capacity=100,decay=0)
    g.call("defineResource",resourceId="slot",capacity=20)
    g.call("supplyTarget",targetId="desk",resourceId="slot",units=12,revision=1)
    terms=[]
    for n,action in zip(("access","security"),actions):
        g.call("defineAction",**rule(action,n),cost=cost)
        terms.append(dict(termId=n,actionId=action,version=1,targetId="desk",start=0,end=6))
    g.call("defineAction",actionId="other",resourceId="slot",units=1,version=1,duration=1,
           effects=[dict(needId="reserve",delta=1)])
    g.call("setupAutonomy",execution="host" if host else "sim",sites=[dict(siteId="s",neighbors=[],targets=["desk"])])
    for who in "ab":
        g.call("bindActor",actorId=who,hostKey=who,kind=actions[0],capabilities=["witness"])
        for n,v in zip(("access","security","reserve"),(*levels,100)):
            g.call("addNeed",actorId=who,needId=n,level=v if who=="a" else 100)
        g.call("enrollActor",actorId=who,home="s",threshold=95)
    g.call("recordSocial",eventId="private",tick=0,actorId="a",kind="see",
           subject="hidden",predicate="word",value="violet",private=True,until=10)
    if broken: betray(g)
    return key|dict(other="b",expires=4,terms=terms)


def betray(g):
    g.call("recordSocial",eventId="promise",tick=0,actorId="b",other="a",kind="promise")
    g.call("recordSocial",eventId="broken",tick=0,actorId="b",other="a",kind="broken",reference="promise")


def consider(g,offer,want):
    k={n:offer[n] for n in key}
    assert g.call("submitOffer",**offer)["applied"]
    assert not g.call("submitOffer",**offer)["applied"]
    decision=g.call("considerOffer",**k)
    assert decision==g.call("considerOffer",**k)
    assert decision["decision"]==want,decision
    assert set(decision)<=set("proposalId revision actorId other tick expires decision reason termId token".split())
    assert decision["reason"] in ("unsuitable","unavailable","alternative","suitable")
    assert not any(secret in json.dumps(decision) for secret in ("violet","promise","trust","reserve","private"))
    if want in ("decline","defer"):
        assert not decision.get("termId") and not decision.get("token")
        return
    assert decision["termId"]==offer["terms"][int(want=="counter")]["termId"]
    return k|dict(termId=decision["termId"],token=decision["token"],approved=True)


def units(g):
    stock=g.call("behaviorStatus",targetId="desk")["stock"]
    return stock["units"],stock["reserved"]


def test(root,actions):
    for mode in ("accept","counter","decline","broken","busy"):
        path=root/(actions[0]+mode+".sim")
        with GameConnection(cfg,path) as g:
            offer=prepare(g,actions,dict(counter=(100,90),decline=(100,100)).get(mode,(90,100)),mode=="broken")
            duty=dict(actorId="a",goalId="manual",authority="group",revision=1,actionId="other",
                      start=1,end=3,importance=40,period=5)
            if mode=="busy":
                g.call("setCommitment",**duty)
                offer["terms"]=[t|dict(start=6,end=9) for t in offer["terms"]]
            denied(g,"submitOffer",**(offer|dict(terms=offer["terms"]*5)))
            denied(g,"submitOffer",**(offer|dict(terms=[offer["terms"][0]]*2)))
            denied(g,"setCommitment",**(duty|dict(actionId=actions[0])))
            r=consider(g,offer,dict(broken="decline",busy="defer").get(mode,mode))
            assert units(g)==(12,0)
            if r: second=consider(g,offer|dict(proposalId="second"),mode)
            g.call("save")
        original=path.read_bytes()
        with GameConnection(cfg,path) as g:
            if not r:
                if mode!="busy":
                    step(g,7)
                    assert units(g)==(12,0)
                continue
            assert g.call("offerStatus",**key)["status"]==mode
            denied(g,"authorizeOffer",**(r|dict(token="lost")))
            denied(g,"authorizeOffer",**(r|dict(termId="security" if mode=="accept" else "access")))
            assert g.call("authorizeOffer",**r)["applied"]
            assert not g.call("authorizeOffer",**r)["applied"]
            denied(g,"authorizeOffer",**second)
            denied(g,"setCommitment",**duty)
            denied(g,"defineAction",**(rule(actions[int(mode=="counter")],r["termId"])|dict(version=2)))
            assert len(actor(g)["goals"])==1 and units(g)==(12,0)
            g.call("save")
        active=path.read_bytes()
        runs=[]
        for budget in (1,128):
            path.write_bytes(active)
            with GameConnection(cfg,path) as g:
                assert not g.call("authorizeOffer",**r)["applied"]
                assert g.call("offerStatus",**key)["status"]=="authorized"
                runs.append(step(g,7,budget))
                assert units(g)==(11,0) and actor(g)["goals"][0]["fulfilled"]==0
                assert actor(g)["goals"][0]["rule"]["actionId"]==actions[int(mode=="counter")]
                g.call("save")
            with GameConnection(cfg,path) as g:
                assert not g.call("authorizeOffer",**r)["applied"] and units(g)==(11,0)
        assert runs[0]==runs[1]
        if mode=="counter": continue
        for change in ("revise","expire","withdraw","veto","trust","replace"):
            path.write_bytes(original)
            with GameConnection(cfg,path) as g:
                if change=="revise":
                    g.call("submitOffer",**(offer|dict(revision=2,terms=offer["terms"][::-1])))
                    denied(g,"authorizeOffer",**(r|dict(revision=2)))
                if change=="expire":
                    step(g,4)
                    assert g.call("offerStatus",**key)["status"]=="expired"
                if change=="withdraw": g.call("withdrawOffer",**key)
                if change=="veto": g.call("authorizeOffer",**(r|dict(approved=False)))
                if change=="trust": betray(g)
                if change=="replace":
                    g.call("defineResource",resourceId="new_slot",capacity=20)
                    g.call("defineAction",**(rule(actions[0],"access")|dict(version=2,resourceId="new_slot")))
                g.call("save")
            if change=="trust":
                parked=root/"parked.json"
                parked.write_text(json.dumps(base))
                with GameConnection(parked,path) as g:
                    denied(g,"authorizeOffer",**r)
            with GameConnection(cfg,path) as g:
                denied(g,"authorizeOffer",**r)
                step(g,7)
                assert not actor(g).get("goals") and units(g)==(12,0)
    print("PASS",actions,"accept, counter, decline, defer, trust, privacy, recheck, veto, conflict, replay")


def adversarial(root):
    actions=("shift","assist")
    tokens=[]
    for branch in ("p","parallel"):
        with GameConnection(cfg,root/(branch+".sim")) as g:
            offer=prepare(g,actions,host=True)
            approval=consider(g,offer|dict(proposalId=branch),"accept")
            g.call("authorizeOffer",**approval)
            step(g,2)
            tokens.append(actor(g)["step"]["token"])
            if branch=="parallel":
                denied(g,"respondAutonomy",actorId="a",token=tokens[0],success=True)
    assert tokens[0]!=tokens[1]
    with GameConnection(cfg,root/"first.sim") as g:
        original=consider(g,prepare(g,actions,host=True),"accept")
    with GameConnection(cfg,root/"second.sim") as g:
        new=consider(g,prepare(g,actions,host=True,cost=1),"accept")
        assert new["token"]!=original["token"]
        denied(g,"authorizeOffer",**original)
        g.call("authorizeOffer",**new)
        step(g,7)
        pending=actor(g)["step"]
        assert units(g)==(12,1)
        reply=dict(actorId="a",token=pending["token"])
        denied(g,"respondAutonomy",**reply,success=True)
        g.call("respondAutonomy",**reply,success=False)
        assert units(g)==(12,0)
    print("PASS definition-bound consent and late host rejection without charge")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as temp:
        root=Path(temp)
        with ZipFile(sys.argv[1]) as z:z.extractall(root)
        sys.path.insert(0,temp)
        from client import GameConnection
        cfg=root/"config.json"
        cfg.write_text(json.dumps(base|dict(enable=base["enable"]+["social","memory"],
                                           provides=base["provides"]+["witnesses"])))
        adversarial(root)
        for actions in (("research","monitor"),("exchange","shelter")): test(root,actions)
