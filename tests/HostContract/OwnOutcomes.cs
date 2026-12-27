#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// #404: when a compact save drops an outcome the engine recorded itself, only the count stays. What a host reported keeps a fingerprint.
/// </summary>
internal static class OwnOutcomesContract
{
    private const int Kept = 8;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = "br2", bool chronicle = false) =>
        new(1, "outcomes", ["actorIds", "opportunities", "actionOutcomes", "witnesses", "significantEvents"], chronicle ? ["identity", "behavior", "memory", "chronicle"] : ["identity", "behavior", "memory"])
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new(RetainObservations: Kept) : null
        };

    private static EngineSession Town(string slot, int people, string? encoding = "br2", bool chronicle = false)
    {
        var game = EngineSession.Connect(Manifest(encoding, chronicle), slot);
        game.DefineNeed(new("food", 100, 0));
        game.DefineResource(new("bread", 1_000_000));
        game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 1)]));
        game.SupplyTarget(new("table", "bread", 1_000_000, 1));
        for (int i = 0; i < people; i++)
        {
            game.BindActor(new($"p{i}", $"p{i}", "person", Capabilities: ["witness"]));
            game.AddNeed(new($"p{i}", "food", 0));
        }
        return game;
    }

    private static string Decide(EngineSession game, string who, long turn) =>
        game.ChooseAction(new(who, turn, 2 * turn, [new("table", 0)])).Intent!.IntentId;

    /// <summary>Everybody acts once per turn. It mostly doesn't work out, so nobody is ever full.</summary>
    private static void Live(EngineSession game, int people, int from, int to)
    {
        for (int turn = from; turn < to; turn++)
        {
            string[] intents = [.. Enumerable.Range(0, people).Select(i => Decide(game, $"p{i}", turn))];
            for (int i = 0; i < people; i++) game.ResolveAction(new($"p{i}", intents[i], 2 * turn + 1, turn % 50 == 0));
        }
    }

    private static JsonObject Memory(string slot) => SaveEdits.Read(slot)["memory"]!.AsObject();
    private static JsonObject Fingerprints(string slot) => Memory(slot)["compacted"]!["foldedHashes"]!.AsObject();
    private static int Folded(string slot) => (int)Memory(slot)["compacted"]!["foldedCount"]!;
    private static string[] Own(string slot) => [.. (Memory(slot)["ownOutcomes"]?.AsArray() ?? []).Select(x => (string)x!)];
    private static string[] Events(string slot) => [.. Memory(slot)["events"]!.AsArray().Select(x => (string)x!["eventId"]!)];

    private static void Again(ref EngineSession game, string slot, bool chronicle = false)
    {
        game.Save();
        game.Dispose();
        game = EngineSession.Connect(Manifest(chronicle: chronicle), slot);
    }

    private static void StopsGrowing(string root)
    {
        string slot = Path.Combine(root, "town.sim");
        const int people = 10;
        var game = Town(slot, people);
        var sizes = new List<long>();
        int turn = 1;
        foreach (int until in new[] { 101, 201, 401, 801 })
        {
            Live(game, people, turn, until);
            turn = until;
            Again(ref game, slot);
            sizes.Add(new FileInfo(slot).Length);
            int all = people * (until - 1);
            Require(Events(slot).Length == people * Kept && Folded(slot) == all - people * Kept, $"{all} outcomes: {Events(slot).Length} kept and {Folded(slot)} folded.");
            Require(Fingerprints(slot).Count == 0 && Own(slot).SequenceEqual(Events(slot)), $"{all} outcomes: {Fingerprints(slot).Count} fingerprints, {Own(slot).Length} known as the engine's.");
            Require(game.ReadStats().Epoch!.FoldedObservations == Folded(slot), "sessionStats must count them all.");
            for (int i = 0; i < people; i++) Require(game.Recall($"p{i}", 256).Length == Kept, "Everyone keeps their latest memories.");
        }
        game.Dispose();
        Require(sizes[^1] < sizes[0] * 1.05, $"Eight times as many outcomes, and the save grows: {string.Join(", ", sizes)} bytes.");
    }

    // While memory is switched off its entries wait in the save. They must still be known as the engine's afterwards.
    private static void SwitchedOff(string root)
    {
        foreach (string? encoding in new[] { "br2", null, "br1" })
        {
            string slot = Path.Combine(root, $"off-{encoding ?? "plain"}.sim");
            var on = Manifest(encoding);
            var off = on with { Enable = [.. on.Enable.Where(m => m != "memory")] };
            var game = Town(slot, 2, encoding);
            Live(game, 2, 1, 21);
            game.Configure(off);
            game.Configure(on);
            Live(game, 2, 21, 41);
            game.Configure(off);
            game.Save();
            Require(Events(slot).Length == 80 && Own(slot).SequenceEqual(encoding == "br2" ? Events(slot) : []), $"{encoding ?? "plain"}: {Own(slot).Length} of 80 are known as the engine's while memory is off.");
            game.Dispose();
            game = EngineSession.Connect(off, slot);
            game.Configure(on);
            Live(game, 2, 41, 61);
            game.Save();
            game.Dispose();
            if (encoding == "br2")
                Require(Folded(slot) == 120 - 2 * Kept && Fingerprints(slot).Count == 0 && Own(slot).SequenceEqual(Events(slot)), $"{Fingerprints(slot).Count} fingerprints after memory was off.");
            else Require(Events(slot).Length == 120 && Memory(slot)["ownOutcomes"] == null, "Other formats keep everything and say nothing.");
            using (EngineSession.Connect(on, slot)) { }
        }
    }

    private static void Reports(string root)
    {
        string slot = Path.Combine(root, "reports.sim");
        var game = Town(slot, 1);
        // The host may use any ID, also one that looks like an outcome, and even the one the engine is about to use.
        string next = Decide(game, "p0", 1);
        Observation[] reports = [new("fire", 2, "The mill burned down.", ["p0"]), new("behavior/mine", 2, "I ate.", ["p0"], "table", "behavior", "eat"), new($"behavior/{next}", 2, "I ate already.", ["p0"], "table", "behavior", "eat")];
        foreach (var report in reports) Require(game.Observe(report), "Setup: a new report.");
        game.ResolveAction(new("p0", next, 3, true));
        Again(ref game, slot);
        Require(Own(slot).SequenceEqual([$"behavior/{next}/1"]) && Events(slot).Length == 4, $"Only the engine's own outcome is marked: {string.Join(", ", Own(slot))}");
        Live(game, 1, 2, 30);
        for (int i = 0; i < 3; i++)
        {
            Again(ref game, slot);
            Require(Fingerprints(slot).Select(h => h.Key).Order(StringComparer.Ordinal).SequenceEqual(reports.Select(r => r.EventId).Order(StringComparer.Ordinal)), $"Reports keep their fingerprint: {string.Join(", ", Fingerprints(slot).Select(h => h.Key))}");
            Require(Folded(slot) == 32 - Kept, $"The count has everything: {Folded(slot)}.");
            foreach (var report in reports)
            {
                Require(!game.Observe(report), $"{report.EventId}: a repeated report must be recognized.");
                try { game.Observe(report with { Text = "Something else." }); }
                catch (InvalidOperationException) { continue; }
                throw new Exception($"{report.EventId}: a changed report must be refused.");
            }
        }
        // As documented: an outcome that is gone is gone, also its ID.
        Require(game.Observe(new($"behavior/{next}/1", 90, "Again?", ["p0"])), "The ID of a dropped outcome is free again.");

        // When news has pushed out every outcome, there's nothing left to list.
        for (int i = 1; i < Kept; i++) game.Observe(new($"news{i}", 90 + i, "News.", ["p0"]));
        Again(ref game, slot);
        Require(!Memory(slot).ContainsKey("ownOutcomes") && Events(slot).Length == Kept, "Without outcomes the save has no list of them.");
        game.Dispose();
    }

    private static void Discoveries(string root)
    {
        // The engine writes other entries too, such as what somebody found out or was taught. They keep their fingerprint.
        string[] people = ["ann", "ben"];
        string slot = Path.Combine(root, "ore.sim");
        var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("drive", 10_000, 0));
        game.DefineResource(new("ore", 10_000));
        game.DefineAction(new("smelt", 1, "ore", 1, 1, [new("drive", 20)]));
        game.SupplyTarget(new("ore1", "ore", 10_000, 1));
        game.SetupAutonomy(new([new("hall", [], ["ore1"])], Trials: [new TrialLaw("ore", 37, 1)], Execution: "host"));
        foreach (string id in people)
        {
            game.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            game.AddNeed(new(id, "drive", 100));
            game.EnrollActor(new(id, "hall"));
        }
        for (int guard = 0; game.ReadAutonomy(new()).Tick < 100; guard++)
        {
            Require(guard < 2_000, "Setup: time must pass.");
            var busy = people.Select(p => (p, Mind: game.ReadAutonomy(new(p)).Actor!)).Where(a => a.Mind.Waiting).ToArray();
            foreach (var (who, mind) in busy) game.RespondAutonomy(new(who, mind.Step!.Token, true));
            var now = game.ReadAutonomy(new());
            if (busy.Length == 0) game.AdvanceAutonomy(new(Math.Min(100, now.NextTick ?? 100), 64, now.Batch + 1));
        }
        string[] found = [.. people.SelectMany(p => game.Recall(p, 256)).Select(r => r.EventId).Where(id => !id.StartsWith("behavior/", StringComparison.Ordinal)).Distinct()];
        Require(found.Any(id => id.StartsWith("discovery/", StringComparison.Ordinal)), "Setup: somebody found out how to do it.");
        Again(ref game, slot);
        game.Dispose();
        Require(Own(slot).Length == Events(slot).Length && Fingerprints(slot).Select(h => h.Key).Order(StringComparer.Ordinal).SequenceEqual(found.Order(StringComparer.Ordinal)), $"All but outcomes keep their fingerprint: {string.Join(", ", Fingerprints(slot).Select(h => h.Key))}");
    }

    private static void OlderSaves(string root)
    {
        // A save from before says nothing about whose entries they are. They keep a fingerprint, as they did. New ones don't get one.
        string slot = Path.Combine(root, "old.sim");
        var game = Town(slot, 2);
        Live(game, 2, 1, 21);
        game.Save();
        game.Dispose();
        string[] old = Events(slot);
        Require(old.Length == 2 * Kept, "Setup: some are folded.");
        SaveEdits.Open(Manifest(), slot, x =>
        {
            var memory = x["memory"]!.AsObject();
            memory.Remove("ownOutcomes");
            var hashes = memory["compacted"]!["foldedHashes"]!.AsObject();
            for (int i = (int)memory["compacted"]!["foldedCount"]!; i > 0; i--) hashes[$"behavior/old{i}"] = new string('a', 32);
        }, opened =>
        {
            Live(opened, 2, 21, 61);
            opened.Save();
            string later = Directory.GetFiles(root, "old.sim.*.edit.sim").Single();
            Require(Folded(later) == 120 - 2 * Kept, $"Setup: {Folded(later)} folded.");
            string[] expected = [.. old, .. Enumerable.Range(1, 40 - 2 * Kept).Select(i => $"behavior/old{i}")];
            Require(Fingerprints(later).Select(h => h.Key).Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)), "Every fingerprint an older save has or would have made must stay, and no new one may come.");
            Require(Own(later).SequenceEqual(Events(later)), "New outcomes are marked.");
        });

        // A world that changes from plain to br2 is the same case.
        string plain = Path.Combine(root, "plain.sim");
        foreach (string? encoding in new[] { null, "br1" })
        {
            File.Delete(plain);
            using (var first = Town(plain, 1, encoding))
            {
                Live(first, 1, 1, 21);
                first.Save();
                Require(!Memory(plain).ContainsKey("ownOutcomes") && !Memory(plain).ContainsKey("compacted"), "Only a compact save says whose entries they are.");
            }
            SaveEdits.Refuse(Manifest(encoding), plain, "epoch", x => x["memory"]!["ownOutcomes"] = new JsonArray(Events(plain)[0]));
            using var packed = EngineSession.Connect(Manifest(), plain);
            packed.Save();
            Require(Fingerprints(plain).Count == 20 - Kept && Own(plain).Length == 0, $"From {encoding ?? "plain"}: {Fingerprints(plain).Count} fingerprints.");
        }
    }

    private static void Cited(string root)
    {
        // Somebody relies on an outcome, so it stays, and it's still known whose it is.
        string slot = Path.Combine(root, "cited.sim");
        var game = Town(slot, 1, chronicle: true);
        Live(game, 1, 1, 2);
        string first = game.Recall("p0", 1).Single().EventId;
        Require(game.RecordChronicle(new("first", 3, "meal", 50, "The first meal in town.", EvidenceIds: [first])), "Setup: it's cited.");
        Live(game, 1, 2, 40);
        for (int i = 0; i < 2; i++) Again(ref game, slot, chronicle: true);
        Require(Events(slot).Contains(first) && Own(slot).Contains(first) && Events(slot).Length == Kept + 1, $"A cited outcome stays: {string.Join(", ", Events(slot))}");
        Require(Fingerprints(slot).Count == 0, "The others leave nothing.");
        game.Dispose();
    }

    private static void Reopened(string root)
    {
        // Saves are the same whether the world was reopened in between or not.
        string one = Path.Combine(root, "one.sim"), two = Path.Combine(root, "two.sim");
        const int people = 3;
        var random = new Random(404);
        EngineSession running = Town(one, people), reopened = Town(two, people);
        for (int turn = 1; turn < 150;)
        {
            int until = turn + random.Next(1, 12);
            foreach (var game in new[] { running, reopened })
            {
                Live(game, people, turn, until);
                game.Observe(new($"news{turn}", 2 * until, "News.", [.. Enumerable.Range(0, turn % (people + 1)).Select(i => $"p{i}")]));
            }
            turn = until;
            running.Save();
            Again(ref reopened, two);
            Require(JsonNode.DeepEquals(Memory(one), Memory(two)), $"Turn {turn}: the saves differ.");
        }
        running.Dispose();
        reopened.Dispose();
    }

    private static void Forged(string root)
    {
        string slot = Path.Combine(root, "forged.sim");
        using (var game = Town(slot, 2))
        {
            game.Observe(new("fire", 1, "The mill burned down.", ["p0"]));
            game.Observe(new("feast", 1, "Everybody ate.", ["p0", "p1"], "table", "behavior", "eat"));
            Live(game, 2, 1, 5);
            game.Save();
            Require(!Memory(slot).ContainsKey("compacted") && Own(slot).Length == 8, "Setup: nothing folded yet.");
            foreach (var how in Ways())
            {
                foreach (string id in new[] { "fire", "feast", "nobody", Own(slot)[0] })
                    SaveEdits.Refuse(how, slot, "Invalid list of action outcomes", x => x["memory"]!["ownOutcomes"]!.AsArray().Add(id));
                SaveEdits.Refuse(how, slot, "Invalid list of action outcomes", x => x["memory"]!["ownOutcomes"] = new JsonArray());
                SaveEdits.Refuse(how, slot, "A row is empty.", x => x["memory"]!["ownOutcomes"]!.AsArray().Add((JsonNode?)null));
                Damaged(how, slot);
            }
            Live(game, 2, 5, 40);
            game.Save();
        }
        Require(Fingerprints(slot).Count == 2, "Setup: two reports are folded.");
        foreach (var how in Ways())
        {
            SaveEdits.Refuse(how, slot, "Invalid memory epoch compaction metadata", x => Count(x, 1));
            SaveEdits.Refuse(how, slot, "Invalid folded observation fingerprint", x => x["memory"]!["compacted"]!["foldedHashes"]!["fire"] = "no fingerprint");
        }
        SaveEdits.Refuse(Manifest(), slot, "Invalid br2 epoch metadata", x => x["memory"]!["compacted"]!["foldedCount"] = 2);
        SaveEdits.Open(Manifest(), slot, x => Count(x, 2));

        // Even a world with more outcomes than the number can hold can be saved.
        SaveEdits.Open(Manifest(), slot, x => Count(x, int.MaxValue - 3), opened =>
        {
            Live(opened, 2, 40, 60);
            opened.Save();
            string later = Directory.GetFiles(root, "forged.sim.*.edit.sim").Single();
            Require(Folded(later) == int.MaxValue && opened.ReadStats().Epoch!.FoldedObservations == int.MaxValue, $"The count stops at its highest value: {Folded(later)}.");
        });
    }

    // A save says the same whether or not the game that opens it uses memory: nothing damaged may be written back.
    private static HostManifest[] Ways() => [Manifest(), Manifest() with { Enable = ["identity", "behavior"] }];

    /// <summary>Sensors read the memory while a save opens, whether or not either of them is switched on. It has to be checked before that.</summary>
    private static void NextToSensors(string root)
    {
        string slot = Path.Combine(root, "sensors.sim");
        static HostManifest With(params string[] modules) => Manifest() with { Enable = ["identity", "behavior", .. modules] };
        using (var game = Town(slot, 2))
        {
            Live(game, 2, 1, 5);
            game.Configure(With("memory", "sensors"));
            Require(game.SetSensorPolicy(new("watch", 0, StaleAfterTicks: 6)), "Setup: sensors.");
            game.Save();
        }
        Require(SaveEdits.Read(slot)["sensors"] != null && Own(slot).Length == 8, "Setup: a save with both.");
        foreach (var how in new[] { With("memory", "sensors"), With("memory"), With("sensors"), With() })
        {
            SaveEdits.Open(how, slot, x => x["memory"]!["cards"] = new JsonArray(Card(1)));
            Damaged(how, slot);
        }
    }

    private static void Damaged(HostManifest how, string slot)
    {
        foreach (Action<JsonObject> empty in new Action<JsonObject>[]
        {
            m => m["actors"]!.AsArray().Add((JsonNode?)null), m => m["events"]!.AsArray().Add((JsonNode?)null), m => m["cards"] = new JsonArray((JsonNode?)null)
        }) SaveEdits.Refuse(how, slot, "A row is empty.", x => empty(x["memory"]!.AsObject()));
        foreach (Action<JsonObject> damage in new Action<JsonObject>[]
        {
            m => m["actors"]!.AsArray().Add(" "), m => m["events"]![0]!["witnesses"] = new JsonArray("stranger"),
            m => { var twin = m["events"]![0]!.DeepClone(); twin["text"] = "Something else happened."; m["events"]!.AsArray().Add(twin); },
            m => m["events"]![0]!["tick"] = -1, m => m["cards"] = new JsonArray(Card(-1)), m => m["cards"] = new JsonArray(Card(1, "stranger"))
        })
            SaveEdits.Refuse(how, slot, "Invalid memory in checkpoint", x => damage(x["memory"]!.AsObject()));
    }

    private static JsonNode Card(long tick, string about = "p0") =>
        System.Text.Json.JsonSerializer.SerializeToNode(new KnowledgeCard("mill", "lore", "reported", "p0", tick, "Mills grind.", [about]), EngineSession.Json)!;

    private static void Count(JsonObject save, int count)
    {
        save["memory"]!["compacted"]!["foldedCount"] = count;
        save["epoch"]!["foldedObservations"] = count;
    }

    public static void Check(string directory)
    {
        string root = Path.Combine(directory, "own-outcomes");
        Directory.CreateDirectory(root);
        StopsGrowing(root);
        SwitchedOff(root);
        Reports(root);
        Discoveries(root);
        OlderSaves(root);
        Cited(root);
        Reopened(root);
        Forged(root);
        NextToSensors(root);
        Require(ModuleCatalog.Describe().Single(m => m.Id == "memory").MemoryFoldingVersion == 2, "Hosts must be able to see it.");
        Console.WriteLine("PASS: OwnOutcomes (#404)");
    }
}
