#nullable enable
using SocietySim.Hosting;

/// <summary>What fades depends on the world's clock. It has to stay right whichever part of the world is ahead (#442).</summary>
internal static class MemoryClockContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        TheNewestEntryCounts(directory);
        WhatTheInspectorShows(directory);
        Console.WriteLine("PASS: #442 memories fade by the world's clock");
    }

    // The memory is from tick 0 and loses 1 every 10 ticks. The chronicle is ahead of everything else.
    public static void TheNewestEntryCounts(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            foreach (string ahead in new[] { "chronicle", "social" })
            {
                string slot = Path.Combine(directory, $"clock-{encoding}-{ahead}.sim"), world = "clock";
                HostManifest With(params string[] more) => new(1, world, ["actorIds", "witnesses", "significantEvents"], ["identity", "memory", .. more]) { CheckpointEncoding = encoding };
                void Faded(EngineSession game, string when)
                {
                    int? left = game.Recall("ada", 1).Single().EffectiveWeight;
                    Require(left == 90, $"{encoding ?? "plain"}, {ahead} ahead, {when}: {left}, not 90.");
                }
                using (var game = EngineSession.Connect(With("social", "chronicle"), slot))
                {
                    game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                    game.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 10));
                    game.Observe(new("one", 0, "Seen.", ["ada"]) { Weight = 100 });
                    if (ahead == "chronicle")
                    {
                        game.RecordChronicle(new("c1", 100, "fact", 50, "Something happened."));
                        // This one is only written down later.
                        game.RecordChronicle(new("c2", 40, "fact", 50, "Something had happened before."));
                    }
                    else game.RecordSocial(new("s1", 100, "ada", "talk", Value: "on"));
                    Faded(game, "at once");
                    game.Save();
                }
                using (var again = EngineSession.Connect(With("social", "chronicle"), slot))
                {
                    Faded(again, "opened again");
                    again.Configure(With());
                    Faded(again, "without the other modules");
                    again.Save();
                }
                using (var parked = EngineSession.Connect(With(), slot))
                {
                    Faded(parked, "opened without the other modules");
                    parked.Configure(With("social", "chronicle"));
                    Faded(parked, "with them again");
                }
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
        }
    }
}
