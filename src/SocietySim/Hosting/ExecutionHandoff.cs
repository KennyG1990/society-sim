namespace SocietySim.Hosting;

// Revision is per actor. SessionId is a transport fence and never part of a durable action.
public sealed record ExecutorChange(string SessionId, string ActorId, string Executor, long Revision,
    long Batch, long Turns, string? Token = null, bool Unexecuted = false);
public sealed record ExecutionReply(string SessionId, string ActorId, long Revision, string Token, bool Success)
{
    public int? Elapsed { get; init; }
    public WorkProof? Work { get; init; }
    public AssetProof? Asset { get; init; }
    public string? Disposition { get; init; }
    public int? RetryAfterTicks { get; init; }
    public string? ReasonCode { get; init; }
    public bool? ClampNeedUnderflow { get; init; }
    public bool? OutcomePending { get; init; }
}
public sealed record ExecutionView(string SessionId, long Tick, long Batch, string? ActorId = null,
    string? Executor = null, long? Revision = null, long? Turns = null, string? Place = null,
    PendingStep? Step = null, bool? Waiting = null, HostResult? LastReceipt = null);

// Last accepted change, excluding the process fence. Immutable for background capture.
public sealed record ExecutionOwner(string Executor, long Revision, long Batch, long Turns,
    string? Token = null, bool Unexecuted = false);

internal sealed partial class Behavior
{
    private bool HostExecutes(Mind mind) => World.Execution == "host" || mind.Owner?.Executor == "host";

    private void CheckSession(string session, string? supplied)
    {
        Require(World.Execution == "mixed" && supplied == session, "Expected this mixed execution session.");
    }

    public ExecutionView Execution(MindQuery query, string session)
    {
        ArgumentNullException.ThrowIfNull(query);
        Require(World.Execution == "mixed", "Execution handoff requires a mixed habitat.");
        var batch = lastRequest?.Batch ?? 0;
        if (query.ActorId == null) return new(session, tick, batch);
        var mind = minds[query.ActorId];
        return new(session, tick, batch, query.ActorId, mind.Owner!.Executor, mind.Owner.Revision,
            mind.Turns, mind.Place, mind.Step, mind.Waiting, mind.LastReceipt);
    }

    public bool Transfer(ExecutorChange request, string session)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckSession(session, request.SessionId);
        var mind = minds[request.ActorId];
        Require(mind.RetiredAt==null,"Retired actor.");
        var owner = mind.Owner!;
        var next = new ExecutionOwner(request.Executor, request.Revision, request.Batch, request.Turns,
            request.Token, request.Unexecuted);
        Require(request.Revision > 0, "Execution revisions start at one.");
        if (owner == next) return false;
        Require(request.Executor is "host" or "sim" && request.Executor != owner.Executor &&
            request.Revision - 1 == owner.Revision, "Expected the next execution owner and revision.");
        Require(!carrying.ContainsKey(request.ActorId),"Resolve or transfer custody first.");
        Require(!HasBorrowedAsset(request.ActorId), "Return or hand off borrowed assets before changing execution owner.");
        Require(!HasSustainedOccupancy(request.ActorId), "Release sustained occupancy before changing execution owner.");
        Require(request.Batch == (lastRequest?.Batch ?? 0) && request.Turns == mind.Turns &&
            request.Token == mind.Step?.Token, "Stale handoff. Read executionStatus again.");

        // Check the clock even if the batch stopped before popping this actor's due event.
        bool returning = owner.Executor == "host" && mind.Step != null;
        Require(!returning || tick < mind.Due, "Reconcile the due host step before returning control.");
        Require(request.Unexecuted == returning, "Confirm no physical effect only when returning an unfinished step.");

        // Neither queue key nor teacher eligibility changes. A prior owner's receipt has no authority now.
        minds[request.ActorId] = mind with { Owner = next, LastReceipt = null };
        return true;
    }

    public LifeEvent Reply(ExecutionReply reply, string session, ActorIdentities directory, PersonalMemory? memory) =>
        Reply(reply, session, directory, memory, out _);

    internal LifeEvent Reply(ExecutionReply reply, string session, ActorIdentities directory, PersonalMemory? memory, out bool replayed)
    {
        ArgumentNullException.ThrowIfNull(reply);
        CheckSession(session, reply.SessionId);
        var mind = minds[reply.ActorId];
        Require(HostExecutes(mind) && reply.Revision == mind.Owner!.Revision, "Stale host ownership.");
        return ApplyReceipt(new(reply.ActorId, reply.Token, reply.Success)
        {
            Elapsed = reply.Elapsed,
            Work = reply.Work,
            Asset = reply.Asset,
            Disposition = reply.Disposition,
            RetryAfterTicks = reply.RetryAfterTicks,
            ReasonCode = reply.ReasonCode,
            ClampNeedUnderflow = reply.ClampNeedUnderflow,
            OutcomePending = reply.OutcomePending
        }, mind, directory, memory, out replayed);
    }

    private void ValidateOwner(Mind mind, long batch)
    {
        if (World.Execution != "mixed")
        {
            Require(mind.Owner == null, "Fixed execution cannot carry a handoff.");
            return;
        }
        var o = mind.Owner;
        Require(o != null && o.Revision >= 0 && o.Executor == (o.Revision % 2 == 0 ? "sim" : "host") &&
            o.Batch >= 0 && o.Batch <= batch && o.Turns >= 0 && o.Turns <= mind.Turns &&
            (o.Revision > 0 || o == InitialOwner) && (o.Token == null ||
                o.Turns > 0 && o.Token.Length == 64 && o.Token.All(Uri.IsHexDigit)) &&
            o.Unexecuted == (o.Executor == "sim" && o.Token != null), "Invalid saved execution owner.");
        if (o!.Turns == mind.Turns && o.Revision > 0)
        {
            if (mind.Step != null) Require(mind.Step.Token == o.Token, "Handoff step mismatch.");
            else if (o.Token != null) Require(mind.LastResult?.Step?.Token == o.Token, "Lost handoff outcome.");
        }
    }

    private static readonly ExecutionOwner InitialOwner = new("sim", 0, 0, 0);
}
