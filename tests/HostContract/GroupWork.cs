#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>The members of a group set off by themselves and do what it has chosen (#309, part 2).</summary>
internal static class GroupWorkContract
{
    private const string North = "north";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value, EngineSession.Json);

    /// <summary>A camp with a fire, beds and a stock of meals, and a plot two ticks away where they can build. The wood where they gather is two ticks away as well.</summary>
    private sealed class Camp : IDisposable
    {
        internal readonly HostManifest Manifest;
        private readonly string slot;
        private readonly int step;
        private readonly bool reopen, host;
        private int map, meals, places;
        internal EngineSession Game { get; private set; }
        internal readonly List<LifeEvent> Log = [];
        /// <summary>What the game does with what they've done: each share of gathering brings two meals, and eight shares of building make a place to sleep.</summary>
        internal int Built;
        /// <summary>The game only watches, and changes nothing by itself.</summary>
        internal bool Watches;
        /// <summary>An action that the game never allows.</summary>
        internal string? Refuses;

        internal Camp(string slot, int members, int meals, int places, int step = 1, bool reopen = false, string execution = "sim", string? encoding = null, params string[] more)
        {
            (this.slot, this.step, this.reopen, host) = (slot, step, reopen, execution == "host");
            Manifest = new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", .. more.Where(m => m != "")]) { CheckpointEncoding = encoding };
            Game = EngineSession.Connect(Manifest, slot);
            foreach (string need in new[] { "rest", "use" }) Game.DefineNeed(new(need, 100, need == "rest" ? 1 : 0));
            foreach (string resource in new[] { "bed", "plot", "wood" }) Game.DefineResource(new(resource, 100_000));
            Game.DefineAction(new("nap", 1, "bed", 1, 4, [new("rest", 60)]));
            Game.DefineAction(new("raise", 1, "plot", 1, 3, [new("use", 1)])); Game.DefineAction(new("pick", 1, "wood", 1, 2, [new("use", 1)]));
            foreach (var (target, resource) in new[] { ("bed-camp", "bed"), ("plot-hill", "plot"), ("wood-lake", "wood") }) Game.SupplyTarget(new(target, resource, 90_000, 1));
            Game.SetupAutonomy(new([new("camp", ["hill", "lake"], ["bed-camp"]) { Attributes = new() { ["meals"] = meals, ["places"] = places } }, new("hill", ["camp"], ["plot-hill"]), new("lake", ["camp"], ["wood-lake"])], Execution: execution, Retention: 5_000));
            foreach (var (from, to) in new[] { ("camp", "hill"), ("hill", "camp"), ("camp", "lake"), ("lake", "camp") }) Game.ReviseHabitat(new(++map, "connect", from, to, 2));
            (this.meals, this.places) = (meals, places);
            for (int i = 0; i < members; i++) Join("m" + i);
        }

        internal void Join(string who)
        {
            Game.BindActor(new(who, who, "person", Affiliations: [North])); Game.AddNeed(new(who, "rest", 90)); Game.AddNeed(new(who, "use", 100)); Game.EnrollActor(new(who, "camp"));
        }

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal GroupPlanView Plan => Game.GroupPlanStatus(new(North));
        internal GroupProjectView Project(string id) => Plan.Projects.Single(p => p.ProjectId == id);
        internal string[] Did(string action, long from = 0) => [.. Log.Where(e => e.Tick >= from && e.Kind == "completed" && e.Step?.ActionId == action).Select(e => e.ActorId)];
        internal GoalState? Work(string who, string project) => Game.ReadAutonomy(new(who)).Actor!.Goals?.FirstOrDefault(g => g.Rule.ProjectId == project && g.Rule.Active);

        internal void Offer(string id, int revision, string lack, string action, string target, int within = 12, int? most = null, string? family = null, string? skill = null, int? effort = null) =>
            Require(Game.OfferProject(new(North, id, revision, [lack]) { ActionId = action, TargetId = target, Within = within, Most = most, Family = family, Skill = skill, Effort = effort }), $"Setup: {id}.");

        internal void Count(string what, int amount) => Require(Game.ReviseHabitat(new(++map, "measure", "camp", what) { Value = amount }), "Setup: a count.");
        internal void Attach(string site, string target) => Require(Game.ReviseHabitat(new(++map, "attach", site, target)), "Setup: a target.");
        internal void Road(string one, string other, int ticks) { foreach (var (from, to) in new[] { (one, other), (other, one) }) Require(Game.ReviseHabitat(new(++map, "connect", from, to, ticks)), "Setup: a road."); }
        /// <summary>Somebody gives their word to somebody else. Returns the goal it has become.</summary>
        internal string Agree(string who, string other, OfferTerm term)
        {
            Require(Game.SubmitOffer(new("night", 1, who, other, "guild", Now + 2, [term])), "Setup: an offer.");
            var answer = Game.ConsiderOffer(new("night", 1, who, "guild"));
            Require(answer.Token != null && Game.AuthorizeOffer(new("night", 1, who, "guild", answer.TermId!, answer.Token, true)), $"Setup: {who} agrees. {answer.Reason}");
            return Game.ReadAutonomy(new(who)).Actor!.Goals!.Single(g => g.Rule.ProposalId == "night").Rule.GoalId;
        }
        internal void Eat(int amount) => Count("meals", meals -= amount);
        internal void Reopen() { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(Manifest, slot); }

        /// <summary>Time goes on. The game does what a game does: it notices what they've done, and changes the counts.</summary>
        internal Camp To(long until)
        {
            while (Now < until)
            {
                var batch = Game.AdvanceAutonomy(new(Math.Min(until, Now + step), 512, Game.ReadAutonomy(new()).Batch + 1));
                Log.AddRange(batch.Events);
                if (host) foreach (var ask in batch.Events.Where(e => e.Kind == "awaiting")) Log.Add(Game.RespondAutonomy(new(ask.ActorId, ask.Step!.Token, Refuses == null || ask.Step.ActionId != Refuses)));
                foreach (var e in Watches ? [] : Log.Skip(seen).ToArray())
                    if (e.Kind == "completed" && e.Step?.ActionId == "pick") Count("meals", meals += 2);
                    else if (e.Kind == "completed" && e.Step?.ActionId == "raise" && ++Built % 8 == 0) Count("places", ++places);
                seen = Log.Count;
                if (reopen) Reopen();
            }
            return this;
        }
        private int seen;
        public void Dispose() => Game.Dispose();
    }

    private static GroupPlan FoodAndRest(GroupWorkers? workers = null, int importance = 40, int pressing = 80) => new(North, 1, "camp",
        [new("food", "meals", 90) { Each = 3, SafeEach = 1 }, new("rest", "places", 60) { Each = 1 }]) { Workers = workers, Importance = importance, PressingImportance = pressing };

    // Two share a camp. Everybody should have a place to sleep, so they build one, and nobody tells them to. Food runs low in the middle of it. They gather until there's enough, and then the same building goes on. After that there's nothing to do, and nobody does anything.
    private static void TheyDoIt(string directory)
    {
        string? first = null;
        foreach (string execution in new[] { "sim", "host" }) foreach (int step in new[] { 1, 5 }) foreach (bool reopen in new[] { false, true }) foreach (string? encoding in reopen ? new[] { null, "br1", "br2" } : [null])
        {
            string name = $"{execution}, steps of {step}, opened again {reopen}, {encoding}";
            using var camp = new Camp(Path.Combine(directory, $"they-{execution}-{step}-{reopen}-{encoding}.sim"), 2, meals: 6, places: 1, step: step, reopen: reopen, execution: execution, encoding: encoding);
            Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            camp.Offer("build", 1, "rest", "raise", "plot-hill"); camp.Offer("gather", 1, "food", "pick", "wood-lake");
            Require(camp.Project("build").Workers == null && camp.Work("m0", "build") == null, "Nobody has begun before time goes on.");
            camp.To(15);
            Require(camp.Project("build") is { State: "chosen", Workers: ["m0", "m1"] } && camp.Did("raise").Distinct().Count() == 2 && camp.Work("m0", "build") is { Rule: { Importance: 40, Authority: North, Period: 12 } }, $"{name}: both build. {Text(camp.Plan)}");
            int built = camp.Did("raise").Length;
            camp.Eat(5);
            camp.To(20);
            Require(camp.Project("gather") is { State: "chosen", Workers: ["m0", "m1"] } && camp.Project("build") is { State: "waiting", Workers: null, Because.Id: "food" } && camp.Work("m0", "gather") is { Rule.Importance: 80 } && camp.Work("m0", "build") == null, $"{name}: food comes first. {Text(camp.Plan)}");
            camp.To(60);
            Require(camp.Did("pick").Length is 3 or 4 && camp.Plan.Lacks[0] is { Points: 0 }, $"{name}: there's enough again. {camp.Did("pick").Length} {Text(camp.Plan)}");
            camp.To(130);
            Require(camp.Did("raise").Length > built && camp.Plan is { Choice: null, Lacks: [_, { Points: 0 }] } && camp.Built is 8 or 9, $"{name}: the place to sleep is done. {camp.Built} {Text(camp.Plan)}");
            Require(camp.Plan.Projects.All(p => p.Workers == null) && camp.Work("m0", "build") == null && camp.Did("raise", 115).Length == 0 && camp.Did("nap").Length > 2, $"{name}: nobody has anything to do. {Text(camp.Plan)}");
            if (execution == "sim" && step == 1)
            {
                string life = string.Join(" ", camp.Log.Where(e => e.Kind == "completed").Select(e => $"{e.Tick}{e.ActorId}{e.Step?.ActionId}"));
                Require((first ??= life) == life, $"{name}: {life} instead of {first}");
            }
        }
    }

    // One big step and many small ones, with counts that only change between them. Whoever works, when, and what's in the save is the same.
    private static void AnyStep(string directory)
    {
        string? first = null;
        foreach (int step in new[] { 100, 1, 7 })
        {
            using var camp = new Camp(Path.Combine(directory, $"step-{step}.sim"), 5, meals: 15, places: 1, step: step) { Watches = true };
            camp.Game.SetGroupPlan(FoodAndRest(new(1, 50))); camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 40); camp.Offer("gather", 1, "food", "pick", "wood-lake", within: 9);
            var said = new List<string>();
            foreach (long until in new long[] { 100, 200, 300 }) { camp.To(until); said.Add(Text(camp.Plan)); if (until == 100) { camp.Join("late"); camp.Eat(12); } else if (until == 200) camp.Eat(-20); }
            string save = "";
            SaveEdits.Edited(camp.Game.ExportCheckpointBytes(), s => { save = s["behavior"]!["groups"]!.ToJsonString() + s["behavior"]!["autonomy"]!["minds"]!.AsArray().Aggregate("", (all, m) => all + m!["goals"]?.ToJsonString()); });
            string life = string.Join(" ", camp.Log.Where(e => e.Kind == "completed").OrderBy(e => e.Tick).ThenBy(e => e.ActorId, StringComparer.Ordinal).Select(e => $"{e.Tick}{e.ActorId}{e.Step?.ActionId}"));
            Require((first ??= life + save) == life + save, $"Steps of {step}: {life + save}\ninstead of\n{first}");
        }
    }

    // Of ten, four are enough. They ask those who are best at it and like it. If there are only two, both work, also if neither of them likes it.
    private static void TheBestFirst(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "best.sim"), 10, meals: 30, places: 1, more: "skills");
        for (int i = 0; i < 10; i++) camp.Game.SetStartingSkill(new($"start{i}", camp.Now, $"m{i}", "craft", i is 7 or 8 or 9 ? 300 : 100, "game"));
        foreach (var (who, likes) in new[] { ("m9", -100), ("m3", 100), ("m4", 60) }) camp.Game.SetInclination(new(who, "building", likes, 1, camp.Now, "game"));
        camp.Game.SetGroupPlan(FoodAndRest(new(2, 40))); camp.Offer("build", 1, "rest", "raise", "plot-hill", family: "building", skill: "craft");
        // M5 has only begun to learn it, but has a gift for it.
        camp.Game.SetSkillTalent(new("gift", camp.Now, "m5", "craft", 15_000, "born"));
        camp.To(1);
        Require(camp.Project("build").Workers is ["m3", "m4", "m5", "m7"], $"Four of ten: {Text(camp.Project("build"))}");
        camp.To(60);
        Require(camp.Did("raise").Distinct().Order(StringComparer.Ordinal).SequenceEqual(["m3", "m4", "m5", "m7"]), $"Only they have worked: {string.Join(" ", camp.Did("raise"))}");
        // No more than one at once.
        using var one = new Camp(Path.Combine(directory, "one.sim"), 10, meals: 30, places: 1);
        one.Game.SetGroupPlan(FoodAndRest(new(2, 40))); one.Offer("build", 1, "rest", "raise", "plot-hill", most: 1);
        Require(one.To(1).Project("build").Workers is ["m0"], $"There's only room for one: {Text(one.Project("build"))}");
        // The kind of work can be enough to decide.
        using var fond = new Camp(Path.Combine(directory, "likes.sim"), 10, meals: 30, places: 1);
        fond.Game.SetInclination(new("m6", "building", 50, 1, fond.Now, "game"));
        fond.Game.SetGroupPlan(FoodAndRest(new(1, 0))); fond.Offer("build", 1, "rest", "raise", "plot-hill", family: "building");
        Require(fond.To(1).Project("build").Workers is ["m6"] && fond.To(40).Game.InclinationStatus(new("m6")).Actors.Single().FamilyExperience.Single() is { Family: "building", Wins: >= 2 }, $"M6 likes it, and each share counts: {Text(fond.Project("build"))}");
        using var two = new Camp(Path.Combine(directory, "two.sim"), 2, meals: 6, places: 1);
        foreach (string who in new[] { "m0", "m1" }) two.Game.SetInclination(new(who, "building", -100, 1, two.Now, "game"));
        two.Game.SetGroupPlan(FoodAndRest(new(2, 40))); two.Offer("build", 1, "rest", "raise", "plot-hill", family: "building");
        two.To(30);
        Require(two.Did("raise").Distinct().Count() == 2, $"Somebody has to: {string.Join(" ", two.Did("raise"))}");
    }

    // Whoever dies or leaves is replaced by somebody else, and whoever still works keeps their commitment. If there's nobody else, the others go on alone until somebody new comes.
    private static void SomebodyElse(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "else.sim"), 3, meals: 9, places: 0) { Watches = true };
        camp.Game.SetGroupPlan(FoodAndRest(new(2, 0))); camp.Offer("build", 1, "rest", "raise", "plot-hill");
        camp.To(3);
        Require(camp.Project("build").Workers is ["m0", "m1"], $"Setup: two of three. {Text(camp.Plan)}");
        var before = camp.Work("m1", "build")!.Rule;
        camp.Game.RecordLifecycle(new("seed0", camp.Now, "m0", "seed", "adult")); camp.Game.RecordLifecycle(new("seed1", camp.Now, "m1", "seed", "adult")); camp.Game.RecordLifecycle(new("seed2", camp.Now, "m2", "seed", "adult"));
        while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step != null) camp.To(camp.Now + 1);
        camp.Game.RecordLifecycle(new("end", camp.Now, "m0", "death"));
        camp.To(camp.Now + 1);
        Require(camp.Project("build").Workers is ["m1", "m2"] && camp.Work("m1", "build")!.Rule == before, $"M2 instead of M0: {Text(camp.Plan)}");
        Require(camp.Game.BindActor(new("m2", "m2", "person", ExpectedRevision: 1)), "Setup: M2 leaves them.");
        camp.To(camp.Now + 1);
        Require(camp.Project("build").Workers is ["m1"] && camp.Work("m2", "build") == null, $"M1 alone: {Text(camp.Plan)}");
        camp.Reopen();
        camp.To(camp.Now + 10); camp.Join("new");
        Require(camp.To(camp.Now + 1).Project("build").Workers is ["m1", "new"], $"Somebody new: {Text(camp.Plan)}");
    }

    // The game changes the offer, or says that it's over. Nobody goes on with the old work.
    private static void AnotherOffer(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "offer.sim"), 2, meals: 6, places: 1) { Watches = true };
        camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("build", 1, "rest", "raise", "plot-hill", family: "building");
        camp.To(3);
        camp.Offer("build", 2, "rest", "pick", "wood-lake", within: 20, family: "building");
        camp.To(4);
        Require(camp.Project("build").Workers is ["m0", "m1"] && camp.Work("m0", "build") is { Rule: { ActionId: "pick", TargetId: "wood-lake", Period: 20 } } &&
            camp.Game.ReadAutonomy(new("m0")).Actor!.Goals!.Count(g => g.Rule.Active) == 1, $"Something else now: {Text(camp.Game.ReadAutonomy(new("m0")).Actor!.Goals)}");
        int liked = Liking(camp, "m0");
        Require(camp.Game.ReportProject(new(North, "build", 2, camp.Now, "failed")), "Setup: it failed.");
        int less = Liking(camp, "m0");
        Require(less < liked && camp.To(5).Work("m0", "build") == null && camp.Project("build") is { State: "failed", Workers: null }, $"All for nothing: {Text(camp.Plan)}");
        // The game carries it out itself again.
        Require(camp.Game.OfferProject(new(North, "build", 3, ["rest"]) { ActionId = "raise", TargetId = "plot-hill", Within = 12 }) && camp.To(6).Project("build").Workers is ["m0", "m1"], $"Setup: they work again. {Text(camp.Plan)}");
        Require(camp.Game.OfferProject(new(North, "build", 4, ["rest"])), "Setup: without them.");
        // Right between two steps they still have their commitments. That can be saved.
        camp.Reopen();
        Require(camp.To(7).Project("build") is { State: "chosen", Workers: null } && camp.Work("m0", "build") == null, $"The game's turn: {Text(camp.Plan)}");
        // If the game refuses it, that's nobody's fault.
        Require(camp.Game.OfferProject(new(North, "build", 5, ["rest"]) { ActionId = "raise", TargetId = "plot-hill", Within = 12, Family = "building" }) && camp.To(8).Project("build").Workers != null, "Setup: once more.");
        less = Liking(camp, "m0");
        Require(camp.Game.ReportProject(new(North, "build", 5, camp.Now, "refused")) && Liking(camp, "m0") == less, "Nobody has failed.");
    }

    private static string Refused(Action call)
    {
        try { call(); return "nothing"; }
        catch (ArgumentException e) { return e.Message; }
    }

    private static void WrongCalls(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "wrong.sim"), 2, meals: 6, places: 1);
        foreach (var (plan, why) in new[]
        {
            (FoodAndRest() with { Importance = 0 }, "importance from 1 to 100"), (FoodAndRest() with { PressingImportance = 101 }, "importance from 1 to 100"),
            (FoodAndRest(new(0, 0)), "at least one worker"), (FoodAndRest(new(-1, 50)), "at least one worker"), (FoodAndRest(new(1, 101)), "a percentage up to 100")
        })
            Require(Refused(() => camp.Game.SetGroupPlan(plan)).Contains(why, StringComparison.Ordinal), $"{why}: {Refused(() => camp.Game.SetGroupPlan(plan))}");
        camp.Game.SetGroupPlan(FoodAndRest());
        var offer = new ProjectOffer(North, "build", 1, ["rest"]) { ActionId = "raise", TargetId = "plot-hill", Within = 12 };
        foreach (var (wrong, why) in new[]
        {
            (offer with { ActionId = null }, "needs an action"), (offer with { ActionId = "fly" }, "Unknown action"), (offer with { TargetId = null }, "Unknown target"), (offer with { TargetId = "moon" }, "Unknown target"),
            (offer with { TargetId = "wood-lake" }, "not one for this action"), (offer with { Within = null }, "A share is done within"), (offer with { Within = 2 }, "A share is done within"), (offer with { Most = 0 }, "at least one"), (offer with { Family = " " }, "nonblank")
        })
            Require(Refused(() => camp.Game.OfferProject(wrong)).Contains(why, StringComparison.Ordinal), $"{why}: {Refused(() => camp.Game.OfferProject(wrong))}");
        Require(camp.Game.OfferProject(offer), "Setup: an offer.");
        camp.To(2);
        // The commitment belongs to the group. The game can't change it, take it back or make one of its own that looks like it.
        var work = camp.Work("m0", "build")!.Rule;
        Require(Refused(() => camp.Game.SetCommitment(work with { Revision = 2, Active = false })) == "Only a group gives its members work on a project." &&
            Refused(() => camp.Game.SetCommitment(work with { Revision = 2, Active = false, ProjectId = null })).Contains("That's work for a group", StringComparison.Ordinal) && camp.Work("m0", "build")!.Rule == work, "It's the group's.");
    }

    // There's a bit less food than they want, so they gather without any hurry. Then it runs low. From the next tick on it's more important to everybody who gathers, but not before time goes on.
    private static void MoreImportant(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "important.sim"), 2, meals: 5, places: 2, more: "") { Watches = true };
        camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("gather", 1, "food", "pick", "wood-lake");
        // Somebody has to be at home to see it.
        for (camp.To(3); camp.Game.ReadAutonomy(new("m0")).Actor is not { Place: "camp", Step: null };) camp.To(camp.Now + 1);
        Require(camp.Work("m0", "gather") is { Rule: { Importance: 40, Revision: 1 } }, $"Setup: no hurry. {Text(camp.Plan)}");
        camp.Game.DefineAction(new("watch", 1, "bed", 1, 2, [new("rest", 30)]) { AgreementOnly = true });
        Require(camp.Game.SubmitOffer(new("night", 1, "m0", "m1", "guild", camp.Now + 1, [new("t", "watch", 1, "bed-camp", camp.Now + 30, camp.Now + 40)])), "Setup: an offer.");
        var answer = camp.Game.ConsiderOffer(new("night", 1, "m0", "guild"));
        Require(answer.Token != null && camp.Game.AuthorizeOffer(new("night", 1, "m0", "guild", answer.TermId!, answer.Token, true)), $"Setup: M0 agrees. {answer.Decision} {answer.Reason}");
        camp.Eat(4);
        Require(camp.Plan.Lacks[0].Pressing == true && camp.Work("m0", "gather") is { Rule: { Importance: 40, Revision: 1 } }, $"Not before time goes on: {Text(camp.Plan)}");
        camp.To(camp.Now + 1);
        // M0 has agreed on something else for later in the meantime. That's no reason to drop out.
        Require(camp.Work("m0", "gather") is { Rule: { Importance: 80, Revision: 2, Start: 0 } } && camp.Work("m1", "gather") is { Rule.Importance: 80 } && camp.Project("gather").Workers is ["m0", "m1"], $"Now they hurry: {Text(camp.Plan)}");
        camp.To(camp.Now + 50);
        Require(camp.Did("watch") is ["m0"], $"M0 keeps both: {string.Join(" ", camp.Log.Where(e => e.ActorId == "m0" && e.Kind == "completed").Select(e => $"{e.Tick}{e.Step?.ActionId}"))}");
    }

    // M0 belongs to two groups. When one of them is done, the work for the other one goes on, although it has the same name. A child isn't asked, and neither is somebody who gets nothing out of the action at all.
    private static void WhoCan(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "can.sim"), 1, meals: 0, places: 0) { Watches = true };
        Require(camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North, "south"], ExpectedRevision: 1)), "Setup: two groups.");
        foreach (string group in new[] { North, "south" })
        {
            camp.Game.SetGroupPlan(FoodAndRest() with { AffiliationId = group, Lacks = [FoodAndRest().Lacks[1]] });
            Require(camp.Game.OfferProject(new(group, "build", 1, ["rest"]) { ActionId = "raise", TargetId = "plot-hill", Within = 12 }), "Setup: an offer.");
        }
        camp.To(3);
        GoalState[] Both() => [.. camp.Game.ReadAutonomy(new("m0")).Actor!.Goals!.Where(g => g.Rule.Active)];
        Require(Both().Select(g => g.Rule.Authority).SequenceEqual([North, "south"]), $"Setup: work for both. {Text(Both())}");
        Require(camp.Game.ReportProject(new(North, "build", 1, camp.Now, "done")), "Setup: one of them is done.");
        camp.To(4);
        Require(Both() is [{ Rule.Authority: "south" }], $"Only for the south: {Text(Both())}");
        using var young = new Camp(Path.Combine(directory, "young.sim"), 1, meals: 0, places: 0) { Watches = true };
        young.Game.BindActor(new("kid", "kid", "person", Affiliations: [North])); young.Game.AddNeed(new("kid", "rest", 90)); young.Game.AddNeed(new("kid", "use", 100)); young.Game.EnrollActor(new("kid", "camp"));
        young.Game.BindActor(new("other", "other", "person", Affiliations: [North])); young.Game.AddNeed(new("other", "rest", 90)); young.Game.EnrollActor(new("other", "camp"));
        young.Game.RecordLifecycle(new("seed0", 0, "m0", "seed", "adult")); young.Game.RecordLifecycle(new("seed1", 0, "other", "seed", "adult")); young.Game.RecordLifecycle(new("seed2", 0, "kid", "seed", "child", NeedsCare: true, CanWork: false, GuardianId: "m0"));
        young.Game.SetGroupPlan(FoodAndRest()); young.Offer("build", 1, "rest", "raise", "plot-hill");
        Require(young.To(3).Project("build").Workers is ["m0"], $"A child and somebody without that need: {Text(young.Plan)}");
    }

    // Whoever has promised too much already isn't asked again and again. As soon as the group changes, they are.
    private static void TooBusy(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "busy.sim"), 2, meals: 6, places: 0) { Watches = true };
        for (int i = 0; i < 32; i++) Require(camp.Game.SetCommitment(new("m1", $"job{i}", "guild", 1, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp")), "Setup: a full agenda.");
        camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("build", 1, "rest", "raise", "plot-hill");
        camp.To(5);
        Require(camp.Project("build").Workers is ["m0"], $"M1 has too much to do: {Text(camp.Plan)}");
        for (int i = 0; i < 32; i++) camp.Game.SetCommitment(new("m1", $"job{i}", "guild", 2, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp") { Active = false });
        Require(camp.To(7).Project("build").Workers is ["m0"], $"Nobody asks again: {Text(camp.Plan)}");
        camp.Join("new");
        Require(camp.To(8).Project("build").Workers is ["m0", "m1", "new"], $"Somebody new, and M1 has time: {Text(camp.Plan)}");
    }

    // So many percent, rounded up.
    private static void HowMany(string directory)
    {
        foreach (var (least, percent, most, expected) in new (int, int, int?, int)[] { (0, 10, null, 1), (0, 41, null, 3), (0, 40, null, 2), (4, 10, null, 4), (0, 100, 2, 2) })
        {
            using var camp = new Camp(Path.Combine(directory, $"many-{least}-{percent}-{most}.sim"), 5, meals: 15, places: 1, step: 5) { Watches = true };
            Require(camp.Game.SetGroupPlan(FoodAndRest(new(least, percent))), "Setup: a plan.");
            camp.Offer("build", 1, "rest", "raise", "plot-hill", most: most);
            camp.To(20); camp.Reopen(); camp.To(25);
            Require((camp.Project("build").Workers?.Length ?? 0) == expected && camp.Did("raise").Distinct().Count() == expected, $"{least}, {percent} % of five, {most}: {expected}. {Text(camp.Project("build"))}");
        }
        // Five work, and then there's only room for two. The two who suit it best go on.
        using var full = new Camp(Path.Combine(directory, "room.sim"), 5, meals: 15, places: 1) { Watches = true };
        foreach (var (who, likes) in new[] { ("m1", -20), ("m3", 80), ("m4", 50) }) Require(full.Game.SetInclination(new(who, "building", likes, 1, 0, "guild")), "Setup: a liking.");
        Require(full.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
        full.Offer("build", 1, "rest", "raise", "plot-hill", family: "building");
        Require(full.To(20).Project("build").Workers?.Length == 5, "Setup: all of them.");
        full.Offer("build", 2, "rest", "raise", "plot-hill", family: "building", most: 2);
        full.To(26); int before = full.Did("raise").Length;
        Require(full.Project("build").Workers is ["m3", "m4"] && full.To(60).Did("raise", 27).Distinct().Order().SequenceEqual(["m3", "m4"]) && before > 0, $"Only two: {Text(full.Project("build"))} {string.Join(" ", full.Did("raise", 27))}");
        // They all leave, one after another. That's nobody, and a save still opens.
        foreach (string who in new[] { "m0", "m1", "m2", "m3", "m4" }) { Require(full.Game.BindActor(new(who, who, "person", ExpectedRevision: 1, Affiliations: ["south"])), "Setup: they leave."); full.To(full.Now + 3); }
        Require(full.Project("build").Workers == null && full.Plan.Members == 0, $"Nobody is left: {Text(full.Plan)}");
        full.Reopen(); full.To(full.Now + 20);
        Require(full.Did("raise", full.Now - 15).Length == 0, "Nobody works for a group they've left.");
        // A plan for fewer does the same, and so does a smaller group.
        foreach (bool plan in new[] { true, false })
        {
            using var fewer = new Camp(Path.Combine(directory, $"fewer-{plan}.sim"), 5, meals: 15, places: 1) { Watches = true };
            foreach (var (who, likes) in new[] { ("m2", -20), ("m3", 80), ("m4", 50) }) Require(fewer.Game.SetInclination(new(who, "building", likes, 1, 0, "guild")), "Setup: a liking.");
            Require(fewer.Game.SetGroupPlan(FoodAndRest(new(1, 60))), "Setup: a plan.");
            fewer.Offer("build", 1, "rest", "raise", "plot-hill", family: "building");
            Require(fewer.To(20).Project("build").Workers is ["m0", "m3", "m4"], $"Setup: three of five. {Text(fewer.Project("build"))}");
            if (plan) Require(fewer.Game.SetGroupPlan(FoodAndRest(new(1, 40)) with { Revision = 2 }), "Setup: another plan.");
            else foreach (string who in new[] { "m1", "m2" }) Require(fewer.Game.BindActor(new(who, who, "person", ExpectedRevision: 1, Affiliations: ["south"])), "Setup: they leave.");
            Require(fewer.To(30).Project("build").Workers is ["m3", "m4"] && fewer.Work("m0", "build") == null, $"Two are enough: {Text(fewer.Project("build"))}");
        }
    }

    // The action means something else in its next version. A save with the older offer still opens, during the work and long after.
    private static void NewAction(string directory)
    {
        foreach (bool over in new[] { false, true })
        {
            using var camp = new Camp(Path.Combine(directory, $"action-{over}.sim"), 2, meals: 6, places: 1) { Watches = true };
            Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            camp.Offer("build", 1, "rest", "raise", "plot-hill");
            camp.To(10);
            if (over) Require(camp.Game.ReportProject(new(North, "build", 1, camp.Now, "done")), "Setup: it's done.");
            bool Changed() { try { camp.Game.DefineAction(new("raise", 2, "wood", 1, 3, [new("use", 1)])); return true; } catch (ArgumentException) { return false; } }
            for (int i = 0; i < 40 && !Changed(); i++) camp.To(camp.Now + 1);
            string before = Text(camp.Plan);
            camp.Reopen();
            Require(Text(camp.Plan) == before && camp.To(camp.Now + 20).Did("raise", camp.Now - 15).Length == 0, "It opens, and nobody builds with that any more.");
        }
    }

    // A worker leaves with a caravan. Somebody else takes over, and whoever comes back has nothing to do with it any more.
    private static void OnTheRoad(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "road.sim"), 3, meals: 9, places: 1, more: "network") { Watches = true };
        foreach (string town in new[] { "alpha", "beta" }) Require(camp.Game.DefineSettlement(new($"def-{town}", 0, town)), "Setup: a town.");
        Require(camp.Game.DefineRoute(new("def-road", 0, "road", "alpha", "beta", 20, 4)) && camp.Game.SetGroupPlan(FoodAndRest(new(1, 0))), "Setup: a road and a plan.");
        camp.Offer("build", 1, "rest", "raise", "plot-hill");
        Require(camp.To(20).Project("build").Workers is ["m0"], "Setup: M0 builds.");
        bool Leaves() { try { return camp.Game.DispatchCaravan(new("leave", camp.Now, "caravan", "road", "alpha", "beta", "m0")); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; } }
        for (int i = 0; i < 40 && !Leaves(); i++) camp.To(camp.Now + 1);
        camp.To(camp.Now + 3);
        Require(camp.Project("build").Workers is ["m1"] && camp.Work("m0", "build") == null, $"M1 takes over: {Text(camp.Project("build"))}");
        camp.Reopen();
        Require(camp.Game.ReportProject(new(North, "build", 1, camp.Now, "done")), "Setup: it's done.");
        camp.To(camp.Now + 25);
        Require(camp.Game.ArriveCaravan(new("back", camp.Now, "caravan")), "Setup: M0 is back.");
        long back = camp.Now;
        Require(camp.To(back + 80).Did("raise", back).Length == 0 && camp.Did("nap", back).Contains("m0"), $"Nobody builds any more: {string.Join(" ", camp.Did("raise", back))}");
    }

    // They keep their word, however important the work is, and do their share after that. Another commitment comes first if there's still time for the share. If not, the one that's worth more to them counts, as between any two.
    private static void TheirWordFirst(string directory)
    {
        foreach (int importance in new[] { 10, 50, 80, 100 }) foreach (bool word in new[] { true, false }) foreach (var (within, start, end, takes) in new[] { (40, 42, 45, 2), (8, 42, 45, 2), (8, 44, 47, 2), (8, 40, 45, 4) })
        {
            using var camp = new Camp(Path.Combine(directory, $"word-{importance}-{word}-{within}-{start}.sim"), 2, meals: 6, places: 1) { Watches = true };
            camp.Game.DefineAction(new("watch", 1, "bed", 1, takes, [new("rest", 10)]) { AgreementOnly = word ? true : null });
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: importance)), "Setup: a plan.");
            camp.Offer("build", 1, "rest", "raise", "plot-hill", within: within);
            camp.To(30);
            while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step != null) camp.To(camp.Now + 1);
            if (word)
            {
                Require(camp.Game.SubmitOffer(new("night", 1, "m0", "m1", "guild", 40, [new("t", "watch", 1, "bed-camp", start, end)])), "Setup: an offer.");
                var answer = camp.Game.ConsiderOffer(new("night", 1, "m0", "guild"));
                Require(answer.Token != null && camp.Game.AuthorizeOffer(new("night", 1, "m0", "guild", answer.TermId!, answer.Token, true)), $"Setup: M0 agrees. {answer.Reason}");
            }
            else Require(camp.Game.SetCommitment(new("m0", "night", "guild", 1, "watch", start, end, 45, "bed-camp")), "Setup: something else to do.");
            camp.To(80);
            var did = camp.Log.Where(e => e.ActorId == "m0" && e.Kind == "completed" && e.Tick >= 40).Select(e => (e.Tick, Action: e.Step!.ActionId!)).ToArray();
            bool kept = did.Any(d => d.Action == "watch"), later = did.Any(d => d.Action == "raise" && d.Tick > end);
            Require(kept == (word || within == 40 || importance == 10) && later, $"{importance}, their word {word}, within {within}, from {start}: {string.Join(" ", did)}");
        }
    }

    // What they've promised comes first, but only what they'd really do now.
    private static void WhatComesFirst(string directory)
    {
        string[] Does(string name, string action, string target, int within, int at, Action<Camp> also, Action<Camp>? before = null)
        {
            using var camp = new Camp(Path.Combine(directory, $"first-{name}.sim"), 2, meals: 6, places: 1) { Watches = true };
            camp.Game.DefineAction(new("watch", 1, "bed", 1, 2, [new("rest", 10)]) { AgreementOnly = true });
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: 100)), "Setup: a plan.");
            before?.Invoke(camp);
            if (action != "") camp.Offer("build", 1, "rest", action, target, within: within);
            camp.To(at);
            while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step != null) camp.To(camp.Now + 1);
            Require(camp.Now <= 41, $"Setup: M0 is free. {camp.Now}");
            also(camp);
            return [.. camp.To(80).Log.Where(e => e.ActorId == "m0" && e.Kind == "completed" && e.Tick > 40).Select(e => $"{e.Tick} {e.Step!.ActionId}")];
        }
        // They're so tired that sleep comes even before their word. Then they sleep, as they would without the work.
        void Tired(Camp camp)
        {
            Require(camp.Game.SubmitOffer(new("night", 1, "m0", "m1", "guild", 40, [new("t", "watch", 1, "bed-camp", 42, 47)])), "Setup: an offer.");
            var answer = camp.Game.ConsiderOffer(new("night", 1, "m0", "guild"));
            Require(answer.Token != null && camp.Game.AuthorizeOffer(new("night", 1, "m0", "guild", answer.TermId!, answer.Token, true)), $"Setup: M0 agrees. {answer.Reason}");
            Require(camp.To(41).Game.ReadAutonomy(new("m0")).Actor!.Step == null, "Setup: M0 waits.");
            camp.Game.ReportNeedDelta(new("camp", "tired", "m0", "rest", 2 - camp.Game.ReadBehavior(new("m0")).Levels!.Single(l => l.NeedId == "rest").Level, camp.Now, "guild", "awake", Wake: false));
        }
        string[] both = Does("both", "raise", "plot-hill", 40, 30, Tired), without = Does("without", "", "", 0, 30, Tired);
        Require(without[0] == "46 nap" && both[0] == without[0], $"Sleep first: {string.Join(", ", both)} and without work {string.Join(", ", without)}");
        // They'd never do this, so nothing waits for it.
        string[] never = Does("never", "raise", "plot-hill", 40, 30, camp => Require(camp.Game.SetCommitment(new("m0", "cost", "guild", 1, "nap", 40, 45, 50, "bed-camp", EstimatedCost: 10_000)), "Setup: not worth it."));
        Require(never[0] == "45 raise", $"Nothing waits for what isn't worth it: {string.Join(", ", never)}");
        // They can't start this now, because then they'd be late for something more important. The share is shorter, so there's time for it.
        string[] shorter = Does("shorter", "pick", "wood-lake", 41, 30, camp =>
        {
            Require(camp.Game.SetCommitment(new("m0", "long", "guild", 1, "raise", 41, 47, 50, "plot-hill")) && camp.Game.SetCommitment(new("m0", "supper", "guild", 1, "nap", 47, 51, 100, "bed-camp")), "Setup: something long, and something important.");
        });
        Require(shorter[0] == "45 pick" && shorter[1] == "51 nap", $"There's time for the share: {string.Join(", ", shorter)}");
        // They can sleep in the camp or on the hill. After the share it's too late for the camp, but not for the hill, where they are then.
        string[] either = Does("either", "raise", "plot-hill", 41, 30, camp => Require(camp.Game.SetCommitment(new("m0", "sleep", "guild", 1, "nap", 41, 51, 50)), "Setup: some sleep."),
            camp => { camp.Game.SupplyTarget(new("bed-hill", "bed", 900, 1)); camp.Attach("hill", "bed-hill"); });
        Require(either is ["46 raise", "50 nap", ..], $"The share, and then sleep on the hill: {string.Join(", ", either)}");
    }

    // What they've promised is five ticks away, and the work is at home. The next share opens while they'd be on the way. There's time for both.
    private static void WordFarAway(string directory)
    {
        foreach (int importance in new[] { 10, 50, 100 }) foreach (bool word in new[] { true, false }) foreach (var (place, start, end, within) in new[] { ("seen", 56, 66, 20), ("seen", 62, 66, 20), ("seen", 56, 66, 7), ("told", 62, 66, 20), ("unseen", 56, 70, 20) })
        {
            // Nobody gives their word for a place they don't know.
            if (word && place != "seen") continue;
            // With so little time for each share there's none left for the next one. Only their word comes before it even then.
            if (!word && within == 7) continue;
            string name = $"{importance}, their word {word}, {place}, from {start} to {end}";
            using var camp = new Camp(Path.Combine(directory, $"far-{importance}-{word}-{place}-{start}-{within}.sim"), 0, meals: 6, places: 1) { Watches = true };
            camp.Road("camp", "lake", 5); camp.Game.DefineNeed(new("fun", 100, 0));
            foreach (string who in new[] { "m0", "m1" }) { camp.Game.BindActor(new(who, who, "person", Affiliations: [North])); camp.Game.AddNeed(new(who, "use", 100)); camp.Game.AddNeed(new(who, "fun", word ? 20 : 100)); camp.Game.EnrollActor(new(who, "camp")); }
            camp.Game.DefineAction(new("watch", 1, "bed", 1, 3, [new("fun", 10)]) { AgreementOnly = word ? true : null });
            foreach (var (target, resource, site) in new[] { ("bed-lake", "bed", "lake"), ("plot-camp", "plot", "camp") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach(site, target); }
            if (place == "seen") foreach (var (from, to) in new[] { (0, 25), (30, 33), (40, 44) }) Require(camp.Game.SetCommitment(new("m0", $"look-{from}", "guild", 1, "pick", from, to, 100, "wood-lake")), "Setup: M0 has been there, and waits there now.");
            else Require(camp.Game.SetCommitment(new("m0", "hill", "guild", 1, "raise", 0, 25, 100, "plot-hill")), "Setup: M0 knows that it isn't on the hill.");
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: importance)), "Setup: a plan.");
            camp.To(37);
            Require(camp.Game.ReadAutonomy(new("m0")).Actor is { Step: null } m0 && m0.Place == (place == "seen" ? "lake" : "camp"), $"Setup: M0 waits. {name}");
            string goal = "night";
            if (word) goal = camp.Agree("m0", "m1", new("t", "watch", 1, "bed-lake", start, end));
            else Require(camp.Game.SetCommitment(new("m0", goal, "guild", 1, "watch", start, end, 50, "bed-lake")), "Setup: something else to do.");
            if (place == "told") Require(camp.Game.ReportDirection(new("m0", goal, 1, 1, camp.Now, 100, "lake", "bed-lake", "guild", "observed")), "Setup: M0 knows where.");
            // Something small to do that would keep them until it's too late to set off.
            if (place == "told") { camp.Game.DefineAction(new("sweep", 1, "plot", 1, 4, [new("use", 1)])); Require(camp.Game.SetCommitment(new("m0", "small", "guild", 1, "sweep", 55, 60, 5, "plot-camp")), "Setup: something small."); }
            camp.To(40).Offer("build", 1, "rest", "raise", "plot-camp", within: within);
            var did = camp.To(82).Log.Where(e => e.ActorId == "m0" && e.Kind == "completed" && e.Tick > 56).Select(e => (e.Tick, Action: e.Step!.ActionId!)).ToArray();
            Require(did.Any(d => d.Action == "watch" && d.Tick <= end) && (within == 7 || did.Any(d => d.Action == "raise" && d.Tick is > 60 and <= 80)), $"{name}, within {within}: {string.Join(" ", did)}");
        }
    }

    // Nobody has been where the work is. M0 looks for it after what else they've promised if there's time for the share then, and before if there isn't.
    private static void WorkSomewhere(string directory)
    {
        foreach (bool told in new[] { false, true }) foreach (var (within, start, end, does) in new[] { (20, 47, 50, "49 watch, 57 raise"), (15, 47, 50, "48 raise"), (20, 40, 90, "48 raise, 55 watch") })
        {
            using var camp = new Camp(Path.Combine(directory, $"somewhere-{told}-{within}-{start}.sim"), 0, meals: 6, places: 1) { Watches = true };
            camp.Road("camp", "lake", 5); camp.Game.SupplyTarget(new("plot-lake", "plot", 900, 1)); camp.Attach("lake", "plot-lake");
            foreach (string who in new[] { "m0", "m1" }) { camp.Game.BindActor(new(who, who, "person", Affiliations: [North])); camp.Game.AddNeed(new(who, "use", 100)); camp.Game.EnrollActor(new(who, "camp")); }
            camp.Game.DefineAction(new("watch", 1, "bed", 1, 2, [new("use", 1)]));
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: 100)) && camp.Game.SetCommitment(new("m0", "hill", "guild", 1, "raise", 0, 25, 100, "plot-hill")), "Setup: M0 knows that it isn't on the hill.");
            camp.To(40);
            Require(camp.Game.SetCommitment(new("m0", "night", "guild", 1, "watch", start, end, 10, "bed-camp")), "Setup: something else to do.");
            camp.Offer("build", 1, "rest", "raise", "plot-lake", within: within);
            // The same if they've been told where it is.
            camp.To(41);
            if (told) foreach (string who in new[] { "m0", "m1" }) if (camp.Work(who, "build") is { } work) Require(camp.Game.ReportDirection(new(who, work.Rule.GoalId, work.Rule.Revision, 1, camp.Now, 100, "lake", "plot-lake", "guild", "observed")), "Setup: told where.");
            string did = string.Join(", ", camp.To(60).Log.Where(e => e.ActorId == "m0" && e.Kind == "completed" && e.Tick > 40).Select(e => $"{e.Tick} {e.Step!.ActionId}"));
            Require(did.StartsWith(does, StringComparison.Ordinal) && did.Contains("watch", StringComparison.Ordinal) == does.Contains("watch", StringComparison.Ordinal), $"Told {told}, within {within}, from {start}: {did}");
        }
    }

    // The game never lets M0 do what they've agreed on. It stays open for long, and the group doesn't have to wait for it.
    private static void NobodyKeepsIt(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "refused.sim"), 2, meals: 6, places: 1, execution: "host") { Watches = true, Refuses = "watch" };
        camp.Game.DefineAction(new("watch", 1, "bed", 1, 2, [new("rest", 10)]) { AgreementOnly = true });
        Require(camp.Game.SetGroupPlan(FoodAndRest(importance: 40)), "Setup: a plan.");
        camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 20);
        camp.To(40);
        while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step != null) camp.To(camp.Now + 1);
        camp.Agree("m0", "m1", new("t", "watch", 1, "bed-camp", camp.Now + 1, 440));
        var did = camp.To(440).Did("raise", 60);
        int mine = did.Count(who => who == "m0"), other = did.Count(who => who == "m1"), refused = camp.Log.Count(e => e.ActorId == "m0" && e.Kind == "declined" && e.Step?.ActionId == "watch");
        Require(refused > 20 && mine >= 18 && mine == other, $"In 380 ticks M0 did {mine} shares and M1 {other}. {string.Join(" ", camp.Log.Where(e => e.ActorId == "m0").GroupBy(e => e.Kind).Select(g => $"{g.Key} {g.Count()}"))}");
    }

    // What they gather for the group is also their only meal. They don't save it up for the next share.
    private static void WorkIsTheMeal(string directory)
    {
        (int Least, long Shares) Lives(string name, int? within)
        {
            using var camp = new Camp(Path.Combine(directory, $"meal-{name}.sim"), 0, meals: 0, places: 9) { Watches = true };
            camp.Game.DefineNeed(new("food", 100, 2)); camp.Game.DefineResource(new("berry", 1_000_000));
            camp.Game.DefineAction(new("eat", 1, "berry", 1, 2, [new("food", 30)])); camp.Game.SupplyTarget(new("bush", "berry", 900_000, 1));
            camp.Attach("lake", "bush");
            foreach (string who in new[] { "ada", "bob" }) { camp.Game.BindActor(new(who, who, "person", Affiliations: [North])); camp.Game.AddNeed(new(who, "food", 90)); camp.Game.EnrollActor(new(who, "camp")); }
            Require(camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a plan.");
            if (within is int time) camp.Offer("gather", 1, "food", "eat", "bush", within: time);
            int least = 100;
            while (camp.Now < 600) { camp.To(camp.Now + 1); if (camp.Now > 60) least = Math.Min(least, camp.Game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level); }
            return (least, camp.Did("eat", 60).Count(who => who == "ada"));
        }
        var alone = Lives("alone", null);
        Require(alone.Least > 20, $"Setup: without work they've enough. {alone}");
        foreach (int within in new[] { 20, 60 })
            Require(Lives($"within-{within}", within) is var now && now.Least >= alone.Least - 5, $"With one share in {within}: {now}, and without {alone}");
    }

    // Two groups have work for the same person. They do both.
    private static void WorkForTwo(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "two.sim"), 0, meals: 6, places: 1) { Watches = true };
        Require(camp.Game.BindActor(new("ann", "ann", "person", Affiliations: [North, "south"])) && camp.Game.BindActor(new("other", "other", "person")), "Setup: two people.");
        foreach (string who in new[] { "ann", "other" }) { camp.Game.AddNeed(new(who, "rest", 90)); camp.Game.AddNeed(new(who, "use", 100)); camp.Game.EnrollActor(new(who, "camp")); }
        foreach (var (group, importance) in new[] { (North, 90), ("south", 20) }) Require(camp.Game.SetGroupPlan(FoodAndRest(importance: importance, pressing: importance) with { AffiliationId = group, Lacks = [new("rest", "places", 60) { Enough = 9 }] }), "Setup: a plan.");
        camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 60);
        camp.To(30);
        Require(camp.Game.OfferProject(new("south", "wood", 1, ["rest"]) { ActionId = "pick", TargetId = "wood-lake", Within = 8 }), "Setup: other work.");
        camp.To(120);
        var did = camp.Log.Where(e => e.Kind == "completed" && e.Step?.ActionId is "raise" or "pick").Select(e => (e.Tick, Action: e.Step!.ActionId!)).ToArray();
        for (long from = 38; from < 110; from += 8)
            Require(did.Any(d => d.Action == "pick" && d.Tick > from && d.Tick <= from + 8) || did.Any(d => d.Action == "raise" && d.Tick > from - 8 && d.Tick <= from + 8), $"Wood in each eight ticks from {from}: {string.Join(" ", did)}");
        Require(did.Count(d => d.Action == "raise") is 2 or 3, $"And the building: {string.Join(" ", did)}");
    }

    // One share in so many ticks, also if it gets more important or has to wait for a moment while somebody is at it.
    private static void OneShare(string directory)
    {
        foreach (string execution in new[] { "sim", "host" }) foreach (string change in new[] { "", "importance", "waits" })
        {
            using var camp = new Camp(Path.Combine(directory, $"share-{execution}-{change}.sim"), 2, meals: 5, places: 2, execution: execution) { Watches = true };
            camp.Game.BindActor(new("home", "home", "person", Affiliations: [North])); camp.Game.AddNeed(new("home", "rest", 90)); camp.Game.EnrollActor(new("home", "camp"));
            Require(camp.Game.SetGroupPlan(new(North, 1, "camp", [new("food", "meals", 90) { Enough = 20, Safe = 4 }, new("rest", "places", 90) { Enough = 9, Safe = 1 }]) { Workers = new(2, 0), Importance = 40, PressingImportance = 80 }), "Setup: a plan.");
            camp.Offer("gather", 1, "food", "pick", "wood-lake", within: 40); camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 40, effort: 60);
            camp.To(41);
            while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step is not { ActionId: "pick" }) camp.To(camp.Now + 1);
            if (change == "importance") camp.Count("meals", 2);
            if (change == "waits")
            {
                camp.Count("places", 0); camp.To(camp.Now + 1);
                Require(camp.Work("m0", "gather") == null && camp.Work("m0", "build") != null, $"Setup: building comes first. {Text(camp.Plan)}");
                camp.Count("places", 9);
            }
            camp.To(79);
            Require(change == "" || camp.Work("m0", "gather")!.Rule.Revision > 1, "Setup: something has changed.");
            Require(camp.Did("pick", 40).Count(who => who == "m0") == 1, $"{execution}, {change}: {string.Join(" ", camp.Log.Where(e => e.Kind == "completed" && e.ActorId == "m0").Select(e => $"{e.Tick}{e.Step!.ActionId}"))}");
        }
    }

    // The game has given somebody a task that happens to have the same name. That isn't the group's.
    private static void SameName(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "name.sim"), 2, meals: 6, places: 1) { Watches = true };
        Require(camp.Game.SetCommitment(new("m0", "build/1@north", "guild", 1, "nap", 0, 9, 40, "bed-camp", 9)) && camp.Game.SetGroupPlan(FoodAndRest()), "Setup: a task and a plan.");
        camp.Offer("build", 1, "rest", "raise", "plot-hill");
        Require(camp.To(30).Project("build").Workers is ["m1"] && camp.Did("raise").Distinct().Single() == "m1", $"M1 builds alone: {Text(camp.Project("build"))}");
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "broken.sim");
        using var camp = new Camp(slot, 2, meals: 6, places: 1);
        camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("build", 1, "rest", "raise", "plot-hill"); Require(camp.Game.OfferProject(new(North, "talk", 1, ["food"])), "Setup: the game's.");
        camp.To(3);
        Require(!Text(camp.Plan).Contains("null", StringComparison.Ordinal), "Nothing empty is written.");
        camp.Game.Save(); camp.Game.Dispose();
        void Broken(string why, Action<System.Text.Json.Nodes.JsonNode> edit) => SaveEdits.Refuse(camp.Manifest, slot, why, save => edit(save["behavior"]!["groups"]![0]!["projects"]!));
        Broken("Invalid saved workers.", p => p[0]!["workers"] = new System.Text.Json.Nodes.JsonArray());
        Broken("Invalid saved workers.", p => p[0]!["workers"] = new System.Text.Json.Nodes.JsonArray("m1", "m0"));
        Broken("Invalid saved workers.", p => p[0]!["workers"] = new System.Text.Json.Nodes.JsonArray("m0", "zoe"));
        Broken("Invalid saved workers.", p => p[0]!["tooFew"] = "x");
        Broken("Unknown action", p => p[0]!["offer"]!["actionId"] = "fly");
        Broken("at least one", p => p[0]!["offer"]!["most"] = 0);
        // Missing workers aren't a broken save. The group finds somebody when time goes on.
        SaveEdits.Open(camp.Manifest, slot, save => save["behavior"]!["groups"]![0]!["projects"]![0]!.AsObject().Remove("workers"), game =>
        {
            game.AdvanceAutonomy(new(4, 512, game.ReadAutonomy(new()).Batch + 1));
            Require(game.GroupPlanStatus(new(North)).Projects[0].Workers is ["m0", "m1"], Text(game.GroupPlanStatus(new(North))));
        });
    }

    private static int Liking(Camp camp, string who) => camp.Game.InclinationStatus(new(who)).Actors.SingleOrDefault()?.FamilyExperience.FirstOrDefault(f => f.Family == "building")?.MultiplierBps ?? 10_000;

    public static void Check(string directory)
    {
        TheyDoIt(directory);
        AnyStep(directory);
        TheBestFirst(directory);
        SomebodyElse(directory);
        AnotherOffer(directory);
        WrongCalls(directory);
        TooBusy(directory);
        MoreImportant(directory);
        WhoCan(directory);
        HowMany(directory);
        NewAction(directory);
        OnTheRoad(directory);
        TheirWordFirst(directory);
        WordFarAway(directory);
        WorkSomewhere(directory);
        NobodyKeepsIt(directory);
        WhatComesFirst(directory);
        WorkIsTheMeal(directory);
        WorkForTwo(directory);
        OneShare(directory);
        SameName(directory);
        BrokenSaves(directory);
        Console.WriteLine("PASS: #309 the members of a group do what it has chosen");
    }
}
