#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Full lists of command groups, delegations and standing orders drop what has ended instead of refusing for good (#337).</summary>
internal static class EndedCommandRecordsContract
{
    private const int MaxGroups = 4_096, MaxDelegations = 8_192, MaxDirectives = 4_096, MaxOrders = 16_384;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(EngineSession game, Action act, string expected, string message)
    {
        string before = Show(game);
        try { act(); }
        catch (Exception ex) when (ex.Message.Contains(expected, StringComparison.Ordinal))
        {
            Require(Show(game) == before, message + " The refused call changed the world.");
            if (expected.StartsWith("The limit '", StringComparison.Ordinal)) LimitProbe.Room(game, expected.Split('\'')[1], 0);
            return;
        }
        catch (Exception ex) { throw new Exception($"{message} Got: {ex.Message}"); }
        throw new Exception($"{message} It was accepted.");
    }

    private static CommandStatusView Status(EngineSession game) => game.CommandStatus(new(IncludeDissolved: true, IncludeHistory: true));

    private static string Show(EngineSession game) => JsonSerializer.Serialize(Status(game));

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "ended", ["actorIds"], ["identity", "command"]) { CheckpointEncoding = encoding };

    private static EngineSession Start(string slot, string? encoding = null)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        foreach (string actor in new[] { "boss", "aide", "scout", "medic" }) game.BindActor(new(actor, actor, "unit"));
        game.DefineCommandGroup(new("hq", 0, "hq", "boss", Members: [new("aide")]));
        return game;
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding = null)
    {
        string before = Show(game);
        game.Save();
        game.Dispose();
        var opened = EngineSession.Connect(Manifest(encoding), slot);
        Require(Show(opened) == before, "Reopening changed the command records.");
        return opened;
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("groups", Groups), ("moved groups", MovedGroups), ("orders of a dropped group", OrdersOfADroppedGroup), ("reused issuer ID", ReusedIssuer), ("older saves", OlderSaves), ("delegations", Delegations),
        ("standing orders", StandingOrders), ("long runs", LongRuns)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: EndedCommandRecords (#337) full command lists drop ended entries and never live ones.");
    }

    private static void Groups(string root)
    {
        string slot = Path.Combine(root, "ended-groups.sim");
        var game = Start(slot);
        try
        {
            void Define(string id, long tick) => game.DefineCommandGroup(new("def-" + id + "@" + tick, tick, id, "boss", "hq"));
            void Dissolve(string id, long tick) => game.ManageCommandGroup(new("end-" + id + "@" + tick, tick, id, "dissolve", "boss"));
            // "a-parent" sorts before its child, so dropping it alone would leave a group without its parent.
            Define("a-parent", 1);
            game.DefineCommandGroup(new("def-child", 1, "z-child", "boss", "a-parent"));
            for (int i = 3; i < MaxGroups; i++) Define($"g{i:D5}", 1);
            Refused(game, () => Define("extra", 2), "The limit 'commandGroups' is reached: 4096.", "A live group must never be dropped.");

            game.SetCommandDelegation(new("del", 2, "d-gone", "g00010", "boss", "aide", 1, ["orders"]));
            game.SetStandingDirective(new("dir", 2, "s-gone", "g00010", "boss", 1, "hold"));
            game.IssueCommandOrder(new("ord", 2, "o-gone", "g00010", "boss", "advance"));
            game.ManageCommandGroup(new("lead", 2, "g00010", "appointLeader", "boss", TargetActorId: "aide"));
            game.SetStandingDirective(new("dir2", 2, "s-kept", "g00011", "boss", 1, "hold"));
            Dissolve("g00010", 3);
            Refused(game, () => Define("extra", 3), "The limit 'commandGroups' is reached: 4096.", "A group dissolved in this tick must stay.");
            Refused(game, () => game.DefineCommandGroup(new("bad", 4, "extra", "nobody", "hq")), "unknown or departed",
                "A refused group must not cost an old one.");
            Define("extra", 4);
            var now = Status(game);
            Require(now.Groups.Length == MaxGroups && now.Groups.All(g => g.Status == "active") && now.Groups.Any(g => g.GroupId == "extra"),
                "Only the dissolved group may be dropped.");
            Require(now.Delegations.Length == 0 && now.Orders.Length == 0 && now.Successions!.Length == 0 &&
                now.Directives.Single().DirectiveId == "s-kept", "A dropped group must take exactly its own records along.");
            game = Reopen(game, slot);
            Refused(game, () => Define("more", 5), "The limit 'commandGroups' is reached: 4096.", "One dissolved group made room for two.");

            // Dissolved first goes first, whatever the IDs. A dropped ID is free again, and its old event still does nothing.
            Dissolve("g00500", 6);
            Dissolve("g00400", 7);
            Define("g00010", 8);
            Require(Status(game).Groups.All(g => g.GroupId != "g00500") && Status(game).Groups.Any(g => g.GroupId == "g00400"),
                "The group dissolved first must be dropped first.");
            Require(!game.DefineCommandGroup(new("def-g00010@1", 1, "g00010", "boss", "hq")), "A repeated event must still do nothing.");
            Define("next", 8);

            // "next" took the place of "g00400" in memory, so memory order and ID order disagree. A reopened save only knows ID order.
            Dissolve("next", 9);
            Dissolve("g00450", 9);
            Define("tie", 10);
            Require(Status(game).Groups.All(g => g.GroupId != "g00450") && Status(game).Groups.Any(g => g.GroupId == "next"),
                "Groups dissolved in the same tick must be dropped by ID.");
            Define("tie2", 10);

            Dissolve("z-child", 11);
            Dissolve("a-parent", 11);
            Define("last", 12);
            Require(Status(game).Groups.All(g => g.GroupId is not ("a-parent" or "z-child")), "A dropped group must take its dissolved children along.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    private static void MovedGroups(string root)
    {
        string slot = Path.Combine(root, "ended-moved.sim");
        var game = Start(slot);
        try
        {
            // The aide passes on rights in "team", then "team" moves away and the group behind those rights is dissolved.
            game.DefineCommandGroup(new("old", 1, "old", "boss", "hq"));
            game.DefineCommandGroup(new("team", 1, "team", "scout", "old", IssuerId: "boss"));
            game.SetCommandDelegation(new("top", 1, "top", "old", "boss", "aide", 1, ["delegate", "orders"], CanSubdelegate: true));
            game.SetCommandDelegation(new("sub", 1, "sub", "team", "aide", "medic", 1, ["orders"]));
            game.SetCommandDelegation(new("own", 1, "own", "team", "scout", "medic", 1, ["roster"]));
            Require(Status(game).Delegations.Single(d => d.DelegationId == "sub").ParentDelegationId == "top", "The test needs a sub-delegation.");
            game.ManageCommandGroup(new("move", 2, "team", "reparent", "boss", NewParentGroupId: "hq"));
            game.ManageCommandGroup(new("end", 3, "old", "dissolve", "boss"));
            for (int i = 3; i < MaxGroups; i++) game.DefineCommandGroup(new($"f{i}", 4, $"f{i}", "boss", "hq"));
            game.DefineCommandGroup(new("new", 4, "new", "boss", "hq"));
            var now = Status(game);
            Require(now.Groups.All(g => g.GroupId != "old") && now.Groups.Any(g => g.GroupId == "team") &&
                now.Delegations.Single().DelegationId == "own", "Rights granted under a dropped group must go with it, and no others.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    private static void OrdersOfADroppedGroup(string root)
    {
        string slot = Path.Combine(root, "ended-orders.sim");
        var game = Start(slot);
        try
        {
            int n = 0;
            void Order(string group, long tick, long? until = null) =>
                game.IssueCommandOrder(new($"i{n}", tick, $"{group}-{n++:D5}", group, "boss", "advance", ExpiresAt: until));
            game.DefineCommandGroup(new("def", 1, "a", "boss", "hq"));
            for (int i = 0; i < MaxOrders; i++) Order(i < 100 ? "a" : "hq", 1, 2);
            game.DeliverCommandOrders(new("deliver", 2));
            Order("hq", 3); // Full, so this drops the first order of "a". The other 99 would be next.
            game.ManageCommandGroup(new("end", 3, "a", "dissolve", "boss"));
            for (int i = 2; i <= MaxGroups; i++) game.DefineCommandGroup(new($"f{i}", 4, $"f{i}", "boss", "hq"));
            Require(Status(game).Orders.Length == MaxOrders - 99 && Status(game).Orders.All(o => o.GroupId == "hq"), "A dropped group must take its orders along.");
            for (int i = 0; i < 101; i++) Order("hq", 5);
            var kept = Status(game).Orders;
            Require(kept.Length == MaxOrders && kept[0].OrderId == "hq-00102", "A full order list must still drop its oldest settled orders.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    // An order on its way remembers its issuing group by ID, and that ID can be used again once the group is dropped (#350).
    private static void ReusedIssuer(string root)
    {
        string slot = Path.Combine(root, "ended-issuer.sim");
        var game = Start(slot);
        try
        {
            void Define(string id, long tick) => game.DefineCommandGroup(new($"def-{id}@{tick}", tick, id, "boss", "hq"));
            void Manage(string id, string kind, long tick, string? parent = null) =>
                game.ManageCommandGroup(new($"{kind}-{id}@{tick}", tick, id, kind, "boss", NewParentGroupId: parent));
            CommandOrderView Order(string id) => Status(game).Orders.Single(o => o.OrderId == id);
            game.DefineCommandGroup(new("old", 1, "old", "aide", "hq", IssuerId: "boss"));
            game.DefineCommandGroup(new("team", 1, "team", "scout", "old", IssuerId: "boss"));
            game.IssueCommandOrder(new("open", 1, "open", "team", "aide", "advance", LatencyTicks: 10));
            game.IssueCommandOrder(new("done", 1, "done", "team", "aide", "advance", LatencyTicks: 1, ExpiresAt: 2));
            game.DeliverCommandOrders(new("expire", 2));
            Manage("team", "reparent", 2, "hq");
            Manage("old", "dissolve", 2);
            Require(Order("open").IssuerGroupId == "old", "A dissolved group is still the known issuer.");
            for (int i = 3; i <= MaxGroups; i++) Define($"f{i}", 3);
            Require(Status(game).Groups.All(g => g.GroupId != "old") && Order("open").IssuerGroupId == null && Order("done").IssuerGroupId == "old",
                "Only an open order may forget its dropped issuer.");
            game = Reopen(game, slot);

            Manage("f3", "dissolve", 4);
            Define("old", 5);
            Manage("team", "reparent", 5, "old");
            game.ReportCommandLink(new("cut", 5, "hq", "cutOff"));
            game = Reopen(game, slot);
            var held = game.DeliverCommandOrders(new("held", 20));
            Require(held.BlockedOrderIds.Single() == "open" && Order("open").Status == "delayed", "An order must not skip a cut link through a group that reuses its issuer's ID.");
            game.ReportCommandLink(new("mend", 21, "hq", "connected"));
            Require(game.DeliverCommandOrders(new("sent", 21)).DeliveredOrderIds.Single() == "open", "The order must arrive once every link is up.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    // Saves from before #350 can hold an open order that names a dropped group, or a newer group that took over the ID.
    private static void OlderSaves(string root)
    {
        string slot = Path.Combine(root, "ended-older.sim");
        using (var game = Start(slot))
        {
            game.DefineCommandGroup(new("team", 1, "team", "scout", "hq", IssuerId: "boss"));
            game.IssueCommandOrder(new("open", 1, "open", "team", "boss", "advance", LatencyTicks: 10));
            game.IssueCommandOrder(new("done", 1, "done", "team", "boss", "advance", LatencyTicks: 1, ExpiresAt: 2));
            game.DeliverCommandOrders(new("expire", 2));
            game.DefineCommandGroup(new("late", 3, "late", "aide", "hq", IssuerId: "boss"));
            game.ManageCommandGroup(new("move", 3, "team", "reparent", "boss", NewParentGroupId: "late"));
            game.ReportCommandLink(new("cut", 3, "hq", "cutOff"));
            game.Save();
        }
        foreach (string issuer in new[] { "hq", "late", "gone" })
        {
            string copy = slot + $".{issuer}";
            WriteIssuer(slot, copy, issuer);
            var game = EngineSession.Connect(Manifest(), copy);
            try
            {
                CommandOrderView Order(string id) => Status(game).Orders.Single(o => o.OrderId == id);
                Require(Order("open").IssuerGroupId == (issuer == "hq" ? "hq" : null), $"Wrong issuer after opening an order from '{issuer}'.");
                Require(Order("done").IssuerGroupId == issuer, "A settled order must keep its issuer.");
                var sent = game.DeliverCommandOrders(new("send", 20));
                string id = (issuer == "hq" ? sent.DeliveredOrderIds : sent.BlockedOrderIds).Single();
                Require(id == "open", $"An order from '{issuer}' took the wrong route.");
                game = Reopen(game, copy);
            }
            finally { game.Dispose(); }
        }
    }

    private static void WriteIssuer(string slot, string copy, string issuer)
    {
        byte[] data = File.ReadAllBytes(slot);
        int start = Array.IndexOf(data, (byte)'\n') + 1;
        var save = JsonNode.Parse(data.AsSpan(start + SHA256.HashSizeInBytes))!.AsObject();
        var book = save["command"].Deserialize<CommandImage>(EngineSession.Json)!;
        book = book with { Orders = [.. book.Orders.Select(o => o with { IssuerGroupId = issuer })] };
        book = book with { Digest = CommandBook.ComputeDigest(book.Tick, book.Groups, book.Delegations, book.Directives, book.Orders, book.Successions, book.Events) };
        save["command"] = JsonSerializer.SerializeToNode(book, EngineSession.Json);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(save);
        File.WriteAllBytes(copy, [.. data.AsSpan(0, start), .. SHA256.HashData(body), .. body]);
    }

    private static void Delegations(string root)
    {
        string slot = Path.Combine(root, "ended-delegations.sim");
        var game = Start(slot);
        try
        {
            bool Give(string id, long tick, string from = "boss", string to = "scout", long? until = null, bool pass = false, long revision = 1, bool active = true) =>
                game.SetCommandDelegation(new($"{id}@{tick}/{revision}", tick, id, "hq", from, to, revision,
                    pass ? ["delegate", "orders"] : ["orders"], Until: until, CanSubdelegate: pass, Active: active));
            bool Kept(string id) => Status(game).Delegations.Any(d => d.DelegationId == id);
            Give("a-top", 1, to: "aide", pass: true);
            Give("b-sub", 1, from: "aide", to: "medic");
            Give("timed", 1, until: 20);
            Give("early", 1);
            for (int i = 4; i < MaxDelegations; i++) Give($"d{i:D5}", 2);
            Refused(game, () => Give("n1", 3), "The limit 'commandDelegations' is reached: 8192.", "A live delegation must never be dropped.");

            // Revoking the top one leaves the other without power, so both have ended. The save needs the top one while the other is kept.
            Give("a-top", 4, revision: 2, to: "aide", active: false);
            Give("n2", 5);
            LimitProbe.Room(game, "commandDelegations", 1);
            Require(Kept("a-top") && !Kept("b-sub"), "A delegation must stay while another one refers to it.");
            game = Reopen(game, slot);
            LimitProbe.Room(game, "commandDelegations", 1);
            Give("n3", 5);
            Require(!Kept("a-top"), "The revoked delegation must be dropped next.");
            Refused(game, () => Give("n4", 6), "The limit 'commandDelegations' is reached: 8192.", "Two ended delegations made room for three.");

            // Oldest grant first, whatever the IDs.
            Give("n2", 7, revision: 2, active: false);
            Give("early", 7, revision: 2, active: false);
            // Both were granted earlier, so they may go right away.
            LimitProbe.Room(game, "commandDelegations", 2);
            Give("n5", 8);
            LimitProbe.Room(game, "commandDelegations", 1);
            Require(!Kept("early") && Kept("n2"), "The oldest ended delegation must be dropped first.");
            Give("n6", 8);

            Refused(game, () => Give("n7", 20), "The limit 'commandDelegations' is reached: 8192.", "A delegation that expires in this tick must stay.");
            Give("n7", 21);
            Require(!Kept("timed") && Status(game).Delegations.Length == MaxDelegations, "An expired delegation must make room.");
            Give("n7", 21, revision: 2, active: false);
            Refused(game, () => Give("n8", 21), "The limit 'commandDelegations' is reached: 8192.", "A delegation granted in this tick must stay.");
            Give("timed", 22);
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    private static void StandingOrders(string root)
    {
        string slot = Path.Combine(root, "ended-directives.sim");
        var game = Start(slot);
        try
        {
            void Set(string id, long tick, long revision = 1, bool active = true) =>
                game.SetStandingDirective(new($"{id}@{tick}/{revision}", tick, id, "hq", "boss", revision, "hold", Active: active));
            bool Kept(string id) => Status(game).Directives.Any(d => d.DirectiveId == id);
            for (int i = 0; i < MaxDirectives; i++) Set($"s{i:D5}", 1);
            Refused(game, () => Set("n1", 2), "The limit 'standingDirectives' is reached: 4096.", "A live standing order must never be dropped.");
            Set("s00009", 3, 2, false);
            Set("s00009", 3, 3);
            Refused(game, () => Set("n1", 4), "The limit 'standingDirectives' is reached: 4096.", "A standing order that was resumed is live.");
            Set("s00008", 5, 2, false);
            Refused(game, () => Set("n1", 5), "The limit 'standingDirectives' is reached: 4096.", "A standing order ended in this tick must stay.");
            Set("s00007", 6, 2, false);
            game = Reopen(game, slot);
            LimitProbe.Room(game, "standingDirectives", 1);
            Set("n1", 7);
            LimitProbe.Room(game, "standingDirectives", 1);
            Require(!Kept("s00008") && Kept("s00007") && Kept("s00009"), "The standing order that ended first must be dropped first.");
            Set("s00008", 7);
            Require(!Kept("s00007") && Status(game).Directives.Length == MaxDirectives, "The next ended standing order must make room.");
            Refused(game, () => Set("n2", 8), "The limit 'standingDirectives' is reached: 4096.", "Two ended standing orders made room for three.");
            game = Reopen(game, slot);
        }
        finally { game.Dispose(); }
    }

    // Fills all four lists. Only 40 groups have ended, so squads added later are soon dropped too.
    private static void Fill(EngineSession game)
    {
        for (int i = 1; i < MaxGroups; i++) game.DefineCommandGroup(new($"fg{i}", 1, $"f{i:D5}", "boss", "hq"));
        for (int i = 0; i < MaxDelegations; i++)
            game.SetCommandDelegation(new($"fd{i}", 1, $"f{i:D5}", "hq", "boss", "aide", 1, ["orders"], Until: 2 + i % 5));
        for (int i = 0; i < MaxDirectives; i++) game.SetStandingDirective(new($"fs{i}", 1, $"f{i:D5}", "hq", "boss", 1, "hold"));
        for (int i = 0; i < MaxOrders; i++) game.IssueCommandOrder(new($"fo{i}", 1, $"f{i:D5}", "hq", "boss", "advance", ExpiresAt: 2));
        game.DeliverCommandOrders(new("fill", 2));
        for (int i = 0; i < MaxDirectives; i++)
            game.SetStandingDirective(new($"fe{i}", 2 + i / 2_048, $"f{i:D5}", "hq", "boss", 2, "hold", Active: false));
        for (int i = 1; i <= 40; i++) game.ManageCommandGroup(new($"fx{i}", 3 + i / 8, $"f{i * 7:D5}", "dissolve", "boss"));
    }

    private static void LongRuns(string root)
    {
        foreach (string? encoding in new[] { null, "br2" })
        {
            // Two copies of one world with full lists. One is reopened on the way, and both must drop the same entries.
            string slotA = Path.Combine(root, $"ended-long-a{encoding}.sim"), slotB = Path.Combine(root, $"ended-long-b{encoding}.sim");
            var a = Start(slotA, encoding);
            Fill(a);
            a.Save();
            File.Copy(slotA, slotB);
            var b = EngineSession.Connect(Manifest(encoding), slotB);
            try
            {
                void Both(Action<EngineSession> act) { act(a); act(b); }
                int n = 0;
                // Everything a squad has ends with it. Two squads a tick, so ties within a tick matter.
                void Squad(long tick, bool orders)
                {
                    string id = $"q{n++:D5}";
                    Both(g =>
                    {
                        g.DefineCommandGroup(new("g" + id, tick, id, "boss", "hq"));
                        g.SetCommandDelegation(new("d" + id, tick, id, id, "boss", "aide", 1, ["delegate", "orders"], CanSubdelegate: true));
                        g.SetCommandDelegation(new("e" + id, tick, "sub-" + id, id, "aide", "scout", 1, ["orders"]));
                        g.SetStandingDirective(new("s" + id, tick, id, id, "boss", 1, "hold"));
                        for (int i = 0; i < (orders ? 4 : 0); i++) g.IssueCommandOrder(new($"o{i}{id}", tick, $"{id}-{i}", id, "boss", "advance"));
                        g.ManageCommandGroup(new("x" + id, tick, id, "dissolve", "boss"));
                    });
                }
                for (int round = 0; round < 2; round++)
                {
                    b = Reopen(b, slotB, encoding);
                    for (int i = 0; i < 30; i++) Squad(10 + n / 2, i % 3 != 0);
                    for (int i = 0; i < 60; i++)
                    {
                        string id = $"hq{round}-{i:D2}";
                        long tick = 10 + n / 2;
                        Both(g =>
                        {
                            g.IssueCommandOrder(new("o" + id, tick, id, "hq", "boss", "advance"));
                            g.RespondCommandOrder(new("r" + id, tick, id, "aide", "completed"));
                        });
                    }
                    Require(Show(a) == Show(b), $"Reopening changed what a full world drops ({encoding ?? "plain"}, round {round}).");
                }
                var end = Status(a);
                Require(end.Groups.Length == MaxGroups && end.Groups.All(g => g.GroupId != "q00000"), "The test must reach groups of its own squads.");
                Require(end.Delegations.Length <= MaxDelegations && end.Directives.Length <= MaxDirectives && end.Orders.Length <= MaxOrders,
                    "A list grew past its limit.");
            }
            finally { a.Dispose(); b.Dispose(); }
        }
    }
}
