namespace SocietySim.Hosting;

public sealed record RoutePolicy(string ActorId, long Revision, string? Context=null);
public sealed record Crossing(string From, string To, int Estimate, int Mean, int Arrivals, int Refusals, long At,
    string? Receipt=null);
public sealed record RouteView(RoutePolicy? Policy, Crossing[] History, string? Via, int? TravelTicks, long? Rank);
internal sealed record RouteBook(RoutePolicy Policy, Crossing[] History, string Proof);

public sealed partial class EngineSession
{
    public bool SetRouteLearning(RoutePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        CheckForkMutation();
        return RecordApplied(Decisions.ConfigureRoutes(policy), CurrentMaxTick(), "behavior", "routePolicy",
            actorId: policy.ActorId, subjectId: policy.Context);
    }
    public RouteView RouteStatus(SiteQuery query) => Decisions.RouteStatus(query);
}

internal sealed partial class Behavior
{
    private readonly Dictionary<string,RouteBook> journeys=new(StringComparer.Ordinal);

    private RouteBook Book(RoutePolicy policy, Crossing[] history) =>
        new(policy,history,Hash(new { world,policy,history }));

    internal bool ConfigureRoutes(RoutePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var m=minds[policy.ActorId];
        if (policy.Context!=null) ModuleCatalog.CheckId(policy.Context,"context");
        var old=journeys.GetValueOrDefault(policy.ActorId);
        if (old?.Policy==policy) return false;
        Require(policy.Revision>0 && policy.Revision-1==(old?.Policy.Revision??0) &&
            m.Step==null && m.RetiredAt==null,"Expected idle actor and next route policy.");
        journeys[policy.ActorId]=Book(policy,old?.Policy.Context==policy.Context ? old?.History??[] : []);
        return true;
    }

    private RouteBook? Journey(string actor) =>
        journeys.TryGetValue(actor,out var book) && book.Policy.Context!=null ? book : null;

    private void LoadRoutes(RouteBook[]? books)
    {
        foreach (var b in books??[])
        {
            var p=b.Policy;
            if (p.Context!=null) ModuleCatalog.CheckId(p.Context,"context");
            Require(p.Revision>0 && minds.ContainsKey(p.ActorId) && journeys.TryAdd(p.ActorId,b) &&
                b.History.Length<=32 && (p.Context!=null || b.History.Length==0) &&
                b.History.DistinctBy(x=>(x.From,x.To)).Count()==b.History.Length &&
                b.History.All(x=>sites[x.From].Neighbors.Contains(x.To) && x.Estimate is >=1 and <=10000 &&
                    x.Mean is >=1 and <=10000 && x.Arrivals is >=0 and <=16 && x.Refusals is >=0 and <=16 &&
                    x.Arrivals+x.Refusals>0 && x.At>=0 && x.At<=tick) &&
                b.Proof==Book(p,b.History).Proof,"Invalid journey history.");
            var m=minds[p.ActorId];
            if (m.LastReceipt is {} receipt && m.LastResult?.Step?.TravelTicks!=null &&
                b.History.LastOrDefault()?.Receipt is string stamp)
                Require(stamp==Hash(receipt),"Route observation differs from confirmation.");
        }
    }

    private void LearnTrip(Mind m, PendingStep step, bool arrived, HostResult? receipt)
    {
        if (Journey(m.Profile.ActorId) is not {} b) return;
        int estimate=step.TravelTicks!.Value;
        string from=m.Place, to=step.Destination;
        int sample=receipt?.Elapsed??estimate;
        var prior=b.History.FirstOrDefault(x=>x.From==from && x.To==to && x.Estimate==estimate &&
            tick-x.At<World.Retention);
        int wins=prior?.Arrivals??0, losses=prior?.Refusals??0;
        int mean=prior?.Mean??estimate;
        if (arrived)
        {
            mean=wins==0 ? sample : (mean*3+sample+2)/4;
            wins=Math.Min(wins+1,16);
            losses/=2;
        }
        else losses=Math.Min(losses+1,16);
        Crossing next=new(from,to,estimate,mean,wins,losses,tick,receipt==null?null:Hash(receipt));
        journeys[m.Profile.ActorId]=Book(b.Policy,[.. b.History.Where(x=>x.From!=from || x.To!=to).TakeLast(31),next]);
    }

    // Rank in hundredths of a tick. Never apply the preference to physical time.
    private long Rank(RouteBook? book,string from,string to,int cost)
    {
        long baseline=100L*cost;
        var x=book?.History.FirstOrDefault(c=>c.From==from && c.To==to && c.Estimate==cost);
        if (x==null || tick-x.At>=World.Retention) return baseline;
        long confidence=100L*x.Arrivals/(x.Arrivals+3);
        long delay=(Math.Max(cost,x.Mean)-cost)*confidence;
        long familiarity=cost*confidence/10;
        long risk=baseline*2*x.Refusals/(2+x.Refusals);
        return baseline+(delay+risk-familiarity)*(World.Retention-(tick-x.At))/World.Retention;
    }

    internal RouteView RouteStatus(SiteQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        ModuleCatalog.CheckId(q.SiteId,"site");
        var mind=minds[q.ActorId];
        var known=mind.Sightings.Where(s=>tick-s.Tick<World.Retention).ToDictionary(s=>s.SiteId);
        var b=journeys.GetValueOrDefault(q.ActorId);
        var best=Routes(mind.Place,known,q.ActorId).FirstOrDefault(r=>r.Place==q.SiteId);
        return new(b?.Policy,b?.History.ToArray()??[],best?.First,best?.Distance,best?.Preference);
    }
}
