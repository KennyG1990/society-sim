using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record LeaseTerms(long Rent, long Period, long RepairCost = 0, int MaxMissed = 2, string? FirmId = null);
public sealed record HeirAllocation(string HeirId, int ShareBps, string? CareForDependent = null);
public sealed record FirmView(string FirmId, string Owner, string[] Sites, string[] LeaseIds,
    long RentPaid, long RepairsPaid, bool Defaulted);
public sealed record LeaseView(string LeaseId, string Landlord, string Tenant, string Site, string? FirmId,
    long Rent, long Period, long RepairCost, long NextDue, int Missed, int MaxMissed, bool Active, bool Defaulted);

internal sealed partial class Commerce
{
    private sealed class FirmRecord(string firmId, string owner, string firstSite)
    {
        internal readonly string FirmId = firmId;
        internal readonly string Owner = owner;
        internal readonly List<string> Sites = [firstSite];
        internal readonly List<string> LeaseIds = [];
        internal long RentPaid;
        internal long RepairsPaid;
        internal bool Defaulted;
        internal FirmView View() => new(FirmId, Owner, Sites.Order(StringComparer.Ordinal).ToArray(),
            LeaseIds.Order(StringComparer.Ordinal).ToArray(), RentPaid, RepairsPaid, Defaulted);
    }

    private sealed class LeaseState(string leaseId, string landlord, string tenant, string site, string? firmId,
        long rent, long period, long repairCost, long nextDue, long termEnd, int maxMissed)
    {
        internal readonly string LeaseId = leaseId;
        internal readonly string Landlord = landlord;
        internal readonly string Tenant = tenant;
        internal readonly string Site = site;
        internal readonly string? FirmId = firmId;
        internal readonly long Rent = rent;
        internal readonly long Period = period;
        internal readonly long RepairCost = repairCost;
        internal readonly long TermEnd = termEnd;
        internal readonly int MaxMissed = maxMissed;
        internal long NextDue = nextDue;
        internal int Missed;
        internal bool Active = true;
        internal bool Defaulted;
        internal long RentPaid;
        internal long RepairsPaid;
        internal LeaseView View() => new(LeaseId, Landlord, Tenant, Site, FirmId, Rent, Period, RepairCost,
            NextDue, Missed, MaxMissed, Active, Defaulted);
    }

    private readonly Dictionary<string, FirmRecord> firmRecords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LeaseState> leaseRecords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> activeSiteLeases = new(StringComparer.Ordinal);

    internal int ActiveSiteLeaseCount(string site) =>
        activeSiteLeases.TryGetValue(site, out var set) ? set.Count : 0;

    private static bool SameTrade(Trade a, Trade b) =>
        (a with { Allocations = b.Allocations }) == b &&
        (a.Allocations == null ? b.Allocations == null : b.Allocations != null && a.Allocations.SequenceEqual(b.Allocations));

    private bool HasActiveLease(string actor) =>
        leaseRecords.Values.Any(l => l.Active && (l.Landlord == actor || l.Tenant == actor));

    private bool HasActiveFirmOrLease(string actor) =>
        firmRecords.Values.Any(f => !f.Defaulted && f.Owner == actor) || HasActiveLease(actor);

    internal bool HasLot(string id) => lots.ContainsKey(id);

    internal bool CanTransferContestLot(string lotId, string owner, int units) =>
        lots.TryGetValue(lotId, out var lot) && lot.Owner == owner && lot.Holder == owner &&
        !Listed(lotId) && lot.Condition > 0 && units > 0 && lot.Units >= units;

    private void TransferContestLot(string id, string from, string to, string lotId, int units, long now)
    {
        Check(units > 0 && from != to && to.Length > 0);
        var lot = Free(lotId, from);
        Check(units <= lot.Units);
        Remove(lot, units);
        NameUse(id, now, lotId);
        lots.Add(id, lot with { Id = id, Owner = to, Holder = to, Units = units });
    }

    // An heir's share is named after its lot, or after a hash of that name if it's too long or some other goods have it.
    // It doesn't matter whether a trade has the same name.
    private const string HashedShare = "inh/";
    private static string ShareName(string lot, int heir) => FormattableString.Invariant($"{lot}/h{heir}");
    private static bool MayBeShare(string lot, int heirs) => Enumerable.Range(0, heirs).Any(i => lot.EndsWith(ShareName("", i), StringComparison.Ordinal) ||
        lot.StartsWith(HashedShare, StringComparison.Ordinal) && lot.EndsWith(FormattableString.Invariant($"/{i}"), StringComparison.Ordinal));
    private static bool MayBeShare(string lot)
    {
        string name = lot.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return name != lot && (name.EndsWith("/h", StringComparison.Ordinal) || lot.StartsWith(HashedShare, StringComparison.Ordinal) && name.EndsWith('/'));
    }

