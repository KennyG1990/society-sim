#nullable enable
using SocietySim.Hosting;

/// <summary>#795: somebody who already lives in the world gets a new need. They plan with it from then on, however far the game goes at once.</summary>
internal static class AddedNeedsContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        foreach (int step in new[] { 1, 3, 60 }) foreach (var (level, decay, eats) in new[] { (20, 0, 12), (60, 2, 21), (60, 0, -1), (100, 1, 69) })
        {
            // It bothers them below 40. The meal takes two ticks, if they start at once. If they see it coming, they set off a little before.
            var (first, log) = Life(level, decay, step); Require(first == eats, $"Level {level}, {decay} less per tick, steps of {step}: they eat at {first} instead of {eats}. {log}");
        }
        foreach (int step in new[] { 1, 7 }) { var (first, log) = Life(20, 0, step, free: true); Require(first == 12, $"Free time, steps of {step}: they eat at {first}. {log}"); }
        TogetherWithSomebody(); SomebodyWhosBusy(); BeforeTheyLiveThere(); Reopened(directory);
    }

    private static EngineSession Village(string? slot = null)
    {
        var game = EngineSession.Connect(new(1, "added", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot); game.DefineNeed(new("joy", 100, 0)); game.DefineResource(new("soup", 1_000)); game.DefineResource(new("song", 1_000));
        return game;
    }

    private static void Settle(EngineSession game, int decay, bool free = false, int joy = 100)
    {
        game.DefineNeed(new("food", 100, decay)); game.DefineAction(new("eat", 1, "soup", 1, 1, [new("food", 60)])); game.DefineAction(new("sing", 1, "song", 1, 6, [new("joy", 60)])); game.SupplyTarget(new("pot", "soup", 900, 1)); game.SupplyTarget(new("harp", "song", 900, 1));
        game.SetupAutonomy(new([new("home", ["kitchen"], ["harp"]), new("kitchen", ["home"], ["pot"])])); game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "joy", joy)); game.EnrollActor(new("ada", "home", 40) { Discretionary = free ? new(true, DwellTicks: 30) : null });
    }

    private static List<LifeEvent> To(EngineSession game, long until, int step)
    {
        var log = new List<LifeEvent>(); long batch = game.ReadAutonomy(new()).Batch;
        while (game.ReadAutonomy(new()).Tick is var now && now < until) { AdvanceResult done; do { done = game.AdvanceAutonomy(new(Math.Min(until, now + step), 512, ++batch)); log.AddRange(done.Events); } while (!done.CaughtUp); }
        return log;
    }

    private static (long First, string Log) Life(int level, int decay, int step, bool free = false)
    {
        using var game = Village(); Settle(game, decay, free); To(game, 10, step); Require(game.AddNeed(new("ada", "food", level)), "It's new."); Require(!game.AddNeed(new("ada", "food", level)), "It isn't new any more.");
        var log = To(game, 130, step); return (log.FirstOrDefault(e => e.Kind == "completed" && e.Step?.ActionId == "eat")?.Tick ?? -1, string.Join(" ", log.Select(e => $"{e.Kind}@{e.Tick}")));
    }

    // Two people spend their free time together, for as long as nothing else comes up. Then one of them gets a need that isn't bad yet but falls fast. They leave in time for it, in short steps and in one long one.
    private static void TogetherWithSomebody()
    {
        long At(int step)
        {
            using var game = Village(); Settle(game, 5, free: true); game.BindActor(new("bob", "bob", "person")); game.AddNeed(new("bob", "joy", 100)); game.EnrollActor(new("bob", "home", 40) { Discretionary = new(true, DwellTicks: 30) });
            To(game, 5, 1); game.AddNeed(new("ada", "food", 60)); return To(game, 65, step).First(e => e.ActorId == "ada" && e.Kind == "completed" && e.Step?.ActionId == "eat").Tick;
        }
        long shortly = At(1), atOnce = At(60); Require(shortly == atOnce && shortly <= 12, $"In short steps they eat at {shortly}, in a long one at {atOnce}.");
    }

    // In the middle of an action nothing is added. On the way it is, and they get where they were going first.
    private static void SomebodyWhosBusy()
    {
        using var game = Village(); Settle(game, 0, joy: 20); game.ReviseHabitat(new(1, "connect", "home", "kitchen", 5)); To(game, 2, 1); Require(game.ReadAutonomy(new("ada")).Actor!.Step?.ActionId == "sing", "She sings."); bool refused = false; try { game.AddNeed(new("ada", "food", 10)); } catch (InvalidOperationException) { refused = true; } catch (ArgumentException) { refused = true; }
        Require(refused, "Not in the middle of an action."); while (game.ReadAutonomy(new("ada")).Actor!.Step != null) To(game, game.ReadAutonomy(new()).Tick + 1, 1); game.DefineNeed(new("fun", 100, 0)); game.DefineAction(new("play", 1, "song", 1, 1, [new("fun", 60)])); game.AddNeed(new("ada", "food", 10)); while (game.ReadAutonomy(new("ada")).Actor!.Step?.Purpose is null or "act") To(game, game.ReadAutonomy(new()).Tick + 1, 1);
        long due = game.ReadAutonomy(new("ada")).Actor!.Step!.DueTick; game.AddNeed(new("ada", "fun", 10)); var log = To(game, 30, 1); Require(log[0].Kind == "arrived" && log[0].Tick == due && log.Any(e => e.Step?.ActionId == "play" && e.Kind == "completed") && log.Any(e => e.Step?.ActionId == "eat" && e.Kind == "completed"), string.Join(" ", log.Select(e => $"{e.Kind} {e.Step?.ActionId}@{e.Tick}")));
    }

    private static void BeforeTheyLiveThere()
    {
        using var game = Village(); game.DefineNeed(new("food", 100, 1)); game.BindActor(new("bob", "bob", "person")); Require(game.AddNeed(new("bob", "food", 10)), "Somebody without a home can have needs too.");
    }

    private static void Reopened(string directory)
    {
        string slot = Path.Combine(directory, "added-needs.sim"); string expected; using (var game = Village(slot: slot)) { Settle(game, 2); To(game, 10, 1); game.AddNeed(new("ada", "food", 60)); game.Save(); expected = Tell(To(game, 60, 50)); }
        using var again = Village(slot: slot); Require(Tell(To(again, 60, 1)) == expected, "The same happens after reopening."); static string Tell(List<LifeEvent> log) => string.Join(" ", log.Select(e => $"{e.Kind} {e.Step?.ActionId}@{e.Tick}"));
    }
}
