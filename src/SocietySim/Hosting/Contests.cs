namespace SocietySim.Hosting;

public sealed record ContestStake(string From, string To, long Amount = 0, string? LotId = null, int Units = 0);
public sealed record ContestOutcome(string ContestId, long Tick, string Kind, string Site, string[] Participants,
    string[] Winners, string[]? Witnesses = null, ContestStake[]? Stakes = null, string? Notes = null);
public sealed record ContestQuery(string? ContestId = null, string? ActorId = null, string? Kind = null);
public sealed record ContestRecord(ContestOutcome Outcome, long RecordedTick);
public sealed record ContestStanding(string ActorId, string Kind, int Wins, int Losses, int Draws, int Rating);
public sealed record ContestView(ContestRecord[] Contests, ContestStanding[] Standings);
internal sealed record ContestImage(ContestOutcome[] Outcomes);

internal sealed class ContestBook
{
    private readonly Dictionary<string, ContestOutcome> byId = new(StringComparer.Ordinal);
    private readonly List<ContestOutcome> ordered = [];
    private sealed record StandingAcc(int Wins, int Losses, int Draws, int Rating);
    private readonly Dictionary<(string ActorId, string Kind), StandingAcc> standings = [];

    private static bool SameStake(ContestStake a, ContestStake b) => a == b;

    private static bool SameOutcome(ContestOutcome a, ContestOutcome b) =>
        a.ContestId == b.ContestId && a.Tick == b.Tick && a.Kind == b.Kind && a.Site == b.Site && a.Notes == b.Notes &&
        a.Participants.SequenceEqual(b.Participants) && a.Winners.SequenceEqual(b.Winners) &&
        (a.Witnesses == null ? b.Witnesses == null : b.Witnesses != null && a.Witnesses.SequenceEqual(b.Witnesses)) &&
        (a.Stakes == null ? b.Stakes == null : b.Stakes != null && a.Stakes.Length == b.Stakes.Length &&
            a.Stakes.Zip(b.Stakes, SameStake).All(x => x));

    internal long LastTick { get; private set; }
    internal bool HasContest(string id) => byId.ContainsKey(id);

    // When it took place, if it's the latest contest between these two up to that tick. Afterwards others can only have been added at that tick or later, so
    // in a save one at that very tick doesn't count.
    internal long? LatestBetween(string id, string one, string other, long upTo, bool reopened = false)
    {
        bool Both(ContestOutcome c) => c.Participants.Contains(one, StringComparer.Ordinal) && c.Participants.Contains(other, StringComparer.Ordinal);
        if (!byId.TryGetValue(id, out var contest) || contest.Tick > upTo || !Both(contest)) return null;
        bool after = false;
        foreach (var c in ordered)
        {
            if (ReferenceEquals(c, contest)) after = true;
            else if ((c.Tick > contest.Tick || after && c.Tick == contest.Tick) && (reopened ? c.Tick < upTo : c.Tick <= upTo) && Both(c)) return null;
        }
        return contest.Tick;
    }

    private static void Check(bool ok, string msg = "Invalid contest outcome or stakes.")
    {
        if (!ok) throw new ArgumentException(msg);
    }

    public bool Record(ContestOutcome outcome, ActorIdentities ids, Func<string, bool>? isUnavailable = null,
        Action<ContestOutcome>? preflightAndCommitStakes = null, bool restoring = false)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ModuleCatalog.CheckId(outcome.ContestId, "contestId");
        ModuleCatalog.CheckId(outcome.Kind, "kind");
        ModuleCatalog.CheckId(outcome.Site, "site");
        Check(outcome.Tick >= 0 && outcome.Tick <= 1_000_000_000_000, "Invalid contest tick.");
        Check(outcome.Participants is { Length: >= 2 and <= 64 }, "A contest requires 2 to 64 participants.");
        Check(outcome.Winners is { Length: >= 1 and <= 64 }, "A contest requires at least 1 winner.");

        if (byId.TryGetValue(outcome.ContestId, out var prior))
        {
            if (!SameOutcome(prior, outcome))
                throw new InvalidOperationException("Contest ID already identifies a different outcome.");
            return false;
        }

