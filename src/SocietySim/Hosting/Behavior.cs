using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

internal sealed record LevelState(string NeedId, int Initial, int Level, long At)
{
    public NeedReconciliation? LastReconciliation { get; init; }
    public int? DecayCarry { get; init; }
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
    internal TraitsBook? Traits { get; set; }
    private string? traitCfActor;
    private bool traitCfIgnoreAll;
    private string? traitCfIgnoreSingle;
    private long tick;

    internal bool IsActorRetired(string actorId) =>
        minds.TryGetValue(actorId, out var m) && m.RetiredAt != null;

    internal int NeedDrainBps(string actorId, string needId)
    {
        if (Traits == null) return TraitsBook.NeutralBps;
        bool ignoreAll = traitCfActor == actorId && traitCfIgnoreAll;
        string? ignoreSingle = traitCfActor == actorId ? traitCfIgnoreSingle : null;
        return Traits.EffectiveNeedDrainBps(actorId, needId, ignoreAll, ignoreSingle);
    }

    internal int NeedWeightBps(string actorId, string needId)
    {
        if (Traits == null) return TraitsBook.NeutralBps;
        bool ignoreAll = traitCfActor == actorId && traitCfIgnoreAll;
        string? ignoreSingle = traitCfActor == actorId ? traitCfIgnoreSingle : null;
        return Traits.EffectiveNeedWeightBps(actorId, needId, ignoreAll, ignoreSingle);
    }

    private long ScaleNeedUtility(string actorId, string needId, long utility)
    {
        if (utility <= 0) return utility;
        int bps = NeedWeightBps(actorId, needId);
        if (bps == TraitsBook.NeutralBps) return utility;
        return Math.Max(1L, (long)((System.Numerics.BigInteger)utility * bps / 10_000));
    }

    internal int TraitFamilyPreferenceBps(string actorId, string family)
    {
        if (Traits == null) return TraitsBook.NeutralBps;
        bool ignoreAll = traitCfActor == actorId && traitCfIgnoreAll;
        string? ignoreSingle = traitCfActor == actorId ? traitCfIgnoreSingle : null;
        return Traits.EffectiveFamilyPreferenceBps(actorId, family, ignoreAll, ignoreSingle);
    }

    private long EffectiveNeedDecayPer10k(string actorId, string needId)
    {
        int baseDecay = needs[needId].Decay;
        if (baseDecay <= 0) return 0;
        return (long)baseDecay * NeedDrainBps(actorId, needId);
    }

    private bool HasNeedDecay(string actorId, string needId) =>
        EffectiveNeedDecayPer10k(actorId, needId) > 0;

    private (int Level, int Carry) AdvanceLevel(string actorId, LevelState state, long at)
    {
        if (at <= state.At) return (state.Level, state.DecayCarry ?? 0);
        long ratePer10k = EffectiveNeedDecayPer10k(actorId, state.NeedId);
        if (ratePer10k <= 0 || state.Level <= 0) return (state.Level, 0);
        int decay = needs[state.NeedId].Decay;
        if (ratePer10k == 10_000L * decay && state.DecayCarry is null or 0)
        {
            Int128 drop = (Int128)(at - state.At) * decay;
            return drop >= state.Level ? (0, 0) : ((int)(state.Level - (long)drop), 0);
        }
        int carry0 = state.DecayCarry ?? 0;
        Int128 total = (Int128)carry0 + (Int128)(at - state.At) * ratePer10k;
        Int128 wholeDrop = total / 10_000;
        if (wholeDrop >= state.Level) return (0, 0);
        int nextCarry = (int)(total % 10_000);
        return ((int)(state.Level - (long)wholeDrop), nextCarry);
    }

    private int Level(string actorId, LevelState state, long at) =>
        AdvanceLevel(actorId, state, at).Level;

    private long TicksUntilLevelAtMost(string actorId, LevelState state, long fromTick, int targetLevel)
    {
        var (curLevel, curCarry) = AdvanceLevel(actorId, state, fromTick);
        if (curLevel <= targetLevel) return 0;
        long rate = EffectiveNeedDecayPer10k(actorId, state.NeedId);
        if (rate <= 0) return long.MaxValue;
        Int128 numerator = (Int128)(curLevel - targetLevel) * 10_000 - curCarry;
        if (numerator <= 0) return 0;
        Int128 dt = (numerator + rate - 1) / rate;
        return dt > long.MaxValue ? long.MaxValue : (long)dt;
    }

