#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>
/// Within an advance the engine only rechecks actors that changed (#384). Every new advance checks everybody once,
/// so a world advanced one event at a time is the reference for the same world advanced in one go.
/// The engine runs these worlds itself. With a host, the budget decides when a request reaches it, so answers may differ.
/// </summary>
internal static class ActorRoundsContract
{
    private static readonly string[] Needs = ["food", "rest", "fun"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Check(string directory)
    {
        var seen = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int seed = 0; seed < Worlds; seed++)
        {
            var whole = Live(Path.Combine(directory, $"rounds-{seed}-whole.sim"), seed, 512, 100, seen);
            foreach (var (budget, pace) in new[] { (1, 100), (512, 1), (512, 3) })
            {
                var other = Live(Path.Combine(directory, $"rounds-{seed}-{budget}-{pace}.sim"), seed, budget, pace, null);
                for (int i = 0; i < Math.Max(whole.Count, other.Count); i++)
                    Require(i < whole.Count && i < other.Count && whole[i] == other[i],
                        $"World {seed} must not depend on {(pace < 100 ? "how many ticks the host asks for" : "the budget")}, line {i}:\n{whole.ElementAtOrDefault(i)}\n{other.ElementAtOrDefault(i)}");
            }
        }
        Recipient(Path.Combine(directory, "rounds-recipient.sim"));
        Shortage(Path.Combine(directory, "rounds-shortage.sim"));
        Crowd(Path.Combine(directory, "rounds-crowd.sim"));
        Report(Path.Combine(directory, "rounds-report.sim"));
        foreach (string kind in new[] { "need", "commitment", "stopped by hazard", "nap", "agreement", "lost right", "no access" })
            Require(seen.GetValueOrDefault(kind) > 0, $"Setup: no world had '{kind}', only {string.Join(", ", seen.Select(s => $"{s.Key} {s.Value}"))}.");
        Console.WriteLine($"PASS: ActorRounds (#384, #396) {Worlds} worlds with free time and hazards give the same answers for any step budget and any pace of the host.");
    }

    private const int Worlds = 24;

    private static List<string> Live(string slot, int seed, int budget, int pace, SortedDictionary<string, int>? seen)
    {
        uint state = (uint)seed * 7919 + 17;
        int Next(int below)
        {
            state = state * 1664525 + 1013904223;
            return (int)((state >> 8) % (uint)below);
        }
        void Saw(string what)
        {
            if (seen != null) seen[what] = seen.GetValueOrDefault(what) + 1;
        }

        var told = new List<string>();
        using var game = EngineSession.Connect(new(1, "rounds", ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
            ["identity", "behavior"]), slot);
        bool Try(Func<bool> call)
        {
            try { return call(); }
            catch (Exception refused) when (refused is ArgumentException or InvalidOperationException)
            {
                told.Add(refused.Message);
                return false;
            }
        }

        // Every second world has only one to three people and long advances. Hardly anything else happens there,
        // so a stop that is forgotten isn't made up for by the full check at the next tick.
        bool crowded = seed % 2 == 0;
        int people = crowded ? 6 + Next(12) : 1 + Next(3), places = 3 + Next(3);
        string Who() => $"a{Next(people)}";
        string Where() => $"s{Next(places)}";
        for (int i = 0; i < people; i++) game.BindActor(new($"h{i}", $"a{i}", "person", Tags: ["craft"], Capabilities: ["witness"]));
        foreach (string need in Needs) game.DefineNeed(new(need, 100, need == "fun" ? 1 : 1 + Next(2), 2));
        game.DefineNeed(new("pride", 100, 0, 1));
        foreach (string resource in new[] { "bread", "bed", "game", "tool" }) game.DefineResource(new(resource, 1_000_000));
        ActionRule Act(string id, string resource, int duration, string need, int each) =>
            new(id, 1, resource, duration, duration, [new(need, each * duration)]) { Divisible = Next(3) != 0 };
        game.DefineAction(Act("eat", "bread", 3, "food", 18));
        game.DefineAction(Act("sleep", "bed", 4, "rest", 12));
        game.DefineAction(Act("play", "game", 6, "fun", 6) with { Discretionary = true, Divisible = true });
        game.DefineAction(Act("guard", "tool", 3, "pride", 1));
        game.DefineAction(Act("serve", "tool", 2, "pride", 1) with { AgreementOnly = true, Divisible = false });
        var sites = Enumerable.Range(0, places).Select(i =>
        {
            foreach (string kind in new[] { "bread", "bed", "game", "tool" })
                if (kind != "bed" || i % 2 == 0) game.SupplyTarget(new($"{kind}{i}", kind, 90_000, 1));
            return new Site($"s{i}", [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < places).Select(n => $"s{n}")],
                [.. new[] { "bread", "bed", "game", "tool" }.Where(kind => kind != "bed" || i % 2 == 0).Select(kind => $"{kind}{i}")])
            { Sheltered = i == places - 1 ? true : null, Tags = i == 0 ? ["plaza"] : null };
        }).ToArray();
        game.SetupAutonomy(new(sites, Execution: "sim", Retention: Next(2) == 0 ? 100 : 9));
        for (int i = 0; i < people; i++)
        {
            foreach (string need in Needs) game.AddNeed(new($"a{i}", need, 40 + Next(60)));
            game.AddNeed(new($"a{i}", "pride", 90));
            game.EnrollActor(new($"a{i}", Where(), 45 + Next(30))
            {
                Discretionary = i % 5 == 4 ? null : new(true, 1 + Next(2), 2 + Next(5), Next(2) * 80, Next(3) * 40, 60 + Next(60),
                    MinPeerTrust: 0, GatheringTags: ["plaza"])
            });
        }
        if (crowded)
            game.DefineSustainedActivity(new("nap", 1, "s0", 2, 1, 8, [new("rest", 12)], StopThreshold: 90));
        game.BeginDeltaFeed(new(Capacity: 4096));

