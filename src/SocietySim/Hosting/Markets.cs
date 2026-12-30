using System.Globalization;
using System.Numerics;

namespace SocietySim.Hosting;

public sealed record MarketConfigRequest(
    string EventId,
    long Tick,
    string Site,
    string Good,
    long BasePrice,
    long MinPrice,
    long MaxPrice,
    int StepBps = 500,
    int? ReferenceUnits = null,
    int? MeanReversionBpsPerTick = null);

public sealed record MarketSignalRequest(
    string EventId,
    long Tick,
    string Site,
    string Good,
    string Kind,
    int Units);

public sealed record TaxPolicyRequest(
    string EventId,
    long Tick,
    string Group,
    string ActorId,
    string Site,
    int RateBps,
    string? Good = null,
    bool Prohibited = false);

public sealed record MarketTradeRequest(
    string EventId,
    long Tick,
    string Buyer,
    string Seller,
    string Site,
    string Good,
    string LotId,
    int Units,
    long UnitPrice,
    bool Covert = false,
    string[]? Witnesses = null);

public sealed record CovertSeizureRequest(
    string EventId,
    long Tick,
    string Group,
    string ActorId,
    string CovertTradeId,
    string CaseId,
    string TargetActor,
    long FineAmount = 0);

public sealed record MarketQuery(
    string View = "public",
    string? ActorId = null,
    string? Site = null,
    string? Good = null,
    long? AsOfTick = null);

public sealed record MarketQuoteView(
    string Site,
    string Good,
    long CurrentPrice,
    long BasePrice,
    long MinPrice,
    long MaxPrice,
    int StepBps,
    long ClearedUnits,
    long LastTick,
    int? ReferenceUnits = null,
    int? MeanReversionBpsPerTick = null);

public sealed record TaxPolicyView(
    string EventId,
    long Tick,
    string Group,
    string Site,
    string? Good,
    int RateBps,
    bool Prohibited);

public sealed record CovertTradeView(
    string EventId,
    long Tick,
    string Buyer,
    string Seller,
    string Site,
    string Good,
    string LotId,
    int Units,
    long UnitPrice,
    long GrossAmount,
    long EvadedTax,
    string[] Witnesses,
    bool Confiscated,
    string? ConfiscationId);

public sealed record SeizureView(
    string EventId,
    long Tick,
    string Group,
    string ActorId,
    string CovertTradeId,
    string CaseId,
    string TargetActor,
    long FineAmount);

public sealed record MarketStatusView(
    string View,
    MarketQuoteView[] Quotes,
    TaxPolicyView[] TaxPolicies,
    string TaxCollectedTotal,
    CovertTradeView[]? CovertTrades = null,
    SeizureView[]? Seizures = null,
    long? AsOfTick = null);

internal sealed record MarketJournalEntry(
    MarketConfigRequest? Config = null,
    MarketSignalRequest? Signal = null,
    TaxPolicyRequest? Policy = null,
    MarketTradeRequest? Trade = null,
    CovertSeizureRequest? Seizure = null,
    int? SocialCount = null,
    int? CaseAppealCount = null,
    int? InstitutionCount = null);

/// <summary>A quote as it stood when its older price signals were dropped. Carry is the part of a coin it still owes.</summary>
internal sealed record MarketAnchor(string Site, string Good, long Price, long Carry, long LastTick, long Signals);

/// <summary>The first Kept events happened before the quotes below were taken, with the dropped signals between them.</summary>
internal sealed record MarketsFold(int Kept, MarketAnchor[] Quotes);

internal sealed record MarketsImage(MarketJournalEntry[] Events)
{
    public MarketsFold? Folded { get; init; }
}

internal sealed class MarketsBook
{
    private const long MaxTick = 1_000_000_000_000;
    private const long MaxPriceLimit = 1_000_000_000;

    private sealed class QuoteState(MarketConfigRequest config)
    {
        public string Site { get; } = config.Site;
        public string Good { get; } = config.Good;
        public long BasePrice { get; } = config.BasePrice;
        public long MinPrice { get; } = config.MinPrice;
        public long MaxPrice { get; } = config.MaxPrice;
        public int StepBps { get; } = config.StepBps;
        public long ClearedUnits { get; private set; }
        public long LastTick { get; private set; } = config.Tick;
        public long Dropped { get; set; }
        private long price = config.BasePrice;
        // Part of a coin left over from scaled signals, in 1 / (10,000 * ReferenceUnits) of a coin.
        private Int128 carry;

        // The price after LastTick is always worked out, never stored, so reading it cannot change anything.
        public long PriceAt(long tick)
        {
            if (config.MeanReversionBpsPerTick is not int rate || price == BasePrice || tick <= LastTick) return price;
            // Whole coins fall due on a schedule fixed at configuration, so activity in between never loses a fraction.
            Int128 Due(long at) => (Int128)BasePrice * rate * (at - config.Tick) / 10_000;
            Int128 moved = Due(tick) - Due(LastTick);
            if (moved >= Math.Abs(price - BasePrice)) return BasePrice;
            return price > BasePrice ? price - (long)moved : price + (long)moved;
        }

        // The exact price, whole coins plus the carried part, never leaves the limits.
        private void Set(long value, Int128 rest)
        {
            price = value;
            carry = value == MaxPrice && rest > 0 || value == MinPrice && rest < 0 ? 0 : rest;
        }

        private void AdvanceTo(long tick)
        {
            Set(PriceAt(tick), carry);
            LastTick = tick;
        }

