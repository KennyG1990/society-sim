#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>What moved somebody stays with them for longer, and nobody else can tell (#442).</summary>
internal static class FeltMemoriesContract
{
    public static void Check(string directory)
    {
        OnlyWhoWasMoved(directory);
        BesideWhatEverybodyKeeps(directory);
        NoLongerMoved(directory);
        HowMuch(directory);
        EvenIfNothingChanges(directory);
        StillAmongTheNewest(directory);
        NewestLeavesRoom(directory);
        NewestStaysOnesOwn(directory);
        RandomWorlds(directory);
        BrokenSaves(directory);
        Console.WriteLine("PASS: FeltMemories (#442)");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest World(int retain, string? encoding = "br2") => new(1, "felt", ["actorIds", "witnesses", "reportIntents"], ["identity", "memory", "social", "affect", "retrieval", "witnessReports"])
        { CheckpointEncoding = encoding, Compaction = encoding == "br2" ? new(retain, 0, 0) : null };

    private static readonly string[] People = ["ann", "bob", "cleo"];

    private static EngineSession Start(HostManifest manifest, string slot)
    {
        var s = EngineSession.Connect(manifest, slot);
        foreach (string who in People) s.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        s.DefineMoodCause(new("shock", -20, 50, "stack", 3));
        s.DefineMoodCause(new("joy", 7, 9, "stack", 3));
        s.SetMoodPolicy(new(0, 60, 10, 10, 1, LossSpread: new("shock", StrangerWeightBps: 5_000)));
        return s;
    }

    private static string Slot(string directory) => Path.Combine(directory, $"{Guid.NewGuid():N}.sim");
    private static string Text(object? value) => JsonSerializer.Serialize(value, EngineSession.Json);

    /// <summary>Everything somebody can find out from their own memories.</summary>
    private static string Mine(EngineSession s, string who, long now, IEnumerable<string> ids)
    {
        string Ask(Func<object?> question)
        {
            try { return Text(question()); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return e.Message; }
        }
        return string.Join("\n", new[]
        {
            Ask(() => s.Recall(who, 256)), Ask(() => s.Recall(who, 256, orderBy: "weight")), Ask(() => s.Recall(who, 2, kind: "a", orderBy: "weight")), Ask(() => s.Recall(who, 256, asOfTick: now / 2)),
            Ask(() => s.RecallSummaries(who, 256)), Ask(() => s.InspectActor(new(who, AsOfTick: now, MemoryLimit: 256)).Truth!.MemoryCount), Ask(() => s.InspectActor(new(who, "actor", AsOfTick: now, MemoryLimit: 256)).Epistemic),
            Ask(() => s.SearchContext(new(who, "text seen", now, Domain: "memory", Limit: 32)))
        }.Concat(ids.Select(id => Ask(() => s.ReadAccount(new(who, now, new("memory", id)))))));
    }

    /// <summary>Two people see the same thing, and it only matters to one of them.</summary>
    private static void OnlyWhoWasMoved(string directory)
    {
        foreach (bool secret in new[] { false, true })
        {
            string slot = Slot(directory);
            var manifest = World(3);
            var s = Start(manifest, slot);
            s.SetMemoryPolicy(new(1, RetainWeighty: 1) { DeriveFromAffect = true });
            s.Observe(new("fall", 1, "The tree fell.", ["ann", "bob"], Site: "yard", Kind: "accident", Subject: "tree"));
            s.RecordMoodCause(new("shocked", 1, "ann", "shock", EvidenceId: "fall", Private: secret));
            for (int i = 0; i < 100; i++) s.Observe(new($"day{i}", 2 + i, "Seen.", ["ann", "bob"], Site: "yard", Kind: "routine"));
            byte[]? saved = null;
            for (int time = 0; time < 3; time++)
            {
                s.Save();
                byte[] file = File.ReadAllBytes(slot);
                s.Dispose();
                s = EngineSession.Connect(manifest, slot);
                var ann = s.Recall("ann", 256, orderBy: "weight");
                Require(ann.Length == 4 && ann[0] is { EventId: "fall", Weight: null, EffectiveWeight: 200 }, $"Ann remembers it first: {Text(ann)}");
                Require(s.Recall("bob", 256) is { Length: 3 } bob && bob.All(m => m.EventId != "fall"), $"Bob has forgotten it: {Text(s.Recall("bob", 256))}");
                Require(s.RecallSummaries("bob").Select(l => (l.Kind, l.Count)).SequenceEqual([("routine", 97L), ("accident", 1L)]), $"Bob only knows that there was one: {Text(s.RecallSummaries("bob"))}");
                Require(s.RecallSummaries("ann").Single() is { Kind: "routine", Count: 97 }, $"For Ann it isn't gone: {Text(s.RecallSummaries("ann"))}");
                Require(s.ReadAccount(new("ann", 200, new("memory", "fall"))).Citation != null && s.ReadAccount(new("bob", 200, new("memory", "fall"))).Citation == null, "Only Ann can tell what happened.");
                try { s.ReportFromMemory(new("report", "bob", "fall")); throw new Exception("Bob reports what he has forgotten."); }
                catch (InvalidOperationException) { }
                Require(!s.Observe(new("fall", 1, "The tree fell.", ["ann", "bob"], Site: "yard", Kind: "accident", Subject: "tree")) && s.Recall("bob", 256).Length == 3, "Told again, it's still the same.");
                // Saving counts how often it was done. Everything else stays the same.
                var now = SaveEdits.Read(slot)["memory"]!.ToJsonString();
                byte[] memory = JsonSerializer.SerializeToUtf8Bytes(now);
                Require(saved == null || saved.AsSpan().SequenceEqual(memory), "Saved again, the memories are different.");
                saved = memory;
                Require(file.Length > 0, "Setup: a save.");
            }
            // It's over once Ann has something heavier, and then nothing is left of it.
            s.Observe(new("wedding", 200, "They married.", ["ann"], Kind: "feast") { Weight = 900 });
            for (int i = 0; i < 3; i++) s.Observe(new($"later{i}", 201 + i, "Seen.", ["ann", "bob"], Site: "yard", Kind: "routine"));
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(manifest, slot);
            Require(s.Recall("ann", 256, orderBy: "weight") is [{ EventId: "wedding" }, ..] left && left.All(m => m.EventId != "fall"), $"Only the heaviest stays: {Text(s.Recall("ann", 256))}");
            Require(s.RecallSummaries("ann").Any(l => l is { Kind: "accident", Count: 1 }) && s.RecallSummaries("bob").Any(l => l is { Kind: "accident", Count: 1 }), "Both know once that there was one.");
            Require(SaveEdits.Read(slot)["memory"] is JsonObject image && !image.ContainsKey("keptFor") && !image.ContainsKey("felt"), "Nothing is left of it in the save.");
            s.Dispose();
        }
    }

    /// <summary>Ann still knows about the fall, and Bob doesn't. Whatever else is kept or used later, it stays like that. It takes no place from what others know, either as something new or as something heavy.</summary>
    private static void BesideWhatEverybodyKeeps(string directory)
    {
        foreach (bool heavy in new[] { false, true })
            foreach (var (moved, again) in new[] { (false, false), (true, false), (true, true) })
            {
                string slot = Slot(directory);
                var manifest = World(heavy ? 0 : 1);
                var s = Start(manifest, slot);
                void Saw(string id, long tick, string[] who, int weight, string kind = "routine") => s.Observe(new(id, tick, "Seen.", who, Kind: kind) { Weight = heavy ? weight : null });
                string Known(string who) => string.Join(" ", s.Recall(who, 256).Select(m => m.EventId).Order(StringComparer.Ordinal));
                string name = $"heavy {heavy}, moved {moved}, again {again}", ann = moved ? "before fall news" : "before news";
                void Reopen(string cleo)
                {
                    s.Save();
                    s.Dispose();
                    s = EngineSession.Connect(manifest, slot);
                    Require((Known("ann"), Known("bob"), Known("cleo")) == (ann, "news", cleo), $"{name}: Ann knows {Known("ann")}, Bob {Known("bob")}, and Cleo {Known("cleo")}.");
                    Require(s.RecallSummaries("bob") is [{ Kind: "accident", Count: 1 }] && s.RecallSummaries("cleo").Length == 0, $"{name}: Bob knows that there was one: {Text(s.RecallSummaries("bob"))}");
                }
                s.SetMemoryPolicy(new(1, RetainWeighty: 1) { DeriveFromAffect = true });
                Saw("before", 4, ["ann", "cleo"], 50);
                Saw("fall", 5, ["ann", "bob"], 100, "accident");
                if (moved) s.RecordMoodCause(new("shocked", 5, "ann", "shock", Strength: -90, EvidenceId: "fall"));
                Saw("news", 6, ["ann", "bob"], 300);
                Reopen("before");
                // Something needs the news from now on, so it no longer counts. For Cleo, there's something else now. So what she saw before stays only because it's next for Ann.
                s.RecordAffect(new("sad", 7, "bob", "hardship", "news"));
                if (again) s.RecordAffect(new("grief", 7, "ann", "hardship", "fall"));
                Saw("other", 7, ["cleo"], 60);
                for (int time = 0; time < 3; time++) Reopen("before other");
                s.Dispose();
            }
    }

    /// <summary>Ann only still knows about the fall because it moved her. When moods no longer give weight, it's worth to her what the host said, like anything else. Bob has something heavier.</summary>
    private static void NoLongerMoved(string directory)
    {
        foreach (int? weight in new int?[] { null, 100 })
        {
            string slot = Slot(directory);
            var manifest = World(0);
            var s = Start(manifest, slot);
            void Reopen()
            {
                s.Save();
                s.Dispose();
                s = EngineSession.Connect(manifest, slot);
                Require(s.Recall("ann", 256).Any(m => m.EventId == "fall") && s.Recall("bob", 256) is [{ EventId: "wedding" }], $"Setup, weight {weight}: Ann knows {Text(s.Recall("ann", 256))}, and Bob {Text(s.Recall("bob", 256))}.");
            }
            s.SetMemoryPolicy(new(1, RetainWeighty: 1) { DeriveFromAffect = true });
            s.Observe(new("fall", 5, "The tree fell.", ["ann", "bob"], Kind: "accident") { Weight = weight });
            s.Observe(new("wedding", 6, "They married.", ["ann", "bob"], Kind: "feast") { Weight = 300 });
            s.RecordMoodCause(new("shocked", 7, "ann", "shock", Strength: -90, EvidenceId: "fall"));
            Reopen();
            s.SetMemoryPolicy(new(2, RetainWeighty: 2));
            s.Observe(new("fair", 8, "They danced.", ["bob"], Kind: "feast") { Weight = 200 });
            s.Observe(new("dance", 8, "They danced.", ["bob"], Kind: "feast") { Weight = 250 });
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(manifest, slot);
            Require(s.Recall("ann", 256).Any(m => m.EventId == "fall") == (weight != null) && s.Recall("bob", 256).All(m => m.EventId is "wedding" or "dance"),
                $"Weight {weight}, it no longer counts what moves her: Ann knows {Text(s.Recall("ann", 256))}, and Bob {Text(s.Recall("bob", 256))}.");
            s.Dispose();
        }
    }

    /// <summary>
    /// The first save keeps the fall for Ann alone, because it moved her. Later it no longer weighs anything. It's still one of her newest two if the host wants to keep two by then,
    /// or if something else is cited, which doesn't take a place. Bob has forgotten it all the same.
    /// </summary>
    private static void StillAmongTheNewest(string directory)
    {
        foreach (bool more in new[] { true, false })
        {
            string slot = Slot(directory);
            var s = Start(World(1), slot);
            s.SetMemoryPolicy(new(1, RetainWeighty: 1, FadePerWindow: 1_000, FadeWindowTicks: 100) { DeriveFromAffect = true });
            s.Observe(new("walk", 4, "They went for a walk.", ["ann", "bob"]));
            s.Observe(new("fall", 5, "The tree fell.", ["ann", "bob"], Kind: "accident"));
            s.Observe(new("feast", 6, "They ate.", ["ann", "bob"], Kind: "feast"));
            s.RecordMoodCause(new("m1", 7, "ann", "shock", EvidenceId: "fall"));
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(World(more ? 2 : 1), slot);
            Require(Text(s.Recall("ann", 256)).Contains("fall") && s.Recall("bob", 256) is [{ EventId: "feast" }], $"Setup: {Text(s.Recall("ann", 256))}, {Text(s.Recall("bob", 256))}");
            if (more) s.Observe(new("later", 500, "Long after that.", ["cleo"]));
            else s.RecordAffect(new("a1", 500, "ann", "recognition", "feast", Intensity: 1));
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(World(more ? 2 : 1), slot);
            string[] ann = [.. s.Recall("ann", 256).Select(m => m.EventId).Order(StringComparer.Ordinal)], bob = [.. s.Recall("bob", 256).Select(m => m.EventId)];
            Require(ann is ["fall", "feast"] && bob is ["feast"], $"{(more ? "two are kept now" : "the feast is cited")}: Ann knows {string.Join(", ", ann)}, and Bob {string.Join(", ", bob)}.");
            s.Dispose();
        }
    }

    /// <summary>What's still among their newest doesn't take the place of something older that has weight.</summary>
    private static void NewestLeavesRoom(string directory)
    {
        string slot = Slot(directory);
        var s = Start(World(1), slot);
        s.SetMemoryPolicy(new(1, RetainWeighty: 2) { DeriveFromAffect = true });
        s.Observe(new("song", 4, "They sang.", ["ann", "bob"], Kind: "song"));
        s.Observe(new("fall", 5, "The tree fell.", ["ann", "bob"], Kind: "accident"));
        s.Observe(new("walk", 6, "They went for a walk.", ["ann", "bob"]));
        s.RecordMoodCause(new("m1", 7, "ann", "joy", EvidenceId: "song"));
        s.RecordMoodCause(new("m2", 7, "ann", "shock", EvidenceId: "fall"));
        string Again(int retain)
        {
            s.Save();
            s.Dispose();
            s = EngineSession.Connect(World(retain), slot);
            return string.Join(" ", s.Recall("ann", 256).Select(m => m.EventId).Order(StringComparer.Ordinal));
        }
        string ann = Again(1);
        Require(ann == "fall song walk", $"Setup: Ann knows {ann}.");
        s.Dispose();
        s = EngineSession.Connect(World(2), slot);
        s.SetMemoryPolicy(new(2, RetainWeighty: 1) { DeriveFromAffect = true });
        ann = Again(2);
        Require(ann == "fall song walk", $"The fall is among her newest two, so the song is the one she keeps for its weight. She knows {ann}.");
        s.Dispose();
    }

    /// <summary>What's still among somebody's newest stays for them alone, and only what they still remember counts. So Bob can't tell whether the fall moved Ann, too.</summary>
    private static void NewestStaysOnesOwn(string directory)
    {
        foreach (bool annToo in new[] { false, true })
            foreach (bool forgotten in new[] { false, true })
            {
                string slot = Slot(directory);
                int keep = forgotten ? 0 : 1;
                var s = Start(World(keep), slot);
                s.SetMemoryPolicy(new(1, RetainWeighty: 1, FadePerWindow: 1_000, FadeWindowTicks: 100) { DeriveFromAffect = true });
                // Either the fall moves both of them, or Bob only keeps the walk before it.
                s.Observe(new(forgotten ? "walk" : "fall", 5, "It happened.", ["ann", "bob"]));
                s.Observe(new(forgotten ? "fall" : "feast", 6, "It happened.", ["ann", "bob"]));
                s.RecordMoodCause(new("m1", 7, "bob", "shock", EvidenceId: forgotten ? "walk" : "fall"));
                s.RecordMoodCause(new("m2", 7, "ann", "shock", EvidenceId: annToo ? "fall" : null, Private: true));
                void Again()
                {
                    s.Save();
                    s.Dispose();
                    s = EngineSession.Connect(World(keep + 1), slot);
                }
                Again();
                s.Observe(new("song", 500, "They sang.", forgotten ? ["cleo"] : ["bob", "cleo"]));
                Again();
                string Knows(string who) => string.Join(" ", s.Recall(who, 256).Select(m => m.EventId).Order(StringComparer.Ordinal));
                string bob = forgotten ? "walk" : "feast song", ann = forgotten ? annToo ? "fall" : "" : annToo ? "fall feast" : "feast";
                Require(Knows("bob") == bob, $"The fall moved Ann {annToo}, forgotten {forgotten}: Bob knows '{Knows("bob")}', not '{bob}'.");
                Require(Knows("ann") == ann, $"The fall moved Ann {annToo}, forgotten {forgotten}: Ann knows '{Knows("ann")}', not '{ann}'.");
                s.Dispose();
            }
    }

    /// <summary>What counts is what the event says, not what it changes: nobody can feel better than well, and a cause of which there can be only so many counts no further.</summary>
    private static void EvenIfNothingChanges(string directory)
    {
        // Without daily mood it's easiest to see how somebody feels.
        using (var s = EngineSession.Connect(World(64), Slot(directory)))
        {
            foreach (string who in People) s.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            Seen(s, "a", "b", "c", "help");
            foreach (string id in new[] { "a", "b", "c" }) s.RecordAffect(new("praise-" + id, 2, "bob", "recognition", id, Intensity: 3));
            string before = Mood(s);
            Require(before == "(0, 0, 0, 100)", $"Setup: {before}");
            s.SupportAffect(new("support", 2, "cleo", "bob", "help", Strength: 3));
            Require(Mood(s) == before && Weight(s, "help") == 630, $"Nobody can feel better: {before} is {Mood(s)}, and the memory weighs {Weight(s, "help")}.");
        }
        using (var s = Start(World(64), Slot(directory)))
        {
            Seen(s, "joy", "calm");
            for (int i = 0; i < 5; i++) s.RecordMoodCause(new($"joy{i}", 2, "bob", "joy", EvidenceId: "joy"));
            Require(Weight(s, "joy") == 350, $"Five times 7 points, although only three count for the mood: {Weight(s, "joy")}.");
            s.DefineMoodCause(new("calm", 4, 9, "replace"));
            for (int i = 0; i < 3; i++) s.RecordMoodCause(new($"calm{i}", 2, "bob", "calm", EvidenceId: "calm"));
            Require(Weight(s, "calm") == 120, $"Three times 4 points, although each takes the place of the last: {Weight(s, "calm")}.");
        }

        static void Seen(EngineSession s, params string[] ids)
        {
            foreach (string id in ids) s.Observe(new(id, 1, "Seen.", ["bob"], Subject: "cleo"));
            s.SetMemoryPolicy(new(1) { DeriveFromAffect = true });
        }
        static int Weight(EngineSession s, string id) => s.Recall("bob", 256).Single(m => m.EventId == id).EffectiveWeight ?? -1;
        static string Mood(EngineSession s)
        {
            var bob = s.AffectStatus(new("bob", AsOfTick: 2)).Actors.Single();
            return $"{(bob.Stress, bob.Grief, bob.Resentment, bob.Morale)}";
        }
    }

    private static void HowMuch(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Slot(directory);
            var manifest = World(64, encoding);
            var s = Start(manifest, slot);
            int Felt(string who, string id, long? at = null) => s.Recall(who, 256, asOfTick: at).Single(m => m.EventId == id).EffectiveWeight ?? -1;
            void Is(int weight, string who, string id, string why, long? at = null) => Require(Felt(who, id, at) == weight, $"{encoding ?? "plain"}, {why}: {Felt(who, id, at)}, not {weight}.");
            foreach (string id in new[] { "a", "b", "c", "d", "e", "f" }) s.Observe(new(id, 1, "Seen.", ["ann", "bob"], Subject: "cleo"));
            s.Observe(new("known", 1, "Seen.", ["ann"]) { Weight = 250 });

            s.SetMemoryPolicy(new(1));
            s.RecordMoodCause(new("m0", 1, "ann", "shock", EvidenceId: "a"));
            Is(0, "ann", "a", "it isn't switched on");
            s.SetMemoryPolicy(new(2) { DeriveFromAffect = true });
            Is(0, "ann", "a", "what came before doesn't count");

            s.RecordMoodCause(new("m1", 2, "ann", "shock", EvidenceId: "a"));
            s.RecordMoodCause(new("m1", 2, "ann", "shock", EvidenceId: "a"));
            Is(200, "ann", "a", "10 for each point, once");
            Is(0, "bob", "a", "not for the other witness");
            s.RecordMoodCause(new("m2", 3, "ann", "joy", EvidenceId: "a"));
            Is(270, "ann", "a", "good and bad add up");
            Is(200, "ann", "a", "as of before the second", 2);
            Is(0, "ann", "a", "as of before both", 1);
            s.RecordMoodCause(new("m3", 3, "ann", "shock", Strength: -90, EvidenceId: "a"));
            Is(1000, "ann", "a", "no more than 1,000");

            s.RecordMoodCause(new("m4", 3, "ann", "shock", EvidenceId: "known"));
            Is(250, "ann", "known", "the heavier one counts");
            s.RecordMoodCause(new("m5", 3, "ann", "joy", EvidenceId: "known"));
            Is(270, "ann", "known", "the heavier one counts, now it's hers");
            s.RecordMoodCause(new("m6", 3, "bob", "joy", EvidenceId: "known"));
            s.RecordMoodCause(new("m7", 3, "bob", "joy", EvidenceId: "nothing"));
            s.RecordMoodCause(new("m8", 3, "bob", "joy"));
            Is(270, "ann", "known", "somebody who wasn't there");

            // The mood that goes with a kind of event changes by fixed amounts, and with the intensity.
            s.RecordAffect(new("f1", 4, "ann", "bereavement", "b", Intensity: 1));
            Is(320, "ann", "b", "stress 8, grief 14, morale 10");
            s.RecordAffect(new("f2", 4, "ann", "insolvency", "c", Intensity: 2));
            Is(440, "ann", "c", "twice stress 12, morale 10");
            s.RecordAffect(new("f3", 4, "ann", "rescue", "d", Intensity: 1));
            Is(260, "ann", "d", "stress 8, grief 4, resentment 4, morale 10, all for the better");
            s.RecordAffect(new("f3", 4, "ann", "rescue", "d", Intensity: 1));
            Is(260, "ann", "d", "told again");
            s.SupportAffect(new("f4", 4, "cleo", "bob", "e", Strength: 2));
            Is(420, "bob", "e", "twice stress 6, grief 5, resentment 4, morale 6");
            Is(0, "ann", "e", "nobody helped Ann");
            s.SupportAffect(new("f5", 9, "cleo", "bob"));

            // Cleo is gone. Both mourn half as much as the full loss, and both saw how it happened.
            s.RecordMoodCause(new("loss", 10, "cleo", "shock", EvidenceId: "f", SpreadByRelation: true));
            Is(100, "ann", "f", "half of 20");
            Is(100, "bob", "f", "half of 20");

            s.Save();
            string before = string.Join("\n", new[] { "ann", "bob" }.Select(w => Text(s.Recall(w, 256)) + Text(s.Recall(w, 256, asOfTick: 3))));
            s.Dispose();
            s = EngineSession.Connect(manifest, slot);
            Require(before == string.Join("\n", new[] { "ann", "bob" }.Select(w => Text(s.Recall(w, 256)) + Text(s.Recall(w, 256, asOfTick: 3)))), $"{encoding ?? "plain"}: opened again, it's different.");
            s.SetMemoryPolicy(new(3, FadePerWindow: 50, FadeWindowTicks: 3) { DeriveFromAffect = true });
            Is(850, "ann", "a", "it fades like any other");
            s.SetMemoryPolicy(new(4) { DeriveFromAffect = false });
            Is(0, "ann", "a", "switched off, it's gone");
            Is(250, "ann", "known", "the host's own stays");
            s.SetMemoryPolicy(new(5) { DeriveFromAffect = true });
            Is(0, "ann", "a", "switched on again, it starts from nothing");
            s.Dispose();
        }
    }

