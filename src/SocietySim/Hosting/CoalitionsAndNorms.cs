namespace SocietySim.Hosting;

public sealed record CoalitionFormRequest(
    string EventId,
    long Tick,
    string CoalitionId,
    string FounderId,
    string Kind,
    string? Site = null,
    string? Purpose = null);

public sealed record CoalitionPledgeRequest(
    string EventId,
    long Tick,
    string CoalitionId,
    string ActorId,
    string Kind);

public sealed record CoalitionActionRequest(
    string EventId,
    long Tick,
    string CoalitionId,
    string ActorId,
    string ActionId,
    string Kind,
    string? TargetActor = null,
    string? Group = null,
    string? Site = null,
    string? Good = null,
    long? MinWage = null,
    long? UntilTick = null);

public sealed record NormRuleRequest(
    string EventId,
    long Tick,
    string NormId,
    string Kind,
    int TrustPenalty,
    int AffinityPenalty,
    int OstracismThreshold,
    string Description,
    string? CoalitionId = null,
    string? ActorId = null,
    string? Site = null);

public sealed record NormBreachRequest(
    string EventId,
    long Tick,
    string NormId,
    string ObserverId,
    string OffenderId,
    string EvidenceId,
    string? Site = null);

public sealed record CoalitionQuery(
    string? CoalitionId = null,
    string? ActorId = null,
    string? TargetActor = null,
    long? AsOfTick = null);

public sealed record CoalitionView(
    string CoalitionId,
    string Kind,
    string FounderId,
    string? Site,
    string? Purpose,
    string[] ActiveMembers,
    bool Dissolved,
    long CreatedTick,
    long? DissolvedTick);

public sealed record CoalitionActionView(
    string ActionId,
    string CoalitionId,
    string Kind,
    string DeclaredBy,
    string TargetActor,
    string? Group,
    string? Site,
    string? Good,
    long? MinWage,
    long StartTick,
    long? UntilTick,
    long? EndedTick,
    bool Active);

public sealed record NormRuleView(
    string NormId,
    string Kind,
    string? CoalitionId,
    string? Site,
    int TrustPenalty,
    int AffinityPenalty,
    int OstracismThreshold,
    string Description);

public sealed record NormBreachView(
    string EventId,
    long Tick,
    string NormId,
    string ObserverId,
    string OffenderId,
    string EvidenceId,
    string Basis,
    string? Site,
    int AppliedTrustPenalty,
    int AppliedAffinityPenalty);

public sealed record OstracismView(
    string ObserverId,
    string OffenderId,
    string NormId,
    int BreachCount,
    int Threshold);

public sealed record CoalitionStatusView(
    long Tick,
    CoalitionView[] Coalitions,
    CoalitionActionView[] Actions,
    NormRuleView[] Norms,
    NormBreachView[] Breaches,
    OstracismView[] Ostracisms);

internal sealed record CoalitionJournalEntry(
    CoalitionFormRequest? Form = null,
    CoalitionPledgeRequest? Pledge = null,
    CoalitionActionRequest? Action = null,
    NormRuleRequest? Norm = null,
    NormBreachRequest? Breach = null,
    int? SocialCount = null,
    int? LifecycleCount = null);

internal sealed record CoalitionsImage(CoalitionJournalEntry[] Events);

internal sealed class CoalitionsBook
{
    private const long MaxTick = 1_000_000_000_000;

    private sealed class CoalitionState(CoalitionFormRequest form, int founderDepSeq)
    {
        public string CoalitionId { get; } = form.CoalitionId;
        public string Kind { get; } = form.Kind;
        public string FounderId { get; } = form.FounderId;
        public string? Site { get; } = form.Site;
        public string? Purpose { get; } = form.Purpose;
        public long CreatedTick { get; } = form.Tick;
        public bool Dissolved { get; set; }
        public long? DissolvedTick { get; set; }
        public Dictionary<string, int> Members { get; } = new(StringComparer.Ordinal) { [form.FounderId] = founderDepSeq };
        // Rebuilt from the journal. Lets a clock that is catching up see who belonged at an earlier tick.
        private readonly List<(string ActorId, int Seq, long From, long? To)> terms = [(form.FounderId, founderDepSeq, form.Tick, null)];

        public void Join(string actorId, int seq, long tick)
        {
            Members[actorId] = seq;
            terms.Add((actorId, seq, tick, null));
        }

        public void Leave(string actorId, int seq, long tick)
        {
            Members.Remove(actorId);
            int open = terms.FindLastIndex(t => t.ActorId == actorId && t.Seq == seq && t.To == null);
            terms[open] = terms[open] with { To = tick };
        }

