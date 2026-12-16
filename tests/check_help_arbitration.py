"""Multi-concern help arbitration preserves order-independence, independent resolution, privacy, and no synthetic needs."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check_commitments import actor, base, step
from check_help import receipt, read
from check_social import denied


def damaged_concerns(slot, path, client, actor_id, edits):
    import hashlib

    original = slot.read_bytes()
    header, body = original.split(b"\n", 1)
    try:
        for change in edits:
            data = json.loads(body[32:])
            target = next(m for m in data["behavior"]["autonomy"]["minds"] if m["profile"]["actorId"] == actor_id)
            change(target["helpConcerns"])
            payload = json.dumps(data).encode()
            digest = hashlib.sha256(payload)
            slot.write_bytes(header + b"\n" + digest.digest() + payload)
            try:
                with client(path, slot, expected_sha256=digest.hexdigest()):
                    raise AssertionError("Accepted tampered helpConcerns")
            except (ValueError, ConnectionError):
                pass
    finally:
        slot.write_bytes(original)


def verify_order_independence(root, path, client):
    intents = []
    for order in ("charge_first", "water_first"):
        slot = root / f"{order}.sim"
        with client(path, slot) as g:
            g.call("defineNeed", needId="charge", capacity=100, decay=0)
            g.call("defineNeed", needId="water", capacity=100, decay=0)
            g.call("setupAutonomy", sites=[dict(siteId="bay", neighbors=[], targets=[])])
            for who in ("a", "b"):
                g.call("bindActor", actorId=who, hostKey=who, kind="unit", capabilities=["witness"])
                g.call("addNeed", actorId=who, needId="charge", level=5 if who == "a" else 100)
                g.call("addNeed", actorId=who, needId="water", level=25 if who == "a" else 100)
                g.call("enrollActor", actorId=who, home="bay")
            c_charge = dict(actorId="a", concernId="c-charge", revision=1, tick=0, until=50, delay=2,
                            outcome="power", contacts=[dict(actorId="b", outcome="power", permitted=True)],
                            needId="charge", below=40)
            c_water = dict(actorId="a", concernId="c-water", revision=1, tick=0, until=50, delay=2,
                           outcome="hydration", contacts=[dict(actorId="b", outcome="hydration", permitted=True)],
                           needId="water", below=40)
            pair = (c_charge, c_water) if order == "charge_first" else (c_water, c_charge)
            for c in pair:
                assert g.call("setHelpConcern", **c)["applied"]
            step(g, 3)
            g.call("save")
        with client(path, slot) as g:
            s = read(g, "a")
            assert s and s["outcome"] == "power" and s["reason"] == "need" and s["urgency"] == 87, s
            assert set(s) == {"actorId", "episodeId", "revision", "recipient", "reason", "urgency", "outcome", "evidence"}
            intents.append(s)
    assert intents[0] == intents[1], f"Registration order altered arbitration: {intents}"
    print("PASS #188 order-independence (#188 repro)")


def verify_resolution_and_cooldowns(root, path, client):
    slot = root / "lifecycle.sim"
    with client(path, slot) as g:
        g.call("defineNeed", needId="charge", capacity=100, decay=0)
        g.call("defineNeed", needId="water", capacity=100, decay=0)
        g.call("setupAutonomy", sites=[dict(siteId="camp", neighbors=[], targets=[])])
        for who in ("a", "b"):
            g.call("bindActor", actorId=who, hostKey=who, kind="unit", capabilities=["witness"])
            g.call("addNeed", actorId=who, needId="charge", level=5 if who == "a" else 100)
            g.call("addNeed", actorId=who, needId="water", level=25 if who == "a" else 100)
            g.call("enrollActor", actorId=who, home="camp")
        g.call("setHelpConcern", actorId="a", concernId="c-charge", revision=1, tick=0, until=50, delay=2,
               cooldown=4, outcome="power", contacts=[dict(actorId="b", outcome="power", permitted=True)],
               needId="charge", below=40)
        g.call("setHelpConcern", actorId="a", concernId="c-water", revision=1, tick=0, until=50, delay=2,
               cooldown=4, outcome="hydration", contacts=[dict(actorId="b", outcome="hydration", permitted=True)],
               needId="water", below=40)
        step(g, 2)
        s_charge = read(g, "a")
        assert s_charge["outcome"] == "power"
        deliv = receipt(s_charge, 2, "delivered")
        ack = receipt(s_charge, 2, "acknowledged")
        assert g.call("respondHelp", **deliv)["applied"]
        assert g.call("respondHelp", **ack)["applied"]
        assert not g.call("respondHelp", **ack)["applied"]
        step(g, 3)
        s_water = read(g, "a")
        assert s_water and s_water["outcome"] == "hydration" and s_water["episodeId"] != s_charge["episodeId"], s_water
        g.call("save")

    damaged_concerns(slot, path, client, "a", [
        lambda cs: cs[0]["signal"].update(urgency=1),
        lambda cs: cs[0].update(cooldownUntil=99),
        lambda cs: cs[0].update(state="pending"),
        lambda cs: cs.reverse(),
    ])

    with client(path, slot) as g:
        assert not g.call("respondHelp", **ack)["applied"]
        assert read(g, "a") == s_water
        # Resolve only water via supply/need delta -> charge resumes after cooldown at tick 6
        g.call("reportNeedDelta", world=base["world"], eventId="drink-w", actorId="a",
               needId="water", delta=50, tick=3, source="host", reason="remedy")
        step(g, 4)
        assert not read(g, "a")
        hs = actor(g, "a")["helpConcerns"]
        assert hs[0]["state"] == "acknowledged" and hs[1]["state"] == "resolved"
        step(g, 6)
        again = read(g, "a")
        assert again and again["outcome"] == "power" and again["episodeId"] != s_charge["episodeId"]
        # Revision 2 withdrawal + recurring resolved water check before Until
        assert g.call("setHelpConcern", actorId="a", concernId="c-charge", revision=2, tick=6, until=50, delay=2,
                      cooldown=4, outcome="power", contacts=[dict(actorId="b", outcome="power", permitted=True)],
                      needId="charge", below=40, active=False)["applied"]
        assert not read(g, "a") and actor(g, "a")["helpConcerns"][0]["state"] == "withdrawn"
        assert g.call("reportNeedDelta", world=base["world"], eventId="drink-w2", actorId="a",
                      needId="water", delta=-55, tick=6, source="host", reason="drain")["applied"]
        step(g, 8)
        recur = read(g, "a")
        assert recur and recur["outcome"] == "hydration" and recur["episodeId"] != s_water["episodeId"], recur
    print("PASS #188 independent resolution, acknowledgement retention, cooldowns & duplicate immunity")


def verify_blocked_order_and_animal(root, path, client):
    slot = root / "maint-animal.sim"
    with client(path, slot) as g:
        g.call("defineNeed", needId="energy", capacity=100, decay=0)
        g.call("defineNeed", needId="water", capacity=100, decay=0)
        g.call("defineResource", resourceId="herb", capacity=5)
        g.call("defineAction", actionId="graze", version=1, resourceId="herb", duration=1, units=1,
               effects=[dict(needId="energy", delta=5)])
        g.call("setupAutonomy", execution="host", sites=[
            dict(siteId="bay", neighbors=["hidden-vault"], targets=[]),
            dict(siteId="hidden-vault", neighbors=["bay"], targets=[]),
            dict(siteId="pasture", neighbors=[], targets=["herb-patch"]),
        ])
        g.call("defineProcedure", id="fix", version=1, operations=[dict(id="op", input="raw", output="fixed", duration=1)])
        for who in ("bot", "calf", "peer"):
            g.call("bindActor", actorId=who, hostKey=who, kind="actor", capabilities=["witness"])
            g.call("addNeed", actorId=who, needId="energy", level=100)
            g.call("addNeed", actorId=who, needId="water", level=25 if who == "calf" else 100)
            g.call("enrollActor", actorId=who, home="bay" if who == "bot" else "pasture")
        g.call("bindActor", actorId="operator", hostKey="outside", kind="operator")

        # Maintenance unit with NO physiological deficit asks for blocked order clearance via external reach
        g.call("openOrder", orderId="ord-hidden", actorId="bot", subjectId="subj-hidden", quantity=1,
               condition="raw", procedureId="fix", version=1, final="fixed", destination="hidden-vault",
               authority="ops", deadline=18, importance=90)
        g.call("reportFacility", actorId="bot", siteId="bay", source="ops", revision=1, tick=0,
               access=False, accepting=False, tools=[])
        g.call("setHelpConcern", actorId="bot", concernId="c-access", revision=1, tick=0, until=40, delay=2,
               outcome="clearance",
               contacts=[dict(actorId="operator", identityRevision=1, outcome="clearance", permitted=True)],
               orderId="ord-hidden", blockers=["access"])
        g.call("reportReach", world=base["world"], actorId="bot", listener="operator", identityRevision=1,
               revision=1, tick=0, until=20, siteId="bay", outcome="clearance", available=True, permitted=True)

        # Animal has water deficit + standalone missed commitment (no synthetic need on c-herd)
        g.call("setCommitment", actorId="calf", goalId="herd", authority="ops", revision=1,
               actionId="graze", start=0, end=2, importance=95, urgency=90, period=5)
        g.call("setHelpConcern", actorId="calf", concernId="c-water", revision=1, tick=0, until=40, delay=2,
               outcome="drink", contacts=[dict(actorId="peer", outcome="drink", permitted=True)],
               needId="water", below=40)
        g.call("setHelpConcern", actorId="calf", concernId="c-herd", revision=1, tick=0, until=40, delay=2,
               outcome="assist", contacts=[dict(actorId="peer", outcome="assist", permitted=True)],
               goalId="herd")

        step(g, 4)
        bot_sig = read(g, "bot")
        assert bot_sig and bot_sig["reason"] == "blockedOrder" and bot_sig["recipient"] == "operator", bot_sig
        assert "hidden-vault" not in json.dumps(bot_sig) and "ord-hidden" not in json.dumps(bot_sig)
        calf_sig = read(g, "calf")
        assert calf_sig and calf_sig["reason"] == "missedDuty" and calf_sig["outcome"] == "assist", calf_sig

        # Revoke external reach and repair facility access -> bot suppressed, duplicate/stale receipts rejected
        assert g.call("reportReach", world=base["world"], actorId="bot", listener="operator", identityRevision=1,
                      revision=2, tick=4, until=20, siteId="bay", outcome="clearance", available=True, permitted=False)["applied"]
        assert not read(g, "bot")
        denied(g, "respondHelp", **receipt(bot_sig, 4, "delivered"))
        g.call("reportFacility", actorId="bot", siteId="bay", source="ops", revision=2, tick=4,
               access=True, accepting=False, tools=[])
        step(g, 5)
        assert actor(g, "bot")["helpConcerns"][0]["state"] == "resolved"

        # Self-remedy in periodic window [5..7) suppresses missedDuty immediately before action executes
        g.call("supplyTarget", targetId="herb-patch", resourceId="herb", units=2, revision=1)
        assert not read(g, "calf"), f"Expected self-remedy to suppress calf missedDuty immediately, got {read(g, 'calf')}"
        step(g, 6)
        assert read(g, "calf") is None
        step(g, 7)
        calf_step = actor(g, "calf").get("step")
        if calf_step:
            g.call("respondAutonomy", actorId="calf", token=calf_step["token"], success=True)
            step(g, 7)
        assert read(g, "calf")["outcome"] == "drink"
    print("PASS #188 blockedOrder without invented need, privacy, repair, reach revocation & animal commitment")


if __name__ == "__main__":
    if not __debug__:
        raise RuntimeError("Enable assertions")
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        with ZipFile(sys.argv[1]) as z:
            z.extractall(root)
        sys.path.insert(0, tmp)
        from client import GameConnection
        path = root / "config.json"
        path.write_text(json.dumps(base | dict(enable=["identity", "behavior", "social"])))
        dotnet = sys.argv[sys.argv.index("--dotnet") + 1] if "--dotnet" in sys.argv else "dotnet"
        catalog = json.loads(subprocess.run([dotnet, "SocietySim.Cli.dll", "modules"],
                                            cwd=root, capture_output=True, text=True, check=True).stdout)
        caps = catalog["capabilities"]
        assert caps["helpArbitration"]["version"] == 1 and caps["helpArbitration"]["module"] == "behavior"
        assert caps["help"]["version"] == 1
        verify_order_independence(root, path, GameConnection)
        verify_resolution_and_cooldowns(root, path, GameConnection)
        verify_blocked_order_and_animal(root, path, GameConnection)
