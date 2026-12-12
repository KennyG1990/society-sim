"""Mixed execution contract. Extract a fresh starter and use only its public interface."""
import argparse
import hashlib
import json
from pathlib import Path
import random
import sys
from tempfile import TemporaryDirectory
from time import monotonic
from zipfile import ZipFile


def reject(g, op, **payload):
    try:
        g.call(op, **payload)
    except ValueError:
        return
    raise AssertionError(f"Unexpected success for {op} {payload}")


def connect(name, digest=None):
    return GameConnection(manifest, root / f"{name}.sim", rt, expected_sha256=digest)


def seed(g, mode="mixed", travel=False, count=2, duration=3, units=12):
    g.call("defineNeed", needId="n", capacity=100, decay=0)
    g.call("defineResource", resourceId="r", capacity=units)
    g.call("defineAction", actionId="use", version=1, resourceId="r", units=1, duration=duration,
           effects=[dict(needId="n", delta=90)])
    g.call("supplyTarget", targetId="t", resourceId="r", revision=1, units=units)
    sites = [site("nest", ["away"]), site("away", ["nest"], ["t"])] if travel else [site("nest", [], ["t"])]
    g.call("setupAutonomy", sites=sites, execution=mode)
    for i in range(count):
        add_actor(g, f"a{i}", "unknown", "n", 5)


def view(g, who="a0"):
    return g.call("executionStatus", actorId=who)


def change(v, **extra):
    host = v["executor"] == "host"
    return dict(sessionId=v["sessionId"], actorId=v["actorId"], revision=v["revision"] + 1,
                executor="sim" if host else "host", turns=v["turns"], batch=v["batch"],
                token=v.get("step", {}).get("token"), unexecuted=host and "step" in v) | extra


def reply(v, success=True):
    return dict(sessionId=v["sessionId"], actorId=v["actorId"], revision=v["revision"],
                token=v["step"]["token"], success=success)


def page(g, until, budget=512):
    s = g.call("executionStatus")
    return dict(until=until, batch=s["batch"]+1, budget=budget, sessionId=s["sessionId"])


def advance(g, until, budget=512):
    return g.call("advanceAutonomy", **page(g, until, budget))


def stock(g):
    t = g.call("behaviorStatus", targetId="t")["stock"]
    return t["units"], t["reserved"]


def snapshot(g):
    return (view(g), stock(g), g.call("autonomyStatus", actorId="a0"),
            g.call("behaviorStatus", actorId="a0"), g.call("recall", actorId="a0"))


def boundary():
    with connect("boundary") as g:
        seed(g)
        first = page(g, 0)
        batch = g.call("advanceAutonomy", **first)
        assert stock(g) == (12, 2)
        s = view(g)
        assert s["executor"] == "sim" and s["revision"] == 0
        claim = change(s)
        before = snapshot(g)
        for wrong in (dict(turns=0), dict(token=""), dict(token=None), dict(revision=2), dict(actorId="a1"),
                      dict(sessionId="old"), dict(batch=0), dict(executor="npc"), dict(unexecuted=True)):
            reject(g, "setExecutor", **(claim | wrong))
        assert snapshot(g) == before
        assert g.call("setExecutor", **claim)["applied"]
        assert not g.call("setExecutor", **claim)["applied"]
        assert g.call("advanceAutonomy", **first) == batch
        old = view(g)
        assert old["step"] == s["step"]
        reject(g, "respondExecution", **reply(old))
        release = change(old)
        reject(g, "setExecutor", **(release | dict(unexecuted=False)))
        g.call("setExecutor", **release)
        g.call("setExecutor", **change(view(g)))
        assert view(g)["revision"] == 3
        due = advance(g, 100, 1)
        assert due["tick"] == 3
        reject(g, "setExecutor", **change(view(g)))
        if not view(g)["waiting"]:
            advance(g, 100, 1)
        assert view(g)["waiting"]
        advance(g, 6)
        assert stock(g) == (11, 1)
        assert g.call("behaviorStatus", actorId="a1")["levels"][0]["level"] == 95
        owed = view(g)
        before = snapshot(g)
        reject(g, "setExecutor", **release)
        reject(g, "setExecutor", **change(owed))
        reject(g, "respondAutonomy", actorId="a0", token=owed["step"]["token"], success=True)
        reject(g, "respondExecution", **reply(old))
        for bad in (dict(sessionId="old"), dict(actorId="a1"), dict(token="wrong"), dict(revision=2)):
            reject(g, "respondExecution", **(reply(owed) | bad))
        assert snapshot(g) == before
        result = g.call("respondExecution", **reply(owed))
        assert result["kind"] == "completed" and result == g.call("respondExecution", **reply(owed))
        reject(g, "respondExecution", **reply(owed, False))
        assert stock(g) == (10, 0)
        assert len(g.call("recall", actorId="a0")) == 1
        g.call("setExecutor", **change(view(g)))
        reject(g, "respondExecution", **reply(owed))
        assert view(g)["executor"] == "sim"
    print("PASS takeover, stale ownership, rejected bypasses, peer progress, held reservation and exact settlement")


