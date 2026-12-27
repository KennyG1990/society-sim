#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Whoever has set off for a roof in a storm gets there, also after a stop on the way (#495, #498). Fires alone work as they did before.</summary>
internal static partial class DangerOnTheWayContract
{
    private static string Arrivals(Land land, long from, int count) =>
        string.Join(" ", land.Log.Where(e => e.Kind == "arrived" && e.Tick > from).Take(count).Select(e => e.SiteId));

    private static void OnTheWayToARoof(string root)
    {
        string Slot() => Path.Combine(root, $"way-{Guid.NewGuid():N}.sim");
        const string Roads = "home-attic:30 attic-cabin:30";
        Land Set(string roads, string things, string execution, string pantries = "attic", string way = "attic")
        {
            var land = new Land(Slot(), roads, pantries: pantries, execution: execution, more: things);
            land.Change("shelter", "cabin");
            land.Learn(way, "cabin");
            land.Game.AddNeed(new(Me, "faith", 40));
            return land;
        }

        // They know a roof and set off for it. The storm is weaker by the time they come through the attic. They do something there. It's worth going home to pray in the weaker storm, too, but first they go on to the roof.
        foreach (var reason in Reasons.Where(r => r.Known && r.Name != "nap"))
            foreach (string execution in new[] { "sim", "host" }.Where(e => e == "host" || By(reason.Name) == "sim"))
                foreach (bool reopen in new[] { false, true })
                {
                    using var land = Set(Roads, "toy-attic altar-home", execution);
                    reason.Give(land);
                    long from = land.Now;
                    Storm(land, severity: 100);
                    land.To(from + 5);
                    Require(land.Mind is { Step: { Purpose: "shelter", Destination: "attic" }, Shelter: { TargetSiteId: "cabin", Worth: 20_000 } }, $"Setup: {reason.Name}: they've set off. {land}");
                    Storm(land, severity: reason.Name == "goal" ? 1 : 10, revision: 2);
                    Go(land, from + 200, reopen);
                    Require(reason.Reached(land) && Arrivals(land, from, 3) == "attic cabin attic" && land.Did("act", "home"), $"{execution}, {reason.Name}, reopened {reopen}: they go on after a stop. {land}");
                }

        // Again and again: strong for a while and weak for a while, and there's always something to do on the way. They get to the roof before they turn around, unless they know by then that it stays calm for long enough (#661).
        foreach (string execution in new[] { "sim", "host" })
        {
            using var land = Set("home-attic:5 attic-cabin:5", "toy-attic altar-home", execution, "");
            land.Game.AddNeed(new(Me, "joy", 40));
            long from = land.Now;
            for (int i = 0; i < 440; i++)
            {
                Storm(land, severity: i % 22 is >= 4 and < 17 ? 10 : 50, revision: i + 1);
                if (land.Mind.Place != "attic" && land.Level("joy") > 40) land.Lose("joy", 60);
                if (land.Mind.Place == "cabin" && land.Level("faith") > 40) land.Lose("faith", 60);
                land.To(land.Now + 1);
            }
            string[] turns = [.. land.Log.Where(e => e.Kind == "arrived" && e.Tick > from && e.SiteId != "attic").Select(e => e.SiteId!)];
            Require(turns.Length > 10 && turns[0] == "cabin" && land.Log.Count(e => e.Kind == "act" && e.SiteId == "attic") > 5, $"Setup: there's a lot to do. {land}");
            Require(turns.Zip(turns.Skip(1)).Count(t => t.First == t.Second) <= 1 && land.Did("act", "home"), $"{execution}: they turn around on the way to the roof. {string.Join(' ', turns)}");
        }

        // Two storms. They set off in the strong one, and it ends when they get to the attic.
        foreach (string when in new[] { "before", "answered", "asked", "reopened" })
        {
            using var land = Set(Roads, "altar-home", "host");
            long from = land.Now;
            Storm(land, "strong"); Storm(land, "weak", 10);
            land.To(from + 28);
            void End() => Storm(land, "strong", 0, 2, active: false);
            if (when == "before") End();
            for (int i = 0; i < 9 && !land.Mind.Waiting; i++) land.Log.AddRange(land.Game.AdvanceAutonomy(new(from + 30, 512, land.Game.ReadAutonomy(new()).Batch + 1)).Events);
            if (when == "asked") End();
            Require(land.Mind.Waiting, $"Setup: they get there. {land}");
            land.Game.RespondAutonomy(new(Me, land.Mind.Step!.Token, true));
            if (when is "answered" or "reopened") End();
            if (when == "reopened") land.Reopen();
            Require(when is "before" or "asked" || land.Mind is { Shelter: null, Looked: { Status: "seeking", TargetSiteId: "cabin", Worth: 10_000 } }, $"{when}: they know where they were going. {JsonSerializer.Serialize(land.Mind.Looked)}");
            land.To(from + 200);
            Require(Arrivals(land, from + 30, 2) == "cabin attic" && land.Did("act", "home"), $"One storm ends ({when}): they go on to the roof. {land}");
        }

        // How strong a fire is doesn't matter for that. Only the storm counts, as strong as it was when they set off.
        foreach (string execution in new[] { "sim", "host" })
            foreach (int fire in new[] { 0, 49, 50, 60, 100 })
            {
                using var town = Set("home-hall:30 hall-cabin:30 hall-barn:30", "altar-barn", execution, "", way: "hall");
                town.Learn("hall", "barn");
                if (town.Level("faith") > 40) town.Lose("faith", town.Level("faith") - 40);
                long from = town.Now;
                Storm(town);
                if (fire > 0) Burn(town, "fire", fire, null, "home");
                town.To(from + 5);
                Require(town.Mind.Shelter is { TargetSiteId: "cabin", Worth: 10_000 }, $"A fire of {fire}: they set off in a storm of 50. {JsonSerializer.Serialize(town.Mind.Shelter)}");
                Storm(town, severity: 10, revision: 2);
                town.To(from + 200);
                Require(Arrivals(town, from, 4) == "hall cabin hall barn" && town.Did("act", "barn"), $"{execution}, a fire of {fire}: first the roof, then the altar. {town}");
            }

        // On the way there's a roof by now. Under it, only the storm outside counts, and that's weak enough for them to go and pray.
        foreach (string execution in new[] { "sim", "host" })
        {
            using var town = Set("home-hall:30 hall-cabin:30 hall-barn:30", "altar-barn", execution, "", way: "hall");
            town.Learn("hall", "barn");
            if (town.Level("faith") > 40) town.Lose("faith", town.Level("faith") - 40);
            long from = town.Now;
            Storm(town);
            town.To(from + 5);
            Require(town.Mind.Shelter is { TargetSiteId: "cabin", Worth: 10_000 }, $"Setup: they've set off. {JsonSerializer.Serialize(town.Mind.Shelter)}");
            town.Change("shelter", "hall");
            Storm(town, severity: 10, revision: 2);
            town.To(from + 62);
            Require(town.Log.Single(e => e.Kind == "arrived" && e.SiteId == "barn").Tick == from + 60 && town.Did("act", "barn"), $"{execution}: from the new roof to the altar without waiting. {town}");
        }

        // If it gets stronger on the way, that counts from the next place on. A new storm starts afresh, even at the same tick.
        foreach (string execution in new[] { "sim", "host" })
            foreach (string what in new[] { "goes on", "grows", "a new one" })
            {
                using var land = Set("home-hall:30 hall-attic:30 attic-cabin:30", "altar-home", execution, way: "hall");
                long from = land.Now;
                Storm(land);
                land.To(from + 5);
                if (what == "grows") { Storm(land, severity: 100, revision: 2); land.To(from + 35); }
                if (what == "a new one") Storm(land, severity: 0, revision: 2, active: false);
                Storm(land, severity: 10, revision: 3);
                land.To(from + 40);
                Require(land.Mind.Shelter?.Worth == (what switch { "goes on" => 10_000, "grows" => 20_000, _ => null }), $"{what}: {JsonSerializer.Serialize(land.Mind.Shelter)}");
                land.To(from + 200);
                Require(Arrivals(land, from, 3) == (what == "a new one" ? "hall home hall" : "hall attic cabin"), $"{execution}, {what}: {land}");
            }

        // While they do something on the way, there's a new roof somewhere they don't know about. They go on to theirs. And something that's worth more than the storm was makes them give it up.
        foreach (string what in new[] { "a new roof", "two new roofs", "worth more" })
        {
            using var land = Set("home-attic:30 attic-cabin:30 attic-barn:60 barn-far:60", "toy-attic altar-home", "sim", "");
            land.Game.AddNeed(new(Me, "joy", 40));
            long from = land.Now;
            Storm(land, severity: 20);
            land.To(from + 5);
            // Before they get to the attic, there's a new roof as well. So they've looked nowhere since.
            if (what == "two new roofs") land.Change("shelter", "far");
            Storm(land, severity: 10, revision: 2);
            for (int i = 0; i < 40 && land.Mind.Looked == null; i++) land.To(land.Now + 1);
            Require(land.Mind is { Shelter: null, Step.ActionId: "play", Looked: { Status: "seeking", TargetSiteId: "cabin", Worth: 4_000 } on } && string.Join(' ', on.CheckedSites ?? []) == (what == "two new roofs" ? "" : "attic home"), $"Setup: they play on the way. {JsonSerializer.Serialize(land.Mind.Looked)} {land}");
            Broken(land);
            if (what != "worth more")
            {
                land.Change("shelter", "barn");
                Require(land.Mind.Looked is { Status: "seeking", TargetSiteId: "cabin", Worth: 4_000, CheckedSites: null, Roads: null }, $"They look everywhere again. {JsonSerializer.Serialize(land.Mind.Looked)}");
                land.Reopen();
                land.To(from + 80);
                Require(Arrivals(land, from, 2) == "attic cabin", $"They go on to the roof they know. {land}");
            }
            else
            {
                land.Commit("job", 100, "home");
                land.To(from + 40);
                Require(land.Mind is { Step.Destination: "home", Shelter: null, Looked: { Status: "blocked", TargetSiteId: null, Worth: null, CheckedSites: ["attic", "home"] } }, $"They've given it up. {JsonSerializer.Serialize(land.Mind.Looked)} {land}");
                land.Change("shelter", "barn");
                Require(land.Mind.Looked == null, $"With a new roof there's nothing left to know. {JsonSerializer.Serialize(land.Mind.Looked)}");
                land.Reopen();
            }
        }
    }

