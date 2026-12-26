#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>What counts as something they found themselves while they were looking for it, and what doesn't (#559, PR 619).</summary>
internal static class FoundHereContract
{
    private const string Ann = "ann", Bob = "bob";

    public static void Check(string directory)
    {
        AShortRest();
        BothLeave();
        NoRestAtAll();
        HalfAMeal();
        GiftsLater();
        SomebodyElse();
        Console.WriteLine("PASS: #559 only what somebody has just done themselves counts as found");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    /// <summary>Two people in a village with an inn and a stall. The game carries everything out, and nobody gets in anywhere before the test says so.</summary>
    private sealed class Village : IDisposable
    {
        internal EngineSession Game { get; } = EngineSession.Connect(new(1, "village", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        private int reports;
        private readonly List<string> living = [];
        internal void Enroll(string who, string home) { Game.EnrollActor(new(who, home)); living.Add(who); }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Of(string who) => Game.ReadAutonomy(new(who)).Actor!;

        internal Village(bool feast = true, int stew = 500)
        {
            Game.DefineNeed(new("rest", 100, 0)); Game.DefineNeed(new("food", 100, 0));
            Game.DefineResource(new("stew", 1_000)); Game.DefineResource(new("sofa", 1_000)); Game.DefineResource(new("feast", 1_000));
            Game.DefineAction(new("eat", 1, "stew", 4, 4, [new("food", 40)]) { Divisible = true }); Game.DefineAction(new("nap", 1, "sofa", 1, 1, [new("rest", 100)])); Game.DefineAction(new("dine", 1, "feast", 1, 1, [new("food", 100)]));
            foreach (string thing in new[] { "stew", "sofa", "feast" }) Game.SupplyTarget(new(thing, thing, thing == "stew" ? stew : 500, 1));
            Game.SetupAutonomy(new([new("far", ["home"], feast ? ["sofa", "feast"] : ["sofa"]), new("home", ["far", "inn", "stall"], []), new("inn", ["home"], []), new("stall", ["home"], ["stew"])], Execution: "host", Retention: 1_000));
            Game.ReviseHabitat(new(1, "connect", "home", "far", 9)); Game.ReviseHabitat(new(2, "connect", "far", "home", 9));
            Game.DefineSustainedActivity(new("sleep", 1, "inn", 1, 1, 50, [new("rest", 20)], StopThreshold: 95, SafeToInterruptBeforeMin: true));
            foreach (string who in new[] { Ann, Bob }) { Game.BindActor(new(who, who, "person")); Game.AddNeed(new(who, "rest", 100)); Game.AddNeed(new(who, "food", 100)); }
        }

        internal void Set(string who, string need, int to)
        {
            int level = Game.ReadBehavior(new(who)).Levels!.Single(l => l.NeedId == need).Level;
            if (level != to) Require(Game.ReportNeedDelta(new("village", $"r{reports++}", who, need, to - level, Now, "guild", "set")), "Setup: a need.");
        }
        internal void Next() => Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1));
        internal SustainedActivityDecision? Stay(string who) => Game.SustainedActivityStatus(new(who)).Active.SingleOrDefault();
        internal void Report(string who, string phase)
        {
            var stay = Stay(who)!;
            Game.ReportSustainedActivity(new("village", $"r{reports++}", who, stay.OccurrenceId, stay.ActivityId, phase, Now, Elapsed: phase is "entered" or "entryDenied" ? 0 : (int)(Now - stay.StartedAt), SafeInterrupt: true));
        }
        /// <summary>They walk wherever they want to until this is true.</summary>
        internal void Until(string who, Func<bool> done)
        {
            for (int i = 0; i < 60 && !done(); i++)
            {
                foreach (string p in living) if (Game.ReadAutonomy(new(p)).Actor is { Waiting: true, Step: { ActionId: null } step }) Game.RespondAutonomy(new(p, step.Token, true));
                if (!done()) Next();
            }
            Require(done(), $"Setup: {who} never gets that far. {JsonSerializer.Serialize(Of(who))}");
        }
        internal bool? Found(string who, string place) => Of(who).Lookout?.Places.SingleOrDefault(p => p.SiteId == place)?.Found;
        public void Dispose() => Game.Dispose();
    }

    // She sleeps for a moment and then the inn sends her away. She has found some rest there, but not enough.
    private static void AShortRest()
    {
        using var village = new Village();
        village.Set(Ann, "rest", 5); village.Enroll(Ann, "home");
        village.Until(Ann, () => village.Stay(Ann) != null);
        // Somebody gives her a cushion while she's waiting at the door. That's not from the inn. The bell makes her look up.
        village.Set(Ann, "rest", 10); village.Game.ReportHazard(new("bell", "site", 1, "noise", village.Now, 1_000, 1, "watch", ["far"]));
        village.Next();
        Require(village.Of(Ann).Lookout is { Needs: [{ Level: 10 }] } && village.Found(Ann, "inn") == null, $"She isn't in yet: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
        village.Report(Ann, "entered"); village.Next(); village.Report(Ann, "occupied");
        village.Game.ReportHazard(new("bell", "site", 1, "noise", village.Now, 1_000, 2, "watch", ["far"], Active: false));
        village.Next();
        Require(village.Stay(Ann) != null && village.Found(Ann, "inn") == true, $"She's asleep: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
        village.Report(Ann, "released");
        village.Next();
        Require(village.Game.ReadBehavior(new(Ann)).Levels!.Single(l => l.NeedId == "rest").Level is > 5 and < 75 && village.Found(Ann, "inn") == true, $"She has slept there: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
    }

    // Bob is there as well, and leaves at the same moment, right after her.
    private static void BothLeave()
    {
        using var village = new Village();
        village.Set(Bob, "rest", 5); village.Enroll(Bob, "inn");
        village.Until(Bob, () => village.Stay(Bob) != null);
        village.Set(Ann, "rest", 5); village.Enroll(Ann, "home");
        village.Until(Ann, () => village.Stay(Ann) != null);
        village.Report(Bob, "entered"); village.Report(Ann, "entered"); village.Next();
        foreach (string who in new[] { Ann, Bob }) { village.Report(who, "occupied"); village.Report(who, "released"); }
        village.Next();
        Require(village.Found(Ann, "inn") == true, $"She has slept there: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
    }

    // She's sent away before she has closed her eyes, and somebody gives her a cushion. That's not from the inn either.
    private static void NoRestAtAll()
    {
        using var village = new Village();
        village.Set(Ann, "rest", 5); village.Enroll(Ann, "home");
        village.Until(Ann, () => village.Stay(Ann) != null);
        village.Report(Ann, "entered"); village.Report(Ann, "released"); village.Set(Ann, "rest", 30);
        village.Next();
        Require(village.Of(Ann).Lookout != null && village.Found(Ann, "inn") == null, $"She hasn't slept: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
    }

    // The rain comes before she's done with her stew. What she's had until then counts.
    private static void HalfAMeal()
    {
        using var village = new Village();
        village.Set(Ann, "food", 5); village.Enroll(Ann, "home");
        village.Until(Ann, () => village.Of(Ann).Step?.ActionId == "eat");
        string token = village.Of(Ann).Step!.Token;
        village.Next(); village.Next();
        Require(village.Game.InterruptActivity(new(Ann, token, 2, "rain", "host")), "Setup: it rains.");
        village.Next();
        Require(village.Game.ReadBehavior(new(Ann)).Levels!.Single(l => l.NeedId == "food").Level is > 5 and < 75 && village.Found(Ann, "stall") == true, $"She has eaten there: {JsonSerializer.Serialize(village.Of(Ann))}");
    }

    // She lives at the stall and has looked everywhere else. She eats, and a while later somebody brings her enough. She hasn't found that, so the search only ends after as long as she remembers things.
    private static void GiftsLater()
    {
        using var village = new Village(feast: false, stew: 1);
        village.Set(Ann, "food", 5); village.Enroll(Ann, "stall");
        village.Until(Ann, () => village.Of(Ann) is { Place: "stall", Step: null, Lookout.Places.Length: 4 });
        village.Game.SupplyTarget(new("stew", "stew", 4, 2));
        village.Until(Ann, () => village.Of(Ann).Step?.ActionId == "eat");
        for (int i = 0; i < 4; i++) village.Next();
        village.Game.RespondAutonomy(new(Ann, village.Of(Ann).Step!.Token, true));
        for (int i = 0; i < 3; i++) village.Next();
        Require(village.Of(Ann) is { Place: "stall", Step: null, LastResult.Kind: "completed", Lookout.Needs: [{ Enough: null }] }, $"Setup: she'd still like more. {JsonSerializer.Serialize(village.Of(Ann))}");
        village.Set(Ann, "food", 90);
        for (int i = 0; i < 5; i++) village.Next();
        Require(village.Of(Ann).Lookout is { Needs: [{ Enough: not null }] }, $"It isn't over yet: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
    }

    // Bob gets up at the inn at the same moment. That's his rest, and not hers. And how often he's been there says nothing about her.
    private static void SomebodyElse()
    {
        using var village = new Village();
        village.Set(Bob, "rest", 5); village.Enroll(Bob, "inn");
        village.Until(Bob, () => village.Stay(Bob) != null);
        village.Report(Bob, "entered");
        village.Set(Ann, "rest", 5); village.Enroll(Ann, "home");
        village.Until(Ann, () => village.Of(Ann).Step?.Destination == "inn");
        village.Next();
        village.Set(Ann, "rest", 30);
        village.Report(Bob, "occupied"); village.Report(Bob, "released");
        village.Game.RespondAutonomy(new(Ann, village.Of(Ann).Step!.Token, true));
        village.Until(Ann, () => village.Stay(Ann) != null);
        Require(village.Of(Ann).Lookout != null && village.Found(Ann, "inn") == null, $"She hasn't slept yet: {JsonSerializer.Serialize(village.Of(Ann).Lookout)}");
        village.Report(Ann, "entryDenied");
        Require(village.Of(Ann).Stays is [{ Wins: 0, Losses: 1 }], $"She has never got in: {JsonSerializer.Serialize(village.Of(Ann).Stays)}");
    }
}
