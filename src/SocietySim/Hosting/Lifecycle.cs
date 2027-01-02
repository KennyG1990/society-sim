namespace SocietySim.Hosting;

public sealed record LifecycleEvent(string EventId, long Tick, string ActorId, string Kind,
    string? Stage = null, string? GuardianId = null, string? HomeSite = null, string? Reason = null,
    bool? NeedsCare = null, bool? CanWork = null);
public sealed record LifecycleQuery(string? ActorId = null, long? PeriodStart = null, long? PeriodEnd = null);
public sealed record ActorLifecycle(string ActorId, string Status, string Stage, bool NeedsCare, bool CanWork,
    string? GuardianId, string? HomeSite, long UpdatedTick);
public sealed record CareAssignment(string DependentId, string GuardianId, string? DependentSite,
    string? GuardianSite, long SinceTick);
public sealed record DemographicReport(long PeriodStart, long PeriodEnd, int Opening, int Births, int Arrivals,
    int Deaths, int Departures, int Closing, bool Reconciled);
public sealed record LifecycleView(ActorLifecycle[] Actors, CareAssignment[] Care, DemographicReport Demographics);
internal sealed record LifecycleImage(LifecycleEvent[] Events);

internal sealed class LifecycleBook
{
    private sealed class ActorState(string actorId, string status, string stage, bool needsCare, bool canWork,
        string? guardianId, string? homeSite, long updatedTick, long careSinceTick)
    {
        internal readonly string ActorId = actorId;
        internal string Status = status;
        internal string Stage = stage;
        internal bool NeedsCare = needsCare;
        internal bool CanWork = canWork;
        internal string? GuardianId = guardianId;
        internal string? HomeSite = homeSite;
        internal long UpdatedTick = updatedTick;
        internal long CareSinceTick = careSinceTick;
        internal ActorLifecycle View() => new(ActorId, Status, Stage, NeedsCare, CanWork, GuardianId, HomeSite, UpdatedTick);
    }

