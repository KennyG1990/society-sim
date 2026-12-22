"""Exercise packaged or source JSON-lines domain contracts with isolated saves and no provider."""

import argparse
import json
import hashlib
import shutil
import sys
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]


def rejected(call):
    try:
        call()
    except ValueError:
        return
    raise AssertionError("Expected the host to reject this request")


def previous_checkpoint(args, directory):
    """Exercise independently built readers on one real checkpoint."""
    old = directory / "previous"
    with ZipFile(args.previous_starter) as archive:
        archive.extractall(old)
    slot = directory / "compatibility.sim"

    def invoke(dll, commands):
        rows = [json.dumps(dict(id=i, op=op, data=data)) for i, (op, data) in enumerate(commands, 1)]
        process = subprocess.run(
            [args.dotnet, dll, "connect", old / "context.json", slot],
            input="\n".join(rows) + "\n",
            text=True,
            capture_output=True,
            check=True,
        )
        ready, *replies = map(json.loads, process.stdout.splitlines())
        assert ready["ready"] and len(replies) == len(rows) and all(row["ok"] for row in replies), replies
        return [row["result"] for row in replies]

    legacy = old / "SocietySim.Cli.dll"
    from client import CLI

    commands = [
        ("registerActor", dict(actorId="jo")),
        (
            "learn",
            dict(
                recordId="prior",
                domain="lore",
                text="A brass bell.",
                basis="canon",
                source="library",
                tick=2,
                knownTo=["jo"],
            ),
        ),
        ("save", {}),
    ]
    invoke(legacy, commands)
    original = slot.read_bytes()
    replay = [
        ("readAccount", dict(record=dict(domain="lore", id="prior"), actorId="jo", asOfTick=3)),
        ("save", {}),
    ]
    expected = invoke(legacy, replay)
    assert expected[0]["citation"]["text"] == "A brass bell."
    assert invoke(CLI, replay) == expected and slot.read_bytes() == original
    assert invoke(legacy, replay) == expected and slot.read_bytes() == original
    diagnostic = [
        (
            "learn",
            dict(
                recordId="entry-" + n,
                domain="lore",
                basis="canon",
                source="museum",
                tick=4,
                text=f"The tile on stand GLY-{n} is {colour}.",
                knownTo=[],
                public=True,
            ),
        )
        for n, colour in [("17", "turquoise"), ("42", "violet")]
    ]
    diagnostic.append(
        (
            "compileContext",
            dict(actorId="jo", asOfTick=10, domain="lore", question="What colors are GLY-17 and GLY-42?"),
        )
    )
    before = [e["id"] for e in invoke(legacy, diagnostic)[-1]["evidence"]]
    after = [e["id"] for e in invoke(CLI, diagnostic)[-1]["evidence"]]
    assert before == [] and set(after) == {"entry-17", "entry-42"}
    return dict(sha256=hashlib.sha256(original).hexdigest(), oldComparison=before, newComparison=after)


