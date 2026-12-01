"""Black-box modular API contract. Build src/SocietySim.Cli in Release first."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "examples/modules"))
from client import CLI, GameConnection


def require(result, message):
    if not result:
        raise AssertionError(message)


def rejected(function, text):
    try:
        function()
    except ValueError as ex:
        require(text in str(ex), f"Wrong rejection: {ex}")
    else:
        raise AssertionError("Invalid request succeeded")


def checkpoint(path):
    header, rest = path.read_bytes().split(b"\n", 1)
    require(header == b"SocietySim.Host/1" and hashlib.sha256(rest[32:]).digest() == rest[:32], "Invalid envelope")
    return json.loads(rest[32:])


def check(dotnet, folder):
    source = folder / "manifest.json"
    slot = folder / "slot.sim"

    def config(enabled, supplied, world="slot-A"):
        return dict(version=1, world=world, provides=supplied, enable=enabled)

    def write(manifest):
        source.write_text(json.dumps(manifest), encoding="utf-8")

    def cli(*args):
        return subprocess.run([dotnet, CLI, *args], capture_output=True, text=True, encoding="utf-8")

    def configure(game, manifest):
        return game.call("configure", **manifest)

    actors = ["actorIds", "witnesses"]
    accounts = ["accountIds", "openingBalances"]
    memory = config(["memory"], actors)
    economy = config(["economy"], accounts)
    both = config(["memory", "economy"], actors + accounts)
    malformed = config(["memory", "unknown"], ["personalMemory"])
    write(malformed)
    result = cli("check-config", source)
    codes = {p["code"] for p in json.loads(result.stdout)["problems"]}
    require(result.returncode == 2 and codes == {"ownershipConflict", "missingProvider", "unknownModule"}, "Setup reasons missing")
    require(cli("connect", source, slot).returncode == 2 and not slot.exists(), "Failed setup created a world")
    write(memory)
    event = dict(eventId="lantern", tick=12, text="I saw the lanterns light up.", witnesses=["may"])
    with GameConnection(source, slot, dotnet) as g:
        require(g.setup["enabled"] == ["memory"], "Unexpected startup modules")
        for name in ("may", "jo"):
            g.call("registerActor", actorId=name)
        rejected(lambda: g.call("observe", **dict(event, witnesses=["may", "unknown"])), "Register every")
        require(g.call("observe", **event)["applied"], "Rejected input partially committed")
        g.call("observe", eventId="elsewhere", tick=14, text="A bell rang elsewhere.", witnesses=[])
        require(g.call("recall", actorId="jo") == [], "Unseen event leaked")
        rejected(lambda: g.call("balance", accountId="may"), "disabled")
        g.call("save")
        digest = slot.read_bytes()
        require(set(checkpoint(slot)) == {"world", "memory"}, "Memory-only world created other systems")
        require(cli("connect", source, slot).returncode != 0 and slot.read_bytes() == digest, "Second writer entered the slot")
    with GameConnection(source, slot, dotnet) as g:
        require(not g.call("observe", **event)["applied"], "Replay duplicated a memory")
        rejected(lambda: g.call("observe", **dict(event, witnesses=["jo"])), "different observation")
        require(len(g.call("recall", actorId="may")) == 1 and g.call("recall", actorId="jo") == [], "Recall changed on reload")
        rejected(lambda: configure(g, malformed), "missingProvider")
        require(len(g.call("recall", actorId="may")) == 1, "Rejected configuration disabled a working module")
        configure(g, config([], []))
        rejected(lambda: g.call("recall", actorId="may"), "disabled")
        g.call("save")
        require(slot.read_bytes() == digest, "Disabled module lost or altered its history")
        configure(g, both)
        require(len(g.call("recall", actorId="may")) == 1, "Reactivation lost history")

    park = folder / "park.sim"
    write(economy)
    ticket = dict(eventId="gate-42", **{"from": "guest", "to": "park"}, amount=350)
    with GameConnection(source, park, dotnet) as g:
        g.call("openAccount", account="guest", currency="cent", amount=1000)
        g.call("openAccount", account="park", currency="cent", amount=0)
        g.call("openAccount", account="tokens", currency="token", amount=10)
        rejected(lambda: g.call("transfer", **dict(ticket, to="tokens")), "same currency")
        rejected(lambda: g.call("transfer", **dict(ticket, amount=1001)), "Insufficient funds")
        require(g.call("transfer", **ticket)["applied"], "Ticket purchase failed")
        require(not g.call("openAccount", account="guest", currency="cent", amount=1000)["applied"], "Opening balance paid twice")
        rejected(lambda: g.call("registerActor", actorId="guest"), "disabled")
        g.call("save")
        require(set(checkpoint(park)) == {"world", "economy"}, "Economy required actors or town systems")
    with GameConnection(source, park, dotnet) as g:
        require(not g.call("transfer", **ticket)["applied"], "Payment replayed")
        rejected(lambda: g.call("transfer", **dict(ticket, amount=351)), "different payment")
        require([g.call("balance", accountId=a)["amount"] for a in ("guest","park")] == [650,350], "Cash changed on reload")
        configure(g, both)
        g.call("registerActor", actorId="guest")
        require(g.call("recall", actorId="guest") == [], "A ledger transaction invented a witnessed event")
        g.call("observe", eventId="gate-42", tick=20, text="I bought a park ticket.", witnesses=["guest"])
        g.call("save")
    write(both)
    with GameConnection(source, park, dotnet) as g:
        require(len(g.call("recall", actorId="guest")) == 1 and g.call("balance", accountId="park")["amount"] == 350, "Composition lost state")
    write(config(["memory"], actors, world="other-save"))
    require(cli("connect", source, park).returncode != 0, "Mixed two campaigns")
    original = park.read_bytes()
    park.write_bytes(original[:-1] + bytes([original[-1] ^ 1]))
    write(both)
    require(cli("connect", source, park).returncode != 0, "Corruption accepted")
    print("PASS: independent and combined modules, setup diagnostics, witnesses, retries, balances, toggles, restart, slot isolation and corruption.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as directory:
        check(args.dotnet, Path(directory))
