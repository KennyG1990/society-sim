namespace Brickward.CombinedLoad;

public sealed class PrivateCapitalMarket
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GroceryOrderMarket? GroceryOrders { get; set; }
    public int Opened { get; set; }
    public long Inheritance { get; set; }
    public int InterestTaxPercent { get; set; }
    public PrivateLender[] Lenders { get; set; } = [new(), new()];
    // Keep one current or most recently settled contract per employer.
    public SortedDictionary<int, PayrollLoan> Contracts { get; set; } = [];
}

public sealed class PrivateLender
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? InterestTaxOverride { get; set; }
    public SortedDictionary<int, CapitalShare> Shares { get; set; } = [];
    public long Cash { get; set; }
    public long Advanced { get; set; }
    public long RepaidPrincipal { get; set; }
    public long PrincipalLost { get; set; }
    public long InterestReceived { get; set; }
    public long TaxPaid { get; set; }
    public long Originations { get; set; }
}

public sealed class CapitalShare
{
    public long PaidIn { get; set; }
    public long Dividends { get; set; }
}

public sealed class PayrollLoan
{
    public int Lender { get; set; }
    public int Opened { get; set; }
    public int Closed { get; set; } = -1;
    public long Principal { get; set; }
    public long FreeCashBefore { get; set; }
    public long PayrollTarget { get; set; }
    public long PaidPrincipal { get; set; }
    public long PaidInterest { get; set; }
    public int SettlementTaxPercent { get; set; }
    public long Tax { get; set; }
    public long WagesDuringTerm { get; set; }
    public int FirstWorker { get; set; }
    public long FirstWageReceipt { get; set; }
}

public sealed partial class CitySimulation
{
    public const long FoundingInheritance = 125_000_000_000L;
    private const int TermDays = 7;
    private PrivateCapitalMarket? Capital => Town?.District?.Capital;
    private long PrivateLenderCash => Capital?.Lenders.Sum(l => l.Cash) ?? 0;
    private long[]? payrollPerRound;

    public void OpenPrivateCapital(bool endowed, int interestTax)
    {
        if (!MixedHousing || Town.Social?.History is not {} history || Town.EmployerServices == null || Needs == null ||
            hasPartialAdvance || endowed && tick != 0)
            throw new InvalidOperationException("Private lending needs a settled institutional town with resident biographies.");
        if (Capital != null) return;
        var market = new PrivateCapitalMarket { Opened = tick, InterestTaxPercent = interestTax,
            Inheritance = endowed ? FoundingInheritance : 0 };
        // Patient adults subscribe surplus cash; appetite for risk selects their application.
        // Each founding charter admits at most sixteen owners, in descending order of spare cash.
        var applicants = Enumerable.Range(0, residents.Length)
            .Where(i => AgeInDays(history.People[i], tick / DayMinutes) >= AdultDays && residents[i].Cash >= 10_000
                        && Needs.People[i].TimePreference < 75)
            .OrderByDescending(i => residents[i].Cash).ThenBy(i => i);
        foreach (int i in applicants)
        {
            var lender = market.Lenders[Needs.People[i].Adventure >= 55 ? 1 : 0];
            if (lender.Shares.Count >= 16) continue;
            long stake = (residents[i].Cash - 5_000) / 4;
            residents[i] = residents[i] with { Cash = residents[i].Cash - stake };
            lender.Cash += stake;
            lender.Shares.Add(i + 1, new() { PaidIn = stake });
        }
        Town.District!.Capital = market;
    }

    public void SetCapitalTax(int percent, string? charter)
    {
        if (Capital == null || percent is < 0 or > 100)
            throw new ArgumentException("A chartered private credit market is required to set its interest tax.");
        if (charter != null)
        {
            int index = charter switch { "bank" => 0, "fund" => 1, _ => throw new ArgumentException("Choose bank or fund.") };
            Capital.Lenders[index].InterestTaxOverride = percent;
            return;
        }
        Capital.InterestTaxPercent = percent;
        foreach (var lender in Capital.Lenders) lender.InterestTaxOverride = null;
    }

    private long[] PayrollRounds()
    {
        if (payrollPerRound != null) return payrollPerRound;
        var result = new long[EmployerCount];
        for (int i = 0; i < jobs.Length; i++) result[jobs[i].Employer] += Wage(i);
        return payrollPerRound = result;
    }

