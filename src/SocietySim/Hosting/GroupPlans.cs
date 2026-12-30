namespace SocietySim.Hosting;

/// <summary>Something that a group wants to have enough of. How much there is, is an attribute of the group's site.</summary>
/// <param name="Points">What it counts when all of it is missing.</param>
public sealed record GroupLack(string LackId, string Attribute, int Points)
{
    /// <summary>How much is enough: so much in any case, and so much more for each member.</summary>
    public int? Enough { get; init; }
    public int? Each { get; init; }
    /// <summary>With less than this, it comes before everything else until there's enough again.</summary>
    public int? Safe { get; init; }
    public int? SafeEach { get; init; }
    /// <summary>How many percent of the points a full leaning (100) of the whole group adds.</summary>
    public Dictionary<string, int>? Leanings { get; init; }
}

/// <summary>What a group wants to have enough of at its site.</summary>
public sealed record GroupPlan(string AffiliationId, int Revision, string SiteId, GroupLack[] Lacks)
{
    /// <summary>How many points better something else must be before they leave a project that they've begun. If it's null, they finish it first.</summary>
    public int? Stay { get; init; }
    /// <summary>How many of them work on a project that the members do themselves. If it's null, everybody who can.</summary>
    public GroupWorkers? Workers { get; init; }
    /// <summary>How important a share of the work is to them, from 1 to 100, like a commitment. 50 if it's null.</summary>
    public int? Importance { get; init; }
    /// <summary>The same for a project that closes a pressing lack.</summary>
    public int? PressingImportance { get; init; }
}

/// <param name="Least">So many in any case, if there are as many.</param>
/// <param name="Percent">So many of a hundred members.</param>
public sealed record GroupWorkers(int Least, int Percent);

/// <summary>Something that a group could do about what it lacks.</summary>
public sealed record ProjectOffer(string AffiliationId, string ProjectId, int Revision, string[] Closes)
{
    /// <summary>Points that it costs.</summary>
    public int? Effort { get; init; }
    /// <summary>What a member does for one share of the work, and where. If they're null, the game does the work.</summary>
    public string? ActionId { get; init; }
    public string? TargetId { get; init; }
    /// <summary>Each worker does one share in so many ticks.</summary>
    public int? Within { get; init; }
    /// <summary>No more than so many at once.</summary>
    public int? Most { get; init; }
    /// <summary>The kind of work. Whoever likes it is asked first.</summary>
    public string? Family { get; init; }
    /// <summary>The skill that helps with it. Whoever is good at it is asked first.</summary>
    public string? Skill { get; init; }
}

/// <param name="Outcome">done, failed or refused.</param>
public sealed record ProjectReport(string AffiliationId, string ProjectId, int Revision, long Tick, string Outcome)
{
    public string? Reason { get; init; }
}
public sealed record GroupPlanQuery(string AffiliationId);

/// <summary>Why a project that they've begun has to wait: a pressing lack, a better project, enough of everything it's for, or it isn't worth the effort any more.</summary>
/// <param name="Kind">lack, project, enough or effort.</param>
public sealed record GroupCause(string Kind, string? Id = null);

/// <param name="Have">What a member last saw. Null if nobody has seen any count.</param>
/// <param name="Points">What it counts right now.</param>
public sealed record GroupLackView(string LackId, int? Have, long Enough, long Points)
{
    public bool? Pressing { get; init; }
}

/// <param name="State">chosen, waiting, open, done, failed or refused.</param>
/// <param name="Score">What it would be worth now, with how such projects went before.</param>
public sealed record GroupProjectView(string ProjectId, int Revision, string State, long Score)
{
    /// <summary>Why it has to wait.</summary>
    public GroupCause? Because { get; init; }
    /// <summary>What the game said about the outcome.</summary>
    public string? Reason { get; init; }
    public int? Wins { get; init; }
    public int? Losses { get; init; }
    /// <summary>Who has a commitment to work on it.</summary>
    public string[]? Workers { get; init; }
}

/// <param name="Reasons">The lacks that speak most for the choice.</param>
public sealed record GroupPlanView(string AffiliationId, long Tick, int Members, string? Choice, PlaceReason[] Reasons, GroupLackView[] Lacks, GroupProjectView[] Projects);

/// <param name="Offer">The newest version of it.</param>
internal sealed record ProjectImage(ProjectOffer Offer)
{
    public bool? Begun { get; init; }
    /// <summary>They've put it aside for something else, although something that it closes was still missing, and there hasn't been enough since.</summary>
    public bool? Unfinished { get; init; }
    public GroupCause? Because { get; init; }
    public ProjectReport? Last { get; init; }
    public int? Wins { get; init; }
    public int? Losses { get; init; }
    public string[]? Workers { get; init; }
    /// <summary>If there were too few who could work: for whom that was found out. Nobody is asked again before the group has changed.</summary>
    public string? TooFew { get; init; }
    internal bool Over => Last?.Revision == Offer.Revision;
}

