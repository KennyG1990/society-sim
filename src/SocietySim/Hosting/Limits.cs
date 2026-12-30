namespace SocietySim.Hosting;

/// <summary>How full one limit of a world is. A call that needs another place is refused once Used reaches Allowed.</summary>
/// <param name="Limit">The name that the refused call gives too.</param>
/// <param name="Used">The places taken now. Entries that the engine drops by itself to make room don't count.</param>
/// <param name="Allowed">The number of places.</param>
public sealed record LimitUse(string Limit, long Used, long Allowed)
{
    /// <summary>What the limit is for, such as site or actor. Null for a limit of the whole world.</summary>
    public string? Owner { get; init; }
    /// <summary>The fullest of them, by ID when several are equally full. Null while there is none.</summary>
    public string? OwnerId { get; init; }
    /// <summary>What else the limit is for, such as the skill of an actor.</summary>
    public string? OwnerPart { get; init; }
    /// <summary>The compaction setting that keeps this limit from filling up.</summary>
    public string? Setting { get; init; }
    /// <summary>Whether that setting is on in this session.</summary>
    public bool? SettingOn { get; init; }
}

/// <summary>The limits of every module that is on, always in the same order.</summary>
public sealed record LimitStatus(LimitUse[] Limits);

// A limit is declared once. The check, its message and the overview all use that declaration, so they can't tell different things.
internal sealed record Limit(string Name, int Allowed, string? Owner = null, string? Setting = null, int SettingBelow = 0, bool Bytes = false)
{
    internal bool On(int? retain) => retain < SettingBelow;

    internal LimitUse Use(long used, string? id = null, int? retain = null) => new(Name, used, Allowed)
    {
        Owner = Owner, OwnerId = id, Setting = Setting, SettingOn = Setting == null ? null : On(retain)
    };

    internal LimitUse Fullest(IEnumerable<(string Id, int Used)> owners, int? retain = null)
    {
        (string? Id, int Used) most = (null, 0);
        foreach (var next in owners)
            if (most.Id == null || next.Used > most.Used || next.Used == most.Used && string.CompareOrdinal(next.Id, most.Id) < 0)
                most = next;
        return Use(most.Used, most.Id, retain);
    }

    internal string Reached(string? id = null, int? retain = null, string? part = null, int? allowed = null) =>
        $"The limit '{Name}'{(id == null ? "" : $" of {Owner} '{id}'")}{(part == null ? "" : $" ('{part}')")} is reached: " +
        (Bytes ? $"{Allowed >> 20} MiB." : $"{allowed ?? Allowed}.") +
        (Setting == null || On(retain) ? "" : $" Set compaction.{Setting} below {SettingBelow} to go on.");

    internal void Require(long used, string? id = null, int? retain = null)
    {
        if (used >= Allowed) throw new ArgumentException(Reached(id, retain));
    }
}

public sealed partial class EngineSession
{
    private static readonly Limit AudienceLimit = new("turnAudiences", 256);
    private static readonly Limit SaveLimit = new("saveBytes", MaxCheckpointBytes, Bytes: true);
    private static readonly Limit UnpackedSaveLimit = new("unpackedSaveBytes", DecodedLimit, Bytes: true);
    // The sizes of the last save, or of the file that was opened. A background save sets them while the owner may read them.
    private long saveBytes = -1, unpackedSaveBytes = -1;

    /// <summary>
    /// Lists how full each limit is that a world can reach over time. Reading looks through the lists of the world and changes nothing.
    /// </summary>
    public LimitStatus ReadLimits()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var all = new List<LimitUse>();
        if (behavior != null) all.AddRange(behavior.Limits());
        if (deliberation != null) all.Add(deliberation.ReadingLimit());
        if (social != null) all.Add(social.RuleChanges());
        if (affect != null) all.AddRange(affect.Limits());
        if (skills != null) all.AddRange(skills.Limits());
        if (commerce != null) all.AddRange(commerce.Limits());
        if (command != null) all.AddRange(command.Limits());
        if (diplomacy != null) all.AddRange(diplomacy.Limits());
        if (queues != null) all.AddRange(queues.Limits());
        if (regions != null) all.AddRange(regions.Limits());
        if (sensors != null) all.AddRange(sensors.Limits());
        if (supply != null) all.AddRange(supply.Limits());
        if (active.Contains("retrieval") && Accepts("turn")) all.Add(AudienceLimit.Use(snapshots.Count));
        if (Interlocked.Read(ref saveBytes) is >= 0 and var stored) all.Add(SaveLimit.Use(stored));
        if (Interlocked.Read(ref unpackedSaveBytes) is >= 0 and var unpacked) all.Add(UnpackedSaveLimit.Use(unpacked));
        return new(all.ToArray());
    }
}

