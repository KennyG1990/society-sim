namespace SocietySim.Hosting;

public sealed record TargetReplenishmentRule(int RegenUnits, int RegenIntervalTicks, int RegenCap);

public sealed record TargetReplenishmentState(int RegenUnits, int RegenIntervalTicks, int RegenCap, long LastTick);

public sealed record TargetReplenishmentChange(
    string World,
    string TargetId,
    long Revision,
    long Tick,
    string Source,
    string Reason,
    int? RegenUnits = null,
    int? RegenIntervalTicks = null,
    int? RegenCap = null);

public sealed partial class EngineSession
{
    public bool SetTargetReplenishment(TargetReplenishmentChange input)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var beh = Decisions;
        return RecordApplied(beh.SetTargetReplenishment(input), input.Tick, "behavior", "setTargetReplenishment",
            siteId: deltaFeed != null ? beh.SiteOfTarget(input.TargetId) : null,
            subjectId: input.TargetId,
            referenceId: input.Source,
            amount: input.RegenUnits);
    }
}

internal sealed partial class Behavior
{
    private readonly HashSet<string> replenishingTargets = new(StringComparer.Ordinal);

    internal bool IsTargetFrozen(string targetId)
    {
        if (detached.Contains(targetId)) return true;
        if (retiredSites.Count == 0) return false;
        var map = EnsureTargetSiteCache();
        return map != null && map.TryGetValue(targetId, out string? sid) && retiredSites.Contains(sid);
    }

    private static void ValidateReplenishmentParams(
        int? regenUnits,
        int? regenIntervalTicks,
        int? regenCap,
        int resourceCap,
        bool allowAllNull,
        out TargetReplenishmentRule? normalized)
    {
        if (regenUnits == null && regenIntervalTicks == null && regenCap == null)
        {
            Require(allowAllNull, "Specify replenishment parameters.");
            normalized = null;
            return;
        }
        Require(regenUnits != null && regenIntervalTicks != null,
            "Specify both regenUnits and regenIntervalTicks, or omit all replenishment fields.");
        int cap = regenCap ?? resourceCap;
        Require(cap >= 1 && cap <= resourceCap, "Invalid target replenishment cap.");
        Require(regenUnits!.Value > 0 && regenUnits.Value <= resourceCap, "Invalid target replenishment units.");
        Require(regenIntervalTicks!.Value is >= 1 and <= MaxCost, "Invalid target replenishment interval.");
        normalized = new TargetReplenishmentRule(regenUnits.Value, regenIntervalTicks.Value, cap);
    }

    private static int ComputeReplenishedUnits(Store store, long atTick, bool frozen)
    {
        if (frozen || store.Replenishment is not { } r || atTick <= r.LastTick)
            return store.Units;
        long intervals = (atTick - r.LastTick) / r.RegenIntervalTicks;
        if (intervals <= 0 || store.Units >= r.RegenCap)
            return store.Units;
        long headroom = r.RegenCap - store.Units;
        long added = intervals > headroom / r.RegenUnits ? headroom : intervals * r.RegenUnits;
        return store.Units + (int)added;
    }

    private static (int Units, TargetReplenishmentState? State, bool Changed) EvaluateReplenishmentState(
        Store store,
        long atTick,
        bool frozen)
    {
        if (frozen || store.Replenishment is not { } r || atTick <= r.LastTick)
            return (store.Units, store.Replenishment, false);
        long intervals = (atTick - r.LastTick) / r.RegenIntervalTicks;
        if (intervals <= 0)
            return (store.Units, store.Replenishment, false);
        long nextLastTick = r.LastTick + intervals * r.RegenIntervalTicks;
        int nextUnits = ComputeReplenishedUnits(store, atTick, frozen: false);
        return (nextUnits, r with { LastTick = nextLastTick }, true);
    }

    internal int EffectiveTargetUnits(string targetId, Store store, long atTick) =>
        store.Replenishment == null
            ? store.Units
            : ComputeReplenishedUnits(store, atTick, IsTargetFrozen(targetId));

    private Store MaterializedSnapshot(Store store)
    {
        if (store.Replenishment == null) return store;
        var (units, state, changed) = EvaluateReplenishmentState(store, tick, IsTargetFrozen(store.Last.TargetId));
        return changed ? store with { Units = units, Replenishment = state } : store;
    }

