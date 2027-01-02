"""Build a portable, framework-dependent starter ZIP with no remote publication."""
import argparse
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]


def build(dotnet, target):
    target = target.resolve()
    if target.exists():
        raise FileExistsError(f"Choose a fresh output path: {target}")
    with TemporaryDirectory() as temporary:
        output = Path(temporary) / "publish"
        subprocess.run([dotnet, "publish", str(ROOT / "src/SocietySim.Cli"), "-c", "Release", "--self-contained", "false",
                        "-p:UseAppHost=false", "-p:NuGetAudit=false", "--disable-build-servers", "-m:1", "-o", output], check=True)
        required = {"SocietySim.Cli.dll", "SocietySim.dll", "SocietySim.Cli.deps.json", "SocietySim.Cli.runtimeconfig.json"}
        if not required.issubset(p.name for p in output.iterdir()):
            raise RuntimeError("Incomplete publish output")
        try:
            with ZipFile(target, "x", compression=ZIP_DEFLATED) as bundle:
                for file in sorted(output.rglob("*")):
                    if file.is_file() and file.suffix != ".pdb":
                        bundle.write(file, file.relative_to(output))
                for name in ("memory.json", "economy.json", "civic.json", "witness-dispatch.json", "context.json", "client.py",
                             "paired_save.py", "ask_character.py", "sourced_dialogue.py", "domain_journey.py",
                             "evaluate_replies.py", "factual-cases.json", "player2_floor.py", "workday.py",
                             "workday-market.json", "workday-station.json", "neighborhood.py", "neighborhood-food.json",
                             "actor_identity.py", "behavior.py", "autonomy.py", "handoff.py"):
                    bundle.write(ROOT / "examples/modules" / name, name)
                bundle.write(ROOT / "docs/integrator-howto.md", "README.md")
                bundle.write(ROOT / "docs/module-api.md", "module-api.md")
                bundle.write(ROOT / "docs/checkpoint-encoding.md", "checkpoint-encoding.md")
                for topic in ("terminal-actors", "upbringing", "chronicle", "community-chronicle", "community-visit-summary", "social", "affect", "skills-crews", "network", "command", "regions", "sensors", "supply", "queues", "diplomacy", "coalitions", "commerce", "markets", "workshops", "business", "processes", "procurement", "deliberation", "institutions", "cooperation", "commitments", "help-seeking",
                              "progress", "habitat", "judgment", "finding-out", "route-learning", "procedures", "procedure-progress", "borrowed-assets", "stationary-custody", "passive-changes", "reusable-capacity", "agreements", "inclinations", "place-choices", "place-plans", "group-goals", "group-plans", "relations", "standoffs", "delivery-endpoints", "sustained-activities", "step-control-and-sponsorship", "host-throughput-and-batching", "persistent-world-resilience", "runtime-longevity", "host-ergonomics", "limits"):
                    bundle.write(ROOT / "docs" / f"{topic}.md", f"{topic}.md")
                bundle.write(ROOT / "docs/character-context.md", "character-context.md")
                bundle.write(ROOT / "docs/preferences.md", "preferences.md")
                bundle.write(ROOT / "docs/turn-context.md", "turn-context.md")
                bundle.write(ROOT / "docs/baseline-dialogue.md", "baseline-dialogue.md")
                bundle.write(ROOT / "docs/sourced-dialogue.md", "sourced-dialogue.md")
                bundle.write(ROOT / "docs/rag-domains.md", "rag-domains.md")
                bundle.write(ROOT / "docs/portable-workday.md", "portable-workday.md")
                bundle.write(ROOT / "docs/autonomy-rules.md", "autonomy-rules.md")
                bundle.write(ROOT / "docs/autonomy.md", "autonomy.md")
                bundle.write(ROOT / "docs/handoff.md", "handoff.md")
                bundle.write(ROOT / "docs/runtime-behavior.md", "runtime-behavior.md")
                bundle.write(ROOT / "docs/actor-identity.md", "actor-identity.md")
                bundle.write(ROOT / "docs/town-convergence.md", "town-convergence.md")
                bundle.write(ROOT / "docs/decision-packet.md", "decision-packet.md")
                bundle.write(ROOT / "docs/operator-console.md", "operator-console.md")
                bundle.write(ROOT / "Run Society Sim.cmd", "Run Society Sim.cmd")
        except FileExistsError:
            raise
        except BaseException:
            target.unlink(missing_ok=True)
            raise
    print(target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    build(args.dotnet, args.output)
