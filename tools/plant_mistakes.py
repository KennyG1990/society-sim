"""Plants one mistake at a time in the engine and sees whether the tests notice.

A mistake that no test notices shows what isn't tested. The list is a JSON file:

    {"tests": ["OwnEyesContract"],
     "mistakes": [{"name": "taste 20", "file": "Hosting/Outlook.cs", "old": "Taste = 15", "new": "Taste = 20"}]}

`file` lies under src/SocietySim, and `old` has to be in it exactly once. The engine is built once. Each mistake after
that only needs the compiler, with one other file, so it takes a few seconds and not a whole build.

    python tools/plant_mistakes.py tests/mistakes/own-eyes.json [--part 1/10] [--at-once 2] [--only "taste 20"]
"""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import threading

ROOT = Path(__file__).resolve().parents[1]
ENGINE = ROOT / "src" / "SocietySim"
TESTS = ROOT / "tests" / "HostContract"


def run(command, **options):
    return subprocess.run([str(part) for part in command], capture_output=True, text=True, encoding="utf-8", errors="replace", **options)


def text(path):
    return path.read_text(encoding="utf-8-sig").replace("\r\n", "\n")


def compiler(folder):
    """Builds the engine once and returns how the compiler was called for it."""
    built = run(["dotnet", "build", ENGINE, "-c", "Release", "-nologo", "-v", "d", "--no-incremental", "-o", folder / "engine", "-p:UseSharedCompilation=false"], cwd=ROOT)
    line = next((part.strip() for part in built.stdout.splitlines() if re.search(r"csc\.(dll|exe)", part) and "/out:" in part), None)
    if built.returncode or line is None:
        raise RuntimeError("The engine doesn't build:\n" + "\n".join(part for part in built.stdout.splitlines() if " error " in part)[-2000:])
    words = [word.replace('"', "") for word in re.findall(r'(?:[^\s"]|"[^"]*")+', line)]
    first = next(i for i, word in enumerate(words) if word.startswith("/noconfig"))
    # The path in front can have a blank in it and isn't always in quotes.
    single = re.search(r'([A-Za-z]:\\[^"]*?csc\.exe)', line)
    start = [single[1]] if single else ["dotnet", re.findall(r'((?:[A-Za-z]:\\|/)[^"]*?csc\.dll)', line)[-1].split("dotnet.exe ")[-1].split("/dotnet ")[-1]]
    skip = ("/noconfig", "/analyzer:", "/analyzerconfig:", "/refout:", "/generatedfilesout", "/warnaserror", "/embed:")
    return start, [word for word in words[first:] if not word.startswith(skip)]


def main():
    options = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    options.add_argument("list", type=Path)
    options.add_argument("--part", default="1/1", help="for several computers, such as 3/10")
    options.add_argument("--at-once", type=int, default=2)
    options.add_argument("--only", action="append", help="the name of a mistake")
    options.add_argument("--limit", type=int, default=600, help="seconds for the tests with one mistake")
    options = options.parse_args()
    wanted = json.loads(options.list.read_text(encoding="utf-8"))
    mistakes = [m for m in wanted["mistakes"] if not options.only or m["name"] in options.only]
    stale = [m["name"] for m in mistakes if text(ENGINE / m["file"]).count(m["old"]) != 1]
    if stale:
        sys.exit("Not in the code exactly once any more: " + ", ".join(stale))
    part, parts = map(int, options.part.split("/"))
    mistakes = mistakes[part - 1::parts]
    with TemporaryDirectory() as temporary:
        folder = Path(temporary)
        start, arguments = compiler(folder)
        built = run(["dotnet", "build", TESTS, "-c", "Release", "-nologo", "-v", "q"], cwd=ROOT)
        if built.returncode:
            sys.exit("The tests don't build:\n" + built.stdout[-2000:])
        release = next((TESTS / "bin" / "Release").glob("net*/HostContract.dll")).parent
        one_at_a_time = threading.Lock()

        def test(number, mistake):
            here = folder / str(number)
            shutil.copytree(release, here / "test")
            if mistake:
                source = here / Path(mistake["file"]).name
                source.write_text(text(ENGINE / mistake["file"]).replace(mistake["old"], mistake["new"]), encoding="utf-8")
                changed = [f"/out:{here / 'SocietySim.dll'}" if word.startswith("/out:") else f"/pdb:{here / 'SocietySim.pdb'}" if word.startswith("/pdb:") else
                           str(source) if word.replace("\\", "/").endswith(mistake["file"]) else word for word in arguments]
                assert str(source) in changed, f"{mistake['file']} isn't among the compiled files."
                response = here / "all.rsp"
                response.write_text("\n".join(f'"{word}"' if " " in word else word for word in changed), encoding="utf-8")
                with one_at_a_time:
                    compiled = run([*start, "/noconfig", f"@{response}"], cwd=ENGINE)
                if compiled.returncode:
                    return "doesn't build: " + next((part for part in compiled.stdout.splitlines() if "error" in part), compiled.stdout)[-300:]
                shutil.copy(here / "SocietySim.dll", here / "test")
            try:
                ended = run(["dotnet", here / "test" / "HostContract.dll", "only", *wanted["tests"]], timeout=options.limit, env={**os.environ, "TMP": str(here), "TEMP": str(here), "TMPDIR": str(here)})
            except subprocess.TimeoutExpired:
                return "caught: it takes too long"
            finally:
                shutil.rmtree(here, ignore_errors=True)
            said = ended.stdout + ended.stderr
            return None if ended.returncode == 0 else "caught: " + next((line for line in said.splitlines() if line.startswith("FAIL")), said[-300:])[:300]

        before = test(0, None)
        if before:
            sys.exit("The tests already fail without any mistake. " + before)

        def told(pair):
            result = test(*pair) or "NOT NOTICED"
            print(f"{pair[1]['name']:36} {result}", flush=True)
            return result

        with ThreadPoolExecutor(options.at_once) as pool:
            results = list(pool.map(told, enumerate(mistakes, 1)))
    missed = [m["name"] for m, result in zip(mistakes, results) if not result.startswith("caught")]
    print(f"{len(mistakes) - len(missed)} of {len(mistakes)} caught." + (" Not caught: " + ", ".join(missed) if missed else ""))
    sys.exit(1 if missed else 0)


if __name__ == "__main__":
    main()