    private sealed class Item(Observation what)
    {
        public Observation What { get; } = what;
        public string[] Who { get; set; } = what.Witnesses;
        public bool Extra { get; set; }
    }

    private sealed record Line(string? Kind, string? Subject, long Count, long First, long Last, string Text);

    /// <summary>The same rules once more, as simple as possible.</summary>
    private sealed class Model(int retain)
    {
        public readonly List<Item> Live = [];
        public readonly HashSet<string> Cited = [];
        public readonly Dictionary<(string Who, string Id), List<(long Tick, int Weight)>> Felt = [];
        public readonly Dictionary<string, List<Line>> Lines = People.ToDictionary(p => p, _ => new List<Line>());
        public MemoryPolicy Policy = new(0);
        public long Now;

        public long Worth(Observation o, string? who, long at)
        {
            long w = o.Weight ?? 0;
            if (who != null && Felt.TryGetValue((who, o.EventId), out var parts)) w = Math.Max(w, Math.Min(1000, parts.Where(p => p.Tick <= at).Sum(p => p.Weight)));
            return w >= Policy.LifetimeFloorWeight || Policy.FadeWindowTicks == 0 ? w : Math.Max(0, w - Math.Max(0, at - o.Tick) / Policy.FadeWindowTicks * Policy.FadePerWindow);
        }