        public bool WasActiveMember(string actorId, long atTick, Func<string, int?> activeDepSeq) =>
            activeDepSeq(actorId) is int seq &&
            terms.Any(t => t.ActorId == actorId && t.Seq == seq && t.From <= atTick && (t.To == null || atTick < t.To));

        public bool IsActiveMember(string actorId, Func<string, int?> activeDepSeq) =>
            Members.TryGetValue(actorId, out int joinedSeq) &&
            activeDepSeq(actorId) is int currentSeq &&
            currentSeq == joinedSeq;

        public IEnumerable<string> ActiveMembers(Func<string, int?> activeDepSeq) =>
            Members.Where(kv => activeDepSeq(kv.Key) is int currentSeq && currentSeq == kv.Value)
                   .Select(kv => kv.Key);

        public CoalitionView View(Func<string, int?> activeDepSeq) =>
            new(CoalitionId, Kind, FounderId, Site, Purpose,
                ActiveMembers(activeDepSeq).Order(StringComparer.Ordinal).ToArray(),
                Dissolved, CreatedTick, DissolvedTick);
    }

    private sealed class ActionState(CoalitionActionRequest req)
    {
        public string ActionId { get; } = req.ActionId;
        public string CoalitionId { get; } = req.CoalitionId;
        public string Kind { get; } = req.Kind;
        public string DeclaredBy { get; } = req.ActorId;
        public string TargetActor { get; } = req.TargetActor!;
        public string? Group { get; } = req.Group;
        public string? Site { get; } = req.Site;
        public string? Good { get; } = req.Good;
        public long? MinWage { get; } = req.MinWage;
        public long StartTick { get; } = req.Tick;
        public long? UntilTick { get; } = req.UntilTick;
        public long? EndedTick { get; set; }

        public bool IsActive(CoalitionState coalition, long atTick) =>
            atTick >= StartTick &&
            (!coalition.Dissolved || (coalition.DissolvedTick is long dt && atTick < dt)) &&
            (EndedTick == null || atTick < EndedTick.Value) &&
            (UntilTick == null || atTick < UntilTick.Value);

        public CoalitionActionView View(CoalitionState coalition, long atTick) =>
            new(ActionId, CoalitionId, Kind, DeclaredBy, TargetActor, Group, Site, Good, MinWage,
                StartTick, UntilTick, EndedTick, IsActive(coalition, atTick));
    }

    private readonly List<CoalitionJournalEntry> ordered = [];
    private readonly Dictionary<string, CoalitionJournalEntry> byEventId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CoalitionState> coalitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActionState> actions = new(StringComparer.Ordinal);
    private readonly List<ActionState> actionOrder = [];
    private readonly Dictionary<string, NormRuleRequest> norms = new(StringComparer.Ordinal);
    private readonly List<NormRuleRequest> normOrder = [];
    private readonly List<NormBreachView> breaches = [];
    private readonly HashSet<(string NormId, string ObserverId, string OffenderId, string EvidenceId)> citedEvidence = [];
    private readonly Dictionary<(string ObserverId, string OffenderId), (int TrustPenalty, int AffinityPenalty)> totalPenalties = [];
    private readonly Dictionary<(string ObserverId, string OffenderId, string NormId), int> breachCounts = [];
    private readonly Dictionary<(string ObserverId, string OffenderId, string NormId), OstracismView> ostracisms = [];
    private readonly Dictionary<(string ObserverId, string OffenderId), long> ostracizedPairs = [];
    private readonly Dictionary<string, HashSet<string>> normTargets = new(StringComparer.Ordinal);

    public long Tick { get; private set; }
    internal bool HasEvent(string eventId) => byEventId.ContainsKey(eventId);
    internal string[] ReferencedEvidenceIds() =>
        breaches.Select(b => b.EvidenceId).Distinct(StringComparer.Ordinal).ToArray();

