#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Opt-in community chronicle projections: history, explicit families, reconciled census, death-only memorials, access control, legacy upgrades, and tamper checks (#684).</summary>
internal static class CommunityChronicleContract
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

    private static HostManifest WorldManifest(string world = "chron-world", string? encoding = null, CompactionPolicy? compaction = null) =>
        new(
            1,
            world,
            ["actorIds", "witnesses", "significantEvents", "incidentReports", "ruleDefinitions", "opportunities", "actionOutcomes"],
            ["identity", "memory", "social", "chronicle", "retrieval"])
        {
            CheckpointEncoding = encoding,
            Compaction = compaction,
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            CoreProjectionsAndIsolation(Path.Combine(directory, $"core-{encoding ?? "plain"}.sim"), encoding);
        AccessAndVisibilityIsolation(Path.Combine(directory, "vis.sim"));
        LifecycleAndHouseholdIntegration(Path.Combine(directory, "lc.sim"));
        RetractionAndValidationEdgeCases(Path.Combine(directory, "retract.sim"));
        LegacyUpgradeCompactionAndTamper(directory);
        ChallengerRegressions(directory);
        Round2ChallengerRegressions(directory);
        Round3ChallengerRegressions(directory);
        Round4ChallengerRegressions(directory);
        LifecycleDepartureRevokesAccessAndBackdatedLifecycleRejected(directory);
        Console.WriteLine("PASS: #684 community chronicle projections, epistemic boundaries, lifecycle/census reconciliation, legacy upgrade, and tamper checks");
    }

    private static void CoreProjectionsAndIsolation(string slot, string? encoding)
    {
        var manifest = WorldManifest("vale", encoding);
        using (var s = EngineSession.Connect(manifest, slot))
        {
            // Two independent communities with colliding display names ("Bramble", "Greta").
            s.BindActor(new("bramble-n", "nv-bramble", "person", Capabilities: ["witness"]) { DisplayName = "Bramble" });
            s.BindActor(new("greta-n", "nv-greta", "person", Capabilities: ["witness"]) { DisplayName = "Greta" });
            s.BindActor(new("kid-n", "nv-kid", "person", Capabilities: ["witness"]) { DisplayName = "Moss" });
            s.BindActor(new("tutor-n", "nv-tutor", "person", Capabilities: ["witness"]) { DisplayName = "Rowan" });
            s.BindActor(new("elder-n", "nv-elder", "person", Capabilities: ["witness"]) { DisplayName = "Alder" });
            s.BindActor(new("bramble-s", "sv-bramble", "person", Capabilities: ["witness"]) { DisplayName = "Bramble" });
            s.BindActor(new("greta-s", "sv-greta", "person", Capabilities: ["witness"]) { DisplayName = "Greta" });
            s.BindActor(new("outsider", "outsider", "person", Capabilities: ["witness"]) { DisplayName = "Stranger" });

            // North Vale cohort and history.
            Require(s.RecordCommunityFact(new("nv-j-bramble", 1, "north-vale", "joinCommunity",
                ActorId: "nv-bramble", Stage: "adult", Occupation: "baker", Outcome: "seed")), "Seed Bramble.");
            // Idempotent duplicate returns false; altered payload throws InvalidOperationException without mutating state.
            Require(!s.RecordCommunityFact(new("nv-j-bramble", 1, "north-vale", "joinCommunity",
                ActorId: "nv-bramble", Stage: "adult", Occupation: "baker", Outcome: "seed")), "Duplicate should return false.");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("nv-j-bramble", 1, "north-vale", "joinCommunity",
                ActorId: "nv-bramble", Stage: "elder", Occupation: "baker", Outcome: "seed")));

            s.RecordCommunityFact(new("nv-j-greta", 1, "north-vale", "joinCommunity",
                ActorId: "nv-greta", Stage: "adult", Occupation: "smith", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-j-tutor", 1, "north-vale", "joinCommunity",
                ActorId: "nv-tutor", Stage: "adult", Occupation: "teacher", Outcome: "seed"));
            s.RecordCommunityFact(new("nv-j-elder", 1, "north-vale", "joinCommunity",
                ActorId: "nv-elder", Stage: "elder", Outcome: "seed"));

            // South Vale separate actors sharing names ("Bramble", "Greta").
            s.RecordCommunityFact(new("sv-j-bramble", 1, "south-vale", "joinCommunity",
                ActorId: "sv-bramble", Stage: "adult", Occupation: "miner", Outcome: "seed"));
            s.RecordCommunityFact(new("sv-j-greta", 1, "south-vale", "joinCommunity",
                ActorId: "sv-greta", Stage: "adult", Occupation: "herbalist", Outcome: "seed"));
            s.RecordCommunityFact(new("sv-birth-plan", 2, "south-vale", "accomplishment",
                ActorId: "sv-bramble", TargetId: "deep-shaft", Summary: "South deep shaft opened."));

            // Outsider is denied across all 4 views even for past ticks or world-filtered actor IDs.
            Reject<ArgumentException>(() => s.CommunityHistory(new("other-world", "north-vale", "world")), "does not match");
            Reject<ArgumentException>(() => s.CommunityHistory(new("vale", "north-vale", "world", ViewerId: "nv-bramble")), "cannot specify viewerId");
            Require(!s.CommunityHistory(new("vale", "north-vale", "authorized", "outsider")).Authorized, "Outsider history denied.");
            Require(s.CommunityFamilies(new("vale", "north-vale", "authorized", "outsider")).DeniedReason == "unauthorized_viewer", "Outsider families denied.");
            Require(!s.CommunityCensus(new("vale", "north-vale", "authorized", "outsider")).Authorized, "Outsider census denied.");
            Require(!s.CommunityMemorials(new("vale", "north-vale", "authorized", "outsider")).Authorized, "Outsider memorials denied.");

            // Birth, explicit bio/adoptive parentage, partnership begin/end, guardian reassignment preserving former carers.
            s.RecordCommunityFact(new("nv-b-kid", 5, "north-vale", "joinCommunity",
                ActorId: "nv-kid", Stage: "infant", Outcome: "birth"));
            s.RecordCommunityFact(new("nv-p-bio", 5, "north-vale", "parent",
                ActorId: "nv-kid", RelatedActorId: "nv-bramble", RelationKind: "biological"));
            s.RecordCommunityFact(new("nv-p-adopt", 6, "north-vale", "parent",
                ActorId: "nv-kid", RelatedActorId: "nv-greta", RelationKind: "adoptive"));
            s.RecordCommunityFact(new("nv-part-1", 6, "north-vale", "partner",
                ActorId: "nv-bramble", RelatedActorId: "nv-greta", Outcome: "begin"));
            s.RecordCommunityFact(new("nv-guard-1", 6, "north-vale", "guardian",
                ActorId: "nv-kid", RelatedActorId: "nv-tutor", Outcome: "assign"));
            s.RecordCommunityFact(new("nv-guard-2", 8, "north-vale", "guardian",
                ActorId: "nv-kid", RelatedActorId: "nv-elder", Outcome: "assign"));
            s.RecordCommunityFact(new("nv-part-end", 9, "north-vale", "partner",
                ActorId: "nv-bramble", RelatedActorId: "nv-greta", Outcome: "end"));

            // Plans must NOT count as completed construction.
            Reject<ArgumentException>(() => s.RecordCommunityFact(new("nv-mill-plan", 10, "north-vale", "constructionComplete",
                ActorId: "nv-bramble", TargetId: "windmill", Outcome: "plan")), "plan is not a completed structure");

            // Five events at tied tick 10 (including public construction, public accomplishment, and community events) for cursor paging.
            s.RecordCommunityFact(new("nv-t10-a", 10, "north-vale", "constructionComplete",
                ActorId: "nv-bramble", TargetId: "bakery-oven", Summary: "Built brick oven.", Outcome: "completed", EvidenceIds: ["doc-oven"]));
            s.RecordCommunityFact(new("nv-t10-b", 10, "north-vale", "accomplishment",
                ActorId: "nv-bramble", TargetId: "harvest-loaf", Summary: "Baked winter reserve.", Salience: 75, EvidenceIds: ["doc-loaf"]));
            s.RecordCommunityFact(new("nv-t10-c", 10, "north-vale", "setOccupation",
                ActorId: "nv-bramble", Occupation: "master-baker"));
            s.RecordCommunityFact(new("nv-t10-d", 10, "north-vale", "event",
                ActorId: "nv-greta", TargetId: "forge", Outcome: "repaired", Summary: "Repaired main forge."));
            s.RecordCommunityFact(new("nv-t10-e", 10, "north-vale", "event",
                TargetId: "gate", Outcome: "closed", Summary: "North gate secured."));

            // Departed vs deceased distinction + rejected post-departure/death updates.
            s.RecordCommunityFact(new("nv-leave-elder", 11, "north-vale", "leaveCommunity",
                ActorId: "nv-elder", Outcome: "dismissal"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("nv-bad-stage", 11, "north-vale", "setStage",
                ActorId: "nv-elder", Stage: "adult")));
            s.RecordCommunityFact(new("nv-death-bramble", 12, "north-vale", "death",
                ActorId: "nv-bramble", Outcome: "confirmed", Summary: "Fell in winter frost.", EvidenceIds: ["cert-bramble"]));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("nv-bad-occ", 12, "north-vale", "setOccupation",
                ActorId: "nv-bramble", Occupation: "ghost")));

            s.Save();
        }

        using (var s = EngineSession.Connect(manifest, slot))
        {
            byte[] beforeRead = s.ExportCheckpointBytes(out string shaBefore);

            // An active community member ("nv-greta") can inspect historical AsOfTick (even tick 3 before nv-kid birth).
            var histEarly = s.CommunityHistory(new("vale", "north-vale", "authorized", "nv-greta", AsOfTick: 3));
            Require(histEarly.Authorized && histEarly.TotalCount == 4 && histEarly.Items.All(i => i.Tick == 1),
                $"Expected 4 seed items at tick 3, got {histEarly.TotalCount}.");

            // Paging across tied tick 10 (5 items at tick 10) with Limit=2 gives exact union without skips or duplicates.
            var pagedIds = new System.Collections.Generic.List<string>();
            string? cursor = null;
            for (int guard = 0; guard < 10; guard++)
            {
                var page = s.CommunityHistory(new("vale", "north-vale", "authorized", "nv-greta",
                    SinceTick: 10, Limit: 2, Cursor: cursor));
                Require(page.Authorized && page.Items.Length <= 2, "Page limit exceeded.");
                pagedIds.AddRange(page.Items.Select(i => i.EventId));
                cursor = page.NextCursor;
                if (cursor == null) break;
            }
            string[] expectedSince10 = ["nv-t10-a", "nv-t10-b", "nv-t10-c", "nv-t10-d", "nv-t10-e", "nv-leave-elder", "nv-death-bramble"];
            Require(pagedIds.SequenceEqual(expectedSince10),
                $"Paged union mismatch: {string.Join(",", pagedIds)}");

            // Cross-community isolation: South Vale shows zero North Vale facts even though "Bramble" and "Greta" exist in both.
            var southHist = s.CommunityHistory(new("vale", "south-vale", "world"));
            Require(southHist.Items.All(i => i.EventId.StartsWith("sv-", StringComparison.Ordinal)), "South Vale leaked North Vale facts.");
            // Cursor scope check across communities fails cleanly.
            var p1 = s.CommunityHistory(new("vale", "north-vale", "world", Limit: 2));
            Require(p1.NextCursor != null, "Expected continuation cursor.");
            Reject<ArgumentException>(() => s.CommunityHistory(new("vale", "south-vale", "world", Cursor: p1.NextCursor)), "does not match");

            // Families: explicit biological & adoptive parents, unknown parents, partner endedTick, guardian history preserved.
            var fam = s.CommunityFamilies(new("vale", "north-vale", "authorized", "nv-greta"));
            var kid = fam.Members.Single(m => m.ActorId == "nv-kid");
            Require(!kid.HasUnknownParents && kid.Parents.Length == 2, "Kid should have 2 explicit parents.");
            Require(kid.Parents.Any(p => p.Kind == "parent" && p.RelatedActorId == "nv-bramble" && p.RelatedActorName == "Bramble"), "Missing bio parent.");
            Require(kid.Parents.Any(p => p.Kind == "adoptiveParent" && p.RelatedActorId == "nv-greta" && p.RelatedActorName == "Greta"), "Missing adoptive parent.");
            Require(kid.Guardians.Length == 2, "Both former and current guardians must be preserved.");
            Require(kid.Guardians.Any(g => g.RelatedActorId == "nv-tutor" && !g.Active && g.EndedTick == 8), "Former guardian should be closed at tick 8.");
            Require(kid.Guardians.Any(g => g.RelatedActorId == "nv-elder" && g.Active && g.EndedTick == null), "Current guardian active.");

            var brambleFam = fam.Members.Single(m => m.ActorId == "nv-bramble");
            Require(brambleFam.Status == "deceased" && brambleFam.HasUnknownParents, "Deceased generation preserved with HasUnknownParents=true.");
            Require(brambleFam.Partners.Single() is { RelatedActorId: "nv-greta", Active: false, SinceTick: 6, EndedTick: 9 }, "Partnership interval wrong.");

            // Census reconciliation: window [1..12], opening 4 (seed at tick 1 is not arrival), +1 birth, +0 arrivals, -1 death, -1 departure => closing 3 (greta, tutor, kid).
            var census = s.CommunityCensus(new("vale", "north-vale", "world", PeriodStart: 1, AsOfTick: 12));
            Require(census.Reconciled && census.Opening == 4 && census.Births == 1 && census.Arrivals == 0 &&
                census.Deaths == 1 && census.Departures == 1 && census.Closing == 3,
                $"Unexpected census numbers: O={census.Opening} B={census.Births} A={census.Arrivals} D={census.Deaths} Dep={census.Departures} C={census.Closing}");
            Require(census.ByStage.Single(b => b.Key == "adult").Count == 2 && census.ByStage.Single(b => b.Key == "infant").Count == 1, "Stage buckets wrong.");
            // Elder had no occupation before dismissal; closing actors greta(smith), tutor(teacher), kid(unknown).
            Require(census.ByOccupation.Single(b => b.Key == "unknown").Count == 1 &&
                census.ByOccupation.Single(b => b.Key == "smith").Count == 1 &&
                census.ByOccupation.Single(b => b.Key == "teacher").Count == 1, "Occupation buckets wrong.");

            // Memorials: confirmed death ONLY ("nv-bramble"), never dismissed "nv-elder".
            var mem = s.CommunityMemorials(new("vale", "north-vale", "authorized", "nv-greta"));
            Require(mem.TotalCount == 1 && mem.Memorials.Single().ActorId == "nv-bramble", "Dismissed actor must not appear in memorials.");
            var m = mem.Memorials.Single();
            Require(m.DisplayName == "Bramble" && m.LastStage == "adult" && m.LastRoles.SequenceEqual(["master-baker"]), "Memorial profile mismatch.");
            Require(m.PublicAccomplishments.Select(a => a.EventId).SequenceEqual(["nv-t10-a", "nv-t10-b"]), "Public accomplishments mismatch.");
            Require(m.Relatives.Any(r => r.Kind == "parent" && r.ActorId == "nv-kid") &&
                m.Relatives.Any(r => r.Kind == "partner" && r.RelatedActorId == "nv-greta"), "Relatives missing on memorial.");
            Require(m.EvidenceIds.SequenceEqual(["cert-bramble"]), "Death evidence mismatch.");

            byte[] afterRead = s.ExportCheckpointBytes(out string shaAfter);
            if (encoding != "br2")
            {
                Require(shaBefore == shaAfter && beforeRead.SequenceEqual(afterRead), "Read operations mutated state.");
            }
            else
            {
                var jBefore = SaveEdits.Text(beforeRead);
                var jAfter = SaveEdits.Text(afterRead);
                jBefore.Remove("epoch");
                jAfter.Remove("epoch");
                Require(jBefore.ToJsonString() == jAfter.ToJsonString(), "Read operations mutated br2 state.");
            }
        }
    }

    private static void AccessAndVisibilityIsolation(string slot)
    {
        var manifest = WorldManifest("epistemic");
        using var s = EngineSession.Connect(manifest, slot);
        s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]) { DisplayName = "Alice" });
        s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]) { DisplayName = "Bob" });
        s.BindActor(new("carol", "carol", "person", Capabilities: ["witness"]) { DisplayName = "Carol" });
        s.BindActor(new("hidden", "hidden", "person", Capabilities: ["witness"]) { DisplayName = "SecretChild" });
        s.BindActor(new("ghost", "ghost", "person", Capabilities: ["witness"]) { DisplayName = "SecretDead" });

        s.RecordCommunityFact(new("j-alice", 1, "east", "joinCommunity", ActorId: "alice", Stage: "adult", Outcome: "seed"));
        s.RecordCommunityFact(new("j-bob", 2, "east", "joinCommunity", ActorId: "bob", Stage: "adult", Outcome: "arrival"));
        s.RecordCommunityFact(new("s-wild", 2, "east", "setStage", ActorId: "alice", Stage: "adult"));

        // Private memory & deception IDs that must NEVER leak under public or non-witness authorized views.
        s.Observe(new("obs-secret", 3, "Alice found a hidden spring.", ["alice"]));
        s.RecordSocial(new("p-carol", 3, "carol", "personality") { Personality = new(20, 20, 20, 90) });
        s.RecordSocial(new("lie-carol", 3, "carol", "lie", Other: "bob", Subject: "well", Predicate: "state", Value: "poisoned"));

        // Witnessed-only community facts (alice witnessed, bob did not).
        s.RecordCommunityFact(new("j-hidden", 4, "east", "joinCommunity",
            ActorId: "hidden", Stage: "infant", Outcome: "birth", Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["obs-secret", "doc-w"]));
        s.RecordCommunityFact(new("p-hidden", 4, "east", "parent",
            ActorId: "hidden", RelatedActorId: "alice", Visibility: "witnessed", Witnesses: ["alice"]));
        s.RecordCommunityFact(new("j-ghost", 4, "east", "joinCommunity",
            ActorId: "ghost", Stage: "adult", Outcome: "arrival", Visibility: "witnessed", Witnesses: ["alice"]));
        s.RecordCommunityFact(new("d-ghost", 5, "east", "death",
            ActorId: "ghost", Outcome: "confirmed", Visibility: "witnessed", Witnesses: ["alice"], EvidenceIds: ["obs-secret", "cert-public"]));

        // Public fact citing mixed public doc + private observation + social deception IDs.
        s.RecordCommunityFact(new("acc-mixed", 6, "east", "accomplishment",
            ActorId: "alice", TargetId: "spring", Summary: "Mapped water source.", Visibility: "public",
            EvidenceIds: ["doc-survey", "obs-secret", "lie-carol"]));

        // Bob (joined at tick 2) CAN query historical AsOfTick=1, and sees tick 1 facts without seeing tick 4 witnessed facts.
        var bobEarly = s.CommunityHistory(new("epistemic", "east", "authorized", "bob", AsOfTick: 1));
        Require(bobEarly.Authorized && bobEarly.TotalCount == 1, "Member should inspect earlier historical snapshot.");
        var bobFam = s.CommunityFamilies(new("epistemic", "east", "authorized", "bob"));
        Require(bobFam.Members.All(m => m.ActorId != "hidden" && m.ActorId != "ghost"), "Witnessed-only actors leaked into Bob's Families view.");
        var bobCensus = s.CommunityCensus(new("epistemic", "east", "authorized", "bob"));
        Require(bobCensus.Closing == 2 && bobCensus.Births == 0 && bobCensus.Deaths == 0, "Witnessed births/deaths leaked into Bob's Census.");
        var bobMem = s.CommunityMemorials(new("epistemic", "east", "authorized", "bob"));
        Require(bobMem.TotalCount == 0, "Witnessed death leaked into Bob's Memorials.");

        // Public audience strips private memory and deception EvidenceIds while keeping host public receipts.
        var pubHist = s.CommunityHistory(new("epistemic", "east", "public"));
        var pubMixed = pubHist.Items.Single(i => i.EventId == "acc-mixed");
        Require(pubMixed.EvidenceIds.SequenceEqual(["doc-survey"]), $"Public EvidenceIds leaked protected IDs: {string.Join(",", pubMixed.EvidenceIds)}");
        Require(pubHist.Items.All(i => i.EventId is not ("j-hidden" or "p-hidden" or "d-ghost")), "Witnessed facts leaked to public.");

        // Witness ("alice") sees witnessed facts and obs-secret, still excluding carol's deception lie-carol (alice didn't witness/believe lie-carol as evidence).
        var aliceHist = s.CommunityHistory(new("epistemic", "east", "authorized", "alice"));
        Require(aliceHist.Items.Any(i => i.EventId == "j-hidden"), "Witness Alice missing witnessed entry.");
        var aliceMixed = aliceHist.Items.Single(i => i.EventId == "acc-mixed");
        Require(aliceMixed.EvidenceIds.SequenceEqual(["doc-survey", "obs-secret"]), $"Alice EvidenceIds wrong: {string.Join(",", aliceMixed.EvidenceIds)}");
        Require(s.CommunityMemorials(new("epistemic", "east", "authorized", "alice")).Memorials.Single().EvidenceIds.SequenceEqual(["cert-public", "obs-secret"]),
            "Witness Alice memorial evidence wrong.");

        // Explicit grant & immediate revocation: chronicler non-actor gets access, gets a cursor, then access is revoked.
        Require(!s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1")).Authorized, "Ungranted outsider should be denied.");
        s.RecordCommunityFact(new("acc-grant", 7, "east", "setAccess", ActorId: "chronicler-1", Authorized: true));
        var chronPage = s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1", Limit: 1));
        Require(chronPage.Authorized && chronPage.NextCursor != null, "Granted chronicler should page.");

        s.RecordCommunityFact(new("acc-revoke", 8, "east", "setAccess", ActorId: "chronicler-1", Authorized: false));
        Require(!s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1")).Authorized, "Revoked chronicler not denied.");
        Require(!s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1", AsOfTick: 7)).Authorized, "Backdated AsOfTick must be denied after revocation.");
        Require(!s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1", Limit: 1, Cursor: chronPage.NextCursor)).Authorized, "Reused cursor must be denied after revocation.");
        Require(!s.CommunityHistory(new("epistemic", "east", "authorized", "chronicler-1", AsOfTick: chronPage.AsOfTick, Limit: 1, Cursor: chronPage.NextCursor)).Authorized, "Pinned cursor must be denied after revocation.");
        Require(!s.CommunityHistory(new("epistemic", "east", "public", "chronicler-1")).Authorized, "Explicitly revoked viewer blocked on public scope too.");
    }

    private static void LifecycleAndHouseholdIntegration(string slot)
    {
        var manifest = WorldManifest("lc-world");
        using var s = EngineSession.Connect(manifest, slot);
        foreach (string id in new[] { "m1", "c1", "g1", "g2", "leaver" })
            s.BindActor(new(id, id, "person", Capabilities: ["witness"]) { DisplayName = id.ToUpperInvariant() });

        s.RecordLifecycle(new("lc-seed-m1", 0, "m1", "seed", Stage: "adult", HomeSite: "haven"));
        s.RecordLifecycle(new("lc-seed-g1", 0, "g1", "seed", Stage: "adult", HomeSite: "haven"));
        s.RecordLifecycle(new("lc-seed-g2", 0, "g2", "seed", Stage: "adult", HomeSite: "haven"));
        s.RecordLifecycle(new("lc-seed-lv", 0, "leaver", "seed", Stage: "adult", HomeSite: "haven"));
        s.RecordLifecycle(new("lc-birth-c1", 2, "c1", "birth", Stage: "infant", GuardianId: "g1", HomeSite: "haven", NeedsCare: true, CanWork: false));
        s.RecordLifecycle(new("lc-handoff-c1", 5, "c1", "handoffCare", GuardianId: "g2", HomeSite: "haven"));

        // Shared Household membership must NOT infer any parent/partner/guardian link.
        s.RecordHousehold(new("hh-1", 3, "hearth", "form", ActorId: "g1", Site: "haven"));
        s.RecordHousehold(new("hh-2", 4, "hearth", "join", ActorId: "m1"));
        s.RecordHousehold(new("hh-3", 6, "hearth", "leave", ActorId: "g1"));

        // Migrate and social exit must NEVER create memorials.
        s.RecordLifecycle(new("lc-mig-lv", 7, "leaver", "migrate", HomeSite: "haven", Reason: "moved-away"));

        // Lifecycle death creates a memorial; CommunityFact death for the same actor must reject symmetrically (and vice versa).
        s.RecordLifecycle(new("lc-death-g1", 8, "g1", "death", HomeSite: "haven", Reason: "old-age"));
        Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-dup-death", 9, "haven", "death", ActorId: "g1", Outcome: "confirmed")), "already recorded");

        // Record CommunityFact death for m1, then confirm Lifecycle death rejects symmetrically!
        s.RecordCommunityFact(new("cf-death-m1", 9, "haven", "death", ActorId: "m1", Outcome: "confirmed", Summary: "Died at workshop."));
        Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-dup-death-m1", 10, "m1", "death", HomeSite: "haven")), "community chronicle");

        // Household events appear in CommunityHistory, never in CommunityFamilies.
        var hist = s.CommunityHistory(new("lc-world", "haven", "world"));
        Require(hist.Items.Any(i => i.Source == "household" && i.Kind == "household.form"), "Household form missing from History.");
        Require(hist.Items.Any(i => i.Source == "lifecycle" && i.Kind == "lifecycle.handoffCare"), "Lifecycle handoff missing from History.");

        var fam = s.CommunityFamilies(new("lc-world", "haven", "world"));
        var m1Fam = fam.Members.Single(m => m.ActorId == "m1");
        Require(m1Fam.Parents.Length == 0 && m1Fam.Partners.Length == 0 && m1Fam.HasUnknownParents, "Household co-residence must never infer family links.");
        var c1Fam = fam.Members.Single(m => m.ActorId == "c1");
        Require(c1Fam.Guardians.Length == 2 &&
            c1Fam.Guardians.Any(g => g.RelatedActorId == "g1" && !g.Active && g.EndedTick == 5) &&
            c1Fam.Guardians.Any(g => g.RelatedActorId == "g2" && g.Active),
            "Lifecycle guardian handoff must preserve former carer with EndedTick=5.");

        var mem = s.CommunityMemorials(new("lc-world", "haven", "world"));
        Require(mem.Memorials.Select(m => m.ActorId).Order(StringComparer.Ordinal).SequenceEqual(["g1", "m1"]),
            $"Expected only g1 and m1 memorials (not migrated leaver), got {string.Join(",", mem.Memorials.Select(m => m.ActorId))}");
    }

    private static void RetractionAndValidationEdgeCases(string slot)
    {
        var manifest = WorldManifest("ret-world");
        using var s = EngineSession.Connect(manifest, slot);
        foreach (string id in new[] { "a", "b", "c", "g" })
            s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
        foreach (string id in new[] { "a", "b", "c", "g" })
            s.RecordCommunityFact(new("j-" + id, 1, "mill", "joinCommunity", ActorId: id, Outcome: "seed"));

        // Duplicate active parent rejected; cycle rejected; partner end retracted reopens partner cleanly.
        s.RecordCommunityFact(new("p-ab", 2, "mill", "parent", ActorId: "b", RelatedActorId: "a"));
        Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("p-ab-dup", 2, "mill", "parent", ActorId: "b", RelatedActorId: "a")), "already active");
        s.RecordCommunityFact(new("p-bc", 2, "mill", "parent", ActorId: "c", RelatedActorId: "b"));
        Reject<ArgumentException>(() => s.RecordCommunityFact(new("p-ca-cyc", 3, "mill", "parent", ActorId: "a", RelatedActorId: "c")), "cycle");

        s.RecordCommunityFact(new("part-begin", 3, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "begin"));
        s.RecordCommunityFact(new("part-end", 5, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "end"));
        s.RecordCommunityFact(new("ret-part-end", 6, "mill", "retract", RetractsEventId: "part-end"));
        // Because part-end was retracted and state rebuilt, partnership is active again and can end cleanly at tick 7.
        Require(s.RecordCommunityFact(new("part-end-2", 7, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "end")),
            "Retracting partner end must restore active state.");

        // Retractable accomplishment: visible at tick 8 (AsOfTick=8), hidden at tick 9 after retraction at tick 9.
        s.RecordCommunityFact(new("acc-1", 8, "mill", "accomplishment", ActorId: "a", TargetId: "dam", Summary: "Fixed dam."));
        s.RecordCommunityFact(new("ret-acc-1", 9, "mill", "retract", RetractsEventId: "acc-1"));
        Require(s.CommunityHistory(new("ret-world", "mill", "world", AsOfTick: 8)).Items.Any(i => i.EventId == "acc-1"), "Should appear before retract tick.");
        Require(s.CommunityHistory(new("ret-world", "mill", "world")).Items.All(i => i.EventId != "acc-1"), "Should be hidden at/after retract tick.");

        // Immutable facts cannot be retracted.
        Reject<ArgumentException>(() => s.RecordCommunityFact(new("bad-ret", 9, "mill", "retract", RetractsEventId: "j-a")), "cannot be retracted");

        // Same-tick setAccess order uses commit sequence rather than alphabetical EventId ("z-before" then "a-after").
        s.RecordCommunityFact(new("z-before", 10, "mill", "setAccess", ActorId: "ext", Authorized: true));
        s.RecordCommunityFact(new("a-after", 10, "mill", "setAccess", ActorId: "ext", Authorized: false));
        Require(!s.CommunityHistory(new("ret-world", "mill", "authorized", "ext")).Authorized, "Same-tick later revoke must win.");
    }

    private static void LegacyUpgradeCompactionAndTamper(string directory)
    {
        // 1. Legacy ResidentClock manifest without chronicle: zero chronicle in JSON, disabled errors cleanly.
        string upgradeSlot = Path.Combine(directory, "legacy-upgrade.sim");
        var legacyManifest = new HostManifest(1, "town-clock", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], ["identity", "behavior", "memory"]);
        using (var s = EngineSession.Connect(legacyManifest, upgradeSlot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]) { DisplayName = "Ada" });
            s.DefineNeed(new("rest", 100, 10));
            s.AddNeed(new("ada", "rest", 5));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("f1", 1, "c1", "joinCommunity", ActorId: "ada")), "Module 'chronicle' is disabled.");
            Reject<InvalidOperationException>(() => s.CommunityHistory(new("town-clock", "c1", "public")), "Module 'chronicle' is disabled.");
            Reject<InvalidOperationException>(() => s.CommunityFamilies(new("town-clock", "c1", "public")), "Module 'chronicle' is disabled.");
            Reject<InvalidOperationException>(() => s.CommunityCensus(new("town-clock", "c1", "public")), "Module 'chronicle' is disabled.");
            Reject<InvalidOperationException>(() => s.CommunityMemorials(new("town-clock", "c1", "public")), "Module 'chronicle' is disabled.");
            s.Save();
        }
        Require(SaveEdits.Read(upgradeSlot)["chronicle"] == null, "Legacy save must omit chronicle entirely.");

        // 2. Live upgrade via Configure (ResidentClock -> ResidentClock + chronicle) with RequiresCapabilities["communityChronicle"]=1.
        var upgradedManifest = new HostManifest(
            1,
            "town-clock",
            ["actorIds", "witnesses", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "memory", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(legacyManifest, upgradeSlot))
        {
            var plan = s.Configure(upgradedManifest);
            Require(plan.Ready && plan.Enabled.Contains("chronicle"), "Live upgrade Configure must enable chronicle.");
            s.Save();
        }
        // Zero-overhead guarantee: enabling chronicle without calling RecordCommunityFact omits chronicle.community.
        Require(SaveEdits.Read(upgradeSlot)["chronicle"]?["community"] == null, "Unused community chronicle must omit chronicle.community.");

        using (var s = EngineSession.Connect(upgradedManifest, upgradeSlot))
        {
            s.RecordCommunityFact(new("seed-ada", 5, "oak", "joinCommunity", ActorId: "ada", Stage: "adult", Occupation: "miller", Outcome: "seed"));
            s.RecordCommunityFact(new("death-ada", 10, "oak", "death", ActorId: "ada", Outcome: "confirmed", EvidenceIds: ["cert-ada"]));
            s.Save();
        }
        using (var s = EngineSession.Connect(upgradedManifest, upgradeSlot))
        {
            var mem = s.CommunityMemorials(new("town-clock", "oak", "public"));
            Require(mem.Memorials.Single() is { ActorId: "ada", DisplayName: "Ada", DeathTick: 10 }, "Upgraded checkpoint lost memorial.");
        }

        // 3. br2 compaction preserves CommunityChronicle cited EvidenceIds in PersonalMemory.
        string compactSlot = Path.Combine(directory, "compact-br2.sim");
        var compactManifest = WorldManifest("cmp", "br2", new CompactionPolicy(RetainObservations: 1));
        using (var s = EngineSession.Connect(compactManifest, compactSlot))
        {
            s.BindActor(new("w1", "w1", "person", Capabilities: ["witness"]));
            s.Observe(new("ev-cited", 1, "Cited flood mark.", ["w1"]));
            s.Observe(new("ev-old-1", 2, "Unrelated rain.", ["w1"]));
            s.Observe(new("ev-old-2", 3, "More rain.", ["w1"]));
            s.RecordCommunityFact(new("comm-flood", 4, "river", "event", ActorId: "w1", TargetId: "levee", Outcome: "breached",
                Summary: "Levee breached.", Visibility: "witnessed", EvidenceIds: ["ev-cited"]));
            s.RecordCommunityFact(new("comm-j", 4, "river", "joinCommunity", ActorId: "w1", Outcome: "seed"));
            s.Save();
        }
        using (var s = EngineSession.Connect(compactManifest, compactSlot))
        {
            var h = s.CommunityHistory(new("cmp", "river", "authorized", "w1"));
            Require(h.Items.Any(i => i.EventId == "comm-flood" && i.Basis == "witnessed" && i.EvidenceIds.SequenceEqual(["ev-cited"])),
                "Compaction dropped cited PersonalMemory evidence for community fact.");
        }

        // 4. Checkpoint tamper checks (SaveEdits recomputes section checksums so semantic checks catch corruption).
        string tamperSlot = Path.Combine(directory, "tamper.sim");
        var lcManifest = WorldManifest("tmp-w");
        using (var s = EngineSession.Connect(lcManifest, tamperSlot))
        {
            s.BindActor(new("u1", "u1", "person", Capabilities: ["witness"]));
            s.BindActor(new("u2", "u2", "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-1", 0, "u1", "seed", HomeSite: "grove"));
            s.RecordLifecycle(new("lc-2", 0, "u2", "seed", HomeSite: "grove"));
            s.RecordCommunityFact(new("cf-ok", 1, "grove", "event", ActorId: "u1", Summary: "Festival held."));
            s.Save();
        }

        // 4a. Unknown actor injected into chronicle.community.facts.
        SaveEdits.Refuse(lcManifest, tamperSlot, "Unknown actor", save =>
        {
            var facts = save["chronicle"]!["community"]!["facts"]!.AsArray();
            facts.Add(new JsonObject
            {
                ["eventId"] = "cf-ghost",
                ["tick"] = 2,
                ["communityId"] = "grove",
                ["kind"] = "event",
                ["actorId"] = "ghost-actor",
                ["summary"] = "Tampered",
                ["salience"] = 50,
                ["visibility"] = "public"
            });
        });

        // 4b. Dual death injected across lifecycle + community chronicle.
        SaveEdits.Refuse(lcManifest, tamperSlot, "Conflicting death record", save =>
        {
            save["lifecycle"]!["events"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "lc-death-u1",
                ["tick"] = 2,
                ["actorId"] = "u1",
                ["kind"] = "death",
                ["homeSite"] = "grove"
            });
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-death-u1",
                ["tick"] = 3,
                ["communityId"] = "grove",
                ["kind"] = "death",
                ["actorId"] = "u1",
                ["outcome"] = "confirmed"
            });
        });

        // 4c. Forged leaveCommunity for actor active in neither community chronicle nor lifecycle at that community.
        SaveEdits.Refuse(lcManifest, tamperSlot, "Invalid community departure", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-bad-leave",
                ["tick"] = 2,
                ["communityId"] = "other-site",
                ["kind"] = "leaveCommunity",
                ["actorId"] = "u2",
                ["outcome"] = "dismissal"
            });
        });

        // 4d. Byte-level truncation / corruption rejects with InvalidDataException.
        byte[] raw = File.ReadAllBytes(tamperSlot);
        raw[^1] ^= 0xFF;
        string corruptSlot = Path.Combine(directory, "corrupt.sim");
        File.WriteAllBytes(corruptSlot, raw);
        Reject<InvalidDataException>(() => EngineSession.Connect(lcManifest, corruptSlot));
    }

    private static void ChallengerRegressions(string directory)
    {
        // Blocker 1: Witnessed-only death must NOT close public partner/guardian links for unauthorized viewers.
        using (var s = EngineSession.Connect(WorldManifest("b1-w"), Path.Combine(directory, "b1.sim")))
        {
            foreach (string id in new[] { "alice", "bob", "spouse", "child" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]) { DisplayName = id });
            foreach (string id in new[] { "alice", "bob", "spouse", "child" })
                s.RecordCommunityFact(new("j-" + id, 1, "oak", "joinCommunity", ActorId: id, Stage: id == "child" ? "child" : "adult", Outcome: "seed"));
            s.RecordCommunityFact(new("part-pub", 2, "oak", "partner", ActorId: "spouse", RelatedActorId: "bob", Outcome: "begin"));
            s.RecordCommunityFact(new("guard-pub", 2, "oak", "guardian", ActorId: "child", RelatedActorId: "spouse", Outcome: "assign"));
            s.RecordCommunityFact(new("death-w", 5, "oak", "death", ActorId: "spouse", Outcome: "confirmed", Visibility: "witnessed", Witnesses: ["alice"]));

            var pubFam = s.CommunityFamilies(new("b1-w", "oak", "public"));
            var spousePub = pubFam.Members.Single(m => m.ActorId == "spouse");
            Require(spousePub.Status == "active", "Hidden death leaked into public member status.");
            Require(spousePub.Partners.Single() is { Active: true, EndedTick: null }, "Hidden death closed public partner link.");
            Require(spousePub.Dependents.Single() is { Active: true, EndedTick: null }, "Hidden death closed public guardian link.");

            var bobFam = s.CommunityFamilies(new("b1-w", "oak", "authorized", "bob"));
            Require(bobFam.Members.Single(m => m.ActorId == "spouse").Partners.Single().Active, "Hidden death closed partner link for non-witness Bob.");

            var aliceFam = s.CommunityFamilies(new("b1-w", "oak", "authorized", "alice"));
            var spouseAlice = aliceFam.Members.Single(m => m.ActorId == "spouse");
            Require(spouseAlice.Status == "deceased" &&
                    spouseAlice.Partners.Single() is { Active: false, EndedTick: 5 } &&
                    spouseAlice.Dependents.Single() is { Active: false, EndedTick: 5 },
                "Witness Alice should see death and closed links at tick 5.");
        }

        // Blocker 2: Parked memory/social, tell(entry), withdraw(private), and witnessed fact/entry IDs in public evidenceIds.
        string b2Slot = Path.Combine(directory, "b2.sim");
        var fullM = WorldManifest("b2-w");
        var parkedM = new HostManifest(1, "b2-w", ["actorIds"], ["identity", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(fullM, b2Slot))
        {
            s.BindActor(new("alice", "alice", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.BindActor(new("carol", "carol", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("j-alice", 1, "elm", "joinCommunity", ActorId: "alice", Outcome: "seed"));
            s.RecordCommunityFact(new("j-bob", 1, "elm", "joinCommunity", ActorId: "bob", Outcome: "seed"));
            s.RecordCommunityFact(new("j-carol", 1, "elm", "joinCommunity", ActorId: "carol", Outcome: "seed"));
            s.Observe(new("obs-1", 2, "Private sighting", ["alice"]));
            s.RecordSocial(new("saw-pub", 2, "alice", "see", Subject: "spring", Predicate: "state", Value: "clear"));
            s.RecordSocial(new("saw-priv", 2, "alice", "see", Subject: "vault", Predicate: "state", Value: "locked", Private: true));
            s.RecordChronicle(new("ce-sec", 2, "rumor", 40, "Secret chronicle note.", Visibility: "witnessed", Witnesses: ["alice"]));
            s.RecordSocial(new("tell-ce", 3, "alice", "tell", Other: "bob", Reference: "ce-sec"));
            s.RecordSocial(new("tell-priv", 3, "alice", "tell", Other: "bob", Reference: "saw-pub", Private: true));
            s.RecordSocial(new("wd-priv", 4, "alice", "withdraw", Reference: "saw-priv"));
            s.RecordCommunityFact(new("cf-priv", 4, "elm", "event", ActorId: "alice", TargetId: "vault", Outcome: "sealed", Visibility: "witnessed", Witnesses: ["alice"]));
            s.RecordCommunityFact(new("pub-mix", 5, "elm", "accomplishment", ActorId: "alice", TargetId: "well", Summary: "Secured water.", Visibility: "public",
                EvidenceIds: ["doc-open", "obs-1", "ce-sec", "tell-ce", "tell-priv", "wd-priv", "cf-priv"]));

            var pubBefore = s.CommunityHistory(new("b2-w", "elm", "public")).Items.Single(i => i.EventId == "pub-mix");
            Require(pubBefore.EvidenceIds.SequenceEqual(["doc-open"]), $"Active protected IDs leaked to public: {string.Join(",", pubBefore.EvidenceIds)}");
            var aliceBefore = s.CommunityHistory(new("b2-w", "elm", "authorized", "alice")).Items.Single(i => i.EventId == "pub-mix");
            Require(aliceBefore.EvidenceIds.Contains("obs-1", StringComparer.Ordinal) && aliceBefore.EvidenceIds.Contains("cf-priv", StringComparer.Ordinal),
                "Witness Alice should see witnessed evidence IDs while authorized.");
            s.Save();
        }
        using (var s = EngineSession.Connect(parkedM, b2Slot))
        {
            var pubParked = s.CommunityHistory(new("b2-w", "elm", "public")).Items.Single(i => i.EventId == "pub-mix");
            Require(pubParked.EvidenceIds.SequenceEqual(["doc-open"]), $"Parked protected IDs leaked to public: {string.Join(",", pubParked.EvidenceIds)}");
            var carolParked = s.CommunityHistory(new("b2-w", "elm", "authorized", "carol")).Items.Single(i => i.EventId == "pub-mix");
            Require(carolParked.EvidenceIds.SequenceEqual(["doc-open"]), $"Parked protected IDs leaked to non-witness Carol: {string.Join(",", carolParked.EvidenceIds)}");
        }

        // Blocker 3 + Secondary: Same-tick Lifecycle entry + CommunityFact death/leaveCommunity, and hidden fact not suppressing public lifecycle event.
        using (var s = EngineSession.Connect(WorldManifest("b3-w"), Path.Combine(directory, "b3.sim")))
        {
            foreach (string id in new[] { "alice", "same1", "same2", "same3", "col" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-seed-alice", 1, "alice", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-seed-s3", 1, "same3", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-mig-s2", 1, "same2", "seed", HomeSite: "elsewhere"));
            s.RecordLifecycle(new("lc-out-s2", 3, "same2", "migrate", HomeSite: "elsewhere"));

            // Tick 5: Lifecycle entry BEFORE same-tick CommunityFact death/departure.
            s.RecordLifecycle(new("lc-birth-s1", 5, "same1", "birth", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-death-s1", 5, "port", "death", ActorId: "same1", Outcome: "confirmed"));
            s.RecordLifecycle(new("lc-arr-s2", 5, "same2", "arrive", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-leave-s2", 5, "port", "leaveCommunity", ActorId: "same2", Outcome: "dismissal"));

            // Tick 6: CommunityFact entry BEFORE same-tick Lifecycle death.
            s.RecordLifecycle(new("lc-death-s3", 6, "same3", "death", HomeSite: "port"));

            // Hidden CommunityFact sharing ID with a public Lifecycle event must not suppress the public Lifecycle event.
            s.RecordCommunityFact(new("lc-col-id", 7, "port", "event", ActorId: "alice", Summary: "Secret aside", Visibility: "witnessed", Witnesses: ["alice"]));
            s.RecordLifecycle(new("lc-col-id", 7, "col", "arrive", HomeSite: "port"));

            var cen = s.CommunityCensus(new("b3-w", "port", "world", PeriodStart: 5, AsOfTick: 7));
            Require(cen.Reconciled && cen.Births == 1 && cen.Arrivals == 2 && cen.Deaths == 2 && cen.Departures == 1 && cen.Closing == 2,
                $"Same-tick census broken: O={cen.Opening} B={cen.Births} A={cen.Arrivals} D={cen.Deaths} Dep={cen.Departures} C={cen.Closing}");
            var mem = s.CommunityMemorials(new("b3-w", "port", "world"));
            Require(mem.Memorials.Select(m => m.ActorId).Order(StringComparer.Ordinal).SequenceEqual(["same1", "same3"]),
                $"Same-tick memorials broken: {string.Join(",", mem.Memorials.Select(m => m.ActorId))}");
            var famPub = s.CommunityFamilies(new("b3-w", "port", "public"));
            Require(famPub.Members.Any(m => m.ActorId == "col" && m.Status == "active"), "Hidden colliding fact suppressed public lifecycle actor.");
            Require(s.CommunityHistory(new("b3-w", "port", "public")).Items.Any(i => i.EventId == "lc-col-id" && i.Source == "lifecycle"),
                "Hidden colliding fact suppressed public lifecycle history event.");
        }

        // Blocker 4: Retractions breaking timeline invariants are rejected atomically.
        using (var s = EngineSession.Connect(WorldManifest("b4-w"), Path.Combine(directory, "b4.sim")))
        {
            foreach (string id in new[] { "a", "b", "c", "g" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            foreach (string id in new[] { "a", "b", "c", "g" })
                s.RecordCommunityFact(new("j-" + id, 1, "mill", "joinCommunity", ActorId: id, Outcome: "seed"));
            s.RecordCommunityFact(new("p-b1", 2, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "begin"));
            s.RecordCommunityFact(new("p-e1", 4, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "end"));
            s.RecordCommunityFact(new("p-b2", 6, "mill", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "begin"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("bad-ret-e1", 8, "mill", "retract", RetractsEventId: "p-e1")), "dependent relation events");
            Require(s.CommunityFamilies(new("b4-w", "mill", "world")).Members.Single(m => m.ActorId == "a").Partners.Count(p => p.Active) == 1,
                "Failed retract mutated active partners.");

            s.RecordCommunityFact(new("g-a1", 9, "mill", "guardian", ActorId: "c", RelatedActorId: "g", Outcome: "assign"));
            s.RecordCommunityFact(new("g-e1", 10, "mill", "guardian", ActorId: "c", RelatedActorId: "g", Outcome: "end"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("bad-ret-ga1", 11, "mill", "retract", RetractsEventId: "g-a1")), "dependent relation events");
        }

        // Blocker 5: Live parked-identity checks and reload cross-module tamper checks.
        string b5Slot = Path.Combine(directory, "b5.sim");
        var lcM = new HostManifest(1, "b5-w", ["actorIds", "witnesses"], ["identity", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        var chronOnlyM = new HostManifest(1, "b5-w", ["actorIds", "witnesses"], ["chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(lcM, b5Slot))
        {
            s.BindActor(new("u1", "u1", "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-seed", 0, "u1", "seed", HomeSite: "glen"));
            s.RecordLifecycle(new("lc-die", 2, "u1", "death", HomeSite: "glen"));
            s.Save();
        }
        using (var s = EngineSession.Connect(chronOnlyM, b5Slot))
        {
            Reject<ArgumentException>(() => s.RecordCommunityFact(new("cf-unk", 3, "glen", "event", ActorId: "stranger", Summary: "X")), "Unknown actor");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-dup-dead", 3, "glen", "death", ActorId: "u1", Outcome: "confirmed")), "already recorded");
        }

        SaveEdits.Refuse(lcM, b5Slot, "conflicts with prior lifecycle death", save =>
        {
            save["chronicle"] ??= new JsonObject { ["entries"] = new JsonArray() };
            save["chronicle"]!["community"] = new JsonObject
            {
                ["facts"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["eventId"] = "cf-post-death-occ",
                        ["tick"] = 4,
                        ["communityId"] = "glen",
                        ["kind"] = "setOccupation",
                        ["actorId"] = "u1",
                        ["occupation"] = "smith"
                    }
                }
            };
        });

        string b5IdSlot = Path.Combine(directory, "b5-id.sim");
        using (var s = EngineSession.Connect(lcM, b5IdSlot))
        {
            s.BindActor(new("u1", "u1", "person", Capabilities: ["witness"]));
            s.RecordCommunityFact(new("cf-j", 1, "glen", "joinCommunity", ActorId: "u1", Outcome: "seed"));
            s.Save();
        }
        SaveEdits.Refuse(lcM, b5IdSlot, "Missing identity state", save =>
        {
            save.Remove("identities");
        });

        string b5MemSlot = Path.Combine(directory, "b5-mem.sim");
        var memChronM = new HostManifest(1, "b5-mw", ["actorIds", "witnesses"], ["memory", "chronicle"]);
        using (var s = EngineSession.Connect(memChronM, b5MemSlot))
        {
            s.RegisterActor("w1");
            s.RecordCommunityFact(new("cf-w1", 1, "glen", "event", TargetId: "bell", Outcome: "rung", Visibility: "witnessed", Witnesses: ["w1"]));
            s.Save();
        }
        SaveEdits.Refuse(memChronM, b5MemSlot, "Unknown witness", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-w2",
                ["tick"] = 2,
                ["communityId"] = "glen",
                ["kind"] = "event",
                ["targetId"] = "bell",
                ["outcome"] = "rung",
                ["visibility"] = "witnessed",
                ["witnesses"] = new JsonArray("ghost-witness")
            });
        });
    }

    private static void Round2ChallengerRegressions(string directory)
    {
        // R2-B1: Valid same-tick CommunityFact before Lifecycle.death reloads cleanly; strictly post-death (> tick) is refused.
        string r2b1Slot = Path.Combine(directory, "r2b1.sim");
        var r2b1M = new HostManifest(1, "r2b1-w", ["actorIds"], ["identity", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(r2b1M, r2b1Slot))
        {
            s.BindActor(new("a", "a", "person") { DisplayName = "Ash" });
            s.RecordLifecycle(new("lc-s", 1, "a", "seed", HomeSite: "glen"));
            s.RecordCommunityFact(new("cf-occ", 5, "glen", "setOccupation", ActorId: "a", Occupation: "smith"));
            s.RecordLifecycle(new("lc-d", 5, "a", "death", HomeSite: "glen"));
            s.Save();
        }
        using (var s = EngineSession.Connect(r2b1M, r2b1Slot))
        {
            var mem = s.CommunityMemorials(new("r2b1-w", "glen", "world"));
            Require(mem.Memorials.Single() is { ActorId: "a", LastRoles: ["smith"] }, "Valid same-tick cf+lc.death failed reload.");
        }
        SaveEdits.Refuse(r2b1M, r2b1Slot, "conflicts with prior lifecycle death", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-occ-6",
                ["tick"] = 6,
                ["communityId"] = "glen",
                ["kind"] = "setOccupation",
                ["actorId"] = "a",
                ["occupation"] = "elder"
            });
        });

        // R2-B2: Same-tick migrate -> arrive -> cf.death / cf.leaveCommunity keeps dead actor deceased and departed actor departed.
        using (var s = EngineSession.Connect(WorldManifest("r2b2-w"), Path.Combine(directory, "r2b2.sim")))
        {
            foreach (string id in new[] { "x", "y", "keeper" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-sx", 1, "x", "seed", HomeSite: "elsewhere"));
            s.RecordLifecycle(new("lc-sy", 1, "y", "seed", HomeSite: "elsewhere"));
            s.RecordLifecycle(new("lc-sk", 1, "keeper", "seed", HomeSite: "port"));

            s.RecordLifecycle(new("lc-mx", 5, "x", "migrate", HomeSite: "elsewhere"));
            s.RecordLifecycle(new("lc-ax", 5, "x", "arrive", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-dx", 5, "port", "death", ActorId: "x", Outcome: "confirmed"));

            s.RecordLifecycle(new("lc-my", 5, "y", "migrate", HomeSite: "elsewhere"));
            s.RecordLifecycle(new("lc-ay", 5, "y", "arrive", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-ly", 5, "port", "leaveCommunity", ActorId: "y", Outcome: "dismissal"));

            var mem = s.CommunityMemorials(new("r2b2-w", "port", "world"));
            Require(mem.Memorials.Select(m => m.ActorId).SequenceEqual(["x"]), "Same-tick migrate->arrive->cf.death lost memorial.");
            var fam = s.CommunityFamilies(new("r2b2-w", "port", "world"));
            Require(fam.Members.Single(m => m.ActorId == "x").Status == "deceased", "Dead actor status overwritten by same-tick arrive.");
            Require(fam.Members.Single(m => m.ActorId == "y").Status == "departed", "Departed actor status overwritten by same-tick arrive.");
            var cen = s.CommunityCensus(new("r2b2-w", "port", "world", PeriodStart: 5, AsOfTick: 5));
            Require(cen.Reconciled && cen.Opening == 1 && cen.Arrivals == 2 && cen.Deaths == 1 && cen.Departures == 1 && cen.Closing == 1,
                $"Same-tick post-migrate census wrong: O={cen.Opening} A={cen.Arrivals} D={cen.Deaths} Dep={cen.Departures} C={cen.Closing}");
        }

        // R2-B3: Post-CommunityFact(death) Lifecycle transitions rejected live & rejected on tampered reload.
        string r2b3Slot = Path.Combine(directory, "r2b3.sim");
        using (var s = EngineSession.Connect(r2b1M, r2b3Slot))
        {
            s.BindActor(new("u1", "u1", "person"));
            s.BindActor(new("g1", "g1", "person"));
            s.RecordLifecycle(new("lc-u1", 1, "u1", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-g1", 1, "g1", "seed", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-du1", 3, "port", "death", ActorId: "u1", Outcome: "confirmed"));

            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-m", 4, "u1", "migrate", HomeSite: "port")), "community chronicle");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-st", 4, "u1", "stage", Stage: "elder", HomeSite: "port")), "community chronicle");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-gr", 4, "g1", "stage", Stage: "child", GuardianId: "u1", NeedsCare: true, CanWork: false)), "community chronicle");
            s.Save();
        }
        SaveEdits.Refuse(r2b1M, r2b3Slot, "conflicts with prior community chronicle death", save =>
        {
            save["lifecycle"]!["events"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "lc-tamper-post-cf-death",
                ["tick"] = 4,
                ["actorId"] = "u1",
                ["kind"] = "migrate",
                ["homeSite"] = "port"
            });
        });

        // R2-B4: Parked Social fabricated courier origin reference redacted cleanly.
        string r2b4Slot = Path.Combine(directory, "r2b4.sim");
        var r2b4Full = new HostManifest(1, "r2b4-w", ["actorIds", "witnesses"], ["identity", "social", "network", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        var r2b4Parked = new HostManifest(1, "r2b4-w", ["actorIds"], ["identity", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(r2b4Full, r2b4Slot))
        {
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.BindActor(new("bo", "bo", "person", Capabilities: ["witness"]));
            s.DefineSettlement(new("s-n", 0, "north"));
            s.DefineSettlement(new("s-s", 0, "south"));
            s.DefineRoute(new("r-1", 0, "road", "north", "south", 2, 2));
            s.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
            s.SendDelayedMessage(new("l1", 1, "ada", "bo", "north", "south", RouteId: "road", Subject: "mill", Predicate: "state", Value: "burned", IsFalseClaim: true));
            Require(s.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 1, "Courier message failed delivery.");
            s.RecordCommunityFact(new("j-ada", 4, "glen", "joinCommunity", ActorId: "ada", Outcome: "seed"));
            s.RecordCommunityFact(new("j-bo", 4, "glen", "joinCommunity", ActorId: "bo", Outcome: "seed"));
            s.RecordCommunityFact(new("pub-courier", 4, "glen", "event", ActorId: "ada", TargetId: "mill", Outcome: "reported",
                EvidenceIds: ["doc-ok", "netmsg/l1"]));

            var activeItem = s.CommunityHistory(new("r2b4-w", "glen", "public")).Items.Single(i => i.EventId == "pub-courier");
            Require(activeItem.EvidenceIds.SequenceEqual(["doc-ok"]), $"Active courier origin leaked: {string.Join(",", activeItem.EvidenceIds)}");
            s.Save();
        }
        using (var s = EngineSession.Connect(r2b4Parked, r2b4Slot))
        {
            var parkedPub = s.CommunityHistory(new("r2b4-w", "glen", "public")).Items.Single(i => i.EventId == "pub-courier");
            Require(parkedPub.EvidenceIds.SequenceEqual(["doc-ok"]), $"Parked courier origin leaked to public: {string.Join(",", parkedPub.EvidenceIds)}");
            var parkedAda = s.CommunityHistory(new("r2b4-w", "glen", "authorized", "ada")).Items.Single(i => i.EventId == "pub-courier");
            Require(parkedAda.EvidenceIds.SequenceEqual(["doc-ok"]), $"Parked courier origin leaked to unauthorized Ada: {string.Join(",", parkedAda.EvidenceIds)}");
        }
    }

    private static void Round3ChallengerRegressions(string directory)
    {
        var manifest = WorldManifest("r3-w");

        // R3-B1: Reject post-migrate/post-move community entry/updates/death until returning via lifecycle; keep valid return and isolate across communities.
        string r3b1Slot = Path.Combine(directory, "r3b1.sim");
        using (var s = EngineSession.Connect(manifest, r3b1Slot))
        {
            foreach (string id in new[] { "a", "b", "c", "d" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-sa", 1, "a", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-sb", 1, "b", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-sc", 1, "c", "seed", HomeSite: "port"));
            s.RecordLifecycle(new("lc-sd", 1, "d", "seed", HomeSite: "port"));

            s.RecordLifecycle(new("lc-ma", 5, "a", "migrate", HomeSite: "port"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-da", 5, "port", "death", ActorId: "a", Outcome: "confirmed")), "migrated");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-ja", 5, "port", "joinCommunity", ActorId: "a", Outcome: "arrival")), "migrated");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-oa", 5, "port", "setOccupation", ActorId: "a", Occupation: "smith")), "departed");

            s.RecordLifecycle(new("lc-mb1", 5, "b", "migrate", HomeSite: "port"));
            s.RecordLifecycle(new("lc-ab", 5, "b", "arrive", HomeSite: "port"));
            s.RecordLifecycle(new("lc-mb2", 5, "b", "migrate", HomeSite: "port"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-db", 5, "port", "death", ActorId: "b", Outcome: "confirmed")), "migrated");

            s.RecordLifecycle(new("lc-sc-move", 5, "c", "stage", Stage: "elder", HomeSite: "elsewhere"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-dc", 5, "port", "death", ActorId: "c", Outcome: "confirmed")), "migrated");
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-oc", 5, "port", "setOccupation", ActorId: "c", Occupation: "smith")), "departed");

            s.RecordLifecycle(new("lc-md", 5, "d", "migrate", HomeSite: "port"));
            s.RecordLifecycle(new("lc-ad", 5, "d", "arrive", Stage: "traveler", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-sd-post", 5, "port", "setStage", ActorId: "d", Stage: "settled"));
            s.RecordCommunityFact(new("cf-dd", 5, "port", "death", ActorId: "d", Outcome: "confirmed", Summary: "Died after return."));

            var mem = s.CommunityMemorials(new("r3-w", "port", "world"));
            Require(mem.Memorials.Select(m => m.ActorId).SequenceEqual(["d"]), "Valid post-return death must keep memorial.");
            Require(mem.Memorials.Single().LastStage == "settled", $"Post-return stage lost to arrive layer: {mem.Memorials.Single().LastStage}");
            var fam = s.CommunityFamilies(new("r3-w", "port", "world"));
            Require(fam.Members.Single(m => m.ActorId == "d").Status == "deceased", "Valid post-return death must keep deceased status.");
            var cen = s.CommunityCensus(new("r3-w", "port", "world", PeriodStart: 5, AsOfTick: 5));
            Require(cen.Reconciled && cen.Opening == 4 && cen.Arrivals == 2 && cen.Deaths == 1 && cen.Departures == 5 && cen.Closing == 0,
                $"Unexpected R3-B1 census: O={cen.Opening} A={cen.Arrivals} D={cen.Deaths} Dep={cen.Departures} C={cen.Closing}");
            s.Save();
        }
        using (var s = EngineSession.Connect(manifest, r3b1Slot))
        {
            Require(s.CommunityMemorials(new("r3-w", "port", "world")).TotalCount == 1, "R3-B1 reload lost memorial.");
        }

        // Tampered save injecting post-migrate cf.death without arrive is refused on reload.
        string r3b1Tamper = Path.Combine(directory, "r3b1-tamper.sim");
        using (var s = EngineSession.Connect(manifest, r3b1Tamper))
        {
            s.BindActor(new("d", "d", "person"));
            s.RecordLifecycle(new("lc-sd", 1, "d", "seed", HomeSite: "port"));
            s.RecordCommunityFact(new("cf-init", 1, "port", "event", TargetId: "dock", Outcome: "opened"));
            s.Save();
        }
        SaveEdits.Refuse(manifest, r3b1Tamper, "conflicts with lifecycle departure or migration", save =>
        {
            save["lifecycle"]!["events"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "lc-md",
                ["tick"] = 5,
                ["actorId"] = "d",
                ["kind"] = "migrate",
                ["homeSite"] = "port"
            });
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-dd",
                ["tick"] = 5,
                ["communityId"] = "port",
                ["kind"] = "death",
                ["actorId"] = "d",
                ["outcome"] = "confirmed"
            });
        });

        // Cross-community layer isolation: unrelated actor traffic in "elsewhere" at tick 5 cannot change "port" results.
        string ComparePortSnapshot(bool withUnrelatedElse)
        {
            string slot = Path.Combine(directory, withUnrelatedElse ? "r3iso-with.sim" : "r3iso-without.sim");
            using var s = EngineSession.Connect(manifest, slot);
            s.BindActor(new("p", "p", "person"));
            s.RecordLifecycle(new("lc-sp", 1, "p", "seed", HomeSite: "port"));
            if (withUnrelatedElse)
            {
                s.BindActor(new("z", "z", "person"));
                s.RecordLifecycle(new("lc-sz", 1, "z", "seed", HomeSite: "elsewhere"));
                s.RecordLifecycle(new("lc-mz", 5, "z", "migrate", HomeSite: "elsewhere"));
                s.RecordLifecycle(new("lc-az", 5, "z", "arrive", HomeSite: "elsewhere"));
            }
            s.RecordCommunityFact(new("cf-jp", 5, "port", "setOccupation", ActorId: "p", Occupation: "smith"));
            s.RecordLifecycle(new("lc-mp", 5, "p", "migrate", HomeSite: "port"));
            var fam = s.CommunityFamilies(new("r3-w", "port", "world")).Members.Single();
            var cen = s.CommunityCensus(new("r3-w", "port", "world", PeriodStart: 5, AsOfTick: 5));
            var hist = s.CommunityHistory(new("r3-w", "port", "world")).Items.Select(i => i.EventId);
            var mem = s.CommunityMemorials(new("r3-w", "port", "world")).TotalCount;
            return $"{fam.Status}:{cen.Opening}:{cen.Arrivals}:{cen.Deaths}:{cen.Departures}:{cen.Closing}:{cen.Reconciled}:{mem}:{string.Join(",", hist)}";
        }
        Require(ComparePortSnapshot(false) == ComparePortSnapshot(true), "Unrelated community altered port timeline layer.");

        // R3-B2: Partner/guardian end after Lifecycle.death reloads cleanly; post-death begin/assign still refused.
        string r3b2Slot = Path.Combine(directory, "r3b2.sim");
        using (var s = EngineSession.Connect(manifest, r3b2Slot))
        {
            foreach (string id in new[] { "a", "b", "ch" })
            {
                s.BindActor(new(id, id, "person"));
                s.RecordLifecycle(new("lc-s-" + id, 1, id, "seed", Stage: id == "ch" ? "child" : "adult", HomeSite: "port"));
                s.RecordCommunityFact(new("cf-j-" + id, 1, "port", "joinCommunity", ActorId: id, Outcome: "seed"));
            }
            s.RecordCommunityFact(new("part-beg", 2, "port", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "begin"));
            s.RecordCommunityFact(new("guard-asg", 2, "port", "guardian", ActorId: "ch", RelatedActorId: "a", Outcome: "assign"));
            s.RecordLifecycle(new("lc-death-a", 5, "a", "death", HomeSite: "port"));
            s.RecordCommunityFact(new("part-end", 6, "port", "partner", ActorId: "a", RelatedActorId: "b", Outcome: "end"));
            s.RecordCommunityFact(new("guard-end", 6, "port", "guardian", ActorId: "ch", RelatedActorId: "a", Outcome: "end"));
            s.Save();
        }
        using (var s = EngineSession.Connect(manifest, r3b2Slot))
        {
            var fam = s.CommunityFamilies(new("r3-w", "port", "world"));
            Require(fam.Members.Single(m => m.ActorId == "a").Partners.Single() is { Active: false, EndedTick: 5 },
                "Post-death partner end reload wrong.");
            Require(fam.Members.Single(m => m.ActorId == "ch").Guardians.Single() is { Active: false, EndedTick: 5 },
                "Post-death guardian end reload wrong.");
        }
        SaveEdits.Refuse(manifest, r3b2Slot, "conflicts with prior lifecycle death", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "part-bad-begin",
                ["tick"] = 7,
                ["communityId"] = "port",
                ["kind"] = "partner",
                ["actorId"] = "a",
                ["relatedActorId"] = "b",
                ["outcome"] = "begin"
            });
        });

        // R3-B3: Same-tick cf.leaveCommunity before lc.migrate / lc.death / lc.stage(other) reloads cleanly; tick-3 migrated cf.leave@5 still refused.
        string r3b3Slot = Path.Combine(directory, "r3b3.sim");
        using (var s = EngineSession.Connect(manifest, r3b3Slot))
        {
            foreach (string id in new[] { "u1", "u2", "u3", "u4" })
            {
                s.BindActor(new(id, id, "person"));
                s.RecordLifecycle(new("lc-s-" + id, 1, id, "seed", HomeSite: "port"));
            }
            s.RecordLifecycle(new("lc-m-u4", 3, "u4", "migrate", HomeSite: "port"));

            s.RecordCommunityFact(new("cf-l-u1", 5, "port", "leaveCommunity", ActorId: "u1", Outcome: "dismissal"));
            s.RecordLifecycle(new("lc-m-u1", 5, "u1", "migrate", HomeSite: "port"));

            s.RecordCommunityFact(new("cf-l-u2", 5, "port", "leaveCommunity", ActorId: "u2", Outcome: "dismissal"));
            s.RecordLifecycle(new("lc-d-u2", 5, "u2", "death", HomeSite: "port"));

            s.RecordCommunityFact(new("cf-l-u3", 5, "port", "leaveCommunity", ActorId: "u3", Outcome: "dismissal"));
            s.RecordLifecycle(new("lc-st-u3", 5, "u3", "stage", Stage: "elder", HomeSite: "other"));
            s.Save();
        }
        using (var s = EngineSession.Connect(manifest, r3b3Slot))
        {
            var fam = s.CommunityFamilies(new("r3-w", "port", "world"));
            Require(fam.Members.Single(m => m.ActorId == "u1").Status == "departed", "u1 must remain departed.");
            Require(fam.Members.Single(m => m.ActorId == "u2").Status == "departed", "u2 must remain departed.");
            Require(fam.Members.Single(m => m.ActorId == "u3").Status == "departed", "u3 must remain departed.");
            Require(s.CommunityMemorials(new("r3-w", "port", "world")).TotalCount == 0, "u2 departed before lc.death; no port memorial expected.");
            var cen = s.CommunityCensus(new("r3-w", "port", "world", PeriodStart: 5, AsOfTick: 5));
            Require(cen.Reconciled && cen.Opening == 3 && cen.Deaths == 0 && cen.Departures == 3 && cen.Closing == 0,
                $"Unexpected R3-B3 census: O={cen.Opening} D={cen.Deaths} Dep={cen.Departures} C={cen.Closing}");
        }
        SaveEdits.Refuse(manifest, r3b3Slot, "Invalid community departure", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-tamper-u4",
                ["tick"] = 5,
                ["communityId"] = "port",
                ["kind"] = "leaveCommunity",
                ["actorId"] = "u4",
                ["outcome"] = "dismissal"
            });
        });

        // Minor note 3: Removing "memory" section from checkpoint when identity is disabled still enforces witness validation.
        string memOnlySlot = Path.Combine(directory, "r3memonly.sim");
        var memOnlyM = new HostManifest(1, "r3m-w", ["actorIds", "witnesses"], ["memory", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        using (var s = EngineSession.Connect(memOnlyM, memOnlySlot))
        {
            s.RegisterActor("w1");
            s.Observe(new("obs-r3", 1, "Witnessed grain delivery.", ["w1"]));
            s.RecordCommunityFact(new("cf-r3-pub", 2, "mill", "event", TargetId: "granary", Outcome: "stocked",
                Visibility: "witnessed", Witnesses: ["w1"]));
            s.Save();
        }
        SaveEdits.Refuse(memOnlyM, memOnlySlot, "Unknown witness", save => save.Remove("memory"));
    }

    private static void Round4ChallengerRegressions(string directory)
    {
        var manifest = WorldManifest("r4-w");
        string slot = Path.Combine(directory, "r4b1.sim");
        static void CheckViews(EngineSession sess, string phase)
        {
            var fam = sess.CommunityFamilies(new("r4-w", "port", "world"));
            var mc = fam.Members.Single(m => m.ActorId == "c");
            Require(mc.Guardians.Length == 2 && mc.Guardians.All(g => !g.Active && g.EndedTick == 5),
                $"{phase}: c guardians inverted/still active.");
            var mc2 = fam.Members.Single(m => m.ActorId == "c2");
            Require(mc2.Guardians.Single(g => g.RelatedActorId == "g2") is { Active: false, EndedTick: 5 } &&
                    mc2.Guardians.Single(g => g.RelatedActorId == "g1") is { Active: true, EndedTick: null },
                $"{phase}: c2 active guardian inverted.");
            var mpa = fam.Members.Single(m => m.ActorId == "pa");
            Require(mpa.Partners.Single() is { RelatedActorId: "pb", Active: false, EndedTick: 5 },
                $"{phase}: reversed-arg same-tick partner link remained active.");
        }

        using (var s = EngineSession.Connect(manifest, slot))
        {
            foreach (string id in new[] { "c", "c2", "g1", "g2", "pa", "pb" })
            {
                s.BindActor(new(id, id, "person"));
                s.RecordLifecycle(new("lc-s-" + id, 1, id, "seed",
                    Stage: id.StartsWith("c", StringComparison.Ordinal) ? "child" : "adult", HomeSite: "port"));
            }

            // Guardians/partners migrating & returning on tick 5 must NOT reorder same-tick cf.guardian/cf.partner commit sequence.
            s.RecordLifecycle(new("lc-m-g2", 5, "g2", "migrate", HomeSite: "port"));
            s.RecordLifecycle(new("lc-a-g2", 5, "g2", "arrive", HomeSite: "port"));

            s.RecordCommunityFact(new("cg-g2", 5, "port", "guardian", ActorId: "c", RelatedActorId: "g2", Outcome: "assign"));
            s.RecordCommunityFact(new("cg-g1", 5, "port", "guardian", ActorId: "c", RelatedActorId: "g1", Outcome: "assign"));
            s.RecordCommunityFact(new("cg-g1-end", 5, "port", "guardian", ActorId: "c", RelatedActorId: "g1", Outcome: "end"));

            s.RecordCommunityFact(new("cg2-g2", 5, "port", "guardian", ActorId: "c2", RelatedActorId: "g2", Outcome: "assign"));
            s.RecordCommunityFact(new("cg2-g1", 5, "port", "guardian", ActorId: "c2", RelatedActorId: "g1", Outcome: "assign"));

            // Reversed-argument same-tick partner end after one partner migrated/arrived on the same tick.
            s.RecordLifecycle(new("lc-m-pa", 5, "pa", "migrate", HomeSite: "port"));
            s.RecordLifecycle(new("lc-a-pa", 5, "pa", "arrive", HomeSite: "port"));
            s.RecordCommunityFact(new("p-beg", 5, "port", "partner", ActorId: "pa", RelatedActorId: "pb", Outcome: "begin"));
            s.RecordCommunityFact(new("p-end", 5, "port", "partner", ActorId: "pb", RelatedActorId: "pa", Outcome: "end"));

            CheckViews(s, "live");
            s.Save();
        }
        using (var s = EngineSession.Connect(manifest, slot))
        {
            CheckViews(s, "reopened");
        }
    }

    private static void LifecycleDepartureRevokesAccessAndBackdatedLifecycleRejected(string directory)
    {
        var manifest = WorldManifest("codex-p1-w");

        // P1-1: joinCommunity followed by lifecycle migrate / relocation / death must immediately revoke implicit member access,
        // including backdated queries and reused cursors.
        using (var s = EngineSession.Connect(manifest, Path.Combine(directory, "p1-access.sim")))
        {
            foreach (string id in new[] { "a", "a2", "b", "b2", "c", "watcher" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));

            s.RecordLifecycle(new("lc-sa", 1, "a", "seed", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-sa2", 1, "a2", "seed")); // HomeSite intentionally null
            s.RecordLifecycle(new("lc-sb", 1, "b", "seed", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-sb2", 1, "b2", "seed", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-sc", 1, "c", "seed"));
            s.RecordLifecycle(new("lc-sw", 1, "watcher", "seed", HomeSite: "oak"));

            s.RecordCommunityFact(new("cf-ja", 1, "oak", "joinCommunity", ActorId: "a", Outcome: "seed"));
            s.RecordCommunityFact(new("cf-ja2", 1, "oak", "joinCommunity", ActorId: "a2", Outcome: "seed"));
            s.RecordCommunityFact(new("cf-jb", 1, "oak", "joinCommunity", ActorId: "b", Outcome: "seed"));
            s.RecordCommunityFact(new("cf-jc", 1, "oak", "joinCommunity", ActorId: "c", Outcome: "seed"));
            s.RecordCommunityFact(new("cf-jw", 1, "oak", "joinCommunity", ActorId: "watcher", Outcome: "seed"));
            s.RecordCommunityFact(new("cf-jb2", 2, "oak", "joinCommunity", ActorId: "b2", Outcome: "arrival"));

            s.RecordCommunityFact(new("cf-sec", 2, "oak", "event", ActorId: "watcher", TargetId: "well", Outcome: "cracked",
                Visibility: "witnessed", Witnesses: ["a", "a2", "b", "b2", "c", "watcher"]));

            var aCursor = s.CommunityHistory(new("codex-p1-w", "oak", "authorized", "a", Limit: 1)).NextCursor;
            var a2Cursor = s.CommunityHistory(new("codex-p1-w", "oak", "authorized", "a2", Limit: 1)).NextCursor;
            Require(aCursor != null && a2Cursor != null, "Expected cursors while active members.");

            // Migrate both "a" (with HomeSite) and "a2" (seeded without HomeSite) at tick 5.
            s.RecordLifecycle(new("lc-ma", 5, "a", "migrate", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-ma2", 5, "a2", "migrate"));

            foreach (string dep in new[] { "a", "a2" })
            {
                string? cur = dep == "a" ? aCursor : a2Cursor;
                Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", dep)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' retained authorized history access.");
                Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", dep, AsOfTick: 2)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' retained backdated history access.");
                Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", dep, Limit: 1, Cursor: cur)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' reused cursor after departure.");
                Require(s.CommunityFamilies(new("codex-p1-w", "oak", "authorized", dep)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' retained Families access.");
                Require(s.CommunityCensus(new("codex-p1-w", "oak", "authorized", dep)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' retained Census access.");
                Require(s.CommunityMemorials(new("codex-p1-w", "oak", "authorized", dep)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Migrated actor '{dep}' retained Memorials access.");
            }

            // Relocation via stage to "elm" immediately revokes implicit access in "oak" (both from oak and when PrevSite==NextSite==elm).
            s.RecordLifecycle(new("lc-mvb", 5, "b", "stage", Stage: "elder", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-mvb2", 5, "b2", "stage", Stage: "elder", HomeSite: "elm"));
            foreach (string rel in new[] { "b", "b2" })
            {
                Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", rel)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Relocated actor '{rel}' retained access.");
                Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", rel, AsOfTick: 2)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                    $"Relocated actor '{rel}' retained backdated access.");
            }

            // Lifecycle death immediately revokes implicit access in "oak" and leaves memorial for "c".
            s.RecordLifecycle(new("lc-dc", 5, "c", "death"));
            Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", "c")) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                "Deceased actor retained access.");
            Require(s.CommunityHistory(new("codex-p1-w", "oak", "authorized", "c", AsOfTick: 2)) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                "Deceased actor retained backdated access.");

            var wCen = s.CommunityCensus(new("codex-p1-w", "oak", "authorized", "watcher"));
            Require(wCen.Reconciled && wCen.Closing == 1 && wCen.Departures == 4 && wCen.Deaths == 1,
                $"Unexpected P1-1 census: O={wCen.Opening} D={wCen.Deaths} Dep={wCen.Departures} C={wCen.Closing}");
            Require(s.CommunityMemorials(new("codex-p1-w", "oak", "authorized", "watcher")).Memorials.Select(m => m.ActorId).SequenceEqual(["c"]),
                "Expected memorial only for deceased actor c.");
        }

        // P1-2: With only ["identity", "chronicle"] enabled (and when chronicle is parked), backdated lifecycle departure/death/relocation
        // that invalidates future community facts is rejected live before mutating lifecycle state, so Save() always reopens cleanly.
        string p12Slot = Path.Combine(directory, "p1-backdated-lc.sim");
        var minManifest = new HostManifest(1, "p12-w", ["actorIds"], ["identity", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        var parkedManifest = new HostManifest(1, "p12-w", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(minManifest, p12Slot))
        {
            s.BindActor(new("x", "x", "person"));
            s.RecordLifecycle(new("lc-sx", 1, "x", "seed", HomeSite: "oak"));
            s.RecordCommunityFact(new("cf-occ", 10, "oak", "setOccupation", ActorId: "x", Occupation: "smith"));

            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-dx", 5, "x", "death", HomeSite: "oak")),
                "conflicts with prior lifecycle death");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-mx", 5, "x", "migrate", HomeSite: "oak")),
                "conflicts with lifecycle departure");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-stx", 5, "x", "stage", Stage: "elder", HomeSite: "elm")),
                "conflicts with lifecycle departure");

            s.Save();
        }
        using (var s = EngineSession.Connect(minManifest, p12Slot))
        {
            var cen = s.CommunityCensus(new("p12-w", "oak", "world"));
            Require(cen.Closing == 1 && cen.ByOccupation.Single() == new CensusCountBucket("smith", 1),
                "Rejected lifecycle transitions corrupted saved community state.");

            // Disabling (parking) chronicle must still guard against backdated lifecycle transitions before Save.
            s.Configure(parkedManifest);
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-dx-parked", 5, "x", "death", HomeSite: "oak")),
                "conflicts with prior lifecycle death");
            s.Save();
        }
        using (var s = EngineSession.Connect(minManifest, p12Slot))
        {
            var cen = s.CommunityCensus(new("p12-w", "oak", "world"));
            Require(cen.Closing == 1 && cen.ByOccupation.Single() == new CensusCountBucket("smith", 1),
                "Re-enabled checkpoint failed clean reopen after parked lifecycle rejection.");
        }

        // Blocker 1: Same-site stage progression (HomeSite: oak or null) and handoffCare must NOT count as departures in Census.
        using (var s = EngineSession.Connect(WorldManifest("b1-w"), Path.Combine(directory, "b1-same-site-census.sim")))
        {
            foreach (string id in new[] { "s1", "s2", "g1", "g2", "kid" })
                s.BindActor(new(id, id, "person"));
            s.RecordLifecycle(new("lc-s1", 1, "s1", "seed", Stage: "adult", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-s2", 1, "s2", "seed", Stage: "adult", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-g1", 1, "g1", "seed", Stage: "adult", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-g2", 1, "g2", "seed", Stage: "adult", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-kid", 2, "kid", "birth", Stage: "infant", GuardianId: "g1", HomeSite: "oak", NeedsCare: true, CanWork: false));

            s.RecordLifecycle(new("lc-st1", 5, "s1", "stage", Stage: "elder")); // HomeSite null
            s.RecordLifecycle(new("lc-st2", 5, "s2", "stage", Stage: "elder", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-hc", 5, "kid", "handoffCare", GuardianId: "g2", HomeSite: "oak"));
            s.RecordCommunityFact(new("cf-ds2", 5, "oak", "death", ActorId: "s2", Outcome: "confirmed"));

            var cen = s.CommunityCensus(new("b1-w", "oak", "world", PeriodStart: 3, AsOfTick: 5));
            Require(cen.Reconciled && cen.Opening == 5 && cen.Departures == 0 && cen.Deaths == 1 && cen.Closing == 4 &&
                    cen.ByStage.Single(b => b.Key == "elder").Count == 1,
                $"Same-site stage/handoffCare miscounted Census: O={cen.Opening} Dep={cen.Departures} D={cen.Deaths} C={cen.Closing}");
            Require(s.CommunityMemorials(new("b1-w", "oak", "world")).Memorials.Single().ActorId == "s2",
                "s2 same-site stage + cf.death lost memorial.");
        }

        // Blocker 2: Witnessed-only joinCommunity + later out-of-site lifecycle event must NOT leak actor or hidden closure into public/non-witness Families.
        using (var s = EngineSession.Connect(WorldManifest("b2-w"), Path.Combine(directory, "b2-vis-leak.sim")))
        {
            foreach (string id in new[] { "secret-m", "ext-p", "watcher" })
                s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("lc-sm", 1, "secret-m", "seed", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-ep", 1, "ext-p", "seed", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-sw", 1, "watcher", "seed", HomeSite: "oak"));
            s.RecordCommunityFact(new("cf-jsm", 2, "oak", "joinCommunity", ActorId: "secret-m", Outcome: "arrival",
                Visibility: "witnessed", Witnesses: ["secret-m"]));
            s.RecordCommunityFact(new("cf-part-ep", 3, "oak", "partner", ActorId: "ext-p", RelatedActorId: "watcher", Outcome: "begin"));
            s.RecordCommunityFact(new("cf-jep", 3, "oak", "joinCommunity", ActorId: "ext-p", Outcome: "arrival",
                Visibility: "witnessed", Witnesses: ["ext-p"]));
            s.RecordLifecycle(new("lc-msm", 5, "secret-m", "migrate", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-dep", 5, "ext-p", "death", HomeSite: "elm"));

            var pubFam = s.CommunityFamilies(new("b2-w", "oak", "public"));
            var watFam = s.CommunityFamilies(new("b2-w", "oak", "authorized", "watcher"));
            Require(pubFam.Members.All(m => m.ActorId != "secret-m"),
                "Witnessed-only joinCommunity leaked into public CommunityFamilies via lc.migrate.");
            Require(watFam.Members.All(m => m.ActorId != "secret-m"),
                "Witnessed-only joinCommunity leaked to non-witness watcher via lc.migrate.");
            Require(pubFam.Members.Single(m => m.ActorId == "ext-p") is { Status: "unknown", Partners: [{ Active: true, EndedTick: null }] },
                "Witnessed-only joinCommunity leaked out-of-site lc.death partner closure into public view.");
            var wldFam = s.CommunityFamilies(new("b2-w", "oak", "world"));
            Require(wldFam.Members.Any(m => m.ActorId == "secret-m" && m.Status == "departed"),
                "World view lost secret-m departure.");
            Require(wldFam.Members.Single(m => m.ActorId == "ext-p") is { Status: "deceased", Partners: [{ Active: false, EndedTick: 5 }] },
                "World view missed ext-p closure.");
        }

        // Blocker 3: DispatchCaravan (with active OR parked chronicle) rejects migrant lifecycle transitions that conflict with community facts.
        string b3Slot = Path.Combine(directory, "b3-caravan-p12.sim");
        var netMin = new HostManifest(1, "b3-w", ["actorIds"], ["identity", "network", "chronicle"])
        {
            RequiresCapabilities = new() { ["communityChronicle"] = 1 }
        };
        var netParked = new HostManifest(1, "b3-w", ["actorIds"], ["identity", "network"]);
        using (var s = EngineSession.Connect(netMin, b3Slot))
        {
            foreach (string id in new[] { "leader", "x", "y" })
                s.BindActor(new(id, id, "person"));
            s.DefineSettlement(new("set-oak", 0, "oak"));
            s.DefineSettlement(new("set-elm", 0, "elm"));
            s.DefineRoute(new("rt-1", 0, "road", "oak", "elm", 5, 5));
            s.RecordLifecycle(new("lc-l", 1, "leader", "seed", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-x", 1, "x", "seed", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-y", 1, "y", "seed", HomeSite: "oak"));

            s.RecordCommunityFact(new("cf-dy", 4, "oak", "death", ActorId: "y", Outcome: "confirmed"));
            s.RecordCommunityFact(new("cf-occ-x", 10, "oak", "setOccupation", ActorId: "x", Occupation: "smith"));
            Reject<InvalidOperationException>(() => s.DispatchCaravan(
                new("dc-y", 5, "c-y", "road", "oak", "elm", "leader", MigrantIds: ["y"])),
                "community chronicle");
            Reject<InvalidOperationException>(() => s.DispatchCaravan(
                new("dc-x", 5, "c-x", "road", "oak", "elm", "leader", MigrantIds: ["x"])),
                "conflicts with lifecycle departure");
            Require(s.NetworkStatus().Caravans.Length == 0, "Failed DispatchCaravan mutated caravan state.");

            s.Save();
        }
        using (var s = EngineSession.Connect(netMin, b3Slot))
        {
            s.Configure(netParked);
            Reject<InvalidOperationException>(() => s.DispatchCaravan(
                new("dc-x-p", 5, "c-x-p", "road", "oak", "elm", "leader", MigrantIds: ["x"])),
                "conflicts with lifecycle departure");
            s.Save();
        }
        using (var s = EngineSession.Connect(netMin, b3Slot))
        {
            var cen = s.CommunityCensus(new("b3-w", "oak", "world"));
            Require(cen.Closing == 2 && cen.Deaths == 1 && cen.ByOccupation.Single(b => b.Key == "smith").Count == 1,
                "Re-opened checkpoint after caravan rejection lost community state.");
        }

        // Minor 1 & 3 + Round 2 Blockers 1 & 2: HomeSite:null preservation, strictly later lc.seed across all views, BuildFamilyLinks departed guard, and leaveCommunity post-departure rejection.
        using (var s = EngineSession.Connect(WorldManifest("m13-w"), Path.Combine(directory, "m13-everat.sim")))
        {
            s.BindActor(new("u", "u", "person"));
            s.BindActor(new("u2", "u2", "person"));
            s.RecordLifecycle(new("lc-su", 1, "u", "seed", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-su2", 1, "u2", "seed", HomeSite: "elm"));
            s.RecordCommunityFact(new("cf-ju", 2, "oak", "joinCommunity", ActorId: "u", Outcome: "arrival"));
            s.RecordCommunityFact(new("cf-ju2", 2, "oak", "joinCommunity", ActorId: "u2", Outcome: "arrival"));

            // R2-B1: Non-relocating HomeSite:null stage keeps u active across History/Families/Census and allows subsequent setOccupation;
            // reverse ordering allows stage(HomeSite:null) at tick 5 when cf.setOccupation@6 already exists!
            s.RecordLifecycle(new("lc-st-null", 5, "u", "stage", Stage: "elder"));
            Require(s.CommunityHistory(new("m13-w", "oak", "authorized", "u")).Authorized, "HomeSite:null stage wrongly revoked u access.");
            Require(s.CommunityCensus(new("m13-w", "oak", "world")) is { Reconciled: true, Closing: 2, Departures: 0 }, "HomeSite:null stage wrongly departed u in Census.");
            Require(s.RecordCommunityFact(new("cf-occ-u-ok", 6, "oak", "setOccupation", ActorId: "u", Occupation: "smith")), "HomeSite:null stage wrongly blocked setOccupation.");

            s.RecordCommunityFact(new("cf-occ-u2-pre", 8, "oak", "setOccupation", ActorId: "u2", Occupation: "baker"));
            s.RecordLifecycle(new("lc-mvu", 7, "u", "stage", Stage: "elder", HomeSite: "elm"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-occ-u-elm", 9, "oak", "setOccupation", ActorId: "u", Occupation: "tanner")),
                "departed");

            s.Save();
        }
        using (var s = EngineSession.Connect(WorldManifest("m13-rev"), Path.Combine(directory, "m13-homesite-null-rev.sim")))
        {
            s.BindActor(new("u2", "u2", "person"));
            s.RecordLifecycle(new("lc-su2r", 1, "u2", "seed", HomeSite: "elm"));
            s.RecordCommunityFact(new("cf-ju2r", 2, "oak", "joinCommunity", ActorId: "u2", Outcome: "arrival"));
            s.RecordCommunityFact(new("cf-occ-u2r", 6, "oak", "setOccupation", ActorId: "u2", Occupation: "baker"));
            s.RecordLifecycle(new("lc-st-u2r", 5, "u2", "stage", Stage: "elder")); // HomeSite null must succeed!
            s.Save();
        }
        using (var s = EngineSession.Connect(WorldManifest("m13-rev"), Path.Combine(directory, "m13-homesite-null-rev.sim")))
        {
            Require(s.CommunityCensus(new("m13-rev", "oak", "world")) is { Reconciled: true, Closing: 1, Departures: 0 },
                "Reopened reverse HomeSite:null stage checkpoint failed.");
        }

        // R2-B2: Strictly later lc.seed at another site revokes access, marks departed in Families & Census, and avoids false Memorial on later death.
        using (var s = EngineSession.Connect(WorldManifest("m13-w2"), Path.Combine(directory, "m13-seed-later.sim")))
        {
            s.BindActor(new("v", "v", "person"));
            s.RecordCommunityFact(new("cf-jv", 0, "pine", "joinCommunity", ActorId: "v", Outcome: "seed"));
            s.RecordLifecycle(new("lc-sv", 1, "v", "seed", HomeSite: "elm"));
            Require(s.CommunityHistory(new("m13-w2", "pine", "authorized", "v")) is { Authorized: false, DeniedReason: "unauthorized_viewer" },
                "Strictly later lc.seed at elm did not revoke prior pine joinCommunity access.");
            Require(s.CommunityFamilies(new("m13-w2", "pine", "world")).Members.Single(m => m.ActorId == "v").Status == "departed",
                "Strictly later lc.seed at elm did not mark v departed in Families.");
            var cen1 = s.CommunityCensus(new("m13-w2", "pine", "world", PeriodStart: 1, AsOfTick: 1));
            Require(cen1.Reconciled && cen1.Opening == 1 && cen1.Departures == 1 && cen1.Closing == 0,
                $"Strictly later lc.seed at elm missed Census departure: O={cen1.Opening} Dep={cen1.Departures} C={cen1.Closing}");

            s.RecordLifecycle(new("lc-dv", 2, "v", "death", HomeSite: "elm"));
            Require(s.CommunityMemorials(new("m13-w2", "pine", "world")).TotalCount == 0,
                "Departed-via-seed actor falsely created a Memorial in pine on out-of-site death.");
            Require(s.CommunityCensus(new("m13-w2", "pine", "world")) is { Reconciled: true, Deaths: 0, Departures: 1, Closing: 0 },
                "Departed-via-seed actor miscounted death in pine.");
        }

        // Minor 1 & Minor 2: departed public member does not close oak partner link on out-of-site death; post-migrate leaveCommunity refused live & on save reload.
        string m12Slot = Path.Combine(directory, "r3-minors.sim");
        using (var s = EngineSession.Connect(WorldManifest("r3m-w"), m12Slot))
        {
            foreach (string id in new[] { "ext", "res", "w" })
                s.BindActor(new(id, id, "person"));
            s.RecordLifecycle(new("lc-ext", 1, "ext", "seed", HomeSite: "elm"));
            s.RecordLifecycle(new("lc-res", 1, "res", "seed", HomeSite: "oak"));
            s.RecordLifecycle(new("lc-w", 1, "w", "seed", HomeSite: "oak"));
            s.RecordCommunityFact(new("cf-jext", 2, "oak", "joinCommunity", ActorId: "ext", Outcome: "arrival"));
            s.RecordCommunityFact(new("cf-part", 2, "oak", "partner", ActorId: "ext", RelatedActorId: "res", Outcome: "begin"));
            s.RecordCommunityFact(new("cf-lext", 3, "oak", "leaveCommunity", ActorId: "ext", Outcome: "move"));
            s.RecordLifecycle(new("lc-dext", 5, "ext", "death", HomeSite: "elm"));

            var fam = s.CommunityFamilies(new("r3m-w", "oak", "world"));
            Require(fam.Members.Single(m => m.ActorId == "ext") is { Status: "departed", Partners: [{ Active: true, EndedTick: null }] },
                "Out-of-site death for already-departed actor closed oak partner link inconsistently.");

            s.RecordCommunityFact(new("cf-jw-1", 4, "oak", "joinCommunity", ActorId: "w", Outcome: "seed"));
            s.RecordLifecycle(new("lc-mw", 5, "w", "migrate", HomeSite: "oak"));
            Reject<InvalidOperationException>(() => s.RecordCommunityFact(new("cf-lw-bad", 6, "oak", "leaveCommunity", ActorId: "w", Outcome: "move")),
                "not currently active");
            s.Save();
        }
        SaveEdits.Refuse(WorldManifest("r3m-w"), m12Slot, "Invalid community departure", save =>
        {
            save["chronicle"]!["community"]!["facts"]!.AsArray().Add(new JsonObject
            {
                ["eventId"] = "cf-lw-tamper",
                ["tick"] = 6,
                ["communityId"] = "oak",
                ["kind"] = "leaveCommunity",
                ["actorId"] = "w",
                ["outcome"] = "move"
            });
        });

        // Caravan abort & arrive paths with chronicle active complete cleanly and survive Save/reopen.
        string carSlot = Path.Combine(directory, "caravan-abort-arrive.sim");
        using (var s = EngineSession.Connect(netMin, carSlot))
        {
            foreach (string id in new[] { "ld1", "m1", "ld2", "m2" })
                s.BindActor(new(id, id, "person"));
            s.DefineSettlement(new("s-oak", 0, "oak"));
            s.DefineSettlement(new("s-elm", 0, "elm"));
            s.DefineRoute(new("r-main", 0, "road", "oak", "elm", 4, 4));
            foreach (string id in new[] { "ld1", "m1", "ld2", "m2" })
                s.RecordLifecycle(new("lc-s-" + id, 1, id, "seed", HomeSite: "oak"));
            s.DispatchCaravan(new("dc-1", 2, "car-1", "road", "oak", "elm", "ld1", MigrantIds: ["m1"]));
            s.ReportCaravanEvent(new("ce-abort", 3, "car-1", "abort"));
            s.DispatchCaravan(new("dc-2", 4, "car-2", "road", "oak", "elm", "ld2", MigrantIds: ["m2"]));
            s.ArriveCaravan(new("ca-2", 8, "car-2"));
            s.Save();
        }
        using (var s = EngineSession.Connect(netMin, carSlot))
        {
            var lc = s.LifecycleStatus().Actors;
            Require(lc.Single(a => a.ActorId == "m1").HomeSite == "oak", "Aborted migrant did not return to oak.");
            Require(lc.Single(a => a.ActorId == "m2").HomeSite == "elm", "Arrived migrant did not land at elm.");
        }
    }
}
