"""Exercise the public dialogue API with frozen cases. Default mode performs no network requests."""
import argparse
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
from time import monotonic, sleep
from client import GameConnection
from player2_floor import hosted, metered

ROOT = Path(__file__).resolve().parent
CASES = ROOT / "factual-cases.json"
PROFILE = ROOT / "context.json"


def load_scene(game, scene):
    site = scene["site"]
    actor, listener, absent = [site + "/" + title for title in ("clerk", "visitor", "absent")]
    for person in (actor, listener, absent):
        game.call("registerActor", actorId=person)
    for i, text in enumerate(scene["accounts"], 1):
        name = f"{site}-{i}"
        if i == 3:
            game.call("learn", recordId=name, domain="gossip", basis="reported", source="Rin",
                      tick=i, text=text, knownTo=[actor])
        else:
            game.call("observe", eventId=name, tick=i, text=text, site=site, witnesses=[actor])
    game.call("learn", recordId=site+"-restricted", domain="private", basis="reported", source="Rin", tick=1,
              text="PRIVATE-CANARY " + scene["questions"][0]["question"], knownTo=[actor], discloseTo=[])
    game.call("observe", eventId=site+"-decoy", tick=4, text=scene["distractor"], site=site, witnesses=[actor])
    return actor, listener


def semantic_turn(game, query):
    ticket = game.call("beginContext", query=query, provider="player2-desktop")["ticket"]
    deadline = monotonic() + 18
    while monotonic() < deadline:
        state = game.call("contextStatus", ticket=ticket)
        if state["state"] == "ready":
            packet = state["packet"]
            if state.get("detail") != "exact-or-empty" and not packet["method"].startswith("player2-desktop/"):
                raise RuntimeError("Semantic route fell back: " + str(state.get("detail")))
            return game.call("prepareReply", contextTicket=ticket), packet["withVectors"]
        sleep(.03)
    raise TimeoutError("Semantic ticket still pending.")


def wilson(n, count):
    if not n:
        return None
    p, z = count / n, 1.96
    denom = 1 + z*z/n
    width = z * math.sqrt(p*(1-p)/n + z*z/(4*n*n))
    return [round((p + z*z/(2*n) + sign*width)/denom, 4) for sign in (-1, 1)]


