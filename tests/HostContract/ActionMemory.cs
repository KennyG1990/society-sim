#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#369: a host decides which outcomes of ordinary actions people remember.</summary>
internal static class ActionMemoryContract
{
    private static readonly string[] People = ["ann", "bo"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(EngineSession s, ActionMemoryRule rule, string contains)
    {
        string before = JsonSerializer.Serialize(s.ReadBehavior(new()));
        try { s.SetActionMemory(rule); }
        catch (ArgumentException ex)
        {
            Require(ex.Message.Contains(contains, StringComparison.Ordinal), $"Wrong refusal for {rule}: {ex.Message}");
            Require(JsonSerializer.Serialize(s.ReadBehavior(new())) == before, $"A refused {rule} changed something.");
            return;
        }
        throw new Exception($"Expected {rule} to be refused.");
    }

    private static HostManifest Manifest(string world, string? encoding = null, bool memory = true, int? keep = null) =>
        new(1, world, memory ? ["actorIds", "opportunities", "actionOutcomes", "witnesses"] : ["actorIds", "opportunities", "actionOutcomes"],
            memory ? ["identity", "behavior", "memory"] : ["identity", "behavior"])
        { Judgment = "exact",
            CheckpointEncoding = encoding,
            Compaction = keep is int n ? new(RetainObservations: n) : null
        };

    // The ore must be tested to find the setting that works. The bread needs nothing.
    private static EngineSession Town(string world, string? mode = null, string? slot = null, string? encoding = null, int? keep = null,
        bool memory = true)
    {
        var s = EngineSession.Connect(Manifest(world, encoding, memory, keep), slot);
        s.DefineNeed(new("drive", 10_000, 0));
        s.DefineResource(new("ore", 10_000));
        s.DefineResource(new("bread", 10_000));
        s.DefineAction(new("smelt", 1, "ore", 1, 1, [new("drive", 20)]));
        s.DefineAction(new("eat", 1, "bread", 1, 1, [new("drive", 10)]));
        s.SupplyTarget(new("ore1", "ore", 10_000, 1));
        s.SupplyTarget(new("bread1", "bread", 10_000, 1));
        s.SetupAutonomy(new([new("hall", [], ["ore1", "bread1"])], Trials: [new TrialLaw("ore", 37, 1)], Execution: "host"));
        foreach (string id in People)
        {
            s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.AddNeed(new(id, "drive", 100));
            s.EnrollActor(new(id, "hall"));
        }
        if (mode != null) Require(s.SetActionMemory(new(1, mode)), "The first setting must apply.");
        return s;
    }

    // Every fifth step fails.
    private static void Live(EngineSession s, long until, int offset = 0)
    {
        int step = offset;
        for (int guard = 0; guard < 2_000; guard++)
        {
            var now = s.ReadAutonomy(new());
            var pending = People.Select(p => (p, s.ReadAutonomy(new(p)).Actor!)).Where(a => a.Item2.Waiting).ToArray();
            foreach (var (who, mind) in pending) s.RespondAutonomy(new(who, mind.Step!.Token, ++step % 5 != 0));
            if (pending.Length > 0) continue;
            if (now.Tick >= until) return;
            s.AdvanceAutonomy(new(Math.Min(until, now.NextTick ?? until), 64, now.Batch + 1));
        }
        throw new Exception("The town never got there.");
    }

    private static bool Routine(Recollection r) => r.EventId.StartsWith("behavior/", StringComparison.Ordinal) && r.Text.StartsWith("Action ", StringComparison.Ordinal);
    private static bool Failure(Recollection r) => Routine(r) && r.Text.EndsWith("was declined.", StringComparison.Ordinal);
    private static bool Keeps(string mode, Recollection r) => !Routine(r) || mode == "all" || mode == "failed" && Failure(r);

    private static string Minds(EngineSession s) => JsonSerializer.Serialize(People.Select(p => new
    {
        mind = s.ReadAutonomy(new(p)).Actor, body = s.ReadBehavior(new(p)) with { ActionMemory = null }
    }));

    private static void CheckEachModeKeepsWhatItSays()
    {
        using var today = Town("am-modes");
        Live(today, 60);
        var usual = People.ToDictionary(p => p, p => today.Recall(p, 256));
        var all = usual.Values.SelectMany(r => r).ToArray();
        Require(all.Count(r => Routine(r) && !Failure(r)) > 20 && all.Count(Failure) > 5, "Setup: too few ordinary outcomes.");
        Require(all.Any(r => r.Text.Contains("too low", StringComparison.Ordinal)) && all.Any(r => r.Text.Contains("too high", StringComparison.Ordinal)),
            "Setup: the tests must miss both ways.");
        Require(all.Any(r => r.Kind == "discovery") && all.Any(r => r.Kind == "lesson"), "Setup: one must find the setting and tell the other.");
        Require(today.ReadBehavior(new()).ActionMemory == null, "A world that never asked must not show a setting.");

        foreach (string mode in new[] { "all", "failed", "none" })
        {
            using var s = Town("am-modes", mode);
            Live(s, 60);
            Require(s.ReadBehavior(new()).ActionMemory == new ActionMemoryRule(1, mode), "The setting must be readable.");
            foreach (string p in People)
                Require(s.Recall(p, 256).SequenceEqual(usual[p].Where(r => Keeps(mode, r))), $"With '{mode}', {p} remembers the wrong things.");
            // Memory is all it touches: what people learned, chose and got stays the same.
            Require(Minds(s) == Minds(today), $"With '{mode}' people behaved differently.");
        }
    }

    // A host that decides the actions itself uses other calls, but the same rule.
    private static void CheckAHostThatDecidesItself()
    {
        foreach (string mode in new[] { "all", "failed", "none" })
        {
            using var s = EngineSession.Connect(Manifest("am-turns"));
            s.DefineNeed(new("drive", 100, 0));
            s.DefineResource(new("bread", 100));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("drive", 10)]));
            s.SupplyTarget(new("bread1", "bread", 100, 1));
            s.BindActor(new("ann", "ann", "person", Capabilities: ["witness"]));
            s.AddNeed(new("ann", "drive", 10));
            s.SetActionMemory(new(1, mode));
            ActionOutcome Turn(long turn, bool success)
            {
                var choice = s.ChooseAction(new("ann", turn, turn, [new("bread1", 0)]));
                var outcome = new ActionOutcome("ann", choice.Intent!.IntentId, turn + 1, success);
                Require(s.ResolveAction(outcome).State == (success ? "completed" : "declined"), "Setup: the outcome must count.");
                return outcome;
            }
            Turn(1, true);
            Require(s.Recall("ann", 9).Length == (mode == "all" ? 1 : 0), $"'{mode}' and a success.");
            Turn(2, false);
            Require(s.Recall("ann", 9).Length == (mode == "all" ? 2 : mode == "failed" ? 1 : 0), $"'{mode}' and a failure.");

