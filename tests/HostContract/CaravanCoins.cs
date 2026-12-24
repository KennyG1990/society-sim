#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#456: an order and a caravan can have the same name, and both hold coins.</summary>
internal static class CaravanCoinsContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding, int? keep, bool network = true) => new(1, "coins", ["actorIds", "actionOutcomes", "witnesses", "accountIds", "openingBalances"],
        network ? ["identity", "social", "economy", "commerce", "network"] : ["identity", "social", "economy", "commerce"])
        { CheckpointEncoding = encoding, Compaction = keep == null ? null : new CompactionPolicy { RetainTrades = keep } };

    private static readonly string[] People = ["seller", "buyer", "carrier"];

    /// <summary>Someone orders ale and also sends a caravan with coins. The game is saved and opened after every step.</summary>
    private static string Story(string directory, HostManifest manifest, string order, bool caravanFirst, bool lost, Action<HostManifest, string>? halfway = null, string caravan = "c1", int coins = 10)
    {
        string slot = Path.Combine(directory, $"coins-{Guid.NewGuid():N}.sim");
        var game = EngineSession.Connect(manifest, slot);
        var story = new System.Text.StringBuilder();
        bool network = manifest.Enable.Contains("network");
        long Coins(string who) => game.Balance(who).Amount;
        void Then(string what)
        {
            string before = string.Join(" ", People.Select(Coins));
            game.Save();
            game.Dispose();
            game = EngineSession.Connect(manifest, slot);
            Require(string.Join(" ", People.Select(Coins)) == before, $"Opening must not move coins ({what}).");
            story.AppendLine($"{what}: {before}");
        }
        try
        {
            foreach (string p in People)
            {
                game.BindActor(new(p, p, "person"));
                game.OpenAccount(new(p, "coin", 100));
            }
            if (network)
            {
                game.BindActor(new("leader", "leader", "person"));
                game.DefineSettlement(new("hub", 0, "hub"));
                game.DefineSettlement(new("mill", 0, "mill"));
                game.DefineRoute(new("road", 0, "road", "hub", "mill", 1, 2));
            }
            // Nothing needs this one later, so it can go when the clock moves on.
            game.Trade(new("tip", "wage", "seller", 0, Other: "buyer", Price: 1));
            game.Trade(new("ale", "stock", "seller", 0, Site: "hub", Good: "ale", Units: 5));
            game.Trade(new("sale", "offer", "seller", 0, "ale", Units: 5, Price: 2));
            void Order() => Require(game.Trade(new(order, "buy", "buyer", 1, "sale", "carrier", "hub", "ale", 2, 2, 1, 99)), "Setup: the order must be new.");
            void Send() => Require(game.DispatchCaravan(new("go", 1, caravan, "road", "hub", "mill", "leader", CoinEscrow: coins, CoinAccount: coins > 0 ? "buyer" : null)), "Setup: the caravan must be new.");
            if (network && caravanFirst) { Send(); Then("sent"); }
            Order();
            Then("ordered");
            if (network && !caravanFirst) { Send(); Then("sent"); }
            Require(Coins("buyer") == (network ? 95 - coins : 95), $"Both must hold their coins: {Coins("buyer")}.");
            halfway?.Invoke(manifest, slot);
            if (network && lost)
            {
                game.ReportCaravanEvent(new("robbed", 2, caravan, "loss", CoinLost: 4, CoinLossAccount: "carrier"));
                Then("robbed");
            }
            game.Trade(new("pick", "pickup", "carrier", 2, order, Site: "hub"));
            Then("picked up");
            game.Trade(new("bring", "deliver", "carrier", 3, order, Units: 2));
            Then("delivered");
            if (network)
            {
                game.ArriveCaravan(new("there", 9, caravan, coins > 0 ? "buyer" : null));
                Then("arrived");
            }
            Require(People.Sum(Coins) == 300, "No coin may be lost.");
            return story.ToString();
        }
        finally { game.Dispose(); }
    }

    internal static void Check(string directory)
    {
        foreach (var (encoding, keep) in new (string?, int?)[] { (null, null), ("br1", null), ("br2", null), ("br2", 0) })
        {
            foreach (bool first in new[] { false, true })
                foreach (bool lost in new[] { false, true })
                    Require(Story(directory, Manifest(encoding, keep), "caravan/c1", first, lost) == Story(directory, Manifest(encoding, keep), "order", first, lost), "The name of an order must not matter.");
            Require(Story(directory, Manifest(encoding, keep, false), "caravan/c1", false, false) == Story(directory, Manifest(encoding, keep, false), "order", false, false), "Without caravans it's a name like any other.");
        }

        // With old trades gone, a save says whose coins they are.
        int found = 0;
        void Damage(HostManifest manifest, string slot)
        {
            JsonArray Held(JsonObject save) => save["economy"]!["compacted"]!["current"]!["held"]!.AsArray();
            if (SaveEdits.Read(slot)["economy"]!["compacted"]?["current"] == null) return;
            var rows = Held(SaveEdits.Read(slot)).Select(r => $"{r!["order"]} {r["funds"]} {r["trade"]}").ToArray();
            Require(rows is ["caravan/c1 6 true", "caravan/c1 10 "], $"The order and the caravan: {string.Join("; ", rows)}.");
            found++;
            void Refuse(string reason, Action<JsonArray> edit) => SaveEdits.Refuse(manifest, slot, reason, save => edit(Held(save)));
            Refuse("Invalid held funds.", h => h[0]!["trade"] = false);
            Refuse("Invalid held funds.", h => h[0]!["order"] = "order");
            Refuse("Invalid held funds.", h => h[0]!.AsObject().Remove("trade"));
            Refuse("Invalid held funds.", h => h[1]!["trade"] = true);
            Refuse("Escrow mismatch.", h => { h[0]!.AsObject().Remove("trade"); h[1]!["trade"] = true; });

            // Coins that neither an order nor a caravan holds, taken from someone's account so that the sums still agree.
            foreach (var (name, funds, marked) in new[] { ("caravan/ghost", 5, false), ("caravan/ghost", 5, true), ("caravan/ghost", 0, false), ("ghost", 5, false), ("tip", 5, false) })
                SaveEdits.Refuse(manifest, slot, "Escrow mismatch.", save =>
                {
                    var current = save["economy"]!["compacted"]!["current"]!;
                    var carrier = current["balances"]!.AsArray().Single(b => (string?)b!["account"] == "carrier")!;
                    carrier["amount"] = (long)carrier["amount"]! - funds;
                    var row = new JsonObject { ["order"] = name, ["buyer"] = "carrier", ["funds"] = funds };
                    if (marked) row["trade"] = true;
                    Held(save).Add(row);
                });
        }
        foreach (bool first in new[] { false, true }) Story(directory, Manifest("br2", 0), "caravan/c1", first, false, Damage);
        Require(found == 2, "Setup: both saves must say what is held.");

        // The first engines that dropped old trades wrote the same list without the mark.
        int old = 0;
        void Unmarked(HostManifest manifest, string slot)
        {
            void Unmark(JsonObject save) => Require(save["economy"]!["compacted"]!["current"]!["held"]!.AsArray().Single(r => (string?)r!["order"] == "caravan/c1")!.AsObject().Remove("trade"), "Setup: the order is marked.");
            SaveEdits.Open(manifest, slot, Unmark, game =>
            {
                game.Trade(new("pick", "pickup", "carrier", 2, "caravan/c1", Site: "hub"));
                game.Trade(new("bring", "deliver", "carrier", 3, "caravan/c1", Units: 2));
                Require(game.Balance("seller").Amount == 103 && game.Balance("carrier").Amount == 102, "The order must pay what it held.");
                old++;
            });
        }
        Story(directory, Manifest("br2", 0, false), "caravan/c1", false, false, Unmarked);
        foreach (bool first in new[] { false, true })
            foreach (string caravan in new[] { "c2", "caravan/c1", "c" })
                Story(directory, Manifest("br2", 0), "caravan/c1", first, false, Unmarked, caravan);
        // A caravan of that name that carries no coins holds none.
        foreach (bool first in new[] { false, true }) Story(directory, Manifest("br2", 0), "caravan/c1", first, false, Unmarked, coins: 0);
        Require(old == 9, "Setup: every one of these saves must open.");
        Console.WriteLine("PASS: #456 orders and caravans keep their coins apart");
    }
}
