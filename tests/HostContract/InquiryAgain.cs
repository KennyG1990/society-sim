#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: something has helped, but less often than not. Whoever can't remember everything they tried must not give it up for things they know nothing about.</summary>
internal static partial class InquiryContract
{
    private static void AgainScenes(string directory)
    {
        ItHelpsNowAndThen();
        OthersEatFirst();
        HowOftenTheyGoBack(directory);
        NotForAnotherProblem(directory);
        TheBestOfWhatHelped(directory);
        KnownToFail(directory);
        SleepComesFirst(directory);
        LookingIsNotDoing(directory);
    }

    private static (ActionRule[] Useless, Site Room) Clutter(int count)
    {
        ActionRule[] useless = [.. Enumerable.Range(0, count).Select(i => new ActionRule($"work{i}", 1, $"stuff{i}", 1, 1, [new("rest", -1)]))];
        return (useless, new("room", [], ["shelf", "bed", "crates", .. useless.Select(a => a.ResourceId + "-place")]));
    }

    private static Life Among(int count, int max, string name, int people = 1)
    {
        var (useless, room) = Clutter(count);
        return new(new(1, max, 4), [room], [new("food", 100, 1), new("rest", 100, 1)], [Supper, Night, Haul, .. useless],
            [("shelf", "meal", 0), ("crates", "crate", 1_000_000), ("bed", "bed", 1_000_000), .. useless.Select(a => (a.ResourceId + "-place", a.ResourceId, 1_000_000))], name, people: people);
    }

    // One room with 20 or 40 useless things. A crate only fills the shelf now and then.
    private static void ItHelpsNowAndThen()
    {
        foreach (var (chance, max, count) in new[] { (60, 8, 20), (40, 8, 20), (40, 32, 40) })
            foreach (string name in new[] { "ann", "bob", "cat" })
            {
                var luck = new Random(name[0]);
                using var life = Among(count, max, name);
                life.After = (l, did) => { if (did == "carry" && luck.Next(100) < chance) l.Give("shelf", 5); };
                life.Hungry(5_000);
                double hungry = life.Hungry(12_000);
                Require(hungry < 10, $"It helps {chance} times out of 100, and there's room for {max} findings: {name} must not go hungry for {hungry:0}% of the time: {string.Join(" ", life.Done)}.");
            }
    }

    // Four people share a shelf. A crate brings two meals, and often somebody else has eaten them by the time they look.
    private static void OthersEatFirst()
    {
        var hungry = Enumerable.Range(1, 5).AsParallel().AsOrdered().Select(world =>
        {
            using var life = Among(24, 8, $"w{world}p", people: 4);
            life.After = (l, did) => { if (did == "carry") l.Give("shelf", 2); };
            life.Hungry(4_000);
            return life.Hungry(10_000);
        }).ToArray();
        Require(hungry.Average() < 10, $"They must not go hungry this often: {string.Join(", ", hungry.Select(h => $"{h:0}%"))}.");
    }

    // Carrying helped 4 times out of 9, so something they never tried would be worth more. If they know that they never tried it, they do.
    // If they may only have forgotten it, they carry again half of the time. What helps more often than not always comes first, and what doesn't help any more never does.
    private static void HowOftenTheyGoBack(string directory)
    {
        foreach (var (what, max, helped, failed, least, most) in new[]
        {
            ("no room left", 1, 4, 5, 40, 60), ("still room", 2, 4, 5, 0, 0), ("it mostly helps", 1, 5, 4, 100, 100), ("it never helped", 1, 0, 9, 0, 0)
        })
        {
            int again = 0, tries = 200;
            for (int i = 0; i < tries; i++)
            {
                using var s = new Scene(directory, [At("room", [], ["shelf", "crates", "heap"])], [Eat with { ResourceId = $"meal{i}" }, Carry, new("dig", 1, "sand", 1, 1, [new("rest", -1)])],
                    [("shelf", $"meal{i}", 0), Crates, ("heap", "sand", 50)], rule: new(1, max, 12));
                s.Knowing(Has("remedies", Helped("carry", $"short:meal{i}", helped, failed)), x => { if (x.Run().Events[0].Step!.ActionId == "carry") again++; });
            }
            Require(100 * again / tries >= least && 100 * again / tries <= most, $"{what}: they carried {again} times out of {tries}.");
        }
    }

