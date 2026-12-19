"""Opt-in metered collection only. Never pass credentials or balances to the replay."""
import argparse
import json
import math
import sys
import time
from pathlib import Path

from bank import HERE, bank

ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT / "examples/modules"))
import player2_floor as meter

FROZEN = "449d1e4ff215d36153f2747308a4aa761465b13636610234923a7dc190a4518a"
CACHE = ROOT / "artifacts" / "ranking-player2.json"


def validated(response, count, model):
    actual = response["model"]
    if not isinstance(actual, str) or not actual.strip() or (model and actual != model):
        raise ValueError("Invalid or changed embedding model")
    data = sorted(response["data"], key=lambda d: d["index"])
    if [d["index"] for d in data] != list(range(count)):
        raise ValueError("Unexpected batch indexes")
    vectors = [d["embedding"] for d in data]
    for v in vectors:
        if len(v) != 256 or any(type(x) not in (int, float) or not math.isfinite(x) for x in v) or not any(v):
            raise ValueError("Invalid embedding")
    return actual, vectors


def collect(ledger, size):
    plan, digest, texts = bank()
    if digest != FROZEN or not ledger.is_file() or ledger == CACHE.resolve():
        raise ValueError("Requires the frozen fixtures and an existing shared meter")
    CACHE.parent.mkdir(exist_ok=True)
    with meter.locked(CACHE):
        run = json.loads(CACHE.read_text()) if CACHE.exists() else dict(
            digest=digest, started=time.time(), attempts=0, observed=0, model=None,
            batches=[], vectors={}, plan=plan)
        if run["digest"] != FROZEN or run["plan"] != plan:
            raise ValueError("Inconsistent plan")
        remaining = [t for t in texts if t not in run["vectors"]]
        while remaining:
            if run["attempts"] >= 100 or time.time() - run["started"] > meter.DAY:
                raise RuntimeError("Attempt or session limit reached")
            batch = remaining[:size]

            def send():
                # Runs under the shared ledger lock after debit of any delayed balance drop.
                state = json.loads(ledger.read_text())
                total = sum(e["joules"] for e in state["entries"] if e["at"] >= run["started"])
                if max(total, run["observed"]) >= 50:
                    raise RuntimeError("Evaluation spend limit reached")
                run["attempts"] += 1
                meter.persist(CACHE, run)
                start = time.perf_counter()
                reply = meter.exchange("/embeddings", {"input": batch, "dimensions": 256})
                return reply, round((time.perf_counter() - start) * 1000, 1)

            (response, ms), cost = meter.metered(ledger, send)
            run["observed"] += cost
            run["model"], vectors = validated(response, len(batch), run["model"])
            run["vectors"].update(zip(batch, vectors, strict=True))
            run["batches"].append([len(batch), ms])
            meter.persist(CACHE, run)
            print(len(run["vectors"]), "texts,", run["attempts"], "attempts,", ms, "ms", flush=True)
            remaining = remaining[size:]


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--live", action="store_true", required=True)
    p.add_argument("--ledger", required=True, type=Path)
    p.add_argument("--batch", type=int, choices=[8, 16, 32], default=32)
    args = p.parse_args()
    collect(args.ledger.resolve(), args.batch)
