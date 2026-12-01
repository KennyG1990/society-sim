"""Run in the extracted starter. All facts and people here are synthetic."""
import argparse
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep

from client import GameConnection


def run(dotnet, provider=None):
    with TemporaryDirectory() as directory:
        manifest = Path(__file__).with_name("context.json")
        save = Path(directory) / "campaign.sim"
        with GameConnection(manifest, save, dotnet) as game:
            for actor in ("ivo", "ren", "lin"):
                game.call("registerActor", actorId=actor)
            game.call("observe", eventId="show-1", tick=10, text="Ena displayed a brass badge.", witnesses=["ivo"])
            game.call("learn", recordId="tell-1", domain="gossip", basis="reported", source="ivo", originId="show-1",
                      tick=14, text="Ivo said Ena had a brass badge.", knownTo=["ren"])
            for i in range(24):
                game.call("observe", eventId=f"cloud-{i}", tick=15+i, text="Clouds gathered.", witnesses=["ivo"])
            game.call("save")
        with GameConnection(manifest, save, dotnet) as game:
            for actor, expected in (("ivo", ["show-1"]), ("ren", ["tell-1"]), ("lin", [])):
                result = game.call("compileContext", actorId=actor, question="What do you remember about the badge?", asOfTick=40)
                evidence = result["evidence"]
                assert [row["id"] for row in evidence] == expected
                print(actor, [(row["basis"], row["source"], row["text"]) for row in evidence])
            print("PASS: ranked witness, attributed report and uninformed bystander")
            if provider:
                # Only synthetic text from this new game is sent. The default example never uses a provider.
                game.call("observe", eventId="road-1", tick=41, text="A flood washed out the bridge. The wagons did not cross.", witnesses=["ivo"])
                game.call("observe", eventId="market-2", tick=41, text="The market opened late while stalls were painted.", witnesses=["ivo"])
                query = dict(actorId="ivo", asOfTick=41, question="Which hold-up stopped the deliveries?")
                ticket = game.call("beginContext", provider=provider, query=query)["ticket"]
                deadline = monotonic() + 16
                while monotonic() < deadline:
                    receipt = game.call("contextStatus", ticket=ticket)
                    if receipt["state"] == "ready":
                        break
                    sleep(.02)
                else:
                    raise TimeoutError("The hosted context request did not finish.")
                result = receipt["packet"]
                ranked = [item["id"] for item in result["evidence"]]
                print("Hosted probe:", result["method"], "eligible:", result["eligible"], "with vectors:", result["withVectors"],
                      "IDs:", ranked, "diagnostic:", receipt.get("detail"))
                if receipt.get("detail") or not result["method"].startswith(provider + "/"):
                    raise RuntimeError("Live hosted embedding path unverified.")
                if "road-1" not in ranked[:3]:
                    raise RuntimeError("Provider responded but the delivery paraphrase missed the expected memory in the top three.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--provider", choices=("openrouter", "player2"), help="Also run a live hosted paraphrase probe.")
    args = parser.parse_args()
    run(args.dotnet, args.provider)
