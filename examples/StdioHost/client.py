"""Foreign-language game-host smoke test. Run after building StdioHost in Release."""
import argparse
from contextlib import contextmanager
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

HOST = Path(__file__).resolve().parent / "bin/Release/net10.0/StdioHost.dll"


@contextmanager
def connect(dotnet, source, destination):
    with subprocess.Popen([dotnet, HOST, source, destination], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, text=True, encoding="utf-8") as process:
        next_id = 0

        def send(op, **fields):
            nonlocal next_id
            next_id += 1
            process.stdin.write(json.dumps(dict(id=next_id, op=op, **fields)) + "\n")
            process.stdin.flush()
            reply = json.loads(process.stdout.readline())
            if reply["id"] != next_id:
                raise ValueError("Reply belongs to a different request")
            return reply

        try:
            yield send
        finally:
            process.stdin.close()
            if process.wait(timeout=10):
                raise RuntimeError("Simulation host exited unsuccessfully")


def check(dotnet):
    with TemporaryDirectory() as temp:
        save = Path(temp) / "slot.town"
        with connect(dotnet, "new", save) as send:
            if send("frame")["result"]["tick"] != 0:
                raise ValueError("Unexpected starting time")
            offers = send("careOffers")["result"]
            caregiver = offers[0]["caregiverId"]
            if not send("coverCare", resident=caregiver)["result"]["accepted"]:
                raise ValueError("The offered shift was not accepted")
            if send("coverCare", resident=caregiver)["ok"]:
                raise ValueError("The same care shift was booked twice")
            while True:
                reply = send("advance", minute=720)
                if reply["result"]["complete"]:
                    break
            if send("ask", resident=0)["ok"] or send("unknown")["ok"]:
                raise ValueError("Invalid request accepted")
            before = send("ask", resident=1)["result"]
            if send("save")["result"]["minute"] != 720:
                raise ValueError("Checkpoint was not acknowledged")
        with connect(dotnet, save, save) as send:
            frame = send("frame")["result"]
            if frame["tick"] != 720 or frame["residents"][0]["residentId"] != 1:
                raise ValueError("Host lost the clock or resident binding")
            if send("ask", resident=1)["result"] != before:
                raise ValueError("Resident evidence changed across restart")
            print(f"PASS: covered care for resident {caregiver}, duplicate declined, "
                  f"resident 1 at minute {frame['tick']}, {len(before['evidence'])} remembered events, restart matched.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    check(parser.parse_args().dotnet)
