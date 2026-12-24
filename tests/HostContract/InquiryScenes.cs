#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: one person in one situation. What they know is written into the save, so every rule can be checked by itself.</summary>
internal static partial class InquiryContract
{
    private static readonly ActionRule Eat = new("eat", 1, "meal", 1, 3, [new("food", 40)]), Carry = new("carry", 1, "crate", 1, 3, [new("rest", -1)]),
        Sweep = new("sweep", 1, "dirt", 1, 3, [new("rest", -1)]);
    private static readonly (string, string, int) Shelf = ("shelf", "meal", 0), Crates = ("crates", "crate", 1_000), Broom = ("broom", "dirt", 1_000);

    private static Site At(string id, string[] neighbors, string[] targets, params string[] tags) => new(id, neighbors, targets) { Tags = tags.Length == 0 ? null : tags };

    // What a failed check is about.
    [ThreadStatic] private static Scene? scene;

    /// <summary>Levels don't fall by themselves here, so whatever something is worth stays the same.</summary>
    private sealed class Scene : IDisposable
    {
        internal EngineSession Game;
        internal long Tick;
        internal readonly List<LifeEvent> Events = [];
        internal Func<string, bool> Works = _ => true;
        /// <summary>The host says later how it went.</summary>
        internal bool Later;
        internal string? Token;
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly bool host;
        private readonly int people;
        private readonly Dictionary<string, (string Resource, long Supplied, long Counted)> stock = [];
        private long batch;
        private int map;

