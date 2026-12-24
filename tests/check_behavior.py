"""Exercise the packaged adapter and JSON-lines behavior contract with synthetic worlds only."""
import argparse
import hashlib
import json
from pathlib import Path
import random
import sys
import time
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def reject(g, op, match="", **request):
    try:
        g.call(op, **request)
    except ValueError as error:
        assert match.lower() in str(error).lower(), error
        return
    raise AssertionError((op, request))


def bind(g, name, tags=("tube",), witness=True):
    g.call("bindActor", actorId=name, kind="unnamed", hostKey="world/" + name,
           tags=list(tags), capabilities=["witness"] if witness else [])


def station(g, name, amount=1, revision=1):
    return g.call("supplyTarget", targetId=name, resourceId="q", units=amount, revision=revision)


def offer(actor, turn, tick, *places):
    return dict(actorId=actor, turn=turn, tick=tick, opportunities=[dict(targetId=p) for p in places])


def status(g, actor="a", target="t"):
    return g.call("behaviorStatus", actorId=actor, targetId=target)


def levels(view):
    return {s["needId"]: s["level"] for s in view["levels"]}


def complete(choice, success, tick=None):
    from behavior import receipt
    r = receipt(choice, success)
    if tick is not None:
        r["tick"] = tick
    return r


RULE = dict(actionId="v", version=1, resourceId="q", units=1, requiredTag="tube", duration=3,
            effects=[dict(needId="fuel", delta=20)], retryDelay=5)


def baseline(g, active):
    reject(g, "defineAction", "disabled", **RULE)
    reject(g, "configure", "missingModule", **(active | {"enable": ["behavior"]}))
    reject(g, "configure", "missingProvider", **(active | {"provides": ["actorIds"]}))
    assert g.call("sessionStats")["enabled"] == []
    g.call("configure", **active)
    assert g.call("defineAction", **RULE) == dict(applied=False, missingNeeds=["fuel"], missingResources=["q"])
    assert g.call("behaviorDefinitions") == dict(needs=[], resources=[], actions=[])
    need = dict(needId="fuel", capacity=100, decay=1)
    resource = dict(resourceId="q", capacity=8)
    for op, body in [("defineNeed", need), ("defineResource", resource), ("defineAction", RULE)]:
        assert g.call(op, **body)["applied"]
        assert not g.call(op, **body)["applied"]
    reject(g, "defineNeed", "conflicting", **(need | dict(capacity=101)))
    reject(g, "defineResource", "conflicting", **(resource | dict(capacity=101)))
    reject(g, "addNeed", "actor", actorId="ghost", needId="fuel", level=0)
    previous = g.call("behaviorDefinitions")
    for patch in [dict(version=0), dict(version=3), dict(units=-1), dict(units=10, version=2),
                  dict(duration=0), dict(retryDelay=-1), dict(cost=-200), dict(script="invalid"),
                  dict(effects=[None]), dict(effects=[]), dict(effects=RULE["effects"] * 2),
                  dict(effects=[dict(needId="fuel", delta=-3)]), dict(effects=None),
                  dict(actionId=" "), dict(actionId="z" * 257), dict(requiredTag="wrong")]:
        reject(g, "defineAction", **(RULE | patch))
    assert previous == g.call("behaviorDefinitions")
    for name in ("a", "b", "c", "d"):
        bind(g, name, () if name == "c" else ("tube",), name != "b")
        assert g.call("addNeed", actorId=name, needId="fuel", level=100 if name == "d" else 50)["applied"]
    for name in ("t", "u", "hidden"):
        assert station(g, name)["applied"]
        assert not station(g, name)["applied"]
    reject(g, "supplyTarget", "revision", targetId="t", resourceId="q", units=1, revision=3)
    reject(g, "supplyTarget", "capacity", targetId="t", resourceId="q", units=8, revision=2)
    assert g.call("chooseAction", **offer("c", 1, 0, "t"))["state"] == "idle"  # no tag
    assert g.call("chooseAction", **offer("d", 1, 0, "t"))["state"] == "idle"  # satiated
    assert g.call("chooseAction", **offer("b", 1, 0))["state"] == "idle"       # no observation
    first = offer("a", 1, 2, "u", "t")
    for patch in [dict(tick=-1), dict(tick=2**63-1), dict(turn=2), dict(opportunities=[None]),
                  dict(opportunities=[dict(targetId="t", cost=-1)]), dict(opportunities=[dict(targetId="t")] * 2),
                  dict(opportunities=[dict(targetId="missing")]), dict(opportunities=None)]:
        reject(g, "chooseAction", **(first | patch))
    assert status(g)["tick"] == 0 and levels(status(g)) == {"fuel": 50}
    decision = g.call("chooseAction", **first)
    assert decision["intent"]["targetId"] == "t"
    assert decision == g.call("chooseAction", **offer("a", 1, 2, "t", "u"))
    reject(g, "chooseAction", "conflicting", **offer("a", 1, 2, "u"))
    reject(g, "chooseAction", "pending", **offer("a", 2, 2, "t"))
    assert g.call("chooseAction", **offer("b", 2, 2, "t"))["state"] == "idle"
    reject(g, "defineAction", "pending", **(RULE | dict(version=2)))
    reject(g, "resolveAction", "due", **complete(decision, True, 4))
    reject(g, "resolveAction", "intent", **(complete(decision, True) | dict(actorId="b")))
    assert g.call("recall", actorId="a") == []
    assert status(g)["stock"]["reserved"] == 1 and levels(status(g)) == {"fuel": 48}
    return decision


