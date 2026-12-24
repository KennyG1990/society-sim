namespace SocietySim.Hosting;

// Never part of EngineSession.Image. A scope belongs to one ordered audience in one configured session.
public sealed record Audience(string ActorId,string ListenerId);
public sealed record TurnFact(string Id,string Text,string Source);
public sealed record TurnSnapshot(string SessionId,string ActorId,string ListenerId,long Revision,long Tick,TurnFact[] Facts);
public sealed record TurnScope(string SessionId,long Revision,long? Tick);

public sealed partial class EngineSession
{
    private string turnSession=Guid.NewGuid().ToString("N");
    private readonly Dictionary<Audience,TurnSnapshot> snapshots=[];

    private void ResetSnapshots()
    {
        snapshots.Clear();
        turnSession=Guid.NewGuid().ToString("N");
    }

    public TurnScope TurnContextStatus(Audience audience)
    {
        ArgumentNullException.ThrowIfNull(audience);
        var store=Retrieval;
        if (!Accepts("turn") || !store.Registered(audience.ActorId) || !store.Registered(audience.ListenerId))
            throw new ArgumentException("Enable turn context and register both participants.");
        var current=snapshots.GetValueOrDefault(audience);
        return new(turnSession,current?.Revision??0,current?.Tick);
    }

    public bool ReplaceTurnContext(TurnSnapshot input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var key=new Audience(input.ActorId,input.ListenerId);
        var scope=TurnContextStatus(key);
        if (input.SessionId!=turnSession || input.Tick<0 || input.Tick<scope.Tick ||
            input.Facts is not { Length: <=16 } || input.Revision<1)
            throw new ArgumentException("Stale context session, tick or invalid fact count.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in input.Facts)
        {
            ArgumentNullException.ThrowIfNull(fact);
            ModuleCatalog.CheckId(fact.Id,"fact");
            ModuleCatalog.CheckId(fact.Source,"source");
            if (string.IsNullOrWhiteSpace(fact.Text) || fact.Text.Length>512 ||
                !ids.Add(fact.Id) || Retrieval.HasTurnCard(fact.Id))
                throw new ArgumentException("Supply short unique facts distinct from durable card IDs.");
        }
        var normalized=input with { Facts=input.Facts.OrderBy(f=>f.Id,StringComparer.Ordinal).ToArray() };
        if (scope.Revision==input.Revision && scope.Tick==input.Tick &&
            normalized.Facts.SequenceEqual(snapshots[key].Facts)) return false;
        if (scope.Revision!=input.Revision-1 || scope.Revision==0 && snapshots.Count>=256)
            throw new ArgumentException("Use the next context revision within the audience limit.");
        snapshots[key]=normalized;
        return RecordApplied(true, input.Tick, "memory", "turnContext", actorId: input.ActorId,
            otherActorId: input.ListenerId, isPrivate: true);
    }

    private TurnSnapshot? Current(ContextQuery q) => q.ListenerId==null ? null :
        snapshots.GetValueOrDefault(new(q.ActorId,q.ListenerId));

    private (string Session, long Revision, long Tick) TurnContextStamp(string actorId, string? listenerId, string[]? additionalListeners)
    {
        if (listenerId == null || additionalListeners != null) return (turnSession, 0L, -1L);
        return snapshots.TryGetValue(new(actorId, listenerId), out var snap)
            ? (turnSession, snap.Revision, snap.Tick)
            : (turnSession, 0L, -1L);
    }

    private ContextQuery ContextAt(ContextQuery query)
    {
        var q=replies.WithTopic(query);
        if (q.EpisodeId != null)
        {
            ModuleCatalog.CheckId(q.EpisodeId, "episodeId");
            if (q.AdditionalListeners is { Length: > 15 }) throw new ArgumentException("Audience too large.");
            if (memory == null || !memory.Registered(q.ActorId) ||
                q.ListenerId != null && !memory.Registered(q.ListenerId) ||
                q.AdditionalListeners?.Any(id => id == null || !memory.Registered(id)) == true)
                throw new ArgumentException("Episode recall needs a registered audience.");
            return q with
            {
                AdditionalListeners = q.AdditionalListeners?.Order(StringComparer.Ordinal).ToArray(),
                Episode = Enabled(chronicle, "chronicle").RecallEpisode(q)
            };
        }
        if (q.AdditionalListeners != null) return q with { AdditionalListeners = q.AdditionalListeners.Order(StringComparer.Ordinal).ToArray() };
        if (Current(q) is not {} current) return q;
        return q with
        {
            AudienceRevision=current.Revision,
            PreviousEvidence=q.PreviousEvidence.Where(r=>r.Domain!="turn").ToArray(),
            Temporary=current.Tick==q.AsOfTick ? current.Facts.Select(f=>
                new Evidence(f.Id,"turn","reported",f.Source,current.Tick,f.Text)
                    { SnapshotRevision=current.Revision }).ToArray() : []
        };
    }

    private void CheckCurrent(ContextQuery? query)
    {
        if (query!=null && query.EpisodeId == null && query.AdditionalListeners == null && (Current(query)?.Revision??0)!=query.AudienceRevision)
            throw new InvalidOperationException("Context replaced. Prepare this turn again.");
    }

    internal static EngineSession ConnectWithTransport(HostManifest manifest,HttpClient transport) =>
        new(manifest,null,null) { hostedContext=new HostedContext(transport) };
}
