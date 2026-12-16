namespace SocietySim.Hosting;

public sealed record DeltaFeedOptions(int Capacity = 4096, string[]? Categories = null, bool IncludePrivate = false);

public sealed record DeltaFeedStatus(
    bool Active,
    long NextCursor,
    long OldestCursor,
    long LatestCursor,
    int Capacity,
    int Buffered,
    long Dropped,
    string[]? Categories,
    bool IncludePrivate);

public sealed record DeltaQuery(
    long SinceCursor = 0,
    int Limit = 256,
    string[]? Categories = null,
    string? ActorId = null,
    string? SiteId = null,
    long? SinceTick = null);

public sealed record DeltaEntry(
    long Cursor,
    long Tick,
    string Category,
    string Kind,
    string? EventId = null,
    string? ActorId = null,
    string? OtherActorId = null,
    string? SiteId = null,
    string? SubjectId = null,
    string? ReferenceId = null,
    long? Amount = null,
    bool Private = false);

public sealed record DeltaBatch(
    long SinceCursor,
    long NextCursor,
    long OldestAvailableCursor,
    long LatestCursor,
    bool Truncated,
    bool GapDetected,
    long DroppedBeforeCursor,
    DeltaEntry[] Entries);

internal sealed class DeltaFeedBuffer
{
    private const int MinCapacity = 16;
    private const int MaxCapacity = 65_536;
    private const int MaxPollLimit = 4096;

    private static readonly HashSet<string> ValidCategories = new(StringComparer.Ordinal)
    {
        "session", "identity", "lifecycle", "household", "economy", "memory", "social",
        "commerce", "markets", "institutions", "cooperation", "behavior", "deliberation",
        "chronicle", "coalitions", "affect", "skills", "network", "civic", "workday"
    };

    private readonly DeltaEntry[] ring;
    private readonly HashSet<string>? categoryFilter;
    private readonly string[]? normalizedCategories;
    private readonly bool includePrivate;
    private int head;
    private int count;
    private long latestCursor;
    private long dropped;

    private DeltaFeedBuffer(int capacity, string[]? normalizedCategories, bool includePrivate)
    {
        ring = new DeltaEntry[capacity];
        this.normalizedCategories = normalizedCategories;
        categoryFilter = normalizedCategories == null ? null : new HashSet<string>(normalizedCategories, StringComparer.Ordinal);
        this.includePrivate = includePrivate;
    }

    internal static (int Capacity, string[]? Categories, bool IncludePrivate) NormalizeOptions(DeltaFeedOptions? options)
    {
        var opts = options ?? new DeltaFeedOptions();
        if (opts.Capacity is < MinCapacity or > MaxCapacity)
            throw new ArgumentException($"Delta feed capacity must be between {MinCapacity} and {MaxCapacity}.");
        string[]? normalized = NormalizeCategories(opts.Categories, allowEmptyError: true);
        return (opts.Capacity, normalized, opts.IncludePrivate);
    }

    internal static DeltaFeedBuffer Create((int Capacity, string[]? Categories, bool IncludePrivate) normalized) =>
        new(normalized.Capacity, normalized.Categories, normalized.IncludePrivate);