    // They know what helps against the cold, but a guess about the empty shelf is worth more. That they know one thing is no reason to do it instead of the other.
    private static void NotForAnotherProblem(string directory)
    {
        for (int i = 0; i < 40; i++)
        {
            using var s = new Scene(directory, [At("room", [], ["shelf", "hearth", "logs", "heap"])],
                [Eat with { ResourceId = $"meal{i}" }, new("warm", 1, "fire", 1, 1, [new("rest", 20)]), new("chop", 1, "log", 1, 3, [new("food", -1)]), new("dig", 1, "sand", 1, 3, [new("rest", -1)])],
                [("shelf", $"meal{i}", 0), ("hearth", "fire", 0), ("logs", "log", 50), ("heap", "sand", 50)], rest: 60, rule: new(1, 1, 12));
            s.Knowing(Has("remedies", Helped("chop", "short:fire", 8, 0)), x => Require(x.Run().Ann.Choice is { Reason: "trial" }, $"They must do something about the shelf, not {x.Ann.Choice}."));
        }
    }

    // Two things have helped now and then. If they go back to what they know, it's the one that's worth more. If it's a tie, it's sometimes the one and sometimes the other.
    private static void TheBestOfWhatHelped(string directory)
    {
        foreach (var (carry, fetch) in new[] { ((4, 5), (3, 6)), ((3, 6), (4, 5)), ((1, 6), (2, 6)), ((4, 5), (4, 5)) })
        {
            int carried = 0, fetched = 0;
            for (int i = 0; i < 100; i++)
            {
                using var s = new Scene(directory, [At("room", [], ["shelf", $"crates{i}", $"sacks{i}", "heap"])],
                    [Eat with { ResourceId = $"meal{i}" }, Carry, new("fetch", 1, "sack", 1, Carry.Duration, Carry.Effects), new("dig", 1, "sand", 1, 1, [new("rest", -1)])],
                    [("shelf", $"meal{i}", 0), ($"crates{i}", "crate", 50), ($"sacks{i}", "sack", 50), ("heap", "sand", 50)], rule: new(1, 2, 12));
                s.Knowing(Has("remedies", Helped("carry", $"short:meal{i}", carry.Item1, carry.Item2), Helped("fetch", $"short:meal{i}", fetch.Item1, fetch.Item2)), x =>
                {
                    string? did = x.Run().Events[0].Step!.ActionId;
                    if (did == "carry") carried++;
                    if (did == "fetch") fetched++;
                });
            }
            string what = $"carry helped {carry}, fetch helped {fetch}: they carried {carried} times out of 100 and fetched {fetched} times";
            Require(carried + fetched is > 35 and < 65, $"Half of the time they do what has helped: {what}.");
            Require(carry == fetch ? Math.Min(carried, fetched) > 10 : (carry.Item1 > fetch.Item1 ? fetched : carried) == 0, $"They do the better one: {what}.");
        }
    }

    // They tried to fetch once, and it didn't help. Carrying helped once and failed nine times. Neither is new to them, so there's nothing to guess about, and they fetch.
    private static void KnownToFail(string directory)
    {
        for (int i = 0; i < 40; i++)
        {
            using var s = new Scene(directory, [At("room", [], ["shelf", "crates", "sacks"])], [Eat with { ResourceId = $"meal{i}" }, Carry, new("fetch", 1, "sack", 1, Carry.Duration, Carry.Effects)],
                [("shelf", $"meal{i}", 0), Crates, ("sacks", "sack", 50)], rule: new(1, 2, 12));
            s.Knowing(Has("remedies", Helped("carry", $"short:meal{i}", 1, 9), Helped("fetch", $"short:meal{i}", 0, 1)),
                x => Require(x.Run().Events[0].Step!.ActionId == "fetch", $"They must fetch, not {x.Ann.Choice}."));
        }
    }