    private static void Broken(Land land)
    {
        static JsonNode Looked(JsonNode me) => me["looked"]!;
        foreach (long worth in new[] { 0L, -1, 20_001 })
            land.Damaged("Invalid worth of going on to shelter.", me => Looked(me)["worth"] = worth);
        land.Damaged("Invalid worth of going on to shelter.", me => { Looked(me)["status"] = "blocked"; Looked(me)["targetSiteId"] = null; Looked(me)["checkedSites"] ??= new JsonArray("attic"); });
        land.Damaged("Blocked shelter cannot specify a target site.", me => { Looked(me)["status"] = "blocked"; Looked(me)["worth"] = null; Looked(me)["checkedSites"] ??= new JsonArray("attic"); });
        land.Damaged("Seeking shelter requires a known valid target site.", me => Looked(me)["targetSiteId"] = "nowhere");
        land.Damaged("Seeking shelter requires a known valid target site.", me => Looked(me)["targetSiteId"] = null);
        land.Damaged("Invalid places where they have looked for shelter.", me => { Looked(me)["status"] = "sheltered"; Looked(me)["targetSiteId"] = "attic"; Looked(me)["worth"] = null; });
        land.Damaged("Invalid places where they have looked for shelter.", me => { Looked(me)["status"] = "blocked"; Looked(me)["targetSiteId"] = null; Looked(me)["worth"] = null; Looked(me)["checkedSites"] = null; });
    }