        internal Scene(string directory, Site[] sites, ActionRule[] actions, (string Target, string Resource, int Units)[] targets, int food = 40, int rest = 90,
            InquiryRule? rule = null, bool host = false, int retention = 1_000, string home = "room", int people = 1, bool off = false, long start = 0, string[]? modules = null, int hunger = 1)
        {
            manifest = new(1, "scene", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", .. modules ?? []]);
            slot = Path.Combine(directory, $"scene-{Guid.NewGuid():N}.sim");
            (this.host, this.people) = (host, people);
            Game = EngineSession.Connect(manifest, slot);
            scene = this;
            if (!off) Game.SetInquiry(rule ?? new(1, 32, 12));
            Game.DefineNeed(new("food", 100, 0, hunger));
            Game.DefineNeed(new("rest", 100, 0));
            foreach (string r in actions.Select(a => a.ResourceId).Concat(targets.Select(t => t.Resource)).Distinct()) Game.DefineResource(new(r, 1_000_000));
            foreach (var a in actions) Require(Game.DefineAction(a).Applied, "Setup: every action must be defined.");
            foreach (var (target, resource, units) in targets) Give(target, units, resource);
            Game.SetupAutonomy(new(sites, Execution: host ? "host" : "sim", Retention: retention) { AttributeCauses = true });
            if (start > 0) Game.AdvanceAutonomy(new(Tick = start, 512, ++batch));
            foreach (string p in Enumerable.Range(0, people).Select(i => people == 1 ? "ann" : $"p{i}"))
            {
                Game.BindActor(new(p, p, "person"));
                Game.AddNeed(new(p, "food", food));
                Game.AddNeed(new(p, "rest", rest));
                Game.EnrollActor(new(p, home));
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
            Require(Game.ReconcileTarget(new("scene", target, units, s.Counted + 1, Tick, "host", "count")), "Setup: a count must apply.");
        }

        internal void Mark(string site, string tag, bool there = true) => Game.ReviseHabitat(new(++map, there ? "tag" : "untag", site, tag));
        internal void TakeAway(string site, string target) => Game.ReviseHabitat(new(++map, "detach", site, target));
        internal Mind Ann => Game.ReadAutonomy(new("ann")).Actor!;
        internal InquiryState Book => Ann.Inquiry ?? new([], [], [], []);
        internal Question? About(string condition, string? site = "room") => Book.Questions.SingleOrDefault(q => q.Condition == condition && q.SiteId == site);
        internal bool Did(string action) => Times(action) > 0;
        internal int Times(string action) => Events.Count(e => e.Kind == "completed" && e.Step?.ActionId == action);

        /// <summary>For the message when something else happened.</summary>
        internal string Now => people > 1 || Tick == 0 ? "" : $"\n  tick {Tick}, at {Ann.Place}, doing {Ann.Step?.Purpose} {Ann.Step?.ActionId} {Ann.Step?.TargetId} {Ann.Step?.Destination}, because of {Ann.Choice}\n  {JsonSerializer.Serialize(Ann.Inquiry)}\n  {string.Join(", ", Events.TakeLast(12).Select(e => $"{e.Tick} {e.Kind} {e.Step?.Purpose} {e.Step?.ActionId} {e.Step?.TargetId}"))}";

        internal Scene Run(long ticks = 1)
        {
            for (long end = Tick + ticks; Tick < end;)
            {
                Tick++;
                for (bool more = true; more;)
                {
                    var now = Game.AdvanceAutonomy(new(Tick, 512, ++batch));
                    foreach (var e in now.Events) Note(e);
                    more = !now.CaughtUp;
                    if (host && Ann is { Waiting: true, Step: { } step })
                    {
                        if (step.ActionId != null) Token = step.Token;
                        Note(Game.RespondAutonomy(new("ann", step.Token, step.ActionId == null || Works(step.ActionId)) { OutcomePending = Later && step.ActionId != null ? true : null }));
                        more = true;
                    }
                }
            }
            return this;
        }

        private void Note(LifeEvent e) => Events.Add(e);

        internal void Job(string action, string target, long start, long end) =>
            Game.SetCommitment(new("ann", "job", "boss", 1, action, start, end, 100, TargetId: target));

        internal void Refused(string reason, Action<JsonObject> edit)
        {
            Game.Save();
            SaveEdits.Refuse(manifest, slot, reason, save => edit(save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject()));
        }

        internal Scene Until(Func<Scene, bool> done, string what)
        {
            for (int i = 0; i < 200 && !done(this); i++) Run();
            Require(done(this), $"Setup: {what} within 200 ticks.");
            return this;
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        /// <summary>Goes on from here with other findings. Afterwards everything is as it was before.</summary>
        internal void Knowing(Action<JsonObject> edit, Action<Scene> then, Action<JsonObject>? mindToo = null, int? food = null)
        {
            Game.Save();
            var (mine, tick, count) = (Game, Tick, Events.Count);
            var (old, revision) = (batch, map);
            var counts = stock.ToDictionary();
            SaveEdits.Open(manifest, slot, save =>
            {
                var mind = save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject();
                if (mind["inquiry"] == null) mind["inquiry"] = new JsonObject { ["questions"] = new JsonArray(), ["failures"] = new JsonArray(), ["remedies"] = new JsonArray(), ["waits"] = new JsonArray() };
                edit(mind["inquiry"]!.AsObject());
                mindToo?.Invoke(mind);
                if (food == null) return;
                save["behavior"]!["actors"]![0]!["levels"]![0]!["level"] = food;
                mind["due"] = Tick + 1;
            }, opened =>
            {
                Game = opened;
                try { then(this); }
                finally
                {
                    (Game, Tick) = (mine, tick);
                    (batch, map) = (old, revision);
                    Events.RemoveRange(count, Events.Count - count);
                    foreach (var (k, v) in counts) stock[k] = v;
                }
            });
        }

        public void Dispose()
        {
            scene = null;
            Game.Dispose();
        }
    }

    // Each time it got better it took as long as given here. That can't be longer than the world has been going.
    private static JsonObject Helped(string? action, string condition, int better, int same, bool elsewhere = false, long usual = 0)
    {
        var row = new JsonObject { ["condition"] = condition, ["better"] = better, ["same"] = same, ["ticks"] = better * usual, ["tick"] = usual };
        if (action != null) row["actionId"] = action;
        if (elsewhere) row["elsewhere"] = true;
        return row;
    }
    private static JsonObject Failed(string action, string condition, int failedWith, int workedWith, int failedWithout, int workedWithout) => new()
        { ["actionId"] = action, ["condition"] = condition, ["failedWith"] = failedWith, ["workedWith"] = workedWith, ["failedWithout"] = failedWithout, ["workedWithout"] = workedWithout, ["tick"] = 0 };
    private static JsonObject Watched(string condition, int better, long ticks) => new() { ["condition"] = condition, ["better"] = better, ["ticks"] = ticks, ["tick"] = 0 };
    private static Action<JsonObject> Has(string list, params JsonObject[] rows) => book => book[list] = new JsonArray([.. rows.Select(r => r.DeepClone())]);
    private static JsonObject Asks(string resource, string site, string? action = null, string? on = null, int expected = 5_000, long? done = null, bool aside = false, int seen = 0, long at = 0)
    {
        var q = new JsonObject { ["condition"] = "short:" + resource, ["needed"] = 1, ["seen"] = seen, ["seenAt"] = at, ["since"] = 0, ["siteId"] = site };
        if (action == null) return q;
        var trial = new JsonObject { ["actionId"] = action, ["targetId"] = on, ["expectedBps"] = expected, ["chosenAt"] = 0 };
        if (done != null) (trial["doneAt"], trial["seenAt"]) = (done, Math.Min(at, done.Value));
        if (aside) trial["aside"] = true;
        q["trial"] = trial;
        return q;
    }
    /// <summary>A place they have seen before.</summary>
    private static Action<JsonObject> Saw(params Site[] places) => SawAt(0, places);

    private static Action<JsonObject> SawAt(long tick, params Site[] places) => mind =>
    {
        for (int i = 0; i < places.Length; i++)
        {
            var row = new JsonObject { ["siteId"] = places[i].SiteId, ["tick"] = tick, ["exits"] = new JsonArray([.. places[i].Neighbors.Select(n => JsonValue.Create(n))]),
                ["targets"] = new JsonArray([.. places[i].Targets.Select(t => t.Split(':')).Select(t => new JsonObject { ["targetId"] = t[0], ["resourceId"] = t[1], ["available"] = int.Parse(t[2]) })]) };
            if (places[i].Tags is { } tags) row["tags"] = new JsonArray([.. tags.Select(t => JsonValue.Create(t))]);
            mind["sightings"]!.AsArray().Insert(i, row);
        }
    };
    private static void JustSeen(JsonObject mind) => mind["sightings"]![0]!["tick"] = 20;
    private static Site[] Alone(params string[] targets) => [At("room", [], targets)];

    // How long they watched something and how often it got better by itself.
    private static void WaitingCounts(string directory)
    {
        using var s = new Scene(directory, Alone("shelf"), [Eat], [Shelf], food: 10, rule: new(1, 8, 2));
        s.Until(x => x.About("short:meal") != null, "they must ask about the shelf");
        long since = s.About("short:meal")!.Since;
        s.Run(9);
        Require(s.Book.Waits is [{ Condition: "short:meal", Better: 0 } w] && w.Ticks == s.Tick - since && w.Tick == s.Tick, $"They watched for {s.Tick - since} ticks, not {s.Book.Waits.FirstOrDefault()}.");
        s.Give("shelf", 1);
        long seen = s.Tick + 1 - since;
        s.Run();
        Require(s.Book.Waits is [{ Better: 1 } b] && b.Ticks == seen && s.About("short:meal") == null, "It got better by itself, and that settles it.");
        // 16 times as long as an effect may take. Then both are halved.
        s.Until(x => x.Times("eat") == 1, "they must eat");
        s.Knowing(Has("waits", Watched("short:meal", 5, 32)), x =>
        {
            x.Until(y => y.About("short:meal") != null, "they must ask again");
            x.Run();
            Require(x.Book.Waits is [{ Better: 2, Ticks: 16 }], $"Older times must count less, not {x.Book.Waits[0]}.");
        });
    }

    // Someone who wants nothing looks around less often. What counts is the time, not how often they looked.
    private static void WaitingIsTime(string directory)
    {
        using var s = new Scene(directory, Alone("shelf"), [Eat], [Shelf], food: 90);
        s.Knowing(Has("questions", Asks("meal", "room")), x =>
        {
            x.Run(50);
            Require(x.About("short:meal") is { SeenAt: > 20 } q && x.Book.Waits is [{ Better: 0 } w] && w.Ticks == q.SeenAt, "They watched the shelf from the start to when they last looked.");
        }, Saw(At("room", [], ["shelf:meal:0"])));
    }

    // Whatever gets better by itself anyway isn't worth an effort.
    private static void NoEffortForWhatHappensAnyway(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates]);
        s.Knowing(Has("waits", Watched("short:meal", 30, 40)), x =>
        {
            x.Run(4);
            Require(x.Times("carry") == 0 && x.About("short:meal") is { Trial: null }, "It gets better more than once in the time it takes to carry a crate. So they wait.");
        });
        s.Knowing(Has("waits", Watched("short:meal", 3, 190)), x => Require(x.Run(4).Times("carry") > 0, "Three times in 190 ticks is too rare to wait for."));
        // It's worth less by as much as it happens anyway in the same time. As long as they don't know how long it takes to show, that's the way
        // there and back and the work itself: 3 * 3 / (100 + 3) here, and 3 * 5 / (100 + 5) from next door.
        s.Knowing(Has("waits", Watched("short:meal", 3, 100)), x => Require(x.Run().Ann.Choice is { Reason: "trial" } c && c.Value == 3_200L * (5_000 - 873) / 10_000 - 21, $"The choice was {x.Ann.Choice}."));
        using var far = new Scene(directory, [At("room", ["hall"], ["shelf"]), At("hall", ["room", "barn"], []), At("barn", ["hall"], ["crates"])], [Eat, Carry], [Shelf, Crates]);
        far.Knowing(Has("waits", Watched("short:meal", 3, 100)), x => Require(x.Run().Ann is { Place: "hall", Choice: { Reason: "trial" } c } && c.Value == 3_199L * (5_000 - 1_428) / 10_000 - 22, $"The choice was {x.Ann.Choice}."),
            Saw(At("hall", ["room", "barn"], []), At("barn", ["hall"], ["crates:crate:1000"])));
        // Once they know how long it usually takes, it's that time. Another place is another story.
        using var t = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], food: 100);
        t.Run(40);
        foreach (var (usual, anyway) in new[] { (10, 2_727), (30, 6_923), (0, 297) })
            t.Knowing(b =>
            {
                Has("waits", Watched("short:meal", 3, 100))(b);
                Has("remedies", Helped("carry", "short:meal", 4, 0, usual: usual), Helped("carry", "short:meal", 4, 0, true, usual: 20))(b);
            }, x => Require(x.Run().Ann.Choice is { Reason: "remedy" } c && c.Value == 3_200L * (8_333 - anyway) / 10_000 - 21, $"With {usual} ticks as usual the choice was {x.Ann.Choice}."), food: 40);
    }

    // They remember how long it took from the last look before they did it, and wait twice as long the next time.
    private static void TheyKnowHowLongItTakes(string directory)
    {
        using (var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates]))
        {
            s.Until(x => x.Times("carry") == 1, "they must carry a crate");
            Require(s.About("short:meal")!.Trial is { SeenAt: 0, DoneAt: 3 }, $"They looked before they started, not {s.About("short:meal")!.Trial}.");
            s.Run(4).Give("shelf", 1);
            Require(Remedy(s.Run().Book, "carry", "short:meal") is { Better: 1, Ticks: 8 }, "It got better between the start and now.");
        }
        using var t = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry, Sweep], [Shelf, Crates], food: 100);
        t.Run(40);
        foreach (var (better, ticks, wait) in new[] { (3, 0, 2), (3, 3, 2), (3, 9, 6), (3, 15, 10), (3, 18, 12), (3, 90, 12), (2, 7, 6), (0, 0, 12) })
        {
            var known = Helped("carry", "short:meal", better, 1, usual: 40);
            known["ticks"] = ticks;
            t.Knowing(Has("remedies", Helped("carry", "short:meal", 5, 0, true, usual: 4), Helped("carry", "short:crate", 5, 0, usual: 4), Helped("sweep", "short:meal", 5, 0, usual: 4), known), x =>
            {
                long done = x.Until(y => y.Times("carry") == 1, "they must carry a crate").Tick;
                while (x.Tick < done + wait - 1) Require(Remedy(x.Run().Book, "carry", "short:meal") is { Same: 1 } && x.Times("carry") == 1, $"{ticks} ticks for {better} times: they must wait {wait} ticks.");
                Require(Remedy(x.Run().Book, "carry", "short:meal") is { Same: 2 } r && (r.Better, r.Ticks) == (better, ticks), $"{ticks} ticks for {better} times: after {wait} ticks it didn't help this time.");
            }, food: 40);
        }

        // What helped once out of 16 times is forgotten, and so is how long it took. Otherwise the usual time stays the same.
        foreach (var (better, same, now, not) in new[] { (1, 15, 0, 8), (3, 13, 1, 7), (10, 6, 5, 4), (9, 6, 9, 7) })
            t.Knowing(Has("remedies", Helped("carry", "short:meal", better, same, usual: 30)), x =>
            {
                x.Until(y => y.Book.Remedies[0].Same != same, "they must see that it didn't help");
                Require(x.Book.Remedies is [var r] && (r.Better, r.Same, r.Ticks) == (now, not, now * 30), $"It helped {better} times and {same} times it didn't, and now it didn't again: {x.Book.Remedies[0]}.");
            }, food: 40);

        // Something they did for another reason counts the same way.
        using (var u = new Scene(directory, Alone("shelf", "broom"), [Eat, Sweep], [Shelf, Broom], food: 100, rest: 0))
        {
            u.Run(40);
            Action<JsonObject> swept = b =>
            {
                Has("remedies", Helped("sweep", "short:meal", 2, 0, usual: 3))(b);
                Has("questions", Asks("meal", "room", "sweep", "broom", 5_000, 38, aside: true, at: 40))(b);
                b["questions"]![0]!["trial"]!["seenAt"] = 35;
            };
            u.Knowing(swept, x => Require(Remedy(x.Run(3).Book, "sweep", "short:meal") is { Same: 0 } && Remedy(x.Run().Book, "sweep", "short:meal") is { Better: 2, Same: 1, Ticks: 6 } && x.Book.Last == null,
                "It would have helped by now."), food: 40);
            u.Knowing(swept, x =>
            {
                x.Run().Give("shelf", 1);
                Require(Remedy(x.Run().Book, "sweep", "short:meal") is { Better: 3, Same: 0, Ticks: 13 }, "It took seven ticks from their last look.");
            }, food: 40);
        }

        // If the shelf is somewhere else, they go and look again when it should have helped.
        using (var v = new Scene(directory, [At("room", ["shop"], ["crates"]), At("shop", ["room"], ["shelf"])], [Eat, Carry], [Shelf, Crates], food: 100))
        {
            v.Run();
            foreach (bool known in new[] { true, false })
                v.Knowing(b =>
                {
                    Has("remedies", Helped("carry", "short:meal", known ? 2 : 0, known ? 0 : 2, true, usual: 1))(b);
                    Has("questions", Asks("meal", "shop", "carry", "crates", 8_000, 0))(b);
                    b["questions"]![0]!["trial"]!["elsewhere"] = true;
                }, x => Require(x.Until(y => y.Ann.Step != null, "they must go and look").Tick == (known ? 2 : 12) && x.Ann.Choice is { Reason: "check" }, $"They went to look at {x.Tick}."),
                    Saw(At("shop", ["room"], ["shelf:meal:0"])), 40);
        }

        // Before they did it they had looked before that, and not after their last look.
        const string bad = "Invalid saved trial.";
        JsonNode Trial(JsonObject mind) => mind["inquiry"]!["questions"]![0]!["trial"]!;
        using (var w = new Scene(directory, [At("room", ["shop"], ["crates"]), At("shop", ["room"], ["shelf"])], [Eat, Carry], [Shelf, Crates]))
        {
            w.Until(x => x.Times("carry") == 1, "they must carry a crate");
            var asked = w.About("short:meal", "shop")!;
            Require(asked.SeenAt < asked.Trial!.DoneAt - 1, "Setup: they must not have looked since.");
            w.Refused(bad, mind => Trial(mind)["seenAt"] = asked.SeenAt + 1);
        }
        using (var w = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates]))
        {
            w.Until(x => x.Times("carry") == 1, "they must carry a crate").Run(3);
            var asked = w.About("short:meal")!;
            Require(asked.SeenAt > asked.Trial!.DoneAt + 1, "Setup: they must have looked since.");
            w.Refused(bad, mind => Trial(mind)["seenAt"] = asked.Trial.DoneAt + 1);
        }
    }

    // An effect has exactly as long to show as the host said.
    private static void EffectsHaveTheirTime(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], rule: new(1, 8, 5));
        s.Until(x => x.Times("carry") == 1, "they must carry a crate");
        long done = s.About("short:meal")!.Trial!.DoneAt!.Value;
        s.Knowing(Has("remedies", Helped("eat", "short:crate", 1, 1)), x =>
        {
            while (x.Tick < done + 4) Require(x.Run().About("short:meal")!.Trial is { } t && t.DoneAt == done && x.Book.Remedies.Length == 1 && x.Times("carry") == 1, "Too early to say, and too early for another try.");
            x.Run();
            Require(Remedy(x.Book, "carry", "short:meal") is { Better: 0, Same: 1 } && x.Book.Last is { ActionId: "carry", Better: false, ExpectedBps: 5_000 } l && l.Tick == done + 5, "After five ticks it didn't help.");
            Require(x.Book.Waits.Length == 0, "While they wait for an effect it isn't by itself.");
        });
        s.Run(2).Give("shelf", 1);
        s.Run();
        Require(Remedy(s.Book, "carry", "short:meal") is { Better: 1, Same: 0 } && s.Book.Last is { Better: true } && s.About("short:meal") == null, "It helped as soon as they saw it.");
    }

    // They compare with what they saw last.
    private static void MoreThanLastTime(string directory)
    {
        using var s = new Scene(directory, Alone("shelf"), [Eat with { Units = 5 }], [("shelf", "meal", 3)]);
        s.Until(x => x.About("short:meal") != null, "they must ask about the shelf");
        Require(s.About("short:meal") is { Needed: 5, Seen: 3 }, "They need five and saw three.");
        s.Leave("shelf", 1);
        s.Run();
        Require(s.About("short:meal") is { Seen: 1 } && s.Book.Waits.Sum(w => w.Better) == 0, "Less isn't better.");
        s.Leave("shelf", 2);
        s.Run();
        Require(s.Book.Waits.Single().Better == 1, "More than last time is better, even if it was more before.");
        s.Knowing(b => b["questions"]![0]!["needed"] = 9, x => Require(x.Run().About("short:meal") is { Needed: 5 }, "How much they need is what they need now."));
    }

    // After 16 cases of what helps, or 64 of what goes with failure, both sides are halved. A finding is about one action, one condition, and here or elsewhere.
    private static void CountingIsExact(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates]);
        s.Run();
        s.Knowing(Has("remedies", Helped("carry", "short:meal", 7, 5, true, usual: 1), Helped("carry", "short:meal", 9, 7, usual: 1), Helped("eat", "short:crate", 1, 1)), x =>
        {
            x.Until(y => y.About("short:meal")?.Trial?.DoneAt != null, "they must carry a crate").Give("shelf", 1);
            x.Run();
            Require(x.Book.Remedies is [{ Better: 7, Same: 5, Ticks: 7, Elsewhere: true }, { ActionId: "eat", Better: 1, Same: 1 }, { ActionId: "carry", Better: 5, Same: 3, Elsewhere: null } r] &&
                r.Ticks == 4 + x.Tick, $"The newest goes to the end: {string.Join("; ", x.Book.Remedies.AsEnumerable())}.");
        });

        // Two by two: it was cold or not, and it worked or not.
        foreach (var (cold, works, start, expected) in new[] {
            (true, false, (3, 2, 1, 4), (4, 2, 1, 4)), (true, true, (3, 2, 1, 4), (3, 3, 1, 4)), (false, false, (3, 2, 1, 4), (3, 2, 2, 4)), (false, true, (3, 2, 1, 4), (3, 2, 1, 5)),
            (true, true, (17, 15, 15, 17), (8, 8, 7, 8)) })
        {
            using var inn = new Scene(directory, [At("room", [], ["shelf"], cold ? ["cold"] : [])], [Eat, Sweep], [("shelf", "meal", 9)], host: true) { Works = _ => works };
            inn.Knowing(Has("failures", Failed("eat", "tag:cold", start.Item1, start.Item2, start.Item3, start.Item4), Failed("sweep", "tag:cold", 1, 1, 1, 1)), x =>
            {
                x.Until(y => y.Events.Any(e => e.Step?.ActionId == "eat" && e.Kind is "completed" or "declined"), "they must eat");
                var f = x.Book.Failures.Single(f => f.ActionId == "eat" && f.Condition == "tag:cold");
                Require((f.FailedWith, f.WorkedWith, f.FailedWithout, f.WorkedWithout) == expected && f.Tick == x.Tick, $"{(cold ? "Cold" : "Warm")}, {(works ? "worked" : "failed")}: expected {expected}, got {f}.");
                Require(x.Book.Failures.Any(o => o is { ActionId: "sweep", FailedWith: 1, WorkedWith: 1, FailedWithout: 1, WorkedWithout: 1 }), "Another action isn't concerned.");
            });
        }
    }

    private static void TheLeastProvenGoesFirst(string directory)
    {
        using var s = new Scene(directory, Alone("shelf"), [Eat, Carry, Sweep], [Shelf], food: 90);
        s.Knowing(b =>
        {
            Has("failures", Failed("eat", "tag:a", 2, 1, 1, 1), Failed("eat", "tag:b", 1, 0, 1, 0), Failed("eat", "tag:c", 1, 1, 0, 0), Failed("eat", "tag:d", 1, 1, 1, 0))(b);
            Has("remedies", Helped("carry", "short:meal", 3, 2), Helped("sweep", "short:meal", 0, 9), Helped("carry", "tag:a", 1, 1), Helped("sweep", "tag:a", 2, 0))(b);
            Has("waits", Watched("short:meal", 0, 9), Watched("tag:a", 5, 3), Watched("tag:b", 0, 3), Watched("tag:c", 0, 4))(b);
        }, x =>
        {
            Require(x.Game.SetInquiry(new(2, 3, 12)), "Setup: a lower limit must apply.");
            Require(string.Join(" ", x.Book.Failures.Select(f => f.Condition)) == "tag:a tag:c tag:d", "Of two with the same evidence the older one goes.");
            Require(string.Join(" ", x.Book.Remedies.Select(r => r.ActionId + r.Condition[^1])) == "carryl carrya sweepa", "What never helped goes first, however often they tried it.");
            Require(string.Join(" ", x.Book.Waits.Select(w => w.Condition[^1])) == "l b c", "The same for how long they watched.");
            Require(x.Game.SetInquiry(new(3, 1, 12)) && x.Book is { Failures: [{ Condition: "tag:a" }], Remedies: [{ ActionId: "carry", Better: 3 }], Waits: [{ Condition: "short:meal" }] }, "What they know best stays.");
        });
    }

    // Looking at a new place is one more thing that can help or not.
    private static void NewPlacesCount(string directory)
    {
        foreach (var (stock, needed, helps) in new[] { (3, 3, true), (2, 3, false), (0, 1, false) })
        {
            using var s = new Scene(directory, [At("room", ["shop"], ["shelf"]), At("shop", ["room"], ["counter"])], [Eat with { Units = needed }], [Shelf, ("counter", "meal", stock)]);
            s.Until(x => x.Ann.Place == "shop", "they must look around");
            var found = s.Book.Remedies.SingleOrDefault();
            Require(found is { ActionId: null, Condition: "short:meal" } && (found.Better, found.Same) == (helps ? (1, 0) : (0, 1)), $"They need {needed} and saw {stock}: {found}.");
            if (helps) continue;
            s.Until(x => x.Ann.Place == "room", "they must go back").Run(3);
            Require(s.Book.Remedies.Single(r => r.ActionId == null) == found, "A place they know isn't new.");
        }
        using var t = new Scene(directory, [At("room", ["yard"], ["shelf", "crates"]), At("yard", ["room"], [])], [Eat, Carry], [Shelf, Crates]);
        t.Knowing(Has("remedies", Helped("carry", "short:meal", 0, 3)), x => Require(x.Run().Events[0].Step is { Purpose: "explore", Destination: "yard" }, "Somewhere new is more likely to help than what never did."));
        t.Knowing(Has("remedies", Helped("carry", "short:meal", 0, 3), Helped(null, "short:meal", 0, 8)), x =>
            Require(x.Run().Events[0].Step is { ActionId: "carry" }, "Looking around let them down even more often."));
    }

    // The shelf is empty. They have some nuts, but not many, and there's a yard they've never seen. Even odds of a meal are worth more than the nuts.
    private static void SomewhereNewIsBetter(string directory)
    {
        ActionRule nuts = new("nibble", 1, "nut", 1, 3, [new("food", 10)]), slow = new("roast", 1, "nut", 1, 10, [new("food", 10)]);
        foreach (var (what, meals, action, job, storm, goes) in new[]
        {
            ("nuts", 0, nuts, 0, false, true), ("no shortage", 5, nuts, 0, false, false),
            // The nuts take too long, because they have to work soon. Up to then there's enough time for the yard.
            ("nuts later", 0, slow, 8, false, true), ("no time", 0, slow, 1, false, false),
            // They'd rather wait for something better that has no time now.
            ("as good later", 0, slow with { Cost = 65, Effects = [new("food", 16)] }, 8, false, false), ("almost as good later", 0, slow with { Cost = 66, Effects = [new("food", 16)] }, 8, false, true),
            // Whatever is worth more comes first, also if it's a job.
            ("a small job", 0, nuts, -1, false, true), ("a big job", 0, nuts, -100, false, false),
            // 60² - 44² - 65 for the nuts, half of 60² - 20² and a way of 1 for the yard. If both are worth the same, they take what's certain.
            ("nuts as good", 0, nuts with { Cost = 65, Effects = [new("food", 16)] }, 0, false, false), ("nuts almost as good", 0, nuts with { Cost = 66, Effects = [new("food", 16)] }, 0, false, true),
            // In a storm they'd rather stay under a roof.
            ("a storm", 0, slow, 8, true, false),
        })
            foreach (int helped in new[] { 0, 2 })
            {
                using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "bowl", "crates", "broom"]) with { Sheltered = storm ? true : null }, At("yard", ["room"], [])],
                    [Eat, action, Carry, Sweep], [("shelf", "meal", meals), ("bowl", "nut", 5), Crates, Broom]);
                if (job > 0) s.Job("sweep", "broom", job, job + 3);
                if (job < 0) s.Game.SetCommitment(new("ann", "job", "boss", 1, "sweep", 0, 400, -job, TargetId: "broom"));
                if (storm) s.Game.ReportHazard(new("storm", "global", 100, "storm", 0, 500, 1, "sky"));
                // Carrying crates is worth more than the nuts, too, but not as much as looking around.
                s.Knowing(Has("remedies", Helped("carry", "short:meal", helped, helped == 0 ? 6 : 3), Helped("sweep", "short:meal", 0, 6), Helped(action.ActionId, "short:meal", 0, 6)), x =>
                {
                    var step = x.Run().Events[0].Step;
                    string did = step == null ? "nothing" : step.ActionId ?? step.Purpose;
                    string instead = what == "a big job" ? "sweep" : what == "nuts as good" ? "nibble" : what is "no time" or "as good later" ? "nothing" : meals > 0 ? "eat" : helped == 2 ? "carry" : action == slow ? "nothing" : "nibble";
                    if (what is "a storm" && helped == 0) instead = did == "nothing" ? did : "";
                    Require(goes ? step is { Purpose: "explore", Destination: "yard" } : did == instead, $"{what}, carrying helped {helped} times: they did {did}.");
                    // At the yard they choose anew. What they'd have done otherwise doesn't count as chosen before.
                    Require(!goes || x.Book.Questions.All(q => q.Trial is null or { ChosenAt: 1 }), "They look around instead of trying something.");
                    if (what == "nuts") Require(x.Until(y => y.Times("carry") + y.Times("nibble") > 0, "they must do something").Times("carry") == (helped > 0 ? 1 : 0), "There's nothing in the yard. So they do the next best thing.");
                });
            }
    }

    // They have a nut, but that hardly helps. Looking around in the yard is worth 1599. What else is there to look for?
    private static void WhatTheyLookFor(string directory)
    {
        // They know that nuts don't fill the shelf.
        static PendingStep? First(Scene s, params Site[] seen)
        {
            PendingStep? first = null;
            s.Knowing(Has("remedies", Helped("nibble", "short:meal", 0, 6)), x => first = x.Run().Events[0].Step, Saw(seen));
            return first;
        }
        static string? For(Scene s) => First(s) is { Purpose: "explore" } step ? step.Attribution!.Causes.LastOrDefault(c => c.Kind is "need" or "goal")?.ReferenceId : null;
        Site[] places = [At("room", ["yard"], ["shelf", "bowl"]), At("yard", ["room"], ["broom", "mattress"])];
        ActionRule nibble = new("nibble", 1, "nut", 1, 3, [new("food", 1)]), snack = new("snack", 1, "fruit", 1, 3, [new("food", 1)]);
        (string, string, int) bowl = ("bowl", "nut", 5);
        ActionRule sleep = new("sleep", 1, "bed", 1, 3, [new("rest", 40)]);
        // They don't know where they could sleep either. That's worth 40² - 1 or 41² - 1.
        foreach (int rest in new[] { 60, 59 })
        {
            using var s = new Scene(directory, places, [Eat, nibble, sleep], [Shelf, bowl, ("mattress", "bed", 5)], rest: rest);
            Require(For(s) == (rest == 59 ? "rest" : "food"), $"With {rest} rest they look for what they need more.");
        }
        // They have to sweep, but don't know where.
        foreach (int importance in new[] { 5, 50 })
        {
            using var s = new Scene(directory, places, [Eat, nibble, Sweep], [Shelf, bowl, Broom]);
            s.Game.SetCommitment(new("ann", "job", "boss", 1, "sweep", 0, 400, importance, TargetId: "broom"));
            Require(For(s) == (importance == 50 ? "job" : "food"), $"With a job of importance {importance} they look for what is worth more.");
        }
        // Someone has told them where. Whatever feeds them there is a better chance than looking around, but not the broom.
        foreach (string told in new[] { "nothing", "fruit", "the broom", "an important broom" })
        {
            using var s = new Scene(directory, [At("room", ["yard", "attic"], ["shelf", "bowl"]), At("attic", ["room"], []), At("yard", ["room"], ["broom", "tree"])], [Eat, Sweep with { Effects = [new("food", -1)] }, nibble, snack], [Shelf, bowl, Broom, ("tree", "fruit", 5)]);
            if (told != "nothing")
            {
                bool fruit = told == "fruit";
                s.Game.SetCommitment(new("ann", "job", "boss", 1, fruit ? "snack" : "sweep", 0, 400, told == "an important broom" ? 50 : 10, TargetId: fruit ? "tree" : "broom"));
                Require(s.Game.ReportDirection(new("ann", "job", 1, 1, 0, 400, "yard", fruit ? "tree" : "broom", "boss", "observed")), "Setup: they must be told.");
            }
            var step = First(s);
            Require(step is { Destination: var place } && place == (told is "fruit" or "an important broom" ? "yard" : "attic"), $"They know of {told} and go to {step?.Destination}.");
        }
        // The roof leaks. Some rain doesn't keep them from looking for food, but in a storm they go where it's dry.
        foreach (int rain in new[] { 0, 1, 50 })
            foreach (bool nuts in new[] { true, false })
            {
                using var s = new Scene(directory, [At("room", ["hut", "yard"], ["shelf", "bowl"]), At("hut", ["room"], []) with { Sheltered = true }, At("yard", ["room"], [])], [Eat, nibble], [Shelf, ("bowl", "nut", nuts ? 5 : 0)]);
                if (rain > 0) s.Game.ReportHazard(new("rain", "site", rain, "rain", 0, 500, 1, "sky", ["room"]));
                Require(First(s, At("hut", ["room"], []) with { Sheltered = true })?.Destination == (rain == 50 ? "hut" : "yard"), $"Rain: {rain}, nuts: {nuts}.");
            }
        // A nap is worth more to them the more tired they are.
        foreach (int rest in new[] { 74, 20 })
        {
            using var s = new Scene(directory, places, [Eat, nibble], [Shelf, bowl], rest: rest);
            s.Game.DefineSustainedActivity(new("nap", 1, "room", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
            string? found = For(s);
            Require(found == (rest == 74 ? "food" : null), $"With {rest} rest they look for {found}.");
            // The same if there's something to try right here.
            using var t = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], rest: rest);
            t.Game.DefineSustainedActivity(new("nap", 1, "room", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
            t.Run();
            Require(t.About("short:meal")!.Trial?.ActionId == (rest == 74 ? "carry" : null), $"With {rest} rest they try {t.About("short:meal")!.Trial}.");
        }
    }

    private static void ForgottenPlacesAreClosed(string directory)
    {
        // They were busy for so long that they've forgotten how it was here. But they never left.
        foreach (int duration in new[] { 5, 20 })
        {
            using var r = new Scene(directory, [At("room", ["shop"], ["crates"]), At("shop", ["room"], ["shelf"])], [Eat, Carry with { Duration = duration }], [Shelf, Crates], retention: 10);
            r.Until(x => x.Times("carry") == 1, "they must carry a crate");
            Require(r.Book.Remedies.All(f => f.ActionId != null), $"Whoever stays doesn't come to a new place, not even after {duration} ticks.");
        }
        // They were somewhere else for so long that they have to look anew.
        for (int duration = 1; duration <= 12; duration++)
        {
            using var r = new Scene(directory, [At("room", ["shop"], []), At("shop", ["room"], ["shelf", "broom"])], [Eat, Sweep with { Duration = duration }], [Shelf, ("broom", "dirt", 1)], retention: 10, rule: new(1, 32, 1));
            r.Until(x => x.Times("sweep") == 1, "they must sweep").Until(x => x.Ann.Place == "room", "they must go home");
            var looked = r.Book.Remedies.SingleOrDefault(f => f.ActionId == null && f.Condition == "short:meal");
            Require(r.Tick >= 10 ? looked is { Better: 0, Same: 1 } : looked == null, $"They've been away for {r.Tick} ticks, and remember a place for 10: {looked}.");
        }
        using var s = new Scene(directory, [At("room", ["shop"], []), At("shop", ["room"], ["shelf"])], [Eat], [Shelf], retention: 10);
        s.Until(x => x.About("short:meal", "shop") != null, "they must ask about the shelf");
        int forgotten = 0;
        for (int i = 0; i < 40; i++)
        {
            s.Run();
            if (s.Ann.Sightings.Any(p => p.SiteId == "shop")) continue;
            Require(s.Book.Questions.Length == 0, "Nobody can compare with what they forgot.");
            forgotten++;
            s.Knowing(Has("waits", Watched("tag:x", 0, 1)), x => x.Run());
        }
        Require(forgotten > 0, "Setup: they must forget the shop.");
        // What they lack themselves has nothing to do with a place.
        using var lacks = new Scene(directory, [At("room", ["shop"], []), At("shop", ["room"], ["shelf"])], [Eat], [Shelf], retention: 10);
        lacks.Until(x => x.About("short:meal", "shop") != null, "they must ask about the shelf");
        lacks.Knowing(book => book["questions"]!.AsArray().Add(new JsonObject { ["condition"] = "without:pass", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 0, ["since"] = 0 }), x =>
        {
            x.Until(y => y.Ann.Sightings.All(p => p.SiteId != "shop"), "they must forget the shop");
            Require(x.Book.Questions is [{ Condition: "without:pass" }], "They still wonder about what they lack themselves.");
        });
    }

    // The room is cold, and eating rarely works in the cold.
    private static readonly JsonObject ColdIsBad = Failed("eat", "tag:cold", 8, 0, 0, 8);
    private static void WhatIsInTheWay(string directory)
    {
        using var s = new Scene(directory, [At("room", [], ["shelf", "crates"], "cold")], [Eat, Carry], [("shelf", "meal", 5), Crates], host: true) { Works = what => what != "eat" };
        s.Knowing(Has("failures", ColdIsBad), x =>
        {
            x.Run();
            Require(x.About("tag:cold") is { Seen: 0, Needed: 1, Trial.ActionId: "carry" } && x.Ann.Choice is { Reason: "trial", GoalId: "tag:cold" }, "They must do something about the cold.");
            x.Until(y => y.Times("carry") == 1, "they must carry a crate");
            Require(x.Run(2).About("tag:cold")!.Trial is { DoneAt: not null } && x.Book.Remedies.Length == 0, "It's still cold.");
            x.Mark("room", "cold", false);
            Require(x.Run().About("tag:cold") == null && Remedy(x.Book, "carry", "tag:cold") is { Better: 1, Same: 0 }, "It isn't cold any more, and they carried a crate before.");
        });
        // Eating in the cold is no remedy against the cold.
        using var t = new Scene(directory, [At("room", [], ["shelf"], "cold")], [Eat], [("shelf", "meal", 5)]);
        t.Knowing(Has("failures", ColdIsBad), x => Require(x.Run() is { Ann.Choice: null or { Reason: "need" }, Ann.Step.ActionId: "eat" } && x.About("tag:cold") is { Trial: null }, $"They can only try to eat, not {x.Ann.Choice}."));
        // What counts is how it is there, not here.
        Site shop = At("shop", ["room"], ["shelf:meal:5"], "cold"), hall = At("hall", ["room", "inn"], []), inn = At("inn", ["hall"], ["table:meal:5"]);
        using var u = new Scene(directory, [At("room", ["shop", "hall"], []), At("shop", ["room"], ["shelf"], "cold"), hall, At("inn", ["hall"], ["table"])], [Eat], [("shelf", "meal", 5), ("table", "meal", 5)]);
        u.Knowing(Has("failures", ColdIsBad), x => Require(x.Run().Events[0].Step is { Destination: "hall", TargetId: "table" }, "The inn is further away, but the shop is cold."), Saw(shop, hall, inn));
        // An action that rarely works here isn't much of a remedy.
        using var v = new Scene(directory, [At("room", [], ["shelf", "crates", "broom"], "cold")], [Eat, Carry, Sweep], [Shelf, Crates, Broom]);
        v.Knowing(b => { Has("failures", Failed("carry", "tag:cold", 8, 0, 0, 8))(b); Has("remedies", Helped("carry", "short:meal", 2, 1))(b); },
            x => Require(x.Run().Ann.Step is { ActionId: "sweep" }, "Carrying helps more often, but not in the cold."));
    }

    // In a storm they can't go to the shop. That's no reason to wonder about its warmth, or about a cold that isn't there.
    private static void NothingInTheWay(string directory)
    {
        foreach (bool storm in new[] { true, false })
        {
            using var s = new Scene(directory, [At("room", ["shop"], ["crates"]), At("shop", ["room"], ["shelf"], "warm")], [Eat, Carry], [("shelf", "meal", 5), Crates]);
            if (storm) s.Game.ReportHazard(new("storm", "site", 100, "storm", 0, 500, 1, "sky", ["shop"], true));
            s.Knowing(Has("failures", ColdIsBad, Failed("eat", "tag:warm", 0, 8, 8, 0)), x =>
            {
                x.Run(5);
                Require(x.Times("eat") > 0 == !storm && x.Times("carry") == 0 && x.Book.Questions.Length == 0, "Nothing there is in the way of eating.");
            }, Saw(At("shop", ["room"], ["shelf:meal:5"], "warm")));
        }
        // It's cold there, too. But they only do something about that if they could go there afterwards.
        foreach (bool storm in new[] { true, false })
        {
            using var s = new Scene(directory, [At("room", ["shop"], ["crates"]), At("shop", ["room"], ["shelf"], "cold")], [Eat, Carry], [("shelf", "meal", 5), Crates]);
            if (storm) s.Game.ReportHazard(new("storm", "site", 100, "storm", 0, 500, 1, "sky", ["shop"], true));
            s.Knowing(Has("failures", ColdIsBad), x =>
            {
                x.Run(5);
                Require(x.Times("eat") == 0 && x.Times("carry") > 0 == !storm && x.Book.Questions.Any(q => q.Condition == "tag:cold") == !storm, storm ? "They can't go there anyway." : "Setup: without a storm the cold must bother them.");
            }, Saw(At("shop", ["room"], ["shelf:meal:5"], "cold")));
        }
        // Whatever could help is out there.
        foreach (bool storm in new[] { true, false })
        {
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf"]), At("yard", ["room"], ["crates"])], [Eat, Carry], [Shelf, Crates]);
            if (storm) s.Game.ReportHazard(new("storm", "site", 100, "storm", 0, 500, 1, "sky", ["yard"], true));
            s.Knowing(Has("remedies", Helped("carry", "short:meal", 1, 1)), x =>
            {
                bool went = false;
                for (int i = 0; i < 6; i++) went |= x.Run().Ann is { } a && (a.Place == "yard" || a.Step?.Destination == "yard");
                Require(went == !storm, storm ? "They must stay out of the storm." : "Setup: without a storm they must go.");
            }, Saw(At("yard", ["room"], ["crates:crate:1000"])));
        }
    }

    // They only wonder about what is worth more than what they can do anyway.
    private static void OnlyWhatIsWorthMore(string directory)
    {
        ActionRule nibble = new("nibble", 1, "nut", 1, 3, [new("food", 60)]), snack = new("snack", 1, "fruit", 1, 3, [new("food", 10)]);
        using (var s = new Scene(directory, Alone("shelf", "bowl", "crates"), [Eat, nibble, Carry], [Shelf, ("bowl", "nut", 5), Crates]))
            Require(s.Run() is { Ann.Step.ActionId: "nibble", Book.Questions: [] }, "Nuts are better than meals, so the shelf doesn't matter.");
        // The best thing has to wait for the job. That's still worth more than some fruit.
        using (var s = new Scene(directory, Alone("shelf", "tree", "crates", "broom"), [Eat with { Duration = 10 }, snack, Carry, Sweep], [("shelf", "meal", 5), ("tree", "fruit", 0), Crates, Broom]))
        {
            s.Job("sweep", "broom", 6, 10);
            Require(s.Run(4) is { Book.Questions: [] } && s.Times("carry") == 0, "They wait for the job, and then they eat.");
        }
        // Two things to do with the same meals: the better one counts. Whatever the order of their names is.
        using (var s = new Scene(directory, Alone("shelf", "crates"), [Eat, snack with { ActionId = "a-taste", ResourceId = "meal" }, snack with { ActionId = "z-taste", ResourceId = "meal" }, Carry], [Shelf, Crates]))
            Require(s.Run().Ann.Choice is { Reason: "trial", Value: 3_200 / 2 - 21 }, $"It must be worth half of a meal, less the effort, not {s.Ann.Choice}.");
        // No strength for it.
        using (var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], rest: 0))
            Require(s.Run(3) is { Ann.Choice: null, Ann.Step: null } && s.About("short:meal") is { Trial: null }, "They can't carry anything now.");
        // Taking a bite doesn't fill the shelf.
        using (var s = new Scene(directory, Alone("shelf"), [Eat with { Units = 2 }, Sweep with { ActionId = "taste", ResourceId = "meal" }], [("shelf", "meal", 1)]))
            Require(s.Run(5).Times("taste") == 0 && s.About("short:meal") is { Needed: 2, Seen: 1, Trial: null }, "Taking from the shelf can't fill it.");
    }

    // With the same odds, everyone starts with something else.
    private static void NotEveryoneStartsTheSame(string directory)
    {
        ActionRule[] work = [.. Enumerable.Range(0, 5).Select(i => Carry with { ActionId = $"work{i}", ResourceId = $"stuff{i}" })];
        using var s = new Scene(directory, Alone(["shelf", .. work.Select(w => w.ActionId + "-place")]), [Eat, .. work], [Shelf, .. work.Select(w => (w.ActionId + "-place", w.ResourceId, 1_000))], people: 20);
        s.Tick = 1;
        s.Game.AdvanceAutonomy(new(1, 512, 1));
        var first = Enumerable.Range(0, 20).Select(i => s.Game.ReadAutonomy(new($"p{i}")).Actor!.Step!.ActionId!).ToList();
        Require(first.Distinct().Count() >= 4 && first.All(a => a.StartsWith("work", StringComparison.Ordinal)), $"They all start with {string.Join(" ", first.Distinct())}.");
    }

    // At zero, a remedy that has helped before can't wait for the job. A guess can.
    private static void GuessesWaitForTheJob(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates", "broom"), [Eat, Carry with { Duration = 6 }, Sweep], [Shelf, Crates, Broom], food: 0);
        s.Job("sweep", "broom", 4, 7);
        s.Knowing(Has("remedies", Helped("carry", "short:meal", 0, 0 + 1)), x => Require(x.Run(3).Ann.Step == null, "A guess would make them late."));
        s.Knowing(Has("remedies", Helped("carry", "short:meal", 4, 1)), x => Require(x.Run().Ann.Step is { ActionId: "carry" }, "They need food now, and they know what helps."));

        // The same for going to see whether it helped.
        using var t = new Scene(directory, [At("room", ["hall"], ["crates", "broom"]), At("hall", ["room", "shop"], []), At("shop", ["hall"], ["shelf"])], [Eat, Carry, Sweep], [Shelf, Crates, Broom], food: 90);
        t.Job("sweep", "broom", 5, 8);
        t.Run(2);
        var places = Saw(At("hall", ["room", "shop"], []), At("shop", ["hall"], ["shelf:meal:0"]));
        t.Knowing(Has("questions", Asks("meal", "shop", "carry", "crates", 5_000, 1)), x => Require(x.Run(2).Ann is { Place: "room", Step: null }, "They would be late for the job."), places, 0);
        t.Knowing(Has("questions", Asks("meal", "shop", "carry", "crates", 8_000, 1)), x =>
            Require(x.Run().Ann is { Step.Destination: "hall", Choice.Reason: "check" }, "It probably helped, so they go and see."), places, 0);
        // A meal is worth 3200, two steps away 2 less. Half of that, and the way.
        using var u = new Scene(directory, [At("room", ["hall"], ["crates"]), At("hall", ["room", "shop"], []), At("shop", ["hall"], ["shelf"])], [Eat, Carry], [Shelf, Crates], food: 90);
        u.Run(2);
        u.Knowing(Has("questions", Asks("meal", "shop", "carry", "crates", 5_000, 1)), x =>
            Require(x.Run().Ann.Choice is { Reason: "check", Value: (3_200 - 2) / 2 - 2 }, "Going there costs something."), places, 40);
    }

    // They think of up to three steps, not of a fourth.
    private static void ThreeSteps(string directory)
    {
        ActionRule Step(string action, string resource) => new(action, 1, resource, 1, 1, [new("rest", -7)]);
        using var s = new Scene(directory, Alone("shelf", "crates", "field", "earth"), [Eat, Step("carry", "crate"), Step("harvest", "corn"), Step("plough", "dirt")],
            [Shelf, ("crates", "crate", 0), ("field", "corn", 0), ("earth", "dirt", 0)]);
        // They know what doesn't help with what.
        s.Knowing(Has("remedies", Helped("harvest", "short:meal", 0, 16), Helped("plough", "short:meal", 0, 16), Helped("plough", "short:crate", 0, 16)), x =>
            Require(string.Join(" ", x.Run().Book.Questions.Select(q => q.Condition)) == "short:meal short:crate short:corn", $"They must wonder about three things, not about {string.Join(" ", x.Book.Questions.Select(q => q.Condition))}."));
    }

    // Ten empty shelves, and what belongs there is worth the same everywhere. They wonder about the first eight by name, however the shelves stand.
    private static void TheFirstOfEquals(string directory)
    {
        var meals = Enumerable.Range(0, 10).Select(i => new ActionRule($"eat{i}", 1, $"meal{i}", 1, 3, [new("food", 40)])).ToArray();
        foreach (bool back in new[] { false, true })
        {
            string[] shelves = [.. Enumerable.Range(0, 10).Select(i => $"shelf{(back ? 9 - i : i)}")];
            using var s = new Scene(directory, Alone([.. shelves, "crates"]), [.. meals, Carry], [.. meals.Select((m, i) => ($"shelf{i}", m.ResourceId, 0)), Crates]);
            string about = string.Concat(s.Run().Book.Questions.Select(q => q.Condition[^1]).Order());
            Require(about == "01234567", $"They must wonder about the first eight, not {about}.");
        }
    }

    // Ten empty shelves. They remember eight questions: first what they did something about, then what is worth most.
    private static void EightQuestions(string directory)
    {
        var meals = Enumerable.Range(0, 10).Select(i => new ActionRule($"eat{i}", 1, $"meal{i}", 1, 3, [new("food", 10 + i)])).ToArray();
        (string, string, int)[] shelves = [.. meals.Select((m, i) => ($"shelf{i}", m.ResourceId, 0))];
        using var s = new Scene(directory, Alone([.. shelves.Select(x => x.Item1), "crates"]), [.. meals, Carry], [.. shelves, Crates]);
        s.Knowing(Has("questions", [Asks("meal0", "room", "carry", "crates", 5_000, 0), .. Enumerable.Range(1, 7).Select(i => Asks($"meal{i}", "room"))]), x =>
            Require(Shelves(x.Run()) == "03456789" && x.About("short:meal0")!.Trial is { ActionId: "carry", DoneAt: 0 }, $"What they did something about stays: {Shelves(x)}."),
            Saw(At("room", [], [.. shelves.Select(x => $"{x.Item1}:{x.Item2}:0"), "crates:crate:1000"])));
        s.Run();
        string Shelves(Scene x) => string.Join("", x.Book.Questions.Select(q => q.Condition[^1]).Order());
        Require(Shelves(s) == "23456789" && s.Ann.Choice is { Reason: "trial", GoalId: "short:meal9" }, $"They must wonder about the best eight, not {Shelves(s)}.");
    }

    private static void OldQuestionsStay(string directory)
    {
        ActionRule snack = new("snack", 1, "fruit", 1, 3, [new("food", 10)]), nibble = new("nibble", 1, "nut", 1, 3, [new("food", 20)]);
        using var s = new Scene(directory, Alone("shelf", "tree", "bowl", "crates"), [Eat, snack, nibble, Carry], [Shelf, ("tree", "fruit", 0), ("bowl", "nut", 5), Crates]);
        s.Knowing(Has("questions", Asks("fruit", "room", "carry", "crates")), x =>
            Require(x.Run().Book.Questions is [{ Condition: "short:meal" }, { Condition: "short:fruit", Trial: null }], "They still want to know about the fruit, but they do nothing about it now."),
            Saw(At("room", [], ["shelf:meal:0", "tree:fruit:0", "bowl:nut:5", "crates:crate:1000"])));
        Require(s.Run().Book.Questions is [{ Condition: "short:meal" }], "With nuts there, only meals are worth a thought.");
        Require(s.Ann.Choice?.Reason is not "trial", "Nuts are worth more than a guess about meals.");
        // Meals could help to get fruit, and fruit to get meals. That makes neither worth more.
        using var t = new Scene(directory, Alone("shelf", "tree", "crates"), [Eat, snack, Carry], [Shelf, ("tree", "fruit", 0), Crates]);
        Require(t.Run().Ann.Choice is { Reason: "trial", GoalId: "short:meal", Value: 3_200 / 2 - 21 }, "It's worth half of a meal, less the effort.");
    }

    // What they do for another reason counts too, but only if it worked, and not if it took from what they wonder about.
    private static void ByTheWay(string directory)
    {
        foreach (bool works in new[] { true, false })
        {
            using var s = new Scene(directory, Alone("shelf", "crates", "boxes"), [Eat, Carry], [Shelf, Crates, ("boxes", "crate", 50)], host: true) { Works = _ => works };
            s.Job("carry", "boxes", 0, 5);
            s.Until(x => x.Events.Any(e => e.Step is { ActionId: "carry", TargetId: "boxes" } && e.Kind is "completed" or "declined"), "they must do their job");
            // Then it's time for a try of their own. What they thought of before the job doesn't count as chosen.
            Require(s.About("short:meal") is { Trial: { TargetId: "crates", DoneAt: null, ChosenAt: 3 } }, "They go on with their own try.");

            using var only = new Scene(directory, Alone("shelf", "boxes"), [Eat, Carry], [Shelf, ("boxes", "crate", 50)], host: true) { Works = _ => works };
            only.Job("carry", "boxes", 0, 5);
            only.Until(x => x.Events.Any(e => e.Step?.ActionId == "carry" && e.Kind is "completed" or "declined"), "they must do their job");
            Require(only.About("short:meal") is { } asked && (works ? asked.Trial is { TargetId: "boxes", SeenAt: 0, DoneAt: 3, Aside: true, ExpectedBps: 5_000 } : asked.Trial == null), "The job counts too, if it worked.");
        }
        using (var s = new Scene(directory, Alone("shelf"), [Eat with { Units = 2 }, Sweep with { ActionId = "taste", ResourceId = "meal" }], [("shelf", "meal", 1)], host: true))
        {
            s.Job("taste", "shelf", 0, 5);
            Require(s.Until(x => x.Times("taste") == 1, "they must do their job").About("short:meal") is { Trial: null }, "Taking from the shelf is no try.");
        }
        using (var s = new Scene(directory, Alone("shelf", "crates", "broom"), [Eat, Carry, Sweep], [Shelf, Crates, Broom]))
        {
            Action<JsonObject> swept = Has("questions", Asks("meal", "room", "sweep", "broom", 5_000, 0, aside: true));
            var seen = Saw(At("room", [], ["shelf:meal:0", "crates:crate:1000", "broom:dirt:1000"]));
            s.Knowing(swept, x => Require(x.Run().Ann.Choice is { Reason: "trial" } && x.About("short:meal")!.Trial is { DoneAt: null, Aside: null }, "They don't have to wait for that."), seen);
            s.Knowing(swept, x =>
            {
                x.Give("shelf", 1);
                Require(x.Run().Book is { Remedies: [{ ActionId: "sweep", Better: 1 }], Last: null }, "It may have helped, but it was no try of theirs.");
            }, seen);
        }
    }

    // A job they do all the time isn't what brings the meals. Every time it didn't help counts as well as every time it did.
    private static void JobsDontBringMeals(string directory)
    {
        var work = Carry with { Effects = [new("rest", 1)], Cost = 1_000 };
        foreach (int every in new[] { 5, 10, 25 })
        {
            // There's never enough for a meal, so they keep wondering. The job costs them too much to try it for that.
            using var s = new Scene(directory, Alone("shelf", "boxes"), [Eat with { Units = 2 }, work], [Shelf, ("boxes", "crate", 1_000)], rest: 100);
            s.Game.SetCommitment(new("ann", "job", "boss", 1, "carry", 0, 4, 100, TargetId: "boxes", Period: every));
            for (int i = 0; i < 20; i++)
            {
                s.Run(37).Give("shelf", 1);
                s.Run(3).Leave("shelf", 0);
            }
            Require(s.Times("carry") == 800 / every && s.Book.Questions is [{ Condition: "short:meal" }], $"Setup: they must do their job every {every} ticks, not {s.Times("carry")} times.");
            Require(s.Book.Remedies is [{ ActionId: "carry" } r] && r.Same > r.Better, $"Every {every} ticks: a meal comes every 40 ticks, whatever they do. They think: {s.Book.Remedies.FirstOrDefault()}.");
            // Whoever has seen that would try something else first.
            using var t = new Scene(directory, Alone("shelf", "crates", "broom"), [Eat, Carry, Sweep], [Shelf, Crates, Broom], food: 100);
            var (remedy, wait) = (s.Book.Remedies[0], s.Book.Waits.Single());
            t.Run(40).Knowing(b =>
            {
                Has("remedies", Helped("carry", "short:meal", remedy.Better, remedy.Same, usual: remedy.Better == 0 ? 0 : remedy.Ticks / remedy.Better))(b);
                Has("waits", Watched("short:meal", wait.Better, wait.Ticks))(b);
            }, x => Require(x.Run().About("short:meal") is { Trial.ActionId: "sweep" }, $"Every {every} ticks: they'd try {x.About("short:meal")?.Trial}."), food: 40);
        }
    }

    // For weeks somebody else filled the shelf whenever they swept, and now nobody does. They must try something else before it's too late.
    private static void LuckRunsOut(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates", "broom"), [Eat, Carry, Sweep], [Shelf, Crates, Broom]);
        s.Knowing(Has("remedies", Helped("sweep", "short:meal", 16, 0)), x =>
        {
            x.Until(y => y.Times("carry") == 1, "they must carry a crate in the end");
            // After 8 times it has helped as often as not, which is what they expect of anything new.
            Require(x.Times("sweep") is 8 or 9, $"They must give up on sweeping after 8 or 9 times, not after {x.Times("sweep")}.");
        });
    }

    // While they do something else, nobody waits to see whether the last thing helped. If it usually shows by now, it didn't. Before that nobody can tell.
    private static void SomethingElseInBetween(string directory)
    {
        JsonObject Aside(string action, string on, int seen, bool elsewhere = false)
        {
            var q = Asks("meal", "room", action, on, 5_000, 15, aside: true, at: 20);
            q["trial"]!["seenAt"] = seen;
            if (elsewhere) q["trial"]!["elsewhere"] = true;
            return q;
        }
        // They'd only do these because it's their job.
        ActionRule haul = Carry with { ActionId = "haul", Effects = [new("rest", 1)], Cost = 5_000 }, scrub = Sweep with { Effects = [new("rest", 1)], Cost = 5_000 };
        foreach (bool job in new[] { true, false })
        {
            using var s = new Scene(directory, Alone("shelf", "crates", "broom"), job ? [Eat, haul, scrub] : [Eat, Carry, Sweep], [Shelf, Crates, Broom], food: 100, rest: job ? 100 : 90);
            string next = job ? "haul" : "carry";
            // It's 7 ticks between the look before they swept and the last one now. That they're done with the job 3 ticks later doesn't tell them more.
            foreach (var (usual, better, counts) in new[] { (6, 4, true), (7, 4, true), (8, 4, false), (10, 4, false), (0, 0, false) })
                (s.Tick == 0 ? s.Run(20) : s).Knowing(b =>
                {
                    Has("questions", Aside("sweep", "broom", job ? 13 : 14))(b);
                    Has("remedies", Helped("sweep", "short:meal", better, 6, usual: usual), Helped(next, "short:meal", 9, 0, usual: 9))(b);
                }, x =>
                {
                    if (job) x.Job("haul", "crates", 20, 25);
                    x.Run(job ? 3 : 1);
                    Require(job ? x.Times("haul") == 1 && x.About("short:meal") is { Trial: { ActionId: "haul", Aside: true, DoneAt: 23, SeenAt: 20 } }
                        : x.About("short:meal") is { SeenAt: 21, Trial: { ActionId: "carry", Aside: null, DoneAt: null } }, $"Setup: they must {(job ? "do their job" : "try to carry a crate")}.");
                    Require(x.Book.Remedies.Single(r => r.ActionId == "sweep") is { } swept && swept.Better == better && swept.Same == (counts ? 7 : 6), $"{(job ? "Job" : "Own try")}, usually {usual} ticks: {(counts ? "it didn't help" : "nobody can tell")}.");
                }, JustSeen, food: 40);
        }

        // As long as they do nothing else, it can still help. That they think about it again doesn't count as another time.
        using (var s = new Scene(directory, Alone("shelf", "broom"), [Eat, scrub], [Shelf, Broom], food: 100, rest: 100))
            s.Run(20).Knowing(b =>
            {
                Has("questions", Aside("sweep", "broom", 13))(b);
                Has("remedies", Helped("sweep", "short:meal", 4, 6, usual: 6))(b);
            }, x =>
            {
                x.Run(5);
                Require(x.About("short:meal") is { SeenAt: 25, Trial: { Aside: true, DoneAt: 15, SeenAt: 13 } } && x.Book.Remedies is [{ Better: 4, Same: 6 }], $"Nothing else in between: {x.Book.Remedies.FirstOrDefault()}, {x.About("short:meal")}.");
            }, JustSeen, food: 40);

        // The same again changes nothing, whatever they do it with. At another place it's something else.
        using var t = new Scene(directory, Alone("shelf", "crates", "boxes"), [Eat, haul], [Shelf, Crates, ("boxes", "crate", 50)], food: 100, rest: 100);
        t.Run(20);
        foreach (string on in new[] { "boxes", "crates" })
            foreach (bool elsewhere in new[] { false, true })
                t.Knowing(b =>
                {
                    Has("questions", Aside("haul", on, 13, elsewhere))(b);
                    Has("remedies", Helped("haul", "short:meal", 4, 0, elsewhere, usual: 7))(b);
                }, x =>
                {
                    x.Job("haul", "boxes", 20, 25);
                    x.Run(3);
                    Require(x.Times("haul") == 1 && x.About("short:meal") is { Trial: { Aside: true } trial } && (elsewhere ? trial is { DoneAt: 23, SeenAt: 20, Elsewhere: null } : trial is { DoneAt: 15, SeenAt: 13 }),
                        elsewhere ? "Here it's something new." : "It's still about the first time.");
                    Require(x.Book.Remedies is [{ Better: 4 } r] && r.Same == (elsewhere ? 1 : 0), elsewhere ? "Over there it didn't help." : "It's too early to tell.");
                }, JustSeen, food: 40);
    }

    // They do their jobs anyway. So whatever happens meanwhile would happen by itself. Only after a try of their own it's different.
    private static void JobsAreNoReasonNotToWatch(string directory)
    {
        // What they only plan to do changes nothing yet.
        foreach (bool better in new[] { true, false })
        {
            using var s = new Scene(directory, Alone("shelf", "broom"), [Eat with { Units = 2 }, Sweep], [Shelf, Broom], food: 100);
            s.Run(20).Knowing(Has("questions", Asks("meal", "room", "sweep", "broom", 5_000, at: 20)), x =>
            {
                if (better) x.Give("shelf", 1);
                x.Run();
                Require(x.Book.Waits is [{ Ticks: 1 } w] && w.Better == (better ? 1 : 0) && x.Book.Remedies.Length == 0, $"Planned, {(better ? "better" : "the same")}: {x.Book.Waits.FirstOrDefault()}, {x.Book.Remedies.FirstOrDefault()}.");
            }, JustSeen, food: 40);
        }
        foreach (bool aside in new[] { true, false })
            foreach (bool better in new[] { true, false })
            {
                using var s = new Scene(directory, Alone("shelf", "broom"), [Eat with { Units = 2 }, Sweep], [Shelf, Broom], food: 100);
                s.Run(20).Knowing(Has("questions", Asks("meal", "room", "sweep", "broom", 5_000, 18, aside: aside, at: 20)), x =>
                {
                    if (better) x.Give("shelf", 1);
                    x.Run();
                    Require(aside ? x.Book.Waits is [{ Ticks: 1 } w] && w.Better == (better ? 1 : 0) : x.Book.Waits.Length == 0, $"{(aside ? "A job" : "A try")}, {(better ? "better" : "the same")}: {x.Book.Waits.FirstOrDefault()}.");
                    Require(better ? x.Book.Remedies is [{ ActionId: "sweep", Better: 1, Same: 0 }] : x.Book.Remedies.Length == 0, "It may have helped, or it's too early to tell.");
                }, JustSeen, food: 40);
            }
    }

    // What didn't work can't have helped, and can't have been useless either.
    private static void FailedTriesDontCount(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], host: true) { Works = _ => false };
        s.Until(x => x.Events.Any(e => e.Step?.ActionId == "carry" && e.Kind == "declined"), "they must try");
        Require(s.About("short:meal") is { Trial: null or { DoneAt: null } }, "Nothing was carried.");
        Require(s.Run(40).Book.Remedies.Length == 0, "So nobody knows whether it helps.");
    }

    private static void TheChoiceStays(string directory)
    {
        using var s = new Scene(directory, [At("room", ["hall"], ["shelf"]), At("hall", ["room", "yard"], []), At("yard", ["hall"], ["crates"])], [Eat, Carry], [Shelf, Crates]);
        s.Knowing(Has("remedies", Helped("carry", "short:meal", 1, 1, true)), x =>
        {
            Require(x.Run().About("short:meal")!.Trial is { ChosenAt: 0, DoneAt: null, Elsewhere: true, ExpectedBps: 5_000 }, "Setup: they must choose it at once.");
            while (x.Times("carry") == 0 && x.Tick < 20)
                Require(x.Run().About("short:meal")!.Trial is { ChosenAt: 0 }, "On the way it's still the same choice.");
            Require(x.About("short:meal")!.Trial is { DoneAt: not null }, "Setup: they must do it.");
        }, Saw(At("hall", ["room", "yard"], []), At("yard", ["hall"], ["crates:crate:1000"])));
    }

    // They stay to see whether it helps, but only as long as they want something.
    private static void NoWaitingWhenContent(string directory)
    {
        foreach (int gain in new[] { 20, 5 })
        {
            using var s = new Scene(directory, [At("room", ["shop"], []), At("shop", ["room"], ["shelf", "crates"])], [Eat, Carry with { Effects = [new("food", gain)] }], [Shelf, ("crates", "crate", 1)], food: 100);
            s.Run(10);
            s.Knowing(Has("remedies", Helped("carry", "short:meal", 8, 0, usual: 6)), x =>
            {
                x.Until(y => y.Times("carry") == 1, "they must carry a crate").Run(3);
                Require(x.Ann.Place == (gain == 20 ? "room" : "shop") && x.About("short:meal", "shop") is { Trial: { DoneAt: not null, Aside: null } }, gain == 20 ? "They are content, so they go home." : "They want more, so they wait.");
            }, food: 60);
        }
    }

    // What they noticed is from when they did it.
    // They had set off to carry a crate from the store. What they expected from that says nothing about anything else.
    private static void OnSecondThought(string directory)
    {
        var questions = Has("questions", Asks("meal", "room", "carry", "crates"));
        Site[] places = [At("room", ["store"], ["shelf", "boxes", "broom"]), At("store", ["room"], ["crates"])];
        foreach (var (what, crates, boxes, swept) in new[] { ("crates", 9, 0, 0), ("boxes", 0, 9, 0), ("sweeping", 9, 0, 6) })
        {
            using var s = new Scene(directory, places, [Eat, Carry, Sweep], [Shelf, ("boxes", "crate", boxes), Broom, ("crates", "crate", crates)]);
            s.Knowing(mind => { questions(mind); Has("remedies", Helped("carry", "short:meal", swept > 0 ? 0 : 6, swept), Helped("sweep", "short:meal", swept, swept > 0 ? 0 : 6))(mind); }, x =>
            {
                var trial = x.Run().About("short:meal")!.Trial!;
                Require((trial.ActionId, trial.TargetId, trial.ExpectedBps) == (what == "sweeping" ? "sweep" : "carry", what == "sweeping" ? "broom" : what, what == "crates" ? 5_000 : 8_750), $"With {what} they try {trial}.");
            }, Saw(At("room", ["store"], ["shelf:meal:0", $"boxes:crate:{boxes}", "broom:dirt:1000"]), At("store", ["room"], [$"crates:crate:{crates}"])));
        }
    }

    // Whatever they start has to be over before time ends.
    private static void TheEndOfTime(string directory)
    {
        const long end = 1_000_000_000_000;
        foreach (int left in new[] { 1, 2, 3, 4, 7 })
        {
            using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], start: end - left);
            for (int i = 0; i < left; i++)
            {
                Require(s.Run().Ann.Step is null or { DueTick: <= end }, "Nothing can be due after the end.");
                s.Reopen();
            }
            Require(s.Times("carry") == (left < 3 ? 0 : 1), $"With {left} ticks left they carried {s.Times("carry")} crates.");
        }
        // The way there takes time, too.
        foreach (int left in new[] { 3, 4 })
        {
            using var s = new Scene(directory, [At("room", ["store"], ["shelf"]), At("store", ["room"], ["crates"])], [Eat, Carry], [Shelf, Crates], start: end - left);
            s.Knowing(_ => { }, x => Require(x.Run().Events[0].Step is { Purpose: "seek", Destination: "store" } == (left == 4), $"With {left} ticks left they do {x.Events[0].Step}."),
                SawAt(end - left, At("store", ["room"], ["crates:crate:1000"])));
        }
    }

    // The game says later how it went. Until then they have done it, and wait for it to show.
    private static void LateNewsCounts(string directory)
    {
        foreach (bool worked in new[] { true, false })
            foreach (bool filled in new[] { true, false })
            {
                using var s = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], host: true) { Later = true };
                s.Until(x => x.Token != null, "they must carry a crate").Run(3);
                long done = s.About("short:meal")!.Trial!.DoneAt!.Value;
                Require(s.Times("carry") == 1 && s.Book.Remedies.Length == 0, "They wait for what comes of it.");
                s.Game.ReportActionOutcome(new("ann", s.Token!, s.Tick, worked));
                Require(s.About("short:meal")!.Trial is { ActionId: "carry" } t ? worked && t.DoneAt == done : !worked, worked ? "It worked, so they go on waiting." : "It didn't work, so it can't help.");
                if (filled) s.Give("shelf", 1);
                s.Run(1);
                var carried = Remedy(s.Book, "carry", "short:meal");
                Require(worked && filled ? carried is { Better: 1, Same: 0 } : carried == null, $"Worked: {worked}, filled: {filled}. They think {carried}.");
                Require(filled || s.Ann.Step?.ActionId == "carry" == !worked, "Only what didn't work can be tried again at once.");
            }
        // What they have done for another reason doesn't count either if it didn't work.
        foreach (bool worked in new[] { true, false })
        {
            using var s = new Scene(directory, Alone("shelf", "broom"), [Eat, Sweep], [Shelf, ("broom", "dirt", 1)], host: true) { Later = true };
            s.Job("sweep", "broom", 0, 40);
            s.Until(x => x.Token != null, "they must sweep");
            Require(s.About("short:meal") is { Trial: { ActionId: "sweep", Aside: true } }, "Setup: they must connect the two.");
            s.Game.ReportActionOutcome(new("ann", s.Token!, s.Tick, worked));
            Require(s.About("short:meal")!.Trial != null == worked, "Sweeping didn't work, so it can't have helped.");
        }
        // An older one that failed says nothing about the one they are waiting for now.
        using var u = new Scene(directory, Alone("shelf", "crates"), [Eat, Carry], [Shelf, Crates], host: true, rule: new(1, 32, 2)) { Later = true };
        u.Until(x => x.Token != null, "they must carry a crate");
        string first = u.Token!;
        u.Until(x => x.Token != first, "they must try again");
        var second = u.About("short:meal")!.Trial;
        Require(second is { DoneAt: not null }, "Setup: they must wait for the second one.");
        u.Game.ReportActionOutcome(new("ann", first, u.Tick, false));
        Require(u.About("short:meal")!.Trial == second, "The second one can still have worked.");
    }

    private static void NoticedBefore(string directory)
    {
        // When they're tired, eating at the shelf mostly fails. So then they eat something else.
        ActionRule nibble = new("nibble", 1, "nut", 1, 3, [new("food", 25)]);
        foreach (int rest in new[] { 10, 90 })
            using (var s = new Scene(directory, Alone("shelf", "bowl"), [Eat, nibble], [("shelf", "meal", 9), ("bowl", "nut", 9)], rest: rest))
                s.Knowing(Has("failures", Failed("eat", "low:rest", 8, 0, 0, 8)), x =>
                    Require(x.Run().Ann.Step?.ActionId == (rest == 10 ? "nibble" : "eat"), $"With {rest} rest they know what works."));

        using (var s = new Scene(directory, Alone("shelf"), [Eat], [("shelf", "meal", 9)]))
            s.Knowing(Has("failures", Failed("eat", "low:food", 1, 1, 1, 1)), x =>
                Require(x.Until(y => y.Times("eat") == 1, "they must eat").Book.Failures is [{ FailedWith: 1, WorkedWith: 2, FailedWithout: 1, WorkedWithout: 1 }], "They were hungry before, not after."));

        using (var s = new Scene(directory, [At("room", [], ["shelf"], "cold")], [Eat with { Effects = [new("food", 60)] }], [("shelf", "meal", 9)], host: true) { Later = true })
        {
            s.Until(x => x.Token != null, "they must eat");
            string[] noticed = s.Ann.Delayed!.Pending.Single().Noticed!;
            Require(string.Join(" ", noticed) == "tag:cold low:food", "It was cold and they were hungry.");
            noticed[0] = "tag:warm";
            Require(s.Ann.Delayed!.Pending.Single().Noticed![0] == "tag:cold", "The host can't change what they noticed.");
            foreach (string?[] bad in new string?[][] { ["tag:"], ["low:gold"], ["short:meal"], ["cold"], [null], ["tag:cold", "tag:cold"], [.. Enumerable.Range(0, 19).Select(i => $"tag:t{i}")] })
                s.Refused("Invalid saved pending outcome.", mind => mind["delayed"]!["pending"]![0]!["noticed"] = new JsonArray([.. bad.Select(b => JsonValue.Create(b))]));
            s.Mark("room", "cold", false);
            s.Run(20);
            Require(s.Ann.Sightings[^1].Tags is null or [], "Setup: they must see that it's warm now.");
            s.Game.ReportActionOutcome(new("ann", s.Token!, s.Tick, false));
            Require(s.Book.Failures.Single(f => f.Condition == "tag:cold") is { FailedWith: 1, FailedWithout: 0 } && s.Book.Failures.Length == 2, "It was cold when they ate.");
        }
        using (var s = new Scene(directory, [At("room", [], ["shelf"], "cold")], [Eat], [("shelf", "meal", 9)], host: true, off: true) { Later = true })
            Require(s.Until(x => x.Token != null, "they must eat").Ann.Delayed!.Pending.Single().Noticed == null, "Without the setting nobody notices anything.");
    }

    internal static void Scenes(string directory)
    {
        WaitingCounts(directory);
        WaitingIsTime(directory);
        NoEffortForWhatHappensAnyway(directory);
        EffectsHaveTheirTime(directory);
        TheyKnowHowLongItTakes(directory);
        MoreThanLastTime(directory);
        CountingIsExact(directory);
        TheLeastProvenGoesFirst(directory);
        NewPlacesCount(directory);
        SomewhereNewIsBetter(directory);
        WhatTheyLookFor(directory);
        ForgottenPlacesAreClosed(directory);
        WhatIsInTheWay(directory);
        NothingInTheWay(directory);
        InDanger(directory);
        HardlyWorthIt(directory);
        OnlyWhatIsWorthMore(directory);
        NotEveryoneStartsTheSame(directory);
        GuessesWaitForTheJob(directory);
        ThreeSteps(directory);
        TheFirstOfEquals(directory);
        EightQuestions(directory);
        OldQuestionsStay(directory);
        ByTheWay(directory);
        JobsDontBringMeals(directory);
        LuckRunsOut(directory);
        SomethingElseInBetween(directory);
        JobsAreNoReasonNotToWatch(directory);
        FailedTriesDontCount(directory);
        TheChoiceStays(directory);
        NoWaitingWhenContent(directory);
        NoticedBefore(directory);
        LateNewsCounts(directory);
        TheEndOfTime(directory);
        OnSecondThought(directory);
    }
}
