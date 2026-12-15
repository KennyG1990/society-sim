namespace SocietySim.Hosting;

public sealed record AppropriationView(string Service, long PerCallCost, long Budget, long Reserved, long Spent);
public sealed record SecretBallotView(string BallotId, string Group, string[] Candidates, long OpenedTick,
    long CloseTick, int VotesCast, bool Closed, Dictionary<string, int>? Tallies = null, string? Winner = null);
internal sealed record SecretBallotImage(string BallotId, string Group, string[] Candidates, long OpenedTick,
    long CloseTick, bool Closed, string[] Voters, Dictionary<string, int> Tallies)
{
    public string? Winner { get; init; }
}
internal sealed record FundedDispatchImage(string Group, string Service, string ReportId, long Cost, bool Settled);

internal sealed partial class Institution
{
    private sealed class AppropriationState(string group, string site, string service, long budget, long perCallCost)
    {
        internal readonly string Group = group;
        internal readonly string Site = site;
        internal readonly string Service = service;
        internal long Budget = budget;
        internal long PerCallCost = perCallCost;
        internal long Reserved;
        internal long Spent;
        internal AppropriationView View() => new(Service, PerCallCost, Budget, Reserved, Spent);
    }

    private sealed class BallotState(string ballotId, string group, string[] candidates, long openedTick, long closeTick)
    {
        internal readonly string BallotId = ballotId;
        internal readonly string Group = group;
        internal readonly string[] Candidates = candidates;
        internal readonly long OpenedTick = openedTick;
        internal readonly long CloseTick = closeTick;
        internal readonly HashSet<string> Voters = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> Tallies = new(StringComparer.Ordinal);
        internal bool Closed;
        internal string? Winner;
        internal SecretBallotView View() => new(BallotId, Group, [.. Candidates], OpenedTick, CloseTick,
            Voters.Count, Closed, Closed ? Tallies.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal) : null, Winner);
        internal SecretBallotImage Capture() => new(BallotId, Group, [.. Candidates], OpenedTick, CloseTick, Closed,
            Voters.Order(StringComparer.Ordinal).ToArray(),
            Tallies.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal))
        {
            Winner = Winner
        };
    }

    private readonly Dictionary<(string Group, string Service), AppropriationState> appropriations = [];
    private readonly Dictionary<string, BallotState> ballots = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Service, string ReportId), FundedDispatchImage> fundedDispatches = [];
    private readonly Dictionary<string, string> sessionSecretChoices = new(StringComparer.Ordinal);

    internal long GroupReserved(string group) =>
        appropriations.Where(kv => kv.Key.Group == group).Sum(kv => kv.Value.Reserved);

    internal bool HasSecretBallot(string id) => ballots.ContainsKey(id);

    internal void ReserveFundedDispatch(string site, string service, string reportId, AccountLedger bank)
    {
        var key = (service, reportId);
        if (fundedDispatches.ContainsKey(key)) return;
        var target = appropriations.Values
            .Where(a => a.Site == site && a.Service == service && !groups[a.Group].Closed)
            .OrderBy(a => a.Group, StringComparer.Ordinal)
            .FirstOrDefault();
        if (target == null) return;
        long availBudget = target.Budget - target.Reserved - target.Spent;
        long availCash = bank.Balance(groups[target.Group].Account).Amount - GroupReserved(target.Group);
        if (availBudget < target.PerCallCost || availCash < target.PerCallCost)
            throw new InvalidOperationException("Unfunded civic dispatch.");
        target.Reserved = checked(target.Reserved + target.PerCallCost);
        fundedDispatches.Add(key, new(target.Group, service, reportId, target.PerCallCost, false));
    }

    internal long ValidateFundedDispatch(string service, string reportId, string group, long amount, AccountLedger bank, bool replay)
    {
        if (!fundedDispatches.TryGetValue((service, reportId), out var fd))
            return replay ? 0 : checked(bank.Balance(groups[group].Account).Amount - GroupReserved(group));
        Check(fd.Group == group);
        var app = appropriations[(group, service)];
        if (!replay) Check(!fd.Settled && amount <= fd.Cost && app.Reserved >= fd.Cost);
        return replay ? 0 : checked(bank.Balance(groups[group].Account).Amount - (GroupReserved(group) - fd.Cost));
    }

    private void SettleFundedDispatch(string service, string reportId, string group, long amount, bool replay)
    {
        if (!fundedDispatches.TryGetValue((service, reportId), out var fd)) return;
        Check(fd.Group == group);
        var app = appropriations[(group, service)];
        if (replay) return;
        Check(!fd.Settled && amount <= fd.Cost && app.Reserved >= fd.Cost);
        app.Reserved -= fd.Cost;
        app.Spent = checked(app.Spent + amount);
        fundedDispatches[(service, reportId)] = fd with { Settled = true, Cost = amount };
    }

    private AppropriationView[]? ViewAppropriations(string group)
    {
        var list = appropriations.Values.Where(a => a.Group == group).OrderBy(a => a.Service, StringComparer.Ordinal)
            .Select(a => a.View()).ToArray();
        return list.Length == 0 ? null : list;
    }

    private SecretBallotView[]? ViewBallots(string group)
    {
        var list = ballots.Values.Where(b => b.Group == group).OrderBy(b => b.BallotId, StringComparer.Ordinal)
            .Select(b => b.View()).ToArray();
        return list.Length == 0 ? null : list;
    }

    private SecretBallotImage[]? CaptureBallots() =>
        ballots.Count == 0 ? null : ballots.Values.OrderBy(b => b.BallotId, StringComparer.Ordinal).Select(b => b.Capture()).ToArray();

    private FundedDispatchImage[]? CaptureFundedDispatches() =>
        fundedDispatches.Count == 0 ? null : fundedDispatches.Values.OrderBy(d => d.Service, StringComparer.Ordinal)
            .ThenBy(d => d.ReportId, StringComparer.Ordinal).ToArray();

    private void ApplyFundingOrBallot(CivicAct e, Assembly body, Social social, AccountLedger bank, bool mandated, bool replay)
    {
        switch (e.Kind)
        {
            case "appropriate":
                Check(mandated && !body.Dependents.Contains(e.ActorId) && CivicServices.IsService(e.Service) &&
                    e.Amount >= 0 && e.PerCallCost is > 0 and <= 1000000000);
                var key = (e.Group, e.Service!);
                if (appropriations.TryGetValue(key, out var existing))
                {
                    Check(e.Amount >= existing.Reserved + existing.Spent);
                    existing.Budget = e.Amount;
                    existing.PerCallCost = e.PerCallCost!.Value;
                }
                else
                {
                    appropriations.Add(key, new(e.Group, body.Site, e.Service!, e.Amount, e.PerCallCost!.Value));
                }
                break;

            case "openBallot":
                Check((mandated || social.Leader(e.Group, e.Tick) == null && !body.Dependents.Contains(e.ActorId)) &&
                    ModuleCatalog.ValidId(e.BallotId) && e.CloseTick > e.Tick && e.Candidates is { Length: >= 2 and <= 32 });
                var uniq = new HashSet<string>(StringComparer.Ordinal);
                foreach (var c in e.Candidates!)
                    Check(ModuleCatalog.ValidId(c) && uniq.Add(c));
                if (!replay)
                {
                    Check(!ballots.ContainsKey(e.BallotId!));
                    ballots.Add(e.BallotId!, new(e.BallotId!, e.Group, [.. e.Candidates!], e.Tick, e.CloseTick!.Value));
                }
                break;

            case "castSecretBallot":
                Check(ModuleCatalog.ValidId(e.BallotId) && !body.Dependents.Contains(e.ActorId));
                if (!replay)
                {
                    var ballot = ballots[e.BallotId!];
                    Check(ballot.Group == e.Group && !ballot.Closed && e.Tick <= ballot.CloseTick &&
                        e.Choice != null && ballot.Candidates.Contains(e.Choice) && ballot.Voters.Add(e.ActorId));
                    ballot.Tallies[e.Choice!] = ballot.Tallies.GetValueOrDefault(e.Choice!) + 1;
                    sessionSecretChoices[e.EventId] = e.Choice!;
                }
                break;

            case "closeBallot":
                Check(ModuleCatalog.ValidId(e.BallotId));
                if (!replay)
                {
                    var ballot = ballots[e.BallotId!];
                    Check(ballot.Group == e.Group && !ballot.Closed && e.Tick >= ballot.CloseTick &&
                        (mandated || social.Leader(e.Group, e.Tick) == null && !body.Dependents.Contains(e.ActorId)));
                    ballot.Closed = true;
                    var expanded = ballot.Candidates.SelectMany(c => Enumerable.Repeat(c, ballot.Tallies.GetValueOrDefault(c)));
                    ballot.Winner = MandateRule.Winner(expanded, social.Members(e.Group).Length, social.Procedure(e.Group));
                }
                break;
        }
    }

    private void RestoreBallotsAndFunding(InstitutionImage image)
    {
        foreach (var row in image.Entries)
            if (row.Act.Choice != null)
                throw new InvalidDataException("Secret ballot choice cannot be stored in event log.");

        foreach (var b in image.Ballots ?? [])
        {
            if (b == null || !ModuleCatalog.ValidId(b.BallotId) || !groups.ContainsKey(b.Group) ||
                b.Candidates is not { Length: >= 2 and <= 32 } || b.CloseTick <= b.OpenedTick)
                throw new InvalidDataException("Invalid secret ballot checkpoint.");
            var candSet = b.Candidates.ToHashSet(StringComparer.Ordinal);
            if (candSet.Count != b.Candidates.Length || candSet.Any(c => !ModuleCatalog.ValidId(c)))
                throw new InvalidDataException("Invalid ballot candidate set.");
            if (b.Tallies.Any(kv => !candSet.Contains(kv.Key) || kv.Value < 0) ||
                b.Voters.Any(v => !ModuleCatalog.ValidId(v)) ||
                b.Voters.Distinct(StringComparer.Ordinal).Count() != b.Voters.Length ||
                b.Tallies.Values.Sum() != b.Voters.Length)
                throw new InvalidDataException("Invalid secret ballot tally state.");
            if (b.Winner != null && (!b.Closed || !candSet.Contains(b.Winner)))
                throw new InvalidDataException("Invalid secret ballot winner.");

            var state = new BallotState(b.BallotId, b.Group, [.. b.Candidates], b.OpenedTick, b.CloseTick)
            {
                Closed = b.Closed,
                Winner = b.Winner
            };
            foreach (var v in b.Voters) state.Voters.Add(v);
            foreach (var (k, v) in b.Tallies) state.Tallies[k] = v;
            ballots.Add(b.BallotId, state);
        }

        foreach (var fd in image.FundedDispatches ?? [])
        {
            if (fd == null || !CivicServices.IsService(fd.Service) || !ModuleCatalog.ValidId(fd.ReportId) ||
                fd.Cost < 0 || !appropriations.TryGetValue((fd.Group, fd.Service), out var app))
                throw new InvalidDataException("Invalid funded dispatch checkpoint.");
            if (fd.Settled) app.Spent = checked(app.Spent + fd.Cost);
            else app.Reserved = checked(app.Reserved + fd.Cost);
            if (app.Reserved + app.Spent > app.Budget)
                throw new InvalidDataException("Funded dispatch exceeds appropriation.");
            fundedDispatches.Add((fd.Service, fd.ReportId), fd);
        }
    }
}
