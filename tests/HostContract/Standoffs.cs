#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#667: who gives way to whom comes from what happens between people. The same rules hold for everybody, and nobody is marked as anything.</summary>
internal static class StandoffsContract
{
    private const string Ada = "ada", Ben = "ben", Cleo = "cleo", Dan = "dan";
    private static readonly string[] Provides = ["actorIds", "opportunities", "actionOutcomes", "accountIds", "openingBalances", "placeIds", "goodIds"];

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
    private static string Bytes(EngineSession game) => Convert.ToBase64String(game.ExportCheckpointBytes());

    /// <summary>Four people who aren't on a map. The game says when each thing happens.</summary>
    private static EngineSession Town(string slot, string? encoding = null, params string[] more)
    {
        var game = EngineSession.Connect(new(1, "town", Provides, ["identity", "social", .. more]) { Judgment = "exact", CheckpointEncoding = encoding }, slot);
        foreach (string who in new[] { Ada, Ben, Cleo, Dan }) game.BindActor(new(who, who, "person"));
        return game;
    }

    private static WayWith? Way(EngineSession game, string who, string other) => game.StandoffStatus(new(who)).With.SingleOrDefault(w => w.Other == other);
    private static int Boldness(EngineSession game, string who) => game.StandoffStatus(new(who)).Boldness;

    private static int clock;
    private static EngineSession At(EngineSession game, long tick)
    {
        Require(game.RecordSocial(new($"time{Interlocked.Increment(ref clock)}", tick, Dan, "talk", Value: "off")), "Setup: time goes on.");
        return game;
    }

    // Ben wins against Ada, and Cleo watches. Then Ada gives way without a fight. Everybody learns from it, and only from what they've been part of.
    private static void TheyLearn(string directory)
    {
        string slot = Path.Combine(directory, "learn.sim");
        using (var game = Town(slot))
        {
            Require(game.SetStandoffRules(new(1)), "Setup: rules.");
            Require(game.RecordStandoff(new(Ben, Ada, "won") { Tick = 3, Watching = [Cleo] }), "Setup: a fight.");
            Require(Text(game.StandoffStatus(new(Ben))) == """{"actorId":"ben","tick":3,"nerve":66,"boldness":16,"with":[{"other":"ada","way":50,"times":1}]}""", Text(game.StandoffStatus(new(Ben))));
            Require(Text(game.StandoffStatus(new(Ada))) == """{"actorId":"ada","tick":3,"nerve":34,"boldness":-16,"with":[{"other":"ben","way":-50,"times":1}]}""", Text(game.StandoffStatus(new(Ada))));
            Require(Text(game.StandoffStatus(new(Cleo))) == """{"actorId":"cleo","tick":3,"nerve":50,"boldness":0,"with":[{"other":"ada","way":10,"times":0},{"other":"ben","way":-25,"times":0}]}""", Text(game.StandoffStatus(new(Cleo))));
            Require(game.StandoffStatus(new(Dan)) is { Nerve: 50, With.Length: 0 }, "Dan has seen nothing.");
            // Half of what's missing for a fight, and three tenths of that if somebody gives way.
            Require(game.RecordStandoff(new(Ben, Ada, "gaveWay") { Watching = [Cleo] }) && Way(game, Ben, Ada) is { Way: 57, Times: 2 } && Way(game, Ada, Ben) is { Way: -57 } && Boldness(game, Ben) == 20 && Boldness(game, Ada) == -20, $"Ada gives way: {Text(game.StandoffStatus(new(Ben)))}");
            Require(Way(game, Cleo, Ben)!.Way == -25, "Nobody learns anything from watching that.");
            // It can turn. Whoever wanted something and lost is the one who learns to be careful.
            Require(game.RecordStandoff(new(Ben, Ada, "lost")) && Way(game, Ben, Ada) is { Way: -21, Times: 3 } && Way(game, Ada, Ben) is { Way: 21, Times: 3 } && Boldness(game, Ben) == 4 && Boldness(game, Ada) == -4, $"Ada stands up: {Text(game.StandoffStatus(new(Ada)))}");
            for (int i = 0; i < 20; i++) game.RecordStandoff(new(Ben, Dan, "won"));
            Require(Boldness(game, Ben) == 40 && Boldness(game, Dan) == -40 && Way(game, Ben, Dan)!.Way == 99, $"Nobody gets further than that from their character: {Text(game.StandoffStatus(new(Ben)))}");
            // Other rules hold from now on. A lower limit takes nothing away, but nothing is added beyond it.
            Require(game.SetStandoffRules(new(2) { Learn = 100, Step = 20, Most = 30, Watch = 0 }) && game.RecordStandoff(new(Ben, Dan, "won") { Watching = [Cleo] }) && Boldness(game, Ben) == 40 && Way(game, Cleo, Dan) == null, "Nobody watches any more.");
            Require(game.RecordStandoff(new(Cleo, Ada, "won")) && Way(game, Cleo, Ada)!.Way == 100 && Boldness(game, Cleo) == 20 && game.RecordStandoff(new(Cleo, Ada, "won")) && Boldness(game, Cleo) == 30, $"The new steps: {Text(game.StandoffStatus(new(Cleo)))}");
            game.Save();
        }
        using var again = EngineSession.Connect(new(1, "town", Provides, ["identity", "social"]) { Judgment = "exact" }, slot);
        Require(Way(again, Ben, Ada) is { Way: -21, Times: 3 } && Boldness(again, Ben) == 40 && again.StandoffStatus(new(Ada)).Tick == 3, "Opened again, it's the same.");
    }

    // It fades, by the rules that held at each time. How often somebody looks or something else happens doesn't matter.
    private static void ItFades(string directory)
    {
        using var game = Town(Path.Combine(directory, "fade.sim"));
        Require(game.SetStandoffRules(new(1) { Fade = 10, FadeBoldness = 25 }) && game.RecordStandoff(new(Ben, Ada, "won") { Tick = 0 }), "Setup: a fight.");
        foreach (var (tick, way, bold) in new[] { (1, 49, 15), (100, 40, 12), (105, 39, 11), (300, 20, 4), (499, 0, 0), (900, 0, 0) })
        {
            At(game, tick);
            Require(Way(game, Ben, Ada)!.Way == way && Way(game, Ada, Ben)!.Way == -way && Boldness(game, Ben) == bold && Boldness(game, Ada) == -bold, $"Tick {tick}: {Text(game.StandoffStatus(new(Ben)))}");
        }
        Require(Way(game, Ben, Ada) is { Times: 1 }, "They still know that they had it out once.");
        using (var both = Town(Path.Combine(directory, "both.sim")))
            Require(both.SetStandoffRules(new(1) { Fade = 10 }) && both.RecordStandoff(new(Ben, Ada, "won") { Tick = 0 }) && Boldness(At(both, 100), Ben) == 6 && both.SetStandoffRules(new(2) { FadeBoldness = 10 }) && Boldness(At(both, 150), Ben) == 1 && Way(both, Ben, Ada)!.Way == 40, $"One pace for both, or only for their boldness: {Text(both.StandoffStatus(new(Ben)))}");
        // Against counting it off tick by tick, with other rules in between.
        var random = new Random(667);
        for (int world = 0; world < 30; world++)
        {
            using var one = Town(Path.Combine(directory, $"fade-{world}-1.sim")); using var often = Town(Path.Combine(directory, $"fade-{world}-2.sim"), "br2");
            double way = 0, bold = 0; long now = 0, fade = 1 + random.Next(300), fadeBold = 1 + random.Next(300);
            foreach (var g in new[] { one, often }) g.SetStandoffRules(new(1) { Fade = fade, FadeBoldness = fadeBold });
            for (int part = 0; part < 6; part++)
            {
                string outcome = new[] { "won", "lost", "gaveWay" }[random.Next(3)]; double to = outcome == "lost" ? -100 : 100, much = outcome == "gaveWay" ? 0.15 : 0.5, step = (outcome == "gaveWay" ? 4 : 16) * Math.Sign(to);
                foreach (var g in new[] { one, often }) g.RecordStandoff(new(Ben, Ada, outcome) { Tick = now });
                way += (to - way) * much; bold = Math.Clamp(bold + step, -40, 40);
                long wait = random.Next(2_000);
                way = Math.Sign(way) * Math.Max(0, Math.Abs(way) - (double)wait / fade); bold = Math.Sign(bold) * Math.Max(0, Math.Abs(bold) - (double)wait / fadeBold);
                for (int k = 1; k < 4; k++) if (random.Next(2) == 0 && wait > 4) { At(often, now + wait * k / 4); _ = Way(often, Ben, Ada); }
                now += wait; At(one, now); At(often, now);
                if (part == 3) { fade = 1 + random.Next(300); fadeBold = 1 + random.Next(300); foreach (var g in new[] { one, often }) g.SetStandoffRules(new(2) { Fade = fade, FadeBoldness = fadeBold }); }
                Require(Text(one.StandoffStatus(new(Ben))) == Text(often.StandoffStatus(new(Ben))) && Math.Abs(Way(one, Ben, Ada)!.Way - way) < 1.2 && Math.Abs(Boldness(one, Ben) - bold) < 1.2, $"World {world}, part {part}: {way:F2} and {bold:F2}, but {Text(one.StandoffStatus(new(Ben)))}");
            }
        }
    }

