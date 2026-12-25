#nullable enable
using SocietySim.Hosting;

/// <summary>What fades depends on the world's clock. It has to stay right whichever part of the world is ahead (#442).</summary>
internal static class MemoryClockContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        TheNewestEntryCounts(directory);
        EveryModuleCounts(directory);
        MemoriesCount(directory);
        WhatTheInspectorShows(directory);
        CardsDontCount(directory);
        AFrameCounts(directory);
        Console.WriteLine("PASS: #442 memories fade by the world's clock");
    }

    // The memory is from tick 0 and loses 1 every 10 ticks. The chronicle is ahead of everything else.
    public static void TheNewestEntryCounts(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            foreach (string ahead in new[] { "chronicle", "social", "contest", "household", "report" })
            {
                string slot = Path.Combine(directory, $"clock-{encoding}-{ahead}.sim"), world = "clock";
                string[] rest = ["social", "chronicle", "law"];
                HostManifest With(params string[] more) => new(1, world, ["actorIds", "witnesses", "significantEvents", "incidentReports", "ruleDefinitions"], ["identity", "memory", .. more]) { CheckpointEncoding = encoding };
                void Faded(EngineSession game, string when)
                {
                    int? left = game.Recall("ada", 1).Single().EffectiveWeight;
                    int? seen = game.InspectActor(new("ada", "actor")).Epistemic.Memories.Single().EffectiveWeight;
                    Require(left == 90 && seen == 90, $"{encoding ?? "plain"}, {ahead} ahead, {when}: {left}, the inspector shows {seen}, not 90.");
                }
                using (var game = EngineSession.Connect(With(rest), slot))
                {
                    foreach (string who in new[] { "ada", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                    game.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 10));
                    game.Observe(new("one", 0, "Seen.", ["ada"]) { Weight = 100 });
                    if (ahead == "chronicle")
                    {
                        game.RecordChronicle(new("c1", 100, "fact", 50, "Something happened."));
                        // This one is only written down later.
                        game.RecordChronicle(new("c2", 40, "fact", 50, "Something had happened before."));
                    }
                    else if (ahead == "contest") game.RecordContest(new("k1", 100, "race", "yard", ["ada", "bob"], ["ada"]));
                    else if (ahead == "household") game.RecordHousehold(new("h1", 100, "home", "form", "ada", "yard"));
                    else if (ahead == "report") game.Report(new("r1", "ada", "yard", "noise", 100));
                    else game.RecordSocial(new("s1", 100, "ada", "talk", Value: "on"));
                    Faded(game, "at once");
                    game.Save();
                }
                using (var again = EngineSession.Connect(With(rest), slot))
                {
                    Faded(again, "opened again");
                    again.Configure(With());
                    Faded(again, "without the other modules");
                    again.Save();
                }
                using (var parked = EngineSession.Connect(With(), slot))
                {
                    Faded(parked, "opened without the other modules");
                    parked.Configure(With(rest));
                    Faded(parked, "with them again");
                }
            }
    }

    // One module at a time is ahead of everything else. Later the world is opened with nothing but memories.
    // Institutions aren't here, because nobody can switch them off once they have records.
    public static void EveryModuleCounts(string directory)
    {
        var ahead = new (string Module, Action<EngineSession> Act)[]
        {
            ("identity", g => g.RecordHousehold(new("e", 100, "home", "form", "ada", "yard"))),
            ("identity", g => g.RecordLifecycle(new("e", 100, "ada", "seed", Stage: "adult"))),
            ("command", g => g.DefineCommandGroup(new("e", 100, "crew", "ada", AffiliationId: "north", Members: [new("ada", "chief")]))),
            ("regions", g => g.DefineRegion(new("e", 100, "valley"))),
            ("sensors", g => g.SetSensorPolicy(new("e", 100, "north", StaleAfterTicks: 5))),
            ("supply", g => g.DefineSupplyNode(new("e", 100, "barn", "depot", "fuel", 0, AffiliationId: "north"))),
            ("queues", g => g.DefineQueueRecipe(new("e", 100, "cloth", "loom", WorkRequired: 2))),
            ("diplomacy", g => g.DefineDiplomaticTreaty(new("e", 100, "peace", "establish", "truce", ["north", "south"]))),
            ("behavior", g =>
            {
                g.SetupAutonomy(new([new("yard", [], [])]));
                g.AdvanceAutonomy(new(100, 512, 1));
            }),
            ("commerce", g => g.Trade(new("e", "stock", "ada", 100, Site: "yard", Good: "flour", Units: 1))),
            ("markets", g => g.ConfigureMarket(new("e", 100, "yard", "flour", 5, 1, 10, 500, 10))),
            ("coalitions", g => g.FormCoalition(new("e", 100, "union", "ada", "guild"))),
            ("affect", g =>
            {
                g.SetMoodPolicy(new(0, BaselineMorale: 50));
                g.AdvanceMood(new(100));
            }),
            ("skills", g => g.SetStartingSkill(new("e", 100, "ada", "sewing", 1, "host"))),
            ("network", g => g.DefineSettlement(new("e", 100, "town"))),
            ("workday", g =>
            {
                foreach (string who in new[] { "ada", "bob" }) g.OpenAccount(new(who, "coin", 50));
                g.SetUpWorkday(new([new("bob", "yard", "bob")], [new("way", "yard", "mill", "flour", "ada", 5, 1, 1, 1, 1, 1)]));
                g.AdvanceWorkday(new(100, 256));
            })
        };
        var needs = ModuleCatalog.Describe().ToDictionary(m => m.Id, m => m.RequiresModules ?? [], StringComparer.Ordinal);
        string[] host = [.. ModuleCatalog.Describe().SelectMany(m => m.Requires).Distinct()];
        foreach (string? encoding in new[] { null, "br1", "br2" })
            for (int i = 0; i < ahead.Length; i++)
            {
                var (module, act) = ahead[i];
                string slot = Path.Combine(directory, $"every-{encoding}-{i}.sim");
                var all = new SortedSet<string>(StringComparer.Ordinal) { "identity", "memory", module };
                for (int before = 0; before != all.Count;)
                {
                    before = all.Count;
                    foreach (string id in all.ToArray()) all.UnionWith(needs[id]);
                }
                HostManifest With(params string[] modules) => new(1, "every", host, modules) { CheckpointEncoding = encoding };
                void Faded(EngineSession game, string when)
                {
                    int? left = game.Recall("ada", 1).Single().EffectiveWeight;
                    Require(left == 90, $"{encoding ?? "plain"}, {module} ({i}) ahead, {when}: {left}, not 90.");
                }
                using (var game = EngineSession.Connect(With([.. all]), slot))
                {
                    foreach (string who in new[] { "ada", "bob" }) game.BindActor(new(who, who, "person", Affiliations: ["north"], Capabilities: ["witness", "paidWork"]));
                    game.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 10));
                    game.Observe(new("one", 0, "Seen.", ["ada"]) { Weight = 100 });
                    act(game);
                    Faded(game, "at once");
                    game.Save();
                }
                using (var parked = EngineSession.Connect(With("memory"), slot))
                {
                    Faded(parked, "with nothing but memories");
                    parked.Save();
                }
                using (var again = EngineSession.Connect(With([.. all]), slot)) Faded(again, "with everything again");
            }
    }

    // The world still knows when something was last seen while nobody can be asked for it.
    public static void MemoriesCount(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            HostManifest With(params string[] more) => new(1, "seen", ["actorIds", "witnesses"], ["identity", .. more]) { CheckpointEncoding = encoding };
            string slot = Path.Combine(directory, $"seen-{encoding}.sim");
            using (var game = EngineSession.Connect(With("memory"), slot))
            {
                game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                game.Observe(new("one", 70, "Seen.", ["ada"]));
                game.Save();
            }
            using var parked = EngineSession.Connect(With(), slot);
            Require(parked.InspectActor(new("ada", "world")).AsOfTick == 70, $"{encoding ?? "plain"}: without memories the clock is {parked.InspectActor(new("ada", "world")).AsOfTick}, not 70.");
        }
    }

    public static void WhatTheInspectorShows(string directory)
    {
        var manifest = new HostManifest(1, "shown", ["actorIds", "witnesses"], ["identity", "memory"]) { CheckpointEncoding = "br2", Compaction = new(0, 1, 1) };
        string slot = Path.Combine(directory, "shown.sim");
        using (var game = EngineSession.Connect(manifest, slot))
        {
            game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            game.SetMemoryPolicy(new(1, RetainWeighty: 1));
            game.Observe(new("big", 1, "Something big.", ["ada"], Kind: "a") { Weight = 100 });
            game.Observe(new("b", 2, "Seen.", ["ada"], Kind: "b"));
            game.Observe(new("c", 3, "Seen.", ["ada"], Kind: "c"));
            game.Save();
        }
        using var again = EngineSession.Connect(manifest, slot);
        foreach (string view in new[] { "actor", "world" })
        {
            var all = again.InspectActor(new("ada", view)).Epistemic;
            Require(all.Memories.Single() is { EventId: "big", Weight: 100 } && all.RoutineSummaries!.Length == 2, $"{view}: {all.Memories.Length} memories, weight {all.Memories.FirstOrDefault()?.Weight}, {all.RoutineSummaries!.Length} summaries.");
            Require(again.InspectActor(new("ada", view, MemoryLimit: 1)).Epistemic.RoutineSummaries!.Length == 1, $"{view}: a limit of 1 shows more than one summary.");
            // It can show more memories than a character has summaries.
            Require(Same(again.InspectActor(new("ada", view, MemoryLimit: 512)).Epistemic.RoutineSummaries!, all.RoutineSummaries), $"{view}: the largest limit shows something else.");
        }
    }

    private static bool Same<T>(T[] a, T[] b) => a.SequenceEqual(b);

    // A card can hold for a day that hasn't come yet. A lesson is something that happens.
    public static void CardsDontCount(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            HostManifest With(params string[] more) => new(1, "cards", ["actorIds", "witnesses"], ["identity", .. more]) { CheckpointEncoding = encoding, Compaction = encoding == "br2" ? new(0, 0, 0) : null };
            string slot = Path.Combine(directory, $"cards-{encoding}.sim");
            void Is(EngineSession game, int weight, string when)
            {
                int? left = game.Recall("ada", 1, orderBy: "weight").Single().EffectiveWeight, seen = game.InspectActor(new("ada", "actor")).Epistemic.Memories.Single(m => m.EventId == "one").EffectiveWeight;
                Require(left == weight && seen == weight, $"{encoding ?? "plain"}, {when}: {left}, the inspector shows {seen}, not {weight}.");
            }
            using (var game = EngineSession.Connect(With("memory", "retrieval"), slot))
            {
                foreach (string who in new[] { "ada", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                game.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 10));
                game.Observe(new("one", 0, "Seen.", ["ada"]) { Weight = 100 });
                game.Learn(new("feast", "lore", "canon", "calendar", 10_000, "The feast is on the last day.", ["bob"]));
                Is(game, 100, "a card for a later day");
                // A fork still starts from the card. Looking at somebody goes by what has happened (#581).
                Require(game.OpenFork().BaseTick == 10_000 && game.InspectActor(new("ada", "world")).AsOfTick == 0, "The fork's clock knows the card, the inspector's doesn't.");
                game.Save();
            }
            using (var again = EngineSession.Connect(With("memory", "retrieval"), slot))
            {
                Is(again, 100, "opened again");
                again.Save();
            }
            using (var parked = EngineSession.Connect(With(), slot))
            {
                Require(parked.OpenFork() is { BaseTick: 10_000 } fork && parked.InspectActor(new("ada", "world")).AsOfTick == 0, $"{encoding ?? "plain"}: without memories the clocks are {parked.InspectActor(new("ada", "world")).AsOfTick} and that of a fork.");
                parked.Configure(With("memory", "retrieval"));
                Is(parked, 100, "with the memories again");
                parked.Learn(new("knot", "lore", "canon", "handbook", 0, "How to tie a knot.", ["bob"]));
                parked.Teach(new("lesson", "bob", "ada", 200, new("lore", "knot")));
                Is(parked, 80, "a lesson");
                parked.Save();
            }
            using (var again = EngineSession.Connect(With("memory", "retrieval"), slot)) Is(again, 80, "a lesson, opened again");
        }
    }

    public static void AFrameCounts(string directory)
    {
        using var game = EngineSession.Connect(new(1, "frame", ["actorIds", "witnesses"], ["identity", "memory"]), Path.Combine(directory, "frame.sim"));
        foreach (string who in new[] { "ada", "bob" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        game.SetMemoryPolicy(new(1, FadePerWindow: 1, FadeWindowTicks: 10));
        game.Observe(new("one", 0, "Seen.", ["ada"]) { Weight = 100 });
        game.ApplyHostFrame(new(50, Observations: [new("two", 50, "Seen.", ["bob"])]));
        Require(game.Recall("ada", 1).Single().EffectiveWeight == 95, $"What a frame brings counts, too: {game.Recall("ada", 1).Single().EffectiveWeight}, not 95.");
    }
}
