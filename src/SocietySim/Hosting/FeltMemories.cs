namespace SocietySim.Hosting;

/// <summary>How much a mood event adds to the weight of what it refers to, for the person who feels it.</summary>
internal sealed record FeltWeight(string EventId, long Tick, int Weight);
internal sealed record ActorFeltWeightsImage(string ActorId, FeltWeight[] Weights);

/// <summary>An observation that's only still here because it moved these witnesses. For anybody else it's gone.</summary>
internal sealed record KeptForImage(string EventId, string[] Actors);

/// <summary>What moved somebody stays with them for longer (#442). It's theirs alone: another witness must not notice.</summary>
internal sealed partial class PersonalMemory
{
    private const int WeightPerChange = 10;

    private readonly Dictionary<string, Dictionary<string, List<FeltWeight>>> felt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> keptFor = new(StringComparer.Ordinal);

    // Whoever still remembers it.
    private string[] Rememberers(Observation o) => keptFor.TryGetValue(o.EventId, out var few) ? few : o.Witnesses;
    private bool Remembers(Observation o, string actor) => Array.BinarySearch(Rememberers(o), actor, StringComparer.Ordinal) >= 0;

    /// <param name="change">All the points of the event, whatever their direction, even those that a limit takes away.</param>
    internal void Feel(string actor, string eventId, long tick, int change)
    {
        if (memoryPolicy?.DeriveFromAffect != true || change <= 0 || !events.TryGetValue(eventId, out var o) || !Remembers(o, actor)) return;
        if (!felt.TryGetValue(actor, out var mine)) felt.Add(actor, mine = new(StringComparer.Ordinal));
        if (!mine.TryGetValue(eventId, out var parts)) mine.Add(eventId, parts = []);
        int room = MaxWeight - parts.Sum(p => p.Weight);
        int more = (int)Math.Min(room, (long)change * WeightPerChange);
        if (more <= 0) return;
        if (parts.Count > 0 && parts[^1].Tick == tick) parts[^1] = parts[^1] with { Weight = parts[^1].Weight + more };
        else parts.Add(new(eventId, tick, more));
    }

    private int FeltWeightOf(string actor, string eventId, long asOfTick)
    {
        if (!felt.TryGetValue(actor, out var mine) || !mine.TryGetValue(eventId, out var parts)) return 0;
        int sum = 0;
        foreach (var p in parts)
            if (p.Tick <= asOfTick) sum += p.Weight;
        return sum;
    }

    /// <summary>
    /// What somebody keeps although it would be gone otherwise: for its weight, or because it's still among their newest since it was kept for its weight before.
    /// Everything else goes on as if nobody had been moved, so nobody can tell from their own memories what moved somebody else.
    /// </summary>
    private Dictionary<int, HashSet<string>> KeptByOne(bool[] cited, bool[] stay, int newest, int most, long nowTick)
    {
        var kept = new Dictionary<int, HashSet<string>>();
        void Keep(int i, string who)
        {
            if (!kept.TryGetValue(i, out var few)) kept.Add(i, few = new(StringComparer.Ordinal));
            few.Add(who);
        }
        if (keptFor.Count > 0)
        {
            Dictionary<string, int> recent = new(StringComparer.Ordinal);
            for (int i = ordered.Count - 1; i >= 0; i--)
            {
                if (cited[i]) continue;
                bool few = keptFor.ContainsKey(ordered[i].EventId);
                foreach (string who in Rememberers(ordered[i]))
                {
                    int before = recent.GetValueOrDefault(who);
                    if (before >= newest) continue;
                    recent[who] = before + 1;
                    if (few) Keep(i, who);
                }
            }
        }
        // Whoever has kept something this way weighs it like everybody whom something moved, even if it no longer moves them.
        string[] people = most == 0 ? [] : [.. felt.Keys.Union(keptFor.Values.SelectMany(few => few))];
        if (people.Length == 0) return kept;
        var index = new Dictionary<string, int>(ordered.Count, StringComparer.Ordinal);
        for (int i = 0; i < ordered.Count; i++)
            if (!stay[i]) index.Add(ordered[i].EventId, i);
        foreach (string who in people)
        {
            var left = actors[who].Where(m => index.ContainsKey(m.EventId)).Select(m => index[m.EventId]).Where(i => !kept.TryGetValue(i, out var few) || !few.Contains(who));
            foreach (int i in Heaviest(left, o => EffectiveWeight(o, nowTick, who)).Take(most)) Keep(i, who);
        }
        return kept;
    }

