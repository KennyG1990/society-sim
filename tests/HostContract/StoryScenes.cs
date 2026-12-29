#nullable enable
using System.Text.Json.Nodes;
using SocietySim.Hosting;

// Steps that only make sense together, such as an order for something that somebody knows how to make. They look at the world as it is.
internal sealed partial class StoryWriter
{
    private Step? Scene(StoryGame game) => One(scenes)(game);
    private Func<StoryGame, Step?>[] scenes = [];

    private void Scenes()
    {
        bool Has(string module) => Manifest.Enable.Contains(module);
        var list = new List<Func<StoryGame, Step?>>();
        void Add(int often, Func<StoryGame, Step?> scene) => list.AddRange(Enumerable.Repeat(scene, often));
        if (Has("behavior"))
        {
            Add(3, Plans);
            Add(2, Shows);
            Add(2, Orders);
            Add(1, _ => Danger());
            Add(1, _ => Hungrier());
            Add(2, Deals);
            Add(2, WorkOn);
            Add(2, Lends);
            Add(3, Projects);
            if (execution == "mixed") Add(3, Hands);
            if (Has("deliberation")) Add(5, Dreams);
        }
        if (Has("social")) Add(8, Talks);
        if (Has("institutions")) Add(6, Councils);
        if (Has("workday")) Add(3, Shifts);
        if (Ops.Contains("recordHousehold")) Add(2, Homes);
        if (Has("commerce")) Add(8, Trades);
        if (Has("network")) Add(6, Caravans);
        if (Has("skills")) Add(5, Crews);
        if (Has("markets")) Add(6, Markets);
        if (Has("identity")) Add(1, Life);
        if (Has("memory")) Add(Has("affect") ? 4 : 2, _ => Feels());
        if (Ops.Contains("recordContest") || Ops.Contains("recordEncounter")) Add(1, _ => Games());
        scenes = [.. list];
    }

    private Step At<T>(string op, T data, int later = 0)
    {
        var step = Step.Of(op, data);
        step.Data["tick"] = When(later);
        if (step.Data.ContainsKey("revision")) step.Data["revision"] = Next(step.Data, op);
        return step;
    }

    // Between one and all of them, or a few more. A made-up trade can have as many as there are numbers.
    private int Some(int all, int more = 0) => dice.Next(1, Math.Min(all, 1_000_000) + more + 1);

    private static T? Peek<T>(Func<T> look) where T : class => StoryGame.Peek(look);

    private Mind? MindOf(StoryGame game, string who) => Peek(() => game.Session.ReadAutonomy(new(who)))?.Actor;

    // A group has a plan. The game says how the project went that it has chosen, offers something again or something new, or counts what there is.
    private Step? Projects(StoryGame game)
    {
        string group = One(Words["affiliationId"]);
        if (Peek(() => game.Session.GroupPlanStatus(new(group))) is not { } plan) return null;
        if (plan.Projects.FirstOrDefault(p => p.ProjectId == plan.Choice) is { } chosen && Often(80))
            return At("reportProject", new ProjectReport(group, chosen.ProjectId, chosen.Revision, 0, One(Words["reportProject.outcome"])) { Reason = Often(30) ? "rain" : null }) is var step && (step.Data["revision"] = chosen.Revision) != null ? step : null;
        if (plan.Lacks.Length > 0 && Often(40))
        {
            string id = One(Words["offerProject.projectId"]);
            return Step.Of("offerProject", ByThemselves(new ProjectOffer(group, id, (plan.Projects.FirstOrDefault(p => p.ProjectId == id)?.Revision ?? 0) + 1, [One(plan.Lacks).LackId]) { Effort = Often(30) ? dice.Next(0, 60) : null }));
        }
        return With("reviseHabitat", new { kind = "measure", siteId = One(places), other = One(Words["attribute"]), value = dice.Next(0, 4) });
    }

