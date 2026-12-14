namespace SocietySim.Hosting;

public sealed record HostManifest(int Version, string World, string[] Provides, string[] Enable)
{
    public string[]? RetrievalDomains { get; init; }
    public string? CheckpointEncoding { get; init; }
}
public sealed record ModuleSpec(string Id, string[] Requires, string[] Owns, string[] Operations, string[]? RequiresModules = null)
{
    public int? SourcedDialogueVersion { get; init; }
    public int? DomainVersion { get; init; }
    public int? PreferenceVersion { get; init; }
    public int? TurnContextVersion { get; init; }
    public int? WorkdayVersion { get; init; }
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
    public int? ExternalOfferVersion { get; init; }
    public int? ProgressVersion { get; init; }
    public int? HabitatVersion { get; init; }
    public int? JourneyStopVersion { get; init; }
    public int? RetirementVersion { get; init; }
    public int? RouteLearningVersion { get; init; }
    public int? ProcedureVersion { get; init; }
    public int? OperationEffectsVersion { get; init; }
    public int? OperationCancellationVersion { get; init; }
    public int? StationaryCustodyVersion { get; init; }
    public int? AgreementVersion { get; init; }
    public int? IdentityVersion { get; init; }
    public int? SocialVersion { get; init; }
    public int? DeceptionVersion { get; init; }
    public int? MandateVersion { get; init; }
    public int? RivalryVersion { get; init; }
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
    public string[]? Domains { get; init; }
}
public sealed record SetupProblem(string Module, string Code, string Detail);
public sealed record HostPlan(bool Ready, string[] Enabled, SetupProblem[] Problems, IReadOnlyDictionary<string, string> Providers);

/// <summary>The manifest describes what the host can supply and what Society Sim should own.</summary>
public static class ModuleCatalog
{
    public static ModuleSpec[] Describe() =>
    [
        new("identity", ["actorIds"], ["actorIdentity"], ["bindActor", "resolveActor"]) { IdentityVersion = 1 },
        new("institutions", [], ["collectiveMandates"], ["govern", "institutionStatus"], ["identity","social","economy"]) { InstitutionVersion = 1, SuccessionVersion = 1, InstructionVersion = 1 },
        new("cooperation", [], ["mutualAid"], ["setCooperation","cooperationStatus"], ["institutions","behavior"]) { CooperationVersion = 1 },
        new("deliberation", [], ["ambitions", "experiments"], ["setAmbition", "suggestAction", "measure", "studyStatus"], ["identity", "behavior"]) { DeliberationVersion = 1, ComparisonVersion = 1, ProjectVersion = 1 },
        new("commerce", [], ["tradeLots", "tradeOrders"], ["trade", "tradeStatus", "previewSettlement", "planWorkshop", "planBusiness", "planProcess"]) { CommerceVersion = 1, SupplierVersion = 1, SettlementVersion = 1, ProcurementVersion = 1, WorkshopVersion = 1, BusinessVersion = 1, ProcessVersion = 1 },
        new("social", [], ["socialBeliefs"], ["recordSocial", "socialStatus", "socialVeracity"], ["identity"]) { SocialVersion = 1, RivalryVersion = 1, MandateVersion = 1, DeceptionVersion = 1 },
        new("behavior", ["opportunities", "actionOutcomes"], ["needLevels", "behaviorStock", "actionIntents"],
            ["defineNeed", "defineResource", "defineAction", "behaviorDefinitions", "addNeed", "supplyTarget",
             "chooseAction", "resolveAction", "behaviorStatus", "setupAutonomy", "enrollActor", "setPassage", "setCommitment",
             "reportDirection","setHelpPolicy","helpIntent","respondHelp","reportReach",
             "advanceAutonomy", "respondAutonomy", "autonomyStatus", "executionStatus", "setExecutor", "respondExecution",
             "interruptActivity","continueActivity","reviseHabitat","knownSite","setRouteLearning","routeStatus","stopJourney","retireActor",
             "defineProcedure","reportFacility","openOrder","transferOrder","orderStatus","orderFact","returnOrder",
             "depositOrder","reportPickup","cancelOperation","permitOffer","submitOffer","considerOffer","withdrawOffer","authorizeOffer","offerStatus"],
            ["identity"]) { BehaviorVersion = 1, AutonomyVersion = 2, HandoffVersion = 1, CommitmentVersion = 1,
                DirectionVersion=1, HelpVersion=1, ExternalHelpVersion=1, ProgressVersion = 1, HabitatVersion = 1, JourneyStopVersion=1, RetirementVersion=1,
                RouteLearningVersion=1, ProcedureVersion=1, ExternalOfferVersion=1,
                OperationEffectsVersion=1, OperationCancellationVersion=1, StationaryCustodyVersion=1, AgreementVersion=1 },
        new("memory", ["actorIds", "witnesses"], ["personalMemory"], ["registerActor", "observe", "recall"]),
        new("retrieval", [], ["rankedContext"], ["learn", "teach", "readAccount", "searchContext", "compileContext", "beginContext", "contextStatus", "prepareReply", "resolveReply", "confirmReply","turnContextStatus","replaceTurnContext"], ["memory"])
        {
            SourcedDialogueVersion = 1, DomainVersion = 1, PreferenceVersion = 1, TurnContextVersion = 1,
            Domains = ["memory", "persona", "faction", "lore", "world", "location", "relationship", "quest",
                "conversation", "event", "intelligence", "rules", "inventory", "skill"]
        },
        new("witnessReports", ["reportIntents"], ["incidentReports"], ["reportFromMemory"], ["memory"]),
        new("economy", ["accountIds", "openingBalances"], ["accountBalances"], ["openAccount", "transfer", "balance"]),
        new("workday", ["actorIds", "placeIds", "goodIds"], ["workdaySchedule", "workdayStock"],
            ["setupWorkday", "advanceWorkday", "workdayStatus", "controlHaul", "consumeStock", "setWorkRoad"], ["economy"])
            { WorkdayVersion = 2 },
        new("law", ["incidentReports", "ruleDefinitions"], ["ruleReview"], ["report", "defineRule", "reviewReport"]),
        ResponseModule("police"), ResponseModule("fire")
    ];

    private static ModuleSpec ResponseModule(string service) => new(service,
        ["incidentReports", "unitIds", "arrivalReceipts", "outcomeReceipts"], [service + "Dispatch"],
        ["report", "registerUnit", "requestResponse", "dispatchStatus", "arrive", "resolve"]);

    public static HostPlan Check(HostManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        List<SetupProblem> problems = [];
        if (manifest.Version != 1) problems.Add(new("", "unsupportedVersion", "Use manifest version 1."));
        if (manifest.CheckpointEncoding is not (null or "br1"))
            problems.Add(new("", "unsupportedCheckpointEncoding", "Omit checkpointEncoding or select br1."));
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

    internal static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256;
    internal static void CheckId(string? value, string name)
    {
        if (!ValidId(value)) throw new ArgumentException("Supply a nonblank ID of up to 256 characters.", name);
    }
}
