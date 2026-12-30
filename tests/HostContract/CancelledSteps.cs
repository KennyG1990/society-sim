#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A game that takes back every step still gets to the next tick (#615).</summary>
internal static class CancelledStepsContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class Town : IDisposable
    {
        private readonly HostManifest manifest = new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" };
        private readonly string slot;
        private readonly bool mixed;
        private string? session;
        private int cancelled, revision;
        internal EngineSession Game { get; private set; }

        internal Town(string directory, string kind, int stalls, bool known, string name = "all")
        {
            mixed = kind == "mixed";
            slot = Path.Combine(directory, $"town-{name}-{kind}-{stalls}-{known}.sim");
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, 1));
            Game.DefineResource(new("bread", 1_000));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            string[] places = [.. Enumerable.Range(1, stalls).Select(i => $"stall{i}")];
            foreach (string place in places) Game.SupplyTarget(new("bread-" + place, "bread", 1_000, 1));
            Game.SetupAutonomy(new([new("home", places, []), .. places.Select(p => new Site(p, ["home"], ["bread-" + p]))], Execution: kind, Retention: 100));
            foreach (string place in places) foreach (var (from, to) in new[] { ("home", place), (place, "home") }) Game.ReviseHabitat(new(++revision, "connect", from, to, 3));
            Game.BindActor(new("ada", "ada", "person"));
            Game.AddNeed(new("ada", "food", known ? 100 : 40));
            Game.EnrollActor(new("ada", "home"));
            if (mixed) { session = Game.ReadExecution(new()).SessionId; Require(Game.SetExecutor(new(session, "ada", "host", 1, 0, 0)), "Setup: the game runs ada."); }
            if (!known) return;
            // She has been to a stall.
            for (int i = 0; i < 400 && Ada.Sightings.Length < Math.Min(places.Length, 1) + 1; i++) { if (i % 20 == 0) Game.ReportNeedDelta(new("town", $"hungry{i}", "ada", "food", -60, Now, "town", "hungry")); Play(Now + 1); }
            Require(Ada.Sightings.Length > 1, $"Setup: she has seen {Ada.Sightings.Length} places.");
        }

        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal int Food => Game.ReadBehavior(new("ada")).Levels!.Single().Level;
        internal void Advance(long until) => Game.AdvanceAutonomy(new(until, 512, Game.ReadAutonomy(new()).Batch + 1) { SessionId = session });

        /// <summary>One tick after the other. What she has begun is taken back at once, or it happens. Returns the most steps that were taken back in one tick.</summary>
        internal int Play(long until, Action<PendingStep>? begun = null)
        {
            int most = 0;
            while (Now < until)
            {
                Advance(Now + 1);
                int here = 0;
                string? seen = null;
                for (long now = Now; begun != null && Now == now && Ada is { Waiting: false, Step: { } step } && step.DueTick > now && step.Token != seen; Advance(now))
                {
                    seen = step.Token;
                    int before = cancelled;
                    begun(step);
                    if (cancelled == before) break;
                    if (++here == 50) return here;
                }
                most = Math.Max(most, here);
                if (Ada is not { Waiting: true, Step: { } due }) continue;
                if (mixed) Game.RespondExecution(new(session!, "ada", 1, due.Token, true)); else Game.RespondAutonomy(new("ada", due.Token, true));
            }
            return most;
        }
        /// <summary>The step that she has just begun doesn't happen.</summary>
        internal void TakeBack(string? disposition = null) => Game.CancelStep(new("ada", Ada.Step!.Token, Now, $"door{++cancelled}", "The door is locked.", session, mixed ? 1 : null) { Disposition = disposition, RetryAfterTicks = disposition == null ? null : 60 });
        internal void Close(string place) { if (Game.ReadAutonomy(new()).Tick >= 0) Game.ReviseHabitat(new(++revision, "disconnect", "home", place)); }
        internal void Detach(string place) => Game.ReviseHabitat(new(++revision, "detach", place, "bread-" + place));
        internal void Hungry() => Game.ReportNeedDelta(new("town", $"starving{Now}", "ada", "food", 5 - Food, Now, "town", "starving"));
        public void Dispose() => Game.Dispose();
    }

    // There's bread in the shop and there was soup. The bread is put off, and then the soup, which is gone. What has been put off before doesn't keep her from the soup, so that's no reason to think again at once.
    private static void OneIsGone()
    {
        using var game = EngineSession.Connect(new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
        game.DefineNeed(new("food", 100, 0)); game.DefineResource(new("bread", 1_000)); game.DefineResource(new("soup", 1_000));
        game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)])); game.DefineAction(new("sip", 1, "soup", 1, 1, [new("food", 50)]));
        game.SupplyTarget(new("shelf", "bread", 1_000, 1)); game.SupplyTarget(new("pot", "soup", 1_000, 1));
        game.SetupAutonomy(new([new("home", ["shop"], []), new("shop", ["home"], ["shelf", "pot"])], Execution: "host", Retention: 1_000));
        game.ReviseHabitat(new(1, "connect", "home", "shop", 3)); game.ReviseHabitat(new(2, "connect", "shop", "home", 3));
        game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "food", 40)); game.EnrollActor(new("ada", "home"));
        Mind Ada() => game.ReadAutonomy(new("ada")).Actor!;
        long Now() => game.ReadAutonomy(new()).Tick;
        void Go(long until) => game.AdvanceAutonomy(new(until, 512, game.ReadAutonomy(new()).Batch + 1));
        bool Home() => Ada() is { Place: "home", Step: null, Sightings.Length: > 1 };
        for (int i = 0; i < 100 && !Home(); i++) { Go(Now() + 1); if (Ada() is { Waiting: true, Step: { } done }) game.RespondAutonomy(new("ada", done.Token, true)); }
        Require(Home(), "Setup: she has been to the shop and is home again.");
        game.ReviseHabitat(new(3, "detach", "shop", "pot"));
        game.ReportNeedDelta(new("town", "hungry", "ada", "food", 5 - game.ReadBehavior(new("ada")).Levels!.Single().Level, Now(), "town", "hungry"));
        long now = Now();
        var begun = new List<string>();
        for (Go(now); begun.Count < 50 && Ada() is { Waiting: false, Step: { } step } && step.DueTick > now; Go(now))
        {
            begun.Add(step.NextAction!);
            game.CancelStep(new("ada", step.Token, now, $"no{begun.Count}", "No.") { Disposition = step.NextAction == "eat" ? "transient" : "structural", RetryAfterTicks = step.NextAction == "eat" ? 60 : null });
        }
        Require(string.Join(" ", begun) == "eat sip", $"Bread and soup in one tick: {begun.Count} steps, {string.Join(" ", begun.Take(6))}.");
    }

    public static void Check(string directory)
    {
        foreach (string kind in new[] { "host", "mixed" }) foreach (int stalls in new[] { 1, 3 }) foreach (bool known in new[] { false, true })
        {
            using var town = new Town(directory, kind, stalls, known);
            string what = $"{kind}, {stalls} stalls, {(known ? "one of them known" : "none known")}";
            town.Hungry();
            long now = town.Now;
            int most = town.Play(now + 20, _ => town.TakeBack());
            Require(most == 2 && town.Now == now + 20, $"{what}: {most} steps taken back in one tick, {town.Now - now} ticks later.");
            // The doors are open again.
            town.Play(town.Now + 30);
            Require(town.Food > 40, $"{what}: she has food {town.Food} at {town.Ada.Place}.");
        }
        // The goods are gone, and she doesn't know that. Whatever the game calls it, that doesn't keep her from setting off for them again. The same if she's only looking around, because then there's nothing to leave alone.
        foreach (string? how in new[] { null, "transient", "structural" }) foreach (bool gone in new[] { true, false })
        {
            using var town = new Town(directory, "host", 1, known: gone, $"gone-{how}-{gone}");
            if (gone)
            {
                // At the stall she'd see it.
                for (int i = 0; i < 200 && town.Ada is not { Place: "home", Step: null }; i++) town.Play(town.Now + 1);
                Require(town.Ada is { Place: "home", Step: null }, "Setup: she's home again.");
                town.Detach("stall1");
            }
            town.Hungry();
            long now = town.Now;
            int tried = 0;
            int most = town.Play(now + 6, _ => { town.TakeBack(how); tried++; });
            Require(tried > 0, $"Setup: she sets off, {(gone ? "gone" : "looking")}, {how ?? "nothing"}.");
            Require(most <= 2 && town.Now == now + 6, $"{(gone ? "The goods are gone" : "She's looking around")}, cancelled as {how ?? "nothing"}: {most} steps in one tick, {town.Now - now} ticks later.");
        }
        // After the second one she thinks again in the very next tick.
        using (var next = new Town(directory, "host", 1, true, "next"))
        {
            next.Hungry();
            int taken = 0;
            for (int i = 0; i < 6 && taken == 0; i++) next.Play(next.Now + 1, _ => { next.TakeBack(); taken++; });
            Require(taken == 2 && next.Ada is { Step: null } ada && ada.Due == next.Now + 1, $"{taken} steps, she thinks again at {next.Ada.Due}, and it's {next.Now}.");
        }
        // Something has changed after the first one, so she thinks of something else at once.
        using (var fed = new Town(directory, "host", 1, true, "fed"))
        {
            fed.Hungry();
            long at = -1;
            for (int i = 0; i < 4 && at < 0; i++)
                fed.Play(fed.Now + 1, step =>
                {
                    if (at >= 0) return;
                    at = fed.Now;
                    fed.TakeBack();
                    fed.Game.ReportNeedDelta(new("town", "fed", "ada", "food", 100 - fed.Food, at, "town", "fed"));
                });
            Require(at >= 0 && fed.Ada.Step is { Purpose: "return" } home && home.DueTick == at + 3, $"She isn't hungry any more at {at}, so she goes home at once: {JsonSerializer.Serialize(fed.Ada.Step)}");
        }
        // A locked door, as the guide says it. She knows this stall, so she has to find another one. Or she's only looking around, and the way is closed on the map.
        foreach (string how in new[] { "said", "on the map" })
        {
            using var locked = new Town(directory, "host", 3, how == "said", how.Replace(' ', '-'));
            string door = "stall1";
            if (how == "said") { door = locked.Ada.Sightings.Single(s => s.SiteId != "home").SiteId; locked.Play(locked.Now + 12); }
            locked.Hungry();
            int taken = 0;
            locked.Play(locked.Now + 40, step =>
            {
                if (step.Destination != door) return;
                taken++;
                locked.TakeBack(how == "said" ? "transient" : null);
                if (how != "said") locked.Close(door);
            });
            Require(taken is 1 or 2 && locked.Food > 30 && locked.Ada.Sightings.Any(s => s.SiteId != "home" && s.SiteId != door), $"{door} is locked, {how}: {taken} steps taken back, food {locked.Food}, she has seen {string.Join(", ", locked.Ada.Sightings.Select(s => s.SiteId))}.");
        }
        // A disposition for each of 40 things to eat. She can keep 32 of them in mind, so after that she'd begin with the first one again.
        using (var many = EngineSession.Connect(new(1, "many", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, "many.sim")))
        {
            many.DefineNeed(new("food", 100, 0));
            many.DefineResource(new("bread", 1_000));
            for (int i = 0; i < 40; i++) many.DefineAction(new($"eat{i}", 1, "bread", 1, 4, [new("food", 90 - i)]));
            many.SupplyTarget(new("table", "bread", 1_000, 1));
            many.SetupAutonomy(new([new("home", [], ["table"])], Execution: "host"));
            many.BindActor(new("ada", "ada", "person")); many.AddNeed(new("ada", "food", 5)); many.EnrollActor(new("ada", "home"));
            int taken = 0;
            for (long now = 0, batch = 0; taken < 100; taken++)
            {
                many.AdvanceAutonomy(new(now, 512, ++batch));
                if (many.ReadAutonomy(new("ada")).Actor!.Step is not { } step) break;
                many.CancelStep(new("ada", step.Token, now, $"no{taken}", "Not that one.") { Disposition = "structural" });
            }
            Require(taken is >= 32 and < 40, $"{taken} of 40 things taken back in one tick.");
        }
        OneIsGone();
        Console.WriteLine("PASS: #615 a game that takes back every step still gets to the next tick");
    }
}