/// <summary>When somebody last looked, and how much there was. No count means that nobody measures it there.</summary>
internal sealed record SeenCount(long Tick)
{
    public int? Count { get; init; }
}

/// <param name="Counts">What members last saw at the site, only of what the plan names.</param>
/// <param name="Pressing">The lacks that were below what's safe and haven't been filled since.</param>
/// <param name="Current">The project that they're working on. Not any more once there's enough of what it's for.</param>
internal sealed record GroupImage(GroupPlan Plan)
{
    public Dictionary<string, SeenCount>? Counts { get; init; }
    public string[]? Pressing { get; init; }
    public string? Choice { get; init; }
    public string? Current { get; init; }
    public ProjectImage[]? Projects { get; init; }
}

public sealed partial class EngineSession
{
    public bool SetGroupPlan(GroupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        CheckForkMutation();
        return RecordApplied(Decisions.SetGroupPlan(plan, identities!), CurrentMaxTick(), "behavior", "setGroupPlan", siteId: plan.SiteId, subjectId: plan.AffiliationId);
    }

    public bool OfferProject(ProjectOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        CheckForkMutation();
        return RecordApplied(Decisions.OfferProject(offer, identities!), CurrentMaxTick(), "behavior", "offerProject", subjectId: offer.AffiliationId, referenceId: offer.ProjectId);
    }

    public bool ReportProject(ProjectReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        return RecordApplied(Decisions.ReportProject(report, identities!), report.Tick, "behavior", "reportProject", subjectId: report.AffiliationId, referenceId: report.ProjectId);
    }

    public GroupPlanView GroupPlanStatus(GroupPlanQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Decisions.GroupPlanStatus(query, identities!);
    }
}

internal sealed partial class Behavior
{
    private const int MaxLacks = 16, MaxTries = 1_000_000;
    private static readonly Limit GroupPlanLimit = new("groupPlans", 1_024);
    private static readonly Limit GroupProjectLimit = new("groupProjects", 64, "group");
    private readonly SortedDictionary<string, GroupImage> groups = new(StringComparer.Ordinal);
    /// <summary>The group has chosen something else, or nothing any more.</summary>
    internal Action<long, string, string, string?>? GroupDelta { get; set; }

    private static GroupPlan Checked(GroupPlan p)
    {
        ModuleCatalog.CheckId(p.AffiliationId, "affiliationId");
        ModuleCatalog.CheckId(p.SiteId, "siteId");
        ArgumentNullException.ThrowIfNull(p.Lacks);
        foreach (var l in p.Lacks)
        {
            ArgumentNullException.ThrowIfNull(l);
            ModuleCatalog.CheckId(l.LackId, "lackId");
            ModuleCatalog.CheckId(l.Attribute, "attribute");
            Require(l.Points is >= 1 and <= MaxPoints && new[] { l.Enough, l.Each, l.Safe, l.SafeEach }.All(n => !(n is < 0 or > MaxPoints)), $"A lack has 1 to {MaxPoints} points, and amounts from 0 to {MaxPoints}.");
            // Otherwise it could stay pressing for good although there's enough.
            Require((l.Safe ?? 0) <= (l.Enough ?? 0) && (l.SafeEach ?? 0) <= (l.Each ?? 0), "What's safe can't be more than what's enough.");
        }
        Require(p.Revision > 0 && !(p.Stay is < 0 or > MaxPoints) && p.Lacks.Length <= MaxLacks && p.Lacks.DistinctBy(l => l.LackId).Count() == p.Lacks.Length,
            $"A plan has a revision from 1, up to {MaxLacks} different lacks, and stay goes from 0 to {MaxPoints}.");
        Require(!(p.Importance is < 1 or > 100) && !(p.PressingImportance is < 1 or > 100) && p.Workers is not ({ Least: < 0 or > MaxPoints } or { Percent: < 0 or > 100 } or { Least: 0, Percent: 0 }),
            $"Work has an importance from 1 to 100, and either at least one worker or a percentage up to 100.");
        return p with { Lacks = [.. p.Lacks.OrderBy(l => l.LackId, StringComparer.Ordinal).Select(l => l with { Leanings = Levels(l.Leanings, MaxLeanings, 1_000, "effects of leanings") })] };
    }

