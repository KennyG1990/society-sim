"""Run two portable game-host scenarios through Society Sim's JSON-lines API."""

import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection

MANIFEST = Path(__file__).with_name("context.json")


def ref(domain, record):
    return {"domain": domain, "id": record}


def card(game, record, domain, text, tick, knowers, *, source, basis="reported", **fields):
    return game.call(
        "learn",
        recordId=record,
        domain=domain,
        text=text,
        tick=tick,
        basis=basis,
        source=source,
        knownTo=knowers,
        **fields,
    )


def ids(packet):
    return [item["id"] for item in packet["evidence"]]


def park(game):
    # The game delivers the spoken promise to its participants and the shift event to its witnesses.
    game.call(
        "observe",
        eventId="shift",
        tick=2,
        text="Mara took my evening shift.",
        witnesses=["jo"],
        kind="shift",
        subject="mara",
    )
    card(game, "favor", "relationship", "I owe Mara a favor.", 3, ["jo"], source="jo", basis="belief")
    card(
        game,
        "promise",
        "conversation",
        "I promised Mara I would watch her child.",
        4,
        ["jo", "mara"],
        source="jo",
        links=[ref("memory", "shift"), ref("relationship", "favor")],
    )
    card(
        game,
        "visit",
        "location",
        "I came to the park to keep my promise.",
        6,
        ["jo"],
        source="jo",
        links=[ref("conversation", "promise")],
    )
    query = dict(
        actorId="jo", listenerId="visitor", asOfTick=6, question="Why are you in the park?", linkDepth=2
    )
    packet = game.call("compileContext", **query)
    assert ids(packet) == ["visit", "promise", "shift", "favor"], packet
    assert not ids(game.call("compileContext", **(query | {"actorId": "visitor"})))
    assert not ids(game.call("compileContext", **(query | {"asOfTick": 1})))
    # A scripted selector and reviewer exercise the reply API on the same question.
    turn = game.call("prepareReply", query=query, presentation="sourced")
    assert [o["account"]["id"] for o in turn["options"]] == ids(packet)
    draft = game.call("resolveReply", turn=turn["turn"], response='{"outcome":"accounts","choices":[1,2]}')
    assert draft["status"] == "needs-review"
    receipt = game.call(
        "confirmReply", turn=turn["turn"], response='{"choices":[1,2],"disagree":false,"direct":false}'
    )
    assert [c["citation"]["id"] for c in receipt["clauses"]] == ["visit", "promise"]
    # Exact words carry the reason. Links only establish which records were connected.
    return [item["text"] for item in packet["evidence"]]


def tensile_test(folds):
    # Tiny, authored host physics. The experiment chooses a procedure for this material.
    return 4 * folds - folds * folds


def notebook_experiment(game):
    scores = {n: tensile_test(n) for n in range(1, 5)}
    folds = max(scores, key=scores.get)
    text = f"Fold the reed strip {folds} times."
    card(game, "notebook", "lore", text, 8, [], source="inventor", basis="canon", public=True)
    game.call(
        "observe", eventId="departure", tick=9, text="The inventor left the settlement.", witnesses=["reader"]
    )
    lesson = dict(
        lessonId="reed-lesson",
        teacherId="reader",
        learnerId="apprentice",
        tick=11,
        **{"from": ref("lore", "notebook")},
    )
    first = game.call("teach", **lesson)
    replay = game.call("teach", **lesson)
    assert first["applied"] and not replay["applied"]
    return scores


def workshop(game, stock):
    # Game owns inventory, action validation and material response. The sim owns the learner's account.
    packet = game.call(
        "compileContext",
        actorId="apprentice",
        asOfTick=12,
        question="How do I fold a reed strip?",
        domains=["skill"],
        limit=1,
    )
    (instruction,) = packet["evidence"]
    assert instruction["basis"] == "reported" and instruction["source"] == "reader"
    legal = {f"Fold the reed strip {n} times.": n for n in range(1, 5)}
    folds = legal.get(instruction["text"])
    if not stock["reeds"] or folds is None or tensile_test(folds) < 4:
        return False
    stock["reeds"] -= 1
    stock["bands"] += 1
    game.call(
        "observe",
        eventId="made-band",
        tick=13,
        text="I made a reed band using the taught fold.",
        kind="production",
        witnesses=["apprentice"],
    )
    return True


def run(dotnet):
    with TemporaryDirectory() as temp:
        slot = Path(temp) / "village.sim"
        with GameConnection(MANIFEST, slot, dotnet) as game:
            for person in ("jo", "mara", "visitor", "inventor", "reader", "apprentice"):
                game.call("registerActor", actorId=person)
            reasons = park(game)
            scores = notebook_experiment(game)
            game.call("save")
        with GameConnection(MANIFEST, slot, dotnet) as game:
            stock = {"reeds": 1, "bands": 0}
            origin = game.call(
                "compileContext",
                actorId="apprentice",
                asOfTick=12,
                question="fold reed strip",
                domains=["skill", "lore"],
                linkDepth=1,
            )
            assert origin["links"] == [{"from": ref("skill", "reed-lesson"), "to": ref("lore", "notebook")}]
            first = workshop(game, stock)
            retry = workshop(game, stock)
            assert first and not retry
            journal = game.call("recall", actorId="apprentice")
            assert any(entry["eventId"] == "made-band" for entry in journal)
            return dict(park=reasons, foldTest=scores, stock=stock)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    print(json.dumps(run(parser.parse_args().dotnet), indent=2))