    // Often the members can do the work by themselves.
    private ProjectOffer ByThemselves(ProjectOffer offer)
    {
        var fits = works.SelectMany(w => wares.Where(x => x.Good == w.Good).Select(x => (w.Action, x.Target))).ToArray();
        if (fits.Length == 0 || !Often(70)) return offer;
        var (action, target) = One(fits);
        return offer with { ActionId = action, TargetId = target, Within = dice.Next(4, 40), Most = Often(20) ? dice.Next(1, 4) : null, Family = Often(50) ? "trade" : null };
    }

    // Somebody has to do something somewhere in a while.
    private Step? Plans(StoryGame game)
    {
        string who = One(people);
        if (MindOf(game, who) is not { } mind || used.GetValueOrDefault("target") is not { Count: > 0 } targets) return null;
        // Most things have to be done soon. Some take their time and come up again and again.
        int start = dice.Next(0, 15), length = Often(70) ? dice.Next(1, 20) : dice.Next(20, 200);
        if (mind.Goals is { Length: > 0 } goals && Often(30))
        {
            var old = One(goals).Rule;
            return Goal(old with { Revision = old.Revision + 1, Active = Often(50), Importance = dice.Next(1, 101) }, start, length);
        }
        return Goal(new(who, Name("goal"), "guild", 1, One(actions), 0, 0, dice.Next(1, 101), One(targets), Often(20) ? length + dice.Next(1, 30) : 0), start, length);

        Step Goal(Commitment rule, int from, int ticks)
        {
            var step = Step.Of("setCommitment", rule);
            (step.Data["start"], step.Data["end"]) = (When(from), When(from + ticks));
            return step;
        }
    }

    // Somebody wants something for themselves, on top of what they need.
    private Step? Dreams(StoryGame game)
    {
        string who = One(people);
        if (MindOf(game, who) == null) return null;
        // Everybody has one thing they dream of, so each change is the next revision of the same goal.
        var step = Step.Of("setAmbition", new Ambition(who, needs[Array.IndexOf(people, who) % needs.Length], 0, 0, dice.Next(1, 11), dice.Next(3, 7), One([1, 8, 128, 512])));
        step.Data["revision"] = Next(step.Data, step.Op);
        step.Data["deadline"] = When(dice.Next(20, 2_000));
        if (Often(50)) step.Data["rivals"] = new JsonArray(new JsonObject { ["needId"] = One(needs), ["deadline"] = step.Data["deadline"]!.DeepClone() });
        return step;
    }

    // Somebody tells them where to find what they need for that.
    private Step? Shows(StoryGame game)
    {
        string who = One(people);
        if (MindOf(game, who)?.Goals is not { Length: > 0 } goals) return null;
        var goal = One(goals).Rule;
        var step = At("reportDirection", new DirectionReport(who, goal.GoalId, goal.Revision, 0, 0, 0,
            One(places), goal.TargetId ?? "none", "guild", Often(50) ? "observed" : "reported", Often(90)));
        step.Data["until"] = When(dice.Next(5, 60));
        return step;
    }

    private Step? Orders(StoryGame game)
    {
        string who = One(people), place = One(places);
        if (procedures.Count == 0 || Often(10))
        {
            string made = Name("procedure");
            procedures.Add(made);
            int takes = dice.Next(1, 6);
            return Step.Of("defineProcedure", new Procedure(made, 1, [new("cut", "raw", "cut", takes, Tool: Often(20) ? "saw" : null), new("sew", "cut", "done", dice.Next(1, 4))]));
        }
        if (Often(50)) return At("reportFacility", new FacilityReport(who, place, "guild", 0, 0, Often(80), Often(80), Often(70) ? ["saw"] : []));
        string id = Name("order");
        orders.Add((id, who));
        var step = Step.Of("openOrder", new WorkOrder(id, who, Name("subject"), dice.Next(1, 4), "raw", One(procedures), 1, "done", place, "guild", 0, dice.Next(1, 101)));
        step.Data["deadline"] = When(dice.Next(10, 120));
        return step;
    }

    private readonly List<string> procedures = [];
    private readonly List<(string Id, string Who)> orders = [];