    private ProjectOffer Checked(ProjectOffer o, bool saved = false)
    {
        ModuleCatalog.CheckId(o.AffiliationId, "affiliationId");
        ModuleCatalog.CheckId(o.ProjectId, "projectId");
        var closes = Names(o.Closes, MaxLacks, "lacks");
        Require(o.Revision > 0 && !(o.Effort is < 0 or > MaxPoints) && closes != null, $"A project has a revision from 1, an effort from 0 to {MaxPoints}, and at least one lack that it closes.");
        if (o.ActionId == null) Require(o.TargetId == null && o.Within == null && o.Most == null && o.Family == null && o.Skill == null, "How they work on a project needs an action.");
        else
        {
            var rule = actions.GetValueOrDefault(o.ActionId);
            Require(rule is { } && rule.AgreementOnly != true && rule.Discretionary != true, "Unknown action, or one that nobody can be asked to do.");
            Require(o.TargetId != null && targets.TryGetValue(o.TargetId, out var supply) && (saved || supply.Last.ResourceId == rule!.ResourceId), "Unknown target, or not one for this action.");
            // The action can have changed since the offer was made, so a save isn't measured against it.
            Require(o.Within >= (saved ? 1 : rule!.Duration) && o.Within <= MaxCost && !(o.Most is < 1 or > MaxPoints), $"A share is done within a time from what it takes to {MaxCost} ticks, and by at least one.");
            if (o.Family != null) ModuleCatalog.CheckId(o.Family, "family");
            if (o.Skill != null) ModuleCatalog.CheckId(o.Skill, "skill");
        }
        return o with { Closes = closes! };
    }

    private static void Check(ProjectReport r)
    {
        ModuleCatalog.CheckId(r.AffiliationId, "affiliationId");
        ModuleCatalog.CheckId(r.ProjectId, "projectId");
        if (r.Reason != null) ModuleCatalog.CheckId(r.Reason, "reason");
        Require(r.Revision > 0 && r.Tick >= 0 && r.Outcome is "done" or "failed" or "refused", "A project is done, failed or refused.");
    }

    // Somebody who has died, moved away or travels with a caravan doesn't count, and nobody sees through them what goes on at home.
    private bool CountsAtHome(string who) => !Gone(who) && NetworkTransit?.Invoke(who) != true;

    /// <summary>Who belongs to each group right now.</summary>
    private Dictionary<string, List<string>> Members(ActorIdentities ids)
    {
        var found = groups.Keys.ToDictionary(g => g, _ => new List<string>(), StringComparer.Ordinal);
        foreach (string who in ids.ActorIds)
            foreach (string group in ids.AffiliationsUnsafe(who)!)
                if (found.TryGetValue(group, out var all) && CountsAtHome(who)) all.Add(who);
        return found;
    }

    private GroupImage GroupOf(string id) => groups.GetValueOrDefault(id) ?? throw new ArgumentException($"Group '{id}' has no plan yet.");

    internal bool SetGroupPlan(GroupPlan input, ActorIdentities ids)
    {
        var plan = Checked(input);
        var old = groups.GetValueOrDefault(plan.AffiliationId);
        if (old?.Plan.Revision == plan.Revision)
        {
            Require(Same(old.Plan, plan), "Conflicting plan revision.");
            return false;
        }
        Require(plan.Revision == (old?.Plan.Revision ?? 0) + 1, "Expected the next plan revision.");
        Require(sites.ContainsKey(plan.SiteId) && !retiredSites.Contains(plan.SiteId), "Unknown or retired site.");
        if (old == null) GroupPlanLimit.Require(groups.Count);
        // Somewhere else they start afresh, and so do they with a lack that means something else now.
        var before = old?.Plan.SiteId == plan.SiteId ? old : null;
        var next = (old ?? new(plan)) with
        {
            Plan = plan,
            Pressing = before?.Pressing?.Where(id => before.Plan.Lacks.First(l => l.LackId == id).Attribute == plan.Lacks.FirstOrDefault(l => l.LackId == id)?.Attribute).ToArray()
        };
        groups[plan.AffiliationId] = next;
        var members = Members(ids)[plan.AffiliationId];
        // What a member who is there sees now, or else what somebody saw last. After opening a save, the members can come in another order, so the lower ID decides between two who looked in the same tick.
        var looks = members.Order(StringComparer.Ordinal).Select(minds.GetValueOrDefault).OfType<Mind>().ToArray();
        bool here = looks.Any(m => m.Place == plan.SiteId && !OnTheWay(m));
        var last = here ? null : looks.SelectMany(m => m.Sightings).Where(s => s.SiteId == plan.SiteId && tick - s.Tick < World.Retention).MaxBy(s => s.Tick);
        var counts = here ? Counted(plan, tick, sites[plan.SiteId].Attributes) : last == null ? null : Counted(plan, last.Tick, last.Attributes);
        // If nobody is there, the group can know it from somebody who's gone by now, and later than all who are left.
        foreach (string what in here ? [] : plan.Lacks.Select(l => l.Attribute))
            if (before?.Counts?.TryGetValue(what, out var had) == true && !(counts?.TryGetValue(what, out var seen) == true && seen.Tick > had.Tick)) (counts ??= new(StringComparer.Ordinal))[what] = had;
        Settle(next with { Counts = counts?.OrderBy(c => c.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal) }, members, old);
        return true;
    }

