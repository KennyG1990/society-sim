"""Audit published ID traces and regenerate the paired comparison without network access."""
import csv
import math
import random
import statistics
import sys
from pathlib import Path

from bank import KINDS, PARTS, SEED, bank

RANKERS = ("hybrid", "rrf")
SINGLES = ("direct", "paraphrase", "tricky")


def check(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    plan, digest, _ = bank()
    print("bank", digest)
    pairs = {}
    with Path(path).open(encoding="ascii", newline="") as f:
        check(f.readline().strip() == "# bank " + digest, "Stale trace")
        for row in csv.DictReader(f):
            scene, kind = row["scene"], row["kind"]
            i, cap, mode = int(scene[1:]), int(row["cap"]), row["ranker"]
            check(0 <= i < 80 and scene == f"s{i:02}" and kind in KINDS and cap in (8, 32)
                  and mode in RANKERS, "Unknown condition")
            pair = pairs.setdefault((i, kind, cap), {})
            check(mode not in pair, "Duplicate result")
            eligible = set(plan["episodes"][i]["ids"])
            if kind == "missing":
                eligible.remove(scene + "B")
            sent, ids = row["inputs"].split(), row["evidence"].split()
            check(len(sent) == len(set(sent)) == min(cap, len(eligible)) and set(sent) <= eligible,
                  "Bad selection")
            check(len(ids) == len(set(ids)) <= 5 and set(ids) <= eligible, "Bad evidence")
            check(row["usedFusion"] in ("0", "1") and (mode == "rrf" or row["usedFusion"] == "0"),
                  "Ranker label")
            us = float(row["micros"])
            check(math.isfinite(us) and us > 0, "Invalid time")
            gold = [scene + letter for letter in KINDS[kind]]
            rank = ids.index(gold[0]) + 1 if gold and gold[0] in ids else 0
            pair[mode] = dict(inputs=sent, ids=ids, hit=int(rank == 1), any=int(bool(ids)),
                              used=int(row["usedFusion"]), rr=1 / rank if rank else 0,
                              complete=int(bool(gold) and set(gold) <= set(ids)),
                              available=int(bool(gold) and set(gold) <= set(sent)),
                              foreign=int(bool(ids) and ids[0][:3] != scene), us=us)
    check(len(pairs) == 960, "Missing condition")
    for pair in pairs.values():
        check(set(pair) == set(RANKERS) and pair["hybrid"]["inputs"] == pair["rrf"]["inputs"],
              "Unpaired inputs")
    return pairs


def bootstrap(deltas):
    # 80 episode clusters, each with 3 paired single-answer questions.
    rng = random.Random(SEED)
    draws = sorted(sum(rng.choices(deltas, k=80)) for _ in range(10000))
    return tuple(draws[j] * 100 / 240 for j in (249, 9749))


def report(pairs):
    scores = {}
    for cap in (8, 32):
        print("\nvector cap", cap)
        def rows(kinds, scenes=range(80)):
            return [pairs[i, k, cap] for i in scenes for k in kinds]

        def compare(label, group, metric):
            a, b = [[p[m][metric] for p in group] for m in RANKERS]
            delta = 100 * (sum(b) - sum(a)) / len(group)
            scores[cap, label] = delta
            print(f"{label:22} {sum(a):3}/{len(group)} vs {sum(b):3}/{len(group)}  {delta:+6.2f} pp")
            return [y - x for x, y in zip(a, b)]

        singles = rows(SINGLES)
        diff = compare("first", singles, "hit")
        low, high = bootstrap([sum(diff[j:j+3]) for j in range(0, 240, 3)])
        scores[cap, "low"] = low
        print(f"paired CI [{low:.2f}, {high:.2f}] pp, fusion wins {diff.count(1)}, losses {diff.count(-1)}")
        for kind in SINGLES:
            compare(kind, rows([kind]), "hit")
            print("  gold vector available", sum(p["hybrid"]["available"] for p in rows([kind])))
        offset = 0
        for partition, count in PARTS.items():
            compare(partition, rows(SINGLES, range(offset, offset + count)), "hit")
            offset += count
        compare("retained", singles, "complete")
        compare("other scene first", singles, "foreign")
        compare("both", rows(["pair"]), "complete")
        for kind in ("unknown", "missing"):
            compare(kind, rows([kind]), "any")
        for m in RANKERS:
            times = sorted(p[m]["us"] for p in rows(KINDS))
            print(m, "MRR@5", round(statistics.mean(p[m]["rr"] for p in singles), 4),
                  "local microseconds p50/p95", round(statistics.median(times), 2), times[455],
                  "used fusion", sum(p[m]["used"] for p in rows(KINDS)))
    gate = (scores[8, "first"] >= 3 and scores[8, "low"] > 0 and scores[32, "first"] >= -2
            and all(scores[c, k] >= -2 for c in (8, 32) for k in ("retained", "both"))
            and all(scores[c, k] <= 0 for c in (8, 32) for k in ("unknown", "missing")))
    print("Quality gate met (separate host controls required)" if gate else "Keep hybrid")


if __name__ == "__main__":
    report(read(sys.argv[1]))
