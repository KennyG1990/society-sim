namespace SocietySim.Hosting;

// How people choose. Nobody works out what's best to the last point. They see what's about as good and about as near, and take the one of those that they like. Each of them also gets up at
// a moment of their own. What's clearly better or clearly nearer still wins, and the more urgent something is, the less picky they are.
internal sealed partial class Behavior
{
    internal const int Taste = 15, Unrest = 8;

    /// <summary>Whether they have an eye of their own. Worlds from before that go on as they always have.</summary>
    internal bool Judges { get; set; } = true;

    // The same number for the same names, whenever somebody asks. It's fast enough for every decision, other than Luck.
    private int Own(string purpose, string who, string what, int sides)
    {
        ulong h = 14695981039346656037;
        foreach (string s in (ReadOnlySpan<string>)[world, purpose, who, what])
        {
            foreach (char c in s) h = (h ^ c) * 1099511628211;
            h = (h ^ 0x1_0000) * 1099511628211;
        }
        h = (h ^ h >> 33) * 0xff51afd7ed558ccd;
        return (int)((h ^ h >> 33) % (uint)sides);
    }

    // Something they could do: what it's worth, how far it is, how long it takes there, and what and where it is.
    private readonly record struct Idea<T>(T What, long Worth, long Way, long Takes, string Does, string Where, long Danger = 0)
    {
        internal long Ticks => Way + Takes;
    }

    /// <summary>Of what's about as good as the first one, which is the best, they stay with what they've set off for and otherwise take what they like.</summary>
    private T Favourite<T>(string who, IReadOnlyList<Idea<T>> ideas, int leeway, Func<T, bool>? setOff = null)
    {
        var top = ideas[0];
        // Into danger they only go for the best.
        if (top.Danger > 0) return top.What;
        var good = ideas.Where(i => i.Danger == 0 && (Int128)i.Worth * 100_00 >= (Int128)top.Worth * (100_00 - leeway) && AboutAsFar(i.Ticks, top.Ticks)).ToList();
        // What they have right here they don't fetch from somewhere else.
        var nearest = good.GroupBy(i => i.Does, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Min(i => i.Way), StringComparer.Ordinal);
        good.RemoveAll(i => !AboutAsFar(i.Way, nearest[i.Does]));
        if (setOff != null && good.FindIndex(i => setOff(i.What)) is >= 0 and var on) return good[on].What;
        // How much they like to do this, and to do it there. It has nothing to do with what it's good for.
        return good.MaxBy(i => Own("does", who, i.Does, 1_000) + Own("goes", who, i.Where, 1_000)).What;
    }

    /// <summary>At most half as far again.</summary>
    private static bool AboutAsFar(long way, long nearest) => way * 2 <= nearest * 3;

    /// <summary>By how many percent something may be worth less and still be about as good to them. With nothing left of what it helps with, they aren't picky at all.</summary>
    private int Leeway(Participant actor, IEnumerable<NeedEffect> effects, long at)
    {
        int left = 100;
        foreach (var e in effects)
            if (e.Delta > 0 && actor.Levels.FirstOrDefault(l => l.NeedId == e.NeedId) is { } level) left = Math.Min(left, 100 * Level(level, at) / needs[e.NeedId].Capacity);
        return Taste * left;
    }

    /// <summary>Below how many percent of a need somebody gets up for it.</summary>
    private int Bothers(Enrollment profile, string need) => !Judges || profile.Threshold == 100 ? profile.Threshold :
        Math.Clamp(profile.Threshold + Own("bothers", profile.ActorId, need, 2 * Unrest + 1) - Unrest, 1, 99);
}