    // One person offers another to do something for them, and they answer.
    private Step? Deals(StoryGame game)
    {
        var fits = duties.SelectMany(d => wares.Where(w => w.Good == d.Good).Select(w => (d.Action, w.Target))).ToArray();
        if (fits.Length == 0) return null;
        if (offers.Count > 0 && Often(70))
        {
            var (name, from, to) = One(offers);
            var known = new ProposalRef(name, 1, to, "guild");
            if (Often(10)) return Step.Of("withdrawOffer", known with { ActorId = from });
            if (Often(10)) return Step.Of("offerStatus", known with { ActorId = One([from, to]) });
            if (Often(15)) return At("withdrawAgreement", new AgreementWithdrawal(Manifest.World, name, 1, One([from, to]), "guild", One([from, to]), 0, "another plan")) is var end && end.Data.Remove("revision") && end.Data.TryAdd("revision", 1) ? end : null;
            if (Peek(() => game.Session.ConsiderOffer(known)) is { TermId: { } term, Token: { } token } && Often(80)) return Step.Of("authorizeOffer", new Endorsement(name, 1, to, "guild", term, token, Often(85)));
            return Step.Of("considerOffer", known);
        }
        string id = Name("proposal"), who = One(people), other = One(people);
        var deal = One(fits);
        offers.Add((id, who, other));
        var step = Step.Of("submitOffer", new Proposal(id, 1, who, other, "guild", 0, [new(Name("term"), deal.Action, 1, deal.Target)]));
        int start = dice.Next(3, 20);
        step.Data["expires"] = When(dice.Next(2, start + 1));
        (step.Data["terms"]![0]!["start"], step.Data["terms"]![0]!["end"]) = (When(start), When(start + dice.Next(3, 30)));
        return step;
    }

    private readonly List<(string Id, string From, string To)> offers = [];
    private readonly List<(string Action, string Good)> duties = [], works = [];
    private readonly List<(string Target, string Good)> wares = [];

    // What the game may do with an order that's open.
    private Step? WorkOn(StoryGame game)
    {
        if (orders.Count == 0) return null;
        var (id, who) = One(orders);
        if (Peek(() => game.Session.OrderStatus(new(id))) is not { } one) return null;
        string op = One(["orderStatus", "orderFact", "updateOrderEndpoints", "reportPassiveChange", "reportPickup", "depositOrder", "transferOrder", "returnOrder", "checkpointOperation", "continueOperation", "cancelOperation"]);
        return With(op, new { orderId = id, actorId = one.Holder ?? who });
    }

    // A few people found a group, give it an account and then do something for each other.
    private Step? Councils(StoryGame game)
    {
        if (groups.Count == 0 || Often(4))
        {
            string made = Name("group"), first = One(people);
            groups.Add((made, first, One(places), Name("account")));
            return At("recordSocial", new SocialEvent(Name("event"), 0, first, "found", Subject: made));
        }
        var (group, founder, site, account) = One(groups);
        string who = One(people), other = One(people);
        int kind = dice.Next(12);
        if (kind < 2) return At("recordSocial", new SocialEvent(Name("event"), 0, who, "join", Subject: group));
        if (kind == 2) return At("recordSocial", new SocialEvent(Name("event"), 0, who, "support", founder, Subject: group));
        if (kind == 3) return Step.Of("openAccount", new OpeningBalance(account, "coin", 0));
        if (kind == 4) return Step.Of("institutionStatus", new CivicQuery(group, who));
        CivicAct Act(string what, string by) => new(Name("event"), 0, group, by, what);
        if (kind == 5) return At("govern", Act("charter", founder) with { Site = site, Account = account });
        var services = Peek(() => game.Session.ReadInstitution(new(group, founder)))?.Services;
        return At("govern", kind switch
        {
            6 => Act("volunteer", who),
            7 => Act("contribute", who) with { Amount = dice.Next(1, 50) },
            8 => Act("serve", founder) with { Site = site, Other = who, Reference = other, Amount = dice.Next(1, 10), Service = "care" },
            9 when services is { Length: > 0 } && One(services) is var had => Act("review", had.Recipient) with { Other = had.Leader, Reference = had.Id },
            10 => Act(One(["dependent", "mature"]), founder) with { Other = other },
            _ => Act(One(["resign", "dissolve", "openFacility", "defineUtility", "zoneMarket", "appropriate"]), founder) with { Site = site, UtilityId = Often(50) ? Name("utility") : null, FacilityId = Often(50) ? Name("facility") : null, Amount = dice.Next(0, 20) }
        });
    }

