#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: people find out for themselves why they fail, and what helps.</summary>
internal static partial class InquiryContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message + scene?.Now);
    }

    /// <summary>
    /// A shelf with meals, a back room with crates, and a field. Carrying a crate fills the shelf, harvesting fills the back room.
    /// Only the game knows that. Every seed has its own names and order, so no order of names can help.
    /// </summary>
    private sealed class Town : IDisposable
    {
        internal readonly string Home, Shop, Field, Yard, Shelf, Back, Crop, Broom, Stones, Bed, Bowl;
        internal readonly string Eat, Carry, Harvest, Sweep, Pile, Sleep, Nibble;
        internal readonly string[] People;
        internal readonly List<(long Tick, string Who, string What, bool Ok)> Done = [];
        internal readonly List<(long Tick, string Who, int Fed, int Vigor)> Levels = [];
        internal readonly HostManifest Manifest;
        internal EngineSession Game;
        internal long Tick;
        /// <summary>What the game does when someone has finished something.</summary>
        internal Action<Town, string>? After;
        /// <summary>Set for a game that decides itself whether something works.</summary>
        internal Func<Town, string, bool>? Works;
        internal bool Reopens;
        private readonly string? slot;
        private readonly Dictionary<string, long> supplied = [];
        private long batch;
        private int map;

        internal Town(int seed, int filling = 40, InquiryRule? rule = null, int people = 1, int meals = 3, string? slot = null, string? encoding = null,
            bool host = false, bool nuts = false, CompactionPolicy? compaction = null)
        {
            var random = new Random(seed);
            string Name(string what) => $"{"bcdfghklmnprstvz"[random.Next(16)]}{"aeiou"[random.Next(5)]}{"bcdfghklmnprstvz"[random.Next(16)]}{random.Next(100)}-{what}";
            T[] Mixed<T>(params T[] items) { random.Shuffle(items); return items; }
            (Home, Shop, Field, Yard) = (Name("home"), Name("shop"), Name("field"), Name("yard"));
            (Shelf, Back, Crop, Broom, Stones, Bed) = (Name("shelf"), Name("back"), Name("crop"), Name("broom"), Name("stones"), Name("bed"));
            (Eat, Carry, Harvest, Sweep, Pile, Sleep) = (Name("eat"), Name("carry"), Name("harvest"), Name("sweep"), Name("pile"), Name("sleep"));
            (Bowl, Nibble) = (Name("bowl"), Name("nibble"));
            People = [.. Enumerable.Range(0, people).Select(i => Name($"p{i}"))];
            this.slot = slot;
            Manifest = new(1, $"inquiry-{seed}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding, Compaction = compaction };
            Game = EngineSession.Connect(Manifest, slot);
            if (rule != null) Require(Game.SetInquiry(rule), "The first setting must apply.");
            Game.DefineNeed(new("food", 100, 1));
            Game.DefineNeed(new("rest", 100, 0));
            Game.DefineNeed(new("pride", 10, 0));
            foreach (string r in new[] { "meal", "crate", "corn", "dirt", "rock", "mattress" }) Game.DefineResource(new(r, 1_000_000));
            // Without the setting an action has to be good for something, so there it gives a little pride. They always have plenty of that.
            NeedEffect[] Work(int effort) => rule != null ? [new("rest", -effort)] : [new("rest", -effort), new("pride", 1)];
            foreach (var action in Mixed<ActionRule>(
                new(Eat, 1, "meal", 1, 1, [new("food", filling)]), new(Sleep, 1, "mattress", 1, 6, [new("rest", 60)]),
                new(Carry, 1, "crate", 1, 2, Work(1)), new(Harvest, 1, "corn", 1, 4, Work(2)),
                new(Sweep, 1, "dirt", 1, 2, Work(1)), new(Pile, 1, "rock", 1, 2, Work(1))))
                Require(Game.DefineAction(action).Applied, "Setup: every action must be defined.");
            if (nuts)
            {
                Game.DefineResource(new("nut", 1_000_000));
                Game.DefineAction(new(Nibble, 1, "nut", 1, 1, [new("food", 5)]));
                Give(Bowl, "nut", 1_000_000);
            }
            Give(Shelf, "meal", meals);
            Give(Back, "crate", 2);
            foreach (var (target, resource) in new[] { (Crop, "corn"), (Broom, "dirt"), (Stones, "rock"), (Bed, "mattress") }) Give(target, resource, 1_000_000);
            Game.SetupAutonomy(new([new(Home, Mixed(Shop, Yard), [Bed]), new(Shop, Mixed(Home, Field), Mixed<string>(nuts ? [Shelf, Back, Broom, Bowl] : [Shelf, Back, Broom])),
                new(Field, [Shop], [Crop]), new(Yard, [Home], [Stones])], Execution: host ? "host" : "sim") { AttributeCauses = true });
            foreach (string p in People)
            {
                Game.BindActor(new(p, p, "person"));
                Game.AddNeed(new(p, "food", 60));
                Game.AddNeed(new(p, "rest", 90));
                Game.AddNeed(new(p, "pride", 10));
                Game.EnrollActor(new(p, Home));
            }
            After = (town, what) =>
            {
                if (what == town.Carry) town.Give(town.Shelf, "meal", 5 * town.People.Length);
                if (what == town.Harvest) town.Give(town.Back, "crate", 3);
            };
            Works = host ? (_, _) => true : null;
        }

        internal void Give(string target, string resource, int units)
        {
            supplied[target] = supplied.GetValueOrDefault(target) + 1;
            Game.SupplyTarget(new(target, resource, units, supplied[target]));
        }

        internal void Mark(string site, string tag, bool there) => Game.ReviseHabitat(new(++map, there ? "tag" : "untag", site, tag));
        internal Mind Mind(int person = 0) => Game.ReadAutonomy(new(People[person])).Actor!;
        internal InquiryState? Book(int person = 0) => Mind(person).Inquiry;
        internal int Stock(string target) => Game.ReadBehavior(new(TargetId: target)).Stock!.Units;

        internal Town Run(long until)
        {
            while (Tick < until)
            {
                Tick++;
                for (bool more = true; more;)
                {
                    var now = Game.AdvanceAutonomy(new(Tick, 512, ++batch));
                    foreach (var e in now.Events) Note(e);
                    more = !now.CaughtUp;
                    if (Works == null) continue;
                    foreach (string p in People)
                        if (Game.ReadAutonomy(new(p)).Actor is { Waiting: true, Step: { } step })
                        {
                            Note(Game.RespondAutonomy(new(p, step.Token, step.ActionId == null || Works(this, step.ActionId))));
                            more = true;
                        }
                }
                foreach (string p in People)
                {
                    var levels = Game.ReadBehavior(new(p)).Levels!;
                    Levels.Add((Tick, p, levels.Single(l => l.NeedId == "food").Level, levels.Single(l => l.NeedId == "rest").Level));
                }
                if (Reopens) Reopen();
            }
            return this;
        }

        private void Note(LifeEvent e)
        {
            if (e.Step?.ActionId is not { } action || e.Kind is not ("completed" or "declined")) return;
            Done.Add((e.Tick, e.ActorId, action, e.Kind == "completed"));
            if (e.Kind == "completed") After?.Invoke(this, action);
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(Manifest, slot);
        }

        internal int Times(string action, long from = 0, long to = long.MaxValue) => Done.Count(d => d.What == action && d.Ok && d.Tick > from && d.Tick <= to);
        /// <summary>For how much of the time someone had no food left, in percent.</summary>
        internal double Starving(long from = 0, long to = long.MaxValue)
        {
            var span = Levels.Where(l => l.Tick > from && l.Tick <= to).ToList();
            return 100.0 * span.Count(l => l.Fed == 0) / span.Count;
        }
        internal string Story() => JsonSerializer.Serialize(new { Done = Done.Select(d => $"{d.Tick} {d.Who} {d.What} {d.Ok}"), Levels = Levels.Select(l => $"{l.Fed}/{l.Vigor}"), minds = People.Select((_, i) => Mind(i)) });
        public void Dispose() => Game.Dispose();
    }

    private static readonly InquiryRule Usual = new(1, 32, 12);

    private static RemedyFinding? Remedy(InquiryState? book, string? action, string condition, bool? elsewhere = null) =>
        book?.Remedies.SingleOrDefault(r => r.ActionId == action && r.Condition == condition && r.Elsewhere == elsewhere);

    // Two steps away from the shelf, and nobody tells them. The same settings for every food value.
    private static void TheyFindBothSteps()
    {
        foreach (int filling in new[] { 40, 20, 8 })
            for (int seed = 1; seed <= 10; seed++)
            {
                using var before = new Town(seed, filling).Run(600);
                Require(before.Starving(300) == 100 && before.Times(before.Carry) == 0, $"Setup: without the setting they must starve (seed {seed}, a meal gives {filling}).");
                using var town = new Town(seed, filling, Usual).Run(1_200);
                Require(town.Starving() < 5 && town.Starving(800) < 5, $"They must find out how to fill the shelf (seed {seed}, a meal gives {filling}): {town.Starving():0.0}% without food.");
                Require(town.Times(town.Carry, 800) >= 2 && town.Times(town.Harvest, 600) >= 1, $"They must keep doing both steps (seed {seed}, a meal gives {filling}).");
                Require(Remedy(town.Book(), town.Carry, "short:meal") is { Better: >= 3 } carry && carry.Better > carry.Same &&
                    Remedy(town.Book(), town.Harvest, "short:crate", true) is { Better: >= 1 }, $"They must know what helped (seed {seed}, a meal gives {filling}).");
            }
    }

    // They learn from what they see, even when it's a coincidence.
    private static void TheyCanBeWrongAndNoticeIt()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            using var town = new Town(seed, rule: Usual);
            int lucky = 0;
            var usual = town.After!;
            town.After = (t, what) =>
            {
                if (what == t.Sweep && ++lucky <= 2) t.Give(t.Shelf, "meal", 5);
                usual(t, what);
            };
            while (lucky < 2 && town.Tick < 1_000) town.Run(town.Tick + 1);
            town.Run(town.Tick + 12);
            Require(Remedy(town.Book(), town.Sweep, "short:meal") is { Better: 2 } believed && believed.Better > believed.Same, $"They must believe in sweeping (seed {seed}).");
            long from = town.Tick;
            town.Run(from + 1_200);
            Require(Remedy(town.Book(), town.Sweep, "short:meal") is { } later && later.Same > later.Better, $"They must notice that it stopped helping (seed {seed}).");
            Require(town.Times(town.Carry, from + 600) > town.Times(town.Sweep, from + 600) && town.Starving(from + 600) < 5, $"They must find what does help (seed {seed}).");
        }
    }

    private static void TheyRelearn()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            using var town = new Town(seed, rule: Usual).Run(600);
            Require(town.Times(town.Carry) >= 3, $"Setup: carrying must have helped (seed {seed}).");
            town.After = (t, what) => { if (what == t.Pile) t.Give(t.Shelf, "meal", 5); };
            town.Run(2_400);
            Require(town.Starving(1_200) < 5 && town.Times(town.Pile, 1_200) > town.Times(town.Carry, 1_200),
                $"They must find what helps now (seed {seed}): {town.Starving(1_200):0.0}% without food, {town.Times(town.Pile, 1_200)} times the new way.");
        }
    }

    // Eating fails whenever it's cold in the shop. Only the game knows that. But there are always a few nuts.
    private static void TheyNoticeWhatGoesWithFailure()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            (int Cold, int Warm) Live(InquiryRule? rule)
            {
                using var town = new Town(seed, rule: rule, meals: 100_000, host: true, nuts: true);
                bool cold = false;
                town.Works = (t, what) => what != t.Eat || !cold;
                while (town.Tick < 1_600)
                {
                    town.Mark(town.Shop, "cold", cold = !cold);
                    town.Run(town.Tick + 40);
                }
                if (rule != null)
                {
                    var found = town.Book()!.Failures.Single(f => f.ActionId == town.Eat && f.Condition == "tag:cold");
                    Require(found.FailedWith > 3 * found.WorkedWith && found.WorkedWithout > 3 * found.FailedWithout, $"They must have counted right: {found}.");
                }
                return (town.Done.Count(d => d.What == town.Eat && !d.Ok && d.Tick > 800), town.Times(town.Eat, 800));
            }
            var before = Live(null);
            var now = Live(Usual);
            // Ten cold and ten warm spells.
            Require(now.Cold <= 10, $"They must stop trying in the cold, or try once at most: {now.Cold} times (seed {seed}).");
            Require(now.Warm >= 10 && now.Warm > before.Warm, $"They must eat whenever it's warm: {now.Warm} times, {before.Warm} without the setting (seed {seed}).");
        }
    }

    private static void NothingHelps()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            using var town = new Town(seed, rule: Usual) { After = null }.Run(1_500);
            Require(town.Starving(300) == 100, $"Setup: nothing may help (seed {seed}).");
            Require(town.Levels.All(l => l.Vigor > 0), $"They must still look after themselves (seed {seed}).");
            Require(town.Done.Count(d => d.Tick <= 500 && d.What != town.Eat && d.What != town.Sleep) > 5, $"They must try things (seed {seed}).");
            Require(town.Book()!.Remedies.All(r => r.Better == 0), $"Nothing helped, so nobody may think so (seed {seed}).");
        }
    }

    // They only know what they saw.
    private static void TheyDontKnowWhatTheyDidntSee()
    {
        using var town = new Town(3, rule: Usual) { After = null };
        while (!(town.Mind() is { Inquiry.Questions: { Length: > 0 } open } m && m.Place != town.Shop && open.Any(q => q.SiteId == town.Shop && q.Trial?.DoneAt == null)) && town.Tick < 400)
            town.Run(town.Tick + 1);
        int Better() => town.Book()!.Waits.Where(w => w.Condition == "short:meal").Sum(w => w.Better) + town.Book()!.Remedies.Where(r => r.Condition == "short:meal").Sum(r => r.Better);
        var asked = town.Book()!.Questions.Single(q => q.SiteId == town.Shop && q.Condition == "short:meal");
        Require(asked is { Condition: "short:meal", Seen: 0, Needed: 1 } && asked.SiteId == town.Shop && Better() == 0, $"Setup: they must wonder about the shelf, not {asked}.");
        town.Give(town.Shelf, "meal", 1_000);
        for (int away = 0; ; away++)
        {
            town.Run(town.Tick + 1);
            if (town.Mind().Place == town.Shop)
            {
                Require(away > 0, "Setup: they must have been away for a while.");
                break;
            }
            Require(Better() == 0 && town.Book()!.Questions.Single(q => q.SiteId == town.Shop && q.Condition == "short:meal").Seen == 0 && town.Tick < 800, "Nobody can know about the shelf before they see it.");
        }
        Require(Better() == 1 && !town.Book()!.Questions.Any(q => q.SiteId == town.Shop && q.Condition == "short:meal"), "Once they see it, they know it got better.");
    }

    internal static void Check(string directory)
    {
        TheyFindBothSteps();
        TheyCanBeWrongAndNoticeIt();
        TheyRelearn();
        TheyNoticeWhatGoesWithFailure();
        NothingHelps();
        TheyDontKnowWhatTheyDidntSee();
        ACrowdFeedsItself();
        TheyFindOutWhatTheyLack();
        GuessesLeaveTimeForTheJob();
        NobodyTriesThingsInDanger();
        LateOutcomesKnowHowItWas();
        TheHostSeesWhy();
        SameWhenReopened(directory);
        SameForAnyClock();
        TheLimitsHold();
        TheSetting();
        OffIsOff(directory);
        TheHostGetsCopies();
        WhoLeavesStopsWondering();
        DamagedSaves(directory);
        Scenes(directory);
        WaitingScenes(directory);
        JudgingScenes(directory);
        LivesScenes(directory);
        Console.WriteLine("PASS: #443 people find out why they fail and what helps");
    }
}
