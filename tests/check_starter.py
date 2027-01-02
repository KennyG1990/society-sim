"""Verify the copied starter in a directory without source or build products."""
import argparse
import json
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def check_selection(dotnet, folder, catalog, run):
    guide = (Path(folder) / "module-api.md").read_text(encoding="utf-8")
    table = guide.split("## Select the modules\n", 1)[1].split("\n## ", 1)[0]
    if set(re.findall(r"^\| `(\w+)` \|", table, re.M)) != {m["id"] for m in catalog["modules"]}:
        raise ValueError("The published module table disagrees with the packaged catalog")
    expected_ops = {
        "configure", "sessionStats", "limitStatus",
        "beginDeltaFeed", "pollDeltas", "endDeltaFeed", "deltaFeedStatus",
        "forkSession", "forkCall", "forkStatus", "closeFork",
        "inspectActor", "applyHostFrame",
        "save", "beginSave", "saveStatus", "exportCheckpoint",
    }
    if set(catalog["sessionOperations"]) != expected_ops:
        raise ValueError("Incomplete session operation catalog")
    if catalog.get("deltaFeedVersion") != 1 or catalog.get("forkSessionVersion") != 1 or catalog.get("inspectorVersion") != 1:
        raise ValueError("Missing host ergonomics protocol versions")
    caps = catalog.get("capabilities", {})
    for cap in ("deltaFeed", "forkSession", "inspector", "locklessCheckpointExport"):
        if caps.get(cap, {}).get("version") != 1:
            raise ValueError(f"Missing capability {cap}")
    example = guide.split("## Change the selection while playing\n", 1)[1].split("\n## ", 1)[0]
    manifest = Path(folder) / "empty.json"
    manifest.write_text(re.search(r"```json\n(.*?)\n```", example, re.S).group(1), encoding="utf-8")
    transcript = re.search(r"```jsonl\n(.*?)\n```", example, re.S).group(1)
    connect = (dotnet, "SocietySim.Cli.dll", "connect", manifest.name, "empty.sim")
    ready, *responses = map(json.loads, run(*connect, input=transcript + "\n").splitlines())
    if ready["enabled"] != [] or len(responses) != len(transcript.splitlines()) or not all(r["ok"] for r in responses):
        raise ValueError("Documented empty-world configuration failed")
    queries = [transcript.splitlines()[0]]
    for i, account in enumerate(("station", "supplier"), 2):
        queries.append(json.dumps({"id": i, "op": "balance", "data": {"accountId": account}}))
    ready, enabled, station, supplier = map(json.loads, run(*connect, input="\n".join(queries) + "\n").splitlines())
    if ready["enabled"] != [] or enabled["result"]["enabled"] != ["economy"] or [r["result"]["amount"] for r in (station, supplier)] != [75, 25]:
        raise ValueError("The documented restart changed the selected modules or the balances")


def check_limits(guide):
    # The pinned dense run is reference data. Never infer a host's frame rate from it.
    section = guide.partition("## Size a host")[2].split("\n## ", 1)[0]
    required = ("p99 below 250 ms", "128 events", "br1", "128 MiB", "256 MiB", "(checkpoint-encoding.md)",
                "issuecomment-7674572788", "7b1d3e6", "excludes host callbacks",
                "observed events due on the same tick up to 2.39 seconds apart, including requests still awaiting host replies",
                "includes capture, intervening work and status polling", "decimal MB",
                "| Actors | Scheduler p99 (ms) | Capture (ms) | Start to durable (ms) | In-process reopen (ms) | Peak working set (MB) |",
                "| 1,000 | 20.706 | 3 | 83 | 111 | 75 |",
                "| 10,000 | 25.948 | 13 | 339 | 946 | 209 |",
                "| 100,000 | 33.342 | 392 | 2,653 | 8,435 | 1,370 |")
    if any(value not in section for value in required):
        raise ValueError("Missing or inconsistent starter performance reference")


