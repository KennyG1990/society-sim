#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Folded need changes are forgotten once their tick is over, so they never fill up a world or its save (#332).</summary>
internal static class NeedChangeRolloverContract
{
    private const int MaxHeld = 65_536, MaxFolded = 1_000_000;
    private const string WrongTick = "Need delta tick must match the behavior clock.", Conflict = "Conflicting need delta", FullTick = "The limit 'needDeltas' is reached: 1065536.",
        Full = "The limit 'needDeltas' is reached: 65536. Set compaction.retainNeedDeltas below 65536 to go on.";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(int? retain, string? encoding = "br2") =>
        new(1, "needs", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new CompactionPolicy(8, 8, 8) { RetainNeedDeltas = retain } : null
        };

    private static EngineSession Start(HostManifest manifest, string slot)
    {
        var game = EngineSession.Connect(manifest, slot);
        game.SetupAutonomy(new([new("home", [], [])], Execution: "host"));
        game.DefineNeed(new("energy", 100, 0));
        game.BindActor(new("ada", "ada", "worker"));
        game.AddNeed(new("ada", "energy", 50));
        return game;
    }

    private static EngineSession Reopen(EngineSession game, HostManifest manifest, string slot)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(manifest, slot);
    }

    private static void To(EngineSession game, long tick) => game.AdvanceAutonomy(new(tick, 64, game.ReadAutonomy(new()).Batch + 1));

    private static NeedDelta Change(string id, long tick, int delta = 1) => new("needs", id, "ada", "energy", delta, tick, "host", "test");

    /// <summary>What the host is told, as one text: applied, repeated or the reason for a refusal.</summary>
    private static string Answer(EngineSession game, NeedDelta change)
    {
        try { return game.ReportNeedDelta(change) ? "applied" : "repeated"; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
    }

    private static void Expect(EngineSession game, NeedDelta change, string expected, string message)
    {
        string got = Answer(game, change);
        Require(got.StartsWith(expected, StringComparison.Ordinal), $"{message} Expected '{expected}', got '{got}'.");
    }

    private static int Energy(EngineSession game) => game.ReadBehavior(new("ada")).Levels!.Single().Level;

    private static JsonObject Saved(string slot) => JsonNode.Parse(RuntimeLongevityContract.ExtractJsonPayload(slot))!["behavior"]!.AsObject();

    private static int Fingerprints(string slot) => Saved(slot)["compactedNeedDeltas"]?["foldedHashes"]!.AsObject().Count ?? 0;

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("long run", LongRun), ("repeats", Repeats), ("one busy tick", OneBusyTick), ("older saves", OlderSaves),
        ("same answers", SameAnswers), ("not folding", NotFolding)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: NeedChangeRollover (#332) folded need changes are forgotten after their tick, and a reopened world gives the same answers.");
    }

    // More changes than a world could take in its lifetime before.
    private static void LongRun(string root)
    {
        const int perTick = 2_000, total = MaxHeld + MaxFolded + 2 * perTick;
        string slot = Path.Combine(root, "needs-long.sim");
        var manifest = Manifest(64);
        var game = Start(manifest, slot);
        try
        {
            for (int i = 0; i < total; i++)
            {
                if (i % perTick == 0) To(game, i / perTick + 1);
                Require(game.ReportNeedDelta(Change($"n{i}", i / perTick + 1, i % 2 == 0 ? 1 : -1)), $"Change {i} was not applied.");
            }
            To(game, total / perTick + 2);
            game = Reopen(game, manifest, slot);
            Require(Energy(game) == 50 && game.ReadStats().Epoch!.FoldedNeedDeltas == total - 64, "Every change must count.");
            Require(Fingerprints(slot) == 0 && new FileInfo(slot).Length < 10_000, "Old changes must leave nothing in the save.");
        }
        finally { game.Dispose(); }
    }

    private static void Repeats(string root)
    {
        const int retain = 4;
        string slot = Path.Combine(root, "needs-repeats.sim");
        var manifest = Manifest(retain);
        var game = Start(manifest, slot);
        try
        {
            void Check(string when)
            {
                int before = Energy(game);
                // Ten changes in tick 1, three in tick 2. The last four are a9 and b0 to b2.
                Expect(game, Change("a8", 1), WrongTick, when + " An old change outside the window is unknown.");
                Expect(game, Change("a9", 1), "repeated", when + " An old change in the window is known.");
                Expect(game, Change("a9", 1, 2), Conflict, when + " A different change under a known ID is a conflict.");
                Expect(game, Change("b0", 2), "repeated", when + " A change of this tick is known.");
                Require(game.ApplyHostFrame(new(2, NeedDeltas: [Change("b0", 2), Change("b2", 2)])).NeedDeltasApplied == 0, when + " A batch must recognise them too.");
                Require(Energy(game) == before, when + " A repeat or a refusal changed the need.");
            }
            To(game, 1);
            for (int i = 0; i < 10; i++) Expect(game, Change($"a{i}", 1), "applied", "Setup.");
            Expect(game, Change("a0", 1), "repeated", "Every change of this tick is known.");
            game = Reopen(game, manifest, slot);
            Require(Fingerprints(slot) == 6, "The save must hold a fingerprint of each change folded in this tick.");
            Expect(game, Change("a0", 1), "repeated", "Every change of this tick is known after reopening.");
            Expect(game, Change("a0", 1, 2), Conflict, "A folded change of this tick still refuses another one with its ID.");

            To(game, 2);
            Expect(game, Change("a0", 1), WrongTick, "A folded change is unknown once its tick is over.");
            for (int i = 0; i < 3; i++) Expect(game, Change($"b{i}", 2), "applied", "Setup.");
            Check("Running.");
            game = Reopen(game, manifest, slot);
            Require(Fingerprints(slot) == 0 && Saved(slot)["needDeltas"]!.AsArray().Count == retain, "The save must hold the window only.");
            Check("Reopened.");

            // A forgotten ID is free for a new change, which is then known like any other.
            Expect(game, Change("a0", 2), "applied", "A forgotten ID must be free.");
            Expect(game, Change("a9", 1), WrongTick, "The window must have moved on.");
            Expect(game, Change("a9", 2), "applied", "An ID that just left the window must be free.");
            Expect(game, Change("a9", 2), "repeated", "The new change must be known.");
            Expect(game, Change("a9", 1), Conflict, "The old change is now a conflict.");
            game = Reopen(game, manifest, slot);
            Expect(game, Change("a9", 2), "repeated", "The new change must be known after reopening.");
        }
        finally { game.Dispose(); }
    }

    // One tick can hold 65,536 changes and a million fingerprints. The next tick starts empty.
    private static void OneBusyTick(string root)
    {
        string slot = Path.Combine(root, "needs-busy.sim");
        var manifest = Manifest(16);
        using (var seed = Start(manifest, slot))
        {
            To(seed, 1);
            for (int i = 0; i < 17; i++) Expect(seed, Change($"s{i}", 1), "applied", "Setup.");
            seed.Save();
        }
        string full = slot + ".full";
        RuntimeLongevityContract.WriteTamperedCheckpoint(full, "br2", slot, save =>
        {
            var folded = save["behavior"]!["compactedNeedDeltas"]!.AsObject();
            var hashes = folded["foldedHashes"]!.AsObject();
            for (int i = hashes.Count; i < MaxFolded - 10; i++) hashes[$"f{i}"] = new string('0', 32);
            folded["foldedCount"] = hashes.Count;
            save["epoch"]!["foldedNeedDeltas"] = hashes.Count;
        });
        var game = EngineSession.Connect(manifest, full);
        try
        {
            const int left = MaxHeld + 10 - 16;
            for (int i = 0; i < left - 1; i++) Require(game.ReportNeedDelta(Change($"b{i}", 1, i % 2 == 0 ? 1 : -1)), $"Change {i} of a busy tick was refused.");
            int before = Energy(game);
            bool refused = false;
            try { game.ApplyHostFrame(new(1, NeedDeltas: [Change("last", 1), Change("last", 1), Change("over", 1)])); }
            catch (InvalidOperationException ex) when (ex.Message == FullTick) { refused = true; }
            Require(refused && Energy(game) == before, "A batch that doesn't fit must be refused as a whole.");
            Require(game.ApplyHostFrame(new(1, NeedDeltas: [Change("last", 1), Change("last", 1)])).NeedDeltasApplied == 1, "The last free place must be usable in a batch.");
            LimitProbe.Room(game, "needDeltas", 0);
            Expect(game, Change("over", 1), FullTick, "A full tick must refuse the next change.");
            Expect(game, Change("s0", 1), "repeated", "A full tick must still know its folded changes.");
            Expect(game, Change("b0", 1), "repeated", "A full tick must still know its held changes.");
            game = Reopen(game, manifest, full);
            LimitProbe.Room(game, "needDeltas", 0);
            Expect(game, Change("over", 1), FullTick, "Reopening must not make room.");

            To(game, 2);
            LimitProbe.Room(game, "needDeltas", MaxHeld + MaxFolded);
            Expect(game, Change("over", 2), "applied", "The next tick must have room.");
            for (int i = 0; i < 1_000; i++) Expect(game, Change($"c{i}", 2, i % 2 == 0 ? 1 : -1), "applied", "The next tick must have room.");
            game = Reopen(game, manifest, full);
            Require(Fingerprints(full) == 1_001 - 16 && new FileInfo(full).Length < 40_000, "The save must hold this tick's fingerprints only.");
        }
        finally { game.Dispose(); }
    }

    // Older engines kept a fingerprint of every folded change.
    private static void OlderSaves(string root)
    {
        string slot = Path.Combine(root, "needs-old.sim");
        var manifest = Manifest(2);
        using (var seed = Start(manifest, slot))
        {
            for (int i = 0; i < 5; i++) Expect(seed, Change($"a{i}", 0), "applied", "Setup.");
            To(seed, 3);
            seed.Save();
        }
        void Edit(string path, Action<JsonObject> change) => RuntimeLongevityContract.WriteTamperedCheckpoint(path, "br2", slot, save => change(save));
        JsonObject Folded(JsonObject save) => save["behavior"]!["compactedNeedDeltas"]!.AsObject();
        void AddHashes(JsonObject save, int count)
        {
            for (int i = 0; i < count; i++) Folded(save)["foldedHashes"]![$"old{i}"] = new string('a', 32);
        }

        string old = slot + ".old";
        Edit(old, save => AddHashes(save, 3));
        var game = EngineSession.Connect(manifest, old);
        try
        {
            Expect(game, Change("old0", 3), Conflict, "An old fingerprint counts until the clock moves on.");
            game = Reopen(game, manifest, old);
            Require(Fingerprints(old) == 3, "Saving in the same tick must keep the old fingerprints.");
            To(game, 4);
            game = Reopen(game, manifest, old);
            Require(Fingerprints(old) == 0 && game.ReadStats().Epoch!.FoldedNeedDeltas == 3, "The next tick must drop them and keep the count.");
            Expect(game, Change("old0", 4), "applied", "The ID of a dropped fingerprint must be free.");
        }
        finally { game.Dispose(); }

        void Refused(string message, Action<JsonObject> change, string expected = "need delta")
        {
            string path = slot + ".forged";
            Edit(path, change);
            try { using var _ = EngineSession.Connect(manifest, path); }
            catch (InvalidDataException ex) when ((ex.InnerException ?? ex).Message.Contains(expected, StringComparison.Ordinal)) { return; }
            throw new Exception(message);
        }
        Refused("More fingerprints than folded changes were accepted.", save => AddHashes(save, 4));
        Refused("Missing fingerprints were accepted.", save => Folded(save).Remove("foldedHashes"), "foldedHashes");
        Refused("A broken fingerprint was accepted.", save => Folded(save)["foldedHashes"]!["old0"] = "zz");
        Refused("A fingerprint of a held change was accepted.", save => Folded(save)["foldedHashes"]!["a4"] = new string('a', 32));
        Refused("A change held twice was accepted.", save => save["behavior"]!["needDeltas"]!.AsArray().Insert(1, save["behavior"]!["needDeltas"]![0]!.DeepClone()));
        // a3 and a4 are both from tick 0.
        void MoveTo1(JsonObject save, int index) => save["behavior"]!["needDeltas"]![index]!["tick"] = 1;
        Refused("Held changes out of order were accepted.", save => MoveTo1(save, 0), "Saved need deltas are out of order.");
        Edit(slot + ".forged", save => MoveTo1(save, 1));
        EngineSession.Connect(manifest, slot + ".forged").Dispose();
        Refused("A count of zero was accepted.", save => { Folded(save)["foldedCount"] = 0; save["epoch"]!.AsObject().Remove("foldedNeedDeltas"); });
        Refused("A count that differs from the summary was accepted.", save => Folded(save)["foldedCount"] = 4, "epoch metadata");
    }

    /// <summary>The rules without any clean-up: a change is known in its own tick and while it is among the last ones kept.</summary>
    private sealed class Rules(int retain)
    {
        private readonly List<NeedDelta> applied = [];
        public long Tick;
        public int Energy = 50;

        public Rules Copy()
        {
            var copy = new Rules(retain) { Tick = Tick, Energy = Energy };
            copy.applied.AddRange(applied);
            return copy;
        }

        public string Answer(NeedDelta change)
        {
            int last = applied.FindLastIndex(a => a.EventId == change.EventId);
            if (last >= 0 && (applied[last].Tick == Tick || last >= applied.Count - retain))
                return applied[last] == change ? "repeated" : Conflict;
            if (change.Tick != Tick) return WrongTick;
            applied.Add(change);
            Energy = Math.Clamp(Energy + change.Delta, 0, 100);
            return "applied";
        }
    }

    // One world is saved and reopened all the time, the other never. Both must follow the rules, so the host can't tell them apart.
    private static void SameAnswers(string root)
    {
        foreach (int retain in new[] { 0, 1, 5, 40 })
        {
            var random = new Random(retain + 7);
            string slotA = Path.Combine(root, $"needs-steady-{retain}.sim"), slotB = Path.Combine(root, $"needs-reopened-{retain}.sim");
            var manifest = Manifest(retain);
            using var steady = Start(manifest, slotA);
            var reopened = Start(manifest, slotB);
            try
            {
                var rules = new Rules(retain);
                var sent = new List<NeedDelta>();
                var seen = new HashSet<string>();
                int made = 0;
                NeedDelta Next()
                {
                    int roll = random.Next(100);
                    if (roll < 60 || sent.Count == 0) return Change($"n{made++}", rules.Tick, random.Next(2) * 2 - 1);
                    var again = sent[^Math.Min(sent.Count, 1 + (int)(Math.Pow(random.NextDouble(), 3) * 3 * (retain + 20)))];
                    return roll < 65 ? again with { Delta = again.Delta + 5 } : roll < 85 ? again with { Tick = rules.Tick } : again;
                }
                for (int i = 0; i < 2_500; i++)
                {
                    int roll = random.Next(100);
                    if (roll < 8) { rules.Tick++; To(steady, rules.Tick); To(reopened, rules.Tick); continue; }
                    if (roll < 11) { reopened = Reopen(reopened, manifest, slotB); continue; }
                    if (roll < 40)
                    {
                        // A batch gives the same answers as its changes one by one, or changes nothing.
                        var batch = Enumerable.Range(0, random.Next(1, 14)).Select(_ => Next()).ToArray();
                        long tick = batch[0].Tick;
                        batch = [.. batch.Where(b => b.Tick == tick)];
                        var after = rules.Copy();
                        var answers = batch.Select(after.Answer).ToArray();
                        string? refusal = answers.FirstOrDefault(a => a is not ("applied" or "repeated"));
                        string expected = refusal ?? $"{answers.Count(a => a == "applied")} applied";
                        foreach (var game in new[] { steady, reopened })
                        {
                            string got;
                            try { got = $"{game.ApplyHostFrame(new(tick, NeedDeltas: batch)).NeedDeltasApplied} applied"; }
                            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { got = ex.Message; }
                            Require(got.StartsWith(expected, StringComparison.Ordinal), $"Step {i}, retain {retain}, batch of {batch.Length}: expected '{expected}', got '{got}' in the {(game == steady ? "steady" : "reopened")} world.");
                        }
                        if (refusal == null)
                        {
                            rules = after;
                            sent.AddRange(batch.Where((_, at) => answers[at] == "applied"));
                        }
                        seen.Add(refusal == null ? "batch" : "refused batch");
                    }
                    else
                    {
                        var next = Next();
                        string expected = rules.Answer(next);
                        Expect(steady, next, expected, $"Step {i}, retain {retain}, steady world.");
                        Expect(reopened, next, expected, $"Step {i}, retain {retain}, reopened world.");
                        seen.Add(expected);
                        if (expected == "applied") sent.Add(next);
                    }
                    Require(Energy(steady) == rules.Energy && Energy(reopened) == rules.Energy, $"Step {i}, retain {retain}: the need is wrong.");
                }
                Require(seen.Count == 6, $"Setup: expected all kinds of answers, got {string.Join(", ", seen)}.");
                steady.Save();
                reopened.Save();
                Require(Saved(slotA).ToJsonString() == Saved(slotB).ToJsonString(), $"The two saves differ with retain {retain}.");
            }
            finally { reopened.Dispose(); }
        }
    }

    // Without the setting, every change is kept and the world fills up as before.
    private static void NotFolding(string root)
    {
        foreach (var (name, manifest) in new[] { ("plain", Manifest(null, null)), ("br1", Manifest(null, "br1")), ("br2", Manifest(null)), ("br2-max", Manifest(MaxHeld)) })
        {
            string slot = Path.Combine(root, $"needs-{name}.sim");
            var game = Start(manifest, slot);
            try
            {
                for (int i = 0; i < MaxHeld; i++)
                {
                    if (i % 10_000 == 0) To(game, i / 10_000 + 1);
                    Require(game.ReportNeedDelta(Change($"n{i}", i / 10_000 + 1, i % 2 == 0 ? 1 : -1)), $"{name}: change {i} was refused.");
                }
                To(game, 50);
                LimitProbe.Room(game, "needDeltas", 0);
                Expect(game, Change("over", 50), Full, $"{name}: a full list must refuse the next change.");
                Expect(game, Change("n0", 1), "repeated", $"{name}: the first change must still be known.");
                game = Reopen(game, manifest, slot);
                Expect(game, Change("n0", 1), "repeated", $"{name}: the first change must still be known after reopening.");
                Expect(game, Change("over", 50), Full, $"{name}: reopening must not make room.");
            }
            finally { game.Dispose(); }
        }
    }
}
