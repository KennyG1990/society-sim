namespace Brickward.CombinedLoad;

public sealed record ShopLoss(int Actor, int Shop, int Tick, long ShelfBefore, long ShelfAfter,
    long Wallet, int HungerBefore, int HungerAfter, long Receipt);
public sealed record ClerkReport(int Clerk, int Shop, int Tick, long LossReceipt, long Observation, long Filing);
public sealed record CourtDecision(int Subject, int Tick, long LossReceipt, int Clerk, long ClerkReceipt, int Officer, long OfficerReceipt, string Outcome);
public sealed record PropertyIncident(int Actor, int Shop, int Tick, long Receipt, string Property, int Asset, ShopLoss? Stock);
public sealed class ShopCase
{
    public required PropertyIncident Loss { get; init; }
    public required ClerkReport Report { get; init; }
    public CourtDecision? EarlierCaution { get; init; }
    public int Officer { get; set; }
    public int Filed { get; set; } = -1;
    public long OfficerReceipt { get; set; }
    public CourtDecision? Decision { get; set; }
    public int Until { get; set; } = -1;
    public int Guard { get; set; }
    public int Appeared { get; set; } = -1;
    public int Notified { get; set; } = -1;
    public int Admitted { get; set; } = -1;
    public int Released { get; set; } = -1;
}

public sealed class TownJustice
{
    public int Enabled { get; set; }
    public bool Reporting { get; set; } = true;
    public int Station { get; set; }
    public int Officer { get; set; }
    public int Guard { get; set; }
    public long Taken { get; set; }
    public long Statements { get; set; }
    public long Filed { get; set; }
    public long Cautions { get; set; }
    public long Orders { get; set; }
    public long Admissions { get; set; }
    public long Releases { get; set; }
    public int LastFiledShift { get; set; } = -1;
    public long OfficerPay { get; set; }
    public long GuardPay { get; set; }
    public long GuardEscrow { get; set; }
    public int GuardHearingDay { get; set; } = -1;
    public int GuardFundedDay { get; set; } = -1;
    public long[] Missing { get; set; } = [];
    public SortedDictionary<int, int> Requests { get; set; } = [];
    public SortedDictionary<int, ShopCase> Cases { get; set; } = [];
    public Dictionary<int, CourtDecision> CautionBook { get; set; } = [];
    public Dictionary<int, Dictionary<string, CityEvent>> Personal { get; set; } = [];
    public ShopLoss? FirstUnreported { get; set; }
    public ShopLoss? FirstLoss { get; set; }
    public ResearchContracts? Research { get; set; }
}

public sealed partial class CitySimulation
{
    private const string Patrol = "station patrol", Guard = "custody guard";
    private TownJustice? Law => Town?.District?.Justice;

    public void EnableInstitutions()
    {
        if (Law != null) return;
        if (hasPartialAdvance || Town?.District?.Housing?.Infill?.MixedSites != true)
            throw new ArgumentException("Institutions require a settled mixed town.");
        if (Needs == null) SetResidentNeeds("standard");
        int[] staff = Enumerable.Range(0, residents.Length).Where(i => HouseholdRole(i) is 2 or 5 or 7 &&
            Needs!.People[i].StaffWard < 0 && Needs.People[i].ShiftLimit >= jobs[i].DurationMinutes)
            .Select(i => i + 1).Take(2).ToArray();
        int station = staff.Length > 0 ? residents[staff[0]-1].Work : Town.Culture!.Venue[0];
        Town.District.Justice = new TownJustice { Enabled = tick, Station = station,
            Officer = staff.ElementAtOrDefault(0), Guard = staff.ElementAtOrDefault(1), Missing = new long[ShopCount] };
        OrderInstitutionAppointments();
        EnableHouseholdHistory();
        EnableFreightVehicles();
        EnableResearchContracts();
    }

    internal void OrderInstitutionAppointments()
    {
        // Two eligible witnesses can share a meeting. Use the same resident order after a reload.
        if (Law != null && Needs is {} needs) needs.Visits = new SortedDictionary<int, CommunityVisit>(needs.Visits);
    }

    public void SetReporting(string setting)
    {
        if (Law == null || setting is not ("on" or "off"))
            throw new ArgumentException("Choose clerk reporting on or off in an institutional town.");
        Law.Reporting = setting == "on";
    }

