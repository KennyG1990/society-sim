namespace SocietySim.Hosting;

public sealed record OpeningBalance(string Account, string Currency, long Amount);
public sealed record MoneyTransfer(string EventId, string From, string To, long Amount);
public sealed record AccountBalance(string Account, string Currency, long Amount);
internal sealed record LedgerPayment(string EventId, string From, string To, long Amount, bool? Workday = null,
    string? Port = null, string? Order = null, bool? Hold = null)
{
    public DebtPlan? Settlement { get; init; }
}
internal sealed record LedgerImage(OpeningBalance[] Accounts, LedgerPayment[] Transfers);

internal sealed partial class AccountLedger
{
    private readonly Dictionary<string, OpeningBalance> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> balances = new(StringComparer.Ordinal);
    private readonly HashSet<string> protectedAccounts = new(StringComparer.Ordinal);
    private readonly HashSet<string> closed = new(StringComparer.Ordinal);
    internal void Close(string id)
    {
        if (Balance(id).Amount!=0 || !closed.Add(id)) throw new InvalidDataException("Invalid estate balance.");
    }
    internal void Protect(string id)
    {
        _ = Balance(id);
        protectedAccounts.Add(id);
    }
    private readonly Dictionary<(bool, string, string?), LedgerPayment> transfers = [];
    private readonly Dictionary<string, (string Buyer, long Funds)> escrow = new(StringComparer.Ordinal);
    private readonly List<LedgerPayment> ordered = [];
    internal int Count => accounts.Count;
    internal bool Protected(string account) => protectedAccounts.Contains(account) || closed.Contains(account);
    internal bool Exists(string account) => accounts.ContainsKey(account);
    internal bool Accepts(string account,string currency) =>
        !Protected(account) && accounts.TryGetValue(account,out var entry) && entry.Currency == currency;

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
        Apply(new(worker + "/" + trip.ToString(System.Globalization.CultureInfo.InvariantCulture), from, to, wage, true));

    // Engine receipts share a private namespace. Goods receipts end in a word and wage receipts in a trip number.
    public void PayForGoods(string receipt, string from, string to, long amount) =>
        Apply(new(receipt, from, to, amount, true));

    private bool Apply(LedgerPayment transfer)
    {
        if (transfer.Port=="settlement" || transfer.Settlement!=null) return ApplySettlement(transfer);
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
        if (transfer.Port != "council" && (protectedAccounts.Contains(from.Account) || protectedAccounts.Contains(to.Account)))
            throw new InvalidOperationException("Use the institution for treasury payments.");
        if (transfer.Order != null)
        {
            if (transfer.Port != "trade" || transfer.Workday != null || transfer.Amount <= 0 ||
                from.Currency != to.Currency || transfer.Hold == null) throw new InvalidDataException("Invalid escrow leg.");
            if (transfer.Hold.Value)
            {
                if (from.Amount < transfer.Amount || from.Account != to.Account || escrow.ContainsKey(transfer.Order))
                    throw new InvalidOperationException("Cannot fund order.");
                escrow.Add(transfer.Order, (from.Account, transfer.Amount));
                balances[from.Account] -= transfer.Amount;
            }
            else
            {
                var pool = escrow[transfer.Order];
                if (pool.Buyer != from.Account || pool.Funds < transfer.Amount) throw new InvalidOperationException("Escrow exhausted.");
                balances[to.Account] = checked(to.Amount + transfer.Amount);
                escrow[transfer.Order] = (pool.Buyer, pool.Funds - transfer.Amount);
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

    internal long Held(string order) => escrow[order].Funds;

    // Preflight both credits (including the same recipient twice) before any balance changes.
    internal void Settle(string port, string id, string from, string to, long amount,
        string? order = null, bool reserve = false, string? worker = null, long wage = 0, bool replay = false)
    {
        string key = TransferKey(id);
        var first = new LedgerPayment(key, from, to, amount, Port:port, Order:order, Hold:order == null ? null : reserve);
        var second = wage == 0 ? null : new LedgerPayment(key + "/pay", from, worker!, wage, Port:port, Order:order, Hold:false);
        if (replay)
        {
            if (transfers.GetValueOrDefault((false,key,port)) != first ||
                transfers.GetValueOrDefault((false,key+"/pay",port)) != second) throw new InvalidDataException("Unmatched payment.");
            return;
        }
        if (transfers.ContainsKey((false,key,port)) || transfers.ContainsKey((false,key+"/pay",port)))
            throw new InvalidOperationException("Reused settlement.");
        if (port == "council" ? Protected(from) == Protected(to) :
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

    public LedgerImage Capture() => new(accounts.Values.OrderBy(x => x.Account, StringComparer.Ordinal).ToArray(), ordered.ToArray());
    public static AccountLedger Restore(LedgerImage image)
    {
        var ledger = new AccountLedger();
        foreach (var opening in image.Accounts) if (!ledger.Open(opening)) throw new InvalidDataException("Duplicate account in checkpoint.");
        foreach (var payment in image.Transfers)
        {
            if (payment.Port is not (null or "settlement" or "trade" or "council" or "estate") ||
                payment.Workday!=null && payment.Port!=null)
                throw new InvalidDataException("Unknown or mixed payment channel.");
            if (payment.Workday != true) ModuleCatalog.CheckId(payment.EventId, "eventId");
            if (!ledger.Apply(payment)) throw new InvalidDataException("Duplicate transfer in checkpoint.");
        }
        return ledger;
    }
}
