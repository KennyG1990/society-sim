namespace SocietySim.Hosting;

public sealed record CivicAct(string EventId, long Tick, string Group, string ActorId, string Kind,
    string? Site = null, string? Other = null, string? Reference = null, long Amount = 0,
    string? Service = null, string? Account = null);
public sealed record CivicQuery(string Group, string ActorId);
public sealed record ServiceRecord(string Id, long Tick, string Leader, string Worker, string Recipient, long Cost, string Service);
public sealed record InstitutionView(string Site, long Funds, string? Leader, string[] Volunteers,
    ServiceRecord[] Services, SocialReport[] Lessons, string[] Dependents, bool Closed);
internal sealed record CivicEntry(CivicAct Act, int SocialCount);
internal sealed record InstitutionImage(CivicEntry[] Entries);

internal sealed class Institution
{
    private sealed class Assembly(string site, string account)
    {
        internal string Site => site;
        internal string Account => account;
        internal bool Closed;
        internal readonly HashSet<string> Staff = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,ServiceRecord> Services = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SocialReport> Archive = new(StringComparer.Ordinal);
        internal readonly Dictionary<string,List<SocialReport>> Lessons = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Dependents = new(StringComparer.Ordinal);
        internal readonly HashSet<(string,string)> Reviewed = [];
    }
    private readonly HashSet<(string,long)> shifts = [];
    private readonly HashSet<(string,string)> dispatched = [];
    private readonly Dictionary<string,Assembly> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string,CivicEntry> history = new(StringComparer.Ordinal);
    internal long Tick { get; private set; }
    internal bool HasRecords => history.Count > 0;
    private static void Check(bool ok)
    {
        if (!ok) throw new ArgumentException("Invalid membership, authority, jurisdiction, staffing or commitment.");
    }
    public bool Execute(CivicAct e, Social social, AccountLedger bank, CivicServices? civic, ActorIdentities ids,
        Behavior? behavior, bool replay=false)
    {
        ArgumentNullException.ThrowIfNull(e);
        ModuleCatalog.CheckId(e.EventId,"event");
        if (history.TryGetValue(e.EventId,out var existing)) { Check(e==existing.Act);return false; }
        string who=e.ActorId, name=e.Group, other=e.Other??"", reference=e.Reference??"";
        ModuleCatalog.CheckId(who,"actor"); ModuleCatalog.CheckId(name,"group");
        Check(social.Member(name,who) && e.Tick>=Tick && e.Tick>=social.Tick && e.Tick<=1_000_000_000_000 &&
            (behavior==null || behavior.Now==e.Tick));
        bool mandated=who==social.Leader(name);
        var saved=new CivicEntry(e,social.Count);
        if (e.Kind=="charter")
        {
            Check(mandated && ModuleCatalog.ValidId(e.Site) && ModuleCatalog.ValidId(e.Account) && !groups.ContainsKey(name)
                && !groups.Values.Any(x=>x.Account==e.Account) && ids.Resolve(new(ActorId:e.Account!))==null);
            if (!replay) Check(bank.Balance(e.Account!).Amount==0);
            bank.Protect(e.Account!);
            groups.Add(name,new(e.Site!,e.Account!));
        }
        else
        {
            var body=groups[name];
            Check(!body.Closed);
            switch (e.Kind)
            {
                case "contribute":
                    bank.Settle("council",e.EventId,who,body.Account,e.Amount,replay:replay); break;
                case "volunteer":
                    Check(!body.Dependents.Contains(who) && body.Staff.Add(who)); break;
                case "resign": Check(body.Staff.Remove(who)); break;
                case "dependent":
                    Check(mandated && social.Member(name,other) && other!=who && !body.Staff.Contains(other) &&
                        body.Dependents.Add(other)); break;
                case "mature": Check(mandated && body.Dependents.Remove(other)); break;
                case "serve":
                    Check(mandated && !body.Dependents.Contains(who) && e.Site==body.Site && ModuleCatalog.ValidId(e.Service)
                        && social.Member(name,other) && social.Member(name,reference) && body.Staff.Contains(other)
                        && !shifts.Contains((other,e.Tick)) && e.Amount>0);
                    behavior?.CheckContact(other,reference,e.Tick);
                    behavior?.RequireAvailable(other,body.Site);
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
                        }
                    }
                    bank.Settle("council",e.EventId,body.Account,other,e.Amount,replay:replay);
                    if (CivicServices.IsService(e.Service!)) dispatched.Add((e.Service!,e.Account!));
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
                        Parent=text.Receipt,Hops=1 });
                    break;
                case "dissolve":
                    Check(mandated && (replay || bank.Balance(body.Account).Amount==0));
                    body.Closed=true; break;
                default: throw new ArgumentException("Unknown institutional action.");
            }
        }
        history.Add(e.EventId,saved); Tick=e.Tick; return true;
    }
    public InstitutionView View(CivicQuery q,Social social,AccountLedger bank)
    {
        ArgumentNullException.ThrowIfNull(q);
        var body=groups[q.Group];
        Check(social.Member(q.Group,q.ActorId));
        return new(body.Site,bank.Balance(body.Account).Amount,body.Closed?null:social.Leader(q.Group),
            body.Staff.Where(a=>social.Member(q.Group,a)).Order(StringComparer.Ordinal).ToArray(),
            body.Services.Values.ToArray(),body.Lessons.GetValueOrDefault(q.ActorId)?.ToArray()??[],
            body.Dependents.Where(a=>social.Member(q.Group,a)).Order(StringComparer.Ordinal).ToArray(),body.Closed);
    }
    public InstitutionImage Capture() => new(history.Values.ToArray());
    public static Institution Restore(InstitutionImage image,Social social,AccountLedger ledger,ActorIdentities ids)
    {
        var state=new Institution();
        var timeline=new Social();
        var events=social.Capture().Events;
        foreach (var row in image.Entries)
        {
            if (row.SocialCount<timeline.Count || row.SocialCount>events.Length)
                throw new InvalidDataException("Invalid civic history boundary.");
            while (timeline.Count<row.SocialCount)
                if (!timeline.Apply(events[timeline.Count],ids,null,true)) throw new InvalidDataException("Invalid membership history.");
            if (!state.Execute(row.Act,timeline,ledger,null,ids,null,true)) throw new InvalidDataException("Duplicate civic action.");
        }
        return state;
    }
}
