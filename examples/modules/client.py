"""A minimal game adapter for the Society Sim JSON-lines host (Python standard library)."""
import json
from pathlib import Path
import subprocess

CLI = Path(__file__).with_name("SocietySim.Cli.dll")
if not CLI.exists():
    ROOT = Path(__file__).resolve().parents[2]
    CLI = ROOT / "src/SocietySim.Cli/bin/Release/net10.0/SocietySim.Cli.dll"


class GameConnection:
    def __init__(self, manifest=None, checkpoint=None, dotnet="dotnet", expected_sha256=None, *, pipe=None):
        if pipe is not None:
            if any(value is not None for value in (manifest, checkpoint, expected_sha256)):
                raise ValueError("The running server owns its manifest and checkpoint.")
            arguments = [dotnet, CLI, "attach", pipe]
        elif manifest is not None:
            arguments = [dotnet, CLI, "connect", manifest]
        else:
            raise ValueError("Supply a manifest or the running server's pipe name.")
        if checkpoint is not None:
            arguments.append(checkpoint)
        if expected_sha256 is not None:
            if checkpoint is None:
                raise ValueError("A paired game save needs a checkpoint path.")
            arguments.append(expected_sha256)
        self.process = subprocess.Popen(arguments, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        encoding="utf-8", text=True)
        self.sequence = 0
        try:
            greeting = self.process.stdout.readline()
            if not greeting:
                raise ConnectionError("The simulation process exited before reporting readiness.")
            self.setup = json.loads(greeting)
            if not self.setup.get("ready"):
                raise ValueError(self.setup)
        except BaseException:
            self.close()
            raise

    def call(self, op, /, **data):
        self.sequence += 1
        request = {"id": self.sequence, "op": op, "data": data}
        self.process.stdin.write(json.dumps(request) + "\n")
        self.process.stdin.flush()
        reply = json.loads(self.process.stdout.readline())
        if reply.get("id") != self.sequence:
            raise RuntimeError("Unexpected reply ID")
        if not reply["ok"]:
            raise ValueError(reply["error"])
        return reply["result"]

    def close(self):
        self.process.stdin.close()
        # EOF drains an accepted checkpoint. Run close off the game's rendering thread.
        self.process.wait()
        self.process.stdout.close()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()


if __name__ == "__main__":
    import argparse
    from tempfile import TemporaryDirectory
    parser = argparse.ArgumentParser()
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as directory:
        with GameConnection(Path(__file__).with_name("memory.json"), Path(directory) / "slot.sim", args.dotnet) as game:
            for person in ("may", "jo"):
                game.call("registerActor", actorId=person)
            game.call("observe", eventId="show-7", tick=12, text="I saw the lanterns light up.", witnesses=["may"])
            game.call("save")
        with GameConnection(Path(__file__).with_name("memory.json"), Path(directory) / "slot.sim", args.dotnet) as game:
            print("May:", game.call("recall", actorId="may"))
            print("Jo:", game.call("recall", actorId="jo"))
