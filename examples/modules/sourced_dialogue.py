"""Game adapter for source-backed NPC replies. Python 3, no SDK or provider required."""
import argparse
import json
from pathlib import Path
from client import GameConnection


def ask(game, complete, *, query=None, context_ticket=None, intent="auto"):
    """complete(messages) returns the hosted provider's final assistant text as a string.

    Run off the rendering thread. For semantic search pass the completed ticket instead of query.
    Keep the returned turn for a follow-up with the same speaker and listener.
    """
    if (query is None) == (context_ticket is None):
        raise ValueError("Supply a query or a completed context ticket.")
    source = {"query": query} if query is not None else {"contextTicket": context_ticket}
    turn = game.call("prepareReply", presentation="sourced", intent=intent, **source)
    def content(messages, limit):
        try:
            value = complete(messages)
        except OSError:
            return None
        return value if isinstance(value, str) and len(value) <= limit else ""

    unavailable = dict(turn=turn["turn"], status="unavailable", reason="provider-unavailable", text="I don't know.")
    response = content(turn["messages"], 4096) if turn["needsModel"] else '{"outcome":"unknown","choices":[]}'
    if response is None:
        return unavailable
    result = game.call("resolveReply", turn=turn["turn"], response=response)
    if result["status"] == "needs-review":
        verdict = content(result["reviewMessages"], 8192)
        if verdict is None:
            return unavailable
        result = game.call("confirmReply", turn=turn["turn"], response=verdict)
    return result


def demo(dotnet):
    with GameConnection(Path(__file__).with_name("context.json"), dotnet=dotnet) as game:
        for actor in ("clerk", "visitor"):
            game.call("registerActor", actorId=actor)
        for tick, source, side in [(10, "Bea", "east"), (20, "Niko", "west")]:
            game.call("learn", recordId=source.lower(), domain="gossip", basis="reported", source=source, tick=tick,
                      text=f"{source} told me the sash was in the {side} locker.", knownTo=["clerk"])
        query = dict(actorId="clerk", listenerId="visitor", question="What did Bea and Niko each say about the sash?", asOfTick=20)
        # Offline protocol example: the two seeded accounts are the only candidates. A game supplies a hosted chat adapter here.
        def demo_selection(messages):
            packet = json.loads(messages[-1]["content"])
            if "records" in packet:
                return json.dumps(dict(choices=[r["n"] for r in packet["records"] if r["candidate"]], disagree=True, direct=False))
            accounts = packet["accounts"]
            return json.dumps(dict(outcome="disagreement", choices=[a["n"] for a in accounts]))
        both = ask(game, demo_selection, query=query, intent="compare")
        assert {c["citation"]["source"] for c in both["clauses"]} == {"Bea", "Niko"}
        print(both["text"])
        game.call("observe", eventId="opened", tick=30, witnesses=["clerk"], text="I opened the west locker and found the sash.")
        record = game.call("readAccount", actorId="clerk", listenerId="visitor", asOfTick=30, record=dict(domain="memory", id="opened"))
        assert record["citation"]["id"] == "opened"
        print(record["text"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    demo(parser.parse_args().dotnet)