    // Sleeping is worth more than what has helped now and then, but less than something they know nothing about. So they never go back to the first.
    private static void SleepComesFirst(string directory)
    {
        int between = 0;
        foreach (int rest in new[] { 40, 50, 60, 70, 80 })
        {
            string First(int i, bool digs)
            {
                using var s = new Scene(directory, [At("room", [], digs ? ["shelf", "crates", "bed", "heap"] : ["shelf", "crates", "bed"])],
                    [Eat with { ResourceId = $"meal{i}" }, Carry, new("sleep", 1, "bed", 1, 1, [new("rest", 20)]), new("dig", 1, "sand", 1, 1, [new("rest", -1)])],
                    [("shelf", $"meal{i}", 0), Crates, ("bed", "bed", 50), ("heap", "sand", 50)], rest: rest, rule: new(1, 2, 12));
                string did = "";
                // They know that sleeping does nothing about the shelf.
                s.Knowing(Has("remedies", Helped("carry", $"short:meal{i}", 1, 9), Helped("sleep", $"short:meal{i}", 0, 9)), x => did = x.Run().Events[0].Step!.ActionId!);
                return did;
            }
            if (First(0, digs: false) != "sleep") continue;
            string[] all = [.. Enumerable.Range(0, 30).Select(i => First(i, digs: true))];
            Require(!all.Contains("carry"), $"Rest {rest}: sleeping is worth more than carrying: {string.Join(" ", all)}.");
            if (all.Contains("dig")) between++;
        }
        Require(between > 0, "Setup: once at least, digging has to be worth more than sleeping, and sleeping more than carrying.");
    }

    // They have done something about the shelf in the hall and could go and see whether it helped. But that's far away, and there's an empty shelf here, too. Looking isn't one of the things that helped before.
    private static void LookingIsNotDoing(string directory)
    {
        string[] road = ["room", .. Enumerable.Range(1, 11).Select(n => $"way{n}"), "hall"];
        Site[] places = [.. road.Select((p, n) => At(p, [.. new[] { n - 1, n + 1 }.Where(m => m >= 0 && m < road.Length).Select(m => road[m]).Order(StringComparer.Ordinal)], []))];
        for (int i = 0; i < 40; i++)
        {
            using var s = new Scene(directory, [places[0] with { Targets = ["shelf", "heap"] }, .. places[1..^1], places[^1] with { Targets = ["rack"] }],
                [Eat with { ResourceId = $"meal{i}" }, new("dig", 1, "sand", 1, 1, [new("rest", -1)])], [("shelf", $"meal{i}", 0), ("rack", $"meal{i}", 0), ("heap", "sand", 50)], rest: 100, rule: new(1, 1, 12), start: 4);
            s.Knowing(book =>
            {
                Has("remedies", Helped("dig", "short:sand", 8, 0))(book);
                book["questions"] = new JsonArray(new JsonObject
                {
                    ["condition"] = $"short:meal{i}", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 1, ["since"] = 1, ["siteId"] = "hall",
                    ["trial"] = new JsonObject { ["actionId"] = "dig", ["targetId"] = "heap", ["expectedBps"] = 5_001, ["chosenAt"] = 1, ["elsewhere"] = true, ["doneAt"] = 3, ["seenAt"] = 1 }
                });
            }, x => Require(x.Run().Events[0].Step!.ActionId == "dig", $"They must do something about the shelf here, not {x.Ann.Choice}."),
            SawAt(1, [.. places[1..^1], places[^1] with { Targets = [$"rack:meal{i}:0"] }]));
        }
    }
}
