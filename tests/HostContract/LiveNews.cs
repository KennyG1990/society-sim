#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#418: what people believe about one thing is the same whether it is looked up alone or picked from everything they believe.</summary>
internal static class LiveNewsContract
{
    private static readonly string[] People = ["ann", "bo", "cy", "dee"];
    private static readonly string[] Things = ["mill", "inn", "well"];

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

    // Everything that can happen to a message, in random order: seen, told, taken back, a lie, a letter, a letter overtaken by its withdrawal.
    private static void CheckRandomLives(string root)
    {
        int beliefs = 0, happened = 0;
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
                string a = Any(People), b = Any(People), thing = Any(Things), value = r.Next(2) == 0 ? "open" : "shut", id = $"e{i}";
                long? until = r.Next(3) == 0 ? null : tick + 1 + r.Next(25);
                var held = s.ReadSocial(new(a)).Reports;
                string? some = held.Length == 0 ? null : held[r.Next(held.Length)].Origin;
                switch (r.Next(9))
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
                if (i % 40 != 39) continue;
                string before = JsonSerializer.Serialize(People.Select(p => s.ReadSocial(new(p, "mill"))));
                s.Save();
                s.Dispose();
                s = Open(slot);
                Require(before == JsonSerializer.Serialize(People.Select(p => s.ReadSocial(new(p, "mill")))), $"World {seed}, step {i}: reopening changed what people believe.");
            }
            s.Dispose();
        }
        Require(happened > 600 && beliefs > 5000, $"Setup: only {happened} things happened and {beliefs} beliefs were compared.");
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

    public static void Check(string directory)
    {
        CheckRandomLives(directory);
        CheckWithdrawnBeforeItCame(directory);
        Console.WriteLine("PASS: live news (#418): beliefs about one thing match the whole, random lives, an early withdrawal, reopening");
    }
}
