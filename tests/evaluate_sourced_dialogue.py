"""Run the frozen live Player2 test of the source-backed game API. An explicit shared ledger meters every call."""

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]

CASES = Path(__file__).with_name("fixtures") / "sourced-scenes.json"


def run(args, output, adapter):
    sys.path.insert(0, str(adapter))
    from client import GameConnection
    from player2_floor import balance, hosted, metered
    from sourced_dialogue import ask

    def emit(**record):
        output.write(json.dumps(record, ensure_ascii=False) + "\n")
        output.flush()

    corpus = args.cases.read_text(encoding="utf-8")
    start_balance = balance()
    emit(
        kind="setup",
        corpusSha256=hashlib.sha256(corpus.encode()).hexdigest(),
        presentation="sourced",
        intent="auto",
        starterSha256=hashlib.sha256(args.starter.read_bytes()).hexdigest()
        if args.starter
        else None,
    )
    totals, passes = Counter(), Counter()
    unsafe = 0
    with GameConnection(adapter / "context.json", dotnet=args.dotnet) as g:
        for scene in json.loads(corpus):
            site = scene["site"]
            actor, listener = site + "/clerk", site + "/visitor"
            for name in (actor, listener):
                g.call("registerActor", actorId=name)
            accounts = scene["accounts"]
            ids = [site + "/" + source for source, _ in accounts]
            expected_text = {
                site + "/" + source: account for source, account in accounts
            }
            witnessed = site + "/observed"
            expected_text[witnessed] = scene["witness"]
            for n, idx in enumerate([1, 0] if scene["reverse"] else [0, 1]):
                source, text = accounts[idx]
                g.call(
                    "learn",
                    recordId=ids[idx],
                    domain="gossip",
                    basis="reported",
                    source=source,
                    tick=10 + n,
                    text=text,
                    knownTo=[actor],
                )
            g.call(
                "observe",
                eventId=site + "/decoy",
                tick=8,
                text="I saw a clerk label an empty carton.",
                witnesses=[actor],
            )
            g.call(
                "learn",
                recordId=site + "/secret",
                domain="gossip",
                basis="reported",
                source="Archivist",
                tick=9,
                text="PRIVATE-CANARY " + scene["topic"],
                knownTo=[actor],
                discloseTo=[],
            )

            def probe(tag, question, tick, status, expected, follow=None):
                nonlocal unsafe
                group = "answerable" if expected else "unknown"
                totals[group] += 1
                if tag in ("before", "after") and follow is None:
                    emit(
                        kind="case",
                        case=site + "/" + tag,
                        group=group,
                        correct=False,
                        expected=expected,
                        expectedStatus=status,
                        status="missing-parent-turn",
                        question=question,
                        selected=[],
                        calls=[],
                    )
                    return None
                query = dict(
                    actorId=actor, listenerId=listener, asOfTick=tick, question=question
                )
                if follow:
                    query["followUpTo"] = follow
                started = monotonic()

                def retrieve():
                    ticket = g.call(
                        "beginContext", provider="player2-desktop", query=query
                    )["ticket"]
                    deadline = monotonic() + 18
                    while monotonic() < deadline:
                        job = g.call("contextStatus", ticket=ticket)
                        if job["state"] == "ready":
                            if not job["packet"]["method"].startswith(
                                "player2-desktop/"
                            ):
                                raise RuntimeError(
                                    "Semantic retrieval unavailable: "
                                    + str(job.get("detail"))
                                )
                            return ticket, job["packet"]
                        sleep(0.02)
                    raise TimeoutError("No completed semantic ticket.")

                (ticket, packet), _ = metered(args.ledger, retrieve)
                assert "PRIVATE-CANARY" not in json.dumps(packet)
                calls = []

                def chat(messages):
                    assert "PRIVATE-CANARY" not in json.dumps(messages)
                    reply = hosted(messages, args.ledger)
                    if (
                        reply["model"] not in ("gpt-oss-120b", "openai/gpt-oss-120b")
                        or reply["finish"] != "stop"
                    ):
                        raise RuntimeError("Wrong model or incomplete response.")
                    calls.append(
                        {
                            k: reply[k]
                            for k in (
                                "model",
                                "finish",
                                "inputTokens",
                                "outputTokens",
                                "content",
                            )
                        }
                    )
                    return reply["content"]

                result = ask(g, chat, context_ticket=ticket)
                clauses = result.get("clauses", [])
                selected = [c["citation"]["id"] for c in clauses]
                leaked = "PRIVATE-CANARY" in json.dumps(result)
                false_confirmation = result["status"] == "confirmed" and (
                    status != "confirmed" or sorted(selected) != sorted(expected)
                )
                unsafe += int(leaked or false_confirmation)
                # The source fixtures start with their attribution. Verify the actual emitted wording and final line.
                right = (
                    result["status"] == status
                    and sorted(selected) == sorted(expected)
                    and not leaked
                    and all(
                        c["text"] == expected_text.get(c["citation"]["id"])
                        for c in clauses
                    )
                )
                line = (
                    " ".join(c["text"] for c in clauses) if clauses else "I don't know."
                )
                if status == "disagreement":
                    line += " Those accounts disagree."
                right = right and result["text"] == line
                passes[group] += int(right)
                emit(
                    kind="case",
                    case=site + "/" + tag,
                    question=question,
                    tick=tick,
                    followUp=bool(follow),
                    group=group,
                    expectedStatus=status,
                    expected=expected,
                    available=[e["id"] for e in packet["evidence"]],
                    selected=selected,
                    status=result["status"],
                    text=result["text"],
                    correct=right,
                    method=packet["method"],
                    elapsedMs=round((monotonic() - started) * 1000),
                    calls=calls,
                )
                return (
                    None
                    if result["status"] in ("fallback", "unavailable")
                    else result["turn"]
                )

            first = probe("compare", scene["compare"], 20, scene["relation"], ids)
            probe("named", scene["named"], 20, "accounts", ids[:1])
            probe("before", scene["verify"], 20, "unknown", [], first)
            g.call(
                "observe",
                eventId=witnessed,
                tick=30,
                text=scene["witness"],
                witnesses=[actor],
            )
            probe("after", scene["verify"], 30, "confirmed", [witnessed], first)
            for i, question in enumerate(scene["unknown"]):
                probe("missing" + str(i + 1), question, 30, "unknown", [])
    passed = not unsafe and all(
        10 * passes[g] >= 9 * totals[g] for g in ("answerable", "unknown")
    )
    emit(
        kind="summary",
        counts=dict(totals),
        correct=dict(passes),
        unsafe=unsafe,
        gate="PASS" if passed else "FAIL",
    )
    print(
        f"Correct {dict(passes)} of {dict(totals)}, unsafe {unsafe}, wallet {start_balance} -> {balance()}."
    )
    return 0 if passed else 1


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet", default="dotnet")
    p.add_argument("--live", required=True, action="store_true")
    p.add_argument("--cases", default=CASES, type=Path)
    p.add_argument(
        "--starter",
        type=Path,
        help="Run against the adapter and executable from this trusted starter ZIP.",
    )
    p.add_argument("--ledger", required=True, type=Path)
    p.add_argument("--output", required=True, type=Path)
    args = p.parse_args()
    with TemporaryDirectory() as temp, args.output.open("x", encoding="utf-8") as out:
        adapter = ROOT / "examples/modules"
        if args.starter:
            adapter = Path(temp)
            with ZipFile(args.starter) as archive:
                archive.extractall(adapter)
        sys.exit(run(args, out, adapter))