    internal bool OfferProject(ProjectOffer input, ActorIdentities ids)
    {
        var offer = Checked(input);
        var group = GroupOf(offer.AffiliationId);
        var all = group.Projects ?? [];
        var old = all.FirstOrDefault(p => p.Offer.ProjectId == offer.ProjectId);
        if (old?.Offer.Revision == offer.Revision)
        {
            Require(Same(old.Offer, offer), "Conflicting project revision.");
            return false;
        }
        Require(offer.Revision == (old?.Offer.Revision ?? 0) + 1, "Expected the next project revision.");
        foreach (string id in offer.Closes) Require(group.Plan.Lacks.Any(l => l.LackId == id), $"The plan doesn't name a lack '{id}'.");
        if (old == null) GroupProjectLimit.Require(all.Length, offer.AffiliationId);
        Settle(group with { Projects = [.. all.Where(p => p != old).Append((old ?? new(offer)) with { Offer = offer }).OrderBy(p => p.Offer.ProjectId, StringComparer.Ordinal)] }, Members(ids)[offer.AffiliationId], group);
        return true;
    }

    internal bool ReportProject(ProjectReport report, ActorIdentities ids)
    {
        Check(report);
        var group = GroupOf(report.AffiliationId);
        var project = group.Projects?.FirstOrDefault(p => p.Offer.ProjectId == report.ProjectId) ?? throw new ArgumentException("Unknown project.");
        if (project.Last == report) return false;
        Require(report.Revision == project.Offer.Revision && !project.Over && report.Tick == tick, "Report a project that isn't over yet, with its revision and the current tick.");
        static int? More(int? count, bool one) => one ? Math.Min((count ?? 0) + 1, MaxTries) : count;
        var over = project with { Last = report, Begun = null, Unfinished = null, Because = null, Wins = More(project.Wins, report.Outcome == "done"), Losses = More(project.Losses, report.Outcome == "failed") };
        // Whoever has worked on it for nothing likes this kind of work a little less.
        if (report.Outcome == "failed") foreach (string who in project.Workers ?? []) RecordFamilyOutcome(who, project.Offer.Family, false, tick);
        Settle(group with { Projects = [.. group.Projects.Select(p => p == project ? over : p)] }, Members(ids)[report.AffiliationId], group);
        return true;
    }

    // Whoever looks around sees all of it at once, also that something isn't measured there.
    private static Dictionary<string, SeenCount>? Counted(GroupPlan plan, long when, Dictionary<string, int>? seen) => plan.Lacks.Length == 0 ? null
        : plan.Lacks.Select(l => l.Attribute).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToDictionary(a => a, a => new SeenCount(when) { Count = seen?.TryGetValue(a, out int count) == true ? count : null }, StringComparer.Ordinal);

    // Reviews a group after something has changed, and remembers it. Between two calls that let time go on, the game may still tell them more, so they don't begin yet.
    private void Settle(GroupImage changed, List<string> members, GroupImage? before, bool begins = false)
    {
        var next = Review(changed, members, begins).Group;
        if (begins) next = AssignWork(next, members);
        groups[next.Plan.AffiliationId] = next;
        if (next.Choice != before?.Choice) GroupDelta?.Invoke(tick, next.Plan.AffiliationId, next.Plan.SiteId, next.Choice);
    }

    /// <summary>How good somebody is at something, and how much talent they have for it in parts of 10,000.</summary>
    internal Func<string, string, (int Level, int Talent)>? SkillOf { get; set; }

    private static string WorkGoal(ProjectOffer o) => $"{o.ProjectId}/{o.Revision}@{o.AffiliationId}" is { Length: <= 256 } id ? id : Hash(new { o.AffiliationId, o.ProjectId, o.Revision });

    // Whoever works on what they've chosen gets a commitment for it: one share in so many ticks. So hunger, danger and everything else they've promised count as for any other. Nobody works any more on what waits or is over.
    private GroupImage AssignWork(GroupImage g, List<string> members)
    {
        if (g.Projects?.Any(p => p.Offer.ActionId != null || p.Workers != null) != true) return g;
        // First they stop what they no longer work on. Whoever has a full agenda needs that place for the next project.
        ProjectImage[] left = [.. g.Projects.Select(p => p.Offer.ProjectId == g.Current && p.Offer.ActionId != null ? p : Release(p))];
        return g with { Projects = [.. left.Select(p => p.Offer.ProjectId == g.Current && p.Offer.ActionId != null ? Employ(g, p, members) : p)] };
    }

