namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    public BehaviorImage Capture() => new(1, tick, Describe(),
        actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).ToArray(),
        targets.Values.OrderBy(t => t.Last.TargetId, StringComparer.Ordinal).ToArray(), CaptureAutonomy());

    internal BehaviorImage CaptureCompacted(int? retainHabitatChanges) => new(1, tick, Describe(),
        actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).ToArray(),
        targets.Values.OrderBy(t => t.Last.TargetId, StringComparer.Ordinal).ToArray(),
        CaptureAutonomyCompacted(retainHabitatChanges));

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
            }
            if (actor.Avoid is { } avoid)
                Require(avoid.Version > 0 && avoid.Version <= actions[avoid.ActionId].Version &&
                    targets.ContainsKey(avoid.TargetId) && avoid.Until > 0 && avoid.Until <= tick + MaxCost, "Invalid setback.");
            ValidateDecision(actor, ids);
        }
        if (image.Autonomy != null) RestoreAutonomy(image.Autonomy);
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
        if (last.State=="interrupted")
        {
            Require(last.Outcome==null && intent.Version<=rule.Version,"Invalid interrupted intent.");
            return;
        }
        if (last.Outcome is { } receipt)
        {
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
