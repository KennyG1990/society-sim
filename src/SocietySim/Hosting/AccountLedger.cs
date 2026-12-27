using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record OpeningBalance(string Account, string Currency, long Amount);
public sealed record MoneyTransfer(string EventId, string From, string To, long Amount);
public sealed record AccountBalance(string Account, string Currency, long Amount);
internal sealed record LedgerPayment(string EventId, string From, string To, long Amount, bool? Workday = null,
    string? Port = null, string? Order = null, bool? Hold = null)
{
    public DebtPlan? Settlement { get; init; }
}
internal sealed record EpochAccountBalance(string Account, long Amount);
internal sealed record EpochLedger(EpochAccountBalance[] AnchoredBalances, int FoldedTransfers,
    Dictionary<string, string>? FoldedHostHashes = null,
    Dictionary<string, long>? FoldedWorkdayTrips = null,
    Dictionary<string, string>? FoldedWorkdayGoodsHashes = null)
{
    /// <summary>Set once payments of dropped trades are gone. The payments that are left aren't made again then, and there are no anchored balances.</summary>
    public CurrentFunds? Current { get; init; }
}
/// <summary>What everybody has now, and what is set aside for open orders. Without either, a save would open with the wrong balances.</summary>
internal sealed record CurrentFunds(EpochAccountBalance[] Balances, HeldFunds[] Held);
internal sealed record HeldFunds(string Order, string Buyer, long Funds)
{
    /// <summary>True for an order that is named like a caravan. Without it, the coins belong to the caravan of that name if there is one.</summary>
    public bool? Trade { get; init; }
}
internal sealed record LedgerImage(OpeningBalance[] Accounts, LedgerPayment[] Transfers)
{
    public EpochLedger? Compacted { get; init; }
}

internal sealed partial class AccountLedger
{
    private readonly Dictionary<string, OpeningBalance> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> balances = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> anchoredOpening = new(StringComparer.Ordinal);
    private readonly HashSet<string> protectedAccounts = new(StringComparer.Ordinal);
    private readonly HashSet<string> closed = new(StringComparer.Ordinal);
    private int foldedTransfers;
    // The payments that are left no longer add up to the balances.
    private bool balancesOnly;
    // Only a count for statistics. It stops at the end instead of turning negative.
    private static int More(int count, int more) => (int)Math.Min(int.MaxValue, (long)count + more);
    private readonly Dictionary<string, string> foldedHostHashes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> foldedWorkdayTrips = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> foldedWorkdayGoodsHashes = new(StringComparer.Ordinal);

    internal void Close(string id)
    {
        if (Balance(id).Amount != 0 || !closed.Add(id)) throw new InvalidDataException("Invalid estate balance.");
    }
    internal void Protect(string id)
    {
        _ = Balance(id);
        protectedAccounts.Add(id);
    }
    private readonly Dictionary<(bool, string, string?), LedgerPayment> transfers = [];
    // An order can have the name of a caravan, so the name alone doesn't say whose coins they are (#456).
    private const string CaravanName = "caravan/";
    private readonly Dictionary<(bool Caravan, string Order), (string Buyer, long Funds)> escrow = [];
    private readonly List<LedgerPayment> ordered = [];
    internal int Count => accounts.Count;
    internal int FoldedTransferCount => foldedTransfers;
    internal bool Protected(string account) => protectedAccounts.Contains(account) || closed.Contains(account);
    internal bool IsTreasury(string account) => protectedAccounts.Contains(account);
    internal bool IsClosed(string account) => closed.Contains(account);
    internal int MarketPaymentCount => ordered.Count(p => p.Port is "market" or "marketTax");
    internal int ApprenticeshipPaymentCount => ordered.Count(p => p.Port == "apprenticeship");
    internal int CaravanPaymentCount => ordered.Count(p => p.Port == "caravan");
    // Every order has its coins here until its trade is gone, also when none are left.
    internal (string Buyer, long Funds)? HeldForOrder(string order) => escrow.TryGetValue((false, order), out var pool) ? pool : null;
    internal int OrdersHeld => escrow.Keys.Count(held => !held.Caravan);
    internal long HeldForCaravan(string caravan) => escrow.TryGetValue((true, CaravanName + caravan), out var pool) ? pool.Funds : 0;
    internal IEnumerable<(string Order, string Buyer, long Funds)> CaravanEscrows =>
        escrow.Where(kv => kv.Key.Caravan && kv.Value.Funds > 0)
            .OrderBy(kv => kv.Key.Order, StringComparer.Ordinal)
            .Select(kv => (kv.Key.Order, kv.Value.Buyer, kv.Value.Funds));
    internal bool HasCompletedWorkdayTrip(string actorId, long trip) =>
        trip >= 1 && (trip <= foldedWorkdayTrips.GetValueOrDefault(actorId) ||
            transfers.ContainsKey((true, actorId + "/" + trip.ToString(CultureInfo.InvariantCulture), null)));
    internal bool Exists(string account) => accounts.ContainsKey(account);
    internal bool HasSettlementKey(string port, string id) => transfers.ContainsKey((false, TransferKey(id), port));
    internal bool HasExactSettlement(string port, string id, string from, string to, long amount) =>
        transfers.TryGetValue((false, TransferKey(id), port), out var p) &&
        p.From == from && p.To == to && p.Amount == amount;
    internal bool Accepts(string account, string currency) =>
        !Protected(account) && accounts.TryGetValue(account, out var entry) && entry.Currency == currency;