def durable(g, ticket):
    for _ in range(500):
        state = g.call("saveStatus", ticket=ticket)
        if state["state"] == "durable":
            return state["payloadSha256"]
        assert state["state"] == "writing", state
        time.sleep(.01)
    raise TimeoutError("snapshot")


def memory_setting(args, turn):
    """setActionMemory over JSON lines. Nothing here is saved."""
    from client import GameConnection
    for mode, kept in [("all", 1), ("failed", 0), ("none", 0)]:
        with GameConnection(*args) as g:
            assert "actionMemory" not in status(g)
            before = len(g.call("recall", actorId="a"))
            reject(g, "setActionMemory", "invalid", revision=1, mode="some")
            assert g.call("setActionMemory", revision=1, mode=mode)["applied"]
            assert not g.call("setActionMemory", revision=1, mode=mode)["applied"]
            reject(g, "setActionMemory", "next", revision=3, mode=mode)
            assert status(g)["actionMemory"] == dict(revision=1, mode=mode)
            assert g.call("resolveAction", **complete(g.call("chooseAction", **turn), True))["state"] == "completed"
            assert len(g.call("recall", actorId="a")) == before + kept, mode


def finding_out(folder, dotnet):
    """setInquiry over JSON lines: a shelf that only fills up when somebody carries a crate. Nobody tells them."""
    from client import GameConnection
    path, slot = folder / "inquiry.json", folder / "inquiry.sim"
    path.write_text(json.dumps(dict(version=1, world="inquiry", enable=["identity", "behavior"],
                                    provides=["actorIds", "opportunities", "actionOutcomes"])))
    def mind(g):
        return g.call("autonomyStatus", actorId="a")["actor"]
    work = dict(actionId="carry", version=1, resourceId="crate", units=1, duration=1, effects=[dict(needId="rest", delta=-1)])
    with GameConnection(path, slot, dotnet) as g:
        for name in ("food", "rest"):
            g.call("defineNeed", needId=name, capacity=100, decay=1 if name == "food" else 0)
        for name in ("meal", "crate"):
            g.call("defineResource", resourceId=name, capacity=1000)
        reject(g, "defineAction", "positive", **work)
        for wrong in [dict(revision=2), dict(maxFindings=0), dict(maxFindings=65), dict(withinTicks=0), dict(answer="carry")]:
            reject(g, "setInquiry", **(dict(revision=1, maxFindings=8, withinTicks=5) | wrong))
        assert "inquiry" not in g.call("behaviorStatus")
        setting = dict(revision=1, maxFindings=8, withinTicks=5)
        assert g.call("setInquiry", **setting)["applied"] and not g.call("setInquiry", **setting)["applied"]
        assert g.call("behaviorStatus")["inquiry"] == setting
        g.call("defineAction", **work)
        g.call("defineAction", actionId="eat", version=1, resourceId="meal", units=1, duration=1, effects=[dict(needId="food", delta=40)])
        g.call("supplyTarget", targetId="shelf", resourceId="meal", units=1, revision=1)
        g.call("supplyTarget", targetId="back", resourceId="crate", units=1000, revision=1)
        g.call("setupAutonomy", sites=[dict(siteId="shop", neighbors=[], targets=["shelf", "back"])])
        bind(g, "a", (), False)
        for name in ("food", "rest"):
            g.call("addNeed", actorId="a", needId=name, level=50)
        g.call("enrollActor", actorId="a", home="shop")
        reasons, meals, stocked = set(), 0, 1
        for tick in range(1, 200):
            reply = g.call("advanceAutonomy", until=tick, budget=64, batch=tick)
            for event in reply["events"]:
                if event["kind"] != "completed":
                    continue
                meals += event["step"]["actionId"] == "eat"
                if event["step"]["actionId"] == "carry":
                    stocked += 1
                    g.call("supplyTarget", targetId="shelf", resourceId="meal", units=2, revision=stocked)
            choice = mind(g).get("choice")
            if choice and choice["tick"] == tick:
                reasons.add((choice["reason"], choice.get("goalId")))
        assert {("trial", "short:meal"), ("remedy", "short:meal")} <= reasons, reasons
        assert meals > 3 and levels(g.call("behaviorStatus", actorId="a"))["food"] > 0, meals
        known = mind(g)["inquiry"]
        carried = next(r for r in known["remedies"] if r.get("actionId") == "carry")
        assert carried["better"] > 1 and known["last"]["better"], known
        g.call("save")
    with GameConnection(path, slot, dotnet) as g:
        assert mind(g)["inquiry"] == known and g.call("behaviorStatus")["inquiry"] == setting
        # Somebody new has no idea, but can ask.
        for wrong in [dict(tellHops=0), dict(tellHops=4), dict(watch="yes")]:
            reject(g, "setInquiry", **(setting | dict(revision=2) | wrong))
        setting |= dict(revision=2, watch=True, tellHops=1)
        assert g.call("setInquiry", **setting)["applied"] and g.call("behaviorStatus")["inquiry"] == setting
        bind(g, "b", (), False)
        for name in ("food", "rest"):
            g.call("addNeed", actorId="b", needId=name, level=30)
        g.call("enrollActor", actorId="b", home="shop")
        for tick in range(200, 260):
            for event in g.call("advanceAutonomy", until=tick, budget=64, batch=tick)["events"]:
                if event["kind"] == "completed" and event["step"]["actionId"] == "carry":
                    stocked += 1
                    g.call("supplyTarget", targetId="shelf", resourceId="meal", units=2, revision=stocked)
            told = g.call("autonomyStatus", actorId="b")["actor"].get("inquiry", {}).get("heard")
            if told:
                break
        assert [(h["actionId"], h["from"], h["source"], h["hops"]) for h in told] == [("carry", "a", "a", 1)], told
        assert "heard" not in mind(g)["inquiry"], "They have nothing to tell yet."
    print("PASS an actor finds out what fills the shelf, still knows after a restart and tells others")


