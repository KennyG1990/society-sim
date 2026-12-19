#nullable enable
using System;
using System.IO;
using System.Linq;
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

        Console.WriteLine("PASS: host ergonomics delta feed, counterfactual forks, and epistemic inspector contract.");
    }
}
