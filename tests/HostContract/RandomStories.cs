#nullable enable
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SocietySim.Hosting;

/// <summary>
/// Random worlds in which rules that always hold are checked after every step (#541). When one breaks, the story is shortened and printed.
/// Set STORIES to a number for a longer run or to "from-to" for certain ones, and STORY to a file with a printed story to tell it again.
/// STORYCOUNTS names a file that shows how often each call works out, and why the others are refused. STORYCIRCLES=1 also looks for people who walk to and fro for good.
/// STORYMODULE names a module that every world has. STORYWITHOUT names a module, and prints what's different in the same worlds without it.
/// STORYGRID=1 does that for every module in turn and only shows what's more than chance. STORYGRID=social,affect does it for these.
/// With STORYVILLAGES=quiet or STORYVILLAGES=failing it does so in villages in which everybody lives off something.
/// </summary>
internal static partial class RandomStoriesContract
{
    private static readonly string? Villages = Environment.GetEnvironmentVariable("STORYVILLAGES") is not { Length: > 0 } kind ? null : kind is "quiet" or "failing" ? kind : throw new ArgumentException("STORYVILLAGES is quiet or failing.");
    private static readonly bool Circles = Environment.GetEnvironmentVariable("STORYCIRCLES") == "1";

    private static StoryRule[] Rules() => [new RefusedChangesNothing(), new SavingChangesNothing(), new StepSizeChangesNothing(), new NamesDontMatter(), new NothingFromNowhere(), new NewsComesFromSomewhere(), new DamagedSavesAreRefused(),
        new NobodyStarvesBesideFood(), .. Circles ? new StoryRule[] { new NobodyWalksInCircles() } : []];

    public static void Check(string directory)
    {
        if (Environment.GetEnvironmentVariable("STORY") is { Length: > 0 } file)
        {
            var told = Story.Parse(File.ReadAllText(file));
            StoryTeller.Tell(told.Manifest, _ => told.Steps, Rules());
            Console.WriteLine($"PASS: every rule holds in {file}");
            return;
        }
        string[] range = (Environment.GetEnvironmentVariable("STORIES") ?? "60").Split('-');
        int from = range.Length > 1 ? int.Parse(range[0]) : 0, to = int.Parse(range[^1]);
        if (Environment.GetEnvironmentVariable("STORYWITHOUT") is { Length: > 0 } module)
        {
            StoryTable.Print(module, from, to, Villages == null ? null : Villages == "failing");
            return;
        }
        if (Environment.GetEnvironmentVariable("STORYGRID") is { Length: > 0 } rows)
        {
            string[] modules = rows != "1" ? rows.Split(',') : [.. ModuleCatalog.Describe().Select(m => m.Id).Where(m => Villages == null || StoryVillage.Modules.Contains(m))];
            Console.WriteLine(Villages != null ? StoryGrid.DrawVillages(modules, from, to, Villages == "failing") : StoryGrid.Draw(modules, from, to));
            return;
        }
        if (Villages != null) throw new ArgumentException("STORYVILLAGES goes with STORYGRID or STORYWITHOUT.");
        var counts = new ConcurrentDictionary<string, (int Yes, int No)>(StringComparer.Ordinal);
        var refusals = new ConcurrentDictionary<(string Op, string Why), int>();
        var wrong = new ConcurrentBag<(int Seed, BrokenRule Rule, Story Story)>();
        var texts = new ConcurrentDictionary<int, string>();
        Parallel.For(from, to, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Environment.GetEnvironmentVariable("STORYTELLERS") ?? "4") }, seed =>
        {
            var writer = new StoryWriter(seed, with: Environment.GetEnvironmentVariable("STORYMODULE"));
            var steps = new List<Step>();
            try
            {
                StoryTeller.Tell(writer.Manifest, game => writer.Tell(game).Select(s => { steps.Add(s); return s; }), Rules(), (step, answer) =>
                {
                    // How many steps of each kind work out. If hardly any does, the writer has to learn how to write them.
                    counts.AddOrUpdate(step.Op, _ => answer.Worked ? (1, 0) : (0, 1), (_, c) => answer.Worked ? (c.Yes + 1, c.No) : (c.Yes, c.No + 1));
                    if (!answer.Accepted) refusals.AddOrUpdate((step.Op, Special().Replace(answer.Text, "…")), 1, (_, n) => n + 1);
                });
            }
            catch (BrokenRule e) { wrong.Add((seed, e, new(writer.Manifest, [.. steps]))); }
            texts[seed] = new Story(writer.Manifest, [.. steps]).ToString();
        });
        if (Environment.GetEnvironmentVariable("STORYCOUNTS") is { Length: > 0 } list)
            File.WriteAllLines(list, counts.OrderBy(c => c.Value.Yes).ThenBy(c => c.Key, StringComparer.Ordinal).SelectMany(c => refusals.Where(r => r.Key.Op == c.Key)
                .OrderByDescending(r => r.Value).ThenBy(r => r.Key.Why, StringComparer.Ordinal).Select(r => $"{"",14}{r.Value,6} {r.Key.Why}").Prepend($"{c.Value.Yes,6} {c.Value.No,6} {c.Key}")));
        // The same thing often goes wrong in several stories.
        var kinds = wrong.GroupBy(w => (w.Rule.Rule, w.Rule.Reason)).OrderBy(g => g.Key.Reason, StringComparer.Ordinal).Select(g => (Count: g.Count(), First: g.MinBy(w => w.Story.Steps.Length))).ToArray();
        foreach (var (count, first) in kinds)
        {
            var story = StoryTeller.Shorten(first.Story, Rules, first.Rule);
            Console.Error.WriteLine($"Story {first.Seed} (and {count - 1} more): {first.Rule.Message}\nShortened to {story.Steps.Length} steps. To tell it again: {(Circles ? "STORYCIRCLES=1 " : "")}STORY=<file with these lines>\n{story}\n");
        }
        if (kinds.Length > 0) throw new Exception($"{wrong.Count} of {to - from} stories broke a rule: {string.Join("; ", kinds.Select(k => $"{k.First.Rule.Rule}: {k.First.Rule.Reason}"))}");
        // What somebody does next in a story depends on what the engine has answered. So the same digest on another system means that everything went the same way there.
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", texts.OrderBy(t => t.Key).Select(t => t.Value)))))[..12];
        Console.WriteLine($"PASS: #541 {to - from} random stories, digest {digest}. In {NobodyStarvesBesideFood.Judged} of them somebody went without for long, and nothing kept them from looking for it.");
    }

    // What's different in every story.
    [GeneratedRegex("""^{"id":\d+,"ok":false,"error":|\\u0027.*?\\u0027|\d+""")] private static partial Regex Special();
}
