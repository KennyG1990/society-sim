namespace Brickward.CombinedLoad;

public sealed partial class CitySimulation
{
    private const int CareStart = 400;
    private const int CareEnd = 720;
    private const int MemoryLimit = 12;
    public TownState Town { get; private set; } = null!;

    public void EnableTown(int detailBudget, int rotationMinutes = 5, bool adaptiveHiring = true)
    {
        if (tick != 0 || Town != null) throw new InvalidOperationException("Enable the town once at its founding.");
        if (detailBudget < 0 || detailBudget > residents.Length || rotationMinutes < 1 || rotationMinutes > DayMinutes)
            throw new ArgumentOutOfRangeException(nameof(detailBudget), "Invalid attention budget or rotation period.");
        int count = residents.Length;
        Town = new TownState {
            DetailBudget = detailBudget, RotationMinutes = rotationMinutes, PlayerPlace = shops[0],
            AdaptiveHiring = adaptiveHiring,
            VisitsByResident = new int[count], LastViewedRotation = new int[count],
            Activity = Enumerable.Repeat("at home", count).ToArray(),
            Destination = Enumerable.Repeat(-1, count).ToArray(), NextDue = jobs.Select(j => j.DepartureMinute).ToArray(),
            Memories = Enumerable.Range(0, count).Select(_ => new List<CityEvent>(MemoryLimit)).ToArray(),
            LastPlayerHelp = new CityEvent?[count],
            Backroom = new long[ShopCount], Reserved = new long[ShopCount], Targets = new int[ShopCount],
            AssignedUnits = new long[count], HeldWage = new long[count], ReservedPayroll = new long[EmployerCount],
            GroceryShop = jobs.Select(j => j.Shop).ToArray(), LastStockoutReceipt = new long[count],
            ChoiceEvidence = new long[count]
        };
        Town.ShortageDay = Enumerable.Repeat(-1, 2 * ShopCount).ToArray();
        Town.ShortagePortions = new long[2 * ShopCount];
        Town.OpenOrders = new long[ShopCount];
        Town.ShopReservedPayroll = new long[ShopCount];
        Town.TemporaryShop = Enumerable.Repeat(-1, count).ToArray();
        // Keep the benchmark's detailed histogram available to its own caller; the town uses bounded counters.
        metrics.Enabled = false;
        for (int i = 0; i < count; i++)
        {
            int shop = jobs[i].Shop;
            Town.Targets[shop] += 2;
            int role = HouseholdRole(i);
            if (role is 0 or 3 or 4)
                residents[i] = residents[i] with { Work = shops[shop] };
            if (role == 1)
            {
                int home = residents[i - 1].Home;
                residents[i] = residents[i] with { Home = home, Place = home };
            }
        }
        for (int s = 0; s < ShopCount; s++)
        {
            const int openingCash = 1800;
            employerCash[s % EmployerCount] -= openingCash;
            shopCash[s] += openingCash;
            Town.ShopOpeningCapital += openingCash;
            long displayStock = Math.Min(shopStock[s], Town.Targets[s] / 4);
            Town.Backroom[s] = shopStock[s] - displayStock;
            shopStock[s] = displayStock;
        }
        Enqueue(ActionKind.TownCareStart, -1, CareStart);
        RotateDetail();
    }

    // The original census alternates which side of the canal a resident lives on. Offset
    // household roles in alternate blocks so both banks have growers, stockers and carers.
    private static int HouseholdRole(int index) => (index % 8 + 8 - index / 8 % 2) % 8;
    private static int CaregiverInBlock(int block) => block + block / 8 % 2;
    private bool IsCarer(int index) => HouseholdRole(index) == 0 && index + 1 < residents.Length;
    private IEnumerable<int> CaregiverIndices()
    {
        for (int block = 0; block < residents.Length; block += 8)
        {
            int index = CaregiverInBlock(block);
            if (index + 1 < residents.Length) yield return index;
        }
    }
    private bool DueForCare(int index, int day) => (index / 8 + day) % 3 != 2 && FamilyCareRequired(index, day);
    private long UnfilledDemand(int shop) => Math.Min(Town.Backroom[shop] - Town.Reserved[shop],
        Math.Max(0, Town.Targets[shop] - shopStock[shop] - Town.Reserved[shop]));

