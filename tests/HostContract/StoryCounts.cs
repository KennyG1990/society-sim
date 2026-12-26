#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Coins and goods are counted before and after every step. Only an opened account brings coins, and only a few trades bring goods or use them up.
/// Everything else hands them on, so the sum stays the same. A shelf only gets emptier by what somebody took when they finished something there.
/// </summary>
internal sealed class NothingFromNowhere : StoryRule
{
    internal override string Name => "nothing comes from nowhere";
    private Dictionary<string, decimal> before = [];
    private readonly HashSet<string> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> takes = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> shelves = new(StringComparer.Ordinal);
    private readonly HashSet<string> byParts = new(StringComparer.Ordinal);
    private bool coins, goods, crews, caravans;

    internal override void Begin(HostManifest manifest)
    {
        bool Has(string module) => manifest.Enable.Contains(module);
        (coins, goods, crews, caravans) = (Has("economy"), Has("commerce"), Has("skills"), Has("network"));
    }

    internal override void After(Step step, Answer answer, StoryGame game)
    {
        var data = JsonNode.Parse(answer.Line)!["data"]!;
        if (step.Op == "defineAction" && answer.Accepted) takes[(string)data["actionId"]!] = (int)data["units"]!;
        if (step.Op == "defineAction" && answer.Accepted && (bool?)data["divisible"] == true) byParts.Add((string)data["resourceId"]!);
        if (step.Op == "supplyTarget" && answer.Accepted) shelves[(string)data["targetId"]!] = (string)data["resourceId"]!;
        if (step.Op == "openAccount" && answer.Accepted) accounts.Add((string)data["account"]!);
        var after = Count(game);
        var expected = new Dictionary<string, decimal>(before, StringComparer.Ordinal);
        // Whatever makes something out of something else may lose some of it on the way.
        bool less = false;
        if (answer.Worked)
        {
            void Add(string what, decimal units) => expected[what] = expected.GetValueOrDefault(what) + units;
            if (step.Op == "openAccount") Add("coins " + data["currency"], (long)data["amount"]!);
            if (step.Op == "trade")
            {
                var trade = data.Deserialize<Trade>(EngineSession.Json)!;
                var used = trade.Reference is { } id ? lots.FirstOrDefault(l => l.Id == id) : null;
                if (trade.Kind == "stock") Add("goods " + trade.Good, trade.Units);
                if (trade.Kind is "consume" or "produce") Add("goods " + used!.Good, -trade.Units);
                if (trade.Kind == "produce") Add("goods " + trade.Good, trade.Units - trade.Waste);
                less = trade.Kind is "makeBatch";
            }
            if (step.Op == "supplyTarget") Add("units on " + data["targetId"], (int)data["units"]!);
            // A shelf that fills up by itself isn't counted. From now on it is, or no longer.
            if (step.Op == "setTargetReplenishment" && "units on " + data["targetId"] is var refilled) expected[refilled] = after.GetValueOrDefault(refilled);
            if (step.Op == "reconcileTarget") expected["units on " + data["targetId"]] = (int)data["units"]!;
            if (!RefusedChangesNothing.Asks(step.Op)) foreach (var (shelf, units) in Taken(answer.Result)) Add("units on " + shelf, -units);
            // What can be interrupted is used up bit by bit, and the answers don't say how much. Then all that counts is that there's never more than before.
            foreach (var (shelf, _) in shelves.Where(s => byParts.Contains(s.Value)))
                if ("units on " + shelf is var some && after.GetValueOrDefault(some) <= before.GetValueOrDefault(some) + (step.Op == "supplyTarget" && (string)data["targetId"]! == shelf ? (int)data["units"]! : 0)) expected[some] = after.GetValueOrDefault(some);
            less |= step.Op is "completeCrewStage" or "consumeStock" or "transferWorkdayStock";
            // What a caravan loses on the way is in the report.
            if (step.Op == "reportCaravanEvent")
                foreach (var lost in data["cargoLosses"] as JsonArray ?? []) Add("goods " + loaded[((string)data["caravanId"]!, (string)lost!["lotId"]!)], -(int)lost["lostUnits"]!);
        }
        foreach (string what in expected.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            decimal then = expected.GetValueOrDefault(what), now = after.GetValueOrDefault(what);
            Require(now == then || what.StartsWith("units", StringComparison.Ordinal) && !after.ContainsKey(what) && Refills(game, what) || less && now < then && what.StartsWith("goods", StringComparison.Ordinal), $"{(now > then ? "more" : "less")} {what[..what.LastIndexOf(' ')]} after {step.Op}{(step.Op == "trade" ? " " + data["kind"] : "")}",
                () => $"{what}: {then} expected, {now} counted. {answer.Line}\n  {answer.Text}");
        }
        before = after;
        lots = goods ? game.Session.ReadTrade().Lots : [];
    }

    private Lot[] lots = [];
    private readonly Dictionary<(string Caravan, string Lot), string> loaded = [];

    // Everything that somebody finished in this step.
    private IEnumerable<(string Shelf, int Units)> Taken(JsonNode? node)
    {
        if (node is JsonArray list) return list.SelectMany(Taken);
        if (node is not JsonObject row) return [];
        if ((string?)row["kind"] is "completed" or "tooLow" or "tooHigh" && row["step"] is JsonObject done && (string?)done["targetId"] is { } shelf && (string?)done["actionId"] is { } action) return [(shelf, takes[action])];
        return row.SelectMany(p => Taken(p.Value));
    }

    // Such a shelf fills up by itself.
    private static bool Refills(StoryGame game, string what) => game.Session.ReadBehavior(new(TargetId: what["units on ".Length..])).Stock?.Replenishment != null;

    private Dictionary<string, decimal> Count(StoryGame game)
    {
        var sum = new Dictionary<string, decimal>(StringComparer.Ordinal);
        void Add(string what, decimal units) { if (units != 0) sum[what] = sum.GetValueOrDefault(what) + units; }
        void Coins(string account, decimal units) => Add("coins " + game.Session.Balance(account).Currency, units);
        if (coins) foreach (string account in accounts) Coins(account, game.Session.Balance(account).Amount);
        if (goods)
        {
            var book = game.Session.ReadTrade();
            foreach (var lot in book.Lots) Add("goods " + lot.Good, lot.Units);
            foreach (var order in book.Orders)
            {
                Add("goods " + order.Good, order.Units);
                Coins(order.Buyer, (decimal)order.Units * (order.Price + order.Wage));
            }
        }
        foreach (string shelf in shelves.Keys)
            if (game.Session.ReadBehavior(new(TargetId: shelf)).Stock is { Replenishment: null } stock) Add("units on " + shelf, stock.Units);
        if (crews)
            foreach (var given in game.Session.CrewProjectStatus(new()).Projects.SelectMany(p => p.Commits).Where(c => !c.Consumed && !c.Refunded)) Add("goods " + given.Good, given.Units);
        if (caravans)
            foreach (var caravan in game.Session.NetworkStatus(new()).Caravans)
            {
                foreach (var load in caravan.Cargo)
                {
                    Add("goods " + load.Good, load.RemainingUnits);
                    foreach (string id in new[] { load.CargoKey, load.OriginalLotId }) loaded[(caravan.CaravanId, id)] = load.Good;
                }
                if (caravan.CoinAccount is { } account) Coins(account, caravan.RemainingCoinEscrow);
            }
        return sum;
    }
}
