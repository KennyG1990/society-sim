namespace SocietySim.Hosting;

// A finished action whose real result the host will report later. Family is the one an immediate result would credit.
public sealed record PendingOutcome(string Token, string ActionId, int Version, string TargetId, long Tick, string? Family = null)
{
    // What they noticed when they did it. Only for actors who look for reasons.
    public string[]? Noticed { get; init; }
}
// Tick is when the result was reported.
public sealed record SettledOutcome(string Token, long Tick, bool Success);
public sealed record DelayedOutcomes(PendingOutcome[] Pending, SettledOutcome[] Settled, long? Dropped = null);
public sealed record DelayedOutcomeReport(string ActorId, string Token, long Tick, bool Success);

public sealed partial class EngineSession
{
    public bool ReportActionOutcome(DelayedOutcomeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        if (!Decisions.HasSettledOutcome(report.ActorId, report.Token) && report.Tick < NetworkTick)
            throw new ArgumentException("Action outcome predates existing settlement network history.");
        return RecordApplied(Decisions.ReportOutcome(report), report.Tick, "behavior", "reportActionOutcome",
            actorId: report.ActorId, referenceId: report.Token);
    }
}

internal sealed partial class Behavior
{
    private const int MaxDelayedOutcomes = 32;

    internal bool HasSettledOutcome(string? actorId, string? token) =>
        actorId != null && minds.TryGetValue(actorId, out var mind) && mind.Delayed?.Settled.Any(s => s.Token == token) == true;

    // The engine already measures trials, and leisure settles its own preference at once.
    private static void ValidateOutcomePending(Mind mind, PendingStep step, bool success, bool? pending)
    {
        Require(pending != false, "Omit outcomePending or set it to true.");
        Require(pending != true || success && step is { ActionId: not null, Setting: null } &&
            mind.Discretionary?.Active is not { Kind: "selfMaintenance" },
            "outcomePending applies only to a successful act step outside discretionary time.");
    }

    // At the limit the oldest unreported result counts as neither a win nor a loss.
    private static Mind Defer(Mind mind, PendingOutcome outcome)
    {
        var known = mind.Delayed ?? new([], []);
        bool full = known.Pending.Length >= MaxDelayedOutcomes;
        return mind with
        {
            Delayed = known with
            {
                Pending = [.. full ? known.Pending[1..] : known.Pending, outcome],
                Dropped = full ? (known.Dropped ?? 0) + 1 : known.Dropped
            }
        };
    }

    internal bool ReportOutcome(DelayedOutcomeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        ModuleCatalog.CheckId(report.ActorId, "actorId");
        _ = World;
        Require(minds.TryGetValue(report.ActorId, out var mind), "Unknown autonomous actor.");
        if (mind!.Delayed?.Settled.FirstOrDefault(s => s.Token == report.Token) is { } prior)
        {
            Require(prior.Success == report.Success && prior.Tick == report.Tick, "Conflicting action outcome.");
            return false;
        }
        Require(mind.RetiredAt == null && ActorDeparted?.Invoke(report.ActorId) != true, "Departed or retired actor.");
        var known = mind.Delayed;
        int at = known == null ? -1 : Array.FindIndex(known.Pending, p => p.Token == report.Token);
        Require(at >= 0, "Unknown or expired action outcome.");
        Require(NetworkTransit?.Invoke(report.ActorId) != true, "Actor is in transit. Report the outcome after arrival.");
        Require(report.Tick == tick, "Action outcome tick must match behavior clock.");
        var pending = known!.Pending[at];
        mind = NoteOutcome(Remember(mind, pending.ActionId, pending.Version, pending.TargetId, report.Success), pending.ActionId, report.Success, pending.Noticed);
        if (!report.Success) mind = ForgetTrial(mind, pending.Tick);
        minds[report.ActorId] = mind with
        {
            Delayed = known with
            {
                Pending = [.. known.Pending[..at], .. known.Pending[(at + 1)..]],
                Settled = [.. known.Settled.TakeLast(MaxDelayedOutcomes - 1), new(report.Token, tick, report.Success)]
            }
        };
        RecordFamilyOutcome(report.ActorId, pending.Family, report.Success, tick);
        WakeHolder(report.ActorId);
        return true;
    }