def lifecycle(folder, dotnet):
    from client import GameConnection
    from behavior import ACTIVE, EMPTY
    path, slot = folder / "mod.json", folder / "world.sim"
    args = path, slot, dotnet
    path.write_text(json.dumps(EMPTY))
    with GameConnection(*args) as g:
        decision = baseline(g, ACTIVE)
        ticket = g.call("beginSave")["ticket"]
        assert g.call("resolveAction", **complete(decision, True))["state"] == "completed"
        g.call("defineAction", **(RULE | dict(version=2)))
        digest = durable(g, ticket)
    opening = slot.read_bytes()
    path.write_text(json.dumps(ACTIVE))
    with GameConnection(*args, digest) as g:
        assert status(g)["pending"] == 1 and status(g, "b")["lastDecision"]["state"] == "idle"
        assert g.call("behaviorDefinitions")["actions"][0]["version"] == 1
        assert not g.call("recall", actorId="a")
        g.call("configure", **EMPTY)
        reject(g, "behaviorStatus", "disabled")
        g.call("configure", **ACTIVE)
        assert status(g)["lastDecision"] == decision
        declined = complete(decision, False, 2)
        assert g.call("resolveAction", **declined) == g.call("resolveAction", **declined)
        assert status(g)["stock"]["units"] == 1 and levels(status(g))["fuel"] == 48
        reject(g, "resolveAction", "conflicting", **complete(decision, True))
        assert len(g.call("recall", actorId="a")) == 1
        assert g.call("chooseAction", **offer("a", 2, 2, "t"))["state"] == "idle"
        b = g.call("chooseAction", **offer("b", 3, 2, "t"))
        assert b["state"] == "pending"
        g.call("resolveAction", **complete(b, True))
        assert not g.call("recall", actorId="b")
        assert levels(status(g, "b"))["fuel"] == 65
        assert status(g)["stock"]["units"] == 0
        assert station(g, "t", revision=2)["applied"]
        assert g.call("chooseAction", **offer("a", 3, 6, "t"))["state"] == "idle"
        g.call("save")
    memory_setting(args, offer("a", 4, 7, "t"))
    with GameConnection(*args) as g:
        v = g.call("chooseAction", **offer("a", 4, 7, "t"))
        assert v["state"] == "pending"
        reject(g, "resolveAction", "intent", **declined)
        g.call("configure", **(ACTIVE | dict(enable=["identity"])))
        g.call("bindActor", actorId="a", hostKey="world/a", kind="unnamed", tags=[],
               capabilities=["witness"], expectedRevision=1)
        g.call("save")
    with GameConnection(*args) as g:
        reject(g, "resolveAction", "eligible", **complete(v, True))
        g.call("resolveAction", **complete(v, False))
        assert status(g)["stock"]["reserved"] == 0
        replacement = RULE | dict(version=2, effects=[dict(needId="fuel", delta=35)])
        assert g.call("defineAction", **replacement)["applied"]
        reject(g, "defineAction", "next", **RULE)
        g.call("save")
    with GameConnection(*args) as g:
        assert g.call("behaviorDefinitions")["actions"][0]["version"] == 2
        assert g.call("resolveAction", **complete(v, False))["state"] == "declined"
    # Divergent future after an exact rewind. A late reply for the first timeline must fail.
    endings = []
    for place in ["u", "t", "u"]:
        slot.write_bytes(opening)
        with GameConnection(*args, digest) as g:
            assert g.call("recall", actorId="a") == []
            g.call("resolveAction", **complete(decision, False, 2))
            next_choice = g.call("chooseAction", **offer("a", 2, 8, place))
            if place == "u":
                stale = complete(next_choice, True)
            else:
                reject(g, "resolveAction", "intent", **stale)
            result = g.call("resolveAction", **complete(next_choice, True))
            assert result == g.call("resolveAction", **complete(next_choice, True))
            assert len(g.call("recall", actorId="a")) == 2
            g.call("save")
        endings.append(hashlib.sha256(slot.read_bytes()).hexdigest())
    assert endings[0] == endings[2] != endings[1]
    # A well-framed checkpoint with internally inconsistent reservations is invalid.
    header, raw = opening.split(b"\n", 1)
    image = json.loads(raw[32:])
    for target in image["behavior"]["targets"]:
        target["reserved"] = 0
    payload = json.dumps(image).encode()
    slot.write_bytes(header + b"\n" + hashlib.sha256(payload).digest() + payload)
    try:
        with GameConnection(*args, hashlib.sha256(payload).hexdigest()):
            raise AssertionError("Orphan intent was accepted")
    except ValueError as error:
        assert "Invalid behavior checkpoint" in str(error)
    print("PASS replay, recovery, identity, retry, stock and branch checks", endings[0])


