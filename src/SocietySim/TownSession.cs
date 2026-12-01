using System.Diagnostics;

namespace Brickward.CombinedLoad;

public readonly record struct SliceResult(bool Complete, int Events, int PublishedTick);

/// <summary>One simulation owner advances the town. A renderer may read the last completed frame at any time.</summary>
public sealed class TownSession
{
    private readonly CitySimulation city;
    private readonly int[]? trackedIds;
    private TownFrame published;
    private int? pendingTick;

    public TownSession(CitySimulation city, IReadOnlyList<int>? residentIds = null)
    {
        this.city = city;
        trackedIds = residentIds?.ToArray();
        published = city.Frame(trackedIds);
    }

    public TownFrame LatestFrame => Volatile.Read(ref published);
    internal bool IsAdvancing => pendingTick.HasValue;

    // A single event is indivisible. maxMilliseconds is a cooperative allowance,
    // while maxEvents is a strict per-call cap. Partial ticks are never published.
    public SliceResult AdvanceSlice(int targetTick, int maxEvents = 32, double maxMilliseconds = 2)
    {
        if (maxEvents < 1 || !double.IsFinite(maxMilliseconds) || maxMilliseconds <= 0 || maxMilliseconds > 1000)
            throw new ArgumentOutOfRangeException(nameof(maxEvents), "Choose positive event and time budgets (at most 1000 ms).");
        if (pendingTick.HasValue && pendingTick.Value != targetTick)
            throw new InvalidOperationException("Finish the current target before requesting a different minute.");
        long deadline = Stopwatch.GetTimestamp() + (long)(maxMilliseconds * Stopwatch.Frequency / 1000);
        bool complete = city.AdvanceEvents(targetTick, maxEvents, deadline, out int count);
        pendingTick = complete ? null : targetTick;
        if (complete) Volatile.Write(ref published, city.Frame(trackedIds));
        return new SliceResult(complete, count, LatestFrame.Tick);
    }
}