        var partSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in outcome.Participants)
        {
            ModuleCatalog.CheckId(p, "participant");
            Check(partSet.Add(p), "Duplicate contest participant.");
            Check(ids.Resolve(new(ActorId: p)) != null, $"Unknown participant '{p}'.");
            if (isUnavailable?.Invoke(p) == true)
                throw new InvalidOperationException($"Participant '{p}' is inactive or departed.");
        }

        var winSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in outcome.Winners)
        {
            ModuleCatalog.CheckId(w, "winner");
            Check(winSet.Add(w) && partSet.Contains(w), "Winners must be distinct contest participants.");
        }

        if (outcome.Witnesses != null)
        {
            var witSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wit in outcome.Witnesses)
            {
                ModuleCatalog.CheckId(wit, "witness");
                Check(witSet.Add(wit), "Duplicate witness.");
                // They could then. It doesn't matter for a save if they no longer can.
                if (!restoring) ids.Require(wit, "witness");
                else Check(ids.Resolve(new(ActorId: wit)) != null, $"Unknown witness '{wit}'.");
                if (isUnavailable?.Invoke(wit) == true)
                    throw new InvalidOperationException($"Witness '{wit}' is inactive or departed.");
            }
        }

        var stored = outcome with
        {
            Participants = [.. outcome.Participants],
            Winners = [.. outcome.Winners],
            Witnesses = outcome.Witnesses == null ? null : [.. outcome.Witnesses],
            Stakes = outcome.Stakes == null ? null : [.. outcome.Stakes]
        };

        preflightAndCommitStakes?.Invoke(stored);

        byId.Add(stored.ContestId, stored);
        ordered.Add(stored);
        if (stored.Tick > LastTick) LastTick = stored.Tick;

        bool allDrew = winSet.Count == partSet.Count;
        foreach (var p in stored.Participants)
        {
            var key = (p, stored.Kind);
            var cur = standings.GetValueOrDefault(key) ?? new(0, 0, 0, 1000);
            if (allDrew) standings[key] = cur with { Draws = cur.Draws + 1 };
            else if (winSet.Contains(p)) standings[key] = cur with { Wins = cur.Wins + 1, Rating = cur.Rating + 16 };
            else standings[key] = cur with { Losses = cur.Losses + 1, Rating = Math.Max(0, cur.Rating - 16) };
        }
        return true;
    }

    public ContestView View(ContestQuery? query)
    {
        if (query?.ContestId != null) ModuleCatalog.CheckId(query.ContestId, "contestId");
        if (query?.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query?.Kind != null) ModuleCatalog.CheckId(query.Kind, "kind");

        var recs = ordered
            .Where(o => (query?.ContestId == null || o.ContestId == query.ContestId) &&
                        (query?.ActorId == null || o.Participants.Contains(query.ActorId)) &&
                        (query?.Kind == null || o.Kind == query.Kind))
            .Select(o => new ContestRecord(o, o.Tick))
            .ToArray();

        var rank = standings
            .Where(kv => (query?.ActorId == null || kv.Key.ActorId == query.ActorId) &&
                         (query?.Kind == null || kv.Key.Kind == query.Kind))
            .OrderByDescending(kv => kv.Value.Rating)
            .ThenBy(kv => kv.Key.ActorId, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.Kind, StringComparer.Ordinal)
            .Select(kv => new ContestStanding(kv.Key.ActorId, kv.Key.Kind, kv.Value.Wins, kv.Value.Losses, kv.Value.Draws, kv.Value.Rating))
            .ToArray();

        return new(recs, rank);
    }

    public ContestImage? Capture() => ordered.Count == 0 ? null : new(ordered.ToArray());

    public static ContestBook Restore(ContestImage image, ActorIdentities ids)
    {
        var book = new ContestBook();
        try
        {
            foreach (var o in image.Outcomes)
                if (!book.Record(o, ids, restoring: true))
                    throw new InvalidDataException("Duplicate contest outcome in checkpoint.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Inconsistent contest history in checkpoint.", ex);
        }
        return book;
    }
}
