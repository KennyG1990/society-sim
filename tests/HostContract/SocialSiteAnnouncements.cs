#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SocialSiteAnnouncementsContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.Ordinal))
                throw new Exception($"Expected '{contains}' in {typeof(T).Name}, got '{ex.Message}'.");
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"Expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"Expected {typeof(T).Name}, but call succeeded.");
    }

    private static void Bind(EngineSession s, params string[] actors)
    {
        foreach (string a in actors)
            s.BindActor(new($"host-{a}", a, "unit", Capabilities: ["witness"]));
    }

    public static void Check(string root)
    {
        CheckCapabilities();
        CheckSharedOccurrenceDeduplicationAndWithdrawals(root);
        CheckHearsFirstThenSees(root);
        CheckContradictingAnnouncementsAndSiteActorIdCollision(root);
        CheckAvailabilityCorrectionOnWrongAnnouncement(root);
        CheckEpistemicAndInstitutionBoundaries(root);
        CheckExpiredAndRolledOverAnnouncementsPersistAndRelay(root);
        CheckPresenceAtomicityLateArrivalsAndRetractions(root);
        CheckEventIdCollisionAndPresentActorsReplay(root);
        CheckNetworkCourierRelayAndSustainedExclusion(root);
        CheckConverseForkFactualHops1AndCoalitionsRestoreTamper(root);
        CheckParkedSocialAnnouncementGuards(root);
        CheckLegacyByteParityAndTamperResistance(root);
        CheckReviewRegressionsAndMutations(root);
        Console.WriteLine("PASS: #371 site announcements, shared occurrences, presence, arrivals, retractions, epistemic boundaries, courier relay, Converse, forks, 4096 rollover, and tamper checks.");
    }

    private static void CheckCapabilities()
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["siteAnnouncement"].Module == "social" && caps["siteAnnouncement"].Version == 1,
            "Missing siteAnnouncement v1 capability.");
        var plan = ModuleCatalog.Check(new(1, "w-ann-caps", ["actorIds"], ["identity", "social"])
        { Judgment = "exact",
            RequiresCapabilities = new Dictionary<string, int> { ["siteAnnouncement"] = 1 }
        });
        Require(plan.Ready, "Manifest requiring siteAnnouncement v1 should be ready.");
    }

    // Claude Failure Case #1: shared occurrence across witnesses, withdrawal unlocks second witness, disagreeing claims refused.
    private static void CheckSharedOccurrenceDeduplicationAndWithdrawals(string root)
    {
        string slot = Path.Combine(root, "occ-dedup.sim");
        var mf = new HostManifest(1, "w-occ-dedup", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "ada", "bob", "carl", "dan");
            Require(s.RecordSocial(new("see-ada", 1, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 30)
            { Occurrence = "occ-1", Text = "north gate opened" }), "ada see failed.");
            Require(s.RecordSocial(new("see-bob", 1, "bob", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 30)
            { Occurrence = "occ-1", Text = "north gate opened (bob)" }), "bob see failed.");

            // Disagreeing claim on same occurrence is rejected atomically.
            Reject<ArgumentException>(() => s.RecordSocial(new("see-bad-val", 1, "dan", "see",
                Subject: "gate", Predicate: "state", Value: "closed", Until: 30) { Occurrence = "occ-1" }), "same subject, predicate, and value");
            Reject<ArgumentException>(() => s.RecordSocial(new("see-bad-sub", 1, "dan", "see",
                Subject: "wall", Predicate: "state", Value: "open", Until: 30) { Occurrence = "occ-1" }), "same subject, predicate, and value");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-bad-occ", 1, "square", "gate", "state", "closed",
                LearnUntil: 10, Until: 20, PresentActors: ["dan"]) { Occurrence = "occ-1" }), "same subject, predicate, and value");

            // ada tells carl; bob -> carl is skipped cleanly in tell, socialTellable, and automatic talk.
            Require(s.RecordSocial(new("ada-carl", 2, "ada", "tell", Other: "carl", Reference: "see-ada")), "ada->carl tell failed.");
            var tellableBefore = s.ReadTellable(new("bob", "carl", AsOfTick: 2));
            Require(tellableBefore.Reports.All(r => r.Origin != "see-bob"), "socialTellable should skip duplicate occurrence see-bob.");
            Require(!s.RecordSocial(new("bob-carl-skip", 2, "bob", "tell", Other: "carl", Reference: "see-bob")),
                "tell must skip duplicate active occurrence.");
            Require(s.ReadSocial(new("carl")).Relationships.All(r => r.Other != "bob"),
                "Skipped duplicate-occurrence tell must not change trust or affinity.");

            // Withdrawal removes only ada's story; after carl learns the withdrawal, bob can tell carl.
            Require(s.RecordSocial(new("wd-ada", 3, "ada", "withdraw", Reference: "see-ada")), "ada withdraw failed.");
            Require(s.RecordSocial(new("ada-wd-carl", 3, "ada", "tell", Other: "carl", Reference: "wd-ada")), "ada wd->carl failed.");
            var tellableAfter = s.ReadTellable(new("bob", "carl", AsOfTick: 3));
            Require(tellableAfter.Reports.Any(r => r.Origin == "see-bob"), "bob should become tellable once ada's occurrence report is withdrawn.");
            Require(s.RecordSocial(new("bob-carl-ok", 4, "bob", "tell", Other: "carl", Reference: "see-bob")),
                "bob->carl tell should succeed after ada withdrew her witness report.");
            Require(s.ReadSocial(new("carl")).Beliefs.Any(b => b.Subject == "gate" && b.Value == "open"),
                "carl should hold gate=open from bob.");

            // Announcing the same occurrence skips carl (who holds see-bob for occ-1) while delivering to dan, and dan -> carl is skipped.
            var annOcc = s.AnnounceSocial(new("ann-occ", 5, "square", "gate", "state", "open", LearnUntil: 15, Until: 30,
                PresentActors: ["carl", "dan"]) { Occurrence = "occ-1" });
            Require(annOcc.Applied && annOcc.Recipients.SequenceEqual(["dan"]),
                $"Expected only [dan] for shared occurrence announcement, got [{string.Join(",", annOcc.Recipients)}]");
            Require(!s.RecordSocial(new("dan-carl-dup", 5, "dan", "tell", Other: "carl", Reference: "ann-occ")),
                "Announcement sharing occ-1 should also be skipped when carl already holds see-bob.");
            s.Save();
        }
        // Reopen preserves occurrence rules even if original announcement expired.
        using (var s = EngineSession.Connect(mf, slot))
        {
            Reject<ArgumentException>(() => s.RecordSocial(new("see-bad-after-reopen", 6, "dan", "see",
                Subject: "gate", Predicate: "state", Value: "closed") { Occurrence = "occ-1" }), "same subject, predicate, and value");
        }
    }

    // Claude Failure Case #2: actor hears an occurrence and then sees it firsthand.
    private static void CheckHearsFirstThenSees(string root)
    {
        string slot = Path.Combine(root, "hear-then-see.sim");
        var mf = new HostManifest(1, "w-hear-see", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using var s = EngineSession.Connect(mf, slot);
        Bind(s, "ada", "bob");
        Require(s.RecordSocial(new("see-ada", 1, "ada", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 30)
        { Occurrence = "occ-well" }), "ada see failed.");
        Require(s.RecordSocial(new("tell-bob", 2, "ada", "tell", Other: "bob", Reference: "see-ada")), "ada->bob tell failed.");
        Require(s.RecordSocial(new("see-bob", 3, "bob", "see", Subject: "well", Predicate: "water", Value: "clear", Until: 30)
        { Occurrence = "occ-well" }), "bob see after hearing same occurrence must succeed.");
        var bobView = s.ReadSocial(new("bob"));
        Require(bobView.Reports.Any(r => r.Origin == "see-bob" && r.Hops == 0) &&
                bobView.Reports.Any(r => r.Origin == "see-ada" && r.Hops == 1),
            "bob should retain both relayed and firsthand origins cleanly.");
        Require(bobView.Relationships.First(r => r.Other == "ada").Trust == 54,
            "Firsthand confirmation after hearsay should grant +4 corroboration trust.");
    }

    // Claude Failure Case #3: contradicting announcements + siteId==actorId collision + DisplayName preservation.
    private static void CheckContradictingAnnouncementsAndSiteActorIdCollision(string root)
    {
        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"ann-contra-{tag}.sim");
            var mf = new HostManifest(1, $"w-contra-{tag}", ["actorIds", "witnesses"], ["identity", "memory", "social", "retrieval"])
            { Judgment = "exact",
                CheckpointEncoding = enc
            };
            using (var s = EngineSession.Connect(mf, slot))
            {
                // Actor ID "ada" intentionally collides with site ID "ada" (and has a DisplayName).
                s.BindActor(new("h-ada", "ada", "unit", Capabilities: ["witness"]) { DisplayName = "Ada Display" });
                s.BindActor(new("h-bob", "bob", "unit", Capabilities: ["witness"]) { DisplayName = "Bob Display" });
                s.BindActor(new("h-carol", "carol", "unit", Capabilities: ["witness"]));

                s.RecordSocial(new("ada-own", 1, "ada", "see", Subject: "gate", Predicate: "state", Value: "broken", Until: 50,
                    Confidence: 80) { Text = "north gate hinge is broken" });
                s.AnnounceSocial(new("ann-1", 1, "ada", "gate", "state", "closed", LearnUntil: 20, Until: 50,
                    Confidence: 90, PresentActors: ["ada", "bob"]) { Text = "gate closed by decree" });
                // At tick 1, ada's own firsthand record stays distinct from site "ada" and keeps "broken".
                Require(s.ReadSocial(new("ada")).Beliefs.Single(b => b.Subject == "gate" && b.Predicate == "state").Value == "broken",
                    "At same tick, ada's firsthand record must win over higher-confidence site announcement even when site==actorId.");
                s.AnnounceSocial(new("ann-2", 2, "ada", "gate", "state", "open", LearnUntil: 20, Until: 50,
                    Confidence: 90, PresentActors: ["ada", "bob"]) { Text = "gate opened by decree" });
                // Same-tick tie break: ann-3b follows ann-3a on tick 3.
                s.AnnounceSocial(new("ann-3a", 3, "ada", "bridge", "span", "blocked", LearnUntil: 20, Until: 50,
                    PresentActors: ["bob"]));
                s.AnnounceSocial(new("ann-3b", 3, "ada", "bridge", "span", "clear", LearnUntil: 20, Until: 50,
                    PresentActors: ["bob"]));

                // Newer announcement ann-2 (Observed=2) wins distinctly in ada and bob without overwriting ada-own.
                var adaSocial = s.ReadSocial(new("ada"));
                Require(adaSocial.Beliefs.Any(b => b.Subject == "gate" && b.Predicate == "state" && b.Value == "open"),
                    "Announcement ann-2 (Observed=2) must compete distinctly from ada's own firsthand record (Observed=1).");
                var bobSocial = s.ReadSocial(new("bob"));
                Require(bobSocial.Beliefs.Single(b => b.Subject == "gate").Value == "open", "Newer announcement ann-2 should win.");
                Require(bobSocial.Beliefs.Single(b => b.Subject == "bridge").Value == "clear", "Same-tick later announcement ann-3b should win.");

                // Site-equal-actorId "ada" must NEVER let bob expose actor "ada" for site announcement ann-1 or ann-2.
                Reject<ArgumentException>(() => s.RecordSocial(new("exp-site", 3, "bob", "expose",
                    Other: "ada", Subject: "ada-own", Reference: "ann-2")), "Invalid social event");

                // Relaying ann-2 via bob -> carol must keep observer as site "ada" (never "Ada Display")!
                Require(s.RecordSocial(new("bob-carol", 3, "bob", "tell", Other: "carol", Reference: "ann-2")), "Relaying announcement failed.");
                var carolCtx = s.CompileContext(new("carol", "gate opened by decree", 3, ListenerId: "ada"));
                var relayEv = carolCtx.Evidence.First(e => e.OriginId == "ann-2");
                Require(relayEv.Basis == "reported" && relayEv.Text.Contains("from ada)", StringComparison.Ordinal) &&
                        !relayEv.Text.Contains("Ada Display", StringComparison.Ordinal),
                    $"Announcement observer leaked actor DisplayName on site==actorId collision: {relayEv.Text}");

                // Non-actor site name never becomes a fake actor in InspectActor.
                s.AnnounceSocial(new("ann-site-only", 3, "market-site-9", "grain", "stock", "full", LearnUntil: 20, Until: 50,
                    PresentActors: ["bob"]));
                Reject<ArgumentException>(() => s.InspectActor(new("market-site-9", AsOfTick: 3)), "Unknown actor");
                s.Save();
            }
            using (var s = EngineSession.Connect(mf, slot))
            {
                var bobSocial = s.ReadSocial(new("bob"));
                Require(bobSocial.Beliefs.Single(b => b.Subject == "gate").Value == "open",
                    $"Newer announcement should still win after {tag} reopen.");
                Require(bobSocial.Beliefs.Single(b => b.Subject == "bridge").Value == "clear",
                    $"Same-tick later announcement should still win after {tag} reopen.");
            }
        }
    }

    // Claude Failure Case #4: wrong availability announcement is corrected by actor's own check (Hops == 1 != 0).
    private static void CheckAvailabilityCorrectionOnWrongAnnouncement(string root)
    {
        string slot = Path.Combine(root, "avail-correct.sim");
        var mf = new HostManifest(1, "w-avail-correct", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        using var s = EngineSession.Connect(mf, slot);
        Bind(s, "worker");
        s.DefineNeed(new("rest", 100, 1));
        s.DefineResource(new("bed", 2));
        s.DefineAction(new("sleep", 1, "bed", 1, 2, [new("rest", 80)]));
        s.AddNeed(new("worker", "rest", 10));
        s.SetupAutonomy(new([new("east", [], ["b1"])], Execution: "sim"));
        s.SupplyTarget(new("b1", "bed", 2, 1));
        s.EnrollActor(new("worker", "east"));

        s.AnnounceSocial(new("false-empty", 0, "east", "east", "availability", "empty", LearnUntil: 5, Until: 20));
        Require(s.ReadSocial(new("worker")).Beliefs.Single(b => b.Predicate == "availability").Value == "empty",
            "Before checking, worker believes false availability=empty announcement.");
        var adv = s.AdvanceAutonomy(new(0, 10, 1));
        Require(s.ReadSocial(new("worker")).Beliefs.Single(b => b.Predicate == "availability").Value == "available",
            "Worker's own check (Hops == 0) must overwrite wrong announcement (Hops == 1).");
        Require(adv.Events.Any(e => e.ActorId == "worker" && e.Step?.ActionId == "sleep"),
            "After correcting wrong announcement, worker should execute sleep at east.");
    }

    // Claude Failure Case #5: never witnessed, never expose proof, never archive/publish, never confirmed in SourcedDialogue, no double-prefix.
    private static void CheckEpistemicAndInstitutionBoundaries(string root)
    {
        string slot = Path.Combine(root, "epistemic-ann.sim");
        var mf = new HostManifest(1, "w-epistemic-ann",
            ["actorIds", "witnesses", "accountIds", "openingBalances"],
            ["identity", "memory", "economy", "social", "institutions", "chronicle", "affect", "coalitions", "retrieval"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "ada", "bob", "bad");
            s.OpenAccount(new("bank", "coin", 0));
            s.AnnounceSocial(new("ann-rule", 1, "square", "bad", "conduct", "theft", LearnUntil: 10, Until: 50,
                PresentActors: ["ada", "bob"]) { Text = "bad committed theft at square" });

            // 1. Institution archive accepts firsthand report and rejects Hops == 1 announcement.
            s.RecordSocial(new("f1", 1, "ada", "found", Subject: "council"));
            s.RecordSocial(new("j1", 1, "bob", "join", Subject: "council"));
            s.RecordSocial(new("j2", 1, "bad", "join", Subject: "council"));
            s.RecordSocial(new("sup1", 1, "bob", "support", Other: "ada", Subject: "council"));
            s.RecordSocial(new("sup2", 1, "bad", "support", Other: "ada", Subject: "council"));
            s.Govern(new("c1", 1, "council", "ada", "charter", Site: "square", Account: "bank"));
            s.RecordSocial(new("see-truth", 1, "ada", "see", Subject: "bad", Predicate: "conduct", Value: "honest", Until: 50));
            Require(s.Govern(new("arch-truth", 1, "council", "ada", "archive", Reference: "see-truth")),
                "Archiving firsthand report should succeed.");
            Reject<ArgumentException>(() => s.Govern(new("arch-ann", 1, "council", "ada", "archive", Reference: "ann-rule")),
                "Invalid membership");

            // 2. Expose rejects announcement (never treated as personal lie of bad or site).
            Reject<ArgumentException>(() => s.RecordSocial(new("exp-ann", 1, "ada", "expose", Other: "bad",
                Subject: "see-truth", Reference: "ann-rule")), "Invalid social event");

            // 3. Affect accepts hearsay (never witnessed) + cross-module replay works cleanly.
            Require(s.RecordAffect(new("aff-ann", 1, "ada", "betrayal", "ann-rule", OtherActorId: "bad", Intensity: 2)),
                "Affect should accept reported announcement as hearsay.");
            Require(s.AffectStatus(new("ada")).Actors.Single().VisibleCauses.Single(e => e.EventId == "aff-ann").Basis == "hearsay",
                "Announcement affect basis must be hearsay, not witnessed.");

            // 4. Coalitions rejects announcements on site-scoped norms (since AnnouncementSite is hearing site, not offense site),
            // accepts them strictly as hearsay with halved penalties on non-site norms, and replays cleanly.
            s.FormCoalition(new("cl1", 1, "guild-1", "ada", "guild", Site: "square", Purpose: "safety"));
            s.PledgeCoalition(new("pl1", 1, "guild-1", "bob", "join"));
            s.DefineNorm(new("n-site", 1, "no-square-theft", "conduct", 10, 8, 2, "Do not steal at square",
                CoalitionId: "guild-1", ActorId: "ada", Site: "square"));
            Reject<ArgumentException>(() => s.ReportNormBreach(new("br-site", 1, "no-square-theft", "bob", "bad", "ann-rule", Site: "square")),
                "Observer holds no valid firsthand or attributed evidence");
            s.DefineNorm(new("n1", 1, "no-theft", "conduct", 10, 8, 2, "Do not steal", CoalitionId: "guild-1", ActorId: "ada"));
            Require(s.ReportNormBreach(new("br-hearsay", 1, "no-theft", "bob", "bad", "ann-rule")),
                "Hearsay norm should accept announcement.");
            var breach = s.CoalitionStatus(new(CoalitionId: "guild-1")).Breaches.Single(b => b.EventId == "br-hearsay");
            Require(breach.Basis == "hearsay" && breach.AppliedTrustPenalty == 5 && breach.AppliedAffinityPenalty == 4,
                $"Expected hearsay half penalties on announcement breach, got basis={breach.Basis} trust={breach.AppliedTrustPenalty} aff={breach.AppliedAffinityPenalty}");

            // 5. Chronicle accepts announcement only as hearsay, never witnessed.
            s.RecordChronicle(new("chr-1", 1, "crime", 50, "Theft rumored", Site: "square", Actors: ["bob", "bad"], EvidenceIds: ["ann-rule"], Visibility: "witnessed"));
            var pov = s.ExplainChronicle(new("chr-1", View: "actor", ActorId: "bob", AsOfTick: 1));
            Require(pov.Found && pov.View == "actor" && pov.Nodes.Single(n => n.EntryId == "chr-1").Basis == "hearsay",
                "Chronicle must not treat announcement as witnessed.");

            // 6. SourcedDialogue + Spoken/Account: no double prefix & cannot confirm as "confirmed".
            var prep = s.PrepareReply(new(new("bob", "theft square", 1, ListenerId: "ada"), Presentation: "sourced"));
            Require(prep.Options.Length == 1 && prep.Options[0].Account.Basis == "reported" &&
                    prep.Options[0].Account.Text == "I heard at square: bad committed theft at square",
                $"Unexpected announcement option: {prep.Options[0].Account.Text}");
            var confirmTry = s.ResolveReply(new(prep.Turn, JsonSerializer.Serialize(new { outcome = "confirmed", choices = new[] { 1 } })));
            Require(confirmTry.Status == "fallback", "Announcement must never pass 'confirmed' outcome.");
            var accTurn = s.PrepareReply(new(new("bob", "theft square", 1, ListenerId: "ada"), Presentation: "account"));
            var accReply = s.ResolveReply(new(accTurn.Turn, JsonSerializer.Serialize(new { choice = 1 })));
            Require(accReply.Text == "I heard at square: bad committed theft at square",
                $"Account reply double-prefixed announcement: {accReply.Text}");
            var sourcedTurn = s.PrepareReply(new(new("bob", "theft square", 1, ListenerId: "ada"), Presentation: "sourced"));
            var sourcedReply = s.ResolveReply(new(sourcedTurn.Turn, JsonSerializer.Serialize(new { outcome = "accounts", choices = new[] { 1 } })));
            Require(sourcedReply.Status == "accounts" && sourcedReply.Clauses![0].Text == "I heard at square: bad committed theft at square",
                $"Sourced reply double-prefixed announcement: {sourcedReply.Clauses![0].Text}");
            s.Save();
        }
        // Reopen triggers AffectBook.Restore and CoalitionsBook.Restore across announceDelivery events in social history.
        using (var s = EngineSession.Connect(mf, slot))
        {
            Require(s.AffectStatus(new("ada")).Actors.Single().VisibleCauses.Single(e => e.EventId == "aff-ann").Basis == "hearsay",
                "Affect replay across announceDelivery failed.");
            Require(s.CoalitionStatus(new(CoalitionId: "guild-1")).Breaches.Single(b => b.EventId == "br-hearsay").Basis == "hearsay",
                "Coalition replay across announceDelivery failed.");
        }
    }

    // Claude Failure Case #6 + 4,096 cap rollover + same-tick refusal.
    private static void CheckExpiredAndRolledOverAnnouncementsPersistAndRelay(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"ann-expire-{tag}.sim");
            var mf = new HostManifest(1, $"w-exp-{tag}", ["actorIds"], ["identity", "social"]) { Judgment = "exact", CheckpointEncoding = enc };
            using (var s = EngineSession.Connect(mf, slot))
            {
                Bind(s, "ada", "bob");
                s.AnnounceSocial(new("ann-short", 1, "square", "market", "open", "yes", LearnUntil: 5, Until: 50,
                    PresentActors: ["ada"]));
                // Advance social clock past LearnUntil=5 while Until=50 remains valid.
                s.RecordSocial(new("ping", 6, "bob", "see", Subject: "sky", Predicate: "color", Value: "blue", Until: 20));
                // Late repeat at original tick=1 is refused after LearnUntil dropped it.
                Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-short", 1, "square", "market", "open", "yes",
                    LearnUntil: 5, Until: 50, PresentActors: ["ada"])), "Invalid social event");
                s.Save();
            }
            // Verify checkpoint has no active Announcements after LearnUntil expired.
            var node = JsonNode.Parse(ReadPayloadJson(slot))!;
            Require(node["social"]?["announcements"] == null, "Expired learnable announcements should be omitted from saved JSON.");
            using (var s = EngineSession.Connect(mf, slot))
            {
                Require(s.RecordSocial(new("ada-bob-tell", 6, "ada", "tell", Other: "bob", Reference: "ann-short")),
                    "Prior recipient must still be able to tell expired-learnUntil announcement while Until > tick.");
            }
        }

        // 4,096 cap rollover across ticks vs same-tick refusal.
        string capSlot = Path.Combine(root, "ann-cap-4096.sim");
        var capMf = new HostManifest(1, "w-cap-4096", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(capMf, capSlot))
        {
            Bind(s, "ada", "bob");
            for (int i = 0; i < 4096; i++)
            {
                s.AnnounceSocial(new($"c-{i}", 1, "square", $"s-{i}", "state", "ok", LearnUntil: 100, Until: 200,
                    PresentActors: i == 0 ? ["ada"] : []));
            }
            // Same tick (1) when all 4096 are at tick == 1 -> throws!
            Reject<InvalidOperationException>(() => s.AnnounceSocial(new("c-over-same-tick", 1, "square", "s-over",
                "state", "ok", LearnUntil: 100, Until: 200, PresentActors: [])), "4096");
            // Advancing tick to 2 rolls off c-0 (Tick=1 < 2), allowing c-4096 cleanly.
            var nextRes = s.AnnounceSocial(new("c-4096", 2, "square", "s-next", "state", "ok", LearnUntil: 100, Until: 200,
                PresentActors: ["bob"]));
            Require(nextRes.Applied && nextRes.Delivered == 1, "Rollover on newer tick should drop oldest and succeed.");
            s.Save();
        }
        using (var s = EngineSession.Connect(capMf, capSlot))
        {
            // c-0 was delivered to ada before rollover and dropped from active announcements; ada can still tell c-0!
            Require(s.RecordSocial(new("tell-rolled", 2, "ada", "tell", Other: "bob", Reference: "c-0")),
                "Recipient of rolled-off announcement must still be able to tell it after reopen.");
        }
    }

    // Claude Failure Case #7 + late arrivals (walk + stopJourney) + same-site retractions.
    private static void CheckPresenceAtomicityLateArrivalsAndRetractions(string root)
    {
        // A. Behavior-disabled requires explicit presentActors and is atomic on any bad actor.
        string hSlot = Path.Combine(root, "ann-host.sim");
        var hMf = new HostManifest(1, "w-ann-host", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(hMf, hSlot))
        {
            Bind(s, "ada", "bob");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("no-list", 1, "square", "x", "y", "z", LearnUntil: 5)),
                "Explicit presentActors");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("bad-actor", 1, "square", "x", "y", "z", LearnUntil: 5,
                PresentActors: ["ada", "unknown-actor"])), "Unknown actor");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("dup-actor", 1, "square", "x", "y", "z", LearnUntil: 5,
                PresentActors: ["ada", "ada"])), "Duplicate actor");
            Require(s.ReadSocial(new("ada")).Reports.Length == 0, "Failed announce must leave zero deliveries.");
        }

        // B. Behavior-enabled auto-presence, walking exclusion, mid-walk + stopJourney arrivals, and retractions.
        string bSlot = Path.Combine(root, "ann-beh.sim");
        var bMf = new HostManifest(1, "w-ann-beh", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        using var sb = EngineSession.Connect(bMf, bSlot);
        Bind(sb, "atSquare", "walker", "stayer", "late", "stoppedGuy", "playerExternal");
        sb.DefineNeed(new("rest", 100, 1));
        sb.DefineResource(new("bed", 10));
        sb.DefineAction(new("sleep", 1, "bed", 1, 2, [new("rest", 60)]));
        foreach (string a in new[] { "atSquare", "stayer", "late" })
            sb.AddNeed(new(a, "rest", 100));
        sb.AddNeed(new("walker", "rest", 10));
        sb.AddNeed(new("stoppedGuy", "rest", 10));
        sb.SetupAutonomy(new([
            new("agora", ["road", "west"], ["b-sq"]),
            new("road", ["agora", "west"], []),
            new("west", ["agora", "road"], [])
        ], Execution: "mixed"));
        sb.SupplyTarget(new("b-sq", "bed", 5, 1));
        sb.EnrollActor(new("atSquare", "agora", Threshold: 80));
        sb.EnrollActor(new("stayer", "west", Threshold: 80));
        sb.EnrollActor(new("walker", "road", Threshold: 80));
        sb.EnrollActor(new("stoppedGuy", "west", Threshold: 80));
        sb.EnrollActor(new("late", "west", Threshold: 80));

        // Switch stoppedGuy to host executor BEFORE tick 0 so stoppedGuy enters a Walk step west -> agora without auto-completing.
        var exInit = sb.ReadExecution(new("stoppedGuy"));
        string sid = exInit.SessionId;
        sb.SetExecutor(new(sid, "stoppedGuy", "host", exInit.Revision!.Value + 1, exInit.Batch, exInit.Turns!.Value));

        // Start walker (road -> agora, sim) and stoppedGuy (west -> agora, host) at tick 0.
        sb.AdvanceAutonomy(new(0, 10, 1) { SessionId = sid });
        // Wrong enrolled actor in presentActors (stayer is at "west", or walker is in motion!) must fail atomically with ZERO deliveries:
        Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-elsewhere", 0, "agora", "gate", "state", "open",
            LearnUntil: 10, PresentActors: ["atSquare", "stayer"])), "not present");
        Require(sb.ReadSocial(new("atSquare")).Reports.Length == 0, "Atomic failure must not deliver to atSquare.");

        // Auto-presence (PresentActors = null) delivers ONLY to atSquare (not walker in transit, not stayer at west, not non-enrolled playerExternal).
        var resAuto = sb.AnnounceSocial(new("ann-sq", 0, "agora", "gate", "state", "open", LearnUntil: 8, Until: 25));
        Require(resAuto.Applied && resAuto.Recipients.SequenceEqual(["atSquare"]),
            $"Expected only [atSquare], got [{string.Join(",", resAuto.Recipients)}]");

        // Same announcement with explicit presentActors including non-enrolled playerExternal works at tick 0 on ann-sq-ext.
        var resExt = sb.AnnounceSocial(new("ann-sq-ext", 0, "agora", "bell", "ring", "loud", LearnUntil: 8, Until: 25,
            PresentActors: ["atSquare", "playerExternal"]));
        Require(resExt.Applied && resExt.Recipients.SequenceEqual(["atSquare", "playerExternal"]),
            "Explicit presentActors must allow non-enrolled bound actors alongside co-located enrolled actors.");

        // Advance to tick 1: walker finishes road -> agora and automatically learns ann-sq & ann-sq-ext!
        sb.AdvanceAutonomy(new(1, 20, 2) { SessionId = sid });
        var walkerReports = sb.ReadSocial(new("walker")).Reports;
        Require(walkerReports.Any(r => r.Origin == "ann-sq") && walkerReports.Any(r => r.Origin == "ann-sq-ext"),
            "Walker arriving at agora at tick 1 (< LearnUntil 8) must auto-learn active site announcements.");
        // Exact replay of ann-sq at tick 1 after walker arrived must stay idempotent even though recipients moved!
        var replaySq = sb.AnnounceSocial(new("ann-sq", 0, "agora", "gate", "state", "open", LearnUntil: 8, Until: 25));
        Require(!replaySq.Applied && replaySq.Delivered == 0 && replaySq.Recipients.Length == 0,
            "Exact replay of ann-sq should return Applied=false with 0 deliveries.");
        // Explicit learnAnnouncements after auto-learn is idempotent (0 new deliveries).
        Require(sb.LearnAnnouncements(new("walker", "agora", 1)).Delivered == 0,
            "Duplicate learnAnnouncements should deliver 0 new reports.");

        // Issue a same-site retraction of ann-sq at tick 1 (LearnUntil = 10):
        // Non-holder (late) must NOT receive retraction; holders (atSquare & walker) DO retract; wrong site rejected; double retract rejected!
        Reject<ArgumentException>(() => sb.AnnounceSocial(new("ret-wrong-site", 1, "west", LearnUntil: 10) { Retracts = "ann-sq" }),
            "Invalid social event");
        var retRes = sb.AnnounceSocial(new("ret-ann-sq", 1, "agora", LearnUntil: 10) { Retracts = "ann-sq" });
        Require(retRes.Applied && retRes.Recipients.Contains("atSquare") && retRes.Recipients.Contains("walker") &&
                !retRes.Recipients.Contains("playerExternal"),
            "Retraction should hit co-located holders (atSquare, walker) only.");
        Reject<ArgumentException>(() => sb.AnnounceSocial(new("ret-double", 1, "agora", LearnUntil: 10) { Retracts = "ann-sq" }),
            "Invalid social event");

        // Announce at road at tick 1 and verify StopJourney on stoppedGuy's west -> agora trip (stopping at road) auto-learns ann-stop!
        sb.AnnounceSocial(new("ann-stop", 1, "road", "bridge", "state", "safe", LearnUntil: 10, Until: 30));
        var execStop = sb.ReadExecution(new("stoppedGuy"));
        if (execStop.Step is { ActionId: null, Destination: "agora" } stepStop)
        {
            sb.StopJourney(new("w-ann-beh", "stop-1", "stoppedGuy", execStop.Revision!.Value, stepStop.Token,
                "west", "agora", "road", execStop.Tick, 0, "interrupted", SessionId: execStop.SessionId));
            Require(sb.ReadSocial(new("stoppedGuy")).Reports.Any(r => r.Origin == "ann-stop"),
                "stopJourney at road should auto-learn ann-stop.");
        }
        else
        {
            throw new Exception($"Expected stoppedGuy to be walking to agora at tick 1, got Step={execStop.Step?.ActionId}/{execStop.Step?.Destination}.");
        }
    }

    // Claude Failure Case #8 + tamper tests.
    private static void CheckLegacyByteParityAndTamperResistance(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            byte[] RunLegacy(string file)
            {
                string slot = Path.Combine(root, file);
                var mf = new HostManifest(1, $"w-leg-{tag}", ["actorIds", "witnesses"], ["identity", "memory", "social", "retrieval"])
                { Judgment = "exact", CheckpointEncoding = enc };
                using var s = EngineSession.Connect(mf, slot);
                Bind(s, "ada", "bob");
                s.RecordSocial(new("s1", 1, "ada", "see", Subject: "mill", Predicate: "status", Value: "open", Until: 20));
                s.RecordSocial(new("t1", 1, "ada", "tell", Other: "bob", Reference: "s1"));
                _ = s.ReadSocial(new("bob"));
                _ = s.CompileContext(new("bob", "mill status", 1));
                s.Save();
                return File.ReadAllBytes(slot);
            }
            var a = RunLegacy($"leg-a-{tag}.sim");
            var b = RunLegacy($"leg-b-{tag}.sim");
            Require(a.AsSpan().SequenceEqual(b), $"Legacy {tag} bytes diverged.");
            // Verify zero Announcements serialized in JSON payload.
            Require(JsonNode.Parse(ReadPayloadJson(Path.Combine(root, $"leg-a-{tag}.sim")))!["social"]?["announcements"] == null,
                "Legacy save must omit announcements field.");
        }

        // Retraction tell relay + returning-holder test in host mode:
        string rSlot = Path.Combine(root, "ret-relay.sim");
        var rMf = new HostManifest(1, "w-ret-relay", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var sr = EngineSession.Connect(rMf, rSlot))
        {
            Bind(sr, "ada", "bob", "carl", "lateNeverHeard");
            sr.AnnounceSocial(new("ann-r", 1, "square", "well", "water", "tainted", LearnUntil: 5, Until: 30,
                PresentActors: ["ada", "bob"]));
            // ada tells carl while away; bob did not move -> later at tick 2 carl holds ann-r, bob holds ann-r, lateNeverHeard does not.
            Require(sr.RecordSocial(new("tell-carl", 2, "ada", "tell", Other: "carl", Reference: "ann-r")), "Tell ann-r failed.");
            // Retraction at square while bob is away; ada receives it immediately; lateNeverHeard gets nothing.
            var retR = sr.AnnounceSocial(new("ret-r", 3, "square", LearnUntil: 10,
                PresentActors: ["ada", "lateNeverHeard"]) { Retracts = "ann-r" });
            Require(retR.Delivered == 1 && retR.Recipients.SequenceEqual(["ada"]),
                "Retraction should only deliver to holders present at announcement.");
            // Returning holder bob calls learnAnnouncements at square at tick 4 (< 10) -> learns retraction!
            var learnBob = sr.LearnAnnouncements(new("bob", "square", 4));
            Require(learnBob.Delivered == 1 && learnBob.AnnouncementIds.SequenceEqual(["ret-r"]),
                "Returning holder bob must learn retraction via learnAnnouncements.");
            Require(sr.ReadSocial(new("bob")).Beliefs.Length == 0, "Retracted ann-r must leave bob's beliefs.");
            // carl (never returned) still holds ann-r until ada relays ret-r via tell!
            Require(sr.ReadSocial(new("carl")).Beliefs.Length == 1, "Non-returning carl must still hold ann-r until told.");
            Require(sr.RecordSocial(new("ada-tell-ret", 4, "ada", "tell", Other: "carl", Reference: "ret-r")),
                "Relaying retraction via tell to holder carl failed.");
            Require(sr.ReadSocial(new("carl")).Beliefs.Length == 0, "carl's belief must retract after tell.");
            // Telling ret-r to lateNeverHeard (never heard ann-r) is refused!
            Reject<ArgumentException>(() => sr.RecordSocial(new("bad-tell-ret", 4, "ada", "tell", Other: "lateNeverHeard", Reference: "ret-r")),
                "not heard");
        }

        // Tamper checks (both social enabled AND disabled!).
        string tSlot = Path.Combine(root, "ann-tamper.sim");
        var onMf = new HostManifest(1, "w-tamper", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        var offMf = new HostManifest(1, "w-tamper", [], []);
        using (var s = EngineSession.Connect(onMf, tSlot))
        {
            Bind(s, "ada", "bob");
            s.AnnounceSocial(new("ann-live", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["ada"]));
            s.Save();
        }
        string origJson = ReadPayloadJson(tSlot);

        void ExpectTamperRejected(Action<JsonNode> mutate)
        {
            var doc = JsonNode.Parse(origJson)!;
            mutate(doc);
            string bad = WriteSignedPlainFromJson(root, doc.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(onMf, bad); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offMf, bad); });
        }

        // 1. Expired LearnUntil inside Announcements (Tick=1 <= LearnUntil=1 -> invalid).
        ExpectTamperRejected(doc => doc["social"]!["announcements"]![0]!["learnUntil"] = 1);
        // 2. Null element in Announcements.
        ExpectTamperRejected(doc => doc["social"]!["announcements"]!.AsArray().Add(null));
        // 3. Duplicate announcement ID in Announcements.
        ExpectTamperRejected(doc =>
        {
            var dup = JsonNode.Parse(doc["social"]!["announcements"]![0]!.ToJsonString())!;
            doc["social"]!["announcements"]!.AsArray().Add(dup);
        });
        // 4. Forged delivery EventId.
        ExpectTamperRejected(doc => doc["social"]!["events"]![0]!["eventId"] = "forged-id");
        // 5. Delivery payload mismatch vs Announcements.
        ExpectTamperRejected(doc => doc["social"]!["announcements"]![0]!["value"] = "empty");
        // 6. Forged retraction delivery with non-null Text or forged OriginTick before observation/delivery.
        ExpectTamperRejected(doc =>
        {
            var ev = JsonNode.Parse(doc["social"]!["events"]![0]!.ToJsonString())!;
            ev["retracts"] = "ann-live";
            ev["reference"] = "ret-fake";
            ev["eventId"] = "wrong";
            doc["social"]!["events"]!.AsArray()[0] = ev;
        });

        // 7. Finding 5 checks: forged Text on retraction, forged OriginTick predating delivery, duplicate active occurrence in events, and unsorted/duplicate PresentActors.
        string t5Slot = Path.Combine(root, "ann-tamper-5.sim");
        var t5Mf = new HostManifest(1, "w-tamper-5", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        var offT5Mf = new HostManifest(1, "w-tamper-5", [], []);
        using (var s5 = EngineSession.Connect(t5Mf, t5Slot))
        {
            Bind(s5, "ada", "bob");
            s5.AnnounceSocial(new("ann-t5", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["bob", "ada"]) { Occurrence = "occ-t5" });
            s5.LearnAnnouncements(new("ada", "square", 1)); // idempotent
            s5.Save();
        }
        string t5Json = ReadPayloadJson(t5Slot);
        void ExpectT5Rejected(Action<JsonNode> mutate)
        {
            var doc = JsonNode.Parse(t5Json)!;
            mutate(doc);
            string bad = WriteSignedPlainFromJson(root, doc.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(t5Mf, bad); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offT5Mf, bad); });
        }
        // Unsorted PresentActors in Announcements.
        ExpectT5Rejected(doc => doc["social"]!["announcements"]![0]!["presentActors"] = new JsonArray("bob", "ada"));
        // Duplicate PresentActors in Announcements.
        ExpectT5Rejected(doc => doc["social"]!["announcements"]![0]!["presentActors"] = new JsonArray("ada", "ada"));
        // Retraction whose Tick < MaxDeliveryTick of target.
        using (var sLate = EngineSession.Connect(t5Mf, Path.Combine(root, "ann-late-ret.sim")))
        {
            Bind(sLate, "ada", "bob");
            sLate.AnnounceSocial(new("ann-ld", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["ada"]));
            sLate.LearnAnnouncements(new("bob", "square", 3)); // delivery at tick 3 => MaxDeliveryTick = 3
            sLate.AnnounceSocial(new("ret-ld", 3, "square", LearnUntil: 20, PresentActors: ["ada"]) { Retracts = "ann-ld" });
            sLate.Save();
            string lateJson = ReadPayloadJson(Path.Combine(root, "ann-late-ret.sim"));
            // Forge retraction delivery OriginTick = 2 (< bob delivery tick 3) while removing active Announcements:
            var doc = JsonNode.Parse(lateJson)!;
            doc["social"]!["announcements"] = null;
            doc["social"]!["events"]![2]!["originTick"] = 2;
            string badLate = WriteSignedPlainFromJson(root, doc.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(t5Mf, badLate); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offT5Mf, badLate); });
            // Forge non-null text on retraction delivery event:
            var docTxt = JsonNode.Parse(lateJson)!;
            docTxt["social"]!["announcements"] = null;
            docTxt["social"]!["events"]![2]!["text"] = "forged retraction text";
            string badTxt = WriteSignedPlainFromJson(root, docTxt.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(t5Mf, badTxt); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offT5Mf, badTxt); });
        }
        // Duplicate active occurrence across two announceDelivery events for same actor in tampered checkpoint:
        string twoOccSlot = Path.Combine(root, "ann-tamper-occ2.sim");
        using (var so2 = EngineSession.Connect(t5Mf, twoOccSlot))
        {
            Bind(so2, "ada");
            so2.AnnounceSocial(new("ann-x1", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["ada"]));
            so2.AnnounceSocial(new("ann-x2", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["ada"]));
            so2.Save();
        }
        var docDupOcc = JsonNode.Parse(ReadPayloadJson(twoOccSlot))!;
        docDupOcc["social"]!["events"]![0]!["occurrence"] = "occ-tamper";
        docDupOcc["social"]!["events"]![1]!["occurrence"] = "occ-tamper";
        docDupOcc["social"]!["announcements"]![0]!["occurrence"] = "occ-tamper";
        docDupOcc["social"]!["announcements"]![1]!["occurrence"] = "occ-tamper";
        string badOcc = WriteSignedPlainFromJson(root, docDupOcc.ToJsonString());
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(t5Mf, badOcc); });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offT5Mf, badOcc); });

        // Retraction announcement in Announcements whose Retracts collides with an existing EventId ("see-1") must fail Restore.
        string retColSlot = Path.Combine(root, "ann-tamper-ret-col.sim");
        using (var src = EngineSession.Connect(t5Mf, retColSlot))
        {
            Bind(src, "ada", "bob");
            src.RecordSocial(new("see-1", 1, "ada", "see", Subject: "well", Predicate: "state", Value: "full", Until: 50));
            src.AnnounceSocial(new("ret-tpl", 1, "square", "well", "state", "full", LearnUntil: 20, Until: 50,
                PresentActors: ["bob"]));
            src.Save();
        }
        var docRetCol = JsonNode.Parse(ReadPayloadJson(retColSlot))!;
        docRetCol["social"]!["announcements"]!.AsArray().Add(new JsonObject
        {
            ["announcementId"] = "ret-fake-see",
            ["tick"] = 2,
            ["siteId"] = "square",
            ["subject"] = "well",
            ["predicate"] = "state",
            ["value"] = "full",
            ["learnUntil"] = 20,
            ["confidence"] = 80,
            ["retracts"] = "see-1"
        });
        string badRetCol = WriteSignedPlainFromJson(root, docRetCol.ToJsonString());
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(t5Mf, badRetCol); });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offT5Mf, badRetCol); });
    }

    // Findings 1 & 4: bidirectional EventId/AnnouncementId collision + PresentActors replay parity.
    private static void CheckEventIdCollisionAndPresentActorsReplay(string root)
    {
        string slot = Path.Combine(root, "id-pa.sim");
        var mf = new HostManifest(1, "w-id-pa", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "ada", "bob", "carl");
            // Direction 1: AnnounceSocial first -> RecordSocial with same ID refused cleanly!
            s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: ["bob", "ada"]));
            Reject<ArgumentException>(() => s.RecordSocial(new("shared-a", 1, "bob", "see", Subject: "sky",
                Predicate: "color", Value: "blue", Until: 30)), "Invalid social event");

            // Direction 2: RecordSocial first -> AnnounceSocial with same ID refused cleanly!
            s.RecordSocial(new("shared-b", 1, "bob", "see", Subject: "sky", Predicate: "color", Value: "blue", Until: 30));
            Reject<ArgumentException>(() => s.AnnounceSocial(new("shared-b", 1, "square", "bell", "ring", "loud",
                LearnUntil: 10, Until: 30, PresentActors: ["ada"])), "Invalid social event");

            // PresentActors replay: same set in different order is idempotent; different PresentActors throws conflicting replay!
            s.RecordSocial(new("adv-clock", 3, "carl", "see", Subject: "cloud", Predicate: "shape", Value: "flat", Until: 30));
            var okReplay = s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: ["ada", "bob"]));
            Require(!okReplay.Applied && okReplay.Delivered == 0, "Sorted PresentActors exact replay must succeed idempotently.");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open",
                LearnUntil: 10, Until: 30, PresentActors: ["ada"])), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open",
                LearnUntil: 10, Until: 30, PresentActors: ["ada", "carl"])), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open",
                LearnUntil: 10, Until: 30, PresentActors: [])), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("shared-a", 1, "square", "gate", "state", "open",
                LearnUntil: 10, Until: 30, PresentActors: null)), "Conflicting site announcement replay");
            s.Save();
        }
        using (var s = EngineSession.Connect(mf, slot))
        {
            Require(s.ReadSocial(new("ada")).Reports.Any(r => r.Origin == "shared-a"), "Reopen failed after collision guards.");
        }

        // Behavior null vs explicit PresentActors replay contrast.
        string bSlot = Path.Combine(root, "pa-beh.sim");
        var bMf = new HostManifest(1, "w-pa-beh", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        using var sb = EngineSession.Connect(bMf, bSlot);
        Bind(sb, "ada");
        sb.DefineNeed(new("rest", 100, 0));
        sb.SetupAutonomy(new([new("square", [], [])], Execution: "sim"));
        sb.AddNeed(new("ada", "rest", 100));
        sb.EnrollActor(new("ada", "square"));
        sb.AnnounceSocial(new("auto-pa", 0, "square", "gate", "state", "open", LearnUntil: 10, Until: 30));
        Require(!sb.AnnounceSocial(new("auto-pa", 0, "square", "gate", "state", "open", LearnUntil: 10, Until: 30)).Applied,
            "Behavior null PresentActors replay should stay idempotent.");
        Reject<ArgumentException>(() => sb.AnnounceSocial(new("auto-pa", 0, "square", "gate", "state", "open",
            LearnUntil: 10, Until: 30, PresentActors: ["ada"])), "Conflicting site announcement replay");
    }

    // Finding 2 (network courier relay preserves AnnouncementSite & Occurrence + retraction) + sustained exclusion gap.
    private static void CheckNetworkCourierRelayAndSustainedExclusion(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"net-courier-{tag}.sim");
            var mf = new HostManifest(1, $"w-net-{tag}", ["actorIds", "witnesses"],
                ["identity", "memory", "social", "network", "retrieval"]) { Judgment = "exact", CheckpointEncoding = enc };
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("h-ada", "ada", "unit", Capabilities: ["witness"]) { DisplayName = "Ada Display" });
                s.BindActor(new("h-bob", "bob", "unit", Capabilities: ["witness"]) { DisplayName = "Bob Display" });
                s.BindActor(new("h-carl", "carl", "unit", Capabilities: ["witness"]));
                s.BindActor(new("h-dan", "dan", "unit", Capabilities: ["witness"]));

                s.DefineSettlement(new("s-ada", 0, "ada"));
                s.DefineSettlement(new("s-inn", 0, "inn"));
                s.DefineRoute(new("r-out", 0, "road", "ada", "inn", 1, 1));
                s.DefineRoute(new("r-back", 0, "road-back", "inn", "ada", 1, 1));

                // Site announcement at site=="ada" with Occurrence sent via courier from dan -> bob.
                s.AnnounceSocial(new("ann-net", 0, "ada", "gate", "state", "closed", LearnUntil: 20, Until: 50,
                    PresentActors: ["dan"]) { Occurrence = "occ-net", Text = "west gate closed" });
                s.RecordSocial(new("ada-own-net", 0, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 50));
                Require(s.SendDelayedMessage(new("dm-1", 0, "dan", "bob", "ada", "inn", RouteId: "road", SourceEventId: "ann-net")),
                    "SendDelayedMessage for announcement failed.");
                var d1 = s.DeliverDelayedMessages(new("deliv-1", 1));
                Require(d1.DeliveredCount == 1, "Courier delivery of announcement failed.");

                // bob cannot expose actor "ada" using couriered site announcement, and relay keeps "ada" not "Ada Display".
                Reject<ArgumentException>(() => s.RecordSocial(new("exp-net", 1, "bob", "expose", Other: "ada",
                    Subject: "ada-own-net", Reference: "ann-net")), "Invalid social event");
                Require(s.RecordSocial(new("bob-carl-net", 1, "bob", "tell", Other: "carl", Reference: "ann-net")),
                    "Relay after courier delivery failed.");
                var carlCtx = s.CompileContext(new("carl", "west gate closed", 1, ListenerId: "ada"));
                var carlEv = carlCtx.Evidence.First(e => e.OriginId == "ann-net");
                Require(carlEv.Text.Contains("from ada)", StringComparison.Ordinal) &&
                        !carlEv.Text.Contains("Ada Display", StringComparison.Ordinal),
                    $"Courier-relayed announcement leaked actor DisplayName on site==actorId collision: {carlEv.Text}");

                // Duplicate occurrence via second courier to carl is cleanly suppressed without error or double report!
                Require(s.SendDelayedMessage(new("dm-dup", 1, "dan", "carl", "ada", "inn", RouteId: "road", SourceEventId: "ann-net")),
                    "SendDelayedMessage duplicate occurrence failed.");
                var d2 = s.DeliverDelayedMessages(new("deliv-2", 2));
                Require(d2.DeliveredCount == 0 && s.ReadSocial(new("carl")).Reports.Count(r => r.Occurrence == "occ-net") == 1,
                    "Courier duplicate occurrence should be skipped atomically.");

                // Same-site retraction hits courier recipient cleanly (both via AnnounceSocial & LearnAnnouncements) without crashing!
                var retNet = s.AnnounceSocial(new("ret-net", 3, "ada", LearnUntil: 20, PresentActors: ["dan"]) { Retracts = "ann-net" });
                Require(retNet.Applied && retNet.Recipients.SequenceEqual(["dan"]), "Retraction to dan failed.");
                var learnBob = s.LearnAnnouncements(new("bob", "ada", 3));
                Require(learnBob.Delivered == 1 && learnBob.AnnouncementIds.SequenceEqual(["ret-net"]) &&
                        s.ReadSocial(new("bob")).Beliefs.All(b => b.Subject != "gate"),
                    "Courier recipient must retract cleanly at site.");
                s.Save();
            }
            using (var s = EngineSession.Connect(mf, slot))
            {
                Require(s.ReadSocial(new("bob")).Beliefs.All(b => b.Subject != "gate"),
                    $"Network courier announcement/retraction reopen failed ({tag}).");
            }
        }

        // Sustained-occupancy exclusion in auto-presence and explicit presentActors.
        string susSlot = Path.Combine(root, "ann-sustained.sim");
        var susMf = new HostManifest(1, "w-ann-sus", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        using var ss = EngineSession.Connect(susMf, susSlot);
        Bind(ss, "busy", "free");
        ss.DefineNeed(new("energy", 100, 0));
        ss.DefineResource(new("slot", 10));
        ss.DefineAction(new("ping", 1, "slot", 1, 1, [new("energy", 5)]));
        ss.SupplyTarget(new("t1", "slot", 5, 1));
        ss.SetupAutonomy(new([new("hub", [], ["t1"])], Execution: "mixed"));
        ss.AddNeed(new("busy", "energy", 30));
        ss.AddNeed(new("free", "energy", 90));
        ss.EnrollActor(new("busy", "hub", 75));
        ss.EnrollActor(new("free", "hub", 75));
        ss.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
            [new("energy", 10)], TargetId: "t1"));
        string sid = ss.ReadExecution(new()).SessionId!;
        ss.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid });
        string occId = ss.SustainedActivityStatus(new("busy")).Active.Single().OccurrenceId;
        ss.ReportSustainedActivity(new(susMf.World, "sus-enter", "busy", occId, "rest", "entered", 0, Revision: 0, SessionId: sid));

        var resFree = ss.AnnounceSocial(new("ann-sus", 0, "hub", "bell", "ring", "clear", LearnUntil: 10, Until: 25));
        Require(resFree.Recipients.SequenceEqual(["free"]),
            $"Sustained-occupancy actor should be excluded from auto-presence; got [{string.Join(",", resFree.Recipients)}]");
        Reject<ArgumentException>(() => ss.AnnounceSocial(new("ann-sus-bad", 0, "hub", "bell", "ring", "loud",
            LearnUntil: 10, PresentActors: ["busy"])), "not present");
    }

    // Converse gap + Fork gap + FactualReplies Hops==1 siteId==actorId gap + Coalitions Restore tamper (Finding 3).
    private static void CheckConverseForkFactualHops1AndCoalitionsRestoreTamper(string root)
    {
        // 1. Converse relays announcements and skips duplicate active occurrences + Fork isolation.
        string cfSlot = Path.Combine(root, "conv-fork.sim");
        var cfMf = new HostManifest(1, "w-conv-fork", ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
            ["identity", "memory", "behavior", "social", "retrieval"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(cfMf, cfSlot))
        {
            s.BindActor(new("h-alice", "alice", "unit", Capabilities: ["witness"]));
            s.BindActor(new("h-bob", "bob", "unit", Capabilities: ["witness"]));
            s.BindActor(new("h-target", "target", "unit", Capabilities: ["witness"]));
            s.BindActor(new("h-ada", "ada", "unit", Capabilities: ["witness"]) { DisplayName = "Ada Display" });

            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("alice", "energy", 95));
            s.AddNeed(new("bob", "energy", 95));
            s.AddNeed(new("target", "energy", 74)); // wakes every tick for Converse
            s.AddNeed(new("ada", "energy", 95));
            s.SetupAutonomy(new([new("hub", [], [])], Execution: "sim"));
            foreach (string id in new[] { "alice", "bob", "target", "ada" })
            {
                s.EnrollActor(new(id, "hub"));
                s.RecordSocial(new($"talk-{id}", 0, id, "talk", Value: "on"));
            }

            // alice gets announcement with occ-conv plus standalone ann-conv-relay; bob gets firsthand see with occ-conv!
            s.AnnounceSocial(new("ann-conv", 0, "hub", "road", "pass", "open", LearnUntil: 10, Until: 50,
                PresentActors: ["alice"]) { Occurrence = "occ-conv" });
            s.AnnounceSocial(new("ann-conv-relay", 0, "hub", "canal", "lock", "clear", LearnUntil: 10, Until: 50,
                PresentActors: ["alice"]));
            s.RecordSocial(new("see-dup-conv", 0, "bob", "see", Subject: "road", Predicate: "pass", Value: "open", Until: 50)
            { Occurrence = "occ-conv" });
            s.AdvanceAutonomy(new(3, 64, 1));
            var targetReports = s.ReadSocial(new("target")).Reports;
            Require(targetReports.Any(r => r.Origin == "ann-conv-relay"),
                "Converse must relay active announcement (ann-conv-relay) to target.");
            var targetOccReports = targetReports.Where(r => r.Occurrence == "occ-conv").ToArray();
            Require(targetOccReports.Length == 1,
                $"Converse must deliver occ-conv once and skip duplicate occurrence; got {targetOccReports.Length}.");

            // Counterfactual Fork isolation with active announcements.
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 4, MaxTickAdvance: 5)))
            {
                long nowTick = s.ReadAutonomy(new()).Tick;
                var fkRes = fork.AnnounceSocial(new("ann-fk", nowTick, "hub", "tower", "light", "lit", LearnUntil: 10, Until: 50,
                    PresentActors: ["ada"]));
                Require(fkRes.Applied && fork.ReadSocial(new("ada")).Reports.Any(r => r.Origin == "ann-fk"),
                    "Fork announcement failed.");
            }
            Require(s.ReadSocial(new("ada")).Reports.All(r => r.Origin != "ann-fk"),
                "Fork announcement leaked into parent session.");
        }

        // FactualReplies (account, spoken, sourced) on Hops == 1 announcement where siteId == actorId ("ada" / "Ada Display"):
        string h1Slot = Path.Combine(root, "h1-ada-factual.sim");
        var h1Mf = new HostManifest(1, "w-h1-ada", ["actorIds", "witnesses"], ["identity", "memory", "social", "retrieval"]) { Judgment = "exact" };
        using (var sh = EngineSession.Connect(h1Mf, h1Slot))
        {
            sh.BindActor(new("h-ada", "ada", "unit", Capabilities: ["witness"]) { DisplayName = "Ada Display" });
            sh.BindActor(new("h-bob", "bob", "unit", Capabilities: ["witness"]));
            sh.BindActor(new("h-carl", "carl", "unit", Capabilities: ["witness"]));
            sh.AnnounceSocial(new("ann-h1-ada", 1, "ada", "gate", "state", "open", LearnUntil: 10, Until: 50,
                PresentActors: ["bob"]) { Text = "north gate open" });
            foreach (string pres in new[] { "account", "spoken", "sourced" })
            {
                var turn = sh.PrepareReply(new(new("bob", "north gate open", 1, ListenerId: "carl"), Presentation: pres));
                string jsonReply = pres == "sourced"
                    ? JsonSerializer.Serialize(new { outcome = "accounts", choices = new[] { 1 } })
                    : pres == "account"
                        ? JsonSerializer.Serialize(new { choice = 1 })
                        : JsonSerializer.Serialize(new { choice = 1, line = "I heard at ada: north gate open." });
                var res = sh.ResolveReply(new(turn.Turn, jsonReply));
                if (pres == "spoken")
                {
                    Require(res.Status == "needs-review", $"Expected needs-review for spoken reply, got {res.Status}/{res.Reason}.");
                    res = sh.ConfirmReply(new(turn.Turn, """{"supported":true,"quote":"north gate open"}"""));
                }
                string text = pres == "sourced" ? res.Clauses![0].Text : res.Text!;
                Require(!text.Contains("Ada Display", StringComparison.Ordinal) &&
                        text.Contains("I heard at ada: ", StringComparison.Ordinal) &&
                        text.IndexOf("I heard at ", StringComparison.Ordinal) == text.LastIndexOf("I heard at ", StringComparison.Ordinal),
                    $"FactualReplies ({pres}) failed Hops==1 site==actorId isolation: {text}");
            }
        }

        // 2. CoalitionsBook.Restore must reject tampered breach citing a retracted announcement (Finding 3).
        string refSlot = Path.Combine(root, "coal-ref.sim");
        string cSlot = Path.Combine(root, "coal-ret.sim");
        var cMf = new HostManifest(1, "w-coal-ret", ["actorIds"], ["identity", "social", "coalitions"]) { Judgment = "exact" };
        var offCMf = new HostManifest(1, "w-coal-ret", [], []);
        JsonNode templateBreach;
        using (var sr = EngineSession.Connect(cMf, refSlot))
        {
            Bind(sr, "ada", "bad");
            sr.AnnounceSocial(new("ann-c", 1, "square", "bad", "conduct", "theft", LearnUntil: 10, Until: 50, PresentActors: ["ada"]));
            sr.RecordSocial(new("ping-c", 2, "bad", "see", Subject: "sky", Predicate: "color", Value: "blue", Until: 30));
            sr.FormCoalition(new("cl-c", 2, "g1", "ada", "guild"));
            sr.DefineNorm(new("n-c", 2, "no-theft", "conduct", 10, 8, 2, "No theft", CoalitionId: "g1", ActorId: "ada"));
            sr.ReportNormBreach(new("br-tpl", 2, "no-theft", "ada", "bad", "ann-c"));
            sr.Save();
            templateBreach = JsonNode.Parse(ReadPayloadJson(refSlot))!["coalitions"]!["events"]!.AsArray().Last()!.DeepClone();
        }
        using (var sc = EngineSession.Connect(cMf, cSlot))
        {
            Bind(sc, "ada", "bad");
            sc.AnnounceSocial(new("ann-c", 1, "square", "bad", "conduct", "theft", LearnUntil: 10, Until: 50, PresentActors: ["ada"]));
            sc.AnnounceSocial(new("ret-c", 2, "square", LearnUntil: 10, PresentActors: ["ada"]) { Retracts = "ann-c" });
            sc.FormCoalition(new("cl-c", 2, "g1", "ada", "guild"));
            sc.DefineNorm(new("n-c", 2, "no-theft", "conduct", 10, 8, 2, "No theft", CoalitionId: "g1", ActorId: "ada"));
            Reject<ArgumentException>(() => sc.ReportNormBreach(new("br-live", 2, "no-theft", "ada", "bad", "ann-c")),
                "Observer holds no valid firsthand or attributed evidence");
            sc.Save();
        }
        var cDoc = JsonNode.Parse(ReadPayloadJson(cSlot))!;
        templateBreach["socialCount"] = 2; // after events[0]=ann-c and events[1]=ret-c
        cDoc["coalitions"]!["events"]!.AsArray().Add(templateBreach);
        string tamperedCoal = WriteSignedPlainFromJson(root, cDoc.ToJsonString());
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(cMf, tamperedCoal); });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offCMf, tamperedCoal); });
    }

    // Round 3 Challenger checks: parked 0-delivery announcements must still block RetireActor, PreviewSettlement, and PlanWorkshop.
    private static void CheckParkedSocialAnnouncementGuards(string root)
    {
        // 1. RetireActor guard with parked 0-delivery announcement and active EventId collision.
        string retSlot = Path.Combine(root, "parked-retire.sim");
        var retMf = new HostManifest(1, "w-ret-ann", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        var parkedRetMf = new HostManifest(1, "w-ret-ann", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(retMf, retSlot))
        {
            s.DefineNeed(new("rest", 100, 0));
            Bind(s, "ada");
            s.AddNeed(new("ada", "rest", 100));
            s.SetupAutonomy(new([new("square", [], [])], Execution: "host"));
            s.EnrollActor(new("ada", "square"));
            s.AnnounceSocial(new("ann-parked", 0, "square", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: []));
            s.Configure(parkedRetMf);
            Reject<InvalidOperationException>(() => s.RetireActor(new("w-ret-ann", "ret-1", "ada", 1, 0, 0, "done")),
                "Restore social context");
            s.Configure(retMf);
            Reject<InvalidOperationException>(() => s.RetireActor(new("w-ret-ann", "ann-parked", "ada", 1, 0, 0, "done")),
                "Restore social context");
        }

        // 2. PreviewSettlement and PlanWorkshop clock guards when social is parked at tick 5 with Events.Length == 0.
        string ecSlot = Path.Combine(root, "parked-ec.sim");
        var ecMf = new HostManifest(1, "w-ec-ann", ["actorIds", "accountIds", "openingBalances"],
            ["identity", "economy", "commerce", "social"]) { Judgment = "exact" };
        var parkedEcMf = new HostManifest(1, "w-ec-ann", ["actorIds", "accountIds", "openingBalances"],
            ["identity", "economy", "commerce"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(ecMf, ecSlot))
        {
            Bind(s, "ada");
            s.OpenAccount(new("ada", "coin", 100));
            s.AnnounceSocial(new("ann-clock", 5, "square", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: []));
            s.Configure(parkedEcMf);
            Reject<ArgumentException>(() => s.PreviewSettlement(new("set-1", "ada", 2, "equal", "court")),
                "shared tick");
            Reject<ArgumentException>(() => s.PlanWorkshop(new("wq-1", 2, "square", "bread")));
            s.Save();
        }
        using (var s = EngineSession.Connect(parkedEcMf, ecSlot))
        {
            Reject<ArgumentException>(() => s.PreviewSettlement(new("set-2", "ada", 2, "equal", "court")),
                "shared tick");
            Reject<ArgumentException>(() => s.PlanWorkshop(new("wq-2", 2, "square", "bread")));
        }
    }

    private static string ReadPayloadJson(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        string header = System.Text.Encoding.UTF8.GetString(raw, 0, nl + 1);
        int jsonOffset = nl + 1 + 32;
        byte[] payload = raw.AsSpan(jsonOffset).ToArray();
        if (header is "SocietySim.Host/B\n" or "SocietySim.Host/E\n")
        {
            using var ms = new MemoryStream(payload);
            using var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            br.CopyTo(outMs);
            payload = outMs.ToArray();
        }
        return System.Text.Encoding.UTF8.GetString(payload);
    }

    private static string WriteSignedPlainFromJson(string root, string json)
    {
        string path = Path.Combine(root, "tampered-" + Guid.NewGuid().ToString("N") + ".sim");
        byte[] header = "SocietySim.Host/1\n"u8.ToArray();
        byte[] payload = System.Text.Encoding.UTF8.GetBytes(json);
        byte[] hash = System.Security.Cryptography.SHA256.HashData(payload);
        using var fs = File.Create(path);
        fs.Write(header);
        fs.Write(hash);
        fs.Write(payload);
        return path;
    }
}
