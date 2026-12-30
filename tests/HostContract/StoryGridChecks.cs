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
        TheSameStart();
        TheVillageTable();
        TimeAtZero();
        NobodySeesTheShelf();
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
        var hungry = new long[2]; var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>(); int newPrices = 0, noDeal = 0;
        StoryTable.Played Lives(int seed, bool fails, params string[] gone)
        {
            var acts = new List<string>(); var starving = new Starving(new StoryVillage(seed, fails).People); bool? sold = null;
            var life = StoryTable.Village(seed, fails, [.. gone.SelectMany(StoryTable.Gone)], (step, answer) =>
            {
                // Whatever is sold goes on the shelf, and nothing else.
                bool fills = step.Op == "supplyTarget" && (int)step.Data["revision"]! > 1;
                if (sold != null && fills != sold) wrong.Enqueue($"{(sold == true ? "Sold, and it isn't on the shelf" : "Not sold, and it's on the shelf")}: {step.Op}");
                sold = step.Op == "marketTrade" ? answer.Worked : null;
                if (step.Op == "defineAction" && (int)step.Data["version"]! > 1 && answer.Worked) Interlocked.Increment(ref newPrices);
                if (step.Op == "marketTrade" && answer.Text.Contains("Active boycott", StringComparison.Ordinal)) Interlocked.Increment(ref noDeal);
                // A price can't change while somebody is eating, and nobody buys from somebody they have nothing to do with. The game takes both as they come. Everything else has to be right.
                if (!answer.Accepted && !answer.Text.Contains("Action has pending intents.", StringComparison.Ordinal) && !answer.Text.Contains("Active boycott or ostracism blocks market trade.", StringComparison.Ordinal)) wrong.Enqueue($"{step.Op}: {answer.Text}");
                if (answer.Accepted && step.Op == "advanceAutonomy") acts.AddRange(answer.Result!["events"]!.AsArray().Where(e => (string?)e!["kind"] is not ("idle" or "awaiting")).Select(e => StoryTable.Act(e!.AsObject())));
            }, () => starving);
            if (life.Sums.GetValueOrDefault("times food was at 0") != starving.Times) throw new Exception($"Village {seed}: {life.Sums.GetValueOrDefault("times food was at 0")} times without food, and it was {starving.Times}.");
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
        if (newPrices == 0 || noDeal == 0) throw new Exception($"A meal has a new price {newPrices} times, and somebody doesn't deal with the shopkeeper {noDeal} times.");
    }

    // Whichever module is gone, the same village starts with the same calls, except for those that belong to what's gone.
    private static void TheSameStart()
    {
        var owns = ModuleCatalog.Describe().ToDictionary(s => s.Id, s => s.Operations, StringComparer.Ordinal);
        string[] Start(int seed, params string[] gone)
        {
            var calls = new List<string>(); bool begun = false; string[] without = [.. gone.SelectMany(StoryTable.Gone)], left = [.. without.SelectMany(m => owns[m])];
            StoryTable.Village(seed, false, [.. without], (step, _) => { begun |= step.Op == "advanceAutonomy"; if (!begun) calls.Add($"{step.Op} {System.Text.RegularExpressions.Regex.Replace(step.Data.ToJsonString(), "\"([a-z]+)-[0-9]+\"", "$1")}"); }, null, 5);
            return calls.Count > 0 && !calls.Any(c => left.Contains(c.Split(' ')[0])) ? [.. calls] : throw new Exception($"Village {seed} without {string.Join(", ", without)} still uses it.");
        }
        for (int seed = 0; seed < 5; seed++)
        {
            string[] all = Start(seed);
            foreach (string module in StoryVillage.Modules.Where(m => m is not ("identity" or "behavior")))
            {
                string[] left = [.. StoryTable.Gone(module).SelectMany(m => owns[m])];
                if (!Start(seed, module).SequenceEqual(all.Where(c => !left.Contains(c.Split(' ')[0])))) throw new Exception($"Village {seed} is another one without {module}.");
            }
        }
    }

    // The table of the villages says what comes out if they're played one by one.
    private static void TheVillageTable()
    {
        const int From = 24, Many = 12; var differ = new List<int>();
        foreach (bool fails in new[] { false, true })
        {
            string grid = StoryGrid.DrawVillages(["affect"], From, From + Many, fails);
            var lives = new (StoryTable.Played With, StoryTable.Played Without)[Many];
            Parallel.For(0, Many, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => lives[i] = (StoryTable.Village(From + i, fails, []), StoryTable.Village(From + i, fails, ["affect"])));
            int other = lives.Count(l => l.With.Acts != l.Without.Acts); differ.Add(other);
            if (Field(grid, "affect", "Act differently") != other.ToString() || other is 0 or Many) throw new Exception($"In {other} villages people act differently:\n{grid}");
        }
        if (differ[0] == differ[1]) throw new Exception($"Setup: it has to make a difference that the field fails, or nobody would notice that the wrong villages are shown. {differ[0]} each.");
        // Markets make everybody needier here, and nothing in the engine does that. So it's less without them, and the economy by itself has nothing to do with it.
        string rows = StoryGrid.DrawVillages(["economy"], 0, Many, false, () => new Needier("markets"), 100);
        if (Field(rows, "economy", "Low needs") != "less" || Row(rows, "`economy` by itself").Any(f => f is "more" or "less") || Field(rows, "economy", "Trades") != "") throw new Exception($"It's the markets:\n{rows}");
        // Nobody is needy any more when it's over. So only what's counted on the way shows it.
        string way = StoryGrid.DrawVillages(["markets"], 0, Many, false, () => new Needier("markets", early: true), 100);
        if (Field(way, "markets", "Time at 0") != "less" || Field(way, "markets", "Empty needs") != "." || Field(way, "markets", "Low needs") != ".") throw new Exception($"It was on the way:\n{way}");
        try { StoryGrid.DrawVillages(["social", "sensors"], 0, 1, false); } catch (ArgumentException) { return; }
        throw new Exception("Villages have no sensors.");
    }

    // In random worlds the game often needs several calls to catch up. Only the last one of them counts.
    private static void TimeAtZero()
    {
        int behind = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            string[] people = new StoryWriter(seed, with: "social").People; var rules = new List<Starving>();
            Func<StoryRule> also = () => { rules.Add(new Starving(people, null)); return rules[^1]; };
            var (with, without) = StoryTable.Both(seed, "social", StoryTable.Gone("social"), true, also);
            foreach (var (life, own) in new[] { (with, rules[0]), (without, rules[1]) })
                if (life.Sums.GetValueOrDefault("times a need was at 0") != own.Times) throw new Exception($"World {seed}: a need was at 0 {life.Sums.GetValueOrDefault("times a need was at 0")} times, and it was {own.Times}.");
            behind += rules.Sum(r => r.Behind);
        }
        if (behind == 0) throw new Exception("Setup: some calls have to stop before the game has caught up.");
    }

    // Without behavior nobody can see what's left on the shelves. That's no shortage, so it doesn't make anything dearer.
    private static void NobodySeesTheShelf()
    {
        long Away(params string[] gone) => Enumerable.Range(0, 3).Sum(seed => StoryTable.Village(seed, true, [.. gone.SelectMany(StoryTable.Gone)]).Sums.GetValueOrDefault("prices away from their base"));
        if (Away() == 0 || Away("behavior") != 0) throw new Exception($"Prices are {Away()} away from their base, and {Away("behavior")} if nobody sees the shelves.");
    }

    private sealed class Starving(string[] people, string? need = "food") : StoryRule
    {
        internal long Times; internal int Behind;
        internal override string Name => "starving";
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            if (step.Op != "advanceAutonomy" || !answer.Accepted) return;
            if (!(bool)answer.Result!["caughtUp"]!) { Behind++; return; }
            foreach (string who in people) Times += StoryGame.Peek(() => game.Session.ReadBehavior(new(who)))?.Levels?.Count(l => l.Level == 0 && (need == null || l.NeedId == need)) ?? 0;
        }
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

    /// <param name="early">Only up to tick 50. After that everybody has all they need, whichever module there is.</param>
    private sealed class Needier(string module, bool bothWays = false, bool early = false) : StoryRule
    {
        private HostManifest world = null!;
        private int times;
        internal override string Name => "needier";
        internal override void Begin(HostManifest manifest) => world = manifest;
        internal override void After(Step step, Answer answer, StoryGame game)
        {
            bool late = early && game.Now > 50;
            if (!world.Enable.Contains(module) && !late || !game.Lives || ++times % 5 != 0) return;
            bool fill = late || bothWays && world.World.Sum(c => c) % 2 == 0;
            var most = game.Session.DescribeBehavior().Needs.ToDictionary(n => n.NeedId, n => n.Capacity);
            foreach (var who in StoryGame.Peek(() => game.Session.ReadAutonomyStatuses())?.Actors ?? [])
                foreach (var need in StoryGame.Peek(() => game.Session.ReadBehavior(new(who.ActorId)))?.Levels ?? [])
                    if (need.Level != (fill ? most[need.NeedId] : 0)) StoryGame.Peek(() => (object)game.Session.ReportNeedDelta(new(world.World, $"needier-{times}-{who.ActorId}-{need.NeedId}", who.ActorId, need.NeedId, (fill ? most[need.NeedId] : 0) - need.Level, game.Now, "game", "test")));
        }
    }
}
