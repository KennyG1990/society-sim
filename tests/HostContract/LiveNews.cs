#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#418: what people believe about one thing is the same whether it is looked up alone or picked from everything they believe.</summary>
internal static class LiveNewsContract
{
    private static readonly string[] People = ["ann", "bo", "cy", "dee"];
    private static readonly string[] Things = ["mill", "inn", "well", "guild"];
    private static readonly FieldInfo Book = typeof(EngineSession).GetField("social", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo Active = typeof(Social).GetMethod("Active", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static EngineSession Open(string slot)
    {
        bool saved = File.Exists(slot);
        var s = EngineSession.Connect(new(1, "live-news", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "social", "network"]), slot);
        if (saved) return s;
        foreach (string p in People)
        {
            s.BindActor(new(p, p, "person", Capabilities: ["witness"]));
            s.RecordSocial(new("mood-" + p, 0, p, "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
        }
        s.RecordSocial(new("guild", 0, "ann", "found", Subject: "guild"));
        foreach (string p in People[1..]) s.RecordSocial(new("join-" + p, 0, p, "join", Subject: "guild"));
        s.DefineSettlement(new("s1", 0, "mill"));
        s.DefineSettlement(new("s2", 0, "far"));
        s.DefineRoute(new("r1", 0, "slow", "far", "mill", 9, 9));
        s.DefineRoute(new("r2", 0, "fast", "far", "mill", 1, 1));
        return s;
    }

    private static int Compare(EngineSession s, string when)
    {
        int found = 0;
        foreach (string p in People)
        {
            var all = s.ReadSocial(new(p)).Beliefs;
            foreach (string thing in Things)
            {
                string alone = JsonSerializer.Serialize(s.ReadSocial(new(p, thing)).Beliefs);
                var picked = all.Where(b => b.Subject == thing).ToArray();
                Require(alone == JsonSerializer.Serialize(picked), $"{when}: {p} believes {alone} about the {thing}, but {JsonSerializer.Serialize(picked)} among everything.");
                found += picked.Length;
            }
        }
        return found;
    }

    // Also for ticks that have passed, which take another way through the code.
    private static int CompareAt(EngineSession s, long at, string when)
    {
        int found = 0;
        foreach (string p in People)
        {
            SocialReport[] Held(string? thing) => [.. (IEnumerable<SocialReport>)Active.Invoke(Book.GetValue(s), [p, at, thing])!];
            var all = Held(null);
            foreach (string thing in Things)
            {
                var alone = Held(thing);
                Require(alone.SequenceEqual(all.Where(r => r.Subject == thing)), $"{when}: at tick {at}, {p} holds other news about the {thing} alone than among everything.");
                found += alone.Length;
            }
        }
        return found;
    }

    // Everything that can happen to a message, in random order: seen, told, taken back, a lie, a letter (true or not), a letter overtaken by its withdrawal, a quarrel.
    private static void CheckRandomLives(string root)
    {
        int beliefs = 0, happened = 0, past = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            var r = new Random(seed);
            string slot = Path.Combine(root, $"live-news-{seed}.sim");
            var s = Open(slot);
            var letters = new List<(string Id, string From, string To)>();
            long tick = 0;
            string Any(string[] of) => of[r.Next(of.Length)];
            void Try(Func<bool> act)
            {
                try { if (act()) happened++; }
                catch (ArgumentException) { }
            }
            for (int i = 0; i < 160; i++)
            {
                tick += r.Next(3);
                string a = Any(People), b = Any(People), thing = Any(Things[..3]), value = r.Next(2) == 0 ? "open" : "shut", id = $"e{i}";
                long? until = r.Next(3) == 0 ? null : tick + 1 + r.Next(25);
                var held = s.ReadSocial(new(a)).Reports;
                string? some = held.Length == 0 ? null : held[r.Next(held.Length)].Origin;
                switch (r.Next(11))
                {
                    case 0 or 1 or 2: Try(() => s.RecordSocial(new(id, tick, a, "see", Subject: thing, Predicate: "door", Value: value, Until: until, Private: r.Next(6) == 0))); break;
                    case 3 or 4: Try(() => some != null && s.RecordSocial(new(id, tick, a, "tell", b, Reference: some))); break;
                    case 5: Try(() => some != null && s.RecordSocial(new(id, tick, a, "withdraw", Reference: some))); break;
                    case 6: Try(() => s.RecordSocial(new(id, tick, a, "lie", b, Subject: thing, Predicate: "door", Value: value, Until: until))); break;
                    case 7:
                        Try(() =>
                        {
                            if (some == null || !s.SendDelayedMessage(new(id, tick, a, b, "far", "mill", r.Next(3) == 0 ? "fast" : "slow", SourceEventId: some))) return false;
                            letters.Add((id, a, b));
                            return true;
                        });
                        break;
                    case 8:
                        Try(() =>
                        {
                            if (!s.SendDelayedMessage(new(id, tick, a, b, "far", "mill", "slow", Subject: thing, Predicate: "door", Value: value, Until: until, IsFalseClaim: true))) return false;
                            letters.Add((id, a, b));
                            return true;
                        });
                        break;
                    case 9: Try(() => s.RecordSocial(new(id, tick, a, "contest", b, Subject: "guild", Private: r.Next(4) == 0, Until: until))); break;
                    default:
                        if (letters.Count > 0 && r.Next(2) == 0)
                        {
                            var (letter, from, to) = letters[r.Next(letters.Count)];
                            Try(() => s.SendDelayedMessage(new(id, tick, from, to, "far", "mill", "fast", Retracts: letter)));
                        }
                        Try(() => s.DeliverDelayedMessages(new("post" + i, tick)).DeliveredMessageIds.Length > 0);
                        break;
                }
                beliefs += Compare(s, $"World {seed}, step {i}");
                if (i % 4 == 0) past += CompareAt(s, r.NextInt64(tick + 1), $"World {seed}, step {i}");
                if (i % 40 != 39) continue;
                string before = JsonSerializer.Serialize(People.Select(p => s.ReadSocial(new(p, "mill"))));
                s.Save();
                s.Dispose();
                s = Open(slot);
                Require(before == JsonSerializer.Serialize(People.Select(p => s.ReadSocial(new(p, "mill")))), $"World {seed}, step {i}: reopening changed what people believe.");
            }
            s.Dispose();
        }
        Require(happened > 600 && beliefs > 5000 && past > 1000, $"Setup: only {happened} things happened and {beliefs} beliefs and {past} old reports were compared.");
    }

    // The host has used an ID that the delivery of the second letter needs. Then nothing is delivered at all, and it works with another ID (#593).
    private static void CheckTakenId(string root)
    {
        string slot = Path.Combine(root, "live-news-taken.sim");
        using (var s = Open(slot))
        {
            foreach (string id in new[] { "m1", "m2" }) s.SendDelayedMessage(new(id, 1, "ann", "bo", "far", "mill", "fast", Subject: id, Predicate: "door", Value: "shut", IsFalseClaim: true));
            s.SendDelayedMessage(new("m3", 1, "ann", "cy", "far", "mill", "fast", Subject: "m3", Predicate: "door", Value: "shut", IsFalseClaim: true, Until: 3));
            s.SendDelayedMessage(new("m4", 1, "ann", "dee", "far", "mill", "fast", Subject: "m4", Predicate: "door", Value: "shut", IsFalseClaim: true));
            s.RecordSocial(new("away", 2, "dee", "exit"));
            foreach (string id in new[] { "post/courier/m2", "late/courier/m3", "late/courier/m4" }) s.RecordSocial(new(id, 2, "cy", "talk", Value: "on"));
            s.ExportCheckpointBytes(out string before);
            try { s.DeliverDelayedMessages(new("post", 2)); throw new Exception("Expected a refusal."); }
            catch (ArgumentException x) { Require(x.Message == "Another event already has the ID 'post/courier/m2' that this delivery needs. Use another eventId.", x.Message); }
            s.ExportCheckpointBytes(out string after);
            Require(before == after && s.ReadSocial(new("bo")).Reports.Length == 0, "A refused delivery delivers nothing.");
            s.Save();
        }
        using (var s = Open(slot))
        {
            // What has run out by then needs no ID, and neither does a letter to somebody who has left.
            Require(s.DeliverDelayedMessages(new("late", 3)).DeliveredMessageIds.SequenceEqual(["m1", "m2"]) && s.ReadSocial(new("bo")).Reports.Length == 2, "It works with another ID.");
            s.Save();
        }
        using (var s = Open(slot)) Require(s.ReadSocial(new("bo")).Reports.Length == 2, "The save opens.");
        // Before, a second letter with the same news and by chance the same ID was simply left out. Such saves still open.
        string old = Path.Combine(root, "live-news-twice.sim");
        using (var s = Open(old))
        {
            s.RecordSocial(new("shut", 1, "ann", "see", Subject: "mill", Predicate: "door", Value: "shut"));
            foreach (string id in new[] { "b/courier/c", "c" }) s.SendDelayedMessage(new(id, 1, "ann", "bo", "far", "mill", "fast", SourceEventId: "shut"));
            Require(s.DeliverDelayedMessages(new("a", 2, MessageId: "b/courier/c")).DeliveredCount == 1, "Setup: the first one.");
            try { s.DeliverDelayedMessages(new("a/courier/b", 2)); throw new Exception("Expected a refusal."); } catch (ArgumentException) { }
            Require(s.DeliverDelayedMessages(new("other", 2)).DeliveredCount == 0, "They already have it.");
            s.Save();
        }
        SaveEdits.Open(new(1, "live-news", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "social", "network"]), old, save =>
        {
            var last = save["network"]!["events"]!.AsArray()[^1]!["deliverMessages"]!;
            Require((string?)last["eventId"] == "other", "Setup: the last delivery.");
            last["eventId"] = "a/courier/b";
        });
    }

    // Bo learns that it isn't true before cy tells them. Then they must not believe it, however it is looked up.
    private static void CheckWithdrawnBeforeItCame(string root)
    {
        using var s = Open(Path.Combine(root, "live-news-early.sim"));
        s.RecordSocial(new("shut", 1, "ann", "see", Subject: "mill", Predicate: "door", Value: "shut"));
        s.RecordSocial(new("gossip", 1, "ann", "tell", "cy", Reference: "shut"));
        s.SendDelayedMessage(new("letter", 1, "ann", "bo", "far", "mill", "slow", SourceEventId: "shut"));
        s.SendDelayedMessage(new("sorry", 1, "ann", "bo", "far", "mill", "fast", Retracts: "letter"));
        Require(s.DeliverDelayedMessages(new("post", 3)).DeliveredMessageIds.SequenceEqual(["sorry"]), "Setup: only the withdrawal must arrive.");
        Require(s.RecordSocial(new("late", 3, "cy", "tell", "bo", Reference: "shut")), "Setup: cy must tell bo.");
        Compare(s, "After a withdrawal that came first");
        Require(s.ReadSocial(new("bo", "mill")).Beliefs.Length == 0 && s.ReadSocial(new("cy", "mill")).Beliefs.Length == 1, "Only cy may believe it.");
    }

    // Ann's made-up letter has the same name as what cy saw at the well, and its withdrawal speaks of the mill. Bo passes it on to dee.
    private static void CheckWithdrawalOfAnotherSubject(string root)
    {
        string slot = Path.Combine(root, "live-news-subject.sim");
        var s = Open(slot);
        s.RecordSocial(new("netmsg/fake", 1, "cy", "see", Subject: "well", Predicate: "door", Value: "open"));
        s.RecordSocial(new("told", 1, "cy", "tell", "dee", Reference: "netmsg/fake"));
        s.SendDelayedMessage(new("fake", 1, "ann", "bo", "far", "mill", "slow", Subject: "mill", Predicate: "door", Value: "shut", IsFalseClaim: true));
        s.SendDelayedMessage(new("sorry", 1, "ann", "bo", "far", "mill", "fast", Retracts: "fake"));
        Require(s.DeliverDelayedMessages(new("post", 3)).DeliveredMessageIds.SequenceEqual(["sorry"]), "Setup: only the withdrawal must arrive.");
        CompareAt(s, 3, "Before the withdrawal is passed on");
        Require(s.ReadSocial(new("dee", "well")).Beliefs.Length == 1, "Setup: dee must believe cy.");
        var sorry = s.ReadSocial(new("bo")).Reports.Single(r => r.Retracts != null);
        Require(sorry.Subject == "mill" && sorry.Retracts == "netmsg/fake", "Setup: the withdrawal must speak of the mill.");
        Require(s.RecordSocial(new("passed", 4, "bo", "tell", "dee", Reference: sorry.Origin)), "Setup: bo must pass it on.");
        for (int round = 0; round < 2; round++)
        {
            string when = round == 0 ? "After a withdrawal of another subject" : "After reopening";
            Compare(s, when);
            for (long at = 0; at < 6; at++) CompareAt(s, at, when);
            Require(((IEnumerable<SocialReport>)Active.Invoke(Book.GetValue(s), ["dee", 3L, "well"])!).Any(), $"{when}: at tick 3 dee didn't know yet that it isn't true.");
            Require(s.ReadSocial(new("dee", "well")).Beliefs.Length == 0 && s.ReadSocial(new("cy", "well")).Beliefs.Length == 1, $"{when}: only cy may believe it.");
            if (round > 0) break;
            s.Save();
            s.Dispose();
            s = Open(slot);
        }
        s.Dispose();
    }

    public static void Check(string directory)
    {
        CheckRandomLives(directory);
        CheckTakenId(directory);
        CheckWithdrawnBeforeItCame(directory);
        CheckWithdrawalOfAnotherSubject(directory);
        Console.WriteLine("PASS: live news (#418): beliefs about one thing match the whole, at any tick, random lives, an early withdrawal, a withdrawal of another subject, reopening");
    }
}
