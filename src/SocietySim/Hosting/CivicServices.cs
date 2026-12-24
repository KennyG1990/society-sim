namespace SocietySim.Hosting;

public sealed record IncidentReport(string ReportId, string Source, string Site, string Kind, long Tick,
    string? Subject = null, string? WitnessEventId = null);
public sealed record ReportIntent(string ReportId, string ActorId, string EventId);
public sealed record LocalRule(string RuleId, string Kind, string Description, long FromTick, long? UntilTick = null);
public sealed record ReportReview(IncidentReport Report, LocalRule[] ApplicableRules);
public sealed record ResponseRequest(string Service, string ReportId);
public sealed record ServiceUnit(string Service, string UnitId);
public sealed record Arrival(string Service, string ReportId, string UnitId, string Site);
public sealed record Resolution(string Service, string ReportId, string UnitId, string Outcome);
public sealed record DispatchStatus(string Service, string ReportId, string State, string? UnitId = null, string? Outcome = null);
public sealed record AdjudicationRequest(string CaseId, string ReportId, string ActorId, long Tick, string Verdict,
    string[] AdmissibleEvidenceIds, string[]? TestimonyIds = null, string? Notes = null);
public sealed record AppealRequest(string AppealId, string CaseId, string ActorId, long Tick, string Verdict,
    string[] NewEvidenceIds, string? Reason = null);
public sealed record CaseQuery(string? CaseId = null, string? ReportId = null);
public sealed record AppealRecord(string AppealId, string ActorId, long Tick, string Verdict, string[] NewEvidenceIds, string? Reason);
public sealed record CaseView(string CaseId, string ReportId, string AdjudicatorId, long OpenedTick,
    string InitialVerdict, string CurrentVerdict, string[] AdmissibleEvidenceIds, string[] ExcludedHearsayIds, AppealRecord[] Appeals);

// Replaying accepted inputs reconstructs assignments in the original order, including queued calls.
internal sealed record CivicChange(IncidentReport? Report = null, LocalRule? Rule = null, ServiceUnit? Unit = null,
    ResponseRequest? Request = null, Arrival? Arrival = null, Resolution? Resolution = null)
{
    public AdjudicationRequest? Adjudication { get; init; }
    public AppealRequest? Appeal { get; init; }
}

internal sealed class CivicServices
{
    private readonly Dictionary<string, IncidentReport> reports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalRule> rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> units = new(StringComparer.Ordinal);
    private readonly Dictionary<ResponseRequest, DispatchStatus> calls = [];
    private readonly Dictionary<string, Queue<ResponseRequest>> waiting = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> idle = new(StringComparer.Ordinal);
    private readonly List<CivicChange> journal = [];
    private sealed class CaseState(AdjudicationRequest req, string[] admissible, string[] testimony)
    {
        internal readonly AdjudicationRequest Request = req;
        internal string CurrentVerdict = req.Verdict;
        internal readonly List<string> Admissible = [.. admissible];
        internal readonly List<string> Testimony = [.. testimony];
        internal readonly List<AppealRecord> Appeals = [];
        internal CaseView View() => new(Request.CaseId, Request.ReportId, Request.ActorId, Request.Tick,
            Request.Verdict, CurrentVerdict, Admissible.ToArray(), Testimony.ToArray(), Appeals.ToArray());
    }
    private readonly Dictionary<string, CaseState> cases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AppealRequest> appeals = new(StringComparer.Ordinal);
    private long lastTick;
    internal long LastTick => lastTick;
    internal int UnitCount => units.Count;
    internal bool HasReport(string id) => reports.ContainsKey(id);
    internal bool HasRequest(ResponseRequest key) => calls.ContainsKey(key);
    internal IncidentReport? TryGetReport(string id) => reports.GetValueOrDefault(id);
    internal HashSet<string> ReferencedWitnessEventIds() =>
        reports.Values.Where(r => r.WitnessEventId != null).Select(r => r.WitnessEventId!)
            .Concat(cases.Values.SelectMany(c => c.Admissible)).ToHashSet(StringComparer.Ordinal);

