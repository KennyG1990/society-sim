using System.Globalization;

namespace SocietySim.Hosting;

/// <summary>Opt-in world policy controlling weighted memory retention, closed-form age fade, and folded routine summaries.</summary>
public sealed record MemoryPolicy(
    long Revision,
    int RetainWeighty = 0,
    int FadePerWindow = 0,
    long FadeWindowTicks = 0,
    int LifetimeFloorWeight = 1001,
    int MaxRoutineSummaries = 64)
{
    /// <summary>Whatever changes somebody's mood also gives weight to the observation behind it, for that person only.</summary>
    public bool? DeriveFromAffect { get; init; }
}

/// <summary>Aggregated summary of observations folded during br2 compaction for one actor and (Kind, Site, Subject) key.</summary>
public sealed record RoutineMemorySummary(
    long Count,
    long FirstTick,
    long LastTick,
    string LatestText,
    string? Kind = null,
    string? Site = null,
    string? Subject = null);

internal sealed record ActorRoutineSummariesImage(string ActorId, RoutineMemorySummary[] Summaries);

internal sealed partial class PersonalMemory
{
    internal const int MaxRetainWeighty = 256;
    internal const int MaxRoutineSummaryCap = 256;
    internal const int MaxWeight = 1000;
    private const long MaxFadeWindowTicks = 1_000_000L;

    private readonly record struct SummaryKey(string? Kind, string? Site, string? Subject);

    private MemoryPolicy? memoryPolicy;
    private readonly Dictionary<string, Dictionary<SummaryKey, RoutineMemorySummary>> routineSummaries = new(StringComparer.Ordinal);

    internal bool HasMemoryPolicy => memoryPolicy != null;

