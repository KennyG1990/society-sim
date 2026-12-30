#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// A village in which everybody lives off something (#727). Farmers and fishers are paid for their work, what they bring in goes to the shop on the square, and everybody buys their food there, at the price of the day.
/// In some villages the field stops giving after a third of the time. The game does what a game does here: it brings goods to the shelf, watches the price and says who was with whom.
/// It does so by what happens in this world, so it's another story as soon as people do something else.
/// </summary>
internal sealed class StoryVillage
{
    internal const int Length = 600;
    private const int Meal = 1_250, Usual = 10;
    internal static readonly string[] Modules = ["affect", "behavior", "coalitions", "commerce", "cooperation", "deliberation", "economy", "identity", "institutions", "markets", "memory", "social"];

    private readonly int seed, length;
    private readonly bool fails;
    private readonly string[] homes;
    private readonly (string Name, string Home, string Work)[] all;

    internal static void Knows(string module)
    {
        if (!Modules.Contains(module)) throw new ArgumentException($"A village doesn't have the module '{module}'. It has {string.Join(", ", Modules)}.");
    }

    internal HostManifest Manifest { get; }
    internal string[] People => [.. all.Select(p => p.Name)];

    internal StoryVillage(int seed, bool fails, int length = Length)
    {
        (this.seed, this.fails, this.length) = (seed, fails, length);
        homes = [.. Enumerable.Range(0, Pick("homes", 3, 5)).Select(i => $"home-{i}")];
        all = [.. Enumerable.Range(0, Pick("people", 8, 14)).Select(i => ($"p{Hash($"name {i}") % 9_000 + 1_000}-{i}", homes[i % homes.Length], i == 0 ? "keep" : i % 3 == 2 ? "fish" : "farm"))];
        Manifest = new(1, $"village-{seed}", StoryWriter.Provides(Modules), Modules);
    }

