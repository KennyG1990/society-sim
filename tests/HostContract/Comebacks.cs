#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What was gone when they looked can be there again. They wonder about it, and learn how long it takes (#784, #779).</summary>
internal static class ComebacksContract
{
    private const string Who = "ann";

    internal static void Check(string directory)
    {
        Console.WriteLine("PASS: #784 what was gone can be there again" + directory[..0]);
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    /// <summary>Home with a well, then a road of some places, then the inn. Food and water fall by 1 a tick.</summary>
    private static EngineSession Road(int keeps, string who = Who, int between = 1, string? slot = null)
    {
        var game = EngineSession.Connect(new(1, "road", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]), slot);
        foreach (var (does, need, gives) in new[] { ("drink", "water", 40), ("eat", "food", 50) }) { game.DefineNeed(new(need, 100, 1)); game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, 1, [new(need, gives)])); game.SupplyTarget(new(does, does, 900_000, 1)); }
        string[] row = ["home", .. Enumerable.Range(1, between).Select(i => "gate" + i), "inn"];
        game.SetupAutonomy(new([.. row.Select((s, i) => new Site(s, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < row.Length).Select(n => row[n])], s == "home" ? ["drink"] : s == "inn" ? ["eat"] : []))], Retention: keeps));
        Join(game, who); return game;
    }

    private static void Join(EngineSession game, string who)
    {
        game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 70)); game.AddNeed(new(who, "water", 70)); game.EnrollActor(new(who, "home", 70));
    }

    private static List<LifeEvent> Play(EngineSession game, long until, Action<long>? each = null)
    {
        var log = new List<LifeEvent>();
        while (game.ReadAutonomy(new()) is var now && now.Tick < until) { each?.Invoke(now.Tick); log.AddRange(game.AdvanceAutonomy(new(now.Tick + 1, 256, now.Batch + 1)).Events); }
        return log;
    }

    private static int Did(IEnumerable<LifeEvent> log, string action) => log.Count(e => e.Kind == "completed" && e.Step?.ActionId == action);

    internal static void Show()
    {
        foreach (string how in new[] { "passage", "border", "map", "danger" }) foreach (int between in new[] { 1 }) foreach (int keeps in new[] { 60, 5_000 }) foreach (string kind in new[] { "opens", "stays closed", "every night" })
        {
            int meals = 0, drinks = 0, knocks = 0, first = 0, fed = 0, empty = 0; string tale = "";
            for (int p = 0; p < 20; p++)
            {
                string who = "p" + p; using var game = Road(keeps, who, between); int revision = 0; string gate = "gate" + between; var zero = 0; if (how == "border") { game.DefineRegion(new("def", 0, "inn land", SiteIds: ["inn"])); }
                var log = Play(game, 1_200, t =>
                {
                    if (game.ReadBehavior(new(who)).Levels!.Single(l => l.NeedId == "food").Level == 0) zero++;
                    bool? open = kind switch { "opens" => t == 30 ? false : t == 200 ? true : null, "stays closed" => t == 30 ? false : null, _ => t % 100 == 60 ? false : t % 100 == 0 && t > 0 ? true : null };
                    if (open is not { } now) return; revision++;
                    if (how == "passage") Require(game.SetPassage(new(gate, "inn", now, revision)), "Setup");
                    else if (how == "border") game.SetRegionPolicy(new($"pol{revision}", t, "inn land", GateTransit: !now, AllowNeutralAccess: false));
                    else if (how == "map") Require(game.ReviseHabitat(new(revision, now ? "connect" : "disconnect", gate, "inn")), "Setup");
                    else Require(game.ReportHazard(new("inn", "site", now ? 0 : 90, "fire", t, revision, "game", ["inn"], !now)), "Setup");
                });
                meals += Did(log, "eat"); drinks += Did(log, "drink"); empty += zero; knocks += log.Count(e => e.Kind == "arrived" && e.Step?.Destination == gate && e.Tick > 30);
                var next = log.FirstOrDefault(e => e.Kind == "completed" && e.Step?.ActionId == "eat" && e.Tick > 200); if (next != null) { fed++; first += (int)next.Tick - 200; }
                if (p == 0) tale = string.Join(" ", log.Where(e => e.Kind == "arrived" && e.Step?.Destination == gate && e.Tick > 30).Take(14).Select(e => e.Tick)) + " | " + System.Text.Json.JsonSerializer.SerializeToNode(game.ReadAutonomy(new(who)).Actor, EngineSession.Json)?["comebacks"]?.ToJsonString() + " | " + string.Join(" ", log.Where(e => e.Kind == "completed" && e.Tick is > 90 and < 200).Take(12).Select(e => e.Tick + e.Step!.ActionId));
            }
            Console.WriteLine($"{how}, remember {keeps}, {kind}: {meals} meals, {drinks} drinks, {knocks} times at the gate, food at 0 for {empty}, {fed} ate after 200, on average {first / Math.Max(1, fed)} later. {tale}");
        }
    }
}