        public Item[] Of(string who) => [.. Live.Where(i => i.Who.Contains(who))];
        public Item[] ByWorth(IEnumerable<Item> from, string? who, long at) => [.. from.OrderByDescending(i => Worth(i.What, who, at)).ThenByDescending(i => i.What.Tick).ThenBy(i => i.What.EventId, StringComparer.Ordinal)];

        public void Feel(string who, string id, int change)
        {
            if (Policy.DeriveFromAffect != true || !Live.Any(i => i.What.EventId == id && i.Who.Contains(who))) return;
            if (!Felt.TryGetValue((who, id), out var parts)) Felt.Add((who, id), parts = []);
            parts.Add((Now, change * 10));
        }

        public void Set(MemoryPolicy policy)
        {
            Policy = policy;
            if (policy.DeriveFromAffect != true) Felt.Clear();
            Trim();
        }

        public void Fold()
        {
            string[][] groups = [.. People.Select(p => new[] { p }), []];
            static bool In(Item i, string[] g) => g.Length == 0 ? i.What.Witnesses.Length == 0 : i.What.Witnesses.Contains(g[0]);
            var stay = Live.Where(i => Cited.Contains(i.What.EventId)).ToHashSet();
            var rest = Live.Where(i => !stay.Contains(i) && !i.Extra).ToArray();
            foreach (var g in groups) stay.UnionWith(rest.Where(i => In(i, g)).Reverse().Take(retain));
            var heavy = new HashSet<Item>();
            var left = ByWorth(rest.Where(i => !stay.Contains(i) && Worth(i.What, null, Now) > 0), null, Now);
            foreach (var g in groups) heavy.UnionWith(left.Where(i => In(i, g)).Take(Policy.RetainWeighty));
            var newest = People.ToDictionary(p => p, p => Of(p).Where(i => !Cited.Contains(i.What.EventId)).Reverse().Take(retain).Where(i => i.Extra).ToArray());
            var own = People.ToDictionary(p => p, p => ByWorth(Of(p).Where(i => !stay.Contains(i) && !newest[p].Contains(i) && Worth(i.What, p, Now) > 0), p, Now).Take(Policy.RetainWeighty).Concat(newest[p]).ToHashSet());
            foreach (var i in Live.ToArray())
            {
                if (stay.Contains(i) || heavy.Contains(i)) continue;
                string[] keeps = [.. i.Who.Where(p => own[p].Contains(i))];
                foreach (string p in i.Who.Except(keeps)) Lose(p, i.What);
                if (keeps.Length == 0) Live.Remove(i);
                (i.Who, i.Extra) = (keeps, true);
            }
            foreach (var key in Felt.Keys.Where(k => !Live.Any(i => i.What.EventId == k.Id && i.Who.Contains(k.Who))).ToArray()) Felt.Remove(key);
            Trim();
        }