    private readonly List<(string Id, string Founder, string Site, string Account)> groups = [];

    // People live somewhere and carry goods to and fro for a wage.
    private Step? Shifts(StoryGame game)
    {
        if (Peek(() => game.Session.ReadWorkday()) is not { } day)
        {
            if (places.Length < 2) return null;
            string from = One(places), to = One([.. places.Where(p => p != from)]);
            return Step.Of("setupWorkday", new WorkdaySetup([.. people.Skip(1).Select(p => new WorkResident(p, from, p))],
                [new(Name("route"), from, to, One(goods), people[0], dice.Next(1, 20), dice.Next(1, 5), dice.Next(1, 4), dice.Next(1, 4), dice.Next(1, 6), dice.Next(0, 10))]));
        }
        if (Often(60)) return Step.Of("advanceWorkday", new WorkdayAdvance(day.Tick + dice.Next(1, 10), dice.Next(1, 40)));
        return With(One(["controlHaul", "consumeStock", "setWorkRoad", "transferWorkdayStock", "workdayStatus"]), new { });
    }

    // People live together, and look after those who can't do it themselves.
    private Step Homes(StoryGame game)
    {
        string[] homes = [.. used.GetValueOrDefault("household") ?? []];
        string kind = homes.Length > 0 && Often(80) ? One(["join", "join", "leave", "relocate", "coverCare", "coverCare", "releaseCare", "missCare", "dissolve"]) : "form", who = One(people), other = One(people);
        var e = new HouseholdEvent(Name("event"), 0, kind == "form" ? Name("household") : One(homes), kind);
        var step = At("recordHousehold", kind switch
        {
            "form" or "relocate" => e with { ActorId = who, Site = One(places) },
            "join" or "leave" => e with { ActorId = who },
            "coverCare" or "releaseCare" => e with { DependentId = who, CaregiverId = other },
            "missCare" => e with { DependentId = who },
            _ => e
        });
        if (kind == "coverCare") step.Data["untilTick"] = When(dice.Next(1, 30));
        return step;
    }

    // Somebody lends somebody at the same place a tool, and wants it back.
    private Step? Lends(StoryGame game)
    {
        if (tools.Count > 0 && Often(60))
            return With(One(["handoffAsset", "returnAsset", "reportAssetState", "updateAssetReturn", "assetStatus"]) is var op && Ops.Contains(op) ? op : "borrowAsset", new { assetId = One(tools) });
        string who = One(people);
        if (MindOf(game, who) is not { Step: null, Waiting: false } mind) return null;
        string owner = One([.. people.Where(p => p != who && (Often(20) || MindOf(game, p)?.Place == mind.Place)).DefaultIfEmpty(people[0])]);
        tools.Add(Name("asset"));
        var step = At("borrowAsset", new AssetBorrow(tools[^1], "tool", owner, owner, who, "guild", Name("event"), 0, mind.Place, "good", 0, [new(One(places))], [owner], Importance: dice.Next(1, 101), Revision: mind.Owner?.Revision,
            SessionId: execution == "mixed" ? "@session" : null));
        step.Data["dueTick"] = When(dice.Next(1, 40));
        return step;
    }

    private readonly List<string> tools = [];

    // The game takes a person over, or gives them back.
    private Step? Hands(StoryGame game)
    {
        string who = One(people);
        if (Peek(() => game.Session.ReadExecution(new(who))) is not { Revision: { } revision, Turns: { } turns } view) return null;
        var step = Step.Of("setExecutor", new ExecutorChange("@session", who, view.Executor == "host" ? "sim" : "host", revision + 1, view.Batch, turns));
        step.Data["batch"] = "@lastbatch";
        return step;
    }

