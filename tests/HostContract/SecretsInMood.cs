#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>
/// What someone feels in secret mustn't show in what others see of their mood, also if the same happened openly (#487).
/// Ann feels everything, whoever knows of it.
/// </summary>
internal static class SecretsInMoodContract
{
    private static readonly (string Mode, int Max)[] Modes = [("replace", 1), ("extend", 1), ("stack", 1), ("stack", 2), ("stack", 3)];

    internal static void Check(string directory)
    {
        SameReason(directory);
        ASecretLoss(directory);
        TwinWorlds(directory);
        OlderSaves(directory);
        BrokenSaves(directory);
        AsLongAgoAsThat(directory);
        StillThereForOthers(directory);
        ALossStaysOne(directory);
        Console.WriteLine("PASS: SecretsInMood (#487)");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest World => new(1, "village", ["actorIds", "witnesses"], ["identity", "memory", "retrieval", "social", "affect"]);

    private static EngineSession Start(string slot, string mode, int max, int? most = null, bool daily = true)
    {
        var s = EngineSession.Connect(World, slot);
        foreach (string who in new[] { "ann", "bob", "cleo", "dora" }) s.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        if (!daily) return s;
        s.DefineMoodCause(new("quarrel", -20, 50, mode, max, most));
        s.DefineMoodCause(new("gift", 7, 9, mode, max));
        s.SetMoodPolicy(new(0, 60, 10, 10, 1, Stages: [new("low", 45, 3, 1, 50), new("happy", 66, 2, 1, 64, "atOrAbove")], LossSpread: new("quarrel", StrangerWeightBps: 5_000)));
        return s;
    }

    private static string Slot(string directory) => Path.Combine(directory, $"{Guid.NewGuid():N}.sim");

    private static string Text(object? value) => JsonSerializer.Serialize(value, EngineSession.Json);

    private static ActorAffectView Mood(EngineSession s, long tick, string? listener = null, string who = "ann") => s.AffectStatus(new(who, tick, listener)).Actors.Single();

    /// <summary>Everything Bob can find out about the moods of others.</summary>
    private static string Seen(EngineSession s, long tick) => string.Join("\n", new[] { "ann", "cleo", "dora" }.SelectMany(who => new[]
    {
        Text(Mood(s, tick, "bob", who)),
        Text(s.InspectActor(new(who, "actor", "bob", tick)).Epistemic.Affect),
        Text(s.ReadAccount(new(who, tick, new("persona", $"affect/{who}/summary"), "bob"))),
        Text(s.ReadAccount(new(who, tick, new("persona", $"affect/{who}/summary")))),
        Text(s.SearchContext(new(who, "affect mood morale", tick, ListenerId: "bob", Domain: "persona")).Hits.Select(h => h.Evidence))
    }).Append(string.Join(",", s.AffectStatus(new(AsOfTick: tick, ListenerId: "bob")).Actors.Select(a => a.ActorId).Where(a => a != "bob"))));

    private static EngineSession Again(EngineSession s, string slot)
    {
        s.Save();
        s.Dispose();
        return EngineSession.Connect(World, slot);
    }

    private static void SameReason(string directory)
    {
        foreach (var (mode, max) in Modes)
            foreach (bool secretFirst in new[] { false, true })
            {
                string name = $"{mode} {max}, secret first {secretFirst}";
                var seen = new List<string>();
                foreach (bool secret in new[] { false, true })
                {
                    string slot = Slot(directory);
                    var s = Start(slot, mode, max);
                    if (secret && secretFirst) s.RecordMoodCause(new("secret", 1, "ann", "quarrel", Private: true));
                    for (int i = 0; i < Math.Max(1, max - 1); i++) s.RecordMoodCause(new($"open{i}", 1, "ann", "quarrel"));
                    if (secret && !secretFirst) s.RecordMoodCause(new("secret", 2, "ann", "quarrel", Strength: -30, Private: true));
                    s.AdvanceMood(new(4));
                    foreach (bool reopened in new[] { false, true })
                    {
                        if (reopened) s = Again(s, slot);
                        var bob = Mood(s, 4, "bob");
                        int open = -20 * Math.Max(1, max - 1);
                        Require(bob.Reasons is [{ Code: "quarrel", Private: false } why] && why.Contribution == open && bob.TargetMorale == 60 + open, $"{name}, a secret {secret}: Bob sees {Text(bob.Reasons)}");
                        if (secret && !secretFirst)
                        {
                            // Ann feels it as before.
                            int own = max == 1 ? -30 : open - 30;
                            Require(Mood(s, 4) is { Reasons: [var felt] } ann && felt.Contribution == own && ann.TargetMorale == Math.Max(0, 60 + own) && Text(Mood(s, 4, "ann").Reasons) == Text(ann.Reasons), $"{name}: Ann feels {Text(Mood(s, 4).Reasons)}");
                        }
                    }
                    seen.Add(string.Join("\n", new long[] { 4, 20, 50, 51, 52, 60, 101 }.Select(t => Seen(s, t))));
                    s.Dispose();
                }
                Require(seen[0] == seen[1], $"{name}: Bob notices the secret.");
            }
    }

    /// <summary>Everybody mourns Cleo, but only Ann knows that Ann does. Openly, they had a quarrel.</summary>
    private static void ASecretLoss(string directory)
    {
        foreach (var (mode, max) in Modes)
        {
            var seen = new List<string>();
            foreach (bool secret in new[] { false, true })
            {
                string slot = Slot(directory);
                var s = Start(slot, mode, max);
                s.RecordMoodCause(new("open", 1, "ann", "quarrel", OtherActorId: "cleo"));
                if (secret) s.RecordMoodCause(new("loss", 2, "cleo", "quarrel", Private: true, SpreadByRelation: true));
                Require(Mood(s, 3).Reasons!.Single().Source == (secret ? "loss" : "cause"), $"{mode} {max}: Ann knows where it comes from.");
                Require(Mood(s, 3, "bob").Reasons!.Single() is { Source: "cause", Contribution: -20 }, $"{mode} {max}: Bob knows of the quarrel only.");
                string before = Seen(s, 3);
                s = Again(s, slot);
                Require(Seen(s, 3) == before, $"{mode} {max}: opened again, it's different.");
                seen.Add(before + Seen(s, 60));
                s.Dispose();
            }
            Require(seen[0] == seen[1], $"{mode} {max}: Bob notices the loss.");
        }
    }

    private sealed record Step(long Tick, MoodCauseRecordRequest? Cause, bool Reopen);

    // The same life three times: without the secrets, with them, and with everything told openly.
    private static void TwinWorlds(string directory) => Parallel.For(0, 100, seed =>
    {
        var random = new Random(seed);
        var (mode, max) = Modes[seed % Modes.Length];
        int? most = random.Next(3) == 0 ? random.Next(20, 60) : null;
        var steps = new List<Step>();
        long tick = 0;
        for (int i = 0; i < 40; i++)
        {
            tick += random.Next(4);
            string? other = random.Next(3) == 0 ? "cleo" : null;
            bool gift = random.Next(3) == 0, loss = random.Next(8) == 0;
            steps.Add(new(tick, random.Next(5) == 0 ? null : loss ? new($"e{i}", tick, "cleo", "quarrel", Strength: -random.Next(4, 31), DurationTicks: random.Next(1, 25), Private: random.Next(2) == 0, SpreadByRelation: true)
                : new($"e{i}", tick, "ann", gift ? "gift" : "quarrel", Strength: gift ? random.Next(1, 20) : -random.Next(1, 31), DurationTicks: random.Next(1, 25), OtherActorId: other, Private: random.Next(2) == 0), random.Next(6) == 0));
        }
        var seen = new List<string>[3];
        var felt = new List<string>[3];
        for (int world = 0; world < 3; world++)
        {
            (seen[world], felt[world]) = ([], []);
            string slot = Slot(directory);
            var s = Start(slot, mode, max, most);
            foreach (var step in steps)
            {
                if (step.Cause is not { } cause) s.AdvanceMood(new(step.Tick));
                else if (cause.Private == false || world == 1) s.RecordMoodCause(cause);
                else if (world == 2) s.RecordMoodCause(cause with { Private = false });
                if (step.Reopen) s = Again(s, slot);
                foreach (long ahead in new long[] { 0, 1, 7 })
                {
                    seen[world].Add($"{mode} {max}, {step}, {ahead} later: {Seen(s, step.Tick + ahead)}");
                    var ann = Mood(s, step.Tick + ahead);
                    felt[world].Add($"{mode} {max}, {step}, {ahead} later: {Text(ann with { Reasons = [.. ann.Reasons!.Select(r => r with { Private = false })] })}");
                }
            }
            s.Dispose();
        }
        for (int i = 0; i < seen[0].Count; i++)
        {
            Require(seen[0][i] == seen[1][i], $"{seed}: Bob notices.\n{seen[0][i]}\n{seen[1][i]}");
            Require(felt[1][i] == felt[2][i], $"{seed}: Ann feels the same, whoever knows.\n{felt[1][i]}\n{felt[2][i]}");
        }
        Require(!felt[0].SequenceEqual(felt[1]), $"Setup: there are secrets in {seed}.");
    });

    private static void Reseal(JsonObject save)
    {
        var daily = save["affect"]!["daily"]!.AsObject();
        var image = JsonSerializer.Deserialize<AffectDailyImage>(daily.ToJsonString(), EngineSession.Json)! with { Digest = "" };
        daily["digest"] = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(image, EngineSession.Json)));
    }

    private static JsonObject Causes(JsonObject save, int which = 0) => save["affect"]!["daily"]!["actors"]!.AsArray().Single(a => (string)a!["actorId"]! == "ann")!["activeCauses"]![which]!.AsObject();

    /// <summary>Older engines kept a secret and what's known in one place and didn't say what others would see. Such a save still opens and stays the same.</summary>
    private static void OlderSaves(string directory)
    {
        foreach (var (mode, max) in Modes)
            foreach (bool differs in new[] { true, false })
            {
                string place = Path.Combine(directory, $"{mode}{max}{differs}"), slot = Path.Combine(place, "old.sim");
                Directory.CreateDirectory(place);
                using (var s = Start(slot, mode, max))
                {
                    for (int i = 0; i < (differs ? max : Math.Max(0, max - 1)); i++) s.RecordMoodCause(new($"open{i}", 1, "ann", "quarrel"));
                    s.RecordMoodCause(new("secret", 2, "ann", "quarrel", Private: true));
                    s.Save();
                    Require(Causes(SaveEdits.Read(slot)).ContainsKey("public") == differs, $"{mode} {max}: it's only saved if it's something else than the open ones that are left.");
                    if (!differs) continue;
                    string own = Text(Mood(s, 3));
                    SaveEdits.Open(World, slot, save => { Causes(save).Remove("public"); Reseal(save); }, old =>
                    {
                        Require(Text(Mood(old, 3)) == own, $"{mode} {max}: Ann feels the same.");
                        Require((Mood(old, 3, "bob").Reasons ?? []).Sum(r => r.Contribution) == -20 * (max - 1), $"{mode} {max}: what's gone stays gone.");
                        old.Save();
                        var again = SaveEdits.Read(Directory.GetFiles(place, "*.edit.sim").Single());
                        var expected = SaveEdits.Read(slot);
                        Causes(expected).Remove("public");
                        Reseal(expected);
                        Require(again["affect"]!.ToJsonString() == expected["affect"]!.ToJsonString(), $"{mode} {max}: saved again, it's different.");
                        // From here on, both are kept apart.
                        old.RecordMoodCause(new("open again", 3, "ann", "quarrel"));
                        old.RecordMoodCause(new("secret again", 3, "ann", "quarrel", Private: true));
                        Require(Mood(old, 4, "bob").Reasons!.Single().Contribution == -20 * max, $"{mode} {max}: Bob sees what happened openly since then.");
                    });
                }
            }
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Slot(directory);
        using (var s = Start(slot, "stack", 2))
        {
            for (int i = 0; i < 2; i++) s.RecordMoodCause(new($"open{i}", 1, "ann", "quarrel"));
            s.RecordMoodCause(new("secret", 2, "ann", "quarrel", Private: true));
            s.Save();
        }
        void Refuse(string reason, Action<JsonObject> edit) => SaveEdits.Refuse(World, slot, reason, save =>
        {
            edit(Causes(save));
            Reseal(save);
        });
        static JsonArray Stacks(JsonObject cause) => cause["public"]!["stacks"]!.AsArray();
        Refuse("Invalid saved cause bucket", c => c["public"]!["source"] = "need");
        Refuse("Invalid saved cause bucket", c => c["public"]!["stacks"] = new JsonArray());
        Refuse("Invalid saved cause bucket", c => Stacks(c).Add(Stacks(c)[0]!.DeepClone()));
        Refuse("Invalid saved cause stack", c => Stacks(c)[0]!["strength"] = 20);
        Refuse("Invalid saved cause stack", c => Stacks(c)[1]!["untilTick"] = 1);
        Refuse("Invalid saved cause stack", c => Stacks(c)[1]!["appliedTick"] = 3);
        Refuse("Invalid public causes", c => Stacks(c)[1]!["private"] = true);
        // Only what differs is saved.
        Refuse("Invalid public causes", c => Stacks(c).RemoveAt(0));
        SaveEdits.Refuse(World, slot, "Inconsistent privateOnly", save =>
        {
            Causes(save)["stacks"]![0]!["private"] = true;
            var ann = save["affect"]!["daily"]!["actors"]![0]!;
            ann["privateOnly"] = true;
            foreach (var r in ann["lastReasons"]!.AsArray()) r!["private"] = true;
            Reseal(save);
        });

        // Ann has got over it, but Bob doesn't know. There's nothing left to feel then, and it still opens.
        string later = Slot(directory);
        string seen;
        using (var s = Start(later, "replace", 1))
        {
            s.RecordMoodCause(new("open", 1, "ann", "quarrel"));
            s.RecordMoodCause(new("secret", 2, "ann", "quarrel", DurationTicks: 3, Private: true));
            s.AdvanceMood(new(6));
            Require(Mood(s, 6).Reasons!.Length == 0 && Mood(s, 6, "bob").Reasons!.Single().Contribution == -20, "Setup: only Bob thinks that there's something.");
            seen = Seen(s, 7) + Text(Mood(s, 7));
            s.Save();
        }
        using (var s = EngineSession.Connect(World, later)) Require(Seen(s, 7) + Text(Mood(s, 7)) == seen, "Opened again, it's different.");
        SaveEdits.Refuse(World, later, "Invalid saved cause bucket", save => { Causes(save).Remove("public"); Reseal(save); });
        SaveEdits.Refuse(World, later, "disagrees with active causes", save =>
        {
            save["affect"]!["daily"]!["actors"]![0]!["lastReasons"]!.AsArray().Add(JsonSerializer.SerializeToNode(new MoodReasonView("quarrel", "cause", -20, 1, 51), EngineSession.Json));
            Reseal(save);
        });
    }

    /// <summary>What only others still see takes up a place, too. A cause that finds none is refused and changes nothing.</summary>
    private static void StillThereForOthers(string directory)
    {
        string slot = Slot(directory);
        using var s = Start(slot, "replace", 1);
        for (int i = 0; i < 64; i++) s.RecordMoodCause(new($"open{i}", 1, "ann", "quarrel", Site: $"site{i}"));
        s.RecordMoodCause(new("secret", 2, "ann", "quarrel", DurationTicks: 3, Site: "site7", Private: true));
        s.Save();
        string before = SaveEdits.Read(slot)["affect"]!.ToJsonString();
        Require(Mood(s, 6).Reasons!.Length == 63 && Mood(s, 6, "bob").Reasons!.Length == 64, "Setup: Ann has got over one of them, but Bob doesn't know.");
        try { s.RecordMoodCause(new("one more", 6, "ann", "quarrel", Site: "site64")); }
        catch (InvalidOperationException e) when (e.Message.Contains("activeMoodCauses", StringComparison.Ordinal))
        {
            s.Save();
            Require(SaveEdits.Read(slot)["affect"]!.ToJsonString() == before, "What's refused changes nothing.");
            s.RecordMoodCause(new("again", 6, "ann", "quarrel", Site: "site7"));
            Require(Mood(s, 6).Reasons!.Length == 64, "The one that others still see can come again.");
            return;
        }
        throw new Exception("There's no place for a 65th.");
    }

    /// <summary>If a loss and something else have the same code, it stays a loss as long as something of it is there.</summary>
    private static void ALossStaysOne(string directory)
    {
        string slot = Slot(directory);
        var s = Start(slot, "stack", 3);
        s.RecordMoodCause(new("loss", 1, "cleo", "quarrel", DurationTicks: 20, SpreadByRelation: true));
        s.RecordMoodCause(new("open", 2, "ann", "quarrel", DurationTicks: 30, OtherActorId: "cleo"));
        s.RecordMoodCause(new("secret", 3, "ann", "quarrel", DurationTicks: 30, OtherActorId: "cleo", Private: true));
        foreach (bool reopened in new[] { false, true })
        {
            if (reopened) s = Again(s, slot);
            Require(Mood(s, 4).Reasons!.Single().Source == "loss" && Mood(s, 4, "bob").Reasons!.Single().Source == "loss", $"Opened again {reopened}: everybody sees the loss.");
        }
        s.Dispose();
    }

    /// <summary>Daily mood is only known from its latest tick on. Whoever asks for earlier is told so, and an observer has to say when.</summary>
    private static void AsLongAgoAsThat(string directory)
    {
        static string Refusal(Action ask)
        {
            try { ask(); return "answered"; }
            catch (ArgumentException e) { return e.Message; }
        }
        foreach (bool daily in new[] { false, true })
        {
            using var s = Start(Slot(directory), "replace", 1, daily: daily);
            s.Observe(new("fire", 1, "The barn burned down.", ["ann"], Site: "farm", Kind: "hardship"));
            s.RecordAffect(new("sad", 1, "ann", "hardship", "fire", Site: "farm"));
            if (daily) s.RecordMoodCause(new("secret", 5, "ann", "quarrel", Private: true));
            var card = new ContextRef("persona", "affect/ann/summary");

            foreach (string? listener in new[] { "bob", "ann", null })
                foreach (var (tick, told) in new[] { (4L, daily), (5L, false), (6L, false), (60L, false) })
                {
                    string text = s.ReadAccount(new("ann", tick, card, listener)).Citation!.Text;
                    Require(text.EndsWith("; daily mood isn't counted this far back", StringComparison.Ordinal) == told && text.Contains("isn't counted", StringComparison.Ordinal) == told, $"Daily {daily}, tick {tick}, {listener}: {text}");
                    Require(listener == null || s.SearchContext(new("ann", "affect mood morale", tick, ListenerId: listener, Domain: "persona")).Hits.Single(h => h.Evidence.Id == card.Id).Evidence.Text == text, $"Daily {daily}, tick {tick}, {listener}: searching finds the same.");
                }

            foreach (string who in new[] { "bob", "ann" })
                Require(Refusal(() => s.InspectActor(new("ann", "actor", who))) == (daily ? "Supply asOfTick for an observer when there's daily mood." : "answered"), $"Daily {daily}: {who} has to say when. The latest tick could be that of somebody else's secret.");
            foreach (var ask in new InspectActorRequest[] { new("ann"), new("ann", "actor") })
                Require(s.InspectActor(ask).Epistemic.Affect!.Tick == (daily ? 5 : 1), $"{ask}: whoever may know everything gets the latest.");

            // Without anything but daily mood there's nothing to tell from before the latest daily tick.
            if (!daily) continue;
            s.RecordMoodCause(new("open", 6, "bob", "quarrel"));
            var bob = new ContextRef("persona", "affect/bob/summary");
            Require(s.ReadAccount(new("bob", 5, bob, "ann")).Citation == null && s.ReadAccount(new("bob", 6, bob, "ann")).Citation != null, "Bob's daily mood at 5 can't be told any more, and he has nothing else.");
        }
    }
}
