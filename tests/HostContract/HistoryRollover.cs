#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Command and region histories drop their oldest entries when full instead of refusing every later call (#330).</summary>
internal static class HistoryRolloverContract
{
    private const int MaxEvents = 65_536;
    private const int MaxOrders = 16_384;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(Action act, string expected, string message)
    {
        try { act(); }
        catch (Exception ex) when (ex.Message.Contains(expected, StringComparison.Ordinal)) { return; }
        catch (Exception ex) { throw new Exception($"{message} Got: {ex.Message}"); }
        throw new Exception($"{message} It was accepted.");
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        CheckRegionEvents(root);
        CheckCommandEvents(root);
        CheckSettledOrders(root);
        CheckLiveOrders(root);
        CheckRefusedOrders(root);
        CheckLeaderChanges(root);
        Console.WriteLine("PASS: HistoryRollover (#330) full command and region histories keep accepting new entries.");
    }

    private static HostManifest Manifest(string module, string? encoding = null) =>
        new(1, "rollover", ["actorIds"], ["identity", module]) { CheckpointEncoding = encoding };

    private static EngineSession Reopen(EngineSession game, HostManifest manifest, string slot)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(manifest, slot);
    }

    private static void CheckRegionEvents(string root)
    {
        var manifest = Manifest("regions");
        string slot = Path.Combine(root, "rollover-regions.sim");
        var game = EngineSession.Connect(manifest, slot);
        try
        {
            // Every event but the first lands on tick 1, so only the first is old enough to drop.
            game.DefineRegion(new("def", 0, "north"));
            for (int i = 1; i < MaxEvents; i++) game.AdvanceRegions(new($"a{i:D6}", 1));
            Require(game.AdvanceRegions(new("extra", 1)).Applied, "The one older region event was not dropped.");
            string full = Json(game.RegionStatus());
            Refused(() => game.AdvanceRegions(new("tooMany", 1)), "Regions event capacity reached.",
                "A tick that filled the whole history must refuse more events in that tick.");
            Refused(() => game.DefineRegion(new("def", 0, "north")), "clock cannot move backward",
                "A repeat of a dropped region event must be refused.");
            Require(!game.AdvanceRegions(new("a000001", 1)).Applied, "A kept region event lost its repeat protection.");
            Require(Json(game.RegionStatus()) == full, "Refused or repeated region calls changed the world.");

            game = Reopen(game, manifest, slot);
            Refused(() => game.AdvanceRegions(new("tooMany", 1)), "Regions event capacity reached.",
                "The full tick must still refuse more events after reopening.");
            Require(game.AdvanceRegions(new("next", 2)).Applied && game.ReportRegionPresence(new("red", 2, "north", "red", 100)),
                "A full region history stopped the next tick.");
            // Two events were dropped from tick 1, lowest ID first.
            Refused(() => game.AdvanceRegions(new("a000001", 1)), "clock cannot move backward", "The oldest region event was kept.");
            Refused(() => game.AdvanceRegions(new("a000002", 1)), "clock cannot move backward", "The second oldest region event was kept.");
            Require(!game.AdvanceRegions(new("a000003", 1)).Applied, "Too many region events were dropped.");
        }
        finally { game.Dispose(); }
    }

    private static void CheckCommandEvents(string root)
    {
        var manifest = Manifest("command", "br2");
        string slot = Path.Combine(root, "rollover-command.sim");
        var game = NewCommand(manifest, slot);
        try
        {
            for (int i = 1; i < MaxEvents; i++) game.DeliverCommandOrders(new($"d{i:D6}", 1));
            Require(game.DeliverCommandOrders(new("extra", 1)).Applied, "The one older command event was not dropped.");
            string full = Json(game.CommandStatus(new(IncludeHistory: true)));
            Refused(() => game.DeliverCommandOrders(new("tooMany", 1)), "Command event capacity reached.",
                "A tick that filled the whole history must refuse more events in that tick.");
            Require(!game.DeliverCommandOrders(new("d000001", 1)).Applied, "A kept command event lost its repeat protection.");
            Require(Json(game.CommandStatus(new(IncludeHistory: true))) == full, "Refused or repeated command calls changed the world.");

            game = Reopen(game, manifest, slot);
            Refused(() => game.DeliverCommandOrders(new("tooMany", 1)), "Command event capacity reached.",
                "The full tick must still refuse more events after reopening.");
            game.IssueCommandOrder(new("issue", 2, "o1", "squad", "lead", "advance"));
            Require(game.SetStandingDirective(new("hold", 2, "sd", "squad", "lead", 1, "hold")) &&
                game.ManageCommandGroup(new("hand", 2, "squad", "appointLeader", "lead", TargetActorId: "aide")),
                "A full command history stopped the next tick.");
            for (int i = 1; i <= 3; i++)
                Refused(() => game.DeliverCommandOrders(new($"d{i:D6}", 1)), "clock cannot move backward",
                    $"Command event {i} should have been dropped.");
            Require(!game.DeliverCommandOrders(new("d000004", 1)).Applied, "Too many command events were dropped.");
        }
        finally { game.Dispose(); }
    }

    private static EngineSession NewCommand(HostManifest manifest, string slot)
    {
        var game = EngineSession.Connect(manifest, slot);
        foreach (string actor in new[] { "lead", "aide", "scout" }) game.BindActor(new(actor, actor, "unit"));
        game.DefineCommandGroup(new("group", 0, "squad", "lead", Members: [new("scout")], SuccessorIds: ["aide"]));
        return game;
    }

    private static void CheckSettledOrders(string root)
    {
        // Two copies of the same world. One is saved and reopened on the way, and both must drop the same orders.
        var manifest = Manifest("command", "br2");
        string slotA = Path.Combine(root, "rollover-orders-a.sim"), slotB = Path.Combine(root, "rollover-orders-b.sim");
        var a = NewCommand(manifest, slotA);
        var b = NewCommand(manifest, slotB);
        try
        {
            void Both(Action<EngineSession> act) { act(a); act(b); }
            const int batch = 4_096;
            long tick = 1;
            for (int first = 0; first < MaxOrders; first += batch, tick += 2)
            {
                for (int i = first; i < first + batch; i++)
                {
                    int n = i;
                    Both(g => g.IssueCommandOrder(new($"i{n:D6}", tick, $"o{n:D6}", "squad", "lead", "advance", ExpiresAt: tick + 1)));
                }
                Both(g => g.DeliverCommandOrders(new($"d{tick}", tick + 1)));
            }
            b = Reopen(b, manifest, slotB);

            // Full, and everything in it is settled.
            for (int i = 0; i < 100; i++)
            {
                int n = MaxOrders + i;
                if (i == 50) b = Reopen(b, manifest, slotB);
                Both(g => g.IssueCommandOrder(new($"i{n:D6}", tick, $"o{n:D6}", "squad", "lead", "advance")));
            }
            var kept = a.CommandStatus(new(IncludeHistory: true)).Orders;
            Require(kept.Length == MaxOrders && kept.Count(o => o.Status == "active") == 100 && kept[0].OrderId == "o000100",
                "A full order list must drop its oldest settled orders, one per new order.");
            Require(Json(kept) == Json(b.CommandStatus(new(IncludeHistory: true)).Orders), "Reopening changed which orders were dropped.");

            // The issue event of a dropped order is still known. Repeating it must not crash, recreate the order or return another one.
            string before = Json(a.CommandStatus(new(IncludeHistory: true)));
            var repeat = new CommandOrderRequest("i000000", 1, "o000000", "squad", "lead", "advance", ExpiresAt: 2);
            Refused(() => a.IssueCommandOrder(repeat), "dropped from full history", "A repeat for a dropped order must be refused.");
            Require(Json(a.CommandStatus(new(IncludeHistory: true))) == before, "A refused repeat changed the world.");
            a.IssueCommandOrder(new("again", tick, "o000000", "squad", "lead", "hold"));
            Refused(() => a.IssueCommandOrder(repeat), "dropped from full history", "A repeat returned a newer order that reuses the ID.");
            Require(a.CommandStatus(new(IncludeHistory: true)).Orders.Length == MaxOrders, "The order list grew past its limit.");
        }
        finally { a.Dispose(); b.Dispose(); }
    }

    private static void CheckRefusedOrders(string root)
    {
        // A refused order for a later tick must not change what the full list drops next, in any copy of the world.
        var manifest = Manifest("command");
        string slot = Path.Combine(root, "rollover-refused.sim");
        var game = NewCommand(manifest, slot);
        try
        {
            for (int i = 0; i < MaxOrders; i++) game.IssueCommandOrder(new($"i{i}", 1, $"o{i:D5}", "squad", "lead", "advance"));
            void Complete(int order, long tick) => game.RespondCommandOrder(new($"r{order}", tick, $"o{order:D5}", "scout", "completed"));
            string Next(EngineSession g)
            {
                var before = g.CommandStatus(new(IncludeHistory: true)).Orders.Select(o => o.OrderId);
                g.IssueCommandOrder(new("next", 3, "new", "squad", "lead", "advance"));
                return before.Except(g.CommandStatus(new(IncludeHistory: true)).Orders.Select(o => o.OrderId)).Single();
            }

            Complete(9, 2);
            foreach (var bad in new CommandOrderRequest[]
            {
                new("bad", 3, "new", "squad", "lead", "advance", Priority: 0),
                new("bad", 3, "new", "nobody", "lead", "advance"),
                new("bad", 3, "new", "squad", "scout", "advance"),
                new("bad", 3, "new", "squad", "lead", "advance", NetworkRouteId: "road")
            })
                Refused(() => game.IssueCommandOrder(bad), "", "A bad order must be refused.");
            Complete(1, 2);
            using (var fork = game.Fork())
                Require(Next(fork) == "o00001", "A fork must drop the settled order with the lowest ID.");
            game.Save();
            File.Copy(slot, slot + ".copy");
            using (var copy = EngineSession.Connect(manifest, slot + ".copy"))
                Require(Next(copy) == "o00001", "A reopened world must drop the settled order with the lowest ID.");
            File.Copy(slot, slot + ".parked");
            using (var parked = EngineSession.Connect(manifest, slot + ".parked"))
            {
                parked.Configure(manifest with { Enable = ["identity"] });
                parked.Configure(manifest);
                Require(Next(parked) == "o00001", "Switching command off and on changed which settled order is dropped next.");
            }
            Require(Next(game) == "o00001", "A refused order changed which settled order is dropped next.");
        }
        finally { game.Dispose(); }
    }

    private static void CheckLeaderChanges(string root)
    {
        const int max = 4_096;
        var manifest = Manifest("command");
        string slot = Path.Combine(root, "rollover-leaders.sim");
        var game = NewCommand(manifest, slot);
        try
        {
            CommandSuccessionView[] Kept() => game.CommandStatus(new(IncludeHistory: true)).Successions!;
            for (int i = 1; i <= max + 5; i++)
            {
                game.ManageCommandGroup(new($"l{i}", i, "squad", "appointLeader", i % 2 == 0 ? "aide" : "lead", TargetActorId: i % 2 == 0 ? "lead" : "aide"));
                if (i == max) Require(Kept().Length == max && Kept()[0].Tick == 1, "Leader changes were dropped too early.");
            }
            string before = Json(Kept());
            Require(Kept().Length == max && Kept()[0].Tick == 6 && Kept()[^1].Tick == max + 5, "A full list of leader changes must drop the oldest.");
            game = Reopen(game, manifest, slot);
            Require(Json(Kept()) == before, "Reopening changed the leader changes.");
        }
        finally { game.Dispose(); }
    }

    private static void CheckLiveOrders(string root)
    {
        var manifest = Manifest("command");
        string slot = Path.Combine(root, "rollover-live.sim");
        var game = NewCommand(manifest, slot);
        try
        {
            for (int i = 0; i < MaxOrders; i++) game.IssueCommandOrder(new($"i{i}", 1, $"o{i}", "squad", "lead", "advance"));
            CommandOrderRequest Next(string id, long tick) => new(id, tick, "new-" + id, "squad", "lead", "advance");
            string before = Json(game.CommandStatus(new(IncludeHistory: true)));
            LimitProbe.Room(game, "commandOrders", 0);
            Refused(() => game.IssueCommandOrder(Next("n1", 2)), "The limit 'commandOrders' is reached: 16384.", "A live order must never be dropped.");
            Require(Json(game.CommandStatus(new(IncludeHistory: true))) == before, "A refused order changed the world.");
            Require(game.RespondCommandOrder(new("done", 5, "o7", "scout", "completed")), "Could not complete an order.");
            LimitProbe.Room(game, "commandOrders", 0);
            foreach (string id in new[] { "n2", "n2b" })
                Refused(() => game.IssueCommandOrder(Next(id, 5)), "The limit 'commandOrders' is reached: 16384.", "An order settled this tick must stay.");
            game.IssueCommandOrder(Next("n3", 6));
            LimitProbe.Room(game, "commandOrders", 0);
            Refused(() => game.IssueCommandOrder(Next("n4", 6)), "The limit 'commandOrders' is reached: 16384.", "One settled order made room for two.");
            var orders = game.CommandStatus(new(IncludeHistory: true)).Orders;
            Require(orders.Length == MaxOrders && orders.All(o => o.OrderId != "o7") && orders.All(o => o.Status == "active"),
                "Only the settled order may be dropped.");
            game = Reopen(game, manifest, slot);
            Require(Json(game.CommandStatus(new(IncludeHistory: true)).Orders) == Json(orders), "Reopening changed the orders.");
        }
        finally { game.Dispose(); }
    }
}
