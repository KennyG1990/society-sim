#nullable enable
using SocietySim.Hosting;

/// <summary>A payment on a lease whose sums don't fit into a number is refused, and nothing has changed (#504).</summary>
internal static partial class SavedTradeStateContract
{
    private static void SumsOfALease()
    {
        const long Most = long.MaxValue, Half = 1L << 62;
        // Everything is as it was before the last trade. The largest sum that fits is accepted, and with one more it's refused.
        foreach (var (what, trades) in new (string, Func<long, Trade[]>)[]
        {
            // Granted at 3, paid for the first time one period later, and for the second time after two.
            ("due date after a payment", over => [Lease(3, new(7, (Most - 3) / 2 + over)), Rent("one")]),
            ("due date after a missed payment", over => [Lease(3, new(Half, (Most - 3) / 2 + over)), new("one", "defaultLease", "p1", Most / 2 + 9, "lease")]),
            ("rent for a lease", over => [Lease(3, new(Half - 1 + over, 5)), Rent("one"), Back(Half - 1 + over), Rent("two")]),
            ("rent of a firm", over => [Firm, Branch, Lease(3, new(Half - 1 + over, 5, FirmId: "inn")), Lease(3, new(Half - 1 + over, 5, FirmId: "inn"), "field"), Rent("one"), Back(Half - 1 + over), Rent("two", "field")]),
            ("repairs for a lease", over => [Lease(3, new(7, 5)), Repair("one", Half), Back(Half), Repair("two", Half - 1 + over)]),
            ("repairs of a firm", over => [Firm, Branch, Lease(3, new(7, 5, FirmId: "inn")), Lease(3, new(7, 5, FirmId: "inn"), "field"), Repair("one", Half), Back(Half), Repair("two", Half - 1 + over, "field")]),
        })
            foreach (int? keep in new int?[] { null, 1_000, 0 })
                foreach (long over in new long[] { 0, 1 })
                {
                    var town = new Town("late");
                    foreach (var (who, coins) in new[] { ("p1", 1), ("p2", what.Contains("missed") ? 0 : Half), ("p3", 100), ("p4", 100) }) town.Bank.Open(new(who, "coin", coins));
                    if (keep is { } n) town.Book.KeepState(n);
                    // Enough for old trades to go.
                    Trade[] all = [.. Enumerable.Range(0, 40).Select(i => new Trade($"f{i}", "wage", i % 2 == 0 ? "p3" : "p4", 1, Other: i % 2 == 0 ? "p4" : "p3", Price: 1)), .. trades(over)];
                    foreach (var t in all[..^1]) Require(town.Do(t) is "True", $"Setup: {what}, {t.EventId}: {town.Do(t)}");
                    string book = town.Save(), bank = town.SaveBank(), at = $"{what}, {over} over, keep {keep}";
                    string answer = town.Do(all[^1]);
                    Require(over == 0 ? answer == "True" : answer.StartsWith("OverflowException"), $"{at}: {answer}");
                    Require(over == 0 || town.Save() == book && town.SaveBank() == bank, $"{at}: it was refused, but something has changed.");
                    book = town.Save();
                    town.Open(book);
                    Require(town.Save() == book, $"{at}: it must be the same once it's opened.");
                }

        // Whoever pays has missed nothing any more.
        var late = new Town("late");
        foreach (var (who, coins) in new[] { ("p1", 100), ("p2", 0) }) late.Bank.Open(new(who, "coin", coins));
        long Missed(string answer) => answer == "True" ? late.Book.View().Leases!.Single().Missed : throw new Exception(answer);
        Require(Missed(late.Do(Lease(3, new(7, 5, MaxMissed: 3)))) == 0, "Setup: a new lease.");
        Require(Missed(late.Do(new("one", "defaultLease", "p1", 9, "lease"))) == 1 && Missed(late.Do(new("two", "defaultLease", "p1", 14, "lease"))) == 2, "Setup: two payments must be missed.");
        Require(Missed(late.Do(new("lend", "wage", "p1", 14, Other: "p2", Price: 7))) == 2 && Missed(late.Do(new("paid", "payRent", "p2", 14, "lease"))) == 0, "They have paid.");

        static Trade Lease(long tick, LeaseTerms terms, string id = "lease") => new(id, "grantLease", "p1", tick, Other: "p2", Site: id == "lease" ? "s0" : "s1", Due: Most) { Lease = terms };
        static Trade Rent(string id, string lease = "lease") => new(id, "payRent", "p2", 5, lease);
        static Trade Repair(string id, long price, string lease = "lease") => new(id, "payRepair", "p2", 5, lease, "p1", Price: price);
        static Trade Back(long price) => new("back", "wage", "p1", 5, Other: "p2", Price: price);
    }

    private static Trade Firm => new("open", "openFirm", "p2", 2, Site: "s0") { FirmId = "inn" };
    private static Trade Branch => new("branch", "addBranch", "p2", 2, Site: "s1") { FirmId = "inn" };
}
