namespace SocietySim.Hosting;

public sealed record ActorBinding(string HostKey, string ActorId, string Kind, string[]? Roles = null,
    string[]? Affiliations = null, string[]? Tags = null, string[]? Capabilities = null, long ExpectedRevision = 0)
{
    public string? DisplayName { get; init; }
}
public sealed record ActorLookup(string? HostKey = null, string? ActorId = null);
public sealed record ActorIdentity(string HostKey, string ActorId, string Kind, string[] Roles,
    string[] Affiliations, string[] Tags, string[] Capabilities, long Revision)
{
    public string? DisplayName { get; init; }
}

internal sealed class ActorIdentities
{
    private readonly Dictionary<string, ActorIdentity> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> hostKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> idsIgnoreCase = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> displayNamesIgnoreCase = new(StringComparer.OrdinalIgnoreCase);
    private long displayNameVersion;
    internal IEnumerable<string> ActorIds => actors.Keys;
    internal int Count => actors.Count;
    internal long DisplayNameVersion => displayNameVersion;
    internal bool Known(string actor) => actors.ContainsKey(actor);
    private string[] inOrder = [];
    /// <summary>The how-manieth somebody is in the order of the IDs. It says nothing else about the name.</summary>
    internal int NumberOf(string actor)
    {
        if (inOrder.Length != actors.Count) inOrder = [.. actors.Keys.Order(StringComparer.Ordinal)];
        return Array.BinarySearch(inOrder, actor, StringComparer.Ordinal);
    }
    internal ActorIdentity? FindUnsafe(string actorId) => actors.TryGetValue(actorId, out var value) ? value : null;
    internal string? DisplayNameOf(string actorId) => actors.TryGetValue(actorId, out var value) ? value.DisplayName : null;
    internal string? SafeUniqueDisplayNameOf(string actorId)
    {
        string? name = DisplayNameOf(actorId);
        if (name == null || displayNamesIgnoreCase.GetValueOrDefault(name) != 1 || KnownIgnoreCase(name, exceptActorId: actorId))
            return null;
        return name;
    }
    internal bool KnownIgnoreCase(string candidate, string? exceptActorId = null) =>
        idsIgnoreCase.TryGetValue(candidate, out var matches) &&
        matches.Any(id => exceptActorId == null || !string.Equals(id, exceptActorId, StringComparison.Ordinal));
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
        if (binding.DisplayName != null)
            ModuleCatalog.CheckSingleLineText(binding.DisplayName, "displayName", 256);
        var capabilities = Normalize(binding.Capabilities);
        if (capabilities.Any(c => c is not ("witness" or "paidWork" or "shopMeals")))
            throw new ArgumentException("Unsupported identity capability. Use tags for host-specific descriptions.");
        return new(binding.HostKey, binding.ActorId, binding.Kind, Normalize(binding.Roles),
            Normalize(binding.Affiliations), Normalize(binding.Tags), capabilities, revision)
        {
            DisplayName = binding.DisplayName
        };
    }

    private void IndexActorId(string actorId)
    {
        if (!idsIgnoreCase.TryGetValue(actorId, out var list))
            idsIgnoreCase[actorId] = list = [];
        if (!list.Contains(actorId, StringComparer.Ordinal))
            list.Add(actorId);
    }

    private void TrackDisplayName(string? oldName, string? newName)
    {
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return;
        if (oldName != null && displayNamesIgnoreCase.TryGetValue(oldName, out int oldCount))
        {
            if (oldCount <= 1) displayNamesIgnoreCase.Remove(oldName);
            else displayNamesIgnoreCase[oldName] = oldCount - 1;
        }
        if (newName != null)
            displayNamesIgnoreCase[newName] = displayNamesIgnoreCase.GetValueOrDefault(newName) + 1;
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
            bool coreSame = prior.Kind == next.Kind && prior.Roles.SequenceEqual(next.Roles) &&
                prior.Affiliations.SequenceEqual(next.Affiliations) && prior.Tags.SequenceEqual(next.Tags) &&
                prior.Capabilities.SequenceEqual(next.Capabilities);
            bool nameSame = string.Equals(prior.DisplayName, next.DisplayName, StringComparison.Ordinal);
            if (coreSame && nameSame && (request.ExpectedRevision == prior.Revision || request.ExpectedRevision == prior.Revision - 1))
            {
                wouldChange = false;
                next = prior;
                return;
            }
            if (request.ExpectedRevision != prior.Revision) throw new InvalidOperationException("Stale actor revision.");
            // Display-name updates must leave Revision unchanged so active contracts using IdentityRevision are undisturbed.
            next = next with { Revision = coreSame ? prior.Revision : checked(prior.Revision + 1) };
        }
        else if (request.ExpectedRevision != 0) throw new InvalidOperationException("New bindings start at revision zero.");
        validate?.Invoke(next);
        wouldChange = true;
    }

    public bool Bind(ActorBinding request, Action<ActorIdentity>? validate) =>
        Bind(request, validate, out _);

    internal bool Bind(ActorBinding request, Action<ActorIdentity>? validate, out bool coreChanged)
    {
        ActorIdentity? prior = actors.GetValueOrDefault(request?.ActorId ?? "");
        ValidateBind(request!, validate, null, null, out bool wouldChange, out var next);
        if (!wouldChange)
        {
            coreChanged = false;
            return false;
        }
        coreChanged = prior == null || next.Revision != prior.Revision;
        bool nameChanged = (prior?.DisplayName != null || next.DisplayName != null) &&
            !string.Equals(prior?.DisplayName, next.DisplayName, StringComparison.Ordinal);
        bool collidesWithDisplayName = prior == null && displayNamesIgnoreCase.ContainsKey(next.ActorId);
        actors[next.ActorId] = next;
        hostKeys[next.HostKey] = next.ActorId;
        IndexActorId(next.ActorId);
        TrackDisplayName(prior?.DisplayName, next.DisplayName);
        if (nameChanged || collidesWithDisplayName) displayNameVersion++;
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
        try
        {
            foreach (var a in image)
            {
                var row = Describe(new(a.HostKey, a.ActorId, a.Kind, a.Roles, a.Affiliations, a.Tags, a.Capabilities)
                {
                    DisplayName = a.DisplayName
                }, a.Revision);
                if (a.Revision < 1 || !result.actors.TryAdd(a.ActorId, row) || !result.hostKeys.TryAdd(a.HostKey, a.ActorId))
                    throw new InvalidDataException("Duplicate or invalid saved actor identity.");
                result.IndexActorId(a.ActorId);
                result.TrackDisplayName(null, row.DisplayName);
            }
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("Duplicate or invalid saved actor identity.", ex);
        }
        return result;
    }
}
