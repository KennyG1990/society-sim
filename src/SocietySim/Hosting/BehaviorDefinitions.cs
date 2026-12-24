namespace SocietySim.Hosting;

// Only data crosses the adapter boundary. Names have no implicit semantics.
public sealed record NeedRule(string NeedId, int Capacity, int Decay, int Weight = 1);
public sealed record ResourceRule(string ResourceId, int Capacity);
public sealed record NeedEffect(string NeedId, int Delta);
public sealed record ActionRule(string ActionId, int Version, string ResourceId, int Units, int Duration,
    NeedEffect[] Effects, string? RequiredTag = null, int Cost = 0, int RetryDelay = 0)
{
    public bool? Divisible { get; init; }
    public bool? AgreementOnly { get; init; }
    public bool? Discretionary { get; init; }
    public int? ReserveFloor { get; init; }
    public string? Family { get; init; }
}
public sealed record DefinitionResult(bool Applied, string[] MissingNeeds, string[] MissingResources);
public sealed record BehaviorDefinitions(NeedRule[] Needs, ResourceRule[] Resources, ActionRule[] Actions);
public sealed record InitialNeed(string ActorId, string NeedId, int Level);
public sealed record Supply(string TargetId, string ResourceId, int Units, long Revision)
{
    public int? RegenUnits { get; init; }
    public int? RegenIntervalTicks { get; init; }
    public int? RegenCap { get; init; }
}
public sealed record TargetReconciliation(string World, string TargetId, int Units, long Revision, long Tick, string Source, string Reason);
public sealed record NeedDelta(string World, string EventId, string ActorId, string NeedId, int Delta, long Tick, string Source, string Reason, bool Wake = true);
public sealed record NeedReconciliation(string World, string ActorId, string NeedId, int Level, long Revision, long Tick, string Source, string Reason, bool Wake = true);
public sealed record Opportunity(string TargetId, int Cost = 0);
public sealed record ChoiceRequest(string ActorId, long Turn, long Tick, Opportunity[] Opportunities, string? ContextId = null);
public sealed record ActionOutcome(string ActorId, string IntentId, long Tick, bool Success)
{
    public bool? ClampNeedUnderflow { get; init; }
}
public sealed record Intent(string IntentId, string ActionId, int Version, string TargetId, int Units, long DueTick, long Score)
{
    public int? Offset { get; init; }
    public bool? CanInterrupt { get; init; }
    public int? MapRevision { get; init; }
}
public sealed record Decision(string ActorId, long Turn, long Tick, string State, Intent? Intent = null, ActionOutcome? Outcome = null)
{
    public string[]? TraitIds { get; init; }

    public bool Equals(Decision? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Turn == other.Turn &&
        Tick == other.Tick &&
        State == other.State &&
        Equals(Intent, other.Intent) &&
        Equals(Outcome, other.Outcome) &&
        TraitsBook.SameArray(TraitIds, other.TraitIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Turn);
        hash.Add(Tick);
        hash.Add(State, StringComparer.Ordinal);
        hash.Add(Intent);
        hash.Add(Outcome);
        TraitsBook.AddArrayHash(ref hash, TraitIds);
        return hash.ToHashCode();
    }
}
public sealed record NeedLevel(string NeedId, int Level)
{
    public long? ReconciliationRevision { get; init; }
}
public sealed record TargetStock(string TargetId, string ResourceId, int Units, int Reserved, long Revision, long? ReconciliationRevision = null)
{
    public TargetReplenishmentRule? Replenishment { get; init; }
    public long? ReplenishmentRevision { get; init; }
}
public sealed record BehaviorQuery(string? ActorId = null, string? TargetId = null);
public sealed record BehaviorView(long Tick, int Actors, int Targets, int Pending, NeedLevel[]? Levels,
    Decision? LastDecision, TargetStock? Stock)
{
    public ActionMemoryRule? ActionMemory { get; init; }
}

internal sealed partial class Behavior
{
    private const int MaxRules = 1024, MaxLevel = 10000, MaxCost = 1000000;
    private readonly Dictionary<string, NeedRule> needs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResourceRule> resources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActionRule> actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ActionRule>> byResource = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> activeRules = new(StringComparer.Ordinal);
    private static void Require(bool valid, string message)
    {
        if (!valid) throw new ArgumentException(message);
    }

    public bool Define(NeedRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ModuleCatalog.CheckId(rule.NeedId, "needId");
        Require(rule.Capacity is > 0 and <= MaxLevel && rule.Decay >= 0 && rule.Decay <= rule.Capacity &&
            rule.Weight is > 0 and <= 100, "Invalid need bounds.");
        return Register(needs, rule.NeedId, rule);
    }

    public bool Define(ResourceRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ModuleCatalog.CheckId(rule.ResourceId, "resourceId");
        Require(rule.Capacity is > 0 and <= 1000000, "Invalid resource capacity.");
        return Register(resources, rule.ResourceId, rule);
    }

