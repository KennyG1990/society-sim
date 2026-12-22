namespace SocietySim.Hosting;

/// <summary>The event IDs of one history, oldest tick first, so a full history can drop its oldest event.</summary>
internal sealed class EventAges
{
    // Events of one tick go by ID, not by arrival, so a reopened save drops the same ones.
    private static readonly IComparer<(long Tick, string EventId)> OldestFirst =
        Comparer<(long Tick, string EventId)>.Create(static (a, b) =>
            a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : string.CompareOrdinal(a.EventId, b.EventId));

    private readonly PriorityQueue<string, (long Tick, string EventId)> queue = new(OldestFirst);

    internal void Add(string eventId, long tick) => queue.Enqueue(eventId, (tick, eventId));

    internal bool AnyBefore(long tick) => queue.TryPeek(out _, out var oldest) && oldest.Tick < tick;

    internal string TakeOldest() => queue.Dequeue();
}
