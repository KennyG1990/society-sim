namespace SocietySim.Hosting;

/// <summary>The IDs of one history, oldest tick first, so a full history can drop its oldest entry.</summary>
internal sealed class EventAges
{
    // Entries of one tick go by ID, not by arrival, so a reopened save drops the same ones.
    private static readonly IComparer<(long Tick, string Id)> OldestFirst =
        Comparer<(long Tick, string Id)>.Create(static (a, b) =>
            a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : string.CompareOrdinal(a.Id, b.Id));

    private readonly PriorityQueue<string, (long Tick, string Id)> queue = new(OldestFirst);

    internal void Add(string id, long tick) => queue.Enqueue(id, (tick, id));

    internal bool AnyBefore(long tick) => queue.TryPeek(out _, out var oldest) && oldest.Tick < tick;

    internal string TakeOldest() => queue.Dequeue();

    internal void Reset(IEnumerable<(string Id, long Tick)> entries)
    {
        queue.Clear();
        queue.EnqueueRange(entries.Select(static e => (e.Id, (e.Tick, e.Id))));
    }
}
