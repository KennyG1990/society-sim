using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record SettlementDefRequest(
    string EventId,
    long Tick,
    string SiteId,
    string Kind = "settlement",
    string? AuthorityGroup = null,
    string? TariffAccount = null,
    string? Region = null,
    int Capacity = 100);

public sealed record SettlementView(
    string SiteId,
    string Kind,
    int Capacity,
    long DefinedTick,
    string? AuthorityGroup = null,
    string? TariffAccount = null,
    string? Region = null);

public sealed record NetworkRouteRequest(
    string EventId,
    long Tick,
    string RouteId,
    string FromSiteId,
    string ToSiteId,
    int LatencyTicks,
    int TravelTicks,
    int RiskBps = 0,
    int TariffBps = 0,
    bool Bidirectional = true,
    int Capacity = 10,
    string Status = "open");

public sealed record NetworkRouteView(
    string RouteId,
    string FromSiteId,
    string ToSiteId,
    int LatencyTicks,
    int TravelTicks,
    int RiskBps,
    int TariffBps,
    bool Bidirectional,
    int Capacity,
    string Status,
    long UpdatedTick);

public sealed record SettlementRelationRequest(
    string EventId,
    long Tick,
    string ActorId,
    string FromSiteId,
    string ToSiteId,
    string Kind,
    bool Bilateral = false,
    int? TariffBpsOverride = null,
    string? Reason = null,
    string? ChronicleEntryId = null);

public sealed record SettlementRelationView(
    string FromSiteId,
    string ToSiteId,
    string Kind,
    string ActorId,
    long UpdatedTick,
    int? TariffBpsOverride = null,
    string? Reason = null,
    string? ChronicleEntryId = null);

public sealed record CaravanCargoItem(
    string LotId,
    string Good,
    int Units,
    string? OwnerId = null);

public sealed record CaravanDispatchRequest(
    string EventId,
    long Tick,
    string CaravanId,
    string RouteId,
    string FromSiteId,
    string ToSiteId,
    string LeaderId,
    string[]? EscortIds = null,
    string[]? MigrantIds = null,
    CaravanCargoItem[]? Cargo = null,
    long CoinEscrow = 0,
    string? CoinAccount = null,
    string? ChronicleEntryId = null,
    string? SponsorId = null);

public sealed record CaravanCargoLoss(
    string LotId,
    int LostUnits);

public sealed record CaravanEventRequest(
    string EventId,
    long Tick,
    string CaravanId,
    string Kind,
    int DelayTicks = 0,
    string? NewRouteId = null,
    CaravanCargoLoss[]? CargoLosses = null,
    long CoinLost = 0,
    string? CoinLossAccount = null,
    string? Reason = null,
    string? ChronicleEntryId = null);

public sealed record CaravanArriveRequest(
    string EventId,
    long Tick,
    string CaravanId,
    string? PayoutAccount = null,
    string? ChronicleEntryId = null);

public sealed record CaravanCargoView(
    string CargoKey,
    string OriginalLotId,
    string OwnerId,
    string Good,
    int InitialUnits,
    int RemainingUnits,
    int LostUnits);

public sealed record CaravanView(
    string CaravanId,
    string RouteId,
    string FromSiteId,
    string ToSiteId,
    string Status,
    string LeaderId,
    string[] EscortIds,
    string[] MigrantIds,
    long DispatchTick,
    long EtaTick,
    int EffectiveTariffBps,
    long InitialCoinEscrow,
    long RemainingCoinEscrow,
    long LostCoin,
    long TariffPaid,
    long PayoutCoin,
    CaravanCargoView[] Cargo,
    string ManifestDigest,
    long? CompletedTick = null,
    string? CoinAccount = null,
    string? SponsorId = null);

public sealed record CaravanManifestDigest(
    string CaravanId,
    string Status,
    string RouteId,
    string FromSiteId,
    string ToSiteId,
    int CargoItemCount,
    int InitialUnits,
    int RemainingUnits,
    long InitialCoinEscrow,
    long RemainingCoinEscrow,
    long LostCoin,
    long TariffPaid,
    long PayoutCoin,
    string Digest);

public sealed record DelayedMessageRequest(
    string EventId,
    long Tick,
    string SenderId,
    string RecipientId,
    string FromSiteId,
    string ToSiteId,
    string? RouteId = null,
    string? CaravanId = null,
    string? Subject = null,
    string? Predicate = null,
    string? Value = null,
    string? SourceEventId = null,
    int Confidence = 70,
    long? Until = null,
    string? Retracts = null,
    bool IsFalseClaim = false,
    string? ChronicleEntryId = null);

public sealed record DelayedMessageView(
    string MessageId,
    string Channel,
    string SenderId,
    string RecipientId,
    string FromSiteId,
    string ToSiteId,
    string Subject,
    string Predicate,
    string Value,
    long ObservedOriginTick,
    long SendTick,
    long ScheduledArrivalTick,
    string Status,
    bool IsFalseClaim,
    string MsgOrigin,
    string ObserverId,
    int Confidence,
    string? RouteId = null,
    string? CaravanId = null,
    long? DeliveredTick = null,
    long? Until = null,
    string? RetractsOrigin = null,
    string? DeliverySocialEventId = null,
    string? ChronicleEntryId = null)
{
    public string? Text { get; init; }
}

public sealed record DeliverMessagesRequest(
    string EventId,
    long Tick,
    string? ToSiteId = null,
    string? RecipientId = null,
    string? CaravanId = null,
    string? MessageId = null,
    int MaxDeliveries = 64);

public sealed record DeliverMessagesResult(
    bool Applied,
    long Tick,
    int DeliveredCount,
    int UndeliverableCount,
    string[] DeliveredMessageIds,
    string[] SocialEventIds);

public sealed record NetworkQuery(
    string? SiteId = null,
    string? RouteId = null,
    string? CaravanId = null,
    string? MessageId = null,
    string? ActorId = null,
    bool IncludeCompleted = true);

public sealed record NetworkStatusView(
    long Tick,
    SettlementView[] Settlements,
    NetworkRouteView[] Routes,
    SettlementRelationView[] Relations,
    CaravanView[] Caravans,
    DelayedMessageView[] Messages,
    CaravanManifestDigest[] CaravanManifests,
    string NetworkDigest);

public sealed record SettlementSignalQuery(
    string? SiteId = null,
    long? AsOfTick = null,
    bool IncludeSurplus = false);

public sealed record SettlementSignalView(
    string SiteId,
    string Kind,
    int Capacity,
    int ActivePopulation,
    int MarketStressScore,
    int OutboundCaravans,
    int InboundCaravans,
    int ArrivedCaravans,
    int AbortedCaravans,
    int PendingInboundMessages,
    int ActiveTreaties,
    int ActiveEmbargoes,
    string? Region = null,
    string? AuthorityGroup = null,
    string? TariffAccount = null,
    int? MarketSurplusScore = null);

public sealed record SettlementSignalsView(
    long Tick,
    long AsOfTick,
    SettlementSignalView[] Settlements,
    string SignalsDigest);

internal sealed record NetworkJournalEntry(
    SettlementDefRequest? DefineSettlement = null,
    NetworkRouteRequest? DefineRoute = null,
    SettlementRelationRequest? SetRelation = null,
    CaravanDispatchRequest? DispatchCaravan = null,
    CaravanEventRequest? CaravanEvent = null,
    CaravanArriveRequest? ArriveCaravan = null,
    DelayedMessageRequest? SendMessage = null,
    DeliverMessagesRequest? DeliverMessages = null,
    int SocialCount = 0,
    int LifecycleCount = 0);

internal sealed record NetworkSummaryView(
    long Tick,
    SettlementView[] Settlements,
    NetworkRouteView[] Routes,
    SettlementRelationView[] Relations,
    CaravanManifestDigest[] CaravanManifests,
    DelayedMessageView[] Messages,
    string NetworkDigest);

internal sealed record NetworkImage(
    NetworkJournalEntry[] Events,
    NetworkSummaryView Summary,
    Dictionary<string, int>? RetiredCounts = null);

internal sealed class NetworkBook
{
    private const long MaxTick = 1_000_000_000_000;

    private sealed class CargoState(
        string cargoKey,
        string originalLotId,
        string ownerId,
        string good,
        int initialUnits)
    {
        public string CargoKey { get; } = cargoKey;
        public string OriginalLotId { get; } = originalLotId;
        public string OwnerId { get; } = ownerId;
        public string Good { get; } = good;
        public int InitialUnits { get; } = initialUnits;
        public int RemainingUnits { get; set; } = initialUnits;
        public int LostUnits { get; set; }

        public CaravanCargoView View() =>
            new(CargoKey, OriginalLotId, OwnerId, Good, InitialUnits, RemainingUnits, LostUnits);
    }

