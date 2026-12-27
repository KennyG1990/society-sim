#nullable enable

using SocietySim.Hosting;

/// <summary>The way they like best isn't always one they can take. Then they take the first of the others that fits, whatever takes them there (#458).</summary>
internal static partial class DangerOnTheWayContract
{
    private const string Short = "home-hall:1 hall-attic:1", Slow = Short + " home-lane:20 lane-attic:20";

    /// <summary>
    /// The way through the hall is the better one when all the danger is added up, but its worst place is worse than those on the other way.
    /// They go wherever they would go if they only knew that other way.
    /// </summary>
    private static void WorstPlace(string root)
    {
        const string Other = "home-bog:1 bog-moor:1 moor-attic:1";
        foreach (var (name, known, usual, reached) in Reasons)
        {
            // For a goal that matters more, so that there's something between one danger and the other.
            var give = name != "goal" ? usual : w =>
            {
                w.Game.AddNeed(new(Me, "joy", 80));
                Require(w.Game.SetAmbition(new(Me, "joy", 1, w.Now + 4_000, 10) { Rivals = [new("pay", w.Now + 4_000)] }), "Setup: a goal.");
            };
            bool refused = false;
            foreach (int severity in new[] { 1, 9, 13, 17, 22, 25, 30, 36, 45 })
            {
                (bool Went, string Text) Try(string what, string roads, string danger, int here, string also)
                {
                    using var land = new Land(Path.Combine(root, $"worst-{name}-{severity}-{what}.sim".Replace(' ', '-')), roads, execution: By(name), more: "toy-attic") { Danger = danger };
                    string[] places = [.. new[] { "hall", "bog", "moor", "attic" }.Where(p => roads.Contains(p) && (known || p != "attic"))];
                    land.Learn(places);
                    land.Report(here, 60);
                    if (also != "") land.Also(severity, also.Split(' '));
                    give(land);
                    land.To(land.Until - 1);
                    Require(land.TurnedBack("home") == null, $"{name}, severity {severity}, {what}: {land.TurnedBack("home")}. {land}");
                    return (reached(land), land.ToString());
                }
                var both = Try("both", $"{Short} {Other}", "hall", 2 * severity - 1, "bog moor");
                var other = Try("other", Other, "bog", severity, "moor");
                Require(both.Went == other.Went, $"{name}, severity {severity}: with both ways {both.Went}, with only the other one {other.Went}. {both.Text}");
                refused |= both.Went && !Try("hall", Short, "hall", 2 * severity - 1, "").Went;
            }
            Require(refused, $"{name}: at some severity the hall has to be too dangerous and the other way not.");
        }
        // They need it so much that they'd look for something new if nothing they know could help. But there is something.
        using (var land = new Land(Path.Combine(root, "worst-nothing-left.sim"), $"{Short} {Other} home-yard:1"))
        {
            land.Learn("hall", "bog", "moor", "attic");
            land.Report(60, 60);
            land.Also(31, "bog", "moor");
            land.Lose("food", 100);
            land.To(land.Until - 1);
            Require(land.First == "bog" && land.Did("act", "attic") && !land.Did("arrived", "yard"), $"Nothing left, but there's a way: {land}");
        }
        // First they earn something, then they buy a meal. Either half can have two ways.
        foreach (var (name, roads) in new[] { ("there", "home-hall:1 hall-shop:1 home-bog:1 bog-moor:1 moor-shop:1 shop-attic:1"), ("then", "home-shop:1 shop-hall:1 hall-attic:1 shop-bog:1 bog-moor:1 moor-attic:1") })
        {
            using var land = new Land(Path.Combine(root, $"worst-pair-{name}.sim"), roads, "", more: "stall-shop counter-attic");
            land.Learn("shop", "hall", "bog", "moor", "attic");
            land.Report(25, 60);
            land.Also(13, "bog", "moor");
            land.Game.AddNeed(new(Me, "coin", 5));
            land.Lose("food", 60);
            land.To(land.Until - 1);
            Require(land.Did("act", "shop") && land.Did("act", "attic") && land.Did("arrived", "moor") && land.Entered == 0, $"A meal they have to earn, {name}: {land}");
        }
    }