    private Step Danger()
    {
        bool known = Often(30) && used.ContainsKey("danger");
        string id = known ? One(used["danger"]) : Name("danger");
        var step = At("reportHazard", new HazardReport(id, Often(80) ? "site" : "global", dice.Next(1, 101), One(["storm", "fire", "mud"]), 0, 0, "guild",
            [.. places.Where(_ => Often(40)).DefaultIfEmpty(places[0])], Often(85)));
        if ((string)step.Data["scope"]! == "global") step.Data.Remove("siteIds");
        return step;
    }

    private Step Hungrier() => At("reportNeedDelta", new NeedDelta(Manifest.World, Name("event"), One(people), One(needs), dice.Next(-60, 30), 0, "guild", "weather"));

    private Step? Talks(StoryGame game)
    {
        var (who, other) = Together(game);
        string id = Name("event");
        Step Say(SocialEvent e)
        {
            var step = At("recordSocial", e);
            if (e.Kind is "see" or "lie" && Often(50)) step.Data["until"] = When(dice.Next(1, 40));
            return step;
        }
        string about = Often(30) ? One(places) : One(people);
        if (Ops.Contains("setRelationRules"))
        {
            if (Often(15)) return At("recordTogether", new TogetherReport([who, .. people.Where(p => p != who && (p == other || Often(20)))]));
            if (Often(4)) return Say(new(id, 0, who, "bond", other) { Trust = Often(50) ? dice.Next(0, 101) : null, Affinity = dice.Next(-100, 101) });
            if (Often(2)) return Step.Of("setRelationRules", Fading(++relationRules));
        }
        if (standoffRules > 0)
        {
            string[] others = [.. people.Where(p => p != who && (p == other || Often(20)))];
            if (Often(20)) return At("recordStandoff", new StandoffReport(who, other, One(["gaveWay", "won", "lost"])) { Watching = Often(50) ? [.. others.Where(p => p != other)] : null });
            if (Often(5)) return Step.Of("weighStandoff", new StandoffQuery(who, [.. others.Select(p => new Opponent(p, dice.Next(-100, 101)))]));
            if (Often(2)) return Step.Of("setStandoffRules", Learning(++standoffRules));
        }
        int kind = dice.Next(10);
        if (kind < 3) return Say(new(id, 0, who, "see", Subject: about, Predicate: One(["state", "stock"]), Value: One(["low", "full", "open"]), Private: Often(35), Confidence: dice.Next(1, 101)));
        if (kind == 3) return Say(new(id, 0, who, "personality") { Personality = new(Honesty: dice.Next(0, 101)) });
        if (kind == 4) return Say(new(id, 0, who, "lie", other, about, One(["state", "stock"]), One(["low", "full", "open"]), Confidence: dice.Next(1, 101)));
        if (kind == 5) return Say(new(id, 0, who, One(["help", "promise", "deception"]), other));
        // Now and then they speak of something that only somebody else knows.
        if (Peek(() => game.Session.ReadSocial(new(Often(25) ? One(people) : who))) is not { Reports.Length: > 0 } view) return null;
        var report = One(view.Reports);
        return Say(kind switch
        {
            9 => new(id, 0, who, "withdraw", Reference: report.Origin),
            8 => new(id, 0, who, "expose", other, Reference: report.Origin),
            _ => new(id, 0, who, "tell", other, Reference: report.Origin)
        });
    }

    private int relationRules, standoffRules;

    private StandoffRules Learning(int revision) => new(revision)
    {
        Nerve = Often(50) ? "lively" : null, Learn = Often(50) ? dice.Next(1, 101) : null, Step = Often(50) ? dice.Next(0, 101) : null, Most = Often(50) ? dice.Next(0, 101) : null,
        Watch = Often(50) ? dice.Next(0, 101) : null, Fade = Often(80) ? dice.Next(1, 12) : null, FadeBoldness = Often(50) ? dice.Next(1, 12) : null
    };