        long now = 0, batch = 0, cursor = 0;
        var storms = new Dictionary<string, long>();
        var helps = new Dictionary<string, long>();
        var keys = new Dictionary<string, long>();
        var doors = new Dictionary<(string, string), long>();
        // A key opens every place. The host takes it back and returns it as it likes.
        bool Key(string key, bool available) => Try(() => game.ReportEntitlement(new("rounds", key, "guild", keys[key] = keys.GetValueOrDefault(key) + 1, now, now + 60, available)));
        for (int turn = 0; turn < 40; turn++)
        {
            for (int calls = Next(4); calls > 0; calls--)
            {
                string id = $"{turn}-{calls}", who = Who(), at = game.ReadAutonomy(new(who)).Actor!.Place;
                switch (Next(10))
                {
                    case 0:
                        string storm = $"storm{Next(3)}";
                        if (Try(() => game.ReportHazard(new(storm, "site", 1 + Next(100), "storm", now, now + 2 + Next(9),
                                storms.GetValueOrDefault(storm) + 1, "sky", [Where()], Next(4) != 0))))
                            storms[storm] = storms.GetValueOrDefault(storm) + 1;
                        break;
                    case 1:
                        Try(() => game.ReportNeedDelta(new("rounds", id, who, Needs[Next(3)], -Next(50), now, "host", "event", true)));
                        break;
                    case 2 or 3:
                        // Some are over before anybody could stop what they do.
                        bool brief = Next(3) == 0;
                        long start = now + (brief ? Next(2) : Next(9)), length = brief ? 1 : 9;
                        Try(() => game.SetCommitment(new(who, id, "guild", 1, "guard", start, start + length, 20 + Next(80))));
                        break;
                    case 6:
                        if (Try(() => game.SetHelpPolicy(new(who, helps.GetValueOrDefault(who) + 1, now, now + 1 + Next(2) * Next(12), Needs[Next(3)], 40 + Next(60), 1 + Next(4), "shared", []))))
                            helps[who] = helps.GetValueOrDefault(who) + 1;
                        break;
                    case 4 or 5 or 9:
                        string other = Who(), tool = $"tool{at[1..]}", key = $"key{Next(4)}";
                        bool needsKey = Next(3) != 0 && Key(key, true);
                        var term = new OfferTerm("shift")
                        {
                            ValidUntil = now + 30, Duties = [new LinkedDuty("duty", "serve", 1, tool, now + 1 + Next(6), now + 14)],
                            Rights = needsKey ? [new LinkedRight("enter", key, now, now + 1 + Next(12), ActionId: "serve", Version: 1, TargetId: tool)] : null
                        };
                        if (Try(() => game.SubmitOffer(new(id, 1, who, other, "guild", now + 5, [term]))) &&
                            game.ConsiderOffer(new(id, 1, who, "guild")) is { Token: { } token } answer &&
                            Try(() => game.AuthorizeOffer(new(id, 1, who, "guild", answer.TermId!, token, true))))
                        {
                            Saw("agreement");
                            if (needsKey && Next(4) != 0 && Key(key, false)) Saw("lost right");
                        }
                        break;
                    case 7:
                        string lost = $"key{Next(4)}";
                        if (keys.ContainsKey(lost)) Key(lost, Next(3) == 0);
                        break;
                    case 8:
                        bool access = Next(2) == 0;
                        doors[(who, at)] = doors.GetValueOrDefault((who, at)) + 1;
                        if (Try(() => game.ReportFacility(new(who, at, "warden", doors[(who, at)], now, access, true, []))) && !access) Saw("no access");
                        break;
                }
            }

            long end = now + 1 + Next(crowded ? 6 : 40);
            for (long left = 12 + end - now; left > 0; left--)
            {
                long until = Math.Min(end, now + pace);
                AdvanceResult result;
                int events;
                do
                {
                    result = game.AdvanceAutonomy(new(until, budget, ++batch));
                    events = result.Events.Length;
                    told.AddRange(result.Events.Select(e => JsonSerializer.Serialize(e)));
                    Require(result.CaughtUp || result.Waiting > 0 || events == budget, $"World {seed}: the clock stopped for nothing at tick {result.Tick}, budget {budget}, {pace} ticks per call.");
                } while (!result.CaughtUp && events > 0);
                now = result.Tick;
                var waiting = Enumerable.Range(0, people).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!)
                    .Where(m => m.Waiting && m.Step != null).ToArray();
                foreach (var m in waiting) Try(() => game.RespondAutonomy(new(m.Profile.ActorId, m.Step!.Token, Next(8) != 0)) != null);
                if (result.CaughtUp && until == end) break;
            }
            foreach (var nap in game.SustainedActivityStatus(new()).Active)
            {
                Saw("nap");
                Try(() => game.ReportSustainedActivity(new("rounds", $"n{turn}-{nap.ActorId}", nap.ActorId, nap.OccurrenceId, nap.ActivityId,
                    nap.State == "entering" ? "entered" : "released", now, SafeInterrupt: true)) != null);
            }