    internal bool SetMemoryPolicy(MemoryPolicy rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule == memoryPolicy) return false;
        CheckPolicy(rule, invalidData: false);
        if (rule.Revision - 1 != (memoryPolicy?.Revision ?? 0))
            throw new ArgumentException("Expected next memory policy revision.");
        memoryPolicy = rule;
        if (rule.DeriveFromAffect != true) felt.Clear();
        if (rule.MaxRoutineSummaries == 0)
        {
            routineSummaries.Clear();
            return true;
        }
        foreach (var dict in routineSummaries.Values)
            TrimSummaries(dict, rule.MaxRoutineSummaries);
        return true;
    }

    /// <param name="actor">Whose memory it is. Without one, only the weight from the host counts.</param>
    internal int EffectiveWeight(Observation o, long nowTick, string? actor = null)
    {
        int baseW = o.Weight ?? 0;
        if (actor != null) baseW = Math.Max(baseW, FeltWeightOf(actor, o.EventId, nowTick));
        if (memoryPolicy == null || baseW <= 0 || baseW >= memoryPolicy.LifetimeFloorWeight ||
            memoryPolicy.FadePerWindow == 0 || memoryPolicy.FadeWindowTicks == 0)
            return baseW;
        long age = nowTick > o.Tick ? nowTick - o.Tick : 0L;
        long windows = age / memoryPolicy.FadeWindowTicks;
        long loss = windows >= MaxWeight ? MaxWeight : Math.Min((long)MaxWeight, windows * memoryPolicy.FadePerWindow);
        return (int)Math.Max(0L, baseW - loss);
    }

    public RoutineMemorySummary[] RecallSummaries(string actor, int limit = 32, string? subject = null, string? kind = null, long? asOfTick = null)
    {
        ModuleCatalog.CheckId(actor, nameof(actor));
        if (limit is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(limit));
        if (subject != null) ModuleCatalog.CheckId(subject, nameof(subject));
        if (kind != null) ModuleCatalog.CheckId(kind, nameof(kind));
        if (asOfTick is < 0) throw new ArgumentException("Supply a nonnegative asOfTick.");
        if (!actors.ContainsKey(actor)) throw new ArgumentException("Unknown actor.");
        if (!routineSummaries.TryGetValue(actor, out var dict) || dict.Count == 0) return [];

        var list = new List<RoutineMemorySummary>(dict.Count);
        foreach (var s in dict.Values)
        {
            if (asOfTick != null && s.LastTick > asOfTick.Value) continue;
            if ((subject == null || s.Subject == subject) && (kind == null || s.Kind == kind))
                list.Add(s);
        }
        list.Sort(static (a, b) =>
        {
            int c = b.LastTick.CompareTo(a.LastTick);
            if (c != 0) return c;
            c = b.Count.CompareTo(a.Count);
            return c != 0 ? c : CompareKeys(new(a.Kind, a.Site, a.Subject), new(b.Kind, b.Site, b.Subject));
        });
        if (list.Count > limit) list.RemoveRange(limit, list.Count - limit);
        return [.. list];
    }

    private MemoryImage CaptureCompactedWithPolicy(CompactionPolicy policy, HashSet<string>? protectedIds, long nowTick)
    {
        var p = memoryPolicy!;
        bool[] keep = new bool[ordered.Count];
        Dictionary<string, int> recentKept = new(StringComparer.Ordinal);
        Dictionary<string, int> weightyKept = new(StringComparer.Ordinal);
        int witnesslessRecent = 0;
        int witnesslessWeighty = 0;

        // Pass 0: cited observations always stay without consuming recent or weighty slots.
        if (protectedIds is { Count: > 0 })
        {
            for (int i = 0; i < ordered.Count; i++)
                if (protectedIds.Contains(ordered[i].EventId))
                    keep[i] = true;
        }
        bool[] cited = [.. keep];

        // Pass 1: newest retainObservations uncited memories per witness stay protected as in v6.
        for (int i = ordered.Count - 1; i >= 0; i--)
        {
            var o = ordered[i];
            if (keep[i] || keptFor.ContainsKey(o.EventId)) continue;
            bool need = o.Witnesses.Length == 0
                ? witnesslessRecent < policy.RetainObservations
                : o.Witnesses.Any(w => recentKept.GetValueOrDefault(w) < policy.RetainObservations);
            if (!need) continue;
            keep[i] = true;
            if (o.Witnesses.Length == 0) witnesslessRecent++;
            else foreach (string w in o.Witnesses) recentKept[w] = recentKept.GetValueOrDefault(w) + 1;
        }
        bool[] stay = [.. keep];

        // Pass 2: retainWeighty heaviest positively-weighted remaining observations per witness stay.
        if (p.RetainWeighty > 0)
        {
            foreach (int i in Heaviest(Enumerable.Range(0, ordered.Count).Where(i => !keep[i] && !keptFor.ContainsKey(ordered[i].EventId)), o => EffectiveWeight(o, nowTick)))
            {
                var o = ordered[i];
                bool need = o.Witnesses.Length == 0
                    ? witnesslessWeighty < p.RetainWeighty
                    : o.Witnesses.Any(w => weightyKept.GetValueOrDefault(w) < p.RetainWeighty);
                if (!need) continue;
                keep[i] = true;
                if (o.Witnesses.Length == 0) witnesslessWeighty++;
                else foreach (string w in o.Witnesses) weightyKept[w] = weightyKept.GetValueOrDefault(w) + 1;
            }
        }
        // Pass 3: so do the heaviest by the measure of whoever was moved by something, but only for that person. What stayed that way before can also be among their newest.
        var byOne = KeptByOne(cited, stay, policy.RetainObservations, p.RetainWeighty, nowTick);

        Dictionary<string, Dictionary<SummaryKey, RoutineMemorySummary>>? nextSummaries = null;
        if (p.MaxRoutineSummaries > 0)
        {
            nextSummaries = new(StringComparer.Ordinal);
            foreach (var (actor, src) in routineSummaries)
                if (src.Count > 0)
                    nextSummaries[actor] = new(src);
        }

        List<Observation> retained = new(ordered.Count);
        Dictionary<string, string> nextHashes = new(foldedHashes, StringComparer.Ordinal);
        List<string> own = [];
        Dictionary<string, string[]> nextKeptFor = new(StringComparer.Ordinal);
        long nextThrough = foldedThroughTick;
        for (int i = 0; i < ordered.Count; i++)
        {
            var o = ordered[i];
            bool isOwn = ownOutcomes.Contains(o.EventId);
            var who = Rememberers(o);
            var stays = keep[i] ? who : byOne.TryGetValue(i, out var few) ? [.. who.Where(few.Contains)] : [];
            if (keep[i] || stays.Length > 0)
            {
                retained.Add(o);
                if (isOwn) own.Add(o.EventId);
                if (!keep[i] || keptFor.ContainsKey(o.EventId)) nextKeptFor.Add(o.EventId, stays);
            }
            else
            {
                if (!isOwn) nextHashes[o.EventId] = Fingerprint(o);
                nextThrough = Math.Max(nextThrough, o.Tick);
            }
            if (nextSummaries == null || stays.Length == who.Length) continue;

            var key = new SummaryKey(o.Kind, o.Site, o.Subject);
            foreach (string w in who)
            {
                if (Array.BinarySearch(stays, w, StringComparer.Ordinal) >= 0) continue;
                if (!nextSummaries.TryGetValue(w, out var dict))
                    nextSummaries[w] = dict = [];
                if (dict.TryGetValue(key, out var cur))
                {
                    dict[key] = cur with
                    {
                        Count = cur.Count >= int.MaxValue ? int.MaxValue : cur.Count + 1,
                        FirstTick = Math.Min(cur.FirstTick, o.Tick),
                        LastTick = Math.Max(cur.LastTick, o.Tick),
                        LatestText = o.Tick >= cur.LastTick ? o.Text : cur.LatestText
                    };
                }
                else
                {
                    dict[key] = new(1, o.Tick, o.Tick, o.Text, o.Kind, o.Site, o.Subject);
                }
            }
        }

        ActorRoutineSummariesImage[]? exportedSummaries = null;
        if (nextSummaries is { Count: > 0 })
        {
            foreach (var dict in nextSummaries.Values)
                TrimSummaries(dict, p.MaxRoutineSummaries);
            exportedSummaries = ExportSummaries(nextSummaries);
        }

        int nextCount = (int)Math.Min(int.MaxValue, (long)foldedCount + ordered.Count - retained.Count);
        var stillThere = retained.Select(o => o.EventId).ToHashSet(StringComparer.Ordinal);
        return new(actors.Keys.Order(StringComparer.Ordinal).ToArray(), retained.ToArray(), knowledge.Capture())
        {
            Compacted = nextCount > 0 ? new(nextCount, nextThrough, nextHashes) : null,
            OwnOutcomes = own.Count > 0 ? [.. own] : null,
            Policy = p,
            RoutineSummaries = exportedSummaries,
            KeptFor = CaptureKeptFor(nextKeptFor),
            Felt = CaptureFelt((actor, id) => stillThere.Contains(id) && (!nextKeptFor.TryGetValue(id, out var left) || left.Contains(actor, StringComparer.Ordinal)))
        };
    }

    private ActorRoutineSummariesImage[]? CaptureRoutineSummaries() =>
        routineSummaries.Count == 0 ? null : ExportSummaries(routineSummaries);

    private static ActorRoutineSummariesImage[]? ExportSummaries(
        Dictionary<string, Dictionary<SummaryKey, RoutineMemorySummary>> source)
    {
        var actorsSorted = new List<ActorRoutineSummariesImage>(source.Count);
        foreach (string actor in source.Keys.Order(StringComparer.Ordinal))
        {
            var dict = source[actor];
            if (dict.Count == 0) continue;
            var entries = dict
                .OrderBy(static kv => kv.Key, Comparer<SummaryKey>.Create(CompareKeys))
                .Select(static kv => kv.Value)
                .ToArray();
            actorsSorted.Add(new(actor, entries));
        }
        return actorsSorted.Count == 0 ? null : [.. actorsSorted];
    }

    private static void RestoreRetention(MemoryImage image, PersonalMemory book)
    {
        if (image.Policy != null)
        {
            CheckPolicy(image.Policy, invalidData: true);
            book.memoryPolicy = image.Policy;
        }
        RestoreFelt(image, book);
        if (image.RoutineSummaries == null) return;
        if (book.memoryPolicy == null || book.memoryPolicy.MaxRoutineSummaries == 0 ||
            image.Compacted == null && image.KeptFor == null || image.RoutineSummaries.Length == 0)
            throw new InvalidDataException("Invalid routine memory summaries in checkpoint.");
        // Something that only others still remember is in the summaries of whoever has lost it, too.
        Dictionary<string, (long Count, long Tick)> lost = new(StringComparer.Ordinal);
        foreach (var (id, who) in book.keptFor)
        {
            var o = book.events[id];
            foreach (string w in o.Witnesses.Except(who, StringComparer.Ordinal))
            {
                var (count, tick) = lost.GetValueOrDefault(w);
                lost[w] = (count + 1, Math.Max(tick, o.Tick));
            }
        }

        string? prevActor = null;
        foreach (var group in image.RoutineSummaries)
        {
            if (group == null || !ModuleCatalog.ValidId(group.ActorId) || !book.Registered(group.ActorId))
                throw new InvalidDataException("Invalid routine summary actor in checkpoint.");
            if (prevActor != null && StringComparer.Ordinal.Compare(prevActor, group.ActorId) >= 0)
                throw new InvalidDataException("Unsorted or duplicate actor routine summaries in checkpoint.");
            prevActor = group.ActorId;

            if (group.Summaries is not { Length: > 0 } items || items.Length > book.memoryPolicy.MaxRoutineSummaries)
                throw new InvalidDataException("Invalid routine summary bucket count in checkpoint.");

            var dict = new Dictionary<SummaryKey, RoutineMemorySummary>(items.Length);
            var (lostCount, lostTick) = lost.GetValueOrDefault(group.ActorId);
            long most = (image.Compacted?.FoldedCount ?? 0) + lostCount, through = Math.Max(image.Compacted?.FoldedThroughTick ?? 0, lostTick);
            SummaryKey? prevKey = null;
            long actorTotal = 0;
            foreach (var s in items)
            {
                if (s == null ||
                    (s.Kind != null && !ModuleCatalog.ValidId(s.Kind)) ||
                    (s.Site != null && !ModuleCatalog.ValidId(s.Site)) ||
                    (s.Subject != null && !ModuleCatalog.ValidId(s.Subject)) ||
                    s.Count < 1 || s.Count > most ||
                    s.FirstTick < 0 || s.LastTick < s.FirstTick || s.LastTick > through || s.Count == 1 && s.FirstTick != s.LastTick ||
                    string.IsNullOrWhiteSpace(s.LatestText) || s.LatestText.Length > 4096)
                    throw new InvalidDataException("Invalid routine memory summary entry in checkpoint.");
                var key = new SummaryKey(s.Kind, s.Site, s.Subject);
                if (prevKey != null && CompareKeys(prevKey.Value, key) >= 0)
                    throw new InvalidDataException("Unsorted or duplicate routine summary key in checkpoint.");
                prevKey = key;
                actorTotal += s.Count;
                dict.Add(key, s);
            }
            if (image.Compacted?.FoldedCount != int.MaxValue && actorTotal > most)
                throw new InvalidDataException("Invalid routine summary count sum in checkpoint.");
            book.routineSummaries.Add(group.ActorId, dict);
        }
    }

    private static void CheckPolicy(MemoryPolicy p, bool invalidData)
    {
        bool ok = p.Revision > 0 &&
            p.RetainWeighty is >= 0 and <= MaxRetainWeighty &&
            p.FadePerWindow is >= 0 and <= MaxWeight &&
            p.FadeWindowTicks is >= 0 and <= MaxFadeWindowTicks &&
            !(p.FadePerWindow > 0 && p.FadeWindowTicks == 0) &&
            p.LifetimeFloorWeight is >= 1 and <= MaxWeight + 1 &&
            p.MaxRoutineSummaries is >= 0 and <= MaxRoutineSummaryCap;
        if (ok) return;
        throw invalidData
            ? new InvalidDataException("Invalid memory retention policy in checkpoint.")
            : new ArgumentException("Invalid memory retention policy.");
    }

    private static void TrimSummaries(Dictionary<SummaryKey, RoutineMemorySummary> dict, int maxCount)
    {
        if (maxCount <= 0)
        {
            dict.Clear();
            return;
        }
        int drop = dict.Count - maxCount;
        if (drop <= 0) return;
        var entries = new List<(SummaryKey Key, RoutineMemorySummary Value)>(dict.Count);
        foreach (var (key, val) in dict)
            entries.Add((key, val));
        entries.Sort(static (a, b) => CompareVictim(a.Value, a.Key, b.Value, b.Key));
        for (int i = 0; i < drop; i++)
            dict.Remove(entries[i].Key);
    }

    private static int CompareVictim(RoutineMemorySummary a, SummaryKey ak, RoutineMemorySummary b, SummaryKey bk)
    {
        int c = a.LastTick.CompareTo(b.LastTick);
        if (c != 0) return c;
        c = a.Count.CompareTo(b.Count);
        return c != 0 ? c : CompareKeys(ak, bk);
    }

    private static int CompareKeys(SummaryKey a, SummaryKey b)
    {
        int c = CompareNullableOrdinal(a.Kind, b.Kind);
        if (c != 0) return c;
        c = CompareNullableOrdinal(a.Site, b.Site);
        return c != 0 ? c : CompareNullableOrdinal(a.Subject, b.Subject);
    }

    private static int CompareNullableOrdinal(string? a, string? b)
    {
        if (a == null) return b == null ? 0 : -1;
        return b == null ? 1 : StringComparer.Ordinal.Compare(a, b);
    }

    private Recollection[] SortRecallByWeight(string actor, List<Recollection> items, long refTick, int limit)
    {
        if (items.Count == 0) return [];
        var scored = new List<(Recollection Memory, int Weight)>(items.Count);
        bool includeEffective = memoryPolicy != null;
        foreach (var item in items)
        {
            var obs = events[item.EventId];
            int ew = EffectiveWeight(obs, refTick, actor);
            var view = includeEffective ? item with { EffectiveWeight = ew } : item;
            scored.Add((view, ew));
        }
        scored.Sort(static (a, b) =>
        {
            int c = b.Weight.CompareTo(a.Weight);
            if (c != 0) return c;
            c = b.Memory.Tick.CompareTo(a.Memory.Tick);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.Memory.EventId, b.Memory.EventId);
        });
        int take = Math.Min(limit, scored.Count);
        var result = new Recollection[take];
        for (int i = 0; i < take; i++) result[i] = scored[i].Memory;
        return result;
    }

    private Recollection AttachEffectiveWeight(string actor, Recollection item, long refTick) =>
        memoryPolicy == null ? item : item with { EffectiveWeight = EffectiveWeight(events[item.EventId], refTick, actor) };
}
