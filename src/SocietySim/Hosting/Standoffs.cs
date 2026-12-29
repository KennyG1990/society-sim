using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

/// <summary>Two people want the same thing. Whether one insists and the other gives way depends on how bold they are and on how it went between them before. The same rules hold for everybody.</summary>
/// <param name="Revision">1 for the first rules, then one more each time.</param>
public sealed record StandoffRules(int Revision)
{
    /// <summary>The leaning that says how bold somebody is by character. Left out, all are alike.</summary>
    public string? Nerve { get; init; }
    /// <summary>How much a fight teaches the two about each other, in percent of what's left to learn. 50 if left out. Giving way teaches three tenths of that.</summary>
    public int? Learn { get; init; }
    /// <summary>How much bolder a fight makes the winner, and how much more careful the loser. 16 if left out. Giving way does a quarter of that.</summary>
    public int? Step { get; init; }
    /// <summary>How far that can go from their character. 40 if left out.</summary>
    public int? Most { get; init; }
    /// <summary>How much those who watch a fight learn about the winner, in percent of what the two learn. About the loser it's two fifths of that. 50 if left out.</summary>
    public int? Watch { get; init; }
    /// <summary>So many ticks take away one point of how it went between two.</summary>
    public long? Fade { get; init; }
    /// <summary>So many ticks bring somebody one point nearer to their character. The same as <see cref="Fade"/> if left out.</summary>
    public long? FadeBoldness { get; init; }
}
/// <param name="ActorId">Who wanted something from the other.</param>
/// <param name="Outcome">gaveWay if the other gave way. won or lost if the other stood up to them.</param>
public sealed record StandoffReport(string ActorId, string Other, string Outcome)
{
    /// <summary>Left out, it's now.</summary>
    public long? Tick { get; init; }
    /// <summary>Who has seen it.</summary>
    public string[]? Watching { get; init; }
}
/// <param name="Edge">How much stronger the first one looks to this one, from -100 to 100.</param>
public sealed record Opponent(string ActorId, int Edge = 0);
/// <summary>Whom would they try it with, would they insist, and would the other one give way? With one opponent only the last two.</summary>
public sealed record StandoffQuery(string ActorId, Opponent[] Others);
/// <param name="InsistChance">In percent.</param>
/// <param name="GiveWayChance">In percent, if they insist.</param>
public sealed record StandoffForecast(string ActorId, long Tick, string Other, bool Insists, bool GivesWay, int InsistChance, int GiveWayChance);
public sealed record StandoffStatusQuery(string ActorId);
/// <param name="Nerve">How bold they are now, by character and by what has happened. From 0 to 100, and as far beyond as <see cref="StandoffRules.Most"/> allows.</param>
/// <param name="Boldness">The part of it that comes from what has happened.</param>
public sealed record StandoffStatus(string ActorId, long Tick, int Nerve, int Boldness, WayWith[] With);
/// <param name="Way">From -100, always gives way to the other one, to 100, the other one always gives way.</param>
/// <param name="Times">How often they have had it out. 0 for somebody they have only watched.</param>
public sealed record WayWith(string Other, int Way, int Times);

public sealed partial class EngineSession
{
    /// <summary>Sets how people learn who gives way to whom from now on.</summary>
    public bool SetStandoffRules(StandoffRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        CheckForkMutation();
        return RecordApplied(Enabled(social, "social").SetStandoffRules(rules, SocialNow), CurrentMaxTick(), "social", "setStandoffRules");
    }

    /// <summary>Somebody has insisted on something. The two and those who watched learn from how it ended.</summary>
    public bool RecordStandoff(StandoffReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        long at = report.Tick ?? SocialNow;
        CheckForkMutation(at);
        var network = Enabled(social, "social");
        if (network.StandoffRules == null) throw new InvalidOperationException("There are no rules for standoffs yet.");
        string[] who = [report.ActorId, report.Other, .. report.Watching ?? []];
        if (who.Length > 64 || who.Contains(null) || who.Distinct(StringComparer.Ordinal).Count() != who.Length) throw new ArgumentException("Name two different people, and up to 62 others who watch.");
        if (report.Outcome is not ("gaveWay" or "won" or "lost")) throw new ArgumentException("outcome is gaveWay, won or lost.");
        CheckTogether(who, at, network);
        network.HadItOut(report, at);
        behavior?.SeesTheOthers(who);
        behavior?.ShareNews(who);
        return RecordApplied(true, at, "social", "standoff", actorId: report.ActorId, otherActorId: report.Other, referenceId: report.Outcome);
    }

