#nullable enable
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class SocialSiteAnnouncementsContract
{
    private static string DeliveryEventId(string actorId, string announcementId) =>
        "exchange/" + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { actorId, "announce/" + announcementId })));

    private static void CheckReviewRegressionsAndMutations(string root)
    {
        CheckInstructPruneAndCollision(root);
        CheckSettleEstateAndDeliveryIdCollision(root);
        CheckInstructStudyOccurrenceAndExpiredDedup(root);
        CheckOccurrenceScalingAndSiteActorIsolation(root);
        CheckSustainedReleaseAutoLearn(root);
        CheckAllRemainingPlantedMutations(root);
        CheckInputLimitsTamperAndRetractedRepeat(root);
    }

    // Must-Fix #1 + #2 (part 1): instruct advances Tick so it must prune expired LearnUntil announcements,
    // and instruct must reject EventIds colliding with active announcements atomically without moving treasury coins.
    private static void CheckInstructPruneAndCollision(string root)
    {
        string slot = Path.Combine(root, "inst-prune-col.sim");
        var mf = new HostManifest(1, "w-inst-pc", ["actorIds", "witnesses", "accountIds", "openingBalances"],
            ["identity", "social", "economy", "institutions"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "teacher", "pupil", "voter");
            s.OpenAccount(new("teacher", "coin", 50));
            s.OpenAccount(new("pupil", "coin", 50));
            s.OpenAccount(new("treasury", "coin", 0));

            s.RecordSocial(new("g-f", 0, "teacher", "found", Subject: "acad"));
            s.RecordSocial(new("g-j1", 0, "pupil", "join", Subject: "acad"));
            s.RecordSocial(new("g-j2", 0, "voter", "join", Subject: "acad"));
            s.RecordSocial(new("g-s1", 0, "pupil", "support", Other: "teacher", Subject: "acad"));
            s.RecordSocial(new("g-s2", 0, "voter", "support", Other: "teacher", Subject: "acad"));
            s.Govern(new("c-ch", 0, "acad", "teacher", "charter", Site: "hall", Account: "treasury"));
            s.Govern(new("c-vol", 0, "acad", "teacher", "volunteer"));
            s.Govern(new("c-pay", 0, "acad", "pupil", "contribute", Amount: 20));

            s.RecordSocial(new("see-kiln", 1, "teacher", "see", Subject: "kiln", Predicate: "heat", Value: "steady", Until: 50));
            // Expiring learnUntil = 5 at tick 1; active long-lived announcement at tick 1 with learnUntil = 20.
            s.AnnounceSocial(new("ann-expiring", 1, "hall", "gate", "state", "open", LearnUntil: 5, Until: 30, PresentActors: ["voter"]));
            s.AnnounceSocial(new("ann-active-id", 1, "hall", "bell", "ring", "loud", LearnUntil: 20, Until: 40, PresentActors: []));

            // Instruct using an announcement ID must fail atomically before touching treasury/teacher balances.
            Reject<ArgumentException>(() => s.Govern(new("ann-active-id", 7, "acad", "teacher", "instruct", Site: "hall",
                Other: "teacher", Reference: "pupil", Amount: 5, Service: "craft") { Origin = "see-kiln" }),
                "Invalid social event");
            Require(s.Balance("treasury").Amount == 20 && s.Balance("teacher").Amount == 50,
                "Colliding instruct EventId must not move treasury funds.");

            // Succeeds with a clean ID at tick 7 (> LearnUntil 5): CommitInstruction must prune ann-expiring so reopen passes.
            Require(s.Govern(new("inst-at-7", 7, "acad", "teacher", "instruct", Site: "hall",
                Other: "teacher", Reference: "pupil", Amount: 5, Service: "craft") { Origin = "see-kiln" }),
                "Instruct at tick 7 failed.");
            s.Save();
        }
        using (var re = EngineSession.Connect(mf, slot))
        {
            Require(re.ReadSocial(new("pupil")).Reports.Any(r => r.Origin == "see-kiln"),
                "Save after instruct advancing past announcement LearnUntil failed to reopen cleanly.");
        }
    }

    // Must-Fix #2 (settleEstate) + Codex P2 (deliveryId colliding with active announcementId).
    private static void CheckSettleEstateAndDeliveryIdCollision(string root)
    {
        // A. settleEstate EventId colliding with an active announcement ID must fail BEFORE touching balances.
        string estSlot = Path.Combine(root, "estate-ann-col.sim");
        var estMf = new HostManifest(1, "w-est-col", ["actorIds", "accountIds", "openingBalances"],
            ["identity", "economy", "commerce", "social", "institutions"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(estMf, estSlot))
        {
            Bind(s, "peer", "owner", "heir");
            s.OpenAccount(new("peer", "coin", 0));
            s.OpenAccount(new("owner", "coin", 25));
            s.OpenAccount(new("heir", "coin", 25));
            s.OpenAccount(new("est-fund", "coin", 0));

            s.RecordSocial(new("soc-f", 0, "peer", "found", Subject: "g1"));
            s.RecordSocial(new("soc-j1", 0, "owner", "join", Subject: "g1"));
            s.RecordSocial(new("soc-j2", 0, "heir", "join", Subject: "g1"));
            s.RecordSocial(new("soc-v1", 0, "owner", "support", Subject: "g1", Other: "peer"));
            s.RecordSocial(new("soc-v2", 0, "heir", "support", Subject: "g1", Other: "peer"));
            s.Govern(new("civ-ch", 0, "g1", "peer", "charter", Site: "siteA", Account: "est-fund"));
            s.Govern(new("civ-dep", 0, "g1", "peer", "dependent", Other: "heir"));
            s.Govern(new("civ-nom", 0, "g1", "owner", "nominate", Other: "heir"));
            s.Govern(new("civ-mat", 0, "g1", "peer", "mature", Other: "heir"));
            s.Govern(new("civ-acc", 0, "g1", "heir", "acceptEstate", Other: "owner", Reference: "civ-nom"));

            s.AnnounceSocial(new("ann-estate-id", 1, "siteA", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: ["peer"]));

            Reject<ArgumentException>(() => s.Govern(new("ann-estate-id", 1, "g1", "owner", "settleEstate",
                Other: "heir", Reference: "civ-nom", Amount: 25)), "Conflicting receipt");
            Require(s.Balance("owner").Amount == 25 && s.Balance("heir").Amount == 25,
                $"Rejected settleEstate moved coins: owner={s.Balance("owner").Amount}, heir={s.Balance("heir").Amount}");

            Require(s.Govern(new("est-clean", 1, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 25)),
                "Clean settleEstate retry should succeed.");
            Require(s.Balance("owner").Amount == 0 && s.Balance("heir").Amount == 50,
                "Clean settleEstate did not settle estate balances.");
            s.Save();
        }
        using (var re = EngineSession.Connect(estMf, estSlot))
        {
            Require(re.Balance("heir").Amount == 50 && !re.ReadSocial(new("peer")).Beliefs.Any(b => b.Subject == "missing"),
                "Save after rejected+retried settleEstate failed to reopen cleanly.");
        }

        // B. Codex P2: zero-recipient announcement with ID == Fingerprint(ada, "announce/second")
        // must fail AnnounceSocial("second", presentActors: ["ada"]) and explicit LearnAnnouncements("ada", ...) atomically.
        string codexSlot = Path.Combine(root, "codex-p2-deliv.sim");
        var codexMf = new HostManifest(1, "w-codex-p2", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        string reservedForAdaSecond = DeliveryEventId("ada", "second");
        using (var s = EngineSession.Connect(codexMf, codexSlot))
        {
            Bind(s, "ada", "bob");
            s.AnnounceSocial(new(reservedForAdaSecond, 1, "square", "bell", "ring", "clear", LearnUntil: 10, Until: 30,
                PresentActors: []));
            s.AnnounceSocial(new("harmless-first", 1, "square", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: []));

            // Attempt AnnounceSocial("second", PresentActors: ["bob", "ada"]) -> must reject before delivering even to bob.
            Reject<ArgumentException>(() => s.AnnounceSocial(new("second", 2, "square", "mill", "status", "open",
                LearnUntil: 10, Until: 30, PresentActors: ["bob", "ada"])), "Invalid social event");
            Require(s.ReadSocial(new("bob")).Reports.Length == 0 && s.ReadSocial(new("ada")).Reports.Length == 0,
                "Codex P2 preflight failure leaked delivery to bob.");

            // Create "second" with 0 recipients, then explicit LearnAnnouncements("ada", "square", 2) must reject atomically
            // before delivering harmless-first or anything else!
            Require(s.AnnounceSocial(new("second", 2, "square", "mill", "status", "open",
                LearnUntil: 10, Until: 30, PresentActors: [])).Applied, "Zero-recipient second announcement failed.");
            Reject<ArgumentException>(() => s.LearnAnnouncements(new("ada", "square", 2)), "Invalid social event");
            Require(s.ReadSocial(new("ada")).Reports.Length == 0,
                "Explicit LearnAnnouncements must be atomic on delivery-ID collision (must not deliver harmless-first).");
            s.Save();
        }
        using (var re = EngineSession.Connect(codexMf, codexSlot))
        {
            Require(re.ReadSocial(new("ada")).Reports.Length == 0 && re.ReadSocial(new("bob")).Reports.Length == 0,
                "Codex P2 collision scenario failed to reopen.");
        }

        // C. Challenger Issue 1: same-site retraction unblocking a shared occurrence earlier in LearnAnnouncements batch
        // must still preflight the newly unblocked announcement's deliveryId atomically before mutating state!
        string retUnblockSlot = Path.Combine(root, "codex-p2-ret-unblock.sim");
        using (var s = EngineSession.Connect(codexMf, retUnblockSlot))
        {
            Bind(s, "ada");
            s.AnnounceSocial(new("orig-1", 1, "sq", "gate", "state", "open", LearnUntil: 20, Until: 50,
                PresentActors: ["ada"]) { Occurrence = "occ-1" });
            s.AnnounceSocial(new(DeliveryEventId("ada", "ann-2"), 2, "other", "bell", "ring", "loud",
                LearnUntil: 20, Until: 50, PresentActors: []));
            s.AnnounceSocial(new("ret-1", 2, "sq", LearnUntil: 20, PresentActors: []) { Retracts = "orig-1" });
            s.AnnounceSocial(new("ann-2", 2, "sq", "gate", "state", "open", LearnUntil: 20, Until: 50,
                PresentActors: []) { Occurrence = "occ-1" });

            Reject<ArgumentException>(() => s.LearnAnnouncements(new("ada", "sq", 3)), "Invalid social event");
            var view = s.ReadSocial(new("ada"));
            Require(view.Tick == 2 && view.Reports.Single().Origin == "orig-1",
                $"Same-batch retraction+occurrence collision must roll back atomically (tick={view.Tick}, count={view.Reports.Length}).");
            s.Save();
        }
        using (var re = EngineSession.Connect(codexMf, retUnblockSlot))
        {
            Require(re.ReadSocial(new("ada")).Reports.Single().Origin == "orig-1",
                "Retraction-unblock preflight collision reopen failed.");
        }

        // D. Cooperation.Next() skips colliding active announcement ID "mutual-event/0/0/0".
        string coopSlot = Path.Combine(root, "coop-ann-col.sim");
        var coopMf = new HostManifest(1, "w-coop-col",
            ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"],
            ["identity", "behavior", "social", "economy", "institutions", "cooperation"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(coopMf, coopSlot))
        {
            Bind(s, "c1", "c2", "c3");
            foreach (string c in new[] { "c1", "c2", "c3" })
                s.OpenAccount(new(c, "coin", 50));
            s.DefineNeed(new("energy", 100, 0));
            s.AddNeed(new("c1", "energy", 20));
            s.AddNeed(new("c2", "energy", 100));
            s.AddNeed(new("c3", "energy", 100));
            s.SetupAutonomy(new([new("hall", [], [])], Execution: "sim"));
            foreach (string c in new[] { "c1", "c2", "c3" })
                s.EnrollActor(new(c, "hall", Threshold: 80));

            s.AnnounceSocial(new("mutual-event/0/0/0", 0, "hall", "bell", "ring", "clear",
                LearnUntil: 20, Until: 40, PresentActors: []));
            s.SetCooperation(new("c1", "energy", 1, 10, 0, 10, 10, 10, 5));
            s.SetCooperation(new("c2", "energy", 1, 20, 0, 10, 10, 10, 5));
            s.SetCooperation(new("c3", "energy", 1, 50, 0, 10, 10, 10, 5));

            s.AdvanceAutonomy(new(2, 16, 1));
            var lastMeeting = s.ReadCooperation(new("c1")).Last;
            Require(lastMeeting?.Reason == "served" && !s.ReadSocial(new("c1")).Reports.Any(r => r.Origin == "mutual-event/0/0/0"),
                $"Cooperation should skip colliding announcement ID and serve aid cleanly (Reason={lastMeeting?.Reason}).");
            s.Save();
        }
        using (var re = EngineSession.Connect(coopMf, coopSlot))
        {
            Require(re.ReadCooperation(new("c1")).Last?.Reason == "served",
                "Cooperation save after skipping colliding announcement ID failed to reopen cleanly.");
        }
    }

    // Must-Fix #5 + #6 (expired occurrence must NOT block tell/Converse/courier/announce/learn/tellable/instruct/study).
    private static void CheckInstructStudyOccurrenceAndExpiredDedup(string root)
    {
        string slot = Path.Combine(root, "inst-study-occ.sim");
        var mf = new HostManifest(1, "w-is-occ", ["actorIds", "witnesses", "accountIds", "openingBalances"],
            ["identity", "social", "economy", "institutions"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "teacher", "pupilStudy", "pupilInst", "pupilWd", "peer");
            s.OpenAccount(new("teacher", "coin", 50));
            s.OpenAccount(new("pupilStudy", "coin", 50));
            s.OpenAccount(new("pupilInst", "coin", 50));
            s.OpenAccount(new("pupilWd", "coin", 50));
            s.OpenAccount(new("treasury", "coin", 0));

            s.RecordSocial(new("g-f", 0, "teacher", "found", Subject: "acad"));
            foreach (string m in new[] { "pupilStudy", "pupilInst", "pupilWd", "peer" })
            {
                s.RecordSocial(new($"g-j-{m}", 0, m, "join", Subject: "acad"));
                s.RecordSocial(new($"g-s-{m}", 0, m, "support", Other: "teacher", Subject: "acad"));
            }
            s.Govern(new("c-ch", 0, "acad", "teacher", "charter", Site: "hall", Account: "treasury"));
            s.Govern(new("c-vol", 0, "acad", "teacher", "volunteer"));
            s.Govern(new("c-pay", 0, "acad", "pupilStudy", "contribute", Amount: 30));

            // Teacher holds occ-shared (tick 2 > pupil firsthand tick 1); pupils hold prior witness reports at tick 1.
            s.RecordSocial(new("see-ps", 1, "pupilStudy", "see", Subject: "river", Predicate: "ford", Value: "safe", Until: 10)
            { Occurrence = "occ-shared" });
            s.RecordSocial(new("see-pi", 1, "pupilInst", "see", Subject: "river", Predicate: "ford", Value: "safe", Until: 10)
            { Occurrence = "occ-shared" });
            s.RecordSocial(new("see-pw", 1, "pupilWd", "see", Subject: "river", Predicate: "ford", Value: "safe", Until: 20)
            { Occurrence = "occ-shared" });
            s.RecordSocial(new("see-exp-peer", 1, "peer", "see", Subject: "ford2", Predicate: "depth", Value: "low", Until: 8)
            { Occurrence = "occ-exp2" });
            s.RecordSocial(new("see-teacher", 2, "teacher", "see", Subject: "river", Predicate: "ford", Value: "safe", Until: 40)
            { Occurrence = "occ-shared" });
            s.Govern(new("arch-occ", 2, "acad", "teacher", "archive", Reference: "see-teacher"));

            // While active (< tick 10): BOTH study and instruct reject duplicate occurrence atomically!
            Reject<ArgumentException>(() => s.Govern(new("study-dup", 5, "acad", "pupilStudy", "study", Reference: "arch-occ")),
                "Invalid social event");
            Reject<ArgumentException>(() => s.Govern(new("inst-dup", 5, "acad", "teacher", "instruct", Site: "hall",
                Other: "teacher", Reference: "pupilInst", Amount: 5, Service: "craft") { Origin = "see-teacher" }),
                "already has an active report for this occurrence");
            Require(s.Balance("treasury").Amount == 30 && s.Balance("teacher").Amount == 50,
                "Duplicate-occurrence instruct rejection must leave treasury and teacher balances unchanged.");

            // Withdraw see-pw on pupilWd at tick 6 -> instruct succeeds immediately without double-voting!
            Require(s.RecordSocial(new("wd-pw", 6, "pupilWd", "withdraw", Reference: "see-pw")), "withdraw see-pw failed.");
            Require(s.Govern(new("inst-after-wd", 6, "acad", "teacher", "instruct", Site: "hall",
                Other: "teacher", Reference: "pupilWd", Amount: 5, Service: "craft") { Origin = "see-teacher" }),
                "instruct should succeed after pupil withdrew prior occurrence report.");

            // Advance to tick 10 (see-ps and see-pi expired): tellable, tell, study, instruct, announceSocial & learnAnnouncements all work!
            Require(s.ReadTellable(new("teacher", "pupilStudy", AsOfTick: 10)).Reports.Any(r => r.Origin == "see-teacher"),
                "socialTellable must allow relaying after listener's previous occurrence report expired.");
            Require(s.Govern(new("study-after-exp", 10, "acad", "pupilStudy", "study", Reference: "arch-occ")),
                "study should succeed once prior occurrence report expired.");
            Require(s.Govern(new("inst-after-exp", 10, "acad", "teacher", "instruct", Site: "hall",
                Other: "teacher", Reference: "pupilInst", Amount: 5, Service: "craft") { Origin = "see-teacher" }),
                "instruct should succeed once prior occurrence report expired.");
            Require(s.ReadSocial(new("pupilInst")).Beliefs.Single(b => b.Subject == "river").Sources == 1,
                "Expired prior occurrence + new lesson must count as 1 active supporter.");

            // Expired occurrence allows AnnounceSocial and explicit LearnAnnouncements + courier delivery.
            Require(s.AnnounceSocial(new("ann-after-exp", 10, "hall", "ford2", "depth", "low", LearnUntil: 20, Until: 30,
                PresentActors: ["peer"]) { Occurrence = "occ-exp2" }).Delivered == 1,
                "AnnounceSocial must deliver after prior occurrence report expired.");
            Require(s.RecordSocial(new("tell-after-exp", 10, "teacher", "tell", Other: "peer", Reference: "see-teacher")),
                "tell failed after teacher occurrence check.");
            s.Save();
        }
        using (var re = EngineSession.Connect(mf, slot))
        {
            Require(re.ReadSocial(new("pupilStudy")).Reports.Any(r => r.Origin == "see-teacher") &&
                    re.ReadSocial(new("pupilInst")).Reports.Any(r => r.Origin == "see-teacher"),
                "instruct/study occurrence test failed reopen.");
        }

        // Expired occurrence on Converse & courier.
        string convSlot = Path.Combine(root, "occ-exp-conv-courier.sim");
        var convMf = new HostManifest(1, "w-occ-exp-cc", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social", "network"]) { Judgment = "exact" };
        using (var sc = EngineSession.Connect(convMf, convSlot))
        {
            Bind(sc, "speaker", "listener", "courierDest");
            sc.DefineNeed(new("energy", 100, 0));
            sc.AddNeed(new("speaker", "energy", 95));
            sc.AddNeed(new("listener", "energy", 74));
            sc.SetupAutonomy(new([new("hub", [], [])], Execution: "sim"));
            foreach (string a in new[] { "speaker", "listener" })
            {
                sc.EnrollActor(new(a, "hub"));
                sc.RecordSocial(new($"talk-{a}", 0, a, "talk", Value: "on"));
            }
            sc.DefineSettlement(new("s-hub", 0, "hub"));
            sc.DefineSettlement(new("s-out", 0, "outpost"));
            sc.DefineRoute(new("r-out", 0, "road", "hub", "outpost", 1, 1));

            sc.RecordSocial(new("obs-long", 0, "speaker", "see", Subject: "pass", Predicate: "ice", Value: "clear", Until: 80)
            { Occurrence = "occ-fade" });
            sc.RecordSocial(new("obs-exp-l", 0, "listener", "see", Subject: "pass", Predicate: "ice", Value: "clear", Until: 2)
            { Occurrence = "occ-fade" });
            sc.RecordSocial(new("obs-exp-c", 0, "courierDest", "see", Subject: "pass", Predicate: "ice", Value: "clear", Until: 3)
            { Occurrence = "occ-fade" });
            sc.AdvanceAutonomy(new(5, 64, 1)); // advances to tick 5 so obs-exp-l expires at tick 2 and Converse relays obs-long
            Require(sc.ReadSocial(new("listener")).Reports.Any(r => r.Origin == "obs-long"),
                "Converse must relay obs-long once listener's prior occ-fade report expired.");

            long cTick = sc.ReadAutonomy(new()).Tick;
            Require(sc.SendDelayedMessage(new("dm-after-exp", cTick, "speaker", "courierDest", "hub", "outpost",
                RouteId: "road", SourceEventId: "obs-long")), "SendDelayedMessage failed.");
            sc.AdvanceAutonomy(new(cTick + 1, 64, 2));
            var deliv = sc.DeliverDelayedMessages(new("dlv-after-exp", cTick + 1));
            Require(deliv.DeliveredCount == 1 && sc.ReadSocial(new("courierDest")).Reports.Any(r => r.Origin == "obs-long"),
                "Courier must deliver obs-long once recipient's prior occ-fade report expired.");
        }
    }

    // Must-Fix #3 + Must-Fix #4 (parked validation on tampered save) + Must-Fix #6 (siteId==actorId Beliefs & KnowsActor isolation).
    private static void CheckOccurrenceScalingAndSiteActorIsolation(string root)
    {
        // A. O(1) occurrence & withdrawal indexes handle 2,000+ inbox items cleanly.
        string scaleSlot = Path.Combine(root, "occ-index-scale.sim");
        var scaleMf = new HostManifest(1, "w-occ-scale", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(scaleMf, scaleSlot))
        {
            Bind(s, "speaker", "listener", "other");
            for (int i = 0; i < 2000; i++)
                s.RecordSocial(new($"l-see-{i}", 1, "listener", "see", Subject: $"subj-{i}", Predicate: "state", Value: "ok", Until: 100));
            for (int i = 0; i < 300; i++)
                s.RecordSocial(new($"l-wd-{i}", 1, "listener", "withdraw", Reference: $"l-see-{i}"));

            s.RecordSocial(new("l-occ-act", 1, "listener", "see", Subject: "mill", Predicate: "work", Value: "idle", Until: 100)
            { Occurrence = "occ-live-idx" });
            s.RecordSocial(new("l-occ-wd", 1, "listener", "see", Subject: "kiln", Predicate: "work", Value: "hot", Until: 100)
            { Occurrence = "occ-wd-idx" });
            s.RecordSocial(new("l-wd-idx", 2, "listener", "withdraw", Reference: "l-occ-wd"));

            s.RecordSocial(new("s-dup", 2, "speaker", "see", Subject: "mill", Predicate: "work", Value: "idle", Until: 100)
            { Occurrence = "occ-live-idx" });
            s.RecordSocial(new("s-free", 2, "speaker", "see", Subject: "kiln", Predicate: "work", Value: "hot", Until: 100)
            { Occurrence = "occ-wd-idx" });

            var tView = s.ReadTellable(new("speaker", "listener", AsOfTick: 2));
            Require(tView.TotalEligible == 1 && tView.Reports.Single().Origin == "s-free",
                "With large inbox + withdrawals, Tellable must filter active occ and allow withdrawn occ cleanly.");
        }

        // B. siteId == actorId isolation in Beliefs & KnowsActor:
        string isoSlot = Path.Combine(root, "site-actor-beliefs.sim");
        var isoMf = new HostManifest(1, "w-sa-iso", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(isoMf, isoSlot))
        {
            Bind(s, "ada", "bob");
            // Announcement at site "ada" (Observer == "ada") about subject "market" must NOT credit bob with knowing actor "ada"!
            s.AnnounceSocial(new("ann-ada-site", 1, "ada", "market", "open", "yes", LearnUntil: 10, Until: 30,
                PresentActors: ["bob"]));
            var ctxDoesNotKnowAda = s.ReadSocial(new("bob")).Beliefs;
            Require(ctxDoesNotKnowAda.Single().Sources == 1, "Expected 1 belief from site ada.");
            Reject<ArgumentException>(() => s.RecordSocial(new("exp-ada", 1, "bob", "expose", Other: "ada",
                Subject: "missing", Reference: "ann-ada-site")), "Invalid social event");

            // Give "ada" a newer firsthand observation on "gate" (tick 2) AND an announcement at site "ada" on "gate" (tick 1)
            // with the same Value: without (AnnouncementSite != null, Observer) grouping, ada's own witness report would fold into 1 source;
            // with separate site vs actor sources, bob counts Sources == 2!
            s.AnnounceSocial(new("ann-ada-gate", 1, "ada", "gate", "state", "open", LearnUntil: 10, Until: 30,
                PresentActors: ["bob"]) { Confidence = 80 });
            s.RecordSocial(new("ada-own-gate", 2, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 30)
            { Confidence = 80 });
            s.RecordSocial(new("ada-tell-bob", 2, "ada", "tell", Other: "bob", Reference: "ada-own-gate"));

            // Also verify conflicting announcement at site "ada" does not override ada's own firsthand belief when ada holds both.
            s.AnnounceSocial(new("ann-ada-door-conflict", 2, "ada", "door", "state", "closed", LearnUntil: 10, Until: 30,
                PresentActors: ["bob"]) { Confidence = 60 });
            s.RecordSocial(new("ada-own-door", 2, "ada", "see", Subject: "door", Predicate: "state", Value: "open", Until: 30)
            { Confidence = 90 });
            s.LearnAnnouncements(new("ada", "ada", 2));

            var adaDoorBelief = s.ReadSocial(new("ada")).Beliefs.Single(b => b.Subject == "door");
            var bobGateBelief = s.ReadSocial(new("bob")).Beliefs.Single(b => b.Subject == "gate");
            Require(adaDoorBelief.Value == "open" && adaDoorBelief.Confidence == 90,
                "Actor own firsthand report must beat conflicting site announcement even when siteId == actorId.");
            Require(bobGateBelief.Value == "open" && bobGateBelief.Sources == 2,
                $"Expected 2 separate vote sources for site=='ada' + actor 'ada', got Value={bobGateBelief.Value}, Sources={bobGateBelief.Sources}.");
        }
    }

    // Worth-doing fix: sustained activity release (released + entryDenied) auto-learns learnable site announcements!
    private static void CheckSustainedReleaseAutoLearn(string root)
    {
        string slot = Path.Combine(root, "sus-rel-autolearn.sim");
        var mf = new HostManifest(1, "w-sus-rel", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mf, slot))
        {
            Bind(s, "sleeper", "deniedOne", "peer");
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("slot", 10));
            s.DefineAction(new("ping", 1, "slot", 1, 1, [new("energy", 5)]));
            s.SupplyTarget(new("t1", "slot", 5, 1));
            s.SetupAutonomy(new([new("hub", [], ["t1"])], Execution: "mixed"));
            s.AddNeed(new("sleeper", "energy", 30));
            s.AddNeed(new("deniedOne", "energy", 30));
            s.AddNeed(new("peer", "energy", 95));
            s.EnrollActor(new("sleeper", "hub", 75));
            s.EnrollActor(new("deniedOne", "hub", 75));
            s.EnrollActor(new("peer", "hub", 75));
            s.DefineSustainedActivity(new("rest", 1, "hub", IntervalTicks: 2, MinDuration: 2, MaxDuration: 20,
                [new("energy", 10)], TargetId: "t1"));

            string sid = s.ReadExecution(new()).SessionId!;
            s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid });
            string sleeperOcc = s.SustainedActivityStatus(new("sleeper")).Active.Single().OccurrenceId;
            string deniedOcc = s.SustainedActivityStatus(new("deniedOne")).Active.Single().OccurrenceId;

            s.ReportSustainedActivity(new(mf.World, "sr-enter", "sleeper", sleeperOcc, "rest", "entered", 0, Revision: 0, SessionId: sid));
            // Announce while sleeper is occupied and deniedOne is entering -> ONLY peer receives it now.
            var ann = s.AnnounceSocial(new("ann-wake", 0, "hub", "gate", "state", "open", LearnUntil: 10, Until: 30));
            Require(ann.Recipients.SequenceEqual(["peer"]),
                $"Only peer should receive during sustained occupancy/entering, got [{string.Join(",", ann.Recipients)}]");

            // entryDenied releases deniedOne -> deniedOne auto-learns ann-wake immediately!
            s.ReportSustainedActivity(new(mf.World, "sr-deny", "deniedOne", deniedOcc, "rest", "entryDenied", 0, Revision: 0, SessionId: sid)
            { Reason = "full" });
            Require(s.ReadSocial(new("deniedOne")).Reports.Any(r => r.Origin == "ann-wake"),
                "Actor released via entryDenied must auto-learn active site announcement.");

            // Advance to tick 2 and release sleeper -> sleeper auto-learns ann-wake automatically without calling LearnAnnouncements!
            s.AdvanceAutonomy(new(2, 16, 2) { SessionId = sid });
            s.ReportSustainedActivity(new(mf.World, "sr-rel", "sleeper", sleeperOcc, "rest", "released", 2, Elapsed: 2, Revision: 0, SessionId: sid));
            Require(s.ReadSocial(new("sleeper")).Reports.Any(r => r.Origin == "ann-wake"),
                "Actor finishing sustained activity must auto-learn active site announcement on release.");
            s.Save();
        }
        using (var re = EngineSession.Connect(mf, slot))
        {
            Require(re.ReadSocial(new("sleeper")).Reports.Any(r => r.Origin == "ann-wake") &&
                    re.ReadSocial(new("deniedOne")).Reports.Any(r => r.Origin == "ann-wake"),
                "Sustained-release auto-learned announcements did not persist on reopen.");
        }
    }

    // Must-Fix #6 comprehensive mutation suite: boundaries, presence, retractions, replay mismatches, tamper, and forging.
    private static void CheckAllRemainingPlantedMutations(string root)
    {
        // A. Forging announceDelivery + single-field replay mutations + learnUntil / until / cap / retraction content checks.
        string mutSlot = Path.Combine(root, "ann-mutations-host.sim");
        var mutMf = new HostManifest(1, "w-ann-mut", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        using (var s = EngineSession.Connect(mutMf, mutSlot))
        {
            Bind(s, "ada", "bob");
            // Forging announceDelivery through RecordSocial must fail.
            Reject<ArgumentException>(() => s.RecordSocial(new("forge-ad", 1, "ada", "announceDelivery",
                Subject: "gate", Predicate: "state", Value: "open", Reference: "ann-0")
                { Observer = "sq", Channel = "announcement", OriginTick = 1 }),
                "Invalid social event");

            // Bad learnUntil <= tick & until < learnUntil.
            Reject<ArgumentException>(() => s.AnnounceSocial(new("lu-eq", 5, "sq", "gate", "state", "open",
                LearnUntil: 5, Until: 20, PresentActors: ["ada"])), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("u-lt-lu", 5, "sq", "gate", "state", "open",
                LearnUntil: 10, Until: 9, PresentActors: ["ada"])), "Invalid social event");

            // Exact baseline announcement & retraction for single-field replay mutations.
            s.AnnounceSocial(new("ann-rep", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-rep" });
            s.AnnounceSocial(new("ret-rep", 5, "sq", LearnUntil: 15, Confidence: 80, PresentActors: ["ada"])
            { Retracts = "ann-rep" });

            // Cannot retract a retraction, nor pass any non-null content fields on a retraction.
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-of-ret", 5, "sq", LearnUntil: 20, PresentActors: ["ada"])
            { Retracts = "ret-rep" }), "Invalid social event");
            Require(s.AnnounceSocial(new("ann-extra", 5, "sq", "well", "depth", "low", LearnUntil: 20, PresentActors: [])).Applied,
                "Expected ann-extra announcement to succeed.");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-subj", 5, "sq", Subject: "well", LearnUntil: 20, PresentActors: [])
            { Retracts = "ann-extra" }), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-pred", 5, "sq", Predicate: "depth", LearnUntil: 20, PresentActors: [])
            { Retracts = "ann-extra" }), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-val", 5, "sq", Value: "low", LearnUntil: 20, PresentActors: [])
            { Retracts = "ann-extra" }), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-txt", 5, "sq", LearnUntil: 20, PresentActors: [])
            { Retracts = "ann-extra", Text = "bad" }), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-occ", 5, "sq", LearnUntil: 20, PresentActors: [])
            { Retracts = "ann-extra", Occurrence = "occ-bad" }), "Invalid social event");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-until", 5, "sq", LearnUntil: 20, Until: 25, PresentActors: [])
            { Retracts = "ann-extra" }), "Invalid social event");

            // All 11 single-field replay mismatches on ann-rep must throw conflicting replay!
            s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" });
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 6, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq2", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "door", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "lock", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "closed", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 13, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 31,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 76, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate changed", Occurrence = "occ-base" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["ada"]) { Text = "gate is open", Occurrence = "occ-other" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ann-base", 5, "sq", "gate", "state", "open", LearnUntil: 12, Until: 30,
                Confidence: 75, PresentActors: ["bob"]) { Text = "gate is open", Occurrence = "occ-base" }), "Conflicting site announcement replay");

            // Exact replay of retraction works; mutating learnUntil/confidence/site/tick on retraction throws.
            Require(!s.AnnounceSocial(new("ret-rep", 5, "sq", LearnUntil: 15, Confidence: 80, PresentActors: ["ada"])
            { Retracts = "ann-rep" }).Applied, "Exact retraction replay must return Applied=false.");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-rep", 5, "sq", LearnUntil: 16, Confidence: 80, PresentActors: ["ada"])
            { Retracts = "ann-rep" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-rep", 5, "sq", LearnUntil: 15, Confidence: 79, PresentActors: ["ada"])
            { Retracts = "ann-rep" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-rep", 5, "sq2", LearnUntil: 15, Confidence: 80, PresentActors: ["ada"])
            { Retracts = "ann-rep" }), "Conflicting site announcement replay");
            Reject<ArgumentException>(() => s.AnnounceSocial(new("ret-rep", 6, "sq", LearnUntil: 15, Confidence: 80, PresentActors: ["ada"])
            { Retracts = "ann-rep" }), "Conflicting site announcement replay");

            // learnUntil boundary: learnable at tick == 11 (LearnUntil - 1), NOT learnable at tick == 12 (LearnUntil == 12).
            s.AnnounceSocial(new("ann-bdy", 10, "sq-bdy", "well", "water", "pure", LearnUntil: 12, Until: 30, PresentActors: []));
            var bdy11 = s.LearnAnnouncements(new("bob", "sq-bdy", 11));
            Require(bdy11.Delivered == 1 && bdy11.AnnouncementIds.SequenceEqual(["ann-bdy"]),
                "Must be learnable at LearnUntil - 1.");
            Require(s.LearnAnnouncements(new("ada", "sq-bdy", 12)).Delivered == 0,
                "Must NOT be learnable at tick == LearnUntil.");

            // Retracted original + newcomers arriving afterward do NOT learn original.
            s.AnnounceSocial(new("ann-orig-new", 12, "sq-new", "fair", "day", "one", LearnUntil: 25, Until: 40, PresentActors: []));
            s.AnnounceSocial(new("ret-orig-new", 12, "sq-new", LearnUntil: 25, PresentActors: []) { Retracts = "ann-orig-new" });
            Require(s.LearnAnnouncements(new("bob", "sq-new", 13)).Delivered == 0,
                "Newcomer arriving after retraction must not learn original.");
        }

        // B. 4,096 cap: expired and retracted entries must NOT block new announcements on same tick; eviction removes oldest, keeps newest.
        string capSlot = Path.Combine(root, "ann-cap-expired-ret.sim");
        using (var s = EngineSession.Connect(mutMf, capSlot))
        {
            Bind(s, "ada", "bob");
            for (int i = 0; i < 4096; i++)
            {
                s.AnnounceSocial(new($"e-{i}", 1, "sq", $"sub-{i}", "p", "v",
                    LearnUntil: i < 10 ? 10 : 3, Until: 50, PresentActors: []));
            }
            // Retract e-0 at tick 2 (leaving 9 remaining from e-1..e-9 + 4086 expiring at 3 + 1 retraction).
            s.AnnounceSocial(new("ret-e0", 2, "sq", LearnUntil: 10, PresentActors: []) { Retracts = "e-0" });
            // At tick 3, all e-10..e-4095 have LearnUntil <= 3 so earliestLearnUntil triggers prune; 4086 slots are now free!
            for (int i = 0; i < 4086; i++)
                s.AnnounceSocial(new($"f-{i}", 3, "sq", $"fsub-{i}", "p", "v", LearnUntil: 20, Until: 50, PresentActors: []));

            // Now active entries = e-1..e-9 (9 at tick 1) + ret-e0 (1 at tick 2) + f-0..f-4085 (4086 at tick 3) = 4,096!
            // Advance to tick 4 and add f-over: oldest (e-1 at tick 1) rolls off while newest (f-4085 at tick 3) stays learnable!
            s.AnnounceSocial(new("f-over", 4, "sq", "last", "p", "v", LearnUntil: 20, Until: 50, PresentActors: []));
            var learned = s.LearnAnnouncements(new("ada", "sq", 4));
            Require(!learned.AnnouncementIds.Contains("e-1") && learned.AnnouncementIds.Contains("f-4085") &&
                    learned.AnnouncementIds.Contains("f-over"),
                "4096 overflow must evict oldest entry and preserve newest entry.");
        }

        // C. Behavior + Network presence edge cases: walking, wrong clock, unknown/retired site, wrong site, departed, in-transit.
        string behSlot = Path.Combine(root, "ann-beh-mut.sim");
        var behMf = new HostManifest(1, "w-ann-bmut", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "social", "network"]) { Judgment = "exact" };
        using (var sb = EngineSession.Connect(behMf, behSlot))
        {
            Bind(sb, "walker", "stayer", "departed", "transit", "dest");
            sb.DefineNeed(new("rest", 100, 1));
            sb.DefineResource(new("bed", 10));
            sb.DefineAction(new("sleep", 1, "bed", 1, 1, [new("rest", 20)]));
            sb.AddNeed(new("walker", "rest", 10));
            sb.AddNeed(new("stayer", "rest", 95));
            sb.AddNeed(new("departed", "rest", 95));
            sb.SetupAutonomy(new([
                new("here", ["there"], []),
                new("there", ["here"], ["b-there"]),
                new("oldSite", [], [])
            ], Execution: "host"));
            sb.SupplyTarget(new("b-there", "bed", 5, 1));
            sb.EnrollActor(new("walker", "here", 80));
            sb.EnrollActor(new("stayer", "here", 80));
            sb.EnrollActor(new("departed", "here", 80));
            sb.DefineSettlement(new("def-here", 0, "here"));
            sb.DefineSettlement(new("def-there", 0, "there"));
            sb.DefineRoute(new("r-ht", 0, "road", "here", "there", 1, 5));

            sb.AdvanceAutonomy(new(0, 8, 1)); // walker is walking here -> there
            sb.RetireActor(new("w-ann-bmut", "ret-dep", "departed", 1, 0, 0, "done"));
            sb.ReviseHabitat(new(1, "retire", "oldSite"));
            sb.DispatchCaravan(new("car-tr", 0, "cv-tr", "road", "here", "there", "transit"));

            // Wrong tick (!= behavior.Now == 0)
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-tick", 1, "here", "g", "s", "o", LearnUntil: 10, PresentActors: ["stayer"])),
                "shared behavior tick");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("stayer", "here", 1)), "shared behavior tick");
            // Unknown / retired sites
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("unk-site", 0, "no-such-site", "g", "s", "o", LearnUntil: 10, PresentActors: ["stayer"])),
                "Unknown or retired");
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("ret-site", 0, "oldSite", "g", "s", "o", LearnUntil: 10, PresentActors: ["stayer"])),
                "Unknown or retired");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("stayer", "oldSite", 0)), "Unknown or retired");
            // Walking actor, departed actor, in-transit actor, and actor at another site
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-walk", 0, "here", "g", "s", "o", LearnUntil: 10, PresentActors: ["walker"])),
                "not present");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("walker", "here", 0)), "not present");
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-dep", 0, "here", "g", "s", "o", LearnUntil: 10, PresentActors: ["departed"])),
                "Departed");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("departed", "here", 0)), "retired, migrated, or died");
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-trn", 0, "here", "g", "s", "o", LearnUntil: 10, PresentActors: ["transit"])),
                "In-transit");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("transit", "here", 0)), "In-transit");
            Reject<ArgumentException>(() => sb.AnnounceSocial(new("bad-other-site", 0, "there", "g", "s", "o", LearnUntil: 10, PresentActors: ["stayer"])),
                "not present");
            Reject<ArgumentException>(() => sb.LearnAnnouncements(new("stayer", "there", 0)), "not present");
        }

        // D. Tampered save checkpoints for every remaining field/shape mutation (tested with BOTH social ON and OFF!).
        string tSlot = Path.Combine(root, "ann-tamper-all.sim");
        var onMf = new HostManifest(1, "w-ann-tall", ["actorIds"], ["identity", "social"]) { Judgment = "exact" };
        var offMf = new HostManifest(1, "w-ann-tall", [], []);
        using (var s = EngineSession.Connect(onMf, tSlot))
        {
            Bind(s, "ada", "bob");
            s.AnnounceSocial(new("a1", 1, "sq", "well", "state", "full", LearnUntil: 20, Until: 50, Confidence: 80, PresentActors: ["ada"]));
            s.AnnounceSocial(new("a2", 2, "sq", "mill", "state", "open", LearnUntil: 20, Until: 50, Confidence: 80, PresentActors: ["bob"]));
            s.Save();
        }
        string baseJson = ReadPayloadJson(tSlot);
        void ExpectRejected(Action<JsonNode> mutate)
        {
            var doc = JsonNode.Parse(baseJson)!;
            mutate(doc);
            string bad = WriteSignedPlainFromJson(root, doc.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(onMf, bad); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offMf, bad); });
        }

        // 1. Out-of-order announcement ticks
        ExpectRejected(doc => doc["social"]!["announcements"]![1]!["tick"] = 0);
        // 2. Confidence 0 and 101
        ExpectRejected(doc => doc["social"]!["announcements"]![0]!["confidence"] = 0);
        ExpectRejected(doc => doc["social"]!["announcements"]![0]!["confidence"] = 101);
        // 3. Until < LearnUntil
        ExpectRejected(doc => doc["social"]!["announcements"]![0]!["until"] = 19);
        // 4. Unknown actor in PresentActors
        ExpectRejected(doc => doc["social"]!["announcements"]![0]!["presentActors"] = new JsonArray("ghost"));
        // 5. Empty array [] and 4,097-item array
        ExpectRejected(doc => doc["social"]!["announcements"] = new JsonArray());
        ExpectRejected(doc =>
        {
            var arr = doc["social"]!["announcements"]!.AsArray();
            for (int i = arr.Count; i < 4097; i++)
            {
                arr.Add(new JsonObject
                {
                    ["announcementId"] = $"pad-{i}",
                    ["tick"] = 2,
                    ["siteId"] = "sq",
                    ["subject"] = $"sub-{i}",
                    ["predicate"] = "p",
                    ["value"] = "v",
                    ["learnUntil"] = 20,
                    ["confidence"] = 80
                });
            }
        });
        // 6. Announcement ID colliding with existing events[0].EventId
        ExpectRejected(doc =>
        {
            string evId = doc["social"]!["events"]![0]!["eventId"]!.GetValue<string>();
            doc["social"]!["announcements"]!.AsArray().Add(new JsonObject
            {
                ["announcementId"] = evId,
                ["tick"] = 2,
                ["siteId"] = "sq",
                ["subject"] = "s",
                ["predicate"] = "p",
                ["value"] = "v",
                ["learnUntil"] = 20,
                ["confidence"] = 80
            });
        });
        // 7. Already-retracted active announcement left in Announcements alongside a retraction delivery event in Events
        string retTamperSlot = Path.Combine(root, "ann-tamper-retracted.sim");
        using (var sr = EngineSession.Connect(onMf, retTamperSlot))
        {
            Bind(sr, "ada");
            sr.AnnounceSocial(new("ar1", 1, "sq", "well", "state", "full", LearnUntil: 20, Until: 50, PresentActors: ["ada"]));
            sr.AnnounceSocial(new("rr1", 2, "sq", LearnUntil: 20, PresentActors: ["ada"]) { Retracts = "ar1" });
            sr.Save();
        }
        var docRetActive = JsonNode.Parse(ReadPayloadJson(retTamperSlot))!;
        docRetActive["social"]!["announcements"]!.AsArray().Insert(0, new JsonObject
        {
            ["announcementId"] = "ar1",
            ["tick"] = 1,
            ["siteId"] = "sq",
            ["subject"] = "well",
            ["predicate"] = "state",
            ["value"] = "full",
            ["learnUntil"] = 20,
            ["until"] = 50,
            ["confidence"] = 80
        });
        string badRetActive = WriteSignedPlainFromJson(root, docRetActive.ToJsonString());
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(onMf, badRetActive); });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offMf, badRetActive); });
    }

    private static void CheckInputLimitsTamperAndRetractedRepeat(string root)
    {
        var mf = new HostManifest(1, "w-ann-lim", ["actorIds", "witnesses"], ["identity", "social"]) { Judgment = "exact" };
        var offMf = new HostManifest(1, "w-ann-lim", [], []);
        string limSlot = Path.Combine(root, "ann-limits.sim");
        using (var s = EngineSession.Connect(mf, limSlot))
        {
            Bind(s, "ada", "bob", "carl");
            s.RecordSocial(new("see-1", 1, "ada", "see", Subject: "gate", Predicate: "state", Value: "open", Until: 50)
            {
                Occurrence = "occ-see"
            });

            // Input limits: text length, occurrence id bounds, tick/learnUntil ceiling, occurrence on tell, direct announceDelivery.
            Reject<ArgumentException>(() => s.AnnounceSocial(new("txt-len", 1, "sq", "gate", "state", "open",
                LearnUntil: 10, PresentActors: ["ada"]) { Text = new string('x', 513) }));
            Reject<ArgumentException>(() => s.AnnounceSocial(new("occ-blank", 1, "sq", "gate", "state", "open",
                LearnUntil: 10, PresentActors: ["ada"]) { Occurrence = "   " }));
            Reject<ArgumentException>(() => s.AnnounceSocial(new("occ-long", 1, "sq", "gate", "state", "open",
                LearnUntil: 10, PresentActors: ["ada"]) { Occurrence = new string('o', 257) }));
            Reject<ArgumentException>(() => s.AnnounceSocial(new("huge-tick", 1_000_000_000_001L, "sq", "gate", "state", "open",
                LearnUntil: 1_000_000_000_002L, PresentActors: [])));
            Reject<ArgumentException>(() => s.AnnounceSocial(new("huge-lu", 1, "sq", "gate", "state", "open",
                LearnUntil: 1_000_000_000_001L, PresentActors: [])));
            Reject<ArgumentException>(() => s.LearnAnnouncements(new("ada", "sq", 1_000_000_000_001L)));
            Reject<ArgumentException>(() => s.RecordSocial(new("tell-occ", 2, "ada", "tell", Other: "bob", Reference: "see-1")
            {
                Occurrence = "occ-tell"
            }));
            Reject<ArgumentException>(() => s.RecordSocial(new(DeliveryEventId("ada", "forged"), 2, "ada", "announceDelivery",
                Subject: "gate", Predicate: "state", Value: "open", Reference: "forged")
            {
                OriginTick = 1,
                Channel = "announcement",
                Observer = "sq"
            }));

            // Repeat after retraction: unseen retraction still turns forwarded repeat false ("honestError").
            Require(s.AnnounceSocial(new("a1", 2, "sq", "bridge", "state", "open",
                LearnUntil: 20, Until: 50, PresentActors: ["ada"])).Delivered == 1, "a1 setup failed.");
            Require(s.RecordSocial(new("tell-before", 2, "ada", "tell", Other: "bob", Reference: "a1")),
                "tell-before failed.");
            Require(s.ReadVeracity(new("tell-before")).Classification == "sincere",
                "Tell before retraction should be sincere.");

            Require(s.AnnounceSocial(new("r1", 3, "sq", LearnUntil: 20, PresentActors: []) { Retracts = "a1" }).Applied,
                "Retraction r1 failed.");
            Require(s.RecordSocial(new("tell-after", 4, "ada", "tell", Other: "carl", Reference: "a1")),
                "tell-after failed.");
            var verAfter = s.ReadVeracity(new("tell-after"));
            Require(verAfter.Classification == "honestError" && verAfter.Classification != "sincere",
                $"Expected retracted repeat to count as false (honestError), got {verAfter.Classification}.");
            s.Save();
        }
        using (var re = EngineSession.Connect(mf, limSlot))
        {
            var verRe = re.ReadVeracity(new("tell-after"));
            Require(verRe.Classification == "honestError",
                $"Expected reopened retracted repeat to remain false, got {verRe.Classification}.");
        }

        // Damaged saves: claims that don't fit + retraction without its announcement.
        string claimSlot = Path.Combine(root, "ann-tamper-claims.sim");
        using (var sc = EngineSession.Connect(mf, claimSlot))
        {
            Bind(sc, "ada");
            sc.AnnounceSocial(new("a-fit", 1, "sq", "well", "state", "full", LearnUntil: 30, Until: 50, PresentActors: ["ada"])
            {
                Occurrence = "occ-fit"
            });
            sc.AnnounceSocial(new("a-ret-target", 1, "sq", "mill", "state", "open", LearnUntil: 30, Until: 50, PresentActors: ["ada"]));
            sc.AnnounceSocial(new("ret-live", 2, "sq", LearnUntil: 30, PresentActors: []) { Retracts = "a-ret-target" });
            sc.Save();
        }
        string claimJson = ReadPayloadJson(claimSlot);
        void ExpectBadClaim(Action<JsonNode> mutate)
        {
            var doc = JsonNode.Parse(claimJson)!;
            mutate(doc);
            string bad = WriteSignedPlainFromJson(root, doc.ToJsonString());
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(mf, bad); });
            Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offMf, bad); });
        }

        // Claim doesn't fit: two announcements on same occurrence with different values.
        ExpectBadClaim(doc => doc["social"]!["announcements"]!.AsArray().Add(new JsonObject
        {
            ["announcementId"] = "a-clash",
            ["tick"] = 2,
            ["siteId"] = "sq",
            ["subject"] = "well",
            ["predicate"] = "state",
            ["value"] = "dry",
            ["learnUntil"] = 30,
            ["confidence"] = 80,
            ["occurrence"] = "occ-fit"
        }));
        // Claim doesn't fit: retraction carrying text or disagreeing value.
        ExpectBadClaim(doc => doc["social"]!["announcements"]![1]!["text"] = "extra text");
        ExpectBadClaim(doc => doc["social"]!["announcements"]![1]!["value"] = "shut");
        // Retraction without its announcement: retraction in announcements pointing to an existing non-announcement eventId.
        ExpectBadClaim(doc => doc["social"]!["announcements"]![1]!["retracts"] = doc["social"]!["events"]![0]!["eventId"]!.DeepClone());

        // Retraction without its announcement: retraction announceDelivery event in social.events with target delivery removed.
        string orphanRetSlot = Path.Combine(root, "ann-tamper-orphan-ret.sim");
        using (var so = EngineSession.Connect(mf, orphanRetSlot))
        {
            Bind(so, "ada");
            so.AnnounceSocial(new("orig", 1, "sq", "gate", "state", "open", LearnUntil: 20, Until: 50, PresentActors: ["ada"]));
            so.AnnounceSocial(new("ret", 2, "sq", LearnUntil: 20, PresentActors: ["ada"]) { Retracts = "orig" });
            so.Save();
        }
        var docOrphan = JsonNode.Parse(ReadPayloadJson(orphanRetSlot))!;
        var evs = docOrphan["social"]!["events"]!.AsArray();
        for (int i = evs.Count - 1; i >= 0; i--)
        {
            if (evs[i]!["reference"]?.GetValue<string>() == "orig")
                evs.RemoveAt(i);
        }
        string badOrphan = WriteSignedPlainFromJson(root, docOrphan.ToJsonString());
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(mf, badOrphan); });
        Reject<InvalidDataException>(() => { using var _ = EngineSession.Connect(offMf, badOrphan); });
    }
}