    // The same question always gets the same answer, whatever else happens in this world. So two villages with the same number only differ where people do.
    private uint Hash(string what) => BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes($"{seed} {what}")));
    private int Pick(string what, int least, int most) => least + (int)(Hash(what) % (uint)(most - least + 1));

    internal IEnumerable<Step> Live(StoryGame game, string[] enabled)
    {
        bool Has(string module) => enabled.Contains(module);
        int ids = 0;
        string shop = all[0].Name;
        string Id(string what) => $"{what}-{++ids}";
        Step Now<T>(string op, T data) { var step = Step.Of(op, data); step.Data["tick"] = "@now"; return step; }

        foreach (var p in all) yield return Step.Of("bindActor", new ActorBinding("host-" + p.Name, p.Name, "person", Affiliations: ["village"], Tags: [p.Work + "er"], Capabilities: ["witness", "paidWork", "shopMeals"]));
        if (Has("economy")) foreach (string who in People) yield return Step.Of("openAccount", new OpeningBalance(who, "coin", who == shop ? 100_000 : 100));
        yield return Step.Of("defineNeed", new NeedRule("food", 3_000, 20, 2));
        yield return Step.Of("defineNeed", new NeedRule("rest", 3_000, 5));
        yield return Step.Of("defineNeed", new NeedRule("purse", 3_000, 1));
        foreach (string good in new[] { "bread", "fish", "soil", "water", "counter", "bed" }) yield return Step.Of("defineResource", new ResourceRule(good, 1_000_000));
        yield return Step.Of("defineAction", new ActionRule("nap", 1, "bed", 1, 9, [new("rest", 1_750)]));
        yield return Step.Of("defineAction", new ActionRule("farm", 1, "soil", 1, 8, [new("purse", 300), new("rest", -125)], RequiredTag: "farmer"));
        yield return Step.Of("defineAction", new ActionRule("fish", 1, "water", 1, 6, [new("purse", 250), new("rest", -100)], RequiredTag: "fisher"));
        yield return Step.Of("defineAction", new ActionRule("keep", 1, "counter", 1, 8, [new("purse", 250), new("rest", -100)], RequiredTag: "keeper"));
        yield return Eat("bread", 1, Usual);
        yield return Eat("fish", 1, Usual);
        var stock = new Dictionary<string, (int Revision, string Good)>(StringComparer.Ordinal) { ["shelf-bread"] = (1, "bread"), ["shelf-fish"] = (1, "fish"), ["soil"] = (1, "soil"), ["water"] = (1, "water") };
        yield return Step.Of("supplyTarget", new Supply("shelf-bread", "bread", all.Length, 1));
        yield return Step.Of("supplyTarget", new Supply("shelf-fish", "fish", all.Length / 2, 1));
        yield return Step.Of("supplyTarget", new Supply("soil", "soil", 1_000_000, 1));
        yield return Step.Of("supplyTarget", new Supply("water", "water", 1_000_000, 1));
        yield return Step.Of("supplyTarget", new Supply("counter", "counter", 1_000_000, 1));
        foreach (string home in homes) yield return Step.Of("supplyTarget", new Supply("bed-" + home, "bed", 1_000_000, 1));
        yield return Step.Of("setupAutonomy", new Habitat([new("field", ["square"], ["soil"]), .. homes.Select(h => new Site(h, ["square"], ["bed-" + h])), new("pond", ["square"], ["water"]),
            new("square", ["field", .. homes, "pond"], ["counter", "shelf-bread", "shelf-fish"])], Retention: 300));
        int map = 0;
        foreach (string place in new[] { "field", "pond" }.Concat(homes))
        {
            int far = Pick("way " + place, 1, 6);
            yield return Step.Of("reviseHabitat", new HabitatChange(++map, "connect", place, "square", far));
            yield return Step.Of("reviseHabitat", new HabitatChange(++map, "connect", "square", place, far));
        }
        foreach (var p in all)
        {
            foreach (string need in new[] { "food", "rest", "purse" }) yield return Step.Of("addNeed", new InitialNeed(p.Name, need, need == "purse" ? Pick($"purse {p.Name}", 1_500, 2_100) : 5 * Pick($"{need} {p.Name}", 250, 550)));
            yield return Step.Of("enrollActor", new Enrollment(p.Name, p.Home, 60) { Discretionary = new(true, Cooldown: 20, DwellTicks: 8) });
        }
        if (Has("social"))
        {
            foreach (string who in People) yield return Now("recordSocial", new SocialEvent(Id("talk"), 0, who, "talk", Value: "on"));
            yield return Step.Of("setRelationRules", new RelationRules(1) { Fade = 40, Together = new(10, 2, 60) });
            foreach (var p in all)
                foreach (var o in all.Where(o => o != p && (o.Home == p.Home || Pick($"knows {p.Name} {o.Name}", 0, 2) == 0)))
                    yield return Now("recordSocial", new SocialEvent(Id("bond"), 0, p.Name, "bond", o.Name) { Affinity = o.Home == p.Home ? 50 : Pick($"likes {p.Name} {o.Name}", -30, 60) });
        }
        if (Has("affect")) yield return Now("setMoodPolicy", new MoodPolicyRequest(0, RisePerWindow: 2, FallPerWindow: 4, SpeedWindowTicks: 10, NeedRules: [new("food", 0, 20, -30, "hungry"), new("food", 60, 100, 10, "fed"), new("rest", 0, 20, -15, "tired")]));
        if (Has("markets")) foreach (string good in new[] { "bread", "fish" }) yield return Now("configureMarket", new MarketConfigRequest(Id("market"), 0, "square", good, Usual, 4, 40, 1_000, MeanReversionBpsPerTick: 20));
        if (Has("cooperation")) foreach (var p in all) yield return Step.Of("setCooperation", new CooperationPolicy(p.Name, "purse", 1, Pick("leads " + p.Name, 0, 80), 30, 5, 10, 20, 2));
        if (Has("deliberation")) foreach (var p in all.Where(p => Pick("dreams " + p.Name, 0, 2) == 0)) yield return Step.Of("setAmbition", new Ambition(p.Name, "purse", 1, length));

        var price = new Dictionary<string, (int Version, long Price)>(StringComparer.Ordinal) { ["bread"] = (1, Usual), ["fish"] = (1, Usual) };
        var hungry = new HashSet<string>(StringComparer.Ordinal);
        for (int at = 5; at <= length; at += 5)
        {
            var events = new List<JsonNode?>();
            do
            {
                yield return Step.Of("advanceAutonomy", new { until = at, budget = 512, batch = "@batch" });
                if (game.Last?.Accepted == true) events.AddRange(game.Last.Result!["events"]!.AsArray());
            }
            while (game.Last?.Accepted == true && !(bool)game.Last.Result!["caughtUp"]!);
            // Who's done with their work brings it to the shelf. If there's trade, somebody has to sell it and somebody has to buy it.
            foreach (var e in events)
            {
                if ((string?)e!["kind"] != "completed" || (string?)e["step"]?["actionId"] is not ("farm" or "fish") || (string?)e["actorId"] is not { } who) continue;
                string good = (string?)e["step"]!["actionId"] == "farm" ? "bread" : "fish";
                int units = good == "bread" ? 3 : 2;
                bool sold = true;
                if (Has("commerce"))
                {
                    string lot = Id("lot");
                    yield return Now("trade", new Trade(lot, "stock", who, 0, Site: "square", Good: good, Units: units));
                    yield return Has("markets") ? Now("marketTrade", new MarketTradeRequest(Id("sale"), 0, shop, who, "square", good, lot, units, price[good].Price))
                        : Now("trade", new Trade(Id("sale"), "give", who, 0, lot, shop, Units: units));
                    sold = game.Last?.Worked == true;
                }
                if (sold) yield return Bring("shelf-" + good, units);
            }
            if (fails && at == length / 3) yield return Step.Of("reviseHabitat", new HabitatChange(++map, "detach", "field", "soil"));
            if (at % 25 == 0)
                foreach (string good in new[] { "bread", "fish" })
                {
                    // A shelf that the game can't look at isn't an empty one.
                    if (Has("markets") && StoryGame.Peek(() => game.Session.ReadBehavior(new(TargetId: "shelf-" + good)))?.Stock?.Units is { } left)
                    {
                        if (left < all.Length / 2 || left > all.Length * 3) yield return Now("recordMarketSignal", new MarketSignalRequest(Id("signal"), 0, "square", good, left < all.Length / 2 ? "shortage" : "surplus", all.Length));
                        long current = StoryGame.Peek(() => game.Session.MarketStatus(new("public", Site: "square", Good: good, AsOfTick: game.Now)))?.Quotes.SingleOrDefault()?.CurrentPrice ?? Usual;
                        if (current != price[good].Price)
                        {
                            yield return Eat(good, price[good].Version + 1, current);
                            if (game.Last?.Accepted == true) price[good] = (price[good].Version + 1, current);
                        }
                    }
                }
            if (Has("social") && at % 20 == 0 && StoryGame.Peek(() => game.Session.ReadBehavior(new(TargetId: "shelf-bread")))?.Stock?.Units is { } loaves)
                foreach (var p in all.Where(p => StoryGame.Peek(() => game.Session.ReadAutonomy(new(p.Name)))?.Actor is { Place: "square", Step: null }).Take(2))
                {
                    var see = Now("recordSocial", new SocialEvent(Id("see"), 0, p.Name, "see", Subject: "shelf-bread", Predicate: "stock", Value: loaves < 3 ? "low" : "full"));
                    see.Data["until"] = "@now+100";
                    yield return see;
                }
            var minds = all.Select(p => (p.Name, Mind: StoryGame.Peek(() => game.Session.ReadAutonomy(new(p.Name)))?.Actor)).Where(m => m.Mind != null).ToArray();
            if (Has("social") && at % 10 == 0)
                foreach (var here in minds.Where(m => m.Mind!.Step?.Destination is not { } to || to == m.Mind.Place).GroupBy(m => m.Mind!.Place).Where(g => g.Count() > 1))
                    yield return Now("recordTogether", new TogetherReport([.. here.Select(m => m.Name)]));
            foreach (var p in all)
            {
                int food = StoryGame.Peek(() => game.Session.ReadBehavior(new(p.Name)))?.Levels?.FirstOrDefault(l => l.NeedId == "food")?.Level ?? 3_000;
                if (food > 500) hungry.Remove(p.Name);
                else if (food == 0 && hungry.Add(p.Name) && Has("memory"))
                {
                    string seen = Id("hunger");
                    yield return Now("observe", new Observation(seen, 0, "There was nothing left to eat.", [p.Name], "square", "hunger"));
                    if (Has("affect")) yield return Now("recordAffect", new AffectEventRequest(Id("affect"), 0, p.Name, "hardship", seen));
                }
            }
            if (Has("affect") && at % 50 == 0) yield return Now("advanceMood", new { });
            // Once there's a quarrel. The one with the shop is let down, and with a few others they have nothing to do with that one for a while.
            if (at == length / 4)
            {
                var one = all[0]; var other = all.Skip(1).MinBy(p => Hash("with " + p.Name));
                if (Has("memory"))
                {
                    string seen = Id("quarrel");
                    yield return Now("observe", new Observation(seen, 0, "They didn't keep their word.", [one.Name], "square", "quarrel", other.Name));
                    if (Has("affect")) yield return Now("recordAffect", new AffectEventRequest(Id("affect"), 0, one.Name, "betrayal", seen, other.Name, Intensity: 3));
                }
                if (Has("coalitions"))
                {
                    yield return Now("formCoalition", new CoalitionFormRequest("friends-founded", 0, "friends", one.Name, "guild"));
                    foreach (var p in all.Where(p => p != one && p != other).OrderBy(p => Hash("joins " + p.Name)).Take(all.Length / 2)) yield return Now("pledgeCoalition", new CoalitionPledgeRequest(Id("pledge"), 0, "friends", p.Name, "join"));
                    var ban = Now("declareAction", new CoalitionActionRequest(Id("boycott"), 0, "friends", one.Name, "shun", "boycott", other.Name));
                    ban.Data["untilTick"] = $"@now+{length / 4}";
                    yield return ban;
                }
            }
        }

        Step Eat(string good, int version, long coins) => Step.Of("defineAction", new ActionRule("eat-" + good, version, good, 1, 3, [new("food", Meal), new("purse", -10 * (int)coins)]));
        Step Bring(string target, int units)
        {
            stock[target] = (stock[target].Revision + 1, stock[target].Good);
            return Step.Of("supplyTarget", new Supply(target, stock[target].Good, units, stock[target].Revision));
        }
    }
}
