using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record SensorProperty(string Key, string Value);

public sealed record SensorPolicyConfig(
    int StaleAfterTicks = 10,
    int LostAfterTicks = 30,
    int ConfidenceDecayPerTick = 2,
    int StaleConfidenceThreshold = 50,
    int LostConfidenceThreshold = 10,
    bool EnforceBehaviorVisibility = false,
    bool AllowStaleTargetSelection = false,
    bool SweepDisprovesUntrackedSightings = false);

public sealed record SensorPolicyRequest(
    string EventId,
    long Tick,
    string? AffiliationId = null,
    int? StaleAfterTicks = null,
    int? LostAfterTicks = null,
    int? ConfidenceDecayPerTick = null,
    int? StaleConfidenceThreshold = null,
    int? LostConfidenceThreshold = null,
    bool? EnforceBehaviorVisibility = null,
    bool? AllowStaleTargetSelection = null,
    bool ClearAffiliationOverride = false,
    bool? SweepDisprovesUntrackedSightings = null);

public sealed record SensorDetectionRequest(
    string EventId,
    long Tick,
    string TrackId,
    string AffiliationId,
    string Fidelity,
    int Confidence,
    string? SiteId = null,
    string? RegionId = null,
    string? SubjectId = null,
    string? SubjectKind = null,
    string? Category = null,
    string? Signature = null,
    int EstimatedCount = 1,
    string? ObserverActorId = null,
    string? Source = null,
    SensorProperty[]? Properties = null,
    string? Summary = null);

public sealed record SensorSweepRequest(
    string EventId,
    long Tick,
    string AffiliationId,
    string? SiteId = null,
    string? RegionId = null,
    string? ObserverActorId = null,
    string[]? ObservedTrackIds = null,
    string? CategoryFilter = null,
    bool IncludeLost = false,
    string? Source = null,
    string? Reason = null);

public sealed record SensorSweepResult(
    bool Applied,
    long Tick,
    string[] DisprovenTrackIds);

public sealed record SensorShareRequest(
    string EventId,
    long Tick,
    string SourceTrackId,
    string TargetTrackId,
    string FromAffiliationId,
    string ToAffiliationId,
    string? SenderActorId = null,
    string? RecipientActorId = null,
    int ConfidencePenalty = 10,
    string? Source = null);

public sealed record SensorAdvanceRequest(
    string EventId,
    long Tick);

public sealed record SensorTransitionView(
    long Sequence,
    long Tick,
    string AffiliationId,
    string TrackId,
    string PreviousState,
    string NewState,
    string Trigger,
    int Confidence,
    string? ReferenceEventId = null);

public sealed record SensorAdvanceResult(
    bool Applied,
    long Tick,
    SensorTransitionView[] Transitions);

public sealed record SensorContactView(
    string TrackId,
    string AffiliationId,
    string State,
    string Fidelity,
    int Confidence,
    int LastObservedConfidence,
    long FirstObservedTick,
    long LastObservedTick,
    long ReceivedTick,
    long LastStateChangeTick,
    int EstimatedCount,
    long Revision,
    int ObservationCount,
    int Hops,
    string Source,
    SensorProperty[] Properties,
    string? SiteId = null,
    string? RegionId = null,
    string? SubjectId = null,
    string? SubjectKind = null,
    string? Category = null,
    string? Signature = null,
    string? ObserverActorId = null,
    string? SharedFromAffiliationId = null,
    string? OriginTrackId = null,
    long? DisprovenAtTick = null,
    string? DisprovenByEventId = null,
    string? Summary = null);

public sealed record SensorContactQuery(
    string? ActorId = null,
    string? AffiliationId = null,
    long? AsOfTick = null,
    string? SiteId = null,
    string? RegionId = null,
    string? SubjectId = null,
    string? Category = null,
    string? State = null,
    int? MinConfidence = null,
    string? MinFidelity = null,
    bool IncludeLost = false,
    bool IncludeDisproven = false,
    int Limit = 128);

public sealed record SensorContactQueryResult(
    long Tick,
    long AsOfTick,
    string ScopeKind,
    string ScopeId,
    string[] Affiliations,
    SensorContactView[] Contacts);

public sealed record SensorVisibilityQuery(
    string? ActorId = null,
    string? AffiliationId = null,
    long? AsOfTick = null,
    string? TrackId = null,
    string? SubjectId = null,
    string? SiteId = null,
    string? RegionId = null,
    string? Category = null,
    bool IncludeStale = true,
    int MinConfidence = 1,
    string? MinFidelity = null);

public sealed record SensorVisibilityView(
    bool Visible,
    string Reason,
    bool OwnObservation,
    string? BestState = null,
    int BestConfidence = 0,
    string? BestFidelity = null,
    string? MatchedAffiliationId = null,
    string[]? MatchingTrackIds = null);

public sealed record AffiliationSensorPolicyView(
    string AffiliationId,
    SensorPolicyConfig Policy);

public sealed record SensorStatusQuery(
    string View = "world",
    string? ActorId = null,
    string? AffiliationId = null,
    bool IncludeHistory = false);

public sealed record SensorStatusView(
    string View,
    long Tick,
    long TransitionSequence,
    SensorPolicyConfig DefaultPolicy,
    AffiliationSensorPolicyView[] AffiliationPolicies,
    SensorContactView[] Tracks,
    SensorTransitionView[]? RecentTransitions = null)
{
    public long? FoldedSweepTicks { get; init; }
    public long? FoldedTracks { get; init; }
    public long? FoldedEvents { get; init; }
}

internal sealed record SensorPolicySpan(
    long FromTick,
    long UntilTick,
    int AnchorConfidence,
    SensorPolicyConfig Policy,
    bool StartedStale,
    long StaleSinceTick);

internal sealed record SensorActorActivityRecord(
    string ActorId,
    long LatestTick);

internal sealed record SensorTrackSavedState(
    string TrackId,
    string AffiliationId,
    string State,
    string Fidelity,
    int CurrentConfidence,
    int LastObservedConfidence,
    int ReceivedConfidence,
    long AnchorTick,
    int AnchorConfidence,
    long FirstObservedTick,
    long LastObservedTick,
    long ReceivedTick,
    long LastStateChangeTick,
    long ConfirmedSinceTick,
    bool AnchorStartedStale,
    long AnchorStaleSinceTick,
    int EstimatedCount,
    long Revision,
    int ObservationCount,
    int Hops,
    string Source,
    SensorProperty[] Properties,
    string? SiteId = null,
    string? RegionId = null,
    string? SubjectId = null,
    string? SubjectKind = null,
    string? Category = null,
    string? Signature = null,
    string? ObserverActorId = null,
    string? SharedFromAffiliationId = null,
    string? OriginTrackId = null,
    long? LostAtTick = null,
    long? DisprovenAtTick = null,
    string? DisprovenByEventId = null,
    string? DisprovenByObserverActorId = null,
    string? DisprovenBySource = null,
    string? Summary = null,
    SensorPolicySpan[]? PriorSpans = null,
    SensorPolicyConfig? TerminalPolicy = null);

internal sealed record SensorSweepCoverageRecord(
    string AffiliationId,
    string ScopeKind,
    string LocationId,
    long[] Ticks);

internal sealed record SensorEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    SensorAdvanceResult? AdvanceResult = null,
    SensorSweepResult? SweepResult = null);

internal sealed record SensorAffiliationSequenceRecord(
    string AffiliationId,
    long Sequence);

internal sealed record SensorsImage(
    long Tick,
    long TransitionSequence,
    SensorPolicyConfig DefaultPolicy,
    AffiliationSensorPolicyView[] AffiliationPolicies,
    SensorTrackSavedState[] Tracks,
    SensorSweepCoverageRecord[] SweepCoverage,
    SensorTransitionView[] RecentTransitions,
    SensorEventRecord[] Events,
    SensorActorActivityRecord[] ActorActivity,
    string Digest)
{
    public long? FoldedSweepTicks { get; init; }
    public long? FoldedTracks { get; init; }
    public long? FoldedEvents { get; init; }
    public SensorAffiliationSequenceRecord[]? AffiliationSequences { get; init; }
}