def check_limit_page(dotnet, folder, run):
    # Every row of the page against a world with all modules, in the same order.
    page = (Path(folder) / "limits.md").read_text(encoding="utf-8")
    rows = [(name, int(allowed.replace(",", "")), owner, (re.findall(r"`(retain\w+)`", room) or [""])[0])
            for name, allowed, owner, room in re.findall(r"^\| `(\w+)` \| ([\d,]+)(?: per (\w+)(?: and skill)?)? \| (.*) \|$", page, re.M)]
    provides = ["actorIds", "witnesses", "accountIds", "openingBalances", "opportunities", "actionOutcomes"]
    manifest = {"version": 1, "world": "limits", "provides": provides, "checkpointEncoding": "br1",
                "enable": ["identity", "memory", "retrieval", "economy", "behavior", "deliberation", "affect", "skills", "social",
                           "commerce", "command", "diplomacy", "queues", "regions", "sensors", "supply"]}
    (Path(folder) / "limits.json").write_text(json.dumps(manifest), encoding="utf-8")
    calls = "\n".join(json.dumps({"id": i, "op": op}) for i, op in enumerate(("limitStatus", "save", "limitStatus"), 1)) + "\n"
    answers = list(map(json.loads, run(dotnet, "SocietySim.Cli.dll", "connect", "limits.json", "limits.sim", input=calls).splitlines()))
    if not answers[0].get("ready") or not all(a["ok"] for a in answers[1:]):
        raise ValueError(f"The world with every module failed: {answers}")
    limits = answers[3]["result"]["limits"]
    expected = [(x["limit"], x["allowed"], x.get("owner", ""), x.get("setting", "")) for x in limits]
    if rows != expected or len(answers[1]["result"]["limits"]) != len(limits) - 2:
        raise ValueError(f"limits.md disagrees with the engine: {sorted(set(rows) ^ set(expected), key=str)} or another order")


