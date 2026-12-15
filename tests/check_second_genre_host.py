"""Verify Host #2 (zero-fork second-genre reef adapter) using ONLY an immutable starter ZIP."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
ADAPTER = ROOT / "examples" / "second_genre" / "reef_host.py"
if str(ADAPTER.parent) not in sys.path:
    sys.path.insert(0, str(ADAPTER.parent))


def main() -> None:
    if not __debug__:
        raise RuntimeError("Enable Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()

    source = ADAPTER.read_text(encoding="utf-8")
    assert not re.search(r"^\s*(from|import)\s+.*(src|SocietySim|examples)", source, re.M), "Host #2 must only import packaged starter client"
    non_blank_loc = sum(1 for line in source.splitlines() if line.strip() and not line.lstrip().startswith("#"))
    assert 60 <= non_blank_loc <= 240, f"Expected compact <=240 LOC adapter, measured {non_blank_loc}"

    archive_path = args.archive.resolve()
    import reef_host

    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        starter_dir = (root / "starter").resolve()
        work_dir = root / "work"
        work_dir.mkdir(parents=True, exist_ok=True)
        with ZipFile(archive_path) as zf:
            zf.extractall(starter_dir)
        report = reef_host.run_reef_host(starter_dir, work_dir, args.dotnet)
        assert Path(report["clientFile"]).resolve().is_relative_to(starter_dir)
        assert Path(report["cliFile"]).resolve().parent == starter_dir

    assert report["staleHandle"].startswith("stale_handle:101:drone/beta")
    assert report["exposureBlockedDeception"] is True
    assert report["disproofs"]["rewindVerified"] is True
    assert len(report["disproofs"]["staleEngineErrors"]) == 2
    assert report["veracity"] == {
        "lie": "deliberateLie",
        "motive": "habitual",
        "error": "honestError",
        "hallucination": "rejectedHallucination",
    }
    assert report["latencyMs"]["count"] >= 65
    report["adapterLoc"] = non_blank_loc
    print("PASS second-genre Host #2:", json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main()
