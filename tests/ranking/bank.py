"""Locked #249 design. Canonicalize newlines so the bank is portable."""
import hashlib
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
PARTS = {"core": 40, "independent": 20, "challenge": 20}
KINDS = {"direct": "A", "paraphrase": "B", "tricky": "C", "pair": "AB", "unknown": "", "missing": ""}
SEED = 248249


def bank():
    rows, hashes = [], {}
    for name, count in PARTS.items():
        data = (HERE / (name + ".txt")).read_text(encoding="ascii")
        hashes[name] = hashlib.sha256(data.encode()).hexdigest()
        lines = data.splitlines()
        if len(lines) != count:
            raise ValueError(name)
        for line in lines:
            row = line.split("|")
            if len(row) != 10 or any(not s or s != s.strip() or len(s) > 160 for s in row):
                raise ValueError(row[0])
            rows.append(row)
    texts = [s for row in rows for s in row[1:]]
    if len(set(texts)) != 720:
        raise ValueError("Repeated text")
    # Seven other complete episodes, then shuffle individual observations to assign ticks.
    # A hash sort makes assignment independent of library RNG version.
    def key(scene, item):
        return hashlib.sha256(f"{SEED}.{scene}.{item}".encode()).digest()

    facts = {f"s{i:02}{tag}": row[j] for i, row in enumerate(rows)
             for j, tag in enumerate("ABCD", 1)}
    episodes = []
    for i, row in enumerate(rows):
        others = sorted((j for j in range(len(rows)) if j != i), key=lambda j: key(i, j))[:7]
        ids = [f"s{j:02}{tag}" for j in [i, *others] for tag in "ABCD"]
        episodes.append(dict(ids=sorted(ids, key=lambda s: key(i, s)),
                             questions=dict(zip(KINDS, row[5:] + [row[6]], strict=True))))
    plan = dict(facts=facts, episodes=episodes, labels=KINDS, hashes=hashes)
    digest = hashlib.sha256(json.dumps(plan, sort_keys=True).encode()).hexdigest()
    return plan, digest, texts


if __name__ == "__main__":
    data, fingerprint, inputs = bank()
    print(fingerprint, len(inputs), data["hashes"])
