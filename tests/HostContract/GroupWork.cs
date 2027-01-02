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
            Manifest = new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", .. more.Where(m => m != "")]) { Judgment = "exact", CheckpointEncoding = encoding };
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
        internal void Tag(string site, string tag) => Require(Game.ReviseHabitat(new(++map, "tag", site, tag)), "Setup: a tag.");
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
        internal void Reopen() { Game.Save(); Game.Dispose(); Open(); }
        internal void Open() => Game = EngineSession.Connect(Manifest, slot);

        /// <summary>Time goes on. The game does what a game does: it notices what they've done, and changes the counts.</summary>
        internal string At(string who) => Game.ReadAutonomy(new(who)).Actor!.Place;
        internal Camp Tick() { Log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events); return this; }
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

    // Somebody with a full agenda goes on with the next project, too. It takes the place of the one before, whichever name comes first.
    private static void FullAgenda(string directory)
    {
        // Between two shares or in the middle of one, and the next project can belong to another group.
        foreach (string execution in new[] { "sim", "host" }) foreach (var (first, second) in new[] { ("b", "a"), ("a", "b") }) foreach (bool busy in new[] { false, true }) foreach (string next in new[] { North, "a-group", "z-group" })
        {
            string name = $"{execution}, {first} then {second} for {next}, in the middle of a share {busy}";
            using var camp = new Camp(Path.Combine(directory, $"agenda-{execution}-{first}-{busy}-{next}.sim"), 1, meals: 6, places: 0, execution: execution) { Watches = true };
            if (next != North) Require(camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North, next], ExpectedRevision: 1)), "Setup: a second group.");
            for (int i = 0; i < 31; i++) Require(camp.Game.SetCommitment(new("m0", $"job{i}", "guild", 1, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp")), "Setup: a full agenda.");
            camp.Game.SetGroupPlan(FoodAndRest()); if (next != North) camp.Game.SetGroupPlan(FoodAndRest() with { AffiliationId = next });
            camp.Offer(first, 1, "rest", "raise", "plot-hill", within: 10);
            camp.To(5);
            Require(camp.Project(first).Workers is ["m0"], $"Setup: M0 works. {Text(camp.Plan)}");
            while (camp.Now < 20 || !(camp.Game.ReadAutonomy(new("m0")).Actor!.Step is var step && (busy ? step?.ActionId == "raise" : step == null))) camp.To(camp.Now + 1);
            Require(camp.Game.OfferProject(new(next, second, 1, ["rest"]) { ActionId = "raise", TargetId = "plot-hill", Within = 10 }) && camp.Game.ReportProject(new(North, first, 1, camp.Now, "done")), "Setup: it's done.");
            long from = camp.Now; camp.To(from + 1);
            var goals = camp.Game.ReadAutonomy(new("m0")).Actor!.Goals!;
            Require(camp.Game.GroupPlanStatus(new(next)).Projects.Single(p => p.ProjectId == second).Workers is ["m0"] && goals.Length == (busy ? 33 : 32) && goals.Count(g => g.Rule.ProjectId != null && g.Rule.Active) == 1, $"{name}: M0 goes on with it. {goals.Length} {Text(camp.Plan)}");
            Require(LimitProbe.Row(camp.Game, "commitments").Used == 32 && Refused(() => camp.Game.SetCommitment(new("m0", "more", "guild", 1, "nap", 5_000, 5_005, 1, "bed-camp"))).Contains("reached: 32", StringComparison.Ordinal), $"{name}: that's as much as anybody can take on.");
            // The one they're finishing doesn't count, but 33 that do are too many for a save.
            if (busy && execution == "sim" && next == North) { camp.Game.Save(); camp.Game.Dispose(); SaveEdits.Refuse(camp.Manifest, Path.Combine(directory, $"agenda-{execution}-{first}-{busy}-{next}.sim"), "Invalid saved agenda.", save => save["behavior"]!["autonomy"]!["minds"]![0]!["goals"]!.AsArray().Single(g => (string?)g!["rule"]!["projectId"] == first)!["rule"]!["active"] = true); camp.Open(); }
            else camp.Reopen();
            Require(camp.To(from + 40).Did("raise", from + 6).Length >= 3 && camp.Game.ReadAutonomy(new("m0")).Actor!.Goals!.Length <= 33, $"{name}: {string.Join(", ", camp.Log.Where(e => e.Tick > from && e.Kind == "completed").Select(e => $"{e.Tick} {e.Step!.ActionId}"))}");
            camp.Reopen();
        }
    }

    // The south no longer needs M0, who's still in the middle of a share for it, and the north takes them on. Then the south wants them back. If that would be one too many, it has to wait. Otherwise the world couldn't be saved and opened again.
    private static void WantedBack(string directory)
    {
        foreach (string execution in new[] { "sim", "host" }) foreach (int own in new[] { 30, 31 }) foreach (int wait in new[] { 1, 2, 6 })
        {
            string name = $"{execution}, {own} of the game's own, back after {wait}";
            using var camp = new Camp(Path.Combine(directory, $"back-{execution}-{own}-{wait}.sim"), 1, meals: 9, places: 0, execution: execution) { Watches = true };
            Require(camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North, "south"], ExpectedRevision: 1)), "Setup: two groups.");
            foreach (var (target, resource) in new[] { ("plot-camp", "plot"), ("wood-camp", "wood") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach("camp", target); }
            camp.Game.DefineAction(new("build", 1, "plot", 1, 12, [new("use", 1)]));
            for (int i = 0; i < own; i++) Require(camp.Game.SetCommitment(new("m0", $"job{i}", "guild", 1, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp")), "Setup: a full agenda.");
            foreach (var (group, lack, what, action, target) in new[] { ("south", "rest", "places", "build", "plot-camp"), (North, "food", "meals", "pick", "wood-camp") })
                Require(camp.Game.SetGroupPlan(new(group, 1, "camp", [new(lack, what, 60) { Enough = 9 }]) { Stay = 0 }) && camp.Game.OfferProject(new(group, "work", 1, [lack]) { ActionId = action, TargetId = target, Within = 20 }), "Setup: work for both.");
            string[] Active() => [.. camp.Game.ReadAutonomy(new("m0")).Actor!.Goals!.Where(g => g.Rule.ProjectId != null && g.Rule.Active).Select(g => g.Rule.Authority).Order(StringComparer.Ordinal)];
            camp.To(5); while (camp.Game.ReadAutonomy(new("m0")).Actor!.Step?.ActionId != "build") camp.To(camp.Now + 1);
            Require(Active() is ["south"], $"Setup: M0 builds. {name}: {string.Join(", ", Active())}");
            camp.Count("places", 9); camp.Count("meals", 0); camp.To(camp.Now + wait);
            Require(Active() is [North] && camp.Game.ReadAutonomy(new("m0")).Actor!.Step?.ActionId == "build", $"Setup: M0 finishes it, and then works for the north. {name}: {string.Join(", ", Active())}");
            camp.Count("places", 0);
            for (int i = 0; i < 30; i++)
            {
                camp.To(camp.Now + 1).Reopen();
                Require(own == 30 ? Active() is [North, "south"] : Active() is [North], $"{name}, {camp.Now}: {string.Join(", ", Active())}");
            }
            // As soon as the north has enough, there's room for the south.
            camp.Count("meals", 9); for (int i = 0; i < 20; i++) camp.To(camp.Now + 1).Reopen();
            Require(Active() is ["south"], $"{name}, at last: {string.Join(", ", Active())}");
        }
    }

    // M0 is at the lake, where they like to be, and has given their word to do something there later. A share for the group at home would keep them too long for that. So they don't go home for it only to find that they may not begin.
    private static void StaysAtTheLake(string directory)
    {
        foreach (int start in new[] { 168, 170 })
        {
            using var camp = new Camp(Path.Combine(directory, $"stays-{start}.sim"), 0, meals: 6, places: 0) { Watches = true };
            camp.Road("camp", "lake", 3); camp.Tag("lake", "plaza"); camp.Game.DefineNeed(new("fun", 100, 0));
            foreach (string who in new[] { "m0", "m1" })
            {
                camp.Game.BindActor(new(who, who, "person", Affiliations: [North])); camp.Game.AddNeed(new(who, "use", 100)); camp.Game.AddNeed(new(who, "fun", 90));
                camp.Game.EnrollActor(new(who, "camp") { Discretionary = who == "m0" ? new(true, Cooldown: 1, DwellTicks: 9, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) : null });
            }
            camp.Game.DefineAction(new("watch", 1, "bed", 1, 3, [new("fun", 10)]) { AgreementOnly = true }); camp.Game.DefineAction(new("build", 1, "plot", 1, 13, [new("use", 1)]));
            foreach (var (target, resource, site) in new[] { ("bed-lake", "bed", "lake"), ("plot-camp", "plot", "camp") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach(site, target); }
            Require(camp.Game.SetCommitment(new("m0", "look", "guild", 1, "pick", 0, 25, 100, "wood-lake")) && camp.Game.SetGroupPlan(FoodAndRest(importance: 80)), "Setup: M0 has been at the lake.");
            camp.To(60).Offer("build", 1, "rest", "build", "plot-camp", within: 36);
            string goal = "";
            while (goal == "") { camp.To(camp.Now + 1); if (camp.Now > start - 40 && camp.Game.ReadAutonomy(new("m0")).Actor!.Step == null) goal = camp.Agree("m0", "m1", new("t", "watch", 1, "bed-lake", start, start + 13)); }
            while (camp.Now < start + 10) { camp.To(camp.Now + 1); using var saved = EngineSession.OpenFromBytes(camp.Manifest, camp.Game.ExportCheckpointBytes()); }
            var log = camp.Log.Where(e => e.ActorId == "m0" && e.Kind is "arrived" or "completed" && e.Tick > 140).Select(e => (e.Tick, What: e.Kind == "arrived" ? e.SiteId : e.Step!.ActionId!)).ToArray();
            Require(log.Take(5).Select(e => e.What).SequenceEqual(["build", "lake", "camp", "lake", "watch"]) && log[4].Tick <= start + 5, $"From {start}: {string.Join(" ", log)}");
        }
    }

    // M0 is at the lake in their free time. There's something to do later at a place that they'd have to look for, so they don't know whether they may begin the next share at home. They leave the lake for it all the same, and their time there is over then. In every moment the world can be saved and opened again.
    private static void LeavesTheLake(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "leaves.sim"), 0, meals: 6, places: 0) { Watches = true };
        camp.Road("camp", "lake", 3); camp.Road("camp", "hill", 5); camp.Tag("lake", "plaza");
        camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North])); camp.Game.AddNeed(new("m0", "use", 100));
        camp.Game.EnrollActor(new("m0", "camp") { Discretionary = new(true, Cooldown: 1, DwellTicks: 9, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) });
        camp.Game.DefineResource(new("tree", 1_000)); camp.Game.DefineAction(new("chop", 1, "tree", 1, 3, [new("use", 1)])); camp.Game.DefineAction(new("build", 1, "plot", 1, 13, [new("use", 1)]));
        foreach (var (target, resource, site) in new[] { ("tree-hill", "tree", "hill"), ("plot-camp", "plot", "camp") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach(site, target); }
        Require(camp.Game.SetCommitment(new("m0", "look", "guild", 1, "pick", 0, 25, 100, "wood-lake")) && camp.Game.SetGroupPlan(FoodAndRest(importance: 80)) && camp.Game.SetCommitment(new("m0", "tree", "guild", 1, "chop", 100, 112, 50, "tree-hill")), "Setup: a tree somewhere.");
        camp.To(44).Offer("build", 1, "rest", "build", "plot-camp", within: 24);
        int leaves = 0;
        while (camp.Now < 130)
        {
            bool visits = camp.Game.ReadAutonomy(new("m0")).Actor is { Place: "lake", Step: null, Discretionary.Active: not null };
            camp.To(camp.Now + 1); using var saved = EngineSession.OpenFromBytes(camp.Manifest, camp.Game.ExportCheckpointBytes());
            if (visits && camp.Game.ReadAutonomy(new("m0")).Actor is { Step.Destination: "camp" } m0) { leaves++; Require(m0.Discretionary!.Active == null, $"{camp.Now}: M0's visit goes on while they walk home. {Text(m0)}"); }
        }
        Require(leaves > 0, "M0 leaves the lake.");
    }

    // Whoever worked on the last project has room for the next one at once, although their agenda was full. So it's the first of the two who gets it, and not whoever happened to have room.
    private static void WhoHasRoom(string directory)
    {
        foreach (var (first, second) in new[] { ("b", "a"), ("a", "b") })
        {
            using var camp = new Camp(Path.Combine(directory, $"room-{first}.sim"), 2, meals: 6, places: 0) { Watches = true };
            for (int i = 0; i < 31; i++) Require(camp.Game.SetCommitment(new("m0", $"job{i}", "guild", 1, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp")), "Setup: a full agenda.");
            camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer(first, 1, "rest", "raise", "plot-hill", within: 10, most: 1);
            Require(camp.To(20).Project(first).Workers is ["m0"], $"Setup: M0 works. {Text(camp.Plan)}");
            camp.Offer(second, 1, "rest", "raise", "plot-hill", within: 10, most: 1); Require(camp.Game.ReportProject(new(North, first, 1, camp.Now, "done")), "Setup: it's done.");
            Require(camp.To(21).Project(second).Workers is ["m0"], $"{first} then {second}: {Text(camp.Plan)}");
        }
    }

    // M0's agenda is full, and they work for the north. When they come home they see that there's enough. So they have room again, and the south gets them at once, however big a step the game takes.
    private static void TheOtherGroupAsks(string directory)
    {
        string? first = null;
        foreach (int step in new[] { 1, 7, 200 })
        {
            using var camp = new Camp(Path.Combine(directory, $"asks-{step}.sim"), 1, meals: 1, places: 0, step: step) { Watches = true };
            Require(camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North, "south"], ExpectedRevision: 1)), "Setup: a second group.");
            for (int i = 0; i < 31; i++) Require(camp.Game.SetCommitment(new("m0", $"job{i}", "guild", 1, "nap", 1_000 + i * 10, 1_005 + i * 10, 1, "bed-camp")), "Setup: a full agenda.");
            Require(camp.Game.SetGroupPlan(new(North, 1, "camp", [new("rest", "places", 60) { Each = 1 }])) && camp.Game.SetGroupPlan(new("south", 1, "camp", [new("food", "meals", 60) { Each = 9 }])), "Setup: two plans.");
            camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 20);
            while (camp.At("m0") != "hill") Require(camp.Tick().Now < 20, "Setup: M0 is on the hill.");
            Require(camp.Game.OfferProject(new("south", "gather", 1, ["food"]) { ActionId = "pick", TargetId = "wood-lake", Within = 20 }), "Setup: work for the south.");
            camp.Count("places", 9);
            string all = Text(camp.To(208).Game.GroupPlanStatus(new("south")).Projects) + string.Join(", ", camp.Log.Where(e => e.Kind == "completed").Select(e => $"{e.Tick} {e.Step!.ActionId}")); first ??= all;
            Require(all == first && camp.Did("pick").Length > 5, $"Steps of {step}: {all} instead of {first}");
        }
    }

    // The work needs a tag. Whoever doesn't have it can't take the place of somebody who does.
    private static void WithTheTag(string directory)
    {
        using var camp = new Camp(Path.Combine(directory, "tag.sim"), 3, meals: 6, places: 0) { Watches = true };
        camp.Game.DefineAction(new("raise", 2, "plot", 1, 3, [new("use", 1)], RequiredTag: "mason"));
        void Tag(string who, int revision, params string[] tags) => Require(camp.Game.BindActor(new(who, who, "person", Affiliations: [North], Tags: tags, ExpectedRevision: revision)), "Setup: a tag.");
        Tag("m1", 1, "mason");
        camp.Game.SetGroupPlan(FoodAndRest()); camp.Offer("build", 1, "rest", "raise", "plot-hill", within: 12, most: 1);
        Require(camp.To(20).Project("build").Workers is ["m1"] && camp.Did("raise").Distinct().SequenceEqual(["m1"]), $"Only M1 can: {Text(camp.Plan)}");
        // M1 no longer has it, and M2 gets it.
        Tag("m1", 2); Tag("m2", 1, "mason");
        Require(camp.To(22).Project("build").Workers is ["m2"], $"Now it's M2: {Text(camp.Plan)}");
        Tag("m2", 2);
        Require(camp.To(24).Project("build").Workers == null, $"Nobody can: {Text(camp.Plan)}");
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

    // M0 is at the lake, five ticks from home, and gives their word to do something there. Shares for the group open at home every few ticks, and they're worth more. If M0 couldn't do one and be back in time,
    // M0 doesn't set off for it. That's the same with free time and without.
    private static void NotInVain(string directory)
    {
        int walks = 0; var wrong = new List<string>();
        foreach (bool free in new[] { false, true }) foreach (int within in new[] { 7, 9, 11, 13 }) foreach (int start in new[] { 46, 48, 50, 51, 53 }) foreach (int spare in new[] { 0, 3, 6, 9 })
        {
            using var camp = new Camp(Path.Combine(directory, $"vain-{free}-{within}-{start}-{spare}.sim"), 0, meals: 6, places: 1) { Watches = true };
            camp.Road("camp", "lake", 5); camp.Game.DefineNeed(new("fun", 100, 0));
            foreach (string who in new[] { "m0", "m1" })
            {
                camp.Game.BindActor(new(who, who, "person", Affiliations: [North])); camp.Game.AddNeed(new(who, "use", 100)); camp.Game.AddNeed(new(who, "fun", 20));
                camp.Game.EnrollActor(new(who, "camp") { Discretionary = free ? new(true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0) : null });
            }
            camp.Game.DefineAction(new("watch", 1, "bed", 1, 3, [new("fun", 10)]) { AgreementOnly = true });
            foreach (var (target, resource, site) in new[] { ("bed-lake", "bed", "lake"), ("plot-camp", "plot", "camp") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach(site, target); }
            foreach (var (from, to) in new[] { (0, 25), (30, 33), (40, 44) }) Require(camp.Game.SetCommitment(new("m0", $"look-{from}", "guild", 1, "pick", from, to, 100, "wood-lake")), "Setup: M0 has been there, and waits there now.");
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: 100)), "Setup: a plan.");
            camp.To(37); camp.Agree("m0", "m1", new("t", "watch", 1, "bed-lake", start, start + 3 + spare));
            camp.To(40).Offer("build", 1, "rest", "raise", "plot-camp", within: within);
            var log = camp.To(start + 12).Log.Where(e => e.ActorId == "m0" && e.Tick > 42).ToArray();
            // Whoever comes home for a share does one there. Otherwise they've walked for nothing. They also go home when there's nothing to do and time enough.
            long kept = log.FirstOrDefault(e => e.Kind == "completed" && e.Step?.ActionId == "watch")?.Tick ?? 0;
            foreach (var home in log.Where(e => e.Kind == "arrived" && e.SiteId == "camp" && e.Step!.Purpose != "return" && (kept == 0 || e.Tick < kept)))
            {
                walks++;
                if (log.FirstOrDefault(e => e.Tick > home.Tick && e.Kind is "completed" or "arrived")?.Step?.ActionId != "raise") wrong.Add($"free time {free}, every {within}, {start} to {start + 3 + spare}: home at {home.Tick} for nothing");
            }
            if (kept == 0) wrong.Add($"free time {free}, every {within}, {start} to {start + 3 + spare}: word not kept");
        }
        Require(wrong.Count == 0 && walks > 10, $"{walks} walks home. {wrong.Count} wrong: {string.Join("; ", wrong.Take(6))}");
    }

    // Something is on the hill, and M0 has never been there. They look for it in time, although the next share for their group is worth more. With free time they'd rather be at the lake, but they still get both done.
    private static void LooksFirst(string directory)
    {
        var wrong = new List<string>();
        foreach (bool free in new[] { false, true }) foreach (var (far, start, end, within, busy, lake) in new[] { (5, 55, 65, 20, true, 2), (5, 55, 66, 20, true, 2), (5, 55, 67, 20, true, 2), (8, 97, 117, 14, false, 7), (8, 100, 120, 14, false, 5), (9, 97, 121, 14, false, 7), (9, 100, 121, 14, false, 3), (9, 100, 124, 14, false, 8) })
        {
            using var camp = new Camp(Path.Combine(directory, $"looks-{free}-{far}-{start}-{end}-{lake}.sim"), 0, meals: 6, places: 0) { Watches = true };
            camp.Road("camp", "hill", far); if (lake > 2) camp.Road("camp", "lake", lake); camp.Tag("lake", "plaza");
            camp.Game.BindActor(new("m0", "m0", "person", Affiliations: [North])); camp.Game.AddNeed(new("m0", "use", 100));
            camp.Game.EnrollActor(new("m0", "camp") { Discretionary = free ? new(true, Cooldown: 5, DwellTicks: 8, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) : null });
            camp.Game.DefineResource(new("tree", 1_000)); camp.Game.DefineAction(new("chop", 1, "tree", 1, 3, [new("use", 1)])); camp.Game.DefineAction(new("sew", 1, "bed", 1, 6, [new("use", 1)]));
            foreach (var (target, resource, site) in new[] { ("tree-hill", "tree", "hill"), ("plot-camp", "plot", "camp") }) { camp.Game.SupplyTarget(new(target, resource, 900, 1)); camp.Attach(site, target); }
            Require(camp.Game.SetCommitment(new("m0", "lake", "guild", 1, "pick", 0, 25, 100, "wood-lake")) && camp.Game.SetCommitment(new("m0", "tree", "guild", 1, "chop", start, end, 50, "tree-hill")), "Setup: a tree somewhere.");
            if (busy) Require(camp.Game.SetCommitment(new("m0", "sew", "guild", 1, "sew", 50, 56, 100, "bed-camp")), "Setup: busy until then.");
            Require(camp.Game.SetGroupPlan(FoodAndRest(importance: 80)), "Setup: a plan.");
            camp.To(busy ? 40 : 59).Offer("build", 1, "rest", "raise", "plot-camp", within: within);
            // They can be saved and opened again in every moment, also when they leave their free time for something that they may not begin yet.
            while (camp.Now < end + 20) { camp.To(camp.Now + 1); using var saved = EngineSession.OpenFromBytes(camp.Manifest, camp.Game.ExportCheckpointBytes()); }
            var log = camp.Log.Where(e => e.Kind == "completed" && e.Step?.ActionId != null).ToArray();
            int shares = log.Count(e => e.Step!.ActionId == "raise"), all = (int)((end + 20 - (busy ? 40 : 59)) / within);
            if (!log.Any(e => e.Step!.ActionId == "chop") || shares < all) wrong.Add($"free time {free}, {far} away, {start} to {end}, the lake {lake}: {shares} of {all} shares, {string.Join(", ", log.Select(e => $"{e.Tick} {e.Step!.ActionId}"))}");
        }
        Require(wrong.Count == 0, string.Join("; ", wrong));
    }

    /// <summary>Ada has seen four places in a row, or three of them. Then she gives her word for some things and takes on others, now and later, close and far. In half of the worlds she forgets places after a while, and about some she's told. She can have free time as well, and two of the places are nice to be at. What she has done of it in the end, how many shares for her group, and what she could know the place of when it was time.</summary>
    private static (HashSet<string> Done, int Shares, HashSet<string> Knew) Errands(string directory, int seed, int importance, bool free)
    {
        var dice = new Random(seed * 7919);
        using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"errands-{seed}-{importance}-{free}.sim"));
        string[] places = ["p0", "p1", "p2", "p3"]; string Any() => places[dice.Next(4)];
        var things = new List<(string Name, string Place, int Takes, bool Word)>(); int unseen = dice.Next(8), forgets = dice.Next(2) == 0 ? 1_000 : dice.Next(30, 200);
        for (int i = 0; i < 3; i++) things.Add(($"word{i}", Any(), dice.Next(2, 6), true));
        for (int i = 0; i < 2; i++) things.Add(($"chore{i}", Any(), dice.Next(2, 5), false));
        things.Add(("raise", Any(), dice.Next(1, 8), false)); foreach (string p in places) things.Add(($"look-{p}", p, 1, false));
        game.DefineNeed(new("fun", 1_000, 0));
        foreach (var t in things) { game.DefineResource(new(t.Name, 1_000_000)); game.SupplyTarget(new("at-" + t.Name, t.Name, 90_000, 1)); game.DefineAction(new(t.Name, 1, t.Name, 1, t.Takes, [new("fun", 1)]) { AgreementOnly = t.Word ? true : null }); }
        game.SetupAutonomy(new([.. places.Select((p, i) => new Site(p, [.. new[] { i - 1, i + 1 }.Where(x => x is >= 0 and < 4).Select(x => "p" + x)], [.. things.Where(t => t.Place == p).Select(t => "at-" + t.Name)]) { Attributes = i == 0 ? new() { ["places"] = 0 } : null, Tags = free && i is 1 or 3 ? ["plaza"] : null })], Retention: forgets));
        int map = 0;
        for (int i = 0; i < 3; i++) { int way = dice.Next(1, 6); foreach (var (from, to) in new[] { (i, i + 1), (i + 1, i) }) game.ReviseHabitat(new(++map, "connect", "p" + from, "p" + to, way)); }
        foreach (string who in new[] { "ada", "bob" }) { game.BindActor(new(who, who, "person", Affiliations: [North])); game.AddNeed(new(who, "fun", 700)); game.EnrollActor(new(who, Any()) { Discretionary = free && who == "ada" ? new(true, Cooldown: 5, DwellTicks: 8, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) : null }); }
        foreach (string p in places.Where(p => p != "p" + unseen)) game.SetCommitment(new("ada", "look-" + p, "guild", 1, "look-" + p, 0, 60, 90, "at-look-" + p));
        Require(game.SetGroupPlan(new(North, 1, "p0", [new("rest", "places", 60) { Each = 1 }]) { Importance = Math.Max(1, importance), PressingImportance = Math.Max(1, importance) }), "Setup: a plan.");
        long now = 0, batch = 0; HashSet<string> done = [], knew = []; int shares = 0; var starts = new List<(string Name, string Place, long Start)>();
        void To(long until)
        {
            for (; now < until; now++)
            {
                foreach (var e in game.AdvanceAutonomy(new(now + 1, 512, ++batch)).Events.Where(e => e.ActorId == "ada" && e.Kind == "completed" && e.Step?.ActionId != null))
                    if (e.Step!.ActionId == "raise") shares++; else done.Add(e.Step.ActionId!);
                foreach (var t in starts.Where(t => t.Start == now + 1)) if (forgets == 1_000 || game.ReadAutonomy(new("ada")).Actor!.Sightings.Any(s => s.SiteId == t.Place)) knew.Add(t.Name);
            }
        }
        // By then she has come home.
        To(80);
        foreach (var t in things.Take(5))
        {
            long start = dice.Next(86, 170), end = start + t.Takes + dice.Next(3, 30);
            int told = dice.Next(3); starts.Add((t.Name, t.Place, start));
            if (t.Word)
            {
                game.SubmitOffer(new(t.Name, 1, "ada", "bob", "guild", 84, [new("t", t.Name, 1, "at-" + t.Name, start, end)]));
                if (game.ConsiderOffer(new(t.Name, 1, "ada", "guild")) is { Token: { } token } answer) game.AuthorizeOffer(new(t.Name, 1, "ada", "guild", answer.TermId!, token, true));
            }
            // While she's keeping her word she can't take on anything else.
            else try { game.SetCommitment(new("ada", t.Name, "guild", 1, t.Name, start, end, 50, "at-" + t.Name)); } catch (ArgumentException) { continue; }
            // Somebody tells her where it is. By then she may have forgotten.
            if (told == 0 && game.ReadAutonomy(new("ada")).Actor!.Goals!.FirstOrDefault(g => g.Rule.ActionId == t.Name)?.Rule is { } goal) game.ReportDirection(new("ada", goal.GoalId, goal.Revision, 1, now, 200, t.Place, "at-" + t.Name, "guild", "observed"));
        }
        To(82);
        if (importance > 0) Require(game.OfferProject(new(North, "build", 1, ["rest"]) { ActionId = "raise", TargetId = "at-raise", Within = dice.Next(12, 60) }), "Setup: work.");
        To(220);
        return ([.. done.Where(d => !d.StartsWith("look", StringComparison.Ordinal))], shares, knew);
    }

    // With work for her group she still does all that she'd have done without it. If the work is worth more, that's only so for what she has given her word for.
    private static void NothingIsLost(string directory)
    {
        int words = 0, chores = 0, shares = 0, forgot = 0; var lost = new List<string>();
        // In the last ones she has much to do in a short time. ERRANDS=1-3000 tries other ones.
        int[] seeds = [.. Enumerable.Range(1, 30), 711, 1116, 1782, 2438, 2454];
        if (Environment.GetEnvironmentVariable("ERRANDS")?.Split('-') is [var from, var to]) seeds = [.. Enumerable.Range(int.Parse(from), int.Parse(to) - int.Parse(from) + 1)];
        Parallel.ForEach(seeds.SelectMany(seed => new[] { (seed, false), (seed, true) }), new ParallelOptions { MaxDegreeOfParallelism = 4 }, one =>
        {
            var (seed, free) = one;
            var (without, _, _) = Errands(directory, seed, 0, free);
            foreach (int importance in new[] { 10, 50, 100 })
            {
                var (with, did, busy) = Errands(directory, seed, importance, free);
                lock (lost)
                {
                    words += without.Count(d => d.StartsWith("word", StringComparison.Ordinal)); chores += without.Count(d => d.StartsWith("chore", StringComparison.Ordinal)); shares += did;
                    // Where she has been in the meantime also decides what she still remembers, and so where she'd look for it. That's not what this is about.
                    // Sometimes she does one thing and not the other either way. It only counts if she does fewer of them.
                    int Count(HashSet<string> all, string kind) => all.Count(d => d.StartsWith(kind, StringComparison.Ordinal));
                    if (with.Count >= without.Count && Count(with, "word") >= Count(without, "word")) continue;
                    foreach (string d in without.Where(d => !with.Contains(d) && (importance == 10 || d.StartsWith("word", StringComparison.Ordinal)))) if (!busy.Contains(d)) forgot++; else lost.Add($"{seed} {importance} {d}{(free ? ", in free time" : "")}");
                }
            }
        });
        Require(lost.Count == 0 && words > seeds.Length && chores > seeds.Length && shares > seeds.Length, $"{words} times she kept her word, {chores} other things, {shares} shares, {forgot} forgotten. Lost to the work: {string.Join(", ", lost.Order(StringComparer.Ordinal))}");
    }

    // Ada lives at home, five ticks from the hill and the lake. A share must not cost her anything else that she's taken on, all of it together, and wherever it is.
    private static void AllTogether(string directory)
    {
        string Did(string name, string plot, int takes, int offered, int from, Action<EngineSession, Action<long>, Func<string, long, long, string, string, string>> also, int memory = 5_000, int within = 25, bool lake = false, int important = 50)
        {
            using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"together-{name}.sim"));
            foreach (string need in new[] { "rest", "use", "fun" }) game.DefineNeed(new(need, 100, 0));
            (string Action, int Takes, string At, bool Word)[] acts = [("nap", 2, "bed", false), ("raise", takes, "plot", false), ("chop", 3, "tree", false), ("dig", 5, "clay", false), ("watch", 5, "post", true), ("guard", 3, "gate", true), ("sweep", 3, "broom", false)];
            foreach (var a in acts) { game.DefineResource(new(a.At, 100_000)); game.DefineAction(new(a.Action, 1, a.At, 1, a.Takes, [new(a.Word ? "fun" : a.Action == "nap" ? "rest" : "use", a.Word ? 10 : 1)]) { AgreementOnly = a.Word ? true : null }); }
            var things = new[] { ("bed-home", "bed", "home"), ("bed-hill", "bed", "hill"), ("bed-lake", "bed", "lake"), ("plot", "plot", plot), ("tree", "tree", "hill"), ("clay", "clay", "home"), ("post", "post", "home"), ("gate", "gate", "hill"), ("broom", "broom", "hill") };
            foreach (var (target, resource, _) in things) game.SupplyTarget(new(target, resource, 90_000, 1));
            string[] At(string site) => [.. things.Where(t => t.Item3 == site).Select(t => t.Item1)];
            // Without anything to do at the lake there is none. Otherwise she'd sometimes look there first.
            lake |= plot == "lake";
            game.SetupAutonomy(new([new("home", lake ? ["hill", "lake"] : ["hill"], At("home")) { Attributes = new() { ["places"] = 0 } }, new("hill", ["home"], At("hill")), .. lake ? new Site[] { new("lake", ["home"], At("lake")) } : []], Retention: memory));
            int map = 0; foreach (var (a, b) in new[] { ("home", "hill"), ("hill", "home"), ("home", "lake"), ("lake", "home") }.Where(w => lake || w.Item1 != "lake" && w.Item2 != "lake")) game.ReviseHabitat(new(++map, "connect", a, b, 5));
            foreach (string who in new[] { "ada", "bob" }) { game.BindActor(new(who, who, "person", Affiliations: [North])); foreach (string need in new[] { "rest", "use" }) game.AddNeed(new(who, need, 100)); game.AddNeed(new(who, "fun", 20)); game.EnrollActor(new(who, "home")); }
            long batch = 0; var log = new List<LifeEvent>();
            void To(long t) { while (true) { var r = game.AdvanceAutonomy(new(t, 512, ++batch)); log.AddRange(r.Events); if (r.CaughtUp) return; } }
            string Agree(string id, long start, long end, string action, string target)
            {
                Require(game.SubmitOffer(new(id, 1, "ada", "bob", "guild", game.ReadAutonomy(new()).Tick + 2, [new("t", action, 1, target, start, end)])), $"Setup: {name}, an offer.");
                var answer = game.ConsiderOffer(new(id, 1, "ada", "guild"));
                Require(answer.Token != null && game.AuthorizeOffer(new(id, 1, "ada", "guild", answer.TermId!, answer.Token, true)), $"Setup: {name}, Ada agrees. {answer.Reason}");
                return game.ReadAutonomy(new("ada")).Actor!.Goals!.Single(g => g.Rule.ProposalId == id).Rule.GoalId;
            }
            also(game, To, Agree);
            if (offered > 0) To(offered);
            Require(game.ReadAutonomy(new("ada")).Actor is { Place: "home", Step: null or { ActionId: "nap" } }, $"Setup: {name}, Ada is at home.");
            Require(game.SetGroupPlan(new(North, 1, "home", [new("rest", "places", 60) { Enough = 9 }]) { Importance = important }) && game.OfferProject(new(North, "build", 1, ["rest"]) { ActionId = "raise", TargetId = "plot", Within = within }), $"Setup: {name}, work.");
            To(from + 45);
            return string.Join(" ", log.Where(e => e.ActorId == "ada" && e.Kind == "completed" && e.Tick > from).Select(e => $"{e.Step!.ActionId}@{e.Tick}").Take(3));
        }
        // Afterwards she's still there, because nobody gives their word for a place that's too far away from them right then.
        void Seen(EngineSession game, Action<long> to, string place)
        {
            foreach (var (from, until) in new[] { (0, 20), (22, 26), (28, 32) }) Require(game.SetCommitment(new("ada", $"look-{place}-{from}", "guild", 1, "nap", from, until, 100, "bed-" + place)), "Setup: she looks.");
            long t = 20; do to(t++); while (t < 32 && !(game.ReadAutonomy(new("ada")).Actor is { Step: null } ada && ada.Place == place));
        }
        void Seen2(EngineSession game, Action<long> to) { Require(game.SetCommitment(new("ada", "look-lake", "guild", 1, "nap", 33, 41, 100, "bed-lake")), "Setup: she looks at the lake, too."); to(44); }
        // With small things at home she doesn't go and look around.
        void Stays(EngineSession game, params int[] when) { foreach (int at in when) Require(game.SetCommitment(new("ada", $"here-{at}", "guild", 1, "nap", at, at + 2, 100, "bed-home")), "Setup: small things."); }
        void Chore(EngineSession game, long start, long end, int importance = 40, string action = "chop", string target = "tree", int every = 0) => Require(game.SetCommitment(new("ada", action, "guild", 1, action, start, end, importance, target, every)), "Setup: something else to do.");

        var did = new List<string>();
        // Two agreements in a row. There's time for either after a share of five ticks, but not for both.
        foreach (int takes in new[] { 4, 5 })
            did.Add($"two words, {takes}: " + Did($"words{takes}", "home", takes, 39, 39, (game, to, agree) => { Seen(game, to, "hill"); agree("guard", 50, 56, "guard", "gate"); to(38); agree("watch", 40, 50, "watch", "post"); }));
        // She's only been told where to chop, or has no idea. Or she's forgotten where she wanted to keep guard.
        foreach (bool told in new[] { true, false })
        {
            did.Add($"told {told}: " + Did($"told-{told}", "home", 3, -1, 0, (game, to, agree) => { Chore(game, 0, 10); if (told) Require(game.ReportDirection(new("ada", "chop", 1, 1, 0, 100, "hill", "tree", "guild", "observed")), "Setup: she's told."); }));
            did.Add($"forgotten, told {told}: " + Did($"forgotten-{told}", "home", 3, -1, 58, (game, to, agree) =>
            {
                Seen(game, to, "hill"); string goal = agree("guard", 60, 69, "guard", "gate");
                Stays(game, 38, 42, 46, 50, 54, 56, 58);
                to(58);
                Require(game.ReadAutonomy(new("ada")).Actor!.Sightings.All(s => s.SiteId != "hill"), "Setup: she's forgotten.");
                if (told) Require(game.ReportDirection(new("ada", goal, 1, 1, 58, 100, "hill", "gate", "guild", "observed")), "Setup: she's told again.");
            }, memory: 20));
        }
        // She doesn't know where it is. If she went to the lake for a share at 51, she'd only be back at 64 to look for it.
        foreach (int every in new[] { 0, 60 }) foreach (int opens in new[] { 60, 64 })
            did.Add($"unknown from {opens}, every {every}: " + Did($"unknown-{opens}-{every}", "lake", 3, 50, 51, (game, to, agree) => { Seen(game, to, "lake"); Stays(game, 36, 39, 42, 45, 47, 49); Chore(game, opens - every, opens - every + 9, 60, every: every); }));
        // There are two places she hasn't seen, and she looks at the wrong one first. After a share she'd be too late.
        did.Add("two places: " + Did("places", "home", 3, -1, 0, (game, to, agree) => Chore(game, 0, 19), within: 30, lake: true));
        // Nine small things to do first must not hide two agreements.
        did.Add("many: " + Did("many", "home", 6, 39, 39, (game, to, agree) =>
        {
            Seen(game, to, "hill"); agree("guard", 52, 57, "guard", "gate"); to(38); agree("watch", 44, 52, "watch", "post");
            for (int i = 0; i < 9; i++) Require(game.SetCommitment(new("ada", $"small-{i}", "guild", 1, "nap", 40, 43, 1, "bed-home")), "Setup: small things.");
        }, within: 7));
        // Two other things are worth less than a share. After the first there's still time for one, but not after both. So the share comes first.
        did.Add("two others: " + Did("others", "home", 8, 39, 39, (game, to, agree) => { Chore(game, 40, 46, 30, "dig", "clay"); Require(game.SetCommitment(new("ada", "late", "guild", 1, "dig", 45, 51, 30, "clay")), "Setup: a second one."); }, within: 15));
        // At home she waits until something opens. So she wouldn't be done on the hill before 80, too late for this share, which is worth more. She sets off at once.
        did.Add("waiting: " + Did("waiting", "lake", 3, 39, 60, (game, to, agree) => { Seen(game, to, "hill"); Chore(game, 62, 77, 40, "dig", "clay"); Chore(game, 72, 80); }));
        // With so little time for each share, she'd have to leave at 41 for the one that opens at 46. She'd be back too late to keep her word twice.
        did.Add("short: " + Did("short", "lake", 3, 39, 39, (game, to, agree) => { Seen(game, to, "hill"); agree("guard", 59, 63, "guard", "gate"); to(38); agree("watch", 43, 59, "watch", "post"); }, within: 7, important: 100));
        // The next share opens at 69. If she left for the lake at 64, she'd be back too late to do both others.
        did.Add("leaving: " + Did("leaving", "lake", 3, 39, 60, (game, to, agree) => { Seen(game, to, "hill"); Chore(game, 66, 82, 40, "dig", "clay"); Chore(game, 76, 86); }, within: 30));
        // Something at home that's worth more to her opens in five ticks. There'd be time for both, but if she left for the lake now, she'd turn back there.
        did.Add("turning back: " + Did("back", "lake", 3, 39, 39, (game, to, agree) => { Seen(game, to, "hill"); Chore(game, 43, 70, 70, "dig", "clay"); }, within: 35));
        // The next share opens while she'd be on the hill. If there's no time for it after that and it's worth more to her (after the first one, 50 count as 67), she waits for it first. But never if she's given her word.
        foreach (var (name, within, opens, end, importance) in new[] { ("no time after", 10, 44, 60, 40), ("worth more", 10, 44, 60, 70), ("her word", 10, 44, 60, 0), ("time after", 14, 48, 63, 40), ("both fit", 14, 48, 64, 40) })
            did.Add($"later, {name}: " + Did($"later-{name}", "home", 3, 39, 39, (game, to, agree) => { Seen(game, to, "hill"); if (importance == 0) agree("guard", opens, end, "guard", "gate"); else Chore(game, opens, end, importance); }, within: within));
        // The same if she's only been told where it is, or has to look for it: there's time for the share after it, but not the other way round. In the last one there is, so she doesn't set off just to turn back.
        foreach (var (name, opens, end) in new[] { ("told", 53, 63), ("not told", 49, 63), ("told, more time", 53, 69) })
            did.Add($"later, {name}: " + Did($"later-{name}", "home", 3, 39, 48, (game, to, agree) =>
            {
                Stays(game, 0, 4, 8, 12, 16, 20, 24, 28, 32, 35, 37, 42, 44, 46); to(35); Chore(game, opens, end);
                foreach (int at in new[] { 48, 50, 51 }) Require(game.SetCommitment(new("ada", $"small-{at}", "guild", 1, "nap", at, at + 2, 1, "bed-home")), "Setup: small things.");
                if (name != "not told") Require(game.ReportDirection(new("ada", "chop", 1, 1, 35, 100, "hill", "tree", "guild", "observed")), "Setup: she's told.");
            }, within: 14));
        // Two things are open on the hill, and the next share opens there later. If she waited at home until then, there'd only be time for one of them.
        foreach (int importance in new[] { 30, 50, 100 })
            did.Add($"two on the hill, {importance}: " + Did($"hill-{importance}", "hill", 1, 35, 50, (game, to, agree) => { Seen(game, to, "hill"); Stays(game, 42, 45, 48); Chore(game, 50, 65); Require(game.SetCommitment(new("ada", "rest", "guild", 1, "nap", 50, 65, 30, "bed-hill")), "Setup: a second one."); }, within: 20, important: importance));
        // There's nowhere to chop, and she knows it. So she needn't be at home every time that it opens.
        did.Add("nowhere: " + Did("nowhere", "lake", 3, 45, 45, (game, to, agree) => { Require(game.ReviseHabitat(new(5, "detach", "hill", "tree")), "Setup: no tree."); Seen(game, to, "hill"); Chore(game, 40, 50, 80, every: 10); Seen2(game, to); }));
        // If she did the share at 60, she'd be too late to keep guard. So she won't do it, and it doesn't keep her from chopping either.
        did.Add("for nothing: " + Did("nothing", "home", 6, 40, 50, (game, to, agree) => { Seen(game, to, "hill"); agree("guard", 64, 72, "guard", "gate"); Chore(game, 56, 64, 50); }, within: 10));
        // She's only been told where the tree is, and has time for it at 56. The share at 60 is worth more to her, but there's still time for it after that.
        did.Add("told, already open: " + Did("told-late", "home", 3, 40, 56, (game, to, agree) =>
        {
            Stays(game, 0, 4, 8, 12, 16, 20, 24, 28, 32, 36, 44, 46, 48, 50, 52, 54); to(38); Chore(game, 55, 66, 50);
            Require(game.ReportDirection(new("ada", "chop", 1, 1, 38, 100, "hill", "tree", "guild", "observed")), "Setup: she's told.");
        }, within: 20, important: 80));
        // Both are worth the same, and there's only time for one. So it isn't the share.
        did.Add("worth the same: " + Did("same", "hill", 3, 40, 40, (game, to, agree) => { Seen(game, to, "hill"); to(38); Chore(game, 41, 50, 50, "sweep", "broom"); }, within: 10));
        // As in "no time after", but with a share for a second group far in the future. It's worth more than both and doesn't change anything.
        did.Add("one far away: " + Did("far-share", "home", 3, 39, 39, (game, to, agree) =>
        {
            Seen(game, to, "hill"); Chore(game, 44, 60); to(38);
            Require(game.BindActor(new("ada", "ada", "person", Affiliations: [North, "south"], ExpectedRevision: 1)) && game.SetGroupPlan(new("south", 1, "home", [new("rest", "places", 60) { Enough = 9 }]) { Importance = 100 })
                && game.OfferProject(new("south", "again", 1, ["rest"]) { ActionId = "nap", TargetId = "bed-home", Within = 200 }), "Setup: a second group.");
        }, within: 10));
        // She works for two groups. If she waited for the share at 52, which is worth more, she'd have no time left for the other one, which is open from 48 to 56. The other way round there's time for both.
        did.Add("two groups: " + Did("groups", "home", 3, -1, 47, (game, to, agree) =>
        {
            Seen(game, to, "hill"); to(38);
            Require(game.BindActor(new("ada", "ada", "person", Affiliations: [North, "south"], ExpectedRevision: 1)) && game.SetGroupPlan(new("south", 1, "home", [new("rest", "places", 60) { Enough = 9 }]) { Importance = 30 }), "Setup: a second group.");
            to(39); Require(game.OfferProject(new("south", "fix", 1, ["rest"]) { ActionId = "dig", TargetId = "clay", Within = 8 }), "Setup: its work.");
        }, within: 12, important: 70));
        Require(did is ["two words, 4: raise@43 watch@48 guard@56", "two words, 5: watch@45 guard@53 raise@63",
            "told True: chop@8 raise@16 raise@28", "forgotten, told True: nap@60 guard@68 raise@76", "told False: chop@8 raise@16 raise@28", "forgotten, told False: nap@60 guard@68 raise@76",
            "unknown from 60, every 0: chop@63 raise@83", "unknown from 64, every 0: raise@59 chop@72 raise@85", "unknown from 60, every 60: chop@63 raise@83", "unknown from 64, every 60: raise@59 chop@72 raise@85",
            "two places: chop@18 raise@26 raise@33", "many: nap@42 watch@49 guard@57", "two others: raise@47 raise@62 raise@77", "waiting: dig@67 raise@75 raise@97", "short: watch@48 guard@62 raise@77", "leaving: dig@71 chop@84 raise@97",
            "turning back: dig@48 raise@56 raise@82", "later, no time after: raise@42 raise@52 chop@60", "later, worth more: raise@42 chop@52 raise@62", "later, her word: raise@42 guard@52 raise@62", "later, time after: raise@42 chop@56 raise@64", "later, both fit: raise@42 raise@56 chop@64",
            "later, told: chop@56 raise@64 raise@70", "later, not told: nap@50 chop@58 raise@66", "later, told, more time: nap@50 nap@52 raise@56",
            "two on the hill, 30: nap@57 chop@60 raise@61", "two on the hill, 50: raise@56 nap@58 chop@61", "two on the hill, 100: raise@56 nap@58 chop@61", "nowhere: raise@53 raise@78", "for nothing: raise@56 chop@64 guard@67", "told, already open: chop@64 raise@72 raise@83", "worth the same: sweep@49 raise@53 raise@68", "one far away: nap@40 raise@43 raise@52", "two groups: dig@52 raise@55 dig@60"], string.Join("\n", did));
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
        // The building takes her 15 ticks, with the way there.
        for (long from = 38; from < 110; from += 8)
            Require(did.Any(d => d.Action == "pick" && d.Tick > from && d.Tick <= from + 8) || did.Any(d => d.Action == "raise" && d.Tick > from - 8 && d.Tick - 15 < from + 8), $"Wood in each eight ticks from {from}: {string.Join(" ", did)}");
        Require(did.Count(d => d.Action == "raise") is 2 or 3, $"And the building: {string.Join(" ", did)}");
        // Now building is at home and takes eight ticks. The next wood only opens in a moment, but if she built first, she'd miss it. She does what's worth more to her.
        foreach (int wood in new[] { 20, 90 })
        {
            using var both = new Camp(Path.Combine(directory, $"two-{wood}.sim"), 0, meals: 6, places: 1) { Watches = true };
            Require(both.Game.BindActor(new("ann", "ann", "person", Affiliations: [North, "south"])), "Setup: Ann.");
            foreach (string need in new[] { "rest", "use" }) both.Game.AddNeed(new("ann", need, 100)); both.Game.EnrollActor(new("ann", "camp"));
            both.Game.DefineAction(new("stack", 1, "plot", 1, 8, [new("use", 1)])); both.Game.SupplyTarget(new("plot-camp", "plot", 900, 1)); both.Attach("camp", "plot-camp");
            foreach (var (group, importance) in new[] { (North, 50), ("south", wood) }) Require(both.Game.SetGroupPlan(FoodAndRest(importance: importance, pressing: importance) with { AffiliationId = group, Lacks = [new("rest", "places", 60) { Enough = 9 }] }), "Setup: a plan.");
            Require(both.Game.OfferProject(new("south", "wood", 1, ["rest"]) { ActionId = "pick", TargetId = "wood-lake", Within = 8 }), "Setup: wood.");
            both.To(26).Offer("build", 1, "rest", "stack", "plot-camp", within: 20);
            both.To(67);
            int Did(string action) => both.Log.Count(e => e.Kind == "completed" && e.Tick > 26 && e.Step!.ActionId == action);
            string log = string.Join(" ", both.Log.Where(e => e.Kind == "completed").Select(e => $"{e.Tick}:{e.Step!.ActionId}"));
            Require(wood == 90 ? Did("stack") == 0 && Did("pick") == 5 : Did("stack") == 2, $"Wood {wood}: {Did("stack")} times built, {Did("pick")} times wood. {log}");
        }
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
        FullAgenda(directory); WantedBack(directory); WhoHasRoom(directory); TheOtherGroupAsks(directory);
        WithTheTag(directory);
        MoreImportant(directory);
        WhoCan(directory);
        HowMany(directory);
        NewAction(directory);
        OnTheRoad(directory);
        TheirWordFirst(directory);
        WordFarAway(directory);
        NotInVain(directory);
        LooksFirst(directory); StaysAtTheLake(directory); LeavesTheLake(directory);
        NothingIsLost(directory);
        AllTogether(directory);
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