    internal bool TryNextNeedThresholdCrossing(string actorId, string needId, long fromTick, long toTick, int targetLevel, out long crossingTick)
    {
        crossingTick = 0;
        if (!actors.TryGetValue(actorId, out var actor) || !needs.TryGetValue(needId, out var rule) || rule.Capacity <= 0)
            return false;
        var state = actor.Levels.FirstOrDefault(l => l.NeedId == needId);
        if (state == null || state.At > toTick || EffectiveNeedDecayPer10k(actorId, needId) <= 0)
            return false;
        if (state.Level <= targetLevel) return false;
        long dt = TicksUntilLevelAtMost(actorId, state, state.At, targetLevel);
        if (dt >= toTick - state.At) return false;
        long t = state.At + dt;
        if (t <= fromTick || t >= toTick) return false;
        crossingTick = t;
        return true;
    }

    private LevelState? ApplyDeltaToLevel(string actorId, LevelState state, long at, int delta, bool clampUnderflow, out int rawLevel)
    {
        var (cur, carry) = AdvanceLevel(actorId, state, at);
        rawLevel = cur + delta;
        if (rawLevel < 0 && !clampUnderflow) return null;
        int cap = needs[state.NeedId].Capacity;
        int next = Math.Clamp(rawLevel, 0, cap);
        bool clamped = next != rawLevel;
        int? nextCarry = !clamped && next > 0 && carry > 0 && HasNeedDecay(actorId, state.NeedId) ? carry : null;
        return state with { Level = next, At = at, DecayCarry = nextCarry };
    }

    private Participant MaterializeParticipantSnapshot(Participant actor, long at)
    {
        var levels = new LevelState[actor.Levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            var s = actor.Levels[i];
            var (lvl, carry) = AdvanceLevel(actor.ActorId, s, at);
            int? nextCarry = lvl > 0 && carry > 0 && HasNeedDecay(actor.ActorId, s.NeedId) ? carry : null;
            levels[i] = s with { Level = lvl, At = at, DecayCarry = nextCarry };
        }
        return actor with { Levels = levels };
    }

    internal void MaterializeActorNeedsForTraitChange(string actorId, long atTick)
    {
        BeforeNeedMutation?.Invoke(actorId, atTick);
        if (!actors.TryGetValue(actorId, out var actor))
            return;
        var updated = new LevelState[actor.Levels.Length];
        bool changed = false;
        for (int i = 0; i < actor.Levels.Length; i++)
        {
            var s = actor.Levels[i];
            var (lvl, carry) = AdvanceLevel(actorId, s, atTick);
            int? nextCarry = lvl > 0 && carry > 0 && HasNeedDecay(actorId, s.NeedId) ? carry : null;
            var next = s with { Level = lvl, At = atTick, DecayCarry = nextCarry };
            updated[i] = next;
            if (next != s) changed = true;
        }
        if (changed)
            actors[actorId] = actor with { Levels = updated };
    }

    internal void OnActorTraitsChanged(string actorId, long atTick)
    {
        if (actors.TryGetValue(actorId, out var actor))
        {
            bool cleared = false;
            LevelState[]? nextLevels = null;
            for (int i = 0; i < actor.Levels.Length; i++)
            {
                var s = actor.Levels[i];
                if (s.DecayCarry != null && !HasNeedDecay(actorId, s.NeedId))
                {
                    nextLevels ??= (LevelState[])actor.Levels.Clone();
                    nextLevels[i] = s with { DecayCarry = null };
                    cleared = true;
                }
            }
            if (cleared)
                actors[actorId] = actor with { Levels = nextLevels! };
        }
        if (carrying.ContainsKey(actorId)) WakeHolder(actorId);
        if (!minds.TryGetValue(actorId, out var m) || m.RetiredAt != null) return;
        bool urgentNow = false;
        long earliestWake = m.Due;
        if (actors.TryGetValue(actorId, out var p))
        {
            foreach (var l in p.Levels)
            {
                var rule = needs[l.NeedId];
                int threshold = (rule.Capacity * m.Profile.Threshold + 99) / 100;
                int watchFloor = WatchBelow(m, l.NeedId, atTick);
                int wakeFloor = Math.Max(threshold, watchFloor);
                if (wakeFloor <= 0) continue;
                int cur = Level(actorId, l, atTick);
                if (cur < wakeFloor)
                {
                    urgentNow = true;
                    earliestWake = Math.Min(earliestWake, atTick);
                }
                else if (HasNeedDecay(actorId, l.NeedId))
                {
                    long dt = TicksUntilLevelAtMost(actorId, l, atTick, wakeFloor - 1);
                    if (dt < earliestWake - atTick)
                        earliestWake = Math.Min(earliestWake, atTick + dt);
                }
            }
        }
        if (m.Step == null && !m.Waiting)
        {
            bool susReleasing = activeSustainedByActor.TryGetValue(actorId, out var susOcc) && susOcc.State == "releasing";
            long nextDue = m.Due > atTick && !susReleasing ? earliestWake : m.Due;
            int nextPriority = Urgency(m.Profile, nextDue);
            if (nextDue != m.Due || nextPriority != m.Priority)
            {
                Require(queue.Remove(Key(m)), "Missing decision.");
                var nextMind = m with { Due = nextDue, Priority = nextPriority };
                minds[actorId] = nextMind;
                queue.Add(Key(nextMind));
            }
        }
        else if (urgentNow && discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(m))
        {
            TryPreemptDiscretionaryStep(m, "need");
        }
    }

