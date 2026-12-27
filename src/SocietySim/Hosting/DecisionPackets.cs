using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record DecisionRequest(string ActorId, long Tick, int MaxCandidates = 8, int MaxEvidence = 5, string? ListenerId = null)
{
    public PracticeScope? Practice { get; init; }
    public string? EpisodeId { get; init; }
    public string? Question { get; init; }
    public string[]? Domains { get; init; }
    public string[]? ExcludeDomains { get; init; }
    public bool ReportFields { get; init; }
    public string[]? AdditionalListeners { get; init; }
    public int MaxBytes { get; init; } = 4096;
    public int MaxContacts { get; init; } = 16;
}
public sealed record DecisionCandidate(int Choice, string ActionId, string TargetId, string Site,
    int Cost, int Duration, long DeterministicScore);
public sealed record DecisionPacket(string PacketId, string World, string ActorId, long Tick, long GoalRevision,
    DecisionCandidate[] LegalMoves, Evidence[] VisibleEvidence, string ResponseSchema, Disposition? Personality = null)
{
    public AffectSnapshot? Affect { get; init; }
    public SensorContactView[]? VisibleContacts { get; init; }
    public int? OmittedContacts { get; init; }
}
public sealed record DecisionProposal(string PacketId, string Response);
public sealed record DecisionReceipt(string PacketId, string Status, DecisionCandidate? Selected = null, string? Reason = null);

internal sealed partial class Behavior
{
    internal int DecisionVersion(string id) => actions[id].Version;
    internal GoalState[]? DecisionGoals(string id) => minds.GetValueOrDefault(id)?.Goals;

    internal string DecisionFocus(string actorId, Ambition? ambition, DecisionCandidate[] moves)
    {
        // Derived IDs are search terms, never an exact user request for every serial number.
        IEnumerable<string?> Terms()
        {
            if (minds.TryGetValue(actorId, out var mind) && mind.Goals != null)
                foreach (var goal in mind.Goals.Where(g => Fits(g, tick, tick))
                             .OrderByDescending(g => g.Rule.Importance))
                {
                    yield return goal.Rule.GoalId;
                    yield return goal.Rule.ActionId;
                    yield return goal.Rule.TargetId;
                }
            if (ambition != null && ambition.Deadline >= tick) yield return ambition.NeedId;
            foreach (var move in moves)
            {
                yield return move.ActionId;
                yield return move.TargetId;
            }
        }
        var text = string.Join(" ", Terms().Where(x => x != null).Distinct());
        return text.Length == 0 ? "?" : text[..Math.Min(text.Length, 768)];
    }

    internal DecisionCandidate[] LegalCandidates(string actorId, ActorIdentities directory, int maxCandidates)
    {
        if (!actors.TryGetValue(actorId, out var participant))
            throw new ArgumentException("Actor has no declared behavior needs.");
        var identity = directory.Resolve(new(ActorId: actorId)) ?? throw new ArgumentException("Unknown actor.");
        var list = new List<(string ActionId, string TargetId, string Site, int Cost, int Duration, long Score)>();

        if (minds.TryGetValue(actorId, out var mind))
        {
            if (mind.RetiredAt != null) return [];
            var known = mind.Sightings.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
            var routes = Routes(mind.Place, known, actorId);
            foreach (var opt in Options(mind, identity, known, routes))
            {
                long score = Score(participant, opt.Rule, tick + opt.Route.Distance, opt.Route.Distance);
                if (score <= 0) continue;
                list.Add((opt.Rule.ActionId, opt.Target.TargetId, opt.Route.Place,
                    opt.Rule.Cost + opt.Route.Distance, opt.Rule.Duration, score));
            }
        }
        else
        {
            foreach (var store in targets.Values.OrderBy(t => t.Last.TargetId, StringComparer.Ordinal))
            {
                if (SensorTargetVisible?.Invoke(actorId, store.Last.TargetId, SiteOfTarget(store.Last.TargetId), tick) == false)
                    continue;
                if (!byResource.TryGetValue(store.Last.ResourceId, out var rules)) continue;
                foreach (var rule in rules)
                {
                    if (rule.AgreementOnly == true) continue;
                    if (EffectiveTargetUnits(store.Last.TargetId, store, tick) - store.Reserved < rule.Units ||
                        (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag))) continue;
                    if (participant.Avoid is { } avoid && avoid.Until > tick &&
                        avoid.TargetId == store.Last.TargetId && avoid.ActionId == rule.ActionId && avoid.Version == rule.Version)
                        continue;
                    long score = Score(participant, rule, tick, 0);
                    if (score <= 0) continue;
                    list.Add((rule.ActionId, store.Last.TargetId, "local", rule.Cost, rule.Duration, score));
                }
            }
        }