def check(dotnet, archive):
    with TemporaryDirectory() as folder:
        with ZipFile(archive) as bundle:
            bundle.extractall(folder)
        readme = (Path(folder) / "README.md").read_text(encoding="utf-8")
        check_limits(readme)

        def run(*args, input=None):
            return subprocess.run(args, cwd=folder, input=input, capture_output=True, text=True, encoding="utf-8", check=True).stdout

        catalog = json.loads(run(dotnet, "SocietySim.Cli.dll", "modules"))
        if "br1" not in catalog.get("checkpointEncodings",[]) or not (Path(folder)/"checkpoint-encoding.md").is_file():
            raise ValueError("Missing opt-in checkpoint encoding or guide")
        if not (Path(folder) / "host-ergonomics.md").is_file() or not (Path(folder) / "host-throughput-and-batching.md").is_file():
            raise ValueError("Missing host-ergonomics or host-throughput-and-batching guide in starter")
        if catalog.get("capabilities", {}).get("hostFrameBatch") != {"version": 1} or "applyHostFrame" not in catalog.get("sessionOperations", []):
            raise ValueError("Missing hostFrameBatch capability or applyHostFrame session operation")
        check_selection(dotnet, folder, catalog, run)
        check_limit_page(dotnet, folder, run)
        base = {"identity", "memory", "economy", "law", "police", "fire", "witnessReports", "retrieval", "workday", "behavior"}
        added = {
            "chronicle": ("chronicleVersion", {"recordChronicle", "explainChronicle", "chronicleStatus", "recordCommunityFact", "communityHistory", "communityFamilies", "communityCensus", "communityMemorials", "communityVisitSummary"}, set()),
            "affect": ("affectVersion", {"recordAffect", "supportAffect", "affectStatus", "setMoodPolicy", "defineMoodCause", "recordMoodCause", "advanceMood"}, {"identity"}),
            "skills": ("skillMasteryVersion", {"recordSkillGain", "skillStatus", "setSkillRustPolicy", "setSkillTalent", "setStartingSkill", "startApprenticeship", "completeApprenticeshipShift", "manageApprenticeship", "apprenticeshipStatus", "createCrewProject", "assignCrewMember", "commitCrewPool", "completeCrewStage", "manageCrewProject", "crewProjectStatus"}, {"identity"}),
            "network": ("settlementNetworkVersion", {"defineSettlement", "defineRoute", "setSettlementRelation", "dispatchCaravan", "reportCaravanEvent", "arriveCaravan", "sendDelayedMessage", "deliverDelayedMessages", "networkStatus", "settlementSignals"}, {"identity"}),
            "command": ("commandVersion", {"defineCommandGroup", "manageCommandGroup", "setCommandDelegation", "setStandingDirective", "issueCommandOrder", "deliverCommandOrders", "respondCommandOrder", "reportCommandLink", "evaluateCommand", "commandStatus"}, {"identity"}),
            "regions": ("regionsVersion", {"defineRegion", "defineRegionEdge", "updateRegionEdge", "setRegionPolicy", "bindRegionSite", "reportRegionPresence", "advanceRegions", "evaluateRegionAccess", "regionRoute", "regionStatus"}, {"identity"}),
            "sensors": ("sensorsVersion", {"setSensorPolicy", "reportSensorDetection", "reportAreaSweep", "shareSensorTrack", "advanceSensors", "querySensorContacts", "evaluateSensorVisibility", "sensorStatus"}, {"identity"}),
            "supply": ("supplyVersion", {"defineSupplyNode", "defineSupplyEdge", "updateSupplyEdge", "registerSupplyConsumer", "setSupplyRegime", "replenishSupplyBuffer", "advanceSupply", "querySupplyFlow", "supplyStatus"}, {"identity"}),
            "queues": ("queuesVersion", {"defineCapability", "setCapabilityGrant", "defineFacility", "setFacilityRate", "defineQueueRecipe", "enqueueFacilityItem", "manageQueueItem", "advanceQueues", "evaluateCapabilities", "queueStatus"}, {"identity"}),
            "diplomacy": ("diplomacyVersion", {"defineDiplomaticTreaty", "reportTreatyBreach", "definePostureRule", "recordEncounter", "setCohesionState", "advanceDiplomacy", "evaluatePosture", "evaluateDiplomacyAccess", "diplomacyStatus"}, {"identity"}),
            "coalitions": ("coalitionVersion", {"formCoalition", "pledgeCoalition", "declareAction", "defineNorm", "reportNormBreach", "coalitionStatus"}, {"social"}),
            "markets": ("marketDynamicsVersion", {"configureMarket", "setTaxPolicy", "marketTrade", "recordMarketSignal", "seizeCovert", "marketStatus"}, {"economy", "commerce", "institutions"}),
            "social": ("socialVersion", {"recordSocial", "socialStatus", "socialVeracity", "socialTellable", "setRelationRules", "recordTogether", "setStandoffRules", "recordStandoff", "weighStandoff", "standoffStatus", "announceSocial", "learnAnnouncements", "recordContest", "contestStatus"}, {"identity"}),
            "commerce": ("commerceVersion", {"trade", "tradeStatus", "previewSettlement", "planWorkshop", "planBusiness", "planProcess"}, set()),
            "deliberation": ("deliberationVersion", {"setAmbition", "suggestAction", "measure", "studyStatus", "prepareDecision", "resolveDecision"}, {"identity", "behavior"}),
            "institutions": ("institutionVersion", {"govern", "institutionStatus"}, {"identity", "social", "economy"}),
            "cooperation": ("cooperationVersion", {"setCooperation", "cooperationStatus"}, {"institutions", "behavior"}),
        }
        by_id = {m["id"]: m for m in catalog["modules"]}
        for name, capability in [("commerce","supplierVersion"),("commerce","settlementVersion"),("commerce","procurementVersion"),("commerce","workshopVersion"),("commerce","businessVersion"),("commerce","leaseVersion"),("commerce","consumeVersion"),
                                 ("social","rivalryVersion"),("social","mandateVersion"),("social","deceptionVersion"),("social","contestVersion"),("social","gossipDialogueVersion"),("social","tellableVersion"),("social","relationsVersion"),("social","standoffVersion"),("behavior","companyVersion"),("social","socialTextVersion"),("social","siteAnnouncementVersion"),
                                 ("coalitions","normVersion"),
                                 ("commerce","processVersion"),("deliberation","comparisonVersion"),("deliberation","projectVersion"),("deliberation","decisionPacketVersion"),
                                 ("institutions","successionVersion"),("institutions","multiHeirEstateVersion"),("institutions","fundedDispatchVersion"),("institutions","secretBallotVersion"),
                                 ("institutions","utilityVersion"),("institutions","facilityVersion"),("institutions","marketZoneVersion"),
                                 ("markets","taxationVersion"),("markets","covertMarketVersion"),
                                 ("affect","dailyMoodVersion"),("chronicle","communityChronicleVersion"),("chronicle","communityVisitSummaryVersion"),
                                 ("law","adjudicationVersion"),("identity","lifecycleVersion"),("identity","householdVersion"),("identity","displayNameVersion"),("identity","upbringingVersion"),
                                 ("skills","skillProfileVersion"),("skills","apprenticeshipVersion"),("skills","crewProjectVersion"),("network","caravanSponsorshipVersion")]:
            if by_id[name].get(capability)!=1:
                raise ValueError(f"Missing {capability} on {name}")
        if not {"bindActor", "resolveActor", "recordLifecycle", "lifecycleStatus", "recordHousehold", "householdStatus",
                "configureUpbringing", "setKinship", "reportChildWishContext", "childWishStatus",
                "proposeParenthood", "confirmUpbringingBirth", "offerChildhoodIntents", "recordChildhoodPractice",
                "confirmUpbringingAdulthood", "chooseAdultWork", "advanceUpbringing", "upbringingStatus"} <= set(by_id["identity"]["operations"]):
            raise ValueError("Incomplete identity lifecycle, household, and upbringing operations")
        if not {"report", "defineRule", "reviewReport", "adjudicate", "appeal", "caseStatus"} <= set(by_id["law"]["operations"]):
            raise ValueError("Incomplete law adjudication operations")
        if not (Path(folder) / "decision-packet.md").is_file() or not (Path(folder) / "town-convergence.md").is_file() or not (Path(folder) / "upbringing.md").is_file():
            raise ValueError("Missing decision-packet, town-convergence, or upbringing contract guide")
        if set(by_id) != base | set(added) or len(by_id) != len(catalog["modules"]):
            raise ValueError("Incomplete starter catalog")
        for name, (version, operations, dependencies) in added.items():
            spec = by_id[name]
            doc_file = "skills-crews.md" if name == "skills" else name + ".md"
            if (spec.get(version) != 1 or set(spec["operations"]) != operations
                    or set(spec.get("requiresModules") or []) != dependencies
                    or not (Path(folder) / doc_file).is_file()):
                raise ValueError(f"Missing or changed {name} adapter contract")
        behavior = next(m for m in catalog["modules"] if m["id"] == "behavior")
        for feature in ("externalOffer","externalHelp","retirement","journeyStop","commitment","progress","habitat","routeLearning","procedure","preference","turnContext",
                        "operationEffects","operationCancellation","stepAttribution","rejectionDisposition","stepCancellation","batchStatus","safeResponse","sustainedEventCompaction","executionPreemption","targetReplenishment","stationaryCustody","agreement","direction","help","sustainedActivity"):
            spec=by_id["retrieval" if feature in ("preference","turnContext") else "behavior"]
            if spec.get(feature+"Version")!=(2 if feature=="retirement" else 1):
                raise ValueError(f"Missing {feature} contract")
        if not {"permitOffer","reportReach","retireActor","stopJourney","setCommitment","reportDirection","setHelpPolicy","helpIntent","respondHelp",
                "reconcileNeedLevel","interruptActivity","continueActivity","reviseHabitat","knownSite","knownRelations","planPlaces",
                "setRouteLearning","routeStatus","defineProcedure","openOrder","transferOrder",
                "reportFacility","orderStatus","orderFact","returnOrder","depositOrder","reportPickup","cancelOperation","cancelStep",
                "behaviorStatuses","autonomyStatuses","tryRespondAutonomy","tryRespondExecution","preemptExecution","setTargetReplenishment",
                "submitOffer","considerOffer","withdrawOffer","authorizeOffer","offerStatus",
                "defineSustainedActivity","reportSustainedActivity","sustainedActivityStatus"} <= set(behavior["operations"]):
            raise ValueError("Incomplete timeline operations")
        if behavior.get("needReconciliationVersion") != 1 or behavior.get("runtimeLongevityVersion") != 1:
            raise ValueError("Missing runtime longevity contract")
        if not {"turnContextStatus","replaceTurnContext"} <= set(by_id["retrieval"]["operations"]):
            raise ValueError("Missing audience operations")
        for topic in ("community-chronicle","community-visit-summary","commitments","progress","habitat","preferences","turn-context","route-learning","procedures",
                      "stationary-custody","agreements","help-seeking","procurement","workshops","business","sustained-activities","step-control-and-sponsorship","persistent-world-resilience","runtime-longevity"):
            if not (Path(folder)/(topic+".md")).is_file(): raise ValueError("Missing "+topic+" guide")
        if (behavior.get("behaviorVersion") != 1 or "resolveAction" not in behavior["operations"]
                or not all((Path(folder) / name).is_file() for name in ("behavior.py", "runtime-behavior.md"))):
            raise ValueError("Missing behavior contract or starter files")
        if (behavior.get("autonomyVersion") != 2 or "advanceAutonomy" not in behavior["operations"]
                or not (Path(folder) / "autonomy.py").is_file()):
            raise ValueError("Missing autonomous behavior contract")
        retrieval = next(m for m in catalog["modules"] if m["id"] == "retrieval")
        if retrieval.get("sourcedDialogueVersion") != 1 or "readAccount" not in retrieval["operations"]:
            raise ValueError("Starter did not advertise the sourced dialogue contract")
        if not (Path(folder) / "sourced-dialogue.md").is_file():
            raise ValueError("Missing sourced dialogue integration guide")
        if retrieval.get("domainVersion") != 1 or "teach" not in retrieval["operations"]:
            raise ValueError("Starter did not advertise the domain contract")
        if not (Path(folder) / "rag-domains.md").is_file() or not (Path(folder) / "domain_journey.py").is_file():
            raise ValueError("Starter is missing the domain contract or its example")
        for profile in ("memory", "economy", "civic", "witness-dispatch", "context"):
            if not json.loads(run(dotnet, "SocietySim.Cli.dll", "check-config", profile + ".json"))["ready"]:
                raise ValueError("Packaged manifest did not validate")
        import sys
        guide = (Path(folder) / "portable-workday.md").read_text(encoding="utf-8")
        for domain in ("workday-market.json", "workday-station.json"):
            fixture = json.loads((Path(folder) / domain).read_text())
            view = json.loads(run(sys.executable, "-B", "workday.py", domain, "--until", "10", "--dotnet", dotnet))
            if view["stock"][0]["good"] != fixture["workday"]["routes"][0]["good"] or view["stock"][0]["onHand"] != 4 or view["balances"][1]["amount"] != 5:
                raise ValueError("Packaged domain example disagrees with the declared host world")
        market = json.loads((Path(folder) / "workday-market.json").read_text())
        profile = Path(folder) / "workday-profile.json"
        profile.write_text(json.dumps(market["manifest"]), encoding="utf-8")
        setup = [{"id":i,"op":"openAccount","data":a} for i,a in enumerate(market["accounts"],100)]
        setup.append({"id":102,"op":"setupWorkday","data":market["workday"]})
        lines = [json.dumps(row) for row in setup] + re.search(r"```jsonl\n(.*?)\n```", guide, re.S).group(1).splitlines()
        wire = subprocess.run([dotnet,"SocietySim.Cli.dll","connect",str(profile)],cwd=folder,text=True,
                              capture_output=True,input="\n".join(lines)+"\n",check=True)
        ready,*rows = map(json.loads,wire.stdout.splitlines())
        if not ready["ready"] or len(rows)!=len(lines) or not all(row["ok"] for row in rows) or rows[-1]["result"]["amount"]!=5:
            raise ValueError("Published workday transcript failed")
        output = run(sys.executable, "-B", "client.py", "--dotnet", dotnet)
        if "I saw the lanterns light up." not in output or "Jo: []" not in output:
            raise ValueError("Packaged client failed the witness/reload example")
        context = run(sys.executable, "-B", "ask_character.py", "--dotnet", dotnet)
        if "PASS: ranked witness, attributed report and uninformed bystander" not in context:
            raise ValueError("Packaged actor-context example failed")
        floor = json.loads(run(sys.executable, "-B", "evaluate_replies.py", "--dotnet", dotnet))
        if floor["gate"] != "CONTROL_ONLY" or floor["correct"] != {"answerable": 16, "unknown": 16} or floor["calls"] != 0:
            raise ValueError("Packaged factual dialogue control failed")
        # Run the same prepare/resolve/confirm sequence exposed to an external game host.
        # Keep one connection open so the review uses the live turn handle.
        with subprocess.Popen([dotnet, "SocietySim.Cli.dll", "connect", "context.json"], cwd=folder,
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8") as host:
            assert json.loads(host.stdout.readline())["ready"]
            def call(op, **fields):
                host.stdin.write(json.dumps(dict(id=1, op=op, data=fields)) + "\n")
                host.stdin.flush()
                receipt = json.loads(host.stdout.readline())
                assert receipt["ok"], receipt
                return receipt["result"]
            try:
                call("registerActor", actorId="guide")
                call("observe", eventId="bell", tick=1, witnesses=["guide"], text="I rang the bell twice.")
                turn = call("prepareReply", query=dict(actorId="guide",question="How often did you ring it?",asOfTick=1,recordId="bell"), presentation="spoken")
                draft = call("resolveReply",turn=turn["turn"],response='{"choice":1,"line":"I rang it twice."}')
                assert draft["status"] == "needs-review" and "citation" not in draft
                answer = call("confirmReply",turn=turn["turn"],response='{"supported":true,"quote":"I rang the bell twice."}')
                assert answer["text"] == "I rang it twice." and answer["citation"]["id"] == "bell"
            finally:
                host.stdin.close()
        paired = run(sys.executable, "-B", "paired_save.py", "--dotnet", dotnet)
        if "PASS: paired rewind and wrong-generation rejection" not in paired:
            raise ValueError("Packaged game-save pairing example failed")
        comparison = run(sys.executable, "-B", "sourced_dialogue.py", "--dotnet", dotnet)
        if "Those accounts disagree." not in comparison or "I opened the west locker" not in comparison:
            raise ValueError("Packaged sourced dialogue example failed")
        # Execute the two transcripts directly from the guide that shipped in the ZIP.
        if not (Path(folder) / "module-api.md").is_file():
            raise ValueError("Missing API reference")
        transcripts = [section.split("\n```", 1)[0] for section in readme.split("```jsonl\n")[1:]]
        if len(transcripts) != 2:
            raise ValueError("Expected two walkthrough transcripts")

        def replay(transcript):
            result = subprocess.run([dotnet, "SocietySim.Cli.dll", "connect", "witness-dispatch.json", "harbor.sim"],
                                    input=transcript + "\n", cwd=folder, capture_output=True, text=True, check=True)
            ready, *replies = map(json.loads, result.stdout.splitlines())
            ids = [json.loads(line)["id"] for line in transcript.splitlines()]
            if (not ready["ready"] or ready["providers"]["incidentReports"] != "witnessReports"
                    or [r["id"] for r in replies] != ids or not all(r["ok"] for r in replies)):
                raise ValueError(f"Published walkthrough failed: {replies}")
            return [r["result"] for r in replies]

        first, resumed = [replay(transcript) for transcript in transcripts]
        expected_report = dict(reportId="case-7", source="may", site="east-gate", kind="gate-open", tick=12, witnessEventId="gate-7")
        if (first[3] != [] or first[4] != {"applied": True} or first[6]["state"] != "enRoute"
                or first[6]["unitId"] != "unit-2" or first[7] != {"saved": True} or resumed[1] != first[6]
                or resumed[0]["report"] != expected_report or resumed[2] != {"applied": False}):
            raise ValueError("Published walkthrough disagrees with the restored world")
    print("PASS: extracted starter, five profiles, factual and spoken dialogue, ranked context, memory client, guide transcripts and paired rewind.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    check(args.dotnet, args.archive)
