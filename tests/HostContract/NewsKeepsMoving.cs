#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#416: people go on passing on news, however long the world runs and whatever else they once heard.</summary>
internal static class NewsKeepsMovingContract
{
    private const int Day = 96;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    // Everybody talks. With one place they are always together, with more they get hungry and meet where the food is.
    private static EngineSession Town(string world, string[] people, int places = 1, string? slot = null, string? encoding = null,
        bool network = false)
    {
        var s = EngineSession.Connect(new(1, world, ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "behavior", "memory", "social", .. network ? ["network"] : Array.Empty<string>()])
        { CheckpointEncoding = encoding }, slot);
        if (s.ReadBehavior(new()).Actors > 0) return s;
        s.DefineNeed(new("food", 100, places == 1 ? 0 : 1));
        s.DefineResource(new("bread", 1_000_000));
        s.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60)]));
        string[] halls = [.. Enumerable.Range(0, places).Select(i => $"hall{i}")];
        foreach (string hall in halls) s.SupplyTarget(new("bread-" + hall, "bread", 1_000_000, 1));
        s.SetupAutonomy(new([.. halls.Select(h => new Site(h, [.. halls.Where(x => x != h)], ["bread-" + h]))], Execution: "sim", Retention: 64));
        for (int i = 0; i < people.Length; i++)
        {
            string id = people[i];
            s.BindActor(new(id, id, "person", Capabilities: ["witness"]));
            s.AddNeed(new(id, "food", places == 1 ? 100 : 50 + i * 7 % 50));
            s.EnrollActor(new(id, halls[i % places]));
            s.RecordSocial(new("talk-" + id, 0, id, "talk", Value: "on"));
        }
        return s;
    }

    private static void AdvanceTo(EngineSession s, long until, bool smallSteps = false)
    {
        for (var now = s.ReadAutonomy(new()); now.Tick < until; now = s.ReadAutonomy(new()))
            s.AdvanceAutonomy(new(smallSteps ? now.Tick + 1 : until, smallSteps ? 8 : 512, now.Batch + 1));
    }

    private static void See(EngineSession s, string who, string thing, long tick, long? until = null, bool secret = false) =>
        Require(s.RecordSocial(new("see-" + thing, tick, who, "see", Subject: thing, Predicate: "state", Value: "new", Until: until, Private: secret)),
            $"Setup: {who} must see {thing}.");

    private static bool Heard(EngineSession s, string who, string thing) => s.ReadSocial(new(who)).Reports.Any(r => r.Origin == "see-" + thing);

    private static int PassedOn(EngineSession s, string[] people, long from, long to) =>
        people.Sum(p => s.ReadSocial(new(p)).Reports.Count(r => r.Hops > 0 && r.Received > from && r.Received <= to));

    /// <summary>Four people see something new every day. Returns how much is passed on in the first and in the last ten days.</summary>
    private static (int First, int Last) Months(bool ends, int days)
    {
        string[] people = [.. Enumerable.Range(0, 12).Select(i => $"p{i:D2}")];
        using var s = Town("news-months", people, places: 3);
        for (int day = 0; day < days; day++)
        {
            for (int i = 0; i < 4; i++) See(s, people[(day * 5 + i * 7) % 12], $"{day}-{i}", day * Day, ends ? (day + 1) * Day : null);
            AdvanceTo(s, (day + 1) * Day);
        }
        return (PassedOn(s, people, 0, 10 * Day), PassedOn(s, people, (days - 10) * Day, days * Day));
    }

    private static void CheckTheTownGoesOnTalking()
    {
        foreach (bool ends in new[] { true, false })
        {
            var (first, last) = Months(ends, 80);
            Require(first > 100, $"Setup: only {first} messages in the first ten days.");
            Require(last > first * 8 / 10, $"News that {(ends ? "ends" : "doesn't end")}: {first} messages in the first ten days, only {last} in the last ten.");
        }
    }

    // What can't be passed on any more must not stand in the way of the one thing that can.
    private static void CheckNothingStandsInTheWay()
    {
        foreach (string clutter in new[] { "expired", "secret" })
        {
            using var s = Town("news-clutter", ["ann", "bo"]);
            s.RecordSocial(new("busy", 0, "bo", "talk", Value: "off"));
            See(s, "ann", "fire", 0);
            for (int i = 0; i < 60; i++) See(s, "ann", $"{clutter}{i}", 0, clutter == "expired" ? 1 : null, clutter == "secret");
            AdvanceTo(s, 5);
            s.RecordSocial(new("free", 5, "bo", "talk", Value: "on"));
            AdvanceTo(s, 40);
            Require(Heard(s, "bo", "fire"), $"Bo never heard about the fire because of 60 {clutter} messages.");
            Require(s.ReadSocial(new("bo")).Reports.Length == 1, $"Bo must not hear anything {clutter}.");
        }
    }

    // The newest comes first, and in the end the listener knows everything.
    private static void CheckOldNewsGetsItsTurn()
    {
        using var s = Town("news-old", ["ann", "bo"]);
        for (int i = 0; i < 50; i++) See(s, "ann", $"thing{i:D2}", 0);
        AdvanceTo(s, 40 * 16);
        var heard = s.ReadSocial(new("bo")).Reports.OrderBy(r => r.Received).Select(r => int.Parse(r.Origin[^2..])).ToArray();
        Require(heard.Length > 20, $"Setup: bo heard only {heard.Length} things.");
        Require(heard.Take(16).All(i => i >= 34), $"The 16 newest come first, not {string.Join(' ', heard.Take(16))}.");
        AdvanceTo(s, 400 * 16);
        Require(s.ReadSocial(new("bo")).Reports.Length == 50, "In the end bo must know all 50 things.");
    }

    // A withdrawal reaches those who heard the news. Somebody who comes later hears neither.
    private static void CheckWithdrawnNews()
    {
        using var s = Town("news-withdrawn", ["ann", "bo", "cy"]);
        s.RecordSocial(new("busy", 0, "cy", "talk", Value: "off"));
        See(s, "ann", "flood", 0);
        AdvanceTo(s, 20);
        Require(Heard(s, "bo", "flood"), "Setup: bo must hear about the flood.");
        s.RecordSocial(new("back", 20, "ann", "withdraw", Reference: "see-flood"));
        AdvanceTo(s, 60);
        Require(s.ReadSocial(new("bo")).Reports.Any(r => r.Retracts == "see-flood"), "Bo must hear that ann took it back.");
        s.RecordSocial(new("free", 60, "cy", "talk", Value: "on"));
        AdvanceTo(s, 200);
        Require(s.ReadSocial(new("cy")).Reports.Length == 0, "Cy must hear nothing about a flood that never was.");
    }

    // A courier tells bo that ann took it back, and only then cy tells bo the news itself. Bo must keep it to themselves.
    private static void CheckTheFasterCourier()
    {
        using var s = Town("news-courier", ["ann", "bo", "cy", "dee"], network: true);
        void Talk(string who, long tick, bool on) => s.RecordSocial(new($"{who}{tick}", tick, who, "talk", Value: on ? "on" : "off"));
        Talk("bo", 0, false);
        Talk("dee", 0, false);
        s.DefineSettlement(new("s1", 0, "hall0"));
        s.DefineSettlement(new("s2", 0, "far"));
        s.DefineRoute(new("r1", 0, "slow", "far", "hall0", 90, 90));
        s.DefineRoute(new("r2", 0, "fast", "far", "hall0", 1, 1));
        See(s, "ann", "fire", 0);
        AdvanceTo(s, 20);
        Require(Heard(s, "cy", "fire"), "Setup: cy must hear about the fire.");
        s.SendDelayedMessage(new("letter", 20, "ann", "bo", "far", "hall0", "slow", SourceEventId: "see-fire"));
        s.SendDelayedMessage(new("sorry", 20, "ann", "bo", "far", "hall0", "fast", Retracts: "letter"));
        AdvanceTo(s, 25);
        Require(s.DeliverDelayedMessages(new("post", 25)).DeliveredMessageIds.SequenceEqual(["sorry"]), "Setup: only the withdrawal must arrive.");
        Talk("ann", 25, false);
        Talk("bo", 25, true);
        AdvanceTo(s, 60);
        Require(Heard(s, "bo", "fire"), "Setup: bo must hear about the fire from cy.");
        Talk("cy", 60, false);
        Talk("dee", 60, true);
        AdvanceTo(s, 120);
        Require(s.ReadSocial(new("dee")).Reports.Length == 0, "Dee must not hear from bo what bo knows was withdrawn.");
    }

    // Ann knows two things, the first ends early. Cy starts to listen at tick 40, and the second ends at some tick around that.
    private static void CheckTheLastTick()
    {
        int heard = 0;
        for (long end = 38; end <= 60; end++)
        {
            using var s = Town("news-end", ["ann", "bo", "cy"]);
            s.RecordSocial(new("busy", 0, "cy", "talk", Value: "off"));
            See(s, "ann", "early", 0, 10);
            See(s, "ann", "late", 0, end);
            AdvanceTo(s, 40);
            s.RecordSocial(new("free", 40, "cy", "talk", Value: "on"));
            AdvanceTo(s, 80);
            Require(Heard(s, "bo", "early") && Heard(s, "bo", "late"), "Setup: bo must hear both in time.");
            var reports = s.ReadSocial(new("cy")).Reports;
            Require(reports.All(r => r.Received < end), $"Cy heard at tick {reports.FirstOrDefault()?.Received} what ended at {end}.");
            heard += reports.Length;
        }
        Require(heard is > 0 and < 20, $"Setup: cy heard it {heard} times. Some ends must come too early and some late enough.");
    }

    // From one to the next, and after four relays it stops.
    private static void CheckTheFourthRelay()
    {
        string[] chain = ["p0", "p1", "p2", "p3", "p4", "p5"];
        using var s = Town("news-chain", chain);
        foreach (string p in chain) s.RecordSocial(new("quiet-" + p, 0, p, "talk", Value: "off"));
        See(s, "p0", "fire", 0);
        for (int i = 1; i < chain.Length; i++)
        {
            long tick = i * 40;
            AdvanceTo(s, tick);
            if (i > 1) s.RecordSocial(new($"stop{i}", tick, chain[i - 2], "talk", Value: "off"));
            s.RecordSocial(new($"tell{i}", tick, chain[i - 1], "talk", Value: "on"));
            s.RecordSocial(new($"hear{i}", tick, chain[i], "talk", Value: "on"));
        }
        AdvanceTo(s, chain.Length * 40);
        Require(string.Concat(chain.Select(p => Heard(s, p, "fire") ? '1' : '0')) == "111110", "Exactly four people after the first must hear it.");
    }

    // The list is cleaned at other times in a world that is reopened or advances tick by tick. Nobody may notice.
    private static void CheckReopening(string root)
    {
        string[] people = [.. Enumerable.Range(0, 8).Select(i => $"p{i}")];
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            var results = new string[2];
            for (int run = 0; run < 2; run++)
            {
                string slot = Path.Combine(root, $"news-{encoding ?? "plain"}-{run}.sim");
                var s = Town("news-reopen", people, 2, slot, encoding);
                for (int step = 0; step < 60; step++)
                {
                    long tick = step * 24;
                    // Some of it ends within the day, some after a week, some never.
                    See(s, people[step * 3 % 8], $"{step}", tick, (step % 3) switch { 0 => tick + 30, 1 => tick + 7 * Day, _ => null });
                    AdvanceTo(s, tick + 24, smallSteps: run == 1);
                    if (run == 0) continue;
                    s.Save();
                    s.Dispose();
                    s = Town("news-reopen", people, 2, slot, encoding);
                }
                results[run] = JsonSerializer.Serialize(people.Select(p => s.ReadSocial(new(p)))) + JsonSerializer.Serialize(s.ReadAutonomy(new()).Tick);
                s.Dispose();
            }
            Require(results[0] == results[1], $"Reopening every six hours and advancing tick by tick changed who said what ({encoding ?? "plain"}).");
        }
    }

    public static void Check(string directory)
    {
        CheckTheTownGoesOnTalking();
        CheckNothingStandsInTheWay();
        CheckOldNewsGetsItsTurn();
        CheckWithdrawnNews();
        CheckTheFasterCourier();
        CheckTheLastTick();
        CheckTheFourthRelay();
        CheckReopening(directory);
        Console.WriteLine("PASS: news keeps moving (#416): 80 days, clutter, old news, withdrawals, ends, relays, reopening");
    }
}
