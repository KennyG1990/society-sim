#nullable enable
using SocietySim.Hosting;

/// <summary>What they've promised for soon can be done at several places, and other things happen while they wait (#579).</summary>
internal static partial class PromisedOnceContract
{
    /// <summary>One person at home, some places and the roads between them. A lunch gives 50, bread 30.</summary>
    private sealed class Land : IDisposable
    {
        private readonly List<LifeEvent> log = [];
        private readonly bool host;
        internal EngineSession Game { get; }
        internal long Zero { get; private set; }
        internal long Sad { get; private set; }

        internal Land(string directory, int meal, string places, string roads, int cost = 0, int breadCost = 0, bool host = false, int stew = 50, int bread = 30, int fun = 0, int nap = 1)
        {
            this.host = host;
            Game = EngineSession.Connect(new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" }, Path.Combine(directory, $"land-{Guid.NewGuid():N}.sim"));
            // Nothing helps fame.
            foreach (string need in new[] { "food", "pay", "fun", "rest", "fame" }) Game.DefineNeed(new(need, 100, 0));
            foreach (string what in new[] { "stew", "bread", "roast", "shift", "toy", "bed" }) Game.DefineResource(new(what, 1_000));
            Game.DefineAction(new("eat", 1, "stew", 1, meal, [new("food", stew)], Cost: cost)); Game.DefineAction(new("snack", 1, "bread", 1, 1, fun > 0 ? [new("food", bread), new("fun", fun)] : [new("food", bread)], Cost: breadCost));
            Game.DefineAction(new("sleep", 1, "bed", 1, 60, [new("rest", 80)]));
            Game.DefineAction(new("feast", 1, "roast", 1, meal, [new("food", 50)]) { AgreementOnly = true });
            Game.DefineAction(new("work", 1, "shift", 1, 1, [new("pay", 1)])); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 60)]));
            var ways = roads.Split(' ').Select(r => r.Split('-', ':')).ToArray();
            string[] Next(string place) => [.. ways.Where(w => w[0] == place).Select(w => w[1]).Concat(ways.Where(w => w[1] == place).Select(w => w[0]))];
            var sites = places.Split(' ').Select(p => p.Split('=')).Select(p => new Site(p[0], Next(p[0]), p[1] == "" ? [] : p[1].Split(','))).ToArray();
            foreach (string target in sites.SelectMany(s => s.Targets)) Game.SupplyTarget(new(target, target.Split('/')[0], 900, 1));
            Game.SetupAutonomy(new(sites, Execution: host ? "host" : "sim", Retention: 5_000));
            Game.DefineSustainedActivity(new("nap", 1, "home", 1, nap, 200, [new("rest", 1)], Importance: 50));
            int revision = 0;
            foreach (var w in ways) foreach (var (from, to) in new[] { (w[0], w[1]), (w[1], w[0]) }) Game.ReviseHabitat(new(++revision, "connect", from, to, int.Parse(w[2])));
            Game.BindActor(new("ada", "ada", "person"));
            foreach (string need in new[] { "food", "pay", "fun", "rest", "fame" }) Game.AddNeed(new("ada", need, 100));
            Game.EnrollActor(new("ada", "home"));
        }

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal int Level(string need) => Game.ReadBehavior(new("ada")).Levels!.Single(l => l.NeedId == need).Level;
        internal long? Kept(string promise) => Ada.Goals!.Single(g => g.Rule.GoalId == promise).Fulfilled;
        internal Land Promise(string id, string action, long start, long end, int period = 0, int importance = 50, string? target = null) =>
            Game.SetCommitment(new("ada", id, "guild", 1, action, start, end, importance, target, period)) ? this : throw new Exception("Setup: a promise.");
        internal void Set(string need, int to) { if (to != Level(need)) Game.ReportNeedDelta(new("land", $"{need}{Now}", "ada", need, to - Level(need), Now, "guild", "set")); }
        internal Land To(long until)
        {
            while (Now < until)
            {
                log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events);
                // If a game carries it out, bread never works.
                if (host && Ada is { Waiting: true, Step: { } step }) Game.RespondAutonomy(new("ada", step.Token, step.ActionId != "snack")
                {
                    Work = step.Work is { } work ? new(work.OrderId, work.SubjectId, work.Quantity, work.Output, Ada.Place, "guild") : null,
                    Asset = step.Asset != null ? new("kit", "ada", "keeper", Ada.Place, "good", "guild", 1, PossessionConfirmed: true) : null
                });
                if (Level("food") == 0) Zero++;
                if (Level("fun") == 0) Sad++;
            }
            return this;
        }
        /// <summary>Lets them see a place once, and come home again.</summary>
        internal Land See(string place, string action, string target)
        {
            Promise("see-" + place, action, Now, Now + 80, importance: 100, target: target);
            Game.ReportDirection(new("ada", "see-" + place, 1, 1, Now, Now + 80, place, target, "guild", "observed"));
            for (int i = 0; i < 150 && !(Ada.Sightings.Any(s => s.SiteId == place) && Ada is { Place: "home", Step: null }); i++) To(Now + 1);
            return Ada.Sightings.Any(s => s.SiteId == place) ? this : throw new Exception($"Setup: they've never seen {place}.");
        }
        internal string Life(long from) => string.Join(" ", log.Where(e => e.Tick >= from && e.Kind is "act" or "arrived").Where(e => e.Tick >= from).Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));
        public void Dispose() => Game.Dispose();
    }

    private static void SeveralPlaces(string directory)
    {
        // Lunch every day at any table, and they have nothing left one tick before. The window is as long as the meal, so they can't be on the way then.
        foreach (int road in new[] { 1, 3, 8 }) foreach (int meal in new[] { 2, 4 })
        {
            using var two = new Land(directory, meal, "home=stew/a inn=stew/b", $"home-inn:{road}");
            two.See("inn", "eat", "stew/b").To(100).Promise("lunch", "eat", 130, 130 + meal, 50);
            for (int day = 0; day < 5; day++)
            {
                two.To(129 + 50 * day).Set("food", 0);
                two.To(150 + 50 * day);
                Require(two.Kept("lunch") == 130 + 50 * day, $"A table {road} away, a meal of {meal}, day {day}: {two.Life(129)}");
                two.Set("food", 100); two.To(170 + 50 * day).Set("food", 100);
            }
        }
        // There's bread one way, and the table for lunch is the other way. They go for the bread, and don't turn around in front of it. It's the same if they've
        // promised to eat some of that much later, or at any time from now on.
        foreach (string promised in new[] { "", "later", "now" })
        {
            using var bread = new Land(directory, 6, "home= road= inn=stew shed= barn=bread", "home-road:2 road-inn:3 home-shed:1 shed-barn:1");
            bread.See("barn", "snack", "bread").See("inn", "eat", "stew").To(200).Promise("lunch", "eat", 208, 214, importance: 60).Set("food", 0);
            if (promised != "") bread.Promise("bread", "snack", promised == "now" ? 200 : 600, promised == "now" ? 230 : 610, importance: 1);
            Require(bread.To(210).Life(200).StartsWith("201>shed 202>barn 202:snack"), $"The bread: {bread.Life(200)}");
        }
        // Lunch is open already, but they'd be too late at the only table they know. There's nothing to wait for, so they leave at once.
        // Bread that costs too much, that has never worked or that lies behind a fire doesn't change that. Neither do toys, or a meal that has to be agreed on.
        foreach (string here in new[] { "", "bread", "toy", "toy, sad", "roast", "bread, never", ", fire" })
        {
            using var late = new Land(directory, 4, $"home={here.Split(',')[0]} inn=stew shed={(here == ", fire" ? "bread" : "")}", "home-inn:28 home-shed:1", breadCost: here == "bread" ? 50_000 : 0, host: here == "bread, never");
            if (here == "bread, never")
                for (int i = 0; i < 4; i++) late.Promise("try" + i, "snack", late.Now, late.Now + 3).To(late.Now + 6);
            if (here == ", fire") late.See("shed", "snack", "bread");
            else late.See("shed", "eat", "nothing");
            late.See("inn", "eat", "stew").To(200).Promise("lunch", "eat", 200, 230).To(201).Set("food", 0);
            if (here.EndsWith("sad")) late.Set("fun", 60);
            if (here.EndsWith("fire")) late.Game.ReportHazard(new("fire", "site", 100, "fire", 201, 1_000, 1, "watch", ["shed"]));
            Require(late.To(240).Life(200).Contains("229:eat"), $"Too late anyway, at home {here}: {late.Life(200)}");
        }
    }

    // Two promises at two tables. The one at home comes soon, and they'd be too late for the one at the inn. So that's where they eat now.
    private static void TwoPromises(string directory)
    {
        using var two = new Land(directory, 20, "home=stew/a inn=stew/b", "home-inn:3");
        two.See("inn", "eat", "stew/b").To(201).Promise("here", "eat", 216, 236, target: "stew/a").Promise("there", "eat", 201, 221, target: "stew/b").Set("food", 0);
        Require(two.To(210).Life(201) == "204>inn 204:eat", $"They eat at the inn: {two.Life(201)}");
    }

    // Somebody knows 600 tables, and has nothing left before lunch. They think as fast as with a little left. (It once took them two seconds in every tick.)
    private static void ManyTables(string directory)
    {
        const int Rooms = 10;
        using var many = new Land(directory, 60, string.Join(" ", Enumerable.Range(0, Rooms).Select(r => $"{(r == 0 ? "home" : "room" + r)}={string.Join(",", Enumerable.Range(0, 60).Select(i => $"stew/{r}-{i}"))}")),
            string.Join(" ", Enumerable.Range(1, Rooms - 1).Select(r => $"home-room{r}:1")));
        for (int r = 1; r < Rooms; r++) many.See("room" + r, "eat", $"stew/{r}-0");
        many.To(1_500).Promise("lunch", "eat", 1_560, 1_620).To(1_510).Set("food", 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        many.To(1_550);
        Require(clock.ElapsedMilliseconds < 3_000 && many.Zero == 40, $"40 ticks took {clock.ElapsedMilliseconds} ms.");
        Require(many.To(1_625).Kept("lunch") == 1_560, $"And they have their lunch: {many.Life(1_500)}");
    }

    private static void WhileTheyWait(string directory)
    {
        // They're sad as well, and don't know of a toy. They look for one, even if one lunch follows the other.
        foreach (int period in new[] { 0, 30 })
        {
            using var sad = new Land(directory, 30, "home=stew shed= barn=toy", "home-shed:1 shed-barn:1");
            sad.Promise("lunch", "eat", 41, 71, period, 100).To(12); sad.Set("food", 0); sad.Set("fun", 0);
            Require(sad.To(200).Sad < 5 && sad.Kept("lunch") >= 41, $"Sad, a lunch every {period}: {sad.Sad} ticks, {sad.Life(12)}");
        }
        // Nobody admires them, but they aren't starving. Lunch doesn't help with the first, so it's no reason not to look for food, as they always did with a little left.
        using (var alone = new Land(directory, 30, "home=stew shed= barn=bread", "home-shed:1 shed-barn:1"))
        {
            alone.Promise("lunch", "eat", 41, 71, importance: 100).To(12); alone.Set("food", 20); alone.Set("fame", 0);
            Require(alone.To(20).Life(12).Contains("14:snack"), $"With 20 left: {alone.Life(12)}");
        }
        // Lunch costs more than it's worth to them. That's nothing to stay for.
        using (var dear = new Land(directory, 20, "home=stew shed= barn=bread", "home-shed:1 shed-barn:1", cost: 50_000))
        {
            dear.Promise("lunch", "eat", 41, 61, 20).To(22).Set("food", 0);
            Require(dear.To(40).Life(22).Contains("24:snack"), $"Too dear: {dear.Life(22)}");
        }
        // The table is on fire, and lunch isn't worth that. So there's no point in waiting for it, and they look for something else. If it's worth the danger, they wait.
        // She has had a good lunch there before, so it's worth more to her than one that she knows nothing about.
        foreach (var (severity, importance) in new[] { (100, 40), (100, 100), (70, 100), (40, 100) })
        {
            using var fire = new Land(directory, 30, "home= inn=stew shed= barn=bread", "home-inn:1 home-shed:1 shed-barn:1");
            fire.See("inn", "eat", "stew").To(100).Promise("lunch", "eat", 129, 159, importance: importance).Set("food", 0);
            fire.Game.ReportHazard(new("fire", "site", severity, "fire", 100, 1_000, 1, "watch", ["inn"]));
            string life = fire.To(135).Life(100);
            Require(importance == 40 ? life.Contains("102:snack") : life == "129>inn 129:eat", $"The table is on fire ({severity}), and lunch has importance {importance}: {life}");
        }
        // It isn't important, but urgent: they can only begin at that one moment. That counts just as it will when they set off.
        foreach (int urgency in new[] { 0, 100 })
        {
            using var urgent = new Land(directory, 30, "home= inn=stew shed= barn=bread", "home-inn:1 home-shed:1 shed-barn:1");
            urgent.See("inn", "eat", "stew").To(100).Set("food", 0);
            Require(urgent.Game.SetCommitment(new("ada", "lunch", "guild", 1, "eat", 129, 159, 20, "stew", 0, urgency)), "Setup: lunch.");
            urgent.Game.ReportHazard(new("fire", "site", 80, "fire", 100, 1_000, 1, "watch", ["inn"]));
            string life = urgent.To(135).Life(100);
            Require(urgency == 0 ? life.Contains("102:snack") : life == "129>inn 129:eat", $"Urgency {urgency}: {life}");
        }
        // There's another promise for the same table, and that one would be worth the danger. But it's for much later, so it's no reason to wait either.
        using (var both = new Land(directory, 30, "home= inn=stew shed= barn=bread", "home-inn:1 home-shed:1 shed-barn:1"))
        {
            both.See("inn", "eat", "stew").To(100).Promise("lunch", "eat", 129, 159, importance: 10).Promise("feast", "eat", 5_129, 5_159, importance: 100).Set("food", 0);
            both.Game.ReportHazard(new("fire", "site", 60, "fire", 100, 1_000, 1, "watch", ["inn"]));
            Require(both.To(135).Life(100).Contains("102:snack"), $"The feast is later: {both.Life(100)}");
        }
        // There's a short job to do before lunch, and they don't know where. They look for it, do it and are back in time.
        foreach (int importance in new[] { 40, 90 })
        {
            using var job = new Land(directory, 30, "home=stew shed=shift", "home-shed:1");
            job.To(100).Promise("lunch", "eat", 129, 159, importance: 100).Set("food", 0);
            Require(job.Promise("job", "work", 102, 112, importance: importance).To(160).Kept("job") == 102 && job.Kept("lunch") == 129, $"A job worth {importance}: {job.Life(100)}");
        }
        // The same while they're asleep. They get up for the job, lie down again and get up for lunch. There's no other reason to.
        // Neither is a job they can't do, because they've seen that there's no work.
        foreach (string job in new[] { "none", "a job", "no work" }) Asleep(directory, job);
    }

    private static void Asleep(string directory, string job)
    {
        using var asleep = new Land(directory, 30, "home=stew shed=shift barn=", "home-shed:1 shed-barn:1");
        if (job == "no work")
        {
            asleep.Game.ReconcileTarget(new("land", "shift", 0, 1, 0, "guild", "no work"));
            asleep.See("shed", "work", "shift");
            asleep.Game.SetCommitment(new("ada", "see-shed", "guild", 2, "work", 0, 80, 100, "shift") { Active = false });
        }
        asleep.To(10).Set("rest", 10);
        string nap = "", told = "";
        void Live(long until)
        {
            while (asleep.Now < until)
            {
                asleep.To(asleep.Now + 1);
                if (asleep.Game.SustainedActivityStatus(new("ada")).Active is not [var now]) continue;
                if (now.OccurrenceId != nap)
                {
                    nap = now.OccurrenceId; told += $" {asleep.Now}:down";
                    asleep.Game.ReportSustainedActivity(new("land", $"in{asleep.Now}", "ada", nap, "nap", "entered", asleep.Now));
                    continue;
                }
                var said = asleep.Game.ReportSustainedActivity(new("land", $"on{asleep.Now}", "ada", nap, "nap", "occupied", asleep.Now, Elapsed: now.ObservedElapsed + 1));
                if (said.Decision != "endEarly") continue;
                told += $" {asleep.Now}:up";
                asleep.Game.ReportSustainedActivity(new("land", $"out{asleep.Now}", "ada", nap, "nap", "released", asleep.Now, Elapsed: said.ObservedElapsed));
            }
        }
        Live(25);
        asleep.Set("food", 0);
        asleep.Promise("lunch", "eat", 50, 80, importance: 100);
        if (job != "none") asleep.Promise("job", "work", 25, 48, importance: 60, target: "shift");
        Live(85);
        Require(told.Split(" ").Length == (job == "a job" ? 5 : 3) && told.EndsWith(" 50:up") && (job != "a job" || asleep.Kept("job") == 25) && asleep.Kept("lunch") == 50, $"Asleep, {job}:{told}. {asleep.Life(10)}");
    }
}
