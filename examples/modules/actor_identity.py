"""Bind persistent host identities, then let a nonhuman actor perform a simulated workday."""
import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection
from workday import advance, initialize


def run(dotnet="dotnet"):
    with TemporaryDirectory() as temp:
        directory = Path(temp)
        manifest = directory / "manifest.json"
        slot = directory / "campaign.sim"
        data = json.loads(Path(__file__).with_name("workday-market.json").read_text())
        memory = dict(version=1, world="demo-campaign", provides=["actorIds", "witnesses"], enable=["identity", "memory"])
        manifest.write_text(json.dumps(memory))
        animal = dict(hostKey="reserve/spawn/41", actorId="field-41", kind="grazer", roles=["trail carrier"],
                      affiliations=["valley herd"], tags=["tame"], capabilities=["witness", "paidWork"])
        wild = dict(hostKey="reserve/spawn/72", actorId="field-72", kind="grazer", tags=["wild"], capabilities=["witness"])
        echo = dict(hostKey="ruins/spawn/7", actorId="ruins-7", kind="apparition", tags=["intangible"])
        with GameConnection(manifest, slot, dotnet) as game:
            for binding in (animal, wild, echo):
                game.call("bindActor", **binding)
            resolved = game.call("resolveActor", hostKey=wild["hostKey"])["identity"]
            game.call("observe", eventId="heard-bell", tick=0, text="I heard the bell.",
                      witnesses=[resolved["actorId"]])
            game.call("save")
        with GameConnection(manifest, slot, dotnet) as game:
            restored = game.call("resolveActor", actorId=wild["actorId"])["identity"]
            # The host changes an affiliation. The actor retains its ID and earlier experiences.
            game.call("bindActor", **(wild | {"affiliations": ["north herd"], "expectedRevision": restored["revision"]}))
            active = memory | {"enable": ["identity", "memory", "workday", "economy"],
                               "provides": sorted(set(memory["provides"] + data["manifest"]["provides"]))}
            game.call("configure", **active)
            # The host designates this tame actor as a carrier and routes pay to its keeper.
            data["workday"]["residents"][0].update(actor=animal["actorId"], account="keeper")
            data["accounts"][1]["account"] = "keeper"
            initialize(game, data)
            advance(game, 10)
            game.call("save")
        manifest.write_text(json.dumps(active))
        with GameConnection(manifest, slot, dotnet) as game:
            view = game.call("workdayStatus")
            return {"carrier": view["workers"][0], "delivered": view["stock"][0]["onHand"],
                    "keeperPay": game.call("balance", accountId="keeper")["amount"],
                    "wild": game.call("resolveActor", hostKey=wild["hostKey"])["identity"],
                    "wildMemory": game.call("recall", actorId=wild["actorId"]),
                    "apparition": game.call("resolveActor", hostKey=echo["hostKey"])["identity"],
                    "apparitionMemory": game.call("recall", actorId=echo["actorId"])}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    print(json.dumps(run(parser.parse_args().dotnet), indent=2))