        return list
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Cost)
            .ThenBy(c => c.Duration)
            .ThenBy(c => c.ActionId, StringComparer.Ordinal)
            .ThenBy(c => c.TargetId, StringComparer.Ordinal)
            .Take(maxCandidates)
            .Select((c, i) => new DecisionCandidate(i + 1, c.ActionId, c.TargetId, c.Site, c.Cost, c.Duration, c.Score))
            .ToArray();
    }
}

internal sealed class DecisionPacketBook
{
    internal const string Schema = "{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"choice\"],\"properties\":{\"choice\":{\"type\":\"integer\"},\"reason\":{\"type\":\"string\",\"maxLength\":256}}}";
    private const int Capacity = 64;

    private sealed class Handle(DecisionPacket packet, Func<bool> stillCurrent)
    {
        internal readonly DecisionPacket Packet = packet with { LegalMoves = packet.LegalMoves.ToArray() };
        internal readonly Func<bool> StillCurrent = stillCurrent;
        internal byte[]? ResponseHash;
        internal DecisionReceipt? Receipt;
    }

    private readonly Dictionary<string, Handle> packets = new(StringComparer.Ordinal);
    private readonly Queue<string> oldest = new();

    public void Clear() { packets.Clear(); oldest.Clear(); }

    private readonly record struct EvidenceStamp(
        string? AutoFocus,
        long ActorObs,
        long PublicKnow,
        long ActorKnow,
        long ListenerObs,
        long ListenerKnow,
        long[]? GroupMem,
        int SocialVer,
        int AffectVer,
        long SensorsVer,
        long LifecycleVer,
        long ActorIdRev,
        long ListenerIdRev,
        long[]? GroupIdRevs,
        long DisplayNameVer,
        string TurnSession,
        long TurnRevision,
        long TurnTick)
    {
        private static bool SeqEqual(long[]? a, long[]? b) =>
            ReferenceEquals(a, b) || (a != null && b != null && a.AsSpan().SequenceEqual(b));

        public bool Equals(EvidenceStamp other) =>
            string.Equals(AutoFocus, other.AutoFocus, StringComparison.Ordinal) &&
            ActorObs == other.ActorObs &&
            PublicKnow == other.PublicKnow &&
            ActorKnow == other.ActorKnow &&
            ListenerObs == other.ListenerObs &&
            ListenerKnow == other.ListenerKnow &&
            SeqEqual(GroupMem, other.GroupMem) &&
            SocialVer == other.SocialVer &&
            AffectVer == other.AffectVer &&
            SensorsVer == other.SensorsVer &&
            LifecycleVer == other.LifecycleVer &&
            ActorIdRev == other.ActorIdRev &&
            ListenerIdRev == other.ListenerIdRev &&
            SeqEqual(GroupIdRevs, other.GroupIdRevs) &&
            DisplayNameVer == other.DisplayNameVer &&
            string.Equals(TurnSession, other.TurnSession, StringComparison.Ordinal) &&
            TurnRevision == other.TurnRevision &&
            TurnTick == other.TurnTick;

        public override int GetHashCode()
        {
            var h = new HashCode();
            h.Add(AutoFocus, StringComparer.Ordinal);
            h.Add(ActorObs);
            h.Add(PublicKnow);
            h.Add(ActorKnow);
            h.Add(ListenerObs);
            h.Add(ListenerKnow);
            h.Add(SocialVer);
            h.Add(AffectVer);
            h.Add(SensorsVer);
            h.Add(LifecycleVer);
            h.Add(ActorIdRev);
            h.Add(ListenerIdRev);
            h.Add(DisplayNameVer);
            h.Add(TurnSession, StringComparer.Ordinal);
            h.Add(TurnRevision);
            h.Add(TurnTick);
            return h.ToHashCode();
        }
    }