    public CareOffer[] CareOffers()
    {
        TownState t = Town ?? throw new InvalidOperationException("Enable the town first.");
        int day = tick / DayMinutes, start = checked(day * DayMinutes + CareStart);
        if (tick >= start || t.PlayerDay == day) return [];
        var available = new List<CareOffer>();
        var travelTimes = new Dictionary<int, int>();
        foreach (int i in CaregiverIndices())
        {
            int shop = jobs[i].Shop;
            if (DueForCare(i, day) && UnfilledDemand(shop) > 0 && CanPay(i) &&
                residents[i].Place == residents[i].Home)
            {
                // One permanent bridge connects both sides. Even the longest simple route via
                // that bridge has at most three board widths of edges with cost at most three.
                if (start - tick < 9 * (Roads.Size - 1))
                {
                    int home = residents[i].Home;
                    if (!travelTimes.TryGetValue(home, out int travel))
                        travelTimes.Add(home, travel = roads.Find(t.PlayerPlace, home));
                    if (travel > start - tick) continue;
                }
                available.Add(new(i + 1, i + 2, day, start, day * DayMinutes + CareEnd,
                    shop, shopStock[shop], t.Targets[shop]));
            }
        }
        return available.ToArray();
    }

    public void CoverCare(int caregiverId)
    {
        TownState t = Town ?? throw new InvalidOperationException("Enable the town first.");
        if (caregiverId < 1 || caregiverId > residents.Length) throw new ArgumentOutOfRangeException(nameof(caregiverId));
        int i = caregiverId - 1, day = tick / DayMinutes;
        int start = checked(day * DayMinutes + CareStart);
        if (!IsCarer(i) || !DueForCare(i, day) || t.PlayerDay == day || tick >= start ||
            residents[i].Place != residents[i].Home || UnfilledDemand(jobs[i].Shop) <= 0 || !CanPay(i))
            throw new InvalidOperationException("This care shift is unavailable.");
        int home = residents[i].Home;
        int travel = roads.Find(t.PlayerPlace, home);
        if (travel > start - tick) throw new InvalidOperationException("Too late to reach this household for care.");
        // Accept both appointments now, so another worker cannot take the same units or payroll.
        ReserveShift(i, Math.Min(24, UnfilledDemand(jobs[i].Shop)));
        t.PlayerFor = caregiverId;
        t.PlayerDay = day;
        t.PlayerArrived = false;
        t.PlayerArrivalTick = tick + travel;
        t.PlayerCovers++;
        Enqueue(ActionKind.TownPlayerArrival, i, tick + travel);
        Enqueue(ActionKind.TownPlayerCareDone, i, day * DayMinutes + CareEnd);
    }

    public void FocusResident(int? residentId)
    {
        if (Town == null) throw new InvalidOperationException("Enable the town first.");
        if (residentId is < 1 || residentId > LastResidentId || residentId.HasValue && IsDeceased(residentId.Value)) throw new ArgumentOutOfRangeException(nameof(residentId));
        Town.FocusId = residentId;
    }

    private void RotateDetail()
    {
        TownState t = Town;
        t.Rotations++;
        var ids = new int[t.DetailBudget];
        int written = 0;
        // With one slot, alternate focus and background to keep everyone reachable.
        if (t.FocusId.HasValue && (ids.Length >= 2 || ids.Length == 1 && t.Rotations % 2 == 0))
            ids[written++] = t.FocusId.Value;
        bool pinned = written > 0;
        while (written < ids.Length)
        {
            int id = t.RotationCursor + 1;
            t.RotationCursor = id % LastResidentId;
            if (IsDeceased(id)) continue;
            if (!pinned || id != t.FocusId) ids[written++] = id;
        }
        var details = new TownDetail[ids.Length];
        for (int n = 0; n < ids.Length; n++)
        {
            if (BornResident(ids[n]) is {} child)
            {
                child.DetailVisits++;
                details[n] = new(child.Id, ChildActivity(child), "Accompanied by a parent.", 0, tick);
                continue;
            }
            int i = ids[n] - 1;
            t.VisitsByResident[i]++;
            t.LastViewedRotation[i] = t.Rotations;
            details[n] = MaterializeResident(i);
        }
        t.DetailVisits += ids.Length;
        t.Details = details;
        t.ActiveIds = ids;
        Enqueue(ActionKind.TownRotate, -1, checked(tick + t.RotationMinutes));
    }

