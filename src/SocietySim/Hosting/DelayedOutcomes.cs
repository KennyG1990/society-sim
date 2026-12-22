namespace SocietySim.Hosting;

// A finished action whose real result the host will report later. Family is the one an immediate result would credit.
public sealed record PendingOutcome(string Token, string ActionId, int Version, string TargetId, long Tick, string? Family = null);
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
        mind = Remember(mind, pending.ActionId, pending.Version, pending.TargetId, report.Success);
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
        if (mind.LastReceipt is { OutcomePending: not null } receipt)
            Require(mind.RetiredAt != null || mind.Delayed is { Pending: { } waiting, Settled: { } done } &&
                (waiting.Any(p => p?.Token == receipt.Token) || done.Any(s => s?.Token == receipt.Token)),
                "Lost pending action outcome.");
        if (mind.Delayed is not { } d) return;
        Require(mind.RetiredAt == null && d.Pending != null && d.Settled != null &&
            d.Pending.Length + d.Settled.Length > 0 && d.Pending.Length <= MaxDelayedOutcomes &&
            d.Settled.Length <= MaxDelayedOutcomes, "Invalid saved action outcomes.");
        // Every pending, settled or dropped result came from a different turn.
        Require(d.Dropped is null or > 0 && (d.Dropped ?? 0) <= mind.Turns - d.Pending!.Length - d.Settled!.Length,
            "Invalid dropped action outcome count.");
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        long last = 0;
        foreach (var p in d.Pending!)
        {
            Require(p != null && p.Token is { Length: 64 } && p.Token.All(Uri.IsHexDigit) && tokens.Add(p.Token) &&
                p.Token != mind.Step?.Token && p.Tick >= last && p.Tick <= tick &&
                p.ActionId != null && actions.TryGetValue(p.ActionId, out var rule) &&
                p.Version > 0 && p.Version <= rule.Version && p.TargetId != null && targets.ContainsKey(p.TargetId) &&
                (p.Family == null || ModuleCatalog.ValidId(p.Family)), "Invalid saved pending outcome.");
            last = p!.Tick;
        }
        last = 0;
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
}