/// <summary>Affiliation-scoped epistemic sensor contact ledger with deterministic decay, sweep disproof, and zero cross-affiliation leakage.</summary>
internal sealed class SensorsBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxTrackIdLength = 240;
    internal const int MaxPolicies = 256;
    internal const int MaxTracks = 8_192;
    internal const int MaxAffiliationSequences = MaxTracks * 2;
    internal const int MaxPropertiesPerTrack = 16;
    internal const int MaxPropertyValueLength = 128;
    internal const int MaxSummaryLength = 512;
    internal const int MaxEstimatedCount = 1_000_000;
    internal const int MaxHops = 16;
    internal const int MaxObservedTrackIdsPerSweep = 64;
    internal const int MaxSweepCoverage = 4_096;
    internal const int MaxSweepTicksPerLocation = 256;
    internal const int MaxPolicySpans = 128;
    private static readonly Limit PolicyLimit = new("sensorPolicies", MaxPolicies);
    private static readonly Limit TrackLimit = new("sensorTracks", MaxTracks);
    private static readonly Limit PolicySpanLimit = new("sensorPolicyChanges", MaxPolicySpans, "track");
    internal LimitUse[] Limits() =>
    [
        PolicyLimit.Use(affiliationPolicies.Count), TrackLimit.Use(activeTracks.Count(t => !IsLostAt(t, Tick))),
        PolicySpanLimit.Fullest(activeTracks.Select(t => (t.TrackId, t.PriorSpans?.Count ?? 0)))
    ];
    internal const int MaxTransitionHistory = 1_024;
    internal const int MaxEvents = 65_536;
    internal const long MaxFoldedSensors = long.MaxValue / 2;

    internal const string TrackEvidencePrefix = "sensors/";

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web);

    private sealed class TrackRuntime
    {
        public required string TrackId;
        public required string AffiliationId;
        public required string State;
        public required string Fidelity;
        public int CurrentConfidence;
        public int LastObservedConfidence;
        public int ReceivedConfidence;
        public long AnchorTick;
        public int AnchorConfidence;
        public long FirstObservedTick;
        public long LastObservedTick;
        public long ReceivedTick;
        public long LastStateChangeTick;
        public long ConfirmedSinceTick;
        public bool AnchorStartedStale;
        public long AnchorStaleSinceTick;
        public int EstimatedCount;
        public long Revision;
        public int ObservationCount;
        public int Hops;
        public required string Source;
        public required SensorProperty[] Properties;
        public string? SiteId;
        public string? RegionId;
        public string? SubjectId;
        public string? SubjectKind;
        public string? Category;
        public string? Signature;
        public string? ObserverActorId;
        public string? SharedFromAffiliationId;
        public string? OriginTrackId;
        public long? LostAtTick;
        public long? DisprovenAtTick;
        public string? DisprovenByEventId;
        public string? DisprovenByObserverActorId;
        public string? DisprovenBySource;
        public string? Summary;
        public List<SensorPolicySpan>? PriorSpans;
        public SensorPolicyConfig? TerminalPolicy;
    }

    private sealed record ScheduledTransition(
        long Tick,
        string TrackId,
        int Phase,
        string PreviousState,
        string NewState,
        string Trigger,
        int Confidence);

    private SensorPolicyConfig defaultPolicy = new();
    private readonly Dictionary<string, SensorPolicyConfig> affiliationPolicies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackRuntime> tracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<TrackRuntime>> tracksByAffiliation = new(StringComparer.Ordinal);
    private readonly Dictionary<(string AffiliationId, string SubjectId), List<TrackRuntime>> tracksByAffSubject = new();
    private readonly HashSet<TrackRuntime> activeTracks = [];
    private readonly Dictionary<(string AffiliationId, string ScopeKind, string LocationId), List<long>> sweepCoverage = new();
    private readonly List<SensorTransitionView> recentTransitions = [];
    private readonly Dictionary<string, SensorEventRecord> eventLog = new(StringComparer.Ordinal);
    private static readonly IComparer<(long Tick, string EventId)> EventOrder =
        Comparer<(long Tick, string EventId)>.Create(static (a, b) =>
        {
            int c = a.Tick.CompareTo(b.Tick);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.EventId, b.EventId);
        });
    private readonly SortedSet<(long Tick, string EventId)> eventsByTick = new(EventOrder);
    private readonly Dictionary<string, long> affiliationSequences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> actorActivity = new(StringComparer.Ordinal);
    private long evidenceVersion;
    private long foldedSweepTicks;
    private long foldedTracks;
    private long foldedEvents;

    internal long Tick { get; private set; }
    internal long TransitionSequence { get; private set; }
    internal long EvidenceVersion => evidenceVersion;

    internal bool HasEvent(string eventId) => eventLog.ContainsKey(eventId);

    private void IncrementTransition(string affiliationId)
    {
        TransitionSequence++;
        if (affiliationSequences.TryGetValue(affiliationId, out long cur))
        {
            affiliationSequences[affiliationId] = cur + 1;
            return;
        }
        if (affiliationSequences.Count >= MaxAffiliationSequences)
        {
            string? victim = null;
            foreach (string candidate in affiliationSequences.Keys)
            {
                if (tracksByAffiliation.ContainsKey(candidate)) continue;
                bool inRecent = false;
                foreach (var tv in recentTransitions)
                {
                    if (tv.AffiliationId == candidate) { inRecent = true; break; }
                }
                if (inRecent) continue;
                if (victim == null || StringComparer.Ordinal.Compare(candidate, victim) < 0)
                    victim = candidate;
            }
            if (victim != null) affiliationSequences.Remove(victim);
        }
        affiliationSequences[affiliationId] = 1;
    }

    private void IndexSecondary(TrackRuntime t)
    {
        if (!tracksByAffiliation.TryGetValue(t.AffiliationId, out var affList))
            tracksByAffiliation[t.AffiliationId] = affList = [];
        affList.Add(t);
        if (t.SubjectId != null)
        {
            var subjKey = (t.AffiliationId, t.SubjectId);
            if (!tracksByAffSubject.TryGetValue(subjKey, out var subjList))
                tracksByAffSubject[subjKey] = subjList = [];
            subjList.Add(t);
        }
        if (t.State is "confirmed" or "stale")
            activeTracks.Add(t);
    }

    private void UnindexSecondary(TrackRuntime t)
    {
        if (tracksByAffiliation.TryGetValue(t.AffiliationId, out var affList))
        {
            affList.Remove(t);
            if (affList.Count == 0) tracksByAffiliation.Remove(t.AffiliationId);
        }
        if (t.SubjectId != null && tracksByAffSubject.TryGetValue((t.AffiliationId, t.SubjectId), out var subjList))
        {
            subjList.Remove(t);
            if (subjList.Count == 0) tracksByAffSubject.Remove((t.AffiliationId, t.SubjectId));
        }
        activeTracks.Remove(t);
    }

    private void AddTrack(TrackRuntime t)
    {
        tracks.Add(t.TrackId, t);
        IndexSecondary(t);
    }

    private void RemoveTrack(TrackRuntime t)
    {
        tracks.Remove(t.TrackId);
        UnindexSecondary(t);
    }

    private bool IsLostAt(TrackRuntime t, long atTick) =>
        ComputeTransitions(t.LastObservedTick, t.AnchorTick, t.AnchorConfidence, PolicyFor(t.AffiliationId)).Item2 <= atTick;

    private bool HasEvictableTrackAt(long atTick, string? protectedTrackId = null)
    {
        int protectedTerminal = protectedTrackId != null &&
            tracks.TryGetValue(protectedTrackId, out var pt) &&
            pt.State is "lost" or "disproven"
            ? 1 : 0;
        if (tracks.Count - activeTracks.Count - protectedTerminal > 0)
            return true;
        foreach (var t in activeTracks)
        {
            if (t.TrackId == protectedTrackId) continue;
            if (IsLostAt(t, atTick)) return true;
        }
        return false;
    }

    private TrackRuntime EvictOldestTerminalTrack(string? protectedTrackId = null)
    {
        TrackRuntime? victim = null;
        (long KeyTick, long ChangeTick, long RecvTick, string TrackId) best = default;
        foreach (var t in tracks.Values)
        {
            if (t.State is "confirmed" or "stale" || t.TrackId == protectedTrackId) continue;
            long keyTick = t.DisprovenAtTick ?? t.LostAtTick ?? t.LastStateChangeTick;
            if (victim == null ||
                keyTick < best.KeyTick ||
                (keyTick == best.KeyTick && (t.LastStateChangeTick < best.ChangeTick ||
                (t.LastStateChangeTick == best.ChangeTick && (t.ReceivedTick < best.RecvTick ||
                (t.ReceivedTick == best.RecvTick && StringComparer.Ordinal.Compare(t.TrackId, best.TrackId) < 0))))))
            {
                victim = t;
                best = (keyTick, t.LastStateChangeTick, t.ReceivedTick, t.TrackId);
            }
        }
        if (victim == null)
            throw new ArgumentException("Maximum sensor track count reached.");
        RemoveTrack(victim);
        foldedTracks++;
        return victim;
    }

    // Once something that ruled out a place is dropped, its side can count on that place again. Whoever of them knows it has to hear about it.
    private static (string Aff, HashSet<string> Sites)? CountsAgain(string aff, string? siteId, string? regionId, Func<string, IEnumerable<string>>? sitesInRegion)
    {
        HashSet<string> sites = siteId != null ? [siteId] : regionId == null || sitesInRegion == null ? [] : [.. sitesInRegion(regionId)];
        return sites.Count == 0 ? null : (aff, sites);
    }

    private static (string Aff, HashSet<string> Sites)? CountsAgain(TrackRuntime dropped, Func<string, IEnumerable<string>>? sitesInRegion) =>
        dropped.DisprovenAtTick == null || dropped.SubjectId == null ? null : CountsAgain(dropped.AffiliationId, dropped.SiteId, dropped.RegionId, sitesInRegion);

    private void RecordActorActivity(string? actorId, long atTick)
    {
        if (actorId == null) return;
        if (!actorActivity.TryGetValue(actorId, out long prev) || atTick > prev)
            actorActivity[actorId] = atTick;
    }

    internal long LatestObserverTick(string actorId) =>
        actorActivity.GetValueOrDefault(actorId, -1L);

    private static void Require([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok) throw new ArgumentException(message);
    }

    private static string RequestHash(object payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));

    private void ValidateClock(long atTick)
    {
        Require(atTick is >= 0 and <= MaxTick, "Invalid sensors tick.");
        Require(atTick >= Tick, "Sensors clock cannot move backward.");
    }

    private void EnsureEventCapacity(long targetTick)
    {
        if (eventLog.Count >= MaxEvents &&
            (foldedEvents >= MaxFoldedSensors || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= targetTick))
            throw new InvalidOperationException("Sensors event capacity reached.");
    }

    private bool CheckReplay(string eventId, string kind, string hash, out SensorEventRecord? prior)
    {
        prior = null;
        if (!eventLog.TryGetValue(eventId, out var prev)) return false;
        if (prev.Kind != kind || prev.RequestHash != hash)
            throw new InvalidOperationException("Conflicting sensors eventId replay.");
        prior = prev;
        return true;
    }

    private void RecordEvent(
        string eventId,
        long tick,
        string kind,
        string hash,
        SensorAdvanceResult? advance = null,
        SensorSweepResult? sweep = null)
    {
        if (eventLog.Count >= MaxEvents)
        {
            if (foldedEvents >= MaxFoldedSensors || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= tick)
                throw new InvalidOperationException("Sensors event capacity reached.");
            var oldest = eventsByTick.Min;
            eventsByTick.Remove(oldest);
            eventLog.Remove(oldest.EventId);
            foldedEvents++;
        }
        eventLog.Add(eventId, new(eventId, tick, kind, hash, advance, sweep));
        eventsByTick.Add((tick, eventId));
        evidenceVersion++;
    }

    private SensorPolicyConfig PolicyFor(string affiliationId) =>
        affiliationPolicies.GetValueOrDefault(affiliationId, defaultPolicy);

    private static int FidelityRank(string fidelity) => fidelity switch
    {
        "contact" => 1,
        "signature" => 2,
        "classified" => 3,
        "identified" => 4,
        _ => 0
    };

    private static int StateRank(string state) => state switch
    {
        "confirmed" => 0,
        "stale" => 1,
        "lost" => 2,
        "disproven" => 3,
        _ => 4
    };

    private static void ValidatePolicy(SensorPolicyConfig policy)
    {
        Require(policy.StaleAfterTicks is >= 1 and <= 1_000_000, "staleAfterTicks must be in 1..1000000.");
        Require(policy.LostAfterTicks is >= 2 and <= 1_000_000, "lostAfterTicks must be in 2..1000000.");
        Require(policy.LostAfterTicks > policy.StaleAfterTicks, "lostAfterTicks must exceed staleAfterTicks.");
        Require(policy.ConfidenceDecayPerTick is >= 0 and <= 100, "confidenceDecayPerTick must be in 0..100.");
        Require(policy.LostConfidenceThreshold is >= 0 and <= 98, "lostConfidenceThreshold must be in 0..98.");
        Require(policy.StaleConfidenceThreshold is >= 1 and <= 99, "staleConfidenceThreshold must be in 1..99.");
        Require(policy.LostConfidenceThreshold < policy.StaleConfidenceThreshold,
            "lostConfidenceThreshold must be strictly less than staleConfidenceThreshold.");
    }

    private static void CheckTrackId(string trackId, string paramName)
    {
        ModuleCatalog.CheckId(trackId, paramName);
        Require(trackId.Length <= MaxTrackIdLength, $"{paramName} cannot exceed {MaxTrackIdLength} characters.");
    }

    private static void ValidateFidelityFields(
        string fidelity,
        string? subjectId,
        string? subjectKind,
        string? category,
        string? signature,
        out string? normalizedSubjectKind)
    {
        Require(FidelityRank(fidelity) > 0, "Fidelity must be contact, signature, classified, or identified.");
        normalizedSubjectKind = null;
        if (fidelity == "identified")
        {
            Require(subjectId != null, "Identified fidelity requires subjectId.");
            ModuleCatalog.CheckId(subjectId, "subjectId");
            normalizedSubjectKind = subjectKind ?? "entity";
            Require(normalizedSubjectKind is "actor" or "target" or "entity",
                "subjectKind must be actor, target, or entity.");
        }
        else
        {
            Require(subjectId == null && subjectKind == null,
                "subjectId and subjectKind are only permitted when fidelity is identified.");
        }

        if (fidelity == "classified")
        {
            Require(category != null, "Classified fidelity requires category.");
        }
        else if (fidelity is "contact" or "signature")
        {
            Require(category == null, "category is only permitted for classified or identified fidelity.");
        }
        if (category != null) ModuleCatalog.CheckId(category, "category");

        if (fidelity == "signature")
        {
            Require(signature != null, "Signature fidelity requires signature.");
        }
        else if (fidelity == "contact")
        {
            Require(signature == null, "signature is not permitted for contact fidelity.");
        }
        if (signature != null) ModuleCatalog.CheckId(signature, "signature");
    }

    private static SensorProperty[] NormalizeProperties(SensorProperty[]? input)
    {
        if (input == null || input.Length == 0) return [];
        Require(input.Length <= MaxPropertiesPerTrack, $"At most {MaxPropertiesPerTrack} track properties permitted.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var copy = new SensorProperty[input.Length];
        for (int i = 0; i < input.Length; i++)
        {
            var p = input[i];
            ArgumentNullException.ThrowIfNull(p);
            ModuleCatalog.CheckId(p.Key, "property.key");
            Require(!string.IsNullOrWhiteSpace(p.Value) && p.Value.Length <= MaxPropertyValueLength,
                $"Property value must be 1..{MaxPropertyValueLength} non-whitespace characters.");
            Require(keys.Add(p.Key), $"Duplicate property key '{p.Key}'.");
            copy[i] = p;
        }
        Array.Sort(copy, static (a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
        return copy;
    }

    private static void ValidateActorWithAffiliation(
        string? actorId,
        string affiliationId,
        string paramName,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        if (actorId == null) return;
        ModuleCatalog.CheckId(actorId, paramName);
        var affs = ids.AffiliationsUnsafe(actorId);
        Require(affs != null, $"Unknown {paramName} '{actorId}'.");
        Require(!isDeparted(actorId), $"Departed {paramName} '{actorId}' cannot act for sensors.");
        Require(Array.BinarySearch(affs, affiliationId, StringComparer.Ordinal) >= 0,
            $"{paramName} '{actorId}' does not hold affiliation '{affiliationId}'.");
    }

    private static int ConfidenceAt(long anchorTick, int anchorConfidence, int decayPerTick, long atTick)
    {
        if (atTick <= anchorTick || decayPerTick == 0) return anchorConfidence;
        long lost = (atTick - anchorTick) * (long)decayPerTick;
        return lost >= anchorConfidence ? 0 : anchorConfidence - (int)lost;
    }

    private static (long TStale, long TLost, bool StaleByAge, bool LostByAge) ComputeTransitions(
        long lastObservedTick, long anchorTick, int anchorConfidence, SensorPolicyConfig p)
    {
        long tAgeStale = lastObservedTick + p.StaleAfterTicks;
        long tConfStale;
        if (p.ConfidenceDecayPerTick == 0)
        {
            tConfStale = anchorConfidence <= p.StaleConfidenceThreshold ? anchorTick : long.MaxValue;
        }
        else if (anchorConfidence <= p.StaleConfidenceThreshold)
        {
            tConfStale = anchorTick;
        }
        else
        {
            tConfStale = anchorTick + ((long)anchorConfidence - p.StaleConfidenceThreshold + p.ConfidenceDecayPerTick - 1L) / p.ConfidenceDecayPerTick;
        }

        long tAgeLost = lastObservedTick + p.LostAfterTicks;
        long tConfLost;
        if (p.ConfidenceDecayPerTick == 0)
        {
            tConfLost = anchorConfidence <= p.LostConfidenceThreshold ? anchorTick : long.MaxValue;
        }
        else if (anchorConfidence <= p.LostConfidenceThreshold)
        {
            tConfLost = anchorTick;
        }
        else
        {
            tConfLost = anchorTick + ((long)anchorConfidence - p.LostConfidenceThreshold + p.ConfidenceDecayPerTick - 1L) / p.ConfidenceDecayPerTick;
        }

        long tStale = Math.Min(tAgeStale, tConfStale);
        long tLost = Math.Min(tAgeLost, tConfLost);
        return (tStale, tLost, tAgeStale <= tConfStale, tAgeLost <= tConfLost);
    }

    private (string State, int Confidence, long LastStateChangeTick) EvaluateTrackAt(
        TrackRuntime t, SensorPolicyConfig policy, long asOfTick)
    {
        if (t.DisprovenAtTick is long disprovenTick && disprovenTick <= asOfTick)
            return ("disproven", 0, disprovenTick);

        if (t.LostAtTick is long lostTick && lostTick <= asOfTick)
            return ("lost", 0, lostTick);

        long segFrom = t.AnchorTick;
        int segConf = t.AnchorConfidence;
        SensorPolicyConfig segPolicy = t.TerminalPolicy ?? policy;
        bool startedStale = t.AnchorStartedStale;
        long staleSinceTick = t.AnchorStaleSinceTick;

        if (asOfTick < t.AnchorTick && t.PriorSpans != null)
        {
            for (int i = 0; i < t.PriorSpans.Count; i++)
            {
                var span = t.PriorSpans[i];
                if (asOfTick >= span.FromTick && asOfTick < span.UntilTick)
                {
                    segFrom = span.FromTick;
                    segConf = span.AnchorConfidence;
                    segPolicy = span.Policy;
                    startedStale = span.StartedStale;
                    staleSinceTick = span.StaleSinceTick;
                    break;
                }
            }
        }

        var (tStale, tLost, _, _) = ComputeTransitions(t.LastObservedTick, segFrom, segConf, segPolicy);
        if (tLost <= asOfTick)
            return ("lost", 0, tLost);

        int conf = ConfidenceAt(segFrom, segConf, segPolicy.ConfidenceDecayPerTick, asOfTick);
        if (startedStale)
            return ("stale", conf, staleSinceTick);

        if (tStale <= asOfTick)
            return ("stale", conf, tStale);

        return ("confirmed", conf, t.ConfirmedSinceTick);
    }

    private void AppendRecentTransition(SensorTransitionView tv)
    {
        if (recentTransitions.Count >= MaxTransitionHistory)
            recentTransitions.RemoveAt(0);
        recentTransitions.Add(tv);
    }

    private static void AppendResultTransition(List<SensorTransitionView> results, SensorTransitionView tv)
    {
        if (results.Count >= MaxTransitionHistory)
            results.RemoveAt(0);
        results.Add(tv);
    }

    private static void AddWakeLocation(
        HashSet<string> wakeSites, ref bool wakeAllSites, string? siteId, string? regionId, Func<string, IEnumerable<string>>? sitesInRegion)
    {
        if (siteId != null)
            wakeSites.Add(siteId);
        else if (regionId != null)
        {
            if (sitesInRegion != null)
            {
                foreach (string boundSite in sitesInRegion(regionId))
                    wakeSites.Add(boundSite);
            }
            else
            {
                wakeAllSites = true;
            }
        }
    }

    private List<SensorTransitionView> AdvanceTo(
        long targetTick,
        HashSet<string> affectedAffiliationsOut,
        HashSet<string> wakeSitesOut,
        ref bool wakeAllSitesOut,
        Func<string, IEnumerable<string>>? sitesInRegion = null)
    {
        var transitions = new List<SensorTransitionView>();
        if (targetTick <= Tick) return transitions;

        var scheduled = new List<ScheduledTransition>();
        foreach (var t in activeTracks)
        {
            var policy = PolicyFor(t.AffiliationId);
            var (tStale, tLost, staleByAge, lostByAge) = ComputeTransitions(
                t.LastObservedTick, t.AnchorTick, t.AnchorConfidence, policy);

            bool crossesStale = t.State == "confirmed" && tStale > Tick && tStale <= targetTick && tStale < tLost;
            if (crossesStale)
            {
                int staleConf = ConfidenceAt(t.AnchorTick, t.AnchorConfidence, policy.ConfidenceDecayPerTick, tStale);
                scheduled.Add(new(tStale, t.TrackId, 0, "confirmed", "stale", staleByAge ? "age" : "confidence", staleConf));
            }
            if (tLost > Tick && tLost <= targetTick)
            {
                string prev = crossesStale ? "stale" : t.State;
                scheduled.Add(new(tLost, t.TrackId, 1, prev, "lost", lostByAge ? "age" : "confidence", 0));
            }
        }

        if (scheduled.Count > 0)
        {
            scheduled.Sort(static (a, b) =>
            {
                int cmp = a.Tick.CompareTo(b.Tick);
                if (cmp != 0) return cmp;
                cmp = StringComparer.Ordinal.Compare(a.TrackId, b.TrackId);
                return cmp != 0 ? cmp : a.Phase.CompareTo(b.Phase);
            });

            foreach (var ev in scheduled)
            {
                var t = tracks[ev.TrackId];
                t.State = ev.NewState;
                t.LastStateChangeTick = ev.Tick;
                if (ev.NewState == "lost")
                {
                    t.LostAtTick = ev.Tick;
                    t.TerminalPolicy = PolicyFor(t.AffiliationId);
                    activeTracks.Remove(t);
                }
                t.CurrentConfidence = ev.Confidence;
                IncrementTransition(t.AffiliationId);
                var tv = new SensorTransitionView(
                    TransitionSequence, ev.Tick, t.AffiliationId, t.TrackId, ev.PreviousState, ev.NewState, ev.Trigger, ev.Confidence);
                AppendRecentTransition(tv);
                AppendResultTransition(transitions, tv);
                affectedAffiliationsOut.Add(t.AffiliationId);
                AddWakeLocation(wakeSitesOut, ref wakeAllSitesOut, t.SiteId, t.RegionId, sitesInRegion);
            }
        }

        foreach (var t in activeTracks)
        {
            var policy = PolicyFor(t.AffiliationId);
            t.CurrentConfidence = ConfidenceAt(t.AnchorTick, t.AnchorConfidence, policy.ConfidenceDecayPerTick, targetTick);
        }

        Tick = targetTick;
        return transitions;
    }

    internal bool SetPolicy(
        SensorPolicyRequest req,
        Func<string, IEnumerable<string>>? sitesInRegion,
        out List<SensorTransitionView> transitions,
        out HashSet<string> affectedAffiliations,
        out HashSet<string> wakeSites,
        out bool wakeAllSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        if (req.AffiliationId != null) ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        Require(!(req.ClearAffiliationOverride && req.AffiliationId == null),
            "clearAffiliationOverride requires affiliationId.");
        Require(!(req.ClearAffiliationOverride && (
            req.StaleAfterTicks != null || req.LostAfterTicks != null || req.ConfidenceDecayPerTick != null ||
            req.StaleConfidenceThreshold != null || req.LostConfidenceThreshold != null ||
            req.EnforceBehaviorVisibility != null || req.AllowStaleTargetSelection != null ||
            req.SweepDisprovesUntrackedSightings != null)),
            "Cannot both clear and set affiliation policy fields.");
        transitions = [];
        affectedAffiliations = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        wakeAllSites = false;

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "setPolicy", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);

        SensorPolicyConfig candidate;
        if (req.ClearAffiliationOverride)
        {
            Require(affiliationPolicies.ContainsKey(req.AffiliationId!),
                $"No override policy exists for affiliation '{req.AffiliationId}'.");
            candidate = defaultPolicy;
        }
        else
        {
            var basePolicy = req.AffiliationId != null ? PolicyFor(req.AffiliationId) : defaultPolicy;
            candidate = new SensorPolicyConfig(
                req.StaleAfterTicks ?? basePolicy.StaleAfterTicks,
                req.LostAfterTicks ?? basePolicy.LostAfterTicks,
                req.ConfidenceDecayPerTick ?? basePolicy.ConfidenceDecayPerTick,
                req.StaleConfidenceThreshold ?? basePolicy.StaleConfidenceThreshold,
                req.LostConfidenceThreshold ?? basePolicy.LostConfidenceThreshold,
                req.EnforceBehaviorVisibility ?? basePolicy.EnforceBehaviorVisibility,
                req.AllowStaleTargetSelection ?? basePolicy.AllowStaleTargetSelection,
                req.SweepDisprovesUntrackedSightings ?? basePolicy.SweepDisprovesUntrackedSightings);
            ValidatePolicy(candidate);
            if (req.AffiliationId != null && !affiliationPolicies.ContainsKey(req.AffiliationId))
                PolicyLimit.Require(affiliationPolicies.Count);
        }

        foreach (var t in activeTracks)
        {
            bool willBeAffected = req.AffiliationId == null
                ? !affiliationPolicies.ContainsKey(t.AffiliationId)
                : t.AffiliationId == req.AffiliationId;
            if (!willBeAffected || req.Tick <= t.AnchorTick) continue;
            var curPol = PolicyFor(t.AffiliationId);
            var (_, curLost, _, _) = ComputeTransitions(t.LastObservedTick, t.AnchorTick, t.AnchorConfidence, curPol);
            if (curLost <= req.Tick) continue;
            PolicySpanLimit.Require(t.PriorSpans?.Count ?? 0, t.TrackId);
        }

        var prevDefaultPolicy = defaultPolicy;
        var prevAffPolicies = new Dictionary<string, SensorPolicyConfig>(affiliationPolicies, StringComparer.Ordinal);

        transitions = AdvanceTo(req.Tick, affectedAffiliations, wakeSites, ref wakeAllSites, sitesInRegion);

        bool globalGatingChanged = req.AffiliationId == null && (
            candidate.EnforceBehaviorVisibility != defaultPolicy.EnforceBehaviorVisibility ||
            candidate.AllowStaleTargetSelection != defaultPolicy.AllowStaleTargetSelection ||
            candidate.SweepDisprovesUntrackedSightings != defaultPolicy.SweepDisprovesUntrackedSightings);
        bool affGatingChanged = req.AffiliationId != null && (
            candidate.EnforceBehaviorVisibility != PolicyFor(req.AffiliationId).EnforceBehaviorVisibility ||
            candidate.AllowStaleTargetSelection != PolicyFor(req.AffiliationId).AllowStaleTargetSelection ||
            candidate.SweepDisprovesUntrackedSightings != PolicyFor(req.AffiliationId).SweepDisprovesUntrackedSightings);
        if (globalGatingChanged || affGatingChanged) wakeAllSites = true;

        if (req.AffiliationId == null)
        {
            defaultPolicy = candidate;
        }
        else if (req.ClearAffiliationOverride)
        {
            affiliationPolicies.Remove(req.AffiliationId);
            affectedAffiliations.Add(req.AffiliationId);
        }
        else
        {
            affiliationPolicies[req.AffiliationId] = candidate;
            affectedAffiliations.Add(req.AffiliationId);
        }

        if (globalGatingChanged)
        {
            // If all they have is sweeps, only whether those count makes a difference. Whoever has a policy of their own keeps it.
            var changed = tracksByAffiliation.Keys.AsEnumerable();
            if (candidate.SweepDisprovesUntrackedSightings != prevDefaultPolicy.SweepDisprovesUntrackedSightings)
                changed = changed.Concat(sweepCoverage.Keys.Select(k => k.AffiliationId));
            affectedAffiliations.UnionWith(changed.Where(aff => !affiliationPolicies.ContainsKey(aff)));
        }

        foreach (var t in activeTracks.OrderBy(x => x.TrackId, StringComparer.Ordinal).ToArray())
        {
            bool affected = req.AffiliationId == null
                ? !affiliationPolicies.ContainsKey(t.AffiliationId)
                : t.AffiliationId == req.AffiliationId;
            if (!affected) continue;

            var prevPol = prevAffPolicies.GetValueOrDefault(t.AffiliationId, prevDefaultPolicy);
            if (req.Tick > t.AnchorTick)
            {
                t.PriorSpans ??= [];
                t.PriorSpans.Add(new SensorPolicySpan(
                    t.AnchorTick, req.Tick, t.AnchorConfidence, prevPol,
                    t.AnchorStartedStale, t.AnchorStaleSinceTick));
            }

            bool startedStale = t.State == "stale";
            long staleSince = startedStale
                ? (t.AnchorStartedStale ? t.AnchorStaleSinceTick : t.LastStateChangeTick)
                : -1;

            var policy = PolicyFor(t.AffiliationId);
            t.AnchorTick = req.Tick;
            t.AnchorConfidence = t.CurrentConfidence;
            t.AnchorStartedStale = startedStale;
            t.AnchorStaleSinceTick = staleSince;

            var (tStale, tLost, _, _) = ComputeTransitions(
                t.LastObservedTick, t.AnchorTick, t.AnchorConfidence, policy);

            if (tLost <= req.Tick)
            {
                string prev = t.State;
                t.State = "lost";
                t.CurrentConfidence = 0;
                t.LastStateChangeTick = req.Tick;
                t.LostAtTick = req.Tick;
                t.TerminalPolicy = policy;
                activeTracks.Remove(t);
                IncrementTransition(t.AffiliationId);
                var tv = new SensorTransitionView(
                    TransitionSequence, req.Tick, t.AffiliationId, t.TrackId, prev, "lost", "policy", 0, req.EventId);
                AppendRecentTransition(tv);
                AppendResultTransition(transitions, tv);
                affectedAffiliations.Add(t.AffiliationId);
                AddWakeLocation(wakeSites, ref wakeAllSites, t.SiteId, t.RegionId, sitesInRegion);
            }
            else if (t.State == "confirmed" && tStale <= req.Tick)
            {
                t.State = "stale";
                t.LastStateChangeTick = req.Tick;
                t.AnchorStartedStale = true;
                t.AnchorStaleSinceTick = req.Tick;
                IncrementTransition(t.AffiliationId);
                var tv = new SensorTransitionView(
                    TransitionSequence, req.Tick, t.AffiliationId, t.TrackId, "confirmed", "stale", "policy", t.CurrentConfidence, req.EventId);
                AppendRecentTransition(tv);
                AppendResultTransition(transitions, tv);
                affectedAffiliations.Add(t.AffiliationId);
                AddWakeLocation(wakeSites, ref wakeAllSites, t.SiteId, t.RegionId, sitesInRegion);
            }
            else if (globalGatingChanged || affGatingChanged)
            {
                AddWakeLocation(wakeSites, ref wakeAllSites, t.SiteId, t.RegionId, sitesInRegion);
            }
        }

        RecordEvent(req.EventId, req.Tick, "setPolicy", hash);
        return true;
    }

    internal bool ReportDetection(
        SensorDetectionRequest req,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        Func<string, bool>? hasRegion,
        Func<string, string?>? siteToRegion,
        Func<string, IEnumerable<string>>? sitesInRegion,
        out List<SensorTransitionView> transitions,
        out HashSet<string> affectedAffiliations,
        out HashSet<string> wakeSites,
        out bool wakeAllSites,
        out (string Aff, HashSet<string> Sites)? countsAgain)
    {
        ArgumentNullException.ThrowIfNull(req);
        countsAgain = null;
        ModuleCatalog.CheckId(req.EventId, "eventId");
        CheckTrackId(req.TrackId, "trackId");
        ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");
        if (req.RegionId != null) ModuleCatalog.CheckId(req.RegionId, "regionId");
        if (req.Source != null) ModuleCatalog.CheckId(req.Source, "source");
        transitions = [];
        affectedAffiliations = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        wakeAllSites = false;

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "detect", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(req.Confidence is >= 1 and <= 100, "Sensor detection confidence must be in 1..100.");
        Require(req.EstimatedCount is >= 1 and <= MaxEstimatedCount, $"estimatedCount must be in 1..{MaxEstimatedCount}.");
        Require(req.SiteId != null || req.RegionId != null, "Supply siteId or regionId on sensor detection.");
        if (req.Summary != null)
            Require(!string.IsNullOrWhiteSpace(req.Summary) && req.Summary.Length <= MaxSummaryLength,
                $"Summary must be 1..{MaxSummaryLength} non-whitespace characters.");

        ValidateFidelityFields(req.Fidelity, req.SubjectId, req.SubjectKind, req.Category, req.Signature, out string? subjectKind);
        var props = NormalizeProperties(req.Properties);
        ValidateActorWithAffiliation(req.ObserverActorId, req.AffiliationId, "observerActorId", ids, isDeparted);

        if (hasRegion != null && req.RegionId != null)
            Require(hasRegion(req.RegionId), $"Unknown region '{req.RegionId}'.");
        if (siteToRegion != null && req.SiteId != null && req.RegionId != null)
        {
            string? boundRegion = siteToRegion(req.SiteId);
            Require(boundRegion == req.RegionId,
                boundRegion == null
                    ? $"Site '{req.SiteId}' is not bound to region '{req.RegionId}'."
                    : $"Site '{req.SiteId}' is bound to region '{boundRegion}', not '{req.RegionId}'.");
        }

        TrackRuntime? existing = tracks.GetValueOrDefault(req.TrackId);
        if (existing != null)
        {
            if (existing.AffiliationId != req.AffiliationId)
                throw new InvalidOperationException("Cannot overwrite a track owned by another affiliation.");
        }
        else if (tracks.Count >= MaxTracks)
        {
            if (foldedTracks >= MaxFoldedSensors || !HasEvictableTrackAt(req.Tick)) TrackLimit.Require(tracks.Count);
        }

        transitions = AdvanceTo(req.Tick, affectedAffiliations, wakeSites, ref wakeAllSites, sitesInRegion);

        var policy = PolicyFor(req.AffiliationId);
        string src = req.Source ?? req.ObserverActorId ?? req.AffiliationId;
        var (tStale, tLost, _, _) = ComputeTransitions(req.Tick, req.Tick, req.Confidence, policy);
        string nextState = tLost <= req.Tick ? "lost" : tStale <= req.Tick ? "stale" : "confirmed";
        int curConf = nextState == "lost" ? 0 : req.Confidence;

        if (existing == null)
        {
            if (tracks.Count >= MaxTracks)
                countsAgain = CountsAgain(EvictOldestTerminalTrack(), sitesInRegion);
            var created = new TrackRuntime
            {
                TrackId = req.TrackId,
                AffiliationId = req.AffiliationId,
                State = nextState,
                Fidelity = req.Fidelity,
                CurrentConfidence = curConf,
                LastObservedConfidence = req.Confidence,
                ReceivedConfidence = req.Confidence,
                AnchorTick = req.Tick,
                AnchorConfidence = req.Confidence,
                FirstObservedTick = req.Tick,
                LastObservedTick = req.Tick,
                ReceivedTick = req.Tick,
                LastStateChangeTick = req.Tick,
                ConfirmedSinceTick = nextState == "confirmed" ? req.Tick : -1,
                AnchorStartedStale = nextState == "stale",
                AnchorStaleSinceTick = nextState == "stale" ? req.Tick : -1,
                EstimatedCount = req.EstimatedCount,
                Revision = 1,
                ObservationCount = 1,
                Hops = 0,
                Source = src,
                Properties = props,
                SiteId = req.SiteId,
                RegionId = req.RegionId,
                SubjectId = req.SubjectId,
                SubjectKind = subjectKind,
                Category = req.Category,
                Signature = req.Signature,
                ObserverActorId = req.ObserverActorId,
                SharedFromAffiliationId = null,
                OriginTrackId = null,
                LostAtTick = nextState == "lost" ? req.Tick : null,
                DisprovenAtTick = null,
                DisprovenByEventId = null,
                DisprovenByObserverActorId = null,
                DisprovenBySource = null,
                Summary = req.Summary,
                PriorSpans = null,
                TerminalPolicy = nextState == "lost" ? policy : null
            };
            AddTrack(created);
            IncrementTransition(req.AffiliationId);
            var tv = new SensorTransitionView(
                TransitionSequence, req.Tick, req.AffiliationId, req.TrackId, "none", nextState, "detection", curConf, req.EventId);
            AppendRecentTransition(tv);
            AppendResultTransition(transitions, tv);
        }
        else
        {
            string prevState = existing.State;
            string? oldSite = existing.SiteId;
            string? oldRegion = existing.RegionId;
            UnindexSecondary(existing);
            existing.State = nextState;
            existing.Fidelity = req.Fidelity;
            existing.CurrentConfidence = curConf;
            existing.LastObservedConfidence = req.Confidence;
            existing.ReceivedConfidence = req.Confidence;
            existing.AnchorTick = req.Tick;
            existing.AnchorConfidence = req.Confidence;
            existing.LastObservedTick = req.Tick;
            existing.ReceivedTick = req.Tick;
            existing.ConfirmedSinceTick = nextState == "confirmed"
                ? (prevState == "confirmed" ? existing.ConfirmedSinceTick : req.Tick)
                : -1;
            existing.LastStateChangeTick = nextState == "confirmed"
                ? existing.ConfirmedSinceTick
                : req.Tick;
            existing.AnchorStartedStale = nextState == "stale";
            existing.AnchorStaleSinceTick = nextState == "stale" ? req.Tick : -1;
            existing.EstimatedCount = req.EstimatedCount;
            existing.Revision++;
            existing.ObservationCount++;
            existing.Hops = 0;
            existing.Source = src;
            existing.Properties = props;
            existing.SiteId = req.SiteId;
            existing.RegionId = req.RegionId;
            existing.SubjectId = req.SubjectId;
            existing.SubjectKind = subjectKind;
            existing.Category = req.Category;
            existing.Signature = req.Signature;
            existing.ObserverActorId = req.ObserverActorId;
            existing.SharedFromAffiliationId = null;
            existing.OriginTrackId = null;
            existing.LostAtTick = nextState == "lost" ? req.Tick : null;
            existing.DisprovenAtTick = null;
            existing.DisprovenByEventId = null;
            existing.DisprovenByObserverActorId = null;
            existing.DisprovenBySource = null;
            existing.Summary = req.Summary;
            existing.PriorSpans = null;
            existing.TerminalPolicy = nextState == "lost" ? policy : null;
            IndexSecondary(existing);
            if (prevState != nextState)
            {
                IncrementTransition(req.AffiliationId);
                var tv = new SensorTransitionView(
                    TransitionSequence, req.Tick, req.AffiliationId, req.TrackId, prevState, nextState, "detection", curConf, req.EventId);
                AppendRecentTransition(tv);
                AppendResultTransition(transitions, tv);
            }
            AddWakeLocation(wakeSites, ref wakeAllSites, oldSite, oldRegion, sitesInRegion);
        }

        RecordActorActivity(req.ObserverActorId, req.Tick);
        affectedAffiliations.Add(req.AffiliationId);
        AddWakeLocation(wakeSites, ref wakeAllSites, req.SiteId, req.RegionId, sitesInRegion);
        RecordEvent(req.EventId, req.Tick, "detect", hash);
        return true;
    }

    internal SensorSweepResult ReportSweep(
        SensorSweepRequest req,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        Func<string, bool>? hasRegion,
        Func<string, string?>? siteToRegion,
        Func<string, IEnumerable<string>>? sitesInRegion,
        out List<SensorTransitionView> transitions,
        out HashSet<string> affectedAffiliations,
        out HashSet<string> wakeSites,
        out bool wakeAllSites,
        out (string Aff, HashSet<string> Sites)? countsAgain)
    {
        ArgumentNullException.ThrowIfNull(req);
        countsAgain = null;
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");
        if (req.RegionId != null) ModuleCatalog.CheckId(req.RegionId, "regionId");
        if (req.CategoryFilter != null) ModuleCatalog.CheckId(req.CategoryFilter, "categoryFilter");
        if (req.Source != null) ModuleCatalog.CheckId(req.Source, "source");
        if (req.Reason != null)
            Require(!string.IsNullOrWhiteSpace(req.Reason) && req.Reason.Length <= 256, "Invalid sweep reason.");
        transitions = [];
        affectedAffiliations = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        wakeAllSites = false;

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "sweep", hash, out var prior))
            return prior!.SweepResult! with { Applied = false, DisprovenTrackIds = [.. prior.SweepResult.DisprovenTrackIds] };

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(req.SiteId != null || req.RegionId != null, "Supply siteId or regionId on area sweep.");
        ValidateActorWithAffiliation(req.ObserverActorId, req.AffiliationId, "observerActorId", ids, isDeparted);

        if (hasRegion != null && req.RegionId != null)
            Require(hasRegion(req.RegionId), $"Unknown region '{req.RegionId}'.");
        if (siteToRegion != null && req.SiteId != null && req.RegionId != null)
        {
            string? boundRegion = siteToRegion(req.SiteId);
            Require(boundRegion == req.RegionId,
                boundRegion == null
                    ? $"Site '{req.SiteId}' is not bound to region '{req.RegionId}'."
                    : $"Site '{req.SiteId}' is bound to region '{boundRegion}', not '{req.RegionId}'.");
        }

        var observedSet = new HashSet<string>(StringComparer.Ordinal);
        if (req.ObservedTrackIds != null)
        {
            Require(req.ObservedTrackIds.Length <= MaxObservedTrackIdsPerSweep,
                $"At most {MaxObservedTrackIdsPerSweep} observedTrackIds permitted per sweep.");
            foreach (string tid in req.ObservedTrackIds)
            {
                CheckTrackId(tid, "observedTrackIds");
                Require(observedSet.Add(tid), $"Duplicate trackId '{tid}' in observedTrackIds.");
            }
        }

        (string Aff, string Scope, string Loc)? evictSweepKey = null;
        if (req.CategoryFilter == null)
        {
            var covKey = req.SiteId != null
                ? (req.AffiliationId, "site", req.SiteId)
                : (req.AffiliationId, "region", req.RegionId!);
            if (!sweepCoverage.TryGetValue(covKey, out var covList))
            {
                if (sweepCoverage.Count >= MaxSweepCoverage)
                {
                    long bestLast = long.MaxValue;
                    int bestLen = 0;
                    (string Aff, string Scope, string Loc) bestKey = default;
                    foreach (var kv in sweepCoverage)
                    {
                        long last = kv.Value[^1];
                        if (evictSweepKey == null || last < bestLast ||
                            (last == bestLast && (StringComparer.Ordinal.Compare(kv.Key.AffiliationId, bestKey.Aff) < 0 ||
                            (kv.Key.AffiliationId == bestKey.Aff && (StringComparer.Ordinal.Compare(kv.Key.ScopeKind, bestKey.Scope) < 0 ||
                            (kv.Key.ScopeKind == bestKey.Scope && StringComparer.Ordinal.Compare(kv.Key.LocationId, bestKey.Loc) < 0))))))
                        {
                            evictSweepKey = kv.Key;
                            bestKey = kv.Key;
                            bestLast = last;
                            bestLen = kv.Value.Count;
                        }
                    }
                    Require(foldedSweepTicks <= MaxFoldedSensors - bestLen, "Maximum sensor sweep coverage limit reached.");
                }
            }
            else if ((covList.Count == 0 || covList[^1] < req.Tick) && covList.Count >= MaxSweepTicksPerLocation)
            {
                Require(foldedSweepTicks < MaxFoldedSensors,
                    $"Maximum sweep history ticks ({MaxSweepTicksPerLocation}) reached for location.");
            }
        }

        transitions = AdvanceTo(req.Tick, affectedAffiliations, wakeSites, ref wakeAllSites, sitesInRegion);

        string sweepSrc = req.Source ?? req.ObserverActorId ?? req.AffiliationId;
        var disproven = new List<string>();
        if (tracksByAffiliation.TryGetValue(req.AffiliationId, out var affTracks))
        {
            foreach (var t in affTracks.OrderBy(x => x.TrackId, StringComparer.Ordinal).ToArray())
            {
                if (t.State is not ("confirmed" or "stale") && !(req.IncludeLost && t.State == "lost")) continue;
                if (observedSet.Contains(t.TrackId)) continue;
                if (req.CategoryFilter != null && t.Category != req.CategoryFilter) continue;

                bool matchesLocation = req.SiteId != null
                    ? t.SiteId == req.SiteId
                    : (t.RegionId == req.RegionId || (t.SiteId != null && siteToRegion?.Invoke(t.SiteId) == req.RegionId));
                if (!matchesLocation) continue;

                string prev = t.State;
                t.State = "disproven";
                t.CurrentConfidence = 0;
                t.LastStateChangeTick = req.Tick;
                t.DisprovenAtTick = req.Tick;
                t.DisprovenByEventId = req.EventId;
                t.DisprovenByObserverActorId = req.ObserverActorId;
                t.DisprovenBySource = sweepSrc;
                t.TerminalPolicy ??= PolicyFor(t.AffiliationId);
                activeTracks.Remove(t);
                IncrementTransition(t.AffiliationId);
                var tv = new SensorTransitionView(
                    TransitionSequence, req.Tick, t.AffiliationId, t.TrackId, prev, "disproven", "sweep", 0, req.EventId);
                AppendRecentTransition(tv);
                AppendResultTransition(transitions, tv);
                disproven.Add(t.TrackId);
                AddWakeLocation(wakeSites, ref wakeAllSites, t.SiteId, t.RegionId, sitesInRegion);
            }
        }

        if (req.CategoryFilter == null)
        {
            var covKey = req.SiteId != null
                ? (req.AffiliationId, "site", req.SiteId)
                : (req.AffiliationId, "region", req.RegionId!);
            if (!sweepCoverage.TryGetValue(covKey, out var covTicks))
            {
                if (evictSweepKey is { } victimKey && sweepCoverage.Remove(victimKey, out var evicted))
                {
                    foldedSweepTicks += evicted.Count;
                    if (PolicyFor(victimKey.Aff).SweepDisprovesUntrackedSightings)
                        countsAgain = CountsAgain(victimKey.Aff, victimKey.Scope == "site" ? victimKey.Loc : null, victimKey.Scope == "site" ? null : victimKey.Loc, sitesInRegion);
                }
                covTicks = [];
                sweepCoverage[covKey] = covTicks;
            }
            if (covTicks.Count == 0 || covTicks[^1] < req.Tick)
            {
                if (covTicks.Count >= MaxSweepTicksPerLocation)
                {
                    covTicks.RemoveAt(0);
                    foldedSweepTicks++;
                }
                covTicks.Add(req.Tick);
            }
        }
        if (disproven.Count > 0 || (req.CategoryFilter == null && PolicyFor(req.AffiliationId).SweepDisprovesUntrackedSightings))
        {
            AddWakeLocation(wakeSites, ref wakeAllSites, req.SiteId, req.RegionId, sitesInRegion);
            affectedAffiliations.Add(req.AffiliationId);
        }

        RecordActorActivity(req.ObserverActorId, req.Tick);
        var result = new SensorSweepResult(true, req.Tick, disproven.ToArray());
        RecordEvent(req.EventId, req.Tick, "sweep", hash, sweep: result);
        return result with { DisprovenTrackIds = [.. result.DisprovenTrackIds] };
    }

    internal bool ShareTrack(
        SensorShareRequest req,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        Func<string, IEnumerable<string>>? sitesInRegion,
        out List<SensorTransitionView> transitions,
        out HashSet<string> affectedAffiliations,
        out HashSet<string> wakeSites,
        out bool wakeAllSites,
        out (string Aff, HashSet<string> Sites)? countsAgain)
    {
        ArgumentNullException.ThrowIfNull(req);
        countsAgain = null;
        ModuleCatalog.CheckId(req.EventId, "eventId");
        CheckTrackId(req.SourceTrackId, "sourceTrackId");
        CheckTrackId(req.TargetTrackId, "targetTrackId");
        ModuleCatalog.CheckId(req.FromAffiliationId, "fromAffiliationId");
        ModuleCatalog.CheckId(req.ToAffiliationId, "toAffiliationId");
        if (req.Source != null) ModuleCatalog.CheckId(req.Source, "source");
        transitions = [];
        affectedAffiliations = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        wakeAllSites = false;

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "share", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(req.FromAffiliationId != req.ToAffiliationId, "Share requires distinct fromAffiliationId and toAffiliationId.");
        Require(req.SourceTrackId != req.TargetTrackId, "Share targetTrackId must differ from sourceTrackId.");
        Require(req.ConfidencePenalty is >= 0 and <= 99, "confidencePenalty must be in 0..99.");
        Require(!tracks.ContainsKey(req.TargetTrackId), $"Target track '{req.TargetTrackId}' already exists.");
        Require(tracks.TryGetValue(req.SourceTrackId, out var src) && src.AffiliationId == req.FromAffiliationId,
            "Unknown source track for fromAffiliationId.");
        if (tracks.Count >= MaxTracks)
            if (foldedTracks >= MaxFoldedSensors || !HasEvictableTrackAt(req.Tick, req.SourceTrackId)) TrackLimit.Require(tracks.Count);
        Require(src.Hops < MaxHops, "Maximum sensor sharing hop limit exceeded.");

        ValidateActorWithAffiliation(req.SenderActorId, req.FromAffiliationId, "senderActorId", ids, isDeparted);
        ValidateActorWithAffiliation(req.RecipientActorId, req.ToAffiliationId, "recipientActorId", ids, isDeparted);

        var fromPolicy = PolicyFor(req.FromAffiliationId);
        var (evalSrcState, evalSrcConf, _) = EvaluateTrackAt(src, fromPolicy, req.Tick);
        Require(evalSrcState is "confirmed" or "stale", "Only active confirmed or stale tracks may be shared.");

        int sharedConf = evalSrcConf - req.ConfidencePenalty;
        var toPolicy = PolicyFor(req.ToAffiliationId);
        Require(sharedConf > toPolicy.LostConfidenceThreshold && req.Tick - src.LastObservedTick < toPolicy.LostAfterTicks,
            "Shared track confidence or age falls below recipient retention thresholds.");

        transitions = AdvanceTo(req.Tick, affectedAffiliations, wakeSites, ref wakeAllSites, sitesInRegion);
        if (tracks.Count >= MaxTracks)
            countsAgain = CountsAgain(EvictOldestTerminalTrack(req.SourceTrackId), sitesInRegion);

        var (tStaleTo, _, _, _) = ComputeTransitions(src.LastObservedTick, req.Tick, sharedConf, toPolicy);
        string targetState = (evalSrcState == "stale" || tStaleTo <= req.Tick) ? "stale" : "confirmed";
        string sharedSource = req.Source ?? req.SenderActorId ?? req.FromAffiliationId;

        var shared = new TrackRuntime
        {
            TrackId = req.TargetTrackId,
            AffiliationId = req.ToAffiliationId,
            State = targetState,
            Fidelity = src.Fidelity,
            CurrentConfidence = sharedConf,
            LastObservedConfidence = src.LastObservedConfidence,
            ReceivedConfidence = sharedConf,
            AnchorTick = req.Tick,
            AnchorConfidence = sharedConf,
            FirstObservedTick = src.FirstObservedTick,
            LastObservedTick = src.LastObservedTick,
            ReceivedTick = req.Tick,
            LastStateChangeTick = req.Tick,
            ConfirmedSinceTick = targetState == "confirmed" ? req.Tick : -1,
            AnchorStartedStale = targetState == "stale",
            AnchorStaleSinceTick = targetState == "stale" ? req.Tick : -1,
            EstimatedCount = src.EstimatedCount,
            Revision = 1,
            ObservationCount = src.ObservationCount,
            Hops = src.Hops + 1,
            Source = sharedSource,
            Properties = [.. src.Properties],
            SiteId = src.SiteId,
            RegionId = src.RegionId,
            SubjectId = src.SubjectId,
            SubjectKind = src.SubjectKind,
            Category = src.Category,
            Signature = src.Signature,
            ObserverActorId = null,
            SharedFromAffiliationId = req.FromAffiliationId,
            OriginTrackId = src.OriginTrackId ?? src.TrackId,
            LostAtTick = null,
            DisprovenAtTick = null,
            DisprovenByEventId = null,
            DisprovenByObserverActorId = null,
            DisprovenBySource = null,
            Summary = src.Summary,
            PriorSpans = null,
            TerminalPolicy = null
        };
        AddTrack(shared);

        RecordActorActivity(req.SenderActorId, req.Tick);
        RecordActorActivity(req.RecipientActorId, req.Tick);
        IncrementTransition(req.ToAffiliationId);
        var tv = new SensorTransitionView(
            TransitionSequence, req.Tick, req.ToAffiliationId, req.TargetTrackId, "none", targetState, "share", sharedConf, req.EventId);
        AppendRecentTransition(tv);
        AppendResultTransition(transitions, tv);
        affectedAffiliations.Add(req.ToAffiliationId);
        AddWakeLocation(wakeSites, ref wakeAllSites, shared.SiteId, shared.RegionId, sitesInRegion);

        RecordEvent(req.EventId, req.Tick, "share", hash);
        return true;
    }

    internal SensorAdvanceResult Advance(
        SensorAdvanceRequest req,
        Func<string, IEnumerable<string>>? sitesInRegion,
        out List<SensorTransitionView> transitions,
        out HashSet<string> affectedAffiliations,
        out HashSet<string> wakeSites,
        out bool wakeAllSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        transitions = [];
        affectedAffiliations = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        wakeAllSites = false;

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "advance", hash, out var prior))
            return prior!.AdvanceResult! with { Applied = false, Transitions = [.. prior.AdvanceResult.Transitions] };

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);

        transitions = AdvanceTo(req.Tick, affectedAffiliations, wakeSites, ref wakeAllSites, sitesInRegion);
        var stored = new SensorAdvanceResult(true, Tick, [.. transitions]);
        RecordEvent(req.EventId, req.Tick, "advance", hash, advance: stored);
        return stored with { Transitions = [.. stored.Transitions] };
    }

    private static SensorContactView ToView(TrackRuntime t, string state, int conf, long stateChangeTick) =>
        new(
            t.TrackId,
            t.AffiliationId,
            state,
            t.Fidelity,
            conf,
            t.LastObservedConfidence,
            t.FirstObservedTick,
            t.LastObservedTick,
            t.ReceivedTick,
            stateChangeTick,
            t.EstimatedCount,
            t.Revision,
            t.ObservationCount,
            t.Hops,
            t.Source,
            [.. t.Properties],
            t.SiteId,
            t.RegionId,
            t.SubjectId,
            t.SubjectKind,
            t.Category,
            t.Signature,
            t.ObserverActorId,
            t.SharedFromAffiliationId,
            t.OriginTrackId,
            state == "disproven" ? t.DisprovenAtTick : null,
            state == "disproven" ? t.DisprovenByEventId : null,
            t.Summary);

    private static string[] ResolveScopeAffiliations(
        string actorId,
        string? listenerId,
        ActorIdentities ids,
        string[]? additionalListeners = null)
    {
        var actorAffs = ids.AffiliationsUnsafe(actorId);
        if (actorAffs == null || actorAffs.Length == 0) return [];
        string[] current = actorAffs;
        if (listenerId != null && listenerId != actorId)
        {
            var listenerAffs = ids.AffiliationsUnsafe(listenerId);
            if (listenerAffs == null || listenerAffs.Length == 0) return [];
            current = IntersectSortedAffiliations(current, listenerAffs);
            if (current.Length == 0) return [];
        }
        if (additionalListeners != null)
        {
            foreach (string extra in additionalListeners)
            {
                if (extra == actorId || extra == listenerId) continue;
                var extraAffs = ids.AffiliationsUnsafe(extra);
                if (extraAffs == null || extraAffs.Length == 0) return [];
                current = IntersectSortedAffiliations(current, extraAffs);
                if (current.Length == 0) return [];
            }
        }
        return current;
    }

    private static string[] IntersectSortedAffiliations(string[] left, string[] right)
    {
        var shared = new List<string>(Math.Min(left.Length, right.Length));
        foreach (string a in left)
            if (Array.BinarySearch(right, a, StringComparer.Ordinal) >= 0)
                shared.Add(a);
        return [.. shared];
    }

    private string[] ResolveSingleScope(string? actorId, string? affiliationId, ActorIdentities ids, out string scopeKind, out string scopeId)
    {
        Require((actorId != null) != (affiliationId != null), "Supply either actorId or affiliationId.");
        if (actorId != null)
        {
            ModuleCatalog.CheckId(actorId, "actorId");
            var affs = ids.AffiliationsUnsafe(actorId)
                ?? throw new ArgumentException($"Unknown actor '{actorId}'.");
            scopeKind = "actor";
            scopeId = actorId;
            return [.. affs];
        }
        ModuleCatalog.CheckId(affiliationId, "affiliationId");
        scopeKind = "affiliation";
        scopeId = affiliationId!;
        return [affiliationId!];
    }

    internal SensorContactQueryResult Query(
        SensorContactQuery q,
        ActorIdentities ids,
        Func<string, string?>? siteToRegion = null)
    {
        ArgumentNullException.ThrowIfNull(q);
        var affs = ResolveSingleScope(q.ActorId, q.AffiliationId, ids, out string scopeKind, out string scopeId);
        long asOf = q.AsOfTick ?? Tick;
        Require(asOf is >= 0 and <= MaxTick, "asOfTick must be in valid range.");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.RegionId != null) ModuleCatalog.CheckId(q.RegionId, "regionId");
        if (q.SubjectId != null) ModuleCatalog.CheckId(q.SubjectId, "subjectId");
        if (q.Category != null) ModuleCatalog.CheckId(q.Category, "category");
        if (q.State != null) Require(q.State is "confirmed" or "stale" or "lost" or "disproven", "Invalid sensor state filter.");
        if (q.MinConfidence is int mc) Require(mc is >= 0 and <= 100, "minConfidence must be in 0..100.");
        int minFidelity = q.MinFidelity != null ? FidelityRank(q.MinFidelity) : 0;
        if (q.MinFidelity != null) Require(minFidelity > 0, "Invalid minFidelity filter.");
        Require(q.Limit is >= 1 and <= 1024, "Limit must be in 1..1024.");

        var matched = new List<SensorContactView>();
        foreach (string aff in affs)
        {
            List<TrackRuntime>? pool;
            if (q.SubjectId != null)
            {
                if (!tracksByAffSubject.TryGetValue((aff, q.SubjectId), out pool)) continue;
            }
            else if (!tracksByAffiliation.TryGetValue(aff, out pool))
            {
                continue;
            }
            foreach (var t in pool)
            {
                if (t.ReceivedTick > asOf) continue;
                if (q.SiteId != null && t.SiteId != q.SiteId) continue;
                if (q.RegionId != null && t.RegionId != q.RegionId &&
                    (t.SiteId == null || siteToRegion?.Invoke(t.SiteId) != q.RegionId))
                    continue;
                if (q.Category != null && t.Category != q.Category) continue;
                if (FidelityRank(t.Fidelity) < minFidelity) continue;

                var (st, conf, chgTick) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), asOf);
                if (q.State != null && st != q.State) continue;
                if (q.State == null)
                {
                    if (st == "lost" && !q.IncludeLost) continue;
                    if (st == "disproven" && !q.IncludeDisproven) continue;
                }
                if (q.MinConfidence is int minConf && conf < minConf) continue;

                matched.Add(ToView(t, st, conf, chgTick));
            }
        }

        matched.Sort(static (a, b) =>
        {
            int cmp = StateRank(a.State).CompareTo(StateRank(b.State));
            if (cmp != 0) return cmp;
            cmp = b.Confidence.CompareTo(a.Confidence);
            if (cmp != 0) return cmp;
            cmp = b.LastObservedTick.CompareTo(a.LastObservedTick);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.TrackId, b.TrackId);
        });
        if (matched.Count > q.Limit) matched.RemoveRange(q.Limit, matched.Count - q.Limit);

        return new(Tick, asOf, scopeKind, scopeId, affs, [.. matched]);
    }

    internal int CountMatchingLiveContacts(
        string? actorId,
        string? affiliationId,
        long asOfTick,
        string? siteId,
        string? regionId,
        ActorIdentities ids,
        Func<string, string?>? siteToRegion,
        Func<string, string?, SensorProperty[], string?, bool> predicate)
    {
        var affs = ResolveSingleScope(actorId, affiliationId, ids, out _, out _);
        Require(asOfTick is >= 0 and <= MaxTick, "asOfTick must be in valid range.");
        if (siteId != null) ModuleCatalog.CheckId(siteId, "siteId");
        if (regionId != null) ModuleCatalog.CheckId(regionId, "regionId");

        int count = 0;
        foreach (string aff in affs)
        {
            if (!tracksByAffiliation.TryGetValue(aff, out var pool)) continue;
            foreach (var t in pool)
            {
                if (t.ReceivedTick > asOfTick) continue;
                if (siteId != null && t.SiteId != siteId) continue;
                if (regionId != null && t.RegionId != regionId &&
                    (t.SiteId == null || siteToRegion?.Invoke(t.SiteId) != regionId))
                    continue;

                var (st, _, _) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), asOfTick);
                if (st is "lost" or "disproven") continue;
                if (predicate(t.AffiliationId, t.Category, t.Properties, t.SubjectId))
                    count++;
            }
        }
        return count;
    }

    internal SensorVisibilityView EvaluateVisibility(
        SensorVisibilityQuery q,
        ActorIdentities ids,
        Func<string, string?, string?, string?, long, IEnumerable<(long SightingTick, string? SiteId, string? RegionId)>>? ownObservationLookup = null,
        Func<string, string?>? siteToRegion = null)
    {
        ArgumentNullException.ThrowIfNull(q);
        var affs = ResolveSingleScope(q.ActorId, q.AffiliationId, ids, out _, out _);
        long asOf = q.AsOfTick ?? Tick;
        Require(asOf is >= 0 and <= MaxTick, "asOfTick must be in valid range.");
        if (q.TrackId != null) CheckTrackId(q.TrackId, "trackId");
        if (q.SubjectId != null) ModuleCatalog.CheckId(q.SubjectId, "subjectId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.RegionId != null) ModuleCatalog.CheckId(q.RegionId, "regionId");
        if (q.Category != null) ModuleCatalog.CheckId(q.Category, "category");
        Require(q.MinConfidence is >= 0 and <= 100, "minConfidence must be in 0..100.");
        int minFidelity = q.MinFidelity != null ? FidelityRank(q.MinFidelity) : 0;
        if (q.MinFidelity != null) Require(minFidelity > 0, "Invalid minFidelity filter.");

        bool sawDisproven = false;
        bool sawExpired = false;
        bool ownObs = false;
        var active = new List<(TrackRuntime Track, string State, int Conf)>();

        if (affs.Length > 0)
        {
            IEnumerable<TrackRuntime> EnumeratePool()
            {
                if (q.TrackId != null)
                {
                    if (tracks.TryGetValue(q.TrackId, out var single) &&
                        Array.BinarySearch(affs, single.AffiliationId, StringComparer.Ordinal) >= 0)
                        yield return single;
                    yield break;
                }
                foreach (string aff in affs)
                {
                    List<TrackRuntime>? pool;
                    if (q.SubjectId != null)
                    {
                        if (!tracksByAffSubject.TryGetValue((aff, q.SubjectId), out pool)) continue;
                    }
                    else if (!tracksByAffiliation.TryGetValue(aff, out pool))
                    {
                        continue;
                    }
                    foreach (var t in pool)
                        yield return t;
                }
            }

            foreach (var t in EnumeratePool())
            {
                if (t.ReceivedTick > asOf) continue;
                if (q.SubjectId != null && t.SubjectId != q.SubjectId) continue;
                if (q.SiteId != null && t.SiteId != q.SiteId) continue;
                if (q.RegionId != null && t.RegionId != q.RegionId &&
                    (t.SiteId == null || siteToRegion?.Invoke(t.SiteId) != q.RegionId))
                    continue;
                if (q.Category != null && t.Category != q.Category) continue;

                var (st, conf, _) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), asOf);
                if (st == "disproven") { sawDisproven = true; continue; }
                if (st == "lost") { sawExpired = true; continue; }
                if (st == "stale" && !q.IncludeStale) { sawExpired = true; continue; }
                if (conf < q.MinConfidence || FidelityRank(t.Fidelity) < minFidelity) { sawExpired = true; continue; }

                if (q.ActorId != null && st == "confirmed" && t.Hops == 0 && t.ObserverActorId == q.ActorId)
                    ownObs = true;
                active.Add((t, st, conf));
            }
        }

        if (q.ActorId != null && q.TrackId == null && q.Category == null &&
            (q.SubjectId != null || q.SiteId != null || q.RegionId != null) &&
            ownObservationLookup != null)
        {
            string ownFidelity = q.SubjectId != null ? "identified" : "contact";
            if (FidelityRank(ownFidelity) >= minFidelity)
            {
                foreach (var (sightTick, sightSite, sightRegion) in
                    ownObservationLookup(q.ActorId, q.SubjectId, q.SiteId, q.RegionId, asOf))
                {
                    if (!IsSightingDisproven(
                            q.ActorId,
                            q.SubjectId,
                            sightSite ?? q.SiteId,
                            sightRegion ?? q.RegionId,
                            sightTick,
                            asOf,
                            ids,
                            siteToRegion))
                    {
                        ownObs = true;
                        break;
                    }
                    sawDisproven = true;
                }
            }
        }

        if (active.Count > 0)
        {
            var best = active
                .OrderByDescending(x => x.Conf)
                .ThenBy(x => StateRank(x.State))
                .ThenByDescending(x => FidelityRank(x.Track.Fidelity))
                .ThenBy(x => x.Track.TrackId, StringComparer.Ordinal)
                .First();
            return new(
                true,
                "activeTrack",
                ownObs,
                best.State,
                best.Conf,
                best.Track.Fidelity,
                best.Track.AffiliationId,
                active.Select(x => x.Track.TrackId).Order(StringComparer.Ordinal).ToArray());
        }

        if (ownObs)
            return new(true, "ownObservation", true, "confirmed", 100, q.SubjectId != null ? "identified" : "contact");

        string reason = sawDisproven ? "disproven" : sawExpired ? "agedOrBelowThreshold" : "unobserved";
        return new(false, reason, false);
    }

    internal SensorStatusView Status(SensorStatusQuery? query, ActorIdentities ids)
    {
        var q = query ?? new SensorStatusQuery();
        Require(q.View is "world" or "actor" or "affiliation", "Status view must be world, actor, or affiliation.");

        HashSet<string>? affFilter = null;
        if (q.View == "world")
        {
            Require(q.ActorId == null, "Do not supply actorId with world view.");
            if (q.AffiliationId != null)
            {
                ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
                affFilter = [q.AffiliationId];
            }
        }
        else if (q.View == "actor")
        {
            Require(q.ActorId != null && q.AffiliationId == null, "actor view requires actorId without affiliationId.");
            ModuleCatalog.CheckId(q.ActorId, "actorId");
            var affs = ids.AffiliationsUnsafe(q.ActorId)
                ?? throw new ArgumentException($"Unknown actor '{q.ActorId}'.");
            affFilter = new HashSet<string>(affs, StringComparer.Ordinal);
        }
        else
        {
            Require(q.AffiliationId != null && q.ActorId == null, "affiliation view requires affiliationId without actorId.");
            ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
            affFilter = [q.AffiliationId!];
        }

        var policyViews = affiliationPolicies
            .Where(kv => affFilter == null || affFilter.Contains(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new AffiliationSensorPolicyView(kv.Key, kv.Value))
            .ToArray();

        IEnumerable<TrackRuntime> trackSource = affFilter == null
            ? tracks.Values
            : affFilter.SelectMany(aff => tracksByAffiliation.TryGetValue(aff, out var list) ? (IEnumerable<TrackRuntime>)list : []);
        var trackViews = trackSource
            .OrderBy(t => t.TrackId, StringComparer.Ordinal)
            .Select(t => ToView(t, t.State, t.CurrentConfidence, t.LastStateChangeTick))
            .ToArray();

        if (q.View == "world")
        {
            SensorTransitionView[]? hist = q.IncludeHistory
                ? recentTransitions.Where(tv => affFilter == null || affFilter.Contains(tv.AffiliationId)).ToArray()
                : null;
            return new(q.View, Tick, TransitionSequence, defaultPolicy, policyViews, trackViews, hist)
            {
                FoldedSweepTicks = foldedSweepTicks > 0 ? foldedSweepTicks : null,
                FoldedTracks = foldedTracks > 0 ? foldedTracks : null,
                FoldedEvents = foldedEvents > 0 ? foldedEvents : null
            };
        }

        long scopedSeq = 0;
        foreach (string aff in affFilter!)
            scopedSeq += affiliationSequences.GetValueOrDefault(aff);
        SensorTransitionView[]? scopedHist = null;
        if (q.IncludeHistory)
        {
            var filtered = recentTransitions.Where(tv => affFilter.Contains(tv.AffiliationId)).ToArray();
            long seqStart = Math.Max(0L, scopedSeq - filtered.Length);
            scopedHist = new SensorTransitionView[filtered.Length];
            for (int i = 0; i < filtered.Length; i++)
                scopedHist[i] = filtered[i] with { Sequence = seqStart + i + 1 };
        }
        return new(q.View, Tick, scopedSeq, defaultPolicy, policyViews, trackViews, scopedHist);
    }

    internal SensorContactView[] VisibleContactsForDecision(
        string actorId, string? listenerId, long asOfTick, ActorIdentities ids,
        int maxContacts, out int omittedContacts, string[]? additionalListeners = null)
    {
        omittedContacts = 0;
        var affs = ResolveScopeAffiliations(actorId, listenerId, ids, additionalListeners);
        if (affs.Length == 0) return [];
        var list = maxContacts > 0 ? new List<SensorContactView>() : null;
        int liveCount = 0;
        foreach (string aff in affs)
        {
            if (!tracksByAffiliation.TryGetValue(aff, out var affTracks)) continue;
            foreach (var t in affTracks)
            {
                if (t.ReceivedTick > asOfTick) continue;
                var (st, conf, chgTick) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), asOfTick);
                if (st is not ("confirmed" or "stale")) continue;
                if (list == null)
                {
                    liveCount++;
                    continue;
                }
                list.Add(ToView(t, st, conf, chgTick));
            }
        }
        if (list == null)
        {
            omittedContacts = liveCount;
            return [];
        }
        if (list.Count == 0) return [];
        list.Sort(static (a, b) =>
        {
            int cmp = StateRank(a.State).CompareTo(StateRank(b.State));
            if (cmp != 0) return cmp;
            cmp = b.Confidence.CompareTo(a.Confidence);
            if (cmp != 0) return cmp;
            cmp = b.LastObservedTick.CompareTo(a.LastObservedTick);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.TrackId, b.TrackId);
        });
        if (list.Count > maxContacts)
        {
            omittedContacts = list.Count - maxContacts;
            list.RemoveRange(maxContacts, list.Count - maxContacts);
        }
        return [.. list];
    }

    internal SensorContactView[] VisibleContactsForInspector(
        string subjectActorId, string? observerActorId, long asOfTick, ActorIdentities ids)
    {
        bool external = observerActorId != null && observerActorId != subjectActorId;
        var viewerAffs = ids.AffiliationsUnsafe(external ? observerActorId! : subjectActorId);
        if (viewerAffs == null || viewerAffs.Length == 0) return [];
        var matched = new List<TrackRuntime>();
        foreach (string aff in viewerAffs)
        {
            List<TrackRuntime>? pool;
            if (external)
            {
                if (!tracksByAffSubject.TryGetValue((aff, subjectActorId), out pool)) continue;
            }
            else if (!tracksByAffiliation.TryGetValue(aff, out pool))
            {
                continue;
            }
            foreach (var t in pool)
            {
                if (t.ReceivedTick > asOfTick) continue;
                if (external && (t.Fidelity != "identified" || t.SubjectId != subjectActorId)) continue;
                matched.Add(t);
            }
        }
        matched.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.TrackId, b.TrackId));
        var list = new List<SensorContactView>();
        foreach (var t in matched)
        {
            var (st, conf, chgTick) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), asOfTick);
            if (st is not ("confirmed" or "stale")) continue;
            list.Add(ToView(t, st, conf, chgTick));
        }
        return [.. list];
    }

    private static Evidence BuildEvidence(
        TrackRuntime t, string state, int conf, long asOfTick, string actorId)
    {
        bool ownConfirmed = state == "confirmed" && t.Hops == 0 && t.ObserverActorId == actorId;
        bool ownDisproven = state == "disproven" && t.DisprovenByObserverActorId == actorId;
        string basis = (ownConfirmed || ownDisproven) ? "witnessed" : "reported";
        string source = basis == "witnessed"
            ? actorId
            : state == "disproven" ? (t.DisprovenBySource ?? t.AffiliationId) : t.Source;
        long evTick = state == "disproven" ? t.DisprovenAtTick!.Value : t.LastObservedTick;
        string loc = t.SiteId ?? t.RegionId ?? "unknown";
        string descriptor = t.Fidelity switch
        {
            "identified" => $"subject {t.SubjectId} ({t.SubjectKind ?? "entity"})",
            "classified" => $"category {t.Category}",
            "signature" => $"signature {t.Signature}",
            _ => "unclassified contact"
        };
        string propPart = t.Properties.Length == 0
            ? ""
            : "; props: " + string.Join(", ", t.Properties.Select(p => $"{p.Key}={p.Value}"));
        string relayPart = t.Hops > 0 ? $" [shared from {t.SharedFromAffiliationId}, {t.Hops} hop(s)]" : "";
        string prefix = string.IsNullOrEmpty(t.Summary) ? "" : t.Summary + " ";
        string text = state == "disproven"
            ? $"{prefix}Sensor track {t.TrackId} ({t.AffiliationId}) {descriptor} at {loc} was disproven by sweep at tick {evTick}.{relayPart}".Trim()
            : $"{prefix}Sensor track {t.TrackId} ({t.AffiliationId}) reports {t.Fidelity} {descriptor} at {loc}, count {t.EstimatedCount}, state {state}, confidence {conf}%{propPart}.{relayPart}".Trim();
        return new(
            TrackEvidencePrefix + t.TrackId,
            "intelligence",
            basis,
            source,
            evTick,
            text,
            Site: t.SiteId,
            Kind: $"sensor_{state}",
            Subject: t.SubjectId ?? t.Category ?? t.Signature ?? t.TrackId,
            OriginId: t.OriginTrackId);
    }

    internal IEnumerable<Evidence> Visible(ContextQuery q, ActorIdentities ids)
    {
        var affs = ResolveScopeAffiliations(q.ActorId, q.ListenerId, ids);
        if (affs.Length == 0) yield break;
        var selected = new List<TrackRuntime>();
        foreach (string aff in affs)
        {
            if (!tracksByAffiliation.TryGetValue(aff, out var affTracks)) continue;
            foreach (var t in affTracks)
                if (t.ReceivedTick <= q.AsOfTick)
                    selected.Add(t);
        }
        selected.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.TrackId, b.TrackId));
        foreach (var t in selected)
        {
            var (st, conf, _) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), q.AsOfTick);
            yield return BuildEvidence(t, st, conf, q.AsOfTick, q.ActorId);
        }
    }

    internal Evidence? ReadAccount(ReadAccountRequest req, ActorIdentities ids)
    {
        if (req.Record.Domain != "intelligence" || !req.Record.Id.StartsWith(TrackEvidencePrefix, StringComparison.Ordinal))
            return null;
        string trackId = req.Record.Id[TrackEvidencePrefix.Length..];
        if (!tracks.TryGetValue(trackId, out var t) || t.ReceivedTick > req.AsOfTick)
            return null;
        var affs = ResolveScopeAffiliations(req.ActorId, req.ListenerId, ids);
        if (Array.BinarySearch(affs, t.AffiliationId, StringComparer.Ordinal) < 0)
            return null;
        var (st, conf, _) = EvaluateTrackAt(t, PolicyFor(t.AffiliationId), req.AsOfTick);
        return BuildEvidence(t, st, conf, req.AsOfTick, req.ActorId);
    }

    internal bool EnforcesBehaviorVisibilityFor(string actorId, ActorIdentities ids)
    {
        var affs = ids.AffiliationsUnsafe(actorId);
        if (affs == null || affs.Length == 0) return defaultPolicy.EnforceBehaviorVisibility;
        foreach (string a in affs)
            if (PolicyFor(a).EnforceBehaviorVisibility) return true;
        return false;
    }

    private static bool TrackMatchesLocation(
        TrackRuntime t, string? siteId, string? regionId, Func<string, string?>? siteToRegion)
    {
        if (siteId != null)
        {
            if (t.SiteId == siteId) return true;
            if (t.SiteId == null && t.RegionId != null)
            {
                string? effReg = regionId ?? siteToRegion?.Invoke(siteId);
                return effReg != null && t.RegionId == effReg;
            }
            return false;
        }
        if (regionId != null)
            return t.RegionId == regionId || (t.SiteId != null && siteToRegion?.Invoke(t.SiteId) == regionId);
        return true;
    }

    internal bool HasLiveTargetTrackForActor(
        string actorId,
        string targetId,
        long asOfTick,
        ActorIdentities ids,
        string? siteId = null,
        string? regionId = null,
        Func<string, string?>? siteToRegion = null)
    {
        var affs = ids.AffiliationsUnsafe(actorId);
        if (affs == null || affs.Length == 0) return false;
        foreach (string aff in affs)
        {
            if (!tracksByAffSubject.TryGetValue((aff, targetId), out var subjTracks)) continue;
            var policy = PolicyFor(aff);
            foreach (var t in subjTracks)
            {
                if (t.ReceivedTick > asOfTick || t.Fidelity != "identified") continue;
                if (!TrackMatchesLocation(t, siteId, regionId, siteToRegion)) continue;
                var (st, _, _) = EvaluateTrackAt(t, policy, asOfTick);
                if (st == "confirmed" || (st == "stale" && policy.AllowStaleTargetSelection))
                    return true;
            }
        }
        return false;
    }

    private bool HasSweepInRange(string affiliationId, string scopeKind, string locationId, long afterTick, long upToTick)
    {
        if (!sweepCoverage.TryGetValue((affiliationId, scopeKind, locationId), out var ticks))
            return false;
        for (int i = ticks.Count - 1; i >= 0; i--)
        {
            long t = ticks[i];
            if (t > upToTick) continue;
            return t > afterTick;
        }
        return false;
    }

    internal bool IsSightingDisproven(
        string actorId,
        string? targetId,
        string? siteId,
        string? regionId,
        long sightingTick,
        long asOfTick,
        ActorIdentities ids,
        Func<string, string?>? siteToRegion)
    {
        if (targetId != null && HasLiveTargetTrackForActor(actorId, targetId, asOfTick, ids, siteId, regionId, siteToRegion))
            return false;
        var affs = ids.AffiliationsUnsafe(actorId);
        if (affs == null || affs.Length == 0) return false;
        string? resolvedRegion = regionId ?? (siteId == null ? null : siteToRegion?.Invoke(siteId));
        foreach (string aff in affs)
        {
            if (targetId != null && tracksByAffSubject.TryGetValue((aff, targetId), out var subjTracks))
            {
                foreach (var t in subjTracks)
                {
                    if (t.DisprovenAtTick is long dt && dt > sightingTick && dt <= asOfTick &&
                        TrackMatchesLocation(t, siteId, resolvedRegion, siteToRegion))
                        return true;
                }
            }
            if (PolicyFor(aff).SweepDisprovesUntrackedSightings)
            {
                if (siteId != null && HasSweepInRange(aff, "site", siteId, sightingTick, asOfTick))
                    return true;
                if (resolvedRegion != null && HasSweepInRange(aff, "region", resolvedRegion, sightingTick, asOfTick))
                    return true;
            }
        }
        return false;
    }

    private static string ComputeDigest(
        long tick,
        long transitionSeq,
        SensorPolicyConfig defaultPolicy,
        AffiliationSensorPolicyView[] affiliationPolicies,
        SensorTrackSavedState[] trackStates,
        SensorSweepCoverageRecord[] sweeps,
        SensorTransitionView[] recents,
        SensorEventRecord[] evs,
        SensorActorActivityRecord[] activity,
        long? foldedSweepTicks,
        long? foldedTracks,
        long? foldedEvents,
        SensorAffiliationSequenceRecord[]? affiliationSequences) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                tick, transitionSeq, defaultPolicy, affiliationPolicies, trackStates, sweeps, recents, evs, activity,
                foldedSweepTicks, foldedTracks, foldedEvents, affiliationSequences
            }, DigestJson)));

    internal static string ComputeImageDigest(SensorsImage image) => ComputeDigest(
        image.Tick, image.TransitionSequence, image.DefaultPolicy,
        image.AffiliationPolicies, image.Tracks, image.SweepCoverage,
        image.RecentTransitions, image.Events, image.ActorActivity,
        image.FoldedSweepTicks, image.FoldedTracks, image.FoldedEvents, image.AffiliationSequences);

    internal SensorsImage Capture()
    {
        var pols = affiliationPolicies
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new AffiliationSensorPolicyView(kv.Key, kv.Value))
            .ToArray();
        var trks = tracks.Values
            .OrderBy(t => t.TrackId, StringComparer.Ordinal)
            .Select(t => new SensorTrackSavedState(
                t.TrackId, t.AffiliationId, t.State, t.Fidelity,
                t.CurrentConfidence, t.LastObservedConfidence, t.ReceivedConfidence,
                t.AnchorTick, t.AnchorConfidence,
                t.FirstObservedTick, t.LastObservedTick, t.ReceivedTick, t.LastStateChangeTick,
                t.ConfirmedSinceTick, t.AnchorStartedStale, t.AnchorStaleSinceTick,
                t.EstimatedCount, t.Revision, t.ObservationCount, t.Hops, t.Source,
                [.. t.Properties],
                t.SiteId, t.RegionId, t.SubjectId, t.SubjectKind, t.Category, t.Signature,
                t.ObserverActorId, t.SharedFromAffiliationId, t.OriginTrackId, t.LostAtTick,
                t.DisprovenAtTick, t.DisprovenByEventId, t.DisprovenByObserverActorId, t.DisprovenBySource,
                t.Summary,
                t.PriorSpans is { Count: > 0 } ? [.. t.PriorSpans] : null,
                t.TerminalPolicy))
            .ToArray();
        var sweeps = sweepCoverage
            .OrderBy(kv => kv.Key.AffiliationId, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.ScopeKind, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.LocationId, StringComparer.Ordinal)
            .Select(kv => new SensorSweepCoverageRecord(kv.Key.AffiliationId, kv.Key.ScopeKind, kv.Key.LocationId, [.. kv.Value]))
            .ToArray();
        var recents = recentTransitions.ToArray();
        var evs = eventLog.Values
            .OrderBy(e => e.EventId, StringComparer.Ordinal)
            .Select(e => e.AdvanceResult != null
                ? e with { AdvanceResult = e.AdvanceResult with { Transitions = [.. e.AdvanceResult.Transitions] } }
                : e.SweepResult != null
                    ? e with { SweepResult = e.SweepResult with { DisprovenTrackIds = [.. e.SweepResult.DisprovenTrackIds] } }
                    : e)
            .ToArray();
        var activity = actorActivity
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new SensorActorActivityRecord(kv.Key, kv.Value))
            .ToArray();
        long? fSweeps = foldedSweepTicks > 0 ? foldedSweepTicks : null;
        long? fTracks = foldedTracks > 0 ? foldedTracks : null;
        long? fEvents = foldedEvents > 0 ? foldedEvents : null;
        var affSeqs = affiliationSequences.Count == 0
            ? null
            : affiliationSequences
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new SensorAffiliationSequenceRecord(kv.Key, kv.Value))
                .ToArray();
        string digest = ComputeDigest(
            Tick, TransitionSequence, defaultPolicy, pols, trks, sweeps, recents, evs, activity,
            fSweeps, fTracks, fEvents, affSeqs);
        return new(Tick, TransitionSequence, defaultPolicy, pols, trks, sweeps, recents, evs, activity, digest)
        {
            FoldedSweepTicks = fSweeps,
            FoldedTracks = fTracks,
            FoldedEvents = fEvents,
            AffiliationSequences = affSeqs
        };
    }

    internal static SensorsBook Restore(SensorsImage image, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(ids);
        if (image.Tick is < 0 or > MaxTick ||
            image.TransitionSequence < 0 ||
            image.FoldedSweepTicks is < 1 or > MaxFoldedSensors ||
            image.FoldedTracks is < 1 or > MaxFoldedSensors ||
            image.FoldedEvents is < 1 or > MaxFoldedSensors ||
            image.DefaultPolicy == null ||
            image.AffiliationPolicies == null || image.Tracks == null ||
            image.SweepCoverage == null || image.RecentTransitions == null || image.Events == null ||
            image.ActorActivity == null ||
            image.AffiliationPolicies.Length > MaxPolicies || image.Tracks.Length > MaxTracks ||
            image.SweepCoverage.Length > MaxSweepCoverage ||
            image.RecentTransitions.Length > MaxTransitionHistory || image.Events.Length > MaxEvents ||
            image.ActorActivity.Length > MaxEvents * 2 ||
            (image.FoldedTracks ?? 0) > image.TransitionSequence - image.Tracks.Length ||
            (image.FoldedTracks > 0 && image.Tracks.Length != MaxTracks) ||
            (image.FoldedEvents > 0 && image.Events.Length != MaxEvents))
            throw new InvalidDataException("Invalid sensors checkpoint header or counts.");

        if (!string.Equals(image.Digest, ComputeImageDigest(image), StringComparison.Ordinal))
            throw new InvalidDataException("Sensors checkpoint digest mismatch.");

        try { ValidatePolicy(image.DefaultPolicy); }
        catch (ArgumentException ex) { throw new InvalidDataException("Invalid default sensor policy in checkpoint.", ex); }

        var book = new SensorsBook
        {
            Tick = image.Tick,
            TransitionSequence = image.TransitionSequence,
            defaultPolicy = image.DefaultPolicy,
            foldedSweepTicks = image.FoldedSweepTicks ?? 0,
            foldedTracks = image.FoldedTracks ?? 0,
            foldedEvents = image.FoldedEvents ?? 0
        };

        if (image.TransitionSequence == 0)
        {
            if (image.AffiliationSequences != null)
                throw new InvalidDataException("Unexpected affiliationSequences in zero-transition sensor checkpoint.");
        }
        else
        {
            if (image.AffiliationSequences == null || image.AffiliationSequences.Length == 0 ||
                image.AffiliationSequences.Length > MaxAffiliationSequences)
                throw new InvalidDataException("Missing or oversized affiliationSequences in sensor checkpoint.");
            string? prevSeqAff = null;
            long sumSeq = 0;
            foreach (var rec in image.AffiliationSequences)
            {
                if (rec == null || !ModuleCatalog.ValidId(rec.AffiliationId) || rec.Sequence <= 0 ||
                    (prevSeqAff != null && StringComparer.Ordinal.Compare(prevSeqAff, rec.AffiliationId) >= 0) ||
                    rec.Sequence > image.TransitionSequence - sumSeq)
                    throw new InvalidDataException("Invalid or unsorted affiliationSequences in sensor checkpoint.");
                prevSeqAff = rec.AffiliationId;
                sumSeq += rec.Sequence;
                book.affiliationSequences[rec.AffiliationId] = rec.Sequence;
            }
            if (image.AffiliationSequences.Length < MaxAffiliationSequences)
            {
                if (sumSeq != image.TransitionSequence)
                    throw new InvalidDataException("Affiliation transition sequences do not sum to transitionSequence in sensor checkpoint.");
            }
            else if (sumSeq > image.TransitionSequence || book.foldedTracks == 0)
            {
                throw new InvalidDataException("Affiliation transition sequences invalid in rolled sensor checkpoint.");
            }
        }

        string? prevAff = null;
        foreach (var ap in image.AffiliationPolicies)
        {
            if (ap == null || !ModuleCatalog.ValidId(ap.AffiliationId) || ap.Policy == null ||
                (prevAff != null && StringComparer.Ordinal.Compare(prevAff, ap.AffiliationId) >= 0))
                throw new InvalidDataException("Invalid or unsorted affiliation sensor policy in checkpoint.");
            try { ValidatePolicy(ap.Policy); }
            catch (ArgumentException ex) { throw new InvalidDataException("Invalid affiliation sensor policy in checkpoint.", ex); }
            prevAff = ap.AffiliationId;
            book.affiliationPolicies[ap.AffiliationId] = ap.Policy;
        }

        string? prevAct = null;
        foreach (var aa in image.ActorActivity)
        {
            if (aa == null || !ModuleCatalog.ValidId(aa.ActorId) ||
                (prevAct != null && StringComparer.Ordinal.Compare(prevAct, aa.ActorId) >= 0) ||
                !ids.Known(aa.ActorId) || aa.LatestTick < 0 || aa.LatestTick > image.Tick)
                throw new InvalidDataException("Invalid or unsorted sensor actor activity in checkpoint.");
            prevAct = aa.ActorId;
            book.actorActivity[aa.ActorId] = aa.LatestTick;
        }

        string? prevTrackId = null;
        foreach (var st in image.Tracks)
        {
            if (st == null || !ModuleCatalog.ValidId(st.TrackId) || st.TrackId.Length > MaxTrackIdLength ||
                (prevTrackId != null && StringComparer.Ordinal.Compare(prevTrackId, st.TrackId) >= 0) ||
                !ModuleCatalog.ValidId(st.AffiliationId) ||
                st.State is not ("confirmed" or "stale" or "lost" or "disproven") ||
                !ModuleCatalog.ValidId(st.Source) ||
                st.Properties == null || st.Properties.Length > MaxPropertiesPerTrack ||
                st.FirstObservedTick < 0 ||
                st.LastObservedTick < st.FirstObservedTick ||
                st.ReceivedTick < st.LastObservedTick ||
                st.AnchorTick < st.ReceivedTick ||
                st.AnchorTick > image.Tick ||
                st.LastStateChangeTick < st.FirstObservedTick ||
                st.LastStateChangeTick > image.Tick ||
                st.CurrentConfidence is < 0 or > 100 ||
                st.LastObservedConfidence is < 1 or > 100 ||
                st.ReceivedConfidence is < 1 or > 100 ||
                st.AnchorConfidence is < 1 or > 100 ||
                (st.ConfirmedSinceTick != -1 && (st.ConfirmedSinceTick < st.FirstObservedTick || st.ConfirmedSinceTick > st.ReceivedTick)) ||
                st.EstimatedCount is < 1 or > MaxEstimatedCount ||
                st.Revision < 1 ||
                st.ObservationCount < 1 ||
                st.Hops is < 0 or > MaxHops ||
                (st.SiteId == null && st.RegionId == null) ||
                (st.SiteId != null && !ModuleCatalog.ValidId(st.SiteId)) ||
                (st.RegionId != null && !ModuleCatalog.ValidId(st.RegionId)) ||
                (st.ObserverActorId != null && (!ModuleCatalog.ValidId(st.ObserverActorId) || !ids.Known(st.ObserverActorId) ||
                    book.actorActivity.GetValueOrDefault(st.ObserverActorId, -1L) < st.LastObservedTick)) ||
                (st.Summary != null && (string.IsNullOrWhiteSpace(st.Summary) || st.Summary.Length > MaxSummaryLength)))
                throw new InvalidDataException("Invalid sensor track record in checkpoint.");

            try
            {
                ValidateFidelityFields(st.Fidelity, st.SubjectId, st.SubjectKind, st.Category, st.Signature, out string? normKind);
                if (normKind != st.SubjectKind)
                    throw new InvalidDataException("Invalid subjectKind in sensor checkpoint.");
                string? prevKey = null;
                foreach (var p in st.Properties)
                {
                    if (p == null || !ModuleCatalog.ValidId(p.Key) ||
                        string.IsNullOrWhiteSpace(p.Value) || p.Value.Length > MaxPropertyValueLength ||
                        (prevKey != null && StringComparer.Ordinal.Compare(prevKey, p.Key) >= 0))
                        throw new InvalidDataException("Invalid or unsorted track properties in sensor checkpoint.");
                    prevKey = p.Key;
                }
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException("Invalid fidelity fields on sensor track in checkpoint.", ex);
            }

            if (st.Hops == 0 && (st.SharedFromAffiliationId != null || st.OriginTrackId != null ||
                st.ReceivedTick != st.LastObservedTick || st.ReceivedConfidence != st.LastObservedConfidence))
                throw new InvalidDataException("Unshared sensor track carries invalid relay or reception metadata in checkpoint.");
            if (st.Hops > 0 && (!ModuleCatalog.ValidId(st.SharedFromAffiliationId) ||
                !ModuleCatalog.ValidId(st.OriginTrackId) || st.SharedFromAffiliationId == st.AffiliationId ||
                st.ObserverActorId != null ||
                (st.ConfirmedSinceTick != -1 && st.ConfirmedSinceTick != st.ReceivedTick)))
                throw new InvalidDataException("Invalid shared sensor track provenance in checkpoint.");

            bool isTerminal = st.State is "lost" or "disproven";
            if (isTerminal != (st.TerminalPolicy != null))
                throw new InvalidDataException("Sensor track terminalPolicy presence disagrees with state in checkpoint.");
            if (st.TerminalPolicy != null)
            {
                try { ValidatePolicy(st.TerminalPolicy); }
                catch (ArgumentException ex) { throw new InvalidDataException("Invalid terminal sensor policy in checkpoint.", ex); }
            }

            var evalPolicy = st.TerminalPolicy ?? book.PolicyFor(st.AffiliationId);
            var (tStale, tLost, _, _) = ComputeTransitions(st.LastObservedTick, st.AnchorTick, st.AnchorConfidence, evalPolicy);

            if (st.PriorSpans == null)
            {
                if (st.AnchorTick != st.ReceivedTick || st.AnchorConfidence != st.ReceivedConfidence)
                    throw new InvalidDataException("Sensor track missing prior policy spans or anchor confidence in checkpoint.");
            }
            else
            {
                if (st.PriorSpans.Length == 0 || st.PriorSpans.Length > MaxPolicySpans)
                    throw new InvalidDataException("Invalid sensor policy span array length in checkpoint.");
                long expectedFrom = st.ReceivedTick;
                int expectedConf = st.ReceivedConfidence;
                bool expectStale = false;
                long expectStaleTick = -1;
                for (int i = 0; i < st.PriorSpans.Length; i++)
                {
                    var sp = st.PriorSpans[i];
                    if (sp == null || sp.FromTick != expectedFrom || sp.UntilTick <= sp.FromTick ||
                        sp.UntilTick > st.AnchorTick || sp.AnchorConfidence != expectedConf ||
                        sp.AnchorConfidence is < 1 or > 100 || sp.Policy == null)
                        throw new InvalidDataException("Invalid or non-contiguous sensor policy span in checkpoint.");
                    try { ValidatePolicy(sp.Policy); }
                    catch (ArgumentException ex) { throw new InvalidDataException("Invalid sensor span policy in checkpoint.", ex); }
                    var (spStale, spLost, _, _) = ComputeTransitions(st.LastObservedTick, sp.FromTick, sp.AnchorConfidence, sp.Policy);
                    if (spLost <= sp.UntilTick)
                        throw new InvalidDataException("Prior sensor policy span outlasted expiration tick in checkpoint.");
                    if (i == 0)
                    {
                        if (sp.StartedStale)
                        {
                            if (sp.StaleSinceTick != st.ReceivedTick || sp.StaleSinceTick < st.LastObservedTick)
                                throw new InvalidDataException("Invalid initial stale state in sensor policy span.");
                        }
                        else if (sp.StaleSinceTick != -1 || spStale <= sp.FromTick)
                        {
                            throw new InvalidDataException("Invalid initial confirmed state in sensor policy span.");
                        }
                    }
                    else if (expectStale)
                    {
                        if (!sp.StartedStale || sp.StaleSinceTick != expectStaleTick)
                            throw new InvalidDataException("Monotonic stale invariant violated across sensor policy spans.");
                    }
                    else if (!((!sp.StartedStale && sp.StaleSinceTick == -1 && spStale > sp.FromTick) ||
                               (sp.StartedStale && sp.StaleSinceTick == sp.FromTick)))
                    {
                        throw new InvalidDataException("Invalid stale transition state across sensor policy spans.");
                    }

                    expectedConf = ConfidenceAt(sp.FromTick, sp.AnchorConfidence, sp.Policy.ConfidenceDecayPerTick, sp.UntilTick);
                    if (sp.StartedStale)
                    {
                        expectStale = true;
                        expectStaleTick = sp.StaleSinceTick;
                    }
                    else if (spStale <= sp.UntilTick)
                    {
                        expectStale = true;
                        expectStaleTick = spStale;
                    }
                    else
                    {
                        expectStale = false;
                        expectStaleTick = -1;
                    }
                    expectedFrom = sp.UntilTick;
                }
                if (expectedFrom != st.AnchorTick || st.AnchorConfidence != expectedConf)
                    throw new InvalidDataException("Sensor policy spans do not match anchorTick or anchorConfidence in checkpoint.");
                if (expectStale)
                {
                    if (!st.AnchorStartedStale || st.AnchorStaleSinceTick != expectStaleTick)
                        throw new InvalidDataException("Monotonic stale invariant violated at final sensor anchor.");
                }
                else if (st.AnchorStartedStale && st.AnchorStaleSinceTick != st.AnchorTick)
                {
                    throw new InvalidDataException("Invalid stale transition at sensor anchor in checkpoint.");
                }
            }

            if (!st.AnchorStartedStale && st.AnchorStaleSinceTick != -1)
                throw new InvalidDataException("Non-stale sensor anchor carries staleSinceTick in checkpoint.");
            if (st.AnchorStartedStale && (st.AnchorStaleSinceTick < st.ReceivedTick || st.AnchorStaleSinceTick > st.AnchorTick ||
                (st.PriorSpans == null && st.AnchorStaleSinceTick != st.AnchorTick)))
                throw new InvalidDataException("Invalid staleSinceTick at sensor anchor in checkpoint.");

            if (st.State == "disproven")
            {
                if (st.DisprovenAtTick is not long dt || dt < st.ReceivedTick || dt < st.AnchorTick || dt > image.Tick ||
                    !ModuleCatalog.ValidId(st.DisprovenByEventId) || st.CurrentConfidence != 0 ||
                    st.LastStateChangeTick != dt ||
                    (st.DisprovenBySource != null && !ModuleCatalog.ValidId(st.DisprovenBySource)) ||
                    (st.DisprovenByObserverActorId != null && (!ModuleCatalog.ValidId(st.DisprovenByObserverActorId) ||
                        !ids.Known(st.DisprovenByObserverActorId) ||
                        book.actorActivity.GetValueOrDefault(st.DisprovenByObserverActorId, -1L) < dt)))
                    throw new InvalidDataException("Invalid disproven sensor track metadata in checkpoint.");
                if (st.LostAtTick is long dlt)
                {
                    if (dlt < st.AnchorTick || dlt > dt || !(dlt == tLost || (dlt == st.AnchorTick && tLost <= dlt)))
                        throw new InvalidDataException("Invalid lostAtTick on disproven sensor track in checkpoint.");
                }
                else if (tLost <= dt)
                {
                    throw new InvalidDataException("Disproven sensor track missing lostAtTick in checkpoint.");
                }
            }
            else
            {
                if (st.DisprovenAtTick != null || st.DisprovenByEventId != null ||
                    st.DisprovenByObserverActorId != null || st.DisprovenBySource != null)
                    throw new InvalidDataException("Non-disproven sensor track carries disproof metadata in checkpoint.");
                if (st.State == "lost")
                {
                    if (st.LostAtTick is not long lt || lt != st.LastStateChangeTick ||
                        lt < st.ReceivedTick || lt < st.AnchorTick || lt > image.Tick ||
                        st.CurrentConfidence != 0 || !(lt == tLost || (lt == st.AnchorTick && tLost <= lt)))
                        throw new InvalidDataException("Invalid lost sensor track confidence or timing in checkpoint.");
                }
                else
                {
                    if (st.LostAtTick != null)
                        throw new InvalidDataException("Active sensor track carries lostAtTick in checkpoint.");
                    int expectedActiveConf = ConfidenceAt(st.AnchorTick, st.AnchorConfidence, evalPolicy.ConfidenceDecayPerTick, image.Tick);
                    if (st.CurrentConfidence != expectedActiveConf || expectedActiveConf <= evalPolicy.LostConfidenceThreshold || tLost <= image.Tick)
                        throw new InvalidDataException("Active sensor track disagrees with confidence decay or lost threshold.");
                    if (st.State == "confirmed")
                    {
                        if (st.AnchorStartedStale || tStale <= image.Tick || st.ConfirmedSinceTick < st.FirstObservedTick ||
                            st.LastStateChangeTick != st.ConfirmedSinceTick)
                            throw new InvalidDataException("Sensor track state 'confirmed' disagrees with timing or stale threshold.");
                    }
                    else
                    {
                        long expectedStaleTick = st.AnchorStartedStale ? st.AnchorStaleSinceTick : tStale;
                        if ((!st.AnchorStartedStale && tStale <= st.AnchorTick) ||
                            expectedStaleTick > image.Tick || st.LastStateChangeTick != expectedStaleTick)
                            throw new InvalidDataException("Sensor track state 'stale' disagrees with stale transition tick.");
                    }
                }
            }

            prevTrackId = st.TrackId;
            book.AddTrack(new TrackRuntime
            {
                TrackId = st.TrackId,
                AffiliationId = st.AffiliationId,
                State = st.State,
                Fidelity = st.Fidelity,
                CurrentConfidence = st.CurrentConfidence,
                LastObservedConfidence = st.LastObservedConfidence,
                ReceivedConfidence = st.ReceivedConfidence,
                AnchorTick = st.AnchorTick,
                AnchorConfidence = st.AnchorConfidence,
                FirstObservedTick = st.FirstObservedTick,
                LastObservedTick = st.LastObservedTick,
                ReceivedTick = st.ReceivedTick,
                LastStateChangeTick = st.LastStateChangeTick,
                ConfirmedSinceTick = st.ConfirmedSinceTick,
                AnchorStartedStale = st.AnchorStartedStale,
                AnchorStaleSinceTick = st.AnchorStaleSinceTick,
                EstimatedCount = st.EstimatedCount,
                Revision = st.Revision,
                ObservationCount = st.ObservationCount,
                Hops = st.Hops,
                Source = st.Source,
                Properties = [.. st.Properties],
                SiteId = st.SiteId,
                RegionId = st.RegionId,
                SubjectId = st.SubjectId,
                SubjectKind = st.SubjectKind,
                Category = st.Category,
                Signature = st.Signature,
                ObserverActorId = st.ObserverActorId,
                SharedFromAffiliationId = st.SharedFromAffiliationId,
                OriginTrackId = st.OriginTrackId,
                LostAtTick = st.LostAtTick,
                DisprovenAtTick = st.DisprovenAtTick,
                DisprovenByEventId = st.DisprovenByEventId,
                DisprovenByObserverActorId = st.DisprovenByObserverActorId,
                DisprovenBySource = st.DisprovenBySource,
                Summary = st.Summary,
                PriorSpans = st.PriorSpans == null ? null : [.. st.PriorSpans],
                TerminalPolicy = st.TerminalPolicy
            });
        }

        (string Aff, string Scope, string Loc)? prevSweep = null;
        foreach (var sc in image.SweepCoverage)
        {
            if (sc == null || !ModuleCatalog.ValidId(sc.AffiliationId) ||
                sc.ScopeKind is not ("site" or "region") ||
                !ModuleCatalog.ValidId(sc.LocationId) ||
                sc.Ticks == null || sc.Ticks.Length == 0 || sc.Ticks.Length > MaxSweepTicksPerLocation)
                throw new InvalidDataException("Invalid sensor sweep coverage record in checkpoint.");
            long prevSwTick = -1;
            foreach (long swTick in sc.Ticks)
            {
                if (swTick < 0 || swTick > image.Tick || swTick <= prevSwTick)
                    throw new InvalidDataException("Invalid or unsorted sweep ticks in sensor checkpoint.");
                prevSwTick = swTick;
            }
            var key = (sc.AffiliationId, sc.ScopeKind, sc.LocationId);
            if (prevSweep is { } pk)
            {
                int cmp = StringComparer.Ordinal.Compare(pk.Aff, key.AffiliationId);
                if (cmp == 0) cmp = StringComparer.Ordinal.Compare(pk.Scope, key.ScopeKind);
                if (cmp == 0) cmp = StringComparer.Ordinal.Compare(pk.Loc, key.LocationId);
                if (cmp >= 0) throw new InvalidDataException("Unsorted or duplicate sensor sweep coverage in checkpoint.");
            }
            prevSweep = key;
            book.sweepCoverage[key] = [.. sc.Ticks];
        }
        if (book.foldedSweepTicks > 0 && image.SweepCoverage.Length != MaxSweepCoverage &&
            !image.SweepCoverage.Any(sc => sc.Ticks.Length == MaxSweepTicksPerLocation))
            throw new InvalidDataException("Saved sensor sweep folding requires at least one full sweep log or full location table.");

        static bool IsValidTransition(
            SensorTransitionView? tv, long minSeq, long maxSeq, long minTick, long maxTick,
            Dictionary<string, TrackRuntime> knownTracks, long foldedTrackCount, bool advanceOnly) =>
            tv != null &&
            tv.Sequence > minSeq &&
            tv.Sequence <= maxSeq &&
            tv.Tick >= minTick &&
            tv.Tick <= maxTick &&
            ModuleCatalog.ValidId(tv.AffiliationId) &&
            ModuleCatalog.ValidId(tv.TrackId) &&
            (knownTracks.TryGetValue(tv.TrackId, out var tvTrack)
                ? (tvTrack.AffiliationId == tv.AffiliationId || (foldedTrackCount > 0 && tv.Tick <= tvTrack.ReceivedTick))
                : foldedTrackCount > 0) &&
            (advanceOnly
                ? tv.PreviousState is "confirmed" or "stale" && tv.NewState is "stale" or "lost" &&
                  tv.Trigger is "age" or "confidence" && tv.ReferenceEventId == null
                : tv.PreviousState is "none" or "confirmed" or "stale" or "lost" or "disproven" &&
                  tv.NewState is "confirmed" or "stale" or "lost" or "disproven" &&
                  tv.Trigger is "detection" or "age" or "confidence" or "policy" or "sweep" or "share" &&
                  (tv.ReferenceEventId == null || ModuleCatalog.ValidId(tv.ReferenceEventId))) &&
            tv.PreviousState != tv.NewState &&
            tv.Confidence is >= 0 and <= 100;

        long prevSeq = 0;
        long prevTick = 0;
        foreach (var tv in image.RecentTransitions)
        {
            if (!IsValidTransition(tv, prevSeq, image.TransitionSequence, prevTick, image.Tick, book.tracks, book.foldedTracks, advanceOnly: false))
                throw new InvalidDataException("Invalid sensor transition history entry in checkpoint.");
            prevSeq = tv.Sequence;
            prevTick = tv.Tick;
            book.recentTransitions.Add(tv);
        }

        string? prevEvId = null;
        foreach (var ev in image.Events)
        {
            if (ev == null || !ModuleCatalog.ValidId(ev.EventId) ||
                (prevEvId != null && StringComparer.Ordinal.Compare(prevEvId, ev.EventId) >= 0) ||
                ev.Tick < 0 || ev.Tick > image.Tick || string.IsNullOrWhiteSpace(ev.RequestHash) ||
                ev.Kind is not ("setPolicy" or "detect" or "sweep" or "share" or "advance") ||
                (ev.Kind == "advance") != (ev.AdvanceResult != null) ||
                (ev.Kind == "sweep") != (ev.SweepResult != null))
                throw new InvalidDataException("Invalid sensor event record in checkpoint.");
            if (ev.AdvanceResult is { } ar)
            {
                if (ar.Tick != ev.Tick || ar.Transitions == null || ar.Transitions.Length > MaxTransitionHistory)
                    throw new InvalidDataException("Invalid advance result payload in sensor checkpoint.");
                long prevArSeq = 0;
                long prevArTick = 0;
                foreach (var artv in ar.Transitions)
                {
                    if (!IsValidTransition(artv, prevArSeq, image.TransitionSequence, prevArTick, ar.Tick, book.tracks, book.foldedTracks, advanceOnly: true))
                        throw new InvalidDataException("Invalid advance result transition payload in sensor checkpoint.");
                    prevArSeq = artv.Sequence;
                    prevArTick = artv.Tick;
                }
            }
            if (ev.SweepResult is { } sr &&
                (sr.Tick != ev.Tick || sr.DisprovenTrackIds == null || sr.DisprovenTrackIds.Any(x => !ModuleCatalog.ValidId(x))))
                throw new InvalidDataException("Invalid sweep result payload in sensor checkpoint.");
            prevEvId = ev.EventId;
            book.eventLog[ev.EventId] = ev;
            book.eventsByTick.Add((ev.Tick, ev.EventId));
        }

        if (book.foldedEvents > 0)
        {
            long oldestEv = book.eventsByTick.Min.Tick;
            int atOldest = 0;
            foreach (var item in book.eventsByTick)
            {
                if (item.Tick > oldestEv) break;
                atOldest++;
            }
            long maxFoldedEv = (long)MaxEvents * (oldestEv + 1L) - atOldest;
            if (book.foldedEvents > maxFoldedEv)
                throw new InvalidDataException("Saved sensor event folding exceeds what its ticks allow.");
        }

        return book;
    }
}
