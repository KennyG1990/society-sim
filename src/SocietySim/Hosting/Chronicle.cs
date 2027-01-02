namespace SocietySim.Hosting;

public sealed record ChronicleEntry(
    string EntryId,
    long Tick,
    string Kind,
    int Salience,
    string Summary,
    string? Site = null,
    string[]? Actors = null,
    string[]? CauseIds = null,
    string[]? EvidenceIds = null,
    string[]? Witnesses = null,
    string Visibility = "witnessed");

public sealed record ChronicleExplainQuery(
    string EntryId,
    string View = "world",
    string? ActorId = null,
    long? AsOfTick = null,
    int MaxDepth = 16);

public sealed record ChronicleQuery(
    string View = "world",
    string? ActorId = null,
    long? AsOfTick = null,
    string? Site = null,
    string? Kind = null,
    string? InvolvingActor = null,
    int? MinSalience = null,
    long? SinceTick = null,
    long? UntilTick = null,
    int Limit = 64);

public sealed record ChronicleNodeView(
    string EntryId,
    long Tick,
    string Kind,
    int Salience,
    string Summary,
    string? Site,
    string[] Actors,
    string[] CauseIds,
    string[] EvidenceIds,
    string Basis,
    int? Depth = null,
    string[]? Witnesses = null,
    string? Visibility = null);

public sealed record ChronicleEdge(string CauseId, string EffectId);

public sealed record ChronicleExplanation(
    bool Found,
    string View,
    string RootEntryId,
    ChronicleNodeView[] Nodes,
    ChronicleEdge[] Edges);

public sealed record ChronicleStatusView(string View, int TotalEntries, ChronicleNodeView[] Entries);

internal sealed record ChronicleImage(ChronicleEntry[] Entries)
{
    public CommunityChronicleImage? Community { get; init; }
}

/// <summary>How somebody can know of an entry: by evidence that they hold, or because somebody has told them the entry itself.</summary>
internal sealed record KnownThrough(Func<string, string, long, string?> Evidence, Func<string, long, bool>? Heard = null);

internal sealed class ChronicleBook
{
    private const long MaxTick = 1_000_000_000_000;
    private readonly List<ChronicleEntry> ordered = [];
    private readonly Dictionary<string, ChronicleEntry> byId = new(StringComparer.Ordinal);
    private long lastTick;

    internal CommunityChronicleBook Community { get; } = new();

    internal static string[] NormalizeIds(string[]? raw, string field, int max = 64)
    {
        if (raw == null) return [];
        if (raw.Length > max)
            throw new ArgumentException($"Supply at most {max} {field} IDs.");
        var copy = raw.ToArray();
        for (int i = 0; i < copy.Length; i++)
            ModuleCatalog.CheckId(copy[i], field);
        Array.Sort(copy, StringComparer.Ordinal);
        for (int i = 1; i < copy.Length; i++)
            if (copy[i] == copy[i - 1])
                throw new ArgumentException($"Duplicate {field} ID '{copy[i]}'.");
        return copy;
    }