def travel():
    for branch in ["reconcile", "interrupt"]:
        with connect(branch) as g:
            seed(g, travel=True, count=1)
            advance(g, 0)
            assert view(g)["step"]["destination"] == "away"
            g.call("setExecutor", **change(view(g)))
            assert advance(g, 50)["tick"] == 1
            owed = view(g)
            if branch == "reconcile":
                route = {"from": "nest", "to": "away"}
                g.call("setPassage", **route, open=False, revision=1)
                pending = snapshot(g)
                reject(g, "respondExecution", **reply(owed))
                assert pending == snapshot(g)
                g.call("setPassage", **route, open=True, revision=2)
                assert g.call("respondExecution", **reply(owed))["kind"] == "arrived"
                assert view(g)["place"] == "away"
            else:
                assert g.call("respondExecution", **reply(owed, False))["kind"] == "blocked"
                assert view(g)["place"] == "nest"
            g.call("setExecutor", **change(view(g)))
            advance(g, 20)
            assert view(g)["place"] == "nest"
            assert stock(g) == (11, 0)
            assert len(g.call("recall", actorId="a0")) == 1
    print("PASS interrupted crossing, held physical conflict, reconciliation and offscreen continuation")


def split_deadline():
    with connect("split") as g:
        seed(g)
        advance(g, 0)
        g.call("setExecutor", **change(view(g, "a1")))
        next_page = advance(g, 3, 1)
        assert next_page["events"][0]["actorId"] == "a0"
        second = view(g, "a1")
        assert not second["waiting"] and second["tick"] == second["step"]["dueTick"]
        reject(g, "setExecutor", **change(second))
        reject(g, "respondExecution", **reply(second))
        assert advance(g, 90)["tick"] == 3
        assert g.call("respondExecution", **reply(second, False))["kind"] == "declined"
        assert stock(g) == (11, 0)
    print("PASS no silent return on a split queue deadline")


def generations():
    from paired_save import durable_receipt
    key = "reopen"
    slot = root / (key + ".sim")
    with connect(key) as g:
        seed(g, count=1)
        advance(g, 0)
        claim = change(view(g))
        g.call("setExecutor", **claim)
        request = page(g, 10)
        original = g.call("advanceAutonomy", **request)
        due = view(g)
        receipt = reply(due)
        before = snapshot(g)
        g.call("configure", **(MANIFEST | dict(enable=[])))
        reject(g, "executionStatus")
        g.call("configure", **MANIFEST)
        assert snapshot(g) == before
        ticket = g.call("beginSave")["ticket"]
        g.call("respondExecution", **receipt)
        g.call("setExecutor", **change(view(g)))
        assert stock(g) == (11, 0)
        digest = durable_receipt(g, ticket)["payloadSha256"]
    saved = slot.read_bytes()
    assert due["sessionId"].encode() not in saved
    with connect(key, digest) as g:
        live = view(g)
        assert live["sessionId"] != due["sessionId"] and (live | dict(sessionId=due["sessionId"])) == due
        assert stock(g) == (12, 1)
        reject(g, "setExecutor", **claim)
        reject(g, "respondExecution", **receipt)
        reject(g, "advanceAutonomy", **request)
        reject(g, "advanceAutonomy", until=10, budget=5, batch=3)
        assert g.call("advanceAutonomy", **(request | dict(sessionId=live["sessionId"]))) == original
        g.call("save")
        assert slot.read_bytes() == saved
        event = g.call("respondExecution", **reply(live))
        g.call("save")
    try:
        with connect(key, digest):
            raise AssertionError("Mismatched pair opened")
    except ValueError as error:
        assert "expected game-save generation" in str(error)
    with connect(key) as g:
        assert g.call("respondExecution", **reply(live | dict(sessionId=view(g)["sessionId"]))) == event
        assert stock(g) == (11, 0)
        assert len(g.call("recall", actorId="a0")) == 1
    slot.write_bytes(saved)
    with connect(key, digest) as g:
        reject(g, "respondExecution", **reply(live))
        assert g.call("respondExecution", **reply(view(g), False))["kind"] == "declined"
        assert stock(g) == (12, 0)
        assert g.call("behaviorStatus", actorId="a0")["levels"][0]["level"] == 5
    print("PASS isolated snapshot, dormant modules, generation mismatch, old session and divergent rewind")