    internal string[]? LatestChoiceTraits(string actorId, long asOfTick)
    {
        string[]? fromLast = actors.TryGetValue(actorId, out var a) && a.Last is { Tick: var dt } && dt <= asOfTick
            ? a.Last.TraitIds
            : null;
        if (minds.TryGetValue(actorId, out var m) && m.Choice is { Tick: var mt } && mt <= asOfTick)
        {
            long lastTick = a?.Last is { Tick: var lt } && lt <= asOfTick ? lt : -1;
            if (mt >= lastTick) return m.Choice.TraitIds;
        }
        return fromLast;
    }

    private void ValidateTraitIds(string[]? traitIds) => ValidateTraitIds(traitIds, Traits);

    private static void ValidateTraitIds(string[]? traitIds, TraitsBook? savedTraits)
    {
        if (traitIds == null) return;
        Require(traitIds.Length is > 0 and <= TraitsBook.MaxTraitsPerActor, "Invalid saved trait IDs.");
        string? prev = null;
        foreach (string id in traitIds)
        {
            ModuleCatalog.CheckId(id, "traitId");
            Require(prev == null || string.CompareOrdinal(prev, id) < 0, "Saved trait IDs must be strictly sorted and unique.");
            prev = id;
        }
        foreach (string id in traitIds)
            Require(savedTraits?.HasDefinition(id) == true, $"Unknown saved trait '{id}'.");
    }

    private static void ValidateStepTraitCauses(PendingStep? step, TraitsBook? savedTraits)
    {
        if (step?.Attribution?.Causes is not { } causes) return;
        for (int i = 0; i < causes.Length; i++)
        {
            var c = causes[i];
            Require(c != null, "Invalid or duplicate step cause.");
            if (c!.Kind == "trait")
            {
                ModuleCatalog.CheckId(c.ReferenceId, "referenceId");
                Require(savedTraits?.HasDefinition(c.ReferenceId) == true, $"Unknown saved trait '{c.ReferenceId}'.");
            }
        }
    }

    private static bool ContainsTraitId(string[]? traitIds, string traitId) =>
        traitIds != null && Array.IndexOf(traitIds, traitId) >= 0;

    private static bool StepReferencesTrait(PendingStep? step, string traitId)
    {
        if (step?.Attribution?.Causes is not { } causes) return false;
        for (int i = 0; i < causes.Length; i++)
            if (causes[i]?.Kind == "trait" && causes[i]!.ReferenceId == traitId)
                return true;
        return false;
    }

    internal bool HasTraitReference(string traitId)
    {
        foreach (var a in actors.Values)
            if (ContainsTraitId(a.Last?.TraitIds, traitId)) return true;
        foreach (var m in minds.Values)
        {
            if (ContainsTraitId(m.Choice?.TraitIds, traitId)) return true;
            if (StepReferencesTrait(m.Step, traitId) || StepReferencesTrait(m.LastResult?.Step, traitId)) return true;
        }
        if (lastBatch?.Events is { } batchEvents)
        {
            foreach (var ev in batchEvents)
                if (StepReferencesTrait(ev?.Step, traitId)) return true;
        }
        foreach (var entry in stops.Values)
            if (StepReferencesTrait(entry.Row.Trip, traitId)) return true;
        foreach (var b in batches.Values)
            if (StepReferencesTrait(b.Last?.Step, traitId) ||
                StepReferencesTrait(b.OperationProgress?.LastCheckpointEvent?.Step, traitId)) return true;
        foreach (var sc in stepCancellations.Values)
            if (StepReferencesTrait(sc.Result.Step, traitId)) return true;
        foreach (var ep in executionPreemptionsByEventId.Values)
            if (StepReferencesTrait(ep.Result.SettledStep?.Step, traitId) || StepReferencesTrait(ep.Result.ActiveStep, traitId)) return true;
        return false;
    }