    public void RequestStock(int id, int shop)
    {
        int i = ResidentIndex(id);
        if (Law == null || (uint)shop >= ShopCount || InCustody(i) || !Law.Requests.TryAdd(id, shop))
            throw new ArgumentException("A free resident can request one shop action at a time.");
    }

    private bool InCustody(int i) => Law?.Cases.GetValueOrDefault(i+1) is { Admitted: >= 0, Released: -1 };
    private bool RequestedShopLoss(int i, int shop)
    {
        if (Law == null || !Law.Requests.TryGetValue(i+1, out var target) || target != shop) return false;
        Law.Requests.Remove(i+1);
        return TakePortion(i, shop);
    }

    private void ConsiderShopLoss(int i, int shop)
    {
        if (Law == null || residents[i].Hunger < 55 || residents[i].Cash >= GroceryPrice(shop) ||
            DailyDraw(i, 0, 1087) >= 35) return;
        TakePortion(i, shop);
    }

    private bool KeepLawMemory(CityEvent e)
    {
        if (!e.Kind.StartsWith("justice_", StringComparison.Ordinal) || Law is not {} j) return false;
        if (!j.Personal.TryGetValue(e.ResidentId, out var own)) j.Personal.Add(e.ResidentId, own = []);
        own[e.Kind] = e;
        return true;
    }

    private long NoteLaw(int i, string kind, string reason)
    {
        Emit(i, "justice_" + kind, reason);
        return residents[i].LastEventId;
    }

    private bool TakePortion(int i, int shop)
    {
        var j = Law!;
        int id = i + 1, place = shops[shop];
        var p = residents[i];
        if (p.Place != place || Town.HeldWage[i] != 0 || InCustody(i) || ShopClosedForWaste(shop) || shopStock[shop] < 1) return false;
        long before = shopStock[shop]--;
        RemoveOrderTheft(shop, before - 1);
        residents[i] = p with { Hunger = Math.Max(0, p.Hunger - GroceryMealRelief) };
        Ate(id, 1, "unpaid shelf portion");
        long entry = NoteLaw(i, "stock", $"I took and ate one unpaid portion at shop {shop}.");
        var loss = new ShopLoss(id, shop, tick, before, before-1, p.Cash, p.Hunger, residents[i].Hunger, entry);
        TraceUnpaidPortion(loss,j.Personal[id]["justice_stock"]);
        j.FirstLoss ??= loss;
        j.Taken++;
        j.Missing[shop]++;
        Town.Civic!.Districts[DistrictOfTile(place)].RefuseGenerated++;
        OrderReplacement(shop, 1);

        WitnessProperty(new(id, shop, tick, entry, "portion", shop, loss));
        return true;
    }

    private void WitnessVehicleLoss(int actorIndex, int shop, int vehicleId, long receiptId) =>
        WitnessProperty(new(actorIndex + 1, shop, tick, receiptId, "vehicle", vehicleId, null));

    private void WitnessProperty(PropertyIncident incident)
    {
        var j = Law!;
        int id = incident.Actor, shop = incident.Shop, place = shops[shop];
        int witness = FoundersAt(place).FirstOrDefault(other => other != id &&
            Town.Activity[other-1] == "working" && Town.HeldWage[other-1] > 0 && Town.AssignedUnits[other-1] > 0 &&
            (Town.TemporaryShop[other-1] >= 0 ? Town.TemporaryShop[other-1] : jobs[other-1].Shop) == shop);
        if (witness == 0) { j.FirstUnreported ??= incident.Stock; return; }
        string item = incident.Property == "vehicle" ? $"cart {incident.Asset}" : "a portion without paying";
        long observed = NoteLaw(witness-1, "observed", $"On my paid shift at shop {shop}, I saw resident {id} take {item}.");
        if (!j.Reporting) { j.FirstUnreported ??= incident.Stock; return; }
        long filing = NoteLaw(witness-1, "statement", $"I reported the loss at shop {shop} that I saw during my shift. I identified resident {id}.");
        j.Statements++;
        var prior = j.Cases.GetValueOrDefault(id);
        if (prior != null && (prior.Decision == null || prior.Until > tick || prior.Decision.Tick >= tick)) return;
        var caution = j.CautionBook.GetValueOrDefault(id);
        j.Cases[id] = new ShopCase { Loss = incident, Report = new(witness, shop, tick, incident.Receipt, observed, filing), EarlierCaution = caution };
    }

