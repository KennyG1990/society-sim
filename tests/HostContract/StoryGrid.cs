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
    private static readonly (string Head, string Sum, string Module)[] Columns =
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
        Draw(modules, from, to, (seed, module, gone) => StoryTable.Both(seed, module, gone, toldWith: seed % 2 == 0, also));

    /// <summary>The same for villages in which everybody lives off something. In half of them the field stops giving halfway through, or in none.</summary>
    internal static string DrawVillages(string[] modules, int from, int to, bool fails) => Draw([.. modules.Where(StoryVillage.Modules.Contains)], from, to, (seed, _, gone) => StoryTable.Villages(seed, fails, gone));

    private static string Draw(string[] modules, int from, int to, Func<int, string, HashSet<string>, (StoryTable.Played With, StoryTable.Played Without)> play)
    {
        var text = new StringBuilder($"Without each module, {to - from} worlds each. \"more\" and \"less\": than with it. A dot: nothing that stands out from chance. Empty: can't be measured without it.\n\n")
            .Append("| Switched off | Used in | Act differently |").AppendJoin("", Columns.Select(c => $" {c.Head} |")).Append("\n| --- | --- | --- |").AppendJoin("", Columns.Select(_ => " --- |"));
        foreach (string module in modules)
        {
            var gone = StoryTable.Gone(module);
            var worlds = new (bool Used, bool Differs, int[] Way)[to - from];
            string[] own = ModuleCatalog.Describe().Single(s => s.Id == module).Operations;
            Parallel.For(from, to, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Environment.GetEnvironmentVariable("STORYTELLERS") ?? "4") }, seed =>
            {
                var (with, without) = play(seed, module, gone);
                worlds[seed - from] = (own.Any(with.Worked.Contains), with.Acts != without.Acts, [.. Columns.Select(c => without.Sums.GetValueOrDefault(c.Sum).CompareTo(with.Sums.GetValueOrDefault(c.Sum)))]);
            });
            string[] others = [.. gone.Where(m => m != module).Order(StringComparer.Ordinal)];
            text.Append($"\n| `{module}`{(others.Length == 0 ? "" : $", with it {string.Join(", ", others)}")} | {worlds.Count(w => w.Used)} | {worlds.Count(w => w.Differs)} |");
            for (int i = 0; i < Columns.Length; i++) text.Append($" {(gone.Contains(Columns[i].Module) ? "" : Mark([.. worlds.Select(w => w.Way[i])]))} |");
        }
        return text.ToString();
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