internal sealed partial class Behavior
{
    private static readonly Limit SiteLimit = new("sites", MaxSites);
    private static readonly Limit ExitLimit = new("exits", MaxNeighborsPerSite, "site");
    private static readonly Limit TargetLimit = new("attachedTargets", MaxTargetsPerSite, "site");
    private static readonly Limit TagLimit = new("siteTags", MaxSiteTags, "site");
    private static readonly Limit HabitatChangeLimit = new("habitatChanges", MaxHabitatChanges, null, "retainHabitatChanges", MaxHabitatChanges);
    private static readonly Limit ActorLimit = new("actors", 100_000);
    private static readonly Limit NeedLimit = new("needs", 32, "actor");
    private static readonly Limit NeedRuleLimit = new("needDefinitions", MaxRules);
    private static readonly Limit ResourceRuleLimit = new("resourceDefinitions", MaxRules);
    private static readonly Limit ActionRuleLimit = new("actionDefinitions", MaxRules);
    private static readonly Limit NeedDeltaLimit = new("needDeltas", MaxNeedDeltas, null, "retainNeedDeltas", MaxNeedDeltas);
    private static readonly Limit ProcedureLimit = new("procedures", 256);
    private static readonly Limit FacilityReportLimit = new("facilityReports", 8192);
    private static readonly Limit OrderLimit = new("orders", MaxOrders, null, "retainSettledOrders", MaxOrders);
    private static readonly Limit PassiveChangeLimit = new("passiveChanges", 8192, null, "retainSettledOrders", MaxOrders);
    private static readonly Limit DepositChangeLimit = new("depositPassiveChanges", 64, "order");
    private static readonly Limit CheckpointLimit = new("operationCheckpoints", 64, "order");
    private static readonly Limit CapacityReportLimit = new("capacityReports", 4096);
    private static readonly Limit ReleasedCapacityLimit = new("releasedCapacities", MaxReleasedCapacities);
    private static readonly Limit AgreementLimit = new("agreements", MaxAgreements);
    private static readonly Limit EntitlementLimit = new("entitlements", MaxEntitlements);
    private static readonly Limit CommitmentLimit = new("commitments", 32, "actor");
    private static readonly Limit ConcernLimit = new("helpConcerns", 16, "actor");
    private static readonly Limit HazardLimit = new("hazards", MaxHazards, null, "retainSettledHazards", MaxHazards);
    private static readonly Limit SustainedRuleLimit = new("sustainedActivities", MaxSustainedRules);
    private static readonly Limit SustainedEventLimit = new("sustainedEvents", MaxSustainedEvents, null, "retainSustainedEvents", MaxSustainedEvents);
    private static readonly Limit AssetLimit = new("trackedAssets", MaxTrackedAssets);
    private static readonly Limit HeldAssetLimit = new("heldAssets", MaxBorrowedPerHolder, "actor");
    private static readonly Limit InclinationLimit = new("inclinations", MaxInclinationHistory);
    private static readonly Limit InclinationFamilyLimit = new("inclinationFamilies", MaxActorFamilies, "actor");
    private static readonly Limit ExperienceFamilyLimit = new("experiencedFamilies", MaxActorFamilies, "actor");
    private static readonly Limit ExternalObservationLimit = new("externalObservations", MaxFloors);