    private ProjectImage Release(ProjectImage p)
    {
        foreach (string who in p.Workers ?? []) TakeBack(who, p.Offer, null);
        return p.Workers == null && p.TooFew == null ? p : p with { Workers = null, TooFew = null };
    }

    // A share that somebody has begun they still finish.
    private void TakeBack(string who, ProjectOffer o, string? except)
    {
        if (minds.GetValueOrDefault(who) is not { RetiredAt: null, Goals: { } goals } m) return;
        bool full = CommitmentsInUse(m) >= CommitmentLimit.Allowed;
        foreach (var goal in goals.Where(x => x.Rule.Active && x.Rule.ProjectId == o.ProjectId && x.Rule.Authority == o.AffiliationId && x.Rule.GoalId != except))
            if (Takes(goal.Rule with { Revision = goal.Rule.Revision + 1, Active = false }) && full) hasRoom.Add(who);
    }

    private bool Takes(Commitment work)
    {
        try { return SetGoal(work); }
        // They've promised too much else, or somebody helps them with an earlier one of the same name.
        catch (ArgumentException) { return false; }
    }

    // Who had a full agenda until a group has just taken back a share. Always empty when nobody is thinking.
    private readonly HashSet<string> hasRoom = new(StringComparer.Ordinal);

    // Another group may have asked them in vain just before, so those groups ask again. They can't wait for the next thing the game does, or it would matter how big a step it takes.
    private void AskAgain(ActorIdentities ids, Dictionary<string, List<string>>? members)
    {
        if (hasRoom.Count == 0) return;
        var some = hasRoom.SelectMany(who => ids.AffiliationsUnsafe(who)!).ToHashSet(StringComparer.Ordinal);
        hasRoom.Clear();
        foreach (var group in groups.Values.Where(g => some.Contains(g.Plan.AffiliationId) && g.Projects?.Any(p => p.TooFew != null) == true).ToArray())
            Settle(group with { Projects = [.. group.Projects!.Select(p => p with { TooFew = null })] }, (members ??= Members(ids))[group.Plan.AffiliationId], group, begins: true);
        hasRoom.Clear();
    }

    private ProjectImage Employ(GroupImage g, ProjectImage p, List<string> members)
    {
        var o = p.Offer;
        var rule = actions[o.ActionId!];
        string goal = WorkGoal(o);
        // Who can do it only changes when the game does something, or it would matter how big a step the game takes. Skill and liking do change with time, but they're only looked at when something has.
        bool Able(string who) => minds.ContainsKey(who) && ActorCanWork?.Invoke(who) != false &&
            (rule.RequiredTag == null || ResolveIdentity?.Invoke(who)?.Tags.Contains(rule.RequiredTag) == true) &&
            rule.Effects.All(e => actors[who].Levels.Any(l => l.NeedId == e.NeedId));
        var here = p.Workers == null ? null : members.ToHashSet(StringComparer.Ordinal);
        var workers = (p.Workers ?? []).Where(w => here!.Contains(w) && Able(w)).ToList();
        foreach (string gone in (p.Workers ?? []).Except(workers)) TakeBack(gone, o, null);
        int importance = o.Closes.Any(id => g.Pressing?.Contains(id, StringComparer.Ordinal) == true) ? g.Plan.PressingImportance ?? g.Plan.Importance ?? 50 : g.Plan.Importance ?? 50;
        bool Works(string who)
        {
            TakeBack(who, o, goal);
            var had = minds[who].Goals?.FirstOrDefault(x => x.Rule.GoalId == goal)?.Rule;
            // The game has given them something of its own under that name.
            if (had is { ProjectId: null }) return false;
            if (had is { Active: true } && had.Importance == importance) return true;
            return Takes(had != null ? had with { Revision = had.Revision + 1, Active = true, Importance = importance }
                : new(who, goal, o.AffiliationId, 1, o.ActionId!, tick, tick + o.Within!.Value, importance, o.TargetId, o.Within.Value) { Family = o.Family, ProjectId = o.ProjectId });
        }
        // The best and most willing first. But liking it only decides who's asked first: if there are only two, both work.
        long Suits(string who) => SkillOf != null && o.Skill != null && SkillOf(who, o.Skill) is var (level, talent) ? (Int128)(1_000 + level) * talent * FamilyPreferenceBps(who, o.Family, tick) is var all ? (long)all : 0
            : FamilyPreferenceBps(who, o.Family, tick);
        IEnumerable<string> BestFirst(IEnumerable<string> some) => some.OrderByDescending(Suits).ThenBy(a => a, StringComparer.Ordinal);
        long need = g.Plan.Workers is { } w ? Math.Max(w.Least, ((long)members.Count * w.Percent + 99) / 100) : members.Count;
        need = Math.Min(need, o.Most ?? int.MaxValue);
        if (workers.Count > need)
        {
            var best = BestFirst(workers).Take((int)need).ToHashSet(StringComparer.Ordinal);
            foreach (string spare in workers.Where(x => !best.Contains(x))) TakeBack(spare, o, null);
            workers.RemoveAll(x => !best.Contains(x));
        }
        workers = [.. workers.Where(Works)];
        if (workers.Count >= need) return p with { Workers = [.. workers], TooFew = null };
        // Somebody is missing. Who could do it?
        string[] able = tick <= MaxTick - o.Within!.Value ? [.. members.Where(Able).Order(StringComparer.Ordinal)] : [];
        string asked = Hash(able);
        if (p.TooFew != asked)
        {
            foreach (string who in BestFirst(able.Except(workers)).ToArray())
            {
                if (workers.Count >= need) break;
                if (Works(who)) workers.Add(who);
            }
        }
        workers.Sort(StringComparer.Ordinal);
        return p with { Workers = workers.Count == 0 ? null : [.. workers], TooFew = workers.Count < need ? asked : null };
    }

