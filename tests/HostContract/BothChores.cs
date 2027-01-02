#nullable enable
using SocietySim.Hosting;

/// <summary>Whoever has time for two things does both (#738, #739).</summary>
internal static class BothChoresContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static void Check(string directory)
    {
        foreach (var scene in new Action[] { TheFarOneFirst, OnlyTimeForOne, TheBiggerOther, WhatComesLater, WhatElseIsOpen, StrengthForBoth, EnoughForBoth, TooTiredForBoth, StillWorthIt, OnceForTwo, AgainAndAgain, TheirWordFirst, HungryFirst, ToldWhatTheyKnow, ToldOfAnotherPlace, ToldOfAPlace, AsleepWithTips, EveryPair, SomeDays }) scene();
        Console.WriteLine("PASS: #738 #739 whoever has time for both does both");
    }

    /// <summary>Places in a row with so many ticks between them. Somebody lives at one of them, and wherever they do something they leave as much as they find.</summary>
    private sealed class Row : IDisposable
    {
        internal readonly EngineSession Game = EngineSession.Connect(new(1, "row", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
        internal readonly List<(string Did, long Begun)> Did = [];
        internal readonly List<string> Been = [];
        private readonly int[] roads; private readonly string who, home; private long batch; private int promises, map;
        internal long Now => Game.ReadAutonomy(new()).Tick;

        internal Row(int[] roads, int home, (string Id, int Place, int Duration)[] works, int strength = 100, int uses = 0, int stock = 90_000, string who = "ada", bool bread = false, string? agreement = null)
        {
            (this.roads, this.who, this.home) = (roads, who, "p" + home); Game.DefineNeed(new("strength", 100, 0)); Game.DefineNeed(new("use", 100, 0)); if (bread) { Game.DefineNeed(new("food", 100, 1, 3)); Game.DefineResource(new("bread", 90_000)); Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 90)])); Game.SupplyTarget(new("shelf", "bread", 90_000, 1)); }
            foreach (var (id, _, duration) in works) { Game.DefineResource(new(id, 90_000)); Game.DefineAction(new("do-" + id, 1, id, 1, duration, uses == 0 ? [new("use", 1)] : [new("use", 1), new("strength", -uses)]) { AgreementOnly = id == agreement ? true : null }); Game.SupplyTarget(new(id, id, stock, 1)); }
            Game.SetupAutonomy(new([.. Enumerable.Range(0, roads.Length + 1).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n <= roads.Length).Select(n => "p" + n)], [.. works.Where(w => w.Place == i).Select(w => w.Id), .. bread && i == home ? new[] { "shelf" } : []]) { Attributes = new() { ["places"] = 1 } })], Retention: 5_000));
            for (int i = 0; i < roads.Length; i++) foreach (var (from, to) in new[] { (i, i + 1), (i + 1, i) }) Require(Game.ReviseHabitat(new(++map, "connect", "p" + from, "p" + to, roads[i])), "Setup: a road.");
            Game.BindActor(new(who, who, "person", Affiliations: ["north"])); Game.AddNeed(new(who, "strength", strength)); Game.AddNeed(new(who, "use", 100)); if (bread) Game.AddNeed(new(who, "food", 40)); Game.EnrollActor(new(who, "p" + home));
        }

        /// <summary>They've been everywhere and are at home again.</summary>
        internal void LookAround(int? upTo = null)
        {
            for (int i = 0; i <= roads.Length; i++) { Game.DefineResource(new("view" + i, 90_000)); Game.DefineAction(new("look" + i, 1, "view" + i, 1, 1, [new("use", 1)])); Game.SupplyTarget(new("view" + i, "view" + i, 90_000, 1)); Require(Game.ReviseHabitat(new(++map, "attach", "p" + i, "view" + i)), "Setup: a view."); }
            for (int i = 0; i <= (upTo ?? roads.Length); i++) { Require(Game.SetCommitment(new(who, "look" + i, "guild", 1, "look" + i, Now, Now + 60, 90, "view" + i)), "Setup: a look."); Tell("look" + i, "p" + i, "view" + i); To(Now + 60); }
            Did.Clear(); Require(Place == home, $"Setup: {who} is at home again, not at {Place}.");
        }

        internal void Attach(string place, string target) => Require(Game.ReviseHabitat(new(++map, "attach", place, target)), "Setup: attach.");
        internal void Tell(string goal, string place, string target) => Require(Game.ReportDirection(new(who, goal, 1, 1, Now, Now + 200, place, target, "town", "reported")), "Setup: a tip.");

        internal void To(long until)
        {
            while (Now < until)
            {
                long next = Now + 1; bool caught;
                do { var done = Game.AdvanceAutonomy(new(next, 512, ++batch)); caught = done.CaughtUp; Did.AddRange(done.Events.Where(e => e.Kind == "completed" && e.Step?.ActionId?.StartsWith("do-", StringComparison.Ordinal) == true).Select(e => (e.Step!.ActionId![3..], e.Tick))); } while (!caught);
                if (Been.LastOrDefault()?.Split('@')[0] != Place) Been.Add($"{Place}@{Now}");
            }
        }

        internal string Promise(string work, long from, long until, int importance = 50, bool anywhere = false) { string goal = $"g{++promises}-{work}"; Require(Game.SetCommitment(new(who, goal, "guild", 1, "do-" + work, from, until, importance, anywhere ? null : work)), $"Setup: {work}."); return goal; }
        internal string? For => Game.ReadAutonomy(new(who)).Actor!.Choice?.GoalId;
        internal string Place => Game.ReadAutonomy(new(who)).Actor!.Place;
        internal string What => string.Join(" ", Did.Select(d => d.Did));
        public void Dispose() => Game.Dispose();
    }

    // One chore is right here and has lots of time left. The other one is five ticks away and ends soon. If they did the near one first, they'd be too late for it. From 123 on there's still
    // time for it after the near one. Then they do first what's worth more, as always, or what's nearer.
    private static void TheFarOneFirst()
    {
        foreach (int until in new[] { 119, 121, 122, 123, 130 }) foreach (int importance in new[] { 40, 50, 60 }) foreach (var (near, far) in new[] { ("a", "b"), ("b", "a") }) foreach (bool nearFirst in new[] { false, true })
        {
            using var row = new Row([5], 0, [(near, 0, 4), (far, 1, 4)]); row.LookAround(); long now = row.Now; row.To(now + 10); now += 10;
            string goal = ""; void Near() => row.Promise(near, now, now + 31); void Far() => goal = row.Promise(far, now, now + until - 110, importance); if (nearFirst) { Near(); Far(); } else { Far(); Near(); }
            row.To(now + 1); Require(until >= 123 || row.For == goal, $"They say what they're leaving for: {row.For}."); row.To(now + 60); Require(row.What == (until >= 123 && importance <= 50 ? $"{near} {far}" : $"{far} {near}"), $"The far one until {until}, importance {importance}, {far} is far, listed first {nearFirst}: {row.What}");
        }
    }

    // There's only time for one of them, whichever they do first. Then it's the one that's worth more, as always.
    private static void OnlyTimeForOne()
    {
        foreach (var (importance, does) in new[] { (30, "near"), (90, "far") })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 12); row.Promise("far", now, now + 12, importance); row.To(now + 60);
            Require(row.What == does, $"Importance {importance}: {row.What}");
        }
    }

    // There are two others that end soon, in opposite directions. There's only time for one of them before the near one, so they do the one that's worth more.
    private static void TheBiggerOther()
    {
        foreach (bool swap in new[] { false, true }) foreach (var (left, right, does) in new[] { (60, 50, "left near"), (50, 60, "right near") })
        {
            using var row = new Row([5, 5], 1, [("left", 0, 4), ("near", 1, 4), ("right", 2, 4)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80);
            void Left() => row.Promise("left", now, now + 9, left); void Right() => row.Promise("right", now, now + 9, right); if (swap) { Right(); Left(); } else { Left(); Right(); }
            row.To(now + 60); Require(row.What == does, $"Left {left}, right {right}, the right one first {swap}: {row.What}");
        }
    }

    // If they did both of them, they'd miss something later that's worth more than the far one. So they leave the far one. If it's worth less, they do the two.
    private static void WhatComesLater()
    {
        foreach (var (later, does) in new[] { (70, "near later"), (30, "far near") })
        {
            using var row = new Row([5, 5], 1, [("near", 1, 4), ("far", 2, 4), ("later", 0, 2)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80); row.Promise("far", now, now + 9, 50); row.Promise("later", now + 12, now + 15, later); row.To(now + 60);
            Require(row.What == does, $"The later one has {later}: {row.What}");
        }
        // The later one is where the far one is. They'd have time for it after the near one, and after the far one, but not after both.
        foreach (var (later, does) in new[] { (70, "near later"), (30, "far near") })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4), ("later", 1, 2)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80); row.Promise("far", now, now + 9, 50); row.Promise("later", now + 20, now + 24, later); row.To(now + 60);
            Require(row.What == does, $"The later one over there has {later}: {row.What}");
        }
        // They'd miss the later one after the near one, too. So it doesn't keep them from the far one, and after that they're there for it.
        using (var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 2), ("later", 1, 2)]))
        {
            row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80); row.Promise("far", now, now + 8, 50); row.Promise("later", now + 6, now + 10, 70); row.To(now + 60);
            Require(row.What == "far later near", $"The later one is lost after the near one: {row.What}");
        }
    }

    // Something else is open as well, in the other direction. They have time for it after the near one, but not after both. So they only do the far one first if that's worth more.
    private static void WhatElseIsOpen()
    {
        foreach (var (third, does) in new[] { (70, "near third"), (30, "far near") })
        {
            using var row = new Row([5, 5], 1, [("near", 1, 4), ("far", 2, 4), ("third", 0, 4)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80); row.Promise("far", now, now + 9, 50); row.Promise("third", now, now + 16, third); row.To(now + 60);
            Require(row.What == does, $"The third one has {third}: {row.What}");
        }
    }

    // Each of them takes strength. If they only have enough for one, it's for the one that's worth more.
    private static void StrengthForBoth()
    {
        foreach (var (strength, does) in new[] { (60, "far near"), (59, "near") })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)], strength: strength, uses: 30); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 31, 60); row.Promise("far", now, now + 11, 50); row.To(now + 60);
            Require(row.What == does, $"Strength {strength}: {row.What}");
        }
        // They have the strength for two of three. That's for the two that are worth more, whether the third one is open already or comes later.
        foreach (int from in new[] { 0, 35 }) foreach (var (strength, does) in new[] { (90, "far near third"), (89, "near third") })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4), ("third", 0, 4)], strength: strength, uses: 30); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 31, 60); row.Promise("far", now, now + 11, 50); row.Promise("third", now + from, now + 60, 55); row.To(now + 70);
            Require(row.What == does, $"Strength {strength}, the third one from {from}: {row.What}");
        }
    }

    // Both use up what's on the same shelf, and one of them can't wait. If there's only enough for one, it's for the one that's worth more.
    private static void EnoughForBoth()
    {
        foreach (var (stock, does) in new[] { (2, "quick near"), (1, "near") })
        {
            using var row = new Row([5], 0, [("near", 0, 4)], stock: stock); row.Game.DefineAction(new("do-quick", 1, "near", 1, 4, [new("use", 1)])); row.LookAround(); long now = row.Now;
            row.Promise("near", now, now + 31, 60); Require(row.Game.SetCommitment(new("ada", "quick", "guild", 1, "do-quick", now, now + 5, 50, "near")), "Setup: the quick one."); row.To(now + 60);
            Require(row.What == does, $"{stock} on the shelf: {row.What}");
        }
        // Each has its own shelf, with enough for one. That's enough for both.
        using var two = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)], stock: 1); two.LookAround(); long then = two.Now; two.Promise("near", then, then + 31, 60); two.Promise("far", then, then + 11, 50); two.To(then + 60);
        Require(two.What == "far near", $"One on each shelf: {two.What}");
        // They'll need the last one over there for something that's worth more, whether it names the shelf or takes any target.
        foreach (bool anywhere in new[] { false, true })
            foreach (var (stock, does) in new[] { (2, "far near far"), (1, "near far") })
            {
                using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)], stock: stock); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 31, 80); row.Promise("far", now, now + 11, 50); row.Promise("far", now + 30, now + 60, 70, anywhere: anywhere); row.To(now + 70);
                Require(row.What == does, $"{stock} over there (anywhere={anywhere}): {row.What}");
            }
        // Two different shelves of the same resource each with stock 1 are independent: doing the far one does not spend the other shelf's unit.
        using (var split = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)], stock: 1))
        {
            split.Game.DefineAction(new("do-far2", 1, "far", 1, 4, [new("use", 1)]));
            split.Game.SupplyTarget(new("far2", "far", 1, 1));
            split.Attach("p0", "far2");
            split.LookAround(); long now = split.Now;
            split.Promise("near", now, now + 31, 80);
            split.Promise("far", now, now + 11, 50);
            Require(split.Game.SetCommitment(new("ada", "g-far2", "guild", 1, "do-far2", now + 30, now + 60, 70, "far2")), "Setup: second shelf promise.");
            split.To(now + 70);
            Require(split.What == "far near far2", $"Two shelves of the same resource: {split.What}");
        }
    }

    private static string Did(Row row, long now) => string.Join(" ", row.Did.Select(d => $"{d.Did}@{d.Begun - now}"));

    // They're worn out, and rest is more important to them than the small promise far away. If they went there first, they'd go to bed instead of it, and miss both. So they do the big one first, as if there was no other.
    private static void TooTiredForBoth()
    {
        foreach (bool far in new[] { false, true })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)]); row.LookAround(); row.Game.DefineNeed(new("energy", 100, 0)); row.Game.AddNeed(new("ada", "energy", 0)); long now = row.Now;
            row.Game.DefineSustainedActivity(new("nap", 1, "p0", IntervalTicks: 1, MinDuration: 30, MaxDuration: 60, [new("energy", 2)], StopThreshold: 100, CheckInterval: 1, SafeInterruptInterval: 1, Importance: 50, SafeToInterruptBeforeMin: false));
            row.Promise("near", now, now + 31, 80); if (far) row.Promise("far", now, now + 11, 20); string? nap = null; long began = 0;
            for (long t = now + 1; t <= now + 60; t++)
            {
                row.To(t); if (row.Game.SustainedActivityStatus(new("ada")).Active.SingleOrDefault() is not { } active) { nap = null; continue; }
                if (nap == null) { nap = active.OccurrenceId; began = t; row.Game.ReportSustainedActivity(new("row", $"in-{t}", "ada", nap, "nap", "entered", t)); continue; }
                if (row.Game.ReportSustainedActivity(new("row", $"at-{t}", "ada", nap, "nap", "occupied", t, Elapsed: (int)(t - began), SafeInterrupt: true)).Decision != "continue") { row.Game.ReportSustainedActivity(new("row", $"out-{t}", "ada", nap, "nap", "released", t, Elapsed: (int)(t - began))); nap = null; }
            }
            Require(Did(row, now) == "near@4", $"Far one {far}: {Did(row, now)}");
        }
    }

    // The smaller one takes the strength that makes the bigger one worthwhile. So they leave it.
    private static void StillWorthIt()
    {
        foreach (var (strength, did) in new[] { (60, "far@9"), (100, "home@4 far@13") })
        {
            using var row = new Row([5], 0, [("home", 0, 4), ("far", 1, 4)], strength: strength, uses: 30); row.LookAround(); long now = row.Now; row.Promise("far", now, now + 30, 50); row.Promise("home", now, now + 6, 40); row.To(now + 60);
            Require(Did(row, now) == did, $"{strength} strength: {Did(row, now)}");
        }
    }

    // Two promises can ask for the same work, and doing it once is enough for both. Far away that's two big ones with something for one of them only, and one small one here. Or two small ones here, one of which could also wait until later.
    private static void OnceForTwo()
    {
        using (var row = new Row([5], 0, [("home", 0, 5), ("far", 1, 4)], stock: 1))
        {
            row.LookAround(); long now = row.Now; row.Promise("far", now, now + 24, 90); row.Promise("far", now, now + 12, 80); row.Promise("home", now, now + 6, 20); row.To(now + 60); Require(Did(row, now) == "far@9", $"Two for the far one: {Did(row, now)}");
        }
        foreach (var (stock, strength, uses) in new[] { (90_000, 100, 0), (1, 100, 0), (90_000, 60, 30) })
        {
            using var row = new Row([5], 0, [("home", 0, 4), ("far", 1, 4)], strength: strength, uses: uses, stock: stock);
            row.LookAround(); long now = row.Now; row.Promise("far", now, now + 30, 90); row.Promise("home", now, now + 6, 40); row.Promise("home", now, now + 19, 45); row.To(now + 60); Require(Did(row, now) == "home@4 far@13", $"Two for the one at home (stock {stock}, strength {strength}, uses {uses}): {Did(row, now)}");
        }
    }

    // Something small comes up again and again. If there's time for the next turn afterwards, this one still counts. But if it's due again before they'd get to the big one, that one would never have its turn.
    private static void AgainAndAgain()
    {
        using (var row = new Row([5], 0, [("home", 0, 4), ("far", 1, 4)]))
        {
            row.LookAround(); long now = row.Now; row.Promise("far", now, now + 40, 90); Require(row.Game.SetCommitment(new("ada", "again", "guild", 1, "do-home", now, now + 6, 40, "home", 25)), "Setup: every 25 ticks."); row.To(now + 32); Require(Did(row, now) == "home@4 far@13 home@29", $"Every 25 ticks: {Did(row, now)}");
        }
        using (var row = new Row([1], 0, [("near", 0, 4), ("again", 1, 6)]))
        {
            row.LookAround(); long now = row.Now; row.Promise("near", now, now + 18, 90); Require(row.Game.SetCommitment(new("ada", "again", "guild", 1, "do-again", now, now + 8, 80, "again", 8)), "Setup: every 8 ticks."); row.To(now + 18); Require(row.Did.Any(d => d.Did == "near"), $"Every 8 ticks: {Did(row, now)}");
        }
    }

    // There's time for their share for the group before the big one. But then they'd be too late for something small. If they've only planned that, the share is worth more. If they've given somebody their word, that comes first, and the share waits for its next turn.
    private static void TheirWordFirst()
    {
        foreach (bool word in new[] { false, true })
        {
            using var row = new Row([5], 0, [("share", 0, 4), ("small", 0, 4), ("big", 1, 4)], agreement: word ? "small" : null); row.LookAround(); row.Game.BindActor(new("bo", "bo", "person")); row.Game.AddNeed(new("bo", "use", 100)); row.Game.EnrollActor(new("bo", "p0")); row.To(row.Now + 1); long now = row.Now;
            if (word)
            {
                row.Game.ReportNeedDelta(new("row", "need", "ada", "use", -10, now, "test", "test"));
                Require(row.Game.SubmitOffer(new("deal", 1, "ada", "bo", "guild", now + 2, [new("t", "do-small", 1, "small", now + 13, now + 18)])), "Setup: an offer."); var answer = row.Game.ConsiderOffer(new("deal", 1, "ada", "guild"));
                Require(answer.Token != null && row.Game.AuthorizeOffer(new("deal", 1, "ada", "guild", answer.TermId!, answer.Token, true)), $"Setup: they agree. {answer.Decision} {answer.Reason}");
                row.Game.ReportNeedDelta(new("row", "full", "ada", "use", 10, now, "test", "test"));
            }
            else row.Promise("small", now + 13, now + 18, 40);
            row.Promise("big", now, now + 13, 90); Require(row.Game.SetGroupPlan(new("north", 1, "p0", [new("rest", "places", 60) { Enough = 9 }]) { Importance = 70, PressingImportance = 70 }) && row.Game.OfferProject(new("north", "job", 1, ["rest"]) { ActionId = "do-share", TargetId = "share", Within = 12 }), "Setup: a share.");
            row.To(now + 24); Require(Did(row, now) == (word ? "big@9 small@18 share@22" : "share@4 big@13 share@22"), $"Their word {word}: {Did(row, now)}");
        }
    }

    // Eating is worth more to them than the far chore and less than the near one. They don't do the far one on the way to the near one then, because they'd rather eat than do it.
    private static void HungryFirst()
    {
        foreach (var (importance, does) in new[] { (85, "far near"), (1, "near") })
        {
            using var row = new Row([5], 0, [("near", 0, 4), ("far", 1, 4)], bread: true); row.LookAround(); long now = row.Now; int level() => row.Game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == "food").Level;
            while (level() != 75) row.To(row.Now + 1);
            row.Did.Clear(); now = row.Now; row.Promise("near", now, now + 31, 90); row.Promise("far", now, now + 11, importance); row.To(now + 60);
            Require(row.What == does, $"Importance {importance}: {row.What}");
        }
    }

    // They know the way, and there's time for both. Being told about the second one as well doesn't change that.
    private static void ToldWhatTheyKnow()
    {
        foreach (bool told in new[] { false, true })
        {
            using var row = new Row([4, 5, 5], 0, [("far", 3, 2), ("home", 0, 4)]); row.LookAround(); long now = row.Now + 20 - row.Now % 20; row.Promise("far", now + 54, now + 62); string goal = row.Promise("home", now + 64, now + 83); if (told) row.Tell(goal, "p0", "home");
            row.To(now + 100); Require(string.Join(" ", row.Did.Select(d => $"{d.Did} {d.Begun - now}")) == "far 56 home 74", $"Told {told}: {string.Join(" ", row.Did.Select(d => $"{d.Did} {d.Begun - now}"))}");
        }
    }

    // They've seen the chest, and somebody tells them that it's somewhere else. They go by what they've seen.
    private static void ToldOfAnotherPlace()
    {
        foreach (bool told in new[] { false, true })
        {
            using var row = new Row([4, 5, 5], 1, [("chest", 0, 2), ("far", 3, 2)]); row.LookAround(); long now = row.Now; row.Promise("far", now + 10, now + 12, 30); string goal = row.Promise("chest", now + 30, now + 50, 80); if (told) row.Tell(goal, "p3", "chest");
            row.To(now + 100); Require(row.What == "far chest", $"Told {told}: {row.What}");
        }
        // They've nothing else to do. But if they looked in the other place first, they'd be too late for the chest.
        foreach (int until in new[] { 14, 40 })
        {
            using var row = new Row([5, 5], 1, [("chest", 2, 2)]); row.LookAround(); long now = row.Now; row.Tell(row.Promise("chest", now + 6, now + until), "p0", "chest"); row.To(now + 60);
            Require(row.What == "chest", $"Until {until}, and somebody tells them the wrong place: {row.What}, by way of {string.Join(" ", row.Been.TakeLast(4))} from {now}");
        }
    }

    // If they've never been there, the tip counts as before: they're there when it opens, and leave the other one for it if it's worth less.
    private static void ToldOfAPlace()
    {
        foreach (bool know in new[] { true, false })
        {
            using var row = new Row([6, 4], 1, [("far", 0, 2), ("yard", 2, 4)]); row.LookAround(upTo: know ? null : 1); long now = row.Now; row.Promise("far", now + 20, now + 23); string goal = row.Promise("yard", now + 28, now + 50, 90); row.Tell(goal, "p2", "yard");
            row.To(now + 100); Require(row.What == (know ? "far yard" : "yard"), $"They know the yard {know}: {string.Join(" ", row.Did.Select(d => $"{d.Did} {d.Begun - now}"))}");
        }
    }

    // They're asleep. They have to be in the yard at 30, and somebody has told them where that is. At 32 they want to sweep at home, for which there's lots of time. Somebody has told them about that as well, but they know it themselves. So they get up for the yard and sweep afterwards.
    private static void AsleepWithTips()
    {
        foreach (bool asks in new[] { false, true })
        {
            using var game = EngineSession.Connect(new(1, "asleep", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }); game.DefineNeed(new("energy", 100, 0)); game.DefineNeed(new("duty", 100, 0)); game.DefineResource(new("slot", 1_000));
            foreach (var (action, target) in new[] { ("guard", "post"), ("sweep", "broom") }) { game.DefineAction(new(action, 1, "slot", 1, 1, [new("duty", 1)])); game.SupplyTarget(new(target, "slot", 900, 1)); }
            game.SetupAutonomy(new([new("home", ["yard"], ["broom"]), new("yard", ["home"], ["post"])], Retention: 500)); game.ReviseHabitat(new(1, "connect", "home", "yard", 5)); game.ReviseHabitat(new(2, "connect", "yard", "home", 5));
            game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "energy", 90)); game.AddNeed(new("ada", "duty", 90)); game.EnrollActor(new("ada", "home", 50)); long batch = 0; void To(long tick) => game.AdvanceAutonomy(new(tick, 64, ++batch)); To(2);
            game.DefineSustainedActivity(new("nap", 1, "home", IntervalTicks: 10, MinDuration: 1, MaxDuration: 200, [new("energy", 1)], StopThreshold: 100, CheckInterval: 1, SafeInterruptInterval: 1, Importance: 30, SafeToInterruptBeforeMin: true)); game.ReportNeedDelta(new("asleep", "tired", "ada", "energy", -80, 2, "test", "test"));
            foreach (var (goal, action, target, place, from, until, importance) in new[] { ("yard", "guard", "post", "yard", 30, 34, 40), ("home", "sweep", "broom", "home", 32, 90, 60) }) { game.SetCommitment(new("ada", goal, "guild", 1, action, from, until, importance, target)); game.ReportDirection(new("ada", goal, 1, 1, 2, until, place, target, "town", "reported")); }
            To(3); string nap = game.SustainedActivityStatus(new("ada")).Active.Single().OccurrenceId; game.ReportSustainedActivity(new("asleep", "in", "ada", nap, "nap", "entered", 3)); long up = 0;
            for (int t = 4; t <= 70; t++)
            {
                To(t); if (up > 0 || !asks && game.SustainedActivityStatus(new("ada")).Active.Single().PendingReleaseReason == null) continue;
                if (game.ReportSustainedActivity(new("asleep", $"at-{t}", "ada", nap, "nap", "occupied", t, Elapsed: t - 3, SafeInterrupt: true)).Decision == "continue") continue;
                up = t; game.ReportSustainedActivity(new("asleep", "out", "ada", nap, "nap", "released", t, Elapsed: t - 3)); To(t);
            }
            var goals = game.ReadAutonomy(new("ada")).Actor!.Goals!; Require(up == 25 && goals.Single(g => g.Rule.GoalId == "yard").Fulfilled == 30 && goals.Single(g => g.Rule.GoalId == "home").Fulfilled == 32, $"Asked {asks}: up at {up}. {string.Join(" ", goals.Select(g => $"{g.Rule.GoalId} {g.Fulfilled}"))}");
        }
    }

    // Days on which one of these rules decides. DAYS=0-2000 writes down what happens on so many of them, to compare it with and without a change.
    private static void SomeDays()
    {
        if (Environment.GetEnvironmentVariable("DAYS")?.Split('-') is [var from, var to])
        {
            var days = new string[int.Parse(to) - int.Parse(from)]; Parallel.For(0, days.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => { var day = RandomDays.Play(int.Parse(from) + i); days[i] = $"{int.Parse(from) + i}|{day.World}|{day.Did}"; }); foreach (string day in days) Console.WriteLine(day);
            return;
        }
        // It's not about any single day. But over many of them they keep more than they would by always doing the biggest one first.
        int[] kept = new int[240]; Parallel.For(0, kept.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => kept[i] = RandomDays.Play(i).Kept); Require(kept.Sum() >= 28_300, $"They keep promises worth {kept.Sum()}.");
        foreach (var (seed, did) in new (int, string)[] { (995, "w4@3 w0@4") })
        {
            var day = RandomDays.Play(seed); Require(day.Did == did, $"Day {seed}: {day.Did}. {day.World}");
        }
    }

    // In lots of pairs of chores that are open at the same time, both get done whenever one order or the other leaves time for both.
    private static void EveryPair()
    {
        int both = 0, turned = 0, one = 0;
        for (int seed = 0; seed < 24; seed++)
        {
            var d = new Random(seed); int[] roads = [.. Enumerable.Range(0, 3).Select(_ => d.Next(1, 9))]; (string Id, int Place, int Duration)[] works = [.. Enumerable.Range(0, 5).Select(i => ("w" + (seed % 2 == 0 ? i : 4 - i), d.Next(4), d.Next(1, 9)))]; int home = d.Next(4);
            using var row = new Row(roads, home, works); row.LookAround(); int Far(int a, int b) => roads[Math.Min(a, b)..Math.Max(a, b)].Sum();
            for (int i = 0; i < 25; i++)
            {
                var (a, b) = (works[d.Next(5)], works[d.Next(5)]); if (a == b) continue; int untilA = d.Next(5, 60), untilB = d.Next(5, 60); long now = row.Now; row.Did.Clear();
                bool Fits((string Id, int Place, int Duration) x, int ux, (string Id, int Place, int Duration) y, int uy) { int done = Far(home, x.Place) + x.Duration; return done <= ux && done + Far(x.Place, y.Place) + y.Duration <= uy; }
                row.Promise(a.Id, now, now + untilA, d.Next(3) == 0 ? 70 : 50); row.Promise(b.Id, now, now + untilB, 50); row.To(now + 100); bool ab = Fits(a, untilA, b, untilB), ba = Fits(b, untilB, a, untilA);
                Require(row.Did.Count == 2 == (ab || ba), $"World {seed}, pair {i}: {a} until {untilA}, {b} until {untilB} from {home} on {string.Join(",", roads)}: {string.Join(" ", row.Did.Select(x => $"{x.Did} {x.Begun - now}"))}"); if (ab && ba) both++; else if (ab || ba) turned++; else one++;
            }
        }
        Require(both > 80 && turned > 80 && one > 80, $"Setup: either way {both}, one way {turned}, only one {one}.");
    }
}
