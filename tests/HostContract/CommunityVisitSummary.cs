#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Opt-in community return-visit summaries since a read cursor, population net reconciliation, gap/rewind/truncation handling, and tamper checks (#686).</summary>
internal static class CommunityVisitSummaryContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? messageContains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (messageContains != null && !ex.Message.Contains(messageContains, StringComparison.Ordinal))
                throw new Exception($"Expected '{messageContains}' in '{ex.Message}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest WorldManifest(string world = "visit-world", string? encoding = null, CompactionPolicy? compaction = null) =>
        new(
            1,
            world,
            ["actorIds", "witnesses", "significantEvents", "incidentReports", "ruleDefinitions", "opportunities", "actionOutcomes"],
            ["identity", "memory", "social", "diplomacy", "chronicle", "retrieval"])
        {
            CheckpointEncoding = encoding,
            Compaction = compaction,
            RequiresCapabilities = new() { ["communityChronicle"] = 1, ["communityVisitSummary"] = 1 }
        };

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            CoreVisitCategoriesTiedTicksAndReconciliation(Path.Combine(directory, $"visit-core-{encoding ?? "plain"}.sim"), encoding);
        TwoReadersAccessRevocationAndHearsay(Path.Combine(directory, "visit-access.sim"));
        TruncatedRetentionCompactionAndTamper(directory);
        RewindBranchDivergenceAndResidentClockUpgrade(directory);
        CheckChallengerAuditRegressions(directory);
        Console.WriteLine("PASS: #686 return visit summaries, scoped opaque cursors, tied ticks, gaps, truncation, rewind, and tamper checks");
    }

    private static void CoreVisitCategoriesTiedTicksAndReconciliation(string slot, string? encoding)
    {
        var manifest = WorldManifest("vale", encoding);
        string? cursorAfterV1;
        string? midPageCursor;
        using (var s = EngineSession.Connect(manifest, slot))
        {
            foreach (string id in new[] { "ada", "bo", "child", "carer", "mover", "newcomer", "guard" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]) { DisplayName = id.ToUpperInvariant() });

            // Baseline cohort at tick 1 (North vs colliding South).
            s.RecordCommunityFact(new("nv-j-ada", 1, "north", "joinCommunity", ActorId: "ada", Stage: "adult", Occupation: "baker", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-j-bo", 1, "north", "joinCommunity", ActorId: "bo", Stage: "adult", Occupation: "mason", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-j-carer", 1, "north", "joinCommunity", ActorId: "carer", Stage: "adult", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-j-mover", 1, "north", "joinCommunity", ActorId: "mover", Stage: "adult", Outcome: "seed"));
            s.RecordCommunityFact(new("sv-j-guard", 1, "south", "joinCommunity", ActorId: "guard", Stage: "adult", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-acc-retract-target", 2, "north", "accomplishment", ActorId: "ada", TargetId: "bread", Summary: "Initial report."));
            s.RecordCommunityFact(new("sv-ev-other", 2, "south", "workOutcome", ActorId: "guard", TargetId: "wall", Outcome: "repaired", Summary: "South work."));

            // Plans must NEVER be accepted as work outcomes.
            Reject<ArgumentException>(() => s.RecordCommunityFact(new("nv-bad-work", 2, "north", "workOutcome",
                ActorId: "ada", TargetId: "mill", Outcome: "plan")), "plan or intent");
            Reject<ArgumentException>(() => s.RecordCommunityFact(new("nv-bad-work-i", 2, "north", "workOutcome",
                ActorId: "ada", TargetId: "mill", Outcome: "intent")), "plan or intent");

            // Visit 1 at tick 5 (leaving away from north, plus tied tick baseline).
            s.RecordCommunityFact(new("nv-zz-tied", 5, "north", "event", TargetId: "square", Outcome: "market", Summary: "Market morning."));
            var v1 = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Limit: 2));
            Require(v1.Authorized && !v1.Unchanged && !v1.HistoryGap && v1.BaselineTick == 0 && v1.AsOfTick == 5, "Visit 1 header mismatch.");
            Require(v1.TotalItems == 6 && v1.HasMore && v1.Items.Length == 2, $"Visit 1 page 1 count mismatch: {v1.TotalItems}");
            Require(v1.PopulationNet.Reconciled && v1.PopulationNet.ClosingPopulation == 4, "Visit 1 population reconciliation failed.");

            // Continue Visit 1 paging cleanly across all 3 pages (6 items, Limit=2) while immutable.
            var p2 = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Limit: 2, Cursor: v1.NextCursor, AsOfTick: 5));
            var p3 = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Limit: 2, Cursor: p2.NextCursor, AsOfTick: 5));
            Require(p2.HasMore && !p3.HasMore && p3.NextCursor != null, "Visit 1 final paging failed.");
            var allV1Ids = v1.Items.Concat(p2.Items).Concat(p3.Items).Select(i => i.EventId).ToArray();
            Require(allV1Ids.Distinct(StringComparer.Ordinal).Count() == 6, "Visit 1 pages duplicated items.");
            cursorAfterV1 = p3.NextCursor;

            // Unchanged read returns Unchanged=true, 0 items, NetDelta=0, even after South-only noise!
            s.RecordCommunityFact(new("sv-noise-5", 5, "south", "event", TargetId: "gate", Outcome: "locked", Summary: "South only."));
            var unchanged = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Cursor: cursorAfterV1));
            Require(unchanged.Authorized && unchanged.Unchanged && !unchanged.HistoryGap &&
                unchanged.TotalItems == 0 && unchanged.Items.Length == 0 &&
                unchanged.PopulationNet.BaselinePopulation == 4 && unchanged.PopulationNet.ClosingPopulation == 4 &&
                unchanged.PopulationNet.NetDelta == 0 && unchanged.PopulationNet.Reconciled,
                "Unchanged read mismatch.");

            // Tied tick 5 item with LEXICOGRAPHICALLY SMALLER EventId ("nv-00-after-visit1") committed AFTER Visit 1!
            s.RecordCommunityFact(new("nv-00-after-visit1", 5, "north", "event", TargetId: "bell", Outcome: "rung", Summary: "Tied tick late bell."));
            var tiedOnly = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Cursor: cursorAfterV1));
            Require(!tiedOnly.Unchanged && tiedOnly.Items.Select(i => i.EventId).SequenceEqual(["nv-00-after-visit1"]),
                $"Smaller tied-tick EventId skipped or duplicated: {string.Join(",", tiedOnly.Items.Select(i => i.EventId))}");
            // Do NOT save tiedOnly cursor here — simulate Ada leaving and NOT committing cursor until returning after tick 12!

            // Events while Ada was away (ticks 6..12): move, birth, death, adoption, partnership, guardian, workOutcome, constructionComplete, household deltas, occupation delta, defenseOutcome, diplomacy encounter, and retraction.
            s.RecordCommunityFact(new("nv-mv-newcomer", 6, "north", "joinCommunity", ActorId: "newcomer", Stage: "adult", Occupation: "smith", Outcome: "arrival"));
            s.RecordCommunityFact(new("nv-mv-mover", 6, "north", "leaveCommunity", ActorId: "mover", Outcome: "departure"));
            s.RecordCommunityFact(new("nv-birth-child", 7, "north", "joinCommunity", ActorId: "child", Stage: "infant", Outcome: "birth"));
            s.RecordCommunityFact(new("nv-adopt-child", 7, "north", "parent", ActorId: "child", RelatedActorId: "ada", RelationKind: "adoptive"));
            s.RecordCommunityFact(new("nv-part-ab", 8, "north", "partner", ActorId: "ada", RelatedActorId: "bo", Outcome: "begin"));
            s.RecordCommunityFact(new("nv-guard-child", 8, "north", "guardian", ActorId: "child", RelatedActorId: "carer", Outcome: "assign"));
            s.RecordCommunityFact(new("nv-work-1", 9, "north", "workOutcome", ActorId: "ada", TargetId: "mill", Occupation: "miller", Outcome: "completed", Summary: "Milled winter grain."));
            s.RecordCommunityFact(new("nv-build-1", 9, "north", "constructionComplete", ActorId: "bo", TargetId: "granary", Outcome: "completed", Summary: "Built stone granary."));
            s.RecordCommunityFact(new("nv-occ-bo", 10, "north", "setOccupation", ActorId: "bo", Occupation: "master-mason"));
            s.RecordHousehold(new("hh-n1", 10, "north-hearth", "form", ActorId: "ada", Site: "north"));
            s.RecordHousehold(new("hh-n2", 10, "north-hearth", "join", ActorId: "bo"));
            s.RecordCommunityFact(new("nv-def-1", 11, "north", "defenseOutcome", ActorId: "carer", TargetId: "palisade", Outcome: "repelled", Summary: "Wolves repelled at north palisade."));
            s.RecordEncounter(new("enc-n1", 11, "enc-n1", "skirmish", "victory",
                [new("north-watch", "win", ParticipantActorIds: ["carer"]), new("raiders", "loss")],
                SiteId: "north", Reason: "Skirmish won at gate."));
            s.RecordCommunityFact(new("nv-ret-old", 11, "north", "retract", RetractsEventId: "nv-acc-retract-target"));
            // Idempotent replay produces false and never duplicates items.
            Require(!s.RecordCommunityFact(new("nv-work-1", 9, "north", "workOutcome", ActorId: "ada", TargetId: "mill", Occupation: "miller", Outcome: "completed", Summary: "Milled winter grain.")), "Duplicate workOutcome.");
            // Pre-visit fact created AND retracted within same window should NOT appear in Items OR RetractedEventIds.
            s.RecordCommunityFact(new("nv-within-temp", 11, "north", "event", TargetId: "lantern", Outcome: "lit", Summary: "Temp."));
            s.RecordCommunityFact(new("nv-within-ret", 12, "north", "retract", RetractsEventId: "nv-within-temp"));
            s.RecordCommunityFact(new("nv-death-carer", 12, "north", "death", ActorId: "carer", Outcome: "confirmed", Summary: "Carer fell in frost."));

            // Take a paged read of Visit 2 (Limit=5) before saving.
            byte[] beforeRead = s.ExportCheckpointBytes(out string shaBefore);
            var v2p1 = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Limit: 5, Cursor: cursorAfterV1));
            Require(v2p1.Authorized && !v2p1.Unchanged && !v2p1.HistoryGap && v2p1.HasMore && v2p1.Items.Length == 5,
                $"Visit 2 page 1 mismatch: {v2p1.TotalItems} hasMore={v2p1.HasMore}");
            midPageCursor = v2p1.NextCursor;

            var sum = v2p1.Summary;
            Require(sum.MovesCount == 2 && sum.BirthsCount == 1 && sum.DeathsCount == 1 &&
                sum.PartnershipChangesCount == 1 && sum.AdoptionChangesCount == 1 && sum.GuardianChangesCount == 1 &&
                sum.WorkOutcomesCount == 1 && sum.BuildingOutcomesCount == 1 &&
                sum.HouseholdDeltasCount == 1 && sum.OccupationDeltasCount == 2 && sum.DefenseOutcomesCount == 2,
                $"Unexpected Visit 2 summary counts: M={sum.MovesCount} B={sum.BirthsCount} D={sum.DeathsCount} P={sum.PartnershipChangesCount} A={sum.AdoptionChangesCount} G={sum.GuardianChangesCount} W={sum.WorkOutcomesCount} Bld={sum.BuildingOutcomesCount} HH={sum.HouseholdDeltasCount} Occ={sum.OccupationDeltasCount} Def={sum.DefenseOutcomesCount}");

            var hhd = sum.HouseholdDeltas.Single();
            Require(hhd.HouseholdId == "north-hearth" && hhd.Action == "formed" && hhd.MemberNetDelta == 2 &&
                hhd.JoinedActors.SequenceEqual(["ada", "bo"]), "Household delta mismatch.");

            // OccupationDeltas: newcomer unknown prior -> null (not guessed!); bo mason -> master-mason!
            Require(sum.OccupationDeltas.Any(o => o.ActorId == "newcomer" && o.PreviousOccupation == null && o.CurrentOccupation == "smith"),
                "Newcomer previous occupation must remain null (never guessed).");
            Require(sum.OccupationDeltas.Any(o => o.ActorId == "bo" && o.PreviousOccupation == "mason" && o.CurrentOccupation == "master-mason"),
                "Bo occupation transition mason -> master-mason missing.");
            Require(sum.RetractedEventIds.SequenceEqual(["nv-acc-retract-target"]),
                $"Unexpected RetractedEventIds: {string.Join(",", sum.RetractedEventIds)}");

            // PopulationNet: Baseline(tick 5) = 4, +1 birth (child), +1 arrival (newcomer), -1 death (carer), -1 departure (mover) => Closing 4, NetDelta 0!
            Require(v2p1.PopulationNet.Reconciled && v2p1.PopulationNet.BaselineTick == 5 && v2p1.PopulationNet.AsOfTick == 12 &&
                v2p1.PopulationNet.BaselinePopulation == 4 && v2p1.PopulationNet.Births == 1 && v2p1.PopulationNet.Arrivals == 1 &&
                v2p1.PopulationNet.Deaths == 1 && v2p1.PopulationNet.Departures == 1 &&
                v2p1.PopulationNet.ClosingPopulation == 4 && v2p1.PopulationNet.NetDelta == 0,
                $"PopulationNet mismatch: B={v2p1.PopulationNet.BaselinePopulation} Br={v2p1.PopulationNet.Births} Ar={v2p1.PopulationNet.Arrivals} D={v2p1.PopulationNet.Deaths} Dep={v2p1.PopulationNet.Departures} C={v2p1.PopulationNet.ClosingPopulation}");

            byte[] afterRead = s.ExportCheckpointBytes(out string shaAfter);
            if (encoding != "br2")
                Require(shaBefore == shaAfter && beforeRead.SequenceEqual(afterRead), "Read mutated state.");
            else
            {
                var jB = SaveEdits.Text(beforeRead); jB.Remove("epoch");
                var jA = SaveEdits.Text(afterRead); jA.Remove("epoch");
                Require(jB.ToJsonString() == jA.ToJsonString(), "Read mutated br2 state.");
            }
            s.Save();
        }

        // Reopen checkpoint and finish remaining Visit 2 pages cleanly.
        using (var s = EngineSession.Connect(manifest, slot))
        {
            var remaining = new System.Collections.Generic.List<string>();
            string? cur = midPageCursor;
            string? finalCursor = null;
            for (int guard = 0; guard < 10; guard++)
            {
                var p = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Limit: 5, Cursor: cur, AsOfTick: 12));
                Require(p.PopulationNet.BaselinePopulation == 4 && p.PopulationNet.ClosingPopulation == 4, "Page baseline drifted on continuation.");
                remaining.AddRange(p.Items.Select(i => i.EventId));
                if (!p.HasMore) { finalCursor = p.NextCursor; break; }
                cur = p.NextCursor;
            }
            Require(finalCursor != null && !remaining.Contains("nv-00-after-visit1", StringComparer.Ordinal) && remaining.Count > 0,
                "Remaining pages empty or duplicated page 1 item.");
            // Verify unchanged read after finalized cursor.
            var postFinal = s.CommunityVisitSummary(new("vale", "north", "authorized", "ada", Cursor: finalCursor));
            Require(postFinal.Unchanged && postFinal.TotalItems == 0, "Post-final read should be unchanged.");
        }
    }

    private static void TwoReadersAccessRevocationAndHearsay(string slot)
    {
        var manifest = WorldManifest("readers-w");
        using var s = EngineSession.Connect(manifest, slot);
        foreach (string id in new[] { "alice", "bob", "raider" })
            s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
        s.RecordLifecycle(new("lc-s-alice", 1, "alice", "seed", HomeSite: "glen"));
        s.RecordCommunityFact(new("j-a", 1, "glen", "joinCommunity", ActorId: "alice", Outcome: "seed"));
        s.RecordCommunityFact(new("j-b", 1, "glen", "joinCommunity", ActorId: "bob", Outcome: "seed"));
        s.Observe(new("obs-sec", 2, "Hidden breach found.", ["alice"]));
        s.RecordSocial(new("saw-sec", 2, "alice", "see", Subject: "gate", Predicate: "state", Value: "cracked", Until: 20));
        s.RecordCommunityFact(new("sec-def", 3, "glen", "defenseOutcome", ActorId: "alice", TargetId: "gate", Outcome: "weakened",
            Summary: "Secret structural crack.", Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["obs-sec", "saw-sec"]));
        s.RecordEncounter(new("enc-sec", 3, "enc-sec", "patrol", "repelled",
            [new("watch", "loss", ParticipantActorIds: ["alice"]), new("raiders", "win")],
            SiteId: "glen", WitnessActorIds: ["alice"], Reason: "Secret scout ambush."));
        s.RecordCommunityFact(new("sec-ret-target", 3, "glen", "event", ActorId: "alice", TargetId: "wall", Outcome: "cracked",
            Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["obs-sec"]));
        s.RecordSocial(new("p-alice", 3, "alice", "personality") { Personality = new(Honesty: 90) });
        s.RecordSocial(new("p-bob", 3, "bob", "personality") { Personality = new(Honesty: 90) });

        // Grant chronicler ext and run Visit 1 for Bob (tick 3) vs ext (tick 3).
        s.RecordCommunityFact(new("grant-ext", 3, "glen", "setAccess", ActorId: "ext", Authorized: true));
        var bobV1 = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "bob"));
        var extV1 = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "ext"));
        var aliceV1 = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "alice"));
        Require(bobV1.Items.All(i => i.EventId is not ("sec-def" or "enc-sec")), "Witnessed events leaked to non-witness Bob.");
        Require(aliceV1.Items.Any(i => i.EventId == "sec-def") && aliceV1.Items.Any(i => i.EventId == "enc-sec"), "Witness Alice missing witnessed events.");

        // Cross-reader and cross-community cursor isolation (same world/audience/viewerId for community test).
        var pubGlen = s.CommunityVisitSummary(new("readers-w", "glen", "public"));
        Reject<ArgumentException>(() => s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "alice", Cursor: bobV1.NextCursor)), "does not match");
        Reject<ArgumentException>(() => s.CommunityVisitSummary(new("readers-w", "other", "public", Cursor: pubGlen.NextCursor)), "does not match");

        // Advance to tick 4: Alice shares saw-sec with Bob via Social tell, and sec-ret-target is retracted -> Bob must see sec-def once on Visit 2, WITHOUT leaking sec-ret-target retraction or obs-sec!
        s.RecordSocial(new("tell-obs", 4, "alice", "tell", Other: "bob", Reference: "saw-sec"));
        s.RecordCommunityFact(new("ret-sec", 4, "glen", "retract", RetractsEventId: "sec-ret-target"));
        var bobV2 = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "bob", Cursor: bobV1.NextCursor));
        var bobSecItem = bobV2.Items.SingleOrDefault(i => i.EventId == "sec-def" && i.Basis == "hearsay")
            ?? throw new Exception("Bob did not receive newly told sec-def on Visit 2.");
        Require(bobSecItem.EvidenceIds.SequenceEqual(["saw-sec"]),
            $"Bob saw-sec/obs-sec redaction mismatch: {string.Join(",", bobSecItem.EvidenceIds)}");
        Require(bobV2.Summary.RetractedEventIds.Length == 0, "Unseen witnessed retraction leaked to non-witness Bob.");
        var bobV3 = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "bob", Cursor: bobV2.NextCursor));
        Require(bobV3.Unchanged && bobV3.TotalItems == 0, "Bob Visit 3 should be unchanged after hearsay delivery.");

        // Revoke ext at tick 5 + migrate Alice out at tick 5; record events during away/revoked window (tick 6) -> ZERO disclosure!
        s.RecordCommunityFact(new("rev-ext", 5, "glen", "setAccess", ActorId: "ext", Authorized: false));
        s.RecordLifecycle(new("lc-mig-alice", 5, "alice", "migrate", HomeSite: "glen"));
        s.RecordCommunityFact(new("pub-secret-window", 6, "glen", "event", ActorId: "bob", TargetId: "vault", Outcome: "opened", Summary: "Occurred while ext revoked."));
        var extDenied = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "ext", Cursor: extV1.NextCursor));
        Require(!extDenied.Authorized && extDenied.DeniedReason == "unauthorized_viewer" &&
            extDenied.Items.Length == 0 && extDenied.TotalItems == 0 && extDenied.NextCursor == null,
            "Revoked ext leaked state or cursor.");
        Require(!s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "ext", AsOfTick: 3)).Authorized,
            "Backdated read after revocation must deny.");
        Require(!s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "alice", Cursor: aliceV1.NextCursor)).Authorized,
            "Migrated implicit member Alice leaked state or cursor.");

        // Re-grant ext + return Alice at tick 7, post event at tick 8, plus redundant setAccess(true) for ext at tick 9 -> tick-8 event must stay visible!
        s.RecordCommunityFact(new("regrant-ext", 7, "glen", "setAccess", ActorId: "ext", Authorized: true));
        s.RecordLifecycle(new("lc-ret-alice", 7, "alice", "arrive", HomeSite: "glen"));
        s.RecordCommunityFact(new("pub-after-regrant", 8, "glen", "event", ActorId: "bob", TargetId: "bell", Outcome: "rung", Summary: "After regrant."));
        s.RecordCommunityFact(new("redundant-ext", 9, "glen", "setAccess", ActorId: "ext", Authorized: true));

        var extAfter = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "ext", Cursor: extV1.NextCursor));
        Require(extAfter.Authorized && extAfter.HistoryGap && extAfter.GapReason == "permission_changed",
            $"Expected permission_changed gap, got {extAfter.HistoryGap}:{extAfter.GapReason}");
        Require(extAfter.Items.All(i => i.EventId != "pub-secret-window") &&
            extAfter.Items.Any(i => i.EventId == "pub-after-regrant"),
            "Permission gap either leaked revoked-window event or dropped post-regrant event (or shifted by redundant setAccess).");

        var aliceAfter = s.CommunityVisitSummary(new("readers-w", "glen", "authorized", "alice", Cursor: aliceV1.NextCursor));
        Require(aliceAfter.Authorized && aliceAfter.HistoryGap && aliceAfter.GapReason == "permission_changed",
            $"Expected implicit member Alice permission_changed gap, got {aliceAfter.HistoryGap}:{aliceAfter.GapReason}");
        Require(aliceAfter.Items.All(i => i.EventId != "pub-secret-window") &&
            aliceAfter.Items.Any(i => i.EventId == "pub-after-regrant"),
            "Implicit member permission gap either leaked away-window event or dropped post-return event.");
    }

    private static void TruncatedRetentionCompactionAndTamper(string directory)
    {
        Reject<ArgumentException>(() => EngineSession.Connect(
            WorldManifest("bad-ret", "br2", new CompactionPolicy { RetainCommunityFacts = 0 }),
            Path.Combine(directory, "bad-ret.sim")), "retainCommunityFacts");
        string slot = Path.Combine(directory, "visit-compact-br2.sim");
        var manifest = WorldManifest("cmp-w", "br2", new CompactionPolicy(RetainObservations: 4) { RetainCommunityFacts = 2 });
        string oldCursor;
        using (var s = EngineSession.Connect(manifest, slot))
        {
            s.BindActor(new("w1", "w1", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-w1", 1, "port", "joinCommunity", ActorId: "w1", Stage: "adult", Occupation: "fisher", Outcome: "seed"));
            s.RecordCommunityFact(new("ev-1", 2, "port", "event", ActorId: "w1", TargetId: "pier", Outcome: "repaired"));
            s.RecordCommunityFact(new("ev-2", 3, "port", "accomplishment", ActorId: "w1", TargetId: "net", Summary: "Wove net."));
            oldCursor = s.CommunityVisitSummary(new("cmp-w", "port", "authorized", "w1")).NextCursor!;

            // Add 4 more foldable events so br2 compaction folds the oldest 4 when saved (keeping structural j-w1 + last 2).
            s.RecordCommunityFact(new("ev-3", 4, "port", "workOutcome", ActorId: "w1", TargetId: "boat", Outcome: "caulked"));
            s.RecordCommunityFact(new("ev-4", 5, "port", "defenseOutcome", ActorId: "w1", TargetId: "watch", Outcome: "held", Visibility: "witnessed", Witnesses: ["w1"]));
            s.RecordCommunityFact(new("ev-5", 6, "port", "constructionComplete", ActorId: "w1", TargetId: "beacon", Outcome: "completed"));
            s.RecordCommunityFact(new("ev-6", 7, "port", "event", ActorId: "w1", TargetId: "beacon", Outcome: "lit", EvidenceIds: ["ev-4"]));
            s.Save();
        }

        // Saved JSON contains Compacted metadata while preserving structural j-w1 and last 2 foldable events.
        var savedJson = SaveEdits.Read(slot);
        Require(savedJson["chronicle"]?["community"]?["compacted"]?["foldedCount"]?.GetValue<int>() == 4,
            "br2 compaction did not fold oldest 4 community facts.");
        Require(savedJson["chronicle"]!["community"]!["facts"]!.AsArray().Count == 3,
            "Expected structural j-w1 + 2 retained facts.");

        using (var s = EngineSession.Connect(manifest, slot))
        {
            // Folded EventId rejects conflicting replay while accepting identical replay.
            Require(!s.RecordCommunityFact(new("ev-1", 2, "port", "event", ActorId: "w1", TargetId: "pier", Outcome: "repaired")),
                "Identical folded replay should return false.");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("ev-1", 2, "port", "event", ActorId: "w1", TargetId: "pier", Outcome: "destroyed")),
                "already identifies a different record");

            // Protected witnessed folded evidence ("ev-4") stays redacted from public view!
            var pubAfter = s.CommunityVisitSummary(new("cmp-w", "port", "public"));
            Require(pubAfter.HistoryGap && pubAfter.GapReason == "truncated_retention" && pubAfter.RetainedFromTick == 5,
                $"First visit on compacted save missed truncation gap: {pubAfter.GapReason}:{pubAfter.RetainedFromTick}");
            Require(pubAfter.Items.Single(i => i.EventId == "ev-6").EvidenceIds.Length == 0,
                "Folded witnessed evidence ID leaked to public.");

            // Old pre-compaction cursor gets truncated_retention cleanly and never guesses folded events.
            var retVisit = s.CommunityVisitSummary(new("cmp-w", "port", "authorized", "w1", Cursor: oldCursor));
            Require(retVisit.HistoryGap && retVisit.GapReason == "truncated_retention" && retVisit.RetainedFromTick == 5,
                "Pre-compaction cursor did not report truncated_retention.");
            Require(retVisit.PopulationNet.Reconciled && retVisit.PopulationNet.ClosingPopulation == 1,
                "Compaction broke structural population net reconciliation.");
            Require(retVisit.Items.Select(i => i.EventId).SequenceEqual(["ev-5", "ev-6"]),
                $"Unexpected retained items after compaction: {string.Join(",", retVisit.Items.Select(i => i.EventId))}");
        }

        // Tamper checks on Compacted section.
        SaveEdits.Refuse(manifest, slot, "Invalid community chronicle compaction header.", save =>
        {
            save["chronicle"]!["community"]!["compacted"]!["foldedCount"] = 99;
        });
        SaveEdits.Refuse(manifest, slot, "compaction counts do not reconcile", save =>
        {
            save["chronicle"]!["community"]!["compacted"]!["byCommunity"]!["port"]!["foldedCount"] = 99;
        });
        SaveEdits.Refuse(manifest, slot, "Invalid protected folded ID", save =>
        {
            save["chronicle"]!["community"]!["compacted"]!["privateFoldedIds"] = new JsonArray("missing-id");
        });
        SaveEdits.Refuse(manifest, slot, "duplicates compacted metadata", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "ev-1",
                ["tick"] = 8,
                ["communityId"] = "port",
                ["kind"] = "event",
                ["actorId"] = "w1",
                ["targetId"] = "pier",
                ["outcome"] = "repaired"
            });
        });
    }

    private static void RewindBranchDivergenceAndResidentClockUpgrade(string directory)
    {
        var manifest = WorldManifest("rw-w");
        string earlySlot = Path.Combine(directory, "rw-early.sim");
        string branchASlot = Path.Combine(directory, "rw-a.sim");
        string branchBSlot = Path.Combine(directory, "rw-b.sim");

        string rwPubCursor;
        string curAtTick5OnEarly;
        using (var s = EngineSession.Connect(manifest, earlySlot))
        {
            s.BindActor(new("u1", "u1", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-u1", 1, "vale", "joinCommunity", ActorId: "u1", Outcome: "seed"));
            s.RecordCommunityFact(new("ev-base", 2, "vale", "event", TargetId: "well", Outcome: "dug"));
            rwPubCursor = s.CommunityVisitSummary(new("rw-w", "vale", "public")).NextCursor!;
            curAtTick5OnEarly = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1", AsOfTick: 5)).NextCursor!;
            var backdated = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1", AsOfTick: 2, Cursor: curAtTick5OnEarly));
            Require(backdated.HistoryGap && backdated.GapReason == "rewound_or_diverged" && backdated.RewoundFromTick == 5,
                $"Backdated AsOfTick<AnchorTick missed rewound_or_diverged: {backdated.GapReason}:{backdated.RewoundFromTick}");
            s.Save();
        }
        using (var sOtherWorld = EngineSession.Connect(WorldManifest("other-rw-w"), Path.Combine(directory, "rw-other-world.sim")))
        {
            Reject<ArgumentException>(() => sOtherWorld.CommunityVisitSummary(new("other-rw-w", "vale", "public", Cursor: rwPubCursor)),
                "does not match");
        }
        File.Copy(earlySlot, branchASlot, overwrite: true);
        File.Copy(earlySlot, branchBSlot, overwrite: true);

        string cursorFromBranchA;
        using (var s = EngineSession.Connect(manifest, branchASlot))
        {
            s.RecordCommunityFact(new("ev-branch", 5, "vale", "workOutcome", ActorId: "u1", TargetId: "mill", Outcome: "milled-a"));
            cursorFromBranchA = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1")).NextCursor!;
        }

        // Case 1: Rewind to earlier tick (tick 2 < anchor tick 5).
        using (var s = EngineSession.Connect(manifest, earlySlot))
        {
            var rwEarly = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1", Cursor: cursorFromBranchA));
            Require(rwEarly.HistoryGap && rwEarly.GapReason == "rewound_or_diverged" && rwEarly.RewoundFromTick == 5,
                $"Early rewind missed rewound_or_diverged gap: {rwEarly.GapReason}:{rwEarly.RewoundFromTick}");
            Require(rwEarly.PopulationNet.Reconciled && rwEarly.Items.Select(i => i.EventId).SequenceEqual(["j-u1", "ev-base"]),
                "Rewind did not cleanly re-anchor to available early state.");
        }

        // Case 2: Rewind + replay alternate branch to tick 6 (same/later tick with diverged pre-cursor event).
        using (var s = EngineSession.Connect(manifest, branchBSlot))
        {
            s.RecordCommunityFact(new("ev-alt", 5, "vale", "workOutcome", ActorId: "u1", TargetId: "bridge", Outcome: "fixed-b"));
            s.RecordCommunityFact(new("ev-post", 6, "vale", "event", ActorId: "u1", TargetId: "bell", Outcome: "rung"));
            var rwDiverged = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1", Cursor: cursorFromBranchA));
            Require(rwDiverged.HistoryGap && rwDiverged.GapReason == "rewound_or_diverged" && rwDiverged.RewoundFromTick == 5,
                $"Branch divergence missed rewound_or_diverged gap: {rwDiverged.GapReason}:{rwDiverged.RewoundFromTick}");
            Require(rwDiverged.Items.Any(i => i.EventId == "ev-alt") && rwDiverged.Items.Any(i => i.EventId == "ev-post"),
                "Diverged branch visit dropped re-anchored branch events.");
            var rwFollow = s.CommunityVisitSummary(new("rw-w", "vale", "authorized", "u1", Cursor: rwDiverged.NextCursor));
            Require(!rwFollow.HistoryGap && rwFollow.Unchanged, "Follow-up after re-anchored cursor must stabilize.");
        }

        // Older ResidentClock checkpoint upgrades cleanly without mutating existing sections.
        string rcSlot = Path.Combine(directory, "visit-rc.sim");
        var rcOld = new HostManifest(1, "rc-w", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], ["identity", "behavior", "memory"]);
        var rcUp = new HostManifest(1, "rc-w", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], ["identity", "behavior", "memory", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1, ["communityVisitSummary"] = 1 }
        };
        using (var s = EngineSession.Connect(rcOld, rcSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            Reject<InvalidOperationException>(() => s.CommunityVisitSummary(new("rc-w", "oak", "public")), "Module 'chronicle' is disabled.");
            s.Save();
        }
        using (var s = EngineSession.Connect(rcOld, rcSlot))
        {
            Require(s.Configure(rcUp).Ready, "ResidentClock live configure upgrade failed.");
            s.RecordCommunityFact(new("rc-j", 2, "oak", "joinCommunity", ActorId: "ada", Outcome: "seed"));
            var v = s.CommunityVisitSummary(new("rc-w", "oak", "authorized", "ada"));
            Require(v.Authorized && v.Items.Single().EventId == "rc-j", "Upgraded session visit summary failed.");
        }
    }

    private static void CheckChallengerAuditRegressions(string directory)
    {
        // Case 1 (Blocker 1a/1b/1c): Pre-anchor compaction branch divergence, false permission_changed, and post-anchor same-tick retraction leak.
        string b1BaseSlot = Path.Combine(directory, "ch-b1-base.sim");
        string b1DivSlot = Path.Combine(directory, "ch-b1-div.sim");
        var b1Manifest = WorldManifest("ch-b1", "br2", new CompactionPolicy(RetainObservations: 4) { RetainCommunityFacts = 4 });
        string b1CursorA;
        string b1ExtCursorAt5;
        string b1EmptyTick5Cursor;
        string b1Tick6Cursor;
        using (var s = EngineSession.Connect(b1Manifest, b1BaseSlot))
        {
            s.BindActor(new("w1", "w1", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-w1", 1, "cove", "joinCommunity", ActorId: "w1", Outcome: "seed"));
            s.RecordCommunityFact(new("sa-grant0", 1, "cove", "setAccess", ActorId: "ext", Authorized: true));
            s.RecordCommunityFact(new("ev-1", 2, "cove", "event", ActorId: "w1", TargetId: "dock", Outcome: "built"));
            s.RecordCommunityFact(new("ev-2", 3, "cove", "event", ActorId: "w1", TargetId: "nets", Outcome: "mended"));
            s.RecordCommunityFact(new("ev-3", 4, "cove", "event", ActorId: "w1", TargetId: "sail", Outcome: "stitched"));
            // B1(b): same-tick revoke + regrant before anchor at tick 5.
            s.RecordCommunityFact(new("sa-rev5", 5, "cove", "setAccess", ActorId: "ext", Authorized: false));
            s.RecordCommunityFact(new("sa-reg5", 5, "cove", "setAccess", ActorId: "ext", Authorized: true));
            b1CursorA = s.CommunityVisitSummary(new("ch-b1", "cove", "authorized", "w1", AsOfTick: 5)).NextCursor!;
            b1EmptyTick5Cursor = s.CommunityVisitSummary(new("ch-b1", "cove", "public", AsOfTick: 5)).NextCursor!;
            b1ExtCursorAt5 = s.CommunityVisitSummary(new("ch-b1", "cove", "authorized", "ext", AsOfTick: 5)).NextCursor!;

            // B1(b) + B1(c) on Branch A: add ev-5-tmp at tick 5 after cursor, add ev-4/ev-5 at tick 6, retract ev-5-tmp at tick 6, save br2 (ev-1 & ev-2 fold -> floorTick=3 < 5).
            s.RecordCommunityFact(new("ev-5-tmp", 5, "cove", "event", ActorId: "w1", TargetId: "lamp", Outcome: "lit"));
            s.RecordCommunityFact(new("ev-4", 6, "cove", "event", ActorId: "w1", TargetId: "bell", Outcome: "rung"));
            s.RecordCommunityFact(new("ev-5", 6, "cove", "event", ActorId: "w1", TargetId: "gate", Outcome: "shut"));
            s.RecordCommunityFact(new("ret-5-tmp", 6, "cove", "retract", RetractsEventId: "ev-5-tmp"));
            b1Tick6Cursor = s.CommunityVisitSummary(new("ch-b1", "cove", "public", AsOfTick: 6)).NextCursor!;
            s.Save();
        }
        using (var s = EngineSession.Connect(b1Manifest, b1BaseSlot))
        {
            var vExt = s.CommunityVisitSummary(new("ch-b1", "cove", "authorized", "ext", Cursor: b1ExtCursorAt5));
            Require(vExt.HistoryGap && vExt.GapReason == "truncated_retention" && vExt.RetainedFromTick == 3,
                $"B1(b): Expected truncated_retention (retainedFromTick=3), got {vExt.GapReason}:{vExt.RetainedFromTick}");

            var vEmptyRet = s.CommunityVisitSummary(new("ch-b1", "cove", "public", Cursor: b1EmptyTick5Cursor));
            Require(vEmptyRet.HistoryGap && vEmptyRet.GapReason == "truncated_retention",
                $"B1(c): Expected truncated_retention, got {vEmptyRet.GapReason}");
            Require(!vEmptyRet.Summary.RetractedEventIds.Contains("ev-5-tmp", StringComparer.Ordinal),
                "B1(c): Post-anchor same-tick created+retracted item leaked into RetractedEventIds.");

            var v6Gap = s.CommunityVisitSummary(new("ch-b1", "cove", "public", Cursor: b1Tick6Cursor));
            Require(v6Gap.HistoryGap && v6Gap.GapReason == "truncated_retention" && v6Gap.TotalItems == 0 && !v6Gap.Unchanged,
                $"Zero-item historyGap must keep Unchanged=false: gap={v6Gap.HistoryGap} unch={v6Gap.Unchanged} total={v6Gap.TotalItems}");
        }
        // B1(a): Diverged branch B replaces ev-2 (tick 3) while folding ONLY ev-1 (tick 2 < anchor 5), leaving ev-2-ALT unfolded!
        using (var s = EngineSession.Connect(b1Manifest, b1DivSlot))
        {
            s.BindActor(new("w1", "w1", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-w1", 1, "cove", "joinCommunity", ActorId: "w1", Outcome: "seed"));
            s.RecordCommunityFact(new("sa-grant0", 1, "cove", "setAccess", ActorId: "ext", Authorized: true));
            s.RecordCommunityFact(new("ev-1", 2, "cove", "event", ActorId: "w1", TargetId: "dock", Outcome: "built"));
            s.RecordCommunityFact(new("ev-2-ALT", 3, "cove", "event", ActorId: "w1", TargetId: "nets", Outcome: "lost"));
            s.RecordCommunityFact(new("ev-3", 4, "cove", "event", ActorId: "w1", TargetId: "sail", Outcome: "stitched"));
            s.RecordCommunityFact(new("sa-rev5", 5, "cove", "setAccess", ActorId: "ext", Authorized: false));
            s.RecordCommunityFact(new("sa-reg5", 5, "cove", "setAccess", ActorId: "ext", Authorized: true));
            s.RecordCommunityFact(new("ev-4", 6, "cove", "event", ActorId: "w1", TargetId: "bell", Outcome: "rung"));
            s.RecordCommunityFact(new("ev-5", 6, "cove", "event", ActorId: "w1", TargetId: "gate", Outcome: "shut"));
            s.Save();
        }
        using (var s = EngineSession.Connect(b1Manifest, b1DivSlot))
        {
            var divVisit = s.CommunityVisitSummary(new("ch-b1", "cove", "authorized", "w1", Cursor: b1CursorA));
            Require(divVisit.HistoryGap && divVisit.GapReason == "truncated_retention" && divVisit.RetainedFromTick == 2,
                $"B1(a): Pre-anchor compaction missed gap on diverged branch: {divVisit.HistoryGap}:{divVisit.GapReason}:{divVisit.RetainedFromTick}");
        }

        // Case 2 (Blocker 2 + Minor 3 Population Unchanged): Cross-site lifecycle transitions for joinCommunity actors, hidden witnessed join, same-tick, and post-anchor join.
        string b2Slot = Path.Combine(directory, "ch-b2.sim");
        var b2Manifest = WorldManifest("ch-b2");
        using (var s = EngineSession.Connect(b2Manifest, b2Slot))
        {
            foreach (string id in new[] { "ada", "bob", "eve", "carl", "dan" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-s-ada", 1, "ada", "seed", HomeSite: "north"));
            s.RecordLifecycle(new("lc-s-bob", 1, "bob", "seed", HomeSite: "south"));
            s.RecordLifecycle(new("lc-s-eve", 1, "eve", "seed", HomeSite: "south"));
            s.RecordLifecycle(new("lc-s-dan", 1, "dan", "seed", HomeSite: "south"));
            s.RecordCommunityFact(new("j-bob-n", 2, "north", "joinCommunity", ActorId: "bob", Outcome: "arrival"));
            // Hidden witnessed join for eve (witness ada only) + left before death check.
            s.RecordCommunityFact(new("j-eve-n", 2, "north", "joinCommunity", ActorId: "eve", Outcome: "arrival", Visibility: "witnessed", Witnesses: ["ada"]));
            var vAda1 = s.CommunityVisitSummary(new("ch-b2", "north", "authorized", "ada", AsOfTick: 5));
            var vPub1 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 5));
            Require(vAda1.PopulationNet.ClosingPopulation == 3 && vPub1.PopulationNet.ClosingPopulation == 2,
                $"B2 setup pop mismatch: ada={vAda1.PopulationNet.ClosingPopulation}, pub={vPub1.PopulationNet.ClosingPopulation}");

            // Same-tick post-anchor cross-site migration of bob at tick 5!
            s.RecordLifecycle(new("lc-mig-bob", 5, "bob", "migrate", HomeSite: "south"));
            // Public & Ada post-anchor Visit 2 at tick 5.
            var vPub2 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 5, Cursor: vPub1.NextCursor));
            Require(!vPub2.HistoryGap && !vPub2.Unchanged && vPub2.PopulationNet.BaselinePopulation == 2 &&
                    vPub2.PopulationNet.Departures == 1 && vPub2.PopulationNet.ClosingPopulation == 1 && vPub2.PopulationNet.NetDelta == -1 &&
                    vPub2.Summary.MovesCount == 1 && vPub2.Items.Any(i => i.EventId == "lc-mig-bob" && i.Category == "move"),
                $"B2 same-tick cross-site migrate failed: gap={vPub2.GapReason} unch={vPub2.Unchanged} base={vPub2.PopulationNet.BaselinePopulation} dep={vPub2.PopulationNet.Departures}");

            // Second arrival & migration of bob (already out of north -> west at tick 6) must NOT double-emit a departure in north.
            s.RecordLifecycle(new("lc-arr-bob-w", 6, "bob", "arrive", HomeSite: "west"));
            s.RecordLifecycle(new("lc-mig-bob-2", 6, "bob", "migrate", HomeSite: "east"));
            var vPub3 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 6, Cursor: vPub2.NextCursor));
            Require(!vPub3.HistoryGap && vPub3.Unchanged && vPub3.Items.Length == 0 && vPub3.PopulationNet.Departures == 0,
                "B2 second out-of-community migration of departed actor falsely emitted item or departure.");

            // Cross-site migration of eve (whose join was witnessed only by ada) + post-anchor public join of dan (salience 50 -> filtered at MinSalience 80 yet Unchanged=false).
            s.RecordLifecycle(new("lc-mig-eve", 7, "eve", "migrate", HomeSite: "west"));
            var vCarl = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 7, Cursor: vPub3.NextCursor));
            Require(vCarl.Items.All(i => i.EventId != "lc-mig-eve") && vCarl.Summary.MovesCount == 0 &&
                    vCarl.PopulationNet.Departures == 0 && vCarl.Unchanged,
                "B2 hidden witnessed join leaked cross-site lifecycle transition to public.");
            var vAda7 = s.CommunityVisitSummary(new("ch-b2", "north", "authorized", "ada", AsOfTick: 7, Cursor: vAda1.NextCursor));
            Require(vAda7.Items.Any(i => i.EventId == "lc-mig-bob" && i.Category == "move") &&
                    vAda7.Items.Any(i => i.EventId == "lc-mig-eve" && i.Category == "move") &&
                    vAda7.PopulationNet.Departures == 2 && vAda7.Summary.MovesCount == 2 && !vAda7.Unchanged,
                "B2 witness Ada missed visible cross-site transitions.");

            // Post-anchor join of dan (tick 8) after seeded at south (tick 1) must NOT falsify LcCount / trigger rewound_or_diverged!
            var vDanAnchor5 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 5));
            s.RecordCommunityFact(new("j-dan-n", 8, "north", "joinCommunity", ActorId: "dan", Outcome: "arrival"));
            var vDanJoin8 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 8, MinSalience: 80)); // warmup check first
            Require(vDanJoin8.PopulationNet.ClosingPopulation == 2, "B2 dan join closing population check.");
            var vDanAnchor5S80 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 5, MinSalience: 80));
            var vDanAfter8S80 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 8, MinSalience: 80, Cursor: vDanAnchor5S80.NextCursor));
            Require(!vDanAfter8S80.HistoryGap && vDanAfter8S80.TotalItems == 0 &&
                    vDanAfter8S80.PopulationNet.Arrivals == 1 && !vDanAfter8S80.Unchanged,
                $"B2 MinSalience/post-anchor join failed: gap={vDanAfter8S80.GapReason} unch={vDanAfter8S80.Unchanged} arr={vDanAfter8S80.PopulationNet.Arrivals}");
            var vDanAfter8 = s.CommunityVisitSummary(new("ch-b2", "north", "public", AsOfTick: 8, Cursor: vDanAnchor5.NextCursor));
            Require(!vDanAfter8.HistoryGap && vDanAfter8.PopulationNet.ClosingPopulation == 2,
                $"B2 post-anchor join after prior-site seed caused false gap: {vDanAfter8.GapReason}");
        }

        // Case 3 (Blocker 3 + Minor 2): Witnessed diplomacy encounter IDs redacted from EvidenceIds (active, parked, and evicted) + encounter eviction updates FoldedThroughTick.
        string b3Slot = Path.Combine(directory, "ch-b3.sim");
        var b3Manifest = WorldManifest("ch-b3");
        using (var s = EngineSession.Connect(b3Manifest, b3Slot))
        {
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-alice", 1, "glen", "joinCommunity", ActorId: "alice", Outcome: "seed"));
            s.RecordCommunityFact(new("j-bob", 1, "glen", "joinCommunity", ActorId: "bob", Outcome: "seed"));
            s.RecordCommunityFact(new("ev-early-cite", 2, "glen", "event", ActorId: "bob", TargetId: "lamp", Outcome: "checked",
                EvidenceIds: ["enc-sec"]));
            s.RecordEncounter(new("e-sec", 3, "enc-sec", "patrol", "repelled",
                [new("watch", "loss", ParticipantActorIds: ["alice"]), new("raiders", "win")],
                SiteId: "glen", WitnessActorIds: ["alice"]));
            s.RecordEncounter(new("e-pub", 3, "enc-pub", "patrol", "draw",
                [new("watch", "draw"), new("scouts", "draw")],
                SiteId: "glen"));
            s.RecordCommunityFact(new("ev-cite", 4, "glen", "event", ActorId: "bob", TargetId: "gate", Outcome: "checked",
                EvidenceIds: ["enc-sec", "enc-pub"]));

            Require(s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "alice", AsOfTick: 2))
                    .Items.Single(i => i.EventId == "ev-early-cite").EvidenceIds.Length == 0,
                "B3: Witness Alice time-traveled future encounter evidence at AsOfTick=2.");
            var pubVis = s.CommunityVisitSummary(new("ch-b3", "glen", "public"));
            var bobVis = s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "bob"));
            var aliceVis = s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "alice"));
            Require(pubVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]),
                $"B3: Public leaked enc-sec evidence: {string.Join(",", pubVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds)}");
            Require(bobVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]),
                $"B3: Bob leaked enc-sec evidence: {string.Join(",", bobVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds)}");
            Require(aliceVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub", "enc-sec"]),
                $"B3: Witness Alice missing authorized enc-sec evidence in VisitSummary: {string.Join(",", aliceVis.Items.Single(i => i.EventId == "ev-cite").EvidenceIds)}");
            Require(s.CommunityHistory(new("ch-b3", "glen", "public")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]) &&
                    s.CommunityHistory(new("ch-b3", "glen", "authorized", "bob")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]) &&
                    s.CommunityHistory(new("ch-b3", "glen", "authorized", "alice")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub", "enc-sec"]),
                "B3: CommunityHistory encounter evidence redaction mismatch.");
            s.Save();
        }
        // Parked diplomacy (configure disabling diplomacy) still protects active & witness sees enc-sec cleanly.
        var b3ParkedManifest = new HostManifest(1, "ch-b3", b3Manifest.Provides, ["identity", "chronicle"]);
        using (var s = EngineSession.Connect(b3Manifest, b3Slot))
        {
            s.Configure(b3ParkedManifest);
            Require(s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "alice", AsOfTick: 2))
                    .Items.Single(i => i.EventId == "ev-early-cite").EvidenceIds.Length == 0,
                "B3: Parked witness Alice time-traveled future encounter evidence at AsOfTick=2.");
            Require(s.CommunityVisitSummary(new("ch-b3", "glen", "public")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]) &&
                    s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "bob")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub"]) &&
                    s.CommunityVisitSummary(new("ch-b3", "glen", "authorized", "alice")).Items.Single(i => i.EventId == "ev-cite").EvidenceIds.SequenceEqual(["enc-pub", "enc-sec"]),
                "B3: Parked diplomacy encounter evidence redaction mismatch.");
        }

        // Minor 2 + Blocker 3 evicted encounter: roll over MaxEncounters at tick 4 -> tick 5, save & reload -> FoldedThroughTick == 4, RetainedFromTick == 4, folded enc-0 stays protected.
        string m2Slot = Path.Combine(directory, "ch-m2.sim");
        var m2Manifest = WorldManifest("ch-m2");
        string m2PreEvictCursor;
        string m2PreFactCursor;
        using (var s = EngineSession.Connect(m2Manifest, m2Slot))
        {
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-alice", 1, "glen", "joinCommunity", ActorId: "alice", Outcome: "seed"));
            s.RecordCommunityFact(new("j-bob", 1, "glen", "joinCommunity", ActorId: "bob", Outcome: "seed"));
            s.RecordEncounter(new("e-0", 4, "enc-0", "patrol", "repelled",
                [new("watch", "loss", ParticipantActorIds: ["alice"]), new("raiders", "win")],
                SiteId: "glen", WitnessActorIds: ["alice"]));
            m2PreEvictCursor = s.CommunityVisitSummary(new("ch-m2", "glen", "public", AsOfTick: 4)).NextCursor!;
            for (int i = 1; i < DiplomacyBook.MaxEncounters; i++)
                s.RecordEncounter(new($"e-{i}", 4, $"enc-{i}", "patrol", "draw", [new("watch", "draw"), new("raiders", "draw")], SiteId: "glade"));
            s.RecordEncounter(new("e-over", 5, "enc-over", "patrol", "draw", [new("watch", "draw"), new("raiders", "draw")], SiteId: "glen"));
            m2PreFactCursor = s.CommunityVisitSummary(new("ch-m2", "glen", "authorized", "bob")).NextCursor!;
            s.RecordCommunityFact(new("ev-after-evict", 5, "glen", "event", ActorId: "bob", TargetId: "wall", Outcome: "mended",
                EvidenceIds: ["enc-0"]));
            s.Save();
        }
        using (var s = EngineSession.Connect(m2Manifest, m2Slot))
        {
            Require(s.DiplomacyStatus().FoldedEncounters == 1, "M2: Expected 1 folded encounter.");
            var vAfterEvict = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vAfterEvict.HistoryGap && vAfterEvict.GapReason == "truncated_retention" && vAfterEvict.RetainedFromTick == 4,
                $"M2: Encounter-only eviction missed RetainedFromTick=4: {vAfterEvict.GapReason}:{vAfterEvict.RetainedFromTick}");
            Require(s.CommunityVisitSummary(new("ch-m2", "glen", "authorized", "bob"))
                    .Items.Single(i => i.EventId == "ev-after-evict").EvidenceIds.Length == 0 &&
                    s.CommunityVisitSummary(new("ch-m2", "glen", "authorized", "bob", Cursor: m2PreFactCursor))
                    .Items.Single(i => i.EventId == "ev-after-evict").EvidenceIds.Length == 0 &&
                    s.CommunityHistory(new("ch-m2", "glen", "authorized", "bob", Kind: "event"))
                    .Items.Single(i => i.EventId == "ev-after-evict").EvidenceIds.Length == 0,
                "B3: Folded witnessed encounter ID enc-0 leaked after eviction and reload.");

            // Parked diplomacy fallback reads FoldedEncountersThroughTick and still protects folded enc-0.
            s.Configure(new HostManifest(1, "ch-m2", m2Manifest.Provides, ["identity", "chronicle"]));
            var vParkedEvict = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vParkedEvict.HistoryGap && vParkedEvict.GapReason == "truncated_retention" && vParkedEvict.RetainedFromTick == 4,
                $"M2: Parked diplomacy missed RetainedFromTick=4: {vParkedEvict.GapReason}:{vParkedEvict.RetainedFromTick}");
            Require(s.CommunityVisitSummary(new("ch-m2", "glen", "authorized", "bob", Cursor: m2PreFactCursor))
                    .Items.Single(i => i.EventId == "ev-after-evict").EvidenceIds.Length == 0,
                "B3: Parked folded witnessed encounter ID enc-0 leaked after eviction.");
        }
        // R2 Minor 4: Reusing an evicted witnessed EncounterId rejects cleanly (re-enabling diplomacy on m2Slot).
        using (var s = EngineSession.Connect(m2Manifest, m2Slot))
        {
            Reject<ArgumentException>(() => s.RecordEncounter(new("e-reuse-0", 6, "enc-0", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "glen")), "already exists");
        }
        SaveEdits.Refuse(m2Manifest, m2Slot, "Invalid diplomacy checkpoint header.", save =>
        {
            var d = save["diplomacy"]!;
            d["foldedEncounters"] = 1;
            d["foldedEncountersThroughTick"] = -1;
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        });
        SaveEdits.Refuse(m2Manifest, m2Slot, "Invalid diplomacy checkpoint header.", save =>
        {
            var d = save["diplomacy"]!;
            d["foldedEncounters"] = 1;
            d["foldedEncountersThroughTick"] = null;
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        });
        SaveEdits.Refuse(m2Manifest, m2Slot, "Invalid encounter record in checkpoint.", save =>
        {
            var d = save["diplomacy"]!;
            d["encounters"]!.AsArray()[0]!["encounterId"] = "enc-0";
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        });
        string m2LegacySlot = Path.Combine(directory, "ch-m2-legacy.sim");
        File.WriteAllBytes(m2LegacySlot, SaveEdits.Edited(File.ReadAllBytes(m2Slot), save =>
        {
            var d = save["diplomacy"]!.AsObject();
            d.Remove("foldedEncountersThroughTick");
            d.Remove("foldedWitnessedEncounterIds");
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        }));
        using (var s = EngineSession.Connect(m2Manifest, m2LegacySlot))
        {
            Require(s.DiplomacyStatus().FoldedEncounters == 1, "C2-P1: Expected FoldedEncounters == 1 on legacy restore.");
            var vLegacy = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vLegacy.HistoryGap && vLegacy.GapReason == "truncated_retention" && vLegacy.RetainedFromTick == 4,
                $"C2-P1: Active legacy folded diplomacy save missed RetainedFromTick=4: {vLegacy.GapReason}:{vLegacy.RetainedFromTick}");
            Reject<ArgumentException>(() => s.RecordEncounter(new("e-bad-dup", 6, "enc-over", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "glen")), "already exists");
            Require(s.DiplomacyStatus().FoldedEncounters == 1, "C2-P1: Rejected encounter mutated legacy diplomacy state.");
            s.Save();
        }
        Require(SaveEdits.Read(m2LegacySlot)["diplomacy"]!["foldedEncountersThroughTick"]!.GetValue<long>() == 4,
            "C2-P1: Upgraded legacy save did not persist foldedEncountersThroughTick == 4.");
        using (var s = EngineSession.Connect(m2Manifest, m2LegacySlot))
        {
            Require(s.DiplomacyStatus().FoldedEncounters == 1, "C2-P1: Reopened legacy save lost FoldedEncounters == 1.");
            var vUpgraded = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vUpgraded.HistoryGap && vUpgraded.GapReason == "truncated_retention" && vUpgraded.RetainedFromTick == 4,
                $"C2-P1: Reopened upgraded legacy save missed RetainedFromTick=4: {vUpgraded.GapReason}:{vUpgraded.RetainedFromTick}");
            s.RecordEncounter(new("e-legacy-next", 6, "enc-legacy-next", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "glen"));
            Require(s.DiplomacyStatus().FoldedEncounters == 2, "C2-P1: Expected FoldedEncounters == 2 after next eviction.");
            s.Save();
        }
        using (var s = EngineSession.Connect(m2Manifest, m2LegacySlot))
        {
            Require(s.DiplomacyStatus().FoldedEncounters == 2, "C2-P1: Expected FoldedEncounters == 2 after reopen.");
            var vPostEvict = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vPostEvict.HistoryGap && vPostEvict.GapReason == "truncated_retention" && vPostEvict.RetainedFromTick >= 4,
                $"C2-P1: Post-upgrade eviction missed RetainedFromTick >= 4: {vPostEvict.GapReason}:{vPostEvict.RetainedFromTick}");
        }
        SaveEdits.Open(new HostManifest(1, "ch-m2", m2Manifest.Provides, ["identity", "chronicle"]), m2Slot, save =>
        {
            var d = save["diplomacy"]!.AsObject();
            d.Remove("foldedEncountersThroughTick");
            d.Remove("foldedWitnessedEncounterIds");
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        }, s =>
        {
            var vParkedLegacy = s.CommunityVisitSummary(new("ch-m2", "glen", "public", Cursor: m2PreEvictCursor));
            Require(vParkedLegacy.HistoryGap && vParkedLegacy.GapReason == "truncated_retention" && vParkedLegacy.RetainedFromTick == 4,
                $"C2-P1: Parked legacy folded diplomacy save missed RetainedFromTick=4: {vParkedLegacy.GapReason}:{vParkedLegacy.RetainedFromTick}");
        });
        string m2ZeroSlot = Path.Combine(directory, "ch-m2-zero.sim");
        using (var s = EngineSession.Connect(m2Manifest, m2ZeroSlot))
        {
            s.RecordEncounter(new("e-z", 2, "enc-z", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "glade"));
            s.Save();
        }
        SaveEdits.Refuse(m2Manifest, m2ZeroSlot, "Invalid diplomacy checkpoint header.", save =>
        {
            var d = save["diplomacy"]!;
            d["foldedEncounters"] = 0;
            d["foldedEncountersThroughTick"] = 0;
            var img = JsonSerializer.Deserialize<DiplomacyImage>(d.ToJsonString(), EngineSession.Json)!;
            d["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
        });

        // Case 4 (Minor 1 + Minor 3 + Minor 4): Revoked-window occupation excluded, MinSalience filters hhDeltas/occDeltas, unseen witnessed retraction suppressed.
        string m134Slot = Path.Combine(directory, "ch-m134.sim");
        var m134Manifest = WorldManifest("ch-m134");
        using (var s = EngineSession.Connect(m134Manifest, m134Slot))
        {
            foreach (string id in new[] { "alice", "bob", "ext" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("sa-ext", 1, "mill", "setAccess", ActorId: "ext", Authorized: true));
            s.RecordCommunityFact(new("j-bob", 1, "mill", "joinCommunity", ActorId: "bob", Occupation: "mason", Outcome: "seed"));
            s.RecordSocial(new("p-alice", 1, "alice", "personality") { Personality = new(Honesty: 90) });
            s.RecordSocial(new("p-bob", 1, "bob", "personality") { Personality = new(Honesty: 90) });
            s.RecordSocial(new("wit-sec-ret", 2, "alice", "see", Subject: "mill", Predicate: "status", Value: "sabotaged", Until: 20));
            s.RecordCommunityFact(new("sec-ret", 2, "mill", "event", ActorId: "alice", TargetId: "wheel", Outcome: "jammed",
                Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["wit-sec-ret"]));

            var extV1 = s.CommunityVisitSummary(new("ch-m134", "mill", "authorized", "ext", AsOfTick: 4));
            var bobV1 = s.CommunityVisitSummary(new("ch-m134", "mill", "authorized", "bob", AsOfTick: 3));
            var pubS80Anchor = s.CommunityVisitSummary(new("ch-m134", "mill", "public", AsOfTick: 3, MinSalience: 80));

            s.RecordCommunityFact(new("ret-sec-ret", 4, "mill", "retract", RetractsEventId: "sec-ret"));
            s.RecordSocial(new("tell-sec-ret", 5, "alice", "tell", Other: "bob", Reference: "wit-sec-ret"));
            var bobV2 = s.CommunityVisitSummary(new("ch-m134", "mill", "authorized", "bob", AsOfTick: 5, Cursor: bobV1.NextCursor));
            Require(!bobV2.Summary.RetractedEventIds.Contains("sec-ret", StringComparer.Ordinal),
                "M4: Unseen pre-anchor witnessed retraction leaked when hearsay arrived later.");

            // M1: ext revoked tick 5..7, bob changes mason -> spy (tick 6), ext regranted tick 7, bob changes -> baker (tick 8), household event tick 8.
            s.RecordCommunityFact(new("rev-ext", 5, "mill", "setAccess", ActorId: "ext", Authorized: false));
            s.RecordCommunityFact(new("occ-spy", 6, "mill", "setOccupation", ActorId: "bob", Occupation: "spy", Salience: 50));
            s.RecordCommunityFact(new("reg-ext", 7, "mill", "setAccess", ActorId: "ext", Authorized: true));
            s.RecordCommunityFact(new("occ-baker", 8, "mill", "setOccupation", ActorId: "bob", Occupation: "baker", Salience: 50));
            s.RecordHousehold(new("hh-mill-form", 8, "hh-mill", "form", ActorId: "alice", Site: "mill"));
            s.RecordHousehold(new("hh-mill-join", 8, "hh-mill", "join", ActorId: "bob"));

            var extV2 = s.CommunityVisitSummary(new("ch-m134", "mill", "authorized", "ext", AsOfTick: 8, Cursor: extV1.NextCursor));
            var occDelta = extV2.Summary.OccupationDeltas.Single(d => d.EventId == "occ-baker");
            Require(occDelta.PreviousOccupation == "mason" && occDelta.CurrentOccupation == "baker",
                $"M1: PreviousOccupation leaked revoked-window occupation or dropped baseline: {occDelta.PreviousOccupation}->{occDelta.CurrentOccupation}");

            // M3: MinSalience: 80 filters out salience-40 household & salience-50 occupation deltas cleanly!
            var pubS80V2 = s.CommunityVisitSummary(new("ch-m134", "mill", "public", AsOfTick: 8, MinSalience: 80, Cursor: pubS80Anchor.NextCursor));
            Require(pubS80V2.TotalItems == 0 && pubS80V2.Summary.HouseholdDeltasCount == 0 &&
                    pubS80V2.Summary.OccupationDeltasCount == 0 && pubS80V2.Unchanged,
                $"M3: High MinSalience leaked deltas: hh={pubS80V2.Summary.HouseholdDeltasCount}, occ={pubS80V2.Summary.OccupationDeltasCount}, unch={pubS80V2.Unchanged}");

            // M5: Case-insensitive workOutcome plan/intent/planned rejection.
            foreach (string badPlan in new[] { "PLAN", "Intent", " Planned " })
            {
                Reject<ArgumentException>(() => s.RecordCommunityFact(new($"bad-{badPlan.Trim()}", 9, "mill", "workOutcome",
                    ActorId: "bob", TargetId: "bench", Outcome: badPlan)), "plan or intent");
            }
        }

        // Case 5 (Minor 5): Compaction header FoldedThroughTick > max(byCommunity floor) and empty facts when FoldedCount > 0 rejected.
        string m5Slot = Path.Combine(directory, "visit-compact-br2.sim");
        SaveEdits.Refuse(WorldManifest("cmp-w", "br2", new CompactionPolicy(RetainObservations: 4) { RetainCommunityFacts = 2 }),
            m5Slot, "compaction counts do not reconcile", save =>
            {
                save["chronicle"]!["community"]!["compacted"]!["foldedThroughTick"] = 99;
            });
        SaveEdits.Refuse(WorldManifest("cmp-w", "br2", new CompactionPolicy(RetainObservations: 4) { RetainCommunityFacts = 2 }),
            m5Slot, "Invalid saved community chronicle facts.", save =>
            {
                save["chronicle"]!["community"]!["facts"] = new JsonArray();
            });

        // R2 Minor 1: Hearsay-revealed witnessed joinCommunity surfaces pre-anchor cross-site lifecycle item without duplicate for original witness.
        string r2m1Slot = Path.Combine(directory, "ch-r2m1.sim");
        var r2m1Manifest = WorldManifest("ch-r2m1");
        using (var s = EngineSession.Connect(r2m1Manifest, r2m1Slot))
        {
            foreach (string id in new[] { "ada", "bob", "carl" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordSocial(new("p-ada", 1, "ada", "personality") { Personality = new(Honesty: 90) });
            s.RecordSocial(new("p-carl", 1, "carl", "personality") { Personality = new(Honesty: 90) });
            s.RecordLifecycle(new("lc-s-ada", 1, "ada", "seed", HomeSite: "north"));
            s.RecordLifecycle(new("lc-s-bob", 1, "bob", "seed", HomeSite: "south"));
            s.RecordSocial(new("saw-bob", 2, "ada", "see", Subject: "bob", Predicate: "arrived", Value: "north", Until: 20));
            s.RecordCommunityFact(new("j-bob-n", 2, "north", "joinCommunity", ActorId: "bob", Outcome: "arrival",
                Visibility: "witnessed", Witnesses: ["ada"], EvidenceIds: ["saw-bob"]));
            s.RecordCommunityFact(new("sa-carl", 2, "north", "setAccess", ActorId: "carl", Authorized: true));
            s.RecordLifecycle(new("lc-mig-bob", 3, "bob", "migrate", HomeSite: "west"));

            var carlV1 = s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "carl", AsOfTick: 3));
            var adaV1 = s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 3));
            Require(carlV1.Items.All(i => i.EventId is not ("j-bob-n" or "lc-mig-bob")) && carlV1.PopulationNet.ClosingPopulation == 1,
                "R2M1: Carl V1 leaked unseen witnessed join or cross-site migrate.");
            Require(adaV1.Items.Any(i => i.EventId == "j-bob-n") &&
                    adaV1.Items.Any(i => i.EventId == "lc-mig-bob" && i.Category == "move" && i.Visibility == "witnessed" && i.Basis == "witnessed"),
                "R2M1: Witness Ada V1 missed witnessed join or cross-site move.");

            s.RecordSocial(new("tell-carl-bob", 4, "ada", "tell", Other: "carl", Reference: "saw-bob"));
            var carlV2 = s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "carl", AsOfTick: 4, Cursor: carlV1.NextCursor));
            Require(!carlV2.Unchanged &&
                    carlV2.Items.Any(i => i.EventId == "j-bob-n" && i.Basis == "hearsay") &&
                    carlV2.Items.Any(i => i.EventId == "lc-mig-bob" && i.Category == "move" && i.Visibility == "witnessed" && i.Basis == "hearsay") &&
                    carlV2.PopulationNet.Reconciled,
                $"R2M1: Carl V2 failed to surface hearsay-revealed cross-site migrate: items={string.Join(",", carlV2.Items.Select(i => $"{i.EventId}:{i.Basis}"))}");
            var carlV3 = s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "carl", AsOfTick: 4, Cursor: carlV2.NextCursor));
            Require(carlV3.Unchanged && carlV3.TotalItems == 0, "R2M1: Carl V3 should be unchanged.");
            var adaV2 = s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: adaV1.NextCursor));
            Require(adaV2.Unchanged && adaV2.TotalItems == 0, "R2M1: Witness Ada V2 should not duplicate cross-site migrate.");

            // R2 Minor 2: Crafted cursors with negative AnchorPermStructuralCount, null PrefixFingerprint, or continuation page missing PageLastId reject cleanly.
            static string EncodeRawCursor(JsonObject obj) =>
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(obj.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');

            JsonObject BaseValidCursor()
            {
                byte[] padded = Convert.FromBase64String(adaV1.NextCursor!.Replace('-', '+').Replace('_', '/') +
                    (adaV1.NextCursor.Length % 4 == 2 ? "==" : adaV1.NextCursor.Length % 4 == 3 ? "=" : ""));
                return JsonNode.Parse(padded)!.AsObject();
            }

            var negStruct = BaseValidCursor();
            negStruct["anchorPermStructuralCount"] = -1;
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(negStruct))), "does not match");

            var nullFp = BaseValidCursor();
            nullFp["prefixFingerprint"] = null;
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(nullFp))), "Malformed visit cursor");

            var badPage = BaseValidCursor();
            badPage["isPageCursor"] = true;
            badPage["pageAsOfTick"] = 4;
            badPage["pageLastTick"] = 3;
            badPage["pageLastId"] = null;
            badPage["pageLastSource"] = "community";
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(badPage))), "does not match");

            var negPageTick = BaseValidCursor();
            negPageTick["isPageCursor"] = true;
            negPageTick["pageAsOfTick"] = 4;
            negPageTick["pageLastTick"] = -1;
            negPageTick["pageLastId"] = "j-bob-n";
            negPageTick["pageLastSource"] = "community";
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(negPageTick))), "does not match");

            var foldExceedsTotal = BaseValidCursor();
            foldExceedsTotal["commTotalEver"] = 1;
            foldExceedsTotal["commFoldedSeen"] = 2;
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(foldExceedsTotal))), "does not match");

            var dipHashOverflow = BaseValidCursor();
            dipHashOverflow["dipTotalEver"] = 1;
            dipHashOverflow["dipFoldedSeen"] = 1;
            dipHashOverflow["anchorDipTickHashes"] = new JsonArray("0123");
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(dipHashOverflow))), "does not match");

            var dupDipHash = BaseValidCursor();
            dupDipHash["dipTotalEver"] = 2;
            dupDipHash["dipFoldedSeen"] = 0;
            dupDipHash["anchorDipTickHashes"] = new JsonArray("aaaa", "aaaa");
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(dupDipHash))), "does not match");

            var negPageBase = BaseValidCursor();
            negPageBase["isPageCursor"] = true;
            negPageBase["pageAsOfTick"] = 4;
            negPageBase["pageBaselineTick"] = -1;
            negPageBase["pageLastTick"] = 3;
            negPageBase["pageLastId"] = "j-bob-n";
            negPageBase["pageLastSource"] = "community";
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(negPageBase))), "does not match");

            var nullPageBase = BaseValidCursor();
            nullPageBase["isPageCursor"] = true;
            nullPageBase["pageAsOfTick"] = 4;
            nullPageBase["pageBaselineTick"] = null;
            nullPageBase["pageLastTick"] = 3;
            nullPageBase["pageLastId"] = "j-bob-n";
            nullPageBase["pageLastSource"] = "community";
            Reject<ArgumentException>(() => s.CommunityVisitSummary(new("ch-r2m1", "north", "authorized", "ada", AsOfTick: 4, Cursor: EncodeRawCursor(nullPageBase))), "does not match");
        }

        // R3 Minor 1: Multi-episode public join -> leave -> witnessed rejoin -> cross-site relocate uses episode-local visibility/hearsay without leaking public.
        string r3m1Slot = Path.Combine(directory, "ch-r3m1.sim");
        var r3m1Manifest = WorldManifest("ch-r3m1");
        using (var s = EngineSession.Connect(r3m1Manifest, r3m1Slot))
        {
            foreach (string id in new[] { "alice", "bob", "carl" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordSocial(new("p-alice", 1, "alice", "personality") { Personality = new(Honesty: 90) });
            s.RecordSocial(new("p-carl", 1, "carl", "personality") { Personality = new(Honesty: 90) });
            s.RecordLifecycle(new("lc-s-alice", 1, "alice", "seed", HomeSite: "north"));
            s.RecordLifecycle(new("lc-s-bob", 1, "bob", "seed", HomeSite: "south"));
            s.RecordCommunityFact(new("sa-carl", 1, "north", "setAccess", ActorId: "carl", Authorized: true));
            s.RecordCommunityFact(new("j-bob-1", 1, "north", "joinCommunity", ActorId: "bob", Outcome: "arrival"));
            s.RecordCommunityFact(new("lv-bob-2", 2, "north", "leaveCommunity", ActorId: "bob"));
            s.RecordSocial(new("saw-bob-3", 3, "alice", "see", Subject: "bob", Predicate: "rejoined", Value: "north", Until: 20));
            s.RecordCommunityFact(new("j-bob-3", 3, "north", "joinCommunity", ActorId: "bob", Outcome: "arrival",
                Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["saw-bob-3"]));
            s.RecordLifecycle(new("lc-mig-bob-4", 4, "bob", "migrate", HomeSite: "west"));

            var carlV1 = s.CommunityVisitSummary(new("ch-r3m1", "north", "authorized", "carl", AsOfTick: 4));
            var aliceV1 = s.CommunityVisitSummary(new("ch-r3m1", "north", "authorized", "alice", AsOfTick: 4));
            Require(carlV1.Items.All(i => i.EventId is not ("j-bob-3" or "lc-mig-bob-4")) && carlV1.PopulationNet.ClosingPopulation == 1,
                "R3M1: Carl V1 leaked unseen witnessed rejoin or cross-site migrate.");
            Require(aliceV1.Items.Any(i => i.EventId == "j-bob-3" && i.Visibility == "witnessed" && i.Basis == "witnessed") &&
                    aliceV1.Items.Any(i => i.EventId == "lc-mig-bob-4" && i.Visibility == "witnessed" && i.Basis == "witnessed" && i.Category == "move"),
                $"R3M1: Witness Alice V1 misclassified multi-episode cross-site move: items={string.Join(",", aliceV1.Items.Select(i => $"{i.EventId}:{i.Visibility}:{i.Basis}"))}");

            s.RecordSocial(new("tell-carl-3", 5, "alice", "tell", Other: "carl", Reference: "saw-bob-3"));
            var carlV2 = s.CommunityVisitSummary(new("ch-r3m1", "north", "authorized", "carl", AsOfTick: 5, Cursor: carlV1.NextCursor));
            Require(!carlV2.Unchanged &&
                    carlV2.Items.Any(i => i.EventId == "j-bob-3" && i.Visibility == "witnessed" && i.Basis == "hearsay") &&
                    carlV2.Items.Any(i => i.EventId == "lc-mig-bob-4" && i.Visibility == "witnessed" && i.Basis == "hearsay" && i.Category == "move") &&
                    carlV2.PopulationNet.Reconciled,
                $"R3M1: Carl V2 dropped or downgraded hearsay multi-episode move: items={string.Join(",", carlV2.Items.Select(i => $"{i.EventId}:{i.Visibility}:{i.Basis}"))}");
            var carlV3 = s.CommunityVisitSummary(new("ch-r3m1", "north", "authorized", "carl", AsOfTick: 5, Cursor: carlV2.NextCursor));
            Require(carlV3.Unchanged && carlV3.TotalItems == 0, "R3M1: Carl V3 should be unchanged.");
            var aliceV2 = s.CommunityVisitSummary(new("ch-r3m1", "north", "authorized", "alice", AsOfTick: 5, Cursor: aliceV1.NextCursor));
            Require(aliceV2.Unchanged && aliceV2.TotalItems == 0, "R3M1: Alice V2 should be unchanged.");
        }

        // R3 Minor 2: Newly appended backdated fact under multi-community clock skew (< AnchorTick, idx >= limit) triggers rewound_or_diverged instead of silent drop.
        string r3m2Slot = Path.Combine(directory, "ch-r3m2.sim");
        var r3m2Manifest = WorldManifest("ch-r3m2");
        using (var s = EngineSession.Connect(r3m2Manifest, r3m2Slot))
        {
            s.BindActor(new("ada", "ada", "person"));
            s.BindActor(new("bo", "bo", "person"));
            s.RecordCommunityFact(new("j-ada", 1, "north", "joinCommunity", ActorId: "ada", Outcome: "seed"));
            s.RecordCommunityFact(new("sv-later", 10, "south", "event", ActorId: "bo", TargetId: "gate", Outcome: "closed"));

            var northV1 = s.CommunityVisitSummary(new("ch-r3m2", "north", "public"));
            Require(northV1.AsOfTick == 10, $"R3M2: Expected anchorTick 10 from world tick, got {northV1.AsOfTick}.");

            s.RecordCommunityFact(new("nv-2", 2, "north", "event", ActorId: "ada", TargetId: "oven", Outcome: "lit"));
            var northV2 = s.CommunityVisitSummary(new("ch-r3m2", "north", "public", Cursor: northV1.NextCursor));
            Require(!northV2.Unchanged && northV2.HistoryGap && northV2.GapReason == "rewound_or_diverged" &&
                    northV2.RewoundFromTick == 10 &&
                    northV2.Items.Any(i => i.EventId == "nv-2"),
                $"R3M2: Backdated tail nv-2 was dropped or missed rewound_or_diverged: gap={northV2.HistoryGap}:{northV2.GapReason}:{northV2.RewoundFromTick} items={string.Join(",", northV2.Items.Select(i => i.EventId))}");
            var northV3 = s.CommunityVisitSummary(new("ch-r3m2", "north", "public", Cursor: northV2.NextCursor));
            Require(northV3.Unchanged && northV3.TotalItems == 0, "R3M2: North V3 should be unchanged.");
        }

        // R4 Minor 1: Lifecycle departure revoking access (revokeCutCommIdx == -1) hides occupation change on revokeCutTick from PreviousOccupation on return.
        string r4m1Slot = Path.Combine(directory, "ch-r4m1.sim");
        var r4m1Manifest = WorldManifest("ch-r4m1");
        using (var s = EngineSession.Connect(r4m1Manifest, r4m1Slot))
        {
            s.BindActor(new("alice", "alice", "person"));
            s.BindActor(new("bob", "bob", "person"));
            s.RecordLifecycle(new("lc-s-alice", 1, "alice", "seed", HomeSite: "mill"));
            s.RecordCommunityFact(new("j-bob", 1, "mill", "joinCommunity", ActorId: "bob", Occupation: "mason", Outcome: "seed"));
            var aliceV1 = s.CommunityVisitSummary(new("ch-r4m1", "mill", "authorized", "alice", AsOfTick: 4));

            s.RecordLifecycle(new("lc-mig-alice", 5, "alice", "migrate", HomeSite: "west"));
            s.RecordCommunityFact(new("occ-spy", 5, "mill", "setOccupation", ActorId: "bob", Occupation: "spy"));
            s.RecordLifecycle(new("lc-arr-alice", 7, "alice", "arrive", HomeSite: "mill"));
            s.RecordCommunityFact(new("occ-baker", 8, "mill", "setOccupation", ActorId: "bob", Occupation: "baker"));

            var aliceV2 = s.CommunityVisitSummary(new("ch-r4m1", "mill", "authorized", "alice", AsOfTick: 8, Cursor: aliceV1.NextCursor));
            Require(aliceV2.HistoryGap && aliceV2.GapReason == "permission_changed",
                $"R4M1: Expected permission_changed gap, got {aliceV2.GapReason}.");
            Require(aliceV2.Summary.OccupationDeltas.All(o => o.EventId != "occ-spy"),
                "R4M1: Revoked-window occupation occ-spy should be excluded.");
            var bakerOcc = aliceV2.Summary.OccupationDeltas.Single(o => o.EventId == "occ-baker");
            Require(bakerOcc.PreviousOccupation == "mason" && bakerOcc.CurrentOccupation == "baker",
                $"R4M1: Hidden revoke-tick occupation leaked into PreviousOccupation: prev={bakerOcc.PreviousOccupation}");
        }

        // R4 Minor 2: Same-tick diplomacy encounter with smaller EncounterId advances without false rewound_or_diverged, while diverged tick-10 state still rewinds.
        string r4m2Slot = Path.Combine(directory, "ch-r4m2.sim");
        string r4m2DivSlot = Path.Combine(directory, "ch-r4m2-div.sim");
        var r4m2Manifest = WorldManifest("ch-r4m2");
        string r4m2V1Cursor;
        using (var s = EngineSession.Connect(r4m2Manifest, r4m2Slot))
        {
            s.RecordEncounter(new("e-zz", 10, "enc-zz", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north"));
            var v1 = s.CommunityVisitSummary(new("ch-r4m2", "north", "public", AsOfTick: 10));
            Require(v1.TotalItems == 1 && v1.Items[0].EventId == "enc-zz", "R4M2: Expected enc-zz on V1.");
            r4m2V1Cursor = v1.NextCursor!;

            s.RecordEncounter(new("e-aa", 10, "enc-aa", "patrol", "victory",
                [new("watch", "win"), new("raiders", "loss")], SiteId: "north"));
            var v2 = s.CommunityVisitSummary(new("ch-r4m2", "north", "public", AsOfTick: 10, Cursor: r4m2V1Cursor));
            Require(!v2.HistoryGap && v2.GapReason == null && !v2.Unchanged &&
                    v2.TotalItems == 1 && v2.Items.Single().EventId == "enc-aa",
                $"R4M2: Smaller-ID tied-tick encounter caused false gap or wrong items: gap={v2.GapReason} items={string.Join(",", v2.Items.Select(i => i.EventId))}");
            var v3 = s.CommunityVisitSummary(new("ch-r4m2", "north", "public", AsOfTick: 10, Cursor: v2.NextCursor));
            Require(v3.Unchanged && v3.TotalItems == 0, "R4M2: V3 should be unchanged.");
        }
        using (var sDiv = EngineSession.Connect(r4m2Manifest, r4m2DivSlot))
        {
            sDiv.RecordEncounter(new("e-xx", 10, "enc-xx", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north"));
            var div = sDiv.CommunityVisitSummary(new("ch-r4m2", "north", "public", AsOfTick: 10, Cursor: r4m2V1Cursor));
            Require(div.HistoryGap && div.GapReason == "rewound_or_diverged" && div.RewoundFromTick == 10 &&
                    div.Items.Any(i => i.EventId == "enc-xx"),
                $"R4M2: Diverged tick-10 diplomacy state failed to report rewound_or_diverged: gap={div.GapReason}:{div.RewoundFromTick}");
        }

        // R5 Minor 1a: Length-prefixed DipTickEntryHash distinguishes pipe-containing encounter IDs and categories at tied ticks.
        string r5m1Slot = Path.Combine(directory, "ch-r5m1.sim");
        var r5m1Manifest = WorldManifest("ch-r5m1");
        using (var s = EngineSession.Connect(r5m1Manifest, r5m1Slot))
        {
            s.RecordEncounter(new("e-ab-c", 10, "a|b", "c", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north"));
            var v1 = s.CommunityVisitSummary(new("ch-r5m1", "north", "public", AsOfTick: 10));
            Require(v1.TotalItems == 1 && v1.Items[0].EventId == "a|b", "R5M1a: Expected enc a|b on V1.");

            s.RecordEncounter(new("e-a-bc", 10, "a", "b|c", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north"));
            var v2 = s.CommunityVisitSummary(new("ch-r5m1", "north", "public", AsOfTick: 10, Cursor: v1.NextCursor));
            Require(!v2.HistoryGap && !v2.Unchanged && v2.TotalItems == 1 && v2.Items.Single().EventId == "a",
                $"R5M1a: Pipe delimiter collision dropped enc 'a': gap={v2.GapReason} items={string.Join(",", v2.Items.Select(i => i.EventId))}");

            var v3 = s.CommunityVisitSummary(new("ch-r5m1", "north", "public", AsOfTick: 10, Cursor: v2.NextCursor));
            Require(v3.Unchanged && v3.TotalItems == 0, "R5M1a: V3 should be unchanged and not fail cursor decode.");
        }

        // R5 Minor 1b: Length-prefixed ComputePrefixFingerprint detects branch divergence across pipe-containing ActorId/RelatedActorId fields.
        string r5m1FpASlot = Path.Combine(directory, "ch-r5m1-fpA.sim");
        string r5m1FpBSlot = Path.Combine(directory, "ch-r5m1-fpB.sim");
        var r5m1FpManifest = WorldManifest("ch-r5m1-fp");
        string fpCursorA;
        using (var sA = EngineSession.Connect(r5m1FpManifest, r5m1FpASlot))
        {
            sA.BindActor(new("a|b", "a|b", "person"));
            sA.BindActor(new("c", "c", "person"));
            sA.RecordCommunityFact(new("ev-1", 1, "north", "event", ActorId: "a|b", RelatedActorId: "c", Outcome: "ok"));
            fpCursorA = sA.CommunityVisitSummary(new("ch-r5m1-fp", "north", "public", AsOfTick: 2)).NextCursor!;
        }
        using (var sB = EngineSession.Connect(r5m1FpManifest, r5m1FpBSlot))
        {
            sB.BindActor(new("a", "a", "person"));
            sB.BindActor(new("b|c", "b|c", "person"));
            sB.RecordCommunityFact(new("ev-1", 1, "north", "event", ActorId: "a", RelatedActorId: "b|c", Outcome: "ok"));
            var div = sB.CommunityVisitSummary(new("ch-r5m1-fp", "north", "public", AsOfTick: 2, Cursor: fpCursorA));
            Require(div.HistoryGap && div.GapReason == "rewound_or_diverged" && div.RewoundFromTick == 2,
                $"R5M1b: Pipe delimiter collision masked branch divergence: gap={div.GapReason}:{div.RewoundFromTick}");
        }

        // R6 Minor 1a: Full canonical CommunityFact hashing detects branch divergence when only Occupation differs on same EventId/Tick/Kind/ActorId.
        string r6m1OccASlot = Path.Combine(directory, "ch-r6m1-occA.sim");
        string r6m1OccBSlot = Path.Combine(directory, "ch-r6m1-occB.sim");
        var r6m1OccManifest = WorldManifest("ch-r6m1-occ");
        string occCursorA;
        using (var sA = EngineSession.Connect(r6m1OccManifest, r6m1OccASlot))
        {
            sA.BindActor(new("bob", "bob", "person"));
            sA.RecordCommunityFact(new("occ-1", 1, "north", "setOccupation", ActorId: "bob", Occupation: "mason"));
            occCursorA = sA.CommunityVisitSummary(new("ch-r6m1-occ", "north", "public", AsOfTick: 2)).NextCursor!;
        }
        using (var sB = EngineSession.Connect(r6m1OccManifest, r6m1OccBSlot))
        {
            sB.BindActor(new("bob", "bob", "person"));
            sB.RecordCommunityFact(new("occ-1", 1, "north", "setOccupation", ActorId: "bob", Occupation: "spy"));
            var div = sB.CommunityVisitSummary(new("ch-r6m1-occ", "north", "public", AsOfTick: 2, Cursor: occCursorA));
            Require(div.HistoryGap && div.GapReason == "rewound_or_diverged" && div.RewoundFromTick == 2,
                $"R6M1a: Canonical fact hashing missed occupation divergence: gap={div.GapReason}:{div.RewoundFromTick}");
        }

        // R6 Minor 1b: Full canonical EncounterView hashing in DipTickEntryHash detects branch divergence when only Reason differs at AnchorTick.
        string r6m1DipASlot = Path.Combine(directory, "ch-r6m1-dipA.sim");
        string r6m1DipBSlot = Path.Combine(directory, "ch-r6m1-dipB.sim");
        var r6m1DipManifest = WorldManifest("ch-r6m1-dip");
        string dipCursorA;
        using (var sA = EngineSession.Connect(r6m1DipManifest, r6m1DipASlot))
        {
            sA.RecordEncounter(new("e-1", 10, "enc-1", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north", Reason: "fog"));
            dipCursorA = sA.CommunityVisitSummary(new("ch-r6m1-dip", "north", "public", AsOfTick: 10)).NextCursor!;
        }
        using (var sB = EngineSession.Connect(r6m1DipManifest, r6m1DipBSlot))
        {
            sB.RecordEncounter(new("e-1", 10, "enc-1", "patrol", "draw",
                [new("watch", "draw"), new("raiders", "draw")], SiteId: "north", Reason: "ambush"));
            var div = sB.CommunityVisitSummary(new("ch-r6m1-dip", "north", "public", AsOfTick: 10, Cursor: dipCursorA));
            Require(div.HistoryGap && div.GapReason == "rewound_or_diverged" && div.RewoundFromTick == 10,
                $"R6M1b: Canonical encounter hashing missed Reason divergence at anchor tick: gap={div.GapReason}:{div.RewoundFromTick}");
        }

        // Codex P2: Household leave+rejoin, join+leave, and empty-household dissolve cycles report exact net deltas and member lists.
        string hhCycleSlot = Path.Combine(directory, "ch-c2-hh.sim");
        var hhCycleManifest = WorldManifest("ch-c2-hh");
        using (var s = EngineSession.Connect(hhCycleManifest, hhCycleSlot))
        {
            foreach (string id in new[] { "alice", "bob", "carl", "dave", "erin" })
                s.BindActor(new(id, id, "person"));
            s.RecordHousehold(new("hh-form", 1, "hh-1", "form", ActorId: "alice", Site: "north"));
            s.RecordHousehold(new("hh-jn-0", 1, "hh-1", "join", ActorId: "bob"));
            s.RecordHousehold(new("hh-pre-form", 1, "hh-pre", "form", ActorId: "dave", Site: "north"));
            var v1 = s.CommunityVisitSummary(new("ch-c2-hh", "north", "public", AsOfTick: 2));

            s.RecordHousehold(new("hh-lv-1", 3, "hh-1", "leave", ActorId: "bob"));
            s.RecordHousehold(new("hh-empty-form", 3, "hh-empty", "form", ActorId: "erin", Site: "north"));
            s.RecordHousehold(new("hh-pre-lv", 3, "hh-pre", "leave", ActorId: "dave"));
            s.RecordHousehold(new("hh-jn-1", 4, "hh-1", "join", ActorId: "bob"));
            s.RecordHousehold(new("hh-empty-lv", 4, "hh-empty", "leave", ActorId: "erin"));
            s.RecordHousehold(new("hh-pre-dis", 4, "hh-pre", "dissolve", ActorId: "erin"));
            s.RecordHousehold(new("hh-jn-2", 5, "hh-1", "join", ActorId: "carl"));
            s.RecordHousehold(new("hh-empty-dis", 5, "hh-empty", "dissolve", ActorId: "erin"));
            s.RecordHousehold(new("hh-lv-2", 6, "hh-1", "leave", ActorId: "carl"));

            var v2 = s.CommunityVisitSummary(new("ch-c2-hh", "north", "public", AsOfTick: 6, Cursor: v1.NextCursor));
            var d2 = v2.Summary.HouseholdDeltas.Single(d => d.HouseholdId == "hh-1");
            Require(d2.Action == "membership_changed" &&
                    d2.JoinedActors.Length == 0 && d2.LeftActors.Length == 0 && d2.MemberNetDelta == 0 &&
                    d2.EventIds.SequenceEqual(["hh-lv-1", "hh-jn-1", "hh-jn-2", "hh-lv-2"]),
                $"C2-P2: Cancelled household churn misreported delta={d2.MemberNetDelta} joined={string.Join(",", d2.JoinedActors)} left={string.Join(",", d2.LeftActors)}");
            var dEmpty = v2.Summary.HouseholdDeltas.Single(d => d.HouseholdId == "hh-empty");
            Require(dEmpty.Action == "dissolved" &&
                    dEmpty.JoinedActors.Length == 0 && dEmpty.LeftActors.Length == 0 && dEmpty.MemberNetDelta == 0,
                $"C2-P2: Empty-household dissolve leaked phantom member: joined={string.Join(",", dEmpty.JoinedActors)} left={string.Join(",", dEmpty.LeftActors)} delta={dEmpty.MemberNetDelta}");
            var dPre = v2.Summary.HouseholdDeltas.Single(d => d.HouseholdId == "hh-pre");
            Require(dPre.Action == "dissolved" &&
                    dPre.JoinedActors.Length == 0 && dPre.LeftActors.SequenceEqual(["dave"]) && dPre.MemberNetDelta == -1,
                $"C2-P2: Empty pre-window household dissolve leaked actor: joined={string.Join(",", dPre.JoinedActors)} left={string.Join(",", dPre.LeftActors)} delta={dPre.MemberNetDelta}");

            s.RecordHousehold(new("hh-lv-3", 7, "hh-1", "leave", ActorId: "bob"));
            s.RecordHousehold(new("hh-jn-3", 8, "hh-1", "join", ActorId: "carl"));

            var v2b = s.CommunityVisitSummary(new("ch-c2-hh", "north", "public", AsOfTick: 8, Cursor: v1.NextCursor));
            var d2b = v2b.Summary.HouseholdDeltas.Single(d => d.HouseholdId == "hh-1");
            var v3 = s.CommunityVisitSummary(new("ch-c2-hh", "north", "public", AsOfTick: 8, Cursor: v2.NextCursor));
            var d3 = v3.Summary.HouseholdDeltas.Single(d => d.HouseholdId == "hh-1");
            foreach (var d in new[] { d2b, d3 })
                Require(d.JoinedActors.SequenceEqual(["carl"]) && d.LeftActors.SequenceEqual(["bob"]) && d.MemberNetDelta == 0,
                    $"C2-P2: Asymmetric household net delta mismatch: joined={string.Join(",", d.JoinedActors)} left={string.Join(",", d.LeftActors)} delta={d.MemberNetDelta}");
        }
    }
}
