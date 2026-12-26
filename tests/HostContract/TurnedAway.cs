#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Whoever is turned away every time where they want to do something for a long time learns from it, and looks for something else (#557).</summary>
internal static class TurnedAwayContract
{
    private const string Who = "ann";
    private static HostManifest World(string? encoding = null) => new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" }) FindsTheSpring(Path.Combine(directory, $"spring-{encoding}.sim"), encoding);
        AFewTimes();
        NothingElse();
        TheOtherInn();
        NewRules();
        NoBetterThanBefore();
        OpenByNow();
        RegularGuest();
        OnlyOnce();
        OnceAround();
        ManyNights(Path.Combine(directory, "nights.sim"));
        FortyInns(Path.Combine(directory, "forty.sim"));
        NobodySaidNo(Path.Combine(directory, "fire.sim"));
        Parallel.For(0, 24, new() { MaxDegreeOfParallelism = 4 }, seed => AnyDoorkeeper(Path.Combine(directory, $"any-{seed}.sim"), seed));
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Console.WriteLine("PASS: #557 whoever is turned away every time looks for something else");
    }

    /// <summary>One tired person, and a game that decides each time whether they get in.</summary>
    private sealed class Town : IDisposable
    {
        private readonly HostManifest world;
        private readonly string? slot;
        private readonly Func<string, long, bool> open;
        private int reports;
        private long reported;
        internal EngineSession Game { get; private set; }
        internal long Now => Game.ReadAutonomy(new()).Tick;
        /// <summary>What happened: "3:inn no", "3:inn in" or "4>road".</summary>
        internal List<string> Log { get; } = [];
        internal Mind Ann => Game.ReadAutonomy(new(Who)).Actor!;

        internal Town(string roads, string stays, Func<string, long, bool> open, int retention = 100, string? slot = null, string? encoding = null, int decay = 1, string home = "inn")
        {
            (this.open, this.slot, world) = (open, slot, World(encoding));
            Game = EngineSession.Connect(world, slot);
            Game.DefineNeed(new("rest", 100, decay));
            var ways = roads.Split(' ').Select(r => r.Split('-')).SelectMany(p => new[] { (From: p[0], To: p[1]), (From: p[1], To: p[0]) }).ToArray();
            Game.SetupAutonomy(new([.. ways.Select(w => w.From).Distinct().Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], []))], Execution: "host", Retention: retention));
            foreach (string stay in stays.Split(' ')) Define(stay);
            Game.BindActor(new(Who, Who, "person")); Game.AddNeed(new(Who, "rest", 40)); Game.EnrollActor(new(Who, home));
        }

        /// <summary>The place has the same name as what they do there.</summary>
        internal void Define(string place, int version = 1) =>
            Game.DefineSustainedActivity(new(place, version, place, 1, 1, 50, [new("rest", 20)], StopThreshold: 95, SafeToInterruptBeforeMin: true));

        internal Town To(long until, bool reopen = false)
        {
            for (int rounds = 0; Now < until; rounds++)
            {
                Require(rounds < 5_000, $"The clock stands still at {Now}. {JsonSerializer.Serialize(Ann)} {JsonSerializer.Serialize(Game.SustainedActivityStatus(new(Who)))}");
                Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1));
                for (int guard = 0; guard < 20; guard++)
                {
                    if (Ann is { Waiting: true, Step: { } step }) { Game.RespondAutonomy(new(Who, step.Token, true)); Log.Add($"{Now}>{Ann.Place}"); continue; }
                    if (Game.SustainedActivityStatus(new(Who)).Active.SingleOrDefault() is not { } stay) break;
                    if (stay.State == "entering")
                    {
                        bool may = open(stay.ActivityId, Now);
                        Report(stay, may ? "entered" : "entryDenied");
                        Log.Add($"{Now}:{stay.ActivityId} {(may ? "in" : "no")}");
                        continue;
                    }
                    if (reported < Now) Report(stay, stay.State == "releasing" ? "released" : "occupied");
                    if (Game.SustainedActivityStatus(new(Who)).Active.SingleOrDefault() is { State: "releasing" } done) { Report(done, "released"); continue; }
                    break;
                }
                if (reopen) { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(world, slot); }
            }
            return this;
        }

        private void Report(SustainedActivityDecision stay, string phase)
        {
            reported = Now;
            Game.ReportSustainedActivity(new("town", $"r{reports++}-{Now}", Who, stay.OccurrenceId, stay.ActivityId, phase, Now,
            Elapsed: phase is "entered" or "entryDenied" ? 0 : (int)(Now - stay.StartedAt), SafeInterrupt: true));
        }

        internal int Count(string what) => Log.Count(l => l.EndsWith(what));
        public override string ToString() => string.Join(" ", Log.Take(40));
        public void Dispose() => Game.Dispose();
    }

    // The inn turns her away every time. She tries it three times, looks around and finds the spring.
    private static void FindsTheSpring(string slot, string? encoding)
    {
        static bool Open(string place, long now) => place != "inn";
        using var town = new Town("inn-road road-spring", "inn spring", Open).To(80);
        Require(town.Log[..3].All(l => l.EndsWith("inn no")) && town.Log[3].EndsWith(">road") && town.Count("inn no") is >= 3 and < 12 && town.Count("spring in") > 2, $"Three times, then the spring: {town}");
        Require(town.Ann.Stays is [{ ActivityId: "inn", Wins: 0, FailedAt: not null }], "She remembers it.");
        string before = JsonSerializer.Serialize(town.Ann);
        town.Ann.Stays![0] = new("inn", 1, 9, 9);
        Require(JsonSerializer.Serialize(town.Ann) == before, "What a game gets is a copy.");
        using var again = new Town("inn-road road-spring", "inn spring", Open, slot: slot, encoding: encoding).To(80, reopen: true);
        Require(again.ToString() == town.ToString() && JsonSerializer.Serialize(again.Ann) == before, $"{encoding}: the save has all of it.");
    }

    // Twice is no reason to look for something else. And who has never been turned away has nothing about it in the save.
    private static void AFewTimes()
    {
        int tries = 0;
        using var town = new Town("inn-road road-spring", "inn spring", (place, _) => place != "inn" || ++tries > 2).To(100);
        Require(town.Log[..3].Select(l => l[(l.IndexOf(':') + 1)..]).SequenceEqual(["inn no", "inn no", "inn in"]) && town.Count(">road") == 0, $"She stays at the inn: {town}");
        Require(town.Ann.Stays is [{ Losses: 2, FailedAt: null, Wins: > 1 }], $"And she remembers that, too: {JsonSerializer.Serialize(town.Ann.Stays)}");
        using var welcome = new Town("inn-road road-spring", "inn spring", (_, _) => true).To(100);
        Require(welcome.Ann.Stays == null && welcome.Count("inn in") > 1, "Nobody has turned her away.");
    }

    // There's nothing else. She looks around whenever she has forgotten the road, and in between she keeps trying. When they let her in, she stays.
    private static void NothingElse()
    {
        using var town = new Town("inn-road road-barn", "inn", (_, now) => now >= 500, retention: 30).To(480);
        int before = town.Count("inn no");
        Require(before > 5 && town.Count(">barn") > 5, $"She looks around {town.Count(">barn")} times, and still tries it: {before} times. {town}");
        town.To(620);
        Require(town.Count("inn in") > 0, $"Then she gets in: {string.Join(" ", town.Log.TakeLast(20))}");
    }

    // She knows both, and the nearer one is better at first. After one refusal she expects less of it, so she goes to the other.
    private static void TheOtherInn()
    {
        using var town = new Town("inn-road road-spring", "inn", (place, _) => place != "inn").To(1);
        town.Define("spring");
        town.Dispose();
        using var both = new Town("inn-spring", "spring", (place, _) => place != "inn");
        // She has seen the spring and is back when the inn opens.
        both.To(60);
        both.Define("inn");
        both.To(200);
        Require(both.Count("inn no") == 1 && both.Count("spring in") > 2, $"Once is enough: {both}");
    }

    // The inn has new rules, so what she knows of the old ones no longer counts.
    private static void NewRules()
    {
        bool open = false;
        using var town = new Town("inn-road road-spring", "inn spring", (place, _) => open || place != "inn", retention: 1_000).To(40);
        int before = town.Count("inn no");
        Require(town.Count("spring in") > 1, $"Setup: she goes to the spring. {town}");
        open = true;
        town.Define("inn", version: 2);
        town.To(120);
        Require(town.Count("inn in") > 1 && town.Ann.Stays is [{ Version: 1, Losses: var losses }] && losses == before, $"Next time she takes the inn, which is nearer: {town}");
    }

    // She was turned away once and has got in many times since. That makes the inn as good as any other, but no better. So of two that are as far, it's the first on the list, as for everybody.
    private static void NoBetterThanBefore()
    {
        int tries = 0;
        using var town = new Town("home-bath home-inn", "inn", (place, _) => place != "inn" || ++tries > 1, retention: 5_000, home: "home").To(300);
        Require(town.Ann is { Stays: [{ Losses: 1, Wins: > 5 }] } && town.Count(">bath") > 0, $"Setup: she knows both places. {town}");
        town.Define("bath");
        town.To(400);
        Require(town.Count("bath in") > 0 && town.Log.SkipWhile(l => !l.EndsWith("bath in")).All(l => !l.Contains("inn")), $"It's the bath from now on: {string.Join(" ", town.Log.TakeLast(12))}");
    }

    // She soon forgets what she has seen, so there's always something to look at. But she also forgets that the inn never let her in, and tries it again. By then it's open.
    private static void OpenByNow()
    {
        using var town = new Town("inn-a a-b b-c c-d d-e e-f f-inn", "inn", (_, now) => now >= 200, retention: 6).To(260);
        Require(town.Count("inn no") > 5 && town.Count("inn in") > 0, $"She gets in: {string.Join(" ", town.Log.TakeLast(30))}");
    }

    // She has slept at the inn since the start. One evening it's full a few times. She waits for it instead of leaving for good.
    private static void RegularGuest()
    {
        foreach (int full in new[] { 1, 3, 5, 20 })
        {
            int refused = 0;
            using var town = new Town("inn-road road-spring", "inn", (_, now) => now < 200 || ++refused > full, retention: 30).To(300);
            Require(town.Count("inn in") > 5 && town.Log.All(l => !l.Contains('>')) && town.Ann.Stays is [{ Wins: > 1, FailedAt: null }], $"Full {full} times: {string.Join(" ", town.Log.TakeLast(30))}");
        }
    }

    // After hundreds of nights the first refusal still fits into her record. And what's new about the inn says nothing about how it was before.
    private static void ManyNights(string slot)
    {
        File.Delete(slot);
        bool open = true;
        using var town = new Town("inn-road", "inn", (_, _) => open, slot: slot, decay: 5).To(3_000);
        Require(town.Count("inn in") > 130, $"Setup: {town.Count("inn in")} nights.");
        open = false;
        for (int i = 0; i < 40; i++) town.To(town.Now + 1, reopen: true);
        Require(town.Ann.Stays is [{ Wins: > 10, Losses: > 0 }], $"She remembers them: {JsonSerializer.Serialize(town.Ann.Stays)}");
        town.Define("inn", version: 2);
        town.To(town.Now + 3);
        Require(town.Ann.Stays!.Single(s => s.Version == 2) is { Wins: 0, Losses: > 0 }, $"The new rules: {JsonSerializer.Serialize(town.Ann.Stays)}");
    }

    // The bath let her in once and never again. The inn is as near. She expects less of the bath each time, so she soon goes to the inn.
    private static void OnlyOnce()
    {
        int tries = 0;
        using var town = new Town("home-bath home-inn", "bath inn", (place, _) => place == "inn" || ++tries == 1, retention: 5_000, home: "home").To(300);
        Require(town.Count("bath in") == 1 && town.Count("bath no") == 6 && town.Count("inn in") > 3, $"Not to the bath for good: {town}");
    }

    // Forty inns, and none lets her in. The more she has looked at in vain, the more often she tries one again before the next new one. She remembers the last 32, and that can be saved.
    private static void FortyInns(string slot)
    {
        string[] inns = [.. Enumerable.Range(10, 40).Select(i => "i" + i)];
        File.Delete(slot);
        using var town = new Town(string.Join(" ", inns.Select(i => "home-" + i)), string.Join(" ", inns), (_, _) => false, retention: 5_000, slot: slot, home: "home");
        for (int until = 100; until <= 1_400; until += 100) town.To(until - 1).To(until, reopen: true);
        Require(town.Log.Where(l => l.EndsWith(" no")).Select(l => l.Split(':', ' ')[1]).Distinct().Count() > 32 && town.Ann.Stays!.Length == 32, $"{town.Ann.Stays!.Length} inns. {town}");
    }

    // She has asked to come in when the fire breaks out, so she leaves. Nobody has turned her away. And whoever is gone remembers none of it.
    private static void NobodySaidNo(string slot)
    {
        File.Delete(slot);
        using var town = new Town("inn-road", "inn", (_, _) => false, slot: slot);
        town.Game.AdvanceAutonomy(new(1, 512, 1));
        Require(town.Game.SustainedActivityStatus(new(Who)).Active is [{ State: "entering" }], "Setup: she's at the door.");
        town.Game.ReportHazard(new("fire", "site", 100, "fire", town.Now, 5_000, 1, "watch", ["inn"]));
        town.Game.AdvanceAutonomy(new(3, 512, 2));
        Require(town.Game.SustainedActivityStatus(new(Who)).Active.Length == 0 && town.Ann.Stays == null, $"She has left by herself: {JsonSerializer.Serialize(town.Ann.Stays)}");
        using var other = new Town("inn-road", "inn", (_, _) => false).To(3);
        Require(other.Ann.Stays is { Length: 1 }, "Setup: turned away.");
        other.Game.ReportHazard(new("fire", "site", 100, "fire", other.Now, 5_000, 1, "watch", ["inn"]));
        other.To(other.Now + 5);
        Require(other.Game.RetireActor(new("town", "gone", Who, 1, 0, other.Now, "died")), "Setup: she dies.");
        Require(other.Ann is { RetiredAt: not null, Stays: null }, "It's over.");
    }

    // It takes her exactly as long to walk once around as she remembers things. So when she's back she gives it another try.
    private static void OnceAround()
    {
        using var town = new Town("inn-a a-b b-c c-d d-e e-f f-inn", "inn", (_, _) => false, retention: 9).To(60);
        long[] tries = [.. town.Log.Where(l => l.EndsWith(" no")).Select(l => long.Parse(l.Split(':')[0]))];
        Require(tries.Length > 3 && tries[3] - tries[2] == 9, $"Tries at {string.Join(" ", tries)}: {town}");
    }

    // A doorkeeper who decides by the dice, compared with a plain list of how it went.
    private static void AnyDoorkeeper(string slot, int seed)
    {
        var random = new Random(seed);
        int chance = random.Next(0, 101), retention = random.Next(5, 200);
        var record = new Dictionary<string, (int Wins, int Losses, long? Failed)>();
        var guest = new Dictionary<string, int>();
        using var town = new Town("inn-road road-spring spring-hut inn-hut", "inn spring hut", (place, now) =>
        {
            bool may = random.Next(100) < chance;
            if (!may || record.ContainsKey(place))
            {
                // The first time counts how often she had been there before.
                var (wins, losses, _) = record.TryGetValue(place, out var known) ? known : (guest.GetValueOrDefault(place), 0, null);
                if (wins + losses >= 64) { wins /= 2; losses /= 2; }
                wins += may ? 1 : 0;
                record[place] = (wins, losses + (may ? 0 : 1), may ? null : now);
            }
            if (may) guest[place] = guest.GetValueOrDefault(place) + 1;
            return may;
        }, retention, slot, seed % 2 == 0 ? "br2" : null, decay: random.Next(1, 4));
        for (int part = 1; part <= 9; part++)
        {
            // The last tick of each part ends in a save that's opened again.
            town.To(part * 40 - 1).To(part * 40, reopen: true);
            var stays = town.Ann.Stays ?? [];
            Require(stays.Length == record.Count && stays.All(s => record[s.ActivityId] == (s.Wins, s.Losses, s.FailedAt)), $"Seed {seed}, up to {part * 40}: {JsonSerializer.Serialize(stays)} instead of {string.Join(" ", record)}");
        }
        town.Dispose();
        File.Delete(slot);
    }

    private static void BrokenSaves(string slot)
    {
        new Town("inn-road road-spring", "inn spring", (place, _) => place != "inn", slot: slot).To(9, reopen: true).Dispose();
        void Broken(Action<JsonArray> edit, string why = "Invalid saved experience.") => SaveEdits.Refuse(World(), slot, why, save => edit(save["behavior"]!["autonomy"]!["minds"]![0]!["stays"]!.AsArray()));
        Broken(stays => stays.Clear());
        Broken(stays => stays.Add(stays[0]!.DeepClone()));
        Broken(stays => stays[0] = null, "A row is empty.");
        Broken(stays => stays[0]!["activityId"] = "cave");
        foreach (int version in new[] { 0, 2 }) Broken(stays => stays[0]!["version"] = version);
        foreach (int wins in new[] { -1, 65 }) Broken(stays => stays[0]!["wins"] = wins);
        foreach (int losses in new[] { -1, 0, 65 }) Broken(stays => stays[0]!["losses"] = losses);
        Broken(stays => (stays[0]!["wins"], stays[0]!["losses"], stays[0]!["failedAt"]) = (5, -1, null));
        Broken(stays => (stays[0]!["wins"], stays[0]!["losses"], stays[0]!["failedAt"]) = (-1, 5, null));
        foreach (int failed in new[] { -1, 10 }) Broken(stays => stays[0]!["failedAt"] = failed);
        // Turned away without a refusal, and never let in without one.
        Broken(stays => (stays[0]!["wins"], stays[0]!["losses"]) = (3, 0));
        Broken(stays => stays[0]!["failedAt"] = null);
        SaveEdits.Open(World(), slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!["stays"]![0]!["wins"] = 3);
        SaveEdits.Open(World(), slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject().Remove("stays"));
    }
}
