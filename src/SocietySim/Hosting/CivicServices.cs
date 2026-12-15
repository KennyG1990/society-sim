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

// Replaying accepted inputs reconstructs assignments in the original order, including queued calls.
internal sealed record CivicChange(IncidentReport? Report = null, LocalRule? Rule = null, ServiceUnit? Unit = null,
    ResponseRequest? Request = null, Arrival? Arrival = null, Resolution? Resolution = null);

internal sealed class CivicServices
{
    private readonly Dictionary<string, IncidentReport> reports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalRule> rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> units = new(StringComparer.Ordinal);
    private readonly Dictionary<ResponseRequest, DispatchStatus> calls = [];
    private readonly Dictionary<string, Queue<ResponseRequest>> waiting = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> idle = new(StringComparer.Ordinal);
    private readonly List<CivicChange> journal = [];
    internal int UnitCount => units.Count;
    internal bool HasReport(string id) => reports.ContainsKey(id);
    internal HashSet<string> ReferencedWitnessEventIds() =>
        reports.Values.Where(r => r.WitnessEventId != null).Select(r => r.WitnessEventId!).ToHashSet(StringComparer.Ordinal);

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
            if (desk.journal.Count != before + 1 || desk.journal[^1] != change)
                throw new InvalidDataException("Invalid civic journal entry.");
        }
        return desk;
    }
}