            var deltas = game.PollDeltas(new(cursor, 1024));
            cursor = deltas.NextCursor;
            foreach (var d in deltas.Entries.Where(d => d.Kind != "advanceAutonomy"))
            {
                if (d.Kind == "discretionaryPreempted") Saw(d.ReferenceId!);
                if (d.Kind == "hazardInterrupted") Saw("stopped by hazard");
                told.Add($"{d.Tick} {d.Kind} {d.ActorId} {d.OtherActorId} {d.SiteId} {d.SubjectId} {d.ReferenceId} {d.Amount}");
            }
            told.Add(JsonSerializer.Serialize(game.DiscretionaryStatus()));
        }
        for (int i = 0; i < people; i++) told.Add(JsonSerializer.Serialize(game.ReadAutonomy(new($"a{i}")).Actor));
        return told;
    }

    /// <summary>In a crowd everybody remembers the first others by ID, never themselves.</summary>
    private static void Crowd(string slot)
    {
        const int people = 45, remembered = 16;
        using var game = EngineSession.Connect(new(1, "rounds", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("square", [], []) { Tags = ["plaza"] }]));
        string[] all = [.. Enumerable.Range(0, people).Select(i => $"p{i:00}")];
        foreach (string who in all)
        {
            game.BindActor(new(who, who, "person"));
            game.AddNeed(new(who, "rest", 100));
            game.EnrollActor(new(who, "square") { Discretionary = new(true, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) });
        }
        game.AdvanceAutonomy(new(0, 512, 1));
        foreach (var actor in game.DiscretionaryStatus(new()).Actors)
            Require(actor.SeenPeers.Select(p => p.ActorId).SequenceEqual(all.Where(p => p != actor.ActorId).Take(remembered)) && actor.SeenPeers.All(p => p is { SiteId: "square", Tick: 0 }),
                $"{actor.ActorId} must remember the first {remembered} others, got {string.Join(", ", actor.SeenPeers.Select(p => p.ActorId))}.");
    }

    /// <summary>A hazard the host reports between two calls stops running steps at once, although this tick was already checked.</summary>
    private static void Report(string slot)
    {
        using var game = Playing(slot);
        game.ReportHazard(new("mist", "site", 10, "mist", 0, 50, 1, "sky", ["moor"], true));
        game.AdvanceAutonomy(new(3, 32, 2));
        Require(game.ReadAutonomy(new("ada")).Actor!.Step is { ActionId: "play" }, "Setup: the mist is far away.");
        game.ReportHazard(new("storm", "site", 90, "storm", 3, 9, 1, "sky", ["home"], true));
        Require(game.ReadAutonomy(new("ada")).Actor! is { Step: null, Due: 3 }, "The storm must stop ada before the next call.");
    }

    private static EngineSession Playing(string slot)
    {
        var game = EngineSession.Connect(new(1, "rounds", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        foreach (string need in new[] { "fun", "duty" }) game.DefineNeed(new(need, 100, 0));
        foreach (string resource in new[] { "toy", "post" }) game.DefineResource(new(resource, 1000));
        game.DefineAction(new("play", 1, "toy", 8, 8, [new("fun", 16)]) { Discretionary = true, Divisible = true });
        game.DefineAction(new("guard", 1, "post", 1, 1, [new("duty", 1)]));
        game.SupplyTarget(new("toys", "toy", 800, 1));
        game.SupplyTarget(new("gate", "post", 800, 1));
        game.SetupAutonomy(new([new("home", [], ["toys", "gate"]), new("moor", [], [])]));
        game.BindActor(new("ada", "ada", "person"));
        game.AddNeed(new("ada", "fun", 50));
        game.AddNeed(new("ada", "duty", 50));
        game.EnrollActor(new("ada", "home", 1) { Discretionary = new(true, Cooldown: 2, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 150) });
        game.AdvanceAutonomy(new(0, 32, 1));
        Require(game.ReadAutonomy(new("ada")).Actor!.Step is { ActionId: "play", DueTick: 8 }, "Setup: ada must be playing until tick 8.");
        return game;
    }

    // Three sites in a row: market - hall - yard. Visitors gather in the hall. The host runs "guest", the engine runs "walker".
    private static (EngineSession Game, string Session) Hall(string slot, int food)
    {
        var game = EngineSession.Connect(new(1, "rounds", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "behavior"]), slot);
        game.DefineNeed(new("food", 100, 1));
        game.DefineResource(new("bread", 1_000));
        game.DefineAction(new("eat", 1, "bread", 5, 1, [new("food", 50)]));
        game.SupplyTarget(new("stall", "bread", 100, 1));
        game.SetupAutonomy(new([new("market", ["hall"], []), new("hall", ["market", "yard"], ["stall"]) { Tags = ["plaza"] }, new("yard", ["hall"], [])], Execution: "mixed"));
        foreach (var (who, home, level) in new[] { ("guest", "hall", 100), ("walker", "yard", food) })
        {
            game.BindActor(new(who, who, "person", Tags: ["craft"], Capabilities: ["witness"]));
            game.AddNeed(new(who, "food", level));
            game.EnrollActor(new(who, home, 40)
            {
                Discretionary = who == "guest" ? new(true, Cooldown: 1, DwellTicks: 30, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) : null
            });
        }
        string session = game.ReadExecution(new()).SessionId;
        Require(game.SetExecutor(new(session, "guest", "host", 1, 0, 0)), "Setup: the host must run guest.");
        game.BeginDeltaFeed(new(Capacity: 1024));
        return (game, session);
    }

    private static LifeEvent[] Go(EngineSession game, string session, long until)
    {
        var told = new List<LifeEvent>();
        for (int calls = 0; calls < 100; calls++)
        {
            var result = game.AdvanceAutonomy(new(until, 512, game.ReadAutonomy(new()).Batch + 1) { SessionId = session });
            told.AddRange(result.Events);
            if (result.CaughtUp) return [.. told];
        }
        throw new Exception("The clock stopped.");
    }

    /// <summary>A borrowed kit is overdue, but nobody is there to take it. The moment the recipient walks in, its holder must react.</summary>
    private static void Recipient(string slot)
    {
        var (game, session) = Hall(slot, 46);
        using (game)
        {
            game.ReportFacility(new("guest", "hall", "guild", 1, 0, true, true, []));
            game.BindActor(new("house", "house", "institution"));
            Require(game.BorrowAsset(new("kit", "tool", "house", "house", "guest", "guild", "lent", 0, "hall", "good", 2,
                [new AssetReturnSite("hall")], ["walker"], Importance: 60, SessionId: session, Revision: 1)), "Setup: guest borrows the kit.");
            var told = Go(game, session, 24);
            long arrival = told.Single(e => e is { ActorId: "walker", Kind: "arrived", SiteId: "hall" }).Tick;
            Require(arrival > 2 && told.Any(e => e.ActorId == "guest" && e.Tick == arrival && e.Kind == "returnAsset"),
                $"guest must return the kit at tick {arrival}: {string.Join(", ", told.Select(e => $"{e.ActorId} {e.Tick} {e.Kind}"))}.");
        }
    }

    /// <summary>A meal takes the stall below its limit. The work that opens must reach the visitor in the same tick.</summary>
    private static void Shortage(string slot)
    {
        var (game, session) = Hall(slot, 46);
        using (game)
        {
            game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, Capability: "craft")]));
            game.ReportFacility(new("guest", "hall", "guild", 1, 0, true, true, []));
            Go(game, session, 1);
            Require(game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", "hall", "guild", 60, Importance: 60,
                ShortageTargetId: "stall", ShortageThreshold: 98)), "Setup: the ticket must be new.");
            var told = Go(game, session, 24);
            long meal = told.Single(e => e is { ActorId: "walker", Kind: "act" }).Tick;
            Require(meal > 2 && told.Any(e => e.ActorId == "guest" && e.Tick == meal && e.Kind == "operate"),
                $"guest must take the work at tick {meal}: {string.Join(", ", told.Select(e => $"{e.ActorId} {e.Tick} {e.Kind}"))}.");
        }
    }
}