    // Parts of a point count as well, however often something happens, and what's over at neutral is gone.
    private static void ToTheTick(string directory)
    {
        // Rules that change again and again don't stop it from fading. In a thousand ticks it's one point, of both.
        using (var game = Town(Path.Combine(directory, "often.sim")))
        {
            Require(game.SetStandoffRules(new(1) { Fade = 1_000 }) && game.RecordStandoff(new(Ben, Ada, "won") { Tick = 0 }), "Setup: a fight.");
            for (int t = 1; t <= 99; t++) { At(game, t * 10 - 5); Require(game.SetStandoffRules(new(t + 1) { Fade = 1_000 }), "Setup: the same rules again."); }
            Require(Way(At(game, 1_009), Ben, Ada)!.Way == 49 && Boldness(game, Ben) == 15 && Way(At(game, 1_010), Ben, Ada)!.Way == 48 && Boldness(game, Ben) == 14, $"A point in a thousand ticks: {Text(game.StandoffStatus(new(Ben)))}");
        }
        // What wasn't enough by the old pace isn't many points by a faster one.
        using (var game = Town(Path.Combine(directory, "faster.sim")))
        {
            Require(game.SetStandoffRules(new(1) { Fade = 100_000 }) && game.RecordStandoff(new(Ben, Ada, "won") { Tick = 0 }) && game.SetStandoffRules(new(2) { Fade = 100_000 }), "Setup: a fight.");
            Require(game.SetStandoffRules(new(3) { Fade = 100_000 }) && Way(At(game, 999), Ben, Ada)!.Way == 50 && game.SetStandoffRules(new(4) { Fade = 1 }) && Way(At(game, 1_000), Ben, Ada)!.Way == 49, $"One point in one tick: {Text(game.StandoffStatus(new(Ben)))}");
        }
        // Both are back at neutral with something left over. The save opens, and from then on it takes the whole time again.
        string slot = Path.Combine(directory, "neutral.sim");
        using (var game = Town(slot))
        {
            Require(game.SetStandoffRules(new(1) { Learn = 100, Fade = 1_000 }) && game.RecordStandoff(new(Ben, Ada, "won") { Tick = 0 }) && Way(At(game, 5), Ben, Ada)!.Way == 100 && game.SetStandoffRules(new(2) { Learn = 50, Fade = 1_000 }), "Setup: Ada always gives way.");
            Require(game.RecordStandoff(new(Ben, Ada, "lost")) && Way(game, Ben, Ada)!.Way == 0 && Boldness(game, Ben) == 0, $"Neutral: {Text(game.StandoffStatus(new(Ben)))}");
            game.Save();
        }
        using (var again = EngineSession.Connect(new(1, "town", Provides, ["identity", "social"]) { Judgment = "exact" }, slot)) Require(Way(again, Ben, Ada) is { Way: 0, Times: 2 }, "It opens.");
        // By far the latest tick that another module takes.
        using var late = Town(Path.Combine(directory, "far.sim"), null, "economy", "commerce");
        Require(late.SetStandoffRules(new(1) { Fade = 1_000_000_000 }) && late.RecordStandoff(new(Ben, Ada, "won")) && late.Trade(new("s1", "stock", Ada, 1L << 62, Site: "camp", Good: "corn", Units: 5)), "Setup: a trade at the end of time.");
        Require(Way(late, Ben, Ada)!.Way == 0 && Boldness(late, Ben) == 0, $"By then nothing is left: {Text(late.StandoffStatus(new(Ben)))}");
    }

    // Many ask at the same time. Everybody decides for themselves, and again each time they've had it out.
    private static void EachForThemselves(string directory)
    {
        string slot = Path.Combine(directory, "many.sim");
        using var game = Town(slot);
        string[] many = [.. Enumerable.Range(0, 200).Select(i => $"p{i:000}")];
        foreach (string who in many) game.BindActor(new(who, who, "person"));
        // Hardly anybody learns anything, so the chances stay as they are: one half that the other one gives way.
        Require(game.SetStandoffRules(new(1) { Learn = 1, Step = 0, Watch = 0 }) && Bytes(At(game, 7)) != "", "Setup: rules.");
        StandoffForecast Ask(string who, string other) => game.WeighStandoff(new(who, [new(other, 5)]));
        int Yes(IEnumerable<StandoffForecast> all) => all.Count(f => f.GivesWay);
        int others = Yes(many.Skip(1).Select(o => Ask(many[0], o))), askers = Yes(many.Skip(1).Select(w => Ask(w, many[0]))), insist = many.Skip(1).Count(w => Ask(w, many[0]).Insists);
        var whom = many.Skip(3).Select(w => game.WeighStandoff(new(w, [new(many[0]), new(many[1]), new(many[2])])).Other).CountBy(o => o).ToDictionary();
        Require(others is > 70 and < 130 && askers is > 70 and < 130 && insist is > 8 and < 40 && whom.Count == 3 && whom.Values.All(n => n is > 40 and < 95), $"Of 199: {others} give way to the first one, the first one to {askers}, {insist} insist. {Text(whom)}");
        int changed = 0;
        for (int i = 0; i < 100; i++)
        {
            var before = Ask(many[i], many[i + 100]);
            Require(game.RecordStandoff(new(many[i], many[i + 100], "gaveWay")), "Setup: once more.");
            if (Ask(many[i], many[i + 100]).GivesWay != before.GivesWay) changed++;
        }
        Require(changed is > 30 and < 70, $"{changed} of 100 decide differently the next time.");
        // Somebody new comes. Whoever has kept playing gets the same answers as whoever has opened the save again.
        game.BindActor(new("aaa", "aaa", "person")); game.Save();
        string All(EngineSession g) => string.Join(" ", many.Skip(1).Select(o => Text(g.WeighStandoff(new(many[0], [new(o, 5), new("aaa")])))));
        string kept = All(game); game.Dispose();
        using var again = EngineSession.Connect(new(1, "town", Provides, ["identity", "social"]) { Judgment = "exact" }, slot);
        Require(All(again) == kept, "Opened again, they decide differently.");
    }

