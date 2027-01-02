#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>With roofs on the way, someone who arrives under one and turns back because a gust blocks them learns from the storm (#656).</summary>
internal static class StormRoofTurnBackContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class Scene : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly bool host;
        private int revision;

        internal EngineSession Game { get; private set; }
        internal List<LifeEvent> Log { get; } = [];
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Mind => Game.ReadAutonomy(new(Me)).Actor!;
        internal int Level(string need) => Game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == need).Level;
        internal long? Done(string id) => Mind.Goals!.Single(g => g.Rule.GoalId == id).Fulfilled;
        internal int Meals => Log.Count(e => e.ActorId == Me && e.Kind == "act" && e.Step?.ActionId == "eat");
        internal int Walks => Log.Count(e => e.ActorId == Me && e.Kind == "arrived");
        internal int WalksAfter(long tick) => Log.Count(e => e.ActorId == Me && e.Kind == "arrived" && e.Tick >= tick);

        internal Scene(string slot, string roads, string pantries = "barn", string execution = "sim", string? encoding = null, string more = "", int decay = 1, int retention = 5_000)
        {
            (this.slot, host) = (slot, execution == "host");
            manifest = new(1, "roof-storm", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"])
            {
                CheckpointEncoding = encoding
            };
            var ways = roads.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(road =>
            {
                string[] parts = road.Split(':', '-', '>');
                var edge = (From: parts[0], To: parts[1], Ticks: int.Parse(parts[2]));
                return road.Contains('>') ? new[] { edge } : [edge, (edge.To, edge.From, edge.Ticks)];
            }).ToArray();
            string[] places = [.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            string[] stocked = pantries.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] extras = more.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay));
            Game.DefineNeed(new("faith", 100, 0));
            Game.DefineNeed(new("pay", 100, 0));
            foreach (string res in new[] { "sign", "shift", "bread", "altar" })
                Game.DefineResource(new(res, 100_000));
            Game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            Game.DefineAction(new("work", 1, "shift", 1, 2, [new("pay", 1)]));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            Game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 60)]));

            foreach (string place in places)
            {
                Game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                Game.SupplyTarget(new("desk-" + place, "shift", 90_000, 1));
                if (stocked.Contains(place))
                    Game.SupplyTarget(new("bread-" + place, "bread", 90_000, 1));
            }
            foreach (string target in extras)
                Game.SupplyTarget(new(target, target.Split('-')[0], 90_000, 1));

            Game.SetupAutonomy(new([.. places.Select(p => new Site(p,
                [.. ways.Where(w => w.From == p).Select(w => w.To)],
                ["see-" + p, "desk-" + p, .. stocked.Contains(p) ? new[] { "bread-" + p } : [], .. extras.Where(t => t.EndsWith("-" + p, StringComparison.Ordinal))]))],
                Execution: execution, Retention: retention));
            foreach (var (from, to, ticks) in ways.Where(w => w.Ticks > 1))
                Revise("connect", from, to, ticks);
            Game.BindActor(new(Me, Me, "person"));
            Game.AddNeed(new(Me, "pay", 100));
            Game.AddNeed(new(Me, "food", 100));
            Game.AddNeed(new(Me, "faith", 100));
            Game.EnrollActor(new(Me, "home"));
        }

        internal void Revise(string kind, string site, string? other = null, int ticks = 1) =>
            Require(Game.ReviseHabitat(other == null ? new(++revision, kind, site) : new(++revision, kind, site, other, ticks)), $"Setup: revise {kind} {site}.");

        internal void Commit(string id, int importance, string place, string action = "look", int ticks = 5_000)
        {
            string target = (action == "look" ? "see-" : "desk-") + place;
            Require(Game.SetCommitment(new(Me, id, "guild", 1, action, Now, Now + ticks, importance, target)), $"Setup: commit {id}.");
            Require(Game.ReportDirection(new(Me, id, 1, 1, Now, Now + ticks + 1_000, place, target, "guild", "observed")), $"Setup: direction {id}.");
        }

        internal void Learn(params string[] places)
        {
            foreach (string place in places)
            {
                string id = $"see-{place}-{Now}";
                Commit(id, 100, place);
                for (int i = 0; i < 600 && Done(id) == null; i++) To(Now + 1);
                Require(Mind.Sightings.Any(s => s.SiteId == place), $"Setup: never saw {place}.");
            }
            for (int i = 0; i < 300 && Mind is not { Place: "home", Step: null }; i++) To(Now + 1);
            Require(Mind is { Place: "home", Step: null }, "Setup: failed to return home.");
            int fillFood = 100 - Level("food");
            if (fillFood != 0) Delta("food", fillFood);
            int fillFaith = 100 - Level("faith");
            if (fillFaith != 0) Delta("faith", fillFaith);
            Log.Clear();
        }

        internal void Delta(string need, int amount) =>
            Require(Game.ReportNeedDelta(new("roof-storm", $"d-{need}-{Now}", Me, need, amount, Now, "host", "adjust")), $"Setup: delta {need}.");

        internal void Gust(int severity, ref int hazRev) =>
            Require(Game.ReportHazard(new("storm", "global", severity, "rain", Now, Now + 1_000, ++hazRev, "watch")), $"Setup: gust {severity}.");

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        internal void To(long until, int reopenEvery = 0)
        {
            while (Now < until)
            {
                long next = Now + 1;
                bool caughtUp;
                do
                {
                    var res = Game.AdvanceAutonomy(new(next, 512, Game.ReadAutonomy(new()).Batch + 1));
                    Log.AddRange(res.Events);
                    caughtUp = res.CaughtUp;
                    if (!host || Mind is not { Waiting: true, Step: { } step } m) continue;
                    Game.RespondAutonomy(new(Me, step.Token, true)
                    {
                        Work = step.Work is not { } work ? null : new(work.OrderId, work.SubjectId, work.Quantity, work.Output, m.Place, "guild")
                    });
                    if (step.Destination != m.Place) Log.Add(new(Me, Now, "arrived", step.Destination));
                } while (!caughtUp);
                if (reopenEvery > 0 && Now % reopenEvery == 0) Reopen();
            }
        }

        internal (int Hungry, FeltStorm? Storm) RunWeather(int ticks, (int Severity, int Ticks)[] wind, int faithEvery2 = 0, int reopenEvery = 0)
        {
            int hazRev = 0, idx = 0, hungry = 0;
            for (int i = 0, left = 0; i < ticks; i++)
            {
                if (left == 0) { Gust(wind[idx].Severity, ref hazRev); left = wind[idx].Ticks; idx = (idx + 1) % wind.Length; }
                if (faithEvery2 > 0 && i % 2 == 0 && Level("faith") > 0) Delta("faith", -faithEvery2);
                To(Now + 1, reopenEvery);
                if (Level("food") == 0) hungry++;
                left--;
            }
            return (hungry, Mind.Storm);
        }

        public void Dispose() => Game.Dispose();
    }

    private static void ExactPhaseLockedRepro(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
        foreach (bool withAltar in new[] { false, true })
        {
            using var s = new Scene(Path.Combine(directory, $"repro-{execution}-{withAltar}.sim"),
                "home-hut:4 hut-barn:2", "barn", execution, more: withAltar ? "altar-home" : "");
            s.Revise("shelter", "home");
            s.Revise("shelter", "hut");
            s.Learn("barn");
            var (hungry, storm) = s.RunWeather(800, [(80, 2), (10, 6)], faithEvery2: withAltar ? 1 : 0);
            int minMeals = execution == "host" ? 8 : 12;
            Require(storm != null && s.Meals >= minMeals && s.Walks <= 130 && hungry <= 60,
                $"Exact repro ({execution}, altar={withAltar}): expected Storm!=null, meals>={minMeals}, walks<=130, hungry<=60; got meals={s.Meals}, walks={s.Walks}, hungry={hungry}, storm={JsonSerializer.Serialize(storm)}.");
        }
    }

    private static void ReachableAndImpossibleSweeps(string directory)
    {
        int sweepIndex = 0;
        // Reachable intermediate-roof sweeps across sim and host.
        foreach (var (roads, wind, minMeals) in new[]
        {
            ("home-hut:4 hut-barn:2", new[] { (80, 2), (10, 6) }, 8),
            ("home-hut:3 hut-barn:2", [(80, 2), (10, 4)], 8),
            ("home-hut:2 hut-barn:2", [(80, 4), (10, 4)], 8),
            ("home-hut1:2 hut1-hut2:2 hut2-barn:2", [(80, 2), (10, 6)], 10)
        })
        foreach (string execution in new[] { "sim", "host" })
        {
            using var s = new Scene(Path.Combine(directory, $"sweep-{++sweepIndex}-{execution}.sim"), roads, "barn", execution);
            s.Revise("shelter", "home");
            if (roads.Contains("hut1", StringComparison.Ordinal)) { s.Revise("shelter", "hut1"); s.Revise("shelter", "hut2"); }
            else s.Revise("shelter", "hut");
            s.Learn("barn");
            var (_, storm) = s.RunWeather(800, wind);
            int goalMeals = execution == "host" ? Math.Max(6, minMeals * 2 / 3) : minMeals;
            Require(storm != null && s.Meals >= goalMeals,
                $"Reachable sweep ({roads}, {execution}): expected Storm!=null and meals>={goalMeals}, got meals={s.Meals}, walks={s.Walks}, storm={JsonSerializer.Serialize(storm)}.");
        }

        // Impossible calm durations: actor must learn failure (Losses > 0) and stop endless walks from home.
        int impossibleIndex = 0;
        foreach (var (roads, wind) in new[]
        {
            ("home-hut:4 hut-barn:3", new[] { (80, 4), (10, 2) }),
            ("home-hut:4 hut-barn:2", [(80, 4), (10, 1)])
        })
        {
            using var s = new Scene(Path.Combine(directory, $"impossible-{++impossibleIndex}.sim"), roads, "barn", "sim");
            s.Revise("shelter", "home");
            s.Revise("shelter", "hut");
            s.Learn("barn");
            long start = s.Now;
            var (_, storm) = s.RunWeather(800, wind);
            int lateWalks = s.WalksAfter(start + 400);
            Require(storm is { Losses: > 0 } && lateWalks <= 12,
                $"Impossible sweep ({roads}): expected Storm.Losses>0 and lateWalks<=12, got meals={s.Meals}, lateWalks={lateWalks}, storm={JsonSerializer.Serialize(storm)}.");
        }
    }

    private static void NegativeControls(string directory)
    {
        static long WalkToHut(Scene s, string label, string? target = null)
        {
            for (int i = 0; i < 40 && s.Mind.Step?.Destination != "hut"; i++) s.To(s.Now + 1);
            Require(s.Mind.Step is { Destination: "hut" } step && (target == null || step.TargetId == target),
                $"Setup ({label}): expected walk to hut{(target == null ? "" : $" for {target}")}, got {JsonSerializer.Serialize(s.Mind.Step)}.");
            long arrive = s.Mind.Step!.DueTick;
            s.To(arrive - 1);
            return arrive;
        }

        // (a) Fed mid-walk before arriving at hut during gust -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-fed.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, "a");
            s.Delta("food", 100 - s.Level("food"));
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (a) fed mid-walk: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (b) Fire at barn mid-walk: severity 95 (>80, score 19_000 > 16_000), severity 50 (<=80, score 10_000 >= 3_598 — catches M2-DropSiteDangerGuard) -> Storm must stay null;
        // paired severity 10 (score 2_000 < 3_598) wouldn't block bread-barn on its own, so gust 80 (score 16_000) still teaches the storm.
        foreach (var (fireSev, shouldLearn) in new[] { (95, false), (50, false), (10, true) })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-fire-{fireSev}.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, $"b-{fireSev}");
            Require(s.Game.ReportHazard(new("fire", "site", fireSev, "fire", s.Now, null, 1, "watch", ["barn"])), $"Setup (b-{fireSev}): fire.");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == shouldLearn,
                $"Negative (b-{fireSev}) fire at barn: expected place=home & storm={(shouldLearn ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (c) Commitment called off mid-walk -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-commit.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev);
            s.Commit("job", 50, "barn", action: "work");
            long arrive = WalkToHut(s, "c");
            Require(s.Game.SetCommitment(s.Mind.Goals!.Single(g => g.Rule.GoalId == "job").Rule with { Revision = 2, Active = false }), "Setup (c): cancel commitment.");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (c) cancelled commitment: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (d) Order facility closed mid-walk, then returned from hut -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-order.sim"), "home-hut:4 hut-barn:2", "barn", execution: "host", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            s.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, []));
            Require(s.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "barn", "guild", s.Now + 4_000, Importance: 50)), "Setup (d): order.");
            int rev = 0; s.Gust(10, ref rev);
            long arrive = WalkToHut(s, "d");
            s.Game.ReportFacility(new(Me, "barn", "guild", 2, s.Now, false, false, []));
            s.Gust(80, ref rev);
            s.To(arrive);
            Require(s.Mind.Place == "hut" && s.Mind.Step == null && s.Mind.Storm == null,
                $"Negative (d) closed facility wait at hut: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
            var order = s.Game.OrderStatus(new("coat"));
            Require(s.Game.ReturnOrder(new("coat", Me, "guild", order.Assignment, "hut", "coat", 1, "torn", order.DepositRevision)), "Setup (d): return order.");
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (d) closed facility returned: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (e) Empty local target AT hut in steady rain 10 (catches M4-DropLocalEmptyTargetGuard) -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-empty-local.sim"), "home-hut:4 hut-barn:2", "hut", decay: 0, more: "altar-barn"))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("hut", "barn");
            int rev = 0; s.Gust(10, ref rev);
            s.Delta("faith", -30);
            s.Delta("food", -30);
            long arrive = WalkToHut(s, "e", "bread-hut");
            Require(s.Game.ReconcileTarget(new("roof-storm", "bread-hut", 0, 1, s.Now, "host", "empty")), "Setup (e): empty bread-hut.");
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (e) empty local target: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (f) More urgent alternative at home (catches M3-DropWorthComparisonGuard) -> Storm must stay null.
        // (g) Paired positive control with minor alternative at home -> Storm != null.
        foreach (bool moreUrgent in new[] { true, false })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-worth-{moreUrgent}.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0, more: "altar-home");
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev);
            s.Delta("food", -60);
            s.Delta("faith", -20);
            long arrive = WalkToHut(s, "f/g", "bread-barn");
            s.Delta("faith", moreUrgent ? -80 : -20);
            s.Gust(80, ref rev);
            s.To(arrive);
            Require(s.Mind.Place == "hut" && s.Mind.Step?.TargetId == "altar-home", $"Setup (f/g): expected step back to altar-home, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}.");
            Require((s.Mind.Storm == null) == moreUrgent,
                $"Worth control (moreUrgent={moreUrgent}): expected Storm{(moreUrgent ? "==null" : "!=null")}, got {JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (h) Forward sheltered step closer to blocked goal (catches M5-DropStepBackGuard) -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-forward.sim"), "home-hut:2 hut-barn:2 hut-shed:1 shed-barn:1", "barn", decay: 0, more: "altar-shed"))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "shed"); s.Learn("hut", "shed", "barn");
            int rev = 0; s.Gust(10, ref rev);
            s.Delta("food", -60);
            s.Delta("faith", -40);
            long arrive = WalkToHut(s, "h", "bread-barn");
            s.Gust(80, ref rev);
            s.To(arrive);
            Require(s.Mind.Place == "hut" && s.Mind.Step?.Destination == "shed" && s.Mind.Storm == null,
                $"Negative (h) forward step to shed: expected shed & Storm==null, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (i) Future commitment evaluated via Ahead during return (catches M6-DropStormProbeGuard) -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-ahead-probe.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            Require(s.Game.SetCommitment(new(Me, "job2", "guild", 1, "work", s.Now + 100, s.Now + 5_000, 100, "desk-barn")), "Setup (i): future job2.");
            long arrive = WalkToHut(s, "i");
            s.Delta("food", 100 - s.Level("food"));
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (i) future Ahead probe: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (j) Future direction evaluated via Investigate during return (catches M7-DropObserveStormGuard) -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-investigate-future.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("hut");
            int rev = 0; s.Gust(10, ref rev);
            s.Commit("job1", 50, "barn", action: "work");
            Require(s.Game.SetCommitment(new(Me, "job2", "guild", 1, "work", s.Now + 100, s.Now + 5_000, 100, "desk-barn")), "Setup (j): future job2.");
            Require(s.Game.ReportDirection(new(Me, "job2", 1, 1, s.Now, s.Now + 5_000, "barn", "desk-barn", "guild", "observed")), "Setup (j): future job2 dir.");
            long arrive = WalkToHut(s, "j");
            Require(s.Game.SetCommitment(s.Mind.Goals!.Single(g => g.Rule.GoalId == "job1").Rule with { Revision = 2, Active = false }), "Setup (j): cancel job1.");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (j) future Investigate lead: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (k) 3-hop deliberation plan with middle-hop fire at depot (not destination barn; catches M8-DropDeliberationSiteDanger).
        MultiHopSiteHazardControl(directory);

        // (l) Unclaimed open shortage ticket at barn probed while fed actor returns via hut -> Storm must stay null.
        using (var s = new Scene(Path.Combine(directory, "neg-shortage-unclaimed.sim"), "home-hut:4 hut-barn:2", "barn", execution: "host", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            s.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, []));
            Require(s.Game.PostShortageOrder(new("t1", "ord1", "coat", 1, "torn", "mending", 1, "whole", "barn", "guild", s.Now + 4_000, Importance: 50)), "Setup (l): shortage.");
            int rev = 0; s.Gust(10, ref rev);
            s.Delta("food", -100);
            long arrive = WalkToHut(s, "l", "bread-barn");
            s.Delta("food", 100 - s.Level("food"));
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (l) unclaimed shortage probe: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (m) Multi-step order lookahead Done() must not write keptByStorm while actor continues home to eat (catches M9-EagerOrderStormNote).
        using (var s = new Scene(Path.Combine(directory, "neg-done-probe.sim"), "home-hut:2 hut-shed:2 shed-barn:1", "home", execution: "host", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "shed"); s.Learn("hut", "shed", "barn");
            long laterStart = s.Now + 30;
            s.Game.DefineProcedure(new("mending", 1, [new("cut", "raw", "half", 1, Tool: "shears"), new("sew", "half", "whole", 1, Tool: "loom", Start: laterStart)]));
            s.Commit("go-shed", 100, "shed");
            for (int i = 0; i < 40 && !(s.Mind.Place == "shed" && s.Done("go-shed") != null && s.Mind.Step == null); i++) s.To(s.Now + 1);
            Require(s.Mind is { Place: "shed", Step: null } && s.Done("go-shed") != null, "Setup (m): failed to settle at shed.");
            s.Game.ReportFacility(new(Me, "shed", "guild", 1, s.Now, false, false, ["shears"]));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, ["loom"]));
            Require(s.Game.OpenOrder(new("coat", Me, "coat", 1, "raw", "mending", 1, "whole", "barn", "guild", s.Now + 4_000, Importance: 50)), "Setup (m): order.");
            int rev = 0; s.Gust(10, ref rev);
            s.Delta("food", -60);
            long arrive = WalkToHut(s, "m", "bread-home");
            s.Game.ReportFacility(new(Me, "shed", "guild", 2, s.Now, true, true, ["shears"]));
            s.Gust(80, ref rev);
            s.To(arrive + 1);
            Require(s.Mind.Place == "hut" && s.Mind.Step is { Destination: "home", TargetId: "bread-home" } && s.Mind.Storm == null,
                $"Negative (m) Done() order lookahead at hut: expected step to bread-home & Storm==null, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
            for (int i = 0; i < 6 && s.Meals < 1; i++) s.To(s.Now + 1);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null && s.Meals >= 1,
                $"Negative (m) Done() order lookahead after meal: expected place=home, Storm==null, Meals>=1; got place={s.Mind.Place}, meals={s.Meals}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (n) Ineligible borrowed-asset return site (accepting=false) vs eligible (accepting=true) in FindAssetReturn (catches M8-EagerAssetReturnStormNote).
        foreach (bool accepting in new[] { false, true })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-asset-accepting-{accepting}.sim"), "home-hut:4 hut-barn:2", "barn", execution: "host", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            s.Game.BindActor(new("house", "house", "institution"));
            s.Game.BindActor(new("clerk", "clerk", "person"));
            s.Game.AddNeed(new("clerk", "pay", 100));
            s.Game.EnrollActor(new("clerk", "barn"));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, accepting, []));
            Require(s.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", s.Now, "home", "good", s.Now + 1,
                [new AssetReturnSite("barn")], ["clerk"], Importance: 50)), $"Setup (n-{accepting}): borrow asset.");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -100);
            long arrive = WalkToHut(s, $"n-{accepting}", "bread-barn");
            s.Delta("food", 100 - s.Level("food"));
            s.Gust(80, ref rev);
            s.To(arrive + 12);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == accepting,
                $"Control (n-{accepting}) asset return accepting={accepting}: expected place=home & storm={(accepting ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (o) Order step whose target is known out of stock at barn does not write keptByStorm (catches M9-EagerOrderStormNote).
        using (var s = new Scene(Path.Combine(directory, "neg-order-empty-stock.sim"), "home-hut:4 hut-barn:2", "barn", execution: "host", decay: 0, more: "altar-home"))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut");
            Require(s.Game.ReconcileTarget(new("roof-storm", "desk-barn", 0, 1, s.Now, "host", "empty")), "Setup (o): empty desk-barn.");
            s.Learn("barn");
            s.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, Resource: "shift", Units: 1)]));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, []));
            Require(s.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "barn", "guild", s.Now + 4_000, Importance: 50)), "Setup (o): order.");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, "o", "bread-barn");
            s.Delta("food", 100 - s.Level("food"));
            s.Delta("faith", -40);
            s.Gust(80, ref rev);
            s.To(arrive + 1);
            Require(s.Mind.Place == "hut" && s.Mind.Step is { Destination: "home", TargetId: "altar-home" } && s.Mind.Storm == null,
                $"Negative (o) empty-stock order at hut: expected altar-home & Storm==null, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
            s.To(arrive + 5);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (o) empty-stock order after return: got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (p) Lower-rate Deliberation chain beaten by fast altar-home does not write keptByStorm (catches M10-EagerDeliberationStormNote).
        LowerRateDeliberationControl(directory);

        // (q) Tight-window vs slack-window boundary in Commitments.Ahead (catches M11-DropTightWindowCheck).
        using (var s = new Scene(Path.Combine(directory, "neg-ahead-slack.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, "q-slack");
            Require(s.Game.SetCommitment(new(Me, "job-slack", "guild", 1, "work", arrive + 2, arrive + 20, 50, "desk-barn")), "Setup (q-slack): job.");
            s.Delta("food", 100 - s.Level("food"));
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm == null, $"Negative (q-slack): got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }
        using (var s = new Scene(Path.Combine(directory, "pos-ahead-tight.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev);
            long t0 = s.Now;
            Require(s.Game.SetCommitment(new(Me, "job-tight", "guild", 1, "work", t0 + 6, t0 + 8, 50, "desk-barn")), "Setup (q-tight): job.");
            long arrive = WalkToHut(s, "q-tight");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && s.Mind.Storm != null, $"Positive (q-tight): expected place=home & Storm!=null, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (r) Single multi-hop Route transiting an intermediate fire site at mid (not destination barn; catches M12a-DropWeightedRouteSiteDanger).
        foreach (var (fireSev, shouldLearn) in new[] { (50, false), (10, true) })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-route-mid-fire-{fireSev}.sim"), "home-hut:4 hut-mid:1 mid-barn:1", "barn", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("hut", "mid", "barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, $"r-{fireSev}", "bread-barn");
            Require(s.Game.ReportHazard(new("fire", "site", fireSev, "fire", s.Now, null, 1, "watch", ["mid"])), $"Setup (r-{fireSev}): fire at mid.");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == shouldLearn,
                $"Control (r-{fireSev}) intermediate-hop fire: expected place=home & storm={(shouldLearn ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (r-alt) Alternate Pareto route from AllWays transiting intermediate fire at mid while liked route has worse fire at fast (catches M12b-DropAllWaysSiteDanger).
        foreach (var (fireSev, shouldLearn) in new[] { (50, false), (10, true) })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-allways-mid-fire-{fireSev}.sim"),
                "home-hut:4 hut-fast:1 fast-barn:1 hut-a:1 a-mid:1 mid-barn:1", "barn", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("hut", "fast", "a", "mid", "barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, $"r-alt-{fireSev}", "bread-barn");
            Require(s.Game.ReportHazard(new("fire-fast", "site", 95, "fire", s.Now, null, 1, "watch", ["fast"])), $"Setup (r-alt-{fireSev}): fire at fast.");
            Require(s.Game.ReportHazard(new("fire-mid", "site", fireSev, "fire", s.Now, null, 1, "watch", ["mid"])), $"Setup (r-alt-{fireSev}): fire at mid.");
            s.Gust(80, ref rev);
            s.To(arrive + 8);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == shouldLearn,
                $"Control (r-alt-{fireSev}) AllWays intermediate-hop fire: expected place=home & storm={(shouldLearn ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (s) Sheltered sustained activity across an open road suppressed by a higher-importance order (Importance 1 vs 50) vs unsuppressed (Importance 60 vs 50; catches M13-EagerSustainedStormNote).
        foreach (int susImp in new[] { 1, 60 })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-sus-suppressed-{susImp}.sim"), "home-hut:4 hut-mid:1 mid-barn:1", "barn", execution: "host", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "barn"); s.Learn("hut", "mid", "barn");
            s.Game.DefineSustainedActivity(new("nap", 1, "barn", 1, 1, 10, [new("faith", 60)], Importance: susImp));
            s.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            s.Game.ReportFacility(new(Me, "home", "guild", 1, s.Now, true, true, []));
            Require(s.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "home", "guild", s.Now + 4_000, Importance: 50)), $"Setup (s-{susImp}): order.");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -100);
            long arrive = WalkToHut(s, $"s-{susImp}", "bread-barn");
            s.Delta("food", 100 - s.Level("food"));
            s.Delta("faith", -100);
            s.Gust(80, ref rev);
            s.To(arrive + 1);
            bool shouldLearn = susImp > 50;
            Require(s.Mind.Place == "hut" && s.Mind.Step?.Destination == "home" && (s.Mind.Storm != null) == shouldLearn,
                $"Control (s-{susImp}) sustained suppression: expected step to home & storm={(shouldLearn ? "non-null" : "null")}, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (t) Sheltered alternate commitment route in Arbitrate does not write keptByStorm even when shorter open route had higher distance-adjusted score and fromNext > fromHere (catches M14-EagerArbitrateStormNote).
        using (var s = new Scene(Path.Combine(directory, "neg-arbitrate-alt.sim"),
            "home-hut:4 hut-mid:1 mid-barn:1 hut>alley:1 alley-f2:1 f2-f3:1 f3-barn:1", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "alley");
            s.Revise("shelter", "f2"); s.Revise("shelter", "f3"); s.Revise("shelter", "barn");
            s.Learn("hut", "mid", "alley", "f2", "f3", "barn");
            int rev = 0; s.Gust(10, ref rev);
            s.Commit("arb-detour", 100, "barn", "work", ticks: 200);
            long arrive = WalkToHut(s, "t", "desk-barn");
            Require(s.Game.ReportHazard(new("fire", "site", 40, "fire", s.Now, null, 1, "watch", ["alley", "f2", "f3"])), "Setup (t): fire at alley/f2/f3.");
            s.Gust(80, ref rev);
            s.To(arrive + 10);
            Require(s.Done("arb-detour") != null && s.Mind.Storm == null,
                $"Negative (t) sheltered Arbitrate detour: expected fulfilled & Storm==null, got fulfilled={s.Done("arb-detour")}, place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (u) waitingNeed holding back a storm-blocked borrowed asset return must not write keptByStorm when actor returns home (catches M15-EagerHeldAssetStormNote).
        foreach (bool heldBack in new[] { true, false })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-asset-waitingneed-{heldBack}.sim"),
                "home-hut:4 hut-barn:2 hut-far:3", "barn far", execution: "host", decay: 0);
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "far");
            s.Learn("hut", "barn", "far");
            s.Game.BindActor(new("house", "house", "institution"));
            s.Game.BindActor(new("clerk", "clerk", "person"));
            s.Game.AddNeed(new("clerk", "pay", 100));
            s.Game.EnrollActor(new("clerk", "barn"));
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, []));
            Require(s.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", s.Now, "home", "good", s.Now + 1,
                [new AssetReturnSite("barn")], ["clerk"], Importance: 50)), $"Setup (u-{heldBack}): borrow asset.");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -90);
            long arrive = WalkToHut(s, $"u-{heldBack}", "bread-barn");
            if (!heldBack) s.Delta("food", 100 - s.Level("food"));
            Require(s.Game.SetCommitment(new(Me, "job-home", "guild", 1, "work", arrive + 7, arrive + 9, 100, "desk-home")), $"Setup (u-{heldBack}): home commitment.");
            Require(s.Game.ReportDirection(new(Me, "job-home", 1, 1, s.Now, arrive + 1_000, "home", "desk-home", "guild", "observed")), $"Setup (u-{heldBack}): home dir.");
            s.Gust(80, ref rev);
            s.To(arrive + 6);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == !heldBack,
                $"Control (u-{heldBack}) waitingNeed asset holdback: expected place=home & storm={(!heldBack ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (v) Higher-worth commitment at home evaluated in Arbitrate after Search writes keptByStorm for storm-blocked bread-barn (catches M3-DropWorthGuard).
        using (var s = new Scene(Path.Combine(directory, "neg-worth-post-search.sim"), "home-hut:4 hut-barn:2", "barn", decay: 0))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -60);
            long arrive = WalkToHut(s, "v", "bread-barn");
            s.Commit("urgent-home", 50, "home", action: "work", ticks: 200);
            s.Gust(80, ref rev);
            s.To(arrive);
            Require(s.Mind.Place == "hut" && s.Mind.Step is { Destination: "home", TargetId: "desk-home" } && s.Mind.Storm == null,
                $"Negative (v) post-Search higher-worth commitment: expected step to desk-home & Storm==null, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (w) waitingNeed holding back a storm-blocked deposited order must not write keptByStorm when actor returns home (catches M17-EagerHeldOrderStormNote).
        foreach (bool heldBack in new[] { true, false })
        {
            using var s = new Scene(Path.Combine(directory, $"neg-order-waitingneed-{heldBack}.sim"),
                "home-hut:4 hut-barn:2 hut-far:3", "barn far", execution: "host", decay: 0, more: "altar-home");
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Revise("shelter", "far");
            s.Learn("hut", "barn", "far");
            s.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            s.Commit("go-barn", 100, "barn");
            for (int i = 0; i < 60 && !(s.Mind.Place == "barn" && s.Done("go-barn") != null && s.Mind.Step == null); i++) s.To(s.Now + 1);
            Require(s.Mind is { Place: "barn", Step: null } && s.Done("go-barn") != null, $"Setup (w-{heldBack}): settle at barn.");
            s.Game.ReportFacility(new(Me, "barn", "guild", 1, s.Now, true, true, []));
            Require(s.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "barn", "guild", s.Now + 4_000, Importance: 50)), $"Setup (w-{heldBack}): order.");
            var coat = s.Game.OrderStatus(new("coat"));
            Require(s.Game.DepositOrder(new("coat", Me, "coat", 1, "torn", "barn", "guild", coat.Assignment, 1, s.Now, s.Now, 1)), $"Setup (w-{heldBack}): deposit.");
            s.Commit("back-home", 100, "home");
            for (int i = 0; i < 60 && !(s.Mind.Place == "home" && s.Done("back-home") != null && s.Mind.Step == null); i++) s.To(s.Now + 1);
            Require(s.Mind is { Place: "home", Step: null } && s.Done("back-home") != null, $"Setup (w-{heldBack}): settle at home.");
            s.Delta("food", -90);
            Require(s.Game.ReportPickup(new("coat", Me, "coat", 1, "torn", "barn", "guild", coat.Assignment, 1, 1, s.Now, 1, "ready")), $"Setup (w-{heldBack}): pickup ready.");
            int rev = 0; s.Gust(10, ref rev);
            long arrive = WalkToHut(s, $"w-{heldBack}", "bread-barn");
            if (!heldBack) s.Delta("food", 100 - s.Level("food"));
            s.Delta("faith", -55);
            Require(s.Game.SetCommitment(new(Me, "job-home", "guild", 1, "work", arrive + 7, arrive + 9, 100, "desk-home")), $"Setup (w-{heldBack}): home commitment.");
            Require(s.Game.ReportDirection(new(Me, "job-home", 1, 1, s.Now, arrive + 1_000, "home", "desk-home", "guild", "observed")), $"Setup (w-{heldBack}): home dir.");
            s.Gust(80, ref rev);
            s.To(arrive + 6);
            Require(s.Mind.Place == "home" && (s.Mind.Storm != null) == !heldBack,
                $"Control (w-{heldBack}) waitingNeed order holdback: expected place=home & storm={(!heldBack ? "non-null" : "null")}, got place={s.Mind.Place}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (x) Fast home plan beating a slow storm-blocked barn option by Gain / Time in Extend must not write keptByStorm (catches M18-RawSearchBeforeExtend).
        using (var s = new Scene(Path.Combine(directory, "neg-search-before-extend.sim"), "home-hut:2 hut-barn:8", "barn", decay: 0, more: "altar-home"))
        {
            s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
            Require(s.Game.SetAmbition(new(Me, "food", 1, s.Now + 500, Importance: 1, Depth: 4, Budget: 128) { Rivals = [] }), "Setup (x): ambition.");
            int rev = 0; s.Gust(10, ref rev); s.Delta("food", -65);
            long arrive = WalkToHut(s, "x", "bread-barn");
            s.Delta("faith", -55);
            s.Gust(80, ref rev);
            s.To(arrive);
            Require(s.Mind.Place == "hut" && s.Mind.Step is { Destination: "home", TargetId: "altar-home" } && s.Mind.Storm == null,
                $"Negative (x) Extend rate beats raw Search gain: expected step to altar-home & Storm==null, got place={s.Mind.Place}, step={JsonSerializer.Serialize(s.Mind.Step)}, storm={JsonSerializer.Serialize(s.Mind.Storm)}.");
        }

        // (y) Satisfied project early exit in Extend respects Search fallback.Value floor via FlushSearchRaw (catches M19-DropFlushSearchRawFloor).
        SatisfiedProjectEarlyExitControl(directory);

        // (z) Recovery early exit checks full available urgent recoveries via PreemptedByUrgent (catches M20-DropRecoveryUrgentPreempt).
        RecoveryEarlyExitUrgentControl(directory);

        // (za) Pareto-undominated tripBlocked way checked with route-specific time under PreemptedByUrgent (catches M21-TripBlockedParetoUrgent).
        TripBlockedParetoUrgentControl(directory);

        // (zb) FlushBlocked checks PreemptedByUrgent under projects even when urgent did not run on best/fallback (catches M22a/M22b).
        FlushBlockedNonUrgentControl(directory);
    }

    private static void FlushBlockedNonUrgentControl(string directory)
    {
        foreach (bool gust in new[] { false, true })
        {
            var manifest = new HostManifest(1, "roof-storm-flush-nonurgent", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
            using var game = EngineSession.Connect(manifest, Path.Combine(directory, $"neg-flush-nonurgent-{(gust ? "gust" : "calm")}.sim"));
            game.DefineNeed(new("pay", 100, 0));
            game.DefineNeed(new("food", 100, 1));
            game.DefineNeed(new("faith", 100, 0));
            foreach (string res in new[] { "sign", "snack", "feast" })
                game.DefineResource(new(res, 100_000));
            game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 10)]));
            game.DefineAction(new("celebrate", 1, "feast", 1, 1, [new("faith", 30)]));

            var ways = new[]
            {
                ("home", "hut", 2),
                ("hut", "stop1", 1), ("stop1", "barn", 1),
                ("hut", "u1", 2), ("u1", "u2", 1), ("u2", "barn", 1)
            }.SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
            string[] places = ["barn", "home", "hut", "stop1", "u1", "u2"];
            foreach (string place in places)
            {
                game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                if (place == "home") game.SupplyTarget(new("snack-home", "snack", 90_000, 1));
                if (place == "barn") game.SupplyTarget(new("feast-barn", "feast", 90_000, 1));
            }
            game.SetupAutonomy(new([.. places.Select(p => new Site(p,
                [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
                new[] { "see-" + p, p switch { "home" => "snack-home", "barn" => "feast-barn", _ => "" } }.Where(t => t != "").ToArray()))],
                Retention: 5_000));
            int rev = 0, hazRev = 0;
            foreach (string sName in new[] { "home", "hut", "stop1", "barn" })
                Require(game.ReviseHabitat(new(++rev, "shelter", sName)), $"Setup (zb): shelter {sName}.");
            foreach (var (a, b, d) in new[] { ("home", "hut", 2), ("hut", "stop1", 1), ("stop1", "barn", 1), ("hut", "u1", 2), ("u1", "u2", 1), ("u2", "barn", 1) })
            {
                Require(game.ReviseHabitat(new(++rev, "connect", a, b, d)), $"Setup (zb): {a}-{b}.");
                Require(game.ReviseHabitat(new(++rev, "connect", b, a, d)), $"Setup (zb): {b}-{a}.");
            }
            game.BindActor(new(Me, Me, "person"));
            game.AddNeed(new(Me, "pay", 100));
            game.AddNeed(new(Me, "food", 100));
            game.AddNeed(new(Me, "faith", 100));
            game.EnrollActor(new(Me, "home"));

            long Now() => game.ReadAutonomy(new()).Tick;
            Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
            int FoodLevel() => game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == "food").Level;
            void Step(long until)
            {
                while (Now() < until)
                    game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
            }
            foreach (string place in new[] { "hut", "stop1", "u1", "u2", "barn" })
            {
                string id = $"see-{place}";
                Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (zb): commit {id}.");
                Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (zb): dir {id}.");
                for (int i = 0; i < 80 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
            }
            for (int i = 0; i < 80 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
            Require(Mind() is { Place: "home", Step: null }, "Setup (zb): failed to return home.");

            int fillFood = 100 - FoodLevel();
            if (fillFood != 0) Require(game.ReportNeedDelta(new("roof-storm-flush-nonurgent", "fill-food", Me, "food", fillFood, Now(), "host", "adjust")), "Setup (zb): fill food.");
            Require(game.SetAmbition(new(Me, "faith", 1, Now() + 500, Importance: 1, Depth: 3, Budget: 128) { Rivals = [] }), "Setup (zb): ambition.");
            Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (zb): rain 10.");
            Require(game.ReportNeedDelta(new("roof-storm-flush-nonurgent", "d-faith", Me, "faith", -100, Now(), "host", "adjust")), "Setup (zb): drop faith.");
            for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
            Require(Mind().Step is { Destination: "hut", TargetId: "feast-barn" }, $"Setup (zb): expected walk to hut for feast-barn, got {JsonSerializer.Serialize(Mind().Step)}.");
            long arrive = Mind().Step!.DueTick;
            Step(arrive - 1);
            int curFood = FoodLevel();
            int foodDrop = curFood - 5;
            if (foodDrop != 0) Require(game.ReportNeedDelta(new("roof-storm-flush-nonurgent", "d-food", Me, "food", -foodDrop, Now(), "host", "adjust")), "Setup (zb): set food to 5.");
            Require(game.ReportHazard(new("fire-hut", "site", 1, "fire", Now(), null, 1, "watch", ["hut"])), "Setup (zb): fire 1 at hut.");
            Require(game.ReportHazard(new("fire-stop1", "site", 65, "fire", Now(), null, 1, "watch", ["stop1"])), "Setup (zb): fire 65 at stop1.");
            if (gust)
                Require(game.ReportHazard(new("storm", "global", 60, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (zb): gust 60.");
            Step(arrive);
            var atHut = Mind();
            Require(atHut.Place == "hut" && atHut.Step is { Destination: "home", TargetId: "snack-home" } && atHut.Storm == null,
                $"Negative (zb-{(gust ? "gust" : "calm")}) FlushBlocked non-urgent preemption: expected step to snack-home & Storm==null, got place={atHut.Place}, step={JsonSerializer.Serialize(atHut.Step)}, storm={JsonSerializer.Serialize(atHut.Storm)}.");
        }
    }

    private static void TripBlockedParetoUrgentControl(string directory)
    {
        var manifest = new HostManifest(1, "roof-storm-trip-pareto", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(directory, "neg-trip-pareto-urgent.sim"));
        game.DefineNeed(new("pay", 100, 0));
        game.DefineNeed(new("food", 100, 1));
        game.DefineNeed(new("faith", 100, 0));
        foreach (string res in new[] { "sign", "snack", "altar", "feast" })
            game.DefineResource(new(res, 100_000));
        game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
        game.DefineAction(new("nibble", 1, "snack", 1, 2, [new("food", 20)]));
        game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 30)]));
        game.DefineAction(new("celebrate", 1, "feast", 1, 1, [new("faith", 100)]));

        var ways = new[]
        {
            ("home", "hut", 2),
            ("hut", "east", 4),
            ("hut", "stop1", 1), ("stop1", "barn", 1),
            ("hut", "u1", 2), ("u1", "u2", 1), ("u2", "barn", 1)
        }.SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
        string[] places = ["barn", "east", "home", "hut", "stop1", "u1", "u2"];
        foreach (string place in places)
        {
            game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
            if (place == "home") game.SupplyTarget(new("snack-home", "snack", 90_000, 1));
            if (place == "east") game.SupplyTarget(new("altar-east", "altar", 90_000, 1));
            if (place == "barn") game.SupplyTarget(new("feast-barn", "feast", 90_000, 1));
        }
        game.SetupAutonomy(new([.. places.Select(p => new Site(p,
            [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
            new[] { "see-" + p, p switch { "home" => "snack-home", "east" => "altar-east", "barn" => "feast-barn", _ => "" } }.Where(t => t != "").ToArray()))],
            Retention: 5_000));
        int rev = 0, hazRev = 0;
        foreach (string sName in new[] { "home", "hut", "east", "stop1", "barn" })
            Require(game.ReviseHabitat(new(++rev, "shelter", sName)), $"Setup (za): shelter {sName}.");
        foreach (var (a, b, d) in new[] { ("home", "hut", 2), ("hut", "east", 4), ("hut", "stop1", 1), ("stop1", "barn", 1), ("hut", "u1", 2), ("u1", "u2", 1), ("u2", "barn", 1) })
        {
            Require(game.ReviseHabitat(new(++rev, "connect", a, b, d)), $"Setup (za): {a}-{b}.");
            Require(game.ReviseHabitat(new(++rev, "connect", b, a, d)), $"Setup (za): {b}-{a}.");
        }
        game.BindActor(new(Me, Me, "person"));
        game.AddNeed(new(Me, "pay", 100));
        game.AddNeed(new(Me, "food", 100));
        game.AddNeed(new(Me, "faith", 100));
        game.EnrollActor(new(Me, "home"));

        long Now() => game.ReadAutonomy(new()).Tick;
        Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
        int FoodLevel() => game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == "food").Level;
        void Step(long until)
        {
            while (Now() < until)
                game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
        }
        foreach (string place in new[] { "hut", "east", "stop1", "u1", "u2", "barn" })
        {
            string id = $"see-{place}";
            Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (za): commit {id}.");
            Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (za): dir {id}.");
            for (int i = 0; i < 80 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
        }
        for (int i = 0; i < 80 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
        Require(Mind() is { Place: "home", Step: null }, "Setup (za): failed to return home.");

        int fillFood = 100 - FoodLevel();
        if (fillFood != 0) Require(game.ReportNeedDelta(new("roof-storm-trip-pareto", "fill-food", Me, "food", fillFood, Now(), "host", "adjust")), "Setup (za): fill food.");
        Require(game.SetAmbition(new(Me, "faith", 1, Now() + 500, Importance: 1, Depth: 3, Budget: 11, Suggestion: "pray") { Rivals = [] }), "Setup (za): ambition.");
        Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (za): rain 10.");
        Require(game.ReportNeedDelta(new("roof-storm-trip-pareto", "d-faith", Me, "faith", -100, Now(), "host", "adjust")), "Setup (za): drop faith.");
        for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
        Require(Mind().Step is { Destination: "hut", TargetId: "feast-barn" }, $"Setup (za): expected walk to hut for feast-barn, got {JsonSerializer.Serialize(Mind().Step)}.");
        long arrive = Mind().Step!.DueTick;
        Step(arrive - 1);
        int curFood = FoodLevel();
        int foodDrop = curFood - 5;
        if (foodDrop != 0) Require(game.ReportNeedDelta(new("roof-storm-trip-pareto", "d-food", Me, "food", -foodDrop, Now(), "host", "adjust")), "Setup (za): set food to 5.");
        Require(game.ReportHazard(new("fire-hut", "site", 1, "fire", Now(), null, 1, "watch", ["hut"])), "Setup (za): fire 1 at hut.");
        Require(game.ReportHazard(new("fire-stop1", "site", 65, "fire", Now(), null, 1, "watch", ["stop1"])), "Setup (za): fire 65 at stop1.");
        Require(game.ReportHazard(new("storm", "global", 60, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (za): gust 60.");
        Step(arrive);
        var atHut = Mind();
        Require(atHut.Place == "hut" && atHut.Step is { Destination: "home", TargetId: "snack-home" } && atHut.Storm == null,
            $"Negative (za) Pareto tripBlocked urgent preemption: expected step to snack-home & Storm==null, got place={atHut.Place}, step={JsonSerializer.Serialize(atHut.Step)}, storm={JsonSerializer.Serialize(atHut.Storm)}.");
    }

    private static void RecoveryEarlyExitUrgentControl(string directory)
    {
        var manifest = new HostManifest(1, "roof-storm-recovery", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(directory, "neg-recovery-urgent-preempt.sim"));
        game.DefineNeed(new("pay", 100, 0));
        game.DefineNeed(new("food", 100, 1));
        game.DefineNeed(new("faith", 100, 0));
        foreach (string res in new[] { "sign", "snack", "meal", "feast" })
            game.DefineResource(new(res, 100_000));
        game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
        game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", 10)]));
        game.DefineAction(new("dine", 1, "meal", 1, 1, [new("food", 60)]));
        game.DefineAction(new("pray", 1, "feast", 1, 1, [new("faith", 100)]));

        var ways = new[] { ("home", "hut", 2), ("hut", "barn", 2), ("hut", "west", 3) }
            .SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
        string[] places = ["barn", "home", "hut", "west"];
        foreach (string place in places)
        {
            game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
            if (place == "home") game.SupplyTarget(new("snack-home", "snack", 90_000, 1));
            if (place == "west") game.SupplyTarget(new("meal-west", "meal", 90_000, 1));
            if (place == "barn") game.SupplyTarget(new("feast-barn", "feast", 90_000, 1));
        }
        game.SetupAutonomy(new([.. places.Select(p => new Site(p,
            [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
            new[] { "see-" + p, p switch { "home" => "snack-home", "west" => "meal-west", "barn" => "feast-barn", _ => "" } }.Where(t => t != "").ToArray()))],
            Retention: 5_000));
        int rev = 0, hazRev = 0;
        foreach (string sName in new[] { "home", "hut", "west" })
            Require(game.ReviseHabitat(new(++rev, "shelter", sName)), $"Setup (z): shelter {sName}.");
        foreach (var (a, b, d) in new[] { ("home", "hut", 2), ("hut", "barn", 2), ("hut", "west", 3) })
        {
            Require(game.ReviseHabitat(new(++rev, "connect", a, b, d)), $"Setup (z): {a}-{b}.");
            Require(game.ReviseHabitat(new(++rev, "connect", b, a, d)), $"Setup (z): {b}-{a}.");
        }
        game.BindActor(new(Me, Me, "person"));
        game.AddNeed(new(Me, "pay", 100));
        game.AddNeed(new(Me, "food", 100));
        game.AddNeed(new(Me, "faith", 100));
        game.EnrollActor(new(Me, "home"));

        long Now() => game.ReadAutonomy(new()).Tick;
        Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
        int FoodLevel() => game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == "food").Level;
        void Step(long until)
        {
            while (Now() < until)
                game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
        }
        foreach (string place in new[] { "hut", "west", "barn" })
        {
            string id = $"see-{place}";
            Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (z): commit {id}.");
            Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (z): dir {id}.");
            for (int i = 0; i < 80 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
        }
        for (int i = 0; i < 80 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
        Require(Mind() is { Place: "home", Step: null }, "Setup (z): failed to return home.");

        int fillFood = 100 - FoodLevel();
        if (fillFood != 0) Require(game.ReportNeedDelta(new("roof-storm-recovery", "fill-food", Me, "food", fillFood, Now(), "host", "adjust")), "Setup (z): fill food.");
        Require(game.SetAmbition(new(Me, "faith", 1, Now() + 500, Importance: 1, Depth: 4, Budget: 128) { Rivals = [] }), "Setup (z): ambition.");
        Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (z): rain 10.");
        Require(game.ReportNeedDelta(new("roof-storm-recovery", "d-faith", Me, "faith", -100, Now(), "host", "adjust")), "Setup (z): drop faith.");
        for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
        Require(Mind().Step is { Destination: "hut", TargetId: "feast-barn" }, $"Setup (z): expected walk to hut for feast-barn, got {JsonSerializer.Serialize(Mind().Step)}.");
        long arrive = Mind().Step!.DueTick;
        Step(arrive - 1);
        int curFood = FoodLevel();
        if (curFood > 0) Require(game.ReportNeedDelta(new("roof-storm-recovery", "d-food", Me, "food", -curFood, Now(), "host", "adjust")), "Setup (z): drop food to 0.");
        Require(game.ReportHazard(new("storm", "global", 80, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (z): gust 80.");
        Step(arrive);
        var atHut = Mind();
        Require(atHut.Place == "hut" && atHut.Step is { Destination: "west", TargetId: "meal-west" } && atHut.Storm == null,
            $"Negative (z) Recovery early-exit urgent preemption: expected step to meal-west & Storm==null, got place={atHut.Place}, step={JsonSerializer.Serialize(atHut.Step)}, storm={JsonSerializer.Serialize(atHut.Storm)}.");
    }

    private static void SatisfiedProjectEarlyExitControl(string directory)
    {
        var manifest = new HostManifest(1, "roof-storm-satisfied", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(directory, "neg-satisfied-project-raw.sim"));
        foreach (string need in new[] { "pay", "faith", "food", "warmth" })
            game.DefineNeed(new(need, 100, 0));
        foreach (string res in new[] { "sign", "altar", "bread", "tea" })
            game.DefineResource(new(res, 100_000));
        game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
        game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 60)]));
        game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
        game.DefineAction(new("brew", 1, "tea", 1, 1, [new("warmth", 60)]));

        var ways = new[] { ("home", "hut", 2), ("hut", "west", 2), ("hut", "barn", 2), ("hut", "far", 9) }
            .SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
        string[] places = ["barn", "far", "home", "hut", "west"];
        foreach (string place in places)
        {
            game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
            if (place == "west") game.SupplyTarget(new("altar-west", "altar", 90_000, 1));
            if (place == "far") game.SupplyTarget(new("bread-far", "bread", 90_000, 1));
            if (place == "barn") game.SupplyTarget(new("tea-barn", "tea", 90_000, 1));
        }
        game.SetupAutonomy(new([.. places.Select(p => new Site(p,
            [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
            new[] { "see-" + p, p switch { "west" => "altar-west", "far" => "bread-far", "barn" => "tea-barn", _ => "" } }.Where(t => t != "").ToArray()))],
            Retention: 5_000));
        int rev = 0, hazRev = 0;
        foreach (string sName in new[] { "home", "hut", "west", "far" })
            Require(game.ReviseHabitat(new(++rev, "shelter", sName)), $"Setup (y): shelter {sName}.");
        foreach (var (a, b, d) in new[] { ("home", "hut", 2), ("hut", "west", 2), ("hut", "barn", 2), ("hut", "far", 9) })
        {
            Require(game.ReviseHabitat(new(++rev, "connect", a, b, d)), $"Setup (y): {a}-{b}.");
            Require(game.ReviseHabitat(new(++rev, "connect", b, a, d)), $"Setup (y): {b}-{a}.");
        }
        game.BindActor(new(Me, Me, "person"));
        foreach (string need in new[] { "pay", "faith", "food", "warmth" })
            game.AddNeed(new(Me, need, 100));
        game.EnrollActor(new(Me, "home"));

        long Now() => game.ReadAutonomy(new()).Tick;
        Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
        void Step(long until)
        {
            while (Now() < until)
                game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
        }
        foreach (string place in new[] { "hut", "west", "barn", "far" })
        {
            string id = $"see-{place}";
            Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (y): commit {id}.");
            Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (y): dir {id}.");
            for (int i = 0; i < 80 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
        }
        for (int i = 0; i < 80 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
        Require(Mind() is { Place: "home", Step: null }, "Setup (y): failed to return home.");

        Require(game.SetAmbition(new(Me, "pay", 1, Now() + 500, Importance: 1, Depth: 4, Budget: 128) { Rivals = [] }), "Setup (y): satisfied ambition.");
        Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (y): rain 10.");
        Require(game.ReportNeedDelta(new("roof-storm-satisfied", "d-faith", Me, "faith", -50, Now(), "host", "adjust")), "Setup (y): drop faith.");
        for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
        Require(Mind().Step is { Destination: "hut", TargetId: "altar-west" }, $"Setup (y): expected walk to hut for altar-west, got {JsonSerializer.Serialize(Mind().Step)}.");
        long arrive = Mind().Step!.DueTick;
        Step(arrive - 1);
        Require(game.ReportNeedDelta(new("roof-storm-satisfied", "d-food", Me, "food", -80, Now(), "host", "adjust")), "Setup (y): drop food.");
        Require(game.ReportNeedDelta(new("roof-storm-satisfied", "d-warmth", Me, "warmth", -70, Now(), "host", "adjust")), "Setup (y): drop warmth.");
        Require(game.ReportHazard(new("storm", "global", 80, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (y): gust 80.");
        Step(arrive);
        var atHut = Mind();
        Require(atHut.Place == "hut" && atHut.Step is { Destination: "west", TargetId: "altar-west" } && atHut.Storm == null,
            $"Negative (y) satisfied project FlushSearchRaw floor: expected step to altar-west & Storm==null, got place={atHut.Place}, step={JsonSerializer.Serialize(atHut.Step)}, storm={JsonSerializer.Serialize(atHut.Storm)}.");
    }

    private static void LowerRateDeliberationControl(string directory)
    {
        var manifest = new HostManifest(1, "roof-storm-rate", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(directory, "neg-delib-rate.sim"));
        game.DefineNeed(new("food", 100, 0));
        game.DefineNeed(new("faith", 100, 0));
        game.DefineNeed(new("coin", 10, 0));
        game.DefineNeed(new("pass", 10, 0));
        game.DefineNeed(new("pay", 100, 0));
        foreach (string res in new[] { "sign", "altar", "job", "mint", "feast" })
            game.DefineResource(new(res, 100_000));
        game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
        game.DefineAction(new("pray", 1, "altar", 1, 1, [new("faith", 60)]));
        game.DefineAction(new("earn", 1, "job", 1, 1, [new("coin", 10)], Cost: 120));
        game.DefineAction(new("stamp", 1, "mint", 1, 1, [new("coin", -10), new("pass", 10)], Cost: 120));
        game.DefineAction(new("banquet", 1, "feast", 1, 1, [new("pass", -10), new("food", 60)]));

        var ways = new[] { ("home", "hut", 2), ("hut", "shop", 1), ("shop", "barn", 7) }
            .SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
        string[] places = ["barn", "home", "hut", "shop"];
        foreach (string place in places)
        {
            game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
            if (place == "home") game.SupplyTarget(new("altar-home", "altar", 90_000, 1));
            if (place == "hut") game.SupplyTarget(new("job-hut", "job", 90_000, 1));
            if (place == "shop") game.SupplyTarget(new("mint-shop", "mint", 90_000, 1));
            if (place == "barn") game.SupplyTarget(new("feast-barn", "feast", 90_000, 1));
        }
        game.SetupAutonomy(new([.. places.Select(p => new Site(p,
            [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
            ["see-" + p, p switch { "home" => "altar-home", "hut" => "job-hut", "shop" => "mint-shop", _ => "feast-barn" }]))],
            Retention: 5_000));
        int rev = 0, hazRev = 0;
        Require(game.ReviseHabitat(new(++rev, "shelter", "home")), "Setup (p): shelter home.");
        Require(game.ReviseHabitat(new(++rev, "shelter", "hut")), "Setup (p): shelter hut.");
        Require(game.ReviseHabitat(new(++rev, "shelter", "shop")), "Setup (p): shelter shop.");
        foreach (var (a, b, d) in new[] { ("home", "hut", 2), ("shop", "barn", 7) })
        {
            Require(game.ReviseHabitat(new(++rev, "connect", a, b, d)), $"Setup (p): {a}-{b}.");
            Require(game.ReviseHabitat(new(++rev, "connect", b, a, d)), $"Setup (p): {b}-{a}.");
        }
        game.BindActor(new(Me, Me, "person"));
        game.AddNeed(new(Me, "pay", 100));
        game.AddNeed(new(Me, "food", 100));
        game.AddNeed(new(Me, "faith", 100));
        game.AddNeed(new(Me, "coin", 0));
        game.AddNeed(new(Me, "pass", 0));
        game.EnrollActor(new(Me, "home"));

        long Now() => game.ReadAutonomy(new()).Tick;
        Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
        void Step(long until)
        {
            while (Now() < until)
                game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
        }
        foreach (string place in new[] { "hut", "shop", "barn" })
        {
            string id = $"see-{place}";
            Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (p): commit {id}.");
            Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (p): dir {id}.");
            for (int i = 0; i < 60 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
        }
        for (int i = 0; i < 60 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
        Require(Mind() is { Place: "home", Step: null }, "Setup (p): failed to return home.");

        Require(game.ReportNeedDelta(new("roof-storm-rate", "d-food", Me, "food", -60, Now(), "host", "adjust")), "Setup (p): drop food.");
        Require(game.SetAmbition(new(Me, "food", 1, Now() + 500, Importance: 1, Depth: 4, Budget: 128) { Rivals = [] }), "Setup (p): ambition.");
        Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (p): rain 10.");
        for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
        Require(Mind().Step is { Destination: "hut", NextAction: "earn" }, $"Setup (p): expected walk to hut for earn, got {JsonSerializer.Serialize(Mind().Step)}.");
        long arrive = Mind().Step!.DueTick;
        Step(arrive - 1);
        Require(game.ReportNeedDelta(new("roof-storm-rate", "d-faith", Me, "faith", -45, Now(), "host", "adjust")), "Setup (p): drop faith.");
        Require(game.ReportHazard(new("storm", "global", 80, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (p): gust 80.");
        Step(arrive);
        var atHut = Mind();
        Require(atHut.Place == "hut" && atHut.Step is { Destination: "home", TargetId: "altar-home" } && atHut.Storm == null,
            $"Negative (p) lower-rate Deliberation chain: expected altar-home & Storm==null, got place={atHut.Place}, step={JsonSerializer.Serialize(atHut.Step)}, storm={JsonSerializer.Serialize(atHut.Storm)}.");
    }

    private static void MultiHopSiteHazardControl(string directory)
    {
        foreach (var (fireSev, shouldLearn) in new[] { (50, false), (10, true) })
        {
            var manifest = new HostManifest(1, "roof-storm-multihop", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]);
            using var game = EngineSession.Connect(manifest, Path.Combine(directory, $"neg-multihop-fire-{fireSev}.sim"));
            game.DefineNeed(new("food", 100, 0));
            game.DefineNeed(new("coin", 10, 0));
            game.DefineNeed(new("pass", 10, 0));
            game.DefineNeed(new("pay", 100, 0));
            foreach (string res in new[] { "sign", "job", "mint", "feast" })
                game.DefineResource(new(res, 100_000));
            game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            game.DefineAction(new("earn", 1, "job", 1, 1, [new("coin", 10)], Cost: 120));
            game.DefineAction(new("stamp", 1, "mint", 1, 1, [new("coin", -10), new("pass", 10)], Cost: 120));
            game.DefineAction(new("banquet", 1, "feast", 1, 1, [new("pass", -10), new("food", 60)]));

            var ways = new[] { ("home", "hut", 4), ("hut", "shop", 1), ("shop", "depot", 1), ("depot", "barn", 1) }
                .SelectMany(e => new[] { e, (e.Item2, e.Item1, e.Item3) }).ToArray();
            string[] places = ["barn", "depot", "home", "hut", "shop"];
            foreach (string place in places)
            {
                game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                if (place == "shop") game.SupplyTarget(new("job-shop", "job", 90_000, 1));
                if (place == "depot") game.SupplyTarget(new("mint-depot", "mint", 90_000, 1));
                if (place == "barn") game.SupplyTarget(new("feast-barn", "feast", 90_000, 1));
            }
            game.SetupAutonomy(new([.. places.Select(p => new Site(p,
                [.. ways.Where(w => w.Item1 == p).Select(w => w.Item2)],
                ["see-" + p, .. p == "shop" ? ["job-shop"] : p == "depot" ? ["mint-depot"] : p == "barn" ? ["feast-barn"] : Array.Empty<string>()]))],
                Retention: 5_000));
            int rev = 0, hazRev = 0;
            Require(game.ReviseHabitat(new(++rev, "shelter", "home")), "Setup (k): shelter home.");
            Require(game.ReviseHabitat(new(++rev, "shelter", "hut")), "Setup (k): shelter hut.");
            Require(game.ReviseHabitat(new(++rev, "shelter", "shop")), "Setup (k): shelter shop.");
            Require(game.ReviseHabitat(new(++rev, "connect", "home", "hut", 4)), "Setup (k): home-hut.");
            Require(game.ReviseHabitat(new(++rev, "connect", "hut", "home", 4)), "Setup (k): hut-home.");
            game.BindActor(new(Me, Me, "person"));
            game.AddNeed(new(Me, "pay", 100));
            game.AddNeed(new(Me, "food", 100));
            game.AddNeed(new(Me, "coin", 0));
            game.AddNeed(new(Me, "pass", 0));
            game.EnrollActor(new(Me, "home"));

            long Now() => game.ReadAutonomy(new()).Tick;
            Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
            void Step(long until)
            {
                while (Now() < until)
                    game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
            }
            foreach (string place in new[] { "hut", "shop", "depot", "barn" })
            {
                string id = $"see-{place}";
                Require(game.SetCommitment(new(Me, id, "guild", 1, "look", Now(), Now() + 5_000, 100, "see-" + place)), $"Setup (k): commit {id}.");
                Require(game.ReportDirection(new(Me, id, 1, 1, Now(), Now() + 5_500, place, "see-" + place, "guild", "observed")), $"Setup (k): dir {id}.");
                for (int i = 0; i < 60 && Mind().Goals!.Single(g => g.Rule.GoalId == id).Fulfilled == null; i++) Step(Now() + 1);
            }
            for (int i = 0; i < 60 && Mind() is not { Place: "home", Step: null }; i++) Step(Now() + 1);
            Require(Mind() is { Place: "home", Step: null }, "Setup (k): failed to return home.");

            Require(game.ReportNeedDelta(new("roof-storm-multihop", "d-food", Me, "food", -60, Now(), "host", "adjust")), "Setup (k): drop food.");
            Require(game.SetAmbition(new(Me, "food", 1, Now() + 500, Importance: 1, Depth: 4, Budget: 128) { Rivals = [] }), "Setup (k): ambition.");
            Require(game.ReportHazard(new("storm", "global", 10, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (k): rain 10.");
            for (int i = 0; i < 40 && Mind().Step?.Destination != "hut"; i++) Step(Now() + 1);
            Require(Mind().Step is { Destination: "hut", NextAction: "earn" }, $"Setup (k): expected walk to hut for earn, got {JsonSerializer.Serialize(Mind().Step)}.");
            long arrive = Mind().Step!.DueTick;
            Step(arrive - 1);
            Require(game.ReportHazard(new("fire", "site", fireSev, "fire", Now(), null, 1, "watch", ["depot"])), $"Setup (k): fire {fireSev} at depot.");
            Require(game.ReportHazard(new("storm", "global", 80, "rain", Now(), Now() + 1_000, ++hazRev, "watch")), "Setup (k): gust 80.");
            Step(arrive + 12);
            var end = Mind();
            Require(end.Place == "home" && (end.Storm != null) == shouldLearn,
                $"Negative (k) multi-hop fire {fireSev} at depot: expected place=home & storm={(shouldLearn ? "non-null" : "null")}, got place={end.Place}, storm={JsonSerializer.Serialize(end.Storm)}.");
        }
    }

    private static void SaveAndReopenParity(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            (int Meals, int Walks, string Storm) Run(string tag, string? encoding, int reopenEvery)
            {
                using var s = new Scene(Path.Combine(directory, $"parity-{execution}-{tag}.sim"), "home-hut:4 hut-barn:2", "barn", execution, encoding);
                s.Revise("shelter", "home"); s.Revise("shelter", "hut"); s.Learn("barn");
                var (_, storm) = s.RunWeather(800, [(80, 2), (10, 6)], reopenEvery: reopenEvery);
                Require(storm != null && s.Meals >= (execution == "host" ? 8 : 12), $"Parity baseline ({execution}/{tag}): meals={s.Meals}, storm={JsonSerializer.Serialize(storm)}.");
                return (s.Meals, s.Walks, JsonSerializer.Serialize(storm));
            }
            var plain = Run("plain", null, 0);
            var reopened = Run("reopen", execution == "host" ? "br2" : null, execution == "host" ? 10 : 1);
            Require(reopened == plain, $"Parity mismatch ({execution}): plain={plain}, reopened={reopened}.");
        }
    }

    public static void Check(string directory)
    {
        string root = Path.Combine(directory, $"roof-turn-back-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            ExactPhaseLockedRepro(root);
            ReachableAndImpossibleSweeps(root);
            NegativeControls(root);
            SaveAndReopenParity(root);
            Console.WriteLine("PASS: #656 turning back under a roof in a gust teaches the storm (repro, sweeps, 29 controls, sim/host + plain/br2 parity).");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
