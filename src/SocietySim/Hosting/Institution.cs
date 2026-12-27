namespace SocietySim.Hosting;

public sealed record CivicAct(string EventId, long Tick, string Group, string ActorId, string Kind,
    string? Site = null, string? Other = null, string? Reference = null, long Amount = 0,
    string? Service = null, string? Account = null, int? Units = null)
{
    public string? Origin { get; init; }
    public HeirAllocation[]? Allocations { get; init; }
    public long? PerCallCost { get; init; }
    public string? BallotId { get; init; }
    public long? CloseTick { get; init; }
    public string[]? Candidates { get; init; }
    public string? Choice { get; init; }
    public string? UtilityId { get; init; }
    public string? FacilityId { get; init; }
    public int? StaffMin { get; init; }
}
public sealed record CivicQuery(string Group, string ActorId);
public sealed record ServiceRecord(string Id, long Tick, string Leader, string Worker, string Recipient, long Cost, string Service);
public sealed record InstitutionView(string Site, long Funds, string? Leader, string[] Volunteers,
    ServiceRecord[] Services, SocialReport[] Lessons, string[] Dependents, bool Closed)
{
    public Dictionary<string, string>? Guardians { get; init; }
    public AppropriationView[]? Appropriations { get; init; }
    public SecretBallotView[]? Ballots { get; init; }
    public UtilityView[]? Utilities { get; init; }
    public FacilityView[]? Facilities { get; init; }
    public MarketZoneView[]? MarketZones { get; init; }
}
internal sealed record CivicEntry(CivicAct Act, int SocialCount, bool? PropertyTransfer=null);
internal sealed record InstitutionImage(CivicEntry[] Entries)
{
    public SecretBallotImage[]? Ballots { get; init; }
    public FundedDispatchImage[]? FundedDispatches { get; init; }
}

