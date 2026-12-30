#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What people think of each other changes with time as well (#441).</summary>
internal static class RelationsContract
{
    private const string Ada = "ada", Ben = "ben", Cleo = "cleo";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static string Refused(Action call)
    {
        try { call(); return "nothing"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return e.Message; }
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value, EngineSession.Json);

    private static readonly string[] Provides = ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances"];
    private static EngineSession Open(string slot, string? encoding = null, params string[] more) =>
        EngineSession.Connect(new(1, "town", Provides, ["identity", "social", .. more]) { Judgment = "exact", CheckpointEncoding = encoding }, slot);

    /// <summary>People who aren't on the map. The game says when each thing happens.</summary>
    private static EngineSession Town(string slot, string? encoding = null, params string[] more)
    {
        var game = Open(slot, encoding, more);
        foreach (string who in new[] { Ada, Ben, Cleo, "dan" }) game.BindActor(new(who, who, "person", Capabilities: ["witness", "paidWork"]));
        return game;
    }

    private static Relationship? Of(EngineSession game, string who, string other, bool reasons = false) =>
        game.ReadSocial(new(who) { Reasons = reasons ? true : null }).Relationships.SingleOrDefault(r => r.Other == other);

    // Without behavior the clock is that of the latest event. So somebody else does something.
    private static int clock;
    private static EngineSession At(EngineSession game, long tick)
    {
        Require(game.RecordSocial(new($"time{Interlocked.Increment(ref clock)}", tick, "dan", "talk", Value: "off")), "Setup: time goes on.");
        return game;
    }

    private static void Helps(EngineSession game, long tick, string id, string who = Ben, string whom = Ada) => Require(game.RecordSocial(new(id, tick, who, "help", whom)), "Setup: help.");

    // Liking and dislike go back to neutral, one point in so many ticks. Those who are close take longer for it. Trust goes back to 50.
    private static void Fades(string directory)
    {
        using var game = Town(Path.Combine(directory, "fades.sim"));
        Helps(game, 0, "h1"); Helps(game, 0, "h2");
        Require(game.RecordSocial(new("d", 0, Cleo, "deception", Ada)), "Setup: a deception.");
        for (int i = 0; i < 5; i++) Helps(game, 0, $"b{i}", Ada, Ben);
        Require(game.SetRelationRules(new(1) { Fade = 10, FadeTrust = 100 }), "Setup: rules.");
        void Is(long tick, string who, string other, int trust, int affinity)
        {
            At(game, tick);
            var r = Of(game, who, other)!;
            Require((r.Trust, r.Affinity) == (trust, affinity), $"Tick {tick}: {who} should think {trust}/{affinity} of {other}, and it's {Text(r)}");
        }
        Is(0, Ada, Ben, 70, 24); Is(9, Ada, Ben, 70, 24); Is(10, Ada, Ben, 70, 23); Is(99, Ada, Ben, 70, 15); Is(99, Ada, Cleo, 20, -16);
        // Ben is close to Ada with 60. So it takes 40 ticks for a point down to 49, and then 10.
        Is(100, Ben, Ada, 99, 58);
        Is(239, Ada, Ben, 68, 1); Is(240, Ada, Ben, 68, 0); Is(250, Ada, Cleo, 22, 0);
        Is(439, Ben, Ada, 96, 50); Is(440, Ben, Ada, 96, 49); Is(449, Ben, Ada, 96, 49); Is(450, Ben, Ada, 96, 48); Is(929, Ben, Ada, 91, 1); Is(930, Ben, Ada, 91, 0);
        Is(2_000, Ada, Ben, 50, 0); Is(2_999, Ada, Cleo, 49, 0); Is(3_000, Ada, Cleo, 50, 0); Is(9_000, Ben, Ada, 50, 0);
        Require(Of(game, Ada, Ben) is { Promises: 0, Together: null, Reasons: null }, "They still know each other.");
        // Their own limit and pace for those who are close.
        Require(game.SetRelationRules(new(2) { Fade = 10, Close = 12, FadeClose = 1_000 }), "Setup: other rules.");
        Helps(game, 9_000, "late");
        Is(9_999, Ada, Ben, 60, 12); Is(10_000, Ada, Ben, 60, 11); Is(10_110, Ada, Ben, 60, 0);
    }

    /// <summary>What one of them thinks of the other, counted by hand.</summary>
    private sealed class Count
    {
        public int Affinity, Trust = 50, Part;
        private long waited, waitedTrust;

        public void Tick(RelationRules rules)
        {
            long each = Math.Abs(Affinity) >= (rules.Close ?? 50) ? rules.FadeClose ?? 4 * (rules.Fade ?? 0) : rules.Fade ?? 0;
            if (Affinity == 0 || rules.Fade == null) waited = 0;
            else if (++waited >= each) (Affinity, waited) = (Affinity - Math.Sign(Affinity), 0);
            if (Trust == 50 || rules.FadeTrust == null) waitedTrust = 0;
            else if (++waitedTrust >= rules.FadeTrust) (Trust, waitedTrust) = (Trust - Math.Sign(Trust - 50), 0);
        }

        public void Event(bool good) => (Trust, Affinity) = (Math.Clamp(Trust + (good ? 10 : -30), 0, 100), Math.Clamp(Affinity + (good ? 12 : -25), -100, 100));

        public void Evening(TimeTogether t)
        {
            Part += t.Points * 10_000 * Math.Clamp(t.Most - Affinity, 0, t.Most) / t.Most;
            (Affinity, Part) = (Math.Min(Affinity + Part / 10_000, Math.Max(Affinity, t.Most)), Part % 10_000);
        }
    }

