using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record DiplomaticTreatyRequest(
    string EventId,
    long Tick,
    string TreatyId,
    string Action,
    string? Relation = null,
    string[]? MemberAffiliations = null,
    bool? AllowTransit = null,
    bool? AllowTrade = null,
    bool? AllowSupport = null,
    bool? AllowSharedAccess = null,
    bool? MutualDefense = null,
    long? NoticeTicks = null,
    long? UntilTick = null,
    string? BreachPolicy = null,
    string? InitiatorId = null,
    string? Reason = null,
    string[]? Tags = null);

public sealed record TreatyBreachRequest(
    string EventId,
    long Tick,
    string BreachId,
    string TreatyId,
    string OffenderId,
    string? VictimId = null,
    int Severity = 50,
    string? EncounterId = null,
    string? EvidenceId = null,
    string? Reason = null);

public sealed record PostureRuleRequest(
    string EventId,
    long Tick,
    string RuleId,
    string Scope,
    string? ScopeId = null,
    int Priority = 100,
    string DefaultPosture = "hold",
    string DisengagePosture = "withdraw",
    int MinCohesion = 30,
    int MaxAttritionBps = 4000,
    int MinMorale = -40,
    int MinSupplyRatioBps = 2500,
    bool HostileContactTrigger = false,
    string[]? RequiredReadinessTags = null,
    string? FallbackSiteId = null,
    bool Active = true,
    long? UntilTick = null,
    string? Reason = null);

public sealed record EncounterSideInput(
    string AffiliationId,
    string Result,
    int AttritionBps = 0,
    int StrainDelta = 0,
    int CohesionDelta = 0,
    int MoraleDelta = 0,
    bool TriageNeeded = false,
    bool Initiator = false,
    string[]? ParticipantActorIds = null,
    string? SideLabel = null);

public sealed record EncounterRecordRequest(
    string EventId,
    long Tick,
    string EncounterId,
    string Category,
    string Outcome,
    EncounterSideInput[] Sides,
    string? SiteId = null,
    string? RegionId = null,
    string[]? WitnessActorIds = null,
    bool AutoDetectBreaches = true,
    string? Reason = null);

public sealed record CohesionAdjustRequest(
    string EventId,
    long Tick,
    string Scope,
    string ScopeId,
    int? CohesionSet = null,
    int? CohesionDelta = null,
    int? MoraleSet = null,
    int? MoraleDelta = null,
    int? StrainSet = null,
    int? StrainDelta = null,
    int? RecoveryRatePerTick = null,
    int? StrainDecayPerTick = null,
    int? MoraleDecayPerTick = null,
    bool? ClearTriage = null,
    string? Reason = null);

public sealed record DiplomacyAdvanceRequest(string EventId, long Tick);

public sealed record DiplomacyTransition(
    long Sequence,
    long Tick,
    string Kind,
    string EntityId,
    string? SecondaryId = null,
    string? SiteId = null,
    string? Detail = null);

public sealed record DiplomacyAdvanceResult(
    bool Applied,
    long Tick,
    int TransitionsCount,
    DiplomacyTransition[] Transitions,
    bool TransitionsPruned = false);

public sealed record PostureEvalQuery(
    string? ActorId = null,
    string? AffiliationId = null,
    string? GroupId = null,
    string? SiteId = null,
    string? RegionId = null,
    long? AsOfTick = null,
    string[]? ReadinessTags = null,
    int? HostileContactCount = null,
    int? SupplyRatioBps = null);

public sealed record PostureEvaluation(
    long AsOfTick,
    string? WinningRuleId,
    string RecommendedPosture,
    bool DisengageTriggered,
    bool TriageRecommended,
    int EffectiveCohesion,
    int EffectiveMorale,
    int EffectiveStrain,
    int LastAttritionBps,
    string[] TriggeredReasons,
    string? FallbackSiteId,
    string[] ActiveTreatyIds);

public sealed record DiplomacyAccessQuery(
    string FromId,
    string ToId,
    string ActionKind,
    long? AsOfTick = null);

public sealed record DiplomacyAccessView(
    long AsOfTick,
    string FromId,
    string ToId,
    string ActionKind,
    bool Allowed,
    string EffectiveRelation,
    string[] GrantingTreatyIds,
    string[] BlockingTreatyIds,
    string Reason);

public sealed record DiplomacyStatusQuery(
    string? ObserverAffiliationId = null,
    string? ObserverActorId = null,
    string? TreatyId = null,
    string? PostureRuleId = null,
    string? EncounterId = null,
    bool IncludeInactive = false,
    bool IncludeHistory = false,
    long? AsOfTick = null);

public sealed record DiplomaticTreatyView(
    string TreatyId,
    string Relation,
    string Status,
    string[] MemberAffiliations,
    bool AllowTransit,
    bool AllowTrade,
    bool AllowSupport,
    bool AllowSharedAccess,
    bool MutualDefense,
    long NoticeTicks,
    long CreatedTick,
    long UpdatedTick,
    string BreachPolicy,
    string[] Tags,
    long? NoticeEndsTick = null,
    long? UntilTick = null,
    long? EndedTick = null,
    string? InitiatorId = null,
    string? Reason = null);

public sealed record TreatyBreachView(
    string BreachId,
    string TreatyId,
    string OffenderId,
    int Severity,
    long Tick,
    string PolicyApplied,
    string? VictimId = null,
    string? EncounterId = null,
    string? EvidenceId = null,
    string? Reason = null);

public sealed record PostureRuleView(
    string RuleId,
    string Scope,
    int Priority,
    string DefaultPosture,
    string DisengagePosture,
    int MinCohesion,
    int MaxAttritionBps,
    int MinMorale,
    int MinSupplyRatioBps,
    bool HostileContactTrigger,
    string[] RequiredReadinessTags,
    bool Active,
    long CreatedTick,
    long UpdatedTick,
    string? ScopeId = null,
    string? FallbackSiteId = null,
    long? UntilTick = null,
    long? EndedTick = null,
    string? Reason = null);

public sealed record EncounterSideView(
    string AffiliationId,
    string Result,
    int AttritionBps,
    int StrainDelta,
    int CohesionDelta,
    int MoraleDelta,
    bool TriageNeeded,
    bool Initiator,
    string[] ParticipantActorIds,
    string? SideLabel = null);

public sealed record EncounterView(
    string EncounterId,
    long Tick,
    string Category,
    string Outcome,
    EncounterSideView[] Sides,
    string[] WitnessActorIds,
    string[] DetectedBreachIds,
    string? SiteId = null,
    string? RegionId = null,
    string? Reason = null);

public sealed record CohesionStateView(
    string Scope,
    string ScopeId,
    int Cohesion,
    int Morale,
    int Strain,
    int LastAttritionBps,
    bool TriagePending,
    int RecoveryRatePerTick,
    int StrainDecayPerTick,
    int MoraleDecayPerTick,
    long LastUpdatedTick)
{
    public long? LastReportedTick { get; init; }
}

public sealed record DiplomacyStatusView(
    long Tick,
    long TransitionSequence,
    long FoldedTreaties,
    long FoldedPostureRules,
    long FoldedEncounters,
    long FoldedBreaches,
    long FoldedCohesionStates,
    long FoldedEvents,
    DiplomaticTreatyView[] Treaties,
    TreatyBreachView[] Breaches,
    PostureRuleView[] PostureRules,
    EncounterView[] Encounters,
    CohesionStateView[] CohesionStates,
    DiplomacyTransition[] RecentTransitions);

internal sealed record DiplomacyEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    DiplomacyAdvanceResult? AdvanceResult = null);

internal sealed record DiplomacyImage(
    int Version,
    long Tick,
    long TransitionSequence,
    long FoldedTreaties,
    long FoldedPostureRules,
    long FoldedEncounters,
    long FoldedBreaches,
    long FoldedCohesionStates,
    long FoldedEvents,
    long FoldedThroughTick,
    DiplomaticTreatyView[] Treaties,
    TreatyBreachView[] Breaches,
    PostureRuleView[] PostureRules,
    EncounterView[] Encounters,
    CohesionStateView[] CohesionStates,
    DiplomacyTransition[] RecentTransitions,
    DiplomacyEventRecord[] Events,
    string StateDigest,
    long? FoldedEncountersThroughTick = null,
    string[]? FoldedWitnessedEncounterIds = null);

