namespace SocietySim.Hosting;

public sealed record ActorBinding(string HostKey, string ActorId, string Kind, string[]? Roles = null,
    string[]? Affiliations = null, string[]? Tags = null, string[]? Capabilities = null, long ExpectedRevision = 0);
public sealed record ActorLookup(string? HostKey = null, string? ActorId = null);
public sealed record ActorIdentity(string HostKey, string ActorId, string Kind, string[] Roles,
    string[] Affiliations, string[] Tags, string[] Capabilities, long Revision);

internal sealed class ActorIdentities
{
    private readonly Dictionary<string, ActorIdentity> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> hostKeys = new(StringComparer.Ordinal);
    internal IEnumerable<string> ActorIds => actors.Keys;
    internal int Count => actors.Count;
    internal bool Known(string actor) => actors.ContainsKey(actor);
    internal string[]? AffiliationsUnsafe(string actor) => actors.TryGetValue(actor, out var value) ? value.Affiliations : null;

    private static string[] Normalize(string[]? values)
    {
        if (values == null) return [];
        if (values.Length > 64 || values.Any(s => !ModuleCatalog.ValidId(s)))
            throw new ArgumentException("A descriptor accepts up to 64 nonblank values per category.");
        return values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static ActorIdentity Describe(ActorBinding binding, long revision)
    {
        ModuleCatalog.CheckId(binding.HostKey, "hostKey");
        ModuleCatalog.CheckId(binding.ActorId, "actorId");
        ModuleCatalog.CheckId(binding.Kind, "kind");
        var capabilities = Normalize(binding.Capabilities);
        if (capabilities.Any(c => c is not ("witness" or "paidWork" or "shopMeals")))
            throw new ArgumentException("Unsupported identity capability. Use tags for host-specific descriptions.");
        return new(binding.HostKey, binding.ActorId, binding.Kind, Normalize(binding.Roles),
            Normalize(binding.Affiliations), Normalize(binding.Tags), capabilities, revision);
    }

    internal void ValidateBind(
        ActorBinding request,
        Action<ActorIdentity>? validate,
        Dictionary<string, ActorIdentity>? pendingActors,
        Dictionary<string, string>? pendingHostKeys,
        out bool wouldChange,
        out ActorIdentity next)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedRevision < 0) throw new ArgumentException("Supply a nonnegative expected revision.");
        next = Describe(request, 1);
        string? bound = null;
        if (pendingHostKeys != null && pendingHostKeys.TryGetValue(next.HostKey, out var pb)) bound = pb;
        else hostKeys.TryGetValue(next.HostKey, out bound);
        if (bound != null && bound != next.ActorId)
            throw new InvalidOperationException("The host key already belongs to another actor.");
        ActorIdentity? prior = null;
        if (pendingActors != null && pendingActors.TryGetValue(next.ActorId, out var pa)) prior = pa;
        else actors.TryGetValue(next.ActorId, out prior);
        if (prior != null)
        {
            if (next.HostKey != prior.HostKey) throw new InvalidOperationException("An actor cannot be rebound to a different host identity.");
            bool same = prior.Kind == next.Kind && prior.Roles.SequenceEqual(next.Roles) &&
                prior.Affiliations.SequenceEqual(next.Affiliations) && prior.Tags.SequenceEqual(next.Tags) &&
                prior.Capabilities.SequenceEqual(next.Capabilities);
            if (same && (request.ExpectedRevision == prior.Revision || request.ExpectedRevision == prior.Revision - 1))
            {
                wouldChange = false;
                next = prior;
                return;
            }
            if (request.ExpectedRevision != prior.Revision) throw new InvalidOperationException("Stale actor revision.");
            next = next with { Revision = checked(prior.Revision + 1) };
        }
        else if (request.ExpectedRevision != 0) throw new InvalidOperationException("New bindings start at revision zero.");
        validate?.Invoke(next);
        wouldChange = true;
    }

    public bool Bind(ActorBinding request, Action<ActorIdentity>? validate)
    {
        ValidateBind(request, validate, null, null, out bool wouldChange, out var next);
        if (!wouldChange) return false;
        actors[next.ActorId] = next;
        hostKeys[next.HostKey] = next.ActorId;
        return true;
    }

    public ActorIdentity? Resolve(ActorLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        if ((lookup.ActorId == null) == (lookup.HostKey == null)) throw new ArgumentException("Supply either actorId or hostKey.");
        ModuleCatalog.CheckId(lookup.ActorId ?? lookup.HostKey, "identity lookup");
        string? actor = lookup.ActorId ?? hostKeys.GetValueOrDefault(lookup.HostKey!);
        if (actor == null || !actors.TryGetValue(actor, out var value)) return null;
        // In-process callers can mutate arrays. Never hand out the directory's stored representation.
        return value with { Roles = [.. value.Roles], Affiliations = [.. value.Affiliations],
            Tags = [.. value.Tags], Capabilities = [.. value.Capabilities] };
    }

    public bool Allows(string actor, string capability) => actors.TryGetValue(actor, out var value) &&
        Array.BinarySearch(value.Capabilities, capability, StringComparer.Ordinal) >= 0;

    public void Require(string actor, string capability)
    {
        if (!Allows(actor, capability)) throw new InvalidOperationException($"Actor '{actor}' is unbound or lacks '{capability}'.");
    }

    // Records are replaced on revision; none of these arrays are exposed by reference to the host.
    public ActorIdentity[] Capture() => actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).ToArray();

    public static ActorIdentities Restore(ActorIdentity[] image)
    {
        var result = new ActorIdentities();
        foreach (var a in image)
        {
            var row = Describe(new(a.HostKey, a.ActorId, a.Kind, a.Roles, a.Affiliations, a.Tags, a.Capabilities), a.Revision);
            if (a.Revision < 1 || !result.actors.TryAdd(a.ActorId, row) || !result.hostKeys.TryAdd(a.HostKey, a.ActorId))
                throw new InvalidDataException("Duplicate or invalid saved actor identity.");
        }
        return result;
    }
}