    internal IEnumerable<LimitUse> Limits()
    {
        yield return NeedRuleLimit.Use(needs.Count);
        yield return ResourceRuleLimit.Use(resources.Count);
        yield return ActionRuleLimit.Use(actions.Count);
        yield return NeedLimit.Fullest(actors.Select(a => (a.Key, a.Value.Levels.Length)));
        yield return NeedDeltaLimit.Use(NeedDeltaRoom.Used, null, RuntimeRetainNeedDeltas) with { Allowed = NeedDeltaRoom.Allowed };
        yield return ActorLimit.Use(minds.Count);
        var open = sites.Keys.Where(id => !retiredSites.Contains(id)).ToArray();
        yield return SiteLimit.Use(open.Length);
        yield return ExitLimit.Fullest(open.Select(id => (id, Map.ExitsInUse(id))));
        yield return TargetLimit.Fullest(open.Select(id => (id, Map.TargetsInUse(id))));
        yield return TagLimit.Fullest(open.Select(id => (id, sites[id].Tags?.Length ?? 0)));
        yield return GroupPlanLimit.Use(groups.Count);
        yield return GroupProjectLimit.Fullest(groups.Select(g => (g.Key, g.Value.Projects?.Length ?? 0)));
        yield return SiteAttributeLimit.Fullest(open.Select(id => (id, sites[id].Attributes?.Count ?? 0)));
        yield return SiteRelationLimit.Fullest(open.Select(id => (id, sites[id].Relations?.Length ?? 0)));
        yield return HabitatChangeLimit.Use(HabitatChangeLimit.On(RuntimeRetainHabitatChanges) ? 0 : changes.Count, null, RuntimeRetainHabitatChanges);
        yield return ProcedureLimit.Use(procedures.Count);
        yield return FacilityReportLimit.Use(reports.Count);
        yield return OrderLimit.Use(OrdersInUse, null, RuntimeRetainSettledOrders);
        yield return PassiveChangeLimit.Use(passiveHistory.Count, null, RuntimeRetainSettledOrders);
        yield return DepositChangeLimit.Fullest(batches.Values.Where(b => b.Deposit != null)
            .Select(b => (b.Order.OrderId, passiveByDeposit.GetValueOrDefault((b.Order.OrderId, b.Deposit!.Revision))?.Count ?? 0)));
        yield return CheckpointLimit.Fullest(batches.Select(b => (b.Key, b.Value.CheckpointHistory?.Length ?? 0)));
        yield return CapacityReportLimit.Use(capacityReports.Count);
        yield return ReleasedCapacityLimit.Use(releasedCapacityClaims.Values.Count(r => !ReleaseCanGo(r)));
        yield return AgreementLimit.Use(agreements.Values.Count(a => !AgreementCanGo(a, out _)));
        yield return EntitlementLimit.Use(EntitlementsInUse);
        yield return CommitmentLimit.Fullest(minds.Select(m => (m.Key, CommitmentsInUse(m.Value))));
        yield return ConcernLimit.Fullest(minds.Select(m => (m.Key, m.Value.HelpConcerns?.Length ?? 0)));
        yield return HazardLimit.Use(HazardsInUse, null, RuntimeRetainSettledHazards);
        yield return SustainedRuleLimit.Use(sustainedRulesByVersion.Count);
        yield return SustainedEventLimit.Use(SustainedEventsInUse, null, RuntimeRetainSustainedEvents);
        yield return AssetLimit.Use(assets.Values.Count(a => !AssetCanGo(a)));
        yield return HeldAssetLimit.Fullest(borrowedByHolder.Select(h => (h.Key, h.Value.Count)));
        yield return InclinationLimit.Use(latestInclinations.Count);
        yield return InclinationFamilyLimit.Fullest(actorInclinationFamilies.Select(a => (a.Key, a.Value.Count)));
        yield return ExperienceFamilyLimit.Fullest(actorExperienceFamilies.Select(a => (a.Key, a.Value.Count)));
        yield return RubricLimits.Use(rubrics.Count);
        yield return LikingLimit.Fullest(characters.Select(c => (c.Key, (c.Value.Start?.Keys ?? Enumerable.Empty<string>()).Union(c.Value.LivedIn?.Keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal).Count())));
        yield return ExternalObservationLimit.Use(floors.Values.Count(f => !(FloorEnd(f) < tick)));
    }
}
