#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Differential simple-rules oracle, historical inspector checks, 40k-bucket/50k-message scaling checks, save-mutation fuzzing, and fixed v6 parity hashes.</summary>
[RunsAlone]
internal static class MemoryRetentionScenesContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        SameAsTheSimpleRules(directory);
        NothingFromLater(directory);
        ManyDifferentThings(directory);
        AskingStaysCheap(directory);
        EveryChangedValue(directory);
        CheckV6FixedHashParity(directory);
        Console.WriteLine("PASS MemoryRetentionScenes (#442 Part 1): differential simple-rules oracle, historical asOfTick summaries, 40k/50k perf bounds, save-edit fuzzing, and fixed v6 parity hashes.");
    }

    private static HostManifest Manifest(string world, int retain, string? encoding = "br2") =>
        new(1, world, ["actorIds", "witnesses", "reportIntents"], ["identity", "memory", "witnessReports"])
        { CheckpointEncoding = encoding, Compaction = encoding == "br2" ? new(retain, 0, 0) : null };

    private sealed record Line(string? Kind, string? Site, string? Subject, long Count, long First, long Last, string Text);

    private static int CompareNull(string? a, string? b) => a == null ? b == null ? 0 : -1 : b == null ? 1 : string.CompareOrdinal(a, b);
    private static int CompareKey(Line a, Line b) =>
        CompareNull(a.Kind, b.Kind) is var k && k != 0 ? k : CompareNull(a.Site, b.Site) is var s && s != 0 ? s : CompareNull(a.Subject, b.Subject);

    public static void SameAsTheSimpleRules(string directory)
    {
        int folded = 0, heavy = 0, trimmed = 0, opened = 0;
        int seeds = int.Parse(Environment.GetEnvironmentVariable("SEEDS") ?? "400");
        for (int seed = 0; seed < seeds; seed++)
        {
            var dice = new Random(seed);
            string slot = Path.Combine(directory, $"rules-{seed}.sim");
            int retain = dice.Next(5);
            var manifest = Manifest($"rules-{seed}", retain);
            string[] people = ["ada", "bob", "cy"];
            MemoryPolicy? policy = null;
            List<Observation> live = [];
            HashSet<string> cited = [];
            Dictionary<string, List<Line>> lines = people.ToDictionary(p => p, _ => new List<Line>());
            List<Observation> gone = [];
            long now = 0;
            var game = EngineSession.Connect(manifest, slot);
            try
            {
                foreach (string p in people) game.BindActor(new(p, p, "person", Capabilities: ["witness"]));
                long Worth(Observation o, long at)
                {
                    long w = o.Weight ?? 0;
                    if (policy == null || w >= policy.LifetimeFloorWeight || policy.FadeWindowTicks == 0) return w;
                    return Math.Max(0, w - Math.Max(0, at - o.Tick) / policy.FadeWindowTicks * policy.FadePerWindow);
                }
                IEnumerable<Observation> ByWorth(IEnumerable<Observation> from, long at) =>
                    from.OrderByDescending(o => Worth(o, at)).ThenByDescending(o => o.Tick).ThenBy(o => o.EventId, StringComparer.Ordinal);
                void Compare(string when)
                {
                    long before = dice.NextInt64(now + 5);
                    foreach (string p in people)
                    {
                        var mine = live.Where(o => o.Witnesses.Contains(p)).ToArray();
                        void Same(string what, IEnumerable<Observation> want, Recollection[] got, long at)
                        {
                            string a = string.Join(" ", want.Select(o => $"{o.EventId}:{o.Weight}:{(policy == null ? "" : Worth(o, at))}")), b = string.Join(" ", got.Select(o => $"{o.EventId}:{o.Weight}:{o.EffectiveWeight}"));
                            Require(a == b, $"Seed {seed}, {when}, {p}, {what}: expected '{a}', got '{b}'. {policy}, now {now}, retain {retain}.");
                        }
                        Same("recent", mine, game.Recall(p, 256), now);
                        Same("recent 3", mine.TakeLast(3), game.Recall(p, 3), now);
                        Same("weight", ByWorth(mine, now), game.Recall(p, 256, orderBy: "weight"), now);
                        Same("weight 2 of a", ByWorth(mine.Where(o => o.Kind == "a"), now).Take(2), game.Recall(p, 2, kind: "a", orderBy: "weight"), now);
                        Same("weight before", ByWorth(mine.Where(o => o.Tick <= before), before), game.Recall(p, 256, orderBy: "weight", asOfTick: before), before);
                        Same("recent before", mine.Where(o => o.Tick <= before), game.Recall(p, 256, asOfTick: before), before);
                        string wantLines = string.Join(" ", lines[p].OrderBy(l => l, Comparer<Line>.Create((x, y) => y.Last != x.Last ? y.Last.CompareTo(x.Last) : y.Count != x.Count ? y.Count.CompareTo(x.Count) : CompareKey(x, y)))
                            .Select(l => $"{l.Kind}/{l.Site}/{l.Subject}:{l.Count}:{l.First}-{l.Last}:{l.Text}"));
                        string gotLines = string.Join(" ", game.RecallSummaries(p, 256).Select(l => $"{l.Kind}/{l.Site}/{l.Subject}:{l.Count}:{l.FirstTick}-{l.LastTick}:{l.LatestText}"));
                        Require(wantLines == gotLines, $"Seed {seed}, {when}, {p}, summaries: expected '{wantLines}', got '{gotLines}'. {policy}.");
                    }
                }
                void Fold()
                {
                    var keep = live.Where(o => cited.Contains(o.EventId)).ToHashSet();
                    var rest = live.Where(o => !keep.Contains(o)).ToArray();
                    string[][] groups = [.. people.Select(p => new[] { p }), []];
                    bool In(Observation o, string[] g) => g.Length == 0 ? o.Witnesses.Length == 0 : o.Witnesses.Contains(g[0]);
                    if (policy == null)
                    {
                        keep = [];
                        foreach (var g in groups) keep.UnionWith(live.Where(o => In(o, g)).Reverse().Take(retain));
                        return;
                    }
                    foreach (var g in groups) keep.UnionWith(rest.Where(o => In(o, g)).Reverse().Take(retain));
                    var left = ByWorth(rest.Where(o => !keep.Contains(o) && Worth(o, now) > 0), now).ToArray();
                    foreach (var g in groups) foreach (var o in left.Where(o => In(o, g)).Take(policy.RetainWeighty)) if (keep.Add(o)) heavy++;
                    foreach (var o in live.Where(o => !keep.Contains(o)))
                    {
                        folded++;
                        gone.Add(o);
                        foreach (string p in o.Witnesses)
                        {
                            int at = lines[p].FindIndex(l => l.Kind == o.Kind && l.Site == o.Site && l.Subject == o.Subject);
                            if (at < 0) { lines[p].Add(new(o.Kind, o.Site, o.Subject, 1, o.Tick, o.Tick, o.Text)); continue; }
                            var l = lines[p][at];
                            lines[p][at] = l with { Count = l.Count + 1, First = Math.Min(l.First, o.Tick), Last = Math.Max(l.Last, o.Tick), Text = o.Tick >= l.Last ? o.Text : l.Text };
                        }
                    }
                    live.RemoveAll(o => !keep.Contains(o));
                    Trim();
                }
                void Trim()
                {
                    foreach (string p in people)
                    {
                        int had = lines[p].Count;
                        lines[p] = [.. lines[p].OrderByDescending(l => l.Last).ThenByDescending(l => l.Count).ThenByDescending(l => l, Comparer<Line>.Create(CompareKey)).Take(policy!.MaxRoutineSummaries)];
                        trimmed += had - lines[p].Count;
                    }
                }
                void SetPolicy()
                {
                    int per = dice.Next(3) == 0 ? 0 : dice.Next(1, 400);
                    policy = new((policy?.Revision ?? 0) + 1, dice.Next(4), per, per == 0 ? dice.Next(2) * 7 : dice.Next(1, 12), dice.Next(3) == 0 ? 1001 : dice.Next(1, 1001), dice.Next(5));
                    Require(game.SetMemoryPolicy(policy), "Setup: policy.");
                    Trim();
                }
                SetPolicy();
                int id = 0;
                for (int step = 0; step < 60; step++)
                {
                    switch (dice.Next(12))
                    {
                        case 0: SetPolicy(); break;
                        case 1 or 2:
                            for (int n = dice.Next(1, 3); n > 0; n--) game.Save();
                            game.Dispose();
                            game = EngineSession.Connect(manifest, slot);
                            Fold();
                            opened++;
                            Compare($"step {step}, opened");
                            break;
                        case 3:
                            if (live.Where(o => o.Site != null && o.Kind != null && o.Witnesses.Length > 0 && !cited.Contains(o.EventId)).ToArray() is { Length: > 0 } can)
                            {
                                var o = can[dice.Next(can.Length)];
                                game.ReportFromMemory(new("report-" + o.EventId, o.Witnesses[0], o.EventId));
                                cited.Add(o.EventId);
                            }
                            break;
                        case 4:
                            if (live.Concat(gone).ToArray() is { Length: > 0 } all)
                            {
                                var o = all[dice.Next(all.Length)];
                                Require(!game.Observe(o), $"Seed {seed}: {o.EventId} counted as new.");
                                try { game.Observe(o with { Weight = o.Weight == 5 ? 6 : 5 }); throw new Exception($"Seed {seed}: {o.EventId} with another weight was accepted."); }
                                catch (InvalidOperationException) { }
                            }
                            break;
                        default:
                            long tick = dice.Next(4) == 0 ? dice.NextInt64(now + 1) : now + dice.Next(6);
                            var made = new Observation($"e{id++}", tick, $"Text {id}", [.. people.Where(_ => dice.Next(3) == 0)],
                                dice.Next(3) == 0 ? null : "s" + dice.Next(2), dice.Next(4) == 0 ? null : dice.Next(2) == 0 ? "a" : "b", dice.Next(2) == 0 ? null : "x")
                            { Weight = dice.Next(3) == 0 ? null : dice.Next(4) == 0 ? dice.Next(1001) : dice.Next(6) * 100 };
                            Require(game.Observe(made), "Setup: observe.");
                            live.Add(made);
                            now = Math.Max(now, tick);
                            break;
                    }
                    Compare($"step {step}");
                }
            }
            finally { game.Dispose(); }
            File.Delete(slot);
            if (File.Exists(slot + ".lock")) File.Delete(slot + ".lock");
        }
        Console.WriteLine($"rules: {seeds} worlds, {opened} openings, {folded} folded, {heavy} kept for weight, {trimmed} summaries dropped");
    }

    public static void NothingFromLater(string directory)
    {
        string slot = Path.Combine(directory, "later.sim");
        var manifest = Manifest("later", 0);
        using (var game = EngineSession.Connect(manifest, slot))
        {
            game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            game.SetMemoryPolicy(new(1));
            game.Observe(new("one", 10, "At ten.", ["ada"], Kind: "k"));
            game.Observe(new("two", 20, "At twenty.", ["ada"], Kind: "k"));
            game.Save();
        }
        using var again = EngineSession.Connect(manifest, slot);
        foreach (long tick in new long[] { 5, 15 })
        {
            Require(again.RecallSummaries("ada", asOfTick: tick).Length == 0, $"RecallSummaries leaked future summary at tick {tick}.");
            foreach (string view in new[] { "actor", "world" })
            {
                var seen = again.InspectActor(new("ada", view, AsOfTick: tick)).Epistemic.RoutineSummaries!;
                Require(seen.Length == 0, $"InspectActor {view} leaked future summary at tick {tick}: {seen.Length}.");
            }
        }
        var at20Sum = again.RecallSummaries("ada", asOfTick: 20).Single();
        Require(at20Sum.Count == 2 && at20Sum.FirstTick == 10 && at20Sum.LastTick == 20 && at20Sum.LatestText == "At twenty.",
            $"Expected summary at tick 20, got {at20Sum}.");
        foreach (string view in new[] { "actor", "world" })
        {
            var seen20 = again.InspectActor(new("ada", view, AsOfTick: 20)).Epistemic.RoutineSummaries!.Single();
            Require(seen20 == at20Sum, $"InspectActor {view} at tick 20 mismatch: {seen20}.");
        }
    }

    public static void ManyDifferentThings(string directory)
    {
        foreach (int count in new[] { 5_000, 10_000, 40_000 })
        {
            string slot = Path.Combine(directory, $"many-{count}.sim");
            using (var game = EngineSession.Connect(Manifest("many", 4), slot))
            {
                game.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                for (int i = 0; i < count; i++) game.Observe(new($"e{i}", i, "Seen.", ["ada"], Kind: "k", Subject: $"thing{i}"));
                game.Save();
                game.SetMemoryPolicy(new(1));
                var clock = Stopwatch.StartNew();
                game.Save();
                double withPolicyMs = clock.Elapsed.TotalMilliseconds;
                Require(withPolicyMs < 5_000, $"Expected O(N log N) TrimSummaries at {count} subjects under 5000 ms, took {withPolicyMs:F0} ms.");
                Console.WriteLine($"many: {count} different things saved with policy in {withPolicyMs:F0} ms");
            }
            File.Delete(slot);
            if (File.Exists(slot + ".lock")) File.Delete(slot + ".lock");
        }
    }

    public static void AskingStaysCheap(string directory)
    {
        string slot = Path.Combine(directory, "asking.sim");
        var manifest = new HostManifest(1, "asking", ["actorIds", "witnesses", "significantEvents"], ["identity", "memory", "social", "chronicle"]);
        using (var game = EngineSession.Connect(manifest, slot))
        {
            foreach (string p in new[] { "ada", "bob" }) game.BindActor(new(p, p, "person", Capabilities: ["witness"]));
            for (int i = 0; i < 50_000; i++)
            {
                game.Observe(new($"e{i}", i, "Seen.", ["ada"], Kind: "k"));
                game.RecordSocial(new($"m{i}", i, "ada", "talk", Value: i % 2 == 0 ? "on" : "off"));
                if (i % 5 == 0) game.RecordChronicle(new($"c{i}", i, "fact", 50, "Something happened."));
            }
            game.Save();
        }
        using var again = EngineSession.Connect(manifest, slot);
        _ = again.Recall("ada", 16); // warmup JIT
        // The fastest of ten rounds. The computer can be busy with something else for a moment, but not in every one of them.
        double Us()
        {
            double best = double.MaxValue;
            for (int round = 0; round < 10; round++)
            {
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < 200; i++) again.Recall("ada", 16);
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds * 5.0);
            }
            return best;
        }
        double withoutPolicyUs = Us();
        again.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 10));
        _ = again.Recall("ada", 16);
        double withPolicyUs = Us();
        Console.WriteLine($"asking: {withoutPolicyUs:F2} us/recall (no policy), {withPolicyUs:F2} us/recall (with policy) after 50k messages + 10k chronicle entries");
        Require(withoutPolicyUs < 25.0 && withPolicyUs < 50.0,
            $"Recall regressed to O(N): without={withoutPolicyUs:F2} us, with={withPolicyUs:F2} us.");
    }

    private static void Walk(JsonNode? node, string path, List<string> found)
    {
        if (node is JsonObject o) { foreach (var (k, v) in o.ToArray()) { found.Add(path + "/" + k); Walk(v, path + "/" + k, found); } }
        else if (node is JsonArray a) for (int i = 0; i < a.Count; i++) { found.Add($"{path}/{i}"); Walk(a[i], $"{path}/{i}", found); }
    }

    public static void EveryChangedValue(string directory)
    {
        string slot = Path.Combine(directory, "changes.sim");
        var manifest = Manifest("changes", 1);
        using (var game = EngineSession.Connect(manifest, slot))
        {
            foreach (string p in new[] { "ada", "bob" }) game.BindActor(new(p, p, "person", Capabilities: ["witness"]));
            game.SetMemoryPolicy(new(1, 1, 10, 5, 900, 2));
            for (int i = 0; i < 12; i++)
                game.Observe(new($"e{i}", i + 1, $"Text {i}.", i % 3 == 0 ? ["ada", "bob"] : i % 3 == 1 ? ["ada"] : ["bob"], Site: "s" + i % 2, Kind: "k" + i % 3, Subject: i % 4 == 0 ? null : "x") { Weight = i % 5 == 0 ? 950 : null });
            game.Save();
        }
        List<string> paths = [];
        var memory = SaveEdits.Read(slot)["memory"]!;
        Walk(memory["policy"], "policy", paths);
        Walk(memory["routineSummaries"], "routineSummaries", paths);
        Walk(memory["events"], "events", paths);
        int tried = 0;
        foreach (string path in paths)
            foreach (var (name, value) in new (string, Func<JsonNode?>)[] { ("-1", () => -1), ("0", () => 0), ("1", () => 1), ("7", () => 7), ("max", () => long.MaxValue), ("text", () => "other"), ("empty", () => ""), ("null", () => null), ("object", () => new JsonObject()), ("list", () => new JsonArray()), ("gone", () => null) })
            {
                tried++;
                try
                {
                    SaveEdits.Open(manifest, slot, d =>
                    {
                        string[] parts = path.Split('/');
                        JsonNode at = d["memory"]!;
                        foreach (string part in parts[..^1]) at = at is JsonArray list ? list[int.Parse(part)]! : at[part]!;
                        if (at is JsonArray end) { if (name == "gone") end.RemoveAt(int.Parse(parts[^1])); else end[int.Parse(parts[^1])] = value(); }
                        else if (name == "gone") at.AsObject().Remove(parts[^1]);
                        else at[parts[^1]] = value();
                    }, game => { foreach (string p in new[] { "ada", "bob" }) { game.Recall(p, 256, orderBy: "weight"); game.RecallSummaries(p, 256); } game.Save(); });
                }
                catch (Exception e) when (e.Message.StartsWith("Expected an edited save to open", StringComparison.Ordinal) || e.Message.StartsWith("Setup: the edit must change", StringComparison.Ordinal)) { }
            }
        Console.WriteLine($"changes: {tried} mutations checked cleanly without unhandled exceptions");
    }

    // Fixed baseline hashes captured on unmodified v6/realtime-strategy-core @ de41d9305c0453d73891d608e55a63be229f70d6.
    // Search scores are left out: they use a logarithm, and its last digit differs between Windows and Linux.
    public static void CheckV6FixedHashParity(string directory)
    {
        var expected = new Dictionary<string, (long Bytes, string Digest16)>(StringComparer.Ordinal)
        {
            ["plain"] = (4962544L, "09FA461704CB809A"),
            ["br1"] = (1320117L, "70C64CF3C166A999"),
            ["br2"] = (1519581L, "E8B253AECCAE1B16")
        };
        var jsonOpts = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long bytes = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                var dice = new Random(seed);
                string slot = Path.Combine(directory, $"v6same-{encoding}-{seed}.sim");
                var manifest = new HostManifest(1, $"same-{seed}", ["actorIds", "witnesses", "opportunities", "actionOutcomes", "reportIntents", "significantEvents"],
                    ["identity", "memory", "retrieval", "witnessReports", "behavior", "social"])
                { Judgment = "exact", CheckpointEncoding = encoding, Compaction = encoding == "br2" ? new(dice.Next(5), 1, 1) : null };
                var game = EngineSession.Connect(manifest, slot);
                try
                {
                    game.DefineNeed(new("food", 100, 0));
                    game.DefineResource(new("bread", 1_000));
                    game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 1)]));
                    game.SupplyTarget(new("table", "bread", 1_000, 1));
                    foreach (string p in new[] { "ada", "bob" }) { game.BindActor(new(p, p, "person", Capabilities: ["witness"])); game.AddNeed(new(p, "food", 0)); }
                    long now = 1;
                    var turns = new Dictionary<string, long> { ["ada"] = 0, ["bob"] = 0 };
                    for (int step = 0; step < 50; step++)
                    {
                        now += dice.Next(3);
                        string who = dice.Next(2) == 0 ? "ada" : "bob";
                        switch (dice.Next(8))
                        {
                            case 0:
                                game.Save();
                                byte[] saved = File.ReadAllBytes(slot);
                                all.AppendData(saved);
                                bytes += saved.Length;
                                game.Dispose();
                                game = EngineSession.Connect(manifest, slot);
                                break;
                            case 1:
                                var intent = game.ChooseAction(new(who, ++turns[who], now, [new("table", 0)])).Intent!;
                                game.ResolveAction(new(who, intent.IntentId, ++now, dice.Next(2) == 0));
                                break;
                            case 2:
                                var seen = game.Recall(who, 3).Where(r => r.Site != null && r.Kind != null).ToArray();
                                if (seen.Length > 0) game.ReportFromMemory(new($"r{step}", who, seen[0].EventId));
                                break;
                            default:
                                game.Observe(new($"e{step}", now, $"Note {step}.", dice.Next(3) switch { 0 => ["ada"], 1 => ["bob"], _ => ["ada", "bob"] },
                                    dice.Next(2) == 0 ? null : "s" + dice.Next(2), dice.Next(2) == 0 ? null : "k" + dice.Next(2), dice.Next(2) == 0 ? null : "x"));
                                break;
                        }
                        object[] answers = [game.Recall(who, 4), game.Recall(who, 9, kind: "k1"), game.InspectActor(new(who, "world")), game.InspectActor(new(who, "actor", AsOfTick: now / 2)), game.SearchContext(new(who, "Note", now, ListenerId: who)).Hits.Select(h => h.Evidence)];
                        all.AppendData(JsonSerializer.SerializeToUtf8Bytes(answers, jsonOpts));
                    }
                }
                finally { game.Dispose(); }
                if (File.Exists(slot)) File.Delete(slot);
                if (File.Exists(slot + ".lock")) File.Delete(slot + ".lock");
            }
            string key = encoding ?? "plain";
            string actualHash = Convert.ToHexString(all.GetHashAndReset())[..16];
            var exp = expected[key];
            Require(bytes == exp.Bytes && actualHash == exp.Digest16,
                $"v6 {key} parity drift: expected {exp.Bytes} bytes / {exp.Digest16}, got {bytes} bytes / {actualHash}.");
        }
    }
}
