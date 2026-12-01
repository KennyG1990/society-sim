namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    public object FirmAccounts()
    {
        if (Town?.District?.Housing == null || Town.Supply is not {} supply ||
            Town.EmployerServices is not {} services || Town.Civic is not {} civic)
            throw new InvalidOperationException("Firm accounts require a unified town with workshop and wholesale ledgers.");

        // Base job rosters include people who spent today on care, civic work or an alternate shift.
        var rosters = new (int Workshops, int Growers, int Grocers, int Other, long? CheapestWage, long OneRoundPayroll,
            int AffordableShifts)[EmployerCount];
        long residentsCents = 0;
        for (int i = 0; i < jobs.Length; i++)
        {
            residentsCents += residents[i].Cash;
            int employer = jobs[i].Employer;
            ref var roster = ref rosters[employer];
            long wage = Wage(i);
            roster.CheapestWage = Math.Min(roster.CheapestWage ?? wage, wage);
            roster.OneRoundPayroll += wage;
            if (CanPay(i)) roster.AffordableShifts++;
            switch (HouseholdRole(i))
            {
                case 0 or 4: roster.Grocers++; break;
                case 3: roster.Growers++; break;
                case 2 or 5 or 6 or 7: roster.Workshops++; break;
                default: roster.Other++; break;
            }
        }

        // A freight booking transfers ownership before delivery. Only unsold producer lots remain here.
        var stock = new long[EmployerCount];
        for (int shop = 0; shop < ShopCount; shop++)
            for (int firm = 0; firm < EmployerCount; firm++)
                stock[firm] += supply.FarmInventory[shop * EmployerCount + firm];

        var firms = Enumerable.Range(0, EmployerCount).Select(firm =>
        {
            var roster = rosters[firm];
            long workshopNet = services.RevenueByFirm[firm] - services.PayrollByFirm[firm];
            long wholesale = supply.RevenueByFirm[firm];
            long cash = employerCash[firm], held = Town.ReservedPayroll[firm];
            // The starting employer balance precedes retail capitalization. All other flows
            // (including that transfer, municipal contracts and payroll outside workshops)
            // go in the residual. It has no assumed allocation to production or profit.
            return new {
                firmId = firm, cashCents = cash, heldPayrollCents = held, availableCents = cash - held,
                foundingCapitalBeforeTransfersCents = InitialEmployerCash,
                otherNetCashFlowCents = cash - InitialEmployerCash - wholesale - workshopNet,
                wholesaleReceiptsCents = wholesale, producerFoodPortions = stock[firm],
                assignedResidents = roster.Workshops + roster.Growers + roster.Grocers + roster.Other,
                // Price the base roster against this firm's own unreserved cash. Actual shift offers
                // additionally depend on orders, workers' calendars and physical capacity.
                cheapestBaseShiftWageCents = roster.CheapestWage, individuallyAffordableBaseShifts = roster.AffordableShifts,
                oneRoundBasePayrollCents = roster.OneRoundPayroll,
                canFundOneBaseRound = roster.CheapestWage.HasValue ? (bool?)(cash - held >= roster.OneRoundPayroll) : null,
                workshopCandidates = roster.Workshops, growers = roster.Growers, grocers = roster.Grocers,
                otherAssignedResidents = roster.Other,
                workshopSiteTile = services.WorkSiteByFirm[firm] >= 0 ? (int?)services.WorkSiteByFirm[firm] : null,
                workshopUnitsProduced = services.ProducedByFirm[firm], workshopUnitsSold = services.SoldByFirm[firm],
                workshopUnsoldUnits = services.UnsoldByFirm[firm], workshopReceiptsCents = services.RevenueByFirm[firm],
                workshopPayrollCents = services.PayrollByFirm[firm], workshopNetCashFlowCents = workshopNet
            };
        }).ToArray();
        long firmsCents = employerCash.Sum(), shopsCents = shopCash.Sum(), housingEscrowCents = Town.District.Housing.Escrow;
        var cashBalances = new {
            residentsCents, firmsCents, shopsCents, treasuryCents = civic.Treasury, housingEscrowCents,
            householdRepairEscrowCents = HouseholdRepairEscrow,
            guardEscrowCents = Law?.GuardEscrow ?? 0,
            childcareEscrowCents = CareEscrow,
            privateLendersCents = PrivateLenderCash,
            soleProprietorPayrollCents = VentureCash,
            totalCents = residentsCents + firmsCents + shopsCents + civic.Treasury + (Law?.GuardEscrow ?? 0) + housingEscrowCents + HouseholdRepairEscrow + CareEscrow + VentureCash + PrivateLenderCash
        };
        var baseShiftAffordability = new {
            assignedResidents = jobs.Length,
            individuallyAffordableBaseShifts = firms.Sum(f => f.individuallyAffordableBaseShifts),
            firmsWithAssignedWork = firms.Count(f => f.assignedResidents > 0),
            firmsAbleToFundAtLeastOne = firms.Count(f => f.individuallyAffordableBaseShifts > 0),
            firmsAbleToFundOneRound = firms.Count(f => f.canFundOneBaseRound == true),
            oneRoundBasePayrollCents = firms.Sum(f => f.oneRoundBasePayrollCents)
        };
        return new { tick, workshopSinceTick = services.EnabledAt, cashBalances, baseShiftAffordability, firms };
    }
}
