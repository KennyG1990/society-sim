#nullable enable

using SocietySim.Hosting;

/// <summary>Rules about the other ways that random maps don't show: one scene for each (#458).</summary>
internal static partial class DangerOnTheWayContract
{
    /// <summary>Which of the other ways it is, and what they know about them.</summary>
    private static void WhichOther(string root)
    {
        // The safe lane takes too long. The reeds and the bog take equally long, but in the bog it's dangerous twice.
        using (var land = new Land(Path.Combine(root, "other-sum.sim"), "home-lane:20 lane-attic:20 home-bog:1 bog-moor:1 moor-attic:1 home-reeds:1 reeds-sand:1 sand-attic:1", "") { Danger = "bog" })
        {
            land.Learn("bog", "moor", "attic", "reeds", "sand", "lane");
            land.Report(1, 200);
            land.Also(1, "moor", "reeds");
            land.Commit("job", 50, "attic", ticks: 30);
            land.To(land.Now + 30);
            Require(land.First == "reeds" && land.Done("job") != null, $"Dangerous once or twice: {land}");
        }
        // The hall is too dangerous. The bog is quite dangerous, and in the lane it's a bit dangerous everywhere, but that takes far longer.
        using (var land = new Land(Path.Combine(root, "other-order.sim"), "home-hall:2 hall-attic:2 home-bog:2 bog-moor:2 moor-reeds:2 reeds-attic:2 home-lane:250 lane-sand:1 sand-shore:1 shore-attic:250", ""))
        {
            land.Learn("hall", "attic", "bog", "moor", "reeds", "lane", "sand", "shore");
            land.Report(5, 3_000);
            land.Also(2, "bog", "moor", "reeds");
            Require(land.Game.ReportHazard(new("ice", "site", 1, "ice", land.Now, land.Until, 1, "watch", ["lane", "sand", "shore"])), "Setup: ice.");
            land.Commit("job", 9, "attic");
            land.To(land.Now + 20);
            Require(land.First == "bog" && land.Done("job") != null, $"The others by their ticks and their worst place: {land}");
        }
        // Before the danger gets bigger they decide that the way through the hall is worth it. A moment later in the same tick it isn't.
        using (var land = new Land(Path.Combine(root, "other-same-tick.sim"), "home-hall:1 hall-attic:1 home-yard:1", execution: "host"))
        {
            land.Learn("hall", "attic", "yard");
            Require(land.Game.ReportHazard(new("mud", "site", 1, "mud", land.Now, land.Now + 60, 1, "watch", ["yard"])), "Setup: mud.");
            land.Commit("first", 100, "home");
            land.Commit("then", 50, "attic");
            for (int i = 0; i < 9 && !land.Mind.Waiting; i++) land.Game.AdvanceAutonomy(new(land.Now + 1, 512, land.Game.ReadAutonomy(new()).Batch + 1));
            Require(land.Mind.Step is { ActionId: "work" }, $"Setup: at work. {land.Mind.Step}");
            // Bob has just come and looks around in this tick, before anybody knows about the hall.
            land.Game.BindActor(new("bob", "bob", "person"));
            land.Game.AddNeed(new("bob", "food", 10));
            land.Game.EnrollActor(new("bob", "home"));
            land.Game.AdvanceAutonomy(new(land.Now, 512, land.Game.ReadAutonomy(new()).Batch + 1));
            Require(land.Game.ReadAutonomy(new("bob")).Actor!.Step != null, "Setup: Bob decides now.");
            land.Danger = "hall";
            land.Report(100, 60);
            land.Game.RespondAutonomy(new(Me, land.Mind.Step!.Token, true));
            land.Game.AdvanceAutonomy(new(land.Now, 512, land.Game.ReadAutonomy(new()).Batch + 1));
            Require(land.Now == land.From && land.Mind.Choice?.Tick == land.From, $"Setup: they decide in the same tick. {land.Now} {land.Mind.Choice}");
            land.To(land.Until - 1);
            Require(land.Entered == 0, $"More danger in the same tick: {land}");
        }
        // They know the short way over the hall from another time, but at home they see that the hall isn't there any more.
        using (var land = new Land(Path.Combine(root, "other-gone.sim"), "home-hall:9 home-yard:1 yard-hall:1 hall-attic:1 home-lane:20 lane-attic:20", "") { Danger = "yard" })
        {
            land.Learn("yard", "hall", "attic", "lane");
            land.Danger = "yard";
            land.Report(1, 200);
            land.Change("retire", "hall");
            land.Commit("job", 50, "attic", ticks: 30);
            land.To(land.Now + 29);
            Require(land.First == null, $"The hall is gone: {land}");
        }
        // Through the hall it isn't worth it, on the longer way it is. So they take the ticket, although they don't know yet where the coat is.
        foreach (bool more in new[] { true, false })
        {
            using var land = new Land(Path.Combine(root, $"other-ticket-{more}.sim"), "home-hall:1 hall-attic:1" + (more ? " home-bog:1 bog-moor:1 moor-attic:1" : ""), execution: "host");
            land.Learn(more ? ["hall", "attic", "bog", "moor"] : ["hall", "attic"]);
            land.Report(35, 60);
            if (more) land.Also(18, "bog", "moor");
            LeftBehind(land, "attic", "home", 4_000, told: false);
            land.To(land.From + 1);
            Require(land.Ticket == (more ? "claimed" : "open"), $"A ticket with another way {more}: {land.Ticket} {land}");
        }
    }

