#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SocietySim.Hosting;

/// <summary>#548: a liar doesn't know what others have told the listener, so they lie to people who know better, and can be caught.</summary>
internal static class WhoLiesToWhomContract
{
    private static readonly string[] People = ["ann", "lou", "tim", "zoe"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest World(string? encoding, params string[] more) =>
        new(1, "lies", ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"], ["identity", "social", .. more]) { CheckpointEncoding = encoding };

    private static readonly Disposition Liar = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10);

    private static EngineSession Start(HostManifest world, string slot, string[] liars, int caution = 10)
    {
        var s = EngineSession.Connect(world, slot);
        foreach (string who in People)
        {
            s.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            s.RecordSocial(new($"talk-{who}", 0, who, "talk", Value: "on"));
            if (liars.Contains(who)) s.RecordSocial(new($"mood-{who}", 0, who, "personality") { Personality = Liar with { Caution = caution } });
        }
        return s;
    }

    internal static void Check(string directory)
    {
        ByThemselves(directory);
        RandomTalks(directory);
        Console.WriteLine("PASS: WhoLiesToWhom (#548 part 1)");
    }

    // Lou has seen water at the well, and meets Tim at the inn. What Tim already knows only matters if Lou can know about it.
    private static void ByThemselves(string directory)
    {
        foreach (string? encoding in new[] { null, "br2" })
        foreach (int caution in new[] { 10, 90 })
            foreach (string tim in new[] { "nothing", "from ann", "from lou", "from ann, then lou", "by letter", "letter too late", "has read it", "was there", "was there the next day", "was there later" })
            {
                string what = $"Tim knows it: {tim}, caution {caution}, {encoding ?? "plain"}", slot = Path.Combine(directory, $"lies-{tim.Replace(' ', '-')}-{caution}-{encoding ?? "plain"}.sim");
                var world = World(encoding, "behavior", "network", "economy", "institutions");
                var s = Start(world, slot, ["lou"], caution);
                s.DefineNeed(new("energy", 100, 0));
                s.SetupAutonomy(new([new("inn", [], []), new("well", [], [])], Execution: "sim"));
                s.DefineSettlement(new("s1", 0, "inn"));
                s.DefineSettlement(new("s2", 0, "well"));
                s.DefineRoute(new("r1", 0, "road", "well", "inn", 1, 1));
                s.RecordSocial(new("water", 0, "lou", "see", Subject: "well", Predicate: "availability", Value: "available", Until: 60) { Occurrence = "rain" });
                void Tomorrow() => s.AdvanceAutonomy(new(1, 64, 1));
                switch (tim)
                {
                    case "from ann" or "from ann, then lou" or "letter too late":
                        if (tim == "letter too late") s.SendDelayedMessage(new("letter", 0, "lou", "tim", "well", "inn", "road", SourceEventId: "water"));
                        s.RecordSocial(new("lou-ann", 0, "lou", "tell", "ann", Reference: "water"));
                        s.RecordSocial(new("ann-tim", 0, "ann", "tell", "tim", Reference: "water"));
                        // Tim has it already, so nothing happens that Lou could remember.
                        if (tim == "from ann, then lou") Require(!s.RecordSocial(new("lou-tim", 0, "lou", "tell", "tim", Reference: "water")), "Setup: Tim knows that.");
                        if (tim != "letter too late") break;
                        Tomorrow();
                        Require(s.DeliverDelayedMessages(new("post", 1)).DeliveredMessageIds.Length == 0, "Setup: Tim knows what's in the letter.");
                        break;
                    // It's Lou's page, but Tim read it alone.
                    case "has read it":
                        foreach (string who in new[] { "ann", "lou", "tim", "treasury" }) s.OpenAccount(new(who, "coin", 0));
                        s.RecordSocial(new("found", 0, "lou", "found", Subject: "school"));
                        foreach (string who in new[] { "ann", "tim" })
                        {
                            s.RecordSocial(new($"join-{who}", 0, who, "join", Subject: "school"));
                            s.RecordSocial(new($"vote-{who}", 0, who, "support", Other: "lou", Subject: "school"));
                        }
                        s.Govern(new("charter", 0, "school", "lou", "charter", Site: "hall", Account: "treasury"));
                        s.Govern(new("page", 0, "school", "lou", "archive", Reference: "water"));
                        Tomorrow();
                        s.Govern(new("reading", 1, "school", "tim", "study", Reference: "page"));
                        Require(s.ReadSocial(new("tim")).Reports.Any(r => r is { Origin: "water", Speaker: "lou", Channel: "archive" }), "Setup: Tim has read it.");
                        break;
                    case "from lou": s.RecordSocial(new("lou-tim", 0, "lou", "tell", "tim", Reference: "water")); break;
                    case "by letter":
                        s.SendDelayedMessage(new("letter", 0, "lou", "tim", "well", "inn", "road", SourceEventId: "water"));
                        Tomorrow();
                        Require(s.DeliverDelayedMessages(new("post", 1)).DeliveredMessageIds.Length == 1, "Setup: the letter has come.");
                        break;
                    case "was there": s.RecordSocial(new("tim-saw", 0, "tim", "see", Subject: "well", Predicate: "availability", Value: "available", Until: 1) { Occurrence = "rain" }); break;
                    // It's still raining when Tim gets there, but Lou has gone.
                    case "was there the next day":
                        Tomorrow();
                        s.RecordSocial(new("tim-saw", 1, "tim", "see", Subject: "well", Predicate: "availability", Value: "available", Until: 60) { Occurrence = "rain" });
                        break;
                    // It has rained again since, but Lou doesn't know that Tim was there.
                    case "was there later":
                        Tomorrow();
                        s.RecordSocial(new("tim-saw", 1, "tim", "see", Subject: "well", Predicate: "availability", Value: "available", Until: 60));
                        break;
                }
                if (s.ReadAutonomy(new()).Tick == 0) Tomorrow();
                // Tim is awake at every tick, so he listens.
                foreach (var (who, energy) in new[] { ("lou", 95), ("tim", 74) })
                {
                    s.AddNeed(new(who, "energy", energy));
                    s.EnrollActor(new(who, "inn"));
                }
                bool expected = tim is not ("from lou" or "by letter" or "was there");
                for (int tick = 2; tick < 7; tick++)
                {
                    s.AdvanceAutonomy(new(tick, 64, tick));
                    s.Save();
                    s.Dispose();
                    s = EngineSession.Connect(world, slot);
                }
                var lies = s.ReadSocial(new("lou")).Deceptions ?? [];
                Require(lies.Length == (expected ? 1 : 0) && lies.All(l => l is { Recipient: "tim", Subject: "well", ClaimedValue: "empty", KnownValue: "available" }), $"{what}: Lou told {lies.Length} lies.");
                if (expected)
                {
                    // Whoever has proof can expose the lie. Who has none only wonders.
                    bool exposed;
                    try { exposed = s.RecordSocial(new("aha", 6, "tim", "expose", "lou", Reference: lies[0].EventId)); }
                    catch (ArgumentException e) when (e.Message.StartsWith("Exposing deception requires", StringComparison.Ordinal)) { exposed = false; }
                    Require(exposed == (tim != "nothing"), $"{what}: the lie was exposed: {exposed}.");
                    if (exposed) Require(s.ReadSocial(new("tim")).Relationships.Single(r => r.Other == "lou") is { CaughtLies: 1, Trust: <= 20 }, $"{what}: Tim still trusts Lou.");
                }
                s.Dispose();
            }
    }

    // What everybody did to whom is written down in a few plain sets. They have to say the same about who lies to whom.
    private static void RandomTalks(string directory)
    {
        var book = typeof(EngineSession).GetField("social", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var ids = typeof(EngineSession).GetField("identities", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string[] things = ["inn", "mill", "well"];
        int lied = 0, knewBetter = 0, spared = 0, caught = 0, silent = 0;
        System.Threading.Tasks.Parallel.For(0, 60, seed =>
        {
            var dice = new Random(seed);
            var world = World(seed % 2 == 0 ? null : "br2");
            string slot = Path.Combine(directory, $"lies-random-{seed}.sim");
            string[] liars = [.. People.Where(_ => dice.Next(4) != 0)];
            var s = Start(world, slot, liars);
            long tick = 0;
            var last = new Dictionary<(string Who, string Thing), SocialEvent>();
            var told = new HashSet<(string From, string To, string News)>();
            var saw = new HashSet<(string Who, string Rain, long Tick)>();
            var gone = new HashSet<string>();
            var lies = new List<(string From, string To, string News, string Thing, long Until, string Id)>();
            var exposed = new HashSet<string>();
            for (int i = 0; i < 250; i++)
            {
                tick += dice.Next(4) == 0 ? 1 : 0;
                string a = People[dice.Next(4)], b = People[dice.Next(4)], thing = things[dice.Next(3)], id = $"e{i}";
                switch (dice.Next(16))
                {
                    case 0 or 1:
                        bool there = dice.Next(3) != 0;
                        var seen = new SocialEvent(id, tick, a, "see", Subject: thing, Predicate: "availability", Value: there ? "available" : "empty", Until: tick + 1 + dice.Next(12), Private: dice.Next(6) == 0)
                            { Occurrence = dice.Next(3) == 0 ? null : $"{thing}-{there}-{tick / 3}" };
                        s.RecordSocial(seen);
                        last[(a, thing)] = seen;
                        if (seen.Occurrence != null) saw.Add((a, seen.Occurrence, tick));
                        break;
                    case 2 or 3 or (>= 8 and < 14) when a != b:
                        var mail = s.ReadSocial(new(a)).Reports.Where(r => r.Retracts == null).ToArray();
                        if (mail.Length == 0) break;
                        string news = mail[dice.Next(mail.Length)].Origin;
                        try { if (s.RecordSocial(new(id, tick, a, "tell", b, Reference: news))) told.Add((a, b, news)); }
                        catch (ArgumentException) { }
                        break;
                    case 4 when dice.Next(3) == 0 && last.GetValueOrDefault((a, thing)) is { } own && !gone.Contains(own.EventId):
                        s.RecordSocial(new(id, tick, a, "withdraw", Reference: own.EventId));
                        gone.Add(own.EventId);
                        break;
                    case 5 when lies.Count > 0:
                        var lie = lies[dice.Next(lies.Count)];
                        try { if (s.RecordSocial(new(id, tick, lie.To, "expose", lie.From, Reference: lie.Id)) && exposed.Add(lie.Id)) System.Threading.Interlocked.Increment(ref caught); }
                        catch (ArgumentException) { }
                        break;
                    default:
                        if (a == b) break;
                        SocialEvent? about = null;
                        foreach (string t in liars.Contains(a) ? things : [])
                            if (last.GetValueOrDefault((a, t)) is { Value: "available" } l && l.Until > tick && !gone.Contains(l.EventId) &&
                                !lies.Any(x => x.From == a && x.To == b && (x.News == l.EventId || x.Thing == t && x.Until > tick && !exposed.Contains(x.Id))))
                            {
                                if (told.Contains((a, b, l.EventId)) || l.Occurrence != null && saw.Contains((b, l.Occurrence, l.Tick))) { System.Threading.Interlocked.Increment(ref spared); continue; }
                                about = l;
                                break;
                            }
                        int before = s.ReadSocial(new(a)).Deceptions?.Length ?? 0;
                        bool knows = about != null && s.ReadSocial(new(b, about.Subject)).Reports.Any(r => r.Origin == about.EventId);
                        ((Social)book.GetValue(s)!).Converse(b, [a], 1 + dice.Next(5), tick, (ActorIdentities)ids.GetValue(s)!);
                        var now = s.ReadSocial(new(a)).Deceptions ?? [];
                        Require(now.Length - before == (about == null ? 0 : 1), $"World {seed}, step {i}: {a} told {b} {now.Length - before} lies about {about?.Subject ?? "nothing"}.");
                        if (about == null) { System.Threading.Interlocked.Increment(ref silent); break; }
                        Require(now[^1] is { } d && d.Recipient == b && d.Subject == about.Subject && d.ContradictedOrigin == about.EventId, $"World {seed}, step {i}: {a} lied about {now[^1].Subject} instead of {about.Subject}.");
                        lies.Add((a, b, about.EventId, about.Subject!, about.Until!.Value, now[^1].EventId));
                        System.Threading.Interlocked.Increment(ref lied);
                        if (knows) System.Threading.Interlocked.Increment(ref knewBetter);
                        break;
                }
                if (i % 50 != 49) continue;
                s.Save();
                s.Dispose();
                s = EngineSession.Connect(world, slot);
            }
            s.Dispose();
        });
        Console.WriteLine($"lies: {lied} told, {knewBetter} of them to somebody who had already heard the truth, {spared} not told because the liar knew that, {caught} exposed, {silent} talks without one");
        Require(lied > 300 && knewBetter > 10 && spared > 30 && caught > 20 && silent > 300, "Setup: there's enough of it.");
    }
}
