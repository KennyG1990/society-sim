"""Offline contract, disclosure and rewind tests for the distributable dialogue API."""
import argparse
import json
import shutil
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"examples/modules"))
from client import GameConnection
from sourced_dialogue import ask


def rejected(fn):
    try:
        fn()
    except ValueError:
        return
    raise AssertionError("Expected invalid request to be rejected")


def run(dotnet, folder):
    config = ROOT/"examples/modules/context.json"
    save = folder/"campaign.sim"
    early_save = folder/"earlier.sim"
    base = dict(actorId="clerk",listenerId="visitor",asOfTick=12,question="What did people say about the sash?")
    def exact(game, domain, id_, **fields):
        q = {k:base[k] for k in ("actorId","listenerId","asOfTick")}
        return game.call("readAccount",**(q|fields),record=dict(domain=domain,id=id_))
    def prepare(game, **fields):
        return game.call("prepareReply", presentation="sourced",query=base|fields)
    def resolve(game, turn, outcome, choices):
        return game.call("resolveReply",turn=turn["turn"],response=json.dumps(dict(outcome=outcome,choices=choices)))
    def evaluate(game, turn, outcome, choices):
        response = json.dumps(dict(outcome=outcome,choices=choices))
        pending = game.call("resolveReply",turn=turn["turn"],response=response)
        assert pending["status"]=="needs-review" and "clauses" not in pending and pending["text"]=="I don't know."
        verdict = json.dumps(dict(choices=choices,disagree=outcome=="disagreement",direct=outcome=="confirmed"))
        answer = game.call("confirmReply",turn=turn["turn"],response=verdict)
        assert answer == game.call("confirmReply",turn=turn["turn"],response=verdict)
        assert answer == game.call("resolveReply",turn=turn["turn"],response=response)
        rejected(lambda: game.call("confirmReply",turn=turn["turn"],response="{}"))
        return answer
    with GameConnection(config,save,dotnet) as g:
        for actor in ("clerk","visitor","third"): g.call("registerActor",actorId=actor)
        for source,side in (("Bea","east"),("Niko","west")):
            g.call("learn",recordId=source,domain="gossip",basis="reported",source=source,tick=5,
                   text=source+" said the sash was in the "+side+" locker.",knownTo=["clerk"])
        g.call("learn",recordId="expires",domain="private",basis="reported",source="Uma",tick=6,untilTick=8,
               text="The sash is violet.",knownTo=["clerk"],discloseTo=["visitor"])
        absent=exact(g,"gossip","missing")
        assert absent == exact(g,"private","expires",listenerId="third",asOfTick=7)
        assert absent == exact(g,"private","expires",asOfTick=8) == exact(g,"gossip","Bea",asOfTick=4)
        assert absent == exact(g,"other","Bea") == exact(g,"gossip","Bea",actorId="third")
        assert absent == exact(g,"private","expires",listenerId=None,asOfTick=7)
        assert exact(g,"private","expires",asOfTick=7)["citation"]["source"]=="Uma"
        rejected(lambda:exact(g,"memory","id",listenerId="missing"))
        turns=prepare(g)
        choices=[o["choice"] for o in turns["options"]]
        assert len(choices)==2
        reply=evaluate(g,turns,"disagreement",choices)
        assert {c["citation"]["source"] for c in reply["clauses"]}=={"Bea","Niko"}
        follow=prepare(g,question="And what did she tell you?",followUpTo=turns["turn"])
        payload=json.loads(follow["messages"][1]["content"])
        assert payload["precedingTopic"]==base["question"] and all(x["inPreviousAnswer"] for x in payload["accounts"])
        resolve(g,follow,"accounts",[1])
        next_turn=prepare(g,question="What happened later?",followUpTo=follow["turn"])
        data=json.loads(next_turn["messages"][1]["content"])
        assert data["lastQuestion"]=="And what did she tell you?" and sum(a.get("inPreviousAnswer",False) for a in data["accounts"])==1
        for changes in (dict(listenerId="third"),dict(actorId="third"),dict(asOfTick=9)):
            rejected(lambda: prepare(g,followUpTo=turns["turn"],**changes))
        rejected(lambda:prepare(g,followUpTo=next_turn["turn"]))
        expired=prepare(g,question="violet",asOfTick=7,recordId="expires")
        resolve(g,expired,"accounts",[1])
        new=prepare(g,asOfTick=8,question="What more?",followUpTo=expired["turn"])
        assert all(o["account"]["id"]!="expires" for o in new["options"]) and "The sash is violet." not in json.dumps(new["messages"])
        for raw in ('{"outcome":"accounts","choices":[0]}','{"outcome":"confirmed","choices":[1]}',
                    '{"outcome":"disagreement","choices":[1,1]}','{"outcome":"unknown","choices":[1]}',
                    '{"outcome":"accounts","choices":[1],"text":"forged"}','{"outcome":"accounts","outcome":"unknown"}'):
            receipt=g.call("resolveReply",turn=prepare(g)["turn"],response=raw)
            assert receipt["status"]=="fallback" and "clauses" not in receipt
        for invalid in ('{"choices":[1,2],"disagree":true,"direct":true}', '{"choices":[1],"disagree":false,"direct":true}',
                        '{"choices":[1,1],"disagree":true,"direct":false}', '{"choices":[1],"disagree":true,"direct":false}',
                        '{"choices":[1],"direct":false,"direct":false}'):
            turn=prepare(g)
            assert resolve(g,turn,"accounts",[1,2])["status"]=="needs-review"
            result=g.call("confirmReply",turn=turn["turn"],response=invalid)
            assert result["status"]=="fallback" and "clauses" not in result
        wrong=g.call("prepareReply",query=base,presentation="sourced",intent="confirm")
        assert resolve(g,wrong,"accounts",[1])["status"]=="fallback"
        wrong=g.call("prepareReply",query=base,presentation="sourced",intent="compare")
        assert resolve(g,wrong,"accounts",[1])["status"]=="fallback"
        rejected(lambda:g.call("prepareReply",query=base,presentation="spoken",intent="confirm"))
        def offline(_):
            raise TimeoutError("synthetic provider timeout")
        assert ask(g,offline,query=base)["status"]=="unavailable"
        assert ask(g,lambda _:None,query=base)["status"]=="fallback"
        assert ask(g,lambda _:1/0,query=base|dict(actorId="third"))["status"]=="unknown"
        g.call("save")
        shutil.copyfile(save,early_save)
        g.call("observe",eventId="opened",tick=20,text="I found the sash inside the west locker.",witnesses=["clerk"])
        assert exact(g,"memory","opened")==absent and exact(g,"memory","opened",asOfTick=20,actorId="third")==absent
        assert exact(g,"memory","opened",asOfTick=20)["citation"]["id"]=="opened"
        many=prepare(g,question="sash",asOfTick=20)
        keys={o["account"]["id"]:o["choice"] for o in many["options"]}
        resolve(g,many,"accounts",[keys["Bea"],keys["Niko"]])
        invented=json.dumps(dict(choices=[keys["opened"]],direct=True,disagree=False))
        withheld=g.call("confirmReply",turn=many["turn"],response=invented)
        assert withheld["status"]=="unknown" and "clauses" not in withheld
        small=prepare(g,asOfTick=20,question="sash")
        # Invalid confirmation cannot be replayed as an approved event.
        rejected(lambda:g.call("confirmReply",turn=small["turn"],response=invented))
        found=prepare(g,asOfTick=20,recordId="opened",question="Which one did you observe?",followUpTo=turns["turn"])
        assert evaluate(g,found,"confirmed",[1])["clauses"][0]["citation"]["id"]=="opened"
        bad=prepare(g,asOfTick=20,recordId="opened")
        resolve(g,bad,"confirmed",[1])
        assert g.call("confirmReply",turn=bad["turn"],response='{"choices":[],"disagree":false,"direct":false}')["status"]=="unknown"
        ticket=g.call("beginContext",query=base|dict(recordId="Bea"),provider="player2-desktop")["ticket"]
        deadline=monotonic()+3
        while g.call("contextStatus",ticket=ticket)["state"]=="working":
            assert monotonic()<deadline
            sleep(.005)
        g.call("configure",**json.loads(config.read_text()))
        rejected(lambda:g.call("prepareReply",contextTicket=ticket,presentation="sourced"))
        rejected(lambda:prepare(g,followUpTo=found["turn"]))
        g.call("save")
    with GameConnection(config,save,dotnet) as g:
        assert exact(g,"memory","opened",asOfTick=20)["text"]=="I found the sash inside the west locker."
        rejected(lambda:prepare(g,followUpTo=found["turn"]))
    with GameConnection(config,early_save,dotnet) as g:
        assert exact(g,"memory","opened",asOfTick=20)==absent and exact(g,"gossip","Bea")["status"]=="account"
    print("PASS: source comparison, confirmation, exact reads, follow-ups, expiry, boundaries, provider failure, restart and rewind.")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--dotnet",default="dotnet")
    with TemporaryDirectory() as temp: run(parser.parse_args().dotnet,Path(temp))
