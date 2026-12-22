using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record DecisionRequest(string ActorId, long Tick, int MaxCandidates = 8, int MaxEvidence = 5, string? ListenerId = null)
{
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
                long score = Score(participant, opt.Rule, tick, opt.Route.Distance);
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

    private sealed class Handle(DecisionPacket packet)
    {
        internal readonly DecisionPacket Packet = packet;
        internal byte[]? ResponseHash;
        internal DecisionReceipt? Receipt;
    }

    private readonly Dictionary<string, Handle> packets = new(StringComparer.Ordinal);
    private readonly Queue<string> oldest = new();

    public void Clear() { packets.Clear(); oldest.Clear(); }

    public DecisionPacket Prepare(string world, DecisionRequest request, Behavior behavior, ActorIdentities ids,
        Deliberation? deliberation, PersonalMemory? memory, Social? social,
        AffectBook? affect = null, Func<string, string, long, bool>? listenerCanSee = null,
        SensorsBook? sensors = null)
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

        var legal = behavior.LegalCandidates(request.ActorId, ids, request.MaxCandidates);
        long goalRevision = deliberation?.Goal(request.ActorId)?.Revision ?? 0;
        Disposition? personality = social?.PersonalityOf(request.ActorId);

        Evidence[] evidence = [];
        if (request.MaxEvidence > 0 && memory != null)
        {
            var q = new ContextQuery(request.ActorId, "decision", request.Tick, ListenerId: request.ListenerId);
            evidence = memory.Visible(q)
                .OrderByDescending(e => e.Tick)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Take(request.MaxEvidence)
                .ToArray();
        }

        var affectSnap = affect?.SnapshotFor(request.ActorId, request.Tick, request.ListenerId,
            listenerCanSee ?? ((_, _, _) => false));
        SensorContactView[]? visibleContacts = null;
        int? omittedContacts = null;
        if (sensors != null)
        {
            visibleContacts = sensors.VisibleContactsForDecision(
                request.ActorId, request.ListenerId, request.Tick, ids, request.MaxContacts, out int omitted);
            omittedContacts = omitted;
        }

        string id = Guid.NewGuid().ToString("N");
        if (oldest.Count == Capacity) packets.Remove(oldest.Dequeue());
        oldest.Enqueue(id);
        var packet = new DecisionPacket(id, world, request.ActorId, request.Tick, goalRevision, legal, evidence, Schema, personality)
        {
            Affect = affectSnap,
            VisibleContacts = visibleContacts,
            OmittedContacts = omittedContacts
        };
        packets.Add(id, new(packet));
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