        public void Signal(MarketSignalRequest signal)
        {
            AdvanceTo(signal.Tick);
            int sign = signal.Kind == "shortage" ? 1 : -1;
            Int128 next, rest = 0;
            if (config.ReferenceUnits is int reference)
            {
                Int128 coin = (Int128)10_000 * reference;
                Int128 due = carry + sign * (Int128)price * StepBps * signal.Units;
                next = price + due / coin;
                rest = due % coin;
            }
            else
            {
                next = price + sign * Math.Max(1L, price * StepBps / 10_000);
            }
            Set((long)Int128.Clamp(next, MinPrice, MaxPrice), rest);
        }

        public void Trade(MarketTradeRequest trade)
        {
            AdvanceTo(trade.Tick);
            Set(Math.Clamp((price + trade.UnitPrice) / 2, MinPrice, MaxPrice), carry);
            ClearedUnits = checked(ClearedUnits + trade.Units);
        }

        public QuoteState Copy() => (QuoteState)MemberwiseClone();

        public MarketAnchor Anchor() => new(Site, Good, price, (long)carry, LastTick, Dropped);

        public void Resume(MarketAnchor saved)
        {
            Int128 coin = (Int128)10_000 * (config.ReferenceUnits ?? 0);
            if (saved.Signals < 1 || saved.LastTick < LastTick || saved.Price < MinPrice || saved.Price > MaxPrice ||
                saved.Carry != 0 && Int128.Abs(saved.Carry) >= coin ||
                saved.Price == MaxPrice && saved.Carry > 0 || saved.Price == MinPrice && saved.Carry < 0)
                throw new InvalidDataException("Invalid saved market price.");
            Set(saved.Price, saved.Carry);
            LastTick = saved.LastTick;
            Dropped = saved.Signals;
        }

        public MarketQuoteView View(long tick) =>
            new(Site, Good, PriceAt(tick), BasePrice, MinPrice, MaxPrice, StepBps, ClearedUnits, LastTick,
                config.ReferenceUnits, config.MeanReversionBpsPerTick);
    }

    private sealed class CovertState(MarketTradeRequest trade, long gross, long evadedTax, string[] witnesses)
    {
        public string EventId { get; } = trade.EventId;
        public long Tick { get; } = trade.Tick;
        public string Buyer { get; } = trade.Buyer;
        public string Seller { get; } = trade.Seller;
        public string Site { get; } = trade.Site;
        public string Good { get; } = trade.Good;
        public string LotId { get; } = trade.LotId;
        public int Units { get; } = trade.Units;
        public long UnitPrice { get; } = trade.UnitPrice;
        public long GrossAmount { get; } = gross;
        public long EvadedTax { get; } = evadedTax;
        public string[] Witnesses { get; } = witnesses;
        public bool Confiscated { get; set; }
        public string? ConfiscationId { get; set; }

        public CovertTradeView View() =>
            new(EventId, Tick, Buyer, Seller, Site, Good, LotId, Units, UnitPrice, GrossAmount,
                EvadedTax, [.. Witnesses], Confiscated, ConfiscationId);
    }

