"""Same tick replacement, delayed results, audience isolation and non-persistence."""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import sys
from check_preferences import manifest
from check_social import denied


def run(name,first,next_text):
    slot=root/(name+".sim")
    audience=dict(actorId="a",listenerId="b")
    q=audience|dict(question="What is the current status?",domain="turn",asOfTick=7)
    exact=q|dict(recordId="now",matchFields=True)
    def pick(g,prompt,spoken=False):
        return g.call("resolveReply",turn=prompt["turn"],response=json.dumps(dict(choice=1,line=first) if spoken else dict(choice=1)))
    with GameConnection(path,slot) as g:
        for who in "abc": g.call("registerActor",actorId=who)
        g.call("learn",recordId="legacy",domain="turn",basis="reported",source="old",knownTo=["a"],tick=4,text="Current status outdated.")
        assert g.call("searchContext",**q)["hits"][0]["evidence"]["id"]=="legacy"
        g.call("learn",recordId="now",domain="lore",basis="canon",source="book",knownTo=["a"],tick=4,text="Durable sentence.")
        g.call("save")
        original=slot.read_bytes()
        status=g.call("turnContextStatus",**audience)
        r=audience|dict(sessionId=status["sessionId"],revision=1,tick=7,facts=[dict(id="now",source="sensor",text=first)])
        assert g.call("replaceTurnContext",**r)["applied"]
        assert not g.call("replaceTurnContext",**r)["applied"]
        done=g.call("prepareReply",query=q)
        assert len(done["options"])==1 and "outdated" not in str(done)
        assert pick(g,done)["citation"]["text"]==first
        pending=g.call("prepareReply",query=q,presentation="spoken")
        assert pick(g,pending,True)["status"]=="needs-review"
        late=g.call("prepareReply",query=q)
        # Exact lookups take the local path even if hosted credentials are configured.
        ticket=g.call("beginContext",query=exact,provider="openrouter")["ticket"]
        changed=r|dict(revision=2,facts=[dict(id="now",source="sensor",text=next_text)])
        for change in [dict(revision=1),dict(revision=3),dict(tick=6),dict(facts=r["facts"]*2),
                       dict(facts=[dict(id="x",text="z"*513,source="sensor")])]:
            denied(g,"replaceTurnContext",**(changed|change))
        assert g.call("replaceTurnContext",**changed)["applied"]
        denied(g,"contextStatus",ticket=ticket)
        denied(g,"prepareReply",contextTicket=ticket)
        denied(g,"resolveReply",turn=late["turn"],response='{"choice":1}')
        denied(g,"confirmReply",turn=pending["turn"],response=json.dumps(dict(supported=True,quote=first)))
        follow=q|dict(question="And now?",followUpTo=done["turn"])
        current=g.call("prepareReply",query=follow)
        assert first not in str(current) and next_text in str(current)
        assert pick(g,current)["citation"]["snapshotRevision"]==2
        spoken=g.call("prepareReply",query=follow,presentation="spoken")
        draft=json.dumps(dict(choice=1,line="The sensor says "+first))
        review=g.call("resolveReply",turn=spoken["turn"],response=draft)
        assert first not in str(review)
        result=g.call("confirmReply",turn=spoken["turn"],response=json.dumps(dict(supported=True,quote=next_text)))
        assert next_text in result["text"] and first not in result["text"]
        assert g.call("searchContext",**follow)["hits"][0]["evidence"]["text"]==next_text
        assert g.call("compileContext",**follow)["evidence"][0]["text"]==next_text
        for changes in [dict(actorId="c"),dict(listenerId="c"),dict(listenerId=None),dict(asOfTick=8),dict(asOfTick=6)]:
            assert not g.call("searchContext",**(exact|changes))["hits"]
        denied(g,"prepareReply",query=follow|dict(listenerId="c"))
        assert g.call("searchContext",**(exact|dict(domain="lore")))["hits"][0]["evidence"]["text"]=="Durable sentence."
        g.call("save")
        assert slot.read_bytes()==original
        g.call("replaceTurnContext",**(changed|dict(revision=3,facts=[])))
        assert not g.call("prepareReply",query=follow)["options"]
        g.call("configure",**manifest)
        denied(g,"replaceTurnContext",**r)
    with GameConnection(path,slot) as g:
        assert not g.call("compileContext",**exact)["evidence"]
        assert g.call("turnContextStatus",**audience)["revision"]==0
        denied(g,"replaceTurnContext",**r)
        denied(g,"prepareReply",query=follow)
    print("PASS",name,"same-tick replacement, follow-up, late review and ticket, listeners, exact bytes, reconfiguration and reopen")


if __name__=="__main__":
    if not __debug__: raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root=Path(tmp)
        with ZipFile(sys.argv[1]) as z: z.extractall(root)
        sys.path.insert(0,tmp)
        from client import GameConnection
        path=root/"talk.json"
        path.write_text(json.dumps(manifest))
        run("organism","Current status resting.","Current status foraging.")
        run("vehicle","Current status available.","Current status occupied.")