    private static int TermRate(int lender) => lender == 0 ? 1 : 3;
    private void OpenCapitalDay()
    {
        if (Capital is not {} market) return;
        foreach (var (firm, loan) in market.Contracts)
            if (loan.Closed < 0 && tick - loan.Opened >= TermDays * DayMinutes)
                SettlePayrollLoan(market, firm, loan);

        var payroll = PayrollRounds();
        for (int firm = 0; firm < EmployerCount; firm++)
        {
            // A default bars refinancing. Successful borrowers sit out another term.
            if (market.Contracts.TryGetValue(firm, out var old) &&
                (old.Closed < 0 || old.PaidPrincipal < old.Principal || tick - old.Closed < TermDays * DayMinutes)) continue;
            long free = employerCash[firm] - Town.ReservedPayroll[firm];
            long target = payroll[firm] * TermDays;
            long gap = target - free;
            if (payroll[firm] == 0 || gap < payroll[firm] ||
                Town.EmployerServices!.RevenueByFirm[firm] + Town.Supply!.RevenueByFirm[firm] == 0) continue;
            // The cheaper bank requires some borrower liquidity. The fund will take a thinner balance sheet.
            for (int index = 0; index < market.Lenders.Length; index++)
            {
                var lender = market.Lenders[index];
                long principal = Math.Min(gap, lender.Cash / (index == 0 ? 4 : 8));
                long minimumDraw = index == 0 ? payroll[firm] : (payroll[firm] + 3) / 4;
                if (principal < minimumDraw || index == 0 && free < (gap + 1) / 2) continue;
                market.Contracts[firm] = new() { Lender = index, Principal = principal, Opened = tick,
                    FreeCashBefore = free, PayrollTarget = target };
                lender.Cash -= principal;
                lender.Advanced += principal;
                lender.Originations++;
                employerCash[firm] += principal;
                break;
            }
        }
    }

    private void RecordFinancedWage(int worker, int employer, long gross, long receipt)
    {
        if (Capital?.Contracts.GetValueOrDefault(employer) is not { Closed: < 0 } loan) return;
        loan.WagesDuringTerm += gross;
        if (loan.FirstWorker > 0) return;
        loan.FirstWorker = worker + 1;
        loan.FirstWageReceipt = receipt;
    }

    private static long ShareOf(long amount, long units, long totalUnits) =>
        (long)((decimal)amount * units / totalUnits);

    private void SettlePayrollLoan(PrivateCapitalMarket market, int firm, PayrollLoan loan)
    {
        long free = employerCash[firm] - Town.ReservedPayroll[firm];
        loan.PaidPrincipal = Math.Min(free, loan.Principal);
        loan.PaidInterest = Math.Min(free - loan.PaidPrincipal, loan.Principal * TermRate(loan.Lender) / 100);
        loan.SettlementTaxPercent = market.Lenders[loan.Lender].InterestTaxOverride ?? market.InterestTaxPercent;
        loan.Tax = loan.PaidInterest * loan.SettlementTaxPercent / 100;
        loan.Closed = tick;
        employerCash[firm] -= loan.PaidPrincipal + loan.PaidInterest;
        CreditLender(market.Lenders[loan.Lender], loan.PaidPrincipal, loan.Principal - loan.PaidPrincipal, loan.PaidInterest, loan.Tax);
    }

    private void CreditLender(PrivateLender lender, long principal, long loss, long interest, long tax)
    {
        lender.Cash += principal;
        lender.RepaidPrincipal += principal;
        lender.PrincipalLost += loss;
        lender.InterestReceived += interest;
        lender.TaxPaid += tax;
        var civic = Town.Civic!;
        civic.Taxes += tax;
        civic.Treasury += tax;
        int ward = DistrictOfTile(residents[lender.Shares.First().Key - 1].Home);
        civic.Districts[ward].TaxReceipts += tax;
        long distributable = interest - tax;
        if (distributable == 0) return;
        long units = lender.Shares.Values.Sum(s => s.PaidIn);
        long cumulative = 0, distributed = 0;
        foreach (var (owner, share) in lender.Shares)
        {
            cumulative += share.PaidIn;
            long throughOwner = ShareOf(distributable, cumulative, units);
            long payment = throughOwner - distributed;
            residents[owner - 1] = residents[owner - 1] with { Cash = residents[owner - 1].Cash + payment };
            share.Dividends += payment;
            distributed = throughOwner;
        }
    }

