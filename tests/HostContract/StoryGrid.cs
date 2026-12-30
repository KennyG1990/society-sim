#nullable enable
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using SocietySim.Hosting;

/// <summary>
/// Which part changes what (#727)? Every module is switched off in turn, the same worlds are played again, and a field says "more" or "less" if the difference is more than chance.
/// Set STORYGRID=1, for example <c>STORYGRID=1 STORIES=100</c>.
/// </summary>
internal static class StoryGrid
{
    // What's counted, and the module without which there's nothing to count.
    private static readonly (string Head, string Sum, string Module)[] Everywhere =
    [
        ("Time at 0", "times a need was at 0", "behavior"), ("Empty needs", "needs at 0", "behavior"), ("Low needs", "needs below 30 %", "behavior"), ("Deaths", "people who died", "identity"), ("Things done", "people: completed", "behavior"),
        ("Places reached", "people: arrived", "behavior"), ("Promises kept", "promises kept", "behavior"), ("Promises missed", "promises missed", "behavior"), ("News heard", "news somebody has heard", "social"),
        ("Trust", "trust, from 50", "social"), ("Affinity", "affinity", "social"), ("Morale", "morale, from 50", "affect"), ("Trades", "trades", "commerce"), ("Price changes", "prices away from their base", "markets")
    ];

    /// <summary>
    /// One line for each module: in how many worlds it did something, in how many people act differently without it, and what there's more or less of then.
    /// Every other story is made up in the world without the module. A story fits the world in which it was made up a bit better, and so that goes both ways.
    /// </summary>
    internal static string Draw(string[] modules, int from, int to, Func<StoryRule>? also = null) =>
        Draw(modules, Everywhere, _ => true, from, to, (seed, module, before, gone) => StoryTable.Both(seed, module, gone, toldWith: seed % 2 == 0, also, before));

    /// <summary>The same for villages in which everybody lives off something. In all of them the field stops giving after a third of the time, or in none. Each village is played once with the same modules.</summary>
    internal static string DrawVillages(string[] modules, int from, int to, bool fails, Func<StoryRule>? also = null, int length = StoryVillage.Length)
    {
        foreach (string module in modules) StoryVillage.Knows(module);
        var played = new ConcurrentDictionary<(int, string), StoryTable.Played>();
        StoryTable.Played Play(int seed, HashSet<string> gone) => played.GetOrAdd((seed, string.Join(' ', StoryVillage.Modules.Where(m => !gone.Contains(m)))), _ => StoryTable.Village(seed, fails, gone, null, also, length));
        // Without a market the game hands the goods over. That isn't a trade, so there's nothing to compare.
        return Draw(modules, [.. Everywhere.Select(c => c.Head == "Trades" ? c with { Module = "markets" } : c)], StoryVillage.Modules.Contains, from, to, (seed, _, before, gone) => (Play(seed, before), Play(seed, gone)));
    }

    private static string Draw(string[] modules, (string Head, string Sum, string Module)[] columns, Func<string, bool> there, int from, int to, Func<int, string, HashSet<string>, HashSet<string>, (StoryTable.Played With, StoryTable.Played Without)> play)
    {
        var text = new StringBuilder($"Without each module, {to - from} worlds each. \"more\" and \"less\": than with it. A dot: nothing that stands out from chance. Empty: can't be measured without it.\n\n")
            .Append("| Switched off | Used in | Act differently |").AppendJoin("", columns.Select(c => $" {c.Head} |")).Append("\n| --- | --- | --- |").AppendJoin("", columns.Select(_ => " --- |"));
        foreach (string module in modules)
        {
            var gone = StoryTable.Gone(module);
            string[] others = [.. gone.Where(m => m != module && there(m)).Order(StringComparer.Ordinal)];
            Line($"`{module}`{(others.Length == 0 ? "" : $", with it {string.Join(", ", others)}")}", module, [], gone);
            // What it takes with it could be all that matters. So there's a line in which that's gone from both worlds.
            if (others.Length > 0) Line($"`{module}` by itself", module, [.. others], gone);
        }
        return text.ToString();

        void Line(string name, string module, HashSet<string> before, HashSet<string> gone)
        {
            var worlds = new (bool Used, bool Differs, int[] Way)[to - from];
            string[] own = ModuleCatalog.Describe().Single(s => s.Id == module).Operations;
            Parallel.For(from, to, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Environment.GetEnvironmentVariable("STORYTELLERS") ?? "4") }, seed =>
            {
                var (with, without) = play(seed, module, before, gone);
                worlds[seed - from] = (own.Any(with.Worked.Contains), with.Acts != without.Acts, [.. columns.Select(c => without.Sums.GetValueOrDefault(c.Sum).CompareTo(with.Sums.GetValueOrDefault(c.Sum)))]);
            });
            text.Append($"\n| {name} | {worlds.Count(w => w.Used)} | {worlds.Count(w => w.Differs)} |");
            for (int i = 0; i < columns.Length; i++) text.Append($" {(gone.Contains(columns[i].Module) ? "" : Mark([.. worlds.Select(w => w.Way[i])]))} |");
        }
    }

    /// <summary>It has to go the same way in the stories made up with the module and in those made up without it.</summary>
    internal static string Mark(int[] ways)
    {
        int More(IEnumerable<int> some) => Math.Sign(some.Count(w => w > 0) - some.Count(w => w < 0));
        int all = More(ways);
        return !Clear(ways.Count(w => w > 0), ways.Count(w => w < 0)) || new[] { 0, 1 }.Any(half => More(ways.Where((_, i) => i % 2 == half)) != all) ? "." : all > 0 ? "more" : "less";
    }

    /// <summary>
    /// A small change shifts nearly everything a little, one way or the other. This is true if so many worlds went one way that a coin would do it less than once in a thousand times.
    /// Worlds in which nothing changed don't count.
    /// </summary>
    internal static bool Clear(int up, int down)
    {
        int worlds = up + down;
        BigInteger ways = 1, asOneSided = 1;
        for (int k = 0; k < Math.Min(up, down); k++) asOneSided += ways = ways * (worlds - k) / (k + 1);
        return 2_000 * asOneSided < BigInteger.One << worlds;
    }
}
