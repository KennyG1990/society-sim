using System.Reflection;

namespace SocietySim.Hosting;

public sealed record ProviderBinding(string Capability, string Provider, string[]? DependsOn = null);
public sealed record CapabilityInfo(string? Module, int Version);
public sealed record HostManifest(int Version, string World, string[] Provides, string[] Enable)
{
    public string[]? RetrievalDomains { get; init; }
    public string? CheckpointEncoding { get; init; }
    public CompactionPolicy? Compaction { get; init; }
    public Dictionary<string, int>? RequiresCapabilities { get; init; }
    public ProviderBinding[]? ProviderBindings { get; init; }
    /// <summary>"own" if everybody looks at things in their own way, "exact" if everybody weighs them alike. New worlds start with "own", and a save keeps what it had unless this says something else.</summary>
    public string? Judgment { get; init; }
}
public sealed record ModuleSpec(string Id, string[] Requires, string[] Owns, string[] Operations, string[]? RequiresModules = null)
{
    public int? SourcedDialogueVersion { get; init; }
    public int? DomainVersion { get; init; }
    public int? PreferenceVersion { get; init; }
    public int? TurnContextVersion { get; init; }
    public int? WorkdayVersion { get; init; }
    public int? WorkdayCommerceBridgeVersion { get; init; }
    public int? AutonomyVersion { get; init; }
    public int? HandoffVersion { get; init; }
    public int? BehaviorVersion { get; init; }
    public int? CommitmentVersion { get; init; }
    public int? ProcurementVersion { get; init; }
    public int? WorkshopVersion { get; init; }
    public int? BusinessVersion { get; init; }
    public int? ProcessVersion { get; init; }
    public int? DirectionVersion { get; init; }
    public int? HelpVersion { get; init; }
    public int? ExternalHelpVersion { get; init; }
    public int? HelpArbitrationVersion { get; init; }
    public int? ExternalOfferVersion { get; init; }
    public int? ProgressVersion { get; init; }
    public int? HabitatVersion { get; init; }
    public int? JourneyStopVersion { get; init; }
    public int? RetirementVersion { get; init; }
    public int? RouteLearningVersion { get; init; }
    public int? ProcedureVersion { get; init; }
    public int? ReusableCapacityVersion { get; init; }
    public int? OperationEffectsVersion { get; init; }
    public int? OperationCancellationVersion { get; init; }
    public int? StationaryCustodyVersion { get; init; }
    public int? PassiveChangeVersion { get; init; }
    public int? AgreementVersion { get; init; }
    public int? LinkedAgreementVersion { get; init; }
    public int? WindowReleaseVersion { get; init; }
    public int? SustainedActivityVersion { get; init; }
    public int? TargetReconciliationVersion { get; init; }
    public int? HabitatCompactionVersion { get; init; }
    public int? MemoryFoldingVersion { get; init; }
    public int? MemoryRetentionVersion { get; init; }
    public int? NeedDeltaVersion { get; init; }
    public int? NeedReconciliationVersion { get; init; }
    public int? RuntimeLongevityVersion { get; init; }
    public int? MultiInputBomVersion { get; init; }
    public int? ShortageDispatchVersion { get; init; }
    public int? TransientHazardsVersion { get; init; }
    public int? DiscretionaryIntentsVersion { get; init; }
    public int? CompanyVersion { get; init; }
    public int? InclinationVersion { get; init; }
    public int? InclinationRolloverVersion { get; init; }
    public int? PlaceChoiceVersion { get; init; }
    public int? HomeAttachmentVersion { get; init; }
    public int? JudgmentVersion { get; init; }
    public int? FindingOutVersion { get; init; }
    public int? PlaceRelationVersion { get; init; }
    public int? PlacePlanVersion { get; init; }
    public int? CapabilityLadderVersion { get; init; }
    public int? GroupPlanVersion { get; init; }
    public int? DelayedOutcomeVersion { get; init; }
    public int? DeliveryEndpointsVersion { get; init; }
    public int? ProcedureProgressVersion { get; init; }
    public int? BorrowedAssetsVersion { get; init; }
    public int? ActionMemoryVersion { get; init; }
    public int? IdentityVersion { get; init; }
    public int? SocialVersion { get; init; }
    public int? SocialExchangeVersion { get; init; }
    public int? DeceptionVersion { get; init; }
    public int? MandateVersion { get; init; }
    public int? RivalryVersion { get; init; }
    public int? RelationsVersion { get; init; }
    public int? StandoffVersion { get; init; }
    public int? InstitutionVersion { get; init; }
    public int? InstructionVersion { get; init; }
    public int? CooperationVersion { get; init; }
    public int? SuccessionVersion { get; init; }
    public int? DeliberationVersion { get; init; }
    public int? ComparisonVersion { get; init; }
    public int? ProjectVersion { get; init; }
    public int? CommerceVersion { get; init; }
    public int? SettlementVersion { get; init; }
    public int? SupplierVersion { get; init; }
    public int? ConsumeVersion { get; init; }
    public int? TradeStateVersion { get; init; }
    public int? LeaseVersion { get; init; }
    public int? MultiHeirEstateVersion { get; init; }
    public int? FundedDispatchVersion { get; init; }
    public int? SecretBallotVersion { get; init; }
    public int? AdjudicationVersion { get; init; }
    public int? LifecycleVersion { get; init; }
    public int? HouseholdVersion { get; init; }
    public int? UpbringingVersion { get; init; }
    public int? UtilityVersion { get; init; }
    public int? FacilityVersion { get; init; }
    public int? MarketZoneVersion { get; init; }
    public int? ContestVersion { get; init; }
    public int? GossipDialogueVersion { get; init; }
    public int? DecisionPacketVersion { get; init; }
    public int? DecisionRetrievalVersion { get; init; }
    public int? PracticeScopeVersion { get; init; }
    public int? EpisodeRecallVersion { get; init; }
    public int? GroupAudienceVersion { get; init; }
    public int? RankFusionVersion { get; init; }
    public int? LessonLineageVersion { get; init; }
    public int? ReportFieldsVersion { get; init; }
    public int? ChronicleVersion { get; init; }
    /// <summary>1: `tell` takes the ID of a chronicle entry.</summary>
    public int? ChronicleTellVersion { get; init; }
    public int? CommunityChronicleVersion { get; init; }
    public int? CommunityVisitSummaryVersion { get; init; }
    public int? MarketDynamicsVersion { get; init; }
    public int? MarketPricingVersion { get; init; }
    public int? MarketHistoryVersion { get; init; }
    public int? TaxationVersion { get; init; }
    public int? CovertMarketVersion { get; init; }
    public int? CoalitionVersion { get; init; }
    public int? NormVersion { get; init; }
    public int? AffectVersion { get; init; }
    public int? DailyMoodVersion { get; init; }
    public int? SkillMasteryVersion { get; init; }
    public int? SkillProfileVersion { get; init; }
    public int? ApprenticeshipVersion { get; init; }
    public int? CrewProjectVersion { get; init; }
    public int? SettlementNetworkVersion { get; init; }
    public int? CaravanSponsorshipVersion { get; init; }
    public int? CommandVersion { get; init; }
    public int? RegionsVersion { get; init; }
    public int? SensorsVersion { get; init; }
    public int? SupplyVersion { get; init; }
    public int? QueuesVersion { get; init; }
    public int? StepAttributionVersion { get; init; }
    public int? RejectionDispositionVersion { get; init; }
    public int? StepCancellationVersion { get; init; }
    public int? BatchStatusVersion { get; init; }
    public int? SafeResponseVersion { get; init; }
    public int? SustainedEventCompactionVersion { get; init; }
    public int? ExecutionPreemptionVersion { get; init; }
    public int? TargetReplenishmentVersion { get; init; }
    public int? DiplomacyVersion { get; init; }
    public int? TellableVersion { get; init; }
    public int? DisplayNameVersion { get; init; }
    public int? SocialTextVersion { get; init; }
    public int? SiteAnnouncementVersion { get; init; }
    public string[]? Domains { get; init; }
}
public sealed record SetupProblem(string Module, string Code, string Detail);
public sealed record HostPlan(bool Ready, string[] Enabled, SetupProblem[] Problems, IReadOnlyDictionary<string, string> Providers);