    private long Outstanding(int index) => Capital!.Contracts.Values
        .Where(c => c.Lender == index && c.Closed < 0).Sum(c => c.Principal) + (index == 0 ? OpenOrderPrincipal : 0);

    public object? PrivateCapitalReport()
    {
        if (Capital is not {} m) return null;
        return new { m.Opened, m.Inheritance, m.InterestTaxPercent, termDays = TermDays,
            lenders = m.Lenders.Select((l, index) => {
                long outstanding = Outstanding(index), units = l.Shares.Values.Sum(s => s.PaidIn);
                long equity = l.Cash + outstanding;
                return new { name = index == 0 ? "Commercial bank" : "Private credit fund", ratePercentPerTerm = TermRate(index),
                    interestTaxPercent = l.InterestTaxOverride ?? m.InterestTaxPercent, l.Cash, outstanding, bookEquity = equity, paidIn = units, l.Advanced, l.RepaidPrincipal, l.PrincipalLost,
                    l.InterestReceived, l.TaxPaid, l.Originations, owners = l.Shares.Select(kv => new {
                        resident = kv.Key, kv.Value.PaidIn, kv.Value.Dividends, wallet = residents[kv.Key-1].Cash,
                        bookStake = ShareOf(equity, kv.Value.PaidIn, units) }) };
            }), contractsByFirm = m.Contracts };
    }

    private void VerifyCapital()
    {
        if (Capital is not {} m) return;
        if (m.Opened < 0 || m.Opened > tick || m.Lenders.Length != 2 || m.InterestTaxPercent is < 0 or > 100 ||
            m.Inheritance is not (0 or FoundingInheritance) || m.Inheritance > 0 && m.Opened != 0 ||
            initialMoney != residents.Length * InitialResidentCash + InitialEmployerCash * EmployerCount + m.Inheritance)
            throw new InvalidDataException("Private capital founding funds or policy do not reconcile.");
        VerifyGroceryOrders();
        var owners = new HashSet<int>();
        foreach (var (firm, c) in m.Contracts)
            if ((uint)firm >= EmployerCount || c.Lender is < 0 or > 1 || c.Principal <= 0 ||
                c.Opened < m.Opened || c.Opened > tick || c.FreeCashBefore < 0 || c.Principal > c.PayrollTarget - c.FreeCashBefore ||
                c.PaidPrincipal < 0 || c.PaidPrincipal > c.Principal || c.PaidInterest < 0 || c.PaidInterest > c.Principal * TermRate(c.Lender) / 100 ||
                c.PaidInterest > 0 && c.PaidPrincipal != c.Principal || c.SettlementTaxPercent is < 0 or > 100 || c.Tax != c.PaidInterest * c.SettlementTaxPercent / 100 ||
                (c.Closed == -1 ? c.PaidPrincipal + c.PaidInterest != 0 || tick - c.Opened >= TermDays * DayMinutes :
                    c.Closed != c.Opened + TermDays * DayMinutes || c.Closed > tick) ||
                c.WagesDuringTerm < 0 || (uint)c.FirstWorker > residents.Length ||
                (c.WagesDuringTerm > 0) != (c.FirstWorker > 0) || (c.FirstWorker > 0) != (c.FirstWageReceipt > 0) ||
                c.FirstWageReceipt > eventId || c.FirstWorker > 0 && jobs[c.FirstWorker - 1].Employer != firm)
                throw new InvalidDataException("Invalid private payroll contract.");
        for (int index = 0; index < m.Lenders.Length; index++)
        {
            var l = m.Lenders[index];
            if (l.InterestTaxOverride is < 0 or > 100 || l.Shares.Count > 16 || l.Shares.Any(kv => (uint)(kv.Key-1) >= residents.Length || !owners.Add(kv.Key) ||
                kv.Value.PaidIn <= 0 || kv.Value.Dividends < 0) || l.Cash < 0 || l.PrincipalLost < 0 || l.TaxPaid < 0 ||
                l.RepaidPrincipal < 0 || l.InterestReceived < l.TaxPaid || l.Originations < 0 ||
                l.Cash != l.Shares.Values.Sum(s => s.PaidIn) - l.Advanced + l.RepaidPrincipal ||
                l.Advanced != l.RepaidPrincipal + l.PrincipalLost + Outstanding(index) ||
                l.InterestReceived != l.TaxPaid + l.Shares.Values.Sum(s => s.Dividends))
                throw new InvalidDataException("Private lender cash, outstanding principal, losses or distributions disagree.");
        }
    }
}