def tamper():
    key = "tamper"
    slot = root / (key + ".sim")
    with connect(key) as g:
        seed(g, count=1)
        advance(g, 0)
        g.call("setExecutor", **change(view(g)))
        advance(g, 3)
        g.call("save")
    header, raw = slot.read_bytes().split(b"\n", 1)
    for update in (dict(executor="sim"), dict(revision=0), dict(revision=-1), dict(batch=500),
                   dict(turns=500), dict(token="bad"), dict(token="a"*64), dict(unexecuted=True), None):
        data = json.loads(raw[32:])
        mind = data["behavior"]["autonomy"]["minds"][0]
        if update is None:
            del mind["owner"]
        else:
            mind["owner"].update(update)
        payload = json.dumps(data).encode()
        digest = hashlib.sha256(payload)
        slot.write_bytes(header + b"\n" + digest.digest() + payload)
        try:
            with connect(key, digest.hexdigest()):
                raise AssertionError(f"Bad ownership accepted {update}")
        except ValueError as error:
            assert "Invalid behavior checkpoint" in str(error)
    print("PASS invalid persisted owner and missing claim rejected despite recomputed payload digest")


def receipt_corruption():
    for travel, success in [(False, True), (False, False), (True, False), (True, True)]:
        name = f"receipt-{travel}-{success}"
        slot = root / (name + ".sim")
        with connect(name) as g:
            seed(g, travel=travel, count=1)
            advance(g, 0)
            g.call("setExecutor", **change(view(g)))
            advance(g, 5)
            confirmed = g.call("respondExecution", **reply(view(g), success))
            g.call("save")
        with connect(name) as g:
            assert g.call("autonomyStatus", actorId="a0")["actor"]["lastResult"] == confirmed
        header, raw = slot.read_bytes().split(b"\n", 1)
        data = json.loads(raw[32:])
        mind = data["behavior"]["autonomy"]["minds"][0]
        mind["lastReceipt"]["success"] = not success
        payload = json.dumps(data).encode()
        digest = hashlib.sha256(payload)
        slot.write_bytes(header + b"\n" + digest.digest() + payload)
        try:
            with connect(name, digest.hexdigest()) as g:
                replay = g.call("respondExecution", actorId="a0", token=mind["lastReceipt"]["token"],
                                sessionId=view(g)["sessionId"], revision=1, success=not success)
                raise AssertionError(f"Altered receipt success={not success} replay returned {replay['kind']}")
        except ValueError as error:
            assert "Invalid behavior checkpoint" in str(error)
    print("PASS inconsistent action and travel receipts denied after recomputed digest")


def settled_measurement():
    for resistance, expected in [(21, "tooHigh"), (80, "tooLow"), (50, "completed")]:
        name = "measurement-" + expected
        with connect(name) as g:
            g.call("defineNeed", needId="n", capacity=100, decay=0)
            g.call("defineResource", resourceId="r", capacity=3)
            g.call("defineAction", actionId="try", version=1, resourceId="r", units=1, duration=2,
                   effects=[dict(needId="n", delta=90)])
            g.call("supplyTarget", targetId="t", resourceId="r", revision=1, units=3)
            g.call("setupAutonomy", sites=[site("nest", targets=["t"])], execution="mixed",
                   trials=[dict(resourceId="r", resistance=resistance, leverage=1)])
            add_actor(g, "a0", "learner", "n", 5)
            g.call("setExecutor", **change(view(g)))
            advance(g, 2)
            message = reply(view(g))
            event = g.call("respondExecution", **message)
            assert event["kind"] == expected
            advance(g, 2)
            before = snapshot(g)
            g.call("save")
        with connect(name) as g:
            assert g.call("respondExecution", **(message | dict(sessionId=view(g)["sessionId"]))) == event
            assert snapshot(g)[1:] == before[1:]
            assert stock(g) == (2, int(expected != "completed"))
    print("PASS paid trial misses and successes remain valid across restore with a later step")


