#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// What does a module change? The same worlds are played with it and without it, and the sums are put side by side.
/// Set STORYWITHOUT to a module, for example <c>STORYWITHOUT=social STORIES=100</c>.
/// </summary>
internal static class StoryTable
{
    /// <param name="fails">Null for the random worlds. Otherwise it's villages, and says whether the field stops giving.</param>
    internal static void Print(string module, int from, int to, bool? fails = null)
    {
        var gone = Gone(module);
        if (fails != null) StoryVillage.Knows(module);
        var sums = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        int worlds = 0, differ = 0;
        for (int seed = from; seed < to; seed++)
        {
            var (with, without) = fails is { } f ? (Village(seed, f, []), Village(seed, f, gone)) : Both(seed, module, gone, toldWith: true);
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

    /// <summary>
    /// The same world with a module and without it. The story is made up while one of the two goes on, and then told again to the other. So its calls fit the first one a bit better.
    /// </summary>
    /// <param name="before">What's gone in both of them.</param>
    internal static (Played With, Played Without) Both(int seed, string module, HashSet<string> gone, bool toldWith, Func<StoryRule>? also = null, HashSet<string>? before = null)
    {
        var writer = new StoryWriter(seed, with: module);
        var steps = new List<Step>();
        HostManifest with = Without(writer.Manifest, before ?? []), without = Without(writer.Manifest, gone);
        var first = Play(toldWith ? with : without, writer.People, game => writer.Tell(game).Select(s => { steps.Add(s); return s; }), also);
        var second = Play(toldWith ? without : with, writer.People, _ => steps, also);
        return toldWith ? (first, second) : (second, first);
    }

    /// <summary>A village without these modules. The game goes by what happens in it.</summary>
    internal static Played Village(int seed, bool fails, HashSet<string> gone, Action<Step, Answer>? told = null, Func<StoryRule>? also = null, int length = StoryVillage.Length)
    {
        var village = new StoryVillage(seed, fails, length);
        var manifest = Without(village.Manifest, gone);
        return Play(manifest, village.People, game => village.Live(game, manifest.Enable), also, told);
    }

    /// <summary>What the modules did that are gone, the game is responsible for then.</summary>
    internal static HostManifest Without(HostManifest manifest, HashSet<string> gone)
    {
        string[] left = [.. manifest.Enable.Where(m => !gone.Contains(m))];
        return manifest with { Enable = left, Provides = StoryWriter.Provides(left) };
    }

    /// <param name="Acts">The same if everybody does the same thing at the same time and place.</param>
    /// <param name="Worked">The commands that worked at least once.</param>
    internal sealed record Played(Dictionary<string, long> Sums, string Acts, HashSet<string> Worked);

    /// <summary>Whether somebody has kept a promise. Null if it isn't over yet, or was taken back. One that comes again and again counts by the last time that's over.</summary>
    internal static bool? Kept(GoalState goal, long now)
    {
        var c = goal.Rule;
        if (c.Period == 0 || !c.Active || c.End >= now) return goal.Fulfilled != null ? true : c.Active && c.End < now ? false : null;
        return goal.Fulfilled >= c.Start + (Math.Min(now - 1, Math.Max(c.End, c.Until ?? now)) - c.End) / c.Period * c.Period;
    }

    // The steps of a village come out of what happens in it, so nobody tells it anything that's only right in the other one.
    private static Played Play(HostManifest manifest, string[] people, Func<StoryGame, IEnumerable<Step>> steps, Func<StoryRule>? also, Action<Step, Answer>? told = null)
    {
        var sums = new Dictionary<string, long>(StringComparer.Ordinal);
        var acts = new List<string>();
        var worked = new HashSet<string>(StringComparer.Ordinal);
        void Add(string what, long much) => sums[what] = sums.GetValueOrDefault(what) + much;
        StoryTeller.Tell(manifest, steps, [.. also == null ? new StoryRule[0] : [also()], new Hungry(people, need => { Add("times a need was at 0", 1); Add($"times {need} was at 0", 1); }), new AtTheEnd(game =>
        {
            var most = game.Lives ? StoryGame.Peek(() => game.Session.DescribeBehavior())?.Needs.ToDictionary(n => n.NeedId, n => n.Capacity) : null;
            foreach (string who in people)
            {
                if (game.Lives)
                    foreach (var level in StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels ?? [])
                    {
                        Add(level.Level * 100 < 30 * most![level.NeedId] ? "needs below 30 %" : "needs of 30 % and more", 1);
                        if (level.Level == 0) Add("needs at 0", 1);
                    }
                foreach (var goal in game.Lives ? StoryGame.Peek(() => game.Session.ReadAutonomy(new(who)))?.Actor?.Goals ?? [] : [])
                    if (Kept(goal, game.Now) is { } kept) Add(kept ? "promises kept" : "promises missed", 1);
                if (manifest.Enable.Contains("social") && StoryGame.Peek(() => game.Session.ReadSocial(new(who))) is { } social)
                {
                    Add("news somebody has heard", social.Reports.Length);
                    Add("trust, from 50", social.Relationships.Sum(r => r.Trust - 50));
                    Add("affinity", social.Relationships.Sum(r => r.Affinity));
                }
            }
            if (manifest.Enable.Contains("affect")) Add("morale, from 50", StoryGame.Peek(() => game.Session.AffectStatus(new()))?.Actors.Sum(a => a.Morale - 50L) ?? 0);
            if (manifest.Enable.Contains("markets")) Add("prices away from their base", StoryGame.Peek(() => game.Session.MarketStatus(new("world")))?.Quotes.Sum(q => Math.Abs(q.CurrentPrice - q.BasePrice)) ?? 0);
            if (StoryGame.Peek(() => game.Session.LifecycleStatus(new())) is { } life) Add("people who died", life.Actors.Count(a => a.Status == "deceased"));
        })], (step, answer) =>
        {
            told?.Invoke(step, answer);
            Add(answer.Accepted ? "calls that worked" : "calls that were refused", 1);
            if (answer.Worked) worked.Add(step.Op);
            if (answer.Worked && IsTrade(step)) Add("trades", 1);
            if (step.Op != "advanceAutonomy" || !answer.Accepted) return;
            foreach (var e in answer.Result!["events"]!.AsArray())
            {
                string kind = (string)e!["kind"]!;
                if (kind is "idle" or "awaiting") continue;
                Add("people: " + kind, 1);
                acts.Add(Act(e.AsObject()));
            }
        });
        return new(sums, All(acts), worked);
    }

    // Each time the game has caught up, however many calls it takes to get there. In a village that's every fifth tick.
    private sealed class Hungry(string[] people, Action<string> count) : StoryRule
    {
        internal override string Name => "none";
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (step.Op != "advanceAutonomy" || !answer.Accepted || !(bool)answer.Result!["caughtUp"]!) return;
            foreach (string who in people)
                foreach (var level in StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels ?? []) if (level.Level == 0) count(level.NeedId);
        }
    }

    /// <summary>An order only counts once it has arrived.</summary>
    internal static bool IsTrade(Step step) => step.Op == "marketTrade" || step.Op == "trade" && (string?)step.Data["kind"] is "barter" or "deliver";

    internal static string All(IEnumerable<string> acts) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join(' ', acts))));

    /// <summary>Who does what, when and where, and where they're heading. Tokens and other names for the same thing don't count.</summary>
    internal static string Act(System.Text.Json.Nodes.JsonObject life) =>
        string.Join('/', life["tick"], life["kind"], life["actorId"], life["siteId"], life["step"]?["actionId"], life["step"]?["targetId"], life["step"]?["destination"]);

    private sealed class AtTheEnd(Action<StoryGame> look) : StoryRule
    {
        internal override string Name => "none";
        internal override void End(StoryGame game) => look(game);
    }
}