    private sealed class CaravanState(
        string caravanId,
        string routeId,
        string fromSiteId,
        string toSiteId,
        string leaderId,
        string[] escortIds,
        string[] migrantIds,
        long dispatchTick,
        long etaTick,
        int effectiveTariffBps,
        string? coinAccount,
        long initialCoinEscrow,
        List<CargoState> cargo,
        string? sponsorId = null)
    {
        public string CaravanId { get; } = caravanId;
        public string RouteId { get; set; } = routeId;
        public string FromSiteId { get; } = fromSiteId;
        public string ToSiteId { get; } = toSiteId;
        public string Status { get; set; } = "inTransit";
        public string LeaderId { get; } = leaderId;
        public string[] EscortIds { get; } = escortIds;
        public string[] MigrantIds { get; } = migrantIds;
        public long DispatchTick { get; } = dispatchTick;
        public long EtaTick { get; set; } = etaTick;
        public long? CompletedTick { get; set; }
        public int EffectiveTariffBps { get; } = effectiveTariffBps;
        public string? CoinAccount { get; } = coinAccount;
        public long InitialCoinEscrow { get; } = initialCoinEscrow;
        public long RemainingCoinEscrow { get; set; } = initialCoinEscrow;
        public long LostCoin { get; set; }
        public long TariffPaid { get; set; }
        public long PayoutCoin { get; set; }
        public List<CargoState> Cargo { get; } = cargo;
        public string? SponsorId { get; } = sponsorId;

        public IEnumerable<string> AllParticipants =>
            new[] { LeaderId }.Concat(EscortIds).Concat(MigrantIds);

        public string ComputeManifestDigest()
        {
            var sb = new StringBuilder();
            sb.Append(CaravanId).Append('|').Append(Status).Append('|').Append(RouteId).Append('|')
              .Append(FromSiteId).Append("->").Append(ToSiteId).Append('|')
              .Append(LeaderId).Append('|')
              .Append(string.Join(",", EscortIds)).Append('|')
              .Append(string.Join(",", MigrantIds)).Append('|')
              .Append(DispatchTick.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(EtaTick.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append((CompletedTick ?? -1).ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(EffectiveTariffBps.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(CoinAccount ?? "").Append('|')
              .Append(InitialCoinEscrow.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(RemainingCoinEscrow.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(LostCoin.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(TariffPaid.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(PayoutCoin.ToString(CultureInfo.InvariantCulture));
            foreach (var c in Cargo)
            {
                sb.Append('|').Append(c.CargoKey).Append(':').Append(c.OriginalLotId).Append(':')
                  .Append(c.OwnerId).Append(':').Append(c.Good).Append(':')
                  .Append(c.InitialUnits.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(c.RemainingUnits.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(c.LostUnits.ToString(CultureInfo.InvariantCulture));
            }
            if (SponsorId != null)
                sb.Append("|sponsor:").Append(SponsorId);
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public CaravanView ToView() =>
            new(CaravanId, RouteId, FromSiteId, ToSiteId, Status, LeaderId, EscortIds.ToArray(), MigrantIds.ToArray(),
                DispatchTick, EtaTick, EffectiveTariffBps,
                InitialCoinEscrow, RemainingCoinEscrow, LostCoin, TariffPaid, PayoutCoin,
                Cargo.Select(c => c.View()).ToArray(), ComputeManifestDigest(), CompletedTick, CoinAccount, SponsorId);

        public CaravanManifestDigest ToManifestDigest() =>
            new(CaravanId, Status, RouteId, FromSiteId, ToSiteId, Cargo.Count,
                Cargo.Sum(c => c.InitialUnits), Cargo.Sum(c => c.RemainingUnits),
                InitialCoinEscrow, RemainingCoinEscrow, LostCoin, TariffPaid, PayoutCoin,
                ComputeManifestDigest());
    }

    private sealed class MessageState(
        string messageId,
        long dispatchSeq,
        string channel,
        string senderId,
        string recipientId,
        string fromSiteId,
        string toSiteId,
        string? routeId,
        string? caravanId,
        string subject,
        string predicate,
        string value,
        long observedOriginTick,
        long sendTick,
        long scheduledArrivalTick,
        bool isFalseClaim,
        string msgOrigin,
        string observerId,
        int confidence,
        long? until,
        string? retractsOrigin,
        string? chronicleEntryId,
        string? text = null,
        string? announcementSite = null,
        string? occurrence = null)
    {
        public string MessageId { get; } = messageId;
        public long DispatchSeq { get; } = dispatchSeq;
        public string Channel { get; } = channel;
        public string SenderId { get; } = senderId;
        public string RecipientId { get; } = recipientId;
        public string FromSiteId { get; } = fromSiteId;
        public string ToSiteId { get; } = toSiteId;
        public string? RouteId { get; } = routeId;
        public string? CaravanId { get; } = caravanId;
        public string Subject { get; } = subject;
        public string Predicate { get; } = predicate;
        public string Value { get; } = value;
        public long ObservedOriginTick { get; } = observedOriginTick;
        public long SendTick { get; } = sendTick;
        public long ScheduledArrivalTick { get; set; } = scheduledArrivalTick;
        public long? DeliveredTick { get; set; }
        public long? SettledTick { get; set; }
        public string Status { get; set; } = "inFlight";
        public bool IsFalseClaim { get; } = isFalseClaim;
        public string MsgOrigin { get; } = msgOrigin;
        public string ObserverId { get; } = observerId;
        public int Confidence { get; } = confidence;
        public long? Until { get; } = until;
        public string? RetractsOrigin { get; } = retractsOrigin;
        public string? DeliverySocialEventId { get; set; }
        public string? ChronicleEntryId { get; } = chronicleEntryId;
        public string? Text { get; } = text;
        public string? AnnouncementSite { get; } = announcementSite;
        public string? Occurrence { get; } = occurrence;

        public DelayedMessageView ToView() =>
            new(MessageId, Channel, SenderId, RecipientId, FromSiteId, ToSiteId,
                Subject, Predicate, Value, ObservedOriginTick, SendTick, ScheduledArrivalTick,
                Status, IsFalseClaim, MsgOrigin, ObserverId, Confidence,
                RouteId, CaravanId, DeliveredTick, Until, RetractsOrigin, DeliverySocialEventId, ChronicleEntryId)
            {
                Text = Text
            };
    }

    private readonly List<NetworkJournalEntry> journal = [];
    private readonly Dictionary<string, NetworkJournalEntry> eventsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SettlementView> settlements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NetworkRouteView> routes = new(StringComparer.Ordinal);
    private readonly Dictionary<(string From, string To), SettlementRelationView> relations = [];
    private readonly Dictionary<string, CaravanState> caravans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> inTransit = new(StringComparer.Ordinal);
    private readonly HashSet<string> actorHistory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MessageState> messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeliverMessagesResult> deliveryResults = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> retiredAfterCount = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> chronicleRefs = new(StringComparer.Ordinal);
    private long messageSeq;

    internal long Tick { get; private set; }
    internal bool HasRecords => journal.Count > 0;
    internal bool HasActiveCaravans => caravans.Values.Any(c => c.Status == "inTransit");
    internal bool HasEvent(string eventId) => eventsById.ContainsKey(eventId);
    internal bool IsInTransit(string actorId) => inTransit.ContainsKey(actorId);
    internal string? InTransitCaravanId(string actorId) => inTransit.GetValueOrDefault(actorId);
    internal string[] CaravanMigrants(string caravanId) =>
        caravans.TryGetValue(caravanId, out var c)
            ? c.MigrantIds.OrderBy(id => id, StringComparer.Ordinal).ToArray()
            : [];
    internal string[] CaravanTravelers(string caravanId) => caravans.TryGetValue(caravanId, out var c) ? [.. c.AllParticipants.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] : [];
    internal bool HasActorHistory(string actorId) => actorHistory.Contains(actorId);
    internal HashSet<string> ActiveParticipantsCopy() => new(inTransit.Keys, StringComparer.Ordinal);
    internal HashSet<string> ActorsWithHistoryCopy() => new(actorHistory, StringComparer.Ordinal);
    internal bool UsesAccount(string account) =>
        settlements.Values.Any(s => s.TariffAccount == account) ||
        caravans.Values.Any(c => c.Status == "inTransit" && c.CoinAccount == account);
    internal HashSet<string> ActiveAccountsCopy() =>
        settlements.Values.Select(s => s.TariffAccount)
            .Concat(caravans.Values.Where(c => c.Status == "inTransit").Select(c => c.CoinAccount))
            .Where(a => a != null).Select(a => a!).ToHashSet(StringComparer.Ordinal);
    internal bool HasInTransitCargoOwner(string actorId) =>
        caravans.Values.Any(c => c.Status == "inTransit" && c.Cargo.Any(g => g.RemainingUnits > 0 && g.OwnerId == actorId));

    internal void MarkRetiredWithoutExit(string actorId)
    {
        if (!retiredAfterCount.ContainsKey(actorId))
            retiredAfterCount[actorId] = journal.Count;
    }

    internal static string DeterministicId(string raw) =>
        raw.Length <= 256 ? raw : "net/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static bool SameStrings(string[]? a, string[]? b) =>
        (a ?? []).SequenceEqual(b ?? [], StringComparer.Ordinal);

    private static bool SameCargoItems(CaravanCargoItem[]? a, CaravanCargoItem[]? b)
    {
        var left = a ?? [];
        var right = b ?? [];
        return left.Length == right.Length && left.Zip(right, (x, y) => x == y).All(eq => eq);
    }

    private static bool SameCargoLosses(CaravanCargoLoss[]? a, CaravanCargoLoss[]? b)
    {
        var left = a ?? [];
        var right = b ?? [];
        return left.Length == right.Length && left.Zip(right, (x, y) => x == y).All(eq => eq);
    }

    private static bool SameDispatch(CaravanDispatchRequest a, CaravanDispatchRequest b) =>
        a.EventId == b.EventId && a.Tick == b.Tick && a.CaravanId == b.CaravanId &&
        a.RouteId == b.RouteId && a.FromSiteId == b.FromSiteId && a.ToSiteId == b.ToSiteId &&
        a.LeaderId == b.LeaderId && SameStrings(a.EscortIds, b.EscortIds) &&
        SameStrings(a.MigrantIds, b.MigrantIds) && SameCargoItems(a.Cargo, b.Cargo) &&
        a.CoinEscrow == b.CoinEscrow && a.CoinAccount == b.CoinAccount &&
        a.ChronicleEntryId == b.ChronicleEntryId && a.SponsorId == b.SponsorId;

    private static bool SameCaravanEvent(CaravanEventRequest a, CaravanEventRequest b) =>
        a.EventId == b.EventId && a.Tick == b.Tick && a.CaravanId == b.CaravanId &&
        a.Kind == b.Kind && a.DelayTicks == b.DelayTicks && a.NewRouteId == b.NewRouteId &&
        SameCargoLosses(a.CargoLosses, b.CargoLosses) && a.CoinLost == b.CoinLost &&
        a.CoinLossAccount == b.CoinLossAccount && a.Reason == b.Reason &&
        a.ChronicleEntryId == b.ChronicleEntryId;

    private void ValidateClock(long tick, long socialTick, long lifecycleTick, long commerceTick, bool restore)
    {
        if (tick < 0 || tick > MaxTick)
            throw new ArgumentException("Supply a nonnegative tick within bounds.");
        if (tick < Tick)
            throw new ArgumentException("Network tick cannot move backward.");
        if (!restore && (tick < socialTick || tick < lifecycleTick || tick < commerceTick))
            throw new ArgumentException("Align network tick with social, lifecycle, and commerce history.");
    }

    private static void CheckChronicleRef(string? entryId, long tick, ChronicleBook? chronicle)
    {
        if (entryId == null) return;
        ModuleCatalog.CheckId(entryId, "chronicleEntryId");
        if (chronicle == null || !chronicle.TryGetEntry(entryId, out var cEntry))
            throw new ArgumentException($"Unknown chronicle entry '{entryId}'.");
        if (cEntry.Tick > tick)
            throw new ArgumentException($"Chronicle entry '{entryId}' postdates network action tick {tick}.");
    }

    private void RecordChronicleRef(string? entryId, long tick)
    {
        if (entryId == null) return;
        if (!chronicleRefs.TryGetValue(entryId, out long earliest) || tick < earliest)
            chronicleRefs[entryId] = tick;
    }

    private static bool RouteConnects(NetworkRouteView route, string fromSiteId, string toSiteId) =>
        (route.FromSiteId == fromSiteId && route.ToSiteId == toSiteId) ||
        (route.Bidirectional && route.FromSiteId == toSiteId && route.ToSiteId == fromSiteId);

    private int ActiveCaravansOnRoute(string routeId) =>
        caravans.Values.Count(c => c.Status == "inTransit" && c.RouteId == routeId);

    private int ActiveInboundCaravansTo(string siteId) =>
        caravans.Values.Count(c => c.Status == "inTransit" && c.ToSiteId == siteId);

    public bool DefineSettlement(
        SettlementDefRequest input,
        Social? social,
        AccountLedger? economy,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false,
        Func<string, bool>? isKnownActor = null,
        Func<string, int?>? depSeq = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.SiteId, "siteId");
        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.DefineSettlement != input)
                throw new InvalidOperationException("Network event ID already identifies a different settlement definition.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (input.Kind is not ("settlement" or "outpost" or "port" or "depot" or "camp"))
            throw new ArgumentException("Select settlement kind 'settlement', 'outpost', 'port', 'depot', or 'camp'.");
        if (input.Capacity is < 1 or > 100_000)
            throw new ArgumentException("Supply settlement capacity between 1 and 100000.");
        if (input.Region != null) ModuleCatalog.CheckId(input.Region, "region");
        if (input.AuthorityGroup != null)
        {
            ModuleCatalog.CheckId(input.AuthorityGroup, "authorityGroup");
            if (social == null) throw new InvalidOperationException("Enable social to bind a settlement authority group.");
            if (!social.GroupExists(input.AuthorityGroup))
                throw new ArgumentException("Unknown settlement authority group.");
        }
        if (input.TariffAccount != null)
        {
            ModuleCatalog.CheckId(input.TariffAccount, "tariffAccount");
            if (economy == null) throw new InvalidOperationException("Enable economy to bind a settlement tariff account.");
            if (isKnownActor?.Invoke(input.TariffAccount) == true && depSeq?.Invoke(input.TariffAccount) == null)
                throw new ArgumentException("Tariff account belongs to a departed or retired actor.");
            if (!economy.Exists(input.TariffAccount) || (restore ? economy.IsTreasury(input.TariffAccount) : economy.Protected(input.TariffAccount)))
                throw new ArgumentException("Tariff account must be an existing non-protected account.");
            if (!restore && economy.IsClosed(input.TariffAccount))
                throw new InvalidOperationException("Tariff account is closed after succession.");
        }
        if (settlements.ContainsKey(input.SiteId))
            throw new InvalidOperationException($"Settlement '{input.SiteId}' is already defined.");

        var view = new SettlementView(input.SiteId, input.Kind, input.Capacity, input.Tick,
            input.AuthorityGroup, input.TariffAccount, input.Region);
        settlements.Add(input.SiteId, view);
        var entry = new NetworkJournalEntry(DefineSettlement: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool DefineRoute(
        NetworkRouteRequest input,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.RouteId, "routeId");
        ModuleCatalog.CheckId(input.FromSiteId, "fromSiteId");
        ModuleCatalog.CheckId(input.ToSiteId, "toSiteId");
        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.DefineRoute != input)
                throw new InvalidOperationException("Network event ID already identifies a different route definition.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (input.FromSiteId == input.ToSiteId)
            throw new ArgumentException("Route endpoints must be distinct settlements.");
        if (!settlements.ContainsKey(input.FromSiteId) || !settlements.ContainsKey(input.ToSiteId))
            throw new ArgumentException("Define both endpoint settlements before creating a route.");
        if (input.LatencyTicks is < 1 or > 10_000 || input.TravelTicks is < 1 or > 10_000)
            throw new ArgumentException("Supply route latencyTicks and travelTicks between 1 and 10000.");
        if (input.RiskBps is < 0 or > 10_000 || input.TariffBps is < 0 or > 10_000)
            throw new ArgumentException("Supply route riskBps and tariffBps between 0 and 10000.");
        if (input.Capacity is < 1 or > 1000)
            throw new ArgumentException("Supply route capacity between 1 and 1000.");
        if (input.Status is not ("open" or "blocked"))
            throw new ArgumentException("Select route status 'open' or 'blocked'.");
        if (routes.TryGetValue(input.RouteId, out var existing))
        {
            if (existing.FromSiteId != input.FromSiteId || existing.ToSiteId != input.ToSiteId ||
                existing.Bidirectional != input.Bidirectional)
                throw new InvalidOperationException("Cannot reassign endpoints or directionality of an existing route.");
        }

        var view = new NetworkRouteView(input.RouteId, input.FromSiteId, input.ToSiteId,
            input.LatencyTicks, input.TravelTicks, input.RiskBps, input.TariffBps,
            input.Bidirectional, input.Capacity, input.Status, input.Tick);
        routes[input.RouteId] = view;
        var entry = new NetworkJournalEntry(DefineRoute: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool SetRelation(
        SettlementRelationRequest input,
        Func<string, bool> knownIdentity,
        Func<string, int?> depSeq,
        Social? social,
        ChronicleBook? chronicle,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.FromSiteId, "fromSiteId");
        ModuleCatalog.CheckId(input.ToSiteId, "toSiteId");
        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.SetRelation != input)
                throw new InvalidOperationException("Network event ID already identifies a different settlement relation.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (input.FromSiteId == input.ToSiteId)
            throw new ArgumentException("Settlement relation endpoints must be distinct.");
        if (!settlements.TryGetValue(input.FromSiteId, out var from) || !settlements.TryGetValue(input.ToSiteId, out var to))
            throw new ArgumentException("Define both settlements before setting a relation.");
        if (input.Kind is not ("neutral" or "treaty" or "embargo"))
            throw new ArgumentException("Select relation kind 'neutral', 'treaty', or 'embargo'.");
        if (input.TariffBpsOverride is < 0 or > 10_000)
            throw new ArgumentException("Supply tariffBpsOverride between 0 and 10000.");
        if (input.Kind != "treaty" && input.TariffBpsOverride != null)
            throw new ArgumentException("Supply tariffBpsOverride only on treaty relations.");
        if (input.Reason != null) ModuleCatalog.CheckId(input.Reason, "reason");
        if (!knownIdentity(input.ActorId) || depSeq(input.ActorId) == null)
            throw new ArgumentException("Relation actor must be an active, known identity.");
        if (inTransit.ContainsKey(input.ActorId))
            throw new ArgumentException("In-transit actor cannot enact settlement relations.");
        if (from.AuthorityGroup != null)
        {
            if (social == null || social.Leader(from.AuthorityGroup, input.Tick) != input.ActorId)
                throw new InvalidOperationException($"Settlement '{from.SiteId}' requires authority group '{from.AuthorityGroup}' leader to change relations.");
        }
        if (input.Bilateral && to.AuthorityGroup != null)
        {
            if (social == null || social.Leader(to.AuthorityGroup, input.Tick) != input.ActorId)
                throw new InvalidOperationException($"Settlement '{to.SiteId}' requires authority group '{to.AuthorityGroup}' leader for bilateral relations.");
        }
        CheckChronicleRef(input.ChronicleEntryId, input.Tick, chronicle);
        RecordChronicleRef(input.ChronicleEntryId, input.Tick);

        actorHistory.Add(input.ActorId);
        var rel = new SettlementRelationView(input.FromSiteId, input.ToSiteId, input.Kind, input.ActorId, input.Tick,
            input.TariffBpsOverride, input.Reason, input.ChronicleEntryId);
        relations[(input.FromSiteId, input.ToSiteId)] = rel;
        if (input.Bilateral)
        {
            relations[(input.ToSiteId, input.FromSiteId)] = rel with { FromSiteId = input.ToSiteId, ToSiteId = input.FromSiteId };
        }

        var entry = new NetworkJournalEntry(SetRelation: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool DispatchCaravan(
        CaravanDispatchRequest input,
        ActorIdentities ids,
        Func<string, int?> depSeq,
        Action<string, long> checkParticipantFree,
        Action<string, long> checkMigrantEligible,
        AccountLedger? economy,
        Commerce? commerce,
        LifecycleBook? lifecycle,
        ChronicleBook? chronicle,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false,
        Action<Trade>? recordTrade = null,
        Action? recordPayment = null,
        Action<LifecycleEvent>? consumeLifecycle = null,
        Action<IEnumerable<LifecycleEvent>>? validatePendingLifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CaravanId, "caravanId");
        ModuleCatalog.CheckId(input.RouteId, "routeId");
        ModuleCatalog.CheckId(input.FromSiteId, "fromSiteId");
        ModuleCatalog.CheckId(input.ToSiteId, "toSiteId");
        ModuleCatalog.CheckId(input.LeaderId, "leaderId");

        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.DispatchCaravan == null || !SameDispatch(prior.DispatchCaravan, input))
                throw new InvalidOperationException("Network event ID already identifies a different caravan dispatch.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (caravans.ContainsKey(input.CaravanId))
            throw new InvalidOperationException($"Caravan '{input.CaravanId}' already exists.");
        if (!settlements.TryGetValue(input.FromSiteId, out var from) || !settlements.TryGetValue(input.ToSiteId, out var to))
            throw new ArgumentException("Define both settlements before dispatching a caravan.");
        if (!routes.TryGetValue(input.RouteId, out var route) || !RouteConnects(route, input.FromSiteId, input.ToSiteId))
            throw new ArgumentException("Select a defined route connecting the caravan's origin and destination.");
        if (route.Status != "open")
            throw new InvalidOperationException($"Route '{route.RouteId}' is blocked.");
        if (relations.TryGetValue((input.FromSiteId, input.ToSiteId), out var rel) && rel.Kind == "embargo")
            throw new InvalidOperationException($"Embargo blocks caravan dispatch from '{input.FromSiteId}' to '{input.ToSiteId}'.");
        if (ActiveCaravansOnRoute(route.RouteId) >= route.Capacity)
            throw new InvalidOperationException($"Route '{route.RouteId}' is at active caravan capacity.");
        if (ActiveInboundCaravansTo(input.ToSiteId) >= to.Capacity)
            throw new InvalidOperationException($"Settlement '{input.ToSiteId}' is at inbound caravan capacity.");

        var escorts = input.EscortIds ?? [];
        var migrants = input.MigrantIds ?? [];
        if (escorts.Length > 32 || migrants.Length > 64)
            throw new ArgumentException("Caravan escort or migrant roster exceeds capacity limit.");

        var participants = new HashSet<string>(StringComparer.Ordinal) { input.LeaderId };
        foreach (string e in escorts)
        {
            ModuleCatalog.CheckId(e, "escortId");
            if (!participants.Add(e))
                throw new ArgumentException($"Duplicate or overlapping caravan participant '{e}'.");
        }
        foreach (string m in migrants)
        {
            ModuleCatalog.CheckId(m, "migrantId");
            if (!participants.Add(m))
                throw new ArgumentException($"Duplicate or overlapping caravan participant '{m}'.");
        }

        foreach (string a in participants)
        {
            if (!ids.Known(a) || depSeq(a) == null)
                throw new ArgumentException($"Caravan participant '{a}' must be an active known identity.");
            if (inTransit.ContainsKey(a))
                throw new InvalidOperationException($"Participant '{a}' is already in transit on caravan '{inTransit[a]}'.");
            if (!restore) checkParticipantFree(a, input.Tick);
        }

        if (input.SponsorId != null)
        {
            ModuleCatalog.CheckId(input.SponsorId, "sponsorId");
            if (participants.Contains(input.SponsorId))
                throw new ArgumentException($"Caravan sponsor '{input.SponsorId}' cannot also accompany the caravan.");
            if (!ids.Known(input.SponsorId) || depSeq(input.SponsorId) == null)
                throw new ArgumentException($"Caravan sponsor '{input.SponsorId}' must be an active known identity.");
            if (inTransit.ContainsKey(input.SponsorId))
                throw new InvalidOperationException($"Caravan sponsor '{input.SponsorId}' is already in transit on caravan '{inTransit[input.SponsorId]}'.");
        }

        if (migrants.Length > 0 && lifecycle == null)
            throw new InvalidOperationException("Enable lifecycle tracking or omit migrants.");
        foreach (string m in migrants)
        {
            if (!restore)
            {
                if (!lifecycle!.IsActiveTracked(m))
                    throw new ArgumentException($"Migrant '{m}' must have an active tracked lifecycle record.");
                if (lifecycle.HasActiveDependents(m))
                    throw new InvalidOperationException($"Transfer dependent care before migrating '{m}'.");
            }
            checkMigrantEligible(m, input.Tick);
        }

        var cargoItems = input.Cargo ?? [];
        if (cargoItems.Length > 64)
            throw new ArgumentException("Caravan cargo list exceeds maximum item count.");
        if (cargoItems.Length > 0 && commerce == null)
            throw new InvalidOperationException("Enable commerce to load caravan cargo.");
        var seenLots = new HashSet<string>(StringComparer.Ordinal);
        var normalizedCargo = new List<(CaravanCargoItem Item, string Owner, string Key)>(cargoItems.Length);
        for (int i = 0; i < cargoItems.Length; i++)
        {
            var item = cargoItems[i];
            if (item == null) throw new ArgumentException("Cargo item cannot be null.");
            ModuleCatalog.CheckId(item.LotId, "cargo.lotId");
            ModuleCatalog.CheckId(item.Good, "cargo.good");
            if (!seenLots.Add(item.LotId))
                throw new ArgumentException($"Duplicate cargo lot '{item.LotId}'.");
            if (item.Units <= 0)
                throw new ArgumentException("Cargo units must be positive.");
            string owner = item.OwnerId ?? input.SponsorId ?? input.LeaderId;
            ModuleCatalog.CheckId(owner, "cargo.ownerId");
            if (!participants.Contains(owner) && owner != input.SponsorId)
                throw new ArgumentException($"Cargo owner '{owner}' must be the caravan sponsor or accompany the caravan as leader, escort, or migrant.");
            if (!restore && !commerce!.HasFreeCargoLot(item.LotId, owner, input.FromSiteId, item.Good, item.Units))
                throw new ArgumentException($"Cargo lot '{item.LotId}' is unavailable, encumbered, or at the wrong site.");
            string cargoKey = DeterministicId($"{input.EventId}/load/{i.ToString(CultureInfo.InvariantCulture)}");
            normalizedCargo.Add((item, owner, cargoKey));
        }

        int effectiveTariffBps = rel?.TariffBpsOverride ?? route.TariffBps;
        if (input.CoinEscrow < 0)
            throw new ArgumentException("Supply nonnegative coinEscrow.");
        if (input.CoinEscrow == 0 && input.CoinAccount != null)
            throw new ArgumentException("Omit coinAccount when coinEscrow is zero.");
        if (input.CoinEscrow > 0)
        {
            if (economy == null) throw new InvalidOperationException("Enable economy for caravan coin escrow.");
            ModuleCatalog.CheckId(input.CoinAccount, "coinAccount");
            if (ids.Known(input.CoinAccount!) && depSeq(input.CoinAccount!) == null)
                throw new ArgumentException("Caravan coin account belongs to a departed or retired actor.");
            if (!economy.Exists(input.CoinAccount!) || (restore ? economy.IsTreasury(input.CoinAccount!) : economy.Protected(input.CoinAccount!)))
                throw new ArgumentException("Coin account must be an existing non-protected account.");
            if (!restore && economy.IsClosed(input.CoinAccount!))
                throw new InvalidOperationException("Caravan coin account is closed after succession.");
            if (!restore && economy.Balance(input.CoinAccount!).Amount < input.CoinEscrow)
                throw new InvalidOperationException("Insufficient funds for caravan coin escrow.");
            if (effectiveTariffBps > 0 && to.TariffAccount != null)
            {
                if (!economy.Exists(to.TariffAccount) || (restore ? economy.IsTreasury(to.TariffAccount) : economy.Protected(to.TariffAccount)))
                    throw new ArgumentException("Destination tariff account must be an existing non-protected account.");
                if (!restore && economy.IsClosed(to.TariffAccount))
                    throw new InvalidOperationException("Destination tariff account is closed after succession.");
                if (economy.Balance(to.TariffAccount).Currency != economy.Balance(input.CoinAccount!).Currency)
                    throw new ArgumentException("Caravan coin account currency must match destination tariff account currency.");
            }
        }

        CheckChronicleRef(input.ChronicleEntryId, input.Tick, chronicle);

        if (!restore)
        {
            if (input.CoinEscrow > 0)
            {
                string escrowPayId = DeterministicId($"{input.EventId}/escrow");
                if (economy!.HasSettlementKey("caravan", escrowPayId) || economy.HeldForCaravan(input.CaravanId) != 0)
                    throw new InvalidOperationException("Conflicting or duplicate caravan escrow ledger entry.");
            }
            foreach (var (_, _, cargoKey) in normalizedCargo)
            {
                if (commerce!.HasEvent(cargoKey) || commerce.HasLot(cargoKey))
                    throw new InvalidOperationException($"Conflicting commerce event or lot '{cargoKey}' on caravan dispatch.");
            }
            foreach (string m in migrants)
            {
                string migEvId = DeterministicId($"{input.EventId}/mig/{m}");
                if (lifecycle!.HasEvent(migEvId))
                    throw new InvalidOperationException($"Conflicting lifecycle event '{migEvId}' on caravan dispatch.");
            }
        }

        var migrantEvents = migrants.Select(m => new LifecycleEvent(
            DeterministicId($"{input.EventId}/mig/{m}"), input.Tick, m, "migrate",
            HomeSite: input.FromSiteId, Reason: "caravan:" + input.CaravanId)).ToArray();
        if (!restore && migrantEvents.Length > 0)
            validatePendingLifecycle?.Invoke(migrantEvents);

        // Commit cross-module custody mutations after all preflight checks pass.
        if (input.CoinEscrow > 0)
        {
            string escrowPayId = DeterministicId($"{input.EventId}/escrow");
            economy!.Settle("caravan", escrowPayId, input.CoinAccount!, input.CoinAccount!, input.CoinEscrow,
                order: "caravan/" + input.CaravanId, reserve: true, replay: restore);
            recordPayment?.Invoke();
        }

        var cargoStates = new List<CargoState>(normalizedCargo.Count);
        foreach (var (item, owner, cargoKey) in normalizedCargo)
        {
            var loadTrade = new Trade(cargoKey, "caravanLoad", owner, input.Tick, Reference: item.LotId,
                Other: input.ToSiteId, Site: input.FromSiteId, Good: item.Good, Units: item.Units,
                Tool: input.CaravanId);
            if (!restore)
            {
                if (!commerce!.Execute(loadTrade, economy, null))
                    throw new InvalidOperationException($"Failed to load cargo lot '{item.LotId}'.");
            }
            else
            {
                recordTrade?.Invoke(loadTrade);
            }
            cargoStates.Add(new(cargoKey, item.LotId, owner, item.Good, item.Units));
        }

        foreach (var migEv in migrantEvents)
        {
            if (!restore)
            {
                if (!lifecycle!.Record(migEv, ids, _ => false, restore: false))
                    throw new InvalidOperationException($"Failed to record caravan migration for '{migEv.ActorId}'.");
            }
            else
            {
                consumeLifecycle?.Invoke(migEv);
            }
        }

        RecordChronicleRef(input.ChronicleEntryId, input.Tick);
        foreach (string a in participants)
        {
            inTransit.Add(a, input.CaravanId);
            actorHistory.Add(a);
        }
        if (input.SponsorId != null)
            actorHistory.Add(input.SponsorId);

        long eta = checked(input.Tick + route.TravelTicks);
        var state = new CaravanState(input.CaravanId, input.RouteId, input.FromSiteId, input.ToSiteId,
            input.LeaderId, escorts.ToArray(), migrants.ToArray(), input.Tick, eta, effectiveTariffBps,
            input.CoinAccount, input.CoinEscrow, cargoStates, input.SponsorId);
        caravans.Add(input.CaravanId, state);

        var entry = new NetworkJournalEntry(DispatchCaravan: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool ReportCaravanEvent(
        CaravanEventRequest input,
        ActorIdentities ids,
        Func<string, int?> depSeq,
        AccountLedger? economy,
        Commerce? commerce,
        LifecycleBook? lifecycle,
        ChronicleBook? chronicle,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false,
        Action<Trade>? recordTrade = null,
        Action? recordPayment = null,
        Action<LifecycleEvent>? consumeLifecycle = null,
        Action<IEnumerable<LifecycleEvent>>? validatePendingLifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CaravanId, "caravanId");

        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.CaravanEvent == null || !SameCaravanEvent(prior.CaravanEvent, input))
                throw new InvalidOperationException("Network event ID already identifies a different caravan event.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (!caravans.TryGetValue(input.CaravanId, out var caravan))
            throw new ArgumentException($"Unknown caravan '{input.CaravanId}'.");
        if (caravan.Status != "inTransit")
            throw new InvalidOperationException($"Caravan '{input.CaravanId}' is no longer in transit.");
        if (input.Reason != null) ModuleCatalog.CheckId(input.Reason, "reason");
        CheckChronicleRef(input.ChronicleEntryId, input.Tick, chronicle);

        switch (input.Kind)
        {
            case "delay":
            {
                if (input.DelayTicks is < 1 or > 10_000 || input.NewRouteId != null ||
                    input.CargoLosses != null || input.CoinLost != 0 || input.CoinLossAccount != null)
                    throw new ArgumentException("Caravan delay requires delayTicks in 1..10000 without reroute or loss fields.");
                caravan.EtaTick = checked(caravan.EtaTick + input.DelayTicks);
                foreach (var msg in messages.Values)
                    if (msg.Status == "inFlight" && msg.CaravanId == caravan.CaravanId)
                        msg.ScheduledArrivalTick = caravan.EtaTick;
                break;
            }
            case "reroute":
            {
                if (input.DelayTicks is < 0 or > 10_000 || input.NewRouteId == null ||
                    input.CargoLosses != null || input.CoinLost != 0 || input.CoinLossAccount != null)
                    throw new ArgumentException("Caravan reroute requires newRouteId and delayTicks in 0..10000.");
                ModuleCatalog.CheckId(input.NewRouteId, "newRouteId");
                if (!routes.TryGetValue(input.NewRouteId, out var nextRoute) ||
                    !RouteConnects(nextRoute, caravan.FromSiteId, caravan.ToSiteId))
                    throw new ArgumentException("Reroute target must connect the same origin and destination settlements.");
                if (nextRoute.Status != "open")
                    throw new InvalidOperationException($"Reroute target '{nextRoute.RouteId}' is blocked.");
                if (relations.TryGetValue((caravan.FromSiteId, caravan.ToSiteId), out var rel) && rel.Kind == "embargo")
                    throw new InvalidOperationException($"Embargo blocks caravan reroute from '{caravan.FromSiteId}' to '{caravan.ToSiteId}'.");
                if (nextRoute.RouteId != caravan.RouteId && ActiveCaravansOnRoute(nextRoute.RouteId) >= nextRoute.Capacity)
                    throw new InvalidOperationException($"Reroute target '{nextRoute.RouteId}' is at active caravan capacity.");
                caravan.RouteId = nextRoute.RouteId;
                caravan.EtaTick = Math.Max(input.Tick + 1, checked(caravan.EtaTick + input.DelayTicks));
                foreach (var msg in messages.Values)
                    if (msg.Status == "inFlight" && msg.CaravanId == caravan.CaravanId)
                        msg.ScheduledArrivalTick = caravan.EtaTick;
                break;
            }
            case "loss":
            {
                if (input.DelayTicks != 0 || input.NewRouteId != null)
                    throw new ArgumentException("Omit delayTicks and newRouteId on caravan loss.");
                var losses = input.CargoLosses ?? [];
                if (losses.Length == 0 && input.CoinLost == 0)
                    throw new ArgumentException("Supply cargoLosses and/or positive coinLost for caravan loss.");
                if (input.CoinLost < 0 || input.CoinLost > caravan.RemainingCoinEscrow)
                    throw new ArgumentException("CoinLost must be within remaining caravan coin escrow.");
                if (input.CoinLost == 0 && input.CoinLossAccount != null)
                    throw new ArgumentException("Omit coinLossAccount when coinLost is zero.");
                if (input.CoinLost > 0)
                {
                    if (economy == null) throw new InvalidOperationException("Enable economy for caravan coin loss.");
                    ModuleCatalog.CheckId(input.CoinLossAccount, "coinLossAccount");
                    if (ids.Known(input.CoinLossAccount!) && depSeq(input.CoinLossAccount!) == null)
                        throw new ArgumentException("Caravan coin loss sink belongs to a departed or retired actor.");
                    if (input.CoinLossAccount == caravan.CoinAccount)
                        throw new ArgumentException("Coin loss sink must differ from the caravan's escrow account.");
                    if (!economy.Exists(input.CoinLossAccount!) || (restore ? economy.IsTreasury(input.CoinLossAccount!) : economy.Protected(input.CoinLossAccount!)))
                        throw new ArgumentException("Coin loss sink must be an existing non-protected account.");
                    if (economy.Balance(input.CoinLossAccount!).Currency != economy.Balance(caravan.CoinAccount!).Currency)
                        throw new ArgumentException("Coin loss sink currency must match caravan escrow currency.");
                }

                if (losses.Length > 0 && commerce == null)
                    throw new InvalidOperationException("Enable commerce for caravan cargo loss.");
                var matched = new List<(CargoState Cargo, int Units, int Index)>(losses.Length);
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < losses.Length; i++)
                {
                    var loss = losses[i];
                    if (loss == null) throw new ArgumentException("Cargo loss entry cannot be null.");
                    ModuleCatalog.CheckId(loss.LotId, "cargoLosses.lotId");
                    if (loss.LostUnits <= 0)
                        throw new ArgumentException("LostUnits must be positive.");
                    var cargo = caravan.Cargo.FirstOrDefault(c => c.CargoKey == loss.LotId || c.OriginalLotId == loss.LotId)
                        ?? throw new ArgumentException($"Cargo lot '{loss.LotId}' is not on caravan '{caravan.CaravanId}'.");
                    if (!seenKeys.Add(cargo.CargoKey))
                        throw new ArgumentException($"Duplicate cargo loss reference '{loss.LotId}'.");
                    if (loss.LostUnits > cargo.RemainingUnits)
                        throw new ArgumentException($"LostUnits exceeds remaining cargo units on '{cargo.OriginalLotId}'.");
                    matched.Add((cargo, loss.LostUnits, i));
                }

                if (!restore)
                {
                    if (input.CoinLost > 0)
                    {
                        if (economy!.Protected(caravan.CoinAccount!) || economy.IsClosed(caravan.CoinAccount!) ||
                            economy.IsClosed(input.CoinLossAccount!))
                            throw new InvalidOperationException("Caravan escrow or coin loss account is protected or closed.");
                        string preLossPayId = DeterministicId($"{input.EventId}/loss");
                        if (economy.HasSettlementKey("caravan", preLossPayId) ||
                            economy.HeldForCaravan(caravan.CaravanId) < input.CoinLost)
                            throw new InvalidOperationException("Caravan escrow cannot satisfy coin loss settlement.");
                        _ = checked(economy.Balance(input.CoinLossAccount!).Amount + input.CoinLost);
                    }
                    foreach (var (cargo, lostUnits, idx) in matched)
                    {
                        string preLossTradeId = DeterministicId($"{input.EventId}/loss/{idx.ToString(CultureInfo.InvariantCulture)}");
                        if (commerce!.HasEvent(preLossTradeId) ||
                            !commerce.TryGetCaravanCargoLot(cargo.CargoKey, out var liveLot) ||
                            liveLot.CaravanId != caravan.CaravanId || liveLot.Owner != cargo.OwnerId ||
                            liveLot.Good != cargo.Good || lostUnits > liveLot.RemainingUnits)
                            throw new InvalidOperationException($"Caravan cargo lot '{cargo.OriginalLotId}' cannot record loss.");
                    }
                }

                if (input.CoinLost > 0)
                {
                    string lossPayId = DeterministicId($"{input.EventId}/loss");
                    economy!.Settle("caravan", lossPayId, caravan.CoinAccount!, input.CoinLossAccount!, input.CoinLost,
                        order: "caravan/" + caravan.CaravanId, reserve: false, replay: restore);
                    recordPayment?.Invoke();
                    caravan.RemainingCoinEscrow -= input.CoinLost;
                    caravan.LostCoin += input.CoinLost;
                }

                foreach (var (cargo, lostUnits, idx) in matched)
                {
                    string lossTradeId = DeterministicId($"{input.EventId}/loss/{idx.ToString(CultureInfo.InvariantCulture)}");
                    var lossTrade = new Trade(lossTradeId, "caravanLoss", cargo.OwnerId, input.Tick,
                        Reference: cargo.CargoKey, Other: caravan.ToSiteId, Site: caravan.FromSiteId,
                        Good: cargo.Good, Units: lostUnits, Tool: caravan.CaravanId);
                    if (!restore)
                    {
                        if (!commerce!.Execute(lossTrade, economy, null))
                            throw new InvalidOperationException($"Failed to record caravan cargo loss on '{cargo.OriginalLotId}'.");
                    }
                    else
                    {
                        recordTrade?.Invoke(lossTrade);
                    }
                    cargo.RemainingUnits -= lostUnits;
                    cargo.LostUnits += lostUnits;
                }
                break;
            }
            case "abort":
            {
                if (input.DelayTicks != 0 || input.NewRouteId != null ||
                    input.CargoLosses != null || input.CoinLost != 0 || input.CoinLossAccount != null)
                    throw new ArgumentException("Omit delay, reroute, and loss fields on caravan abort.");

                var surviving = caravan.Cargo.Where(c => c.RemainingUnits > 0).ToArray();
                if (surviving.Length > 0 && commerce == null)
                    throw new InvalidOperationException("Enable commerce to abort a cargo caravan.");
                if (caravan.RemainingCoinEscrow > 0 && economy == null)
                    throw new InvalidOperationException("Enable economy to refund caravan coin escrow.");
                if (caravan.MigrantIds.Length > 0 && lifecycle == null)
                    throw new InvalidOperationException("Enable lifecycle tracking to abort a migrant caravan.");

                foreach (var cargo in surviving)
                {
                    if (ids.Known(cargo.OwnerId) && depSeq(cargo.OwnerId) == null &&
                        !caravan.MigrantIds.Contains(cargo.OwnerId, StringComparer.Ordinal))
                        throw new InvalidOperationException($"Caravan cargo owner '{cargo.OwnerId}' has departed or retired.");
                }
                if (caravan.RemainingCoinEscrow > 0 &&
                    ids.Known(caravan.CoinAccount!) && depSeq(caravan.CoinAccount!) == null &&
                    !caravan.MigrantIds.Contains(caravan.CoinAccount!, StringComparer.Ordinal))
                    throw new InvalidOperationException("Caravan escrow account belongs to a departed or retired actor.");

                if (!restore)
                {
                    for (int i = 0; i < surviving.Length; i++)
                    {
                        var cargo = surviving[i];
                        string preRetId = DeterministicId($"{input.EventId}/ret/{i.ToString(CultureInfo.InvariantCulture)}");
                        if (commerce!.HasEvent(preRetId) || commerce.HasLot(preRetId) ||
                            !commerce.TryGetCaravanCargoLot(cargo.CargoKey, out var liveLot) ||
                            liveLot.CaravanId != caravan.CaravanId || liveLot.Owner != cargo.OwnerId ||
                            liveLot.Good != cargo.Good || liveLot.OriginSite != caravan.FromSiteId ||
                            liveLot.RemainingUnits != cargo.RemainingUnits)
                            throw new InvalidOperationException($"Caravan cargo lot '{cargo.OriginalLotId}' cannot be returned on abort.");
                    }
                    if (caravan.RemainingCoinEscrow > 0)
                    {
                        if (economy!.Protected(caravan.CoinAccount!) || economy.IsClosed(caravan.CoinAccount!))
                            throw new InvalidOperationException("Caravan escrow account is protected or closed.");
                        string preRefundId = DeterministicId($"{input.EventId}/refund");
                        if (economy.HasSettlementKey("caravan", preRefundId) ||
                            economy.HeldForCaravan(caravan.CaravanId) < caravan.RemainingCoinEscrow)
                            throw new InvalidOperationException("Caravan escrow cannot satisfy abort refund.");
                        _ = checked(economy.Balance(caravan.CoinAccount!).Amount + caravan.RemainingCoinEscrow);
                    }
                    foreach (string m in caravan.MigrantIds)
                    {
                        string preRetMigId = DeterministicId($"{input.EventId}/ret/{m}");
                        if (lifecycle!.HasEvent(preRetMigId) || !lifecycle.IsInactive(m) || lifecycle.IsDeceased(m))
                            throw new InvalidOperationException($"Migrant '{m}' cannot return on caravan abort.");
                    }
                }

                var abortArrivals = caravan.MigrantIds.Select(m => new LifecycleEvent(
                    DeterministicId($"{input.EventId}/ret/{m}"), input.Tick, m, "arrive",
                    HomeSite: caravan.FromSiteId, Reason: "caravanAbort:" + caravan.CaravanId)).ToArray();
                if (!restore && abortArrivals.Length > 0)
                    validatePendingLifecycle?.Invoke(abortArrivals);

                for (int i = 0; i < surviving.Length; i++)
                {
                    var cargo = surviving[i];
                    string retId = DeterministicId($"{input.EventId}/ret/{i.ToString(CultureInfo.InvariantCulture)}");
                    var retTrade = new Trade(retId, "caravanReturn", cargo.OwnerId, input.Tick,
                        Reference: cargo.CargoKey, Other: caravan.ToSiteId, Site: caravan.FromSiteId,
                        Good: cargo.Good, Units: cargo.RemainingUnits, Tool: caravan.CaravanId);
                    if (!restore)
                    {
                        if (!commerce!.Execute(retTrade, economy, null))
                            throw new InvalidOperationException($"Failed to return cargo lot '{cargo.OriginalLotId}' on abort.");
                    }
                    else
                    {
                        recordTrade?.Invoke(retTrade);
                    }
                    cargo.RemainingUnits = 0;
                }

                if (caravan.RemainingCoinEscrow > 0)
                {
                    long refund = caravan.RemainingCoinEscrow;
                    string refundId = DeterministicId($"{input.EventId}/refund");
                    economy!.Settle("caravan", refundId, caravan.CoinAccount!, caravan.CoinAccount!, refund,
                        order: "caravan/" + caravan.CaravanId, reserve: false, replay: restore);
                    recordPayment?.Invoke();
                    caravan.PayoutCoin += refund;
                    caravan.RemainingCoinEscrow = 0;
                }

                foreach (var arrEv in abortArrivals)
                {
                    if (!restore)
                    {
                        if (!lifecycle!.Record(arrEv, ids, _ => false, restore: false))
                            throw new InvalidOperationException($"Failed to return migrant '{arrEv.ActorId}' on caravan abort.");
                    }
                    else
                    {
                        consumeLifecycle?.Invoke(arrEv);
                    }
                }

                foreach (string a in caravan.AllParticipants)
                    inTransit.Remove(a);
                caravan.Status = "aborted";
                caravan.CompletedTick = input.Tick;

                foreach (var msg in messages.Values.Where(m => m.CaravanId == caravan.CaravanId && m.Status == "inFlight"))
                {
                    msg.Status = "failed";
                    msg.SettledTick = input.Tick;
                }
                break;
            }
            default:
                throw new ArgumentException("Select caravan event kind 'delay', 'reroute', 'loss', or 'abort'.");
        }

        RecordChronicleRef(input.ChronicleEntryId, input.Tick);
        var entry = new NetworkJournalEntry(CaravanEvent: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool ArriveCaravan(
        CaravanArriveRequest input,
        ActorIdentities ids,
        Func<string, int?> depSeq,
        AccountLedger? economy,
        Commerce? commerce,
        LifecycleBook? lifecycle,
        ChronicleBook? chronicle,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false,
        Action<Trade>? recordTrade = null,
        Action? recordPayment = null,
        Action<LifecycleEvent>? consumeLifecycle = null,
        Action<IEnumerable<LifecycleEvent>>? validatePendingLifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CaravanId, "caravanId");
        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.ArriveCaravan != input)
                throw new InvalidOperationException("Network event ID already identifies a different caravan arrival.");
            return false;
        }
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (!caravans.TryGetValue(input.CaravanId, out var caravan))
            throw new ArgumentException($"Unknown caravan '{input.CaravanId}'.");
        if (caravan.Status != "inTransit")
            throw new InvalidOperationException($"Caravan '{input.CaravanId}' is no longer in transit.");
        if (input.Tick < caravan.EtaTick)
            throw new ArgumentException($"Caravan '{caravan.CaravanId}' cannot arrive before ETA tick {caravan.EtaTick}.");

        if (caravan.RemainingCoinEscrow == 0 && input.PayoutAccount != null)
            throw new ArgumentException("Omit payoutAccount when caravan has no remaining coin escrow.");
        if (caravan.RemainingCoinEscrow > 0 && input.PayoutAccount != null)
        {
            if (economy == null) throw new InvalidOperationException("Enable economy for caravan coin payout.");
            ModuleCatalog.CheckId(input.PayoutAccount, "payoutAccount");
            if (ids.Known(input.PayoutAccount) && depSeq(input.PayoutAccount) == null &&
                !caravan.MigrantIds.Contains(input.PayoutAccount, StringComparer.Ordinal))
                throw new ArgumentException("Caravan payout account belongs to a departed or retired actor.");
            if (!economy.Exists(input.PayoutAccount) || (restore ? economy.IsTreasury(input.PayoutAccount) : economy.Protected(input.PayoutAccount)))
                throw new ArgumentException("Payout account must be an existing non-protected account.");
            if (economy.Balance(input.PayoutAccount).Currency != economy.Balance(caravan.CoinAccount!).Currency)
                throw new ArgumentException("Payout account currency must match caravan coin account currency.");
        }
        CheckChronicleRef(input.ChronicleEntryId, input.Tick, chronicle);

        var to = settlements[caravan.ToSiteId];
        var surviving = caravan.Cargo.Where(c => c.RemainingUnits > 0).ToArray();
        if (surviving.Length > 0 && commerce == null)
            throw new InvalidOperationException("Enable commerce to deliver caravan cargo.");
        if (caravan.MigrantIds.Length > 0 && lifecycle == null)
            throw new InvalidOperationException("Enable lifecycle tracking to complete caravan migration.");

        long escrow = caravan.RemainingCoinEscrow;
        if (escrow > 0 && economy == null)
            throw new InvalidOperationException("Enable economy for caravan coin settlement.");
        long tariff = escrow > 0 && to.TariffAccount != null && caravan.EffectiveTariffBps > 0
            ? (long)((Int128)escrow * caravan.EffectiveTariffBps / 10_000)
            : 0;
        long payout = escrow - tariff;
        string? payoutTarget = payout > 0 ? (input.PayoutAccount ?? caravan.CoinAccount!) : null;

        foreach (var cargo in surviving)
        {
            if (ids.Known(cargo.OwnerId) && depSeq(cargo.OwnerId) == null &&
                !caravan.MigrantIds.Contains(cargo.OwnerId, StringComparer.Ordinal))
                throw new InvalidOperationException($"Caravan cargo owner '{cargo.OwnerId}' has departed or retired.");
        }
        if (escrow > 0)
        {
            if (ids.Known(caravan.CoinAccount!) && depSeq(caravan.CoinAccount!) == null &&
                !caravan.MigrantIds.Contains(caravan.CoinAccount!, StringComparer.Ordinal))
                throw new InvalidOperationException("Caravan escrow account belongs to a departed or retired actor.");
            if (tariff > 0 && ids.Known(to.TariffAccount!) && depSeq(to.TariffAccount!) == null)
                throw new InvalidOperationException("Destination tariff account belongs to a departed or retired actor.");
        }

        if (!restore)
        {
            for (int i = 0; i < surviving.Length; i++)
            {
                var cargo = surviving[i];
                string preDelivId = DeterministicId($"{input.EventId}/deliv/{i.ToString(CultureInfo.InvariantCulture)}");
                if (commerce!.HasEvent(preDelivId) || commerce.HasLot(preDelivId) ||
                    !commerce.TryGetCaravanCargoLot(cargo.CargoKey, out var liveLot) ||
                    liveLot.CaravanId != caravan.CaravanId || liveLot.Owner != cargo.OwnerId ||
                    liveLot.Good != cargo.Good || liveLot.DestinationSite != caravan.ToSiteId ||
                    liveLot.RemainingUnits != cargo.RemainingUnits)
                    throw new InvalidOperationException($"Caravan cargo lot '{cargo.OriginalLotId}' cannot be delivered.");
            }
            if (escrow > 0)
            {
                if (economy!.Protected(caravan.CoinAccount!) || economy.IsClosed(caravan.CoinAccount!))
                    throw new InvalidOperationException("Caravan escrow account is protected or closed.");
                if (economy.HeldForCaravan(caravan.CaravanId) < escrow)
                    throw new InvalidOperationException("Caravan escrow cannot satisfy arrival payout and tariff.");
                string coinCurr = economy.Balance(caravan.CoinAccount!).Currency;
                if (tariff > 0)
                {
                    if (!economy.Exists(to.TariffAccount!) || economy.Protected(to.TariffAccount!) || economy.IsClosed(to.TariffAccount!))
                        throw new InvalidOperationException("Destination tariff account is missing, protected, or closed.");
                    if (economy.Balance(to.TariffAccount!).Currency != coinCurr)
                        throw new ArgumentException("Destination tariff account currency mismatch.");
                    if (economy.HasSettlementKey("caravan", DeterministicId($"{input.EventId}/tariff")))
                        throw new InvalidOperationException("Conflicting caravan tariff settlement.");
                }
                if (payout > 0)
                {
                    if (!economy.Exists(payoutTarget!) || economy.Protected(payoutTarget!) || economy.IsClosed(payoutTarget!))
                        throw new InvalidOperationException("Caravan payout account is missing, protected, or closed.");
                    if (economy.Balance(payoutTarget!).Currency != coinCurr)
                        throw new ArgumentException("Payout account currency must match caravan coin account currency.");
                    if (economy.HasSettlementKey("caravan", DeterministicId($"{input.EventId}/payout")))
                        throw new InvalidOperationException("Conflicting caravan payout settlement.");
                }
                if (tariff > 0 && payout > 0 && to.TariffAccount == payoutTarget)
                    _ = checked(economy.Balance(to.TariffAccount!).Amount + escrow);
                else
                {
                    if (tariff > 0) _ = checked(economy.Balance(to.TariffAccount!).Amount + tariff);
                    if (payout > 0) _ = checked(economy.Balance(payoutTarget!).Amount + payout);
                }
            }
            foreach (string m in caravan.MigrantIds)
            {
                string preArrEvId = DeterministicId($"{input.EventId}/arr/{m}");
                if (lifecycle!.HasEvent(preArrEvId) || !lifecycle.IsInactive(m) || lifecycle.IsDeceased(m))
                    throw new InvalidOperationException($"Migrant '{m}' cannot arrive on caravan completion.");
            }
        }

        var arriveMigrants = caravan.MigrantIds.Select(m => new LifecycleEvent(
            DeterministicId($"{input.EventId}/arr/{m}"), input.Tick, m, "arrive",
            HomeSite: caravan.ToSiteId, Reason: "caravan:" + caravan.CaravanId)).ToArray();
        if (!restore && arriveMigrants.Length > 0)
            validatePendingLifecycle?.Invoke(arriveMigrants);

        for (int i = 0; i < surviving.Length; i++)
        {
            var cargo = surviving[i];
            string delivId = DeterministicId($"{input.EventId}/deliv/{i.ToString(CultureInfo.InvariantCulture)}");
            var delivTrade = new Trade(delivId, "caravanDeliver", cargo.OwnerId, input.Tick,
                Reference: cargo.CargoKey, Other: caravan.ToSiteId, Site: caravan.ToSiteId,
                Good: cargo.Good, Units: cargo.RemainingUnits, Tool: caravan.CaravanId);
            if (!restore)
            {
                if (!commerce!.Execute(delivTrade, economy, null))
                    throw new InvalidOperationException($"Failed to deliver cargo lot '{cargo.OriginalLotId}'.");
            }
            else
            {
                recordTrade?.Invoke(delivTrade);
            }
            cargo.RemainingUnits = 0;
        }

        if (escrow > 0)
        {
            if (tariff > 0)
            {
                string tariffPayId = DeterministicId($"{input.EventId}/tariff");
                economy!.Settle("caravan", tariffPayId, caravan.CoinAccount!, to.TariffAccount!, tariff,
                    order: "caravan/" + caravan.CaravanId, reserve: false, replay: restore);
                recordPayment?.Invoke();
                caravan.TariffPaid += tariff;
            }
            if (payout > 0)
            {
                string payoutPayId = DeterministicId($"{input.EventId}/payout");
                economy!.Settle("caravan", payoutPayId, caravan.CoinAccount!, payoutTarget!, payout,
                    order: "caravan/" + caravan.CaravanId, reserve: false, replay: restore);
                recordPayment?.Invoke();
                caravan.PayoutCoin += payout;
            }
            caravan.RemainingCoinEscrow = 0;
        }

        foreach (var arrEv in arriveMigrants)
        {
            if (!restore)
            {
                if (!lifecycle!.Record(arrEv, ids, _ => false, restore: false))
                    throw new InvalidOperationException($"Failed to complete migration arrival for '{arrEv.ActorId}'.");
            }
            else
            {
                consumeLifecycle?.Invoke(arrEv);
            }
        }

        foreach (string a in caravan.AllParticipants)
            inTransit.Remove(a);
        caravan.Status = "arrived";
        caravan.CompletedTick = input.Tick;
        RecordChronicleRef(input.ChronicleEntryId, input.Tick);

        var entry = new NetworkJournalEntry(ArriveCaravan: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public bool SendDelayedMessage(
        DelayedMessageRequest input,
        Func<string, bool> knownIdentity,
        Func<string, int?> depSeq,
        Social? social,
        ChronicleBook? chronicle,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.SenderId, "senderId");
        ModuleCatalog.CheckId(input.RecipientId, "recipientId");
        ModuleCatalog.CheckId(input.FromSiteId, "fromSiteId");
        ModuleCatalog.CheckId(input.ToSiteId, "toSiteId");

        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.SendMessage != input)
                throw new InvalidOperationException("Network event ID already identifies a different delayed message.");
            return false;
        }
        if (social == null) throw new InvalidOperationException("Enable social to send delayed settlement messages.");
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (input.FromSiteId == input.ToSiteId)
            throw new ArgumentException("Delayed messages require distinct origin and destination settlements.");
        if (!settlements.ContainsKey(input.FromSiteId) || !settlements.ContainsKey(input.ToSiteId))
            throw new ArgumentException("Define both endpoint settlements before sending a delayed message.");
        if (input.SenderId == input.RecipientId)
            throw new ArgumentException("Delayed message sender and recipient must differ.");
        if (!knownIdentity(input.SenderId) || depSeq(input.SenderId) == null ||
            !knownIdentity(input.RecipientId) || depSeq(input.RecipientId) == null)
            throw new ArgumentException("Delayed message sender and recipient must be active known identities.");
        if (input.Confidence is < 1 or > 100)
            throw new ArgumentException("Supply message confidence between 1 and 100.");
        if (input.Until != null && input.Until <= input.Tick)
            throw new ArgumentException("Message expiration tick must follow send tick.");

        if ((input.RouteId == null) == (input.CaravanId == null))
            throw new ArgumentException("Supply either routeId or caravanId for delayed message transport.");

        string channel;
        long scheduledArrival;
        if (input.RouteId != null)
        {
            ModuleCatalog.CheckId(input.RouteId, "routeId");
            if (!routes.TryGetValue(input.RouteId, out var route) || !RouteConnects(route, input.FromSiteId, input.ToSiteId))
                throw new ArgumentException("Select a defined route connecting origin and destination.");
            if (route.Status != "open")
                throw new InvalidOperationException($"Route '{route.RouteId}' is blocked.");
            if (inTransit.ContainsKey(input.SenderId))
                throw new ArgumentException("In-transit sender cannot dispatch via a standalone courier route.");
            if (inTransit.ContainsKey(input.RecipientId))
                throw new ArgumentException("Cannot target an in-transit recipient on a courier route.");
            channel = "courier";
            scheduledArrival = checked(input.Tick + route.LatencyTicks);
        }
        else
        {
            ModuleCatalog.CheckId(input.CaravanId, "caravanId");
            if (!caravans.TryGetValue(input.CaravanId!, out var caravan) || caravan.Status != "inTransit" ||
                caravan.FromSiteId != input.FromSiteId || caravan.ToSiteId != input.ToSiteId)
                throw new ArgumentException("Select an active in-transit caravan matching the message endpoints.");
            if (input.Tick != caravan.DispatchTick)
                throw new ArgumentException("Caravan messages must be attached at the caravan's dispatch tick.");
            if (inTransit.TryGetValue(input.SenderId, out string? sCar) && sCar != caravan.CaravanId)
                throw new ArgumentException("Sender is currently in transit on a different caravan.");
            if (inTransit.ContainsKey(input.RecipientId))
                throw new ArgumentException("Recipient is currently in transit.");
            channel = "caravan";
            scheduledArrival = caravan.EtaTick;
        }

        int modeCount =
            (input.SourceEventId != null ? 1 : 0) +
            (input.IsFalseClaim ? 1 : 0) +
            (input.Retracts != null ? 1 : 0);
        if (modeCount != 1)
            throw new ArgumentException("Specify exactly one message mode: sourceEventId, isFalseClaim, or retracts.");

        string subject;
        string predicate;
        string value;
        long observedOriginTick;
        string msgOrigin;
        string observerId;
        long? until = input.Until;
        string? retractsOrigin = null;
        string? msgText = null;
        string? msgAnnouncementSite = null;
        string? msgOccurrence = null;

        if (input.SourceEventId != null)
        {
            ModuleCatalog.CheckId(input.SourceEventId, "sourceEventId");
            if (!social.TryGetShareableReport(input.SenderId, input.SourceEventId, input.Tick, out var rep))
                throw new ArgumentException($"Source report '{input.SourceEventId}' is unavailable, private, withdrawn, expired, or deceptive.");
            if (input.Subject != null) ModuleCatalog.CheckId(input.Subject, "subject");
            if (input.Predicate != null) ModuleCatalog.CheckId(input.Predicate, "predicate");
            if (input.Value != null) ModuleCatalog.CheckId(input.Value, "value");
            if ((input.Subject != null && input.Subject != rep.Subject) ||
                (input.Predicate != null && input.Predicate != rep.Predicate) ||
                (input.Value != null && input.Value != rep.Value))
                throw new ArgumentException("Shared report subject, predicate, and value must match the source report (or flag isFalseClaim).");
            subject = rep.Subject;
            predicate = rep.Predicate;
            value = rep.Value;
            observedOriginTick = rep.Observed;
            msgOrigin = rep.Origin;
            observerId = rep.Observer;
            msgText = rep.Text;
            msgAnnouncementSite = rep.AnnouncementSite;
            msgOccurrence = rep.Occurrence;
            if (rep.Until != long.MaxValue)
                until = until == null ? rep.Until : Math.Min(until.Value, rep.Until);
        }
        else if (input.IsFalseClaim)
        {
            if (social.PersonalityOf(input.SenderId).Honesty >= 70)
                throw new ArgumentException($"Sender '{input.SenderId}' honesty personality prevents fabricated false claims.");
            if (input.Subject == null || input.Predicate == null || input.Value == null)
                throw new ArgumentException("Fabricated false claim requires subject, predicate, and value.");
            ModuleCatalog.CheckId(input.Subject, "subject");
            ModuleCatalog.CheckId(input.Predicate, "predicate");
            ModuleCatalog.CheckId(input.Value, "value");
            subject = input.Subject;
            predicate = input.Predicate;
            value = input.Value;
            observedOriginTick = input.Tick;
            msgOrigin = DeterministicId("netmsg/" + input.EventId);
            observerId = input.SenderId;
        }
        else
        {
            ModuleCatalog.CheckId(input.Retracts, "retracts");
            if (input.Subject != null || input.Predicate != null || input.Value != null || input.Until != null)
                throw new ArgumentException("Omit subject, predicate, value, and until when retracting a prior message.");
            var priorMsg = messages.Values.FirstOrDefault(m =>
                (m.MessageId == input.Retracts || m.MsgOrigin == input.Retracts) &&
                m.SenderId == input.SenderId && m.RecipientId == input.RecipientId &&
                m.RetractsOrigin == null)
                ?? throw new ArgumentException($"No matching prior message '{input.Retracts}' from sender to recipient to retract.");
            subject = priorMsg.Subject;
            predicate = priorMsg.Predicate;
            value = priorMsg.Value;
            observedOriginTick = input.Tick;
            msgOrigin = DeterministicId("netretract/" + input.EventId);
            observerId = input.SenderId;
            retractsOrigin = priorMsg.MsgOrigin;
            until = null;
        }

        CheckChronicleRef(input.ChronicleEntryId, input.Tick, chronicle);
        RecordChronicleRef(input.ChronicleEntryId, input.Tick);

        actorHistory.Add(input.SenderId);
        actorHistory.Add(input.RecipientId);

        var msg = new MessageState(input.EventId, messageSeq++, channel, input.SenderId, input.RecipientId,
            input.FromSiteId, input.ToSiteId, input.RouteId, input.CaravanId, subject, predicate, value,
            observedOriginTick, input.Tick, scheduledArrival, input.IsFalseClaim, msgOrigin, observerId,
            input.Confidence, until, retractsOrigin, input.ChronicleEntryId, msgText, msgAnnouncementSite, msgOccurrence);
        messages.Add(input.EventId, msg);

        var entry = new NetworkJournalEntry(SendMessage: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return true;
    }

    public DeliverMessagesResult DeliverDelayedMessages(
        DeliverMessagesRequest input,
        ActorIdentities ids,
        Func<string, int?> depSeq,
        Social? social,
        long socialTick,
        long lifecycleTick,
        long commerceTick,
        int socialCount,
        int lifecycleCount,
        bool restore = false,
        Action<SocialEvent>? consumeCourier = null,
        Action? recordCourier = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (eventsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.DeliverMessages != input)
                throw new InvalidOperationException("Network event ID already identifies a different delivery batch.");
            return deliveryResults[input.EventId] with { Applied = false };
        }
        if (social == null) throw new InvalidOperationException("Enable social to deliver delayed messages.");
        ValidateClock(input.Tick, socialTick, lifecycleTick, commerceTick, restore);
        if (input.MaxDeliveries is < 1 or > 1024)
            throw new ArgumentException("Supply maxDeliveries between 1 and 1024.");
        if (input.ToSiteId != null)
        {
            ModuleCatalog.CheckId(input.ToSiteId, "toSiteId");
            if (!settlements.ContainsKey(input.ToSiteId)) throw new ArgumentException("Unknown destination settlement.");
        }
        if (input.RecipientId != null) ModuleCatalog.CheckId(input.RecipientId, "recipientId");
        if (input.CaravanId != null)
        {
            ModuleCatalog.CheckId(input.CaravanId, "caravanId");
            if (!caravans.ContainsKey(input.CaravanId)) throw new ArgumentException("Unknown caravanId.");
        }
        if (input.MessageId != null) ModuleCatalog.CheckId(input.MessageId, "messageId");

        var ready = messages.Values
            .Where(m => m.Status == "inFlight" &&
                (input.ToSiteId == null || m.ToSiteId == input.ToSiteId) &&
                (input.RecipientId == null || m.RecipientId == input.RecipientId) &&
                (input.CaravanId == null || m.CaravanId == input.CaravanId) &&
                (input.MessageId == null || m.MessageId == input.MessageId) &&
                (m.CaravanId != null
                    ? caravans[m.CaravanId].Status == "arrived" && input.Tick >= caravans[m.CaravanId].CompletedTick
                    : input.Tick >= m.ScheduledArrivalTick))
            .OrderBy(m => m.ScheduledArrivalTick)
            .ThenBy(m => m.DispatchSeq)
            .Take(input.MaxDeliveries)
            .ToArray();

        // Nothing has changed so far. Halfway through it would be too late to refuse (#593).
        string Receipt(MessageState m) => DeterministicId($"{input.EventId}/courier/{m.MessageId}");
        bool Reachable(MessageState m) => depSeq(m.RecipientId) != null && !inTransit.ContainsKey(m.RecipientId);
        bool Expired(MessageState m) => m.Until is long until && until <= input.Tick;
        if (!restore && ready.FirstOrDefault(m => Reachable(m) && !Expired(m) && social.HasEventOrAnnouncement(Receipt(m), input.Tick)) is { } taken)
            throw new ArgumentException($"Another event already has the ID '{Receipt(taken)}' that this delivery needs. Use another eventId.");

        // Mark any in-flight messages bound to already-aborted caravans as failed.
        foreach (var m in messages.Values.OrderBy(x => x.ScheduledArrivalTick).ThenBy(x => x.DispatchSeq))
        {
            if (m.Status == "inFlight" && m.CaravanId != null && caravans[m.CaravanId].Status == "aborted")
            {
                m.Status = "failed";
                m.SettledTick = caravans[m.CaravanId].CompletedTick ?? input.Tick;
            }
        }

        List<string> deliveredIds = [];
        List<string> socialIds = [];
        int undeliverable = 0;

        foreach (var msg in ready)
        {
            if (!Reachable(msg))
            {
                msg.Status = "undeliverable";
                msg.SettledTick = input.Tick;
                undeliverable++;
                continue;
            }
            if (Expired(msg))
            {
                msg.Status = "expired";
                msg.SettledTick = input.Tick;
                continue;
            }
            string socialEvId = Receipt(msg);
            var courierEv = new SocialEvent(
                socialEvId,
                input.Tick,
                msg.SenderId,
                "courier",
                Other: msg.RecipientId,
                Subject: msg.Subject,
                Predicate: msg.Predicate,
                Value: msg.Value,
                Reference: msg.RetractsOrigin != null ? null : msg.MsgOrigin,
                Until: msg.Until,
                Private: false,
                Confidence: msg.Confidence)
            {
                OriginTick = msg.ObservedOriginTick,
                Channel = msg.Channel,
                Retracts = msg.RetractsOrigin,
                Observer = msg.ObserverId,
                FalseClaim = msg.IsFalseClaim ? true : null,
                Text = msg.RetractsOrigin != null ? null : msg.Text,
                Occurrence = msg.RetractsOrigin != null ? null : msg.Occurrence,
                AnnouncementSite = msg.RetractsOrigin != null ? null : msg.AnnouncementSite
            };

            bool injected = social.Apply(courierEv, ids, null, restoring: restore, courier: true);
            if (injected)
            {
                if (restore) consumeCourier?.Invoke(courierEv);
                else recordCourier?.Invoke();
                msg.Status = "delivered";
                msg.DeliveredTick = input.Tick;
                msg.SettledTick = input.Tick;
                msg.DeliverySocialEventId = socialEvId;
                deliveredIds.Add(msg.MessageId);
                socialIds.Add(socialEvId);
            }
            else
            {
                msg.Status = msg.RetractsOrigin == null && social.Withdrawn(msg.RecipientId, msg.MsgOrigin)
                    ? "retracted"
                    : "superseded";
                msg.DeliveredTick = input.Tick;
                msg.SettledTick = input.Tick;
            }
        }

        var res = new DeliverMessagesResult(true, input.Tick, deliveredIds.Count, undeliverable,
            deliveredIds.ToArray(), socialIds.ToArray());
        deliveryResults[input.EventId] = res;
        var entry = new NetworkJournalEntry(DeliverMessages: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        journal.Add(entry);
        eventsById.Add(input.EventId, entry);
        Tick = input.Tick;
        return res;
    }

    private NetworkSummaryView BuildSummary()
    {
        var sViews = settlements.Values.OrderBy(s => s.SiteId, StringComparer.Ordinal).ToArray();
        var rViews = routes.Values.OrderBy(r => r.RouteId, StringComparer.Ordinal).ToArray();
        var relViews = relations.Values.OrderBy(r => r.FromSiteId, StringComparer.Ordinal)
            .ThenBy(r => r.ToSiteId, StringComparer.Ordinal).ToArray();
        var manifests = caravans.Values.OrderBy(c => c.CaravanId, StringComparer.Ordinal)
            .Select(c => c.ToManifestDigest()).ToArray();
        var msgViews = messages.Values.OrderBy(m => m.DispatchSeq).Select(m => m.ToView()).ToArray();

        var sb = new StringBuilder();
        sb.Append(Tick.ToString(CultureInfo.InvariantCulture));
        foreach (var s in sViews) sb.Append("|S:").Append(s.SiteId).Append(':').Append(s.Kind).Append(':').Append(s.Capacity.ToString(CultureInfo.InvariantCulture));
        foreach (var r in rViews) sb.Append("|R:").Append(r.RouteId).Append(':').Append(r.Status).Append(':').Append(r.LatencyTicks.ToString(CultureInfo.InvariantCulture)).Append(':').Append(r.TravelTicks.ToString(CultureInfo.InvariantCulture));
        foreach (var rel in relViews) sb.Append("|L:").Append(rel.FromSiteId).Append("->").Append(rel.ToSiteId).Append(':').Append(rel.Kind).Append(':').Append(rel.TariffBpsOverride?.ToString(CultureInfo.InvariantCulture) ?? "");
        foreach (var m in manifests) sb.Append("|C:").Append(m.CaravanId).Append(':').Append(m.Digest);
        foreach (var mv in msgViews) sb.Append("|M:").Append(mv.MessageId).Append(':').Append(mv.Status).Append(':').Append(mv.DeliveredTick?.ToString(CultureInfo.InvariantCulture) ?? "").Append(':').Append(mv.DeliverySocialEventId ?? "");
        string netDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));

        return new(Tick, sViews, rViews, relViews, manifests, msgViews, netDigest);
    }

    public NetworkStatusView View(NetworkQuery? query = null)
    {
        if (query?.SiteId != null) ModuleCatalog.CheckId(query.SiteId, "siteId");
        if (query?.RouteId != null) ModuleCatalog.CheckId(query.RouteId, "routeId");
        if (query?.CaravanId != null) ModuleCatalog.CheckId(query.CaravanId, "caravanId");
        if (query?.MessageId != null) ModuleCatalog.CheckId(query.MessageId, "messageId");
        if (query?.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");

        bool includeCompleted = query?.IncludeCompleted ?? true;
        var summary = BuildSummary();

        var sFiltered = summary.Settlements
            .Where(s => query?.SiteId == null || s.SiteId == query.SiteId).ToArray();
        var rFiltered = summary.Routes
            .Where(r => (query?.RouteId == null || r.RouteId == query.RouteId) &&
                        (query?.SiteId == null || r.FromSiteId == query.SiteId || r.ToSiteId == query.SiteId))
            .ToArray();
        var relFiltered = summary.Relations
            .Where(r => query?.SiteId == null || r.FromSiteId == query.SiteId || r.ToSiteId == query.SiteId)
            .ToArray();
        var carFiltered = caravans.Values
            .Where(c => (includeCompleted || c.Status == "inTransit") &&
                        (query?.CaravanId == null || c.CaravanId == query.CaravanId) &&
                        (query?.RouteId == null || c.RouteId == query.RouteId) &&
                        (query?.SiteId == null || c.FromSiteId == query.SiteId || c.ToSiteId == query.SiteId) &&
                        (query?.ActorId == null || c.SponsorId == query.ActorId || c.AllParticipants.Contains(query.ActorId, StringComparer.Ordinal)))
            .OrderBy(c => c.CaravanId, StringComparer.Ordinal)
            .Select(c => c.ToView())
            .ToArray();
        var msgFiltered = summary.Messages
            .Where(m => (includeCompleted || m.Status == "inFlight") &&
                        (query?.MessageId == null || m.MessageId == query.MessageId) &&
                        (query?.CaravanId == null || m.CaravanId == query.CaravanId) &&
                        (query?.RouteId == null || m.RouteId == query.RouteId) &&
                        (query?.SiteId == null || m.FromSiteId == query.SiteId || m.ToSiteId == query.SiteId) &&
                        (query?.ActorId == null || m.SenderId == query.ActorId || m.RecipientId == query.ActorId))
            .ToArray();
        var manifests = carFiltered.Select(c => new CaravanManifestDigest(c.CaravanId, c.Status, c.RouteId,
            c.FromSiteId, c.ToSiteId, c.Cargo.Length, c.Cargo.Sum(x => x.InitialUnits),
            c.Cargo.Sum(x => x.RemainingUnits), c.InitialCoinEscrow, c.RemainingCoinEscrow,
            c.LostCoin, c.TariffPaid, c.PayoutCoin, c.ManifestDigest)).ToArray();

        return new(Tick, sFiltered, rFiltered, relFiltered, carFiltered, msgFiltered, manifests, summary.NetworkDigest);
    }

    public SettlementSignalsView Signals(SettlementSignalQuery? query, LifecycleBook? lifecycle, MarketsBook? markets)
    {
        if (query?.SiteId != null) ModuleCatalog.CheckId(query.SiteId, "siteId");
        if (query?.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        long asOf = query?.AsOfTick ?? Math.Max(Tick, Math.Max(markets?.Tick ?? 0, lifecycle?.LastTick ?? 0));

        markets?.CheckHistory(asOf);

        ICollection<SettlementRelationView> asOfRelations;
        if (asOf >= Tick)
        {
            asOfRelations = relations.Values;
        }
        else
        {
            var relReplay = new Dictionary<(string From, string To), SettlementRelationView>();
            foreach (var entry in journal)
            {
                if (entry.SetRelation is not { } sr) continue;
                if (sr.Tick > asOf) break;
                var rel = new SettlementRelationView(sr.FromSiteId, sr.ToSiteId, sr.Kind, sr.ActorId, sr.Tick,
                    sr.TariffBpsOverride, sr.Reason, sr.ChronicleEntryId);
                relReplay[(sr.FromSiteId, sr.ToSiteId)] = rel;
                if (sr.Bilateral)
                    relReplay[(sr.ToSiteId, sr.FromSiteId)] = rel with { FromSiteId = sr.ToSiteId, ToSiteId = sr.FromSiteId };
            }
            asOfRelations = relReplay.Values;
        }

        var list = settlements.Values
            .Where(s => s.DefinedTick <= asOf && (query?.SiteId == null || s.SiteId == query.SiteId))
            .OrderBy(s => s.SiteId, StringComparer.Ordinal)
            .Select(s =>
            {
                int activePop = lifecycle?.ActiveAtSiteCount(s.SiteId, asOf) ?? 0;
                var (stress, surplus) = markets?.SiteScores(s.SiteId, asOf) ?? (0, 0);
                int outbound = caravans.Values.Count(c => c.FromSiteId == s.SiteId && c.DispatchTick <= asOf && (c.CompletedTick == null || c.CompletedTick > asOf));
                int inbound = caravans.Values.Count(c => c.ToSiteId == s.SiteId && c.DispatchTick <= asOf && (c.CompletedTick == null || c.CompletedTick > asOf));
                int arrived = caravans.Values.Count(c => c.Status == "arrived" && c.ToSiteId == s.SiteId && c.CompletedTick <= asOf);
                int aborted = caravans.Values.Count(c => c.Status == "aborted" && c.FromSiteId == s.SiteId && c.CompletedTick <= asOf);
                int pendingMsgs = messages.Values.Count(m => m.ToSiteId == s.SiteId && m.SendTick <= asOf &&
                    (m.SettledTick == null || m.SettledTick > asOf) &&
                    (m.CaravanId == null || caravans[m.CaravanId].Status != "aborted" || caravans[m.CaravanId].CompletedTick == null || caravans[m.CaravanId].CompletedTick > asOf));
                int treaties = asOfRelations.Count(r => r.Kind == "treaty" && (r.FromSiteId == s.SiteId || r.ToSiteId == s.SiteId));
                int embargoes = asOfRelations.Count(r => r.Kind == "embargo" && (r.FromSiteId == s.SiteId || r.ToSiteId == s.SiteId));
                return new SettlementSignalView(s.SiteId, s.Kind,
                    s.Capacity, activePop, stress, outbound, inbound, arrived, aborted, pendingMsgs, treaties, embargoes,
                    s.Region, s.AuthorityGroup, s.TariffAccount, query?.IncludeSurplus == true ? surplus : null);
            })
            .ToArray();

        var sb = new StringBuilder();
        sb.Append(Tick.ToString(CultureInfo.InvariantCulture)).Append(':').Append(asOf.ToString(CultureInfo.InvariantCulture));
        foreach (var v in list)
        {
            sb.Append('|').Append(v.SiteId).Append(':').Append(v.ActivePopulation).Append(':').Append(v.MarketStressScore)
              .Append(':').Append(v.OutboundCaravans).Append(':').Append(v.InboundCaravans)
              .Append(':').Append(v.ArrivedCaravans).Append(':').Append(v.AbortedCaravans)
              .Append(':').Append(v.PendingInboundMessages).Append(':').Append(v.ActiveTreaties).Append(':').Append(v.ActiveEmbargoes);
            if (v.MarketSurplusScore is int surplus) sb.Append(":surplus=").Append(surplus);
        }
        string sigDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        return new(Tick, asOf, list, sigDigest);
    }

    public NetworkImage Capture() => new(
        journal.ToArray(),
        BuildSummary(),
        retiredAfterCount.Count == 0 ? null : new(retiredAfterCount, StringComparer.Ordinal));

    private static bool SameLifecycleEvent(LifecycleEvent a, LifecycleEvent b) =>
        a == b;

    internal static bool LeavesOutCaravans(NetworkImage? image) =>
        image is { Events: { } events, Summary.CaravanManifests: { Length: 0 } } && events.Any(e => e?.DispatchCaravan != null);

    // A br2 save may leave the caravan list out. The network digest covers every caravan on it.
    private static bool SameSummary(NetworkSummaryView rebuilt, NetworkSummaryView saved) =>
        rebuilt.Tick == saved.Tick &&
        rebuilt.NetworkDigest == saved.NetworkDigest &&
        rebuilt.Settlements.SequenceEqual(saved.Settlements) &&
        rebuilt.Routes.SequenceEqual(saved.Routes) &&
        rebuilt.Relations.SequenceEqual(saved.Relations) &&
        (saved.CaravanManifests.Length == 0 || rebuilt.CaravanManifests.SequenceEqual(saved.CaravanManifests)) &&
        rebuilt.Messages.SequenceEqual(saved.Messages);

    public static NetworkBook Restore(
        NetworkImage image,
        ActorIdentities ids,
        Social? social,
        LifecycleBook? lifecycle,
        AccountLedger? economy,
        Commerce? commerce,
        ChronicleBook? chronicle,
        IReadOnlyDictionary<string, long> retiredWithoutExit)
    {
        if (image?.Events == null || image.Summary == null)
            throw new InvalidDataException("Missing settlement network checkpoint state.");

        var book = new NetworkBook();
        if (image.RetiredCounts != null)
        {
            foreach (var (actorId, cut) in image.RetiredCounts)
            {
                if (!ids.Known(actorId) || !retiredWithoutExit.ContainsKey(actorId) ||
                    cut < 0 || cut > image.Events.Length)
                    throw new InvalidDataException("Invalid retired actor cutoff in settlement network checkpoint.");
                book.retiredAfterCount[actorId] = cut;
            }
        }

        var socEvents = social?.EventsSnapshot() ?? [];
        var lcEvents = lifecycle?.EventsSnapshot() ?? [];
        int socCursor = 0;
        int lcCursor = 0;
        var replaySoc = social?.Replay();
        var socExited = new HashSet<string>(StringComparer.Ordinal);
        var lcActive = new Dictionary<string, bool>(StringComparer.Ordinal);
        var lcNeedsCare = new Dictionary<string, bool>(StringComparer.Ordinal);
        var lcGuardian = new Dictionary<string, string?>(StringComparer.Ordinal);
        var depCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var expectedTrades = new List<Trade>();
        int expectedPayments = 0;
        int expectedCouriers = 0;
        int expectedCaravanLcEvents = 0;
        long? lastEmittedLcTick = null;

        void ApplyLifecycleReplay(LifecycleEvent ev)
        {
            switch (ev.Kind)
            {
                case "seed" or "birth":
                    lcNeedsCare[ev.ActorId] = ev.NeedsCare ?? (ev.Kind == "birth");
                    lcActive[ev.ActorId] = true;
                    lcGuardian[ev.ActorId] = ev.GuardianId;
                    break;
                case "arrive":
                {
                    if (lcActive.ContainsKey(ev.ActorId))
                    {
                        bool nextCare = ev.NeedsCare ?? lcNeedsCare.GetValueOrDefault(ev.ActorId);
                        lcNeedsCare[ev.ActorId] = nextCare;
                        lcActive[ev.ActorId] = true;
                        if (!nextCare) lcGuardian[ev.ActorId] = null;
                        else if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                    }
                    else
                    {
                        lcNeedsCare[ev.ActorId] = ev.NeedsCare ?? false;
                        lcActive[ev.ActorId] = true;
                        lcGuardian[ev.ActorId] = ev.GuardianId;
                    }
                    break;
                }
                case "stage":
                {
                    bool nextCare = ev.NeedsCare ?? lcNeedsCare.GetValueOrDefault(ev.ActorId);
                    lcNeedsCare[ev.ActorId] = nextCare;
                    if (!nextCare) lcGuardian[ev.ActorId] = null;
                    else if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                    break;
                }
                case "assignGuardian":
                    lcNeedsCare[ev.ActorId] = true;
                    if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                    break;
                case "handoffCare":
                    if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                    break;
                case "migrate":
                    lcActive[ev.ActorId] = false;
                    lcGuardian[ev.ActorId] = null;
                    depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    break;
                case "death":
                    lcActive[ev.ActorId] = false;
                    lcNeedsCare[ev.ActorId] = false;
                    lcGuardian[ev.ActorId] = null;
                    foreach (var depId in lcGuardian.Keys.Where(k => lcGuardian[k] == ev.ActorId).ToArray())
                        lcGuardian[depId] = null;
                    depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    break;
            }
        }

        try
        {
            for (int rowIndex = 0; rowIndex < image.Events.Length; rowIndex++)
            {
                var row = image.Events[rowIndex];
                if (row == null) throw new InvalidDataException("Null settlement network journal entry.");
                int populated =
                    (row.DefineSettlement != null ? 1 : 0) +
                    (row.DefineRoute != null ? 1 : 0) +
                    (row.SetRelation != null ? 1 : 0) +
                    (row.DispatchCaravan != null ? 1 : 0) +
                    (row.CaravanEvent != null ? 1 : 0) +
                    (row.ArriveCaravan != null ? 1 : 0) +
                    (row.SendMessage != null ? 1 : 0) +
                    (row.DeliverMessages != null ? 1 : 0);
                if (populated != 1)
                    throw new InvalidDataException("Network journal entry must carry exactly one operation.");

                int sc = row.SocialCount;
                int lc = row.LifecycleCount;
                if (sc < socCursor || sc > socEvents.Length || lc < lcCursor || lc > lcEvents.Length)
                    throw new InvalidDataException("Network checkpoint module counters are out of order.");

                long entryTick =
                    row.DefineSettlement?.Tick ??
                    row.DefineRoute?.Tick ??
                    row.SetRelation?.Tick ??
                    row.DispatchCaravan?.Tick ??
                    row.CaravanEvent?.Tick ??
                    row.ArriveCaravan?.Tick ??
                    row.SendMessage?.Tick ??
                    row.DeliverMessages!.Tick;

                while (socCursor < sc)
                {
                    var ev = socEvents[socCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Network social counter ahead of entry tick.");
                    if (!replaySoc!.Apply(ev, ids, null, restoring: true))
                        throw new InvalidDataException("Inconsistent social history during network restore.");
                    if (ev.Kind == "courier")
                        throw new InvalidDataException("Orphaned courier social event before network delivery entry.");
                    if (ev.Kind == "exit")
                    {
                        if (book.IsInTransit(ev.ActorId) || book.UsesAccount(ev.ActorId) || book.HasInTransitCargoOwner(ev.ActorId))
                            throw new InvalidDataException("Conflicting social exit for in-transit or committed network actor in checkpoint.");
                        socExited.Add(ev.ActorId);
                        depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    }
                }
                if (socCursor < socEvents.Length && socEvents[socCursor].Tick < entryTick)
                    throw new InvalidDataException("Network social counter trails prior social history.");

                while (lcCursor < lc)
                {
                    var ev = lcEvents[lcCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Network lifecycle counter ahead of entry tick.");
                    if (ev.Reason != null && (ev.Reason.StartsWith("caravan:", StringComparison.Ordinal) ||
                        ev.Reason.StartsWith("caravanAbort:", StringComparison.Ordinal)))
                        throw new InvalidDataException("Orphaned caravan lifecycle event in checkpoint.");
                    if ((ev.Kind is "arrive" or "migrate" or "death" or "stage" or "assignGuardian" or "handoffCare" &&
                         book.IsInTransit(ev.ActorId)) ||
                        (ev.Kind is "migrate" or "death" &&
                         (book.UsesAccount(ev.ActorId) || book.HasInTransitCargoOwner(ev.ActorId))))
                        throw new InvalidDataException("Conflicting lifecycle event for in-transit or committed network actor in checkpoint.");
                    if (ev.GuardianId != null && book.IsInTransit(ev.GuardianId))
                        throw new InvalidDataException("Conflicting guardian assignment for in-transit actor in checkpoint.");
                    ApplyLifecycleReplay(ev);
                    lastEmittedLcTick = ev.Tick;
                }
                if (lcCursor < lcEvents.Length && lcEvents[lcCursor].Tick < entryTick)
                    throw new InvalidDataException("Network lifecycle counter trails prior lifecycle history.");

                int? DepSeq(string a)
                {
                    if (socExited.Contains(a) || (lcActive.TryGetValue(a, out bool act) && !act))
                        return null;
                    if (retiredWithoutExit.TryGetValue(a, out long rt))
                    {
                        bool hasCut = book.retiredAfterCount.TryGetValue(a, out int cut);
                        if (hasCut ? (rowIndex >= cut || entryTick > rt) : entryTick >= rt)
                            return null;
                    }
                    return depCount.GetValueOrDefault(a);
                }

                void ConsumeLifecycle(LifecycleEvent expectedEv)
                {
                    if (lcCursor >= lcEvents.Length || !SameLifecycleEvent(lcEvents[lcCursor], expectedEv))
                        throw new InvalidDataException($"Missing or mismatched caravan lifecycle event '{expectedEv.EventId}'.");
                    if (lastEmittedLcTick != null && expectedEv.Tick < lastEmittedLcTick.Value)
                        throw new InvalidDataException("Out-of-order caravan lifecycle event.");
                    lcCursor++;
                    ApplyLifecycleReplay(expectedEv);
                    lastEmittedLcTick = expectedEv.Tick;
                    expectedCaravanLcEvents++;
                }

                void ConsumeCourier(SocialEvent expectedCourier)
                {
                    if (socCursor >= socEvents.Length || socEvents[socCursor] with { TakenBack = null } != expectedCourier)
                        throw new InvalidDataException($"Missing or mismatched courier social event '{expectedCourier.EventId}'.");
                    socCursor++;
                    expectedCouriers++;
                }

                bool applied = row switch
                {
                    { DefineSettlement: { } ds } => book.DefineSettlement(ds, replaySoc, economy, 0, 0, 0, sc, lc, restore: true, ids.Known, DepSeq),
                    { DefineRoute: { } dr } => book.DefineRoute(dr, 0, 0, 0, sc, lc, restore: true),
                    { SetRelation: { } sr } => book.SetRelation(sr, ids.Known, DepSeq, replaySoc, chronicle, 0, 0, 0, sc, lc, restore: true),
                    { DispatchCaravan: { } dc } => book.DispatchCaravan(dc, ids, DepSeq, (_, _) => { },
                        (m, _) =>
                        {
                            if (!lcActive.TryGetValue(m, out bool act) || !act)
                                throw new InvalidDataException($"Migrant '{m}' lacked active lifecycle state at caravan dispatch.");
                            if (lcGuardian.Values.Contains(m))
                                throw new InvalidDataException($"Migrant '{m}' held active dependent guardianship at caravan dispatch.");
                        },
                        economy, commerce, lifecycle, chronicle, 0, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t), () => expectedPayments++, ConsumeLifecycle),
                    { CaravanEvent: { } ce } => book.ReportCaravanEvent(ce, ids, DepSeq, economy, commerce, lifecycle, chronicle,
                        0, 0, 0, sc, lc, restore: true, t => expectedTrades.Add(t), () => expectedPayments++, ConsumeLifecycle),
                    { ArriveCaravan: { } ac } => book.ArriveCaravan(ac, ids, DepSeq, economy, commerce, lifecycle, chronicle,
                        0, 0, 0, sc, lc, restore: true, t => expectedTrades.Add(t), () => expectedPayments++, ConsumeLifecycle),
                    { SendMessage: { } sm } => book.SendDelayedMessage(sm, ids.Known, DepSeq, replaySoc, chronicle, 0, 0, 0, sc, lc, restore: true),
                    { DeliverMessages: { } dm } => book.DeliverDelayedMessages(dm, ids, DepSeq, replaySoc, 0, 0, 0, sc, lc,
                        restore: true, ConsumeCourier).Applied,
                    _ => false
                };
                if (!applied)
                    throw new InvalidDataException("Duplicate network event in checkpoint.");

                if (socCursor < socEvents.Length && socEvents[socCursor].Tick < entryTick)
                    throw new InvalidDataException("Network social counter trails prior social history after delivery.");
                if (lcCursor < lcEvents.Length && lcEvents[lcCursor].Tick < entryTick)
                    throw new InvalidDataException("Network lifecycle counter trails prior lifecycle history after migration.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("Invalid settlement network history in checkpoint.", ex);
        }

        if ((economy?.CaravanPaymentCount ?? 0) != expectedPayments)
            throw new InvalidDataException("Unmatched caravan ledger payment in checkpoint.");

        var expectedEscrows = book.caravans.Values
            .Where(c => c.Status == "inTransit" && c.RemainingCoinEscrow > 0)
            .OrderBy(c => "caravan/" + c.CaravanId, StringComparer.Ordinal)
            .Select(c => ("caravan/" + c.CaravanId, c.CoinAccount!, c.RemainingCoinEscrow))
            .ToArray();
        var actualEscrows = economy?.CaravanEscrows.ToArray() ?? [];
        if (actualEscrows.Length != expectedEscrows.Length || !actualEscrows.SequenceEqual(expectedEscrows))
            throw new InvalidDataException("Caravan escrow balance mismatch in checkpoint.");

        var actualTrades = commerce?.NetworkTrades.ToArray() ?? [];
        if (actualTrades.Length != expectedTrades.Count)
            throw new InvalidDataException("Orphaned or missing caravan commerce trade in checkpoint.");
        for (int i = 0; i < expectedTrades.Count; i++)
        {
            if (actualTrades[i] != expectedTrades[i])
                throw new InvalidDataException("Caravan commerce trade mismatch in checkpoint.");
        }

        foreach (var car in book.caravans.Values)
        {
            foreach (var cargo in car.Cargo)
            {
                CaravanCargoLot? liveLot = null;
                bool hasLive = commerce != null && commerce.TryGetCaravanCargoLot(cargo.CargoKey, out liveLot);
                if (car.Status == "inTransit" && cargo.RemainingUnits > 0)
                {
                    if (!hasLive || liveLot == null || liveLot.CaravanId != car.CaravanId || liveLot.RemainingUnits != cargo.RemainingUnits ||
                        liveLot.Owner != cargo.OwnerId || liveLot.Good != cargo.Good)
                        throw new InvalidDataException("In-transit caravan cargo state disagrees with commerce.");
                }
                else if (hasLive)
                {
                    throw new InvalidDataException("Stranded caravan cargo lot in commerce after completion or loss.");
                }
            }
        }

        while (socCursor < socEvents.Length)
        {
            var ev = socEvents[socCursor++];
            if (ev.Kind == "courier")
                throw new InvalidDataException("Orphaned trailing courier social event in checkpoint.");
            if (ev.Kind == "exit")
            {
                if (book.IsInTransit(ev.ActorId) || book.UsesAccount(ev.ActorId) || book.HasInTransitCargoOwner(ev.ActorId))
                    throw new InvalidDataException("Conflicting trailing social exit for in-transit or committed network actor in checkpoint.");
                socExited.Add(ev.ActorId);
            }
        }
        while (lcCursor < lcEvents.Length)
        {
            var ev = lcEvents[lcCursor++];
            if (ev.Reason != null && (ev.Reason.StartsWith("caravan:", StringComparison.Ordinal) ||
                ev.Reason.StartsWith("caravanAbort:", StringComparison.Ordinal)))
                throw new InvalidDataException("Orphaned trailing caravan lifecycle event in checkpoint.");
            if ((ev.Kind is "arrive" or "migrate" or "death" or "stage" or "assignGuardian" or "handoffCare" &&
                 book.IsInTransit(ev.ActorId)) ||
                (ev.Kind is "migrate" or "death" &&
                 (book.UsesAccount(ev.ActorId) || book.HasInTransitCargoOwner(ev.ActorId))))
                throw new InvalidDataException("Conflicting trailing lifecycle event for in-transit or committed network actor in checkpoint.");
            if (ev.GuardianId != null && book.IsInTransit(ev.GuardianId))
                throw new InvalidDataException("Conflicting trailing guardian assignment for in-transit actor in checkpoint.");
            ApplyLifecycleReplay(ev);
        }
        if (socEvents.Count(e => e.Kind == "courier") != expectedCouriers)
            throw new InvalidDataException("Mismatched courier social event count in checkpoint.");
        if (lcEvents.Count(e => e.Reason != null && (e.Reason.StartsWith("caravan:", StringComparison.Ordinal) ||
            e.Reason.StartsWith("caravanAbort:", StringComparison.Ordinal))) != expectedCaravanLcEvents)
            throw new InvalidDataException("Mismatched caravan lifecycle event count in checkpoint.");

        bool IsBoundAccountDeparted(string account, CaravanState? onCaravan) =>
            socExited.Contains(account) || retiredWithoutExit.ContainsKey(account) ||
            (lcActive.TryGetValue(account, out bool acctAct) && !acctAct &&
             (onCaravan == null || !onCaravan.MigrantIds.Contains(account, StringComparer.Ordinal)));

        foreach (var s in book.settlements.Values)
        {
            if (s.TariffAccount != null && IsBoundAccountDeparted(s.TariffAccount, null))
                throw new InvalidDataException($"Settlement '{s.SiteId}' tariff account belongs to a departed or retired actor.");
        }

        foreach (var car in book.caravans.Values)
        {
            if (car.Status != "inTransit") continue;
            foreach (string a in car.AllParticipants)
            {
                if (socExited.Contains(a) || retiredWithoutExit.ContainsKey(a) ||
                    (lcActive.TryGetValue(a, out bool act) && !act && !car.MigrantIds.Contains(a, StringComparer.Ordinal)))
                    throw new InvalidDataException("In-transit caravan participant has departed or retired in checkpoint.");
            }
            if (car.CoinAccount != null && IsBoundAccountDeparted(car.CoinAccount, car))
                throw new InvalidDataException($"In-transit caravan '{car.CaravanId}' coin account belongs to a departed or retired actor.");
            foreach (var cargo in car.Cargo)
            {
                if (cargo.RemainingUnits > 0 && IsBoundAccountDeparted(cargo.OwnerId, car))
                    throw new InvalidDataException($"In-transit caravan '{car.CaravanId}' cargo owner '{cargo.OwnerId}' has departed or retired in checkpoint.");
            }
            if (lifecycle != null)
            {
                foreach (string m in car.MigrantIds)
                {
                    if (!lifecycle.IsInactive(m) || lifecycle.IsDeceased(m))
                        throw new InvalidDataException("In-transit caravan migrant has conflicting lifecycle state in checkpoint.");
                }
            }
        }

        if (economy != null)
        {
            foreach (var s in book.settlements.Values)
            {
                if (s.TariffAccount != null && economy.IsClosed(s.TariffAccount))
                    throw new InvalidDataException($"Settlement '{s.SiteId}' references closed tariff account '{s.TariffAccount}' in checkpoint.");
            }
            foreach (var car in book.caravans.Values)
            {
                if (car.Status == "inTransit" && car.CoinAccount != null && economy.IsClosed(car.CoinAccount))
                    throw new InvalidDataException($"In-transit caravan '{car.CaravanId}' references closed coin account '{car.CoinAccount}' in checkpoint.");
            }
        }

        foreach (var (cId, refTick) in book.chronicleRefs)
        {
            if (chronicle == null || !chronicle.TryGetEntry(cId, out var cEntry) || cEntry.Tick > refTick)
                throw new InvalidDataException($"Missing or postdated chronicle entry '{cId}' referenced by network history.");
        }

        var rebuilt = book.BuildSummary();
        if (!SameSummary(rebuilt, image.Summary))
            throw new InvalidDataException("Tampered or mismatched settlement network summary in checkpoint.");

        return book;
    }

    internal (bool Found, bool Open, int LatencyTicks) TryGetRouteInfo(string routeId) =>
        routes.TryGetValue(routeId, out var route)
            ? (true, route.Status == "open", route.LatencyTicks)
            : (false, false, 0);
}