def check(args, directory, adapter):
    sys.path.insert(0, str(adapter))
    from client import CLI, GameConnection
    from domain_journey import MANIFEST, card, ids, park, ref, run

    domains = {
        "memory",
        "persona",
        "faction",
        "lore",
        "world",
        "location",
        "relationship",
        "quest",
        "conversation",
        "event",
        "intelligence",
        "rules",
        "inventory",
        "skill",
    }
    catalog = json.loads(subprocess.check_output([args.dotnet, CLI, "modules"], text=True))
    retrieval = next(item for item in catalog["modules"] if item["id"] == "retrieval")
    deliberation = next(item for item in catalog["modules"] if item["id"] == "deliberation")
    assert retrieval["domainVersion"] == 1 and set(retrieval["domains"]) == domains
    for cap in ("practiceScope", "episodeRecall", "groupAudience", "rankFusion", "lessonLineage"):
        assert retrieval[cap + "Version"] == 1
        assert catalog["capabilities"][cap] == {"module": "retrieval", "version": 1}
    assert deliberation["decisionRetrievalVersion"] == 1
    assert catalog["capabilities"]["decisionRetrieval"] == {"module": "deliberation", "version": 1}
    slot = directory / "test.sim"
    earlier = directory / "rewind.sim"
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    full = dict(
        manifest,
        enable=["memory", "retrieval", "economy"],
        provides=["actorIds", "witnesses", "accountIds", "openingBalances"],
    )
    narrow = dict(manifest, retrievalDomains=["lore", "skill"])
    question = "What colors are GLY-17 and GLY-42?"
    query = dict(question=question, actorId="jo", listenerId="visitor", asOfTick=10)

    def prepare(game):
        return game.call("prepareReply", query=query, presentation="sourced", intent="compare")

    def review(game, turn, keep):
        assert len(turn["options"]) == 2
        result = game.call(
            "resolveReply", turn=turn["turn"], response='{"outcome":"accounts","choices":[1,2]}'
        )
        assert result["status"] == "needs-review"
        return game.call(
            "confirmReply",
            turn=turn["turn"],
            response=json.dumps(dict(choices=keep, disagree=False, direct=False)),
        )

    with GameConnection(MANIFEST, slot, args.dotnet) as g:
        for actor in ("jo", "visitor", "mara", "pupil"):
            g.call("registerActor", actorId=actor)
        g.call("save")
        shutil.copyfile(slot, earlier)
        park(g)
        for serial, color in [("17", "turquoise"), ("42", "violet"), ("420", "red")]:
            card(
                g,
                "entry" + serial,
                "lore",
                f"GLY-{serial} is {color}.",
                4,
                [],
                source="museum",
                basis="canon",
                public=True,
            )
        for n in range(7):
            card(
                g,
                "copy" + str(n),
                "lore",
                "GLY-17 is turquoise.",
                5,
                [],
                source="museum",
                basis="canon",
                public=True,
            )
        candidates = g.call("compileContext", **query, limit=2)["evidence"]
        assert {c["text"] for c in candidates} == {"GLY-17 is turquoise.", "GLY-42 is violet."}
        assert {c["text"] for c in review(g, prepare(g), [1, 2])["clauses"]} == {
            "According to museum: GLY-17 is turquoise.",
            "According to museum: GLY-42 is violet.",
        }
        narrowed = g.call("prepareReply", query=query, presentation="sourced")
        assert review(g, narrowed, [1])["status"] == "unknown"
        assert not ids(g.call("compileContext", **query, limit=1))
        assert not ids(g.call("compileContext", **query, maxBytes=440))
        assert not g.call("prepareReply", query=dict(query, limit=1), presentation="sourced")["needsModel"]
        no_third = dict(query, question=question + " And GLY-99?")
        before = g.call("compileContext", **no_third)
        card(g, "future", "lore", "GLY-99 is yellow.", 15, ["jo"], source="museum", discloseTo=["pupil"])
        assert before == g.call("compileContext", **no_third)
        late = dict(no_third, asOfTick=16)
        assert not ids(g.call("compileContext", **late))
        assert len(ids(g.call("compileContext", **(late | {"listenerId": "pupil"})))) >= 3
        ticket = g.call("beginContext", query=query, provider="openrouter")["ticket"]
        deadline = monotonic() + 5
        while monotonic() < deadline:
            job = g.call("contextStatus", ticket=ticket)
            if job["state"] == "ready":
                break
            sleep(0.01)
        assert job["detail"] == "exact-or-empty"
        hosted = g.call("prepareReply", contextTicket=ticket, presentation="sourced", intent="compare")
        assert set(o["account"]["text"] for o in hosted["options"]) == {c["text"] for c in candidates}

        # A private or disabled intermediate cannot bridge to a downstream source.
        card(g, "detail", "event", "CANARY", 3, ["jo"], source="jo")
        card(
            g,
            "confidence",
            "intelligence",
            "A confidential note.",
            4,
            ["jo"],
            source="mara",
            links=[ref("event", "detail")],
            discloseTo=["pupil"],
            untilTick=12,
        )
        card(
            g,
            "marker",
            "location",
            "A copper vane.",
            5,
            ["jo"],
            source="jo",
            links=[ref("intelligence", "confidence")],
        )
        copper = dict(query, question="copper vane", linkDepth=2)
        assert ids(g.call("compileContext", **copper)) == ["marker"]
        assert ids(g.call("compileContext", **(copper | {"listenerId": "pupil"}))) == [
            "marker",
            "confidence",
            "detail",
        ]
        assert ids(g.call("compileContext", **(copper | {"listenerId": "pupil", "asOfTick": 12}))) == [
            "marker"
        ]
        assert ids(
            g.call("compileContext", **(copper | {"listenerId": "pupil", "domains": ["location", "event"]}))
        ) == ["marker"]
        assert ids(g.call("compileContext", **(copper | {"listenerId": "pupil", "linkDepth": 1}))) == [
            "marker",
            "confidence",
        ]
        rejected(lambda: g.call("compileContext", **query, linkDepth=3))
        rejected(lambda: g.call("compileContext", **query, domains=["lore", "lore"]))
        rejected(lambda: g.call("compileContext", **query, domain="lore", domains=["memory"]))

        def invalid_links(links):
            return card(g, "bad", "lore", "test", 1, [], source="museum", public=True, links=links)

        rejected(lambda: invalid_links([ref("lore", "bad")]))
        rejected(lambda: invalid_links([ref("event", "a")] * 2))
        rejected(lambda: invalid_links([ref("event", str(i)) for i in range(9)]))
        card(
            g,
            "cycle-a",
            "conversation",
            "cycle seed",
            3,
            ["jo"],
            source="jo",
            links=[ref("event", "cycle-b")],
        )
        card(
            g,
            "cycle-b",
            "event",
            "second record",
            4,
            ["jo"],
            source="jo",
            links=[ref("conversation", "cycle-a")],
        )
        assert ids(g.call("compileContext", **(query | {"question": "cycle seed", "linkDepth": 2}))) == [
            "cycle-a",
            "cycle-b",
        ]

        card(g, "small", "event", "Short supporting note.", 3, ["jo"], source="jo")
        card(
            g,
            "large",
            "location",
            "A windmill. " + "long " * 500,
            4,
            ["jo"],
            source="jo",
            links=[ref("event", "small")],
        )
        windmill = dict(query, question="windmill", linkDepth=1)
        assert ids(g.call("compileContext", **windmill)) == ["large", "small"]
        assert not ids(g.call("compileContext", **windmill, maxBytes=900))
        assert not g.call("prepareReply", query=dict(windmill, maxBytes=1600), presentation="sourced")[
            "options"
        ]

        for domain in sorted(domains):
            key = "catalog." + domain
            if domain == "memory":
                g.call("observe", eventId=key, text="catalogtoken", tick=3, witnesses=["jo"])
            else:
                card(g, key, domain, "catalogtoken", 3, ["jo"], source="jo")
            scoped = dict(query, question="catalogtoken", domains=[domain])
            assert ids(g.call("compileContext", **scoped)) == [key]
            assert not ids(g.call("compileContext", **(scoped | {"actorId": "visitor"})))
        rejected(lambda: g.call("configure", **dict(manifest, retrievalDomains=["skill", "skill"])))
        rejected(lambda: g.call("configure", **dict(manifest, enable=["memory"], retrievalDomains=["skill"])))
        g.call("configure", **dict(manifest, retrievalDomains=[]))
        assert not ids(g.call("compileContext", **dict(query, question="catalogtoken")))
        g.call("configure", **full)
        g.call("openAccount", account="purse", currency="credit", amount=12)
        g.call("openAccount", account="shop", currency="credit", amount=0)
        card(
            g,
            "statement",
            "inventory",
            "Purse balance was twelve credits.",
            5,
            ["jo"],
            source="ledger",
            basis="canon",
        )
        g.call("transfer", eventId="receipt", **{"from": "purse", "to": "shop", "amount": 3})
        assert g.call("balance", accountId="purse")["amount"] == 9
        assert (
            g.call("readAccount", actorId="jo", asOfTick=10, record=ref("inventory", "statement"))[
                "citation"
            ]["tick"]
            == 5
        )
        book = dict(
            recordId="book",
            domain="lore",
            text="Thread amber wool twice.",
            tick=6,
            knownTo=["jo"],
            discloseTo=["pupil"],
            untilTick=13,
            source="library",
            basis="canon",
        )
        g.call("learn", **book)
        lesson = dict(
            lessonId="lesson", teacherId="jo", learnerId="pupil", tick=9, **{"from": ref("lore", "book")}
        )
        rejected(lambda: g.call("teach", **(lesson | {"learnerId": "visitor"})))
        rejected(lambda: g.call("teach", **(lesson | {"tick": 5})))
        rejected(lambda: g.call("teach", **(lesson | {"tick": 13})))
        assert g.call("teach", **lesson)["applied"]
        assert not g.call("teach", **lesson)["applied"]
        rejected(lambda: g.call("teach", **(lesson | {"tick": 10})))
        rejected(
            lambda: g.call(
                "teach",
                **(
                    lesson
                    | {
                        "teacherId": "pupil",
                        "learnerId": "visitor",
                        "lessonId": "leak",
                        "from": ref("skill", "lesson"),
                    }
                ),
            )
        )
        learned = dict(actorId="pupil", listenerId="pupil", asOfTick=10, record=ref("skill", "lesson"))
        assert g.call("readAccount", **learned)["citation"]["basis"] == "reported"
        assert g.call("readAccount", **(learned | {"listenerId": "visitor"}))["status"] == "unknown"
        assert g.call("readAccount", **(learned | {"asOfTick": 13}))["status"] == "unknown"
        pending = prepare(g)["turn"]
        g.call("configure", **narrow)
        rejected(lambda: g.call("resolveReply", turn=pending, response='{"outcome":"unknown","choices":[]}'))
        assert not ids(g.call("compileContext", **copper, anchors=[ref("event", "detail")]))
        assert (
            g.call("readAccount", actorId="jo", asOfTick=10, record=ref("memory", "shift"))["status"]
            == "unknown"
        )
        rejected(lambda: card(g, "other", "quest", "Other", 2, ["jo"], source="jo"))
        g.call("save")
    with GameConnection(MANIFEST, slot, args.dotnet) as g:
        assert g.call("readAccount", **learned)["citation"]["source"] == "jo"
        assert not g.call("teach", **lesson)["applied"]
        assert ids(g.call("compileContext", **(copper | {"listenerId": "pupil"}))) == [
            "marker",
            "confidence",
            "detail",
        ]
        g.call("configure", **full)
        assert g.call("balance", accountId="purse")["amount"] == 9
    with GameConnection(MANIFEST, earlier, args.dotnet) as g:
        assert g.call("readAccount", **learned)["status"] == "unknown"
        assert not ids(
            g.call("compileContext", **(query | {"question": "Why are you in the park?", "linkDepth": 2}))
        )
    evidence = run(args.dotnet)
    if args.previous_starter:
        evidence["previousStarter"] = previous_checkpoint(args, directory)
    return evidence


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--starter", type=Path)
    parser.add_argument("--previous-starter", type=Path)
    args = parser.parse_args()
    with TemporaryDirectory() as temporary:
        folder = Path(temporary)
        adapter = ROOT / "examples/modules"
        if args.starter:
            adapter = folder / "starter"
            with ZipFile(args.starter) as archive:
                archive.extractall(adapter)
        print(json.dumps(check(args, folder, adapter), indent=2))
        if args.starter:
            from client import GameConnection
            from portable_retrieval import verify
            verify(folder, GameConnection)
        print(
            "PASS: cross-domain retrieval, exact coverage, gates, disclosure, learning, host action, profiles and rewind."
        )