    // The same as counting tick by tick, with whatever happens in between and whatever the rules are. In half of the worlds time together counts, too, and both do something for the other.
    private static void LikeCounting(string directory)
    {
        Parallel.For(1, 81, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var dice = new Random(seed);
            string slot = Path.Combine(directory, $"count{seed}.sim");
            var game = Town(slot, seed % 3 == 0 ? "br2" : null);
            Count ada = new(), ben = new(); int revision = 0; long last = -1; bool evenings = seed > 40;
            RelationRules? rules = null;
            for (int tick = 0; tick < 400; tick++)
            {
                if (tick > 0 && rules != null) { ada.Tick(rules); ben.Tick(rules); }
                bool changes = dice.Next(60) == 0;
                void Rules()
                {
                    long? fade = dice.Next(4) == 0 ? null : dice.Next(1, 30);
                    var next = new RelationRules(++revision) { Fade = fade, Close = fade != null && dice.Next(2) == 0 ? dice.Next(1, 101) : null, FadeClose = fade != null && dice.Next(2) == 0 ? dice.Next(1, 90) : null, FadeTrust = dice.Next(3) == 0 ? null : dice.Next(1, 40), Together = evenings && dice.Next(6) > 0 ? new(dice.Next(1, 40), dice.Next(1, 30), dice.Next(1, 101)) : null };
                    Require(game.SetRelationRules(next), "Setup: rules.");
                    rules = next;
                }
                // It doesn't matter whether the rules change before or after what happens at the same time.
                At(game, tick);
                if (changes && tick % 2 == 0) Rules();
                if (dice.Next(12) == 0)
                {
                    bool good = dice.Next(3) > 0, back = evenings && dice.Next(3) == 0;
                    Require(game.RecordSocial(new($"e{tick}", tick, back ? Ada : Ben, good ? "help" : "deception", back ? Ben : Ada)), "Setup: something happens.");
                    (back ? ben : ada).Event(good);
                }
                if (rules?.Together is { } evening && dice.Next(8) == 0)
                {
                    bool counts = last < 0 || tick >= last + evening.Every;
                    Require(game.RecordTogether(new([Ada, Ben], tick)) == (counts ? 1 : 0), $"World {seed}, tick {tick}: it counts.");
                    if (counts) { ada.Evening(evening); ben.Evening(evening); last = tick; }
                }
                if (changes && tick % 2 == 1) Rules();
                if (dice.Next(40) == 0) { game.Save(); game.Dispose(); game = Open(slot, seed % 3 == 0 ? "br2" : null); }
                if (seed % 2 == 0 && dice.Next(20) > 0) continue; // Half of the worlds are looked at only now and then.
                foreach (var (who, other, count) in new[] { (Ada, Ben, ada), (Ben, Ada, ben) })
                {
                    var r = Of(game, who, other) ?? new(other, 50, 0, 0, 0);
                    Require((r.Trust, r.Affinity) == (count.Trust, count.Affinity), $"World {seed}, tick {tick}, {who}: counted {count.Trust}/{count.Affinity}, and the engine says {Text(r)} by {Text(rules)}");
                }
            }
            game.Dispose();
        });
    }

    // Time together counts once in a while, and up to a limit. It goes into the same affinity as what has happened, and fades with it.
    private static void TimeTogetherCounts(string directory)
    {
        string slot = Path.Combine(directory, "together.sim");
        using (var game = Town(slot))
        {
            Require(Refused(() => game.RecordTogether(new([Ada, Ben], 0))) == "The rules for relations don't say yet what time together does.", "Nobody has said what it does.");
            Require(game.SetRelationRules(new(1) { Fade = 100, Together = new(4, 10, 10) }), "Setup: rules.");
            Require(game.RecordTogether(new([Ada, Ben, Cleo], 0)) == 3 && game.RecordTogether(new([Ada, Ben, "dan"], 9)) == 2 && game.RecordTogether(new([Ben, Ada], 9)) == 0, "Once in ten ticks for the same two.");
            Require(Of(game, Ada, Ben) is { Trust: 50, Affinity: 4, Together: { Times: 1, LastTick: 0 } } && Of(game, Ben, Ada) is { Affinity: 4 }, $"Both like each other more: {Text(Of(game, Ada, Ben))}");
            // The first times count most: 4 points, then 2.4, 1.6, 0.8, 0.8 and 0.4.
            foreach (var (tick, points) in new[] { (10, 6), (20, 8), (30, 8), (40, 9), (50, 10), (60, 10) })
                Require(game.RecordTogether(new([Ada, Ben], tick)) == 1 && Of(game, Ada, Ben)!.Affinity == points, $"Tick {tick}, {points}: {Text(Of(game, Ada, Ben))}");
            Helps(game, 60, "help");
            Require(Of(game, Ada, Ben) is { Affinity: 22, Together.Times: 7 } && Of(game, Ben, Ada) is { Affinity: 10 }, $"Help comes on top: {Text(Of(game, Ada, Ben))}");
            // A lower limit takes nothing away.
            Require(game.SetRelationRules(new(2) { Fade = 100, Together = new(4, 10, 2) }) && game.RecordTogether(new([Ada, Ben], 70)) == 1, "Setup: a lower limit.");
            Require(Of(game, Ada, Ben) is { Affinity: 22, Together: { Times: 8, LastTick: 70 } } && Of(game, Ben, Ada) is { Affinity: 10 }, $"They keep what they have: {Text(Of(game, Ada, Ben))}");
            game.Save();
        }
        using var again = Open(slot);
        // The first point goes after 100, no matter how often they've met.
        At(again, 99); Require(Of(again, Ada, Ben) is { Affinity: 22 }, $"Not yet: {Text(Of(again, Ada, Ben))}");
        At(again, 100); Require(Of(again, Ada, Ben) is { Affinity: 21, Together.LastTick: 70 } && Of(again, Ben, Ada) is { Affinity: 9 }, $"The first one: {Text(Of(again, Ada, Ben))}");
        Require(Refused(() => again.RecordTogether(new([Ada, Ben], 99))).StartsWith("Tick 99 is before", StringComparison.Ordinal), "Not before the latest event.");
        At(again, 1_000); Require(Of(again, Ada, Ben) is { Affinity: 12 } && Of(again, Ben, Ada) is { Affinity: 0, Together.Times: 8 }, $"Ten points for both: {Text(Of(again, Ada, Ben))}");
        Require(Of(again, "dan", Ada) is { Affinity: 0, Together.Times: 1 }, "They still know each other.");
        // Once is enough for the most, and it's not more than that. The clock of a save is that of the latest meeting, also if nothing has happened since. Two rules at the same tick are like the second one alone.
        string much = Path.Combine(directory, "much.sim");
        using (var game = Town(much))
        {
            Require(game.SetRelationRules(new(1) { Together = new(1, 1) }) && game.SetRelationRules(new(2) { Together = new(100, 1, 30) }) && game.RecordTogether(new([Ada, Ben], 7)) == 1, "Setup: a long evening.");
            Require(Of(game, Ada, Ben)!.Affinity == 30, $"Not more than the most: {Text(Of(game, Ada, Ben))}");
            game.Save();
        }
        using var later = Open(much);
        Require(Of(later, Ada, Ben)!.Affinity == 30 && Refused(() => later.RecordTogether(new([Ada, Cleo], 6))).StartsWith("Tick 6 is before", StringComparison.Ordinal) && later.RecordTogether(new([Ada, Cleo])) == 1 && Of(later, Ada, Cleo)!.Together!.LastTick == 7, "It's still tick 7.");
    }

    // Whether they've become close by what has happened or by time together makes no difference. Everything goes into one number, and that's what fades.
    private static void ItIsOneNumber(string directory)
    {
        string slot = Path.Combine(directory, "one.sim");
        RelationRules rules = new(1) { Fade = 10, Together = new(40, 1, 80) };
        using (var game = Town(slot))
        {
            Require(game.SetRelationRules(rules), "Setup: rules.");
            // What Ada thinks of Ben comes from both, and what she thinks of Cleo only from a bond. Ben can't stand Dan, and has spent an evening with him.
            Require(game.RecordSocial(new("ab", 0, Ada, "bond", Ben) { Affinity = 40 }) && game.RecordSocial(new("ac", 0, Ada, "bond", Cleo) { Affinity = 60 }) && game.RecordSocial(new("bd", 0, Ben, "bond", "dan") { Affinity = -90 }), "Setup: how it starts.");
            Require(game.RecordTogether(new([Ada, Ben], 0)) == 1 && game.RecordTogether(new([Ben, "dan"], 0)) == 1, "Setup: two evenings.");
            Require(Of(game, Ada, Ben)!.Affinity == 60 && Of(game, Ben, Ada)!.Affinity == 40 && Of(game, Ben, "dan")!.Affinity == -50 && Of(game, "dan", Ben)!.Affinity == 40, $"The nearer it was to 80, the less it did: {Text(game.ReadSocial(new(Ben)))}");
            game.Save();
        }
        using var again = Open(slot);
        foreach (var (tick, friends, ben, foe) in new[] { (39, 60, 37, -50), (40, 59, 36, -49), (400, 50, 0, -13), (439, 50, 0, -10), (440, 49, 0, -9), (2_000, 0, 0, 0) })
        {
            At(again, tick);
            Require(Of(again, Ada, Ben)!.Affinity == friends && Of(again, Ada, Cleo)!.Affinity == friends && Of(again, Ben, Ada)!.Affinity == ben && Of(again, Ben, "dan")!.Affinity == foe,
                $"Tick {tick}: {All(again)}");
        }
        static string All(EngineSession game) => string.Join(" ", new[] { (Ada, Ben), (Ada, Cleo), (Ben, Ada), (Ben, "dan") }.Select(p => $"{p.Item1}-{p.Item2} {Of(game, p.Item1, p.Item2)!.Affinity}"));
    }

    // An evening together or an argument moves the clock on, too. A notice that has come to its end by then doesn't keep the save from opening, and one that hasn't is still there.
    private static void OldNews(string directory)
    {
        foreach (bool argue in new[] { false, true })
            foreach (var (until, there) in new[] { (9L, false), (10L, false), (11L, true) })
            {
                string slot = Path.Combine(directory, $"news-{argue}-{until}.sim");
                using (var game = Town(slot))
                {
                    Require(game.SetRelationRules(new(1) { Together = new(10, 1) }) && game.SetStandoffRules(new(1)) && game.AnnounceSocial(new("shut", 1, "square", "gate", "state", "closed", LearnUntil: until, PresentActors: [])).Applied, "Setup: a notice.");
                    Require(argue ? game.RecordStandoff(new(Ben, Ada, "won") { Tick = 10 }) : game.RecordTogether(new([Ada, Ben], 10)) == 1, "Setup: something without an event of its own.");
                    game.Save();
                }
                using (Open(slot)) { }
                Require((SaveEdits.Read(slot)["social"]!["announcements"]?.AsArray().Count ?? 0) == (there ? 1 : 0), $"{(argue ? "An argument" : "An evening")} at 10, and the notice ends at {until}.");
                // Saves from before this was right still have it. They open, and the next save is without it.
                if (!there) continue;
                string old = slot + ".old.sim";
                File.WriteAllBytes(old, SaveEdits.Edited(File.ReadAllBytes(slot), save => save["social"]!["announcements"]![0]!["learnUntil"] = 9));
                using (var game = Open(old)) game.Save();
                Require(SaveEdits.Read(old)["social"]!["announcements"] == null, "What has ended is gone from an old save.");
            }
    }

    // Back at neutral they start all over again. The ticks before that don't count for what comes after.
    private static void BackToNeutral(string directory)
    {
        string slot = Path.Combine(directory, "neutral.sim");
        using (var game = Town(slot))
        {
            Require(game.SetRelationRules(new(1) { Fade = 100, Together = new(1, 1) }) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Affinity = -13 }) && game.RecordTogether(new([Ada, Ben], 0)) == 1, "Setup: an evening.");
            Require(game.RecordSocial(new("h1", 50, Ben, "help", Ada)) && Of(game, Ada, Ben)!.Affinity == 0, $"Neutral: {Text(Of(game, Ada, Ben))}");
            game.Save();
        }
        using var again = Open(slot);
        Require(again.RecordSocial(new("h2", 50, Ben, "help", Ada)) && Of(At(again, 149), Ada, Ben)!.Affinity == 12 && Of(At(again, 150), Ada, Ben)!.Affinity == 11, $"A hundred ticks for the first point: {Text(Of(again, Ada, Ben))}");
    }

    // Two who suit each other get closer in the same time, and two who don't get on each other's nerves.
    private static void WhoSuitsWhom(string directory)
    {
        using var game = Camp(Path.Combine(directory, "suits.sim"), out _);
        void Is(string who, int revision, int lively, int bold) => Require(game.SetCharacter(new(who, revision) { Leanings = new() { ["lively"] = lively, ["bold"] = bold } }), "Setup: a character.");
        Is(Ada, 1, 80, 0); Is(Ben, 1, 100, -100); Is(Cleo, 1, -100, 50);
        Require(game.SetRelationRules(new(1) { Together = new(10, 1, 60), Fit = [new("lively", 200)] }), "Setup: rules.");
        Require(game.RecordTogether(new([Ada, Ben, Cleo, "dan"])) == 6, "All six pairs.");
        int Likes(string a, string b) { int one = Of(game, a, b)!.Affinity; Require(one == Of(game, b, a)!.Affinity, "Both the same."); return one; }
        Require((Likes(Ada, Ben), Likes(Ada, Cleo), Likes(Ben, Cleo), Likes(Ada, "dan")) == (26, -6, -10, 10), $"{Likes(Ada, Ben)} {Likes(Ada, Cleo)} {Likes(Ben, Cleo)} {Likes(Ada, "dan")}");
        // Opposites can attract, and people can change.
        Is(Ada, 2, 0, 100);
        Require(game.SetRelationRules(new(2) { Together = new(10, 1, 60), Fit = [new("bold", -50), new("lively", 200)] }), "Setup: other rules.");
        game.AdvanceAutonomy(new(1, 64, 1));
        Require(game.RecordTogether(new([Ada, Ben])) == 1 && Likes(Ada, Ben) == 34, $"Bold and shy: {Likes(Ada, Ben)}");
        for (int t = 2; t < 90; t++) { game.AdvanceAutonomy(new(t, 64, t)); game.RecordTogether(new([Ada, Ben, Cleo])); }
        Require((Likes(Ada, Ben), Likes(Ben, Cleo)) == (60, -60), $"Up to the limit both ways: {Likes(Ada, Ben)} {Likes(Ben, Cleo)}");
        // One evening that counts for a lot doesn't go beyond the limit either, and whoever is beyond it already stays there.
        foreach (int way in new[] { 1, -1 })
        {
            using var much = Camp(Path.Combine(directory, $"much{way}.sim"), out _);
            foreach (string who in new[] { Ada, Ben, Cleo }) Require(much.SetCharacter(new(who, 1) { Leanings = new() { ["lively"] = 100 } }), "Setup: a character.");
            Require(much.SetRelationRules(new(1) { Together = new(100, 1, 60), Fit = [new("lively", way * 300)] }) && much.RecordSocial(new("b", 0, Ada, "bond", Cleo) { Affinity = way * 80 }) && much.RecordTogether(new([Ada, Ben, Cleo])) == 3, "Setup: an evening.");
            Require((Of(much, Ada, Ben)!.Affinity, Of(much, Ada, Cleo)!.Affinity, Of(much, Cleo, Ada)!.Affinity) == (way * 60, way * 80, way * 60), $"{Of(much, Ada, Ben)!.Affinity} {Of(much, Ada, Cleo)!.Affinity} {Of(much, Cleo, Ada)!.Affinity}");
        }
    }

    // The game says how it starts between two people, once and for each of them, with a reason.
    private static void HowItStarts(string directory)
    {
        string slot = Path.Combine(directory, "starts.sim");
        string first;
        using (var game = Camp(slot, out _))
        {
            // Dan is somewhere else. It doesn't need them to be together.
            Require(game.RecordSocial(new("s1", 0, Ada, "bond", "dan", Value: "siblings") { Trust = 80, Affinity = 60 }), "A bond.");
            Require(!game.RecordSocial(new("s1", 0, Ada, "bond", "dan", Value: "siblings") { Trust = 80, Affinity = 60 }), "The same once more.");
            Require(game.RecordSocial(new("s2", 0, Ben, "bond", Ada) { Affinity = -30 }) && game.RecordSocial(new("s3", 0, Cleo, "bond", Ada) { Trust = 0 }), "Only one of the two.");
            Require(Of(game, Ada, "dan", true) is { Trust: 80, Affinity: 60, Reasons: [{ EventId: "s1", Kind: "bond", Value: "siblings", Trust: 30, Affinity: 60 }] } && Of(game, "dan", Ada) == null, $"Dan may see it differently: {Text(Of(game, Ada, "dan", true))}");
            Require(Of(game, Ben, Ada) is { Trust: 50, Affinity: -30 } && Of(game, Cleo, Ada) is { Trust: 0, Affinity: 0 }, "What isn't said is neutral.");
            foreach (var (e, why) in new (SocialEvent, string)[]
            {
                (new("x", 0, Ada, "bond", "dan") { Trust = 50 }, "this actor knows other already. A bond is how it starts."),
                (new("x", 0, Ada, "bond", Ben), "a bond needs other, and trust from 0 to 100 or affinity from -100 to 100."),
                (new("x", 0, Ada, "bond") { Trust = 50 }, "a bond needs other, and trust from 0 to 100 or affinity from -100 to 100."),
                (new("x", 0, Ada, "bond", Ben) { Trust = 101 }, "a bond needs other, and trust from 0 to 100 or affinity from -100 to 100."),
                (new("x", 0, Ada, "bond", Ben) { Affinity = -101 }, "a bond needs other, and trust from 0 to 100 or affinity from -100 to 100."),
                (new("x", 0, Ada, "bond", Ben, Subject: "x") { Affinity = 1 }, "a bond takes no subject, predicate, reference, until or private."),
                (new("x", 0, Ada, "bond", Ben, Private: true) { Affinity = 1 }, "a bond takes no subject, predicate, reference, until or private."),
                (new("x", 0, Ada, "bond", Ada) { Affinity = 1 }, "other has to be somebody else than the actor."),
                (new("x", 0, Ada, "help", Ben) { Affinity = 1 }, "trust and affinity only go with the kind bond."),
            }) Require(Refused(() => game.RecordSocial(e)) == "Invalid social event: " + why, $"{Text(e)}: {Refused(() => game.RecordSocial(e))}");
            Require(game.SetRelationRules(new(1) { Together = new(4, 1) }) && game.RecordTogether(new([Ada, Ben])) == 1, "Setup: they meet.");
            Require(Refused(() => game.RecordSocial(new("x", 0, Ada, "bond", Ben) { Trust = 50 })).EndsWith("A bond is how it starts.", StringComparison.Ordinal), "They've met already.");
            first = Text(game.ReadSocial(new(Ada) { Reasons = true }));
            game.Save();
        }
        using var again = Open(slot, null, "behavior");
        Require(Text(again.ReadSocial(new(Ada) { Reasons = true })) == first, "Opened again, it's the same.");
    }

    // For what somebody thinks of somebody else, the three events that count most. What was before they were neutral again doesn't count any more.
    private static void Reasons(string directory)
    {
        string slot = Path.Combine(directory, "reasons.sim");
        using (var game = Town(slot))
        {
            Require(game.SetRelationRules(new(1) { Fade = 10, FadeTrust = 10 }), "Setup: rules.");
            Require(game.RecordSocial(new("trick", 0, Ben, "deception", Ada)), "Setup: a deception.");
            At(game, 299);
            Require(Of(game, Ada, Ben, true) is { Trust: 49, Affinity: 0, Reasons: [{ EventId: "trick", Kind: "deception", Trust: -30, Affinity: -25, Tick: 0 }] }, $"Still a bit wary: {Text(Of(game, Ada, Ben, true))}");
            At(game, 300);
            Require(Of(game, Ada, Ben, true) is { Reasons.Length: 0 }, "Neutral again, for no reason.");
            Require(game.RecordSocial(new("p", 300, Ben, "promise", Ada)) && game.RecordSocial(new("k", 301, Ben, "kept", Ada, Reference: "p")), "Setup: a promise.");
            foreach (int i in new[] { 2, 3, 4 }) Helps(game, 300 + i, "h" + i);
            Require(Of(game, Ada, Ben, true)!.Reasons!.Select(r => r.EventId).SequenceEqual(["h4", "h3", "h2"]), $"The biggest first, and of those the latest: {Text(Of(game, Ada, Ben, true))}");
            // Whoever has been lied to doesn't find it among the reasons.
            Require(game.RecordSocial(new("char", 304, Cleo, "personality") { Personality = new(Honesty: 0) }), "Setup: a liar.");
            Require(game.RecordSocial(new("lie", 304, Cleo, "lie", Ada, "mill", "state", "burnt")), "Setup: a lie.");
            Require(Of(game, Ada, Cleo, true) is { Affinity: 1, Reasons.Length: 0 }, "Small talk is no reason.");
            // Something bigger stays first, even if it's the oldest.
            Require(game.RecordSocial(new("trap", 304, Ben, "deception", Cleo)), "Setup: another deception.");
            foreach (int i in new[] { 5, 6, 7 }) Helps(game, 300 + i, "c" + i, Ben, Cleo);
            Require(Of(game, Cleo, Ben, true)!.Reasons!.Select(r => r.EventId).SequenceEqual(["trap", "c7", "c6"]), $"The biggest first: {Text(Of(game, Cleo, Ben, true))}");
            game.Save();
        }
        using var again = Open(slot);
        Require(Of(again, Ada, Ben, true)!.Reasons!.Select(r => r.EventId).SequenceEqual(["h4", "h3", "h2"]) && Of(again, Ada, Ben)!.Reasons == null, "Opened again, it's the same. And only if somebody asks.");
    }

    /// <summary>Four people in a camp, with dan on a hill two ticks away.</summary>
    private static EngineSession Camp(string slot, out HostManifest manifest, string? encoding = null, string execution = "sim")
    {
        manifest = new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding };
        var game = EngineSession.Connect(manifest, slot);
        game.DefineNeed(new("rest", 100, 0)); game.DefineResource(new("bed", 100_000));
        foreach (string place in new[] { "camp", "hill" }) game.SupplyTarget(new("bed-" + place, "bed", 90_000, 1));
        game.SetupAutonomy(new([new("camp", ["hill"], ["bed-camp"]), new("hill", ["camp"], ["bed-hill"])], Execution: execution));
        foreach (string who in new[] { Ada, Ben, Cleo, "dan" }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "rest", 100)); game.EnrollActor(new(who, "camp")); }
        return game;
    }

    /// <summary>Six houses around a square, where they sleep. Everybody has time, and nobody lives nearer to somebody than to the others.</summary>
    private static EngineSession Square(string slot, string? encoding, RelationRules? rules, int? weight, bool characters = true)
    {
        var game = Open(slot, encoding, "behavior");
        if (rules == null) return game;
        game.DefineNeed(new("rest", 1_000, 4)); game.DefineResource(new("bed", 1_000_000)); game.DefineAction(new("nap", 1, "bed", 1, 40, [new("rest", 700)]));
        game.SupplyTarget(new("beds", "bed", 900_000, 1));
        game.SetupAutonomy(new([new("square", [.. Enumerable.Range(0, 6).Select(i => $"house{i}")], ["beds"]), .. Enumerable.Range(0, 6).Select(i => new Site($"house{i}", ["square"], []))]));
        for (int i = 0; i < 6; i++)
        {
            string who = $"m{i}";
            game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "rest", 900 - 40 * i));
            game.EnrollActor(new(who, $"house{i}", 40) { Discretionary = new(true, Cooldown: 6 + i, DwellTicks: 8, GatheringWeight: 0, SelfMaintenanceWeight: 0, AllowExplore: true) { AffinityWeight = weight } });
            // 0 and 3 are alike, 1 and 4, 2 and 5.
            if (characters) game.SetCharacter(new(who, 1) { Leanings = new() { ["lively"] = new[] { 100, -100, 0 }[i % 3], ["bold"] = new[] { 0, 0, 100 }[i % 3] } });
        }
        for (int i = 0; i < 6; i++) for (int j = 0; j < 6; j++) if (i != j) game.RecordSocial(new($"know{i}{j}", 0, $"m{i}", "bond", $"m{j}") { Trust = 50 });
        if (rules != null) Require(game.SetRelationRules(rules), "Setup: rules.");
        return game;
    }

    private static readonly RelationRules SquareRules = new(1) { Fade = 40, Together = new(4, 20, 90), Fit = [new("bold", 150), new("lively", 150)] };

    private static int[,] Visits(EngineSession game)
    {
        var visits = new int[6, 6];
        for (int i = 0; i < 6; i++)
            foreach (var r in game.ReadSocial(new($"m{i}")).Relationships) visits[i, r.Other[1] - '0'] = r.Together?.Times ?? 0;
        return visits;
    }

    // Nobody tells them to. Those who suit each other end up spending their free time together.
    private static void FriendsComeAbout(string directory)
    {
        using var game = Square(Path.Combine(directory, "square.sim"), null, SquareRules, 200);
        // The game only says who was at the same place at the same time.
        void Live(EngineSession world, long until, bool says)
        {
            for (long now = world.ReadAutonomy(new()).Tick, batch = world.ReadAutonomy(new()).Batch; now < until;)
            {
                now += 20;
                while (!world.AdvanceAutonomy(new(now, 512, ++batch)).CaughtUp) { }
                if (says) foreach (var here in Enumerable.Range(0, 6).Select(i => world.ReadAutonomy(new($"m{i}")).Actor!).Where(m => m.Step is not { ActionId: null }).GroupBy(m => m.Place).Where(g => g.Count() > 1))
                    world.RecordTogether(new([.. here.Select(m => m.Profile.ActorId)]));
            }
        }
        Live(game, 6_000, says: true);
        var first = Visits(game);
        Live(game, 9_000, says: false);
        // From now on only the visits count that they decide on themselves.
        int Often(EngineSession world, int[,]? before, bool friends)
        {
            var all = Visits(world);
            return Enumerable.Range(0, 6).Sum(i => Enumerable.Range(0, 6).Where(j => j != i && friends == (j == (i + 3) % 6)).Sum(j => all[i, j] - (before?[i, j] ?? 0)));
        }
        for (int i = 0; i < 3; i++) Require(Of(game, $"m{i}", $"m{i + 3}")!.Affinity >= 70, $"m{i} and m{i + 3} are close: {Text(Of(game, $"m{i}", $"m{i + 3}"))}");
        // Each has one friend among five.
        int with = Often(game, first, true), without = Often(game, first, false);
        Require(with * 4 > 2 * without, $"{with} visits to the friend, and {without} to the four others.");
        // The same people, if it makes no difference who they are.
        using var plain = Square(Path.Combine(directory, "plain.sim"), null, SquareRules with { Fit = null, Together = new(1, 1, 1) }, 0);
        Live(plain, 9_000, says: false);
        (with, without) = (Often(plain, null, true), Often(plain, null, false));
        Require(with * 4 < without * 3 / 2, $"Setup: without it, {with} visits to the friend and {without} to the four others.");
    }

    // The same for each size of step, each budget and each encoding, also opened again all the time.
    private static void AnyStep(string directory)
    {
        string? expected = null;
        foreach (var (step, budget, encoding, reopen) in new (int, int, string?, bool)[] { (700, 512, null, false), (1, 512, null, false), (7, 1, null, false), (9, 512, "br1", true), (4, 3, "br2", true) })
        {
            string slot = Path.Combine(directory, $"step{step}-{budget}-{encoding}.sim");
            var game = Square(slot, encoding, SquareRules, 150);
            long batch = 0;
            for (long until = 0; until < 700;)
            {
                until = Math.Min(until + step, 700);
                while (!game.AdvanceAutonomy(new(until, budget, ++batch)).CaughtUp) { }
                if (reopen) { game.Save(); game.Dispose(); game = Square(slot, encoding, null, null); }
            }
            string all = string.Join("\n", Enumerable.Range(0, 6).Select(i => Text(game.ReadSocial(new($"m{i}") { Reasons = true })) + Text(game.ReadAutonomy(new($"m{i}")).Actor!.Place)));
            string social = SaveEdits.Text(game.ExportCheckpointBytes())["social"]!.ToJsonString();
            expected ??= all + social;
            Require(all.Contains("\"times\":", StringComparison.Ordinal) && all + social == expected, $"Steps of {step}, budget {budget}, {encoding}: something else came of it.");
            game.Dispose();
        }
    }

    // What a save goes through once more when it's opened has to fade by the same rules: who may comfort whom, who has a reason to lie, and what they believed.
    private static void HistoryAgain(string directory)
    {
        string slot = Path.Combine(directory, "history.sim");
        string[] more = ["affect"];
        string before;
        using (var game = Town(slot, null, more))
        {
            Require(game.RecordSocial(new("trick", 0, Ben, "deception", Ada)) && game.SetRelationRules(new(1) { Fade = 10, FadeTrust = 10 }), "Setup: Ada doesn't trust Ben.");
            Require(game.RecordSocial(new("c", 0, Ada, "personality") { Personality = new(Honesty: 50, SelfInterest: 60) }), "Setup: Ada lies if she has a reason.");
            Require(Refused(() => game.SupportAffect(new("s0", 0, Ben, Ada))).StartsWith("Insufficient", StringComparison.Ordinal), $"Not yet: {Refused(() => game.SupportAffect(new("s0", 0, Ben, Ada)))}");
            Require(game.RecordSocial(new("saw", 90, Ada, "see", Subject: "mill", Predicate: "state", Value: "fine")), "Setup: she knows better.");
            Require(game.RecordSocial(new("lie", 90, Ada, "lie", Ben, "mill", "state", "burnt")), "She has a reason to lie to him.");
            At(game, 260);
            Require(game.SupportAffect(new("s1", 260, Ben, Ada)), "By now he may comfort her.");
            Require(Refused(() => game.RecordSocial(new("lie2", 260, Ada, "lie", Ben, "mill", "state", "gone"))) == "Actor has no motive to deceive this listener.", "And she has no reason to lie any more.");
            before = Text(game.ReadSocial(new(Ada) { Reasons = true })) + Text(game.ReadSocial(new(Ben)));
            game.Save();
        }
        using var again = Open(slot, null, more);
        Require(Text(again.ReadSocial(new(Ada) { Reasons = true })) + Text(again.ReadSocial(new(Ben))) == before, "Opened again, it's the same.");
    }

    // Who doesn't use it gets what they got before, in answers and in saves.
    private static void WithoutRules(string directory)
    {
        using var game = Town(Path.Combine(directory, "none.sim"));
        Helps(game, 0, "h"); At(game, 1_000_000);
        Require(Text(game.ReadSocial(new(Ada))) == """{"tick":1000000,"reports":[],"beliefs":[],"relationships":[{"other":"ben","trust":60,"affinity":12,"promises":0,"broken":0}],"groups":[]}""", Text(game.ReadSocial(new(Ada))));
        Require(SaveEdits.Text(game.ExportCheckpointBytes())["social"]!.AsObject().Select(p => p.Key).SequenceEqual(["events"]), "Nothing new in the save.");
        Require(Of(game, Ada, Ben, true) is { Reasons: [{ EventId: "h" }] }, "But they can ask for the reasons.");
    }

    // Whoever is dead, on the way or somewhere else isn't together with anybody. A refused call changes nothing.
    private static void WrongCalls(string directory)
    {
        using var game = Camp(Path.Combine(directory, "wrong.sim"), out _);
        foreach (var (rules, why) in new (RelationRules, string)[]
        {
            (new(0), "The first revision is 1."), (new(2), "Expected the next revision of the rules for relations."),
            (new(1) { Fade = 0 }, "fade, fadeClose and fadeTrust go from 1 to 1000000000 ticks for one point."), (new(1) { FadeTrust = 1_000_000_001 }, "fade, fadeClose and fadeTrust go from 1 to 1000000000 ticks for one point."),
            (new(1) { Fade = 1, FadeClose = -1 }, "fade, fadeClose and fadeTrust go from 1 to 1000000000 ticks for one point."),
            (new(1) { Fade = 1, Close = 101 }, "close goes from 1 to 100."), (new(1) { Close = 5 }, "close and fadeClose only go with fade."), (new(1) { FadeClose = 5 }, "close and fadeClose only go with fade."),
            (new(1) { Together = new(0, 1) }, "together needs points and most from 1 to 100, and every from 1."), (new(1) { Together = new(1, 0) }, "together needs points and most from 1 to 100, and every from 1."),
            (new(1) { Together = new(1, 1, 101) }, "together needs points and most from 1 to 100, and every from 1."),
            (new(1) { Fit = [new("x", 1)] }, "fit only goes with together."), (new(1) { Together = new(1, 1), Fit = [new("x", 301)] }, "fit takes up to 32 leanings, with points from -300 to 300."),
            (new(1) { Together = new(1, 1), Fit = [new("x", 1), new("x", 2)] }, "fit names a leaning twice."), (new(1) { Together = new(1, 1), Fit = [null!] }, "fit takes up to 32 leanings, with points from -300 to 300."),
        }) Require(Refused(() => game.SetRelationRules(rules)) == why, $"{Text(rules)}: {Refused(() => game.SetRelationRules(rules))}");
        var good = new RelationRules(1) { Fade = 10, Together = new(4, 5), Fit = [new("b", 1), new("a", 1)] };
        Require(game.SetRelationRules(good) && !game.SetRelationRules(good with { Fit = [new("a", 1), new("b", 1)] }), "The same once more, in another order.");
        Require(Refused(() => game.SetRelationRules(good with { Fade = 11 })) == "Conflicting revision of the rules for relations.", "Something else under the same number.");
        // Dan goes to the hill.
        game.DefineAction(new("look", 1, "bed", 1, 1, [new("rest", 1)]));
        Require(game.SetCommitment(new("dan", "look", "guild", 1, "look", 0, 40, 90, "bed-hill")), "Setup: Dan has something to do there.");
        game.AdvanceAutonomy(new(1, 64, 1));
        string before = Convert.ToBase64String(game.ExportCheckpointBytes());
        foreach (var (report, why) in new (TogetherReport, string)[]
        {
            (new([]), "Name 2 to 64 different people."), (new([Ada]), "Name 2 to 64 different people."), (new([Ada, Ada]), "Name 2 to 64 different people."), (new(null!), "Name 2 to 64 different people."),
            (new([.. Enumerable.Range(0, 65).Select(i => $"p{i}")]), "Name 2 to 64 different people."),
            (new([Ada, "nobody"]), "'nobody' isn't bound to anybody."), (new([Ada, "dan"]), "Participants are not together."), (new([Ada, Ben, "dan"]), "Participants are not together."),
            (new([Ada, Ben], 0), "Use the shared behavior tick."), (new([Ada, Ben], 2), "Use the shared behavior tick."),
        }) Require(Refused(() => game.RecordTogether(report)) == why, $"{Text(report)}: {Refused(() => game.RecordTogether(report))}");
        Require(Convert.ToBase64String(game.ExportCheckpointBytes()) == before, "A refused call changes nothing.");
        Require(game.RecordTogether(new([Ada, Ben], 1)) == 1, "Those two are.");
        using var town = Town(Path.Combine(directory, "gone.sim"));
        At(town, 5);
        Require(town.SetRelationRules(new(1) { Together = new(4, 5) }) && town.RecordSocial(new("gone", 5, Cleo, "exit")), "Setup: Cleo is gone.");
        Require(Refused(() => town.RecordTogether(new([Ada, Cleo]))) == "'cleo' isn't here any more." && Refused(() => town.RecordTogether(new([Ada, Ben], 4))).StartsWith("Tick 4 is before", StringComparison.Ordinal), "Not with who's gone, and not in the past.");
        Require(town.RecordTogether(new([Ada, Ben], 9)) == 1 && Refused(() => Helps(town, 8, "early")).Contains("tick 8 is before the latest one, 9.", StringComparison.Ordinal), "Time goes on with it.");
        // Somebody is on the road, and there's no map of places.
        using var road = Town(Path.Combine(directory, "road.sim"), null, "network");
        foreach (string place in new[] { "alpha", "beta" }) Require(road.DefineSettlement(new($"def-{place}", 0, place)), "Setup: a town.");
        Require(road.DefineRoute(new("def-road", 0, "road", "alpha", "beta", 20, 4)) && road.SetRelationRules(new(1) { Together = new(4, 5) }) && road.DispatchCaravan(new("leave", 0, "caravan", "road", "alpha", "beta", Ada)), "Setup: Ada travels.");
        Require(Refused(() => road.RecordTogether(new([Ben, Ada], 3))) == "'ada' is on the way with a caravan." && road.RecordTogether(new([Ben, Cleo], 3)) == 1, "Not with Ada.");
    }

    // Two people who have only been together know each other as well as others do.
    private static void TheyKnowEachOther(string directory)
    {
        // Ben lives on the hill now. Ada only cares about that once they've spent an evening together.
        foreach (bool meet in new[] { false, true })
        {
            using var game = Camp(Path.Combine(directory, $"homes-{meet}.sim"), out _);
            Require(game.SetRelationRules(new(1) { Together = new(4, 5) }) && game.RecordLifecycle(new("start", 0, Ben, "arrive")) && game.SetCharacter(new(Ben, 1)) && game.ReportHome(new(Ben, 1, 0, "hill")) && game.DefineRubric(new("near", 1) { Peers = 1_000 }), "Setup: Ben has moved.");
            if (meet) Require(game.RecordTogether(new([Ada, Ben])) == 1, "Setup: they meet.");
            game.ReportNeedDelta(new("town", "restless", Ada, "rest", -80, 0, "guild", "restless"));
            game.AdvanceAutonomy(new(5, 64, 1));
            var hill = game.ChoosePlace(new(Ada, "near") { Explain = true }).Places!.Single(p => p.Id == "hill");
            Require(hill.Score > 0 == meet, $"She'd like to live near him, met {meet}: {Text(hill)}");
        }
        // While the relations are switched off, nobody asks for help by them, and nobody can be taken off the list for good.
        foreach (string execution in new[] { "sim", "host" }) foreach (bool meet in new[] { false, true }) foreach (bool off in new[] { false, true })
        {
            string slot = Path.Combine(directory, $"off-{execution}-{meet}-{off}.sim");
            HostManifest manifest;
            using (var game = Camp(slot, out manifest, execution: execution))
            {
                Require(game.SetRelationRules(new(1) { Together = new(4, 5) }) && (!meet || game.RecordTogether(new([Ada, Ben])) == 1), "Setup: they meet.");
                game.ReportNeedDelta(new("town", "ill", Ada, "rest", -80, 0, "guild", "ill"));
                Require(game.SetHelpPolicy(new(Ada, 1, 0, 1_000, "rest", 50, 1, "assist", [new(Ben, "assist", true)])), "Setup: Ada may ask Ben.");
                game.Save();
            }
            using var again = EngineSession.Connect(off ? manifest with { Enable = ["identity", "behavior"] } : manifest, slot);
            if (execution == "host") { string why = Refused(() => again.RetireActor(new("town", "gone", "dan", 1, 0, 0, "left"))); Require(why.StartsWith("Restore social context", StringComparison.Ordinal) == (off && meet), $"Off {off}, met {meet}: {why}"); continue; }
            for (int i = 1; i <= 6; i++) again.AdvanceAutonomy(new(i, 64, i));
            var asked = again.ReadHelpIntent(new(Ada));
            Require(asked != null == !(off && meet), $"Off {off}, met {meet}: {Text(asked)}");
        }
    }

    // Every module has a clock of its own. The rules can begin later than what two people do, and the save opens all the same.
    private static void EachWithItsOwnClock(string directory)
    {
        string slot = Path.Combine(directory, "trade.sim");
        HostManifest manifest = new(1, "town", Provides, ["identity", "social", "economy", "commerce"]) { Judgment = "exact" };
        using (var game = Town(slot, null, "economy", "commerce"))
        {
            Require(game.Trade(new("s1", "stock", Ada, 100, Site: "camp", Good: "corn", Units: 5)) && game.SetRelationRules(new(1) { Fade = 10, Together = new(4, 5) }), "Setup: a trade, and then rules.");
            game.Save();
        }
        manifest = manifest with { Enable = [.. manifest.Enable, "behavior"] };
        using (var game = EngineSession.Connect(manifest, slot))
        {
            game.DefineNeed(new("rest", 1_000, 0)); game.SetupAutonomy(new([new("camp", ["hill"], []), new("hill", ["camp"], [])]));
            foreach (string who in new[] { Ada, Ben }) { game.AddNeed(new(who, "rest", 900)); game.EnrollActor(new(who, "camp", 40) { Discretionary = new(true, Cooldown: 4, DwellTicks: 4, GatheringWeight: 0, SelfMaintenanceWeight: 0) }); }
            for (int t = 1; t <= 50; t++) game.AdvanceAutonomy(new(t, 64, t));
            Require(Of(game, Ada, Ben) is { Affinity: > 4, Together: { Times: > 1, LastTick: <= 50 } }, $"Setup: they visit each other. {Text(Of(game, Ada, Ben))}");
            game.Save();
        }
        using (var game = EngineSession.Connect(manifest, slot)) Require(Of(game, Ada, Ben)!.Together!.Times > 1, "It opens.");
        // So late that no social event could have that tick.
        using var late = Town(Path.Combine(directory, "late.sim"), null, "economy", "commerce");
        Require(late.Trade(new("s1", "stock", Ada, 2_000_000_000_000, Site: "camp", Good: "corn", Units: 5)), "Setup: a very late trade.");
        string before = Convert.ToBase64String(late.ExportCheckpointBytes());
        Require(Refused(() => late.SetRelationRules(new(1) { Fade = 10 })) == "Tick 2000000000000 is too late for new rules. The last one is 1000000000000." && Convert.ToBase64String(late.ExportCheckpointBytes()) == before, "Too late for rules.");
    }

    // Everything happens at tick 5,000, and by then nobody feels anything any more. It makes no difference whether somebody else has done something at that tick before.
    private static void WhatTheyThinkThen(string directory)
    {
        foreach (bool told in new[] { false, true })
        {
            void Then(EngineSession game) { if (told) At(game, 5_000); }
            RelationRules rules = new(1) { Fade = 1, FadeTrust = 1 };
            using (var game = Town(Path.Combine(directory, $"grief-{told}.sim"), null, "affect"))
            {
                game.DefineMoodCause(new("loss", -40, 500)); game.SetMoodPolicy(new(0, LossSpread: new("loss")));
                Require(game.SetRelationRules(rules) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Trust = 100, Affinity = 100 }), "Setup: a friend.");
                Then(game);
                game.RecordMoodCause(new("lost", 5_000, Ben, "loss") { SpreadByRelation = true });
                Require(game.AffectStatus(new(Ada)).Actors.Single().TargetMorale == 50, $"Told {told}: Ada grieves. {Text(game.AffectStatus(new(Ada)))}");
            }
            using (var game = Town(Path.Combine(directory, $"buy-{told}.sim"), null, "economy", "commerce"))
            {
                foreach (string who in new[] { Ada, Ben, Cleo, "dan" }) game.OpenAccount(new(who, "coin", 1_000));
                Require(game.SetRelationRules(rules) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Trust = 90, Affinity = 60 }), "Setup: a friend.");
                foreach (var (offer, seller) in new[] { ("a", Cleo), ("z", Ben) }) { game.Trade(new("lot-" + offer, "stock", seller, 0, Site: "camp", Good: "corn", Units: 5)); game.Trade(new("offer-" + offer, "offer", seller, 0, Reference: "lot-" + offer, Units: 5, Price: 3)); }
                Then(game);
                Require(game.Trade(new("buy", "buy", Ada, 5_000, Site: "camp", Good: "corn", Units: 1, Price: 5, Other: "dan", Due: 5_010)) && game.ReadTrade().Orders.Single().Seller == Cleo, $"Told {told}: Ada buys from {game.ReadTrade().Orders.FirstOrDefault()?.Seller}.");
            }
            // The same for somebody who orders goods and for a workshop that takes on somebody. Everything else is alike, so the first by name gets it.
            using (var game = Town(Path.Combine(directory, $"order-{told}.sim"), null, "economy", "commerce"))
            {
                foreach (string who in new[] { Ada, Ben, Cleo, "dan" }) game.OpenAccount(new(who, "coin", 1_000));
                Require(game.SetRelationRules(rules) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Trust = 90, Affinity = 60 }), "Setup: a friend.");
                foreach (var (offer, seller) in new[] { ("a", Cleo), ("z", Ben) }) { game.Trade(new("lot-" + offer, "stock", seller, 0, Site: "farm", Good: "corn", Units: 5)); game.Trade(new("offer-" + offer, "offer", seller, 0, Reference: "lot-" + offer, Units: 5, Price: 3)); }
                game.Trade(new("haul", "freightBid", "dan", 0, Site: "farm", Good: "corn", Units: 9, Wage: 1, Due: 9_999) { Destination = "camp", Transit = 1 });
                game.Trade(new("plan", "procure", Ada, 0, Site: "camp", Good: "corn", Units: 1, Price: 5, Wage: 2, Due: 9_999));
                game.Trade(new("feed", "stock", Ada, 0, Site: "camp", Good: "raw", Units: 24)); game.Trade(new("machine", "stock", Ada, 0, Site: "camp", Good: "tool", Units: 1));
                game.Trade(new("permit", "workshop", Ada, 0, Reference: "feed", Site: "camp", Good: "bread", Units: 10, Price: 12, Wage: 3, Due: 9_999, Tool: "machine", Waste: 1) { UnitCost = 1 });
                foreach (var (bid, who) in new[] { ("bid-a", Cleo), ("bid-z", Ben) }) game.Trade(new(bid, "applyWork", who, 0, Site: "camp", Good: "bread", Units: 8, Wage: 2, Due: 9_999));
                foreach (string who in new[] { "dan", Ben }) game.Trade(new("want-" + who, "shortage", who, 0, Site: "camp", Good: "bread"));
                Then(game);
                string? worker = game.PlanWorkshop(new("start", 5_000, "camp", "bread")).Batch?.Other;
                Require(worker == Cleo, $"Told {told}: Ada takes on {worker}.");
                Require(game.Trade(new("look", "source", Ada, 5_000, "plan")) && game.ReadTrade().Orders.Single().Seller == Cleo, $"Told {told}: Ada orders from {game.ReadTrade().Orders.FirstOrDefault()?.Seller}.");
            }
            // By then Ada doesn't dislike Ben any more. So his death touches her, and she has no room for that. Nothing happens, and he lives on.
            using (var game = Town(Path.Combine(directory, $"death-{told}.sim"), null, "affect"))
            {
                foreach (string who in new[] { Ada, Ben }) game.RecordLifecycle(new($"seed-{who}", 0, who, "seed", Stage: "adult"));
                game.DefineMoodCause(new("loss", -40, 500));
                for (int i = 0; i < 64; i++) game.DefineMoodCause(new("c" + i, 1, 100_000));
                game.SetMoodPolicy(new(0, LossSpread: new("loss", StrangerWeightBps: 5_000)));
                for (int i = 0; i < 64; i++) game.RecordMoodCause(new("e" + i, 0, Ada, "c" + i));
                Require(game.SetRelationRules(rules) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Affinity = -50 }), "Setup: she dislikes him.");
                Then(game);
                string before = Convert.ToBase64String(game.ExportCheckpointBytes());
                Require(Refused(() => game.RecordLifecycle(new("dies", 5_000, Ben, "death"))).StartsWith("The limit 'activeMoodCauses'", StringComparison.Ordinal) && Convert.ToBase64String(game.ExportCheckpointBytes()) == before, $"Told {told}: a refused death changes nothing.");
            }
        }
    }

    // On the map they decide at its tick, whether or not anything has been told since. Here everything they thought of each other has faded long ago.
    private static void OnTheMap(string directory)
    {
        foreach (bool told in new[] { false, true })
        {
            long batch = 0;
            EngineSession Map(string name, int rest, params string[] more)
            {
                var game = Town(Path.Combine(directory, $"{name}-{told}.sim"), null, ["behavior", .. more]);
                game.DefineNeed(new("rest", 1_000, 1)); game.DefineResource(new("room", 1_000)); game.SupplyTarget(new("gate", "room", 900, 1));
                game.DefineAction(new("watch", 1, "room", 1, 3, [new("rest", 20)]) { AgreementOnly = true });
                game.SetupAutonomy(new([new("camp", ["hill"], ["gate"]), new("hill", ["camp"], [])]));
                foreach (string who in new[] { Ada, Ben, Cleo }) game.AddNeed(new(who, "rest", rest));
                Require(game.SetRelationRules(new(1) { Fade = 1, FadeTrust = 1 }), "Setup: rules.");
                batch = 0; return game;
            }
            void To(EngineSession game, long tick)
            {
                for (long now = game.ReadAutonomy(new()).Tick; now < tick; now++) game.AdvanceAutonomy(new(now + 1, 64, ++batch));
                if (told && tick % 10 == 0) At(game, tick);
            }
            // She only visits people she doesn't dislike.
            using (var game = Map("visit", 1_000))
            {
                foreach (string who in new[] { Ada, Ben }) game.EnrollActor(new(who, "camp", 1) { Discretionary = who == Ada ? new(true, Cooldown: 4, DwellTicks: 4, GatheringWeight: 0, SelfMaintenanceWeight: 0) : null });
                Require(game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Affinity = -40 }), "Setup: she dislikes him.");
                long first = 0;
                while (first < 120 && game.DiscretionaryStatus(new(Ada)).Actors.Single().Active == null) To(game, ++first);
                Require(first is > 20 and < 40, $"Told {told}: the first visit is at {first}.");
            }
            // She'd rather visit Cleo, whom she likes now, than Ben, whom she liked long ago.
            using (var game = Map("whom", 1_000))
            {
                foreach (string who in new[] { Ada, Ben, Cleo }) game.EnrollActor(new(who, "camp", 1));
                Require(game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Trust = 100, Affinity = 100 }), "Setup: a friend.");
                To(game, 200);
                Require(game.RecordSocial(new("c", 200, Ada, "bond", Cleo) { Trust = 80, Affinity = 60 }) && game.SetDiscretionaryPolicy(new(Ada, 1, new(true, GatheringWeight: 0, SelfMaintenanceWeight: 0))), "Setup: another friend.");
                for (long t = 201; t < 220 && game.DiscretionaryStatus(new(Ada)).Actors.Single().Active == null; t++) To(game, t);
                Require(game.DiscretionaryStatus(new(Ada)).Actors.Single().Active is { PeerActorId: Cleo }, $"Told {told}: she visits {Text(game.DiscretionaryStatus(new(Ada)).Actors.Single().Active)}");
            }
            // How much it counts that a friend lives there.
            using (var game = Map("near", 1_000))
            {
                foreach (string who in new[] { Ada, Ben }) game.EnrollActor(new(who, who == Ada ? "camp" : "hill", 1));
                Require(game.DefineRubric(new("near", 1) { Peers = 1_000 }) && game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Affinity = 40 }), "Setup: a friend.");
                string points = string.Join(" ", new long[] { 15, 30, 45 }.Select(t => { To(game, t); return game.ChoosePlace(new(Ada, "near") { Options = [new("a"), new("b") { Peers = [Ben] }] }).Score; }));
                Require(points == "250 100 0", $"Told {told}: how much a friend counts: {points}");
            }
            // She has trusted Cleo long ago. Now both are alike to her, so she asks the first one.
            using (var game = Map("help", 150))
            {
                foreach (string who in new[] { Ada, Ben, Cleo }) game.EnrollActor(new(who, "camp", 1));
                Require(game.RecordSocial(new("b", 0, Ada, "bond", Cleo) { Trust = 90, Affinity = 40 }) && game.SetHelpPolicy(new(Ada, 1, 0, 500, "rest", 50, 1, "assist", [new(Ben, "assist", true), new(Cleo, "assist", true)])), "Setup: she can ask for help.");
                for (long t = 1; t < 140 && game.ReadHelpIntent(new(Ada)) == null; t++) To(game, t);
                Require(game.ReadHelpIntent(new(Ada)) is { Recipient: Ben }, $"Told {told}: she asks {Text(game.ReadHelpIntent(new(Ada)))}");
            }
            // She didn't trust him, so she'd have declined.
            using (var game = Map("offer", 600))
            {
                foreach (string who in new[] { Ada, Ben }) game.EnrollActor(new(who, "camp", 1));
                Require(game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Trust = 0 }), "Setup: she doesn't trust him.");
                string Answer(string id, long now) { game.SubmitOffer(new(id, 1, Ada, Ben, "guild", now + 5, [new("t", "watch", 1, "gate", now, now + 20)])); return game.ConsiderOffer(new(id, 1, Ada, "guild")).Decision; }
                To(game, 1); string early = Answer("early", 1); To(game, 200);
                Require(early == "decline" && Answer("late", 200) == "accept", $"Told {told}: at first she says {early}.");
            }
            // Long ago they'd have voted for Ben, had asked Zoe, and Ben would have paid for Eve because he liked her.
            using (var game = Map("share", 1_000, "economy", "institutions", "cooperation"))
            {
                game.DefineNeed(new("food", 100, 0));
                foreach (var (who, starts, pays, gives) in new[] { (Ada, 80, 5, 0), (Ben, 70, 5, 0), ("eve", 0, 0, 0), ("xia", 0, 0, 12), ("zoe", 0, 0, 12) })
                {
                    if (who is not (Ada or Ben)) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "rest", 1_000)); }
                    game.OpenAccount(new(who, "coin", 20)); game.AddNeed(new(who, "food", 95)); game.EnrollActor(new(who, "camp", 75));
                    game.SetCooperation(new(who, "food", 1, starts, 25, pays, 5, gives, gives > 0 ? 5 : 0));
                }
                foreach (var (who, whom) in new[] { (Ada, Ben), ("eve", Ben), ("xia", Ben), ("zoe", Ben), ("eve", "zoe"), (Ben, "eve") }) Require(game.RecordSocial(new($"{who}-{whom}", 0, who, "bond", whom) { Trust = 90, Affinity = 40 }), "Setup: friends.");
                To(game, 200);
                game.ReportNeedDelta(new("town", "hungry", "eve", "food", -25, 200, "guild", "spoiled"));
                for (long t = 201; t < 215 && game.ReadCooperation(new("eve")).Last == null; t++) To(game, t);
                Require(game.ReadCooperation(new("eve")).Last is { Leader: Ada, Worker: "xia", Payments: [{ Actor: Ada }] }, $"Told {told}: who leads, gives and pays: {Text(game.ReadCooperation(new("eve")).Last)}");
            }
        }
    }

    // Whether Ada has a reason to lie to Ben only depends on events between the two. Time together and what a norm takes off don't count, and the save opens afterwards.
    private static void ALie(string directory)
    {
        foreach (var (name, start, fit, norm, after, lies) in new[] { ("came to like him", -30, 100, false, 60, true), ("came to dislike him", 10, -300, false, -60, false), ("breach", 0, 0, true, -30, false), ("nothing", 0, 0, false, 0, false), ("always", -1, 0, false, -1, true) })
        {
            string slot = Path.Combine(directory, $"lie-{start}-{norm}.sim");
            var game = Open(slot, null, "behavior", "coalitions");
            foreach (string who in new[] { Ada, Ben }) { game.BindActor(new(who, who, "person", Capabilities: ["witness"])); Require(game.SetCharacter(new(who, 1) { Leanings = new() { ["lively"] = 100 } }), "Setup: a character."); }
            game.DefineNeed(new("rest", 100, 0)); game.SetupAutonomy(new([new("camp", [], [])]));
            Require(game.SetRelationRules(new(1) { Together = new(10, 1, 60), Fit = [new("lively", fit)] }) && game.RecordSocial(new("p", 0, Ada, "personality") { Personality = new(50, 60, 50, 50) }), "Setup: she could lie.");
            if (start != 0) Require(game.RecordSocial(new("b", 0, Ada, "bond", Ben) { Affinity = start }), "Setup: how it starts.");
            if (norm)
            {
                game.RecordSocial(new("saw", 0, Ada, "see", Subject: Ben, Predicate: "conduct", Value: "breach")); game.DefineNorm(new("n", 0, "norm", "conduct", 30, 30, 5, "No breaches."));
                Require(game.ReportNormBreach(new("nb", 0, "norm", Ada, Ben, "saw")), "Setup: Ben has broken it.");
            }
            for (int t = 1; t <= 40; t++) { game.AdvanceAutonomy(new(t, 64, t)); if (fit != 0) game.RecordTogether(new([Ada, Ben], t)); }
            Require(game.RecordSocial(new("s", 40, Ada, "see", Subject: "granary", Predicate: "availability", Value: "stocked")) && (Of(game, Ada, Ben)?.Affinity ?? 0) == after, $"{name}: {Text(Of(game, Ada, Ben))}");
            string said = Refused(() => game.RecordSocial(new("lie", 40, Ada, "lie", Ben, Subject: "granary", Predicate: "availability", Value: "empty")));
            Require(said == (lies ? "nothing" : "Actor has no motive to deceive this listener.") && (!lies || game.ReadSocial(new(Ada)).Deceptions is [{ Motive: "distrust" }]), $"{name}: {said} {Text(game.ReadSocial(new(Ada)).Deceptions)}");
            game.Save(); game.Dispose();
            using var again = Open(slot, null, "behavior", "coalitions");
            Require((again.ReadSocial(new(Ada)).Deceptions?.Length ?? 0) == (lies ? 1 : 0) && (Of(again, Ada, Ben)?.Affinity ?? 0) == after, $"{name}, opened again: {Text(again.ReadSocial(new(Ada)))}");
        }
    }

    // An evening is an operation like any other. And whoever spends one with somebody hears the news.
    private static void AnEveningIsMoreThanPoints(string directory)
    {
        using (var game = Town(Path.Combine(directory, "fork.sim")))
        {
            Require(game.SetRelationRules(new(1) { Together = new(4, 2) }), "Setup: rules.");
            using var fork = game.Fork(new(MaxOperations: 3, MaxTickAdvance: 1_000));
            int worked = Enumerable.Range(1, 50).Count(t => { try { return fork.RecordTogether(new([Ada, Ben], t)) == 1; } catch (InvalidOperationException) { return false; } });
            Require(worked == 3 && Refused(() => Helps(fork, 60, "h")) != "nothing", $"{worked} evenings in a fork with three operations.");
        }
        foreach (var (how, hears) in new[] { ("nothing", false), ("bond", false), ("help", true), ("together", true), ("again", false) })
        {
            using var game = EngineSession.Connect(new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"news-{how}.sim"));
            foreach (string who in new[] { Ada, Ben }) { game.BindActor(new(who, who, "person")); game.RecordLifecycle(new($"start-{who}", 0, who, "arrive")); }
            game.DefineNeed(new("rest", 100, 0)); game.SetupAutonomy(new([new("camp", ["hill"], []), new("hill", ["camp"], [])]));
            Require(game.DefineRubric(new("near", 1) { Peers = 1_000 }) && game.SetRelationRules(new(1) { Together = new(40, 1) }) && game.SetCharacter(new(Ben, 1)) && game.ReportHome(new(Ben, 1, 0, "camp")), "Setup: Ben lives in the camp.");
            Require(game.RecordSocial(new("know", 0, Ada, "bond", Ben) { Affinity = 50 }) && (how != "again" || game.RecordTogether(new([Ada, Ben])) == 1) && game.ReportHome(new(Ben, 2, 0, "hill")), "Setup: he moves to the hill, and Ada doesn't know.");
            if (how == "help") Helps(game, 0, "h");
            if (how == "bond") game.RecordSocial(new("h", 0, Ben, "bond", Ada) { Affinity = 10 });
            // Once in a tick is enough for the same two. The second time nothing happens.
            if (how is "together" or "again") Require(game.RecordTogether(new([Ada, Ben])) == (how == "together" ? 1 : 0), "Setup: an evening.");
            bool behind = SaveEdits.Text(game.ExportCheckpointBytes())["behavior"]!.ToJsonString().Contains("\"beliefs\":[{", StringComparison.Ordinal);
            Require(behind == !hears, $"After {how} she still thinks he lives in the camp: {behind}");
        }
    }

    // The map is switched off, and its clock stands at 50. New rules begin there. Two guests still can have spent an evening before that.
    private static void WithoutTheMap(string directory)
    {
        string slot = Path.Combine(directory, "map.sim");
        HostManifest manifest;
        using (var game = Camp(slot, out manifest)) { foreach (string guest in new[] { "eve", "kim" }) game.BindActor(new(guest, guest, "person")); game.AdvanceAutonomy(new(50, 64, 1)); game.Save(); }
        using (var game = EngineSession.Connect(manifest with { Enable = ["identity", "social"] }, slot))
        {
            Require(game.SetRelationRules(new(1) { Fade = 10, Together = new(4, 5) }), "Setup: rules.");
            Require(game.RecordTogether(new(["eve", "kim"], 20)) == 1 && game.RecordTogether(new(["eve", "kim"])) == 1 && Of(game, "eve", "kim") is { Affinity: 7, Together: { Times: 2, LastTick: 50 } }, $"Two evenings: {Text(Of(game, "eve", "kim"))}");
            game.Save();
        }
        using var again = EngineSession.Connect(manifest, slot);
        Require(Of(again, "eve", "kim") is { Affinity: 7 }, "It opens, with the map as well.");
        // The other way round: while the relations are switched off, an evening still says how late it is.
        string town = Path.Combine(directory, "late.sim");
        using (var game = Town(town, null, "network")) { Require(game.SetRelationRules(new(1) { Together = new(4, 5) }) && game.RecordTogether(new([Ada, Ben], 80)) == 1, "Setup: an evening."); game.Save(); }
        foreach (string[] on in new[] { new[] { "identity", "social", "network" }, ["identity", "network"] })
        {
            using var game = EngineSession.Connect(new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], on), town);
            Require(Refused(() => game.DefineSettlement(new("early", 20, "alpha"))) != "nothing" && game.DefineSettlement(new("late", 80, "alpha")), $"Nothing new at tick 20, with {string.Join(", ", on)}.");
        }
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "broken.sim");
        var manifest = new HostManifest(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social"]) { Judgment = "exact" };
        using (var game = Town(slot))
        {
            At(game, 5); Require(game.SetRelationRules(new(1) { Fade = 10, Together = new(4, 5) }), "Setup: rules.");
            At(game, 9); Require(game.SetRelationRules(new(2) { Fade = 20, Together = new(4, 5), Fit = [new("a", 1), new("b", 1)] }) && game.RecordTogether(new([Ada, Ben, Cleo], 12)) == 3, "Setup: together.");
            game.Save();
        }
        static JsonNode Relations(JsonObject save) => save["social"]!["relations"]!;
        SaveEdits.Open(manifest, slot, save => Relations(save)["together"]![0]!["ofB"]!["rest"] = 1, game => Require(Of(game, Ada, Ben) is { Affinity: 4 }, "Setup: it opens."));
        foreach (var edit in new Action<JsonNode>[]
        {
            r => r["rules"] = new JsonArray(), r => r["rules"]![1]!["tick"] = 5, r => r["rules"]![0]!["tick"] = -1, r => r["rules"]![1]!["rules"]!["revision"] = 1,
            r => r["rules"]![0]!["rules"]!["fade"] = 0, r => r["rules"]![1]!["rules"]!["fit"]!.AsArray().Add(new JsonObject { ["leaning"] = "a", ["points"] = 1 }), r => r["rules"]![1]!["rules"]!["fit"]![0]!["leaning"] = "z",
            r => r["together"]![0]!["a"] = "nobody", r => r["together"]![0]!["b"] = "aaa", r => r["together"]![0]!["b"] = "zoe", r => r["together"]![1]!["b"] = Ben, r => r["together"]![0]!["ofB"]!["affinity"] = 101, r => r["together"]![0]!["ofB"]!["affinity"] = 0,
            r => r["together"]![0]!["ofA"]!["affinity"] = -101, r => r["together"]![0]!["ofA"]!["rest"] = -1, r => r["together"]![0]!["ofB"]!["part"] = 10_000, r => r["together"]![0]!["ofA"]!["at"] = 11,
            r => r["together"]![0]!["ofA"]!["at"] = 1_000_000_000_001, r => r["together"]![0]!["times"] = 0, r => r["together"]![0]!["last"] = -1,
        }) SaveEdits.Refuse(manifest, slot, "Inconsistent social history.", save => { Relations(save)["together"]![0]!["ofB"]!["rest"] = 3; edit(Relations(save)); });
        foreach (string rows in new[] { "rules", "together" }) SaveEdits.Refuse(manifest, slot, "A row is empty.", save => Relations(save)[rows]![0] = null);
    }

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { Fades, LikeCounting, TimeTogetherCounts, ItIsOneNumber, OldNews, BackToNeutral, WhoSuitsWhom, HowItStarts, Reasons, FriendsComeAbout, AnyStep, HistoryAgain, WithoutRules, WrongCalls, TheyKnowEachOther, EachWithItsOwnClock, WhatTheyThinkThen, OnTheMap, ALie, AnEveningIsMoreThanPoints, WithoutTheMap, BrokenSaves }) scene(directory);
        Console.WriteLine("PASS: #441 relations change with time");
    }
}
