"""Measure the extracted Windows starter from outside its process (optional psutil dependency)."""
import argparse
from contextlib import contextmanager
import importlib.util
import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

import psutil


def sample(process, phase):
    memory = process.memory_info()
    return dict(phase=phase, workingSetBytes=memory.rss, peakWorkingSetBytes=memory.peak_wset,
                privateBytes=memory.private)


@contextmanager
def starter_client(archive):
    with TemporaryDirectory() as directory:
        root = Path(directory)
        with ZipFile(archive) as bundle:
            bundle.extractall(root)
        spec = importlib.util.spec_from_file_location("packaged_client", root / "client.py")
        client = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(client)
        yield root, client


def profile(archive, dotnet, repeat):
    if os.name != "nt":
        raise SystemExit("This observer uses Windows peak working set and private commit counters.")
    os.environ["DOTNET_PROCESSOR_COUNT"] = "1"
    with starter_client(archive) as (root, client):
        actors = [f"actor-{i}" for i in range(10_000)]
        for run in range(1, repeat + 1):
            slot = root / f"slot-{run}.sim"
            with client.GameConnection(root / "memory.json", slot, dotnet) as game:
                child = psutil.Process(game.process.pid)
                samples = [sample(child, "ready")]
                for actor in actors:
                    game.call("registerActor", actorId=actor)
                for tick in range(1, 5):
                    for actor in actors:
                        game.call("observe", eventId=f"{actor}/{tick}", tick=tick,
                                  text="I saw the lantern change.", witnesses=[actor])
                samples.append(sample(child, "observed"))
                game.call("save")
                samples.append(sample(child, "saved"))
            with client.GameConnection(root / "memory.json", slot, dotnet) as game:
                child = psutil.Process(game.process.pid)
                samples.append(sample(child, "coldReady"))
                for actor in actors:
                    entries = game.call("recall", actorId=actor, limit=2)
                    if [e["eventId"] for e in entries] != [f"{actor}/3", f"{actor}/4"]:
                        raise ValueError(f"Unexpected recall for {actor}")
                samples.append(sample(child, "queried"))
            print(json.dumps({"run": run, "samples": samples}), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--repeat", type=int, choices=range(1, 6), default=3)
    args = parser.parse_args()
    profile(args.archive, args.dotnet, args.repeat)
