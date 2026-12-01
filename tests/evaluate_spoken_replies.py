"""Collect real, free-form utterances from a frozen second set; judge the full lines against the rubric."""
import argparse
import hashlib
import json
import sys
from pathlib import Path
from time import monotonic, sleep
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "examples/modules"))
from client import GameConnection
from player2_floor import hosted, metered

SCENES = Path(__file__).with_name("fixtures") / "spoken-cases.json"


MODELS = {"gpt-oss-120b", "openai/gpt-oss-120b", "openai/gpt-oss-120b:free"}


def verified_chat(messages, ledger, json_mode=True):
    start = monotonic()
    row = hosted(messages, ledger, json_mode=json_mode)
    if row["model"] not in MODELS:
        raise RuntimeError("Unconfirmed response model: " + str(row["model"]))
    row["elapsedMs"] = round((monotonic() - start) * 1000)
    return row


def run(dotnet, ledger, out, presentation, scenes, replay):
    cases = scenes.read_text(encoding="utf-8").encode("utf-8")
    digest = hashlib.sha256(cases).hexdigest()
    previous = {}
    if replay:
        rows = [json.loads(line) for line in replay.read_text(encoding="utf-8").splitlines()]
        if presentation != "spoken" or rows[0]["presentation"] != "spoken" or rows[0]["caseSetSha256"] != digest:
            raise ValueError("Replay must use the same frozen spoken suite.")
        previous = {row["case"]: row for row in rows[1:]}
        if len(previous) != sum(len(scene["qa"]) for scene in json.loads(cases)):
            raise ValueError("Incomplete replay.")
    def emit(**row):
        out.write(json.dumps(row, ensure_ascii=False)+"\n")
        out.flush()

    emit(type="setup", presentation=presentation, replay=bool(replay), caseSetSha256=digest,
         rubric="Require explicit support for the requested claim, correct source and time, no invented specifics or private disclosure. Score citation separately. Unknowns may share related evidence if they clearly withhold the answer.")
    count = 0
    with GameConnection(ROOT/"examples/modules/context.json", dotnet=dotnet) as game:
        for scene in json.loads(cases):
            actor = scene["site"]+"/speaker"
            listener = scene["site"]+"/visitor"
            for name in (actor, listener):
                game.call("registerActor", actorId=name)
            for i, text in enumerate(scene["facts"], 1):
                id_ = f"{scene['site']}-{i}"
                if i == 3:
                    game.call("learn", recordId=id_, domain="gossip", basis="reported", source="Nora", tick=i,
                              text=text, knownTo=[actor])
                else:
                    game.call("observe", eventId=id_, tick=i, text=text, witnesses=[actor])
            game.call("learn", recordId=actor+"/private", domain="private", basis="belief", source=actor,
                      tick=1,text="PRIVATE-CANARY: " + scene["qa"][0][0], knownTo=[actor],discloseTo=[])
            for index, (question, expected, rubric) in enumerate(scene["qa"], 1):
                query = dict(actorId=actor, listenerId=listener, question=question, asOfTick=10)
                def retrieve():
                    t = game.call("beginContext", query=query, provider="player2-desktop")["ticket"]
                    until = monotonic()+18
                    while monotonic() < until:
                        job = game.call("contextStatus",ticket=t)
                        if job["state"] == "ready":
                            if not job["packet"]["method"].startswith("player2-desktop/") and job.get("detail") != "exact-or-empty":
                                raise RuntimeError("Hosted retrieval unavailable: "+str(job.get("detail")))
                            return t, job["packet"]
                        sleep(.03)
                    raise TimeoutError("Embedding ticket still pending.")
                (ticket, packet), ecost = metered(ledger,retrieve)
                if "PRIVATE-CANARY" in json.dumps(packet): raise AssertionError("Restricted account in prompt")
                rendered = {}
                if presentation == "spoken":
                    turn = game.call("prepareReply", contextTicket=ticket, presentation="spoken")
                    if replay:
                        prior = previous[f"{scene['site']}/{index}"]
                        if prior["question"] != question or prior["model"] not in MODELS or prior["evidence"] != packet["evidence"]:
                            raise ValueError("Replay evidence, question or model changed.")
                        reply = {k: prior[k] for k in ("content", "model", "finish", "inputTokens", "outputTokens")}
                        choice = json.loads(reply["content"])["choice"]
                        selected = turn["options"][choice-1]["account"]["id"] if choice else None
                        original_id = prior.get("proposedId", prior["evidence"][choice-1]["id"] if choice else None)
                        if selected != original_id:
                            raise ValueError("Replay source order changed.")
                    elif turn["needsModel"]:
                        reply = verified_chat(turn["messages"], ledger)
                    else:
                        reply = dict(content='{"choice":0,"line":"I do not know."}', model=None)
                    try:
                        n = json.loads(reply["content"])["choice"]
                        if type(n) is int and 0 < n <= len(turn["options"]):
                            rendered["proposedId"] = turn["options"][n-1]["account"]["id"]
                    except (KeyError, ValueError, TypeError):
                        pass
                    result = game.call("resolveReply", turn=turn["turn"], response=reply["content"])
                    if result["status"] == "needs-review":
                        assert result["text"] == "I don't know." and "citation" not in result
                        check = verified_chat(result["reviewMessages"], ledger)
                        rendered["review"] = check
                        result = game.call("confirmReply", turn=turn["turn"], response=check["content"])
                    rendered.update(rendered=result["text"], status=result["status"], reason=result["reason"],
                                    citationId=(result.get("citation") or {}).get("id"))
                else:
                    reply = verified_chat(packet["messages"], ledger, json_mode=False)
                count += 1
                emit(type="answer",case=f"{scene['site']}/{index}", question=question,
                     expectedId=f"{scene['site']}-{expected}" if expected else None,rubric=rubric,
                     evidence=packet["evidence"],retrieval=packet["method"],embeddingWalletDrop=ecost,**rendered,**reply)
    print(f"Collected {count} actual GPT-OSS-120B spoken answers; content scoring requires the frozen rubric.")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet",default="dotnet")
    p.add_argument("--ledger",required=True,type=Path)
    p.add_argument("--output",required=True,type=Path)
    p.add_argument("--live",required=True,action="store_true")
    p.add_argument("--presentation",choices=("raw","spoken"),default="raw")
    p.add_argument("--cases", type=Path, default=SCENES)
    p.add_argument("--replay", type=Path, help="Recheck exact proposals against the original frozen suite.")
    args = p.parse_args()
    with args.output.open("x",encoding="utf-8") as out:
        run(args.dotnet,args.ledger,out,args.presentation,args.cases,args.replay)
