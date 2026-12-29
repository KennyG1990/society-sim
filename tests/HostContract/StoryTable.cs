#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// What does a module change? The same worlds are played with it and without it, and the sums are put side by side.
/// Set STORYWITHOUT to a module, for example <c>STORYWITHOUT=social STORIES=100</c>.
/// </summary>
internal static class StoryTable
{
    internal static void Print(string module, int from, int to)
    {
        var gone = Gone(module);
        var sums = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        int worlds = 0, differ = 0;
        for (int seed = from; seed < to; seed++)
        {
            var (with, without) = Both(seed, module, gone);
            worlds++;
            if (with.Acts != without.Acts) differ++;
            foreach (string what in with.Sums.Keys.Union(without.Sums.Keys))
            {
                if (!sums.TryGetValue(what, out var both)) sums[what] = both = new long[2];
                both[0] += without.Sums.GetValueOrDefault(what);
                both[1] += with.Sums.GetValueOrDefault(what);
            }
        }
        Console.WriteLine($"{worlds} worlds without and with {string.Join(", ", gone.Order(StringComparer.Ordinal))}. People act differently in {differ} of them.");
        Console.WriteLine("| | without | with |\n| --- | --- | --- |");
        foreach (var (what, both) in sums) Console.WriteLine($"| {what} | {both[0]} | {both[1]} |");
    }

    /// <summary>The module, and whatever builds on it.</summary>
    internal static HashSet<string> Gone(string module)
    {
        var specs = ModuleCatalog.Describe().ToDictionary(s => s.Id, s => s.RequiresModules ?? [], StringComparer.Ordinal);
        if (!specs.ContainsKey(module)) throw new ArgumentException($"There is no module '{module}'.");
        var gone = new HashSet<string>(StringComparer.Ordinal) { module };
        for (int before = 0; before != gone.Count;)
        {
            before = gone.Count;
            foreach (var (id, needs) in specs) if (needs.Any(gone.Contains)) gone.Add(id);
        }
        return gone;
    }

    /// <summary>The same world with a module and without it. What the module did for others, the game does then.</summary>
    internal static (Played With, Played Without) Both(int seed, string module, HashSet<string> gone, Func<StoryRule>? also = null)
    {
        var writer = new StoryWriter(seed, with: module);
        var steps = new List<Step>();
        var with = Play(writer.Manifest, writer.People, game => writer.Tell(game).Select(s => { steps.Add(s); return s; }), also);
        string[] left = [.. writer.Manifest.Enable.Where(m => !gone.Contains(m))];
        return (with, Play(writer.Manifest with { Enable = left, Provides = StoryWriter.Provides(left) }, writer.People, _ => steps, also));
    }

    /// <summary>The same village with a module and without it. The game goes by what happens in each of them.</summary>
    internal static (Played With, Played Without) Villages(int seed, bool fails, HashSet<string> gone, Action<Step, Answer>? told = null)
    {
        var village = new StoryVillage(seed, fails);
        string[] left = [.. village.Manifest.Enable.Where(m => !gone.Contains(m))];
        return (Play(village.Manifest, village.People, game => village.Live(game, village.Manifest.Enable), null, told),
            Play(village.Manifest with { Enable = left, Provides = StoryWriter.Provides(left) }, village.People, game => village.Live(game, left), null, told));
    }

    internal sealed record Played(Dictionary<string, long> Sums, string Acts);

    // The steps of a village come out of what happens in it, so nobody tells it anything that's only right in the other one.
    private static Played Play(HostManifest manifest, string[] people, Func<StoryGame, IEnumerable<Step>> steps, Func<StoryRule>? also, Action<Step, Answer>? told = null)
    {
        var sums = new Dictionary<string, long>(StringComparer.Ordinal);
        var acts = new System.Text.StringBuilder();
        void Add(string what, long much) => sums[what] = sums.GetValueOrDefault(what) + much;
        StoryTeller.Tell(manifest, steps, [.. also == null ? new StoryRule[0] : [also()], new Hungry(people, () => Add("times a need was at 0", 1)), new AtTheEnd(game =>
        {
            foreach (string who in people)
            {
                if (game.Lives)
                    foreach (var level in StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels ?? []) Add(level.Level == 0 ? "needs at 0" : level.Level < 30 ? "needs below 30" : "needs of 30 and more", 1);
                foreach (var goal in game.Lives ? StoryGame.Peek(() => game.Session.ReadAutonomy(new(who)))?.Actor?.Goals ?? [] : [])
                    if (goal.Fulfilled != null) Add("promises kept", 1);
                    else if (goal.Rule is { Active: true, Period: 0 } && goal.Rule.End < game.Now) Add("promises missed", 1);
                if (manifest.Enable.Contains("social") && StoryGame.Peek(() => game.Session.ReadSocial(new(who))) is { } social)
                {
                    Add("news somebody has heard", social.Reports.Length);
                    Add("trust", social.Relationships.Sum(r => r.Trust));
                    Add("affinity", social.Relationships.Sum(r => r.Affinity));
                }
            }
            if (manifest.Enable.Contains("affect")) Add("morale", StoryGame.Peek(() => game.Session.AffectStatus(new()))?.Actors.Sum(a => (long)a.Morale) ?? 0);
            if (manifest.Enable.Contains("markets")) Add("prices away from their base", StoryGame.Peek(() => game.Session.MarketStatus(new("world")))?.Quotes.Sum(q => Math.Abs(q.CurrentPrice - q.BasePrice)) ?? 0);
            if (StoryGame.Peek(() => game.Session.LifecycleStatus(new())) is { } life) Add("people who died", life.Actors.Count(a => a.Status == "deceased"));
        })], (step, answer) =>
        {
            told?.Invoke(step, answer);
            Add(answer.Accepted ? "calls that worked" : "calls that were refused", 1);
            if (answer.Worked && (step.Op == "marketTrade" || step.Op == "trade" && (string?)step.Data["kind"] is "buy" or "barter" or "deliver")) Add("trades", 1);
            if (step.Op != "advanceAutonomy" || !answer.Accepted) return;
            foreach (var e in answer.Result!["events"]!.AsArray())
            {
                string kind = (string)e!["kind"]!;
                if (kind is "idle" or "awaiting") continue;
                Add("people: " + kind, 1);
                acts.Append(e["tick"]).Append(kind).Append(e["actorId"]).Append(' ');
            }
        });
        return new(sums, acts.ToString());
    }

    private sealed class Hungry(string[] people, Action count) : StoryRule
    {
        internal override string Name => "none";
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (step.Op != "advanceAutonomy" || !answer.Accepted) return;
            foreach (string who in people)
                foreach (var level in StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels ?? []) if (level.Level == 0) count();
        }
    }

    private sealed class AtTheEnd(Action<StoryGame> look) : StoryRule
    {
        internal override string Name => "none";
        internal override void End(StoryGame game) => look(game);
    }
}