    private TownDetail MaterializeResident(int i)
    {
        var t = Town;
        List<CityEvent> own = t.Memories[i];
        CityEvent prior = own.LastOrDefault();
        if (t.Activity[i] is CaringForInfant or CaringForToddler or HomeCoverage && ChildOf(i + 1)?.Active is {} care)
            return new(i + 1, t.Activity[i], care.Began.Summary, care.Began.Id, tick);
        if (t.Activity[i] == MakingSupper && Kitchens?.Kitchens.GetValueOrDefault(SupperGuardian(i))?.Preparing is {} meal)
            return new(i + 1, MakingSupper, meal.Note.Summary, meal.Note.Id, tick);
        if (t.Activity[i] is GoingToRepairHome or RepairingHome && ActiveHouseholdRepair(i) is {} service)
            return new(i + 1, t.Activity[i], service.Booking!.Value.Summary, service.Booking.Value.Id, tick);
        if (t.Activity[i] == "going shopping" && own.Count >= 2 && own[^2].Kind == "grocery_choice")
            prior = own[^2];
        else if (t.Activity[i] == WaitingForShop && t.District?.ClosureWait?.Bookings.TryGetValue(i + 1, out var wait) == true)
            prior = wait.Decision;
        else if (t.Activity[i] is "providing care" or "receiving care")
        {
            string kind = t.Activity[i] == "providing care" ? "care" : "care_witness";
            prior = own.LastOrDefault(e => e.Kind == kind && e.Tick / DayMinutes == tick / DayMinutes);
        }
        else if (t.Activity[i] == NeighborCare && CareMarket?.Bookings.GetValueOrDefault(i + 1)?.Route != null)
            prior = own.LastOrDefault(e => e.Kind == "childcare_handoff" && e.Tick / DayMinutes == tick / DayMinutes);
        else if (prior.Kind != "commute") prior = default;
        string intention = t.Activity[i] switch {
            "going to work" or "working" => "I am on my scheduled shift.",
            "visiting a family for care" => "A family I know asked me to come watch their child.",
            "returning from a care visit" => "I am returning home after the care arrangement fell through.",
            NeighborCare when prior.Kind == "childcare_handoff" => "I am looking after the child whose guardian hired me.",
            "providing care" when CareMarket?.Customers.GetValueOrDefault(i + 1) is { Sitter: > 0 } waiting &&
                CareMarket.Bookings[waiting.Sitter].Route != null => "I am looking after my child until the sitter gets here.",
            "providing care" => "I am staying with the person in my care until midday.",
            "receiving care" => "I need help at home this morning.",
            "going shopping" when prior.Kind == "grocery_choice" => prior.Summary,
            "going shopping" => "I am going to the grocer for food.",
            WaitingForShop when prior.Kind == "grocery_wait" => prior.Summary,
            "going home" => "I am returning home.",
            "going to the plaza" => "I booked a place at the district gathering.",
            "at the plaza" => "I am spending the evening at the district gathering.",
            "returning from the plaza" => "I am heading home from the gathering.",
            _ when Town.District?.Needs?.VisitFor(i) is { } visit => VisitReason(visit),
            _ when prior.Id > 0 => "I have come home after shopping.",
            _ => residents[i].Hunger >= 55 ? "I want a meal." : "I have time at home before my next appointment."
        };
        return new(i + 1, t.Activity[i], intention, prior.Id, tick);
    }