    private readonly Dictionary<string, ActorState> states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LifecycleEvent> history = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string DeceasedActor, long Tick, string? HomeSite, HashSet<string> Linked)> deathLinks = new(StringComparer.Ordinal);
    private readonly List<LifecycleEvent> ordered = [];
    private long lastTick;
    private long? seedTick;
    private bool nonSeedSeen;

    internal bool HasEvent(string id) => history.ContainsKey(id);
    internal bool IsDeceased(string actorId) => states.TryGetValue(actorId, out var s) && s.Status == "deceased";
    internal long? DiedAt(string actorId) => states.TryGetValue(actorId, out var s) && s.Status == "deceased" ? s.UpdatedTick : null;
    internal bool IsInactive(string actorId) => states.TryGetValue(actorId, out var s) && s.Status is "deceased" or "migrated";
    internal bool IsActiveTracked(string actorId) => states.TryGetValue(actorId, out var s) && s.Status == "active";
    internal bool HasActiveDependents(string actorId) =>
        states.Values.Any(d => d.Status == "active" && d.NeedsCare && d.GuardianId == actorId);
    internal int ActiveAtSiteCount(string siteId, long? asOfTick = null)
    {
        if (asOfTick == null || asOfTick.Value >= lastTick)
            return states.Values.Count(s => s.Status == "active" && s.HomeSite == siteId);
        long cutoff = asOfTick.Value;
        var replay = new Dictionary<string, (string Status, string? HomeSite)>(StringComparer.Ordinal);
        foreach (var ev in ordered)
        {
            if (ev.Tick > cutoff) break;
            replay.TryGetValue(ev.ActorId, out var prev);
            switch (ev.Kind)
            {
                case "seed":
                case "birth":
                    replay[ev.ActorId] = ("active", ev.HomeSite);
                    break;
                case "arrive":
                    replay[ev.ActorId] = ("active", ev.HomeSite ?? prev.HomeSite);
                    break;
                case "stage":
                case "assignGuardian":
                case "handoffCare":
                    if (prev.Status != null)
                        replay[ev.ActorId] = (prev.Status, ev.HomeSite ?? prev.HomeSite);
                    break;
                case "migrate":
                    replay[ev.ActorId] = ("migrated", ev.HomeSite ?? prev.HomeSite);
                    break;
                case "death":
                    replay[ev.ActorId] = ("deceased", ev.HomeSite ?? prev.HomeSite);
                    break;
            }
        }
        return replay.Values.Count(s => s.Status == "active" && s.HomeSite == siteId);
    }
    internal bool TryGetEvent(string eventId, out LifecycleEvent ev) => history.TryGetValue(eventId, out ev!);
    internal LifecycleEvent[] EventsSnapshot() => ordered.ToArray();
    internal int EventCount => ordered.Count;
    internal long LastTick => lastTick;
    internal string[] GuardianAndWardsOf(string actorId)
    {
        var related = new HashSet<string>(StringComparer.Ordinal);
        if (states.TryGetValue(actorId, out var s) && s.GuardianId != null &&
            states.TryGetValue(s.GuardianId, out var g) && g.Status == "active")
            related.Add(s.GuardianId);
        foreach (var dep in states.Values)
            if (dep.Status == "active" && dep.GuardianId == actorId)
                related.Add(dep.ActorId);
        return related.Order(StringComparer.Ordinal).ToArray();
    }
    internal bool TryGetDeathBereavement(string deathEventId, string actorId, long asOfTick, string? site, out string deceasedActor)
    {
        if (deathLinks.TryGetValue(deathEventId, out var info) && info.Tick <= asOfTick &&
            info.Linked.Contains(actorId) && (site == null || info.HomeSite == site))
        {
            deceasedActor = info.DeceasedActor;
            return true;
        }
        deceasedActor = "";
        return false;
    }
    internal long CurrentTick => lastTick;
    internal (bool Active, string? HomeSite) ActiveActorInfo(string actorId) =>
        states.TryGetValue(actorId, out var s) && s.Status == "active" ? (true, s.HomeSite) : (false, null);
    internal bool IsMigrated(string actorId) => states.TryGetValue(actorId, out var s) && s.Status == "migrated";
    internal string? DeathHomeSite(string deathEventId) =>
        deathLinks.TryGetValue(deathEventId, out var info) ? info.HomeSite : null;
    internal bool CanWork(string actorId) => !states.TryGetValue(actorId, out var s) || (s.Status == "active" && s.CanWork);
    internal bool NeedsCare(string actorId) => states.TryGetValue(actorId, out var s) && s.Status == "active" && s.NeedsCare;
    internal ActorLifecycle? StateOf(string actorId) => states.TryGetValue(actorId, out var s) ? s.View() : null;
    internal ActorLifecycle[] StatesDuringTick(string actorId, long atTick)
    {
        ActorLifecycle? cur = null;
        var seen = new List<ActorLifecycle>();
        bool addedPreTick = false;
        foreach (var ev in ordered)
        {
            if (ev.Tick > atTick) break;
            if (ev.ActorId != actorId) continue;
            if (ev.Tick == atTick && cur != null && !addedPreTick)
            {
                seen.Add(cur);
                addedPreTick = true;
            }
            cur = ev.Kind switch
            {
                "seed" => new ActorLifecycle(actorId, "active", ev.Stage ?? "adult", ev.NeedsCare ?? false,
                    ev.CanWork ?? !(ev.NeedsCare ?? false), ev.GuardianId, ev.HomeSite, ev.Tick),
                "birth" => new ActorLifecycle(actorId, "active", ev.Stage ?? "infant", ev.NeedsCare ?? true,
                    ev.CanWork ?? false, ev.GuardianId, ev.HomeSite, ev.Tick),
                "arrive" => cur == null
                    ? new ActorLifecycle(actorId, "active", ev.Stage ?? "adult", ev.NeedsCare ?? false,
                        ev.CanWork ?? !(ev.NeedsCare ?? false), ev.GuardianId, ev.HomeSite, ev.Tick)
                    : cur with
                    {
                        Status = "active",
                        Stage = ev.Stage ?? cur.Stage,
                        HomeSite = ev.HomeSite ?? cur.HomeSite,
                        NeedsCare = ev.NeedsCare ?? cur.NeedsCare,
                        CanWork = ev.CanWork ?? !(ev.NeedsCare ?? cur.NeedsCare),
                        GuardianId = (ev.NeedsCare ?? cur.NeedsCare) ? (ev.GuardianId ?? cur.GuardianId) : null,
                        UpdatedTick = ev.Tick
                    },
                "stage" when cur != null => cur with
                {
                    Stage = ev.Stage ?? cur.Stage,
                    NeedsCare = ev.NeedsCare ?? cur.NeedsCare,
                    CanWork = ev.CanWork ?? !(ev.NeedsCare ?? cur.NeedsCare),
                    GuardianId = (ev.NeedsCare ?? cur.NeedsCare) ? (ev.GuardianId ?? cur.GuardianId) : null,
                    HomeSite = ev.HomeSite ?? cur.HomeSite,
                    UpdatedTick = ev.Tick
                },
                "assignGuardian" when cur != null => cur with
                {
                    NeedsCare = true,
                    CanWork = false,
                    GuardianId = ev.GuardianId ?? cur.GuardianId,
                    HomeSite = ev.HomeSite ?? cur.HomeSite,
                    UpdatedTick = ev.Tick
                },
                "handoffCare" when cur != null => cur with
                {
                    GuardianId = ev.GuardianId ?? cur.GuardianId,
                    HomeSite = ev.HomeSite ?? cur.HomeSite,
                    UpdatedTick = ev.Tick
                },
                "migrate" when cur != null => cur with
                {
                    Status = "migrated",
                    CanWork = false,
                    GuardianId = null,
                    HomeSite = ev.HomeSite ?? cur.HomeSite,
                    UpdatedTick = ev.Tick
                },
                "death" when cur != null => cur with
                {
                    Status = "deceased",
                    NeedsCare = false,
                    CanWork = false,
                    GuardianId = null,
                    UpdatedTick = ev.Tick
                },
                _ => cur
            };
            if (ev.Tick == atTick && cur != null && !seen.Contains(cur))
                seen.Add(cur);
        }
        if (cur != null && !addedPreTick && !seen.Contains(cur))
            seen.Add(cur);
        return seen.ToArray();
    }
    internal long? BirthTickOf(string actorId)
    {
        foreach (var ev in ordered)
            if (ev.ActorId == actorId && ev.Kind == "birth")
                return ev.Tick;
        return null;
    }
    internal long? FirstEntryTickOf(string actorId)
    {
        foreach (var ev in ordered)
            if (ev.ActorId == actorId && ev.Kind is "birth" or "arrive" or "seed")
                return ev.Tick;
        return null;
    }
    internal (string DeceasedActor, long DiedAt, string? HomeSite, HashSet<string> Linked)[] RecentDeaths(long sinceTick, long asOfTick) =>
        deathLinks.Values
            .Where(d => d.Tick >= sinceTick && d.Tick <= asOfTick)
            .OrderBy(d => d.Tick)
            .ThenBy(d => d.DeceasedActor, StringComparer.Ordinal)
            .Select(d => (d.DeceasedActor, d.Tick, d.HomeSite, new HashSet<string>(d.Linked, StringComparer.Ordinal)))
            .ToArray();
    internal ActorLifecycle[] UncoveredDependents() =>
        states.Values
            .Where(s => s.Status == "active" && s.NeedsCare && s.GuardianId == null)
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .Select(s => s.View())
            .ToArray();
    internal ActorLifecycle[] NonWorkingActiveActors() =>
        states.Values
            .Where(s => s.Status == "active" && !s.CanWork)
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .Select(s => s.View())
            .ToArray();

    private static void Check(bool ok, string msg = "Invalid lifecycle event, state transition, or care assignment.")
    {
        if (!ok) throw new ArgumentException(msg);
    }

    public bool Record(LifecycleEvent e, ActorIdentities ids, Func<string, bool>? hasBlockingCommitments = null,
        bool restore = false, Func<string, bool>? hasWorkBlockers = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        ModuleCatalog.CheckId(e.EventId, "eventId");
        ModuleCatalog.CheckId(e.ActorId, "actorId");
        if (e.Stage != null) ModuleCatalog.CheckId(e.Stage, "stage");
        if (e.GuardianId != null) ModuleCatalog.CheckId(e.GuardianId, "guardianId");
        if (e.HomeSite != null) ModuleCatalog.CheckId(e.HomeSite, "homeSite");
        if (e.Reason != null) ModuleCatalog.CheckId(e.Reason, "reason");

        if (history.TryGetValue(e.EventId, out var prior))
        {
            Check(prior == e, "Lifecycle event ID already identifies a different record.");
            return false;
        }
        Check(e.Tick >= lastTick && e.Tick <= 1_000_000_000_000, "Lifecycle tick cannot move backward.");
        Check(ids.Resolve(new(ActorId: e.ActorId)) != null, "Register actor identity before recording lifecycle events.");
        if (e.GuardianId != null)
        {
            Check(e.GuardianId != e.ActorId && ids.Resolve(new(ActorId: e.GuardianId)) != null, "Invalid guardian actor.");
            Check(states.TryGetValue(e.GuardianId, out var gState) && gState.Status == "active" && !gState.NeedsCare,
                "Guardian must be an active self-reliant actor.");
        }

        switch (e.Kind)
        {
            case "seed":
            {
                Check(!nonSeedSeen && !states.ContainsKey(e.ActorId) && (seedTick == null || e.Tick == seedTick),
                    "Seed initial cohort once at a shared initial tick before lifecycle transitions.");
                bool needsCare = e.NeedsCare ?? false;
                bool canWork = e.CanWork ?? !needsCare;
                Check(!(needsCare && canWork), "Dependent needing care cannot work simultaneously.");
                states.Add(e.ActorId, new(e.ActorId, "active", e.Stage ?? "adult", needsCare, canWork, e.GuardianId,
                    e.HomeSite, e.Tick, e.GuardianId != null ? e.Tick : -1));
                break;
            }

            case "birth":
            {
                Check(!states.ContainsKey(e.ActorId), "Actor already has lifecycle history.");
                bool needsCare = e.NeedsCare ?? true;
                bool canWork = e.CanWork ?? false;
                Check(!(needsCare && canWork), "Dependent needing care cannot work simultaneously.");
                states.Add(e.ActorId, new(e.ActorId, "active", e.Stage ?? "infant", needsCare, canWork, e.GuardianId,
                    e.HomeSite, e.Tick, e.GuardianId != null ? e.Tick : -1));
                break;
            }

            case "arrive":
            {
                if (states.TryGetValue(e.ActorId, out var existing))
                {
                    Check(existing.Status == "migrated", "Only new or previously migrated actors may arrive.");
                    bool nextNeedsCare = e.NeedsCare ?? existing.NeedsCare;
                    bool nextCanWork = e.CanWork ?? !nextNeedsCare;
                    Check(!(nextNeedsCare && nextCanWork), "Dependent needing care cannot work simultaneously.");
                    existing.Status = "active";
                    existing.Stage = e.Stage ?? existing.Stage;
                    existing.HomeSite = e.HomeSite ?? existing.HomeSite;
                    existing.NeedsCare = nextNeedsCare;
                    existing.CanWork = nextCanWork;
                    if (!nextNeedsCare) { existing.GuardianId = null; existing.CareSinceTick = -1; }
                    else if (e.GuardianId != null)
                    {
                        existing.GuardianId = e.GuardianId;
                        existing.CareSinceTick = e.Tick;
                    }
                    existing.UpdatedTick = e.Tick;
                }
                else
                {
                    bool needsCare = e.NeedsCare ?? false;
                    bool canWork = e.CanWork ?? !needsCare;
                    Check(!(needsCare && canWork), "Dependent needing care cannot work simultaneously.");
                    states.Add(e.ActorId, new(e.ActorId, "active", e.Stage ?? "adult", needsCare, canWork, e.GuardianId,
                        e.HomeSite, e.Tick, e.GuardianId != null ? e.Tick : -1));
                }
                break;
            }

            case "stage":
            {
                Check(states.TryGetValue(e.ActorId, out var s) && s.Status == "active" && e.Stage != null,
                    "Stage transition requires an active actor and host stage name.");
                bool nextNeedsCare = e.NeedsCare ?? s!.NeedsCare;
                bool nextCanWork = e.CanWork ?? !nextNeedsCare;
                Check(!(nextNeedsCare && nextCanWork), "Dependent needing care cannot work simultaneously.");
                if (nextNeedsCare && states.Values.Any(d => d.Status == "active" && d.NeedsCare && d.GuardianId == e.ActorId))
                    throw new InvalidOperationException("Transfer dependent care before marking guardian as needing care.");
                if (nextCanWork == false && !restore && (hasWorkBlockers ?? hasBlockingCommitments)?.Invoke(e.ActorId) == true)
                    throw new InvalidOperationException("Settle active work commitments before revoking work eligibility.");
                s!.Stage = e.Stage!;
                s.NeedsCare = nextNeedsCare;
                s.CanWork = nextCanWork;
                if (!nextNeedsCare) { s.GuardianId = null; s.CareSinceTick = -1; }
                else if (e.GuardianId != null) { s.GuardianId = e.GuardianId; s.CareSinceTick = e.Tick; }
                if (e.HomeSite != null) s.HomeSite = e.HomeSite;
                s.UpdatedTick = e.Tick;
                break;
            }

            case "assignGuardian":
            {
                Check(states.TryGetValue(e.ActorId, out var dep) && dep.Status == "active" && e.GuardianId != null &&
                    (dep.NeedsCare || e.NeedsCare == true), "Guardian assignment requires an active dependent.");
                Check(e.CanWork != true, "Dependent needing care cannot work simultaneously.");
                if (states.Values.Any(d => d.Status == "active" && d.NeedsCare && d.GuardianId == e.ActorId))
                    throw new InvalidOperationException("Transfer dependent care before marking guardian as needing care.");
                if (!restore && (dep!.CanWork || !dep.NeedsCare) && (hasWorkBlockers ?? hasBlockingCommitments)?.Invoke(e.ActorId) == true)
                    throw new InvalidOperationException("Settle active work commitments before revoking work eligibility.");
                dep!.NeedsCare = true;
                dep.CanWork = false;
                dep.GuardianId = e.GuardianId!;
                dep.CareSinceTick = e.Tick;
                if (e.HomeSite != null) dep.HomeSite = e.HomeSite;
                dep.UpdatedTick = e.Tick;
                break;
            }

            case "handoffCare":
            {
                Check(states.TryGetValue(e.ActorId, out var dep) && dep.Status == "active" && dep.NeedsCare &&
                    dep.GuardianId != null && e.GuardianId != null && e.GuardianId != dep.GuardianId,
                    "Care handoff requires an existing guardian and a distinct active recipient guardian.");
                dep!.GuardianId = e.GuardianId!;
                dep.CareSinceTick = e.Tick;
                if (e.HomeSite != null) dep.HomeSite = e.HomeSite;
                dep.UpdatedTick = e.Tick;
                break;
            }

            case "migrate":
            {
                Check(states.TryGetValue(e.ActorId, out var s) && s.Status == "active",
                    "Only active actors can migrate.");
                if (states.Values.Any(d => d.Status == "active" && d.NeedsCare && d.GuardianId == e.ActorId))
                    throw new InvalidOperationException("Transfer dependent care before migration.");
                if (!restore && hasBlockingCommitments?.Invoke(e.ActorId) == true)
                    throw new InvalidOperationException("Resolve existing commitments before migration.");
                s!.Status = "migrated";
                s.CanWork = false;
                s.GuardianId = null;
                s.CareSinceTick = -1;
                if (e.HomeSite != null) s.HomeSite = e.HomeSite;
                s.UpdatedTick = e.Tick;
                break;
            }

            case "death":
            {
                Check(states.TryGetValue(e.ActorId, out var s) && s.Status == "active",
                    "Death must record an active tracked actor.");
                if (!restore && hasBlockingCommitments?.Invoke(e.ActorId) == true)
                    throw new InvalidOperationException("Resolve active holdings or orders before recording terminal lifecycle death.");
                deathLinks[e.EventId] = (e.ActorId, e.Tick, e.HomeSite ?? s!.HomeSite,
                    new(GuardianAndWardsOf(e.ActorId), StringComparer.Ordinal));
                s!.Status = "deceased";
                s.NeedsCare = false;
                s.CanWork = false;
                s.GuardianId = null;
                s.CareSinceTick = -1;
                s.UpdatedTick = e.Tick;
                foreach (var dep in states.Values.Where(d => d.GuardianId == e.ActorId))
                {
                    dep.GuardianId = null;
                    dep.CareSinceTick = -1;
                }
                break;
            }

            default:
                throw new ArgumentException("Unknown lifecycle event kind.");
        }

        // Only what was accepted counts.
        if (e.Kind == "seed") seedTick ??= e.Tick;
        else nonSeedSeen = true;
        history.Add(e.EventId, e);
        ordered.Add(e);
        lastTick = e.Tick;
        return true;
    }

    public DemographicReport Reconcile(long periodStart, long periodEnd)
    {
        if (periodStart < 0 || periodEnd < periodStart)
            throw new ArgumentException("Supply a valid demographic interval (0 <= periodStart <= periodEnd).");
        var active = new HashSet<string>(StringComparer.Ordinal);
        int opening = 0, births = 0, arrivals = 0, deaths = 0, departures = 0;

        foreach (var e in ordered)
        {
            if (e.Tick > periodEnd) break;
            bool inWindow = e.Tick >= periodStart && e.Kind != "seed";
            switch (e.Kind)
            {
                case "seed":
                    if (active.Add(e.ActorId)) opening++;
                    break;
                case "birth":
                    if (active.Add(e.ActorId))
                    {
                        if (inWindow) births++;
                        else opening++;
                    }
                    break;
                case "arrive":
                    if (active.Add(e.ActorId))
                    {
                        if (inWindow) arrivals++;
                        else opening++;
                    }
                    break;
                case "death":
                    if (active.Remove(e.ActorId))
                    {
                        if (inWindow) deaths++;
                        else opening--;
                    }
                    break;
                case "migrate":
                    if (active.Remove(e.ActorId))
                    {
                        if (inWindow) departures++;
                        else opening--;
                    }
                    break;
            }
        }

        int closing = opening + births + arrivals - deaths - departures;
        return new(periodStart, periodEnd, opening, births, arrivals, deaths, departures, closing, closing == active.Count);
    }

    public LifecycleView View(LifecycleQuery? query)
    {
        if (query?.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        long pStart = query?.PeriodStart ?? 0;
        long pEnd = query?.PeriodEnd ?? lastTick;
        var report = Reconcile(pStart, pEnd);
        if (!report.Reconciled) throw new InvalidDataException("Demographic equation reconciliation failed.");

        var actorList = states.Values
            .Where(s => query?.ActorId == null || s.ActorId == query.ActorId)
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .Select(s => s.View())
            .ToArray();

        var careList = states.Values
            .Where(s => s.Status == "active" && s.NeedsCare && s.GuardianId != null &&
                        (query?.ActorId == null || s.ActorId == query.ActorId || s.GuardianId == query.ActorId))
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .Select(s => new CareAssignment(s.ActorId, s.GuardianId!, s.HomeSite,
                states.GetValueOrDefault(s.GuardianId!)?.HomeSite, s.CareSinceTick))
            .ToArray();

        return new(actorList, careList, report);
    }

    public LifecycleImage? Capture() => ordered.Count == 0 ? null : new(ordered.ToArray());

    public static LifecycleBook Restore(LifecycleImage image, ActorIdentities ids)
    {
        var book = new LifecycleBook();
        try
        {
            foreach (var e in image.Events)
                if (!book.Record(e, ids, restore: true))
                    throw new InvalidDataException("Duplicate lifecycle event in checkpoint.");
            long maxTick = book.ordered.Count == 0 ? 0 : book.ordered[^1].Tick;
            if (!book.Reconcile(0, maxTick).Reconciled)
                throw new InvalidDataException("Corrupted demographic population ledger in checkpoint.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Inconsistent lifecycle history in checkpoint.", ex);
        }
        return book;
    }
}