    // People come and go between two steps, and what they lean to changes. Whoever plans with them finds out before anybody moves.
    private void ReviewGroups(ActorIdentities ids)
    {
        var members = Members(ids);
        foreach (var group in groups.Values.ToArray()) Settle(group, members[group.Plan.AffiliationId], group, begins: true);
        AskAgain(ids, members);
    }

    // A member looks around at the group's site. If a count isn't what the group thought, it thinks again. Time is going on, so they begin at once. If they only did that with the next call, it would matter how big a step the game takes.
    private void SeeCounts(string who, string place, ActorIdentities ids)
    {
        if (!CountsAtHome(who)) return;
        Dictionary<string, List<string>>? members = null;
        foreach (string id in ids.AffiliationsUnsafe(who)!)
            if (groups.GetValueOrDefault(id) is { } group && group.Plan.SiteId == place) Recount(group, () => (members ??= Members(ids))[id], begins: true);
        AskAgain(ids, members);
    }

    // The game has measured something. Members who are there see it at once.
    internal void SeeCounts(string place, ActorIdentities ids)
    {
        var here = groups.Values.Where(g => g.Plan.SiteId == place).ToArray();
        if (here.Length == 0) return;
        var members = Members(ids);
        foreach (var group in here)
        {
            var all = members[group.Plan.AffiliationId];
            if (all.Any(who => minds.GetValueOrDefault(who) is { } m && m.Place == place && !OnTheWay(m))) Recount(group, () => all, begins: false);
        }
    }

    private void Recount(GroupImage group, Func<List<string>> members, bool begins)
    {
        var next = group with { Counts = Counted(group.Plan, tick, sites[group.Plan.SiteId].Attributes) };
        // Most of the time it's what they knew already. Then only the tick is new.
        if ((next.Counts ?? []).All(c => group.Counts?.TryGetValue(c.Key, out var had) == true && had.Count == c.Value.Count)) groups[group.Plan.AffiliationId] = next;
        else Settle(next, members(), group, begins);
    }

    private sealed record LackNow(GroupLack Lack, int? Have, long Enough, long Points, bool Missing, bool Pressing);
    /// <param name="Closes">Something that it closes is missing.</param>
    /// <param name="Enough">They know that there's enough of everything that it closes. If nobody is there or something is unknown, nothing is missing, but it isn't enough either.</param>
    /// <param name="Kept">The score without the effort. That's for beginning, so it doesn't count any more for what they're working on.</param>
    private sealed record ProjectNow(ProjectImage Project, long Score, long Kept, bool Closes, bool Urgent, bool Enough);