    private bool TryJusticeDuty(int i)
    {
        if (Law is not {} j || i+1 != j.Officer && i+1 != j.Guard || Town.HeldWage[i] != 0 ||
            Town.Civic!.Orders[i] != null || InCustody(i) || !(Needs!.Supported || CanReach(i, j.Station))) return false;
        long fee = Wage(i);
        var c = Town.Civic;
        if (i+1 == j.Guard && GuardBooking(i))
        {
            c.Treasury += j.GuardEscrow;
            j.GuardEscrow = 0;
            j.GuardFundedDay = tick / DayMinutes;
        }
        if (fee <= 0 || FreeMunicipalCash() < fee) return false;
        string duty = i+1 == j.Officer ? Patrol : Guard;
        c.Treasury -= fee;
        c.ContractsPaid += fee;
        employerCash[jobs[i].Employer] += fee;
        ReserveShift(i, 0);
        c.Orders[i] = new(DistrictOfTile(j.Station), duty, 1, tick, fee);
        BeginTrip(i, j.Station, ActionKind.JusticeDutyArrive, $"I took the funded {duty} shift.");
        return true;
    }

    private bool OnDuty(int i, string service) => Law is {} j && i >= 0 && i < residents.Length &&
        i+1 == (service == Patrol ? j.Officer : j.Guard) && Town.Civic!.Orders[i]?.Service == service &&
        Town.HeldWage[i] == Wage(i) && residents[i].Place == j.Station && Town.Activity[i] == "on station duty";

    public bool SubmitCase(int officer, int subject)
    {
        if (Law is not {} j || !OnDuty(ResidentIndex(officer), Patrol) || !j.Cases.TryGetValue(subject, out var c) ||
            c.Filed >= 0 || subject == officer || c.Report.Clerk == officer ||
            j.LastFiledShift == Town.Civic!.Orders[officer-1]!.AwardTick) return false;
        j.LastFiledShift = Town.Civic!.Orders[officer-1]!.AwardTick;
        c.OfficerReceipt = NoteLaw(officer-1, "case_filed", $"At the station I submitted clerk {c.Report.Clerk}'s statement about resident {subject}, shop {c.Loss.Shop}. I know this from their report.");
        c.Filed = tick;
        c.Officer = officer;
        j.Filed++;
        if (c.EarlierCaution != null && j.Guard > 0)
        {
            j.GuardHearingDay = tick / DayMinutes + (tick % DayMinutes >= CareStart ? 1 : 0);
            FundGuardDuty();
        }
        return true;
    }

    private bool GuardBooking(int i) => Law is {} j && i+1 == j.Guard && j.GuardHearingDay == tick / DayMinutes &&
        j.GuardFundedDay != j.GuardHearingDay && j.GuardEscrow == Wage(i);

    private void FundGuardDuty()
    {
        if (Law is not {} j || j.Guard <= 0 || j.GuardHearingDay < 0) return;
        if (tick / DayMinutes > j.GuardHearingDay || tick / DayMinutes == j.GuardHearingDay && tick % DayMinutes >= CareStart + 480)
        {
            Town.Civic!.Treasury += j.GuardEscrow;
            j.GuardEscrow = 0;
            j.GuardHearingDay = -1;
            return;
        }
        if (j.GuardFundedDay == j.GuardHearingDay) return;
        long reserve = Math.Min(Wage(j.Guard - 1) - j.GuardEscrow, Math.Max(0, FreeMunicipalCash()));
        Town.Civic!.Treasury -= reserve;
        j.GuardEscrow += reserve;
    }

    private void SitCourt()
    {
        if (Law is not {} j) return;
        foreach (var c in j.Cases.Values)
        {
            if (c.Filed < 0 || c.Filed >= tick || c.Decision != null) continue;
            bool repeat = c.EarlierCaution != null;
            c.Decision = new(c.Loss.Actor, tick, c.Loss.Receipt, c.Report.Clerk, c.Report.Filing, c.Officer, c.OfficerReceipt, repeat ? "order" : "caution");
            if (repeat) { j.Orders++; c.Until = checked(tick + 8 * 60); }
            else { j.Cautions++; j.CautionBook.Add(c.Loss.Actor, c.Decision); }
        }
    }

