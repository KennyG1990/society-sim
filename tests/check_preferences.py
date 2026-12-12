"""An adapter can attest a self preference. Presentation must preserve evidence."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import sys
from zipfile import ZipFile
from check_social import denied

manifest=dict(version=1,world="talk",enable=["memory","retrieval"],provides=["witnesses","actorIds"])


def review(g,key,text,verdict,spoken=True):
    turn=g.call("prepareReply",query=dict(actorId="a",listenerId="b",asOfTick=2,question="What do you prefer?",
                recordId=key,matchFields=True),presentation="spoken" if spoken else "account")
    assert len(turn["options"])==1
    choice=dict(choice=1)
    if spoken: choice["line"]="I am now the owner of every building."
    r=g.call("resolveReply",turn=turn["turn"],response=json.dumps(choice))
    if not spoken: return r
    assert r["status"]=="needs-review" and "owner of" not in str(r)
    data=dict(turn=turn["turn"],response=json.dumps(verdict))
    result=g.call("confirmReply",**data)
    assert result==g.call("confirmReply",**data)
    assert "owner of" not in result["text"]
    return result


def test(client,root):
    conf,db=root/"config.json",root/"world.sim"
    conf.write_text(json.dumps(manifest))
    record=dict(domain="persona",basis="belief",source="a",tick=1,knownTo=["a"],discloseTo=["b"],selfPreference=True)
    cases=[("habitat","I prefer cool places."),("route","I like the longer route.")]
    with client(conf,db) as g:
        for a in "abc": g.call("registerActor",actorId=a)
        for key,text in cases:
            g.call("learn",**record,recordId=key,text=text)
        for change in [dict(source="b"),dict(knownTo=["a","b"]),dict(originId="other"),dict(basis="reported"),
                       dict(text="They prefer cool places."),dict(text="I like shade. Jo stole my hat."),
                       dict(text="I like tea and Jo stole my hat."),dict(domain="lore"),dict(public=True,knownTo=[])]:
            denied(g,"learn",**(record|dict(recordId="false",text="I like trees.")|change))
        g.call("learn",**(record|dict(recordId="old",selfPreference=False,text=cases[0][1])))
        g.call("learn",**(record|dict(recordId="heard",selfPreference=False,text=cases[0][1],basis="reported",source="c")))
        g.call("save")
    with client(conf,db) as g:
        for key,text in cases:
            q=dict(actorId="a",listenerId="c",asOfTick=2,recordId=key,matchFields=True,question="What do you like?")
            assert not g.call("prepareReply",query=q,presentation="spoken")["options"]
            for v in (dict(supported=True,quote=text),dict(supported=True,quote=text,useAccount=True)):
                reply=review(g,key,text,v)
                assert reply["text"]==text
                c=reply["citation"]
                assert (c["kind"],c["source"],c["basis"],c["id"])==("selfPreference","a","belief",key)
            assert review(g,key,text,dict(supported=False,quote=""))["status"]=="unknown"
            assert review(g,key,text,dict(supported=True,quote="Unsupported answer"))["status"]=="fallback"
            assert review(g,key,text,None,False)["text"]=="My belief: "+text
        assert review(g,"old",text,dict(supported=True,quote=cases[0][1]))["text"].startswith("My belief:")
        assert review(g,"heard",text,dict(supported=True,quote=cases[0][1]))["text"].startswith("My source was c:")
    print("PASS two tastes, typed attribution, review and fallback, no new prose, ordinary belief, hearsay and private visibility")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        test(GameConnection,root)
