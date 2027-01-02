#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class UpbringingContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action action, string? substring = null) where T : Exception
    {
        try
        {
            action();
        }
        catch (T ex)
        {
            if (substring != null && !ex.Message.Contains(substring, StringComparison.Ordinal))
                throw new Exception($"Expected '{substring}' in {typeof(T).Name}, got '{ex.Message}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name} ({substring ?? "any"}) was not thrown.");
    }

    private static UpbringingStageSpec[] DefaultStages(long childAt = 30, long adultAt = 120) =>
    [
        new("infant", 0, NeedsCare: true, CanWork: false, AllowedIntentKinds: []),
        new("child", childAt, NeedsCare: true, CanWork: false, AllowedIntentKinds: ["play", "watch", "learn"]),
        new("adult", adultAt, NeedsCare: false, CanWork: true, AllowedIntentKinds: [])
    ];

    private static UpbringingPolicyRequest DefaultPolicy(
        string eventId = "up-pol-1",
        long tick = 0,
        long gestation = 60,
        long cooldown = 20,
        long lossMem = 100,
        long childAt = 30,
        long adultAt = 120) =>
        new(
            eventId,
            tick,
            gestation,
            cooldown,
            lossMem,
            "adult",
            DefaultStages(childAt, adultAt),
            MinRoomReserve: 1,
            MinFoodReserve: 1,
            LaterThreshold: 350,
            NowThreshold: 650,
            AgreementThreshold: 550,
            MaxUnmetNeedForParenthood: 700,
            MinPartnerTrust: 40,
            MinPartnerAffinity: -10,
            PracticeCarryBps: 2500,
            MaxCarriedSkillLevel: 400,
            LearnedWeightBps: 4000,
            LikingWeightBps: 3500,
            SettlementLackWeightBps: 2500,
            DefaultDeclineThreshold: 300,
            SeedSalt: "salt-1");

    private static HostManifest SocialSkillsManifest(string world, string? encoding = null) =>
        new(1, world,
            ["actorIds", "witnesses", "accountIds", "openingBalances"],
            ["identity", "memory", "economy", "social", "affect", "skills"])
        {
            CheckpointEncoding = encoding
        };

    private static HostManifest FullManifest(string world, string? encoding = null) =>
        new(1, world,
            ["actorIds", "witnesses", "accountIds", "openingBalances", "placeIds", "goodIds", "opportunities", "actionOutcomes"],
            ["identity", "memory", "economy", "social", "affect", "skills", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    internal static void Check(string directory)
    {
        CheckUnusedSavesByteIdentical(directory);
        CheckWishDriversAndLosses(directory);
        CheckBehaviorNeedPressureAndInclinationIntegration(directory);
        CheckKinshipWaitCooldownAndReserves(directory);
        foreach (string? enc in new[] { null, "br1", "br2" })
            CheckFullLifecycleSaveJumpCarryoverAndTamper(directory, enc);
        CheckWorkRefusalsAcrossModules(directory);
        CheckCareGapsAndAdoption(directory);
        CheckForkConfigureAndDeterminism(directory);
        CheckRound1ChallengerRegressions(directory);
        Console.WriteLine("PASS: UpbringingContract (#412)");
    }

    private static void CheckUnusedSavesByteIdentical(string directory)
    {
        var mf = new HostManifest(1, "unused-upbringing", ["actorIds"], ["identity"]);
        string slotA = Path.Combine(directory, "unused-a.sim");
        string slotB = Path.Combine(directory, "unused-b.sim");
        foreach (string slot in new[] { slotA, slotB })
        {
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("a", "a", "person"));
            s.RecordLifecycle(new("s-a", 0, "a", "seed", Stage: "adult", NeedsCare: false, CanWork: true));
            s.Save();
        }
        Require(File.ReadAllBytes(slotA).SequenceEqual(File.ReadAllBytes(slotB)),
            "Identical non-upbringing sessions must emit identical bytes.");
        var doc = SaveEdits.Read(slotA);
        Require(!doc.ContainsKey("upbringing"), "Unused upbringing must omit upbringing section from checkpoint.");
    }

    private static void CheckWishDriversAndLosses(string directory)
    {
        string slot = Path.Combine(directory, "wishes.sim");
        var mf = SocialSkillsManifest("wishes");
        using var s = EngineSession.Connect(mf, slot);
        foreach (string actor in new[] { "ada", "ben", "kid", "mate" })
        {
            s.BindActor(new(actor, actor, "person", Capabilities: ["witness", "paidWork"]));
            s.OpenAccount(new(actor, "coin", 50));
        }
        s.RecordLifecycle(new("s-ada", 0, "ada", "seed", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-ben", 0, "ben", "seed", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-mate", 0, "mate", "seed", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("b-kid", 0, "kid", "birth", Stage: "child", GuardianId: "ada", HomeSite: "home", NeedsCare: true, CanWork: false));

        s.RecordHousehold(new("hh-f", 0, "hh1", "form", ActorId: "ada", Site: "home"));
        s.RecordHousehold(new("hh-j1", 0, "hh1", "join", ActorId: "ben"));
        s.RecordHousehold(new("hh-j2", 0, "hh1", "join", ActorId: "mate"));
        s.RecordHousehold(new("hh-j3", 0, "hh1", "join", ActorId: "kid"));

        // Rejected ConfigureUpbringing must NOT leak EventId!
        Reject<ArgumentException>(() => s.ConfigureUpbringing(DefaultPolicy(eventId: "bad-stages") with
        {
            Stages = [new("child", 0, true, false), new("adult", 0, false, true)]
        }));
        // Same EventId can be reused after rejection!
        Require(s.ConfigureUpbringing(DefaultPolicy(eventId: "bad-stages")),
            "Rejected eventId leaked before commit.");

        Require(s.SetKinship(new("kin-ada-kid", 0, "ada", "kid", "parent_child")), "Kinship parent_child failed.");
        Reject<ArgumentException>(() => s.SetKinship(new("kin-cycle", 0, "kid", "ada", "parent_child")),
            "ancestor cycle");

        s.ReportChildWishContext(new("wc-base", 0, HouseholdId: "hh1", ActorId: "ada", RoomReserve: 4, FoodReserve: 600,
            WarmthScore: 900, UnmetNeedPressure: 0, BaseWishOverride: 500));
        var warm = s.ChildWishStatus(new("ada", 5, "ben"));
        var cold = s.ChildWishStatus(new("ada", 5, "ben", RoomReserve: 4, FoodReserve: 50, WarmthScore: 100, UnmetNeedPressure: 800));
        Require(warm.Wish == "now" && warm.Score > cold.Score,
            $"Warm/fed wish ({warm.Score}/{warm.Wish}) must exceed cold/hungry ({cold.Score}/{cold.Wish}).");
        Require(cold.Wish == "none", $"Cold/hungry wish should drop to none, got {cold.Wish} ({cold.Score}).");
        Require(warm.Reasons.Any(r => r.Code == "warm_home") && warm.Reasons.Any(r => r.Code == "food_reserve"),
            "Readable warm reasons missing.");
        Require(cold.Reasons.Any(r => r.Code == "cold_home") && cold.Reasons.Any(r => r.Code == "unmet_need"),
            "Readable cold/hunger reasons missing.");

        // Ensure ChildWishStatus without partnerId picks adult partner "ben", not "kid" or "mate" erroneously blocking adult logic.
        s.RecordSocial(new("soc-quarrel", 6, "ada", "bond", "ben") { Trust = 15, Affinity = -80 });
        var quarreled = s.ChildWishStatus(new("ada", 7));
        Require(quarreled.Score < warm.Score && quarreled.Reasons.Any(r => r.Code == "low_partner_trust"),
            $"Quarrel must lower wish ({quarreled.Score} vs {warm.Score}).");

        // Housemate death (mate leaves hh1 right before death, standard host order!) lowers ada's wish cleanly.
        s.RecordHousehold(new("hh-l-mate", 10, "hh1", "leave", ActorId: "mate"));
        s.RecordLifecycle(new("d-mate", 10, "mate", "death", HomeSite: "home", Reason: "illness"));
        var afterMateLoss = s.ChildWishStatus(new("ada", 12, "ben"));
        Require(afterMateLoss.Reasons.Any(r => r.Code == "housemate_loss"),
            "Expected housemate_loss reason after co-member left household right before dying.");

        // Child death lowers ada's wish more via child_loss!
        s.RecordHousehold(new("hh-l-kid", 14, "hh1", "leave", ActorId: "kid"));
        s.RecordLifecycle(new("d-kid", 14, "kid", "death", HomeSite: "home", Reason: "accident"));
        var afterKidLoss = s.ChildWishStatus(new("ada", 15, "ben"));
        Require(afterKidLoss.Reasons.Any(r => r.Code == "child_loss"),
            "Expected child_loss reason after recorded child died.");

        // Both losses expire cleanly past LossMemoryTicks (=100).
        var recovered = s.ChildWishStatus(new("ada", 120, "ben"));
        Require(!recovered.Reasons.Any(r => r.Code is "child_loss" or "housemate_loss"),
            "Losses should expire after lossMemoryTicks.");

        // Observer leaving AFTER deceased left (within 24-tick grace) still gets housemate_loss (Minor #2).
        s.BindActor(new("obs2", "obs2", "person"));
        s.BindActor(new("mate2", "mate2", "person"));
        s.RecordLifecycle(new("s-obs2", 121, "obs2", "arrive", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-mate2", 121, "mate2", "arrive", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordHousehold(new("hh2-f", 121, "hh2", "form", ActorId: "obs2", Site: "home"));
        s.RecordHousehold(new("hh2-j", 121, "hh2", "join", ActorId: "mate2"));
        s.RecordHousehold(new("hh2-l-m2", 122, "hh2", "leave", ActorId: "mate2"));
        s.RecordHousehold(new("hh2-l-o2", 123, "hh2", "leave", ActorId: "obs2"));
        s.RecordLifecycle(new("d-mate2", 124, "mate2", "death", HomeSite: "home"));
        Require(s.ChildWishStatus(new("obs2", 125)).Reasons.Any(r => r.Code == "housemate_loss"),
            "Observer who left household right after deceased must still feel housemate_loss.");

        // 17th active modifier throws InvalidOperationException cleanly without leaking EventId (Minor #6).
        var mods16 = Enumerable.Range(0, 16)
            .Select(i => new WishEventModifier($"mod_{i:D2}", 5, $"m{i}"))
            .ToArray();
        Require(s.ReportChildWishContext(new("wc-mods16", 126, ActorId: "obs2", Modifiers: mods16)),
            "16 modifiers should fit cleanly.");
        Reject<InvalidOperationException>(() =>
            s.ReportChildWishContext(new("wc-mod17", 127, ActorId: "obs2", Modifiers: [new("mod_16", 5)])),
            "cap");
        Require(s.ReportChildWishContext(new("wc-mod17", 127, ActorId: "obs2", Modifiers: [new("mod_00", 10)])),
            "Rejected modifier cap eventId leaked.");
    }

    private static void CheckBehaviorNeedPressureAndInclinationIntegration(string directory)
    {
        string slot = Path.Combine(directory, "behavior-integration.sim");
        var mf = FullManifest("behavior-int");
        using var s = EngineSession.Connect(mf, slot);
        foreach (string actor in new[] { "ada", "ben" })
        {
            s.BindActor(new(actor, actor, "person", Capabilities: ["witness", "paidWork"]));
            s.OpenAccount(new(actor, "coin", 50));
        }
        s.RecordLifecycle(new("s-ada", 0, "ada", "seed", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-ben", 0, "ben", "seed", Stage: "adult", HomeSite: "home", NeedsCare: false, CanWork: true));
        s.RecordHousehold(new("hh-f", 0, "hh1", "form", ActorId: "ada", Site: "home"));
        s.RecordHousehold(new("hh-j", 0, "hh1", "join", ActorId: "ben"));
        s.RecordSocial(new("b-ab", 0, "ada", "bond", "ben") { Trust = 80, Affinity = 60 });
        s.RecordSocial(new("b-ba", 0, "ben", "bond", "ada") { Trust = 80, Affinity = 60 });
        s.ConfigureUpbringing(DefaultPolicy("pol-beh", 0));

        s.DefineNeed(new("hunger", 100, 0));
        s.AddNeed(new("ada", "hunger", 10));  // deficit = 90 => NeedPressurePct 900 (>= MaxUnmetNeedForParenthood 700)
        s.AddNeed(new("ben", "hunger", 100)); // deficit = 0
        s.SetupAutonomy(new([new("home", [], [])], Execution: "host"));
        s.EnrollActor(new("ada", "home"));
        s.EnrollActor(new("ben", "home"));

        s.ReportChildWishContext(new("wc-hh", 0, HouseholdId: "hh1", RoomReserve: 3, FoodReserve: 600, WarmthScore: 800));
        s.ReportChildWishContext(new("wc-a", 0, ActorId: "ada", BaseWishOverride: 750));
        s.ReportChildWishContext(new("wc-b", 0, ActorId: "ben", BaseWishOverride: 750));

        var hungryWish = s.ChildWishStatus(new("ada", 0, "ben"));
        var fedWish = s.ChildWishStatus(new("ben", 0, "ada"));
        Require(hungryWish.UnmetNeedPressure >= 900 &&
                hungryWish.Reasons.Any(r => r.Code == "unmet_need" && r.Source == "behavior") &&
                hungryWish.Score < fedWish.Score,
            $"Live behavior hunger deficit must suppress wish via source=behavior ({hungryWish.Score} vs {fedWish.Score}).");

        var prop = s.ProposeParenthood(new("p-hungry", 0, "ada", "ben"));
        Require(prop.Outcome == "wait" && prop.Proposer?.WaitCode == "unmet_need",
            $"Hungry actor must defer parenthood with unmet_need, got {prop.Outcome} / {prop.Proposer?.WaitCode}.");

        // Verify behavior.FamilyPreferenceBps via SetInclination directly shifts ChooseAdultWork liking & scores.
        WorkCandidate[] trades =
        [
            new("baker", "baking", SettlementDeficit: 500, MinSkillLevel: 0),
            new("carpenter", "carpentry", SettlementDeficit: 500, MinSkillLevel: 0)
        ];
        var before = s.ChooseAdultWork(new("ben", 0, trades));
        var winnerBefore = before.Ranked[0];
        var loserBefore = before.Ranked[1];
        Require(s.SetInclination(new("ben", loserBefore.SkillDomain, Affinity: 100, Revision: 1, Tick: 0, Source: "host")),
            "SetInclination boost failed.");
        Require(s.SetInclination(new("ben", winnerBefore.SkillDomain, Affinity: -100, Revision: 1, Tick: 0, Source: "host")),
            "SetInclination penalty failed.");
        var after = s.ChooseAdultWork(new("ben", 0, trades));
        var boostedAfter = after.Ranked.Single(r => r.SkillDomain == loserBefore.SkillDomain);
        var penalizedAfter = after.Ranked.Single(r => r.SkillDomain == winnerBefore.SkillDomain);
        Require(boostedAfter.LikingScore > loserBefore.LikingScore &&
                penalizedAfter.LikingScore < winnerBefore.LikingScore &&
                boostedAfter.Score > loserBefore.Score,
            "Inclinations must shift ChooseAdultWork liking scores.");
    }

    private static void CheckKinshipWaitCooldownAndReserves(string directory)
    {
        string slot = Path.Combine(directory, "decisions.sim");
        var mf = new HostManifest(1, "decisions", ["actorIds"], ["identity", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        foreach (string id in new[] { "mom", "dad", "childA", "childB", "cousinA", "aunt" })
            s.BindActor(new(id, id, "person"));
        foreach (string id in new[] { "mom", "dad", "childA", "childB", "aunt" })
            s.RecordLifecycle(new($"s-{id}", 0, id, "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
        s.BindActor(new("grandkid", "grandkid", "person"));
        s.RecordLifecycle(new("s-gk", 0, "grandkid", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));

        s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 50, cooldown: 25));
        s.SetKinship(new("k1", 0, "mom", "childA", "parent_child"));
        s.SetKinship(new("k2", 0, "mom", "childB", "parent_child"));
        s.SetKinship(new("k3", 0, "childA", "grandkid", "parent_child"));
        s.SetKinship(new("k4", 0, "mom", "aunt", "sibling"));

        s.RecordHousehold(new("hh-sib", 0, "hhsib", "form", ActorId: "childA", Site: "h"));
        s.RecordHousehold(new("hh-sib-j", 0, "hhsib", "join", ActorId: "childB"));
        s.RecordSocial(new("bond-sib", 0, "childA", "bond", "childB") { Trust = 90, Affinity = 80 });
        s.RecordSocial(new("bond-sib2", 0, "childB", "bond", "childA") { Trust = 90, Affinity = 80 });

        // Close relatives refused: half/full sibling!
        var sibRes = s.ProposeParenthood(new("prop-sib", 1, "childA", "childB", RoomReserve: 3, FoodReserve: 500));
        Require(sibRes.Outcome == "ineligible" && sibRes.IneligibleReason == "close_relatives:sibling",
            $"Expected sibling refusal, got {sibRes.Outcome} / {sibRes.IneligibleReason}.");

        // Aunt-niece refused!
        s.RecordHousehold(new("hh-sib-l", 1, "hhsib", "leave", ActorId: "childA"));
        s.RecordHousehold(new("hh-aunt", 1, "hhaunt", "form", ActorId: "aunt", Site: "h"));
        s.RecordHousehold(new("hh-aunt-j", 1, "hhaunt", "join", ActorId: "childA"));
        var auntRes = s.ProposeParenthood(new("prop-aunt", 1, "aunt", "childA", RoomReserve: 3, FoodReserve: 500));
        Require(auntRes.Outcome == "ineligible" && auntRes.IneligibleReason == "close_relatives:aunt_uncle",
            $"Expected aunt_uncle refusal, got {auntRes.Outcome} / {auntRes.IneligibleReason}.");

        // Grandparent-grandchild refused!
        s.RecordHousehold(new("hh-gp", 1, "hhgp", "form", ActorId: "mom", Site: "h"));
        s.RecordHousehold(new("hh-gp-j", 1, "hhgp", "join", ActorId: "grandkid"));
        var gpRes = s.ProposeParenthood(new("prop-gp", 1, "mom", "grandkid", RoomReserve: 3, FoodReserve: 500));
        Require(gpRes.Outcome == "ineligible" && gpRes.IneligibleReason == "close_relatives:grandparent_grandchild",
            $"Expected grandparent_grandchild refusal, got {gpRes.Outcome} / {gpRes.IneligibleReason}.");

        // Non-related couple ("dad" and "aunt"): test 0 room, 0 food, 1-partner wait, cooldown, then agreement!
        s.RecordHousehold(new("hh-aunt-l", 2, "hhaunt", "leave", ActorId: "aunt"));
        s.RecordHousehold(new("hh-couple", 2, "hhc", "form", ActorId: "dad", Site: "h"));
        s.RecordHousehold(new("hh-couple-j", 2, "hhc", "join", ActorId: "aunt"));
        s.RecordSocial(new("b-da", 2, "dad", "bond", "aunt") { Trust = 80, Affinity = 60 });
        s.RecordSocial(new("b-ad", 2, "aunt", "bond", "dad") { Trust = 80, Affinity = 60 });
        s.ReportChildWishContext(new("wc-dad", 2, ActorId: "dad", BaseWishOverride: 750));
        s.ReportChildWishContext(new("wc-aunt-low", 2, ActorId: "aunt", BaseWishOverride: 100));

        // Zero room / food -> wait!
        var noRoom = s.ProposeParenthood(new("p-noroom", 3, "dad", "aunt", RoomReserve: 0, FoodReserve: 500));
        Require(noRoom.Outcome == "wait" && noRoom.Proposer?.WaitCode == "no_room",
            $"Zero room must wait, got {noRoom.Outcome}.");
        s.Save();
        string refusalTamperSlot = Path.Combine(directory, "refusal-tamper.sim");
        File.Copy(slot, refusalTamperSlot, overwrite: true);
        SaveEdits.Refuse(mf, refusalTamperSlot, "Invalid pair refusal record", doc =>
        {
            doc["upbringing"]!["refusals"]![0]!["retryAfterTick"] = 999;
        });
        SaveEdits.Refuse(mf, refusalTamperSlot, "Invalid pair refusal record", doc =>
        {
            var r = doc["upbringing"]!["refusals"]![0]!.AsObject();
            r["tick"] = 10;
            r["retryAfterTick"] = 35;
        });
        SaveEdits.Refuse(mf, refusalTamperSlot, "Refusal list disagrees with replayed proposal history", doc =>
        {
            doc["upbringing"]!["refusals"]!.AsArray().Clear();
        });
        // Cooldown remembers wait (3 + 25 = 28)!
        var cd = s.ProposeParenthood(new("p-cd", 10, "aunt", "dad", RoomReserve: 3, FoodReserve: 500));
        Require(cd.Outcome == "cooldown" && cd.RetryAfterTick == 28 && cd.PriorRefusalEventId == "p-noroom",
            $"Expected cooldown until 28, got {cd.Outcome} / {cd.RetryAfterTick}.");
        // Replay returns Applied = false cleanly.
        Require(!s.ProposeParenthood(new("p-cd", 10, "aunt", "dad", RoomReserve: 3, FoodReserve: 500)).Applied,
            "Replay must return Applied=false.");

        // After cooldown (tick 28): dad wants now, aunt still says wait -> refused!
        var oneWait = s.ProposeParenthood(new("p-onewait", 28, "dad", "aunt", RoomReserve: 3, FoodReserve: 500));
        Require(oneWait.Outcome == "wait" && oneWait.Proposer?.Decision == "yes" && oneWait.Partner?.Decision == "wait",
            $"One adult waiting must prevent agreement: {oneWait.Outcome}.");

        // Zero food after next cooldown (28 + 25 = 53):
        s.ReportChildWishContext(new("wc-aunt-ok", 53, ActorId: "aunt", BaseWishOverride: 750));
        var noFood = s.ProposeParenthood(new("p-nofood", 53, "dad", "aunt", RoomReserve: 3, FoodReserve: 0));
        Require(noFood.Outcome == "wait" && noFood.Proposer?.WaitCode == "no_food_reserve",
            $"Zero food must wait, got {noFood.Outcome}.");

        // Past cooldown (53 + 25 = 78): both agree!
        var agreed = s.ProposeParenthood(new("p-ok", 78, "dad", "aunt", RoomReserve: 3, FoodReserve: 600,
            WarmthScore: 700, CarrierParentId: "aunt"));
        Require(agreed.Outcome == "agreed" && agreed.DueTick == 128 && agreed.ExpectancyId != null,
            $"Expected agreement due at 128, got {agreed.Outcome}.");

        // Point-in-time UpbringingStatus (Minor #4): historical AsOfTick=10 sees cleared tick-3 refusal; post-agreement AsOfTick=78 clears it.
        var histAt10 = s.UpbringingStatus(new(ActorId: "dad", AsOfTick: 10));
        Require(histAt10.Refusals.Length == 1 && histAt10.Refusals[0].LastEventId == "p-noroom",
            "Point-in-time query before agreement must surface historical refusal.");
        var histAt78 = s.UpbringingStatus(new(ActorId: "dad", AsOfTick: 78));
        Require(histAt78.Refusals.Length == 0,
            "Point-in-time query at/after agreement must clear historical refusal.");
    }

    private static void CheckFullLifecycleSaveJumpCarryoverAndTamper(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";
        string slot = Path.Combine(directory, $"life-{tag}.sim");
        var mf = SocialSkillsManifest($"up-{tag}", encoding);

        string expId;
        long dueTick;
        using (var s = EngineSession.Connect(mf, slot))
        {
            foreach (string a in new[] { "mom", "dad", "kid", "dupKid" })
            {
                s.BindActor(new(a, a, "person", Capabilities: ["witness", "paidWork"]));
                s.OpenAccount(new(a, "coin", 100));
            }
            s.RecordLifecycle(new("s-mom", 0, "mom", "seed", Stage: "adult", HomeSite: "cottage", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("s-dad", 0, "dad", "seed", Stage: "adult", HomeSite: "cottage", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hh-f", 0, "fam", "form", ActorId: "mom", Site: "cottage"));
            s.RecordHousehold(new("hh-j", 0, "fam", "join", ActorId: "dad"));
            s.RecordSocial(new("s-md", 0, "mom", "bond", "dad") { Trust = 85, Affinity = 75 });
            s.RecordSocial(new("s-dm", 0, "dad", "bond", "mom") { Trust = 85, Affinity = 75 });

            s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 50, cooldown: 15, childAt: 20, adultAt: 100));
            s.ReportChildWishContext(new("wc-fam", 5, HouseholdId: "fam", RoomReserve: 4, FoodReserve: 700, WarmthScore: 800));
            s.ReportChildWishContext(new("wc-m", 5, ActorId: "mom", BaseWishOverride: 750));
            s.ReportChildWishContext(new("wc-d", 5, ActorId: "dad", BaseWishOverride: 750));

            var prop = s.ProposeParenthood(new("prop-1", 10, "mom", "dad", CarrierParentId: "mom"));
            Require(prop.Outcome == "agreed" && prop.ExpectancyId != null && prop.DueTick == 60,
                $"Expected agreement due 60, got {prop.Outcome} / {prop.DueTick}.");
            expId = prop.ExpectancyId!;
            dueTick = prop.DueTick!.Value;

            // Cannot confirm birth before DueTick!
            Reject<InvalidOperationException>(() =>
                s.ConfirmUpbringingBirth(new("b-early", 50, expId, "kid", "mom")), "not due until tick 60");

            s.Save();
        }

        // Reopen between agreement and birth -> time jumps straight from 10 past DueTick (60) to 75 -> exactly one birth at dueTick 60!
        using (var s = EngineSession.Connect(mf, slot))
        {
            var adv = s.AdvanceUpbringing(new("adv-jump", 75));
            Require(adv.DueBirths.Length == 1 && adv.DueBirths[0].ExpectancyId == expId && adv.DueBirths[0].DueTick == 60,
                $"Expected single due birth at dueTick 60 after jump to 75, got count={adv.DueBirths.Length}.");

            var birth = s.ConfirmUpbringingBirth(new("birth-1", 75, expId, "kid", "mom", HomeSite: "cottage"));
            Require(birth.Applied && birth.BirthAnchorTick == 60 && birth.ConfirmedTick == 75 && birth.Stage == "infant",
                "Expected confirmed infant anchored at dueTick 60.");
            // Duplicate confirmation on same expectancy MUST fail; idempotent replay returns Applied=false.
            Require(!s.ConfirmUpbringingBirth(new("birth-1", 75, expId, "kid", "mom", HomeSite: "cottage")).Applied,
                "Idempotent birth confirmation failed.");
            Reject<InvalidOperationException>(() =>
                s.ConfirmUpbringingBirth(new("birth-dup", 75, expId, "dupKid", "mom")),
                "already produced child");

            // Check household join/record or infant stage intent restriction (infant allows []):
            var infIntents = s.OfferChildhoodIntents(new("kid", 75, [
                new("play-blocks", "play", "carpentry", BaseAppeal: 600),
                new("watch-forge", "watch", "smithing", BaseAppeal: 600)
            ]));
            Require(!infIntents.Eligible && infIntents.IneligibleReason == "no_intents_in_stage",
                "Infant stage has AllowedIntentKinds=[] so intents must stay closed.");

            // Check work/wages refused in OfferChildhoodIntents & RecordChildhoodPractice:
            Reject<ArgumentException>(() => s.OfferChildhoodIntents(new("kid", 75, [
                new("work-haul", "work", "hauling", Wage: 0)
            ])), "no work or wages");
            Reject<ArgumentException>(() => s.OfferChildhoodIntents(new("kid", 75, [
                new("paid-play", "play", "carpentry", Wage: 5)
            ])), "no work or wages");
            Reject<ArgumentException>(() => s.RecordChildhoodPractice(new("p-bad", 75, "kid", "learn", "c", 10, "carpentry")),
                "not enabled in stage 'infant'");

            // Time advances past child stage (60 + 20 = 80): AdvanceUpbringing emits StageDueNotice!
            var advChild = s.AdvanceUpbringing(new("adv-child", 85));
            Require(advChild.StageTransitions.Any(t => t.ChildActorId == "kid" && t.TargetStage == "child" && t.DueTick == 80 && !t.CanWork),
                "Expected host-timed stage notice for child stage due at tick 80.");
            s.RecordLifecycle(new("stg-kid-child", 85, "kid", "stage", Stage: "child", GuardianId: "mom", NeedsCare: true, CanWork: false));

            // Child receives unpaid play/watch/learn intents cleanly (and mom teaches smithing).
            s.SetStartingSkill(new("mom-smith", 85, "mom", "smithing", 600, "guild"));
            var intents = s.OfferChildhoodIntents(new("kid", 85, [
                new("play-wood", "play", "carpentry", BaseAppeal: 500),
                new("watch-smith", "watch", "smithing", "mom", BaseAppeal: 500),
                new("learn-smith", "learn", "smithing", "mom", BaseAppeal: 520)
            ]));
            Require(intents.Eligible && intents.Offers.Length == 3 && intents.Offers[0].ActivityId == "learn-smith",
                $"Expected eligible childhood intents led by learn-smith, got {intents.Offers.FirstOrDefault()?.ActivityId}.");

            // Adult cannot use RecordChildhoodPractice, nor can child practice with wage > 0 or kind='work'.
            Reject<ArgumentException>(() =>
                s.RecordChildhoodPractice(new("p-adult-no", 85, "mom", "learn", "learn-smith", 20, "smithing")),
                "canWork is false");
            Reject<ArgumentException>(() =>
                s.RecordChildhoodPractice(new("p-bad-wage", 85, "kid", "learn", "learn-smith", 10, "smithing", Wage: 1)),
                "no work or wages");
            Reject<ArgumentException>(() =>
                s.RecordChildhoodPractice(new("p-bad-work", 85, "kid", "work", "haul-ore", 10, "hauling")),
                "no work or wages");

            // Child practices smithing (200 total points) + small carpentry (40 points).
            for (int i = 0; i < 4; i++)
                Require(s.RecordChildhoodPractice(new($"pr-sm-{i}", 86 + i, "kid", "learn", "learn-smith", 50, "smithing", "mom")),
                    "Child smithing practice failed.");
            Require(s.RecordChildhoodPractice(new("pr-carp", 90, "kid", "play", "play-wood", 40, "carpentry")),
                "Child carpentry practice failed.");

            // Early adulthood before due (60 + 100 = 160) rejected!
            Reject<InvalidOperationException>(() =>
                s.ConfirmUpbringingAdulthood(new("ad-early", 150, "kid")), "reaches adulthood at tick 160");

            // Time advances to adulthood (160): AdvanceUpbringing emits StageDueNotice to adult!
            var advAdult = s.AdvanceUpbringing(new("adv-adult", 160));
            Require(advAdult.StageTransitions.Any(t => t.ChildActorId == "kid" && t.TargetStage == "adult" && t.DueTick == 160 && t.CanWork),
                "Expected adult stage notice due at tick 160.");

            // Confirm adulthood -> skill carryover (200 * 2500 / 10000 = 50 smithing, 40 * 2500 / 10000 = 10 carpentry) applied to SkillsBook + skills DeltaFeed!
            s.BeginDeltaFeed(new(Capacity: 64));
            var matured = s.ConfirmUpbringingAdulthood(new("ad-1", 160, "kid", ApplyToSkills: true, HomeSite: "cottage"));
            Require(matured.Applied && matured.Stage == "adult" &&
                    matured.CarriedSkills.Any(cs => cs.SkillDomain == "smithing" && cs.CarriedLevel == 50 && cs.AppliedToSkills) &&
                    matured.CarriedSkills.Any(cs => cs.SkillDomain == "carpentry" && cs.CarriedLevel == 10 && cs.AppliedToSkills),
                "Adulthood skill carryover missing from ConfirmUpbringingAdulthood.");
            var adDeltas = s.PollDeltas(new(0, 32));
            Require(adDeltas.Entries.Any(d => d.Category == "skills" && d.Kind == "setStartingSkill" && d.ActorId == "kid" && d.SubjectId == "smithing" && d.Amount == 50),
                "ConfirmUpbringingAdulthood carryover must emit skills setStartingSkill delta.");

            var kidSkills = s.SkillStatus(new("kid", "smithing")).Skills.Single();
            Require(kidSkills.Level == 50 && kidSkills.StartingSource == "upbringing:childhood_practice",
                $"Expected SkillsBook starting skill 50 from childhood practice, got {kidSkills.Level} / {kidSkills.StartingSource}.");

            // Choose adult work: smithing beats carpentry (more learned + higher deficit + practice familiarity).
            var work = s.ChooseAdultWork(new("kid", 160, [
                new("blacksmith", "smithing", SettlementDeficit: 600, MinSkillLevel: 40),
                new("carpenter", "carpentry", SettlementDeficit: 300, MinSkillLevel: 0)
            ], EventId: "wk-kid-1", RecordChoice: true));
            Require(!work.Declined && work.ChosenTradeId == "blacksmith",
                $"Expected blacksmith choice, got {work.ChosenTradeId ?? work.DeclineReason}.");

            // Adult may decline if minSkillLevel unmet or below decline threshold!
            var declineMin = s.ChooseAdultWork(new("kid", 160, [
                new("master_jeweler", "gemcraft", SettlementDeficit: 800, MinSkillLevel: 100)
            ]));
            Require(declineMin.Declined && declineMin.ChosenTradeId == null && declineMin.DeclineReason == "min_skill_unmet",
                $"Expected min_skill_unmet decline, got {declineMin.DeclineReason}.");

            var declineLow = s.ChooseAdultWork(new("kid", 160, [
                new("street_sweeper", "cleaning", SettlementDeficit: 0, MinSkillLevel: 0)
            ], DeclineThreshold: 950));
            Require(declineLow.Declined && declineLow.DeclineReason == "below_threshold",
                $"Expected below_threshold decline, got {declineLow.DeclineReason}.");

            s.Save();
        }

        // Verify persisted status & tamper rejections across plain/br1/br2!
        using (var reopened = EngineSession.Connect(mf, slot))
        {
            var st = reopened.UpbringingStatus(new(ActorId: "kid"));
            Require(st.Children.Length == 1 && st.Children[0].TotalPracticeSessions == 5 &&
                    st.WorkChoices.Length == 1 && st.WorkChoices[0].ChosenTradeId == "blacksmith",
                "Reloaded UpbringingStatus lost practice or work choice history.");
            // Point-in-time query before birth confirmation (tick 65 < 75) hides unborn child expectancy (Minor #4).
            Require(reopened.UpbringingStatus(new(ActorId: "kid", AsOfTick: 65)).Expectancies.Length == 0,
                "Point-in-time query before confirmedTick leaked expectancy via childActorId.");
        }

        SaveEdits.Refuse(mf, slot, "gestation timing", doc =>
        {
            doc["upbringing"]!["expectancies"]![0]!["dueTick"] = 99;
        });
        SaveEdits.Refuse(mf, slot, "practice domain breakdown", doc =>
        {
            doc["upbringing"]!["children"]![0]!["practiceByDomain"]![0]!["points"] = 999;
        });
        SaveEdits.Refuse(mf, slot, "kinship", doc =>
        {
            var arr = doc["upbringing"]!["kinship"]!.AsArray();
            arr.RemoveAt(arr.Count - 1);
        });
        SaveEdits.Refuse(mf, slot, "birth confirmation", doc =>
        {
            doc["upbringing"]!["birthConfirmations"]!.AsArray().Clear();
        });
        SaveEdits.Refuse(mf, slot, "ancestor cycle", doc =>
        {
            var arr = doc["upbringing"]!["kinship"]!.AsArray();
            arr.Add(JsonNode.Parse("""{"eventId":"tamper-cycle","tick":76,"actorA":"kid","actorB":"mom","kind":"parent_child"}""")!);
        });
        SaveEdits.Refuse(mf, slot, "strictly ascending startAfterTicks", doc =>
        {
            doc["upbringing"]!["policies"]![0]!["stages"]![1]!["startAfterTicks"] = 200;
        });
        if (encoding == null)
        {
            SaveEdits.Refuse(mf, slot, "Birth confirmation disagrees with lifecycle birth event", doc =>
            {
                foreach (var ev in doc["lifecycle"]!["events"]!.AsArray())
                    if ((string?)ev!["kind"] == "birth") ev["guardianId"] = "dad";
            });
            SaveEdits.Refuse(mf, slot, "Tampered carried skill values", doc =>
            {
                doc["upbringing"]!["adulthoodConfirmations"]![0]!["result"]!["carriedSkills"]![0]!["carriedLevel"] = 999;
            });
            SaveEdits.Refuse(mf, slot, "Applied carried skill disagrees with skills checkpoint", doc => doc.Remove("skills"));
            SaveEdits.Refuse(mf, slot, "Adulthood confirmation precedes configured maturity age", doc =>
            {
                doc["upbringing"]!["adulthoodConfirmations"]![0]!["result"]!["birthAnchorTick"] = 0;
            });
            SaveEdits.Refuse(mf, slot, "Confirmed birth missing child upbringing record", doc =>
            {
                doc["upbringing"]!["children"]!.AsArray().Clear();
            });
            SaveEdits.Refuse(mf, slot, "Invalid agreed parenthood proposal", doc =>
            {
                doc["upbringing"]!["proposals"]![0]!["result"]!["proposer"]!["decision"] = "wait";
            });
            SaveEdits.Refuse(mf, slot, "Expectancy disagrees with matching agreement proposal record", doc =>
            {
                doc["upbringing"]!["expectancies"]![0]!["householdId"] = "tampered-hh";
            });
            SaveEdits.Refuse(mf, slot, "Childhood practice violates actor lifecycle or stage rules", doc =>
            {
                // Infant stage at tick 75 does not permit "learn".
                doc["upbringing"]!["practices"]![0]!["request"]!["tick"] = 75;
            });
            SaveEdits.Refuse(mf, slot, "Work choice ranking disagrees with candidates", doc =>
            {
                doc["upbringing"]!["workChoices"]![0]!["result"]!["ranked"]![0]!["tradeId"] = "forged_trade";
            });
            SaveEdits.Refuse(mf, slot, "Tampered work choice candidate score", doc =>
            {
                doc["upbringing"]!["workChoices"]![0]!["result"]!["ranked"]![0]!["score"] = 777;
            });
            SaveEdits.Refuse(mf, slot, "Work choice ranking sort order tampered", doc =>
            {
                var ranked = doc["upbringing"]!["workChoices"]![0]!["result"]!["ranked"]!.AsArray();
                var first = ranked[0]!.DeepClone();
                ranked.RemoveAt(0);
                ranked.Add(first);
            });
            SaveEdits.Refuse(mf, slot, "Adult work choice recorded for non-adult or non-working actor", doc =>
            {
                // Tick 75 was infant stage for kid.
                doc["upbringing"]!["workChoices"]![0]!["request"]!["tick"] = 75;
                doc["upbringing"]!["workChoices"]![0]!["result"]!["tick"] = 75;
            });
            SaveEdits.Refuse(mf, slot, "Invalid cancelled expectancy notice in advance journal", doc =>
            {
                doc["upbringing"]!["advances"]![0]!["result"]!["cancelledExpectancyIds"]!.AsArray().Add("exp-fake");
            });
            SaveEdits.Refuse(mf, slot, "Household wish snapshot disagrees", doc =>
            {
                doc["upbringing"]!["householdStates"]![0]!["foodReserve"] = 999;
            });
            SaveEdits.Refuse(mf, slot, "Tampered work choice candidate score", doc =>
            {
                doc["upbringing"]!["workChoices"]![0]!["result"]!["ranked"]![0]!["learnedScore"] = 10;
            });
        }
    }

    private static void CheckWorkRefusalsAcrossModules(string directory)
    {
        string slot = Path.Combine(directory, "workrefusal.sim");
        var mf = FullManifest("workref");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("child", "child", "person", Capabilities: ["witness", "paidWork"]));
        s.BindActor(new("adult", "adult", "person", Capabilities: ["witness", "paidWork"]));
        s.OpenAccount(new("child", "coin", 50));
        s.OpenAccount(new("adult", "coin", 50));
        s.RecordLifecycle(new("s-a", 0, "adult", "seed", Stage: "adult", HomeSite: "shop", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("b-c", 0, "child", "birth", Stage: "child", GuardianId: "adult", HomeSite: "shop", NeedsCare: true, CanWork: false));

        s.DefineNeed(new("rest", 100, 0));
        s.DefineResource(new("bench", 10));
        s.AddNeed(new("child", "rest", 100));
        s.AddNeed(new("adult", "rest", 100));
        s.SupplyTarget(new("bench-1", "bench", 5, 1));
        s.DefineAction(new("work", 1, "bench", 1, 2, [new("rest", 5)]));
        s.SetupAutonomy(new([new("shop", [], ["bench-1"])], Execution: "host"));
        s.DefineProcedure(new("make_tool", 1, [new("step1", "raw", "done", 1) { Family = "craft" }]));
        s.EnrollActor(new("child", "shop"));
        s.EnrollActor(new("adult", "shop"));

        // Work order offered to child refused!
        Reject<ArgumentException>(() => s.OpenOrder(new("ord-c", "child", "item-c", 1, "raw", "make_tool", 1, "done", "shop", "guild", 50)),
            "work eligibility");
        // Transfer order to child refused!
        Require(s.OpenOrder(new("ord-a", "adult", "item-a", 1, "raw", "make_tool", 1, "done", "shop", "guild", 50)),
            "Adult order failed.");
        Reject<ArgumentException>(() => s.TransferOrder(new("ord-a", "adult", "child", "guild", 1)),
            "work eligibility");

        // Shortage claim by child refused!
        s.PostShortageOrder(new("t-kid", "ord-short", "item-s", 1, "raw", "make_tool", 1, "done", "shop", "guild", 50));
        Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-kid", "child", "guild", 1, 0)),
            "work eligibility");

        // Paid apprenticeship stipend for child refused, unpaid allowed!
        Reject<ArgumentException>(() =>
            s.StartApprenticeship(new("app-paid", 0, "app-1", "adult", "child", "smithing", "shop", 2, StipendPerShift: 5)),
            "wages");
        // Crew work assignment for child refused!
        s.CreateCrewProject(new("proj-1", 0, "bridge", "adult", "Bridge",
            [new("st1", "smithing", 0, "shop")]));
        Reject<ArgumentException>(() =>
            s.AssignCrewMember(new("crew-c", 0, "bridge", "st1", "child", "adult")),
            "work eligibility");

        // Unpaid apprenticeship still works for learning!
        Require(s.StartApprenticeship(new("app-free", 0, "app-free", "adult", "child", "smithing", "shop", 2, StipendPerShift: 0)),
            "Unpaid apprenticeship should be permitted.");
        // Reassigning apprenticeship master to a distinct child refused (Blocker #5)!
        s.BindActor(new("child2", "child2", "person", Capabilities: ["witness", "paidWork"]));
        s.RecordLifecycle(new("b-c2", 0, "child2", "birth", Stage: "child", GuardianId: "adult", HomeSite: "shop", NeedsCare: true, CanWork: false));
        Reject<ArgumentException>(() =>
            s.ManageApprenticeship(new("app-reass-child", 0, "app-free", "reassign", NewMasterId: "child2")),
            "work eligibility");

        // Workday, Commerce (applyWork), and Institutions (serve & instruct) also refuse children!
        var modMf = new HostManifest(1, "workref-mods",
            ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds"],
            ["identity", "economy", "social", "workday", "commerce", "institutions"]);
        using var sm = EngineSession.Connect(modMf, Path.Combine(directory, "workref-mods.sim"));
        sm.BindActor(new("adult", "adult", "person", Capabilities: ["paidWork"]));
        sm.BindActor(new("child", "child", "person", Capabilities: ["paidWork"]));
        sm.OpenAccount(new("adult", "coin", 50));
        sm.OpenAccount(new("child", "coin", 50));
        sm.OpenAccount(new("guild", "coin", 100));
        sm.RecordLifecycle(new("sm-a", 0, "adult", "seed", Stage: "adult", HomeSite: "shop", NeedsCare: false, CanWork: true));
        sm.RecordLifecycle(new("sm-c", 0, "child", "birth", Stage: "child", GuardianId: "adult", HomeSite: "shop", NeedsCare: true, CanWork: false));

        Reject<ArgumentException>(() => sm.SetUpWorkday(new(
            [new("child", "shop", "child")],
            [new("shop->stall", "shop", "stall", "plate", "guild", 2, 1, 1, 1, 1)])),
            "ineligible");

        Reject<ArgumentException>(() =>
            sm.Trade(new("tr-child", "applyWork", "child", 0, Other: "adult", Site: "shop", Good: "plate", Units: 1, Wage: 5)),
            "work eligibility");

        Reject<ArgumentException>(() =>
            sm.Govern(new("gov-child", 0, "council", "adult", "serve", Site: "shop", Other: "child", Amount: 5)),
            "work eligibility");
        Reject<ArgumentException>(() =>
            sm.Govern(new("gov-inst-child", 0, "council", "adult", "instruct", Site: "shop", Other: "child", Reference: "adult", Service: "craft", Amount: 5)),
            "work eligibility");
    }

    private static void CheckCareGapsAndAdoption(string directory)
    {
        string slot = Path.Combine(directory, "caregaps.sim");
        var mf = new HostManifest(1, "caregaps", ["actorIds"], ["identity", "social"]);
        using var s = EngineSession.Connect(mf, slot);
        foreach (string a in new[] { "mom", "dad", "aunt", "ward1", "ward2" })
            s.BindActor(new(a, a, "person"));

        s.ConfigureUpbringing(DefaultPolicy("pol", 0));
        s.RecordLifecycle(new("s-mom", 0, "mom", "seed", Stage: "adult", HomeSite: "farm", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-dad", 0, "dad", "seed", Stage: "adult", HomeSite: "farm", NeedsCare: false, CanWork: true));
        s.RecordLifecycle(new("s-aunt", 0, "aunt", "seed", Stage: "adult", HomeSite: "farm", NeedsCare: false, CanWork: true));

        // Family 1: mom guards ward1, dad is surviving co-parent in hh1.
        s.RecordHousehold(new("hh-1", 0, "hh1", "form", ActorId: "mom", Site: "farm"));
        s.RecordHousehold(new("hh-1-dad", 0, "hh1", "join", ActorId: "dad"));
        s.RecordLifecycle(new("b-w1", 0, "ward1", "birth", Stage: "child", GuardianId: "mom", HomeSite: "farm", NeedsCare: true, CanWork: false));
        s.SetKinship(new("k-m-w1", 0, "mom", "ward1", "parent_child"));
        s.SetKinship(new("k-d-w1", 0, "dad", "ward1", "parent_child"));

        // Family 2: aunt solely guards ward2 in hh2 with no other adult.
        s.RecordHousehold(new("hh-2", 0, "hh2", "form", ActorId: "aunt", Site: "farm"));
        s.RecordLifecycle(new("b-w2", 0, "ward2", "birth", Stage: "child", GuardianId: "aunt", HomeSite: "farm", NeedsCare: true, CanWork: false));

        // Guardian cannot migrate while still caring for dependent.
        Reject<InvalidOperationException>(() => s.RecordLifecycle(new("mig-mom", 1, "mom", "migrate")));

        // mom and aunt both die in tick 2 (leaving hh memberships first).
        s.RecordHousehold(new("lv-mom", 2, "hh1", "leave", ActorId: "mom"));
        s.RecordLifecycle(new("death-mom", 2, "mom", "death", HomeSite: "farm"));
        s.RecordHousehold(new("diss-aunt", 2, "hh2", "dissolve", ActorId: "aunt"));
        s.RecordLifecycle(new("death-aunt", 2, "aunt", "death", HomeSite: "farm"));

        var adv = s.AdvanceUpbringing(new("adv-gap", 2));
        var g1 = adv.CareGaps.Single(g => g.DependentId == "ward1");
        var g2 = adv.CareGaps.Single(g => g.DependentId == "ward2");
        Require(g1.Status == "reassign_recommended" && g1.RecommendedGuardianId == "dad",
            $"Expected dad recommended for ward1, got {g1.Status} / {g1.RecommendedGuardianId}.");
        Require(g2.Status == "uncovered" && g2.RecommendedGuardianId == null,
            $"Expected ward2 uncovered, got {g2.Status} / {g2.RecommendedGuardianId}.");

        // Assign dad -> g1 clears cleanly!
        s.RecordLifecycle(new("ag-w1", 3, "ward1", "assignGuardian", GuardianId: "dad"));
        var adv2 = s.AdvanceUpbringing(new("adv-gap-2", 3));
        Require(adv2.CareGaps.Length == 1 && adv2.CareGaps[0].DependentId == "ward2",
            "Reassigned dependent should clear from care gaps while uncovered dependent persists.");
    }

    private static void CheckForkConfigureAndDeterminism(string directory)
    {
        var mf = new HostManifest(1, "det-up", ["actorIds"], ["identity"]);
        var mfParked = new HostManifest(1, "det-up", ["actorIds", "witnesses"], ["memory"]);

        string slotA = Path.Combine(directory, "det-a.sim");
        string slotB = Path.Combine(directory, "det-b.sim");

        void Seed(EngineSession s)
        {
            s.BindActor(new("p1", "p1", "person"));
            s.BindActor(new("p2", "p2", "person"));
            s.BindActor(new("kid", "kid", "person"));
            s.RecordLifecycle(new("s1", 0, "p1", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("s2", 0, "p2", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hf", 0, "h1", "form", ActorId: "p1", Site: "h"));
            s.RecordHousehold(new("hj", 0, "h1", "join", ActorId: "p2"));
            s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 40, adultAt: 80));
            s.ReportChildWishContext(new("wc", 0, HouseholdId: "h1", RoomReserve: 2, FoodReserve: 700, WarmthScore: 800));
            s.ReportChildWishContext(new("w1", 0, ActorId: "p1", BaseWishOverride: 700));
            s.ReportChildWishContext(new("w2", 0, ActorId: "p2", BaseWishOverride: 700));
            var prop = s.ProposeParenthood(new("pr", 5, "p1", "p2"));
            Require(prop.Outcome == "agreed", "Setup failed");
            s.Save();
        }

        using (var sa = EngineSession.Connect(mf, slotA)) Seed(sa);
        File.Copy(slotA, slotB, overwrite: true);

        byte[] RunBranch(string path)
        {
            using var s = EngineSession.Connect(mf, path);
            // Fork test: mutate in fork without disturbing live session.
            using (var fork = s.Fork())
            {
                fork.AdvanceUpbringing(new("adv-fork", 45));
                fork.ConfirmUpbringingBirth(new("b-fork", 45, "exp/pr", "kid", "p1"));
            }
            var adv = s.AdvanceUpbringing(new("adv-live", 45));
            Require(adv.DueBirths.Length == 1, "Fork birth leaked to live session.");
            s.ConfirmUpbringingBirth(new("b-live", 45, "exp/pr", "kid", "p1"));

            // Park identity, advance memory at clock <= 45, re-enable identity!
            s.Configure(mfParked);
            s.RegisterActor("obs-actor");
            s.Observe(new("obs-1", 46, "Something happened while parked.", ["obs-actor"]));
            s.Configure(mf);

            s.RecordLifecycle(new("stg-child", 60, "kid", "stage", Stage: "child", GuardianId: "p1", NeedsCare: true, CanWork: false));
            s.RecordChildhoodPractice(new("p-c", 61, "kid", "learn", "craft", 40, "smithing"));
            // Adulthood with skills disabled still records CarriedSkills on Upbringing and allows ChooseAdultWork!
            var adult = s.ConfirmUpbringingAdulthood(new("ad-live", 125, "kid", ApplyToSkills: true));
            Require(adult.CarriedSkills.Single().CarriedLevel == 10 && !adult.CarriedSkills.Single().AppliedToSkills,
                "Expected non-applied carried skill when skills module disabled.");
            var choice = s.ChooseAdultWork(new("kid", 125, [new("smith", "smithing", 400, 10)], EventId: "ch-1", RecordChoice: true));
            Require(!choice.Declined && choice.ChosenTradeId == "smith", "Expected smith choice from childhood practice.");
            s.Save();
            return File.ReadAllBytes(path);
        }

        byte[] aBytes = RunBranch(slotA);
        byte[] bBytes = RunBranch(slotB);
        Require(aBytes.SequenceEqual(bBytes), "Two runs from the same save produced differing upbringing outputs.");
    }

    private static void CheckRound1ChallengerRegressions(string directory)
    {
        // 1. Same-tick ConfigureUpbringing policy update after proposal & adulthood confirmation, plus 256-char ExpectancyId (Blockers #1, #6).
        string sameTickSlot = Path.Combine(directory, "sametick-pol.sim");
        var baseMf = new HostManifest(1, "same-tick", ["actorIds"], ["identity"]);
        string longExpId = new string('e', 256);
        using (var s = EngineSession.Connect(baseMf, sameTickSlot))
        {
            foreach (string a in new[] { "mom", "dad", "kid" }) s.BindActor(new(a, a, "person"));
            s.RecordLifecycle(new("s-m", 0, "mom", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("s-d", 0, "dad", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hh-f", 0, "hh", "form", ActorId: "mom", Site: "h"));
            s.RecordHousehold(new("hh-j", 0, "hh", "join", ActorId: "dad"));
            s.ReportChildWishContext(new("wc-hh", 0, HouseholdId: "hh", RoomReserve: 2, FoodReserve: 600, WarmthScore: 800));
            s.ReportChildWishContext(new("wc-m", 0, ActorId: "mom", BaseWishOverride: 750));
            s.ReportChildWishContext(new("wc-d", 0, ActorId: "dad", BaseWishOverride: 100));

            s.ConfigureUpbringing(DefaultPolicy("pol1", 0, gestation: 30, cooldown: 20, childAt: 10, adultAt: 50));
            var waitRes = s.ProposeParenthood(new("pr-wait", 10, "mom", "dad"));
            Require(waitRes.Outcome == "wait" && waitRes.RetryAfterTick == 30, "Initial refusal expected cooldown 20.");

            // Update policy at the SAME tick 10 changing cooldown (20 -> 5), gestation (30 -> 40), and later update again at adulthood tick!
            s.ConfigureUpbringing(DefaultPolicy("pol2", 10, gestation: 40, cooldown: 5, childAt: 10, adultAt: 50));
            s.ReportChildWishContext(new("wc-d-ok", 30, ActorId: "dad", BaseWishOverride: 750));
            var agreed = s.ProposeParenthood(new("pr-ok", 30, "mom", "dad", ExpectancyId: longExpId));
            Require(agreed.Outcome == "agreed" && agreed.DueTick == 70 && agreed.ExpectancyId == longExpId,
                "Expected 256-char expectancyId agreement due at 70.");

            s.ConfirmUpbringingBirth(new("b-long", 70, longExpId, "kid", "mom"));
            s.ConfirmUpbringingAdulthood(new("ad-long", 120, "kid", ApplyToSkills: false));

            // Update policy at the SAME tick 120 changing adultStage to "elder" and adultAt to 200!
            UpbringingStageSpec[] elderStages =
            [
                new("infant", 0, true, false, []),
                new("child", 10, true, false, ["play", "learn"]),
                new("elder", 200, false, true, [])
            ];
            s.ConfigureUpbringing(DefaultPolicy("pol3", 120, gestation: 40, cooldown: 5) with
            {
                AdultStage = "elder",
                Stages = elderStages
            });
            s.Save();
        }
        using (var reopened = EngineSession.Connect(baseMf, sameTickSlot))
        {
            var st = reopened.UpbringingStatus(new());
            Require(st.Expectancies.Single().ExpectancyId == longExpId && st.Expectancies.Single().PolicyEventId == "pol2",
                "Reloaded same-tick policy expectancy mismatch.");
        }
        SaveEdits.Refuse(baseMf, sameTickSlot, "Invalid parenthood proposal journal", doc =>
        {
            doc["upbringing"]!["proposals"]![1]!["policyEventId"] = "pol1"; // stale policy at tick 30 after pol2 at tick 10!
        });
        SaveEdits.Refuse(baseMf, sameTickSlot, "Missing lifecycle state", doc => doc.Remove("lifecycle"));

        // 2. Social parity (custom MinPartnerTrust + Ostracized norm breach) in wish & parenthood (Minor #3).
        string socSlot = Path.Combine(directory, "soc-parity.sim");
        var socMf = new HostManifest(1, "soc-parity", ["actorIds", "witnesses"], ["identity", "memory", "social", "coalitions"]);
        using (var s = EngineSession.Connect(socMf, socSlot))
        {
            foreach (string a in new[] { "a1", "a2", "w" }) s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
            s.RecordLifecycle(new("s1", 0, "a1", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("s2", 0, "a2", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("sw", 0, "w", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hf", 0, "h1", "form", ActorId: "a1", Site: "h"));
            s.RecordHousehold(new("hj", 0, "h1", "join", ActorId: "a2"));
            s.RecordSocial(new("b1", 0, "a1", "bond", "a2") { Trust = 60, Affinity = 40 });
            s.RecordSocial(new("b2", 0, "a2", "bond", "a1") { Trust = 60, Affinity = 40 });

            // MinPartnerTrust=75 should trigger low_partner_trust even though trust 60 >= 40!
            s.ConfigureUpbringing(DefaultPolicy("pol-trust", 0) with { MinPartnerTrust = 75 });
            s.ReportChildWishContext(new("wc-h", 0, HouseholdId: "h1", RoomReserve: 2, FoodReserve: 600, WarmthScore: 700));
            s.ReportChildWishContext(new("wc-a1", 0, ActorId: "a1", BaseWishOverride: 750));
            s.ReportChildWishContext(new("wc-a2", 0, ActorId: "a2", BaseWishOverride: 750));
            Require(s.ChildWishStatus(new("a1", 0, "a2")).Reasons.Any(r => r.Code == "low_partner_trust"),
                "Custom MinPartnerTrust=75 must flag trust=60 as low_partner_trust.");

            s.Observe(new("breach-ev", 1, "a2 stole supplies.", ["a1"], Subject: "a2"));
            s.DefineNorm(new("n-steal", 1, "steal", "conduct", 10, 10, 1, "No stealing."));
            s.ReportNormBreach(new("nb-a2", 1, "steal", "a1", "a2", "breach-ev"));
            s.ConfigureUpbringing(DefaultPolicy("pol-ost", 1) with { MinPartnerTrust = 40 });
            var ostWish = s.ChildWishStatus(new("a1", 1, "a2"));
            Require(ostWish.Reasons.Any(r => r.Code == "partner_ostracized"),
                "Ostracized partner must emit partner_ostracized wish reason.");
            var ostProp = s.ProposeParenthood(new("pr-ost", 1, "a1", "a2"));
            Require(ostProp.Outcome == "wait" && ostProp.Proposer?.WaitCode == "partner_ostracized",
                $"Ostracized partner must defer parenthood, got {ostProp.Proposer?.WaitCode}.");
        }

        // 3. CompleteApprenticeshipShift & CompleteCrewStage CanWorkLifecycle guards + raw child BirthAnchorTick tamper (Blockers #3, #5).
        string midRevokeSlot = Path.Combine(directory, "mid-revoke.sim");
        var revMf = new HostManifest(1, "mid-revoke",
            ["actorIds", "accountIds", "openingBalances"],
            ["identity", "economy", "skills"]);
        using (var s = EngineSession.Connect(revMf, midRevokeSlot))
        {
            foreach (string a in new[] { "master", "paidApp", "freeApp", "crewW", "coord", "kidRaw" })
            {
                s.BindActor(new(a, a, "person", Capabilities: ["paidWork"]));
                s.OpenAccount(new(a, "coin", 100));
            }
            foreach (string a in new[] { "master", "paidApp", "freeApp", "crewW", "coord" })
                s.RecordLifecycle(new($"lc-{a}", 0, a, "seed", Stage: "adult", HomeSite: "yard", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("lc-kr", 1, "kidRaw", "birth", Stage: "child", GuardianId: "coord", HomeSite: "yard", NeedsCare: true, CanWork: false));

            s.ConfigureUpbringing(DefaultPolicy("pol-rev", 1));
            s.RecordChildhoodPractice(new("pr-raw", 2, "kidRaw", "learn", "craft", 20, "smithing"));

            s.SetStartingSkill(new("ms-sk", 2, "master", "smithing", 600, "guild"));
            s.StartApprenticeship(new("app-p", 2, "c-paid", "master", "paidApp", "smithing", "yard", 2, StipendPerShift: 5));
            s.StartApprenticeship(new("app-f", 2, "c-free", "master", "freeApp", "smithing", "yard", 2, StipendPerShift: 0));
            s.CreateCrewProject(new("cp-r", 2, "proj-rev", "coord", "Revoke", [new("st1", "smithing", 0, "yard")]));
            s.AssignCrewMember(new("as-r", 2, "proj-rev", "st1", "crewW", "coord"));

            // Revoke CanWork mid-contract on paidApp, crewW, and master -> shifts/stages refuse!
            s.RecordLifecycle(new("rev-pa", 3, "paidApp", "stage", Stage: "retired", NeedsCare: false, CanWork: false));
            Reject<ArgumentException>(() => s.CompleteApprenticeshipShift(new("sh-pa", 3, "c-paid", "yard")),
                "wages");
            s.RecordLifecycle(new("rev-cw", 3, "crewW", "stage", Stage: "retired", NeedsCare: false, CanWork: false));
            Reject<ArgumentException>(() => s.CompleteCrewStage(new("cs-cw", 3, "proj-rev", "st1", "crewW")),
                "work eligibility");
            s.RecordLifecycle(new("rev-m", 3, "master", "stage", Stage: "retired", NeedsCare: false, CanWork: false));
            Reject<ArgumentException>(() => s.CompleteApprenticeshipShift(new("sh-f", 3, "c-free", "yard")),
                "work eligibility");
            s.Save();
        }
        SaveEdits.Refuse(revMf, midRevokeSlot, "birthAnchorTick disagrees with lifecycle history", doc =>
        {
            doc["upbringing"]!["children"]![0]!["birthAnchorTick"] = 0; // actual lifecycle birth tick is 1!
        });

        // 4. Same-tick carrier loss + cancel + immediate new agreement reloads cleanly without sort false positive (Round 3 Minor #1).
        string sameCancelSlot = Path.Combine(directory, "same-tick-cancel.sim");
        var scMf = new HostManifest(1, "same-cancel", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(scMf, sameCancelSlot))
        {
            foreach (string a in new[] { "p1", "p2", "p3" }) s.BindActor(new(a, a, "person"));
            foreach (string a in new[] { "p1", "p2", "p3" })
                s.RecordLifecycle(new($"s-{a}", 0, a, "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hh-f", 0, "hh", "form", ActorId: "p1", Site: "h"));
            s.RecordHousehold(new("hh-j2", 0, "hh", "join", ActorId: "p2"));
            s.RecordHousehold(new("hh-j3", 0, "hh", "join", ActorId: "p3"));
            s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 30, cooldown: 5));
            s.ReportChildWishContext(new("wc-h", 0, HouseholdId: "hh", RoomReserve: 2, FoodReserve: 700, WarmthScore: 800));
            foreach (string a in new[] { "p1", "p2", "p3" })
                s.ReportChildWishContext(new($"wc-{a}", 0, ActorId: a, BaseWishOverride: 750));

            var e1 = s.ProposeParenthood(new("pr-1", 10, "p1", "p2", CarrierParentId: "p2"));
            Require(e1.Outcome == "agreed", "First agreement failed.");
            s.RecordHousehold(new("lv-p2", 10, "hh", "leave", ActorId: "p2"));
            s.RecordLifecycle(new("d-p2", 10, "p2", "death", HomeSite: "h"));
            var advCan = s.AdvanceUpbringing(new("adv-can", 10));
            Require(advCan.CancelledExpectancyIds.Contains(e1.ExpectancyId!), "Expected same-tick carrier loss cancellation.");
            var e2 = s.ProposeParenthood(new("pr-2", 10, "p1", "p3"));
            Require(e2.Outcome == "agreed", "Same-tick re-agreement after cancellation failed.");
            s.Save();
        }
        SaveEdits.Open(scMf, sameCancelSlot, doc =>
        {
            // Reverse Expectancies order so later span (10, null) appears before closed span (10, 10) -> sorted cleanly!
            var exps = doc["upbringing"]!["expectancies"]!.AsArray();
            var first = exps[0]!.DeepClone();
            exps.RemoveAt(0);
            exps.Add(first);
        });
        SaveEdits.Refuse(scMf, sameCancelSlot, "Cancelled expectancy has invalid", doc =>
        {
            doc["upbringing"]!["expectancies"]![1]!["cancelReason"] = "carrier_lost"; // exp2 had null CarrierParentId
            doc["upbringing"]!["expectancies"]![1]!["status"] = "cancelled";
            doc["upbringing"]!["expectancies"]![1]!["cancelledTick"] = 10;
        });

        // 5. Round 4 Challenger regressions:
        //    (a) talent-only skills row must not shadow carried childhood skill in ChooseAdultWork;
        //    (b) WorkChoices practicePoints must match replayed childhood practice history;
        //    (c) BirthConfirmation with request.stage=null must use Stages[0];
        //    (d) agreed/wait proposal between close relatives linked at earlier tick must refuse restore.
        string r4Slot = Path.Combine(directory, "round4-regressions.sim");
        var r4Mf = new HostManifest(1, "r4-reg", ["actorIds"], ["identity", "skills"]);
        string birthLcId = "";
        using (var s = EngineSession.Connect(r4Mf, r4Slot))
        {
            foreach (string a in new[] { "p1", "p2", "kid" }) s.BindActor(new(a, a, "person"));
            foreach (string a in new[] { "p1", "p2" })
                s.RecordLifecycle(new($"s-{a}", 0, a, "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hh-f", 0, "hh", "form", ActorId: "p1", Site: "h"));
            s.RecordHousehold(new("hh-j2", 0, "hh", "join", ActorId: "p2"));
            s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 5, cooldown: 5, childAt: 1, adultAt: 10));
            s.ReportChildWishContext(new("wc-h", 0, HouseholdId: "hh", RoomReserve: 2, FoodReserve: 700, WarmthScore: 800));
            foreach (string a in new[] { "p1", "p2" })
                s.ReportChildWishContext(new($"wc-{a}", 0, ActorId: a, BaseWishOverride: 750));

            var e1 = s.ProposeParenthood(new("pr-1", 1, "p1", "p2"));
            Require(e1.Outcome == "agreed", "Expected agreed proposal at tick 1.");
            var bRes = s.ConfirmUpbringingBirth(new("br-1", 6, e1.ExpectancyId!, "kid", "p1", Stage: null));
            birthLcId = bRes.LifecycleEventId;
            Require(bRes.Stage == "infant", "Expected default birth stage Stages[0] ('infant').");
            s.RecordLifecycle(new("st-c", 7, "kid", "stage", Stage: "child", NeedsCare: true, CanWork: false));
            s.SetSkillTalent(new("tal-kid", 7, "kid", "smithing", 12_000, Source: "aptitude"));
            for (int i = 0; i < 4; i++)
                s.RecordChildhoodPractice(new($"cp-{i}", 7 + i, "kid", "learn", "act-sm", 50, SkillDomain: "smithing"));
            var aRes = s.ConfirmUpbringingAdulthood(new("ad-1", 16, "kid", ApplyToSkills: false));
            Require(aRes.CarriedSkills.Single(c => c.SkillDomain == "smithing").CarriedLevel == 50,
                "Expected carried skill level 50 before work choice.");
            var wc = s.ChooseAdultWork(new("kid", 17,
            [
                new("blacksmith", "smithing", SettlementDeficit: 400, MinSkillLevel: 40),
                new("mason", "masonry", SettlementDeficit: 400, MinSkillLevel: 0)
            ], EventId: "wc-1", RecordChoice: true));
            var bsRank = wc.Ranked.First(r => r.TradeId == "blacksmith");
            Require(bsRank.CurrentSkillLevel == 50 && bsRank.Eligible && wc.ChosenTradeId == "blacksmith",
                "Talent-only skills row must not shadow carried childhood skill level.");
            s.SetStartingSkill(new("ss-post", 20, "kid", "smithing", 80, "late-entry"));
            s.Save();
        }
        using (var re = EngineSession.Connect(r4Mf, r4Slot))
            Require(re.UpbringingStatus(new(ActorId: "kid")).WorkChoices.Length == 1, "Expected r4Slot reopen.");
        SaveEdits.Refuse(r4Mf, r4Slot, "practicePoints disagrees with childhood practice history", doc =>
        {
            var mason = doc["upbringing"]!["workChoices"]![0]!["result"]!["ranked"]!
                .AsArray().First(r => r!["tradeId"]!.GetValue<string>() == "mason")!;
            int liking = mason["likingScore"]!.GetValue<int>();
            int lack = mason["settlementLackScore"]!.GetValue<int>();
            mason["practicePoints"] = 200;
            mason["learnedScore"] = 200;
            mason["score"] = (200 * 4000 + liking * 3500 + lack * 2500) / 10_000;
        });
        SaveEdits.Refuse(r4Mf, r4Slot, "Inconsistent birth confirmation", doc =>
        {
            doc["upbringing"]!["birthConfirmations"]![0]!["result"]!["stage"] = "child";
            var bEv = doc["lifecycle"]!["events"]!.AsArray()
                .First(e => e!["eventId"]!.GetValue<string>() == birthLcId)!;
            bEv["stage"] = "child";
        });
        SaveEdits.Refuse(r4Mf, r4Slot, "ignores prior close-relative kinship", doc =>
        {
            doc["upbringing"]!["kinship"]!.AsArray().Insert(0, JsonNode.Parse(
                """{"eventId":"kin-inj","tick":0,"kind":"sibling","actorA":"p1","actorB":"p2"}""")!);
        });

        // 6. Round 5 Challenger regressions:
        //    (a) WorkChoices currentSkillLevel must match CarriedSkills when no active mastery/starting skill row exists;
        //    (b) close_relatives:* ineligibleReason relKind must agree with kinship history.
        SaveEdits.Refuse(r4Mf, r4Slot, "currentSkillLevel disagrees with carried skill state", doc =>
        {
            var wc = doc["upbringing"]!["workChoices"]![0]!["result"]!;
            var ranked = wc["ranked"]!.AsArray();
            var bs = ranked.First(r => r!["tradeId"]!.GetValue<string>() == "blacksmith")!.AsObject();
            var mason = ranked.First(r => r!["tradeId"]!.GetValue<string>() == "mason")!.AsObject();
            bs["currentSkillLevel"] = 10;
            bs["eligible"] = false;
            bs["ineligibleReason"] = "min_skill_unmet";
            var bsClone = bs.DeepClone();
            var masonClone = mason.DeepClone();
            ranked.Clear();
            ranked.Add(masonClone);
            ranked.Add(bsClone);
            wc["chosenTradeId"] = "mason";
        });

        string r5RelSlot = Path.Combine(directory, "round5-kin-kind.sim");
        var r5Mf = new HostManifest(1, "r5-kin", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(r5Mf, r5RelSlot))
        {
            foreach (string a in new[] { "p1", "p2" }) s.BindActor(new(a, a, "person"));
            foreach (string a in new[] { "p1", "p2" })
                s.RecordLifecycle(new($"s-{a}", 0, a, "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordHousehold(new("hh-f", 0, "hh", "form", ActorId: "p1", Site: "h"));
            s.RecordHousehold(new("hh-j2", 0, "hh", "join", ActorId: "p2"));
            s.ConfigureUpbringing(DefaultPolicy("pol", 0, gestation: 5, cooldown: 5, childAt: 1, adultAt: 10));
            s.SetKinship(new("kin-s", 0, "p1", "p2", "sibling"));
            var relProp = s.ProposeParenthood(new("pr-rel", 1, "p1", "p2"));
            Require(relProp.Outcome == "ineligible" && relProp.IneligibleReason == "close_relatives:sibling",
                "Expected close_relatives:sibling ineligible outcome.");
            s.Save();
        }
        SaveEdits.Refuse(r5Mf, r5RelSlot, "close_relatives kind disagrees with kinship history", doc =>
        {
            doc["upbringing"]!["proposals"]![0]!["result"]!["ineligibleReason"] = "close_relatives:parent_child";
        });

        // 7. Codex P2 regressions:
        //    (a) RecordChildhoodPractice must reject ticks predating lifecycle transitions;
        //    (b) Same-tick AdvanceUpbringing due notice followed by same-tick carrier death + cancel must reopen cleanly,
        //        while a due notice in the same advance as cancellation or after cancellation is rejected.
        string p2PracticeSlot = Path.Combine(directory, "p2-practice-clock.sim");
        var p2Mf = new HostManifest(1, "p2-upbringing", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(p2Mf, p2PracticeSlot))
        {
            s.BindActor(new("g1", "g1", "person"));
            s.BindActor(new("k1", "k1", "person"));
            s.RecordLifecycle(new("lc-g1", 0, "g1", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("lc-k1-0", 0, "k1", "seed", Stage: "infant", GuardianId: "g1", HomeSite: "h", NeedsCare: true, CanWork: false));
            s.ConfigureUpbringing(DefaultPolicy("pol-p2", 0, gestation: 5, cooldown: 5, childAt: 10, adultAt: 200));
            s.RecordLifecycle(new("lc-k1-100", 100, "k1", "stage", Stage: "child", GuardianId: "g1", HomeSite: "h", NeedsCare: false, CanWork: false));
            bool practicePredatedThrew = false;
            try { s.RecordChildhoodPractice(new("prac-50", 50, "k1", "learn", "smithing", 10)); }
            catch (ArgumentException ex) when (ex.Message.Contains("predates", StringComparison.Ordinal)) { practicePredatedThrew = true; }
            Require(practicePredatedThrew,
                "RecordChildhoodPractice must reject tick predating lifecycle transition.");
            Require(s.RecordChildhoodPractice(new("prac-100", 100, "k1", "learn", "smithing", 10)),
                "RecordChildhoodPractice at current lifecycle tick must succeed.");
            s.Save();
        }
        using (var re = EngineSession.Connect(p2Mf, p2PracticeSlot))
            Require(re.UpbringingStatus(new(ActorId: "k1")).Children is [{ TotalPracticeSessions: 1 }],
                "Expected p2PracticeSlot to reopen cleanly.");

        //    (a2) ChooseAdultWork(RecordChoice: true) must reject ticks predating LifecycleTick or SkillsTick,
        //         while accepting ticks at or after both clocks and reopening cleanly.
        string p2WorkSlot = Path.Combine(directory, "p2-work-clock.sim");
        var p2WorkMf = new HostManifest(1, "p2-work-clock", ["actorIds"], ["identity", "skills"]);
        using (var s = EngineSession.Connect(p2WorkMf, p2WorkSlot))
        {
            s.BindActor(new("g1", "g1", "person"));
            s.BindActor(new("w1", "w1", "person"));
            s.RecordLifecycle(new("lc-g1", 0, "g1", "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            s.RecordLifecycle(new("lc-w1-0", 0, "w1", "seed", Stage: "child", GuardianId: "g1", HomeSite: "h", NeedsCare: false, CanWork: false));
            s.ConfigureUpbringing(DefaultPolicy("pol-w", 0, gestation: 5, cooldown: 5, childAt: 1, adultAt: 50));
            s.RecordLifecycle(new("lc-w1-50", 50, "w1", "stage", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            bool workPredatedLifecycle = false;
            try
            {
                s.ChooseAdultWork(new("w1", 40, [new("blacksmith", "smithing", SettlementDeficit: 500, MinSkillLevel: 0)],
                    EventId: "wk-predate-lc", RecordChoice: true));
            }
            catch (ArgumentException ex) when (ex.Message.Contains("predates", StringComparison.Ordinal)) { workPredatedLifecycle = true; }
            Require(workPredatedLifecycle,
                "ChooseAdultWork(RecordChoice: true) must reject tick predating LifecycleTick.");

            s.SetStartingSkill(new("sk-w1-80", 80, "w1", "smithing", 45, "apprenticeship"));
            bool workPredatedSkills = false;
            try
            {
                s.ChooseAdultWork(new("w1", 60, [new("blacksmith", "smithing", SettlementDeficit: 500, MinSkillLevel: 0)],
                    EventId: "wk-predate-sk", RecordChoice: true));
            }
            catch (ArgumentException ex) when (ex.Message.Contains("predates", StringComparison.Ordinal)) { workPredatedSkills = true; }
            Require(workPredatedSkills,
                "ChooseAdultWork(RecordChoice: true) must reject tick predating SkillsTick.");

            var chosen = s.ChooseAdultWork(new("w1", 80, [new("blacksmith", "smithing", SettlementDeficit: 500, MinSkillLevel: 40)],
                EventId: "wk-ok-80", RecordChoice: true));
            Require(!chosen.Declined && chosen.ChosenTradeId == "blacksmith",
                $"ChooseAdultWork at tick >= max(LifecycleTick, SkillsTick) must succeed, got {chosen.ChosenTradeId ?? chosen.DeclineReason}.");
            // Idempotent replay after advancing skills clock must still return cached result without throwing.
            s.SetStartingSkill(new("sk-w1-90", 90, "w1", "carpentry", 20, "side-craft"));
            var replay = s.ChooseAdultWork(new("w1", 80, [new("blacksmith", "smithing", SettlementDeficit: 500, MinSkillLevel: 40)],
                EventId: "wk-ok-80", RecordChoice: true));
            Require(replay.ChosenTradeId == "blacksmith",
                "Idempotent replay of recorded ChooseAdultWork must remain allowed after later ticks.");
            s.Save();
        }
        using (var re = EngineSession.Connect(p2WorkMf, p2WorkSlot))
            Require(re.UpbringingStatus(new(ActorId: "w1")).WorkChoices is [{ ChosenTradeId: "blacksmith" }],
                "Expected p2WorkSlot to reopen cleanly.");

        string p2SameTickSlot = Path.Combine(directory, "p2-same-tick-due-cancel.sim");
        var p2CancelMf = new HostManifest(1, "p2-cancel", ["actorIds"], ["identity"]);
        string expId;
        using (var s = EngineSession.Connect(p2CancelMf, p2SameTickSlot))
        {
            foreach (string a in new[] { "pa", "pb" })
            {
                s.BindActor(new(a, a, "person"));
                s.RecordLifecycle(new($"lc-{a}", 0, a, "seed", Stage: "adult", HomeSite: "h", NeedsCare: false, CanWork: true));
            }
            s.RecordHousehold(new("hh-f", 0, "hh", "form", ActorId: "pa", Site: "h"));
            s.RecordHousehold(new("hh-j", 0, "hh", "join", ActorId: "pb"));
            s.ConfigureUpbringing(DefaultPolicy("pol-c", 0, gestation: 5, cooldown: 5, childAt: 1, adultAt: 10));
            s.ReportChildWishContext(new("w-hh", 1, HouseholdId: "hh", RoomReserve: 4, FoodReserve: 800, WarmthScore: 900));
            s.ReportChildWishContext(new("w-pa", 1, ActorId: "pa", BaseWishOverride: 900));
            s.ReportChildWishContext(new("w-pb", 1, ActorId: "pb", BaseWishOverride: 900));
            var prop = s.ProposeParenthood(new("pr-1", 1, "pa", "pb", CarrierParentId: "pa"));
            Require(prop.Outcome == "agreed" && prop.ExpectancyId != null, $"Expected agreed parenthood proposal, got {prop.Outcome}.");
            expId = prop.ExpectancyId!;
            var adv1 = s.AdvanceUpbringing(new("adv-due", 6));
            Require(adv1.DueBirths.Length == 1 && adv1.DueBirths[0].ExpectancyId == expId,
                "First advance at due tick must report due birth.");
            s.RecordHousehold(new("hh-leave", 6, "hh", "leave", ActorId: "pa"));
            s.RecordLifecycle(new("lc-die", 6, "pa", "death", Reason: "lost"));
            var adv2 = s.AdvanceUpbringing(new("adv-cancel", 6));
            Require(adv2.CancelledExpectancyIds.Contains(expId),
                "Second same-tick advance after carrier death must cancel expectancy.");
            var adv3 = s.AdvanceUpbringing(new("adv-post", 7));
            Require(adv3.DueBirths.Length == 0,
                "Third advance after cancellation must not report due birth.");
            s.Save();
        }
        using (var re = EngineSession.Connect(p2CancelMf, p2SameTickSlot))
        {
            var st = re.UpbringingStatus(new());
            Require(st.Expectancies.Single(e => e.ExpectancyId == expId).Status == "cancelled",
                "Same-tick due notice followed by same-tick cancellation must reopen cleanly.");
        }
        SaveEdits.Refuse(p2CancelMf, p2SameTickSlot, "Invalid due birth notice", doc =>
        {
            var advs = doc["upbringing"]!["advances"]!.AsArray();
            var dueClone = advs[0]!["result"]!["dueBirths"]![0]!.DeepClone();
            advs[1]!["result"]!["dueBirths"]!.AsArray().Add(dueClone);
        });
        SaveEdits.Refuse(p2CancelMf, p2SameTickSlot, "Invalid due birth notice", doc =>
        {
            var advs = doc["upbringing"]!["advances"]!.AsArray();
            var dueClone = advs[0]!["result"]!["dueBirths"]![0]!.DeepClone();
            advs[2]!["result"]!["dueBirths"]!.AsArray().Add(dueClone);
        });
    }
}
