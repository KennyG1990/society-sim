#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443, part 2: people learn from what they see others do, and from what others tell them.</summary>
internal static class WatchAndTellContract
{
    private static readonly ActionRule Eat = new("eat", 1, "meal", 1, 3, [new("food", 40)]), Carry = new("carry", 1, "crate", 1, 3, [new("rest", -1)]),
        Sweep = new("sweep", 1, "dirt", 1, 3, [new("rest", -1)]), Harvest = new("harvest", 1, "corn", 1, 3, [new("rest", -1)]);
    private static readonly InquiryRule Watching = new(1, 32, 12) { Watch = true }, Telling = new(1, 32, 12) { TellHops = 3 }, Both = new(1, 32, 12) { Watch = true, TellHops = 3 };

    [ThreadStatic] private static Group? group;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message + group?.Now);
    }

    private sealed record Person(string Id, string Place, int Food = 90, bool Share = true, int Rest = 90);

    /// <summary>A shelf in the room, crates in the store next door, a hall on the other side. Levels don't fall by themselves.</summary>
    private sealed class Group : IDisposable
    {
        internal EngineSession Game;
        internal long Tick;
        internal readonly List<LifeEvent> Events = [];
        internal Func<string, string, bool> Works = (_, _) => true;
        /// <summary>What the game does when somebody has finished something.</summary>
        internal Action<Group, string> After = (_, _) => { };
        /// <summary>What the game answers besides whether it worked.</summary>
        internal string? Disposition;
        internal bool OutcomePending;
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly bool host;
        private readonly string[] people;
        private readonly Dictionary<string, (string Resource, long Supplied, long Counted)> stock = [];
        private long batch;
        private int job;

        internal static readonly Site[] Usual = [new("hall", ["room"], ["broom2"]), new("room", ["hall", "store"], ["shelf", "broom"]), new("store", ["room"], ["crates", "broom3"])];

        internal Group(string directory, InquiryRule? rule, Person[] people, bool host = false, Site[]? sites = null, bool social = false, string? encoding = null, int decay = 0, string[]? modules = null, TrialLaw[]? trials = null)
        {
            slot = Path.Combine(directory, $"group-{Guid.NewGuid():N}.sim");
            (this.host, this.people) = (host, [.. people.Select(p => p.Id)]);
            manifest = new(1, "group", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "behavior", .. social ? new[] { "social" } : [], .. modules ?? []]) { CheckpointEncoding = encoding };
            Game = EngineSession.Connect(manifest, slot);
            group = this;
            if (rule != null) Game.SetInquiry(rule);
            Game.DefineNeed(new("food", 100, decay));
            Game.DefineNeed(new("rest", 100, 0));
            foreach (string r in new[] { "meal", "crate", "dirt", "corn", "bed" }) Game.DefineResource(new(r, 1_000_000));
            foreach (var a in new[] { Eat, Carry, Sweep, Harvest }) Require(rule == null && a.Effects[0].Delta < 0 || Game.DefineAction(a).Applied, "Setup: every action must be defined.");
            Give("shelf", 0, "meal");
            Give("crates", 1_000, "crate");
            Give("field", 1_000, "corn");
            foreach (string broom in new[] { "broom", "broom2", "broom3" }) Give(broom, 1_000, "dirt");
            Game.SetupAutonomy(new(sites ?? Usual, Execution: host ? "host" : "sim", Retention: 1_000, Trials: trials));
            foreach (var p in people)
            {
                Game.BindActor(new(p.Id, p.Id, "person"));
                Game.AddNeed(new(p.Id, "food", p.Food));
                Game.AddNeed(new(p.Id, "rest", p.Rest));
                Game.EnrollActor(new(p.Id, p.Place, Share: p.Share));
            }
        }

        // A target starts with one unit, because a delivery can't be empty.
        internal void Give(string target, int units, string? resource = null)
        {
            var s = stock.GetValueOrDefault(target, (resource!, 0, 0));
            stock[target] = s with { Supplied = s.Item2 + 1 };
            Game.SupplyTarget(new(target, s.Item1, Math.Max(units, 1), s.Item2 + 1));
            if (units == 0) Leave(target, 0);
        }

        internal void Leave(string target, int units)
        {
            var s = stock[target];
            stock[target] = s with { Counted = s.Counted + 1 };
            Require(Game.ReconcileTarget(new("group", target, units, s.Counted + 1, Tick, "host", "count")), "Setup: a count must apply.");
        }

        /// <summary>Somebody has to do something, whatever else they'd like.</summary>
        internal void Job(string who, string action, string target, long start, long end, int period = 0) =>
            Game.SetCommitment(new(who, $"job{++job}", "boss", 1, action, start, end, 100, TargetId: target, Period: period));

        internal Mind Of(string who) => Game.ReadAutonomy(new(who)).Actor!;
        internal InquiryState Book(string who) => Of(who).Inquiry ?? new([], [], [], []);
        internal Trial? Case(string who, string condition = "short:meal") => Book(who).Questions.SingleOrDefault(q => q.Condition == condition)?.Trial;
        /// <summary>What they know about actions. Where somebody starts is a new place to them, that's not what this is about.</summary>
        internal RemedyFinding[] Found(string who) => [.. Book(who).Remedies.Where(r => r.ActionId != null)];
        internal HeardFinding[] Heard(string who) => Book(who).Heard ?? [];
        internal IEnumerable<InquiryState> All() => people.Select(Book);
        internal string Now => $"\n  tick {Tick}: " + string.Join("\n  ", people.Select(p => $"{p} at {Of(p).Place} doing {Of(p).Step?.ActionId} {Of(p).Step?.Destination} because of {Of(p).Choice}: {JsonSerializer.Serialize(Of(p).Inquiry)}"));

        internal Group Run(long ticks = 1)
        {
            for (long end = Tick + ticks; Tick < end;)
            {
                Tick++;
                for (bool more = true; more;)
                {
                    var now = Game.AdvanceAutonomy(new(Tick, 512, ++batch));
                    foreach (var e in now.Events) Note(e);
                    more = !now.CaughtUp;
                    if (host)
                        foreach (string who in people)
                            if (Of(who) is { RetiredAt: null, Waiting: true, Step: { } step })
                            {
                                bool ok = step.ActionId == null || Works(who, step.ActionId);
                                Note(Game.RespondAutonomy(new(who, step.Token, ok) { Disposition = ok ? null : Disposition, OutcomePending = ok && step.ActionId != null && OutcomePending ? true : null }));
                                more = true;
                            }
                }
            }
            return this;
        }

        private void Note(LifeEvent e)
        {
            Events.Add(e);
            if (e.Kind == "completed" && e.Step?.ActionId is { } what) After(this, what);
        }

        internal Group Until(Func<Group, bool> done, string what)
        {
            for (int i = 0; i < 200 && !done(this); i++) Run();
            Require(done(this), $"Setup: {what} within 200 ticks.");
            return this;
        }

        internal bool Did(string who, string action) => Events.Any(e => e.ActorId == who && e.Kind == "completed" && e.Step?.ActionId == action);

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        internal JsonObject Save()
        {
            Game.Save();
            return SaveEdits.Read(slot);
        }

        private JsonObject MindOf(JsonObject save, string who) => save["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string?)m!["profile"]!["actorId"] == who)!.AsObject();

        internal void Refused(string reason, string who, Action<JsonObject> edit)
        {
            Game.Save();
            SaveEdits.Refuse(manifest, slot, reason, save => edit(MindOf(save, who)));
        }

        /// <summary>Goes on from here with other knowledge.</summary>
        internal void Knowing(Action<Group> then, params (string Who, Action<JsonObject> Edit)[] minds)
        {
            Game.Save();
            var (mine, then0) = (Game, (Tick, batch, Works));
            Events.Clear();
            SaveEdits.Open(manifest, slot, save =>
            {
                foreach (var (who, edit) in minds)
                {
                    var mind = MindOf(save, who);
                    if (mind["inquiry"] == null) mind["inquiry"] = new JsonObject { ["questions"] = new JsonArray(), ["failures"] = new JsonArray(), ["remedies"] = new JsonArray(), ["waits"] = new JsonArray() };
                    edit(mind);
                }
            }, opened =>
            {
                Game = opened;
                try { then(this); }
                finally { (Game, (Tick, batch, Works)) = (mine, then0); }
            });
        }

        public void Dispose()
        {
            group = null;
            Game.Dispose();
        }
    }

    // ---- What somebody knows, as it is in the save ----

    private static Action<JsonObject> All(params Action<JsonObject>[] edits) => mind => { foreach (var e in edits) e(mind); };

    /// <summary>They have seen the empty shelf in the room and wonder about it.</summary>
    private static Action<JsonObject> Wonders(string? action = null, string? on = null, long? done = null, bool aside = false, string? by = null, bool elsewhere = false) => mind =>
    {
        var q = new JsonObject { ["condition"] = "short:meal", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 0, ["since"] = 0, ["siteId"] = "room" };
        if (action != null)
        {
            var trial = new JsonObject { ["actionId"] = action, ["targetId"] = on, ["expectedBps"] = 5_000, ["chosenAt"] = 0 };
            if (elsewhere) trial["elsewhere"] = true;
            if (done != null) (trial["doneAt"], trial["seenAt"]) = (done, 0);
            if (aside) trial["aside"] = true;
            if (by != null) trial["by"] = by;
            q["trial"] = trial;
        }
        mind["inquiry"]!["questions"] = new JsonArray(q);
        Saw("room", ["hall", "store"], ("shelf", "meal", 0), ("broom", "dirt", 1_000))(mind);
    };

    private static Action<JsonObject> Saw(string site, string[] exits, params (string Target, string Resource, int Units)[] targets) => mind =>
    {
        if (mind["sightings"]!.AsArray().Any(s => (string?)s!["siteId"] == site)) return;
        mind["sightings"]!.AsArray().Insert(0, new JsonObject { ["siteId"] = site, ["tick"] = 0, ["exits"] = new JsonArray([.. exits.Select(n => JsonValue.Create(n))]),
            ["targets"] = new JsonArray([.. targets.Select(t => new JsonObject { ["targetId"] = t.Target, ["resourceId"] = t.Resource, ["available"] = t.Units })]) });
    };
    private static readonly Action<JsonObject> SawStore = Saw("store", ["room"], ("crates", "crate", 1_000), ("broom3", "dirt", 1_000));

    /// <summary>They know nothing about helping yet, whatever they have seen.</summary>
    private static readonly Action<JsonObject> Fresh = mind => mind["inquiry"] = new JsonObject { ["questions"] = new JsonArray(), ["failures"] = new JsonArray(), ["remedies"] = new JsonArray(), ["waits"] = new JsonArray() };

    private static JsonObject Row(string action, string condition, int better, int same, bool elsewhere = false)
    {
        var row = new JsonObject { ["condition"] = condition, ["better"] = better, ["same"] = same, ["ticks"] = 0, ["tick"] = 0, ["actionId"] = action };
        if (elsewhere) row["elsewhere"] = true;
        return row;
    }

    /// <summary>They have found out themselves how often it helped.</summary>
    private static Action<JsonObject> Knows(string action, int better, int same = 0, bool elsewhere = true, string condition = "short:meal") => mind =>
        (mind["inquiry"]!["remedies"] as JsonArray)!.Add(Row(action, condition, better, same, elsewhere));

    private static Action<JsonObject> Told(string from, string source, int hops, string action, int better, int same = 0, bool elsewhere = true, string condition = "short:meal", long ticks = 0, long tick = 0) => mind =>
    {
        var row = Row(action, condition, better, same, elsewhere);
        (row["ticks"], row["tick"]) = (ticks, tick);
        (row["from"], row["source"], row["hops"]) = (from, source, hops);
        if (mind["inquiry"]!["heard"] is not JsonArray heard) mind["inquiry"]!["heard"] = heard = [];
        heard.Add(row);
    };

    // ---- Watching ----

    // Bob carries a crate because he has to. Ann is there and wonders about the shelf. Later she sees that it's full.
    private static void TheySeeWhatHelps(string directory)
    {
        foreach (bool watch in new[] { true, false })
        {
            using var g = new Group(directory, watch ? Watching : new(1, 32, 12), [new("ann", "store"), new("bob", "store"), new("cid", "hall")]);
            g.Job("bob", "carry", "crates", 0, 50);
            g.After = (x, what) => { if (what == "carry") x.Give("shelf", 5); };
            g.Knowing(x =>
            {
                x.Until(y => y.Did("bob", "carry"), "Bob must carry");
                long done = x.Tick;
                if (!watch)
                {
                    Require(x.Case("ann") == null, "Without the setting nobody watches.");
                    return;
                }
                Require(x.Case("ann") is { ActionId: "carry", TargetId: "crates", By: "bob", Aside: true, Elsewhere: true, SeenAt: 0, ExpectedBps: 5_000 } seen && seen.DoneAt == done && seen.ChosenAt == done, $"Ann must follow what Bob did, not {x.Case("ann")}.");
                Require(x.Case("bob") is null or { By: null } && x.Case("cid") == null, "Nobody watches themselves, and nobody sees what's done somewhere else.");
                // She has seen what he did, but not what it's good for.
                Require(x.Run(5).Found("ann").Length == 0, "She can't know that it helped before she sees the shelf.");
                x.Job("ann", "sweep", "broom", x.Tick, x.Tick + 50);
                x.Until(y => y.Of("ann").Place == "room", "Ann must go back to the shelf").Run();
                Require(x.Found("ann") is [{ ActionId: "carry", Condition: "short:meal", Elsewhere: true, Better: 1, Same: 0 }] && x.Book("ann") is { Last: null, Questions.Length: 0 }, "Now she knows that it helped.");
                // The next time there's nothing left she does that first, although she never did it before.
                x.Until(y => y.Did("ann", "sweep"), "Ann must finish her job");
                x.Leave("shelf", 0);
                x.Until(y => y.Of("ann").Step == null, "Ann must be free");
            }, ("ann", Wonders()), ("cid", Wonders()));
        }
        // Hungry now, with the same choice of things to do. What she saw helping comes first.
        foreach (bool saw in new[] { true, false })
        {
            using var g = new Group(directory, Watching, [new("ann", "store", 40)]);
            g.Knowing(x => Require(x.Run().Of("ann").Step is { ActionId: var what } && (what == "carry" || !saw), "She must do what she saw helping."), ("ann", All(Wonders(), SawStore, saw ? Knows("carry", 1) : _ => { })));
        }
    }

    // On the way, asleep or somewhere else they see nothing.
    private static void WhoSeesIt(string directory)
    {
        using (var g = new Group(directory, Watching, [new("ann", "store"), new("bob", "store")]))
        {
            // Both have work. Ann sets off when Bob is about to finish.
            g.Job("bob", "carry", "crates", 0, 50);
            g.Job("ann", "sweep", "broom", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("bob", "carry"), "Bob must carry");
                Require(x.Case("ann")?.By == null && x.Events.Any(e => e.ActorId == "ann" && e.Kind == "arrived" && e.Tick <= x.Tick), "Whoever has left sees nothing.");
            }, ("ann", Wonders()));
        }
        using (var g = new Group(directory, Watching, [new("ann", "store", Rest: 40), new("bob", "store")]))
        {
            g.Game.DefineSustainedActivity(new("nap", 1, "store", 1, 1, 40, [new("rest", 1)], StopThreshold: 100));
            g.Job("bob", "carry", "crates", 5, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Events.Any(e => e.ActorId == "ann" && e.Kind.StartsWith("sustained", StringComparison.Ordinal)), "Ann must take a nap");
                x.Until(y => y.Did("bob", "carry"), "Bob must carry");
                Require(x.Case("ann") == null, "Whoever sleeps sees nothing.");
            }, ("ann", Wonders()));
        }
        // Ann travels to another settlement, so she isn't in the store any more. Cid still is.
        using (var g = new Group(directory, Both, [new("ann", "store"), new("bob", "store", 40), new("cid", "store")], modules: ["network"]))
        {
            foreach (string town in new[] { "alpha", "beta" }) g.Game.DefineSettlement(new("s-" + town, 0, town));
            g.Game.DefineRoute(new("rt", 0, "road", "alpha", "beta", 2, 4));
            Require(g.Game.DispatchCaravan(new("off", 0, "caravan", "road", "alpha", "beta", "ann")), "Setup: Ann must leave.");
            g.Job("bob", "carry", "crates", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("bob", "carry"), "Bob must carry");
                Require(x.Case("ann") == null && x.Case("cid") is { By: "bob" }, "Whoever is on a journey sees nothing.");
                Require(x.Until(y => y.Book("bob").Asked is { Length: 1 }, "Bob must ask").Run(8).Book("bob").Asked!.All(a => a.ActorId == "cid"), "And nobody can ask them.");
            }, ("ann", Wonders()), ("cid", Wonders()), ("bob", Wonders()));
        }
    }

    // One case at a time, and their own come first.
    private static void OneCaseAtATime(string directory)
    {
        void Try(Action<JsonObject> ann, Action<Group> check, string first = "carry", string firstOn = "crates", string? second = "sweep")
        {
            using var g = new Group(directory, Watching, [new("ann", "store"), new("bob", "store"), new("cid", "store")]);
            g.Job("bob", first, firstOn, 0, 50);
            if (second != null) g.Job("cid", second, second == "sweep" ? "broom3" : "crates", 8, 50);
            g.Knowing(check, ("ann", All(Wonders(), ann)));
        }
        Try(_ => { }, x =>
        {
            x.Until(y => y.Did("bob", "carry"), "Bob must carry");
            var mine = x.Case("ann");
            x.Until(y => y.Did("cid", "sweep"), "Cid must sweep");
            Require(mine is { By: "bob" } && x.Case("ann") == mine, $"She follows one case until something shows, not {x.Case("ann")}.");
            // As long as an effect may take, and she hasn't seen the shelf since. So nobody can tell any more.
            x.Until(y => y.Tick == mine!.DoneAt + 11, "time must pass");
            x.Job("bob", "sweep", "broom3", x.Tick, x.Tick + 50);
            x.Events.Clear();
            x.Until(y => y.Did("bob", "sweep"), "Bob must sweep");
            Require(x.Case("ann") is { ActionId: "sweep", By: "bob" } && x.Found("ann").Length == 0, $"After that she follows the next one, and the first one counts for nothing: {x.Case("ann")}.");
        });
        // Also if she knows less about the other thing.
        Try(Knows("carry", 0, 1), x =>
        {
            var mine = x.Until(y => y.Did("bob", "carry"), "Bob must carry").Case("ann");
            x.Until(y => y.Did("cid", "sweep"), "Cid must sweep");
            Require(mine is { By: "bob" } && x.Case("ann") == mine, $"She follows one case until something shows, not {x.Case("ann")}.");
        });
        // An effect may take 12 ticks. What Bob did is over then, but not a tick before.
        foreach (int after in new[] { 11, 12 })
            Try(_ => { }, x =>
            {
                long done = x.Until(y => y.Did("bob", "carry"), "Bob must carry").Tick;
                x.Until(y => y.Tick == done + after - 3, "time must pass").Job("bob", "sweep", "broom3", x.Tick, x.Tick + 50);
                x.Until(y => y.Did("bob", "sweep"), "Bob must sweep");
                Require(x.Tick == done + after, $"Setup: Bob must finish {after} ticks later, not {x.Tick - done}.");
                Require(x.Case("ann")?.ActionId == (after < 12 ? "carry" : "sweep"), $"After {after} ticks she must not follow {x.Case("ann")}.");
            }, second: null);
        // Something of their own that they wait for. What they did for this reason they go and look at, however long it takes.
        // What they did for another reason counts like what they see others do.
        foreach (var (aside, late) in new[] { (false, false), (true, false), (false, true), (true, true) })
            Try(Wonders("carry", "crates", done: 0, aside: aside, elsewhere: true), x =>
            {
                var mine = x.Case("ann");
                if (late) x.Run(20).Job("cid", "sweep", "broom3", x.Tick, x.Tick + 50);
                string who = late ? "cid" : "bob";
                x.Until(y => y.Did(who, "sweep"), "somebody must sweep");
                Require(mine!.By == null && (aside && late ? x.Case("ann") is { ActionId: "sweep", By: "cid" } : x.Case("ann") == mine), $"What she did herself comes first ({aside}, {late}), not {x.Case("ann")}.");
            }, "sweep", "broom3", null);
        // Also if they finish at the same moment, whoever the engine takes first.
        foreach (string other in new[] { "abe", "bob" })
        {
            using var g = new Group(directory, Watching, [new("ann", "store"), new(other, "store")]);
            g.Job("ann", "carry", "crates", 0, 50);
            g.Job(other, "sweep", "broom3", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("ann", "carry") && y.Did(other, "sweep"), "both must finish");
                Require(x.Events.Where(e => e.Kind == "completed").Select(e => e.Tick).Distinct().Count() == 1, "Setup: both must finish at once.");
                Require(x.Case("ann") is { ActionId: "carry", By: null, Aside: true, ExpectedBps: 6_000 }, $"What she did herself comes first, not {x.Case("ann")}.");
            }, ("ann", All(Wonders(), Knows("carry", 2, 1))));
        }
    }

    // Of all they see at once, they follow what they know least about. After that the names decide.
    private static void OfSeveralTheLeastKnown(string directory)
    {
        // The game may also answer for Cid first.
        foreach (bool host in new[] { false, true })
        foreach (var (what, known, bob, cid, expected) in new[]
        {
            ("Nothing known", (Action<JsonObject>)(_ => { }), "sweep", "carry", ("carry", "cid")),
            ("Nothing known, the other way round", _ => { }, "carry", "sweep", ("carry", "bob")),
            ("Carrying known", Knows("carry", 1, 1), "carry", "sweep", ("sweep", "cid")),
            ("Carrying known, the other way round", Knows("carry", 1, 1), "sweep", "carry", ("sweep", "bob")),
            ("Sweeping known better", All(Knows("carry", 0, 1), Knows("sweep", 1, 1)), "sweep", "carry", ("carry", "cid")),
            ("Carrying never helped, but that's known better", All(Knows("carry", 0, 3), Knows("sweep", 1, 1)), "carry", "sweep", ("sweep", "cid")),
            ("Carrying here is something else", Knows("carry", 1, 1, elsewhere: false), "sweep", "carry", ("carry", "cid")),
            ("Two do the same", _ => { }, "carry", "carry", ("carry", "bob"))
        })
        {
            using var g = new Group(directory, Watching, [new("ann", "store"), new("cid", "store"), new("bob", "store")], host: host);
            foreach (var (who, action) in new[] { ("bob", bob), ("cid", cid) }) g.Job(who, action, action == "carry" ? "crates" : "broom3", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("bob", bob) && y.Did("cid", cid), "both must finish");
                Require(x.Events.Where(e => e.Kind == "completed").Select(e => e.Tick).Distinct().Count() == 1, "Setup: both must finish at once.");
                Require((x.Case("ann")?.ActionId, x.Case("ann")?.By) == expected, $"{what}: she must follow {expected}, not {x.Case("ann")}.");
            }, ("ann", All(Wonders(), known)));
        }
        // Capital letters come first, whatever language the computer is set to.
        foreach (var (first, second, expected) in new[] { (("amy", "carry"), ("Zed", "carry"), ("carry", "Zed")), (("amy", "carry"), ("zed", "Sort"), ("Sort", "zed")) })
        {
            using var g = new Group(directory, Watching, [new("ann", "store"), new(first.Item1, "store"), new(second.Item1, "store")]);
            g.Game.DefineAction(Sweep with { ActionId = "Sort" });
            foreach (var (who, action) in new[] { first, second }) g.Job(who, action, action == "carry" ? "crates" : "broom3", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did(first.Item1, first.Item2) && y.Did(second.Item1, second.Item2), "both must finish");
                Require((x.Case("ann")?.ActionId, x.Case("ann")?.By) == expected, $"Of {first} and {second} she must follow {expected}, not {x.Case("ann")}.");
            }, ("ann", Wonders()));
        }
        // What she expects follows from what she knows about it, there and not here.
        using var e = new Group(directory, Watching, [new("ann", "store"), new("bob", "store")]);
        e.Job("bob", "carry", "crates", 0, 50);
        e.Knowing(x => Require(x.Until(y => y.Did("bob", "carry"), "Bob must carry").Case("ann") is { ExpectedBps: 8_000 }, $"She expects 4 of 5, not {x.Case("ann")}."),
            ("ann", All(Wonders(), Knows("carry", 3), Knows("carry", 0, 3, elsewhere: false))));
    }

    // At most 8 people notice what somebody does. It's not always the same ones, so in the end everybody gets to see something.
    private static void InACrowd(string directory)
    {
        foreach (var (others, expected) in new[] { (1, 1), (7, 7), (8, 8), (9, 8), (20, 8) })
        {
            var times = new int[others];
            for (int wait = 0; wait < (others > 8 ? 30 : 2); wait++)
            {
                string[] crowd = [.. Enumerable.Range(0, others).Select(i => $"w{i:00}")];
                using var g = new Group(directory, Watching, [new("mia", "store"), .. crowd.Select(c => new Person(c, "store")), new("gus", "hall")]);
                g.Job("mia", "carry", "crates", wait, wait + 20);
                g.Knowing(x =>
                {
                    x.Until(y => y.Did("mia", "carry"), "Mia must carry");
                    var saw = crowd.Where(c => x.Case(c)?.By == "mia").ToArray();
                    Require(saw.Length == expected, $"{expected} of {others} notice it, not {saw.Length}.");
                    Require(x.Case("gus") == null && x.Case("mia")?.By == null, "Neither Gus next door nor Mia herself.");
                    for (int i = 0; i < others; i++) if (saw.Contains(crowd[i])) times[i]++;
                }, [.. crowd.Append("gus").Append("mia").Select(c => (c, Wonders()))]);
            }
            if (others > 8) Require(times.Min() >= 3 && times.Max() < 30, $"Of {others} people, everybody notices some of 30 deliveries and nobody all of them: {string.Join(" ", times)}.");
        }
    }

    // Taking a meal can't fill the shelf, and nobody gets a key because somebody else picks one up.
    private static void WhatCantHaveHelped(string directory)
    {
        using var g = new Group(directory, Watching, [new("ann", "room"), new("bob", "room")]);
        g.Give("shelf", 1);
        g.Job("bob", "eat", "shelf", 0, 50);
        g.Knowing(x => Require(x.Until(y => y.Did("bob", "eat"), "Bob must eat").Case("ann") == null, "Taking from the shelf doesn't fill it."),
            ("ann", All(Wonders(), mind => mind["sightings"]!.AsArray().Single(s => (string?)s!["siteId"] == "room")!["targets"]![0]!["available"] = 1, mind => mind["inquiry"]!["questions"]![0]!["seen"] = 1, mind => mind["inquiry"]!["questions"]![0]!["needed"] = 2)));
        // Taking one somewhere else is like anything else that's done there.
        using var o = new Group(directory, Watching, [new("ann", "store"), new("bob", "store")], sites: [Group.Usual[0], Group.Usual[1], Group.Usual[2] with { Targets = ["crates", "broom3", "larder"] }]);
        o.Give("larder", 5, "meal");
        o.Job("bob", "eat", "larder", 0, 50);
        o.Knowing(x =>
        {
            var before = x.Of("ann").Inquiry!.Questions;
            Require(x.Until(y => y.Did("bob", "eat"), "Bob must eat").Case("ann") is { ActionId: "eat", TargetId: "larder", By: "bob" }, "She can't know that it doesn't fill the shelf in the room.");
            Require(before is [{ Trial: null }], "What the host has read before stays as it was.");
        }, ("ann", Wonders()));
        using var h = new Group(directory, Watching, [new("ann", "store"), new("bob", "store")]);
        h.Job("bob", "carry", "crates", 0, 50);
        h.Knowing(x => Require(x.Until(y => y.Did("bob", "carry"), "Bob must carry").Case("ann", "without:key") == null, "What others do doesn't give her a key."),
            ("ann", mind => mind["inquiry"]!["questions"] = new JsonArray(new JsonObject { ["condition"] = "without:key", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 0, ["since"] = 0 })));
    }

    // They see that something fails in the cold, but not that the other one was hungry.
    private static void TheySeeOthersFail(string directory)
    {
        Site[] cold = [Group.Usual[0], Group.Usual[1], Group.Usual[2] with { Tags = ["cold"] }];
        using var g = new Group(directory, Watching, [new("ann", "store"), new("bob", "store", 10)], host: true, sites: cold) { Works = (_, _) => false };
        g.Job("bob", "carry", "crates", 0, 50);
        g.Knowing(x =>
        {
            x.Until(y => y.Events.Any(e => e.ActorId == "bob" && e.Kind == "declined"), "Bob must fail");
            Require(x.Book("bob").Failures.Select(f => f.Condition).Order(StringComparer.Ordinal).SequenceEqual(["low:food", "tag:cold"]), "Setup: Bob must know that he was hungry, and that it's cold.");
            Require(x.Book("ann").Failures is [{ ActionId: "carry", Condition: "tag:cold", FailedWith: 1, WorkedWith: 0, FailedWithout: 0, WorkedWithout: 0 }], "Ann only knows that it's cold.");
            Require(x.Case("ann") == null, "Whatever fails can't have helped.");
            // She has noticed herself that she fails when she's hungry. Bob can't tell her anything about that.
            x.Works = (_, _) => true;
            x.Until(y => y.Did("bob", "carry"), "Bob must carry");
            Require(x.Book("ann").Failures.Single(f => f.Condition == "tag:cold") is { WorkedWith: 1 }, "She also sees that it works.");
        }, ("ann", Wonders()));
        // If it's only put off, or nobody knows yet how it went, there's nothing to learn from it.
        foreach (bool pending in new[] { false, true })
        {
            (g.Disposition, g.OutcomePending) = ("transient", pending);
            g.Knowing(x =>
            {
                if (pending) x.Works = (_, _) => true;
                x.Until(y => y.Events.Any(e => e.ActorId == "bob" && e.Kind is "declined" or "completed" && e.Step?.ActionId == "carry"), "Bob must have an answer");
                Require(x.Book("ann").Failures is [{ FailedWith: 1, WorkedWith: 0, FailedWithout: 0, WorkedWithout: 0 }], "She can't tell yet how it went.");
            }, ("ann", All(Wonders(), Failed("tag:cold", 1, 0))));
        }
        (g.Disposition, g.OutcomePending) = (null, false);
        g.Knowing(x =>
        {
            x.Until(y => y.Events.Any(e => e.ActorId == "bob" && e.Kind == "declined"), "Bob must fail");
            Require(x.Book("ann").Failures.Single(f => f.Condition == "low:food") is { FailedWith: 2, WorkedWithout: 1, WorkedWith: 0, FailedWithout: 0 }, "Whether she was hungry has nothing to do with Bob.");
        }, ("ann", All(Wonders(), Failed("low:food", 2, 1))));
    }

    // Bob has to find out how to do it first: he tries 50, 25 and 37. He gets something done each time, but only the last one works.
    private static void TryingOut(string directory)
    {
        Site[] cold = [Group.Usual[0], Group.Usual[1], Group.Usual[2] with { Tags = ["cold"] }];
        using var g = new Group(directory, Watching, [new("ann", "store"), new("bob", "store")], sites: cold, trials: [new("crate", 37, 1)]);
        g.Job("bob", "carry", "crates", 0, 100, period: 1_000);
        g.Knowing(x =>
        {
            for (int times = 1; times <= 3; times++)
            {
                x.Run(3);
                foreach (string who in new[] { "ann", "bob" })
                {
                    Require(x.Case(who) is { ActionId: "carry" } == (times == 3), $"After {times} tries only what worked can have helped, {who}.");
                    Require(x.Book(who).Failures.Single(f => f.Condition == "tag:cold") is var f && (f.FailedWith, f.WorkedWith) == (Math.Min(times, 2), times == 3 ? 1 : 0), $"After {times} tries, {who}.");
                }
            }
        }, ("ann", Wonders()), ("bob", Wonders()));
    }

    // Bob and Cat do the same at the same time. Later the game says that Cat's didn't work. That says nothing about Bob's.
    private static void WhoseFailure(string directory)
    {
        foreach (bool bobFirst in new[] { true, false })
        {
            Person bob = new("bob", "store"), cat = new("cat", "store");
            using var g = new Group(directory, Watching, bobFirst ? [bob, cat] : [cat, bob], host: true) { OutcomePending = true };
            foreach (string who in new[] { "bob", "cat" }) g.Job(who, "carry", "crates", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("bob", "carry") && y.Did("cat", "carry"), "Both must carry");
                var done = x.Events.Where(e => e.Kind == "completed" && e.Step?.ActionId == "carry").ToDictionary(e => e.ActorId, e => e.Step!.Token);
                Require(x.Case("cat") is { ActionId: "carry", DoneAt: { } at } now && at == x.Tick && now.By == (bobFirst ? "bob" : null), "Setup: she must follow whoever was first.");
                x.Game.ReportActionOutcome(new("cat", done["cat"], x.Tick, false));
                Require(x.Case("cat")?.By == (bobFirst ? "bob" : null) && x.Case("cat") != null == bobFirst, $"Bob first: {bobFirst}. Only her own can be forgotten.");
            }, ("cat", Wonders()));
        }
    }

    // When they notice something for the first time, everything before was without it. For how they feel themselves only their own acts count.
    // For what's special about a place, what they saw others do counts as well.
    private static void FirstNotice(string directory)
    {
        Site[] cold = [Group.Usual[0], Group.Usual[1], Group.Usual[2] with { Tags = ["cold", "wet"] }];
        // Of what they saw before, 4 failed and 6 worked. Of what they did themselves, 7 failed and 9 worked.
        JsonObject all = Counts("tag:cold", 1, 2, 3, 4), own = Counts("low:rest", 2, 3, 5, 6);
        foreach (var (watch, known, hungry, wet) in new (bool, JsonObject[], (int, int), (int, int))[]
        {
            (true, [all, own], (7, 9), (4, 6)), (true, [own, all], (7, 9), (4, 6)), (true, [all], (0, 0), (4, 6)), (true, [own], (7, 9), (7, 9)), (true, [], (0, 0), (0, 0)),
            // Whoever only sees what they do themselves has the same number everywhere.
            (false, [all], (4, 6), (4, 6)), (false, [own], (7, 9), (7, 9))
        })
        {
            using var g = new Group(directory, watch ? Watching : new(1, 32, 12), [new("ann", "store", 10)], sites: cold);
            g.Job("ann", "carry", "crates", 0, 50);
            g.Knowing(x =>
            {
                x.Until(y => y.Did("ann", "carry"), "Ann must carry");
                foreach (var (condition, before) in new[] { ("low:food", hungry), ("tag:wet", wet) })
                    Require(x.Book("ann").Failures.Single(f => f.Condition == condition) is { FailedWith: 0, WorkedWith: 1 } f && (f.FailedWithout, f.WorkedWithout) == before,
                        $"Watching {watch}, she knows {string.Join(" ", known.Select(k => k["condition"]))}: before {condition} it was {before}.");
            }, ("ann", mind => mind["inquiry"]!["failures"] = new JsonArray([.. known.Select(k => k.DeepClone())])));
        }
    }

    private static JsonObject Counts(string condition, int failedWith, int workedWith, int failedWithout, int workedWithout) => new()
        { ["actionId"] = "carry", ["condition"] = condition, ["failedWith"] = failedWith, ["workedWith"] = workedWith, ["failedWithout"] = failedWithout, ["workedWithout"] = workedWithout, ["tick"] = 0 };

    // Amy and Ben bring something at the same moment, and there are two empty shelves. Ben tries it for the first shelf himself. For the second he goes by what
    // Amy did. Those are two things that were done, so they count twice.
    private static void TwoOfThem(string directory)
    {
        Site[] sites = [Group.Usual[0] with { Targets = ["broom2", "shelf2"] }, Group.Usual[1], Group.Usual[2]];
        using var g = new Group(directory, Watching, [new("amy", "store"), new("ben", "store", 40)], sites: sites);
        g.Give("shelf2", 0, "meal");
        g.Job("amy", "carry", "crates", 0, 50);
        g.After = (x, what) => { if (what == "carry") { x.Give("shelf", 5); x.Give("shelf2", 5); } };
        g.Knowing(x =>
        {
            x.Until(y => y.Did("amy", "carry") && y.Did("ben", "carry"), "both must carry");
            Require(x.Book("ben").Questions is [{ SiteId: "room", Trial: { By: null, DoneAt: { } mine } }, { SiteId: "hall", Trial: { By: "amy", DoneAt: { } hers } }] && mine == hers, "Setup: his own for the room, Amy's for the hall, at the same time.");
            // He passes the room on his way to the hall.
            x.Job("ben", "sweep", "broom2", x.Tick, x.Tick + 50);
            foreach (var (place, times) in new[] { ("room", 1), ("hall", 2) })
                Require(x.Until(y => y.Of("ben").Place == place, $"Ben must go to the {place}").Found("ben").Single(r => r.ActionId == "carry") is { Same: 0, Better: var better } && better == times, $"In the {place} he has seen {times} times that it helped.");
        }, ("ben", All(Wonders(), Knows("sweep", 0, 5), SawStore, mind =>
        {
            var hall = mind["inquiry"]!["questions"]![0]!.DeepClone().AsObject();
            hall["siteId"] = "hall";
            mind["inquiry"]!["questions"]!.AsArray().Add(hall);
            Saw("hall", ["room"], ("broom2", "dirt", 1_000), ("shelf2", "meal", 0))(mind);
        })));
    }

    private static Action<JsonObject> Failed(string condition, int with, int workedWithout) => mind => mind["inquiry"]!["failures"] = new JsonArray(new JsonObject
        { ["actionId"] = "carry", ["condition"] = condition, ["failedWith"] = with, ["workedWith"] = 0, ["failedWithout"] = 0, ["workedWithout"] = workedWithout, ["tick"] = 0 });

    // ---- Telling ----

    // Ann is hungry, the shelf is empty, and Bob knows what helps. She asks him before she tries anything.
    private static void TheyAsk(string directory)
    {
        foreach (bool tell in new[] { true, false })
        {
            using var g = new Group(directory, tell ? Telling : new(1, 32, 12), [new("ann", "store", 40), new("bob", "store")]);
            g.Knowing(x =>
            {
                x.Run();
                if (!tell)
                {
                    Require(x.Heard("ann").Length == 0 && x.Book("ann").Asked == null, "Without the setting nobody asks.");
                    return;
                }
                Require(x.Heard("ann") is [{ Condition: "short:meal", ActionId: "carry", Elsewhere: true, Better: 5, Same: 1, Ticks: 0, From: "bob", Source: "bob", Hops: 1, Tick: 0 }], "She must know what Bob found out.");
                Require(x.Book("ann").Asked is [{ ActorId: "bob", Tick: 0 }] && x.Found("ann").Length == 0, "It isn't something she found out herself.");
                // Bob counts for two cases, because she trusts him half. Five of his six went well.
                Require(x.Of("ann").Choice?.Reason == "trial" && x.Case("ann") is { ActionId: "carry", ExpectedBps: var odds } && odds == 10_000 * (166 + 100) / (166 + 33 + 200), $"She must try that first, not {x.Case("ann")}.");
                Require(x.Heard("bob").Length == 0 && x.Book("bob").Asked == null, "Bob wonders about nothing, so he asks nobody.");
            }, ("ann", All(Wonders(), SawStore)), ("bob", Knows("carry", 5, 1)));
        }
        // There are no crates either. She asks about both at once.
        using var h = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")]);
        h.Leave("crates", 0);
        h.Knowing(x => Require(x.Run().Heard("ann") is [{ Condition: "short:crate", ActionId: "sweep" }] && x.Book("ann").Asked is [{ ActorId: "bob" }], $"She also asks about the crates, not {string.Join(", ", x.Heard("ann").AsEnumerable())}."),
            ("ann", All(Wonders(), Knows("carry", 5))), ("bob", Knows("sweep", 5, elsewhere: false, condition: "short:crate")));
        // What she remembers is limited. What she knows least about goes first.
        using var f = new Group(directory, new(1, 2, 12) { TellHops = 3 }, [new("ann", "store", 40), new("bob", "store")]);
        f.Knowing(x => Require(x.Run().Heard("ann").Select(r => r.ActionId).SequenceEqual(["carry", "harvest"]), $"She must forget the sweeping, not {string.Join(", ", x.Heard("ann").AsEnumerable())}."),
            ("ann", All(Wonders(), SawStore, Told("cid", "cid", 1, "carry", 9, condition: "short:crate"), Told("cid", "cid", 1, "sweep", 1, 1, condition: "short:crate"))), ("bob", Knows("harvest", 5)));
    }

    // They ask the one they trust most, then the next, and nobody twice before something new can have happened.
    private static void WhomTheyTrust(string directory)
    {
        using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store"), new("cid", "store"), new("dan", "store", Share: false), new("eve", "hall")], social: true,
            sites: [new("store", [], ["shelf", "crates", "broom"]), new("hall", [], ["broom2"])]);
        // Dan helped her most, then Cid. Bob lied to her.
        foreach (var (who, times) in new[] { ("dan", 5), ("cid", 2) })
            for (int i = 0; i < times; i++) g.Game.RecordSocial(new($"help-{who}{i}", 0, who, "help", Other: "ann"));
        g.Game.RecordSocial(new("lie", 0, "bob", "deception", Other: "ann"));
        g.Knowing(x =>
        {
            x.Run();
            Require(x.Book("ann").Asked is [{ ActorId: "dan", Tick: 0 }] && x.Heard("ann").Length == 0, "She asks Dan first, who keeps things to himself.");
            x.Until(y => y.Book("ann").Asked!.Length == 2, "she must ask again");
            Require(x.Book("ann").Asked![1].ActorId == "cid" && x.Heard("ann") is [{ From: "cid", ActionId: "sweep" }], "Then she asks Cid.");
            x.Until(y => y.Book("ann").Asked!.Length == 3, "she must ask again");
            Require(x.Book("ann").Asked![2].ActorId == "bob" && x.Heard("ann").Any(h => h is { From: "bob", ActionId: "carry" }), "Bob comes last, but he's asked too.");
            long first = x.Book("ann").Asked![0].Tick;
            x.Until(y => !y.Book("ann").Asked!.Any(a => a.Tick == first), "she must ask Dan again");
            Require(x.Book("ann").Asked!.Last() is { ActorId: "dan" } again && again.Tick >= first + 12, $"Dan is asked again after 12 ticks, not {x.Book("ann").Asked!.Last()}.");
            Require(x.Book("ann").Asked!.All(a => a.ActorId != "eve"), "Nobody can ask somebody who isn't there.");
        }, ("bob", Knows("carry", 5, elsewhere: false)), ("cid", Knows("sweep", 5, elsewhere: false)), ("dan", Knows("carry", 5, elsewhere: false)), ("eve", Knows("carry", 5, elsewhere: false)));
    }

    // If she trusts them all alike, the names decide. And 12 ticks later she can ask again, not before.
    private static void WhenTheyAskAgain(string directory)
    {
        using var g = new Group(directory, Telling, [new("ann", "store", 40), new("cid", "store"), new("bob", "store")], sites: [new("store", [], ["shelf"])]);
        for (int i = 0; i < 40; i++)
        {
            long t = g.Run().Tick;
            Require(g.Book("ann").Asked is { } asked && asked.Select(a => (a.ActorId, a.Tick)).SequenceEqual(t % 12 == 0 ? [("cid", t - 11), ("bob", t)] : [("bob", t - t % 12), ("cid", t - t % 12 + 1)]),
                $"At {t} she must have asked Bob first, then Cid, each once in 12 ticks: {JsonSerializer.Serialize(g.Book("ann").Asked)}.");
        }
    }

    // It counts like 4 cases of their own at most, less with less trust and each time it was told.
    private static void HowFarItGets(string directory)
    {
        foreach (var (helped, lied, hops, better, same, expected) in new[]
        {
            (0, 0, 1, 8, 0, 7_500), (0, 0, 2, 8, 0, 6_666), (0, 0, 3, 8, 0, 10_000 * 166 / 266), (5, 0, 1, 8, 0, 10_000 * 500 / 600), (5, 0, 1, 3, 0, 10_000 * 400 / 500), (0, 2, 1, 8, 0, 5_000),
            (5, 0, 1, 6, 2, 10_000 * 400 / 600), (5, 0, 2, 8, 0, 7_500)
        })
        {
            using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")], social: true);
            for (int i = 0; i < helped; i++) g.Game.RecordSocial(new($"help{i}", 0, "bob", "help", Other: "ann"));
            for (int i = 0; i < lied; i++) g.Game.RecordSocial(new($"lie{i}", 0, "bob", "deception", Other: "ann"));
            g.Knowing(x =>
            {
                x.Run();
                int odds = x.Case("ann") is { ActionId: "carry" } trial ? trial.ExpectedBps : 0;
                Require(odds == expected || expected == 5_000 && odds == 0, $"Helped {helped} and lied {lied} times, told {hops} times, {better} against {same}: she expects {expected}, not {x.Case("ann")}.");
            }, ("ann", All(Wonders(), SawStore, Told("bob", hops == 1 ? "bob" : "zoe", hops, "carry", better, same))));
        }
        // There's nothing else to do here. What helps against something else, or somewhere else, says nothing about this. Neither does a liar.
        foreach (var (lied, told, expected) in new[]
        {
            (0, Told("bob", "bob", 1, "carry", 8, elsewhere: false), 7_500), (0, Told("bob", "bob", 1, "carry", 8), 5_000), (0, Told("bob", "bob", 1, "carry", 8, elsewhere: false, condition: "short:crate"), 5_000),
            (4, Told("bob", "bob", 1, "carry", 8, elsewhere: false), 5_000)
        })
        {
            using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store", Share: false)], sites: [new("store", [], ["shelf", "crates"])], social: true);
            for (int i = 0; i < lied; i++) g.Game.RecordSocial(new($"lie{i}", 0, "bob", "deception", Other: "ann"));
            g.Run();
            g.Knowing(x => Require(x.Until(y => y.Case("ann") != null, "she must try something").Case("ann") is { ActionId: "carry" } trial && trial.ExpectedBps == expected, $"She expects {expected}, not {x.Case("ann")}."), ("ann", All(Fresh, told)));
        }
        // Bob has it from Cid. He can tell it as often as the setting allows.
        foreach (var (hops, limit) in new[] { (1, 1), (1, 2), (2, 2), (2, 3), (3, 3) })
        {
            using var g = new Group(directory, new(1, 32, 12) { TellHops = limit }, [new("ann", "store", 40), new("bob", "store")]);
            g.Knowing(x => Require(x.Run().Heard("ann") is var heard && (hops < limit ? heard is [{ From: "bob", Source: "cid", ActionId: "carry", Better: 5, Tick: 0 } h] && h.Hops == hops + 1 : heard.Length == 0),
                $"Told {hops} times, {limit} at most: she can't know {string.Join(", ", x.Heard("ann").AsEnumerable())}."), ("ann", All(Wonders(), SawStore)), ("bob", Told(hops == 1 ? "cid" : "dan", "cid", hops, "carry", 5)));
        }
    }

    // However often they hear the same thing, it doesn't get any truer.
    private static void NothingAddsUp(string directory)
    {
        // What Ann told Bob is no news to her. And two who both only heard of it don't make each other surer.
        foreach (var (ann, bob, expected) in new (Action<JsonObject>, Action<JsonObject>, HeardFinding?)[]
        {
            (Knows("sweep", 0, 9), Told("ann", "ann", 1, "carry", 5), null),
            (Told("cid", "cid", 1, "carry", 5), Told("cid", "cid", 1, "carry", 5), new("short:meal", "carry", 5, 0, 0, "cid", "cid", 1, 0) { Elsewhere = true }),
            // Closer to the source is better.
            (Told("cid", "dan", 3, "carry", 5), Told("dan", "dan", 1, "carry", 4), new("short:meal", "carry", 4, 0, 0, "bob", "dan", 2, 0) { Elsewhere = true }),
            (Told("cid", "dan", 2, "carry", 5), Told("dan", "dan", 1, "carry", 4), new("short:meal", "carry", 5, 0, 0, "cid", "dan", 2, 0) { Elsewhere = true }),
            (Told("cid", "cid", 1, "carry", 5), Knows("carry", 4), new("short:meal", "carry", 5, 0, 0, "cid", "cid", 1, 0) { Elsewhere = true }),
            // Bob may know more by now.
            (Told("bob", "bob", 1, "carry", 5), Knows("carry", 6, 2), new("short:meal", "carry", 6, 2, 0, "bob", "bob", 1, 0) { Elsewhere = true }),
            (Told("bob", "dan", 2, "carry", 5), Told("cid", "dan", 2, "carry", 7), new("short:meal", "carry", 7, 0, 0, "bob", "dan", 3, 0) { Elsewhere = true })
        })
        {
            using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")]);
            g.Knowing(x => Require(x.Run().Heard("ann") is var heard && (expected == null ? heard.Length == 0 : heard is [var one] && one == expected), $"She must know {expected}, not {string.Join(", ", x.Heard("ann").AsEnumerable())}."),
                ("ann", All(Wonders(), SawStore, ann)), ("bob", bob));
        }
        using var t = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store", 40)]);
        t.Knowing(x =>
        {
            x.Works = (_, _) => true;
            for (int i = 0; i < 100; i++)
            {
                x.Run();
                foreach (string who in new[] { "ann", "bob" })
                    Require(x.Heard(who).All(h => h is { From: "cid", Source: "cid", Hops: 1, Better: 5 }) && x.Heard(who).Length == 1, $"{who} still has it from Cid.");
            }
            Require(x.Book("ann").Asked != null || x.Book("bob").Asked != null, "Setup: they must keep asking each other.");
        }, ("ann", All(Wonders(), SawStore, Told("cid", "cid", 1, "carry", 5))), ("bob", All(Wonders(), SawStore, Told("cid", "cid", 1, "carry", 5))));
    }

    // It helped at once, and it came by itself that often in that many ticks.
    private static Action<JsonObject> ByItself(int better, long ticks) => mind =>
    {
        mind["inquiry"]!["remedies"]![0]!["ticks"] = 0;
        mind["inquiry"]!["waits"] = new JsonArray(new JsonObject { ["condition"] = "short:meal", ["better"] = better, ["ticks"] = ticks, ["tick"] = 0 });
    };

    // They tell what they believe in most themselves, and nothing if nothing has helped.
    private static void WhatTheyTell(string directory)
    {
        foreach (var (what, bob, expected) in new (string, Action<JsonObject>, string?)[]
        {
            ("the surest", All(Knows("sweep", 2, 1), Knows("carry", 6, 1)), "carry"),
            ("the surest, in another order", All(Knows("carry", 6, 1), Knows("sweep", 2, 1)), "carry"),
            ("both the same", All(Knows("sweep", 3), Knows("carry", 3)), "carry"),
            ("both the same, right there", All(Knows("sweep", 3, elsewhere: false), Knows("carry", 3, elsewhere: false)), "carry"),
            ("nothing that never helped", Knows("carry", 0, 5), null),
            ("nothing that hasn't helped him, although he heard of it", All(Knows("carry", 0, 5), Told("cid", "cid", 1, "carry", 9)), null),
            ("what he found out himself rather than what he heard", All(Knows("sweep", 3), Told("cid", "cid", 1, "carry", 9)), "sweep"),
            ("what he heard, if he doubts his own", All(Knows("sweep", 1, 2), Told("cid", "cid", 1, "carry", 9)), "carry"),
            ("nothing about other things", Knows("harvest", 5, condition: "short:crate"), null),
            ("nothing he heard about other things", Told("cid", "cid", 1, "harvest", 5, condition: "short:crate"), null),
            ("nothing about looking somewhere else", mind => mind["inquiry"]!["remedies"]!.AsArray().Add(new JsonObject { ["condition"] = "short:meal", ["better"] = 5, ["same"] = 0, ["ticks"] = 0, ["tick"] = 0 }), null),
            ("nothing that comes by itself just as often", All(Knows("carry", 5, 1), ByItself(3, 3)), null),
            ("nothing that comes by itself just as fast", All(Knows("carry", 5, 1), ByItself(64, 1)), null),
            ("nothing that was there at once by itself", All(Knows("carry", 5, 1), ByItself(1, 0)), null),
            ("what helps faster than it comes by itself", All(Knows("carry", 5, 1), ByItself(1, 20)), "carry"),
        })
        {
            using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")]);
            g.Knowing(x => Require(x.Run().Heard("ann") is var heard && (expected == null ? heard.Length == 0 : heard is [{ ActionId: var action }] && action == expected), $"Bob must tell {what}, not {string.Join(", ", x.Heard("ann").AsEnumerable())}."),
                ("ann", All(Wonders(), SawStore)), ("bob", bob));
        }
        // It helped him as often here as elsewhere.
        using (var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")]))
            g.Knowing(x => Require(x.Run().Heard("ann") is [{ ActionId: "carry", Elsewhere: null }], $"Here comes first, not {string.Join(", ", x.Heard("ann").AsEnumerable())}."), ("ann", All(Wonders(), SawStore)), ("bob", All(Knows("carry", 3), Knows("carry", 3, elsewhere: false))));
        // It counts when she was told, not when he was.
        using (var g = new Group(directory, Telling, [new("ann", "store", 80), new("bob", "store")], decay: 2))
            g.Knowing(x => Require(x.Until(y => y.Heard("ann").Length > 0, "she must ask").Heard("ann") is [{ From: "bob", Source: "cid", Tick: > 0 } h] && h.Tick == x.Book("ann").Asked![0].Tick, $"She was told later than he: {string.Join(", ", x.Heard("ann").AsEnumerable())}."),
                ("ann", All(Wonders(), SawStore)), ("bob", Told("cid", "cid", 1, "carry", 5)));
        // On the way he says nothing, and somewhere else nobody hears him. She gets hungry after he has left.
        foreach (var (place, way) in new[] { ("store", 10), ("store", 1), ("hall", 1) })
        {
            using var g = new Group(directory, Telling, [new("ann", "store", 80), new("bob", place)], decay: 2);
            if (way > 1) g.Game.ReviseHabitat(new(1, "connect", "store", "room", way));
            if (way > 1) g.Job("bob", "sweep", "broom", 0, 50);
            g.Knowing(x =>
            {
                x.Run(4);
                Require(x.Of("bob") is { Place: var at, Step: var step } && at == place && way > 1 == step is { ActionId: null }, "Setup: Bob must be on the way, or not.");
                Require(x.Book("ann").Questions.Length > 0 && x.Heard("ann").Length == (place == "store" && way == 1 ? 1 : 0) && x.Book("ann").Asked == null == (place != "store" || way > 1), "Nobody can ask somebody who isn't there.");
            }, ("ann", All(Wonders(), SawStore)), ("bob", Knows("carry", 5)));
        }
    }

    private static void WhatTheyDoWithIt(string directory)
    {
        // Told about a harvest, but she knows no field.
        using (var g = new Group(directory, Telling, [new("ann", "room", 40), new("bob", "room")]))
            g.Knowing(x =>
            {
                x.Run(60);
                Require(x.Heard("ann") is [{ ActionId: "harvest" }] && !x.Did("ann", "harvest") && x.Of("ann").Sightings.All(s => s.Targets.All(t => t.ResourceId != "corn")), "She's told what helps, but not where.");
            }, ("ann", Wonders()), ("bob", Knows("harvest", 5)));
        // She was told about crates from another place. If she finds some, it was worth looking around.
        foreach (var (action, elsewhere, worthIt) in new[] { ("carry", true, true), ("carry", false, false), ("harvest", true, false) })
        {
            using var g = new Group(directory, Telling, [new("ann", "room", 40)], sites: [new("room", ["store"], ["shelf"]), new("store", ["room"], ["crates"])]);
            g.Knowing(x =>
            {
                x.Until(y => y.Of("ann").Place == "store", "she must look around");
                Require(x.Book("ann").Remedies.Single(r => r.ActionId == null) is { Condition: "short:meal" } r && (r.Better, r.Same) == (worthIt ? (1, 0) : (0, 1)), $"Told about {action}, elsewhere {elsewhere}: looking around was {(worthIt ? "" : "not ")}worth it.");
            }, ("ann", All(Fresh, Told("bob", "bob", 1, action, 4, elsewhere: elsewhere))));
        }
        // Somebody swears by sweeping, but nothing fills the shelf. Everybody tries it, and in the end nobody believes in it any more.
        string[] all = ["ann", "bob", "cid", "dan"];
        foreach (string believer in all)
        {
            using var g = new Group(directory, Both, [.. all.Select(who => new Person(who, "room", 10))]);
            g.Knowing(x =>
            {
                x.Run(20);
                Require(all.Count(who => x.Heard(who).Any(h => h is { ActionId: "sweep", Elsewhere: null } && h.From == believer)) >= 2, "Setup: the belief must spread.");
                x.Run(600);
                foreach (string who in all)
                    Require(x.Found(who).Single(r => r is { ActionId: "sweep", Elsewhere: null }) is { Same: >= 3 } mine && (who == believer ? mine.Better <= 4 && mine.Same > 2 * mine.Better : mine.Better == 0) &&
                        x.Heard(who).All(h => h.ActionId != "sweep" || h.Same > h.Better || h.Elsewhere == true), $"{who} must see through what {believer} said.");
            }, (believer, Knows("sweep", 4, elsewhere: false)));
        }
        // The shelf fills by itself about every 6 ticks. If what she was told takes 30, she can just as well wait. It's 30 each time, not altogether.
        foreach (var (ticks, does) in new[] { (8, true), (40, true), (240, false) })
        {
            using var g = new Group(directory, Telling, [new("ann", "store"), new("bob", "store", Share: false)], sites: [new("store", [], ["shelf", "crates"])]);
            g.Run(40);
            Require(g.Game.ReportNeedDelta(new("group", "hungry", "ann", "food", -50, g.Tick, "host", "a long day")), "Setup: Ann must get hungry.");
            g.Knowing(x =>
            {
                x.Run(3);
                Require(x.Case("ann")?.ActionId == (does ? "carry" : null), $"It takes {ticks} ticks for 8 times: she must {(does ? "" : "not ")}do it, not {x.Case("ann")}.");
            }, ("ann", All(Fresh, Told("bob", "bob", 1, "carry", 8, elsewhere: false, ticks: ticks, tick: 40), mind => mind["inquiry"]!["waits"] = new JsonArray(new JsonObject { ["condition"] = "short:meal", ["better"] = 1, ["ticks"] = 5, ["tick"] = 0 }))));
        }
        // Her own experience decides after a few tries, whatever she was told.
        using (var g = new Group(directory, Telling, [new("ann", "store", 40)]))
            g.Knowing(x => Require(x.Run().Case("ann")?.ActionId == "sweep", $"Six tries of her own count for more, not {x.Case("ann")}."),
                ("ann", All(Wonders(), SawStore, Saw("hall", ["room"], ("broom2", "dirt", 1_000)), Knows("carry", 0, 6), Told("bob", "bob", 1, "carry", 16))));
    }

    private static void ManyInOnePlace(string directory)
    {
        Person[] Crowd(string place) => [.. Enumerable.Range(0, 20).Select(i => new Person($"p{i:00}", place, 20 + 3 * i))];
        // Nobody knows anything. They still ask around, but not more than 8 of them in 12 ticks, and nobody twice.
        foreach (int within in new[] { 12, 40 })
        {
            using var g = new Group(directory, new(1, 4, within) { Watch = true, TellHops = 3 }, Crowd("room"), decay: 1, encoding: "br2");
            int most = 0;
            for (int i = 0; i < 300; i++)
            {
                g.Run();
                if (i % 100 == 99) g.Reopen();
                for (int k = 0; k < 20; k++)
                {
                    var book = g.Book($"p{k:00}");
                    most = Math.Max(most, book.Asked?.Length ?? 0);
                    Require((book.Asked?.Length ?? 0) <= 8 && book.Asked?.DistinctBy(a => a.ActorId).Count() == book.Asked?.Length && book.Asked?.All(a => a.Tick <= g.Tick) != false, $"Eight at most, and nobody twice: {JsonSerializer.Serialize(book.Asked)}");
                    Require((book.Heard?.Length ?? 0) <= 4 && book.Remedies.Length <= 4 && book.Heard is not { Length: 0 } && book.Asked is not { Length: 0 }, "Everybody remembers 4 things at most.");
                }
            }
            Require(most == 8, $"Setup: somebody must ask as many as they can, not {most}.");
        }
        // The shelf fills by itself every 40 ticks, and all of them do something all the time.
        foreach (var rule in new[] { new InquiryRule(1, 32, 12), Watching, Telling, Both })
        {
            using var g = new Group(directory, rule, Crowd("room"), decay: 2);
            g.Give("crates", 100_000);
            for (int i = 0; i < 2_000; i++) { if (i % 40 == 0) g.Give("shelf", 10); g.Run(); }
            int Times(string what, long from) => g.Events.Count(e => e.Tick > from && e.Kind == "completed" && e.Step?.ActionId == what);
            int useless = Times("carry", 1_000) + Times("sweep", 1_000);
            Require(useless < 600, $"With {rule} they spent {useless} of 20,000 ticks on useless things in the second half.");
            foreach (string what in new[] { "carry", "sweep" })
            {
                var known = g.All().SelectMany(b => b.Remedies).Where(r => r.Condition == "short:meal" && r.ActionId == what).ToArray();
                Require(known.Sum(r => r.Same) > 3 * known.Sum(r => r.Better), $"With {rule} they know that {what} doesn't help: {known.Sum(r => r.Better)} against {known.Sum(r => r.Same)}.");
            }
        }
    }

    // Whoever has left takes along what only they knew. What others heard stays.
    private static void WhoLeaves(string directory)
    {
        using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store"), new("cid", "hall", 40)], host: true);
        g.Knowing(x =>
        {
            x.Run();
            Require(x.Heard("ann") is [{ From: "bob" }], "Setup: Bob must have told Ann.");
            Require(x.Game.RetireActor(new("group", "gone", "bob", 1, 0, x.Tick, "left")), "Setup: Bob must be able to leave.");
            Require(x.Book("bob").Remedies.Length == 0 && x.Heard("ann") is [{ From: "bob", Source: "bob" }], "Ann still knows it.");
            x.Until(y => y.Did("ann", "carry"), "Ann must go on");
        }, ("ann", All(Wonders(), SawStore)), ("bob", Knows("carry", 5)));
        // Nobody asks somebody who isn't there any more, also after the game was opened again.
        foreach (bool reopened in new[] { false, true })
        {
            using var h = new Group(directory, Telling, [new("ann", "room", 40), new("bob", "room")], host: true);
            Require(h.Run().Book("ann").Asked is [{ ActorId: "bob" }], "Setup: Ann must ask Bob.");
            Require(h.Game.RetireActor(new("group", "gone", "bob", 1, 0, h.Tick, "left")), "Setup: Bob must be able to leave.");
            if (reopened) h.Reopen();
            long left = h.Tick;
            Require(h.Run(40).Book("ann") is { Questions.Length: > 0 } book && book.Asked?.Any(a => a.Tick > left) != true, $"Reopened {reopened}: Ann wonders on her own.");
        }
    }

    // A few who live together, and are asked and watched all the time. Dan works in the store, so there he can only watch.
    private static Group Household(string directory, InquiryRule rule, string? encoding = null, bool host = false, string[]? modules = null)
    {
        var g = new Group(directory, rule, [new("ann", "room", 60), new("bob", "store", 40), new("cid", "hall", 20), new("dan", "store", 70)], decay: 2, encoding: encoding, host: host, modules: modules)
            { After = (x, what) => { if (what == "carry") x.Give("shelf", 2); } };
        g.Job("dan", "sweep", "broom3", 0, 10, 12);
        return g;
    }

    private static void SameWhenReopened(string directory)
    {
        foreach (var (encoding, host) in new (string?, bool)[] { (null, true), ("br2", false) })
        {
            string Story(bool reopens)
            {
                using var g = Household(directory, Both, encoding, host);
                bool heard = false, watched = false;
                for (int i = 0; i < 230; i++)
                {
                    // They ask at the start and watch towards the end.
                    if (reopens && i is < 40 or >= 150) g.Reopen();
                    g.Run();
                    foreach (string who in new[] { "ann", "bob", "cid", "dan" }) (heard, watched) = (heard | g.Heard(who).Length > 0, watched | g.Case(who)?.By != null);
                }
                Require(heard && watched, $"Setup: they must watch and tell ({heard}, {watched}).");
                return g.Now + JsonSerializer.Serialize(g.Events);
            }
            Require(Story(true) == Story(false), $"Reopening at every tick must change nothing ({encoding ?? "plain"}, {(host ? "host" : "engine")}).");
        }
    }

    // The shelf fills by itself, so the game doesn't have to do anything between two calls.
    private static void SameForAnyClock(string directory)
    {
        string Story(int step, int budget)
        {
            using var g = Household(directory, Both);
            g.Game.SupplyTarget(new("shelf", "meal", 1, 2) { RegenUnits = 2, RegenIntervalTicks = 9, RegenCap = 4 });
            long batch = 0;
            for (long to = step; to <= 600; to += step)
                while (!g.Game.AdvanceAutonomy(new(to, budget, ++batch)).CaughtUp) { }
            Require(new[] { "ann", "bob", "cid", "dan" }.Any(who => g.Heard(who).Length > 0), "Setup: they must tell each other.");
            return g.Now[g.Now.IndexOf("ann", StringComparison.Ordinal)..];
        }
        string once = Story(600, 512);
        foreach (var (step, budget) in new[] { (1, 512), (3, 7), (50, 1), (600, 1), (600, 16) }) Require(Story(step, budget) == once, $"The clock must not matter (steps of {step}, {budget} at a time).");
    }

    // What somebody was told is between them. Others can't look it up.
    private static void NobodyElseKnows(string directory)
    {
        using var g = Household(directory, Both, modules: ["memory", "retrieval"]);
        g.Until(x => x.Heard("ann").Length > 0 && x.Book("ann").Asked != null, "Ann must hear something");
        var told = g.Heard("ann")[0];
        foreach (string observer in new[] { "bob", "cid", told.From })
        {
            string seen = JsonSerializer.Serialize(g.Game.InspectActor(new("ann", View: "actor", ObserverId: observer))) + JsonSerializer.Serialize(g.Game.SearchContext(new(observer, "ann heard what helps short meal carry", g.Tick, ListenerId: observer)).Hits);
            Require(!seen.Contains("eard", StringComparison.Ordinal) && !seen.Contains("sked", StringComparison.Ordinal) && !seen.Contains("short:", StringComparison.Ordinal) && !seen.Contains("hops", StringComparison.OrdinalIgnoreCase), $"{observer} must not see what Ann was told: {seen}");
        }
    }

    // What a game reads is its own copy.
    private static void ReadingChangesNothing(string directory)
    {
        using var g = new Group(directory, Telling, [new("ann", "store", 40), new("bob", "store")]);
        g.Knowing(x =>
        {
            x.Run();
            (x.Book("ann").Heard![0], x.Book("ann").Asked![0]) = (null!, null!);
            Require(x.Book("ann") is { Heard: [{ From: "bob" }], Asked: [{ ActorId: "bob" }] }, "Nobody can change what she knows from outside.");
        }, ("ann", All(Wonders(), SawStore)), ("bob", Knows("carry", 5)));
    }

    private static void TheSetting(string directory)
    {
        void Refuse(InquiryRule rule, string why)
        {
            using var x = new Group(directory, null, [new("ann", "room")]);
            try { x.Game.SetInquiry(rule); }
            catch (ArgumentException) { return; }
            throw new Exception(why);
        }
        foreach (int hops in new[] { -1, 0, 4 }) Refuse(new(1, 8, 12) { TellHops = hops }, $"{hops} hops must be refused.");

        // Off is off, however it's written.
        string Off(InquiryRule rule)
        {
            using var g = new Group(directory, rule, [new("ann", "store", 40), new("bob", "store", 40), new("cid", "room", 40)]);
            g.After = (x, what) => { if (what == "carry") x.Give("shelf", 2); };
            string save = g.Run(200).Save()["behavior"]!.ToJsonString();
            Require(!save.Contains("\"heard\"") && !save.Contains("\"asked\"") && !save.Contains("\"by\"") && !save.Contains("\"watch\"") && !save.Contains("\"tellHops\""), "Without the setting nothing new is in the save.");
            return save;
        }
        Require(Off(new(1, 32, 12)) == Off(new(1, 32, 12) { Watch = false }), "Set to false is the same as not set.");
        using (var g = new Group(directory, new(1, 32, 12) { Watch = false }, [new("ann", "room")])) Require(!g.Game.SetInquiry(new(1, 32, 12)), "It's the same setting.");

        using var t = new Group(directory, Both, [new("ann", "store"), new("bob", "hall")]);
        t.Knowing(x =>
        {
            Require(x.Game.SetInquiry(new(2, 32, 12) { Watch = true, TellHops = 2 }) && x.Heard("ann").Select(h => h.ActionId).SequenceEqual(["carry", "sweep"]), "What was told more often than allowed now is gone.");
            Require(x.Case("ann") is { By: "bob" } && x.Game.SetInquiry(new(3, 1, 12) { Watch = true, TellHops = 2 }) && x.Heard("ann") is [{ ActionId: "carry" }], "What they know least about goes first.");
            Require(x.Game.SetInquiry(new(4, 32, 12) { TellHops = 2 }) && x.Book("ann").Questions.Length == 1 && x.Case("ann") == null && x.Heard("ann").Length == 1, "Without watching nobody follows others any more.");
            Require(x.Book("ann").Asked!.Length == 1 && x.Game.SetInquiry(new(5, 32, 12)) && x.Book("ann") is { Heard: null, Asked: null }, "Without telling they know nothing from others.");
        }, ("ann", All(Wonders("carry", "crates", done: 0, aside: true, by: "bob", elsewhere: true), Told("bob", "bob", 1, "carry", 5), Told("bob", "cid", 2, "sweep", 3), Told("bob", "cid", 3, "harvest", 9),
            mind => mind["inquiry"]!["asked"] = new JsonArray(new JsonObject { ["actorId"] = "bob", ["tick"] = 0 }))));
    }

    private static void DamagedSaves(string directory)
    {
        using var g = new Group(directory, Both, [new("ann", "store"), new("bob", "hall")]);
        g.Run(2);
        var sound = All(mind => mind["inquiry"] = new JsonObject { ["questions"] = new JsonArray(), ["failures"] = new JsonArray(), ["remedies"] = new JsonArray(), ["waits"] = new JsonArray() },
            Wonders("carry", "crates", done: 1, aside: true, by: "bob", elsewhere: true), Told("bob", "cid", 2, "carry", 5), mind => mind["inquiry"]!["asked"] = new JsonArray(new JsonObject { ["actorId"] = "bob", ["tick"] = 1 }));
        g.Knowing(x => Require(x.Case("ann") is { By: "bob" } && x.Heard("ann").Length == 1, "Setup: without damage it must open."), ("ann", sound));
        void Broken(string reason, string what, Action<JsonNode> edit) => g.Refused(reason, "ann", All(sound, mind => edit(mind["inquiry"]![what] is JsonArray { Count: > 0 } list ? what == "questions" ? list[0]!["trial"]! : list[0]! : mind["inquiry"]!)));
        foreach (var (key, bad) in new (string, JsonNode?)[] { ("by", "ann"), ("by", " "), ("aside", null) }) Broken("Invalid saved trial.", "questions", trial => trial[key] = bad?.DeepClone());
        foreach (var (key, bad) in new (string, JsonNode?)[] { ("from", "ann"), ("source", "ann"), ("from", " "), ("source", ""), ("hops", 0), ("hops", 4), ("hops", 1), ("source", "bob"), ("better", 0), ("better", 17), ("same", 17), ("same", -1), ("ticks", -1), ("ticks", 1),
            ("tick", -1), ("tick", 3), ("condition", "low:food"), ("condition", "short:nothing"), ("actionId", "dance"), ("elsewhere", false) }) Broken("Invalid saved hearsay.", "heard", row => row[key] = bad?.DeepClone());
        Broken("Invalid saved hearsay.", "heard", row => (row["better"], row["same"]) = (0, 5));
        g.Refused("Invalid saved trial.", "ann", All(sound, mind => mind["inquiry"]!["questions"] = new JsonArray(new JsonObject { ["condition"] = "without:key", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 0, ["since"] = 0,
            ["trial"] = new JsonObject { ["actionId"] = "carry", ["targetId"] = "crates", ["expectedBps"] = 5_000, ["chosenAt"] = 0, ["doneAt"] = 0, ["seenAt"] = 0, ["aside"] = true, ["by"] = "bob" } })));
        g.Refused("Invalid saved hearsay.", "ann", All(sound, mind => mind["inquiry"]!["heard"]!.AsArray().Add(mind["inquiry"]!["heard"]![0]!.DeepClone())));
        g.Refused("Invalid saved hearsay.", "ann", All(sound, mind => mind["inquiry"]!["heard"] = new JsonArray()));
        foreach (var (key, bad) in new (string, JsonNode?)[] { ("actorId", "ann"), ("actorId", " "), ("tick", -1), ("tick", 3) }) Broken("Invalid saved list of who they asked.", "asked", row => row[key] = bad?.DeepClone());
        g.Refused("Invalid saved list of who they asked.", "ann", All(sound, mind => mind["inquiry"]!["asked"]!.AsArray().Add(mind["inquiry"]!["asked"]![0]!.DeepClone())));
        g.Refused("Invalid saved list of who they asked.", "ann", All(sound, mind => mind["inquiry"]!["asked"] = new JsonArray()));
        g.Refused("Invalid saved list of who they asked.", "ann", All(sound, mind => mind["inquiry"]!["asked"] = new JsonArray([.. Enumerable.Range(0, 9).Select(i => new JsonObject { ["actorId"] = $"p{i}", ["tick"] = 1 })])));
        // Each setting allows only its own part.
        using var watch = new Group(directory, Watching, [new("ann", "store")]);
        watch.Run(2);
        watch.Refused("Invalid saved hearsay.", "ann", sound);
        watch.Refused("Invalid saved list of who they asked.", "ann", All(sound, mind => mind["inquiry"]!.AsObject().Remove("heard")));
        using var tell = new Group(directory, Telling, [new("ann", "store")]);
        tell.Run(2);
        tell.Refused("Invalid saved trial.", "ann", sound);
        using var few = new Group(directory, new(1, 1, 12) { TellHops = 3 }, [new("ann", "store")]);
        few.Run(2);
        few.Refused("Invalid saved hearsay.", "ann", All(sound, mind => mind["inquiry"]!["questions"] = new JsonArray(), Told("bob", "cid", 2, "sweep", 5)));
    }

    internal static void Check(string directory)
    {
        TheySeeWhatHelps(directory);
        WhoSeesIt(directory);
        OneCaseAtATime(directory);
        OfSeveralTheLeastKnown(directory);
        InACrowd(directory);
        WhatCantHaveHelped(directory);
        TheySeeOthersFail(directory);
        TryingOut(directory);
        WhoseFailure(directory);
        FirstNotice(directory);
        TwoOfThem(directory);
        TheyAsk(directory);
        WhomTheyTrust(directory);
        WhenTheyAskAgain(directory);
        HowFarItGets(directory);
        NothingAddsUp(directory);
        WhatTheyTell(directory);
        WhatTheyDoWithIt(directory);
        WhoLeaves(directory);
        ManyInOnePlace(directory);
        SameWhenReopened(directory);
        SameForAnyClock(directory);
        NobodyElseKnows(directory);
        ReadingChangesNothing(directory);
        TheSetting(directory);
        DamagedSaves(directory);
        Console.WriteLine("PASS: #443 people learn from what others do and say");
    }
}