def stress(cycles, with_restarts):
    key = "resumed" if with_restarts else "continuous"
    rng = random.Random(73291)
    requests = 0
    g = connect(key)
    try:
        seed(g, count=1, units=1, duration=10)
        advance(g, 0)
        for i in range(cycles):
            old = view(g)
            take = change(old)
            if rng.randrange(2):
                reject(g, "setExecutor", **(take | dict(revision=take["revision"]+1)))
                requests += 1
            assert g.call("setExecutor", **take)["applied"]
            host = view(g)
            assert host["step"] == old["step"] and not host["waiting"]
            release = change(host)
            assert g.call("setExecutor", **release)["applied"]
            probes = ["stale", "retry", "receipt", "bad-session"]
            rng.shuffle(probes)
            for probe in probes:
                if probe == "retry":
                    assert not g.call("setExecutor", **release)["applied"]
                elif probe == "stale":
                    reject(g, "setExecutor", **take)
                elif probe == "bad-session":
                    reject(g, "setExecutor", **(release | dict(sessionId="discarded")))
                else:
                    reject(g, "respondExecution", **reply(host))
            assert stock(g) == (1, 1)
            requests += 9
            if with_restarts and (i+1) % 100 == 0:
                g.call("save")
                g.close()
                g = connect(key)
                reject(g, "setExecutor", **release)
        advance(g, 12)
        assert view(g)["revision"] == cycles*2 and stock(g) == (0, 0)
        assert len(g.call("recall", actorId="a0")) == 1
        g.call("save")
        return hashlib.sha256((root / (key+".sim")).read_bytes()).hexdigest(), requests
    finally:
        g.close()


def load_test():
    start = monotonic()
    left = stress(1000, False)
    right = stress(1000, True)
    assert left == right
    print(f"PASS 1000 cycles per path, {left[1]} loop calls/path plus restarts, 10 reopens, "
          f"{monotonic()-start:.2f}s, sha256 {left[0]}")


def mixed_population(size):
    with connect("population") as g:
        seed(g, count=size, units=size, duration=1)
        chosen = [f"a{i}" for i in range(0, size, 10)]
        for who in chosen:
            assert g.call("setExecutor", **change(view(g, who)))["applied"]
        start = monotonic()
        events = 0
        while True:
            r = advance(g, 2)
            events += len(r["events"])
            if r["caughtUp"]:
                break
        assert r["waiting"] == len(chosen)
        assert stock(g) == (len(chosen), len(chosen))
        for who in reversed(chosen):
            due = view(g, who)
            assert due["waiting"] and g.call("respondExecution", **reply(due))["kind"] == "completed"
        assert stock(g) == (0, 0)
        elapsed = monotonic()-start
        g.call("save")
    with connect("population") as g:
        assert stock(g) == (0, 0)
        assert g.call("autonomyStatus")["waiting"] == 0
        assert len(g.call("recall", actorId=chosen[-1])) == 1
    print(f"PASS {size} actors, {events} scheduled events, {len(chosen)} physical replies, "
          f"{elapsed:.2f}s advance and replies, {(root/'population.sim').stat().st_size} bytes")


def packaged_example():
    import subprocess
    assert (root / "handoff.md").is_file()
    output = subprocess.check_output([sys.executable, "-B", root / "handoff.py", "--dotnet", rt],
                                     cwd=root, text=True, timeout=30)
    one = dict(timeline="first", outcome="completed", markers=1, stock=2)
    assert json.loads(output) == [one, one, dict(timeline="alternate", outcome="declined", markers=0, stock=3)]
    print("PASS standalone physical marker example, recovered twice and rewound")


def crash():
    from handoff import apply_once, lookup
    name = "crash"
    journal = root / "physical.db"
    with connect(name) as g:
        seed(g, count=1)
        advance(g, 1)
        g.call("setExecutor", **change(view(g)))
        advance(g, 3)
        g.call("save")
    for stage in ["before", "after", "ack", "commit"]:
        # Only the private subprocess created by this test can be stopped.
        g = connect(name)
        try:
            current = view(g)
            assert current["waiting"] and stock(g) == (12, 1)
            if stage == "before":
                held = snapshot(g)
                for other in [journal, root / "unavailable.db"]:
                    if other != journal:
                        apply_once(other, "wrong", current, False)
                    try:
                        lookup(other, "live", current)
                        raise AssertionError("Unknown outcome turned into a refusal")
                    except RuntimeError as error:
                        assert "pending" in str(error)
                assert not journal.exists() and snapshot(g) == held
            elif stage == "after":
                assert apply_once(journal, "live", current, True) == (True, 1)
                assert apply_once(journal, "live", current, False) == (True, 1)
            else:
                accepted, count = lookup(journal, "live", current)
                assert accepted and count == 1
                assert g.call("respondExecution", **reply(current, accepted))["kind"] == "completed"
                assert stock(g) == (11, 0)
            if stage == "commit":
                g.call("save")
            else:
                g.process.kill()
                g.process.wait(timeout=10)
        finally:
            g.close()
    with connect(name) as g:
        assert stock(g) == (11, 0) and not view(g)["waiting"]
        assert len(g.call("recall", actorId="a0")) == 1
    print("PASS actual subprocess loss before effect, after effect and after acknowledgement, unknown journal held")


