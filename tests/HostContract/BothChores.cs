#nullable enable
using SocietySim.Hosting;

/// <summary>Whoever has time for two things does both (#738, #739).</summary>
internal static class BothChoresContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static void Check(string directory)
    {
        foreach (var scene in new Action[] { TheFarOneFirst, OnlyTimeForOne, WhatComesLater, StrengthForBoth, EnoughForBoth, HungryFirst, ToldWhatTheyKnow, ToldOfAnotherPlace, ToldOfAPlace, EveryPair }) scene();
        Console.WriteLine("PASS: #738 #739 whoever has time for both does both");
    }

    /// <summary>Places in a row with so many ticks between them. Somebody lives at one of them, and wherever they do something they leave as much as they find.</summary>
    private sealed class Row : IDisposable
    {
        internal readonly EngineSession Game = EngineSession.Connect(new(1, "row", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        internal readonly List<(string Did, long Begun)> Did = [];
        private readonly int[] roads; private readonly string who, home; private long batch; private int promises, map;
        internal long Now => Game.ReadAutonomy(new()).Tick;

        internal Row(int[] roads, int home, (string Id, int Place, int Duration)[] works, int strength = 100, int uses = 0, int stock = 90_000, string who = "ada", bool bread = false)
        {
            (this.roads, this.who, this.home) = (roads, who, "p" + home); Game.DefineNeed(new("strength", 100, 0)); Game.DefineNeed(new("use", 100, 0)); if (bread) { Game.DefineNeed(new("food", 100, 1, 3)); Game.DefineResource(new("bread", 90_000)); Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 90)])); Game.SupplyTarget(new("shelf", "bread", 90_000, 1)); }
            foreach (var (id, _, duration) in works) { Game.DefineResource(new(id, 90_000)); Game.DefineAction(new("do-" + id, 1, id, 1, duration, uses == 0 ? [new("use", 1)] : [new("use", 1), new("strength", -uses)])); Game.SupplyTarget(new(id, id, stock, 1)); }
            Game.SetupAutonomy(new([.. Enumerable.Range(0, roads.Length + 1).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n <= roads.Length).Select(n => "p" + n)], [.. works.Where(w => w.Place == i).Select(w => w.Id), .. bread && i == home ? new[] { "shelf" } : []]))], Retention: 5_000));
            for (int i = 0; i < roads.Length; i++) foreach (var (from, to) in new[] { (i, i + 1), (i + 1, i) }) Require(Game.ReviseHabitat(new(++map, "connect", "p" + from, "p" + to, roads[i])), "Setup: a road.");
            Game.BindActor(new(who, who, "person")); Game.AddNeed(new(who, "strength", strength)); Game.AddNeed(new(who, "use", 100)); if (bread) Game.AddNeed(new(who, "food", 40)); Game.EnrollActor(new(who, "p" + home));
        }

        /// <summary>They've been everywhere and are at home again.</summary>
        internal void LookAround(int? upTo = null)
        {
            for (int i = 0; i <= roads.Length; i++) { Game.DefineResource(new("view" + i, 90_000)); Game.DefineAction(new("look" + i, 1, "view" + i, 1, 1, [new("use", 1)])); Game.SupplyTarget(new("view" + i, "view" + i, 90_000, 1)); Require(Game.ReviseHabitat(new(++map, "attach", "p" + i, "view" + i)), "Setup: a view."); }
            for (int i = 0; i <= (upTo ?? roads.Length); i++) { Require(Game.SetCommitment(new(who, "look" + i, "guild", 1, "look" + i, Now, Now + 60, 90, "view" + i)), "Setup: a look."); Tell("look" + i, "p" + i, "view" + i); To(Now + 60); }
            Did.Clear(); Require(Place == home, $"Setup: {who} is at home again, not at {Place}.");
        }

        internal void Tell(string goal, string place, string target) => Require(Game.ReportDirection(new(who, goal, 1, 1, Now, Now + 200, place, target, "town", "reported")), "Setup: a tip.");

        internal void To(long until)
        {
            while (Now < until)
            {
                long next = Now + 1; bool caught;
                do { var done = Game.AdvanceAutonomy(new(next, 512, ++batch)); caught = done.CaughtUp; Did.AddRange(done.Events.Where(e => e.Kind == "completed" && e.Step?.ActionId?.StartsWith("do-", StringComparison.Ordinal) == true).Select(e => (e.Step!.ActionId![3..], e.Tick))); } while (!caught);
            }
        }

        internal string Promise(string work, long from, long until, int importance = 50, bool anywhere = false) { string goal = $"g{++promises}-{work}"; Require(Game.SetCommitment(new(who, goal, "guild", 1, "do-" + work, from, until, importance, anywhere ? null : work)), $"Setup: {work}."); return goal; }
        internal string Place => Game.ReadAutonomy(new(who)).Actor!.Place;
        internal string What => string.Join(" ", Did.Select(d => d.Did));
        public void Dispose() => Game.Dispose();
    }

    // One chore is right here and has lots of time left. The other one is five ticks away and ends soon. If they did the near one first, they'd be too late for it.
    private static void TheFarOneFirst()
    {
        foreach (int until in new[] { 119, 121, 122, 123, 130 }) foreach (int importance in new[] { 40, 50, 60 }) foreach (var (near, far) in new[] { ("a", "b"), ("b", "a") }) foreach (bool nearFirst in new[] { false, true })
        {
            using var row = new Row([5], 0, [(near, 0, 4), (far, 1, 4)]); row.LookAround(); long now = row.Now; row.To(now + 10); now += 10;
            void Near() => row.Promise(near, now, now + 31); void Far() => row.Promise(far, now, now + until - 110, importance); if (nearFirst) { Near(); Far(); } else { Far(); Near(); }
            row.To(now + 60); bool either = until >= 123; Require(row.Did.Count == 2 && (either || row.What == $"{far} {near}"), $"The far one until {until}, importance {importance}, {far} is far, listed first {nearFirst}: {row.What}");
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

    // If they did both of them, they'd miss something later that's worth more than the far one. So they leave the far one. If it's worth less, they do the two.
    private static void WhatComesLater()
    {
        foreach (var (later, does) in new[] { (70, "near later"), (30, "far near") })
        {
            using var row = new Row([5, 5], 1, [("near", 1, 4), ("far", 2, 4), ("later", 0, 2)]); row.LookAround(); long now = row.Now; row.Promise("near", now, now + 40, 80); row.Promise("far", now, now + 9, 50); row.Promise("later", now + 12, now + 15, later); row.To(now + 60);
            Require(row.What == does, $"The later one has {later}: {row.What}");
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