def forks(folder, dotnet):
    from client import GameConnection
    from behavior import ACTIVE
    path = folder / "branch.json"
    path.write_text(json.dumps(ACTIVE))
    for branch in ["first", "second"]:
        with GameConnection(path, dotnet=dotnet) as g:
            bind(g, "a")
            g.call("defineNeed", needId="fuel", capacity=100, decay=0)
            g.call("defineResource", resourceId="q", capacity=1)
            g.call("defineAction", **RULE)
            g.call("addNeed", actorId="a", needId="fuel", level=50)
            station(g, "t")
            choice = g.call("chooseAction", **offer("a", 1, 0, "t"), contextId=branch)
            if branch == "first":
                stale = complete(choice, True)
                continue
            reject(g, "resolveAction", "intent", **stale)
            assert status(g)["stock"]["reserved"] == 1
            g.call("resolveAction", **complete(choice, False, 10**12 - 5))
            # A fresh verb revision can still finish within the final five ticks.
            g.call("defineAction", **(RULE | dict(version=2)))
            choice = g.call("chooseAction", **offer("a", 2, 10**12 - 3, "t"))
            assert choice["intent"]["dueTick"] == 10**12
            g.call("resolveAction", **complete(choice, True))
            station(g, "t", revision=2)
            assert g.call("chooseAction", **offer("a", 3, 10**12, "t"))["state"] == "idle"
    print("PASS equal-input timeline separation and tick ceiling")