    private static string[]? NormalizeCategories(string[]? raw, bool allowEmptyError)
    {
        if (raw == null) return null;
        if (raw.Length == 0 && allowEmptyError)
            throw new ArgumentException("Supply at least one delta category or omit categories for all.");
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string item in raw)
        {
            if (string.IsNullOrWhiteSpace(item) || !ValidCategories.Contains(item))
                throw new ArgumentException($"Unsupported delta category '{item}'.");
            set.Add(item);
        }
        return set.ToArray();
    }

    internal bool Matches((int Capacity, string[]? Categories, bool IncludePrivate) normalized) =>
        ring.Length == normalized.Capacity &&
        includePrivate == normalized.IncludePrivate &&
        (normalizedCategories == null
            ? normalized.Categories == null
            : normalized.Categories != null && normalizedCategories.SequenceEqual(normalized.Categories));

    internal DeltaFeedStatus Status()
    {
        long oldest = count == 0 ? 0 : ring[head].Cursor;
        return new(true, latestCursor, oldest, latestCursor, ring.Length, count, dropped,
            normalizedCategories?.ToArray(), includePrivate);
    }

    internal void Emit(
        long tick,
        string category,
        string kind,
        string? eventId = null,
        string? actorId = null,
        string? otherActorId = null,
        string? siteId = null,
        string? subjectId = null,
        string? referenceId = null,
        long? amount = null,
        bool isPrivate = false)
    {
        if (isPrivate && !includePrivate) return;
        if (categoryFilter != null && !categoryFilter.Contains(category)) return;

        long cursor = checked(++latestCursor);
        var entry = new DeltaEntry(cursor, tick, category, kind, eventId, actorId, otherActorId,
            siteId, subjectId, referenceId, amount, isPrivate);
        if (count == ring.Length)
        {
            ring[head] = entry;
            head = (head + 1) % ring.Length;
            dropped++;
        }
        else
        {
            int tail = (head + count) % ring.Length;
            ring[tail] = entry;
            count++;
        }
    }

    internal DeltaBatch Poll(DeltaQuery query)
    {
        if (query.SinceCursor < 0)
            throw new ArgumentException("Supply a nonnegative sinceCursor.");
        if (query.Limit is < 1 or > MaxPollLimit)
            throw new ArgumentException($"Supply limit between 1 and {MaxPollLimit}.");
        if (query.SinceTick is < 0)
            throw new ArgumentException("Supply a nonnegative sinceTick.");
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.SiteId != null) ModuleCatalog.CheckId(query.SiteId, "siteId");
        string[]? qCats = NormalizeCategories(query.Categories, allowEmptyError: true);
        HashSet<string>? qCatSet = qCats == null ? null : new HashSet<string>(qCats, StringComparer.Ordinal);

        if (query.SinceCursor > latestCursor)
            throw new ArgumentException("Delta cursor is ahead of the current stream.");

        long oldest = count == 0 ? 0 : ring[head].Cursor;
        bool gapDetected = dropped > 0 && count > 0 && query.SinceCursor < oldest - 1;
        long droppedBeforeCursor = gapDetected ? (oldest - 1) - query.SinceCursor : 0;

        List<DeltaEntry> matches = [];
        bool truncated = false;
        for (int i = 0; i < count; i++)
        {
            var entry = ring[(head + i) % ring.Length];
            if (entry.Cursor <= query.SinceCursor) continue;
            if (qCatSet != null && !qCatSet.Contains(entry.Category)) continue;
            if (query.ActorId != null && entry.ActorId != query.ActorId && entry.OtherActorId != query.ActorId) continue;
            if (query.SiteId != null && entry.SiteId != query.SiteId) continue;
            if (query.SinceTick != null && entry.Tick < query.SinceTick.Value) continue;

            if (matches.Count < query.Limit)
            {
                matches.Add(entry);
            }
            else
            {
                truncated = true;
                break;
            }
        }

        long nextCursor = truncated ? matches[^1].Cursor : Math.Max(query.SinceCursor, latestCursor);
        return new(query.SinceCursor, nextCursor, oldest, latestCursor, truncated, gapDetected,
            droppedBeforeCursor, matches.ToArray());
    }
}

public sealed partial class EngineSession
{
    private DeltaFeedBuffer? deltaFeed;

    public DeltaFeedStatus BeginDeltaFeed(DeltaFeedOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var normalized = DeltaFeedBuffer.NormalizeOptions(options);
        if (deltaFeed != null)
        {
            if (deltaFeed.Matches(normalized)) return deltaFeed.Status();
            throw new InvalidOperationException("End the active delta feed before changing options.");
        }
        deltaFeed = DeltaFeedBuffer.Create(normalized);
        return deltaFeed.Status();
    }

    public DeltaFeedStatus DeltaFeedStatus()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return deltaFeed?.Status() ?? new(false, 0, 0, 0, 0, 0, 0, null, false);
    }

    public bool EndDeltaFeed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (deltaFeed == null) return false;
        deltaFeed = null;
        return true;
    }

    public DeltaBatch PollDeltas(DeltaQuery? query = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (deltaFeed == null)
            throw new InvalidOperationException("Start a delta feed with beginDeltaFeed before polling.");
        return deltaFeed.Poll(query ?? new DeltaQuery());
    }

    internal void EmitDelta(
        long tick,
        string category,
        string kind,
        string? eventId = null,
        string? actorId = null,
        string? otherActorId = null,
        string? siteId = null,
        string? subjectId = null,
        string? referenceId = null,
        long? amount = null,
        bool isPrivate = false)
    {
        if (deltaFeed == null) return;
        deltaFeed.Emit(tick, category, kind, eventId, actorId, otherActorId, siteId, subjectId, referenceId, amount, isPrivate);
    }
}
