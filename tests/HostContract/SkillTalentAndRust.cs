#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

[RunsAlone]
internal static partial class SkillTalentAndRustContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try
        {
            attempt();
        }
        catch (T ex)
        {
            if (!ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Expected '{contains}' in {typeof(T).Name}, got '{ex.Message}'.");
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"Expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new Exception($"Expected {typeof(T).Name}, but call succeeded.");
    }

    public static void Check(string root)
    {
        CheckTalentScalingAndHistoricalReplay(root);
        CheckStartingLevelStatedOnceAndAntiMinting(root);
        CheckConfigurableRustFloorsAndPiecewiseTransitions(root);
        CheckValidationParkedSkillsSaveTamperAndBaseline(root);
        CheckEdgeCasesCapsAndScaling(root);
        Console.WriteLine("PASS: #437 Part 1 skill talent, starting mastery w/ source, configurable rust/floors, parked skills, plain/br2 & tamper checks.");
    }

    private static long AdvanceTo(EngineSession s, long targetTick)
    {
        var cur = s.ReadAutonomy(new());
        if (targetTick > cur.Tick)
            s.AdvanceAutonomy(new(targetTick, 16, cur.Batch + 1));
        return s.ReadAutonomy(new()).Tick;
    }

    private static string CompleteOp(EngineSession s, string orderId, string actorId, string site, long tick)
    {
        s.OpenOrder(new(orderId, actorId, "item-" + orderId, 1, "raw", "craft", 1, "done", site, "obs", tick + 100, Source: "obs"));
        string? receipt = null;
        for (int i = 0; i < 20; i++)
        {
            var status = s.ReadAutonomy(new(actorId));
            if (status.Actor is { Waiting: true, Step: { Work: { } w } step } mind)
            {
                s.RespondAutonomy(new(actorId, step.Token, true)
                {
                    Work = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, "done", mind.Place, "obs")
                });
                receipt ??= $"{orderId}/{step.Token}";
            }
            if (s.OrderStatus(new(orderId)).Status == "delivered")
            {
                Require(receipt != null, $"Order {orderId} delivered without capturing a receipt.");
                return receipt!;
            }
            var cur = s.ReadAutonomy(new());
            s.AdvanceAutonomy(new(Math.Max(tick, cur.Tick + 1), 16, cur.Batch + 1));
        }
        throw new Exception($"Order {orderId}/{actorId} did not deliver in time.");
    }

    private static void CheckTalentScalingAndHistoricalReplay(string root)
    {
        string slot = Path.Combine(root, "talent-scaling.sim");
        var mf = new HostManifest(1, "w-talent", ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances", "placeIds", "goodIds"],
            ["identity", "economy", "commerce", "behavior", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([
            new("bay-a", [], []),
            new("bay-b", [], []),
            new("bay-c", [], []),
            new("bay-d", [], [])
        ], Execution: "host"));
        s.DefineProcedure(new("craft", 1, [new Operation("make", "raw", "done", 1)]));

        foreach (var (actor, site) in ((string, string)[])[("fast", "bay-a"), ("norm", "bay-b"), ("explicit", "bay-c"), ("slow", "bay-d")])
        {
            s.BindActor(new("h-" + actor, actor, "person"));
            s.AddNeed(new(actor, "rest", 100));
            s.EnrollActor(new(actor, site));
            s.ReportFacility(new(actor, site, "obs", 1, 0, true, true, []));
        }

        // Fast = 1.5x, Explicit = 1.0x (must match default norm), Slow = 0.5x
        Require(s.SetSkillTalent(new("tl-fast-1", 0, "fast", "smithing", 15_000, "aptitude")), "fast talent should apply.");
        Require(!s.SetSkillTalent(new("tl-fast-1", 0, "fast", "smithing", 15_000, "aptitude")), "exact replay must return false.");
        Require(s.SetSkillTalent(new("tl-exp-1", 0, "explicit", "smithing", 10_000, "baseline")), "explicit default talent should apply.");
        Require(s.SetSkillTalent(new("tl-slow-1", 0, "slow", "smithing", 5_000, "cautious")), "slow talent should apply.");

        string rFast1 = CompleteOp(s, "ord-f1", "fast", "bay-a", 1);
        string rNorm1 = CompleteOp(s, "ord-n1", "norm", "bay-b", 1);
        string rExp1 = CompleteOp(s, "ord-e1", "explicit", "bay-c", 1);
        string rSlow1 = CompleteOp(s, "ord-s1", "slow", "bay-d", 1);
        long tGain1 = s.ReadAutonomy(new()).Tick;

        s.RecordSkillGain(new("g-f1", tGain1, "fast", "smithing", "procedure", rFast1, 20)); // 20*100*15000/1e6 = 30
        s.RecordSkillGain(new("g-n1", tGain1, "norm", "smithing", "procedure", rNorm1, 20)); // 20
        s.RecordSkillGain(new("g-e1", tGain1, "explicit", "smithing", "procedure", rExp1, 20)); // 20
        s.RecordSkillGain(new("g-s1", tGain1, "slow", "smithing", "procedure", rSlow1, 20)); // 10

        var v1 = s.SkillStatus().Skills.ToDictionary(x => x.ActorId, StringComparer.Ordinal);
        Require(v1["fast"].Level == 30 && v1["fast"].TalentBps == 15_000 && v1["fast"].TalentSource == "aptitude",
            $"Expected fast=30, got {v1["fast"].Level}.");
        Require(v1["norm"].Level == 20 && v1["norm"].TalentBps == null,
            $"Expected norm=20 w/ null TalentBps, got {v1["norm"]}.");
        Require(v1["explicit"].Level == 20 && v1["explicit"].TalentBps == 10_000,
            $"Explicit 10000 bps must match default gain: {v1["explicit"]}.");
        Require(v1["slow"].Level == 10 && v1["slow"].TalentBps == 5_000,
            $"Expected slow=10, got {v1["slow"].Level}.");

        // Update talent later -> must NOT alter LastPracticeTick, and historical AsOfTick queries preserve earlier talent
        long beforeUpdateTick = tGain1;
        long changeTick = AdvanceTo(s, tGain1 + 5);
        Require(s.SetSkillTalent(new("tl-fast-2", changeTick, "fast", "smithing", 20_000, "awakened")), "second talent update should apply.");
        var afterTalentOnly = s.SkillStatus(new("fast", "smithing")).Skills.Single();
        Require(afterTalentOnly.LastPracticeTick == beforeUpdateTick && afterTalentOnly.TalentBps == 20_000 && afterTalentOnly.TalentSource == "awakened",
            "SetSkillTalent must not alter LastPracticeTick.");

        string rFast2 = CompleteOp(s, "ord-f2", "fast", "bay-a", changeTick + 1);
        long tGain2 = s.ReadAutonomy(new()).Tick;
        s.RecordSkillGain(new("g-f2", tGain2, "fast", "smithing", "procedure", rFast2, 20)); // from lvl=30 (100%): 20*100*20000/1e6 = 40

        var histAt1 = s.SkillStatus(new("fast", "smithing", beforeUpdateTick)).Skills.Single();
        Require(histAt1.Level == 30 && histAt1.TalentBps == 15_000 && histAt1.TalentSource == "aptitude",
            $"Historical query must preserve initial talent: {histAt1}.");
        var nowFast = s.SkillStatus(new("fast", "smithing", tGain2)).Skills.Single();
        Require(nowFast.Level == 30 - ((tGain2 - beforeUpdateTick) > 10 ? (int)((tGain2 - beforeUpdateTick - 10) / 4) : 0) + 40 &&
                nowFast.TalentBps == 20_000 && nowFast.Completions == 2,
            $"Current fast mastery did not apply 2.0x gain accurately: {nowFast}.");

        // Apprenticeship shift and Crew stage also honor per-actor TalentBps symmetrically
        long appTick = AdvanceTo(s, tGain2 + 2);
        s.BindActor(new("h-master", "master", "person"));
        s.BindActor(new("h-app1", "app1", "person"));
        s.BindActor(new("h-app2", "app2", "person"));
        s.BindActor(new("h-coord", "coord", "person"));
        s.SetStartingSkill(new("st-m", appTick, "master", "carpentry", 200, "veteran"));
        s.SetSkillTalent(new("tl-app2", appTick, "app2", "carpentry", 20_000, "quick"));
        s.StartApprenticeship(new("ap-1", appTick, "c1", "master", "app1", "carpentry", "bay-a", 4, MinMasterLevel: 100));
        s.StartApprenticeship(new("ap-2", appTick, "c2", "master", "app2", "carpentry", "bay-b", 4, MinMasterLevel: 100));
        long sh1Tick = AdvanceTo(s, appTick + 1);
        s.CompleteApprenticeshipShift(new("sh-1", sh1Tick, "c1", "bay-a", BaseGain: 20)); // masterEff=10400 -> +10 -> 30 * 1.0 = 30
        long sh2Tick = AdvanceTo(s, sh1Tick + 1);
        s.CompleteApprenticeshipShift(new("sh-2", sh2Tick, "c2", "bay-b", BaseGain: 20)); // 30 * 2.0 = 60

        var carps = s.SkillStatus(new(SkillDomain: "carpentry")).Skills.ToDictionary(x => x.ActorId, StringComparer.Ordinal);
        Require(carps["app1"].Level == 30 && carps["app2"].Level == 60,
            $"Apprenticeship shift must respect talent: app1={carps["app1"].Level}, app2={carps["app2"].Level}.");
        Reject<InvalidOperationException>(
            () => s.SetStartingSkill(new("ss-after-shift", sh2Tick, "app1", "carpentry", 100, "late")),
            "already been practiced");

        long crewTick = AdvanceTo(s, sh2Tick + 2);
        s.SetSkillTalent(new("tl-app2-m", crewTick, "app2", "masonry", 15_000, "mason-eye"));
        s.CreateCrewProject(new("cp-1", crewTick, "proj-1", "coord", "Arch", [
            new("st1", "masonry", 0, "bay-a"),
            new("st2", "masonry", 0, "bay-b")
        ]));
        s.AssignCrewMember(new("as-1", crewTick, "proj-1", "st1", "app1", "coord"));
        s.AssignCrewMember(new("as-2", crewTick, "proj-1", "st2", "app2", "coord"));
        s.CompleteCrewStage(new("cs-1", crewTick, "proj-1", "st1", "app1", BaseGain: 20)); // 20 * 1.0 = 20
        long cs2Tick = AdvanceTo(s, crewTick + 1);
        s.CompleteCrewStage(new("cs-2", cs2Tick, "proj-1", "st2", "app2", BaseGain: 20)); // 20 * 1.5 = 30
        var masons = s.SkillStatus(new(SkillDomain: "masonry")).Skills.ToDictionary(x => x.ActorId, StringComparer.Ordinal);
        Require(masons["app1"].Level == 20 && masons["app2"].Level == 30,
            $"Crew stage completion must respect talent: app1={masons["app1"].Level}, app2={masons["app2"].Level}.");
        Reject<InvalidOperationException>(
            () => s.SetStartingSkill(new("ss-after-crew", cs2Tick, "app1", "masonry", 100, "late")),
            "already been practiced");
    }

    private static void CheckStartingLevelStatedOnceAndAntiMinting(string root)
    {
        string slot = Path.Combine(root, "starting-skill.sim");
        var mf = new HostManifest(1, "w-start", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("hall", [], [])], Execution: "host"));
        s.DefineProcedure(new("craft", 1, [new Operation("make", "raw", "done", 1)]));

        foreach (string a in (string[])["vet", "mid", "app", "coord", "late"])
        {
            s.BindActor(new("h-" + a, a, "person"));
            s.AddNeed(new(a, "rest", 100));
            s.EnrollActor(new(a, "hall"));
            s.ReportFacility(new(a, "hall", "obs", 1, 0, true, true, []));
        }

        // Order: SetStartingSkill at tick 2 -> qualifies immediately with Completions == 0
        AdvanceTo(s, 2);
        Require(s.SetStartingSkill(new("ss-vet", 2, "vet", "smithing", 800, "prior-career")), "starting skill should apply.");
        Require(!s.SetStartingSkill(new("ss-vet", 2, "vet", "smithing", 800, "prior-career")), "idempotent replay must return false.");

        var vetNow = s.SkillStatus(new("vet", "smithing")).Skills.Single();
        Require(vetNow.Level == 800 && vetNow.Tier == "master" && vetNow.Completions == 0 &&
                vetNow.LastPracticeTick == 2 && vetNow.StartingLevel == 800 &&
                vetNow.StartingSource == "prior-career" && vetNow.PeakLevel == 800,
            $"Unexpected starting skill view: {vetNow}.");

        // AsOfTick before StartingTick returns 0 with null StartingLevel
        var vetBefore = s.SkillStatus(new("vet", "smithing", AsOfTick: 1)).Skills.Single();
        Require(vetBefore.Level == 0 && vetBefore.StartingLevel == null && vetBefore.StartingSource == null && vetBefore.LastPracticeTick == 0,
            $"Starting skill leaked before StartingTick: {vetBefore}.");

        // Immediately qualifies as master and crew specialist
        Require(s.StartApprenticeship(new("ap-v", 2, "cv", "vet", "app", "smithing", "hall", 2, MinMasterLevel: 800)),
            "Actor with starting skill >= 800 must qualify as master immediately.");
        Require(s.CreateCrewProject(new("cp-v", 2, "pv", "coord", "Bridge", [new("st1", "smithing", 800, "hall")])),
            "Crew project failed.");
        Require(s.AssignCrewMember(new("as-v", 2, "pv", "st1", "vet", "coord")),
            "Actor with starting skill >= 800 must qualify for crew stage.");

        // SetSkillTalent before SetStartingSkill, then first RecordSkillGain builds on top of StartingLevel (no wipe to 0)
        Require(s.SetSkillTalent(new("tl-mid", 2, "mid", "smithing", 10_000, "steady")), "talent before starting skill failed.");
        Require(s.SetStartingSkill(new("ss-mid", 2, "mid", "smithing", 350, "guild-transfer")), "starting skill after talent failed.");
        AdvanceTo(s, 3);
        string recMid = CompleteOp(s, "ord-mid", "mid", "hall", 3);
        long tMid = s.ReadAutonomy(new()).Tick;
        Require(s.RecordSkillGain(new("g-mid", tMid, "mid", "smithing", "procedure", recMid, 20)), "mid skill gain failed.");
        // At level 350 (<500), tierPct = 75 -> 20 * 75 / 100 = 15 -> 365
        var midView = s.SkillStatus(new("mid", "smithing")).Skills.Single();
        Require(midView.Level == 365 && midView.Completions == 1 && midView.StartingLevel == 350 && midView.PeakLevel == 365,
            $"Starting level must carry cleanly into first gain: {midView}.");

        // Stated-once guard
        Reject<InvalidOperationException>(
            () => s.SetStartingSkill(new("ss-vet-dup", tMid, "vet", "smithing", 900, "second-claim")),
            "already been stated");

        // Post-practice anti-minting guard (cannot set starting skill after RecordSkillGain)
        string recLate = CompleteOp(s, "ord-late", "late", "hall", tMid + 1);
        long tLate = s.ReadAutonomy(new()).Tick;
        Require(s.RecordSkillGain(new("g-late", tLate, "late", "smithing", "procedure", recLate, 10)), "late gain failed.");
        Reject<InvalidOperationException>(
            () => s.SetStartingSkill(new("ss-late", tLate, "late", "smithing", 500, "late-backstory")),
            "already been practiced");
    }

    private static void CheckConfigurableRustFloorsAndPiecewiseTransitions(string root)
    {
        string slot = Path.Combine(root, "rust-policies.sim");
        var mf = new HostManifest(1, "w-rust", ["actorIds"], ["identity", "skills"]);
        using var s = EngineSession.Connect(mf, slot);
        foreach (string a in (string[])["norust", "longgrace", "hi", "lo", "tierhi", "tierlo", "mile", "dom", "pw1", "pw2", "pw3"])
            s.BindActor(new("h-" + a, a, "person"));

        // 1. TicksPerDecay = 0 disables rust indefinitely
        s.SetSkillRustPolicy(new("p-norust", 0, "norust", GraceTicks: 5, TicksPerDecay: 0, FloorMode: "none"));
        s.SetStartingSkill(new("ss-norust", 0, "norust", "norust", 500, "mentor"));
        var nrView = s.SkillStatus(new("norust", "norust", AsOfTick: 500_000)).Skills.Single();
        Require(nrView.Level == 500 && nrView.FloorLevel == 0, $"TicksPerDecay=0 must never rust: {nrView}.");

        // 2. GraceTicks > 100k works cleanly (not broken by legacy 100k cap) and huge tick doesn't overflow
        s.SetSkillRustPolicy(new("p-lg", 0, "longgrace", GraceTicks: 200_000, TicksPerDecay: 1_000, FloorMode: "none"));
        s.SetStartingSkill(new("ss-lg", 0, "longgrace", "longgrace", 500, "archive"));
        Require(s.SkillStatus(new("longgrace", "longgrace", AsOfTick: 200_000)).Skills.Single().Level == 500,
            "GraceTicks=200000 was clamped prematurely.");
        Require(s.SkillStatus(new("longgrace", "longgrace", AsOfTick: 205_000)).Skills.Single().Level == 495,
            "TicksPerDecay=1000 above 200000 grace failed.");
        Require(s.SkillStatus(new("longgrace", "longgrace", AsOfTick: 999_999_999_999)).Skills.Single().Level == 0,
            "Extreme tick query failed.");

        // 3. Fixed floor protects higher actor without boosting lower actor
        s.SetSkillRustPolicy(new("p-fix", 0, "fixed", GraceTicks: 2, TicksPerDecay: 2, FloorMode: "fixed", FloorLevel: 300));
        s.SetStartingSkill(new("ss-hi", 0, "hi", "fixed", 450, "src"));
        s.SetStartingSkill(new("ss-lo", 0, "lo", "fixed", 150, "src"));
        var hiFixed = s.SkillStatus(new("hi", "fixed", AsOfTick: 1_000)).Skills.Single();
        var loFixed = s.SkillStatus(new("lo", "fixed", AsOfTick: 1_000)).Skills.Single();
        Require(hiFixed.Level == 300 && hiFixed.PeakLevel == 450 && hiFixed.FloorLevel == 300,
            $"Fixed floor should hold 300: {hiFixed}.");
        Require(loFixed.Level == 150 && loFixed.PeakLevel == 150 && loFixed.FloorLevel == 150,
            $"Fixed floor must never raise actor below floor: {loFixed}.");

        // 4. Tier floor preserves highest reached tier threshold
        s.SetSkillRustPolicy(new("p-tier", 0, "tierdom", GraceTicks: 2, TicksPerDecay: 2, FloorMode: "tier"));
        s.SetStartingSkill(new("ss-thi", 0, "tierhi", "tierdom", 520, "artisan"));
        s.SetStartingSkill(new("ss-tlo", 0, "tierlo", "tierdom", 180, "novice"));
        var tHi = s.SkillStatus(new("tierhi", "tierdom", AsOfTick: 1_000)).Skills.Single();
        var tLo = s.SkillStatus(new("tierlo", "tierdom", AsOfTick: 1_000)).Skills.Single();
        Require(tHi.Level == 500 && tHi.FloorLevel == 500 && tHi.Tier == "artisan",
            $"Tier floor failed to preserve artisan floor 500: {tHi}.");
        Require(tLo.Level == 0 && tLo.FloorLevel == 0,
            $"Novice below 200 must decay to 0 under tier floor: {tLo}.");

        // 5. Milestones floor + defensive array cloning + idempotent replay
        int[] callerMs = [100, 250, 600];
        Require(s.SetSkillRustPolicy(new("p-mile", 0, "miledom", GraceTicks: 2, TicksPerDecay: 2, FloorMode: "milestones", Milestones: callerMs)),
            "milestones policy failed.");
        callerMs[1] = 10; // Mutate caller's array! Must have zero effect on engine state.
        Require(!s.SetSkillRustPolicy(new("p-mile", 0, "miledom", GraceTicks: 2, TicksPerDecay: 2, FloorMode: "milestones", Milestones: [100, 250, 600])),
            "idempotent milestones replay with fresh array failed.");
        Reject<InvalidOperationException>(
            () => s.SetSkillRustPolicy(new("p-mile", 0, "miledom", GraceTicks: 2, TicksPerDecay: 2, FloorMode: "milestones", Milestones: [100, 260, 600])),
            "already identifies a different record");
        s.SetStartingSkill(new("ss-mile", 0, "mile", "miledom", 320, "src"));
        var mileBefore = s.SkillStatus(new("mile", "miledom", AsOfTick: 1_000));
        Require(mileBefore.Skills.Single().Level == 250 && mileBefore.Skills.Single().FloorLevel == 250,
            $"Milestones floor should hold 250: {mileBefore.Skills.Single()}.");
        mileBefore.RustPolicies!.Single().Milestones![1] = 5; // Mutate view array -> internal must remain [100, 250, 600]!
        Require(s.SkillStatus(new("mile", "miledom", AsOfTick: 1_000)).RustPolicies!.Single().Milestones![1] == 250,
            "SkillStatusView leaked internal Milestones array.");

        // 6. Global default vs domain override
        s.SetSkillRustPolicy(new("p-glob", 0, null, GraceTicks: 50, TicksPerDecay: 10, FloorMode: "none"));
        s.SetSkillRustPolicy(new("p-ov", 0, "carpentry", GraceTicks: 5, TicksPerDecay: 2, FloorMode: "fixed", FloorLevel: 200));
        s.SetStartingSkill(new("ss-glob", 0, "dom", "masonry", 300, "src"));
        s.SetStartingSkill(new("ss-ov", 0, "dom", "carpentry", 300, "src"));
        // At t=50: masonry still within global grace 50 (=300); carpentry lost (50-5)/2=22 (=278). At t=250: masonry=280, carpentry stops at fixed floor 200.
        Require(s.SkillStatus(new("dom", "masonry", AsOfTick: 50)).Skills.Single().Level == 300,
            "Global default policy not applied to masonry at t=50.");
        Require(s.SkillStatus(new("dom", "carpentry", AsOfTick: 50)).Skills.Single().Level == 278,
            "Domain override decay not applied to carpentry at t=50.");
        Require(s.SkillStatus(new("dom", "masonry", AsOfTick: 250)).Skills.Single().Level == 280,
            "Global default policy not applied to masonry at t=250.");
        Require(s.SkillStatus(new("dom", "carpentry", AsOfTick: 250)).Skills.Single().Level == 200,
            "Domain override floor not applied to carpentry at t=250.");

        // 7. Piecewise policy switches (ordered monotonically 0 -> 50 -> 300): zero retroactive cliff, zero upward jumps, exact step invariance
        s.SetSkillRustPolicy(new("p-pw1-a", 0, "pw1d", GraceTicks: 0, TicksPerDecay: 0));
        s.SetStartingSkill(new("ss-pw1", 0, "pw1", "pw1d", 400, "src"));
        s.SetSkillRustPolicy(new("p-pw2-a", 0, "pw2d", GraceTicks: 10, TicksPerDecay: 4));
        s.SetStartingSkill(new("ss-pw2", 0, "pw2", "pw2d", 400, "src")); // at 50: (50-10)/4=10 -> 390
        s.SetSkillRustPolicy(new("p-pw3-a", 0, "pw3d", GraceTicks: 0, TicksPerDecay: 2));
        s.SetStartingSkill(new("ss-pw3", 0, "pw3", "pw3d", 400, "src")); // at 300: lost 150 -> 250

        s.SetSkillRustPolicy(new("p-pw1-b", 50, "pw1d", GraceTicks: 10, TicksPerDecay: 4));
        s.SetSkillRustPolicy(new("p-pw2-b", 50, "pw2d", GraceTicks: 10, TicksPerDecay: 0));
        s.SetSkillRustPolicy(new("p-pw3-b", 300, "pw3d", GraceTicks: 0, TicksPerDecay: 2, FloorMode: "fixed", FloorLevel: 350));

        // At switch tick 50: pw1 still 400; at 52: (52-10)/4 - (50-10)/4 = 10-10 = 0 -> 400; at 54: 11-10 = 1 -> 399; at 62: 13-10 = 3 -> 397
        Require(s.SkillStatus(new("pw1", "pw1d", AsOfTick: 50)).Skills.Single().Level == 400, "Retroactive cliff at switch tick 50!");
        Require(s.SkillStatus(new("pw1", "pw1d", AsOfTick: 52)).Skills.Single().Level == 400, "Unexpected decay at tick 52.");
        Require(s.SkillStatus(new("pw1", "pw1d", AsOfTick: 54)).Skills.Single().Level == 399, "Expected 399 at tick 54.");
        Require(s.SkillStatus(new("pw1", "pw1d", AsOfTick: 62)).Skills.Single().Level == 397, "Expected 397 at tick 62.");

        // Active rust -> no rust never jumps back up
        Require(s.SkillStatus(new("pw2", "pw2d", AsOfTick: 50)).Skills.Single().Level == 390, "Expected 390 at tick 50.");
        Require(s.SkillStatus(new("pw2", "pw2d", AsOfTick: 500)).Skills.Single().Level == 390, "Disabling rust must preserve 390 without jumping.");

        // Active rust -> higher fixed floor never jumps upward
        Require(s.SkillStatus(new("pw3", "pw3d", AsOfTick: 400)).Skills.Single().Level == 250,
            "Raising floor below already-rusted 250 must hold 250 without boosting.");
    }

    private static void CheckValidationParkedSkillsSaveTamperAndBaseline(string root)
    {
        // A. Input validation, departed actor, and ForkSession rejection
        string valSlot = Path.Combine(root, "val-parked.sim");
        var mfVal = new HostManifest(1, "w-val", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior", "skills"]);
        using (var s = EngineSession.Connect(mfVal, valSlot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("yard", [], [])], Execution: "host"));
            s.BindActor(new("h-a", "a", "person"));
            s.BindActor(new("h-dep", "dep", "person"));
            s.RecordSocial(new("ex-dep", 0, "dep", "exit"));

            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-lo", 0, "a", "smithing", 999)), "talentBps");
            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-hi", 0, "a", "smithing", 30_001)), "talentBps");
            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-src", 0, "a", "smithing", 12_000, "line1\nline2")), "single-line");
            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-tab", 0, "a", "smithing", 12_000, "a\tb")), "single-line");
            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-unk", 0, "ghost", "smithing", 12_000)), "Unknown actor");
            Reject<ArgumentException>(() => s.SetSkillTalent(new("bad-tl-dep", 0, "dep", "smithing", 12_000)), "exited");

            Reject<ArgumentException>(() => s.SetStartingSkill(new("bad-ss-0", 0, "a", "smithing", 0, "src")), "1..1000");
            Reject<ArgumentException>(() => s.SetStartingSkill(new("bad-ss-hi", 0, "a", "smithing", 1001, "src")), "1..1000");
            Reject<ArgumentException>(() => s.SetStartingSkill(new("bad-ss-blk", 0, "a", "smithing", 100, "  ")), "single-line");
            Reject<ArgumentException>(() => s.SetStartingSkill(new("bad-ss-nl", 0, "a", "smithing", 100, "bad\r\nsrc")), "single-line");
            Reject<ArgumentException>(() => s.SetStartingSkill(new("bad-ss-dep", 0, "dep", "smithing", 100, "src")), "exited");

            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-gr", 0, null, GraceTicks: -1)), "graceTicks");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-gr2", 0, null, GraceTicks: 1_000_001)), "graceTicks");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-td", 0, null, TicksPerDecay: -1)), "ticksPerDecay");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-td2", 0, null, TicksPerDecay: 1_000_001)), "ticksPerDecay");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-fm", 0, null, FloorMode: "bad")), "floorMode");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-fl0", 0, null, FloorMode: "fixed", FloorLevel: 0)), "Fixed floorMode");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-none-fl", 0, null, FloorMode: "none", FloorLevel: 10)), "FloorMode 'none'");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-tier-fl", 0, null, FloorMode: "tier", FloorLevel: 10)), "FloorMode 'tier'");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-none-ms", 0, null, FloorMode: "none", Milestones: [100])), "FloorMode 'none'");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-tier-ms", 0, null, FloorMode: "tier", Milestones: [100])), "FloorMode 'tier'");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-fixed-ms", 0, null, FloorMode: "fixed", FloorLevel: 50, Milestones: [100])), "Fixed floorMode");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-ms-emp", 0, null, FloorMode: "milestones", Milestones: [])), "1..16");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-ms-dup", 0, null, FloorMode: "milestones", Milestones: [100, 100])), "strictly ascending");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-ms-dsc", 0, null, FloorMode: "milestones", Milestones: [200, 100])), "strictly ascending");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-ms-fl", 0, null, FloorMode: "milestones", FloorLevel: 50, Milestones: [100])), "1..16");
            Reject<ArgumentException>(() => s.SetSkillRustPolicy(new("bad-ms-17", 0, null, FloorMode: "milestones", Milestones: Enumerable.Range(1, 17).ToArray())), "1..16");

            using (var fork = s.Fork(new ForkOptions(ReadOnly: true)))
            {
                Reject<InvalidOperationException>(() => fork.SetSkillRustPolicy(new("fk-p", 0, null, 0, 0)), "read-only");
                Reject<InvalidOperationException>(() => fork.SetSkillTalent(new("fk-t", 0, "a", "smithing", 15_000)), "read-only");
                Reject<InvalidOperationException>(() => fork.SetStartingSkill(new("fk-s", 0, "a", "smithing", 100, "src")), "read-only");
            }
            using (var rwFork = s.Fork())
            {
                Require(rwFork.SetSkillTalent(new("rwf-t", 0, "a", "smithing", 22_000, "whatif")), "writable fork failed");
                Require(rwFork.SkillStatus(new("a", "smithing")).Skills.Single().TalentBps == 22_000, "fork talent missing");
                Require(s.SkillStatus(new("a", "smithing")).Skills.Length == 0, "writable fork mutated parent.");
            }

            // Test parked skills with each new SkillsJournalEntry kind as last event in image.Skills.Events!
            s.AdvanceAutonomy(new(5, 8, 1));
            s.SetSkillTalent(new("pk-t", 5, "a", "smithing", 15_000, "apt"));
            s.Save();
        }
        foreach (string lastKind in (string[])["talent", "starting", "policy"])
        {
            string parkSlot = Path.Combine(root, $"park-{lastKind}.sim");
            var mfOn = new HostManifest(1, "w-pk", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior", "skills"]);
            var mfOff = new HostManifest(1, "w-pk", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior"]);
            using (var s = EngineSession.Connect(mfOn, parkSlot))
            {
                s.DefineNeed(new("rest", 100, 0));
                s.SetupAutonomy(new([new("yard", [], [])], Execution: "host"));
                s.BindActor(new("h-a", "a", "person"));
                s.AdvanceAutonomy(new(5, 8, 1));
                if (lastKind == "talent") s.SetSkillTalent(new("ev-1", 5, "a", "smithing", 15_000, "apt"));
                else if (lastKind == "starting") s.SetStartingSkill(new("ev-1", 5, "a", "smithing", 250, "guild"));
                else s.SetSkillRustPolicy(new("ev-1", 5, null, GraceTicks: 20, TicksPerDecay: 0));
                s.Save();
            }
            // Reconnect without "skills" -> triggers SkillsImageTick(image.Skills) inside SocialNow / Configure / CurrentMaxTick
            using (var s = EngineSession.Connect(mfOff, parkSlot))
            {
                s.BindActor(new("h-b", "b", "person"));
                // Parking skills while still holding image.Skills must not NRE; configure back with skills
                s.Configure(mfOn);
                var st = s.SkillStatus();
                if (lastKind == "policy") Require(st.RustPolicies is { Length: 1 }, "Parked rust policy missing after Configure.");
                else Require(st.Skills.Any(x => x.ActorId == "a"), "Parked skill entry lost across Configure.");
                s.Save();
            }
            // Also test live Configure(mfOn) -> Configure(mfOff) in same session while last event is new kind
            using (var s = EngineSession.Connect(mfOn, parkSlot))
            {
                s.Configure(mfOff);
                s.BindActor(new("h-c", "c", "person"));
                s.Configure(mfOn);
            }
        }

        // B. Save/restore parity (plain & br2), ActorInspector visibility, and tamper checks
        foreach (string? enc in (string?[])[null, "br2"])
        {
            string svSlot = Path.Combine(root, $"save-{enc ?? "plain"}.sim");
            var mf = new HostManifest(1, "w-sv", ["actorIds"], ["identity", "skills"])
            {
                CheckpointEncoding = enc,
                Compaction = enc == "br2" ? new CompactionPolicy(8, 8, 8) : null
            };
            SkillStatusView before;
            using (var s = EngineSession.Connect(mf, svSlot))
            {
                s.BindActor(new("h-a", "a", "person"));
                s.SetSkillRustPolicy(new("p1", 1, "smithing", GraceTicks: 5, TicksPerDecay: 2, FloorMode: "milestones", Milestones: [100, 250, 600]));
                s.SetSkillTalent(new("t1", 1, "a", "smithing", 14_000, "inherited"));
                s.SetStartingSkill(new("s1", 1, "a", "smithing", 320, "apprentice-era"));
                before = s.SkillStatus(new("a", "smithing", AsOfTick: 200));
                var insp = s.InspectActor(new("a", View: "world", AsOfTick: 200));
                Require(insp.Truth?.Skills.Single() is { StartingLevel: 320, TalentBps: 14_000, PeakLevel: 320, FloorLevel: 250 },
                    $"ActorInspector missing #437 skill profile fields: {insp.Truth?.Skills.FirstOrDefault()}.");
                s.Save();
            }
            using (var s = EngineSession.Connect(mf, svSlot))
            {
                var after = s.SkillStatus(new("a", "smithing", AsOfTick: 200));
                Require(after.Skills.Single() == before.Skills.Single(),
                    $"Reloaded skill view mismatch ({enc ?? "plain"}): {after.Skills.Single()} vs {before.Skills.Single()}.");
                Require(after.RustPolicies!.Single().Milestones!.SequenceEqual([100, 250, 600]),
                    $"Reloaded RustPolicies mismatch ({enc ?? "plain"}).");
            }
        }

        // Plain tamper rejection checks
        string tamperSrc = Path.Combine(root, "save-plain.sim");
        var mfPlain = new HostManifest(1, "w-sv", ["actorIds"], ["identity", "skills"]);
        TryTamperPlain(mfPlain, tamperSrc, root, "starting-level", json => json["skills"]!["skills"]![0]!["startingLevel"] = 999);
        TryTamperPlain(mfPlain, tamperSrc, root, "peak-level", json => json["skills"]!["skills"]![0]!["peakLevel"] = 999);
        TryTamperPlain(mfPlain, tamperSrc, root, "talent-bps", json => json["skills"]!["skills"]![0]!["talentBps"] = 25_000);
        TryTamperPlain(mfPlain, tamperSrc, root, "completions-zero-forged", json =>
        {
            var obj = json["skills"]!["skills"]![0]!.AsObject();
            obj["completions"] = 0;
            obj.Remove("startingLevel");
            obj.Remove("startingSource");
            obj.Remove("startingTick");
            obj.Remove("talentBps");
            obj.Remove("talentSource");
        });
        TryTamperPlain(mfPlain, tamperSrc, root, "rust-milestone", json => json["skills"]!["rustPolicies"]![0]!["milestones"]![1] = 260);
        TryTamperPlain(mfPlain, tamperSrc, root, "rust-empty-arr", json => json["skills"]!["rustPolicies"] = new JsonArray());

        // C. Zero-diff legacy baseline: omitting the 3 new operations emits identical SkillStatus & identical save bytes
        byte[] RunBaseline(string name)
        {
            string baseSlot = Path.Combine(root, name);
            var mfBase = new HostManifest(1, "w-legacy", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "skills"]);
            using (var s = EngineSession.Connect(mfBase, baseSlot))
            {
                s.DefineNeed(new("rest", 100, 0));
                s.SetupAutonomy(new([new("shop", [], [])], Execution: "host"));
                s.DefineProcedure(new("craft", 1, [new Operation("make", "raw", "done", 1)]));
                s.BindActor(new("h-w", "w", "person"));
                s.AddNeed(new("w", "rest", 100));
                s.EnrollActor(new("w", "shop"));
                s.ReportFacility(new("w", "shop", "obs", 1, 0, true, true, []));
                string rec = CompleteOp(s, "ord-b", "w", "shop", 1);
                long t = s.ReadAutonomy(new()).Tick;
                s.RecordSkillGain(new("g-b", t, "w", "craft", "procedure", rec, 25));
                string json = JsonSerializer.Serialize(s.SkillStatus(), new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                });
                foreach (string key in (string[])["talentBps", "talentSource", "startingLevel", "startingSource", "peakLevel", "floorLevel", "rustPolicies"])
                    Require(!json.Contains($"\"{key}\"", StringComparison.OrdinalIgnoreCase), $"Legacy baseline leaked '{key}': {json}");
                s.Save();
            }
            return File.ReadAllBytes(baseSlot);
        }
        byte[] b1 = RunBaseline("legacy-1.sim");
        byte[] b2 = RunBaseline("legacy-2.sim");
        Require(b1.AsSpan().SequenceEqual(b2), "Legacy baseline save bytes must be deterministic and identical.");
    }

    private static void TryTamperPlain(HostManifest manifest, string srcSlot, string root, string tag, Action<JsonObject> mutate)
    {
        byte[] raw = File.ReadAllBytes(srcSlot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        int bodyOffset = nl + 1;
        var node = JsonNode.Parse(raw.AsSpan(bodyOffset + 32))!.AsObject();
        mutate(node);
        byte[] payload = Encoding.UTF8.GetBytes(node.ToJsonString());
        byte[] sealedBytes = [.. raw[..bodyOffset], .. SHA256.HashData(payload), .. payload];
        string copy = Path.Combine(root, $"tamper-{tag}-{Guid.NewGuid():N}.sim");
        File.WriteAllBytes(copy, sealedBytes);
        try
        {
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(manifest, copy);
            }, "");
        }
        finally
        {
            File.Delete(copy);
            File.Delete(copy + ".lock");
        }
    }
}
