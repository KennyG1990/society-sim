#nullable enable
using SocietySim.Hosting;

/// <summary>#716: Somebody has left for good. The place where they were last seen isn't closed because of that.</summary>
internal static class GoneForGoodContract
{
    private const string Ada = "ada", Ben = "ben";

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { WhoeverIsGone, UntilTheyForget }) scene(directory);
        Console.WriteLine("PASS: #716 a place stays open when somebody has left for good");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    /// <summary>Two fires, a near one and a far one. Ben sits at the near one, and Ada goes to a fire in her free time.</summary>
    private static EngineSession Fires(string slot, int? likes, int retention, bool two = true)
    {
        var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", "network"]), slot);
        game.DefineNeed(new("calm", 100, 0));
        game.SetupAutonomy(new([new("home", ["near", "far"], []), new("near", ["home"], []) { Tags = ["fire"] }, new("far", ["home"], []) { Tags = two ? ["fire"] : null }], Retention: retention, Execution: "mixed"));
        int map = 0; foreach (var (to, ticks) in new[] { ("near", 2), ("far", 6) }) { game.ReviseHabitat(new(++map, "connect", "home", to, ticks)); game.ReviseHabitat(new(++map, "connect", to, "home", ticks)); }
        foreach (string who in new[] { Ada, Ben }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "calm", 100)); }
        Require(game.RecordLifecycle(new("came", 0, Ben, "arrive", HomeSite: "near")), "Setup: Ben lives here.");
        game.EnrollActor(new(Ben, "near")); game.EnrollActor(new(Ada, "home") { Discretionary = new(true, Cooldown: 6, DwellTicks: 6, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, AllowExplore: true, GatheringTags: ["fire"]) });
        if (likes is { } much) Require(game.RecordSocial(new("feels", 0, Ada, "bond", Ben) { Affinity = much }), "Setup: how she feels about him.");
        return game;
    }

    /// <summary>How long she's at each fire until then.</summary>
    private static (int Near, int Far) Until(EngineSession game, long until)
    {
        int near = 0, far = 0;
        for (var view = game.ReadAutonomy(new()); view.Tick < until; view = game.ReadAutonomy(new()))
        {
            game.AdvanceAutonomy(new(view.Tick + 1, 512, view.Batch + 1) { SessionId = game.ReadExecution(new()).SessionId });
            var ada = game.ReadAutonomy(new(Ada)).Actor!;
            if (ada.Step is { ActionId: null }) continue;
            if (ada.Place == "near") near++; else if (ada.Place == "far") far++;
        }
        return (near, far);
    }

    // There's only one fire, and somebody she can't stand was there. She stays away until she has forgotten that. Then she looks in again. If he's gone, she stays from then on.
    private static void UntilTheyForget(string directory)
    {
        foreach (bool gone in new[] { true, false })
        {
            using var game = Fires(Path.Combine(directory, $"forget-{gone}.sim"), -80, 150, two: false);
            Until(game, 20);
            if (gone) Require(game.RecordLifecycle(new("gone", 20, Ben, "death")), "Setup: Ben dies.");
            var soon = Until(game, 140); var later = Until(game, 600);
            Require(soon.Near == 0 && (gone ? later.Near > 100 : later.Near < 20), $"Gone {gone}: {soon}, and later {later}");
        }
    }

    // A friend, a stranger, and somebody she can't stand. She only stays away because of the last one, whether he's still there or not, because she doesn't know that he's gone.
    private static void WhoeverIsGone(string directory)
    {
        foreach (var (name, likes) in new (string, int?)[] { ("friend", 60), ("stranger", null), ("enemy", -80) }) foreach (int retention in new[] { 150, 5_000 }) foreach (string how in new[] { "stays", "leaves", "dies", "travels" })
        {
            using var game = Fires(Path.Combine(directory, $"gone-{name}-{retention}-{how}.sim"), likes, retention);
            var before = Until(game, 100);
            string session = game.ReadExecution(new()).SessionId;
            if (how == "leaves")
            {
                var ben = game.ReadExecution(new(Ben));
                Require(game.SetExecutor(new(session, Ben, "host", 1, ben.Batch, ben.Turns!.Value)) && game.RetireActor(new("camp", "gone", Ben, 1, 1, 100, "left", session)), "Setup: Ben leaves for good.");
            }
            if (how == "dies") Require(game.RecordLifecycle(new("gone", 100, Ben, "death")), "Setup: Ben dies.");
            if (how == "travels")
            {
                game.DefineSettlement(new("here", 100, "camp")); game.DefineSettlement(new("there", 100, "town")); game.DefineRoute(new("road", 100, "road", "camp", "town", LatencyTicks: 1, TravelTicks: 5_000));
                Require(game.DispatchCaravan(new("trip", 100, "trip", "road", "camp", "town", Ben)), "Setup: Ben is away on a long trip.");
            }
            var soon = Until(game, 200); var later = Until(game, 600);
            string all = $"{name}, remembers for {retention}, {how}: {before}, then {soon}, and later {later}";
            if (name == "enemy") Require(before is { Near: 0, Far: > 20 } && soon is { Near: 0, Far: > 20 }, all);
            else Require(before is { Near: > 30, Far: 0 } && soon is { Near: > 30, Far: 0 } && later is { Near: > 120, Far: 0 }, all);
        }
    }
}