    private static bool Register<T>(Dictionary<string, T> rules, string key, T rule) where T : class
    {
        if (rules.TryGetValue(key, out var prior))
        {
            Require(prior.Equals(rule), "Conflicting definition. Use a new ID.");
            return false;
        }
        Require(rules.Count < MaxRules, "Definition limit reached.");
        rules.Add(key, rule);
        return true;
    }

    public DefinitionResult Define(ActionRule rule, bool restoring = false)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (restoring) Require(rule.Discretionary != false, "Invalid saved discretionary flag.");
        ModuleCatalog.CheckId(rule.ActionId, "actionId");
        Require(rule.AgreementOnly!=true || rule.Divisible!=true,"Agreed work is atomic.");
        Require(rule.Discretionary != true || rule.AgreementOnly != true, "Discretionary actions cannot be agreement-only.");
        Require(rule.ReserveFloor == null || (rule.Discretionary == true && rule.ReserveFloor is >= 1 and <= 1_000_000),
            "ReserveFloor requires a discretionary action and positive floor up to 1000000.");
        ModuleCatalog.CheckId(rule.ResourceId, "resourceId");
        if (rule.RequiredTag != null) ModuleCatalog.CheckId(rule.RequiredTag, "requiredTag");
        if (rule.Family != null) ModuleCatalog.CheckId(rule.Family, "family");
        Require(rule.Version > 0 && rule.Duration is > 0 and <= MaxCost && rule.Cost is >= 0 and <= MaxCost && rule.RetryDelay is >= 0 and <= MaxCost
            && rule.Units is > 0 and <= 1000000 && rule.Effects is { Length: > 0 and <= 8 }, "Invalid action bounds.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effect in rule.Effects)
        {
            ArgumentNullException.ThrowIfNull(effect);
            ModuleCatalog.CheckId(effect.NeedId, "needId");
            Require(seen.Add(effect.NeedId) && effect.Delta is >= -MaxLevel and <= MaxLevel and not 0, "Invalid or duplicate effect.");
        }
        Require(rule.Effects.Any(e => e.Delta > 0), "An action needs a positive effect.");
        Require(rule.Divisible!=true || rule.Duration>1 && rule.Units%rule.Duration==0 &&
            rule.Effects.All(e=>e.Delta%rule.Duration==0),"Divisible work needs whole units and effects per tick.");
        rule = rule with
        {
            Effects = rule.Effects.OrderBy(e => e.NeedId, StringComparer.Ordinal).ToArray(),
            Discretionary = rule.Discretionary == true ? true : null
        };
        if (actions.TryGetValue(rule.ActionId, out var prior))
        {
            if (prior.Version == rule.Version)
            {
                Require((prior with { Effects = rule.Effects }) == rule && prior.Effects.SequenceEqual(rule.Effects),
                    "Conflicting action version.");
                return new(false, [], []);
            }
            Require(rule.Version == (long)prior.Version + 1, "Expected next action version.");
            Require(activeRules.GetValueOrDefault(rule.ActionId) == 0, "Action has pending intents.");
            Require(rule.AgreementOnly==prior.AgreementOnly && rule.Discretionary == prior.Discretionary && !PinnedAction(rule.ActionId),
                "Authorization mode is fixed and agreed versions stay pinned through the window.");
        }
        else
        {
            Require(restoring || rule.Version == 1, "New actions start at version 1.");
            Require(actions.Count < MaxRules, "Definition limit reached.");
        }
        string[] missing = seen.Where(n => !needs.ContainsKey(n)).Order(StringComparer.Ordinal).ToArray();
        if (!resources.TryGetValue(rule.ResourceId, out var resource) || missing.Length != 0)
            return new(false, missing, resource == null ? [rule.ResourceId] : []);
        Require(rule.Units <= resource.Capacity &&
            (rule.ReserveFloor == null || rule.ReserveFloor <= resource.Capacity) &&
            rule.Effects.All(e => Math.Abs(e.Delta) <= needs[e.NeedId].Capacity),
            "Action exceeds declared capacity.");
        if (prior != null) byResource[prior.ResourceId].Remove(prior);
        if (!byResource.TryGetValue(rule.ResourceId, out var list)) byResource.Add(rule.ResourceId, list = []);
        list.Add(rule);
        list.Sort((a, b) => string.CompareOrdinal(a.ActionId, b.ActionId));
        actions[rule.ActionId] = rule;
        return new(true, [], []);
    }

    public BehaviorDefinitions Describe() => new(needs.Values.OrderBy(n => n.NeedId, StringComparer.Ordinal).ToArray(),
        resources.Values.OrderBy(r => r.ResourceId, StringComparer.Ordinal).ToArray(),
        actions.Values.OrderBy(a => a.ActionId, StringComparer.Ordinal).Select(a => a with { Effects = [.. a.Effects] }).ToArray());
}
