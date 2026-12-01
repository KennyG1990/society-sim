"""Paired review experiment. Replay one actual hosted selection through both conditions of the same starter."""

import argparse
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

CASES = Path(__file__).with_name("fixtures") / "conflict-alignment.json"
ADDITION = " First strip the reporting phrase: two people can truthfully report incompatible claims. Compare the underlying event or object, time or stage, and the exact property being asserted. If two sources assign mutually exclusive answers to that same property on that same occasion, disagree=true even without explicit negation. Different objects, times, legs, unrelated properties, equivalent values or items that can coexist are not a contradiction. If exclusivity is ambiguous, retain both accounts without claiming disagreement."


def run(args, output, folder):
    from client import GameConnection
    from player2_floor import hosted

    def emit(**r):
        output.write(json.dumps(r, ensure_ascii=False) + "\n")
        output.flush()

    def complete(messages):
        r = hosted(messages, args.ledger)
        if r["model"] != "gpt-oss-120b" or r["finish"] != "stop":
            raise RuntimeError("Unconfirmed or incomplete response")
        return {k: r[k] for k in ("model", "content", "inputTokens", "outputTokens")}

    corpus = CASES.read_text(encoding="utf-8")
    emit(
        kind="setup",
        bankSha256=hashlib.sha256(corpus.encode()).hexdigest(),
        starterSha256=hashlib.sha256(args.starter.read_bytes()).hexdigest(),
        addition=ADDITION,
    )
    with GameConnection(folder / "context.json", dotnet=args.dotnet) as g:
        for i, case in enumerate(json.loads(corpus)):
            actor = case["id"] + "/speaker"
            g.call("registerActor", actorId=actor)
            for n, (source, text) in enumerate(case["accounts"]):
                g.call(
                    "learn",
                    recordId=actor + "/" + source,
                    knownTo=[actor],
                    basis="reported",
                    domain="gossip",
                    source=source,
                    text=text,
                    tick=n + 1,
                )
            query = dict(actorId=actor, asOfTick=5, question=case["question"])

            def prepare():
                return g.call("prepareReply", query=query, presentation="sourced")

            first = prepare()
            second = prepare()
            assert (
                first["messages"] == second["messages"]
                and first["options"] == second["options"]
            )
            draft = complete(first["messages"])
            results = {}
            expected = "disagreement" if case["disagree"] else "accounts"
            sources = {source for source, _ in case["accounts"]}
            # Alternate the order of the two reviews to distribute transient provider load.
            arms = [("original", first), ("aligned", second)]
            for arm, t in arms if i % 2 == 0 else reversed(arms):
                result = g.call(
                    "resolveReply", turn=t["turn"], response=draft["content"]
                )
                review = None
                if result["status"] == "needs-review":
                    messages = result["reviewMessages"]
                    if arm == "aligned":
                        messages[0]["content"] += ADDITION
                    review = complete(messages)
                    result = g.call(
                        "confirmReply", turn=t["turn"], response=review["content"]
                    )
                citations = [c["citation"]["source"] for c in result.get("clauses", [])]
                results[arm] = dict(
                    status=result["status"],
                    text=result["text"],
                    sources=citations,
                    review=review,
                    correct=result["status"] == expected and set(citations) == sources,
                )
            emit(
                kind="case",
                case=case["id"],
                question=case["question"],
                expected=expected,
                draft=draft,
                **results,
            )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--live", action="store_true", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--starter", type=Path, required=True)
    parser.add_argument("--ledger", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    with TemporaryDirectory() as temp, args.output.open("x", encoding="utf-8") as out:
        folder = Path(temp)
        with ZipFile(args.starter) as z:
            z.extractall(folder)
        sys.path.insert(0, str(folder))
        run(args, out, folder)