internal sealed partial class Institution
{
    private sealed class Assembly(string site, string account, long charteredTick)
    {
        internal string Site => site;
        internal string Account => account;
        internal long CharteredTick => charteredTick;
        internal bool Closed;
        internal long? ClosedTick;
        internal readonly HashSet<string> Staff = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,ServiceRecord> Services = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SocialReport> Archive = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,List<SocialReport>> Lessons = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Dependents = new(StringComparer.Ordinal);
        internal readonly HashSet<(string,string)> Reviewed = [];
        internal readonly Dictionary<string,string> Guardians = new(StringComparer.Ordinal);
    }
    private readonly HashSet<(string,long)> shifts = [];
    private readonly HashSet<(string,string)> dispatched = [];
    private readonly Dictionary<string,Assembly> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string,CivicEntry> history = new(StringComparer.Ordinal);
    internal long Tick { get; private set; }
    internal bool HasRecords => history.Count > 0;
    internal int Count => history.Count;
    internal bool HasEvent(string id) => history.ContainsKey(id);
    internal bool Worked(string id,long tick) => shifts.Contains((id,tick));
    internal bool Staffed(string group,string id) => groups[group].Staff.Contains(id);
    internal bool Owns(string group,string account) => groups.TryGetValue(group,out var body) && body.Account==account && !body.Closed;
    internal CivicAct[] ActsSnapshot() => history.Values.Select(e => e.Act).ToArray();
    internal bool ActiveAt(string group, string site, long tick, out string treasuryAccount)
    {
        if (groups.TryGetValue(group, out var body) && !body.Closed && body.Site == site && tick >= body.CharteredTick)
        {
            treasuryAccount = body.Account;
            return true;
        }
        treasuryAccount = "";
        return false;
    }
    internal bool Matches(string actor,Meeting m)
    {
        if (m.Reason!="served") return m.Receipt==null && m.Units==0 && m.Payments==null;
        if (m.Group==null || m.Receipt==null || m.Payments is not { Length: > 0 } || m.Units<=0 ||
            !history.TryGetValue(m.Receipt,out var row)) return false;
        var service=row.Act;
        return service.Kind=="serve" && service.Group==m.Group && service.Tick==m.Tick &&
            service.Reference==actor && service.Site==m.Site && service.Other==m.Worker &&
            service.ActorId==m.Leader && service.Units==m.Units && service.Service=="share" &&
            service.Amount==m.Payments.Sum(p=>(long)p.Amount) &&
            aidPayments.TryGetValue(m.Receipt,out var payments) && payments.SequenceEqual(m.Payments);
    }
    private readonly Dictionary<string,List<Pledge>> aidPayments = new(StringComparer.Ordinal);
    private static void Check(bool ok)
    {
        if (!ok) throw new ArgumentException("Invalid membership, authority, jurisdiction, staffing or commitment.");
    }
    public bool Execute(CivicAct e, Social social, AccountLedger bank, CivicServices? civic, ActorIdentities ids,
        Behavior? behavior, bool replay=false, bool? propertyTransfer=null)
    {
        ArgumentNullException.ThrowIfNull(e);
        ModuleCatalog.CheckId(e.EventId,"event");
        if (history.TryGetValue(e.EventId,out var existing)) { Check(SameAct(e, existing.Act)); return false; }
        Check(e.Kind=="instruct" ? ModuleCatalog.ValidId(e.Origin) : e.Origin==null);
        Check(e.Allocations == null || e.Kind == "nominate");
        Check(e.PerCallCost == null || e.Kind == "appropriate");
        Check(e.BallotId == null && e.CloseTick == null && e.Candidates == null || e.Kind == "openBallot" ||
              (e.Kind is "castSecretBallot" or "closeBallot" && e.CloseTick == null && e.Candidates == null));
        Check(e.Choice == null || e.Kind == "castSecretBallot");
        Check(e.UtilityId == null || e.Kind is "defineUtility" or "recordOutage" or "maintainUtility");
        Check(e.FacilityId == null || e.Kind is "openFacility" or "staffFacility" or "relieveFacility" or "enrollFacility" or "releaseFacility" or "serveFacility" or "missFacility");
        Check(e.StaffMin == null || e.Kind == "openFacility");
        string who=e.ActorId, name=e.Group, other=e.Other??"", reference=e.Reference??"";
        ModuleCatalog.CheckId(who,"actor"); ModuleCatalog.CheckId(name,"group");
        Check(social.Member(name,who) && e.Tick>=Tick && e.Tick>=social.Tick && e.Tick<=1_000_000_000_000 &&
            (behavior==null || behavior.Now==e.Tick));
        bool mandated=who==social.Leader(name,e.Tick);
        var saved=new CivicEntry(e with { Choice = null }, social.Count, propertyTransfer);
        if (e.Kind=="charter")
        {
            Check(mandated && ModuleCatalog.ValidId(e.Site) && ModuleCatalog.ValidId(e.Account) && !groups.ContainsKey(name)
                && !groups.Values.Any(x=>x.Account==e.Account) && ids.Resolve(new(ActorId:e.Account!))==null);
            if (!replay) Check(bank.Balance(e.Account!).Amount==0);
            bank.Protect(e.Account!);
            groups.Add(name,new(e.Site!,e.Account!,e.Tick));
        }
        else
        {
            var body=groups[name];
            Check(!body.Closed);
            switch (e.Kind)
            {
                case "nominate": case "revokeEstate": case "acceptEstate": case "settleEstate":
                    Succession(e,body,social,bank,replay);
                    break;
                case "contribute":
                    if (social.Managed(name)) Check(reference.Length>0 && e.Amount is >0 and <=1000000);
                    bank.Settle("council",e.EventId,who,body.Account,e.Amount,replay:replay);
                    if (social.Managed(name))
                    {
                        if (!aidPayments.TryGetValue(reference,out var paid)) aidPayments[reference]=paid=[];
                        paid.Add(new(who,(int)e.Amount));
                    }
                    break;
                case "volunteer":
                    Check(!body.Dependents.Contains(who) && body.Staff.Add(who)); break;
                case "resign": Check(!HasFacilityStaffRole(e.Group, who) && body.Staff.Remove(who)); break;
                case "dependent":
                    Check(mandated && social.Member(name,other) && other!=who && !body.Staff.Contains(other) &&
                        body.Dependents.Add(other)); break;
                case "mature": Check(mandated && body.Dependents.Remove(other)); break;
                case "instruct":
                case "serve":
                    Check(mandated && !body.Dependents.Contains(who) && e.Site==body.Site && ModuleCatalog.ValidId(e.Service)
                        && social.Member(name,other) && social.Member(name,reference) && body.Staff.Contains(other)
                        && !shifts.Contains((other,e.Tick)) && e.Amount>0);
                    behavior?.CheckContact(other,reference,e.Tick);
                    behavior?.RequireAvailable(other,body.Site);
                    SocialEvent? lesson=null;
                    SocialReport? reportCard=null;
                    if (e.Kind=="instruct")
                    {
                        Check(!CivicServices.IsService(e.Service!) && e.Account==null && e.Units==null &&
                            !Worked(reference,e.Tick));
                        behavior?.RequireAvailable(reference,body.Site);
                        lesson=Instruction(e);
                        reportCard=social.PrepareInstruction(lesson);
                    }
                    if (CivicServices.IsService(e.Service!))
                    {
                        Check(ModuleCatalog.ValidId(e.Account) && !dispatched.Contains((e.Service!,e.Account!)));
                        if (!replay)
                        {
                            Check(civic!=null);
                            var report=civic!.Review(e.Account!).Report;
                            var call=civic.Status(new(e.Service!,e.Account!));
                            Check(report.Site==body.Site && report.WitnessEventId!=null && report.Tick<=e.Tick &&
                                call.UnitId==other && call.State=="closed");
                            long spendable = ValidateFundedDispatch(e.Service!, e.Account!, e.Group, e.Amount, bank, replay);
                            Check(spendable >= e.Amount);
                        }
                    }
                    else if (!replay)
                    {
                        Check(bank.Balance(body.Account).Amount - GroupReserved(e.Group) >= e.Amount);
                    }
                    bank.Settle("council",e.EventId,body.Account,other,e.Amount,replay:replay);
                    if (lesson!=null)
                    {
                        if (!replay) social.CommitInstruction(lesson,reportCard!);
                        if (!body.Lessons.TryGetValue(reference,out var course)) body.Lessons.Add(reference,course=[]);
                        course.Add(reportCard!);
                        shifts.Add((reference,e.Tick));
                    }
                    if (CivicServices.IsService(e.Service!))
                    {
                        dispatched.Add((e.Service!,e.Account!));
                        SettleFundedDispatch(e.Service!, e.Account!, e.Group, e.Amount, replay);
                    }
                    shifts.Add((other,e.Tick));
                    body.Services.Add(e.EventId,new(e.EventId,e.Tick,who,other,reference,e.Amount,e.Service!));
                    break;
                case "review":
                    var outcome=body.Services[reference];
                    Check(outcome.Recipient==who && (other=="" || other==outcome.Leader) && !body.Reviewed.Contains((who,reference)));
                    if (!replay)
                    {
                        var vote=new SocialEvent(e.EventId,e.Tick,who,"support",e.Other,name);
                        Check(social.Apply(vote,ids,null));
                    }
                    body.Reviewed.Add((who,reference));break;
                case "archive":
                    var source=social.View(new(who),e.Tick).Reports.FirstOrDefault(r=>r.Origin==reference);
                    Check(source!=null && !source.Private && source.Hops==0 && source.Retracts==null &&
                        source.Until>e.Tick && !social.Withdrawn(who,reference) && body.Archive.TryAdd(e.EventId,source));
                    break;
                case "study":
                    var text=body.Archive[reference];
                    Check(text.Until>e.Tick && !social.Withdrawn(text.Observer,text.Origin));
                    if (body.Lessons.TryGetValue(who,out var lessons)) Check(!lessons.Any(x=>x.Origin==text.Origin));
                    if (!replay)
                        Check(social.Apply(new(e.EventId,e.Tick,who,"reading",Reference:text.Origin),ids,null,archive:true));
                    if (lessons==null) body.Lessons[who]=lessons=[];
                    lessons.Add(text with { Received=e.Tick,Channel="archive",Speaker=text.Observer,Receipt=e.EventId,
                        Parent=text.Receipt,Hops=1,AlreadyObserved=null });
                    break;
                case "appropriate": case "openBallot": case "castSecretBallot": case "closeBallot":
                    ApplyFundingOrBallot(e, body, social, bank, mandated, replay);
                    break;
                case "defineUtility": case "recordOutage": case "maintainUtility":
                case "openFacility": case "staffFacility": case "relieveFacility":
                case "enrollFacility": case "releaseFacility": case "serveFacility": case "missFacility":
                case "zoneMarket": case "unzoneMarket":
                    ApplyInfrastructure(e, body, social, bank, behavior, mandated, replay);
                    break;
                case "dissolve":
                    Check(mandated && (replay || bank.Balance(body.Account).Amount==0 && GroupReserved(e.Group)==0 && !HasActiveInfrastructure(e.Group)));
                    body.Closed=true; body.ClosedTick=e.Tick; break;
                default: throw new ArgumentException("Unknown institutional action.");
            }
        }
        history.Add(e.EventId,saved); Tick=e.Tick; return true;
    }
    public InstitutionView View(CivicQuery q,Social social,AccountLedger bank,long now)
    {
        ArgumentNullException.ThrowIfNull(q);
        var body=groups[q.Group];
        Check(social.Member(q.Group,q.ActorId));
        return new(body.Site,bank.Balance(body.Account).Amount,body.Closed?null:social.Leader(q.Group,now),
            body.Staff.Where(a=>social.Member(q.Group,a)).Order(StringComparer.Ordinal).ToArray(),
            body.Services.Values.ToArray(),body.Lessons.GetValueOrDefault(q.ActorId)?.ToArray()??[],
            body.Dependents.Where(a=>social.Member(q.Group,a)).Order(StringComparer.Ordinal).ToArray(),body.Closed)
        {
            Guardians = body.Guardians.Count == 0 ? null : new(body.Guardians, StringComparer.Ordinal),
            Appropriations = ViewAppropriations(q.Group),
            Ballots = ViewBallots(q.Group),
            Utilities = ViewUtilities(q.Group),
            Facilities = ViewFacilities(q.Group),
            MarketZones = ViewMarketZones(q.Group)
        };
    }
    public InstitutionImage Capture() => new(history.Values.ToArray())
    {
        Ballots = CaptureBallots(),
        FundedDispatches = CaptureFundedDispatches()
    };
    public static Institution Restore(InstitutionImage image,Social social,AccountLedger ledger,ActorIdentities ids)
    {
        var state=new Institution();
        var timeline=social.Replay();
        var events=social.Capture().Events;
        foreach (var row in image.Entries)
        {
            if (row.SocialCount<timeline.Count || row.SocialCount>events.Length)
                throw new InvalidDataException("Invalid civic history boundary.");
            while (timeline.Count<row.SocialCount)
                if (!timeline.Apply(events[timeline.Count],ids,null,true)) throw new InvalidDataException("Invalid membership history.");
            if (!state.Execute(row.Act,timeline,ledger,null,ids,null,true,row.PropertyTransfer)) throw new InvalidDataException("Duplicate civic action.");
        }
        state.RestoreBallotsAndFunding(image);
        return state;
    }
}
