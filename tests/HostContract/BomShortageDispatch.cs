#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class BomShortageDispatchContract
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

    public static void Check(string directory)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("multiInputBom", out var bomCap) && bomCap.Module == "behavior" && bomCap.Version == 1,
            "Missing multiInputBom v1 capability.");
        Require(caps.TryGetValue("shortageDispatch", out var sdCap) && sdCap.Module == "behavior" && sdCap.Version == 1,
            "Missing shortageDispatch v1 capability.");

        // 1. Legacy single-input parity check: unused optional BOM/shortage fields must omit from JSON.
        string paritySlot = Path.Combine(directory, "v4s3-parity.sim");
        var parityManifest = new HostManifest(1, "v4-s3-parity", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var s = EngineSession.Connect(parityManifest, paritySlot))
        {
            s.BindActor(new("hk-p1", "p1", "worker", [], [], [], []));
            s.DefineNeed(new("n", 100, 0));
            s.DefineResource(new("part", 20));
            s.AddNeed(new("p1", "n", 100));
            s.SupplyTarget(new("bin-p", "part", 10, 1));
            s.SetupAutonomy(new([new("bench", [], ["bin-p"])], Execution: "host"));
            s.EnrollActor(new("p1", "bench"));
            s.DefineProcedure(new("legacy", 1, [new("op1", "raw", "done", 1, Tool: "wrench", Resource: "part", Units: 1)]));
            s.ReportFacility(new("p1", "bench", "ops", 1, 0, true, true, ["wrench"]));
            s.OpenOrder(new("ord-p", "p1", "item-p", 2, "raw", "legacy", 1, "done", "bench", "ops", 20));
            s.AdvanceAutonomy(new(0, 8, 1));
            s.Save();
        }
        byte[] rawParity = File.ReadAllBytes(paritySlot);
        int nlParity = Array.IndexOf(rawParity, (byte)'\n');
        var rootNode = JsonNode.Parse(rawParity[(nlParity + 1 + 32)..])!.AsObject();
        var autonomyNode = rootNode["behavior"]!["autonomy"]!.AsObject();
        var workNode = autonomyNode["work"]!.AsObject();
        var opObj = workNode["procedures"]![0]!["operations"]![0]!.AsObject();
        var batchObj = workNode["batches"]![0]!.AsObject();
        var workIntentObj = autonomyNode["minds"]![0]!["step"]!["work"]!.AsObject();
        Require(!workNode.ContainsKey("shortagePool") &&
                !opObj.ContainsKey("inputs") &&
                !opObj.ContainsKey("tools") &&
                !batchObj.ContainsKey("shortageTicketId") &&
                !batchObj.ContainsKey("unclaimed") &&
                !workIntentObj.ContainsKey("tools") &&
                !workIntentObj.ContainsKey("inputReservations"),
            "Unused BOM/shortage fields leaked into legacy WorkImage JSON.");

        // 2. BOM validation, atomic reservation, reconciliation guard, cancellation, and reload.
        string bomSlot = Path.Combine(directory, "v4s3-bom.sim");
        var bomManifest = new HostManifest(1, "v4-s3-bom", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = "br2" };
        using (var s = EngineSession.Connect(bomManifest, bomSlot))
        {
            s.BindActor(new("hk-w1", "w1", "fabricator", [], [], ["caster", "inspector"], []));
            s.BindActor(new("hk-w2", "w2", "fabricator", [], [], ["caster", "inspector"], []));
            s.DefineNeed(new("stamina", 100, 0));
            s.DefineResource(new("ore", 30));
            s.DefineResource(new("flux", 30));
            s.DefineResource(new("coolant", 30));
            s.AddNeed(new("w1", "stamina", 100));
            s.AddNeed(new("w2", "stamina", 100));
            s.SupplyTarget(new("bin-ore", "ore", 6, 1));
            s.SupplyTarget(new("bin-flux", "flux", 1, 1)); // deliberately short for qty=2 (needs 2)
            s.SetupAutonomy(new([new("bay", [], ["bin-ore", "bin-flux"])], Execution: "host"));
            s.EnrollActor(new("w1", "bay"));
            s.EnrollActor(new("w2", "bay"));

            // Validation rejections
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-1", 1,
                [new("op", "a", "b", 1, Resource: "ore", Units: 1) { Inputs = [new("ore", 1)] }])));
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-2", 1,
                [new("op", "a", "b", 1, Tool: "kiln") { Tools = ["kiln"] }])));
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-3", 1,
                [new("op", "a", "b", 1) { Inputs = [] }])));
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-4", 1,
                [new("op", "a", "b", 1) { Inputs = [new("ore", 1), new("ore", 2)] }])));
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-5", 1,
                [new("op", "a", "b", 1) { Inputs = [new("unknown-res", 1)] }])));
            Reject<ArgumentException>(() => s.DefineProcedure(new("bad-6", 1,
                [new("op", "a", "b", 1) { Tools = ["crucible", "crucible"] }])));

            var castOp = new Operation("cast", "raw", "casted", 3, Capability: "caster")
            {
                Inputs = [new("ore", 2), new("flux", 1)],
                Tools = ["crucible", "tongs"]
            };
            var inspectOp = new Operation("inspect", "casted", "verified", 1, Capability: "inspector");
            Require(s.DefineProcedure(new("alloy-proc", 1, [castOp, inspectOp])), "Failed to define BOM procedure.");
            Require(!s.DefineProcedure(new("alloy-proc", 1, [castOp, inspectOp])), "Replay should return false.");

            s.OpenOrder(new("ord-1", "w1", "batch-1", 2, "raw", "alloy-proc", 1, "verified", "bay", "ops", 40));
            // Missing 1 tool -> equipment blocker, zero reservations
            s.ReportFacility(new("w1", "bay", "ops", 1, 0, true, true, ["crucible"]));
            var stEquip = s.OrderStatus(new("ord-1"));
            Require(stEquip.Blocker == "equipment" &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 0 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 0,
                "Missing second tool must block without partial reservation.");

            // Both tools present, flux insufficient -> stock blocker, zero partial reservation on ore
            s.ReportFacility(new("w1", "bay", "ops", 2, 0, true, true, ["crucible", "tongs"]));
            var stStock = s.OrderStatus(new("ord-1"));
            Require(stStock.Blocker == "stock" &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 0 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 0,
                "Insufficient second BOM ingredient must not partially reserve first ingredient.");

            // Top up flux -> atomic reservation of both ore (4) and flux (2)
            s.SupplyTarget(new("bin-flux", "flux", 3, 2)); // total 4
            var b1 = s.AdvanceAutonomy(new(0, 8, 1));
            var step = b1.Events.Single(e => e.ActorId == "w1").Step!;
            Require(step.Purpose == "operate" &&
                    step.Work!.InputReservations!.Length == 2 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 4 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 2,
                "BOM step did not reserve both inputs atomically.");

            // Value equality across WorkIntent copy with cloned arrays
            var stepWork = step.Work!;
            var wClone = stepWork with
            {
                Tools = stepWork.Tools!.ToArray(),
                InputReservations = stepWork.InputReservations!.ToArray()
            };
            Require(stepWork == wClone && stepWork.GetHashCode() == wClone.GetHashCode(),
                "WorkIntent value equality broken on BOM arrays.");

            // ReconcileTarget cannot drop below reserved units on either BOM target
            Reject<ArgumentException>(() =>
                s.ReconcileTarget(new(bomManifest.World, "bin-ore", 3, 1, 0, "ops", "audit")),
                "reserved");
            Reject<ArgumentException>(() =>
                s.ReconcileTarget(new(bomManifest.World, "bin-flux", 1, 1, 0, "ops", "audit")),
                "reserved");

            // Cancel pre-due at tick 1 -> atomic release of both targets
            var b2 = s.AdvanceAutonomy(new(1, 8, 2));
            Require(b2.Tick == 1, "Expected tick 1.");
            var cancelProof = new WorkProof("ord-1", "batch-1", 2, "raw", "bay", "ops", "interrupted");
            var cancelEv = s.CancelOperation(new("w1", step.Token, "ord-1", "ops", 0, 1, 1, "cancel-bom-1", true, cancelProof));
            Require(cancelEv.Kind == "cancelled" &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 0 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 0,
                "BOM cancellation did not atomically release all reserved inputs.");

            // Restart step at tick 1 and save while pending to verify reload preserves BOM reservations
            s.ReportFacility(new("w1", "bay", "ops", 3, 1, true, true, ["crucible", "tongs"]));
            s.AdvanceAutonomy(new(2, 8, 3));
            Require(s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 4 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 2,
                "BOM re-reservation failed after cancellation.");
            s.Save();
        }
        using (var s = EngineSession.Connect(bomManifest, bomSlot))
        {
            Require(s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock!.Reserved == 4 &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock!.Reserved == 2,
                "Restored BOM reservation lost after reopen.");
            var b4 = s.AdvanceAutonomy(new(4, 8, 4));
            var ev = b4.Events.Single(e => e.ActorId == "w1");
            Require(ev.Kind == "awaiting", "Expected awaiting host confirmation at due tick 4.");
            var res = s.RespondAutonomy(new("w1", ev.Step!.Token, true)
            {
                Work = new("ord-1", "batch-1", 2, "casted", "bay", "ops")
            });
            Require(res.Kind == "processed" &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-ore")).Stock is { Units: 2, Reserved: 0 } &&
                    s.ReadBehavior(new BehaviorQuery(TargetId: "bin-flux")).Stock is { Units: 2, Reserved: 0 },
                "Confirmed BOM step did not consume both reserved targets cleanly.");
            // Deliver remaining steps
            s.AdvanceAutonomy(new(5, 8, 5));
            var step2 = s.ReadAutonomy(new("w1")).Actor!.Step!;
            s.RespondAutonomy(new("w1", step2.Token, true) { Work = new("ord-1", "batch-1", 2, "verified", "bay", "ops") });
            s.AdvanceAutonomy(new(6, 8, 6));
            var stepDel = s.ReadAutonomy(new("w1")).Actor!.Step!;
            var del = s.RespondAutonomy(new("w1", stepDel.Token, true) { Work = new("ord-1", "batch-1", 2, "verified", "bay", "ops") });
            Require(del.Kind == "delivered" && s.OrderStatus(new("ord-1")).Status == "delivered",
                "Failed to complete and deliver BOM order after reload.");
        }

        // 3. Shortage-to-Order dispatch: Workday exclusion, threshold trigger, single claimant, timeout, revocation + partial custody, retire, commerceRef.
        string sdSlot = Path.Combine(directory, "v4s3-shortage.sim");
        var sdManifest = new HostManifest(
            1,
            "v4-s3-shortage",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes", "placeIds", "goodIds"],
            ["identity", "economy", "commerce", "workday", "behavior"]);
        using (var s = EngineSession.Connect(sdManifest, sdSlot))
        {
            s.OpenAccount(new("buyer", "coin", 100));
            s.OpenAccount(new("worker-acc", "coin", 0));
            s.BindActor(new("hk-buyer", "buyer", "patron", [], [], [], []));
            s.BindActor(new("hk-wd", "wd", "hauler", [], [], ["caster", "inspector"], ["paidWork"]));
            s.BindActor(new("hk-a1", "a1", "smith", [], [], ["caster"], ["paidWork"]));
            s.BindActor(new("hk-a2", "a2", "smith", [], [], ["caster", "inspector"], ["paidWork"]));
            s.BindActor(new("hk-a3", "a3", "trainee", [], [], [], [])); // lacks caster & paidWork
            s.BindActor(new("hk-rem", "rem", "smith", [], [], ["inspector"], ["paidWork"])); // remote site worker
            s.BindActor(new("hk-juv", "juv", "ward", [], [], ["caster", "inspector"], ["paidWork"]));
            s.RecordLifecycle(new("arr-a1", 0, "a1", "arrive", HomeSite: "shop"));
            s.RecordLifecycle(new("arr-juv", 0, "juv", "arrive", Stage: "juvenile", HomeSite: "shop", CanWork: false));

            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("ingot", 20));
            s.SupplyTarget(new("shelf-ingot", "ingot", 6, 1));
            foreach (string id in new[] { "a1", "a2", "a3", "rem", "juv" }) s.AddNeed(new(id, "energy", 100));

            s.SetUpWorkday(new(
                [new("wd", "shop", "worker-acc")],
                [new("shop->stall", "shop", "stall", "plate", "buyer", 2, 1, 1, 1, 1)]));
            s.SetupAutonomy(new([new("shop", ["annex"], ["shelf-ingot"]), new("annex", ["shop"], [])], Execution: "host"));
            foreach (string id in new[] { "a1", "a2", "a3", "juv" }) s.EnrollActor(new(id, "shop"));
            s.EnrollActor(new("rem", "annex"));
            Reject<ArgumentException>(() => s.EnrollActor(new("wd", "shop")), "workday");

            s.DefineProcedure(new("craft", 1, [
                new("melt", "raw", "melted", 2, Capability: "caster", Resource: "ingot", Units: 1),
                new("finish", "melted", "plate", 1, Capability: "inspector")
            ]));

            // Commerce open shortage reference
            s.Trade(new("c-short", "shortage", "buyer", 0, Site: "shop", Good: "plate", Units: 1));
            Reject<ArgumentException>(() =>
                s.PostShortageOrder(new("t-bad-ref", "so-bad", "sub-bad", 1, "raw", "craft", 1, "plate", "shop", "ops", 50,
                    CommerceReference: "nonexistent-ref")));

            // Post threshold-triggered shortage ticket (waiting while shelf-ingot Available=6 >= 4)
            s.BeginDeltaFeed(new(Capacity: 64));
            var waitTicket = new ShortageOrder("t-th", "so-th", "sub-th", 1, "raw", "craft", 1, "plate", "shop", "ops", 60,
                Importance: 70, RequirePaidWork: true, ShortageTargetId: "shelf-ingot", ShortageThreshold: 4,
                CommerceReference: "c-short", ClaimTimeout: 3);
            Require(s.PostShortageOrder(waitTicket), "Expected waiting shortage ticket to post.");
            Require(!s.PostShortageOrder(waitTicket), "Idempotent PostShortageOrder replay must return false.");
            Require(s.ShortageStatus(new("t-th")).Tickets.Single().Status == "waiting", "Ticket should start waiting.");

            // Claiming while waiting fails
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "a1", "ops", 1, 0)));

            // Reconcile shelf below threshold (6 -> 3 < 4) -> opens automatically & emits DeltaFeed
            s.ReconcileTarget(new(sdManifest.World, "shelf-ingot", 3, 1, 0, "ops", "drawdown"));
            Require(s.ShortageStatus(new("t-th")).Tickets.Single().Status == "open", "Ticket must open on threshold crossing.");
            var deltas = s.PollDeltas(new(0, 32));
            Require(deltas.Entries.Any(e => e.Kind == "shortageOpened" && e.ReferenceId == "t-th"),
                "Missing shortageOpened DeltaFeed entry.");

            // Workday worker and !CanWork lifecycle participant excluded from ClaimShortageOrder
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "wd", "ops", 1, 0)), "workday");
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "juv", "ops", 1, 0)), "eligibility");
            // Trainee a3 lacks capability + paidWork
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "a3", "ops", 1, 0)));

            // Manual single-claimant check: a1 claims, second actor a2 cannot claim same token; OpenOrder cannot match active shortage OrderId; stage(canWork:false) blocked while holding custody
            Require(s.ClaimShortageOrder(new("t-th", "a1", "ops", 1, 0)), "Expected a1 to claim t-th.");
            Reject<ArgumentException>(() => s.OpenOrder(new("so-th", "a2", "sub-th", 1, "raw", "craft", 1, "plate", "shop", "ops", 60)));
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("stg-a1", 0, "a1", "stage", Stage: "retired", CanWork: false)));
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "a2", "ops", 1, 0)));
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "a2", "ops", 2, 0)));

            // Timeout auto-requeue at tick 3 (ClaimTimeout=3) without partial loss: Advance to tick 3 (a1 stalled without facility reports)
            s.AdvanceAutonomy(new(3, 16, 1));
            var stAfterTimeout = s.ShortageStatus(new("t-th")).Tickets.Single();
            Require(stAfterTimeout.Status == "claimed" && stAfterTimeout.Claimant == "a2" &&
                    stAfterTimeout.ClaimExpiresAt == 6,
                $"Expected auto-requeue on timeout and re-claim by a2, got {stAfterTimeout.Status}/{stAfterTimeout.Claimant}.");
            // Advance to tick 6: a2 times out at tick 6, a1's cooldown has ended so a1 re-claims cleanly!
            s.AdvanceAutonomy(new(6, 16, 2));
            var stAfterSecondTimeout = s.ShortageStatus(new("t-th")).Tickets.Single();
            Require(stAfterSecondTimeout.Status == "claimed" && stAfterSecondTimeout.Claimant == "a1" &&
                    stAfterSecondTimeout.ClaimExpiresAt == 9,
                $"Expected tick-6 timeout of a2 and clean reclaim by a1, got {stAfterSecondTimeout.Status}/{stAfterSecondTimeout.Claimant}.");
            // Untouched RetireActor on another actor (after handing off or on a fresh ticket) auto-requeues ticket to open!
            s.BindActor(new("hk-u1", "u1", "temp", [], [], ["caster"], []));
            s.AddNeed(new("u1", "energy", 100));
            s.EnrollActor(new("u1", "shop"));
            s.PostShortageOrder(new("t-ret", "so-ret", "sub-ret", 1, "raw", "craft", 1, "plate", "shop", "ops", 60,
                RequiredCapability: "caster", ClaimTimeout: 5));
            s.ClaimShortageOrder(new("t-ret", "u1", "ops", 1, 6));
            Require(s.RetireActor(new(sdManifest.World, "loss-u1", "u1", 1, 0, 6, "retired")),
                "Untouched shortage claimant must be allowed to retire and auto-requeue.");
            var retView = s.ShortageStatus(new("t-ret")).Tickets.Single();
            Require(retView.Status == "open" && retView.LastReleaseReason == "retired" && retView.Claimant == null,
                "Retiring untouched shortage claimant did not requeue ticket to open.");
            s.CancelShortageOrder(new("t-ret", "ops", 6, "noLongerNeeded"));
            Require(s.ShortageStatus(new("t-ret")).Tickets.Single().Status == "cancelled",
                "Expected cancelled status on t-ret.");
            s.Save();
        }
        // Reopen & verify revocation with partial custody (a1 does Step 1, gets revoked, cannot retire until explicit release, a2 finishes Step 2 + delivers)
        using (var s = EngineSession.Connect(sdManifest, sdSlot))
        {
            long tickNow = s.ReadAutonomy(new()).Tick;
            s.ReportFacility(new("a1", "shop", "ops", 1, tickNow, true, true, []));
            s.AdvanceAutonomy(new(tickNow + 2, 16, 3));
            var stepMelt = s.ReadAutonomy(new("a1")).Actor!.Step!;
            s.RespondAutonomy(new("a1", stepMelt.Token, true) { Work = new("so-th", "sub-th", 1, "melted", "shop", "ops") });
            // Revoke a1's caster tag while holding partial custody (Completed=1, Condition="melted")
            s.BindActor(new("hk-a1", "a1", "smith", [], [], [], ["paidWork"], ExpectedRevision: 1));
            long tNext = s.ReadAutonomy(new()).Tick;
            s.AdvanceAutonomy(new(tNext + 1, 16, 4));
            var tView = s.ShortageStatus(new("t-th")).Tickets.Single();
            Require(tView.Status == "claimed" && tView.Claimant == "a1" && tView.Condition == "melted" &&
                    tView.Completed == 1 && tView.ClaimExpiresAt == null,
                "Partial custody must be preserved and ClaimExpiresAt cleared across progress and revocation.");
            Reject<ArgumentException>(() => s.RetireActor(new(sdManifest.World, "loss-a1", "a1", 2, 0, tNext + 1, "quit")),
                "custody");
            // Explicit release preserves Condition, Completed & SiteId ("shop") and prevents cross-site claim by "rem" at "annex"
            s.ReleaseShortageOrder(new("t-th", "a1", "ops", tView.ClaimRevision + 1, tNext + 1, "revoked", SiteId: "shop"));
            var releasedView = s.ShortageStatus(new("t-th")).Tickets.Single();
            var ordReleasedView = s.OrderStatus(new("so-th"));
            Require(releasedView.Status == "open" && releasedView.Condition == "melted" && releasedView.Completed == 1 &&
                    ordReleasedView.SiteId == "shop",
                "ReleaseShortageOrder lost partial custody condition/completed count or release siteId.");
            Reject<ArgumentException>(() => s.ClaimShortageOrder(new("t-th", "rem", "ops", releasedView.ClaimRevision + 1, tNext + 1)),
                "eligibility");
            // Cannot retire custody site while unclaimed partial batch sits there
            Reject<ArgumentException>(() => s.ReviseHabitat(new(1, "retire", "shop")));
            // Now a2 autonomously claims and finishes "finish" + "deliver"!
            s.ReportFacility(new("a2", "shop", "ops", 1, tNext + 1, true, true, []));
            s.AdvanceAutonomy(new(tNext + 2, 16, 5));
            var stepFinish = s.ReadAutonomy(new("a2")).Actor!.Step!;
            s.RespondAutonomy(new("a2", stepFinish.Token, true) { Work = new("so-th", "sub-th", 1, "plate", "shop", "ops") });
            s.AdvanceAutonomy(new(tNext + 3, 16, 6));
            var stepDeliver = s.ReadAutonomy(new("a2")).Actor!.Step!;
            var done = s.RespondAutonomy(new("a2", stepDeliver.Token, true) { Work = new("so-th", "sub-th", 1, "plate", "shop", "ops") });
            Require(done.Kind == "delivered" && s.ShortageStatus(new("t-th")).Tickets.Single().Status == "delivered",
                "a2 did not complete and deliver partially processed shortage ticket.");
        }

        // 4. Habitat detach threshold trigger + replay, parked Unclaimed release + skills, and 4096 batch capacity reservation + reload.
        string edgeSlot = Path.Combine(directory, "v4s3-edge.sim");
        var edgeManifest = new HostManifest(
            1,
            "v4-s3-edge",
            ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
            ["identity", "economy", "skills", "behavior"]);
        using (var s = EngineSession.Connect(edgeManifest, edgeSlot))
        {
            s.BindActor(new("hk-m", "master", "smith", [], [], [], []));
            s.BindActor(new("hk-app", "app", "apprentice", [], [], ["caster"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("ingot", 20));
            s.SupplyTarget(new("bin-det", "ingot", 10, 1));
            s.AddNeed(new("master", "energy", 100));
            s.AddNeed(new("app", "energy", 100));
            s.SetupAutonomy(new([new("hall", [], ["bin-det"])], Execution: "host"));
            s.EnrollActor(new("master", "hall"));
            s.EnrollActor(new("app", "hall"));
            s.DefineProcedure(new("p1", 1, [new("melt", "raw", "done", 1, Capability: "caster", Resource: "ingot", Units: 1)]));

            s.BeginDeltaFeed(new(Capacity: 64));
            var detOrder = new ShortageOrder("t-det", "so-det", "sub-det", 1, "raw", "p1", 1, "done", "hall", "ops", 5,
                ShortageTargetId: "bin-det", ShortageThreshold: 5);
            Require(s.PostShortageOrder(detOrder), "Failed to post detach-watched shortage.");
            // Detaching the watched target drops available to 0 and immediately opens ticket + emits shortageOpened; exact PostShortageOrder replay still returns false!
            s.ReviseHabitat(new(1, "detach", "hall", "bin-det"));
            Require(s.ShortageStatus(new("t-det")).Tickets.Single().Status == "open", "Detach did not open waiting shortage.");
            Require(!s.PostShortageOrder(detOrder), "Idempotent PostShortageOrder replay failed after detach.");
            // Claim & explicit release leaves Unclaimed = true on batch, then park behavior and verify skills apprentice shift is NOT falsely blocked!
            Require(s.ClaimShortageOrder(new("t-det", "app", "ops", 1, 0)), "Expected app to claim t-det.");
            Require(s.ReleaseShortageOrder(new("t-det", "app", "ops", 2, 0, "handoff")), "Expected app release to succeed.");
            s.StartApprenticeship(new("app-s", 0, "c-1", "master", "app", "craft", "hall", 2));

            // Advance to Deadline=5 while open and confirm shortageExpired delta
            s.AdvanceAutonomy(new(5, 16, 1));
            Require(s.ShortageStatus(new("t-det")).Tickets.Single().Status == "expired", "Shortage did not expire at Deadline.");
            var expDeltas = s.PollDeltas(new(0, 64));
            Require(expDeltas.Entries.Any(e => e.Kind == "shortageOpened" && e.ReferenceId == "t-det") &&
                    expDeltas.Entries.Any(e => e.Kind == "shortageExpired" && e.ReferenceId == "t-det"),
                "Missing shortageOpened or shortageExpired DeltaFeed entry.");

            // Test parked behavior Unclaimed!=true in CheckSkillsParticipantFree (at tick 1 < parkedBeh.Tick=5)
            s.Configure(new(1, edgeManifest.World, ["actorIds", "accountIds", "openingBalances"], ["identity", "economy", "skills"]));
            Require(s.CompleteApprenticeshipShift(new("sh-1", 1, "c-1", "hall")),
                "Former unclaimed shortage claimant was falsely blocked while behavior was parked.");
        }

        // Batch capacity reservation (ReservedBatchSlots <= 4096) across OpenOrder + uninitialized ShortageOrder
        string capSlot = Path.Combine(directory, "v4s3-cap.sim");
        var capManifest = new HostManifest(1, "v4-s3-cap", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using (var s = EngineSession.Connect(capManifest, capSlot))
        {
            s.BindActor(new("hk-c1", "c1", "worker", [], [], [], []));
            s.DefineNeed(new("n", 100, 0));
            s.DefineResource(new("part", 10));
            s.SupplyTarget(new("bin-c", "part", 5, 1));
            s.SetupAutonomy(new([new("bay", [], ["bin-c"])], Execution: "host"));
            s.DefineProcedure(new("p1", 1, [new("op", "a", "b", 1)]));

            // Reserve 1 uninitialized shortage slot, fill remaining 4095 slots via returned OpenOrders
            Require(s.PostShortageOrder(new("t-last", "so-last", "sub-last", 1, "a", "p1", 1, "b", "bay", "ops", 50)),
                "Expected t-last shortage post to succeed.");
            s.BindActor(new("hk-h", "h", "worker", [], [], [], []));
            s.AddNeed(new("h", "n", 100));
            s.EnrollActor(new("h", "bay"));
            for (int i = 0; i < 4095; i++)
            {
                s.OpenOrder(new($"o-{i}", "h", $"sub-{i}", 1, "a", "p1", 1, "b", "bay", "ops", 50));
                s.ReturnOrder(new($"o-{i}", "h", "ops", 0, "bay", $"sub-{i}", 1, "a"));
            }
            // 4095 batches + 1 uninitialized shortage == 4096 reserved slots -> next OpenOrder AND next PostShortageOrder MUST reject
            Reject<ArgumentException>(() => s.OpenOrder(new("o-over", "h", "sub-over", 1, "a", "p1", 1, "b", "bay", "ops", 50)));
            Reject<ArgumentException>(() => s.PostShortageOrder(new("t-over", "so-over", "sub-over", 1, "a", "p1", 1, "b", "bay", "ops", 50)));
            // Claiming the reserved 4096th shortage ticket succeeds cleanly (total batches == 4096), saves and reloads!
            Require(s.ClaimShortageOrder(new("t-last", "h", "ops", 1, 0)),
                "Expected claiming the reserved 4096th shortage ticket to succeed.");
            s.Save();
        }
        using (var s = EngineSession.Connect(capManifest, capSlot))
        {
            Require(s.ShortageStatus(new("t-last")).Tickets.Single().Status == "claimed",
                "Failed to reload checkpoint with exactly 4096 batches including claimed shortage.");
        }

        // Budget-exhausted caught-up jump to Until must still refresh shortage deadlines at request.Until
        string budgetSlot = Path.Combine(directory, "v4s3-budget.sim");
        using (var s = EngineSession.Connect(capManifest, budgetSlot))
        {
            s.BindActor(new("hk-a1", "a1", "worker", [], [], [], []));
            s.BindActor(new("hk-a2", "a2", "worker", [], [], [], []));
            s.DefineNeed(new("n", 100, 0));
            s.DefineResource(new("part", 10));
            s.SupplyTarget(new("bin-b", "part", 5, 1));
            s.AddNeed(new("a1", "n", 100));
            s.AddNeed(new("a2", "n", 100));
            s.SetupAutonomy(new([new("bay", [], ["bin-b"])], Execution: "host"));
            s.EnrollActor(new("a1", "bay"));
            s.EnrollActor(new("a2", "bay"));
            s.DefineProcedure(new("p1", 1, [new("op", "a", "b", 1, Capability: "caster")]));
            s.BeginDeltaFeed(new(Capacity: 32));
            Require(s.PostShortageOrder(new("t-bud", "so-bud", "sub-bud", 1, "a", "p1", 1, "b", "bay", "ops", 5)),
                "Failed to post budget-deadline shortage.");

            var r = s.AdvanceAutonomy(new(5, 2, 1));
            Require(r.Events.Length == 2 && r.Events.All(e => e.Tick == 0) && r.Tick == 5 && r.CaughtUp,
                $"Expected budget=2 exit at tick 0 with caught-up jump to tick 5 (got events={r.Events.Length}, tick={r.Tick}, caught={r.CaughtUp}).");
            Require(s.ShortageStatus(new("t-bud")).Tickets.Single().Status == "expired",
                "Budget-exhausted caught-up jump failed to expire Deadline=5 shortage at request.Until.");
            Require(s.PollDeltas(new(0, 32)).Entries.Any(e => e.Kind == "shortageExpired" && e.ReferenceId == "t-bud"),
                "Missing shortageExpired DeltaFeed entry on budget-exhausted deadline expiration.");
        }
        Console.WriteLine("PASS: V4-S3 Contract multi-input BOM & shortage dispatch verified.");
    }
}
