"""Run the shipped server and attach adapters to its actual world. No game or network service required."""
import argparse
import json
import os
from pathlib import Path
import queue
import subprocess
import sys
from tempfile import TemporaryDirectory
import threading
import time
import uuid
from zipfile import ZipFile


class Server:
    def __init__(self, folder, name, dotnet, slot="operator.sim"):
        self.samples = queue.Queue()
        self.errors = []
        args = ["--pipe", name, "--manifest", "memory.json", "--slot", slot, "--json"]
        env = os.environ | {"SOCIETYSIM_DOTNET": dotnet, "SOCIETYSIM_UNATTENDED": "1"}
        command = ([os.environ["COMSPEC"], "/d", "/c", "call", "Run Society Sim.cmd", *args]
                   if os.name == "nt" else [dotnet, "SocietySim.Cli.dll", "serve", *args])
        self.process = subprocess.Popen(command, cwd=folder, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE, text=True, encoding="utf-8")
        self.reader = threading.Thread(target=self._read, daemon=True)
        self.reader.start()

    def _read(self):
        for line in self.process.stdout:
            try:
                self.samples.put(json.loads(line))
            except ValueError:
                self.errors.append(line.strip())
        self.samples.put(None)

    def wait(self, condition, seconds=12):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            sample = self.samples.get(timeout=max(0.1, deadline - time.monotonic()))
            if sample is None:
                raise RuntimeError(str(self.errors) + self.process.stderr.read())
            if condition(sample):
                return sample
        raise AssertionError("Expected telemetry did not arrive")

    def stop(self):
        self.process.stdin.write("quit\n")
        self.process.stdin.flush()
        self.process.stdin.close()
        self.process.wait(timeout=12)
        self.reader.join(2)
        assert self.process.returncode == 0, str(self.errors) + self.process.stderr.read()


def check_reach(folder,dotnet):
    from client import GameConnection
    from check_commitments import base, step
    from check_help import setup, read, receipt
    from check_social import denied
    name="reach-"+uuid.uuid4().hex[:12]
    server=Server(folder,name,dotnet,"reach.sim")
    try:
        server.wait(lambda s: not s["connected"])
        with GameConnection(dotnet=dotnet,pipe=name) as g:
            world=g.setup["world"]
            g.call("configure",**(base|dict(world=world)))
            p=setup(g)
            g.call("bindActor",actorId="guest",hostKey="guest",kind="outside")
            p["contacts"]=[dict(actorId="guest",outcome="power",permitted=True,identityRevision=1)]
            g.call("setHelpPolicy",**p)
            reach=dict(actorId="a",listener="guest",identityRevision=1,world=world,
                       tick=0,until=8,siteId="left",outcome="power",available=True,permitted=True)
            g.call("reportReach",**reach,revision=1)
            step(g,2)
            signal=read(g)
            assert signal["recipient"]=="guest"
        server.wait(lambda s: not s["connected"] and s["requests"]>0)
        with GameConnection(dotnet=dotnet,pipe=name) as g:
            assert not read(g),"stale reach on a new pipe connection"
            denied(g,"respondHelp",**receipt(signal,2,"delivered"))
            g.call("reportReach",**(reach|dict(tick=2,revision=2)))
            assert read(g)==signal
    finally:
        server.stop()
    print("PASS second adapter requires fresh contact with unchanged episode")


def check(folder, dotnet):
    sys.path.insert(0, str(folder))
    from client import GameConnection
    from workday import advance, initialize

    name = "operator-" + uuid.uuid4().hex[:12]
    server = Server(folder, name, dotnet)
    try:
        first = server.wait(lambda s: s["health"] == "Waiting for adapter")
        assert first["simulation"]["memoryActors"] == first["requests"] == 0
        assert first["workingSetBytes"] > 0 and first["pid"] > 0
        with GameConnection(dotnet=dotnet, pipe=name) as game:
            assert game.setup["enabled"] == ["memory"]
            game.call("registerActor", actorId="may")
            game.call("registerActor", actorId="jo")
            game.call("observe", eventId="bell", tick=1, text="Heard the bell.", witnesses=["may"])
            try:
                game.call("balance", accountId="may")
            except ValueError as error:
                assert "disabled" in str(error)
            else:
                raise AssertionError("Disabled module accepted a request")
            load = server.wait(lambda s: s["health"] == "Last request rejected")
            assert (load["requests"], load["rejected"]) == (4, 1)
            assert load["requestsPerSecond"] > 0 and load["cpuPercent"] >= 0
            assert load["simulation"]["memoryActors"] == 2 and load["simulation"]["observations"] == 1
            assert "workers" not in load["simulation"]
            game.call("configure", version=1, world=game.setup["world"], provides=[], enable=[])
            off = server.wait(lambda s: s["simulation"]["enabled"] == [])
            assert "memoryActors" not in off["simulation"]
        server.wait(lambda s: not s["connected"])
        with GameConnection(dotnet=dotnet, pipe=name) as game:
            assert game.setup["enabled"] == []
            game.call("configure", version=1, world=game.setup["world"],
                      provides=["actorIds", "witnesses"], enable=["memory"])
            assert game.call("sessionStats")["memoryActors"] == 2
            assert [m["eventId"] for m in game.call("recall", actorId="may")] == ["bell"]
            assert game.call("recall", actorId="jo") == []
            domain = json.loads((folder / "workday-market.json").read_text(encoding="utf-8"))
            selection = domain["manifest"]
            game.call("configure", version=1, world=game.setup["world"], enable=selection["enable"] + ["memory"],
                      provides=sorted(set(selection["provides"] + ["actorIds", "witnesses"])))
            initialize(game, domain)
            advance(game, 10)
            work = server.wait(lambda s: s["simulation"].get("workdayTick") == 10)["simulation"]
            assert work["workers"] == 1 and work["accounts"] == 2 and work["mealSchedules"] == 0
            game.call("beginSave")
            game.call("registerActor", actorId="late")
    finally:
        server.stop()
    reopened = Server(folder, name, dotnet)
    try:
        snap = reopened.wait(lambda s: s["simulation"]["memoryActors"] == 3)
        assert snap["simulation"]["observations"] == 1 and snap["requests"] == 0
    finally:
        reopened.stop()
    print(f"PASS launcher, process sampling, 4 requests/1 rejection, active modules, entity counts, reconnect, final checkpoint."
          f" Sample PID {load['pid']}, RAM {load['workingSetBytes']} bytes, CPU {load['cpuPercent']:.2f}%,"
          f" load {load['requestsPerSecond']:.2f} req/s.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        folder = Path(temp)
        with ZipFile(args.archive) as archive:
            archive.extractall(folder)
        check(folder, args.dotnet)
        check_reach(folder,args.dotnet)