    private readonly Queue<MarketJournalEntry> ordered = [];
    private readonly Dictionary<string, MarketJournalEntry> byEventId = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Site, string Good), QuoteState> quotes = [];
    private readonly Dictionary<(string Site, string Good), TaxPolicyRequest> activePolicies = [];
    private readonly Dictionary<string, CovertState> covertTrades = new(StringComparer.Ordinal);
    private readonly List<CovertState> covertOrder = [];
    private readonly List<SeizureView> seizures = [];
    private readonly HashSet<string> expectedTradeLotIds = new(StringComparer.Ordinal);
    private BigInteger taxCollectedTotal = BigInteger.Zero;

    // With a limit on price signals, everything up to the last dropped one moves out of `ordered`: other events to `settled`,
    // their effect on prices to `anchors`. This happens as events arrive, so saving and reopening change no answer.
    private readonly List<MarketJournalEntry> settled = [];
    private readonly Dictionary<(string Site, string Good), QuoteState> anchors = [];
    private readonly Queue<long> signalTicks = [];
    private long historyFrom;
    private int? retainSignals;

    internal int? RetainSignals
    {
        set
        {
            retainSignals = value;
            DropSignals();
        }
    }

    private void Record(string eventId, long tick, MarketJournalEntry entry)
    {
        byEventId.Add(eventId, entry);
        ordered.Enqueue(entry);
        if (entry.Signal != null) signalTicks.Enqueue(tick);
        Tick = tick;
        DropSignals();
    }

    // Only signals from before the current tick go, so repeating one is always refused as late and can't count twice.
    private void DropSignals()
    {
        while (signalTicks.Count > retainSignals && signalTicks.Peek() < Tick)
        {
            MarketJournalEntry entry;
            do
            {
                entry = ordered.Dequeue();
                if (entry.Config is { } config) anchors.Add((config.Site, config.Good), new(config));
                else if (entry.Trade is { Covert: false } trade && anchors.TryGetValue((trade.Site, trade.Good), out var traded)) traded.Trade(trade);
                if (entry.Signal == null) settled.Add(entry);
            }
            while (entry.Signal == null);
            var quote = anchors[(entry.Signal.Site, entry.Signal.Good)];
            quote.Signal(entry.Signal);
            quote.Dropped++;
            byEventId.Remove(entry.Signal.EventId);
            historyFrom = signalTicks.Dequeue();
        }
    }

    private void ResumeFrom(MarketAnchor[] saved)
    {
        MarketAnchor? last = null;
        foreach (var anchor in saved)
        {
            if (anchor == null || !quotes.TryGetValue((anchor.Site, anchor.Good), out var quote) ||
                last != null && InOrder(last, anchor) >= 0)
                throw new InvalidDataException("Invalid saved market prices.");
            quote.Resume(anchor);
            last = anchor;
            historyFrom = Math.Max(historyFrom, anchor.LastTick);
        }
        if (saved.Length == 0 || historyFrom < Tick)
            throw new InvalidDataException("Invalid saved market prices.");
        settled.AddRange(ordered);
        ordered.Clear();
        foreach (var (key, quote) in quotes) anchors.Add(key, quote.Copy());
        Tick = historyFrom;
    }

    private static int InOrder(MarketAnchor a, MarketAnchor b) =>
        string.CompareOrdinal(a.Site, b.Site) is var sites && sites != 0 ? sites : string.CompareOrdinal(a.Good, b.Good);

    // No world gets near this many signals, so counting on from a saved number can't overflow.
    private const long MaxDropped = 1L << 53;

    internal long DroppedCount => anchors.Values.Sum(q => q.Dropped);
    /// <summary>Signals a save has dropped, or -1 if the saved numbers can't be right.</summary>
    internal static long DroppedSignals(MarketsImage? image)
    {
        Int128 sum = 0;
        foreach (var quote in image?.Folded?.Quotes ?? []) sum += quote?.Signals ?? 0;
        return sum >= 0 && sum <= MaxDropped ? (long)sum : -1;
    }

    internal void CheckHistory(long asOfTick)
    {
        if (asOfTick < historyFrom)
            throw new ArgumentException(FormattableString.Invariant($"Market prices from before tick {historyFrom} are no longer kept."));
    }

    public long Tick { get; private set; }
    internal int ExpectedPaymentCount { get; private set; }
    internal IReadOnlySet<string> ExpectedTradeLotIds => expectedTradeLotIds;
    internal bool HasRecords => ordered.Count > 0;
    internal bool HasEvent(string eventId) => byEventId.ContainsKey(eventId);
    internal bool HasShortageSignal(string eventId) =>
        byEventId.TryGetValue(eventId, out var entry) && entry.Signal?.Kind == "shortage";
    // Stress averages how far prices stand above base, surplus how far below. They are separate so that a shortage of
    // one good cannot hide a glut of another.
    internal (int Stress, int Surplus) SiteScores(string siteId, long asOfTick)
    {
        IEnumerable<QuoteState> known = quotes.Values.Where(q => q.Site == siteId);
        if (asOfTick < Tick)
        {
            var replay = anchors.Values.Where(q => q.Site == siteId).ToDictionary(q => q.Good, q => q.Copy(), StringComparer.Ordinal);
            foreach (var entry in ordered)
            {
                long entryTick = entry.Config?.Tick ?? entry.Signal?.Tick ?? entry.Trade?.Tick ?? entry.Policy?.Tick ?? entry.Seizure?.Tick ?? 0;
                if (entryTick > asOfTick) break;
                if (entry.Config is { } cfg && cfg.Site == siteId)
                    replay[cfg.Good] = new(cfg);
                else if (entry.Signal is { } sig && sig.Site == siteId && replay.TryGetValue(sig.Good, out var signalled))
                    signalled.Signal(sig);
                else if (entry.Trade is { Covert: false } tr && tr.Site == siteId && replay.TryGetValue(tr.Good, out var traded))
                    traded.Trade(tr);
            }
            known = replay.Values;
        }

        long above = 0, below = 0;
        int count = 0;
        foreach (var q in known)
        {
            long pct = (q.PriceAt(asOfTick) - q.BasePrice) * 100L / q.BasePrice;
            if (pct > 0) above += Math.Min(100L, pct);
            else below -= pct;
            count++;
        }
        return count == 0 ? (0, 0) : ((int)(above / count), (int)(below / count));
    }

    private static string[] NormalizeWitnesses(string[]? raw)
    {
        if (raw == null) return [];
        if (raw.Length > 64)
            throw new ArgumentException("Supply at most 64 witnesses.");
        var copy = raw.ToArray();
        for (int i = 0; i < copy.Length; i++)
            ModuleCatalog.CheckId(copy[i], "witnesses");
        Array.Sort(copy, StringComparer.Ordinal);
        for (int i = 1; i < copy.Length; i++)
            if (copy[i] == copy[i - 1])
                throw new ArgumentException($"Duplicate witness ID '{copy[i]}'.");
        return copy;
    }

    private static bool SameTrade(MarketTradeRequest a, MarketTradeRequest b) =>
        a.EventId == b.EventId &&
        a.Tick == b.Tick &&
        a.Buyer == b.Buyer &&
        a.Seller == b.Seller &&
        a.Site == b.Site &&
        a.Good == b.Good &&
        a.LotId == b.LotId &&
        a.Units == b.Units &&
        a.UnitPrice == b.UnitPrice &&
        a.Covert == b.Covert &&
        (a.Witnesses ?? []).SequenceEqual(b.Witnesses ?? []);

    private bool CheckIdempotent(string eventId, MarketJournalEntry desired)
    {
        if (!byEventId.TryGetValue(eventId, out var prior)) return true;
        bool equal = desired.Trade != null && prior.Trade != null
            ? SameTrade(desired.Trade, prior.Trade)
            : prior.Config == desired.Config &&
              prior.Signal == desired.Signal &&
              prior.Policy == desired.Policy &&
              prior.Seizure == desired.Seizure;
        if (!equal)
            throw new InvalidOperationException($"Market event ID '{eventId}' already identifies a different action.");
        return false;
    }

    private TaxPolicyRequest? EffectivePolicy(
        string site,
        string good,
        long tick,
        Func<string, string, long, string?> resolveTreasury)
    {
        if (activePolicies.TryGetValue((site, good), out var specific) &&
            resolveTreasury(specific.Group, specific.Site, tick) != null)
            return specific;
        if (activePolicies.TryGetValue((site, ""), out var siteWide) &&
            resolveTreasury(siteWide.Group, siteWide.Site, tick) != null)
            return siteWide;
        return null;
    }

    public bool ConfigureMarket(MarketConfigRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.Site, "site");
        ModuleCatalog.CheckId(input.Good, "good");
        if (input.Tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative market tick within bounds.");
        if (input.MinPrice <= 0 || input.MinPrice > input.BasePrice || input.BasePrice > input.MaxPrice ||
            input.MaxPrice > MaxPriceLimit || input.StepBps is < 10 or > 5000)
            throw new ArgumentException("Invalid price bounds or stepBps (must satisfy 0 < minPrice <= basePrice <= maxPrice <= 1000000000 and stepBps in 10..5000).");
        if (input.ReferenceUnits <= 0 || input.MeanReversionBpsPerTick is < 0 or > 10_000)
            throw new ArgumentException("Supply referenceUnits of at least 1 and meanReversionBpsPerTick in 0..10000, or omit them.");
        if (input.MeanReversionBpsPerTick == 0) input = input with { MeanReversionBpsPerTick = null };

        var entry = new MarketJournalEntry(Config: input);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Market tick cannot move backward.");
        if (quotes.ContainsKey((input.Site, input.Good)))
            throw new InvalidOperationException("Market quote is already configured for this site and good.");

        quotes[(input.Site, input.Good)] = new(input);
        Record(input.EventId, input.Tick, entry);
        return true;
    }

    public bool RecordSignal(MarketSignalRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.Site, "site");
        ModuleCatalog.CheckId(input.Good, "good");
        if (input.Tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative market tick within bounds.");
        if (input.Kind is not ("shortage" or "surplus") || input.Units <= 0)
            throw new ArgumentException("Select signal kind 'shortage' or 'surplus' with positive units.");

        var entry = new MarketJournalEntry(Signal: input);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Market tick cannot move backward.");
        if (!quotes.TryGetValue((input.Site, input.Good), out var quote))
            throw new ArgumentException("Configure market before recording price signals.");

        quote.Signal(input);

        Record(input.EventId, input.Tick, entry);
        return true;
    }

    public bool SetTaxPolicy(
        TaxPolicyRequest input,
        Institution institution,
        Social social,
        Func<string, bool> isDeparted,
        bool restore = false,
        Func<string, string, long, string?>? resolveTreasury = null,
        int? institutionCount = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.Group, "group");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.Site, "site");
        if (input.Good != null) ModuleCatalog.CheckId(input.Good, "good");
        if (input.Tick is < 0 or > MaxTick || input.RateBps is < 0 or > 5000)
            throw new ArgumentException("Invalid tax policy tick or rateBps (0..5000).");

        if (!CheckIdempotent(input.EventId, new MarketJournalEntry(Policy: input))) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Market tick cannot move backward.");
        if (input.Tick < social.Tick)
            throw new ArgumentException("Market tick precedes social clock.");
        if (!restore && isDeparted(input.ActorId))
            throw new ArgumentException("Mandate holder has departed, migrated, or died.");
        resolveTreasury ??= (g, s, t) => institution.ActiveAt(g, s, t, out string acc) ? acc : null;
        if (resolveTreasury(input.Group, input.Site, input.Tick) == null)
            throw new ArgumentException("Group has no active chartered treasury at this site.");
        if (!social.Member(input.Group, input.ActorId) || social.Leader(input.Group, input.Tick) != input.ActorId)
            throw new ArgumentException("Actor lacks current leadership mandate for this group at this tick.");

        var entry = new MarketJournalEntry(
            Policy: input,
            SocialCount: social.Count,
            InstitutionCount: institutionCount ?? institution.Count);
        activePolicies[(input.Site, input.Good ?? "")] = input;
        Record(input.EventId, input.Tick, entry);
        return true;
    }

    public bool ExecuteTrade(
        MarketTradeRequest input,
        AccountLedger bank,
        Commerce commerce,
        Institution institution,
        Social social,
        Func<string, bool>? isKnownActor,
        Func<string, bool>? isKnownWitness,
        Func<string, bool> isDeparted,
        bool restore = false,
        Func<string, string, long, string?>? resolveTreasury = null,
        int? institutionCount = null,
        Func<string, string, string?, string?, bool>? blockedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.Buyer, "buyer");
        ModuleCatalog.CheckId(input.Seller, "seller");
        ModuleCatalog.CheckId(input.Site, "site");
        ModuleCatalog.CheckId(input.Good, "good");
        ModuleCatalog.CheckId(input.LotId, "lotId");
        if (input.Tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative market tick within bounds.");
        if (input.Buyer == input.Seller)
            throw new ArgumentException("Buyer and seller must be distinct.");
        if (input.Units <= 0 || input.UnitPrice is < 1 or > MaxPriceLimit)
            throw new ArgumentException("Supply positive units and unitPrice in 1..1000000000.");

        var normalizedWitnesses = NormalizeWitnesses(input.Witnesses);
        var normalized = input with { Witnesses = normalizedWitnesses };
        if (!CheckIdempotent(normalized.EventId, new MarketJournalEntry(Trade: normalized))) return false;

        if (normalized.Tick < Tick)
            throw new ArgumentException("Market tick cannot move backward.");

        string lotLegId = FormattableString.Invariant($"market/{normalized.EventId}/lot");
        string payLegId = FormattableString.Invariant($"market/{normalized.EventId}/pay");
        string taxLegId = FormattableString.Invariant($"market/{normalized.EventId}/tax");
        if (lotLegId.Length > 256 || payLegId.Length > 256 || taxLegId.Length > 256)
            throw new ArgumentException("Derived market leg ID exceeds 256 characters.");

        BigInteger grossBig = (BigInteger)normalized.Units * normalized.UnitPrice;
        if (grossBig > long.MaxValue)
            throw new OverflowException("Gross trade amount overflows 64-bit integer.");
        long gross = (long)grossBig;

        resolveTreasury ??= (g, s, t) => institution.ActiveAt(g, s, t, out string acc) ? acc : null;
        var policy = EffectivePolicy(normalized.Site, normalized.Good, normalized.Tick, resolveTreasury);
        if (!normalized.Covert && policy?.Prohibited == true)
            throw new InvalidOperationException("Public trade of this good at this site is prohibited by civic policy.");

        long computedTax = policy == null ? 0L : (long)(grossBig * policy.RateBps / 10_000);
        long tax = normalized.Covert ? 0L : computedTax;
        long evadedTax = normalized.Covert ? computedTax : 0L;
        long sellerNet = gross - tax;

        var buyerBal = bank.Balance(normalized.Buyer);
        var sellerBal = bank.Balance(normalized.Seller);
        if (!restore && (bank.Protected(normalized.Buyer) || bank.Protected(normalized.Seller)))
            throw new ArgumentException("Market trade accounts must not be protected treasuries.");
        if (buyerBal.Currency != sellerBal.Currency)
            throw new ArgumentException("Market trade accounts must share one currency.");

        string? treasury = null;
        if (tax > 0)
        {
            string? tAcc = resolveTreasury(policy!.Group, normalized.Site, normalized.Tick);
            if (tAcc == null)
                throw new InvalidOperationException("Taxing group treasury is inactive or closed.");
            var treasuryBal = bank.Balance(tAcc);
            if (!bank.Protected(tAcc) || (!restore && bank.IsClosed(tAcc)) || treasuryBal.Currency != buyerBal.Currency)
                throw new InvalidOperationException("Tax treasury account is closed or currency-mismatched.");
            if (!restore && long.MaxValue - treasuryBal.Amount < tax)
                throw new OverflowException("Treasury balance overflow.");
            treasury = tAcc;
        }

        if (!restore)
        {
            if (normalized.Tick < commerce.Tick)
                throw new ArgumentException("Market trade tick precedes commerce clock.");
            if (social.Tick > normalized.Tick)
                throw new ArgumentException("Market trade tick precedes social clock.");
            if (isDeparted(normalized.Buyer) || isDeparted(normalized.Seller))
                throw new ArgumentException("Trade participant has departed, migrated, or died.");
            if (!social.Present(normalized.Buyer) || !social.Present(normalized.Seller))
                throw new ArgumentException("Buyer or seller has exited social presence.");
            if (blockedTrade?.Invoke(normalized.Buyer, normalized.Seller, normalized.Site, normalized.Good) == true ||
                blockedTrade?.Invoke(normalized.Seller, normalized.Buyer, normalized.Site, normalized.Good) == true)
                throw new InvalidOperationException("Active boycott or ostracism blocks market trade.");
            if (isKnownActor != null && (!isKnownActor(normalized.Buyer) || !isKnownActor(normalized.Seller)))
                throw new ArgumentException("Buyer and seller must resolve to bound actors.");
            foreach (string w in normalizedWitnesses)
            {
                if (isDeparted(w) ||
                    (isKnownActor != null && !isKnownActor(w)) ||
                    (isKnownWitness != null && !isKnownWitness(w)))
                    throw new ArgumentException($"Invalid, incapable, or departed witness '{w}'.");
            }
            if (!commerce.CanTransferFreeLot(normalized.LotId, normalized.Seller, normalized.Site, normalized.Good, normalized.Units))
                throw new ArgumentException("Lot is unavailable, encumbered, mismatched, or has insufficient units.");
            if (commerce.HasEvent(lotLegId) || commerce.HasLot(lotLegId) ||
                bank.HasSettlementKey("market", payLegId) || bank.HasSettlementKey("marketTax", taxLegId))
                throw new InvalidOperationException("Market settlement or lot leg ID collides.");
            if (buyerBal.Amount < gross)
                throw new InvalidOperationException("Buyer has insufficient funds.");
            if (long.MaxValue - sellerBal.Amount < sellerNet)
                throw new OverflowException("Seller balance overflow.");
            if (!normalized.Covert && quotes.TryGetValue((normalized.Site, normalized.Good), out var preQuote))
                _ = checked(preQuote.ClearedUnits + normalized.Units);

            // All preflights passed: mutate lot + ledger cleanly.
            if (!commerce.Execute(
                new(lotLegId, "marketLot", normalized.Seller, normalized.Tick,
                    Reference: normalized.LotId, Other: normalized.Buyer, Site: normalized.Site,
                    Good: normalized.Good, Units: normalized.Units),
                bank, social, false))
                throw new InvalidOperationException("Market lot transfer failed.");

            bank.Settle("market", payLegId, normalized.Buyer, normalized.Seller, sellerNet, replay: false);
            if (tax > 0)
                bank.Settle("marketTax", taxLegId, normalized.Buyer, treasury!, tax, replay: false);
        }
        else
        {
            if (!commerce.TryGetTrade(lotLegId, out var lotTrade) ||
                lotTrade.Kind != "marketLot" ||
                lotTrade.ActorId != normalized.Seller ||
                lotTrade.Other != normalized.Buyer ||
                lotTrade.Reference != normalized.LotId ||
                lotTrade.Site != normalized.Site ||
                lotTrade.Good != normalized.Good ||
                lotTrade.Units != normalized.Units ||
                lotTrade.Tick != normalized.Tick)
                throw new InvalidDataException("Market trade disagrees with commerce marketLot journal.");
            if (!bank.HasExactSettlement("market", payLegId, normalized.Buyer, normalized.Seller, sellerNet))
                throw new InvalidDataException("Market seller settlement disagrees with ledger.");
            if (tax > 0 && !bank.HasExactSettlement("marketTax", taxLegId, normalized.Buyer, treasury!, tax))
                throw new InvalidDataException("Market tax settlement disagrees with ledger.");
        }

        ExpectedPaymentCount++;
        if (tax > 0)
        {
            ExpectedPaymentCount++;
            taxCollectedTotal += tax;
        }

        if (!normalized.Covert && quotes.TryGetValue((normalized.Site, normalized.Good), out var quote))
            quote.Trade(normalized);

        if (normalized.Covert)
        {
            var cov = new CovertState(normalized, gross, evadedTax, normalizedWitnesses);
            covertTrades.Add(normalized.EventId, cov);
            covertOrder.Add(cov);
        }

        var entry = new MarketJournalEntry(
            Trade: normalized,
            InstitutionCount: institutionCount ?? institution.Count);
        expectedTradeLotIds.Add(lotLegId);
        Record(normalized.EventId, normalized.Tick, entry);
        return true;
    }

    public bool SeizeCovert(
        CovertSeizureRequest input,
        AccountLedger bank,
        Institution institution,
        Social social,
        CivicServices? civic,
        Func<string, bool> isDeparted,
        bool restore = false,
        int? expectedAppealCount = null,
        Func<string, string, long, string?>? resolveTreasury = null,
        int? institutionCount = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.Group, "group");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.CovertTradeId, "covertTradeId");
        ModuleCatalog.CheckId(input.CaseId, "caseId");
        ModuleCatalog.CheckId(input.TargetActor, "targetActor");
        if (input.Tick is < 0 or > MaxTick || input.FineAmount < 0)
            throw new ArgumentException("Supply a nonnegative seizure tick and fineAmount.");

        if (!CheckIdempotent(input.EventId, new MarketJournalEntry(Seizure: input))) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Market tick cannot move backward.");
        if (input.Tick < social.Tick)
            throw new ArgumentException("Market tick precedes social clock.");
        if (civic == null)
            throw new InvalidOperationException("Enable the law module before seizing covert trades.");
        if (!restore && (isDeparted(input.ActorId) || isDeparted(input.TargetActor)))
            throw new ArgumentException("Mandate holder or confiscation target has departed, migrated, or died.");
        if (!restore && bank.Protected(input.TargetActor))
            throw new ArgumentException("Confiscation target cannot be a protected treasury.");
        if (!covertTrades.TryGetValue(input.CovertTradeId, out var covert))
            throw new ArgumentException("Unknown covert trade ID.");
        if (covert.Confiscated)
            throw new InvalidOperationException("Covert trade has already been confiscated.");
        if (input.TargetActor != covert.Buyer && input.TargetActor != covert.Seller)
            throw new ArgumentException("TargetActor must be buyer or seller in the covert trade.");

        resolveTreasury ??= (g, s, t) => institution.ActiveAt(g, s, t, out string acc) ? acc : null;
        string? treasury = resolveTreasury(input.Group, covert.Site, input.Tick);
        if (treasury == null)
            throw new ArgumentException("Group has no active chartered treasury at this covert trade site.");
        if (!social.Member(input.Group, input.ActorId) || social.Leader(input.Group, input.Tick) != input.ActorId)
            throw new ArgumentException("Actor lacks current leadership mandate for confiscation.");

        var matches = civic.CaseStatus(new(CaseId: input.CaseId));
        if (matches.Length != 1)
            throw new ArgumentException("Unknown adjudication case.");
        var caseView = matches[0];
        int appealCount;
        if (restore)
        {
            if (expectedAppealCount is not int ac || ac < 0 || ac > caseView.Appeals.Length)
                throw new InvalidDataException("Invalid market seizure appeal boundary.");
            appealCount = ac;
        }
        else
        {
            appealCount = caseView.Appeals.Length;
        }
        (string rulingVerdict, long rulingTick) = appealCount == 0
            ? (caseView.InitialVerdict, caseView.OpenedTick)
            : (caseView.Appeals[appealCount - 1].Verdict, caseView.Appeals[appealCount - 1].Tick);
        if (rulingVerdict is not ("upheld" or "sanctioned") ||
            caseView.AdmissibleEvidenceIds.Length == 0 ||
            rulingTick > input.Tick)
            throw new InvalidOperationException("Covert seizure requires an upheld or sanctioned adjudication with admissible proof.");
        var reportReview = civic.Review(caseView.ReportId);
        if (reportReview.Report.Site != covert.Site)
            throw new ArgumentException("Adjudicated report site does not match the covert trade site.");
        if (reportReview.Report.Tick < covert.Tick)
            throw new ArgumentException("Adjudicated incident report predates the covert trade.");
        if (reportReview.Report.Subject != null && reportReview.Report.Subject != input.TargetActor)
            throw new ArgumentException("Adjudicated report subject does not match confiscation targetActor.");
        var entry = new MarketJournalEntry(
            Seizure: input,
            SocialCount: social.Count,
            CaseAppealCount: appealCount,
            InstitutionCount: institutionCount ?? institution.Count);

        if (input.FineAmount > 0)
        {
            string fineLegId = FormattableString.Invariant($"seize/{input.EventId}/fine");
            if (fineLegId.Length > 256)
                throw new ArgumentException("Derived seizure fine ID exceeds 256 characters.");
            var targetBal = bank.Balance(input.TargetActor);
            var treasBal = bank.Balance(treasury);
            if ((!restore && bank.Protected(input.TargetActor)) || !bank.Protected(treasury) ||
                (!restore && bank.IsClosed(treasury)) || targetBal.Currency != treasBal.Currency)
                throw new ArgumentException("Seizure target account or treasury currency mismatch.");
            if (!restore)
            {
                if (bank.HasSettlementKey("marketTax", fineLegId))
                    throw new InvalidOperationException("Seizure fine ID collides.");
                if (targetBal.Amount < input.FineAmount)
                    throw new InvalidOperationException("Target actor has insufficient funds for confiscation fine.");
                if (long.MaxValue - treasBal.Amount < input.FineAmount)
                    throw new OverflowException("Treasury balance overflow.");
                bank.Settle("marketTax", fineLegId, input.TargetActor, treasury, input.FineAmount, replay: false);
            }
            else
            {
                if (!bank.HasExactSettlement("marketTax", fineLegId, input.TargetActor, treasury, input.FineAmount))
                    throw new InvalidDataException("Seizure fine settlement disagrees with ledger.");
            }
            ExpectedPaymentCount++;
            taxCollectedTotal += input.FineAmount;
        }

        covert.Confiscated = true;
        covert.ConfiscationId = input.EventId;
        seizures.Add(new(input.EventId, input.Tick, input.Group, input.ActorId, input.CovertTradeId,
            input.CaseId, input.TargetActor, input.FineAmount));
        Record(input.EventId, input.Tick, entry);
        return true;
    }

    public MarketStatusView View(MarketQuery? query, Institution institution)
    {
        var q = query ?? new();
        if (q.View is not ("public" or "actor" or "world"))
            throw new ArgumentException("Select view 'public', 'actor', or 'world'.");
        if (q.View == "actor")
            ModuleCatalog.CheckId(q.ActorId, "actorId");
        else if (q.ActorId != null)
            throw new ArgumentException("Omit actorId when querying public or world market views.");
        if (q.Site != null) ModuleCatalog.CheckId(q.Site, "site");
        if (q.Good != null) ModuleCatalog.CheckId(q.Good, "good");
        if (q.AsOfTick < Tick || q.AsOfTick > MaxTick)
            throw new ArgumentException("Market status cannot look back. Supply asOfTick at or after the market clock.");
        long asOf = q.AsOfTick ?? Tick;

        var quoteViews = quotes.Values
            .Where(x => (q.Site == null || x.Site == q.Site) && (q.Good == null || x.Good == q.Good))
            .OrderBy(x => x.Site, StringComparer.Ordinal)
            .ThenBy(x => x.Good, StringComparer.Ordinal)
            .Select(x => x.View(asOf))
            .ToArray();

        var policyViews = activePolicies.Values
            .Where(p => institution.ActiveAt(p.Group, p.Site, p.Tick, out _) &&
                        (q.Site == null || p.Site == q.Site) && (q.Good == null || p.Good == null || p.Good == q.Good))
            .OrderBy(p => p.Site, StringComparer.Ordinal)
            .ThenBy(p => p.Good ?? "", StringComparer.Ordinal)
            .ThenBy(p => p.Tick)
            .ThenBy(p => p.EventId, StringComparer.Ordinal)
            .Select(p => new TaxPolicyView(p.EventId, p.Tick, p.Group, p.Site, p.Good, p.RateBps, p.Prohibited))
            .ToArray();

        string totalStr = taxCollectedTotal.ToString(CultureInfo.InvariantCulture);

        if (q.View == "public")
            return new(q.View, quoteViews, policyViews, totalStr, AsOfTick: q.AsOfTick);

        if (q.View == "world")
        {
            var allCov = covertOrder
                .Where(c => (q.Site == null || c.Site == q.Site) && (q.Good == null || c.Good == q.Good))
                .Select(c => c.View())
                .ToArray();
            var visibleSeizures = seizures
                .Where(s =>
                {
                    var c = covertTrades[s.CovertTradeId];
                    return (q.Site == null || c.Site == q.Site) && (q.Good == null || c.Good == q.Good);
                })
                .ToArray();
            return new(q.View, quoteViews, policyViews, totalStr, allCov, visibleSeizures, q.AsOfTick);
        }

        string actorId = q.ActorId!;
        var actorCov = covertOrder
            .Where(c => (q.Site == null || c.Site == q.Site) && (q.Good == null || c.Good == q.Good) &&
                        (c.Buyer == actorId || c.Seller == actorId ||
                         Array.BinarySearch(c.Witnesses, actorId, StringComparer.Ordinal) >= 0 || c.Confiscated))
            .Select(c => c.View())
            .ToArray();
        var visibleCovIds = actorCov.Select(c => c.EventId).ToHashSet(StringComparer.Ordinal);
        var actorSeizures = seizures.Where(s => visibleCovIds.Contains(s.CovertTradeId)).ToArray();
        return new(q.View, quoteViews, policyViews, totalStr, actorCov, actorSeizures, q.AsOfTick);
    }

    public MarketsImage Capture() => new([.. settled, .. ordered])
    {
        Folded = settled.Count == 0 ? null
            : new(settled.Count, anchors.Values.Where(q => q.Dropped > 0).Select(q => q.Anchor()).Order(Comparer<MarketAnchor>.Create(InOrder)).ToArray())
    };

    public static MarketsBook Restore(
        MarketsImage image,
        AccountLedger bank,
        Commerce commerce,
        Institution institution,
        Social social,
        CivicServices? civic,
        ActorIdentities ids)
    {
        if (image?.Events == null)
            throw new InvalidDataException("Missing markets checkpoint entries.");
        var book = new MarketsBook();
        var timeline = social.Replay();
        var socialEvents = social.Capture().Events;
        var instActs = institution.ActsSnapshot();
        int instCursor = 0;
        var instStates = new Dictionary<string, (string Site, string Account, long CharteredTick, bool Closed)>(StringComparer.Ordinal);
        string? ResolveReplayTreasury(string group, string site, long tick) =>
            instStates.TryGetValue(group, out var st) && !st.Closed && st.Site == site && tick >= st.CharteredTick
                ? st.Account
                : null;
        try
        {
            if (image.Folded is { } folded && (folded.Kept < 1 || folded.Kept >= image.Events.Length))
                throw new InvalidDataException("Invalid saved market prices.");
            int left = image.Folded?.Kept ?? 0;
            foreach (var row in image.Events)
            {
                if (row == null)
                    throw new InvalidDataException("Null market journal entry in checkpoint.");
                if (left > 0 && row.Signal != null)
                    throw new InvalidDataException("A price signal comes before the saved market prices.");
                int setCount = (row.Config != null ? 1 : 0) + (row.Signal != null ? 1 : 0) +
                               (row.Policy != null ? 1 : 0) + (row.Trade != null ? 1 : 0) + (row.Seizure != null ? 1 : 0);
                if (setCount != 1)
                    throw new InvalidDataException("Market journal entry must carry exactly one operation.");
                if (row.Policy != null || row.Seizure != null)
                {
                    if (row.SocialCount is not int sc || sc < timeline.Count || sc > socialEvents.Length)
                        throw new InvalidDataException("Invalid market mandate social history boundary.");
                    while (timeline.Count < sc)
                        if (!timeline.Apply(socialEvents[timeline.Count], ids, null, true))
                            throw new InvalidDataException("Invalid social history in market restore.");
                }
                else if (row.SocialCount != null)
                {
                    throw new InvalidDataException("Unexpected socialCount on market entry.");
                }
                if (row.Policy != null || row.Trade != null || row.Seizure != null)
                {
                    if (row.InstitutionCount is not int ic || ic < instCursor || ic > instActs.Length)
                        throw new InvalidDataException("Invalid market institution history boundary.");
                    while (instCursor < ic)
                    {
                        var act = instActs[instCursor++];
                        if (act.Kind == "charter")
                            instStates[act.Group] = (act.Site!, act.Account!, act.Tick, false);
                        else if (act.Kind == "dissolve" && instStates.TryGetValue(act.Group, out var st))
                            instStates[act.Group] = st with { Closed = true };
                    }
                }
                else if (row.InstitutionCount != null)
                {
                    throw new InvalidDataException("Unexpected institutionCount on market entry.");
                }
                if (row.Seizure == null && row.CaseAppealCount != null)
                    throw new InvalidDataException("Unexpected caseAppealCount on market entry.");

                bool applied = row switch
                {
                    { Config: { } c } => book.ConfigureMarket(c),
                    { Signal: { } s } => book.RecordSignal(s),
                    { Policy: { } p } => book.SetTaxPolicy(p, institution, timeline, _ => false, restore: true,
                        resolveTreasury: ResolveReplayTreasury, institutionCount: row.InstitutionCount),
                    { Trade: { } t } => book.ExecuteTrade(t, bank, commerce, institution, social, null, null, _ => false, restore: true,
                        resolveTreasury: ResolveReplayTreasury, institutionCount: row.InstitutionCount),
                    { Seizure: { } z } => book.SeizeCovert(z, bank, institution, timeline, civic, _ => false, restore: true,
                        expectedAppealCount: row.CaseAppealCount, resolveTreasury: ResolveReplayTreasury, institutionCount: row.InstitutionCount),
                    _ => false
                };
                if (!applied)
                    throw new InvalidDataException("Duplicate market event in checkpoint.");
                if (left > 0 && --left == 0) book.ResumeFrom(image.Folded!.Quotes);
            }
            if (image.Folded != null && book.Tick <= book.historyFrom)
                throw new InvalidDataException("Invalid saved market prices.");
            if (book.ExpectedPaymentCount != bank.MarketPaymentCount)
                throw new InvalidDataException("Unmatched market or tax ledger payment.");
            var actualLots = commerce.MarketLotTrades.Select(t => t.EventId).ToHashSet(StringComparer.Ordinal);
            if (!actualLots.SetEquals(book.ExpectedTradeLotIds))
                throw new InvalidDataException("Mismatched or orphaned marketLot transfer in commerce journal.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid markets history in checkpoint.", ex);
        }
        return book;
    }
}
