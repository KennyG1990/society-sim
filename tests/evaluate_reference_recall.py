"""Replay labeled, recorded Player2 vectors through Society Sim. Reads two files; uses cached vectors without calling a model."""
import argparse
import ast
import hashlib
import json
import math
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference_tools", type=Path, help="tools directory at the pinned source revision in the research note")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--check", action="store_true", help="Enforce the recorded baseline on the pinned fixture.")
    args = parser.parse_args()
    source = (args.reference_tools / "memeval.py").read_bytes()
    raw = (args.reference_tools / "memeval_vecs.json").read_bytes()
    cache = json.loads(raw)
    labels = {}
    for node in ast.parse(source).body:
        if isinstance(node, ast.Assign) and isinstance(node.targets[0], ast.Name) and node.targets[0].id in ("BANK", "QUERIES"):
            labels[node.targets[0].id] = ast.literal_eval(node.value)

    def vector(text):
        v = cache["v"][hashlib.sha1(text.encode()).hexdigest()[:12]]["q"]
        norm = math.sqrt(sum(a*a for a in v))
        return [a/norm for a in v]

    rows = [dict(id=i, text=t, tick=d, vector=vector(t)) for i, t, _, d, _ in labels["BANK"]]
    queries = [dict(question=q[0], expected=q[1], kind=q[2], vector=vector(q[0])) for q in labels["QUERIES"]]
    print(json.dumps(dict(sourceSha256=hashlib.sha256(source).hexdigest(), vectorsSha256=hashlib.sha256(raw).hexdigest(),
                          model=cache["model"], dimensions=cache["dims"], memories=len(rows), questions=len(queries))), flush=True)
    with TemporaryDirectory() as folder:
        fixture = Path(folder) / "fixture.json"
        fixture.write_text(json.dumps(dict(rows=rows, queries=queries)), encoding="utf-8")
        result = subprocess.run([args.dotnet, ROOT / "tests/HostContract/bin/Release/net10.0/HostContract.dll",
                                 "replay-context", fixture], check=True, capture_output=True, text=True)
        print(result.stdout, end="")
        if args.check:
            if hashlib.sha256(raw).hexdigest() != "8ba2a57822ed652bc099b69ea396f97135c3a446758a16c5f67c6b7eddd4135b" or len(queries) != 45:
                raise ValueError("Expected the pinned 45-question Player2 replay.")
            arms = {row["arm"]: row for row in map(json.loads, result.stdout.splitlines())}
            for arm, minimum in (("lexical", 28), ("half", 38), ("full", 43)):
                if arms[arm]["hit3"] < minimum or arms[arm]["falseMatches"]:
                    raise AssertionError(f"Recall or empty-case regression: {arms[arm]}")


if __name__ == "__main__":
    main()
