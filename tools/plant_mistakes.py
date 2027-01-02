"""Plants one mistake at a time in the engine and sees whether the tests notice.

A mistake that no test notices shows what isn't tested. The list is a JSON file:

    {"tests": ["NeedDeltasContract"],
     "mistakes": [{"name": "nobody gets hungry", "file": "Hosting/Behavior.cs", "old": "if (decay <= 0) return", "new": "if (decay >= 0) return"}]}

`file` lies under src/SocietySim, and `old` has to be in it exactly once. The engine is built once. Each mistake after
that only needs the compiler, with one other file, so it takes a few seconds and not a whole build. There's one copy of
the tests for each mistake that's tried at the same time (`--at-once`), and in it only the engine changes.

    python tools/plant_mistakes.py tests/mistakes/need-levels.json [--part 1/10] [--at-once 2] [--only "nobody gets hungry"]
"""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
from queue import SimpleQueue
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
    if built.returncode:
        sys.exit("The engine doesn't build:\n" + "\n".join(part for part in built.stdout.splitlines() if " error " in part)[-2000:])
    line = next((part.strip() for part in built.stdout.splitlines() if re.search(r'csc(\.dll|\.exe)?"? /noconfig ', part)), None)
    if line is None:
        sys.exit("The build doesn't say how it calls the compiler.")
    start, arguments = compiler_call(line)
    skip = ("/noconfig", "/analyzer:", "/analyzerconfig:", "/refout:", "/generatedfilesout", "/warnaserror", "/embed:")
    return start, [word for word in arguments if not word.startswith(skip)]


def compiler_call(line):
    """What starts the compiler, and its arguments. It's a program of its own (csc.exe, or csc on Linux) or a library for dotnet, and its path can have a blank in it without being in quotes."""
    before, after = line.split("/noconfig ", 1)
    before = before.strip()
    library = re.search(r'(?:exec\s+|dotnet(?:\.exe)?"?\s+)"?([^"]*csc\.dll)"?$', before)
    return ["dotnet", library[1]] if library else [before.strip('"')], [word.replace('"', "") for word in re.findall(r'(?:[^\s"]|"[^"]*")+', after)]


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
    if options.only and len(mistakes) != len(set(options.only)):
        sys.exit("There's no mistake called " + ", ".join(sorted(set(options.only) - {m["name"] for m in mistakes})) + ".")
    part, parts = map(int, options.part.split("/"))
    if not 1 <= part <= parts:
        sys.exit(f"There's no part {part} of {parts}.")
    mistakes = mistakes[part - 1::parts]
    if not mistakes:
        sys.exit("There's nothing to plant.")
    with TemporaryDirectory() as temporary:
        folder = Path(temporary)
        start, arguments = compiler(folder)
        built = run(["dotnet", "build", TESTS, "-c", "Release", "-nologo", "-v", "q"], cwd=ROOT)
        if built.returncode:
            sys.exit("The tests don't build:\n" + built.stdout[-2000:])
        release = next((TESTS / "bin" / "Release").glob("net*/HostContract.dll")).parent
        one_at_a_time = threading.Lock()
        copies = SimpleQueue()
        for number in range(max(1, options.at_once)):
            shutil.copytree(release, folder / str(number) / "test")
            copies.put(folder / str(number))

        def test(mistake):
            here = copies.get()
            try:
                return tried(here, mistake)
            finally:
                copies.put(here)

        def tried(here, mistake):
            if mistake:
                original, source = (ENGINE / mistake["file"]).resolve(), here / Path(mistake["file"]).name
                source.write_text(text(ENGINE / mistake["file"]).replace(mistake["old"], mistake["new"]), encoding="utf-8")
                changed = [f"/out:{here / 'SocietySim.dll'}" if word.startswith("/out:") else f"/pdb:{here / 'SocietySim.pdb'}" if word.startswith("/pdb:") else
                           str(source) if (ENGINE / word).resolve() == original else word for word in arguments]
                assert str(source) in changed, f"{mistake['file']} isn't among the compiled files."
                response = here / "all.rsp"
                response.write_text("\n".join(f'"{word}"' if " " in word else word for word in changed), encoding="utf-8")
                with one_at_a_time:
                    compiled = run([*start, "/noconfig", f"@{response}"], cwd=ENGINE)
                if compiled.returncode:
                    return "doesn't build: " + next((part for part in compiled.stdout.splitlines() if "error" in part), compiled.stdout)[-300:]
                shutil.copy(here / "SocietySim.dll", here / "test")
            saves = here / "saves"
            saves.mkdir(exist_ok=True)
            try:
                ended = run(["dotnet", here / "test" / "HostContract.dll", "only", *wanted["tests"]], timeout=options.limit, env={**os.environ, "TMP": str(saves), "TEMP": str(saves), "TMPDIR": str(saves)})
            except subprocess.TimeoutExpired:
                return "caught: it takes too long"
            finally:
                shutil.rmtree(saves, ignore_errors=True)
            said = ended.stdout + ended.stderr
            return None if ended.returncode == 0 else "caught: " + next((line for line in said.splitlines() if line.startswith("FAIL")), said[-300:])[:300]

        before = test(None)
        if before:
            sys.exit("The tests already fail without any mistake. " + before)

        def told(mistake):
            result = test(mistake) or "NOT NOTICED"
            print(f"{mistake['name']:36} {result}", flush=True)
            return result

        with ThreadPoolExecutor(options.at_once) as pool:
            results = list(pool.map(told, mistakes))
    missed = [m["name"] for m, result in zip(mistakes, results) if not result.startswith("caught")]
    print(f"{len(mistakes) - len(missed)} of {len(mistakes)} caught." + (" Not caught: " + ", ".join(missed) if missed else ""))
    sys.exit(1 if missed else 0)


if __name__ == "__main__":
    main()
