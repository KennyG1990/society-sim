"""Run a host-declared economy and workday using the portable Society Sim process."""

import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from client import GameConnection


def initialize(game, domain):
    for account in domain["accounts"]:
        game.call("openAccount", **account)
    game.call("setupWorkday", **domain["workday"])


def advance(game, target, budget=32):
    while True:
        step = game.call("advanceWorkday", targetTick=target, maxSteps=budget)
        if step["reached"]:
            return game.call("workdayStatus")


def run(domain_path, target, slot, dotnet):
    domain = json.loads(domain_path.read_text(encoding="utf-8"))
    with TemporaryDirectory() as temp:
        manifest = Path(temp) / "manifest.json"
        manifest.write_text(json.dumps(domain["manifest"]), encoding="utf-8")
        with GameConnection(manifest, slot, dotnet) as game:
            initialize(game, domain)
            view = advance(game, target)
            balances = [game.call("balance", accountId=a["account"]) for a in domain["accounts"]]
            if slot is not None:
                game.call("save")
            return {"world": domain["manifest"]["world"], **view, "balances": balances}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("domain", type=Path)
    parser.add_argument("--until", type=int, default=10)
    parser.add_argument("--slot", type=Path, help="Optional scratch checkpoint, created or resumed")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    print(json.dumps(run(args.domain, args.until, args.slot, args.dotnet), indent=2))
