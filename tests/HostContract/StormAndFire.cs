#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What people do in a storm while there are fires, too, and what they do in fires without a storm (#495, #498).</summary>
internal static partial class DangerOnTheWayContract
{
    private static void Burn(Land land, string id, int severity, int? lasts, params string[] places) =>
        Require(land.Game.ReportHazard(new(id, "site", severity, "fire", land.Now, land.Now + lasts, 1, "watch", places)), $"Setup: {id}.");

    private static void StormAndFire(string root)
    {
        string Slot() => Path.Combine(root, $"both-{Guid.NewGuid():N}.sim");
        // The only way to the cabin leads through a house that burns. They leave the house for somewhere else, and by then they'd have forgotten its roads.
        foreach (string roads in new[] { "home-house:120 house-cabin:130", "home-hall:1 hall-house:101 house-cabin:103" })
            foreach (string execution in new[] { "sim", "host" })
                foreach (bool reopen in new[] { false, true })
                {
                    using var land = new Land(Slot(), roads, start: "house", execution: execution, retention: 100);
                    land.Change("shelter", "house");
                    land.Change("shelter", "cabin");
                    long from = land.Now;
                    Storm(land);
                    Burn(land, "fire", 60, null, "house");
                    Go(land, from + 1, reopen);
                    Require(land.Mind.Shelter is { Status: "seeking", CheckedSites.Length: 0, Roads: null }, $"A roof that burns isn't on the list. {JsonSerializer.Serialize(land.Mind.Shelter)}");
                    for (int i = 0; i < 300 && land.Mind.Shelter?.Roads == null; i++) land.To(land.Now + 1);
                    Require(land.Mind.Shelter?.Roads is [{ SiteId: "house", Sheltered: true }], $"They keep the roads at the house. {JsonSerializer.Serialize(land.Mind.Shelter)}");
                    land.Damaged("Invalid roads on the way to shelter.", me => me["shelter"]!["roads"]![0]!["sheltered"] = false);
                    land.Damaged("Invalid roads on the way to shelter.", me => me["shelter"]!["roads"]![0]!.AsObject().Remove("sheltered"));
                    Go(land, from + 420, reopen);
                    Roof(land, "cabin", $"{execution}, reopened {reopen}, {roads}");
                }

        // They're on the way to a roof they know, and the storm is weaker by now. Whatever they can do where they are, they do first. Then they go on.
        foreach (var reason in Reasons.Where(r => r.Known && r.Name != "nap"))
            foreach (string execution in new[] { "sim", "host" }.Where(e => e == "host" || By(reason.Name) == "sim"))
            {
                using var land = new Land(Slot(), "home-attic:30 attic-cabin:30", pantries: "home attic", execution: execution, more: "toy-attic toy-home");
                land.Change("shelter", "cabin");
                land.Learn("attic", "cabin");
                reason.Give(land);
                Storm(land, severity: 100);
                long from = land.Now;
                land.To(from + 5);
                Require(land.Mind is { Step: { Purpose: "shelter", Destination: "attic" }, Shelter.TargetSiteId: "cabin" }, $"Setup: {reason.Name}: they've set off. {land}");
                Storm(land, severity: reason.Name == "goal" ? 1 : 10, revision: 2);
                land.To(from + 100);
                Require(reason.Reached(land) && land.Log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["attic", "cabin"]), $"{execution}, {reason.Name}: they do it on the way. {land}");
            }
        // A goal with several steps. If all of them are right here, they do them on the way. If one of them is back home, all of them have to wait.
        foreach (var (things, here) in new[] { ("leaf-attic altar-attic", true), ("leaf-home altar-attic", false), ("leaf-attic altar-home", false) })
            foreach (int parts in new[] { 1, 2 })
            {
                using var land = new Land(Slot(), "home-attic:30 attic-cabin:30", pantries: "", more: things);
                land.Change("shelter", "cabin");
                land.Learn("attic", "cabin");
                land.Game.DefineNeed(new("thread", 10, 0));
                land.Game.DefineAction(new("spin", 1, "leaf", 1, 1, [new("thread", 10 / parts)]));
                land.Game.DefineAction(new("sew", 1, "altar", 1, 1, [new("thread", parts == 1 ? -5 : -10), new("joy", 30)]));
                land.Game.AddNeed(new(Me, "thread", 0));
                land.Game.AddNeed(new(Me, "joy", 40));
                Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 4_000, Budget: 512) { Rivals = [new("pay", land.Now + 4_000)] }), "Setup: a goal.");
                Storm(land, severity: 100);
                long from = land.Now;
                land.To(from + 5);
                Require(land.Mind.Step is { Purpose: "shelter", Destination: "attic" }, $"Setup: they've set off. {land}");
                Storm(land, severity: 5, revision: 2);
                land.To(from + 70);
                var until = land.Log.TakeWhile(e => !(e.Kind == "arrived" && e.SiteId == "cabin")).ToArray();
                Require(until.Length < land.Log.Count && until.Where(e => e.Kind == "arrived").Select(e => e.SiteId).SequenceEqual(["attic"]) && until.Count(e => e.Kind == "act") is var acts && (here ? acts >= 1 + parts : acts == 0),
                    $"{things}, {parts}: they do all of it on the way or nothing. {land}");
            }

        // The danger right where they are is what counts for that: a fire, and the storm only if there's no roof.
        foreach (var (roof, fire, weak, eats) in new[] { (false, 60, 10, false), (false, 5, 10, true), (true, 5, 20, true), (true, 60, 20, false), (false, 5, 20, false) })
        {
            using var land = new Land(Slot(), "home-hall:30 hall-cabin:30", pantries: "hall");
            land.Change("shelter", "cabin");
            land.Learn("hall", "cabin");
            if (roof) land.Change("shelter", "hall");
            land.Lose("food", 60);
            Storm(land, severity: 100);
            Burn(land, "fire", fire, null, "hall");
            long from = land.Now;
            land.To(from + 5);
            Require(land.Mind is { Step.Purpose: "shelter", Shelter.TargetSiteId: "cabin" }, $"Setup: they've set off. {land}");
            Storm(land, severity: weak, revision: 2);
            land.To(from + 63);
            Require(land.Did("arrived", "cabin") && land.Did("act", "hall") == eats, $"A roof {roof}, a fire of {fire}, a storm of {weak}: {land}");
        }

        // What would take them somewhere else has to wait. A loan's status says so, too.
        using (var land = new Land(Slot(), "home-hall:30 hall-cabin:30 hall-attic:1", execution: "host"))
        {
            land.Change("shelter", "cabin");
            land.Learn("hall", "attic", "cabin");
            Loan(land);
            Storm(land, severity: 100);
            long from = land.Now;
            AssetView Kit() => land.Game.AssetStatus(new("kit")).Assets.Single();
            land.To(from + 5);
            Require(land.Mind.Step is { Purpose: "shelter" } && Kit() is { Recommendation: "requestHandoff", Blocker: "hazard" }, $"Setup: they've set off. {Kit()} {land}");
            Storm(land, severity: 10, revision: 2);
            Require(Kit() is { Recommendation: "requestHandoff", Blocker: "hazard" }, $"They go to the cabin first. {Kit()}");
            land.To(from + 31);
            Require(land.Mind.Step is { Purpose: "shelter", Destination: "cabin" }, $"They go on to the cabin. {land}");
            land.To(from + 62);
            Require(land.Mind.Place == "cabin" && Kit() is { Recommendation: "return", Blocker: null }, $"From the cabin it's worth the weak storm. {Kit()} {land}");
            land.To(from + 100);
            Require(land.Did("returnAsset", "attic"), $"And then they bring it back. {land}");
        }

        // Only a storm holds them to where they go for a roof. A fire doesn't, even if there's a weak storm as well, and neither does a storm that's over. Without a storm they keep nothing about roads.
        foreach (string execution in new[] { "sim", "host" })
            foreach (string storm in new[] { "none", "over", "weak" })
            {
                using var land = new Land(Slot(), "home-hall:5 hall-yard:40 hall-barn:1", pantries: "barn", execution: execution);
                if (storm == "weak") land.Change("shelter", "home");
                land.Change("shelter", "yard");
                land.Learn("yard", "barn");
                land.Lose("food", 60);
                long from = land.Now;
                if (storm == "over") Storm(land, severity: 60, lasts: 3); else Burn(land, "fire", 60, null, "home");
                if (storm == "weak") Storm(land, severity: 10);
                Burn(land, "smoke", 10, null, "hall", "barn");
                land.To(from + 1);
                Require(land.Mind is { Step: { Purpose: "shelter", Destination: "hall" }, Shelter.TargetSiteId: "yard" }, $"Setup: they flee to the yard. {land}");
                land.To(from + 8);
                Require(land.Did("act", "barn"), $"{execution}, storm: {storm}: a meal next to the way. {land}");
            }
        foreach (string execution in new[] { "sim", "host" })
        foreach (bool roof in new[] { false, true })
        {
            using var land = new Land(Slot(), "home-hall:120 hall-yard:5", retention: 100, execution: execution);
            if (roof) land.Change("shelter", "home");
            Burn(land, "fire", 60, null, "home");
            land.To(land.Now + 60);
            Burn(land, "smoke", 5, null, "hall");
            for (int i = 0; i < 62; i++)
            {
                land.To(land.Now + 1);
                Require(land.Mind is { Shelter.Roads: null, Looked: null }, $"{execution}: they keep roads though there's no storm. {JsonSerializer.Serialize(land.Mind.Shelter)}");
            }
            Require(land.Mind is { Place: "hall", Shelter: { ConditionId: "smoke", Status: "seeking", Roads: null } shelter } && shelter.CheckedSites!.SequenceEqual(["hall", "home"]), $"Fires without a storm: {JsonSerializer.Serialize(land.Mind.Shelter)}");
        }

        // On the way out of a burning house, the fire goes out. By then they'd have forgotten that the house has a roof. They go back there, and don't look at a place nearby that they don't know.
        using (var land = new Land(Slot(), "home-house:120 home-hut:5", start: "house", retention: 100))
        {
            land.Change("shelter", "house");
            Storm(land);
            Burn(land, "fire", 60, 110, "house");
            for (int i = 0; i < 125 && land.Mind.Place != "home"; i++) land.To(land.Now + 1);
            land.To(land.Now + 1);
            Require(land.Mind is { Place: "home", Step.Destination: "house", Shelter: { TargetSiteId: "house", Status: "seeking" } }, $"They know a roof: {JsonSerializer.Serialize(land.Mind.Shelter)} {land}");
        }

        // Work at a place they know no way to. They can't know that it's safe there right now, and it burns here. So they only take it if it's worth that, or once the fires are out.
        foreach (var (severity, dares) in new[] { (5, true), (100, false) })
        {
            using var land = new Land(Slot(), "home-hall:5 hall-attic:5", pantries: "", execution: "host");
            Require(land.Mind.Sightings.All(x => x.SiteId != "attic"), "Setup: they don't know the attic.");
            Burn(land, "fire", severity, 40, "home", "hall");
            Ticket(land);
            land.To(land.Now + 30);
            Require(land.Ticket == "claimed" == dares, $"Fires of {severity}, the ticket: {land.Ticket}. {land}");
            land.To(land.Now + 40);
            Require(land.Ticket != "open", $"Fires of {severity} are out, the ticket: {land.Ticket}. {land}");
        }

        // A roof behind the hall and bread at home. The storm is strong when they're at home and weak when they're in the hall. So they go back for the
        // bread, but they know by then that the hall has no roof.
        foreach (string execution in new[] { "sim", "host" })
            foreach (int road in new[] { 2, 5 })
                foreach (int first in new[] { 0, 1 })
                {
                    using var land = new Land(Slot(), $"home-hall:{road} hall-cabin:1", pantries: "home", execution: execution, retention: 100);
                    land.Change("shelter", "cabin");
                    land.Lose("food", 60);
                    long from = land.Now;
                    for (int i = 0; i < 6 * road && !land.Did("arrived", "cabin"); i++)
                    {
                        Storm(land, severity: (i + first) / road % 2 == 0 ? 50 : 10, revision: i + 1);
                        land.To(land.Now + 1);
                    }
                    Require(land.Did("arrived", "cabin"), $"{execution}, a road of {road}, {first}: they get to the cabin. {Walks(land, from)}");
                }

        // Before, a roof that burned was on the list as well, and nothing said that it has one. Such a save opens, and when the fire is out they go back in.
        using (var land = new Land(Slot(), "home-hall:40 hall-yard:40", retention: 100))
        {
            land.Change("shelter", "home");
            Storm(land);
            Burn(land, "fire", 60, 120, "home");
            land.To(land.Now + 105);
            Storm(land, severity: 45, revision: 2);
            land.To(land.Now + 5);
            Require(land.Mind is { Place: "yard", Shelter: { Status: "blocked", CheckedSites.Length: 2 } }, $"Setup: they've looked everywhere. {JsonSerializer.Serialize(land.Mind.Shelter)} {land}");
            land.Older(me =>
            {
                me["shelter"]!["checkedSites"]!.AsArray().Insert(1, "home");
                Require(me["shelter"]!.AsObject().Remove("roads"), "Setup: they've kept the roads at home.");
            }, game =>
            {
                for (int i = 0; i < 200; i++) game.AdvanceAutonomy(new(game.ReadAutonomy(new()).Tick + 1, 512, game.ReadAutonomy(new()).Batch + 1));
                var me = game.ReadAutonomy(new(Me)).Actor!;
                Require(me is { Place: "home", Shelter.Status: "sheltered" }, $"They stay outside their own roof: {me.Place}, {JsonSerializer.Serialize(me.Shelter)}");
            });
        }

        // Nobody can change where they have looked through what they read.
        using (var land = new Land(Slot(), "home-hall:1 hall-barn:60 barn-mill:60 mill-well:60", pantries: "mill", retention: 100))
        {
            Storm(land, severity: 20);
            land.To(land.Now + 185);
            static void Scribble(ShelterState? shelter)
            {
                shelter!.CheckedSites![0] = "nowhere";
                shelter.Roads![0].Exits[0] = "nowhere";
                shelter.Roads[0].Costs![0] = new("nowhere", 9);
                shelter.Roads[0] = new("nowhere", []);
            }
            ShelterState? Batch() => land.Game.ReadAutonomyStatuses(new(ActorIds: [Me])).Actors.Single().Shelter;
            string before = JsonSerializer.Serialize(land.Mind.Shelter);
            Require(land.Mind.Shelter is { CheckedSites.Length: 5, Roads.Length: > 1 } && JsonSerializer.Serialize(Batch()) == before, $"Setup: a list. {before}");
            Scribble(land.Mind.Shelter);
            Scribble(Batch());
            Require(JsonSerializer.Serialize(land.Mind.Shelter) == before, "They read their own list.");
            land.Lose("food", 90);
            land.To(land.Now + 2);
            before = JsonSerializer.Serialize(land.Mind.Looked);
            Require(land.Mind.Looked is { CheckedSites.Length: 5, Roads.Length: > 1 }, $"Setup: they're on the way to a meal. {before} {land}");
            Scribble(land.Mind.Looked);
            Require(JsonSerializer.Serialize(land.Mind.Looked) == before, "They read their own list from before.");
        }
    }
}