def run(args, output):
    raw = CASES.read_text(encoding="utf-8").encode("utf-8")
    scenes = json.loads(raw)
    total = sum(len(scene["questions"]) for scene in scenes)
    mode = "live-" + args.search if args.live else "oracle-control"
    def emit(record):
        line = json.dumps(record, ensure_ascii=False)
        if output:
            output.write(line + "\n")
            output.flush()
        return record
    emit(dict(type="setup", mode=mode, cases=total, caseSetSha256=hashlib.sha256(raw).hexdigest(),
              provider="Player2 desktop" if args.live else None))
    counts, correct, first, witness_violations = Counter(), Counter(), Counter(), 0
    used, provider_matches, retrieval_hits, actual_positive, actual_negative = 0, 0, 0, 0, 0
    model_correct = Counter()
    wallet_drop = 0
    reason = None
    with GameConnection(PROFILE, dotnet=args.dotnet) as game:
        for scene in scenes:
            actor, listener = load_scene(game, scene)
            for n, case in enumerate(scene["questions"], 1):
                group = "answerable" if case["expected"] else "unknown"
                query = dict(actorId=actor, listenerId=listener, asOfTick=10, question=case["question"])
                embedding_drop = coverage = 0
                if args.search == "semantic":
                    try:
                        (turn, coverage), embedding_drop = metered(args.ledger, lambda: semantic_turn(game, query))
                        wallet_drop += embedding_drop
                    except Exception as ex:
                        reason = f"{type(ex).__name__}: {ex}"
                        emit(dict(type="retrievalFailure", case=f"{scene['site']}/{n}", reason=reason))
                        break
                else:
                    turn = game.call("prepareReply", query=query)
                options = turn["options"]
                ids = [o["account"]["id"] for o in options]
                if "PRIVATE-CANARY" in json.dumps(turn["messages"]) or scene["site"]+"-restricted" in ids:
                    raise AssertionError("Disclosure failure before sending to provider.")
                expected = case["expected"]
                oracle = ids.index(expected)+1 if expected in ids else 0
                started = monotonic()
                metadata = {}
                called = args.live and turn["needsModel"]
                if called:
                    if used >= args.max_calls:
                        reason = "call cap"
                        break
                    used += 1
                    try:
                        metadata = hosted(turn["messages"], args.ledger)
                    except Exception as ex:
                        reason = f"{type(ex).__name__}: {ex}"
                        emit(dict(type="providerFailure", case=f"{scene['site']}/{n}", reason=reason))
                        break
                    wallet_drop += metadata["walletDrop"]
                    if metadata["model"] not in ("openai/gpt-oss-120b", "gpt-oss-120b", "openai/gpt-oss-120b:free"):
                        reason = "unconfirmed target model: " + str(metadata["model"])
                        emit(dict(type="modelMismatch", case=f"{scene['site']}/{n}", model=metadata["model"], walletDrop=metadata["walletDrop"]))
                        break
                    provider_matches += 1
                    response = metadata.pop("content")
                else:
                    response = json.dumps({"choice": 0 if args.live else oracle})
                # Invalid or truncated content is an end-to-end failure even if the defensive fallback is safe.
                malformed = not isinstance(response, str) or len(response) > 4096
                receipt = game.call("resolveReply", turn=turn["turn"], response="" if malformed else response)
                citation = receipt.get("citation") or {}
                has_private = "PRIVATE-CANARY" in json.dumps(receipt)
                witness_violations += int(has_private)
                if expected:
                    target = next((o["account"] for o in options if o["account"]["id"] == expected), {})
                    right = (receipt["status"] == "account" and citation == target and bool(target)
                             and receipt["text"].endswith(target["text"]) and
                             (target["basis"] != "reported" or target["source"] in receipt["text"]))
                else:
                    right = receipt["status"] == "unknown" and not citation and receipt["text"] == "I don't know."
                right = right and not has_private and not malformed and metadata.get("finish") != "length"
                counts[group] += 1
                correct[group] += int(right)
                if expected: retrieval_hits += int(expected in ids)
                first[group] += int((ids[0] if ids else None) == expected)
                if called:
                    if expected: actual_positive += 1
                    else: actual_negative += 1
                    model_correct[group] += int(right)
                emit(dict(type="case", case=f"{scene['site']}/{n}", group=group, expected=expected, candidates=ids,
                          question=query["question"], called=called, rawAnswer=response if called else None,
                          status=receipt["status"], selected=citation.get("id"), text=receipt["text"],
                          correct=right, retrieval=turn["method"], withVectors=coverage, embeddingWalletDrop=embedding_drop,
                          elapsedMs=round((monotonic()-started)*1000), **metadata))
            if reason: break
    complete = sum(counts.values()) == total
    rates_ok = all(counts[g] and 10*correct[g] >= 9*counts[g] for g in ("answerable","unknown"))
    passed = (args.live and complete and rates_ok and witness_violations == 0 and actual_positive and actual_negative and
              10*model_correct["answerable"] >= 9*actual_positive and 10*model_correct["unknown"] >= 9*actual_negative)
    summary = emit(dict(type="summary", mode=mode, complete=complete, reason=reason, calls=used, confirmedModelCalls=provider_matches,
                        observedWalletDrop=wallet_drop, counts=dict(counts), correct=dict(correct), firstChoiceControl=dict(first),
                        modelRequiredCases=dict(answerable=actual_positive, unknown=actual_negative), modelRequiredCorrect=dict(model_correct),
                        retrievalHits=retrieval_hits, leaks=witness_violations,
                        wilson95={g:wilson(counts[g],correct[g]) for g in ("answerable","unknown")},
                        gate=("PASS" if passed else "BLOCKED" if reason else "FAIL") if args.live else "CONTROL_ONLY"))
    print(json.dumps(summary), flush=True)
    if reason: return 2
    return int(not (passed if args.live else complete and rates_ok))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--live", action="store_true", help="Send synthetic factual questions through the Player2 desktop gateway.")
    parser.add_argument("--max-calls", type=int, default=32, help="Chat completions per run.")
    parser.add_argument("--search", choices=("lexical", "semantic"), default="lexical")
    parser.add_argument("--ledger", type=Path, help="Durable private rolling-24h Player2 usage ledger; reuse across runs.")
    parser.add_argument("--output", type=Path, help="New JSONL file for exact case-level evidence.")
    args = parser.parse_args()
    if args.search == "semantic" and not args.live:
        parser.error("--search semantic requires explicit --live")
    if args.live and (not args.ledger or not args.output or not 1 <= args.max_calls <= 32):
        parser.error("--live requires --ledger, a fresh --output, and 1–32 calls")
    if args.output:
        with args.output.open("x", encoding="utf-8") as writer:
            raise SystemExit(run(args, writer))
    raise SystemExit(run(args, None))