    private static string TransferFingerprint(LedgerPayment p)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void AppendField(string s)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(s);
            Span<byte> len = stackalloc byte[4];
            BitConverter.TryWriteBytes(len, utf8.Length);
            hasher.AppendData(len);
            hasher.AppendData(utf8);
        }
        AppendField(p.From);
        AppendField(p.To);
        AppendField(p.Amount.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(hasher.GetHashAndReset())[..32];
    }

    private static bool TryParseWorkdayWage(string eventId, out string worker, out long trip)
    {
        if (!eventId.StartsWith("meal/", StringComparison.Ordinal) && !eventId.StartsWith("recipe/", StringComparison.Ordinal))
        {
            int slash = eventId.LastIndexOf('/');
            if (slash > 0 && long.TryParse(eventId[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out trip) && trip >= 1)
            {
                worker = eventId[..slash];
                return true;
            }
        }
        worker = "";
        trip = 0;
        return false;
    }

    public bool Open(OpeningBalance opening)
    {
        ArgumentNullException.ThrowIfNull(opening);
        ModuleCatalog.CheckId(opening.Account, nameof(opening.Account));
        ModuleCatalog.CheckId(opening.Currency, nameof(opening.Currency));
        ArgumentOutOfRangeException.ThrowIfNegative(opening.Amount);
        if (accounts.TryGetValue(opening.Account, out var existing))
        {
            if (existing != opening) throw new InvalidOperationException("Account already has a different opening balance or currency.");
            return false;
        }
        accounts.Add(opening.Account, opening);
        balances.Add(opening.Account, opening.Amount);
        anchoredOpening.Add(opening.Account, opening.Amount);
        return true;
    }

    public AccountBalance Balance(string account)
    {
        ModuleCatalog.CheckId(account, nameof(account));
        if (!accounts.TryGetValue(account, out var opening)) throw new ArgumentException("Unknown account.");
        return new(account, opening.Currency, balances[account]);
    }

    public bool Transfer(MoneyTransfer transfer)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        ModuleCatalog.CheckId(transfer.EventId, nameof(transfer.EventId));
        return Apply(new(transfer.EventId, transfer.From, transfer.To, transfer.Amount));
    }

    public void PayWorkday(string worker, long trip, string from, string to, long wage) =>
        Apply(new(worker + "/" + trip.ToString(CultureInfo.InvariantCulture), from, to, wage, true));

    // Engine receipts share a private namespace. Goods receipts end in a word and wage receipts in a trip number.
    public void PayForGoods(string receipt, string from, string to, long amount) =>
        Apply(new(receipt, from, to, amount, true));

    private bool Apply(LedgerPayment transfer)
    {
        if (transfer.Port == "settlement" || transfer.Settlement != null) return ApplySettlement(transfer);
        if (transfer.Port == null && transfer.Order == null)
        {
            if (transfer.Workday != true)
            {
                if (foldedHostHashes.TryGetValue(transfer.EventId, out string? h))
                {
                    if (h != TransferFingerprint(transfer))
                        throw new InvalidOperationException("Transfer ID already identifies a different payment.");
                    return false;
                }
            }
            else if (TryParseWorkdayWage(transfer.EventId, out string wActor, out long wTrip))
            {
                if (wTrip <= foldedWorkdayTrips.GetValueOrDefault(wActor)) return false;
            }
            else if (foldedWorkdayGoodsHashes.TryGetValue(transfer.EventId, out string? gHash))
            {
                if (gHash != TransferFingerprint(transfer))
                    throw new InvalidOperationException("Transfer ID already identifies a different payment.");
                return false;
            }
        }

        var key = (transfer.Workday == true, transfer.EventId, transfer.Port);
        if (transfers.TryGetValue(key, out var existing))
        {
            if (existing != transfer) throw new InvalidOperationException("Transfer ID already identifies a different payment.");
            return false;
        }
        var from = Balance(transfer.From);
        var to = Balance(transfer.To);
        if (closed.Contains(transfer.From) || closed.Contains(transfer.To))
            throw new InvalidOperationException("Account closed after succession.");
        if (transfer.Port is not ("council" or "marketTax") && (protectedAccounts.Contains(from.Account) || protectedAccounts.Contains(to.Account)))
            throw new InvalidOperationException("Use the institution for treasury payments.");
        if (transfer.Order != null)
        {
            if (transfer.Port is not ("trade" or "caravan") || transfer.Workday != null || transfer.Amount <= 0 ||
                from.Currency != to.Currency || transfer.Hold == null) throw new InvalidDataException("Invalid escrow leg.");
            var name = (transfer.Port == "caravan", transfer.Order);
            if (transfer.Hold.Value)
            {
                if (from.Amount < transfer.Amount || from.Account != to.Account || escrow.ContainsKey(name))
                    throw new InvalidOperationException("Cannot fund order.");
                escrow.Add(name, (from.Account, transfer.Amount));
                balances[from.Account] -= transfer.Amount;
            }
            else
            {
                var pool = escrow[name];
                if (pool.Buyer != from.Account || pool.Funds < transfer.Amount) throw new InvalidOperationException("Escrow exhausted.");
                balances[to.Account] = checked(to.Amount + transfer.Amount);
                escrow[name] = (pool.Buyer, pool.Funds - transfer.Amount);
            }
            transfers.Add(key, transfer);
            ordered.Add(transfer);
            return true;
        }
        if (from.Account == to.Account || from.Currency != to.Currency || transfer.Amount <= 0)
            throw new ArgumentException("Use two distinct accounts in the same currency and a positive amount.");
        if (from.Amount < transfer.Amount) throw new InvalidOperationException("Insufficient funds.");
        long credited = checked(to.Amount + transfer.Amount);
        balances[from.Account] = from.Amount - transfer.Amount;
        balances[to.Account] = credited;
        transfers.Add(key, transfer);
        ordered.Add(transfer);
        return true;
    }

    internal long Held(string order) => escrow[(false, order)].Funds;

    // Preflight both credits (including the same recipient twice) before any balance changes.
    internal void Settle(string port, string id, string from, string to, long amount,
        string? order = null, bool reserve = false, string? worker = null, long wage = 0, bool replay = false)
    {
        string key = TransferKey(id);
        var first = new LedgerPayment(key, from, to, amount, Port: port, Order: order, Hold: order == null ? null : reserve);
        var second = wage == 0 ? null : new LedgerPayment(key + "/pay", from, worker!, wage, Port: port, Order: order, Hold: false);
        if (replay)
        {
            if (transfers.GetValueOrDefault((false, key, port)) != first ||
                transfers.GetValueOrDefault((false, key + "/pay", port)) != second) throw new InvalidDataException("Unmatched payment.");
            return;
        }
        if (transfers.ContainsKey((false, key, port)) || transfers.ContainsKey((false, key + "/pay", port)))
            throw new InvalidOperationException("Reused settlement.");
        if (port is "council" or "marketTax" ? Protected(from) == Protected(to) :
            Protected(from) || Protected(to) || (worker != null && Protected(worker)))
            throw new InvalidOperationException("Payment lacks treasury authority.");
        if (second != null)
        {
            var payee = Balance(worker!);
            if (order == null || reserve || wage < 0 || payee.Currency != Balance(from).Currency ||
                Held(order) < checked(amount + wage)) throw new InvalidOperationException("Invalid wage.");
            _ = checked(payee.Amount + wage + (worker == to ? amount : 0));
        }
        Apply(first);
        if (second != null) Apply(second);
    }

    private EpochLedger? CurrentCompacted()
    {
        if (foldedTransfers == 0) return null;
        return new(
            balancesOnly ? [] : SavedBalances(anchoredOpening),
            foldedTransfers,
            foldedHostHashes.Count == 0 ? null : new(foldedHostHashes, StringComparer.Ordinal),
            foldedWorkdayTrips.Count == 0 ? null : new(foldedWorkdayTrips, StringComparer.Ordinal),
            foldedWorkdayGoodsHashes.Count == 0 ? null : new(foldedWorkdayGoodsHashes, StringComparer.Ordinal))
        {
            Current = SavedCurrent()
        };
    }

    private static EpochAccountBalance[] SavedBalances(Dictionary<string, long> of) =>
        of.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new EpochAccountBalance(kv.Key, kv.Value)).ToArray();
    private CurrentFunds? SavedCurrent() => !balancesOnly ? null : new(SavedBalances(balances),
        escrow.OrderBy(kv => kv.Key.Order, StringComparer.Ordinal).ThenBy(kv => kv.Key.Caravan).Select(kv => new HeldFunds(kv.Key.Order, kv.Value.Buyer, kv.Value.Funds)
            { Trade = !kv.Key.Caravan && NamedLikeCaravan(kv.Key.Order) ? true : null }).ToArray());

    private static bool NamedLikeCaravan(string order) => order.StartsWith(CaravanName, StringComparison.Ordinal);

    public LedgerImage Capture() =>
        new(accounts.Values.OrderBy(x => x.Account, StringComparer.Ordinal).ToArray(), ordered.ToArray())
        {
            Compacted = CurrentCompacted()
        };

    public LedgerImage CaptureCompacted(CompactionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var openings = accounts.Values.OrderBy(x => x.Account, StringComparer.Ordinal).ToArray();
        List<int> foldableIndices = [];
        for (int i = 0; i < ordered.Count; i++)
        {
            var p = ordered[i];
            if (p.Port == null && p.Order == null && p.Settlement == null) foldableIndices.Add(i);
        }

        int foldLimit = Math.Max(0, foldableIndices.Count - policy.RetainTransfers);
        if (foldLimit == 0) return Capture();

        LedgerImage? BuildCandidate(int count)
        {
            var foldSet = foldableIndices.Take(count).ToHashSet();
            var nextAnchor = new Dictionary<string, long>(anchoredOpening, StringComparer.Ordinal);
            var nextHost = new Dictionary<string, string>(foldedHostHashes, StringComparer.Ordinal);
            var nextTrips = new Dictionary<string, long>(foldedWorkdayTrips, StringComparer.Ordinal);
            var nextGoods = new Dictionary<string, string>(foldedWorkdayGoodsHashes, StringComparer.Ordinal);
            List<LedgerPayment> retained = new(ordered.Count - count);
            int nextFoldedCount = foldedTransfers;

            for (int i = 0; i < ordered.Count; i++)
            {
                var p = ordered[i];
                if (!foldSet.Contains(i))
                {
                    retained.Add(p);
                    continue;
                }
                if (!balancesOnly)
                {
                    if (nextAnchor[p.From] < p.Amount || nextAnchor[p.To] > long.MaxValue - p.Amount) return null;
                    nextAnchor[p.From] -= p.Amount;
                    nextAnchor[p.To] += p.Amount;
                }
                nextFoldedCount = More(nextFoldedCount, 1);
                if (p.Workday != true) nextHost[p.EventId] = TransferFingerprint(p);
                else if (TryParseWorkdayWage(p.EventId, out string wActor, out long wTrip))
                    nextTrips[wActor] = Math.Max(nextTrips.GetValueOrDefault(wActor), wTrip);
                else nextGoods[p.EventId] = TransferFingerprint(p);
            }

            var epoch = new EpochLedger(
                balancesOnly ? [] : SavedBalances(nextAnchor),
                nextFoldedCount,
                nextHost.Count == 0 ? null : nextHost,
                nextTrips.Count == 0 ? null : nextTrips,
                nextGoods.Count == 0 ? null : nextGoods) { Current = SavedCurrent() };
            var candidate = new LedgerImage(openings, retained.ToArray()) { Compacted = epoch };
            // Nothing is made again, so nothing can go wrong on the way.
            if (balancesOnly) return candidate;

            try
            {
                var probe = Restore(candidate, null);
                if (probe.balances.Count == balances.Count &&
                    balances.All(kv => probe.balances.TryGetValue(kv.Key, out long v) && v == kv.Value) &&
                    probe.escrow.Count == escrow.Count &&
                    escrow.All(kv => probe.escrow.TryGetValue(kv.Key, out var e) && e == kv.Value))
                    return candidate;
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or OverflowException)
            {
            }
            return null;
        }

        // Prefer folding all candidates; if an escrow dependency blocks the tail, fall back cleanly to the prefix.
        if (BuildCandidate(foldLimit) is { } full) return full;
        int firstProtected = ordered.FindIndex(p => p.Port != null || p.Order != null || p.Settlement != null);
        if (firstProtected > 0)
        {
            int prefixCount = foldableIndices.Count(idx => idx < firstProtected);
            if (prefixCount > 0 && prefixCount < foldLimit && BuildCandidate(prefixCount) is { } prefix) return prefix;
        }
        return Capture();
    }

    public static AccountLedger Restore(LedgerImage image, NetworkImage? network)
    {
        var ledger = new AccountLedger();
        foreach (var opening in image.Accounts) if (!ledger.Open(opening)) throw new InvalidDataException("Duplicate account in checkpoint.");

        if (image.Compacted is { } epoch)
        {
            var rows = epoch.Current?.Balances ?? epoch.AnchoredBalances;
            if (epoch.FoldedTransfers < 1 || rows == null || rows.Length != image.Accounts.Length || epoch.Current != null && epoch.AnchoredBalances.Length != 0)
                throw new InvalidDataException("Invalid ledger epoch compaction metadata.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var expectedSums = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            var anchoredSums = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            foreach (var acc in image.Accounts)
                expectedSums[acc.Currency] = expectedSums.GetValueOrDefault(acc.Currency, BigInteger.Zero) + acc.Amount;

            foreach (var row in rows)
            {
                if (row == null || !ledger.accounts.TryGetValue(row.Account, out var def) || row.Amount < 0 || !seen.Add(row.Account))
                    throw new InvalidDataException("Invalid epoch anchored balance.");
                ledger.balances[row.Account] = row.Amount;
                ledger.anchoredOpening[row.Account] = row.Amount;
                anchoredSums[def.Currency] = anchoredSums.GetValueOrDefault(def.Currency, BigInteger.Zero) + row.Amount;
            }
            ledger.balancesOnly = epoch.Current != null;
            HashSet<string>? caravans = null;
            // The first saves with this list didn't mark orders. Only a caravan that was sent with coins can hold some.
            bool ForCaravan(HeldFunds held) => held.Trade == null && NamedLikeCaravan(held.Order) &&
                (caravans ??= (network?.Events ?? []).Where(e => e?.DispatchCaravan?.CoinEscrow > 0).Select(e => CaravanName + e.DispatchCaravan!.CaravanId).ToHashSet(StringComparer.Ordinal)).Contains(held.Order);
            foreach (var held in epoch.Current?.Held ?? [])
            {
                if (held == null || held.Funds < 0 || !ledger.accounts.TryGetValue(held.Buyer, out var def) || held.Trade != null && (held.Trade == false || !NamedLikeCaravan(held.Order)) ||
                    !ledger.escrow.TryAdd((ForCaravan(held), held.Order), (held.Buyer, held.Funds)))
                    throw new InvalidDataException("Invalid held funds.");
                anchoredSums[def.Currency] = anchoredSums.GetValueOrDefault(def.Currency, BigInteger.Zero) + held.Funds;
            }
            if (expectedSums.Count != anchoredSums.Count ||
                expectedSums.Any(kv => anchoredSums.GetValueOrDefault(kv.Key, BigInteger.Zero) != kv.Value))
                throw new InvalidDataException("Epoch balance conservation failed.");

            if (epoch.FoldedHostHashes != null)
                foreach (var (id, h) in epoch.FoldedHostHashes)
                {
                    if (!ModuleCatalog.ValidId(id) || h == null || h.Length != 32 || !h.All(Uri.IsHexDigit))
                        throw new InvalidDataException("Invalid folded host transfer fingerprint.");
                    ledger.foldedHostHashes.Add(id, h.ToLowerInvariant());
                }
            if (epoch.FoldedWorkdayTrips != null)
                foreach (var (actor, trip) in epoch.FoldedWorkdayTrips)
                {
                    if (!ModuleCatalog.ValidId(actor) || trip < 1)
                        throw new InvalidDataException("Invalid folded workday wage trip watermark.");
                    ledger.foldedWorkdayTrips.Add(actor, trip);
                }
            if (epoch.FoldedWorkdayGoodsHashes != null)
                foreach (var (id, h) in epoch.FoldedWorkdayGoodsHashes)
                {
                    if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || h == null || h.Length != 32 || !h.All(Uri.IsHexDigit))
                        throw new InvalidDataException("Invalid folded workday goods fingerprint.");
                    ledger.foldedWorkdayGoodsHashes.Add(id, h.ToLowerInvariant());
                }
            if (epoch.FoldedTransfers < checked(ledger.foldedHostHashes.Count + ledger.foldedWorkdayGoodsHashes.Count + ledger.foldedWorkdayTrips.Count))
                throw new InvalidDataException("Invalid ledger epoch compaction metadata.");
            ledger.foldedTransfers = epoch.FoldedTransfers;
        }

        foreach (var payment in image.Transfers)
        {
            if (payment.Port is not (null or "settlement" or "trade" or "council" or "estate" or "contest" or "market" or "marketTax" or "apprenticeship" or "caravan") ||
                payment.Workday != null && payment.Port != null)
                throw new InvalidDataException("Unknown or mixed payment channel.");
            if (payment.Workday != true) ModuleCatalog.CheckId(payment.EventId, "eventId");
            if (payment.Port == null && payment.Order == null)
            {
                if (payment.Workday != true)
                {
                    if (ledger.foldedHostHashes.ContainsKey(payment.EventId))
                        throw new InvalidDataException("Duplicate transfer in checkpoint.");
                }
                else if (TryParseWorkdayWage(payment.EventId, out string wActor, out long wTrip))
                {
                    if (wTrip <= ledger.foldedWorkdayTrips.GetValueOrDefault(wActor))
                        throw new InvalidDataException("Duplicate transfer in checkpoint.");
                }
                else if (ledger.foldedWorkdayGoodsHashes.ContainsKey(payment.EventId))
                {
                    throw new InvalidDataException("Duplicate transfer in checkpoint.");
                }
            }
            if (ledger.balancesOnly) ledger.Note(payment);
            else if (!ledger.Apply(payment)) throw new InvalidDataException("Duplicate transfer in checkpoint.");
        }
        return ledger;
    }

    // Lists a payment that was made before the balances were saved.
    private void Note(LedgerPayment p)
    {
        bool settlement = p.Port == "settlement", order = p.Order != null;
        if (!accounts.TryGetValue(p.From, out var from) || !accounts.TryGetValue(p.To, out var to) || from.Currency != to.Currency ||
            settlement != (p.Settlement != null) || order != (p.Hold != null) || order && p.Port is not ("trade" or "caravan") ||
            (settlement ? p != Receipt(p.Settlement!) : p.Amount <= 0 || p.From == p.To && !order))
            throw new InvalidDataException("Invalid payment in checkpoint.");
        if (!transfers.TryAdd((p.Workday == true, p.EventId, p.Port), p)) throw new InvalidDataException("Duplicate transfer in checkpoint.");
        ordered.Add(p);
    }
}
