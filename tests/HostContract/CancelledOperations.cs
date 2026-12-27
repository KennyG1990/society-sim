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

        internal int RunTicks(long until, Func<PendingStep, bool>? shouldCancel = null)
        {
            int maxPerTick = 0;
            while (Now < until)
            {
                long tick = Now;
                int cancelsInTick = 0;
                string? seenToken = null;
                for (Advance(tick); Now == tick && Ada is { Waiting: false, Step: { } step } && step.DueTick > tick && step.Token != seenToken; Advance(tick))
                {
                    seenToken = step.Token;
                    if (step.Work?.Operation != null && shouldCancel?.Invoke(step) == true)
                    {
                        CancelCurrent();
                        cancelsInTick++;
                        maxPerTick = Math.Max(maxPerTick, cancelsInTick);
                        if (cancelsInTick >= 50) return maxPerTick;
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
            return maxPerTick;
        }

        public void Dispose() => Game.Dispose();
    }

    private static void CheckContinuousCancellationMatrix(string directory)
    {
        var cases = new (int Ops, int Benches, int Sites, int ExpectedMaxPerTick, bool NeedsRefresh)[]
        {
            (1, 0, 1, 1, true),
            (2, 0, 1, 2, false),
            (3, 0, 1, 2, false),
            (1, 3, 1, 2, false),
            (2, 3, 1, 2, false),
            (1, 0, 2, 1, false),
            (2, 0, 2, 2, false)
        };

        foreach (string kind in new[] { "host", "mixed" })
        {
            foreach (var (ops, benches, sites, expectedMax, needsRefresh) in cases)
            {
                using var shop = new Shop(directory, kind, ops, benches, sites, $"loop-o{ops}-b{benches}-s{sites}");
                long start = shop.Now;
                int most = shop.RunTicks(start + 20, _ => true);
                Require(most == expectedMax && shop.Now == start + 20,
                    $"{kind} ops={ops} benches={benches} sites={sites}: expected maxPerTick={expectedMax} at tick {start + 20}, got most={most}, now={shop.Now}.");

                if (needsRefresh) shop.RefreshFacilities();
                shop.RunTicks(shop.Now + 40, _ => false);
                Require(shop.Order().Status == "delivered",
                    $"{kind} ops={ops} benches={benches} sites={sites}: failed to recover and deliver, status={shop.Order().Status}, blocker={shop.Order().Blocker}.");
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

        // 1. Save/reopen after first cancel, second cancel in same tick yields Due = tick + 1, and exact replay stays Due = tick + 1.
        {
            string slot = Path.Combine(directory, "persist-replay.sim");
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
                var req2 = new OperationCancellation("ada", st2.Token, "ord1", "ops", 0, 1, 0, "c2", true,
                    new("ord1", "sub1", 1, "raw", "shop", "ops", "interrupted"));
                var ev2 = s.CancelOperation(req2);
                Require(s.ReadAutonomy(new("ada")).Actor!.Due == 1,
                    $"Expected Due == 1 after second cancel at tick 0 post-reopen, got {s.ReadAutonomy(new("ada")).Actor!.Due}.");
                Require(s.CancelOperation(req2) == ev2 && s.ReadAutonomy(new("ada")).Actor!.Due == 1,
                    "Replay of second cancellation changed outcome or Due.");
            }
        }

        // 2. Cross-actor handoff via TransferOrder: A's cancel at tick 0 must NOT push B's first cancel at tick 0 to tick 1.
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
    }

    public static void Check(string directory)
    {
        CheckContinuousCancellationMatrix(directory);
        CheckImmediateSameTickAlternatives(directory);
        CheckPersistenceReplayHandoffAndCrossOrder(directory);
        Console.WriteLine("PASS: #645 CancelledOperationsContract (1/multi-op, 1/multi-bench, 1/multi-site, host/mixed, immediate alternatives, save/reopen/replay, cross-actor handoff, cross-order).");
    }
}