    private List<int> Heaviest(IEnumerable<int> from, Func<Observation, int> weight)
    {
        var list = new List<(int Index, int Weight)>();
        foreach (int i in from)
            if (weight(ordered[i]) is > 0 and var w) list.Add((i, w));
        list.Sort((a, b) =>
        {
            int c = b.Weight.CompareTo(a.Weight);
            if (c != 0) return c;
            var (oa, ob) = (ordered[a.Index], ordered[b.Index]);
            c = ob.Tick.CompareTo(oa.Tick);
            return c != 0 ? c : StringComparer.Ordinal.Compare(oa.EventId, ob.EventId);
        });
        return [.. list.Select(x => x.Index)];
    }

    private ActorFeltWeightsImage[]? CaptureFelt(Func<string, string, bool>? remembers = null)
    {
        var saved = felt.OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => new ActorFeltWeightsImage(a.Key, [.. a.Value.Where(e => remembers == null || remembers(a.Key, e.Key))
                .OrderBy(e => e.Key, StringComparer.Ordinal).SelectMany(e => e.Value)]))
            .Where(a => a.Weights.Length > 0).ToArray();
        return saved.Length == 0 ? null : saved;
    }

    private static KeptForImage[]? CaptureKeptFor(IEnumerable<KeyValuePair<string, string[]>> kept)
    {
        var saved = kept.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => new KeptForImage(k.Key, k.Value)).ToArray();
        return saved.Length == 0 ? null : saved;
    }

    private static void RestoreFelt(MemoryImage image, PersonalMemory book)
    {
        static void Check(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid weights of felt memories in checkpoint.");
        }
        static bool Sorted(IEnumerable<string> ids) => ids.Zip(ids.Skip(1)).All(p => StringComparer.Ordinal.Compare(p.First, p.Second) < 0);

        if (image.KeptFor is { } kept)
        {
            Check(book.memoryPolicy != null && kept.Length > 0 && kept.All(k => k?.EventId != null) && Sorted(kept.Select(k => k.EventId)));
            var lost = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var (id, who) in kept)
            {
                Check(who is { Length: > 0 } && who.All(w => w != null) && Sorted(who) && book.events.TryGetValue(id, out var o) &&
                    who.All(w => Array.BinarySearch(o.Witnesses, w, StringComparer.Ordinal) >= 0));
                foreach (string w in book.events[id].Witnesses.Except(who, StringComparer.Ordinal))
                {
                    if (!lost.TryGetValue(w, out var ids)) lost.Add(w, ids = new(StringComparer.Ordinal));
                    ids.Add(id);
                }
                book.keptFor.Add(id, [.. who]);
            }
            foreach (var (w, ids) in lost) book.actors[w].RemoveAll(m => ids.Contains(m.EventId));
        }
        if (image.Felt is not { } saved) return;
        Check(book.memoryPolicy?.DeriveFromAffect == true && saved.Length > 0 && saved.All(a => a?.ActorId != null) && Sorted(saved.Select(a => a.ActorId)));
        foreach (var (actor, weights) in saved)
        {
            Check(weights is { Length: > 0 });
            var mine = new Dictionary<string, List<FeltWeight>>(StringComparer.Ordinal);
            FeltWeight? last = null;
            foreach (var part in weights)
            {
                Check(part is { EventId: not null, Tick: >= 0, Weight: >= 1 and <= MaxWeight } && book.events.TryGetValue(part.EventId, out var o) && book.Remembers(o, actor));
                int order = last == null ? -1 : StringComparer.Ordinal.Compare(last.EventId, part.EventId);
                Check(order < 0 || order == 0 && last!.Tick < part.Tick);
                string id = part.EventId!;
                if (order != 0) mine.Add(id, []);
                mine[id].Add(part);
                Check(mine[id].Sum(p => p.Weight) <= MaxWeight);
                last = part;
            }
            book.felt.Add(actor, mine);
        }
    }
}
