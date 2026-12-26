#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>A group knows what it lacks, and picks one project for it (#309).</summary>
internal static class GroupPlansContract
{
    private const string North = "north";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static string Refused(Action call)
    {
        try { call(); return "nothing"; }
        catch (ArgumentException e) { return e.Message; }
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value, EngineSession.Json);

    /// <summary>A camp and a hill two ticks away. Everybody in the camp belongs to the north.</summary>
    private sealed class Camp : IDisposable
    {
        internal readonly HostManifest Manifest;
        internal readonly string Slot;
        private int map;
        private readonly bool reopen;
        internal EngineSession Game { get; private set; }

        internal Camp(string slot, int members = 2, string? encoding = null, bool reopen = false, Dictionary<string, int>? has = null, bool network = false)
        {
            (Slot, this.reopen) = (slot, reopen);
            Manifest = new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], network ? ["identity", "behavior", "network"] : ["identity", "behavior"]) { CheckpointEncoding = encoding };
            Game = EngineSession.Connect(Manifest, slot);
            Game.DefineNeed(new("rest", 100, 1)); Game.DefineResource(new("bed", 100_000)); Game.DefineAction(new("nap", 1, "bed", 1, 2, [new("rest", 40)]));
            foreach (string place in new[] { "camp", "hill" }) Game.SupplyTarget(new("bed-" + place, "bed", 90_000, 1));
            Game.SetupAutonomy(new([new("camp", ["hill"], ["bed-camp"]) { Attributes = has }, new("hill", ["camp"], ["bed-hill"])], Retention: 1_000));
            foreach (var (from, to) in new[] { ("camp", "hill"), ("hill", "camp") }) Game.ReviseHabitat(new(++map, "connect", from, to, 2));
            for (int i = 0; i < members; i++) Join("m" + i);
        }

        internal void Join(string who, string home = "camp", params string[] groups)
        {
            Game.BindActor(new(who, who, "person", Affiliations: groups.Length == 0 ? [North] : groups)); Game.AddNeed(new(who, "rest", 90)); Game.EnrollActor(new(who, home));
        }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Camp To(long until)
        {
            while (Now < until)
            {
                Game.AdvanceAutonomy(new(reopen ? Now + 1 : until, 512, Game.ReadAutonomy(new()).Batch + 1));
                if (!reopen) continue;
                Game.Save(); Game.Dispose(); Game = EngineSession.Connect(Manifest, Slot);
            }
            return this;
        }
        internal void Count(string what, int amount, string place = "camp") => Require(Game.ReviseHabitat(new(++map, "measure", place, what) { Value = amount }), "Setup: a count.");
        internal bool Forget(string what) => Game.ReviseHabitat(new(++map, "unmeasure", "camp", what));
        internal GroupPlanView Plan => Game.GroupPlanStatus(new(North));
        internal GroupProjectView Project(string id) => Plan.Projects.Single(p => p.ProjectId == id);
        internal void Offer(string id, int revision, params string[] closes) => Require(Game.OfferProject(new(North, id, revision, closes)), $"Setup: {id}.");
        internal void Report(string id, int revision, string outcome, string? reason = null) => Require(Game.ReportProject(new(North, id, revision, Now, outcome) { Reason = reason }), $"Setup: {id} {outcome}.");
        public void Dispose() => Game.Dispose();
    }

    /// <summary>Three meals for everybody, and one is the least that's safe. A sleeping place for everybody.</summary>
    private static GroupPlan FoodAndRest(int revision = 1, int? stay = null) => new(North, revision, "camp",
        [new("food", "meals", 90) { Each = 3, SafeEach = 1 }, new("rest", "places", 60) { Each = 1 }]) { Stay = stay };

    // With enough of everything there's nothing to do. Then food runs low, building waits until there's enough of it again, and goes on after that.
    private static void FoodFirst(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" }) foreach (bool reopen in new[] { false, true })
        {
            using var camp = new Camp(Path.Combine(directory, $"food-{encoding}-{reopen}.sim"), encoding: encoding, reopen: reopen, has: new() { ["meals"] = 6, ["places"] = 2 });
            Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            camp.Offer("gather", 1, "food"); camp.Offer("more-places", 1, "rest");
            camp.To(5);
            Require(camp.Plan is { Choice: null, Members: 2, Reasons.Length: 0 } && camp.Plan.Projects.All(p => p is { State: "open", Score: 0 }), $"There's enough of everything: {Text(camp.Plan)}");
            camp.Join("m2"); camp.Join("m3"); camp.Count("meals", 12);
            camp.To(10);
            Require(camp.Plan is { Choice: "more-places", Members: 4, Reasons: [{ Kind: "lack", Id: "rest", Points: 30 }] }, $"Two more need a place: {Text(camp.Plan)}");
            camp.Count("meals", 8);
            Require(camp.To(12).Plan.Choice == "more-places", $"Food is getting less, but it's still safe: {Text(camp.Plan)}");
            camp.Count("meals", 3);
            Require(camp.Plan is { Choice: "gather", Lacks: [{ LackId: "food", Have: 3, Enough: 12, Points: 67, Pressing: true }, { LackId: "rest", Points: 30, Pressing: null }] } &&
                camp.Project("more-places") is { State: "waiting", Because: { Kind: "lack", Id: "food" } }, $"Not enough to eat, so building waits: {Text(camp.Plan)}");
            camp.To(20); camp.Count("meals", 11); camp.To(22);
            Require(camp.Plan is { Choice: "gather" } && camp.Plan.Lacks[0] is { Pressing: true, Points: 7 }, $"They don't stop halfway: {Text(camp.Plan)}");
            camp.Count("meals", 12);
            Require(camp.To(25).Plan is { Choice: "more-places" } && camp.Plan.Lacks[0] is { Pressing: null, Points: 0 } && camp.Project("gather") is { State: "waiting", Because: { Kind: "enough", Id: null } }, $"Building goes on: {Text(camp.Plan)}");
            camp.Report("more-places", 1, "done"); camp.Count("places", 4);
            Require(camp.To(30).Plan.Choice == null && camp.Project("more-places") is { State: "done", Wins: 1, Losses: null }, $"All of it is done: {Text(camp.Plan)}");
        }
    }

    // What failed twice is worth less to them, so they try something else. What the game refused isn't their fault, but it's over as well until there's a new offer.
    private static void LearnsFromFailures(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "failures.sim"), has: new() { ["meals"] = 0 });
        camp.Game.SetGroupPlan(FoodAndRest());
        Require(camp.Game.OfferProject(new(North, "fields", 1, ["food"]) { Effort = 10 }) && camp.Game.OfferProject(new(North, "nets", 1, ["food"]) { Effort = 40 }), "Setup: two ways to food.");
        Require(camp.Plan.Choice == "fields" && camp.Project("fields").Score == 80 && camp.Project("nets").Score == 50, $"Fields are less work: {Text(camp.Plan)}");
        camp.Report("fields", 1, "failed", "drought");
        Require(camp.Plan.Choice == "nets" && camp.Project("fields") is { State: "failed", Reason: "drought", Losses: 1 }, $"The other one now: {Text(camp.Plan)}");
        // They've begun with the nets, so they finish them although fields would be better again.
        camp.To(2); camp.Offer("fields", 2, "food");
        Require(camp.Plan.Choice == "nets" && camp.Project("fields") is { State: "open", Score: 60, Reason: null }, $"They finish what they've begun: {Text(camp.Plan)}");
        camp.Report("nets", 1, "refused", "season");
        Require(camp.Plan.Choice == "fields" && camp.Project("nets") is { State: "refused", Reason: "season", Wins: null, Losses: null }, $"Nobody lets them fish: {Text(camp.Plan)}");
        camp.Report("fields", 2, "failed");
        Require(camp.Game.OfferProject(new(North, "fields", 3, ["food"]) { Effort = 10 }) && camp.Game.OfferProject(new(North, "nets", 2, ["food"]) { Effort = 40 }), "Setup: both again.");
        Require(camp.Plan.Choice == "nets" && camp.Project("fields").Score == 40 && camp.Project("nets").Score == 50, $"After two failures the nets come first: {Text(camp.Plan)}");
        camp.Report("nets", 2, "done");
        Require(camp.Plan.Choice == "fields" && camp.Project("nets") is { State: "done", Wins: 1 }, $"The nets are done: {Text(camp.Plan)}");
    }

    // They only know what somebody has seen. News needs somebody who comes home with it, or who looks around there.
    private static void OnlyWhatTheySee(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "seen.sim"), members: 0, has: new() { ["meals"] = 0 });
        camp.Join("scout", "hill"); camp.Join("stranger", "camp", "south");
        Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
        camp.Offer("gather", 1, "food");
        Require(camp.To(5).Plan is { Choice: null, Members: 1, Lacks: [{ Have: null, Points: 0 }, ..] }, $"Nobody has been there: {Text(camp.Plan)}");
        // A place that nobody has counted is unknown as well, not empty.
        camp.Join("ada");
        Require(camp.To(6).Plan is { Choice: "gather", Lacks: [{ LackId: "food", Have: 0 }, { LackId: "rest", Have: null, Points: 0 }] }, $"Ada looks around: {Text(camp.Plan)}");
        camp.Count("places", 1);
        Require(camp.Plan.Lacks[1] is { Have: 1, Enough: 2, Points: 30 }, $"Ada sees it at once: {Text(camp.Plan)}");
        // Ada dies. The others still know the last count, but nobody sees the new ones.
        camp.Game.RecordLifecycle(new("seed", camp.Now, "ada", "seed", "adult")); camp.Game.RecordLifecycle(new("end", camp.Now, "ada", "death"));
        camp.Count("meals", 50); camp.Count("places", 50);
        Require(camp.To(9).Plan is { Members: 1, Lacks: [{ Have: 0, Enough: 3 }, { Have: 1, Enough: 1, Points: 0 }] }, $"Only the scout is left, on the hill: {Text(camp.Plan)}");
        // A new plan for the same place doesn't make them forget it, although the scout has never been there.
        Require(camp.Game.SetGroupPlan(FoodAndRest(2)) && camp.Plan.Lacks is [{ Have: 0 }, { Have: 1 }], $"A new plan: {Text(camp.Plan)}");
        camp.Join("bob");
        Require(camp.To(10).Plan is { Members: 2, Choice: null, Lacks: [{ Have: 50 }, { Have: 50 }] }, $"Bob looks around: {Text(camp.Plan)}");
        // What was measured somewhere else, or isn't measured any more.
        camp.Count("meals", 0, "hill");
        Require(camp.Plan.Lacks[0].Have == 50, $"That's the hill: {Text(camp.Plan)}");
        Require(camp.Forget("meals") && camp.Plan.Lacks[0].Have == null, $"Nobody counts the meals any more: {Text(camp.Plan)}");
    }

    // Whoever has just left doesn't see any more what changes behind them. But they remember what was there, also for a plan that only comes later.
    private static void OnTheRoad(string directory)
    {
        foreach (bool later in new[] { false, true })
        {
            using var camp = new Camp(Path.Combine(directory, $"road-{later}.sim"), members: 1, has: new() { ["meals"] = 1 });
            if (!later) Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            camp.To(3);
            Require(camp.Game.SetCommitment(new("m0", "visit", "guild", 1, "nap", camp.Now, camp.Now + 60, 90, "bed-hill")), "Setup: she goes to the hill.");
            for (int i = 0; i < 20 && camp.Game.ReadAutonomy(new("m0")).Actor!.Step?.Destination != "hill"; i++) camp.To(camp.Now + 1);
            Require(camp.Game.ReadAutonomy(new("m0")).Actor is { Place: "camp", Step.Destination: "hill" }, "Setup: she has just left.");
            camp.Count("meals", 50);
            if (later) Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            Require(camp.Plan.Lacks[0].Have == 1, $"She has already left, and the plan comes {(later ? "later" : "before")}: {Text(camp.Plan)}");
        }
    }

    // Whoever is away with a caravan doesn't eat at home. So there's enough for the others, until they're back.
    private static void AwayWithACaravan(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "caravan.sim"), has: new() { ["meals"] = 3 }, network: true);
        Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
        camp.To(1); camp.Offer("gather", 1, "food");
        Require(camp.Plan is { Members: 2, Choice: "gather" }, $"Three meals for two: {Text(camp.Plan)}");
        foreach (string town in new[] { "alpha", "beta" }) camp.Game.DefineSettlement(new($"def-{town}", camp.Now, town));
        camp.Game.DefineRoute(new("def-road", camp.Now, "road", "alpha", "beta", 2, 4));
        Require(camp.Game.DispatchCaravan(new("leave", camp.Now, "caravan", "road", "alpha", "beta", "m1")), "Setup: a caravan.");
        Require(camp.Plan is { Members: 1, Choice: null, Lacks: [{ Have: 3, Enough: 3 }, ..] }, $"Three meals for one: {Text(camp.Plan)}");
    }

    // Somebody comes into the camp in the middle of a step, and the group learns what it lacks. It begins right then, and not only with the next call. So a better offer afterwards comes too late, whether the game took one big step or many small ones.
    private static void InTheMiddleOfAStep(string directory)
    {
        foreach (int step in new[] { 20, 1, 7 })
        {
            using var camp = new Camp(Path.Combine(directory, $"middle-{step}.sim"), members: 0, has: new() { ["meals"] = 0 });
            camp.Join("scout", "hill");
            Require(camp.Game.SetGroupPlan(FoodAndRest()) && camp.Game.OfferProject(new(North, "gather", 1, ["food"]) { Effort = 20 }), "Setup: a plan.");
            Require(camp.To(3).Plan.Choice == null && camp.Game.SetCommitment(new("scout", "visit", "guild", 1, "nap", camp.Now, camp.Now + 60, 90, "bed-camp")), $"Setup: nobody has been there. {Text(camp.Plan)}");
            for (long end = camp.Now + 20; camp.Now < end;) camp.To(Math.Min(end, camp.Now + step));
            Require(camp.Plan.Choice == "gather", $"Setup: the scout has been there. {Text(camp.Plan)}");
            camp.Offer("fields", 1, "food");
            Require(camp.Plan is { Choice: "gather" } && camp.Project("fields").Score > camp.Project("gather").Score, $"Steps of {step}: {Text(camp.Plan)}");
        }
        // If the game measures something between two steps, nobody has begun yet. So a better offer in the same moment still counts.
        using var still = new Camp(Path.Combine(directory, "still.sim"), has: new() { ["meals"] = 6 });
        Require(still.Game.SetGroupPlan(FoodAndRest()) && still.Game.OfferProject(new(North, "gather", 1, ["food"]) { Effort = 20 }) && still.To(2).Plan.Choice == null, "Setup: there's enough.");
        still.Count("meals", 0);
        Require(still.Plan.Choice == "gather", $"Nothing left to eat: {Text(still.Plan)}");
        still.Offer("fields", 1, "food");
        Require(still.Plan.Choice == "fields", $"Nobody has begun yet: {Text(still.Plan)}");
    }

    // Nobody is left in the group, although it wanted ten meals in any case. Then nobody lacks anything any more.
    private static void NobodyLeft(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "empty.sim"), members: 1, has: new() { ["meals"] = 2 });
        Require(camp.Game.SetGroupPlan(new(North, 1, "camp", [new("food", "meals", 90) { Enough = 10, Safe = 5, Leanings = new() { ["art"] = 50 } }])), "Setup: a plan.");
        camp.Offer("gather", 1, "food");
        Require(camp.To(2).Plan is { Choice: "gather", Members: 1 }, $"Setup: one is left. {Text(camp.Plan)}");
        camp.Game.RecordLifecycle(new("seed", camp.Now, "m0", "seed", "adult")); camp.Game.RecordLifecycle(new("end", camp.Now, "m0", "death"));
        Require(camp.Plan is { Members: 0, Choice: null, Lacks: [{ Have: 2, Enough: 10, Points: 0, Pressing: null }] } && camp.To(5).Project("gather") is { State: "waiting", Because.Kind: "enough" }, $"Nobody is left: {Text(camp.Plan)}");
        camp.Join("bob");
        Require(camp.To(6).Plan is { Members: 1, Choice: "gather" }, $"Somebody new: {Text(camp.Plan)}");
    }

    // A count can be below nothing. That's not worse than having nothing, and if they don't want any of it, it isn't a lack at all.
    private static void BelowNothing(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "below.sim"), has: new() { ["meals"] = -4, ["noise"] = -1 });
        Require(camp.Game.SetGroupPlan(new(North, 1, "camp", [new("food", "meals", 90) { Enough = 4 }, new("quiet", "noise", 50)])), "Setup: a plan.");
        Require(camp.To(2).Plan.Lacks is [{ Have: -4, Enough: 4, Points: 90 }, { Have: -1, Enough: 0, Points: 0, Pressing: null }], $"Below nothing: {Text(camp.Plan)}");
    }

    // The scout saw the camp when it was empty. Later Ada saw that there's plenty, and then she died. A new plan doesn't bring back what the scout remembers.
    private static void NewsStaysNews(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "news.sim"), members: 1, has: new() { ["meals"] = 0, ["wood"] = 3 });
        Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
        camp.To(2);
        Require(camp.Game.SetCommitment(new("m0", "visit", "guild", 1, "nap", camp.Now, camp.Now + 60, 90, "bed-hill")), "Setup: he goes to the hill.");
        for (int i = 0; i < 40 && camp.Game.ReadAutonomy(new("m0")).Actor!.Place != "hill"; i++) camp.To(camp.Now + 1);
        Require(camp.Game.ReadAutonomy(new("m0")).Actor!.Place == "hill" && camp.Plan.Lacks[0].Have == 0, $"Setup: he's on the hill. {Text(camp.Plan)}");
        camp.Join("ada"); camp.Count("meals", 6);
        camp.To(camp.Now + 1);
        Require(camp.Plan.Lacks[0].Have == 6, $"Setup: Ada has seen it. {Text(camp.Plan)}");
        camp.Game.RecordLifecycle(new("seed", camp.Now, "ada", "seed", "adult")); camp.Game.RecordLifecycle(new("end", camp.Now, "ada", "death"));
        Require(camp.Game.SetGroupPlan(FoodAndRest(2) with { Lacks = [.. FoodAndRest().Lacks, new("fire", "wood", 10) { Enough = 5 }] }), "Setup: a new plan.");
        Require(camp.Plan.Lacks is [{ LackId: "fire", Have: 3 }, { LackId: "food", Have: 6 }, ..], $"What Ada saw still counts, and only for the wood they ask the scout: {Text(camp.Plan)}");
    }

    // Exactly what's safe isn't pressing yet. And of two that would help just as much, they take the one that has worked before.
    private static void SafeAndProven(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "proven.sim"), has: new() { ["meals"] = 2 });
        Require(camp.Game.SetGroupPlan(FoodAndRest()) && camp.Plan.Lacks[0] is { Have: 2, Enough: 6, Pressing: null }, $"One meal each is safe: {Text(camp.Plan)}");
        camp.Offer("traps", 1, "food");
        camp.To(1); camp.Report("traps", 1, "done"); camp.Offer("traps", 2, "food"); camp.Offer("hooks", 1, "food");
        Require(camp.Plan is { Choice: "traps" } && camp.Project("traps").Score * 3 == camp.Project("hooks").Score * 4, $"The traps have worked: {Text(camp.Plan)}");
        camp.Count("meals", 1);
        Require(camp.Plan.Lacks[0].Pressing == true, $"One meal for two: {Text(camp.Plan)}");
    }

    // What they lean to makes a lack more important to them. With "stay", something clearly better can come before what they've begun.
    private static void WhoTheyAre(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "who.sim"), has: new() { ["songs"] = 0, ["walls"] = 0 });
        GroupPlan Plan(int revision, int? stay) => new(North, revision, "camp", [new("beauty", "songs", 40) { Enough = 1, Leanings = new() { ["art"] = 100 } }, new("safety", "walls", 50) { Enough = 1 }]) { Stay = stay };
        camp.Game.SetGroupPlan(Plan(1, null)); camp.Offer("choir", 1, "beauty"); camp.Offer("fence", 1, "safety");
        Require(camp.Plan is { Choice: "fence" } && camp.Project("choir").Score == 40, $"They're like most people: {Text(camp.Plan)}");
        camp.To(1);
        camp.Game.SetCharacter(new("m0", 1) { Leanings = new() { ["art"] = 100 } }); camp.Game.SetCharacter(new("m1", 1) { Leanings = new() { ["art"] = 40 } });
        Require(camp.To(3).Plan is { Choice: "fence" } && camp.Project("choir").Score == 68, $"They love songs, but they've begun with the fence: {Text(camp.Plan)}");
        camp.Game.SetGroupPlan(Plan(2, 18));
        Require(camp.Plan.Choice == "fence", $"18 points better isn't more than 18: {Text(camp.Plan)}");
        camp.Game.SetGroupPlan(Plan(3, 17));
        Require(camp.Plan is { Choice: "choir", Reasons: [{ Id: "beauty", Points: 68 }] } && camp.Project("fence") is { State: "waiting", Because: { Kind: "project", Id: "choir" } }, $"Now it is: {Text(camp.Plan)}");
        // Effort that isn't worth it. The fence is too much work, and they'd rather do nothing.
        camp.Report("choir", 1, "done"); camp.Count("songs", 1);
        Require(camp.Game.OfferProject(new(North, "fence", 2, ["safety"]) { Effort = 50 }) && camp.Plan is { Choice: null } && camp.Project("fence") is { State: "waiting", Because: { Kind: "effort" }, Score: 0 }, $"Not worth the effort: {Text(camp.Plan)}");
    }

    // One project can close several lacks. Of two that are worth the same, the one with the lower ID wins, whatever comes first.
    private static void SeveralAtOnce(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "several.sim"), has: new() { ["meals"] = 3, ["places"] = 1 });
        camp.Game.SetGroupPlan(FoodAndRest());
        camp.Offer("b", 1, "food"); camp.Offer("a", 1, "food");
        // As long as nobody has begun, the order in which the game offers them doesn't matter.
        Require(camp.Plan is { Choice: "a" }, $"A is as good as B: {Text(camp.Plan)}");
        camp.Report("a", 1, "refused"); camp.To(1); camp.Offer("a", 2, "food");
        Require(camp.Plan is { Choice: "b" }, $"They've begun with B by now: {Text(camp.Plan)}");
        camp.Report("b", 1, "refused"); camp.Offer("b", 2, "food");
        Require(camp.Plan is { Choice: "a" }, $"A again: {Text(camp.Plan)}");
        camp.To(2); camp.Offer("hall", 1, "rest", "food");
        Require(camp.Project("hall").Score == 75 && camp.Plan.Choice == "a", $"The hall helps with both: {Text(camp.Plan)}");
        camp.Report("a", 2, "done");
        Require(camp.Plan is { Choice: "hall", Reasons: [{ Id: "food", Points: 45 }, { Id: "rest", Points: 30 }] }, $"Now the hall: {Text(camp.Plan)}");
        // A new plan forgets the lack that it doesn't name any more. The projects stay.
        Require(camp.Game.SetGroupPlan(new(North, 2, "camp", [new("rest", "places", 60) { Each = 1 }])) && camp.Plan is { Choice: "hall", Lacks.Length: 1 } && camp.Project("b").Score == 0, $"Only rest counts now: {Text(camp.Plan)}");
        Require(camp.Game.SetGroupPlan(new(North, 3, "camp", [])) && camp.Plan is { Choice: null, Lacks.Length: 0, Projects.Length: 3 }, $"Nothing counts any more: {Text(camp.Plan)}");
    }

    // The same life in one big step, in single ticks, and opened again after each. The news about each choice comes once, and asking changes nothing.
    private static void AnyStep(string directory)
    {
        string? first = null;
        foreach (int step in new[] { 0, 1, 2 })
        {
            using var camp = new Camp(Path.Combine(directory, $"step-{step}.sim"), members: 3, reopen: step == 2, has: new() { ["meals"] = 9, ["places"] = 1 });
            camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("gather", 1, "food"); camp.Offer("more-places", 1, "rest");
            void Go(long until) { if (step == 1) while (camp.Now < until) { camp.To(camp.Now + 1); _ = camp.Plan; } else camp.To(until); }
            Go(30); camp.Count("meals", 2); Go(60); camp.Join("late"); Go(90); camp.Count("meals", 12); Go(100); camp.Report("more-places", 1, "failed"); Go(130);
            string state = "";
            SaveEdits.Edited(camp.Game.ExportCheckpointBytes(), save => state = save["behavior"]!["groups"]!.ToJsonString());
            Require((first ??= state) == state, $"Step {step}: {state} instead of {first}");
        }
        using var told = new Camp(Path.Combine(directory, "told.sim"), has: new() { ["meals"] = 6, ["places"] = 1 });
        told.Game.BeginDeltaFeed(new(Capacity: 256));
        told.Game.SetGroupPlan(FoodAndRest()); told.Offer("gather", 1, "food"); told.Offer("more-places", 1, "rest"); told.To(5); told.Count("meals", 0); told.To(9); _ = told.Plan; told.Count("meals", 6); told.Report("more-places", 1, "done"); told.Count("places", 2);
        var news = told.Game.PollDeltas(new(0, 256)).Entries.Where(d => d.Kind == "groupChoice").Select(d => $"{d.SubjectId}@{d.SiteId}:{d.ReferenceId ?? "nothing"}").ToArray();
        Require(news.SequenceEqual(["north@camp:more-places", "north@camp:gather", "north@camp:more-places", "north@camp:nothing"]), $"The news: {string.Join(" ", news)}");
    }

    private static void WrongCalls(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "wrong.sim"), has: new() { ["meals"] = 0 });
        string Told(Action call) => Refused(call);
        Require(Told(() => camp.Game.GroupPlanStatus(new(North))).Contains("has no plan yet") && Told(() => camp.Game.OfferProject(new(North, "x", 1, ["food"]))).Contains("has no plan yet"), "A group without a plan.");
        var plan = FoodAndRest();
        foreach (var (wrong, why) in new (GroupPlan, string)[]
        {
            (plan with { Revision = 2 }, "Expected the next plan revision."), (plan with { SiteId = "moon" }, "Unknown or retired site."), (plan with { Stay = -1 }, "stay goes from 0"), (plan with { Lacks = [plan.Lacks[0], plan.Lacks[0]] }, "different lacks"),
            (plan with { Lacks = [new("food", "meals", 0)] }, "1 to 1000000 points"), (plan with { Lacks = [new("food", "meals", 5) { Each = 1, SafeEach = 2 }] }, "What's safe can't be more"), (plan with { Lacks = [new("food", "meals", 5) { Enough = 1, Safe = 2 }] }, "What's safe can't be more"),
            (plan with { Lacks = [.. Enumerable.Range(0, 17).Select(i => new GroupLack("l" + i, "meals", 1))] }, "up to 16 different lacks")
        })
            Require(Told(() => camp.Game.SetGroupPlan(wrong)).Contains(why), $"{why}: {Told(() => camp.Game.SetGroupPlan(wrong))}");
        Require(camp.Game.SetGroupPlan(plan) && !camp.Game.SetGroupPlan(FoodAndRest()) && Told(() => camp.Game.SetGroupPlan(plan with { Stay = 5 })) == "Conflicting plan revision.", "The same plan again.");
        camp.Offer("gather", 1, "food");
        Require(!camp.Game.OfferProject(new(North, "gather", 1, ["food"])) && Told(() => camp.Game.OfferProject(new(North, "gather", 1, ["rest"]))) == "Conflicting project revision." && Told(() => camp.Game.OfferProject(new(North, "gather", 3, ["food"]))) == "Expected the next project revision."
            && Told(() => camp.Game.OfferProject(new(North, "sail", 1, ["wind"]))).Contains("doesn't name a lack 'wind'") && Told(() => camp.Game.OfferProject(new(North, "sail", 1, []))).Contains("at least one lack"), "Wrong offers.");
        Require(Told(() => camp.Game.ReportProject(new(North, "sail", 1, camp.Now, "done"))) == "Unknown project." && Told(() => camp.Game.ReportProject(new(North, "gather", 1, camp.Now, "lost"))) == "A project is done, failed or refused."
            && Told(() => camp.Game.ReportProject(new(North, "gather", 2, camp.Now, "done"))).Contains("isn't over yet")
            && Told(() => camp.Game.ReportProject(new(North, "gather", 1, camp.Now + 1, "done"))).Contains("the current tick"), "Wrong reports.");
        var report = new ProjectReport(North, "gather", 1, camp.Now, "failed");
        Require(camp.Game.ReportProject(report) && !camp.Game.ReportProject(report) && Told(() => camp.Game.ReportProject(report with { Outcome = "done" })).Contains("isn't over yet"), "The same report again.");
        for (int i = 1; i < 64; i++) camp.Offer($"p{i}", 1, "rest");
        Require(Told(() => camp.Game.OfferProject(new(North, "one-more", 1, ["rest"]))).Contains("The limit 'groupProjects' of group 'north' is reached: 64."), "Too many projects.");
        Require(camp.Game.ReadLimits().Limits.Single(l => l.Limit == "groupProjects") is { Used: 64, OwnerId: North }, "The limits tell.");
        // A refused call changes nothing.
        Require(camp.Plan.Projects.Length == 64 && camp.Plan.Projects.Count(p => p.State == "failed") == 1, "Nothing else has changed.");
    }

    private static void BrokenSaves(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "broken.sim"), has: new() { ["meals"] = 1, ["places"] = 1 });
        camp.Game.SetGroupPlan(FoodAndRest());
        Require(!Text(camp.Game.GroupPlanStatus(new(North))).Contains("null"), "Nothing empty is written.");
        camp.Offer("more-places", 1, "rest"); camp.To(2); camp.Offer("gather", 1, "food"); camp.Offer("old", 1, "food"); camp.Report("old", 1, "failed", "rain"); camp.To(4);
        camp.Game.Save(); camp.Game.Dispose();
        void Broken(string why, Action<JsonNode> edit) => SaveEdits.Refuse(camp.Manifest, camp.Slot, why, save => edit(save["behavior"]!["groups"]![0]!));
        Broken("up to 16 different lacks", g => g["plan"]!["lacks"]!.AsArray().Add(g["plan"]!["lacks"]![0]!.DeepClone()));
        Broken("Invalid saved group plan.", g => g["counts"]!["songs"] = 3);
        Broken("Invalid saved group plan.", g => g["counts"]!["meals"] = 2_000_000);
        Broken("Invalid saved pressing lacks.", g => g["pressing"] = new JsonArray("wind"));
        Broken("Invalid saved projects.", g => g["projects"] = new JsonArray());
        Broken("Invalid saved project.", g => { var all = g["projects"]!.AsArray(); all.Add(all[0]!.DeepClone()); });
        Broken("Invalid saved project.", g => g["projects"]![0]!["offer"]!["affiliationId"] = "south");
        Broken("Invalid saved project.", g => g["projects"]![0]!["begun"] = false);
        Broken("Invalid saved project.", g => g["projects"]![2]!["begun"] = true);
        Broken("Invalid saved project.", g => g["projects"]![2]!["losses"] = 0);
        Broken("Invalid saved project outcome.", g => g["projects"]![2]!["last"]!["tick"] = 99);
        Broken("Invalid saved project outcome.", g => g["projects"]![2]!["last"]!["revision"] = 2);
        Broken("Invalid saved project outcome.", g => g["projects"]![2]!["last"]!["projectId"] = "gather");
        Broken("Invalid saved cause.", g => g["projects"]![1]!["because"]!["kind"] = "enough");
        Broken("Invalid saved cause.", g => g["projects"]![0]!["because"] = new JsonObject { ["kind"] = "enough" });
        Broken("Invalid saved choice.", g => g["choice"] = "old");
        Broken("Invalid saved choice.", g => g["choice"] = "sail");
        Broken("Invalid saved group plans.", g => { var all = g.Parent!.AsArray(); all.Add(g.DeepClone()); });
        SaveEdits.Refuse(camp.Manifest, camp.Slot, "Invalid saved group plans.", save => save["behavior"]!["groups"] = new JsonArray());
        // Nobody is left, and the site is gone. The save still opens, and there's nothing to choose for nobody.
        using var game = EngineSession.Connect(camp.Manifest, camp.Slot);
        foreach (string who in new[] { "m0", "m1" }) game.RecordLifecycle(new("seed-" + who, 4, who, "seed", "adult"));
        foreach (string who in new[] { "m0", "m1" }) game.RecordLifecycle(new("end-" + who, 4, who, "death"));
        int map = 2;
        foreach (string target in new[] { "bed-camp" }) game.ReviseHabitat(new(++map, "detach", "camp", target));
        foreach (var (a, b) in new[] { ("camp", "hill"), ("hill", "camp") }) game.ReviseHabitat(new(++map, "disconnect", a, b));
        Require(game.ReviseHabitat(new(++map, "retire", "camp")), "Setup: the camp is gone.");
        game.AdvanceAutonomy(new(10, 512, game.ReadAutonomy(new()).Batch + 1));
        var left = game.GroupPlanStatus(new(North));
        Require(left is { Members: 0, Choice: null } && left.Projects.Count(p => p is { State: "waiting", Because.Kind: "enough" }) == 2, $"Nobody is left: {Text(left)}");
        byte[] save = game.ExportCheckpointBytes();
        using var again = EngineSession.OpenFromBytes(camp.Manifest, save);
        Require(Text(again.GroupPlanStatus(new(North))) == Text(game.GroupPlanStatus(new(North))), "Opened again it's the same.");
    }

    public static void Check(string directory)
    {
        FoodFirst(directory);
        LearnsFromFailures(directory);
        OnlyWhatTheySee(directory);
        OnTheRoad(directory);
        InTheMiddleOfAStep(directory);
        NobodyLeft(directory);
        BelowNothing(directory);
        NewsStaysNews(directory);
        SafeAndProven(directory);
        AwayWithACaravan(directory);
        WhoTheyAre(directory);
        SeveralAtOnce(directory);
        AnyStep(directory);
        WrongCalls(directory);
        BrokenSaves(directory);
        Console.WriteLine("PASS: #309 a group knows what it lacks");
    }
}