    /// <summary>They flee, but they have to be somewhere soon.</summary>
    private static void RoofInTime(string root)
    {
        // Both ways out of the fire are a bit dangerous, too. Only the worse one gets them to the job in time.
        foreach (int wait in new[] { 20, 100 })
        {
            using var land = new Land(Path.Combine(root, $"flee-{wait}.sim"), Slow, "") { Danger = "home" };
            land.Learn("hall", "attic", "lane");
            land.Report(5, 300);
            land.Also(2, "hall");
            Require(land.Game.ReportHazard(new("ice", "site", 1, "ice", land.Now, land.Until, 1, "watch", ["lane"])), "Setup: ice.");
            land.Commit("job", 80, "attic", ticks: 5, wait: wait);
            land.To(land.From + wait + 8);
            Require(land.First == (wait == 20 ? "hall" : "lane") && land.Log.First(e => e.Kind == "arrived").Tick <= land.From + (wait == 20 ? 2 : 21) && land.Done("job") != null, $"Out of the fire, job in {wait}: {land}");
        }
        // A storm. They've never seen the attic, so it may have a roof. They have to be back home soon.
        foreach (int wait in new[] { 15, 200 })
        {
            using var land = new Land(Path.Combine(root, $"flee-look-{wait}.sim"), Slow, "") { Danger = "hall" };
            land.Change("shelter", "lane");
            land.Learn("hall", "lane");
            land.Report(3, 600);
            Require(land.Game.ReportHazard(new("ice", "site", 1, "ice", land.Now, land.Until, 1, "watch", ["lane"])), "Setup: ice.");
            Require(land.Game.ReportHazard(new("storm", "global", 3, "storm", land.Now, land.Until, 1, "sky")), "Setup: a storm.");
            land.Commit("back", 90, "home", ticks: 5, wait: wait);
            land.To(land.From + wait + 6);
            Require(land.First == (wait == 15 ? "hall" : "lane") && land.Did("arrived", "attic") && land.Done("back") != null, $"Looking for a roof, back in {wait}: {land}");
        }
    }

