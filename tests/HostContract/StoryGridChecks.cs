#nullable enable
using SocietySim.Hosting;

/// <summary>The grid that shows which part changes what (#727) finds a link that's there, and nothing where there's none.</summary>
internal static class StoryGridContract
{
    public static void Check(string directory)
    {
        WhatsMoreThanChance();
        TheSameInBothHalves();
        KeptOrMissed();
        WhatATradeIs();
        SomethingElse();
        EveryModuleCanGo();
        WhatCantBeMeasured();
        WhichWay();
        MadeUpInBoth();
        AFoundLink();
        ByItself();
        BothWays();
        InTheVillages();
        Console.WriteLine("PASS: #727 the grid shows what a module changes");
    }

    // The smallest cases on both sides, worked out by hand: eleven worlds that all go one way happen twice in 2,048 times.
    private static void WhatsMoreThanChance()
    {
        foreach (var (up, down, clear) in new[] { (0, 0, false), (10, 0, false), (11, 0, true), (0, 11, true), (14, 1, true), (13, 1, false), (20, 5, false), (25, 5, true), (5, 25, true), (50, 50, false), (600, 400, true), (520, 480, false) })
            if (StoryGrid.Clear(up, down) != clear) throw new Exception($"{up} up and {down} down: {!clear}");
    }