    private static void CheckTick(long tick)
    {
        if (tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative coalition tick within bounds.");
    }

    private bool CheckIdempotent(string eventId, CoalitionJournalEntry desired)
    {
        if (!byEventId.TryGetValue(eventId, out var prior)) return true;
        if (prior.Form != desired.Form || prior.Pledge != desired.Pledge ||
            prior.Action != desired.Action || prior.Norm != desired.Norm ||
            prior.Breach != desired.Breach)
            throw new InvalidOperationException($"Coalition event ID '{eventId}' already identifies a different action.");
        return false;
    }

    private static int RequireKnownActive(
        string actorId,
        string label,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq)
    {
        ModuleCatalog.CheckId(actorId, label);
        if (!isKnownActor(actorId))
            throw new ArgumentException($"Unknown actor '{actorId}'.");
        if (activeDepSeq(actorId) is not int depSeq)
            throw new ArgumentException($"Actor '{actorId}' has exited, migrated, or died.");
        return depSeq;
    }

    public bool Form(
        CoalitionFormRequest input,
        Social social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CoalitionId, "coalitionId");
        ModuleCatalog.CheckId(input.FounderId, "founderId");
        if (input.Kind is not ("clique" or "guild" or "union" or "bloc" or "association"))
            throw new ArgumentException("Select coalition kind clique, guild, union, bloc, or association.");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        if (input.Purpose != null && (string.IsNullOrWhiteSpace(input.Purpose) || input.Purpose.Length > 512))
            throw new ArgumentException("Supply non-empty coalition purpose up to 512 characters.");
        CheckTick(input.Tick);

        var entry = new CoalitionJournalEntry(Form: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Coalition tick cannot move backward.");
        if (!restore && (input.Tick < social.Tick || input.Tick < lifecycleTick))
            throw new ArgumentException("Coalition tick precedes social or lifecycle clock.");
        int founderDepSeq = RequireKnownActive(input.FounderId, "founderId", isKnownActor, activeDepSeq);
        if (coalitions.ContainsKey(input.CoalitionId))
            throw new InvalidOperationException($"Coalition '{input.CoalitionId}' already exists.");

        coalitions.Add(input.CoalitionId, new(input, founderDepSeq));
        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        Tick = input.Tick;
        return true;
    }

    public bool Pledge(
        CoalitionPledgeRequest input,
        Social social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CoalitionId, "coalitionId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.Kind is not ("join" or "leave" or "dissolve"))
            throw new ArgumentException("Select pledge kind join, leave, or dissolve.");
        CheckTick(input.Tick);

        var entry = new CoalitionJournalEntry(Pledge: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Coalition tick cannot move backward.");
        if (!restore && (input.Tick < social.Tick || input.Tick < lifecycleTick))
            throw new ArgumentException("Coalition tick precedes social or lifecycle clock.");
        int actorDepSeq = RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);

        if (!coalitions.TryGetValue(input.CoalitionId, out var coalition))
            throw new ArgumentException($"Unknown coalition '{input.CoalitionId}'.");
        if (coalition.Dissolved)
            throw new InvalidOperationException($"Coalition '{input.CoalitionId}' is already dissolved.");

        switch (input.Kind)
        {
            case "join":
                if (coalition.IsActiveMember(input.ActorId, activeDepSeq))
                    throw new InvalidOperationException("Actor is already a member of this coalition.");
                coalition.Join(input.ActorId, actorDepSeq, input.Tick);
                break;
            case "leave":
                if (!coalition.IsActiveMember(input.ActorId, activeDepSeq))
                    throw new InvalidOperationException("Actor is not an active member of this coalition.");
                coalition.Leave(input.ActorId, actorDepSeq, input.Tick);
                if (!coalition.ActiveMembers(activeDepSeq).Any())
                {
                    coalition.Dissolved = true;
                    coalition.DissolvedTick = input.Tick;
                    EndCoalitionActions(coalition.CoalitionId, input.Tick);
                }
                break;
            case "dissolve":
                var effectiveMembers = coalition.ActiveMembers(activeDepSeq).ToHashSet(StringComparer.Ordinal);
                if (!effectiveMembers.Contains(input.ActorId))
                    throw new ArgumentException("Only an active coalition member may dissolve it.");
                bool canDissolve = input.ActorId == coalition.FounderId ||
                    effectiveMembers.Count <= 1 ||
                    !effectiveMembers.Contains(coalition.FounderId);
                if (!canDissolve)
                    throw new ArgumentException("Only the active founder (or sole remaining active member) may dissolve this coalition.");
                coalition.Dissolved = true;
                coalition.DissolvedTick = input.Tick;
                EndCoalitionActions(coalition.CoalitionId, input.Tick);
                break;
        }

        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        Tick = input.Tick;
        return true;
    }

    private void EndCoalitionActions(string coalitionId, long tick)
    {
        foreach (var act in actionOrder)
            if (act.CoalitionId == coalitionId && act.EndedTick == null &&
                (act.UntilTick == null || tick < act.UntilTick.Value))
                act.EndedTick = tick;
    }

    public bool DeclareAction(
        CoalitionActionRequest input,
        Social social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CoalitionId, "coalitionId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.ActionId, "actionId");
        if (input.Kind is not ("boycott" or "strike" or "endorse" or "endBoycott" or "endStrike" or "endEndorse"))
            throw new ArgumentException("Unsupported coalition action kind.");
        if (input.TargetActor != null) ModuleCatalog.CheckId(input.TargetActor, "targetActor");
        if (input.Group != null) ModuleCatalog.CheckId(input.Group, "group");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        if (input.Good != null) ModuleCatalog.CheckId(input.Good, "good");
        CheckTick(input.Tick);

        var entry = new CoalitionJournalEntry(Action: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Coalition tick cannot move backward.");
        if (!restore && (input.Tick < social.Tick || input.Tick < lifecycleTick))
            throw new ArgumentException("Coalition tick precedes social or lifecycle clock.");
        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);

        if (!coalitions.TryGetValue(input.CoalitionId, out var coalition))
            throw new ArgumentException($"Unknown coalition '{input.CoalitionId}'.");
        if (coalition.Dissolved)
            throw new InvalidOperationException("Dissolved coalitions cannot declare or modify collective actions.");
        if (!coalition.IsActiveMember(input.ActorId, activeDepSeq))
            throw new ArgumentException("Only active coalition members may declare or end collective actions.");

        if (input.Kind is "endBoycott" or "endStrike" or "endEndorse")
        {
            if (input.TargetActor != null || input.Group != null || input.Site != null ||
                input.Good != null || input.MinWage != null || input.UntilTick != null)
                throw new ArgumentException("Omit declaration filters when ending a coalition action.");
            string expectedKind = input.Kind switch
            {
                "endBoycott" => "boycott",
                "endStrike" => "strike",
                _ => "endorse"
            };
            if (!actions.TryGetValue(input.ActionId, out var target) ||
                target.CoalitionId != input.CoalitionId ||
                target.Kind != expectedKind)
                throw new ArgumentException("Matching coalition action was not found.");
            if (target.EndedTick != null)
                throw new InvalidOperationException("Coalition action is already ended.");
            target.EndedTick = input.Tick;
        }
        else
        {
            if (actions.ContainsKey(input.ActionId))
                throw new InvalidOperationException($"Coalition action ID '{input.ActionId}' already exists.");
            if (input.UntilTick is long until && (until <= input.Tick || until > MaxTick))
                throw new ArgumentException("Supply an exclusive untilTick greater than the declaration tick.");

            switch (input.Kind)
            {
                case "boycott":
                    if (input.TargetActor == null || input.TargetActor == input.ActorId || !isKnownActor(input.TargetActor))
                        throw new ArgumentException("Boycott requires a distinct bound targetActor.");
                    if (activeDepSeq(input.TargetActor) == null)
                        throw new ArgumentException("Boycott targetActor has exited, migrated, or died.");
                    if (input.Group != null || input.MinWage != null)
                        throw new ArgumentException("Boycott does not accept group or minWage filters.");
                    break;
                case "strike":
                    if (input.TargetActor == null || input.TargetActor == input.ActorId)
                        throw new ArgumentException("Strike requires a distinct target employer ID.");
                    if (input.Group != null || input.Good != null || (input.MinWage != null && input.MinWage <= 0))
                        throw new ArgumentException("Strike accepts only optional site, positive minWage, and untilTick.");
                    break;
                case "endorse":
                    if (input.TargetActor == null || !isKnownActor(input.TargetActor) || input.Group == null)
                        throw new ArgumentException("Endorse requires a bound candidate targetActor and group.");
                    if (activeDepSeq(input.TargetActor) == null)
                        throw new ArgumentException("Endorsed candidate targetActor has exited, migrated, or died.");
                    if (input.Site != null || input.Good != null || input.MinWage != null)
                        throw new ArgumentException("Endorse does not accept site, good, or minWage filters.");
                    break;
            }

            var created = new ActionState(input);
            actions.Add(created.ActionId, created);
            actionOrder.Add(created);
        }

        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        Tick = input.Tick;
        return true;
    }

    public bool DefineNorm(
        NormRuleRequest input,
        Social social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.NormId, "normId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        if (input.CoalitionId != null) ModuleCatalog.CheckId(input.CoalitionId, "coalitionId");
        if (input.ActorId != null) ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        CheckTick(input.Tick);
        if (input.TrustPenalty is < 0 or > 50 || input.AffinityPenalty is < 0 or > 50 ||
            (input.TrustPenalty == 0 && input.AffinityPenalty == 0))
            throw new ArgumentException("Supply norm trustPenalty/affinityPenalty in 0..50 with at least one positive penalty.");
        if (input.OstracismThreshold is < 1 or > 10)
            throw new ArgumentException("Supply ostracismThreshold in 1..10.");
        if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 512)
            throw new ArgumentException("Supply non-empty norm description up to 512 characters.");

        var entry = new CoalitionJournalEntry(Norm: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Coalition tick cannot move backward.");
        if (!restore && (input.Tick < social.Tick || input.Tick < lifecycleTick))
            throw new ArgumentException("Coalition tick precedes social or lifecycle clock.");
        if (norms.ContainsKey(input.NormId))
            throw new InvalidOperationException($"Norm rule '{input.NormId}' is already defined.");

        if (input.CoalitionId != null)
        {
            if (input.ActorId == null)
                throw new ArgumentException("Coalition-scoped norms require member actorId.");
            RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
            if (!coalitions.TryGetValue(input.CoalitionId, out var coalition))
                throw new ArgumentException($"Unknown coalition '{input.CoalitionId}'.");
            if (coalition.Dissolved)
                throw new InvalidOperationException("Dissolved coalitions cannot define norms.");
            if (!coalition.IsActiveMember(input.ActorId, activeDepSeq))
                throw new ArgumentException("Only active coalition members may define coalition norms.");
        }
        else if (input.ActorId != null)
        {
            RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        }

        norms.Add(input.NormId, input);
        normOrder.Add(input);
        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        Tick = input.Tick;
        return true;
    }

    public bool ReportBreach(
        NormBreachRequest input,
        Social social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, string, string, long, string?, string?, (string? Basis, string? CanonicalId)> evidenceBasis,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.NormId, "normId");
        ModuleCatalog.CheckId(input.ObserverId, "observerId");
        ModuleCatalog.CheckId(input.OffenderId, "offenderId");
        ModuleCatalog.CheckId(input.EvidenceId, "evidenceId");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        CheckTick(input.Tick);
        if (input.ObserverId == input.OffenderId)
            throw new ArgumentException("Observer and offender must be distinct actors.");

        var entry = new CoalitionJournalEntry(Breach: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Coalition tick cannot move backward.");
        if (!restore && (input.Tick < social.Tick || input.Tick < lifecycleTick))
            throw new ArgumentException("Coalition tick precedes social or lifecycle clock.");
        RequireKnownActive(input.ObserverId, "observerId", isKnownActor, activeDepSeq);
        RequireKnownActive(input.OffenderId, "offenderId", isKnownActor, activeDepSeq);

        if (!norms.TryGetValue(input.NormId, out var norm))
            throw new ArgumentException($"Unknown norm rule '{input.NormId}'.");
        if (norm.Site != null && input.Site != norm.Site)
            throw new ArgumentException("Norm breach site does not match norm rule site.");
        if (norm.CoalitionId != null)
        {
            if (!coalitions.TryGetValue(norm.CoalitionId, out var coalition))
                throw new ArgumentException($"Unknown coalition '{norm.CoalitionId}'.");
            if (coalition.Dissolved)
                throw new InvalidOperationException("Cannot report new breaches on a dissolved coalition norm.");
            if (!coalition.IsActiveMember(input.ObserverId, activeDepSeq))
                throw new ArgumentException("Observer must be an active member to enforce a coalition norm.");
        }

        var (basis, canonicalId) = evidenceBasis(input.ObserverId, input.OffenderId, input.EvidenceId, input.Tick, norm.Site, input.Site);
        if (basis is not ("witnessed" or "hearsay") || string.IsNullOrEmpty(canonicalId))
            throw new ArgumentException("Observer holds no valid firsthand or attributed evidence for this norm breach.");
        var citeKey = (input.NormId, input.ObserverId, input.OffenderId, canonicalId);
        if (!citedEvidence.Add(citeKey))
            throw new InvalidOperationException("This evidence has already been cited for this norm violation.");

        int appliedTrust = basis == "witnessed"
            ? norm.TrustPenalty
            : (norm.TrustPenalty > 0 ? Math.Max(1, norm.TrustPenalty / 2) : 0);
        int appliedAffinity = basis == "witnessed"
            ? norm.AffinityPenalty
            : (norm.AffinityPenalty > 0 ? Math.Max(1, norm.AffinityPenalty / 2) : 0);

        var edgeKey = (input.ObserverId, input.OffenderId);
        var prev = totalPenalties.GetValueOrDefault(edgeKey);
        totalPenalties[edgeKey] = (prev.TrustPenalty + appliedTrust, prev.AffinityPenalty + appliedAffinity);

        if (!normTargets.TryGetValue(input.ObserverId, out var targetSet))
            normTargets[input.ObserverId] = targetSet = new(StringComparer.Ordinal);
        targetSet.Add(input.OffenderId);

        var countKey = (input.ObserverId, input.OffenderId, input.NormId);
        int count = breachCounts.GetValueOrDefault(countKey) + 1;
        breachCounts[countKey] = count;
        if (count >= norm.OstracismThreshold)
        {
            ostracisms[countKey] = new(input.ObserverId, input.OffenderId, input.NormId, count, norm.OstracismThreshold);
            ostracizedPairs.TryAdd(edgeKey, input.Tick);
        }

        breaches.Add(new(input.EventId, input.Tick, input.NormId, input.ObserverId, input.OffenderId,
            input.EvidenceId, basis, input.Site ?? norm.Site, appliedTrust, appliedAffinity));
        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        Tick = input.Tick;
        return true;
    }

    internal bool IsOstracized(string observer, string offender) =>
        ostracizedPairs.ContainsKey((observer, offender));

    private bool WasOstracized(string observer, string offender, long atTick) =>
        ostracizedPairs.TryGetValue((observer, offender), out long since) && since <= atTick;

    // The next tick at which a clock catching up to the horizon meets different rules, or null once it is there.
    // Expiry changes the rules without a journal entry.
    internal long? NextChange(long after, long horizon)
    {
        if (after >= horizon) return null;
        int low = 0, high = ordered.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (EntryTick(ordered[mid]) > after) high = mid;
            else low = mid + 1;
        }
        long? next = low < ordered.Count ? EntryTick(ordered[low]) : null;
        foreach (var act in actionOrder)
            if (act.UntilTick is long until && until > after && until <= horizon && (next == null || until < next))
                next = until;
        return next;
    }