        private void Lose(string p, Observation o)
        {
            int at = Lines[p].FindIndex(l => l.Kind == o.Kind && l.Subject == o.Subject);
            if (at < 0) { Lines[p].Add(new(o.Kind, o.Subject, 1, o.Tick, o.Tick, o.Text)); return; }
            var l = Lines[p][at];
            Lines[p][at] = l with { Count = l.Count + 1, First = Math.Min(l.First, o.Tick), Last = Math.Max(l.Last, o.Tick), Text = o.Tick >= l.Last ? o.Text : l.Text };
        }

        private void Trim()
        {
            foreach (string p in People) Lines[p] = [.. Sorted(p).Take(Policy.MaxRoutineSummaries)];
        }

        public IEnumerable<Line> Sorted(string p) => Lines[p].OrderByDescending(l => l.Last).ThenByDescending(l => l.Count);
    }

    private sealed record Step(Observation? See, MoodCauseRecordRequest? Cause, AffectEventRequest? Event, MemoryPolicy? Policy, bool Reopen, long Tick);

    // Each life happens twice: with everything that moves people, and with only what moves Bob. He can't tell which one he's in.
    private static void RandomWorlds(string directory)
    {
        var seen = new ConcurrentDictionary<string, int>();
        void Count(string what, int by = 1) => seen.AddOrUpdate(what, by, (_, n) => n + by);
        Parallel.For(0, int.Parse(Environment.GetEnvironmentVariable("FELTWORLDS") ?? "150"), seed =>
        {
            var dice = new Random(seed);
            int retain = dice.Next(4), revision = 0, id = 0;
            var manifest = World(retain);
            var steps = new List<Step>();
            long now = 0;
            MemoryPolicy Next(bool on)
            {
                int per = dice.Next(3) == 0 ? 0 : dice.Next(1, 200);
                return new(++revision, dice.Next(4), per, per == 0 ? 0 : dice.Next(1, 12), dice.Next(3) == 0 ? 1001 : dice.Next(1, 1001), 200) { DeriveFromAffect = on ? true : null };
            }
            steps.Add(new(null, null, null, Next(true), false, 0));
            for (int i = 0; i < 70; i++)
            {
                now += dice.Next(3);
                string evidence = $"e{dice.Next(Math.Max(1, id + 1))}", who = People[dice.Next(3)];
                bool reopen = dice.Next(8) == 0;
                int kind = dice.Next(20);
                if (kind == 0) steps.Add(new(null, null, null, Next(dice.Next(4) != 0), reopen, now));
                else if (kind < 8) steps.Add(new(null, new($"m{i}", now, who, dice.Next(3) == 0 ? "joy" : "shock", Strength: null, DurationTicks: 3, EvidenceId: evidence, Private: dice.Next(2) == 0), null, null, reopen, now));
                else if (kind == 8) steps.Add(new(null, null, new($"a{i}", now, who, "hardship", evidence, Private: dice.Next(2) == 0), null, reopen, now));
                else
                {
                    long tick = dice.Next(4) == 0 ? dice.NextInt64(now + 1) : now;
                    steps.Add(new(new($"e{id}", tick, $"Text {id++} seen", [.. People.Where(_ => dice.Next(3) != 0)], null, dice.Next(2) == 0 ? "a" : "b", dice.Next(2) == 0 ? null : "x")
                        { Weight = dice.Next(3) == 0 ? dice.Next(1001) : dice.Next(2) == 0 ? dice.Next(5) * 50 : null }, null, null, null, reopen, now));
                }
            }
            steps[^1] = steps[^1] with { Reopen = true };

            var bob = new List<string>[2];
            for (int world = 0; world < 2; world++)
            {
                bob[world] = [];
                string slot = Slot(directory);
                var s = Start(manifest, slot);
                var model = new Model(retain);
                foreach (var step in steps)
                {
                    model.Now = Math.Max(model.Now, step.Tick);
                    if (step.Policy is { } policy) { s.SetMemoryPolicy(policy); model.Set(policy); }
                    if (step.See is { } o) { s.Observe(o); model.Live.Add(new(o)); }
                    if (step.Cause is { } cause && (world == 0 || cause.ActorId == "bob"))
                    {
                        s.RecordMoodCause(cause);
                        model.Feel(cause.ActorId, cause.EvidenceId!, cause.Code == "joy" ? 7 : 20);
                    }
                    else s.AdvanceMood(new(step.Tick));
                    if (step.Event is { } affect)
                    {
                        bool can = model.Of(affect.ActorId).Any(i => i.What.EventId == affect.EvidenceId) && !model.Cited.Contains(affect.EvidenceId);
                        // The other world has to do the same, so only what everybody still has is used.
                        if (can && model.Live.Single(i => i.What.EventId == affect.EvidenceId) is { Extra: false })
                        {
                            s.RecordAffect(affect);
                            model.Feel(affect.ActorId, affect.EvidenceId, 32);
                            model.Cited.Add(affect.EvidenceId);
                        }
                    }
                    if (step.Reopen)
                    {
                        s.Save();
                        s.Dispose();
                        s = EngineSession.Connect(manifest, slot);
                        model.Fold();
                        if (world == 0)
                        {
                            Count("openings");
                            Count("kept by one", model.Live.Count(i => i.Extra));
                            Count("kept by one of several", model.Live.Count(i => i.Extra && i.Who.Length < i.What.Witnesses.Length));
                            Count("kept by one and cited", model.Live.Count(i => i.Extra && model.Cited.Contains(i.What.EventId)));
                        }
                    }
                    foreach (string p in People)
                    {
                        string where = $"Seed {seed}, world {world}, {p}, after {step}";
                        void Same(string what, IEnumerable<Item> want, Recollection[] got, long at)
                        {
                            string a = string.Join(" ", want.Select(i => $"{i.What.EventId}:{i.What.Weight}:{model.Worth(i.What, p, at)}")), b = string.Join(" ", got.Select(m => $"{m.EventId}:{m.Weight}:{m.EffectiveWeight}"));
                            Require(a == b, $"{where}, {what}: expected '{a}', got '{b}'. {model.Policy}, now {model.Now}, retain {retain}.");
                        }
                        long before = model.Now / 2;
                        Same("recent", model.Of(p), s.Recall(p, 256), model.Now);
                        Same("weight", model.ByWorth(model.Of(p), p, model.Now), s.Recall(p, 256, orderBy: "weight"), model.Now);
                        Same("weight before", model.ByWorth(model.Of(p).Where(i => i.What.Tick <= before), p, before), s.Recall(p, 256, orderBy: "weight", asOfTick: before), before);
                        Same("inspected", model.Of(p), s.InspectActor(new(p, "actor", MemoryLimit: 256)).Epistemic.Memories, model.Now);
                        string lines = string.Join(" ", model.Sorted(p).Select(l => $"{l.Kind}/{l.Subject}:{l.Count}:{l.First}-{l.Last}:{l.Text}").Order(StringComparer.Ordinal)), told = string.Join(" ", s.RecallSummaries(p, 256).Select(l => $"{l.Kind}/{l.Subject}:{l.Count}:{l.FirstTick}-{l.LastTick}:{l.LatestText}").Order(StringComparer.Ordinal));
                        Require(lines == told, $"{where}, summaries: expected '{lines}', got '{told}'.");
                    }
                    bob[world].Add($"{step}: {Mine(s, "bob", model.Now, Enumerable.Range(0, id).Select(n => $"e{n}"))}");
                }
                s.Dispose();
            }
            for (int i = 0; i < bob[0].Count; i++) Require(bob[0][i] == bob[1][i], $"Seed {seed}: Bob notices.\n{bob[0][i]}\n{bob[1][i]}");
        });
        Console.WriteLine($"felt: {string.Join(", ", seen.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Value} {x.Key}"))}");
        foreach (string what in new[] { "openings", "kept by one", "kept by one of several" }) Require(seen.GetValueOrDefault(what) > 50, $"Setup: there's enough of it: {what}.");
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Slot(directory);
        var manifest = World(0);
        using (var s = Start(manifest, slot))
        {
            s.SetMemoryPolicy(new(1, RetainWeighty: 2) { DeriveFromAffect = true });
            s.Observe(new("x", 5, "Seen.", ["ann", "bob"], Kind: "k"));
            s.Observe(new("y", 6, "Seen.", ["ann", "bob", "cleo"], Kind: "k"));
            s.Observe(new("z", 3, "Seen.", ["cleo"]));
            s.RecordMoodCause(new("m1", 6, "ann", "shock", EvidenceId: "x"));
            s.RecordMoodCause(new("m2", 7, "ann", "shock", EvidenceId: "x"));
            s.RecordMoodCause(new("m3", 7, "ann", "shock", EvidenceId: "y"));
            s.RecordMoodCause(new("m4", 7, "bob", "shock", EvidenceId: "y"));
            s.Save();
        }
        static JsonArray Felt(JsonObject save, int who = 0) => save["memory"]!["felt"]![who]!["weights"]!.AsArray();
        static JsonArray Kept(JsonObject save) => save["memory"]!["keptFor"]!.AsArray();
        static JsonArray Lines(JsonObject save, string who) => save["memory"]!["routineSummaries"]!.AsArray().Single(a => (string)a!["actorId"]! == who)!["summaries"]!.AsArray();
        SaveEdits.Open(manifest, slot, save => Felt(save)[0]!["weight"] = 800);
        Require(Kept(SaveEdits.Read(slot)).ToJsonString() == """[{"eventId":"x","actors":["ann"]},{"eventId":"y","actors":["ann","bob"]}]""", $"Setup: {Kept(SaveEdits.Read(slot)).ToJsonString()}");
        foreach (var (what, edit) in new (string, Action<JsonObject>)[]
        {
            ("no weight", s => Felt(s)[0]!["weight"] = 0),
            ("too much", s => Felt(s)[0]!["weight"] = 1001),
            ("too much in all", s => Felt(s)[0]!["weight"] = 801),
            ("before the beginning", s => Felt(s)[0]!["tick"] = -1),
            ("the wrong way round", s => Felt(s)[0]!["tick"] = 8),
            ("twice at once", s => Felt(s)[0]!["tick"] = 7),
            ("an unknown event", s => Felt(s)[2]!["eventId"] = "yy"),
            ("events in the wrong order", s => Felt(s)[2]!["eventId"] = "w"),
            ("somebody who has forgotten it", s => Felt(s, 1)[0]!["eventId"] = "x"),
            ("nothing felt", s => Felt(s, 1).Clear()),
            ("nobody feels", s => s["memory"]!["felt"] = new JsonArray()),
            ("felt twice", s => s["memory"]!["felt"]![1]!["actorId"] = "ann"),
            ("felt by nobody known", s => s["memory"]!["felt"]![1]!["actorId"] = "zoe"),
            ("felt although it's off", s => s["memory"]!["policy"]!.AsObject().Remove("deriveFromAffect")),
            ("felt although it's switched off", s => s["memory"]!["policy"]!["deriveFromAffect"] = false),
            ("nothing kept", s => { s["memory"]!["keptFor"] = new JsonArray(); s["memory"]!.AsObject().Remove("felt"); }),
            ("kept for nobody", s => Kept(s)[1]!["actors"] = new JsonArray()),
            ("kept for somebody who wasn't there", s => Kept(s)[0]!["actors"]!.AsArray().Add("cleo")),
            ("kept for the same twice", s => Kept(s)[0]!["actors"]!.AsArray().Add("ann")),
            ("kept in the wrong order", s => Kept(s)[1]!["actors"] = new JsonArray("bob", "ann")),
            ("kept twice", s => Kept(s).Insert(0, Kept(s)[0]!.DeepClone())),
            ("something unknown kept", s => Kept(s)[1]!["eventId"] = "yy")
        })
            try { SaveEdits.Refuse(manifest, slot, "Invalid weights of felt memories", edit); }
            catch (Exception e) { throw new Exception($"{what}: {e.Message}", e); }

        // Bob has lost one of two, and Cleo one that Ann and Bob still have and one that nobody has.
        Require(Lines(SaveEdits.Read(slot), "bob").ToJsonString() == """[{"count":1,"firstTick":5,"lastTick":5,"latestText":"Seen.","kind":"k"}]""" && Lines(SaveEdits.Read(slot), "cleo").Count == 2, $"Setup: {SaveEdits.Read(slot)["memory"]!["routineSummaries"]!.ToJsonString()}");
        SaveEdits.Open(manifest, slot, s => { Lines(s, "bob")[0]!["count"] = 2; Lines(s, "bob")[0]!["firstTick"] = 4; });
        SaveEdits.Refuse(manifest, slot, "Invalid routine memory summary entry", s => Lines(s, "bob")[0]!["count"] = 3);
        SaveEdits.Refuse(manifest, slot, "Invalid routine memory summary entry", s => Lines(s, "bob")[0]!["lastTick"] = 6);
        SaveEdits.Refuse(manifest, slot, "Invalid routine memory summary entry", s => Lines(s, "bob")[0]!["firstTick"] = 4);
        SaveEdits.Refuse(manifest, slot, "Invalid routine summary count sum", s => { foreach (var l in Lines(s, "cleo")) l!["count"] = 2; });
        SaveEdits.Refuse(manifest, slot, "Invalid routine memory summaries", s => { s["memory"]!.AsObject().Remove("policy"); s["memory"]!.AsObject().Remove("keptFor"); s["memory"]!.AsObject().Remove("felt"); });
        SaveEdits.Refuse(manifest, slot, "Invalid weights of felt memories", s => { s["memory"]!.AsObject().Remove("policy"); s["memory"]!.AsObject().Remove("felt"); });

        // Only a format that lets something go can have lost it for some.
        string whole = Slot(directory);
        using (var s = Start(World(0, "br1"), whole))
        {
            s.SetMemoryPolicy(new(1));
            s.Observe(new("x", 5, "Seen.", ["ann", "bob"]));
            s.Save();
        }
        SaveEdits.Refuse(World(0, "br1"), whole, "Unexpected epoch metadata", s => s["memory"]!["keptFor"] = JsonNode.Parse("""[{"eventId":"x","actors":["ann"]}]"""));
    }
}
