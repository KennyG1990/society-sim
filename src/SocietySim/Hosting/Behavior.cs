using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

internal sealed record LevelState(string NeedId, int Initial, int Level, long At)
{
    public NeedReconciliation? LastReconciliation { get; init; }
}
internal sealed record Setback(string ActionId, int Version, string TargetId, long Until);
internal sealed record Participant(string ActorId, LevelState[] Levels, string? InputHash = null, Decision? Last = null,
    Setback? Avoid = null);
internal sealed record Store(Supply Last, int Units, int Reserved)
{
    public TargetReconciliation? LastReconciliation { get; init; }
    public TargetReplenishmentState? Replenishment { get; init; }
    public TargetReplenishmentChange? LastReplenishmentChange { get; init; }
}
internal sealed record NeedDeltaCompaction(int FoldedCount, Dictionary<string, string> FoldedHashes);
internal sealed record BehaviorImage(int Version, long Tick, BehaviorDefinitions Definitions, Participant[] Actors, Store[] Targets,
    AutonomyImage? Autonomy = null)
{
    public NeedDelta[]? NeedDeltas { get; init; }
    public NeedDeltaCompaction? CompactedNeedDeltas { get; init; }
    public InclinationImage? Inclinations { get; init; }
    public ActionMemoryRule? ActionMemory { get; init; }
    public PlaceChoiceImage? PlaceChoice { get; init; }
    public Ladder[]? Ladders { get; init; }
    public GroupImage[]? Groups { get; init; }
    /// <summary>1 if people have an eye of their own. Left out in worlds from before that.</summary>
    public int? Judgment { get; init; }
}