    private static ChronicleEntry ValidateAndNormalize(ChronicleEntry input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EntryId, "entryId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        if (input.Tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative chronicle tick within bounds.");
        if (input.Salience is < 1 or > 100)
            throw new ArgumentException("Supply salience between 1 and 100.");
        if (string.IsNullOrWhiteSpace(input.Summary) || input.Summary.Length > 512)
            throw new ArgumentException("Supply a nonblank summary of up to 512 characters.");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        if (input.Visibility is not ("witnessed" or "public"))
            throw new ArgumentException("Select visibility 'witnessed' or 'public'.");
        return new ChronicleEntry(
            input.EntryId,
            input.Tick,
            input.Kind,
            input.Salience,
            input.Summary,
            input.Site,
            NormalizeIds(input.Actors, "actors"),
            NormalizeIds(input.CauseIds, "causeIds"),
            NormalizeIds(input.EvidenceIds, "evidenceIds"),
            NormalizeIds(input.Witnesses, "witnesses"),
            input.Visibility);
    }

    private static bool SameNormalized(ChronicleEntry a, ChronicleEntry b) =>
        a.EntryId == b.EntryId &&
        a.Tick == b.Tick &&
        a.Kind == b.Kind &&
        a.Salience == b.Salience &&
        a.Summary == b.Summary &&
        a.Site == b.Site &&
        a.Visibility == b.Visibility &&
        a.Actors!.SequenceEqual(b.Actors!) &&
        a.CauseIds!.SequenceEqual(b.CauseIds!) &&
        a.EvidenceIds!.SequenceEqual(b.EvidenceIds!) &&
        a.Witnesses!.SequenceEqual(b.Witnesses!);

    public bool Record(
        ChronicleEntry input,
        Func<string, bool>? isKnownActor,
        Func<string, bool>? isKnownWitness)
    {
        var normalized = ValidateAndNormalize(input);
        if (byId.TryGetValue(normalized.EntryId, out var prior))
        {
            if (SameNormalized(prior, normalized)) return false;
            throw new InvalidOperationException("Chronicle entry ID already identifies a different event.");
        }

        if (isKnownActor != null)
        {
            foreach (string a in normalized.Actors!)
                if (!isKnownActor(a))
                    throw new ArgumentException($"Unknown actor '{a}'.");
            foreach (string w in normalized.Witnesses!)
                if (!isKnownActor(w))
                    throw new ArgumentException($"Unknown witness '{w}'.");
        }
        else if (isKnownWitness != null)
        {
            foreach (string w in normalized.Witnesses!)
                if (!isKnownWitness(w))
                    throw new ArgumentException($"Register witness '{w}' before recording chronicle entry.");
        }

        foreach (string causeId in normalized.CauseIds!)
        {
            if (causeId == normalized.EntryId)
                throw new ArgumentException("A chronicle entry cannot cause itself.");
            if (!byId.TryGetValue(causeId, out var parent))
                throw new ArgumentException($"Unknown causal parent '{causeId}'.");
            if (parent.Tick > normalized.Tick)
                throw new ArgumentException("Causal parent tick cannot exceed child tick.");
        }

        byId.Add(normalized.EntryId, normalized);
        ordered.Add(normalized);
        if (normalized.Tick > lastTick) lastTick = normalized.Tick;
        return true;
    }

    internal long LastTick => Math.Max(lastTick, Community.LastTick);
    internal IReadOnlyList<ChronicleEntry> EntriesSnapshot() => ordered;
    internal bool HasEntry(string entryId) => byId.ContainsKey(entryId);
    internal bool TryGetEntry(string entryId, out ChronicleEntry entry) => byId.TryGetValue(entryId, out entry!);

    /// <summary>How somebody knows of an entry, or null if they don't.</summary>
    internal string? BasisOf(ChronicleEntry entry, string actorId, long at, KnownThrough? through) =>
        ResolveVisibility(entry, actorId, at, through)?.Basis;

    public HashSet<string> ReferencedEvidenceIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in ordered)
        {
            ids.Add(e.EntryId);
            foreach (string ev in e.EvidenceIds!)
                ids.Add(ev);
        }
        ids.UnionWith(Community.ReferencedEvidenceIds());
        return ids;
    }

    private (string Basis, string[] VisibleEvidence)? ResolveVisibility(
        ChronicleEntry entry,
        string actorId,
        long asOfTick,
        KnownThrough? through)
    {
        if (entry.Tick > asOfTick) return null;

        List<string> visibleEv = [];
        bool anyWitnessedEv = false;
        bool anyHearsayEv = false;
        foreach (string evId in entry.EvidenceIds!)
        {
            string? basis = through?.Evidence(actorId, evId, asOfTick);
            if (basis == null) continue;
            visibleEv.Add(evId);
            if (basis == "witnessed") anyWitnessedEv = true;
            else if (basis == "hearsay") anyHearsayEv = true;
        }

        if (Array.BinarySearch(entry.Witnesses!, actorId, StringComparer.Ordinal) >= 0)
            return ("witnessed", visibleEv.ToArray());

        string? directEntryBasis = through?.Evidence(actorId, entry.EntryId, asOfTick);
        if (anyWitnessedEv || directEntryBasis == "witnessed")
            return ("witnessed", visibleEv.ToArray());
        if (anyHearsayEv || directEntryBasis == "hearsay" || through?.Heard?.Invoke(entry.EntryId, asOfTick) == true)
            return ("hearsay", visibleEv.ToArray());
        if (entry.Visibility == "public")
            return ("public", visibleEv.ToArray());
        return null;
    }

    private ChronicleNodeView ToWorldNode(ChronicleEntry entry, int? depth) =>
        new(
            entry.EntryId,
            entry.Tick,
            entry.Kind,
            entry.Salience,
            entry.Summary,
            entry.Site,
            [.. entry.Actors!],
            [.. entry.CauseIds!],
            [.. entry.EvidenceIds!],
            "world",
            depth,
            [.. entry.Witnesses!],
            entry.Visibility);

    private ChronicleNodeView ToActorNode(
        ChronicleEntry entry,
        string actorId,
        long asOfTick,
        string basis,
        string[] visibleEvidence,
        int? depth,
        KnownThrough? through)
    {
        List<string> visibleCauses = [];
        foreach (string causeId in entry.CauseIds!)
            if (byId.TryGetValue(causeId, out var parent) &&
                ResolveVisibility(parent, actorId, asOfTick, through) != null)
                visibleCauses.Add(causeId);

        return new(
            entry.EntryId,
            entry.Tick,
            entry.Kind,
            entry.Salience,
            entry.Summary,
            entry.Site,
            [.. entry.Actors!],
            visibleCauses.ToArray(),
            visibleEvidence,
            basis,
            depth,
            null,
            null);
    }

    private static long ValidateView(string view, string? actorId, long? asOfTick, long now)
    {
        if (view is not ("world" or "actor"))
            throw new ArgumentException("Select view 'world' or 'actor'.");
        if (asOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        if (view == "world")
        {
            if (actorId != null)
                throw new ArgumentException("Omit actorId when querying the world view.");
        }
        else
        {
            ModuleCatalog.CheckId(actorId, "actorId");
        }
        return asOfTick ?? now;
    }

    // A speaker's private inspector view can contain hearsay. It cannot authorize redisclosure.
    // Admit explicit witnesses or public entries only, checking every hop before expansion.
    internal Retrieved[] RecallEpisode(ContextQuery query)
    {
        var result = new List<Retrieved>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Id, string? Child, int Depth)>();
        queue.Enqueue((query.EpisodeId!, null, 0));
        int remainingEdges = 128;
        while (result.Count < 32 && queue.TryDequeue(out var next))
        {
            if (!seen.Add(next.Id) || !byId.TryGetValue(next.Id, out var entry) || entry.Tick > query.AsOfTick)
                continue;
            bool Saw(string id) => Array.BinarySearch(entry.Witnesses!, id, StringComparer.Ordinal) >= 0;
            if (entry.Visibility != "public" && (!Saw(query.ActorId) || query.ListenerId == null ||
                !Saw(query.ListenerId) || query.AdditionalListeners?.All(Saw) == false)) continue;

            var item = new Evidence(entry.EntryId, "event", Saw(query.ActorId) ? "witnessed" : "canon",
                "chronicle", entry.Tick, entry.Summary, entry.Site, entry.Kind)
                { ChronicleId = entry.EntryId, CauseOf = next.Child };
            result.Add(new(item, 0, null) { Via = next.Child == null ? null : new("event", next.Child) });
            if (next.Depth == 8) continue;
            foreach (var cause in entry.CauseIds!)
            {
                if (remainingEdges == 0) break;
                remainingEdges--;
                queue.Enqueue((cause, next.Id, next.Depth + 1));
            }
        }
        return result.ToArray();
    }

    public ChronicleExplanation Explain(
        ChronicleExplainQuery query,
        long now,
        KnownThrough? through)
    {
        ArgumentNullException.ThrowIfNull(query);
        ModuleCatalog.CheckId(query.EntryId, "entryId");
        long asOf = ValidateView(query.View, query.ActorId, query.AsOfTick, now);
        if (query.MaxDepth is < 0 or > 64)
            throw new ArgumentException("Supply maxDepth between 0 and 64.");

        if (!byId.TryGetValue(query.EntryId, out var root) || root.Tick > asOf)
            return new(false, query.View, query.EntryId, [], []);

        bool actorMode = query.View == "actor";
        string actorId = query.ActorId ?? "";
        (string Basis, string[] VisibleEvidence)? rootVis = null;
        if (actorMode)
        {
            rootVis = ResolveVisibility(root, actorId, asOf, through);
            if (rootVis == null)
                return new(false, "actor", query.EntryId, [], []);
        }

        List<(int Depth, ChronicleNodeView Node)> foundNodes = [];
        List<ChronicleEdge> edges = [];
        HashSet<string> visited = new(StringComparer.Ordinal) { root.EntryId };
        Queue<(ChronicleEntry Entry, int Depth, (string Basis, string[] VisibleEvidence)? Vis)> queue = new();
        queue.Enqueue((root, 0, rootVis));

        while (queue.Count > 0)
        {
            var (cur, depth, vis) = queue.Dequeue();
            var node = actorMode
                ? ToActorNode(cur, actorId, asOf, vis!.Value.Basis, vis.Value.VisibleEvidence, depth, through)
                : ToWorldNode(cur, depth);
            foundNodes.Add((depth, node));

            if (depth >= query.MaxDepth) continue;

            foreach (string causeId in cur.CauseIds!)
            {
                if (!byId.TryGetValue(causeId, out var parent) || parent.Tick > asOf) continue;
                (string Basis, string[] VisibleEvidence)? parentVis = null;
                if (actorMode)
                {
                    parentVis = ResolveVisibility(parent, actorId, asOf, through);
                    if (parentVis == null) continue;
                }
                edges.Add(new(causeId, cur.EntryId));
                if (visited.Add(causeId))
                    queue.Enqueue((parent, depth + 1, parentVis));
            }
        }

        var orderedNodes = foundNodes
            .OrderBy(x => x.Depth)
            .ThenBy(x => x.Node.Tick)
            .ThenBy(x => x.Node.EntryId, StringComparer.Ordinal)
            .Select(x => x.Node)
            .ToArray();
        var orderedEdges = edges
            .OrderBy(e => e.CauseId, StringComparer.Ordinal)
            .ThenBy(e => e.EffectId, StringComparer.Ordinal)
            .ToArray();

        return new(true, query.View, root.EntryId, orderedNodes, orderedEdges);
    }

    public ChronicleStatusView Query(
        ChronicleQuery query,
        long now,
        KnownThrough? through)
    {
        ArgumentNullException.ThrowIfNull(query);
        long asOf = ValidateView(query.View, query.ActorId, query.AsOfTick, now);
        if (query.Limit is < 1 or > 256)
            throw new ArgumentException("Supply limit between 1 and 256.");
        if (query.MinSalience is < 1 or > 100)
            throw new ArgumentException("Supply minSalience between 1 and 100.");
        if (query.SinceTick is < 0 or > MaxTick || query.UntilTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply nonnegative tick bounds.");
        if (query.SinceTick != null && query.UntilTick != null && query.SinceTick > query.UntilTick)
            throw new ArgumentException("sinceTick cannot exceed untilTick.");
        if (query.Site != null) ModuleCatalog.CheckId(query.Site, "site");
        if (query.Kind != null) ModuleCatalog.CheckId(query.Kind, "kind");
        if (query.InvolvingActor != null) ModuleCatalog.CheckId(query.InvolvingActor, "involvingActor");

        bool actorMode = query.View == "actor";
        string actorId = query.ActorId ?? "";
        List<(ChronicleEntry Entry, (string Basis, string[] VisibleEvidence)? Vis)> matched = [];

        foreach (var entry in ordered)
        {
            if (entry.Tick > asOf) continue;
            if (query.SinceTick != null && entry.Tick < query.SinceTick) continue;
            if (query.UntilTick != null && entry.Tick > query.UntilTick) continue;
            if (query.MinSalience != null && entry.Salience < query.MinSalience) continue;
            if (query.Site != null && entry.Site != query.Site) continue;
            if (query.Kind != null && entry.Kind != query.Kind) continue;
            if (query.InvolvingActor != null &&
                Array.BinarySearch(entry.Actors!, query.InvolvingActor, StringComparer.Ordinal) < 0) continue;

            var vis = actorMode ? ResolveVisibility(entry, actorId, asOf, through) : null;
            if (actorMode && vis == null) continue;
            matched.Add((entry, vis));
        }

        // Only the latest ones are shown, so only those are worked out in full.
        var latest = matched.OrderBy(m => m.Entry.Tick).ThenBy(m => m.Entry.EntryId, StringComparer.Ordinal).Skip(matched.Count - query.Limit)
            .Select(m => m.Vis is { } vis
                ? ToActorNode(m.Entry, actorId, asOf, vis.Basis, vis.VisibleEvidence, null, through)
                : ToWorldNode(m.Entry, null)).ToArray();
        return new(query.View, matched.Count, latest);
    }

    public ChronicleImage Capture() => new(ordered.ToArray()) { Community = Community.Capture() };

    public ChronicleImage CaptureCompacted(int? retainCommunityFacts) =>
        new(ordered.ToArray()) { Community = Community.CaptureCompacted(retainCommunityFacts) };

    public static ChronicleBook Restore(ChronicleImage image)
    {
        if (image?.Entries == null)
            throw new InvalidDataException("Missing chronicle checkpoint entries.");
        var book = new ChronicleBook();
        try
        {
            foreach (var raw in image.Entries)
            {
                var normalized = ValidateAndNormalize(raw);
                if (!book.byId.TryAdd(normalized.EntryId, normalized))
                    throw new InvalidDataException($"Duplicate chronicle entry '{normalized.EntryId}'.");
                book.ordered.Add(normalized);
                if (normalized.Tick > book.lastTick) book.lastTick = normalized.Tick;
            }
            foreach (var entry in book.ordered)
            {
                foreach (string causeId in entry.CauseIds!)
                {
                    if (causeId == entry.EntryId)
                        throw new InvalidDataException("Chronicle self-cycle in checkpoint.");
                    if (!book.byId.TryGetValue(causeId, out var parent))
                        throw new InvalidDataException($"Missing causal parent '{causeId}' in chronicle checkpoint.");
                    if (parent.Tick > entry.Tick)
                        throw new InvalidDataException("Chronicle causal parent tick exceeds child tick in checkpoint.");
                }
            }
            // Iterative 3-color DFS across reversed causal links catches same-tick or out-of-order cycles without stack recursion.
            var state = new Dictionary<string, int>(StringComparer.Ordinal);
            var stack = new Stack<(string Id, int CauseIndex)>();
            foreach (var entry in book.ordered)
            {
                if (state.GetValueOrDefault(entry.EntryId) != 0) continue;
                state[entry.EntryId] = 1;
                stack.Push((entry.EntryId, 0));
                while (stack.Count > 0)
                {
                    var (curId, idx) = stack.Pop();
                    var causes = book.byId[curId].CauseIds!;
                    if (idx < causes.Length)
                    {
                        stack.Push((curId, idx + 1));
                        string causeId = causes[idx];
                        int cState = state.GetValueOrDefault(causeId);
                        if (cState == 1)
                            throw new InvalidDataException("Causal cycle detected in chronicle checkpoint.");
                        if (cState == 0)
                        {
                            state[causeId] = 1;
                            stack.Push((causeId, 0));
                        }
                    }
                    else
                    {
                        state[curId] = 2;
                    }
                }
            }
            if (image.Community != null)
                book.Community.RestoreFrom(image.Community);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid chronicle checkpoint data.", ex);
        }
        return book;
    }
}
