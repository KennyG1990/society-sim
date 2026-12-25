#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SocietySim.Hosting;

/// <summary>
/// Without danger nothing changes. Someone who remembers roads doesn't always take the shortest way, and that's where the search for
/// other ways could give a different answer. So these random worlds have to go exactly as they did in v6.0.0, apart from what later fixes changed on purpose.
/// </summary>
internal static partial class DangerOnTheWayContract
{
    // The results are from v6.0.0. In 100112 somebody with an order they can't go on with now waits where they are until they have to leave for a job (#464).
    // In 101714 the last step of an order opens at 160, but they won't have the strength for it by then. They no longer wait for it and do the job (#477).
    // In both, and in 100280, 100315 and 100814, whoever has done the job goes back to where they waited with the order (#503).
    // If a change to orders or to remembered roads is meant to alter them, look at a few by hand first.
    private static readonly (int Seed, string Before)[] Habits =
    [
        (100112, "115AE710E718"), (100169, "549D4FB16A6B"), (100185, "8C8B7C3403CE"), (100191, "4D4C66D88F48"), (100280, "EB1D49DF5A8F"),
        (100315, "F8555F95F5EB"), (100330, "4F7623308BB8"), (100541, "9250A6441C1A"), (100814, "E59E3D54ABB4"), (100897, "CDBD9C950AE1"),
        (100987, "AC7D1A2799AF"), (101211, "B66404C3E5EA"), (101399, "F07DB1AD846A"), (101558, "3F5357ED188B"), (101643, "B12C65D9FC61"),
        (101661, "1F695AF0317B"), (101714, "FEB72D7D79C5"), (101857, "B5256030C930"), (102092, "13BDB2DA3DC7"), (102331, "4ED080380C1B"),
        (102353, "5A97630916EE"), (102659, "ED152C7F64B5")
    ];

    private static void WithoutDanger(string root)
    {
        var wrong = Habits.AsParallel().AsOrdered().Select(h => (h.Seed, h.Before, Now: HabitWorld(root, h.Seed))).Where(h => Fingerprint(h.Now) != h.Before).ToList();
        Require(wrong.Count == 0, $"Without danger they must do what they did before: {string.Join(", ", wrong.Select(h => $"({h.Seed}, \"{Fingerprint(h.Now)}\")"))}\n{wrong.FirstOrDefault().Now}");
    }

    private static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];

    // Some roads turned them back while they got to know the place. Then come orders with little time, and they barely have the strength for them.
    private static string HabitWorld(string root, int seed)
    {
        var rng = new Random(seed);
        string[] all = ["home", "hall", "attic", "lane", "shop", "mill"];
        int n = rng.Next(4, 7);
        var roads = new List<string>();
        var pairs = new HashSet<(int, int)>();
        for (int i = 1; i < n; i++)
        {
            int a = rng.Next(i);
            roads.Add($"{all[a]}-{all[i]}:{rng.Next(1, 7)}");
            pairs.Add((a, i));
        }
        for (int i = 0; i < rng.Next(2, 7); i++)
        {
            var (a, b) = (rng.Next(n), rng.Next(n));
            if (a > b) (a, b) = (b, a);
            if (a != b && pairs.Add((a, b))) roads.Add($"{all[a]}-{all[b]}:{rng.Next(1, 9)}");
        }
        string Any() => all[rng.Next(n)];
        using var land = new Land(Path.Combine(root, $"habits-{seed}.sim"), string.Join(' ', roads), pantries: "", decay: rng.Next(1, 4), execution: "host");
        land.Learn([.. all.Take(n).Skip(1)]);
        land.Game.AddNeed(new(Me, "rest", rng.Next(5, 101)));
        land.Game.SetRouteLearning(new(Me, 1, "roads"));
        var bad = roads.Where(_ => rng.Next(3) == 0).Select(r => r.Split(':')[0]).ToHashSet();
        var log = new StringBuilder(string.Join(' ', roads));
        void To(long until, bool learning)
        {
            while (land.Now < until)
            {
                var now = land.Game.AdvanceAutonomy(new(land.Now + 1, 512, land.Game.ReadAutonomy(new()).Batch + 1));
                if (!learning)
                    foreach (var e in now.Events.Where(e => e.Kind is not ("idle" or "awaiting")))
                        log.Append($" {e.Tick}:{e.Kind}@{e.SiteId}>{e.Step?.Destination}/{e.Step?.Purpose}/{e.Step?.ActionId}{e.Step?.Work?.Operation}");
                if (land.Mind is not { Waiting: true, Step: { } step } mind) continue;
                bool refuse = learning && step.Destination != mind.Place && (bad.Contains($"{mind.Place}-{step.Destination}") || bad.Contains($"{step.Destination}-{mind.Place}")) && rng.Next(3) > 0;
                land.Game.RespondAutonomy(new(Me, step.Token, !refuse) { Work = refuse || step.Work is not { } work ? null : new(work.OrderId, work.SubjectId, work.Quantity, work.Output, mind.Place, "guild") });
            }
        }
        for (int i = 0; i < rng.Next(3, 9); i++)
        {
            land.Commit("go" + i, 100, Any(), lead: true, action: "look", ticks: 40);
            To(land.Now + 25, true);
        }
        var reports = new Dictionary<string, int>();
        for (int k = 0; k < 4; k++)
        {
            long now = land.Now;
            int strength = rng.Next(10, 90), has = land.Level("food");
            if (strength != has) land.Game.ReportNeedDelta(new("danger", $"set-{k}", Me, "food", strength - has, now, "host", "set"));
            Operation Op(string id, string from, string to) => new(id, from, to, rng.Next(1, 4), rng.Next(3) == 0 ? "needle" : null, Start: rng.Next(3) == 0 ? now + rng.Next(1, 25) : 0,
                End: rng.Next(3) == 0 ? now + rng.Next(3, 40) : null, Effects: [new("food", -rng.Next(1, 30))]);
            try { land.Game.DefineProcedure(new("coats" + k, 1, rng.Next(3) == 0 ? [Op("cut", "raw", "whole")] : [Op("cut", "raw", "torn"), Op("sew", "torn", "whole")])); }
            catch (ArgumentException) { continue; } // It has to start before it ends.
            foreach (string place in all.Take(n).Where(_ => rng.Next(2) == 0))
                land.Game.ReportFacility(new(Me, place, "guild", reports[place] = reports.GetValueOrDefault(place) + 1, now, true, true, rng.Next(3) > 0 ? ["needle"] : []));
            try { land.Game.OpenOrder(new("o" + k, Me, "coat" + k, 1, "raw", "coats" + k, 1, "whole", Any(), "guild", now + rng.Next(4, 45), Importance: rng.Next(20, 101))); }
            catch (ArgumentException) { continue; } // They may still have the last one in hand.
            if (rng.Next(3) == 0) land.Commit("job" + k, rng.Next(1, 101), Any(), ticks: rng.Next(3, 20), wait: rng.Next(0, 30));
            To(now + 50, false);
        }
        return log.ToString();
    }
}
