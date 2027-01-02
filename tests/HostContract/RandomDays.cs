#nullable enable
using SocietySim.Hosting;

/// <summary>
/// Random days of one person: a few places in a row, chores that some of them hold only once or twice, promises that are open now or later, tips that are right or wrong, sometimes work for one or two groups, hunger, or little strength.
/// The same seed is always the same day. If a rule only matters in one day out of a hundred, look for such days with and without it, and keep the shortest as a scene.
/// </summary>
internal static class RandomDays
{
    /// <param name="World">Everything that was drawn, to read it.</param>
    /// <param name="Did">What they did, and when it was done, counted from when they've looked around and the promises begin.</param>
    /// <param name="Kept">The importance of all the promises they kept, together. Work for a group isn't in it.</param>
    internal sealed record Day(string World, string Did, int Kept);

    internal static Day Play(int seed)
    {
        var d = new Random(seed); int n = d.Next(3, 6); int[] roads = [.. Enumerable.Range(0, n - 1).Select(_ => d.Next(1, 7))]; int home = d.Next(n); bool bread = d.Next(3) == 0, tired = d.Next(4) == 0;
        var world = new List<string> { $"roads {string.Join(",", roads)} home {home}{(bread ? " hungry" : "")}{(tired ? " tired" : "")}" }; var did = new List<string>();
        using var game = EngineSession.Connect(new(1, "days", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); long batch = 0; int map = 0; long Now() => game.ReadAutonomy(new()).Tick;
        void Thing(string id, string action, int stock, int duration, params NeedEffect[] effects) { game.DefineResource(new(id, 90_000)); game.DefineAction(new(action, 1, id, 1, duration, effects)); game.SupplyTarget(new(id, id, stock, 1)); }
        void To(long until, long zero)
        {
            while (Now() < until)
            {
                long next = Now() + 1; AdvanceResult done;
                do foreach (var e in (done = game.AdvanceAutonomy(new(next, 512, ++batch))).Events) { if (e.Kind == "completed" && e.Step?.ActionId?.StartsWith("do-", StringComparison.Ordinal) == true) did.Add($"{e.Step.ActionId[3..]}@{e.Tick - zero}"); } while (!done.CaughtUp);
            }
        }

        foreach (string need in new[] { "strength", "use", "rest" }) game.DefineNeed(new(need, 100, 0)); game.DefineNeed(new("food", 100, 1, 3)); Thing("bread", "eat", 90_000, 1, new NeedEffect("food", 90));
        var chores = new List<(string Id, int Place, int Duration)>();
        for (int i = 0; i < 5; i++)
        {
            string id = "w" + (seed % 2 == 0 ? i : 4 - i); int place = d.Next(n), duration = d.Next(1, 7), stock = d.Next(4) switch { 0 => 1, 1 => 2, _ => 90_000 };
            Thing(id, "do-" + id, stock, duration, tired ? [new("use", 1), new("strength", -30)] : [new("use", 1)]); chores.Add((id, place, duration)); world.Add($"{id}@{place} takes {duration}{(stock < 9 ? $", there's {stock}" : "")}");
        }
        for (int i = 0; i < n; i++) Thing("view" + i, "look" + i, 90_000, 1, new NeedEffect("use", 1));
        game.SetupAutonomy(new([.. Enumerable.Range(0, n).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(k => k >= 0 && k < n).Select(k => "p" + k)], [.. chores.Where(c => c.Place == i).Select(c => c.Id), "view" + i, .. bread && i == home ? new[] { "bread" } : []]) { Attributes = new() { ["places"] = 1 } })], Retention: 5_000));
        for (int i = 0; i < roads.Length; i++) foreach (var (a, b) in new[] { (i, i + 1), (i + 1, i) }) game.ReviseHabitat(new(++map, "connect", "p" + a, "p" + b, roads[i]));
        game.BindActor(new("ada", "ada", "person", Affiliations: ["north", "south"])); foreach (var (need, level) in new[] { ("strength", tired ? d.Next(30, 101) : 100), ("use", 100), ("rest", 100), ("food", bread ? 60 : 100) }) game.AddNeed(new("ada", need, level)); game.EnrollActor(new("ada", "p" + home));

        // She sees most of the places first, and is at home again.
        for (int i = 0; i < n; i++)
        {
            if (i != home && d.Next(4) == 0) continue;
            game.SetCommitment(new("ada", "look" + i, "guild", 1, "look" + i, Now(), Now() + 40, 90, "view" + i)); game.ReportDirection(new("ada", "look" + i, 1, 1, Now(), Now() + 100, "p" + i, "view" + i, "town", "reported")); To(Now() + 40, 0);
        }
        long zero = Now(); did.Clear(); int promises = d.Next(2, 6); var promised = new List<(string Id, int From, int Until, int Importance)>();
        if (d.Next(5) < 2) foreach (string group in d.Next(2) == 0 ? new[] { "north" } : ["north", "south"])
        {
            var chore = chores[d.Next(5)]; int importance = d.Next(1, 10) * 10, within = d.Next(8, 30); world.Add($"{group}: {chore.Id} every {within} for {importance}");
            game.SetGroupPlan(new(group, 1, "p0", [new("rest", "places", 60) { Enough = 9 }]) { Importance = importance, PressingImportance = importance }); game.OfferProject(new(group, "job", 1, ["rest"]) { ActionId = "do-" + chore.Id, TargetId = chore.Id, Within = within });
        }
        for (int i = 0; i < promises; i++)
        {
            var chore = chores[d.Next(5)]; int start = d.Next(2) == 0 ? 0 : d.Next(1, 40), end = start + chore.Duration + d.Next(0, 26), importance = d.Next(1, 10) * 10; end = Math.Max(end, (int)(Now() - zero) + chore.Duration + 1); string goal = "g" + (seed % 3 == 0 ? promises - i : i);
            game.SetCommitment(new("ada", goal, "guild", 1, "do-" + chore.Id, zero + start, zero + end, importance, chore.Id)); world.Add($"{chore.Id} {start}-{end} for {importance}"); promised.Add((chore.Id, start + chore.Duration, end, importance));
            if (d.Next(3) == 0) { int place = d.Next(4) == 0 ? d.Next(n) : chore.Place; game.ReportDirection(new("ada", goal, 1, 1, Now(), zero + 200, "p" + place, chore.Id, "town", "reported")); world.Add($"told it's at {place}"); }
            if (d.Next(4) == 0) To(Now() + d.Next(1, 6), zero);
        }
        To(zero + 90, zero); int kept = 0; var done = did.Select(e => e.Split('@')).Select(e => (Id: e[0], At: int.Parse(e[1]))).ToList();
        foreach (var p in promised.OrderByDescending(p => p.Importance).ThenBy(p => p.Until)) { int i = done.FindIndex(e => e.Id == p.Id && e.At >= p.From && e.At <= p.Until); if (i >= 0) { done.RemoveAt(i); kept += p.Importance; } }
        return new(string.Join("; ", world), string.Join(" ", did), kept);
    }
}