    /// <summary>What they do before something later, and how they get from one to the other.</summary>
    private static void StillInTime(string root)
    {
        // The workshop is just around the corner, and to the mill it's through the hall from there, too. That's no worse than from home.
        using (var land = new Land(Path.Combine(root, "later-no-worse.sim"), "home-shop:1 shop-hall:1 hall-mill:1 home-hall:1", ""))
        {
            land.Learn("shop", "hall", "mill");
            land.Report(1, 100);
            land.Commit("small", 1, "shop");
            land.Commit("big", 50, "mill", ticks: 5, wait: 20);
            land.To(land.From + 26);
            Require(land.Done("small") is { } && land.Done("big") != null && land.First == "shop", $"No worse from there: {land}");
        }
        // They have to leave for the attic before it opens, and later be back home for something that's worth more. The safe way back is too long.
        using (var land = new Land(Path.Combine(root, "later-both.sim"), Slow, ""))
        {
            land.Learn("hall", "attic", "lane");
            land.Report(1, 200);
            land.Commit("job", 30, "attic", ticks: 3, wait: 10);
            land.Commit("back", 90, "home", ticks: 5, wait: 30);
            land.To(land.From + 36);
            Require(land.Done("job") != null && land.Done("back") != null, $"First the attic, then home: {land}");
        }
        // They look for a meal, or for a toy that somebody wants them to play with. There's one behind the hall, and they'll be back in time.
        foreach (string what in new[] { "meal", "toy" })
        {
            using var land = new Land(Path.Combine(root, $"later-look-{what}.sim"), Row, more: "toy-attic");
            land.Learn("hall");
            land.Report(1, 200);
            if (what == "meal") land.Lose("food", 60);
            else
            {
                land.Game.AddNeed(new(Me, "joy", 90));
                Require(land.Game.SetCommitment(new(Me, "play", "guild", 1, "play", land.Now, land.Now + 100, 30)), "Setup: play.");
            }
            land.Commit("back", 90, "home", ticks: 5, wait: 20);
            land.To(land.From + 26);
            Require(land.Did("act", "attic") && land.Done("back") != null && land.Log.First(e => e.Kind == "arrived" && e.SiteId == "attic").Tick < land.From + 20, $"Looking for a {what} first: {land}");
        }
        // They're done in the attic and have to be at the mill later. From home they'd take the long safe way there, and it's too late for that already.
        foreach (int wait in new[] { 50, 400 })
        {
            using var land = new Land(Path.Combine(root, $"later-home-{wait}.sim"), "attic-home:1 attic-hall:2 home-hall:2 hall-mill:1 home-lane:50 lane-mill:50", "");
            land.Learn("attic", "hall", "mill", "lane");
            land.Errand("attic");
            land.Report(1, 1_000);
            land.Commit("job", 50, "mill", ticks: 5, wait: wait);
            land.To(land.From + wait - 10);
            Require(land.Did("arrived", "home") == (wait == 400), $"Home before the mill, {wait}: {land}");
            land.To(land.From + wait + 6);
            Require(land.Done("job") != null, $"To the mill, {wait}: {land}");
        }
        // From here it's safe to the mill, from home it isn't. The long way around from home doesn't change that.
        foreach (int severity in new[] { 0, 1 })
        {
            using var land = new Land(Path.Combine(root, $"later-home-worse-{severity}.sim"), "attic>home:1 home>attic:300 attic>yard:3 yard>mill:1 home-hall:2 hall-mill:1", "");
            land.Learn("hall", "mill", "attic", "yard");
            land.Commit("errand", 50, "attic");
            for (int i = 0; i < 400 && land.Mind is not { Place: "attic", Step.ActionId: "work" }; i++) land.To(land.Now + 1);
            land.Log.Clear();
            if (severity > 0) land.Report(severity, 1_000);
            land.Commit("job", 50, "mill", ticks: 5, wait: 500);
            land.To(land.Now + 60);
            Require(land.Did("arrived", "home") == (severity == 0), $"Home, where it's worse to the mill, severity {severity}: {land}");
        }
    }

