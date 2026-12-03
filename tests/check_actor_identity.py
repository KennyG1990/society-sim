"""Black-box checks for host identity, permissions, conflict handling and save scope."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]


def require(value, why):
    if not value:
        raise AssertionError(why)


def rejects(call, fragment):
    try:
        call()
    except ValueError as e:
        require(fragment in str(e), str(e))
        return
    raise AssertionError("Accepted a forbidden operation")


def controls(path, modules, dotnet):
    from client import GameConnection
    from workday import advance, initialize

    world = dict(version=1, world="identities-a", provides=["actorIds"], enable=["identity"])
    manifest = path / "manifest.json"
    manifest.write_text(json.dumps(world))
    # Run the copyable wire protocol exactly as printed in the integration guide.
    from client import CLI
    guide = modules / "actor-identity.md"
    if not guide.exists():
        guide = ROOT / "docs/actor-identity.md"
    commands = guide.read_text(encoding="utf-8").split("```jsonl\n", 1)[1].split("```", 1)[0]
    wire = subprocess.run([dotnet, CLI, "connect", manifest], input=commands, capture_output=True, text=True, check=True)
    ready, created, first, modified, second = map(json.loads, wire.stdout.splitlines())
    require(ready["ready"] and created["result"]["applied"] and modified["result"]["applied"], "Documented wire requests")
    require(first["result"]["identity"]["revision"] == 1 and second["result"]["identity"]["affiliations"] == ["north herd"],
            "Documented lookup and revision")
    slot = path / "slots.sim"
    old = path / "before-change.sim"
    a = dict(actorId="a", hostKey="spawn/1", kind="creature", roles=["guide", "tracker"], affiliations=["circle"],
             tags=["witness"], capabilities=[])
    b = dict(actorId="b", hostKey="spawn/2", kind="creature", capabilities=["witness"])
    with GameConnection(manifest, slot, dotnet) as g:
        require(g.setup["enabled"] == ["identity"], "Identity-only host enabled other systems")
        require(g.call("bindActor", **a)["applied"], "First bind")
        require(not g.call("bindActor", **(a | {"roles": ["tracker", "guide", "guide"]}))["applied"], "Canonical replay")
        require(g.call("bindActor", **b)["applied"], "Second instance")
        require(not g.call("resolveActor", hostKey="unseen")["found"], "Unknown binding")
        rejects(lambda: g.call("resolveActor", hostKey="spawn/1", actorId="a"), "either")
        rejects(lambda: g.call("bindActor", **(a | {"hostKey": "spawn/7"})), "different host")
        rejects(lambda: g.call("bindActor", **(a | {"actorId": "else"})), "another actor")
        rejects(lambda: g.call("bindActor", **(a | {"capabilities": ["invented"]})), "Unsupported")
        g.call("save")
        old.write_bytes(slot.read_bytes())
        require(g.call("bindActor", **(a | {"kind": "apparition", "affiliations": ["cloister"], "expectedRevision": 1}))["applied"],
                "Transformation")
        rejects(lambda: g.call("bindActor", **(a | {"expectedRevision": 1, "tags": ["other"]})), "Stale")
        memory = world | {"enable": ["identity", "memory"], "provides": ["actorIds", "witnesses"]}
        g.call("configure", **memory)
        rejects(lambda: g.call("observe", eventId="hidden", tick=1, text="Light", witnesses=["b", "a"]), "witness")
        require(g.call("recall", actorId="b") == [], "Failed witness batch wrote a partial event")
        g.call("observe", eventId="real", tick=1, text="Light", witnesses=["b"])
        g.call("configure", **(world | {"enable": []}))
        rejects(lambda: g.call("resolveActor", actorId="a"), "disabled")
        g.call("save")
    with GameConnection(manifest, slot, dotnet) as g:
        changed = g.call("resolveActor", hostKey="spawn/1")["identity"]
        require((changed["kind"], changed["revision"], changed["affiliations"]) == ("apparition", 2, ["cloister"]), "Dormant binding")
    with GameConnection(manifest, old, dotnet) as g:
        require(g.call("resolveActor", hostKey="spawn/1")["identity"]["kind"] == "creature", "Rewind")
    with GameConnection(manifest, None, dotnet) as g:
        require(not g.call("resolveActor", hostKey="spawn/1")["found"], "Cross-world leak")

    domain = json.loads((modules / "neighborhood-food.json").read_text())
    domain["manifest"]["enable"].append("identity")
    manifest.write_text(json.dumps(domain["manifest"]))
    with GameConnection(manifest, None, dotnet) as g:
        for acc in domain["accounts"]:
            g.call("openAccount", **acc)
        rejects(lambda: g.call("setupWorkday", **domain["workday"]), "paidWork")
        for w in domain["workday"]["residents"]:
            g.call("bindActor", hostKey="worker/" + w["actor"], actorId=w["actor"], kind="carrier", capabilities=["paidWork"])
        rejects(lambda: g.call("setupWorkday", **domain["workday"]), "shopMeals")
        for m in domain["workday"]["meals"]:
            g.call("bindActor", hostKey="buyer/" + m["actor"], actorId=m["actor"], kind="resident",
                   capabilities=["shopMeals"] + (["witness"] if m["actor"] == "Ada" else []))
        initialize(g, domain)
        rejects(lambda: g.call("bindActor", hostKey="worker/Mara", actorId="Mara", kind="carrier", expectedRevision=1),
                "active workday")
        view = advance(g, 1)
        require(all(m["eaten"] == 1 for m in view["meals"]), "Professed kind changed consumption")
        require(len(g.call("recall", actorId="Ada")) == 1 and g.call("recall", actorId="Bo") == [],
                "A buyer without witness capability acquired a meal memory")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--starter", type=Path)
    args = parser.parse_args()
    with TemporaryDirectory() as temp:
        folder = Path(temp)
        modules = ROOT / "examples/modules"
        if args.starter:
            modules = folder / "package"
            with ZipFile(args.starter) as archive:
                archive.extractall(modules)
        sys.path.insert(0, str(modules))
        from actor_identity import run
        result = run(args.dotnet)
        require(result["carrier"]["actor"] == "field-41" and (result["delivered"], result["keeperPay"]) == (4, 5), "Nonhuman carrier")
        require(result["wild"]["affiliations"] == ["north herd"] and [e["eventId"] for e in result["wildMemory"]] == ["heard-bell"], "Wild actor")
        require(result["apparition"]["capabilities"] == [] and result["apparitionMemory"] == [], "Descriptive-only apparition")
        controls(folder, modules, args.dotnet)
        print("PASS host identity: nonhuman work, selective perception, independent membership, conflicts, restart and rewind")


if __name__ == "__main__":
    main()