    /// <summary>What would happen now. It changes nothing, and asked again at the same tick it says the same.</summary>
    public StandoffForecast WeighStandoff(StandoffQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var network = Enabled(social, "social");
        if (network.StandoffRules == null) throw new InvalidOperationException("There are no rules for standoffs yet.");
        if (query.Others is not { Length: >= 1 and <= 64 } || query.Others.Any(o => o == null || o.Edge is < -100 or > 100) || query.Others.Select(o => o.ActorId).Append(query.ActorId).Distinct(StringComparer.Ordinal).Count() != query.Others.Length + 1)
            throw new ArgumentException("Name 1 to 64 different others, each with an edge from -100 to 100.");
        foreach (string actor in query.Others.Select(o => o.ActorId).Prepend(query.ActorId)) CheckHere(actor, network);
        return network.Weigh(query, SocialNow, identities!.NumberOf);
    }

    public StandoffStatus StandoffStatus(StandoffStatusQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        ModuleCatalog.CheckId(query.ActorId, "actorId");
        var network = Enabled(social, "social");
        if (identities!.Resolve(new(ActorId: query.ActorId)) == null) throw new ArgumentException($"'{query.ActorId}' isn't bound to anybody.");
        return network.StandoffsOf(query.ActorId, SocialNow);
    }
}

/// <param name="Value">In hundredths of a point.</param>
/// <param name="Rest">What time has taken off beyond that, less than a hundredth.</param>
/// <param name="At">Up to when time has been taken off.</param>
internal sealed record WayTo(string Who, string Other, int Value, long Rest, int Times, long At);
internal sealed record Bold(string Who, int Value, long Rest, long At);
/// <param name="Last">When two last had it out.</param>
internal sealed record StandoffImage(StandoffRules Rules, long Last, WayTo[]? Ways = null, Bold[]? Bold = null);

internal sealed partial class Social
{
    private const int Full = 10_000;
    private readonly Dictionary<string, Dictionary<string, WayTo>> ways = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Bold> bold = new(StringComparer.Ordinal);
    internal StandoffRules? StandoffRules { get; private set; }
    private long lastStandoff;

    private static StandoffRules Checked(StandoffRules r)
    {
        if (r.Revision < 1) throw new ArgumentException("The first revision is 1.");
        if (r.Learn is < 1 or > 100 || r.Watch is < 0 or > 100) throw new ArgumentException("learn goes from 1 to 100 percent, and watch from 0.");
        if (r.Step is < 0 or > 100 || r.Most is < 0 or > 100) throw new ArgumentException("step and most go from 0 to 100.");
        if (r.Fade is < 1 or > MaxFade || r.FadeBoldness is < 1 or > MaxFade) throw new ArgumentException($"fade and fadeBoldness go from 1 to {MaxFade} ticks for one point.");
        if (r.Nerve != null) ModuleCatalog.CheckId(r.Nerve, "nerve");
        return r;
    }

    internal bool SetStandoffRules(StandoffRules next, long at)
    {
        Checked(next);
        if (StandoffRules?.Revision == next.Revision)
        {
            if (StandoffRules != next) throw new InvalidOperationException("Conflicting revision of the rules for standoffs.");
            return false;
        }
        if (next.Revision != (StandoffRules?.Revision ?? 0) + 1) throw new InvalidOperationException("Expected the next revision of the rules for standoffs.");
        if (at > LastTick) throw new InvalidOperationException($"Tick {at} is too late for new rules. The last one is {LastTick}.");
        // What has faded until now did so by the old rules.
        foreach (var map in ways.Values) foreach (var w in map.Values.ToArray()) map[w.Other] = UpTo(w, at);
        foreach (var b in bold.Values.ToArray()) bold[b.Who] = UpTo(b, at);
        StandoffRules = next;
        return true;
    }

    // What time leaves of a value. The part that isn't enough for a hundredth of a point is kept, so it doesn't matter how often somebody looks.
    private static (int Value, long Over) Left(int value, long rest, long ticks, long? each)
    {
        if (each is not long one || value == 0 || ticks <= 0) return (value, value == 0 ? 0 : rest);
        // After so many ticks nothing is left of anything.
        long all = Math.Min(ticks, one * 100) * 100 + Math.Min(rest, one - 1), off = all / one;
        return off >= Math.Abs(value) ? (0, 0) : (value - Math.Sign(value) * (int)off, all % one);
    }

