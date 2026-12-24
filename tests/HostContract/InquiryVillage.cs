#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using SocietySim.Hosting;

/// <summary>#443: a village in which everybody takes from the same shelf. One tick is an hour.</summary>
internal static partial class InquiryContract
{
    /// <summary>
    /// A crate gives six meals, a harvest two crates, and a meal lasts 15 hours. The field grows twice what they need.
    /// What one of them brings is soon gone, and somebody else may be the one who sees it.
    /// </summary>
    private sealed class Village : IDisposable
    {
        internal readonly List<(long Tick, string What)> Done = [];
        internal readonly string[] People;
        internal readonly EngineSession Game;
        internal long Tick;
        /// <summary>How often somebody had no food left at noon and midnight, for each day.</summary>
        internal readonly List<double> Hungry = [];
        private readonly Dictionary<string, long> supplied = [];
        private long batch;
        private double grown;

        internal Village(int people, int within, int seed)
        {
            var random = new Random(seed);
            Game = EngineSession.Connect(new(1, $"village-{seed}", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            Game.SetInquiry(new(1, 32, within));
            Game.DefineNeed(new("food", 100, 2));
            Game.DefineNeed(new("rest", 100, 3));
            foreach (string r in new[] { "meal", "crate", "grain", "bed", "broom", "altar" }) Game.DefineResource(new(r, 1_000_000));
            foreach (var a in new ActionRule[] { new("eat", 1, "meal", 1, 1, [new("food", 30)]), new("sleep", 1, "bed", 1, 8, [new("rest", 90)]), new("harvest", 1, "grain", 1, 4, [new("rest", -8)]),
                new("carry", 1, "crate", 1, 1, [new("rest", -3)]), new("sweep", 1, "broom", 1, 1, [new("rest", -2)]), new("pray", 1, "altar", 1, 1, [new("rest", -1)]) }) Game.DefineAction(a);
            int homes = Math.Max(2, people / 4);
            Give("shelf", "meal", people * 6);
            Give("barn", "crate", people * 4);
            Give("field", "grain", people * 4);
            foreach (var (target, resource) in Enumerable.Range(0, homes).Select(h => ($"bed{h}", "bed")).Append(("broom1", "broom")).Append(("altar1", "altar"))) Give(target, resource, 1_000_000);
            Game.SetupAutonomy(new([new("hall", ["yard", "green", .. Enumerable.Range(0, homes).Select(h => $"home{h}")], ["shelf", "broom1"]), new("yard", ["hall", "land"], ["barn"]), new("land", ["yard"], ["field"]),
                new("green", ["hall"], ["altar1"]), .. Enumerable.Range(0, homes).Select(h => new Site($"home{h}", ["hall"], [$"bed{h}"]))], Retention: 24 * 30));
            // Names decide between things worth the same, so every village has other names.
            People = [.. Enumerable.Range(0, people).Select(i => $"p{random.Next(100_000)}-{i}")];
            for (int i = 0; i < people; i++)
            {
                Game.BindActor(new(People[i], People[i], "person"));
                Game.AddNeed(new(People[i], "food", 90));
                Game.AddNeed(new(People[i], "rest", 80));
                Game.EnrollActor(new(People[i], $"home{i / 4 % homes}"));
            }
        }

        private void Give(string target, string resource, int units)
        {
            supplied[target] = supplied.GetValueOrDefault(target) + 1;
            Game.SupplyTarget(new(target, resource, units, supplied[target]));
        }

        internal Village Days(int days)
        {
            for (int day = 0; day < days; day++)
            {
                // A harvest feeds one of them for a week. Nothing grows beyond a month's worth.
                grown += 2 * People.Length * 24 * 2 / 30.0 / 12;
                int room = 3 * People.Length - Game.ReadBehavior(new(TargetId: "field")).Stock!.Units;
                if (grown >= 1 && room > 0) Give("field", "grain", Math.Min((int)grown, room));
                grown -= (int)grown;
                int empty = 0;
                for (int hour = 0; hour < 24; hour++)
                {
                    Tick++;
                    for (bool more = true; more;)
                    {
                        var now = Game.AdvanceAutonomy(new(Tick, 512, ++batch));
                        foreach (string what in now.Events.Where(e => e.Kind == "completed" && e.Step?.ActionId != null).Select(e => e.Step!.ActionId!))
                        {
                            Done.Add((Tick, what));
                            if (what == "harvest") Give("barn", "crate", 2);
                            if (what == "carry") Give("shelf", "meal", 6);
                        }
                        more = !now.CaughtUp;
                    }
                    if (hour % 12 == 6) empty += People.Count(p => Game.ReadBehavior(new(p)).Levels!.Single(l => l.NeedId == "food").Level == 0);
                }
                Hungry.Add(50.0 * empty / People.Length);
            }
            return this;
        }

        internal InquiryState?[] Books => [.. People.Select(p => Game.ReadAutonomy(new(p)).Actor!.Inquiry)];
        public void Dispose() => Game.Dispose();
    }

    // How long an effect may take is only a limit. They find out themselves how long it does take, so a generous limit doesn't starve them.
    private static void ACrowdFeedsItself()
    {
        var runs = new[] { 6, 24, 72 }.SelectMany(within => Enumerable.Range(1, 3).Select(seed => (within, seed))).AsParallel().Select(run =>
        {
            using var village = new Village(16, run.within, run.seed).Days(300);
            return (run.within, run.seed, Hungry: village.Hungry.Skip(150).Average(), Know: village.Books.Count(b => Remedy(b, "carry", "short:meal", true) is { } r && r.Better > r.Same ||
                Remedy(b, "carry", "short:meal") is { } h && h.Better > h.Same));
        }).ToArray();
        Console.WriteLine(string.Join("\n", runs.OrderBy(r => r.within).ThenBy(r => r.seed).Select(r => $"  within {r.within,2} seed {r.seed}: {r.Hungry:0.0}% without food, {r.Know} of 16 know carrying")));
        foreach (var r in runs) Require(r.Hungry < 20, $"They must find out how to feed everybody (withinTicks {r.within}, seed {r.seed}): {r.Hungry:0.0}% without food in the second half.");
    }
}
