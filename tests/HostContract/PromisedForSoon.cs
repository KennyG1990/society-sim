#nullable enable
using SocietySim.Hosting;

/// <summary>They have nothing left, and what's here is promised for a moment that comes soon. Until then they live on (#579).</summary>
internal static partial class PromisedOnceContract
{
    /// <summary>One person with a table for lunch, and snacks, work and a toy where there are any. A lunch gives 50, a snack 30.</summary>
    private sealed class Room : IDisposable
    {
        private readonly HostManifest manifest = new(1, "room", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" };
        private readonly string slot;
        internal readonly List<LifeEvent> Log = [];
        internal EngineSession Game { get; private set; }

        internal Room(string directory, int food, int meal, string[] here, int decay = 1, string[]? nextDoor = null, int road = 1, string execution = "sim")
        {
            slot = Path.Combine(directory, $"room-{Guid.NewGuid():N}.sim");
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, decay)); Game.DefineNeed(new("pay", 100, 0)); Game.DefineNeed(new("fun", 100, 0));
            foreach (string what in new[] { "stew", "roast", "crumb", "shift", "toy" }) Game.DefineResource(new(what, 1_000));
            Game.DefineAction(new("eat", 1, "stew", 1, meal, [new("food", 50)])); Game.DefineAction(new("nibble", 1, "crumb", 1, 1, [new("food", 30)]));
            Game.DefineAction(new("work", 1, "shift", 1, 1, [new("pay", 1)])); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 10)]));
            Game.DefineAction(new("feast", 1, "roast", 1, meal, [new("food", 50)]) { AgreementOnly = true });
            foreach (string what in here.Concat(nextDoor ?? [])) Game.SupplyTarget(new(what, what, 900, 1));
            // Behind the shed is a barn, which they haven't seen either.
            Game.SetupAutonomy(new([new("home", ["shed"], here), new("shed", ["barn", "home"], nextDoor ?? []) { Sheltered = true }, new("barn", ["shed"], [])], Execution: execution));
            if (road > 1) { Game.ReviseHabitat(new(1, "connect", "home", "shed", road)); Game.ReviseHabitat(new(2, "connect", "shed", "home", road)); }
            Game.BindActor(new("ada", "ada", "person"));
            Game.AddNeed(new("ada", "food", food)); Game.AddNeed(new("ada", "pay", 100)); Game.AddNeed(new("ada", "fun", 100));
            Game.EnrollActor(new("ada", "home"));
        }

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal bool Kept(string promise) => Ada.Goals!.Single(g => g.Rule.GoalId == promise).Fulfilled != null;
        internal Room Promise(string id, string action, long start, long end, int period = 0, int importance = 50, int cost = 0) =>
            Game.SetCommitment(new("ada", id, "guild", 1, action, start, end, importance, Period: period) { EstimatedCost = cost }) ? this : throw new Exception("Setup: a promise.");
        internal string To(long until, bool reopen = false)
        {
            while (Now < until)
            {
                Log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events);
                if (!reopen) continue;
                Game.Save(); Game.Dispose(); Game = EngineSession.Connect(manifest, slot);
            }
            return string.Join(" ", Log.Where(e => e.Kind is "act" or "arrived").Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));
        }
        /// <summary>The places they get to, from this tick on.</summary>
        internal string Way(long from = 0) => string.Join(" ", Log.Where(e => e.Kind == "arrived" && e.Tick >= from).Select(e => $"{e.Tick}>{e.SiteId}"));
        internal bool Eats(long at, string action = "eat") => Log.Any(e => e.Kind == "act" && e.Step!.ActionId == action && e.Tick == at);
        internal void Hungry(int left = 0) => Game.ReportNeedDelta(new("room", "hungry", "ada", "food", left - 100, Now, "guild", "hungry"));
        public void Dispose() => Game.Dispose();
    }

    // They're full until 12, so they've never looked around. Then they have nothing left from one moment to the next, and lunch is at 37.
    private static void TheyStay(string directory)
    {
        using (var here = new Room(directory, 100, 30, ["stew"], decay: 0))
        {
            here.Promise("lunch", "eat", 37, 67).To(12);
            here.Hungry();
            string life = here.To(40);
            Require(here.Eats(37) && here.Way() == "", $"They don't look around before lunch: {life}");
        }
        // They're sad as well, and there's a toy. They play until lunch, although looking around for food would be worth more to them.
        using (var sad = new Room(directory, 100, 30, ["stew", "toy"], decay: 0))
        {
            sad.Promise("lunch", "eat", 37, 67).To(12);
            sad.Hungry();
            sad.Game.ReportNeedDelta(new("room", "sad", "ada", "fun", -60, 12, "guild", "sad"));
            string life = sad.To(40);
            Require(sad.Eats(12, "play") && sad.Eats(37) && sad.Way() == "", $"They play until lunch: {life}");
        }
        // With a little left they look for something else, as they always did.
        using (var little = new Room(directory, 100, 30, ["stew"], decay: 0))
        {
            little.Promise("lunch", "eat", 37, 67).To(12);
            little.Hungry(20);
            string life = little.To(40);
            Require(little.Eats(37) && little.Way(12).StartsWith("13>shed"), $"With 20 left they look around: {life}");
        }
        // Away from home, after some work there, they don't go home first.
        using (var away = new Room(directory, 100, 30, [], 0, ["stew", "shift"], road: 3))
        {
            away.Promise("work", "work", 5, 12).Promise("lunch", "eat", 37, 67);
            away.To(8);
            away.Hungry();
            string life = away.To(40);
            Require(away.Eats(37) && away.Way().Split(' ') is [_], $"They stay where the table is: {life}");
        }
        // It's five ticks to the table, and they know that. They'd have to wait there as well, so they only leave in time.
        using (var far = new Room(directory, 100, 4, [], 0, ["stew"], road: 5))
        {
            far.Game.SetCommitment(new("ada", "see", "guild", 1, "eat", 0, 20, 50));
            far.Promise("lunch", "eat", 60, 64).To(40);
            Require(far.Way().EndsWith(">home") && far.Ada.Sightings.Any(s => s.SiteId == "shed"), $"Setup: they've been there. {far.To(40)}");
            far.To(52);
            far.Hungry();
            string life = far.To(65);
            Require(far.Eats(60) && far.Way(52) == "60>shed", $"They only leave in time: {life}");
        }
        // Lunch has been agreed on. That counts as well.
        using (var agreed = new Room(directory, 100, 30, ["roast"], decay: 0))
        {
            agreed.Game.BindActor(new("cook", "cook", "person"));
            foreach (string need in new[] { "food", "pay", "fun" }) agreed.Game.AddNeed(new("cook", need, 100));
            agreed.Game.EnrollActor(new("cook", "home"));
            agreed.Game.ReportNeedDelta(new("room", "some", "ada", "food", -60, 0, "guild", "some"));
            Require(agreed.Game.SubmitOffer(new("p", 1, "ada", "cook", "guild", 5, [new("lunch", "feast", 1, "roast", 37, 67)])), "Setup: an offer.");
            var said = agreed.Game.ConsiderOffer(new("p", 1, "ada", "guild"));
            Require(said.Token != null && agreed.Game.AuthorizeOffer(new("p", 1, "ada", "guild", said.TermId!, said.Token, true)), $"Setup: agreed. {said.Decision}");
            agreed.Game.ReportNeedDelta(new("room", "full", "ada", "food", 60, 0, "guild", "full"));
            agreed.To(12);
            string before = agreed.Way();
            agreed.Hungry();
            string life = agreed.To(40);
            Require(agreed.Eats(37, "feast") && agreed.Way() == before, $"They stay for the lunch they agreed on: {life}");
        }
        // It has never worked for them. Then it's nothing to stay for.
        using var never = new Room(directory, 100, 10, ["stew"], 0, execution: "host");
        for (int i = 0; i < 4; i++) never.Promise("try" + i, "eat", i * 12, i * 12 + 10);
        never.Promise("lunch", "eat", 60, 70);
        void Live(long until)
        {
            while (never.Now < until)
            {
                never.To(never.Now + 1);
                if (never.Ada is { Waiting: true, Step: { } step }) never.Game.RespondAutonomy(new("ada", step.Token, step.ActionId != "eat"));
            }
        }
        Live(51);
        Require(never.Ada.Experience.Any(e => e.ActionId == "eat" && e.Wins == 0 && e.Losses > 2), "Setup: it has never worked.");
        bool Looked() => never.Ada.Sightings.Any(s => s.SiteId == "shed");
        Require(!Looked(), "Setup: they've never looked around.");
        never.Hungry();
        Live(58);
        Require(Looked(), $"They look around: {never.To(58)}");
    }

    private static void MeanwhileTheyLive(string directory)
    {
        // A lunch takes 30 ticks and begins at 37. They have nothing left from 8 on. Snacks, a job and a toy don't have to wait for it, and whoever is in danger leaves.
        foreach (string what in new[] { "nothing", "nothing, saved", "snacks", "snacks come", "job", "sad", "called off", "danger", "danger next door" })
        {
            using var room = new Room(directory, 8, 30, what.StartsWith("snacks") ? ["stew", "crumb"] : what == "job" ? ["stew", "shift"] : what == "sad" ? ["stew", "toy"] : ["stew"]);
            if (what == "snacks come") room.Game.ReconcileTarget(new("room", "crumb", 0, 1, 0, "guild", "none yet"));
            room.Promise("lunch", "eat", 37, 67, importance: 100);
            if (what == "job") room.Promise("job", "work", 13, 15, importance: 60);
            room.To(12, what.EndsWith("saved"));
            if (what == "snacks come") room.Game.ReconcileTarget(new("room", "crumb", 900, 2, 12, "guild", "there they are"));
            if (what == "sad") room.Game.ReportNeedDelta(new("room", "sad", "ada", "fun", -90, 12, "guild", "sad"));
            if (what == "called off") room.Game.SetCommitment(new("ada", "lunch", "guild", 2, "eat", 37, 67, 50) { Active = false });
            if (what.StartsWith("danger")) room.Game.ReportHazard(new("fire", "site", 10, "fire", 12, 1_000, 1, "watch", [what == "danger" ? "home" : "shed"]));
            string life = room.To(70, what.EndsWith("saved"));
            bool Did(string action, long from, long to) => room.Log.Any(e => e.Kind == "act" && e.Step!.ActionId == action && e.Tick >= from && e.Tick < to);
            string where = room.Way();
            Require(what switch
            {
                "snacks" => Did("nibble", 0, 9) && Did("eat", 37, 38),
                "snacks come" => Did("nibble", 12, 14) && Did("eat", 37, 38),
                "job" => Did("work", 13, 15) && Did("eat", 37, 38) && room.Kept("job"),
                "sad" => Did("play", 12, 14) && Did("eat", 37, 38),
                "called off" => Did("eat", 12, 14),
                "danger" => room.Way(12).StartsWith("13>shed 37>home") && Did("eat", 37, 38),
                _ => Did("eat", 37, 38) && !Did("eat", 0, 37),
            } && (what == "called off" || room.Kept("lunch")), $"{what}: {life}");
            // They looked at the shed once, and don't walk about while they wait.
            if (what is "nothing" or "nothing, saved") Require(!where.Split(' ').Any(w => long.Parse(w.Split('>')[0]) > 9), $"{what}: {life}");
        }
        // Next door they'd have to wait as well. So they only leave in time, and stay in the safe room until then.
        using (var away = new Room(directory, 40, 4, [], 5, ["stew"]))
        {
            away.Promise("lunch", "eat", 20, 24, period: 24);
            string life = away.To(10 * 24);
            Require(Enumerable.Range(0, 9).All(i => away.Log.Any(e => e.Kind == "act" && e.Tick == 20 + 24 * i)), $"Lunch next door: {life}");
        }
        // Somebody with a goal of their own keeps their lunches as well. There are two of them, so they'd have to think about it.
        using (var goal = new Room(directory, 40, 2, ["stew"], 5))
        {
            goal.Promise("lunch", "eat", 9, 11, period: 12);
            goal.Game.ReportNeedDelta(new("room", "sad", "ada", "fun", -10, 0, "guild", "sad"));
            Require(goal.Game.SetAmbition(new("ada", "fun", 1, 1_000) { Rivals = [new("pay", 1_000)] }), "Setup: a goal.");
            string life = goal.To(9 + 12 * 10);
            Require(Enumerable.Range(0, 10).All(i => goal.Log.Any(e => e.Kind == "act" && e.Tick == 9 + 12 * i)), $"With a goal: {life}");
        }
        // A lunch opens in every tick. They don't put off the one that's open for the next one, also if none of them is worth what it costs.
        foreach (int cost in new[] { 0, 20_000 })
        {
            using var many = new Room(directory, 8, 2, ["stew"]);
            for (int i = 0; i < 8; i++) many.Promise("lunch" + i, "eat", i, i + 2, period: 8, cost: cost);
            string life = many.To(100);
            Require(many.Log.First(e => e.Kind == "act").Tick <= 9, $"A lunch in every tick, cost {cost}: {life}");
        }
        // Lunch can be had at any time for a long while. Then they don't wait for it to begin.
        using var any = new Room(directory, 8, 30, ["stew"]);
        any.Promise("lunch", "eat", 37, 500);
        string first = any.To(40);
        Require(any.Log.First(e => e.Kind == "act").Tick == 8 && any.To(70).Length > 0 && any.Kept("lunch"), $"Any time: {first}");
    }
}
