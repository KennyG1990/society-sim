"""Follow the guide's section on long-running worlds: its manifest, its costs, and the switch of a full world (#481)."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import importlib.util
import json
from pathlib import Path
import re
from tempfile import TemporaryDirectory
from zipfile import ZipFile

GUIDE = Path(__file__).resolve().parents[1] / "docs/connect-your-game.md"
SLEEPERS = 64


def expect(ok, message):
    if not ok:
        raise ValueError(message)


class Village:
    """A small game: a gate that opens and closes, a smith with jobs, smoke in the forge, and people who sleep."""

    def __init__(self, connect, folder, name, manifest):
        self.connect, self.slot, self.world, self.game = connect, folder / f"{name}.sim", manifest["world"], None
        self.tick = self.batch = 0
        self.done = dict.fromkeys(("change", "need", "order", "hazard", "sleep"), 0)
        self.nights = {}
        self.open(manifest)
        self.call("defineNeed", needId="rest", capacity=100, decay=0)
        self.call("setupAutonomy", execution="host", sites=[dict(siteId="home", neighbors=["forge"], targets=[]),
                                                          dict(siteId="forge", neighbors=["home"], targets=[])])
        self.call("defineSustainedActivity", activityId="sleep", version=1, siteId="home", intervalTicks=1, minDuration=9_000,
                  maxDuration=10_000, checkInterval=10_000, effectsPerInterval=[dict(needId="rest", delta=1)])
        self.call("defineProcedure", id="forging", version=1, operations=[dict(id="hammer", input="raw", output="done", duration=1)])
        for who, rest in [("smith", 100)] + [(f"sleeper{i}", 10) for i in range(SLEEPERS)]:
            self.call("bindActor", hostKey=who, actorId=who, kind="villager", capabilities=["witness"])
            self.call("addNeed", actorId=who, needId="rest", level=rest)
            self.call("enrollActor", actorId=who, home="home")
        self.advance()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.game.close()

    def open(self, manifest):
        self.manifest = self.slot.with_suffix(".json")
        self.manifest.write_text(json.dumps(manifest), encoding="utf-8")
        self.game = self.connect(self.manifest, self.slot)
        self.call = self.game.call

    def reopen(self, manifest):
        self.call("save")
        self.game.close()
        self.open(manifest)

    def refused(self, op, **data):
        try:
            self.call(op, **data)
        except ValueError as error:
            return str(error)
        raise ValueError(f"{op} was accepted: {data}")

    def advance(self):
        caught_up = False
        while not caught_up:
            self.batch += 1
            caught_up = self.call("advanceAutonomy", until=self.tick + 1, budget=512, batch=self.batch)["caughtUp"]
        self.tick += 1

    def next(self, kind):
        """One more of a kind. It only counts once the engine has taken it."""
        n = self.done[kind]
        getattr(self, kind)(n)
        self.done[kind] = n + 1

    def change(self, n):
        self.call("reviseHabitat", revision=n + 1, kind="connect" if n % 2 else "disconnect", siteId="home", other="forge")

    def need(self, n):
        self.call("reportNeedDelta", **self.need_report(n, self.tick))

    def need_report(self, n, tick):
        return dict(world=self.world, eventId=f"work{n}", actorId="smith", needId="rest", delta=1 if n % 2 else -1, tick=tick,
                    source="game", reason="work")

    def job(self, n):
        return dict(orderId=f"job{n}", actorId="smith", subjectId=f"shoe{n}", quantity=1, condition="raw", procedureId="forging", version=1,
                    final="done", destination="home", authority="game", deadline=10**9, source="game")

    def order(self, n):
        self.call("openOrder", **self.job(n))
        self.call("returnOrder", orderId=f"job{n}", actorId="smith", authority="game", assignment=0, siteId="home", subjectId=f"shoe{n}",
                  quantity=1, condition="raw")

    def hazard(self, n):
        for revision, active in (1, True), (2, False):
            self.call("reportHazard", conditionId=f"smoke{n}", scope="site", siteIds=["forge"], severity=10, kind="smoke", tick=self.tick,
                      revision=revision, source="game", active=active)

    def sleep(self, n):
        who, since = f"sleeper{n % SLEEPERS}", n // SLEEPERS
        if not since:
            self.nights[who] = self.call("sustainedActivityStatus", actorId=who)["active"][0]["occurrenceId"]
        self.call("reportSustainedActivity", world=self.world, eventId=f"night{n}", actorId=who, occurrenceId=self.nights[who], activityId="sleep",
                  phase="occupied" if since else "entered", tick=self.tick, elapsed=since)
        if n % SLEEPERS == SLEEPERS - 1:
            self.advance()

    def limits(self):
        return {x["limit"]: x for x in self.call("limitStatus")["limits"]}


# What fills which list: the limit, its size, and the setting that the guide's manifest has for it.
FULL = {"change": ("habitatChanges", 65_536, "retainHabitatChanges"), "need": ("needDeltas", 65_536, "retainNeedDeltas"),
        "order": ("orders", 4_096, "retainSettledOrders"), "hazard": ("hazards", 256, "retainSettledHazards"),
        "sleep": ("sustainedEvents", 32_768, "retainSustainedEvents")}


def check_full(connect, folder, manifest, kind):
    """Without the two fields the world stops. The same save goes on once it's opened with them."""
    limit, size, setting = FULL[kind]
    plain = {k: v for k, v in manifest.items() if k not in ("checkpointEncoding", "compaction")}
    with Village(connect, folder, f"full-{kind}", plain) as village:
        try:
            for _ in range(size + 1):
                village.next(kind)
        except ValueError as error:
            expect(village.done[kind] == size and str(error) == f"The limit '{limit}' is reached: {size}. Set compaction.{setting} below {size} to go on.",
                   f"{village.done[kind]} of {kind}: {error}")
        expect(village.done[kind] == size, f"The world without settings never stopped at {limit}")
        village.reopen(manifest)
        for _ in range(2 * SLEEPERS):
            village.next(kind)
        expect(village.limits()[limit]["settingOn"] is True, f"{setting} must be on after the switch")
        village.call("save")
    check_no_way_back(connect, village, plain)


