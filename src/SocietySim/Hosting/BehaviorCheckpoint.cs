namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    public BehaviorImage Capture() => new(1, tick, Describe(),
        actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).ToArray(),
        CaptureMaterializedTargets(), CaptureAutonomy())
    {
        NeedDeltas = needDeltas.Count == 0 ? null : needDeltas.ToArray(),
        CompactedNeedDeltas = foldedNeedDeltas > 0
            ? new(foldedNeedDeltas, new(foldedNeedDeltaHashes, StringComparer.Ordinal))
            : null,
        Inclinations = CaptureInclinations()
    };

    internal BehaviorImage CaptureCompacted(int? retainHabitatChanges, int? retainNeedDeltas = null, int? retainSustainedEvents = null)
    {
        NeedDelta[]? savedDeltas;
        NeedDeltaCompaction? compactedDeltas;
        int remainingFoldBudget = Math.Max(0, MaxFoldedNeedDeltas - foldedNeedDeltaHashes.Count);
        int foldCount = retainNeedDeltas == null
            ? 0
            : Math.Min(Math.Max(0, needDeltas.Count - retainNeedDeltas.Value), remainingFoldBudget);
        if (foldCount <= 0)
        {
            savedDeltas = needDeltas.Count == 0 ? null : needDeltas.ToArray();
            compactedDeltas = foldedNeedDeltas > 0
                ? new(foldedNeedDeltas, new(foldedNeedDeltaHashes, StringComparer.Ordinal))
                : null;
        }
        else
        {
            var nextHashes = new Dictionary<string, string>(foldedNeedDeltaHashes, StringComparer.Ordinal);
            for (int i = 0; i < foldCount; i++)
            {
                var d = needDeltas[i];
                nextHashes[d.EventId] = NeedDeltaFingerprint(d);
            }
            var retained = needDeltas.Skip(foldCount).ToArray();
            savedDeltas = retained.Length == 0 ? null : retained;
            compactedDeltas = new(nextHashes.Count, nextHashes);
        }
        return new(1, tick, Describe(),
            actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).ToArray(),
            CaptureMaterializedTargets(),
            CaptureAutonomyCompacted(retainHabitatChanges, retainSustainedEvents))
        {
            NeedDeltas = savedDeltas,
            CompactedNeedDeltas = compactedDeltas,
            Inclinations = CaptureInclinations()
        };
    }

    public static Behavior Restore(string world, BehaviorImage image, ActorIdentities directory)
    {
        var result = new Behavior(world);
        try { result.Load(image, directory); }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("Invalid behavior checkpoint.", e);
        }
        return result;
    }

    private void Load(BehaviorImage image, ActorIdentities directory)
    {
        Require(image.Version == 1 && image.Tick is >= 0 and <= MaxTick, "Invalid behavior format or tick.");
        tick = image.Tick;
        foreach (var n in image.Definitions.Needs) Require(Define(n), "Duplicate need.");
        foreach (var r in image.Definitions.Resources) Require(Define(r), "Duplicate resource.");
        foreach (var a in image.Definitions.Actions)
        {
            ArgumentNullException.ThrowIfNull(a);
            Require(!actions.ContainsKey(a.ActionId) && Define(a, restoring: true).Applied, "Invalid saved action.");
        }
        foreach (var stock in image.Targets)
        {
            ArgumentNullException.ThrowIfNull(stock);
            var supply = stock.Last;
            ModuleCatalog.CheckId(supply.TargetId, "targetId");
            var rule = resources[supply.ResourceId];
            ValidateReplenishmentParams(supply.RegenUnits, supply.RegenIntervalTicks, supply.RegenCap, rule.Capacity,
                allowAllNull: true, out _);
            if (stock.Replenishment is { } rep)
            {
                Require(rep.RegenUnits > 0 && rep.RegenUnits <= rule.Capacity &&
                    rep.RegenIntervalTicks is >= 1 and <= MaxCost &&
                    rep.RegenCap >= 1 && rep.RegenCap <= rule.Capacity &&
                    rep.LastTick >= 0 && rep.LastTick <= tick,
                    "Invalid saved target replenishment.");
                replenishingTargets.Add(supply.TargetId);
            }
            if (stock.LastReplenishmentChange is { } lrep)
            {
                Require(lrep.World == world && lrep.TargetId == supply.TargetId && lrep.Revision > 0 &&
                    lrep.Tick >= 0 && lrep.Tick <= tick &&
                    ModuleCatalog.ValidId(lrep.Source) && !string.IsNullOrWhiteSpace(lrep.Reason) && lrep.Reason.Length <= 256,
                    "Invalid saved target replenishment change.");
                ValidateReplenishmentParams(lrep.RegenUnits, lrep.RegenIntervalTicks, lrep.RegenCap, rule.Capacity,
                    allowAllNull: true, out _);
            }
            else if (supply.RegenUnits != null)
            {
                Require(stock.Replenishment is { } repInit &&
                    repInit.RegenUnits == supply.RegenUnits &&
                    repInit.RegenIntervalTicks == supply.RegenIntervalTicks &&
                    repInit.RegenCap == (supply.RegenCap ?? rule.Capacity),
                    "Invalid initial saved target replenishment.");
            }
            else if (supply.Revision == 1)
            {
                Require(stock.Replenishment == null, "Unexpected saved target replenishment.");
            }
            Require(supply.Revision > 0 && supply.Units > 0 && supply.Units <= rule.Capacity &&
                stock.Units >= 0 && stock.Units <= rule.Capacity && stock.Reserved >= 0 && stock.Reserved <= stock.Units &&
                targets.TryAdd(supply.TargetId, stock with { Reserved = 0 }), "Invalid saved supply.");
            if (stock.LastReconciliation is { } rec)
                Require(rec.World == world && rec.TargetId == supply.TargetId && rec.Revision > 0 &&
                    rec.Units >= 0 && rec.Units <= rule.Capacity && rec.Tick >= 0 && rec.Tick <= tick &&
                    ModuleCatalog.ValidId(rec.Source) && !string.IsNullOrWhiteSpace(rec.Reason) && rec.Reason.Length <= 256,
                    "Invalid saved target reconciliation.");
        }
        foreach (var actor in image.Actors)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Require(directory.Resolve(new(ActorId: actor.ActorId)) != null && actors.TryAdd(actor.ActorId, actor)
                && actor.Levels.Length is > 0 and <= 32, "Unknown or duplicate actor.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var level in actor.Levels)
            {
                ArgumentNullException.ThrowIfNull(level);
                var rule = needs[level.NeedId];
                Require(ids.Add(level.NeedId) && level.At >= 0 && level.At <= tick &&
                    level.Initial >= 0 && level.Initial <= rule.Capacity && level.Level >= 0 && level.Level <= rule.Capacity,
                    "Invalid saved level.");
                if (level.LastReconciliation is { } lrec)
                    Require(lrec.World == world && lrec.ActorId == actor.ActorId && lrec.NeedId == level.NeedId &&
                        lrec.Revision > 0 && lrec.Level >= 0 && lrec.Level <= rule.Capacity &&
                        lrec.Tick >= 0 && lrec.Tick <= level.At && ModuleCatalog.ValidId(lrec.Source) &&
                        !string.IsNullOrWhiteSpace(lrec.Reason) && lrec.Reason.Length <= 256,
                        "Invalid saved need reconciliation.");
            }
            if (actor.Avoid is { } avoid)
                Require(avoid.Version > 0 && avoid.Version <= actions[avoid.ActionId].Version &&
                    targets.ContainsKey(avoid.TargetId) && avoid.Until > 0 && avoid.Until <= tick + MaxCost, "Invalid setback.");
            ValidateDecision(actor, ids);
        }
        if (image.CompactedNeedDeltas is { } compactedNeeds)
        {
            if (compactedNeeds.FoldedHashes is not { } hashes || compactedNeeds.FoldedCount < 1 ||
                compactedNeeds.FoldedCount > MaxFoldedNeedDeltas || hashes.Count != compactedNeeds.FoldedCount)
                throw new ArgumentException("Invalid compacted need deltas.");
            foreach (var (eventId, hash) in hashes)
            {
                ModuleCatalog.CheckId(eventId, "eventId");
                Require(hash is { Length: 32 } && hash.All(Uri.IsHexDigit), "Invalid folded need delta hash.");
                foldedNeedDeltaHashes.Add(eventId, hash!.ToLowerInvariant());
            }
            foldedNeedDeltas = compactedNeeds.FoldedCount;
        }
        if (image.NeedDeltas is { } savedNeedDeltas)
        {
            Require(savedNeedDeltas.Length <= MaxNeedDeltas, "Too many saved need deltas.");
            foreach (var d in savedNeedDeltas)
            {
                ArgumentNullException.ThrowIfNull(d);
                Require(d.World == world, "Invalid saved need delta world.");
                ModuleCatalog.CheckId(d.EventId, "eventId");
                ModuleCatalog.CheckId(d.ActorId, "actorId");
                ModuleCatalog.CheckId(d.NeedId, "needId");
                ModuleCatalog.CheckId(d.Source, "source");
                Require(!string.IsNullOrWhiteSpace(d.Reason) && d.Reason.Length <= 256 &&
                    d.Tick >= 0 && d.Tick <= tick && d.Delta != 0 &&
                    needs.TryGetValue(d.NeedId, out var rule) && Math.Abs((long)d.Delta) <= rule.Capacity &&
                    actors.TryGetValue(d.ActorId, out var actor) && actor.Levels.Any(l => l.NeedId == d.NeedId) &&
                    !foldedNeedDeltaHashes.ContainsKey(d.EventId) && needDeltasById.TryAdd(d.EventId, d),
                    "Invalid saved need delta.");
                needDeltas.Add(d);
            }
        }
        if (image.Autonomy != null) RestoreAutonomy(image.Autonomy, directory);
        if (replenishingTargets.Count > 0)
        {
            foreach (var stock in image.Targets)
            {
                if (stock.Replenishment is { } rep && !IsTargetFrozen(stock.Last.TargetId))
                    Require(tick - rep.LastTick < rep.RegenIntervalTicks, "Unmaterialized saved target replenishment.");
            }
        }
        RestoreInclinations(image.Inclinations, directory);
        foreach (var stock in image.Targets)
            Require(targets[stock.Last.TargetId].Reserved == stock.Reserved, "Reservation mismatch.");
    }

    private void ValidateDecision(Participant actor, HashSet<string> ids)
    {
        if (actor.Last is not { } last)
        {
            Require(actor.InputHash == null, "Unexpected input hash.");
            return;
        }
        Require(actor.InputHash is { Length: 64 } && actor.InputHash.All(Uri.IsHexDigit) &&
            last.ActorId == actor.ActorId && last.Turn > 0 && last.Tick >= 0 && last.Tick <= tick, "Invalid saved decision.");
        if (last.Intent is not { } intent)
        {
            Require(last.State == "idle" && last.Outcome == null, "Invalid idle decision.");
            return;
        }
        var original = actions[intent.ActionId];
        var rule = last.State=="pending" ? Remaining(original,intent.Offset) : original;
        var stock = targets[intent.TargetId];
        Require(intent.Score > 0 && intent.DueTick > last.Tick && intent.DueTick <= MaxTick &&
            intent.Units > 0 && intent.Version > 0 && intent.Version <= rule.Version &&
            intent.IntentId is { Length: 64 } && intent.IntentId.All(Uri.IsHexDigit), "Invalid saved intent.");
        if (last.State is "interrupted" or "cancelled")
        {
            Require(last.Outcome == null && intent.Version <= rule.Version,
                last.State == "cancelled" ? "Invalid cancelled intent." : "Invalid interrupted intent.");
            return;
        }
        if (last.Outcome is { } receipt)
        {
            ValidateClampNeedUnderflow(receipt.Success, receipt.ClampNeedUnderflow);
            Require(receipt.ActorId == last.ActorId && receipt.IntentId == intent.IntentId &&
                receipt.Tick >= (receipt.Success ? intent.DueTick : last.Tick) && receipt.Tick <= tick &&
                last.State == (receipt.Success ? "completed" : "declined"), "Invalid saved receipt.");
            return;
        }
        Require(last.State == "pending" && rule.Version == intent.Version && rule.ResourceId == stock.Last.ResourceId &&
            rule.Units == intent.Units && rule.Duration == intent.DueTick - last.Tick &&
            rule.Effects.All(e => ids.Contains(e.NeedId)) && stock.Units - stock.Reserved >= intent.Units &&
            Token(actor.InputHash!, intent, original) == intent.IntentId, "Invalid pending intent.");
        targets[intent.TargetId] = stock with { Reserved = stock.Reserved + intent.Units };
        activeRules[rule.ActionId] = activeRules.GetValueOrDefault(rule.ActionId) + 1;
        pending++;
    }
}
