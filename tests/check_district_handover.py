"""Run after building the CLI and example host in Release with the .NET 10 SDK."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "src/SocietySim.Cli/bin/Release/net10.0/SocietySim.Cli.dll"
HOST = ROOT / "examples/HeadlessHost/bin/Release/net10.0/HeadlessHost.dll"
# Original game, seed 71, 384 founders. Both reference checkpoints were
# generated before extraction from Brickward revision bcd732d28bcc98b45d40bf5a45358388ef697f81.
AT_718 = "50fec1e260f36774c70bffbd1d14cf8b842e5d8ee4e7b8f2743ac41d176febfd"
AT_1451 = "fb5a70992299524b80a1e37a132aae2807d261a66caf5e134be6b7a0eda29514"


def check(dotnet, game):
    def run(command):
        return json.loads(subprocess.run(command, check=True, capture_output=True).stdout)

    def compare(path, expected):
        actual = hashlib.sha256(path.read_bytes()).hexdigest()
        if actual != expected:
            raise ValueError(f"{path.name} expected {expected}, got {actual}")

    with TemporaryDirectory() as directory:
        a, b, c = [Path(directory) / name for name in ("start.town", "host.town", "end.town")]
        run([dotnet, CLI, "world", "--population", "384", "--seed", "71", "--until", "718", "--save", a])
        compare(a, AT_718)
        view = run([dotnet, HOST, a, "1000", b])
        if view["LatestFrame"]["Tick"] != 1000 or view["resident"]["ResidentId"] != 1:
            raise ValueError("Unexpected clock or speaker in the independent host")
        endpoint = [str(game.resolve())] if game else [dotnet, CLI]
        run([*endpoint, "world", "--load", b, "--until", "1451", "--save", c])
        compare(c, AT_1451)
    print(f"PASS 384 founders, two hosts, minutes 718/1000/1451, SHA-256 {AT_1451}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--game", type=Path, help="Optional Brickward town executable or Windows launcher")
    args = parser.parse_args()
    check(args.dotnet, args.game)