    // Every other world belongs to the same half. If the halves don't agree, all of them together say nothing.
    private static void TheSameInBothHalves()
    {
        int[] Half(int even, int odd) => [.. Enumerable.Range(0, 60).Select(i => i % 2 == 0 ? even : odd)];
        foreach (var (ways, mark) in new[] { (Half(1, 1), "more"), (Half(-1, -1), "less"), (Half(1, 0), "."), (Half(1, -1), "."), ([.. Half(1, 1), .. Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? 0 : -1)], "more"), ([.. Half(1, 0), .. Enumerable.Range(0, 6).Select(i => i % 2 == 0 ? 0 : -1)], ".") })
            if (StoryGrid.Mark(ways) != mark) throw new Exception($"{string.Join(" ", ways)}: {StoryGrid.Mark(ways)} instead of {mark}");
    }

    private static void KeptOrMissed()
    {
        // A promise from 10 to 20. The other one comes again every 50 ticks, until 175 at the latest.
        Commitment once = new("ada", "job", "guild", 1, "work", 10, 20, 50), often = once with { Period = 50, Until = 175 };
        foreach (var (rule, done, now, kept) in new (Commitment, long?, long, bool?)[]
        {
            (once, null, 15, null), (once, null, 20, null), (once, null, 21, false), (once, 10, 15, true), (once, 10, 90, true), (once with { Active = false }, null, 90, null),
            (often, null, 15, null), (often, null, 21, false), (often, 10, 70, true), (often, 10, 71, false), (often, 60, 71, true), (often, 110, 170, true), (often, 110, 171, false), (often, 160, 400, true), (often, 110, 400, false)
        })
            if (StoryTable.Kept(new(rule, done), now) != kept) throw new Exception($"{rule} done in {done}, at {now}: {StoryTable.Kept(new(rule, done), now)}");
    }

    // Whoever orders something doesn't have it yet.
    private static void WhatATradeIs()
    {
        foreach (var (op, kind, trade) in new[] { ("trade", "buy", false), ("trade", "deliver", true), ("trade", "barter", true), ("trade", "cancel", false), ("marketTrade", "", true), ("recordSocial", "barter", false) })
            if (StoryTable.IsTrade(Step.Of(op, new { kind })) != trade) throw new Exception($"{op} {kind}: {!trade}");
    }

    // Two lives are the same if everybody does the same thing at the same time and place. What a step is called doesn't matter.
    private static void SomethingElse()
    {
        string Act(string change = "", string to = "") => StoryTable.Act(System.Text.Json.Nodes.JsonNode.Parse(
            """{"tick":3,"kind":"act","actorId":"ada","siteId":"well","step":{"token":"7","actionId":"drink","targetId":"water-1","destination":"well"}}""".Replace(change == "" ? "nothing" : change, to, StringComparison.Ordinal))!.AsObject());
        foreach (var (change, to, same) in new[] { ("3", "4", false), ("\"act\"", "\"seek\"", false), ("ada", "bob", false), ("\"siteId\":\"well\"", "\"siteId\":\"home\"", false), ("drink", "wash", false), ("water-1", "water-2", false), ("\"destination\":\"well\"", "\"destination\":\"home\"", false), ("\"7\"", "\"8\"", true) })
            if (Act() == Act(change, to) != same) throw new Exception($"{to} instead of {change}: {Act(change, to)}");
        if (StoryTable.Act(System.Text.Json.Nodes.JsonNode.Parse("""{"tick":3,"kind":"stopped","actorId":"ada","siteId":"well"}""")!.AsObject()) == Act()) throw new Exception("Somebody without a step does the same as somebody with one.");
    }

    // Whatever builds on a module goes with it, and what it did is up to the game then. So each of these worlds opens.
    private static void EveryModuleCanGo()
    {
        foreach (string module in ModuleCatalog.Describe().Select(s => s.Id).Where(m => m is not ("identity" or "behavior")))
            for (int seed = 0; seed < 12; seed++)
            {
                var manifest = StoryTable.Without(new StoryWriter(seed, with: module).Manifest, StoryTable.Gone(module));
                if (manifest.Enable.Contains(module)) throw new Exception($"{module} is still there.");
                try { using var game = EngineSession.Connect(manifest); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { throw new Exception($"World {seed} doesn't open without {module}: {e.Message}"); }
            }
    }

    private static string[] Row(string grid, string module) => [.. grid.Split('\n').Single(r => r.StartsWith($"| {(module.Contains(' ') ? module : $"`{module}`")}", StringComparison.Ordinal) && r.Contains(" by itself", StringComparison.Ordinal) == module.Contains(' ')).Split('|').Select(f => f.Trim())];
    private static string Field(string grid, string module, string head) => Row(grid, module)[Array.IndexOf([.. grid.Split('\n').Single(r => r.StartsWith("| Switched off", StringComparison.Ordinal)).Split('|').Select(f => f.Trim())], head)];

    private static void WhatCantBeMeasured()
    {
        string grid = StoryGrid.Draw(["social", "memory", "identity"], 0, 12);
        if (!grid.Contains("`social` by itself", StringComparison.Ordinal) || StoryGrid.Draw(["sensors"], 0, 1).Contains("by itself", StringComparison.Ordinal)) throw new Exception($"Only what takes others with it has a second line:\n{grid}");
        foreach (string head in new[] { "News heard", "Trust", "Affinity" })
            if (Field(grid, "social", head) != "" || Field(grid, "memory", head) == "") throw new Exception($"{head} can only be measured with social:\n{grid}");
        if (Field(grid, "social", "Deaths") == "" || Field(grid, "identity", "Deaths") != "") throw new Exception($"Nobody is known to have died without identity:\n{grid}");
        if (!Row(grid, "social")[1].Contains("coalitions", StringComparison.Ordinal) || int.Parse(Field(grid, "social", "Used in")) is 0 or > 12) throw new Exception($"What goes with it, and where it did something:\n{grid}");
    }

    // Every other story is made up in the world without the module.
    private static void MadeUpInBoth()
    {
        var first = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        StoryGrid.Draw(["chronicle"], 0, 10, () => new Starts(manifest => first.TryAdd(manifest.World, manifest.Enable.Contains("chronicle"))));
        if (first.Count != 10 || first.Values.Count(with => with) != 5) throw new Exception($"{first.Values.Count(with => with)} of {first.Count} stories are made up in the world with the module.");
    }

    private sealed class Starts(Action<HostManifest> seen) : StoryRule
    {
        internal override string Name => "starts";
        internal override void Begin(HostManifest manifest) => seen(manifest);
    }

    // Whoever plays these worlds lets one person deceive another every now and then as long as there's this module. That can only cost trust, so there's more of it without it.
    // People get on with their lives in all of these worlds, even in those that were made up without that. Only in some of them does anybody trust anybody, so it takes this many to be clear of chance.
    private static void WhichWay()
    {
        foreach (string module in new[] { "chronicle", "behavior" })
        {
            string grid = StoryGrid.Draw([module], 0, 250, () => new Deceit(module));
            if (Field(grid, module, "Trust") != "more") throw new Exception($"There has to be more trust without it:\n{grid}");
        }
    }

    // Whoever plays these worlds makes everybody needier whenever there's a chronicle. Nothing in the engine does that. So only that row may show it, and only in what follows from it.
    private static void AFoundLink()
    {
        string rows = StoryGrid.Draw(["chronicle", "sensors"], 0, 40, () => new Needier("chronicle")), plain = StoryGrid.Draw(["chronicle", "sensors"], 0, 40);
        if (Field(rows, "chronicle", "Empty needs") != "less" || Field(rows, "chronicle", "Low needs") == "more") throw new Exception($"The link isn't found:\n{rows}");
        foreach (var (grid, module) in new[] { (rows, "sensors"), (plain, "sensors"), (plain, "chronicle") })
            if (Row(grid, module).Any(f => f is "more" or "less")) throw new Exception($"There's nothing to find for {module}:\n{grid}");
        if (StoryGrid.Draw(["chronicle"], 0, 40, () => new Needier("chronicle")) != StoryGrid.Draw(["chronicle"], 0, 40, () => new Needier("chronicle"))) throw new Exception("The same worlds give another grid.");
    }

    // Without memory there's no retrieval either. If retrieval is what matters, only the line in which it's gone from both worlds can show that it isn't memory.
    private static void ByItself()
    {
        string grid = StoryGrid.Draw(["memory"], 0, 250, () => new Needier("retrieval"));
        if (Field(grid, "memory", "Empty needs") != "less" || Row(grid, "`memory` by itself").Any(f => f is "more" or "less")) throw new Exception($"It's retrieval and not memory:\n{grid}");
        grid = StoryGrid.Draw(["memory"], 0, 60, () => new Needier("memory"));
        if (Field(grid, "memory", "Empty needs") != "less" || Field(grid, "`memory` by itself", "Empty needs") != "less") throw new Exception($"It's memory:\n{grid}");
    }

    // The same, but in every other world they get less needy from it. That makes a difference in most worlds, and still says nothing about where it leads.
    private static void BothWays()
    {
        string grid = StoryGrid.Draw(["chronicle"], 0, 60, () => new Needier("chronicle", bothWays: true));
        if (Row(grid, "chronicle").Any(f => f is "more" or "less") || int.Parse(Field(grid, "chronicle", "Act differently")) < 20) throw new Exception($"It goes both ways:\n{grid}");
    }

    // In a village everybody lives off what they do. There's enough for everybody until the field is gone, and with fish alone there isn't. The same village lives the same life every time, and it goes on without any of its modules.
    // Two lives count as the same if everybody does the same, whatever the sums say.
    private static void InTheVillages()
    {
        var hungry = new long[2]; var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>();
        StoryTable.Played Lives(int seed, bool fails, params string[] gone)
        {
            var acts = new List<string>();
            var life = StoryTable.Village(seed, fails, [.. gone.SelectMany(StoryTable.Gone)], (step, answer) =>
            {
                // A price can't change while somebody is eating, and nobody buys from somebody they have nothing to do with. The game takes both as they come. Everything else has to be right.
                if (!answer.Accepted && !answer.Text.Contains("Action has pending intents.", StringComparison.Ordinal) && !answer.Text.Contains("Active boycott or ostracism blocks market trade.", StringComparison.Ordinal)) wrong.Enqueue($"{step.Op}: {answer.Text}");
                if (answer.Accepted && step.Op == "advanceAutonomy") acts.AddRange(answer.Result!["events"]!.AsArray().Where(e => (string?)e!["kind"] is not ("idle" or "awaiting")).Select(e => StoryTable.Act(e!.AsObject())));
            });
            if (life.Acts != StoryTable.All(acts)) throw new Exception($"Village {seed}: it doesn't go by what people do.");
            return life;
        }
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => Interlocked.Add(ref hungry[i % 2], Lives(i / 2, i % 2 == 1).Sums.GetValueOrDefault("times food was at 0")));
        if (hungry[1] < 500 || hungry[0] * 10 > hungry[1]) throw new Exception($"Nothing left to eat {hungry[0]} times in the quiet villages, {hungry[1]} times in the others.");
        Parallel.ForEach(StoryVillage.Modules.Where(m => m is not ("identity" or "behavior")).Append(""), new ParallelOptions { MaxDegreeOfParallelism = 4 }, module =>
        {
            var life = module == "" ? Lives(3, true) : Lives(3, true, module);
            if (module == "" ? life.Acts != StoryTable.Village(3, true, []).Acts : life.Sums["people: completed"] < 100) throw new Exception($"Village 3 without {module}: {string.Join(", ", life.Sums)}");
        });
        if (!wrong.IsEmpty) throw new Exception($"{wrong.Count} calls are wrong, such as {wrong.First()}");
    }

    private sealed class Deceit(string module) : StoryRule
    {
        private HostManifest world = null!;
        private int times;
        internal override string Name => "deceit";
        internal override void Begin(HostManifest manifest) => world = manifest;
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (!world.Enable.Contains(module) || !world.Enable.Contains("social") || !game.Lives) return;
            times++;
            if (module == "behavior" ? step.Op != "advanceAutonomy" || !answer.Worked : times % 20 != 0) return;
            string[] people = [.. (StoryGame.Peek(() => game.Session.ReadAutonomyStatuses())?.Actors ?? []).Select(a => a.ActorId).Order(StringComparer.Ordinal)];
            foreach (string who in people.Take(1)) foreach (string other in people.Skip(1)) StoryGame.Peek(() => (object)game.Session.RecordSocial(new($"deceit-{times}-{other}", game.Now, who, "deception", other)));
        }
    }

    private sealed class Needier(string module, bool bothWays = false) : StoryRule
    {
        private HostManifest world = null!;
        private int times;
        internal override string Name => "needier";
        internal override void Begin(HostManifest manifest) => world = manifest;
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (!world.Enable.Contains(module) || !game.Lives || ++times % 5 != 0) return;
            bool fill = bothWays && world.World.Sum(c => c) % 2 == 0;
            var most = game.Session.DescribeBehavior().Needs.ToDictionary(n => n.NeedId, n => n.Capacity);
            foreach (var who in StoryGame.Peek(() => game.Session.ReadAutonomyStatuses())?.Actors ?? [])
                foreach (var need in StoryGame.Peek(() => game.Session.ReadBehavior(new(who.ActorId)))?.Levels ?? [])
                    if (need.Level != (fill ? most[need.NeedId] : 0)) StoryGame.Peek(() => (object)game.Session.ReportNeedDelta(new(world.World, $"needier-{times}-{who.ActorId}-{need.NeedId}", who.ActorId, need.NeedId, (fill ? most[need.NeedId] : 0) - need.Level, game.Now, "game", "test")));
        }
    }
}
