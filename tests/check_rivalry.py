"""One observer's competition changes one choice. Old hearsay remains history."""
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from check_social import denied
from check_commerce import trade


def event(g,uid,who,kind,tick=0,**fields):
    data=dict(eventId=uid,tick=tick,actorId=who,kind=kind,**fields)
    assert g.call("recordSocial",**data)["applied"]
    assert not g.call("recordSocial",**data)["applied"]


def game(name,modules):
    cfg=root/(name+".json")
    cfg.write_text(json.dumps(dict(version=1,world=name,enable=["identity","social",*modules],
        provides=["actorIds","accountIds","openingBalances","opportunities","actionOutcomes"])))
    return cfg,cfg.with_suffix(".sim")


def bind(g):
    for a in "abcd":
        g.call("bindActor",actorId=a,hostKey=a,kind="person",capabilities=["witness"])


def relay(mode):
    pair=game("relay"+mode,["behavior"])
    with GameConnection(*pair) as g:
        bind(g)
        g.call("defineNeed",needId="n",capacity=10,decay=0)
        g.call("setupAutonomy",sites=[dict(siteId="s",targets=[],neighbors=[])])
        for who in "bc":
            g.call("addNeed",actorId=who,needId="n",level=10)
        event(g,"first","a","see",subject="bin",predicate="availability",value="empty")
        event(g,"ab","a","tell",other="b",reference="first")
        g.call("advanceAutonomy",until=1,budget=8,batch=1)
        if mode!="unchanged":
            event(g,"check","b","see",1,subject="bin",predicate="availability",value="full",private=mode=="private")
        for who in "bc":
            event(g,"talk"+who,who,"talk",1,value="on")
            g.call("enrollActor",actorId=who,home="s")
        g.call("save")
    with GameConnection(*pair) as g:
        g.call("advanceAutonomy",until=1,budget=8,batch=2)
        reports=g.call("socialStatus",actorId="c")["reports"]
        assert [r["origin"] for r in reports]==dict(unchanged=["first"],corrected=["check"],private=[])[mode],reports
        assert not g.call("socialStatus",actorId="d")["reports"]
        assert g.call("socialStatus",actorId="b")["reports"][0]["origin"]=="first"
        print("PASS relay",mode,len(reports))


def contest(mode):
    pair=game("choice"+mode,["commerce","economy"])
    with GameConnection(*pair) as g:
        bind(g)
        for who in "abcd": g.call("openAccount",account=who,currency="c",amount=10)
        for who in "bc":
            trade(g,"lot"+who,"stock",who,site="s",units=2,good="y")
            trade(g,"offer"+who,"offer",who,reference="lot"+who,units=2,price=4)
        event(g,"circle","a","found",subject="guild")
        event(g,"joined","b","join",subject="guild")
        event(g,"outside","c","found",subject="other")
        who,target=("b","a") if mode=="reverse" else ("a","b")
        event(g,"match",who,"contest",subject="guild",other=target,private=True)
        start=dict(actorId=who,kind="rival",tick=0,other=target,subject="guild",reference="match")
        for patch in (dict(reference="missing"),dict(subject="other"),dict(other="c"),dict(actorId="d")):
            denied(g,"recordSocial",eventId="wrong",**(start|patch))
        if mode!="neutral":
            event(g,"contest",who,"rival",other=target,subject="guild",reference="match")
            denied(g,"recordSocial",eventId="twice",**start)
        event(g,"guest","d","join",subject="guild")
        g.call("save")
    with GameConnection(*pair) as g:
        if mode=="resolve": event(g,"peace","a","standDown",reference="contest")
        if mode=="retract": event(g,"correct","a","withdraw",reference="match")
        if mode=="leave":
            event(g,"out","b","leave",subject="guild")
            event(g,"back","b","join",subject="guild")
        if mode in ("resolve","retract","leave"):
            denied(g,"recordSocial",eventId="old",**start)
        view=g.call("socialStatus",actorId="a")
        assert not g.call("socialStatus",actorId="d")["reports"]
        assert all(e["trust"]==50 and e["affinity"]==0 for e in view["relationships"])
        assert [e["other"] for e in view["relationships"] if e.get("rivalry")]==(["b"] if mode=="active" else [])
        trade(g,"order","buy","a",other="d",good="y",units=1,price=4,site="s",due=5)
        assert g.call("tradeStatus")["orders"][0]["seller"]==("c" if mode=="active" else "b")
        g.call("save")
    with GameConnection(*pair) as g:
        assert g.call("socialStatus",actorId="a")==view
        print("PASS choice",mode,g.call("tradeStatus")["orders"][0]["seller"],pair[1].stat().st_size)


def distinct():
    pair=game("distinct",["behavior"])
    with GameConnection(*pair) as g:
        bind(g)
        g.call("defineNeed",needId="n",capacity=10,decay=0)
        g.call("setupAutonomy",sites=[dict(siteId=s,targets=[],neighbors=[]) for s in ("s","far")])
        for who in "abcd":
            g.call("addNeed",actorId=who,needId="n",level=10)
            g.call("enrollActor",actorId=who,home="far" if who=="d" else "s")
            event(g,"in"+who,who,"found" if who=="a" else "join",subject="g")
        denied(g,"recordSocial",actorId="a",tick=0,eventId="absent",other="d",kind="contest",subject="g")
        event(g,"ab","a","contest",subject="g",other="b")
        event(g,"ac","a","tell",other="c",reference="ab")
        denied(g,"recordSocial",actorId="c",tick=0,eventId="hearsay",other="b",kind="rival",reference="ab",subject="g")
        event(g,"ca","c","contest",subject="g",other="a")
        event(g,"open","c","see",subject="g",predicate="contest",value="open")
        event(g,"r","c","rival",subject="g",other="a",reference="ca")
        g.call("save")
    with GameConnection(*pair) as g:
        edge=g.call("socialStatus",actorId="c")["relationships"][0]
        assert edge["trust"]==50 and edge["rivalry"]["observation"]=="ca"
        print("PASS contact, no hearsay or honesty loss across separate contests")


def recorded():
    pair=game("archive",["economy","institutions"])
    with GameConnection(*pair) as g:
        bind(g)
        for a in "abc":
            g.call("openAccount",account=a,currency="c",amount=5)
            event(g,"in"+a,a,"found" if a=="a" else "join",subject="g")
            if a!="a": event(g,"vote"+a,a,"support",subject="g",other="a")
        g.call("openAccount",account="fund",currency="c",amount=0)
        g.call("govern",actorId="a",eventId="charter",group="g",tick=0,kind="charter",account="fund",site="hub")
        event(g,"ab","a","contest",subject="g",other="b")
        g.call("govern",actorId="a",eventId="record",group="g",tick=0,kind="archive",reference="ab")
        g.call("save")
    with GameConnection(*pair) as g:
        g.call("govern",actorId="c",eventId="read",group="g",tick=0,kind="study",reference="record")
        denied(g,"recordSocial",actorId="c",eventId="bad",tick=0,kind="rival",reference="ab",other="b",subject="g")
        g.call("save")
    with GameConnection(*pair) as g:
        assert g.call("socialStatus",actorId="c")["reports"][0]["channel"]=="archive"
        print("PASS archive readable after reopen without inherited rivalry")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(tmp)
        sys.path.insert(0,tmp)
        from client import GameConnection
        for mode in ("unchanged","corrected","private"): relay(mode)
        distinct()
        recorded()
        for mode in ("neutral","active","reverse","resolve","retract","leave"): contest(mode)