    partial void ScheduledTown(ActionKind kind, int index, int dueTick)
    {
        var t = Town;
        if (t == null || index < 0 || kind is ActionKind.ChildPracticeFinish or ActionKind.TownPlayerArrival or ActionKind.TownPlayerCareDone) return;
        if (t.Mayor != null) return;
        StartDutyClock(kind, index);
        (string activity, int destination) = kind switch {
            ActionKind.JusticeDutyArrive or ActionKind.JusticeDutyFinish or ActionKind.JusticeAppear or ActionKind.JusticeRelease => JusticeSchedule(kind.ToString()),
            ActionKind.CommunityArrive or ActionKind.CommunityFinish => NeedsSchedule(kind.ToString(), index),
            ActionKind.HouseholdRepairSite or ActionKind.HouseholdRepairFinish => HouseholdRepairSchedule(kind.ToString(), index),
            ActionKind.ParcelSite or ActionKind.ParcelFinish => ParcelSchedule(kind.ToString(), index),
            ActionKind.WastePickup or ActionKind.WasteDepot => WasteSchedule(kind.ToString(), index),
            ActionKind.DistrictPickup or ActionKind.DistrictDropoff => FreightSchedule(kind.ToString(), index),
            ActionKind.TownPlazaDecide or ActionKind.TownPlazaArrive or ActionKind.TownPlazaFinish or
                ActionKind.TownPlazaHome => CultureSchedule(kind, index),
            ActionKind.ArriveWork => ("going to work", t.TemporaryShop[index] >= 0 ?
                shops[t.TemporaryShop[index]] : residents[index].Work),
            ActionKind.FinishShift => ("working", -1),
            ActionKind.ArriveShop => ("going shopping", shops[t.GroceryShop[index]]),
            ActionKind.PeerCounterFinish => (PeerCounterActivity,-1),
            ActionKind.RestockWaitFinish => (WaitingForStock,-1),
            ActionKind.TownGroceryRetry => (WaitingForShop, -1),
            ActionKind.ArriveHome => ("going home", residents[index].Home),
            ActionKind.TownCareDone => ("providing care", -1),
            ActionKind.CareVisitArrive or ActionKind.CareVisitReturn => CareJourneySchedule(kind, index),
            ActionKind.FamilyLessonFinish => (TeachingChild, -1),
            ActionKind.FinishInfantCare => (CareActivity(index), -1),
            ActionKind.FamilySupperFinish => (MakingSupper, -1),
            ActionKind.PaidCareFinish => (NeighborCare,-1),
            ActionKind.TownDependentReady => ("receiving care", -1),
            ActionKind.LeaveHome when tick % DayMinutes == CareStart => (t.Activity[index], -1),
            _ => ("at home", -1)
        };
        t.Activity[index] = activity;
        t.Destination[index] = destination;
        t.NextDue[index] = dueTick;
        if (ChildLearning != null && activity == "at home" && kind is (ActionKind.TownPlazaDecide or ActionKind.LeaveHome) &&
            ChildOf(index+1) is {} pupil && pupil.With == index+1)
            TryPracticeAtHome(pupil, tick / DayMinutes);
    }

    partial void ObserveTown(CityEvent receipt, ref bool retainBatch)
    {
        if (Town == null) return;
        retainBatch = false;
        int i = receipt.ResidentId - 1;
        var own = Town.Memories[i];
        // The creative profile retains its own latest work. Keep ordinary work and grocery recall capacity stable.
        if (receipt.Kind == "counter_declined" && CounterWork?.OffDuty is {} hours)
            hours.LastDecline[receipt.ResidentId] = receipt;
        else if (!KeepLawMemory(receipt) && !IsHouseholdMemory(receipt.Kind) && receipt.Kind != "creative_work")
        {
            if (own.Count == MemoryLimit) own.RemoveAt(0);
            own.Add(receipt);
        }
        if (Division != null && receipt.Kind == "wage") NoteCoverageWage(i,receipt);
        ObserveFoodTrail(receipt);
        CivicObserve(receipt);
        if (Town.LastViewedRotation[i] != Town.Rotations)
        {
            Town.OffscreenEvents[receipt.Kind] = Town.OffscreenEvents.GetValueOrDefault(receipt.Kind) + 1;
            Town.OffscreenExamples.TryAdd(receipt.Kind, receipt);
        }
        if (receipt.Kind is "purchase" or "purchase_missed")
            Town.LastStockoutReceipt[i] = receipt.Kind == "purchase_missed" && shopStock[Town.GroceryShop[i]] == 0 ? receipt.Id : 0;
        if (receipt.Kind == "purchase_missed")
        {
            int shop = Town.GroceryShop[i];
            int price = 180 + shop * 7 % 90;
            if (shopStock[shop] == 0 && residents[i].Cash >= price)
            {
                int day = tick / DayMinutes;
                int slot = (day % 2) * ShopCount + shop;
                if (Town.ShortageDay[slot] != day)
                {
                    Town.ShortageDay[slot] = day;
                    Town.ShortagePortions[slot] = 0;
                }
                long affordableOrder = Math.Min(1 + residents[i].Hunger / 40, residents[i].Cash / price);
                Town.ShortagePortions[slot] += affordableOrder;
                if (Applications != null)
                    ObserveGrocerMiss(shop, receipt, residents[i].Cash, residents[i].Hunger, affordableOrder);
            }
        }
    }
}