def launcher():
    from check_operator import Server
    import uuid
    pipe = "mixed-" + uuid.uuid4().hex
    for resume in [False, True]:
        server = Server(root, pipe, rt)
        try:
            server.wait(lambda s: s["health"] == "Waiting for adapter")
            with GameConnection(dotnet=rt, pipe=pipe) as game:
                game.call("configure", **(MANIFEST | dict(world=game.setup["world"])))
                if not resume:
                    seed(game, count=1)
                    advance(game, 0)
                    game.call("setExecutor", **change(view(game)))
                    advance(game, 3)
                    due = view(game)
                else:
                    reject(game, "respondExecution", **reply(due))
                    current = view(game)
                    assert current["step"] == due["step"]
                    assert current["sessionId"] != due["sessionId"]
                    game.call("respondExecution", **reply(current))
                    assert stock(game) == (11, 0)
            if not resume:
                with GameConnection(dotnet=rt, pipe=pipe) as game:
                    assert view(game) == due
        finally:
            server.stop()
    print("PASS packaged launcher adapter reconnect, server restart and stale callback")


def fixed_modes(previous):
    import subprocess
    earlier = root / "previous"
    with ZipFile(previous) as z:
        z.extractall(earlier)
    for mode in ["sim", "host"]:
        name = "legacy-" + mode
        path = root / (name + ".sim")
        # Capture commands against a reference setup, then run them through the old binary.
        class Recorder:
            def __init__(self):
                self.requests = []

            def call(self, op, **data):
                self.requests.append(json.dumps(dict(id=len(self.requests)+1, op=op, data=data)))

        log = Recorder()
        seed(log, mode=mode, count=1)
        log.call("advanceAutonomy", until=3 if mode == "host" else 1, batch=1, budget=16)
        log.call("save")
        raw = "\n".join(log.requests) + "\n"
        result = subprocess.check_output([rt, earlier / "SocietySim.Cli.dll", "connect", manifest, path],
                                         input=raw, text=True, timeout=20)
        assert all(json.loads(row)["ok"] for row in result.splitlines()[1:])
        saved = path.read_bytes()
        with connect(name) as g:
            reject(g, "executionStatus")
            reject(g, "advanceAutonomy", until=3, budget=3, batch=2, sessionId="stale")
            g.call("save")
            assert path.read_bytes() == saved
            if mode == "host":
                step = g.call("autonomyStatus", actorId="a0")["actor"]["step"]
                g.call("respondAutonomy", actorId="a0", token=step["token"], success=True)
            else:
                g.call("advanceAutonomy", until=3, budget=3, batch=2)
            assert stock(g) == (11, 0)
    print("PASS old v2 fixed sim and waiting host slots byte-identical on reopen, actions settled")


def no_switch_control():
    end = []
    for turns in (0, 1, 5):
        with connect("peer-" + str(turns)) as g:
            seed(g, travel=True, count=2, units=1)
            advance(g, 0)
            for _ in range(turns):
                for _ in range(2):
                    g.call("setExecutor", **change(view(g)))
            advance(g, 20)
            state = g.call("autonomyStatus", actorId="a0")["actor"]
            state.pop("owner")
            end.append((state, g.call("behaviorStatus", actorId="a0"), stock(g),
                        g.call("recall", actorId="a0"), g.call("recall", actorId="a1")))
    assert end[0] == end[1] == end[2]
    print("PASS identical gameplay with zero, one and five physical excursions during a contested trip")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable Python assertions")
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("archive", type=Path)
    p.add_argument("--dotnet", default="dotnet")
    p.add_argument("--previous-starter", type=Path)
    args = p.parse_args()
    rt = args.dotnet
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(args.archive) as archive:
            archive.extractall(root)
        sys.path.insert(0, str(root))
        from autonomy import MANIFEST, add_actor, site
        from client import GameConnection
        manifest = root / "mixed.json"
        manifest.write_text(json.dumps(MANIFEST), encoding="utf-8")
        boundary()
        receipt_corruption()
        settled_measurement()
        travel()
        split_deadline()
        generations()
        tamper()
        packaged_example()
        crash()
        launcher()
        no_switch_control()
        if args.previous_starter:
            fixed_modes(args.previous_starter)
        load_test()
        mixed_population(10000)
