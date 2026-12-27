#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What the places around a group offer decides what it works toward next (#470).</summary>
internal static partial class CapabilityLaddersContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(string expected, Action act)
    {
        string answer = "accepted";
        try { act(); }
        catch (ArgumentException ex) { answer = ex.Message; }
        Require(answer.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}', got '{answer}'.");
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value);
    private static Dictionary<string, int> Of(params (string Id, int Value)[] values) => values.ToDictionary(v => v.Id, v => v.Value);

    internal static void Check(string directory)
    {
        CheckTwoGroups(directory);
        CheckRunsOut(directory);
        CheckUnseen(directory);
        CheckTwoWays(directory);
        CheckRumors(directory);
        CheckDoubts(directory);
        CheckOnTheWay(directory);
        CheckTwoLooks(directory);
        foreach (bool borders in new[] { false, true }) CheckSameTick(directory, borders);
        CheckBestBlocked(directory);
        CheckAmounts(directory);
        CheckLeaving(directory);
        CheckLoops(directory);
        CheckChains(directory);
        CheckMemory(directory);
        CheckNewest(directory);
        CheckNearest(directory);
        CheckAccess(directory);
        CheckBorders(directory);
        int[] kinds = new int[4];
        for (int seed = 1; seed <= 6; seed++) CheckRandomBorders(directory, seed, kinds);
        Require(kinds[..3].All(k => k >= 30) && kinds[3] >= 5, $"Setup: {kinds[0]} closed, {kinds[1]} longer, {kinds[2]} sent and {kinds[3]} not.");
        CheckLooksAtBorders(directory);
        CheckStuck(directory);
        foreach (bool visitor in new[] { false, true }) CheckGonePlaces(directory, visitor);
        CheckTravellers(directory);
        CheckAdvice(directory);
        CheckWorth(directory);
        CheckConditions(directory);
        CheckAnts(directory);
        CheckCompany(directory);
        CheckRefusals(directory);
        foreach (string? encoding in new[] { null, "br1", "br2" }) CheckSaves(directory, encoding);
        CheckFewModules(directory);
        CheckUnused(directory);
        Console.WriteLine("PASS: CapabilityLadders (#470)");
    }

    /// <summary>A camp with places around it. People stay where they are, unless the host sends them somewhere.</summary>
    private sealed class Land : IDisposable
    {
        private readonly HostManifest manifest;
        internal readonly string Slot;
        internal EngineSession Game;
        internal long Now;
        internal int Map, Policies;
        private int events;

        internal Land(string directory, string name, (string Site, int Ticks)[] places, string[] capabilities, string? encoding = null, int retention = 100_000, int decay = 0, bool sim = false)
        {
            manifest = new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", "queues", "skills", "regions", "network"])
            {
                CheckpointEncoding = encoding,
                Compaction = encoding == "br2" ? new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = 1 } : null
            };
            Slot = Path.Combine(directory, $"ladder-{name}-{encoding ?? "plain"}.sim");
            Game = EngineSession.Connect(manifest, Slot);
            Game.DefineNeed(new("food", 100, decay));
            Game.DefineNeed(new("warmth", 200, 0));
            Game.DefineResource(new("bread", 100));
            Game.DefineAction(new("look", 1, "bread", 1, 1, [new("food", 1)]));
            Game.SetupAutonomy(new([new("camp", [], []), .. places.Select(p => new Site(p.Site, ["camp"], []))], Execution: sim ? "sim" : "host", Retention: retention));
            foreach (var (site, ticks) in places) Require(Game.ReviseHabitat(new(++Map, "connect", "camp", site, ticks)), "Setup");
            foreach (string id in capabilities) Game.DefineCapability(new($"cap-{id}", 0, id));
        }

        internal void Join(string who, string home = "camp", string group = "north", int food = 100, int warmth = 200, int wake = 1)
        {
            Game.BindActor(new(who, who, "worker", Affiliations: group.Split('+'), Capabilities: ["witness"]));
            Game.AddNeed(new(who, "food", food));
            Game.AddNeed(new(who, "warmth", warmth));
            Game.EnrollActor(new(who, home, wake));
        }

        internal void Put(string site, string kind, int amount) => Require(Game.ReviseHabitat(new(++Map, "measure", site, kind) { Value = amount }), "Setup");

        internal void Advance(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++) Game.AdvanceAutonomy(new(++Now, 512, Game.ReadAutonomy(new()).Batch + 1));
        }

        internal void Reach(string capability, string group = "north") =>
            Game.SetCapabilityGrant(new($"grant{++events}", Now, $"g-{group}-{capability}", "affiliation", group, capability));

        /// <summary>Records what somebody reports, and returns the ID of the report.</summary>
        internal string Hear(string who, string site, string kind, string amount, int confidence)
        {
            string id = $"news{++events}";
            Game.RecordSocial(new(id, Now, who, "see", Subject: site, Predicate: kind, Value: amount, Confidence: confidence));
            return id;
        }

        internal void Tell(string from, string to, string report) => Game.RecordSocial(new($"news{++events}", Now, from, "tell", Other: to, Reference: report));

        internal CapabilityPlan Plan(string group = "north", string from = "camp", int sure = 50, string? current = null, int? stay = null) =>
            Game.PlanCapabilities(new(group, from, sure) { Current = current, Stay = stay });

        internal LadderStep Step(string capability, string group = "north") => Plan(group).Steps.Single(s => s.CapabilityId == capability);

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, Slot);
        }

        internal void Edited(string reason, Action<JsonObject> edit) => SaveEdits.Refuse(manifest, Slot, reason, edit);

        public void Dispose() => Game.Dispose();
    }

    /// <summary>The same ladder leads two groups along different ways, and both get to the top.</summary>
    private static void CheckTwoGroups(string directory)
    {
        using var land = new Land(directory, "two", [("hills", 2), ("shore", 3)], ["shelter", "smelting", "sailing", "wealth"]);
        land.Put("hills", "ore", 40);
        land.Put("shore", "reed", 40);
        var game = land.Game;
        game.DefineLadder(new("shelter", 1) { Use = 50, Ways = [new("huts")] });
        game.DefineLadder(new("smelting", 1) { Use = 30, Ways = [new("furnace") { Supplies = [new("ore", 20)], Capabilities = ["shelter"] }] });
        game.DefineLadder(new("sailing", 1) { Use = 30, Ways = [new("rafts") { Supplies = [new("reed", 20)], Capabilities = ["shelter"] }] });
        game.DefineLadder(new("wealth", 1) { Use = 90, Ways = [new("mines") { Capabilities = ["smelting"] }, new("ports") { Capabilities = ["sailing"] }] });
        land.Join("ada", "hills", "hill folk");
        land.Join("bob", "shore", "shore folk");
        foreach (string who in new[] { "hill folk", "shore folk" }) land.Join($"{who} chief", "camp", who);
        land.Advance();
        string Walk(string group)
        {
            var taken = new List<string>();
            while (land.Plan(group) is { Choice: { } next, WayId: { } way } && taken.Count < 9)
            {
                taken.Add($"{next} by {way}");
                land.Reach(next, group);
            }
            return string.Join(", ", taken);
        }
        string hill = Walk("hill folk"), shore = Walk("shore folk");
        Require(hill == "shelter by huts, smelting by furnace, wealth by mines", $"The hill folk took {hill}.");
        Require(shore == "shelter by huts, sailing by rafts, wealth by ports", $"The shore folk took {shore}.");
        Require(land.Plan("hill folk").Reached.SequenceEqual(["shelter", "smelting", "wealth"]) && land.Step("sailing", "hill folk") is { State: "blocked", Missing: [{ Kind: "supply", Id: "reed", Have: 0, Need: 20 }] },
            "The hill folk will never sail without reed.");
    }

    /// <summary>When a supply runs out, the plan changes as soon as somebody sees it, and what's reached stays.</summary>
    private static void CheckRunsOut(string directory)
    {
        using var land = new Land(directory, "out", [("hills", 2)], ["tools", "armor", "weaving"]);
        land.Put("hills", "ore", 60);
        land.Put("camp", "wool", 10);
        var game = land.Game;
        game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        game.DefineLadder(new("armor", 1) { Use = 80, Ways = [new("forge") { Supplies = [new("ore", 50)] }] });
        game.DefineLadder(new("weaving", 1) { Use = 20, Ways = [new("loom") { Supplies = [new("wool", 5)] }] });
        land.Join("ada");
        land.Join("bob");
        land.Advance();
        land.Hear("ada", "hills", "ore", "60", 100);
        Require(land.Plan() is { Choice: "tools" }, "Tools first.");
        land.Reach("tools");
        Require(land.Plan() is { Choice: "armor" }, "Then armor.");
        land.Put("hills", "ore", 5);
        Require(land.Plan() is { Choice: "armor" }, "Nobody has seen yet that the ore is gone.");
        land.Join("eve", "hills");
        land.Advance();
        var plan = land.Plan();
        Require(plan is { Choice: "weaving" } && plan.Reached.SequenceEqual(["tools"]) && land.Step("armor") is { State: "blocked", Missing: [{ Have: 5, Need: 50 }] }, $"After the ore ran out: {Text(plan)}.");
        // It grows back, right in front of Eve.
        land.Put("hills", "ore", 50);
        Require(land.Plan() is { Choice: "armor" }, "Eve sees that the ore is back.");
    }

    /// <summary>Nobody plans for what no member has seen or heard of.</summary>
    private static void CheckUnseen(string directory)
    {
        using var land = new Land(directory, "unseen", [("hills", 2)], ["tools"]);
        land.Put("hills", "ore", 60);
        land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        land.Join("ada");
        land.Join("stranger", "hills", "south");
        land.Advance();
        Require(land.Plan() is { Choice: null, WayId: null, Score: null, Reasons.Length: 0 } && land.Step("tools") is { State: "blocked", Missing: [{ Have: 0 }] }, "Somebody planned for ore that nobody of the group has seen.");
        Require(land.Plan("south", "hills") is { Choice: "tools" }, "The others know it.");
        Require(land.Plan("nobody") is { Choice: null, Steps.Length: 1 }, "A group without members knows nothing.");
    }

    /// <summary>With two ways, the one that the place allows leads there, and the cheaper one if both do.</summary>
    private static void CheckTwoWays(string directory)
    {
        using var land = new Land(directory, "ways", [("hills", 2), ("pit", 1)], ["pots"]);
        land.Game.DefineLadder(new("pots", 1) { Use = 90, Ways = [new("carved") { Supplies = [new("stone", 10)], Effort = 5 }, new("fired") { Supplies = [new("clay", 10)], Effort = 9 }] });
        land.Put("pit", "clay", 10);
        land.Join("ada", "pit");
        land.Join("bob");
        land.Advance();
        Require(land.Plan() is { Choice: "pots", WayId: "fired", Score: 81 }, "Only clay is there.");
        land.Put("hills", "stone", 10);
        land.Join("cid", "hills");
        land.Advance();
        Require(land.Plan() is { Choice: "pots", WayId: "carved", Score: 85 }, "Carving is cheaper.");
    }

    /// <summary>Nobody builds on an uncertain rumor. Somebody goes and looks, and the plan follows what they find.</summary>
    private static void CheckRumors(string directory)
    {
        foreach (bool there in new[] { true, false })
        {
            using var land = new Land(directory, $"rumor-{there}", [("hills", 2), ("moor", 1)], ["tools"]);
            if (there) land.Put("hills", "ore", 30);
            land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 20)] }] });
            land.Join("ada");
            land.Join("bob", "moor");
            land.Advance();
            Require(land.Step("tools").Advice is { Kind: "look", SiteId: "hills", ActorId: "ada" }, "Without any news, they look at the place that nobody has seen.");
            land.Hear("ada", "hills", "ore", "a lot", 90);
            Require(land.Plan().Choice == null, "News without a number says nothing about the amount.");
            land.Hear("bob", "hills", "ore", "25", 40);
            Require(land.Plan() is { Choice: null } && land.Step("tools") is { State: "blocked", Missing: [{ Have: 0, Need: 20 }], Advice: { Kind: "look", SiteId: "hills", ActorId: "ada" } }, $"An uncertain rumor: {Text(land.Step("tools"))}.");
            Require(land.Plan(sure: 40) is { Choice: "tools" }, "A bold group builds on it.");
            land.Join("eve", "hills");
            land.Advance();
            Require(land.Plan().Choice == (there ? "tools" : null) && land.Plan(sure: 1).Choice == (there ? "tools" : null), "They see how it really is.");
            // While she's there, nobody can tell them otherwise.
            land.Advance();
            land.Hear("bob", "hills", "ore", there ? "3" : "70", 80);
            Require(land.Plan().Choice == (there ? "tools" : null), "News counts more than what Eve sees.");
            land.Game.RetireActor(new("land", "end", "eve", 1, 0, land.Now, "gone"));
            Require(land.Plan().Choice == (there ? null : "tools"), "Newer news doesn't count.");
        }
        // Nobody can fetch anything from a place that nobody knows a way to.
        using var far = new Land(directory, "far", [("hills", 2)], ["tools"]);
        far.Game.ReviseHabitat(new(++far.Map, "add", "moon"));
        far.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 20)] }] });
        far.Join("ada");
        far.Join("bob", "hills");
        far.Advance();
        far.Hear("ada", "moon", "ore", "99", 100);
        Require(far.Step("tools") is { State: "blocked", Advice.Kind: "without" }, $"The moon is out of reach: {Text(far.Step("tools"))}.");
    }

    /// <summary>An uncertain rumor takes nothing away from what they're sure of. If it speaks of more, it's worth a look.</summary>
    private static void CheckDoubts(string directory)
    {
        using var land = new Land(directory, "doubts", [("moor", 4), ("hills", 2)], ["sailing", "pots"]);
        var game = land.Game;
        game.DefineLadder(new("sailing", 1) { Use = 80, Ways = [new("rafts") { Supplies = [new("reed", 10)] }] });
        land.Join("ada");
        land.Join("bob");
        land.Advance();
        void Expect(long have, string? advice, string why)
        {
            var step = land.Step("sailing");
            string? given = step.Advice is { } a ? $"{a.Kind} {a.ActorId} {a.SiteId}".Trim() : null;
            Require((step.Missing.SingleOrDefault()?.Have ?? 10, given) == (have, advice), $"{why}: {Text(step)}.");
        }
        land.Hear("ada", "moor", "reed", "30", 100);
        Expect(10, null, "Ada is sure");
        foreach (string amount in new[] { "0", "3", "30" })
        {
            land.Advance();
            land.Hear("bob", "moor", "reed", amount, 1);
            Expect(10, null, $"Bob isn't sure about {amount}");
        }
        land.Advance();
        land.Hear("ada", "moor", "reed", "4", 100);
        Expect(4, "look ada hills", "Ada is sure again, and what Bob said is older");
        land.Advance();
        land.Hear("bob", "moor", "reed", "4", 20);
        Expect(4, "look ada hills", "Bob doesn't speak of more");
        land.Hear("bob", "moor", "reed", "5", 20);
        Expect(4, "look ada moor", "Bob speaks of more, so it's worth a look");
        land.Hear("ada", "moor", "reed", "6", 90);
        Expect(6, "look ada hills", "Ada is as new and sure");
        land.Hear("bob", "moor", "reed", "9", 30);
        Expect(6, "look ada hills", "Bob speaks of more, but it isn't newer");
        // They count on everything from 50 on.
        land.Advance();
        land.Hear("bob", "moor", "reed", "2", 50);
        Expect(2, "look ada hills", "Bob is just sure enough");
        land.Advance();
        land.Hear("ada", "moor", "reed", "8", 50);
        Expect(8, "look ada hills", "Ada is as sure, and newer");
        land.Join("cid");
        land.Advance();
        land.Hear("bob", "moor", "reed", "20", 40);
        Expect(8, "look ada moor", "Bob speaks of more again");
        land.Advance();
        land.Hear("cid", "moor", "reed", "0", 1);
        Expect(8, "look ada moor", "Cid isn't sure, so what Bob said is still worth a look");
        land.Advance();
        land.Hear("ada", "moor", "reed", "9", 90);
        Expect(9, "look ada hills", "Ada is sure, and newer than both");
        land.Advance();
        land.Hear("bob", "moor", "reed", "1", 40);
        land.Hear("cid", "moor", "reed", "30", 10);
        Expect(9, "look ada moor", "Now it's Cid who speaks of more");

        // Everybody believes one amount: what they last reported themselves, or else what they trust most.
        foreach (var (first, then, have, advice) in new[] {
            (("ada", "60", 30), ("ada", "0", 20), 0, "look ada hills"), (("dan", "60", 60), ("eve", "0", 80), 0, "look ada hills"), (("dan", "60", 80), ("eve", "0", 60), 0, "look ada moor"),
            (("ada", "60", 100), ("ada", "0", 1), 0, "look ada hills"), (("ada", "60", 100), ("eve", "0", 100), 60, "") })
        {
            using var one = new Land(directory, $"one-{first}-{then}", [("moor", 4), ("hills", 2)], ["sailing"]);
            one.Game.DefineLadder(new("sailing", 1) { Use = 80, Ways = [new("rafts") { Supplies = [new("reed", 10)] }] });
            one.Join("ada");
            foreach (string who in new[] { "dan", "eve" }) one.Join(who, group: "south");
            foreach (var (who, amount, certain) in new[] { first, then })
            {
                one.Advance();
                string report = one.Hear(who, "moor", "reed", amount, certain);
                if (who != "ada") one.Tell(who, "ada", report);
            }
            var step = one.Step("sailing");
            Require(have >= 10 ? step.State == "now" : step.Missing is [{ Have: var h }] && h == have && $"{step.Advice!.Kind} {step.Advice.ActorId} {step.Advice.SiteId}" == advice, $"{first}, then {then}: {Text(step)}.");
        }

        // News from the very first tick counts for a place that nobody has seen.
        using var early = new Land(directory, "early", [("moor", 4)], ["sailing"]);
        early.Game.DefineLadder(new("sailing", 1) { Use = 80, Ways = [new("rafts") { Supplies = [new("reed", 10)] }] });
        early.Join("ada");
        early.Hear("ada", "moor", "reed", "30", 100);
        Require(early.Plan().Choice == "sailing", $"The first news doesn't count: {Text(early.Plan())}.");

        // Roy remembers the clay in the camp, but is on an island now. Ada can get to the camp.
        using var past = new Land(directory, "past", [("hills", 50)], ["pots"], sim: true);
        Require(past.Game.ReviseHabitat(new(++past.Map, "add", "island")) && past.Game.ReviseHabitat(new(++past.Map, "connect", "camp", "island")), "Setup");
        past.Put("camp", "clay", 20);
        past.Game.DefineLadder(new("pots", 1) { Use = 90, Ways = [new("fired") { Supplies = [new("clay", 10)] }] });
        past.Join("ada", "hills");
        past.Join("roy", food: 10, wake: 80);
        for (int i = 0; i < 9 && past.Game.KnownSite(new("roy", "island")).State != "here"; i++) past.Advance();
        Require(past.Plan().Choice == "pots", $"Setup. Roy remembers the clay: {Text(past.Plan())}.");
        past.Hear("ada", "camp", "clay", "0", 20);
        Require(past.Plan().Choice == "pots", $"A rumor doesn't count more than what Roy saw: {Text(past.Plan())}.");
        past.Game.DefineLadder(new("pots", 2) { Use = 90, Ways = [new("fired") { Supplies = [new("clay", 50)] }] });
        Require(past.Step("pots") is { Missing: [{ Have: 20 }], Advice.Kind: "without" }, $"They know the camp has too little: {Text(past.Step("pots"))}.");
        past.Hear("ada", "camp", "clay", "60", 20);
        Require(past.Step("pots") is { Missing: [{ Have: 20 }], Advice: { Kind: "look", ActorId: "ada", SiteId: "camp" } }, $"There may be more by now: {Text(past.Step("pots"))}.");
        past.Hear("ada", "camp", "clay", "15", 90);
        Require(past.Step("pots") is { Missing: [{ Have: 15 }] }, $"Sure news counts more than an older visit: {Text(past.Step("pots"))}.");
    }

    /// <summary>Somebody who has set off knows the place they left as it was. Of two rumors about places that are as far away, the lower ID comes first.</summary>
    private static void CheckOnTheWay(string directory)
    {
        using var road = new Land(directory, "road", [("hills", 50)], ["pots"], sim: true);
        road.Put("camp", "clay", 20);
        road.Game.DefineLadder(new("pots", 1) { Use = 90, Ways = [new("fired") { Supplies = [new("clay", 10)] }] });
        road.Join("ada", food: 10, wake: 80);
        for (int i = 0; i < 9 && road.Game.ReadAutonomy(new("ada")).Actor!.Step == null; i++) road.Advance();
        Require(road.Game.ReadAutonomy(new("ada")).Actor is { Place: "camp", Step.Destination: "hills" } && road.Plan().Choice == "pots", "Setup: Ada is on her way.");
        road.Put("camp", "clay", 0);
        road.Advance(20);
        Require(road.Plan().Choice == "pots", $"Nobody told her that the clay is gone: {Text(road.Plan())}.");
        road.Join("bob");
        Require(road.Plan().Choice == null, $"Bob is there and sees it: {Text(road.Plan())}.");

        foreach (string[] order in new[] { new[] { "fen", "moor" }, ["moor", "fen"] })
        {
            using var two = new Land(directory, $"two-{order[0]}", [(order[0], 3), (order[1], 3), ("bog", 9)], ["tools"]);
            two.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 20)] }] });
            two.Join("ada");
            two.Advance();
            foreach (string site in new[] { "bog", order[0], order[1] }) two.Hear("ada", site, "ore", "30", 20);
            Require(two.Step("tools").Advice is { Kind: "look", SiteId: "fen" }, $"The lower ID of two that are as far: {Text(two.Step("tools"))}.");
        }
    }

    /// <summary>Two members whom borders treat differently have seen the same place. The newer look counts, also for ways that are gone.</summary>
    private static void CheckTwoLooks(string directory)
    {
        using var land = new Land(directory, "looks", [("hills", 50)], ["pots", "tools"], sim: true);
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "island")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "island")), "Setup");
        land.Put("camp", "clay", 20);
        land.Put("hills", "ore", 20);
        land.Game.DefineLadder(new("pots", 1) { Use = 90, Ways = [new("fired") { Supplies = [new("clay", 10)] }] });
        land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        land.Game.DefineRegion(new("def-else", 0, "elsewhere", AllowedAffiliations: ["guild"]));
        land.Join("meg", "hills");
        land.Join("roy", group: "north+guild", food: 10, wake: 80);
        for (int i = 0; i < 9 && land.Game.KnownSite(new("roy", "island")).State != "here"; i++) land.Advance();
        land.Put("camp", "clay", 0);
        Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "hills")), "Setup");
        land.Advance();
        Require(land.Plan().Steps.All(s => s.State == "now"), $"Setup. All they know about the camp is what Roy remembers: {Text(land.Plan())}.");
        land.Join("bob");
        land.Advance();
        Require(land.Step("pots").Missing is [{ Have: 0 }], $"Bob sees that the clay is gone: {Text(land.Step("pots"))}.");
        Require(land.Step("tools").Missing is [{ Have: 0 }], $"Bob sees that the way to the hills is gone: {Text(land.Step("tools"))}.");
    }

    /// <summary>Somebody sets off in the tick in which the place changes. Whoever is still there knows better, whatever they're called.</summary>
    private static void CheckSameTick(string directory, bool borders)
    {
        Land Camp(string name, int clay)
        {
            var land = new Land(directory, $"same-{name}-{clay}-{borders}", [("hills", 1), ("moor", 9)], ["pots"], sim: true);
            land.Put("camp", "clay", clay);
            land.Game.DefineLadder(new("pots", 1) { Use = 90, Ways = [new("fired") { Supplies = [new("clay", 10)] }] });
            // With that, borders could treat the guild differently.
            if (borders) land.Game.DefineRegion(new("def-else", 0, "elsewhere", AllowedAffiliations: ["guild"]));
            return land;
        }
        foreach (string walker in new[] { "ada", "zed" })
        {
            foreach (var (first, then) in new[] { (20, 0), (0, 20) })
            {
                using var land = Camp(walker, first);
                land.Join("bob");
                land.Join(walker, "hills", "north+guild", food: 10, wake: 80);
                land.Advance();
                Require(land.Game.ReadAutonomy(new(walker)).Actor is { Place: "camp", Step.Destination: "moor" } a && a.Sightings.Single(s => s.SiteId == "camp").Tick == land.Now, $"Setup: {walker} came by and went on in one tick.");
                land.Put("camp", "clay", then);
                string? expected = then == 20 ? "pots" : null;
                Require(land.Plan().Choice == expected, $"Bob sees {then}, and {walker} left with {first}: {Text(land.Plan())}.");
                land.Reopen();
                Require(land.Plan().Choice == expected, $"After reopening, Bob sees {then}: {Text(land.Plan())}.");
            }
            // Cat came by in the same tick, after the change. Nobody knows who was first, so the lower ID counts, whoever else is in the guild.
            using var two = Camp($"{walker}-cat", 20);
            two.Join("abe", "moor", "north+guild");
            two.Join(walker, "hills", "north+guild", food: 10, wake: 80);
            two.Advance();
            two.Put("camp", "clay", 0);
            // Nobody gets out of the cove, so that's where Cat's way ends.
            Require(two.Game.ReviseHabitat(new(++two.Map, "add", "cove")) && two.Game.ReviseHabitat(new(++two.Map, "connect", "camp", "cove")), "Setup");
            two.Join("cat", food: 10, wake: 80);
            two.Game.AdvanceAutonomy(new(two.Now, 512, two.Game.ReadAutonomy(new()).Batch + 1));
            foreach (string who in new[] { walker, "cat" })
                Require(two.Game.ReadAutonomy(new(who)).Actor is { Place: "camp", Step: { Destination: not "camp" } } a && a.Sightings.Single(s => s.SiteId == "camp").Tick == two.Now, $"Setup: {who} is on the way.");
            Require(two.Plan().Choice == (walker == "ada" ? "pots" : null), $"Of {walker} and Cat, the lower ID counts: {Text(two.Plan())}.");
            two.Advance();
            Require(two.Game.ReadAutonomy(new("cat")).Actor is { Place: "cove", Step: null } && two.Game.ReadAutonomy(new(walker)).Actor!.Step != null, $"Setup: Cat has arrived and {walker} hasn't.");
            Require(two.Plan().Choice == (walker == "ada" ? "pots" : null), $"That Cat has arrived somewhere else changes nothing: {Text(two.Plan())}.");
        }
    }

    /// <summary>Of several blocked ways, the answer shows the one that they can do most about.</summary>
    private static void CheckBestBlocked(string directory)
    {
        using var land = new Land(directory, "blocked", [("moor", 6)], ["goal"]);
        land.Join("ada");
        land.Advance();
        land.Hear("ada", "moor", "fur", "9", 20);
        int version = 0;
        LadderSupply Of(string kind, int? trade = null) => new(kind, 5) { Trade = trade };
        void Expect(string way, string advice, long score, string why, params LadderWay[] ways)
        {
            foreach (var order in new[] { ways, [.. ways.Reverse()] })
            {
                land.Game.DefineLadder(new("goal", ++version) { Use = 90, Ways = order });
                var step = land.Step("goal");
                string given = $"{step.Advice!.Kind} {step.Advice.ActorId} {step.Advice.SiteId}".Trim();
                Require((step.State, step.WayId, given, step.Score) == ("blocked", way, advice, score), $"{why}: {Text(step)}.");
            }
        }
        LadderWay dock = new("dock") { Facilities = ["dock"] }, buy = new("buy") { Effort = 5, Supplies = [Of("wood", 10)] }, sew = new("sew") { Effort = 5, Supplies = [Of("fur")] };
        Expect("buy", "trade", 85, "Nobody has a dock, but they can buy wood", dock, buy);
        Expect("sew", "look ada moor", 85, "Nobody has a dock, but there may be fur", dock, sew);
        Expect("b", "trade", 89, "The price counts", new("a") { Supplies = [Of("silk", 80)] }, new("b") { Effort = 1, Supplies = [Of("tea", 5)] });
        Expect("a", "trade", 90, "The effort counts, too", new("a") { Supplies = [Of("silk", 8)] }, new("b") { Effort = 4, Supplies = [Of("tea", 5)] });
        Expect("sew", "look ada moor", 85, "News is cheap to check", new("a") { Supplies = [Of("silk", 1)] }, sew);
        Expect("buy", "trade", 85, "Fur alone isn't enough for the other way", new("a") { Facilities = ["dock"], Supplies = [Of("fur")] }, buy);
        Expect("buy", "trade", 85, "They look around only if nothing else helps", new("a") { Supplies = [Of("ink")] }, buy);
        Expect("b", "look ada moor", 90 - 3, "The cheaper one of two", new("a") { Effort = 4, Supplies = [Of("ink")] }, new("b") { Effort = 3, Supplies = [Of("tin")] });
        Expect("b", "without", 90 - 3, "The cheaper one of two that nobody can do anything about", new("a") { Effort = 4, Facilities = ["dock"] }, new("b") { Effort = 3, Facilities = ["mill"] });
        Expect("b", "look ada moor", 85, "Too much effort, so there's nothing to do about the other one", new("a") { Effort = 95, Supplies = [Of("ink")] }, new("b") { Effort = 5, Facilities = ["dock"], Supplies = [Of("fur")] });
        Expect("a", "trade", 90, "The lower ID of two that are the same", new("b") { Supplies = [Of("silk", 5)] }, new("a") { Supplies = [Of("tea", 5)] });
        // Two prices add up. Together they're too much.
        land.Join("eve", "moor");
        land.Advance();
        Expect("a", "without", 90, "50 and 40 is as much as it's worth", new LadderWay("a") { Supplies = [Of("silk", 50), Of("tea", 40)] });
        Expect("a", "trade", 90, "50 and 39 is less", new LadderWay("a") { Supplies = [Of("silk", 50), Of("tea", 39)] });
    }

    /// <summary>Amounts add up from the nearest place on, and only the ways they need cost something.</summary>
    private static void CheckAmounts(string directory)
    {
        using var land = new Land(directory, "amounts", [("near", 2), ("mid", 5), ("far", 9)], ["wall"]);
        foreach (string site in new[] { "near", "mid", "far" })
        {
            land.Put(site, "stone", 10);
            land.Join($"at {site}", site);
        }
        land.Join("chief");
        land.Advance();
        for (int need = 1, version = 1; need <= 40; need += 3, version++)
        {
            land.Game.DefineLadder(new("wall", version) { Use = 100, Ways = [new("dry") { Supplies = [new("stone", need)], Distance = 3, Effort = 1 }] });
            var step = land.Step("wall");
            long cost = 1 + 3 * (need <= 10 ? 2 : need <= 20 ? 7 : 16);
            Require(step.State == (need <= 30 ? "now" : "blocked") && step.Score == 100 - cost && (need <= 30 || step.Missing is [{ Have: 30 }]), $"For {need} stones: {Text(step)}.");
        }
    }

    /// <summary>Somebody who leaves takes along what only they knew.</summary>
    private static void CheckLeaving(string directory)
    {
        foreach (string how in new[] { "retired", "elsewhere" })
        {
            using var land = new Land(directory, $"leaving-{how}", [("hills", 2)], ["tools"]);
            land.Put("hills", "ore", 60);
            land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
            land.Join("ada");
            land.Join("bob", "hills");
            land.Advance();
            Require(land.Plan() is { Choice: "tools" }, "Setup: Bob knows about the ore.");
            if (how == "retired") land.Game.RetireActor(new("land", "end", "bob", 1, 0, land.Now, "gone"));
            else land.Game.BindActor(new("bob", "bob", "worker", Affiliations: ["south"], Capabilities: ["witness"], ExpectedRevision: 1));
            Require(land.Plan() is { Choice: null }, $"The group still knows what Bob knew ({how}).");
        }
    }

    /// <summary>Capabilities that lead to each other end with an answer.</summary>
    private static void CheckLoops(string directory)
    {
        using var land = new Land(directory, "loops", [], ["a", "b", "c"]);
        land.Game.DefineLadder(new("a", 1) { Use = 10, Ways = [new("by b") { Capabilities = ["b"] }] });
        land.Game.DefineLadder(new("b", 1) { Use = 10, Ways = [new("by a") { Capabilities = ["a"] }] });
        land.Join("ada");
        land.Advance();
        Require(land.Plan() is { Choice: null } && land.Plan().Steps.All(s => s.State == "blocked" && s.Advice?.Kind == "without"), "Two that only lead to each other are out of reach.");
        land.Game.DefineLadder(new("a", 2) { Use = 10, Ways = [new("by b") { Capabilities = ["b"] }, new("by hand") { Effort = 4 }] });
        Require(land.Plan() is { Choice: "a", WayId: "by hand", Score: 11 } && land.Step("b").State == "next", $"A second way opens both: {Text(land.Plan())}.");
        land.Reach("a");
        Require(land.Plan() is { Choice: "b", WayId: "by a", Score: 10 }, "The other one follows.");
        land.Reach("b");
        Require(land.Plan() is { Choice: null, Steps.Length: 0 }, "Everything is reached.");
    }

    /// <summary>Only the next step counts, and only the best thing that a step opens.</summary>
    private static void CheckChains(string directory)
    {
        using var land = new Land(directory, "chains", [], ["1", "2", "3", "4", "far"]);
        void Rung(string id, int use, params string[] needs) => land.Game.DefineLadder(new(id, 1) { Use = use, Ways = [new("up") { Capabilities = needs }] });
        Rung("1", 1);
        Rung("2", 40, "1");
        Rung("3", 100, "1");
        Rung("4", 60, "1");
        Rung("far", 1_000, "2");
        land.Join("ada");
        land.Advance();
        var plan = land.Plan();
        Require(plan is { Choice: "1", Score: 51, Reasons: [{ Kind: "opens", Id: "3", Points: 50 }, { Kind: "use", Points: 1 }] }, $"The first rung opens the third at best: {Text(plan)}.");
        Require(string.Join(" ", plan.Steps.Select(s => $"{s.CapabilityId}:{s.State}:{s.Score}")) == "1:now:51 2:next:40 3:next:100 4:next:60 far:blocked:1000", $"The states: {Text(plan.Steps)}.");
        Require(plan.Steps.All(s => s.State == "blocked" || s.Advice == null), "Only what's blocked needs advice.");
        // Something that's possible already isn't opened by anything, although another way to it is.
        land.Game.DefineLadder(new("3", 2) { Use = 100, Ways = [new("by foot") { Effort = 90 }, new("up") { Capabilities = ["1"] }] });
        Require(land.Plan() is { Choice: "1", Score: 31 } && land.Step("3") is { State: "now", WayId: "by foot", Score: 10 }, $"The third is possible on foot: {Text(land.Plan())}.");
        // Of the ways that take one more step, the cheapest. A way that takes more than that comes last, even if it costs nothing.
        land.Game.DefineLadder(new("4", 2) { Use = 60, Ways = [new("a") { Capabilities = ["1"], Effort = 9 }, new("b") { Capabilities = ["1"], Effort = 7 }, new("c") { Capabilities = ["1"], Effort = 7 }, new("free") { Capabilities = ["far"] }] });
        Require(land.Step("4") is { State: "next", WayId: "b", Score: 53 } && land.Plan().Score == 27, $"The best way: {Text(land.Step("4"))}.");
        // Four things speak for it, but three are enough to say why.
        land.Game.DefineLadder(new("1", 2) { Use = 5, Serves = Of(("food", 100), ("warmth", 100)), Ways = [new("up")] });
        using var cold = new Land(directory, "reasons", [], ["1", "2"]);
        cold.Game.DefineLadder(new("1", 1) { Use = 5, Serves = Of(("food", 100), ("warmth", 100)), Ways = [new("up")] });
        cold.Game.DefineLadder(new("2", 1) { Use = 60, Ways = [new("up") { Capabilities = ["1"] }] });
        cold.Join("ada", food: 80, warmth: 20);
        cold.Advance();
        Require(cold.Plan() is { Score: 145 } full && full.Reasons.Select(r => $"{r.Id} {r.Points}").SequenceEqual(["warmth 90", "2 30", "food 20"]), $"The three that count most: {Text(cold.Plan())}.");
        using var tie = new Land(directory, "tie", [], ["1", "2", "3"]);
        tie.Game.DefineLadder(new("1", 1) { Ways = [new("up")] });
        foreach (string id in new[] { "3", "2" }) tie.Game.DefineLadder(new(id, 1) { Use = 60, Ways = [new("up") { Capabilities = ["1"] }] });
        tie.Join("ada");
        tie.Advance();
        Require(tie.Plan() is { Choice: "1", Score: 30, Reasons: [{ Kind: "opens", Id: "2" }] }, $"Of two things that are worth the same, it names the lower ID: {Text(tie.Plan())}.");
        // Staying with something can't make it worth it.
        cold.Game.DefineLadder(new("1", 2) { Use = 5, Ways = [new("up") { Effort = 50 }] });
        Require(cold.Plan(current: "1", stay: 100).Choice == null, "Nobody goes on with something that isn't worth it.");
    }

    /// <summary>What nobody remembers doesn't count, needs grow with time, and an empty place is no supply.</summary>
    private static void CheckMemory(string directory)
    {
        using var land = new Land(directory, "memory", [("hills", 2), ("near", 1)], ["tools", "bread"], retention: 10, decay: 2);
        land.Put("hills", "ore", 60);
        land.Put("near", "ore", 0);
        land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)], Distance = 7 }] });
        land.Game.DefineLadder(new("bread", 1) { Serves = Of(("food", 100)), Ways = [new("bake")] });
        land.Join("ada", "hills");
        land.Join("bob", "near");
        land.Join("eve");
        land.Advance();
        Require(land.Step("tools") is { State: "now", Score: 90 - 2 * 7 } && land.Step("bread").Score == 2, $"One empty place on the way costs nothing: {Text(land.Plan())}.");
        // With Bob, what he sees there is gone, too. Now a report is all they have.
        land.Game.RetireActor(new("land", "left", "bob", 1, 0, land.Now, "gone"));
        land.Hear("ada", "near", "ore", "+11", 90);
        land.Hear("eve", "near", "ore", " 11", 90);
        Require(land.Step("tools").Score == 90 - 2 * 7, "Only plain numbers count.");
        land.Hear("ada", "near", "ore", "12", 90);
        Require(land.Step("tools").Score == 90 - 1 * 7, $"Now the report counts: {Text(land.Step("tools"))}.");
        land.Hear("eve", "near", "ore", "4", 90);
        Require(land.Step("tools").Score == 90 - 3 * 7, "Of two reports that are equally new and sure, the smaller amount counts.");
        land.Join("fay");
        land.Hear("fay", "near", "ore", "11", 95);
        Require(land.Step("tools").Score == 90 - 1 * 7, "Of two reports that are equally new, the surer one counts.");
        land.Game.RetireActor(new("land", "end", "ada", 1, 0, land.Now, "gone"));
        Require(land.Step("tools") is { State: "now" }, "Fay's news about the near place is still known.");
        land.Advance(30);
        Require(land.Step("bread").Score == 61, $"They get hungrier: {Text(land.Step("bread"))}.");
    }

    /// <summary>People who wander around know together what the last one of them saw at each place, until they forget it.</summary>
    private static void CheckNewest(string directory)
    {
        using var land = new Land(directory, "newest", [("hills", 2), ("moor", 9), ("shore", 1)], ["tools"], retention: 5, sim: true);
        string[] places = ["camp", "hills", "moor", "shore"], people = ["ada", "bob", "cid"];
        land.Game.DefineLadder(new("tools", 1) { Use = 1, Ways = [new("forge") { Supplies = [new("ore", 1_000_000)] }] });
        for (int i = 0; i < people.Length; i++) land.Join(people[i], places[i], i == 2 ? "north+guild" : "north", food: 10, wake: 80);
        var now = new Dictionary<string, int>();
        var then = new Dictionary<(string Site, long Tick), int>();
        // Every place has another amount in every tick, so the sum says what they know from when.
        void Change()
        {
            for (int i = 0; i < places.Length; i++) land.Put(places[i], "ore", now[places[i]] = (int)((land.Now * 7_919 + i * 31_337 + 1) % 99_991));
        }
        Change();
        // The first advance begins with a look at tick 0.
        foreach (string site in places) then[(site, 0)] = now[site];
        int differ = 0, forgot = 0, lost = 0, late = 0;
        // Somebody on their way knows the place they left as it was when they set off, however long ago that is.
        long? Seen(string who, string site)
        {
            var actor = land.Game.ReadAutonomy(new(who)).Actor!;
            return actor.Place != site ? land.Game.KnownSite(new(who, site)).LastVisit
                : actor.Step is { } step && step.Destination != site ? actor.Sightings.Single(s => s.SiteId == site).Tick : long.MaxValue;
        }
        for (int t = 1; t <= 80; t++)
        {
            foreach (string site in places) then[(site, t)] = now[site];
            var before = people.SelectMany(w => places.Select(p => (w, p))).Where(x => Seen(x.w, x.p) != null).ToArray();
            land.Advance();
            Change();
            long sum = 0;
            bool camp = people.Any(w => Seen(w, "camp") != null);
            foreach (string site in places)
            {
                var notes = people.Select(w => Seen(w, site)).ToArray();
                long? last = notes.Max();
                if (notes.Where(n => n != null).Distinct().Count() > 1) differ++;
                if (land.Now - last >= 5) late++;
                // Without anybody who remembers the camp, nobody knows a way from there.
                if (last is long tick && (camp || site == "camp")) sum += tick == long.MaxValue ? now[site] : then[(site, tick)];
            }
            forgot += before.Count(x => Seen(x.w, x.p) == null);
            if (!camp) lost++;
            long have = land.Step("tools").Missing.Single().Have;
            Require(have == sum, $"Tick {t}: together they know of {have}, not {sum}.");
        }
        Require(differ > 20 && forgot > 5 && late > 0, $"Setup: they knew something from different times {differ} times, forgot {forgot} times, lost the camp {lost} times and only had an old look {late} times.");
        // The same number from two people: it's as new as the last one who saw it.
        using var talk = new Land(directory, "talk", [("hills", 2)], ["tools"]);
        talk.Game.DefineLadder(new("tools", 1) { Use = 1, Ways = [new("forge") { Supplies = [new("ore", 100)] }] });
        foreach (string who in new[] { "ada", "dan" }) talk.Join(who);
        foreach (string who in new[] { "bob", "cid" }) talk.Join(who, group: "south");
        talk.Advance();
        talk.Tell("bob", "ada", talk.Hear("bob", "hills", "ore", "12", 100));
        talk.Advance();
        talk.Hear("dan", "hills", "ore", "5", 100);
        Require(talk.Step("tools").Missing is [{ Have: 5 }], $"Dan's report is newer than what Bob told: {Text(talk.Step("tools"))}.");
        talk.Advance();
        talk.Tell("cid", "ada", talk.Hear("cid", "hills", "ore", "12", 100));
        Require(talk.Step("tools").Missing is [{ Have: 12 }], $"Cid saw it last: {Text(talk.Step("tools"))}.");
    }

    /// <summary>They look at the nearest place first, and only what's missing has to be traded for.</summary>
    private static void CheckNearest(string directory)
    {
        // One way lacks two things, and there's a rumor about each.
        foreach (var (ore, tin, first) in new[] { ("bog", "fen", "fen"), ("fen", "bog", "fen"), ("moor", "fen", "fen"), ("fen", "moor", "fen"), ("bog", "moor", "moor") })
        {
            using var both = new Land(directory, $"both-{ore}-{tin}", [("bog", 9), ("fen", 3), ("moor", 3)], ["bronze"]);
            both.Game.DefineLadder(new("bronze", 1) { Use = 90, Ways = [new("cast") { Supplies = [new("ore", 5), new("tin", 5)] }] });
            both.Join("ada");
            both.Advance();
            both.Hear("ada", ore, "ore", "9", 20);
            both.Hear("ada", tin, "tin", "9", 20);
            Require(both.Step("bronze").Advice is { Kind: "look" } a && a.SiteId == first, $"Ore in the {ore} and tin in the {tin}: {Text(both.Step("bronze"))}.");
        }
        using var land = new Land(directory, "nearest", [("alp", 9), ("bay", 4)], ["tools", "coats"]);
        land.Put("camp", "wool", 5);
        land.Game.DefineLadder(new("tools", 1) { Use = 50, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        land.Game.DefineLadder(new("coats", 1) { Use = 50, Ways = [new("sew") { Supplies = [new("fur", 5) { Trade = 5 }, new("wool", 5) { Trade = 900 }] }] });
        land.Join("ada");
        land.Advance();
        Require(land.Step("tools").Advice is { Kind: "look", SiteId: "bay" }, $"The bay is closer: {Text(land.Step("tools"))}.");
        Require(land.Step("coats").Advice is { Kind: "trade" }, $"They have wool, so only the fur costs something: {Text(land.Step("coats"))}.");
        land.Hear("ada", "alp", "ore", "9", 20);
        Require(land.Step("tools").Advice is { Kind: "look", SiteId: "alp" }, "A rumor is a better reason to look than none.");
        land.Hear("ada", "bay", "ore", "9", 20);
        Require(land.Step("tools").Advice is { Kind: "look", SiteId: "bay" }, "Of two rumors, they look at the nearer one first.");
    }

    /// <summary>A place counts if one of them may do something there, and only somebody who may is sent.</summary>
    private static void CheckAccess(string directory)
    {
        using var land = new Land(directory, "access", [("mine", 2), ("cave", 3)], ["tools", "gems"]);
        land.Put("mine", "ore", 60);
        var game = land.Game;
        game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        game.DefineLadder(new("gems", 1) { Use = 90, Ways = [new("cut") { Supplies = [new("gem", 10)] }] });
        land.Join("ada");
        land.Join("bob", "mine");
        land.Advance();
        Require(land.Plan().Choice == "tools" && land.Step("gems").Advice is { ActorId: "ada", SiteId: "cave" }, "Setup.");
        game.DefineRegion(new("def", land.Now, "west", SiteIds: ["mine", "cave"], GateOperations: true, InitialControllerId: "westfolk", InitialInfluence: 100, AllowNeutralAccess: false));
        Require(land.Plan() is { Choice: null } && land.Step("tools").Missing is [{ Have: 0 }] && land.Step("gems").Advice!.Kind == "without", $"Nobody of them may work there: {Text(land.Plan())}.");
        // Zoe belongs to both. She's further away, but she may.
        land.Join("zoe", "mine", "north+westfolk");
        land.Advance();
        Require(land.Plan().Choice == "tools" && land.Step("gems").Advice is { ActorId: "zoe", SiteId: "cave" }, $"Zoe may: {Text(land.Plan())}.");
    }

    /// <summary>A place counts only if one of them can go all the way and work there, and so does whoever is sent.</summary>
    private static void CheckBorders(string directory)
    {
        using var land = new Land(directory, "borders", [("pass", 2), ("mine", 20), ("cave", 3), ("bog", 30), ("moor", 40)], ["tools", "gems"]);
        var game = land.Game;
        Require(game.ReviseHabitat(new(++land.Map, "connect", "pass", "mine", 1)), "Setup");
        land.Put("mine", "ore", 60);
        game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)], Distance = 1 }] });
        game.DefineLadder(new("gems", 1) { Use = 90, Ways = [new("cut") { Supplies = [new("gem", 10)] }] });
        foreach (string site in new[] { "pass", "mine" }) land.Join($"{site} watch", site);
        land.Join("ada");
        land.Advance();
        void Tools(long? score, string why) => Require(land.Step("tools") is var s && (score == null ? s.State == "blocked" && s.Missing is [{ Have: 0 }] : s.State == "now" && s.Score == score), $"{why}: {Text(land.Step("tools"))}.");
        void Gate(string region, bool operations, bool transit, params string[] allowed) =>
            game.SetRegionPolicy(new($"pol{++land.Policies}", land.Now, region, GateOperations: operations, GateTransit: transit, AllowNeutralAccess: false, AllowedAffiliations: allowed));
        Tools(90 - 3, "Over the pass it's 3 ticks");
        foreach (string site in new[] { "pass", "mine", "cave" }) game.DefineRegion(new($"def-{site}", land.Now, $"{site} land", SiteIds: [site]));
        Tools(90 - 3, "The borders are open");
        Gate("pass land", false, true, "guild");
        Tools(90 - 20, "Nobody of them may use the pass, so they go around");
        Gate("mine land", false, true, "smiths");
        Tools(null, "They may work in the mine, but nobody gets in");
        // Gus may use the pass and Sam may enter the mine, but neither of them can do both.
        land.Join("gus", group: "north+guild");
        land.Join("sam", group: "north+smiths");
        land.Advance();
        Tools(90 - 20, "Sam has to go around");
        Require(game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "mine")), "Setup");
        Tools(null, "Neither of them gets there alone");
        // At the pass, Zoe sees the way into the mine. The watch there doesn't, because it's closed to them.
        land.Join("zoe", "pass", "north+guild+smiths");
        land.Advance();
        Tools(90 - 3, "Zoe can go all the way");
        Gate("mine land", true, false, "miners");
        Tools(null, "Everybody gets in, but nobody may work there");

        // Whoever is sent has to get there from where they are.
        string Advice() => land.Step("gems").Advice is { } a ? $"{a.Kind} {a.ActorId} {a.SiteId}".Trim() : "none";
        Require(Advice() == "look ada cave", $"The cave is open: {Advice()}.");
        Gate("cave land", false, true, "guild");
        Require(Advice() == "look gus cave", $"Ada can't enter the cave: {Advice()}.");
        Gate("cave land", false, true, "divers");
        Require(Advice() == "look ada bog", $"Nobody gets into the cave, so the bog is next: {Advice()}.");
        // Dee may, but there's no way out of the place where she is.
        Require(game.ReviseHabitat(new(++land.Map, "add", "island")), "Setup");
        land.Join("dee", "island", "north+divers");
        land.Advance();
        Require(Advice() == "look ada bog", $"Dee can't leave the island: {Advice()}.");
        land.Hear("ada", "cave", "gem", "9", 20);
        land.Hear("ada", "moor", "gem", "9", 20);
        Require(Advice() == "look ada moor", $"Of two rumors, they check the one that somebody can get to: {Advice()}.");
        // Abe and Sue belong to different things whose names look the same in a row. Only Sue may enter the cave.
        land.Join("abe", group: "north+a+bc");
        land.Join("sue", group: "north+ab+c");
        land.Advance();
        game.DefineRegion(new("def-else", land.Now, "elsewhere", AllowedAffiliations: ["a", "bc", "c"]));
        Gate("cave land", false, true, "ab");
        Require(Advice() == "look sue cave", $"Only Sue may enter the cave: {Advice()}.");
        Gate("cave land", false, true, "divers");
        Require(Advice() == "look abe moor", $"Sue may not enter the cave any more: {Advice()}.");
        game.RetireActor(new("land", "left", "abe", 1, 0, land.Now, "gone"));
        // A closed way between two lands stops everybody.
        game.DefineRegion(new("def-moor", land.Now, "moor land", SiteIds: ["moor"]));
        game.DefineRegion(new("def-camp", land.Now, "camp land", SiteIds: ["camp"]));
        game.DefineRegionEdge(new("road", land.Now, "road", "camp land", "moor land"));
        Require(Advice() == "look ada moor", $"The road to the moor is open: {Advice()}.");
        game.UpdateRegionEdge(new("storm", land.Now, "road", Open: false));
        Require(Advice() == "look ada bog", $"The road to the moor is closed: {Advice()}.");

        // Nobody has seen the camp, so all they have is news about it. One of the two may work there.
        using var far = new Land(directory, "far", [], ["tools"]);
        Require(far.Game.ReviseHabitat(new(++far.Map, "add", "island")), "Setup");
        far.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)] }] });
        far.Join("ada", "island");
        far.Join("zoe", "island", "north+guild");
        far.Advance();
        far.Hear("ada", "camp", "ore", "60", 90);
        far.Game.DefineRegion(new("def", far.Now, "camp land", SiteIds: ["camp"], GateOperations: true, AllowNeutralAccess: false, AllowedAffiliations: ["guild"]));
        Require(far.Plan().Choice == "tools", $"Zoe may work in the camp: {Text(far.Plan())}.");
    }

    /// <summary>However the borders change, the plan matches a separate calculation, person by person.</summary>
    private static void CheckRandomBorders(string directory, int seed, int[] kinds)
    {
        var random = new Random(seed);
        string[] places = ["camp", "p1", "p2", "p3", "p4", "p5", "p6", "p7"], guilds = ["red", "green", "blue"], people = ["ada", "bob", "cid", "dee", "eve", "fay"];
        using var land = new Land(directory, $"random{seed}", [.. places.Skip(1).Select(p => (p, random.Next(5, 30)))], [.. places.Append("gems")]);
        var game = land.Game;
        var ways = new Dictionary<(string From, string To), int>();
        void Way(string from, string to, int ticks)
        {
            Require(game.ReviseHabitat(new(++land.Map, "connect", from, to, ticks)), "Setup");
            ways[(from, to)] = ticks;
        }
        foreach (string p in places.Skip(1)) Way("camp", p, random.Next(5, 30));
        foreach (string p in places.Skip(1)) Way(p, "camp", random.Next(1, 9));
        for (int i = 0; i < 14; i++)
            if (random.Next(1, 8) is var a && random.Next(1, 8) is var b && a != b) Way(places[a], places[b], random.Next(1, 9));
        foreach (string p in places)
        {
            land.Put(p, $"ore of {p}", 1);
            game.DefineLadder(new(p, 1) { Use = 1_000, Ways = [new("dig") { Supplies = [new($"ore of {p}", 1)], Distance = 1 }] });
            game.DefineRegion(new($"def-{p}", land.Now, $"{p} land", SiteIds: [p]));
        }
        game.DefineLadder(new("gems", 1) { Use = 1_000, Ways = [new("cut") { Supplies = [new("gem", 1)] }] });
        // Two of them are in the camp and two at the first place. Nobody has seen the last three.
        string[] homes = ["camp", "camp", "p1", "p1", "p2", "p3"];
        var member = new Dictionary<string, string[]>();
        for (int i = 0; i < people.Length; i++)
        {
            member[people[i]] = [.. guilds.Where(_ => random.Next(2) == 0)];
            land.Join(people[i], homes[i], string.Join('+', member[people[i]].Prepend("north")));
        }
        land.Advance();
        var rules = places.ToDictionary(p => p, _ => (Work: false, Enter: false, Allowed: guilds));
        bool Works(string who, string place) => !rules[place].Work || rules[place].Allowed.Intersect(member[who]).Any();
        bool Enters(string who, string place) => !rules[place].Enter || rules[place].Allowed.Intersect(member[who]).Any();
        for (int round = 0; round < 200; round++)
        {
            string p = places[random.Next(places.Length)];
            string[] allowed = [.. guilds.Where(_ => random.Next(3) == 0)];
            rules[p] = (random.Next(2) == 0, random.Next(3) > 0, allowed);
            game.SetRegionPolicy(new($"pol{round}", land.Now, $"{p} land", GateOperations: rules[p].Work, GateTransit: rules[p].Enter, AllowNeutralAccess: false, AllowedAffiliations: [.. allowed, "nobody"]));
            // A way is known if somebody who stands there may use it.
            var known = ways.Where(w => people.Where((_, i) => homes[i] == w.Key.From).Any(m => Enters(m, w.Key.To))).ToArray();
            Dictionary<string, int> From(string who, string start)
            {
                var far = new Dictionary<string, int> { [start] = 0 };
                for (bool more = true; more;)
                {
                    more = false;
                    foreach (var ((from, to), ticks) in known)
                        if (Enters(who, to) && far.TryGetValue(from, out int here) && here + ticks < far.GetValueOrDefault(to, int.MaxValue)) (far[to], more) = (here + ticks, true);
                }
                return far;
            }
            var reach = people.ToDictionary(m => m, m => From(m, "camp"));
            var near = places.ToDictionary(x => x, x => people.Where(m => Works(m, x) && reach[m].ContainsKey(x)).Select(m => (int?)reach[m][x]).Min());
            var plan = land.Plan();
            foreach (string x in places)
            {
                var step = plan.Steps.Single(s => s.CapabilityId == x);
                bool there = homes.Contains(x) && near[x] != null;
                Require(there ? step.State == "now" && step.Score == 1_000 - near[x] : step.State == "blocked", $"World {seed}, round {round}: {x} is {near[x]} ticks away: {Text(step)}.");
                if (homes.Contains(x) && !there) kinds[0]++;
                if (there && near[x] > ways.GetValueOrDefault(("camp", x))) kinds[1]++;
            }
            string expected = "without";
            foreach (string x in places.Where(x => !homes.Contains(x) && near[x] != null).OrderBy(x => near[x]).ThenBy(x => x, StringComparer.Ordinal))
            {
                var able = people.Select((m, i) => (Who: m, Far: Works(m, x) && From(m, homes[i]).TryGetValue(x, out int t) ? t : (int?)null)).Where(m => m.Far != null).OrderBy(m => m.Far).ThenBy(m => m.Who, StringComparer.Ordinal).ToArray();
                if (able.Length == 0) continue;
                expected = $"look {able[0].Who} {x}";
                break;
            }
            kinds[expected == "without" ? 3 : 2]++;
            var advice = plan.Steps.Single(s => s.CapabilityId == "gems").Advice!;
            Require($"{advice.Kind} {advice.ActorId} {advice.SiteId}".Trim() == expected, $"World {seed}, round {round}: expected {expected}, not {Text(advice)}.");
        }
    }

    /// <summary>If nobody can get to the place of the first rumor, they check the next one.</summary>
    private static void CheckStuck(string directory)
    {
        using var land = new Land(directory, "stuck", [("bog", 30), ("cave", 3), ("hills", 50), ("moor", 40)], ["gems"], sim: true);
        var game = land.Game;
        void Map(string kind, string from, string? to = null, int ticks = 1) => Require(game.ReviseHabitat(new(++land.Map, kind, from, to, ticks)), "Setup");
        Map("add", "island");
        Map("connect", "camp", "island");
        Map("disconnect", "hills", "camp");
        Map("connect", "hills", "bog", 2);
        Map("connect", "hills", "moor", 2);
        game.DefineLadder(new("gems", 1) { Use = 90, Ways = [new("cut") { Supplies = [new("gem", 10)] }] });
        land.Join("ada", "hills");
        // Roy is hungry and leaves the camp. There's no way back from the island.
        land.Join("roy", food: 10, wake: 80);
        for (int i = 0; i < 9 && game.KnownSite(new("roy", "island")).State != "here"; i++) land.Advance();
        string Advice() => land.Step("gems").Advice is { } a ? $"{a.Kind} {a.ActorId} {a.SiteId}".Trim() : "none";
        Require(Advice() == "look ada bog", $"Setup. Of the places that nobody has seen, Ada can get to the bog: {Advice()}.");
        foreach (string site in new[] { "cave", "moor" }) land.Hear("ada", site, "gem", "9", 20);
        Require(Advice() == "look ada moor", $"Nobody can get to the cave, so they check the rumor about the moor: {Advice()}.");
    }

    /// <summary>A way that they only remember counts until somebody knows better, or a border closes it.</summary>
    private static void CheckGonePlaces(string directory, bool visitor)
    {
        using var land = new Land(directory, $"gone{visitor}", [("den", 9), ("hills", 2), ("ruin", 50), ("tower", 30)], ["view", "trade"], sim: true);
        var game = land.Game;
        void Way(string from, string to, int ticks) => Require(game.ReviseHabitat(new(++land.Map, "connect", from, to, ticks)), "Setup");
        Way("hills", "den", 1);
        Way("den", "ruin", 1);
        Way("ruin", "tower", 5);
        Require(game.ReviseHabitat(new(++land.Map, "disconnect", "den", "camp")), "Setup");
        game.DefineLadder(new("view", 1) { Use = 90, Ways = [new("look") { Supplies = [new("sky", 1)] }] });
        land.Join("ada");
        land.Join("bob", "hills");
        // Roy is hungry and walks from the den through the ruin to the camp.
        land.Join("roy", "den", food: 10, wake: 80);
        for (int i = 0; i < 9 && game.KnownSite(new("roy", "camp")).State != "here"; i++) land.Advance();
        string Advice() => land.Step("view").Advice is { } a ? $"{a.Kind} {a.ActorId} {a.SiteId}".Trim() : "none";
        Require(game.KnownSite(new("roy", "ruin")).LastVisit != null && Advice() == "look bob tower", $"Setup. Through the ruin, Bob is 7 ticks from the tower: {Advice()}.");
        // They only remember the way through the ruin, because nobody is at the den. A border that closes later counts all the same.
        game.DefineLadder(new("trade", 1) { Use = 90, Ways = [new("sell") { Supplies = [new("silk", 1)], Distance = 1 }] });
        land.Hear("ada", "tower", "silk", "9", 90);
        void Trade(int ticks, string why) => Require(land.Step("trade") is { State: "now" } s && s.Score == 90 - ticks, $"{why}: {Text(land.Step("trade"))}.");
        Trade(2 + 1 + 1 + 5, "By the hills, the den and the ruin");
        game.DefineRegion(new("def", land.Now, "ruin land", SiteIds: ["ruin"]));
        void Gate(string id, bool closed) => game.SetRegionPolicy(new(id, land.Now, "ruin land", GateTransit: closed, AllowNeutralAccess: false));
        Gate("close", true);
        Trade(30, "Nobody gets through the ruin");
        Require(Advice() == "look ada tower", $"Bob can't get through the ruin: {Advice()}.");
        Gate("open", false);
        Trade(9, "The ruin is open again");
        if (visitor)
        {
            // Gil belongs to others, too, and is at the den now. What Gil sees there is newer than what Roy remembers.
            Way("den", "ruin", 4);
            Trade(9, "Nobody knows yet that the way got longer");
            land.Join("gil", "den", "north+guild");
            Trade(2 + 1 + 4 + 5, "Gil sees that the way got longer");
            Require(game.ReviseHabitat(new(++land.Map, "disconnect", "den", "ruin")), "Setup");
            Trade(30, "Gil sees that the way is gone");
            return;
        }
        Require(game.ReviseHabitat(new(++land.Map, "retire", "ruin")), "Setup");
        Require(Advice() == "look ada tower", $"The ruin is gone, and Ada sees that. She has the shortest way now: {Advice()}.");
        // Abe comes later and never knew the ruin, but Ada tells them.
        land.Join("abe");
        Require(Advice() == "look abe tower", $"Abe is as close as Ada: {Advice()}.");
    }

    /// <summary>The shortest way counts in the direction that they go, and somebody on a journey is out of reach.</summary>
    private static void CheckTravellers(string directory)
    {
        using var land = new Land(directory, "journey", [("east", 2), ("west", 9), ("tower", 5)], ["view"]);
        var game = land.Game;
        // Up to the tower it's quick from the west, and slow from the east. The ways back are the other way round.
        void Way(string from, string to, int ticks) => Require(game.ReviseHabitat(new(++land.Map, "connect", from, to, ticks)), "Setup");
        Way("west", "tower", 1);
        Way("tower", "west", 50);
        Way("east", "tower", 30);
        Way("tower", "east", 1);
        game.DefineLadder(new("view", 1) { Use = 90, Ways = [new("look") { Supplies = [new("sky", 1)] }] });
        land.Join("eli", "east");
        land.Join("wes", "west");
        land.Join("zoe", "west");
        land.Join("cam");
        land.Advance();
        Require(land.Step("view").Advice is { Kind: "look", ActorId: "wes", SiteId: "tower" }, $"Wes is one tick from the tower: {Text(land.Step("view"))}.");
        land.Put("tower", "sky", 1);
        land.Join("top", "tower");
        land.Advance();
        Require(land.Plan().Choice == "view", "Somebody has seen the sky now.");
        foreach (string town in new[] { "alpha", "beta" }) game.DefineSettlement(new($"def-{town}", land.Now, town));
        game.DefineRoute(new("def-road", land.Now, "road", "alpha", "beta", 2, 4));
        Require(game.DispatchCaravan(new("leave", land.Now, "caravan", "road", "alpha", "beta", "top")), "Setup");
        Require(land.Plan().Choice == null, $"Whoever is away with a caravan can't tell them: {Text(land.Plan())}.");
    }

    /// <summary>What to do about something that isn't there.</summary>
    private static void CheckAdvice(string directory)
    {
        using var land = new Land(directory, "advice", [("hills", 2), ("moor", 6)], ["gold", "salt", "silk", "tea", "kiln", "junk"]);
        land.Join("ada");
        land.Join("bob", "hills");
        land.Advance();
        var game = land.Game;
        LadderWay Needs(string kind, int? trade) => new("get") { Supplies = [new(kind, 5) { Trade = trade }] };
        game.DefineLadder(new("gold", 1) { Use = 50, Ways = [Needs("gold", 49)] });
        game.DefineLadder(new("salt", 1) { Use = 50, Ways = [Needs("salt", 50)] });
        game.DefineLadder(new("silk", 1) { Use = 50, Ways = [Needs("silk", null)] });
        game.DefineLadder(new("tea", 1) { Use = 50, Ways = [Needs("tea", 5) with { Facilities = ["dock"] }] });
        game.DefineLadder(new("kiln", 1) { Use = 50, Ways = [new("build") { Facilities = ["dock"] }] });
        game.DefineLadder(new("junk", 1) { Use = 5, Ways = [Needs("junk", 1) with { Effort = 5 }] });
        string Advice(string id) => land.Step(id).Advice is { } a ? $"{a.Kind} {a.ActorId} {a.SiteId}".Trim() : "none";
        void Expect(string gold, string salt, string silk, string tea, string kiln, string junk) =>
            Require((Advice("gold"), Advice("salt"), Advice("silk"), Advice("tea"), Advice("kiln"), Advice("junk")) == (gold, salt, silk, tea, kiln, junk), $"The advice is {Text(land.Plan().Steps)}.");
        // Bob is two ticks behind the camp, so Ada is closer to the moor.
        Expect("trade", "look ada moor", "look ada moor", "look ada moor", "without", "without");
        land.Hear("ada", "moor", "gold", "9", 20);
        Expect("look ada moor", "look ada moor", "look ada moor", "look ada moor", "without", "without");
        land.Join("eve", "moor");
        land.Advance();
        Expect("trade", "without", "without", "without", "without", "without");
        // Somebody who may not do anything there isn't sent.
        game.RetireActor(new("land", "end", "eve", 1, 0, land.Now, "gone"));
        land.Hear("ada", "moor", "silk", "9", 20);
        Require(Advice("silk") == "look ada moor", $"Ada is closer to the moor than Bob: {Advice("silk")}.");
        game.DefineRegion(new("def", land.Now, "closed", SiteIds: ["moor"]));
        game.SetRegionPolicy(new("pol", land.Now, "closed", GateOperations: true, AllowNeutralAccess: false));
        Require(Advice("silk") == "without", $"Nobody may work on the moor: {Advice("silk")}.");
    }

    /// <summary>Needs, who is in the group, what it opens up and staying with a plan all count.</summary>
    private static void CheckWorth(string directory)
    {
        using var land = new Land(directory, "worth", [], ["bread", "cloth", "songs", "mill", "feast"]);
        var game = land.Game;
        land.Join("ada", food: 50, warmth: 20);
        land.Join("bob", food: 90, warmth: 200);
        game.BindActor(new("cat", "cat", "pet", Affiliations: ["north"]));
        land.Advance();
        game.DefineLadder(new("bread", 1) { Serves = Of(("food", 100)), Ways = [new("bake")] });
        game.DefineLadder(new("cloth", 1) { Serves = Of(("warmth", 100), ("food", 10)), Ways = [new("weave")] });
        // Food: 50 and 10 percent missing. Warmth: 90 and 0.
        Require(land.Plan() is { Choice: "cloth", Score: 48, Reasons: [{ Kind: "need", Id: "warmth", Points: 45 }, { Kind: "need", Id: "food", Points: 3 }] } && land.Step("bread").Score == 30, $"Warmth is more pressing: {Text(land.Plan())}.");
        // A leaning of the whole group counts with its average.
        game.DefineLadder(new("songs", 1) { Use = 40, Leanings = Of(("merry", 200)), Ways = [new("sing")] });
        Require(land.Step("songs").Score == 40, "Nobody is known to be merry.");
        game.SetCharacter(new("ada", 1) { Leanings = Of(("merry", 90)) });
        Require(land.Step("songs").Score == 40 * 160 / 100 && land.Plan().Choice == "songs", $"One of three is merry: {land.Step("songs").Score}.");
        game.SetCharacter(new("bob", 1) { Leanings = Of(("merry", -100)) });
        game.SetCharacter(new("cat", 1) { Leanings = Of(("merry", -80)) });
        Require(land.Step("songs").Score == 40 * 40 / 100 && land.Plan().Choice == "cloth", $"Now most are not: {land.Step("songs").Score}.");
        // Staying with something takes a clearly better offer.
        Require(land.Plan(current: "bread", stay: 18) is { Choice: "bread", Score: 30 } && land.Plan(current: "bread", stay: 17).Choice == "cloth", "Staying is worth 18 points here, not 17.");
        // What it opens up counts half, and only while it does.
        game.DefineLadder(new("mill", 1) { Use = 1, Ways = [new("build")] });
        game.DefineLadder(new("feast", 1) { Use = 200, Ways = [new("hold") { Capabilities = ["mill", "bread"], Effort = 60 }] });
        Require(land.Plan() is { Choice: "bread", Score: 100, Reasons: [{ Kind: "opens", Id: "feast", Points: 70 }, { Kind: "need", Id: "food" }] } && land.Step("mill").Score == 71 && land.Step("feast") is { State: "next", Score: 140 }, $"Both open the feast: {Text(land.Plan())}.");
        land.Reach("feast");
        Require(land.Step("mill").Score == 1 && land.Plan().Choice == "cloth", "Nothing is opened any more.");
        // With the same score, the lower ID wins.
        game.DefineLadder(new("songs", 2) { Use = 48, Ways = [new("sing")] });
        Require(land.Plan().Choice == "cloth", "A tie goes to the lower ID.");
        // Something that isn't worth its effort isn't picked.
        foreach (string id in new[] { "bread", "cloth", "songs", "mill" }) game.DefineLadder(new(id, id == "songs" ? 3 : 2) { Use = 5, Ways = [new("toil") { Effort = 5 }] });
        Require(land.Plan() is { Choice: null } && land.Plan().Steps.All(s => s is { State: "now", Score: 0 }), "Nobody works for nothing.");
    }

    /// <summary>Facilities, skills, and what queues asks for anyway.</summary>
    private static void CheckConditions(string directory)
    {
        using var land = new Land(directory, "conditions", [], ["base", "glass", "lens"]);
        var game = land.Game;
        land.Join("ada");
        land.Join("max", group: "south");
        land.Join("ned");
        land.Advance();
        game.DefineLadder(new("glass", 1) { Use = 20, Ways = [new("blow") { Facilities = ["oven"], Skills = [new("craft", 30)] }] });
        Require(land.Step("glass").Missing.Select(m => $"{m.Kind} {m.Id} {m.Have}/{m.Need}").SequenceEqual(["facility oven 0/1", "skill craft 0/30"]), $"Both are missing: {Text(land.Step("glass"))}.");
        game.SetStartingSkill(new("skill-max", land.Now, "max", "craft", 80, "host"));
        game.SetStartingSkill(new("skill-ada", land.Now, "ada", "craft", 29, "host"));
        game.DefineFacility(new("oven-south", land.Now, "south oven", "oven", AffiliationId: "south"));
        game.DefineFacility(new("oven-off", land.Now, "cold oven", "oven", AffiliationId: "north", Enabled: false));
        Require(land.Step("glass").Missing.Select(m => $"{m.Kind} {m.Have}/{m.Need}").SequenceEqual(["facility 0/1", "skill 29/30"]), $"What others have or what's switched off doesn't count: {Text(land.Step("glass"))}.");
        game.DefineFacility(new("oven-on", land.Now, "cold oven", "oven", AffiliationId: "north"));
        game.DefineLadder(new("glass", 2) { Use = 20, Ways = [new("blow") { Facilities = ["oven"], Skills = [new("craft", 29)] }] });
        Require(land.Plan() is { Choice: "glass", Score: 20 }, "Now they have both.");
        // A capability that queues ties to another one needs that one, too. One that's switched off is no aim.
        game.DefineCapability(new("tie", land.Now, "glass", ["base"]));
        Require(land.Step("glass") is { State: "blocked", Missing: [{ Kind: "capability", Id: "base" }] }, $"Queues asks for the base: {Text(land.Step("glass"))}.");
        game.DefineLadder(new("base", 1) { Ways = [new("lay")] });
        Require(land.Step("glass").State == "next" && land.Step("base") is { State: "now", Score: 10 }, "The base opens it.");
        land.Reach("base");
        Require(land.Plan().Choice == "glass", "The base is there.");
        game.DefineCapability(new("off", land.Now, "glass", ["base"], Active: false));
        Require(land.Plan().Steps.Length == 0, "Nobody works toward something that's switched off.");
        game.DefineLadder(new("lens", 1) { Use = 5 });
        Require(land.Step("lens") is { State: "blocked", WayId: null, Advice: null, Missing.Length: 0 }, "Without a way, there's none.");
        // A skill that nobody uses fades, even if nobody has told the skills what time it is.
        using var idle = new Land(directory, "idle", [], ["glass"]);
        idle.Join("ada");
        idle.Game.SetSkillRustPolicy(new("rust", 0, "craft", GraceTicks: 5, TicksPerDecay: 1, FloorMode: "none"));
        idle.Game.SetStartingSkill(new("skill", 0, "ada", "craft", 30, "host"));
        idle.Game.DefineLadder(new("glass", 1) { Use = 20, Ways = [new("blow") { Skills = [new("craft", 29)] }] });
        idle.Advance(4);
        Require(idle.Plan().Choice == "glass", $"It's too early to forget anything: {Text(idle.Step("glass"))}.");
        idle.Advance(20);
        Require(idle.Step("glass") is { State: "blocked", Missing: [{ Kind: "skill", Have: < 29 }] }, $"Ada is out of practice: {Text(idle.Step("glass"))}.");
    }

    /// <summary>Example: an ant hill between plants.</summary>
    private static void CheckAnts(string directory)
    {
        using var land = new Land(directory, "ants", [("thistle", 1), ("rose", 4)], ["larder", "aphids", "fungus"]);
        land.Put("thistle", "seeds", 300);
        land.Put("rose", "honeydew", 80);
        land.Game.DefineLadder(new("larder", 1) { Serves = Of(("food", 60)), Ways = [new("carry") { Supplies = [new("seeds", 100)], Distance = 2 }] });
        land.Game.DefineLadder(new("aphids", 1) { Serves = Of(("food", 90)), Ways = [new("herd") { Supplies = [new("honeydew", 50)], Distance = 2 }] });
        land.Game.DefineLadder(new("fungus", 1) { Serves = Of(("food", 200)), Ways = [new("farm") { Supplies = [new("leaves", 500)], Capabilities = ["larder"] }] });
        land.Join("a1", "thistle", "hill", food: 40);
        land.Join("a2", "camp", "hill", food: 0);
        land.Advance();
        Require(land.Plan("hill") is { Choice: "larder", Score: 46 } && land.Step("aphids", "hill").Advice is { Kind: "look", ActorId: "a2", SiteId: "rose" }, $"The ants fill the larder: {Text(land.Plan("hill"))}.");
        land.Join("a3", "rose", "hill", food: 20);
        land.Advance();
        Require(land.Plan("hill") is { Choice: "aphids", Score: 64 }, $"The rose has more to offer: {Text(land.Plan("hill"))}.");
    }

    /// <summary>Example: a company enters a new town.</summary>
    private static void CheckCompany(string directory)
    {
        using var land = new Land(directory, "company", [("harbor", 1), ("market", 2)], ["office", "shipping", "retail"]);
        land.Put("harbor", "berths", 1);
        land.Put("market", "customers", 900);
        land.Game.DefineLadder(new("office", 1) { Use = 10, Ways = [new("rent")] });
        land.Game.DefineLadder(new("shipping", 1) { Use = 500, Ways = [new("own fleet") { Capabilities = ["office"], Supplies = [new("berths", 3) { Trade = 200 }] }] });
        land.Game.DefineLadder(new("retail", 1) { Use = 300, Ways = [new("shop") { Capabilities = ["office"], Supplies = [new("customers", 500)] }] });
        land.Join("agent", "harbor", "acme");
        land.Join("clerk", "market", "acme");
        land.Join("boss", "camp", "acme");
        land.Advance();
        Require(land.Plan("acme") is { Choice: "office", Score: 160 } && land.Plan("acme").Reasons[0] is { Kind: "opens", Id: "retail" }, "The office comes first, because it leads to shops.");
        land.Reach("office", "acme");
        Require(land.Plan("acme") is { Choice: "retail" } && land.Step("shipping", "acme") is { State: "blocked", Advice.Kind: "trade", Missing: [{ Have: 1, Need: 3 }] }, "Berths can be bought.");
    }

    /// <summary>A refused call says why and changes nothing.</summary>
    private static void CheckRefusals(string directory)
    {
        using var land = new Land(directory, "refused", [("hills", 2)], ["a", "b"]);
        var game = land.Game;
        foreach (string change in new[] { "add", "retire" }) game.ReviseHabitat(new(++land.Map, change, "ruin"));
        land.Join("ada");
        land.Advance();
        Ladder good = new("a", 1) { Use = 5, Serves = Of(("food", 1), ("warmth", 2)), Leanings = Of(("x", 1), ("y", 2)),
            Ways = [new("w1") { Supplies = [new("ore", 1), new("tin", 2)], Capabilities = ["b"], Facilities = ["f1", "f2"], Skills = [new("s1", 1), new("s2", 1)] }, new("w2")] };
        Require(game.DefineLadder(good), "Setup");
        var way = good.Ways![0];
        Require(!game.DefineLadder(good with { Ways = [good.Ways[1], way with { Supplies = [new("tin", 2), new("ore", 1)], Facilities = ["f2", "f1"], Skills = [new("s2", 1), new("s1", 1)] }], Serves = Of(("warmth", 2), ("food", 1)) }), "Another order isn't a conflict.");
        game.Save();
        string before = SaveEdits.Read(land.Slot).ToJsonString();
        void Ladders(string expected, Ladder next) => Refused(expected, () => game.DefineLadder(next));
        Ladders("Conflicting ladder version.", good with { Use = 6 });
        Ladders("Expected the next ladder version.", good with { Version = 3 });
        Ladders("Expected the next ladder version.", new("b", 2));
        var next = good with { Version = 2 };
        Ladders("Define capability 'moon' first.", new("moon", 1));
        Ladders("Define capability 'moon' first.", next with { Ways = [way with { Capabilities = ["moon"] }] });
        Ladders("Unknown need 'sleep'.", next with { Serves = Of(("sleep", 1)) });
        Ladders("The points for needs can't be negative.", next with { Serves = Of(("food", -1)) });
        Ladders("A capability can't need itself.", next with { Ways = [way with { Capabilities = ["a"] }] });
        Ladders("A supply needs an amount from 1", next with { Ways = [way with { Supplies = [new("ore", 0)] }] });
        Ladders("A supply needs an amount from 1", next with { Ways = [way with { Supplies = [new("ore", 1) { Trade = -1 }] }] });
        Ladders("different supplies and skills", next with { Ways = [way with { Supplies = [new("ore", 1), new("ore", 2)] }] });
        Ladders("different supplies and skills", next with { Ways = [way with { Skills = [new("s", 1), new("s", 2)] }] });
        Ladders("different supplies and skills", next with { Ways = [way with { Supplies = [.. Enumerable.Range(0, 17).Select(i => new LadderSupply($"s{i}", 1))] }] });
        Ladders("A skill level goes from 1 to 1000.", next with { Ways = [way with { Skills = [new("s", 1_001)] }] });
        Ladders("Effort and distance go from 0", next with { Ways = [way with { Effort = -1 }] });
        Ladders("Effort and distance go from 0", next with { Ways = [way with { Distance = -1 }] });
        Ladders("Up to 16 different facilities are allowed.", next with { Ways = [way with { Facilities = ["f", "f"] }] });
        Ladders("up to 16 different ways", next with { Ways = [way, way] });
        Ladders("up to 16 different ways", next with { Ways = [.. Enumerable.Range(0, 17).Select(i => new LadderWay($"w{i}"))] });
        Ladders("up to 16 different ways", next with { Use = -1 });
        Ladders("effects of leanings", next with { Leanings = Enumerable.Range(0, 33).ToDictionary(i => $"x{i}", _ => 1) });
        Ladders("points for needs", next with { Serves = Enumerable.Range(0, 33).ToDictionary(i => $"n{i}", _ => 1) });
        void Plans(string expected, CapabilityPlanQuery q) => Refused(expected, () => game.PlanCapabilities(q));
        Plans("Unknown or retired site.", new("north", "moon"));
        Plans("Unknown or retired site.", new("north", "ruin"));
        Plans("Sure goes from 1 to 100", new("north", "camp", 0));
        Plans("Sure goes from 1 to 100", new("north", "camp", 101));
        Plans("Sure goes from 1 to 100", new("north", "camp") { Stay = -1 });
        game.Save();
        Require(SaveEdits.Read(land.Slot).ToJsonString() == before, "A refused call changed the world.");
        using (var fork = game.Fork(new ForkOptions(MaxOperations: 1)))
        {
            Require(Text(fork.PlanCapabilities(new("north", "camp"))) == Text(land.Plan()), "A trial copy gives another plan.");
            fork.DefineLadder(new("b", 1));
            string answer = "accepted";
            try { fork.DefineLadder(new("b", 2)); }
            catch (InvalidOperationException ex) { answer = ex.Message; }
            Require(answer != "accepted" && land.Plan().Steps.Length == 1, "A copy went over its budget, or changed the real world.");
        }
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior").CapabilityLadderVersion == 1, "Hosts can't tell that the engine has this.");
        using var bare = EngineSession.Connect(new(1, "bare", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), Path.Combine(directory, "ladder-bare.sim"));
        string missing = "accepted";
        try { bare.DefineLadder(new("a", 1)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { missing = ex.Message; }
        Require(missing.Contains("queues", StringComparison.Ordinal), $"Without queues: {missing}.");
    }

    /// <summary>The same save gives the same plan, and an edited one is refused.</summary>
    private static void CheckSaves(string directory, string? encoding)
    {
        using var land = new Land(directory, "saved", [("hills", 2), ("moor", 3)], ["a", "b"], encoding);
        land.Put("hills", "ore", 30);
        land.Join("ada", "hills", food: 30);
        land.Join("bob");
        land.Game.DefineLadder(new("a", 1) { Use = 5, Serves = Of(("food", 9)), Ways = [new("w1") { Supplies = [new("ore", 20)], Distance = 1 }, new("w2") { Skills = [new("s", 5)] }] });
        land.Game.DefineLadder(new("b", 1) { Use = 50, Ways = [new("w") { Supplies = [new("tin", 2)], Capabilities = ["a"] }] });
        land.Advance();
        land.Hear("bob", "moor", "tin", "9", 30);
        string before = Text(land.Plan());
        Require(before.Contains("\"look\"", StringComparison.Ordinal) && land.Plan().Choice == "a", $"Setup: {before}.");
        land.Reopen();
        Require(Text(land.Plan()) == before, $"Reopening changed the plan from {before} to {Text(land.Plan())}.");
        land.Game.Save();
        static JsonArray All(JsonObject x) => x["behavior"]!["ladders"]!.AsArray();
        void Edit(Action<JsonObject> edit) => land.Edited("Invalid behavior checkpoint.", edit);
        Edit(x => x["behavior"]!["ladders"] = new JsonArray());
        Edit(x => All(x).Add(All(x)[0]!.DeepClone()));
        Edit(x => All(x)[0]!["version"] = 0);
        Edit(x => All(x)[0]!["use"] = -1);
        Edit(x => All(x)[0]!["serves"] = new JsonObject { ["sleep"] = 1 });
        land.Edited("A row is empty.", x => All(x).Add(null));
        land.Edited("A row is empty.", x => All(x)[0]!["ways"]!.AsArray().Add(null));
        land.Edited("A saved ladder needs capability 'moon', which isn't defined.", x => All(x)[0]!["capabilityId"] = "moon");
        land.Edited("A saved ladder needs capability 'moon', which isn't defined.", x => All(x)[1]!["ways"]![0]!["capabilities"] = new JsonArray("moon"));
        Edit(x => { var ways = All(x)[0]!["ways"]!.AsArray(); var first = ways[0]!.DeepClone(); ways.RemoveAt(0); ways.Add(first); });
        // A capability can be switched off. The ladders that name it stay.
        using var off = new Land(directory, "off", [], ["a", "b", "c"], encoding);
        off.Join("ada");
        off.Game.DefineLadder(new("a", 1) { Use = 50, Ways = [new("w") { Capabilities = ["b"] }] });
        off.Game.DefineLadder(new("c", 1) { Use = 7, Ways = [new("w")] });
        off.Advance();
        foreach (string id in new[] { "b", "c" }) off.Game.DefineCapability(new($"off-{id}", off.Now, id, Active: false));
        before = Text(off.Plan());
        off.Reopen();
        Require(Text(off.Plan()) == before, $"With two switched off, reopening changed the plan from {before} to {Text(off.Plan())}.");
    }

    /// <summary>Without skills and network, nothing else reads the ladders before their own check does.</summary>
    private static void CheckFewModules(string directory)
    {
        var manifest = new HostManifest(1, "few", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "queues"]);
        string slot = Path.Combine(directory, "ladder-few.sim");
        using (var game = EngineSession.Connect(manifest, slot))
        {
            game.DefineCapability(new("cap-a", 0, "a"));
            game.DefineLadder(new("a", 1) { Use = 5, Ways = [new("w")] });
            game.Save();
        }
        static JsonArray All(JsonObject x) => x["behavior"]!["ladders"]!.AsArray();
        SaveEdits.Refuse(manifest, slot, "A row is empty.", x => All(x).Add(null));
        SaveEdits.Refuse(manifest, slot, "A row is empty.", x => All(x)[0]!["ways"]!.AsArray().Add(null));
        SaveEdits.Refuse(manifest, slot, "A saved ladder needs capability 'moon', which isn't defined.", x => All(x)[0]!["capabilityId"] = "moon");
        using var again = EngineSession.Connect(manifest, slot);
        Require(!again.DefineLadder(new("a", 1) { Use = 5, Ways = [new("w")] }), "The ladder is still there.");
    }

    /// <summary>A world without a ladder saves nothing of it.</summary>
    private static void CheckUnused(string directory)
    {
        using var land = new Land(directory, "unused", [("hills", 2)], ["a"]);
        land.Join("ada");
        land.Advance();
        land.Game.Save();
        Require(!SaveEdits.Read(land.Slot).ToJsonString().Contains("ladder", StringComparison.OrdinalIgnoreCase), "A world without a ladder saves one.");
    }
}
