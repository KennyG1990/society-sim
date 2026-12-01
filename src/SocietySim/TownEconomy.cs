namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private const int OpeningShiftMinutes = 90;
    private const int OpeningHourlyWage = 300;
    private const int OpeningPay = OpeningShiftMinutes * OpeningHourlyWage / 60;
    private const int HouseholdsPerCareBatch = 16;

    private long Wage(int index) => jobs[index].WagePerHour * (long)jobs[index].DurationMinutes / 60;
    private bool CanPay(int index)
    {
        int employer = jobs[index].Employer;
        return employerCash[employer] - Town.ReservedPayroll[employer] >= Wage(index);
    }

    private void ReserveShift(int index, long units) => ReserveShift(index, units, Wage(index));

    private void ReserveShift(int index, long units, long wage)
    {
        if (Town.HeldWage[index] != 0 || wage < 0 || employerCash[jobs[index].Employer] - Town.ReservedPayroll[jobs[index].Employer] < wage || units < 0 ||
            units > UnfilledDemand(jobs[index].Shop))
            throw new InvalidOperationException("A new shift requires free time, unclaimed stock and committed wages.");
        Town.HeldWage[index] = wage;
        Town.ReservedPayroll[jobs[index].Employer] += wage;
        Town.AssignedUnits[index] = units;
        Town.Reserved[jobs[index].Shop] += units;
    }

    partial void ExecuteTown(ScheduledAction action, ref bool handled)
    {
        if (Town == null) return;
        if (Town.Mayor != null) { ExecuteMayor(action); handled = true; return; }
        FinishDutyClock(action.Kind, action.Index);
        if (RunJustice(action) || RunParcelBuild(action)) { handled = true; return; }
        if (RunDistrictFreight(action)) { handled = true; return; }
        if (RunWasteTrip(action)) { handled = true; return; }
        if (RunHouseholdRepair(action)) { handled = true; return; }
        if (RunNeedsVisit(action) || RunCultureAction(action)) { handled = true; return; }
        int i = action.Index;
        handled = true;
        switch (action.Kind)
        {
            case ActionKind.RestockWaitFinish:
                if (!RevisitStockedCounter(i))
                    BeginTrip(i,residents[i].Home,ActionKind.ArriveHome,"I headed home after waiting for the shelves.");
                break;
            case ActionKind.PeerCounterFinish:
                FinishPeerCounter(i);
                break;
            case ActionKind.ChildPracticeFinish:
                FinishLearning(i, false);
                break;
            case ActionKind.FamilyLessonFinish:
                FinishLearning(i, true);
                bool scheduled = false;
                ScheduleHomeEvening(i, ref scheduled);
                if (!scheduled) ScheduleTomorrow(i);
                break;
            case ActionKind.FinishInfantCare:
                CompleteFamilyCare(i);
                break;
            case ActionKind.FamilySupperFinish:
                FinishSupper(i);
                break;
            case ActionKind.NaturePulse:
                ObserveEnvironment();
                break;
            case ActionKind.TownRotate:
                RotateDetail();
                break;
            case ActionKind.TownCareStart:
                StartTownCare();
                break;
            case ActionKind.TownCareBatch:
                ApplyCareBatch(i);
                break;
            case ActionKind.TownPlayerArrival:
                Town.PlayerPlace = residents[i].Home;
                Town.PlayerArrived = true;
                break;
            case ActionKind.TownPlayerCareDone:
                if (!Town.PlayerArrived || Town.PlayerPlace != residents[i].Home || Town.PlayerFor != i + 1 ||
                    Town.PlayerHandoverDay != tick / DayMinutes)
                    throw new InvalidOperationException("Player failed to reach the reserved care shift.");
                Town.PlayerArrived = false;
                Town.PlayerCare++;
                break;
            case ActionKind.LeaveHome:
                BeginDay(i);
                break;
            case ActionKind.ArriveWork when Town.District?.FoodTrades?.Jobs.TryGetValue(i, out var foodOrder) == true:
                EndTrip(i, residents[i].Work, "I reached the site for my market's order.");
                Enqueue(ActionKind.FinishShift, i, tick + FoodWorkMinutes(foodOrder));
                break;
            case ActionKind.ArriveWork when LaterShift(i) is {} later:
                EndTrip(i, residents[i].Work, "I arrived for the stocking shift we moved until after care.");
                Enqueue(ActionKind.FinishShift, i, checked(tick + later.Minutes));
                break;
            case ActionKind.ArriveWork when Town.TemporaryShop[i] >= 0:
                EndTrip(i, shops[Town.TemporaryShop[i]], "I reached the shop that posted the opening shift.");
                Enqueue(ActionKind.FinishShift, i, tick + OpeningShiftMinutes);
                break;
            case ActionKind.FinishShift:
                FinishTownShift(i);
                break;
            case ActionKind.TownCareDone:
            case ActionKind.TownDependentReady:
                residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 23) };
                if (action.Kind == ActionKind.TownCareDone)
                {
                    Town.HouseholdCare++;
                    if (Creativity != null) RegisterExperience(i, "care", 35 + DailyDraw(i, 0, 733) / 2);
                    if (TryLaterShift(i)) break;
                }
                StartShopping(i);
                break;
            case ActionKind.CareVisitArrive:
            case ActionKind.CareVisitReturn:
                ArriveForContactCare(i, action.Kind);
                break;
            case ActionKind.PaidCareFinish:
                FinishPaidCare(i);
                break;
            case ActionKind.ArriveShop:
                EndTrip(i, shops[Town.GroceryShop[i]], "I reached the grocery shop.");
                VisitGrocer(i, null);
                break;
            case ActionKind.TownGroceryRetry:
                VisitGrocer(i, ReopeningAppointment(i));
                break;
            default:
                handled = false;
                break;
        }
    }

    private void VisitGrocer(int i, GroceryWaitBooking? retry, CounterPayment? afterWork = null, MorningPlan? morningAfterShift = null, bool rechecking = false)
    {
        int shop = Town.GroceryShop[i];
        var grant=GuardianFood?.ContributionsFrom!=null ? UnsettledGrant(i) : null;
        long childIntake=grant==null ? 0 : Nutrition!.People[grant.Later.Child-1].Eaten;
        long missedAtCounter = 0;
        CityEvent? failedVisit = null;
        if (!CivicShopBlocked(i, shop))
        {
            int hunger = residents[i].Hunger;
            long tillBefore = shopCash[shop];
            long before = stockUnitsSold, wallet = residents[i].Cash, shelf = shopStock[shop];
            bool took = !rechecking && retry == null && RequestedShopLoss(i, shop);
            if (!took) BuyGroceries(i, shop);
            long tillAfterPurchase = shopCash[shop];
            int hungerAfterPurchase = residents[i].Hunger;
            long bought = stockUnitsSold - before;
            if (PickupAges is {} ages && (bought > 0 || took) && AccompanyingPickupChild(i, shop) is {} child && OlderDependentAt(child, tick))
            {
                var visits = PickupVisitsFor(ages, child.Id);
                if (took) visits.TheftVisits++;
                else visits.PaidVisits++;
            }
            long receipt = residents[i].LastEventId;
            if (FamilyStores!=null && !took) ObserveStoreCheckout(i,shop,wallet,shelf,Town.Memories[i][^1]);
            CityEvent checkout=grant!=null && !took ? Town.Memories[i][^1] : default;
            CityEvent? emptyReceipt = Ventures != null && !took && bought == 0 && shelf == 0 ? Town.Memories[i][^1] : null;
            if (RestockWait!=null && !rechecking && !took && bought==0) failedVisit=Town.Memories[i][^1];
            long walletAfter = residents[i].Cash, shelfAfter = shopStock[shop];
            if (afterWork != null && !took)
                RecordCounterPurchase(afterWork, receipt, bought, wallet, walletAfter, shelf, shelfAfter, hunger, hungerAfterPurchase);
            var emptyStage = AuditCheckout(i, shop, bought, took, wallet, shelf, hunger);
            long pickupsBefore = emptyStage == null ? 0 : Town.FoodPickup!.Consumed;
            RecordLocalSale(i, shop, bought, wallet, shelf, receipt);
            if (retry != null) SettleGroceryWait(retry, Town.Memories[i][^1], hunger, bought, wallet, shelf);
            TracePurchase(shop, i, bought);
            long packedBefore = Nutrition == null ? 0 : Town.Social!.Packed;
            ReserveSocialPortion(i, hunger, bought, shop, receipt, wallet, walletAfter);
            if (Nutrition != null && bought > 0)
            {
                long eaten=bought-(Town.Social!.Packed-packedBefore);
                Ate(i+1,eaten,"checkout");
                if (Exchange!=null) ObserveExchangeMeal(shop,i,bought,eaten,wallet,walletAfter,shelf,tillBefore,tillAfterPurchase,receipt);
            }
            WitnessFoodPurchase(i, shop, bought, hunger);
            OrderReplacement(shop, bought, retailSale: true);
            if (!took) ObserveRetailDemand(shop, bought, wallet, hunger);
            bool collectedMeal = !took && bought == 0 && TryFoodPickup(i, shop);
            if (grant!=null && !took) ObserveFamilyShop(i,grant,shop,checkout,wallet,wallet-walletAfter,bought,childIntake);
            if (collectedMeal) failedVisit=null;
            if (!rechecking && !took && bought == 0 && !collectedMeal) ConsiderShopLoss(i, shop);
            if (emptyStage != null && Town.FoodPickup!.Consumed > pickupsBefore) emptyStage.ServedAtPickup++;
            if (!rechecking && !ShopClosedForWaste(shop)) VisitFreightVehicles(i, shop);
            FinishMarketTrip(i, bought, wallet, walletAfter, shelf, shelfAfter, receipt);
            PayVentureCommission(i,shop,bought,wallet,walletAfter,shelf,receipt);
            if (bought > 0) SettleGroceryOrderSale(i, shop, bought, receipt, wallet, walletAfter, shelf, tillBefore, hunger, hungerAfterPurchase);
            else if (!took && shelf == 0 && residents[i].Hunger == hunger) RequestGroceryOrder(i, shop, receipt, hunger);
            if (emptyReceipt is {} missed) ConsiderStockService(i,shop,missed,wallet,hunger);
            if (CounterWork != null && afterWork == null && !took && !collectedMeal && bought == 0 && shelf == 0 &&
                wallet >= GroceryPrice(shop) && residents[i].Hunger == hunger && Town.LastStockoutReceipt[i] == receipt)
                missedAtCounter = receipt;
        }
        else
        {
            if (checkoutWindow != null) checkoutWindow.Closures++;
            // A published window cannot still be closed at the next half-hour boundary.
            if (retry != null) throw new InvalidOperationException("The shop retried inside its original closure window.");
            CityEvent closure = Town.Memories[i][^1];
            if (FamilyStores!=null) ObserveStoreCheckout(i,shop,residents[i].Cash,shopStock[shop],closure);
            if (afterWork != null) RecordCounterClosure(afterWork, closure);
            var morning = CounterWork?.OffDuty?.Evening?.UseCalendar == true ? morningAfterShift ?? afterWork?.Job.EarlierDay?.Morning : null;
            bool collected=TryFoodPickup(i, shop);
            if (grant!=null) ObserveFamilyShop(i,grant,shop,closure,residents[i].Cash,0,0,childIntake);
            if (!collected && TryWaitForGrocer(i, shop, closure, morning)) return;
            Town.District?.FoodTrades?.RecentWorkers.Remove(i);
            FinishMarketTrip(i, 0, 0, 0, 0, 0, 0);
        }
        if (rechecking)
        {
            BeginTrip(i,residents[i].Home,ActionKind.ArriveHome,"I headed home after checking the restocked counter.");
            return;
        }
        ReadShopNotice(i, shop);
        OfferShoeRepair(i);
        TryRegisterParcelHome(i);
        if (GuardianFood?.ResponsesFrom!=null && failedVisit is {} hungry && QueueForDependent(i,shop,hungry)) return;
        if (missedAtCounter != 0 && TryCounterWork(i, shop, missedAtCounter)) return;
        if (PeerSchool!=null && TryPeerCounter(i,shop))
        {
            if (failedVisit is {} miss) ObserveCounterStay(i,shop,miss,Town.NextDue[i],true);
            return;
        }
        if (failedVisit is {} failure && WaitForStocker(i,shop,failure)) return;
        BeginTrip(i, residents[i].Home, ActionKind.ArriveHome, "I started back home after shopping.");
    }

    private void StartTownCare()
    {
        ReviewNutrition();
        AgeGroceryOrders();
        OpenCapitalDay();
        OpenLocalTradeDay();
        CloseExpiredVentures();
        RefundUnclaimedRepairs(expireOnly: true);
        CivicOpenDay();
        SitCourt();
        OpenDistrictWater();
        OpenNeighborhoodMarkets();
        OpenParcelApplications();
        OpenCareOffers();
        ReviewCompanyOrders();
        var t = Town;
        int day = tick / DayMinutes;
        for (int s = 0; s < ShopCount; s++)
        {
            if (CompanyStaffing)
            {
                RefreshShelfOffer(s);
                continue;
            }
            int slot = (1 - day % 2) * ShopCount + s;
            long unserved = day > 0 && t.ShortageDay[slot] == day - 1 ? t.ShortagePortions[slot] : 0;
            long order = t.AdaptiveHiring ? Math.Min(unserved, t.Backroom[s] - t.Reserved[s]) : 0;
            t.OpenOrders[s] = order;
            t.PostedPortions += order;
        }
        // Arriving exactly on time and opening the appointment are simultaneous. The
        // previously scheduled travel receipt determines location, independently of queue tie order.
        if (t.PlayerDay == day && t.PlayerArrivalTick == tick)
        {
            t.PlayerPlace = residents[t.PlayerFor - 1].Home;
            t.PlayerArrived = true;
        }
        Enqueue(ActionKind.TownCareStart, -1, checked(tick + DayMinutes));
        ScheduleCareBatch(0);
    }

    private void ScheduleCareBatch(int firstBlock)
    {
        // This continues the current appointment ahead of ordinary same-minute work.
        // A single transient entry preserves the old witness order and event IDs while
        // giving the frame pump a deadline check between groups of sixteen households.
        calendar.Enqueue(new ScheduledAction(ActionKind.TownCareBatch, firstBlock), (tick, -1L));
    }

    private void ApplyCareBatch(int firstBlock)
    {
        var t = Town;
        int day = tick / DayMinutes;
        int end = Math.Min(residents.Length, firstBlock + 8 * HouseholdsPerCareBatch);
        for (int block = firstBlock; block < end; block += 8)
        {
            int i = CaregiverInBlock(block);
            if (i + 1 >= residents.Length) break;
            if (!DueForCare(i, day)) continue;
            if (residents[i].Place != residents[i].Home || residents[i + 1].Place != residents[i].Home)
                throw new InvalidOperationException("The household is missing at its morning appointment.");
            bool neighborPresent = HandoffCare(i);
            if (!neighborPresent) TryContactCare(i);
            t.Activity[i + 1] = "receiving care";
            if (t.PlayerDay == day && t.PlayerFor == i + 1 && t.PlayerArrived && t.PlayerPlace == residents[i].Home)
            {
                t.PlayerHandoverDay = day;
                Emit(i, "care_covered", "I saw the player arrive to cover care at my home, so I could leave for work.");
                Emit(i + 1, "care_witness", "The player stayed with me so my relative could work.");
                t.LastPlayerHelp[i] = t.Memories[i][^1];
                t.LastPlayerHelp[i + 1] = t.Memories[i + 1][^1];
            }
            else if (!neighborPresent)
            {
                t.Activity[i] = "providing care";
                Emit(i, "care", $"I stayed home to care for resident {i + 2} this morning.");
                Emit(i + 1, "care_witness", $"Resident {i + 1} stayed home with me this morning.");
            }
        }
        DeliverDistrictWater(firstBlock, end);
        SocialMorning(firstBlock, end);
        if (end < residents.Length) ScheduleCareBatch(end);
        else FinishCareDispatch();
    }

    private void BeginDay(int i)
    {
        var t = Town;
        int day = tick / DayMinutes, shop = jobs[i].Shop;
        int role = HouseholdRole(i);
        bool receiving = role == 1 && DueForCare(i - 1, day);
        bool giving = IsCarer(i) && DueForCare(i, day);
        if ((receiving || giving) && tick % DayMinutes <= CareStart)
        {
            Enqueue(ActionKind.LeaveHome, i, day * DayMinutes + CareStart + 1);
            return;
        }
        if (CareMarket?.Coverage is not { Contacts: {} contacts } cover || cover.Day != day || !contacts.MorningVisitors.Contains(i + 1))
        {
            SettleCreativeDay(i);
            CivicHousingRest(i);
        }
        if (Sitting(i))
        {
            Enqueue(ActionKind.PaidCareFinish,i,day * DayMinutes + CareEnd);
            return;
        }
        if (receiving)
        {
            Enqueue(ActionKind.TownDependentReady, i, day * DayMinutes + CareEnd);
            return;
        }
        if (giving && !(t.PlayerHandoverDay == day && t.PlayerFor == i + 1) && !PaidHandoff(i+1))
        {
            NoteMissedShift(i);
            Enqueue(ActionKind.TownCareDone, i, day * DayMinutes + CareEnd);
            return;
        }

        if (TryCourtAppearance(i)) return;
        if (Division != null) ConsiderCoverage(i);
        if (BeginFamilyCare(i)) return;
        if (t.HeldWage[i] == 0 && ChooseNeedsActivity(i)) return;
        if (TryJusticeDuty(i) || TryResearchContract(i) || TryPartsOrder(i)) return;

        // General workers can take one short, paid local opening instead of doing
        // their usual shift. Care, growers and already promised shelf jobs stay occupied.
        if (Needs==null && Exchange!=null && TryShopTransfer(i)) return;
        if (TryLocalJob(i) || BeginFoodTrade(i) || TryDistrictRepair(i) || TryDistrictFreight(i) || TryParcelBuild(i) ||
            TryRoutedWaste(i) || TryCivicShift(i)) return;
        if (role is 2 or 5 or 6 or 7 && TakeOpeningShift(i)) return;
        if (TryHouseholdRepair(i)) return;
        bool retail = role is 0 or 4;
        if (t.HeldWage[i] == 0)
        {
            long units = retail ? Math.Min(24, UnfilledDemand(shop)) : 0;
            if (retail && units == 0)
            {
                Emit(i, "no_shift", "There was no funded shelf restocking order for me.");
                SpendFreeMorning(i);
                return;
            }
            if (!CanPay(i))
            {
                t.UnfundedShifts++;
                Emit(i, "no_wage_budget", "The employer could not fund this shift. I did not go to work.");
                SpendFreeMorning(i);
                return;
            }
            if (WithholdWorkshopShift(i)) return;
            ReserveShift(i, units);
            BookWorkshopShift(i);
        }
        if (retail)
            Emit(i, "retail_shift", $"I took the order for {t.AssignedUnits[i]} food portions at shop {shop}.");
        BeginTrip(i, residents[i].Work, ActionKind.ArriveWork, "I started the commute to my funded shift.");
    }

    private bool TakeOpeningShift(int worker)
    {
        var t = Town;
        if (!t.AdaptiveHiring || tick / DayMinutes == 0 || tick % DayMinutes < CareStart) return false;
        for (int offset = 0; offset < ShopCount; offset += 2)
        {
            int s = (jobs[worker].Shop + offset) % ShopCount;
            long units = Math.Min(24, Math.Min(t.OpenOrders[s], t.Backroom[s] - t.Reserved[s]));
            if (CompanyStaffing)
            {
                units = Math.Min(units, FundableShelfWork(s));
                if (units * GroceryPrice(s) < OpeningPay) continue;
                if (!AcceptCompanyShift(worker, s))
                {
                    Grocers![s].DeclinedOffers++;
                    continue;
                }
            }
            if (units <= 0 || shopCash[s] - t.ShopReservedPayroll[s] < OpeningPay) continue;
            t.OpenOrders[s] -= units;
            ReserveOpeningShift(worker, s, units);
            Emit(worker, "opening_shift", $"I took shop {s}'s paid opening shift for {units} portions after customers found empty shelves.");
            BeginTrip(worker, shops[s], ActionKind.ArriveWork, "I headed to the shop that offered me a short opening shift.");
            return true;
        }
        return false;
    }

    private void ReserveOpeningShift(int worker, int shop, long portions)
    {
        Town.Reserved[shop] += portions;
        Town.AssignedUnits[worker] = portions;
        Town.TemporaryShop[worker] = shop;
        Town.HeldWage[worker] = OpeningPay;
        Town.ShopReservedPayroll[shop] += OpeningPay;
    }

    private void SpendFreeMorning(int i)
    {
        residents[i] = residents[i] with { Hunger = Math.Min(100, residents[i].Hunger + 18) };
        StartShopping(i);
    }

    private void FinishTownShift(int i)
    {
        var t = Town;
        int temporary = t.TemporaryShop[i];
        int shop = temporary >= 0 ? temporary : jobs[i].Shop;
        int employer = jobs[i].Employer;
        long held = t.HeldWage[i];
        var foodOrder = Town.District?.FoodTrades?.Jobs.GetValueOrDefault(i);
        var later = LaterShift(i);
        long expected = later?.Gross ?? foodOrder?.Fee ?? (temporary >= 0 ? OpeningPay : Wage(i));
        long reserved = temporary >= 0 ? t.ShopReservedPayroll[shop] : t.ReservedPayroll[employer];
        int site = temporary >= 0 ? shops[shop] : residents[i].Work;
        if (held != expected || reserved < held || residents[i].Place != site)
            throw new InvalidOperationException("Only a present worker can settle their reserved wage.");
        OfferShoeRepair(i);
        long units = t.AssignedUnits[i];
        long backBefore = t.Backroom[shop], shelfBefore = shopStock[shop], firmBefore = employerCash[employer];
        if (units != 0)
        {
            if (site != shops[shop] || t.Backroom[shop] < units || t.Reserved[shop] < units)
                throw new InvalidOperationException("Retail shift has no reserved stock on site.");
            StockOrderLot(shop, i, units);
            TraceStocking(shop, i, units);
            t.Backroom[shop] -= units;
            t.Reserved[shop] -= units;
            shopStock[shop] += units;
            t.AssignedUnits[i] = 0;
            t.RestockUnits += units;
            t.RestockShifts++;
            Emit(i, "stock", $"I moved {units} portions from the backroom to shop {shop}'s shelves.");
        }
        else if (HouseholdRole(i) == 3)
        {
            int harvest = WaterForHarvest(i, foodOrder?.Portions ?? 16);
            if (foodOrder != null && harvest != foodOrder.Portions)
                throw new InvalidOperationException("A paid farm shift lacks the water reserved for its order.");
            if (harvest > 0) StoreHarvest(shop, employer, harvest);
            TraceHarvest(i, shop, employer, harvest);
            t.ProducedUnits += harvest;
            if (harvest > 0) Emit(i, "harvest", $"I harvested {harvest} food portions at the market garden for shop {shop}.");
            else Emit(i, "dry_garden", $"I reached my farm for shop {shop} but there was no irrigation water left.");
        }
        long walletBeforePay = residents[i].Cash;
        long wageReceipt = 0;
        if (temporary >= 0)
        {
            Job opening = jobs[i] with { DurationMinutes = OpeningShiftMinutes, WagePerHour = OpeningHourlyWage };
            PayShift(i, opening, shop);
            wageReceipt = residents[i].LastEventId;
            t.ShopWages += held;
            t.ShopReservedPayroll[shop] -= held;
            t.TemporaryShifts++;
            t.TemporaryUnits += units;
            t.TemporaryShop[i] = -1;
        }
        else
        {
            long receipt = later != null ? PayShift(i, jobs[i] with { DurationMinutes = later.Minutes },
                hungerCost: Math.Max(1, 31 * later.Minutes / jobs[i].DurationMinutes),
                fatigueCost: Math.Max(1, 24 * later.Minutes / jobs[i].DurationMinutes)) :
                PayShift(i, foodOrder == null ? jobs[i] : jobs[i] with { DurationMinutes = 60, WagePerHour = foodOrder.Fee });
            wageReceipt = receipt;
            RecordFinancedWage(i, employer, held, receipt);
            t.ReservedPayroll[employer] -= held;
        }
        if (Exchange!=null) ObserveExchangeWork(shop,i,units,held,wageReceipt);
        if (foodOrder != null) FinishFoodTrade(i, foodOrder);
        if (temporary < 0 && units == 0) PrepareShoeRepairs(i, held);
        CivicAfterWage(i, held);
        if (units > 0) RecordPickupStaff(i, shop, units);
        if (temporary >= 0) SettleLocalJob(i, shop, units, held, walletBeforePay, wageReceipt);
        t.HeldWage[i] = 0;
        if (later != null)
        {
            FinishLaterShift(i, later, wageReceipt, walletBeforePay, firmBefore, backBefore, shelfBefore);
            t.GroceryShop[i] = shop;
            VisitGrocer(i, null, morningAfterShift: later.Time.Morning);
            return;
        }
        if (temporary >= 0 && FinishCounterWork(i, shop, units, walletBeforePay, wageReceipt) is {} counterPayment)
        {
            VisitGrocer(i, null, counterPayment);
            return;
        }
        StartShopping(i);
    }

    private void StartShopping(int index)
    {
        var t = Town;
        if (OrderReturnShop(index) is int orderShop)
        {
            t.GroceryShop[index] = orderShop;
            BeginTrip(index, shops[orderShop], ActionKind.ArriveShop, "I am returning to the grocer where I left a food order.");
            return;
        }
        long evidence = t.LastStockoutReceipt[index];
        if (evidence > 0 && t.Memories[index].Any(e => e.Id == evidence && e.Kind == "purchase_missed"))
        {
            int previous = t.GroceryShop[index];
            int alternative = (previous + 2) % ShopCount;
            t.GroceryShop[index] = alternative;
            t.ChoiceEvidence[index] = evidence;
            t.ChangedGrocers++;
            Emit(index, "grocery_choice", $"I found shop {previous} empty (my receipt {evidence}), so I am trying shop {alternative}.");
        }
        ChooseNeighborhoodMarket(index);
        BeginTrip(index, shops[t.GroceryShop[index]], ActionKind.ArriveShop, "I headed to the grocery shop for food.");
    }

    partial void TownAccounting(ref long additionalSupply, ref long shopCashAdjustment, ref long civicCash, ref bool requireOriginalWorkload)
    {
        if (Town == null) return;
        additionalSupply = Town.ProducedUnits - Town.Backroom.Sum() - (Town.Supply?.AvailableAtMarket.Sum() ?? 0)
            - (Town.FoodPickup?.Consumed ?? 0) - (Law?.Taken ?? 0) - (Town.District?.Freight.OutstandingPortions ?? 0);
        shopCashAdjustment = Town.ShopOpeningCapital - Town.ShopWages - (Town.Supply?.Revenue ?? 0)
            - (Town.District?.FoodTrades?.Advanced ?? 0) - MarketFees + NetShopAdvances + VentureShopTransfers + NetGroceryOrderCredit;
        civicCash = (Town.Civic?.Treasury ?? 0) + (Law?.GuardEscrow ?? 0) + (HousingPlan?.Escrow ?? 0) + HouseholdRepairEscrow + CareEscrow + VentureCash + PrivateLenderCash;
        if (Town.Mayor is { } mayor)
        {
            civicCash += mayor.Treasury;
            shopCashAdjustment -= mayor.Wholesale + mayor.SalesTax;
        }
        requireOriginalWorkload = false;
    }

    public void VerifyTown()
    {
        var t = Town ?? throw new InvalidOperationException("The town is not enabled.");
        if (t.Mayor != null) { VerifyMayor(); VerifyInvariants(); return; }
        int n = residents.Length;
        if (t.Activity.Length != n || t.Destination.Length != n || t.NextDue.Length != n ||
            t.VisitsByResident.Length != n || t.LastViewedRotation.Length != n || t.Memories.Length != n ||
            t.LastPlayerHelp.Length != n || t.AssignedUnits.Length != n || t.HeldWage.Length != n || t.GroceryShop.Length != n ||
            t.ChoiceEvidence.Length != n || t.LastStockoutReceipt.Length != n ||
            t.Targets.Length != ShopCount || t.Reserved.Length != ShopCount || t.Backroom.Length != ShopCount ||
            t.ShortageDay.Length != 2 * ShopCount || t.ShortagePortions.Length != 2 * ShopCount ||
            t.OpenOrders.Length != ShopCount || t.ShopReservedPayroll.Length != ShopCount || t.TemporaryShop.Length != n ||
            t.ReservedPayroll.Length != EmployerCount || t.DetailBudget < 0 || t.DetailBudget > n ||
            t.ActiveIds.Length != t.DetailBudget || t.Details.Length != t.DetailBudget ||
            t.ActiveIds.Distinct().Count() != t.ActiveIds.Length || t.ActiveIds.Any(id => id < 1 || id > LastResidentId || IsDeceased(id)) ||
            t.FocusId is < 1 || t.FocusId > LastResidentId || t.RotationCursor < 0 || t.RotationCursor >= LastResidentId ||
            t.RotationMinutes < 1 || t.RotationMinutes > DayMinutes || t.Rotations < 1 ||
            t.PlayerFor < 0 || t.PlayerFor > n || t.PlayerPlace < 0 || t.PlayerPlace >= Roads.Size * Roads.Size)
            throw new InvalidDataException("Invalid town dimensions, attention cohort or player assignment.");
        long[] allocated = new long[ShopCount], wages = new long[EmployerCount], openingWages = new long[ShopCount];
        for (int i = 0; i < n; i++)
        {
            if (residents[i].Id != i + 1 || t.NextDue[i] < tick ||
                t.HeldWage[i] < 0 || t.AssignedUnits[i] < 0 ||
                t.GroceryShop[i] < 0 || t.GroceryShop[i] >= ShopCount ||
                t.TemporaryShop[i] < -1 || t.TemporaryShop[i] >= ShopCount ||
                t.Memories[i].Count > MemoryLimit || t.Memories[i].Any(e => e.ResidentId != i + 1 || e.Tick > tick) ||
                t.LastPlayerHelp[i] is CityEvent anchor && (anchor.ResidentId != i + 1 || anchor.Tick > tick ||
                    anchor.Kind is not ("care_covered" or "care_witness")) ||
                t.Destination[i] < -1 || t.Destination[i] >= Roads.Size * Roads.Size)
                throw new InvalidDataException("Resident schedule, local memory or reservation is inconsistent.");
            int temp = t.TemporaryShop[i];
            allocated[temp >= 0 ? temp : jobs[i].Shop] += t.AssignedUnits[i];
            if (temp >= 0) openingWages[temp] += t.HeldWage[i];
            else wages[jobs[i].Employer] += t.HeldWage[i];
        }
        if (!allocated.SequenceEqual(t.Reserved) || !wages.SequenceEqual(t.ReservedPayroll) ||
            !openingWages.SequenceEqual(t.ShopReservedPayroll) || shopCash.Where((v, i) => v < openingWages[i]).Any() ||
            t.TemporaryShifts * OpeningPay + (t.District?.Freight.WagesPaid ?? 0) != t.ShopWages || t.TemporaryUnits > t.PostedPortions ||
            t.Backroom.Where((v, i) => v < t.Reserved[i]).Any() ||
            employerCash.Where((v, i) => v < wages[i]).Any() || t.PlayerCare > t.PlayerCovers ||
            t.DetailVisits != t.VisitsByResident.Sum(v => (long)v) + (Families?.Children.Sum(c => (long)c.DetailVisits) ?? 0))
            throw new InvalidDataException("Unbalanced food, payroll, attendance or attention.");
        VerifyCitywide();
        VerifyDistrict();
        VerifyCounterWork();
        VerifyResidentNeeds();
        VerifyCreativeLife();
        VerifyJustice();
        VerifyResearchContracts();
        VerifyIndustry();
        VerifyParcels();
        VerifyInvariants();
    }
}