    private WayTo UpTo(WayTo w, long at)
    {
        var (value, rest) = Left(w.Value, w.Rest, at - w.At, StandoffRules!.Fade);
        return w with { Value = value, Rest = rest, At = Math.Max(at, w.At) };
    }

    private Bold UpTo(Bold b, long at)
    {
        var (value, rest) = Left(b.Value, b.Rest, at - b.At, StandoffRules!.FadeBoldness ?? StandoffRules.Fade);
        return b with { Value = value, Rest = rest, At = Math.Max(at, b.At) };
    }

    private WayTo? WayOf(string who, string other) => ways.TryGetValue(who, out var map) ? map.GetValueOrDefault(other) : null;
    private int WayAt(string who, string other, long at) => WayOf(who, other) is { } w ? UpTo(w, at).Value : 0;
    private int BoldAt(string who, long at) => bold.TryGetValue(who, out var b) ? UpTo(b, at).Value : 0;
    private int NerveAt(string who, long at) => Full / 2 + (StandoffRules!.Nerve is string leaning ? (LeaningOf?.Invoke(who, leaning) ?? 0) * 50 : 0) + BoldAt(who, at);

    /// <summary>How it goes between two, in points.</summary>
    internal int WayWith(string who, string other, long at) => StandoffRules == null ? 0 : WayAt(who, other, at) / 100;

    /// <summary>All those with whom it's settled who gives way, by at least a point.</summary>
    internal HashSet<string>? SettledWith(string who, long at) => StandoffRules != null && ways.TryGetValue(who, out var map)
        ? map.Values.Where(w => Math.Abs(w.Value) >= 100 && Math.Abs(UpTo(w, at).Value) >= 100).Select(w => w.Other).ToHashSet(StringComparer.Ordinal) : null;

    internal void HadItOut(StandoffReport r, long at)
    {
        var rules = StandoffRules!;
        bool fight = r.Outcome != "gaveWay";
        var (up, down) = r.Outcome == "lost" ? (r.Other, r.ActorId) : (r.ActorId, r.Other);
        int learn = (rules.Learn ?? 50) * (fight ? 100 : 30), step = (rules.Step ?? 16) * (fight ? 100 : 25), most = (rules.Most ?? 40) * 100, watch = (rules.Learn ?? 50) * (rules.Watch ?? 50);
        // 1. They remember how it went with this one.
        Learn(up, down, Full, learn, at, true);
        Learn(down, up, -Full, learn, at, true);
        // 2. Whoever has their way gets bolder, and whoever doesn't more careful.
        Bolder(up, step, most, at);
        Bolder(down, -step, most, at);
        // 3. Whoever sees a fight learns from it. That somebody has lost says less about how it would go with them.
        if (fight && watch > 0)
            foreach (string who in r.Watching ?? [])
            {
                Learn(who, up, -Full, watch, at, false);
                Learn(who, down, Full, watch * 2 / 5, at, false);
            }
        Tick = lastStandoff = Math.Max(Tick, at);
    }

    // Whoever has left or died doesn't come back.
    internal void ForgetStandoffs(string who)
    {
        ways.Remove(who); bold.Remove(who);
        foreach (var map in ways.Values) map.Remove(who);
    }

    // All at once. There can be very many of them, and most of them have nothing to forget.
    internal void ForgetStandoffs(IReadOnlySet<string> gone)
    {
        if (gone.Count == 0) return;
        foreach (string who in ways.Keys.Concat(bold.Keys).Where(gone.Contains).ToArray()) { ways.Remove(who); bold.Remove(who); }
        foreach (var map in ways.Values)
            foreach (string who in map.Keys.Where(gone.Contains).ToArray()) map.Remove(who);
    }

    // Each time so much of what's still missing, in ten-thousandths.
    private void Learn(string who, string other, int to, int part, long at, bool met)
    {
        var old = WayOf(who, other) is { } w ? UpTo(w, at) : new(who, other, 0, 0, 0, at);
        int value = old.Value + (int)((long)(to - old.Value) * part / Full);
        if (!ways.TryGetValue(who, out var map)) ways.Add(who, map = new(StringComparer.Ordinal));
        map[other] = old with { Value = value, Rest = value == 0 ? 0 : old.Rest, Times = met && old.Times < int.MaxValue ? old.Times + 1 : old.Times };
    }