    private static bool SameAdjudication(AdjudicationRequest a, AdjudicationRequest b) =>
        a.CaseId == b.CaseId && a.ReportId == b.ReportId && a.ActorId == b.ActorId && a.Tick == b.Tick &&
        a.Verdict == b.Verdict && a.Notes == b.Notes &&
        a.AdmissibleEvidenceIds.SequenceEqual(b.AdmissibleEvidenceIds) &&
        (a.TestimonyIds == null ? b.TestimonyIds == null : b.TestimonyIds != null && a.TestimonyIds.SequenceEqual(b.TestimonyIds));

    private static bool SameAppeal(AppealRequest a, AppealRequest b) =>
        a.AppealId == b.AppealId && a.CaseId == b.CaseId && a.ActorId == b.ActorId && a.Tick == b.Tick &&
        a.Verdict == b.Verdict && a.Reason == b.Reason && a.NewEvidenceIds.SequenceEqual(b.NewEvidenceIds);

    private static string[] ValidEvidenceList(string[] ids, string name)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            ModuleCatalog.CheckId(id, name);
            if (!seen.Add(id)) throw new ArgumentException($"Duplicate evidence ID in {name}.");
        }
        return [.. ids];
    }

    public bool Adjudicate(AdjudicationRequest request, Func<IncidentReport, string, bool>? validateAdmissible = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.CaseId, "caseId");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (request.Verdict is not ("upheld" or "sanctioned" or "dismissed" or "remanded"))
            throw new ArgumentException("Select verdict upheld, sanctioned, dismissed, or remanded.");
        var report = KnownReport(request.ReportId);
        if (request.Tick < report.Tick)
            throw new ArgumentException("Adjudication cannot predate the underlying report.");
        if (cases.TryGetValue(request.CaseId, out var existing))
        {
            if (!SameAdjudication(existing.Request, request))
                throw new InvalidOperationException("Case ID already identifies a different adjudication.");
            return false;
        }
        var admissible = ValidEvidenceList(request.AdmissibleEvidenceIds, "admissibleEvidenceIds");
        var testimony = request.TestimonyIds == null ? [] : ValidEvidenceList(request.TestimonyIds, "testimonyIds");
        if (admissible.Any(testimony.Contains))
            throw new ArgumentException("An evidence ID cannot be listed as both admissible proof and excluded testimony.");
        if (request.Verdict is "upheld" or "sanctioned" && admissible.Length == 0)
            throw new ArgumentException("Adverse verdicts require at least one admissible evidence ID (firsthand observation or canon).");
        if (validateAdmissible != null)
            foreach (var evId in admissible)
                if (!validateAdmissible(report, evId))
                    throw new ArgumentException($"Evidence '{evId}' is hearsay, deception, or unverifiable.");
        var stored = request with { AdmissibleEvidenceIds = admissible, TestimonyIds = request.TestimonyIds == null ? null : testimony };
        cases.Add(stored.CaseId, new(stored, admissible, testimony));
        journal.Add(new() { Adjudication = stored });
        if (stored.Tick > lastTick) lastTick = stored.Tick;
        return true;
    }

    public bool Appeal(AppealRequest request, Func<IncidentReport, string, bool>? validateAdmissible = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.AppealId, "appealId");
        ModuleCatalog.CheckId(request.CaseId, "caseId");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (request.Verdict is not ("upheld" or "sanctioned" or "dismissed" or "remanded"))
            throw new ArgumentException("Select verdict upheld, sanctioned, dismissed, or remanded.");
        if (appeals.TryGetValue(request.AppealId, out var prior))
        {
            if (!SameAppeal(prior, request))
                throw new InvalidOperationException("Appeal ID already identifies a different appeal.");
            return false;
        }
        if (!cases.TryGetValue(request.CaseId, out var state))
            throw new InvalidOperationException("Unknown case ID.");
        var report = KnownReport(state.Request.ReportId);
        long lastTick = state.Appeals.Count == 0 ? state.Request.Tick : state.Appeals[^1].Tick;
        if (request.Tick < lastTick)
            throw new ArgumentException("Appeal tick precedes prior case ruling.");
        var added = ValidEvidenceList(request.NewEvidenceIds, "newEvidenceIds");
        if (request.Verdict is "upheld" or "sanctioned" && state.Admissible.Count == 0 && added.Length == 0)
            throw new ArgumentException("Adverse appeal verdict requires admissible evidence.");
        if (validateAdmissible != null)
            foreach (var evId in added)
                if (!validateAdmissible(report, evId))
                    throw new ArgumentException($"Evidence '{evId}' is hearsay, deception, or unverifiable.");
        var stored = request with { NewEvidenceIds = added };
        appeals.Add(stored.AppealId, stored);
        foreach (var evId in added)
            if (!state.Admissible.Contains(evId, StringComparer.Ordinal))
                state.Admissible.Add(evId);
        state.CurrentVerdict = stored.Verdict;
        state.Appeals.Add(new(stored.AppealId, stored.ActorId, stored.Tick, stored.Verdict, [.. added], stored.Reason));
        journal.Add(new() { Appeal = stored });
        if (stored.Tick > lastTick) lastTick = stored.Tick;
        return true;
    }

    public CaseView[] CaseStatus(CaseQuery? query)
    {
        if (query?.CaseId != null) ModuleCatalog.CheckId(query.CaseId, "caseId");
        if (query?.ReportId != null) ModuleCatalog.CheckId(query.ReportId, "reportId");
        return cases.Values
            .Where(c => (query?.CaseId == null || c.Request.CaseId == query.CaseId) &&
                        (query?.ReportId == null || c.Request.ReportId == query.ReportId))
            .OrderBy(c => c.Request.CaseId, StringComparer.Ordinal)
            .Select(c => c.View())
            .ToArray();
    }

    public bool Report(IncidentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        ModuleCatalog.CheckId(report.ReportId, "reportId");
        ModuleCatalog.CheckId(report.Source, "source");
        ModuleCatalog.CheckId(report.Site, "site");
        ModuleCatalog.CheckId(report.Kind, "kind");
        if (report.Subject != null) ModuleCatalog.CheckId(report.Subject, "subject");
        ArgumentOutOfRangeException.ThrowIfNegative(report.Tick);
        if (reports.TryGetValue(report.ReportId, out var prior))
        {
            if (prior != report) throw new InvalidOperationException("Report ID already identifies a different report.");
            return false;
        }
        reports.Add(report.ReportId, report);
        journal.Add(new(Report: report));
        if (report.Tick > lastTick) lastTick = report.Tick;
        return true;
    }

    public bool Define(LocalRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ModuleCatalog.CheckId(rule.RuleId, "ruleId");
        ModuleCatalog.CheckId(rule.Kind, "kind");
        if (string.IsNullOrWhiteSpace(rule.Description) || rule.Description.Length > 4096 ||
            rule.FromTick < 0 || rule.UntilTick <= rule.FromTick) throw new ArgumentException("Invalid rule text or effective interval.");
        if (rules.TryGetValue(rule.RuleId, out var prior))
        {
            if (prior != rule) throw new InvalidOperationException("Rule ID already identifies a different definition.");
            return false;
        }
        rules.Add(rule.RuleId, rule);
        journal.Add(new(Rule: rule));
        return true;
    }

    public ReportReview Review(string reportId)
    {
        var report = KnownReport(reportId);
        var applicable = rules.Values.Where(r => r.Kind == report.Kind && report.Tick >= r.FromTick &&
            (r.UntilTick == null || report.Tick < r.UntilTick)).OrderBy(r => r.RuleId, StringComparer.Ordinal).ToArray();
        return new(report, applicable);
    }

    public bool Register(ServiceUnit unit)
    {
        ValidateService(unit.Service);
        ModuleCatalog.CheckId(unit.UnitId, "unitId");
        if (units.TryGetValue(unit.UnitId, out var prior))
        {
            if (prior != unit.Service) throw new InvalidOperationException("Unit is registered with another service.");
            return false;
        }
        units.Add(unit.UnitId, unit.Service);
        if (!idle.TryGetValue(unit.Service, out var available)) idle[unit.Service] = available = new(StringComparer.Ordinal);
        available.Add(unit.UnitId);
        Assign(unit.Service);
        journal.Add(new(Unit: unit));
        return true;
    }

    public DispatchStatus Request(ResponseRequest request)
    {
        ValidateService(request.Service);
        KnownReport(request.ReportId);
        if (calls.TryGetValue(request, out var prior)) return prior;
        calls.Add(request, new(request.Service, request.ReportId, "queued"));
        if (!waiting.TryGetValue(request.Service, out var queue)) waiting[request.Service] = queue = new();
        queue.Enqueue(request);
        Assign(request.Service);
        journal.Add(new(Request: request));
        return calls[request];
    }

    private void Assign(string service)
    {
        if (!idle.TryGetValue(service, out var available) || !waiting.TryGetValue(service, out var queue)) return;
        while (available.Count > 0 && queue.TryDequeue(out var next))
        {
            var unit = available.Min!;
            available.Remove(unit);
            calls[next] = calls[next] with { State = "enRoute", UnitId = unit };
        }
    }

    public DispatchStatus Status(ResponseRequest key) => calls.TryGetValue(key, out var existing)
        ? existing : throw new InvalidOperationException("No response requested for this service and report.");

    public bool Arrive(Arrival receipt)
    {
        var key = new ResponseRequest(receipt.Service, receipt.ReportId);
        var call = Status(key);
        ModuleCatalog.CheckId(receipt.UnitId, "unitId");
        if (call.UnitId != receipt.UnitId || KnownReport(receipt.ReportId).Site != receipt.Site)
            throw new InvalidOperationException("Arrival does not match the assigned unit and site.");
        if (call.State is "onSite" or "closed") return false;
        calls[key] = call with { State = "onSite" };
        journal.Add(new(Arrival: receipt));
        return true;
    }

    public bool Resolve(Resolution receipt)
    {
        var key = new ResponseRequest(receipt.Service, receipt.ReportId);
        var call = Status(key);
        ModuleCatalog.CheckId(receipt.UnitId, "unitId");
        if (string.IsNullOrWhiteSpace(receipt.Outcome) || receipt.Outcome.Length > 4096)
            throw new ArgumentException("Supply the confirmed outcome.");
        if (call.UnitId != receipt.UnitId) throw new InvalidOperationException("Resolution has the wrong unit.");
        if (call.State == "closed")
        {
            if (receipt.Outcome != call.Outcome) throw new InvalidOperationException("Conflicting resolution.");
            return false;
        }
        if (call.State != "onSite") throw new InvalidOperationException("Confirm arrival before resolving the call.");
        calls[key] = call with { State = "closed", Outcome = receipt.Outcome };
        idle[receipt.Service].Add(receipt.UnitId);
        Assign(receipt.Service);
        journal.Add(new(Resolution: receipt));
        return true;
    }

    private IncidentReport KnownReport(string id)
    {
        ModuleCatalog.CheckId(id, "reportId");
        return reports.TryGetValue(id, out var report) ? report : throw new InvalidOperationException("Unknown report.");
    }
    internal static bool IsService(string? service) => service is "police" or "fire";
    private static void ValidateService(string? service)
    {
        if (!IsService(service)) throw new ArgumentException("Unknown dispatch service.");
    }

    public CivicChange[] Capture() => journal.ToArray();
    public static CivicServices Restore(CivicChange[] journal)
    {
        var desk = new CivicServices();
        foreach (var change in journal)
        {
            if (change is null) throw new InvalidDataException("Missing civic journal entry.");
            int before = desk.journal.Count;
            if (change.Report != null) desk.Report(change.Report);
            if (change.Rule != null) desk.Define(change.Rule);
            if (change.Unit != null) desk.Register(change.Unit);
            if (change.Request != null) desk.Request(change.Request);
            if (change.Arrival != null) desk.Arrive(change.Arrival);
            if (change.Resolution != null) desk.Resolve(change.Resolution);
            if (change.Adjudication != null) desk.Adjudicate(change.Adjudication);
            if (change.Appeal != null) desk.Appeal(change.Appeal);
            bool matched = change.Adjudication != null
                ? desk.journal[^1].Adjudication != null && SameAdjudication(desk.journal[^1].Adjudication!, change.Adjudication)
                : change.Appeal != null
                    ? desk.journal[^1].Appeal != null && SameAppeal(desk.journal[^1].Appeal!, change.Appeal)
                    : desk.journal[^1] == change;
            if (desk.journal.Count != before + 1 || !matched)
                throw new InvalidDataException("Invalid civic journal entry.");
        }
        return desk;
    }
}