    // What somebody would do follows from two numbers. Asking changes nothing.
    private static void WhatTheyWouldDo(string directory)
    {
        using var game = Town(Path.Combine(directory, "weigh.sim"));
        Require(Refused(() => game.WeighStandoff(new(Ben, [new(Ada)]))) == "There are no rules for standoffs yet.", "Without rules.");
        Require(game.SetStandoffRules(new(1)), "Setup: rules.");
        At(game, 5);
        string before = Bytes(game);
        var fresh = game.WeighStandoff(new(Ben, [new(Ada)]));
        Require(fresh is { ActorId: Ben, Tick: 5, Other: Ada, InsistChance: 11, GiveWayChance: 40 } && fresh == game.WeighStandoff(new(Ben, [new(Ada)])) && Bytes(game) == before, $"Two who don't know each other: {fresh}");
        foreach (var (edge, gives) in new[] { (100, 100), (30, 89), (5, 50), (-20, 11), (-100, 0) }) Require(game.WeighStandoff(new(Ben, [new(Ada, edge)])).GiveWayChance == gives, $"With an edge of {edge}: {game.WeighStandoff(new(Ben, [new(Ada, edge)]))}");
        // What they'd do comes out as often as the chance says, and the order in which the game names people doesn't matter.
        int insisted = 0, gave = 0, askedAda = 0; const int Times = 2_000;
        for (int i = 0; i < Times; i++)
        {
            At(game, 6 + i);
            var one = game.WeighStandoff(new(Ben, [new(Ada, 10)]));
            insisted += one.Insists ? 1 : 0; gave += one.GivesWay ? 1 : 0;
            var some = game.WeighStandoff(new(Ben, [new(Dan), new(Ada), new(Cleo)]));
            Require(some == game.WeighStandoff(new(Ben, [new(Cleo), new(Dan), new(Ada)])), "In another order.");
            askedAda += some.Other == Ada ? 1 : 0;
        }
        Require(insisted is > 170 and < 290 && gave is > 1_100 and < 1_300 && askedAda is > 570 and < 770, $"Of {Times}: insisted {insisted}, gave way {gave}, went to Ada {askedAda}.");
        // It goes well with Ada and badly with Dan. So they go to Ada, and insist.
        for (int i = 0; i < 6; i++) { game.RecordStandoff(new(Ben, Ada, "gaveWay")); game.RecordStandoff(new(Dan, Ben, "gaveWay")); }
        askedAda = 0; int askedDan = 0;
        for (int i = 0; i < 500; i++) { At(game, 3_000 + i); string whom = game.WeighStandoff(new(Ben, [new(Dan), new(Ada), new(Cleo)])).Other; if (whom == Ada) askedAda++; if (whom == Dan) askedDan++; }
        Require(askedAda > 330 && askedDan < 25, $"Of 500: Ada {askedAda}, Dan {askedDan}.");
        // They can choose between two to whom they always give way.
        using (var weak = Town(Path.Combine(directory, "weak.sim")))
        {
            Require(weak.SetStandoffRules(new(1) { Learn = 100 }) && weak.RecordStandoff(new(Ben, Ada, "lost")) && weak.RecordStandoff(new(Ben, Dan, "lost")), "Setup: Ben gives way to both.");
            Require(weak.WeighStandoff(new(Ben, [new(Ada), new(Dan)])) is { Insists: false }, "He'd rather not.");
        }
        Require(game.WeighStandoff(new(Ben, [new(Ada)])) is { InsistChance: 50, GiveWayChance: 99 } && game.WeighStandoff(new(Ben, [new(Dan)])) is { InsistChance: 1 }, $"{game.WeighStandoff(new(Ben, [new(Ada)]))} {game.WeighStandoff(new(Ben, [new(Dan)]))}");
    }