internal sealed class DiplomacyWakeTargets
{
    public bool WakeAll { get; set; }
    public HashSet<string> Actors { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Sites { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Affiliations { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Groups { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Regions { get; } = new(StringComparer.Ordinal);
    public bool Any =>
        WakeAll || Actors.Count > 0 || Sites.Count > 0 || Affiliations.Count > 0 ||
        Groups.Count > 0 || Regions.Count > 0;
}

/// <summary>Deterministic host-attested encounter accounting, posture rules, and multi-party diplomacy.</summary>
internal sealed class DiplomacyBook
{
    internal const int CheckpointVersion = 1;
    internal const long MaxTick = 1_000_000_000_000L;
    internal const long MaxFolded = 1_000_000_000_000L;
    internal const int MaxTreaties = 2_048;
    internal const int MaxPostureRules = 2_048;
    private static readonly Limit TreatyLimit = new("treaties", MaxTreaties);
    private static readonly Limit PostureRuleLimit = new("postureRules", MaxPostureRules);
    internal LimitUse[] Limits() =>
    [
        TreatyLimit.Use(treaties.Count - evictableTreaties.Count(t => t.Ended < Tick)),
        PostureRuleLimit.Use(postureRules.Count - evictableRules.Count(r => r.Ended < Tick))
    ];
    internal const int MaxEncounters = 8_192;
    internal const int MaxBreaches = 8_192;
    internal const int MaxCohesionStates = 8_192;
    internal const int MaxEvents = 65_536;
    internal const int MaxTransitionHistory = 1_024;
    internal const int MaxCachedAdvanceTransitions = 4_096;
    internal const int MaxMembers = 32;
    internal const int MaxTags = 16;
    internal const int MaxParticipants = 64;
    internal const int MaxSides = 16;
    internal const int MaxReasonLength = 256;

    private static readonly IComparer<(long Tick, string Id)> TickIdOrder =
        Comparer<(long Tick, string Id)>.Create(static (a, b) =>
        {
            int t = a.Tick.CompareTo(b.Tick);
            return t != 0 ? t : string.CompareOrdinal(a.Id, b.Id);
        });

    private static readonly IComparer<(long Ended, string Id)> EndedIdOrder =
        Comparer<(long Ended, string Id)>.Create(static (a, b) =>
        {
            int t = a.Ended.CompareTo(b.Ended);
            return t != 0 ? t : string.CompareOrdinal(a.Id, b.Id);
        });
    private static readonly IComparer<(string Scope, string ScopeId)> CohesionKeyOrder =
        Comparer<(string Scope, string ScopeId)>.Create(static (a, b) =>
        {
            int s = string.CompareOrdinal(a.Scope, b.Scope);
            return s != 0 ? s : string.CompareOrdinal(a.ScopeId, b.ScopeId);
        });
    private static readonly IComparer<(long Reported, string Scope, string ScopeId)> CohesionEvictOrder =
        Comparer<(long Reported, string Scope, string ScopeId)>.Create(static (a, b) =>
        {
            int t = a.Reported.CompareTo(b.Reported);
            return t != 0 ? t : CohesionKeyOrder.Compare((a.Scope, a.ScopeId), (b.Scope, b.ScopeId));
        });

    private readonly Dictionary<string, DiplomaticTreatyView> treaties = new(StringComparer.Ordinal);
    private readonly SortedSet<string> timedTreaties = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Ended, string Id)> evictableTreaties = new(EndedIdOrder);
    private readonly Dictionary<string, TreatyBreachView> breaches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PostureRuleView> postureRules = new(StringComparer.Ordinal);
    private readonly SortedSet<string> timedRules = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Ended, string Id)> evictableRules = new(EndedIdOrder);
    private readonly Dictionary<string, EncounterView> encounters = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Tick, string Id)> encountersByTick = new(TickIdOrder);
    private readonly HashSet<string> foldedWitnessedEncounterIds = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Tick, string Id)> breachesByTick = new(TickIdOrder);
    private readonly Dictionary<(string Scope, string ScopeId), CohesionStateView> cohesion = new();
    private readonly SortedSet<(string Scope, string ScopeId)> activeCohesion = new(CohesionKeyOrder);
    private readonly SortedSet<(long Reported, string Scope, string ScopeId)>[] evictCohesion =
    [
        new(CohesionEvictOrder),
        new(CohesionEvictOrder),
        new(CohesionEvictOrder)
    ];
    private readonly List<DiplomacyTransition> recentTransitions = [];
    private readonly Dictionary<string, DiplomacyEventRecord> eventLog = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Tick, string Id)> eventsByTick = new(TickIdOrder);
    private readonly SortedSet<(long Tick, string Id)> cachedAdvanceEvents = new(TickIdOrder);

    internal long Tick { get; private set; }
    private long transitionSequence;
    private long foldedTreaties;
    private long foldedPostureRules;
    private long foldedEncounters;
    private long foldedBreaches;
    private long foldedCohesionStates;
    private long foldedEvents;
    private long foldedThroughTick = -1;
    private long foldedEncountersThroughTick = -1;
    private int cachedAdvanceTransitionCount;

    private sealed class UndoLog(DiplomacyBook b)
    {
        public readonly long Tick = b.Tick;
        public readonly long TransitionSequence = b.transitionSequence;
        public readonly long FoldedTreaties = b.foldedTreaties;
        public readonly long FoldedPostureRules = b.foldedPostureRules;
        public readonly long FoldedEncounters = b.foldedEncounters;
        public readonly long FoldedBreaches = b.foldedBreaches;
        public readonly long FoldedCohesionStates = b.foldedCohesionStates;
        public readonly long FoldedEvents = b.foldedEvents;
        public readonly long FoldedThroughTick = b.foldedThroughTick;
        public readonly long FoldedEncountersThroughTick = b.foldedEncountersThroughTick;
        public readonly int CachedAdvanceTransitionCount = b.cachedAdvanceTransitionCount;
        public readonly int InitialRecentCount = b.recentTransitions.Count;
        public List<DiplomacyTransition>? ShiftedInitial;
        public int ShiftedInitialCount;
        public readonly List<Action> Steps = new(4);
    }

    private UndoLog BeginUndo() => new(this);

    private void Rollback(UndoLog undo)
    {
        for (int i = undo.Steps.Count - 1; i >= 0; i--)
            undo.Steps[i]();

        int survivingInitial = undo.InitialRecentCount - undo.ShiftedInitialCount;
        if (recentTransitions.Count > survivingInitial)
            recentTransitions.RemoveRange(survivingInitial, recentTransitions.Count - survivingInitial);
        if (undo.ShiftedInitial is { Count: > 0 } shifted)
            recentTransitions.InsertRange(0, shifted);

        Tick = undo.Tick;
        transitionSequence = undo.TransitionSequence;
        foldedTreaties = undo.FoldedTreaties;
        foldedPostureRules = undo.FoldedPostureRules;
        foldedEncounters = undo.FoldedEncounters;
        foldedBreaches = undo.FoldedBreaches;
        foldedCohesionStates = undo.FoldedCohesionStates;
        foldedEvents = undo.FoldedEvents;
        foldedThroughTick = undo.FoldedThroughTick;
        foldedEncountersThroughTick = undo.FoldedEncountersThroughTick;
        cachedAdvanceTransitionCount = undo.CachedAdvanceTransitionCount;
    }

    internal bool HasEvent(string eventId) => eventLog.ContainsKey(eventId);

    private static void Require(bool cond, string message)
    {
        if (!cond) throw new ArgumentException(message);
    }

    private static bool HasControlChars(string text)
    {
        foreach (char c in text)
            if (c < 0x20 || c == 0x7F)
                return true;
        return false;
    }

    private static string? ValidateOptionalSingleLine(string? value, string field)
    {
        if (value == null) return null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxReasonLength || HasControlChars(value))
            throw new ArgumentException($"Supply a single-line {field} of 1–{MaxReasonLength} characters without control characters.", field);
        return value;
    }

    private static string[] NormalizeDistinctIds(string[]? values, int maxCount, string field)
    {
        if (values == null || values.Length == 0) return [];
        Require(values.Length <= maxCount, $"At most {maxCount} entries allowed in {field}.");
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string v in values)
        {
            ModuleCatalog.CheckId(v, field);
            Require(set.Add(v), $"Duplicate entry in {field}.");
        }
        return set.Order(StringComparer.Ordinal).ToArray();
    }

    private static string CanonicalScopeKey(string scope, string? scopeId) =>
        scope == "global" ? "" : scopeId!;

    private static void ValidateScopeAndId(string scope, string? scopeId, ActorIdentities ids, bool allowGlobal)
    {
        if (scope == "global")
        {
            Require(allowGlobal && scopeId == null, "Global scope must omit scopeId.");
            return;
        }
        Require(scope is "affiliation" or "actor" or "group" or "site" or "region",
            "Scope must be global, affiliation, actor, group, site, or region.");
        Require(scopeId != null, $"Scope '{scope}' requires a scopeId.");
        ModuleCatalog.CheckId(scopeId, "scopeId");
        if (scope == "actor" && !ids.Known(scopeId!))
            throw new ArgumentException($"Unknown actor '{scopeId}'.");
    }

    private static bool ValidRelation(string r) =>
        r is "neutral" or "truce" or "pact" or "allied" or "hostile" or "embargoed";

    private static bool ValidBreachPolicy(string p) =>
        p is "recordOnly" or "suspend" or "terminateToHostile";

    private static bool ValidPosture(string p) =>
        p is "hold" or "advance" or "withdraw" or "escort" or "preserve" or "patrol" or "standby" or "shelter" or "evade" or "alert" or "triage";

    private static int ScopeRank(string scope) => scope switch
    {
        "actor" => 5,
        "group" => 4,
        "site" => 3,
        "region" => 2,
        "affiliation" => 1,
        "global" => 0,
        _ => -1
    };

    private static int RelationSeverityRank(string relation) => relation switch
    {
        "hostile" => 6,
        "embargoed" => 5,
        "allied" => 4,
        "pact" => 3,
        "truce" => 2,
        "neutral" => 1,
        _ => 0
    };

    private static (bool Transit, bool Trade, bool Support, bool SharedAccess, bool MutualDefense) DefaultFlagsFor(string relation) =>
        relation switch
        {
            "neutral" => (true, true, false, false, false),
            "truce" => (true, false, false, false, false),
            "pact" => (true, true, false, true, false),
            "allied" => (true, true, true, true, true),
            "embargoed" => (false, false, false, false, false),
            "hostile" => (false, false, false, false, false),
            _ => throw new ArgumentException($"Unknown diplomatic relation '{relation}'.")
        };

    private static bool IsTreatyEnded(DiplomaticTreatyView t) =>
        t.Status is "terminated" or "expired" or "broken";

    private static bool IsTreatyInForceAt(DiplomaticTreatyView t, long tick) =>
        t.Status is "active" or "notice" &&
        (t.UntilTick == null || tick < t.UntilTick.Value) &&
        (t.Status != "notice" || t.NoticeEndsTick == null || tick < t.NoticeEndsTick.Value);

    private static bool IsTreatyNotEndedAt(DiplomaticTreatyView t, long tick) =>
        t.Status is "active" or "notice" or "suspended" &&
        (t.UntilTick == null || tick < t.UntilTick.Value) &&
        (t.Status != "notice" || t.NoticeEndsTick == null || tick < t.NoticeEndsTick.Value);

    private static DiplomaticTreatyView ProjectTreatyAt(DiplomaticTreatyView t, long asOf)
    {
        if (IsTreatyEnded(t)) return t;
        long? expTick = t.UntilTick is long ut && asOf >= ut ? ut : null;
        long? notTick = t.Status == "notice" && t.NoticeEndsTick is long nt && asOf >= nt ? nt : null;
        if (expTick == null && notTick == null) return t;
        if (notTick is long ntVal && (expTick == null || ntVal < expTick.Value))
        {
            return t with
            {
                Status = "terminated",
                UpdatedTick = ntVal,
                NoticeEndsTick = null,
                EndedTick = ntVal
            };
        }
        return t with
        {
            Status = "expired",
            UpdatedTick = expTick!.Value,
            NoticeEndsTick = null,
            EndedTick = expTick.Value
        };
    }

    private static PostureRuleView ProjectRuleAt(PostureRuleView r, long asOf) =>
        r.Active && r.UntilTick is long rut && asOf >= rut
            ? r with { Active = false, UpdatedTick = rut, EndedTick = rut }
            : r;

    private static bool IsRuleActiveAt(PostureRuleView r, long tick) =>
        r.Active && (r.UntilTick == null || tick < r.UntilTick.Value);

    private static string RequestHash(object payload) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, EngineSession.Json))).ToLowerInvariant();

    private void ValidateClock(long tick)
    {
        Require(tick >= Tick && tick <= MaxTick, "Supply a nondecreasing tick within valid bounds.");
    }

    private bool CheckReplay(string eventId, string kind, string requestHash, out DiplomacyEventRecord? prior)
    {
        if (!eventLog.TryGetValue(eventId, out prior)) return false;
        if (prior.Kind != kind || prior.RequestHash != requestHash)
            throw new ArgumentException($"Conflicting reuse of eventId '{eventId}'.");
        return true;
    }

    private static bool IsTimedTreaty(DiplomaticTreatyView t) =>
        !IsTreatyEnded(t) && (t.UntilTick != null || (t.Status == "notice" && t.NoticeEndsTick != null));

    private static bool IsTimedRule(PostureRuleView r) =>
        r.Active && r.UntilTick != null;

    private static bool HasActiveCohesionDelta(CohesionStateView s) =>
        (s.Cohesion < 100 && s.RecoveryRatePerTick > 0) ||
        (s.Strain > 0 && s.StrainDecayPerTick > 0) ||
        (s.Morale != 0 && s.MoraleDecayPerTick > 0);

    private void IndexTreaty(DiplomaticTreatyView t, bool add)
    {
        if (IsTimedTreaty(t))
        {
            if (add) timedTreaties.Add(t.TreatyId);
            else timedTreaties.Remove(t.TreatyId);
        }
        if (IsTreatyEnded(t))
        {
            var ev = (t.UpdatedTick, t.TreatyId);
            if (add) evictableTreaties.Add(ev);
            else evictableTreaties.Remove(ev);
        }
    }

    private void ApplyTreatyDirect(DiplomaticTreatyView t)
    {
        if (treaties.TryGetValue(t.TreatyId, out var old))
            IndexTreaty(old, add: false);
        treaties[t.TreatyId] = t;
        IndexTreaty(t, add: true);
    }

    private void RemoveTreatyDirect(string id)
    {
        if (treaties.Remove(id, out var old))
            IndexTreaty(old, add: false);
    }

    private void SetTreaty(DiplomaticTreatyView t, UndoLog undo)
    {
        bool hadOld = treaties.TryGetValue(t.TreatyId, out var old);
        undo.Steps.Add(hadOld ? () => ApplyTreatyDirect(old!) : () => RemoveTreatyDirect(t.TreatyId));
        ApplyTreatyDirect(t);
    }

    private void RemoveTreaty(string id, UndoLog undo)
    {
        if (!treaties.Remove(id, out var old)) return;
        IndexTreaty(old, add: false);
        undo.Steps.Add(() => ApplyTreatyDirect(old));
    }

    private void IndexRule(PostureRuleView r, bool add)
    {
        if (IsTimedRule(r))
        {
            if (add) timedRules.Add(r.RuleId);
            else timedRules.Remove(r.RuleId);
        }
        if (!r.Active)
        {
            var ev = (r.UpdatedTick, r.RuleId);
            if (add) evictableRules.Add(ev);
            else evictableRules.Remove(ev);
        }
    }

    private void ApplyRuleDirect(PostureRuleView r)
    {
        if (postureRules.TryGetValue(r.RuleId, out var old))
            IndexRule(old, add: false);
        postureRules[r.RuleId] = r;
        IndexRule(r, add: true);
    }

    private void RemoveRuleDirect(string id)
    {
        if (postureRules.Remove(id, out var old))
            IndexRule(old, add: false);
    }

    private void SetRule(PostureRuleView r, UndoLog undo)
    {
        bool hadOld = postureRules.TryGetValue(r.RuleId, out var old);
        undo.Steps.Add(hadOld ? () => ApplyRuleDirect(old!) : () => RemoveRuleDirect(r.RuleId));
        ApplyRuleDirect(r);
    }

    private void RemoveRule(string id, UndoLog undo)
    {
        if (!postureRules.Remove(id, out var old)) return;
        IndexRule(old, add: false);
        undo.Steps.Add(() => ApplyRuleDirect(old));
    }

    private static long ReportedTickOf(CohesionStateView s) => s.LastReportedTick ?? s.LastUpdatedTick;

    private static int CohesionEvictTier(CohesionStateView s) =>
        s.Cohesion == 100 && s.Morale == 0 && s.Strain == 0 && !s.TriagePending
            ? (s.LastAttritionBps == 0 ? 0 : 1)
            : 2;

    private void IndexCohesion(CohesionStateView c, bool add)
    {
        var k = (c.Scope, c.ScopeId);
        if (HasActiveCohesionDelta(c))
        {
            if (add) activeCohesion.Add(k);
            else activeCohesion.Remove(k);
        }
        var ev = (ReportedTickOf(c), c.Scope, c.ScopeId);
        var bucket = evictCohesion[CohesionEvictTier(c)];
        if (add) bucket.Add(ev);
        else bucket.Remove(ev);
    }

    private void ApplyCohesionDirect(CohesionStateView c)
    {
        var k = (c.Scope, c.ScopeId);
        if (cohesion.TryGetValue(k, out var old))
            IndexCohesion(old, add: false);
        cohesion[k] = c;
        IndexCohesion(c, add: true);
    }

    private void RemoveCohesionDirect((string Scope, string ScopeId) k)
    {
        if (cohesion.Remove(k, out var old))
            IndexCohesion(old, add: false);
    }

    private void SetCohesion(CohesionStateView c, UndoLog undo)
    {
        var k = (c.Scope, c.ScopeId);
        bool hadOld = cohesion.TryGetValue(k, out var old);
        undo.Steps.Add(hadOld ? () => ApplyCohesionDirect(old!) : () => RemoveCohesionDirect(k));
        ApplyCohesionDirect(c);
    }

    private void RemoveCohesion((string Scope, string ScopeId) k, UndoLog undo)
    {
        if (!cohesion.Remove(k, out var old)) return;
        IndexCohesion(old, add: false);
        undo.Steps.Add(() => ApplyCohesionDirect(old));
    }

    private void ApplyBreachDirect(TreatyBreachView b)
    {
        if (breaches.TryGetValue(b.BreachId, out var old))
            breachesByTick.Remove((old.Tick, old.BreachId));
        breaches[b.BreachId] = b;
        breachesByTick.Add((b.Tick, b.BreachId));
    }

    private void RemoveBreachDirect(string id)
    {
        if (breaches.Remove(id, out var old))
            breachesByTick.Remove((old.Tick, old.BreachId));
    }

    private void SetBreach(TreatyBreachView b, UndoLog undo)
    {
        bool hadOld = breaches.TryGetValue(b.BreachId, out var old);
        undo.Steps.Add(hadOld ? () => ApplyBreachDirect(old!) : () => RemoveBreachDirect(b.BreachId));
        ApplyBreachDirect(b);
    }

    private void RemoveBreach(string id, UndoLog undo)
    {
        if (!breaches.Remove(id, out var old)) return;
        breachesByTick.Remove((old.Tick, old.BreachId));
        undo.Steps.Add(() => ApplyBreachDirect(old));
    }

    private void ApplyEncounterDirect(EncounterView e)
    {
        if (encounters.TryGetValue(e.EncounterId, out var old))
            encountersByTick.Remove((old.Tick, old.EncounterId));
        encounters[e.EncounterId] = e;
        encountersByTick.Add((e.Tick, e.EncounterId));
    }

    private void RemoveEncounterDirect(string id)
    {
        if (encounters.Remove(id, out var old))
            encountersByTick.Remove((old.Tick, old.EncounterId));
    }

    private void SetEncounter(EncounterView e, UndoLog undo)
    {
        bool hadOld = encounters.TryGetValue(e.EncounterId, out var old);
        undo.Steps.Add(hadOld ? () => ApplyEncounterDirect(old!) : () => RemoveEncounterDirect(e.EncounterId));
        ApplyEncounterDirect(e);
    }

    private void RemoveEncounter(string id, UndoLog undo)
    {
        if (!encounters.Remove(id, out var old)) return;
        encountersByTick.Remove((old.Tick, old.EncounterId));
        undo.Steps.Add(() => ApplyEncounterDirect(old));
    }

    private void ApplyEventDirect(DiplomacyEventRecord ev)
    {
        if (eventLog.TryGetValue(ev.EventId, out var old))
        {
            eventsByTick.Remove((old.Tick, old.EventId));
            if (old.AdvanceResult?.Transitions is { Length: > 0 })
                cachedAdvanceEvents.Remove((old.Tick, old.EventId));
        }
        eventLog[ev.EventId] = ev;
        eventsByTick.Add((ev.Tick, ev.EventId));
        if (ev.AdvanceResult?.Transitions is { Length: > 0 })
            cachedAdvanceEvents.Add((ev.Tick, ev.EventId));
    }

    private void RemoveEventDirect(string id)
    {
        if (eventLog.Remove(id, out var old))
        {
            eventsByTick.Remove((old.Tick, old.EventId));
            if (old.AdvanceResult?.Transitions is { Length: > 0 })
                cachedAdvanceEvents.Remove((old.Tick, old.EventId));
        }
    }

    private void EnsureEventCapacity(long tick, UndoLog undo)
    {
        if (eventLog.Count < MaxEvents) return;
        if (eventsByTick.Count > 0 && eventsByTick.Min is var candidate && candidate.Tick < tick)
        {
            Require(foldedEvents < MaxFolded, "Folded diplomacy event counter exceeded bounds.");
            eventsByTick.Remove(candidate);
            if (eventLog.Remove(candidate.Id, out var removed))
            {
                if (removed.AdvanceResult?.Transitions is { Length: > 0 } cached)
                {
                    cachedAdvanceTransitionCount -= cached.Length;
                    cachedAdvanceEvents.Remove(candidate);
                }
                undo.Steps.Add(() => ApplyEventDirect(removed));
            }
            foldedEvents++;
            if (candidate.Tick > foldedThroughTick) foldedThroughTick = candidate.Tick;
            return;
        }
        throw new InvalidOperationException("Diplomacy event capacity reached on the current tick.");
    }

    private void RecordEvent(string eventId, long tick, string kind, string hash, UndoLog undo, DiplomacyAdvanceResult? advance = null)
    {
        var rec = new DiplomacyEventRecord(eventId, tick, kind, hash, advance);
        ApplyEventDirect(rec);
        undo.Steps.Add(() => RemoveEventDirect(eventId));
        if (advance?.Transitions is { Length: > 0 } arr)
        {
            cachedAdvanceTransitionCount += arr.Length;
            PruneAdvanceCache(undo);
        }
    }

    private void PruneAdvanceCache(UndoLog undo)
    {
        while (cachedAdvanceTransitionCount > MaxCachedAdvanceTransitions && cachedAdvanceEvents.Count > 0)
        {
            var oldest = cachedAdvanceEvents.Min;
            if (eventLog.TryGetValue(oldest.Id, out var ev) && ev.AdvanceResult is { } ar)
            {
                var prevEv = ev;
                cachedAdvanceTransitionCount -= ar.Transitions.Length;
                var updated = ev with { AdvanceResult = ar with { Transitions = [], TransitionsPruned = true } };
                ApplyEventDirect(updated);
                undo.Steps.Add(() => ApplyEventDirect(prevEv));
            }
            else
            {
                cachedAdvanceEvents.Remove(oldest);
            }
        }
    }

    private void RecordTransition(
        long tick,
        string kind,
        string entityId,
        string? secondaryId,
        string? siteId,
        string? detail,
        List<DiplomacyTransition> emitted,
        UndoLog undo)
    {
        transitionSequence = checked(transitionSequence + 1);
        var tr = new DiplomacyTransition(transitionSequence, tick, kind, entityId, secondaryId, siteId, detail);
        emitted.Add(tr);
        recentTransitions.Add(tr);
        if (recentTransitions.Count > MaxTransitionHistory)
        {
            var popped = recentTransitions[0];
            recentTransitions.RemoveAt(0);
            if (undo.ShiftedInitialCount < undo.InitialRecentCount)
            {
                (undo.ShiftedInitial ??= []).Add(popped);
                undo.ShiftedInitialCount++;
            }
        }
    }

    private static (int Cohesion, int Morale, int Strain) ProjectCohesionAt(CohesionStateView s, long targetTick)
    {
        if (targetTick <= s.LastUpdatedTick) return (s.Cohesion, s.Morale, s.Strain);
        long dt = targetTick - s.LastUpdatedTick;
        int nextCohesion = s.Cohesion >= 100 || s.RecoveryRatePerTick == 0
            ? s.Cohesion
            : (int)Int128.Min((Int128)100, (Int128)s.Cohesion + (Int128)dt * s.RecoveryRatePerTick);
        int nextStrain = s.Strain <= 0 || s.StrainDecayPerTick == 0
            ? s.Strain
            : (int)Int128.Max((Int128)0, (Int128)s.Strain - (Int128)dt * s.StrainDecayPerTick);
        int nextMorale = s.Morale;
        if (s.MoraleDecayPerTick > 0)
        {
            if (s.Morale > 0)
                nextMorale = (int)Int128.Max((Int128)0, (Int128)s.Morale - (Int128)dt * s.MoraleDecayPerTick);
            else if (s.Morale < 0)
                nextMorale = (int)Int128.Min((Int128)0, (Int128)s.Morale + (Int128)dt * s.MoraleDecayPerTick);
        }
        return (nextCohesion, nextMorale, nextStrain);
    }

    private static (CohesionStateView View, bool Changed) ProjectCohesionViewAt(CohesionStateView s, long targetTick)
    {
        if (targetTick <= s.LastUpdatedTick) return (s, false);
        long dtC = s.Cohesion >= 100 || s.RecoveryRatePerTick <= 0
            ? 0L
            : (100L - s.Cohesion + s.RecoveryRatePerTick - 1) / s.RecoveryRatePerTick;
        long dtSt = s.Strain <= 0 || s.StrainDecayPerTick <= 0
            ? 0L
            : (s.Strain + s.StrainDecayPerTick - 1) / s.StrainDecayPerTick;
        long dtM = s.Morale == 0 || s.MoraleDecayPerTick <= 0
            ? 0L
            : (Math.Abs(s.Morale) + s.MoraleDecayPerTick - 1) / s.MoraleDecayPerTick;
        long maxDt = Math.Max(dtC, Math.Max(dtSt, dtM));
        if (maxDt == 0) return (s, false);
        var (c, m, st) = ProjectCohesionAt(s, targetTick);
        long lastChangeTick = s.LastUpdatedTick <= targetTick - maxDt
            ? s.LastUpdatedTick + maxDt
            : targetTick;
        long reported = ReportedTickOf(s);
        return (s with
        {
            Cohesion = c,
            Morale = m,
            Strain = st,
            LastUpdatedTick = lastChangeTick,
            LastReportedTick = lastChangeTick > reported ? reported : null
        }, true);
    }

    private static DiplomaticTreatyView CloneTreaty(DiplomaticTreatyView t) =>
        t with { MemberAffiliations = [.. t.MemberAffiliations], Tags = [.. t.Tags] };

    private static PostureRuleView CloneRule(PostureRuleView r) =>
        r with { RequiredReadinessTags = [.. r.RequiredReadinessTags] };

    private static EncounterView CloneEncounter(EncounterView e) =>
        e with
        {
            Sides = e.Sides.Select(s => s with { ParticipantActorIds = [.. s.ParticipantActorIds] }).ToArray(),
            WitnessActorIds = [.. e.WitnessActorIds],
            DetectedBreachIds = [.. e.DetectedBreachIds]
        };
    private static bool IsRecoveredBaseline(int cohesionVal, int morale, int strain, bool triagePending) =>
        cohesionVal == 100 && morale == 0 && strain == 0 && !triagePending;

    private static bool WorseCohesion(
        CohesionStateView cand, int cc, int cm, int cs,
        CohesionStateView best, int bc, int bm, int bs)
    {
        if (cc != bc) return cc < bc;
        if (cand.TriagePending != best.TriagePending) return cand.TriagePending;
        if (cand.LastAttritionBps != best.LastAttritionBps) return cand.LastAttritionBps > best.LastAttritionBps;
        if (cm != bm) return cm < bm;
        if (cs != bs) return cs > bs;
        return string.CompareOrdinal(cand.ScopeId, best.ScopeId) < 0;
    }

    private static void AddAllAffiliations(IEnumerable<string> affs, DiplomacyWakeTargets wake)
    {
        foreach (string aff in affs)
            wake.Affiliations.Add(aff);
    }

    private static void AddScopeWake(string scope, string? scopeId, DiplomacyWakeTargets wake)
    {
        switch (scope)
        {
            case "global": wake.WakeAll = true; break;
            case "actor": if (scopeId != null) wake.Actors.Add(scopeId); break;
            case "site": if (scopeId != null) wake.Sites.Add(scopeId); break;
            case "affiliation": if (scopeId != null) wake.Affiliations.Add(scopeId); break;
            case "group": if (scopeId != null) wake.Groups.Add(scopeId); break;
            case "region": if (scopeId != null) wake.Regions.Add(scopeId); break;
        }
    }

    private bool TryFindEvictableTreatyBefore(long tick, out string treatyId)
    {
        if (evictableTreaties.Count > 0 && evictableTreaties.Min is var min && min.Ended < tick)
        {
            treatyId = min.Id;
            return true;
        }
        treatyId = "";
        return false;
    }

    private void EvictOneTreatyBefore(long tick, UndoLog undo)
    {
        if (!TryFindEvictableTreatyBefore(tick, out string id))
            throw new InvalidOperationException(TreatyLimit.Reached());
        Require(foldedTreaties < MaxFolded, "Folded treaty counter exceeded bounds.");
        RemoveTreaty(id, undo);
        foldedTreaties++;
    }

    private bool TryFindEvictableRuleBefore(long tick, out string ruleId)
    {
        if (evictableRules.Count > 0 && evictableRules.Min is var min && min.Ended < tick)
        {
            ruleId = min.Id;
            return true;
        }
        ruleId = "";
        return false;
    }

    private void EvictOneRuleBefore(long tick, UndoLog undo)
    {
        if (!TryFindEvictableRuleBefore(tick, out string id))
            throw new InvalidOperationException(PostureRuleLimit.Reached());
        Require(foldedPostureRules < MaxFolded, "Folded posture rule counter exceeded bounds.");
        RemoveRule(id, undo);
        foldedPostureRules++;
    }

    private bool CanEvictEncounterBefore(long tick) =>
        encountersByTick.Count > 0 && encountersByTick.Min.Tick < tick;

    private void EvictOneEncounterBefore(long tick, UndoLog undo)
    {
        if (!CanEvictEncounterBefore(tick))
            throw new InvalidOperationException("Maximum encounter capacity reached on the current tick.");
        Require(foldedEncounters < MaxFolded, "Folded encounter counter exceeded bounds.");
        var oldest = encountersByTick.Min;
        if (encounters.TryGetValue(oldest.Id, out var oldestView) &&
            oldestView.WitnessActorIds.Length > 0 &&
            foldedWitnessedEncounterIds.Add(oldest.Id))
        {
            undo.Steps.Add(() => foldedWitnessedEncounterIds.Remove(oldest.Id));
        }
        if (oldest.Tick > foldedEncountersThroughTick) foldedEncountersThroughTick = oldest.Tick;
        RemoveEncounter(oldest.Id, undo);
        foldedEncounters++;
    }

    private bool CanEvictBreachBefore(long tick) =>
        breachesByTick.Count > 0 && breachesByTick.Min.Tick < tick;

    private void EvictOneBreachBefore(long tick, UndoLog undo)
    {
        if (!CanEvictBreachBefore(tick))
            throw new InvalidOperationException("Maximum breach record capacity reached on the current tick.");
        Require(foldedBreaches < MaxFolded, "Folded breach counter exceeded bounds.");
        var oldest = breachesByTick.Min;
        RemoveBreach(oldest.Id, undo);
        foldedBreaches++;
    }

    private void EnsureCohesionRoomFor(
        int newSlots,
        long tick,
        UndoLog undo,
        HashSet<(string Scope, string ScopeId)>? protectedKeys = null)
    {
        if (cohesion.Count + newSlots <= MaxCohesionStates) return;
        int needed = cohesion.Count + newSlots - MaxCohesionStates;
        Require(foldedCohesionStates <= MaxFolded - needed, "Folded cohesion counter exceeded bounds.");
        var toEvict = new List<(string Scope, string ScopeId)>(needed);
        for (int tier = 0; tier < evictCohesion.Length && toEvict.Count < needed; tier++)
        {
            foreach (var cand in evictCohesion[tier])
            {
                if (cand.Reported >= tick) break;
                var k = (cand.Scope, cand.ScopeId);
                if (protectedKeys != null && protectedKeys.Contains(k)) continue;
                toEvict.Add(k);
                if (toEvict.Count == needed) break;
            }
        }
        if (toEvict.Count < needed)
            throw new InvalidOperationException("Maximum active cohesion state capacity reached.");
        foreach (var k in toEvict)
        {
            RemoveCohesion(k, undo);
            foldedCohesionStates++;
        }
    }

    private List<DiplomacyTransition> AdvanceTo(
        long targetTick,
        bool computeWakeups,
        DiplomacyWakeTargets wake,
        UndoLog undo)
    {
        var emitted = new List<DiplomacyTransition>();
        if (targetTick <= Tick) return emitted;

        // Collect all exact treaty and rule deadlines in (Tick, targetTick] cleanly before mutating.
        var deadlines = new SortedSet<long>();
        foreach (string tid in timedTreaties)
        {
            var t = treaties[tid];
            if (t.Status == "notice" && t.NoticeEndsTick is long nt && nt > Tick && nt <= targetTick)
                deadlines.Add(nt);
            if (t.Status is "active" or "notice" or "suspended" && t.UntilTick is long ut && ut > Tick && ut <= targetTick)
                deadlines.Add(ut);
        }
        foreach (string rid in timedRules)
        {
            var r = postureRules[rid];
            if (r.Active && r.UntilTick is long rut && rut > Tick && rut <= targetTick)
                deadlines.Add(rut);
        }

        void StepPoint(long stepTick)
        {
            if (timedTreaties.Count > 0)
            {
                foreach (string tid in timedTreaties.ToArray())
                {
                    var t = treaties[tid];
                    if (IsTreatyEnded(t)) continue;
                    bool expired = t.UntilTick is long ut && stepTick >= ut;
                    bool noticedOut = !expired && t.Status == "notice" && t.NoticeEndsTick is long nt && stepTick >= nt;
                    if (!expired && !noticedOut) continue;

                    string nextStatus = expired ? "expired" : "terminated";
                    string trKind = expired ? "treatyExpired" : "treatyTerminated";
                    SetTreaty(t with
                    {
                        Status = nextStatus,
                        UpdatedTick = stepTick,
                        NoticeEndsTick = null,
                        EndedTick = stepTick
                    }, undo);
                    RecordTransition(stepTick, trKind, tid, t.Relation, null, nextStatus, emitted, undo);
                    if (computeWakeups) AddAllAffiliations(t.MemberAffiliations, wake);
                }
            }

            if (timedRules.Count > 0)
            {
                foreach (string rid in timedRules.ToArray())
                {
                    var r = postureRules[rid];
                    if (!r.Active || r.UntilTick is not long rut || stepTick < rut) continue;
                    SetRule(r with { Active = false, UpdatedTick = stepTick, EndedTick = stepTick }, undo);
                    RecordTransition(stepTick, "postureRuleExpired", rid, r.ScopeId, r.Scope == "site" ? r.ScopeId : null, r.DefaultPosture, emitted, undo);
                    if (computeWakeups) AddScopeWake(r.Scope, r.ScopeId, wake);
                }
            }
        }

        foreach (long d in deadlines)
            StepPoint(d);

        // Project tracked active cohesion scopes using exact closed-form last-change tick (piecewise invariant).
        // Passive recovery never wakes actors on intermediate ticks (no decision dependency and step-size invariant).
        if (activeCohesion.Count > 0)
        {
            foreach (var k in activeCohesion.ToArray())
            {
                var (nextView, changed) = ProjectCohesionViewAt(cohesion[k], targetTick);
                if (!changed) continue;
                SetCohesion(nextView, undo);
            }
        }

        Tick = targetTick;
        return emitted;
    }

    private static string ShortShaHex(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant()[..24];

    private string ResolveSyntheticId(string prefix, string[] parts, Func<string, bool> exists)
    {
        string raw = $"{prefix}/{string.Join("/", parts.Select(p => $"{p.Length}:{p}"))}";
        string candidate = raw.Length <= MaxReasonLength ? raw : $"{prefix}/h/{ShortShaHex(raw)}";
        if (!exists(candidate)) return candidate;
        for (int n = 1; ; n++)
        {
            string suffix = $"#{n}";
            string next = raw.Length + suffix.Length <= MaxReasonLength
                ? raw + suffix
                : $"{prefix}/h/{ShortShaHex(raw + suffix)}";
            if (!exists(next)) return next;
        }
    }

    private bool HasActiveHostilePair(string affA, string affB)
    {
        foreach (var t in treaties.Values)
        {
            if (t.Relation == "hostile" && (t.Status is "active" or "notice") &&
                Array.BinarySearch(t.MemberAffiliations, affA, StringComparer.Ordinal) >= 0 &&
                Array.BinarySearch(t.MemberAffiliations, affB, StringComparer.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    private void ApplyBreachConsequences(
        long tick,
        TreatyBreachView breach,
        DiplomaticTreatyView treaty,
        bool computeWakeups,
        List<DiplomacyTransition> transitions,
        DiplomacyWakeTargets wake,
        UndoLog undo)
    {
        SetBreach(breach, undo);
        RecordTransition(tick, "treatyBreached", treaty.TreatyId, breach.OffenderId, null, breach.BreachId, transitions, undo);
        if (computeWakeups) AddAllAffiliations(treaty.MemberAffiliations, wake);

        if (treaty.BreachPolicy == "suspend" && treaty.Status is "active" or "notice")
        {
            SetTreaty(treaty with { Status = "suspended", UpdatedTick = tick, NoticeEndsTick = null }, undo);
            RecordTransition(tick, "treatySuspended", treaty.TreatyId, breach.OffenderId, null, breach.BreachId, transitions, undo);
        }
        else if (treaty.BreachPolicy == "terminateToHostile")
        {
            if (!IsTreatyEnded(treaty))
            {
                SetTreaty(treaty with { Status = "broken", UpdatedTick = tick, NoticeEndsTick = null, EndedTick = tick }, undo);
                RecordTransition(tick, "treatyBroken", treaty.TreatyId, breach.OffenderId, null, breach.BreachId, transitions, undo);
            }

            string[] victims = breach.VictimId != null
                ? [breach.VictimId]
                : treaty.MemberAffiliations.Where(m => m != breach.OffenderId).Order(StringComparer.Ordinal).ToArray();
            foreach (string victim in victims)
            {
                if (HasActiveHostilePair(breach.OffenderId, victim)) continue;
                if (treaties.Count >= MaxTreaties) EvictOneTreatyBefore(tick, undo);
                string[] pair = string.CompareOrdinal(breach.OffenderId, victim) < 0
                    ? [breach.OffenderId, victim]
                    : [victim, breach.OffenderId];
                string hostileId = ResolveSyntheticId("hostile", [treaty.TreatyId, pair[0], pair[1]],
                    id => treaties.ContainsKey(id) || breaches.Values.Any(b => b.TreatyId == id));
                var hf = DefaultFlagsFor("hostile");
                SetTreaty(new(
                    hostileId, "hostile", "active", pair, hf.Transit, hf.Trade, hf.Support, hf.SharedAccess, hf.MutualDefense,
                    0, tick, tick, "recordOnly", [], InitiatorId: breach.OffenderId, Reason: breach.BreachId), undo);
                RecordTransition(tick, "treatyEstablished", hostileId, "hostile", null, breach.BreachId, transitions, undo);
            }
        }
    }

    internal bool DefineTreaty(
        DiplomaticTreatyRequest req,
        bool computeWakeups,
        out List<DiplomacyTransition> transitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.TreatyId, "treatyId");
        Require(req.Action is "establish" or "revise" or "giveNotice" or "cancelNotice" or "suspend" or "resume" or "terminate",
            "Treaty action must be establish, revise, giveNotice, cancelNotice, suspend, resume, or terminate.");
        if (req.Relation != null) Require(ValidRelation(req.Relation), "Unknown diplomatic relation.");
        if (req.BreachPolicy != null) Require(ValidBreachPolicy(req.BreachPolicy), "Unknown breach policy.");
        if (req.NoticeTicks is long nt) Require(nt is >= 0 and <= 1_000_000, "noticeTicks must be 0..1000000.");
        if (req.UntilTick is long ut) Require(ut > req.Tick && ut <= MaxTick, "untilTick must be strictly after tick and within bounds.");
        if (req.InitiatorId != null) ModuleCatalog.CheckId(req.InitiatorId, "initiatorId");
        string? reason = ValidateOptionalSingleLine(req.Reason, "reason");
        string[]? members = req.MemberAffiliations == null ? null : NormalizeDistinctIds(req.MemberAffiliations, MaxMembers, "memberAffiliations");
        if (members != null) Require(members.Length >= 2, "A treaty requires at least 2 distinct memberAffiliations.");
        string[]? tags = req.Tags == null ? null : NormalizeDistinctIds(req.Tags, MaxTags, "tags");

        transitions = [];
        wake = new DiplomacyWakeTargets();

        string hash = RequestHash(new
        {
            req.Tick, req.TreatyId, req.Action, req.Relation, members,
            req.AllowTransit, req.AllowTrade, req.AllowSupport, req.AllowSharedAccess, req.MutualDefense,
            req.NoticeTicks, req.UntilTick, req.BreachPolicy, req.InitiatorId, reason, tags
        });
        if (CheckReplay(req.EventId, "defineTreaty", hash, out _)) return false;

        ValidateClock(req.Tick);

        if (req.Action == "establish")
        {
            Require(req.Relation != null, "Establishing a treaty requires relation.");
            Require(members != null, "Establishing a treaty requires memberAffiliations.");
        }

        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            transitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);

            treaties.TryGetValue(req.TreatyId, out var prev);
            DiplomaticTreatyView next;
            string transKind;

            if (req.Action == "establish")
            {
                Require(prev == null && !breaches.Values.Any(b => b.TreatyId == req.TreatyId),
                    $"Treaty '{req.TreatyId}' already exists or has recorded breaches.");
                if (treaties.Count >= MaxTreaties)
                    EvictOneTreatyBefore(req.Tick, undo);

                var def = DefaultFlagsFor(req.Relation!);
                next = new(
                    req.TreatyId, req.Relation!, "active", members!,
                    req.AllowTransit ?? def.Transit, req.AllowTrade ?? def.Trade,
                    req.AllowSupport ?? def.Support, req.AllowSharedAccess ?? def.SharedAccess,
                    req.MutualDefense ?? def.MutualDefense,
                    req.NoticeTicks ?? 0, req.Tick, req.Tick, req.BreachPolicy ?? "recordOnly", tags ?? [],
                    NoticeEndsTick: null, UntilTick: req.UntilTick, EndedTick: null,
                    InitiatorId: req.InitiatorId, Reason: reason);
                transKind = "treatyEstablished";
            }
            else
            {
                Require(prev != null && !IsTreatyEnded(prev), $"Treaty '{req.TreatyId}' is not active or has already ended.");
                switch (req.Action)
                {
                    case "revise":
                    {
                        string nextRel = req.Relation ?? prev!.Relation;
                        var relDef = req.Relation != null ? DefaultFlagsFor(nextRel) : (prev!.AllowTransit, prev.AllowTrade, prev.AllowSupport, prev.AllowSharedAccess, prev.MutualDefense);
                        next = prev! with
                        {
                            Relation = nextRel,
                            MemberAffiliations = members ?? prev.MemberAffiliations,
                            AllowTransit = req.AllowTransit ?? relDef.Item1,
                            AllowTrade = req.AllowTrade ?? relDef.Item2,
                            AllowSupport = req.AllowSupport ?? relDef.Item3,
                            AllowSharedAccess = req.AllowSharedAccess ?? relDef.Item4,
                            MutualDefense = req.MutualDefense ?? relDef.Item5,
                            NoticeTicks = req.NoticeTicks ?? prev.NoticeTicks,
                            UntilTick = req.UntilTick ?? prev.UntilTick,
                            BreachPolicy = req.BreachPolicy ?? prev.BreachPolicy,
                            Tags = tags ?? prev.Tags,
                            UpdatedTick = req.Tick,
                            InitiatorId = req.InitiatorId ?? prev.InitiatorId,
                            Reason = reason ?? prev.Reason
                        };
                        transKind = "treatyRevised";
                        break;
                    }
                    case "giveNotice":
                    {
                        Require(prev!.Status == "active", "Can only give notice on an active treaty; resume first or terminate directly.");
                        long effNotice = req.NoticeTicks ?? prev.NoticeTicks;
                        Require(req.Tick <= MaxTick - effNotice, "Notice period exceeds valid tick ceiling.");
                        if (effNotice == 0)
                        {
                            next = prev with { Status = "terminated", UpdatedTick = req.Tick, NoticeEndsTick = null, EndedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                            transKind = "treatyTerminated";
                        }
                        else
                        {
                            next = prev with { Status = "notice", NoticeTicks = effNotice, NoticeEndsTick = req.Tick + effNotice, UpdatedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                            transKind = "treatyNoticeGiven";
                        }
                        break;
                    }
                    case "cancelNotice":
                        Require(prev!.Status == "notice", "Treaty is not currently in notice.");
                        next = prev with { Status = "active", NoticeEndsTick = null, UpdatedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                        transKind = "treatyNoticeCancelled";
                        break;
                    case "suspend":
                        Require(prev!.Status is "active" or "notice", "Can only suspend an active or notice treaty.");
                        next = prev with { Status = "suspended", NoticeEndsTick = null, UpdatedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                        transKind = "treatySuspended";
                        break;
                    case "resume":
                        Require(prev!.Status == "suspended", "Treaty is not currently suspended.");
                        next = prev with { Status = "active", UpdatedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                        transKind = "treatyResumed";
                        break;
                    case "terminate":
                        next = prev! with { Status = "terminated", NoticeEndsTick = null, UpdatedTick = req.Tick, EndedTick = req.Tick, InitiatorId = req.InitiatorId ?? prev.InitiatorId, Reason = reason ?? prev.Reason };
                        transKind = "treatyTerminated";
                        break;
                    default:
                        throw new ArgumentException("Unknown treaty action.");
                }
            }

            SetTreaty(next, undo);
            RecordTransition(req.Tick, transKind, next.TreatyId, next.Relation, null, next.Status, transitions, undo);
            if (computeWakeups)
            {
                AddAllAffiliations(next.MemberAffiliations, wake);
                if (prev != null) AddAllAffiliations(prev.MemberAffiliations, wake);
            }
            RecordEvent(req.EventId, req.Tick, "defineTreaty", hash, undo);
            return true;
        }
        catch
        {
            Rollback(undo);
            throw;
        }
    }

    internal bool ReportBreach(
        TreatyBreachRequest req,
        bool computeWakeups,
        out List<DiplomacyTransition> transitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.BreachId, "breachId");
        ModuleCatalog.CheckId(req.TreatyId, "treatyId");
        ModuleCatalog.CheckId(req.OffenderId, "offenderId");
        if (req.VictimId != null)
        {
            ModuleCatalog.CheckId(req.VictimId, "victimId");
            Require(req.VictimId != req.OffenderId, "VictimId must differ from offenderId.");
        }
        Require(req.Severity is >= 1 and <= 100, "Severity must be 1..100.");
        if (req.EncounterId != null) ModuleCatalog.CheckId(req.EncounterId, "encounterId");
        if (req.EvidenceId != null) ModuleCatalog.CheckId(req.EvidenceId, "evidenceId");
        string? reason = ValidateOptionalSingleLine(req.Reason, "reason");

        transitions = [];
        wake = new DiplomacyWakeTargets();

        string hash = RequestHash(new
        {
            req.Tick, req.BreachId, req.TreatyId, req.OffenderId,
            req.VictimId, req.Severity, req.EncounterId, req.EvidenceId, reason
        });
        if (CheckReplay(req.EventId, "reportBreach", hash, out _)) return false;

        ValidateClock(req.Tick);

        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            transitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);

            Require(!breaches.ContainsKey(req.BreachId), $"Breach '{req.BreachId}' already exists.");
            Require(treaties.TryGetValue(req.TreatyId, out var treaty) && !IsTreatyEnded(treaty!),
                $"Treaty '{req.TreatyId}' does not exist or has already ended.");
            Require(Array.BinarySearch(treaty!.MemberAffiliations, req.OffenderId, StringComparer.Ordinal) >= 0,
                "OffenderId is not a member of the treaty.");
            if (req.VictimId != null)
                Require(Array.BinarySearch(treaty.MemberAffiliations, req.VictimId, StringComparer.Ordinal) >= 0,
                    "VictimId is not a member of the treaty.");

            if (breaches.Count >= MaxBreaches) EvictOneBreachBefore(req.Tick, undo);
            var breach = new TreatyBreachView(
                req.BreachId, req.TreatyId, req.OffenderId, req.Severity, req.Tick,
                treaty.BreachPolicy, req.VictimId, req.EncounterId, req.EvidenceId, reason);
            ApplyBreachConsequences(req.Tick, breach, treaty, computeWakeups, transitions, wake, undo);
            RecordEvent(req.EventId, req.Tick, "reportBreach", hash, undo);
            return true;
        }
        catch
        {
            Rollback(undo);
            throw;
        }
    }

    internal bool DefinePostureRule(
        PostureRuleRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<DiplomacyTransition> transitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RuleId, "ruleId");
        ValidateScopeAndId(req.Scope, req.ScopeId, ids, allowGlobal: true);
        Require(req.Priority is >= -100_000 and <= 100_000, "Priority must be -100000..100000.");
        Require(ValidPosture(req.DefaultPosture), "Invalid defaultPosture.");
        Require(ValidPosture(req.DisengagePosture), "Invalid disengagePosture.");
        Require(req.MinCohesion is >= 0 and <= 100, "MinCohesion must be 0..100.");
        Require(req.MaxAttritionBps is >= 0 and <= 10_000, "MaxAttritionBps must be 0..10000.");
        Require(req.MinMorale is >= -100 and <= 100, "MinMorale must be -100..100.");
        Require(req.MinSupplyRatioBps is >= 0 and <= 10_000, "MinSupplyRatioBps must be 0..10000.");
        string[] reqTags = NormalizeDistinctIds(req.RequiredReadinessTags, MaxTags, "requiredReadinessTags");
        if (req.FallbackSiteId != null) ModuleCatalog.CheckId(req.FallbackSiteId, "fallbackSiteId");
        if (req.UntilTick is long ut) Require(ut > req.Tick && ut <= MaxTick, "untilTick must be strictly after tick.");
        string? reason = ValidateOptionalSingleLine(req.Reason, "reason");

        transitions = [];
        wake = new DiplomacyWakeTargets();

        string hash = RequestHash(new
        {
            req.Tick, req.RuleId, req.Scope, req.ScopeId, req.Priority,
            req.DefaultPosture, req.DisengagePosture, req.MinCohesion, req.MaxAttritionBps,
            req.MinMorale, req.MinSupplyRatioBps, req.HostileContactTrigger,
            reqTags, req.FallbackSiteId, req.Active, req.UntilTick, reason
        });
        if (CheckReplay(req.EventId, "definePostureRule", hash, out _)) return false;

        ValidateClock(req.Tick);

        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            transitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);

            bool hadPrev = postureRules.TryGetValue(req.RuleId, out var prev);
            string? normScopeId = req.Scope == "global" ? null : req.ScopeId;
            if (hadPrev)
            {
                Require(prev!.Scope == req.Scope && string.Equals(prev.ScopeId, normScopeId, StringComparison.Ordinal),
                    $"Posture rule '{req.RuleId}' cannot change scope after creation.");
            }
            else if (postureRules.Count >= MaxPostureRules)
            {
                EvictOneRuleBefore(req.Tick, undo);
            }

            long createdTick = hadPrev ? prev!.CreatedTick : req.Tick;
            long? endedTick = req.Active ? null : (prev != null && !prev.Active ? (prev.EndedTick ?? req.Tick) : req.Tick);
            var next = new PostureRuleView(
                req.RuleId, req.Scope, req.Priority, req.DefaultPosture, req.DisengagePosture,
                req.MinCohesion, req.MaxAttritionBps, req.MinMorale, req.MinSupplyRatioBps,
                req.HostileContactTrigger, reqTags, req.Active, createdTick, req.Tick,
                normScopeId, req.FallbackSiteId, req.UntilTick, endedTick, reason);
            SetRule(next, undo);
            RecordTransition(req.Tick, "postureRuleUpdated", req.RuleId, next.ScopeId, next.Scope == "site" ? next.ScopeId : null, next.Active ? next.DefaultPosture : "inactive", transitions, undo);
            if (computeWakeups)
            {
                AddScopeWake(next.Scope, next.ScopeId, wake);
                if (prev != null) AddScopeWake(prev.Scope, prev.ScopeId, wake);
            }
            RecordEvent(req.EventId, req.Tick, "definePostureRule", hash, undo);
            return true;
        }
        catch
        {
            Rollback(undo);
            throw;
        }
    }

    internal bool SetCohesionState(
        CohesionAdjustRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<DiplomacyTransition> transitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ValidateScopeAndId(req.Scope, req.ScopeId, ids, allowGlobal: false);
        Require(req.CohesionSet == null || req.CohesionDelta == null, "Supply cohesionSet or cohesionDelta, not both.");
        Require(req.MoraleSet == null || req.MoraleDelta == null, "Supply moraleSet or moraleDelta, not both.");
        Require(req.StrainSet == null || req.StrainDelta == null, "Supply strainSet or strainDelta, not both.");
        if (req.CohesionSet is int cs) Require(cs is >= 0 and <= 100, "cohesionSet must be 0..100.");
        if (req.CohesionDelta is int cd) Require(cd is >= -100 and <= 100, "cohesionDelta must be -100..100.");
        if (req.MoraleSet is int ms) Require(ms is >= -100 and <= 100, "moraleSet must be -100..100.");
        if (req.MoraleDelta is int md) Require(md is >= -200 and <= 200, "moraleDelta must be -200..200.");
        if (req.StrainSet is int ss) Require(ss is >= 0 and <= 100, "strainSet must be 0..100.");
        if (req.StrainDelta is int sd) Require(sd is >= -100 and <= 100, "strainDelta must be -100..100.");
        if (req.RecoveryRatePerTick is int rr) Require(rr is >= 0 and <= 100, "recoveryRatePerTick must be 0..100.");
        if (req.StrainDecayPerTick is int sdr) Require(sdr is >= 0 and <= 100, "strainDecayPerTick must be 0..100.");
        if (req.MoraleDecayPerTick is int mdr) Require(mdr is >= 0 and <= 100, "moraleDecayPerTick must be 0..100.");
        string? reason = ValidateOptionalSingleLine(req.Reason, "reason");

        transitions = [];
        wake = new DiplomacyWakeTargets();

        string hash = RequestHash(new
        {
            req.Tick, req.Scope, req.ScopeId, req.CohesionSet, req.CohesionDelta,
            req.MoraleSet, req.MoraleDelta, req.StrainSet, req.StrainDelta,
            req.RecoveryRatePerTick, req.StrainDecayPerTick, req.MoraleDecayPerTick, req.ClearTriage, reason
        });
        if (CheckReplay(req.EventId, "setCohesion", hash, out _)) return false;

        ValidateClock(req.Tick);

        var key = (req.Scope, req.ScopeId);
        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            transitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);

            if (!cohesion.TryGetValue(key, out var cur))
            {
                EnsureCohesionRoomFor(1, req.Tick, undo);
                cur = new(req.Scope, req.ScopeId, 100, 0, 0, 0, false, 1, 1, 1, req.Tick);
            }

            int nextCoh = req.CohesionSet ?? Math.Clamp(cur.Cohesion + (req.CohesionDelta ?? 0), 0, 100);
            int nextMor = req.MoraleSet ?? Math.Clamp(cur.Morale + (req.MoraleDelta ?? 0), -100, 100);
            int nextStr = req.StrainSet ?? Math.Clamp(cur.Strain + (req.StrainDelta ?? 0), 0, 100);
            bool nextTriage = req.ClearTriage == true ? false : cur.TriagePending;
            int nextAttr = req.ClearTriage == true ? 0 : cur.LastAttritionBps;
            SetCohesion(cur with
            {
                Cohesion = nextCoh,
                Morale = nextMor,
                Strain = nextStr,
                LastAttritionBps = nextAttr,
                TriagePending = nextTriage,
                RecoveryRatePerTick = req.RecoveryRatePerTick ?? cur.RecoveryRatePerTick,
                StrainDecayPerTick = req.StrainDecayPerTick ?? cur.StrainDecayPerTick,
                MoraleDecayPerTick = req.MoraleDecayPerTick ?? cur.MoraleDecayPerTick,
                LastUpdatedTick = req.Tick,
                LastReportedTick = null
            }, undo);
            RecordTransition(req.Tick, "cohesionUpdated", req.ScopeId, req.Scope, req.Scope == "site" ? req.ScopeId : null, $"{nextCoh}/{nextMor}/{nextStr}", transitions, undo);
            if (computeWakeups) AddScopeWake(req.Scope, req.ScopeId, wake);
            RecordEvent(req.EventId, req.Tick, "setCohesion", hash, undo);
            return true;
        }
        catch
        {
            Rollback(undo);
            throw;
        }
    }

    internal bool RecordEncounter(
        EncounterRecordRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<DiplomacyTransition> transitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.EncounterId, "encounterId");
        ModuleCatalog.CheckId(req.Category, "category");
        Require(req.Outcome is "victory" or "draw" or "stalemate" or "repelled" or "withdrawn" or "aborted" or "incident",
            "Outcome must be victory, draw, stalemate, repelled, withdrawn, aborted, or incident.");
        Require(req.Sides != null && req.Sides.Length is >= 2 and <= MaxSides, $"Encounter requires 2..{MaxSides} distinct sides.");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");
        if (req.RegionId != null) ModuleCatalog.CheckId(req.RegionId, "regionId");
        string[] witnesses = NormalizeDistinctIds(req.WitnessActorIds, MaxParticipants, "witnessActorIds");
        foreach (string w in witnesses)
            Require(ids.Known(w), $"Unknown witness actor '{w}'.");
        string? reason = ValidateOptionalSingleLine(req.Reason, "reason");

        var seenAffs = new HashSet<string>(StringComparer.Ordinal);
        var seenParticipants = new HashSet<string>(StringComparer.Ordinal);
        var normalizedSides = new List<EncounterSideView>(req.Sides!.Length);
        foreach (var side in req.Sides)
        {
            ArgumentNullException.ThrowIfNull(side);
            ModuleCatalog.CheckId(side.AffiliationId, "affiliationId");
            Require(seenAffs.Add(side.AffiliationId), "Encounter sides must have distinct affiliationIds.");
            Require(side.Result is "win" or "loss" or "draw" or "withdrew" or "repelled" or "hold" or "incident",
                "Side result must be win, loss, draw, withdrew, repelled, hold, or incident.");
            Require(side.AttritionBps is >= 0 and <= 10_000, "AttritionBps must be 0..10000.");
            Require(side.StrainDelta is >= -100 and <= 100, "StrainDelta must be -100..100.");
            Require(side.CohesionDelta is >= -100 and <= 100, "CohesionDelta must be -100..100.");
            Require(side.MoraleDelta is >= -200 and <= 200, "MoraleDelta must be -200..200.");
            if (side.SideLabel != null) ModuleCatalog.CheckId(side.SideLabel, "sideLabel");
            string[] parts = NormalizeDistinctIds(side.ParticipantActorIds, MaxParticipants, "participantActorIds");
            foreach (string p in parts)
            {
                Require(ids.Known(p), $"Unknown participant actor '{p}'.");
                Require(seenParticipants.Add(p), $"Actor '{p}' cannot participate on multiple opposing sides in an encounter.");
            }
            normalizedSides.Add(new(side.AffiliationId, side.Result, side.AttritionBps, side.StrainDelta,
                side.CohesionDelta, side.MoraleDelta, side.TriageNeeded, side.Initiator, parts, side.SideLabel));
        }
        normalizedSides.Sort((a, b) => string.CompareOrdinal(a.AffiliationId, b.AffiliationId));

        transitions = [];
        wake = new DiplomacyWakeTargets();

        string hash = RequestHash(new
        {
            req.Tick, req.EncounterId, req.Category, req.Outcome,
            Sides = normalizedSides, req.SiteId, req.RegionId, witnesses, req.AutoDetectBreaches, reason
        });
        if (CheckReplay(req.EventId, "recordEncounter", hash, out _)) return false;

        ValidateClock(req.Tick);

        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            transitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);

            Require(!encounters.ContainsKey(req.EncounterId) && !foldedWitnessedEncounterIds.Contains(req.EncounterId), $"Encounter '{req.EncounterId}' already exists.");
            if (encounters.Count >= MaxEncounters) EvictOneEncounterBefore(req.Tick, undo);

            var touchedScopes = new HashSet<(string Scope, string ScopeId)>();
            int newScopeSlots = 0;
            foreach (var s in normalizedSides)
            {
                var affKey = ("affiliation", s.AffiliationId);
                if (touchedScopes.Add(affKey) && !cohesion.ContainsKey(affKey)) newScopeSlots++;
                foreach (string p in s.ParticipantActorIds)
                {
                    var actKey = ("actor", p);
                    if (touchedScopes.Add(actKey) && !cohesion.ContainsKey(actKey)) newScopeSlots++;
                }
            }
            EnsureCohesionRoomFor(newScopeSlots, req.Tick, undo, touchedScopes);

            foreach (var s in normalizedSides)
            {
                ApplyEncounterScopeDelta(("affiliation", s.AffiliationId), s, req.Tick);
                if (computeWakeups) wake.Affiliations.Add(s.AffiliationId);
                foreach (string p in s.ParticipantActorIds)
                {
                    ApplyEncounterScopeDelta(("actor", p), s, req.Tick);
                    if (computeWakeups) wake.Actors.Add(p);
                }
            }
            if (computeWakeups)
            {
                if (req.SiteId != null) wake.Sites.Add(req.SiteId);
                foreach (string w in witnesses) wake.Actors.Add(w);
            }

            var detectedBreaches = new List<string>();
            if (req.AutoDetectBreaches)
            {
                bool anyInitiator = normalizedSides.Any(s => s.Initiator);
                if (anyInitiator)
                {
                    var activeProtected = treaties.Values
                        .Where(t => t.Status is "active" or "notice" && t.Relation is "truce" or "pact" or "allied")
                        .OrderBy(t => t.TreatyId, StringComparer.Ordinal)
                        .ToArray();
                    foreach (var tr in activeProtected)
                    {
                        if (IsTreatyEnded(treaties[tr.TreatyId])) continue;
                        var memberSides = normalizedSides
                            .Where(s => Array.BinarySearch(tr.MemberAffiliations, s.AffiliationId, StringComparer.Ordinal) >= 0)
                            .ToArray();
                        if (memberSides.Length < 2) continue;

                        foreach (var offSide in memberSides)
                        {
                            if (!offSide.Initiator) continue;
                            foreach (var vicSide in memberSides)
                            {
                                if (string.Equals(offSide.AffiliationId, vicSide.AffiliationId, StringComparison.Ordinal))
                                    continue;
                                bool sameLabel = offSide.SideLabel != null && vicSide.SideLabel != null &&
                                    string.Equals(offSide.SideLabel, vicSide.SideLabel, StringComparison.Ordinal);
                                if (sameLabel) continue;
                                bool differentExplicitLabels = offSide.SideLabel != null && vicSide.SideLabel != null && !sameLabel;
                                if (vicSide.Initiator && !differentExplicitLabels) continue;

                                var liveTreaty = treaties[tr.TreatyId];
                                if (breaches.Count >= MaxBreaches) EvictOneBreachBefore(req.Tick, undo);
                                string breachId = ResolveSyntheticId("breach", [req.EncounterId, liveTreaty.TreatyId, offSide.AffiliationId, vicSide.AffiliationId], breaches.ContainsKey);
                                int severity = liveTreaty.Relation == "allied" ? 90 : liveTreaty.Relation == "pact" ? 75 : 60;
                                var bv = new TreatyBreachView(
                                    breachId, liveTreaty.TreatyId, offSide.AffiliationId, severity, req.Tick,
                                    liveTreaty.BreachPolicy, vicSide.AffiliationId, req.EncounterId, null, reason);
                                ApplyBreachConsequences(req.Tick, bv, liveTreaty, computeWakeups, transitions, wake, undo);
                                detectedBreaches.Add(breachId);
                            }
                        }
                    }
                }
            }

            detectedBreaches.Sort(StringComparer.Ordinal);
            var enc = new EncounterView(
                req.EncounterId, req.Tick, req.Category, req.Outcome,
                normalizedSides.ToArray(), witnesses, detectedBreaches.ToArray(),
                req.SiteId, req.RegionId, reason);
            SetEncounter(enc, undo);
            RecordTransition(req.Tick, "encounterRecorded", req.EncounterId, req.Category, req.SiteId, req.Outcome, transitions, undo);
            RecordEvent(req.EventId, req.Tick, "recordEncounter", hash, undo);
            return true;
        }
        catch
        {
            Rollback(undo);
            throw;
        }

        void ApplyEncounterScopeDelta((string Scope, string ScopeId) scopeKey, EncounterSideView s, long atTick)
        {
            if (!cohesion.TryGetValue(scopeKey, out var cur))
                cur = new(scopeKey.Scope, scopeKey.ScopeId, 100, 0, 0, 0, false, 1, 1, 1, atTick);
            SetCohesion(cur with
            {
                Cohesion = Math.Clamp(cur.Cohesion + s.CohesionDelta, 0, 100),
                Morale = Math.Clamp(cur.Morale + s.MoraleDelta, -100, 100),
                Strain = Math.Clamp(cur.Strain + s.StrainDelta, 0, 100),
                LastAttritionBps = s.AttritionBps,
                TriagePending = cur.TriagePending || s.TriageNeeded || s.AttritionBps >= 2500,
                LastUpdatedTick = atTick,
                LastReportedTick = null
            }, undo);
        }
    }

    internal DiplomacyAdvanceResult Advance(
        DiplomacyAdvanceRequest req,
        bool computeWakeups,
        out List<DiplomacyTransition> emittedTransitions,
        out DiplomacyWakeTargets wake)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        string hash = RequestHash(new { req.Tick });
        emittedTransitions = [];
        wake = new DiplomacyWakeTargets();

        if (CheckReplay(req.EventId, "advance", hash, out var prior))
            return prior!.AdvanceResult! with { Applied = false, Transitions = [.. prior.AdvanceResult.Transitions] };

        ValidateClock(req.Tick);

        var undo = BeginUndo();
        try
        {
            EnsureEventCapacity(req.Tick, undo);
            emittedTransitions = AdvanceTo(req.Tick, computeWakeups, wake, undo);
            bool pruned = emittedTransitions.Count > MaxTransitionHistory;
            DiplomacyTransition[] bounded = pruned
                ? emittedTransitions.Skip(emittedTransitions.Count - MaxTransitionHistory).ToArray()
                : emittedTransitions.ToArray();
            var result = new DiplomacyAdvanceResult(true, req.Tick, emittedTransitions.Count, bounded, pruned);
            RecordEvent(req.EventId, req.Tick, "advance", hash, undo, result with { Transitions = [.. bounded] });
            return result;
        }
        catch
        {
            Rollback(undo);
            throw;
        }
    }

    private static HashSet<string> PartyAffiliations(string partyId, ActorIdentities ids)
    {
        if (ids.Resolve(new(ActorId: partyId)) is { } actor)
            return new HashSet<string>(actor.Affiliations, StringComparer.Ordinal);
        return new HashSet<string>(StringComparer.Ordinal) { partyId };
    }

    internal bool IsHostilePairAt(string observerAffiliationId, string targetPartyId, long asOfTick, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (string.IsNullOrWhiteSpace(observerAffiliationId) || string.IsNullOrWhiteSpace(targetPartyId)) return false;
        var toSet = PartyAffiliations(targetPartyId, ids);
        if (toSet.Contains(observerAffiliationId)) return false;
        foreach (var t in treaties.Values)
        {
            if (t.Relation != "hostile" || !IsTreatyInForceAt(t, asOfTick)) continue;
            if (Array.BinarySearch(t.MemberAffiliations, observerAffiliationId, StringComparer.Ordinal) >= 0 &&
                t.MemberAffiliations.Any(toSet.Contains))
                return true;
        }
        return false;
    }

    internal DiplomacyAccessView EvaluateAccess(DiplomacyAccessQuery q, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(q.FromId, "fromId");
        ModuleCatalog.CheckId(q.ToId, "toId");
        Require(q.ActionKind is "transit" or "trade" or "support" or "sharedAccess" or "mutualDefense",
            "actionKind must be transit, trade, support, sharedAccess, or mutualDefense.");
        long asOf = q.AsOfTick ?? Tick;
        Require(asOf >= Tick && asOf <= MaxTick, "Invalid evaluation tick.");

        if (string.Equals(q.FromId, q.ToId, StringComparison.Ordinal))
            return new(asOf, q.FromId, q.ToId, q.ActionKind, true, "allied", [], [], "sameAffiliationOrSelf");
        var fromSet = PartyAffiliations(q.FromId, ids);
        var toSet = PartyAffiliations(q.ToId, ids);
        if (fromSet.Overlaps(toSet))
            return new(asOf, q.FromId, q.ToId, q.ActionKind, true, "allied", [], [], "sameAffiliationOrSelf");

        var matching = new List<DiplomaticTreatyView>();
        foreach (var t in treaties.Values)
        {
            if (!IsTreatyInForceAt(t, asOf)) continue;
            bool hasFrom = t.MemberAffiliations.Any(fromSet.Contains);
            bool hasTo = t.MemberAffiliations.Any(toSet.Contains);
            if (hasFrom && hasTo) matching.Add(t);
        }
        matching.Sort((a, b) => string.CompareOrdinal(a.TreatyId, b.TreatyId));

        string effRel = matching.Count == 0
            ? "neutral"
            : matching.MaxBy(t => RelationSeverityRank(t.Relation))!.Relation;

        var granting = new List<string>();
        var hardBlocking = new List<string>();
        var softRestricting = new List<string>();
        foreach (var t in matching)
        {
            bool permit = q.ActionKind switch
            {
                "transit" => t.AllowTransit,
                "trade" => t.AllowTrade,
                "support" => t.AllowSupport,
                "sharedAccess" => t.AllowSharedAccess,
                "mutualDefense" => t.MutualDefense,
                _ => false
            };
            if (permit) granting.Add(t.TreatyId);
            else if (t.Relation is "hostile" or "embargoed") hardBlocking.Add(t.TreatyId);
            else if (q.ActionKind is "transit" or "trade") softRestricting.Add(t.TreatyId);
        }

        if (hardBlocking.Count > 0)
            return new(asOf, q.FromId, q.ToId, q.ActionKind, false, effRel, granting.ToArray(), hardBlocking.ToArray(), "blockedByTreaty");
        if (matching.Count == 0)
        {
            bool defAllowed = q.ActionKind is "transit" or "trade";
            return new(asOf, q.FromId, q.ToId, q.ActionKind, defAllowed, "neutral", [], [], defAllowed ? "neutralDefault" : "noTreatyGrant");
        }
        if (granting.Count > 0)
            return new(asOf, q.FromId, q.ToId, q.ActionKind, true, effRel, granting.ToArray(), [],
                q.ActionKind is "transit" or "trade" ? "allowedByTreaty" : "grantedByTreaty");
        if (softRestricting.Count > 0)
            return new(asOf, q.FromId, q.ToId, q.ActionKind, false, effRel, [], softRestricting.ToArray(), "blockedByTreaty");
        return new(asOf, q.FromId, q.ToId, q.ActionKind, false, effRel, [], [], "noTreatyGrant");
    }

    internal PostureEvaluation EvaluatePosture(
        PostureEvalQuery q,
        ActorIdentities ids,
        int? liveHostileContacts,
        int? liveSupplyRatioBps,
        string[] resolvedAffiliations,
        string? resolvedGroupId,
        string? resolvedSiteId,
        string? resolvedRegionId = null)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(ids);
        if (q.ActorId != null)
        {
            ModuleCatalog.CheckId(q.ActorId, "actorId");
            Require(ids.Known(q.ActorId), $"Unknown actor '{q.ActorId}'.");
        }
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.GroupId != null) ModuleCatalog.CheckId(q.GroupId, "groupId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.RegionId != null) ModuleCatalog.CheckId(q.RegionId, "regionId");
        if (q.HostileContactCount is int hc) Require(hc >= 0, "hostileContactCount cannot be negative.");
        if (q.SupplyRatioBps is int sr) Require(sr is >= 0 and <= 10_000, "supplyRatioBps must be 0..10000.");
        string[] readiness = NormalizeDistinctIds(q.ReadinessTags, MaxTags, "readinessTags");
        long asOf = q.AsOfTick ?? Tick;
        Require(asOf >= Tick && asOf <= MaxTick, "Invalid evaluation tick.");

        string[] effAffs = q.AffiliationId != null ? [q.AffiliationId] : resolvedAffiliations;
        string? groupId = q.GroupId ?? resolvedGroupId;
        string? siteId = q.SiteId ?? resolvedSiteId;
        string? regionId = q.RegionId ?? resolvedRegionId;
        int? effSupply = q.SupplyRatioBps ?? liveSupplyRatioBps;
        int effHostiles = q.HostileContactCount ?? liveHostileContacts ?? 0;

        CohesionStateView? selected = null;
        int effCoh = 100, effMor = 0, effStr = 0;
        foreach (var cand in new (string Scope, string? Id)[]
        {
            ("actor", q.ActorId), ("group", groupId), ("site", siteId), ("region", regionId)
        })
        {
            if (cand.Id != null && cohesion.TryGetValue((cand.Scope, cand.Id), out var hit))
            {
                var (pc, pm, pst) = ProjectCohesionAt(hit, asOf);
                if (!IsRecoveredBaseline(pc, pm, pst, hit.TriagePending))
                {
                    selected = hit;
                    effCoh = pc;
                    effMor = pm;
                    effStr = pst;
                    break;
                }
            }
        }
        if (selected == null && effAffs.Length > 0)
        {
            foreach (string aff in effAffs)
            {
                if (!cohesion.TryGetValue(("affiliation", aff), out var hit)) continue;
                var (pc, pm, pst) = ProjectCohesionAt(hit, asOf);
                if (IsRecoveredBaseline(pc, pm, pst, hit.TriagePending)) continue;
                if (selected == null || WorseCohesion(hit, pc, pm, pst, selected, effCoh, effMor, effStr))
                {
                    selected = hit;
                    effCoh = pc;
                    effMor = pm;
                    effStr = pst;
                }
            }
        }
        int lastAttr = selected?.LastAttritionBps ?? 0;
        bool triageRec = (selected?.TriagePending == true) || lastAttr >= 2500;

        var matchingRules = new List<PostureRuleView>();
        foreach (var r in postureRules.Values)
        {
            if (!IsRuleActiveAt(r, asOf)) continue;
            bool match = r.Scope switch
            {
                "global" => true,
                "affiliation" => r.ScopeId != null && Array.BinarySearch(effAffs, r.ScopeId, StringComparer.Ordinal) >= 0,
                "region" => regionId != null && r.ScopeId == regionId,
                "site" => siteId != null && r.ScopeId == siteId,
                "group" => groupId != null && r.ScopeId == groupId,
                "actor" => q.ActorId != null && r.ScopeId == q.ActorId,
                _ => false
            };
            if (match) matchingRules.Add(r);
        }
        PostureRuleView? win = matchingRules
            .OrderByDescending(r => r.Priority)
            .ThenByDescending(r => ScopeRank(r.Scope))
            .ThenBy(r => r.RuleId, StringComparer.Ordinal)
            .FirstOrDefault();

        var reasons = new List<string>();
        bool disengage = false;
        if (win != null)
        {
            if (effCoh < win.MinCohesion) { disengage = true; reasons.Add("lowCohesion"); }
            if (lastAttr > win.MaxAttritionBps) { disengage = true; reasons.Add("highAttrition"); }
            if (effMor < win.MinMorale) { disengage = true; reasons.Add("lowMorale"); }
            if (effSupply is int sVal && sVal < win.MinSupplyRatioBps) { disengage = true; reasons.Add("lowSupply"); }
            if (win.HostileContactTrigger && effHostiles > 0) { disengage = true; reasons.Add("hostileContact"); }
            if (win.RequiredReadinessTags.Any(rt => Array.BinarySearch(readiness, rt, StringComparer.Ordinal) < 0))
            {
                disengage = true;
                reasons.Add("missingReadiness");
            }
        }
        if (triageRec) reasons.Add("triagePending");

        string recPosture = win == null ? "hold" : (disengage ? win.DisengagePosture : win.DefaultPosture);
        string[] activeTreatyIds = effAffs.Length == 0
            ? []
            : treaties.Values
                .Where(t => IsTreatyInForceAt(t, asOf) && effAffs.Any(a => Array.BinarySearch(t.MemberAffiliations, a, StringComparer.Ordinal) >= 0))
                .Select(t => t.TreatyId)
                .Order(StringComparer.Ordinal)
                .ToArray();

        return new(
            asOf, win?.RuleId, recPosture, disengage, triageRec,
            effCoh, effMor, effStr, lastAttr, reasons.ToArray(), win?.FallbackSiteId, activeTreatyIds);
    }

    internal DiplomacyStatusView Status(DiplomacyStatusQuery? query, ActorIdentities ids)
    {
        var q = query ?? new DiplomacyStatusQuery();
        if (q.ObserverAffiliationId != null) ModuleCatalog.CheckId(q.ObserverAffiliationId, "observerAffiliationId");
        if (q.ObserverActorId != null)
        {
            ModuleCatalog.CheckId(q.ObserverActorId, "observerActorId");
            Require(ids.Known(q.ObserverActorId), $"Unknown observer actor '{q.ObserverActorId}'.");
        }
        if (q.TreatyId != null) ModuleCatalog.CheckId(q.TreatyId, "treatyId");
        if (q.PostureRuleId != null) ModuleCatalog.CheckId(q.PostureRuleId, "postureRuleId");
        if (q.EncounterId != null) ModuleCatalog.CheckId(q.EncounterId, "encounterId");
        long asOf = q.AsOfTick ?? Tick;
        Require(asOf >= Tick && asOf <= MaxTick, "Invalid asOfTick.");

        bool hasObserver = q.ObserverAffiliationId != null || q.ObserverActorId != null;
        HashSet<string>? obsAffs = null;
        if (hasObserver)
        {
            obsAffs = new HashSet<string>(StringComparer.Ordinal);
            if (q.ObserverAffiliationId != null) obsAffs.Add(q.ObserverAffiliationId);
            if (q.ObserverActorId != null && ids.Resolve(new(ActorId: q.ObserverActorId)) is { } oa)
            {
                foreach (string a in oa.Affiliations) obsAffs.Add(a);
            }
        }

        bool TreatyVisible(DiplomaticTreatyView t) =>
            !hasObserver || t.MemberAffiliations.Any(obsAffs!.Contains);

        bool RuleVisible(PostureRuleView r) =>
            !hasObserver || r.Scope == "global" ||
            (r.Scope == "actor" && q.ObserverActorId == r.ScopeId) ||
            (r.Scope == "affiliation" && r.ScopeId != null && obsAffs!.Contains(r.ScopeId));

        bool EncounterVisible(EncounterView e) =>
            !hasObserver ||
            e.Sides.Any(s => obsAffs!.Contains(s.AffiliationId) ||
                (q.ObserverActorId != null && Array.BinarySearch(s.ParticipantActorIds, q.ObserverActorId, StringComparer.Ordinal) >= 0)) ||
            (q.ObserverActorId != null && Array.BinarySearch(e.WitnessActorIds, q.ObserverActorId, StringComparer.Ordinal) >= 0);

        bool CohesionVisible(CohesionStateView c) =>
            !hasObserver ||
            (c.Scope == "actor" && q.ObserverActorId == c.ScopeId) ||
            (c.Scope == "affiliation" && obsAffs!.Contains(c.ScopeId));

        var visTreaties = treaties.Values
            .Select(t => asOf > Tick ? ProjectTreatyAt(t, asOf) : t)
            .Where(t => (q.TreatyId == null || t.TreatyId == q.TreatyId) &&
                        (q.IncludeInactive || IsTreatyNotEndedAt(t, asOf)) &&
                        TreatyVisible(t))
            .OrderBy(t => t.TreatyId, StringComparer.Ordinal)
            .Select(CloneTreaty)
            .ToArray();

        var visRules = postureRules.Values
            .Select(r => asOf > Tick ? ProjectRuleAt(r, asOf) : r)
            .Where(r => (q.PostureRuleId == null || r.RuleId == q.PostureRuleId) &&
                        (q.IncludeInactive || IsRuleActiveAt(r, asOf)) &&
                        RuleVisible(r))
            .OrderBy(r => r.RuleId, StringComparer.Ordinal)
            .Select(CloneRule)
            .ToArray();

        bool BreachVisible(TreatyBreachView b) =>
            !hasObserver || obsAffs!.Contains(b.OffenderId) || (b.VictimId != null && obsAffs.Contains(b.VictimId)) ||
            (treaties.TryGetValue(b.TreatyId, out var bt) && TreatyVisible(bt));

        var visEncounters = encounters.Values
            .Where(e => (q.EncounterId == null || e.EncounterId == q.EncounterId) &&
                        EncounterVisible(e))
            .OrderBy(e => e.Tick)
            .ThenBy(e => e.EncounterId, StringComparer.Ordinal)
            .Select(e =>
            {
                var cloned = CloneEncounter(e);
                if (!hasObserver || cloned.DetectedBreachIds.Length == 0) return cloned;
                return cloned with
                {
                    DetectedBreachIds = cloned.DetectedBreachIds
                        .Where(bid => breaches.TryGetValue(bid, out var bv) && BreachVisible(bv))
                        .ToArray()
                };
            })
            .ToArray();

        var visBreaches = !q.IncludeHistory && q.TreatyId == null
            ? []
            : breaches.Values
                .Where(b => (q.TreatyId == null || b.TreatyId == q.TreatyId) && BreachVisible(b))
                .OrderBy(b => b.Tick)
                .ThenBy(b => b.BreachId, StringComparer.Ordinal)
                .ToArray();

        var visCohesion = cohesion.Values
            .Where(CohesionVisible)
            .Select(c => ProjectCohesionViewAt(c, asOf).View)
            .OrderBy(c => c.Scope, StringComparer.Ordinal)
            .ThenBy(c => c.ScopeId, StringComparer.Ordinal)
            .ToArray();

        bool TransitionVisible(DiplomacyTransition tr)
        {
            if (!hasObserver) return true;
            return tr.Kind switch
            {
                "treatyEstablished" or "treatyRevised" or "treatyNoticeGiven" or "treatyNoticeCancelled"
                    or "treatySuspended" or "treatyResumed" or "treatyTerminated" or "treatyExpired"
                    => treaties.TryGetValue(tr.EntityId, out var tt) && tr.Tick >= tt.CreatedTick && TreatyVisible(tt),
                "treatyBreached" or "treatyBroken"
                    => (treaties.TryGetValue(tr.EntityId, out var tb) && tr.Tick >= tb.CreatedTick && TreatyVisible(tb))
                       || (tr.SecondaryId != null && obsAffs!.Contains(tr.SecondaryId) &&
                           (!treaties.TryGetValue(tr.EntityId, out var tb2) || tr.Tick >= tb2.CreatedTick)),
                "encounterRecorded"
                    => encounters.TryGetValue(tr.EntityId, out var ee) && tr.Tick == ee.Tick && EncounterVisible(ee),
                "cohesionUpdated"
                    => (tr.SecondaryId == "actor" && q.ObserverActorId == tr.EntityId) ||
                       (tr.SecondaryId == "affiliation" && obsAffs!.Contains(tr.EntityId)),
                "postureRuleUpdated" or "postureRuleExpired"
                    => postureRules.TryGetValue(tr.EntityId, out var pr) &&
                       tr.Tick >= pr.CreatedTick &&
                       string.Equals(tr.SecondaryId, pr.ScopeId, StringComparison.Ordinal) &&
                       string.Equals(tr.SiteId, pr.Scope == "site" ? pr.ScopeId : null, StringComparison.Ordinal) &&
                       RuleVisible(pr),
                _ => false
            };
        }

        var visTrans = !q.IncludeHistory
            ? []
            : recentTransitions
                .Where(TransitionVisible)
                .Select((tr, idx) => hasObserver ? tr with { Sequence = idx + 1L } : tr)
                .ToArray();
        long outSeq = hasObserver ? recentTransitions.Count(TransitionVisible) : transitionSequence;

        return new(
            asOf, outSeq,
            hasObserver ? 0 : foldedTreaties,
            hasObserver ? 0 : foldedPostureRules,
            hasObserver ? 0 : foldedEncounters,
            hasObserver ? 0 : foldedBreaches,
            hasObserver ? 0 : foldedCohesionStates,
            hasObserver ? 0 : foldedEvents,
            visTreaties, visBreaches, visRules, visEncounters, visCohesion, visTrans);
    }

    private static string ComputeDigest(
        long tick,
        long transitionSequence,
        long foldedTreaties,
        long foldedPostureRules,
        long foldedEncounters,
        long foldedBreaches,
        long foldedCohesionStates,
        long foldedEvents,
        long foldedThroughTick,
        DiplomaticTreatyView[] treaties,
        TreatyBreachView[] breaches,
        PostureRuleView[] postureRules,
        EncounterView[] encounters,
        CohesionStateView[] cohesionStates,
        DiplomacyTransition[] recentTransitions,
        DiplomacyEventRecord[] events,
        long? foldedEncountersThroughTick = null,
        string[]? foldedWitnessedEncounterIds = null) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            CheckpointVersion, tick, transitionSequence, foldedTreaties, foldedPostureRules,
            foldedEncounters, foldedBreaches, foldedCohesionStates, foldedEvents, foldedThroughTick,
            treaties, breaches, postureRules, encounters, cohesionStates, recentTransitions, events,
            foldedEncountersThroughTick, foldedWitnessedEncounterIds
        }, EngineSession.Json))).ToLowerInvariant();

    internal (EncounterView[] Encounters, long FoldedEncounters, long FoldedThroughTick) CommunityEncounterSnapshot() =>
        (encountersByTick.Select(k => CloneEncounter(encounters[k.Id])).ToArray(), foldedEncounters, foldedEncountersThroughTick);

    internal bool IsWitnessedEncounter(string encounterId) =>
        (encounters.TryGetValue(encounterId, out var enc) && enc.WitnessActorIds.Length > 0) ||
        foldedWitnessedEncounterIds.Contains(encounterId);

    internal bool CanViewerSeeEncounter(string encounterId, string viewerId, long asOfTick) =>
        encounters.TryGetValue(encounterId, out var enc) &&
        enc.Tick <= asOfTick &&
        enc.WitnessActorIds.Length > 0 &&
        Array.BinarySearch(enc.WitnessActorIds, viewerId, StringComparer.Ordinal) >= 0;

    internal static string ComputeImageDigest(DiplomacyImage image) => ComputeDigest(
        image.Tick, image.TransitionSequence, image.FoldedTreaties, image.FoldedPostureRules,
        image.FoldedEncounters, image.FoldedBreaches, image.FoldedCohesionStates, image.FoldedEvents,
        image.FoldedThroughTick, image.Treaties, image.Breaches, image.PostureRules,
        image.Encounters, image.CohesionStates, image.RecentTransitions, image.Events,
        image.FoldedEncountersThroughTick, image.FoldedWitnessedEncounterIds);

    internal DiplomacyImage Capture()
    {
        var tArr = treaties.Values.OrderBy(t => t.TreatyId, StringComparer.Ordinal).ToArray();
        var bArr = breaches.Values.OrderBy(b => b.BreachId, StringComparer.Ordinal).ToArray();
        var rArr = postureRules.Values.OrderBy(r => r.RuleId, StringComparer.Ordinal).ToArray();
        var eArr = encounters.Values.OrderBy(e => e.EncounterId, StringComparer.Ordinal).ToArray();
        var cArr = cohesion.Values.OrderBy(c => c.Scope, StringComparer.Ordinal).ThenBy(c => c.ScopeId, StringComparer.Ordinal).ToArray();
        var rtArr = recentTransitions.ToArray();
        var evArr = eventLog.Values.OrderBy(ev => ev.EventId, StringComparer.Ordinal).ToArray();
        long? fet = foldedEncountersThroughTick >= 0 ? foldedEncountersThroughTick : null;
        string[]? fwArr = foldedWitnessedEncounterIds.Count == 0
            ? null
            : foldedWitnessedEncounterIds.Order(StringComparer.Ordinal).ToArray();
        string digest = ComputeDigest(
            Tick, transitionSequence, foldedTreaties, foldedPostureRules, foldedEncounters,
            foldedBreaches, foldedCohesionStates, foldedEvents, foldedThroughTick,
            tArr, bArr, rArr, eArr, cArr, rtArr, evArr, fet, fwArr);
        return new(
            CheckpointVersion, Tick, transitionSequence, foldedTreaties, foldedPostureRules,
            foldedEncounters, foldedBreaches, foldedCohesionStates, foldedEvents, foldedThroughTick,
            tArr, bArr, rArr, eArr, cArr, rtArr, evArr, digest, fet, fwArr);
    }

    internal static DiplomacyBook Restore(DiplomacyImage image, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(ids);
        if (image.Version != CheckpointVersion ||
            image.Tick is < 0 or > MaxTick ||
            image.TransitionSequence < 0 ||
            image.FoldedTreaties is < 0 or > MaxFolded ||
            image.FoldedPostureRules is < 0 or > MaxFolded ||
            image.FoldedEncounters is < 0 or > MaxFolded ||
            image.FoldedBreaches is < 0 or > MaxFolded ||
            image.FoldedCohesionStates is < 0 or > MaxFolded ||
            image.FoldedEvents is < 0 or > MaxFolded ||
            image.FoldedThroughTick is < -1 or > MaxTick ||
            image.FoldedThroughTick > image.Tick ||
            (image.FoldedEvents > 0) != (image.FoldedThroughTick >= 0) ||
            (image.FoldedEncounters == 0 && image.FoldedEncountersThroughTick != null) ||
            (image.FoldedEncounters > 0 && image.FoldedEncountersThroughTick is long fet && (fet < 0 || fet > MaxTick || fet > image.Tick)) ||
            (image.FoldedEncounters > 0 && image.FoldedEncountersThroughTick == null && image.FoldedWitnessedEncounterIds != null) ||
            (image.FoldedEncounters > 0 && image.Encounters?.Length != MaxEncounters) ||
            (image.FoldedEvents > 0 && image.Events?.Length != MaxEvents) ||
            image.Treaties == null || image.Treaties.Length > MaxTreaties ||
            image.Breaches == null || image.Breaches.Length > MaxBreaches ||
            image.PostureRules == null || image.PostureRules.Length > MaxPostureRules ||
            image.Encounters == null || image.Encounters.Length > MaxEncounters ||
            image.CohesionStates == null || image.CohesionStates.Length > MaxCohesionStates ||
            image.RecentTransitions == null || image.RecentTransitions.Length > MaxTransitionHistory ||
            image.Events == null || image.Events.Length > MaxEvents)
            throw new InvalidDataException("Invalid diplomacy checkpoint header.");

        string expectedDigest = ComputeDigest(
            image.Tick, image.TransitionSequence, image.FoldedTreaties, image.FoldedPostureRules,
            image.FoldedEncounters, image.FoldedBreaches, image.FoldedCohesionStates, image.FoldedEvents,
            image.FoldedThroughTick, image.Treaties, image.Breaches, image.PostureRules,
            image.Encounters, image.CohesionStates, image.RecentTransitions, image.Events,
            image.FoldedEncountersThroughTick, image.FoldedWitnessedEncounterIds);
        if (!string.Equals(image.StateDigest, expectedDigest, StringComparison.Ordinal))
            throw new InvalidDataException("Diplomacy checkpoint digest mismatch.");

        var book = new DiplomacyBook
        {
            Tick = image.Tick,
            transitionSequence = image.TransitionSequence,
            foldedTreaties = image.FoldedTreaties,
            foldedPostureRules = image.FoldedPostureRules,
            foldedEncounters = image.FoldedEncounters,
            foldedBreaches = image.FoldedBreaches,
            foldedCohesionStates = image.FoldedCohesionStates,
            foldedEvents = image.FoldedEvents,
            foldedThroughTick = image.FoldedThroughTick,
            foldedEncountersThroughTick = image.FoldedEncountersThroughTick ?? -1
        };
        if (image.FoldedWitnessedEncounterIds != null)
        {
            if (image.FoldedWitnessedEncounterIds.Length == 0 ||
                image.FoldedEncounters == 0 ||
                image.FoldedWitnessedEncounterIds.Length > image.FoldedEncounters)
                throw new InvalidDataException("Invalid folded witnessed encounter metadata in diplomacy checkpoint.");
            ValidateSortedIds(image.FoldedWitnessedEncounterIds);
            foreach (string wid in image.FoldedWitnessedEncounterIds)
                book.foldedWitnessedEncounterIds.Add(wid);
        }

        string? prevId = null;
        foreach (var t in image.Treaties)
        {
            if (t == null || !ModuleCatalog.ValidId(t.TreatyId) ||
                (prevId != null && string.CompareOrdinal(prevId, t.TreatyId) >= 0) ||
                !ValidRelation(t.Relation) ||
                t.Status is not ("active" or "notice" or "suspended" or "terminated" or "expired" or "broken") ||
                !ValidBreachPolicy(t.BreachPolicy) ||
                t.NoticeTicks is < 0 or > 1_000_000 ||
                t.CreatedTick < 0 || t.CreatedTick > t.UpdatedTick || t.UpdatedTick > image.Tick ||
                t.MemberAffiliations == null || t.MemberAffiliations.Length is < 2 or > MaxMembers ||
                t.Tags == null || t.Tags.Length > MaxTags ||
                (t.InitiatorId != null && !ModuleCatalog.ValidId(t.InitiatorId)) ||
                (t.Reason != null && (string.IsNullOrWhiteSpace(t.Reason) || t.Reason.Length > MaxReasonLength || HasControlChars(t.Reason))))
                throw new InvalidDataException("Invalid diplomatic treaty in checkpoint.");
            ValidateSortedIds(t.MemberAffiliations);
            ValidateSortedIds(t.Tags);
            bool ended = IsTreatyEnded(t);
            if ((t.EndedTick != null) != ended || (t.EndedTick is long et && (et < t.CreatedTick || et > t.UpdatedTick)))
                throw new InvalidDataException("Invalid treaty completion metadata in checkpoint.");
            if ((t.Status == "notice") != (t.NoticeEndsTick != null))
                throw new InvalidDataException("Invalid treaty notice status in checkpoint.");
            if (t.NoticeEndsTick is long nt && (nt < t.CreatedTick || nt > MaxTick || nt <= image.Tick))
                throw new InvalidDataException("Invalid treaty notice deadline in checkpoint.");
            if (t.UntilTick is long tut && (tut <= t.CreatedTick || tut > MaxTick || (!ended && tut <= image.Tick)))
                throw new InvalidDataException("Invalid treaty expiry deadline in checkpoint.");
            if (t.Status == "expired" && (t.UntilTick is not long expUt || t.EndedTick != expUt))
                throw new InvalidDataException("Expired treaty metadata mismatch in checkpoint.");
            prevId = t.TreatyId;
            book.ApplyTreatyDirect(t);
        }

        prevId = null;
        foreach (var b in image.Breaches)
        {
            if (b == null || !ModuleCatalog.ValidId(b.BreachId) ||
                (prevId != null && string.CompareOrdinal(prevId, b.BreachId) >= 0) ||
                !ModuleCatalog.ValidId(b.TreatyId) || !ModuleCatalog.ValidId(b.OffenderId) ||
                (b.VictimId != null && (!ModuleCatalog.ValidId(b.VictimId) || b.VictimId == b.OffenderId)) ||
                b.Severity is < 1 or > 100 || b.Tick < 0 || b.Tick > image.Tick ||
                !ValidBreachPolicy(b.PolicyApplied) ||
                (b.EncounterId != null && !ModuleCatalog.ValidId(b.EncounterId)) ||
                (b.EvidenceId != null && !ModuleCatalog.ValidId(b.EvidenceId)) ||
                (b.Reason != null && (string.IsNullOrWhiteSpace(b.Reason) || b.Reason.Length > MaxReasonLength || HasControlChars(b.Reason))))
                throw new InvalidDataException("Invalid treaty breach in checkpoint.");
            prevId = b.BreachId;
            book.ApplyBreachDirect(b);
        }

        prevId = null;
        foreach (var r in image.PostureRules)
        {
            if (r == null || !ModuleCatalog.ValidId(r.RuleId) ||
                (prevId != null && string.CompareOrdinal(prevId, r.RuleId) >= 0) ||
                !ValidPosture(r.DefaultPosture) || !ValidPosture(r.DisengagePosture) ||
                r.Priority is < -100_000 or > 100_000 ||
                r.MinCohesion is < 0 or > 100 || r.MaxAttritionBps is < 0 or > 10_000 ||
                r.MinMorale is < -100 or > 100 || r.MinSupplyRatioBps is < 0 or > 10_000 ||
                r.RequiredReadinessTags == null || r.RequiredReadinessTags.Length > MaxTags ||
                r.CreatedTick < 0 || r.CreatedTick > r.UpdatedTick || r.UpdatedTick > image.Tick ||
                (r.FallbackSiteId != null && !ModuleCatalog.ValidId(r.FallbackSiteId)) ||
                (r.Reason != null && (string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Length > MaxReasonLength || HasControlChars(r.Reason))))
                throw new InvalidDataException("Invalid posture rule in checkpoint.");
            try { ValidateScopeAndId(r.Scope, r.ScopeId, ids, allowGlobal: true); }
            catch (ArgumentException ex) { throw new InvalidDataException("Invalid posture rule scope in checkpoint.", ex); }
            ValidateSortedIds(r.RequiredReadinessTags);
            if ((r.EndedTick != null) == r.Active || (r.EndedTick is long ret && (ret < r.CreatedTick || ret > r.UpdatedTick)))
                throw new InvalidDataException("Invalid posture rule lifecycle metadata in checkpoint.");
            if (r.UntilTick is long rut && (rut <= r.CreatedTick || rut > MaxTick || (r.Active && rut <= image.Tick)))
                throw new InvalidDataException("Invalid posture rule deadline in checkpoint.");
            prevId = r.RuleId;
            book.ApplyRuleDirect(r);
        }

        prevId = null;
        long minEncTick = long.MaxValue;
        foreach (var e in image.Encounters)
        {
            if (e == null || !ModuleCatalog.ValidId(e.EncounterId) ||
                (prevId != null && string.CompareOrdinal(prevId, e.EncounterId) >= 0) ||
                e.Tick < 0 || e.Tick > image.Tick ||
                (image.FoldedEncounters > 0 && image.FoldedEncountersThroughTick is long encFet && e.Tick < encFet) ||
                book.foldedWitnessedEncounterIds.Contains(e.EncounterId) ||
                !ModuleCatalog.ValidId(e.Category) ||
                e.Outcome is not ("victory" or "draw" or "stalemate" or "repelled" or "withdrawn" or "aborted" or "incident") ||
                e.Sides == null || e.Sides.Length is < 2 or > MaxSides ||
                e.WitnessActorIds == null || e.WitnessActorIds.Length > MaxParticipants ||
                e.DetectedBreachIds == null || e.DetectedBreachIds.Length > MaxBreaches ||
                (e.SiteId != null && !ModuleCatalog.ValidId(e.SiteId)) ||
                (e.RegionId != null && !ModuleCatalog.ValidId(e.RegionId)) ||
                (e.Reason != null && (string.IsNullOrWhiteSpace(e.Reason) || e.Reason.Length > MaxReasonLength || HasControlChars(e.Reason))))
                throw new InvalidDataException("Invalid encounter record in checkpoint.");
            ValidateSortedIds(e.WitnessActorIds);
            ValidateSortedIds(e.DetectedBreachIds);
            foreach (string w in e.WitnessActorIds)
                if (!ids.Known(w)) throw new InvalidDataException("Unknown encounter witness actor in checkpoint.");
            string? prevAff = null;
            var seenEncParticipants = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in e.Sides)
            {
                if (s == null || !ModuleCatalog.ValidId(s.AffiliationId) ||
                    (prevAff != null && string.CompareOrdinal(prevAff, s.AffiliationId) >= 0) ||
                    s.Result is not ("win" or "loss" or "draw" or "withdrew" or "repelled" or "hold" or "incident") ||
                    s.AttritionBps is < 0 or > 10_000 || s.StrainDelta is < -100 or > 100 ||
                    s.CohesionDelta is < -100 or > 100 || s.MoraleDelta is < -200 or > 200 ||
                    (s.SideLabel != null && !ModuleCatalog.ValidId(s.SideLabel)) ||
                    s.ParticipantActorIds == null || s.ParticipantActorIds.Length > MaxParticipants)
                    throw new InvalidDataException("Invalid encounter side in checkpoint.");
                ValidateSortedIds(s.ParticipantActorIds);
                foreach (string p in s.ParticipantActorIds)
                {
                    if (!ids.Known(p)) throw new InvalidDataException("Unknown encounter participant actor in checkpoint.");
                    if (!seenEncParticipants.Add(p)) throw new InvalidDataException("Duplicate encounter participant actor across sides in checkpoint.");
                }
                prevAff = s.AffiliationId;
            }
            if (e.Tick < minEncTick) minEncTick = e.Tick;
            prevId = e.EncounterId;
            book.ApplyEncounterDirect(e);
        }
        if (image.FoldedEncounters > 0 && image.FoldedEncountersThroughTick == null)
            book.foldedEncountersThroughTick = minEncTick;

        (string Scope, string ScopeId)? prevC = null;
        foreach (var c in image.CohesionStates)
        {
            if (c == null || c.Cohesion is < 0 or > 100 || c.Morale is < -100 or > 100 ||
                c.Strain is < 0 or > 100 || c.LastAttritionBps is < 0 or > 10_000 ||
                c.RecoveryRatePerTick is < 0 or > 100 || c.StrainDecayPerTick is < 0 or > 100 ||
                c.MoraleDecayPerTick is < 0 or > 100 || c.LastUpdatedTick < 0 || c.LastUpdatedTick > image.Tick ||
                (c.LastReportedTick is long rep && (rep < 0 || rep >= c.LastUpdatedTick ||
                    (c.RecoveryRatePerTick == 0 && c.StrainDecayPerTick == 0 && c.MoraleDecayPerTick == 0))))
                throw new InvalidDataException("Invalid cohesion state in checkpoint.");
            try { ValidateScopeAndId(c.Scope, c.ScopeId, ids, allowGlobal: false); }
            catch (ArgumentException ex) { throw new InvalidDataException("Invalid cohesion state scope in checkpoint.", ex); }
            var key = (c.Scope, c.ScopeId);
            if (prevC != null && (string.CompareOrdinal(prevC.Value.Scope, key.Scope) is var sc && (sc > 0 || (sc == 0 && string.CompareOrdinal(prevC.Value.ScopeId, key.ScopeId) >= 0))))
                throw new InvalidDataException("Unsorted or duplicate cohesion state in checkpoint.");
            prevC = key;
            book.ApplyCohesionDirect(c);
        }

        long expectedRecentCount = Math.Min(image.TransitionSequence, MaxTransitionHistory);
        if (image.RecentTransitions.Length != expectedRecentCount)
            throw new InvalidDataException("Invalid diplomacy transition history length in checkpoint.");
        long expectedSeq = image.TransitionSequence - expectedRecentCount + 1;
        long prevTick = 0;
        foreach (var tv in image.RecentTransitions)
        {
            if (tv == null || tv.Sequence != expectedSeq++ || !ValidTransitionFields(tv, prevTick, image.Tick, image.TransitionSequence))
                throw new InvalidDataException("Invalid diplomacy transition entry in checkpoint.");
            prevTick = tv.Tick;
            book.recentTransitions.Add(tv);
        }

        prevId = null;
        int totalCached = 0;
        foreach (var ev in image.Events)
        {
            if (ev == null || !ModuleCatalog.ValidId(ev.EventId) ||
                (prevId != null && string.CompareOrdinal(prevId, ev.EventId) >= 0) ||
                ev.Tick < 0 || ev.Tick > image.Tick ||
                (image.FoldedEvents > 0 && ev.Tick < image.FoldedThroughTick) ||
                string.IsNullOrWhiteSpace(ev.RequestHash) ||
                ev.Kind is not ("defineTreaty" or "reportBreach" or "definePostureRule" or "setCohesion" or "recordEncounter" or "advance") ||
                (ev.Kind == "advance") != (ev.AdvanceResult != null))
                throw new InvalidDataException("Invalid diplomacy event record in checkpoint.");
            if (ev.AdvanceResult is { } ar)
            {
                if (!ar.Applied || ar.Tick != ev.Tick || ar.Transitions == null || ar.Transitions.Length > MaxTransitionHistory ||
                    ar.TransitionsCount < ar.Transitions.Length || (!ar.TransitionsPruned && ar.TransitionsCount != ar.Transitions.Length) ||
                    (ar.TransitionsPruned && ar.Transitions.Length != 0 && ar.Transitions.Length != MaxTransitionHistory))
                    throw new InvalidDataException("Invalid advance event payload in diplomacy checkpoint.");
                long prevArSeq = 0;
                long prevArTick = 0;
                foreach (var tr in ar.Transitions)
                {
                    if (tr == null || tr.Sequence <= prevArSeq || !ValidTransitionFields(tr, prevArTick, ev.Tick, image.TransitionSequence))
                        throw new InvalidDataException("Invalid cached advance transition in diplomacy checkpoint.");
                    prevArSeq = tr.Sequence;
                    prevArTick = tr.Tick;
                }
                totalCached = checked(totalCached + ar.Transitions.Length);
            }
            prevId = ev.EventId;
            book.ApplyEventDirect(ev);
        }
        if (totalCached > MaxCachedAdvanceTransitions)
            throw new InvalidDataException("Diplomacy checkpoint exceeds cached advance transition budget.");
        book.cachedAdvanceTransitionCount = totalCached;

        return book;

        static bool ValidTransitionKind(string k) => k is
            "treatyEstablished" or "treatyRevised" or "treatyNoticeGiven" or "treatyNoticeCancelled"
            or "treatySuspended" or "treatyResumed" or "treatyTerminated" or "treatyExpired"
            or "treatyBreached" or "treatyBroken"
            or "postureRuleUpdated" or "postureRuleExpired"
            or "encounterRecorded" or "cohesionUpdated";

        static bool ValidTransitionFields(DiplomacyTransition tv, long minTick, long maxTick, long maxSeq) =>
            tv.Sequence > 0 && tv.Sequence <= maxSeq &&
            tv.Tick >= minTick && tv.Tick <= maxTick &&
            ValidTransitionKind(tv.Kind) &&
            ModuleCatalog.ValidId(tv.EntityId) &&
            (tv.SecondaryId == null || ModuleCatalog.ValidId(tv.SecondaryId)) &&
            (tv.SiteId == null || ModuleCatalog.ValidId(tv.SiteId)) &&
            (tv.Detail == null || (!string.IsNullOrWhiteSpace(tv.Detail) && tv.Detail.Length <= MaxReasonLength && !HasControlChars(tv.Detail)));

        static void ValidateSortedIds(string[] values)
        {
            string? prev = null;
            foreach (string v in values)
            {
                if (string.IsNullOrWhiteSpace(v) || !ModuleCatalog.ValidId(v) ||
                    (prev != null && string.CompareOrdinal(prev, v) >= 0))
                    throw new InvalidDataException("Invalid or unsorted identifier list in diplomacy checkpoint.");
                prev = v;
            }
        }
    }
}