    private bool TryCourtAppearance(int i)
    {
        if (Law?.Cases.GetValueOrDefault(i+1) is not { Decision: {} decision } c ||
            residents[i].Place != residents[i].Home || Town.HeldWage[i] != 0 ||
            (Town.Activity[i] is "providing care" or "receiving care")) return false;
        if (c.Notified < 0)
        {
            NoteLaw(i, "notice", decision.Outcome == "caution" ? "I received the court's written caution at home." :
                $"A notice addressed to me reached home. The order ends at minute {c.Until}.");
            c.Notified = tick;
        }
        if (decision.Outcome != "order" || c.Appeared >= 0 || tick >= c.Until || c.Admitted >= 0) return false;
        c.Appeared = tick;
        BeginTrip(i, Law.Station, ActionKind.JusticeAppear, "I am going to the municipal station in response to the order.");
        return true;
    }

    private bool Admit(int guard, int subject)
    {
        if (Law is not {} j || guard <= 0 || !OnDuty(guard-1, Guard) || guard == subject ||
            !j.Cases.TryGetValue(subject, out var c) || c.Decision?.Outcome != "order" ||
            c.Admitted >= 0 || tick >= c.Until || residents[subject-1].Place != j.Station ||
            Town.Activity[subject-1] != "reporting to station" || Town.HeldWage[subject-1] != 0) return false;
        c.Guard = guard;
        c.Admitted = tick;
        j.Admissions++;
        NoteLaw(guard-1, "intake", $"I received resident {subject} under the active court order at our station.");
        NoteLaw(subject-1, "custody", $"Guard {guard} received me. My release is due at minute {c.Until}.");
        Enqueue(ActionKind.JusticeRelease, subject-1, c.Until);
        return true;
    }

    private (string, int) JusticeSchedule(string kind)
    {
        int station = Law?.Station ?? throw new InvalidDataException("A civic appointment needs its station.");
        return kind switch {
            "JusticeDutyArrive" => ("travelling to station duty", station),
            "JusticeDutyFinish" => ("on station duty", -1),
            "JusticeAppear" => ("reporting to station", station),
            "JusticeRelease" => ("in custody", -1),
            _ => throw new InvalidDataException("Invalid justice appointment.") };
    }

    private bool RunJustice(ScheduledAction a)
    {
        if (a.Kind is not (ActionKind.JusticeDutyArrive or ActionKind.JusticeDutyFinish or ActionKind.JusticeAppear or ActionKind.JusticeRelease)) return false;
        var j = Law ?? throw new InvalidDataException("Missing justice service.");
        int i = a.Index, id = i+1;
        switch (a.Kind)
        {
            case ActionKind.JusticeDutyArrive:
                EndTrip(i, j.Station, "I reached the municipal station.");
                Enqueue(ActionKind.JusticeDutyFinish, i, tick + jobs[i].DurationMinutes);
                break;
            case ActionKind.JusticeDutyFinish:
                if (Town.Civic!.Orders[i]?.Service == Patrol)
                {
                    var next = j.Cases.Values.Where(c => c.Filed < 0 && c.Loss.Actor != id && c.Report.Clerk != id)
                        .MinBy(c => c.Report.Filing);
                    if (next != null) SubmitCase(id, next.Loss.Actor);
                }
                PayShift(i, jobs[i], worksite: j.Station);
                long wage = Town.HeldWage[i];
                Town.ReservedPayroll[jobs[i].Employer] -= wage;
                CivicAfterWage(i, wage);
                Town.HeldWage[i] = 0;
                StartShopping(i);
                break;
            case ActionKind.JusticeAppear:
                EndTrip(i, j.Station, "I reached the station to present my order.");
                if (!Admit(j.Guard, id)) StartShopping(i);
                break;
            case ActionKind.JusticeRelease:
                var file = j.Cases[id];
                if (file.Admitted < 0 || file.Released >= 0 || tick != file.Until || residents[i].Place != j.Station)
                    throw new InvalidDataException("Custody release disagrees with the order.");
                file.Released = tick;
                j.Releases++;
                NoteLaw(i, "release", "My order expired. I left custody at the scheduled minute.");
                StartShopping(i);
                break;
        }
        return true;
    }

    private void FinishJusticeDuty(int i, CivicOrder order)
    {
        if (!OnDuty(i, order.Service)) throw new InvalidOperationException("Unstaffed justice shift cannot be settled.");
        if (order.Service == Patrol) Law!.OfficerPay += order.Fee; else Law!.GuardPay += order.Fee;
    }

