"""Exercise a knowledge-dependent physical delivery across one paired save."""
import json
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commerce import trade
from check_handoff import advance
from check_social import denied


def prepare(g, kind, good, need):
    for actor in "fwbc":
        g.call("bindActor", actorId=actor, hostKey=actor, kind=kind, capabilities=["witness"])
        g.call("openAccount", account=actor, currency="coin", amount=50)
    g.call("openAccount", account="fund", currency="coin", amount=0)
    g.call("defineNeed", needId=need, capacity=100, decay=0)
    g.call("addNeed", actorId="c", needId=need, level=1)
    g.call("setupAutonomy", execution="mixed", sites=[
        site("hub", ["east", "west"]), site("east", ["hub"]), site("west", ["hub"])])

    def social(actor, event, **data):
        g.call("recordSocial", eventId=actor+event, tick=0, actorId=actor, kind=event, **data)

    def act(actor, event, **data):
        g.call("govern", eventId=actor+event, actorId=actor, tick=0, group="circle", kind=event, **data)

    social("f", "found", subject="circle")
    for a in "wbc":
        social(a, "join", subject="circle")
        social(a, "support", subject="circle", other="f")
    act("f", "charter", account="fund", site="hub")
    act("b", "contribute", amount=10)
    act("w", "volunteer")
    act("f", "serve", other="w", reference="b", site="hub", service="survey", amount=8)
    social("w", "see", subject="east", predicate="availability", value="empty", until=8)
    act("w", "archive", reference="wsee")
    g.call("enrollActor", actorId="c", home="hub")
    g.call("setAmbition", actorId="c", needId=need, deadline=10, depth=3, revision=1, budget=12)
    trade(g, "lot", "stock", "f", units=1, site="hub", good=good)
    trade(g, "quote", "offer", "f", units=1, reference="lot", price=5)
    trade(g, "order", "buy", "b", units=1, price=5, good=good, site="west", other="c", wage=2, due=4)
    trade(g, "take", "pickup", "c", reference="order", site="hub")
    denied(g, "trade", eventId="missing", kind="handover", actorId="w", tick=0)
    assert g.call("tradeStatus")["held"] == 7
    g.call("save")


def run_pair(root, kind, good, need):
    path = root / (kind+".json")
    path.write_text(json.dumps(dict(version=1, judgment="exact", world=kind,
        enable=["identity", "behavior", "social", "commerce", "economy", "deliberation", "institutions"],
        provides=["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"])))
    base = path.with_suffix(".sim")
    with GameConnection(path, base) as g:
        prepare(g, kind, good, need)
    for study in (False, True):
        slot = root / (kind+str(study)+".sim")
        slot.write_bytes(base.read_bytes())
        with GameConnection(path, slot) as g:
            if study:
                g.call("govern", eventId="read", group="circle", actorId="c", tick=0,
                       kind="study", reference="warchive")
            advance(g, 0)
            pending = switch(g, "c", "host")
            destination = pending["step"]["destination"]
            assert destination == ("west" if study else "east")
            denied(g, "trade", eventId="warp", kind="move", actorId="c", tick=0, reference="order", site="west")
            assert advance(g, 3)["tick"] == 1
            g.call("save")
        with GameConnection(path, slot) as g:
            current = g.call("executionStatus", actorId="c")
            assert current["waiting"] and current["step"]["token"] == pending["step"]["token"]
            assert current["sessionId"] != pending["sessionId"]
            denied(g, "respondExecution", **respond(pending, True))
            assert g.call("respondExecution", **respond(current, True))["kind"] == "arrived"
            switch(g, "c", "sim")
            trade(g, "arrival", "move", "c", tick=1, reference="order", site=destination)
            delivery = dict(eventId="receipt", kind="deliver", actorId="c", tick=1, reference="order", units=1)
            if study:
                assert g.call("trade", **delivery)["applied"]
            else:
                denied(g, "trade", **delivery)
            g.call("save")
        with GameConnection(path, slot) as g:
            if study:
                assert not g.call("trade", **delivery)["applied"]
            book = g.call("tradeStatus")
            funds = [g.call("balance", accountId=a)["amount"] for a in ["f", "w", "b", "c", "fund"]]
            assert funds == [55 if study else 50, 58, 33, 52 if study else 50, 2], funds
            assert sum(funds) + book["held"] == 200
            if study:
                assert not book["orders"] and book["lots"][0]["owner"] == "b"
            else:
                assert not book["lots"] and book["orders"][0]["carrier"] == "c"
            assert (book["lots"] + book["orders"])[0]["site"] == destination
            assert bool(g.call("socialStatus", actorId="c")["reports"]) == study
            print("PASS", kind, "study", study, destination, "balances", funds, "held", book["held"])


