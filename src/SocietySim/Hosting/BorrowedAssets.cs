namespace SocietySim.Hosting;

/// <summary>Authorized destination site for returning a borrowed asset.</summary>
public sealed record AssetReturnSite(string SiteId, int Preference = 0);

/// <summary>Transfer receipt establishing temporary custody of a reusable asset outside WorkOrder batches and CapacityClaims.</summary>
public sealed record AssetBorrow(
    string AssetId,
    string Kind,
    string OwnerId,
    string LenderId,
    string HolderId,
    string Authority,
    string TransferEventId,
    long Tick,
    string OriginSiteId,
    string InitialCondition,
    long DueTick,
    AssetReturnSite[] ReturnSites,
    string[] PermittedRecipients,
    long? UseUntilTick = null,
    string[]? UseScope = null,
    string? DueOnOrderId = null,
    string? Source = null,
    int Importance = 60,
    string? SessionId = null,
    long? Revision = null)
{
    public bool Equals(AssetBorrow? other) =>
        other is not null &&
        AssetId == other.AssetId &&
        Kind == other.Kind &&
        OwnerId == other.OwnerId &&
        LenderId == other.LenderId &&
        HolderId == other.HolderId &&
        Authority == other.Authority &&
        TransferEventId == other.TransferEventId &&
        Tick == other.Tick &&
        OriginSiteId == other.OriginSiteId &&
        InitialCondition == other.InitialCondition &&
        DueTick == other.DueTick &&
        UseUntilTick == other.UseUntilTick &&
        DueOnOrderId == other.DueOnOrderId &&
        Source == other.Source &&
        Importance == other.Importance &&
        SessionId == other.SessionId &&
        Revision == other.Revision &&
        (ReturnSites == null ? other.ReturnSites == null : other.ReturnSites != null && ReturnSites.SequenceEqual(other.ReturnSites)) &&
        (PermittedRecipients == null ? other.PermittedRecipients == null : other.PermittedRecipients != null && PermittedRecipients.SequenceEqual(other.PermittedRecipients, StringComparer.Ordinal)) &&
        (UseScope == null ? other.UseScope == null : other.UseScope != null && UseScope.SequenceEqual(other.UseScope, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(AssetId, StringComparer.Ordinal);
        hash.Add(Kind, StringComparer.Ordinal);
        hash.Add(OwnerId, StringComparer.Ordinal);
        hash.Add(LenderId, StringComparer.Ordinal);
        hash.Add(HolderId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(TransferEventId, StringComparer.Ordinal);
        hash.Add(Tick);
        hash.Add(OriginSiteId, StringComparer.Ordinal);
        hash.Add(InitialCondition, StringComparer.Ordinal);
        hash.Add(DueTick);
        hash.Add(UseUntilTick);
        hash.Add(DueOnOrderId, StringComparer.Ordinal);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Importance);
        hash.Add(SessionId, StringComparer.Ordinal);
        hash.Add(Revision);
        if (ReturnSites != null) foreach (var s in ReturnSites) hash.Add(s);
        if (PermittedRecipients != null) foreach (var r in PermittedRecipients) hash.Add(r, StringComparer.Ordinal);
        if (UseScope != null) foreach (var u in UseScope) hash.Add(u, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>Custodian-to-custodian relay of an active borrowed asset at a shared site.</summary>
public sealed record AssetHandoff(
    string AssetId,
    string EventId,
    string FromHolderId,
    string ToHolderId,
    string Authority,
    long Tick,
    string SiteId,
    string Condition,
    long LoanRevision,
    bool PossessionConfirmed = true,
    string? Source = null,
    string? SessionId = null,
    long? Revision = null);

/// <summary>Authorized update to permitted return sites, recipients, schedule, or recall status of an active loan.</summary>
public sealed record AssetReturnUpdate(
    string AssetId,
    string Authority,
    long UpdateRevision,
    long Tick,
    AssetReturnSite[]? ReturnSites = null,
    string[]? PermittedRecipients = null,
    long? DueTick = null,
    long? UseUntilTick = null,
    bool? ReturnRequested = null,
    string? SessionId = null,
    long? Revision = null)
{
    public bool Equals(AssetReturnUpdate? other) =>
        other is not null &&
        AssetId == other.AssetId &&
        Authority == other.Authority &&
        UpdateRevision == other.UpdateRevision &&
        Tick == other.Tick &&
        DueTick == other.DueTick &&
        UseUntilTick == other.UseUntilTick &&
        ReturnRequested == other.ReturnRequested &&
        SessionId == other.SessionId &&
        Revision == other.Revision &&
        (ReturnSites == null ? other.ReturnSites == null : other.ReturnSites != null && ReturnSites.SequenceEqual(other.ReturnSites)) &&
        (PermittedRecipients == null ? other.PermittedRecipients == null : other.PermittedRecipients != null && PermittedRecipients.SequenceEqual(other.PermittedRecipients, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(AssetId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(UpdateRevision);
        hash.Add(Tick);
        hash.Add(DueTick);
        hash.Add(UseUntilTick);
        hash.Add(ReturnRequested);
        hash.Add(SessionId, StringComparer.Ordinal);
        hash.Add(Revision);
        if (ReturnSites != null) foreach (var s in ReturnSites) hash.Add(s);
        if (PermittedRecipients != null) foreach (var r in PermittedRecipients) hash.Add(r, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>Host-verified physical state report for wear, loss, or confirmed recovery of an asset.</summary>
public sealed record AssetStateReport(
    string AssetId,
    string EventId,
    string Authority,
    long Tick,
    string SiteId,
    string Condition,
    string State,
    long LoanRevision,
    bool PossessionConfirmed = false,
    string? ActorId = null,
    string? RecipientId = null,
    string? Reason = null,
    string? Source = null);

/// <summary>Committed autonomous step payload for returning a borrowed asset to a permitted recipient.</summary>
public sealed record AssetIntent(
    string AssetId,
    string Kind,
    string OwnerId,
    string LenderId,
    string HolderId,
    string RecipientId,
    string SiteId,
    string ExpectedCondition,
    long LoanRevision,
    string TransferEventId,
    string Source,
    long Survey,
    long IdentityRevision,
    long Started,
    string Mode = "return");

/// <summary>Host physical confirmation receipt for settling a borrowed asset return step.</summary>
public sealed record AssetProof(
    string AssetId,
    string HolderId,
    string RecipientId,
    string SiteId,
    string Condition,
    string Source,
    long LoanRevision,
    bool PossessionConfirmed = true,
    string? Failure = null);

/// <summary>Read-only projection of an active asset loan.</summary>
public sealed record AssetLoanView(
    string LenderId,
    string HolderId,
    string Authority,
    string TransferEventId,
    long BorrowedAt,
    long DueTick,
    long? UseUntilTick,
    string[]? UseScope,
    string? DueOnOrderId,
    string Source,
    int Importance,
    AssetReturnSite[] ReturnSites,
    string[] PermittedRecipients,
    long UpdateRevision,
    bool ReturnRequested,
    string? Obstacle = null,
    string? LastFailure = null)
{
    public bool Equals(AssetLoanView? other) =>
        other is not null &&
        LenderId == other.LenderId &&
        HolderId == other.HolderId &&
        Authority == other.Authority &&
        TransferEventId == other.TransferEventId &&
        BorrowedAt == other.BorrowedAt &&
        DueTick == other.DueTick &&
        UseUntilTick == other.UseUntilTick &&
        DueOnOrderId == other.DueOnOrderId &&
        Source == other.Source &&
        Importance == other.Importance &&
        UpdateRevision == other.UpdateRevision &&
        ReturnRequested == other.ReturnRequested &&
        Obstacle == other.Obstacle &&
        LastFailure == other.LastFailure &&
        ReturnSites.SequenceEqual(other.ReturnSites) &&
        PermittedRecipients.SequenceEqual(other.PermittedRecipients, StringComparer.Ordinal) &&
        (UseScope == null ? other.UseScope == null : other.UseScope != null && UseScope.SequenceEqual(other.UseScope, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(LenderId, StringComparer.Ordinal);
        hash.Add(HolderId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(TransferEventId, StringComparer.Ordinal);
        hash.Add(BorrowedAt);
        hash.Add(DueTick);
        hash.Add(UseUntilTick);
        hash.Add(DueOnOrderId, StringComparer.Ordinal);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Importance);
        hash.Add(UpdateRevision);
        hash.Add(ReturnRequested);
        hash.Add(Obstacle, StringComparer.Ordinal);
        hash.Add(LastFailure, StringComparer.Ordinal);
        foreach (var s in ReturnSites) hash.Add(s);
        foreach (var r in PermittedRecipients) hash.Add(r, StringComparer.Ordinal);
        if (UseScope != null) foreach (var u in UseScope) hash.Add(u, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>Recorded completed return of a borrowed asset.</summary>
public sealed record AssetReturnRecord(
    string HolderId,
    string RecipientId,
    string SiteId,
    string Condition,
    long Tick,
    long LoanRevision,
    string Token,
    string Source);

/// <summary>Consolidated status view for a tracked reusable asset.</summary>
public sealed record AssetView(
    string AssetId,
    string Kind,
    string OwnerId,
    string HolderId,
    string SiteId,
    string Condition,
    string Status,
    long LoanRevision,
    AssetLoanView? ActiveLoan,
    AssetReturnRecord? LastReturn,
    bool UseRightsActive,
    bool ReturnDue,
    string Recommendation,
    string? Blocker = null,
    string? Recovery = null);

public sealed record AssetQuery(string? AssetId = null, string? HolderId = null, string? OwnerId = null, string? LenderId = null);

public sealed record AssetStatusView(AssetView[] Assets)
{
    public bool Equals(AssetStatusView? other) =>
        other is not null && Assets.SequenceEqual(other.Assets);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var a in Assets) hash.Add(a);
        return hash.ToHashCode();
    }
}

internal sealed record AssetRefusal(string SiteId, long Survey, string Reason, string? RecipientId = null);

internal sealed record AssetLoanState(
    string LenderId,
    string HolderId,
    string Authority,
    string TransferEventId,
    long BorrowedAt,
    long DueTick,
    string Source,
    int Importance,
    AssetReturnSite[] ReturnSites,
    string[] PermittedRecipients,
    long UpdateRevision,
    bool ReturnRequested,
    AssetBorrow LastBorrow,
    long? UseUntilTick = null,
    string[]? UseScope = null,
    string? DueOnOrderId = null,
    string? Obstacle = null,
    string? LastFailure = null,
    AssetRefusal[]? Refusals = null,
    long? DueNotifiedAt = null,
    bool OrderEnded = false,
    AssetHandoff? LastHandoff = null,
    AssetReturnUpdate? LastUpdate = null)
{
    public bool Equals(AssetLoanState? other) =>
        other is not null &&
        LenderId == other.LenderId &&
        HolderId == other.HolderId &&
        Authority == other.Authority &&
        TransferEventId == other.TransferEventId &&
        BorrowedAt == other.BorrowedAt &&
        DueTick == other.DueTick &&
        UseUntilTick == other.UseUntilTick &&
        DueOnOrderId == other.DueOnOrderId &&
        Source == other.Source &&
        Importance == other.Importance &&
        UpdateRevision == other.UpdateRevision &&
        ReturnRequested == other.ReturnRequested &&
        Obstacle == other.Obstacle &&
        LastFailure == other.LastFailure &&
        DueNotifiedAt == other.DueNotifiedAt &&
        OrderEnded == other.OrderEnded &&
        LastBorrow == other.LastBorrow &&
        LastHandoff == other.LastHandoff &&
        LastUpdate == other.LastUpdate &&
        ReturnSites.SequenceEqual(other.ReturnSites) &&
        PermittedRecipients.SequenceEqual(other.PermittedRecipients, StringComparer.Ordinal) &&
        (UseScope == null ? other.UseScope == null : other.UseScope != null && UseScope.SequenceEqual(other.UseScope, StringComparer.Ordinal)) &&
        (Refusals == null ? other.Refusals == null : other.Refusals != null && Refusals.SequenceEqual(other.Refusals));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(LenderId, StringComparer.Ordinal);
        hash.Add(HolderId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(TransferEventId, StringComparer.Ordinal);
        hash.Add(BorrowedAt);
        hash.Add(DueTick);
        hash.Add(UseUntilTick);
        hash.Add(DueOnOrderId, StringComparer.Ordinal);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Importance);
        hash.Add(UpdateRevision);
        hash.Add(ReturnRequested);
        hash.Add(Obstacle, StringComparer.Ordinal);
        hash.Add(LastFailure, StringComparer.Ordinal);
        hash.Add(DueNotifiedAt);
        hash.Add(OrderEnded);
        hash.Add(LastBorrow);
        hash.Add(LastHandoff);
        hash.Add(LastUpdate);
        foreach (var s in ReturnSites) hash.Add(s);
        foreach (var r in PermittedRecipients) hash.Add(r, StringComparer.Ordinal);
        if (UseScope != null) foreach (var u in UseScope) hash.Add(u, StringComparer.Ordinal);
        if (Refusals != null) foreach (var rf in Refusals) hash.Add(rf);
        return hash.ToHashCode();
    }
}

internal sealed record AssetRecord(
    string AssetId,
    string Kind,
    string OwnerId,
    string HolderId,
    string SiteId,
    string Condition,
    string Status,
    long LoanRevision,
    AssetLoanState? ActiveLoan = null,
    AssetReturnRecord? LastReturn = null,
    AssetStateReport? LastReport = null);

internal sealed record AssetImage(AssetRecord[] Assets, string[] UsedEvents, string Digest)
{
    /// <summary>Events of the saved tick, counted only while the event list is at least half full.</summary>
    public int? EventsThisTick { get; init; }

    /// <summary>Returned assets dropped from a full list. A last receipt may still name one.</summary>
    public long? DroppedAssets { get; init; }

    public bool Equals(AssetImage? other) =>
        other is not null &&
        Digest == other.Digest &&
        EventsThisTick == other.EventsThisTick &&
        DroppedAssets == other.DroppedAssets &&
        Assets.SequenceEqual(other.Assets) &&
        UsedEvents.SequenceEqual(other.UsedEvents, StringComparer.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Digest, StringComparer.Ordinal);
        hash.Add(EventsThisTick);
        hash.Add(DroppedAssets);
        foreach (var a in Assets) hash.Add(a);
        foreach (var e in UsedEvents) hash.Add(e, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed partial class EngineSession
{
    public bool BorrowAsset(AssetBorrow input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsAssetBorrowReplay(input))
        {
            if (NetworkInTransit(input.HolderId) || NetworkInTransit(input.LenderId) || NetworkInTransit(input.OwnerId))
                throw new ArgumentException("In-transit participant cannot transfer borrowed asset custody.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Asset borrow predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.BorrowAsset(input, executionSession, identities!), input.Tick, "behavior",
            "borrowAsset", actorId: input.HolderId, otherActorId: input.LenderId, siteId: input.OriginSiteId,
            subjectId: input.AssetId, referenceId: input.TransferEventId);
    }

    public bool HandoffAsset(AssetHandoff input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsAssetHandoffReplay(input))
        {
            if (NetworkInTransit(input.FromHolderId) || NetworkInTransit(input.ToHolderId))
                throw new ArgumentException("In-transit participant cannot hand off borrowed assets.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Asset handoff predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.HandoffAsset(input, executionSession, identities!), input.Tick, "behavior",
            "handoffAsset", actorId: input.FromHolderId, otherActorId: input.ToHolderId, siteId: input.SiteId,
            subjectId: input.AssetId, referenceId: input.EventId);
    }

    public bool UpdateAssetReturn(AssetReturnUpdate input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsAssetReturnUpdateReplay(input))
        {
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Asset return update predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.UpdateAssetReturn(input, executionSession, identities!), input.Tick, "behavior",
            "updateAssetReturn", subjectId: input.AssetId);
    }

    public bool ReportAssetState(AssetStateReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsAssetStateReportReplay(input))
        {
            if (input.ActorId != null && NetworkInTransit(input.ActorId))
                throw new ArgumentException("In-transit participant cannot report local asset state.");
            if (input.RecipientId != null && NetworkInTransit(input.RecipientId))
                throw new ArgumentException("In-transit recipient cannot accept recovered assets.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Asset state report predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.ReportAssetState(input, identities!), input.Tick, "behavior",
            "reportAssetState", actorId: input.ActorId, otherActorId: input.RecipientId, siteId: input.SiteId,
            subjectId: input.AssetId, referenceId: input.EventId);
    }

    public AssetStatusView AssetStatus(AssetQuery? query = null) =>
        Decisions.AssetStatus(query ?? new(), identities!);
}

internal sealed partial class Behavior
{
    private const int MaxTrackedAssets = 4096, MaxBorrowedPerHolder = 16;
    private const int MaxAssetEvents = 32768, HalfAssetEvents = MaxAssetEvents / 2, AssetEventsPerCleanup = 1024;
    private readonly Dictionary<string, AssetRecord> assets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> borrowedByHolder = new(StringComparer.Ordinal);
    private readonly HashSet<string> usedAssetEvents = new(StringComparer.Ordinal);
    private readonly List<string> assetEventOrder = [];
    private (long Tick, int Count) recentAssetEvents;
    private long droppedAssets;

    private sealed record AssetReturnOffer(string AssetId, AssetRecord Asset, Route Path, string SiteId, string RecipientId,
        FacilityReport Report, long Score, bool Immediate);

    internal bool HasBorrowedAsset(string actorId) =>
        borrowedByHolder.TryGetValue(actorId, out var set) && set.Count > 0;

    internal bool HasAvailableAssetAt(string siteId) =>
        assets.Values.Any(a => a.Status == "available" && a.SiteId == siteId);

    private static bool IsMissingCondition(string condition) =>
        string.Equals(condition, "missing", StringComparison.OrdinalIgnoreCase);

    private static AssetReturnSite[] NormalizeReturnSites(AssetReturnSite[]? sitesList, Dictionary<string, Site> knownSites,
        HashSet<string>? retired, bool checkRetired)
    {
        if (sitesList == null || sitesList.Length is 0 or > 16)
            throw new ArgumentException("Supply 1 to 16 return sites.");
        var seen = new HashSet<string>(sitesList.Length, StringComparer.Ordinal);
        var copy = new AssetReturnSite[sitesList.Length];
        for (int i = 0; i < sitesList.Length; i++)
        {
            var entry = sitesList[i] ?? throw new ArgumentNullException(nameof(sitesList));
            ModuleCatalog.CheckId(entry.SiteId, "siteId");
            Require(knownSites.ContainsKey(entry.SiteId) && (!checkRetired || !(retired?.Contains(entry.SiteId) ?? false)),
                "Unknown or retired return site.");
            Require(seen.Add(entry.SiteId), "Duplicate asset return site.");
            Require(entry.Preference is >= -1000 and <= 1000, "Invalid return site preference.");
            copy[i] = entry with { };
        }
        return copy;
    }

    private static string[] NormalizeRecipients(string[]? recipients, ActorIdentities ids)
    {
        if (recipients == null || recipients.Length is 0 or > 16)
            throw new ArgumentException("Supply 1 to 16 permitted recipients.");
        var seen = new HashSet<string>(recipients.Length, StringComparer.Ordinal);
        var copy = new string[recipients.Length];
        for (int i = 0; i < recipients.Length; i++)
        {
            string r = recipients[i];
            ModuleCatalog.CheckId(r, "recipientId");
            Require(ids.Known(r), "Permitted asset recipient is not registered.");
            Require(seen.Add(r), "Duplicate permitted recipient.");
            copy[i] = r;
        }
        return copy;
    }

    private static string[]? NormalizeUseScope(string[]? scope)
    {
        if (scope == null) return null;
        if (scope.Length is 0 or > 16)
            throw new ArgumentException("Supply 1 to 16 use-scope entries.");
        var seen = new HashSet<string>(scope.Length, StringComparer.Ordinal);
        var copy = new string[scope.Length];
        for (int i = 0; i < scope.Length; i++)
        {
            ModuleCatalog.CheckId(scope[i], "useScope");
            Require(seen.Add(scope[i]), "Duplicate useScope entry.");
            copy[i] = scope[i];
        }
        return copy;
    }

    private static AssetReturnSite[] CopyReturnSites(AssetReturnSite[] list)
    {
        var copy = new AssetReturnSite[list.Length];
        for (int i = 0; i < list.Length; i++) copy[i] = list[i] with { };
        return copy;
    }

    private static AssetLoanView? CopyAssetLoanView(AssetLoanState? l) => l == null ? null : new(
        l.LenderId, l.HolderId, l.Authority, l.TransferEventId, l.BorrowedAt, l.DueTick, l.UseUntilTick,
        l.UseScope?.ToArray(), l.DueOnOrderId, l.Source, l.Importance,
        CopyReturnSites(l.ReturnSites), [.. l.PermittedRecipients],
        l.UpdateRevision, l.ReturnRequested, l.Obstacle, l.LastFailure);

    private void TrackBorrowedAsset(string holderId, string assetId)
    {
        if (borrowedByHolder.TryGetValue(holderId, out var existing))
        {
            HeldAssetLimit.Require(existing.Count, holderId);
            existing.Add(assetId);
            return;
        }
        borrowedByHolder.Add(holderId, new HashSet<string>(StringComparer.Ordinal) { assetId });
    }

    private void UntrackBorrowedAsset(string holderId, string assetId)
    {
        if (!borrowedByHolder.TryGetValue(holderId, out var set)) return;
        set.Remove(assetId);
        if (set.Count == 0) borrowedByHolder.Remove(holderId);
    }

    // Counts this tick's events once the list is half full. Before that they can never be old enough to drop.
    private int AssetEventsThisTick => recentAssetEvents.Tick == tick ? recentAssetEvents.Count : 0;

    // With less than half the list from this tick, more than enough older events are free: a tracked asset needs three at most.
    private void EnsureAssetEventCapacity() =>
        Require(usedAssetEvents.Count < MaxAssetEvents || AssetEventsThisTick < HalfAssetEvents, "Asset event log limit reached.");

    private void RecordAssetEvent(string eventId)
    {
        if (usedAssetEvents.Count >= MaxAssetEvents) DropOldAssetEvents();
        if (usedAssetEvents.Count >= HalfAssetEvents)
            recentAssetEvents = (tick, Math.Min(AssetEventsThisTick + 1, HalfAssetEvents));
        usedAssetEvents.Add(eventId);
        assetEventOrder.Add(eventId);
    }

    // Every asset request must carry the current tick, so a request from an earlier one cannot come back once its event is gone.
    private void DropOldAssetEvents()
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in assets.Values)
        {
            if (a.ActiveLoan is { } l)
            {
                needed.Add(l.TransferEventId);
                if (l.LastHandoff is { } h) needed.Add(h.EventId);
            }
            if (a.LastReport is { } r) needed.Add(r.EventId);
        }
        int left = AssetEventsPerCleanup;
        assetEventOrder.RemoveAll(id =>
        {
            if (left == 0 || needed.Contains(id)) return false;
            left--;
            return usedAssetEvents.Remove(id);
        });
    }

    // The asset returned longest ago makes room. One on loan or missing is still owed to someone and never goes.
    private bool AssetCanGo(AssetRecord a) => a.Status == "available" && a.LastReturn!.Tick < tick;

    private AssetRecord? OldestReturnedAsset()
    {
        AssetRecord? oldest = null;
        foreach (var a in assets.Values)
            if (AssetCanGo(a) && (oldest == null || a.LastReturn!.Tick < oldest.LastReturn!.Tick ||
                (a.LastReturn.Tick == oldest.LastReturn.Tick && string.CompareOrdinal(a.AssetId, oldest.AssetId) < 0)))
                oldest = a;
        return oldest;
    }

    internal bool IsAssetBorrowReplay(AssetBorrow r) =>
        !string.IsNullOrEmpty(r.AssetId) &&
        assets.TryGetValue(r.AssetId, out var a) &&
        a.ActiveLoan?.LastBorrow == (r with { SessionId = null });

    internal bool IsAssetHandoffReplay(AssetHandoff r) =>
        !string.IsNullOrEmpty(r.AssetId) &&
        assets.TryGetValue(r.AssetId, out var a) &&
        a.ActiveLoan?.LastHandoff == (r with { SessionId = null });

    internal bool IsAssetReturnUpdateReplay(AssetReturnUpdate r) =>
        !string.IsNullOrEmpty(r.AssetId) &&
        assets.TryGetValue(r.AssetId, out var a) &&
        a.ActiveLoan?.LastUpdate == (r with { SessionId = null });

    internal bool IsAssetStateReportReplay(AssetStateReport r) =>
        !string.IsNullOrEmpty(r.AssetId) &&
        assets.TryGetValue(r.AssetId, out var a) && a.LastReport == r;

    private bool IsRecipientActiveAtSite(string recipientId, string holderId, string siteId, ActorIdentities ids)
    {
        if (recipientId == holderId || !ids.Known(recipientId)) return false;
        if (ActorDeparted?.Invoke(recipientId) == true || NetworkTransit?.Invoke(recipientId) == true) return false;
        if (minds.TryGetValue(recipientId, out var rm))
            return rm.RetiredAt == null && rm.Place == siteId;
        return true;
    }

    private bool IsRecipientPotentiallyAvailable(string recipientId, string holderId, ActorIdentities ids)
    {
        if (recipientId == holderId || !ids.Known(recipientId)) return false;
        if (ActorDeparted?.Invoke(recipientId) == true || NetworkTransit?.Invoke(recipientId) == true) return false;
        return !minds.TryGetValue(recipientId, out var rm) || rm.RetiredAt == null;
    }

    private string[] OrderedCandidateRecipients(AssetLoanState loan)
    {
        var list = new List<string>(loan.PermittedRecipients.Length);
        if (Array.IndexOf(loan.PermittedRecipients, loan.LenderId) >= 0)
            list.Add(loan.LenderId);
        foreach (var rec in loan.PermittedRecipients.Order(StringComparer.Ordinal))
            if (rec != loan.LenderId) list.Add(rec);
        return list.ToArray();
    }

    private bool IsDueOrderEndedForHolder(string orderId, string holderId)
    {
        if (!batches.TryGetValue(orderId, out var b)) return true;
        return b.Holder != holderId ||
            b.Unclaimed == true ||
            b.Returned != null ||
            b.Last?.Kind is "delivered" or "cancelled" ||
            b.ConditionTerminal == true ||
            b.OperationProgress?.View.State == "abandoned" ||
            (b.ConditionExpiresAt is long ce && tick >= ce);
    }

    private bool IsAssetReturnDue(AssetRecord asset, string holderId)
    {
        if (asset.Status is not ("borrowed" or "missing") || asset.ActiveLoan is not { } loan) return false;
        return loan.OrderEnded ||
            tick >= loan.DueTick ||
            (loan.UseUntilTick is long u && tick >= u) ||
            loan.ReturnRequested ||
            (loan.DueOnOrderId is string oid && IsDueOrderEndedForHolder(oid, holderId));
    }

    private void WakeAssetHolder(string actorId)
    {
        if (minds.TryGetValue(actorId, out var m) && m.Step == null && !m.Waiting && m.RetiredAt == null && DecidesAt(m) > tick)
        {
            queue.Remove(Key(m));
            Schedule(m with { Due = tick, Priority = Urgency(m.Profile, tick) });
        }
    }

    internal void WakeDueAssetHoldersForOrder(string orderId, string? actorId = null)
    {
        if (assets.Count == 0) return;
        foreach (var assetId in assets.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status is "borrowed" or "missing" && a.ActiveLoan is { } loan &&
                loan.DueOnOrderId == orderId &&
                (actorId == null || a.HolderId == actorId) &&
                !loan.OrderEnded &&
                IsDueOrderEndedForHolder(orderId, a.HolderId))
            {
                assets[assetId] = a with { ActiveLoan = loan with { OrderEnded = true, DueNotifiedAt = null } };
                if (a.Status == "borrowed")
                    WakeAssetHolder(a.HolderId);
            }
        }
    }

    internal void MoveBorrowedAssets(string actorId, string siteId)
    {
        if (assets.Count == 0) return;
        if (borrowedByHolder.TryGetValue(actorId, out var set))
        {
            foreach (var assetId in set.Order(StringComparer.Ordinal).ToArray())
            {
                var a = assets[assetId];
                if (a.Status == "borrowed" && a.SiteId != siteId)
                    assets[assetId] = a with { SiteId = siteId };
            }
        }
        bool activeSite = !retiredSites.Contains(siteId);
        foreach (var assetId in assets.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status == "borrowed" && a.ActiveLoan is { } l &&
                a.HolderId != actorId &&
                activeSite &&
                Array.IndexOf(l.PermittedRecipients, actorId) >= 0 &&
                l.ReturnSites.Any(rs => rs.SiteId == siteId) &&
                IsAssetReturnDue(a, a.HolderId))
            {
                assets[assetId] = a with { ActiveLoan = l with { DueNotifiedAt = null } };
                WakeAssetHolder(a.HolderId);
            }
        }
    }

    internal void WakeDueAssetHoldersAtSite(string actorId, string siteId)
    {
        if (!borrowedByHolder.TryGetValue(actorId, out var set) || set.Count == 0) return;
        bool woken = false;
        foreach (var assetId in set.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status == "borrowed" && a.ActiveLoan is { } l &&
                l.ReturnSites.Any(rs => rs.SiteId == siteId) &&
                IsAssetReturnDue(a, actorId))
            {
                assets[assetId] = a with { ActiveLoan = l with { DueNotifiedAt = null } };
                woken = true;
            }
        }
        if (woken) WakeAssetHolder(actorId);
    }

    internal void WakeDueAssetHoldersOnMapChange()
    {
        if (assets.Count == 0) return;
        foreach (var assetId in assets.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status == "borrowed" && a.ActiveLoan is { } l && IsAssetReturnDue(a, a.HolderId))
            {
                assets[assetId] = a with { ActiveLoan = l with { DueNotifiedAt = null } };
                WakeAssetHolder(a.HolderId);
            }
        }
    }

    internal bool WakeDueAssetHoldersForHazardRecord(HazardRecord h)
    {
        if (assets.Count == 0) return false;
        bool changed = false;
        foreach (var assetId in assets.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status != "borrowed" || a.ActiveLoan is not { } l || !IsAssetReturnDue(a, a.HolderId)) continue;
            bool relevant = h.Scope == "global" ||
                l.ReturnSites.Any(rs => Array.IndexOf(h.SiteIds, rs.SiteId) >= 0) ||
                (minds.TryGetValue(a.HolderId, out var hm) && Array.IndexOf(h.SiteIds, hm.Place) >= 0);
            if (!relevant) continue;
            if (l.DueNotifiedAt != null)
                assets[assetId] = a with { ActiveLoan = l with { DueNotifiedAt = null } };
            if (minds.TryGetValue(a.HolderId, out var m) && m.RetiredAt == null && m.Step == null && !m.Waiting && DecidesAt(m) > tick)
            {
                WakeAssetHolder(a.HolderId);
                changed = true;
            }
        }
        return changed;
    }

    internal long NextAssetDueTick(long until)
    {
        if (assets.Count == 0) return long.MaxValue;
        long earliest = long.MaxValue;
        foreach (var a in assets.Values)
        {
            if (a.Status != "borrowed" || a.ActiveLoan is not { } l || l.DueNotifiedAt != null) continue;
            if (!minds.TryGetValue(a.HolderId, out var m) || m.RetiredAt != null || m.Step != null || m.Waiting) continue;
            if (l.DueTick > tick && l.DueTick <= until && l.DueTick < earliest) earliest = l.DueTick;
            if (l.UseUntilTick is long u && u > tick && u <= until && u < earliest) earliest = u;
            if (l.DueOnOrderId != null && batches.TryGetValue(l.DueOnOrderId, out var ob) &&
                ob.ConditionExpiresAt is long ce && ce > tick && ce <= until && ce < earliest) earliest = ce;
        }
        return earliest;
    }

    internal long NextActorAssetDueTick(string actorId)
    {
        if (!borrowedByHolder.TryGetValue(actorId, out var set) || set.Count == 0) return long.MaxValue;
        long earliest = long.MaxValue;
        foreach (var assetId in set)
        {
            var a = assets[assetId];
            if (a.Status != "borrowed" || a.ActiveLoan is not { } l || l.DueNotifiedAt != null) continue;
            if (l.DueTick > tick && l.DueTick < earliest) earliest = l.DueTick;
            if (l.UseUntilTick is long u && u > tick && u < earliest) earliest = u;
            if (l.DueOnOrderId != null && batches.TryGetValue(l.DueOnOrderId, out var ob) &&
                ob.ConditionExpiresAt is long ce && ce > tick && ce < earliest) earliest = ce;
        }
        return earliest;
    }

    internal bool WakeDueAssetHolders()
    {
        if (assets.Count == 0) return false;
        bool woke = false;
        foreach (var assetId in assets.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (a.Status != "borrowed" || a.ActiveLoan is not { } l) continue;
            if (!IsAssetReturnDue(a, a.HolderId)) continue;
            bool orderEnded = l.OrderEnded || (l.DueOnOrderId is string oid && IsDueOrderEndedForHolder(oid, a.HolderId));
            if (l.DueNotifiedAt != null)
            {
                if (orderEnded && !l.OrderEnded)
                    assets[assetId] = a with { ActiveLoan = l with { OrderEnded = true } };
                continue;
            }
            if (minds.TryGetValue(a.HolderId, out var m) && m.RetiredAt == null && m.Step == null && !m.Waiting)
            {
                assets[assetId] = a with { ActiveLoan = l with { DueNotifiedAt = tick, OrderEnded = orderEnded } };
                if (DecidesAt(m) > tick)
                {
                    WakeAssetHolder(a.HolderId);
                    woke = true;
                }
            }
        }
        return woke;
    }

    internal bool BorrowAsset(AssetBorrow r, string session, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(r);
        _ = World;
        ModuleCatalog.CheckId(r.AssetId, "assetId");
        ModuleCatalog.CheckId(r.Kind, "kind");
        ModuleCatalog.CheckId(r.OwnerId, "ownerId");
        ModuleCatalog.CheckId(r.LenderId, "lenderId");
        ModuleCatalog.CheckId(r.HolderId, "holderId");
        ModuleCatalog.CheckId(r.Authority, "authority");
        ModuleCatalog.CheckId(r.TransferEventId, "transferEventId");
        ModuleCatalog.CheckId(r.OriginSiteId, "originSiteId");
        ModuleCatalog.CheckId(r.InitialCondition, "initialCondition");
        Require(!IsMissingCondition(r.InitialCondition), "Cannot borrow an asset in missing condition.");
        if (r.Source != null) ModuleCatalog.CheckId(r.Source, "source");
        if (r.DueOnOrderId != null) ModuleCatalog.CheckId(r.DueOnOrderId, "dueOnOrderId");
        Require(r.Importance is >= 0 and <= 1000, "Invalid asset importance.");

        if (!minds.TryGetValue(r.HolderId, out var m))
            throw new ArgumentException("Unknown asset borrower.");
        if (World.Execution == "mixed") CheckSession(session, r.SessionId);
        else Require(r.SessionId == null, "Unexpected execution session.");

        var durable = r with
        {
            ReturnSites = NormalizeReturnSites(r.ReturnSites, sites, retiredSites, checkRetired: false),
            PermittedRecipients = NormalizeRecipients(r.PermittedRecipients, ids),
            UseScope = NormalizeUseScope(r.UseScope),
            SessionId = null
        };
        Require(durable.PermittedRecipients.Any(rec => rec != r.HolderId),
            "Permitted recipients must include at least one custodian other than the borrower.");

        AssetRecord? dropped = null;
        if (assets.TryGetValue(r.AssetId, out var existing))
        {
            if (existing.ActiveLoan?.LastBorrow == durable) return false;
            Require(existing.Status == "available", "Borrowed or missing asset cannot be checked out again.");
            Require(r.Kind == existing.Kind && r.OwnerId == existing.OwnerId &&
                r.OriginSiteId == existing.SiteId && r.InitialCondition == existing.Condition &&
                (r.LenderId == existing.HolderId || r.LenderId == existing.OwnerId),
                "Checkout metadata, location, or condition contradicts current singleton asset state.");
        }
        else
        {
            if (assets.Count >= MaxTrackedAssets)
                dropped = OldestReturnedAsset() ?? throw new ArgumentException(AssetLimit.Reached());
            Require(sites.ContainsKey(r.OriginSiteId) && !retiredSites.Contains(r.OriginSiteId),
                "Unknown or retired origin site.");
        }
        foreach (var rs in durable.ReturnSites)
            Require(!retiredSites.Contains(rs.SiteId), "Unknown or retired return site.");

        Require(!usedAssetEvents.Contains(r.TransferEventId), "Conflicting or duplicate asset transfer event.");
        EnsureAssetEventCapacity();
        Require(r.Tick == tick && r.DueTick >= r.Tick && r.DueTick <= MaxTick &&
            (r.UseUntilTick == null || (r.UseUntilTick.Value >= r.Tick && r.UseUntilTick.Value <= r.DueTick)),
            "Invalid asset borrow schedule.");
        if (r.DueOnOrderId != null)
            Require(batches.ContainsKey(r.DueOnOrderId) && !IsDueOrderEndedForHolder(r.DueOnOrderId, r.HolderId),
                "DueOnOrderId must reference an active order held by the borrower.");
        Require(r.Revision == m.Owner?.Revision && HostExecutes(m) && m.RetiredAt == null &&
            m.Place == r.OriginSiteId && m.Step == null && !m.Waiting &&
            r.LenderId != r.HolderId && ids.Known(r.OwnerId) &&
            IsRecipientActiveAtSite(r.LenderId, r.HolderId, r.OriginSiteId, ids) &&
            ActorDeparted?.Invoke(r.HolderId) != true,
            "Invalid borrower, lender, owner, or holder custody state.");

        string effSource = r.Source ?? r.Authority;
        long nextRev = (existing?.LoanRevision ?? 0) + 1;
        var loan = new AssetLoanState(
            r.LenderId, r.HolderId, r.Authority, r.TransferEventId, r.Tick, r.DueTick,
            effSource, r.Importance, durable.ReturnSites, durable.PermittedRecipients,
            0, false, durable, r.UseUntilTick, durable.UseScope, r.DueOnOrderId);

        var updated = new AssetRecord(
            r.AssetId, r.Kind, r.OwnerId, r.HolderId, r.OriginSiteId, r.InitialCondition,
            "borrowed", nextRev, loan, existing?.LastReturn, existing?.LastReport);

        TrackBorrowedAsset(r.HolderId, r.AssetId);
        if (dropped != null)
        {
            assets.Remove(dropped.AssetId);
            droppedAssets++;
        }
        assets[r.AssetId] = updated;
        RecordAssetEvent(r.TransferEventId);
        WakeAssetHolder(r.HolderId);
        WakeSustainedActor(r.HolderId);
        return true;
    }

    internal bool HandoffAsset(AssetHandoff r, string session, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(r);
        _ = World;
        ModuleCatalog.CheckId(r.AssetId, "assetId");
        ModuleCatalog.CheckId(r.EventId, "eventId");
        ModuleCatalog.CheckId(r.FromHolderId, "fromHolderId");
        ModuleCatalog.CheckId(r.ToHolderId, "toHolderId");
        ModuleCatalog.CheckId(r.Authority, "authority");
        ModuleCatalog.CheckId(r.SiteId, "siteId");
        ModuleCatalog.CheckId(r.Condition, "condition");
        if (r.Source != null) ModuleCatalog.CheckId(r.Source, "source");

        if (!assets.TryGetValue(r.AssetId, out var asset))
            throw new ArgumentException("Unknown borrowed asset.");
        if (World.Execution == "mixed") CheckSession(session, r.SessionId);
        else Require(r.SessionId == null, "Unexpected execution session.");
        var durable = r with { SessionId = null };
        if (asset.ActiveLoan?.LastHandoff == durable) return false;

        if (!minds.TryGetValue(r.FromHolderId, out var from) || !minds.TryGetValue(r.ToHolderId, out var to))
            throw new ArgumentException("Unknown handoff participant.");

        Require(!usedAssetEvents.Contains(r.EventId), "Duplicate asset handoff event.");
        EnsureAssetEventCapacity();
        if (asset.Status != "borrowed" || asset.ActiveLoan is not { } loan ||
            r.LoanRevision != asset.LoanRevision || r.Authority != loan.Authority ||
            (r.Source != null && r.Source != loan.Source))
            throw new ArgumentException("Unauthorized or mismatched asset loan for handoff.");
        Require(r.Tick == tick && r.PossessionConfirmed && !IsMissingCondition(r.Condition) &&
            r.FromHolderId == asset.HolderId && r.ToHolderId != r.FromHolderId && r.ToHolderId != loan.LenderId &&
            loan.PermittedRecipients.Any(rec => rec != r.ToHolderId) &&
            ids.Known(r.ToHolderId) && HostExecutes(from) && HostExecutes(to) &&
            r.Revision == from.Owner?.Revision &&
            from.RetiredAt == null && to.RetiredAt == null &&
            ActorDeparted?.Invoke(r.FromHolderId) != true && ActorDeparted?.Invoke(r.ToHolderId) != true &&
            from.Place == r.SiteId && to.Place == r.SiteId && !retiredSites.Contains(r.SiteId) &&
            from.Step == null && !from.Waiting && to.Step == null && !to.Waiting,
            "Custodian handoff requires mutual presence, idle step, and confirmed physical possession.");

        long nextRev = asset.LoanRevision + 1;
        TrackBorrowedAsset(r.ToHolderId, r.AssetId);
        UntrackBorrowedAsset(r.FromHolderId, r.AssetId);
        var nextLoan = loan with
        {
            HolderId = r.ToHolderId,
            Obstacle = null,
            LastFailure = null,
            Refusals = null,
            DueNotifiedAt = null,
            OrderEnded = false,
            LastHandoff = durable
        };
        assets[r.AssetId] = asset with
        {
            HolderId = r.ToHolderId,
            SiteId = r.SiteId,
            Condition = r.Condition,
            LoanRevision = nextRev,
            ActiveLoan = nextLoan
        };
        RecordAssetEvent(r.EventId);
        WakeAssetHolder(r.ToHolderId);
        return true;
    }

    internal bool UpdateAssetReturn(AssetReturnUpdate r, string session, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(r);
        _ = World;
        ModuleCatalog.CheckId(r.AssetId, "assetId");
        ModuleCatalog.CheckId(r.Authority, "authority");
        if (!assets.TryGetValue(r.AssetId, out var asset))
            throw new ArgumentException("Unknown borrowed asset.");
        if (asset.Status is not ("borrowed" or "missing") || asset.ActiveLoan is not { } loan)
            throw new ArgumentException("Only active asset loans can update return terms.");

        if (!minds.TryGetValue(asset.HolderId, out var m))
            throw new ArgumentException("Unknown asset holder.");
        if (World.Execution == "mixed") CheckSession(session, r.SessionId);
        else Require(r.SessionId == null, "Unexpected execution session.");

        var normSites = r.ReturnSites == null ? null : NormalizeReturnSites(r.ReturnSites, sites, retiredSites, checkRetired: false);
        var normRecs = r.PermittedRecipients == null ? null : NormalizeRecipients(r.PermittedRecipients, ids);
        var durable = r with
        {
            ReturnSites = normSites,
            PermittedRecipients = normRecs,
            SessionId = null
        };
        if (loan.LastUpdate == durable) return false;
        if (normSites != null)
            foreach (var rs in normSites)
                Require(!retiredSites.Contains(rs.SiteId), "Unknown or retired return site.");

        long nextDue = r.DueTick ?? loan.DueTick;
        long? nextUseUntil = r.UseUntilTick ?? loan.UseUntilTick;
        var nextRecs = normRecs ?? loan.PermittedRecipients;
        Require(r.Tick == tick && r.Authority == loan.Authority && r.Revision == m.Owner?.Revision &&
            r.UpdateRevision > 0 && r.UpdateRevision - 1 == loan.UpdateRevision &&
            (r.DueTick == null || (r.DueTick.Value >= tick && r.DueTick.Value <= MaxTick)) &&
            (r.UseUntilTick == null || (r.UseUntilTick.Value >= tick && r.UseUntilTick.Value <= MaxTick)) &&
            nextDue >= loan.BorrowedAt && nextDue <= MaxTick &&
            (nextUseUntil == null || (nextUseUntil.Value >= loan.BorrowedAt && nextUseUntil.Value <= nextDue)) &&
            nextRecs.Any(rec => rec != asset.HolderId) &&
            m.Step?.Asset?.AssetId != r.AssetId,
            "Invalid return update revision, schedule, recipients, or in-flight asset return step.");

        var nextLoan = loan with
        {
            ReturnSites = normSites ?? loan.ReturnSites,
            PermittedRecipients = normRecs ?? loan.PermittedRecipients,
            DueTick = r.DueTick ?? loan.DueTick,
            UseUntilTick = r.UseUntilTick ?? loan.UseUntilTick,
            ReturnRequested = r.ReturnRequested ?? loan.ReturnRequested,
            UpdateRevision = r.UpdateRevision,
            LastFailure = null,
            Refusals = null,
            DueNotifiedAt = null,
            LastUpdate = durable
        };
        assets[r.AssetId] = asset with { ActiveLoan = nextLoan };
        if (IsAssetReturnDue(assets[r.AssetId], asset.HolderId))
        {
            WakeAssetHolder(asset.HolderId);
            WakeSustainedActor(asset.HolderId);
        }
        return true;
    }

    internal bool ReportAssetState(AssetStateReport r, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(r);
        _ = World;
        ModuleCatalog.CheckId(r.AssetId, "assetId");
        ModuleCatalog.CheckId(r.EventId, "eventId");
        ModuleCatalog.CheckId(r.Authority, "authority");
        ModuleCatalog.CheckId(r.SiteId, "siteId");
        ModuleCatalog.CheckId(r.Condition, "condition");
        Require(r.State is "worn" or "missing" or "recovered", "State must be worn, missing, or recovered.");
        if (r.ActorId != null) ModuleCatalog.CheckId(r.ActorId, "actorId");
        if (r.RecipientId != null) ModuleCatalog.CheckId(r.RecipientId, "recipientId");
        if (r.Reason != null) ModuleCatalog.CheckId(r.Reason, "reason");
        if (r.Source != null) ModuleCatalog.CheckId(r.Source, "source");

        if (!assets.TryGetValue(r.AssetId, out var asset))
            throw new ArgumentException("Unknown borrowed asset.");
        if (asset.LastReport == r) return false;
        Require(!usedAssetEvents.Contains(r.EventId), "Duplicate asset state event.");
        EnsureAssetEventCapacity();
        Require(r.Tick == tick && r.LoanRevision == asset.LoanRevision &&
            sites.ContainsKey(r.SiteId) && !retiredSites.Contains(r.SiteId),
            "Invalid clock, loan revision, or site for asset state report.");
        if (asset.ActiveLoan is not { } loan || r.Authority != loan.Authority ||
            (r.Source != null && r.Source != loan.Source))
            throw new ArgumentException("Unauthorized or mismatched loan for asset state report.");

        if (!minds.TryGetValue(asset.HolderId, out var curHolder))
            throw new ArgumentException("Unknown asset holder.");
        Require(curHolder.Step?.Asset?.AssetId != r.AssetId, "Resolve pending return step before reporting asset state.");
        Require(NetworkTransit?.Invoke(r.ActorId ?? asset.HolderId) != true,
            "In-transit participant cannot report local asset state.");

        if (r.State == "worn")
        {
            Require(asset.Status == "borrowed" && r.PossessionConfirmed && !IsMissingCondition(r.Condition) &&
                r.RecipientId == null && (r.ActorId == null || r.ActorId == asset.HolderId) &&
                curHolder.Place == r.SiteId && HostExecutes(curHolder),
                "Recording wear requires active holder possession.");
            assets[r.AssetId] = asset with
            {
                SiteId = r.SiteId,
                Condition = r.Condition,
                LastReport = r
            };
        }
        else if (r.State == "missing")
        {
            Require(asset.Status == "borrowed" && !r.PossessionConfirmed && IsMissingCondition(r.Condition) &&
                r.RecipientId == null && (r.ActorId == null || r.ActorId == asset.HolderId),
                "Missing state requires unconfirmed possession and missing condition.");
            assets[r.AssetId] = asset with
            {
                Status = "missing",
                Condition = "missing",
                ActiveLoan = loan with { Obstacle = r.Reason ?? "missing" },
                LastReport = r
            };
        }
        else // recovered
        {
            Require(asset.Status == "missing" && r.PossessionConfirmed && !IsMissingCondition(r.Condition),
                "Recovering a missing asset requires confirmed possession and non-missing condition.");
            if (r.RecipientId is string recId)
            {
                string retActor = r.ActorId ?? asset.HolderId;
                Require((r.ActorId == null || (ids.Known(r.ActorId) && ActorDeparted?.Invoke(r.ActorId) != true &&
                        (!minds.TryGetValue(r.ActorId, out var rm) || (rm.RetiredAt == null && rm.Place == r.SiteId)))) &&
                    Array.IndexOf(loan.PermittedRecipients, recId) >= 0 &&
                    IsRecipientActiveAtSite(recId, retActor, r.SiteId, ids),
                    "Recovery return requires an active present actor (if supplied) and active permitted recipient at the recovery site.");
                UntrackBorrowedAsset(asset.HolderId, r.AssetId);
                string token = Hash(new { world, r.AssetId, r.EventId, recId, r.SiteId, tick, asset.LoanRevision });
                var rec = new AssetReturnRecord(retActor, recId, r.SiteId, r.Condition,
                    tick, asset.LoanRevision, token, r.Source ?? loan.Source);
                assets[r.AssetId] = asset with
                {
                    Status = "available",
                    HolderId = recId,
                    SiteId = r.SiteId,
                    Condition = r.Condition,
                    ActiveLoan = null,
                    LastReturn = rec,
                    LastReport = r
                };
            }
            else
            {
                string nextHolder = r.ActorId ?? asset.HolderId;
                Require(nextHolder != loan.LenderId &&
                    loan.PermittedRecipients.Any(rec => rec != nextHolder) &&
                    minds.TryGetValue(nextHolder, out var nh) &&
                    HostExecutes(nh) && nh.RetiredAt == null && nh.Place == r.SiteId &&
                    ActorDeparted?.Invoke(nextHolder) != true && nh.Step == null && !nh.Waiting,
                    "Recovered borrowed custody requires an active idle permitted holder distinct from lender at the site.");
                if (nextHolder != asset.HolderId)
                {
                    TrackBorrowedAsset(nextHolder, r.AssetId);
                    UntrackBorrowedAsset(asset.HolderId, r.AssetId);
                }
                assets[r.AssetId] = asset with
                {
                    Status = "borrowed",
                    HolderId = nextHolder,
                    SiteId = r.SiteId,
                    Condition = r.Condition,
                    LoanRevision = asset.LoanRevision + 1,
                    ActiveLoan = loan with
                    {
                        HolderId = nextHolder,
                        Obstacle = null,
                        LastFailure = null,
                        Refusals = null,
                        DueNotifiedAt = null,
                        OrderEnded = nextHolder == asset.HolderId && loan.OrderEnded
                    },
                    LastReport = r
                };
                WakeAssetHolder(nextHolder);
            }
        }
        RecordAssetEvent(r.EventId);
        return true;
    }

    private AssetReturnOffer? FindAssetReturn(Mind m, AssetRecord asset, ActorIdentities ids, Dictionary<string, Sighting> known,
        List<Route> routes, out string recommendation, out string? blocker, out string? recovery,
        bool hazardActive = false, long hereHazardScore = 0,
        List<(Route Way, long Score, string SiteId, long DueTick, string AssetId)>? stormBlocked = null)
    {
        var loan = asset.ActiveLoan!;
        string who = m.Profile.ActorId;
        if (asset.Status == "missing")
        {
            blocker = "missing";
            recommendation = "reportObstacle";
            recovery = "recoverAsset";
            return null;
        }
        if (tick >= MaxTick)
        {
            blocker = "clockLimit";
            recommendation = "reportObstacle";
            recovery = "updateReturnOptions";
            return null;
        }
        var routeMap = routes.ToDictionary(r => r.Place, StringComparer.Ordinal);
        string[] orderedRecs = OrderedCandidateRecipients(loan);
        bool anyLiveRec = orderedRecs.Any(rec => IsRecipientPotentiallyAvailable(rec, who, ids));
        if (!anyLiveRec)
        {
            blocker = "noRecipient";
            recommendation = "reportObstacle";
            recovery = "updateReturnOptions";
            return null;
        }

        long score = loan.Importance * 100L;
        string? firstBlocker = null;
        List<(Route Way, long Score, string SiteId, long DueTick, string AssetId)>? localBlocked = stormBlocked != null ? [] : null;
        var candidates = new List<(AssetReturnSite Site, int Dist, Route? Route)>();
        foreach (var rs in loan.ReturnSites)
        {
            if (retiredSites.Contains(rs.SiteId)) continue;
            routeMap.TryGetValue(rs.SiteId, out var r);
            int dist = r?.Distance ?? int.MaxValue;
            candidates.Add((rs, dist, r));
        }

        foreach (var cand in candidates
            .OrderByDescending(c => c.Site.Preference)
            .ThenBy(c => c.Dist)
            .ThenBy(c => c.Site.SiteId, StringComparer.Ordinal))
        {
            string siteId = cand.Site.SiteId;
            if (cand.Route == null)
            {
                firstBlocker ??= "route";
                continue;
            }
            var route = !hazardActive ? cand.Route
                : Ways(cand.Route, m.Place, known, who, true).FirstOrDefault(way => HazardAllows(way, score, hereHazardScore));
            if (route == null)
            {
                firstBlocker ??= "hazard";
            }
            if (!reports.TryGetValue((who, siteId), out var rep) || rep.Source != loan.Source || tick - rep.Tick >= World.Retention)
            {
                firstBlocker ??= "observation";
                continue;
            }
            if (!rep.Access || RegionFacilityBlocked?.Invoke(who, siteId) == true)
            {
                firstBlocker ??= "access";
                continue;
            }
            if (!rep.Accepting)
            {
                firstBlocker ??= "siteBlocked";
                continue;
            }
            if (loan.Refusals?.FirstOrDefault(rf => rf.SiteId == siteId && rf.Survey == rep.Revision && rf.RecipientId == null) is { } siteRefusal)
            {
                firstBlocker ??= siteRefusal.Reason;
                continue;
            }
            string? chosenRec = null;
            bool sawRefused = false;
            string? refusalReason = null;
            foreach (var rec in orderedRecs)
            {
                if (!IsRecipientActiveAtSite(rec, who, siteId, ids)) continue;
                if (loan.Refusals?.FirstOrDefault(rf => rf.SiteId == siteId && rf.Survey == rep.Revision && rf.RecipientId == rec) is { } recRefusal)
                {
                    sawRefused = true;
                    refusalReason ??= recRefusal.Reason;
                    continue;
                }
                chosenRec = rec;
                break;
            }
            if (chosenRec == null)
            {
                firstBlocker ??= sawRefused ? (refusalReason ?? loan.LastFailure!) : "recipientAbsent";
                continue;
            }
            if (route == null)
            {
                if (localBlocked != null)
                    foreach (var way in Ways(cand.Route, m.Place, known, who, true))
                        localBlocked.Add((way, score, siteId, loan.DueTick, asset.AssetId));
                continue;
            }
            blocker = null;
            recommendation = "return";
            recovery = null;
            return new(asset.AssetId, asset, route, siteId, chosenRec, rep,
                score, route.Distance == 0);
        }

        if (localBlocked != null)
            stormBlocked!.AddRange(localBlocked);

        blocker = firstBlocker ?? (candidates.Count == 0 ? "siteRetired" : "route");
        if (blocker is "route" or "access" or "siteBlocked" or "recipientAbsent" or "blocked" or "unavailable" or "hazard")
        {
            recommendation = "requestHandoff";
            recovery = "handoffOrUpdateReturn";
        }
        else
        {
            recommendation = "reportObstacle";
            recovery = blocker is "observation" ? "refreshObservation" : "updateReturnOptions";
        }
        return null;
    }

    internal bool HasActionableDueBorrowedAsset(Mind m, ActorIdentities ids, Dictionary<string, Sighting>? known = null)
    {
        string who = m.Profile.ActorId;
        if (assets.Count == 0 || !borrowedByHolder.TryGetValue(who, out var set) || set.Count == 0) return false;
        var sightMap = known ?? m.Sightings.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        var routes = Routes(m.Place, sightMap, who);
        bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
        long hereHazardScore = hazardActive ? HazardScore(PerceivedHazardSeverity(m.Place, sightMap, out _)) : 0;
        foreach (var assetId in set.Order(StringComparer.Ordinal))
        {
            var a = assets[assetId];
            if (a.Status == "borrowed" && a.ActiveLoan != null && IsAssetReturnDue(a, who) &&
                FindAssetReturn(m, a, ids, sightMap, routes, out _, out _, out _, hazardActive, hereHazardScore) != null)
                return true;
        }
        return false;
    }

    private (AssetReturnOffer? Offer, string? BlockerReason, string Recommendation, string? BlockerAssetId) PlanDueAssetReturn(
        Mind m, ActorIdentities ids, Dictionary<string, Sighting> known, List<Route> routes,
        bool hazardActive = false, long hereHazardScore = 0, List<(Route Way, long Score, string SiteId)>? stormBlocked = null)
    {
        string who = m.Profile.ActorId;
        if (!borrowedByHolder.TryGetValue(who, out var set) || set.Count == 0)
            return (null, null, "none", null);
        AssetReturnOffer? best = null;
        string? blockerReason = null;
        string bestRec = "hold";
        string? blockerAssetId = null;
        List<(Route Way, long Score, string SiteId, long DueTick, string AssetId)>? localBlocked = stormBlocked != null ? [] : null;

        foreach (var assetId in set.Order(StringComparer.Ordinal).ToArray())
        {
            var a = assets[assetId];
            if (!IsAssetReturnDue(a, who)) continue;
            if (a.Status == "borrowed" && a.ActiveLoan is { } l)
            {
                bool orderEnded = l.OrderEnded || (l.DueOnOrderId is string oid && IsDueOrderEndedForHolder(oid, who));
                if (l.DueNotifiedAt == null || (orderEnded && !l.OrderEnded))
                {
                    a = a with { ActiveLoan = l with { DueNotifiedAt = l.DueNotifiedAt ?? tick, OrderEnded = orderEnded } };
                    assets[assetId] = a;
                }
            }
            var offer = FindAssetReturn(m, a, ids, known, routes, out string rec, out string? blocker, out _, hazardActive, hereHazardScore, localBlocked);
            if (offer != null)
            {
                if (best == null || offer.Score > best.Score ||
                    (offer.Score == best.Score &&
                     (offer.Asset.ActiveLoan!.DueTick < best.Asset.ActiveLoan!.DueTick ||
                      (offer.Asset.ActiveLoan.DueTick == best.Asset.ActiveLoan.DueTick &&
                       StringComparer.Ordinal.Compare(assetId, best.AssetId) < 0))))
                {
                    best = offer;
                }
            }
            else if (blockerReason == null)
            {
                blockerReason = blocker;
                bestRec = rec;
                blockerAssetId = assetId;
            }
        }
        if (localBlocked != null)
            foreach (var blk in localBlocked)
                if (best == null || blk.Score > best.Score ||
                    (blk.Score == best.Score &&
                     (blk.DueTick < best.Asset.ActiveLoan!.DueTick ||
                      (blk.DueTick == best.Asset.ActiveLoan.DueTick &&
                       StringComparer.Ordinal.Compare(blk.AssetId, best.AssetId) < 0))))
                    stormBlocked!.Add((blk.Way, blk.Score, blk.SiteId));
        return best != null
            ? (best, null, "return", best.AssetId)
            : (null, blockerReason, bestRec, blockerAssetId);
    }

    private Mind BeginAssetReturn(Mind m, AssetReturnOffer offer, ActorIdentities ids,
        HazardRecord? activeHazard = null, PersonalMemory? memory = null)
    {
        var a = offer.Asset;
        var loan = a.ActiveLoan!;
        string who = m.Profile.ActorId;
        long idRev = ids.Resolve(new(ActorId: who))!.Revision;
        var intent = new AssetIntent(
            a.AssetId, a.Kind, a.OwnerId, loan.LenderId, who, offer.RecipientId, offer.SiteId,
            a.Condition, a.LoanRevision, loan.TransferEventId, loan.Source, offer.Report.Revision, idRev, tick, "return");
        var step = new PendingStep("", "returnAsset", offer.SiteId, tick + 1)
        {
            Asset = intent,
            MapRevision = CurrentMapRevision == 0 ? null : CurrentMapRevision,
            Cargo = Cargo(who),
            Attribution = BuildAttribution(who, "asset", offer.AssetId,
                new("asset", offer.AssetId, SiteId: offer.SiteId, Tick: tick),
                activeHazard, memory)
        };
        step = step with { Token = TripToken(m, step) };
        return m with
        {
            Step = step,
            Due = step.DueTick,
            Priority = 0,
            Choice = new(tick, "returnAsset", a.AssetId, loan.DueTick, offer.Score)
        };
    }

    private string SettleAsset(Mind m, PendingStep step, HostResult receipt, ActorIdentities ids)
    {
        var intent = step.Asset!;
        var a = assets[intent.AssetId];
        var proof = receipt.Asset ?? throw new ArgumentException("Asset return requires physical evidence.");
        string who = m.Profile.ActorId;
        if (a.Status != "borrowed" || a.HolderId != who || a.ActiveLoan is not { } loan ||
            a.LoanRevision != intent.LoanRevision || step.Token != TripToken(m, step) ||
            proof.AssetId != intent.AssetId || proof.HolderId != who ||
            proof.RecipientId != intent.RecipientId || proof.SiteId != m.Place ||
            proof.SiteId != intent.SiteId || proof.Source != intent.Source ||
            proof.LoanRevision != intent.LoanRevision)
            throw new ArgumentException("Mismatched borrowed asset return receipt.");
        ModuleCatalog.CheckId(proof.Condition, "condition");

        if (receipt.Success)
        {
            if (!reports.TryGetValue((who, m.Place), out var rep) ||
                !proof.PossessionConfirmed || proof.Failure != null || IsMissingCondition(proof.Condition) ||
                rep.Source != intent.Source || tick - rep.Tick >= World.Retention ||
                rep.Revision != intent.Survey || !rep.Access || RegionFacilityBlocked?.Invoke(who, m.Place) == true || !rep.Accepting ||
                ids.Resolve(new(ActorId: who))?.Revision != intent.IdentityRevision ||
                Array.IndexOf(loan.PermittedRecipients, intent.RecipientId) < 0 ||
                !IsRecipientActiveAtSite(intent.RecipientId, who, m.Place, ids))
                throw new ArgumentException("Confirmed return requires physical possession, non-missing condition, active permitted recipient, and current survey.");
            var retRec = new AssetReturnRecord(who, intent.RecipientId, m.Place, proof.Condition,
                tick, a.LoanRevision, step.Token, intent.Source);
            assets[a.AssetId] = a with
            {
                HolderId = intent.RecipientId,
                SiteId = m.Place,
                Condition = proof.Condition,
                Status = "available",
                ActiveLoan = null,
                LastReturn = retRec
            };
            UntrackBorrowedAsset(who, a.AssetId);
            return "assetReturned";
        }

        Require(proof.Failure is "blocked" or "access" or "recipientAbsent" or "missing" or "damaged" or "unavailable" or "interrupted",
            "Supply a valid asset return failure reason.");
        if (proof.Failure == "missing")
        {
            Require(!proof.PossessionConfirmed && IsMissingCondition(proof.Condition),
                "Missing failure must report unconfirmed possession and missing condition.");
            assets[a.AssetId] = a with
            {
                Status = "missing",
                Condition = "missing",
                ActiveLoan = loan with { Obstacle = "missing", LastFailure = "missing" }
            };
        }
        else
        {
            Require(!IsMissingCondition(proof.Condition), "Non-missing refusal requires non-missing asset condition.");
            bool siteLevel = proof.Failure is "blocked" or "access" or "unavailable";
            string? refusalRec = siteLevel ? null : intent.RecipientId;
            var entry = new AssetRefusal(m.Place, intent.Survey, proof.Failure!, refusalRec);
            var retained = (loan.Refusals ?? [])
                .Where(rf => !(rf.SiteId == m.Place && rf.Survey != intent.Survey) &&
                    !(rf.SiteId == m.Place && rf.Survey == intent.Survey && rf.RecipientId == refusalRec))
                .Append(entry)
                .ToList();
            if (retained.Count > 64) retained.RemoveRange(0, retained.Count - 64);
            assets[a.AssetId] = a with
            {
                Condition = proof.Failure == "damaged" ? proof.Condition : a.Condition,
                ActiveLoan = loan with
                {
                    LastFailure = proof.Failure,
                    Refusals = retained.ToArray(),
                    Obstacle = proof.Failure == "blocked" ? "blocked" : loan.Obstacle
                }
            };
        }
        return "assetReturnRefused";
    }

    internal AssetStatusView AssetStatus(AssetQuery q, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(q);
        _ = World;
        var list = new List<AssetView>();
        foreach (var a in assets.Values.OrderBy(x => x.AssetId, StringComparer.Ordinal))
        {
            if (q.AssetId != null && a.AssetId != q.AssetId) continue;
            if (q.HolderId != null && a.HolderId != q.HolderId) continue;
            if (q.OwnerId != null && a.OwnerId != q.OwnerId) continue;
            if (q.LenderId != null && a.ActiveLoan?.LenderId != q.LenderId) continue;

            bool returnDue = IsAssetReturnDue(a, a.HolderId);
            bool useActive = a.Status == "borrowed" && !returnDue;
            string rec = "none";
            string? blocker = null;
            string? recovery = null;
            if (a.Status is "borrowed" or "missing" && a.ActiveLoan != null)
            {
                if (a.Status == "missing")
                {
                    rec = "reportObstacle";
                    blocker = "missing";
                    recovery = "recoverAsset";
                }
                else if (minds.TryGetValue(a.HolderId, out var hm))
                {
                    var current = Look(hm);
                    var seen = current.Sightings.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
                    bool hazardActive = hazards.Count > 0 && AnyActiveHazards();
                    long hereHazardScore = hazardActive ? DangerScore(hm, PerceivedHazardSeverity(hm.Place, seen, out _)) : 0;
                    FindAssetReturn(current, a, ids, seen, Routes(hm.Place, seen, a.HolderId),
                        out string fRec, out string? fBlock, out string? fRecovery, hazardActive, hereHazardScore);
                    if (fBlock != null)
                    {
                        rec = fRec;
                        blocker = fBlock;
                        recovery = fRecovery;
                    }
                    else
                    {
                        rec = returnDue ? "return" : "hold";
                    }
                }
            }
            list.Add(new(a.AssetId, a.Kind, a.OwnerId, a.HolderId, a.SiteId, a.Condition, a.Status,
                a.LoanRevision, CopyAssetLoanView(a.ActiveLoan), a.LastReturn is null ? null : a.LastReturn with { },
                useActive, returnDue, rec, blocker, recovery));
        }
        return new(list.ToArray());
    }

    private AssetImage? CaptureAssets()
    {
        if (assets.Count == 0 && assetEventOrder.Count == 0) return null;
        var recs = assets.Values.OrderBy(a => a.AssetId, StringComparer.Ordinal)
            .Select(a => a with
            {
                ActiveLoan = a.ActiveLoan is not { } l ? null : l with
                {
                    UseScope = l.UseScope?.ToArray(),
                    ReturnSites = CopyReturnSites(l.ReturnSites),
                    PermittedRecipients = [.. l.PermittedRecipients],
                    Refusals = l.Refusals?.Select(rf => rf with { }).ToArray(),
                    LastBorrow = l.LastBorrow with
                    {
                        ReturnSites = CopyReturnSites(l.LastBorrow.ReturnSites),
                        PermittedRecipients = [.. l.LastBorrow.PermittedRecipients],
                        UseScope = l.LastBorrow.UseScope?.ToArray()
                    },
                    LastUpdate = l.LastUpdate is not { } lu ? null : lu with
                    {
                        ReturnSites = lu.ReturnSites == null ? null : CopyReturnSites(lu.ReturnSites),
                        PermittedRecipients = lu.PermittedRecipients?.ToArray()
                    }
                }
            }).ToArray();
        var image = new AssetImage(recs, assetEventOrder.ToArray(), "")
        {
            EventsThisTick = AssetEventsThisTick > 0 ? AssetEventsThisTick : null,
            DroppedAssets = droppedAssets > 0 ? droppedAssets : null
        };
        return image with { Digest = AssetDigest(image) };
    }

    private string AssetDigest(AssetImage image)
    {
        var receipts = minds.Values.Where(m => m.LastReceipt?.Asset != null || m.LastResult?.Kind is "assetReturned" or "assetReturnRefused")
            .OrderBy(m => m.Profile.ActorId, StringComparer.Ordinal)
            .Select(m => new { m.LastReceipt, m.LastResult });
        return Hash(new { world, image, receipts });
    }

    private void CheckAssetStep(Mind m, PendingStep step, AssetIntent intent, ActorIdentities ids)
    {
        Require(assets.TryGetValue(intent.AssetId, out var a) && a.Status == "borrowed" &&
            a.HolderId == m.Profile.ActorId && a.ActiveLoan is { } loan &&
            intent.Kind == a.Kind && intent.OwnerId == a.OwnerId && intent.LenderId == loan.LenderId &&
            intent.HolderId == m.Profile.ActorId && intent.SiteId == m.Place &&
            intent.ExpectedCondition == a.Condition && intent.LoanRevision == a.LoanRevision &&
            intent.TransferEventId == loan.TransferEventId && intent.Source == loan.Source &&
            intent.Started >= loan.BorrowedAt && intent.Started <= tick && step.DueTick == intent.Started + 1 &&
            step.Destination == m.Place && step.Purpose == "returnAsset" && intent.Mode == "return" &&
            Array.IndexOf(loan.PermittedRecipients, intent.RecipientId) >= 0 &&
            reports.TryGetValue((m.Profile.ActorId, m.Place), out var rep) &&
            intent.Survey > 0 && intent.Survey <= rep.Revision &&
            intent.IdentityRevision > 0 && intent.IdentityRevision <= (ids.Resolve(new(ActorId: m.Profile.ActorId))?.Revision ?? 0),
            "Invalid saved asset return step.");
    }

    private void ValidateAssets(AssetImage? saved, ActorIdentities ids)
    {
        assets.Clear();
        borrowedByHolder.Clear();
        usedAssetEvents.Clear();
        assetEventOrder.Clear();
        recentAssetEvents = default;
        droppedAssets = 0;
        if (saved != null)
        {
            var image = saved with { Digest = "" };
            Require(saved.Digest == AssetDigest(image) && image.Assets.Length <= MaxTrackedAssets && image.UsedEvents.Length <= MaxAssetEvents &&
                (image.EventsThisTick == null || (image.EventsThisTick is > 0 and <= HalfAssetEvents && image.UsedEvents.Length > HalfAssetEvents)) &&
                (image.DroppedAssets == null || (image.DroppedAssets > 0 && image.Assets.Length == MaxTrackedAssets)),
                "Invalid borrowed asset checkpoint.");
            droppedAssets = image.DroppedAssets ?? 0;

            foreach (var evId in image.UsedEvents)
            {
                ModuleCatalog.CheckId(evId, "assetEventId");
                Require(usedAssetEvents.Add(evId), "Duplicate saved asset event.");
                assetEventOrder.Add(evId);
            }

            foreach (var a in image.Assets)
            {
                ArgumentNullException.ThrowIfNull(a);
                ModuleCatalog.CheckId(a.AssetId, "assetId");
                ModuleCatalog.CheckId(a.Kind, "kind");
                ModuleCatalog.CheckId(a.OwnerId, "ownerId");
                ModuleCatalog.CheckId(a.HolderId, "holderId");
                ModuleCatalog.CheckId(a.SiteId, "siteId");
                ModuleCatalog.CheckId(a.Condition, "condition");
                Require(a.Status is "available" or "borrowed" or "missing" &&
                    ids.Known(a.OwnerId) && ids.Known(a.HolderId) && sites.ContainsKey(a.SiteId) &&
                    a.LoanRevision >= 1 && !assets.ContainsKey(a.AssetId),
                    "Invalid saved asset metadata.");

                if (a.Status == "available")
                {
                    Require(a.ActiveLoan == null && a.LastReturn != null &&
                        !retiredSites.Contains(a.SiteId) && !IsMissingCondition(a.Condition),
                        "Invalid saved available asset state.");
                }
                else
                {
                    var l = a.ActiveLoan ?? throw new InvalidDataException("Missing saved active loan.");
                    ModuleCatalog.CheckId(l.LenderId, "lenderId");
                    ModuleCatalog.CheckId(l.HolderId, "holderId");
                    ModuleCatalog.CheckId(l.Authority, "authority");
                    ModuleCatalog.CheckId(l.TransferEventId, "transferEventId");
                    ModuleCatalog.CheckId(l.Source, "source");
                    Require(l.HolderId == a.HolderId && minds.TryGetValue(a.HolderId, out var hm) &&
                        hm.RetiredAt == null && HostExecutes(hm) &&
                        l.BorrowedAt >= 0 && l.BorrowedAt <= tick && l.DueTick >= l.BorrowedAt &&
                        (l.UseUntilTick == null || (l.UseUntilTick.Value >= l.BorrowedAt && l.UseUntilTick.Value <= l.DueTick)) &&
                        (l.DueNotifiedAt == null || (l.DueNotifiedAt.Value >= l.BorrowedAt && l.DueNotifiedAt.Value <= tick)) &&
                        l.Importance is >= 0 and <= 1000 && l.UpdateRevision >= 0 &&
                        (a.Status != "missing" || IsMissingCondition(a.Condition)) &&
                        (a.Status != "borrowed" || (!IsMissingCondition(a.Condition) && a.SiteId == hm.Place)) &&
                        usedAssetEvents.Contains(l.TransferEventId) &&
                        ids.Known(l.LenderId) && l.LenderId != l.HolderId &&
                        l.PermittedRecipients.Any(rec => rec != a.HolderId),
                        "Invalid saved active asset loan.");
                    NormalizeReturnSites(l.ReturnSites, sites, null, checkRetired: false);
                    NormalizeRecipients(l.PermittedRecipients, ids);
                    NormalizeUseScope(l.UseScope);
                    if (l.Refusals is { } refs)
                    {
                        Require(refs.Length <= 64, "Too many saved asset refusals.");
                        foreach (var rf in refs)
                        {
                            ArgumentNullException.ThrowIfNull(rf);
                            ModuleCatalog.CheckId(rf.SiteId, "siteId");
                            Require(sites.ContainsKey(rf.SiteId) && rf.Survey > 0 &&
                                rf.Reason is "blocked" or "access" or "recipientAbsent" or "damaged" or "unavailable" or "interrupted" &&
                                (rf.RecipientId == null || ids.Known(rf.RecipientId)),
                                "Invalid saved asset refusal.");
                        }
                    }
                    Require(l.LastBorrow.AssetId == a.AssetId && l.LastBorrow.SessionId == null &&
                        (World.Execution == "mixed" ? l.LastBorrow.Revision is > 0 : l.LastBorrow.Revision == null),
                        "Invalid saved asset borrow record.");
                    if (l.LastHandoff is { } lh)
                        Require(lh.AssetId == a.AssetId && lh.SessionId == null && usedAssetEvents.Contains(lh.EventId) &&
                            (World.Execution == "mixed" ? lh.Revision is > 0 : lh.Revision == null),
                            "Invalid saved asset handoff record.");
                    if (l.LastUpdate is { } lu)
                        Require(lu.AssetId == a.AssetId && lu.SessionId == null && lu.UpdateRevision == l.UpdateRevision &&
                            (World.Execution == "mixed" ? lu.Revision is > 0 : lu.Revision == null),
                            "Invalid saved asset update record.");
                    TrackBorrowedAsset(a.HolderId, a.AssetId);
                }

                if (a.LastReport is { } lr)
                    Require(lr.AssetId == a.AssetId && usedAssetEvents.Contains(lr.EventId) && lr.Tick <= tick,
                        "Invalid saved asset state report.");
                if (a.LastReturn is { } ret)
                    Require(!string.IsNullOrWhiteSpace(ret.Token) && ids.Known(ret.HolderId) && ids.Known(ret.RecipientId) &&
                        sites.ContainsKey(ret.SiteId) && !IsMissingCondition(ret.Condition) &&
                        ret.Tick >= 0 && ret.Tick <= tick && ret.LoanRevision >= 1 && ret.LoanRevision <= a.LoanRevision,
                        "Invalid saved asset return record.");
                assets.Add(a.AssetId, a);
            }

            // Each event leaves its tick on its asset, and no asset touched in this tick can have been dropped.
            bool recent = assets.Values.Any(a => a.ActiveLoan?.BorrowedAt == tick || a.ActiveLoan?.LastHandoff?.Tick == tick || a.LastReport?.Tick == tick);
            Require(recent || image.EventsThisTick == null, "Invalid borrowed asset checkpoint.");
            // An older engine saved no count. Drop nothing until the next tick.
            if (recent && image.UsedEvents.Length > HalfAssetEvents)
                recentAssetEvents = (tick, image.EventsThisTick ?? HalfAssetEvents);
        }

        foreach (var m in minds.Values)
        {
            if (m.LastResult?.Kind is "assetReturned" or "assetReturnRefused" || m.LastResult?.Step?.Asset != null)
                Require(saved != null && (m.LastReceipt == null || m.LastReceipt.Asset != null),
                    "Missing saved asset checkpoint for recorded asset result.");
            if (m.Step?.Asset is { } stepAsset)
                CheckAssetStep(m, m.Step, stepAsset, ids);
            if (m.LastReceipt?.Asset is { } proof)
            {
                if (m.LastResult is not { Step.Asset: { } intent } last ||
                    // An item is only dropped in a later tick than the one it came back in.
                    (!assets.TryGetValue(proof.AssetId, out var a) && (droppedAssets == 0 || last.Tick >= tick)) ||
                    proof.AssetId != intent.AssetId ||
                    proof.HolderId != m.Profile.ActorId ||
                    proof.RecipientId != intent.RecipientId ||
                    proof.SiteId != last.SiteId || proof.SiteId != intent.SiteId ||
                    proof.Source != intent.Source || proof.LoanRevision != intent.LoanRevision)
                    throw new InvalidDataException("Asset proof differs from recorded result.");
                ModuleCatalog.CheckId(proof.Condition, "condition");
                if (m.LastReceipt.Success)
                {
                    Require(proof.PossessionConfirmed && proof.Failure == null && !IsMissingCondition(proof.Condition) &&
                        last.Kind == "assetReturned" &&
                        (a?.LastReturn == null || a.LastReturn.Token != last.Step.Token ||
                         (a.LastReturn.HolderId == proof.HolderId && a.LastReturn.RecipientId == proof.RecipientId &&
                          a.LastReturn.SiteId == proof.SiteId && a.LastReturn.Condition == proof.Condition &&
                          a.LastReturn.LoanRevision == proof.LoanRevision && a.LastReturn.Source == proof.Source)),
                        "Confirmed asset return proof differs from saved record.");
                }
                else
                {
                    Require(last.Kind == "assetReturnRefused" &&
                        proof.Failure is "blocked" or "access" or "recipientAbsent" or "missing" or "damaged" or "unavailable" or "interrupted" &&
                        (proof.Failure == "missing"
                            ? !proof.PossessionConfirmed && IsMissingCondition(proof.Condition)
                            : !IsMissingCondition(proof.Condition)),
                        "Refused asset proof differs from saved record.");
                }
            }
        }
    }
}