    // The same group with the same members always comes to the same result, and thinking twice changes nothing.
    private (GroupImage Group, LackNow[] Lacks, ProjectNow[] Projects) Review(GroupImage g, List<string> members, bool begins = false)
    {
        var lacks = g.Plan.Lacks.Select(l =>
        {
            int? have = g.Counts?.GetValueOrDefault(l.Attribute)?.Count;
            long enough = (l.Enough ?? 0) + (long)(l.Each ?? 0) * members.Count, safe = (l.Safe ?? 0) + (long)(l.SafeEach ?? 0) * members.Count;
            // A count can be below nothing. That isn't worse than having nothing.
            long missing = have == null ? 0 : Math.Max(0, enough - Math.Max(0, have.Value));
            // If nobody is left, nobody lacks anything.
            if (missing == 0 || members.Count == 0) return new LackNow(l, have, enough, 0, false, false);
            long percent = 100_00;
            foreach (var (leaning, effect) in l.Leanings ?? []) percent += (long)effect * (members.Sum(m => (long)(characters.GetValueOrDefault(m)?.Given.Leanings?.GetValueOrDefault(leaning) ?? 0)) / members.Count);
            return new(l, have, enough, (long)((Int128)l.Points * Math.Max(0, percent) * missing / enough / 100_00), true, have < safe || g.Pressing?.Contains(l.LackId, StringComparer.Ordinal) == true);
        }).ToArray();
        var open = (g.Projects ?? []).Select(p =>
        {
            var own = lacks.Where(l => l.Missing && p.Offer.Closes.Contains(l.Lack.LackId, StringComparer.Ordinal)).ToArray();
            long points = own.Sum(l => l.Points), wins = p.Wins ?? 0, losses = p.Losses ?? 0;
            long Counts(long worth) => own.Length == 0 ? 0 : (long)((Int128)worth * 2 * (wins + 1) / (wins + losses + 2));
            return new ProjectNow(p, Counts(points - (p.Offer.Effort ?? 0)), Counts(points), own.Length > 0, own.Any(l => l.Pressing),
                members.Count > 0 && lacks.All(l => !l.Missing && l.Have != null || !p.Offer.Closes.Contains(l.Lack.LackId, StringComparer.Ordinal)));
        }).ToArray();
        bool Began(ProjectNow p) => p.Project.Begun == true;
        // The effort is for beginning. If it also counted while they're at it, they'd stop shortly before there's enough, and begin again with the next bit that's missing.
        bool Current(ProjectNow p) => Began(p) && p.Project.Offer.ProjectId == g.Current;
        // What they've put aside for something else they still want to finish. Only once there's enough of it, a little that's missing isn't worth beginning again.
        bool Wants(ProjectNow p) => p.Score > 0 || p.Closes && (Current(p) || p.Project.Unfinished == true);
        var can = open.Where(p => !p.Project.Over && Wants(p)).ToArray();
        if (can.Any(p => p.Urgent)) can = [.. can.Where(p => p.Urgent)];
        // They only leave what they're working on for something that's better by so much. If what they've put aside counted just as much as that, they'd go back and forth and never finish anything.
        var current = can.FirstOrDefault(Current);
        if (current != null) can = can.Where(p => p != current && p.Score > current.Kept + g.Plan.Stay).ToArray() is { Length: > 0 } better ? better : [current];
        var pick = can.OrderByDescending(p => g.Plan.Stay == null && Began(p)).ThenByDescending(p => p.Score + (Began(p) ? g.Plan.Stay ?? 0 : 0))
            .ThenByDescending(Began).ThenBy(p => p.Project.Offer.ProjectId, StringComparer.Ordinal).FirstOrDefault();
        GroupCause? Why(ProjectNow p) => !p.Closes ? new("enough") : pick is { Urgent: true } && !p.Urgent ? new("lack", Speaking(pick, lacks).First(l => l.Pressing).Lack.LackId)
            : !Wants(p) ? new("effort") : new("project", pick!.Project.Offer.ProjectId);
        // Once they see that there's enough, it's over, even if time hasn't gone on since.
        bool? Unfinished(ProjectNow p) => p.Enough ? null : !begins ? p.Project.Unfinished : p != pick && (Current(p) || p.Project.Unfinished == true) ? true : null;
        open = [.. open.Select(p => p.Project.Over ? p : p with { Project = p == pick ? p.Project with { Begun = begins ? true : p.Project.Begun, Unfinished = Unfinished(p), Because = null }
            : p.Project with { Unfinished = Unfinished(p), Because = Began(p) ? Why(p) : null } })];
        string[] pressing = [.. lacks.Where(l => l.Pressing).Select(l => l.Lack.LackId)];
        string? choice = pick?.Project.Offer.ProjectId, now = begins ? choice : open.Any(p => !p.Enough && Current(p)) ? g.Current : null;
        return (g with { Pressing = pressing.Length == 0 ? null : pressing, Choice = choice, Current = now, Projects = open.Length == 0 ? null : [.. open.Select(p => p.Project)] }, lacks, open);
    }

    // The lacks that a project closes, the most important one first.
    private static IEnumerable<LackNow> Speaking(ProjectNow p, LackNow[] lacks) =>
        lacks.Where(l => l.Missing && p.Project.Offer.Closes.Contains(l.Lack.LackId, StringComparer.Ordinal)).OrderByDescending(l => l.Pressing).ThenByDescending(l => l.Points).ThenBy(l => l.Lack.LackId, StringComparer.Ordinal);