            // Repeating an old answer after a change of mind stores nothing, neither again nor late.
            var last = Turn(3, true);
            int before = s.Recall("ann", 9).Length;
            s.SetActionMemory(new(2, mode == "all" ? "none" : "all"));
            s.ResolveAction(last);
            Require(s.Recall("ann", 9).Length == before, "A repeated outcome must not be stored late.");
        }
    }

    private static void CheckAChangeCountsFromNowOn()
    {
        using var s = Town("am-change");
        Live(s, 30);
        var old = s.Recall("ann", 256);
        Require(old.Any(r => Routine(r) && !Failure(r)), "Setup: ordinary memories first.");
        // This step began before the change and ends after it.
        s.AdvanceAutonomy(new(31, 64, s.ReadAutonomy(new()).Batch + 1));
        Require(People.Any(p => s.ReadAutonomy(new(p)).Actor!.Step != null), "Setup: somebody must be busy.");
        s.SetActionMemory(new(1, "none"));
        Live(s, 45);
        Require(s.Recall("ann", 256).SequenceEqual(old), "Old memories stay and no new ones arrive.");
        s.SetActionMemory(new(2, "all"));
        Live(s, 60);
        var later = s.Recall("ann", 256);
        Require(later.Take(old.Length).SequenceEqual(old) && later.Length > old.Length && later.Skip(old.Length).All(r => r.Tick >= 45),
            "Back on 'all', new outcomes are remembered and the ones in between stay out.");
    }

    private static void CheckRevisions()
    {
        using var s = Town("am-revisions");
        Refused(s, new(0, "none"), "Invalid action memory");
        Refused(s, new(-1, "none"), "Invalid action memory");
        Refused(s, new(1, "some"), "Invalid action memory");
        Refused(s, new(1, "None"), "Invalid action memory");
        Refused(s, new(1, null!), "Invalid action memory");
        Refused(s, new(2, "none"), "Expected next action memory revision");
        Require(s.SetActionMemory(new(1, "none")), "The first revision must apply.");
        Require(!s.SetActionMemory(new(1, "none")), "Repeating it must change nothing.");
        Refused(s, new(1, "failed"), "Expected next action memory revision");
        Refused(s, new(3, "failed"), "Expected next action memory revision");
        Require(s.SetActionMemory(new(2, "failed")), "The next revision must apply.");
        Refused(s, new(1, "none"), "Expected next action memory revision");
        Require(s.SetActionMemory(new(3, "failed")), "A new revision with the same mode is allowed.");
        Require(s.SetActionMemory(new(4, "all")), "Back to the default.");
        Refused(s, new(1, "none"), "Expected next action memory revision");

        using (var fork = s.Fork(new ForkOptions(MaxOperations: 1)))
        {
            Require(fork.SetActionMemory(new(5, "none")), "A fork must be able to try it.");
            bool stopped = false;
            try { fork.SetActionMemory(new(6, "all")); }
            catch (InvalidOperationException) { stopped = true; }
            Require(stopped, "In a fork, the call must count as an operation.");
        }
        Require(s.ReadBehavior(new()).ActionMemory == new ActionMemoryRule(4, "all"), "A fork must not touch the real world.");
    }

    private static void CheckSaves(string root)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"am-{encoding ?? "plain"}.sim");
            using (var s = Town("am-saves", slot: slot, encoding: encoding))
            {
                Live(s, 20);
                s.Save();
            }
            Require(!SaveEdits.Read(slot)["behavior"]!.AsObject().ContainsKey("actionMemory"), "A world that never asked must save as before.");
            using (var s = EngineSession.Connect(Manifest("am-saves", encoding), slot))
            {
                Require(s.ReadBehavior(new()).ActionMemory == null && s.SetActionMemory(new(1, "failed")), "An existing world must be able to start using it.");
                s.Save();
            }
            using (var s = EngineSession.Connect(Manifest("am-saves", encoding), slot))
            {
                Require(s.ReadBehavior(new()).ActionMemory == new ActionMemoryRule(1, "failed"), $"{encoding ?? "plain"} lost the setting.");
                Require(!s.SetActionMemory(new(1, "failed")), "A repeat after reopening must still be recognized.");
                int before = s.Recall("ann", 256).Length;
                Live(s, 40);
                var added = s.Recall("ann", 256).Skip(before).ToArray();
                Require(added.Any(Failure) && added.All(r => Keeps("failed", r)), "The setting must work after reopening.");
            }
            SaveEdits.Refuse(Manifest("am-saves", encoding), slot, "Invalid action memory", x => Rule(x)["mode"] = "some");
            SaveEdits.Refuse(Manifest("am-saves", encoding), slot, "Invalid action memory", x => Rule(x)["revision"] = 0);
            SaveEdits.Open(Manifest("am-saves", encoding), slot, x => x["behavior"]!.AsObject().Remove("actionMemory"),
                s => Require(s.ReadBehavior(new()).ActionMemory == null, "Without the entry it is a world that never asked."));

            // Back on 'all' the entry stays in the save, so the next change still needs the next revision.
            using (var s = EngineSession.Connect(Manifest("am-saves", encoding), slot))
            {
                Require(s.SetActionMemory(new(2, "all")), "Setup: back to 'all'.");
                s.Save();
            }
            using (var s = EngineSession.Connect(Manifest("am-saves", encoding), slot))
            {
                Require(s.ReadBehavior(new()).ActionMemory == new ActionMemoryRule(2, "all"), $"{encoding ?? "plain"} lost the change back to 'all'.");
                Refused(s, new(1, "none"), "Expected next action memory revision");
                int before = s.Recall("ann", 256).Length;
                Live(s, 40);
                Require(s.Recall("ann", 256).Skip(before).Any(r => Routine(r) && !Failure(r)), "Back on 'all', successes are remembered after reopening.");
            }
        }
    }

    private static JsonObject Rule(JsonObject save) => save["behavior"]!["actionMemory"]!.AsObject();

    // The point of it all: with few memories kept, routine actions no longer push out the one that matters.
    private static void CheckTheImportantOneStays(string root)
    {
        foreach (var (mode, stays) in new[] { ("all", false), ("none", true) })
        {
            string slot = Path.Combine(root, $"am-keep-{mode}.sim");
            using (var s = Town("am-keep", mode, slot, "br2", keep: 16))
            {
                Live(s, 20); // The ore is understood by now.
                s.Observe(new("fire", 20, "The mill burned down.", ["ann"]));
                Live(s, 80);
                s.Save();
            }
            using (var s = EngineSession.Connect(Manifest("am-keep", "br2", keep: 16), slot))
                Require(s.Recall("ann", 256).Any(r => r.EventId == "fire") == stays, $"With '{mode}', the fire must {(stays ? "stay" : "be pushed out")}.");
        }
    }

    private static void CheckWithoutMemory()
    {
        using var s = Town("am-off", "none", memory: false);
        Live(s, 20);
        Require(s.ReadBehavior(new()).ActionMemory == new ActionMemoryRule(1, "none"), "Without the memory module the setting waits.");
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior") is { ActionMemoryVersion: 1 } b && b.Operations.Contains("setActionMemory") &&
            ModuleCatalog.Capabilities()["actionMemory"] == new CapabilityInfo("behavior", 1), "The module list must announce it.");
    }

    internal static void Check(string root)
    {
        CheckEachModeKeepsWhatItSays();
        CheckAHostThatDecidesItself();
        CheckAChangeCountsFromNowOn();
        CheckRevisions();
        CheckSaves(root);
        CheckTheImportantOneStays(root);
        CheckWithoutMemory();
        Console.WriteLine("PASS action memory: modes, own turns, changes, revisions, saves, retention, without memory");
    }
}