    /// <summary>Leads and rights when there's more than one way.</summary>
    private static void LeadsAndRights(string root)
    {
        // The safe way takes too long and the other one isn't worth it. So it isn't the time that keeps them from it.
        using (var land = new Land(Path.Combine(root, "lead-why.sim"), Slow, ""))
        {
            land.Learn("hall", "lane");
            land.Report(100, 200);
            land.Commit("job", 50, "attic", lead: true, ticks: 30);
            land.To(land.From + 3);
            Require(land.First == null && land.Mind.Choice?.Reason != "leadInfeasible", $"Why they don't follow it: {land.Mind.Choice} {land}");
        }
        // What they are told to do at the workshop can wait. There's no way back from there to the mine that they would take in time.
        using (var land = new Land(Path.Combine(root, "lead-detour.sim"), "home>shop:1 shop-hall:1 hall-mine:1 shop-lane:125 lane-mine:125 home-mine:5", "", execution: "host"))
        {
            land.Learn("mine", "hall", "shop", "lane");
            land.Report(1, 600);
            land.Commit("job", 2, "mine", lead: true, ticks: 5, wait: 100);
            land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            land.Game.ReportFacility(new(Me, "shop", "guild", 1, land.Now, true, true, []));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "torn", "mending", 1, "whole", "shop", "guild", land.Now + 4_000, Importance: 1));
            land.To(land.From + 106);
            Require(land.Done("job") != null && land.Entered == 0, $"The mine first: {land} {land.Mind.Choice}");
            land.To(land.From + 120);
            Require(land.Did("deliver", "shop"), $"Then the workshop: {land}");
        }
        // They may only work at the stall for a while, and need the coins for a meal. If the hall isn't worth it, the lane doesn't help: they'd be too late.
        foreach (var (ticks, severity) in new[] { (30, 1), (300, 1), (30, 30) })
        {
            using var land = new Land(Path.Combine(root, $"right-pair-{ticks}-{severity}.sim"), "home-hall:1 hall-shop:1 home-lane:20 lane-shop:20 shop-attic:1", "", more: "stall-shop counter-attic");
            land.Game.DefineAction(new("trade", 1, "stall", 1, 1, [new("coin", 6)]) { AgreementOnly = true });
            foreach (string who in new[] { "bob", "board" }) land.Game.BindActor(new(who, who, who == "bob" ? "person" : "institution"));
            land.Game.AddNeed(new("bob", "pay", 100));
            land.Game.EnrollActor(new("bob", "attic"));
            land.Learn("hall", "shop", "lane", "attic");
            foreach (var goal in land.Mind.Goals!) land.Game.SetCommitment(goal.Rule with { Revision = 2, Active = false });
            land.Game.AddNeed(new(Me, "coin", 1));
            land.Report(severity, 600);
            long now = land.Now;
            Require(land.Game.ReportEntitlement(new("danger", "room", "board", 1, now, now + ticks, true, Exclusive: false, SiteId: "shop", TargetId: "stall-shop")), "Setup: a key.");
            Require(land.Game.SubmitOffer(new("use", 1, Me, "bob", "board", now + 3, [new("t") { Rights = [new("r", "room", now, now + ticks, Exclusive: false, ActionId: "trade", Version: 1, TargetId: "stall-shop")], ValidUntil = now + ticks }])), "Setup: an offer.");
            var answer = land.Game.ConsiderOffer(new("use", 1, Me, "board"));
            Require(answer.Decision == "accept" && land.Game.AuthorizeOffer(new("use", 1, Me, "board", "t", answer.Token!, true)), $"Setup: {answer.Decision} {answer.Reason}");
            land.Lose("food", 60);
            land.To(now + ticks + 60);
            Require(severity == 30 ? land.First == null : land.First == (ticks == 30 ? "hall" : "lane") && land.Did("act", "attic"), $"First the stall, for {ticks} ticks, then the meal, severity {severity}: {land}");
        }
        // A small meal is behind the hall, or on a way that's worth it. It doesn't help much, but it's something they know. So they rest first, get it then, and don't look around.
        using (var land = new Land(Path.Combine(root, "covered.sim"), "home-hall:1 hall-attic:1 home-bog:1 bog-moor:1 moor-attic:1 home-yard:1", "", more: "leaf-attic sofa-home"))
        {
            land.Game.DefineAction(new("nibble", 1, "leaf", 1, 1, [new("food", 5)]));
            land.Game.DefineAction(new("sit", 1, "sofa", 1, 1, [new("rest", 10)]));
            land.Learn("hall", "attic", "bog", "moor");
            land.Game.AddNeed(new(Me, "rest", 0));
            land.Lose("food", 60);
            land.Report(3, 60);
            land.Also(2, "bog", "moor");
            land.To(land.Until - 1);
            Require(land.First == "bog", $"They know where there's something to eat: {land}");
        }
    }

    /// <summary>Goals look several steps ahead.</summary>
    private static void GoalWays(string root)
    {
        // First they earn something, then they buy a meal. Earning alone is worth nothing. By the lane it takes too long if there isn't much time,
        // for the stall already or only for the meal.
        foreach (int ticks in new[] { 30, 42, 300 })
        {
            using var land = new Land(Path.Combine(root, $"goal-ahead-{ticks}.sim"), "home-hall:1 hall-shop:1 home-lane:20 lane-shop:20 shop-attic:1", "", more: "stall-shop counter-attic");
            land.Learn("hall", "shop", "attic", "lane");
            land.Report(1, 600);
            land.Game.AddNeed(new(Me, "coin", 5));
            land.Lose("food", 60);
            Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + ticks) { Rivals = [new("pay", land.Now + ticks)] }), "Setup: a goal.");
            land.To(land.Now + 60);
            Require(land.First == (ticks < 300 ? "hall" : "lane") && land.Did("act", "attic"), $"A goal in two steps, {ticks} ticks: {land}");
        }
        // The hall isn't worth it. The bog takes just as long. It's dangerous in two places there, but only a bit.
        using (var land = new Land(Path.Combine(root, "goal-as-long.sim"), "home-hall:2 hall-attic:1 home-bog:1 bog-moor:1 moor-attic:1", "", more: "toy-attic"))
        {
            land.Learn("hall", "attic", "bog", "moor");
            land.Report(3, 600);
            land.Also(2, "bog", "moor");
            land.Game.AddNeed(new(Me, "joy", 78));
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 3_000, 1) { Rivals = [new("pay", land.Now + 3_000)] }), "Setup: a goal.");
            land.To(land.Now + 60);
            Require(land.First == "bog" && land.Did("act", "attic"), $"A goal with two ways that take equally long: {land}");
        }
        // In the yard they start thinking again, one idea at a time. They still go on, although the hall, the way they like best from there, isn't worth it.
        using (var land = new Land(Path.Combine(root, "goal-trip-other.sim"), "home-yard:1 yard-hall:1 hall-attic:1 yard-bog:1 bog-moor:1 moor-attic:1", "", more: "toy-attic"))
        {
            land.Learn("yard", "hall", "attic", "bog", "moor");
            land.Report(3, 600);
            land.Also(2, "bog", "moor", "yard");
            land.Game.AddNeed(new(Me, "joy", 78));
            Require(land.Game.SetAmbition(new(Me, "joy", 1, land.Now + 3_000, 1, Depth: 3, Budget: 1) { Rivals = [new("pay", land.Now + 3_000)] }), "Setup: a goal.");
            land.To(land.Now + 200);
            Require(land.Log.Where(e => e.Kind == "arrived").Take(4).Select(e => e.SiteId).SequenceEqual(["yard", "bog", "moor", "attic"]), $"Slowly along the other way: {land}");
        }
        // The toy takes so long that they would starve. The safe way to a meal takes longer than that, too.
        using (var land = new Land(Path.Combine(root, "goal-urgent.sim"), Slow + " home-yard:35", decay: 1, more: "toy-yard"))
        {
            land.Learn("hall", "attic", "yard", "lane");
            land.Report(1, 600);
            if (land.Level("food") > 30) land.Lose("food", land.Level("food") - 30);
            Goal(land, 0);
            land.To(land.Now + 60);
            Require(land.First == "hall" && land.Did("act", "attic"), $"A meal before the toy: {land}");
        }
    }

    /// <summary>Work that has to be finished by a certain time.</summary>
    private static void OrderWays(string root)
    {
        // The mill is so far away that nobody can finish it in time. So there's no hurry with the first step.
        using (var land = new Land(Path.Combine(root, "work-too-late.sim"), Slow + " attic-mill:300", execution: "host"))
        {
            land.Learn("hall", "lane", "attic");
            land.Report(1, 900);
            land.Game.DefineProcedure(new("coats", 1, [new("cut", "raw", "cut", 2), new("sew", "cut", "whole", 2)]));
            foreach (string desk in new[] { "attic", "mill" }) land.Game.ReportFacility(new(Me, desk, "guild", 1, land.Now, true, true, [desk]));
            land.Game.DefineProcedure(new("coats", 2, [new("cut", "raw", "cut", 2, "attic"), new("sew", "cut", "whole", 2, "mill")]));
            land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "coats", 2, "whole", "mill", "guild", land.Now + 200, Importance: 50));
            land.To(land.Now + 60);
            Require(land.Did("operate", "attic") && land.Entered == 0, $"They can't finish it either way: {land}");
        }
        // The coat is in the attic. They can fetch it by the lane in time, but then it's too late to bring it to the depot.
        foreach (int ticks in new[] { 60, 300 })
        {
            using var land = new Land(Path.Combine(root, $"fetch-{ticks}.sim"), Slow + " attic-depot:25", execution: "host");
            land.Learn("hall", "attic", "lane", "depot");
            land.Report(1, 900);
            LeftBehind(land, "attic", "depot", ticks, [new("sew", "torn", "whole", 2)]);
            land.Game.ReportFacility(new(Me, "depot", "guild", 1, land.Now, true, true, []));
            Ready(land);
            land.To(land.Now + ticks + 5);
            Require(land.Did("deliver", "depot") && land.First == (ticks == 60 ? "hall" : "lane"), $"Fetch it and bring it, {ticks} ticks: {land.Ticket} {land.Mind.Choice} {land}");
        }
        // The coat isn't worth the hall, and by the lane it takes too long. Then they don't take the ticket.
        foreach (int ticks in new[] { 100, 1_000 })
        {
            using var land = new Land(Path.Combine(root, $"fetch-not-{ticks}.sim"), Short + " home-lane:125 lane-attic:125", execution: "host");
            land.Learn("hall", "attic", "lane");
            land.Report(1, 2_000);
            LeftBehind(land, "attic", "attic", ticks, importance: 1);
            land.To(land.Now + 2);
            Require(land.Ticket == (ticks == 100 ? "open" : "claimed"), $"A coat to fetch in {ticks} ticks: {land.Ticket}");
        }
    }

    /// <summary>They have taken the ticket, and the coat is there for them.</summary>
    private static void Ready(Land w)
    {
        w.To(w.Now + 1);
        Require(w.Ticket == "claimed", $"Setup: they take it. {w.Ticket}");
        w.Game.ReportPickup(new("coat-order", Me, "coat", 1, "torn", "attic", "guild", w.Game.OrderStatus(new("coat-order")).Assignment, 1, 1, w.Now, 1, "ready"));
    }
}