    private RelationRules Fading(int revision) => new(revision)
    {
        Fade = Often(80) ? dice.Next(1, 12) : null, FadeTrust = Often(50) ? dice.Next(1, 12) : null,
        Together = Often(80) ? new(dice.Next(1, 30), dice.Next(1, 8), dice.Next(5, 101)) : null
    };

    // Mostly two people who are at the same place, because most of what people do with each other only works out like that.
    private (string Who, string Other) Together(StoryGame game)
    {
        if (Often(90))
        {
            string? At(string id) => Peek(() => game.Session.ReadAutonomy(new(id)))?.Actor is { } mind ? mind.Step is { } step && step.Destination != mind.Place ? null : mind.Place : "";
            var groups = people.Select(p => (Who: p, Place: At(p))).Where(p => p.Place != null).GroupBy(p => p.Place, p => p.Who, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.ToArray()).ToArray();
            if (groups.Length > 0)
            {
                string[] here = One(groups);
                string who = One(here);
                return (who, One([.. here.Where(p => p != who)]));
            }
        }
        return (One(people), One(people));
    }

    private Step? Trades(StoryGame game)
    {
        string who = One(people), other = One(people), id = Name("trade");
        Step Deal(Trade t, int? due = null)
        {
            var step = At("trade", t);
            if (due is { } later) step.Data["due"] = When(later);
            return step;
        }
        if (Peek(() => game.Session.ReadTrade()) is not { } book) return null;
        var lots = book.Lots.Where(l => l.Units > 0).OrderBy(l => l.Id, StringComparer.Ordinal).ToArray();
        int kind = dice.Next(14);
        if (lots.Length == 0 || kind < 2) return Deal(new(id, "stock", who, 0, Site: One(places), Good: One(goods), Units: dice.Next(1, 20)));
        var lot = One(lots);
        int units = Often(30) ? lot.Units : Some(lot.Units);
        switch (kind)
        {
            case 2 or 3: return Deal(new(id, "give", lot.Owner, 0, lot.Id, other, Units: units));
            case 4: return Deal(new(id, "consume", lot.Owner, 0, lot.Id, Units: units));
            case 5: return Deal(new(id, "produce", lot.Owner, 0, lot.Id, Good: One(goods), Units: Some(units), Waste: 0, Tool: Often(30) ? One(lots).Id : null));
            case 6 or 7: return Deal(new(id, "offer", lot.Owner, 0, lot.Id, Units: units, Price: dice.Next(1, 8)));
            case 8 or 9 when book.Offers.Any(o => o.Units > 0):
                var offer = One(book.Offers.Where(o => o.Units > 0).OrderBy(o => o.Id, StringComparer.Ordinal).ToArray());
                string good = lots.FirstOrDefault(l => l.Id == offer.LotId)?.Good ?? One(goods);
                return Deal(new(id, "buy", who, 0, Often(50) ? offer.Id : null, other, One(places), good, Some(offer.Units), offer.Price + dice.Next(0, 3), dice.Next(0, 3)), dice.Next(2, 20));
            case 10 or 11 when book.Orders.Length > 0:
                var order = One(book.Orders.OrderBy(o => o.Id, StringComparer.Ordinal).ToArray());
                if (!order.Picked && Often(35)) return Deal(new(id, "cancel", order.Buyer, 0, order.Id, Site: order.Site));
                return !order.Picked ? Deal(new(id, "pickup", order.Carrier, 0, order.Id, Site: order.Site))
                    : order.Site != order.Destination ? Deal(new(id, "move", order.Carrier, 0, order.Id, Site: Often(80) ? order.Destination : One(places)))
                    : Deal(new(id, "deliver", order.Carrier, 0, order.Id, Site: order.Site, Units: Often(60) ? order.Units : Some(order.Units)));
            case 12: return Deal(new(id, "inherit", who, 0, Other: other));
            default: return Deal(new(id, One(["loan", "equity", "wage", "tax"]), who, 0, Other: other, Price: dice.Next(1, 30)), dice.Next(1, 30));
        }
    }
}