    private static long EntryTick(CoalitionJournalEntry e) =>
        e.Form?.Tick ?? e.Pledge?.Tick ?? e.Action?.Tick ?? e.Norm?.Tick ?? e.Breach!.Tick;

    internal (int TrustPenalty, int AffinityPenalty, bool Ostracized) NormImpact(string observer, string offender)
    {
        var pen = totalPenalties.GetValueOrDefault((observer, offender));
        return (pen.TrustPenalty, pen.AffinityPenalty, ostracizedPairs.ContainsKey((observer, offender)));
    }

    internal IEnumerable<string> NormTargets(string observer) =>
        normTargets.TryGetValue(observer, out var set) ? set : [];

    internal bool BlocksTrade(
        string actor,
        string counterparty,
        string? site,
        string? good,
        long tick,
        Func<string, int?> activeDepSeq)
    {
        if (actor == counterparty || activeDepSeq(actor) == null) return false;
        if (IsOstracized(actor, counterparty)) return true;
        foreach (var act in actionOrder)
        {
            if (act.Kind != "boycott" || act.TargetActor != counterparty) continue;
            var col = coalitions[act.CoalitionId];
            if (!act.IsActive(col, tick) || !col.IsActiveMember(actor, activeDepSeq)) continue;
            if ((act.Site == null || site == null || act.Site == site) &&
                (act.Good == null || good == null || act.Good == good))
                return true;
        }
        return false;
    }

