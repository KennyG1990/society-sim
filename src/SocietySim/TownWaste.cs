namespace Brickward.CombinedLoad;

public sealed record WasteTrip(int Ward,int Site,int Units,int Booked,int Picked = -1,int Unloaded = -1);
public sealed record WasteWorkReceipt(int WorkerId,int Ward,int CollectionTile,int DepotTile,int Units,int Booked,
    int Picked,int Unloaded,int Paid,long GrossCents,long ReceiptId);
public sealed class WasteDispatch
{
    public int Enabled { get; set; }
    public string Mode { get; set; } = "fair";
    public int[] Sites { get; set; } = [];
    public int[] LastBookedDay { get; set; } = [];
    public SortedDictionary<int,WasteTrip> Jobs { get; set; } = [];
    public long Picked { get; set; }
    public long Deposited { get; set; }
    public long Completed { get; set; }
    public long SettledUnits { get; set; }
    public long Wages { get; set; }
    public WasteWorkReceipt? FirstPaid { get; set; }
}

public sealed partial class CitySimulation
{
    private const string RoutedWaste = "routed_refuse";
    private int[] WasteSites()
    {
        int[] sites=Enumerable.Repeat(-1,DistrictCount).ToArray();
        foreach (int site in shops)
        {
            int ward=DistrictOfTile(site);
            if (sites[ward]<0) sites[ward]=site;
        }
        return sites;
    }
    public void SetWasteDispatch(string mode)
    {
        if (mode is not ("local" or "fair" or "throughput"))
            throw new ArgumentException("Choose local, fair or throughput waste routing.");
        var d = Town.District ?? throw new InvalidOperationException("District sanitation needs a town.");
        if (hasPartialAdvance) throw new InvalidOperationException("Dispatch needs a closed minute.");
        if (mode == "local" && d.Waste == null) return;
        d.Waste ??= new WasteDispatch {
            Enabled = tick, Sites = WasteSites(), LastBookedDay = Enumerable.Repeat(tick / DayMinutes, DistrictCount).ToArray()
        };
        d.Waste.Mode = mode;
    }
    private bool ProtectHousingShift(int i)
    {
        if (Town.District?.Waste is not {Mode: "fair" or "throughput"} || Town.Civic is not {} c) return false;
        var ward = c.Districts[DistrictOfTile(residents[i].Work)];
        if (ward.HousingWear <= ward.Repairs + ward.RepairsBooked) return false;
        // With both queues open, balanced rotates first call on each named worker
        // across days. Housing priority protects every available local repair shift.
        return c.Policy == Housing || c.Policy == Balanced && (tick / DayMinutes + i) % 2 == 0;
    }
    private bool TryRoutedWaste(int i)
    {
        if (Town.District?.Waste is not {Mode: "fair" or "throughput"} s || Town.Civic is not {} c || ProtectHousingShift(i) ||
            !IsWorkshopRole(i) || c.Orders[i]!=null || Town.HeldWage[i]!=0 || Town.TemporaryShop[i]>=0 ||
            c.Treasury-Town.District.ReservedWages<Wage(i)) return false;
        int best=-1,units=0,oldestOverdue=0;
        double score=0;
        for (int district=0;district<DistrictCount;district++)
        {
            var w=c.Districts[district];
            long work=w.RefuseGenerated-w.RefuseCollected-w.RefuseBooked;
            long excess=work-Math.Max(2,w.Residents/3);
            if (s.Sites[district]<0 || excess<=0) continue;
            long crews=(excess+CollectionCapacity-1)/CollectionCapacity;
            double value=(1.0+w.ClosedVisits)/crews;
            // After five days without a booking, the longest-waiting blocked district
            // goes first. Commercial volume decides ties and the other funded shifts.
            int waiting=tick/DayMinutes-s.LastBookedDay[district];
            int overdue=s.Mode=="fair" && waiting>=5 ? waiting : 0;
            if (overdue<oldestOverdue || overdue==oldestOverdue && value<=score) continue;
            score=value;
            oldestOverdue=overdue;
            best=district;
            units=(int)Math.Min(work,CollectionCapacity);
        }
        if (best<0) return false;
        long wage=Wage(i);
        c.Treasury-=wage;
        c.ContractsPaid+=wage;
        employerCash[jobs[i].Employer]+=wage;
        ReserveShift(i,0);
        var route = new WasteTrip(best,s.Sites[best],units,tick);
        s.Jobs.Add(i,route);
        s.LastBookedDay[best]=tick/DayMinutes;
        c.Districts[best].RefuseBooked+=units;
        c.Orders[i]=new CivicOrder(best,RoutedWaste,units,tick,wage);
        Emit(i,"refuse_dispatch",$"I accepted district {best}'s collection of {units} loads at its transfer point.");
        BeginTrip(i,route.Site,ActionKind.WastePickup,"I am travelling to the district refuse transfer point.");
        return true;
    }
    private (string,int) WasteSchedule(string kind,int i)
    {
        var route=Town.District?.Waste?.Jobs.GetValueOrDefault(i) ?? throw new InvalidDataException("Missing refuse route.");
        return kind switch {
            "WastePickup" when route.Picked<0 => ("collecting refuse",route.Site),
            "WasteDepot" when route.Picked>=0 && route.Unloaded<0 => ("hauling refuse",residents[i].Work),
            _ => throw new InvalidDataException("Refuse position disagrees with resident appointment.")
        };
    }
    private void CheckWasteAppointment(string kind,int i)
    {
        var j=Town.District!.Waste!.Jobs.GetValueOrDefault(i);
        if (j==null ? kind is "WastePickup" or "WasteDepot" : kind!=(j.Picked<0?"WastePickup":j.Unloaded<0?"WasteDepot":"FinishShift"))
            throw new InvalidDataException("The assigned refuse worker lacks their only appointment.");
    }
    private bool RunWasteTrip(ScheduledAction a)
    {
        if (a.Kind is not (ActionKind.WastePickup or ActionKind.WasteDepot)) return false;
        int i=a.Index;
        var s=Town.District!.Waste!;
        var j=s.Jobs[i];
        if (a.Kind==ActionKind.WastePickup)
        {
            if (j.Picked>=0) throw new InvalidOperationException("Duplicate refuse pickup.");
            EndTrip(i,j.Site,"I reached the district transfer point.");
            var w=Town.Civic!.Districts[j.Ward];
            w.RefuseBooked-=j.Units;
            w.RefuseCollected+=j.Units;
            s.Picked+=j.Units;
            s.Jobs[i]=j with {Picked=tick};
            Emit(i,"refuse_pickup",$"I loaded {j.Units} from district {j.Ward}.");
            BeginTrip(i,residents[i].Work,ActionKind.WasteDepot,"I am carrying the waste back to the crew depot.");
        }
        else
        {
            if (j.Picked<0 || j.Unloaded>=0 || residents[i].Place!=j.Site)
                throw new InvalidOperationException("Only the collecting worker can unload this cart.");
            EndTrip(i,residents[i].Work,"I reached my crew depot with the district's refuse.");
            s.Deposited+=j.Units;
            s.Jobs[i]=j with {Unloaded=tick};
            Emit(i,"refuse_unload",$"I unloaded {j.Units} loads at my depot and stayed to finish the paid shift.");
            Enqueue(ActionKind.FinishShift,i,Math.Max(tick+1,checked(j.Booked+jobs[i].DurationMinutes)));
        }
        return true;
    }
    private void PayWasteRoute(int i,CivicOrder order)
    {
        var s=Town.District!.Waste!;
        var j=s.Jobs[i];
        var wage=Town.Memories[i][^1];
        if (j.Unloaded<0 || wage.Kind!="wage" || wage.Tick!=tick || residents[i].Place!=residents[i].Work)
            throw new InvalidOperationException("Waste pay requires the driver's receipt at the receiving depot.");
        s.Completed++;
        s.SettledUnits+=j.Units;
        s.Wages+=order.Fee;
        s.FirstPaid??=new(i+1,j.Ward,j.Site,residents[i].Work,j.Units,j.Booked,j.Picked,j.Unloaded,tick,order.Fee,wage.Id);
        s.Jobs.Remove(i);
    }
    private void VerifyWasteDispatch()
    {
        if (Town.District?.Waste is not {} s) return;
        if (s.Enabled<0 || s.Enabled>tick || s.Mode is not ("fair" or "throughput" or "local") ||
            !s.Sites.SequenceEqual(WasteSites()) || s.LastBookedDay.Length!=DistrictCount ||
            s.LastBookedDay.Any(day=>day<s.Enabled/DayMinutes || day>tick/DayMinutes) ||
            s.Completed<0 || s.Wages<0 || s.Deposited<0 || s.Picked<s.Deposited || (s.FirstPaid==null)!=(s.Completed==0))
            throw new InvalidDataException("Invalid refuse dispatch ledger.");
        long transit=0, pendingPayUnits=0;
        foreach (var (i,j) in s.Jobs)
        {
            if ((uint)i>=residents.Length || !IsWorkshopRole(i) || (uint)j.Ward>=DistrictCount || j.Site<0 ||
                j.Site!=s.Sites[j.Ward] || j.Units is <1 or >CollectionCapacity || j.Booked<s.Enabled || j.Booked>tick ||
                j.Picked is < -1 || j.Picked>tick || j.Picked>=0 && j.Picked<=j.Booked || j.Unloaded is < -1 ||
                j.Unloaded>tick || j.Unloaded>=0 && (j.Picked<0 || j.Unloaded<=j.Picked) ||
                Town.Civic!.Orders[i] is not {Service:RoutedWaste})
                throw new InvalidDataException("Invalid routed worker, timeline or refuse quantity.");
            string action = j.Picked < 0 ? "WastePickup" : j.Unloaded < 0 ? "WasteDepot" : "FinishShift";
            var expected = action == "FinishShift" ? ("working", -1) : WasteSchedule(action, i);
            int expectedPlace = j.Picked < 0 ? residents[i].Home : j.Unloaded < 0 ? j.Site : residents[i].Work;
            if (Town.Activity[i] != expected.Item1 || Town.Destination[i] != expected.Item2 || residents[i].Place != expectedPlace)
                throw new InvalidDataException("The sanitation worker is missing from their scheduled route.");
            if (j.Picked>=0 && j.Unloaded<0) transit+=j.Units;
            if (j.Unloaded >= 0) pendingPayUnits += j.Units;
        }
        if (s.Picked!=s.Deposited+transit || s.Deposited != s.SettledUnits + pendingPayUnits ||
            s.SettledUnits < s.Completed || s.Completed > long.MaxValue / CollectionCapacity ||
            s.SettledUnits > s.Completed * CollectionCapacity ||
            s.Wages > Town.Civic!.ContractsPaid || s.Picked>Town.Civic.Districts.Sum(x=>x.RefuseCollected))
            throw new InvalidDataException("Collected refuse must be in the driver's custody or at the depot.");
        if (s.FirstPaid is {} e && ((uint)(e.WorkerId-1)>=residents.Length || !IsWorkshopRole(e.WorkerId-1) ||
            (uint)e.Ward>=DistrictCount || e.CollectionTile!=s.Sites[e.Ward] || e.DepotTile!=residents[e.WorkerId-1].Work ||
            e.Units is <1 or > CollectionCapacity || e.Booked<s.Enabled || e.Booked>=e.Picked || e.Picked>=e.Unloaded ||
            e.Unloaded>=e.Paid || e.Paid>tick || e.GrossCents!=Wage(e.WorkerId-1) || e.ReceiptId<=0 ||
            e.ReceiptId>residents[e.WorkerId-1].LastEventId))
            throw new InvalidDataException("A paid collection lacks its loading, depot and wage evidence.");
    }
}