    /// <summary>The safe way takes 40 ticks. If they have the time, they take it. If not, the hall is worth it.</summary>
    private static void OnlyTheFast(string root)
    {
        foreach (var (name, known, give, reached) in new (string, bool, Action<Land, int>, Func<Land, bool>)[]
        {
            ("job", true, (w, ticks) => w.Commit("job", 50, "attic", ticks: ticks), w => w.Done("job") != null),
            ("lead", false, (w, ticks) => w.Commit("job", 50, "attic", lead: true, ticks: ticks), w => w.Done("job") != null),
            ("order", true, (w, ticks) => Order(w, "torn", ticks), w => w.Did("deliver", "attic")),
            ("delivery", true, (w, ticks) => Order(w, "whole", ticks), w => w.Did("deliver", "attic")),
            ("ticket", true, Ticket, w => w.Did("deliver", "attic")),
            ("goal", true, (w, ticks) => { w.Game.AddNeed(new(Me, "joy", 80)); Require(w.Game.SetAmbition(new(Me, "joy", 1, w.Now + ticks) { Rivals = [new("pay", w.Now + ticks)] }), "Setup: a goal."); }, w => w.Did("act", "attic")),
            ("nap", true, (w, ticks) => { w.Game.DefineSustainedActivity(new("nap", 1, "attic", 1, 1, 60, [new("rest", 1)], WindowStart: w.Now, WindowEnd: w.Now + ticks, Importance: 50)); w.Game.AddNeed(new(Me, "rest", 40)); },
                w => w.Did("sustainedStart", "attic")),
            // A bit later there's something else at home that's worth more. They want to be back by then.
            ("meal before a job", true, (w, ticks) => { w.Lose("food", 60); w.Commit("back", 90, "home", ticks: 5, wait: ticks); }, w => w.Did("act", "attic")),
            ("lead before a job", false, (w, ticks) => { w.Commit("job", 30, "attic", lead: true); w.Commit("back", 90, "home", ticks: 5, wait: ticks); }, w => w.Done("job") != null),
            ("job before a job", true, (w, ticks) => { w.Commit("job", 30, "attic"); w.Commit("back", 90, "home", ticks: 5, wait: ticks); }, w => w.Done("job") != null),
            ("job later on", true, (w, ticks) => w.Commit("job", 50, "attic", ticks: 5, wait: ticks), w => w.Done("job") != null),
            ("lead later on", true, (w, ticks) => w.Commit("job", 50, "attic", lead: true, ticks: 5, wait: ticks), w => w.Done("job") != null),
        })
            foreach (int ticks in new[] { 30, 300 })
            {
                using var land = new Land(Path.Combine(root, $"fast-{name}-{ticks}.sim".Replace(' ', '-')), Slow, name.StartsWith("meal") ? "attic" : "", execution: By(name), more: "toy-attic");
                land.Learn(known ? ["hall", "attic", "lane"] : ["hall", "lane"]);
                land.Report(1, 600);
                give(land, ticks);
                land.To(land.From + ticks + 6);
                bool later = name.Contains("later");
                Require(reached(land) && land.First == (ticks == 30 ? "hall" : "lane"), $"{name}, {ticks} ticks: {land}");
                Require(!name.Contains("before") || land.Done("back") != null, $"{name}, {ticks} ticks, they're back in time: {land}");
            }
    }

    private static void Order(Land w, string condition, int ticks)
    {
        w.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
        w.Game.ReportFacility(new(Me, "attic", "guild", 1, w.Now, true, true, []));
        w.Game.OpenOrder(new("coat-order", Me, "coat", 1, condition, "mending", 1, "whole", "attic", "guild", w.Now + ticks, Importance: 50));
    }

    private static void Ticket(Land w, int ticks)
    {
        w.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
        w.Game.ReportFacility(new(Me, "attic", "guild", 1, w.Now, true, true, []));
        Require(w.Game.PostShortageOrder(new("ticket", "coat-order", "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", w.Now + ticks, Importance: 50)), "Setup: ticket.");
    }

