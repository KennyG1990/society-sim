using System.Security.Cryptography;

namespace SocietySim.Hosting;

public sealed record SustainedActivityRule(
    string ActivityId,
    int Version,
    string SiteId,
    int IntervalTicks,
    int MinDuration,
    int MaxDuration,
    NeedEffect[] EffectsPerInterval,
    string? TargetId = null,
    long? WindowStart = null,
    long? WindowEnd = null,
    int Period = 0,
    int CheckInterval = 1,
    int StopThreshold = 100,
    int SafeInterruptInterval = 1,
    string? RequiredTag = null,
    string? Family = null,
    int Importance = 50,
    bool SafeToInterruptBeforeMin = false)
{
    public bool Equals(SustainedActivityRule? other) =>
        other is not null &&
        ActivityId == other.ActivityId &&
        Version == other.Version &&
        SiteId == other.SiteId &&
        IntervalTicks == other.IntervalTicks &&
        MinDuration == other.MinDuration &&
        MaxDuration == other.MaxDuration &&
        TargetId == other.TargetId &&
        WindowStart == other.WindowStart &&
        WindowEnd == other.WindowEnd &&
        Period == other.Period &&
        CheckInterval == other.CheckInterval &&
        StopThreshold == other.StopThreshold &&
        SafeInterruptInterval == other.SafeInterruptInterval &&
        RequiredTag == other.RequiredTag &&
        Family == other.Family &&
        Importance == other.Importance &&
        SafeToInterruptBeforeMin == other.SafeToInterruptBeforeMin &&
        EffectsPerInterval.SequenceEqual(other.EffectsPerInterval);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActivityId, StringComparer.Ordinal);
        hash.Add(Version);
        hash.Add(SiteId, StringComparer.Ordinal);
        hash.Add(IntervalTicks);
        hash.Add(MinDuration);
        hash.Add(MaxDuration);
        hash.Add(TargetId, StringComparer.Ordinal);
        hash.Add(WindowStart);
        hash.Add(WindowEnd);
        hash.Add(Period);
        hash.Add(CheckInterval);
        hash.Add(StopThreshold);
        hash.Add(SafeInterruptInterval);
        hash.Add(RequiredTag, StringComparer.Ordinal);
        hash.Add(Family, StringComparer.Ordinal);
        hash.Add(Importance);
        hash.Add(SafeToInterruptBeforeMin);
        foreach (var e in EffectsPerInterval) hash.Add(e);
        return hash.ToHashCode();
    }
}

public sealed record SustainedActivityReport(
    string World,
    string EventId,
    string ActorId,
    string OccurrenceId,
    string ActivityId,
    string Phase,
    long Tick,
    int Elapsed = 0,
    bool SafeInterrupt = true,
    string? Reason = null,
    long Revision = 0,
    string? SessionId = null);

