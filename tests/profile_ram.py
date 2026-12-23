"""Profile one isolated engine process at a time. Build tests/HostContract in Release first."""
import argparse
import json
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

HOST = Path(__file__).resolve().parents[1] / "tests/HostContract/bin/Release/net10.0/HostContract.dll"


def profile(dotnet, repeat):
    # The test host's own settings suit four tests at once. Measure with the defaults that a game gets.
    env = dict(os.environ, DOTNET_PROCESSOR_COUNT="1", DOTNET_gcServer="0", DOTNET_gcConcurrent="1")
    with TemporaryDirectory() as folder:
        for n in range(1, repeat + 1):
            slot = Path(folder) / f"run-{n}.sim"
            for workload in ("write", "read", "town"):
                result = subprocess.run([dotnet, HOST, "profile-ram", workload, slot], env=env,
                                        text=True, capture_output=True, check=True)
                rows = [json.loads(line) for line in result.stdout.splitlines()]
                print(json.dumps({"run": n, "workload": workload, "samples": rows}), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--repeat", type=int, choices=range(1, 6), default=3)
    args = parser.parse_args()
    profile(args.dotnet, args.repeat)