/// <summary>The manifest describes what the host can supply and what Society Sim should own.</summary>
public static class ModuleCatalog
{
    private static readonly PropertyInfo[] VersionProperties = typeof(ModuleSpec)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.Name.EndsWith("Version", StringComparison.Ordinal) && p.PropertyType == typeof(int?))
        .ToArray();

    public static ModuleSpec[] Describe() =>
    [
        new("identity", ["actorIds"], ["actorIdentity"], [
            "bindActor", "resolveActor", "recordLifecycle", "lifecycleStatus", "recordHousehold", "householdStatus",
            "configureUpbringing", "setKinship", "reportChildWishContext", "childWishStatus",
            "proposeParenthood", "confirmUpbringingBirth", "offerChildhoodIntents", "recordChildhoodPractice",
            "confirmUpbringingAdulthood", "chooseAdultWork", "advanceUpbringing", "upbringingStatus"
        ]) { IdentityVersion = 1, DisplayNameVersion = 1, LifecycleVersion = 1, HouseholdVersion = 1, UpbringingVersion = 1 },
        new("chronicle", [], ["causalChronicle"],
            ["recordChronicle", "explainChronicle", "chronicleStatus", "recordCommunityFact",
             "communityHistory", "communityFamilies", "communityCensus", "communityMemorials", "communityVisitSummary"])
        { ChronicleVersion = 1, ChronicleTellVersion = 1, CommunityChronicleVersion = 1, CommunityVisitSummaryVersion = 1 },
        new("institutions", [], ["collectiveMandates"], ["govern", "institutionStatus"], ["identity", "social", "economy"]) { InstitutionVersion = 1, SuccessionVersion = 1, InstructionVersion = 1, MultiHeirEstateVersion = 1, FundedDispatchVersion = 1, SecretBallotVersion = 1, UtilityVersion = 1, FacilityVersion = 1, MarketZoneVersion = 1 },
        new("cooperation", [], ["mutualAid"], ["setCooperation", "cooperationStatus"], ["institutions", "behavior"]) { CooperationVersion = 1 },
        new("deliberation", [], ["ambitions", "experiments"], ["setAmbition", "suggestAction", "measure", "studyStatus", "prepareDecision", "resolveDecision"], ["identity", "behavior"]) { DeliberationVersion = 1, ComparisonVersion = 1, ProjectVersion = 1, DecisionPacketVersion = 1, DecisionRetrievalVersion = 1 },
        new("commerce", [], ["tradeLots", "tradeOrders"], ["trade", "tradeStatus", "previewSettlement", "planWorkshop", "planBusiness", "planProcess"]) { CommerceVersion = 1, SupplierVersion = 1, SettlementVersion = 1, ProcurementVersion = 1, WorkshopVersion = 1, BusinessVersion = 1, ProcessVersion = 1, LeaseVersion = 1, ConsumeVersion = 1, TradeStateVersion = 2 },
        new("markets", [], ["marketDynamics", "civicTaxation", "covertMarkets"], ["configureMarket", "setTaxPolicy", "marketTrade", "recordMarketSignal", "seizeCovert", "marketStatus"], ["economy", "commerce", "institutions"]) { MarketDynamicsVersion = 1, MarketPricingVersion = 1, MarketHistoryVersion = 1, TaxationVersion = 1, CovertMarketVersion = 1 },
        new("social", [], ["socialBeliefs"], ["recordSocial", "socialStatus", "socialVeracity", "socialTellable", "announceSocial", "learnAnnouncements", "recordContest", "contestStatus", "setRelationRules", "recordTogether", "setStandoffRules", "recordStandoff", "weighStandoff", "standoffStatus"], ["identity"]) { SocialVersion = 1, RelationsVersion = 1, StandoffVersion = 1, SocialExchangeVersion = 1, RivalryVersion = 1, MandateVersion = 1, DeceptionVersion = 1, ContestVersion = 1, GossipDialogueVersion = 1, TellableVersion = 1, SocialTextVersion = 1, SiteAnnouncementVersion = 1 },
        new("coalitions", [], ["informalCoalitions", "socialNorms"], ["formCoalition", "pledgeCoalition", "declareAction", "defineNorm", "reportNormBreach", "coalitionStatus"], ["social"]) { CoalitionVersion = 1, NormVersion = 1 },
        new("affect", [], ["affectState"],
            ["recordAffect", "supportAffect", "affectStatus", "setMoodPolicy", "defineMoodCause", "recordMoodCause", "advanceMood"],
            ["identity"]) { AffectVersion = 1, DailyMoodVersion = 1 },
        new("skills", [], ["skillMastery", "apprenticeships", "crewProjects"],
            ["recordSkillGain", "skillStatus", "setSkillRustPolicy", "setSkillTalent", "setStartingSkill",
             "startApprenticeship", "completeApprenticeshipShift",
             "manageApprenticeship", "apprenticeshipStatus", "createCrewProject", "assignCrewMember",
             "commitCrewPool", "completeCrewStage", "manageCrewProject", "crewProjectStatus"],
            ["identity"]) { SkillMasteryVersion = 1, SkillProfileVersion = 1, ApprenticeshipVersion = 1, CrewProjectVersion = 1 },
        new("network", [], ["settlementNetwork"],
            ["defineSettlement", "defineRoute", "setSettlementRelation", "dispatchCaravan",
             "reportCaravanEvent", "arriveCaravan", "sendDelayedMessage", "deliverDelayedMessages",
             "networkStatus", "settlementSignals"],
            ["identity"]) { SettlementNetworkVersion = 1, CaravanSponsorshipVersion = 1 },
        new("command", [], ["commandChains", "standingDirectives", "delegatedAuthority"],
            ["defineCommandGroup", "manageCommandGroup", "setCommandDelegation", "setStandingDirective",
             "issueCommandOrder", "deliverCommandOrders", "respondCommandOrder", "reportCommandLink",
             "evaluateCommand", "commandStatus"],
            ["identity"]) { CommandVersion = 1 },
        new("regions", [], ["spatialRegions", "territorialControl"],
            ["defineRegion", "defineRegionEdge", "updateRegionEdge", "setRegionPolicy",
             "bindRegionSite", "reportRegionPresence", "advanceRegions", "evaluateRegionAccess",
             "regionRoute", "regionStatus"],
            ["identity"]) { RegionsVersion = 1 },
        new("sensors", [], ["epistemicVisibility", "sensorContacts"],
            ["setSensorPolicy", "reportSensorDetection", "reportAreaSweep", "shareSensorTrack",
             "advanceSensors", "querySensorContacts", "evaluateSensorVisibility", "sensorStatus"],
            ["identity"]) { SensorsVersion = 1 },
        new("supply", [], ["supplyLines", "upkeepBuffers"],
            ["defineSupplyNode", "defineSupplyEdge", "updateSupplyEdge", "registerSupplyConsumer",
             "setSupplyRegime", "replenishSupplyBuffer", "advanceSupply", "querySupplyFlow", "supplyStatus"],
            ["identity"]) { SupplyVersion = 1 },
        new("queues", [], ["facilityQueues", "capabilityTrees"],
            ["defineCapability", "setCapabilityGrant", "defineFacility", "setFacilityRate",
             "defineQueueRecipe", "enqueueFacilityItem", "manageQueueItem", "advanceQueues",
             "evaluateCapabilities", "queueStatus"],
            ["identity"]) { QueuesVersion = 1 },
        new("diplomacy", [], ["encounters", "postureRules", "diplomaticTreaties"],
            ["defineDiplomaticTreaty", "reportTreatyBreach", "definePostureRule", "recordEncounter",
             "setCohesionState", "advanceDiplomacy", "evaluatePosture", "evaluateDiplomacyAccess",
             "diplomacyStatus"],
            ["identity"]) { DiplomacyVersion = 1 },
        new("behavior", ["opportunities", "actionOutcomes"], ["needLevels", "behaviorStock", "actionIntents"],
            ["defineNeed", "defineResource", "defineAction", "behaviorDefinitions", "addNeed", "supplyTarget", "reconcileTarget", "reportNeedDelta", "reconcileNeedLevel",
             "chooseAction", "resolveAction", "setActionMemory", "behaviorStatus", "setupAutonomy", "enrollActor", "setPassage", "setCommitment",
             "reportDirection", "setHelpPolicy", "setHelpConcern", "helpIntent", "respondHelp", "reportReach",
             "advanceAutonomy", "respondAutonomy", "autonomyStatus", "executionStatus", "setExecutor", "respondExecution",
             "interruptActivity", "continueActivity", "reviseHabitat", "knownSite", "setRouteLearning", "routeStatus", "stopJourney", "retireActor",
             "reportHazard", "hazardStatus", "setDiscretionaryPolicy", "discretionaryStatus",
             "setInclination", "recordFamilyExperience", "inclinationStatus",
             "defineRubric", "setCharacter", "reportHome", "characterStatus", "choosePlace", "planPlaces", "knownRelations", "defineLadder", "planCapabilities",
             "setGroupPlan", "offerProject", "reportProject", "groupPlanStatus",
             "defineProcedure", "reportFacility", "reportCapacity", "releaseCapacity", "capacityStatus",
             "openOrder", "transferOrder", "updateOrderEndpoints", "orderStatus", "orderFact", "returnOrder",
             "postShortageOrder", "claimShortageOrder", "releaseShortageOrder", "cancelShortageOrder", "shortageStatus",
             "depositOrder", "reportPickup", "reportPassiveChange", "cancelOperation", "checkpointOperation", "continueOperation", "cancelStep", "permitOffer", "submitOffer", "considerOffer", "withdrawOffer", "authorizeOffer", "offerStatus", "checkCommitmentConflict",
             "reportEntitlement", "withdrawAgreement", "entitlementStatus",
             "borrowAsset", "handoffAsset", "updateAssetReturn", "reportAssetState", "assetStatus",
             "defineSustainedActivity", "reportSustainedActivity", "sustainedActivityStatus",
             "behaviorStatuses", "autonomyStatuses", "tryRespondAutonomy", "tryRespondExecution", "reportActionOutcome", "preemptExecution", "setTargetReplenishment"],
            ["identity"]) { BehaviorVersion = 1, AutonomyVersion = 2, HandoffVersion = 1, CommitmentVersion = 1,
                DirectionVersion = 1, HelpVersion = 1, ExternalHelpVersion = 1, HelpArbitrationVersion = 1, ProgressVersion = 1, HabitatVersion = 1, JourneyStopVersion = 1, RetirementVersion = 2,
                RouteLearningVersion = 1, ProcedureVersion = 1, ReusableCapacityVersion = 1, ExternalOfferVersion = 1,
                OperationEffectsVersion = 1, OperationCancellationVersion = 1, StepAttributionVersion = 1, RejectionDispositionVersion = 1, StepCancellationVersion = 1,
                BatchStatusVersion = 1, SafeResponseVersion = 1,
                StationaryCustodyVersion = 1, PassiveChangeVersion = 1, AgreementVersion = 1, LinkedAgreementVersion = 1, WindowReleaseVersion = 1,
                SustainedActivityVersion = 1, SustainedEventCompactionVersion = 1, ExecutionPreemptionVersion = 1, TargetReplenishmentVersion = 1,
                TargetReconciliationVersion = 1, HabitatCompactionVersion = 2, NeedDeltaVersion = 1, NeedReconciliationVersion = 1, RuntimeLongevityVersion = 1,
                MultiInputBomVersion = 1, ShortageDispatchVersion = 1, TransientHazardsVersion = 1, DiscretionaryIntentsVersion = 1, InclinationVersion = 1, InclinationRolloverVersion = 1, PlaceChoiceVersion = 1, HomeAttachmentVersion = 1, JudgmentVersion = 1, FindingOutVersion = 1, PlaceRelationVersion = 1, PlacePlanVersion = 1, CompanyVersion = 1, CapabilityLadderVersion = 1, GroupPlanVersion = 2, DelayedOutcomeVersion = 1, DeliveryEndpointsVersion = 1, ProcedureProgressVersion = 1, BorrowedAssetsVersion = 1, ActionMemoryVersion = 1 },
        new("memory", ["actorIds", "witnesses"], ["personalMemory"], ["registerActor", "observe", "setMemoryPolicy", "recall", "recallSummaries"]) { MemoryFoldingVersion = 2, MemoryRetentionVersion = 2 },
        new("retrieval", [], ["rankedContext"], ["learn", "teach", "readAccount", "searchContext", "compileContext", "beginContext", "contextStatus", "prepareReply", "resolveReply", "confirmReply", "turnContextStatus", "replaceTurnContext"], ["memory"])
        {
            SourcedDialogueVersion = 1, DomainVersion = 1, PreferenceVersion = 1, TurnContextVersion = 1,
            PracticeScopeVersion = 1, EpisodeRecallVersion = 1, GroupAudienceVersion = 1, RankFusionVersion = 1, LessonLineageVersion = 1, ReportFieldsVersion = 1,
            Domains = ["memory", "persona", "faction", "lore", "world", "location", "relationship", "quest",
                "conversation", "event", "intelligence", "rules", "inventory", "skill"]
        },
        new("witnessReports", ["reportIntents"], ["incidentReports"], ["reportFromMemory"], ["memory"]),
        new("economy", ["accountIds", "openingBalances"], ["accountBalances"], ["openAccount", "transfer", "balance"]),
        new("workday", ["actorIds", "placeIds", "goodIds"], ["workdaySchedule", "workdayStock"],
            ["setupWorkday", "advanceWorkday", "workdayStatus", "controlHaul", "consumeStock", "setWorkRoad", "transferWorkdayStock"], ["economy"])
            { WorkdayVersion = 2, WorkdayCommerceBridgeVersion = 1 },
        new("law", ["incidentReports", "ruleDefinitions"], ["ruleReview"], ["report", "defineRule", "reviewReport", "adjudicate", "appeal", "caseStatus"]) { AdjudicationVersion = 1 },
        ResponseModule("police"), ResponseModule("fire")
    ];

    public static IReadOnlyDictionary<string, CapabilityInfo> Capabilities()
    {
        var map = new SortedDictionary<string, CapabilityInfo>(StringComparer.Ordinal)
        {
            ["br1"] = new(null, 1),
            ["br2"] = new(null, 1),
            ["deltaFeed"] = new(null, 1),
            ["epochCompaction"] = new(null, 1),
            ["forkSession"] = new(null, 1),
            ["hostFrameBatch"] = new(null, 1),
            ["inspector"] = new(null, 1),
            ["locklessCheckpointExport"] = new(null, 1),
            ["providerNegotiation"] = new(null, 1),
        };
        foreach (var spec in Describe())
        {
            foreach (var prop in VersionProperties)
            {
                if (prop.GetValue(spec) is int version)
                {
                    string stem = prop.Name[..^"Version".Length];
                    string cap = char.ToLowerInvariant(stem[0]) + stem[1..];
                    map[cap] = new(spec.Id, version);
                }
            }
        }
        return map;
    }

    private static ModuleSpec ResponseModule(string service) => new(service,
        ["incidentReports", "unitIds", "arrivalReceipts", "outcomeReceipts"], [service + "Dispatch"],
        ["report", "registerUnit", "requestResponse", "dispatchStatus", "arrive", "resolve"]);

    public static HostPlan Check(HostManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        List<SetupProblem> problems = [];
        if (manifest.Version != 1) problems.Add(new("", "unsupportedVersion", "Use manifest version 1."));
        if (manifest.CheckpointEncoding is not (null or "br1" or "br2"))
            problems.Add(new("", "unsupportedCheckpointEncoding", "Omit checkpointEncoding or select br1 or br2."));
        if (manifest.Judgment is not (null or "own" or "exact"))
            problems.Add(new("", "unsupportedJudgment", "Omit judgment or select own or exact."));
        if (manifest.Compaction is { } compaction)
        {
            if (manifest.CheckpointEncoding != "br2" ||
                compaction.RetainObservations is < 0 or > 100_000 ||
                compaction.RetainTransfers is < 0 or > 100_000 ||
                compaction.RetainUses is < 0 or > 100_000)
                problems.Add(new("", "invalidCompaction", "Use checkpointEncoding br2 and retention counts in 0..100000."));
            if (compaction.RetainHabitatChanges is < 0 or > 65_536)
                problems.Add(new("", "invalidCompaction", "Use retainHabitatChanges in 0..65536."));
            if (compaction.RetainNeedDeltas is < 0 or > 65_536)
                problems.Add(new("", "invalidCompaction", "Use retainNeedDeltas in 0..65536."));
            if (compaction.RetainSettledOrders is < 0 or > 4096)
                problems.Add(new("", "invalidCompaction", "Use retainSettledOrders in 0..4096."));
            if (compaction.RetainSettledHazards is < 0 or > 256)
                problems.Add(new("", "invalidCompaction", "Use retainSettledHazards in 0..256."));
            if (compaction.RetainSustainedEvents is < 0 or > 32_768)
                problems.Add(new("", "invalidCompaction", "Use retainSustainedEvents in 0..32768."));
            if (compaction.RetainMarketSignals is < 0 or > 100_000)
                problems.Add(new("", "invalidCompaction", "Use retainMarketSignals in 0..100000."));
            if (compaction.RetainTrades is < 0 or > 100_000)
                problems.Add(new("", "invalidCompaction", "Use retainTrades in 0..100000."));
            if (compaction.RetainCommunityFacts is < 1 or > 100_000)
                problems.Add(new("", "invalidCompaction", "Use retainCommunityFacts in 1..100000."));
        }
        if (!ValidId(manifest.World)) problems.Add(new("", "invalidWorld", "Supply a stable world or save-branch ID."));
        var provides = Names(manifest.Provides, "provides");
        var enabled = Names(manifest.Enable, "enable");
        if (manifest.RetrievalDomains != null)
        {
            Names(manifest.RetrievalDomains, "retrievalDomains");
            if (!enabled.Contains("retrieval")) problems.Add(new("retrieval", "missingModule", "retrievalDomains requires retrieval"));
        }
        var catalog = Describe().ToDictionary(m => m.Id);
        var owners = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var capability in provides) owners.Add(capability, "host");
        foreach (var module in enabled.Where(catalog.ContainsKey).Select(id => catalog[id]))
            foreach (var capability in module.Owns)
                if (!owners.TryAdd(capability, module.Id))
                    problems.Add(new(module.Id, "ownershipConflict", capability));
        if (provides.Contains("shifts") && enabled.Contains("workday"))
            problems.Add(new("workday", "ownershipConflict", "shifts"));
        if (provides.Contains("stock"))
        {
            if (enabled.Contains("workday")) problems.Add(new("workday", "ownershipConflict", "stock"));
            if (enabled.Contains("commerce")) problems.Add(new("commerce", "ownershipConflict", "stock"));
        }
        if (provides.Contains("dispatch"))
        {
            if (enabled.Contains("police")) problems.Add(new("police", "ownershipConflict", "dispatch"));
            if (enabled.Contains("fire")) problems.Add(new("fire", "ownershipConflict", "dispatch"));
        }

        ApplyBindings(manifest.ProviderBindings, catalog, enabled, provides, owners, problems);

        foreach (var id in enabled)
        {
            if (!catalog.TryGetValue(id, out var module))
            {
                problems.Add(new(id, "unknownModule", id));
                continue;
            }
            foreach (var need in module.Requires.Where(p => !owners.ContainsKey(p)))
                problems.Add(new(id, "missingProvider", need));
            foreach (var dependency in module.RequiresModules ?? [])
                if (!enabled.Contains(dependency)) problems.Add(new(id, "missingModule", dependency));
        }

        CheckCapabilities(manifest.RequiresCapabilities, enabled, problems);
        DetectCycles(enabled, catalog, owners, manifest.ProviderBindings, problems);

        return new(problems.Count == 0, problems.Count == 0 ? enabled.ToArray() : [], problems.ToArray(),
            problems.Count == 0 ? owners : new SortedDictionary<string, string>(StringComparer.Ordinal));

        SortedSet<string> Names(string[]? values, string field)
        {
            SortedSet<string> names = new(StringComparer.Ordinal);
            if (values == null) problems.Add(new("", "missingField", field));
            else foreach (var value in values)
                if (!ValidId(value) || !names.Add(value)) problems.Add(new("", "invalidName", field));
            return names;
        }
    }

    private static void ApplyBindings(ProviderBinding[]? bindings, Dictionary<string, ModuleSpec> catalog,
        SortedSet<string> enabled, SortedSet<string> provides, SortedDictionary<string, string> owners, List<SetupProblem> problems)
    {
        if (bindings == null) return;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var b in bindings)
        {
            if (b == null || !ValidId(b.Capability) || !ValidId(b.Provider))
            {
                problems.Add(new("", "invalidProviderBinding", "Supply valid capability and provider IDs."));
                continue;
            }
            if (!seen.Add(b.Capability))
            {
                problems.Add(new(b.Provider, "ownershipConflict", b.Capability));
                continue;
            }
            if (b.DependsOn != null && b.DependsOn.Any(d => !ValidId(d)))
            {
                problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                continue;
            }

            switch (b.Capability)
            {
                case "incidentReports":
                    if (b.Provider == "host")
                    {
                        if (enabled.Contains("witnessReports")) problems.Add(new("witnessReports", "ownershipConflict", "incidentReports"));
                        else owners["incidentReports"] = "host";
                    }
                    else if (b.Provider == "witnessReports")
                    {
                        if (!enabled.Contains("witnessReports")) problems.Add(new("witnessReports", "missingProviderModule", "incidentReports"));
                        else if (!provides.Contains("incidentReports")) owners["incidentReports"] = "witnessReports";
                    }
                    else problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    break;

                case "travel":
                    if (b.Provider == "host") owners["travel"] = "host";
                    else if (b.Provider == "behavior")
                    {
                        if (!enabled.Contains("behavior")) problems.Add(new("behavior", "missingProviderModule", "travel"));
                        else if (provides.Contains("travel")) problems.Add(new("behavior", "ownershipConflict", "travel"));
                        else owners["travel"] = "behavior";
                    }
                    else problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    break;

                case "shifts":
                    if (b.Provider == "host")
                    {
                        if (enabled.Contains("workday")) problems.Add(new("workday", "ownershipConflict", "shifts"));
                        else owners["shifts"] = "host";
                    }
                    else if (b.Provider == "workday")
                    {
                        if (!enabled.Contains("workday")) problems.Add(new("workday", "missingProviderModule", "shifts"));
                        else if (provides.Contains("shifts")) problems.Add(new("workday", "ownershipConflict", "shifts"));
                        else owners["shifts"] = "workday";
                    }
                    else problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    break;

                case "stock":
                    if (b.Provider == "host")
                    {
                        if (enabled.Contains("workday")) problems.Add(new("workday", "ownershipConflict", "stock"));
                        else if (enabled.Contains("commerce")) problems.Add(new("commerce", "ownershipConflict", "stock"));
                        else owners["stock"] = "host";
                    }
                    else if (b.Provider is "workday" or "commerce")
                    {
                        if (!enabled.Contains(b.Provider)) problems.Add(new(b.Provider, "missingProviderModule", "stock"));
                        else if (provides.Contains("stock")) problems.Add(new(b.Provider, "ownershipConflict", "stock"));
                        else owners["stock"] = b.Provider;
                    }
                    else problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    break;

                case "dispatch":
                    if (b.Provider == "host")
                    {
                        if (enabled.Contains("police")) problems.Add(new("police", "ownershipConflict", "dispatch"));
                        else if (enabled.Contains("fire")) problems.Add(new("fire", "ownershipConflict", "dispatch"));
                        else owners["dispatch"] = "host";
                    }
                    else if (b.Provider is "police" or "fire")
                    {
                        if (!enabled.Contains(b.Provider)) problems.Add(new(b.Provider, "missingProviderModule", "dispatch"));
                        else if (provides.Contains("dispatch")) problems.Add(new(b.Provider, "ownershipConflict", "dispatch"));
                        else owners["dispatch"] = b.Provider;
                    }
                    else problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    break;

                default:
                    if (b.Provider == "host")
                    {
                        if (owners.TryGetValue(b.Capability, out string? existingOwner) && existingOwner != "host")
                            problems.Add(new(existingOwner, "ownershipConflict", b.Capability));
                        else owners[b.Capability] = "host";
                    }
                    else if (!catalog.TryGetValue(b.Provider, out var mod) || !mod.Owns.Contains(b.Capability))
                    {
                        problems.Add(new(b.Provider, "invalidProviderBinding", b.Capability));
                    }
                    else if (!enabled.Contains(b.Provider))
                    {
                        problems.Add(new(b.Provider, "missingProviderModule", b.Capability));
                    }
                    else if (!provides.Contains(b.Capability))
                    {
                        owners[b.Capability] = b.Provider;
                    }
                    break;
            }
        }
    }

    private static void CheckCapabilities(Dictionary<string, int>? requirements, SortedSet<string> enabled, List<SetupProblem> problems)
    {
        if (requirements == null) return;
        var available = Capabilities();
        foreach (var (cap, minVersion) in requirements.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!ValidId(cap) || minVersion < 1)
            {
                problems.Add(new("", "invalidCapabilityRequirement", cap ?? ""));
                continue;
            }
            if (!available.TryGetValue(cap, out var info))
            {
                problems.Add(new("", "unsupportedCapability", cap));
                continue;
            }
            if (info.Module != null && !enabled.Contains(info.Module))
            {
                problems.Add(new(info.Module, "missingCapabilityModule", cap));
                continue;
            }
            if (cap == "workdayCommerceBridge" && !enabled.Contains("commerce"))
            {
                problems.Add(new("commerce", "missingCapabilityModule", cap));
                continue;
            }
            if (info.Version < minVersion)
                problems.Add(new(info.Module ?? "", "incompatibleCapabilityVersion", $"{cap}>={minVersion} (have {info.Version})"));
        }
    }

    private static void DetectCycles(SortedSet<string> enabled, Dictionary<string, ModuleSpec> catalog,
        SortedDictionary<string, string> owners, ProviderBinding[]? bindings, List<SetupProblem> problems)
    {
        SortedDictionary<string, SortedSet<string>> edges = new(StringComparer.Ordinal);
        void AddEdge(string from, string to)
        {
            if (!edges.TryGetValue(from, out var adj)) edges[from] = adj = new(StringComparer.Ordinal);
            adj.Add(to);
            edges.TryAdd(to, new(StringComparer.Ordinal));
        }

        foreach (string id in enabled)
        {
            if (!catalog.TryGetValue(id, out var mod)) continue;
            foreach (string dep in mod.RequiresModules ?? []) AddEdge(id, dep);
            foreach (string req in mod.Requires) AddEdge(id, req);
            foreach (string own in mod.Owns)
                if (owners.GetValueOrDefault(own) == id) AddEdge(own, id);
        }
        foreach (var (cap, owner) in owners)
            if (owner != "host" && owner != cap) AddEdge(cap, owner);
        foreach (var b in bindings ?? [])
        {
            if (b == null || !ValidId(b.Capability) || b.DependsOn == null) continue;
            foreach (string dep in b.DependsOn)
                if (ValidId(dep)) AddEdge(b.Capability, dep);
        }

        Dictionary<string, int> state = new(StringComparer.Ordinal);
        List<string> stack = [];
        HashSet<string> reported = new(StringComparer.Ordinal);

        void Dfs(string node)
        {
            state[node] = 1;
            stack.Add(node);
            if (edges.TryGetValue(node, out var next))
            {
                foreach (string target in next)
                {
                    int targetState = state.GetValueOrDefault(target);
                    if (targetState == 0) Dfs(target);
                    else if (targetState == 1)
                    {
                        int idx = stack.IndexOf(target);
                        string cycle = string.Join(" -> ", stack.Skip(idx).Append(target));
                        if (reported.Add(cycle)) problems.Add(new("", "providerCycle", cycle));
                    }
                }
            }
            stack.RemoveAt(stack.Count - 1);
            state[node] = 2;
        }

        foreach (string node in edges.Keys.ToArray())
            if (state.GetValueOrDefault(node) == 0) Dfs(node);
    }

    internal static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256;
    internal static void CheckId(string? value, string name)
    {
        if (!ValidId(value)) throw new ArgumentException("Supply a nonblank ID of up to 256 characters.", name);
    }

    internal static bool ValidSingleLineText(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maxLength &&
        !value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    internal static void CheckSingleLineText(string? value, string name, int maxLength)
    {
        if (!ValidSingleLineText(value, maxLength))
            throw new ArgumentException($"Supply nonblank single-line text without control characters of up to {maxLength} characters.", name);
    }
}