    internal static bool ImageHasTraitReference(BehaviorImage? img, string traitId)
    {
        if (img == null) return false;
        if (img.Actors != null)
        {
            foreach (var a in img.Actors)
                if (ContainsTraitId(a?.Last?.TraitIds, traitId)) return true;
        }
        if (img.Autonomy is not { } auto) return false;
        if (auto.Minds != null)
        {
            foreach (var m in auto.Minds)
            {
                if (ContainsTraitId(m?.Choice?.TraitIds, traitId)) return true;
                if (StepReferencesTrait(m?.Step, traitId) || StepReferencesTrait(m?.LastResult?.Step, traitId)) return true;
            }
        }
        if (auto.LastBatch?.Events is { } batchEvents)
        {
            foreach (var ev in batchEvents)
                if (StepReferencesTrait(ev?.Step, traitId)) return true;
        }
        if (auto.Stops != null)
        {
            foreach (var s in auto.Stops)
                if (StepReferencesTrait(s?.Trip, traitId)) return true;
        }
        if (auto.Work?.Batches is { } workBatches)
        {
            foreach (var b in workBatches)
                if (StepReferencesTrait(b?.Last?.Step, traitId) ||
                    StepReferencesTrait(b?.OperationProgress?.LastCheckpointEvent?.Step, traitId)) return true;
        }
        if (auto.StepCancellations != null)
        {
            foreach (var sc in auto.StepCancellations)
                if (StepReferencesTrait(sc?.Result?.Step, traitId)) return true;
        }
        if (auto.ExecutionPreemptions != null)
        {
            foreach (var ep in auto.ExecutionPreemptions)
                if (StepReferencesTrait(ep?.Result?.SettledStep?.Step, traitId) || StepReferencesTrait(ep?.Result?.ActiveStep, traitId)) return true;
        }
        return false;
    }

    internal static void ValidateTraitReferences(BehaviorImage img, TraitsBook? savedTraits)
    {
        if (img.Actors != null)
        {
            foreach (var a in img.Actors)
                ValidateTraitIds(a?.Last?.TraitIds, savedTraits);
        }
        if (img.Autonomy is not { } auto) return;
        if (auto.Minds != null)
        {
            foreach (var m in auto.Minds)
            {
                ValidateTraitIds(m?.Choice?.TraitIds, savedTraits);
                ValidateStepTraitCauses(m?.Step, savedTraits);
                ValidateStepTraitCauses(m?.LastResult?.Step, savedTraits);
            }
        }
        if (auto.LastBatch?.Events is { } batchEvents)
        {
            foreach (var ev in batchEvents)
                ValidateStepTraitCauses(ev?.Step, savedTraits);
        }
        if (auto.Stops != null)
        {
            foreach (var s in auto.Stops)
                ValidateStepTraitCauses(s?.Trip, savedTraits);
        }
        if (auto.Work?.Batches is { } workBatches)
        {
            foreach (var b in workBatches)
            {
                ValidateStepTraitCauses(b?.Last?.Step, savedTraits);
                ValidateStepTraitCauses(b?.OperationProgress?.LastCheckpointEvent?.Step, savedTraits);
            }
        }
        if (auto.StepCancellations != null)
        {
            foreach (var sc in auto.StepCancellations)
                ValidateStepTraitCauses(sc?.Result?.Step, savedTraits);
        }
        if (auto.ExecutionPreemptions != null)
        {
            foreach (var ep in auto.ExecutionPreemptions)
            {
                ValidateStepTraitCauses(ep?.Result?.SettledStep?.Step, savedTraits);
                ValidateStepTraitCauses(ep?.Result?.ActiveStep, savedTraits);
            }
        }
    }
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
        var updatedLevel = ApplyDeltaToLevel(input.ActorId, state, tick, input.Delta, clampUnderflow: true, out _)!;
        var updatedLevels = (LevelState[])actor.Levels.Clone();
        updatedLevels[idx] = updatedLevel;
        actors[input.ActorId] = actor with { Levels = updatedLevels };
        HoldNeedDelta(input);

        UpdateMindAfterNeedChange(input.ActorId, input.NeedId, rule, updatedLevel, input.Delta < 0, input.Wake);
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
        int cur = Level(input.ActorId, state, tick);
        var updatedLevels = (LevelState[])actor.Levels.Clone();
        var updatedLevel = state with { Level = input.Level, At = tick, LastReconciliation = input, DecayCarry = null };
        updatedLevels[idx] = updatedLevel;
        actors[input.ActorId] = actor with { Levels = updatedLevels };
        UpdateMindAfterNeedChange(input.ActorId, input.NeedId, rule, updatedLevel, input.Level < cur, input.Wake);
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