def check_no_way_back(connect, village, plain):
    village.manifest.write_text(json.dumps(plain), encoding="utf-8")
    before = village.slot.read_bytes()
    try:
        connect(village.manifest, village.slot).close()
    except (ConnectionError, ValueError):
        expect(village.slot.read_bytes() == before, "A refused manifest changed the save")
        return
    raise ValueError("The old manifest still opens the switched save, but the guide says it doesn't")


def check_long(connect, folder, manifest):
    """Far past every limit in one world, saved and opened again on the way."""
    with Village(connect, folder, "long", manifest) as village:
        for day in range(520):
            for kind, times in ("change", 130), ("need", 130), ("order", 8), ("hazard", 1), ("sleep", SLEEPERS):
                for _ in range(times):
                    village.next(kind)
            if day % 200 == 100:
                village.reopen(manifest)
        for kind, (limit, size, _) in FULL.items():
            now = village.limits()[limit]
            expect(village.done[kind] > size and now["settingOn"] and now["used"] <= size // 10, f"After {village.done[kind]} of {kind}: {now}")
        village.call("save")
        expect(village.slot.stat().st_size < 1_000_000, f"The save keeps growing: {village.slot.stat().st_size}")
        check_costs(village, manifest)


def check_costs(village, manifest):
    """Every row of the table, with the numbers of the manifest."""
    keep, call, refused = manifest["compaction"], village.call, village.refused
    changes, needs, orders, hazards = (village.done[k] for k in ("change", "need", "order", "hazard"))
    change = lambda n: dict(revision=n + 1, kind="connect" if n % 2 else "disconnect", siteId="home", other="forge")
    expect(call("reviseHabitat", **change(changes - keep["retainHabitatChanges"])) == {"applied": False}, "A map change that stays must be known")
    refused("reviseHabitat", **change(0))
    # The first day was tick 1, and every day had 130 of them.
    oldest = needs - keep["retainNeedDeltas"]
    expect(call("reportNeedDelta", **village.need_report(oldest, 1 + oldest // 130)) == {"applied": False}, "A need change that stays must be known")
    refused("reportNeedDelta", **village.need_report(0, 1))
    expect(call("openOrder", **village.job(orders - keep["retainSettledOrders"])) == {"applied": False}, "An order that stays must be known")
    refused("orderStatus", orderId="job0")
    expect(call("openOrder", **village.job(0)) == {"applied": True}, "The guide says that an order this old is opened a second time")
    known = {h["conditionId"] for h in call("hazardStatus")["hazards"]}
    expect({f"smoke{n}" for n in range(hazards - keep["retainSettledHazards"], hazards)} <= known and "smoke0" not in known, "Wrong hazards stay")
    night = dict(world=village.world, eventId="night0", actorId="sleeper0", occurrenceId=village.nights["sleeper0"], activityId="sleep",
                 phase="entered", tick=1, elapsed=0)
    expect(call("reportSustainedActivity", **night)["applied"] is False, "The reports of a sleeper must stay")

    seen = keep["retainObservations"] + 40
    for n in range(seen):
        call("observe", eventId=f"news{n}", tick=village.tick, text=f"The lamp {n} went on.", subject=f"lamp{n}", witnesses=["smith"])
    lamp = lambda n: village.call("recall", actorId="smith", subject=f"lamp{n}") != []
    expect(lamp(0) and lamp(seen - 1), "While the world runs, nobody forgets")
    village.reopen(manifest)
    expect(not lamp(0) and lamp(40) and lamp(seen - 1), "Only the newest memories stay after opening again")


def check(dotnet, archive):
    guide = GUIDE.read_text(encoding="utf-8").partition("## Worlds that run for a long time\n")[2].partition("\n## ")[0]
    manifest = json.loads(re.search(r"```json\n(.*?)\n```", guide, re.S).group(1))
    rows = re.findall(r"^\| ((?:`retain\w+`(?:, )?)+) \|", guide, re.M)
    expect(sorted(re.findall(r"retain\w+", " ".join(rows))) == sorted(manifest["compaction"]), "The table and the manifest have different settings")
    expect({s for _, _, s in FULL.values()} <= set(manifest["compaction"]), "The manifest leaves out a setting that keeps a list from filling up")

    with TemporaryDirectory() as temporary:
        folder = Path(temporary)
        with ZipFile(archive) as bundle:
            bundle.extractall(folder)
        spec = importlib.util.spec_from_file_location("starter_client", folder / "client.py")
        client = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(client)
        connect = lambda config, slot: client.GameConnection(config, slot, dotnet)
        with ThreadPoolExecutor(4) as pool:
            long = pool.submit(check_long, connect, folder, manifest)
            for world in [pool.submit(check_full, connect, folder, manifest, kind) for kind in FULL]:
                world.result()
            long.result()
    print("PASS: the guide's manifest goes past every limit, costs what its table says, and gets full worlds going again")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    check(args.dotnet, args.archive)
