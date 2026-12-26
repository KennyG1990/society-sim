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
}

/// <summary>Something that a group could do about what it lacks.</summary>
public sealed record ProjectOffer(string AffiliationId, string ProjectId, int Revision, string[] Closes)
{
    /// <summary>Points that it costs.</summary>
    public int? Effort { get; init; }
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
}

/// <param name="Reasons">The lacks that speak most for the choice.</param>
public sealed record GroupPlanView(string AffiliationId, long Tick, int Members, string? Choice, PlaceReason[] Reasons, GroupLackView[] Lacks, GroupProjectView[] Projects);

internal sealed record ProjectImage(ProjectOffer Offer)
{
    public bool? Begun { get; init; }
    public GroupCause? Because { get; init; }
    public ProjectReport? Last { get; init; }
    public int? Wins { get; init; }
    public int? Losses { get; init; }
    internal bool Over => Last?.Revision == Offer.Revision;
}

/// <param name="Counts">What members last saw at the site, only of what the plan names.</param>
/// <param name="Pressing">The lacks that were below what's safe and haven't been filled since.</param>
internal sealed record GroupImage(GroupPlan Plan)
{
    public Dictionary<string, int>? Counts { get; init; }
    public string[]? Pressing { get; init; }
    public string? Choice { get; init; }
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
        return p with { Lacks = [.. p.Lacks.OrderBy(l => l.LackId, StringComparer.Ordinal).Select(l => l with { Leanings = Levels(l.Leanings, MaxLeanings, 1_000, "effects of leanings") })] };
    }

    private static ProjectOffer Checked(ProjectOffer o)
    {
        ModuleCatalog.CheckId(o.AffiliationId, "affiliationId");
        ModuleCatalog.CheckId(o.ProjectId, "projectId");
        var closes = Names(o.Closes, MaxLacks, "lacks");
        Require(o.Revision > 0 && !(o.Effort is < 0 or > MaxPoints) && closes != null, $"A project has a revision from 1, an effort from 0 to {MaxPoints}, and at least one lack that it closes.");
        return o with { Closes = closes! };
    }

    private static void Check(ProjectReport r)
    {
        ModuleCatalog.CheckId(r.AffiliationId, "affiliationId");
        ModuleCatalog.CheckId(r.ProjectId, "projectId");
        if (r.Reason != null) ModuleCatalog.CheckId(r.Reason, "reason");
        Require(r.Revision > 0 && r.Tick >= 0 && r.Outcome is "done" or "failed" or "refused", "A project is done, failed or refused.");
    }

    /// <summary>Who belongs to a group right now. Somebody who has left, died or is away with a caravan doesn't count.</summary>
    private Dictionary<string, List<string>> Members(ActorIdentities ids)
    {
        var found = groups.Keys.ToDictionary(g => g, _ => new List<string>(), StringComparer.Ordinal);
        foreach (string who in ids.ActorIds)
            foreach (string group in ids.AffiliationsUnsafe(who)!)
                if (found.TryGetValue(group, out var all) && !Gone(who) && NetworkTransit?.Invoke(who) != true) all.Add(who);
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
        var next = (old ?? new(plan)) with { Plan = plan, Counts = old?.Plan.SiteId == plan.SiteId ? old.Counts : null };
        groups[plan.AffiliationId] = next;
        var members = Members(ids)[plan.AffiliationId];
        // What a member who is there sees now, or else what somebody saw last.
        var looks = members.Select(minds.GetValueOrDefault).OfType<Mind>().ToArray();
        bool here = looks.Any(m => m.Place == plan.SiteId && !OnTheWay(m));
        var seen = here ? sites[plan.SiteId].Attributes ?? [] : looks.SelectMany(m => m.Sightings).Where(s => s.SiteId == plan.SiteId && tick - s.Tick < World.Retention).MaxBy(s => s.Tick)?.Attributes ?? [];
        // What the plan before named for the same place they know as well as anybody can. Somebody can have told them who's gone by now.
        if (!here && old?.Plan.SiteId == plan.SiteId)
        {
            seen = new(seen, StringComparer.Ordinal);
            foreach (string what in old.Plan.Lacks.Select(l => l.Attribute)) if (old.Counts?.TryGetValue(what, out int had) == true) seen[what] = had; else seen.Remove(what);
        }
        Settle(next with { Counts = Counted(plan, seen) }, members, old);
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
        var over = project with { Last = report, Begun = null, Because = null, Wins = More(project.Wins, report.Outcome == "done"), Losses = More(project.Losses, report.Outcome == "failed") };
        Settle(group with { Projects = [.. group.Projects.Select(p => p == project ? over : p)] }, Members(ids)[report.AffiliationId], group);
        return true;
    }

    private static Dictionary<string, int>? Counted(GroupPlan plan, Dictionary<string, int> seen)
    {
        var counts = plan.Lacks.Select(l => l.Attribute).Distinct(StringComparer.Ordinal).Where(seen.ContainsKey).Order(StringComparer.Ordinal).ToDictionary(a => a, a => seen[a], StringComparer.Ordinal);
        return counts.Count == 0 ? null : counts;
    }

    // Reviews a group after something has changed, and remembers it. Between two steps the game may still tell them more, so they only begin once time goes on.
    private void Settle(GroupImage changed, List<string> members, GroupImage? before, bool begins = false)
    {
        var next = Review(changed, members, begins).Group;
        groups[next.Plan.AffiliationId] = next;
        if (next.Choice != before?.Choice) GroupDelta?.Invoke(tick, next.Plan.AffiliationId, next.Plan.SiteId, next.Choice);
    }

    // People come and go between two steps, and what they lean to changes. Whoever plans with them finds out before anybody moves.
    private void ReviewGroups(ActorIdentities ids)
    {
        var members = Members(ids);
        foreach (var group in groups.Values.ToArray()) Settle(group, members[group.Plan.AffiliationId], group, begins: true);
    }

    // A member looks around at the group's site. If a count isn't what the group thought, it thinks again. Time is going on, so they begin at once. If they only did that with the next call, it would matter how big a step the game takes.
    private void SeeCounts(string who, string place, ActorIdentities ids)
    {
        foreach (var group in groups.Values.Where(g => g.Plan.SiteId == place).ToArray())
            if (ids.AffiliationsUnsafe(who)!.Contains(group.Plan.AffiliationId, StringComparer.Ordinal)) Recount(group, ids, begins: true);
    }

    // The game has measured something. Members who are there see it at once.
    internal void SeeCounts(string place, ActorIdentities ids)
    {
        foreach (var group in groups.Values.Where(g => g.Plan.SiteId == place).ToArray())
            if (Members(ids)[group.Plan.AffiliationId].Any(who => minds.GetValueOrDefault(who) is { } m && m.Place == place && !OnTheWay(m))) Recount(group, ids, begins: false);
    }

    private void Recount(GroupImage group, ActorIdentities ids, bool begins)
    {
        var counts = Counted(group.Plan, sites[group.Plan.SiteId].Attributes ?? []);
        if ((counts ?? []).Count == (group.Counts ?? []).Count && (counts ?? []).All(c => group.Counts!.TryGetValue(c.Key, out int had) && had == c.Value)) return;
        Settle(group with { Counts = counts }, Members(ids)[group.Plan.AffiliationId], group, begins);
    }

    private sealed record LackNow(GroupLack Lack, int? Have, long Enough, long Points, bool Pressing);
    private sealed record ProjectNow(ProjectImage Project, long Score, bool Closes, bool Urgent);

    // The same group with the same members always comes to the same result, and thinking twice changes nothing.
    private (GroupImage Group, LackNow[] Lacks, ProjectNow[] Projects) Review(GroupImage g, List<string> members, bool begins = false)
    {
        var lacks = g.Plan.Lacks.Select(l =>
        {
            int? have = g.Counts?.TryGetValue(l.Attribute, out int count) == true ? count : null;
            long enough = (l.Enough ?? 0) + (long)(l.Each ?? 0) * members.Count, safe = (l.Safe ?? 0) + (long)(l.SafeEach ?? 0) * members.Count;
            // A count can be below nothing. That isn't worse than having nothing.
            long missing = have == null ? 0 : Math.Max(0, enough - Math.Max(0, have.Value));
            // If nobody is left, nobody lacks anything.
            if (missing == 0 || members.Count == 0) return new LackNow(l, have, enough, 0, false);
            long percent = 100_00;
            foreach (var (leaning, effect) in l.Leanings ?? []) percent += (long)effect * (members.Sum(m => (long)(characters.GetValueOrDefault(m)?.Given.Leanings?.GetValueOrDefault(leaning) ?? 0)) / members.Count);
            return new(l, have, enough, (long)((Int128)l.Points * Math.Max(0, percent) * missing / enough / 100_00), have < safe || g.Pressing?.Contains(l.LackId, StringComparer.Ordinal) == true);
        }).ToArray();
        var open = (g.Projects ?? []).Select(p =>
        {
            var own = lacks.Where(l => l.Points > 0 && p.Offer.Closes.Contains(l.Lack.LackId, StringComparer.Ordinal)).ToArray();
            long worth = own.Sum(l => l.Points) - (p.Offer.Effort ?? 0), wins = p.Wins ?? 0, losses = p.Losses ?? 0;
            return new ProjectNow(p, own.Length == 0 ? 0 : (long)((Int128)worth * 2 * (wins + 1) / (wins + losses + 2)), own.Length > 0, own.Any(l => l.Pressing));
        }).ToArray();
        bool Began(ProjectNow p) => p.Project.Begun == true;
        var pick = open.Where(p => !p.Project.Over && p.Score > 0).OrderByDescending(p => p.Urgent).ThenByDescending(p => g.Plan.Stay == null && Began(p))
            .ThenByDescending(p => p.Score + (Began(p) ? g.Plan.Stay ?? 0 : 0)).ThenByDescending(Began).ThenBy(p => p.Project.Offer.ProjectId, StringComparer.Ordinal).FirstOrDefault();
        GroupCause? Why(ProjectNow p) => !p.Closes ? new("enough") : pick is { Urgent: true } && !p.Urgent ? new("lack", Speaking(pick, lacks).First(l => l.Pressing).Lack.LackId)
            : p.Score <= 0 ? new("effort") : new("project", pick!.Project.Offer.ProjectId);
        open = [.. open.Select(p => p.Project.Over ? p : p == pick ? p with { Project = p.Project with { Begun = begins ? true : p.Project.Begun, Because = null } } : p with { Project = p.Project with { Because = Began(p) ? Why(p) : null } })];
        string[] pressing = [.. lacks.Where(l => l.Pressing).Select(l => l.Lack.LackId)];
        return (g with { Pressing = pressing.Length == 0 ? null : pressing, Choice = pick?.Project.Offer.ProjectId, Projects = open.Length == 0 ? null : [.. open.Select(p => p.Project)] }, lacks, open);
    }

    // The lacks that a project closes, the most important one first.
    private static IEnumerable<LackNow> Speaking(ProjectNow p, LackNow[] lacks) =>
        lacks.Where(l => l.Points > 0 && p.Project.Offer.Closes.Contains(l.Lack.LackId, StringComparer.Ordinal)).OrderByDescending(l => l.Pressing).ThenByDescending(l => l.Points).ThenBy(l => l.Lack.LackId, StringComparer.Ordinal);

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
                Because = p.Project.Because, Reason = p.Project.Over ? p.Project.Last!.Reason : null, Wins = p.Project.Wins, Losses = p.Project.Losses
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
            Require(Same(Checked(g.Plan), g.Plan) && Same(Counted(g.Plan, g.Counts ?? []), g.Counts) && g.Counts?.Values.Any(c => c is < -MaxPoints or > MaxPoints) != true, "Invalid saved group plan.");
            Require(Same(Names(g.Pressing, MaxLacks, "lacks"), g.Pressing) && g.Pressing?.All(id => g.Plan.Lacks.Any(l => l.LackId == id)) != false, "Invalid saved pressing lacks.");
            Require(g.Projects is not { Length: 0 or > 64 }, "Invalid saved projects.");
            string? last = null;
            foreach (var p in g.Projects ?? [])
            {
                ArgumentNullException.ThrowIfNull(p?.Offer);
                Require(Same(Checked(p.Offer), p.Offer) && p.Offer.AffiliationId == g.Plan.AffiliationId && string.CompareOrdinal(last, p.Offer.ProjectId) < 0, "Invalid saved project.");
                last = p.Offer.ProjectId;
                if (p.Last is { } r)
                {
                    Check(r);
                    Require(r.AffiliationId == g.Plan.AffiliationId && r.ProjectId == p.Offer.ProjectId && r.Revision <= p.Offer.Revision && r.Tick <= tick, "Invalid saved project outcome.");
                }
                Require(p.Begun != false && !(p.Over && p.Begun == true) && !(p.Wins is < 1 or > MaxTries) && !(p.Losses is < 1 or > MaxTries), "Invalid saved project.");
                Require(p.Because == null || p.Begun == true && p.Offer.ProjectId != g.Choice && p.Because is { Kind: "lack" or "project", Id: not null } or { Kind: "enough" or "effort", Id: null }, "Invalid saved cause.");
                if (p.Because?.Id != null) ModuleCatalog.CheckId(p.Because.Id, "cause");
            }
            Require(g.Choice == null || g.Projects?.Any(p => p.Offer.ProjectId == g.Choice && !p.Over) == true, "Invalid saved choice.");
            Require(groups.TryAdd(g.Plan.AffiliationId, g), "Invalid saved group plans.");
        }
    }
}
