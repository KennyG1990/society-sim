#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class PassiveChangesContract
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
                throw new Exception($"Wrong exception text '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world = "passive-test", string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static FacilityReport Facility(string actorId, string siteId, long rev, long tick, bool access = true,
        bool accepting = true, string source = "observer") =>
        new(actorId, siteId, source, rev, tick, access, accepting, []);

    private static void ConfirmWorkStep(EngineSession s, string actorId, string condition, bool success = true,
        string? failure = null, string source = "observer")
    {
        var m = s.ReadAutonomy(new(actorId)).Actor!;
        if (!m.Waiting || m.Step?.Work is not { } w)
            throw new Exception($"Expected waiting work step for '{actorId}'.");
        var proof = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, condition, m.Place, source, failure);
        s.RespondAutonomy(new(actorId, m.Step.Token, success) { Work = proof });
    }

    private static void TamperCheckpointAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            string jsonText;
            bool compressed = header != "SocietySim.Host/1\n";
            if (!compressed)
                jsonText = Encoding.UTF8.GetString(body);
            else
            {
                using var ms = new MemoryStream(body);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var sr = new StreamReader(br, Encoding.UTF8);
                jsonText = sr.ReadToEnd();
            }

            var root = JsonNode.Parse(jsonText)!.AsObject();
            var work = root["behavior"]!["autonomy"]!["work"]!.AsObject();
            mutate(work);

            byte[] nextPayload;
            if (!compressed)
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            byte[] framed = new byte[nl + 1 + 32 + nextPayload.Length];
            Encoding.UTF8.GetBytes(header, framed.AsSpan(0, nl + 1));
            digest.CopyTo(framed, nl + 1);
            nextPayload.CopyTo(framed, nl + 1 + 32);
            File.WriteAllBytes(slot, framed);

            string hex = Convert.ToHexStringLower(digest);
            Reject<Exception>(() =>
            {
                using var opened = EngineSession.OpenVerified(manifest, slot, hex);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    public static void Check(string root)
    {
        TestLabSampleCuringAndReopen(root);
        TestCargoCoolingRecoveryAndExpiryDisproof(root);
        TestSpoilageDeadEndCapacityAndChainedElapsed(root);
        TestValidationRejectionsAndReplayImmunity(root);
        TestDepartedWitnessAndStaleHolderRetention(root);
        TestShortageReclaimMultiGenAndUnclaimedSpoilage(root);
        Console.WriteLine("PASS: C# passive deposited condition changes, recovery, expiry disproof, capacity cleanup, and tamper contracts.");
    }

    private static void TestLabSampleCuringAndReopen(string root)
    {
        string slot = Path.Combine(root, "passive-lab.sim");
        var mf = MakeManifest("lab-curing");
        PassiveChangeReport cureObs;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("sleep", 10));
            s.SupplyTarget(new("bed", "sleep", 4, 1));
            s.DefineAction(new("nap", 1, "sleep", 1, 1, [new("rest", 70)]));
            s.SetupAutonomy(new([new("lab", ["lounge"], []), new("lounge", ["lab"], ["bed"])], Execution: "host"));
            s.BindActor(new("a", "a", "tech"));
            s.BindActor(new("sensor-1", "sensor-1", "monitor", Capabilities: ["witness"]));
            s.AddNeed(new("a", "rest", 30));
            s.EnrollActor(new("a", "lab", Threshold: 75));
            s.ReportFacility(Facility("a", "lab", 1, 0));
            s.DefineProcedure(new("labProc", 1, [
                new("prepare", "init", "raw", 1),
                new("bake", "baked", "cured", 1)
            ])
            {
                PassiveTransitions = [new("cure", "raw", "cured")]
            });
            s.OpenOrder(new("job-lab", "a", "sample-1", 2, "raw", "labProc", 1, "cured", "lab", "observer", 50, 80, "observer"));
            s.DepositOrder(new("job-lab", "a", "sample-1", 2, "raw", "lab", "observer", 0, 1, 0, 2, 1));
            s.ReportPickup(new("job-lab", "a", "sample-1", 2, "raw", "lab", "observer", 0, 1, 1, 0, 1, "waiting"));

            // Actor does unrelated work at lounge while deposited batch waits for passive curing.
            Require(s.OrderStatus(new("job-lab")).Blocker == "waiting", "Awaiting passive evolution should show waiting blocker.");
            s.AdvanceAutonomy(new(1, 16, 1));
            var walk = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(walk.Destination == "lounge", "Actor should go perform unrelated work while sample cures.");
            s.RespondAutonomy(new("a", walk.Token, true));
            s.AdvanceAutonomy(new(2, 16, 2));
            var nap = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(nap.ActionId == "nap", "Actor should execute nap.");
            s.RespondAutonomy(new("a", nap.Token, true));

            // Passing time alone supplies no proof (tick == 2 >= readyAt 2, condition is still 'raw'!).
            Require(s.OrderStatus(new("job-lab")).Condition == "raw", "Passing time alone must not transform raw -> cured.");
            Reject<ArgumentException>(() => s.ReportPickup(new("job-lab", "a", "sample-1", 2, "cured", "lab", "observer", 0, 1, 2, 2, 1, "ready")),
                "pickup");

            // Host attests passive transition from absent witness/sensor at tick 2 -> zero completed work, wakes actor!
            cureObs = new("job-lab", "obs-cure", "observer", 2, "lab", 1, "sample-1", 2, "raw", "cured", 20, "sensor-1");
            Require(s.ReportPassiveChange(cureObs), "Valid passive change should apply.");
            Require(!s.ReportPassiveChange(cureObs), "Identical passive replay must return false.");
            var stAfter = s.OrderStatus(new("job-lab"));
            Require(stAfter.Condition == "cured" && stAfter.Completed == 0 && stAfter.ConditionExpiresAt == 20 &&
                stAfter.LastPassiveChange == cureObs && stAfter.Blocker == "observation",
                "Expected cured state awaiting fresh pickup observation.");
            s.Save();
        }

        TamperCheckpointAndExpectReject(mf, slot, w => w["passiveChanges"]!.AsArray()[0]!["observedCondition"] = "tampered");
        TamperCheckpointAndExpectReject(mf, slot, w => w["batches"]!.AsArray()[0]!["conditionExpiresAt"] = 99);

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.ReportPickup(new("job-lab", "a", "sample-1", 2, "cured", "lab", "observer", 0, 1, 2, 2, 1, "ready"));
            Require(s.OrderStatus(new("job-lab")).Blocker == null, "Updated pickup observation should unblock return.");
            s.AdvanceAutonomy(new(3, 16, 3));
            var walkBack = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(walkBack.Destination == "lab", "Actor should return to lab to collect cured sample.");
            s.RespondAutonomy(new("a", walkBack.Token, true));
            s.AdvanceAutonomy(new(4, 16, 4));
            ConfirmWorkStep(s, "a", "cured");
            s.AdvanceAutonomy(new(5, 16, 5));
            ConfirmWorkStep(s, "a", "cured");

            var done = s.OrderStatus(new("job-lab"));
            Require(done.Status == "delivered" && done.Completed == 0 && done.Condition == "cured" &&
                done.ConditionExpiresAt == null && done.LastPassiveChange == cureObs,
                "Expected clean delivery without artificial labor completion credit.");
            // Replaying passive observation after delivery creates no extra product, labor credit, or state change.
            Require(!s.ReportPassiveChange(cureObs), "Post-delivery replay must be inert.");
            Require(s.OrderStatus(new("job-lab")).Status == "delivered" && s.OrderStatus(new("job-lab")).Completed == 0,
                "Replay mutated delivered order.");
        }
    }

    private static void TestCargoCoolingRecoveryAndExpiryDisproof(string root)
    {
        // 2a: Cooling loss before readyAt -> early pickup rescue -> recovery op ("rechill") -> clears expiry -> deliver.
        string slot = Path.Combine(root, "passive-cargo.sim");
        var mf = MakeManifest("cargo-rescue");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("dock", ["depot"], []), new("depot", ["dock"], [])], Execution: "host"));
            s.BindActor(new("a", "a", "handler"));
            s.AddNeed(new("a", "rest", 100));
            s.EnrollActor(new("a", "dock"));
            s.ReportFacility(Facility("a", "dock", 1, 0));
            s.ReportFacility(Facility("a", "depot", 1, 0));
            s.DefineProcedure(new("coldChain", 1, [
                new("pack", "packed", "chilled", 1),
                new("rechill", "warm", "chilled", 2)
            ])
            {
                PassiveTransitions =
                [
                    new("coolingLoss", "chilled", "warm"),
                    new("spoil", "warm", "spoiled", Terminal: true)
                ]
            });
            s.OpenOrder(new("cargo-1", "a", "crate-1", 1, "chilled", "coldChain", 1, "chilled", "depot", "observer", 50, 80, "observer"));
            s.DepositOrder(new("cargo-1", "a", "crate-1", 1, "chilled", "dock", "observer", 0, 1, 0, 20, 1));
            s.ReportPickup(new("cargo-1", "a", "crate-1", 1, "chilled", "dock", "observer", 0, 1, 1, 0, 1, "waiting"));

            // Advance to tick 3 (well BEFORE readyAt 20!) -> cooling fails with expiry 12!
            s.AdvanceAutonomy(new(3, 16, 1));
            Require(s.ReportPassiveChange(new("cargo-1", "obs-warm", "observer", 3, "dock", 1, "crate-1", 1,
                "chilled", "warm", ExpiresAt: 12)), "Cooling loss observation should succeed.");
            // Early rescue pickup with state="ready" is permitted before readyAt=20 because passive change occurred!
            Require(s.ReportPickup(new("cargo-1", "a", "crate-1", 1, "warm", "dock", "observer", 0, 1, 2, 3, 1, "ready")),
                "Early rescue pickup after passive change before readyAt must be allowed.");

            s.AdvanceAutonomy(new(4, 16, 2));
            ConfirmWorkStep(s, "a", "warm");
            var collected = s.OrderStatus(new("cargo-1"));
            Require(collected.Condition == "warm" && collected.ConditionExpiresAt == 12,
                "Collection must preserve warm condition and expiry.");

            // Planner automatically selects recovery transition "rechill" (warm -> chilled)!
            s.AdvanceAutonomy(new(6, 16, 3));
            var stepRec = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(stepRec.Work?.Operation == "rechill" && stepRec.DueTick == 6, "Expected recovery op 'rechill'.");
            ConfirmWorkStep(s, "a", "chilled");
            Require(s.OrderStatus(new("cargo-1")) is { Condition: "chilled", ConditionExpiresAt: null, Completed: 1 },
                "Successful recovery op must restore chilled condition and clear expiry.");

            // Deliver recovered cargo cleanly.
            s.AdvanceAutonomy(new(7, 16, 4));
            var walk = s.ReadAutonomy(new("a")).Actor!.Step!;
            s.RespondAutonomy(new("a", walk.Token, true));
            s.AdvanceAutonomy(new(8, 16, 5));
            ConfirmWorkStep(s, "a", "chilled");
            Require(s.OrderStatus(new("cargo-1")).Status == "delivered", "Recovered cargo should deliver cleanly.");
        }

        // 2b: Expiry disproof -> expired batch NEVER counts as a successful final product!
        string slotExp = Path.Combine(root, "passive-expired.sim");
        using (var s = EngineSession.Connect(MakeManifest("cargo-exp"), slotExp))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("dock", [], [])], Execution: "host"));
            s.BindActor(new("a", "a", "handler"));
            s.AddNeed(new("a", "rest", 100));
            s.EnrollActor(new("a", "dock"));
            s.ReportFacility(Facility("a", "dock", 1, 0));
            s.DefineProcedure(new("cureFinal", 1, [new("prep", "init", "raw", 1)])
            {
                PassiveTransitions = [new("cure", "raw", "cured")]
            });
            s.OpenOrder(new("cargo-exp", "a", "sample-exp", 1, "raw", "cureFinal", 1, "cured", "dock", "observer", 50, Source: "observer"));
            s.DepositOrder(new("cargo-exp", "a", "sample-exp", 1, "raw", "dock", "observer", 0, 1, 0, 1, 1));
            s.AdvanceAutonomy(new(1, 16, 1));
            // Passive change to cured (=Final), expiring at tick 5!
            Require(s.ReportPassiveChange(new("cargo-exp", "obs-cured-exp", "observer", 1, "dock", 1, "sample-exp", 1,
                "raw", "cured", ExpiresAt: 5)), "Passive cure transition failed.");
            s.ReportPickup(new("cargo-exp", "a", "sample-exp", 1, "cured", "dock", "observer", 0, 1, 1, 1, 1, "ready"));
            s.AdvanceAutonomy(new(2, 16, 2));
            ConfirmWorkStep(s, "a", "cured");
            // Deliver step starts at tick 2 -> DueTick = 3 (< 5), waits for host response.
            s.AdvanceAutonomy(new(3, 16, 3));
            var delivStep = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(delivStep.Purpose == "deliver" && delivStep.DueTick == 3, "Expected deliver pending.");
            // Host fails to confirm before expiry -> time advances to tick 5 (>= ExpiresAt 5)!
            s.AdvanceAutonomy(new(5, 16, 4));
            // Attempting to confirm expired delivery with success:true MUST BE REJECTED!
            Reject<ArgumentException>(() => s.RespondAutonomy(new("a", delivStep.Token, true)
                { Work = new("cargo-exp", "sample-exp", 1, "cured", "dock", "observer") }), "Expired");
            // Confirm refusal -> OrderStatus shows expired blocker and returnOrder recovery; return closes cleanly!
            ConfirmWorkStep(s, "a", "cured", success: false, failure: "unavailable");
            var expView = s.OrderStatus(new("cargo-exp"));
            Require(expView.Blocker == "expired" && expView.Recovery == "returnOrder" && expView.Status == "blocked",
                $"Expected expired blocker, got {expView.Status}/{expView.Blocker}.");
            Require(s.ReturnOrder(new("cargo-exp", "a", "observer", 0, "dock", "sample-exp", 1, "cured", 1)),
                "ReturnOrder should close expired order cleanly.");
            Require(s.OrderStatus(new("cargo-exp")).Status == "returned", "Expected returned status.");
        }
    }

    private static void TestSpoilageDeadEndCapacityAndChainedElapsed(string root)
    {
        string slot = Path.Combine(root, "passive-nest-br2.sim");
        var mf = MakeManifest("nest-eggs", "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("nest", [], [])], Execution: "host"));
            s.BindActor(new("a", "a", "adult", Capabilities: ["witness"]));
            s.AddNeed(new("a", "rest", 100));
            s.EnrollActor(new("a", "nest"));
            s.ReportFacility(Facility("a", "nest", 1, 0));
            s.DefineProcedure(new("incubate", 1, [new("place", "laid", "incubating", 1)])
            {
                PassiveTransitions =
                [
                    new("develop", "incubating", "developed", MinElapsed: 2),
                    new("hatch", "developed", "hatched", MinElapsed: 2),
                    new("chillSpoil", "developed", "spoiled", Terminal: true),
                    new("damage", "incubating", "damaged", Terminal: false)
                ]
            });
            s.ReportCapacity(new("nest", "cavity-1", "observer", 1, 0, 2, true, "custody"));

            // Egg A: incubating -> developed -> spoiled (terminal), while occupying #189 custody slot!
            s.OpenOrder(new("egg-a", "a", "clutch-a", 1, "incubating", "incubate", 1, "hatched", "nest", "observer", 50, Source: "observer"));
            s.DepositOrder(new("egg-a", "a", "clutch-a", 1, "incubating", "nest", "observer", 0, 1, 0, 10, 1) { CapacityId = "cavity-1" });

            // MinElapsed = 2 enforced: tick 1 rejected!
            s.AdvanceAutonomy(new(1, 16, 1));
            Reject<ArgumentException>(() => s.ReportPassiveChange(new("egg-a", "ev-early", "observer", 1, "nest", 1,
                "clutch-a", 1, "incubating", "developed")), "minimum elapsed");

            // Advance to tick 2 -> develop succeeds -> save & reopen -> spoil at tick 3!
            s.AdvanceAutonomy(new(2, 16, 2));
            Require(s.ReportPassiveChange(new("egg-a", "ev-dev", "observer", 2, "nest", 1, "clutch-a", 1,
                "incubating", "developed", ObserverId: "a", Survey: 1)), "Develop transition should apply at elapsed 2.");
            Require(s.OrderStatus(new("egg-a")).Blocker == "observation", "Before pickup report should show observation.");
            s.ReportPickup(new("egg-a", "a", "clutch-a", 1, "developed", "nest", "observer", 0, 1, 1, 2, 1, "waiting"));
            Require(s.OrderStatus(new("egg-a")).Blocker == "waiting", "Awaiting final passive hatch should show waiting.");
            s.Save();
        }

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.AdvanceAutonomy(new(3, 16, 3));
            Require(s.ReportPassiveChange(new("egg-a", "ev-spoil", "observer", 3, "nest", 1, "clutch-a", 1,
                "developed", "spoiled")), "Terminal spoilage transition should apply.");
            var spoiledView = s.OrderStatus(new("egg-a"));
            Require(spoiledView.Blocker == "unrecoverable" && spoiledView.Recovery == "returnOrder" &&
                spoiledView.CapacityClaim?.State == "deposited",
                $"Expected unrecoverable blocker with intact custody slot, got {spoiledView.Blocker}.");
            Require(s.CapacityStatus(new("nest")).Pools.Single().Occupied == 1, "Spoiled deposit must hold slot until returned.");
            s.Save();
        }

        TamperCheckpointAndExpectReject(mf, slot, w => w["batches"]!.AsArray()[0]!["condition"] = "hatched");

        using (var s = EngineSession.Connect(mf, slot))
        {
            Require(s.ReturnOrder(new("egg-a", "a", "observer", 0, "nest", "clutch-a", 1, "spoiled", 1, "observer")),
                "ReturnOrder reclaim failed on spoiled batch.");
            Require(s.CapacityStatus(new("nest")).Pools.Single().Occupied == 0, "ReturnOrder must release cavity-1.");

            // Also verify non-Terminal dead-end ('damaged' has no op or passive edge out) reports 'unrecoverable'!
            s.OpenOrder(new("egg-b", "a", "clutch-b", 1, "incubating", "incubate", 1, "hatched", "nest", "observer", 50, Source: "observer"));
            s.DepositOrder(new("egg-b", "a", "clutch-b", 1, "incubating", "nest", "observer", 0, 1, 3, 10, 1) { CapacityId = "cavity-1" });
            Require(s.ReportPassiveChange(new("egg-b", "ev-dmg", "observer", 3, "nest", 1, "clutch-b", 1, "incubating", "damaged")),
                "Damage transition failed.");
            var dmgView = s.OrderStatus(new("egg-b"));
            Require(dmgView.Blocker == "unrecoverable" && dmgView.Recovery == "returnOrder",
                $"Expected dead-end 'damaged' to report unrecoverable, got {dmgView.Blocker}.");
        }
    }

    private static void TestValidationRejectionsAndReplayImmunity(string root)
    {
        string slot = Path.Combine(root, "passive-guards.sim");
        var mf = MakeManifest("guards");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("lab", ["away"], []), new("away", ["lab"], [])], Execution: "host"));
        s.BindActor(new("a", "a", "tech"));
        s.BindActor(new("b", "b", "absentTech", Capabilities: ["witness"]));
        s.BindActor(new("c", "c", "unqualified"));
        s.BindActor(new("w", "w", "witness", Capabilities: ["witness"]));
        foreach (var who in new[] { "a", "b", "c", "w" })
        {
            s.AddNeed(new(who, "rest", 100));
            s.EnrollActor(new(who, who == "b" ? "away" : "lab"));
        }
        s.ReportFacility(Facility("a", "lab", 1, 0));
        s.ReportFacility(Facility("w", "lab", 1, 0));
        s.DefineProcedure(new("p", 1, [new("prep", "init", "raw", 1)])
        {
            PassiveTransitions = [new("cure", "raw", "cured")]
        });
        s.OpenOrder(new("job-1", "a", "sub-1", 2, "raw", "p", 1, "cured", "lab", "observer", 50, Source: "observer"));
        // Deposit generation 1 -> passive cure -> collect -> re-deposit generation 2 as 'cured'!
        s.DepositOrder(new("job-1", "a", "sub-1", 2, "raw", "lab", "observer", 0, 1, 0, 1, 1));

        var validBase = new PassiveChangeReport("job-1", "obs-g", "observer", 0, "lab", 1, "sub-1", 2, "raw", "cured");
        // Unauthorized sources, stale ticks, mismatched subject/quantity/site/condition, impossible transition, absent/unqualified observers:
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { Source = "stranger" }), "source");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { DepositRevision = 2 }), "generation");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { SiteId = "away" }), "Mismatched");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { SubjectId = "other" }), "Mismatched");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { Quantity = 1 }), "Mismatched");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { PriorCondition = "init" }), "Mismatched");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { ObservedCondition = "gold" }), "Disallowed");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { Tick = 1 }), "clock");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { ObserverId = "b" }), "absent");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { ObserverId = "c" }), "Unauthorized");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { ObserverId = "w", Survey = 2 }), "survey");

        // Present witness w succeeds; conflicting ObservationId rejected!
        Require(s.ReportPassiveChange(validBase with { ObserverId = "w", Survey = 1 }), "Present witness should succeed.");
        Reject<ArgumentException>(() => s.ReportPassiveChange(validBase with { ObserverId = "a" }), "Conflicting");

        s.ReportPickup(new("job-1", "a", "sub-1", 2, "cured", "lab", "observer", 0, 1, 1, 0, 1, "ready"));
        s.AdvanceAutonomy(new(1, 16, 1)); // collect starts & waits at tick 1
        Reject<ArgumentException>(() => s.ReportPassiveChange(new("job-1", "obs-during-collect", "observer", 1, "lab", 1,
            "sub-1", 2, "cured", "raw")), "pending collection");
        ConfirmWorkStep(s, "a", "cured");
        s.DepositOrder(new("job-1", "a", "sub-1", 2, "cured", "lab", "observer", 0, 2, 1, 2, 1));
        Reject<ArgumentException>(() => s.ReportPassiveChange(new("job-1", "obs-stale-rev", "observer", 1, "lab", 1,
            "sub-1", 2, "cured", "raw")), "Stale deposit generation");

        // Non-deposited batch ReportPickup must reject with ArgumentException (never NullReferenceException).
        s.OpenOrder(new("job-nodep", "c", "sub-nodep", 1, "raw", "p", 1, "cured", "lab", "observer", 50, Source: "observer"));
        Reject<ArgumentException>(() => s.ReportPickup(new("job-nodep", "c", "sub-nodep", 1, "raw", "lab", "observer", 0, 1, 1, 1, 1, "ready")),
            "Invalid pickup observation");

        // Tamper check on ConditionExpiresAt mismatch vs LastPassiveChange.
        string slotTamper = Path.Combine(root, "passive-exp-tamper.sim");
        var mfTamper = MakeManifest("guards-tamper");
        using (var st = EngineSession.Connect(mfTamper, slotTamper))
        {
            st.DefineNeed(new("rest", 100, 0));
            st.SetupAutonomy(new([new("lab", [], [])], Execution: "host"));
            st.BindActor(new("a", "a", "tech"));
            st.AddNeed(new("a", "rest", 100));
            st.EnrollActor(new("a", "lab"));
            st.ReportFacility(Facility("a", "lab", 1, 0));
            st.DefineProcedure(new("p", 1, [new("prep", "init", "raw", 1)])
            {
                PassiveTransitions = [new("cure", "raw", "cured")]
            });
            st.OpenOrder(new("job-exp", "a", "sub-exp", 1, "raw", "p", 1, "cured", "lab", "observer", 50, Source: "observer"));
            st.DepositOrder(new("job-exp", "a", "sub-exp", 1, "raw", "lab", "observer", 0, 1, 0, 5, 1));
            st.ReportPassiveChange(new("job-exp", "obs-exp-tamper", "observer", 0, "lab", 1, "sub-exp", 1, "raw", "cured", ExpiresAt: 10));
            st.Save();
        }
        TamperCheckpointAndExpectReject(mfTamper, slotTamper, w => w["batches"]!.AsArray()[0]!.AsObject().Remove("conditionExpiresAt"));
    }

    private static void TestDepartedWitnessAndStaleHolderRetention(string root)
    {
        string slot = Path.Combine(root, "passive-witness-lifecycle.sim");
        var mf = MakeManifest("witness-life");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("lab", [], [])], Execution: "host", Retention: 2));
        s.BindActor(new("a", "a", "tech"));
        s.AddNeed(new("a", "rest", 100));
        s.EnrollActor(new("a", "lab"));
        s.ReportFacility(Facility("a", "lab", 1, 0));
        s.BindActor(new("ext", "ext", "observer", Capabilities: ["witness"]));
        s.RecordLifecycle(new("arr-ext", 0, "ext", "arrive"));
        s.DefineProcedure(new("p", 1, [new("rechill", "warm", "cured", 1)])
        {
            PassiveTransitions = [new("coolLoss", "chilled", "warm"), new("cure", "warm", "cured")]
        });
        s.OpenOrder(new("ord-w", "a", "sub-w", 1, "chilled", "p", 1, "cured", "lab", "observer", 50, Source: "observer"));
        s.DepositOrder(new("ord-w", "a", "sub-w", 1, "chilled", "lab", "observer", 0, 1, 0, 10, 1));

        var pre = new PassiveChangeReport("ord-w", "obs-pre", "observer", 0, "lab", 1, "sub-w", 1,
            "chilled", "warm", ObserverId: "ext");
        Require(s.ReportPassiveChange(pre), "Present un-enrolled witness should attest.");
        s.RecordLifecycle(new("die-ext", 0, "ext", "death", Reason: "retired"));
        Require(!s.ReportPassiveChange(pre), "Replay of pre-departure observation must remain idempotent.");
        Reject<ArgumentException>(() => s.ReportPassiveChange(new("ord-w", "obs-post", "observer", 0, "lab", 1,
            "sub-w", 1, "warm", "cured", ObserverId: "ext")), "departed");

        // Holder's facility survey is at tick 0 with Retention = 2 -> stale at tick 2 even when Survey == null!
        s.AdvanceAutonomy(new(2, 16, 1));
        Reject<ArgumentException>(() => s.ReportPassiveChange(new("ord-w", "obs-stale", "observer", 2, "lab", 1,
            "sub-w", 1, "warm", "cured", ObserverId: "a", Survey: null)), "fresh");

        // Post-expiry and terminal passive resurrection rejection + post-expiry 'changed' refusal condition guard + caravan replay:
        string slotResurrect = Path.Combine(root, "passive-resurrect-guard.sim");
        var mfNet = new HostManifest(1, "resurrect-net", ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior", "network"]);
        using (var sr = EngineSession.Connect(mfNet, slotResurrect))
        {
            sr.DefineNeed(new("rest", 100, 0));
            sr.SetupAutonomy(new([new("lab", [], [])], Execution: "host"));
            sr.BindActor(new("a", "a", "tech"));
            sr.AddNeed(new("a", "rest", 100));
            sr.EnrollActor(new("a", "lab"));
            sr.ReportFacility(Facility("a", "lab", 1, 0));
            sr.BindActor(new("car-w", "car-w", "witness", Capabilities: ["witness"]));
            sr.DefineProcedure(new("p-res", 1,
            [
                new("rechill", "warm", "cured", 2),
                new("alt", "altIn", "cured", 1)
            ])
            {
                PassiveTransitions =
                [
                    new("loss", "raw", "warm"),
                    new("cure", "warm", "cured"),
                    new("spoil", "warm", "spoiled", Terminal: true),
                    new("forbidUnspoil", "spoiled", "warm")
                ]
            });

            // 1. In-transit witness replay remains idempotent even after NetworkTick advances & caravan dispatch:
            sr.OpenOrder(new("ord-exp-res", "a", "sub-er", 1, "raw", "p-res", 1, "cured", "lab", "observer", 50, Source: "observer"));
            sr.DepositOrder(new("ord-exp-res", "a", "sub-er", 1, "raw", "lab", "observer", 0, 1, 0, 10, 1));
            var netObs = new PassiveChangeReport("ord-exp-res", "obs-net", "observer", 0, "lab", 1, "sub-er", 1,
                "raw", "warm", ExpiresAt: 2, ObserverId: "car-w");
            Require(sr.ReportPassiveChange(netObs), "Pre-caravan witness report failed.");
            sr.DefineSettlement(new("s-a", 0, "alpha"));
            sr.DefineSettlement(new("s-b", 0, "beta"));
            sr.DefineRoute(new("rt-ab", 0, "r-ab", "alpha", "beta", 1, 4));
            sr.DispatchCaravan(new("car-1", 0, "c-1", "r-ab", "alpha", "beta", "car-w"));
            Require(!sr.ReportPassiveChange(netObs), "Replay of prior witness report must return false during caravan transit.");

            // Advance to tick 2 == ExpiresAt: passive resurrection out of expired batch rejected!
            sr.AdvanceAutonomy(new(2, 16, 1));
            Reject<ArgumentException>(() => sr.ReportPassiveChange(new("ord-exp-res", "obs-after-exp", "observer", 2,
                "lab", 1, "sub-er", 1, "warm", "cured")), "expired");
            sr.ReturnOrder(new("ord-exp-res", "a", "observer", 0, "lab", "sub-er", 1, "warm", 1, "observer"));

            // 2. Terminal batch rejects subsequent passive transition even if procedure defines a reverse edge:
            sr.OpenOrder(new("ord-term-res", "a", "sub-tr", 1, "warm", "p-res", 1, "cured", "lab", "observer", 50, Source: "observer"));
            sr.DepositOrder(new("ord-term-res", "a", "sub-tr", 1, "warm", "lab", "observer", 0, 1, 2, 10, 1));
            Require(sr.ReportPassiveChange(new("ord-term-res", "obs-term", "observer", 2, "lab", 1, "sub-tr", 1,
                "warm", "spoiled")), "Terminal transition failed.");
            Reject<ArgumentException>(() => sr.ReportPassiveChange(new("ord-term-res", "obs-unspoil", "observer", 2,
                "lab", 1, "sub-tr", 1, "spoiled", "warm")), "unrecoverable");
            sr.ReturnOrder(new("ord-term-res", "a", "observer", 0, "lab", "sub-tr", 1, "spoiled", 1, "observer"));

            // 3. Post-expiry 'changed' refusal condition transition rejected on carried pending operation:
            sr.OpenOrder(new("ord-op-exp", "a", "sub-oe", 1, "raw", "p-res", 1, "cured", "lab", "observer", 50, Source: "observer"));
            sr.DepositOrder(new("ord-op-exp", "a", "sub-oe", 1, "raw", "lab", "observer", 0, 1, 2, 10, 1));
            Require(sr.ReportPassiveChange(new("ord-op-exp", "obs-oe", "observer", 2, "lab", 1, "sub-oe", 1,
                "raw", "warm", ExpiresAt: 6)), "Initial loss failed.");
            sr.ReportPickup(new("ord-op-exp", "a", "sub-oe", 1, "warm", "lab", "observer", 0, 1, 1, 2, 1, "ready"));
            sr.AdvanceAutonomy(new(3, 16, 2)); // collect at tick 3
            ConfirmWorkStep(sr, "a", "warm");
            sr.AdvanceAutonomy(new(5, 16, 3)); // rechill starts at 3 -> waits at DueTick 5
            sr.AdvanceAutonomy(new(6, 16, 4)); // advance clock to tick 6 == ExpiresAt!
            var opStep = sr.ReadAutonomy(new("a")).Actor!.Step!;
            Reject<ArgumentException>(() => sr.RespondAutonomy(new("a", opStep.Token, false)
            {
                Work = new("ord-op-exp", "sub-oe", 1, "altIn", "lab", "observer", Failure: "changed")
            }));
            ConfirmWorkStep(sr, "a", "warm", success: false, failure: "unavailable");
            Require(sr.OrderStatus(new("ord-op-exp")).Blocker == "expired", "Expected expired blocker after refusal.");
        }
    }

    private static void TestShortageReclaimMultiGenAndUnclaimedSpoilage(string root)
    {
        string slot = Path.Combine(root, "passive-shortage-multigen.sim");
        var mf = MakeManifest("shortage-multi");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("lab", [], [])], Execution: "host"));
            foreach (var who in new[] { "a", "b" })
            {
                s.BindActor(new(who, who, "tech"));
                s.AddNeed(new(who, "rest", 100));
                s.EnrollActor(new(who, "lab"));
                s.ReportFacility(Facility(who, "lab", 1, 0));
            }
            s.DefineProcedure(new("cure2", 1,
            [
                new("prep", "raw", "warm", 1),
                new("reheat", "warm", "warm2", 1),
                new("bake", "warm2", "cured", 2)
            ])
            {
                PassiveTransitions =
                [
                    new("step1", "raw", "warm"),
                    new("step2", "warm", "warm2"),
                    new("spoil", "warm", "spoiled", Terminal: true)
                ]
            });

            // Path A (b.Last == null): deposit rev 1 -> passive -> reclaim -> claim b -> deposit rev 2
            s.PostShortageOrder(new("t-a", "ord-a", "sub-a", 1, "raw", "cure2", 1, "cured", "lab", "observer", 50, Source: "observer"));
            Require(s.ClaimShortageOrder(new("t-a", "a", "observer", 1, 0)), "Claim t-a failed.");
            s.DepositOrder(new("ord-a", "a", "sub-a", 1, "raw", "lab", "observer", s.OrderStatus(new("ord-a")).Assignment, 1, 0, 10, 1));
            Require(s.ReportPassiveChange(new("ord-a", "obs-a1", "observer", 0, "lab", 1, "sub-a", 1, "raw", "warm")), "obs-a1 failed.");
            Require(s.ReleaseShortageOrder(new("t-a", "a", "observer", 2, 0, "reclaim-a", SiteId: "lab", DepositRevision: 1, ReclaimedBy: "observer")),
                "Release t-a failed.");
            Require(s.ClaimShortageOrder(new("t-a", "b", "observer", 3, 0)), "Re-claim t-a by b failed.");
            s.DepositOrder(new("ord-a", "b", "sub-a", 1, "warm", "lab", "observer", s.OrderStatus(new("ord-a")).Assignment, 2, 0, 10, 1));

            // Path B (b.Last != null refused): collect refused -> passive -> reclaim -> deposit rev 2
            s.PostShortageOrder(new("t-b", "ord-b", "sub-b", 1, "raw", "cure2", 1, "cured", "lab", "observer", 50, Source: "observer"));
            Require(s.ClaimShortageOrder(new("t-b", "a", "observer", 1, 0)), "Claim t-b failed.");
            long assignB = s.OrderStatus(new("ord-b")).Assignment;
            s.DepositOrder(new("ord-b", "a", "sub-b", 1, "raw", "lab", "observer", assignB, 1, 0, 1, 1));
            Require(s.ReportPassiveChange(new("ord-b", "obs-b1", "observer", 0, "lab", 1, "sub-b", 1, "raw", "warm", ExpiresAt: 20)),
                "obs-b1 failed.");
            s.ReportPickup(new("ord-b", "a", "sub-b", 1, "warm", "lab", "observer", assignB, 1, 1, 0, 1, "ready"));
            s.AdvanceAutonomy(new(1, 16, 1));
            ConfirmWorkStep(s, "a", "warm", success: false, failure: "unavailable");
            Require(s.ReportPassiveChange(new("ord-b", "obs-b2", "observer", 1, "lab", 1, "sub-b", 1, "warm", "warm2")),
                "obs-b2 failed.");
            Require(s.ReleaseShortageOrder(new("t-b", "a", "observer", 2, 1, "reclaim-b", SiteId: "lab", DepositRevision: 1, ReclaimedBy: "observer")),
                "Release t-b failed.");
            Require(s.ClaimShortageOrder(new("t-b", "a", "observer", 3, 1)), "Re-claim t-b failed.");
            s.DepositOrder(new("ord-b", "a", "sub-b", 1, "warm2", "lab", "observer", s.OrderStatus(new("ord-b")).Assignment, 2, 1, 10, 1));

            using (var fork = s.Fork(new ForkOptions(MaxOperations: 4, MaxTickAdvance: 4)))
            {
                Require(fork.OrderStatus(new("ord-a")).Condition == "warm" &&
                    fork.OrderStatus(new("ord-b")).Condition == "warm2",
                    "Fork reopen failed after multi-gen shortage reclaim.");
            }
            s.Save();
        }
        using (var reopened = EngineSession.Connect(mf, slot))
        {
            Require(reopened.OrderStatus(new("ord-a")).Condition == "warm" &&
                reopened.OrderStatus(new("ord-b")).Condition == "warm2",
                "Reopened multi-gen shortage state mismatch.");
        }

        // Delivered receipt proof condition mismatch tamper defense:
        string slotDeliv = Path.Combine(root, "passive-deliv-tamper.sim");
        var mfDeliv = MakeManifest("deliv-tamper");
        using (var sd = EngineSession.Connect(mfDeliv, slotDeliv))
        {
            sd.DefineNeed(new("rest", 100, 0));
            sd.SetupAutonomy(new([new("lab", [], [])], Execution: "host"));
            sd.BindActor(new("a", "a", "tech"));
            sd.AddNeed(new("a", "rest", 100));
            sd.EnrollActor(new("a", "lab"));
            sd.ReportFacility(Facility("a", "lab", 1, 0));
            sd.DefineProcedure(new("p", 1, [new("prep", "raw", "cured", 1)])
            {
                PassiveTransitions = [new("cure", "raw", "cured")]
            });
            sd.OpenOrder(new("ord-d", "a", "sub-d", 1, "raw", "p", 1, "cured", "lab", "observer", 50, Source: "observer"));
            sd.DepositOrder(new("ord-d", "a", "sub-d", 1, "raw", "lab", "observer", 0, 1, 0, 1, 1));
            sd.ReportPassiveChange(new("ord-d", "obs-d", "observer", 0, "lab", 1, "sub-d", 1, "raw", "cured"));
            sd.ReportPickup(new("ord-d", "a", "sub-d", 1, "cured", "lab", "observer", 0, 1, 1, 0, 1, "ready"));
            sd.AdvanceAutonomy(new(1, 16, 1));
            ConfirmWorkStep(sd, "a", "cured");
            sd.AdvanceAutonomy(new(2, 16, 2));
            ConfirmWorkStep(sd, "a", "cured");
            Require(sd.OrderStatus(new("ord-d")).Status == "delivered", "Expected delivered status.");
            sd.Save();
        }
        TamperCheckpointAndExpectReject(mfDeliv, slotDeliv, w => w["batches"]!.AsArray()[0]!["proof"]!["condition"] = "wrong");

        // Unclaimed deposited shortage batch hits spoilage while unclaimed + reclaimable CancelShortageOrder:
        string slotUnclaimed = Path.Combine(root, "passive-shortage-unclaimed-spoil.sim");
        var mfUnclaimed = MakeManifest("shortage-unclaimed");
        using (var su = EngineSession.Connect(mfUnclaimed, slotUnclaimed))
        {
            su.DefineNeed(new("rest", 100, 0));
            su.SetupAutonomy(new([new("hub", ["lab"], []), new("lab", ["hub"], [])], Execution: "host"));
            su.BindActor(new("a", "a", "tech"));
            su.AddNeed(new("a", "rest", 100));
            su.EnrollActor(new("a", "lab"));
            su.ReportFacility(Facility("a", "lab", 1, 0));
            su.DefineProcedure(new("cure2", 1,
            [
                new("prep", "raw", "warm", 1),
                new("bake", "warm", "cured", 2)
            ])
            {
                PassiveTransitions =
                [
                    new("step1", "raw", "warm"),
                    new("spoil", "warm", "spoiled", Terminal: true)
                ]
            });
            su.ReportCapacity(new("lab", "rack-1", "observer", 1, 0, 1, true, "custody"));
            su.PostShortageOrder(new("t-spoil", "ord-spoil", "sub-spoil", 1, "raw", "cure2", 1, "cured", "hub", "observer", 50, Source: "observer"));
            Require(su.ClaimShortageOrder(new("t-spoil", "a", "observer", 1, 0)), "Claim t-spoil failed.");
            su.DepositOrder(new("ord-spoil", "a", "sub-spoil", 1, "raw", "lab", "observer", su.OrderStatus(new("ord-spoil")).Assignment, 1, 0, 10, 1)
            {
                CapacityId = "rack-1"
            });
            Require(su.ReleaseShortageOrder(new("t-spoil", "a", "observer", 2, 0, "leave-unclaimed", SiteId: "lab", DepositRevision: 1)),
                "Leave-unclaimed release failed.");
            Require(su.RetireActor(new(mfUnclaimed.World, "loss-a", "a", 1, 0, 0, "retired")),
                "Retiring free worker a failed.");
            Require(su.ReportPassiveChange(new("ord-spoil", "obs-u1", "observer", 0, "lab", 1, "sub-spoil", 1, "raw", "warm", ExpiresAt: 15)),
                "Unclaimed passive step1 failed.");
            var midView = su.OrderStatus(new("ord-spoil"));
            Require(midView.Status == "open" && midView.ConditionExpiresAt == 15 && midView.LastPassiveChange?.ObservationId == "obs-u1",
                $"Unclaimed OrderStatus must expose passive expiry/observation (got {midView.Status}/{midView.ConditionExpiresAt}).");
            Require(su.ReportPassiveChange(new("ord-spoil", "obs-u2", "observer", 0, "lab", 1, "sub-spoil", 1, "warm", "spoiled")),
                "Unclaimed spoilage failed.");

            Reject<ArgumentException>(() => su.ClaimShortageOrder(new("t-spoil", "a", "observer", 3, 0)));
            Reject<ArgumentException>(() => su.ReleaseShortageOrder(new("t-spoil", "a", "observer", 3, 0, "nope")));
            Reject<ArgumentException>(() => su.ReturnOrder(new("ord-spoil", "a", "observer", 1, "lab", "sub-spoil", 1, "spoiled", 1, "observer")));
            Reject<ArgumentException>(() => su.ReviseHabitat(new(1, "retire", "lab")));
            Reject<ArgumentException>(() => su.CancelShortageOrder(new("t-spoil", "observer", 0, "spoiled")),
                "Reclaim stationary custody");

            Require(su.CancelShortageOrder(new("t-spoil", "observer", 0, "spoiled", SiteId: "lab", DepositRevision: 1, ReclaimedBy: "observer")),
                "Reclaimable CancelShortageOrder should succeed.");
            Require(!su.CancelShortageOrder(new("t-spoil", "observer", 0, "spoiled", SiteId: "lab", DepositRevision: 1, ReclaimedBy: "observer")),
                "Idempotent reclaim CancelShortageOrder should return false.");
            Require(su.ShortageStatus(new("t-spoil")).Tickets.Single().Status == "cancelled", "Expected cancelled ticket.");
            Require(su.CapacityStatus(new("lab")).Pools.Single().Occupied == 0, "CancelShortageOrder reclaim must free rack-1.");
            Require(su.ReviseHabitat(new(1, "retire", "lab")), "Retire lab should succeed after reclaimable cancel.");
            su.Save();
        }
        using (var reopenedUnclaimed = EngineSession.Connect(mfUnclaimed, slotUnclaimed))
        {
            Require(reopenedUnclaimed.ShortageStatus(new("t-spoil")).Tickets.Single().Status == "cancelled" &&
                reopenedUnclaimed.OrderStatus(new("ord-spoil")).Deposit == null,
                "Reopened reclaimed shortage cancel mismatch.");
        }
    }
}