    private Store[] CaptureMaterializedTargets() =>
        replenishingTargets.Count == 0
            ? targets.Values.OrderBy(t => t.Last.TargetId, StringComparer.Ordinal).ToArray()
            : targets.Values.OrderBy(t => t.Last.TargetId, StringComparer.Ordinal).Select(MaterializedSnapshot).ToArray();

    private void MaterializeTargetAt(string targetId, long atTick, bool ignoreFrozen = false)
    {
        if (!replenishingTargets.Contains(targetId) || !targets.TryGetValue(targetId, out var store) || store.Replenishment == null)
            return;
        bool frozen = !ignoreFrozen && IsTargetFrozen(targetId);
        var (units, state, changed) = EvaluateReplenishmentState(store, atTick, frozen);
        if (changed)
            targets[targetId] = store with { Units = units, Replenishment = state };
    }

    private bool RefreshTargetReplenishments(long? targetTick = null)
    {
        if (replenishingTargets.Count == 0) return false;
        long atTick = targetTick ?? tick;
        bool anyGained = false;
        foreach (string tid in replenishingTargets)
        {
            if (!targets.TryGetValue(tid, out var store) || store.Replenishment == null) continue;
            var (nextUnits, nextState, changed) = EvaluateReplenishmentState(store, atTick, IsTargetFrozen(tid));
            if (!changed) continue;
            if (nextUnits > store.Units) anyGained = true;
            targets[tid] = store with { Units = nextUnits, Replenishment = nextState };
        }
        if (anyGained && shortages.Count > 0)
        {
            EvaluateThresholdShortages();
            foreach (string stid in shortages.Keys.Order(StringComparer.Ordinal).ToArray())
            {
                var st = shortages[stid];
                if (st.Status == "open")
                    WakeEligibleShortageWorkers(st);
            }
        }
        return anyGained;
    }

    private bool HasOpenShortage()
    {
        if (shortages.Count == 0) return false;
        foreach (var st in shortages.Values)
            if (st.Status == "open") return true;
        return false;
    }

    private long NextTargetReplenishmentTick(long until)
    {
        if (replenishingTargets.Count == 0) return long.MaxValue;
        long best = long.MaxValue;
        foreach (string tid in replenishingTargets)
        {
            if (!targets.TryGetValue(tid, out var store) || store.Replenishment is not { } r) continue;
            if (IsTargetFrozen(tid) || store.Units >= r.RegenCap) continue;
            long next = r.LastTick + r.RegenIntervalTicks;
            if (next <= until && next < best) best = next;
        }
        return best;
    }

    private static TargetReplenishmentRule? ToReplenishmentRule(TargetReplenishmentState? state) =>
        state == null ? null : new TargetReplenishmentRule(state.RegenUnits, state.RegenIntervalTicks, state.RegenCap);

    internal bool SetTargetReplenishment(TargetReplenishmentChange input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.World != world) throw new ArgumentException("Target replenishment world mismatch.");
        ModuleCatalog.CheckId(input.TargetId, "targetId");
        ModuleCatalog.CheckId(input.Source, "source");
        if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 256)
            throw new ArgumentException("Supply a replenishment reason up to 256 characters.");
        if (!targets.TryGetValue(input.TargetId, out var store))
            throw new ArgumentException("Unknown target.");
        if (store.LastReplenishmentChange is { } prev && input.Revision == prev.Revision)
        {
            Require(prev == input, "Conflicting target replenishment revision.");
            return false;
        }
        if (input.Tick != tick) throw new ArgumentException("Target replenishment tick must match the behavior clock.");
        Require(input.Revision > 0 && input.Revision - 1 == (store.LastReplenishmentChange?.Revision ?? 0),
            "Expected next target replenishment revision.");

        var rule = resources[store.Last.ResourceId];
        ValidateReplenishmentParams(input.RegenUnits, input.RegenIntervalTicks, input.RegenCap, rule.Capacity,
            allowAllNull: true, out var parsedRule);

        MaterializeTargetAt(input.TargetId, tick);
        store = targets[input.TargetId];
        TargetReplenishmentState? nextRep = parsedRule != null
            ? new TargetReplenishmentState(parsedRule.RegenUnits, parsedRule.RegenIntervalTicks, parsedRule.RegenCap, tick)
            : null;
        if (nextRep != null) replenishingTargets.Add(input.TargetId);
        else replenishingTargets.Remove(input.TargetId);
        targets[input.TargetId] = store with
        {
            Replenishment = nextRep,
            LastReplenishmentChange = input
        };
        return true;
    }
}