    private void CheckJusticeReservation(int i, CivicOrder order)
    {
        if (Law is not {} j || i+1 != (order.Service == Patrol ? j.Officer : j.Guard) || order.District != DistrictOfTile(j.Station) ||
            Town.Activity[i] is not ("travelling to station duty" or "on station duty") ||
            Town.HeldWage[i] != order.Fee || order.Fee != Wage(i) || order.Units != 1 || order.AwardTick > tick ||
            Town.AssignedUnits[i] != 0 || Town.TemporaryShop[i] >= 0 ||
            Town.Activity[i] == "on station duty" && residents[i].Place != j.Station)
            throw new InvalidDataException("Invalid funded civic shift.");
    }

    public object? JusticeReport() => Law is {} j ? new { j.Enabled, j.Station, j.Officer, j.Guard, j.Reporting,
        j.Taken, j.Statements, j.Filed, j.Cautions, j.Orders, j.Admissions, j.Releases, j.OfficerPay, j.GuardPay,
        j.FirstLoss, j.FirstUnreported, j.GuardEscrow, cases = j.Cases.Values,
        caseStates = j.Cases.ToDictionary(x => x.Key, x => x.Value switch {
            { Released: >= 0 } => "released", { Admitted: >= 0 } => "in custody",
            { Decision.Outcome: "order" } c => tick >= c.Until ? "expired unserved" : "ordered",
            { Decision.Outcome: "caution" } => "cautioned", { Filed: >= 0 } => "filed", _ => "reported" }) } : null;

    private void CheckJusticeAppointment(string kind, int i, int due)
    {
        bool stationJob = Town.Civic?.Orders[i]?.Service is Patrol or Guard;
        if (stationJob != (kind is "JusticeDutyArrive" or "JusticeDutyFinish"))
            throw new InvalidDataException("Station duty and resident appointment disagree.");
        if (kind == "JusticeAppear" && (Law?.Cases.GetValueOrDefault(i+1) is not { Decision.Outcome: "order", Appeared: >= 0, Admitted: -1 } ||
            residents[i].Place != residents[i].Home || Town.HeldWage[i] != 0))
            throw new InvalidDataException("A station visit needs the resident's own outstanding order.");
        if (kind == "JusticeRelease" && (!InCustody(i) || Law!.Cases[i+1].Until != due || residents[i].Place != Law.Station ||
            Town.HeldWage[i] != 0))
            throw new InvalidDataException("Custody release appointment disagrees with the subject and order.");
    }