/// <summary>Single session owner. Replace immutable rows on mutation so background saves retain their generation.</summary>
internal sealed partial class Behavior(string world)
{
    internal const int MaxNeedDeltas = 65_536;
    internal const int MaxFoldedNeedDeltas = 1_000_000;
    private readonly ActorTable<Participant> actors = new();
    private readonly Dictionary<string, Store> targets = new(StringComparer.Ordinal);
    private readonly Queue<NeedDelta> needDeltas = [];
    private readonly Dictionary<string, (NeedDelta Delta, long Number)> needDeltasById = new(StringComparer.Ordinal);
    private long nextNeedDeltaNumber;
    // While folding is on, the fingerprints and the count cover only the changes made at needDeltaTick.
    private readonly Dictionary<string, string> foldedNeedDeltaHashes = new(StringComparer.Ordinal);
    private int needDeltasThisTick;
    private long needDeltaTick;
    private int foldedNeedDeltas;
    internal int FoldedNeedDeltaCount => foldedNeedDeltas;
    internal int? RuntimeRetainNeedDeltas { get; set; }
    private bool FoldsNeedDeltas => RuntimeRetainNeedDeltas < MaxNeedDeltas;
    private string NeedDeltaFingerprint(NeedDelta d) => Hash(d)[..32];
    internal Func<string, ActionRule, long, int>? AffectBias { get; set; }
    internal Action<string, long>? BeforeNeedMutation { get; set; }
    internal Func<string, string, bool>? RegionOperationBlocked { get; set; }
    internal Func<string, string, bool>? RegionFacilityBlocked { get; set; }
    internal Func<string, string, string, bool>? RegionTransitBlocked { get; set; }
    /// <summary>Every affiliation that a region names. No other one makes a difference at a border.</summary>
    internal Func<HashSet<string>>? RegionNames { get; set; }
    /// <summary>All places that belong to a region. Only they can have a border.</summary>
    internal Func<IReadOnlyCollection<string>>? RegionSites { get; set; }
    internal Func<string, string, string?, long, bool>? SensorTargetVisible { get; set; }
    internal Func<string, string, string?, long, long, bool>? SensorSightingDisproven { get; set; }
    private long tick;
    private int pending;
    private const long MaxTick = 1_000_000_000_000;
    private static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(value, EngineSession.Json)));

    public bool Add(InitialNeed input, ActorIdentities directory)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.NeedId, "needId");
        Require(directory.Resolve(new(ActorId: input.ActorId)) != null, "Unknown actor.");
        Require(needs.TryGetValue(input.NeedId, out var rule) && input.Level >= 0 && input.Level <= rule.Capacity,
            "Unknown need or invalid opening level.");
        var actor = actors.GetValueOrDefault(input.ActorId) ?? new(input.ActorId, []);
        if (actor.Levels.FirstOrDefault(l => l.NeedId == input.NeedId) is { } existing)
        {
            Require(existing.Initial == input.Level, "Conflicting initial level.");
            return false;
        }
        Require(actor.Last?.State != "pending", "Pending action.");
        NeedLimit.Require(actor.Levels.Length, input.ActorId);
        BeforeNeedMutation?.Invoke(input.ActorId, tick);
        LevelState level = new(input.NeedId, input.Level, input.Level, tick);
        actors[input.ActorId] = actor with { Levels = [.. actor.Levels, level] };
        // Whoever lives in the world already plans with it from now on.
        UpdateMindAfterNeedChange(input.ActorId, input.NeedId, rule!, input.Level, dropped: true, wake: true);
        return true;
    }

    public bool SupplyTarget(Supply change)
    {
        ArgumentNullException.ThrowIfNull(change);
        ModuleCatalog.CheckId(change.TargetId, "targetId");
        ModuleCatalog.CheckId(change.ResourceId, "resourceId");
        if (!resources.TryGetValue(change.ResourceId, out var rule)) throw new ArgumentException("Unknown resource.");
        var prior = targets.GetValueOrDefault(change.TargetId);
        if (prior?.Last == change) return false;
        Require(prior == null || prior.Last.ResourceId == change.ResourceId, "A target cannot change resource.");
        Require(change.Revision > 0 && change.Revision - 1 == (prior?.Last.Revision ?? 0), "Expected next supply revision.");
        ValidateReplenishmentParams(change.RegenUnits, change.RegenIntervalTicks, change.RegenCap, rule.Capacity,
            allowAllNull: true, out var parsedRule);
        int units = prior == null ? 0 : EffectiveTargetUnits(change.TargetId, prior, tick);
        Require(change.Units > 0 && change.Units <= rule.Capacity - units, "Invalid supply or capacity exceeded.");
        TargetReplenishmentState? priorRep = prior?.Replenishment;
        if (prior?.Replenishment != null)
        {
            var (matUnits, matState, _) = EvaluateReplenishmentState(prior, tick, IsTargetFrozen(change.TargetId));
            units = matUnits;
            priorRep = matState;
        }
        TargetReplenishmentState? nextRep = parsedRule != null
            ? new TargetReplenishmentState(parsedRule.RegenUnits, parsedRule.RegenIntervalTicks, parsedRule.RegenCap, tick)
            : priorRep;
        if (nextRep != null) replenishingTargets.Add(change.TargetId);
        else replenishingTargets.Remove(change.TargetId);
        targets[change.TargetId] = new(change, units + change.Units, prior?.Reserved ?? 0)
        {
            LastReconciliation = prior?.LastReconciliation,
            Replenishment = nextRep,
            LastReplenishmentChange = prior?.LastReplenishmentChange
        };
        return true;
    }

    internal bool ValidateReconcileTarget(TargetReconciliation input, Dictionary<string, Store>? pendingStores, out Store updated)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.TargetId, "targetId");
        ModuleCatalog.CheckId(input.Source, "source");
        if (input.World != world) throw new ArgumentException("Target reconciliation world mismatch.");
        if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 256)
            throw new ArgumentException("Supply a reconciliation reason up to 256 characters.");
        Store? prior = null;
        if ((pendingStores == null || !pendingStores.TryGetValue(input.TargetId, out prior)) &&
            !targets.TryGetValue(input.TargetId, out prior))
            throw new ArgumentException("Unknown target.");
        if (prior.LastReconciliation is { } prev && input.Revision == prev.Revision)
        {
            Require(prev == input, "Conflicting target reconciliation revision.");
            updated = prior;
            return false;
        }
        if (input.Tick != tick) throw new ArgumentException("Target reconciliation tick must match the behavior clock.");
        Require(input.Revision > 0 && input.Revision - 1 == (prior.LastReconciliation?.Revision ?? 0),
            "Expected next target reconciliation revision.");
        var rule = resources[prior.Last.ResourceId];
        Require(input.Units >= 0 && input.Units <= rule.Capacity, "Invalid target reconciliation units.");
        Require(input.Units >= prior.Reserved, "Cannot reconcile target below active reserved units.");
        var (_, nextRepState, repChanged) = prior.Replenishment != null
            ? EvaluateReplenishmentState(prior, tick, IsTargetFrozen(input.TargetId))
            : (prior.Units, prior.Replenishment, false);
        updated = prior with
        {
            Units = input.Units,
            LastReconciliation = input,
            Replenishment = repChanged ? nextRepState : prior.Replenishment
        };
        return true;
    }

    public bool ReconcileTarget(TargetReconciliation input)
    {
        if (!ValidateReconcileTarget(input, null, out var updated)) return false;
        targets[input.TargetId] = updated;
        if (shortages.Count > 0) EvaluateThresholdShortages();
        return true;
    }

    internal string? SiteOfTarget(string targetId)
    {
        if (detached.Contains(targetId)) return null;
        var map = EnsureTargetSiteCache();
        return map != null && map.TryGetValue(targetId, out string? sid) && !retiredSites.Contains(sid) ? sid : null;
    }

    internal string? SiteOfActor(string actorId) =>
        minds.TryGetValue(actorId, out var m) && m.RetiredAt == null ? m.Place : null;

    internal bool ValidateApplyNeedDelta(
        NeedDelta input,
        bool actorDeparted,
        bool actorInTransit,
        Dictionary<string, NeedDelta>? pendingDeltas)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.World != world) throw new ArgumentException("Need delta world mismatch.");
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.NeedId, "needId");
        ModuleCatalog.CheckId(input.Source, "source");
        if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 256)
            throw new ArgumentException("Supply a need delta reason up to 256 characters.");

        int pending = pendingDeltas?.Count ?? 0;
        // Some older changes are still held until the next one is accepted. Reopening would drop them, so they don't count.
        if (needDeltasById.TryGetValue(input.EventId, out var prev) && (!FoldsNeedDeltas || prev.Delta.Tick == tick ||
            prev.Number >= nextNeedDeltaNumber + pending - RuntimeRetainNeedDeltas))
        {
            if (prev.Delta == input) return false;
            throw new InvalidOperationException("Conflicting need delta for eventId.");
        }
        if ((!FoldsNeedDeltas || needDeltaTick == tick) && foldedNeedDeltaHashes.TryGetValue(input.EventId, out var foldedHash))
        {
            if (foldedHash == NeedDeltaFingerprint(input)) return false;
            throw new InvalidOperationException("Conflicting need delta for eventId.");
        }
        if (pendingDeltas != null && pendingDeltas.TryGetValue(input.EventId, out var pPrev))
        {
            if (pPrev == input) return false;
            throw new InvalidOperationException("Conflicting need delta for eventId.");
        }

        if (input.Tick != tick) throw new ArgumentException("Need delta tick must match the behavior clock.");
        if (input.Delta == 0) throw new ArgumentException("Need delta must be nonzero.");
        if (actorDeparted) throw new ArgumentException("Actor has departed.");
        if (actorInTransit) throw new ArgumentException("In-transit participant cannot receive local need deltas.");
        if (minds.TryGetValue(input.ActorId, out var mind) && mind.RetiredAt != null)
            throw new ArgumentException("Retired actor cannot receive need deltas.");
        if (!actors.TryGetValue(input.ActorId, out var actor) || !needs.TryGetValue(input.NeedId, out var rule))
            throw new ArgumentException("Unknown actor or need.");
        int idx = Array.FindIndex(actor.Levels, l => l.NeedId == input.NeedId);
        if (idx < 0) throw new ArgumentException("Actor does not track this need.");
        if (Math.Abs((long)input.Delta) > rule.Capacity)
            throw new ArgumentException("Need delta magnitude exceeds need capacity.");
        var (used, allowed) = NeedDeltaRoom;
        if (pending >= allowed - used)
            throw new InvalidOperationException(NeedDeltaLimit.Reached(null, RuntimeRetainNeedDeltas, allowed: allowed));
        return true;
    }

    // While old changes go, only those of the current tick must stay.
    private (int Used, int Allowed) NeedDeltaRoom => FoldsNeedDeltas
        ? (needDeltaTick == tick ? needDeltasThisTick : 0, MaxNeedDeltas + MaxFoldedNeedDeltas) : (needDeltas.Count, MaxNeedDeltas);

    internal bool ApplyNeedDelta(NeedDelta input, bool actorDeparted, bool actorInTransit)
    {
        if (!ValidateApplyNeedDelta(input, actorDeparted, actorInTransit, null)) return false;
        if (FoldsNeedDeltas) FoldNeedDeltasInMemory(RuntimeRetainNeedDeltas!.Value);
        BeforeNeedMutation?.Invoke(input.ActorId, tick);

        var actor = actors[input.ActorId];
        var rule = needs[input.NeedId];
        int idx = Array.FindIndex(actor.Levels, l => l.NeedId == input.NeedId);
        var state = actor.Levels[idx];
        int cur = Level(state, tick);
        int nextLevel = Math.Clamp(cur + input.Delta, 0, rule.Capacity);
        var updatedLevels = (LevelState[])actor.Levels.Clone();
        updatedLevels[idx] = state with { Level = nextLevel, At = tick };
        actors[input.ActorId] = actor with { Levels = updatedLevels };
        HoldNeedDelta(input);

        UpdateMindAfterNeedChange(input.ActorId, input.NeedId, rule, nextLevel, input.Delta < 0, input.Wake);
        return true;
    }

    internal bool ValidateReconcileNeedLevel(
        NeedReconciliation input,
        bool actorDeparted,
        bool actorInTransit,
        Dictionary<(string ActorId, string NeedId), NeedReconciliation>? pendingRecs)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.World != world) throw new ArgumentException("Need reconciliation world mismatch.");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.NeedId, "needId");
        ModuleCatalog.CheckId(input.Source, "source");
        if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 256)
            throw new ArgumentException("Supply a need reconciliation reason up to 256 characters.");
        if (!actors.TryGetValue(input.ActorId, out var actor) || !needs.TryGetValue(input.NeedId, out var rule))
            throw new ArgumentException("Unknown actor or need.");
        int idx = Array.FindIndex(actor.Levels, l => l.NeedId == input.NeedId);
        if (idx < 0) throw new ArgumentException("Actor does not track this need.");

        var state = actor.Levels[idx];
        var prev = (pendingRecs != null && pendingRecs.TryGetValue((input.ActorId, input.NeedId), out var pRec))
            ? pRec
            : state.LastReconciliation;
        if (prev != null && input.Revision == prev.Revision)
        {
            Require(prev == input, "Conflicting need reconciliation revision.");
            return false;
        }
        if (input.Tick != tick) throw new ArgumentException("Need reconciliation tick must match the behavior clock.");
        if (actorDeparted) throw new ArgumentException("Actor has departed.");
        if (actorInTransit) throw new ArgumentException("In-transit participant cannot receive local need reconciliations.");
        if (minds.TryGetValue(input.ActorId, out var mind) && mind.RetiredAt != null)
            throw new ArgumentException("Retired actor cannot receive need reconciliations.");
        Require(input.Revision > 0 && input.Revision - 1 == (prev?.Revision ?? 0),
            "Expected next need reconciliation revision.");
        Require(input.Level >= 0 && input.Level <= rule.Capacity, "Invalid need reconciliation level.");
        return true;
    }

    internal bool ReconcileNeedLevel(NeedReconciliation input, bool actorDeparted, bool actorInTransit)
    {
        if (!ValidateReconcileNeedLevel(input, actorDeparted, actorInTransit, null)) return false;
        BeforeNeedMutation?.Invoke(input.ActorId, tick);

        var actor = actors[input.ActorId];
        var rule = needs[input.NeedId];
        int idx = Array.FindIndex(actor.Levels, l => l.NeedId == input.NeedId);
        var state = actor.Levels[idx];
        int cur = Level(state, tick);
        var updatedLevels = (LevelState[])actor.Levels.Clone();
        updatedLevels[idx] = state with { Level = input.Level, At = tick, LastReconciliation = input };
        actors[input.ActorId] = actor with { Levels = updatedLevels };
        UpdateMindAfterNeedChange(input.ActorId, input.NeedId, rule, input.Level, input.Level < cur, input.Wake);
        return true;
    }

    private void HoldNeedDelta(NeedDelta d)
    {
        needDeltasById.Add(d.EventId, (d, nextNeedDeltaNumber++));
        needDeltas.Enqueue(d);
        if (d.Tick == tick) needDeltasThisTick++;
    }

    // Changes from before this tick are forgotten: their tick is over, so they can't be applied again.
    private void FoldNeedDeltasInMemory(int retain)
    {
        if (needDeltaTick != tick)
        {
            foldedNeedDeltaHashes.Clear();
            needDeltasThisTick = 0;
            needDeltaTick = tick;
        }
        bool full = needDeltas.Count >= Math.Min(MaxNeedDeltas, Math.Max(retain * 2, retain + 256));
        while (needDeltas.Count > retain && needDeltas.Peek() is var d &&
            (d.Tick < tick || full && foldedNeedDeltaHashes.Count < MaxFoldedNeedDeltas))
        {
            if (d.Tick == tick) foldedNeedDeltaHashes.Add(d.EventId, NeedDeltaFingerprint(d));
            needDeltasById.Remove(d.EventId);
            needDeltas.Dequeue();
            if (foldedNeedDeltas < int.MaxValue) foldedNeedDeltas++;
        }
    }

    private (NeedDelta[]? Kept, NeedDeltaCompaction? Folded) CaptureNeedDeltas(int? retain)
    {
        var hashes = !FoldsNeedDeltas || needDeltaTick == tick
            ? new Dictionary<string, string>(foldedNeedDeltaHashes, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        int fold = 0, most = Math.Max(0, needDeltas.Count - (retain ?? needDeltas.Count));
        foreach (var d in needDeltas)
        {
            if (fold == most || d.Tick == tick && hashes.Count >= MaxFoldedNeedDeltas) break;
            if (d.Tick == tick) hashes.Add(d.EventId, NeedDeltaFingerprint(d));
            fold++;
        }
        int total = (int)Math.Min(int.MaxValue, (long)foldedNeedDeltas + fold);
        return (needDeltas.Count == fold ? null : needDeltas.Skip(fold).ToArray(), total == 0 ? null : new(total, hashes));
    }

    private void UpdateMindAfterNeedChange(string actorId, string needId, NeedRule rule, int nextLevel, bool dropped, bool wake)
    {
        if (!minds.TryGetValue(actorId, out var m) || m.RetiredAt != null) return;
        int threshold = (rule.Capacity * Bothers(m.Profile, needId) + 99) / 100;
        int watchFloor = WatchBelow(m, needId, tick);
        int wakeFloor = Math.Max(threshold, watchFloor);
        bool shouldWake = wake && nextLevel < wakeFloor;
        var nextMind = m.Help != null || m.HelpConcerns != null ? CheckRelief(m) : m;
        if (m.Step == null && !m.Waiting)
        {
            long nextDue = m.Due;
            bool susReleasing = activeSustainedByActor.TryGetValue(actorId, out var susOcc) && susOcc.State == "releasing";
            if (wake && m.Due > tick && !susReleasing)
            {
                if (shouldWake) nextDue = tick;
                else if (dropped && rule.Decay > 0)
                    nextDue = Math.Min(m.Due, tick + (nextLevel - wakeFloor) / rule.Decay + 1);
            }
            int nextPriority = Urgency(m.Profile, nextDue);
            if (nextDue != m.Due || nextPriority != m.Priority)
            {
                Require(queue.Remove(Key(m)), "Missing decision.");
                nextMind = nextMind with { Due = nextDue, Priority = nextPriority };
                queue.Add(Key(nextMind));
            }
            minds[actorId] = nextMind;
        }
        else
        {
            if (!ReferenceEquals(nextMind, m))
            {
                minds[actorId] = nextMind;
                m = nextMind;
            }
            if (shouldWake && discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(m))
                TryPreemptDiscretionaryStep(m, "need");
        }
    }

    private int Level(LevelState state, long at)
    {
        if (at <= state.At) return state.Level;
        int decay = needs[state.NeedId].Decay;
        if (decay <= 0) return state.Level;
        Int128 drop = (Int128)(at - state.At) * decay;
        return drop >= state.Level ? 0 : (int)(state.Level - (long)drop);
    }

    public BehaviorView View(BehaviorQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Participant? actor = query.ActorId == null ? null : actors[query.ActorId];
        Store? store = query.TargetId == null ? null : targets[query.TargetId];
        return new(tick, actors.Count, targets.Count, pending,
            actor?.Levels.Select(l => new NeedLevel(l.NeedId, Level(l, tick))
            {
                ReconciliationRevision = l.LastReconciliation?.Revision
            }).ToArray(), actor?.Last,
            store == null ? null : new(store.Last.TargetId, store.Last.ResourceId,
                EffectiveTargetUnits(store.Last.TargetId, store, tick), store.Reserved,
                store.Last.Revision, store.LastReconciliation?.Revision)
            {
                Replenishment = ToReplenishmentRule(store.Replenishment),
                ReplenishmentRevision = store.LastReplenishmentChange?.Revision
            })
        {
            ActionMemory = actionMemory
        };
    }

    // Weighted reduction in squared deficits, less the two explicit costs. Only offered targets are visible.
    // Deficits, mood and preferences count as they are at departure. They change on the way, so counting them at arrival
    // made the same target look better the farther away it was, and actors walked back and forth between two of them (#422).
    // Whether the action is possible still depends on the levels at arrival.
    private long Score(Participant actor, ActionRule action, long at, int travel, string? familyOverride = null, bool walks = true)
    {
        long score = -action.Cost - travel, departure = walks ? at - travel : at;
        foreach (var effect in action.Effects)
        {
            var state = actor.Levels.FirstOrDefault(s => s.NeedId == effect.NeedId);
            if (state == null) return 0;
            var rule = needs[effect.NeedId];
            int level = Level(state, at);
            if (level + effect.Delta < 0 || (effect.Delta < 0 && Level(state, at + action.Duration) + effect.Delta < 0))
                return 0;
            long before = rule.Capacity - Level(state, departure);
            long after = Math.Max(0, before - effect.Delta);
            score += rule.Weight * (before * before - after * after);
        }
        if (score > 0 && AffectBias != null)
            score = Math.Max(1L, (long)((System.Numerics.BigInteger)score * AffectBias(actor.ActorId, action, departure) / 10_000));
        if (score > 0 && (familyOverride ?? action.Family) is string fam)
        {
            int famBps = FamilyPreferenceBps(actor.ActorId, fam, departure);
            if (famBps != 10_000)
                score = Math.Max(1L, (long)((System.Numerics.BigInteger)score * famBps / 10_000));
        }
        return score;
    }

    private static bool Better(Intent candidate, Intent? best)
    {
        if (best == null || best.Score != candidate.Score) return best == null || candidate.Score > best.Score;
        if (candidate.DueTick != best.DueTick) return candidate.DueTick < best.DueTick;
        int byVerb = string.CompareOrdinal(candidate.ActionId, best.ActionId);
        return byVerb < 0 || (byVerb == 0 && string.CompareOrdinal(candidate.TargetId, best.TargetId) < 0);
    }

    private string Token(string input, Intent intent, ActionRule rule) =>
        Hash(new { world, input, intent = intent with { IntentId = "" }, rule });

    public Decision Choose(ChoiceRequest request, ActorIdentities directory)
    {
        Require(habitat == null, "Autonomy owns the turn schedule.");
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (!actors.TryGetValue(request.ActorId, out var actor)) throw new ArgumentException("No needs for actor.");
        Require(request.Opportunities is { Length: <= 128 }, "Expected up to 128 opportunities.");
        if (request.ContextId != null) ModuleCatalog.CheckId(request.ContextId, "contextId");
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in request.Opportunities)
        {
            ArgumentNullException.ThrowIfNull(option);
            ModuleCatalog.CheckId(option.TargetId, "targetId");
            Require(unique.Add(option.TargetId) && option.Cost is >= 0 and <= MaxCost && targets.ContainsKey(option.TargetId),
                "Duplicate, invalid or unknown opportunity.");
        }
        var offered = request.Opportunities.OrderBy(o => o.TargetId, StringComparer.Ordinal).ToArray();
        string input = Hash(request with { Opportunities = offered });
        if (actor.Last is { } last && last.Turn == request.Turn)
        {
            Require(input == actor.InputHash, "Conflicting turn replay.");
            return last;
        }
        Require(request.Turn > 0 && request.Turn - 1 == (actor.Last?.Turn ?? 0), "Expected next actor turn.");
        Require(actor.Last?.State != "pending", "Resolve the pending intent first.");
        Require(request.Tick >= tick && request.Tick <= MaxTick, "Stale or out-of-range tick.");
        var identity = directory.Resolve(new(ActorId: request.ActorId)) ?? throw new ArgumentException("Unknown actor.");
        Intent? best = null;
        var ideas = new List<(Idea<Intent> Idea, ActionRule Rule)>();
        foreach (var offer in offered)
        {
            var target = targets[offer.TargetId];
            if (SensorTargetVisible?.Invoke(request.ActorId, offer.TargetId, SiteOfTarget(offer.TargetId), request.Tick) == false)
                continue;
            if (!byResource.TryGetValue(target.Last.ResourceId, out var choices)) continue;
            foreach (var rule in choices)
            {
                if (rule.AgreementOnly==true || rule.Discretionary==true) continue;
                if (request.Tick > MaxTick - rule.Duration || EffectiveTargetUnits(offer.TargetId, target, request.Tick) - target.Reserved < rule.Units ||
                    (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag))) continue;
                if (actor.Avoid is { } avoid && request.Tick < avoid.Until && avoid.TargetId == offer.TargetId &&
                    avoid.ActionId == rule.ActionId && avoid.Version == rule.Version) continue;
                long score = Score(actor, rule, request.Tick, offer.Cost, walks: false);
                if (score <= 0) continue;
                var candidate = new Intent("", rule.ActionId, rule.Version, offer.TargetId, rule.Units,
                    request.Tick + rule.Duration, score);
                ideas.Add((new(candidate, candidate.Score, offer.Cost, rule.Duration, rule.ActionId, offer.TargetId), rule));
                if (Better(candidate, best)) best = candidate;
            }
        }
        if (Judges && best != null)
        {
            var order = ideas.OrderByDescending(i => ReferenceEquals(i.Idea.What, best)).ToArray();
            best = Favourite(actor.ActorId, order.Select(i => i.Idea).ToArray(), Leeway(actor, order[0].Rule.Effects, request.Tick));
        }
        return CommitChoice(actor, request.Turn, request.Tick, input, best);
    }

    private Decision CommitChoice(Participant actor, long turn, long at, string input, Intent? best)
    {
        if (replenishingTargets.Count > 0)
            RefreshTargetReplenishments(at);
        if (best != null)
        {
            best = best with { IntentId = Token(input, best, actions[best.ActionId]) };
            var target = targets[best.TargetId];
            targets[best.TargetId] = target with { Reserved = target.Reserved + best.Units };
            activeRules[best.ActionId] = activeRules.GetValueOrDefault(best.ActionId) + 1;
            pending++;
            if (shortages.Count > 0) EvaluateThresholdShortages();
        }
        tick = at;
        Decision result = new(actor.ActorId, turn, tick, best == null ? "idle" : "pending", best);
        actors[actor.ActorId] = actor with { Last = result, InputHash = input };
        return result;
    }

    public Decision Resolve(ActionOutcome outcome, ActorIdentities directory, PersonalMemory? memory) =>
        Resolve(outcome, directory, memory, out _);

    internal Decision Resolve(ActionOutcome outcome, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        Require(habitat == null, "Autonomy owns these outcomes. Use respondAutonomy.");
        return Settle(outcome, directory, memory, null, out replayed);
    }

    private Decision Settle(ActionOutcome outcome, ActorIdentities directory, PersonalMemory? memory, string? miss = null, string? familyOverride = null,
        bool recordAvoid = true, bool recordFamilyOutcome = true) =>
        Settle(outcome, directory, memory, miss, out _, familyOverride, recordAvoid, recordFamilyOutcome);

    private Decision Settle(ActionOutcome outcome, ActorIdentities directory, PersonalMemory? memory, string? miss, out bool replayed, string? familyOverride = null,
        bool recordAvoid = true, bool recordFamilyOutcome = true)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(outcome);
        ValidateClampNeedUnderflow(outcome.Success, outcome.ClampNeedUnderflow);
        ModuleCatalog.CheckId(outcome.ActorId, "actorId");
        if (!actors.TryGetValue(outcome.ActorId, out var actor) || actor.Last?.Intent is not { } intent ||
            intent.IntentId != outcome.IntentId) throw new ArgumentException("Unknown or superseded intent.");
        if (actor.Last.Outcome == outcome)
        {
            replayed = true;
            return actor.Last;
        }
        Require(actor.Last.State == "pending", "Conflicting outcome.");
        Require(outcome.Tick >= tick && outcome.Tick <= MaxTick, "Stale or out-of-range tick.");
        var rule = Remaining(actions[intent.ActionId],intent.Offset);
        var levels = actor.Levels;
        if (outcome.Success)
        {
            Require(outcome.Tick >= intent.DueTick, "Intent is not due.");
            var identity = directory.Resolve(new(ActorId: outcome.ActorId));
            Require(identity != null && (rule.RequiredTag == null || identity.Tags.Contains(rule.RequiredTag)),
                "Actor is no longer eligible. Decline the intent.");
            levels = [.. levels];
            foreach (var effect in rule.Effects)
            {
                if (miss != null && effect.Delta > 0) continue;
                int i = Array.FindIndex(levels, l => l.NeedId == effect.NeedId);
                int level = Level(levels[i], outcome.Tick) + effect.Delta;
                if (level < 0)
                {
                    Require(outcome.ClampNeedUnderflow == true, "Insufficient level at completion. Decline the intent.");
                    level = 0;
                }
                levels[i] = levels[i] with { Level = Math.Min(level, needs[effect.NeedId].Capacity), At = outcome.Tick };
            }
        }
        if (replenishingTargets.Count > 0)
            RefreshTargetReplenishments(outcome.Tick);
        Decision result = actor.Last with { Outcome = outcome, State = outcome.Success ? "completed" : "declined" };
        // A test that missed its setting tells something new, so it is never routine.
        if (memory != null && (miss != null || Remembers(outcome.Success)) && directory.Allows(actor.ActorId, "witness"))
            memory.ObservePersonalOutcome($"behavior/{intent.IntentId}", outcome.Tick,
                miss ?? $"Action {intent.ActionId} at {intent.TargetId} was {result.State}.", actor.ActorId,
                intent.TargetId, intent.ActionId, "behavior", once: true);
        var target = targets[intent.TargetId];
        targets[intent.TargetId] = target with { Reserved = target.Reserved - intent.Units,
            Units = target.Units - (outcome.Success ? intent.Units : 0) };
        if (outcome.Success && shortages.Count > 0) EvaluateThresholdShortages();
        activeRules[intent.ActionId]--;
        pending--;
        // One bounded, private retry delay. An unrelated actor never inherits it.
        var avoid = recordAvoid && !outcome.Success && rule.RetryDelay > 0
            ? new Setback(rule.ActionId, rule.Version, intent.TargetId, outcome.Tick + rule.RetryDelay)
            : actor.Avoid;
        if (recordFamilyOutcome && (familyOverride ?? rule.Family) is string actFam)
            RecordFamilyOutcome(actor.ActorId, actFam, outcome.Success && miss == null, outcome.Tick);
        if (!ReferenceEquals(levels, actor.Levels))
            BeforeNeedMutation?.Invoke(actor.ActorId, outcome.Tick);
        actors[actor.ActorId] = actor with { Levels = levels, Last = result, Avoid = avoid };
        tick = outcome.Tick;
        return result;
    }

    internal bool TryReadNeedPercent(string actorId, string needId, long atTick, out int percent)
    {
        percent = 0;
        if (!actors.TryGetValue(actorId, out var actor) || !needs.TryGetValue(needId, out var rule) || rule.Capacity <= 0)
            return false;
        var levelState = actor.Levels.FirstOrDefault(l => l.NeedId == needId);
        if (levelState == null) return false;
        long evalTick = Math.Max(levelState.At, atTick);
        int val = Level(levelState, evalTick);
        percent = (int)Math.Clamp((long)val * 100L / rule.Capacity, 0L, 100L);
        return true;
    }

    internal bool TryReadNeedTimeline(string actorId, string needId, out int level, out long at, out int decay, out int capacity)
    {
        level = 0;
        at = 0;
        decay = 0;
        capacity = 0;
        if (!actors.TryGetValue(actorId, out var actor) || !needs.TryGetValue(needId, out var rule) || rule.Capacity <= 0)
            return false;
        var levelState = actor.Levels.FirstOrDefault(l => l.NeedId == needId);
        if (levelState == null) return false;
        level = levelState.Level;
        at = levelState.At;
        decay = rule.Decay;
        capacity = rule.Capacity;
        return true;
    }

    internal int ReadSiteHazardSeverity(string actorId, string? siteId, long atTick)
    {
        if (hazards.Count == 0) return 0;
        string? targetSite = siteId ?? (minds.TryGetValue(actorId, out var m) ? m.Place : null);
        if (targetSite != null)
        {
            bool sheltered = false;
            if (minds.TryGetValue(actorId, out var mind))
            {
                if (targetSite == mind.Place && sites.TryGetValue(targetSite, out var hereSite))
                    sheltered = hereSite.Sheltered == true;
                else
                    sheltered = mind.Sightings.FirstOrDefault(s => s.SiteId == targetSite)?.Sheltered == true;
            }
            else if (sites.TryGetValue(targetSite, out var s))
            {
                sheltered = s.Sheltered == true;
            }
            return MaxHazardSeverityAtTick(targetSite, sheltered, atTick);
        }
        return MaxHazardSeverityAtTick("", false, atTick);
    }
}