    public DecisionPacket Prepare(string world, DecisionRequest request, Behavior behavior, ActorIdentities ids,
        Deliberation? deliberation, PersonalMemory? memory, Social? social,
        AffectBook? affect, Func<string, string, long, bool> listenerCanSee,
        IReadOnlySet<string>? domains, Func<ContextQuery, ContextQuery> project,
        SensorsBook? sensors = null,
        Func<long>? lifecycleVersion = null,
        Func<(string Session, long Revision, long Tick)>? turnContextStamp = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (request.ListenerId != null)
        {
            ModuleCatalog.CheckId(request.ListenerId, "listenerId");
            if (ids.Resolve(new(ActorId: request.ListenerId)) == null)
                throw new ArgumentException("Unknown listener.");
        }
        if (request.Tick != behavior.Now || request.Tick < 0)
            throw new ArgumentException("Use the current behavior simulation tick.");
        if (request.MaxCandidates is < 1 or > 32 || request.MaxEvidence is < 0 or > 16 || request.MaxContacts is < 0 or > 128)
            throw new ArgumentException("MaxCandidates must be 1..32, MaxEvidence 0..16, and MaxContacts 0..128.");

        var listeners = request.AdditionalListeners?.ToArray();
        var selected = request.Domains?.ToArray();
        var excluded = request.ExcludeDomains?.ToArray();
        string id = Guid.NewGuid().ToString("N");
        (long GoalRevision, DecisionCandidate[] Legal, string? AutoFocus, ContextQuery Query,
            Disposition? Personality, AffectSnapshot? AffectSnap, SensorContactView[]? VisibleContacts,
            int? OmittedContacts)
            EvaluateEnvelope()
        {
            var legal = behavior.LegalCandidates(request.ActorId, ids, request.MaxCandidates);
            var goal = deliberation?.Goal(request.ActorId);
            string? autoFocus = request.Question == null ? behavior.DecisionFocus(request.ActorId, goal, legal) : null;
            string question = request.Question ?? "?";
            var query = project(new(request.ActorId, question, request.Tick, request.ListenerId,
                Limit: Math.Max(1, request.MaxEvidence), MaxBytes: request.MaxBytes)
            {
                Automatic = request.Question == null, AutoFocus = autoFocus, Domains = selected, ExcludeDomains = excluded, ReportFields = request.ReportFields, AdditionalListeners = listeners,
                EpisodeId = request.EpisodeId, Practice = request.Practice
            });
            var personality = social?.PersonalityOf(request.ActorId);
            var affectSnap = listeners == null ? affect?.SnapshotFor(request.ActorId, request.Tick,
                request.ListenerId, listenerCanSee ?? ((_, _, _) => false)) : null;
            SensorContactView[]? visibleContacts = null;
            int? omittedContacts = null;
            if (sensors != null)
            {
                visibleContacts = sensors.VisibleContactsForDecision(
                    request.ActorId, request.ListenerId, request.Tick, ids, request.MaxContacts, out int omitted, listeners);
                omittedContacts = omitted;
            }
            return (goal?.Revision ?? 0, legal, autoFocus, query, personality, affectSnap, visibleContacts, omittedContacts);
        }

        Evidence[] BuildEvidence(ContextQuery query)
        {
            var retrieval = new ContextRetrieval(world, request.MaxEvidence == 0 ? null : memory, query, domains,
                request.MaxEvidence == 0 ? null : social, request.MaxEvidence == 0 ? null : sensors, ids);
            return request.MaxEvidence == 0 ? [] : retrieval.Compile(retrieval.Search()).Evidence;
        }

        byte[] EnvelopeDigest(long goalRevision, DecisionCandidate[] legal, Disposition? personality,
            AffectSnapshot? affectSnap, SensorContactView[]? visibleContacts, int? omittedContacts) =>
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                id,
                world,
                request.ActorId,
                request.Tick,
                goalRevision,
                legal,
                personality,
                affectSnap,
                visibleContacts,
                omittedContacts,
                actorRevision = ids.Resolve(new(ActorId: request.ActorId))?.Revision,
                listenerRevision = request.ListenerId == null ? null : ids.Resolve(new(ActorId: request.ListenerId))?.Revision,
                groupRevisions = listeners?.Select(who => ids.Resolve(new(ActorId: who))?.Revision),
                definitions = legal.Select(m => behavior.DecisionVersion(m.ActionId)),
                commitments = behavior.DecisionGoals(request.ActorId)
            }, EngineSession.Json));

        byte[] EvidenceDigest(Evidence[] rows) =>
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows, EngineSession.Json));

        EvidenceStamp CaptureEvidenceStamp(string? autoFocus)
        {
            long[]? groupMem = null;
            long[]? groupIdRevs = null;
            if (listeners != null)
            {
                groupMem = new long[listeners.Length * 2];
                groupIdRevs = new long[listeners.Length];
                for (int i = 0; i < listeners.Length; i++)
                {
                    string l = listeners[i];
                    groupMem[i * 2] = memory?.ObservationVersion(l) ?? 0;
                    groupMem[i * 2 + 1] = memory?.KnowledgeVersion(l) ?? 0;
                    groupIdRevs[i] = ids.Resolve(new(ActorId: l))?.Revision ?? 0;
                }
            }
            var (turnSession, turnRevision, turnTick) = turnContextStamp?.Invoke() ?? ("", 0L, -1L);
            return new(
                autoFocus,
                memory?.ObservationVersion(request.ActorId) ?? 0,
                memory?.PublicKnowledgeVersion ?? 0,
                memory?.KnowledgeVersion(request.ActorId) ?? 0,
                request.ListenerId == null ? 0 : memory?.ObservationVersion(request.ListenerId) ?? 0,
                request.ListenerId == null ? 0 : memory?.KnowledgeVersion(request.ListenerId) ?? 0,
                groupMem,
                social?.EvidenceVersion ?? 0,
                affect?.EvidenceVersion ?? 0,
                sensors?.EvidenceVersion ?? 0,
                lifecycleVersion?.Invoke() ?? 0,
                ids.Resolve(new(ActorId: request.ActorId))?.Revision ?? 0,
                request.ListenerId == null ? 0 : ids.Resolve(new(ActorId: request.ListenerId))?.Revision ?? 0,
                groupIdRevs,
                ids.DisplayNameVersion,
                turnSession,
                turnRevision,
                turnTick);
        }

        var env = EvaluateEnvelope();
        var evidence = BuildEvidence(env.Query);
        var packet = new DecisionPacket(id, world, request.ActorId, request.Tick, env.GoalRevision, env.Legal, evidence, Schema, env.Personality)
        {
            Affect = env.AffectSnap,
            VisibleContacts = env.VisibleContacts,
            OmittedContacts = env.OmittedContacts
        };
        var preparedEnvelopeDigest = EnvelopeDigest(env.GoalRevision, env.Legal, env.Personality, env.AffectSnap, env.VisibleContacts, env.OmittedContacts);
        var preparedEvidenceDigest = EvidenceDigest(evidence);
        var lastEvidenceStamp = CaptureEvidenceStamp(env.AutoFocus);
        if (oldest.Count == Capacity) packets.Remove(oldest.Dequeue());
        oldest.Enqueue(id);
        packets.Add(id, new(packet, () =>
        {
            var curEnv = EvaluateEnvelope();
            if (!preparedEnvelopeDigest.AsSpan().SequenceEqual(
                    EnvelopeDigest(curEnv.GoalRevision, curEnv.Legal, curEnv.Personality, curEnv.AffectSnap, curEnv.VisibleContacts, curEnv.OmittedContacts)))
                return false;
            if (request.MaxEvidence == 0)
                return true;
            var curStamp = request.EpisodeId == null ? CaptureEvidenceStamp(curEnv.AutoFocus) : default;
            if (request.EpisodeId == null && curStamp.Equals(lastEvidenceStamp))
                return true;
            var curEvidence = BuildEvidence(curEnv.Query);
            if (!preparedEvidenceDigest.AsSpan().SequenceEqual(EvidenceDigest(curEvidence)))
                return false;
            if (request.EpisodeId == null)
                lastEvidenceStamp = curStamp;
            return true;
        }));
        return packet;
    }

    internal string? ActorFor(string packetId) =>
        packets.TryGetValue(packetId, out var handle) ? handle.Packet.ActorId : null;

    public DecisionReceipt Resolve(DecisionProposal proposal, Behavior behavior, Func<string, bool> isUnavailable) =>
        Resolve(proposal, behavior, isUnavailable, out _);

    internal DecisionReceipt Resolve(DecisionProposal proposal, Behavior behavior, Func<string, bool> isUnavailable, out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(proposal);
        if (string.IsNullOrWhiteSpace(proposal.PacketId) || !packets.TryGetValue(proposal.PacketId, out var handle))
            throw new ArgumentException("Unknown, expired, or superseded decision packet.");
        if (proposal.Response == null || proposal.Response.Length > 4096)
            throw new ArgumentException("Supply at most 4096 characters of model JSON output.");

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(proposal.Response));
        if (handle.Receipt != null)
        {
            if (!hash.AsSpan().SequenceEqual(handle.ResponseHash))
                throw new InvalidOperationException("Decision packet already resolved with a different response.");
            replayed = true;
            return handle.Receipt;
        }

        if (isUnavailable(handle.Packet.ActorId))
            throw new InvalidOperationException("Actor is inactive or departed.");
        if (behavior.Now != handle.Packet.Tick)
            throw new ArgumentException("Stale decision packet: simulation clock has advanced.");

        if (!handle.StillCurrent())
            throw new InvalidOperationException("Stale decision packet: evidence or legal choices changed.");
        int choice;
        string? reason = null;
        try
        {
            using var doc = JsonDocument.Parse(proposal.Response);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Decision proposal must be a JSON object.");
            bool hasChoice = false;
            choice = 0;
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in root.EnumerateObject())
            {
                if (!seenKeys.Add(prop.Name))
                    throw new ArgumentException($"Duplicate field '{prop.Name}' in decision proposal.");
                if (prop.Name == "choice")
                {
                    if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetInt32(out choice))
                        throw new ArgumentException("Decision choice must be an integer.");
                    hasChoice = true;
                }
                else if (prop.Name == "reason")
                {
                    if (prop.Value.ValueKind != JsonValueKind.String)
                        throw new ArgumentException("Decision reason must be a string.");
                    reason = prop.Value.GetString();
                    if (reason != null && reason.Length > 256)
                        throw new ArgumentException("Decision reason exceeds 256 characters.");
                }
                else
                {
                    throw new ArgumentException($"Unsupported field '{prop.Name}' in decision proposal.");
                }
            }
            if (!hasChoice)
                throw new ArgumentException("Decision proposal requires an integer 'choice' field.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("Invalid JSON in decision proposal.", ex);
        }

        if (choice < 0 || choice > handle.Packet.LegalMoves.Length)
            throw new ArgumentException("Proposed decision choice is outside the legal candidate set.");

        var selected = choice == 0 ? null : handle.Packet.LegalMoves[choice - 1];
        var receipt = new DecisionReceipt(handle.Packet.PacketId, choice == 0 ? "abstained" : "accepted", selected, reason);
        handle.ResponseHash = hash;
        handle.Receipt = receipt;
        return receipt;
    }
}
