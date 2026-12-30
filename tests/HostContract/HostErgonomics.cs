#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

internal static class HostErgonomics
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "ergonomics.sim");
        var manifest = new HostManifest(
            1,
            "ergonomics",
            ["actorIds", "witnesses", "accountIds", "openingBalances"],
            ["identity", "economy", "memory", "social", "affect", "chronicle"]);

        using var session = EngineSession.Connect(manifest, slot);
        Require(!session.DeltaFeedStatus().Active, "Delta feed should start inactive.");

        session.BindActor(new("hk-alice", "alice", "person", [], [], [], ["witness"]));
        session.BindActor(new("hk-bob", "bob", "person", [], [], [], ["witness"]));
        session.OpenAccount(new("alice", "coin", 100));
        session.OpenAccount(new("bob", "coin", 20));
        session.RecordSocial(new("p-alice", 0, "alice", "personality")
        {
            Personality = new(Honesty: 20, SelfInterest: 80, Loyalty: 20, Caution: 20)
        });
        session.Save();

        // 1. Typed Delta Feed: opt-in, idempotent start, private exclusion, cursor pagination, gap eviction
        var feedStatus = session.BeginDeltaFeed(new(Capacity: 16, IncludePrivate: false));
        Require(feedStatus.Active && feedStatus.Capacity == 16 && !feedStatus.IncludePrivate, "Delta feed did not activate.");
        var idemStatus = session.BeginDeltaFeed(new(Capacity: 16, IncludePrivate: false));
        Require(idemStatus.Capacity == 16, "Idempotent beginDeltaFeed failed.");

        bool rejectedChange = false;
        try { session.BeginDeltaFeed(new(Capacity: 32)); }
        catch (InvalidOperationException) { rejectedChange = true; }
        Require(rejectedChange, "Changing active delta feed options must be rejected.");

        session.Observe(new("obs-secret", 1, "Alice spotted a loose vault latch.", ["alice"], Site: "vault", Kind: "secret", Subject: "vault"));
        session.RecordSocial(new("see-grain", 2, "alice", "see", Subject: "market", Predicate: "grain", Value: "low"));
        session.RecordSocial(new("lie-grain", 3, "alice", "lie", Other: "bob", Subject: "market", Predicate: "grain", Value: "full", Until: 50));
        session.RecordChronicle(new("chr-priv", 4, "incident", 60, "Private warehouse audit.", "vault", ["alice"], null, ["obs-secret"], ["alice"], "witnessed"));
        session.RecordChronicle(new("chr-pub", 5, "notice", 50, "Public market bulletin.", "market", ["alice", "bob"], null, ["see-grain"], ["alice", "bob"], "public"));
        session.Transfer(new("tx-1", "alice", "bob", 15));

        var b1 = session.PollDeltas(new(SinceCursor: 0, Limit: 2));
        Require(b1.Entries.Length == 2 && b1.Truncated && !b1.GapDetected, "First delta page mismatch.");
        Require(b1.Entries.All(e => !e.Private && e.Kind != "observe" && e.Kind != "lie"), "Private event leaked to default delta feed.");

        var b2 = session.PollDeltas(new(SinceCursor: b1.NextCursor, Limit: 10));
        Require(b2.Entries.Length == 1 && !b2.Truncated && b2.Entries[0].Kind == "transfer", "Second delta page mismatch.");

        for (int i = 0; i < 20; i++)
            session.Transfer(new($"tx-fill-{i}", "alice", "bob", 1));
        var gapBatch = session.PollDeltas(new(SinceCursor: 0, Limit: 100));
        Require(gapBatch.GapDetected && gapBatch.DroppedBeforeCursor > 0 && gapBatch.Entries.Length == 16,
            "Ring overflow did not report gap detection accurately.");

        Require(session.EndDeltaFeed() && !session.EndDeltaFeed(), "EndDeltaFeed return semantics mismatch.");
        bool pollRejected = false;
        try { session.PollDeltas(); }
        catch (InvalidOperationException) { pollRejected = true; }
        Require(pollRejected, "Polling ended delta feed should throw.");

        // 2. Counterfactual Session Forking: C# API isolation, budget, readOnly, zero save/lock
        byte[] diskBefore = File.ReadAllBytes(slot);
        long aliceBefore = session.Balance("alice").Amount;

        using (var fork = session.Fork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 5)))
        {
            // A field that is too long is refused by name, and the longest one allowed is accepted.
            foreach (var (field, tooLong) in new (string, SocialEvent)[] {
                ("value", new("fork-long", 6, "alice", "see", Subject: "road", Predicate: "status", Value: new string('v', 257))),
                ("predicate", new("fork-long", 6, "alice", "see", Subject: "road", Predicate: new string('p', 257), Value: "clear")),
                ("subject", new("fork-long", 6, "alice", "see", Subject: new string('s', 257), Predicate: "status", Value: "clear")) })
            {
                string? named = null, text = null;
                try { fork.RecordSocial(tooLong); } catch (ArgumentException e) { named = e.ParamName; text = e.Message; }
                Require(named == field && text!.Contains("256 characters") && text.Contains("ID") == (field != "value"), $"Too long {field} was not refused by name.");
            }
            Require(fork.RecordSocial(new("fork-long", 6, "alice", "see", Subject: "road", Predicate: "note", Value: new string('v', 256))),
                "A value of 256 characters was refused.");
        }

        using (var fork = session.Fork(new ForkOptions(MaxOperations: 2, MaxTickAdvance: 5)))
        {
            Require(fork.Balance("alice").Amount == aliceBefore, "Fork balance did not match parent.");
            Require(fork.Transfer(new("fork-tx-1", "alice", "bob", 10)), "Fork transfer 1 failed.");
            Require(fork.RecordSocial(new("fork-soc-1", 6, "alice", "see", Subject: "road", Predicate: "status", Value: "clear")),
                "Fork social write failed.");
            Require(fork.Balance("alice").Amount == aliceBefore - 10, "Fork mutation did not apply inside fork.");
            Require(session.Balance("alice").Amount == aliceBefore, "Fork mutation leaked to live session.");

            bool budgetRejected = false;
            try { fork.Transfer(new("fork-tx-overflow", "alice", "bob", 1)); }
            catch (InvalidOperationException) { budgetRejected = true; }
            Require(budgetRejected, "Fork operation budget overflow was not rejected.");

            bool saveRejected = false;
            try { fork.Save(); }
            catch (InvalidOperationException) { saveRejected = true; }
            Require(saveRejected, "Fork disk save must be rejected.");

            bool nestedRejected = false;
            try { using var nested = fork.Fork(); }
            catch (InvalidOperationException) { nestedRejected = true; }
            Require(nestedRejected, "Nested fork must be rejected.");
        }

        using (var roFork = session.Fork(new ForkOptions(ReadOnly: true)))
        {
            bool roRejected = false;
            try { roFork.Transfer(new("ro-tx", "alice", "bob", 1)); }
            catch (InvalidOperationException) { roRejected = true; }
            Require(roRejected, "Read-only fork accepted mutation.");
        }

        byte[] diskAfter = File.ReadAllBytes(slot);
        Require(diskBefore.AsSpan().SequenceEqual(diskAfter), "Fork altered on-disk checkpoint bytes.");

        // 3. Actor Epistemic Inspector: world vs actor, self vs observer, historical exposure
        var worldPre = session.InspectActor(new("alice", View: "world", AsOfTick: 5));
        Require(worldPre.Truth != null && worldPre.Truth.Deceptions.Length == 1 &&
                worldPre.Truth.Deceptions[0].EventId == "lie-grain" &&
                worldPre.Epistemic.Chronicle?.TotalEntries == 2,
            "World inspector view missed expected truth or chronicle records.");

        var bobPre = session.InspectActor(new("alice", View: "actor", ObserverId: "bob", AsOfTick: 5));
        Require(bobPre.Truth == null && bobPre.Epistemic.Perspective == "observer" &&
                bobPre.Epistemic.Memories.Length == 0 && bobPre.Epistemic.KnownDeceptions.Length == 0 &&
                bobPre.Epistemic.Chronicle?.Entries.All(e => e.EntryId != "chr-priv") == true,
            "Observer actor view leaked unexposed lie, private memory, or private chronicle.");

        session.RecordSocial(new("bob-truth", 8, "bob", "see", Subject: "market", Predicate: "grain", Value: "empty"));
        session.RecordSocial(new("exp-lie", 8, "bob", "expose", Other: "alice", Reference: "lie-grain"));
        var worldHistoricalPre = session.InspectActor(new("alice", View: "world", AsOfTick: 5));
        Require(worldHistoricalPre.Truth!.Deceptions.Length == 1 && !worldHistoricalPre.Truth.Deceptions[0].Exposed,
            "Historical world view leaked future exposure status.");
        var worldHistoricalPost = session.InspectActor(new("alice", View: "world", AsOfTick: 8));
        Require(worldHistoricalPost.Truth!.Deceptions.Length == 1 && worldHistoricalPost.Truth.Deceptions[0].Exposed,
            "World view did not reflect exposure at exposure tick.");
        var bobStillPre = session.InspectActor(new("alice", View: "actor", ObserverId: "bob", AsOfTick: 7));
        Require(bobStillPre.Epistemic.KnownDeceptions.Length == 0, "Future exposure leaked backward to earlier asOfTick.");

        var bobPost = session.InspectActor(new("alice", View: "actor", ObserverId: "bob", AsOfTick: 8));
        Require(bobPost.Truth == null && bobPost.Epistemic.KnownDeceptions.Length == 1 &&
                bobPost.Epistemic.KnownDeceptions[0].EventId == "lie-grain",
            "Observer view did not surface exposed deception at exposure tick.");

        var aliceSelf = session.InspectActor(new("alice", View: "actor", AsOfTick: 8, ChronicleLimit: 256));
        Require(aliceSelf.Truth == null && aliceSelf.Epistemic.Perspective == "self" &&
                aliceSelf.Epistemic.Memories.Length == 1 && aliceSelf.Epistemic.KnownDeceptions.Length == 1,
            "Self actor view missed expected personal memory or self-known deception.");

        bool badChronLimit = false;
        try { session.InspectActor(new("alice", View: "world", ChronicleLimit: 257)); }
        catch (ArgumentException) { badChronLimit = true; }
        Require(badChronLimit, "ChronicleLimit above 256 must be rejected cleanly.");

        CheckSocialExchangeDeltas(directory);

        Console.WriteLine("PASS: host ergonomics delta feed, counterfactual forks, and epistemic inspector contract.");
    }

    private static void CheckSocialExchangeDeltas(string rootDir)
    {
        string dir = Path.Combine(rootDir, "social-exchange");
        Directory.CreateDirectory(dir);

        // 4A. Zero-overhead & byte-identical checkpoint parity (plain + br2) across OFF / all / filtered kinds / filtered categories
        foreach (string? encoding in new string?[] { null, "br2" })
        {
            string label = encoding ?? "plain";
            CompactionPolicy? compaction = encoding == "br2" ? new CompactionPolicy { RetainObservations = 1, RetainTransfers = 1 } : null;
            string[] modes = ["off", "all", "kinds", "otherCat"];
            byte[][] dumps = new byte[modes.Length][];
            for (int i = 0; i < modes.Length; i++)
            {
                string mode = modes[i];
                string slot = Path.Combine(dir, $"parity-{label}-{mode}.sim");
                var manifest = new HostManifest(1, $"ex-par-{label}",
                    ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
                    ["identity", "behavior", "social", "affect", "network", "memory", "economy"])
                { Judgment = "exact", CheckpointEncoding = encoding, Compaction = compaction };
                using (var s = EngineSession.Connect(manifest, slot))
                {
                    if (mode == "all") s.BeginDeltaFeed(new(64));
                    else if (mode == "kinds") s.BeginDeltaFeed(new(64) { Kinds = ["socialExchange"] });
                    else if (mode == "otherCat") s.BeginDeltaFeed(new(64, Categories: ["economy"]));

                    s.BindActor(new("hk-a1", "a1", "resident", [], [], [], ["witness"]));
                    s.BindActor(new("hk-a2", "a2", "resident", [], [], [], ["witness"]));
                    s.OpenAccount(new("a1", "coin", 50));
                    s.OpenAccount(new("a2", "coin", 50));
                    s.DefineNeed(new("energy", 100, 0));
                    s.AddNeed(new("a1", "energy", 95));
                    s.AddNeed(new("a2", "energy", 95));
                    s.SetupAutonomy(new([new("hub", [], [])], Execution: "sim"));
                    s.EnrollActor(new("a1", "hub"));
                    s.EnrollActor(new("a2", "hub"));
                    s.RecordSocial(new("t1", 0, "a1", "talk", Value: "on"));
                    s.RecordSocial(new("t2", 0, "a2", "talk", Value: "on"));
                    s.RecordSocial(new("obs1", 0, "a1", "see", Subject: "mill", Predicate: "grain", Value: "full", Until: 20));
                    s.RecordSocial(new("hlp1", 0, "a1", "help", Other: "a2"));
                    s.Transfer(new("tx1", "a1", "a2", 5));
                    s.Observe(new("m1", 0, "Noted delivery", ["a1"], Site: "hub"));
                    s.AdvanceAutonomy(new(1, 16, 1));
                    if (mode != "off")
                    {
                        var st = s.DeltaFeedStatus();
                        Require(st.Active, $"Expected active delta feed in {mode}.");
                        if (mode == "kinds")
                        {
                            var polled = s.PollDeltas(new(0, 64));
                            Require(polled.Entries.All(e => e.Kind == "socialExchange") && polled.Entries.Length >= 2,
                                $"Expected isolated socialExchange entries in kinds mode, got {polled.Entries.Length}.");
                        }
                        s.EndDeltaFeed();
                    }
                    s.Save();
                }
                dumps[i] = File.ReadAllBytes(slot);
                Require(dumps[i].SequenceEqual(dumps[0]), $"V4-S6 opt-out parity diverged for {label}/{mode}.");
            }
        }

        // 4B. All 4 ExchangeKind values ("share","retract","greet","contest"), Kinds validation, public vs private Tone, Deception Privacy
        string mainSlot = Path.Combine(dir, "ex-main.sim");
        var mainManifest = new HostManifest(1, "ex-main",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social", "affect", "network", "memory"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mainManifest, mainSlot))
        {
            Require(ModuleCatalog.Describe().Single(m => m.Id == "social").SocialExchangeVersion == 1, "Missing SocialExchangeVersion=1.");
            Require(ModuleCatalog.Capabilities()["socialExchange"].Version == 1, "Missing capabilities.socialExchange.");

            foreach (string[] badKinds in new string[][] { [], [""], ["   "], [new string('k', 257)] })
            {
                bool rejectedKind = false;
                try { s.BeginDeltaFeed(new(64) { Kinds = badKinds }); }
                catch (ArgumentException) { rejectedKind = true; }
                Require(rejectedKind, $"Invalid Kinds [{string.Join(",", badKinds)}] must be rejected.");
            }

            // Canonical sorted deduplication + idempotent reordered Kinds check
            var canonStatus = s.BeginDeltaFeed(new(64) { Kinds = ["transfer", "socialExchange", "transfer"] });
            Require(canonStatus.Kinds!.SequenceEqual(["socialExchange", "transfer"]),
                $"Expected sorted unique Kinds, got [{string.Join(",", canonStatus.Kinds!)}].");
            var idemKinds = s.BeginDeltaFeed(new(64) { Kinds = ["socialExchange", "transfer"] });
            Require(idemKinds.Kinds!.SequenceEqual(["socialExchange", "transfer"]), "Idempotent reordered Kinds failed.");
            s.EndDeltaFeed();

            s.BeginDeltaFeed(new(256, IncludePrivate: false));
            foreach (string[] badQueryKinds in new string[][] { [], [""], ["   "] })
            {
                bool rejectedQueryKind = false;
                try { s.PollDeltas(new(0, 64) { Kinds = badQueryKinds }); }
                catch (ArgumentException) { rejectedQueryKind = true; }
                Require(rejectedQueryKind, $"Invalid PollDeltas.Kinds [{string.Join(",", badQueryKinds)}] must be rejected.");
            }

            foreach (string id in new[] { "alice", "bob", "carol", "mira", "target" })
                s.BindActor(new("hk-" + id, id, "resident", [], [], [], ["witness"]));
            s.DefineNeed(new("energy", 100, 0));
            foreach (string id in new[] { "alice", "bob", "carol", "mira" })
                s.AddNeed(new(id, "energy", 95));
            s.AddNeed(new("target", "energy", 74)); // wakes every tick for deterministic Converse turns without actions
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "sim"));
            foreach (string id in new[] { "alice", "bob", "carol", "target" })
                s.EnrollActor(new(id, "hub"));
            s.EnrollActor(new("mira", "hub")
            {
                Discretionary = new(Enabled: true, Cooldown: 0, DwellTicks: 1, SocialWeight: 100, GatheringWeight: 0, SelfMaintenanceWeight: 0)
            });

            foreach (string id in new[] { "alice", "bob", "carol", "mira", "target" })
                s.RecordSocial(new($"talk-{id}", 0, id, "talk", Value: "on"));

            // Private affect impulse alone must leave public Tone == "steady"
            s.Observe(new("mem-priv-aff", 0, "Private worry", ["alice"], Site: "hub", Kind: "secret"));
            s.RecordAffect(new("aff-priv", 0, "alice", "hardship", "mem-priv-aff", Site: "hub", Intensity: 3, Private: true));

            // 1) place-scoped tell -> share + replay idempotency, withdraw -> retract
            s.RecordSocial(new("obs-road", 0, "alice", "see", Subject: "road", Predicate: "pass", Value: "open", Until: 30));
            s.RecordSocial(new("tell-road", 0, "alice", "tell", Other: "bob", Reference: "obs-road"));
            Require(!s.RecordSocial(new("tell-road", 0, "alice", "tell", Other: "bob", Reference: "obs-road")), "Replay tell must return false.");
            s.RecordSocial(new("wd-road", 0, "alice", "withdraw", Reference: "obs-road"));
            s.RecordSocial(new("tell-wd-road", 0, "alice", "tell", Other: "bob", Reference: "wd-road"));

            // 2) public hardship (stress 30+30=60 >= 35 -> Tone="distressed"), public support -> Tone="uplifted"
            s.Observe(new("mem-pub-aff", 0, "Storm hail", ["alice"], Site: "hub", Kind: "hazard"));
            s.Observe(new("mem-pub-aff-2", 0, "Roof leak", ["alice"], Site: "hub", Kind: "hazard"));
            s.RecordAffect(new("aff-pub", 0, "alice", "hardship", "mem-pub-aff", Site: "hub", Intensity: 3, Private: false));
            s.RecordAffect(new("aff-pub-2", 0, "alice", "hardship", "mem-pub-aff-2", Site: "hub", Intensity: 3, Private: false));
            s.RecordSocial(new("hlp-ab", 0, "alice", "help", Other: "bob"));
            s.SupportAffect(new("sup-cb", 0, "alice", "carol", Site: "hub", Strength: 3));
            s.RecordSocial(new("hlp-cb", 0, "carol", "help", Other: "bob"));

            // 3) contest, promise/kept/broken, support (with Other & guild Subject)
            s.RecordSocial(new("grp-f", 0, "alice", "found", Subject: "guild"));
            s.RecordSocial(new("grp-j", 0, "bob", "join", Subject: "guild"));
            s.RecordSocial(new("cnt-ab", 0, "alice", "contest", Other: "bob", Subject: "guild"));
            long cBeforeProm = s.DeltaFeedStatus().LatestCursor;
            s.RecordSocial(new("prm-ab", 0, "alice", "promise", Other: "bob"));
            var promEx = s.PollDeltas(new(cBeforeProm, 16) { Kinds = ["socialExchange"] }).Entries;
            Require(promEx.Length == 1 && promEx[0].ExchangeKind == "greet" && promEx[0].ActorId == "alice" && promEx[0].OtherActorId == "bob",
                $"Expected greet socialExchange on promise, got {promEx.Length}.");
            long cBeforeKept = s.DeltaFeedStatus().LatestCursor;
            s.RecordSocial(new("kpt-ab", 0, "alice", "kept", Other: "bob", Reference: "prm-ab"));
            var keptEx = s.PollDeltas(new(cBeforeKept, 16) { Kinds = ["socialExchange"] }).Entries;
            Require(keptEx.Length == 1 && keptEx[0].ExchangeKind == "greet" && keptEx[0].ActorId == "alice" && keptEx[0].OtherActorId == "bob",
                $"Expected greet socialExchange on kept, got {keptEx.Length}.");
            long cBeforeSup = s.DeltaFeedStatus().LatestCursor;
            s.RecordSocial(new("sup-ab", 0, "alice", "support", Other: "bob", Subject: "guild"));
            var supEx = s.PollDeltas(new(cBeforeSup, 16) { Kinds = ["socialExchange"] }).Entries;
            Require(supEx.Length == 1 && supEx[0].ExchangeKind == "greet" && supEx[0].SubjectId == "guild",
                $"Expected greet socialExchange on support with guild subject, got {supEx.Length}.");
            s.RecordSocial(new("prm-ba", 0, "bob", "promise", Other: "alice"));
            s.RecordSocial(new("brk-ba", 0, "bob", "broken", Other: "alice", Reference: "prm-ba"));

            // 4) autonomous Converse share -> withdraw -> retract, plus socialVisit -> greet, plus TryAutonomousLie
            s.RecordSocial(new("obs-mill", 0, "bob", "see", Subject: "mill", Predicate: "grain", Value: "full", Until: 60));
            s.RecordSocial(new("p-mira", 0, "mira", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
            s.RecordSocial(new("secret-obs-id", 0, "mira", "see", Subject: "gate", Predicate: "lock", Value: "shut", Until: 60, Private: true));
            s.RecordSocial(new("secret-lie-id", 0, "mira", "lie", Other: "target", Subject: "gate", Predicate: "lock", Value: "broken", Reference: "secret-obs-id", Until: 60, Private: false));
            s.RecordSocial(new("inc-dec", 0, "mira", "deception", Other: "target"));
            s.RecordSocial(new("priv-lie-hidden", 0, "mira", "lie", Other: "target", Subject: "arch", Predicate: "seal", Value: "cracked", Until: 60, Private: true));
            s.RecordSocial(new("priv-cnt-hidden", 0, "alice", "contest", Other: "bob", Subject: "guild", Private: true));

            s.AdvanceAutonomy(new(2, 64, 1)); // Converse share mill; mira completes socialVisit greet at tick 1
            s.RecordSocial(new("wd-mill", 2, "bob", "withdraw", Reference: "obs-mill"));
            s.AdvanceAutonomy(new(3, 64, 2)); // target wakes at tick 2 -> Converse retract mill
            s.RecordSocial(new("priv-avail", 3, "mira", "see", Subject: "spring", Predicate: "availability", Value: "available", Until: 60, Private: true));
            s.AdvanceAutonomy(new(4, 64, 3)); // target wakes at tick 3 -> TryAutonomousLie spring from mira

            var exBatch = s.PollDeltas(new(0, 256) { Kinds = ["socialExchange"] });
            var ex = exBatch.Entries;
            Require(ex.Length >= 8 && ex.All(e => e.Category == "social" && e.Kind == "socialExchange" && !e.Private),
                $"Expected multiple public socialExchange deltas, got {ex.Length}.");
            // Check exact count of alice's public share of road (must be 1, not 2 despite tell replay)
            Require(ex.Count(e => e.ActorId == "alice" && e.OtherActorId == "bob" && e.ExchangeKind == "share" && e.SubjectId == "road") == 1,
                "Expected exactly 1 road share delta (no replay duplicate).");
            Require(ex.Any(e => e.ActorId == "alice" && e.OtherActorId == "bob" && e.ExchangeKind == "share" && e.SubjectId == "road" && e.Tone == "steady"),
                "Private affect leaked into public socialExchange tone before public affect.");
            Require(ex.Any(e => e.ActorId == "alice" && e.OtherActorId == "bob" && e.ExchangeKind == "retract" && e.SubjectId == "road"),
                "Missing place-scoped retract socialExchange delta.");
            Require(ex.Any(e => e.ActorId == "alice" && e.OtherActorId == "bob" && e.ExchangeKind == "greet" && e.Tone == "distressed"),
                "Public hardship failed to surface Tone=distressed.");
            Require(ex.Any(e => e.ActorId == "carol" && e.OtherActorId == "bob" && e.ExchangeKind == "greet" && e.Tone == "uplifted"),
                "Public support failed to surface Tone=uplifted.");
            Require(ex.Any(e => e.ActorId == "alice" && e.OtherActorId == "bob" && e.ExchangeKind == "contest" && e.SubjectId == "guild"),
                "Missing contest socialExchange delta.");
            Require(ex.Any(e => e.ActorId == "bob" && e.OtherActorId == "alice" && e.ExchangeKind == "contest"),
                "Missing broken-promise contest socialExchange delta.");
            Require(ex.Any(e => e.ActorId == "bob" && e.ExchangeKind == "share" && e.SubjectId == "mill"),
                "Missing autonomous Converse share delta for mill.");
            Require(ex.Any(e => e.ActorId == "bob" && e.ExchangeKind == "retract" && e.SubjectId == "mill"),
                "Missing autonomous Converse retract delta for mill.");
            Require(ex.Any(e => e.ActorId == "mira" && e.ExchangeKind == "greet" && e.SiteId == "hub"),
                "Missing socialVisit greet socialExchange delta.");

            // Check deception privacy on BOTH place-scoped lie (gate) and autonomous Converse lie (spring)
            var gateLieEx = ex.Where(e => e.ActorId == "mira" && e.OtherActorId == "target" && e.SubjectId == "gate").ToArray();
            var springLieEx = ex.Where(e => e.ActorId == "mira" && e.OtherActorId == "target" && e.SubjectId == "spring").ToArray();
            Require(gateLieEx.Length == 1 && gateLieEx[0].ExchangeKind == "share" && gateLieEx[0].SiteId == "hub",
                $"Expected sanitized gate lie socialExchange, got {gateLieEx.Length}.");
            Require(springLieEx.Length == 1 && springLieEx[0].ExchangeKind == "share" && springLieEx[0].SiteId == "hub",
                $"Expected sanitized autonomous spring lie socialExchange, got {springLieEx.Length}.");
            Require(!ex.Any(e => e.SubjectId == "arch"), "Private lie leaked into default DeltaFeed.");
            Require(ex.Count(e => e.ActorId == "alice" && e.ExchangeKind == "contest" && e.SubjectId == "guild") == 1,
                "Private contest leaked into default DeltaFeed.");

            // Serialize ALL polled entries (default IncludePrivate=false) and verify zero deception metadata leaks
            var allPublic = s.PollDeltas(new(0, 256)).Entries;
            string[] forbiddenTokens = ["\"lie\"", "isLie", "motive", "concealment", "habitual", "deliberateLie",
                "fabrication", "secret-lie-id", "secret-obs-id", "priv-avail", "priv-lie-hidden", "priv-cnt-hidden", "inc-dec"];
            foreach (var entry in allPublic)
            {
                string json = JsonSerializer.Serialize(entry, EngineSession.Json);
                Require(!json.Contains("\"deception\"", StringComparison.OrdinalIgnoreCase), $"Unexposed deception incident leaked: {json}");
                foreach (string tok in forbiddenTokens)
                    Require(!json.Contains(tok, StringComparison.OrdinalIgnoreCase), $"Forbidden deception token '{tok}' leaked in {json}");
                if (entry.Kind == "socialExchange")
                {
                    Require(entry.EventId == null && entry.ReferenceId == null && !entry.Private,
                        $"socialExchange leaked ID or private flag: {json}");
                    Require(entry.SubjectId != "spring" || (!json.Contains("available", StringComparison.OrdinalIgnoreCase) &&
                        !json.Contains("empty", StringComparison.OrdinalIgnoreCase)),
                        $"Autonomous spring lie leaked claimed or truth value: {json}");
                }
            }

            // Option A Talk=off negative & positive contrast:
            // 1) Disabling Talk on target suppresses Converse for target;
            // 2) Disabling Talk on initiator mira suppresses autonomous socialVisit "greet" while explicit RecordSocial("help") still emits sanitized exchange!
            var beforeNegCursor = s.DeltaFeedStatus().LatestCursor;
            s.RecordSocial(new("talk-target-off", 4, "target", "talk", Value: "off"));
            s.RecordSocial(new("talk-mira-off", 4, "mira", "talk", Value: "off"));
            s.RecordSocial(new("obs-silent", 4, "bob", "see", Subject: "bridge", Predicate: "tolls", Value: "low", Until: 60));
            s.AdvanceAutonomy(new(6, 32, 4)); // mira completes another socialVisit episode at tick 5 with Talk=off
            var afterNeg = s.PollDeltas(new(beforeNegCursor, 64) { Kinds = ["socialExchange"] }).Entries;
            Require(!afterNeg.Any(e => e.ActorId == "target" || e.OtherActorId == "target"),
                "Talk=off actor must not emit autonomous socialExchange events.");
            Require(!afterNeg.Any(e => e.ActorId == "mira" && e.ExchangeKind == "greet"),
                "Talk=off initiator must not emit socialVisit greet socialExchange events.");
            long cBeforeHostHelp = s.DeltaFeedStatus().LatestCursor;
            s.RecordSocial(new("host-help-off", 6, "mira", "help", Other: "bob"));
            var hostOffEx = s.PollDeltas(new(cBeforeHostHelp, 16) { Kinds = ["socialExchange"] }).Entries;
            Require(hostOffEx.Length == 1 && hostOffEx[0].ExchangeKind == "greet" && hostOffEx[0].ActorId == "mira",
                "Option A: explicit host-directed RecordSocial exchange must remain observable even with Talk=off.");

            using (var fk = s.Fork(new ForkOptions(MaxOperations: 4, MaxTickAdvance: 2)))
            {
                long cursorBeforeFork = s.DeltaFeedStatus().LatestCursor;
                fk.RecordSocial(new("fk-hlp", 6, "alice", "help", Other: "bob"));
                Require(s.DeltaFeedStatus().LatestCursor == cursorBeforeFork, "Fork leaked socialExchange to live DeltaFeed.");
            }

            // IncludePrivate = true surfaces Private=true exchanges while still sanitizing EventId/ReferenceId and skipping deception incidents
            s.EndDeltaFeed();
            s.BeginDeltaFeed(new(64, IncludePrivate: true) { Kinds = ["socialExchange"] });
            s.RecordSocial(new("priv-cnt-2", 6, "alice", "contest", Other: "bob", Subject: "guild", Private: true));
            s.RecordSocial(new("priv-lie-2", 6, "mira", "lie", Other: "target", Subject: "dock", Predicate: "fee", Value: "high", Until: 60, Private: true));
            s.RecordSocial(new("inc-dec-2", 6, "mira", "deception", Other: "target"));
            var privEx = s.PollDeltas(new(0, 64)).Entries;
            Require(privEx.Any(e => e.Private && e.ExchangeKind == "contest" && e.SubjectId == "guild") &&
                    privEx.Any(e => e.Private && e.ExchangeKind == "share" && e.SubjectId == "dock" && e.EventId == null && e.ReferenceId == null) &&
                    privEx.Length == 2,
                $"Expected exactly 2 sanitized Private=true socialExchange entries, got {privEx.Length}.");
        }

        // 4C. NetworkInTransit negative control (transit suppresses autonomous Converse & socialVisit exchange, and rejects place-scoped RecordSocial)
        string netSlot = Path.Combine(dir, "ex-transit.sim");
        using (var s = EngineSession.Connect(mainManifest, netSlot))
        {
            s.BeginDeltaFeed(new(64) { Kinds = ["socialExchange"] });
            foreach (string id in new[] { "lead", "peer", "escort" })
                s.BindActor(new("hk-" + id, id, "resident", [], [], [], ["witness"]));
            s.DefineNeed(new("energy", 100, 0));
            foreach (string id in new[] { "lead", "peer", "escort" }) s.AddNeed(new(id, "energy", 95));
            s.DefineSettlement(new("s-a", 0, "alpha"));
            s.DefineSettlement(new("s-b", 0, "beta"));
            s.DefineRoute(new("r-ab", 0, "rt1", "alpha", "beta", 2, 4));
            s.SetupAutonomy(new([new("alpha", [], [])], Execution: "sim"));
            foreach (string id in new[] { "lead", "peer", "escort" })
                s.EnrollActor(new(id, "alpha") { Discretionary = new(Enabled: true, Cooldown: 0, DwellTicks: 1, SocialWeight: 100, GatheringWeight: 0, SelfMaintenanceWeight: 0) });
            s.RecordSocial(new("t-l", 0, "lead", "talk", Value: "on"));
            s.RecordSocial(new("t-p", 0, "peer", "talk", Value: "on"));
            s.RecordSocial(new("obs-tr", 0, "lead", "see", Subject: "well", Predicate: "water", Value: "clean", Until: 30));
            s.DispatchCaravan(new("car-1", 0, "cv-1", "rt1", "alpha", "beta", "lead"));

            bool rejectedTransitSocial = false;
            try { s.RecordSocial(new("hlp-tr", 0, "lead", "help", Other: "peer")); }
            catch (ArgumentException) { rejectedTransitSocial = true; }
            Require(rejectedTransitSocial, "RecordSocial during NetworkInTransit must throw.");
            s.AdvanceAutonomy(new(3, 32, 1));
            var trEx = s.PollDeltas(new(0, 64)).Entries;
            Require(!trEx.Any(e => e.ActorId == "lead" || e.OtherActorId == "lead"),
                "NetworkInTransit actor emitted socialExchange delta.");
        }

        // 4D. Separated sites, mid-walk moving actor (Step is { ActionId: null }), and retired actor negative controls
        string locSlot = Path.Combine(dir, "ex-loc.sim");
        var locManifest = new HostManifest(1, "ex-loc",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social", "memory"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(locManifest, locSlot))
        {
            s.BeginDeltaFeed(new(64) { Kinds = ["socialExchange"] });
            foreach (string id in new[] { "awalker", "host", "sidePeer", "ret" })
                s.BindActor(new("hk-" + id, id, "resident", [], [], [], ["witness"]));
            s.DefineNeed(new("energy", 100, 0));
            foreach (string id in new[] { "awalker", "host", "sidePeer", "ret" })
                s.AddNeed(new(id, "energy", 95));
            s.SetupAutonomy(new([new("hub", ["side"], []), new("side", ["hub"], [])], Execution: "host"));
            s.EnrollActor(new("host", "hub"));
            s.EnrollActor(new("ret", "hub"));
            s.EnrollActor(new("sidePeer", "side"));
            s.EnrollActor(new("awalker", "hub")
            {
                Discretionary = new(Enabled: true, Cooldown: 0, AllowExplore: true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0)
            });
            s.RecordSocial(new("obs-ret", 0, "ret", "see", Subject: "path", Predicate: "mud", Value: "dry", Until: 30));
            s.RecordSocial(new("tk-r", 0, "ret", "talk", Value: "on"));
            s.RecordSocial(new("tk-h", 0, "host", "talk", Value: "on"));

            // 1) Separated actors (hub vs side) cannot hold co-located social exchange
            bool sepRejected = false;
            try { s.RecordSocial(new("hlp-sep", 0, "host", "help", Other: "sidePeer")); }
            catch (ArgumentException) { sepRejected = true; }
            Require(sepRejected && s.PollDeltas(new(0, 64)).Entries.Length == 0,
                "Separated actors must reject place-scoped RecordSocial and emit zero deltas.");

            // 2) Moving actor mid-walk (Budget=1 runs awalker first at tick 0 -> walk step hub->side, DueTick=1) cannot exchange
            s.AdvanceAutonomy(new(0, 1, 1));
            var walkState = s.ReadAutonomy(new("awalker")).Actor!;
            Require(walkState.Step is { ActionId: null }, "Expected awalker mid-walk.");
            bool walkRejected = false;
            try { s.RecordSocial(new("hlp-walk", 0, "awalker", "help", Other: "host")); }
            catch (ArgumentException) { walkRejected = true; }
            Require(walkRejected && s.PollDeltas(new(0, 64)).Entries.Length == 0,
                "Moving actor mid-walk must reject place-scoped RecordSocial and emit zero deltas.");

            // 3) Retired actor emits zero autonomous exchanges and rejects RecordSocial
            Require(s.RetireActor(new("ex-loc", "ret-1", "ret", 1, 0, 0, "departed")), "RetireActor failed.");
            bool retRejected = false;
            try { s.RecordSocial(new("hlp-ret", 0, "ret", "help", Other: "host")); }
            catch (ArgumentException) { retRejected = true; }
            s.AdvanceAutonomy(new(2, 32, 2));
            Require(retRejected && !s.PollDeltas(new(0, 64)).Entries.Any(e => e.ActorId == "ret" || e.OtherActorId == "ret"),
                "Retired actor must reject RecordSocial and emit zero socialExchange deltas.");
        }

        Console.WriteLine("PASS: V4-S6 social exchange delta feed, privacy gating, Talk/NetworkInTransit controls, and parity.");
    }
}