    // Only a fire. Where they have looked stays the same if it grows, but not if it spreads or goes out and starts again.
    private static void OnlyFires(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
            foreach (string what in new[] { "grows", "spreads", "again", "runs out", "grows at the stop" })
            {
                using var land = new Land(Path.Combine(root, $"fires-{Guid.NewGuid():N}.sim"), "home-hall:40 hall-yard:40 hall-shed:1", execution: execution);
                land.Learn("hall", "yard");
                long from = land.Now;
                void Fire(int severity, int revision, params string[] at) =>
                    Require(land.Game.ReportHazard(new("fire", "site", severity, "fire", land.Now, what == "runs out" && revision == 1 ? from + 9 : null, revision, "watch", at, severity > 0)), "Setup: a fire.");
                string Shown() => land.Mind.Shelter is { } s ? $"{s.Revision} {s.Status} {s.TargetSiteId} {string.Join(',', s.CheckedSites ?? [])} {s.Roads?.Length} {s.Worth}".TrimEnd() : "nothing";
                Fire(60, 1, "home", "hall");
                land.To(from + 10);
                if (what == "grows") Fire(70, 2, "hall", "home");
                if (what == "spreads") Fire(60, 2, "hall", "home", "shed");
                if (what == "runs out") Fire(60, 2, "hall", "home");
                if (what == "again") { Fire(0, 2, "hall", "home"); Fire(60, 3, "hall", "home"); }
                land.To(from + 12);
                Require(Shown() == $"{(what == "grows" ? 2 : 1)} seeking shed home", $"{execution}, {what}, on the way: {Shown()}");
                land.To(from + 40);
                if (what == "grows at the stop") Fire(70, 2, "hall", "home");
                land.To(from + 41);
                string there = what switch { "grows" => "2 seeking shed hall,home", "spreads" => "2 seeking yard hall", "again" => "3 seeking shed hall", "runs out" => "2 seeking shed hall", _ => "2 seeking shed hall,home" };
                string stop = execution == "host" || what == "spreads" ? there : $"{there[0]} sheltered shed";
                Require(Shown() == stop, $"{execution}, {what}, after the stop: {Shown()} instead of {stop}");
                Require(land.Mind.Looked == null, "A fire alone keeps no list.");
            }
    }

    // They've promised to work somewhere and don't know where. The only way on leads through a fire. They look there if the work is worth it to them. In a storm nobody looks around for work.
    private static void WorkPastTheFire(string directory)
    {
        foreach (var (what, severity, goes) in new[] { ("fire", 1, true), ("fire", 40, true), ("fire", 60, false), ("storm", 1, false) })
        {
            using var land = new Land(Path.Combine(directory, $"work-{what}-{severity}.sim"), "home-gate:1 gate-yard:2", pantries: "") { Danger = "gate" };
            land.Change("shelter", "home");
            land.Report(severity, 200, global: what == "storm");
            land.Commit("job", 100, "yard", ticks: 150);
            land.To(land.Now + 100);
            Require(goes == (land.Done("job") != null) && (goes || !land.Did("arrived", "gate")), $"A {what} of {severity}: {land}");
        }
    }
}