def tradeoff(folder, dotnet):
    from client import GameConnection
    from behavior import ACTIVE
    path = folder / "costs.json"
    path.write_text(json.dumps(ACTIVE))
    with GameConnection(path, dotnet=dotnet) as g:
        for need, decay, weight in [("food", 0, 2), ("effort", 1, 1)]:
            g.call("defineNeed", needId=need, capacity=100, decay=decay, weight=weight)
        g.call("defineResource", resourceId="q", capacity=3)
        station(g, "t", 3)
        for actor in ("a", "b"):
            bind(g, actor)
            g.call("addNeed", actorId=actor, needId="food", level=50)
            g.call("addNeed", actorId=actor, needId="effort", level=6)
        # With weight 1, the cheap gain of 11 wins. With weight 2, a costly gain of 20 wins.
        for verb, effects in [("costly", [("food", 20), ("effort", -4)]), ("cheap", [("food", 11)])]:
            g.call("defineAction", actionId=verb, version=1, resourceId="q", units=1, duration=2,
                   effects=[dict(needId=k, delta=v) for k, v in effects])
        first, late = [g.call("chooseAction", **offer(a, 1, 0, "t")) for a in ("a", "b")]
        for c in (first, late):
            assert c["intent"]["actionId"] == "costly" and c["intent"]["score"] == 2432
        g.call("resolveAction", **complete(first, True))
        assert levels(status(g)) == dict(food=70, effort=0)
        before = status(g, "b")
        reject(g, "resolveAction", "insufficient", **complete(late, True, 3))
        assert status(g, "b") == before and not g.call("recall", actorId="b")
        g.call("resolveAction", **complete(late, False, 3))
        after = status(g, "b")
        assert levels(after) == dict(food=50, effort=3)
        assert after["stock"]["units"] == 2 and after["stock"]["reserved"] == 0
        assert g.call("chooseAction", **offer("b", 2, 3, "t"))["intent"]["actionId"] == "cheap"
    print("PASS weighted tradeoffs, late payment rejection and affordable fallback")


