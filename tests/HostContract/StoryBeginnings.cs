#nullable enable
using SocietySim.Hosting;

// What's there from the start in the modules that a world has. Most of their commands are about something that has to be there first.
internal sealed partial class StoryWriter
{
    private IEnumerable<Step> Founding()
    {
        bool Has(string module) => Manifest.Enable.Contains(module);
        string[] Several(string kind, int most) => [.. Enumerable.Range(0, dice.Next(1, most + 1)).Select(_ => Name(kind))];
        if (Has("identity") && Often(50))
            foreach (string who in people)
                yield return At("recordLifecycle", new LifecycleEvent(Name("event"), 0, who, "seed", Stage: Often(80) ? "adult" : "elder", HomeSite: Often(50) ? One(places) : null));
        // Some like each other from the start, otherwise hardly anybody ever goes along with anybody.
        if (Has("social") && Often(60))
            foreach (string who in people)
                foreach (string other in people.Where(p => p != who && Often(40)))
                    yield return At("recordSocial", new SocialEvent(Name("event"), 0, who, "bond", other) { Affinity = dice.Next(-20, 101) });
        if (Has("memory")) yield return Sees();
        if (Ops.Contains("setCharacter")) foreach (string who in people.Where(_ => Often(70))) yield return Step.Of("setCharacter", new Character(who, 1) { Leanings = Often(50) ? new() { ["lively"] = dice.Next(-100, 101) } : null });
        if (Ops.Contains("setRelationRules") && Often(50)) yield return Step.Of("setRelationRules", Fading(++relationRules));
        if (Ops.Contains("setStandoffRules") && Often(50)) yield return Step.Of("setStandoffRules", Learning(++standoffRules));
        if (Ops.Contains("setGroupPlan") && Often(40))
        {
            string group = One(["north", "south"]), place = One(places);
            foreach (string what in new[] { "meals", "places" }.Where(_ => Often(80))) yield return With("reviseHabitat", new { kind = "measure", siteId = place, other = what, value = dice.Next(0, 8) });
            yield return With("setGroupPlan", new { affiliationId = group, siteId = place, lacks = new GroupLack[] { new("food", "meals", 90) { Each = 3, SafeEach = 1 }, new("rest", "places", 60) { Each = 1 } }, importance = Often(50) ? dice.Next(1, 100) : (int?)null, workers = Often(50) ? new GroupWorkers(dice.Next(1, 3), dice.Next(0, 101)) : null });
            yield return Step.Of("offerProject", ByThemselves(new(group, "gather", 1, ["food"])));
            yield return Step.Of("offerProject", ByThemselves(new(group, "build", 1, ["rest"])));
        }
        if (Has("institutions"))
            foreach (var step in Council()) yield return step;
        if (Has("regions"))
        {
            string[] regions = Several("region", 3);
            foreach (string region in regions) yield return With("defineRegion", new { regionId = region });
            foreach (string place in places.Where(_ => Often(60))) yield return With("bindRegionSite", new { regionId = One(regions), siteId = place, action = "bind" });
            for (int i = 1; i < regions.Length; i++) yield return With("defineRegionEdge", new { edgeId = Name("edge"), fromRegionId = regions[i - 1], toRegionId = regions[i] });
        }
        if (Has("supply"))
        {
            string[] nodes = Several("node", 3);
            for (int i = 0; i < nodes.Length; i++) yield return With("defineSupplyNode", new { nodeId = nodes[i], kind = i == 0 ? "source" : "relay", supplyKind = "food" });
            for (int i = 1; i < nodes.Length; i++) yield return With("defineSupplyEdge", new { edgeId = Name("edge"), fromNodeId = nodes[i - 1], toNodeId = nodes[i], supplyKind = "food" });
            yield return With("registerSupplyConsumer", new { consumerId = Name("consumer"), nodeId = nodes[^1], supplyKind = "food" });
        }
        if (Has("queues"))
        {
            yield return With("defineCapability", new { capabilityId = Name("capability") });
            foreach (string facility in Several("facility", 2)) yield return With("defineFacility", new { facilityId = facility, facilityKind = "smithy" });
            foreach (string recipe in Several("recipe", 2)) yield return With("defineQueueRecipe", new { recipeId = recipe, facilityKind = "smithy" });
        }
        if (Has("command"))
            foreach (string group in Several("group", 2))
            {
                string leader = One(people);
                yield return At("defineCommandGroup", new CommandGroupRequest(Name("event"), 0, group, leader, AffiliationId: Often(50) ? "north" : null,
                    Members: [.. people.Where(p => p == leader || Often(50)).Select(p => new CommandMemberSpec(p))]));
            }
        if (Has("coalitions"))
        {
            yield return At("formCoalition", new CoalitionFormRequest(Name("event"), 0, Name("coalition"), One(people), "guild"));
            yield return At("defineNorm", new NormRuleRequest(Name("event"), 0, Name("norm"), "conduct", 10, 8, 2, "Don't steal."));
        }
        if (Has("diplomacy")) yield return With("defineDiplomaticTreaty", new { treatyId = Name("treaty"), action = "establish", relation = "truce", memberAffiliations = new[] { "north", "south" } });
    }