    internal GroupPlanView GroupPlanStatus(GroupPlanQuery query, ActorIdentities ids)
    {
        ModuleCatalog.CheckId(query.AffiliationId, "affiliationId");
        var members = Members(ids).GetValueOrDefault(query.AffiliationId) ?? [];
        var (group, lacks, projects) = Review(GroupOf(query.AffiliationId), members);
        var chosen = projects.FirstOrDefault(p => p.Project.Offer.ProjectId == group.Choice);
        return new(query.AffiliationId, tick, members.Count, group.Choice, chosen == null ? [] : [.. Speaking(chosen, lacks).Take(3).Select(l => new PlaceReason("lack", l.Lack.LackId, l.Points))],
            [.. lacks.Select(l => new GroupLackView(l.Lack.LackId, l.Have, l.Enough, l.Points) { Pressing = l.Pressing ? true : null })],
            [.. projects.Select(p => new GroupProjectView(p.Project.Offer.ProjectId, p.Project.Offer.Revision, p.Project.Over ? p.Project.Last!.Outcome : p == chosen ? "chosen" : p.Project.Begun == true ? "waiting" : "open", p.Score)
            {
                Because = p.Project.Because, Reason = p.Project.Over ? p.Project.Last!.Reason : null, Wins = p.Project.Wins, Losses = p.Project.Losses, Workers = p.Project.Workers
            })]);
    }

    private GroupImage[]? CaptureGroups() => groups.Count == 0 ? null : [.. groups.Values];

    private void RestoreGroups(GroupImage[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length is > 0 and <= 1_024, "Invalid saved group plans.");
        foreach (var g in saved)
        {
            ArgumentNullException.ThrowIfNull(g?.Plan);
            // A site can be gone by now, and a plan can have dropped a lack that a project closes.
            Require(Same(Checked(g.Plan), g.Plan) && g.Counts is not { Count: 0 }, "Invalid saved group plan.");
            string? what = null;
            foreach (var (name, seen) in g.Counts ?? [])
            {
                Require(seen != null && seen.Tick >= 0 && seen.Tick <= tick && !(seen.Count is < -MaxPoints or > MaxPoints) && string.CompareOrdinal(what, name) < 0 && g.Plan.Lacks.Any(l => l.Attribute == name), "Invalid saved count.");
                what = name;
            }
            Require(Same(Names(g.Pressing, MaxLacks, "lacks"), g.Pressing) && g.Pressing?.All(id => g.Plan.Lacks.Any(l => l.LackId == id)) != false, "Invalid saved pressing lacks.");
            Require(g.Projects is not { Length: 0 or > 64 }, "Invalid saved projects.");
            string? last = null;
            foreach (var p in g.Projects ?? [])
            {
                ArgumentNullException.ThrowIfNull(p?.Offer);
                Require(Same(Checked(p.Offer, saved: true), p.Offer) && p.Offer.AffiliationId == g.Plan.AffiliationId && string.CompareOrdinal(last, p.Offer.ProjectId) < 0, "Invalid saved project.");
                last = p.Offer.ProjectId;
                if (p.Last is { } r)
                {
                    Check(r);
                    Require(r.AffiliationId == g.Plan.AffiliationId && r.ProjectId == p.Offer.ProjectId && r.Revision <= p.Offer.Revision && r.Tick <= tick, "Invalid saved project outcome.");
                }
                Require(p.Begun != false && p.Unfinished != false && !(p.Over && p.Begun == true) && !(p.Unfinished == true && (p.Begun != true || p.Offer.ProjectId == g.Current)) && !(p.Wins is < 1 or > MaxTries) && !(p.Losses is < 1 or > MaxTries), "Invalid saved project.");
                Require(p.Because == null || p.Begun == true && p.Offer.ProjectId != g.Choice && p.Because is { Kind: "lack" or "project", Id: not null } or { Kind: "enough" or "effort", Id: null }, "Invalid saved cause.");
                if (p.Because?.Id != null) ModuleCatalog.CheckId(p.Because.Id, "cause");
                // Some of them can be dead or gone by now, and the project can be over or the game's again. The group finds that out when time goes on.
                Require(p.Workers is not { Length: 0 } && !(p.TooFew is { Length: not 64 }), "Invalid saved workers.");
                for (int i = 0; i < p.Workers?.Length; i++)
                    Require(minds.ContainsKey(p.Workers[i]) && (i == 0 || string.CompareOrdinal(p.Workers[i - 1], p.Workers[i]) < 0), "Invalid saved workers.");
            }
            Require(g.Choice == null || g.Projects?.Any(p => p.Offer.ProjectId == g.Choice && !p.Over) == true, "Invalid saved choice.");
            Require(g.Current == null || g.Projects?.Any(p => p.Offer.ProjectId == g.Current && p.Begun == true) == true, "Invalid saved current project.");
            Require(groups.TryAdd(g.Plan.AffiliationId, g), "Invalid saved group plans.");
        }
    }
}
