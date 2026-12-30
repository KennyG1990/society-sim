"""End-to-end tests against a fresh extracted starter. Synthetic worlds and offline adapters only."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import time
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def reject(g, op, **data):
    try:
        g.call(op, **data)
    except ValueError:
        return
    raise AssertionError((op, data))


def connect(name="work"):
    return GameConnection(manifest, folder / (name + ".sim"), rt)


def status(g, actor):
    return g.call("autonomyStatus", actorId=actor)["actor"]


def stock(g, target):
    return g.call("behaviorStatus", targetId=target)["stock"]


def levels(g, actor):
    return {r["needId"]: r["level"] for r in g.call("behaviorStatus", actorId=actor)["levels"]}


def action(g, verb, effects, resource="r", **extras):
    return g.call("defineAction", **(dict(actionId=verb, version=1, resourceId=resource, duration=1, units=1,
                  effects=[dict(needId=k, delta=v) for k, v in effects.items()]) | extras))


def define(g, decay=0, quantity=100, targets=("t",), resource="r", gain=50):
    g.call("defineNeed", needId="n", capacity=100, decay=decay)
    g.call("defineResource", resourceId=resource, capacity=max(100, quantity))
    action(g, "use", {"n": gain}, resource=resource)
    for t in targets:
        g.call("supplyTarget", targetId=t, resourceId=resource, units=quantity, revision=1)


def populate(g, n, amount=20, home="nest"):
    for i in range(n):
        add_actor(g, f"u{i:05}", "unit", "n", amount, home=home)


def reply(g, actor, success):
    step = status(g, actor)["step"]
    return g.call("respondAutonomy", actorId=actor, token=step["token"], success=success)


def guide():
    guide_text = (folder / "autonomy.md").read_text(encoding="utf-8")
    assert (folder / "autonomy-rules.md").is_file()
    config = json.loads(guide_text.split("```json\n")[1].split("```")[0])
    path = folder / "guide.json"
    path.write_text(json.dumps(config))
    with GameConnection(path, dotnet=rt) as g:
        lines = guide_text.split("```jsonl\n")[1].split("```")[0].strip().splitlines()
        results = [g.call(row["op"], **row["data"]) for row in map(json.loads, lines)]
        assert results[-1]["stock"]["units"] == 2 and results[-1]["levels"][0]["level"] == 96
        assert results[-2]["actor"]["place"] == "bay"
    print("PASS published walkthrough executed verbatim")


def setup_checks():
    with connect("invalid") as g:
        define(g)
        reject(g, "autonomyStatus")
        for places in ([], [None], [site("a", ["x"])], [site("a"), site("a")], [site("a", ["a"])],
                       [site("a", [], ["t"]), site("b", [], ["t"])], [site("a", [None])]):
            reject(g, "setupAutonomy", sites=places)
        valid = [site("nest", [], ["t"])]
        reject(g, "setupAutonomy", sites=valid, execution="unknown")
        reject(g, "setupAutonomy", sites=valid, trials=[dict(resourceId="r", resistance=101, leverage=1)])
        assert g.call("setupAutonomy", sites=valid)["applied"]
        assert not g.call("setupAutonomy", sites=valid)["applied"]
        reject(g, "setupAutonomy", sites=[site("other")])
        reject(g, "enrollActor", actorId="ghost", home="nest")
        reject(g, "setPassage", **{"from": "nest", "to": "alien", "open": True, "revision": 1})
        before = g.call("autonomyStatus")
        for args in [dict(batch=0), dict(batch=2), dict(budget=0), dict(budget=513), dict(until=-1),
                     dict(until=10**12 + 1), dict(contextId=" ")]:
            reject(g, "advanceAutonomy", **(dict(batch=1, budget=1, until=1) | args))
        assert before == g.call("autonomyStatus")
        empty = g.call("advanceAutonomy", batch=1, budget=1, until=7)
        assert empty["events"] == [] and empty["tick"] == 7
        populate(g, 1)
        reject(g, "chooseAction", actorId="u00000", turn=1, tick=50, opportunities=[])
        reject(g, "resolveAction", actorId="u00000", intentId="x", tick=1, success=True)
        reject(g, "respondAutonomy", actorId="u00000", token="x", success=True)
        assert status(g, "u00000")["turns"] == 0
    print("PASS invalid setup, empty scheduler, conflicting authority and atomic rejections")


def run_batches(name, budget, reopen):
    with connect(name) as g:
        define(g, decay=1, quantity=49)
        g.call("setupAutonomy", sites=[site("nest", ["x"]), site("x", ["nest"], ["t"])])
        populate(g, 24)
        add_actor(g, "urgent", "other", "n", 0)
        g.call("save")
    trace = []
    batch = 0
    while True:
        with connect(name) as g:
            if batch:
                assert last == g.call("advanceAutonomy", **query)
            while True:
                batch += 1
                query = dict(until=9, batch=batch, budget=budget, contextId="same")
                last = g.call("advanceAutonomy", **query)
                assert last == g.call("advanceAutonomy", **query)
                reject(g, "advanceAutonomy", **(query | dict(contextId="fork")))
                assert len(last["events"]) <= budget
                trace.extend(last["events"])
                if batch == 7 and reopen:
                    g.call("save")
                    break
                if last["caughtUp"]:
                    assert trace[0]["actorId"] == "urgent"
                    assert len({e["actorId"] for e in trace if e["tick"] == 0}) == 25
                    assert stock(g, "t")["units"] == 0
                    return trace, [status(g, "u%05d" % i) for i in range(24)], stock(g, "t")


def fairness():
    expected = run_batches("big", 512, False)
    for budget in (1, 2, 7, 19):
        assert run_batches("batch" + str(budget), budget, True) == expected
    print("PASS urgency and deterministic traces across budgets 1,2,7,19,512 with mid-tie restart",
          len(expected[0]), "events")


def tradeoff():
    for amount in [1, 2]:
        with connect("plan" + str(amount)) as g:
            for need, size in [("tool", 1), ("n", 100)]:
                g.call("defineNeed", needId=need, capacity=size, decay=0)
            g.call("defineResource", resourceId="r", capacity=2)
            action(g, "prepare", {"tool": 1}, cost=30)
            action(g, "finish", {"tool": -1, "n": 99})
            action(g, "fallback", {"n": 5})
            g.call("supplyTarget", targetId="t", resourceId="r", units=amount, revision=1)
            g.call("setupAutonomy", sites=[site("nest", [], ["t"])])
            add_actor(g, "one", "any", "n", 1)
            g.call("addNeed", actorId="one", needId="tool", level=0)
            first = advance(g, 0)[0]["step"]
            if amount == 1:
                assert first["actionId"] == "fallback" and "nextAction" not in first
                continue
            assert first["actionId"] == "prepare" and first["nextAction"] == "finish"
            assert levels(g, "one") == dict(n=1, tool=0) and stock(g, "t")["reserved"] == 1
            g.call("save")
    with connect("plan2") as g:
        mid = advance(g, 1)
        assert mid[-1]["step"]["actionId"] == "finish" and levels(g, "one") == dict(n=1, tool=1)
        advance(g, 2)
        assert levels(g, "one") == dict(n=100, tool=0) and stock(g, "t")["units"] == 0
    print("PASS net-negative prerequisite, intermediate save, paid follow-up and one-unit fallback")


def spatial():
    traces = []
    for n in [1, 4]:
        with connect(f"hidden{n}") as g:
            define(g, quantity=n)
            g.call("setupAutonomy", sites=[site("nest", ["a", "b"]), site("a", ["nest"], ["t"]),
                                           site("b", ["nest"])], retention=3)
            populate(g, 1)
            first = advance(g, 0)
            traces.append((first, status(g, "u00000")))
            assert first[0]["step"]["destination"] == "a" and len(traces[-1][1]["sightings"]) == 1
            change = {"from": "nest", "to": "a", "open": False, "revision": 1}
            assert g.call("setPassage", **change)["applied"]
            assert not g.call("setPassage", **change)["applied"]
            reject(g, "setPassage", **(change | {"open": True}))
            next_steps = advance(g, 1)
            assert next_steps[0]["kind"] == "blocked" and next_steps[1]["step"]["destination"] == "b"
            assert stock(g, "t")["units"] == n
            assert all(s["siteId"] != "a" for s in status(g, "u00000")["sightings"])
            advance(g, 7)
            g.call("setPassage", **(change | {"open": True, "revision": 2}))
            assert any(e["kind"] == "completed" for e in advance(g, 17))
    assert traces[0] == traces[1]
    print("PASS unseen stock invariance, interrupted travel, local replanning and reopened route")


def moving():
    # The example in docs/autonomy-rules.md.
    with connect("moving") as g:
        define(g)
        g.call("setupAutonomy", sites=[site("west", ["east"], ["t"]), site("east", ["west"])])
        add_actor(g, "ada", "unit", "n", 100, home="west")
        advance(g, 5)
        assert status(g, "ada")["place"] == "west"
        text = (folder / "autonomy-rules.md").read_text(encoding="utf-8")
        example = json.loads(next(l for l in text.splitlines() if l.startswith('{"op":"moveHome"')))
        assert g.call(example["op"], **example["data"]) == {"applied": True}
        assert g.call(example["op"], **example["data"]) == {"applied": False}
        reject(g, "moveHome", actorId="ada", home="west", revision=1)
        reject(g, "moveHome", actorId="ada", home="moon", revision=2)
        assert not g.call("enrollActor", actorId="ada", home="west")["applied"]
        advance(g, 40)
        ada = status(g, "ada")
        assert ada["moved"] == {"home": "east", "revision": 1} and ada["profile"]["home"] == "west"
        assert ada["place"] == "east"
        g.call("save")
    with connect("moving") as g:
        assert status(g, "ada")["moved"]["home"] == "east"
    print("PASS somebody moves")


def host():
    who = "u00000"
    with connect("host") as g:
        define(g, quantity=3, targets=("a", "b"))
        g.call("setupAutonomy", sites=[site("nest", [], ["a", "b"])], execution="host")
        populate(g, 2)
        initial = advance(g, 0)
        assert initial[0]["step"]["targetId"] == "a"
        receipt = dict(actorId=who, token=initial[0]["step"]["token"], success=False)
        reject(g, "respondAutonomy", **receipt)
        advance(g, 1)
        assert g.call("autonomyStatus")["waiting"] == 2
        reject(g, "respondAutonomy", **(receipt | dict(actorId="u00001")))
        g.call("save")
    with connect("host") as g:
        assert g.call("respondAutonomy", **receipt) == g.call("respondAutonomy", **receipt)
        reject(g, "respondAutonomy", **(receipt | dict(success=True)))
        assert len(g.call("recall", actorId=who)) == 1
        assert levels(g, who) == dict(n=20)
        g.call("save")
    with connect("host") as g:
        next_action = advance(g, 1)[0]
        assert next_action["step"]["targetId"] == "b"
        assert status(g, "u00001")["waiting"] and not status(g, "u00001")["experience"]
        advance(g, 3)
        reply(g, who, True)
        assert stock(g, "b")["units"] == 2
        reply(g, "u00001", False)
        assert stock(g, "a")["units"] == 3 and stock(g, "a")["reserved"] == 0
        assert len(status(g, who)["experience"]) == 2
    print("PASS private learned preference without cooldown, held peer, missed and repeated replies")


def host_boundary():
    with connect("bound") as g:
        g.call("defineNeed", needId="food", capacity=100, decay=0, weight=2)
        g.call("defineNeed", needId="energy", capacity=100, decay=1)
        g.call("defineResource", resourceId="r", capacity=5)
        for i in range(35):
            action(g, f"costly{i}", dict(food=1), cost=1000000)
        action(g, "work", dict(food=20, energy=-4), duration=2)
        g.call("supplyTarget", targetId="t", resourceId="r", units=5, revision=1)
        g.call("setupAutonomy", sites=[site("nest", [], ["t"])], execution="host")
        add_actor(g, "a", "x", "food", 50)
        g.call("addNeed", actorId="a", needId="energy", level=6)
        paused = g.call("advanceAutonomy", until=99, batch=1, budget=512)
        assert paused["tick"] == 2 and not paused["caughtUp"] and paused["waiting"] == 1
        assert paused["events"][-1]["step"]["actionId"] == "work"
        reply(g, "a", True)
        assert levels(g, "a") == dict(food=70, energy=0)
    with connect("crossing") as g:
        define(g)
        g.call("setupAutonomy", sites=[site("nest", ["left", "right"]), site("left"), site("right", [], ["t"])],
               execution="host")
        populate(g, 1)
        events = advance(g, 1)
        token = events[0]["step"]["token"]
        assert events[0]["step"]["destination"] == "left"
        g.call("save")
    slot = folder / "crossing.sim"
    before = slot.read_bytes()
    def redirect(image):
        image["behavior"]["autonomy"]["minds"][0]["step"]["destination"] = "right"
    corrupt(slot, redirect)
    assert slot.read_bytes() == before
    with connect("crossing") as g:
        reply(g, "u00000", False)
        second = advance(g, 1)[0]
        assert second["step"]["destination"] == "right"
        assert all(x["siteId"] == "nest" for x in status(g, "u00000")["sightings"])
        advance(g, 2)
        reject(g, "respondAutonomy", actorId="u00000", token=token, success=True)
        assert status(g, "u00000")["place"] == "nest"
        reply(g, "u00000", True)
        assert status(g, "u00000")["place"] == "right"
    print("PASS long host horizon, 36th verb, altered destination, unconfirmed arrival, alternate exit")


def corrupt(slot, mutate):
    original = slot.read_bytes()
    header, raw = original.split(b"\n", 1)
    data = json.loads(raw[32:])
    mutate(data)
    payload = json.dumps(data).encode()
    slot.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with GameConnection(manifest, slot, rt, hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Impossible state was accepted")
    except ValueError as error:
        assert "Invalid behavior checkpoint" in str(error), error
    finally:
        slot.write_bytes(original)


def mixed_snapshot():
    from autonomy import seed
    name = "snapshot"
    slot = folder / (name + ".sim")
    with connect(name) as g:
        seed(g)
        advance(g, 2)
        ticket = g.call("beginSave")
        advance(g, 20)
        for _ in range(200):
            ack = g.call("saveStatus", **ticket)
            if ack["state"] == "durable":
                break
            time.sleep(.01)
        assert ack["state"] == "durable"
        live = status(g, "scout")
        live_store = stock(g, "flower")
    def invalid_range(image):
        mind = next(m for m in image["behavior"]["autonomy"]["minds"] if m["profile"]["actorId"] == "scout")
        mind["techniques"][0]["high"] = 61
    corrupt(slot, invalid_range)
    def false_count(image):
        mind = next(m for m in image["behavior"]["autonomy"]["minds"] if m["profile"]["actorId"] == "scout")
        mind["techniques"][0]["tests"] = 6
    corrupt(slot, false_count)
    with GameConnection(manifest, slot, rt, ack["payloadSha256"]) as g:
        assert g.call("autonomyStatus")["tick"] == 2
        assert status(g, "scout")["techniques"][0]["tests"] == 1
        assert stock(g, "flower")["reserved"] == 1
        g.call("configure", **(MANIFEST | {"enable": []}))
        reject(g, "autonomyStatus")
        g.call("save")
    with connect(name) as g:
        advance(g, 20)
        assert live == status(g, "scout") and live_store == stock(g, "flower")
    print("PASS immutable background snapshot, rejected impossible bounds, dormant module and live continuation")


def experiments():
    # Generate 100 hidden thresholds on named resources, no action or setting table per domain.
    count = 0
    for offset in range(0, 100, 25):
        with connect(f"law{offset}") as g:
            g.call("defineNeed", needId="n", capacity=100, decay=0)
            places, laws = [], []
            for value in range(offset + 1, offset + 26):
                name = f"m{value}"
                g.call("defineResource", resourceId=name, capacity=9)
                action(g, "try"+name, {"n": 100}, resource=name)
                g.call("supplyTarget", targetId=name, resourceId=name, units=9, revision=1)
                places.append(site(name, [], [name]))
                laws.append(dict(resourceId=name, resistance=7*value - 2, leverage=7))
            g.call("setupAutonomy", sites=places, trials=laws)
            for place in places:
                add_actor(g, place["siteId"], "unknown", "n", 0, home=place["siteId"])
            events = advance(g, 10)
            for i, place in enumerate(places):
                name = place["siteId"]
                history = [e for e in events if e["actorId"] == name]
                assert history[0]["step"]["setting"] == 50
                knowledge = status(g, name)["techniques"][0]
                assert knowledge["source"] == name and "teacher" not in knowledge
                assert knowledge["setting"] == offset+i+1 and 1 <= knowledge["tests"] <= 7
                assert knowledge["verifiedAt"] == knowledge["tests"]
                assert stock(g, name)["units"] + knowledge["tests"] == 9
                assert levels(g, name) == dict(n=100)
                count += knowledge["tests"]
            g.call("save")
        with connect(f"law{offset}") as g:
            assert g.call("autonomyStatus")["population"] == 25
    print("PASS all 100 hidden thresholds in", count, "paid probes")


def transmission():
    from autonomy import seed
    for group in ("local", "private"):
        with connect(group) as g:
            seed(g)
            advance(g, 8)
            add_actor(g, "peer", "arbitrary", "energy", 60, share=group == "local")
            advance(g, 8)
            heard = status(g, "peer")["techniques"]
            if group == "local":
                assert heard[0]["source"] == "scout" and heard[0]["tests"] == 0
                assert "verifiedAt" not in heard[0]
            else:
                assert not heard
            g.call("save")
        with connect(group) as g:
            trace = advance(g, 10)
            test = next(e for e in trace if e["actorId"] == "peer" and e["kind"] == "test")
            assert test["step"]["setting"] == (73 if group == "local" else 50)
            skill = status(g, "peer")["techniques"][0]
            assert skill["tests"] == 1
            assert (skill.get("verifiedAt") == 10) == (group == "local")
            g.call("save")
    print("PASS local instruction vs isolated control and independent practice across restart")


def combined(name, share, budget):
    # An unfamiliar vocabulary. A prerequisite is costly and on a different site.
    with connect(name) as g:
        for key, size in [("flux", 100), ("lens", 1)]:
            g.call("defineNeed", needId=key, capacity=size, decay=0)
        for resource in ("ore", "light"):
            g.call("defineResource", resourceId=resource, capacity=20)
            g.call("supplyTarget", targetId=resource, resourceId=resource, units=20, revision=1)
        action(g, "shape", {"lens": 1}, resource="ore", cost=50)
        action(g, "collect", {"flux": 90, "lens": -1}, resource="light")
        g.call("setupAutonomy", sites=[site("hub", ["ridge"], ["ore"]), site("ridge", ["hub"], ["light"])],
               trials=[dict(resourceId="light", resistance=185, leverage=3)])
        add_actor(g, "unit-a", "automaton", "flux", 10, home="hub")
        g.call("addNeed", actorId="unit-a", needId="lens", level=0)
        trace = advance(g, 15, budget)
        scout = status(g, "unit-a")
        assert scout["place"] == "hub" and levels(g, "unit-a") == dict(lens=0, flux=100)
        assert scout["techniques"][0]["setting"] == 62
        assert scout["techniques"][0]["tests"] == 3
        assert any(e["kind"] == "act" and e["step"].get("nextAction") == "collect" for e in trace)
        assert stock(g, "ore")["units"] == stock(g, "light")["units"] == 17
        add_actor(g, "unit-b", "other-kind", "flux", 10, home="hub", share=share)
        g.call("addNeed", actorId="unit-b", needId="lens", level=0)
        trace.extend(advance(g, 18, budget))
        g.call("save")
    with connect(name) as g:
        trace.extend(advance(g, 30, budget))
        learner = status(g, "unit-b")
        skill = learner["techniques"][0]
        assert skill["tests"] == (1 if share else 3) and skill["verifiedAt"] == (20 if share else 28)
        assert skill["source"] == ("unit-a" if share else "unit-b")
        assert levels(g, "unit-b") == dict(lens=0, flux=100)
        assert stock(g, "ore")["units"] == stock(g, "light")["units"] == (16 if share else 14)
        assert sum(e["losses"] for e in learner["experience"]) == (0 if share else 2)
        return trace, learner


def operator():
    from check_operator import Server
    import uuid
    name = "autonomy-" + uuid.uuid4().hex[:12]
    for phase in ("start", "resume"):
        server = Server(folder, name, rt)
        try:
            server.wait(lambda s: s["health"] == "Waiting for adapter")
            with GameConnection(dotnet=rt, pipe=name) as g:
                g.call("configure", **(MANIFEST | dict(world=g.setup["world"])))
                if phase == "start":
                    define(g)
                    g.call("setupAutonomy", sites=[site("nest", [], ["t"])], execution="host")
                    populate(g, 1)
                    advance(g, 1)
                    token = status(g, "u00000")["step"]["token"]
                else:
                    r = dict(actorId="u00000", token=token, success=True)
                    assert g.call("respondAutonomy", **r) == g.call("respondAutonomy", **r)
                    assert stock(g, "t")["units"] == 99 and levels(g, "u00000")["n"] == 70
        finally:
            server.stop()
    print("PASS packaged server stop with a pending receipt, reconnect and replay")


def legacy(previous):
    old = folder / "legacy"
    with ZipFile(previous) as z:
        z.extractall(old)
    path = folder / "v1.sim"
    setup = [("bindActor", dict(actorId="z", hostKey="local/z", kind="z")),
             ("defineNeed", dict(needId="n", capacity=100, decay=0)),
             ("defineResource", dict(resourceId="r", capacity=4)),
             ("defineAction", dict(actionId="eat", resourceId="r", version=1, units=1, duration=1,
                                   effects=[dict(needId="n", delta=10)])),
             ("addNeed", dict(needId="n", actorId="z", level=10)),
             ("supplyTarget", dict(resourceId="r", targetId="t", units=4, revision=1)),
             ("chooseAction", dict(actorId="z", turn=1, tick=0, opportunities=[dict(targetId="t")])),
             ("save", {})]
    raw = "".join(json.dumps(dict(id=i, op=op, data=data))+"\n" for i,(op,data) in enumerate(setup, 1))
    output = subprocess.check_output([rt, old / "SocietySim.Cli.dll", "connect", manifest, path],
                                     input=raw, text=True)
    rows = list(map(json.loads, output.splitlines()))
    assert all(r["ok"] for r in rows[1:])
    saved = path.read_bytes()
    with GameConnection(manifest, path, rt) as g:
        reject(g, "setupAutonomy", sites=[site("nest", [], ["t"])])
        g.call("save")
        assert path.read_bytes() == saved
        g.call("resolveAction", actorId="z", intentId=rows[-2]["result"]["intent"]["intentId"], tick=1, success=True)
        assert stock(g, "t")["units"] == 3
        g.call("setupAutonomy", sites=[site("nest", [], ["t"])])
        g.call("enrollActor", actorId="z", home="nest")
        advance(g, 2)
        assert levels(g, "z") == {"n": 30} and stock(g, "t")["units"] == 2
    print("PASS v1 byte-identical pending slot, manual settlement and explicit autonomy transition")


def scale(size):
    fast = MANIFEST | dict(enable=["identity", "behavior"])
    manifest.write_text(json.dumps(fast))
    before = time.monotonic()
    with connect("scale") as g:
        define(g, decay=1, quantity=size*2)
        g.call("setupAutonomy", sites=[site("nest", [], ["t"])])
        populate(g, size)
        start = time.monotonic()
        trace = advance(g, 4, 512)
        spent = time.monotonic() - start
        assert len([e for e in trace if e["kind"] == "completed"]) == size * 2
        assert len({e["actorId"] for e in trace if e["kind"] == "completed"}) == size
        assert not stock(g, "t")["units"] and not stock(g, "t")["reserved"]
        g.call("save")
    with connect("scale") as g:
        assert g.call("autonomyStatus")["population"] == size
        assert status(g, f"u{size-1:05}")["turns"] == 3
        assert stock(g, "t")["units"] == 0
    print(f"PASS {size} actors, {len(trace)} events, {spent:.2f}s advancing, {time.monotonic()-before:.2f}s total, "
          f"{(folder/'scale.sim').stat().st_size} bytes")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Tests need assertions")
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--previous-starter", type=Path)
    parser.add_argument("--scale", type=int, default=128, choices=(128, 1000, 10000))
    args = parser.parse_args()
    rt = args.dotnet
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        with ZipFile(args.archive) as archive:
            archive.extractall(folder)
        sys.path.insert(0, str(folder))
        from client import GameConnection
        from autonomy import MANIFEST, advance, add_actor, site, run
        manifest = folder / "world.json"
        manifest.write_text(json.dumps(MANIFEST))
        demo = run(rt)
        assert demo["stock"] == {"flower": 0, "grove": 19, "moss": 7}
        assert (32, "scout", "bank") in demo["arrivals"] and (33, "scout", "hill") in demo["arrivals"]
        guide()
        setup_checks()
        fairness()
        spatial()
        moving()
        tradeoff()
        host()
        host_boundary()
        mixed_snapshot()
        transmission()
        experiments()
        assert combined("linked", True, 1) == combined("linked2", True, 512)
        combined("solo", False, 7)
        print("PASS mobile prerequisite, hidden calibration, social savings and matching trace after restart")
        operator()
        if args.previous_starter:
            legacy(args.previous_starter)
        scale(args.scale)
