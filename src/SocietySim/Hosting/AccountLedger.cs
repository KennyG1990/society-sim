namespace SocietySim.Hosting;

public sealed record OpeningBalance(string Account, string Currency, long Amount);
public sealed record MoneyTransfer(string EventId, string From, string To, long Amount);
public sealed record AccountBalance(string Account, string Currency, long Amount);
internal sealed record LedgerPayment(string EventId, string From, string To, long Amount, bool? Workday = null);
internal sealed record LedgerImage(OpeningBalance[] Accounts, LedgerPayment[] Transfers);

internal sealed class AccountLedger
{
    private readonly Dictionary<string, OpeningBalance> accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> balances = new(StringComparer.Ordinal);
    private readonly Dictionary<(bool, string), LedgerPayment> transfers = [];
    private readonly List<LedgerPayment> ordered = [];
    internal int Count => accounts.Count;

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
        var key = (transfer.Workday == true, transfer.EventId);
        if (transfers.TryGetValue(key, out var existing))
        {
            if (existing != transfer) throw new InvalidOperationException("Transfer ID already identifies a different payment.");
            return false;
        }
        var from = Balance(transfer.From);
        var to = Balance(transfer.To);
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

    public LedgerImage Capture() => new(accounts.Values.OrderBy(x => x.Account, StringComparer.Ordinal).ToArray(), ordered.ToArray());
    public static AccountLedger Restore(LedgerImage image)
    {
        var ledger = new AccountLedger();
        foreach (var opening in image.Accounts) if (!ledger.Open(opening)) throw new InvalidDataException("Duplicate account in checkpoint.");
        foreach (var payment in image.Transfers)
        {
            if (payment.Workday != true) ModuleCatalog.CheckId(payment.EventId, "eventId");
            if (!ledger.Apply(payment)) throw new InvalidDataException("Duplicate transfer in checkpoint.");
        }
        return ledger;
    }
}