    // Historical judges membership and ostracism at the tick too. Only a catching-up workday asks for it:
    // every other caller also reads present-day site and relationship rules, and must agree with them.
    internal bool BlocksUnrestricted(
        string actor,
        string counterparty,
        string? site,
        long tick,
        Func<string, int?> activeDepSeq,
        bool historical = false)
    {
        if (actor == counterparty || activeDepSeq(actor) == null) return false;
        if (historical ? WasOstracized(actor, counterparty, tick) : IsOstracized(actor, counterparty)) return true;
        foreach (var act in actionOrder)
        {
            if (act.Kind != "boycott" || act.Good != null || act.TargetActor != counterparty) continue;
            var col = coalitions[act.CoalitionId];
            if (!act.IsActive(col, tick) || !(historical
                ? col.WasActiveMember(actor, tick, activeDepSeq) : col.IsActiveMember(actor, activeDepSeq))) continue;
            if (act.Site == null || site == null || act.Site == site)
                return true;
        }
        return false;
    }

    internal bool BlocksSite(
        string actor,
        string site,
        long tick,
        Func<string, int?> activeDepSeq)
    {
        if (activeDepSeq(actor) == null) return false;
        foreach (var act in actionOrder)
        {
            if (act.Kind != "boycott" || act.Site != site) continue;
            var col = coalitions[act.CoalitionId];
            if (!act.IsActive(col, tick) || !col.IsActiveMember(actor, activeDepSeq)) continue;
            return true;
        }
        return false;
    }

