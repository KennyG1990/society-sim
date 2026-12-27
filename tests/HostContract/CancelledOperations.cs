#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>With several ways to do the work, cancelled operations still advance the clock and keep alternatives immediate (#645).</summary>
internal static class CancelledOperationsContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class Shop : IDisposable
    {
        private readonly HostManifest manifest = new(1, "shop-world", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        private readonly string slot;
        private readonly bool mixed;
        private readonly string? session;
        private readonly long? ownerRev;
        private readonly int siteCount;
        private int seq, batch, facRev;
        internal EngineSession Game { get; }

        internal Shop(string directory, string kind, int opCount, int benches, int sites, string tag)
        {
            mixed = kind == "mixed";
            ownerRev = mixed ? 1 : null;
            siteCount = sites;
            slot = Path.Combine(directory, $"shop-{tag}-{kind}-o{opCount}-b{benches}-s{sites}.sim");
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("rest", 100, 0));

            string[] siteNames = [.. Enumerable.Range(1, sites).Select(i => $"shop{i}")];
            var siteList = siteNames.Select(s => new Site(s, [.. siteNames.Where(n => n != s)], [])).ToArray();
            Game.SetupAutonomy(new(siteList, Execution: kind, Retention: 100));

            Operation[] ops =
            [
                .. Enumerable.Range(1, opCount).Select(i =>
                    new Operation($"op{i}", "raw", "done", 5) { Capacity = benches > 0 ? new("loom") : null })
            ];
            Game.DefineProcedure(new("weave", 1, ops));

            if (benches > 0)
            {
                for (int b = 1; b <= benches; b++)
                    Require(Game.ReportCapacity(new("shop1", $"bench-{b}", "ops", 1, 0, 1, true, "operation", "loom")),
                        $"Setup capacity bench-{b} failed.");
            }

            Game.BindActor(new("ada", "ada", "weaver"));
            Game.AddNeed(new("ada", "rest", 100));
            Game.EnrollActor(new("ada", "shop1"));
            if (mixed)
            {
                session = Game.ReadExecution(new()).SessionId;
                Require(Game.SetExecutor(new(session, "ada", "host", 1, 0, 0)), "Setup: mixed executor failed.");
            }

            Game.OpenOrder(new("ord1", "ada", "sub1", 1, "raw", "weave", 1, "done", "shop1", "ops", 200));
            RefreshFacilities();
        }

        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal OrderView Order(string orderId = "ord1") => Game.OrderStatus(new(orderId));

        internal void RefreshFacilities()
        {
            facRev++;
            long t = Now;
            for (int i = 1; i <= siteCount; i++)
            {
                string siteId = $"shop{i}";
                Require(Game.ReportFacility(new("ada", siteId, "ops", facRev, t, true, true, [])),
                    $"ReportFacility {siteId} rev {facRev} failed.");
            }
        }

        internal void Advance(long until) =>
            Game.AdvanceAutonomy(new(until, 512, ++batch) { SessionId = session });

        internal LifeEvent CancelCurrent(string failure = "interrupted")
        {
            var step = Ada.Step!;
            var w = step.Work!;
            return Game.CancelOperation(new("ada", step.Token, w.OrderId, "ops", w.Assignment, w.Identity, Now,
                $"can-{++seq}", true, new(w.OrderId, w.SubjectId, w.Quantity, w.Input, Ada.Place, w.Source, failure),
                session, ownerRev));
        }

        internal void RespondSuccess()
        {
            var step = Ada.Step!;
            if (step.Work is { } w)
            {
                var proof = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, w.Output, Ada.Place, w.Source);
                if (mixed) Game.RespondExecution(new(session!, "ada", 1, step.Token, true) { Work = proof });
                else Game.RespondAutonomy(new("ada", step.Token, true) { Work = proof });
            }
            else
            {
                if (mixed) Game.RespondExecution(new(session!, "ada", 1, step.Token, true));
                else Game.RespondAutonomy(new("ada", step.Token, true));
            }
        }

        internal (int MaxPerTick, int MinPerTick, int TotalCancels) RunTicks(
            long until, Func<PendingStep, bool>? shouldCancel = null, Action<long>? onNewTick = null)
        {
            var perTick = new Dictionary<long, int>();
            while (Now < until)
            {
                long tick = Now;
                if (perTick.TryAdd(tick, 0))
                    onNewTick?.Invoke(tick);
                string? seenToken = null;
                for (Advance(tick); Now == tick && Ada is { Waiting: false, Step: { } step } && step.DueTick > tick && step.Token != seenToken; Advance(tick))
                {
                    seenToken = step.Token;
                    if (step.Work?.Operation != null && shouldCancel?.Invoke(step) == true)
                    {
                        CancelCurrent();
                        perTick[tick]++;
                        if (perTick[tick] >= 50)
                            return (perTick.Values.Max(), perTick.Values.Min(), perTick.Values.Sum());
                        continue;
                    }
                    break;
                }
                if (Ada is { Waiting: true, Step: not null })
                {
                    RespondSuccess();
                    continue;
                }
                if (Now == tick && Ada is { Waiting: false, Step: null })
                    Advance(tick + 1);
                else if (Now == tick && Ada is { Waiting: false, Step.DueTick: > 0 })
                    Advance(tick + 1);
            }
            return perTick.Count == 0
                ? (0, 0, 0)
                : (perTick.Values.Max(), perTick.Values.Min(), perTick.Values.Sum());
        }

        public void Dispose() => Game.Dispose();
    }

    private static void CheckContinuousCancellationMatrix(string directory)
    {
        var cases = new (int Ops, int Benches, int Sites, int ExpectedMax, int ExpectedMin, int ExpectedTotal, bool NeedsRefresh)[]
        {
            (1, 0, 1, 1, 0, 1, true),
            (2, 0, 1, 2, 2, 40, false),
            (3, 0, 1, 2, 2, 40, false),
            (1, 3, 1, 2, 2, 40, false),
            (2, 3, 1, 2, 2, 40, false),
            (1, 0, 2, 1, 1, 20, false),
            (2, 0, 2, 2, 2, 40, false)
        };

        foreach (string kind in new[] { "host", "mixed" })
        {
            foreach (var (ops, benches, sites, expectedMax, expectedMin, expectedTotal, needsRefresh) in cases)
            {
                using var shop = new Shop(directory, kind, ops, benches, sites, $"loop-o{ops}-b{benches}-s{sites}");
                long start = shop.Now;
                var (most, least, total) = shop.RunTicks(start + 20, _ => true);
                Require(most == expectedMax && least == expectedMin && total == expectedTotal && shop.Now == start + 20,
                    $"{kind} ops={ops} benches={benches} sites={sites}: expected max={expectedMax}, min={expectedMin}, total={expectedTotal} at tick {start + 20}, got max={most}, min={least}, total={total}, now={shop.Now}.");

                if (needsRefresh) shop.RefreshFacilities();
                shop.RunTicks(shop.Now + 40, _ => false);
                Require(shop.Order().Status == "delivered",
                    $"{kind} ops={ops} benches={benches} sites={sites}: failed to recover and deliver, status={shop.Order().Status}, blocker={shop.Order().Blocker}.");
            }

            // Single-op single-bench with fresh facility report every tick: still caps at 1 cancel/tick across all 20 ticks and delivers cleanly afterwards.
            {
                using var shop = new Shop(directory, kind, 1, 0, 1, "loop-o1-refresh");
                long start = shop.Now;
                var (most, least, total) = shop.RunTicks(start + 20, _ => true, t =>
                {
                    if (t > start) shop.RefreshFacilities();
                });
                Require(most == 1 && least == 1 && total == 20 && shop.Now == start + 20,
                    $"{kind} refreshed 1-op 1-bench: expected max=1, min=1, total=20 at tick {start + 20}, got max={most}, min={least}, total={total}, now={shop.Now}.");
                shop.RefreshFacilities();
                shop.RunTicks(shop.Now + 20, _ => false);
                Require(shop.Order().Status == "delivered",
                    $"{kind} refreshed 1-op 1-bench failed to recover and deliver, status={shop.Order().Status}.");
            }
        }
    }

    private static void CheckImmediateSameTickAlternatives(string directory)
    {
        // 1. Two operations on one bench: first cancel keeps Due = tick so op2 begins immediately at tick.
        {
            using var shop = new Shop(directory, "host", 2, 0, 1, "imm-2ops");
            long t = shop.Now;
            shop.Advance(t);
            Require(shop.Ada.Step?.Work?.Operation == "op1", $"Expected op1 first, got {shop.Ada.Step?.Work?.Operation}.");
            shop.CancelCurrent();
            Require(shop.Ada.Step == null && shop.Ada.Due == t, $"First cancel must keep Due={t}, got Due={shop.Ada.Due}.");

            shop.Advance(t);
            Require(shop.Now == t && shop.Ada.Step?.Work?.Operation == "op2" && shop.Ada.Step.DueTick == t + 5,
                $"Expected op2 to start immediately in tick {t}, got now={shop.Now}, step={shop.Ada.Step}.");
            shop.RunTicks(t + 10, _ => false);
            Require(shop.Order().Status == "delivered", "Immediate 2-op alternative failed to deliver.");
        }

        // 2. Two capacities at one site: first cancel keeps Due = tick so bench-2 claims immediately at tick.
        {
            using var shop = new Shop(directory, "host", 1, 2, 1, "imm-2bench");
            long t = shop.Now;
            shop.Advance(t);
            Require(shop.Ada.Step?.Work?.CapacityClaim?.CapacityId == "bench-1",
                $"Expected bench-1 first, got {shop.Ada.Step?.Work?.CapacityClaim}.");
            shop.CancelCurrent();
            Require(shop.Ada.Step == null && shop.Ada.Due == t, $"First cancel must keep Due={t}, got Due={shop.Ada.Due}.");

            shop.Advance(t);
            Require(shop.Now == t && shop.Ada.Step?.Work?.CapacityClaim?.CapacityId == "bench-2" && shop.Ada.Step.DueTick == t + 5,
                $"Expected bench-2 immediately at tick {t}, got now={shop.Now}, step={shop.Ada.Step}.");
            shop.RunTicks(t + 10, _ => false);
            Require(shop.Order().Status == "delivered", "Immediate 2-bench alternative failed to deliver.");
        }

        // 3. Two sites with one op: first cancel keeps Due = tick so travel to shop2 starts immediately at tick.
        {
            using var shop = new Shop(directory, "host", 1, 0, 2, "imm-2sites");
            long t = shop.Now;
            shop.Advance(t);
            Require(shop.Ada.Step?.Work?.Operation == "op1" && shop.Ada.Place == "shop1", "Expected op1 at shop1.");
            shop.CancelCurrent();
            Require(shop.Ada.Step == null && shop.Ada.Due == t, $"First cancel must keep Due={t}, got Due={shop.Ada.Due}.");

            shop.Advance(t);
            Require(shop.Now == t && shop.Ada.Step?.Purpose == "seek" && shop.Ada.Step.Destination == "shop2" && shop.Ada.Step.DueTick == t + 1,
                $"Expected immediate walk to shop2 in tick {t}, got now={shop.Now}, step={shop.Ada.Step}.");
            shop.RunTicks(t + 15, _ => false);
            Require(shop.Order().Status == "delivered", "Immediate 2-site alternative failed to deliver.");
        }
    }

    private static void CheckPersistenceReplayHandoffAndCrossOrder(string directory)
    {
        var manifest = new HostManifest(1, "cancel-ops-edge", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);

        // 1. Save/reopen after 1st cancel and after 2nd cancel (Due = tick + 1), replay, then recover and deliver.
        {
            string slot = Path.Combine(directory, "persist-replay.sim");
            OperationCancellation req2;
            LifeEvent ev2;
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.DefineNeed(new("rest", 100, 0));
                s.SetupAutonomy(new([new("shop", [], [])], Execution: "host", Retention: 100));
                s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5), new("op2", "raw", "done", 5)]));
                s.BindActor(new("ada", "ada", "weaver"));
                s.AddNeed(new("ada", "rest", 100));
                s.EnrollActor(new("ada", "shop"));
                s.OpenOrder(new("ord1", "ada", "sub1", 1, "raw", "weave", 1, "done", "shop", "ops", 50));
                s.ReportFacility(new("ada", "shop", "ops", 1, 0, true, true, []));
                s.AdvanceAutonomy(new(0, 64, 1));
                var st = s.ReadAutonomy(new("ada")).Actor!.Step!;
                s.CancelOperation(new("ada", st.Token, "ord1", "ops", 0, 1, 0, "c1", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
                Require(s.ReadAutonomy(new("ada")).Actor!.Due == 0, "Expected Due == 0 after first cancel.");
                s.Save();
            }
            using (var s = EngineSession.Connect(manifest, slot))
            {
                s.AdvanceAutonomy(new(0, 64, 2));
                var st2 = s.ReadAutonomy(new("ada")).Actor!.Step!;
                Require(st2.Work?.Operation == "op2", $"Expected op2 after reopen at tick 0, got {st2.Work?.Operation}.");
                req2 = new OperationCancellation("ada", st2.Token, "ord1", "ops", 0, 1, 0, "c2", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted"));
                ev2 = s.CancelOperation(req2);
                Require(s.ReadAutonomy(new("ada")).Actor!.Due == 1,
                    $"Expected Due == 1 after second cancel at tick 0 post-reopen, got {s.ReadAutonomy(new("ada")).Actor!.Due}.");
                Require(s.CancelOperation(req2) == ev2 && s.ReadAutonomy(new("ada")).Actor!.Due == 1,
                    "Replay of second cancellation changed outcome or Due.");
                s.Save();
            }
            using (var s = EngineSession.Connect(manifest, slot))
            {
                var ada = s.ReadAutonomy(new("ada")).Actor!;
                Require(ada.Due == 1 && ada.Step == null &&
                    ada.LastResult?.Kind == "cancelled" && ada.LastResult.Tick == 0,
                    $"Expected reopened Due=1 and LastResult cancelled@0 after 2nd cancel save, got {ada}.");
                Require(s.CancelOperation(req2) == ev2 && s.ReadAutonomy(new("ada")).Actor!.Due == 1,
                    "Post-reopen replay of 2nd cancellation changed outcome or Due.");

                s.AdvanceAutonomy(new(1, 64, 3));
                var stRec = s.ReadAutonomy(new("ada")).Actor!.Step!;
                Require(stRec.Work?.Operation == "op1" && stRec.DueTick == 6, $"Expected op1 recovery at tick 1, got {stRec}.");
                s.AdvanceAutonomy(new(6, 64, 4));
                s.RespondAutonomy(new("ada", stRec.Token, true) { Work = new("ord1", "sub1", 1, "done", "shop", "ops") });
                s.AdvanceAutonomy(new(6, 64, 5));
                var deliv = s.ReadAutonomy(new("ada")).Actor!.Step!;
                s.AdvanceAutonomy(new(7, 64, 6));
                s.RespondAutonomy(new("ada", deliv.Token, true) { Work = new("ord1", "sub1", 1, "done", "shop", "ops") });
                Require(s.OrderStatus(new("ord1")).Status == "delivered", "Reopened order failed to deliver after recovery.");
            }
        }

        // 2. Cross-actor handoff via TransferOrder: A's cancel at tick 0 must NOT push B's first cancel at tick 0 to tick 1, while B's 2nd cancel reaches tick 1.
        {
            string slot = Path.Combine(directory, "cross-actor.sim");
            using var s = EngineSession.Connect(manifest, slot);
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("shop", [], [])], Execution: "host", Retention: 100));
            s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5), new("op2", "raw", "done", 5)]));
            foreach (string who in new[] { "a", "b" })
            {
                s.BindActor(new(who, who, "weaver"));
                s.AddNeed(new(who, "rest", 100));
                s.EnrollActor(new(who, "shop"));
                s.ReportFacility(new(who, "shop", "ops", 1, 0, true, true, []));
            }
            s.OpenOrder(new("ord1", "a", "sub1", 1, "raw", "weave", 1, "done", "shop", "ops", 50));

            s.AdvanceAutonomy(new(0, 64, 1));
            var stA = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(stA.Work?.Operation == "op1", "Expected a to start op1 at tick 0.");
            s.CancelOperation(new("a", stA.Token, "ord1", "ops", 0, 1, 0, "c-a", true,
                new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));

            Require(s.TransferOrder(new("ord1", "a", "b", "ops", 1)), "TransferOrder a->b failed.");
            s.AdvanceAutonomy(new(0, 64, 2));
            var stB1 = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(stB1.Work?.Operation == "op1" && stB1.Work.Assignment == 1,
                $"Expected b to start op1 with assignment 1 at tick 0, got {stB1.Work}.");

            s.CancelOperation(new("b", stB1.Token, "ord1", "ops", 1, 1, 0, "c-b1", true,
                new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
            var bView = s.ReadAutonomy(new("b")).Actor!;
            Require(bView.Due == 0, $"B's first cancel at tick 0 must keep Due=0 despite A's prior cancel, got {bView.Due}.");

            s.AdvanceAutonomy(new(0, 64, 3));
            var stB2 = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(stB2.Work?.Operation == "op2" && stB2.DueTick == 5,
                $"Expected B to start op2 immediately at tick 0 after handoff, got {stB2}.");
            s.CancelOperation(new("b", stB2.Token, "ord1", "ops", 1, 1, 0, "c-b2", true,
                new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
            Require(s.ReadAutonomy(new("b")).Actor!.Due == 1,
                $"Expected B's 2nd cancel at tick 0 to yield Due=1, got {s.ReadAutonomy(new("b")).Actor!.Due}.");
        }

        // 3. Cross-order same actor: return ord1 after cancel at tick 0, open ord2 at tick 0, cancel ord2 at tick 0 => Due = 1 via LastResult.
        {
            string slot = Path.Combine(directory, "cross-order.sim");
            using var s = EngineSession.Connect(manifest, slot);
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("shop", [], [])], Execution: "host", Retention: 100));
            s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5), new("op2", "raw", "done", 5)]));
            s.BindActor(new("a", "a", "weaver"));
            s.AddNeed(new("a", "rest", 100));
            s.EnrollActor(new("a", "shop"));
            s.ReportFacility(new("a", "shop", "ops", 1, 0, true, true, []));
            s.OpenOrder(new("ord1", "a", "sub1", 1, "raw", "weave", 1, "done", "shop", "ops", 50));

            s.AdvanceAutonomy(new(0, 64, 1));
            var st1 = s.ReadAutonomy(new("a")).Actor!.Step!;
            s.CancelOperation(new("a", st1.Token, "ord1", "ops", 0, 1, 0, "c-o1", true,
                new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
            Require(s.ReadAutonomy(new("a")).Actor!.Due == 0, "Expected Due == 0 after ord1 cancel.");

            Require(s.ReturnOrder(new("ord1", "a", "ops", 0, "shop", "sub1", 1, "raw")), "ReturnOrder ord1 failed.");
            Require(s.OpenOrder(new("ord2", "a", "sub2", 1, "raw", "weave", 1, "done", "shop", "ops", 50)), "OpenOrder ord2 failed.");

            s.AdvanceAutonomy(new(0, 64, 2));
            var st2 = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(st2.Work?.OrderId == "ord2" && st2.Work.Operation == "op1",
                $"Expected a to begin ord2 op1 at tick 0, got {st2.Work}.");

            s.CancelOperation(new("a", st2.Token, "ord2", "ops", 0, 1, 0, "c-o2", true,
                new("ord2", "sub2", 1, "raw", "shop", "ops", "interrupted")));
            var aAfter = s.ReadAutonomy(new("a")).Actor!;
            Require(aAfter.Due == 1 && aAfter.Step == null,
                $"Expected second cancel on ord2 in tick 0 to set Due=1 via LastResult, got Due={aAfter.Due}, step={aAfter.Step}.");
            s.AdvanceAutonomy(new(0, 64, 3));
            Require(s.ReadAutonomy(new("a")).Actor!.Step == null && s.ReadAutonomy(new()).Tick == 0,
                "Expected actor not to run another operation in tick 0 after ord2 cancel.");
        }

        // 4. Cross-tick isolation: prior-tick cancellation on same order (prevTick < tick) and prior-tick LastResult across orders (lastTick < tick) must NOT delay next tick.
        {
            // 4a. Same-order cross-tick (exercises prevTick == tick independently).
            {
                string slot = Path.Combine(directory, "cross-tick-same-order.sim");
                using var s = EngineSession.Connect(manifest, slot);
                s.DefineNeed(new("rest", 100, 0));
                s.SetupAutonomy(new([new("shop", [], [])], Execution: "host", Retention: 100));
                s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5), new("op2", "raw", "done", 5)]));
                s.BindActor(new("a", "a", "weaver"));
                s.AddNeed(new("a", "rest", 100));
                s.EnrollActor(new("a", "shop"));
                s.ReportFacility(new("a", "shop", "ops", 1, 0, true, true, []));
                s.OpenOrder(new("ord1", "a", "sub1", 1, "raw", "weave", 1, "done", "shop", "ops", 50));

                s.AdvanceAutonomy(new(0, 64, 1));
                s.CancelOperation(new("a", s.ReadAutonomy(new("a")).Actor!.Step!.Token, "ord1", "ops", 0, 1, 0, "c0-1", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
                s.AdvanceAutonomy(new(0, 64, 2));
                s.CancelOperation(new("a", s.ReadAutonomy(new("a")).Actor!.Step!.Token, "ord1", "ops", 0, 1, 0, "c0-2", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
                Require(s.ReadAutonomy(new("a")).Actor!.Due == 1, "Expected tick 0 2nd cancel -> Due=1.");

                s.AdvanceAutonomy(new(1, 64, 3));
                var st1 = s.ReadAutonomy(new("a")).Actor!.Step!;
                Require(st1.Work?.Operation == "op1", $"Expected op1 at tick 1, got {st1.Work?.Operation}.");
                s.CancelOperation(new("a", st1.Token, "ord1", "ops", 0, 1, 1, "c1-1", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
                Require(s.ReadAutonomy(new("a")).Actor!.Due == 1,
                    $"Prior-tick b.Cancellation at tick 0 must NOT delay first cancel at tick 1, got Due={s.ReadAutonomy(new("a")).Actor!.Due}.");
                s.AdvanceAutonomy(new(1, 64, 4));
                Require(s.ReadAutonomy(new("a")).Actor!.Step?.Work?.Operation == "op2",
                    "Expected op2 immediately at tick 1 after first tick-1 cancel.");
            }

            // 4b. Cross-order cross-tick (exercises lastTick == tick independently).
            {
                string slot = Path.Combine(directory, "cross-tick-cross-order.sim");
                using var s = EngineSession.Connect(manifest, slot);
                s.DefineNeed(new("rest", 100, 0));
                s.SetupAutonomy(new([new("shop", [], [])], Execution: "host", Retention: 100));
                s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5), new("op2", "raw", "done", 5)]));
                s.BindActor(new("a", "a", "weaver"));
                s.AddNeed(new("a", "rest", 100));
                s.EnrollActor(new("a", "shop"));
                s.ReportFacility(new("a", "shop", "ops", 1, 0, true, true, []));
                s.OpenOrder(new("ord1", "a", "sub1", 1, "raw", "weave", 1, "done", "shop", "ops", 50));

                s.AdvanceAutonomy(new(0, 64, 1));
                var st0 = s.ReadAutonomy(new("a")).Actor!.Step!;
                s.CancelOperation(new("a", st0.Token, "ord1", "ops", 0, 1, 0, "ct-c0", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted")));
                Require(s.ReturnOrder(new("ord1", "a", "ops", 0, "shop", "sub1", 1, "raw")), "ReturnOrder ord1 failed.");
                // Advance to tick 1 while LastResult stays cancelled@0, then open ord2 at tick 1.
                s.AdvanceAutonomy(new(1, 64, 2));
                Require(s.OpenOrder(new("ord2", "a", "sub2", 1, "raw", "weave", 1, "done", "shop", "ops", 50)), "OpenOrder ord2 at tick 1 failed.");
                s.AdvanceAutonomy(new(1, 64, 3));
                var st1 = s.ReadAutonomy(new("a")).Actor!.Step!;
                Require(st1.Work?.OrderId == "ord2" && st1.Work.Operation == "op1", $"Expected ord2 op1 at tick 1, got {st1.Work}.");
                s.CancelOperation(new("a", st1.Token, "ord2", "ops", 0, 1, 1, "ct-c1", true,
                    new("ord2", "sub2", 1, "raw", "shop", "ops", "interrupted")));
                Require(s.ReadAutonomy(new("a")).Actor!.Due == 1,
                    $"Prior-tick LastResult cancelled@0 must NOT delay first cancel on ord2 at tick 1, got Due={s.ReadAutonomy(new("a")).Actor!.Due}.");
                s.AdvanceAutonomy(new(1, 64, 4));
                Require(s.ReadAutonomy(new("a")).Actor!.Step?.Work?.Operation == "op2",
                    "Expected ord2 op2 immediately at tick 1 after first tick-1 cancel.");
            }
        }

        // 5. Clause 1 isolation: CancelOperation -> same-tick CancelStep ("stepCancelled" overwrites LastResult) -> CancelOperation => Due = 1 via b.Cancellation.
        {
            string slot = Path.Combine(directory, "clause1-batch-only.sim");
            using var s = EngineSession.Connect(manifest, slot);
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("shop1", ["shop2"], []), new("shop2", ["shop1"], [])], Execution: "host", Retention: 100));
            s.DefineProcedure(new("weave", 1, [new("op1", "raw", "done", 5, Tool: "t1"), new("op2", "raw", "done", 5, Tool: "t2")]));
            s.BindActor(new("ada", "ada", "weaver"));
            s.AddNeed(new("ada", "rest", 100));
            s.EnrollActor(new("ada", "shop1"));
            Require(s.ReportFacility(new("ada", "shop1", "ops", 1, 0, true, true, ["t1"])), "ReportFacility shop1 rev 1 failed.");
            Require(s.ReportFacility(new("ada", "shop2", "ops", 1, 0, true, true, ["t2"])), "ReportFacility shop2 rev 1 failed.");
            Require(s.OpenOrder(new("ord1", "ada", "sub1", 1, "raw", "weave", 1, "done", "shop1", "ops", 50)), "OpenOrder failed.");

            s.AdvanceAutonomy(new(0, 64, 1));
            var opStep1 = s.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(opStep1.Work?.Operation == "op1", $"Expected op1 at shop1, got {opStep1}.");
            s.CancelOperation(new("ada", opStep1.Token, "ord1", "ops", 0, 1, 0, "cl1-op1", true,
                new("ord1", "sub1", 1, "raw", "shop1", "ops", "interrupted")));
            Require(s.ReadAutonomy(new("ada")).Actor!.Due == 0, "Expected Due == 0 after 1st op cancel.");

            s.AdvanceAutonomy(new(0, 64, 2));
            var walkStep = s.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(walkStep.Purpose == "seek" && walkStep.Work == null && walkStep.Destination == "shop2",
                $"Expected seek walk to shop2, got {walkStep}.");
            s.CancelStep(new("ada", walkStep.Token, 0, "cl1-step", "Blocked road."));
            var afterStepCancel = s.ReadAutonomy(new("ada")).Actor!;
            Require(afterStepCancel.Due == 0 && afterStepCancel.LastResult?.Kind == "stepCancelled",
                $"Expected stepCancelled at tick 0 with Due=0, got {afterStepCancel}.");

            Require(s.ReportFacility(new("ada", "shop1", "ops", 2, 0, true, true, ["t1", "t2"])), "ReportFacility shop1 rev 2 failed.");
            s.AdvanceAutonomy(new(0, 64, 3));
            var opStep2 = s.ReadAutonomy(new("ada")).Actor!.Step!;
            Require(opStep2.Work?.Operation != null && opStep2.Destination == "shop1",
                $"Expected 2nd op at shop1 in tick 0 after facility update, got {opStep2}.");
            s.CancelOperation(new("ada", opStep2.Token, "ord1", "ops", 0, 1, 0, "cl1-op2", true,
                new("ord1", "sub1", 1, "raw", "shop1", "ops", "interrupted")));
            var finalAda = s.ReadAutonomy(new("ada")).Actor!;
            Require(finalAda.Due == 1 && finalAda.Step == null,
                $"Expected b.Cancellation Clause 1 to set Due=1 even though LastResult was stepCancelled, got Due={finalAda.Due}, step={finalAda.Step}.");
        }
    }

    public static void Check(string directory)
    {
        CheckContinuousCancellationMatrix(directory);
        CheckImmediateSameTickAlternatives(directory);
        CheckPersistenceReplayHandoffAndCrossOrder(directory);
        Console.WriteLine("PASS: #645 CancelledOperationsContract (1/multi-op, 1/multi-bench, 1/multi-site, host/mixed, immediate alternatives, save/reopen/replay, cross-actor handoff, cross-order).");
    }
}