    private void Bolder(string who, int by, int most, long at)
    {
        var old = bold.TryGetValue(who, out var b) ? UpTo(b, at) : new(who, 0, 0, at);
        // New rules can have a lower limit. Nobody loses at once what's beyond it.
        int value = by > 0 ? Math.Max(old.Value, Math.Min(old.Value + by, most)) : Math.Min(old.Value, Math.Max(old.Value + by, -most));
        bold[who] = old with { Value = value, Rest = value == 0 ? 0 : old.Rest };
    }

    // From 0 to 10,000 for so many hundredths of a point. At 0 it's half, at 10 points 69 %, at 25 points 89 % and at 50 points 99 %.
    private static int Chance(int hundredths)
    {
        long t = Math.Clamp(hundredths, -Full, Full) / 10, a = (1_000 + t) * (1_000 + t), b = (1_000 - t) * (1_000 - t);
        return (int)(a * a * Full / (a * a + b * b));
    }

    internal StandoffForecast Weigh(StandoffQuery q, long at, Func<string, int> numberOf)
    {
        string who = q.ActorId;
        // Always the same for the same question at the same time. What people are called doesn't matter.
        long Dice(string what, string one, string? other, long sides) => (long)(BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{what} {numberOf(one)} {(other == null ? -1 : numberOf(other))} {at} {(other == null ? 0 : WayOf(one, other)?.Times ?? 0)}")))) % (ulong)sides);
        var others = q.Others.OrderBy(o => o.ActorId, StringComparer.Ordinal).ToArray();
        var it = others[0];
        if (others.Length > 1)
        {
            // They go where it went well before.
            long[] pull = [.. others.Select(o => Math.Max(10L, 100 + WayAt(who, o.ActorId, at) / 100)).Select(p => p * p)];
            long left = Dice("whom", who, null, pull.Sum());
            for (int i = 0; i < others.Length; i++) if ((left -= pull[i]) < 0) { it = others[i]; break; }
        }
        int insists = Chance(NerveAt(who, at) + WayAt(who, it.ActorId, at) * 2 / 5 - 7_500);
        int gives = Chance(4_500 - NerveAt(it.ActorId, at) - WayAt(it.ActorId, who, at) / 2 + it.Edge * 100);
        return new(who, at, it.ActorId, Dice("insists", who, it.ActorId, Full) < insists, Dice("gives", it.ActorId, who, Full) < gives, (insists + 50) / 100, (gives + 50) / 100);
    }

    internal StandoffStatus StandoffsOf(string who, long at) => StandoffRules == null ? new(who, at, Full / 200, 0, []) : new(who, at, NerveAt(who, at) / 100, BoldAt(who, at) / 100,
        [.. (ways.TryGetValue(who, out var map) ? map.Values.AsEnumerable() : []).OrderBy(w => w.Other, StringComparer.Ordinal).Select(w => new WayWith(w.Other, UpTo(w, at).Value / 100, w.Times))]);

    private StandoffImage? CaptureStandoffs() => StandoffRules == null ? null : new(StandoffRules, lastStandoff,
        ways.Values.All(w => w.Count == 0) ? null : [.. ways.OrderBy(w => w.Key, StringComparer.Ordinal).SelectMany(w => w.Value.Values.OrderBy(o => o.Other, StringComparer.Ordinal))],
        bold.Count == 0 ? null : [.. bold.Values.OrderBy(b => b.Who, StringComparer.Ordinal)]);

    private void RestoreStandoffs(StandoffImage? image, ActorIdentities ids)
    {
        if (image == null) return;
        bool Right(int value, long rest, long at) => value is >= -Full and <= Full && rest is >= 0 and < MaxFade && (value != 0 || rest == 0) && at is >= 0 and <= LastTick;
        Check(image.Last is >= 0 and <= LastTick);
        StandoffRules = Checked(image.Rules);
        Tick = Math.Max(Tick, lastStandoff = image.Last);
        foreach (var w in image.Ways ?? [])
        {
            Check(w != null && w.Who != w.Other && ids.Known(w.Who) && ids.Known(w.Other) && Present(w.Who) && Present(w.Other) && Right(w.Value, w.Rest, w.At) && w.Times >= 0);
            if (!ways.TryGetValue(w!.Who, out var map)) ways.Add(w.Who, map = new(StringComparer.Ordinal));
            map.Add(w.Other, w);
        }
        foreach (var b in image.Bold ?? [])
        {
            Check(b != null && ids.Known(b.Who) && Present(b.Who) && Right(b.Value, b.Rest, b.At));
            Check(bold.TryAdd(b!.Who, b));
        }
    }
}