    internal bool BlocksLabor(
        string worker,
        string employer,
        string? site,
        string? altSite,
        long wage,
        long tick,
        Func<string, int?> activeDepSeq,
        bool historical = false)
    {
        if (worker == employer || activeDepSeq(worker) == null) return false;
        if (historical ? WasOstracized(worker, employer, tick) : IsOstracized(worker, employer)) return true;
        foreach (var act in actionOrder)
        {
            if (act.TargetActor != employer || act.Kind is not ("strike" or "boycott")) continue;
            var col = coalitions[act.CoalitionId];
            if (!act.IsActive(col, tick) || !(historical
                ? col.WasActiveMember(worker, tick, activeDepSeq) : col.IsActiveMember(worker, activeDepSeq))) continue;
            bool siteMatch = act.Site == null || (site == null && altSite == null) ||
                act.Site == site || (altSite != null && act.Site == altSite);
            if (!siteMatch) continue;
            if (act.Kind == "strike" && (act.MinWage == null || wage < act.MinWage.Value))
                return true;
            if (act.Kind == "boycott" && act.Good == null)
                return true;
        }
        return false;
    }

    internal string? EndorsedCandidate(
        string actor,
        string group,
        long tick,
        Func<string, int?> activeDepSeq)
    {
        if (activeDepSeq(actor) == null) return null;
        ActionState? best = null;
        foreach (var act in actionOrder)
        {
            if (act.Kind != "endorse" || act.Group != group) continue;
            var col = coalitions[act.CoalitionId];
            if (!act.IsActive(col, tick) || !col.IsActiveMember(actor, activeDepSeq) || activeDepSeq(act.TargetActor) == null)
                continue;
            if (best == null || act.StartTick > best.StartTick ||
                (act.StartTick == best.StartTick && string.CompareOrdinal(act.ActionId, best.ActionId) < 0))
                best = act;
        }
        return best?.TargetActor;
    }