    /// <summary>A camp where people have a character, and two places next to it.</summary>
    private static EngineSession Camp(string slot, out HostManifest manifest, int people, string? nerve = "bold", string? encoding = null, StandoffRules? rules = null)
    {
        manifest = new(1, "camp", Provides, ["identity", "social", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding };
        var game = EngineSession.Connect(manifest, slot);
        game.DefineNeed(new("calm", 100, 0));
        game.SetupAutonomy(new([new("camp", [], [])]));
        for (int i = 0; i < people; i++) { string who = $"p{i:00}"; game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "calm", 100)); game.EnrollActor(new(who, "camp")); }
        Require(game.SetStandoffRules(rules ?? new(1) { Nerve = nerve, Fade = 144 }), "Setup: rules.");
        return game;
    }

    // A bold one insists and stands up more often. That's the character the game has given them, and what happens to them comes on top.
    private static void Characters(string directory)
    {
        using var game = Camp(Path.Combine(directory, "character.sim"), out _, 3);
        Require(game.SetCharacter(new("p00", 1) { Leanings = new() { ["bold"] = 80 } }) && game.SetCharacter(new("p01", 1) { Leanings = new() { ["bold"] = -60, ["lively"] = 90 } }), "Setup: characters.");
        Require(game.StandoffStatus(new("p00")).Nerve == 90 && game.StandoffStatus(new("p01")).Nerve == 20 && game.StandoffStatus(new("p02")).Nerve == 50, "Their nerve.");
        Require(game.WeighStandoff(new("p00", [new("p01")])) is { InsistChance: 77, GiveWayChance: 89 } && game.WeighStandoff(new("p01", [new("p00")])) is { InsistChance: 1, GiveWayChance: 2 }, $"{game.WeighStandoff(new("p00", [new("p01")]))} {game.WeighStandoff(new("p01", [new("p00")]))}");
        Require(game.RecordStandoff(new("p01", "p00", "won")) && game.StandoffStatus(new("p01")) is { Nerve: 36, Boldness: 16 }, "And what happens comes on top.");
        Require(Refused(() => game.RecordStandoff(new("p01", "p00", "won") { Tick = 1 })) == "Use the shared behavior tick.", "At another time than now.");
    }

    /// <summary>The trial of the issue: twelve who are exactly alike, three chances to meet in an hour. The engine says whom they go to, whether they insist and who gives way. The game only says who wins a fight, and that's a coin.</summary>
    private static (List<HashSet<string>> OnTop, int Fights) Week(string slot, int seed, bool alike, StandoffRules rules, int days = 7, int newcomers = 0)
    {
        // Whoever is on the map can't just leave. So with newcomers there's none.
        using var game = newcomers == 0 ? Camp(slot, out _, 12, rules: rules) : Town(slot);
        var random = new Random(seed); var names = Enumerable.Range(0, 12).Select(i => $"p{i:00}").ToArray();
        if (newcomers > 0) { Require(game.SetStandoffRules(rules), "Setup: rules."); foreach (string who in names) game.BindActor(new(who, who, "person")); }
        var strength = names.ToDictionary(n => n, _ => alike ? 5 : 3 + random.Next(5));
        if (!alike && newcomers == 0) foreach (string who in names) Require(game.SetCharacter(new(who, 1) { Leanings = new() { ["bold"] = Enumerable.Range(0, 6).Sum(_ => random.Next(-15, 15)) } }), "Setup: a character.");
        var tries = names.ToDictionary(n => n, _ => new List<(int Hour, bool Won, string Other)>());
        var onTop = new List<HashSet<string>>(); int fights = 0, next = 12; long batch = 0;
        for (int hour = 0; hour < days * 24; hour++)
        {
            if (random.Next(24) < newcomers)
            {
                int i = random.Next(names.Length); string fresh = $"p{next++:00}";
                Require(game.RecordSocial(new($"gone{fresh}", hour * 60, names[i], "exit")), "Setup: somebody leaves.");
                game.BindActor(new(fresh, fresh, "person")); names[i] = fresh; strength[fresh] = alike ? 5 : 3 + random.Next(5); tries[fresh] = [];
                Require(game.StandoffStatus(new(fresh)) is { Boldness: 0, With.Length: 0 }, "A newcomer has no history here.");
            }
            for (int meet = 0; meet < 3; meet++)
            {
                if (newcomers == 0) game.AdvanceAutonomy(new(hour * 60 + meet * 20, 512, ++batch)); else At(game, hour * 60 + meet * 20);
                foreach (string me in names)
                {
                    if (random.Next(10) > 6) continue;
                    var f = game.WeighStandoff(new(me, [.. names.Where(o => o != me).Select(o => new Opponent(o, (strength[me] - strength[o]) * 10))]));
                    if (!f.Insists) continue;
                    int mine = strength[me] * strength[me] * strength[me], theirs = strength[f.Other] * strength[f.Other] * strength[f.Other];
                    bool won = f.GivesWay || random.Next(mine + theirs) < mine;
                    fights += f.GivesWay ? 0 : 1;
                    tries[me].Add((hour, won, f.Other));
                    game.RecordStandoff(new(me, f.Other, f.GivesWay ? "gaveWay" : won ? "won" : "lost") { Watching = [.. names.Where(o => o != me && o != f.Other).OrderBy(_ => random.Next()).Take(3)] });
                }
            }
            // On top is whoever had their way with at least seven others within two days, again and again, and hardly ever failed. Only this trial says so.
            if (hour % 24 == 20) onTop.Add([.. names.Where(n => tries[n].Where(t => hour - t.Hour < 48).ToArray() is { Length: >= 8 } own && own.Count(t => !t.Won) * 8 <= own.Length && own.Where(t => t.Won).Select(t => t.Other).Distinct().Count() >= 7)]);
        }
        return (onTop, fights);
    }

    // An order comes about by itself, also among twelve who are exactly alike. It holds, and there are fewer fights.
    private static void AnOrderComesAbout(string directory)
    {
        const int Places = 40;
        (int Still, int Days, int First, int Fights) Try(string name, bool alike, StandoffRules rules)
        {
            var weeks = new (List<HashSet<string>> OnTop, int Fights)[Places];
            Parallel.For(0, Places, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => weeks[i] = Week(Path.Combine(directory, $"week-{name}-{i}.sim"), i, alike, rules));
            var pairs = weeks.SelectMany(w => w.OnTop.Zip(w.OnTop.Skip(1))).Where(p => p.First.Count > 0).ToArray();
            return (pairs.Count(p => p.First.Overlaps(p.Second)) * 100 / Math.Max(1, pairs.Length), weeks.Sum(w => w.OnTop.Count(d => d.Count > 0)), weeks.Count(w => w.OnTop[0].Count > 0), weeks.Sum(w => w.Fights) / Places);
        }
        // They hardly learn anything, and forget it at once.
        StandoffRules on = new(1) { Nerve = "bold", Fade = 144 }, off = new(1) { Nerve = "bold", Learn = 1, Step = 0, Watch = 0, Fade = 1 };
        var alike = Try("alike", true, on); var alikeOff = Try("alike-off", true, off); var others = Try("others", false, on); var othersOff = Try("others-off", false, off);
        Require(alike.Still >= 90 && alike.Days >= Places * 7 * 9 / 10 && alikeOff.Still < 40, $"Twelve alike: {alike}, and without learning {alikeOff}.");
        Require(others.First * 2 >= Places && others.Fights * 3 <= othersOff.Fights, $"Twelve different ones: {others}, and without learning {othersOff}.");
    }

    // People come and go. Whoever comes doesn't know who gives way to whom, and nobody knows them. The order holds, and now and then one of them gets on top.
    private static void Newcomers(string directory)
    {
        const int Places = 24, Days = 14;
        var weeks = new List<HashSet<string>>[Places];
        Parallel.For(0, Places, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => weeks[i] = Week(Path.Combine(directory, $"new-{i}.sim"), i, false, new(1) { Fade = 144 }, Days, 3).OnTop);
        var pairs = weeks.SelectMany(w => w.Zip(w.Skip(1))).Where(p => p.First.Count > 0).ToArray();
        int still = pairs.Count(p => p.First.Overlaps(p.Second)) * 100 / pairs.Length, fresh = weeks.Count(w => w.Any(d => d.Any(n => int.Parse(n[1..]) >= 12)));
        Require(weeks.Sum(w => w.Count(d => d.Count > 0)) >= Places * Days * 9 / 10 && still >= 90 && fresh >= Places / 2, $"Somebody on top on {weeks.Sum(w => w.Count(d => d.Count > 0))} of {Places * Days} days, and {still} % still there on the next one. A newcomer on top in {fresh} of {Places} places.");
    }

    /// <summary>Two fires, one step from Ada's home. Ben sits at one of them, and Cleo at the other one. Only Ada goes around. She has something to do at both first, so she knows them.</summary>
    private static EngineSession Fires(string slot, string ben, bool first, int? weight, int visits, int gather, int wash, string? encoding = null, bool rules = true, params string[] more)
    {
        var game = EngineSession.Connect(new(1, "camp", Provides, ["identity", "social", "behavior", .. more]) { Judgment = "exact", CheckpointEncoding = encoding }, slot);
        game.DefineNeed(new("calm", 100, 0)); game.DefineResource(new("water", 1_000_000));
        game.DefineAction(new("wash", 1, "water", 1, 2, [new("calm", 1)]) { Discretionary = true }); game.DefineAction(new("fetch", 1, "water", 1, 3, [new("calm", 1)]));
        foreach (string fire in new[] { "east", "west" }) game.SupplyTarget(new($"well-{fire}", "water", 900_000, 1));
        game.SetupAutonomy(new([new("home", ["east", "west"], []), .. new[] { "east", "west" }.Select(f => new Site(f, ["home"], [$"well-{f}"]) { Tags = ["fire"] })]));
        foreach (var (who, home) in new[] { (Ada, "home"), (Ben, ben), (Cleo, ben == "east" ? "west" : "east") })
        {
            game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "calm", 90));
            game.EnrollActor(new(who, home) { Discretionary = new(who == Ada, Cooldown: 4, DwellTicks: 4, SocialWeight: visits, GatheringWeight: gather, SelfMaintenanceWeight: wash, AllowExplore: true, GatheringTags: ["fire"]) { StandoffWeight = weight } });
        }
        Require(!rules || game.SetStandoffRules(new(1)), "Setup: rules.");
        foreach (string who in new[] { Ben, Cleo }) Require(game.RecordSocial(new($"know-{who}", 0, Ada, "bond", who) { Trust = 70 }), "Setup: she knows them.");
        Require(game.SetCommitment(new(Ada, "first", "camp", 1, "fetch", 1, 20, 90, ben == "east" == first ? "well-east" : "well-west")) && game.SetCommitment(new(Ada, "second", "camp", 1, "fetch", 26, 46, 90, ben == "east" == first ? "well-west" : "well-east")), "Setup: something to do at both.");
        return game;
    }

    /// <summary>How many ticks Ada is at each fire.</summary>
    private static (int East, int West) Lives(EngineSession game, long until)
    {
        int east = 0, west = 0;
        for (var view = game.ReadAutonomy(new()); view.Tick < until; view = game.ReadAutonomy(new()))
        {
            game.AdvanceAutonomy(new(view.Tick + 1, 512, view.Batch + 1));
            var ada = game.ReadAutonomy(new(Ada)).Actor!;
            if (ada.Step is { ActionId: null }) continue;
            east += ada.Place == "east" ? 1 : 0; west += ada.Place == "west" ? 1 : 0;
        }
        return (east, west);
    }

    // In their free time people would rather go to somebody who gives way to them, and keep away from places where somebody is to whom they give way.
    private static void WhereTheyGo(string directory)
    {
        foreach (var (name, visits, gather, wash) in new[] { ("visit", 100, 0, 0), ("gather", 0, 100, 0), ("wash", 0, 0, 100) })
            foreach (bool first in new[] { true, false }) foreach (string ben in new[] { "east", "west" }) foreach (var (weight, outcome) in new (int?, string)[] { (null, "won"), (0, "lost"), (100, "won"), (100, "lost") })
            {
                using var game = Fires(Path.Combine(directory, $"{name}-{ben}-{first}-{weight}-{outcome}.sim"), ben, first, weight, visits, gather, wash);
                // They have it out while she's at Ben's fire.
                for (long t = 1; t < 46 && !(game.ReadAutonomy(new(Ada)).Actor is { Step: not { ActionId: null } } ada && ada.Place == ben); t++) Lives(game, t);
                for (int i = 0; i < 5; i++) game.RecordStandoff(new(Ada, Ben, outcome));
                Lives(game, 46);
                // By habit she goes where she was first.
                bool toBen = weight is not > 0 ? first : outcome == "won" && (first || name == "visit");
                var (east, west) = Lives(game, 246);
                Require(ben == "east" == toBen ? east > 50 && west == 0 : west > 50 && east == 0, $"{name}, Ben in the {ben}, first there {first}, weight {weight}, {outcome}: east {east}, west {west}.");
            }
    }

    // The one they visit counts once. With a weight of 10 it's a tenth of the way, on top of what the visit is worth without it.
    private static void HowMuchItCounts(string directory)
    {
        long[] scores = [.. new int?[] { null, 5, 10 }.Select(weight =>
        {
            using var game = Fires(Path.Combine(directory, $"score-{weight}.sim"), "east", true, weight, 100, 0, 0);
            for (long t = 1; t < 40 && !(game.ReadAutonomy(new(Ada)).Actor is { Place: "east", Step: not { ActionId: null } }); t++) Lives(game, t);
            for (int i = 0; i < 5; i++) game.RecordStandoff(new(Ada, Ben, "lost"));
            for (long t = 41; t < 120; t++)
            {
                Lives(game, t);
                if (game.DiscretionaryStatus(new(Ada)).Actors.Single().Active is { PeerActorId: Ben } visit && visit.StartedTick >= 40) return visit.Score;
            }
            return -1;
        })];
        Require(scores[0] - scores[1] == 4 && scores[0] - scores[2] == 9, $"What the visit is worth: {string.Join(" ", scores)}");
    }

    // They look around where they are, too. Ada has just had it out with Ben, who sits at the same fire, and she doesn't know any other one. How much that counts, and only as long as Ben is there.
    private static void RightHere(string directory)
    {
        var went = new List<string>();
        foreach (var (weight, lost, leaves) in new (int?, int, bool)[] { (null, 5, false), (1_000, 5, false), (1_000, 5, true), (10, 1, false) })
        {
            using var game = Fires(Path.Combine(directory, $"here-{weight}-{leaves}-{lost}.sim"), "east", true, weight, 0, 50, 0, more: ["economy", "network"]);
            // She works at Ben's fire, and has free time as soon as she's done.
            var policy = game.DiscretionaryStatus(new(Ada)).Actors.Single();
            Require(game.SetDiscretionaryPolicy(new(Ada, policy.Revision + 1, policy.Policy with { Cooldown = 0 })), "Setup: no break.");
            for (long t = 1; t < 60 && !(game.ReadAutonomy(new(Ada)).Actor is { Place: "east", Step.ActionId: not null }); t++) Lives(game, t);
            for (int i = 0; i < lost; i++) Require(game.RecordStandoff(new(Ada, Ben, "lost")), "Setup: Ada loses.");
            long now = game.ReadAutonomy(new()).Tick;
            if (leaves)
            {
                foreach (string place in new[] { "east", "far" }) Require(game.DefineSettlement(new($"def-{place}", now, place)), "Setup: a town.");
                Require(game.DefineRoute(new("def-road", now, "road", "east", "far", 200, 4)) && game.DispatchCaravan(new("leave", now, "caravan", "road", "east", "far", Ben)), "Setup: Ben leaves.");
            }
            for (long t = now + 1; t < now + 5 && !(game.DiscretionaryStatus(new(Ada)).Actors.Single().Active is { StartedTick: var began } && began >= now); t++) Lives(game, t);
            var goes = game.DiscretionaryStatus(new(Ada)).Actors.Single().Active;
            went.Add($"{goes?.TargetSiteId} {goes?.Score}");
        }
        Require(went is ["east 65", " ", "east 50", "east 60"], string.Join(", ", went));
    }

    /// <summary>One fire close to where they live, and another one further away. Five go to a fire in their free time. Ben sits at the one close by.</summary>
    private static EngineSession Hearth(string slot, int? weight, string? encoding = null, bool fresh = true, string boss = Ben, int crowd = 0)
    {
        var game = EngineSession.Connect(new(1, "camp", Provides, ["identity", "social", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding }, slot);
        if (!fresh) return game;
        game.DefineNeed(new("calm", 100, 0)); game.DefineResource(new("wall", 1_000_000)); game.DefineAction(new("guard", 1, "wall", 1, 9_000, [new("calm", 1)])); game.SupplyTarget(new("gate", "wall", 900_000, 1));
        game.DefineResource(new("wood", 1_000_000)); game.DefineAction(new("fetch", 1, "wood", 1, 3, [new("calm", 1)])); game.SupplyTarget(new("logs", "wood", 900_000, 1));
        game.DefineNeed(new("sleep", 1_500, 1)); game.DefineResource(new("bed", 1_000_000)); game.DefineAction(new("sleep", 1, "bed", 1, 400, [new("sleep", 1_400)])); game.SupplyTarget(new("beds", "bed", 900_000, 1));
        game.SetupAutonomy(new([new("home", ["hearth", "path"], ["beds"]), new("hearth", ["home"], []) { Tags = ["fire"] }, new("path", ["home", "wood"], []), new("wood", ["path", "far"], []), new("far", ["wood", "gate"], ["logs"]) { Tags = ["fire"] }, new("gate", ["far"], ["gate"])], Execution: "mixed", Retention: 3 * 1_440));
        // The crowd only sleeps in the same house.
        for (int i = 0; i < crowd; i++) { game.BindActor(new($"n{i:00}", $"n{i:00}", "person")); game.AddNeed(new($"n{i:00}", "calm", 90)); game.EnrollActor(new($"n{i:00}", "home", 25)); }
        foreach (string who in new[] { boss, "p1", "p2", "p3", "p4", "p5" })
        {
            game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "calm", 90));
            game.EnrollActor(new(who, who == boss ? "hearth" : "home", 25) { Discretionary = new(who != boss, Cooldown: 30, DwellTicks: 30, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, AllowExplore: true, GatheringTags: ["fire"]) { StandoffWeight = weight } });
            if (who != boss) game.AddNeed(new(who, "sleep", 1_400));
            // They have something to do at the other one once, so they know it.
            if (who != boss) Require(game.SetCommitment(new(who, "wood", "camp", 1, "fetch", 1_000, 1_300, 90, "logs")), "Setup: something to do there.");
        }
        Require(game.SetStandoffRules(new(1) { Fade = 144 }), "Setup: rules.");
        return game;
    }

    /// <summary>How long they're at each fire until then, all five together.</summary>
    private static (int Hearth, int Far) Fire(EngineSession game, long until, bool scared = false, string boss = Ben)
    {
        int hearth = 0, far = 0; string session = game.ReadExecution(new()).SessionId;
        for (var view = game.ReadAutonomy(new()); view.Tick < until; view = game.ReadAutonomy(new()))
        {
            game.AdvanceAutonomy(new(view.Tick + 10, 512, view.Batch + 1) { SessionId = session });
            for (int i = 1; i <= 5; i++)
            {
                var one = game.ReadAutonomy(new($"p{i}")).Actor!;
                if (one.Step is { ActionId: null }) continue;
                hearth += one.Place == "hearth" ? 1 : 0; far += one.Place == "far" ? 1 : 0;
                if (scared && one.Place == "hearth" && view.Tick % 100 == 0) game.RecordStandoff(new(boss, $"p{i}", "won"));
            }
        }
        return (hearth, far);
    }

    // Ben always has his way at the fire, so the others go to the one further away. When he isn't there any more, they come back.
    private static void WhenTheyLeave(string directory)
    {
        const int Day = 1_440;
        foreach (string how in new[] { "elsewhere", "stays", "off" })
        {
            using var game = Hearth(Path.Combine(directory, $"leave-{how}.sim"), how == "off" ? null : 200);
            var calm = Fire(game, 2 * Day); Fire(game, 3 * Day, scared: true); var wary = Fire(game, 4 * Day);
            if (how == "elsewhere") Require(game.SetCommitment(new(Ben, "guard", "camp", 1, "guard", 4 * Day, 12 * Day, 90, "gate")), "Setup: Ben goes to the gate.");
            var after = Enumerable.Range(5, 4).Select(d => Fire(game, d * Day)).ToArray();
            string all = $"{how}: {calm}, then {wary}, and after that {string.Join(" ", after)}";
            Require(calm is { Hearth: > 300, Far: 0 } && (how == "off" ? wary is { Hearth: > 200, Far: 0 } : wary is { Hearth: 0, Far: > 200 }), all);
            // They don't know at once that he isn't there any more. By the third day they're back.
            Require(how switch { "stays" => after.All(d => d is { Hearth: 0, Far: > 200 }), "off" => after.All(d => d is { Hearth: > 200, Far: 0 }), _ => after[0].Hearth < after[0].Far && after[2..].All(d => d is { Hearth: > 200, Far: 0 }) }, all);
        }
    }

    // However many others there are around, and whatever anybody is called, they don't forget where they've last seen the one who always has his way.
    private static void InACrowd(string directory)
    {
        const int Day = 1_440;
        foreach (var (boss, crowd) in new[] { ("ben", 0), ("ben", 16), ("ben", 30), ("a", 30), ("zed", 30) })
        {
            using var game = Hearth(Path.Combine(directory, $"crowd-{boss}-{crowd}.sim"), 200, boss: boss, crowd: crowd);
            Fire(game, 2 * Day, boss: boss); Fire(game, 3 * Day, scared: true, boss); var wary = Fire(game, 5 * Day, boss: boss);
            Require(wary is { Hearth: 0, Far: > 400 }, $"{boss}, {crowd} others in the house: {wary}");
        }
        // More than 16 are where they are now, and each of them has his way there. They remember all of them, and nobody else is crowded out.
        string before; string slot = Path.Combine(directory, "crowd-many.sim");
        using (var many = Hearth(slot, 200, crowd: 40))
        {
            many.AdvanceAutonomy(new(5, 512, 1) { SessionId = many.ReadExecution(new()).SessionId });
            string[] strong = [.. Enumerable.Range(0, 20).Select(i => $"n{i:00}")];
            // P2 only watches. P3 has their own way with all of them.
            foreach (string who in strong) { many.RecordStandoff(new(who, "p1", "won") { Watching = ["p2"] }); many.RecordStandoff(new("p3", who, "won")); }
            foreach (string one in new[] { "p1", "p2", "p3" })
            {
                var seen = many.DiscretionaryStatus(new(one)).Actors.Single().SeenPeers;
                Require(seen.Length >= 36 && strong.All(who => seen.Any(p => p.ActorId == who && p.SiteId == "home" && p.Tick == 5)), $"{one}: {Text(seen)}");
            }
            // P4 doesn't choose their places by it, so for them it's 16 as ever.
            var p4 = many.DiscretionaryStatus(new("p4")).Actors.Single();
            Require(many.SetDiscretionaryPolicy(new("p4", p4.Revision + 1, p4.Policy with { StandoffWeight = null })), "Setup: P4 doesn't mind.");
            foreach (string who in strong) many.RecordStandoff(new(who, "p4", "won"));
            many.AdvanceAutonomy(new(40, 512, 2) { SessionId = many.ReadExecution(new()).SessionId });
            var known = many.DiscretionaryStatus(new("p4")).Actors.Single().SeenPeers;
            Require(known.Length == 16, $"p4: {Text(known)}");
            before = Text(many.DiscretionaryStatus(new("p1"))); many.Save();
        }
        using var opened = Hearth(slot, 200, fresh: false);
        Require(Text(opened.DiscretionaryStatus(new("p1"))) == before, "The same after opening.");
    }

    // Ben has his way with Ada on the square, and she goes home. She remembers that for as long as she remembers anything, or until it has faded and there are enough others around.
    private static void HowLongTheyRemember(string directory)
    {
        const int Retention = 60;
        foreach (int? fade in new int?[] { null, 1 })
        {
            using var game = EngineSession.Connect(new(1, "camp", Provides, ["identity", "social", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"long-{fade}.sim"));
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 1_000_000)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); game.SupplyTarget(new("ball", "toy", 900_000, 1));
            game.SetupAutonomy(new([new("home", ["square"], []), new("square", ["home"], ["ball"])], Retention: Retention));
            string[] crowd = [.. Enumerable.Range(0, 20).Select(i => $"n{i:00}")];
            foreach (string who in (string[])[Ada, Ben, .. crowd])
            {
                game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "fun", 100));
                game.EnrollActor(new(who, who == Ben ? "square" : "home") { Discretionary = who == Ada ? new(true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0) { StandoffWeight = 100 } : null });
            }
            Require(game.SetStandoffRules(new(1) { Fade = fade }) && game.SetCommitment(new(Ada, "game", "guild", 1, "play", 5, 9, 50, "ball")), "Setup: a game on the square.");
            long batch = 0; void To(long t) { while (!game.AdvanceAutonomy(new(t, 512, ++batch)).CaughtUp) { } }
            To(1); while (game.ReadAutonomy(new(Ada)).Actor!.Place != "square") To(game.ReadAutonomy(new()).Tick + 1);
            Require(game.RecordStandoff(new(Ben, Ada, "won")), "Setup: Ben has his way.");
            while (game.ReadAutonomy(new(Ada)).Actor!.Place != "home") To(game.ReadAutonomy(new()).Tick + 1);
            long met = game.DiscretionaryStatus(new(Ada)).Actors.Single().SeenPeers.Single(p => p.ActorId == Ben).Tick;
            // Whenever she has it out with somebody at home, she looks around there.
            bool Knows(long at) { To(at); Require(game.ReadAutonomy(new(Ada)).Actor!.Place == "home" && game.RecordStandoff(new(Ada, "n19", "gaveWay")), "Setup: she looks around."); return game.DiscretionaryStatus(new(Ada)).Actors.Single().SeenPeers.Any(p => p.ActorId == Ben && p.SiteId == "square" && p.Tick == met); }
            // Half of it is left after one time, and with this rule a point of that goes every tick.
            Require(Knows(met + 10) && Knows(met + Retention - 1) == (fade == null) && !Knows(met + Retention), $"Fade {fade}: {Text(game.DiscretionaryStatus(new(Ada)))} {Text(game.StandoffStatus(new(Ada)))}");
        }
    }

    // Whoever dies is forgotten, also if the module is off just then. And nobody can leave for good while it's off and somebody still remembers them.
    private static void WhoeverDies(string directory)
    {
        // It's on all the time, off for a while, or the world is saved and opened while it's off.
        string? expected = null;
        void Forgotten(EngineSession game, string way)
        {
            string now = Text(game.StandoffStatus(new("p2"))) + Text(game.StandoffStatus(new("p3")));
            Require(game.StandoffStatus(new("p1")) is { Boldness: 0, With.Length: 0 }, $"{way}: P1 themselves, {Text(game.StandoffStatus(new("p1")))}");
            Require(game.StandoffStatus(new("p2")).With.Length == 0 && game.StandoffStatus(new("p3")).With.Single().Other == "p2" && now == (expected ??= now), $"{way}: {now}");
        }
        foreach (string way in new[] { "on", "off", "saved" })
        {
            bool off = way != "on"; string slot = Path.Combine(directory, $"dies-{way}.sim");
            HostManifest all = new(1, "camp", Provides, ["identity", "social", "behavior"]) { Judgment = "exact" }, less = all with { Enable = ["identity", "behavior"] };
            using (var game = Hearth(slot, 200))
            {
                game.AdvanceAutonomy(new(5, 512, 1) { SessionId = game.ReadExecution(new()).SessionId });
                Require(game.RecordStandoff(new("p1", "p2", "won") { Watching = ["p3"] }) && game.RecordStandoff(new("p3", "p1", "lost")), "Setup: they have it out.");
                Require(game.StandoffStatus(new("p2")).With.Any(w => w.Other == "p1") && game.StandoffStatus(new("p3")).With.Length == 2, "Setup: they remember.");
                if (off)
                {
                    game.Configure(less);
                    var p4 = game.ReadExecution(new("p4"));
                    Require(game.SetExecutor(new(p4.SessionId, "p4", "host", 1, p4.Batch, p4.Turns!.Value)), "Setup: the game moves P4.");
                    string before = Text(game.ReadAutonomy(new("p4")));
                    Require(Refused(() => game.RetireActor(new("camp", "gone", "p4", 1, 1, p4.Tick, "left", p4.SessionId))).Contains("Restore social context", StringComparison.Ordinal) && before == Text(game.ReadAutonomy(new("p4"))), "Not while it's off.");
                }
                Require(game.RecordLifecycle(new("born", 0, "p1", "seed", Stage: "adult")) && game.RecordLifecycle(new("death", 5, "p1", "death")), "Setup: P1 dies.");
                if (way == "off") game.Configure(all);
                if (way != "saved") Forgotten(game, way);
                game.Save();
            }
            using var opened = EngineSession.Connect(all, slot);
            Forgotten(opened, way + ", opened");
        }
    }

    // The same comes of it for every step size and budget, and if it's saved and opened in between.
    private static void AnyStep(string directory)
    {
        string? expected = null;
        foreach (var (step, budget, encoding, reopen) in new (int, int, string?, bool)[] { (60, 512, null, false), (1, 512, null, false), (7, 1, "br2", false), (20, 3, "br1", true) })
        {
            string slot = Path.Combine(directory, $"step{step}-{budget}-{encoding}.sim");
            var game = Hearth(slot, 200, encoding); long batch = 0; var log = new List<string>();
            for (int turn = 1; turn <= 50; turn++)
            {
                for (long at = (turn - 1) * 60; at < turn * 60;)
                {
                    at = Math.Min(at + step, turn * 60);
                    while (!game.AdvanceAutonomy(new(at, budget, ++batch) { SessionId = game.ReadExecution(new()).SessionId }).CaughtUp) { }
                    if (reopen) { game.Save(); game.Dispose(); game = Hearth(slot, 200, encoding, false); }
                }
                // Whoever sits at the fire with somebody else wants their place.
                string[] here = [.. new[] { Ben, "p1", "p2", "p3", "p4", "p5" }.Where(who => game.ReadAutonomy(new(who)).Actor is { Place: "hearth", Step: null or { ActionId: not null } })];
                foreach (string who in here)
                {
                    if (here.Length < 2) break;
                    var f = game.WeighStandoff(new(who, [.. here.Where(o => o != who).Select(o => new Opponent(o, 10))]));
                    log.Add(Text(f));
                    if (f.Insists || turn % 5 == 0) game.RecordStandoff(new(who, f.Other, f.GivesWay ? "gaveWay" : turn % 2 == 0 ? "won" : "lost") { Watching = [.. here.Where(o => o != who && o != f.Other)] });
                }
                if (turn == 30) Require(game.SetStandoffRules(new(2) { Fade = 100, FadeBoldness = 70, Step = 20 }), "Setup: other rules.");
            }
            string all = string.Join("\n", log) + SaveEdits.Text(game.ExportCheckpointBytes())["social"]!.ToJsonString() + string.Join(" ", Enumerable.Range(1, 5).Select(i => Text(game.StandoffStatus(new($"p{i}"))) + game.ReadAutonomy(new($"p{i}")).Actor!.Place));
            expected ??= all;
            Require(log.Count > 50 && all.Contains("\"way\":", StringComparison.Ordinal) && all == expected, $"Steps of {step}, budget {budget}, {encoding}: something else came of it.");
            game.Dispose();
        }
    }

    // Who doesn't use it gets what they got before, in answers and in saves. A weight alone does nothing.
    private static void WithoutRules(string directory)
    {
        using var game = Town(Path.Combine(directory, "none.sim"));
        At(game, 5);
        Require(Refused(() => game.RecordStandoff(new(Ben, Ada, "won"))) == "There are no rules for standoffs yet." && Text(game.StandoffStatus(new(Ada))) == """{"actorId":"ada","tick":5,"nerve":50,"boldness":0,"with":[]}""", Text(game.StandoffStatus(new(Ada))));
        Require(SaveEdits.Text(game.ExportCheckpointBytes())["social"]!.AsObject().Select(p => p.Key).SequenceEqual(["events"]), "Nothing new in the save.");
        string? expected = null;
        foreach (int? weight in new int?[] { null, 0, 1_000 })
        {
            using var fires = Fires(Path.Combine(directory, $"none-{weight}.sim"), "east", true, weight, 100, 50, 50, rules: false);
            Lives(fires, 200);
            string all = SaveEdits.Text(fires.ExportCheckpointBytes()).ToJsonString();
            if (weight != null) all = all.Replace($",\"standoffWeight\":{weight}", "", StringComparison.Ordinal);
            expected ??= all;
            Require(!all.Contains("tandoff", StringComparison.Ordinal) && all == expected, $"A weight of {weight} without rules.");
        }
    }

    // A refused call changes nothing.
    private static void WrongCalls(string directory)
    {
        using var game = Town(Path.Combine(directory, "wrong.sim"), null, "network");
        const string Ticks = "fade and fadeBoldness go from 1 to 1000000000 ticks for one point.", Percent = "learn goes from 1 to 100 percent, and watch from 0.", Points = "step and most go from 0 to 100.";
        foreach (var (rules, why) in new (StandoffRules, string)[]
        {
            (new(0), "The first revision is 1."), (new(2), "Expected the next revision of the rules for standoffs."), (new(1) { Learn = 0 }, Percent), (new(1) { Learn = 101 }, Percent), (new(1) { Watch = -1 }, Percent), (new(1) { Watch = 101 }, Percent),
            (new(1) { Step = -1 }, Points), (new(1) { Step = 101 }, Points), (new(1) { Most = -1 }, Points), (new(1) { Most = 101 }, Points), (new(1) { Fade = 0 }, Ticks), (new(1) { Fade = 1_000_000_001 }, Ticks), (new(1) { FadeBoldness = 0 }, Ticks), (new(1) { FadeBoldness = 1_000_000_001 }, Ticks),
        }) Require(Refused(() => game.SetStandoffRules(rules)) == why, $"{Text(rules)}: {Refused(() => game.SetStandoffRules(rules))}");
        Require(Refused(() => game.SetStandoffRules(new(1) { Nerve = "" })) != "nothing" && Refused(() => game.SetStandoffRules(null!)) != "nothing", "A leaning needs a name.");
        Require(game.SetStandoffRules(new(1) { Fade = 10 }) && !game.SetStandoffRules(new(1) { Fade = 10 }) && Refused(() => game.SetStandoffRules(new(1) { Fade = 11 })) == "Conflicting revision of the rules for standoffs.", "The same once more, and something else under the same number.");
        foreach (string place in new[] { "alpha", "beta" }) Require(game.DefineSettlement(new($"def-{place}", 0, place)), "Setup: a town.");
        game.BindActor(new("eve", "eve", "person"));
        Require(game.DefineRoute(new("def-road", 0, "road", "alpha", "beta", 20, 4)) && game.DispatchCaravan(new("leave", 0, "caravan", "road", "alpha", "beta", "eve")) && game.RecordSocial(new("gone", 5, Cleo, "exit")), "Setup: Eve travels, and Cleo is gone.");
        string before = Bytes(game);
        const string Two = "Name two different people, and up to 62 others who watch.";
        foreach (var (report, why) in new (StandoffReport, string)[]
        {
            (new(Ada, Ada, "won"), Two), (new(Ada, Ben, "won") { Watching = [Ada] }, Two), (new(Ada, Ben, "won") { Watching = [Dan, Dan] }, Two), (new(Ada, Ben, "won") { Watching = [.. Enumerable.Range(0, 63).Select(i => $"w{i}")] }, Two), (new(Ada, null!, "won"), Two),
            (new(Ada, Ben, "lose"), "outcome is gaveWay, won or lost."), (new(Ada, Ben, null!), "outcome is gaveWay, won or lost."), (new(Ada, "nobody", "won"), "'nobody' isn't bound to anybody."), (new(Ada, Ben, "won") { Watching = ["nobody"] }, "'nobody' isn't bound to anybody."),
            (new(Ada, Cleo, "won"), "'cleo' isn't here any more."), (new("eve", Ada, "won"), "'eve' is on the way with a caravan."), (new(Ada, Ben, "won") { Tick = 4 }, "Tick 4 is before the latest social event, or too large."), (new(Ada, Ben, "won") { Tick = 1_000_000_000_001 }, "Tick 1000000000001 is before the latest social event, or too large."),
        }) Require(Refused(() => game.RecordStandoff(report)) == why, $"{Text(report)}: {Refused(() => game.RecordStandoff(report))}");
        const string Others = "Name 1 to 64 different others, each with an edge from -100 to 100.";
        foreach (var (query, why) in new (StandoffQuery, string)[]
        {
            (new(Ada, []), Others), (new(Ada, null!), Others), (new(Ada, [null!]), Others), (new(Ada, [new(Ada)]), Others), (new(Ada, [new(Ben), new(Ben)]), Others), (new(Ada, [new(Ben, 101)]), Others), (new(Ada, [new(Ben, -101)]), Others), (new(Ada, [.. Enumerable.Range(0, 65).Select(i => new Opponent($"w{i}"))]), Others),
            (new(Ada, [new("nobody")]), "'nobody' isn't bound to anybody."), (new(Cleo, [new(Ada)]), "'cleo' isn't here any more."), (new(Ada, [new("eve")]), "'eve' is on the way with a caravan."),
        }) Require(Refused(() => game.WeighStandoff(query)) == why, $"{Text(query)}: {Refused(() => game.WeighStandoff(query))}");
        Require(Refused(() => game.StandoffStatus(new("nobody"))) == "'nobody' isn't bound to anybody." && Bytes(game) == before, "A refused call changes nothing.");
        using (var fires = Fires(Path.Combine(directory, "weight.sim"), "east", true, 1_000, 100, 0, 0))
        {
            Require(fires.SetDiscretionaryPolicy(new(Ada, 1, new(true) { StandoffWeight = 998 })) && !fires.SetDiscretionaryPolicy(new(Ada, 1, new(true) { StandoffWeight = 998 })) && Refused(() => fires.SetDiscretionaryPolicy(new(Ada, 1, new(true) { StandoffWeight = 999 }))) == "Expected next discretionary policy revision.", "Another weight is another policy.");
            foreach (int weight in new[] { -1, 1_001 }) Require(Refused(() => fires.SetDiscretionaryPolicy(new(Ada, 2, new(true) { StandoffWeight = weight }))) == "Invalid discretionary policy bounds.", $"The weight has limits: {Refused(() => fires.SetDiscretionaryPolicy(new(Ada, 2, new(true) { StandoffWeight = weight })))}");
        }
        // Whoever leaves is forgotten.
        Require(game.RecordStandoff(new(Ada, Ben, "won") { Watching = [Dan] }) && game.RecordSocial(new("gone2", 6, Ada, "exit")) && game.StandoffStatus(new(Ada)) is { Boldness: 0, With.Length: 0 } && Way(game, Ben, Ada) == null && game.StandoffStatus(new(Dan)).With is [{ Other: Ben }], $"Ada has left: {Text(game.StandoffStatus(new(Dan)))}");
        game.Save();
        Require(game.RecordSocial(new("gone3", 6, Ben, "exit")) && game.StandoffStatus(new(Dan)).With.Length == 0 && SaveEdits.Text(game.ExportCheckpointBytes())["social"]!["standoffs"]!.AsObject().Select(p => p.Key).SequenceEqual(["rules", "last"]), $"Nothing is left to save: {SaveEdits.Text(game.ExportCheckpointBytes())["social"]!["standoffs"]!.ToJsonString()}");
    }

    // Each module has a clock of its own, a fork counts what it does, and two who have it out tell each other the news.
    private static void AroundIt(string directory)
    {
        // The map is switched off, and its clock stands at 300. Two guests who aren't on it can have it out before that, although the rules have changed at 300.
        string slot = Path.Combine(directory, "clocks.sim"); HostManifest manifest;
        void Early(EngineSession game, string where) =>
            Require(game.RecordStandoff(new("eve", "kim", "won") { Tick = 50 }) && Way(game, "eve", "kim") is { Way: 60, Times: 2 }, $"{where}: {Text(game.StandoffStatus(new("eve")))}");
        using (var game = Camp(slot, out manifest, 1, rules: new(1) { Fade = 10 })) { foreach (string guest in new[] { "eve", "kim" }) game.BindActor(new(guest, guest, "person")); game.AdvanceAutonomy(new(300, 64, 1)); game.Save(); }
        manifest = manifest with { Enable = ["identity", "social"] };
        using (var game = EngineSession.Connect(manifest, slot))
        {
            Require(game.RecordStandoff(new("eve", "kim", "won") { Tick = 0 }) && game.SetStandoffRules(new(2) { Fade = 10 }) && Way(game, "eve", "kim")!.Way == 20, $"By then most of it has faded: {Text(game.StandoffStatus(new("eve")))}");
            game.Save(); Early(game, "Without opening it again");
        }
        using (var again = EngineSession.Connect(manifest, slot)) Early(again, "Opened again");
        using (var game = Town(Path.Combine(directory, "trade.sim"), null, "economy", "commerce"))
        {
            Require(game.SetStandoffRules(new(1) { Fade = 10 }) && game.RecordStandoff(new(Ben, Ada, "won")) && game.Trade(new("s1", "stock", Ada, 2_000_000_000_000, Site: "camp", Good: "corn", Units: 5)), "Setup: a very late trade.");
            string before = Bytes(game);
            Require(Refused(() => game.SetStandoffRules(new(2))) == "Tick 2000000000000 is too late for new rules. The last one is 1000000000000." && Refused(() => game.RecordStandoff(new(Ben, Ada, "won"))).StartsWith("Tick 2000000000000 is before", StringComparison.Ordinal) && Bytes(game) == before && Way(game, Ben, Ada)!.Way == 0, "Too late.");
        }
        // While the social module is switched off, a fight still says how late it is.
        string town = Path.Combine(directory, "late.sim");
        using (var game = Town(town, null, "network")) { Require(game.SetStandoffRules(new(1)) && game.RecordStandoff(new(Ben, Ada, "won") { Tick = 80 }), "Setup: a fight."); game.Save(); }
        foreach (string[] on in new[] { new[] { "identity", "social", "network" }, ["identity", "network"] })
        {
            using var game = EngineSession.Connect(new(1, "town", Provides, on) { Judgment = "exact" }, town);
            Require(Refused(() => game.DefineSettlement(new("early", 20, "alpha"))) != "nothing" && game.DefineSettlement(new("late", 80, "alpha")), $"Nothing new at tick 20, with {string.Join(", ", on)}.");
        }
        using (var game = Town(Path.Combine(directory, "fork.sim")))
        {
            Require(game.SetStandoffRules(new(1)), "Setup: rules.");
            string before = Bytes(game);
            using var fork = game.Fork(new(MaxOperations: 3, MaxTickAdvance: 1_000));
            int worked = Enumerable.Range(1, 9).Count(t => { try { return fork.RecordStandoff(new(Ben, Ada, "won") { Tick = t }); } catch (InvalidOperationException) { return false; } });
            Require(worked == 3 && Way(fork, Ben, Ada)!.Times == 3 && Bytes(game) == before, $"{worked} fights in a fork with three operations.");
        }
        foreach (bool fight in new[] { false, true })
        {
            using var game = EngineSession.Connect(new(1, "town", Provides, ["identity", "social", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"news-{fight}.sim"));
            foreach (string who in new[] { Ada, Ben }) { game.BindActor(new(who, who, "person")); game.RecordLifecycle(new($"start-{who}", 0, who, "arrive")); }
            game.DefineNeed(new("rest", 100, 0)); game.SetupAutonomy(new([new("camp", ["hill"], []), new("hill", ["camp"], [])]));
            Require(game.DefineRubric(new("near", 1) { Peers = 1_000 }) && game.SetStandoffRules(new(1)) && game.SetCharacter(new(Ben, 1)) && game.ReportHome(new(Ben, 1, 0, "camp")) && game.RecordSocial(new("know", 0, Ada, "bond", Ben) { Affinity = 50 }) && game.ReportHome(new(Ben, 2, 0, "hill")), "Setup: he moves to the hill, and Ada doesn't know.");
            if (fight) Require(game.RecordStandoff(new(Ada, Ben, "lost")), "Setup: a fight.");
            Require(SaveEdits.Text(game.ExportCheckpointBytes())["behavior"]!.ToJsonString().Contains("\"beliefs\":[{", StringComparison.Ordinal) == !fight, $"After a fight {fight}: where she thinks he lives.");
        }
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "broken.sim");
        var manifest = new HostManifest(1, "town", Provides, ["identity", "social"]) { Judgment = "exact" };
        using (var game = Town(slot))
        {
            game.BindActor(new("eve", "eve", "person"));
            Require(game.SetStandoffRules(new(1) { Fade = 10 }) && game.RecordStandoff(new(Ada, Ben, "won") { Tick = 9, Watching = [Cleo] }) && game.RecordSocial(new("gone", 9, "eve", "exit")), "Setup: a fight.");
            game.Save();
        }
        static JsonNode Standoffs(JsonObject save) => save["social"]!["standoffs"]!;
        // They've had it out as often as can be counted. It stays at that.
        SaveEdits.Open(manifest, slot, save => Standoffs(save)["ways"]![0]!["times"] = int.MaxValue, game => Require(game.RecordStandoff(new(Ada, Ben, "won")) && Way(game, Ada, Ben) is { Times: int.MaxValue }, "It stays at that."));
        SaveEdits.Open(manifest, slot, save => Standoffs(save)["ways"]![0]!["rest"] = 7, game => Require(Way(game, Ada, Ben) is { Way: 50 }, "Setup: it opens."));
        foreach (var edit in new Action<JsonNode>[]
        {
            s => s["rules"]!["revision"] = 0, s => s["rules"]!["fade"] = 0, s => s["last"] = -1, s => s["last"] = 1_000_000_000_001,
            s => s["ways"]![0]!["who"] = "nobody", s => s["ways"]![0]!["other"] = "nobody", s => s["ways"]![0]!["other"] = Ada, s => s["ways"]![0]!["who"] = "eve", s => s["ways"]![0]!["other"] = "eve", s => s["ways"]!.AsArray().Add(s["ways"]![0]!.DeepClone()),
            s => s["ways"]![0]!["value"] = 10_001, s => s["ways"]![0]!["value"] = -10_001, s => s["ways"]![0]!["value"] = 0, s => s["ways"]![0]!["rest"] = -1, s => s["ways"]![0]!["rest"] = 1_000_000_000, s => s["ways"]![0]!["at"] = -1, s => s["ways"]![0]!["at"] = 1_000_000_000_001, s => s["ways"]![0]!["times"] = -1,
            s => s["bold"]![0]!["who"] = "nobody", s => s["bold"]![0]!["who"] = "eve", s => s["bold"]![0]!["who"] = Ben, s => s["bold"]![0]!["value"] = 10_001, s => s["bold"]![0]!["at"] = -1,
        }) SaveEdits.Refuse(manifest, slot, "Inconsistent social history.", save => { Standoffs(save)["ways"]![0]!["rest"] = 3; edit(Standoffs(save)); });
        foreach (string rows in new[] { "ways", "bold" }) SaveEdits.Refuse(manifest, slot, "A row is empty.", save => Standoffs(save)[rows]![0] = null);
    }

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { TheyLearn, ItFades, ToTheTick, EachForThemselves, WhatTheyWouldDo, Characters, AnOrderComesAbout, Newcomers, WhereTheyGo, HowMuchItCounts, RightHere, WhenTheyLeave, InACrowd, HowLongTheyRemember, WhoeverDies, AnyStep, WithoutRules, WrongCalls, AroundIt, BrokenSaves }) scene(directory);
        Console.WriteLine("PASS: #667 who gives way to whom");
    }
}