    private void InheritLots(Trade t, string a, string b)
    {
        bool noFirmOrLease = !HasActiveLease(a) && !ProcurementOwners().Contains(a) && !WorkshopOwners().Contains(a) &&
            !shortages.Values.Any(s => s.Contains(a)) &&
            !policies.Values.Any(p => p.ActorId == a) &&
            !deliveries.Values.Any(o => o.Buyer == a || o.Carrier == a || o.Seller == a) &&
            !caravanCargo.Values.Any(c => c.Owner == a) &&
            !loans.Values.Any(l => l.Balance > 0 && (l.Creditor == a || l.Debtor == a)) &&
            !offers.Values.Any(o => o.Seller == a) &&
            !lots.Values.Any(l => (l.Owner == a) != (l.Holder == a));
        Check(noFirmOrLease);

        if (t.Allocations is not { } allocs)
        {
            Check(b.Length > 0 && a != b);
            CloseFirms(a);
            foreach (var item in lots.Values.Where(l => l.Owner == a).ToArray())
                lots[item.Id] = item with { Owner = b, Holder = b };
            return;
        }

        Check(b.Length == 0 && allocs!.Length is >= 2 and <= 16);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long bpsSum = 0;
        foreach (var h in allocs)
        {
            Check(h != null && ModuleCatalog.ValidId(h!.HeirId) && h.HeirId != a && seen.Add(h.HeirId) && h.ShareBps > 0);
            bpsSum += h!.ShareBps;
        }
        Check(bpsSum == 10000);
        CloseFirms(a);

        foreach (var item in lots.Values.Where(l => l.Owner == a).OrderBy(l => l.Id, StringComparer.Ordinal).ToArray())
        {
            lots.Remove(item.Id);
            int[] shares = new int[allocs.Length];
            long distributed = 0;
            for (int i = 0; i < allocs.Length; i++)
            {
                shares[i] = (int)((long)item.Units * allocs[i].ShareBps / 10000);
                distributed += shares[i];
            }
            shares[0] += checked((int)(item.Units - distributed));
            for (int i = 0; i < allocs.Length; i++)
            {
                if (shares[i] <= 0) continue;
                // Goods of that name may have been left to heirs before, any number of times.
                string nextId = ShareName(item.Id, i);
                while (nextId.Length > 256 || lots.ContainsKey(nextId))
                    nextId = FormattableString.Invariant($"{HashedShare}{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(nextId)))[..16]}/{i}");
                // A batch that's sold out can have had the name. What the workshop earned with it has nothing to do with these goods.
                if (newRules && production.Remove(nextId))
                {
                    bases.Remove(nextId);
                    newRuleApplied = true;
                }
                // The first share is never empty. If a tool has worked this tick, that's the one the first heir gets.
                NameUse(nextId, t.Tick, i == 0 ? item.Id : null);
                lots.Add(nextId, item with { Id = nextId, Owner = allocs[i].HeirId, Holder = allocs[i].HeirId, Units = shares[i] });
            }
        }
    }

    private void CloseFirms(string owner)
    {
        foreach (var f in firmRecords.Values.Where(f => f.Owner == owner)) f.Defaulted = true;
        firms.Remove(owner);
    }

