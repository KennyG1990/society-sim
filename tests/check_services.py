"""Exercise independent and combined civic services using the same public game adapter."""
import argparse
import json
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from check_modules import CLI, GameConnection, checkpoint, rejected, require


def check(dotnet, folder):
    file = folder / "manifest.json"
    providers = ["incidentReports", "ruleDefinitions", "unitIds", "arrivalReceipts", "outcomeReceipts", "actorIds", "witnesses"]

    def setup(enabled):
        return dict(version=1, world="harbor/slot", provides=list(providers), enable=enabled)

    def start(enabled, slot):
        file.write_text(json.dumps(setup(enabled)), encoding="utf-8")
        return GameConnection(file, slot, dotnet)

    def report(tag, tick=15):
        return dict(reportId=tag, source="caller-7", site="east-gate", kind="gate-open", tick=tick)

    missing = setup(["fire"])
    missing["provides"].remove("arrivalReceipts")
    file.write_text(json.dumps(missing), encoding="utf-8")
    preflight = subprocess.run([dotnet, CLI, "check-config", file], capture_output=True, text=True)
    require(preflight.returncode == 2 and json.loads(preflight.stdout)["problems"] ==
            [{"module":"fire","code":"missingProvider","detail":"arrivalReceipts"}], "Missing travel contract was accepted")

    # Each capability boots on its own. A classification never supplies an offender.
    with start(["law"], folder / "rules.sim") as g:
        g.call("defineRule", ruleId="after-close", kind="gate-open", description="Review an open gate after closing.", fromTick=12, untilTick=20)
        for tag, tick, count in (("early",11,0), ("open",12,1), ("expired",20,0)):
            g.call("report", **report(tag,tick))
            review = g.call("reviewReport", reportId=tag)
            require(len(review["applicableRules"]) == count and "subject" not in review["report"], "Invalid rule match or invented subject")
        rejected(lambda: g.call("requestResponse", service="police", reportId="open"), "disabled")

    for service in ("fire", "police"):
        slot = folder / (service + ".sim")
        with start([service], slot) as g:
            g.call("report", **report("a"))
            key = dict(service=service, reportId="a")
            require(g.call("requestResponse", **key)["state"] == "queued", "A unit appeared without a provider")
            g.call("registerUnit", service=service, unitId="u1")
            require(g.call("dispatchStatus", **key)["state"] == "enRoute", "Available unit missed the pending call")
            g.call("save")
        require(set(checkpoint(slot)) == {"world", "civic"}, "Standalone service created another module")

    slot = folder / "combined.sim"
    all_modules = ["law", "fire", "police", "memory"]
    fire = dict(service="fire", reportId="a")
    next_fire = dict(service="fire", reportId="b")
    police = dict(service="police", reportId="a")
    with start(all_modules, slot) as g:
        g.call("registerActor", actorId="observer")
        g.call("observe", eventId="a", text="I saw the gate open.", tick=15, witnesses=["observer"])
        rejected(lambda: g.call("requestResponse", **police), "Unknown report")
        require(g.call("report", **report("a"))["applied"], "First report refused")
        require(not g.call("report", **report("a"))["applied"], "Report duplicated")
        rejected(lambda: g.call("report", **dict(report("a"), subject="invented")), "different report")
        g.call("report", **report("b"))
        g.call("registerUnit", service="fire", unitId="f1")
        rejected(lambda: g.call("registerUnit", service="police", unitId="f1"), "another service")
        g.call("registerUnit", service="police", unitId="p1")
        require(g.call("requestResponse", **fire)["unitId"] == "f1", "Wrong fire unit")
        require(g.call("requestResponse", **police)["unitId"] == "p1", "Wrong police unit")
        require(g.call("requestResponse", **next_fire)["state"] == "queued", "Unit double booked")
        rejected(lambda: g.call("resolve", **fire, unitId="f1", outcome="gate secured"), "Confirm arrival")
        g.call("configure", **setup(["police","memory"]))
        rejected(lambda: g.call("arrive", **fire, unitId="f1", site="east-gate"), "disabled")
        g.call("save")
    with start(all_modules, slot) as g:
        require(g.call("requestResponse", **fire)["state"] == "enRoute", "Restart lost assignment or invented an arrival")
        rejected(lambda: g.call("arrive", **fire, unitId="f1", site="west-gate"), "does not match")
        rejected(lambda: g.call("arrive", **fire, unitId="p1", site="east-gate"), "does not match")
        require(g.call("arrive", **fire, unitId="f1", site="east-gate")["applied"], "Confirmed arrival refused")
        require(not g.call("arrive", **fire, unitId="f1", site="east-gate")["applied"], "Repeated arrival applied")
        require(g.call("resolve", **fire, unitId="f1", outcome="gate secured")["applied"], "Outcome refused")
        require(not g.call("resolve", **fire, unitId="f1", outcome="gate secured")["applied"], "Repeated outcome applied")
        rejected(lambda: g.call("resolve", **fire, unitId="f1", outcome="changed"), "Conflicting resolution")
        require(g.call("dispatchStatus", **next_fire)["unitId"] == "f1" and g.call("dispatchStatus", **police)["state"] == "enRoute",
                "Released the wrong unit or changed the other service")
        require(len(g.call("recall", actorId="observer")) == 1, "Dispatch invented firsthand memories")
        g.call("save")
    with start(all_modules, slot) as g:
        require(g.call("dispatchStatus", **fire)["outcome"] == "gate secured" and g.call("dispatchStatus", **next_fire)["state"] == "enRoute",
                "Civic journal failed to restore the queue and outcome")
    print("PASS: standalone law, police and fire; source reports, unknown subject, real capacity, host arrivals, duty handover and recovery.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    with TemporaryDirectory() as folder:
        check(args.dotnet, Path(folder))
