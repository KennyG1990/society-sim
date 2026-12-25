#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>People who report for a long time that they're still at it cost as much per report as at the start (#516).</summary>
internal static class LongRestsContract
{
    private const int Most = 32_768, AfterTrim = 24_576;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static string Answer(Func<object> call)
    {
        try { return JsonSerializer.Serialize(call(), EngineSession.Json); }
        catch (ArgumentException ex) { return "refused: " + ex.Message; }
    }

    private sealed class Inn : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        private long batch;
        internal EngineSession Game { get; private set; }
        internal int Now { get; private set; }
        internal int? Retain { get; }

        internal Inn(string root, string name, int guests, int? retain)
        {
            Retain = retain;
            slot = Path.Combine(root, $"inn-{name}.sim");
            manifest = new(1, "inn", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = "br2",
                Compaction = new CompactionPolicy(8, 8, 8) { RetainSustainedEvents = retain }
            };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("rest", 1_000, 0));
            Game.SetupAutonomy(new([new("inn", [], [])], Execution: "host"));
            Game.DefineSustainedActivity(new("sleep", 1, "inn", 100, 1, 1_000, [new("rest", 1)], StopThreshold: 99, SafeToInterruptBeforeMin: true));
            for (int i = 0; i < guests; i++)
            {
                Game.BindActor(new($"g{i}", $"g{i}", "guest"));
                Game.AddNeed(new($"g{i}", "rest", 10));
                Game.EnrollActor(new($"g{i}", "inn", 80));
            }
            Tick();
        }

        internal void Tick()
        {
            while (!Game.AdvanceAutonomy(new(Now + 1, 512, ++batch)).CaughtUp) { }
            Now++;
        }

        internal SustainedActivityDecision? At(string who) => Game.SustainedActivityStatus(new(who)).Active.SingleOrDefault();

        internal string Report(SustainedActivityReport report) => Answer(() => Game.ReportSustainedActivity(report));

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        /// <summary>Everything the save says about it. Also when the world plays on.</summary>
        internal string Saved()
        {
            using var copy = EngineSession.OpenFromBytes(manifest, Game.ExportCheckpointBytes(out _));
            var events = Events(copy).Select(e => JsonSerializer.Serialize(e, EngineSession.Json)).Order(StringComparer.Ordinal);
            return string.Join('\n', events) + JsonSerializer.Serialize(copy.SustainedActivityStatus(new(IncludeHistory: true)), EngineSession.Json);
        }

        private static object Field(object of, string name) => of.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(of)!;

        private static List<SustainedActivityReport> Events(EngineSession game)
        {
            var found = new List<SustainedActivityReport>();
            foreach (object e in ((IDictionary)Field(Field(game, "behavior"), "usedSustainedEvents")).Values)
                found.Add((SustainedActivityReport)e.GetType().GetProperty("Report")!.GetValue(e)!);
            return found;
        }

        internal List<SustainedActivityReport> Kept() => Events(Game);

        /// <summary>The counts must be what counting everything again gives.</summary>
        internal void CheckCounts()
        {
            object behavior = Field(Game, "behavior");
            var running = Game.SustainedActivityStatus().Active.ToDictionary(a => a.ActorId, a => a.OccurrenceId);
            var kept = Kept();
            bool Runs(SustainedActivityReport e) => running.GetValueOrDefault(e.ActorId) == e.OccurrenceId;
            var expected = kept.Where(Runs).GroupBy(e => e.ActorId).ToDictionary(g => g.Key, g => g.Count());
            var counted = (Dictionary<string, int>)Field(behavior, "runningSustainedEvents");
            int settled = (int)Field(behavior, "settledSustainedEvents");
            Require(settled == kept.Count(e => !Runs(e)) && counted.Count == expected.Count && expected.All(e => counted.GetValueOrDefault(e.Key) == e.Value),
                $"The counts are wrong at tick {Now}: {settled} settled, {counted.Values.Sum()} running, {kept.Count} kept.");
        }

        public void Dispose() => Game.Dispose();
    }

    internal static void Check(string root)
    {
        CheckCost(root);
        CheckLost(root);
        for (int seed = 1; seed <= 6; seed++) CheckAnswers(root, seed);
        Console.WriteLine("PASS: LongRests (#516) reports of people who are still at it stay as quick as the first ones, and nothing that may be asked for again goes missing.");
    }

    /// <summary>Memory use per report instead of time, because that's the same on a busy computer.</summary>
    private static void CheckCost(string root)
    {
        const int guests = 64, block = 4_096;
        // One more guest only ever naps for a tick, so that something is always over.
        using Inn inn = new(root, "cost", guests + 1, retain: 1_024), reopened = new(root, "cost-reopened", guests + 1, retain: 1_024);
        string cat = $"g{guests}";
        void Nap(int i)
        {
            if (inn.At(cat) is not { } now) return;
            string phase = now.State == "entering" ? "entered" : "released";
            var report = new SustainedActivityReport("inn", $"nap{i}", cat, now.OccurrenceId, "sleep", phase, inn.Now, phase == "entered" ? 0 : 1);
            string said = inn.Report(report);
            Require(said.Contains("\"applied\":true") && reopened.Report(report) == said, $"Nap {i}: {said}");
        }
        string[] nights = [.. Enumerable.Range(0, guests).Select(i => inn.At($"g{i}")!.OccurrenceId)];
        SustainedActivityReport Say(int i) => new("inn", $"e{i}", $"g{i % guests}", nights[i % guests], "sleep", i < guests ? "entered" : "occupied", 1 + i / guests, i / guests);
        var used = new List<long>();
        var trims = new List<int>();
        int most = 0, before = 0;
        for (int i = 0; i < Most + 3 * block; i++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            string said = inn.Report(Say(i));
            long spent = GC.GetAllocatedBytesForCurrentThread() - start;
            Require(said.Contains("\"applied\":true"), $"Report {i}: {said}");
            if (i % block == 0) used.Add(0);
            used[^1] += spent;
            Require(reopened.Report(Say(i)) == said, $"Report {i} must get the same answer in a world that was opened again.");
            if (i % guests != guests - 1) continue;
            Nap(i);
            int kept = inn.Kept().Count;
            if (kept < before - 1_100) trims.Add(kept);
            most = Math.Max(most, before = kept);
            inn.Tick();
            reopened.Tick();
            if (i % 6_400 == 6_399) reopened.Reopen();
        }
        // One search of the whole list for every few thousand reports may show, but not one for each.
        Require(used.Skip(1).All(u => u < used[0] * 3 / 2), $"A report takes more and more: {string.Join(", ", used.Select(u => u / block))} bytes.");
        Require(most > Most - guests && most <= Most && trims.Count == 2 && trims.All(k => k >= AfterTrim && k <= AfterTrim + guests + 1),
            $"At {Most} the oldest must go until {AfterTrim} are left. There were up to {most}, and then {string.Join(", ", trims)}.");
        inn.CheckCounts();
        Require(inn.Saved() == reopened.Saved(), "Opening again must change nothing.");
        reopened.Reopen();
        int last = Most + 3 * block - 1;
        foreach (var world in new[] { inn, reopened })
        {
            // What everyone may still ask for again: how it began, and the newest reports.
            foreach (int i in new[] { 0, guests - 1, last, last - guests, last - AfterTrim + 1_024 + 2 * guests })
                Require(world.Report(Say(i)).Contains("\"applied\":false"), $"Report {i} must still be known: {world.Report(Say(i))}");
            string old = world.Report(Say(guests));
            Require(old.StartsWith("refused: "), $"The oldest one that was overtaken must be gone, and must not count twice: {old}");
        }
    }

    /// <summary>Somebody who is lost in their sleep still has the bed. Only the host knows when it's free.</summary>
    private static void CheckLost(string root)
    {
        using var inn = new Inn(root, "lost", 1, retain: null);
        string night = inn.At("g0")!.OccurrenceId;
        SustainedActivityReport Say(string phase, int since) => new("inn", phase, "g0", night, "sleep", phase, inn.Now, since);
        Require(inn.Report(Say("entered", 0)).Contains("\"applied\":true"), "Setup.");
        inn.Tick();
        foreach (string? open in new[] { null, "unknown" })
        {
            string Lose() => Answer(() => inn.Game.RetireActor(new("inn", "loss", "g0", 1, 0, inn.Now, "lost") { OpenStep = open }));
            Require(Lose().StartsWith("refused: "), $"The bed isn't free yet: {Lose()}");
            if (open == null) continue;
            Require(inn.Report(Say("released", 1)).Contains("\"applied\":true") && Lose() == "true", $"Now it is: {Lose()}");
        }
    }

    /// <summary>People come and go. Whoever keeps everything gives the same answers.</summary>
    private static void CheckAnswers(string root, int seed)
    {
        const int guests = 12, ticks = 220;
        var random = new Random(seed);
        int retain = new[] { 0, 3, 40 }[seed % 3];
        using Inn inn = new(root, $"play-{seed}", guests, retain), reopened = new(root, $"play-{seed}-reopened", guests, retain), all = new(root, $"play-{seed}-all", guests, null);
        var said = new List<(SustainedActivityReport Report, string Answer)>();
        int next = 0, dropped = 0, ended = 0;
        for (int t = 0; t < ticks; t++)
        {
            for (int g = 0; g < guests; g++)
            {
                string who = $"g{g}";
                if (all.At(who) is not { } now) continue;
                // Half of them sleep through, the others are up again after a few ticks.
                int roll = random.Next(100);
                string? phase = now.State switch
                {
                    "entering" => roll < 80 ? "entered" : roll < 90 ? "entryDenied" : null,
                    "occupied" => g % 2 == 0 && roll < 40 ? "released" : roll < 90 ? "occupied" : null,
                    _ => roll < 60 ? "released" : "releaseBlocked"
                };
                if (phase == null) continue;
                int since = phase is "entered" or "entryDenied" ? 0 : all.Now - (int)Began(who);
                var report = new SustainedActivityReport("inn", $"e{next++}", who, now.OccurrenceId, "sleep", phase, all.Now, since, Reason: phase == "released" ? "bell" : null);
                string answer = all.Report(report);
                Require(answer.Contains("\"applied\":true"), $"Setup: {phase} of {who}: {answer}");
                foreach (var world in new[] { inn, reopened })
                    Require(world.Report(report) is var given && given == answer, $"Seed {seed}, tick {t}, {phase} of {who}: expected {answer}, got {given}.");
                said.Add((report, answer.Replace("\"applied\":true", "\"applied\":false")));
                if (phase is "released" or "entryDenied") ended++;
            }
            foreach (var world in new[] { inn, reopened }) world.CheckCounts();
            // Repeats: all of running activities, and the newest ones of those that are over.
            var running = all.Game.SustainedActivityStatus().Active.Select(a => a.OccurrenceId).ToHashSet();
            var newest = said.Where(s => !running.Contains(s.Report.OccurrenceId)).OrderBy(s => s.Report.Tick).ThenBy(s => s.Report.EventId, StringComparer.Ordinal)
                .TakeLast(retain).Select(s => s.Report.EventId).ToHashSet();
            for (int i = 0; i < 6 && said.Count > 0; i++)
            {
                var (report, answer) = said[i < 3 ? random.Next(said.Count) : Math.Max(0, said.Count - 1 - random.Next(60))];
                bool must = running.Contains(report.OccurrenceId) || newest.Contains(report.EventId);
                foreach (var world in new[] { inn, reopened })
                {
                    string given = world.Report(report);
                    Require(given == answer || !must && given.StartsWith("refused: "), $"Seed {seed}, tick {t}: a repeat of {report.EventId} must give {answer}, got {given}.");
                    if (given != answer) dropped++;
                }
            }
            foreach (var world in new[] { inn, reopened, all }) world.Tick();
            if (random.Next(15) == 0) reopened.Reopen();
            if (t % 40 == 39) Require(inn.Saved() == reopened.Saved(), $"Seed {seed}, tick {t}: opening again must change nothing.");
        }
        int settled = inn.Kept().Count(e => all.Game.SustainedActivityStatus().Active.All(a => a.OccurrenceId != e.OccurrenceId));
        Require(settled < Math.Max(2 * retain, retain + 256) + 60 && ended > 300 && dropped > 20, $"Setup: seed {seed} ended {ended}, dropped {dropped}, {settled} settled are left.");

        long Began(string who) => said.Last(s => s.Report.ActorId == who && s.Report.Phase == "entered").Report.Tick;
    }
}