public sealed record SustainedCustodyView(
    string? OrderId = null,
    string? SubjectId = null,
    string? OrderStage = null,
    string[]? BorrowedAssetIds = null)
{
    public bool Equals(SustainedCustodyView? other) =>
        other is not null &&
        OrderId == other.OrderId &&
        SubjectId == other.SubjectId &&
        OrderStage == other.OrderStage &&
        (BorrowedAssetIds == null
            ? other.BorrowedAssetIds == null
            : other.BorrowedAssetIds != null && BorrowedAssetIds.SequenceEqual(other.BorrowedAssetIds, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(SubjectId, StringComparer.Ordinal);
        hash.Add(OrderStage, StringComparer.Ordinal);
        if (BorrowedAssetIds != null)
            foreach (var a in BorrowedAssetIds) hash.Add(a, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed record SustainedResumeView(
    string? CommitmentGoalId = null,
    string? OrderId = null,
    string? ProgressToken = null,
    string? BorrowedAssetId = null,
    string? Reason = null);

public sealed record SustainedActivityDecision(
    bool Applied,
    string ActorId,
    string OccurrenceId,
    string ActivityId,
    string SiteId,
    string State,
    string Decision,
    string Reason,
    long Tick,
    long StartedAt,
    int ObservedElapsed,
    int CreditedIntervals,
    SustainedCustodyView Custody,
    SustainedResumeView Resume,
    long? NextCheckTick = null,
    string? PendingReleaseReason = null);

public sealed record SustainedActivityQuery(
    string? ActorId = null,
    string? ActivityId = null,
    string? OccurrenceId = null,
    bool IncludeHistory = false);

public sealed record SustainedActivityStatusView(
    long Tick,
    SustainedActivityRule[] Rules,
    SustainedActivityDecision[] Active,
    SustainedActivityDecision[]? History = null);

internal sealed record SustainedOccurrenceState(
    string OccurrenceId,
    string ActorId,
    string ActivityId,
    int ActivityVersion,
    string SiteId,
    string State,
    string Decision,
    string DecisionReason,
    long StartedAt,
    long LastReportTick,
    int ObservedElapsed,
    int CreditedIntervals,
    int MaxCreditableElapsed,
    bool LastSafeInterrupt,
    string? TargetId = null,
    long? EndedAt = null,
    string? PendingReleaseReason = null);

internal sealed record SustainedEventRecord(
    SustainedActivityReport Report,
    SustainedActivityDecision Decision);

internal sealed record SustainedDeniedEntry(
    string ActorId,
    string ActivityId,
    long Until);

internal sealed record SustainedActivityImage(
    SustainedActivityRule[] Rules,
    SustainedOccurrenceState[] Active,
    string Digest,
    SustainedOccurrenceState[]? History = null,
    SustainedEventRecord[]? Events = null,
    SustainedDeniedEntry[]? Denials = null);

public sealed partial class EngineSession
{
    public bool DefineSustainedActivity(SustainedActivityRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Decisions.DefineSustainedActivity(rule), CurrentMaxTick(), "behavior",
            "defineSustainedActivity", siteId: rule.SiteId, subjectId: rule.ActivityId);
    }

    public SustainedActivityDecision ReportSustainedActivity(SustainedActivityReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        if (!Decisions.HasSustainedEvent(report.EventId))
        {
            if (NetworkInTransit(report.ActorId))
                throw new ArgumentException("In-transit participant cannot report local sustained occupancy.");
            if (report.Tick < NetworkTick)
                throw new ArgumentException("Sustained activity report predates existing settlement network history.");
        }
        var dec = Decisions.ReportSustainedActivity(report, executionSession, identities!, out bool replayed);
        if (replayed) return dec;
        return RecordMutation(dec, report.Tick, "behavior", "reportSustainedActivity",
            actorId: report.ActorId, siteId: dec.SiteId, subjectId: report.Phase, referenceId: report.OccurrenceId);
    }

    public SustainedActivityStatusView SustainedActivityStatus(SustainedActivityQuery? query = null) =>
        Decisions.SustainedActivityStatus(query ?? new(), identities);
}

internal sealed partial class Behavior
{
    private const int MaxSustainedRules = 256;
    private const int MaxSustainedHistory = 16384;
    private const int MaxSustainedEvents = 32768;
    private const int SustainedEventsAfterTrim = MaxSustainedEvents / 4 * 3;

    private readonly Dictionary<(string ActivityId, int Version), SustainedActivityRule> sustainedRulesByVersion = new();
    private readonly Dictionary<string, int> latestSustainedVersion = new(StringComparer.Ordinal);
    private readonly ActorTable<SustainedOccurrenceState> activeSustainedByActor = new();
    private readonly List<SustainedOccurrenceState> sustainedHistory = [];
    private readonly Dictionary<string, SustainedEventRecord> usedSustainedEvents = new(StringComparer.Ordinal);
    // How many of them belong to each actor's running activity. The others belong to activities that are over.
    private readonly Dictionary<string, int> runningSustainedEvents = new(StringComparer.Ordinal);
    private int settledSustainedEvents;
    private readonly Dictionary<(string ActorId, string ActivityId), long> sustainedDeniedUntil = new();
    internal int? RuntimeRetainSustainedEvents { get; set; }
    internal Action<long, string, string>? SustainedReleasedDelta { get; set; }

    private sealed record SustainedCandidate(
        SustainedActivityRule Rule,
        Route Route,
        long Score,
        long WindowEnd);

    internal bool HasSustainedOccupancy(string actorId) =>
        activeSustainedByActor.ContainsKey(actorId);

    internal bool HasSustainedEvent(string eventId) =>
        usedSustainedEvents.ContainsKey(eventId);

    private SustainedActivityRule LatestSustainedRule(string activityId) =>
        sustainedRulesByVersion[(activityId, latestSustainedVersion[activityId])];

    private SustainedActivityRule RuleForOccurrence(SustainedOccurrenceState o) =>
        sustainedRulesByVersion[(o.ActivityId, o.ActivityVersion)];

    private IEnumerable<SustainedActivityRule> OrderedLatestSustainedRules() =>
        latestSustainedVersion.Keys.Order(StringComparer.Ordinal).Select(LatestSustainedRule);

    internal void WakeSustainedActor(string actorId, long? wakeAt = null)
    {
        if (!activeSustainedByActor.TryGetValue(actorId, out var occ) || occ.State == "releasing") return;
        long target = Math.Max(tick, wakeAt ?? tick);
        if (minds.TryGetValue(actorId, out var m) && m.Step == null && !m.Waiting && m.RetiredAt == null && DecidesAt(m) > target)
        {
            queue.Remove(Key(m));
            var updated = m with { Due = target, Priority = Urgency(m.Profile, target) };
            queue.Add(Key(updated));
            minds[actorId] = updated;
        }
    }

    internal void WakeSustainedAtSite(string siteId, long? wakeAt = null)
    {
        if (activeSustainedByActor.Count == 0) return;
        foreach (var occ in activeSustainedByActor.Values.ToArray())
            if (occ.SiteId == siteId) WakeSustainedActor(occ.ActorId, wakeAt);
    }

    internal void WakeAllSustained()
    {
        if (activeSustainedByActor.Count == 0) return;
        foreach (var actorId in activeSustainedByActor.Keys.ToArray())
            WakeSustainedActor(actorId);
    }

    private static (long Start, long End, bool Open) SustainedWindowAt(SustainedActivityRule r, long atTick)
    {
        if (r.WindowStart is not long ws || r.WindowEnd is not long we)
            return (0, MaxTick, true);
        if (r.Period == 0)
            return (ws, we, atTick >= ws && atTick < we);
        long dur = we - ws;
        long wStart = atTick < ws ? ws : ws + (atTick - ws) / r.Period * r.Period;
        long wEnd = Math.Min(MaxTick, wStart + dur);
        return (wStart, wEnd, atTick >= wStart && atTick < wEnd);
    }

    private static long NextSustainedWindowOpen(SustainedActivityRule r, long atTick)
    {
        if (r.WindowStart is not long ws || r.WindowEnd is not long we)
            return atTick;
        var (wStart, _, open) = SustainedWindowAt(r, atTick);
        if (open) return atTick;
        if (r.Period == 0) return atTick < ws ? ws : MaxTick;
        if (atTick < ws) return ws;
        long next = wStart + r.Period;
        return next <= MaxTick ? next : MaxTick;
    }

    private long NextSustainedStartTick(Mind m, Participant actor, ActorIdentity? identity,
        Dictionary<string, Sighting> known, long limitTick)
    {
        if (latestSustainedVersion.Count == 0) return MaxTick;
        bool wantsAny = actor.Levels.Any(l => Level(l, tick) * 100 < needs[l.NeedId].Capacity * Bothers(m.Profile, l.NeedId));
        if (!wantsAny) return MaxTick;
        long earliest = MaxTick;
        foreach (var r in OrderedLatestSustainedRules())
        {
            if (r.RequiredTag != null && (identity == null || !identity.Tags.Contains(r.RequiredTag))) continue;
            if (!r.EffectsPerInterval.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) continue;
            if (retiredSites.Contains(r.SiteId) || (r.TargetId != null && detached.Contains(r.TargetId))) continue;
            if (!known.ContainsKey(r.SiteId)) continue;
            long nextOpen = NextSustainedWindowOpen(r, tick);
            if (nextOpen > tick && nextOpen <= limitTick)
                earliest = Math.Min(earliest, nextOpen);
        }
        return earliest;
    }

    private bool FacilityDeniedForSustained(string actorId, string siteId) =>
        RegionFacilityBlocked?.Invoke(actorId, siteId) == true ||
        (reports.TryGetValue((actorId, siteId), out var rep) &&
         tick - rep.Tick < World.Retention && !rep.Access);

    private bool HazardBlocksSustained(string actorId, string siteId, Dictionary<string, Sighting> known)
    {
        if (hazards.Count == 0 || !AnyActiveHazards()) return false;
        return PerceivedHazardSeverity(siteId, known, out _) > 0;
    }

    private SustainedActivityRule NormalizeSustainedRule(SustainedActivityRule rule, bool restoring)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _ = World;
        ModuleCatalog.CheckId(rule.ActivityId, "activityId");
        ModuleCatalog.CheckId(rule.SiteId, "siteId");
        if (rule.TargetId != null) ModuleCatalog.CheckId(rule.TargetId, "targetId");
        if (rule.RequiredTag != null) ModuleCatalog.CheckId(rule.RequiredTag, "requiredTag");
        if (rule.Family != null) ModuleCatalog.CheckId(rule.Family, "family");

        Site? siteObj = sites.GetValueOrDefault(rule.SiteId);
        Require(siteObj != null, "Unknown sustained activity site.");
        var site = siteObj!;
        Require(rule.Version > 0 &&
            rule.IntervalTicks is >= 1 and <= MaxCost &&
            rule.MinDuration is >= 1 and <= MaxCost &&
            rule.MaxDuration >= rule.MinDuration && rule.MaxDuration <= MaxCost &&
            rule.CheckInterval is >= 1 and <= MaxCost &&
            rule.SafeInterruptInterval is >= 1 and <= MaxCost &&
            rule.StopThreshold is >= 1 and <= 100 &&
            rule.Importance is >= 1 and <= 100 &&
            rule.Period is >= 0 and <= MaxCost &&
            rule.EffectsPerInterval is { Length: > 0 and <= 8 },
            "Invalid sustained activity bounds.");
        Require((rule.WindowStart == null) == (rule.WindowEnd == null),
            "Specify both windowStart and windowEnd or omit both.");
        if (rule.WindowStart is long ws && rule.WindowEnd is long we)
        {
            Require(ws >= 0 && we > ws && we <= MaxTick &&
                (rule.Period == 0 || we - ws <= rule.Period),
                "Invalid sustained activity availability window.");
        }
        else
        {
            Require(rule.Period == 0, "Periodic sustained activity requires explicit windowStart and windowEnd.");
        }
        if (rule.TargetId != null)
            Require(targets.ContainsKey(rule.TargetId) && (restoring || (Map.HasTarget(site.SiteId, rule.TargetId) && !detached.Contains(rule.TargetId))),
                "Unknown or detached sustained activity target.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool hasPositive = false;
        foreach (var e in rule.EffectsPerInterval)
        {
            ArgumentNullException.ThrowIfNull(e);
            ModuleCatalog.CheckId(e.NeedId, "needId");
            Require(needs.TryGetValue(e.NeedId, out var nRule) && seen.Add(e.NeedId) &&
                e.Delta != 0 && Math.Abs(e.Delta) <= nRule.Capacity,
                "Invalid sustained activity need effect.");
            if (e.Delta > 0) hasPositive = true;
        }
        Require(hasPositive, "A sustained activity must declare at least one positive need effect.");

        return rule with
        {
            EffectsPerInterval = rule.EffectsPerInterval.OrderBy(e => e.NeedId, StringComparer.Ordinal).ToArray()
        };
    }

    internal bool DefineSustainedActivity(SustainedActivityRule rule)
    {
        var normalized = NormalizeSustainedRule(rule, restoring: false);
        if (sustainedRulesByVersion.TryGetValue((normalized.ActivityId, normalized.Version), out var existing))
        {
            Require(existing == normalized, "Conflicting sustained activity version.");
            return false;
        }
        if (latestSustainedVersion.TryGetValue(normalized.ActivityId, out int latestVer))
        {
            Require(normalized.Version == latestVer + 1, "Expected next sustained activity version.");
            Require(!activeSustainedByActor.Values.Any(o => o.ActivityId == normalized.ActivityId),
                "Cannot update sustained activity while an occurrence is active.");
        }
        else
        {
            Require(normalized.Version == 1, "New sustained activities start at version 1.");
        }
        SustainedRuleLimit.Require(sustainedRulesByVersion.Count);
        Require(!retiredSites.Contains(normalized.SiteId), "Sustained activity site is retired.");
        sustainedRulesByVersion[(normalized.ActivityId, normalized.Version)] = normalized;
        restsUntil = null;
        latestSustainedVersion[normalized.ActivityId] = normalized.Version;
        return true;
    }

    private SustainedCustodyView BuildSustainedCustody(string actorId)
    {
        string? orderId = null;
        string? subjectId = null;
        string? orderStage = null;
        if (carrying.TryGetValue(actorId, out var oid) && batches.TryGetValue(oid, out var batch))
        {
            orderId = oid;
            subjectId = batch.Order.SubjectId;
            orderStage = batch.OperationProgress?.View.CheckpointId ??
                (batch.Deposit != null ? "deposited" : batch.Completed >= batch.Order.Quantity ? "return" : "inProgress");
        }
        string[]? assetIds = null;
        if (borrowedByHolder.TryGetValue(actorId, out var set) && set.Count > 0)
            assetIds = set.Order(StringComparer.Ordinal).ToArray();
        return new(orderId, subjectId, orderStage, assetIds);
    }

    private bool HasActionableSustainedOrder(
        Mind m,
        int ruleImportance,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore,
        Func<long> waiting,
        Func<Appointment?> lunch)
    {
        if (!carrying.TryGetValue(m.Profile.ActorId, out var oid) || !batches.TryGetValue(oid, out var batch))
            return false;
        if (batch.Order.Importance < ruleImportance) return false;
        long orderScore = OrderValue(m, identity, batch);
        var times = new OrderTimes();
        return FindWork(m, batch, identity, known, routes, out _, dares: hazardActive ? way => HazardAllows(way, orderScore, hereHazardScore) : null, times: times) is { } work &&
            orderScore > waiting() && !KeepsFrom(lunch(), orderScore, m, batch, identity, work, times, known, routes);
    }

    private string? FindDueSustainedObligation(Mind m, int ruleImportance, ActorIdentity? identity)
    {
        if (m.Goals == null) return null;
        string? bestGoalId = null;
        int bestImportance = int.MinValue;
        foreach (var g in m.Goals)
        {
            var c = g.Rule;
            if (!IsGoalLiveAt(c, tick, identity)) continue;
            long horizon = GoalHorizonEnd(c);
            long window = Window(c, tick);
            long winEnd = Math.Min(window + (c.End - c.Start), horizon);
            if (tick < window || tick >= winEnd || g.Fulfilled == window) continue;
            if (c.Importance < ruleImportance) continue;
            if (c.Importance > bestImportance ||
                (c.Importance == bestImportance && string.CompareOrdinal(c.GoalId, bestGoalId) < 0))
            {
                bestImportance = c.Importance;
                bestGoalId = c.GoalId;
            }
        }
        return bestGoalId;
    }

    private AssetReturnOffer? FindBestAssetReturnOffer(
        Mind m,
        ActorIdentities ids,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore)
    {
        string who = m.Profile.ActorId;
        if (!borrowedByHolder.TryGetValue(who, out var set) || set.Count == 0)
            return null;
        AssetReturnOffer? best = null;
        foreach (var assetId in set.Order(StringComparer.Ordinal))
        {
            var a = assets[assetId];
            if (!IsAssetReturnDue(a, who)) continue;
            var offer = FindAssetReturn(m, a, ids, known, routes, out _, out _, out _, hazardActive, hereHazardScore);
            if (offer != null && (best == null || offer.Score > best.Score ||
                (offer.Score == best.Score &&
                 (offer.Asset.ActiveLoan!.DueTick < best.Asset.ActiveLoan!.DueTick ||
                  (offer.Asset.ActiveLoan.DueTick == best.Asset.ActiveLoan.DueTick &&
                   StringComparer.Ordinal.Compare(assetId, best.AssetId) < 0)))))
            {
                best = offer;
            }
        }
        return best;
    }

    private ref struct ReadOnlyStormProbe
    {
        private readonly Behavior host;
        private readonly Mind? prevOutside;
        private readonly (long Worth, string? Place) prevWaitsFor;
        private readonly long? prevLookAgain;
        private readonly long prevFledFrom;
        private readonly long prevHereNow;
        private readonly bool restoreRisky;
        private readonly List<((string Place, int Distance) Key, (int Distance, string Place)[] Goals)>? savedRisky;

        public ReadOnlyStormProbe(Behavior host, Mind m)
        {
            this.host = host;
            prevOutside = host.outside;
            prevWaitsFor = host.waitsFor;
            prevLookAgain = host.lookAgain;
            prevFledFrom = host.fledFrom;
            prevHereNow = host.hereNow;
            restoreRisky = m.Storm != null;
            savedRisky = null;
            if (restoreRisky && host.risky.Count > 0)
            {
                savedRisky = new List<((string, int), (int, string)[])>(host.risky.Count);
                foreach (var kv in host.risky)
                    savedRisky.Add((kv.Key, [.. kv.Value]));
            }
            host.outside = m;
            host.waitsFor = default;
            host.lookAgain = null;
            if (prevOutside == null)
            {
                host.fledFrom = 0;
                host.hereNow = 0;
            }
            if (restoreRisky) host.risky.Clear();
        }

        public void Dispose()
        {
            host.outside = prevOutside;
            host.waitsFor = prevWaitsFor;
            host.lookAgain = prevLookAgain;
            host.fledFrom = prevFledFrom;
            host.hereNow = prevHereNow;
            if (restoreRisky)
            {
                host.risky.Clear();
                if (savedRisky != null)
                    foreach (var (k, vals) in savedRisky)
                        host.risky[k] = [.. vals];
            }
        }
    }

    private string? FindReadySustainedLeadGoal(
        Mind m,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        int ruleImportance,
        bool hazardActive,
        long hereHazardScore,
        long competingValue,
        Func<List<Appointment>> ahead,
        Promises? promised,
        Plan? before = null,
        Func<ActionRule, long>? unmet = null)
    {
        if (m.Directions is not { Length: > 0 } || m.Goals == null || m.Goals.Length == 0) return null;
        string? bestGoalId = null;
        long bestValue = competingValue;
        foreach (var row in m.Directions)
        {
            var d = row.Report;
            GoalState? goalState = null;
            foreach (var gs in m.Goals)
            {
                if (gs.Rule.GoalId == d.GoalId)
                {
                    goalState = gs;
                    break;
                }
            }
            if (goalState == null || goalState.Rule.Importance < ruleImportance) continue;

            // If a promise that they keep right here comes first, and they'd get up for it anyway, they stay in bed until then.
            bool Sleeps(Appointment a) => !MayBegin(a, promised, known) && promised!.All.Any(p =>
                p.Start > tick && p.Route.Distance == 0 && p.Rule.Importance >= ruleImportance &&
                !LeavesTimeFor(p, a.Route.Place, Math.Max(a.Start, tick + a.Route.Distance), known, a.Value, actions[a.Rule.ActionId].Duration));
            // Getting up isn't the same as beginning it. Once they're awake, they see whether they begin it or do something else first.
            bool Keeps(Appointment a) => !Sleeps(a) && ahead().All(b =>
                b.Remembered || b.Rule.GoalId == d.GoalId || !ComesFirst(b, a, promised, known) ||
                LeavesTimeFor(b, a.Route.Place, Math.Max(a.Start, tick + a.Route.Distance), known, a.Value, actions[a.Rule.ActionId].Duration));

            if (ReadLead(m, row, identity, actor, known, routes, out _, out _,
                fits: hazardActive ? a => HazardAllows(a.Route, a.Value, hereHazardScore) && Keeps(a) : null) is not { } lead)
                continue;

            if (lead.Value <= competingValue ||
                (bestGoalId != null && (lead.Value < bestValue || (lead.Value == bestValue && string.CompareOrdinal(d.GoalId, bestGoalId) >= 0))))
                continue;
            if (unmet?.Invoke(AsPromised(m, actor, actions[lead.Rule.ActionId])) >= lead.Value) continue;
            if (tick + lead.Route.Distance < lead.Start) continue;
            if (!hazardActive && !Keeps(lead)) continue;
            if (hazardActive && before != null &&
                LeavesTimeFor(lead, before.First.Route, known, before.Own ?? before.Value, before.First.Rule.Duration))
                continue;

            bestGoalId = d.GoalId;
            bestValue = lead.Value;
        }
        return bestGoalId;
    }

    private string? FindActionableSustainedObligation(
        Mind m,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        int ruleImportance,
        bool hazardActive,
        long hereHazardScore,
        ActorIdentities? ids = null)
    {
        if (m.Goals == null || m.Goals.Length == 0) return null;
        string? dueGoal = FindDueSustainedObligation(m, ruleImportance, identity);
        if (dueGoal == null && m.Directions is not { Length: > 0 }) return null;

        using var stormProbe = new ReadOnlyStormProbe(this, m);
        string id = m.Profile.ActorId;
        var probe = m;
        bool wants = actor.Levels.Any(l => Level(l, tick) * 100 < needs[l.NeedId].Capacity * Bothers(probe.Profile, l.NeedId))
            || HasActiveNeedWatchBelow(probe, actor, tick);
        List<Appointment>? later = null;
        List<Appointment>? ahead = null;
        List<Appointment> All() => ahead ??= Ahead(m, actor, identity, known, routes, hazardActive, hereHazardScore);
        var promised = PromisesOf(m, actor, identity, known, routes, All, hazardActive, hereHazardScore);
        List<Appointment> Later() => later ??= Followed(All(), promised, known);
        var (bestForNeeds, plan) = wants ? PlanForNeeds(probe, actor, identity, known, routes, Later, hazardActive, hereHazardScore) : default;
        var bigger = waitsFor;
        // If the best thing for a need waits for a later commitment, there is something to wait for. That's no reason to get up.
        bool waits = !ReferenceEquals(bestForNeeds, plan);
        long waitingNeed = waits ? bestForNeeds!.Value : 0;
        if (Planner != null)
        {
            var project = Planner.Goal(id);
            bool active = Outstanding(actor, project);
            if (wants || active || project?.Rivals != null)
                plan = Extend(ref probe, actor, identity, known, routes, plan, Later, hazardActive, hereHazardScore);
            wants |= active;
        }
        long Leaves(Plan p) => p.FollowUp is { } next && actions.TryGetValue(next, out var rest) &&
            !AsTheySeeIt(m, actor, rest).Effects.Any(b => b.Delta < 0 && p.First.Rule.Effects.Any(a => a.Delta > 0 && a.NeedId == b.NeedId))
            ? Score(actor, p.First.Rule, tick + p.First.Route.Distance, p.First.Route.Distance, p.First.FamilyOverride) : p.Value;
        bool StepBack(string place, string? target) =>
            (Routes(place, known, id).FirstOrDefault(r => r.Place == target)?.Distance ?? int.MaxValue) >
            (routes.FirstOrDefault(r => r.Place == target)?.Distance ?? int.MaxValue);
        if (plan is { First.Route: { Distance: > 0 } first } && probe.Place != probe.Profile.Home &&
            bigger.Worth > Leaves(plan) && StepBack(first.Place, bigger.Place))
            plan = null;
        plan = Arbitrate(ref probe, actor, Options(probe, identity, known, routes, true), plan, known, hazardActive, hereHazardScore, identity, Later, routes, promised);
        if (plan != null && probe.Choice?.Reason == "commitment" &&
            probe.Choice.GoalId is string cgId &&
            probe.Goals?.FirstOrDefault(g => g.Rule.GoalId == cgId)?.Rule is { } cgRule &&
            cgRule.Importance >= ruleImportance)
        {
            return cgId;
        }
        if (probe.Directions is not { Length: > 0 })
        {
            if (plan == null && !waits && carrying.TryGetValue(id, out var key) && batches.TryGetValue(key, out var b))
            {
                var required = new HashSet<string>(StringComparer.Ordinal);
                long value = OrderValue(probe, identity, b);
                var choice = FindWork(probe, b, identity, known, routes, out _, shortages: required, dares: hazardActive ? way => HazardAllows(way, value, hereHazardScore) : null);
                if (choice == null && required.Count > 0)
                {
                    plan = Search(probe, actor, Options(probe, identity, known, routes, includeRights: agreements.Count > 0, lacks: required)
                        .Where(o => o.Rule.Effects.Any(e => e.Delta > 0 && required.Contains(e.NeedId))), known, hazardActive, hereHazardScore);
                }
            }
            // Keep !waits (waitingNeed == 0, excluding lunch) so pre-lunch exploration for a due unlocated commitment still wakes (PromisedElsewhere.Asleep).
            if (dueGoal != null && wants && plan == null && !waits && WouldExplore(probe, actor, identity, known, routes, Later, hazardActive, hereHazardScore))
            {
                return dueGoal;
            }
            return null;
        }

        // Directions leads follow the same Decide competing-value hierarchy (waitingNeed, lunch, assetOffer, order, PlaceSearch, Unmet).
        var lunch = WaitsFor(probe, actor, identity, known, routes, Later);
        long waiting = Math.Max(waitingNeed, lunch?.Value ?? 0), all = waiting;
        long HoldsBack(AssetReturnOffer? offer) =>
            offer != null && !KeepsFrom(lunch, offer.Score, offer.Path, (offer.SiteId, tick + offer.Path.Distance + 1), known) ? waitingNeed : all;
        var assetOffer = ids != null && HasBorrowedAsset(id)
            ? FindBestAssetReturnOffer(probe, ids, known, routes, hazardActive, hereHazardScore)
            : null;
        if (assetOffer != null && (plan != null || HoldsBack(assetOffer) > 0) &&
            assetOffer.Score <= Math.Max(plan?.Value ?? 0, HoldsBack(assetOffer)))
            assetOffer = null;
        long assetValue = assetOffer?.Score ?? 0;

        int hereSeverity = hazardActive ? PerceivedHazardSeverity(probe.Place, known, out _) : 0;
        bool thinking = hereSeverity == 0 && Planner?.Goal(id)?.Rivals != null && probe.Search?.Cursor != null;
        bool protectedChoice = (probe.Choice?.Tick == tick && probe.Choice.Reason is "commitment" or "right")
            || plan?.First.Rule.AgreementOnly == true
            || (Planner != null && plan != null && Outstanding(actor, Planner.Goal(id)));
        long UnmetForLead(ActionRule? told) => wants && assetOffer == null && !thinking && !protectedChoice &&
            FindUncoveredNeedExploration(probe, actor, identity, known, routes, plan, Later,
                hazardActive, hereHazardScore, hereSeverity, out _, out long w, out _, out _, told) ? w : 0;

        if (carrying.TryGetValue(id, out var ordKey) && batches.TryGetValue(ordKey, out var ordBatch))
        {
            var ordRequired = new HashSet<string>(StringComparer.Ordinal);
            long ordVal = OrderValue(probe, identity, ordBatch);
            var ways = probe.WaitsAt?.OrderId == ordKey && probe.WaitsAt.Roads is { } old ? With(known, old) : known;
            var wayRoutes = ReferenceEquals(ways, known) ? routes : Routes(probe.Place, ways, id);
            var ordTimes = new OrderTimes();
            var ordChoice = FindWork(probe, ordBatch, identity, ways, wayRoutes, out string ordBlocker,
                shortages: ordRequired, dares: hazardActive ? way => HazardAllows(way, ordVal, hereHazardScore) : null, times: ordTimes);
            long ordWaiting = waiting;
            if (ordChoice != null && !KeepsFrom(lunch, ordVal, probe, ordBatch, identity, ordChoice, ordTimes, ways, wayRoutes))
                ordWaiting = waitingNeed;
            if (ordBlocker == "capacityHeld" && ordBatch.Deposit == null && assetOffer == null)
                return null;
            if (ordChoice == null && plan == null && ordWaiting == 0 && ordRequired.Count > 0)
            {
                plan = Search(probe, actor, Options(probe, identity, known, routes, includeRights: agreements.Count > 0)
                    .Where(o => o.Rule.Effects.Any(e => e.Delta > 0 && ordRequired.Contains(e.NeedId))), known, hazardActive, hereHazardScore);
            }
            if (assetOffer != null && (plan != null || HoldsBack(assetOffer) > 0) &&
                assetOffer.Score <= Math.Max(plan?.Value ?? 0, HoldsBack(assetOffer)))
            {
                assetOffer = null;
                assetValue = 0;
            }
            if (dueGoal != null && wants && plan == null && !waits && WouldExplore(probe, actor, identity, known, routes, Later, hazardActive, hereHazardScore))
                return dueGoal;
            bool orderWorks = ordChoice != null && ordVal > Math.Max(Math.Max(plan?.Value ?? 0, ordWaiting), assetValue);
            long leadFloor = Math.Max(Math.Max(Math.Max(plan?.Value ?? 0, ordWaiting), assetValue), ordChoice == null ? 0 : ordVal);
            bool assignedIdle = !orderWorks && (plan != null || hereSeverity > 0 || (ordWaiting == 0 && ordBatch.Deposit != null) ||
                (wants && assetOffer == null && !thinking && !protectedChoice &&
                 FindUncoveredNeedExploration(probe, actor, identity, known, routes, plan, Later,
                     hazardActive, hereHazardScore, hereSeverity, out _, out long lw, out _, out bool nothingLeft) &&
                 nothingLeft && (lw > 0 || LookAnywhere(probe, known, routes, Later, true, hazardActive) != null)));
            return FindReadySustainedLeadGoal(
                probe, actor, identity, known, routes, ruleImportance, hazardActive, hereHazardScore, leadFloor, Later, promised,
                hazardActive ? plan : null, told => orderWorks || !assignedIdle ? 0 : UnmetForLead(told));
        }

        if (dueGoal != null && wants && plan == null && !waits && WouldExplore(probe, actor, identity, known, routes, Later, hazardActive, hereHazardScore))
            return dueGoal;

        long rival = Math.Max(plan?.Value ?? 0, assetValue);
        var search = thinking ? null : FindPlaceSearch(probe, actor, identity, known, routes, rival, Later, hazardActive, hereHazardScore, promised);
        if (search != null && UnmetForLead(null) >= search.Value)
            search = null;
        long unassignedFloor = search?.Value ?? rival;
        return FindReadySustainedLeadGoal(
            probe, actor, identity, known, routes, ruleImportance, hazardActive, hereHazardScore, unassignedFloor, Later, promised,
            hazardActive ? plan : null, UnmetForLead);
    }

    private string? FindDueSustainedAsset(string actorId, int ruleImportance)
    {
        if (!borrowedByHolder.TryGetValue(actorId, out var set) || set.Count == 0) return null;
        foreach (var aid in set.Order(StringComparer.Ordinal))
        {
            var a = assets[aid];
            if (a.Status == "borrowed" && a.ActiveLoan is { } loan &&
                IsAssetReturnDue(a, actorId) &&
                (loan.Importance >= ruleImportance || loan.DueTick <= tick))
                return aid;
        }
        return null;
    }

    private string? FindActionableSustainedAsset(
        Mind m,
        ActorIdentities? ids,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        int ruleImportance,
        bool hazardActive,
        long hereHazardScore,
        Func<long> waiting,
        Func<Appointment?> lunch)
    {
        if (ids == null || !HasBorrowedAsset(m.Profile.ActorId)) return null;
        var offer = PlanDueAssetReturn(m, ids, known, routes, hazardActive, hereHazardScore).Offer;
        return offer != null && offer.Asset.ActiveLoan is { } loan &&
            (loan.Importance >= ruleImportance || loan.DueTick <= tick) && offer.Score > waiting() &&
            !KeepsFrom(lunch(), offer.Score, offer.Path, (offer.SiteId, tick + offer.Path.Distance + 1), known)
            ? offer.AssetId
            : null;
    }

    private SustainedResumeView BuildSustainedResume(Mind m, Participant actor, ActorIdentity? identity,
        int importance, string? releaseReason, ActorIdentities? ids = null)
    {
        int minImportance = releaseReason == "obligation" ? importance : 1;
        string? goalId = FindDueSustainedObligation(m, minImportance, identity);
        if (goalId == null && identity != null && m.Directions is { Length: > 0 } && m.Goals is { Length: > 0 })
        {
            var looked = Look(m);
            var known = BuildPlanningKnown(looked);
            var routes = Routes(looked.Place, known, looked.Profile.ActorId);
            bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
            long hereHazardScore = hazardActive ? DangerScore(looked, PerceivedHazardSeverity(looked.Place, known, out _)) : 0;
            goalId = FindActionableSustainedObligation(looked, actor, identity, known, routes, minImportance, hazardActive, hereHazardScore, ids);
        }
        // If the one they got up for is over meanwhile, another one that's open now still counts, even if it isn't as important.
        goalId ??= FindDueSustainedObligation(m, 1, identity);
        string? orderId = carrying.GetValueOrDefault(m.Profile.ActorId);
        string? progToken = m.Progress is { State: "paused" or "ready" } p ? p.Token : null;
        string? assetId = null;
        if (borrowedByHolder.TryGetValue(m.Profile.ActorId, out var set) && set.Count > 0)
        {
            foreach (var aid in set.Order(StringComparer.Ordinal))
            {
                var a = assets[aid];
                if (IsAssetReturnDue(a, m.Profile.ActorId)) { assetId = aid; break; }
            }
            assetId ??= set.Order(StringComparer.Ordinal).FirstOrDefault();
        }
        string reason = releaseReason switch
        {
            "obligation" => "obligation",
            "order" => "order",
            "borrowedAsset" => "borrowedAsset",
            _ when goalId != null => "obligation",
            _ when assetId != null && FindDueSustainedAsset(m.Profile.ActorId, 0) != null => "borrowedAsset",
            _ when orderId != null => "order",
            _ when progToken != null => "progress",
            _ => "idle"
        };
        return new(goalId, orderId, progToken, assetId, reason);
    }

    private SustainedActivityDecision ToSustainedDecision(
        bool applied,
        SustainedOccurrenceState occ,
        Mind m,
        Participant actor,
        ActorIdentity? identity,
        SustainedActivityRule rule,
        ActorIdentities? ids = null)
    {
        long? nextCheck = occ.State == "occupied"
            ? Math.Min(occ.LastReportTick + rule.CheckInterval,
                Math.Min((long)occ.StartedAt + occ.MaxCreditableElapsed, SustainedWindowAt(rule, tick).End))
            : null;
        var custody = BuildSustainedCustody(occ.ActorId);
        var resume = BuildSustainedResume(m, actor, identity, rule.Importance, occ.PendingReleaseReason ?? occ.DecisionReason, ids);
        return new(
            applied,
            occ.ActorId,
            occ.OccurrenceId,
            occ.ActivityId,
            occ.SiteId,
            occ.State,
            occ.Decision,
            occ.DecisionReason,
            tick,
            occ.StartedAt,
            occ.ObservedElapsed,
            occ.CreditedIntervals,
            custody,
            resume,
            nextCheck,
            occ.PendingReleaseReason);
    }

    private static bool IsStickySustainedLossReason(string? reason) =>
        reason is "accessLost" or "missingTarget" or "retired" or "hazard" or "ineligible" or "needDepleted";

    private bool SustainedCreditFrozen(
        SustainedOccurrenceState occ,
        SustainedActivityRule rule,
        ActorIdentity identity,
        Dictionary<string, Sighting> known) =>
        (occ.State == "releasing" && IsStickySustainedLossReason(occ.DecisionReason)) ||
        retiredSites.Contains(rule.SiteId) ||
        (rule.TargetId != null && detached.Contains(rule.TargetId)) ||
        FacilityDeniedForSustained(occ.ActorId, rule.SiteId) ||
        HazardBlocksSustained(occ.ActorId, rule.SiteId, known) ||
        (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag));

    private string? FindHardSustainedOverride(SustainedOccurrenceState occ, SustainedActivityRule rule,
        Mind m, ActorIdentity? identity, Dictionary<string, Sighting> known, int elapsed, bool needDepleted)
    {
        if (m.RetiredAt != null || retiredSites.Contains(rule.SiteId)) return "retired";
        if (rule.TargetId != null && detached.Contains(rule.TargetId)) return "missingTarget";
        if (FacilityDeniedForSustained(occ.ActorId, rule.SiteId)) return "accessLost";
        if (HazardBlocksSustained(occ.ActorId, rule.SiteId, known)) return "hazard";
        if (rule.RequiredTag != null && (identity == null || !identity.Tags.Contains(rule.RequiredTag))) return "ineligible";
        var (_, winEnd, open) = SustainedWindowAt(rule, tick);
        if (!open || tick >= winEnd) return "windowEnded";
        if (elapsed >= rule.MaxDuration) return "maxDuration";
        if (elapsed >= occ.MaxCreditableElapsed) return "windowEnded";
        if (needDepleted) return "needDepleted";
        return null;
    }

    private bool IsSustainedRecovered(SustainedActivityRule rule, Participant actor, long atTick)
    {
        foreach (var e in rule.EffectsPerInterval)
        {
            if (e.Delta <= 0) continue;
            var ls = actor.Levels.FirstOrDefault(l => l.NeedId == e.NeedId);
            if (ls == null) return false;
            var nRule = needs[e.NeedId];
            if (Level(ls, atTick) * 100L < (long)nRule.Capacity * rule.StopThreshold)
                return false;
        }
        return true;
    }

    private (string Decision, string Reason, string? PendingReason) EvaluateSustainedOccupancy(
        SustainedOccurrenceState occ,
        SustainedActivityRule rule,
        Mind m,
        Participant actor,
        ActorIdentity identity,
        ActorIdentities? ids,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore,
        int elapsed,
        bool safeInterrupt,
        bool needDepleted)
    {
        if (FindHardSustainedOverride(occ, rule, m, identity, known, elapsed, needDepleted) is string hardReason)
            return ("endEarly", hardReason, null);

        long? waits = null;
        long Waiting() => waits ??= WaitingNeed(m, actor, identity, known, routes, hazardActive, hereHazardScore);
        // If they'd sleep through what they've promised, it's no reason to stay in bed.
        Appointment? Lunch() => WaitsFor(m, actor, identity, known, routes, () => Ahead(m, actor, identity, known, routes, hazardActive, hereHazardScore), hereHazardScore) is { } lunch
            ? AllOf(lunch.All.Where(l => !SleepsThrough(l, rule, occ.StartedAt, known))) : null;
        string? softReason = null;
        if (FindActionableSustainedObligation(m, actor, identity, known, routes, rule.Importance, hazardActive, hereHazardScore, ids) != null)
            softReason = "obligation";
        else if (FindActionableSustainedAsset(m, ids, known, routes, rule.Importance, hazardActive, hereHazardScore, Waiting, Lunch) != null)
            softReason = "borrowedAsset";
        else if (HasActionableSustainedOrder(m, rule.Importance, identity, known, routes, hazardActive, hereHazardScore, Waiting, Lunch))
            softReason = "order";
        else if (elapsed >= rule.MinDuration && IsSustainedRecovered(rule, actor, tick))
            softReason = "recovered";

        if (softReason == null)
            return ("continue", "continuing", null);

        bool canInterruptDuration = elapsed >= rule.MinDuration || (softReason != "recovered" && rule.SafeToInterruptBeforeMin);
        bool atSafePoint = safeInterrupt && (elapsed == 0 || elapsed % rule.SafeInterruptInterval == 0);
        if (canInterruptDuration && atSafePoint)
            return ("endEarly", softReason, null);

        return ("continue", "continuing", softReason);
    }

    private (SustainedOccurrenceState Updated, Participant Actor, bool NeedDepleted) CreditSustainedIntervals(
        SustainedOccurrenceState occ,
        SustainedActivityRule rule,
        Participant actor,
        int nextElapsed)
    {
        int capped = Math.Min(nextElapsed, occ.MaxCreditableElapsed);
        int targetIntervals = capped / rule.IntervalTicks;
        if (targetIntervals <= occ.CreditedIntervals)
            return (occ with { ObservedElapsed = nextElapsed, LastReportTick = tick }, actor, false);

        var levels = actor.Levels.ToArray();
        int credited = occ.CreditedIntervals;
        bool depleted = false;
        for (int i = occ.CreditedIntervals + 1; i <= targetIntervals; i++)
        {
            long stepTick = Math.Min(tick, occ.StartedAt + (long)i * rule.IntervalTicks);
            if (rule.EffectsPerInterval.Length > 0)
                BeforeNeedMutation?.Invoke(actor.ActorId, stepTick);
            foreach (var e in rule.EffectsPerInterval)
            {
                int idx = Array.FindIndex(levels, l => l.NeedId == e.NeedId);
                if (idx < 0) continue;
                var cur = levels[idx];
                long evalTick = Math.Max(cur.At, stepTick);
                int currentVal = Level(cur, evalTick);
                int raw = currentVal + e.Delta;
                int clamped = Math.Clamp(raw, 0, needs[e.NeedId].Capacity);
                if (e.Delta < 0 && raw <= 0) depleted = true;
                levels[idx] = cur with { Level = clamped, At = evalTick };
            }
            if (rule.EffectsPerInterval.Length > 0)
            {
                actor = actor with { Levels = (LevelState[])levels.Clone() };
                actors[actor.ActorId] = actor;
            }
            credited = i;
            if (depleted) break;
        }
        return (occ with
        {
            ObservedElapsed = nextElapsed,
            LastReportTick = tick,
            CreditedIntervals = credited
        }, actor, depleted);
    }

    private (SustainedOccurrenceState Released, Participant UpdatedActor) CompleteSustainedRelease(
        SustainedOccurrenceState occ,
        SustainedActivityRule rule,
        Mind m,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        int elapsed,
        string? reason)
    {
        bool freezeLoss = SustainedCreditFrozen(occ, rule, identity, known);
        var (creditedOcc, updatedActor, depleted) = freezeLoss
            ? (occ with { ObservedElapsed = elapsed, LastReportTick = tick }, actor, false)
            : CreditSustainedIntervals(occ, rule, actor, elapsed);
        actor = updatedActor;
        string endedReason = IsStickySustainedLossReason(creditedOcc.DecisionReason)
            ? creditedOcc.DecisionReason
            : (reason ?? creditedOcc.DecisionReason);
        string? hard = FindHardSustainedOverride(creditedOcc, rule, m, identity, known, creditedOcc.ObservedElapsed, depleted);
        if (!IsStickySustainedLossReason(endedReason) && IsStickySustainedLossReason(hard))
            endedReason = hard!;
        else if (reason == null && endedReason is "entered" or "continuing" && hard != null)
            endedReason = hard;
        var nextOcc = creditedOcc with
        {
            State = "released",
            Decision = "ended",
            DecisionReason = endedReason,
            EndedAt = tick,
            LastReportTick = tick,
            PendingReleaseReason = null
        };
        ArchiveSustainedOccurrence(nextOcc);
        WakeMindTick(minds[occ.ActorId], tick);
        return (nextOcc, actor);
    }

    internal SustainedActivityDecision PreemptSustainedOccupancy(
        SustainedOccurrenceState occ,
        int? elapsed,
        string reason,
        ActorIdentities ids)
    {
        var m = minds[occ.ActorId];
        var actor = actors[occ.ActorId];
        var identity = ids.Resolve(new(ActorId: occ.ActorId))
            ?? throw new ArgumentException("Unknown actor identity.");
        var rule = RuleForOccurrence(occ);
        SustainedOccurrenceState nextOcc;
        if (occ.State == "entering")
        {
            nextOcc = occ with
            {
                State = "denied",
                Decision = "denied",
                DecisionReason = reason,
                LastReportTick = tick,
                EndedAt = tick,
                PendingReleaseReason = null
            };
            ArchiveSustainedOccurrence(nextOcc);
            sustainedDeniedUntil[(occ.ActorId, occ.ActivityId)] = Math.Min(MaxTick, tick + 1);
            WakeMindTick(minds[occ.ActorId], tick + 1);
        }
        else
        {
            if (hazards.Count > 0) RefreshHazards();
            var known = BuildPlanningKnown(Look(m));
            (nextOcc, actor) = CompleteSustainedRelease(
                occ, rule, m, actor, identity, known, elapsed ?? occ.ObservedElapsed, reason);
        }
        return ToSustainedDecision(true, nextOcc, minds[occ.ActorId], actor, identity, rule, ids);
    }

    private void ArchiveSustainedOccurrence(SustainedOccurrenceState ended)
    {
        activeSustainedByActor.Remove(ended.ActorId);
        if (runningSustainedEvents.Remove(ended.ActorId, out int events)) settledSustainedEvents += events;
        if (sustainedHistory.Count >= MaxSustainedHistory)
            sustainedHistory.RemoveAt(0);
        sustainedHistory.Add(ended);
        if (minds.TryGetValue(ended.ActorId, out var m) && m.RetiredAt == null && m.Step is not { ActionId: null })
        {
            SustainedReleasedDelta?.Invoke(tick, ended.ActorId, m.Place);
            ShareNewsWith(ended.ActorId);
        }
    }

    internal SustainedActivityDecision ReportSustainedActivity(
        SustainedActivityReport report,
        string session,
        ActorIdentities ids,
        out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(report);
        _ = World;
        Require(report.World == world, "Sustained activity world mismatch.");
        ModuleCatalog.CheckId(report.EventId, "eventId");
        ModuleCatalog.CheckId(report.ActorId, "actorId");
        ModuleCatalog.CheckId(report.OccurrenceId, "occurrenceId");
        ModuleCatalog.CheckId(report.ActivityId, "activityId");
        Require(report.Phase is "entered" or "entryDenied" or "occupied" or "released" or "releaseBlocked",
            "Unknown sustained activity phase.");
        if (report.Reason != null) ModuleCatalog.CheckId(report.Reason, "reason");

        if (World.Execution == "mixed") CheckSession(session, report.SessionId);
        else Require(report.SessionId == null, "Unexpected sustained session.");
        var durable = report with { SessionId = null };

        if (usedSustainedEvents.TryGetValue(durable.EventId, out var prevEvent))
        {
            Require(prevEvent.Report == durable, "Conflicting sustained eventId replay.");
            replayed = true;
            return prevEvent.Decision with { Applied = false };
        }

        Require(report.Tick == tick, "Sustained activity report tick must match the behavior clock.");
        if (!minds.TryGetValue(report.ActorId, out var m) || m.RetiredAt != null)
            throw new ArgumentException("Unknown or retired actor for sustained activity.");
        if (World.Execution == "mixed")
            Require(report.Revision == (m.Owner?.Revision ?? 0), "Stale sustained activity owner revision.");
        else
            Require(report.Revision == 0, "Unexpected execution revision outside mixed mode.");

        Require(latestSustainedVersion.ContainsKey(report.ActivityId), "Unknown sustained activity rule.");
        var actor = actors[report.ActorId];
        var identity = ids.Resolve(new(ActorId: report.ActorId))
            ?? throw new ArgumentException("Unknown actor identity.");
        if (hazards.Count > 0) RefreshHazards();
        var known = BuildPlanningKnown(Look(m));
        var routes = Routes(m.Place, known, m.Profile.ActorId);
        bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
        long hereHazardScore = hazardActive ? DangerScore(m, PerceivedHazardSeverity(m.Place, known, out _)) : 0;

        if (!activeSustainedByActor.TryGetValue(report.ActorId, out var occ) ||
            occ.OccurrenceId != report.OccurrenceId || occ.ActivityId != report.ActivityId)
            throw new ArgumentException("No matching active sustained occurrence.");
        var rule = RuleForOccurrence(occ);

        long enteredWinEnd = 0;
        switch (report.Phase)
        {
            case "entered":
                Require(occ.State == "entering" && report.Elapsed == 0,
                    "Entry confirmation requires entering state and zero elapsed.");
                Require(!retiredSites.Contains(rule.SiteId) &&
                    (rule.TargetId == null || !detached.Contains(rule.TargetId)) &&
                    !FacilityDeniedForSustained(report.ActorId, rule.SiteId),
                    "Sustained activity site or target is unavailable for entry.");
                bool open;
                (_, enteredWinEnd, open) = SustainedWindowAt(rule, tick);
                Require(open && enteredWinEnd > tick, "Sustained activity window is closed.");
                if (rule.RequiredTag != null)
                    Require(identity.Tags.Contains(rule.RequiredTag), "Actor lacks required tag for sustained entry.");
                break;
            case "entryDenied":
                Require(occ.State == "entering" && report.Elapsed == 0,
                    "Entry denial requires entering state and zero elapsed.");
                break;
            case "occupied":
                Require(occ.State is "occupied" or "releasing", "Occupancy report requires active occupied occurrence.");
                ValidateSustainedElapsed(occ, report.Elapsed);
                break;
            case "releaseBlocked":
                Require(occ.State == "releasing", "Release block requires releasing state.");
                Require(report.Elapsed >= occ.ObservedElapsed && report.Elapsed <= occ.ObservedElapsed + (tick - occ.LastReportTick) &&
                    report.Elapsed <= tick - occ.StartedAt,
                    "Invalid elapsed progress on release block.");
                break;
            case "released":
                Require(occ.State is "occupied" or "releasing", "Release confirmation requires occupied or releasing state.");
                ValidateSustainedElapsed(occ, report.Elapsed);
                break;
            default:
                throw new ArgumentException("Unknown sustained phase.");
        }

        if (RuntimeRetainSustainedEvents is int retainEvents && retainEvents < MaxSustainedEvents)
        {
            // Only those of activities that are over can go here. Counting the others too would search the list again at every report.
            int trigger = Math.Min(MaxSustainedEvents, Math.Max(retainEvents * 2, retainEvents + 256));
            if (settledSustainedEvents >= trigger)
                CompactSustainedEventsInMemory(retainEvents, emergencyTrimActive: false);
            if (usedSustainedEvents.Count >= MaxSustainedEvents)
            {
                string? endingOcc = report.Phase is "released" or "entryDenied" ? occ.OccurrenceId : null;
                CompactSustainedEventsInMemory(retainEvents, emergencyTrimActive: true, endingOcc);
            }
        }
        SustainedEventLimit.Require(usedSustainedEvents.Count, null, RuntimeRetainSustainedEvents);

        SustainedOccurrenceState nextOcc;
        switch (report.Phase)
        {
            case "entered":
            {
                int maxCredit = (int)Math.Min(rule.MaxDuration, Math.Min(MaxCost, enteredWinEnd - tick));
                nextOcc = occ with
                {
                    State = "occupied",
                    Decision = "continue",
                    DecisionReason = "entered",
                    StartedAt = tick,
                    LastReportTick = tick,
                    ObservedElapsed = 0,
                    CreditedIntervals = 0,
                    MaxCreditableElapsed = Math.Max(0, maxCredit),
                    LastSafeInterrupt = report.SafeInterrupt && rule.SafeToInterruptBeforeMin
                };
                // They get up only for what they would really do then, and in a storm that depends on what they know about it.
                string initDec, initReason;
                string? pendingRel;
                using (new ReadOnlyStormProbe(this, m))
                {
                    (initDec, initReason, pendingRel) = EvaluateSustainedOccupancy(
                        nextOcc, rule, m, actor, identity, ids, known, routes, hazardActive, hereHazardScore,
                        0, nextOcc.LastSafeInterrupt, false);
                }
                if (initDec == "endEarly")
                {
                    nextOcc = nextOcc with
                    {
                        State = "releasing",
                        Decision = "endEarly",
                        DecisionReason = initReason,
                        PendingReleaseReason = null
                    };
                }
                else
                {
                    nextOcc = nextOcc with { PendingReleaseReason = pendingRel };
                }
                activeSustainedByActor[report.ActorId] = nextOcc;
                RememberStay(report.ActorId, rule, gotIn: true);
                if (minds[report.ActorId] is { Lookout: not null } looking) minds[report.ActorId] = looking with { Lookout = Afresh(looking.Lookout) };
                ScheduleSustainedWake(minds[report.ActorId], nextOcc, rule, identity);
                break;
            }
            case "entryDenied":
            {
                Require(occ.State == "entering" && report.Elapsed == 0,
                    "Entry denial requires entering state and zero elapsed.");
                nextOcc = occ with
                {
                    State = "denied",
                    Decision = "denied",
                    DecisionReason = report.Reason ?? "entryDenied",
                    LastReportTick = tick,
                    EndedAt = tick,
                    PendingReleaseReason = null
                };
                ArchiveSustainedOccurrence(nextOcc);
                RememberStay(report.ActorId, rule, gotIn: false);
                sustainedDeniedUntil[(report.ActorId, report.ActivityId)] = Math.Min(MaxTick, tick + 1);
                WakeMindTick(minds[report.ActorId], tick + 1);
                break;
            }
            case "occupied":
            {
                Require(occ.State is "occupied" or "releasing", "Occupancy report requires active occupied occurrence.");
                ValidateSustainedElapsed(occ, report.Elapsed);
                bool freezeLoss = SustainedCreditFrozen(occ, rule, identity, known);
                var (creditedOcc, updatedActor, depleted) = freezeLoss
                    ? (occ with { ObservedElapsed = report.Elapsed, LastReportTick = tick }, actor, false)
                    : CreditSustainedIntervals(occ, rule, actor, report.Elapsed);
                actor = updatedActor;
                creditedOcc = creditedOcc with { LastSafeInterrupt = report.SafeInterrupt };
                if (creditedOcc.State == "releasing")
                {
                    string? hard = FindHardSustainedOverride(creditedOcc, rule, m, identity, known, creditedOcc.ObservedElapsed, depleted);
                    string relReason = !IsStickySustainedLossReason(creditedOcc.DecisionReason) && IsStickySustainedLossReason(hard)
                        ? hard!
                        : creditedOcc.DecisionReason;
                    nextOcc = creditedOcc with { Decision = "endEarly", DecisionReason = relReason, PendingReleaseReason = null };
                }
                else
                {
                    string decKind, reason;
                    string? pendingRel;
                    using (new ReadOnlyStormProbe(this, m))
                    {
                        (decKind, reason, pendingRel) = EvaluateSustainedOccupancy(
                            creditedOcc, rule, m, actor, identity, ids, known, routes, hazardActive, hereHazardScore,
                            creditedOcc.ObservedElapsed, report.SafeInterrupt, depleted);
                    }
                    nextOcc = decKind == "endEarly"
                        ? creditedOcc with { State = "releasing", Decision = "endEarly", DecisionReason = reason, PendingReleaseReason = null }
                        : creditedOcc with { Decision = "continue", DecisionReason = reason, PendingReleaseReason = pendingRel };
                }
                activeSustainedByActor[report.ActorId] = nextOcc;
                ScheduleSustainedWake(minds[report.ActorId], nextOcc, rule, identity);
                break;
            }
            case "releaseBlocked":
            {
                Require(occ.State == "releasing", "Release block requires releasing state.");
                Require(report.Elapsed >= occ.ObservedElapsed && report.Elapsed <= occ.ObservedElapsed + (tick - occ.LastReportTick) &&
                    report.Elapsed <= tick - occ.StartedAt,
                    "Invalid elapsed progress on release block.");
                string nextReason = IsStickySustainedLossReason(occ.DecisionReason)
                    ? occ.DecisionReason
                    : (report.Reason ?? occ.DecisionReason);
                if (!IsStickySustainedLossReason(nextReason) &&
                    FindHardSustainedOverride(occ, rule, m, identity, known, report.Elapsed, false) is string hard &&
                    IsStickySustainedLossReason(hard))
                {
                    nextReason = hard;
                }
                nextOcc = occ with
                {
                    State = "releasing",
                    Decision = "endEarly",
                    DecisionReason = nextReason,
                    ObservedElapsed = report.Elapsed,
                    LastReportTick = tick,
                    LastSafeInterrupt = report.SafeInterrupt
                };
                activeSustainedByActor[report.ActorId] = nextOcc;
                ScheduleSustainedWake(minds[report.ActorId], nextOcc, rule, identity);
                break;
            }
            case "released":
            {
                Require(occ.State is "occupied" or "releasing", "Release confirmation requires occupied or releasing state.");
                ValidateSustainedElapsed(occ, report.Elapsed);
                (nextOcc, actor) = CompleteSustainedRelease(occ, rule, m, actor, identity, known, report.Elapsed, report.Reason);
                break;
            }
            default:
                throw new ArgumentException("Unknown sustained phase.");
        }

        var resultDecision = ToSustainedDecision(true, nextOcc, minds[report.ActorId], actor, identity, rule, ids);
        var stored = new SustainedEventRecord(durable, resultDecision);
        usedSustainedEvents[durable.EventId] = stored;
        CountSustainedEvent(stored);
        return resultDecision;
    }

    private void ValidateSustainedElapsed(SustainedOccurrenceState occ, int elapsed)
    {
        long maxDelta = tick - occ.LastReportTick;
        long totalElapsedCap = tick - occ.StartedAt;
        Require(elapsed >= occ.ObservedElapsed &&
            elapsed - occ.ObservedElapsed <= maxDelta &&
            elapsed <= totalElapsedCap,
            "Observed elapsed cannot exceed confirmed host clock advancement.");
    }

    private long CapSustainedWake(long wakeTick) =>
        Math.Min(Math.Min(MaxTick, tick + MaxCost), Math.Max(tick, wakeTick));

    private long CapSustainedFutureWake(long wakeTick) =>
        Math.Min(tick + MaxCost, Math.Max(tick + 1, wakeTick));

    private void WakeMindTick(Mind m, long wakeTick)
    {
        long target = CapSustainedWake(wakeTick);
        if (m.Step != null || m.Waiting || m.RetiredAt != null) return;
        if (m.Due != target)
        {
            queue.Remove(Key(m));
            var updated = m with { Due = target, Priority = target == tick ? Urgency(m.Profile, tick) : 0 };
            queue.Add(Key(updated));
            minds[m.Profile.ActorId] = updated;
        }
    }

    private long NextSustainedLeadWake(
        Mind m,
        Participant actor,
        ActorIdentity? identity,
        int ruleImportance,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore)
    {
        if (identity == null || m.Directions is not { Length: > 0 } || m.Goals == null || m.Goals.Length == 0) return MaxTick;
        using var stormProbe = new ReadOnlyStormProbe(this, m);
        long next = MaxTick;
        List<Appointment>? later = null, ahead = null;
        List<Appointment> All() => ahead ??= Ahead(m, actor, identity, known, routes, hazardActive, hereHazardScore);
        // Awake, they'd keep the promise and do their share for the group afterwards, if it can wait. So they get up for it as well.
        var promised = PromisesOf(m, actor, identity, known, routes, All, hazardActive, hereHazardScore);
        List<Appointment> Later() => later ??= Followed(All(), promised, known);
        foreach (var row in m.Directions)
        {
            var d = row.Report;
            GoalState? goalState = null;
            foreach (var gs in m.Goals)
            {
                if (gs.Rule.GoalId == d.GoalId)
                {
                    goalState = gs;
                    break;
                }
            }
            if (goalState == null || goalState.Rule.Importance < ruleImportance) continue;

            // Whether a share for the group comes first is only clear once it's time to leave, so it never keeps them from looking.
            bool Keeps(Appointment a) => Later().All(b =>
                b.Remembered || b.Rule.ProjectId != null || b.Rule.GoalId == d.GoalId || b.Value <= a.Value ||
                LeavesTimeFor(b, a.Route.Place, Math.Max(a.Start, tick + a.Route.Distance), known, a.Value, actions[a.Rule.ActionId].Duration));

            if (ReadLead(m, row, identity, actor, known, routes, out _, out _,
                fits: hazardActive ? a => HazardAllows(a.Route, a.Value, hereHazardScore) && Keeps(a) : null) is not { } lead)
            {
                // It's too late for this time. Once that's over, they look when they have to leave for the next one.
                var c = goalState.Rule;
                long over = Math.Min(Window(c, tick) + (c.End - c.Start), GoalHorizonEnd(c)) - actions[c.ActionId].Duration + 1;
                if (c.Period > 0 && over > tick && over < next) next = over;
                continue;
            }

            if (!hazardActive && !Keeps(lead)) continue;
            long depart = lead.Start - lead.Route.Distance;
            if (depart > tick && depart < next) next = depart;
        }
        return next;
    }

    private void ScheduleSustainedWake(Mind m, SustainedOccurrenceState occ, SustainedActivityRule rule, ActorIdentity? identity)
    {
        if (m.Step != null || m.Waiting || m.RetiredAt != null) return;
        long target = CapSustainedFutureWake(MaxTick);
        if (occ.State == "entering")
        {
            var (_, winEnd, _) = SustainedWindowAt(rule, tick);
            target = CapSustainedFutureWake(winEnd);
        }
        else if (occ.State == "occupied")
        {
            var (_, winEnd, _) = SustainedWindowAt(rule, tick);
            long due = winEnd;
            long nextCommit = NextCommitmentStart(m, tick, identity);
            if (nextCommit > tick) due = Math.Min(due, nextCommit);
            if (identity != null && m.Directions is { Length: > 0 } && m.Goals is { Length: > 0 })
            {
                var looked = Look(m);
                var leadKnown = BuildPlanningKnown(looked);
                var leadRoutes = Routes(looked.Place, leadKnown, looked.Profile.ActorId);
                bool leadHazard = hazards.Count > 0 && AnyActiveHazards();
                long leadHereHazard = leadHazard ? DangerScore(looked, PerceivedHazardSeverity(looked.Place, leadKnown, out _)) : 0;
                long nextLead = NextSustainedLeadWake(looked, actors[looked.Profile.ActorId], identity, rule.Importance, leadKnown, leadRoutes, leadHazard, leadHereHazard);
                if (nextLead > tick) due = Math.Min(due, nextLead);
            }
            long nextAsset = NextActorAssetDueTick(m.Profile.ActorId);
            if (nextAsset > tick) due = Math.Min(due, nextAsset);
            if (hazards.Count > 0 && AnyActiveHazards() && EarliestActiveHazardUntil() is long hu && hu > tick)
                due = Math.Min(due, hu);
            target = CapSustainedFutureWake(due);
        }
        if (m.Due != target)
        {
            queue.Remove(Key(m));
            var updated = m with { Due = target, Priority = 0 };
            queue.Add(Key(updated));
            minds[m.Profile.ActorId] = updated;
        }
    }

    private Mind HandleActiveSustainedInThink(
        Mind mind,
        SustainedOccurrenceState occ,
        Participant actor,
        ActorIdentity identity,
        ActorIdentities ids,
        Dictionary<string, Sighting> known)
    {
        var rule = RuleForOccurrence(occ);
        if (occ.State == "entering")
        {
            bool blocked = retiredSites.Contains(rule.SiteId) ||
                (rule.TargetId != null && detached.Contains(rule.TargetId)) ||
                FacilityDeniedForSustained(occ.ActorId, rule.SiteId) ||
                HazardBlocksSustained(occ.ActorId, rule.SiteId, known) ||
                !SustainedWindowAt(rule, tick).Open ||
                (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag));
            if (blocked)
            {
                string reason = retiredSites.Contains(rule.SiteId) ? "retired"
                    : rule.TargetId != null && detached.Contains(rule.TargetId) ? "missingTarget"
                    : FacilityDeniedForSustained(occ.ActorId, rule.SiteId) ? "accessLost"
                    : HazardBlocksSustained(occ.ActorId, rule.SiteId, known) ? "hazard"
                    : rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag) ? "ineligible"
                    : "windowEnded";
                ArchiveSustainedOccurrence(occ with
                {
                    State = "cancelled",
                    Decision = "abandoned",
                    DecisionReason = reason,
                    EndedAt = tick,
                    PendingReleaseReason = null
                });
                sustainedDeniedUntil[(occ.ActorId, rule.ActivityId)] = Math.Min(MaxTick, tick + 1);
                return mind with { Due = tick, Priority = Urgency(mind.Profile, tick), Choice = new(tick, "sustainedCancel", occ.OccurrenceId) };
            }
            long due = CapSustainedFutureWake(SustainedWindowAt(rule, tick).End);
            string chReason = mind.Choice?.Reason == "sustainedStart" && mind.Choice.GoalId == occ.OccurrenceId && mind.Choice.Tick == tick
                ? "sustainedEntering" : mind.Choice?.Reason ?? "sustainedEntering";
            return mind with { Due = due, Priority = 0, Choice = new(tick, chReason, occ.OccurrenceId) };
        }
        if (occ.State == "releasing")
        {
            string chReason = mind.Choice?.Reason == "sustainedRelease" && mind.Choice.GoalId == occ.OccurrenceId && mind.Choice.Tick == tick
                ? "sustainedReleasing" : mind.Choice?.Reason ?? "sustainedReleasing";
            return mind with { Due = CapSustainedFutureWake(MaxTick), Priority = 0, Choice = new(tick, chReason, occ.OccurrenceId) };
        }
        // occupied
        var routes = Routes(mind.Place, known, mind.Profile.ActorId);
        bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
        long hereHazardScore = hazardActive ? DangerScore(mind, PerceivedHazardSeverity(mind.Place, known, out _)) : 0;
        // Soft interruptions require a fresh host SafeInterrupt confirmation at the current tick; stale prior-tick flags must not end early.
        bool freshSafePoint = occ.LastReportTick == tick && occ.LastSafeInterrupt;
        var (decKind, reason2, pendingRel) = EvaluateSustainedOccupancy(
            occ, rule, mind, actor, identity, ids, known, routes, hazardActive, hereHazardScore,
            occ.ObservedElapsed, freshSafePoint, false);
        if (decKind == "endEarly")
        {
            var relOcc = occ with
            {
                State = "releasing",
                Decision = "endEarly",
                DecisionReason = reason2,
                PendingReleaseReason = null
            };
            activeSustainedByActor[occ.ActorId] = relOcc;
            return mind with
            {
                Due = CapSustainedFutureWake(MaxTick),
                Priority = 0,
                Choice = new(tick, "sustainedRelease", occ.OccurrenceId)
            };
        }
        if (pendingRel != occ.PendingReleaseReason)
            activeSustainedByActor[occ.ActorId] = occ with { PendingReleaseReason = pendingRel };
        var (_, winEnd2, _) = SustainedWindowAt(rule, tick);
        long nextDue = winEnd2;
        long nextCommit2 = NextCommitmentStart(mind, tick, identity);
        if (nextCommit2 > tick) nextDue = Math.Min(nextDue, nextCommit2);
        if (mind.Directions is { Length: > 0 } && mind.Goals is { Length: > 0 })
        {
            long nextLead2 = NextSustainedLeadWake(mind, actor, identity, rule.Importance, known, routes, hazardActive, hereHazardScore);
            if (nextLead2 > tick) nextDue = Math.Min(nextDue, nextLead2);
        }
        long nextAsset2 = NextActorAssetDueTick(occ.ActorId);
        if (nextAsset2 > tick) nextDue = Math.Min(nextDue, nextAsset2);
        if (hazards.Count > 0 && AnyActiveHazards() && EarliestActiveHazardUntil() is long hu2 && hu2 > tick)
            nextDue = Math.Min(nextDue, hu2);
        return mind with
        {
            Due = CapSustainedFutureWake(nextDue),
            Priority = 0,
            Choice = new(tick, "sustainedContinue", occ.OccurrenceId)
        };
    }

    private const int MaxStays = 32;

    // Whoever is turned away learns from it, as from an action that fails. They only start to remember that when it happens for the first time, so for all others nothing changes. How often they've got in before that counts as well.
    private void RememberStay(string actorId, SustainedActivityRule rule, bool gotIn)
    {
        var mind = minds[actorId];
        var prior = mind.Stays?.FirstOrDefault(s => s.ActivityId == rule.ActivityId && s.Version == rule.Version);
        if (prior == null && gotIn) return;
        int wins = prior?.Wins ?? Math.Min(63, sustainedHistory.Count(o => o.ActorId == actorId && o.ActivityId == rule.ActivityId && o.ActivityVersion == rule.Version && o.State == "released")), losses = prior?.Losses ?? 0;
        if (wins + losses >= 64) { wins /= 2; losses /= 2; }
        if (gotIn) wins++; else losses++;
        minds[actorId] = mind with { Stays = [.. (mind.Stays ?? []).Where(s => s != prior).TakeLast(MaxStays - 1),
            new(rule.ActivityId, rule.Version, wins, losses) { FailedAt = gotIn ? null : tick }] };
    }

    private static StayExperience? StayAt(Mind mind, SustainedActivityRule rule) => mind.Stays?.FirstOrDefault(s => s.ActivityId == rule.ActivityId && s.Version == rule.Version);

    private void ValidateStays(Mind mind)
    {
        if (mind.Stays is not { } stays) return;
        Require(stays.Length is > 0 and <= MaxStays && stays.All(s => s != null && s.Wins >= 0 && s.Losses >= 0 && (long)s.Wins + s.Losses <= 64 &&
                s.ActivityId != null && s.Version > 0 && s.Version <= latestSustainedVersion.GetValueOrDefault(s.ActivityId) && (s.FailedAt == null ? s.Wins > 0 : s.FailedAt >= 0 && s.FailedAt <= tick && s.Losses > 0)) &&
            stays.DistinctBy(s => (s.ActivityId, s.Version)).Count() == stays.Length, "Invalid saved experience.");
    }

    // They were turned away the last time, not long ago, and by now they'd give it less than even odds. If they've never got in, that takes three refusals, after one success six, after two nine.
    private bool HardlyGetsIn(Mind mind, SustainedActivityRule rule) => StayAt(mind, rule) is { FailedAt: long at } s && s.Losses > 3 * s.Wins + 2 && tick - at < World.Retention;

    private IEnumerable<SustainedCandidate> ViableSustainedCandidates(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore,
        HashSet<string>? requiredNeeds = null,
        List<SustainedCandidate>? stormBlocked = null)
    {
        if (latestSustainedVersion.Count == 0) yield break;
        foreach (var r in OrderedLatestSustainedRules())
        {
            if (r.RequiredTag != null && !identity.Tags.Contains(r.RequiredTag)) continue;
            if (sustainedDeniedUntil.TryGetValue((mind.Profile.ActorId, r.ActivityId), out long denyUntil) && tick < denyUntil) continue;
            if (retiredSites.Contains(r.SiteId) || (r.TargetId != null && detached.Contains(r.TargetId))) continue;
            if (FacilityDeniedForSustained(mind.Profile.ActorId, r.SiteId)) continue;
            var liked = routes.FirstOrDefault(rt => rt.Place == r.SiteId);
            if (liked == null || !known.ContainsKey(r.SiteId)) continue;
            if (liked.Distance > 0 && society?.Avoid(mind.Profile.ActorId, r.SiteId, tick) == true) continue;
            if (!r.EffectsPerInterval.All(e => actor.Levels.Any(l => l.NeedId == e.NeedId))) continue;
            if (IsSustainedRecovered(r, actor, tick)) continue;
            List<SustainedCandidate>? ruleBlocked = stormBlocked == null ? null : [];
            if (Ways(liked, mind.Place, known, mind.Profile.ActorId, hazardActive).Select(way => By(r, way, ruleBlocked)).FirstOrDefault(c => c != null) is { } candidate)
                yield return candidate;
            else if (ruleBlocked is { Count: > 0 })
                stormBlocked!.AddRange(ruleBlocked);
        }

        // Nothing if they can't do it, or it isn't worth it, this way.
        SustainedCandidate? By(SustainedActivityRule r, Route route, List<SustainedCandidate>? blocked)
        {
            long arrival = tick + route.Distance;
            if (arrival >= MaxTick) return null;
            var (_, winEnd, open) = SustainedWindowAt(r, arrival);
            if (!open || winEnd <= arrival) return null;
            int minReq = r.SafeToInterruptBeforeMin ? r.IntervalTicks : r.MinDuration;
            if (winEnd - arrival < minReq) return null;

            bool motivates = false;
            long gain = 0;
            int maxAvailIntervals = (int)Math.Min(r.MaxDuration, Math.Min(MaxCost, winEnd - arrival)) / r.IntervalTicks;
            if (maxAvailIntervals <= 0) return null;
            foreach (var e in r.EffectsPerInterval)
            {
                var ls = actor.Levels.First(l => l.NeedId == e.NeedId);
                var nRule = needs[e.NeedId];
                int cur = Level(ls, arrival);
                // Wanted and worth by what is missing now, not on arrival. Otherwise a place could count only because it's far away.
                int now = Level(ls, tick);
                if (e.Delta > 0 && now * 100L < (long)nRule.Capacity * r.StopThreshold &&
                    (now * 100L < (long)nRule.Capacity * Bothers(mind.Profile, e.NeedId) || requiredNeeds?.Contains(e.NeedId) == true))
                    motivates = true;
                long before = Math.Max(0, nRule.Capacity - now);
                long after = Math.Max(0L, Math.Min(nRule.Capacity, (long)now + (long)e.Delta * maxAvailIntervals));
                if (e.Delta < 0 && cur + e.Delta < 0)
                {
                    gain = 0;
                    motivates = false;
                    break;
                }
                long afterDef = Math.Max(0, nRule.Capacity - after);
                gain += nRule.Weight * (before * before - afterDef * afterDef);
            }
            if (!motivates || gain <= 0) return null;
            long score = Math.Max(1L, gain - route.Distance);
            // What they expect of it. It's never more than if they had never been turned away.
            if (StayAt(mind, r) is { } stay) score = Math.Max(1L, Math.Min(score, score * 2 * (stay.Wins + 1) / (stay.Wins + stay.Losses + 2)));
            if (r.Family != null)
            {
                int bps = FamilyPreferenceBps(mind.Profile.ActorId, r.Family, tick);
                if (bps != 10_000)
                    score = Math.Max(1L, (long)((System.Numerics.BigInteger)score * bps / 10_000));
            }
            if (hazardActive)
            {
                if (HazardBlocksSustained(mind.Profile.ActorId, r.SiteId, known)) return null;
                if (!HazardAllows(route, score, hereHazardScore))
                {
                    blocked?.Add(new(r, route, score, winEnd));
                    return null;
                }
            }
            return new(r, route, score, winEnd);
        }
    }

    private SustainedCandidate? BestSustainedCandidate(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore,
        HashSet<string>? requiredNeeds = null,
        List<SustainedCandidate>? stormBlocked = null)
    {
        SustainedCandidate? best = null;
        foreach (var cand in ViableSustainedCandidates(mind, actor, identity, known, routes, hazardActive, hereHazardScore, requiredNeeds, stormBlocked))
        {
            if (best == null || cand.Score > best.Score || cand.Score == best.Score && cand.Route.Distance < best.Route.Distance)
                best = cand;
        }
        return best;
    }

    private void AddSustainedCoveredNeeds(
        Mind mind,
        Participant actor,
        ActorIdentity identity,
        Dictionary<string, Sighting> known,
        List<Route> routes,
        bool hazardActive,
        long hereHazardScore,
        HashSet<string> coveredNeeds)
    {
        foreach (var cand in ViableSustainedCandidates(mind, actor, identity, known, routes, hazardActive, hereHazardScore))
        {
            // Where they hardly get in doesn't keep them from looking for something else. It stays in the running, by what they expect of it.
            if (HardlyGetsIn(mind, cand.Rule)) continue;
            foreach (var e in cand.Rule.EffectsPerInterval)
            {
                if (e.Delta <= 0) continue;
                var ls = actor.Levels.First(l => l.NeedId == e.NeedId);
                var nRule = needs[e.NeedId];
                if (Level(ls, tick) * 100L < (long)nRule.Capacity * cand.Rule.StopThreshold)
                    coveredNeeds.Add(e.NeedId);
            }
        }
    }

    private bool HasDefinedSustainedReliefForNeed(string needId, Participant actor, ActorIdentity identity)
    {
        foreach (var r in OrderedLatestSustainedRules())
        {
            if (retiredSites.Contains(r.SiteId) || (r.TargetId != null && detached.Contains(r.TargetId))) continue;
            if (r.RequiredTag != null && !identity.Tags.Contains(r.RequiredTag)) continue;
            bool hasPos = false;
            bool tracksAll = true;
            foreach (var e in r.EffectsPerInterval)
            {
                if (!actor.Levels.Any(l => l.NeedId == e.NeedId))
                {
                    tracksAll = false;
                    break;
                }
                if (e.NeedId == needId && e.Delta > 0)
                    hasPos = true;
            }
            if (tracksAll && hasPos) return true;
        }
        return false;
    }

    private Mind BeginSustainedStart(Mind mind, SustainedCandidate cand)
    {
        string id = mind.Profile.ActorId;
        var r = cand.Rule;
        string occId = "sustained-" + Hash(new { world, id, r.ActivityId, r.Version, tick, mind.Turns })[..16];
        var occ = new SustainedOccurrenceState(
            occId,
            id,
            r.ActivityId,
            r.Version,
            r.SiteId,
            "entering",
            "start",
            "start",
            tick,
            tick,
            0,
            0,
            (int)Math.Min(r.MaxDuration, Math.Min(MaxCost, cand.WindowEnd - tick)),
            r.SafeToInterruptBeforeMin,
            r.TargetId,
            null,
            null);
        activeSustainedByActor[id] = occ;
        mind = ClearDiscretionaryForPreemption(mind, "sustained");
        if (mind.Shelter != null && sites[mind.Place].Sheltered != true)
            mind = mind with { Shelter = null };
        return mind with
        {
            Step = null,
            Waiting = false,
            Due = CapSustainedWake(cand.WindowEnd),
            Priority = 0,
            Choice = new(tick, "sustainedStart", occId, cand.WindowEnd, cand.Score)
        };
    }

    internal SustainedActivityStatusView SustainedActivityStatus(SustainedActivityQuery query, ActorIdentities? ids)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = World;
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.ActivityId != null) ModuleCatalog.CheckId(query.ActivityId, "activityId");
        if (query.OccurrenceId != null) ModuleCatalog.CheckId(query.OccurrenceId, "occurrenceId");

        bool MatchOcc(SustainedOccurrenceState o) =>
            (query.ActorId == null || o.ActorId == query.ActorId) &&
            (query.ActivityId == null || o.ActivityId == query.ActivityId) &&
            (query.OccurrenceId == null || o.OccurrenceId == query.OccurrenceId);

        SustainedActivityDecision Project(SustainedOccurrenceState o) =>
            ToSustainedDecision(
                false,
                o,
                minds[o.ActorId],
                actors[o.ActorId],
                ids?.Resolve(new(ActorId: o.ActorId)),
                RuleForOccurrence(o),
                ids);

        var rulesOut = sustainedRulesByVersion.Values
            .Where(r => query.ActivityId == null || r.ActivityId == query.ActivityId)
            .OrderBy(r => r.ActivityId, StringComparer.Ordinal)
            .ThenBy(r => r.Version)
            .Select(r => r with { EffectsPerInterval = [.. r.EffectsPerInterval] })
            .ToArray();

        var activeOut = activeSustainedByActor.Values
            .Where(MatchOcc)
            .OrderBy(o => o.ActorId, StringComparer.Ordinal)
            .Select(Project)
            .ToArray();

        SustainedActivityDecision[]? historyOut = query.IncludeHistory
            ? sustainedHistory.Where(MatchOcc).Select(Project).ToArray()
            : null;

        return new(tick, rulesOut, activeOut, historyOut);
    }

    // A later report of the same occurrence says more than this one.
    private bool IsSuperseded(SustainedEventRecord rec) => rec.Report.Phase == "occupied" &&
        activeSustainedByActor.TryGetValue(rec.Report.ActorId, out var occ) &&
        occ.OccurrenceId == rec.Report.OccurrenceId &&
        rec.Report.Elapsed < occ.ObservedElapsed;

    private void CountSustainedEvent(SustainedEventRecord rec)
    {
        string actor = rec.Report.ActorId;
        if (activeSustainedByActor.TryGetValue(actor, out var occ) && occ.OccurrenceId == rec.Report.OccurrenceId)
            runningSustainedEvents[actor] = runningSustainedEvents.GetValueOrDefault(actor) + 1;
        else
            settledSustainedEvents++;
    }

    private void CountSustainedEvents()
    {
        runningSustainedEvents.Clear();
        settledSustainedEvents = 0;
        foreach (var rec in usedSustainedEvents.Values) CountSustainedEvent(rec);
    }

    // The events that must stay. With the setting off all do.
    private int SustainedEventsInUse
    {
        get
        {
            if (!SustainedEventLimit.On(RuntimeRetainSustainedEvents)) return usedSustainedEvents.Count;
            var running = activeSustainedByActor.Values.Select(o => o.OccurrenceId).ToHashSet(StringComparer.Ordinal);
            int settled = usedSustainedEvents.Values.Count(e => !running.Contains(e.Report.OccurrenceId));
            return Math.Min(settled, RuntimeRetainSustainedEvents!.Value) +
                usedSustainedEvents.Values.Count(e => running.Contains(e.Report.OccurrenceId) && !IsSuperseded(e));
        }
    }

    private List<SustainedEventRecord> FilterSustainedEvents(int retain, bool emergencyTrimActive, string? endingOccurrenceId = null)
    {
        var activeOccIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var occ in activeSustainedByActor.Values)
            if (occ.OccurrenceId != endingOccurrenceId)
                activeOccIds.Add(occ.OccurrenceId);

        var protectedEvents = new List<SustainedEventRecord>();
        var settledEvents = new List<SustainedEventRecord>();
        foreach (var rec in usedSustainedEvents.Values)
        {
            if (activeOccIds.Contains(rec.Report.OccurrenceId))
                protectedEvents.Add(rec);
            else
                settledEvents.Add(rec);
        }

        int keepSettledCount = Math.Min(Math.Max(0, retain), settledEvents.Count);
        IEnumerable<SustainedEventRecord> keptSettled = settledEvents;
        if (settledEvents.Count > keepSettledCount)
        {
            settledEvents.Sort(static (a, b) =>
            {
                int cmp = a.Report.Tick.CompareTo(b.Report.Tick);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Report.EventId, b.Report.EventId);
            });
            keptSettled = settledEvents.Skip(settledEvents.Count - keepSettledCount);
        }

        var result = new List<SustainedEventRecord>(protectedEvents.Count + keepSettledCount);
        result.AddRange(protectedEvents);
        result.AddRange(keptSettled);

        if (emergencyTrimActive && result.Count >= MaxSustainedEvents)
        {
            var supersededOccupied = new List<SustainedEventRecord>();
            var trimmed = new List<SustainedEventRecord>(result.Count);
            foreach (var rec in result)
            {
                if (IsSuperseded(rec))
                {
                    supersededOccupied.Add(rec);
                }
                else
                {
                    trimmed.Add(rec);
                }
            }
            // Room for just one more would mean the same search again at the next report.
            int roomNeeded = result.Count - SustainedEventsAfterTrim;
            if (supersededOccupied.Count > roomNeeded)
            {
                supersededOccupied.Sort(static (a, b) =>
                {
                    int cmp = a.Report.Tick.CompareTo(b.Report.Tick);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.Report.EventId, b.Report.EventId);
                });
                for (int i = roomNeeded; i < supersededOccupied.Count; i++)
                    trimmed.Add(supersededOccupied[i]);
            }
            return trimmed;
        }
        return result;
    }

    private void CompactSustainedEventsInMemory(int retain, bool emergencyTrimActive, string? endingOccurrenceId = null)
    {
        var kept = FilterSustainedEvents(retain, emergencyTrimActive, endingOccurrenceId);
        usedSustainedEvents.Clear();
        foreach (var rec in kept)
            usedSustainedEvents[rec.Report.EventId] = rec;
        CountSustainedEvents();
    }

    private SustainedActivityImage? CaptureSustained(int? retainSustainedEvents = null)
    {
        if (sustainedRulesByVersion.Count == 0 && activeSustainedByActor.Count == 0 &&
            sustainedHistory.Count == 0 && usedSustainedEvents.Count == 0 && sustainedDeniedUntil.Count == 0)
            return null;

        var rules = sustainedRulesByVersion.Values
            .OrderBy(r => r.ActivityId, StringComparer.Ordinal)
            .ThenBy(r => r.Version)
            .Select(r => r with { EffectsPerInterval = [.. r.EffectsPerInterval] })
            .ToArray();
        var active = activeSustainedByActor.Values
            .OrderBy(o => o.ActorId, StringComparer.Ordinal)
            .ToArray();
        var history = sustainedHistory.Count == 0 ? null : sustainedHistory.ToArray();
        IEnumerable<SustainedEventRecord> eventSource = retainSustainedEvents is int retain
            ? FilterSustainedEvents(retain, emergencyTrimActive: false)
            : usedSustainedEvents.Values;
        var eventArray = eventSource.OrderBy(e => e.Report.EventId, StringComparer.Ordinal).ToArray();
        var events = eventArray.Length == 0 ? null : eventArray;
        var denials = sustainedDeniedUntil.Count == 0
            ? null
            : sustainedDeniedUntil.Select(kv => new SustainedDeniedEntry(kv.Key.ActorId, kv.Key.ActivityId, kv.Value))
                .OrderBy(d => d.ActorId, StringComparer.Ordinal)
                .ThenBy(d => d.ActivityId, StringComparer.Ordinal)
                .ToArray();

        string digest = Hash(new { world, rules, active, history, events, denials });
        return new(rules, active, digest, history, events, denials);
    }

    private void RestoreSustainedActivities(SustainedActivityImage? image, ActorIdentities directory)
    {
        if (image == null) return;
        ArgumentNullException.ThrowIfNull(image.Rules);
        ArgumentNullException.ThrowIfNull(image.Active);
        Require(image.Rules.Length <= MaxSustainedRules, "Invalid sustained rule count.");

        SustainedActivityRule? prevRule = null;
        foreach (var rawRule in image.Rules)
        {
            var norm = NormalizeSustainedRule(rawRule, restoring: true);
            int expectedVer = latestSustainedVersion.GetValueOrDefault(norm.ActivityId, 0) + 1;
            bool inOrder = prevRule == null ||
                string.CompareOrdinal(prevRule.ActivityId, norm.ActivityId) < 0 ||
                (prevRule.ActivityId == norm.ActivityId && prevRule.Version < norm.Version);
            Require(rawRule == norm && inOrder && norm.Version == expectedVer &&
                sustainedRulesByVersion.TryAdd((norm.ActivityId, norm.Version), norm),
                "Invalid, unordered, or duplicate saved sustained rule.");
            latestSustainedVersion[norm.ActivityId] = norm.Version;
            restsUntil = null;
            prevRule = norm;
        }

        var seenOccurrenceIds = new HashSet<string>(StringComparer.Ordinal);
        string? prevActiveActor = null;
        void ValidateOcc(SustainedOccurrenceState o, bool isActive)
        {
            ArgumentNullException.ThrowIfNull(o);
            ModuleCatalog.CheckId(o.OccurrenceId, "occurrenceId");
            ModuleCatalog.CheckId(o.ActorId, "actorId");
            ModuleCatalog.CheckId(o.ActivityId, "activityId");
            if (o.DecisionReason != null) ModuleCatalog.CheckId(o.DecisionReason, "decisionReason");
            if (o.PendingReleaseReason != null) ModuleCatalog.CheckId(o.PendingReleaseReason, "pendingReleaseReason");
            Require(seenOccurrenceIds.Add(o.OccurrenceId), "Duplicate sustained occurrenceId.");
            Require(minds.TryGetValue(o.ActorId, out var mObj), "Unknown actor for saved sustained occurrence.");
            Require(sustainedRulesByVersion.TryGetValue((o.ActivityId, o.ActivityVersion), out var ruleObj),
                "Unknown rule version for saved sustained occurrence.");
            var m = mObj!;
            var rule = ruleObj!;
            Require(o.SiteId == rule.SiteId && o.TargetId == rule.TargetId &&
                directory.Resolve(new(ActorId: o.ActorId)) != null,
                "Invalid saved sustained occurrence reference.");
            var (_, winEndAtStart, openAtStart) = SustainedWindowAt(rule, o.StartedAt);
            int maxPossibleAtStart = openAtStart
                ? (int)Math.Min(rule.MaxDuration, Math.Min(MaxCost, Math.Max(0L, winEndAtStart - o.StartedAt)))
                : -1;
            Require(o.StartedAt >= 0 && o.StartedAt <= tick && o.LastReportTick >= o.StartedAt && o.LastReportTick <= tick &&
                o.ObservedElapsed >= 0 && o.ObservedElapsed <= o.LastReportTick - o.StartedAt &&
                openAtStart && o.MaxCreditableElapsed >= 0 && o.MaxCreditableElapsed <= maxPossibleAtStart &&
                o.CreditedIntervals >= 0 && (long)o.CreditedIntervals * rule.IntervalTicks <= Math.Min(o.ObservedElapsed, o.MaxCreditableElapsed),
                "Invalid saved sustained timing or interval credit.");
            if (isActive)
            {
                bool actorInOrder = prevActiveActor == null || string.CompareOrdinal(prevActiveActor, o.ActorId) < 0;
                bool validState = o.State switch
                {
                    "entering" => o.Decision == "start" && o.ObservedElapsed == 0 && o.CreditedIntervals == 0 &&
                        o.LastReportTick == o.StartedAt && o.PendingReleaseReason == null,
                    "occupied" => o.Decision == "continue",
                    "releasing" => o.Decision == "endEarly" && o.PendingReleaseReason == null,
                    _ => false
                };
                Require(actorInOrder && validState && o.EndedAt == null &&
                    m.RetiredAt == null && m.Place == o.SiteId && m.Step == null && !m.Waiting &&
                    activeSustainedByActor.TryAdd(o.ActorId, o),
                    "Invalid active sustained occurrence.");
                prevActiveActor = o.ActorId;
            }
            else
            {
                bool validArchive = o.State switch
                {
                    "denied" => o.Decision == "denied" && o.ObservedElapsed == 0 && o.CreditedIntervals == 0 &&
                        o.EndedAt == o.LastReportTick && o.PendingReleaseReason == null,
                    "cancelled" => o.Decision == "abandoned" && o.ObservedElapsed == 0 && o.CreditedIntervals == 0 &&
                        o.LastReportTick == o.StartedAt && o.PendingReleaseReason == null,
                    "released" => o.Decision == "ended" && o.EndedAt == o.LastReportTick && o.PendingReleaseReason == null,
                    _ => false
                };
                Require(validArchive && o.EndedAt is long ended &&
                    ended >= o.StartedAt && ended <= tick && ended >= o.LastReportTick,
                    "Invalid archived sustained occurrence.");
                sustainedHistory.Add(o);
            }
        }

        foreach (var a in image.Active) ValidateOcc(a, true);
        if (image.History != null)
        {
            Require(image.History.Length <= MaxSustainedHistory, "Invalid sustained history count.");
            foreach (var h in image.History) ValidateOcc(h, false);
        }
        if (image.Events != null)
        {
            Require(image.Events.Length <= MaxSustainedEvents, "Invalid sustained event count.");
            string? prevEventId = null;
            foreach (var ev in image.Events)
            {
                ArgumentNullException.ThrowIfNull(ev);
                var rep = ev.Report;
                ArgumentNullException.ThrowIfNull(rep);
                ArgumentNullException.ThrowIfNull(ev.Decision);
                ModuleCatalog.CheckId(rep.EventId, "eventId");
                ModuleCatalog.CheckId(rep.ActorId, "actorId");
                ModuleCatalog.CheckId(rep.OccurrenceId, "occurrenceId");
                ModuleCatalog.CheckId(rep.ActivityId, "activityId");
                if (rep.Reason != null) ModuleCatalog.CheckId(rep.Reason, "reason");
                bool eventInOrder = prevEventId == null || string.CompareOrdinal(prevEventId, rep.EventId) < 0;
                Require(eventInOrder && rep.World == world && rep.SessionId == null && rep.Tick >= 0 && rep.Tick <= tick &&
                    rep.Elapsed >= 0 && rep.Elapsed <= rep.Tick && rep.Revision >= 0 &&
                    rep.Phase is "entered" or "entryDenied" or "occupied" or "released" or "releaseBlocked" &&
                    minds.ContainsKey(rep.ActorId) && latestSustainedVersion.ContainsKey(rep.ActivityId) &&
                    ev.Decision.ActorId == rep.ActorId && ev.Decision.OccurrenceId == rep.OccurrenceId &&
                    ev.Decision.ActivityId == rep.ActivityId && ev.Decision.Tick == rep.Tick &&
                    usedSustainedEvents.TryAdd(rep.EventId, ev),
                    "Invalid saved sustained event record.");
                prevEventId = rep.EventId;
            }
        }
        if (image.Denials != null)
        {
            SustainedDeniedEntry? prevDenial = null;
            long maxDenialUntil = Math.Min(MaxTick, tick + 1);
            foreach (var d in image.Denials)
            {
                ArgumentNullException.ThrowIfNull(d);
                ModuleCatalog.CheckId(d.ActorId, "actorId");
                ModuleCatalog.CheckId(d.ActivityId, "activityId");
                bool inOrder = prevDenial == null ||
                    string.CompareOrdinal(prevDenial.ActorId, d.ActorId) < 0 ||
                    (prevDenial.ActorId == d.ActorId && string.CompareOrdinal(prevDenial.ActivityId, d.ActivityId) < 0);
                Require(inOrder && minds.ContainsKey(d.ActorId) && latestSustainedVersion.ContainsKey(d.ActivityId) &&
                    d.Until >= 0 && d.Until <= maxDenialUntil &&
                    sustainedDeniedUntil.TryAdd((d.ActorId, d.ActivityId), d.Until),
                    "Invalid saved sustained denial.");
                prevDenial = d;
            }
        }
        CountSustainedEvents();
        Require(CaptureSustained()?.Digest == image.Digest, "Invalid sustained activity checkpoint.");
    }
}