    public CoalitionStatusView View(CoalitionQuery? query, Func<string, int?> activeDepSeq)
    {
        var q = query ?? new();
        if (q.CoalitionId != null) ModuleCatalog.CheckId(q.CoalitionId, "coalitionId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.TargetActor != null) ModuleCatalog.CheckId(q.TargetActor, "targetActor");
        if (q.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        long asOf = q.AsOfTick ?? Tick;

        var cViews = coalitions.Values
            .Where(c => (q.CoalitionId == null || c.CoalitionId == q.CoalitionId) &&
                        (q.ActorId == null || c.IsActiveMember(q.ActorId, activeDepSeq)))
            .OrderBy(c => c.CoalitionId, StringComparer.Ordinal)
            .Select(c => c.View(activeDepSeq))
            .ToArray();

        var aViews = actionOrder
            .Where(a => (q.CoalitionId == null || a.CoalitionId == q.CoalitionId) &&
                        (q.ActorId == null || coalitions[a.CoalitionId].IsActiveMember(q.ActorId, activeDepSeq)) &&
                        (q.TargetActor == null || a.TargetActor == q.TargetActor))
            .Select(a => a.View(coalitions[a.CoalitionId], asOf))
            .ToArray();

        var nViews = normOrder
            .Where(n => q.CoalitionId == null || n.CoalitionId == q.CoalitionId)
            .Select(n => new NormRuleView(n.NormId, n.Kind, n.CoalitionId, n.Site, n.TrustPenalty,
                n.AffinityPenalty, n.OstracismThreshold, n.Description))
            .ToArray();

        var bViews = breaches
            .Where(b => (q.CoalitionId == null || norms[b.NormId].CoalitionId == q.CoalitionId) &&
                        (q.ActorId == null || b.ObserverId == q.ActorId) &&
                        (q.TargetActor == null || b.OffenderId == q.TargetActor))
            .ToArray();

        var oViews = ostracisms.Values
            .Where(o => (q.CoalitionId == null || norms[o.NormId].CoalitionId == q.CoalitionId) &&
                        (q.ActorId == null || o.ObserverId == q.ActorId) &&
                        (q.TargetActor == null || o.OffenderId == q.TargetActor))
            .OrderBy(o => o.ObserverId, StringComparer.Ordinal)
            .ThenBy(o => o.OffenderId, StringComparer.Ordinal)
            .ThenBy(o => o.NormId, StringComparer.Ordinal)
            .ToArray();

        return new(Tick, cViews, aViews, nViews, bViews, oViews);
    }

    public CoalitionsImage Capture() => new(ordered.ToArray());

    public static CoalitionsBook Restore(
        CoalitionsImage image,
        ActorIdentities ids,
        Social social,
        LifecycleBook? lifecycle,
        IReadOnlyDictionary<string, long> retiredWithoutExit,
        Func<string, string, string, long, string?, string?, int, (string? Basis, string? CanonicalId)> evidenceBasis)
    {
        if (image?.Events == null)
            throw new InvalidDataException("Missing coalitions checkpoint entries.");
        var book = new CoalitionsBook();
        var socEvents = social.EventsSnapshot();
        var lcEvents = lifecycle?.EventsSnapshot() ?? [];
        int socCursor = 0;
        int lcCursor = 0;
        var socExited = new HashSet<string>(StringComparer.Ordinal);
        var lcInactive = new Dictionary<string, bool>(StringComparer.Ordinal);
        var depCount = new Dictionary<string, int>(StringComparer.Ordinal);

        try
        {
            foreach (var row in image.Events)
            {
                if (row == null)
                    throw new InvalidDataException("Null coalition journal entry in checkpoint.");
                int setCount = (row.Form != null ? 1 : 0) + (row.Pledge != null ? 1 : 0) +
                               (row.Action != null ? 1 : 0) + (row.Norm != null ? 1 : 0) + (row.Breach != null ? 1 : 0);
                if (setCount != 1)
                    throw new InvalidDataException("Coalition journal entry must carry exactly one operation.");
                if (row.SocialCount is not int sc || row.LifecycleCount is not int lc)
                    throw new InvalidDataException("Missing cross-module event counters on coalition journal entry.");
                if (sc < socCursor || sc > socEvents.Length || lc < lcCursor || lc > lcEvents.Length)
                    throw new InvalidDataException("Coalition checkpoint module event counters are out of order.");

                long entryTick = row.Form?.Tick ?? row.Pledge?.Tick ?? row.Action?.Tick ?? row.Norm?.Tick ?? row.Breach!.Tick;

                while (socCursor < sc)
                {
                    var ev = socEvents[socCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Coalition social counter ahead of entry tick.");
                    if (ev.Kind == "exit")
                    {
                        socExited.Add(ev.ActorId);
                        depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    }
                }
                if (socCursor < socEvents.Length && socEvents[socCursor].Tick < entryTick)
                    throw new InvalidDataException("Coalition social counter trails prior social history.");

                while (lcCursor < lc)
                {
                    var ev = lcEvents[lcCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Coalition lifecycle counter ahead of entry tick.");
                    if (ev.Kind is "migrate" or "death")
                    {
                        lcInactive[ev.ActorId] = true;
                        depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    }
                    else if (ev.Kind is "seed" or "arrive")
                    {
                        lcInactive[ev.ActorId] = false;
                    }
                }
                if (lcCursor < lcEvents.Length && lcEvents[lcCursor].Tick < entryTick)
                    throw new InvalidDataException("Coalition lifecycle counter trails prior lifecycle history.");

                int? DepSeq(string a) =>
                    socExited.Contains(a) || lcInactive.GetValueOrDefault(a) ||
                    (retiredWithoutExit.TryGetValue(a, out long rt) && entryTick >= rt)
                        ? null
                        : depCount.GetValueOrDefault(a);

                if (row.Form is { } f)
                {
                    if (!book.Form(f, social, ids.Known, DepSeq, 0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate coalition form event in checkpoint.");
                }
                else if (row.Pledge is { } p)
                {
                    if (!book.Pledge(p, social, ids.Known, DepSeq, 0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate coalition pledge event in checkpoint.");
                }
                else if (row.Action is { } a)
                {
                    if (!book.DeclareAction(a, social, ids.Known, DepSeq, 0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate coalition action event in checkpoint.");
                }
                else if (row.Norm is { } n)
                {
                    if (!book.DefineNorm(n, social, ids.Known, DepSeq, 0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate coalition norm event in checkpoint.");
                }
                else if (row.Breach is { } b)
                {
                    if (!book.ReportBreach(b, social, ids.Known, DepSeq,
                        (obs, off, ev, at, reqSite, bSite) => evidenceBasis(obs, off, ev, at, reqSite, bSite, sc),
                        0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate coalition breach event in checkpoint.");
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid coalitions history in checkpoint.", ex);
        }
        return book;
    }
}