def walkthrough(folder, dotnet):
    """Run the published transcript through the operator server, including a process restart."""
    from check_operator import Server
    from client import GameConnection
    import uuid
    guide = (folder / "runtime-behavior.md").read_text(encoding="utf-8")
    config = json.loads(guide.split("```json\n", 1)[1].split("```", 1)[0])
    requests = guide.split("```jsonl\n", 1)[1].split("```", 1)[0].strip().splitlines()
    name = "behavior-" + uuid.uuid4().hex[:12]
    for phase in ("choose", "resolve", "recover"):
        server = Server(folder, name, dotnet)
        try:
            server.wait(lambda sample: sample["health"] == "Waiting for adapter")
            with GameConnection(dotnet=dotnet, pipe=name) as g:
                g.call("configure", **(config | dict(world=g.setup["world"])))
                if phase == "choose":
                    for row in map(json.loads, requests):
                        result = g.call(row["op"], **row["data"])
                        if row["id"] == 2:
                            assert result == dict(applied=False, missingNeeds=["energy"], missingResources=["nectar"])
                    decision = result
                    assert decision["intent"]["dueTick"] == 3
                elif phase == "resolve":
                    assert status(g, "a", "east")["lastDecision"] == decision
                    g.call("resolveAction", **complete(decision, True))
                else:
                    view = status(g, "a", "east")
                    assert levels(view) == dict(energy=52) and view["stock"]["units"] == 0
                    assert view["lastDecision"]["state"] == "completed"
        finally:
            server.stop()
    print("PASS documented JSONL, packaged operator and two server restarts")


def shutdown(folder, dotnet):
    """Cut the Windows client connection at shutdown. A real final-write error must still fail."""
    import os
    import uuid
    from check_operator import Server
    if os.name != "nt":
        return
    name = "exit-" + uuid.uuid4().hex[:12]
    slot = folder / "operator.sim"
    for n in range(4):
        server = Server(folder, name, dotnet)
        try:
            server.wait(lambda sample: sample["health"] == "Waiting for adapter")
            with open(r"\\.\pipe" + "\\" + name, "r+b", buffering=0) as client:
                assert json.loads(client.readline())["ready"]
                request = dict(id=1, op="registerActor", data=dict(actorId=f"exit-{n}"))
                client.write((json.dumps(request) + "\n").encode())
                assert json.loads(client.readline())["ok"]
        finally:
            server.stop()
        assert f"exit-{n}" in json.loads(slot.read_bytes().split(b"\n", 1)[1][32:])["memory"]["actors"]
    saved = slot.read_bytes()
    server = Server(folder, name, dotnet)
    try:
        server.wait(lambda sample: sample["health"] == "Waiting for adapter")
    finally:
        with slot.open("rb"):
            try:
                server.stop()
            except AssertionError:
                assert server.process.returncode != 0
            else:
                raise AssertionError("Locked save was reported as durable")
    assert slot.read_bytes() == saved
    print("PASS four abrupt disconnects with final saves and a real shutdown write error")