    private void ValidateDelayedOutcomes(Mind mind)
    {
        if (mind.LastReceipt is { OutcomePending: not null } receipt) ValidateDeferredReceipt(mind, receipt);
        if (mind.Delayed is not { } d) return;
        Require(World.Execution == "host" || mind.Owner is { Revision: > 0 }, "Only a host can defer an action outcome.");
        Require(mind.RetiredAt == null && d.Pending != null && d.Settled != null &&
            d.Pending.Length + d.Settled.Length > 0 && d.Pending.Length <= MaxDelayedOutcomes &&
            d.Settled.Length <= MaxDelayedOutcomes, "Invalid saved action outcomes.");
        // Every pending, settled or dropped result came from a different turn.
        Require(d.Dropped is null or > 0 && (d.Dropped ?? 0) <= mind.Turns - d.Pending!.Length - d.Settled!.Length,
            "Invalid dropped action outcome count.");
        // A result is dropped only at the limit, and reporting the others keeps that many on record.
        Require(d.Dropped == null || d.Pending!.Length + d.Settled!.Length >= MaxDelayedOutcomes, "Invalid dropped action outcome count.");
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        // Every action takes time, so no result comes from tick zero.
        long last = 1;
        foreach (var p in d.Pending!)
        {
            Require(p != null && p.Token is { Length: 64 } && p.Token.All(Uri.IsHexDigit) && tokens.Add(p.Token) &&
                p.Token != mind.Step?.Token && p.Tick >= last && p.Tick <= tick &&
                p.ActionId != null && actions.TryGetValue(p.ActionId, out var rule) &&
                p.Version > 0 && p.Version <= rule.Version && p.TargetId != null && CanDefer(rule, p.Version, p.TargetId) &&
                (p.Family == null || ModuleCatalog.ValidId(p.Family)) && (p.Noticed == null || ValidNotice(p.Noticed)), "Invalid saved pending outcome.");
            last = p!.Tick;
        }
        last = 1;
        foreach (var s in d.Settled!)
        {
            Require(s != null && s.Token is { Length: 64 } && s.Token.All(Uri.IsHexDigit) && tokens.Add(s.Token) &&
                s.Token != mind.Step?.Token && s.Tick >= last && s.Tick <= tick, "Invalid saved settled outcome.");
            last = s!.Tick;
        }
        // A receipt says whether its result was deferred, so the two records must agree.
        if (mind.LastReceipt is { OutcomePending: null } plain)
            Require(!tokens.Contains(plain.Token), "Action outcome was not deferred.");
    }

    // Leisure and trials settle at once. A target keeps its resource, so it also shows what an older version used.
    private bool CanDefer(ActionRule rule, int version, string targetId) =>
        rule.Discretionary != true && targets.TryGetValue(targetId, out var target) &&
        !laws.ContainsKey(target.Last.ResourceId) && (version != rule.Version || target.Last.ResourceId == rule.ResourceId);

    // The last receipt, the last result and the newest pending outcome all describe the same action.
    private void ValidateDeferredReceipt(Mind mind, HostResult receipt)
    {
        var result = mind.LastResult!;
        var step = result.Step!;
        var intent = actors[mind.Profile.ActorId].Last?.Intent is { } i && i.IntentId == receipt.Token ? i : null;
        Require(actions.TryGetValue(step.ActionId!, out var rule) && step.TargetId != null &&
            CanDefer(rule, intent?.Version ?? 0, step.TargetId) &&
            (intent == null || intent.ActionId == step.ActionId && intent.TargetId == step.TargetId), "Invalid deferred receipt.");
        if (mind.RetiredAt != null) return;
        Require(mind.Delayed is { Pending: not null, Settled: not null }, "Lost pending action outcome.");
        if (mind.Delayed!.Settled!.FirstOrDefault(s => s?.Token == receipt.Token) is { } settled)
            Require(settled.Tick >= result.Tick, "Action outcome reported before its action finished.");
        else
            Require(mind.Delayed.Pending!.LastOrDefault() is { } p && p.Token == receipt.Token && p.ActionId == step.ActionId &&
                p.TargetId == step.TargetId && p.Tick == result.Tick && (intent == null || p.Version == intent.Version),
                "Lost pending action outcome.");
    }
}
