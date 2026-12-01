namespace Brickward.CombinedLoad;

public sealed record PayingMiss(int Buyer, int Tick, long Receipt, long Wallet, int Hunger, long Portions);
public sealed record StockingApplication(int Shop, int Tick, PayingMiss First, PayingMiss Second,
    long Shelf, long BackroomAvailable, long Stockable, long TillAvailable, int Wage, long ExpectedReceipts,
    long Requested, long TreasuryAvailable, long AllocationRemaining, bool Approved);

public sealed class ShopApplicationBook
{
    public PayingMiss? Previous { get; set; }
    public PayingMiss? Latest { get; set; }
    public StockingApplication? Decision { get; set; }
    public long Requests { get; set; }
}

public sealed class GrocerApplicationProgram
{
    public int Opened { get; set; }
    public bool AcceptApplications { get; set; }
    // One appropriation per window. A repayment goes to the treasury.
    public long Limit { get; set; }
    public long Issued { get; set; }
    public SortedDictionary<int, ShopApplicationBook> Books { get; set; } = [];
}

public sealed partial class CitySimulation
{
    public GrocerApplicationProgram? Applications => LocalTrade?.Applications;

    public void SetGrocerApplications(string policy, int? limit)
    {
        if (!MixedHousing || hasPartialAdvance || policy is not ("observe" or "apply"))
            throw new ArgumentException("Choose observe or apply in a settled mixed district.");
        bool apply = policy == "apply";
        if (Applications is {} existing)
        {
            if (apply != existing.AcceptApplications || limit.HasValue && limit != existing.Limit)
                throw new ArgumentException("Restore the pre-program town to change its credit window.");
            return;
        }
        OpenTownTrade("audit-town-shops");
        LocalTrade!.Applications = new() { Opened = tick, AcceptApplications = apply,
            Limit = limit ?? Math.Max(0, FreeMunicipalCash()) };
    }

    private void ObserveGrocerMiss(int shop, CityEvent visit, long wallet, int hunger, long portions)
    {
        var program = Applications!;
        if (residents[visit.ResidentId - 1].Place != shops[shop] || LocalTrade!.Sites[shop].Advance != null) return;
        if (!program.Books.TryGetValue(shop, out var book)) program.Books.Add(shop, book = new());
        if (book.Latest?.Buyer != visit.ResidentId) book.Previous = book.Latest;
        book.Latest = new(visit.ResidentId, tick, visit.Id, wallet, hunger, portions);
    }

    private void ReviewGrocerApplications(LocalTradeState trade)
    {
        if (trade.Applications is not { AcceptApplications: true } program) return;
        // On the same review morning, earlier observed demand takes precedence on limited funds.
        foreach (var (shop, book) in program.Books.OrderBy(x => x.Value.Latest?.Receipt))
        {
            var site = trade.Sites[shop];
            if (site.Credit || site.Advance != null || book.Previous is not {} first || book.Latest is not {} second ||
                tick - first.Tick > DayMinutes || book.Decision?.Second.Receipt == second.Receipt ||
                shopStock[shop] != 0 || ShopClosedForWaste(shop)) continue;
            long available = shopCash[shop] - Town.ShopReservedPayroll[shop];
            long stockable = UnfilledDemand(shop);
            long proceeds = Math.Min(stockable, first.Portions + second.Portions) * GroceryPrice(shop);
            long request = OpeningPay - available;
            if (request <= 0 || proceeds < OpeningPay + (request + 49) / 50) continue;
            long treasury = FreeMunicipalCash(), room = program.Limit - program.Issued;
            bool approved = request <= Math.Min(treasury, room);
            book.Decision = new(shop, tick, first, second, shopStock[shop], Town.Backroom[shop] - Town.Reserved[shop],
                stockable, available, OpeningPay, proceeds, request, treasury, room, approved);
            book.Requests++;
            if (!approved) continue;
            IssueShopAdvance(shop, site, request, "stocking");
            program.Issued += request;
        }
    }

    private void VerifyGrocerApplications(LocalTradeState trade)
    {
        if (trade.Applications is not {} p) return;
        if (!MixedHousing || p.Opened < 0 || p.Opened > tick || p.Limit < 0 || p.Issued < 0 ||
            p.Issued > p.Limit || trade.Sites.Count != ShopCount || p.Books.Count > ShopCount)
            throw new InvalidDataException("Invalid municipal application program.");
        long issued = 0;
        foreach (var (shop, book) in p.Books)
        {
            if (!trade.Sites.TryGetValue(shop, out var site)) throw new InvalidDataException("Unknown applicant shop.");
            int price = GroceryPrice(shop);
            bool Valid(PayingMiss m) => m.Buyer >= 1 && m.Buyer <= residents.Length && m.Tick >= p.Opened &&
                m.Tick <= tick && m.Receipt > 0 && m.Receipt <= residents[m.Buyer - 1].LastEventId &&
                m.Wallet >= price && m.Hunger is >= 0 and <= 100 &&
                m.Portions == Math.Min(1 + m.Hunger / 40, m.Wallet / price);
            bool Pair(PayingMiss a, PayingMiss b) => Valid(a) && Valid(b) && a.Buyer != b.Buyer &&
                a.Receipt < b.Receipt && a.Tick <= b.Tick;
            if (book.Latest is not {} last || !Valid(last) || book.Previous is {} prev && !Pair(prev,last) ||
                book.Requests < 0 || (book.Requests == 0) != (book.Decision == null))
                throw new InvalidDataException("Invalid local checkout observations.");
            if (book.Decision is not {} d) continue;
            if (!p.AcceptApplications || d.Shop != shop || !Pair(d.First,d.Second) || d.Second.Receipt > last.Receipt ||
                d.Tick < d.Second.Tick || d.Tick > tick || (long)d.Tick - d.First.Tick > DayMinutes ||
                d.Shelf != 0 || d.Stockable <= 0 || d.Stockable > d.BackroomAvailable || d.TillAvailable < 0 ||
                d.Wage != OpeningPay || d.Requested <= 0 || d.Requested != OpeningPay - d.TillAvailable ||
                d.ExpectedReceipts != Math.Min(d.Stockable, d.First.Portions + d.Second.Portions) * price ||
                d.ExpectedReceipts < OpeningPay + (d.Requested + 49) / 50 ||
                d.TreasuryAvailable < 0 || d.AllocationRemaining < 0 || d.AllocationRemaining > p.Limit ||
                d.Approved != (d.Requested <= Math.Min(d.TreasuryAvailable,d.AllocationRemaining)))
                throw new InvalidDataException("Invalid grocer application or lender decision.");
            if (!d.Approved) continue;
            if (site.Advance is not { Purpose: "stocking", Transfer: {} transfer } loan ||
                loan.IssuedAt != d.Tick || loan.Principal != d.Requested || transfer.TillBefore < d.TillAvailable ||
                transfer.TreasuryBefore < d.TreasuryAvailable || book.Latest != d.Second || book.Previous != d.First)
                throw new InvalidDataException("Approved application must match the funded stocking loan.");
            issued = checked(issued + d.Requested);
        }
        if (issued != p.Issued) throw new InvalidDataException("Application funding does not reconcile.");
    }
}