    /// <summary>What isn't about going there now: offers, the way home, what they can only begin, shelter, and what a save says.</summary>
    private static void OtherChoices(string root)
    {
        // An offer is about another day. A fire in the hall today says nothing about that.
        foreach (int severity in new[] { 0, 1, 100 })
        {
            using var land = new Land(Path.Combine(root, $"offer-{severity}.sim"), Slow);
            land.Game.DefineAction(new("serve", 1, "shift", 1, 2, [new("joy", 60)]) { AgreementOnly = true });
            land.Game.BindActor(new("bob", "bob", "person"));
            land.Game.AddNeed(new("bob", "pay", 100));
            land.Game.EnrollActor(new("bob", "attic"));
            land.Game.AddNeed(new(Me, "joy", 40));
            land.Learn("hall", "attic", "lane");
            foreach (var goal in land.Mind.Goals!) land.Game.SetCommitment(goal.Rule with { Revision = 2, Active = false });
            land.To(land.Now + 2);
            if (severity > 0) land.Report(severity, 5);
            long now = land.Now;
            Require(land.Game.SubmitOffer(new("shift", 1, Me, "bob", "office", now + 3, [new("t", "serve", 1, "desk-attic", now + 100, now + 110)])), "Setup: offer.");
            var answer = land.Game.ConsiderOffer(new("shift", 1, Me, "office"));
            Require(answer.Decision == "accept", $"An offer for later, severity {severity}: {answer.Decision} {answer.Reason}");
        }

        // Once they're done in the attic, they go home the safe way, although it's so long that a job would be worth the hall.
        using (var land = new Land(Path.Combine(root, "home-again.sim"), Short + " home-lane:150 lane-attic:150"))
        {
            land.Learn("hall", "attic", "lane");
            land.Errand("attic");
            land.Report(1, 1_000);
            land.To(land.Now + 320);
            Require(land.Mind.Place == "home" && land.Entered == 0 && land.Did("arrived", "lane"), $"Home the long way: {land}");
        }

        // The second step is for a tailor. Whoever can't finish it either way doesn't go through the fire for the first one.
        foreach (bool both in new[] { true, false })
            foreach (int severity in new[] { 1, 100 })
            {
                using var land = new Land(Path.Combine(root, $"first-step-{severity}-{both}.sim"), Short + " home-lane:3 lane-attic:4", execution: "host");
                land.Learn("hall", "attic", "lane");
                land.Report(severity, 200);
                land.Game.DefineProcedure(new("coats", 1, [new("cut", "raw", "cut", 2), new("sew", "cut", "whole", 2, Capability: both ? null : "tailor")]));
                land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
                land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "coats", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 50));
                land.To(land.Now + 60);
                Require(land.Did("operate", "attic") && land.Did("deliver", "attic") == both && land.Entered == 0, $"They can finish it: {both}, severity {severity}: {land}");
            }

        // A storm everywhere, and a small fire in the shed, which has a roof. The attic got a roof after they had last been there.
        foreach (string roads in new[] { Short + " home-shed:1 shed-attic:3", Short + " home-shed:1" })
            foreach (int fire in new[] { 8, 0 })
            {
                using var land = new Land(Path.Combine(root, $"storm-{roads.Length}-{fire}.sim"), roads, "") { Danger = "shed" };
                land.Change("shelter", "shed");
                land.Learn("attic", "hall", "shed");
                land.Change("shelter", "attic");
                land.Report(79, 60, global: true);
                if (fire > 0) land.Also(fire, "hall", "shed");
                land.To(land.Until - 1);
                Require(land.Mind.Place == (fire > 0 ? "attic" : "shed") && land.Log.Count(e => e.Kind == "arrived") <= 2, $"A storm, fire {fire} in the shed: {land}");
            }

        // They have to be under a roof before the job. The safe way there is too long for that.
        foreach (int wait in new[] { 20, 100 })
        {
            using var land = new Land(Path.Combine(root, $"roof-first-{wait}.sim"), Slow, "") { Danger = "home" };
            land.Learn("hall", "attic", "lane");
            land.Report(5, 60);
            land.Also(1, "hall");
            land.Commit("job", 80, "attic", ticks: 5, wait: wait);
            land.To(land.From + wait + 8);
            Require(land.Done("job") != null, $"Out of the fire and to the job, opens in {wait}: {land}");
        }

        // Without danger a save says nothing new, and what's in it with danger is gone when it's over.
        foreach (int severity in new[] { 0, 1 })
        {
            string slot = Path.Combine(root, $"no-trace-{severity}.sim");
            using var land = new Land(slot, Short, "", more: "toy-attic");
            land.Learn("hall", "attic");
            if (severity > 0) land.Report(severity, 60);
            Goal(land, 80);
            for (int i = 0; i < 20 && land.Mind.Step == null; i++) land.To(land.Now + 1);
            Require(land.Mind.Step != null && land.Mind.Step.Worth == null == (severity == 0), $"What the trip is worth, severity {severity}: {land.Mind.Step}");
        }
    }

    /// <summary>They have a right to something in the attic, but only for a while.</summary>
    private static void Rights(string root)
    {
        foreach (int ticks in new[] { 30, 300 })
            foreach (int severity in new[] { 1, 100 })
            {
                using var land = new Land(Path.Combine(root, $"right-{ticks}-{severity}.sim"), Slow);
                land.Game.DefineAction(new("serve", 1, "shift", 1, 2, [new("joy", 60)]) { AgreementOnly = true });
                foreach (string who in new[] { "bob", "board" }) land.Game.BindActor(new(who, who, who == "bob" ? "person" : "institution"));
                land.Game.AddNeed(new("bob", "pay", 100));
                land.Game.EnrollActor(new("bob", "attic"));
                land.Learn("hall", "attic", "lane");
                foreach (var goal in land.Mind.Goals!) land.Game.SetCommitment(goal.Rule with { Revision = 2, Active = false });
                land.Game.AddNeed(new(Me, "joy", 40));
                land.Report(severity, 600);
                long now = land.Now;
                Require(land.Game.ReportEntitlement(new("danger", "room", "board", 1, now, now + ticks, true, Exclusive: false, SiteId: "attic", TargetId: "desk-attic")), "Setup: a key.");
                Require(land.Game.SubmitOffer(new("use", 1, Me, "bob", "board", now + 3, [new("t") { Rights = [new("r", "room", now, now + ticks, Exclusive: false, ActionId: "serve", Version: 1, TargetId: "desk-attic")], ValidUntil = now + ticks }])), "Setup: offer.");
                var answer = land.Game.ConsiderOffer(new("use", 1, Me, "board"));
                Require(answer.Decision == "accept" && land.Game.AuthorizeOffer(new("use", 1, Me, "board", "t", answer.Token!, true)), $"Setup: {answer.Decision} {answer.Reason}");
                land.To(now + ticks);
                bool goes = ticks == 300 || severity == 1;
                Require(land.Did("act", "attic") == goes && land.First == (!goes ? null : ticks == 30 ? "hall" : "lane"), $"A right for {ticks} ticks, severity {severity}: {land}");
            }
    }
}