def retirement(root):
    domain = json.loads((root/"neighborhood-food.json").read_text())
    config = domain["manifest"]
    config["enable"].extend(["identity", "social"])
    path = root/"buyers.json"
    path.write_text(json.dumps(config))
    for before in (True, False):
        with GameConnection(path, root/("buyer"+str(before)+".sim")) as g:
            for account in domain["accounts"]:
                g.call("openAccount", **account)
            roster = domain["workday"]
            for actor in roster["residents"] + roster["meals"]:
                a = actor["actor"]
                g.call("bindActor", actorId=a, hostKey=a, kind="person", capabilities=["shopMeals", "paidWork"])
            exit_event = dict(kind="exit", actorId="Ada", tick=0, eventId="retire")
            if before:
                g.call("recordSocial", **exit_event)
                denied(g, "setupWorkday", **roster)
            else:
                g.call("setupWorkday", **roster)
                denied(g, "recordSocial", **exit_event)
    print("PASS meal-only roster conflicts in either order")


def manual(root):
    config = dict(world="manual", version=1, enable=["behavior", "identity", "social", "commerce", "economy"],
                  provides=["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"])
    path = root/"manual.json"
    path.write_text(json.dumps(config))
    with GameConnection(path, path.with_suffix(".sim")) as g:
        for actor in "ab":
            g.call("bindActor", actorId=actor, hostKey=actor, kind="person")
        g.call("defineNeed", needId="n", capacity=100, decay=0)
        g.call("defineResource", resourceId="r", capacity=1)
        g.call("defineAction", actionId="use", version=1, resourceId="r", units=1, duration=1,
               effects=[dict(needId="n", delta=90)])
        g.call("supplyTarget", targetId="t", resourceId="r", units=1, revision=1)
        for a in "ab":
            g.call("addNeed", actorId=a, needId="n", level=5)
        choice = dict(turn=1, tick=0, opportunities=[dict(targetId="t")])
        g.call("recordSocial", eventId="retire", actorId="b", tick=0, kind="exit")
        denied(g, "chooseAction", actorId="b", **choice)
        assert g.call("chooseAction", actorId="a", **choice)["state"] == "pending"
        parked_config = config | dict(enable=["identity", "social", "commerce", "economy"])
        # No cargo, accounts or schedules yet. Only the outstanding manual action can block exit.
        for selected in (config, parked_config):
            g.call("configure", **selected)
            denied(g, "recordSocial", eventId="busy", kind="exit", actorId="a", tick=0)
        g.call("configure", **config)
        for name in ("buyer", "seller", "a"):
            g.call("openAccount", account=name, currency="coin", amount=10)
        trade(g, "good", "stock", "seller", site="hub", good="good", units=1)
        trade(g, "quote", "offer", "seller", reference="good", units=1, price=2)
        trade(g, "order", "buy", "buyer", good="good", price=2, units=1, other="a", site="hub", due=1)
        for parked in (False, True):
            if parked:
                g.call("configure", **parked_config)
            denied(g, "trade", eventId="pickup", actorId="a", reference="order", site="hub", tick=0, kind="pickup")
            assert not g.call("tradeStatus")["orders"][0]["picked"]
            denied(g, "recordSocial", eventId="busy", kind="exit", actorId="a", tick=0)
        print("PASS departed actor refuses work, pending step prevents exit with behavior active or parked")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(folder)
        sys.path.insert(0, tmp)
        from autonomy import site
        from client import GameConnection
        from handoff import switch, respond
        for vocabulary in [("grower", "seed", "food"), ("drone", "panel", "charge"), ("diver", "filter", "air")]:
            run_pair(folder, *vocabulary)
        retirement(folder)
        manual(folder)