    private void ApplyFirmOrLease(Trade t, AccountLedger bank, bool restore, int maxSiteConcessions = 1)
    {
        string id = t.EventId, a = t.ActorId, b = t.Other ?? "", source = t.Reference ?? "";
        switch (t.Kind)
        {
            case "openFirm":
                Check(t.FirmId != null && t.Site != null && ModuleCatalog.ValidId(t.FirmId) &&
                    !firmRecords.ContainsKey(t.FirmId));
                firmRecords.Add(t.FirmId!, new(t.FirmId!, a, t.Site!));
                break;

            case "addBranch":
                FirmRecord? existingFirm = null;
                Check(t.FirmId != null && t.Site != null && ModuleCatalog.ValidId(t.FirmId) &&
                    firmRecords.TryGetValue(t.FirmId!, out existingFirm) &&
                    existingFirm.Owner == a && !existingFirm.Defaulted && !existingFirm.Sites.Contains(t.Site!));
                existingFirm!.Sites.Add(t.Site!);
                break;

            case "grantLease":
            {
                Check(t.Site != null && b.Length > 0 && b != a && t.Due > t.Tick &&
                    (restore || ActiveSiteLeaseCount(t.Site) < maxSiteConcessions));
                string site = t.Site!;
                var terms = t.Lease ?? throw new ArgumentException("Lease terms required.");
                Check(terms.Rent > 0 && terms.Period > 0 && terms.RepairCost >= 0 && terms.MaxMissed is >= 1 and <= 100);
                FirmRecord? linkedFirm = null;
                if (terms.FirmId != null)
                {
                    ModuleCatalog.CheckId(terms.FirmId, "firmId");
                    Check(firmRecords.TryGetValue(terms.FirmId, out linkedFirm) && linkedFirm.Owner == b &&
                        !linkedFirm.Defaulted && linkedFirm.Sites.Contains(site));
                }
                var lBal = bank.Balance(a);
                var tBal = bank.Balance(b);
                Check(lBal.Currency == tBal.Currency && (restore || !bank.Protected(a) && !bank.Protected(b)));
                var nextDue = checked(t.Tick + terms.Period);
                UsesAccounts = true;
                if (linkedFirm != null) linkedFirm.LeaseIds.Add(id);
                var state = new LeaseState(id, a, b, site, terms.FirmId, terms.Rent, terms.Period,
                    terms.RepairCost, nextDue, t.Due!.Value, terms.MaxMissed);
                leaseRecords.Add(id, state);
                if (!activeSiteLeases.TryGetValue(site, out var siteLeases))
                    activeSiteLeases[site] = siteLeases = new(StringComparer.Ordinal);
                siteLeases.Add(id);
                break;
            }

            case "payRent":
            {
                var lease = leaseRecords[source];
                Check(lease.Active && lease.Tenant == a && lease.NextDue <= lease.TermEnd);
                // Every sum comes before the payment. If one doesn't fit, nothing has happened.
                var firm = lease.FirmId == null ? null : firmRecords[lease.FirmId];
                long due = checked(lease.NextDue + lease.Period), paid = checked(lease.RentPaid + lease.Rent), firmPaid = firm == null ? 0 : checked(firm.RentPaid + lease.Rent);
                bank.Settle("trade", id, a, lease.Landlord, lease.Rent, replay: restore);
                if (restore) verifiedPayments++;
                UsesAccounts = true;
                lease.NextDue = due;
                lease.Missed = 0;
                lease.RentPaid = paid;
                if (firm != null) firm.RentPaid = firmPaid;
                break;
            }

            case "payRepair":
            {
                var lease = leaseRecords[source];
                Check(lease.Active && lease.Tenant == a && b.Length > 0 && b != a && t.Price > 0);
                var firm = lease.FirmId == null ? null : firmRecords[lease.FirmId];
                long paid = checked(lease.RepairsPaid + t.Price), firmPaid = firm == null ? 0 : checked(firm.RepairsPaid + t.Price);
                bank.Settle("trade", id, a, b, t.Price, replay: restore);
                if (restore) verifiedPayments++;
                UsesAccounts = true;
                lease.RepairsPaid = paid;
                if (firm != null) firm.RepairsPaid = firmPaid;
                break;
            }

            case "defaultLease":
            {
                var lease = leaseRecords[source];
                Check(lease.Active && lease.Landlord == a && t.Tick > lease.NextDue && lease.NextDue <= lease.TermEnd &&
                    (restore || bank.Balance(lease.Tenant).Amount < lease.Rent));
                lease.NextDue = checked(lease.NextDue + lease.Period);
                lease.Missed++;
                if (lease.Missed >= lease.MaxMissed)
                {
                    lease.Active = false;
                    lease.Defaulted = true;
                    if (activeSiteLeases.TryGetValue(lease.Site, out var defSet) && defSet.Remove(lease.LeaseId) && defSet.Count == 0)
                        activeSiteLeases.Remove(lease.Site);
                    if (lease.FirmId != null) firmRecords[lease.FirmId].Defaulted = true;
                    foreach (var p in policies.Values.Where(p => p.ActorId == lease.Tenant &&
                        lots.TryGetValue(p.Reference!, out var pl) && pl.Site == lease.Site).ToArray())
                    {
                        policies.Remove(p.EventId);
                        offers.Remove(p.EventId);
                    }
                    foreach (var o in offers.Values.Where(o => o.Seller == lease.Tenant &&
                        lots.TryGetValue(o.LotId, out var ol) && ol.Site == lease.Site).ToArray())
                        offers.Remove(o.Id);
                }
                break;
            }

            case "endLease":
            {
                var lease = leaseRecords[source];
                Check(lease.Active && (lease.Tenant == a || lease.Landlord == a) &&
                    (t.Tick >= lease.TermEnd || (a == lease.Landlord && lease.Missed == 0)));
                lease.Active = false;
                if (activeSiteLeases.TryGetValue(lease.Site, out var endSet) && endSet.Remove(lease.LeaseId) && endSet.Count == 0)
                    activeSiteLeases.Remove(lease.Site);
                break;
            }
        }
    }
}