    private void UpdateMindAfterNeedChange(string actorId, string needId, NeedRule rule, LevelState nextState, bool dropped, bool wake)
    {
        if (!minds.TryGetValue(actorId, out var m) || m.RetiredAt != null) return;
        int nextLevel = nextState.Level;
        int threshold = (rule.Capacity * m.Profile.Threshold + 99) / 100;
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
                else if (dropped && wakeFloor > 0 && HasNeedDecay(actorId, needId))
                {
                    long dt = TicksUntilLevelAtMost(actorId, nextState, tick, wakeFloor - 1);
                    if (dt < m.Due - tick) nextDue = Math.Min(m.Due, tick + dt);
                }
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

    public BehaviorView View(BehaviorQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Participant? actor = query.ActorId == null ? null : actors[query.ActorId];
        Store? store = query.TargetId == null ? null : targets[query.TargetId];
        return new(tick, actors.Count, targets.Count, pending,
            actor?.Levels.Select(l => new NeedLevel(l.NeedId, Level(actor.ActorId, l, tick))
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
            int level = Level(actor.ActorId, state, at);
            if (level + effect.Delta < 0 || (effect.Delta < 0 && Level(actor.ActorId, state, at + action.Duration) + effect.Delta < 0))
                return 0;
            long before = rule.Capacity - Level(actor.ActorId, state, departure);
            long after = Math.Max(0, before - effect.Delta);
            score += ScaleNeedUtility(actor.ActorId, effect.NeedId, rule.Weight * (before * before - after * after));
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
        Intent? SelectBestManual(Participant evalActor)
        {
            Intent? candBest = null;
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
                    if (evalActor.Avoid is { } avoid && request.Tick < avoid.Until && avoid.TargetId == offer.TargetId &&
                        avoid.ActionId == rule.ActionId && avoid.Version == rule.Version) continue;
                    long score = Score(evalActor, rule, request.Tick, offer.Cost, walks: false);
                    if (score <= 0) continue;
                    var candidate = new Intent("", rule.ActionId, rule.Version, offer.TargetId, rule.Units,
                        request.Tick + rule.Duration, score);
                    if (Better(candidate, candBest)) candBest = candidate;
                }
            }
            return candBest;
        }
        static (string? ActionId, int Version, string? TargetId) KeyOf(Intent? i) =>
            i == null ? (null, 0, null) : (i.ActionId, i.Version, i.TargetId);
        Intent? best = SelectBestManual(actor);
        string[]? decisiveTraits = null;
        if (Traits != null && Traits.ActorHasTraits(request.ActorId))
        {
            var evalActor = MaterializeParticipantSnapshot(actor, request.Tick);
            var realKey = KeyOf(best);
            var actorTraitIds = Traits.ActorTraitIds(request.ActorId);
            try
            {
                traitCfActor = request.ActorId;
                traitCfIgnoreAll = true;
                traitCfIgnoreSingle = null;
                if (KeyOf(SelectBestManual(evalActor)) != realKey)
                {
                    traitCfIgnoreAll = false;
                    var decisive = new List<string>(actorTraitIds.Length);
                    foreach (string tid in actorTraitIds)
                    {
                        traitCfIgnoreSingle = tid;
                        if (KeyOf(SelectBestManual(evalActor)) != realKey)
                            decisive.Add(tid);
                    }
                    decisiveTraits = decisive.Count > 0 ? [.. decisive] : actorTraitIds;
                }
            }
            finally
            {
                traitCfActor = null;
                traitCfIgnoreAll = false;
                traitCfIgnoreSingle = null;
            }
        }
        return CommitChoice(actor, request.Turn, request.Tick, input, best, decisiveTraits);
    }

    private Decision CommitChoice(Participant actor, long turn, long at, string input, Intent? best, string[]? traitIds = null)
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
        Decision result = new(actor.ActorId, turn, tick, best == null ? "idle" : "pending", best)
        {
            TraitIds = traitIds
        };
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
                var updated = ApplyDeltaToLevel(actor.ActorId, levels[i], outcome.Tick, effect.Delta, outcome.ClampNeedUnderflow == true, out _);
                Require(updated != null, "Insufficient level at completion. Decline the intent.");
                levels[i] = updated!;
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
        int val = Level(actorId, levelState, evalTick);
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