    // A few people found a group with a treasury, and agree on who leads it.
    private IEnumerable<Step> Council()
    {
        string group = Name("group"), leader = people[0], site = One(places), account = Name("account");
        groups.Add((group, leader, site, account));
        Step Says(string who, string kind, string? other = null) => At("recordSocial", new SocialEvent(Name("event"), 0, who, kind, other, Subject: group));
        Step Does(string who, string what, CivicAct? more = null) => At("govern", (more ?? new("", 0, group, who, what)) with { EventId = Name("event") });
        yield return Says(leader, "found");
        foreach (string who in people.Skip(1).Where(_ => Often(80)))
        {
            yield return Says(who, "join");
            yield return Says(who, "support", leader);
        }
        yield return Step.Of("openAccount", new OpeningBalance(account, "coin", 0));
        yield return Does(leader, "charter", new("", 0, group, leader, "charter") { Site = site, Account = account });
        yield return Does(leader, "contribute", new("", 0, group, leader, "contribute") { Amount = dice.Next(1, 20), Reference = account });
        yield return Does(One(people), "volunteer");
    }

    private readonly List<(string Id, string[] Who)> seen = [];

    // A few people see something.
    private Step Sees()
    {
        string[] who = [.. people.Where(_ => Often(60)).DefaultIfEmpty(people[0]).Order(StringComparer.Ordinal)];
        seen.Add((Name("event"), who));
        return At("observe", new Observation(seen[^1].Id, 0, One(Sentences), who, Often(50) ? One(places) : null, Often(50) ? "accident" : null, Often(50) ? One(people) : null) { Weight = Often(30) ? dice.Next(1, 1_001) : null });
    }

    // What they saw does something to them, or they tell somebody officially.
    private Step Feels()
    {
        if (seen.Count == 0 || Often(30)) return Sees();
        var (id, who) = One(seen);
        string one = Often(90) ? One(who) : One(people);
        string op = One([.. new[] { "recordAffect", "supportAffect", "recordMoodCause", "reportFromMemory", "recall" }.Where(Ops.Contains)]);
        return op switch
        {
            "recordAffect" => At(op, new AffectEventRequest(Name("event"), 0, one, One(["bereavement", "insolvency", "betrayal", "hardship", "rescue", "recognition"]), id, Intensity: dice.Next(1, 4), Private: Often(20))),
            "supportAffect" => With(op, new { recipientId = one, supporterId = One(people), evidenceId = id }),
            "recordMoodCause" => With(op, new { actorId = one, evidenceId = id }),
            "reportFromMemory" => With(op, new { actorId = one, eventId = id }),
            _ => With(op, new { actorId = one })
        };
    }

    // Who's there, who comes and who goes.
    private Step Life(StoryGame game)
    {
        var all = Peek(() => game.Session.LifecycleStatus(new()))?.Actors ?? [];
        string who = One(people), id = Name("event");
        // Nobody can need care and work at the same time.
        if (all.Length == 0) return At("recordLifecycle", Often(30) ? new LifecycleEvent(id, 0, who, "seed", Stage: "adult", NeedsCare: true, CanWork: true) : new(id, 0, who, "seed", Stage: "adult"));
        var here = all.Where(a => a.Status == "active").ToArray();
        string? guardian = here.Where(a => !a.NeedsCare).Select(a => a.ActorId).DefaultIfEmpty(who).ElementAtOrDefault(0);
        if (here.Length > 0 && Often(80)) who = One(here).ActorId;
        return At("recordLifecycle", dice.Next(8) switch
        {
            0 => new(id, 0, who, "death", Reason: "illness"),
            1 => new(id, 0, who, "migrate", Reason: "work"),
            2 or 3 => new(id, 0, Name("person"), "birth", GuardianId: guardian),
            4 => new(id, 0, all.FirstOrDefault(a => a.Status == "migrated")?.ActorId ?? Name("person"), "arrive", Stage: "adult"),
            5 => new(id, 0, who, "stage", Stage: One(["adult", "elder"]), NeedsCare: Often(30), GuardianId: Often(30) ? guardian : null),
            6 => new(id, 0, who, "assignGuardian", GuardianId: One(people), NeedsCare: Often(50) ? true : null),
            _ => new LifecycleEvent(id, 0, who, "handoffCare", GuardianId: One(people))
        });
    }

    private Step Games() => dice.Next(2) == 0 && Ops.Contains("recordEncounter")
        ? With("recordEncounter", new { sides = new[] { new EncounterSideInput("north", "win", ParticipantActorIds: [people[0]]), new("south", "loss", ParticipantActorIds: [people[1]]) } })
        : At("recordContest", new ContestOutcome(Name("contest"), 0, "race", One(places), people, [One(people)], Witnesses: Often(30) ? people : null));
}