    private void VerifyJustice()
    {
        if (Law is not {} j) return;
        if (j.Enabled < 0 || j.Enabled > tick || (uint)j.Station >= MapSize * MapSize ||
            j.Officer < 0 || j.Guard < 0 || j.Officer > residents.Length || j.Guard > residents.Length ||
            j.Guard > 0 && j.Guard == j.Officer || j.Missing.Length != ShopCount || j.Missing.Any(x => x < 0) ||
            j.Missing.Sum() != j.Taken || j.Taken + (Fleet?.Carts.Values.Count(x => x.Loss != null) ?? 0) < j.Statements ||
            j.Statements < j.Filed || j.Cautions + j.Orders > j.Filed ||
            j.Releases > j.Admissions || j.Admissions > j.Orders || j.OfficerPay < 0 || j.GuardPay < 0 ||
            j.GuardEscrow < 0 || (j.Guard > 0 ? j.GuardEscrow > Wage(j.Guard-1) : j.GuardEscrow != 0) ||
            Town.Social?.History == null || j.Research == null || Town.District?.Freight.Vehicles == null || Needs == null)
            throw new InvalidDataException("Invalid justice accounts.");
        bool Person(int id) => id >= 1 && id <= residents.Length;
        bool Loss(ShopLoss l) => Person(l.Actor) && (uint)l.Shop < ShopCount && l.Tick >= j.Enabled && l.Tick <= tick &&
            l.ShelfBefore > 0 && l.ShelfAfter == l.ShelfBefore - 1 && l.Wallet >= 0 && l.HungerBefore is >= 0 and <= 100 &&
            l.HungerAfter == Math.Max(0, l.HungerBefore-GroceryMealRelief) && l.Receipt > 0 && l.Receipt <= residents[l.Actor-1].LastEventId;
        if (j.FirstLoss != null && !Loss(j.FirstLoss) || j.FirstUnreported != null && !Loss(j.FirstUnreported) ||
            (j.FirstLoss == null) != (j.Taken == 0) || j.Requests.Any(x => !Person(x.Key) || (uint)x.Value >= ShopCount))
            throw new InvalidDataException("Invalid stock movement.");
        if (j.Cautions != j.CautionBook.Count || j.CautionBook.Any(x => x.Value.Subject != x.Key || !Person(x.Key) ||
                !Person(x.Value.Clerk) || x.Value.Clerk == x.Key || x.Value.Officer != j.Officer || x.Value.Officer == x.Key ||
                x.Value.Clerk == x.Value.Officer || x.Value.Outcome != "caution" || x.Value.LossReceipt <= 0 ||
                x.Value.ClerkReceipt <= x.Value.LossReceipt || x.Value.OfficerReceipt <= x.Value.ClerkReceipt || x.Value.Tick > tick))
            throw new InvalidDataException("Invalid named court register.");
        foreach (var (id, c) in j.Cases)
        {
            var r = c.Report;
            bool linkedProperty = c.Loss.Property switch {
                "portion" => c.Loss.Stock is {} stock && Loss(stock) && stock.Receipt == c.Loss.Receipt && stock.Actor == id && stock.Tick == c.Loss.Tick && stock.Shop == c.Loss.Shop && c.Loss.Asset == stock.Shop,
                "vehicle" => c.Loss.Stock == null && Fleet?.Carts.GetValueOrDefault(c.Loss.Asset)?.Loss is {} cart && cart.Encounter.ShopperId == id && cart.Encounter.Shop == c.Loss.Shop && cart.Encounter.Tick == c.Loss.Tick && cart.Taking.Id == c.Loss.Receipt,
                _ => false };
            if (c.Loss.Actor != id || !Person(id) || !linkedProperty || !Person(r.Clerk) || r.Clerk == id || r.Shop != c.Loss.Shop ||
                r.Tick != c.Loss.Tick || r.LossReceipt != c.Loss.Receipt || r.Observation <= r.LossReceipt || r.Filing <= r.Observation ||
                r.Filing > residents[r.Clerk-1].LastEventId || c.Filed < -1 ||
                (c.Filed >= 0 && (c.Officer != j.Officer || !Person(c.Officer) || c.Officer == id || c.Officer == r.Clerk ||
                    c.Filed < r.Tick || c.Filed > tick || c.OfficerReceipt <= r.Filing || c.OfficerReceipt > residents[c.Officer-1].LastEventId)) ||
                c.Filed == -1 && (c.Officer != 0 || c.OfficerReceipt != 0) ||
                c.EarlierCaution is {} old && (j.CautionBook.GetValueOrDefault(id) != old || old.Tick >= c.Loss.Tick || old.LossReceipt >= c.Loss.Receipt) ||
                c.Decision is {} d && (d.Tick <= c.Filed || d.Tick > tick || d.Tick % DayMinutes != CareStart ||
                    d.Subject != id || d.Clerk != r.Clerk || d.LossReceipt != c.Loss.Receipt || d.ClerkReceipt != r.Filing || d.Officer == 0 || d.Officer != c.Officer ||
                    d.Outcome == "caution" && j.CautionBook.GetValueOrDefault(id) != d ||
                    d.OfficerReceipt != c.OfficerReceipt || d.Outcome != (c.EarlierCaution == null ? "caution" : "order")) ||
                c.Until != (c.Decision?.Outcome == "order" ? c.Decision.Tick + 480 : -1) ||
                c.Notified >= 0 && (c.Decision == null || c.Notified < c.Decision.Tick || c.Notified > tick) ||
                c.Appeared >= 0 && (c.Decision?.Outcome != "order" || c.Notified < 0 || c.Appeared < c.Notified || c.Appeared >= c.Until) ||
                c.Admitted >= 0 && (c.Decision?.Outcome != "order" || c.Guard == 0 || c.Guard != j.Guard || c.Appeared < 0 || c.Admitted < c.Appeared || c.Admitted >= c.Until) ||
                c.Released >= 0 && (c.Admitted < 0 || c.Released != c.Until || c.Released > tick) ||
                (c.Admitted >= 0 && c.Released < 0) != (Town.Activity[id-1] == "in custody"))
                throw new InvalidDataException("Invalid case evidence, authority or custody.");
        }
        foreach (var (id, memory) in j.Personal)
            if (!Person(id) || memory.Any(x => !x.Key.StartsWith("justice_", StringComparison.Ordinal) || x.Key != x.Value.Kind ||
                x.Value.ResidentId != id || x.Value.Tick < j.Enabled || x.Value.Tick > tick || x.Value.Id <= 0 ||
                x.Value.Id > residents[id-1].LastEventId)) throw new InvalidDataException("Invalid private legal memory.");
    }
}
