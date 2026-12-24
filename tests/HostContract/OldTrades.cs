#nullable enable
using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// With retainTrades old trades go once nothing needs them any more. Goods, balances and decisions stay as they are (#413, part 3).
/// </summary>
internal static partial class SavedTradeStateContract
{
    // Fields that differ when old trades are gone. Everything else has to be the same.
    private static readonly string[] OfOldTrades = ["compact", "verifiedPayments", "log", "retain", "dropped", "nextDrop", "mentioned", "carriers"];
    // What a trade started goes with it when it's over. It may be missing, but not be different.
    private static readonly string[] MayBeOver = ["loans", "plans", "restocks", "shops", "leaseRecords", "production", "bases", "usedTools", "batchTools"];

    private static object? Hold(object of, string field) => of.GetType().GetFields(Hidden).Single(f => Name(f) == field).GetValue(of);

    /// <summary>The same trades with every trade kept, and with N kept. The second and third world may only lack what's over.</summary>
    private static void DropsNothingNeeded() => SameWithoutOldTrades(0, 24, false);

    /// <summary>The same, and every other amount is the smallest there may be. A check that asks for more than the trade did would show here.</summary>
    private static void SmallestAmounts() => SameWithoutOldTrades(500, 24, true);

    private static void SameWithoutOldTrades(int first, int count, bool small)
    {
        Parallel.ForEach(Enumerable.Range(first, count), seed =>
        {
            int newest = new[] { 0, 5, 50 }[seed % 3];
            string world = $"old{seed}";
            Town all = new(world), running = new(world), opened = new(world);
            foreach (var town in new[] { all, running, opened }) Settle(town.Bank);
            running.Book.KeepState(newest);
            opened.Book.KeepState(newest);
            var trader = new Trader(seed, small);
            for (int step = 0; step < 1200; step++)
            {
                foreach (var trade in trader.Next(all))
                {
                    string expected = all.Do(trade), got = running.Do(trade), again = opened.Do(trade);
                    Require(expected == got && got == again, $"{world}, step {step}, keeps {newest}: {trade}\nis '{expected}' with every trade, '{got}' without old ones, and '{again}' when it was reopened.");
                }
                if (step % 5 == 4) opened.Open(opened.Save());
                if (step % 20 != 19) continue;
                string save = running.Save();
                Require(save == opened.Save() && running.SaveBank() == opened.SaveBank(), $"{world}, step {step}: a running world and a reopened one save differently.");
                SameButOver(all, running, $"{world}, step {step}");
            }
            Require(running.Book.Capture().State is { NextDrop: > 0 }, $"{world}: the save doesn't say when the next trades go.");
            Require(running.Book.DroppedCount > 300, $"{world}: Setup: only {running.Book.DroppedCount} trades went.");
        });
    }

    private static string Permit(object shop) => ((Trade)Hold(shop, "permit")!).EventId;
    private static string[] Permits(object shops) => [.. ((IDictionary)shops).Keys.Cast<string>().Select(id => $"{id}: {Permit(((IDictionary)shops)[id]!)}")];

    private static void SameButOver(Town all, Town less, string at)
    {
        foreach (var field in typeof(Commerce).GetFields(Hidden).Where(f => !OfOldTrades.Contains(Name(f))))
        {
            object? full = field.GetValue(all.Book), now = field.GetValue(less.Book);
            if (!MayBeOver.Contains(Name(field)))
            {
                // Firms and workshops name what they had going, such as leases. They're compared below.
                if (Name(field) == "shipments") Same(Permits(full!), Permits(now!), $"{at}: shipments");
                else if (Name(field) is not ("firmRecords" or "managedOrders")) Same(full, now, $"{at}: {Name(field)}");
                continue;
            }
            var before = (IDictionary)full!;
            foreach (DictionaryEntry row in (IDictionary)now!)
            {
                Require(before.Contains(row.Key), $"{at}: {Name(field)}[{row.Key}] came from nowhere.");
                bool shop = Name(field) is "restocks" or "shops" or "production";
                Same(shop ? Permit(before[row.Key]!) : before[row.Key], shop ? Permit(row.Value!) : row.Value, $"{at}: {Name(field)}[{row.Key}]");
            }
        }
        // What isn't over must still be there.
        TradeView full2 = all.Book.View(), now2 = less.Book.View();
        void Rows<T>(IEnumerable<T>? expected, IEnumerable<T>? got, Func<T, bool> over, string what)
        {
            string[] a = Texts((expected ?? []).Where(x => !over(x)).ToArray()), b = Texts((got ?? []).Where(x => !over(x)).ToArray());
            Require(a.SequenceEqual(b), $"{at}: {what}: {string.Join("\n", a.Except(b))}\nor\n{string.Join("\n", b.Except(a))}");
        }
        Rows(full2.Lots, now2.Lots, _ => false, "lots");
        Rows(full2.Offers, now2.Offers, _ => false, "offers");
        Rows(full2.Orders, now2.Orders, _ => false, "orders");
        Rows(full2.Agreements, now2.Agreements, a => a.Balance == 0, "agreements");
        Rows(full2.Workshops, now2.Workshops, w => w.Closed, "workshops");
        Rows(full2.Procurement, now2.Procurement, p => p.State is "fulfilled" or "stopped", "mandates");
        Rows(full2.Leases, now2.Leases, l => !l.Active, "leases");
        Rows(full2.Firms?.Select(f => f with { LeaseIds = [] }), now2.Firms?.Select(f => f with { LeaseIds = [] }), _ => false, "firms");
        Require(full2.Held == now2.Held, $"{at}: {full2.Held} or {now2.Held} held?");
        foreach (string who in People)
        {
            Require(all.Bank.Balance(who) == less.Bank.Balance(who), $"{at}: {who} has {less.Bank.Balance(who).Amount} instead of {all.Bank.Balance(who).Amount}.");
            Require(all.Book.HasScheduleHistory(who) == less.Book.HasScheduleHistory(who), $"{at}: did {who} ever work?");
            Require(all.Book.Committed(who) == less.Book.Committed(who), $"{at}: does {who} still have something?");
        }
    }
}
