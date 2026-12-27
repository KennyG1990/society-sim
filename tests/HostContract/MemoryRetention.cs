#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class MemoryRetentionContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong {typeof(T).Name}: '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest Manifest(
        string world,
        string[]? extraModules = null,
        string[]? extraProvides = null,
        string? encoding = null,
        CompactionPolicy? compaction = null) =>
        new(1, world, ["actorIds", "witnesses", .. (extraProvides ?? [])], ["memory", .. (extraModules ?? [])])
        {
            CheckpointEncoding = encoding,
            Compaction = compaction
        };

    private static string DigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    public static void Check(string directory)
    {
        CheckHeavySurvivesThousandRoutineMemoriesAndReopen(directory);
        CheckRecentSlotsProtectedUnderCitedAndLifetimeOverflow(directory);
        CheckWorldClockFadingAndOverflowSafety(directory);
        CheckUniversalFoldingRoutineSummariesAndPrivacy(directory);
        CheckSaveIdempotencyAndDoubleSaveStability(directory);
        CheckWeightIdentityAndFoldedFingerprints(directory);
        CheckValidationTamperForkAndParkedMemory(directory);
        CheckOwnOutcomesAndSaturationAndTieBreaks(directory);
        CheckPolicyEdgeCasesFiltersBr1AndEconomyOnlyActor(directory);
        CheckRemainingMutationAndValidationGaps(directory);
        CheckTwoHundredRandomWorldsZeroDiffWithoutPolicy(directory);
        Console.WriteLine("PASS MemoryRetention (#442 Part 1): weighty survival, recent-slot isolation, world-clock fade, routine summaries, idempotency, saturation/ties/edge-cases, tamper guards, and 200-world zero-diff parity.");
    }

    // Done-when #1: 1,000 routine memories + 1 heavy one -> heavy returned first & deterministic across runs and br2 save/reopen.
    private static void CheckHeavySurvivesThousandRoutineMemoriesAndReopen(string root)
    {
        (Recollection[] Live, Recollection[] Reopened, RoutineMemorySummary[] Summaries, byte[] SavedBytes) RunOnce(string tag)
        {
            string slot = Path.Combine(root, $"heavy-1000-{tag}.sim");
            var mf = Manifest("w-heavy", encoding: "br2", compaction: new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4));
            Recollection[] live;
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.RegisterActor("ada");
                s.SetMemoryPolicy(new(Revision: 1, RetainWeighty: 4, FadePerWindow: 10, FadeWindowTicks: 100, LifetimeFloorWeight: 800, MaxRoutineSummaries: 16));
                s.Observe(new("heavy-loss", 1, "Lost a lifelong companion.", ["ada"], Site: "harbor", Kind: "loss", Subject: "companion") { Weight = 900 });
                for (int i = 0; i < 1000; i++)
                {
                    s.Observe(new($"routine-{i:D4}", 2 + i, $"Carried timber #{i}.", ["ada"], Site: "yard", Kind: "haul", Subject: "timber"));
                }
                live = s.Recall("ada", limit: 8, orderBy: "weight");
                s.Save();
            }
            byte[] savedBytes = File.ReadAllBytes(slot);
            using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
            var recRe = reopened.Recall("ada", limit: 8, orderBy: "weight");
            var sumRe = reopened.RecallSummaries("ada");
            return (live, recRe, sumRe, savedBytes);
        }

        var runA = RunOnce("a");
        var runB = RunOnce("b");
        Require(runA.SavedBytes.SequenceEqual(runB.SavedBytes), "Repeated deterministic runs produced different saves.");
        Require(runA.Live[0].EventId == "heavy-loss" && runA.Live[0].Weight == 900 && runA.Live[0].EffectiveWeight == 900,
            $"Live weight recall missed heavy memory: {runA.Live.FirstOrDefault()}.");
        Require(runA.Reopened[0].EventId == "heavy-loss" && runA.Reopened.Length == 5,
            $"Expected 1 heavy + 4 recent retained after reopen, got len={runA.Reopened.Length}, first={runA.Reopened.FirstOrDefault()}.");
        Require(runA.Reopened.Skip(1).Select(x => x.EventId).Order(StringComparer.Ordinal)
                .SequenceEqual(["routine-0996", "routine-0997", "routine-0998", "routine-0999"]),
            "Newest 4 routine memories did not stay alongside heavy memory.");
        Require(runA.Summaries.Length == 1 && runA.Summaries[0].Count == 996 &&
                runA.Summaries[0].FirstTick == 2 && runA.Summaries[0].LastTick == 997 &&
                runA.Summaries[0].LatestText == "Carried timber #995.",
            $"Unexpected routine summary after folding 996 routine obs: {runA.Summaries.FirstOrDefault()}.");
        Require(runA.Reopened.SequenceEqual(runB.Reopened) && runA.Summaries.SequenceEqual(runB.Summaries),
            "Repeated runs diverged on Recall or RecallSummaries.");
    }

    // Cited (100) + Lifetime (100) + recent uncited (12): recent 10 uncited & all 100 cited stay; overflow drops lightest then oldest.
    private static void CheckRecentSlotsProtectedUnderCitedAndLifetimeOverflow(string root)
    {
        string slot = Path.Combine(root, "recent-protected.sim");
        var mf = Manifest("w-recent-slot", ["identity", "witnessReports"], ["reportIntents"], "br2",
            new CompactionPolicy(RetainObservations: 10, RetainTransfers: 4, RetainUses: 4));

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(Revision: 1, RetainWeighty: 16, FadePerWindow: 20, FadeWindowTicks: 5, LifetimeFloorWeight: 800, MaxRoutineSummaries: 32));

            // 100 cited memories (with various weights / null).
            for (int i = 0; i < 100; i++)
            {
                string eid = $"cited-{i:D3}";
                s.Observe(new(eid, i + 1, $"Witnessed incident {i}.", ["ada"], Site: "gate", Kind: "incident", Subject: "gate") { Weight = i < 50 ? 950 : null });
                s.ReportFromMemory(new($"rep-{i:D3}", "ada", eid));
            }

            // 100 uncited lifetime memories: mix duplicate heavy weights (ticks 200..299) to test lightest-then-oldest eviction!
            for (int i = 0; i < 100; i++)
            {
                // Weight 850..899 (each used twice: earlier tick 200+i vs later tick 250+i -> top 16 are 892..899 twice = 16 exact!).
                int w = 850 + (i % 50);
                s.Observe(new($"life-{i:D3}", 200 + i, $"Milestone {i}.", ["ada"], Kind: "milestone", Subject: "work") { Weight = w });
            }

            // 12 recent uncited routine memories AFTER lifetime ones (ticks 400..411) -> newest 10 (402..411) MUST survive!
            for (int i = 0; i < 12; i++)
            {
                s.Observe(new($"new-{i:D2}", 400 + i, $"Latest event {i}.", ["ada"], Kind: "chore", Subject: "camp"));
            }

            s.Save();
        }

        using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
        var all = reopened.Recall("ada", limit: 256);
        var ids = all.Select(r => r.EventId).ToHashSet(StringComparer.Ordinal);
        Require(all.Length == 100 + 16 + 10, $"Expected 126 retained observations (100 cited + 16 weighty + 10 recent), got {all.Length}.");

        for (int i = 0; i < 100; i++) Require(ids.Contains($"cited-{i:D3}"), $"Missing cited obs cited-{i:D3}.");
        for (int i = 2; i < 12; i++) Require(ids.Contains($"new-{i:D2}"), $"Newest uncited obs new-{i:D2} starved!");
        Require(!ids.Contains("new-00") && !ids.Contains("new-01"), "Expected oldest 2 routine obs to fold.");

        // Top 16 heaviest uncited are weights 892..899 across both rounds (indices 42..49 and 92..99).
        for (int i = 0; i < 100; i++)
        {
            bool shouldStay = (i % 50) >= 42;
            Require(ids.Contains($"life-{i:D3}") == shouldStay, $"Unexpected lifetime retention for life-{i:D3} (stay={shouldStay}).");
        }
        // Tie-break oldest eviction check too: add a separate case with 3 items of identical weight 888 and RetainWeighty=1 -> newest wins.
        string slotTie = Path.Combine(root, "life-tie.sim");
        var mfTie = Manifest("w-life-tie", encoding: "br2", compaction: new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var st = EngineSession.Connect(mfTie, slotTie))
        {
            st.RegisterActor("ada");
            st.SetMemoryPolicy(new(1, RetainWeighty: 1, LifetimeFloorWeight: 800, MaxRoutineSummaries: 8));
            st.Observe(new("old-tie", 1, "Old.", ["ada"], Kind: "k") { Weight = 888 });
            st.Observe(new("new-tie", 2, "New.", ["ada"], Kind: "k") { Weight = 888 });
            st.Save();
        }
        using var rTie = EngineSession.OpenVerified(mfTie, slotTie, DigestHex(slotTie));
        Require(rTie.Recall("ada", orderBy: "weight").Single().EventId == "new-tie", "Lifetime overflow did not drop oldest on equal weight.");
    }

    // "Now" for fading is world CurrentMaxTick(), even if the actor saw nothing new; faded items fold on br2 save.
    private static void CheckWorldClockFadingAndOverflowSafety(string root)
    {
        string slot = Path.Combine(root, "world-clock-fade.sim");
        var mf = Manifest("w-fade", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.BindActor(new("clk", "clk", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 2, FadePerWindow: 25, FadeWindowTicks: 10, LifetimeFloorWeight: 900, MaxRoutineSummaries: 8));
            s.Observe(new("ada-w", 0, "Moderately important news.", ["ada"], Kind: "news", Subject: "tax") { Weight = 250 });

            // Advance world clock purely via "clk" so "ada" sees nothing new!
            s.Observe(new("clk-100", 100, "Other event.", ["clk"], Kind: "tick"));
            // 100 / 10 = 10 windows * 25 = 250 loss -> EffectiveWeight at world clock 100 == 0!
            // Check explicit asOfTick: 40 sees 250 - 4*25 = 150, while default nowTick (world 100) sees 0!
            var at40 = s.Recall("ada", orderBy: "weight", asOfTick: 40).Single();
            var atWorld = s.Recall("ada", orderBy: "weight").Single();
            Require(at40.Weight == 250 && at40.EffectiveWeight == 150, $"Expected 150 at asOfTick 40, got {at40}.");
            Require(atWorld.EffectiveWeight == 0, $"Expected world clock 100 to fade weight to 0, got {atWorld.EffectiveWeight}.");

            // At tick 100, ada-w has EffectiveWeight == 0 so RetainWeighty=2 with RetainObservations=0 folds it!
            s.Save();
        }

        using (var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
        {
            Require(reopened.Recall("ada").Length == 0, "Zero-faded observation should fold when RetainObservations == 0.");
            var sum = reopened.RecallSummaries("ada").Single();
            Require(sum.Kind == "news" && sum.Subject == "tax" && sum.Count == 1 && sum.FirstTick == 0 && sum.LastTick == 0,
                $"Unexpected summary for faded obs: {sum}.");
        }

        // Near long.MaxValue tick does not overflow, and FadeWindowTicks == 0 / FadePerWindow == 0 disables fade.
        string slotBig = Path.Combine(root, "big-tick.sim");
        using var sBig = EngineSession.Connect(Manifest("w-big-tick"), slotBig);
        sBig.RegisterActor("ada");
        sBig.SetMemoryPolicy(new(1, RetainWeighty: 4, FadePerWindow: 0, FadeWindowTicks: 0, LifetimeFloorWeight: 1001));
        sBig.Observe(new("ev-0", 0, "No fade.", ["ada"], Kind: "k") { Weight = 300 });
        sBig.Observe(new("ev-max", long.MaxValue - 5, "Far tick.", ["ada"], Kind: "k") { Weight = 400 });
        var rec0 = sBig.Recall("ada", orderBy: "weight", asOfTick: long.MaxValue - 5);
        Require(rec0[0].EventId == "ev-max" && rec0[1].EffectiveWeight == 300, "No-fade mode altered weight.");

        sBig.SetMemoryPolicy(new(2, RetainWeighty: 4, FadePerWindow: 1, FadeWindowTicks: 100, LifetimeFloorWeight: 900));
        var recFade = sBig.Recall("ada", orderBy: "weight");
        Require(recFade.Single(r => r.EventId == "ev-0").EffectiveWeight == 0 &&
                recFade.Single(r => r.EventId == "ev-max").EffectiveWeight == 400,
            "Large-tick fade overflowed or skipped.");
    }

    // Universal folding across saves, LatestText / FirstTick updates, InspectActor & SearchContext exclusion, cap eviction, and multi-witness parity.
    private static void CheckUniversalFoldingRoutineSummariesAndPrivacy(string root)
    {
        string slot = Path.Combine(root, "summaries-privacy.sim");
        var mf = Manifest("w-sum", ["identity", "retrieval"], [], "br2",
            new CompactionPolicy(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1));

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 1, FadePerWindow: 50, FadeWindowTicks: 10, LifetimeFloorWeight: 900, MaxRoutineSummaries: 3));

            // Multi-witness obs at tick 5 (shared, retained temporarily if weighty, or folded):
            // Weight=150 at tick 5 -> at tick 25 loses 2*50=100 (ew=50>0, stays in Save 1); at tick 35 loses 3*50=150 (ew=0, folds in Save 2)!
            s.Observe(new("fade-later", 5, "Earlier harbor check at 5.", ["alice", "bob"], Site: "port", Kind: "patrol", Subject: "dock") { Weight = 150 });
            // Newer routine at ticks 10 and 20 for same key on alice -> fold on Save 1!
            s.Observe(new("p-10", 10, "Harbor quiet at 10.", ["alice"], Site: "port", Kind: "patrol", Subject: "dock"));
            s.Observe(new("p-20", 20, "Harbor quiet at 20.", ["alice"], Site: "port", Kind: "patrol", Subject: "dock"));
            // Second summary key for alice + third newest obs keeping RetainObservations=1 occupied:
            s.Observe(new("m-15", 15, "Stocked crates.", ["alice"], Site: "store", Kind: "stock", Subject: "crate"));
            s.Observe(new("new-a", 25, "Final round at 25.", ["alice"], Site: "gate", Kind: "guard", Subject: "wall"));
            s.Observe(new("new-b", 25, "Bob round at 25.", ["bob"], Site: "gate", Kind: "guard", Subject: "wall"));

            // Running world folds NOTHING until save/reopen!
            Require(s.RecallSummaries("alice").Length == 0, "Running world must not fold before br2 save/reopen.");
            Require(s.InspectActor(new("alice", "actor")).Epistemic.RoutineSummaries!.Length == 0, "Running inspector must see empty summaries.");
            s.Save();
        }

        // After Save 1: alice kept fade-later (weight 150 -> ew 50 > 0) + new-a (recent 1). Folded p-10, p-20, m-15 into 2 keys!
        using (var s1 = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
        {
            var sums = s1.RecallSummaries("alice");
            Require(sums.Length == 2, $"Expected 2 summaries for alice, got {sums.Length}.");
            var dock = sums.Single(x => x.Kind == "patrol" && x.Site == "port" && x.Subject == "dock");
            Require(dock.Count == 2 && dock.FirstTick == 10 && dock.LastTick == 20 && dock.LatestText == "Harbor quiet at 20.",
                $"Unexpected dock summary after Save 1: {dock}.");
            // Summaries NEVER leak into SearchContext or ReadAccount or external ObserverId!
            var sr = s1.SearchContext(new("alice", "quiet", 25, ListenerId: "alice"));
            var sr2 = s1.SearchContext(new("alice", "Stocked crates", 25, ListenerId: "alice"));
            Require(sr.Hits.Length == 0 && sr2.Hits.Length == 0, $"Folded summary leaked into SearchContext: {sr.Hits.Length}/{sr2.Hits.Length}.");
            var readFolded = s1.ReadAccount(new("alice", 25, new("memory", "p-20")));
            Require(readFolded.Status == "unknown" && readFolded.Citation == null, $"Folded obs leaked in ReadAccount: {readFolded}.");
            var inspSelf = s1.InspectActor(new("alice", "actor", MemoryLimit: 8));
            var inspWorld = s1.InspectActor(new("alice", "world", MemoryLimit: 8) { MemoryOrderBy = "weight" });
            var inspPeer = s1.InspectActor(new("alice", "actor", ObserverId: "bob", MemoryLimit: 8));
            Require(inspSelf.Epistemic.RoutineSummaries!.Length == 2 &&
                    inspWorld.Epistemic.RoutineSummaries!.Length == 2 &&
                    inspPeer.Epistemic.RoutineSummaries == null,
                "InspectActor privacy or RoutineSummaries mismatch.");
            Require(inspWorld.Epistemic.Memories[0].EventId == "fade-later", "InspectActor MemoryOrderBy weight failed.");

            // Advance world clock to tick 35 -> fade-later (weight 150, tick 5, diff 30 -> 3 windows * 50 = 150 loss -> 0!) folds on Save 2!
            // Also add a new key (repair@26) + guard@25 folding so Save 2 triggers MaxRoutineSummaries=3 oldest-LastTick eviction (stock@15 evicted)!
            s1.Observe(new("other-26", 26, "Mended cart.", ["alice"], Site: "shed", Kind: "repair", Subject: "cart"));
            s1.Observe(new("newest-35", 35, "All calm at 35.", ["alice"], Site: "gate", Kind: "guard", Subject: "wall"));
            s1.Save();
        }

        using (var s2 = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
        {
            var sums2 = s2.RecallSummaries("alice");
            // dock updated FirstTick from 10 -> 5 (fade-later had tick 5!) while keeping LastTick == 20 and LatestText == "Harbor quiet at 20."!
            // store/stock/crate had LastTick 15 (< dock@20, guard@25, repair@26) so store/stock/crate was evicted under MaxRoutineSummaries=3!
            Require(sums2.Length == 3, $"Expected MaxRoutineSummaries cap 3 after Save 2, got {sums2.Length}.");
            var dock2 = sums2.Single(x => x.Kind == "patrol");
            Require(dock2.Count == 3 && dock2.FirstTick == 5 && dock2.LastTick == 20 && dock2.LatestText == "Harbor quiet at 20.",
                $"Expected older fade-later to extend FirstTick=5 without clobbering LatestText: {dock2}.");
            Require(sums2.Any(x => x.Kind == "repair") && !sums2.Any(x => x.Kind == "stock"),
                "Expected oldest LastTick summary (stock@15) to be evicted.");

            // Bob had only fade-later folded -> Bob's independent summary starts at dock Count=1.
            var bobSum = s2.RecallSummaries("bob").Single();
            Require(bobSum.Kind == "patrol" && bobSum.Count == 1 && bobSum.FirstTick == 5 && bobSum.LastTick == 5,
                $"Expected independent multi-witness fold count on bob: {bobSum}.");

            // Trimming via SetMemoryPolicy shrinks stored summaries immediately!
            s2.SetMemoryPolicy(new(Revision: 2, RetainWeighty: 1, FadePerWindow: 50, FadeWindowTicks: 10, LifetimeFloorWeight: 900, MaxRoutineSummaries: 1));
            var trimmed = s2.RecallSummaries("alice");
            Require(trimmed.Length == 1 && trimmed[0].Kind == "repair", $"Expected immediate trim to newest summary: {trimmed.Length}.");

            // Re-folding an evicted summary (stock) restarts Count at 1 ("at least").
            s2.Observe(new("m-36", 36, "Stocked crates again.", ["alice"], Site: "store", Kind: "stock", Subject: "crate"));
            s2.Observe(new("keep-37", 37, "Stay.", ["alice"], Site: "gate", Kind: "guard", Subject: "wall"));
            s2.Save();
        }

        using var s3 = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
        var restarted = s3.RecallSummaries("alice").Single();
        Require(restarted.Kind == "stock" && restarted.Count == 1 && restarted.FirstTick == 36 && restarted.LatestText == "Stocked crates again.",
            $"Evicted summary did not restart cleanly at Count=1: {restarted}.");
    }

    // Saving twice in a row + Save -> Open -> Save keeps exact identical bytes / MemoryImage JSON with zero double-counting.
    private static void CheckSaveIdempotencyAndDoubleSaveStability(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"idem-{tag}.sim");
            var mf = Manifest($"w-idem-{tag}", encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 2, RetainTransfers: 2, RetainUses: 2) : null);

            byte[] save1Bytes;
            byte[] export1;
            byte[] export2;
            string memJson1;
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.RegisterActor("ada");
                s.SetMemoryPolicy(new(1, RetainWeighty: 2, FadePerWindow: 5, FadeWindowTicks: 10, LifetimeFloorWeight: 800, MaxRoutineSummaries: 16));
                for (int i = 0; i < 10; i++)
                    s.Observe(new($"o-{i:D2}", i + 1, $"Event {i}.", ["ada"], Kind: "work", Subject: "mill") { Weight = i == 0 ? 850 : 10 });
                export1 = s.ExportCheckpointBytes(out string sha1);
                export2 = s.ExportCheckpointBytes(out string sha2);
                if (enc != "br2")
                {
                    Require(sha1 == sha2 && export1.SequenceEqual(export2), $"ExportCheckpointBytes twice diverged ({tag}).");
                }
                else
                {
                    using var re1 = EngineSession.OpenFromBytes(mf, export1, sha1);
                    using var re2 = EngineSession.OpenFromBytes(mf, export2, sha2);
                    Require(re1.ReadStats().Epoch!.Sequence + 1 == re2.ReadStats().Epoch!.Sequence,
                        "Expected br2 export epoch sequence to advance monotonically.");
                    Require(re1.Recall("ada", orderBy: "weight").SequenceEqual(re2.Recall("ada", orderBy: "weight")) &&
                            re1.RecallSummaries("ada").SequenceEqual(re2.RecallSummaries("ada")),
                        "Repeated br2 ExportCheckpointBytes altered memory or routine summaries.");
                }
                s.Save();
                save1Bytes = File.ReadAllBytes(slot);
                memJson1 = SaveEdits.Read(slot)["memory"]!.ToJsonString();
                s.Save();
                byte[] save2Bytes = File.ReadAllBytes(slot);
                if (enc != "br2")
                    Require(save1Bytes.SequenceEqual(save2Bytes), $"Save twice altered bytes ({tag}).");
                else
                    Require(SaveEdits.Read(slot)["memory"]!.ToJsonString() == memJson1, "br2 Save twice altered memory image.");
            }

            using (var r = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
            {
                r.Save();
                if (enc != "br2")
                    Require(File.ReadAllBytes(slot).SequenceEqual(save1Bytes), $"Save->Open->Save altered bytes ({tag}).");
                else
                    Require(SaveEdits.Read(slot)["memory"]!.ToJsonString() == memJson1, "Save->Open->Save double-counted or altered br2 memory image.");
            }
        }
    }

    // Weight is part of observation identity (live and folded), while null Weight keeps v6 fingerprint compatibility.
    private static void CheckWeightIdentityAndFoldedFingerprints(string root)
    {
        string slot = Path.Combine(root, "weight-id.sim");
        var mf = Manifest("w-wid", encoding: "br2", compaction: new CompactionPolicy(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1));
        Observation w500 = new("obs-w500", 1, "Weighted obs.", ["ada"], Kind: "k") { Weight = 500 };
        Observation wNull = new("obs-wnull", 2, "Unweighted obs.", ["ada"], Kind: "k");

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.RegisterActor("ada");
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 8));
            Require(s.Observe(w500), "Expected w500 observe true.");
            Require(!s.Observe(w500), "Expected identical live replay false.");
            Reject<InvalidOperationException>(() => s.Observe(w500 with { Weight = 400 }), "already identifies a different observation");
            Reject<InvalidOperationException>(() => s.Observe(w500 with { Weight = null }), "already identifies a different observation");

            Require(s.Observe(wNull), "Expected wNull observe true.");
            Reject<InvalidOperationException>(() => s.Observe(wNull with { Weight = 0 }), "already identifies a different observation");
            s.Observe(new("obs-keep", 3, "Keep.", ["ada"], Kind: "k"));
            s.Save();
        }

        // Verify legacy Fingerprint without weight matches exact v6 hash (no "weight" field when null)!
        var memNode = SaveEdits.Read(slot)["memory"]!;
        Require(memNode["events"]!.AsArray().Single()!["weight"] == null, "Unweighted kept observation leaked null weight key.");

        using var r = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
        Require(!r.Observe(w500), "Folded weighted observation failed idempotent replay.");
        Reject<InvalidOperationException>(() => r.Observe(w500 with { Weight = 400 }), "already identifies a different observation");
        Reject<InvalidOperationException>(() => r.Observe(w500 with { Weight = null }), "already identifies a different observation");

        Require(!r.Observe(wNull), "Folded unweighted observation failed idempotent replay.");
        Reject<InvalidOperationException>(() => r.Observe(wNull with { Weight = 0 }), "already identifies a different observation");
        Reject<InvalidOperationException>(() => r.Observe(wNull with { Weight = 100 }), "already identifies a different observation");
    }

    // Argument guards, corrupt save rejections via SaveEdits, counterfactual fork isolation, and parked memory persistence.
    private static void CheckValidationTamperForkAndParkedMemory(string root)
    {
        string badSlot = Path.Combine(root, "guards.sim");
        using (var s = EngineSession.Connect(Manifest("w-guards", ["identity"]), badSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            Reject<ArgumentException>(() => s.Observe(new("neg", 0, "Text", ["ada"]) { Weight = -1 }), "weight");
            Reject<ArgumentException>(() => s.Observe(new("hi", 0, "Text", ["ada"]) { Weight = 1001 }), "weight");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(0)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, RetainWeighty: 257)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, FadePerWindow: 1001)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, FadeWindowTicks: 1_000_001)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, FadePerWindow: 5, FadeWindowTicks: 0)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, LifetimeFloorWeight: 0)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, LifetimeFloorWeight: 1002)), "policy");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(1, MaxRoutineSummaries: 257)), "policy");
            Require(s.SetMemoryPolicy(new(1, RetainWeighty: 2, MaxRoutineSummaries: 2)), "Expected valid policy.");
            Require(!s.SetMemoryPolicy(new(1, RetainWeighty: 2, MaxRoutineSummaries: 2)), "Expected identical policy false.");
            Reject<ArgumentException>(() => s.SetMemoryPolicy(new(3, RetainWeighty: 3)), "revision");
            Reject<ArgumentException>(() => s.Recall("ada", orderBy: "invalid"), "order");
            Reject<ArgumentException>(() => s.Recall("ada", asOfTick: -1), "asOfTick");
            Reject<ArgumentException>(() => s.InspectActor(new("ada") { MemoryOrderBy = "invalid" }), "memoryOrderBy");

            // Fork isolation: policy & weighted memory mutations inside fork do not leak back to parent.
            var fk = s.OpenFork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 10));
            var fs = s.RequireFork(fk.ForkId);
            fs.SetMemoryPolicy(new(2, RetainWeighty: 8, MaxRoutineSummaries: 4));
            fs.Observe(new("fk-1", 1, "Fork only.", ["ada"]) { Weight = 700 });
            Require(fs.Recall("ada", orderBy: "weight").Single().EventId == "fk-1", "Fork recall failed.");
            s.CloseFork(fk.ForkId);
            Require(s.Recall("ada").Length == 0, "Fork observation leaked to parent.");
        }

        // Tamper rejections on br2 checkpoint with compacted routineSummaries.
        string br2Slot = Path.Combine(root, "tamper-br2.sim");
        var br2Mf = Manifest("w-tbr2", ["identity"], [], "br2", new CompactionPolicy(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1));
        using (var s = EngineSession.Connect(br2Mf, br2Slot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 1, MaxRoutineSummaries: 2));
            s.Observe(new("a1", 1, "Work 1.", ["ada"], Site: "s1", Kind: "k1", Subject: "sub1"));
            s.Observe(new("a2", 2, "Work 2.", ["ada"], Site: "s1", Kind: "k1", Subject: "sub1"));
            s.Observe(new("a3", 3, "Keep a.", ["ada"], Site: "s2", Kind: "k2", Subject: "sub2"));
            s.Save();
        }

        JsonObject FirstSummary(JsonObject doc) =>
            doc["memory"]!["routineSummaries"]!.AsArray()[0]!["summaries"]!.AsArray()[0]!.AsObject();

        SaveEdits.Refuse(br2Mf, br2Slot, "routine memory summary", d => FirstSummary(d)["count"] = 0);
        SaveEdits.Refuse(br2Mf, br2Slot, "routine memory summary", d => FirstSummary(d)["lastTick"] = 0); // < FirstTick (1)
        SaveEdits.Refuse(br2Mf, br2Slot, "routine memory summary", d => FirstSummary(d)["lastTick"] = 999); // > FoldedThroughTick
        SaveEdits.Refuse(br2Mf, br2Slot, "routine memory summary", d => FirstSummary(d)["count"] = 999); // > FoldedCount
        SaveEdits.Refuse(br2Mf, br2Slot, "routine memory summary", d => FirstSummary(d)["latestText"] = "   ");
        SaveEdits.Refuse(br2Mf, br2Slot, "Unsorted or duplicate routine summary key", d =>
        {
            var arr = d["memory"]!["routineSummaries"]!.AsArray()[0]!["summaries"]!.AsArray();
            arr.Add(arr[0]!.DeepClone());
        });
        SaveEdits.Refuse(br2Mf, br2Slot, "Invalid routine summary bucket count", d =>
        {
            var arr = d["memory"]!["routineSummaries"]!.AsArray()[0]!["summaries"]!.AsArray();
            for (int i = 0; i < 2; i++)
            {
                var dup = arr[0]!.DeepClone()!.AsObject();
                dup["subject"] = $"extra{i}";
                arr.Add(dup);
            }
        });
        SaveEdits.Refuse(br2Mf, br2Slot, "Invalid routine summary actor", d =>
            d["memory"]!["routineSummaries"]!.AsArray()[0]!["actorId"] = "ghost");
        SaveEdits.Refuse(br2Mf, br2Slot, "Unsorted or duplicate actor routine summaries", d =>
        {
            var actorsArr = d["memory"]!["routineSummaries"]!.AsArray();
            var clone = actorsArr[0]!.DeepClone()!.AsObject();
            actorsArr.Add(clone);
        });
        SaveEdits.Refuse(br2Mf, br2Slot, "Invalid routine memory summaries", d =>
            d["memory"]!.AsObject().Remove("policy"));
        SaveEdits.Refuse(br2Mf, br2Slot, "Invalid routine memory summaries", d =>
        {
            d["memory"]!.AsObject().Remove("compacted");
            d["epoch"]!["foldedObservations"] = 0;
        });
        SaveEdits.Refuse(br2Mf, br2Slot, "Invalid routine memory summaries", d =>
            d["memory"]!["policy"]!["maxRoutineSummaries"] = 0);
        SaveEdits.Refuse(br2Mf, br2Slot, "Observation weight", d =>
            d["memory"]!["events"]!.AsArray()[0]!["weight"] = 1001);
        SaveEdits.Refuse(br2Mf, br2Slot, "memory retention policy", d =>
            d["memory"]!["policy"]!["retainWeighty"] = 257);

        // Plain/br1 checkpoint with injected routineSummaries is rejected!
        string plainSlot = Path.Combine(root, "plain-inject.sim");
        var plainMf = Manifest("w-pinj", ["identity"]);
        using (var sp = EngineSession.Connect(plainMf, plainSlot))
        {
            sp.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            sp.SetMemoryPolicy(new(1));
            sp.Observe(new("p1", 1, "Hi.", ["ada"]));
            sp.Save();
        }
        SaveEdits.Refuse(plainMf, plainSlot, "non-epoch checkpoint", d =>
        {
            d["memory"]!["routineSummaries"] = new JsonArray();
        }, seal: false);

        // Parked memory: disable "memory" -> save -> reopen -> re-enable "memory": Policy & RoutineSummaries survive intact!
        var parkedMf = new HostManifest(1, "w-tbr2", ["actorIds"], ["identity"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1)
        };
        using (var sPark = EngineSession.Connect(br2Mf, br2Slot))
        {
            sPark.Configure(parkedMf);
            Reject<InvalidOperationException>(() => sPark.RecallSummaries("ada"), "disabled");
            sPark.Save();
        }
        using (var sReenable = EngineSession.OpenVerified(parkedMf, br2Slot, DigestHex(br2Slot)))
        {
            sReenable.Configure(br2Mf);
            Require(sReenable.RecallSummaries("ada").Single().Count == 2, "Parked memory lost RoutineSummaries on Configure.");
            Require(sReenable.SetMemoryPolicy(new(2, RetainWeighty: 1, MaxRoutineSummaries: 2)), "Parked memory lost Policy revision.");
        }
    }

    private static void CheckOwnOutcomesAndSaturationAndTieBreaks(string root)
    {
        // (a) OwnOutcomes fold into RoutineSummaries with empty foldedHashes.
        string ownSlot = Path.Combine(root, "own-sum.sim");
        var ownMf = Manifest("w-own-sum", ["identity", "behavior"],
            ["opportunities", "actionOutcomes", "significantEvents"], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(ownMf, ownSlot))
        {
            s.DefineNeed(new("food", 100, 0));
            s.DefineResource(new("bread", 1_000));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 1)]));
            s.SupplyTarget(new("table", "bread", 1_000, 1));
            s.BindActor(new("p0", "p0", "person", Capabilities: ["witness"]));
            s.AddNeed(new("p0", "food", 0));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 8));
            for (int turn = 1; turn <= 3; turn++)
            {
                string intentId = s.ChooseAction(new("p0", turn, 2 * turn, [new("table", 0)])).Intent!.IntentId;
                s.ResolveAction(new("p0", intentId, 2 * turn + 1, false));
            }
            s.Save();
        }
        var ownMem = SaveEdits.Read(ownSlot)["memory"]!.AsObject();
        Require((int)ownMem["compacted"]!["foldedCount"]! == 3 && ownMem["compacted"]!["foldedHashes"]!.AsObject().Count == 0,
            "OwnOutcomes did not fold without hashes.");
        using (var reOwn = EngineSession.OpenVerified(ownMf, ownSlot, DigestHex(ownSlot)))
        {
            var sum = reOwn.RecallSummaries("p0").Single();
            Require(sum.Count == 3 && sum.Kind == "behavior" && sum.Site == "table" && sum.Subject == "eat",
                $"Unexpected OwnOutcomes routine summary: {sum}.");
        }

        // (b) FoldedCount & RoutineMemorySummary.Count both saturate cleanly at int.MaxValue.
        string satSlot = Path.Combine(root, "sat.sim");
        var satMf = Manifest("w-sat", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 1, RetainTransfers: 1, RetainUses: 1));
        using (var s = EngineSession.Connect(satMf, satSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 8));
            for (int i = 0; i < 3; i++)
                s.Observe(new($"s-{i}", i + 1, $"Mill #{i}.", ["ada"], Site: "mill", Kind: "chore", Subject: "flour"));
            s.Save();
        }
        SaveEdits.Open(satMf, satSlot, d =>
        {
            d["memory"]!["compacted"]!["foldedCount"] = int.MaxValue - 2;
            d["epoch"]!["foldedObservations"] = int.MaxValue - 2;
            d["memory"]!["routineSummaries"]![0]!["summaries"]![0]!["count"] = int.MaxValue - 2;
        }, opened =>
        {
            for (int i = 3; i < 8; i++)
                opened.Observe(new($"s-{i}", i + 1, $"Mill #{i}.", ["ada"], Site: "mill", Kind: "chore", Subject: "flour"));
            opened.Save();
            byte[] satBytes = opened.ExportCheckpointBytes(out string satSha);
            using var reSat = EngineSession.OpenFromBytes(satMf, satBytes, satSha);
            var sum = reSat.RecallSummaries("ada").Single();
            Require(sum.Count == int.MaxValue && reSat.ReadStats().Epoch!.FoldedObservations == int.MaxValue &&
                    opened.ReadStats().Epoch!.FoldedObservations == int.MaxValue,
                $"Expected saturation at int.MaxValue, got summary={sum.Count}, epoch={reSat.ReadStats().Epoch!.FoldedObservations}.");
        });

        // (b2) Multi-bucket saturation: FoldedCount saturates at int.MaxValue while per-actor summary counts sum > int.MaxValue.
        string satMultiSlot = Path.Combine(root, "sat-multi.sim");
        var satMultiMf = Manifest("w-satm", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(satMultiMf, satMultiSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 8));
            s.Observe(new("m-a", 1, "Mill 0.", ["ada"], Site: "mill", Kind: "chore", Subject: "flour"));
            s.Observe(new("m-b", 2, "Bake 0.", ["ada"], Site: "oven", Kind: "chore", Subject: "bread"));
            s.Save();
        }
        SaveEdits.Open(satMultiMf, satMultiSlot, d =>
        {
            d["memory"]!["compacted"]!["foldedCount"] = int.MaxValue - 1;
            d["epoch"]!["foldedObservations"] = int.MaxValue - 1;
            var arr = d["memory"]!["routineSummaries"]![0]!["summaries"]!.AsArray();
            arr[0]!["count"] = 1_500_000_000;
            arr[1]!["count"] = 647_483_646; // 1_500_000_000 + 647_483_646 == int.MaxValue - 1
        }, opened =>
        {
            opened.Observe(new("m-a2", 3, "Mill 1.", ["ada"], Site: "mill", Kind: "chore", Subject: "flour"));
            opened.Observe(new("m-b2", 4, "Bake 1.", ["ada"], Site: "oven", Kind: "chore", Subject: "bread"));
            opened.Save();
            byte[] satBytes = opened.ExportCheckpointBytes(out string satSha);
            using var reMulti = EngineSession.OpenFromBytes(satMultiMf, satBytes, satSha);
            var sums = reMulti.RecallSummaries("ada");
            long total = sums.Sum(x => x.Count);
            Require(reMulti.ReadStats().Epoch!.FoldedObservations == int.MaxValue && total == (long)int.MaxValue + 1,
                $"Multi-bucket saturation failed reopen: folded={reMulti.ReadStats().Epoch!.FoldedObservations}, sum={total}.");
        });

        // (c) Eviction tie-breakers: equal LastTick -> smaller Count evicted first; equal (LastTick, Count) -> smaller (Kind, Site, Subject) incl. null evicted first.
        string tieCountSlot = Path.Combine(root, "tie-count.sim");
        var tieMf = Manifest("w-tie-cnt", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(tieMf, tieCountSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 1));
            for (int i = 0; i < 3; i++)
                s.Observe(new($"h-{i}", 8 + i, $"High {i}.", ["ada"], Site: "s", Kind: "k", Subject: "high"));
            s.Observe(new("l-0", 10, "Low 0.", ["ada"], Site: "s", Kind: "k", Subject: "low"));
            s.Save();
        }
        using (var rCount = EngineSession.OpenVerified(tieMf, tieCountSlot, DigestHex(tieCountSlot)))
            Require(rCount.RecallSummaries("ada").Single().Subject == "high", "Expected higher Count summary to survive LastTick tie.");

        string tieKeySlot = Path.Combine(root, "tie-key.sim");
        using (var s = EngineSession.Connect(tieMf with { World = "w-tie-key" }, tieKeySlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 1));
            s.Observe(new("k-null", 5, "All null.", ["ada"]));
            s.Observe(new("k-a-null", 5, "Kind a.", ["ada"], Kind: "a"));
            s.Observe(new("k-a-b", 5, "Kind a site b.", ["ada"], Kind: "a", Site: "b"));
            s.Save();
        }
        using (var rKey = EngineSession.OpenVerified(tieMf with { World = "w-tie-key" }, tieKeySlot, DigestHex(tieKeySlot)))
        {
            var survivor = rKey.RecallSummaries("ada").Single();
            Require(survivor.Kind == "a" && survivor.Site == "b",
                $"Expected null-before-non-null ascending key eviction to leave ('a','b',null), got {survivor}.");
        }

        // (d) Equal (EffectiveWeight, Tick) -> EventId ascending tie-break on BOTH Pass 2 retention and Recall(orderBy: "weight").
        string eidSlot = Path.Combine(root, "eid-tie.sim");
        using (var s = EngineSession.Connect(tieMf with { World = "w-eid-tie" }, eidSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 1, MaxRoutineSummaries: 8));
            s.Observe(new("ev-b", 10, "B.", ["ada"], Kind: "k") { Weight = 500 });
            s.Observe(new("ev-a", 10, "A.", ["ada"], Kind: "k") { Weight = 500 });
            Require(s.Recall("ada", limit: 1, orderBy: "weight").Single().EventId == "ev-a",
                "Live Recall(orderBy: 'weight') did not break tie by EventId asc.");
            s.Save();
        }
        using (var rEid = EngineSession.OpenVerified(tieMf with { World = "w-eid-tie" }, eidSlot, DigestHex(eidSlot)))
            Require(rEid.Recall("ada", limit: 8).Single().EventId == "ev-a",
                "Pass 2 RetainWeighty did not break (EffectiveWeight, Tick) tie by EventId asc.");
    }

    private static void CheckPolicyEdgeCasesFiltersBr1AndEconomyOnlyActor(string root)
    {
        // MaxRoutineSummaries: 0 (initial and shrinking >0 -> 0) + FadePerWindow: 0 with FadeWindowTicks > 0 + Recall/RecallSummaries filters & guards.
        string slot = Path.Combine(root, "edge-filters.sim");
        var mf = Manifest("w-edge", ["identity", "economy"], ["accountIds", "openingBalances"], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.OpenAccount(new("trader", "coin", 10));

            // Initial MaxRoutineSummaries: 0 omits summaries on br2 save.
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, FadePerWindow: 0, FadeWindowTicks: 50, LifetimeFloorWeight: 800, MaxRoutineSummaries: 0));
            s.Observe(new("nofade", 10, "No fade.", ["ada"], Site: "s1", Kind: "k1", Subject: "sub1") { Weight = 300 });
            s.Observe(new("later-40", 40, "Mid.", ["ada"], Site: "s2", Kind: "k2", Subject: "sub2"));
            s.Observe(new("later-50000", 50_000, "Far.", ["ada"], Site: "s2", Kind: "k2", Subject: "sub2"));

            // FadePerWindow: 0 with FadeWindowTicks: 50 keeps exact Weight even at tick 50_000!
            Require(s.Recall("ada", orderBy: "weight").Single(r => r.EventId == "nofade").EffectiveWeight == 300,
                "FadePerWindow: 0 altered EffectiveWeight.");

            // Recall orderBy: "recent" with asOfTick evaluates cutoff and EffectiveWeight at asOfTick!
            var recRecent = s.Recall("ada", limit: 8, orderBy: "recent", asOfTick: 40);
            Require(recRecent.Select(r => r.EventId).SequenceEqual(["nofade", "later-40"]) &&
                    recRecent[0].EffectiveWeight == 300 && recRecent[1].EffectiveWeight == 0,
                "Recall(orderBy: 'recent', asOfTick) failed.");

            // InspectActor with HasMemoryPolicy == true on an economy-only actor (not in memory!) succeeds without throwing!
            var trWorld = s.InspectActor(new("trader", "world"));
            var trSelf = s.InspectActor(new("trader", "actor"));
            var trPeer = s.InspectActor(new("trader", "actor", ObserverId: "ada"));
            Require(trWorld.Epistemic.RoutineSummaries!.Length == 0 &&
                    trSelf.Epistemic.RoutineSummaries!.Length == 0 &&
                    trPeer.Epistemic.RoutineSummaries == null,
                "InspectActor on economy-only actor failed RoutineSummaries contract.");

            // RecallSummaries validation guards before any summaries exist:
            Reject<ArgumentOutOfRangeException>(() => s.RecallSummaries("ada", limit: 0));
            Reject<ArgumentOutOfRangeException>(() => s.RecallSummaries("ada", limit: 257));
            Reject<ArgumentException>(() => s.RecallSummaries("ghost"), "Unknown actor");
            Reject<ArgumentException>(() => s.RecallSummaries("   "));
            Reject<ArgumentException>(() => s.RecallSummaries("ada", subject: "   "));
            Reject<ArgumentException>(() => s.RecallSummaries("ada", kind: new string('x', 257)));

            s.Save();
        }
        Require(!SaveEdits.Read(slot)["memory"]!.AsObject().ContainsKey("routineSummaries"),
            "MaxRoutineSummaries: 0 wrote routineSummaries into checkpoint.");

        using (var s2 = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
        {
            Require(s2.RecallSummaries("ada").Length == 0, "Expected empty summaries with MaxRoutineSummaries: 0.");
            s2.SetMemoryPolicy(new(2, RetainWeighty: 0, MaxRoutineSummaries: 8));
            s2.Observe(new("f1", 50_001, "One.", ["ada"], Kind: "haul", Subject: "timber"));
            s2.Observe(new("f2", 50_002, "Two.", ["ada"], Kind: "haul", Subject: "stone"));
            s2.Observe(new("f3", 50_003, "Three.", ["ada"], Kind: "trade", Subject: "timber"));
            s2.Save();
        }

        using (var s3 = EngineSession.OpenVerified(mf, slot, DigestHex(slot)))
        {
            Require(s3.RecallSummaries("ada").Length == 3, "Expected 3 summaries across kinds/subjects.");
            Require(s3.RecallSummaries("ada", limit: 1).Length == 1, "RecallSummaries limit failed.");
            Require(s3.RecallSummaries("ada", subject: "timber").Length == 2, "RecallSummaries subject filter failed.");
            Require(s3.RecallSummaries("ada", kind: "haul").Length == 2, "RecallSummaries kind filter failed.");
            Require(s3.RecallSummaries("ada", subject: "timber", kind: "haul").Single().Count == 1, "RecallSummaries combined filter failed.");

            // Shrinking MaxRoutineSummaries >0 -> 0 clears immediately and omits from next br2 save!
            s3.SetMemoryPolicy(new(3, RetainWeighty: 0, MaxRoutineSummaries: 0));
            Require(s3.RecallSummaries("ada").Length == 0, "Shrinking MaxRoutineSummaries -> 0 did not clear immediately.");
            s3.Save();
        }
        Require(!SaveEdits.Read(slot)["memory"]!.AsObject().ContainsKey("routineSummaries"),
            "Shrinking MaxRoutineSummaries -> 0 left routineSummaries in checkpoint.");

        // br1 checkpoint with injected routineSummaries is rejected on open!
        string br1Slot = Path.Combine(root, "br1-inject.sim");
        var br1Mf = Manifest("w-br1j", ["identity"], [], encoding: "br1");
        using (var sb = EngineSession.Connect(br1Mf, br1Slot))
        {
            sb.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            sb.SetMemoryPolicy(new(1));
            sb.Observe(new("b1", 1, "Hi.", ["ada"]));
            sb.Save();
        }
        SaveEdits.Refuse(br1Mf, br1Slot, "non-epoch checkpoint", d =>
        {
            d["memory"]!["routineSummaries"] = new JsonArray();
        }, seal: false);
    }

    // Covers the 26 mutation gaps identified in PR #474 review: non-memory world clock, witnessless (empty) retention,
    // no-filter asOfTick, weight+subject filter, no-policy EffectiveWeight==null, top-N summary limit, inspector limits,
    // damaged summary fields, large windows*fadePerWindow overflow, kept OwnOutcomes listing, and exhausted fork budgets.
    private static void CheckRemainingMutationAndValidationGaps(string root)
    {
        // 1. Non-memory world clock (chronicle/social) governs fade on BOTH Recall and br2 Save; future o.Tick never fades negatively.
        string clkSlot = Path.Combine(root, "nonmem-clock.sim");
        var clkMf = Manifest("w-nmc", ["identity", "chronicle"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(clkMf, clkSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 2, FadePerWindow: 10, FadeWindowTicks: 1, LifetimeFloorWeight: 900, MaxRoutineSummaries: 8));
            s.Observe(new("w100", 1, "At tick 1.", ["ada"], Kind: "k", Subject: "sub") { Weight = 150 });
            s.RecordChronicle(new("chr-11", 11, "fact", 50, "World moved to 11."));
            Require(s.Recall("ada", orderBy: "weight").Single().EffectiveWeight == 50,
                "Recall without asOfTick did not use Chronicle world clock.");
            s.RecordChronicle(new("chr-16", 16, "fact", 50, "World moved to 16."));
            Require(s.Recall("ada", orderBy: "weight").Single().EffectiveWeight == 0,
                "Recall did not fade to 0 at world clock 16.");
            s.Save();
        }
        using (var reClk = EngineSession.OpenVerified(clkMf, clkSlot, DigestHex(clkSlot)))
            Require(reClk.Recall("ada").Length == 0 && reClk.RecallSummaries("ada").Single().Count == 1,
                "Save did not fade against Chronicle world clock.");

        // 2. Witnessless (Witnesses: []) observations obey RetainObservations + RetainWeighty without polluting actor summaries.
        string wlSlot = Path.Combine(root, "witnessless.sim");
        var wlMf = Manifest("w-wl", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 2, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(wlMf, wlSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 1, MaxRoutineSummaries: 8));
            s.Observe(new("wl-h1", 1, "Witnessless heavy.", [], Kind: "k", Subject: "wl") { Weight = 900 });
            s.Observe(new("wl-h2", 2, "Witnessless lighter.", [], Kind: "k", Subject: "wl") { Weight = 500 });
            s.Observe(new("wl-r1", 3, "Witnessless mid.", [], Kind: "k", Subject: "wl"));
            s.Observe(new("wl-r2", 4, "Witnessless rec1.", [], Kind: "k", Subject: "wl"));
            s.Observe(new("wl-r3", 5, "Witnessless rec2.", [], Kind: "k", Subject: "wl"));
            s.Observe(new("ada-1", 6, "Ada obs.", ["ada"], Kind: "k"));
            s.Save();
        }
        var wlMem = SaveEdits.Read(wlSlot)["memory"]!;
        var wlKeptIds = wlMem["events"]!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        Require(wlKeptIds.SetEquals(["wl-h1", "wl-r2", "wl-r3", "ada-1"]),
            $"Unexpected witnessless retention set: {string.Join(",", wlKeptIds)}.");
        var wlHashes = wlMem["compacted"]!["foldedHashes"]!.AsObject();
        Require((int)wlMem["compacted"]!["foldedCount"]! == 2 && wlHashes.ContainsKey("wl-h2") && wlHashes.ContainsKey("wl-r1") && !wlMem.AsObject().ContainsKey("routineSummaries"),
            "Witnessless folded obs wrong count/hashes or leaked into routineSummaries.");

        // 3. Weight+subject filter, no-filter asOfTick, no-policy EffectiveWeight==null, top-N summaries, and inspector controls.
        string rdSlot = Path.Combine(root, "reading-inspector.sim");
        var rdMf = Manifest("w-rd", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(rdMf, rdSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.Observe(new("sub-b-hi", 1, "B heavy.", ["ada"], Kind: "k", Subject: "subB") { Weight = 900 });
            s.Observe(new("sub-a-lo", 2, "A light.", ["ada"], Kind: "k", Subject: "subA") { Weight = 100 });
            s.Observe(new("later-10", 10, "At ten.", ["ada"], Kind: "k"));
            Require(s.Recall("ada", limit: 8, orderBy: "recent").All(r => r.EffectiveWeight == null) &&
                    s.Recall("ada", limit: 8, orderBy: "weight").All(r => r.EffectiveWeight == null) &&
                    s.Recall("ada", limit: 8, asOfTick: 5).All(r => r.EffectiveWeight == null && r.Tick <= 5),
                "Expected EffectiveWeight == null without policy and cutoff with no subject/kind filter.");
            Require(s.Recall("ada", limit: 8, subject: "subA", orderBy: "weight").Single().EventId == "sub-a-lo",
                "Recall(orderBy: 'weight', subject) ignored subject filter.");
        }

        string sumOrdSlot = Path.Combine(root, "sum-order.sim");
        using (var s = EngineSession.Connect(rdMf with { World = "w-sum-ord" }, sumOrdSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, FadePerWindow: 10, FadeWindowTicks: 5, LifetimeFloorWeight: 900, MaxRoutineSummaries: 8));
            for (int t = 10; t <= 40; t += 10)
                s.Observe(new($"s-{t}", t, $"Step {t}.", ["ada"], Kind: "k", Subject: $"subj{t}"));
            s.Save();
        }
        using (var re = EngineSession.OpenVerified(rdMf with { World = "w-sum-ord" }, sumOrdSlot, DigestHex(sumOrdSlot)))
        {
            var top2 = re.RecallSummaries("ada", limit: 2);
            Require(top2.Select(x => x.Subject).SequenceEqual(["subj40", "subj30"]),
                $"RecallSummaries limit=2 returned wrong slice: {string.Join(",", top2.Select(x => x.Subject))}.");
            Reject<ArgumentException>(() => re.RecallSummaries("ada", asOfTick: -1), "asOfTick");
        }

        // Inspector limit, order, and EffectiveWeight checks + partial summary window (FirstTick=10, LastTick=20 -> omitted at 15).
        string inspSlot = Path.Combine(root, "insp-gaps.sim");
        using (var s = EngineSession.Connect(rdMf with { World = "w-insp" }, inspSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 2, FadePerWindow: 10, FadeWindowTicks: 5, LifetimeFloorWeight: 900, MaxRoutineSummaries: 8));
            s.Observe(new("f10", 10, "Fold 10.", ["ada"], Kind: "fold"));
            s.Observe(new("f20", 20, "Fold 20.", ["ada"], Kind: "fold"));
            s.Observe(new("w-hi", 25, "High.", ["ada"], Kind: "k") { Weight = 500 });
            s.Observe(new("w-lo", 30, "Low.", ["ada"], Kind: "k") { Weight = 200 });
            s.Save();
        }
        using (var re = EngineSession.OpenVerified(rdMf with { World = "w-insp" }, inspSlot, DigestHex(inspSlot)))
        {
            var lim0 = re.InspectActor(new("ada", "actor", MemoryLimit: 0));
            Require(lim0.Epistemic.Memories.Length == 0 && lim0.Epistemic.RoutineSummaries!.Length == 0, "MemoryLimit=0 leaked items.");
            var lim1W = re.InspectActor(new("ada", "actor", MemoryLimit: 1) { MemoryOrderBy = "weight" });
            Require(lim1W.Epistemic.Memories.Single().EventId == "w-hi" && lim1W.Epistemic.Memories[0].EffectiveWeight == 490,
                $"InspectActor weight order/value mismatch: {lim1W.Epistemic.Memories.FirstOrDefault()}.");
            var lim1R = re.InspectActor(new("ada", "actor", MemoryLimit: 1) { MemoryOrderBy = "recent" });
            Require(lim1R.Epistemic.Memories.Single().EventId == "w-lo", "InspectActor recent order/limit mismatch.");
            Require(re.InspectActor(new("ada", "actor", AsOfTick: 15)).Epistemic.RoutineSummaries!.Length == 0,
                "InspectActor leaked partial future summary at AsOfTick=15.");
        }

        // 4. All damaged save summary fields via SaveEdits.Refuse (including actor summary count sum > foldedCount).
        string dmgSlot = Path.Combine(root, "dmg-gaps.sim");
        var dmgMf = Manifest("w-dmg", ["identity"], [], "br2",
            new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(dmgMf, dmgSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, MaxRoutineSummaries: 8));
            s.Observe(new("d1", 1, "One.", ["ada"], Kind: "k1", Site: "s1", Subject: "sub1"));
            s.Observe(new("d2", 2, "Two.", ["ada"], Kind: "k2", Site: "s2", Subject: "sub2"));
            s.Save();
        }
        JsonObject DmgSummary(JsonObject d, int i = 0) => d["memory"]!["routineSummaries"]!.AsArray()[0]!["summaries"]!.AsArray()[i]!.AsObject();
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summary", d => DmgSummary(d)["firstTick"] = -1);
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summary", d => DmgSummary(d)["latestText"] = new string('x', 4097));
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summary", d => DmgSummary(d)["kind"] = "   ");
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summary", d => DmgSummary(d)["site"] = "");
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summary", d => DmgSummary(d)["subject"] = new string('s', 257));
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine memory summaries", d => d["memory"]!["routineSummaries"] = new JsonArray());
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine summary bucket count", d => d["memory"]!["routineSummaries"]![0]!["summaries"] = new JsonArray());
        SaveEdits.Refuse(dmgMf, dmgSlot, "routine summary actor", d => d["memory"]!["routineSummaries"]![0]!["actorId"] = "unregistered");
        SaveEdits.Refuse(dmgMf, dmgSlot, "summary count sum", d =>
        {
            DmgSummary(d, 0)["count"] = 2; // individually <= FoldedCount(2), but 2 + 1 = 3 > 2!
        });

        // 5. Large windows*fadePerWindow overflow safety + kept OwnOutcomes listing + fork budget exhaustion.
        string ownKeepSlot = Path.Combine(root, "own-keep.sim");
        var ownKeepMf = Manifest("w-own-keep", ["identity", "behavior"], ["opportunities", "actionOutcomes", "significantEvents"], "br2",
            new CompactionPolicy(RetainObservations: 1, RetainTransfers: 0, RetainUses: 0));
        using (var s = EngineSession.Connect(ownKeepMf, ownKeepSlot))
        {
            s.DefineNeed(new("food", 100, 0));
            s.DefineResource(new("bread", 1_000));
            s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 1)]));
            s.SupplyTarget(new("table", "bread", 1_000, 1));
            s.BindActor(new("p0", "p0", "person", Capabilities: ["witness"]));
            s.AddNeed(new("p0", "food", 0));
            s.SetMemoryPolicy(new(1, RetainWeighty: 0, FadePerWindow: 1000, FadeWindowTicks: 1, MaxRoutineSummaries: 8));
            s.Observe(new("max-fade", 0, "Old weighty.", ["p0"], Kind: "k") { Weight = 1000 });
            for (int turn = 1; turn <= 2; turn++)
            {
                string intentId = s.ChooseAction(new("p0", turn, 2 * turn, [new("table", 0)])).Intent!.IntentId;
                s.ResolveAction(new("p0", intentId, 2 * turn + 1, false));
            }
            Require(s.Recall("p0", asOfTick: 900_000_000_000L).Single(r => r.EventId == "max-fade").EffectiveWeight == 0,
                "Huge window fade overflowed instead of clamping to 0.");

            var fkRo = s.OpenFork(new ForkOptions(MaxOperations: 4, MaxTickAdvance: 10, ReadOnly: true));
            Reject<InvalidOperationException>(() => s.RequireFork(fkRo.ForkId).SetMemoryPolicy(new(2)), "read-only");
            s.CloseFork(fkRo.ForkId);

            var fkOne = s.OpenFork(new ForkOptions(MaxOperations: 1, MaxTickAdvance: 10));
            var f1 = s.RequireFork(fkOne.ForkId);
            _ = f1.SetMemoryPolicy(new(2)); // uses 1/1 op budget
            Reject<InvalidOperationException>(() => f1.SetMemoryPolicy(new(3)), "budget");
            s.CloseFork(fkOne.ForkId);

            s.Save();
        }
        var okMem = SaveEdits.Read(ownKeepSlot)["memory"]!;
        var okIds = okMem["ownOutcomes"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
        Require(okIds.Length == 1 && !okMem["compacted"]!["foldedHashes"]!.AsObject().ContainsKey(okIds[0]),
            "Kept OwnOutcomes missing from ownOutcomes list or leaked into foldedHashes.");
    }

    // 200 seeded random worlds without SetMemoryPolicy keep exact byte-for-byte legacy MemoryImage & Recollection shapes across multiple modules.
    private static void CheckTwoHundredRandomWorldsZeroDiffWithoutPolicy(string root)
    {
        for (int seed = 0; seed < 200; seed++)
        {
            bool br2 = seed >= 100;
            string enc = br2 ? "br2" : "plain";
            var mf = new HostManifest(
                1,
                $"rand-{seed}",
                ["actorIds", "witnesses", "opportunities", "actionOutcomes", "reportIntents", "significantEvents"],
                ["identity", "memory", "retrieval", "witnessReports", "behavior"])
            {
                CheckpointEncoding = br2 ? "br2" : null,
                Compaction = br2 ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 2, RetainUses: 2) : null
            };

            byte[] RunWorld(string slot)
            {
                var rng = new Random(seed + 7000);
                using (var s = EngineSession.Connect(mf, slot))
                {
                    s.DefineNeed(new("food", 100, 0));
                    s.DefineResource(new("bread", 1_000));
                    s.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 1)]));
                    s.SupplyTarget(new("table", "bread", 1_000, 1));
                    s.BindActor(new("a1", "a1", "person", Capabilities: ["witness"]));
                    s.BindActor(new("a2", "a2", "person", Capabilities: ["witness"]));
                    s.AddNeed(new("a1", "food", 0));

                    int n = 4 + rng.Next(12);
                    for (int i = 0; i < n; i++)
                    {
                        string[] w = rng.Next(3) switch { 0 => ["a1"], 1 => ["a2"], _ => ["a1", "a2"] };
                        string? site = rng.Next(2) == 0 ? $"s{rng.Next(2)}" : null;
                        string? kind = rng.Next(2) == 0 ? $"k{rng.Next(2)}" : null;
                        string? subj = rng.Next(2) == 0 ? $"sub{rng.Next(2)}" : null;
                        string eid = $"e-{seed}-{i}";
                        s.Observe(new(eid, i + 1, $"Note {i}.", w, site, kind, subj));
                        if (i == 0 && site != null && kind != null && w.Contains("a1"))
                            s.ReportFromMemory(new($"r-{seed}", "a1", eid));
                    }
                    var intent = s.ChooseAction(new("a1", 1, n + 1, [new("table", 0)])).Intent!;
                    s.ResolveAction(new("a1", intent.IntentId, n + 2, false));
                    _ = s.SearchContext(new("a1", "Note", n + 2, ListenerId: "a1"));
                    var rec = s.Recall("a1", limit: 8);
                    Require(rec.All(r => r.Weight == null && r.EffectiveWeight == null), $"Unexpected weight fields without policy in seed {seed}.");
                    var insp = s.InspectActor(new("a1", "actor"));
                    Require(insp.Epistemic.RoutineSummaries == null, $"Unexpected RoutineSummaries without policy in seed {seed}.");
                    s.Save();
                }
                return File.ReadAllBytes(slot);
            }

            string slot1 = Path.Combine(root, $"rnd-{seed}-1.sim");
            string slot2 = Path.Combine(root, $"rnd-{seed}-2.sim");
            byte[] b1 = RunWorld(slot1);
            byte[] b2 = RunWorld(slot2);
            Require(b1.SequenceEqual(b2), $"Non-deterministic checkpoint without policy in seed {seed} ({enc}).");

            var memObj = SaveEdits.Read(slot1)["memory"]!.AsObject();
            Require(!memObj.ContainsKey("policy") && !memObj.ContainsKey("routineSummaries"),
                $"Legacy checkpoint included retention metadata without policy in seed {seed} ({enc}).");
            string rawMem = memObj.ToJsonString();
            Require(!rawMem.Contains("\"weight\":", StringComparison.Ordinal),
                $"Legacy checkpoint included weight key without weight set in seed {seed} ({enc}).");

            File.Delete(slot1);
            File.Delete(slot1 + ".lock");
            File.Delete(slot2);
            File.Delete(slot2 + ".lock");
        }
    }
}