def stress(folder, dotnet, turns, decay):
    """An external oracle checks every choice, including the ones that should do nothing."""
    from client import GameConnection
    from behavior import ACTIVE
    path = folder / "stress.json"
    path.write_text(json.dumps(ACTIVE | dict(enable=["identity", "behavior"])))
    rng = random.Random(716)
    count = min(10000 if decay else 1000, max(10, turns // 5))
    values, visits = [0] * count, [0] * count
    updated = [0] * count
    stock = [turns] * 3
    options = ["near", "far", "third"]
    verbs = [("x3", 21, 4, 0), ("x1", 9, 1, 90), ("x2", 22, 3, 260)]
    start = time.monotonic()
    accepted = refused = idle = 0
    with GameConnection(path, folder / "stress.sim", dotnet) as g:
        g.call("defineNeed", needId="f", capacity=100, decay=decay)
        g.call("defineResource", resourceId="opaque", capacity=turns)
        for verb, gain, duration, cost in verbs:
            g.call("defineAction", actionId=verb, version=1, duration=duration, cost=cost,
                   resourceId="opaque", units=1, effects=[dict(needId="f", delta=gain)])
        for t in options:
            g.call("supplyTarget", targetId=t, resourceId="opaque", units=turns, revision=1)
        for i in range(count):
            bind(g, str(i))
            values[i] = rng.randrange(100)
            g.call("addNeed", actorId=str(i), needId="f", level=values[i])
        for n in range(turns):
            i = n if decay and n < count else rng.randrange(count)
            visits[i] += 1
            places = rng.sample(options, rng.randrange(4))
            visible = [dict(targetId=t, cost=rng.randint(0, 1500)) for t in places]
            row = dict(actorId=str(i), turn=visits[i], tick=n*5, opportunities=visible)
            candidates = []
            now = n * 5
            current_level = max(0, values[i] - (now - updated[i]) * decay)
            for spot in visible:
                for verb, gain, duration, cost in verbs:
                    deficit = 100 - current_level
                    relief = deficit**2 - max(0, deficit-gain)**2
                    score = relief - cost - spot["cost"]
                    if score > 0:
                        candidates.append((-score, duration, verb, spot["targetId"], gain))
            choice = g.call("chooseAction", **row)
            if n % 50 == 0:
                assert choice == g.call("chooseAction", **row)
            if not candidates:
                assert choice["state"] == "idle"
                idle += 1
                continue
            loss, duration, verb, target, gain = min(candidates)
            intent = choice["intent"]
            assert (-loss, verb, target, n*5 + duration) == (
                intent["score"], intent["actionId"], intent["targetId"], intent["dueTick"])
            ok = rng.randrange(4) != 0
            outcome = complete(choice, ok)
            result = g.call("resolveAction", **outcome)
            now += duration
            if n % 10 == 0:
                assert result == g.call("resolveAction", **outcome)
            if ok:
                accepted += 1
                values[i] = min(100, max(0, current_level - duration * decay) + gain)
                updated[i] = now
                stock[options.index(target)] -= 1
            else:
                refused += 1
        assert g.call("behaviorStatus")["pending"] == 0 and g.call("behaviorStatus")["tick"] == now
        g.call("save")
    with GameConnection(path, folder / "stress.sim", dotnet) as g:
        for i, value in enumerate(values):
            expected_level = max(0, value - (now - updated[i]) * decay)
            assert levels(g.call("behaviorStatus", actorId=str(i))) == {"f": expected_level}
        for t, amount in zip(options, stock):
            current = g.call("behaviorStatus", targetId=t)["stock"]
            assert current["units"] == amount and current["reserved"] == 0
    print(f"PASS oracle seed 716 decay {decay}, {count} actors, {turns} choices, {accepted} accepted, "
          f"{refused} declined, {idle} idle, {time.monotonic()-start:.2f}s including setup, save and restore")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("These checks require Python assertions.")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--turns", type=int, default=10000)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--decay", type=int, choices=[0, 1], default=0,
                        help="Set to 1 for recurrent demand, up to 10000 actors.")
    args = parser.parse_args()
    assert 1 <= args.turns <= 1000000
    with TemporaryDirectory() as temp:
        root = Path(temp)
        with ZipFile(args.archive) as archive:
            archive.extractall(root)
        sys.path.insert(0, str(root))
        from behavior import run
        sample = run(args.dotnet)
        assert sample["visits"] == [["a", "sip", "east"], ["b", "soak", "moss"], ["a", "sip", "west"]]
        assert sample["stocks"] == dict(east=1, west=0, moss=0)
        assert [len(m) for m in sample["memories"].values()] == [2, 1]
        print("PASS two species, unmodified opportunities, different choice after decline")
        finding_out(root, args.dotnet)
        lifecycle(root, args.dotnet)
        forks(root, args.dotnet)
        tradeoff(root, args.dotnet)
        walkthrough(root, args.dotnet)
        shutdown(root, args.dotnet)
        stress(root, args.dotnet, args.turns, args.decay)
