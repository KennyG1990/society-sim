#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Whoever looks around on a map that they can't remember as a whole doesn't walk the same round for good (#559). They still know when they were at a place last.
/// </summary>
internal static class SameRoundContract
{
    private const string Who = "ann";
    private static readonly HostManifest World = new(1, "round", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        Around(Path.Combine(directory, "ring.sim"));
        for (int seed = 0; seed < 8; seed++) foreach (int places in new[] { 12, 40, 90 }) foreach (int retention in new[] { 20, 40, 100 })
            AnyMap(Path.Combine(directory, "map.sim"), seed, places, retention);
        AsBefore(Path.Combine(directory, "small.sim"));
        ALongLine(Path.Combine(directory, "line.sim"));
        NothingLeft(Path.Combine(directory, "nothing.sim"));
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Console.WriteLine("PASS: #559 nobody walks the same round for good while there's a place they haven't seen for longer");
    }

    /// <summary>One thirsty person, and a well somewhere. Roads are "a-b:3" in both directions or "a>b:3" in one.</summary>
    private static EngineSession Map(string? slot, string roads, string well, int retention, string start, HostManifest? world = null)
    {
        var game = EngineSession.Connect(world ?? World, slot);
        game.DefineNeed(new("water", 100, 1)); game.DefineResource(new("water", 1_000_000)); game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)])); game.SupplyTarget(new("well", "water", 900_000, 1));
        var ways = roads.Split(' ').SelectMany(r => { string[] p = r.Split('-', '>', ':'); return r.Contains('>') ? new[] { (From: p[0], To: p[1], Ticks: int.Parse(p[2])) } : [(p[0], p[1], int.Parse(p[2])), (p[1], p[0], int.Parse(p[2]))]; }).ToArray();
        game.SetupAutonomy(new([.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct().Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], p == well ? ["well"] : []))], Retention: retention));
        int revision = 0;
        foreach (var w in ways.Where(w => w.Ticks > 1)) game.ReviseHabitat(new(++revision, "connect", w.From, w.To, w.Ticks));
        game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, start));
        return game;
    }

    private static Mind Ann(EngineSession game) => game.ReadAutonomy(new(Who)).Actor!;

    private static LifeEvent[] To(EngineSession game, long until)
    {
        var log = new List<LifeEvent>();
        for (var now = game.ReadAutonomy(new()); now.Tick < until; now = game.ReadAutonomy(new())) log.AddRange(game.AdvanceAutonomy(new(until, 512, now.Batch + 1)).Events);
        return [.. log];
    }

    private static string Walk(IEnumerable<LifeEvent> log) => string.Join(" ", log.Where(e => e.Kind is "arrived" or "act").Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));

    // Six places in a ring, and they remember four ticks. The next one is always one tick away and forgotten. The well is three ticks away from the first.
    private static void Around(string slot)
    {
        const string Ring = "a-b:1 b-c:1 c-d:1 d-e:1 e-f:1 f-a:1 a-well:3";
        using var game = Map(null, Ring, "well", 4, "b");
        var log = To(game, 400);
        long first = log.FirstOrDefault(e => e.Kind == "act")?.Tick ?? -1;
        // What a game gets to see is a copy. Writing into it changes nothing.
        string before = JsonSerializer.Serialize(Ann(game));
        Array.Fill(Ann(game).Faded!, new("a", 1));
        Require(JsonSerializer.Serialize(Ann(game)) == before, "The game has changed what she remembers.");
        Require(first is > 6 and < 120, $"They go around a few times, and then to the well: {Walk(log)}");
        Require(log.TakeWhile(e => e.Kind != "act").Count(e => e.Kind == "arrived" && e.SiteId == "a") > 1, $"Setup: they pass the way to the well at least once: {Walk(log)}");
        // The same with each kind of save, opened again in every tick.
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            var world = World with { CheckpointEncoding = encoding };
            var saved = Map(slot + encoding, Ring, "well", 4, "b", world);
            var again = new List<LifeEvent>();
            for (long tick = 1; tick <= 400; tick++) { again.AddRange(To(saved, tick)); saved.Save(); saved.Dispose(); saved = EngineSession.Connect(world, slot + encoding); }
            Require(Walk(again) == Walk(log) && JsonSerializer.Serialize(Ann(saved)) == JsonSerializer.Serialize(Ann(game)), $"{encoding}: the save has all of it.");
            saved.Dispose();
        }
    }

    // Any map, with roads of up to four ticks and some that only go one way. They find the well, and don't walk to and fro between two places.
    private static void AnyMap(string slot, int seed, int places, int retention)
    {
        var random = new Random(seed * 1_000 + places);
        // Names say nothing about where a place is.
        string[] names = [.. Enumerable.Range(0, places).Select(i => $"p{i:D2}").OrderBy(_ => random.Next())];
        var roads = new List<string>();
        for (int i = 1; i < places; i++) roads.Add($"{names[random.Next(Math.Max(0, i - 6), i)]}-{names[i]}:{random.Next(1, 5)}");
        for (int i = 0; i < places / 4; i++)
        {
            int from = random.Next(places), to = random.Next(places);
            if (from != to && !roads.Any(r => r.StartsWith($"{names[from]}-{names[to]}:") || r.StartsWith($"{names[to]}-{names[from]}:") || r.StartsWith($"{names[from]}>{names[to]}:"))) roads.Add($"{names[from]}>{names[to]}:{random.Next(1, 5)}");
        }
        using var game = Map(null, string.Join(" ", roads), names[random.Next(places / 2, places)], retention, names[0]);
        var log = To(game, 2_500);
        string where = $"Map {seed} with {places} places, retention {retention}";
        Require(log.Any(e => e.Kind == "act"), $"{where}: they never find the well.");
        // Without having done anything in between.
        var walk = new List<string>();
        int turns = 0;
        foreach (var e in log)
        {
            if (e.Kind == "act") walk.Clear();
            if (e.Kind != "arrived") continue;
            walk.Add(e.SiteId!);
            turns = walk.Count > 2 && walk[^1] == walk[^3] ? turns + 1 : 0;
            Require(turns < 5, $"{where}: they walk to and fro. {string.Join(" ", walk.TakeLast(12))}");
        }
        Require((Ann(game).Faded ?? []).All(p => Ann(game).Sightings.All(s => s.SiteId != p.SiteId)), $"{where}: what they remember isn't forgotten.");
    }

    // They can remember all of it, so nothing is any different: always the nearest one, and nothing more in the save.
    private static void AsBefore(string slot)
    {
        using var game = Map(slot, "home-c:1 home-b:2 home-a:3 c-far:9", "far", 100, "home");
        Require(Walk(To(game, 40)) is var walk && walk.StartsWith("1>c 2>home 4>b 6>home 9>a 12>home 13>c 22>far 22:drink"), $"The nearest one first: {walk}");
        game.Save();
        Require(Ann(game).Faded == null && !File.ReadAllText(slot).Contains("faded"), "There's nothing about it in the save.");
    }

    // 300 places in a row, and they forget each at once. They keep the last 256 that they've seen, the newest first.
    private static void ALongLine(string slot)
    {
        using var game = Map(slot, string.Join(" ", Enumerable.Range(0, 299).Select(i => $"p{i:D3}-p{i + 1:D3}:1")), "p299", 1, "p000");
        To(game, 200);
        int at = int.Parse(Ann(game).Place[1..]);
        string P(int i) => $"p{i:D3}";
        Require(at > 190 && Ann(game).Faded is { } some && some.Length == at && some[0].SiteId == P(at - 1) && some[^1].SiteId == P(0) && some[0].Tick > some[1].Tick, $"{at} places: {Ann(game).Faded?.Length}");
        To(game, 290);
        at = int.Parse(Ann(game).Place[1..]);
        Require(at > 280 && Ann(game).Faded is { Length: 256 } full && full[0].SiteId == P(at - 1) && full[^1].SiteId == P(at - 256), $"The last 256 before {at}: {Ann(game).Faded?.Length}");
    }

    // Three places in a row. They've forgotten the first one when they get back to it, and nothing else. Then there's nothing left to keep.
    private static void NothingLeft(string slot)
    {
        using (var game = Map(slot, "a-b:1 b-c:1", "", 3, "a"))
        {
            To(game, 3);
            Require(Ann(game).Faded is [{ SiteId: "a", Tick: 0 }], $"Setup: they've forgotten the first: {JsonSerializer.Serialize(Ann(game).Faded)}");
            To(game, 4);
            Require(Ann(game) is { Place: "a", Faded: null }, "They've seen all three.");
            game.Save();
        }
        EngineSession.Connect(World, slot).Dispose();
    }

    private static void BrokenSaves(string slot)
    {
        using (var game = Map(slot, "a-b:1 b-c:1 c-d:1 d-e:1 e-f:1 f-a:1 a-well:3", "well", 4, "b"))
        {
            To(game, 9);
            Require(Ann(game).Faded is { Length: > 1 }, "Setup: they've forgotten some.");
            game.Save();
        }
        void Broken(Action<JsonArray, JsonObject> edit, string why = "Invalid forgotten places.") => SaveEdits.Refuse(World, slot, why, save =>
        {
            var mind = save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject();
            edit(mind["faded"]!.AsArray(), mind);
        });
        Broken((faded, _) => faded.Clear());
        Broken((faded, _) => faded[0] = null, "A row is empty.");
        Broken((faded, _) => faded[0]!["siteId"] = "nowhere");
        Broken((faded, mind) => faded[0]!["siteId"] = (string)mind["place"]!);
        Broken((faded, _) => faded[0]!["tick"] = 10);
        Broken((faded, _) => faded[^1]!["tick"] = -1);
        Broken((faded, _) => faded[1]!["siteId"] = (string)faded[0]!["siteId"]!);
        Broken((faded, _) => { var first = faded[0]!.DeepClone(); faded.RemoveAt(0); faded.Add(first); });
        SaveEdits.Open(World, slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject().Remove("faded"));
    }
}
